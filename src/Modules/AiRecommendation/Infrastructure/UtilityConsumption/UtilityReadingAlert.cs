using PropFlow.Modules.AiRecommendation.Application.UtilityConsumption;
using PropFlow.Modules.Billing.Contracts;

namespace PropFlow.Modules.AiRecommendation.Infrastructure.UtilityConsumption;

public sealed class UtilityReadingAlert(IUtilityConsumptionSource source, UtilityInsights insights,
    UtilityConsumptionAnalyzer analyzer, IUtilityAlertRecipients recipients, IFinanceNoticePublisher notifications)
    : IUtilityReadingSavedConsumer
{
    public async Task ConsumeAsync(UtilityReadingSaved reading, CancellationToken ct)
    {
        if (reading.Month.Year < 2000 || await source.ReadAsync(reading.ApartmentId, reading.Month, ct) is not { } window)
            return;

        var insight = await insights.RefreshAsync(window, ct);
        if (insight.Review != "PENDING" || !UtilityInsights.Abnormal(insight.Analysis)) return;

        var high = insight.Analysis.Electricity.Severity == "HIGH" || insight.Analysis.Water.Severity == "HIGH";
        if (!high)
        {
            // A rise must qualify in the same utility in two consecutive periods.
            var previous = analyzer.Analyze(window with { Month = window.Month.AddMonths(-1) });
            if (!(Raised(insight.Analysis.Electricity) && Raised(previous.Electricity)) &&
                !(Raised(insight.Analysis.Water) && Raised(previous.Water)))
                return;
        }

        var path = $"/operations/utility-insights?month={reading.Month:yyyy-MM-dd}&apartment={reading.ApartmentId}&unit={Uri.EscapeDataString(insight.UnitNumber)}";
        var reason = high ? "có mức tiêu thụ điện hoặc nước tăng bất thường cao" : "có mức tiêu thụ tăng bất thường hai kỳ liên tiếp";
        var message = $"Căn hộ {insight.UnitNumber}, kỳ {reading.Month:MM/yyyy}, {reason}. Hãy đối chiếu chỉ số và xác minh.";
        foreach (var managerId in await recipients.GetUserIdsAsync(ct))
        {
            // Communication deduplicates this key per recipient across retries and reading corrections.
            await notifications.PublishAsync(new(insight.Id, managerId, null, "Cần kiểm tra chỉ số điện nước",
                message, System.Net.WebUtility.HtmlEncode(message), "UTILITY_CONSUMPTION", insight.Id, path), ct);
        }
    }

    private static bool Raised(UtilitySignal signal) =>
        signal.Direction == "HIGHER" && signal.Severity is "WATCH" or "HIGH";
}
