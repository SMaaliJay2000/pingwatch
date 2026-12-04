using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PingWatch.Api.Auth;
using PingWatch.Application.Alerts;

namespace PingWatch.Api.Controllers;

// A channel of another account is "not found", so its existence isn't revealed.
// Create, update and test can send a message to someone, so they are rate limited.
[ApiController]
[Route("api/v1/channels")]
[Authorize]
public sealed class ChannelsController(ChannelService channels) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ChannelResponse>> List(CancellationToken cancellationToken) =>
        channels.ListAsync(cancellationToken);

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.ChannelSend)]
    public async Task<ActionResult<ChannelResponse>> Create(
        ChannelRequest request, CancellationToken cancellationToken)
    {
        var channel = await channels.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = channel.Id }, channel);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ChannelResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        OrNotFound(await channels.GetAsync(id, cancellationToken));

    [HttpPut("{id:guid}")]
    [EnableRateLimiting(RateLimitPolicies.ChannelSend)]
    public async Task<ActionResult<ChannelResponse>> Update(
        Guid id, ChannelRequest request, CancellationToken cancellationToken) =>
        OrNotFound(await channels.UpdateAsync(id, request, cancellationToken));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await channels.DeleteAsync(id, cancellationToken) ? NoContent() : NotFound();

    /// <summary>Tries a channel as typed, without saving it. It answers as a saved channel's test does.</summary>
    [HttpPost("test")]
    [EnableRateLimiting(RateLimitPolicies.ChannelSend)]
    public Task<ChannelTestResponse> TestUnsaved(ChannelRequest request, CancellationToken cancellationToken) =>
        channels.TestUnsavedAsync(request, cancellationToken);

    /// <summary>200 either way: the body says whether the sample alert got through, and why not.</summary>
    [HttpPost("{id:guid}/test")]
    [EnableRateLimiting(RateLimitPolicies.ChannelSend)]
    public async Task<ActionResult<ChannelTestResponse>> Test(Guid id, CancellationToken cancellationToken) =>
        OrNotFound(await channels.TestAsync(id, cancellationToken));

    /// <summary>For a Telegram channel: a new link to press Start from, when the last one has expired.</summary>
    [HttpPost("{id:guid}/telegram-link")]
    [EnableRateLimiting(RateLimitPolicies.ChannelSend)]
    public async Task<ActionResult<ChannelResponse>> NewTelegramLink(Guid id, CancellationToken cancellationToken) =>
        OrNotFound(await channels.NewTelegramLinkAsync(id, cancellationToken));

    /// <summary>Opened from the confirmation email, by someone who may have no account.</summary>
    [HttpPost("verify")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.AuthEmail)]
    public async Task<IActionResult> Verify(VerifyChannelRequest request, CancellationToken cancellationToken) =>
        await channels.VerifyAsync(request, cancellationToken)
            ? NoContent()
            : Problem(
                title: "The link is invalid or has expired.", statusCode: StatusCodes.Status400BadRequest);

    private ActionResult<T> OrNotFound<T>(T? value) where T : class => value is null ? NotFound() : value;
}