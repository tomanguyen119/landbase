using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Crm;

public sealed record IdentityInput(string? IdType, string? IdNumber, DateOnly? IssuedDate, string? IssuedPlace, DateOnly? ExpiryDate, bool? IsPrimary);
public sealed record ContactInput(string? Channel, string? Value, string? AddressType, bool? IsPrimary);
public sealed record ConsentInput(string? PurposeCode, string? PolicyVersion, bool? Granted, string? Channel, long? EvidenceDocumentId);

/// <param name="ConfirmNotDuplicate">The user looked at the customers sharing a phone / e-mail and confirms this is another person; the pair
/// is still recorded for review (never merged automatically). Identity numbers are unique: no confirmation overrides them.</param>
public sealed record CreateCustomerRequest(long? LegalEntityId, string? CustomerType, string? FullName, DateOnly? DateOfBirth, string? Gender,
    string? NationalityCode, bool? IsForeigner, string? TaxCode, string? SegmentCode, string? SourceChannel, IReadOnlyList<IdentityInput>? Identities,
    IReadOnlyList<ContactInput>? ContactPoints, IReadOnlyList<ConsentInput>? Consents, bool? ConfirmNotDuplicate);

public sealed record UpdateCustomerRequest(string? FullName, DateOnly? DateOfBirth, string? Gender, string? NationalityCode, bool? IsForeigner,
    string? TaxCode, string? SegmentCode, string? Status, string? RowVersion);

public sealed record AddContactRequest(string? Channel, string? Value, string? AddressType, bool? IsPrimary, bool? ConfirmNotDuplicate);
public sealed record RevealItem(string? Kind, long? Id);
public sealed record RevealRequest(IReadOnlyList<RevealItem>? Items, string? Reason);
public sealed record WithdrawConsentRequest(string? Channel);
/// <param name="Tags">Customer tag codes (ADR-088); <paramref name="TagMatch"/> ANY (default: at least one) or ALL.</param>
public sealed record CustomerListQuery(string? Search, string? Phone, string? IdNumber, string? CustomerType, string? Status, int Page = 1, int PageSize = 50,
    IReadOnlyList<CustomFieldFilter>? CustomFields = null, IReadOnlyList<string>? Tags = null, string? TagMatch = null);
public sealed record CustomerTagRequest(string? TagCode);

public sealed record CustomerListItem(long Id, string CustomerCode, string CustomerType, string FullName, string? PhoneMasked, string? IdNumberMasked,
    string? SegmentCode, string Status, DateTime CreatedAt)
{
    /// <summary>Tag codes (catalogue CRM_CUSTOMER_TAG), ordered; labels / colours come from the catalogue.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}
public sealed record IdentityDto(long Id, string IdType, string IdNumberMasked, DateOnly? IssuedDate, string? IssuedPlace, DateOnly? ExpiryDate,
    bool IsPrimary, DateTime? VerifiedAt);
public sealed record ContactPointDto(long Id, string Channel, string? AddressType, string ValueMasked, bool IsPrimary, bool IsVerified, bool IsActive);
/// <param name="PurposeName">Name of the purpose in the approved CRM_CONSENT_PURPOSES of the customer's legal entity today (null: not configured or
/// no longer listed – show the code).</param>
public sealed record ConsentDto(long Id, string PurposeCode, string PolicyVersion, bool Granted, string Channel, long? EvidenceDocumentId,
    DateTime GrantedAt, DateTime? WithdrawnAt, string? WithdrawnChannel, string? PurposeName = null);
/// <summary>The approved CRM_CONSENT_PURPOSES of the customer's legal entity today (choices of the grant form; Configured = false: no approved
/// version – a grant would be refused with RULE_NOT_CONFIGURED).</summary>
public sealed record ConsentPurposeOptionsDto(bool Configured, long LegalEntityId, string? PolicyVersion, IReadOnlyList<ConsentPurposeOptionDto> Purposes);
public sealed record ConsentPurposeOptionDto(string Code, string Name, IReadOnlyList<string> RequiredFor);
public sealed record CustomerDto(long Id, string CustomerCode, string CustomerType, string FullName, string? DateOfBirthMasked, string? Gender,
    string? NationalityCode, bool IsForeigner, string? TaxCode, long? OwnerUserId, string? SegmentCode, string? SourceChannel, string Status,
    IReadOnlyList<long> LegalEntityIds, IReadOnlyList<IdentityDto> Identities, IReadOnlyList<ContactPointDto> ContactPoints, DateTime CreatedAt,
    string RowVersion)
{
    /// <summary>Tag codes (catalogue CRM_CUSTOMER_TAG, ADR-088).</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>ADR-116: agency on whose behalf the owner holds the customer, and the end of the protection period (null = not protected).</summary>
    public long? OwnerAgencyPartnerId { get; init; }
    public DateTime? ProtectedUntil { get; init; }
}
public sealed record RevealedValue(string Kind, long? Id, string Value);
public sealed record RevealResult(IReadOnlyList<RevealedValue> Items, DateTime RevealedAt, long RevealId);

/// <summary>
/// M08 customers (06 §3.9). A customer belongs to the tenant but is seen only through a CustomerEntityLink to a legal entity of the working
/// context (BQ-37); anything else answers NOT_FOUND. Personal data goes in once and comes back masked; the full value only through
/// <see cref="RevealAsync"/> (permission by kind, step-up for identity data, audit, 20 per hour). Duplicates are flagged, never merged here.
/// </summary>
public sealed class CustomerService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IPiiProtector pii, IBusinessRules rules,
    IAuditLog audit, IOutbox outbox, IClock clock, ICustomFieldQuery customFields, ICatalogue catalogue, CustomerProtectionService protection)
    : RepositoryBase(db)
{
    public const string Entity = "crm.Customer";
    public const int RevealPerHour = 20;
    public static readonly string[] CustomerTypes = ["INDIVIDUAL", "ORGANIZATION"];
    public static readonly string[] IdTypes = ["CCCD", "CMND", "PASSPORT", "BUSINESS_REG", "OTHER"];
    public static readonly string[] AddressTypes = ["PERMANENT", "CONTACT", "BILLING"];
    public static readonly string[] ConsentChannels = ["WEB_FORM", "PAPER", "APP", "CALL_RECORDED", "OTHER"];
    private static readonly string[] Genders = ["M", "F", "O"];

    internal const string VisibleSql = "EXISTS (SELECT 1 FROM crm.CustomerEntityLink l WHERE l.CustomerId = c.Id AND l.LegalEntityId IN @les)";

    // ------------------------------------------------------------------------------------------------------------------ queries

    public async Task<PagedResult<CustomerListItem>> ListAsync(CustomerListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerView);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        byte[]? phoneHash = null, idHash = null;
        if (!string.IsNullOrWhiteSpace(q.Phone))
            phoneHash = pii.Hash(me.TenantId, PiiPurpose.Phone, Pii.NormalizePhone(q.Phone) ?? throw ValidationException.For("phone", "Số điện thoại không hợp lệ."));
        if (!string.IsNullOrWhiteSpace(q.IdNumber))
            idHash = pii.Hash(me.TenantId, PiiPurpose.IdNumber, Pii.NormalizeIdNumber(q.IdNumber) ?? throw ValidationException.For("idNumber", "Số giấy tờ không hợp lệ."));
        // ADR-088: tag filter – codes only (a deactivated tag still filters the customers that carry it).
        var tags = (q.Tags ?? []).Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToList();
        if (tags.Count > 20 || tags.Any(x => x.Length > 50)) throw ValidationException.For("tags", "Tối đa 20 thẻ.");
        var tagAll = Input.OneOf(q.TagMatch ?? "ANY", "tagMatch", ["ANY", "ALL"]) == "ALL";
        var p = new
        {
            les = me.LegalEntityIds, search = Like(q.Search is null ? null : Pii.NormalizeName(q.Search)), phoneHash, idHash,
            type = Input.OptionalOneOf(q.CustomerType, "customerType", CustomerTypes), status = q.Status?.Trim().ToUpperInvariant() is { Length: > 0 } s ? s : null,
            skip = (page - 1) * size, size,
            // Custom field filter (ADR-079): ids from the platform service, intersected with this module's visibility.
            cfIds = q.CustomFields is { Count: > 0 } cf ? await customFields.MatchingIdsJsonAsync(CustomFieldEntityTypes.Customer, cf, ct) : null,
            tags = tags.DefaultIfEmpty("~").ToArray(), tagNeed = tags.Count == 0 ? 0 : tagAll ? tags.Count : 1,
        };
        var where = $"""
            FROM crm.Customer c
            WHERE c.IsDeleted = 0 AND {VisibleSql}
              AND (@cfIds IS NULL OR {CustomFieldFilterSql.Where("c.Id", "@cfIds")})
              AND (@search IS NULL OR c.FullNameNormalized LIKE @search)
              AND (@type IS NULL OR c.CustomerType = @type) AND (@status IS NULL OR c.Status = @status)
              AND (@phoneHash IS NULL OR EXISTS (SELECT 1 FROM crm.CustomerContactPoint cp WHERE cp.CustomerId = c.Id AND cp.Channel IN ('PHONE','ZALO')
                                                  AND cp.ValueHash = @phoneHash AND cp.IsActive = 1))
              AND (@idHash IS NULL OR EXISTS (SELECT 1 FROM crm.CustomerIdentity ci WHERE ci.CustomerId = c.Id AND ci.IdNumberHash = @idHash))
              AND (@tagNeed = 0 OR (SELECT COUNT(DISTINCT ct.TagCode) FROM crm.CustomerTag ct
                                    WHERE ct.CustomerId = c.Id AND ct.IsDeleted = 0 AND ct.TagCode IN @tags) >= @tagNeed)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {where};", p);
        var items = (await QueryAsync<CustomerListItem>($"""
            SELECT c.Id, c.CustomerCode, c.CustomerType, c.FullName,
                   (SELECT TOP 1 cp.ValueMasked FROM crm.CustomerContactPoint cp WHERE cp.CustomerId = c.Id AND cp.Channel = 'PHONE' AND cp.IsActive = 1
                    ORDER BY cp.IsPrimary DESC, cp.Id) AS PhoneMasked,
                   (SELECT TOP 1 ci.IdNumberMasked FROM crm.CustomerIdentity ci WHERE ci.CustomerId = c.Id ORDER BY ci.IsPrimary DESC, ci.Id) AS IdNumberMasked,
                   c.SegmentCode, c.Status, c.CreatedAt
            {where}
            ORDER BY c.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, p)).ToList();
        var tagsOf = await TagsAsync(items.Select(i => i.Id).ToList());
        items = items.Select(i => i with { Tags = tagsOf.GetValueOrDefault(i.Id) ?? [] }).ToList();
        return new PagedResult<CustomerListItem>(items, page, size, total);
    }

    public async Task<CustomerDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerView);
        var c = await LoadAsync(id);
        var les = (await QueryAsync<long>("SELECT LegalEntityId FROM crm.CustomerEntityLink WHERE CustomerId = @id ORDER BY LegalEntityId;", new { id }))
            .Where(me.LegalEntityIds.Contains).ToList();
        var identities = (await QueryAsync<IdentityDto>("""
            SELECT Id, IdType, IdNumberMasked, IssuedDate, IssuedPlace, ExpiryDate, IsPrimary, VerifiedAt
            FROM crm.CustomerIdentity WHERE CustomerId = @id ORDER BY IsPrimary DESC, Id;
            """, new { id })).ToList();
        var contacts = (await QueryAsync<ContactPointDto>("""
            SELECT Id, Channel, AddressType, ValueMasked, IsPrimary, IsVerified, IsActive
            FROM crm.CustomerContactPoint WHERE CustomerId = @id ORDER BY IsActive DESC, Channel, IsPrimary DESC, Id;
            """, new { id })).ToList();
        var dob = c.DateOfBirthEnc is { } enc ? Pii.MaskDateOfBirth(PiiValues.DecryptDateOfBirth(pii, enc)) : null;
        return new CustomerDto(c.Id, c.CustomerCode, c.CustomerType, c.FullName, dob, c.Gender, c.NationalityCode, c.IsForeigner, c.TaxCode, c.OwnerUserId,
            c.SegmentCode, c.SourceChannel, c.Status, les, identities, contacts, c.CreatedAt, Convert.ToBase64String(c.RowVersion))
        {
            Tags = (await TagsAsync([id])).GetValueOrDefault(id) ?? [],
            OwnerAgencyPartnerId = c.OwnerAgencyPartnerId, ProtectedUntil = c.ProtectedUntil,
        };
    }

    /// <summary>ADR-096: suggested consent purposes for automation (both switched off) – a starting point for the CRM_CONSENT_PURPOSES rule value.</summary>
    public IReadOnlyList<object> ConsentPurposeTemplate()
    {
        permissions.Ensure(CrmPermissions.ConsentView);
        return ConsentPolicy.AutomationPurposeTemplate;
    }

    // ------------------------------------------------------------------------------------------------------------------ tags (ADR-088)

    /// <summary>Adds a tag (an active item of CRM_CUSTOMER_TAG) to a visible customer; adding a tag it already has changes nothing.</summary>
    public async Task<IReadOnlyList<string>> AddTagAsync(long id, CustomerTagRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerUpdate);
        var c = await LoadAsync(id);
        if (c.Status is "MERGED" or "ANONYMIZED") throw new BusinessRuleException("INVALID_TRANSITION", "Khách hàng đã gộp/ẩn danh không gắn thẻ được.");
        var code = await catalogue.RequireAsync(CrmCatalogues.CustomerTag, r.TagCode, "tagCode", ct: ct);
        await Db.InTransactionAsync(async () =>
        {
            int n;
            try
            {
                n = await ExecAsync("""
                    INSERT INTO crm.CustomerTag (TenantId, CustomerId, TagCode, CreatedBy)
                    SELECT @TenantId, @id, @code, @UserId
                    WHERE NOT EXISTS (SELECT 1 FROM crm.CustomerTag WITH (UPDLOCK, HOLDLOCK) WHERE CustomerId = @id AND TagCode = @code AND IsDeleted = 0);
                    """, new { me.TenantId, id, code, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627) { n = 0; }
            if (n > 0) await audit.WriteAsync("TAG_ADD", Entity, id, after: new { tagCode = code }, ct: ct);
        }, ct: ct);
        return (await TagsAsync([id])).GetValueOrDefault(id) ?? [];
    }

    /// <summary>Removes a tag from a visible customer (soft delete, kept for history); a deactivated tag can still be removed.</summary>
    public async Task<IReadOnlyList<string>> RemoveTagAsync(long id, string tagCode, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerUpdate);
        var c = await LoadAsync(id);
        if (c.Status is "MERGED" or "ANONYMIZED") throw new BusinessRuleException("INVALID_TRANSITION", "Khách hàng đã gộp/ẩn danh không sửa thẻ được.");
        var code = (tagCode ?? "").Trim().ToUpperInvariant();
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE crm.CustomerTag SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE CustomerId = @id AND TagCode = @code AND IsDeleted = 0;
                """, new { id, code, me.UserId });
            if (n == 0) throw new NotFoundException("Thẻ của khách hàng", code);
            await audit.WriteAsync("TAG_REMOVE", Entity, id, before: new { tagCode = code }, ct: ct);
        }, ct: ct);
        return (await TagsAsync([id])).GetValueOrDefault(id) ?? [];
    }

    private async Task<Dictionary<long, IReadOnlyList<string>>> TagsAsync(IReadOnlyCollection<long> customerIds)
    {
        if (customerIds.Count == 0) return [];
        return (await QueryAsync<(long CustomerId, string TagCode)>("""
                SELECT CustomerId, TagCode FROM crm.CustomerTag WHERE CustomerId IN @customerIds AND IsDeleted = 0 ORDER BY CustomerId, TagCode;
                """, new { customerIds }))
            .GroupBy(x => x.CustomerId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.TagCode).ToList());
    }

    // ------------------------------------------------------------------------------------------------------------------ create / update

    public async Task<CustomerDto> CreateAsync(CreateCustomerRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerCreate);
        var id = await Db.InTransactionAsync(async () =>
        {
            var newId = await CreateInTransactionAsync(r, "SERVICE", ConsentPolicy.ActionCustomerCreate, ct);
            // LD-006: the person who registers the customer is its owner – protected when CRM_PROTECTION_POLICY is active (scope SALE).
            await protection.OpenAsync(newId, me.UserId, null, WorkingLegalEntity(r.LegalEntityId), null, "REGISTER", null, ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Creates a customer inside the caller's transaction (also used by lead conversion). Returns the new id.</summary>
    internal async Task<long> CreateInTransactionAsync(CreateCustomerRequest r, string linkReason, string consentAction, CancellationToken ct)
    {
        var le = WorkingLegalEntity(r.LegalEntityId);
        var type = Input.OneOf(r.CustomerType ?? "INDIVIDUAL", "customerType", CustomerTypes);
        var name = Input.Text(r.FullName, "fullName", 255);
        var gender = Input.OptionalOneOf(r.Gender, "gender", Genders);
        var nationality = NationalityOf(r.NationalityCode);
        if (r.DateOfBirth is { } dob && (dob > clock.BusinessToday || dob.Year < 1900)) throw ValidationException.For("dateOfBirth", "Ngày sinh không hợp lệ.");
        var identities = (r.Identities ?? []).Select((x, i) => ParseIdentity(x, $"identities[{i}]")).ToList();
        if (identities.GroupBy(x => (x.Type, x.Value.Normalized)).Any(g => g.Count() > 1)) throw ValidationException.For("identities", "Giấy tờ bị lặp.");
        var contacts = (r.ContactPoints ?? []).Select((x, i) => ParseContact(x.Channel, x.Value, x.AddressType, x.IsPrimary, $"contactPoints[{i}]")).ToList();
        var policy = await ConsentPolicy.RequireAsync(rules, le, clock.BusinessToday, ct);
        var consents = (r.Consents ?? []).Select((x, i) => ParseConsent(policy, x, $"consents[{i}]")).ToList();
        policy.RequireGranted(consentAction, consents.Where(c => c.Granted).Select(c => c.Purpose));
        var segment = string.IsNullOrWhiteSpace(r.SegmentCode) ? null
            : await catalogue.RequireAsync(CrmCatalogues.CustomerSegment, r.SegmentCode, "segmentCode", ct: ct);   // ADR-082

        await CheckDuplicatesAsync(identities.Select(i => (i.Type, i.Value.Hash)), contacts, r.ConfirmNotDuplicate == true, null);
        var no = await ScalarAsync<long>("SELECT NEXT VALUE FOR crm.CustomerNo;");
        var code = $"KH{no:00000000}";
        long id;
        try
        {
            id = await ScalarAsync<long>("""
                INSERT INTO crm.Customer (TenantId, CustomerCode, CustomerType, FullName, FullNameNormalized, DateOfBirthEnc, Gender, NationalityCode,
                    IsForeigner, TaxCode, OwnerUserId, SegmentCode, SourceChannel, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @code, @type, @name, @normalized, @dobEnc, @gender, @nationality, @foreigner, @tax, @UserId, @segment, @source, @UserId);
                """, new { me.TenantId, code, type, name, normalized = Pii.NormalizeName(name),
                    dobEnc = r.DateOfBirth is { } d ? PiiValues.DateOfBirth(pii, d) : null, gender, nationality,
                    foreigner = r.IsForeigner ?? (nationality is not null && nationality != "VN"), tax = Input.Optional(r.TaxCode, "taxCode", 20),
                    me.UserId, segment, source = Input.OptionalCode(r.SourceChannel, "sourceChannel") });
            await LinkEntityAsync(id, le, linkReason);
            foreach (var i in identities) await InsertIdentityAsync(id, i);
            foreach (var c in contacts) await InsertContactAsync(id, c);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new DuplicateSuspectedException("Số giấy tờ đã thuộc một khách hàng khác.", []);
        }
        foreach (var c in consents) await InsertConsentAsync(id, c);
        if (consents.Count > 0)
            await rules.RecordEvaluationAsync(policy.Rule, Entity, id, $$"""{"action":"{{consentAction}}"}""",
                System.Text.Json.JsonSerializer.Serialize(new { purposes = consents.Select(c => c.Purpose), policy.PolicyVersion }), ct);
        await audit.WriteAsync("CREATE", Entity, id, after: new
        {
            code, type, name, legalEntityId = le, identities = identities.Select(i => new { i.Type, i.Value.Masked }),
            contactPoints = contacts.Select(c => new { c.Channel, c.Value.Masked }), consents = consents.Select(c => new { c.Purpose, c.Granted }),
        }, legalEntityId: le, ct: ct);
        await outbox.EnqueueAsync(new CustomerCreated(me.TenantId, le, id, code, type), ct);
        return id;
    }

    public async Task<CustomerDto> UpdateAsync(long id, UpdateCustomerRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerUpdate);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var before = await LoadAsync(id);
        if (before.Status is "MERGED" or "ANONYMIZED") throw new BusinessRuleException("INVALID_TRANSITION", "Khách hàng đã gộp/ẩn danh không sửa được.");
        var name = Input.Text(r.FullName ?? before.FullName, "fullName", 255);
        var status = Input.OneOf(r.Status ?? before.Status, "status", ["ACTIVE", "INACTIVE"]);
        if (r.DateOfBirth is { } dob && (dob > clock.BusinessToday || dob.Year < 1900)) throw ValidationException.For("dateOfBirth", "Ngày sinh không hợp lệ.");
        var nationality = r.NationalityCode is null ? before.NationalityCode : NationalityOf(r.NationalityCode);
        // ADR-082: a new segment must be an active catalogue item; an unchanged (possibly deactivated) one stays.
        var segment = r.SegmentCode is null ? before.SegmentCode
            : string.IsNullOrWhiteSpace(r.SegmentCode) ? null
            : string.Equals(r.SegmentCode.Trim(), before.SegmentCode, StringComparison.OrdinalIgnoreCase) ? before.SegmentCode
            : await catalogue.RequireAsync(CrmCatalogues.CustomerSegment, r.SegmentCode, "segmentCode", ct: ct);
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE crm.Customer SET FullName = @name, FullNameNormalized = @normalized, DateOfBirthEnc = ISNULL(@dobEnc, DateOfBirthEnc),
                    Gender = @gender, NationalityCode = @nationality, IsForeigner = @foreigner, TaxCode = @tax, SegmentCode = @segment, Status = @status,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new { name, normalized = Pii.NormalizeName(name), dobEnc = r.DateOfBirth is { } d ? PiiValues.DateOfBirth(pii, d) : null,
                    gender = r.Gender is null ? before.Gender : Input.OptionalOneOf(r.Gender, "gender", Genders), nationality,
                    foreigner = r.IsForeigner ?? before.IsForeigner, tax = r.TaxCode is null ? before.TaxCode : Input.Optional(r.TaxCode, "taxCode", 20),
                    segment, status, me.UserId, id, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: new { before.FullName, before.Status, before.SegmentCode },
                after: new { name, status, dateOfBirthChanged = r.DateOfBirth is not null }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CustomerDto> AddIdentityAsync(long id, IdentityInput r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerUpdate);
        await LoadAsync(id);
        var identity = ParseIdentity(r, "identity");
        await Db.InTransactionAsync(async () =>
        {
            await CheckDuplicatesAsync([(identity.Type, identity.Value.Hash)], [], false, id);
            try { await InsertIdentityAsync(id, identity); }
            catch (SqlException e) when (e.Number is 2601 or 2627) { throw new DuplicateSuspectedException("Số giấy tờ đã thuộc một khách hàng khác.", []); }
            await audit.WriteAsync("ADD_IDENTITY", Entity, id, after: new { identity.Type, identity.Value.Masked }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CustomerDto> AddContactPointAsync(long id, AddContactRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerUpdate);
        await LoadAsync(id);
        var contact = ParseContact(r.Channel, r.Value, r.AddressType, r.IsPrimary, "contactPoint");
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM crm.CustomerContactPoint WHERE CustomerId = @id AND Channel = @Channel AND ValueHash = @hash AND IsActive = 1;
                    """, new { id, contact.Channel, hash = contact.Value.Hash }) > 0)
                throw new ConflictException("Khách hàng đã có kênh liên hệ này.", "CRM_CONTACT_EXISTS");
            await CheckDuplicatesAsync([], [contact], r.ConfirmNotDuplicate == true, id);
            await InsertContactAsync(id, contact);
            await audit.WriteAsync("ADD_CONTACT_POINT", Entity, id, after: new { contact.Channel, contact.Value.Masked }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<CustomerDto> DeactivateContactPointAsync(long id, long contactPointId, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerUpdate);
        await LoadAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            var masked = await FirstAsync<string>("""
                UPDATE crm.CustomerContactPoint SET IsActive = 0, IsPrimary = 0, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                OUTPUT inserted.ValueMasked
                WHERE Id = @contactPointId AND CustomerId = @id AND IsActive = 1;
                """, new { contactPointId, id, me.UserId }) ?? throw new NotFoundException("Kênh liên hệ", contactPointId);
            await audit.WriteAsync("DEACTIVATE_CONTACT_POINT", Entity, id, before: new { contactPointId, masked }, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ reveal

    /// <summary>
    /// Full values (06 §3.9.1). Phone / e-mail / Zalo need crm.customer.contact.view; identity numbers, date of birth and addresses need
    /// crm.customer.pii.view (critical: step-up). Every call is audited (PII_REVEAL: kinds, ids, reason – never the values) and counted.
    /// </summary>
    public async Task<RevealResult> RevealAsync(long id, RevealRequest r, string? traceId, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerView);
        var reason = Input.Text(r.Reason, "reason", 1000);
        if (reason.Length < 5) throw ValidationException.For("reason", "Nêu lý do (ít nhất 5 ký tự).");
        var items = r.Items ?? [];
        if (items.Count is 0 or > 20) throw ValidationException.For("items", "1–20 mục.");
        var c = await LoadAsync(id);
        var result = new List<RevealedValue>();
        var plan = new List<Func<RevealedValue>>();
        for (var i = 0; i < items.Count; i++)
        {
            var kind = Input.OneOf(items[i].Kind, $"items[{i}].kind", ["IDENTITY", "CONTACT_POINT", "DATE_OF_BIRTH"]);
            switch (kind)
            {
                case "DATE_OF_BIRTH":
                    permissions.Ensure(CrmPermissions.PiiView);
                    var enc = c.DateOfBirthEnc ?? throw ValidationException.For($"items[{i}]", "Khách hàng chưa có ngày sinh.");
                    plan.Add(() => new RevealedValue(kind, null, PiiValues.DecryptDateOfBirth(pii, enc).ToString("dd/MM/yyyy")));
                    break;
                case "IDENTITY":
                    permissions.Ensure(CrmPermissions.PiiView);
                    var identityId = items[i].Id ?? throw ValidationException.For($"items[{i}].id", "Bắt buộc.");
                    var idEnc = await FirstAsync<byte[]>("SELECT IdNumberEnc FROM crm.CustomerIdentity WHERE Id = @identityId AND CustomerId = @id;",
                        new { identityId, id }) ?? throw new NotFoundException("Giấy tờ", identityId);
                    plan.Add(() => new RevealedValue(kind, identityId, pii.Decrypt(idEnc, PiiPurpose.IdNumber)));
                    break;
                default:
                    var cpId = items[i].Id ?? throw ValidationException.For($"items[{i}].id", "Bắt buộc.");
                    var cp = await FirstAsync<(string Channel, byte[] ValueEnc)?>(
                        "SELECT Channel, ValueEnc FROM crm.CustomerContactPoint WHERE Id = @cpId AND CustomerId = @id;", new { cpId, id })
                        ?? throw new NotFoundException("Kênh liên hệ", cpId);
                    permissions.Ensure(cp.Channel == "ADDRESS" ? CrmPermissions.PiiView : CrmPermissions.ContactView);
                    plan.Add(() => new RevealedValue(kind, cpId, pii.Decrypt(cp.ValueEnc, PiiPurpose.ForChannel(cp.Channel))));
                    break;
            }
        }
        var at = clock.UtcNow;
        var revealId = await Db.InTransactionAsync(async () =>
        {
            // Serialise the user's reveals so the hourly limit holds under concurrent calls.
            await ExecAsync("EXEC sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
                new { res = $"crm.reveal.{me.TenantId}.{me.UserId}" });
            var used = await ScalarAsync<int>("SELECT COUNT(*) FROM crm.PiiReveal WHERE UserId = @UserId AND CreatedAt > DATEADD(HOUR, -1, @at);",
                new { me.UserId, at });
            if (used >= RevealPerHour) throw new PiiRevealLimitException(RevealPerHour);
            var described = string.Join(",", items.Select(x => $"{x.Kind!.Trim().ToUpperInvariant()}{(x.Id is { } v ? ":" + v : "")}"));
            var newId = await ScalarAsync<long>("""
                INSERT INTO crm.PiiReveal (TenantId, CustomerId, UserId, Items, Reason, TraceId) OUTPUT inserted.Id
                VALUES (@TenantId, @id, @UserId, @described, @reason, @traceId);
                """, new { me.TenantId, id, me.UserId, described = described.Length > 500 ? described[..500] : described, reason,
                    traceId = traceId is { Length: > 64 } ? traceId[..64] : traceId });
            await audit.WriteAsync("PII_REVEAL", Entity, id, after: new { items = described, reason, traceId }, ct: ct);
            return newId;
        }, ct: ct);
        result.AddRange(plan.Select(f => f()));
        return new RevealResult(result, at, revealId);
    }

    // ------------------------------------------------------------------------------------------------------------------ consents

    public async Task<IReadOnlyList<ConsentDto>> ListConsentsAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.ConsentView);
        await LoadAsync(id);
        var rows = (await QueryAsync<ConsentDto>($"{ConsentSelect} WHERE CustomerId = @id AND IsDeleted = 0 ORDER BY GrantedAt DESC, Id DESC;", new { id })).ToList();
        var names = await PurposeNamesAsync(id, ct);
        return rows.Select(c => c with { PurposeName = names.GetValueOrDefault(c.PurposeCode) }).ToList();
    }

    public async Task<ConsentDto> GrantConsentAsync(long id, ConsentInput r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.ConsentManage);
        await LoadAsync(id);
        var le = await FirstLinkedEntityAsync(id);
        var policy = await ConsentPolicy.RequireAsync(rules, le, clock.BusinessToday, ct);
        var consent = ParseConsent(policy, r, "consent");
        var consentId = await Db.InTransactionAsync(async () =>
        {
            var newId = await InsertConsentAsync(id, consent);
            await rules.RecordEvaluationAsync(policy.Rule, "crm.Consent", newId, "{}", System.Text.Json.JsonSerializer.Serialize(new { consent.Purpose, policy.PolicyVersion }), ct);
            await audit.WriteAsync("CONSENT_GRANT", "crm.Consent", newId, after: new { customerId = id, consent.Purpose, consent.Granted, consent.Channel }, ct: ct);
            return newId;
        }, ct: ct);
        var dto = (await FirstAsync<ConsentDto>($"{ConsentSelect} WHERE Id = @consentId;", new { consentId }))!;
        return dto with { PurposeName = policy.Purposes.FirstOrDefault(p => p.Code == dto.PurposeCode)?.Name };
    }

    /// <summary>Purposes of the approved CRM_CONSENT_PURPOSES (today) of the legal entity a grant would use (the customer's first visible one):
    /// the grant form offers only these. Display only – GrantConsentAsync still validates code and version.</summary>
    public async Task<ConsentPurposeOptionsDto> ConsentPurposeOptionsAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.ConsentView);
        await LoadAsync(id);
        var le = await FirstLinkedEntityAsync(id);
        if (await rules.ResolveAsync(CrmRules.ConsentPurposes, new RuleScope(le), clock.BusinessToday, ct) is null)
            return new ConsentPurposeOptionsDto(false, le, null, []);
        var policy = await ConsentPolicy.RequireAsync(rules, le, clock.BusinessToday, ct);
        return new ConsentPurposeOptionsDto(true, le, policy.PolicyVersion,
            policy.Purposes.Select(p => new ConsentPurposeOptionDto(p.Code, p.Name, p.RequiredFor)).ToList());
    }

    /// <summary>Purpose names of the approved CRM_CONSENT_PURPOSES (today) of the customer's first visible legal entity; empty when not configured.</summary>
    private async Task<IReadOnlyDictionary<string, string>> PurposeNamesAsync(long customerId, CancellationToken ct)
    {
        var le = (await QueryAsync<long>("SELECT LegalEntityId FROM crm.CustomerEntityLink WHERE CustomerId = @customerId AND LegalEntityId IN @les ORDER BY Id;",
            new { customerId, les = me.LegalEntityIds.DefaultIfEmpty(-1).ToArray() })).FirstOrDefault();
        if (le == 0) return new Dictionary<string, string>();
        var names = await ConsentPolicy.TryNamesAsync(rules, le, clock.BusinessToday, ct);
        return names ?? new Dictionary<string, string>();
    }

    /// <summary>Withdrawal is recorded once (the database refuses a second change); the consent row stays as evidence.</summary>
    public async Task<ConsentDto> WithdrawConsentAsync(long consentId, WithdrawConsentRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.ConsentManage);
        var customerId = await FirstAsync<long?>("SELECT CustomerId FROM crm.Consent WHERE Id = @consentId AND IsDeleted = 0;", new { consentId })
            ?? throw new NotFoundException("Đồng ý", consentId);
        try { await LoadAsync(customerId); }
        catch (NotFoundException) { throw new NotFoundException("Đồng ý", consentId); }
        var channel = Input.OptionalCode(r.Channel, "channel") ?? throw ValidationException.For("channel", "Bắt buộc (kênh khách hàng rút đồng ý).");
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE crm.Consent SET WithdrawnAt = SYSUTCDATETIME(), WithdrawnChannel = @channel, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @consentId AND WithdrawnAt IS NULL;
                """, new { channel, me.UserId, consentId });
            if (n == 0) throw new BusinessRuleException("INVALID_TRANSITION", "Đồng ý này đã được rút.");
            await audit.WriteAsync("CONSENT_WITHDRAW", "crm.Consent", consentId, after: new { customerId, channel }, ct: ct);
        }, ct: ct);
        return (await FirstAsync<ConsentDto>($"{ConsentSelect} WHERE Id = @consentId;", new { consentId }))!;
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    internal async Task<CustomerRow> LoadAsync(long id)
    {
        var c = await FirstAsync<CustomerRow>($"""
            SELECT c.Id, c.CustomerCode, c.CustomerType, c.FullName, c.DateOfBirthEnc, c.Gender, c.NationalityCode, c.IsForeigner, c.TaxCode,
                   c.OwnerUserId, c.SegmentCode, c.SourceChannel, c.Status, c.CreatedAt, c.RowVersion, c.OwnerAgencyPartnerId, c.ProtectedUntil
            FROM crm.Customer c WHERE c.Id = @id AND c.IsDeleted = 0 AND {VisibleSql};
            """, new { id, les = me.LegalEntityIds });
        return c ?? throw new NotFoundException("Khách hàng", id);
    }

    /// <summary>Granted, not withdrawn consent purposes of a customer.</summary>
    internal async Task<IReadOnlyList<string>> ActivePurposesAsync(long customerId) =>
        (await QueryAsync<string>("""
            SELECT DISTINCT PurposeCode FROM crm.Consent WHERE CustomerId = @customerId AND Granted = 1 AND WithdrawnAt IS NULL AND IsDeleted = 0;
            """, new { customerId })).ToList();

    internal async Task LinkEntityAsync(long customerId, long legalEntityId, string reason) =>
        await ExecAsync("""
            IF NOT EXISTS (SELECT 1 FROM crm.CustomerEntityLink WHERE CustomerId = @customerId AND LegalEntityId = @legalEntityId)
                INSERT INTO crm.CustomerEntityLink (TenantId, CustomerId, LegalEntityId, LinkReason, FirstLinkedAt, CreatedBy)
                VALUES (@TenantId, @customerId, @legalEntityId, @reason, SYSUTCDATETIME(), @UserId);
            """, new { me.TenantId, customerId, legalEntityId, reason, me.UserId });

    internal async Task LinkProjectAsync(long customerId, long projectId, long legalEntityId, string reason) =>
        await ExecAsync("""
            IF NOT EXISTS (SELECT 1 FROM crm.CustomerProjectLink WHERE CustomerId = @customerId AND ProjectId = @projectId)
                INSERT INTO crm.CustomerProjectLink (TenantId, CustomerId, ProjectId, LegalEntityId, LinkReason, FirstLinkedAt, CreatedBy)
                VALUES (@TenantId, @customerId, @projectId, @legalEntityId, @reason, SYSUTCDATETIME(), @UserId);
            """, new { me.TenantId, customerId, projectId, legalEntityId, reason, me.UserId });

    private long WorkingLegalEntity(long? requested)
    {
        if (requested is { } le)
        {
            if (!me.LegalEntityIds.Contains(le)) throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.");
            return le;
        }
        return me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");
    }

    private async Task<long> FirstLinkedEntityAsync(long customerId) =>
        (await QueryAsync<long>("SELECT LegalEntityId FROM crm.CustomerEntityLink WHERE CustomerId = @customerId AND LegalEntityId IN @les ORDER BY Id;",
            new { customerId, les = me.LegalEntityIds })).First();

    private static string? NationalityOf(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var c = code.Trim().ToUpperInvariant();
        return c.Length == 2 && c.All(char.IsAsciiLetterUpper) ? c : throw ValidationException.For("nationalityCode", "Mã quốc gia ISO 2 ký tự.");
    }

    internal sealed record ParsedIdentity(string Type, ProtectedValue Value, DateOnly? IssuedDate, string? IssuedPlace, DateOnly? ExpiryDate, bool IsPrimary);
    internal sealed record ParsedContact(string Channel, string? AddressType, ProtectedValue Value, bool IsPrimary);
    internal sealed record ParsedConsent(string Purpose, string PolicyVersion, bool Granted, string Channel, long? EvidenceDocumentId);

    private ParsedIdentity ParseIdentity(IdentityInput x, string field)
    {
        var type = Input.OneOf(x.IdType, $"{field}.idType", IdTypes);
        if (x.ExpiryDate is { } e && x.IssuedDate is { } i && e < i) throw ValidationException.For($"{field}.expiryDate", "Ngày hết hạn không trước ngày cấp.");
        return new ParsedIdentity(type, PiiValues.IdNumber(pii, me.TenantId, x.IdNumber, $"{field}.idNumber"), x.IssuedDate,
            Input.Optional(x.IssuedPlace, $"{field}.issuedPlace", 255), x.ExpiryDate, x.IsPrimary ?? false);
    }

    internal ParsedContact ParseContact(string? channelRaw, string? value, string? addressTypeRaw, bool? primary, string field)
    {
        var channel = Input.OneOf(channelRaw, $"{field}.channel", PiiValues.Channels);
        var addressType = channel == "ADDRESS" ? Input.OptionalOneOf(addressTypeRaw, $"{field}.addressType", AddressTypes) : null;
        if (channel != "ADDRESS" && !string.IsNullOrWhiteSpace(addressTypeRaw)) throw ValidationException.For($"{field}.addressType", "Chỉ dùng cho địa chỉ.");
        return new ParsedContact(channel, addressType, PiiValues.Contact(pii, me.TenantId, channel, value, $"{field}.value"), primary ?? false);
    }

    private static ParsedConsent ParseConsent(ConsentPolicy policy, ConsentInput x, string field)
    {
        var purpose = Input.OptionalCode(x.PurposeCode, $"{field}.purposeCode") ?? throw ValidationException.For($"{field}.purposeCode", "Bắt buộc.");
        policy.Purpose(purpose, $"{field}.purposeCode");
        var version = Input.Text(x.PolicyVersion, $"{field}.policyVersion", 20);
        policy.RequireVersion(version, $"{field}.policyVersion");
        return new ParsedConsent(purpose, version, x.Granted ?? true, Input.OneOf(x.Channel, $"{field}.channel", ConsentChannels), x.EvidenceDocumentId);
    }

    /// <summary>
    /// Identity numbers are unique in the tenant: a match always refuses (candidates only if visible). A shared phone / e-mail with a visible
    /// customer refuses unless confirmed; once confirmed – or when the other customer is not visible – the pair is recorded for review.
    /// </summary>
    internal async Task CheckDuplicatesAsync(IEnumerable<(string Type, byte[] Hash)> identities, IReadOnlyList<ParsedContact> contacts, bool confirmed,
        long? self)
    {
        foreach (var (type, hash) in identities)
        {
            var owner = await FirstAsync<(long Id, bool Visible)?>($"""
                SELECT TOP 1 c.Id, CAST(CASE WHEN {VisibleSql} THEN 1 ELSE 0 END AS bit) AS Visible
                FROM crm.CustomerIdentity ci JOIN crm.Customer c ON c.Id = ci.CustomerId
                WHERE ci.IdType = @type AND ci.IdNumberHash = @hash;
                """, new { type, hash, les = me.LegalEntityIds });
            if (owner is { } o && o.Id != self)
                throw new DuplicateSuspectedException(o.Visible ? "Số giấy tờ đã thuộc khách hàng khác." : "Số giấy tờ đã thuộc một khách hàng khác (liên hệ quản trị CRM).",
                    o.Visible ? [o.Id] : []);
        }
        var matches = new List<(long Id, bool Visible, string Key)>();
        foreach (var c in contacts.Where(c => c.Channel != "ADDRESS"))
        {
            var channels = c.Channel == "EMAIL" ? new[] { "EMAIL" } : ["PHONE", "ZALO"];
            matches.AddRange((await QueryAsync<(long Id, bool Visible)>($"""
                SELECT DISTINCT c.Id, CAST(CASE WHEN {VisibleSql} THEN 1 ELSE 0 END AS bit) AS Visible
                FROM crm.CustomerContactPoint cp JOIN crm.Customer c ON c.Id = cp.CustomerId
                WHERE cp.Channel IN @channels AND cp.ValueHash = @hash AND cp.IsActive = 1 AND c.IsDeleted = 0 AND c.Status <> 'MERGED';
                """, new { channels, hash = c.Value.Hash, les = me.LegalEntityIds })).Where(m => m.Id != self).Select(m => (m.Id, m.Visible, c.Channel)));
        }
        var visible = matches.Where(m => m.Visible).Select(m => m.Id).Distinct().ToList();
        if (visible.Count > 0 && !confirmed)
            throw new DuplicateSuspectedException("Có khách hàng trùng số điện thoại/email. Kiểm tra rồi xác nhận nếu là người khác.", visible);
        _pendingCandidates.AddRange(matches.GroupBy(m => m.Id).Select(g => (g.Key, string.Join(",", g.Select(x => x.Key).Distinct()))));
    }

    private readonly List<(long OtherId, string Keys)> _pendingCandidates = [];

    private async Task FlushCandidatesAsync(long customerId)
    {
        foreach (var (other, keys) in _pendingCandidates.Distinct())
        {
            var (left, right) = other < customerId ? (other, customerId) : (customerId, other);
            await ExecAsync("""
                IF NOT EXISTS (SELECT 1 FROM crm.DuplicateCandidate WHERE EntityType = 'CUSTOMER' AND LeftId = @left AND RightId = @right)
                    INSERT INTO crm.DuplicateCandidate (TenantId, EntityType, LeftId, RightId, MatchKeys, Score, CreatedBy)
                    VALUES (@TenantId, 'CUSTOMER', @left, @right, @keys, 80, @UserId);
                """, new { me.TenantId, left, right, keys, me.UserId });
        }
        _pendingCandidates.Clear();
    }

    private async Task InsertIdentityAsync(long customerId, ParsedIdentity i)
    {
        await ExecAsync("""
            INSERT INTO crm.CustomerIdentity (TenantId, CustomerId, IdType, IdNumberEnc, IdNumberHash, IdNumberMasked, IssuedDate, IssuedPlace, ExpiryDate,
                IsPrimary, CreatedBy)
            VALUES (@TenantId, @customerId, @Type, @enc, @hash, @masked, @IssuedDate, @IssuedPlace, @ExpiryDate, @IsPrimary, @UserId);
            """, new { me.TenantId, customerId, i.Type, enc = i.Value.Enc, hash = i.Value.Hash, masked = i.Value.Masked, i.IssuedDate, i.IssuedPlace,
                i.ExpiryDate, i.IsPrimary, me.UserId });
        await FlushCandidatesAsync(customerId);
    }

    private async Task InsertContactAsync(long customerId, ParsedContact c)
    {
        await ExecAsync("""
            INSERT INTO crm.CustomerContactPoint (TenantId, CustomerId, Channel, AddressType, ValueEnc, ValueHash, ValueMasked, IsPrimary, CreatedBy)
            VALUES (@TenantId, @customerId, @Channel, @AddressType, @enc, @hash, @masked, @IsPrimary, @UserId);
            """, new { me.TenantId, customerId, c.Channel, c.AddressType, enc = c.Value.Enc, hash = c.Value.Hash, masked = c.Value.Masked, c.IsPrimary,
                me.UserId });
        await FlushCandidatesAsync(customerId);
    }

    private async Task<long> InsertConsentAsync(long customerId, ParsedConsent c) =>
        await ScalarAsync<long>("""
            INSERT INTO crm.Consent (TenantId, CustomerId, PurposeCode, PolicyVersion, Granted, Channel, EvidenceDocumentId, GrantedAt, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@TenantId, @customerId, @Purpose, @PolicyVersion, @Granted, @Channel, @EvidenceDocumentId, SYSUTCDATETIME(), @UserId);
            """, new { me.TenantId, customerId, c.Purpose, c.PolicyVersion, c.Granted, c.Channel, c.EvidenceDocumentId, me.UserId });

    private const string ConsentSelect = """
        SELECT Id, PurposeCode, PolicyVersion, Granted, Channel, EvidenceDocumentId, GrantedAt, WithdrawnAt, WithdrawnChannel, CAST(NULL AS nvarchar(200)) AS PurposeName FROM crm.Consent
        """;

    internal sealed class CustomerRow
    {
        public long Id { get; init; }
        public string CustomerCode { get; init; } = "";
        public string CustomerType { get; init; } = "";
        public string FullName { get; init; } = "";
        public byte[]? DateOfBirthEnc { get; init; }
        public string? Gender { get; init; }
        public string? NationalityCode { get; init; }
        public bool IsForeigner { get; init; }
        public string? TaxCode { get; init; }
        public long? OwnerUserId { get; init; }
        public string? SegmentCode { get; init; }
        public string? SourceChannel { get; init; }
        public string Status { get; init; } = "";
        public DateTime CreatedAt { get; init; }
        public byte[] RowVersion { get; init; } = [];
        public long? OwnerAgencyPartnerId { get; init; }
        public DateTime? ProtectedUntil { get; init; }
    }
}
