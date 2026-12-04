using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.StatusPages;
using PingWatch.Infrastructure;

namespace PingWatch.UnitTests;

public class CustomDomainRuleTests
{
    [Theory]
    [InlineData("status.example.com")]
    [InlineData("status.example.co.uk")]
    [InlineData("a.b.c.d.example.org")]
    [InlineData("my-status.example.com")]
    [InlineData("status.xn--bcher-kva.example")]
    public void A_name_of_three_or_more_parts_is_accepted(string domain)
    {
        CustomDomains.IsValid(domain).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("example.com")]
    [InlineData("localhost")]
    [InlineData("192.168.1.10")]
    [InlineData("a.b.1.2")]
    [InlineData("https://status.example.com")]
    [InlineData("status.example.com/page")]
    [InlineData("status.example.com:8443")]
    [InlineData("*.example.com")]
    [InlineData("-status.example.com")]
    [InlineData("status-.example.com")]
    [InlineData("status..example.com")]
    [InlineData("sta tus.example.com")]
    [InlineData("user@status.example.com")]
    public void Anything_else_is_refused(string domain)
    {
        CustomDomains.IsValid(domain).Should().BeFalse();
    }

    [Fact]
    public void A_label_can_have_63_characters_and_no_more()
    {
        CustomDomains.IsValid($"{new string('a', 63)}.example.com").Should().BeTrue();
        CustomDomains.IsValid($"{new string('a', 64)}.example.com").Should().BeFalse();
    }

    [Fact]
    public void A_name_can_have_253_characters_and_no_more()
    {
        var label = new string('a', 63);
        var longest = $"{label}.{label}.{label}.{new string('b', 61)}";

        longest.Length.Should().Be(253);
        CustomDomains.IsValid(longest).Should().BeTrue();
        CustomDomains.IsValid("c" + longest).Should().BeFalse();
    }

    [Theory]
    [InlineData("  Status.Example.COM ", "status.example.com")]
    [InlineData("status.example.com.", "status.example.com")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void A_name_is_compared_in_lower_case_without_spaces_or_a_final_dot(string? typed, string expected)
    {
        CustomDomains.Normalize(typed).Should().Be(expected);
    }

    [Theory]
    [InlineData("app.pingwatch.com", true)]
    [InlineData("status.app.pingwatch.com", true)]
    [InlineData("status.pingwatch.com", false)]
    [InlineData("status.notapp.pingwatch.com", false)]
    [InlineData("xapp.pingwatch.com", false)]
    public void The_apps_own_host_and_names_under_it_are_not_a_customers(string domain, bool own)
    {
        CustomDomains.IsOwn(domain, "app.pingwatch.com").Should().Be(own);
    }

    [Theory]
    [InlineData("status.example.com", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    [InlineData("https://status.example.com", false)]
    [InlineData("example.com", false)]
    public void A_request_may_leave_the_domain_out_or_clear_it(string? domain, bool accepted)
    {
        var result = StatusPageValidator.Instance.Validate(new StatusPageRequest("acme", "Acme", CustomDomain: domain));

        result.IsValid.Should().Be(accepted);
    }
}

public class CustomDomainDnsTests
{
    // The class is internal, so it is reached the way the API reaches it.
    private static ICustomDomainDns DnsFor(string appHost) =>
        new ServiceCollection()
            .AddSingleton(new CustomDomainOptions(appHost))
            .AddAccountServices()
            .BuildServiceProvider()
            .GetRequiredService<ICustomDomainDns>();

    [Fact]
    public async Task A_name_with_one_of_the_apps_addresses_leads_here()
    {
        var dns = DnsFor("localhost");

        // An address written out is its own answer, and localhost includes it.
        (await dns.PointsHereAsync("127.0.0.1", CancellationToken.None)).Should().BeTrue();
    }

    [Theory]
    [InlineData("192.0.2.1")]
    [InlineData("no-such-name.invalid")]
    public async Task A_name_with_other_addresses_or_none_does_not(string domain)
    {
        var dns = DnsFor("localhost");

        (await dns.PointsHereAsync(domain, CancellationToken.None)).Should().BeFalse();
    }
}
