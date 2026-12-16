using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PropFlow.Modules.Billing.Contracts;
using PropFlow.Modules.Payments.Application.PaymentSettings;
using PropFlow.Modules.Payments.Contracts;
using PropFlow.Modules.Payments.Domain.Payments;
using PropFlow.Modules.Payments.Domain.PaymentDestinations;
using PropFlow.Modules.Payments.Domain.PaymentInstructions;
using PropFlow.Modules.Payments.Infrastructure.Persistence;
using QRCoder;
using Microsoft.Extensions.Options;

namespace PropFlow.Modules.Payments.Infrastructure.ResidentPayments;

public sealed class ResidentPaymentFailure(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public sealed class ResidentServiceRequestPayments(
    PaymentsDbContext db,
    IServiceRequestBilling billing,
    IPaymentAccountProtector protector,
    TimeProvider clock,
    IOptions<SePayOptions>? options = null,
    IOptions<PropFlow.Modules.Payments.Infrastructure.PaymentSettings.SePayOAuthOptions>? oauth = null,
    IInvoiceFinancialSource? invoices = null) : IInvoicePaymentInstructions
{
    public async Task<ResidentServiceRequestPaymentView> GetAsync(Guid serviceRequestId, Guid userId, CancellationToken ct, bool byInvoice = false)
    {
        var settlement = await OwnedSettlementAsync(serviceRequestId, userId, ct, byInvoice);
        var payment = await LatestAsync(settlement.InvoiceId, userId, ct);
        var destination = await DestinationAsync(settlement.InvoiceId, ct);
        var automatic = await AutomaticAsync(destination, ct);
        var instruction = await db.PaymentInstructions.AsNoTracking().SingleOrDefaultAsync(x => x.InvoiceId == settlement.InvoiceId, ct);
        var qrUrl = settlement.OutstandingAmount > 0 && (automatic || payment?.Status != PaymentStatus.PENDING) && destination is not null
            ? byInvoice ? $"/api/v1/resident/payments/invoices/{serviceRequestId}/qr" : $"/api/v1/resident/service-requests/{serviceRequestId}/payment/qr"
            : null;
        return new(settlement.ServiceRequestId, settlement.InvoiceId, settlement.InvoiceNumber, settlement.TotalAmount,
            settlement.ConfirmedPaidAmount, settlement.OutstandingAmount, settlement.Status,
            settlement.OutstandingAmount == 0 ? "CONFIRMED" : payment?.Status == PaymentStatus.PENDING ? "PENDING" : settlement.ConfirmedPaidAmount > 0 ? "PARTIAL" : payment?.Status.ToString(),
            payment?.Id, payment?.ReferenceNumber, payment?.RejectionReason,
            destination?.BankName, destination?.BankCode,
            destination is null ? null : $"****{destination.AccountNumberLast4}", destination?.AccountName, qrUrl, automatic, instruction?.TransferCode);
    }

    public async Task<byte[]> QrAsync(Guid serviceRequestId, Guid userId, CancellationToken ct, bool byInvoice = false)
    {
        var settlement = await OwnedSettlementAsync(serviceRequestId, userId, ct, byInvoice);
        if (settlement.OutstandingAmount <= 0)
            throw new ResidentPaymentFailure(409, "invoice_already_paid", "Hóa đơn đã được thanh toán.");
        var destination = await DestinationAsync(settlement.InvoiceId, ct)
            ?? throw new ResidentPaymentFailure(409, "payment_destination_unavailable", "Chưa có tài khoản nhận tiền đang hoạt động.");
        if (!await AutomaticAsync(destination, ct) &&
            await db.Payments.AnyAsync(x => x.InvoiceId == settlement.InvoiceId && x.Status == PaymentStatus.PENDING, ct))
            throw new ResidentPaymentFailure(409, "payment_pending", "Khoản chuyển đang chờ kế toán xác nhận.");
        var account = protector.Unprotect(destination.ProtectedAccountNumber);
        var instruction = await db.PaymentInstructions.AsNoTracking().SingleAsync(x => x.InvoiceId == settlement.InvoiceId, ct);
        var payload = VietQrPayload(destination.BankBin, account, settlement.OutstandingAmount, instruction.TransferCode);
        using var data = QRCodeGenerator.GenerateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(10);
    }

    public async Task<InvoicePaymentInstructions?> ForDocumentAsync(Guid invoiceId, CancellationToken ct)
    {
        var invoice = invoices is null ? null : await invoices.FindAsync(invoiceId, ct);
        if (invoice?.Status != "ISSUED") return null;
        var paid = await db.Payments.Where(x => x.InvoiceId == invoiceId && x.Status == PaymentStatus.CONFIRMED).SumAsync(x => x.Amount, ct);
        var amount = invoice.TotalAmount - paid;
        if (amount <= 0) return null;
        var destination = await DestinationAsync(invoiceId, ct);
        if (destination is null) return null;
        var instruction = await db.PaymentInstructions.AsNoTracking().SingleAsync(x => x.InvoiceId == invoiceId, ct);
        var payload = VietQrPayload(destination.BankBin, protector.Unprotect(destination.ProtectedAccountNumber), amount, instruction.TransferCode);
        using var data = QRCodeGenerator.GenerateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        return new(destination.BankName, destination.AccountName, $"****{destination.AccountNumberLast4}", amount,
            instruction.TransferCode, new PngByteQRCode(data).GetGraphic(10));
    }

    private async Task<bool> AutomaticAsync(PaymentDestination? destination, CancellationToken ct)
    {
        if (options?.Value.Enabled != true || !SePayVerification.HasCredential(options.Value) || destination?.SePayAccountId is null) return false;
        if (oauth?.Value.Enabled != true) return true;
        return await db.SePayConnections.AsNoTracking().AnyAsync(x => !x.RequiresReconnect && x.ProtectedRefreshToken != null &&
            x.WebhookId != null && x.WebhookDestinationId == destination.Id, ct);
    }

    public async Task<ResidentServiceRequestPaymentView> ReportAsync(
        Guid serviceRequestId, Guid userId, ReportResidentServiceRequestTransferRequest request, CancellationToken ct)
    {
        var reference = request.ReferenceNumber?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(reference) || reference.Length > 100)
            throw new ResidentPaymentFailure(400, "invalid_transfer_reference", "Vui lòng nhập mã giao dịch hợp lệ.");
        if (request.Note?.Trim().Length > 1000)
            throw new ResidentPaymentFailure(400, "transfer_note_too_long", "Ghi chú không được vượt quá 1000 ký tự.");
        var settlement = await OwnedSettlementAsync(serviceRequestId, userId, ct);
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (transaction is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({settlement.InvoiceId.ToString()}, 0))", ct);
            settlement = await OwnedSettlementAsync(serviceRequestId, userId, ct);
        }
        if (settlement.OutstandingAmount <= 0)
            throw new ResidentPaymentFailure(409, "invoice_already_paid", "Hóa đơn đã được thanh toán.");
        if (await db.Payments.AnyAsync(x => x.InvoiceId == settlement.InvoiceId && x.Status == PaymentStatus.PENDING, ct))
            throw new ResidentPaymentFailure(409, "payment_pending", "Khoản chuyển đang chờ kế toán xác nhận.");

        var now = clock.GetUtcNow();
        var transferredAt = request.TransferredAt ?? now;
        if (transferredAt > now.AddMinutes(5))
            throw new ResidentPaymentFailure(400, "invalid_transfer_time", "Thời gian chuyển khoản không hợp lệ.");
        var number = $"SR-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
        var payment = new Payment(number[..Math.Min(40, number.Length)], settlement.InvoiceId,
            settlement.OutstandingAmount, "BANK_TRANSFER", transferredAt, now, userId, reference, request.Note);
        db.Payments.Add(payment);
        db.PaymentStatusHistory.Add(new PaymentStatusHistory(payment.Id, PaymentStatus.PENDING, userId, now,
            reason: "Cư dân báo đã chuyển khoản"));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            throw new ResidentPaymentFailure(409, "transfer_reference_exists", "Mã giao dịch đã được sử dụng.");
        }
        if (transaction is not null) await transaction.CommitAsync(ct);
        return await GetAsync(serviceRequestId, userId, ct);
    }

    private async Task<ServiceRequestSettlementSnapshot> OwnedSettlementAsync(Guid serviceRequestId, Guid userId, CancellationToken ct, bool byInvoice = false)
    {
        if (byInvoice)
        {
            if (invoices is null || !await invoices.IsRecipientAsync(serviceRequestId, userId, ct))
                throw new ResidentPaymentFailure(404, "invoice_not_found", "Không tìm thấy hóa đơn của bạn.");
            var invoice = await invoices.FindAsync(serviceRequestId, ct);
            if (invoice?.Status != "ISSUED")
                throw new ResidentPaymentFailure(404, "invoice_not_found", "Không tìm thấy hóa đơn đã phát hành.");
            var paid = await db.Payments.Where(x => x.InvoiceId == invoice.Id && x.Status == PaymentStatus.CONFIRMED).SumAsync(x => x.Amount, ct);
            var outstanding = Math.Max(0, invoice.TotalAmount - paid);
            if (outstanding > 0 && invoice.CollectionClosesAt <= clock.GetUtcNow())
                throw new ResidentPaymentFailure(409, "parking_payment_expired", "Đã hết hạn thanh toán ô đỗ.");
            return new(invoice.SourceServiceRequestId ?? Guid.Empty, invoice.Id, invoice.InvoiceNumber, invoice.TotalAmount,
                paid, outstanding, outstanding == 0 ? "PAID" : paid > 0 ? "PARTIAL" : "UNPAID");
        }
        var settlement = await billing.FindForUserAsync(serviceRequestId, userId, ct)
            ?? throw new ResidentPaymentFailure(404, "service_request_invoice_not_found", "Không tìm thấy hóa đơn của yêu cầu này.");
        if (settlement.Status == "CANCELLED") throw new ResidentPaymentFailure(409, "invoice_cancelled", "Hóa đơn đã hủy, không thể thanh toán.");
        return settlement;
    }

    private Task<Payment?> LatestAsync(Guid invoiceId, Guid userId, CancellationToken ct) => db.Payments.AsNoTracking()
        .Where(x => x.InvoiceId == invoiceId && x.SubmittedBy == userId)
        .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);

    private async Task<PaymentDestination?> DestinationAsync(Guid invoiceId, CancellationToken ct)
    {
        var pinned = await (from instruction in db.PaymentInstructions.AsNoTracking()
                            join destination in db.PaymentDestinations.AsNoTracking()
                                on instruction.PaymentDestinationId equals destination.Id
                            where instruction.InvoiceId == invoiceId
                            select destination).SingleOrDefaultAsync(ct);
        if (pinned is not null) return pinned;
        var active = await db.PaymentDestinations.SingleOrDefaultAsync(x => x.IsActive, ct);
        if (active is null) return null;
        db.PaymentInstructions.Add(new PaymentInstruction(invoiceId, active.Id, clock.GetUtcNow()));
        try { await db.SaveChangesAsync(ct); return active; }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return await (from instruction in db.PaymentInstructions.AsNoTracking()
                          join destination in db.PaymentDestinations.AsNoTracking()
                              on instruction.PaymentDestinationId equals destination.Id
                          where instruction.InvoiceId == invoiceId
                          select destination).SingleOrDefaultAsync(ct);
        }
    }

    public static string VietQrPayload(string bankBin, string account, decimal? amount, string content)
    {
        static string Field(string id, string value) => $"{id}{Encoding.UTF8.GetByteCount(value):00}{value}";
        var beneficiary = Field("00", bankBin) + Field("01", account);
        var merchant = Field("00", "A000000727") + Field("01", beneficiary) + Field("02", "QRIBFTTA");
        var additional = Field("08", content.Length > 25 ? content[..25] : content);
        var raw = Field("00", "01") + Field("01", "12") + Field("38", merchant) + Field("53", "704") +
                  (amount.HasValue ? Field("54", amount.Value.ToString("0", CultureInfo.InvariantCulture)) : "") + Field("58", "VN") +
                  (string.IsNullOrEmpty(content) ? "" : Field("62", additional)) + "6304";
        ushort crc = 0xFFFF;
        foreach (var value in Encoding.ASCII.GetBytes(raw))
        {
            crc ^= (ushort)(value << 8);
            for (var bit = 0; bit < 8; bit++) crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }
        return raw + crc.ToString("X4", CultureInfo.InvariantCulture);
    }
}
