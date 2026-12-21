using LandBase.Modules.Property.Contracts;
using LandBase.SharedKernel;
using D = LandBase.Modules.Property.Contracts.StatusDimensions;
using K = LandBase.Modules.Property.Contracts.TriggerKinds;

namespace LandBase.Modules.Property;

/// <summary>A status transition allowed by the system layer of the configuration (10 §5.1).</summary>
public sealed record StatusTransition(string Dimension, string From, string To, string TriggerKind, IReadOnlyList<string> Sources,
    string? Permission = null, IReadOnlyList<string>? Guards = null, bool RequiresReason = false);

/// <summary>A cross-dimension constraint (10 §5.2): when <see cref="IfDimension"/> is in <see cref="IfStatuses"/>, <see cref="ThenDimension"/> must be
/// in <see cref="ThenAllowed"/>.</summary>
public sealed record StatusConstraint(string Code, string IfDimension, IReadOnlyList<string> IfStatuses, string ThenDimension,
    IReadOnlyList<string> ThenAllowed, string Severity, string Message);

/// <summary>Facts the rules need about a property, read under UPDLOCK (10 §4.2 step 1).</summary>
public sealed record PropertyState(long Id, long LegalEntityId, long ProjectId, long SubdivisionId, string PropertyCategory, string ProjectType,
    IReadOnlyDictionary<string, string> Statuses, int StatusVersion, int OpenDefectCount);

/// <summary>Facts the guards need, collected before the rules run (the rules themselves do no I/O).</summary>
public sealed record GuardContext(string SalesGateLevel, bool HasActivePrice, DateOnly BusinessDate);

/// <summary>
/// The system layer of the property status configuration (10 §2.2, §3, §5): standard codes, owners, transitions, default disabled codes
/// and the system constraints. Tenant layers (labels, enable/disable, extra transitions/constraints – versioned and approved) come in a later
/// slice; until then every tenant runs on these defaults. Pure: unit-tested without a database.
/// </summary>
public static class PropertyStatusRules
{
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Codes = new Dictionary<string, IReadOnlyList<string>>
    {
        [D.Sales] = ["NOT_RELEASED", "READY_FOR_SALE", "AVAILABLE", "LOCKED", "SUSPENDED", "HOLD", "BOOKED", "DEPOSITED", "CONTRACT_SIGNED", "LIQUIDATING", "CANCELLED"],
        [D.Payment] = ["NONE", "ON_TRACK", "AWAITING_PAYMENT", "PARTIALLY_PAID", "OVERDUE", "FULLY_PAID", "REFUND_PROCESSING", "REFUNDED"],
        [D.Construction] = ["NOT_STARTED", "FOUNDATION", "STRUCTURE", "FINISHING", "INTERNAL_INSPECTION", "AWAITING_ACCEPTANCE", "TECHNICALLY_ACCEPTED",
            "HANDOVER_READY", "NOT_HANDOVER_READY"],
        [D.Handover] = ["NOT_PLANNED", "PENDING_ELIGIBILITY", "ELIGIBLE", "AWAITING_REGISTRATION", "SCHEDULED", "NOTIFIED", "INSPECTING",
            "MINUTES_DRAFTING", "HANDED_OVER_WITH_DEFECTS", "HANDED_OVER", "REFUSED", "POSTPONED", "APPOINTMENT_CANCELLED"],
        [D.Legal] = ["DOSSIER_INCOMPLETE", "DOSSIER_IN_PROGRESS", "DOSSIER_COMPLETE", "CERTIFICATE_PROCESSING", "CERTIFICATE_ISSUED", "CERTIFICATE_DELIVERED"],
        [D.Occupancy] = ["NOT_IN_USE", "HANDED_OVER", "IN_USE", "LEASED"],
        [D.Warranty] = ["NOT_STARTED", "UNDER_WARRANTY", "WARRANTY_ENDED"],
    };

    public static readonly IReadOnlyDictionary<string, string> Initial = Codes.ToDictionary(c => c.Key, c => c.Value[0]);

    /// <summary>Column of each dimension on prop.Property.</summary>
    public static readonly IReadOnlyDictionary<string, string> Columns = new Dictionary<string, string>
    {
        [D.Sales] = "SalesStatus", [D.Payment] = "PaymentStatus", [D.Construction] = "ConstructionStatus", [D.Handover] = "HandoverStatus",
        [D.Legal] = "LegalStatus", [D.Occupancy] = "OccupancyStatus", [D.Warranty] = "WarrantyStatus",
    };

    /// <summary>Modules allowed to write each dimension (10 §2.1: one dimension – its owners). "prop" covers manual commands of M06.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Owners = new Dictionary<string, IReadOnlySet<string>>
    {
        [D.Sales] = new HashSet<string> { "sal", "prop" },
        [D.Payment] = new HashSet<string> { "col" },
        [D.Construction] = new HashSet<string> { "prj", "ops", "hdo", "prop" },
        [D.Handover] = new HashSet<string> { "hdo" },
        [D.Legal] = new HashSet<string> { "lgl", "prop" },
        [D.Occupancy] = new HashSet<string> { "hdo", "cs" },
        [D.Warranty] = new HashSet<string> { "hdo" },
    };

    /// <summary>Default template (10 §3.2): land plots have no foundation/structure stage and are not leased (tenants may re-enable later).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlySet<string>>> DisabledByCategory =
        new Dictionary<string, IReadOnlyDictionary<string, IReadOnlySet<string>>>
        {
            ["LAND_PLOT"] = new Dictionary<string, IReadOnlySet<string>>
            {
                [D.Construction] = new HashSet<string> { "FOUNDATION", "STRUCTURE" },
                [D.Occupancy] = new HashSet<string> { "LEASED" },
            },
        };

    public const string GuardSalesGateHold = "SALES_GATE_HOLD";
    public const string GuardSalesGateDeposit = "SALES_GATE_DEPOSIT";
    public const string GuardHasActivePrice = "HAS_ACTIVE_PRICE";
    public const string GuardRereleasePolicy = "RERELEASE_POLICY";
    public const string GuardCertDelivery = "CERT_DELIVERY";

    private static readonly string[] Sal = ["sal"];
    private static readonly string[] Hdo = ["hdo"];

    private static readonly string[] ConstructionSteps = ConstructionProgress.Steps.ToArray();

    public static readonly IReadOnlyList<StatusTransition> Transitions = BuildTransitions();

    private static List<StatusTransition> BuildTransitions()
    {
        var t = new List<StatusTransition>
        {
            // SALES (10 §5.1). Releasing needs an open sales gate and an active price; transaction-driven moves come from M09 (sal).
            new(D.Sales, "NOT_RELEASED", "READY_FOR_SALE", K.Event, ["prop"]),
            new(D.Sales, "READY_FOR_SALE", "AVAILABLE", K.Command, ["prop"], PropertyPermissions.Release, [GuardSalesGateHold, GuardHasActivePrice]),
            new(D.Sales, "AVAILABLE", "LOCKED", K.Command, ["prop"], PropertyPermissions.Lock, RequiresReason: true),
            // LD-015 / CR-04 (A03-L2): unlocking opens the unit for sale again, so it passes the same guard as the release command.
            new(D.Sales, "LOCKED", "AVAILABLE", K.Command, ["prop"], PropertyPermissions.Lock, [GuardSalesGateHold, GuardHasActivePrice], true),
            new(D.Sales, "AVAILABLE", "HOLD", K.Command, Sal, Guards: [GuardSalesGateHold]),
            new(D.Sales, "HOLD", "BOOKED", K.Command, Sal, Guards: [GuardSalesGateDeposit]),
            new(D.Sales, "BOOKED", "DEPOSITED", K.Command, Sal, Guards: [GuardSalesGateDeposit]),
            new(D.Sales, "DEPOSITED", "CONTRACT_SIGNED", K.Command, Sal),
            new(D.Sales, "HOLD", "AVAILABLE", K.Command, Sal),
            new(D.Sales, "HOLD", "AVAILABLE", K.Job, Sal),
            new(D.Sales, "BOOKED", "AVAILABLE", K.Command, Sal),
            new(D.Sales, "BOOKED", "AVAILABLE", K.Job, Sal),   // LD-003: unpaid deposit offer expired by the system
            new(D.Sales, "BOOKED", "CANCELLED", K.Command, Sal),
            new(D.Sales, "DEPOSITED", "CANCELLED", K.Command, Sal),
            new(D.Sales, "CONTRACT_SIGNED", "LIQUIDATING", K.Command, Sal),
            new(D.Sales, "LIQUIDATING", "CANCELLED", K.Command, Sal),
            new(D.Sales, "LIQUIDATING", "CONTRACT_SIGNED", K.Command, Sal),
            new(D.Sales, "CANCELLED", "AVAILABLE", K.Command, ["prop"], PropertyPermissions.Rerelease, [GuardRereleasePolicy, GuardHasActivePrice], true),
            new(D.Sales, "CANCELLED", "LOCKED", K.Command, ["prop"], PropertyPermissions.Rerelease, [GuardRereleasePolicy], true),
            new(D.Sales, "CANCELLED", "NOT_RELEASED", K.Command, ["prop"], PropertyPermissions.Rerelease, [GuardRereleasePolicy], true),
            // SUSPENDED (ADR-114): an unsold unit withdrawn from sale for a legal/technical reason. Resuming never opens it for sale directly:
            // it goes back to READY_FOR_SALE (only with an active price) or NOT_RELEASED, and the release command re-checks gate and price.
            new(D.Sales, "NOT_RELEASED", "SUSPENDED", K.Command, ["prop"], PropertyPermissions.Suspend, RequiresReason: true),
            new(D.Sales, "READY_FOR_SALE", "SUSPENDED", K.Command, ["prop"], PropertyPermissions.Suspend, RequiresReason: true),
            new(D.Sales, "AVAILABLE", "SUSPENDED", K.Command, ["prop"], PropertyPermissions.Suspend, RequiresReason: true),
            new(D.Sales, "LOCKED", "SUSPENDED", K.Command, ["prop"], PropertyPermissions.Suspend, RequiresReason: true),
            new(D.Sales, "SUSPENDED", "READY_FOR_SALE", K.Command, ["prop"], PropertyPermissions.Suspend, [GuardHasActivePrice], true),
            new(D.Sales, "SUSPENDED", "NOT_RELEASED", K.Command, ["prop"], PropertyPermissions.Suspend, RequiresReason: true),
            // CONSTRUCTION: technical conditions of the handover module.
            new(D.Construction, "TECHNICALLY_ACCEPTED", "HANDOVER_READY", K.Event, Hdo),
            new(D.Construction, "NOT_HANDOVER_READY", "HANDOVER_READY", K.Event, Hdo),
            new(D.Construction, "HANDOVER_READY", "NOT_HANDOVER_READY", K.Event, Hdo),
            // HANDOVER (10 §8.1): commands of M21.
            new(D.Handover, "NOT_PLANNED", "PENDING_ELIGIBILITY", K.Command, Hdo),
            new(D.Handover, "PENDING_ELIGIBILITY", "ELIGIBLE", K.Command, Hdo, "hdo.eligibility.confirm"),
            new(D.Handover, "ELIGIBLE", "AWAITING_REGISTRATION", K.Command, Hdo),
            new(D.Handover, "ELIGIBLE", "SCHEDULED", K.Command, Hdo),
            new(D.Handover, "AWAITING_REGISTRATION", "SCHEDULED", K.Command, Hdo),
            new(D.Handover, "SCHEDULED", "NOTIFIED", K.Command, Hdo),
            new(D.Handover, "NOTIFIED", "INSPECTING", K.Command, Hdo),
            new(D.Handover, "SCHEDULED", "INSPECTING", K.Command, Hdo),
            new(D.Handover, "INSPECTING", "MINUTES_DRAFTING", K.Command, Hdo),
            new(D.Handover, "MINUTES_DRAFTING", "HANDED_OVER", K.Command, Hdo, "hdo.handover.complete"),
            new(D.Handover, "MINUTES_DRAFTING", "HANDED_OVER_WITH_DEFECTS", K.Command, Hdo, "hdo.handover.complete"),
            new(D.Handover, "HANDED_OVER_WITH_DEFECTS", "HANDED_OVER", K.Command, Hdo),
            new(D.Handover, "INSPECTING", "REFUSED", K.Command, Hdo, RequiresReason: true),
            new(D.Handover, "MINUTES_DRAFTING", "REFUSED", K.Command, Hdo, RequiresReason: true),
            new(D.Handover, "REFUSED", "PENDING_ELIGIBILITY", K.Command, Hdo),
            new(D.Handover, "SCHEDULED", "APPOINTMENT_CANCELLED", K.Command, Hdo, RequiresReason: true),
            new(D.Handover, "NOTIFIED", "APPOINTMENT_CANCELLED", K.Command, Hdo, RequiresReason: true),
            new(D.Handover, "APPOINTMENT_CANCELLED", "AWAITING_REGISTRATION", K.Command, Hdo),
            new(D.Handover, "ELIGIBLE", "POSTPONED", K.Command, Hdo, RequiresReason: true),
            new(D.Handover, "SCHEDULED", "POSTPONED", K.Command, Hdo, RequiresReason: true),
            new(D.Handover, "NOTIFIED", "POSTPONED", K.Command, Hdo, RequiresReason: true),
            new(D.Handover, "INSPECTING", "POSTPONED", K.Command, Hdo, RequiresReason: true),
            new(D.Handover, "POSTPONED", "PENDING_ELIGIBILITY", K.Command, Hdo),
            // LEGAL: certificate dossier events of M05.
            new(D.Legal, "DOSSIER_INCOMPLETE", "DOSSIER_IN_PROGRESS", K.Event, ["lgl"]),
            new(D.Legal, "DOSSIER_IN_PROGRESS", "DOSSIER_COMPLETE", K.Event, ["lgl"]),
            new(D.Legal, "DOSSIER_COMPLETE", "CERTIFICATE_PROCESSING", K.Event, ["lgl"]),
            new(D.Legal, "CERTIFICATE_PROCESSING", "CERTIFICATE_ISSUED", K.Event, ["lgl"]),
            new(D.Legal, "CERTIFICATE_ISSUED", "CERTIFICATE_DELIVERED", K.Event, ["lgl"], Guards: [GuardCertDelivery]),
            // OCCUPANCY and WARRANTY.
            new(D.Occupancy, "NOT_IN_USE", "HANDED_OVER", K.Command, Hdo),
            new(D.Occupancy, "HANDED_OVER", "IN_USE", K.Command, ["cs"], "cs.occupancy.update"),
            new(D.Occupancy, "IN_USE", "HANDED_OVER", K.Command, ["cs"], "cs.occupancy.update"),
            new(D.Occupancy, "IN_USE", "LEASED", K.Command, ["cs"], "cs.occupancy.update"),
            new(D.Occupancy, "LEASED", "IN_USE", K.Command, ["cs"], "cs.occupancy.update"),
            new(D.Warranty, "NOT_STARTED", "UNDER_WARRANTY", K.Command, Hdo),
            new(D.Warranty, "UNDER_WARRANTY", "WARRANTY_ENDED", K.Job, Hdo),
        };
        // CONSTRUCTION progress: forward one stage at a time (skipping stages disabled for the property), by progress events of M04/M14 or by a
        // manual override of M06 with a reason (10 §5.1). A step backwards is a correction (later slice, workflow PROPERTY_STATUS_CORRECTION).
        for (var i = 0; i < ConstructionSteps.Length - 1; i++)
            for (var j = i + 1; j < ConstructionSteps.Length; j++)
            {
                t.Add(new(D.Construction, ConstructionSteps[i], ConstructionSteps[j], K.Event, ["prj", "ops"]));
                t.Add(new(D.Construction, ConstructionSteps[i], ConstructionSteps[j], K.Command, ["prop"], PropertyPermissions.StatusChange, RequiresReason: true));
            }
        // PAYMENT is derived by M12 from the instalments; any change is a recomputation (10 §2.2).
        foreach (var from in Codes[D.Payment])
            foreach (var to in Codes[D.Payment].Where(x => x != from))
                t.Add(new(D.Payment, from, to, K.Derived, ["col"]));
        return t;
    }

    /// <summary>Sales statuses without a buyer (no transaction): the inventory proper.</summary>
    public static readonly IReadOnlyList<string> Unsold = ["NOT_RELEASED", "READY_FOR_SALE", "AVAILABLE", "LOCKED", "SUSPENDED"];
    private static readonly string[] Handed = ["HANDED_OVER", "HANDED_OVER_WITH_DEFECTS"];

    public static readonly IReadOnlyList<StatusConstraint> Constraints =
    [
        new("C01", D.Sales, Unsold.ToArray(), D.Payment, ["NONE"], "BLOCK", "Căn chưa có người mua thì không có thanh toán."),
        new("C01", D.Sales, Unsold.ToArray(), D.Handover, ["NOT_PLANNED"], "BLOCK", "Căn chưa có người mua thì không có bàn giao."),
        new("C01", D.Sales, Unsold.ToArray(), D.Occupancy, ["NOT_IN_USE"], "BLOCK", "Căn chưa có người mua thì chưa đưa vào sử dụng."),
        new("C01", D.Sales, Unsold.ToArray(), D.Warranty, ["NOT_STARTED"], "BLOCK", "Căn chưa có người mua thì chưa bảo hành."),
        new("C02", D.Handover, Codes[D.Handover].Where(c => c != "NOT_PLANNED").ToArray(), D.Sales, ["CONTRACT_SIGNED", "LIQUIDATING"], "BLOCK",
            "Chỉ bàn giao căn đã ký hợp đồng."),
        new("C03", D.Handover, ["ELIGIBLE", "AWAITING_REGISTRATION", "SCHEDULED", "NOTIFIED", "INSPECTING", "MINUTES_DRAFTING", "HANDED_OVER_WITH_DEFECTS", "HANDED_OVER"],
            D.Construction, ["HANDOVER_READY"], "BLOCK", "Đủ điều kiện bàn giao tổng thể đòi hỏi đủ điều kiện kỹ thuật."),
        new("C04", D.Handover, Handed, D.Sales, ["CONTRACT_SIGNED"], "BLOCK", "Không bàn giao căn đang thanh lý."),
        new("C05", D.Occupancy, ["HANDED_OVER", "IN_USE", "LEASED"], D.Handover, Handed, "BLOCK", "Chỉ đưa vào sử dụng căn đã bàn giao."),
        new("C06", D.Warranty, ["UNDER_WARRANTY", "WARRANTY_ENDED"], D.Handover, Handed, "BLOCK", "Chỉ bảo hành căn đã bàn giao."),
        new("C07", D.Payment, Codes[D.Payment].Where(c => c != "NONE").ToArray(), D.Sales, Codes[D.Sales].Where(c => c is not ("NOT_RELEASED" or "READY_FOR_SALE" or "LOCKED" or "SUSPENDED")).ToArray(),
            "BLOCK", "Căn chưa mở bán hoặc đang khóa thì không có thanh toán."),
        new("C09", D.Legal, ["CERTIFICATE_DELIVERED"], D.Sales, ["CONTRACT_SIGNED"], "BLOCK", "Chỉ bàn giao GCN cho căn đã ký hợp đồng."),
    ];

    public static bool IsDisabled(string category, string dimension, string status) =>
        DisabledByCategory.TryGetValue(category, out var dims) && dims.TryGetValue(dimension, out var codes) && codes.Contains(status);

    /// <summary>Steps 3–6 of 10 §4.2: dimension and code known, source owns the dimension, target enabled, transition exists for the trigger.</summary>
    public static StatusTransition FindTransition(PropertyState state, StatusChangeCommand cmd)
    {
        if (!Codes.TryGetValue(cmd.Dimension, out var codes)) throw ValidationException.For("dimension", "Chiều trạng thái không hợp lệ.");
        if (!codes.Contains(cmd.ToStatus)) throw ValidationException.For("toStatus", "Mã trạng thái không thuộc chiều này.");
        if (!Owners[cmd.Dimension].Contains(cmd.SourceModule))
            throw new BusinessRuleException("PROP_STATUS_NOT_OWNER", $"Module '{cmd.SourceModule}' không được ghi chiều {cmd.Dimension}.");
        var from = state.Statuses[cmd.Dimension];
        if (from == cmd.ToStatus) throw new BusinessRuleException("PROP_STATUS_TRANSITION_NOT_ALLOWED", "Căn đã ở trạng thái này.");
        if (IsDisabled(state.PropertyCategory, cmd.Dimension, cmd.ToStatus))
            throw new BusinessRuleException("PROP_STATUS_DISABLED", "Trạng thái này không áp dụng cho loại sản phẩm của căn.");
        var t = Transitions.FirstOrDefault(x => x.Dimension == cmd.Dimension && x.From == from && x.To == cmd.ToStatus
                                                && x.TriggerKind == cmd.TriggerKind && x.Sources.Contains(cmd.SourceModule)
                                                && (cmd.Dimension != D.Construction || !SkipsEnabledStage(state.PropertyCategory, from, cmd.ToStatus)));
        return t ?? throw new BusinessRuleException("PROP_STATUS_TRANSITION_NOT_ALLOWED",
            $"Không được chuyển {cmd.Dimension} từ {from} sang {cmd.ToStatus} theo cách này.");
    }

    /// <summary>Construction moves one enabled stage at a time: a jump over a stage that applies to the property is refused.</summary>
    private static bool SkipsEnabledStage(string category, string from, string to)
    {
        var i = Array.IndexOf(ConstructionSteps, from);
        var j = Array.IndexOf(ConstructionSteps, to);
        if (i < 0 || j < 0) return false;
        for (var k = i + 1; k < j; k++)
            if (!IsDisabled(category, D.Construction, ConstructionSteps[k])) return true;
        return false;
    }

    /// <summary>Step 7 (reason, guards) and step 8 (constraints) of 10 §4.2. Returns the WARN constraints; throws on a BLOCK.</summary>
    public static IReadOnlyList<StatusWarning> CheckAfter(PropertyState state, StatusChangeCommand cmd, StatusTransition t, GuardContext g)
    {
        if (t.RequiresReason && string.IsNullOrWhiteSpace(cmd.Reason) && string.IsNullOrWhiteSpace(cmd.ReasonCode))
            throw ValidationException.For("reason", "Chuyển trạng thái này bắt buộc nêu lý do.");
        foreach (var guard in t.Guards ?? [])
            CheckGuard(guard, g);

        var after = new Dictionary<string, string>(state.Statuses) { [cmd.Dimension] = cmd.ToStatus };
        var warnings = new List<StatusWarning>();
        foreach (var c in Constraints)
        {
            if (!c.IfStatuses.Contains(after[c.IfDimension]) || c.ThenAllowed.Contains(after[c.ThenDimension])) continue;
            if (c.Severity == "BLOCK")
                throw new BusinessRuleException("PROP_STATUS_CONFLICT", c.Message, new Dictionary<string, string[]>
                {
                    ["constraintCode"] = [c.Code], ["dimensions"] = [c.IfDimension, c.ThenDimension],
                });
            warnings.Add(new StatusWarning(c.Code, c.Message));
        }
        // C11 (WARN): handed over with defects but no defect open any more – suggest completing the handover.
        if (after[D.Handover] == "HANDED_OVER_WITH_DEFECTS" && state.OpenDefectCount == 0)
            warnings.Add(new StatusWarning("C11", "Đã bàn giao có tồn tại nhưng không còn lỗi mở – cân nhắc chuyển sang Đã bàn giao."));
        return warnings;
    }

    /// <summary>
    /// Guards fail closed: a guard whose data or rule does not exist yet refuses (price lists, re-release policy and certificate delivery
    /// conditions are later slices; see BQ-57, BQ-60).
    /// </summary>
    private static void CheckGuard(string guard, GuardContext g)
    {
        switch (guard)
        {
            case GuardSalesGateHold when !Project.Contracts.SalesGate.AtLeast(g.SalesGateLevel, "HOLD"):
            case GuardSalesGateDeposit when !Project.Contracts.SalesGate.AtLeast(g.SalesGateLevel, "DEPOSIT"):
                throw new BusinessRuleException("SAL_SALES_GATE_CLOSED", $"Cổng mở bán của phân khu đang ở mức {g.SalesGateLevel}, chưa đủ để thực hiện.");
            case GuardHasActivePrice when !g.HasActivePrice:
                throw new BusinessRuleException("PROP_PRICE_NOT_ACTIVE", "Căn chưa có giá trong bảng giá đang hiệu lực.");
            case GuardSalesGateHold or GuardSalesGateDeposit or GuardHasActivePrice:
                return;
            case GuardRereleasePolicy:
                throw new RuleNotConfiguredException("PROP_RERELEASE_POLICY", g.BusinessDate);
            case GuardCertDelivery:
                throw new RuleNotConfiguredException("LGL_CERT_DELIVERY_CONDITIONS", g.BusinessDate);
            default:
                throw new BusinessRuleException("PROP_STATUS_GUARD_FAILED", $"Điều kiện '{guard}' chưa được hỗ trợ.");
        }
    }
}
