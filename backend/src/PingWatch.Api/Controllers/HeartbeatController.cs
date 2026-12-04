using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PingWatch.Api.Auth;
using PingWatch.Application.Checks;

namespace PingWatch.Api.Controllers;

// The address a monitored job calls. There is no sign-in: the secret token in it is the permission,
// and all it permits is saying "the job ran". Outside /api/v1 to keep the address short.
[ApiController]
[Route("hb/{token}")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Heartbeat)]
public sealed class HeartbeatController(CheckResultProcessor results) : ControllerBase
{
    // GET for the plainest curl or wget; POST for tools that only send that. No body is read.
    [HttpGet]
    [HttpPost]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Ping(string token, CancellationToken cancellationToken) =>
        await results.PingAsync(token, cancellationToken) ? Content("OK", "text/plain") : NotFound();
}