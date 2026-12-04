using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using PropFlow.Modules.Authentication.Contracts;
using PropFlow.Web.Client.Features.Authentication.Services;

namespace PropFlow.Web.Client.Features.Resident.Management.Pages;

public partial class ResidentAccounts : IAsyncDisposable
{
    [Inject] private AuthenticationService Auth { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [SupplyParameterFromQuery(Name = "search")] public string? InitialSearch { get; set; }
    [SupplyParameterFromQuery(Name = "residentId")] public Guid? RequestedResidentId { get; set; }


    private ResidentAccountPage results = new([], 0, 1, 20);
    private ResidentAccountItem? selected;
    private IJSObjectReference? dialogModule;
    private ElementReference dialog;
    private string searchInput = "", search = "";
    private string? loadError;
    private int requestedPage = 1;
    private bool loading, openDialog, disposed;

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(results.TotalCount / (double)results.PageSize));

    protected override async Task OnParametersSetAsync()
    {
        searchInput = search = InitialSearch?.Trim() ?? "";
        await LoadAsync(1);
        if (RequestedResidentId is { } id && results.Items.FirstOrDefault(x => x.ResidentId == id) is { } account)
        {
            Select(account);
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!openDialog || disposed) return;
        openDialog = false;
        if (dialogModule is null)
        {
            var module = await JS.InvokeAsync<IJSObjectReference>("import", "./Features/Resident/Management/Pages/ResidentAccounts.razor.js");
            if (disposed)
            {
                await module.DisposeAsync();
                return;
            }
            dialogModule = module;
        }
        await dialogModule.InvokeVoidAsync("open", dialog);
    }

    private Task SearchAsync()
    {
        if (loading) return Task.CompletedTask;
        search = searchInput.Trim();
        return LoadAsync(1);
    }

    private Task ClearSearchAsync()
    {
        searchInput = "";
        return SearchAsync();
    }

    private async Task LoadAsync(int index)
    {
        if (loading || disposed) return;
        requestedPage = index;
        loading = true;
        loadError = null;
        var result = await Auth.ListResidentAccountsAsync(search, index);
        if (disposed) return;
        loading = false;
        if (result.IsSuccess && result.Data is not null) results = result.Data;
        else loadError = result.Message ?? "Không thể tải danh sách.";
    }

    private void Select(ResidentAccountItem account)
    {
        if (selected is not null) return;
        selected = account;
        openDialog = true;
    }

    private async Task CloseDetailsAsync()
    {
        if (selected is null) return;
        if (dialogModule is not null) await dialogModule.InvokeVoidAsync("close", dialog);
        selected = null;
    }

    private static string ApartmentLabel(ResidentAccountItem account) =>
        account.Apartments.Count == 0 ? "—" : string.Join(", ", account.Apartments);

    private static string VerificationLabel(ResidentAccountItem account) =>
        account.Username is null ? "—" : account.EmailVerified ? "Email đã xác minh" : "Email chưa xác minh";

    private static string StatusTone(string? status) => status switch
    {
        "ACTIVE" => "positive",
        "PENDING" or "TEMPORARILY_LOCKED" => "caution",
        "LOCKED" or "DISABLED" or "SUSPENDED" => "negative",
        _ => "neutral"
    };

    private static string StatusLabel(string? status) => status switch
    {
        null => "Chưa liên kết", "ACTIVE" => "Đang hoạt động", "LOCKED" => "Đã khóa",
        "TEMPORARILY_LOCKED" => "Khóa tạm thời",
        "DISABLED" => "Vô hiệu hóa", "PENDING" => "Chờ kích hoạt", "SUSPENDED" => "Tạm đình chỉ",
        _ => "Không khả dụng"
    };

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        if (dialogModule is not null) await dialogModule.DisposeAsync();
    }

}
