using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 9 end-to-end (M08 slice 1): customers with encrypted personal data (stored once, returned masked, full value only through an
/// audited reveal with the right permission, step-up and an hourly limit), consents checked against the approved CRM_CONSENT_PURPOSES,
/// duplicate detection without revealing customers of other legal entities (BQ-37), leads with idempotent import, SLA from
/// CRM_LEAD_ASSIGNMENT, the lead state machine and conversion into customer + opportunity.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class CrmTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserWithRoleAsync(TenantScenario t, string name, long roleId, long le)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, le);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { le } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = le.ToString();
        return (u, id);
    }

    private static async Task ApproveRuleAsync(ApiUser maker, ApiUser approver, long le, string ruleCode, object value)
    {
        var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode, scopeLegalEntityId = le, value,
            legalReference = "Luật BVDLCN 91/2025/QH15, Nghị định 356/2025/NĐ-CP – quyết định nội bộ (test)", effectiveFrom = Today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
    }

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;

    private static object Consent(string purpose, string version = "2026.1") =>
        new { purposeCode = purpose, policyVersion = version, granted = true, channel = "PAPER" };

    [SkippableFact]
    public async Task Customers_keep_personal_data_encrypted_and_leads_convert_through_the_state_machine()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var le2 = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2",
            entityType = "PROJECT_COMPANY" }), Created)).Id;
        string[] salesPerms = ["prj.project.view", "prj.project.create", "crm.customer.view", "crm.customer.create", "crm.customer.update",
            "crm.customer.contact.view", "crm.consent.view", "crm.consent.manage", "crm.lead.view", "crm.lead.create", "crm.lead.update",
            "crm.lead.assign", "crm.lead.convert", "crm.lead.reopen", "crm.opportunity.view", "crm.opportunity.manage", "crm.activity.view", "crm.activity.manage"];
        var salesRole = await RoleAsync(t, "SALES", salesPerms);
        var piiRole = await RoleAsync(t, "PII_OFFICER", "crm.customer.view", "crm.customer.pii.view", "crm.duplicate.resolve", "crm.customer.merge",
            "crm.opportunity.reopen");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "RULE_CRM", workflowName = "Duyệt quy tắc CRM",
            documentType = "BUSINESS_RULE", variant = "CRM", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "DPO", approvalMode = "ANY", approverType = "ROLE", approverRoleId = t.ApproverRoleId } } }), Created);
        var (sales, salesId) = await UserWithRoleAsync(t, "sales", salesRole, t.LegalEntityId);
        var (officer, _) = await UserWithRoleAsync(t, "officer", piiRole, t.LegalEntityId);
        var (sales2, _) = await UserWithRoleAsync(t, "sales2", salesRole, le2);
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        var (maker2, _) = await UserWithRoleAsync(t, "maker2", t.MakerRoleId, le2);
        var (approver2, _) = await UserWithRoleAsync(t, "approver2", t.ApproverRoleId, le2);
        await approver2.StepUp(TenantScenario.NewPassword);

        var customerA = new
        {
            customerType = "INDIVIDUAL", fullName = "Nguyễn Thị Đào", dateOfBirth = "1985-03-04", gender = "F", nationalityCode = "VN",
            identities = new[] { new { idType = "CCCD", idNumber = "079 123 456 734", issuedDate = "2021-05-01", issuedPlace = "Cục CS QLHC về TTXH", isPrimary = true } },
            contactPoints = new object[]
            {
                new { channel = "PHONE", value = "0912 345 678", isPrimary = true }, new { channel = "EMAIL", value = "Dao.Nguyen@Gmail.com" },
                new { channel = "ADDRESS", value = "12 Lê Lợi, Phường Bến Nghé, TP. Hồ Chí Minh", addressType = "PERMANENT" },
            },
            consents = new[] { Consent("CONTRACT"), Consent("MARKETING") },
        };

        // ------------------------------------------------------------------ consent rule is required; purposes and version are enforced
        Assert.Equal("RULE_NOT_CONFIGURED", (await sales.Post("/api/v1/crm/customers", customerA)).ErrorCode);
        var purposes = new { policyVersion = "2026.1", purposes = new object[]
        {
            new { code = "CONTRACT", name = "Giao kết và thực hiện hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE", "LEAD_CONVERT" } },
            new { code = "MARKETING", name = "Tiếp thị" },
        } };
        await ApproveRuleAsync(maker, approver, t.LegalEntityId, "CRM_CONSENT_PURPOSES", purposes);
        await ApproveRuleAsync(maker2, approver2, le2, "CRM_CONSENT_PURPOSES", purposes);
        Assert.Equal("CRM_CONSENT_REQUIRED", (await sales.Post("/api/v1/crm/customers", customerA with { consents = new[] { Consent("MARKETING") } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/crm/customers", customerA with { consents = new[] { Consent("CONTRACT", "2025.9") } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/crm/customers", customerA with { consents = new[] { Consent("PROFILING") } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post("/api/v1/crm/customers", customerA with
            { contactPoints = new object[] { new { channel = "PHONE", value = "12345" } } })).ErrorCode);

        // ------------------------------------------------------------------ create: values go in once, come back masked
        var a = await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", customerA), Created);
        var aId = a.Id;
        var body = a.Body.GetRawText();
        foreach (var secret in new[] { "079123456734", "0912345678", "+84912345678", "dao.nguyen@gmail.com", "Lê Lợi", "1985-03-04" })
            Assert.DoesNotContain(secret, body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("0791******34", a.Data.GetProperty("identities")[0].GetProperty("idNumberMasked").GetString());
        Assert.Equal("**/**/1985", a.Data.GetProperty("dateOfBirthMasked").GetString());
        var contacts = a.Data.GetProperty("contactPoints").EnumerateArray().ToDictionary(c => c.GetProperty("channel").GetString()!);
        Assert.Equal("09******78", contacts["PHONE"].GetProperty("valueMasked").GetString());
        Assert.Equal("d***@g***.com", contacts["EMAIL"].GetProperty("valueMasked").GetString());
        Assert.Equal("***, TP. Hồ Chí Minh", contacts["ADDRESS"].GetProperty("valueMasked").GetString());
        Assert.StartsWith("KH", a.Data.GetProperty("customerCode").GetString());

        await using (var sys = await SystemAsync())
        {
            var enc = (await sys.ExecuteScalarAsync<byte[]>("SELECT IdNumberEnc FROM crm.CustomerIdentity WHERE CustomerId = @aId", new { aId }))!;
            Assert.DoesNotContain("079123456734", Encoding.UTF8.GetString(enc));
            Assert.DoesNotContain("079123456734", Encoding.Unicode.GetString(enc));
            // The withdrawal-once guard and the column DENYs hold below the application.
            var consentId = await sys.ExecuteScalarAsync<long>("SELECT Id FROM crm.Consent WHERE CustomerId = @aId AND PurposeCode = 'MARKETING'", new { aId });
            await TenantScenario.Ok(sales.Post($"/api/v1/crm/consents/{consentId}/withdraw", new { channel = "HOTLINE" }), Ok);
            Assert.Equal("INVALID_TRANSITION", (await sales.Post($"/api/v1/crm/consents/{consentId}/withdraw", new { channel = "HOTLINE" })).ErrorCode);
            var ex = await Assert.ThrowsAsync<SqlException>(() => sys.ExecuteAsync("UPDATE crm.Consent SET WithdrawnAt = NULL WHERE Id = @consentId", new { consentId }));
            Assert.Equal(51070, ex.Number);
        }
        var consents = await TenantScenario.Ok(sales.Get($"/api/v1/crm/customers/{aId}/consents"), Ok);
        Assert.Equal(2, consents.Data.GetArrayLength());
        // the approved purpose name is shown, not only the code
        Assert.Equal(("CONTRACT", "Giao kết và thực hiện hợp đồng"), consents.Data.EnumerateArray().Where(c => c.GetProperty("purposeCode").GetString() == "CONTRACT")
            .Select(c => (c.GetProperty("purposeCode").GetString(), c.GetProperty("purposeName").GetString())).Single());
        // the grant form offers the approved purposes of the customer's legal entity (codes, names, current policy version)
        var options = await TenantScenario.Ok(sales.Get($"/api/v1/crm/customers/{aId}/consent-purposes"), Ok);
        Assert.True(options.Data.GetProperty("configured").GetBoolean());
        Assert.Equal("2026.1", options.Data.GetProperty("policyVersion").GetString());
        Assert.Equal(t.LegalEntityId, options.Data.GetProperty("legalEntityId").GetInt64());
        Assert.Equal(["CONTRACT", "MARKETING"], options.Data.GetProperty("purposes").EnumerateArray().Select(p => p.GetProperty("code").GetString()!));
        Assert.Equal(["CUSTOMER_CREATE", "LEAD_CONVERT"], options.Data.GetProperty("purposes")[0].GetProperty("requiredFor").EnumerateArray().Select(x => x.GetString()!));
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.Get($"/api/v1/crm/customers/{aId}/consent-purposes")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await sales2.Get($"/api/v1/crm/customers/{aId}/consent-purposes")).Status);

        // ------------------------------------------------------------------ duplicates
        var sameId = await sales.Post("/api/v1/crm/customers", customerA with { fullName = "Người khác", contactPoints = Array.Empty<object>() });
        Assert.Equal("CRM_DUPLICATE_SUSPECTED", sameId.ErrorCode);
        Assert.Equal([aId.ToString()], sameId.Body.GetProperty("error").GetProperty("details").GetProperty("candidates").EnumerateArray().Select(x => x.GetString()));
        var customerB = customerA with
        {
            fullName = "Trần Văn Bình", dateOfBirth = "1990-01-01",
            identities = new[] { new { idType = "CCCD", idNumber = "001090000111", issuedDate = "2021-05-01", issuedPlace = "Hà Nội", isPrimary = true } },
            contactPoints = new object[] { new { channel = "ZALO", value = "+84 912 345 678", isPrimary = true } },
        };
        Assert.Equal("CRM_DUPLICATE_SUSPECTED", (await sales.Post("/api/v1/crm/customers", customerB)).ErrorCode);   // same number as A's phone
        var b = await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new
        {
            customerB.customerType, customerB.fullName, customerB.identities, customerB.contactPoints, customerB.consents, confirmNotDuplicate = true,
        }), Created);
        Assert.Equal(2, (await TenantScenario.Ok(sales.Get("/api/v1/crm/customers?phone=0912345678"), Ok)).Data.GetProperty("total").GetInt64());
        var byId = await TenantScenario.Ok(sales.Get("/api/v1/crm/customers?idNumber=079-123-456-734"), Ok);
        Assert.Equal(aId, byId.Data.GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.Equal(1, (await TenantScenario.Ok(sales.Get("/api/v1/crm/customers?search=nguyen thi"), Ok)).Data.GetProperty("total").GetInt64());
        Assert.Equal("FORBIDDEN", (await sales.Get("/api/v1/crm/duplicates")).ErrorCode);
        var dupes = await TenantScenario.Ok(officer.Get("/api/v1/crm/duplicates?entityType=CUSTOMER"), Ok);
        var pair = dupes.Data.EnumerateArray().Single();
        Assert.Equal((Math.Min(aId, b.Id), Math.Max(aId, b.Id)), (pair.GetProperty("leftId").GetInt64(), pair.GetProperty("rightId").GetInt64()));
        await TenantScenario.Ok(officer.Post($"/api/v1/crm/duplicates/{pair.GetProperty("id").GetInt64()}/dismiss"), Ok);
        Assert.Equal(0, (await TenantScenario.Ok(officer.Get("/api/v1/crm/duplicates"), Ok)).Data.GetArrayLength());

        // ------------------------------------------------------------------ conservative merge (ADR-061): retire a bare duplicate, move nothing
        var dupC = await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new
        {
            customerB.customerType, fullName = "Nguyễn Thị Đào", identities = Array.Empty<object>(),
            contactPoints = new object[] { new { channel = "PHONE", value = "0912345678", isPrimary = true } }, customerB.consents, confirmNotDuplicate = true,
        }), Created);
        var openPairs = (await TenantScenario.Ok(officer.Get("/api/v1/crm/duplicates?entityType=CUSTOMER"), Ok)).Data.EnumerateArray().ToList();
        var withA = openPairs.Single(p => p.GetProperty("leftId").GetInt64() == Math.Min(aId, dupC.Id) && p.GetProperty("rightId").GetInt64() == Math.Max(aId, dupC.Id));
        var mergeUrl = $"/api/v1/crm/duplicates/{withA.GetProperty("id").GetInt64()}/merge";
        Assert.Equal("FORBIDDEN", (await sales.Post(mergeUrl, new { survivorId = aId, reason = "Trùng hồ sơ" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await officer.Post(mergeUrl, new { survivorId = b.Id, reason = "Trùng hồ sơ" })).ErrorCode);
        var refused = await officer.Post(mergeUrl, new { survivorId = dupC.Id, reason = "Trùng hồ sơ" });   // A holds identity papers: never retired
        Assert.Equal("CRM_MERGE_NOT_ALLOWED", refused.ErrorCode);
        Assert.Contains("IDENTITY", refused.Body.GetProperty("error").GetProperty("details").GetProperty("blockers").EnumerateArray().Select(x => x.GetString()));
        var merged = await TenantScenario.Ok(officer.Post(mergeUrl, new { survivorId = aId, reason = "Cùng SĐT, khách xác nhận là một người" }), Ok);
        Assert.Equal("MERGED", merged.Data.GetProperty("status").GetString());
        Assert.Equal("MERGED", (await TenantScenario.Ok(sales.Get($"/api/v1/crm/customers/{dupC.Id}"), Ok)).Data.GetProperty("status").GetString());
        Assert.Equal("ACTIVE", (await TenantScenario.Ok(sales.Get($"/api/v1/crm/customers/{aId}"), Ok)).Data.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await officer.Post(mergeUrl, new { survivorId = aId, reason = "lần hai" })).Status);
        foreach (var rest in (await TenantScenario.Ok(officer.Get("/api/v1/crm/duplicates?entityType=CUSTOMER"), Ok)).Data.EnumerateArray())
            await TenantScenario.Ok(officer.Post($"/api/v1/crm/duplicates/{rest.GetProperty("id").GetInt64()}/dismiss"), Ok);
        await using (var sys = await SystemAsync())
        {
            Assert.Equal(aId, await sys.ExecuteScalarAsync<long>("SELECT MergedIntoCustomerId FROM crm.Customer WHERE Id = @id", new { id = dupC.Id }));
            Assert.Equal(1, await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crm.CustomerMerge WHERE MergedId = @id AND SurvivorId = @aId", new { id = dupC.Id, aId }));
            Assert.Equal(1, await sys.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crm.CustomerContactPoint WHERE CustomerId = @id", new { id = dupC.Id }));   // not moved
        }

        // Another legal entity of the tenant does not see A, and a clash on its identity number does not name it (BQ-37).
        Assert.Equal(HttpStatusCode.NotFound, (await sales2.Get($"/api/v1/crm/customers/{aId}")).Status);
        Assert.Equal(0, (await TenantScenario.Ok(sales2.Get("/api/v1/crm/customers?phone=0912345678"), Ok)).Data.GetProperty("total").GetInt64());
        var hidden = await sales2.Post("/api/v1/crm/customers", customerA with { contactPoints = Array.Empty<object>() });
        Assert.Equal("CRM_DUPLICATE_SUSPECTED", hidden.ErrorCode);
        Assert.Equal(0, hidden.Body.GetProperty("error").GetProperty("details").GetProperty("candidates").GetArrayLength());
        // A shared phone with an invisible customer does not block (and is not revealed), but is recorded for review.
        await TenantScenario.Ok(sales2.Post("/api/v1/crm/customers", new
        {
            customerType = "INDIVIDUAL", fullName = "Khách LE2", contactPoints = new[] { new { channel = "PHONE", value = "0912345678" } },
            consents = new[] { Consent("CONTRACT") },
        }), Created);

        // ------------------------------------------------------------------ reveal
        var phoneId = contacts["PHONE"].GetProperty("id").GetInt64();
        var addressId = contacts["ADDRESS"].GetProperty("id").GetInt64();
        var identityId = a.Data.GetProperty("identities")[0].GetProperty("id").GetInt64();
        Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/customers/{aId}/pii/reveal", new { items = new[] { new { kind = "CONTACT_POINT", id = phoneId } } })).ErrorCode);
        var phone = await TenantScenario.Ok(sales.Post($"/api/v1/crm/customers/{aId}/pii/reveal",
            new { items = new[] { new { kind = "CONTACT_POINT", id = phoneId } }, reason = "Gọi xác nhận lịch hẹn" }), Ok);
        Assert.Equal("+84912345678", phone.Data.GetProperty("items")[0].GetProperty("value").GetString());
        Assert.Equal("FORBIDDEN", (await sales.Post($"/api/v1/crm/customers/{aId}/pii/reveal",
            new { items = new[] { new { kind = "IDENTITY", id = identityId } }, reason = "Soạn hợp đồng" })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await sales.Post($"/api/v1/crm/customers/{aId}/pii/reveal",
            new { items = new[] { new { kind = "CONTACT_POINT", id = addressId } }, reason = "Gửi thư" })).ErrorCode);
        var revealAll = new { items = new object[] { new { kind = "IDENTITY", id = identityId }, new { kind = "DATE_OF_BIRTH" },
            new { kind = "CONTACT_POINT", id = addressId } }, reason = "Đối chiếu hồ sơ pháp lý" };
        Assert.Equal("STEP_UP_REQUIRED", (await officer.Post($"/api/v1/crm/customers/{aId}/pii/reveal", revealAll)).ErrorCode);
        await officer.StepUp(TenantScenario.NewPassword);
        var full = await TenantScenario.Ok(officer.Post($"/api/v1/crm/customers/{aId}/pii/reveal", revealAll), Ok);
        Assert.Equal(["079123456734", "04/03/1985", "12 Lê Lợi, Phường Bến Nghé, TP. Hồ Chí Minh"],
            full.Data.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("value").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await sales2.Post($"/api/v1/crm/customers/{aId}/pii/reveal",
            new { items = new[] { new { kind = "CONTACT_POINT", id = phoneId } }, reason = "Thử xem khách" })).Status);
        await using (var sys = await SystemAsync())
        {
            var audits = (await sys.QueryAsync<string>("""
                SELECT a.AfterJson FROM core.AuditLog a JOIN core.Tenant t ON t.Id = a.TenantId
                WHERE t.TenantCode = @Code AND a.Action = 'PII_REVEAL' AND a.EntityId = @aId
                """, new { t.Code, aId })).ToList();
            Assert.Equal(2, audits.Count);
            Assert.All(audits, j => Assert.DoesNotContain("079123456734", j));
            Assert.All(audits, j => Assert.DoesNotContain("912345678", j));
        }
        for (var i = 1; i < 20; i++)
            await TenantScenario.Ok(sales.Post($"/api/v1/crm/customers/{aId}/pii/reveal",
                new { items = new[] { new { kind = "CONTACT_POINT", id = phoneId } }, reason = "Gọi lại khách hàng" }), Ok);
        var limited = await sales.Post($"/api/v1/crm/customers/{aId}/pii/reveal",
            new { items = new[] { new { kind = "CONTACT_POINT", id = phoneId } }, reason = "Gọi lại khách hàng" });
        Assert.Equal((HttpStatusCode.TooManyRequests, "CRM_PII_REVEAL_LIMIT"), (limited.Status, limited.ErrorCode));

        // ------------------------------------------------------------------ leads
        var project = (await TenantScenario.Ok(sales.Post("/api/v1/prj/projects", new { projectCode = "CRM1", projectName = "Dự án CRM",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var noSla = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { projectId = project, fullName = "Lead không SLA", email = "x@y.vn",
            sourceChannel = "WEBSITE" }), Created);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, noSla.Data.GetProperty("firstContactDueAt").ValueKind);
        await ApproveRuleAsync(maker, approver, t.LegalEntityId, "CRM_LEAD_ASSIGNMENT", new { firstContactSlaMinutes = 30 });
        var leadBody = new { projectId = project, fullName = "Lê Minh Châu", phone = "0987 654 321", sourceChannel = "FACEBOOK", externalSource = "FB_ADS",
            externalRef = "lead-001", interest = new { bedrooms = 2 }, allowDuplicate = (bool?)null };
        var lead = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", leadBody), Created);
        var leadId = lead.Id;
        Assert.Equal("09******21", lead.Data.GetProperty("phoneMasked").GetString());
        Assert.Equal("NEW", lead.Data.GetProperty("status").GetString());
        var due = lead.Data.GetProperty("firstContactDueAt").GetDateTime();
        Assert.InRange(due, DateTime.UtcNow.AddMinutes(25), DateTime.UtcNow.AddMinutes(35));
        Assert.Equal(leadId, (await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", leadBody), Ok)).Id);           // idempotent import
        var again = leadBody with { externalRef = "lead-002" };
        var dup = await sales.Post("/api/v1/crm/leads", again);
        Assert.Equal("CRM_DUPLICATE_SUSPECTED", dup.ErrorCode);
        Assert.Equal([leadId.ToString()], dup.Body.GetProperty("error").GetProperty("details").GetProperty("candidates").EnumerateArray().Select(x => x.GetString()));
        var lead2 = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", again with { allowDuplicate = true }), Created);
        Assert.Single((await TenantScenario.Ok(officer.Get("/api/v1/crm/duplicates?entityType=LEAD"), Ok)).Data.EnumerateArray());
        var marked = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{lead2.Id}/mark-duplicate", new { duplicateOfLeadId = leadId, rowVersion = Rv(lead2) }), Ok);
        Assert.Equal("DUPLICATE", marked.Data.GetProperty("status").GetString());
        Assert.Empty((await TenantScenario.Ok(officer.Get("/api/v1/crm/duplicates?entityType=LEAD"), Ok)).Data.EnumerateArray());
        Assert.Equal(2, (await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads?projectId={project}&phone=0987654321"), Ok)).Data.GetProperty("total").GetInt64());

        // State machine: no jump to QUALIFIED; the first completed activity starts CONTACTING and stops the SLA clock.
        Assert.Equal("INVALID_TRANSITION", (await sales.Post($"/api/v1/crm/leads/{leadId}/status", new { status = "QUALIFIED", rowVersion = Rv(lead) })).ErrorCode);
        var assigned = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{leadId}/assign", new { assignedUserId = salesId, rowVersion = Rv(lead) }), Ok);
        Assert.Equal(salesId, assigned.Data.GetProperty("assignedUserId").GetInt64());
        Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/leads/{leadId}/assign", new { assignedUserId = 999999999, rowVersion = Rv(assigned) })).ErrorCode);
        await TenantScenario.Ok(sales.Post("/api/v1/crm/activities", new { leadId, activityType = "CALL", subject = "Gọi lần đầu", done = true }), Created);
        var contacting = await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads/{leadId}"), Ok);
        Assert.Equal("CONTACTING", contacting.Data.GetProperty("status").GetString());
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, contacting.Data.GetProperty("firstContactedAt").ValueKind);
        Assert.Single(contacting.Data.GetProperty("activities").EnumerateArray());
        Assert.Equal("CONCURRENCY_CONFLICT", (await sales.Post($"/api/v1/crm/leads/{leadId}/status", new { status = "QUALIFIED", rowVersion = Rv(assigned) })).ErrorCode);
        Assert.Equal("INVALID_TRANSITION", (await sales.Post($"/api/v1/crm/leads/{leadId}/convert", new { customer = new { fullName = "x" }, rowVersion = Rv(contacting) })).ErrorCode);
        var qualified = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{leadId}/status", new { status = "QUALIFIED", rowVersion = Rv(contacting) }), Ok);

        // Conversion: consent purposes for LEAD_CONVERT; contacts default to the lead's; an opportunity is opened.
        Assert.Equal("CRM_CONSENT_REQUIRED", (await sales.Post($"/api/v1/crm/leads/{leadId}/convert",
            new { customer = new { customerType = "INDIVIDUAL" }, rowVersion = Rv(qualified) })).ErrorCode);
        var converted = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{leadId}/convert", new
        {
            customer = new { customerType = "INDIVIDUAL", consents = new[] { Consent("CONTRACT") } }, expectedValue = 3_500_000_000m, rowVersion = Rv(qualified),
        }), Ok);
        var newCustomer = converted.Data.GetProperty("customerId").GetInt64();
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, converted.Data.GetProperty("opportunityId").ValueKind);
        var c = await TenantScenario.Ok(sales.Get($"/api/v1/crm/customers/{newCustomer}"), Ok);
        Assert.Equal("Lê Minh Châu", c.Data.GetProperty("fullName").GetString());
        Assert.Equal("09******21", c.Data.GetProperty("contactPoints")[0].GetProperty("valueMasked").GetString());
        var opps = await TenantScenario.Ok(sales.Get($"/api/v1/crm/opportunities?customerId={newCustomer}"), Ok);
        Assert.Equal(3_500_000_000m, opps.Data[0].GetProperty("expectedValue").GetDecimal());
        // ADR-088: close the opportunity as lost (catalogue reason required), reopen (own permission) back to its stage, then close as won.
        var oppId = opps.Data[0].GetProperty("id").GetInt64();
        string OppRv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
        var oppRv0 = opps.Data[0].GetProperty("rowVersion").GetString()!;
        Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/opportunities/{oppId}/close-lost", new { rowVersion = oppRv0 })).ErrorCode);
        var oppLost = await TenantScenario.Ok(sales.Post($"/api/v1/crm/opportunities/{oppId}/close-lost",
            new { lostReasonCode = "other_project", note = "Khách chọn dự án bên cạnh", rowVersion = oppRv0 }), Ok);
        Assert.Equal(("LOST", "OTHER_PROJECT", "Khách chọn dự án bên cạnh"), (oppLost.Data.GetProperty("stage").GetString(),
            oppLost.Data.GetProperty("lostReasonCode").GetString(), oppLost.Data.GetProperty("closeNote").GetString()));
        Assert.Equal("INVALID_TRANSITION", (await sales.Post($"/api/v1/crm/opportunities/{oppId}/close-won", new { rowVersion = OppRv(oppLost) })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await sales.Post($"/api/v1/crm/opportunities/{oppId}/reopen", new { reason = "x", rowVersion = OppRv(oppLost) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await officer.Post($"/api/v1/crm/opportunities/{oppId}/reopen", new { rowVersion = OppRv(oppLost) })).ErrorCode);
        var oppOpen = await TenantScenario.Ok(officer.Post($"/api/v1/crm/opportunities/{oppId}/reopen", new { reason = "Khách quay lại", rowVersion = OppRv(oppLost) }), Ok);
        Assert.Equal("NEW", oppOpen.Data.GetProperty("stage").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, oppOpen.Data.GetProperty("lostReasonCode").ValueKind);
        // ADR-096: won only with a deposited deal.
        Assert.Equal("CRM_WON_REQUIRES_DEPOSIT", (await sales.Post($"/api/v1/crm/opportunities/{oppId}/close-won", new { rowVersion = OppRv(oppOpen) })).ErrorCode);
        await DealSeed.DepositedForOpportunityAsync(db, t.Code, t.LegalEntityId, oppId);
        Assert.Equal("CONCURRENCY_CONFLICT", (await sales.Post($"/api/v1/crm/opportunities/{oppId}/close-won", new { rowVersion = OppRv(oppLost) })).ErrorCode);
        Assert.Equal("WON", (await TenantScenario.Ok(sales.Post($"/api/v1/crm/opportunities/{oppId}/close-won", new { rowVersion = OppRv(oppOpen) }), Ok))
            .Data.GetProperty("stage").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await sales2.Post($"/api/v1/crm/opportunities/{oppId}/close-won", new { rowVersion = OppRv(oppOpen) })).Status);
        // an identity added later is masked, and another customer's number is refused
        var withId = await TenantScenario.Ok(sales.Post($"/api/v1/crm/customers/{newCustomer}/identities",
            new { idType = "PASSPORT", idNumber = "C1234567", issuedDate = "2022-01-10", issuedPlace = "Cục QLXNC", isPrimary = false }), Ok);
        Assert.Contains(withId.Data.GetProperty("identities").EnumerateArray(), i => i.GetProperty("idType").GetString() == "PASSPORT"
            && !i.GetProperty("idNumberMasked").GetString()!.Contains("1234567"));
        Assert.Equal("CRM_DUPLICATE_SUSPECTED", (await sales.Post($"/api/v1/crm/customers/{newCustomer}/identities",
            new { idType = "CCCD", idNumber = "079123456734" })).ErrorCode);
        var done = await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads/{leadId}"), Ok);
        Assert.Equal(("CONVERTED", newCustomer), (done.Data.GetProperty("status").GetString(), done.Data.GetProperty("customerId").GetInt64()));
        Assert.Equal("INVALID_TRANSITION", (await sales.Post($"/api/v1/crm/leads/{leadId}/status", new { status = "LOST", reason = "x", rowVersion = Rv(done) })).ErrorCode);

        // Lost needs a reason (catalogue CRM_LOST_REASON, ADR-088 – free text alone is not enough); a lost lead can be reopened.
        var lead3 = await TenantScenario.Ok(sales.Post("/api/v1/crm/leads", new { fullName = "Khách vãng lai", email = "khach@vanglai.vn", sourceChannel = "WALK_IN" }), Created);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/leads/{lead3.Id}/status", new { status = "LOST", rowVersion = Rv(lead3) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/leads/{lead3.Id}/status", new { status = "LOST", reason = "Không còn nhu cầu", rowVersion = Rv(lead3) })).ErrorCode);
        var lost = await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{lead3.Id}/status", new { status = "LOST", reason = "Không còn nhu cầu",
            lostReasonCode = "OTHER", rowVersion = Rv(lead3) }), Ok);
        Assert.Equal("VALIDATION_ERROR", (await sales.Post($"/api/v1/crm/leads/{lead3.Id}/status", new { status = "CONTACTING", rowVersion = Rv(lost) })).ErrorCode);
        Assert.Equal("CONTACTING", (await TenantScenario.Ok(sales.Post($"/api/v1/crm/leads/{lead3.Id}/status",
            new { status = "CONTACTING", reason = "Khách gọi lại", rowVersion = Rv(lost) }), Ok)).Data.GetProperty("status").GetString());

        // Lead workspace (2026-12): leadSummary counts each unique lead once with its current status; list filters / sort are additive.
        var leadSummary = (await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads/summary?from={Today}&to={Today}&bucket=DAY"), Ok)).Data;
        var leadByStatus = leadSummary.GetProperty("byStatus").EnumerateObject().ToDictionary(x => x.Name, x => x.Value.GetInt64());
        var leadTotal = leadSummary.GetProperty("total").GetInt64();
        Assert.Equal(leadByStatus.Where(kv => kv.Key != "DUPLICATE").Sum(kv => kv.Value), leadTotal);
        Assert.Equal(leadTotal, leadSummary.GetProperty("funnel").GetProperty("total").GetInt64());
        Assert.True(leadSummary.GetProperty("funnel").GetProperty("converted").GetInt64() >= 1);
        Assert.True(leadByStatus["CONTACTING"] >= 1);
        Assert.Equal(leadTotal, leadSummary.GetProperty("series").EnumerateArray().Sum(x => x.GetProperty("created").GetInt64()));
        Assert.Equal(leadTotal, leadSummary.GetProperty("bySource").EnumerateArray().Sum(x => x.GetProperty("total").GetInt64()));
        Assert.Equal(System.Text.Json.JsonValueKind.Object, leadSummary.GetProperty("previous").ValueKind);
        Assert.Equal(0, leadSummary.GetProperty("previous").GetProperty("total").GetInt64());
        Assert.Equal("VALIDATION_ERROR", (await sales.Get("/api/v1/crm/leads/summary?bucket=HOURLY")).ErrorCode);
        var sortedLeads = (await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads?createdFrom={Today}&createdTo={Today}&sort=-code&pageSize=200"), Ok)).Data;
        var leadCodes = sortedLeads.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("leadCode").GetString()!).ToList();
        Assert.Equal(leadCodes.OrderByDescending(c => c, StringComparer.Ordinal).ToList(), leadCodes);
        Assert.True(sortedLeads.GetProperty("items")[0].TryGetProperty("updatedAt", out _));
        var leadTomorrow = DateTime.UtcNow.AddHours(7).AddDays(1).ToString("yyyy-MM-dd");
        Assert.Equal(0, (await TenantScenario.Ok(sales.Get($"/api/v1/crm/leads?createdFrom={leadTomorrow}"), Ok)).Data.GetProperty("total").GetInt64());
        Assert.All((await TenantScenario.Ok(sales.Get("/api/v1/crm/leads?overdue=true"), Ok)).Data.GetProperty("items").EnumerateArray(),
            x => Assert.Equal("NEW", x.GetProperty("status").GetString()));

        // Leads of LE1 are invisible from LE2 (row-level security).
        Assert.Equal(HttpStatusCode.NotFound, (await sales2.Get($"/api/v1/crm/leads/{leadId}")).Status);

        // ------------------------------------------------------------------ automated birthday greeting (ADR-066)
        var msgRole = await RoleAsync(t, "MSG_AUTO", "core.messaging.manage");
        var (ops, _) = await UserWithRoleAsync(t, "msgops", msgRole, t.LegalEntityId);
        var vnToday = DateTime.UtcNow.AddHours(7);
        var bday = await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new
        {
            customerType = "INDIVIDUAL", fullName = "Phạm Sinh Nhật", dateOfBirth = $"1990-{vnToday:MM-dd}", gender = "M", nationalityCode = "VN",
            contactPoints = new object[] { new { channel = "PHONE", value = "0913 222 333", isPrimary = true } },
            consents = new[] { Consent("CONTRACT"), Consent("MARKETING") },
        }), Created);
        Assert.Equal("FORBIDDEN", (await sales.Get("/api/v1/core/automations")).ErrorCode);
        var autos = await TenantScenario.Ok(ops.Get("/api/v1/core/automations"), Ok);
        Assert.Equal(3, autos.Data.GetArrayLength());                                          // off by default, one row per code
        Assert.All(autos.Data.EnumerateArray(), a => Assert.False(a.GetProperty("isEnabled").GetBoolean()));
        Assert.Equal("AUTOMATION_DISABLED", (await ops.Post("/api/v1/core/automations/BIRTHDAY/run")).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await ops.Put("/api/v1/core/automations/BIRTHDAY", new { isEnabled = true, channel = "SMS" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await ops.Put("/api/v1/core/automations/BIRTHDAY",
            new { isEnabled = true, channel = "SMS", smsText = "x", sendHour = 23 })).ErrorCode);         // only 7–20h
        await TenantScenario.Ok(ops.Put("/api/v1/core/automations/BIRTHDAY",
            new { isEnabled = true, channel = "SMS", daysBefore = 0, sendHour = 9, smsText = "LandCore chuc mung sinh nhat {customer_name}!" }), Ok);
        var run1 = await TenantScenario.Ok(ops.Post("/api/v1/core/automations/BIRTHDAY/run"), Ok);
        Assert.True(run1.Data.GetProperty("sent").GetInt32() >= 1);
        Assert.Contains(Api.Providers.Calls, c => c.Url.Contains("esms.vn") && c.Body.Contains("chuc mung sinh nhat Phạm Sinh Nhật"));
        var run2 = await TenantScenario.Ok(ops.Post("/api/v1/core/automations/BIRTHDAY/run"), Ok);
        Assert.Equal(0, run2.Data.GetProperty("sent").GetInt32());                                // once per customer and year
        // The daily scheduler (hosted in the API, ADR-066) claims today's run once and still sends nothing twice.
        if (vnToday.Hour >= 9)
        {
            await using var scope = Api.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<LandBase.Platform.Abstractions.ScopedDataContextAccessor>()
                .Set(LandBase.Platform.Abstractions.DataContext.System(null, "test-automation"));
            var summary = await scope.ServiceProvider.GetRequiredService<LandBase.Platform.Notifications.MessageAutomationJob>().RunAsync(default);
            Assert.StartsWith("runs=", summary);
            var after = await TenantScenario.Ok(ops.Get("/api/v1/core/automations"), Ok);
            Assert.Contains(after.Data.EnumerateArray(), a => a.GetProperty("code").GetString() == "BIRTHDAY"
                && a.GetProperty("lastRunDate").GetString() == vnToday.ToString("yyyy-MM-dd"));
        }
        await using (var sys = await SystemAsync())
        {
            Assert.Equal(1, await sys.ExecuteScalarAsync<int>("""
                SELECT COUNT(*) FROM core.MessageAutomationSent s JOIN core.Tenant t ON t.Id = s.TenantId
                WHERE t.TenantCode = @Code AND s.Code = 'BIRTHDAY' AND s.TargetKey = @key AND s.Status = 'SENT'
                """, new { t.Code, key = $"cust:{bday.Id}:{vnToday:yyyy}" }));
        }

        // The outbox carries no personal data.
        await using (var sys = await SystemAsync())
        {
            var payloads = (await sys.QueryAsync<string>("""
                SELECT o.PayloadJson FROM core.OutboxMessage o JOIN core.Tenant t ON t.Id = o.TenantId
                WHERE t.TenantCode = @Code AND o.EventType IN ('Customer.Created', 'Lead.Converted')
                """, new { t.Code })).ToList();
            Assert.True(payloads.Count >= 4);
            Assert.All(payloads, p => Assert.DoesNotContain("0987654321", p));
            Assert.All(payloads, p => Assert.DoesNotContain("Nguyễn", p));
        }
    }

    private async Task<SqlConnection> SystemAsync()
    {
        var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return sys;
    }
}
