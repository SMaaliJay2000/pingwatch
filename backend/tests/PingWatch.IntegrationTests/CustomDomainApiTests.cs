using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PingWatch.Application.StatusPages;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

// Each test uses its own names, so the 30 second cache of public pages can't leak between tests.
[Collection(ApiCollection.Name)]
public class CustomDomainApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/status-pages";

    private static string NewDomain() => $"status-{Guid.NewGuid():N}.example.com";

    private static string NewSlug() => $"page-{Guid.NewGuid():N}";

    private static string HostUrl(string domain) => $"/api/v1/public/status/host/{domain}";

    private static string AskUrl(string? domain) => $"/internal/custom-domain?domain={domain}";

    /// <summary>The API, with a DNS that answers as the test says. Without a rule, every name leads here.</summary>
    private sealed class FakeDns(Func<string, bool>? leadsHere = null) : ICustomDomainDns
    {
        public ConcurrentQueue<string> Asked { get; } = new();

        public Task<bool> PointsHereAsync(string domain, CancellationToken cancellationToken)
        {
            Asked.Enqueue(domain);
            return Task.FromResult(leadsHere?.Invoke(domain) ?? true);
        }
    }

    private WebApplicationFactory<Program> HostWith(FakeDns dns) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ICustomDomainDns>();
            services.AddSingleton<ICustomDomainDns>(dns);
        }));

    private static HttpClient ClientOn(WebApplicationFactory<Program> host, TestUser? user = null)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        client.DefaultRequestHeaders.Authorization = user?.Client.DefaultRequestHeaders.Authorization;

        return client;
    }

    private static object Page(string? domain, string? slug = null, bool? isPublic = null, string title = "Acme") =>
        new { slug = slug ?? NewSlug(), title, isPublic, customDomain = domain };

    private static async Task<JsonElement> CreateAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync(Url, body);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        return await response.JsonAsync();
    }

    private static string PageUrl(JsonElement page) => $"{Url}/{page.GetProperty("id").GetGuid()}";

    [Fact]
    public async Task A_pro_account_can_use_a_domain_that_leads_here()
    {
        var dns = new FakeDns();
        using var host = HostWith(dns);
        var user = await factory.NewUserAsync(PlanTier.Pro);
        var domain = NewDomain();

        var page = await CreateAsync(ClientOn(host, user), Page($"  {domain.ToUpperInvariant()}. "));

        page.String("customDomain").Should().Be(domain);
        dns.Asked.Should().Equal(domain);
        (await ClientOn(host, user).GetJsonAsync(PageUrl(page))).String("customDomain").Should().Be(domain);
    }

    [Fact]
    public async Task A_domain_that_does_not_lead_here_is_not_saved_and_the_answer_says_what_to_do()
    {
        using var host = HostWith(new FakeDns(_ => false));
        var user = await factory.NewUserAsync(PlanTier.Pro);
        var client = ClientOn(host, user);
        var domain = NewDomain();

        var response = await client.PostAsJsonAsync(Url, Page(domain));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var message = (await response.JsonAsync()).GetProperty("errors").Array("customDomain").Single().GetString();
        message.Should().Contain(domain).And.Contain("CNAME").And.Contain("app.test");
        (await client.GetJsonAsync(Url)).GetArrayLength().Should().Be(0);

        // The same for an existing page: it keeps what it had.
        var page = await CreateAsync(client, Page(null));
        (await client.PutAsJsonAsync(PageUrl(page), Page(domain))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetJsonAsync(PageUrl(page))).IsNull("customDomain").Should().BeTrue();
    }

    [Fact]
    public async Task Other_plans_are_refused_before_any_lookup()
    {
        var dns = new FakeDns();
        using var host = HostWith(dns);
        var user = await factory.NewUserAsync(PlanTier.Starter);

        var response = await ClientOn(host, user).PostAsJsonAsync(Url, Page(NewDomain()));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await response.JsonAsync();
        problem.String("code").Should().Be("plan_limit");
        problem.String("detail").Should().Be("Your own domain is part of the Pro plan.");
        dns.Asked.Should().BeEmpty();
    }

    [Theory]
    [InlineData("https://status.example.com")]
    [InlineData("example.com")]
    [InlineData("192.168.1.10")]
    [InlineData("status.example.com/page")]
    [InlineData("*.example.com")]
    public async Task A_name_that_is_not_a_host_name_is_refused(string domain)
    {
        var dns = new FakeDns();
        using var host = HostWith(dns);
        var user = await factory.NewUserAsync(PlanTier.Pro);

        var response = await ClientOn(host, user).PostAsJsonAsync(Url, Page(domain));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.JsonAsync()).GetProperty("errors").TryGetProperty("customDomain", out _).Should().BeTrue();
        dns.Asked.Should().BeEmpty();
    }

    [Theory]
    [InlineData("status.app.test")]
    [InlineData("deep.status.app.test")]
    public async Task The_apps_own_address_cannot_be_used(string domain)
    {
        var dns = new FakeDns();
        using var host = HostWith(dns);
        var user = await factory.NewUserAsync(PlanTier.Pro);

        var response = await ClientOn(host, user).PostAsJsonAsync(Url, Page(domain));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        dns.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task A_domain_in_use_by_another_account_is_taken()
    {
        using var host = HostWith(new FakeDns());
        var owner = await factory.NewUserAsync(PlanTier.Pro);
        var domain = NewDomain();
        await CreateAsync(ClientOn(host, owner), Page(domain));

        var other = await factory.NewUserAsync(PlanTier.Pro);
        var client = ClientOn(host, other);
        var response = await client.PostAsJsonAsync(Url, Page(domain.ToUpperInvariant()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.JsonAsync()).GetProperty("errors").Array("customDomain").Single().GetString()
            .Should().Contain("already");
        // Nothing was used up, and an existing page can't take it either.
        var own = await CreateAsync(client, Page(null));
        (await client.PutAsJsonAsync(PageUrl(own), Page(domain))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // The owner can save the page again with its own domain.
        var mine = (await ClientOn(host, owner).GetJsonAsync(Url)).EnumerateArray().Single();
        (await ClientOn(host, owner).PutAsJsonAsync(PageUrl(mine), Page(domain, mine.String("slug"))))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Leaving_the_domain_out_keeps_it_and_an_empty_one_removes_it()
    {
        var dns = new FakeDns();
        using var host = HostWith(dns);
        var user = await factory.NewUserAsync(PlanTier.Pro);
        var client = ClientOn(host, user);
        var domain = NewDomain();
        var page = await CreateAsync(client, Page(domain));
        var slug = page.String("slug");

        // Without the property at all, as other API clients may send it.
        var kept = await client.PutAsJsonAsync(PageUrl(page), new { slug, title = "Renamed" });
        (await kept.JsonAsync()).String("customDomain").Should().Be(domain);
        // The same domain again is not looked up again.
        (await client.PutAsJsonAsync(PageUrl(page), Page(domain, slug))).StatusCode.Should().Be(HttpStatusCode.OK);
        dns.Asked.Should().Equal(domain);

        var removed = await client.PutAsJsonAsync(PageUrl(page), Page("", slug));
        (await removed.JsonAsync()).IsNull("customDomain").Should().BeTrue();
        (await factory.CreateApiClient().GetAsync(HostUrl(domain))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task After_a_downgrade_the_page_keeps_its_domain_and_can_be_edited_but_the_domain_stops_working()
    {
        var dns = new FakeDns();
        using var host = HostWith(dns);
        var user = await factory.NewUserAsync(PlanTier.Pro);
        var client = ClientOn(host, user);
        var domain = NewDomain();
        var page = await CreateAsync(client, Page(domain));
        (await client.GetAsync(AskUrl(domain))).StatusCode.Should().Be(HttpStatusCode.OK);

        await factory.SetPlanAsync(user.AccountId, PlanTier.Starter);

        (await client.GetAsync(AskUrl(domain))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Not asked before, so this isn't an answer from the cache.
        (await client.GetAsync(HostUrl(domain))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var edit = await client.PutAsJsonAsync(PageUrl(page), Page(domain, page.String("slug"), title: "Renamed"));
        edit.StatusCode.Should().Be(HttpStatusCode.OK, await edit.Content.ReadAsStringAsync());
        (await edit.JsonAsync()).String("customDomain").Should().Be(domain);
        // The page itself is still there at its address.
        (await client.GetAsync($"/api/v1/public/status/{page.String("slug")}")).StatusCode.Should().Be(HttpStatusCode.OK);
        // Only the domain can be taken off, and changing to a new one is refused.
        (await client.PutAsJsonAsync(PageUrl(page), Page(NewDomain(), page.String("slug"))))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await factory.SetPlanAsync(user.AccountId, PlanTier.Pro);
        (await client.GetAsync(AskUrl(domain))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_published_page_is_shown_at_its_domain_to_anyone()
    {
        using var host = HostWith(new FakeDns());
        var user = await factory.NewUserAsync(PlanTier.Pro);
        var monitor = await user.CreateMonitorAsync();
        var domain = NewDomain();
        var response = await ClientOn(host, user).PostAsJsonAsync(Url, new
        {
            slug = NewSlug(),
            title = "Acme status",
            customDomain = domain,
            monitors = new[] { new { monitorId = monitor, displayName = "Website" } },
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        // Signed out, and written the way a browser may send it.
        var page = await factory.CreateApiClient().GetJsonAsync(HostUrl(domain.ToUpperInvariant()));

        page.String("title").Should().Be("Acme status");
        page.Array("monitors").Select(m => m.String("name")).Should().Equal("Website");
        // Nothing that says whose it is.
        page.GetRawText().Should().NotContain(user.AccountId.ToString());
    }

    [Fact]
    public async Task A_hidden_page_unknown_domain_or_odd_name_is_not_found_and_gets_no_certificate()
    {
        using var host = HostWith(new FakeDns());
        var user = await factory.NewUserAsync(PlanTier.Pro);
        var hidden = NewDomain();
        await CreateAsync(ClientOn(host, user), Page(hidden, isPublic: false));
        var visitor = factory.CreateApiClient();

        foreach (var domain in new[] { hidden, NewDomain(), "example.com", "192.168.1.10", "", null })
        {
            (await visitor.GetAsync(AskUrl(domain))).StatusCode.Should().Be(HttpStatusCode.NotFound, $"for {domain}");
        }

        (await visitor.GetAsync(HostUrl(hidden))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await visitor.GetAsync("/internal/custom-domain")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_page_once_published_gets_a_certificate_only_while_it_is()
    {
        using var host = HostWith(new FakeDns());
        var user = await factory.NewUserAsync(PlanTier.Pro);
        var client = ClientOn(host, user);
        var domain = NewDomain();
        var page = await CreateAsync(client, Page(domain));
        var visitor = factory.CreateApiClient();
        (await visitor.GetAsync(AskUrl(domain))).StatusCode.Should().Be(HttpStatusCode.OK);

        await client.PutAsJsonAsync(PageUrl(page), new { slug = page.String("slug"), title = "Acme", isPublic = false });
        (await visitor.GetAsync(AskUrl(domain))).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await client.PutAsJsonAsync(PageUrl(page), new { slug = page.String("slug"), title = "Acme", isPublic = true });
        (await visitor.GetAsync(AskUrl(domain))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.DeleteAsync(PageUrl(page))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await visitor.GetAsync(AskUrl(domain))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
