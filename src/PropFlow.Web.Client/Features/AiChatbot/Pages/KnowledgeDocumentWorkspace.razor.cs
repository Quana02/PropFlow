using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using PropFlow.Modules.AiChatbot.Contracts;
using PropFlow.Web.Client.Features.AiChatbot.Components;
using PropFlow.Web.Client.Shared.Forms;

namespace PropFlow.Web.Client.Features.AiChatbot.Pages;

public partial class KnowledgeDocumentWorkspace
{
    [Parameter] public Guid? DocumentId { get; set; }

    private const int MaxDocumentBytes = 256 * 1024;
    private static readonly PropFlowSelectOption[] AudienceOptions = [new("RESIDENT", "Cư dân và nhân sự"), new("INTERNAL", "Nội bộ nhân sự")];
    private readonly CancellationTokenSource lifetime = new();
    private KnowledgeDocumentDetail? detail;
    private KnowledgeIndexStatus? indexStatus;
    private KnowledgeDocumentCanvas? canvas;
    private string title = "", audience = "RESIDENT";
    private string? error, status;
    private bool canManage, loading, busy, editing, bodyChanged, confirmDiscard, disposed;
    private int canvasKey;
    private int loadVersion;
    private PublicationConfirmation? pendingPublication;
    private ImportedText? pendingImport;

    private string PageTitleText => detail?.Revision.Title ?? (DocumentId is null ? "Thêm tài liệu" : "Tài liệu chung cư");
    private string InitialContent => detail?.Revision.Content ?? "";
    private bool Blocked => busy || pendingPublication is not null || pendingImport is not null || confirmDiscard;
    private bool Dirty => editing && (bodyChanged || title != (detail?.Revision.Title ?? "") || audience != (detail?.Revision.Audience ?? "RESIDENT"));

    private sealed record PublicationConfirmation(Guid Id, Guid Token, bool Publish);
    private sealed record ImportedText(string FileName, string Content);

    protected override async Task OnInitializedAsync() =>
        canManage = KnowledgePolicies.CanManage((await Authentication.GetAuthenticationStateAsync()).User);

    protected override async Task OnParametersSetAsync()
    {
        ++loadVersion;
        loading = false;
        detail = null;
        indexStatus = null;
        status = error = null;
        pendingPublication = null;
        pendingImport = null;
        confirmDiscard = false;
        EndEdit();
        if (DocumentId is Guid id) await Load(id);
        else if (canManage) BeginEdit();
        else error = "Bạn không có quyền tạo tài liệu.";
    }

    private Task Reload() => DocumentId is Guid id ? Load(id) : Task.CompletedTask;

    private async Task Load(Guid id)
    {
        var version = ++loadVersion;
        loading = true;
        error = null;
        try
        {
            var result = await Api.GetAsync(id, lifetime.Token);
            if (disposed || version != loadVersion) return;
            detail = result.IsSuccess ? result.Data : null;
            if (detail is null) error = result.Message ?? "Không tìm thấy tài liệu.";
            indexStatus = null;
            canvasKey++;
        }
        catch (OperationCanceledException) when (disposed) { }
        finally { if (version == loadVersion) loading = false; }
    }

    private void BeginEdit()
    {
        if (!canManage || Blocked) return;
        title = detail?.Revision.Title ?? "";
        audience = detail?.Revision.Audience ?? "RESIDENT";
        editing = true;
        bodyChanged = false;
        canvasKey++;
        status = error = null;
    }

    private void EndEdit()
    {
        editing = false;
        bodyChanged = false;
        canvasKey++;
    }

    private void MarkBodyChanged() { if (editing) bodyChanged = true; }

    private async Task Save()
    {
        if (!editing || !canManage || Blocked || canvas is null) return;
        busy = true;
        status = error = null;
        try
        {
            var snapshot = await canvas.ReadAsync();
            if (snapshot is null) { error = "Trình soạn thảo chưa sẵn sàng."; return; }
            var cleanTitle = title.Trim();
            var text = snapshot.Changed ? snapshot.Content.Trim() : InitialContent;
            var formatting = snapshot.Changed ? snapshot.EditorState : detail?.Revision.EditorState;
            if (cleanTitle.Length is < 1 or > 200 || text.Length is < 1 or > 60000)
            { error = "Nhập tiêu đề tối đa 200 ký tự và nội dung tối đa 60.000 ký tự."; return; }
            if (formatting is not null && Encoding.UTF8.GetByteCount(formatting) > MaxDocumentBytes)
            { error = "Định dạng tài liệu vượt quá 256 KB."; return; }

            var result = await Api.SaveAsync(detail?.Document.Id, new(cleanTitle, text, audience, detail?.Document.Token, formatting), lifetime.Token);
            if (disposed) return;
            if (!result.IsSuccess) { error = result.Message ?? "Chưa lưu được bản nháp."; return; }
            EndEdit();
            if (DocumentId is null)
            {
                busy = false;
                Navigation.NavigateTo($"/knowledge/documents/{result.Data}", replace: true);
                return;
            }
            await Load(result.Data);
            status = "Đã lưu bản nháp.";
        }
        catch (JSException) { error = "Không đọc được nội dung đang soạn. Vui lòng thử lưu lại."; }
        catch (OperationCanceledException) when (disposed) { }
        finally { busy = false; }
    }

    private void CancelEdit()
    {
        if (Blocked) return;
        if (Dirty) confirmDiscard = true;
        else DiscardAndClose();
    }

    private void DiscardAndClose()
    {
        confirmDiscard = false;
        error = null;
        EndEdit();
        if (DocumentId is null) Navigation.NavigateTo("/knowledge/documents");
    }

    private async Task BeforeNavigate(LocationChangingContext context)
    {
        if (busy) { context.PreventNavigation(); return; }
        if (Dirty && !await JS.InvokeAsync<bool>("confirm", context.CancellationToken, "Bỏ nội dung tài liệu chưa lưu?"))
            context.PreventNavigation();
    }

    private async Task Print()
    {
        if (Blocked || canvas is null) return;
        error = null;
        try
        {
            if (!await canvas.PrintAsync(PageTitleText)) error = "Chưa mở được hộp thoại in.";
        }
        catch (JSException) { error = "Chưa mở được hộp thoại in."; }
    }

    private async Task RefreshIndex()
    {
        if (detail is null || Blocked) return;
        busy = true;
        error = null;
        try
        {
            var result = await Api.IndexAsync(detail.Document.Id, lifetime.Token);
            if (disposed) return;
            if (result.IsSuccess) indexStatus = result.Data;
            else error = result.Message;
        }
        catch (OperationCanceledException) when (disposed) { }
        finally { busy = false; }
    }

    private void AskPublication(bool publish)
    {
        if (Blocked || editing || detail is null || !canManage) return;
        pendingPublication = new(detail.Document.Id, detail.Document.Token, publish);
    }

    private async Task ConfirmPublication()
    {
        if (busy || editing || !canManage || pendingPublication is not { } pending ||
            detail?.Document.Id != pending.Id || detail.Document.Token != pending.Token) return;
        busy = true;
        status = error = null;
        try
        {
            var result = await Api.PublicationAsync(pending.Id, pending.Token, pending.Publish, lifetime.Token);
            if (disposed) return;
            if (!result.IsSuccess) { error = result.Message; return; }
            await Load(pending.Id);
            status = pending.Publish ? "Đã xuất bản tài liệu." : "Đã ngừng xuất bản tài liệu.";
        }
        catch (OperationCanceledException) when (disposed) { }
        finally { pendingPublication = null; busy = false; }
    }

    private async Task Import(InputFileChangeEventArgs args)
    {
        if (Blocked || !editing || !canManage || canvas is null) return;
        var file = args.File;
        if (file.Size > MaxDocumentBytes || Path.GetExtension(file.Name).ToLowerInvariant() is not (".txt" or ".md"))
        { error = "Chọn tệp .txt hoặc .md không quá 256 KB."; return; }
        busy = true;
        error = null;
        try
        {
            await using var stream = file.OpenReadStream(MaxDocumentBytes, lifetime.Token);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
            var text = (await reader.ReadToEndAsync(lifetime.Token)).TrimStart('\uFEFF');
            if (text.Length > 60000 || text.Any(c => char.IsControl(c) && c is not '\r' and not '\n' and not '\t'))
            { error = "Nội dung không hợp lệ hoặc vượt quá 60.000 ký tự."; return; }
            if (await canvas.ReadAsync() is not { } snapshot) { error = "Trình soạn thảo chưa sẵn sàng."; return; }
            if (string.IsNullOrWhiteSpace(snapshot.Content)) await canvas.ReplaceTextAsync(text);
            else pendingImport = new(file.Name, text);
        }
        catch (DecoderFallbackException) { error = "Vui lòng lưu tệp với bảng mã UTF-8 rồi thử lại."; }
        catch (IOException) { error = "Không đọc được tệp. Vui lòng chọn lại tệp."; }
        catch (JSException) { error = "Chưa thể nhập tệp vào trình soạn thảo."; }
        catch (OperationCanceledException) when (disposed) { }
        finally { busy = false; }
    }

    private async Task ConfirmImport()
    {
        if (busy || !editing || !canManage || canvas is null || pendingImport is not { } import) return;
        busy = true;
        try { await canvas.ReplaceTextAsync(import.Content); }
        catch (JSException) { error = "Chưa thể nhập tệp vào trình soạn thảo."; }
        finally { pendingImport = null; busy = false; }
    }

    private void CloseConfirmation()
    {
        if (busy) return;
        confirmDiscard = false;
        pendingPublication = null;
        pendingImport = null;
    }

    private static string AudienceLabel(string value) => value == "INTERNAL" ? "Nội bộ nhân sự" : "Cư dân và nhân sự";
    private static string StatusLabel(KnowledgeDocumentSummary document) => document.PublishedRevision is null
        ? "Bản nháp" : document.PublishedRevision == document.Revision ? "Đã xuất bản" : "Có bản nháp mới";
    private static string ActionLabel(string action) => action switch
    {
        "CREATE" => "Tạo tài liệu", "EDIT" => "Lưu bản nháp", "PUBLISH" => "Xuất bản", "UNPUBLISH" => "Ngừng xuất bản", _ => "Cập nhật"
    };

    public void Dispose() { disposed = true; ++loadVersion; lifetime.Cancel(); lifetime.Dispose(); }
}
