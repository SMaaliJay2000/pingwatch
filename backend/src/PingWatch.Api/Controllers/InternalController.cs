using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PingWatch.Application.StatusPages;

namespace PingWatch.Api.Controllers;

/// <summary>
/// For the reverse proxy only. It lies outside /api, which is all that the proxy forwards from the
/// internet, so only other containers can reach it.
/// </summary>
[ApiController]
[Route("internal")]
[AllowAnonymous]
public sealed class InternalController(PublicStatusService status) : ControllerBase
{
    /// <summary>
    /// Caddy asks before it gets a certificate for a name it has never seen. Without this, anyone
    /// could make it request certificates for any domain, and use up its rate limits.
    /// </summary>
    [HttpGet("custom-domain")]
    public async Task<IActionResult> CustomDomain([FromQuery] string? domain, CancellationToken cancellationToken) =>
        await status.ServesDomainAsync(domain, cancellationToken) ? Ok() : NotFound();
}
