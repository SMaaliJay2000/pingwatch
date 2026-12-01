using System.Text;
using PingWatch.Application.Alerts;
using PingWatch.Domain;

namespace PingWatch.UnitTests;

public class TimeZoneTests
{
    [Theory]
    [InlineData("UTC")]
    [InlineData("Asia/Colombo")]
    [InlineData("America/Argentina/Buenos_Aires")]
    [InlineData("Etc/GMT+5")]
    // Browsers report both the current and the older name of some zones.
    [InlineData("Asia/Kolkata")]
    [InlineData("Asia/Calcutta")]
    public void Iana_ids_are_accepted(string id) => TimeZones.Find(id).Should().NotBeNull();

    // The names browsers offer that Ubuntu 24.04 ships only in its tzdata-legacy package,
    // so this must pass on a machine without it, such as GitHub's.
    [Theory]
    [InlineData("Africa/Asmera", "Africa/Asmara")]
    [InlineData("America/Buenos_Aires", "America/Argentina/Buenos_Aires")]
    [InlineData("America/Catamarca", "America/Argentina/Catamarca")]
    [InlineData("America/Cordoba", "America/Argentina/Cordoba")]
    [InlineData("America/Godthab", "America/Nuuk")]
    [InlineData("America/Indianapolis", "America/Indiana/Indianapolis")]
    [InlineData("America/Jujuy", "America/Argentina/Jujuy")]
    [InlineData("America/Louisville", "America/Kentucky/Louisville")]
    [InlineData("America/Mendoza", "America/Argentina/Mendoza")]
    [InlineData("Asia/Calcutta", "Asia/Kolkata")]
    [InlineData("Asia/Katmandu", "Asia/Kathmandu")]
    [InlineData("Asia/Rangoon", "Asia/Yangon")]
    [InlineData("Asia/Saigon", "Asia/Ho_Chi_Minh")]
    [InlineData("Atlantic/Faeroe", "Atlantic/Faroe")]
    [InlineData("Europe/Kiev", "Europe/Kyiv")]
    [InlineData("Europe/Uzhgorod", "Europe/Kyiv")]
    [InlineData("Europe/Zaporozhye", "Europe/Kyiv")]
    [InlineData("Pacific/Enderbury", "Pacific/Kanton")]
    [InlineData("Pacific/Ponape", "Pacific/Pohnpei")]
    [InlineData("Pacific/Truk", "Pacific/Chuuk")]
    public void Older_names_that_browsers_offer_keep_working(string older, string current)
    {
        var found = TimeZones.Find(older);

        found.Should().NotBeNull();
        // Winter and summer, in case the zone changes its clocks.
        foreach (var month in new[] { 1, 7 })
        {
            var instant = new DateTimeOffset(2026, month, 15, 12, 0, 0, TimeSpan.Zero);
            found!.GetUtcOffset(instant).Should().Be(TimeZones.Find(current)!.GetUtcOffset(instant));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Colombo")]
    [InlineData("Asia/Nowhere")]
    [InlineData("India Standard Time")]
    [InlineData("Sri Lanka Standard Time")]
    [InlineData("localtime")]
    [InlineData("posix/Asia/Colombo")]
    [InlineData("right/UTC")]
    [InlineData("../../etc/passwd")]
    [InlineData("Asia/../Asia/Colombo")]
    [InlineData("/etc/localtime")]
    [InlineData("Asia/Colombo\n")]
    [InlineData("Asia/Colombo/AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Anything_else_is_refused(string? id) => TimeZones.Find(id).Should().BeNull();
}

public class AlertTimeZoneTests
{
    private static AlertMessage Down(string startedAt, string? timeZone, DateTimeOffset? expiresAt = null) =>
        new(
            AlertEvent.Down,
            new AlertMonitor(Guid.NewGuid(), "Site", "https://example.com"),
            DateTimeOffset.Parse(startedAt),
            "https://app.test/app/monitors/1",
            new AlertIncident(Guid.NewGuid(), DateTimeOffset.Parse(startedAt), "HTTP 503"),
            expiresAt is { } at ? new AlertCertificate(at, 7) : null,
            timeZone);

    [Theory]
    [InlineData(null, "2026-11-30 22:15 UTC")]
    [InlineData("UTC", "2026-11-30 22:15 UTC")]
    // Past midnight there, so the date changes too.
    [InlineData("Asia/Colombo", "2026-12-01 03:45 UTC+05:30")]
    [InlineData("America/New_York", "2026-11-30 17:15 UTC-05:00")]
    // A zone this system doesn't know must not stop an alert.
    [InlineData("Mars/Olympus_Mons", "2026-11-30 22:15 UTC")]
    public void Times_are_written_in_the_accounts_zone(string? zone, string expected)
    {
        AlertText.Details(Down("2026-11-30T22:15:00Z", zone)).Should().Contain($"Started: {expected}\n");
    }

    [Fact]
    public void Daylight_saving_follows_the_date_of_the_time_written()
    {
        var details = AlertText.Details(Down(
            "2026-07-01T12:00:00Z", "America/New_York",
            expiresAt: DateTimeOffset.Parse("2026-12-01T12:00:00Z")));

        details.Should().Contain("Started: 2026-07-01 08:00 UTC-04:00");
        details.Should().Contain("Expires: 2026-12-01 07:00 UTC-05:00");
    }

    [Fact]
    public void Webhook_timestamps_stay_in_utc()
    {
        var body = Encoding.UTF8.GetString(
            WebhookPayload.Serialize(Down("2026-11-30T22:15:00Z", "Asia/Colombo")));

        body.Should().Contain("\"startedAt\":\"2026-11-30T22:15:00Z\"").And.NotContain("Colombo");
    }
}

public class RenewingSubscriptionTests
{
    [Theory]
    [InlineData(SubscriptionStatus.Active, false, true)]
    [InlineData(SubscriptionStatus.PastDue, false, true)]
    // A paused subscription can resume and charge again.
    [InlineData(SubscriptionStatus.Paused, false, true)]
    [InlineData(SubscriptionStatus.Active, true, false)]
    [InlineData(SubscriptionStatus.PastDue, true, false)]
    [InlineData(SubscriptionStatus.Cancelled, false, false)]
    [InlineData(SubscriptionStatus.Expired, false, false)]
    [InlineData(SubscriptionStatus.None, false, false)]
    public void It_renews_unless_it_is_over_or_due_to_be_cancelled(
        SubscriptionStatus status, bool cancellationScheduled, bool renews)
    {
        var account = new Account
        {
            Name = "a",
            BillingSubscriptionId = "sub_1",
            SubscriptionStatus = status,
            BillingEndsAt = cancellationScheduled ? DateTimeOffset.UtcNow.AddDays(10) : null,
        };

        account.HasRenewingSubscription.Should().Be(renews);
    }

    [Fact]
    public void An_account_that_never_subscribed_has_nothing_renewing() =>
        new Account { Name = "a" }.HasRenewingSubscription.Should().BeFalse();
}
