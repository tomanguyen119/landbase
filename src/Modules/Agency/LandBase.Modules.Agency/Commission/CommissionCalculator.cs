namespace LandBase.Modules.Agency.Commission;

/// <summary>Price components of the accepted quotation of a deal (all VND).</summary>
public sealed record CommissionPrice(decimal ListPriceExVat, decimal DiscountTotal, decimal NetPriceExVat, decimal LandValueDeductible, decimal VatAmount,
    decimal MaintenanceFee, decimal TotalPrice)
{
    public decimal Base(string code) => code switch
    {
        CommissionBases.ListPriceExVat => ListPriceExVat,
        CommissionBases.NetPriceExVat => NetPriceExVat,
        CommissionBases.NetPriceExVatExLand => NetPriceExVat - LandValueDeductible,
        CommissionBases.NetPriceIncVat => NetPriceExVat + VatAmount,
        CommissionBases.TotalPrice => TotalPrice,
        _ => throw new ArgumentOutOfRangeException(nameof(code)),
    };

    /// <summary>The contract value the "customer paid X%" stage is measured against: net price + VAT, without the maintenance fund.</summary>
    public decimal ContractValueIncVat => NetPriceExVat + VatAmount;
}

/// <param name="CountDate">The date the deal counts towards the period volume (deposit paid or contract signed, per the policy); null = not yet.</param>
public sealed record CommissionDeal(long TransactionId, long ProjectId, string? PropertyType, CommissionPrice Price, DateOnly? CountDate);

public sealed record CommissionItem(string Type, decimal? Rate, decimal Amount, string Note);
public sealed record CommissionStageAmount(string Key, string Trigger, decimal? PaidPct, decimal Pct, decimal Amount);

/// <param name="Provisional">The deal is not counted yet (no count date): tier and bonus use the business-date period as if it were the next deal.</param>
public sealed record CommissionDealResult(long TransactionId, string BaseCode, decimal BaseAmount, string? PeriodKey, decimal? PeriodVolume, bool Provisional,
    IReadOnlyList<CommissionItem> Items, decimal RawTotal, bool CappedPerTransaction, bool CappedPerPeriod, decimal Total,
    IReadOnlyList<CommissionStageAmount> Stages);

public sealed record CommissionBonusResult(int Index, string PeriodKey, DateOnly PeriodStart, DateOnly PeriodEnd, string Measure, decimal Threshold,
    decimal Volume, bool Met, decimal Amount);

public sealed record CommissionCalculation(IReadOnlyList<CommissionDealResult> Deals, IReadOnlyList<CommissionBonusResult> Bonuses);

/// <summary>
/// The commission arithmetic of ADR-076 – pure, deterministic, unit-tested. One call covers the deals of one partner under one policy version.
/// <list type="number">
/// <item>Base = the configured component of the deal's price (<see cref="CommissionBases"/>).</item>
/// <item>PERCENT = base × pct; FIXED = amount per unit (by property type when configured); an override for the project / property type replaces
/// pct or amount (project + type &gt; project &gt; type).</item>
/// <item>TIERED: deals counted in a period, ordered by count date then transaction id. WHOLE: every deal of the period at the rate of the highest tier
/// whose "from" ≤ period volume. MARGINAL by UNITS: the k-th deal at the highest tier whose "from" ≤ k; by REVENUE: the deal's base is split over the
/// revenue bands [from_i, from_i+1) it occupies, each at its own rate.</item>
/// <item>BONUS: volume ≥ threshold ⇒ extra pct on every deal of the period, or one fixed amount per period (a bonus line, earned when the period ended).</item>
/// <item>Caps: per transaction on the deal total, then per period in deal order (the fixed bonus takes what is left).</item>
/// <item>Rounding of the deal total (DOWN / HALF_UP to 1, 10, 100 or 1000 đồng); stages = total × stage %, rounded the same way, the last stage takes
/// the remainder so the stages always add up to the total.</item>
/// </list>
/// </summary>
public static class CommissionCalculator
{
    public static CommissionCalculation Calculate(CommissionRules rules, IReadOnlyList<CommissionStage> stages, IReadOnlyList<CommissionDeal> deals,
        DateOnly asOf)
    {
        var tiered = rules.Components.FirstOrDefault(c => c.Type == "TIERED");
        var bonuses = rules.Components.Where(c => c.Type == "BONUS").ToList();
        var bases = deals.ToDictionary(d => d.TransactionId, d => d.Price.Base(rules.Base));

        // Counted deals by period, in order.
        var counted = deals.Where(d => d.CountDate is { } cd && PeriodOf(rules.Period, cd) is not null)
            .GroupBy(d => PeriodOf(rules.Period, d.CountDate!.Value)!.Value.Key)
            .ToDictionary(g => g.Key, g => g.OrderBy(d => d.CountDate).ThenBy(d => d.TransactionId).ToList());
        decimal Volume(string measure, IEnumerable<CommissionDeal> ds) => measure == "UNITS" ? ds.Count() : ds.Sum(d => bases[d.TransactionId]);

        var results = new Dictionary<long, CommissionDealResult>();
        var capUsed = new Dictionary<string, decimal>();
        var bonusResults = new List<CommissionBonusResult>();

        // Counted deals first (period by period, in order) so the per-period cap is consumed deterministically.
        foreach (var (key, list) in counted.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var cumRevenue = 0m;
            for (var k = 0; k < list.Count; k++)
            {
                var d = list[k];
                var r = Deal(rules, stages, d, bases[d.TransactionId], key, tiered, bonuses,
                    unitsVolume: list.Count, revenueVolume: Volume("REVENUE", list), unitIndex: k + 1, revenueBefore: cumRevenue, provisional: false,
                    capUsed);
                cumRevenue += bases[d.TransactionId];
                results[d.TransactionId] = r;
            }
            var (start, end) = PeriodRange(rules.Period!, key);
            var b = 0;
            foreach (var bonus in rules.Components.Where(c => c.Type == "BONUS"))
            {
                b++;
                if (bonus.Amount is not { } fixedBonus) continue;
                var volume = Volume(bonus.Measure!, list);
                var met = volume >= bonus.Threshold!.Value;
                var amount = met ? fixedBonus : 0m;
                if (met && rules.CapPerPeriod is { } cap)
                {
                    var used = capUsed.GetValueOrDefault(key);
                    amount = Math.Max(0m, Math.Min(amount, cap - used));
                    capUsed[key] = used + amount;
                }
                bonusResults.Add(new CommissionBonusResult(b, key, start, end, bonus.Measure!, bonus.Threshold!.Value, volume, met, Round(rules, amount)));
            }
        }

        // Deals not counted yet: provisional, as the next deal of the business-date period (they do not change the counted deals).
        var current = PeriodOf(rules.Period, asOf)?.Key;
        foreach (var d in deals.Where(d => !results.ContainsKey(d.TransactionId)).OrderBy(d => d.TransactionId))
        {
            var list = current is not null && counted.TryGetValue(current, out var l) ? l : [];
            var revenue = Volume("REVENUE", list);
            var capCopy = new Dictionary<string, decimal>(capUsed);
            results[d.TransactionId] = Deal(rules, stages, d, bases[d.TransactionId], rules.Period is null ? null : current, tiered, bonuses,
                unitsVolume: list.Count + 1, revenueVolume: revenue + bases[d.TransactionId], unitIndex: list.Count + 1, revenueBefore: revenue,
                provisional: true, capCopy);
        }
        return new CommissionCalculation(deals.Select(d => results[d.TransactionId]).ToList(), bonusResults);
    }

    private static CommissionDealResult Deal(CommissionRules rules, IReadOnlyList<CommissionStage> stages, CommissionDeal d, decimal @base, string? periodKey,
        CommissionComponent? tiered, IReadOnlyList<CommissionComponent> bonuses, int unitsVolume, decimal revenueVolume, int unitIndex, decimal revenueBefore,
        bool provisional, Dictionary<string, decimal> capUsed)
    {
        var items = new List<CommissionItem>();
        var ovr = Override(rules, d);
        foreach (var c in rules.Components)
        {
            switch (c.Type)
            {
                case "PERCENT":
                {
                    var pct = ovr?.Pct ?? c.Pct!.Value;
                    items.Add(new("PERCENT", pct, @base * pct / 100m, ovr?.Pct is not null ? "Tỷ lệ theo điều chỉnh dự án / loại sản phẩm" : "Tỷ lệ cơ bản"));
                    break;
                }
                case "FIXED":
                {
                    var type = d.PropertyType?.ToUpperInvariant();
                    var (amount, note) = ovr?.FixedAmount is { } o ? (o, "Số tiền theo điều chỉnh dự án / loại sản phẩm")
                        : type is not null && c.ByPropertyType is { } map && map.TryGetValue(type, out var t) ? (t, $"Số tiền cho loại {type}")
                        : (c.Amount!.Value, "Số tiền cố định mỗi căn");
                    items.Add(new("FIXED", null, amount, note));
                    break;
                }
                case "TIERED" when periodKey is null:
                    items.Add(new("TIERED", 0m, 0m, "Ngoài kỳ tính – không có bậc"));
                    break;
                case "TIERED":
                {
                    var tiers = c.Tiers!;
                    if (c.Mode == "WHOLE")
                    {
                        var volume = c.Measure == "UNITS" ? unitsVolume : revenueVolume;
                        var tier = tiers.Last(t => t.From <= volume);
                        items.Add(new("TIERED", tier.Pct, @base * tier.Pct / 100m, $"Toàn bộ theo bậc từ {tier.From:0.##} (sản lượng kỳ {volume:0.##})"));
                    }
                    else if (c.Measure == "UNITS")
                    {
                        var tier = tiers.Last(t => t.From <= unitIndex);
                        items.Add(new("TIERED", tier.Pct, @base * tier.Pct / 100m, $"Lũy tiến: căn thứ {unitIndex} trong kỳ, bậc từ {tier.From:0.##}"));
                    }
                    else
                    {
                        var amount = 0m;
                        var from = revenueBefore;
                        var to = revenueBefore + @base;
                        for (var i = 0; i < tiers.Count; i++)
                        {
                            var lo = Math.Max(from, tiers[i].From);
                            var hi = Math.Min(to, i + 1 < tiers.Count ? tiers[i + 1].From : decimal.MaxValue);
                            if (hi > lo) amount += (hi - lo) * tiers[i].Pct / 100m;
                        }
                        items.Add(new("TIERED", @base == 0 ? 0 : decimal.Round(amount * 100m / @base, 6), amount,
                            $"Lũy tiến theo doanh số: phần từ {from:0} đến {to:0} trong kỳ"));
                    }
                    break;
                }
                case "BONUS" when c.Pct is { } extra:
                {
                    var volume = c.Measure == "UNITS" ? unitsVolume : revenueVolume;
                    var met = periodKey is not null && volume >= c.Threshold!.Value;
                    items.Add(new("BONUS", met ? extra : 0m, met ? @base * extra / 100m : 0m,
                        met ? $"Đạt chỉ tiêu {c.Threshold:0.##} (sản lượng kỳ {volume:0.##})" : $"Chưa đạt chỉ tiêu {c.Threshold:0.##} (sản lượng kỳ {volume:0.##})"));
                    break;
                }
            }
        }
        var raw = items.Sum(i => i.Amount);
        var total = raw;
        var cappedTx = false;
        if (rules.CapPerTransaction is { } capTx && total > capTx) { total = capTx; cappedTx = true; }
        total = Round(rules, total);
        var cappedPeriod = false;
        if (rules.CapPerPeriod is { } capP && periodKey is not null)
        {
            var used = capUsed.GetValueOrDefault(periodKey);
            var left = Math.Max(0m, capP - used);
            if (total > left) { total = left; cappedPeriod = true; }
            capUsed[periodKey] = used + total;
        }
        return new CommissionDealResult(d.TransactionId, rules.Base, @base, periodKey,
            periodKey is null ? null : tiered?.Measure == "REVENUE" ? revenueVolume : unitsVolume, provisional, items, raw, cappedTx, cappedPeriod, total,
            Split(rules, stages, total));
    }

    public static IReadOnlyList<CommissionStageAmount> Split(CommissionRules rules, IReadOnlyList<CommissionStage> stages, decimal total)
    {
        var list = new List<CommissionStageAmount>();
        var sum = 0m;
        for (var i = 0; i < stages.Count; i++)
        {
            var s = stages[i];
            var amount = i == stages.Count - 1 ? total - sum : Round(rules, total * s.Pct / 100m);
            sum += amount;
            list.Add(new CommissionStageAmount(s.Key, s.Trigger, s.PaidPct, s.Pct, amount));
        }
        return list;
    }

    public static decimal Round(CommissionRules rules, decimal value)
    {
        var units = value / rules.RoundingUnit;
        units = rules.RoundingMode == "DOWN" ? Math.Floor(units) : Math.Round(units, MidpointRounding.AwayFromZero);
        return units * rules.RoundingUnit;
    }

    private static CommissionOverride? Override(CommissionRules rules, CommissionDeal d)
    {
        var type = d.PropertyType?.ToUpperInvariant();
        return rules.Overrides
            .Where(o => (o.ProjectId is null || o.ProjectId == d.ProjectId) && (o.PropertyType is null || o.PropertyType == type))
            .OrderByDescending(o => (o.ProjectId is not null ? 2 : 0) + (o.PropertyType is not null ? 1 : 0))
            .FirstOrDefault();
    }

    /// <summary>The period a date belongs to (MONTH yyyy-MM, QUARTER yyyy-Qn, CUSTOM window) or null when outside the custom window / no period.</summary>
    public static (string Key, DateOnly Start, DateOnly End)? PeriodOf(CommissionPeriod? p, DateOnly date)
    {
        if (p is null) return null;
        switch (p.Kind)
        {
            case "MONTH":
            {
                var start = new DateOnly(date.Year, date.Month, 1);
                return ($"{date:yyyy-MM}", start, start.AddMonths(1).AddDays(-1));
            }
            case "QUARTER":
            {
                var q = (date.Month - 1) / 3 + 1;
                var start = new DateOnly(date.Year, (q - 1) * 3 + 1, 1);
                return ($"{date.Year}-Q{q}", start, start.AddMonths(3).AddDays(-1));
            }
            default:
                return date >= p.From!.Value && date <= p.To!.Value ? ($"{p.From:yyyy-MM-dd}_{p.To:yyyy-MM-dd}", p.From.Value, p.To.Value) : null;
        }
    }

    private static (DateOnly Start, DateOnly End) PeriodRange(CommissionPeriod p, string key)
    {
        if (p.Kind == "CUSTOM") return (p.From!.Value, p.To!.Value);
        if (p.Kind == "MONTH")
        {
            var start = DateOnly.ParseExact(key + "-01", "yyyy-MM-dd");
            return (start, start.AddMonths(1).AddDays(-1));
        }
        var year = int.Parse(key[..4]);
        var quarter = key[^1] - '0';
        var s = new DateOnly(year, (quarter - 1) * 3 + 1, 1);
        return (s, s.AddMonths(3).AddDays(-1));
    }
}
