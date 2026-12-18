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
