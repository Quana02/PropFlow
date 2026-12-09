using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PropFlow.Modules.PropertyAssets.Application.Parking;
using PropFlow.Modules.PropertyAssets.Contracts;
using PropFlow.Modules.PropertyAssets.Domain.Parking;
using PropFlow.Modules.PropertyAssets.Infrastructure.Parking;

namespace PropFlow.Modules.PropertyAssets.Presentation.Controllers;

[ApiController, Route("api/v1")]
public sealed class ParkingSalesController(ParkingSales sales) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [Authorize(Roles = "RESIDENT"), HttpGet("resident/parking-purchases")]
    public Task<IActionResult> Mine(CancellationToken ct) => Run(() => sales.ListAsync("RESIDENT", Actor, ct));

    [Authorize(Roles = "RESIDENT"), HttpPost("resident/parking-areas/{id:guid}/purchases")]
    public Task<IActionResult> Buy(Guid id, BuyParkingSpace input, CancellationToken ct) => Run(() => sales.RequestAsync(id, input, Actor, ct));

    [Authorize(Roles = "RESIDENT"), HttpPost("resident/parking-purchases/{id:guid}/cancel")]
    public Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Run(() => sales.CancelAsync(id, Actor, ct));

    [Authorize(Roles = "RESIDENT"), HttpPost("resident/parking-purchases/{id:guid}/renew")]
    public Task<IActionResult> RenewUsage(Guid id, CancellationToken ct) => Run(() => sales.RequestRenewalAsync(id, Actor, ct));

    [Authorize(Roles = "RESIDENT"), HttpPut("resident/parking-purchases/{id:guid}/vehicle")]
    public Task<IActionResult> Vehicle(Guid id, ParkingVehicleInput input, CancellationToken ct) =>
        Run(() => sales.RegisterVehicleAsync(id, Actor, input.Plate, ct));

    [Authorize(Policy = PropertyAssetsAuthorizationPolicies.Manage), HttpPut("parking-areas/{area:guid}/spaces/{id:guid}/sale")]
    public async Task<IActionResult> Listing(Guid area, Guid id, ConfigureParkingSale input, CancellationToken ct)
    {
        try { await sales.ConfigureAsync(area, id, input, Actor, ct); return NoContent(); }
        catch (ParkingFailure failure) { return Failure(failure); }
    }

    [Authorize(Policy = PropertyAssetsAuthorizationPolicies.Manage), HttpGet("parking-purchases")]
    public Task<IActionResult> ManagerList(CancellationToken ct) => Run(() => sales.ListAsync("MANAGER", Actor, ct));

    [Authorize(Policy = PropertyAssetsAuthorizationPolicies.Manage), HttpPut("parking-areas/{area:guid}/spaces/{id:guid}/offer")]
    public async Task<IActionResult> UpdateOffer(Guid area, Guid id, UpdateParkingOffer input, CancellationToken ct)
    {
        try { await sales.ConfigureOfferAsync(area, id, input, Actor, ct); return NoContent(); }
        catch (ParkingFailure failure) { return Failure(failure); }
    }

    [Authorize(Policy = PropertyAssetsAuthorizationPolicies.Manage), HttpGet("parking-purchases/staff-options")]
    public Task<IActionResult> StaffOptions(CancellationToken ct) => Run(() => sales.StaffAsync(ct));

    [Authorize(Policy = PropertyAssetsAuthorizationPolicies.Manage), HttpPut("parking-purchases/{id:guid}/staff")]
    public Task<IActionResult> Assign(Guid id, AssignParkingStaff input, CancellationToken ct) =>
        Run(() => sales.AssignAsync(id, Actor, input.StaffUserId, ct));

    [Authorize(Roles = "ADMIN"), HttpGet("admin/parking-purchases")]
    public Task<IActionResult> AdminList(CancellationToken ct) => Run(() => sales.ListAsync("ADMIN", Actor, ct));

    [Authorize(Roles = "ADMIN"), HttpPost("admin/parking-purchases/{id:guid}/approve")]
    public Task<IActionResult> ApproveUsage(Guid id, CancellationToken ct) => Run(() => sales.ApproveUsageAsync(id, Actor, ct));

    [Authorize(Roles = "ADMIN"), HttpPost("admin/parking-purchases/{id:guid}/deposit-resolution")]
    public Task<IActionResult> RecordDepositResolution(Guid id, ResolveParkingDeposit input, CancellationToken ct) =>
        Run(() => sales.ResolveDepositAsync(id, Actor, input, ct));

    [Authorize(Roles = "ADMIN"), HttpPost("admin/parking-purchases/{id:guid}/invoice")]
    public Task<IActionResult> SendInvoice(Guid id, CancellationToken ct) => Run(() => sales.IssueAndSendInvoiceAsync(id, Actor, ct));

    [Authorize(Roles = "ADMIN"), HttpPost("admin/parking-purchases/{id:guid}/reject")]
    public Task<IActionResult> Reject(Guid id, ParkingPurchaseDecision input, CancellationToken ct) =>
        Run(() => sales.RejectAsync(id, Actor, input.Reason, ct));

    [Authorize(Roles = "ADMIN"), HttpPut("admin/parking-purchases/{id:guid}/contract")]
    [Consumes("multipart/form-data"), RequestSizeLimit(ParkingWorkspace.MaxFileBytes + 65536)]
    public Task<IActionResult> CreateContract(Guid id, IFormFile file, CancellationToken ct) => Run(async () =>
    {
        if (file.Length > ParkingWorkspace.MaxFileBytes)
            throw new ParkingFailure(413, "parking_file_too_large", "PDF tối đa 8 MB.");
        await using var stream = file.OpenReadStream();
        return await sales.SignAsync(id, Actor, ct, stream);
    });

    [Authorize(Roles = "ADMIN"), HttpPost("admin/parking-purchases/{id:guid}/contract")]
    public Task<IActionResult> StartSigning(Guid id, CancellationToken ct) => Run(() => sales.SignAsync(id, Actor, ct));

    [Authorize(Policy = PropertyAssetsAuthorizationPolicies.ParkingOperations), HttpGet("staff/parking-purchases")]
    public Task<IActionResult> StaffList(CancellationToken ct) => Run(() => sales.ListAsync("STAFF", Actor, ct));

    [Authorize(Policy = PropertyAssetsAuthorizationPolicies.ParkingOperations), HttpPost("staff/parking-purchases/{id:guid}/operations")]
    public Task<IActionResult> Operate(Guid id, ParkingOperationInput input, CancellationToken ct) =>
        Run(() => sales.OperateAsync(id, Actor, input, ct));

    private async Task<IActionResult> Run<T>(Func<Task<T>> action)
    {
        try { return Ok(await action()); }
        catch (ParkingFailure failure) { return Failure(failure); }
    }

    private IActionResult Failure(ParkingFailure failure)
    {
        var problem = new ProblemDetails { Status = failure.Status, Title = failure.Message };
        problem.Extensions["code"] = failure.Code;
        problem.Extensions["traceId"] = HttpContext.TraceIdentifier;
        return StatusCode(failure.Status, problem);
    }
}
