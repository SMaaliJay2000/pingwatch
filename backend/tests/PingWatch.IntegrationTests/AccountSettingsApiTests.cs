using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.IntegrationTests;

/// <summary>The Settings page's API: profile, password and deleting the account.</summary>
[Collection(ApiCollection.Name)]
public class AccountSettingsApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/account";
    private const string PasswordUrl = "/api/v1/account/password";
    private const string DeleteUrl = "/api/v1/account/delete";
    private const string NewPassword = "an entirely new passphrase";

    // ---- Profile ----

    [Fact]
    public async Task The_account_shows_the_signed_in_email_and_no_time_zone_at_first()
    {
        var (user, email) = await SignUpAsync();

        var account = await user.Client.GetJsonAsync(Url);

        account.String("email").Should().Be(email);
        account.GetProperty("timeZone").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task The_name_and_time_zone_can_be_changed_and_the_zone_cleared()
    {
        var (user, _) = await SignUpAsync();
        var (other, _) = await SignUpAsync();
        var otherName = (await other.Client.GetJsonAsync(Url)).String("name");

        (await user.Client.PutAsJsonAsync(Url, new { name = "  Acme Ltd  ", timeZone = "Asia/Colombo" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var account = await user.Client.GetJsonAsync(Url);
        account.String("name").Should().Be("Acme Ltd");
        account.String("timeZone").Should().Be("Asia/Colombo");
        var untouched = await other.Client.GetJsonAsync(Url);
        untouched.String("name").Should().Be(otherName);
        untouched.GetProperty("timeZone").ValueKind.Should().Be(JsonValueKind.Null);

        (await user.Client.PutAsJsonAsync(Url, new { name = "Acme Ltd", timeZone = "" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await user.Client.GetJsonAsync(Url)).GetProperty("timeZone").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Theory]
    [InlineData("", null, "name")]
    [InlineData("   ", null, "name")]
    [InlineData("Fine", "Sri Lanka Standard Time", "timeZone")]
    [InlineData("Fine", "Asia/Nowhere", "timeZone")]
    [InlineData("Fine", "../../etc/passwd", "timeZone")]
    public async Task A_bad_profile_is_refused(string name, string? timeZone, string field)
    {
        var (user, _) = await SignUpAsync();
        var before = (await user.Client.GetJsonAsync(Url)).GetRawText();

        await ShouldRejectAsync(await user.Client.PutAsJsonAsync(Url, new { name, timeZone }), field);

        (await user.Client.GetJsonAsync(Url)).GetRawText().Should().Be(before);
    }

    [Fact]
    public async Task A_name_longer_than_the_column_is_refused()
    {
        var (user, _) = await SignUpAsync();

        await ShouldRejectAsync(
            await user.Client.PutAsJsonAsync(Url, new { name = new string('a', 201) }), "name");
    }

    [Theory]
    [InlineData("PUT", Url)]
    [InlineData("POST", PasswordUrl)]
    [InlineData("POST", DeleteUrl)]
    public async Task Changes_need_a_signed_in_user(string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = JsonContent.Create(new { name = "x", password = "x" }),
        };

        (await factory.CreateApiClient().SendAsync(request)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- Password ----

    [Theory]
    [InlineData("not the password", NewPassword, "currentPassword")]
    [InlineData(AuthTestHelpers.Password, "short", "newPassword")]
    public async Task A_refused_password_change_changes_nothing(string current, string next, string field)
    {
        var (user, email) = await SignUpAsync();

        await ShouldRejectAsync(
            await user.Client.PostAsJsonAsync(PasswordUrl, new { currentPassword = current, newPassword = next }),
            field);

        (await factory.CreateApiClient().LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Email.SentTo(email).Should().NotContain(m => m.Subject.Contains("password was changed"));
    }

    [Fact]
    public async Task Changing_the_password_signs_out_other_devices_but_not_this_one()
    {
        var email = AuthTestHelpers.NewEmail();
        var here = factory.CreateApiClient(handleCookies: false);
        var hereCookie = (await here.SignUpAsync(factory, email)).RefreshCookiePair();
        var elsewhere = factory.CreateApiClient(handleCookies: false);
        var elsewhereCookie = (await elsewhere.LoginAsync(email)).RefreshCookiePair();

        var response = await here.PostAsJsonAsync(
            PasswordUrl, new { currentPassword = AuthTestHelpers.Password, newPassword = NewPassword });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Headers.CacheControl!.NoStore.Should().BeTrue("the response holds a token");
        var newCookie = response.RefreshCookiePair();
        response.RefreshSetCookie().ToLowerInvariant().Should()
            .Contain("httponly").And.Contain("secure").And.Contain("samesite=strict")
            .And.Contain("path=/api/v1/auth");
        await here.UseAccessTokenAsync(response);
        (await here.GetAsync(Url)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await elsewhere.RefreshWithAsync(elsewhereCookie)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await here.RefreshWithAsync(hereCookie)).StatusCode.Should()
            .Be(HttpStatusCode.Unauthorized, "the cookie from before the change is dead too");
        (await here.RefreshWithAsync(newCookie)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await factory.CreateApiClient().LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.CreateApiClient().LoginAsync(email, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Email.SentTo(email).Should().Contain(m => m.Subject.Contains("password was changed"));
    }

    // A stolen access token must not allow unlimited guesses at the password.
    [Theory]
    [InlineData(PasswordUrl)]
    [InlineData(DeleteUrl)]
    public async Task Password_guesses_are_limited_per_account(string url)
    {
        var (user, _) = await SignUpAsync();
        var (other, _) = await SignUpAsync();
        var guess = new { currentPassword = "wrong guess 123", newPassword = NewPassword, password = "wrong guess 123" };

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 7; i++)
        {
            statuses.Add((await user.Client.PostAsJsonAsync(url, guess)).StatusCode);
        }

        statuses.Take(5).Should().OnlyContain(s => s == HttpStatusCode.BadRequest);
        statuses.Skip(5).Should().OnlyContain(s => s == HttpStatusCode.TooManyRequests);
        (await other.Client.PostAsJsonAsync(url, guess)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- Deleting the account ----

    [Fact]
    public async Task A_wrong_password_deletes_nothing()
    {
        var (user, email) = await SignUpAsync();

        await ShouldRejectAsync(
            await user.Client.PostAsJsonAsync(DeleteUrl, new { password = "not the password" }), "password");

        (await user.Client.GetAsync(Url)).StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Email.SentTo(email).Should().NotContain(m => m.Subject.Contains("deleted"));
    }

    [Fact]
    public async Task Deleting_removes_everything_the_account_owns_and_nothing_else()
    {
        var email = AuthTestHelpers.NewEmail();
        var client = factory.CreateApiClient(handleCookies: false);
        var cookie = (await client.SignUpAsync(factory, email)).RefreshCookiePair();
        var accountId = (await client.GetJsonAsync(Url)).GetProperty("id").GetGuid();
        var user = new TestUser(client, accountId);
        await FillAsync(user);
        var (bystander, _) = await SignUpAsync();
        await FillAsync(bystander);

        var userId = await factory.WithDbAsync(db => db.Users.IgnoreQueryFilters()
            .Where(u => u.AccountId == accountId).Select(u => u.Id).SingleAsync());
        var before = await RowCountsAsync(accountId);
        // Fails when a new table appears that this test doesn't fill, so it can't be missed.
        before.Where(t => t.Value == 0).Should().BeEmpty();
        var bystanderBefore = await RowCountsAsync(bystander.AccountId);

        var response = await client.PostAsJsonAsync(DeleteUrl, new { password = AuthTestHelpers.Password });

        response.StatusCode.Should().Be(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        response.RefreshSetCookie().Should().StartWith("pw_refresh=;").And.Contain("1970");
        (await RowCountsAsync(accountId)).Values.Should().OnlyContain(count => count == 0);
        (await factory.WithDbAsync(db => db.Accounts.IgnoreQueryFilters().AnyAsync(a => a.Id == accountId)))
            .Should().BeFalse();
        (await factory.WithDbAsync(db => db.RefreshTokens.AnyAsync(t => t.UserId == userId)))
            .Should().BeFalse();
        (await RowCountsAsync(bystander.AccountId)).Should().BeEquivalentTo(bystanderBefore);

        (await client.RefreshWithAsync(cookie)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.CreateApiClient().LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        factory.Email.SentTo(email).Should().ContainSingle(m => m.Subject.Contains("account was deleted"));

        // The address is free again.
        await factory.CreateApiClient().SignUpAsync(factory, email);
    }

    [Theory]
    [InlineData(SubscriptionStatus.Active)]
    [InlineData(SubscriptionStatus.PastDue)]
    [InlineData(SubscriptionStatus.Paused)]
    public async Task A_subscription_that_would_renew_blocks_deletion_until_it_is_cancelled(
        SubscriptionStatus status)
    {
        var (user, _) = await SignUpAsync();
        await SetSubscriptionAsync(user.AccountId, status, endsAt: null);

        var refused = await DeleteAsync(user);

        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.JsonAsync()).String("detail").Should().Contain("Cancel it first");
        (await user.Client.GetAsync(Url)).StatusCode.Should().Be(HttpStatusCode.OK);

        await SetSubscriptionAsync(user.AccountId, status, endsAt: DateTimeOffset.UtcNow.AddDays(20));
        (await DeleteAsync(user)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task An_ended_subscription_does_not_block_deletion()
    {
        var (user, _) = await SignUpAsync();
        await SetSubscriptionAsync(user.AccountId, SubscriptionStatus.Cancelled, endsAt: null);

        (await DeleteAsync(user)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // A billing webhook holds this lock while it starts a subscription.
    [Fact]
    public async Task Deleting_waits_for_the_account_lock_and_then_looks_again()
    {
        var (user, _) = await SignUpAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PingWatchDbContext>();
        Task<HttpResponseMessage> delete;

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM accounts WHERE id = {user.AccountId} FOR NO KEY UPDATE");
            delete = DeleteAsync(user);

            var first = await Task.WhenAny(delete, Task.Delay(TimeSpan.FromSeconds(2)));
            first.Should().NotBeSameAs(delete, "a subscription could be starting right now");

            await db.Database.ExecuteSqlAsync(
                $"UPDATE accounts SET billing_subscription_id = {"sub_" + Guid.NewGuid().ToString("N")}, subscription_status = 'active' WHERE id = {user.AccountId}");
            await transaction.CommitAsync();
        }

        (await delete).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_billing_event_for_a_deleted_account_is_accepted_and_changes_nothing()
    {
        var (user, _) = await SignUpAsync();
        var reference = await factory.CheckoutReferenceAsync(user);
        (await DeleteAsync(user)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await factory.ShouldAcceptAsync(
            TestSubscription.New(reference).Event(1, type: "subscription.created"));
    }

    // ---- Time zone in alerts ----

    [Fact]
    public async Task A_test_alert_writes_times_in_the_accounts_zone()
    {
        var (user, email) = await SignUpAsync();
        (await user.Client.PutAsJsonAsync(Url, new { name = "a", timeZone = "Asia/Colombo" }))
            .EnsureSuccessStatusCode();
        // The first monitor gives the account an email channel for its owner.
        await user.CreateMonitorAsync();
        var channel = (await user.Client.GetJsonAsync("/api/v1/channels"))[0].GetProperty("id").GetGuid();

        (await user.Client.PostAsync($"/api/v1/channels/{channel}/test", null)).EnsureSuccessStatusCode();

        factory.Email.SentTo(email).Last(m => m.Subject.Contains("Test alert")).TextBody
            .Should().Contain("UTC+05:30");
    }

    // ---- Helpers ----

    private async Task<(TestUser User, string Email)> SignUpAsync()
    {
        var user = await factory.NewUserAsync();
        var email = (await user.Client.GetJsonAsync(Url)).String("email")!;

        return (user, email);
    }

    private static Task<HttpResponseMessage> DeleteAsync(TestUser user) =>
        user.Client.PostAsJsonAsync(DeleteUrl, new { password = AuthTestHelpers.Password });

    private Task SetSubscriptionAsync(Guid accountId, SubscriptionStatus status, DateTimeOffset? endsAt) =>
        factory.WithDbAsync(db => db.Accounts.IgnoreQueryFilters()
            .Where(a => a.Id == accountId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.BillingSubscriptionId, $"sub_{accountId:N}")
                .SetProperty(a => a.SubscriptionStatus, status)
                .SetProperty(a => a.BillingEndsAt, endsAt)));

    /// <summary>At least one row in every table an account can own.</summary>
    private async Task FillAsync(TestUser user)
    {
        var monitor = await user.CreateMonitorAsync();
        var channel = (await user.Client.GetJsonAsync("/api/v1/channels"))[0].GetProperty("id").GetGuid();
        var page = await user.Client.PostAsJsonAsync("/api/v1/status-pages", new
        {
            slug = $"s-{Guid.NewGuid():N}"[..20],
            title = "Status",
            monitors = new[] { new { monitorId = monitor } },
        });
        page.StatusCode.Should().Be(HttpStatusCode.Created, await page.Content.ReadAsStringAsync());

        var now = DateTimeOffset.UtcNow;
        var incident = new Incident
        {
            AccountId = user.AccountId, MonitorId = monitor, StartedAt = now, Cause = "HTTP 503",
        };
        await factory.SeedAsync(
            user.Result(monitor, now, isUp: false),
            new DailyStat
            {
                AccountId = user.AccountId, MonitorId = monitor,
                Date = DateOnly.FromDateTime(now.UtcDateTime), Checks = 1, UptimePct = 100,
            },
            incident);
        await factory.SeedAsync(
            new AlertLogEntry
            {
                AccountId = user.AccountId, MonitorId = monitor, ChannelId = channel,
                IncidentId = incident.Id, Type = AlertType.Down, SentAt = now, Success = true,
            },
            new AlertDelivery
            {
                AccountId = user.AccountId, MonitorId = monitor, ChannelId = channel,
                IncidentId = incident.Id, Kind = DeliveryKind.Down, DedupeKey = $"down:{incident.Id}",
                NextAttemptAt = now, CreatedAt = now,
            });
    }

    /// <summary>Rows of this account in every table that has an account_id column.</summary>
    private Task<Dictionary<string, long>> RowCountsAsync(Guid accountId) =>
        factory.WithDbAsync(async db =>
        {
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            await connection.OpenAsync();

            var tables = new List<string>();
            await using (var list = new NpgsqlCommand(
                """
                SELECT c.table_name FROM information_schema.columns c
                JOIN pg_class p ON p.oid = ('public.' || quote_ident(c.table_name))::regclass
                WHERE c.table_schema = 'public' AND c.column_name = 'account_id' AND NOT p.relispartition
                """, connection))
            await using (var reader = await list.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    tables.Add(reader.GetString(0));
                }
            }

            tables.Should().Contain(["users", "monitors", "check_results", "alert_queue"]);
            var counts = new Dictionary<string, long>();
            foreach (var table in tables)
            {
                await using var count = new NpgsqlCommand(
                    $"SELECT count(*) FROM \"{table}\" WHERE account_id = @id", connection);
                count.Parameters.AddWithValue("id", accountId);
                counts[table] = (long)(await count.ExecuteScalarAsync())!;
            }

            return counts;
        });

    private static async Task ShouldRejectAsync(HttpResponseMessage response, string field)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
        JsonDocument.Parse(body).RootElement.GetProperty("errors")
            .EnumerateObject().Select(e => e.Name).Should().Contain(field);
    }
}
