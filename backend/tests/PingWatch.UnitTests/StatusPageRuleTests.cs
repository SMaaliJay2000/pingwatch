using PingWatch.Application.StatusPages;
using PingWatch.Domain;

namespace PingWatch.UnitTests;

public class StatusPageRuleTests
{
    [Theory]
    [InlineData(OverallStatus.Unknown, new MonitorStatus[0])]
    [InlineData(OverallStatus.Unknown, new[] { MonitorStatus.Paused, MonitorStatus.Pending })]
    [InlineData(OverallStatus.Operational, new[] { MonitorStatus.Up, MonitorStatus.Up })]
    [InlineData(OverallStatus.Operational, new[] { MonitorStatus.Up, MonitorStatus.Paused, MonitorStatus.Pending })]
    [InlineData(OverallStatus.PartialOutage, new[] { MonitorStatus.Up, MonitorStatus.Down })]
    [InlineData(OverallStatus.MajorOutage, new[] { MonitorStatus.Down, MonitorStatus.Down })]
    [InlineData(OverallStatus.MajorOutage, new[] { MonitorStatus.Down, MonitorStatus.Paused })]
    public void Overall_ignores_monitors_that_say_nothing(OverallStatus expected, MonitorStatus[] monitors)
    {
        StatusPageRules.Overall(monitors).Should().Be(expected);
    }

    [Theory]
    [InlineData("acme")]
    [InlineData("a-b-1")]
    [InlineData("123")]
    public void A_simple_address_is_accepted(string slug)
    {
        Validate(new StatusPageRequest(slug, "Acme")).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("-acme")]
    [InlineData("acme-")]
    [InlineData("ac--me")]
    [InlineData("Acme")]
    [InlineData("ac me")]
    [InlineData("ac/me")]
    [InlineData("ac.me")]
    [InlineData("acme\n")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void An_awkward_address_is_rejected(string? slug)
    {
        Validate(new StatusPageRequest(slug, "Acme")).Should().Equal("Slug");
    }

    [Theory]
    [InlineData("http://example.com/logo.png")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("//example.com/logo.png")]
    [InlineData("/logo.png")]
    [InlineData("https://user:secret@example.com/logo.png")]
    public void A_logo_must_be_a_plain_https_url(string logoUrl)
    {
        Validate(new StatusPageRequest("acme", "Acme", logoUrl)).Should().Equal("LogoUrl");
    }

    [Fact]
    public void Monitor_lists_are_checked_without_crashing()
    {
        var id = Guid.NewGuid();

        Validate(With([new(id), new(id)])).Should().Equal("Monitors");
        Validate(With([null!])).Should().Equal("Monitors");
        Validate(With([new(id, new string('a', 201))])).Should().Equal("Monitors");
        Validate(With([.. Enumerable.Range(0, 101).Select(_ => new StatusPageMonitorItem(Guid.NewGuid()))]))
            .Should().Equal("Monitors");
        Validate(With([new(id, "Website")])).Should().BeEmpty();

        static StatusPageRequest With(StatusPageMonitorItem[] monitors) =>
            new("acme", "Acme", Monitors: monitors);
    }

    private static IEnumerable<string> Validate(StatusPageRequest request) =>
        StatusPageValidator.Instance.Validate(request).Errors.Select(e => e.PropertyName).Distinct();
}
