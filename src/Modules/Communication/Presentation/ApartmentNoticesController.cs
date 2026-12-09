using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropFlow.Modules.Communication.Application.ApartmentNotices;
using PropFlow.Modules.Communication.Contracts;

namespace PropFlow.Modules.Communication.Presentation;

[ApiController, Route("api/v1/apartment-notices"), Authorize]
public sealed class ApartmentNoticesController(ApartmentNoticeUseCases notices, IApartmentNoticeStore store,
    IAuthorizationService authorization) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue("sub")!);
    [HttpGet("apartments/{id:guid}/context"), Authorize(Policy = "announcements.publish")]
    public Task<IActionResult> Context(Guid id, CancellationToken ct) => Run(async () => Ok((await notices.AudienceAsync(id, ct)).Context));

    [HttpPost("apartments/{id:guid}"), Authorize(Policy = "announcements.publish")]
    public Task<IActionResult> Send(Guid id, SendApartmentNotice input, CancellationToken ct) =>
        Run(async () => Ok(await notices.SendAsync(id, Actor, input, ct)));

    [HttpGet("apartments/{id:guid}/history"), Authorize(Policy = "announcements.publish")]
    public Task<IActionResult> History(Guid id, int page = 1, CancellationToken ct = default) => Run(async () =>
        page is < 1 or > 100000 ? BadRequest(new ProblemDetails { Title = "Trang lịch sử không hợp lệ." })
            : Ok(await store.HistoryAsync(id, page, ct)));

    [HttpGet("{id:guid}")]
    public Task<IActionResult> Detail(Guid id, CancellationToken ct) => Run(async () =>
    {
        var manager = (await authorization.AuthorizeAsync(User, "announcements.publish")).Succeeded;
        if (!manager && !User.IsInRole("RESIDENT")) return Forbid();
        var detail = await store.DetailAsync(id, Actor, manager, ct);
        return detail is null ? NotFound(new ProblemDetails { Title = "Không tìm thấy thông báo." }) : Ok(detail);
    });

    [HttpPost("{id:guid}/recipients/{recipientId:guid}/retry"), Authorize(Policy = "announcements.publish")]
    public Task<IActionResult> Retry(Guid id, Guid recipientId, CancellationToken ct) => Run(async () =>
    {
        await store.RetryAsync(id, recipientId, ct); return NoContent();
    });

    private async Task<IActionResult> Run(Func<Task<IActionResult>> operation)
    {
        try { return await operation(); }
        catch (ApartmentNoticeFailure ex)
        {
            var problem = new ProblemDetails { Status = ex.Status, Title = "Không thể thực hiện thao tác thông báo", Detail = ex.Message };
            problem.Extensions["code"] = ex.Code; problem.Extensions["traceId"] = HttpContext.TraceIdentifier;
            return StatusCode(ex.Status, problem);
        }
    }
}
