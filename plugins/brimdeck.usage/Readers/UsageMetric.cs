using System.Globalization;
using System.Text.Json;

namespace BrimDeck.Core;

// Text is the custom-script format: the script supplies every displayed string itself.
public enum CreditPeriod { Busy, Normal, Idle }
public interface ICreditHours
{
    IReadOnlyDictionary<CreditPeriod, double> Rates { get; }
    IReadOnlyList<(double From, double To)> Ranges(CreditPeriod period, bool weekend);
    CreditPeriod At(DateTimeOffset time);
    DateTimeOffset? NextChange(DateTimeOffset time);
    (DateTimeOffset? At, bool On) Next(CreditPeriod period, DateTimeOffset time);
}

public enum MetricKind { Percent, Balance, Spend, Count, Text }
public sealed record UsageMetric(MetricKind Kind, string Label)
{
    public string Id { get; init; } = "";
    public int? Window { get; init; }
    public double? Percent { get; init; }
    public decimal? Amount { get; init; }
    public decimal? Total { get; init; }
    public decimal? Used { get; init; }
    public string Currency { get; init; } = "";
    public string Unit { get; init; } = "";
    public bool Unlimited { get; init; }
    public DateTimeOffset? ResetAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    // The amount is a lower bound because the source could not see every record.
    public bool AtLeast { get; init; }
    // The total is the row's target balance (AppEntry.BalanceTarget), not an amount the source reported.
    public bool TotalIsTarget { get; init; }
    // Text metrics only: the big value, the grey word after it, the label row's right side and the value row's right side.
    public string Value { get; init; } = "";
    public string Suffix { get; init; } = "";
    public string Note { get; init; } = "";
    public string ResetText { get; init; } = "";
    // A quota that is spent only in some hours (CodeAgent's busy-hour and idle-hour daily credits): the hours that decide when, and
    // which of them this quota is for. The panel shows when that time next starts or ends in place of the reset.
    [System.Text.Json.Serialization.JsonIgnore] public ICreditHours? Hours { get; init; }
    public CreditPeriod? Period { get; init; }
    public double? UsedPercent => Kind switch
    {
        MetricKind.Percent or MetricKind.Text => Percent,
        MetricKind.Balance when Total is > 0 && Amount is { } amount => (double)((Total.Value - amount) / Total.Value * 100),
        // An exhausted or overdrawn balance counts as fully used even when the source gives no total.
        MetricKind.Balance when Total is null or 0 && Amount <= 0 => 100,
        MetricKind.Count when Total is > 0 && Used is { } used => (double)(used / Total.Value * 100),
        // An amount spent against a total, such as a target of the row's own (AppEntry.QuotaTargets).
        MetricKind.Spend when Total is > 0 && Amount is { } spent => (double)(spent / Total.Value * 100),
        _ => null
    };
    public string ValueText => Kind == MetricKind.Text ? Value : Kind is MetricKind.Balance or MetricKind.Spend ? (AtLeast ? "≥" : "") + (Currency.Length == 0 && Unit.Length > 0 ? Number(Amount!.Value) : Money(Amount!.Value, Currency)) : UsedPercent is { } p ? $"{p:0.#}%" : "—";
    public string ValueSuffix => Kind switch { MetricKind.Text => Value.Length > 0 ? Suffix : "", MetricKind.Balance => Loc.T("可用", "left"), _ => Loc.T("已用", "used") };
    // What a count quota has left of its grant, never below zero.
    public decimal CountLeft => Math.Max(0, (Total ?? 0) - (Used ?? 0));
    public string CountText => CountFigure(false);
    // A count quota's figure: what is used, or with what is left chosen (DeckSettings.QuotaRingRemaining), what is left of the grant,
    // so the number beside a "left" share is not the amount already spent.
    public string CountFigure(bool remaining) => Kind == MetricKind.Count && Total is not null
        ? $"{(remaining ? CountLeft : Used ?? 0):N0} / {Total:N0}" : "";
    public string Description => string.Join("\n", new[] { Kind == MetricKind.Text ? Label : Loc.Label(Label), (ValueText + " " + ValueSuffix).Trim(), Note, ResetText,
        Total is { } total ? (TotalIsTarget ? Kind == MetricKind.Spend ? Loc.T("目标金额：", "Target: ") : Loc.T("目标余额：", "Target balance: ") : Loc.T("总额：", "Total: ")) + (Kind == MetricKind.Count ? total.ToString("N0") + " " + Loc.Label(Unit) : AmountText(total)) : "",
        CountText, Unlimited ? Loc.T("无上限", "No limit") : "", ResetAt is { } reset ? Loc.T("重置时间：", "Resets: ") + $"{reset.LocalDateTime:yyyy-MM-dd HH:mm:ss}" : "",
        ExpiresAt is { } expiry ? Loc.T("到期时间：", "Expires: ") + $"{expiry.LocalDateTime:yyyy-MM-dd HH:mm:ss}" : "" }.Where(x => x.Length > 0));
    // A balance or spend counted in a unit rather than money (credits left, with no total to set them against) keeps up to two
    // decimals: the big number shows it alone, as its label names the unit, and totals and targets add the unit. One in money shows
    // its currency.
    public string AmountText(decimal amount) => Currency.Length == 0 && Unit.Length > 0 ? Number(amount) + " " + Loc.Label(Unit) : Money(amount, Currency);
    private static string Number(decimal amount) => (amount < 0 ? "−" : "") + Math.Abs(amount).ToString("#,0.##", CultureInfo.InvariantCulture);
    public static string Money(decimal amount, string currency) => (amount < 0 ? "−" : "") + (currency switch { "USD" => "$", "CNY" => "¥", "" => "", _ => currency + " " }) + Math.Abs(amount).ToString("N2", CultureInfo.InvariantCulture);
    public static UsageMetric FromQuota(Quota quota) => new(MetricKind.Percent, quota.Label)
    { Id = quota.Label, Percent = quota.UsedPercent, ResetAt = quota.ResetAt, Window = quota.Minutes };
}

public sealed record ProviderResult(List<UsageMetric> Metrics, string Plan, string Scope, Dictionary<string, string> Details, List<string> Warnings)
{
    // JSON the script asked to receive again as ctx.memory on its next run for the same connection.
    public string? Memory { get; init; }
    // The source text to show instead of the source's name, for a built-in reader that knows which service answered.
    public string Source { get; init; } = "";
}
