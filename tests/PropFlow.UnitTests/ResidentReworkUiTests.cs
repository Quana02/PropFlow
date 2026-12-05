using System.Reflection;
using System.Text.Json;
using PropFlow.Modules.ServiceRequests.Contracts;
using PropFlow.Web.Client.Features.Resident.Portal.Components;

namespace PropFlow.UnitTests;

public sealed class ResidentReworkUiTests
{
    [Theory]
    [InlineData("RESOLVED", 30000, 30000, false, true)]
    [InlineData("RESOLVED", 30000, 10000, false, true)]
    [InlineData("RESOLVED", 30000, 0, true, true)]
    [InlineData("RESOLVED", 0, 0, true, true)]
    [InlineData("RESOLVED", 0, 30000, false, true)]
    [InlineData("IN_PROGRESS", 30000, 30000, false, false)]
    [InlineData("CLOSED", 30000, 0, false, false)]
    public void Outstanding_payment_only_blocks_acceptance_not_rework(string status, decimal charge, decimal outstanding, bool accept, bool rework)
    {
        var request = JsonSerializer.Deserialize<ResidentServiceRequestDetailResponse>(JsonSerializer.Serialize(new
        {
            status, approvedAdditionalCost = charge,
            settlement = new { outstandingAmount = outstanding, totalAmount = charge }
        }), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var component = new ResidentServiceRequestDetailDialog();
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        component.GetType().GetField("_request", flags)!.SetValue(component, request);
        Assert.Equal(accept, (bool)component.GetType().GetProperty("CanDecide", flags)!.GetValue(component)!);
        Assert.Equal(rework, (bool)component.GetType().GetProperty("CanRequestRework", flags)!.GetValue(component)!);
    }
}
