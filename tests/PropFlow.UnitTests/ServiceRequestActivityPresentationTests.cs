using PropFlow.Modules.ServiceRequests.Contracts;
using PropFlow.Web.Client.Features.ServiceRequests.Services;

namespace PropFlow.UnitTests;

public sealed class ServiceRequestActivityPresentationTests
{
    private static ManagerServiceRequestActivityItem Activity(string type, string? to = null, string? title = null, string? from = null) =>
        new(Guid.NewGuid(), type, from, to, title, "Nội dung", null, Guid.NewGuid(), DateTimeOffset.UtcNow);

    [Theory]
    [InlineData("CREATED", null, "RESIDENT")]
    [InlineData("REWORK_REQUESTED", "SUBMITTED", "RESIDENT")]
    [InlineData("REWORK_REQUESTED", "IN_PROGRESS", "MANAGER")]
    [InlineData("MANAGER_REVIEWED", null, "MANAGER")]
    [InlineData("ASSIGNED", null, "MANAGER")]
    [InlineData("REASSIGNED", null, "MANAGER")]
    [InlineData("PROPERTY_CONTEXT_ASSOCIATED", null, "MANAGER")]
    [InlineData("RESOLVED", null, "MANAGER")]
    [InlineData("WORK_RESULT_ADDED", null, "STAFF")]
    [InlineData("PROGRESS_UPDATED", null, "STAFF")]
    [InlineData("ADDITIONAL_COST_PROPOSED", null, "STAFF")]
    [InlineData("ADDITIONAL_COST_MANAGER_APPROVED", null, "MANAGER")]
    [InlineData("ADDITIONAL_COST_ACCEPTED", null, "RESIDENT")]
    [InlineData("ADDITIONAL_COST_REJECTED", "CANCELLED", "RESIDENT")]
    public void Workflow_actor_is_not_the_current_viewer_or_assignee(string type, string? to, string role)
    {
        var item = Activity(type, to);
        Assert.Equal(role, ServiceRequestActivityPresentation.ActorRole(item));
        if (type != "WORK_RESULT_ADDED") Assert.DoesNotContain("Kết quả Staff", ServiceRequestActivityPresentation.ContentHeading(item));
        Assert.Equal(type == "WORK_RESULT_ADDED", ServiceRequestActivityPresentation.IsWorkResult(item));
    }

    [Fact]
    public void Resident_and_manager_rework_are_distinct_even_without_legacy_titles()
    {
        var resident = Activity("REWORK_REQUESTED", "SUBMITTED");
        var manager = Activity("REWORK_REQUESTED", "IN_PROGRESS");
        Assert.Equal("Cư dân yêu cầu làm lại", ServiceRequestActivityPresentation.Label(resident));
        Assert.Equal("Nội dung cư dân gửi", ServiceRequestActivityPresentation.ContentHeading(resident));
        Assert.Equal("Manager yêu cầu xử lý lại", ServiceRequestActivityPresentation.Label(manager));
        Assert.Equal("Nội dung Manager gửi", ServiceRequestActivityPresentation.ContentHeading(manager));
    }

    [Theory]
    [InlineData("Cư dân đã nghiệm thu", "RESIDENT")]
    [InlineData("Ban Quản lý đã đóng yêu cầu", "MANAGER")]
    public void Closing_uses_the_recorded_workflow_title(string title, string role)
    {
        var activity = Activity("CLOSED", "CLOSED", title);
        Assert.Equal(title, ServiceRequestActivityPresentation.Label(activity));
        Assert.Equal(role, ServiceRequestActivityPresentation.ActorRole(activity));
    }

    [Theory]
    [InlineData("CLOSED")]
    [InlineData("REWORK_REQUESTED")]
    [InlineData("STATUS_CHANGED")]
    [InlineData("LEGACY_UNKNOWN")]
    public void Ambiguous_legacy_events_do_not_guess_an_actor(string type)
    {
        var activity = Activity(type) with { PerformedBy = null };
        Assert.Null(ServiceRequestActivityPresentation.ActorRole(activity));
        Assert.Equal("Nội dung cập nhật", ServiceRequestActivityPresentation.ContentHeading(activity));
    }

    [Fact]
    public void Persisted_title_and_staff_result_semantics_are_preserved()
    {
        var activity = Activity("WORK_RESULT_ADDED", title: "Staff xác nhận hoàn thành công việc");
        Assert.Equal(activity.Title, ServiceRequestActivityPresentation.Label(activity));
        Assert.Equal("Kết quả Staff gửi", ServiceRequestActivityPresentation.ContentHeading(activity));
        Assert.Equal("STAFF", ServiceRequestActivityPresentation.ActorRole(Activity("STATUS_CHANGED", "IN_PROGRESS", from: "ASSIGNED")));
    }
}
