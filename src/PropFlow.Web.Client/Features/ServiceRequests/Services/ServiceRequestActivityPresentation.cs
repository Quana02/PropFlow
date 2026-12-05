using PropFlow.Modules.ServiceRequests.Contracts;

namespace PropFlow.Web.Client.Features.ServiceRequests.Services;

public static class ServiceRequestActivityPresentation
{
    // Prefer the title recorded by the workflow, rather than the viewer's/current assignee's role.
    public static string Label(ManagerServiceRequestActivityItem activity) =>
        !string.IsNullOrWhiteSpace(activity.Title) ? activity.Title : activity.ActivityType switch
        {
            "CREATED" => "Cư dân gửi yêu cầu",
            "MANAGER_REVIEWED" => "Ban Quản lý tiếp nhận",
            "PROPERTY_CONTEXT_ASSOCIATED" => "Đã gắn bối cảnh tài sản",
            "ASSIGNED" => "Ban Quản lý đã phân công",
            "REASSIGNED" => "Ban Quản lý đã điều phối lại",
            "PROGRESS_UPDATED" => "Staff cập nhật tiến độ",
            "WORK_RESULT_ADDED" => "Staff gửi kết quả xử lý",
            "REWORK_REQUESTED" when activity.ToStatus == "SUBMITTED" => "Cư dân yêu cầu làm lại",
            "REWORK_REQUESTED" when activity.ToStatus == "IN_PROGRESS" => "Manager yêu cầu xử lý lại",
            "REWORK_REQUESTED" => "Yêu cầu xử lý lại",
            "RESOLVED" => "Ban Quản lý đã xác nhận kết quả xử lý",
            "CLOSED" => "Đã đóng yêu cầu",
            "ADDITIONAL_COST_PROPOSED" => "Staff gửi báo giá",
            "ADDITIONAL_COST_MANAGER_APPROVED" => "Manager duyệt và gửi cư dân",
            "ADDITIONAL_COST_ACCEPTED" => "Cư dân đồng ý phí",
            "ADDITIONAL_COST_REJECTED" => "Cư dân từ chối phí",
            _ => "Cập nhật trạng thái"
        };

    public static bool IsWorkResult(ManagerServiceRequestActivityItem activity) => activity.ActivityType == "WORK_RESULT_ADDED";

    public static string ContentHeading(ManagerServiceRequestActivityItem activity)
    {
        if (IsWorkResult(activity)) return "Kết quả Staff gửi";
        return ActorRole(activity) switch
        {
            "RESIDENT" => "Nội dung cư dân gửi",
            "MANAGER" => "Nội dung Manager gửi",
            "STAFF" => "Nội dung Staff gửi",
            _ => "Nội dung cập nhật"
        };
    }

    // Workflow types/transitions distinguish the two rework actors; legacy ambiguous
    // events stay neutral. Do not infer historical roles from today's account roles.
    public static string? ActorRole(ManagerServiceRequestActivityItem activity) => activity.ActivityType switch
    {
        "CREATED" or "ADDITIONAL_COST_ACCEPTED" or "ADDITIONAL_COST_REJECTED" => "RESIDENT",
        "REWORK_REQUESTED" when activity.ToStatus == "SUBMITTED" => "RESIDENT",
        "REWORK_REQUESTED" when activity.ToStatus == "IN_PROGRESS" => "MANAGER",
        "MANAGER_REVIEWED" or "PROPERTY_CONTEXT_ASSOCIATED" or "ASSIGNED" or "REASSIGNED" or "RESOLVED" or "ADDITIONAL_COST_MANAGER_APPROVED" => "MANAGER",
        "WORK_RESULT_ADDED" or "PROGRESS_UPDATED" or "ADDITIONAL_COST_PROPOSED" => "STAFF",
        "STATUS_CHANGED" when activity.FromStatus == "ASSIGNED" && activity.ToStatus == "IN_PROGRESS" => "STAFF",
        "CLOSED" when activity.Title == "Cư dân đã nghiệm thu" => "RESIDENT",
        "CLOSED" when activity.Title == "Ban Quản lý đã đóng yêu cầu" => "MANAGER",
        _ => null
    };
}
