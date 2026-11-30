using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PingWatch.Api.Auth;
using PingWatch.Application.Billing;

namespace PingWatch.Api.Controllers;

// Requests that call the payment provider are rate limited.
[ApiController]
[Route("api/v1/billing")]
[Authorize]
public sealed class BillingController(
    BillingService billing,
    BillingWebhookService webhooks,
    IBillingProvider provider) : ControllerBase
{
    private const string SignatureHeader = "Paddle-Signature";

    [HttpGet]
    public Task<BillingResponse> Get(CancellationToken cancellationToken) =>
        billing.GetAsync(cancellationToken);

    [HttpPost("checkout")]
    [EnableRateLimiting(RateLimitPolicies.Billing)]
    public Task<CheckoutResponse> Checkout(PlanChoice choice, CancellationToken cancellationToken) =>
        billing.CheckoutAsync(choice, cancellationToken);

    [HttpPost("change/preview")]
    [EnableRateLimiting(RateLimitPolicies.Billing)]
    public Task<ChangePreviewResponse> PreviewChange(PlanChoice choice, CancellationToken cancellationToken) =>
        billing.PreviewChangeAsync(choice, cancellationToken);

    /// <summary>202: the plan changes here once the provider's webhook arrives.</summary>
    [HttpPost("change")]
    [EnableRateLimiting(RateLimitPolicies.Billing)]
    public async Task<IActionResult> Change(PlanChoice choice, CancellationToken cancellationToken)
    {
        await billing.ChangePlanAsync(choice, cancellationToken);
        return Accepted();
    }

    [HttpPost("portal")]
    [EnableRateLimiting(RateLimitPolicies.Billing)]
    public Task<PortalResponse> Portal(CancellationToken cancellationToken) =>
        billing.PortalAsync(cancellationToken);

    /// <summary>
    /// Called by the provider. The signature is the only proof of who is calling, so it is
    /// checked over the body exactly as sent, before anything reads it.
    /// </summary>
    [HttpPost("webhook")]
    [AllowAnonymous]
    [RequestSizeLimit(256 * 1024)]
    public async Task<IActionResult> Webhook(CancellationToken cancellationToken)
    {
        if (!provider.IsConfigured)
        {
            return Problem(
                title: "Billing isn't set up on this server.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(cancellationToken);

        if (provider.ReadWebhook(body, Request.Headers[SignatureHeader]) is not { } webhook)
        {
            return Problem(title: "The signature isn't valid.", statusCode: StatusCodes.Status401Unauthorized);
        }

        await webhooks.HandleAsync(webhook, cancellationToken);
        return Ok();
    }
}