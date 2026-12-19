using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Accounting;

/// <summary>gl.trial_balance – trial balance of the requester's legal entity from posted entries (ADR-036). Read only: the assistant never posts.</summary>
public sealed class TrialBalanceTool(LedgerService ledger) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("gl.trial_balance",
        "Bảng cân đối thử từ các bút toán đã ghi sổ của pháp nhân: số dư đầu kỳ, phát sinh trong kỳ, số dư cuối kỳ theo tài khoản và tổng Nợ / Có. " +
        "Chỉ để xem; trợ lý không lập hay ghi sổ bút toán.",
        AccountingModule.Code, "QUERY", ActionLevel.L1Read, Contracts.AccountingPermissions.JournalView,
        AiToolInput.Schema("""{"type":"object","properties":{"from":{"type":"string","description":"yyyy-MM-dd"},"to":{"type":"string","description":"yyyy-MM-dd"}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var tb = await ledger.TrialBalanceAsync(null, AiToolInput.Date(input, "from"), AiToolInput.Date(input, "to"), ct);
        return new AiToolResult(new JsonObject
        {
            ["from"] = tb.From.ToString("yyyy-MM-dd"), ["to"] = tb.To.ToString("yyyy-MM-dd"), ["totalPeriodDebit"] = tb.TotalPeriodDebit,
            ["totalPeriodCredit"] = tb.TotalPeriodCredit, ["balanced"] = tb.Balanced,
            ["rows"] = new JsonArray(tb.Rows.Take(200).Select(r => (JsonNode)new JsonObject
            {
                ["account"] = r.AccountCode, ["name"] = r.AccountName, ["type"] = r.AccountType, ["periodDebit"] = r.PeriodDebit, ["periodCredit"] = r.PeriodCredit,
                ["closingDebit"] = r.ClosingDebit, ["closingCredit"] = r.ClosingCredit,
            }).ToArray()),
        }, DataClass.Confidential);
    }
}

/// <summary>fin.ap_aging – payables aging by supplier (ADR-097). Read only: the assistant never approves, pays or posts.</summary>
public sealed class ApAgingTool(Finance.PayablesReportService reports) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("fin.ap_aging",
        "Tuổi nợ phải trả theo nhà cung cấp (hóa đơn đã chấp nhận còn chưa trả, theo nhóm ngày quá hạn tính từ hạn thanh toán). " +
        "Chỉ để xem; trợ lý không duyệt, không chi tiền, không ghi sổ.",
        AccountingModule.Code, "QUERY", ActionLevel.L1Read, Contracts.FinancePermissions.PayableView,
        AiToolInput.Schema("""{"type":"object","properties":{"asOf":{"type":"string","description":"yyyy-MM-dd"}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var a = await reports.AgingAsync(null, AiToolInput.Date(input, "asOf"), ct);
        return new AiToolResult(new JsonObject
        {
            ["asOf"] = a.AsOf.ToString("yyyy-MM-dd"), ["total"] = a.Total,
            ["totals"] = new JsonObject(a.Totals.Select(t => KeyValuePair.Create(t.Key, (JsonNode?)t.Value))),
            ["suppliers"] = new JsonArray(a.Rows.Take(100).Select(r => (JsonNode)new JsonObject
            {
                ["supplier"] = r.SupplierName, ["total"] = r.Total, ["invoices"] = r.InvoiceCount,
                ["buckets"] = new JsonObject(r.Buckets.Where(b => b.Value != 0).Select(b => KeyValuePair.Create(b.Key, (JsonNode?)b.Value))),
            }).ToArray()),
        }, DataClass.Confidential);
    }
}

/// <summary>fin.cash_position – book balance of the cash books and bank accounts (ADR-097). Read only.</summary>
public sealed class CashPositionTool(Finance.CashAccountService cash) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("fin.cash_position",
        "Số dư sổ quỹ tiền mặt và tài khoản ngân hàng của pháp nhân tại một ngày (số dư đầu kỳ + phiếu thu − phiếu chi). " +
        "Không phải số dư ngân hàng thực tế; chỉ để xem, trợ lý không chi tiền.",
        AccountingModule.Code, "QUERY", ActionLevel.L1Read, Contracts.FinancePermissions.CashView,
        AiToolInput.Schema("""{"type":"object","properties":{"asOf":{"type":"string","description":"yyyy-MM-dd"}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var p = await cash.PositionAsync(AiToolInput.Date(input, "asOf"), ct);
        return new AiToolResult(new JsonObject
        {
            ["asOf"] = p.AsOf.ToString("yyyy-MM-dd"), ["totalCash"] = p.TotalCash, ["totalBank"] = p.TotalBank, ["total"] = p.Total,
            ["accounts"] = new JsonArray(p.Accounts.Take(100).Select(a => (JsonNode)new JsonObject
            {
                ["code"] = a.AccountCode, ["name"] = a.AccountName, ["kind"] = a.Kind, ["bank"] = a.BankName, ["balance"] = a.Balance,
            }).ToArray()),
        }, DataClass.Confidential);
    }
}
