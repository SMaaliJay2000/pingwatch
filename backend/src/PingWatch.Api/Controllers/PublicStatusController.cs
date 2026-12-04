using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using PingWatch.Application.StatusPages;

namespace PingWatch.Api.Controllers;

[ApiController]
[Route("api/v1/public/status")]
[AllowAnonymous]
public sealed class PublicStatusController(PublicStatusService status) : ControllerBase
{
    public const string CachePolicy = "public-status";

    /// <summary>An unpublished page is "not found", like one that never existed.</summary>
    [HttpGet("{slug}")]
    [OutputCache(PolicyName = CachePolicy)]
    public async Task<ActionResult<PublicStatusResponse>> Get(string slug, CancellationToken cancellationToken)
    {
        var page = await status.GetAsync(slug, cancellationToken);
        return page is null ? NotFound() : page;
    }

    /// <summary>
    /// The page at a customer's own domain. Unknown, unpublished and downgraded all look the same.
    /// </summary>
    [HttpGet("host/{domain}")]
    [OutputCache(PolicyName = CachePolicy)]
    public async Task<ActionResult<PublicStatusResponse>> GetByDomain(
        string domain, CancellationToken cancellationToken)
    {
        var page = await status.GetByDomainAsync(domain, cancellationToken);
        return page is null ? NotFound() : page;
    }
}