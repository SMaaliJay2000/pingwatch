using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.JsonWebTokens;
using PingWatch.Api.Auth;
using PingWatch.Application.Accounts;
using PingWatch.Application.Auth;

namespace PingWatch.Api.Controllers;

[ApiController]
[Route("api/v1/account")]
[Authorize]
public sealed class AccountController(AccountService accounts, AccountSettingsService settings) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AccountResponse>> Get(CancellationToken cancellationToken) =>
        await accounts.GetAsync(cancellationToken) is { } account
            ? account with { Email = User.FindFirstValue(JwtRegisteredClaimNames.Email) }
            : NotFound();

    [HttpGet("usage")]
    public async Task<ActionResult<UsageResponse>> GetUsage(CancellationToken cancellationToken) =>
        await accounts.GetUsageAsync(cancellationToken) is { } usage ? usage : NotFound();

    [HttpPut]
    public async Task<IActionResult> Update(UpdateAccountRequest request, CancellationToken cancellationToken)
    {
        await settings.UpdateProfileAsync(request, cancellationToken);
        return NoContent();
    }

    /// <summary>Signs out everywhere else, and keeps the caller signed in with new tokens.</summary>
    [HttpPost("password")]
    [EnableRateLimiting(RateLimitPolicies.Password)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<AccessTokenResponse>> ChangePassword(
        ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var session = await settings.ChangePasswordAsync(UserId, request, cancellationToken);
        RefreshCookie.Set(Response, session.RefreshToken);

        return session.AccessToken;
    }

    // A POST, because a DELETE with a body is dropped by some proxies and clients.
    [HttpPost("delete")]
    [EnableRateLimiting(RateLimitPolicies.Password)]
    public async Task<IActionResult> Delete(DeleteAccountRequest request, CancellationToken cancellationToken)
    {
        await settings.DeleteAsync(UserId, request, cancellationToken);
        RefreshCookie.Clear(Response);

        return NoContent();
    }

    private Guid UserId => Guid.Parse(User.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
}