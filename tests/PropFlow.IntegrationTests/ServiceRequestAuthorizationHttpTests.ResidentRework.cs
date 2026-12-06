using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PropFlow.Modules.Billing.Infrastructure.Persistence;
using PropFlow.Modules.Payments.Contracts;
using PropFlow.Modules.ServiceRequests.Contracts;
using PropFlow.Modules.ServiceRequests.Domain.ServiceRequests;
using PropFlow.Modules.ServiceRequests.Domain.ServiceRequestActivities;
using PropFlow.Modules.ServiceRequests.Infrastructure.Persistence;

namespace PropFlow.IntegrationTests;

public sealed partial class ServiceRequestAuthorizationHttpTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Resident_rework_before_payment_starts_fresh_staff_round(bool charged, bool sameStaff)
    {
        var id = await Start();
        if (charged)
        {
            var proposal = await Call(staffB, id, "additional-cost", new ProposeAdditionalCostRequest(30_000, "Vật tư kiểm tra"));
            var proposalId = proposal.GetProperty("proposalId").GetGuid();
            await Call(manager, id, "additional-cost/approve", new ApproveAdditionalCostProposalRequest(proposalId));
            await Call(residentA, id, "additional-cost/response", new RespondAdditionalCostRequest(proposalId, true));
        }
        await Call(staffB, id, "complete", charged ? Work with { AdditionalCost = 30_000, AdditionalCostNote = "Vật tư kiểm tra" } : Work);
        await Call(staffB, id, "evidence");
        await Call(manager, id, "resolution/approve", Resolution with { ApprovedAdditionalCost = charged ? 30_000 : 0 });
        var resolved = await Read(id);
        var oldResultId = Assert.Single(resolved.Activities, a => a.ActivityType.ToString() == "WORK_RESULT_ADDED").Id;
        string financialBefore;
        using (var scope = host.Services.CreateScope())
        {
            var bills = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            financialBefore = System.Text.Json.JsonSerializer.Serialize(await bills.Invoices.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync());
        }
        if (charged)
        {
            using var accept = await Send(residentA.Client, "resident", id, "completion", new ResidentCompletionDecision(resolved.ResolvedAt!.Value, true));
            Assert.Equal(HttpStatusCode.Conflict, accept.StatusCode);
        }
        using (var invalid = await Send(residentA.Client, "resident", id, "completion", new ResidentCompletionDecision(resolved.ResolvedAt!.Value, false, "x")))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using (var rework = await Send(residentA.Client, "resident", id, "completion", new ResidentCompletionDecision(resolved.ResolvedAt!.Value, false, "Ống vẫn còn rỉ nước")))
            Assert.Equal(HttpStatusCode.NoContent, rework.StatusCode);
        using (var duplicate = await Send(residentA.Client, "resident", id, "completion", new ResidentCompletionDecision(resolved.ResolvedAt!.Value, false, "Ống vẫn còn rỉ nước")))
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(ServiceRequestStatus.SUBMITTED, (await Read(id)).Status);
        var reopened = await manager.Client.GetFromJsonAsync<ManagerServiceRequestDetailResponse>($"/api/v1/manager/service-requests/{id}");
        Assert.Null(reopened!.AssignedStaffUserId);
        var unassigned = await manager.Client.GetFromJsonAsync<ManagerServiceRequestListResponse>("/api/v1/manager/service-requests?unassignedOnly=true");
        Assert.Contains(unassigned!.Items, x => x.Id == id && x.AssignedStaffUserId is null);
        async Task VerifyPreviousInvoice()
        {
            if (!charged) return;
            var residentView = await residentA.Client.GetFromJsonAsync<ResidentServiceRequestDetailResponse>($"/api/v1/resident/service-requests/{id}");
            Assert.Equal(0, residentView!.ApprovedAdditionalCost);
            Assert.Equal(30_000, residentView.Settlement!.OutstandingAmount);
            Assert.Equal(resolved.ServiceInvoiceId, residentView.Settlement.InvoiceId);
            var payment = await residentA.Client.GetFromJsonAsync<ResidentServiceRequestPaymentView>($"/api/v1/resident/service-requests/{id}/payment");
            Assert.Equal(resolved.ServiceInvoiceId, payment!.InvoiceId);
            Assert.Equal(30_000, payment.OutstandingAmount);
        }
        await VerifyPreviousInvoice();
        await Call(manager, id, "review", new ReviewManagerServiceRequestRequest("Tiếp nhận yêu cầu làm lại"));
        var nextStaff = sameStaff ? staffB : staffA;
        await Call(manager, id, "assignment", new AssignManagerServiceRequestRequest(nextStaff.Id));
        await Call(nextStaff, id, "accept");
        var fresh = await nextStaff.Client.GetFromJsonAsync<StaffServiceRequestDetailResponse>($"/api/v1/staff/service-requests/{resolved.RequestNumber}");
        Assert.Equal("IN_PROGRESS", fresh!.Status);
        Assert.Contains(fresh.Activities, a => a.Id == oldResultId && !a.IsFromCurrentAssignment);
        Assert.DoesNotContain(fresh.Activities, a => a.ActivityType == "WORK_RESULT_ADDED" && a.IsFromCurrentAssignment);
        AssertStaffStep(fresh, 3);
        await Reject(manager, id, "resolution/approve", HttpStatusCode.Conflict, Resolution);
        await Call(nextStaff, id, "progress", Progress);
        await Call(nextStaff, id, "complete", Work);
        AssertStaffStep((await nextStaff.Client.GetFromJsonAsync<StaffServiceRequestDetailResponse>($"/api/v1/staff/service-requests/{resolved.RequestNumber}"))!, 4);
        await Reject(manager, id, "resolution/approve", HttpStatusCode.Conflict, Resolution);
        await Call(nextStaff, id, "evidence");
        var reported = await nextStaff.Client.GetFromJsonAsync<StaffServiceRequestDetailResponse>($"/api/v1/staff/service-requests/{resolved.RequestNumber}");
        var newResult = Assert.Single(reported!.Activities, a => a.ActivityType == "WORK_RESULT_ADDED" && a.IsFromCurrentAssignment);
        Assert.NotEqual(oldResultId, newResult.Id);
        Assert.Contains(reported.Evidence, e => e.ActivityId == newResult.Id);
        AssertStaffStep(reported, 5);
        await Call(manager, id, "resolution/approve", Resolution);
        await VerifyPreviousInvoice();
        using (var scope = host.Services.CreateScope())
        {
            var bills = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            Assert.Equal(financialBefore, System.Text.Json.JsonSerializer.Serialize(await bills.Invoices.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync()));
            var db = scope.ServiceProvider.GetRequiredService<ServiceRequestsDbContext>();
            Assert.Equal(2, await db.ServiceRequestActivities.CountAsync(a => a.ServiceRequestId == id && a.ActivityType == ServiceActivityType.WORK_RESULT_ADDED));
        }
    }

    private static void AssertStaffStep(StaffServiceRequestDetailResponse response, int expected)
    {
        var component = new PropFlow.Web.Client.Features.ServiceRequests.Pages.StaffServiceRequestWork();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        component.GetType().GetMethod("Apply", flags)!.Invoke(component, [response]);
        Assert.Equal(expected, (int)component.GetType().GetField("currentStep", flags)!.GetValue(component)!);
    }
}
