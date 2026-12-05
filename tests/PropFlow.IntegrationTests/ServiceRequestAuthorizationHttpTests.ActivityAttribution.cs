using System.Net;
using Microsoft.Extensions.DependencyInjection;
using PropFlow.Modules.ServiceRequests.Contracts;
using PropFlow.Modules.ServiceRequests.Application.ReviewManagerServiceRequests;
using PropFlow.Web.Client.Features.ServiceRequests.Services;

namespace PropFlow.IntegrationTests;

public sealed partial class ServiceRequestAuthorizationHttpTests
{
    [Fact]
    public async Task Resident_rework_keeps_actual_actor_and_title_in_manager_history()
    {
        var id = await Start();
        await Call(staffB, id, "complete", Work);
        await Call(staffB, id, "evidence");
        await Call(manager, id, "resolution/approve", Resolution);
        var before = await Read(id);
        using var response = await Send(residentA.Client, "resident", id, "completion",
            new ResidentCompletionDecision(before.ResolvedAt!.Value, false, "Van còn rỉ nước, cần kiểm tra lại"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var scope = host.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IManagerServiceRequestStore>();
        var history = await store.GetActivitiesAsync(id, default);
        var resident = Assert.Single(history, x => x.ActivityType == "REWORK_REQUESTED");
        Assert.Equal(residentA.Id, resident.PerformedBy);
        Assert.Equal("SUBMITTED", resident.ToStatus);
        Assert.Equal("Cư dân yêu cầu làm lại", resident.Title);
        Assert.Equal(resident.Title, ServiceRequestActivityPresentation.Label(resident));
        Assert.Equal("Nội dung cư dân gửi", ServiceRequestActivityPresentation.ContentHeading(resident));
        var staff = Assert.Single(history, x => x.ActivityType == "WORK_RESULT_ADDED");
        Assert.Equal(staffB.Id, staff.PerformedBy);
        Assert.Equal("Kết quả Staff gửi", ServiceRequestActivityPresentation.ContentHeading(staff));
        var managerActivity = Assert.Single(history, x => x.ActivityType == "RESOLVED");
        Assert.Equal(manager.Id, managerActivity.PerformedBy);
        Assert.Equal("Nội dung Manager gửi", ServiceRequestActivityPresentation.ContentHeading(managerActivity));
    }
}
