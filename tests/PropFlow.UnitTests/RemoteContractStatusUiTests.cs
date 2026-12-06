using System.Reflection;
using PropFlow.Web.Client.Features.RemoteOnlineSign.Models;
using PropFlow.Web.Client.Features.RemoteOnlineSign.Pages;

namespace PropFlow.UnitTests;

public sealed class RemoteContractStatusUiTests
{
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    [Fact]
    public void Admin_filters_do_not_offer_the_retired_investor_waiting_status()
    {
        var filters = ((string Value, string Label, string Tone)[])typeof(RemoteContracts)
            .GetField("StatusFilters", PrivateStatic)!.GetValue(null)!;
        Assert.DoesNotContain(filters, x => x.Value == "PENDING_INVESTOR_SIGNATURE");
        Assert.Contains(filters, x => x.Value == "DRAFT");
    }

    [Theory]
    [InlineData(typeof(RemoteContracts))]
    [InlineData(typeof(RemoteContractDetail))]
    public void Legacy_unsigned_status_uses_the_draft_label(Type page)
    {
        Assert.Equal("Bản nháp", page.GetMethod("Status", PrivateStatic)!
            .Invoke(null, ["PENDING_INVESTOR_SIGNATURE"]));
    }

    [Fact]
    public void Draft_filter_keeps_legacy_unsigned_contracts_visible()
    {
        var page = new RemoteContracts();
        typeof(RemoteContracts).GetField("statusFilter", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(page, "DRAFT");
        var item = new RemoteContractSummary(Guid.NewGuid(), "TEST-001", "Fixture", Guid.NewGuid(), null, null, null,
            "PENDING_INVESTOR_SIGNATURE", "INVESTOR_AND_RESIDENT", null, DateTimeOffset.UtcNow, 1, 1, false);
        Assert.True((bool)typeof(RemoteContracts).GetMethod("MatchesFilters", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, [item])!);
    }
}
