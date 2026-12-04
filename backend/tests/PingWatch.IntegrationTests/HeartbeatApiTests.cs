using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

[Collection(ApiCollection.Name)]
public class HeartbeatApiTests(ApiFactory factory)
{
    [Fact]
    public async Task Creating_one_gives_defaults_and_a_secret_token()
    {
        var user = await factory.NewUserAsync();

        var monitor = await GetAsync(user, await CreateAsync(user, new
        {
            name = "Backup", type = "heartbeat", url = "https://example.com", host = "x", port = 1, keyword = "no",
        }));

        monitor.String("type").Should().Be("heartbeat");
        monitor.String("status").Should().Be("pending");
        monitor.Int("intervalSec").Should().Be(86_400);
        monitor.Int("graceSec").Should().Be(300);
        monitor.String("heartbeatToken").Should().MatchRegex("^[0-9a-f]{32}$");
        foreach (var unused in new[] { "lastPingAt", "url", "host", "port", "method", "keyword" })
        {
            monitor.IsNull(unused).Should().BeTrue("{0} does not belong to a heartbeat", unused);
        }
    }

    [Fact]
    public async Task Other_types_have_no_heartbeat_fields()
    {
        var user = await factory.NewUserAsync();

        var monitor = await GetAsync(user, await user.CreateMonitorAsync());

        monitor.IsNull("heartbeatToken").Should().BeTrue();
        monitor.IsNull("graceSec").Should().BeTrue();
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task A_ping_needs_no_sign_in_and_marks_the_monitor_up(string method)
    {
        var user = await factory.NewUserAsync();
        var id = await CreateAsync(user);
        var token = (await GetAsync(user, id)).String("heartbeatToken");
        var job = factory.CreateApiClient(handleCookies: false);
        var request = new HttpRequestMessage(new HttpMethod(method), $"/hb/{token}");
        if (method == "POST")
        {
            // A job may send anything. It is not read.
            request.Content = new StringContent("backup finished: 3 files");
        }

        var response = await job.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("OK");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var after = await GetAsync(user, id);
        after.String("status").Should().Be("up");
        after.IsNull("lastPingAt").Should().BeFalse();
        after.GetProperty("uptime24h").GetDecimal().Should().Be(100);
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef")]
    [InlineData("nonsense")]
    public async Task An_unknown_address_is_not_found(string token)
    {
        var response = await factory.CreateApiClient().GetAsync($"/hb/{token}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Heartbeats_count_toward_the_monitor_limit()
    {
        var user = await factory.NewUserAsync();
        for (var i = 0; i < 5; i++)
        {
            await CreateAsync(user);
        }

        var response = await user.Client.PostAsJsonAsync(
            "/api/v1/monitors", new { name = "one too many", type = "heartbeat" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.JsonAsync()).String("code").Should().Be("plan_limit");
    }

    [Theory]
    [InlineData(PlanTier.Free, 60, null, "plan_limit")]
    [InlineData(PlanTier.Pro, 2_592_001, null, null)]
    [InlineData(PlanTier.Pro, 3_600, 30, null)]
    public async Task A_schedule_outside_the_rules_is_refused(
        PlanTier plan, int intervalSec, int? graceSec, string? code)
    {
        var user = await factory.NewUserAsync(plan);

        var response = await user.Client.PostAsJsonAsync(
            "/api/v1/monitors", new { name = "Backup", type = "heartbeat", intervalSec, graceSec });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.JsonAsync();
        (problem.TryGetProperty("code", out var found) ? found.GetString() : null).Should().Be(code);
    }

    [Fact]
    public async Task A_monthly_job_is_allowed_on_the_free_plan()
    {
        var user = await factory.NewUserAsync();

        var id = await CreateAsync(user, new { name = "Monthly", type = "heartbeat", intervalSec = 2_592_000 });

        (await GetAsync(user, id)).Int("intervalSec").Should().Be(2_592_000);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_monitor_cannot_change_to_or_from_a_heartbeat(bool startsAsHeartbeat)
    {
        var user = await factory.NewUserAsync();
        var heartbeat = new { name = "m", type = "heartbeat" };
        object http = new { name = "m", type = "http", url = "https://example.com" };
        var id = await user.CreateMonitorAsync(startsAsHeartbeat ? heartbeat : http);

        var response = await user.Client.PutAsJsonAsync(
            $"/api/v1/monitors/{id}", startsAsHeartbeat ? http : heartbeat);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.JsonAsync()).GetProperty("errors").GetProperty("type")[0].GetString()
            .Should().Contain("Create a new one");
        (await GetAsync(user, id)).String("type").Should().Be(startsAsHeartbeat ? "heartbeat" : "http");
    }

    [Fact]
    public async Task A_rename_keeps_the_deadline_and_the_address()
    {
        var user = await factory.NewUserAsync();
        var id = await CreateAsync(user);
        var token = (await GetAsync(user, id)).String("heartbeatToken");
        await factory.CreateApiClient().GetAsync($"/hb/{token}");
        var deadline = DateTimeOffset.UtcNow.AddHours(23);
        await SetDeadlineAsync(id, deadline);

        var response = await user.Client.PutAsJsonAsync(
            $"/api/v1/monitors/{id}", new { name = "Renamed", type = "heartbeat" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.JsonAsync()).String("heartbeatToken").Should().Be(token);
        (await DeadlineAsync(id)).Should().BeCloseTo(deadline, TimeSpan.FromMilliseconds(1));
    }

    [Theory]
    [InlineData(3_600, null)]
    [InlineData(null, 900)]
    public async Task A_new_schedule_counts_from_the_edit(int? intervalSec, int? graceSec)
    {
        var user = await factory.NewUserAsync();
        var id = await CreateAsync(user);
        await SetDeadlineAsync(id, DateTimeOffset.UtcNow.AddSeconds(5));

        await user.Client.PutAsJsonAsync(
            $"/api/v1/monitors/{id}", new { name = "Backup", type = "heartbeat", intervalSec, graceSec });

        var expected = DateTimeOffset.UtcNow.AddSeconds((intervalSec ?? 86_400) + (graceSec ?? 300));
        (await DeadlineAsync(id)).Should().BeCloseTo(expected, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task A_new_address_replaces_the_old_one_at_once()
    {
        var user = await factory.NewUserAsync();
        var id = await CreateAsync(user);
        var old = (await GetAsync(user, id)).String("heartbeatToken");

        var response = await user.Client.PostAsync($"/api/v1/monitors/{id}/heartbeat-token", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var fresh = (await response.JsonAsync()).String("heartbeatToken");
        fresh.Should().NotBe(old);
        var job = factory.CreateApiClient();
        (await job.GetAsync($"/hb/{old}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await job.GetAsync($"/hb/{fresh}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Only_the_owner_of_a_heartbeat_can_replace_its_address()
    {
        var owner = await factory.NewUserAsync();
        var other = await factory.NewUserAsync();
        var heartbeat = await CreateAsync(owner);
        var website = await owner.CreateMonitorAsync();
        var token = (await GetAsync(owner, heartbeat)).String("heartbeatToken");

        (await other.Client.PostAsync($"/api/v1/monitors/{heartbeat}/heartbeat-token", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.Client.PostAsync($"/api/v1/monitors/{website}/heartbeat-token", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await factory.CreateApiClient().PostAsync($"/api/v1/monitors/{heartbeat}/heartbeat-token", null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await GetAsync(owner, heartbeat)).String("heartbeatToken").Should().Be(token);
    }

    [Fact]
    public async Task One_address_takes_10_pings_a_minute()
    {
        var user = await factory.NewUserAsync();
        var token = (await GetAsync(user, await CreateAsync(user))).String("heartbeatToken");
        var other = (await GetAsync(user, await CreateAsync(user))).String("heartbeatToken");

        // From a different sender each time: the limit is the address's, not the sender's.
        for (var i = 0; i < 10; i++)
        {
            (await factory.CreateApiClient().GetAsync($"/hb/{token}")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var refused = await factory.CreateApiClient().GetAsync($"/hb/{token}");

        refused.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        refused.Headers.RetryAfter.Should().NotBeNull();
        (await factory.CreateApiClient().GetAsync($"/hb/{other}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task One_sender_cannot_try_made_up_addresses_without_end()
    {
        var sender = factory.CreateApiClient();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < 601; i++)
        {
            statuses.Add((await sender.GetAsync($"/hb/{HeartbeatRules.NewToken()}")).StatusCode);
        }

        statuses.Take(600).Should().OnlyContain(s => s == HttpStatusCode.NotFound);
        statuses[600].Should().Be(HttpStatusCode.TooManyRequests);
        // The limit is for ping addresses only.
        (await sender.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // The second run turns the framework's own request logging on, as someone debugging might.
    [Theory]
    [InlineData("Warning")]
    [InlineData("Debug")]
    public async Task The_address_never_reaches_the_logs(string frameworkLevel)
    {
        var user = await factory.NewUserAsync();
        var token = (await GetAsync(user, await CreateAsync(user))).String("heartbeatToken")!;
        var folder = Directory.CreateTempSubdirectory("pingwatch-logs-");
        try
        {
            using (var host = factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("LogFile:Path", Path.Combine(folder.FullName, "api-.log"));
                // The parent needs a value too, or the test host passes it on as an empty one.
                builder.UseSetting("Serilog:MinimumLevel", "Information");
                builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft", frameworkLevel);
            }))
            {
                var client = host.CreateClient(
                    new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
                client.DefaultRequestHeaders.Add("X-Test-Ip", ApiFactory.NewIp());

                (await client.GetAsync($"/hb/{token}")).StatusCode.Should().Be(HttpStatusCode.OK);
                (await client.GetAsync($"/HB/{token}?from=cron")).StatusCode.Should().Be(HttpStatusCode.OK);
            }

            await using var file = new FileStream(
                folder.GetFiles("api-*.log").Single().FullName,
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            var log = await reader.ReadToEndAsync();

            log.Should().Contain("\"RequestPath\":\"/hb/***\"");
            log.Should().NotContain(token);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static readonly string[] AllDays = ["0", "1", "2", "3", "4", "5", "6"];

    private static string[] Strings(JsonElement monitor, string name) =>
        [.. monitor.GetProperty(name).EnumerateArray().Select(item => item.GetString()!)];

    [Fact]
    public async Task A_job_at_set_times_is_saved_and_waited_for_from_the_first_slot()
    {
        var user = await factory.NewUserAsync();

        var monitor = await GetAsync(user, await CreateAsync(user, new
        {
            name = "Backup", type = "heartbeat", graceSec = 900,
            scheduleTimes = new[] { "23:30", "09:00" }, scheduleTimeZone = "Asia/Colombo",
        }));

        Strings(monitor, "scheduleTimes").Should().Equal("09:00", "23:30");
        monitor.GetProperty("scheduleDays").EnumerateArray().Select(day => day.GetInt32().ToString())
            .Should().Equal(AllDays);
        monitor.String("scheduleTimeZone").Should().Be("Asia/Colombo");
        monitor.String("status").Should().Be("pending");
        monitor.IsNull("lastPingAt").Should().BeTrue();
        // Never more than a day and the grace away, and later than now.
        var due = DateTimeOffset.Parse(monitor.String("pingDueAt")!);
        due.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(14));
        due.Should().BeBefore(DateTimeOffset.UtcNow.AddDays(1).AddMinutes(16));
    }

    [Fact]
    public async Task A_job_that_runs_every_so_often_has_no_set_times()
    {
        var user = await factory.NewUserAsync();

        var monitor = await GetAsync(user, await CreateAsync(user));

        foreach (var unused in new[] { "scheduleTimes", "scheduleDays", "scheduleTimeZone", "pingDueAt" })
        {
            monitor.IsNull(unused).Should().BeTrue("{0} is for set times, or for a job already pinged", unused);
        }
    }

    [Fact]
    public async Task Days_can_be_chosen_and_come_back_in_order()
    {
        var user = await factory.NewUserAsync();

        var monitor = await GetAsync(user, await CreateAsync(user, new
        {
            name = "Backup", type = "heartbeat", scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "UTC",
            scheduleDays = new[] { 5, 1, 3 },
        }));

        monitor.GetProperty("scheduleDays").EnumerateArray().Select(day => day.GetInt32())
            .Should().Equal(1, 3, 5);
    }

    public static TheoryData<object> RefusedSchedules() => new()
    {
        new { name = "B", type = "heartbeat", scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "UTC", intervalSec = 3_600 },
        new { name = "B", type = "heartbeat", scheduleTimes = new[] { "25:00" }, scheduleTimeZone = "UTC" },
        new { name = "B", type = "heartbeat", scheduleTimes = Array.Empty<string>(), scheduleTimeZone = "UTC" },
        new { name = "B", type = "heartbeat", scheduleTimes = new[] { "01:00", "02:00", "03:00", "04:00", "05:00" }, scheduleTimeZone = "UTC" },
        new { name = "B", type = "heartbeat", scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "Mars/Base" },
        new { name = "B", type = "heartbeat", scheduleTimes = new[] { "23:30" } },
        new { name = "B", type = "heartbeat", scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "UTC", scheduleDays = Array.Empty<int>() },
        new { name = "B", type = "heartbeat", scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "UTC", scheduleDays = new[] { 7 } },
        new { name = "B", type = "heartbeat", scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "UTC", graceSec = 10 },
    };

    [Theory]
    [MemberData(nameof(RefusedSchedules))]
    public async Task A_schedule_at_set_times_outside_the_rules_is_refused(object body)
    {
        var user = await factory.NewUserAsync();

        var response = await user.Client.PostAsJsonAsync("/api/v1/monitors", body);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Set_times_are_allowed_on_the_free_plan_whatever_the_minimum_interval()
    {
        var user = await factory.NewUserAsync(PlanTier.Free);

        var response = await user.Client.PostAsJsonAsync("/api/v1/monitors", new
        {
            name = "Backup", type = "heartbeat", scheduleTimes = new[] { "01:00", "07:00", "13:00", "19:00" },
            scheduleTimeZone = "UTC",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_job_can_change_between_every_so_often_and_set_times_and_keeps_its_address()
    {
        var user = await factory.NewUserAsync();
        var id = await CreateAsync(user);
        var token = (await GetAsync(user, id)).String("heartbeatToken");
        await factory.CreateApiClient().GetAsync($"/hb/{token}");

        var toTimes = await user.Client.PutAsJsonAsync($"/api/v1/monitors/{id}", new
        {
            name = "Backup", type = "heartbeat", scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "UTC",
        });

        toTimes.StatusCode.Should().Be(HttpStatusCode.OK);
        var timed = await GetAsync(user, id);
        timed.String("heartbeatToken").Should().Be(token);
        Strings(timed, "scheduleTimes").Should().Equal("23:30");
        // Counted from the edit, not from the earlier ping.
        DateTimeOffset.Parse(timed.String("pingDueAt")!).Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(4));

        var toInterval = await user.Client.PutAsJsonAsync($"/api/v1/monitors/{id}", new
        {
            name = "Backup", type = "heartbeat", intervalSec = 3_600,
        });

        toInterval.StatusCode.Should().Be(HttpStatusCode.OK);
        var plain = await GetAsync(user, id);
        plain.IsNull("scheduleTimes").Should().BeTrue();
        plain.IsNull("scheduleTimeZone").Should().BeTrue();
        plain.Int("intervalSec").Should().Be(3_600);
        (await DeadlineAsync(id)).Should()
            .BeCloseTo(DateTimeOffset.UtcNow.AddSeconds(3_600 + 300), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task A_rename_keeps_the_deadline_of_a_job_at_set_times()
    {
        var user = await factory.NewUserAsync();
        var schedule = new { scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "Asia/Colombo" };
        var id = await CreateAsync(user, new
        {
            name = "Backup", type = "heartbeat", schedule.scheduleTimes, schedule.scheduleTimeZone,
        });
        var deadline = DateTimeOffset.UtcNow.AddHours(5);
        await SetDeadlineAsync(id, deadline);

        await user.Client.PutAsJsonAsync($"/api/v1/monitors/{id}", new
        {
            name = "Renamed", type = "heartbeat", schedule.scheduleTimes, schedule.scheduleTimeZone,
        });

        (await DeadlineAsync(id)).Should().BeCloseTo(deadline, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task A_ping_marks_a_job_at_set_times_up()
    {
        var user = await factory.NewUserAsync();
        var id = await CreateAsync(user, new
        {
            name = "Backup", type = "heartbeat", scheduleTimes = new[] { "23:30" }, scheduleTimeZone = "UTC",
        });
        var token = (await GetAsync(user, id)).String("heartbeatToken");

        (await factory.CreateApiClient().GetAsync($"/hb/{token}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var monitor = await GetAsync(user, id);
        monitor.String("status").Should().Be("up");
        monitor.String("lastPingAt").Should().NotBeNull();
        DateTimeOffset.Parse(monitor.String("pingDueAt")!).Should().BeAfter(DateTimeOffset.UtcNow);
    }

    private static Task<Guid> CreateAsync(TestUser user, object? body = null) =>
        user.CreateMonitorAsync(body ?? new { name = "Backup", type = "heartbeat" });

    private static Task<JsonElement> GetAsync(TestUser user, Guid id) =>
        user.Client.GetJsonAsync($"/api/v1/monitors/{id}");

    private Task<int> SetDeadlineAsync(Guid id, DateTimeOffset at) =>
        factory.WithDbAsync(db => db.Monitors.IgnoreQueryFilters()
            .Where(m => m.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextCheckAt, at)));

    private Task<DateTimeOffset> DeadlineAsync(Guid id) =>
        factory.WithDbAsync(db => db.Monitors.IgnoreQueryFilters()
            .Where(m => m.Id == id)
            .Select(m => m.NextCheckAt)
            .SingleAsync());
}
