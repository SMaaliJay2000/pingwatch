using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PingWatch.Application.StatusPages;

namespace PingWatch.Api.Controllers;

// A page of another account is "not found", so its existence isn't revealed.
[ApiController]
[Route("api/v1/status-pages")]
[Authorize]
public sealed class StatusPagesController(StatusPageService pages) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<StatusPageResponse>> List(CancellationToken cancellationToken) =>
        pages.ListAsync(cancellationToken);

    [HttpPost]
    public async Task<ActionResult<StatusPageResponse>> Create(
        StatusPageRequest request, CancellationToken cancellationToken)
    {
        var page = await pages.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = page.Id }, page);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<StatusPageResponse>> Get(Guid id, CancellationToken cancellationToken) =>
        OrNotFound(await pages.GetAsync(id, cancellationToken));

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<StatusPageResponse>> Update(
        Guid id, StatusPageRequest request, CancellationToken cancellationToken) =>
        OrNotFound(await pages.UpdateAsync(id, request, cancellationToken));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await pages.DeleteAsync(id, cancellationToken) ? NoContent() : NotFound();

    private ActionResult<StatusPageResponse> OrNotFound(StatusPageResponse? page) =>
        page is null ? NotFound() : page;
}