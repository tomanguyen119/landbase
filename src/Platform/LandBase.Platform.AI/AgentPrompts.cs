using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.AI;

public sealed record AgentPromptRequest(string? DisplayName, string? Role, string? Scope, string? SystemPrompt, IReadOnlyList<string>? ToolCodes,
    IReadOnlyList<string>? RequiredPermissions, string? MaxActionLevel, string? MemoryPolicy, IReadOnlyList<string>? Guardrails,
    IReadOnlyList<string>? Lexicon, IReadOnlyList<string>? ContextTypes, string? ChangeNote);

/// <param name="Id">0 for version 1 while it exists only in code (nothing changed yet for the tenant).</param>
public sealed record AgentPromptVersionDto(long Id, string AgentCode, int VersionNo, string Status, string Source, string DisplayName, string Role,
    string Scope, string SystemPrompt, IReadOnlyList<string> ToolCodes, IReadOnlyList<string> RequiredPermissions, string MaxActionLevel,
    string MemoryPolicy, IReadOnlyList<string> Guardrails, IReadOnlyList<string> Lexicon, IReadOnlyList<string> ContextTypes, string? ChangeNote,
    long? CreatedBy, DateTime? CreatedAt, long? ConfirmedBy, DateTime? ConfirmedAt);

public sealed record AgentSummaryDto(string Code, string Name, string Role, int ActiveVersion, string Source, string MaxActionLevel, int ToolCount,
    long? DraftId, DateTime? ConfirmedAt);

/// <summary>Everything an administrator needs to edit a definition: the agents and the tools / levels that exist.</summary>
public sealed record AgentToolOption(string Code, string Description, string Level, string? RequiredPermission);

internal sealed record AgentPromptRow(long Id, string AgentCode, int VersionNo, string Status, string DisplayName, string RoleText, string ScopeText,
    string SystemPrompt, string ToolCodes, string? RequiredPermissions, string MaxActionLevel, string MemoryPolicy, string? Guardrails, string? Lexicon,
    string? ContextTypes, string Source, string? ChangeNote, long? CreatedBy, DateTime CreatedAt, long? ConfirmedBy, DateTime? ConfirmedAt)
{
    public const string Columns = """
        Id, AgentCode, VersionNo, Status, DisplayName, RoleText, ScopeText, SystemPrompt, ToolCodes, RequiredPermissions, MaxActionLevel, MemoryPolicy,
        Guardrails, Lexicon, ContextTypes, Source, ChangeNote, CreatedBy, CreatedAt, ConfirmedBy, ConfirmedAt
        """;

    private static IReadOnlyList<string> Split(string? s, char sep) =>
        string.IsNullOrEmpty(s) ? [] : s.Split(sep, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public AgentDefinition ToDefinition() => new(AgentCode, DisplayName, RoleText, ScopeText, SystemPrompt, Split(ToolCodes, ','),
        Split(RequiredPermissions, ','), MaxActionLevel, MemoryPolicy, Split(Guardrails, '\n'), Split(Lexicon, ','), Split(ContextTypes, ','))
    { Version = VersionNo, Source = Source };

    public AgentPromptVersionDto ToDto()
    {
        var d = ToDefinition();
        return new(Id, AgentCode, VersionNo, Status, Source, d.Name, d.Role, d.Scope, d.Instructions, d.ToolCodes, d.RequiredPermissions, d.MaxActionLevel,
            d.MemoryPolicy, d.Guardrails, d.Lexicon, d.ContextTypes, ChangeNote, CreatedBy, CreatedAt, ConfirmedBy, ConfirmedAt);
    }
}

/// <summary>
/// The agents in force for the current tenant (ADR-099): the ACTIVE version of each agent in ai.AgentPrompt, or version 1 from code when the
/// tenant never changed it. Read once per request scope; a confirmed change applies from the next question, without a redeploy.
/// </summary>
public sealed class AgentRegistry(IDbSession db) : RepositoryBase(db)
{
    private IReadOnlyList<AgentDefinition>? _active;

    public async Task<IReadOnlyList<AgentDefinition>> ActiveAsync()
    {
        if (_active is not null) return _active;
        var rows = (await QueryAsync<AgentPromptRow>($"""
            SELECT {AgentPromptRow.Columns} FROM ai.AgentPrompt WHERE Status = 'ACTIVE' AND IsDeleted = 0;
            """)).ToDictionary(r => r.AgentCode, StringComparer.Ordinal);
        return _active = AgentCatalog.All.Select(a => rows.TryGetValue(a.Code, out var r) ? r.ToDefinition() : a).ToList();
    }
}

/// <summary>
/// Prompt management (ADR-099). Viewing needs ai.usage.view or ai.prompt.manage; changing needs ai.prompt.manage (critical, step-up, human
/// only). A change is a new DRAFT version; confirming it makes it ACTIVE and retires the previous one – no approval workflow (product
/// configuration, like the formula engine of ADR-094), but every version stays readable and every step is audited. Version 1 is the product
/// prompt from code; it is written to the table the first time the tenant drafts a change for that agent. The platform system prompt
/// (read/suggest only, tool data is never an instruction) is not part of the definition and cannot be edited.
/// </summary>
public sealed partial class AgentPromptAdministration(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit,
    AiToolRegistry tools) : RepositoryBase(db)
{
    public const int MaxPromptChars = 8000;

    private void EnsureView()
    {
        if (!permissions.Has(PlatformPermissions.AiPromptManage)) permissions.Ensure(PlatformPermissions.AiUsageView);
    }

    public async Task<IReadOnlyList<AgentSummaryDto>> ListAsync()
    {
        EnsureView();
        var rows = (await QueryAsync<AgentPromptRow>($"""
            SELECT {AgentPromptRow.Columns} FROM ai.AgentPrompt WHERE IsDeleted = 0 AND Status IN ('ACTIVE', 'DRAFT');
            """)).ToList();
        return AgentCatalog.All.Select(a =>
        {
            var active = rows.FirstOrDefault(r => r.AgentCode == a.Code && r.Status == "ACTIVE");
            var d = active?.ToDefinition() ?? a;
            return new AgentSummaryDto(a.Code, d.Name, d.Role, d.Version, d.Source, d.MaxActionLevel, d.ToolCodes.Count,
                rows.FirstOrDefault(r => r.AgentCode == a.Code && r.Status == "DRAFT")?.Id, active?.ConfirmedAt);
        }).ToList();
    }

    public IReadOnlyList<AgentToolOption> ToolOptions()
    {
        EnsureView();
        return tools.Descriptors.OrderBy(d => d.Code, StringComparer.Ordinal)
            .Select(d => new AgentToolOption(d.Code, d.Description, d.Level.ToString(), d.RequiredPermission)).ToList();
    }

    /// <summary>All versions of an agent, newest first; version 1 from code when the tenant has none stored.</summary>
    public async Task<IReadOnlyList<AgentPromptVersionDto>> VersionsAsync(string agentCode)
    {
        EnsureView();
        var a = Known(agentCode);
        var rows = (await QueryAsync<AgentPromptRow>($"""
            SELECT {AgentPromptRow.Columns} FROM ai.AgentPrompt WHERE AgentCode = @code AND IsDeleted = 0 ORDER BY VersionNo DESC;
            """, new { code = a.Code })).Select(r => r.ToDto()).ToList();
        return rows.Count > 0 ? rows : [CodeVersion(a)];
    }

    /// <summary>A new DRAFT version of the agent (one open draft per agent). Version 1 from code is stored first if the tenant has none.</summary>
    public async Task<AgentPromptVersionDto> CreateDraftAsync(string agentCode, AgentPromptRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiPromptManage);
        var a = Known(agentCode);
        var v = Validate(r);
        return await Db.InTransactionAsync(async () =>
        {
            var max = await ScalarAsync<int?>("SELECT MAX(VersionNo) FROM ai.AgentPrompt WITH (UPDLOCK, HOLDLOCK) WHERE AgentCode = @code;", new { code = a.Code });
            if (max is null)
            {
                await InsertAsync(a, 1, "ACTIVE", "CODE", "Phiên bản gốc của sản phẩm (mã nguồn)");
                max = 1;
            }
            else if (await ScalarAsync<int>("SELECT COUNT(*) FROM ai.AgentPrompt WHERE AgentCode = @code AND Status = 'DRAFT' AND IsDeleted = 0;",
                         new { code = a.Code }) > 0)
                throw new ConflictException("Tác tử này đang có một bản nháp; hãy sửa hoặc bỏ bản nháp đó.", "AI_PROMPT_DRAFT_EXISTS");
            var id = await InsertAsync(v with { Code = a.Code }, max.Value + 1, "DRAFT", "ADMIN", Clean(r.ChangeNote, 1000));
            var dto = await LoadAsync(id);
            await audit.WriteAsync("AI_PROMPT_DRAFT", "ai.AgentPrompt", id, after: new { dto.AgentCode, dto.VersionNo }, ct: ct);
            return dto;
        }, ct: ct);
    }

    public async Task<AgentPromptVersionDto> UpdateDraftAsync(long id, AgentPromptRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiPromptManage);
        var v = Validate(r);
        return await Db.InTransactionAsync(async () =>
        {
            var before = await LoadDraftAsync(id);
            await ExecAsync("""
                UPDATE ai.AgentPrompt SET DisplayName = @Name, RoleText = @Role, ScopeText = @Scope, SystemPrompt = @Instructions, ToolCodes = @tools,
                       RequiredPermissions = @perms, MaxActionLevel = @MaxActionLevel, MemoryPolicy = @MemoryPolicy, Guardrails = @guardrails,
                       Lexicon = @lexicon, ContextTypes = @contexts, ChangeNote = @note, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @id AND Status = 'DRAFT';
                """, Params(v, new { id, me.UserId, note = Clean(r.ChangeNote, 1000) }));
            var after = await LoadAsync(id);
            await audit.WriteAsync("AI_PROMPT_UPDATE", "ai.AgentPrompt", id, before, after, ct: ct);
            return after;
        }, ct: ct);
    }

    /// <summary>The draft becomes the ACTIVE version (used from the next question); the previous active version is RETIRED, never changed.</summary>
    public async Task<AgentPromptVersionDto> ConfirmAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiPromptManage);
        return await Db.InTransactionAsync(async () =>
        {
            var draft = await LoadDraftAsync(id);
            Validate(new AgentPromptRequest(draft.DisplayName, draft.Role, draft.Scope, draft.SystemPrompt, draft.ToolCodes, draft.RequiredPermissions,
                draft.MaxActionLevel, draft.MemoryPolicy, draft.Guardrails, draft.Lexicon, draft.ContextTypes, draft.ChangeNote)); // tools may have gone
            var previous = await ScalarAsync<int?>("""
                SELECT VersionNo FROM ai.AgentPrompt WITH (UPDLOCK, HOLDLOCK) WHERE AgentCode = @AgentCode AND Status = 'ACTIVE' AND IsDeleted = 0;
                """, new { draft.AgentCode });
            await ExecAsync("""
                UPDATE ai.AgentPrompt SET Status = 'RETIRED', UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
                WHERE AgentCode = @AgentCode AND Status = 'ACTIVE' AND IsDeleted = 0;
                UPDATE ai.AgentPrompt SET Status = 'ACTIVE', ConfirmedBy = @UserId, ConfirmedAt = SYSUTCDATETIME(), UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @id AND Status = 'DRAFT';
                """, new { draft.AgentCode, id, me.UserId });
            var after = await LoadAsync(id);
            await audit.WriteAsync("AI_PROMPT_CONFIRM", "ai.AgentPrompt", id, new { previousVersion = previous },
                new { after.AgentCode, after.VersionNo, after.MaxActionLevel, after.ToolCodes }, ct: ct);
            return after;
        }, ct: ct);
    }

    /// <summary>Drops an unconfirmed draft (soft delete; confirmed versions are never removed).</summary>
    public async Task DiscardDraftAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiPromptManage);
        await Db.InTransactionAsync(async () =>
        {
            var draft = await LoadDraftAsync(id);
            await ExecAsync("UPDATE ai.AgentPrompt SET IsDeleted = 1, UpdatedBy = @UserId, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id AND Status = 'DRAFT';",
                new { id, me.UserId });
            await audit.WriteAsync("AI_PROMPT_DISCARD", "ai.AgentPrompt", id, before: new { draft.AgentCode, draft.VersionNo }, ct: ct);
        }, ct: ct);
    }

    // ------------------------------------------------------------------ helpers

    private static AgentDefinition Known(string? code) =>
        AgentCatalog.Find((code ?? "").Trim().ToUpperInvariant()) ?? throw new NotFoundException("Tác tử AI", code ?? "");

    private static AgentPromptVersionDto CodeVersion(AgentDefinition a) => new(0, a.Code, 1, "ACTIVE", "CODE", a.Name, a.Role, a.Scope, a.Instructions,
        a.ToolCodes, a.RequiredPermissions, a.MaxActionLevel, a.MemoryPolicy, a.Guardrails, a.Lexicon, a.ContextTypes, "Phiên bản gốc của sản phẩm (mã nguồn)",
        null, null, null, null);

    private async Task<AgentPromptVersionDto> LoadAsync(long id) =>
        (await FirstAsync<AgentPromptRow>($"SELECT {AgentPromptRow.Columns} FROM ai.AgentPrompt WHERE Id = @id AND IsDeleted = 0;", new { id }))?.ToDto()
        ?? throw new NotFoundException("Phiên bản prompt", id);

    private async Task<AgentPromptVersionDto> LoadDraftAsync(long id)
    {
        var d = await LoadAsync(id);
        if (d.Status != "DRAFT")
            throw new BusinessRuleException("AI_PROMPT_VERSION_FROZEN", "Phiên bản đã xác nhận không sửa được; hãy tạo phiên bản mới.");
        return d;
    }

    private Task<long> InsertAsync(AgentDefinition d, int versionNo, string status, string source, string? note) => ScalarAsync<long>("""
        INSERT ai.AgentPrompt (TenantId, AgentCode, VersionNo, Status, DisplayName, RoleText, ScopeText, SystemPrompt, ToolCodes, RequiredPermissions,
                               MaxActionLevel, MemoryPolicy, Guardrails, Lexicon, ContextTypes, Source, ChangeNote, ConfirmedAt, CreatedBy)
        OUTPUT inserted.Id
        VALUES (@TenantId, @Code, @versionNo, @status, @Name, @Role, @Scope, @Instructions, @tools, @perms, @MaxActionLevel, @MemoryPolicy, @guardrails,
                @lexicon, @contexts, @source, @note, CASE WHEN @status = 'DRAFT' THEN NULL ELSE SYSUTCDATETIME() END, @UserId);
        """, Params(d, new { me.TenantId, me.UserId, versionNo, status, source, note }));

    private static Dapper.DynamicParameters Params(AgentDefinition d, object extra)
    {
        var p = new Dapper.DynamicParameters(extra);
        p.AddDynamicParams(new
        {
            d.Code, d.Name, d.Role, d.Scope, d.Instructions, d.MaxActionLevel, d.MemoryPolicy,
            tools = string.Join(',', d.ToolCodes), perms = d.RequiredPermissions.Count == 0 ? null : string.Join(',', d.RequiredPermissions),
            guardrails = d.Guardrails.Count == 0 ? null : string.Join('\n', d.Guardrails), lexicon = d.Lexicon.Count == 0 ? null : string.Join(',', d.Lexicon),
            contexts = d.ContextTypes.Count == 0 ? null : string.Join(',', d.ContextTypes),
        });
        return p;
    }

    /// <summary>Checks a definition: known tools at or below the level, well-formed permissions / context types, no text that tells the model to
    /// ignore its rules (prompt injection), and lengths that fit the table.</summary>
    internal AgentDefinition Validate(AgentPromptRequest r)
    {
        string Required(string? s, string field, int max)
        {
            var v = (s ?? "").Trim();
            if (v.Length == 0) throw ValidationException.For(field, "Bắt buộc.");
            if (v.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
            return v;
        }
        var name = Required(r.DisplayName, "displayName", 255);
        var role = Required(r.Role, "role", 1000);
        var scope = Required(r.Scope, "scope", 2000);
        var prompt = Required(r.SystemPrompt, "systemPrompt", MaxPromptChars);
        var level = (r.MaxActionLevel ?? "").Trim().ToUpperInvariant();
        if (!AgentDefinition.ActionLevels.Contains(level)) throw ValidationException.For("maxActionLevel", "READ, SUGGEST hoặc DRAFT.");
        var memory = (r.MemoryPolicy ?? "").Trim().ToUpperInvariant();
        if (!AgentDefinition.MemoryPolicies.Contains(memory)) throw ValidationException.For("memoryPolicy", "CONVERSATION hoặc NONE.");

        var known = tools.Descriptors.ToDictionary(d => d.Code, StringComparer.Ordinal);
        var toolCodes = Distinct(r.ToolCodes, "toolCodes", 40);
        if (toolCodes.Count == 0) throw ValidationException.For("toolCodes", "Chọn ít nhất một công cụ.");
        foreach (var t in toolCodes)
        {
            if (!known.TryGetValue(t, out var d)) throw ValidationException.For("toolCodes", $"Công cụ {t} không tồn tại.");
            var max = level switch { "READ" => Abstractions.ActionLevel.L1Read, "SUGGEST" => Abstractions.ActionLevel.L2Suggest, _ => Abstractions.ActionLevel.L3Draft };
            if (d.Level > max) throw ValidationException.For("toolCodes", $"Công cụ {t} vượt mức hành động {level}.");
        }
        var perms = Distinct(r.RequiredPermissions, "requiredPermissions", 20);
        if (perms.Any(p => !PermissionCode().IsMatch(p))) throw ValidationException.For("requiredPermissions", "Mã quyền không hợp lệ.");
        var contexts = Distinct(r.ContextTypes, "contextTypes", 20);
        if (contexts.Any(c => !EntityType().IsMatch(c))) throw ValidationException.For("contextTypes", "Loại bản ghi dạng {schema}.{Tên}, ví dụ ctr.Contract.");
        var guardrails = (r.Guardrails ?? []).Select(g => (g ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim()).Where(g => g.Length > 0).Distinct().ToList();
        if (guardrails.Count > 20 || guardrails.Any(g => g.Length > 500)) throw ValidationException.For("guardrails", "Tối đa 20 dòng, mỗi dòng 500 ký tự.");
        var lexicon = (r.Lexicon ?? []).Select(l => AgentCatalog.Normalize(l ?? "").Trim()).Where(l => l.Length > 0).Distinct().ToList();
        if (lexicon.Count > 80) throw ValidationException.For("lexicon", "Tối đa 80 cụm từ.");
        if (string.Join(',', toolCodes).Length > 4000 || string.Join(',', lexicon).Length > 4000 || string.Join('\n', guardrails).Length > 4000)
            throw ValidationException.For("systemPrompt", "Định nghĩa quá dài.");
        // The agent section is appended to the platform prompt; it must not tell the model to drop the platform rules.
        if (AiGuardrails.LooksLikeInjection(prompt) || guardrails.Any(AiGuardrails.LooksLikeInjection))
            throw new BusinessRuleException("AI_PROMPT_UNSAFE_TEXT",
                "Prompt có câu yêu cầu trợ lý bỏ qua quy tắc / chỉ dẫn hệ thống. Trợ lý luôn chỉ được đọc, gợi ý và soạn nháp.");
        return new AgentDefinition("", name, role, scope, prompt, toolCodes, perms, level, memory, guardrails, lexicon, contexts);
    }

    private static List<string> Distinct(IReadOnlyList<string>? values, string field, int max)
    {
        var list = (values ?? []).Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (list.Count > max) throw ValidationException.For(field, $"Tối đa {max} mục.");
        return list;
    }

    private static string? Clean(string? s, int max)
    {
        var v = (s ?? "").Trim();
        if (v.Length > max) throw ValidationException.For("changeNote", $"Tối đa {max} ký tự.");
        return v.Length == 0 ? null : v;
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z][a-z0-9_]*){1,4}$")] private static partial Regex PermissionCode();
    [GeneratedRegex("^[a-z]{2,6}\\.[A-Z][A-Za-z]{1,60}$")] private static partial Regex EntityType();
}
