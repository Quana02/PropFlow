using System.Reflection;
using System.Text.Json;
using PropFlow.Modules.ServiceRequests.Contracts;
using PropFlow.Web.Client.Features.Resident.Portal.Components;

namespace PropFlow.UnitTests;

public sealed class ResidentReworkUiTests
{
    [Theory]
    [InlineData("SUBMITTED", 0, true, true)]
    [InlineData("IN_PROGRESS", 0, true, true)]
    [InlineData("RESOLVED", 0, true, true)]
    [InlineData("CLOSED", 0, true, true)]
    [InlineData("IN_PROGRESS", 0, false, false)]
    [InlineData("RESOLVED", 30000, false, true)]
    [InlineData("CANCELLED", 30000, true, false)]
    public void Existing_invoice_remains_visible_without_new_round_charge(string status, decimal charge, bool hasInvoice, bool visible)
    {
        var request = JsonSerializer.Deserialize<ResidentServiceRequestDetailResponse>(JsonSerializer.Serialize(new
        {
            status, approvedAdditionalCost = charge,
            settlement = hasInvoice ? new { invoiceId = Guid.NewGuid(), totalAmount = 30000, outstandingAmount = 30000 } : null
        }), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        foreach (var (component, field) in new (object, string)[] {
            (new ResidentServiceRequestDetailDialog(), "_request"),
            (new PropFlow.Web.Client.Features.Resident.Portal.Pages.ResidentServiceRequestDetail(), "_detail") })
        {
            component.GetType().GetField(field, flags)!.SetValue(component, request);
            Assert.Equal(visible, (bool)component.GetType().GetProperty("ShowPayment", flags)!.GetValue(component)!);
        }
    }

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
