using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Dapper;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LandBase.Modules.Reporting;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// M19 Report Studio slice 2 (ADR-078): new datasets within the caller's project scope, date buckets in Vietnam time, new aggregations,
/// calculated measures (server-side grammar, ÷0 ⇒ null), top-N, pivot with totals, Excel export, scheduled e-mail per recipient's own scope.
/// Business rows are written directly by the administrator (tenant in the session context, triggers and constraints still apply).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class StudioSlice2Tests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static readonly string[] ViewPermissions = ["prj.project.view", "crm.lead.view", "cs.ticket.view", "col.schedule.view", "pur.request.view",
        "bud.budget.view", "hdo.plan.view", "mkt.campaign.view", "sal.transaction.view", "rpt.report.view"];

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserAsync(TenantScenario t, string name, long roleId, object scope)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments", new { roleId, scope }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return (u, id);
    }

    private async Task<long> TenantIdAsync(TenantScenario t)
    {
        await using var c = new SqlConnection(db.AdminDbConnectionString);
        return await c.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
    }

    private static async Task<long> ProjectAsync(ApiUser u, string code) =>
        (await TenantScenario.Ok(u.Post("/api/v1/prj/projects", new { projectCode = code, projectName = "Dự án " + code,
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;

    private static async Task<ApiUser.Result> Query(ApiUser u, object body) => await TenantScenario.Ok(u.Post("/api/v1/rpt/studio/query", body), Ok);

    /// <summary>First column (text or number) → the column at <paramref name="value"/> as decimal (null ⇒ null).</summary>
    private static Dictionary<string, decimal?> Map(ApiUser.Result r, int value = 1) => r.Data.GetProperty("rows").EnumerateArray()
        .ToDictionary(x => Key(x[0]), x => x[value].ValueKind == JsonValueKind.Null ? (decimal?)null : x[value].GetDecimal());

    private static string Key(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null => "-",
        JsonValueKind.Number => e.GetInt64().ToString(CultureInfo.InvariantCulture),
        _ => e.ToString(),
    };

    private sealed record Seed(long P1, long P2, long Campaign1);

    /// <summary>Tickets, installments of all aging buckets, orders, an approved budget, a campaign funnel and agency transactions in P1 / P2.</summary>
    private async Task<Seed> SeedAsync(TenantScenario t, long p1, long p2)
    {
        var tenantId = await TenantIdAsync(t);
        var today = DateTime.UtcNow.AddHours(7).Date;
        return await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
        {
            var campaign = await c.ExecuteScalarAsync<long>("""
                DECLARE @sub1 bigint, @sub2 bigint, @pt bigint, @cust bigint, @agy bigint, @tx1 bigint, @tx2 bigint, @tx3 bigint, @tx4 bigint,
                        @s1 bigint, @s2 bigint, @sup bigint, @pr1 bigint, @pr2 bigint, @po1 bigint, @po2 bigint, @bud bigint, @c1 bigint, @c2 bigint;
                DECLARE @props TABLE (n int, id bigint);
                INSERT prj.Subdivision (TenantId, LegalEntityId, ProjectId, SubdivisionCode, SubdivisionName, SubdivisionType)
                    VALUES (@t, @le, @p1, 'S1', N'Khu 1', 'ZONE'); SET @sub1 = SCOPE_IDENTITY();
                INSERT prj.Subdivision (TenantId, LegalEntityId, ProjectId, SubdivisionCode, SubdivisionName, SubdivisionType)
                    VALUES (@t, @le, @p2, 'S2', N'Khu 2', 'ZONE'); SET @sub2 = SCOPE_IDENTITY();
                INSERT prop.PropertyType (TenantId, TypeCode, TypeName, Category, IsResidential, DefaultAreaBasis)
                    VALUES (@t, 'APT', N'Căn hộ', 'APARTMENT', 1, 'LUMPSUM'); SET @pt = SCOPE_IDENTITY();
                INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, PriceAreaBasis)
                    OUTPUT 1, inserted.Id INTO @props VALUES (@t, @le, @p1, @sub1, 'A1', @pt, 'LUMPSUM');
                INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, PriceAreaBasis)
                    OUTPUT 2, inserted.Id INTO @props VALUES (@t, @le, @p2, @sub2, 'B1', @pt, 'LUMPSUM');
                INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, PriceAreaBasis)
                    OUTPUT 3, inserted.Id INTO @props VALUES (@t, @le, @p1, @sub1, 'A2', @pt, 'LUMPSUM');
                INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, PriceAreaBasis)
                    OUTPUT 4, inserted.Id INTO @props VALUES (@t, @le, @p2, @sub2, 'B2', @pt, 'LUMPSUM');
                INSERT crm.Customer (TenantId, CustomerCode, CustomerType, FullName, FullNameNormalized)
                    VALUES (@t, 'KH1', 'INDIVIDUAL', N'Khách 1', N'khach 1'); SET @cust = SCOPE_IDENTITY();
                INSERT agy.AgencyPartner (TenantId, PartnerCode, PartnerName, TaxCode) VALUES (@t, 'DL1', N'Đại lý Ánh Dương', '0101010101');
                SET @agy = SCOPE_IDENTITY();

                -- sales transactions: two direct (with schedules), two through the agency
                INSERT sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                    SalesUserId, Status, IsActive, StatusChangedAt)
                    SELECT @t, @le, 'GD1', @p1, @sub1, id, @cust, 'DIRECT', @maker, 'DEPOSITED', 1, SYSUTCDATETIME() FROM @props WHERE n = 1;
                SET @tx1 = SCOPE_IDENTITY();
                INSERT sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                    SalesUserId, Status, IsActive, StatusChangedAt)
                    SELECT @t, @le, 'GD2', @p2, @sub2, id, @cust, 'DIRECT', @maker, 'DEPOSITED', 1, SYSUTCDATETIME() FROM @props WHERE n = 2;
                SET @tx2 = SCOPE_IDENTITY();
                INSERT sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                    AgencyPartnerId, SalesUserId, Status, IsActive, StatusChangedAt)
                    SELECT @t, @le, 'GD3', @p1, @sub1, id, @cust, 'AGENCY', @agy, @maker, 'DEPOSITED', 1, SYSUTCDATETIME() FROM @props WHERE n = 3;
                INSERT sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                    AgencyPartnerId, SalesUserId, Status, IsActive, StatusChangedAt)
                    SELECT @t, @le, 'GD4', @p2, @sub2, id, @cust, 'AGENCY', @agy, @maker, 'CONTRACT_SIGNED', 1, SYSUTCDATETIME() FROM @props WHERE n = 4;
                SET @tx4 = SCOPE_IDENTITY();
                SELECT @tx3 = Id FROM sal.[Transaction] WHERE TransactionNo = 'GD3';
                -- ADR-096: agency sales count status events; GD5 was deposited then cancelled (-1 in the cancel period)
                INSERT sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                    AgencyPartnerId, SalesUserId, Status, IsActive, CloseReason, StatusChangedAt)
                    SELECT @t, @le, 'GD5', @p2, @sub2, id, @cust, 'AGENCY', @agy, @maker, 'CANCELLED', 0, N'Khách hủy', SYSUTCDATETIME() FROM @props WHERE n = 4;
                DECLARE @tx5 bigint = SCOPE_IDENTITY();
                INSERT sal.TransactionStatusHistory (TenantId, TransactionId, FromStatus, ToStatus)
                VALUES (@t, @tx3, 'BOOKED', 'DEPOSITED'), (@t, @tx4, 'BOOKED', 'DEPOSITED'), (@t, @tx4, 'DEPOSITED', 'CONTRACT_SIGNED'),
                       (@t, @tx5, 'BOOKED', 'DEPOSITED'), (@t, @tx5, 'DEPOSITED', 'CANCELLED');

                -- installments: P1 not due / 10 / 45 / 100 days past due; P2 70 days past due
                INSERT col.PaymentSchedule (TenantId, LegalEntityId, ScheduleNo, TransactionId, ProjectId, SubdivisionId, SalesUserId, ScheduleKind, TotalAmount)
                    VALUES (@t, @le, 'LTT1', @tx1, @p1, @sub1, @maker, 'DEPOSIT', 1000); SET @s1 = SCOPE_IDENTITY();
                INSERT col.PaymentSchedule (TenantId, LegalEntityId, ScheduleNo, TransactionId, ProjectId, SubdivisionId, SalesUserId, ScheduleKind, TotalAmount)
                    VALUES (@t, @le, 'LTT2', @tx2, @p2, @sub2, @maker, 'DEPOSIT', 500); SET @s2 = SCOPE_IDENTITY();
                INSERT col.Installment (TenantId, LegalEntityId, ScheduleId, TransactionId, ProjectId, SeqNo, InstallmentName, Component, TriggerType, DueDate,
                    AmountDue, Status)
                VALUES (@t, @le, @s1, @tx1, @p1, 1, N'Đợt 1', 'PRINCIPAL', 'FIXED_DATE', DATEADD(DAY, 5, @today), 100, 'NOT_DUE'),
                       (@t, @le, @s1, @tx1, @p1, 2, N'Đợt 2', 'PRINCIPAL', 'FIXED_DATE', DATEADD(DAY, -10, @today), 200, 'DUE'),
                       (@t, @le, @s1, @tx1, @p1, 3, N'Đợt 3', 'PRINCIPAL', 'FIXED_DATE', DATEADD(DAY, -45, @today), 300, 'OVERDUE'),
                       (@t, @le, @s1, @tx1, @p1, 4, N'Đợt 4', 'PRINCIPAL', 'FIXED_DATE', DATEADD(DAY, -100, @today), 400, 'OVERDUE'),
                       (@t, @le, @s2, @tx2, @p2, 1, N'Đợt 1', 'PRINCIPAL', 'FIXED_DATE', DATEADD(DAY, -70, @today), 500, 'OVERDUE');

                -- tickets: P1 one past its response due time + one without SLA, P2 one, one without a project
                INSERT cs.Ticket (TenantId, LegalEntityId, TicketNo, CustomerId, ProjectId, Category, Channel, Subject, Description, FirstResponseDueAt)
                VALUES (@t, @le, 'TK1', @cust, @p1, 'COMPLAINT', 'HOTLINE', N'Thấm trần', N'x', DATEADD(HOUR, -2, SYSUTCDATETIME())),
                       (@t, @le, 'TK2', @cust, @p1, 'INQUIRY', 'ZALO', N'Hỏi tiến độ', N'x', NULL),
                       (@t, @le, 'TK3', @cust, @p2, 'PAYMENT', 'EMAIL', N'Hỏi công nợ', N'x', DATEADD(HOUR, 5, SYSUTCDATETIME())),
                       (@t, @le, 'TK4', @cust, NULL, 'OTHER', 'HOTLINE', N'Chung', N'x', NULL);

                -- procurement: P1 issued order (2 lines, 2 cost codes), P2 draft order
                INSERT pur.Supplier (TenantId, LegalEntityId, SupplierCode, SupplierName) VALUES (@t, @le, 'NCC1', N'Công ty Vật liệu A');
                SET @sup = SCOPE_IDENTITY();
                INSERT pur.PurchaseRequest (TenantId, LegalEntityId, RequestNo, ProjectId, Title, EstimatedAmount, CreatedBy)
                    VALUES (@t, @le, 'DN1', @p1, N'Vật tư', 10000000, @maker); SET @pr1 = SCOPE_IDENTITY();
                UPDATE pur.PurchaseRequest SET Status = 'PENDING_APPROVAL', SubmittedBy = @maker, SubmittedAt = SYSUTCDATETIME() WHERE Id = @pr1;
                UPDATE pur.PurchaseRequest SET Status = 'APPROVED', ApprovedBy = @approver, ApprovedAt = SYSUTCDATETIME() WHERE Id = @pr1;
                INSERT pur.PurchaseRequest (TenantId, LegalEntityId, RequestNo, ProjectId, Title, EstimatedAmount, CreatedBy)
                    VALUES (@t, @le, 'DN2', @p2, N'Vật tư 2', 10000000, @maker); SET @pr2 = SCOPE_IDENTITY();
                INSERT pur.PurchaseOrder (TenantId, LegalEntityId, OrderNo, SupplierId, ProjectId, RequestId, OrderDate, CreatedBy)
                    VALUES (@t, @le, 'PO1', @sup, @p1, @pr1, @today, @maker); SET @po1 = SCOPE_IDENTITY();
                INSERT pur.PurchaseOrderLine (TenantId, OrderId, Seq, Description, Unit, Quantity, UnitPrice, CostCode)
                VALUES (@t, @po1, 1, N'Xi măng', N'tấn', 10, 100000, 'XD'), (@t, @po1, 2, N'Thiết bị', N'bộ', 5, 200000, 'TB');
                UPDATE pur.PurchaseOrder SET SubTotal = 2000000, TotalAmount = 2000000, Status = 'ISSUED', IssuedBy = @approver, IssuedAt = SYSUTCDATETIME()
                    WHERE Id = @po1;
                INSERT pur.PurchaseOrder (TenantId, LegalEntityId, OrderNo, SupplierId, ProjectId, RequestId, OrderDate, CreatedBy)
                    VALUES (@t, @le, 'PO2', @sup, @p2, @pr2, @today, @maker); SET @po2 = SCOPE_IDENTITY();
                INSERT pur.PurchaseOrderLine (TenantId, OrderId, Seq, Description, Unit, Quantity, UnitPrice, CostCode)
                VALUES (@t, @po2, 1, N'Cát', N'khối', 3, 100000, 'XD');

                -- approved budget of P1
                INSERT bud.Budget (TenantId, LegalEntityId, BudgetNo, ProjectId, VersionNo, Title, CreatedBy)
                    VALUES (@t, @le, 'NS1', @p1, 1, N'Ngân sách', @maker); SET @bud = SCOPE_IDENTITY();
                INSERT bud.BudgetLine (TenantId, BudgetId, Seq, CostCode, Description, Amount)
                VALUES (@t, @bud, 1, 'XD', N'Xây dựng', 1500000), (@t, @bud, 2, 'TB', N'Thiết bị', 500000);
                UPDATE bud.Budget SET TotalAmount = 2000000 WHERE Id = @bud;
                UPDATE bud.Budget SET Status = 'PENDING_APPROVAL', SubmittedBy = @maker, SubmittedAt = SYSUTCDATETIME() WHERE Id = @bud;
                UPDATE bud.Budget SET Status = 'APPROVED', ApprovedBy = @approver, ApprovedAt = SYSUTCDATETIME() WHERE Id = @bud;

                -- campaigns: P1 with 3 leads (new, qualified, converted) + one duplicate and a cost; P2 with one lead
                INSERT mkt.Campaign (TenantId, LegalEntityId, CampaignCode, CampaignName, ProjectId, Channel, StartDate, OwnerUserId, Status)
                    VALUES (@t, @le, 'CD1', N'Facebook tháng 12', @p1, 'FACEBOOK', @today, @maker, 'ACTIVE'); SET @c1 = SCOPE_IDENTITY();
                INSERT mkt.Campaign (TenantId, LegalEntityId, CampaignCode, CampaignName, ProjectId, Channel, StartDate, OwnerUserId, Status)
                    VALUES (@t, @le, 'CD2', N'Zalo tháng 12', @p2, 'ZALO', @today, @maker, 'ACTIVE'); SET @c2 = SCOPE_IDENTITY();
                INSERT mkt.CampaignCost (TenantId, CampaignId, CostDate, Amount, Description) VALUES (@t, @c1, @today, 3000000, N'Quảng cáo');
                INSERT crm.Lead (TenantId, LegalEntityId, LeadCode, ProjectId, FullName, SourceChannel, CampaignId, Status, CustomerId)
                VALUES (@t, @le, 'L1', @p1, N'Lead 1', 'FACEBOOK', @c1, 'NEW', NULL),
                       (@t, @le, 'L2', @p1, N'Lead 2', 'FACEBOOK', @c1, 'QUALIFIED', NULL),
                       (@t, @le, 'L3', @p1, N'Lead 3', 'FACEBOOK', @c1, 'CONVERTED', @cust),
                       (@t, @le, 'L5', @p2, N'Lead 5', 'ZALO', @c2, 'NEW', NULL);
                INSERT crm.Lead (TenantId, LegalEntityId, LeadCode, ProjectId, FullName, SourceChannel, CampaignId, Status, DuplicateOfLeadId)
                    SELECT @t, @le, 'L4', @p1, N'Lead 4', 'FACEBOOK', @c1, 'DUPLICATE', Id FROM crm.Lead WHERE LeadCode = 'L1' AND TenantId = @t;
                SELECT @c1;
                """, new { t = tenantId, le = t.LegalEntityId, p1, p2, maker = t.MakerId, approver = t.ApproverId, today });
            return new Seed(p1, p2, campaign);
        });
    }

    [SkippableFact]
    public async Task Report_studio_slice2_datasets_return_scoped_data_with_calculated_measures_and_top_n()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var all = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var (analyst, _) = await UserAsync(t, "analyst2", await RoleAsync(t, "BI2", [.. ViewPermissions, "prj.project.create"]), all);
        var p1 = await ProjectAsync(analyst, "B21");
        var p2 = await ProjectAsync(analyst, "B22");
        var seed = await SeedAsync(t, p1, p2);
        var (scoped, _) = await UserAsync(t, "scoped2", await RoleAsync(t, "BI2_P1", ViewPermissions), new { v = 1, projectIds = new[] { p1 } });

        var codes = (await TenantScenario.Ok(analyst.Get("/api/v1/rpt/studio/datasets"), Ok)).Data.EnumerateArray()
            .Select(d => d.GetProperty("code").GetString()).ToHashSet();
        Assert.Superset(new HashSet<string?> { "CS_TICKETS", "RECEIVABLE_AGING", "PURCHASE_ORDERS", "BUDGET_COMMITMENT", "HANDOVER_ITEMS",
            "MARKETING_FUNNEL", "AGENCY_SALES" }, codes);
        Assert.DoesNotContain("CONTRACTS", codes);   // no ctr.contract.view

        // ------------------------------------------------------------------ CSKH tickets: by project, SLA breaches (no-project ticket hidden)
        var tickets = new { dataset = "CS_TICKETS", dimensions = new[] { "ProjectId" },
            measures = new[] { new { column = "Id", agg = "count" }, new { column = "SlaBreached", agg = "sum" } } };
        Assert.Equal(new Dictionary<string, decimal?> { [$"{p1}"] = 2, [$"{p2}"] = 1 }, Map(await Query(analyst, tickets)));
        Assert.Equal(new Dictionary<string, decimal?> { [$"{p1}"] = 1, [$"{p2}"] = 0 }, Map(await Query(analyst, tickets), 2));
        Assert.Equal(new Dictionary<string, decimal?> { [$"{p1}"] = 2 }, Map(await Query(scoped, tickets)));

        // ------------------------------------------------------------------ receivable aging buckets (today in Vietnam time)
        var aging = new { dataset = "RECEIVABLE_AGING", dimensions = new[] { "AgingBucket" }, measures = new[] { new { column = "OutstandingAmount", agg = "sum" } } };
        Assert.Equal(new Dictionary<string, decimal?> { ["D0_30"] = 200, ["D31_60"] = 300, ["D61_90"] = 500, ["D91_180"] = 400, ["NOT_DUE"] = 100 },
            Map(await Query(analyst, aging)));
        Assert.Equal(new Dictionary<string, decimal?> { ["D0_30"] = 200, ["D31_60"] = 300, ["D91_180"] = 400, ["NOT_DUE"] = 100 },
            Map(await Query(scoped, aging)));

        // ------------------------------------------------------------------ purchase orders and commitments
        var orders = new { dataset = "PURCHASE_ORDERS", dimensions = new[] { "OrderStatus" },
            measures = new[] { new { column = "OrderedAmount", agg = "sum" }, new { column = "OrderId", agg = "count_distinct" } } };
        Assert.Equal(new Dictionary<string, decimal?> { ["DRAFT"] = 300000, ["ISSUED"] = 2000000 }, Map(await Query(analyst, orders)));
        Assert.Equal(new Dictionary<string, decimal?> { ["ISSUED"] = 2000000 }, Map(await Query(scoped, orders)));
        Assert.Equal(new Dictionary<string, decimal?> { ["ISSUED"] = 1 }, Map(await Query(scoped, orders), 2));

        // ------------------------------------------------------------------ budget vs commitment with a calculated percentage
        var budget = new
        {
            dataset = "BUDGET_COMMITMENT", dimensions = new[] { "CostCode" },
            measures = new[] { new { column = "BudgetAmount", agg = "sum" }, new { column = "CommittedAmount", agg = "sum" }, new { column = "RemainingAmount", agg = "sum" } },
            calculated = new[] { new { label = "Tỷ lệ cam kết", expression = "sum_CommittedAmount / sum_BudgetAmount", format = "PERCENT" },
                                 new { label = "Chia cho 0", expression = "sum_BudgetAmount / (sum_BudgetAmount - sum_BudgetAmount)", format = "NUMBER" } },
            sort = new[] { new { key = "calc_1", dir = "desc" } },
        };
        var b = await Query(analyst, budget);
        Assert.Equal(["TB", "XD"], b.Data.GetProperty("rows").EnumerateArray().Select(r => r[0].GetString()));
        Assert.Equal(new Dictionary<string, decimal?> { ["TB"] = -500000, ["XD"] = 500000 }, Map(b, 3));
        Assert.Equal(new Dictionary<string, decimal?> { ["TB"] = 200m, ["XD"] = 66.6667m }, Map(b, 4));
        Assert.Equal(new Dictionary<string, decimal?> { ["TB"] = null, ["XD"] = null }, Map(b, 5));   // ÷ 0 ⇒ no value
        Assert.Equal(("Tỷ lệ cam kết", "PERCENT"), (b.Data.GetProperty("columns")[4].GetProperty("label").GetString(),
            b.Data.GetProperty("columns")[4].GetProperty("type").GetString()));
        Assert.Empty((await Query(scoped, new { dataset = "BUDGET_COMMITMENT", dimensions = new[] { "CostCode" },
            measures = new[] { new { column = "BudgetAmount", agg = "sum" } }, filters = new[] { new { column = "ProjectId", op = "eq", value = p2 } } }))
            .Data.GetProperty("rows").EnumerateArray());

        // ------------------------------------------------------------------ marketing funnel: cost per lead, conversion rate
        var funnel = new
        {
            dataset = "MARKETING_FUNNEL", dimensions = new[] { "CampaignName" },
            measures = new[] { new { column = "LeadCount", agg = "sum" }, new { column = "QualifiedCount", agg = "sum" }, new { column = "ConvertedCount", agg = "sum" },
                               new { column = "CostAmount", agg = "sum" } },
            calculated = new[] { new { label = "Chi phí / lead", expression = "sum_CostAmount / sum_LeadCount", format = "MONEY" },
                                 new { label = "Tỷ lệ chuyển đổi", expression = "sum_ConvertedCount ÷ sum_LeadCount", format = "PERCENT" } },
        };
        var f = await Query(analyst, funnel);
        Assert.Equal(new Dictionary<string, decimal?> { ["Facebook tháng 12"] = 3, ["Zalo tháng 12"] = 1 }, Map(f));
        Assert.Equal(new Dictionary<string, decimal?> { ["Facebook tháng 12"] = 2, ["Zalo tháng 12"] = 0 }, Map(f, 2));
        Assert.Equal(new Dictionary<string, decimal?> { ["Facebook tháng 12"] = 1000000, ["Zalo tháng 12"] = 0 }, Map(f, 5));
        Assert.Equal(33.3333m, Map(f, 6)["Facebook tháng 12"]);
        Assert.Equal(["Facebook tháng 12"], Map(await Query(scoped, funnel)).Keys);

        // ------------------------------------------------------------------ agency sales; top-N
        var agency = new { dataset = "AGENCY_SALES", dimensions = new[] { "PartnerName" },
            measures = new[] { new { column = "Id", agg = "count" }, new { column = "DepositedCount", agg = "sum" }, new { column = "SignedCount", agg = "sum" } } };
        var a = await Query(analyst, agency);
        // 5 events (GD3 deposit, GD4 deposit + signing, GD5 deposit + cancel): net 2 deposits (the cancel is -1), 1 signing
        Assert.Equal((5m, 2m, 1m), (Map(a)["Đại lý Ánh Dương"]!.Value, Map(a, 2)["Đại lý Ánh Dương"]!.Value, Map(a, 3)["Đại lý Ánh Dương"]!.Value));
        var cancels = await Query(analyst, new { dataset = "AGENCY_SALES", dimensions = new[] { "EventType" },
            measures = new[] { new { column = "DepositedCount", agg = "sum" } } });
        Assert.Equal(-1m, Map(cancels)["CANCELLED"]);
        Assert.Equal(1m, Map(await Query(scoped, agency))["Đại lý Ánh Dương"]);
        // block / tower names come with the result (ids alone mean nothing on screen); a scoped user only gets the names of their project's blocks
        var bySub = new { dataset = "AGENCY_SALES", dimensions = new[] { "SubdivisionId" }, measures = new[] { new { column = "Id", agg = "count" } } };
        var subLabels = (await Query(analyst, bySub)).Data.GetProperty("labels").GetProperty("SubdivisionId").EnumerateObject().Select(p => p.Value.GetString()).ToList();
        Assert.Equal(["S1 – Khu 1", "S2 – Khu 2"], subLabels.Order());
        Assert.Equal(["S1 – Khu 1"], (await Query(scoped, bySub)).Data.GetProperty("labels").GetProperty("SubdivisionId").EnumerateObject()
            .Select(p => p.Value.GetString()));
        var top = await Query(analyst, new { dataset = "RECEIVABLE_AGING", dimensions = new[] { "AgingBucket" },
            measures = new[] { new { column = "OutstandingAmount", agg = "sum" } }, top = new { key = "sum_OutstandingAmount", n = 2 } });
        Assert.Equal(["D61_90", "D91_180"], top.Data.GetProperty("rows").EnumerateArray().Select(r => r[0].GetString()));
        Assert.False(top.Data.GetProperty("truncated").GetBoolean());

        // ------------------------------------------------------------------ handover items: no data yet, but the scoped query runs
        Assert.Empty((await Query(scoped, new { dataset = "HANDOVER_ITEMS", dimensions = new[] { "Status", "PlannedDate:month" },
            measures = new[] { new { column = "Id", agg = "count" }, new { column = "LateCount", agg = "sum" } } })).Data.GetProperty("rows").EnumerateArray());

        // ------------------------------------------------------------------ dataset permission and injection-like expressions
        var (leadOnly, _) = await UserAsync(t, "leadonly2", await RoleAsync(t, "BI2_LEAD", "crm.lead.view", "rpt.report.view"), all);
        Assert.Equal("FORBIDDEN", (await leadOnly.Post("/api/v1/rpt/studio/query", tickets)).ErrorCode);
        foreach (var expression in new[] { "sum_OutstandingAmount; DROP TABLE rpt.SavedReport", "sum_OutstandingAmount / (SELECT 1)",
                     "v.OutstandingAmount * 2", "sum_OutstandingAmount -- x", "EXEC('x')" })
        {
            var r = await analyst.Post("/api/v1/rpt/studio/query", new { dataset = "RECEIVABLE_AGING", measures = new[] { new { column = "OutstandingAmount", agg = "sum" } },
                calculated = new[] { new { label = "x", expression } } });
            Assert.Equal((HttpStatusCode.BadRequest, "VALIDATION_ERROR"), (r.Status, r.ErrorCode));
        }
        Assert.True(seed.Campaign1 > 0);
    }

    [SkippableFact]
    public async Task Report_studio_slice2_buckets_in_vietnam_time_pivots_with_totals_and_exports_xlsx()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var all = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var (analyst, _) = await UserAsync(t, "analyst3", await RoleAsync(t, "BI3", "prj.project.view", "prj.project.create", "crm.lead.view",
            "rpt.report.view", "rpt.report.manage", "rpt.report.export"), all);
        var p1 = await ProjectAsync(analyst, "B31");
        var tenantId = await TenantIdAsync(t);
        // UTC creation times around the month / quarter / week boundaries of Vietnam time (UTC+7).
        var leads = new (string Code, string Channel, string CreatedUtc)[]
        {
            ("Q1", "FACEBOOK", "2026-03-31T16:59:00"),   // 31/03 23:59 VN → March, Q1
            ("Q2", "FACEBOOK", "2026-03-31T17:00:00"),   // 01/04 00:00 VN → April, Q2
            ("Q3", "ZALO", "2026-06-30T16:00:00"),       // 30/06 23:00 VN → June, Q2
            ("Q4", "ZALO", "2026-06-30T17:30:00"),       // 01/07 00:30 VN → July, Q3
            ("W1", "OTHER", "2026-04-05T16:30:00"),      // Sunday 05/04 23:30 VN → week of Monday 30/03
            ("W2", "ZALO", "2026-04-05T17:30:00"),       // Monday 06/04 00:30 VN → week of 06/04
        };
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async c =>
        {
            foreach (var (code, channel, created) in leads)
                await c.ExecuteAsync("""
                    INSERT crm.Lead (TenantId, LegalEntityId, LeadCode, ProjectId, FullName, SourceChannel, Status, CreatedAt)
                    VALUES (@t, @le, @code, @p1, N'Lead', @channel, 'NEW', @created);
                    """, new { t = tenantId, le = t.LegalEntityId, code, p1, channel,
                               created = DateTime.Parse(created, CultureInfo.InvariantCulture) });
            return 0;
        });

        async Task<Dictionary<string, decimal?>> Buckets(string bucket) => Map(await Query(analyst, new { dataset = "LEADS",
            dimensions = new[] { $"CreatedDate:{bucket}" }, measures = new[] { new { column = "Id", agg = "count" } } }));
        Assert.Equal(new Dictionary<string, decimal?> { ["2026-03"] = 1, ["2026-04"] = 3, ["2026-06"] = 1, ["2026-07"] = 1 }, await Buckets("month"));
        Assert.Equal(new Dictionary<string, decimal?> { ["2026-Q1"] = 1, ["2026-Q2"] = 4, ["2026-Q3"] = 1 }, await Buckets("quarter"));
        Assert.Equal(new Dictionary<string, decimal?> { ["2026"] = 6 }, await Buckets("year"));
        var weeks = await Buckets("week");
        Assert.Equal((3m, 1m), (weeks["2026-03-30"]!.Value, weeks["2026-04-06"]!.Value));   // Q1, Q2 and W1 fall in the week of Monday 30/03
        Assert.Equal(1m, (await Buckets("day"))["2026-04-01"]);

        // ------------------------------------------------------------------ pivot: channel × quarter with totals (computed by the database)
        var pivotQuery = new
        {
            dataset = "LEADS", dimensions = new[] { "SourceChannel", "CreatedDate:quarter" },
            measures = new[] { new { column = "Id", agg = "count" } }, pivot = new { column = "CreatedDate:quarter" },
        };
        var pv = (await Query(analyst, pivotQuery)).Data.GetProperty("pivot");
        Assert.Equal(["2026-Q1", "2026-Q2", "2026-Q3"], pv.GetProperty("columnValues").EnumerateArray().Select(v => v.GetString()));
        var rows = pv.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("keys")[0].GetString()!,
            r => (Cells: r.GetProperty("cells").EnumerateArray().Select(c => c[0].ValueKind == JsonValueKind.Null ? (int?)null : c[0].GetInt32()).ToList(),
                  Total: r.GetProperty("total")[0].GetInt32()));
        Assert.Equal([1, 1, null], rows["FACEBOOK"].Cells);
        Assert.Equal(2, rows["FACEBOOK"].Total);
        Assert.Equal([null, 2, 1], rows["ZALO"].Cells);
        Assert.Equal([null, 1, null], rows["OTHER"].Cells);
        Assert.Equal([1, 4, 1], pv.GetProperty("columnTotals").EnumerateArray().Select(c => c[0].GetInt32()));
        Assert.Equal(6, pv.GetProperty("grandTotal")[0].GetInt32());

        // ------------------------------------------------------------------ saved pivot report → XLSX (read back with the same library), audited
        var saved = await TenantScenario.Ok(analyst.Post("/api/v1/rpt/studio/reports", new { name = "Lead theo quý", visibility = "PRIVATE",
            query = pivotQuery }), Created);
        Assert.Equal("CreatedDate:quarter", saved.Data.GetProperty("definition").GetProperty("pivot").GetProperty("column").GetString());
        var (status, bytes, response) = await analyst.GetRaw($"/api/v1/rpt/studio/reports/{saved.Id}/export.xlsx");
        Assert.Equal(Ok, status);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType!.MediaType);
        using (var doc = SpreadsheetDocument.Open(new MemoryStream(bytes), false))
        {
            var sheet = doc.WorkbookPart!.WorksheetParts.Single().Worksheet;
            Assert.Empty(sheet.Descendants<CellFormula>());
            var cells = sheet.Descendants<Cell>().ToDictionary(c => c.CellReference!.Value!, c => c.CellValue?.Text ?? c.InnerText);
            Assert.Equal(["Nguồn", "2026-Q1", "2026-Q2", "2026-Q3", "Tổng"], new[] { "A1", "B1", "C1", "D1", "E1" }.Select(k => cells[k]));
            Assert.Equal(["Facebook", "1", "1", "2"], new[] { "A2", "B2", "C2", "E2" }.Select(k => cells[k]));
            Assert.False(cells.ContainsKey("D2"));   // no FACEBOOK lead in Q3
            Assert.Equal(["Khác", "1", "1"], new[] { "A3", "C3", "E3" }.Select(k => cells[k]));
            Assert.Equal(["Tổng cộng", "1", "4", "1", "6"], new[] { "A5", "B5", "C5", "D5", "E5" }.Select(k => cells[k]));
        }
        var (csvStatus, csv, _) = await analyst.GetRaw($"/api/v1/rpt/studio/reports/{saved.Id}/export.csv");
        Assert.Equal(Ok, csvStatus);
        Assert.StartsWith("Nguồn,2026-Q1,2026-Q2,2026-Q3,Tổng\r\n", System.Text.Encoding.UTF8.GetString(csv, 3, csv.Length - 3));
        var (viewer, _) = await UserAsync(t, "viewer3", await RoleAsync(t, "BI3_VIEW", "crm.lead.view", "rpt.report.view", "rpt.report.manage"), all);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetRaw($"/api/v1/rpt/studio/reports/{saved.Id}/export.xlsx")).Status);   // no rpt.report.export
        await using (var sys = new SqlConnection(db.SystemConnectionString))
        {
            await sys.OpenAsync();
            await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
            var formats = (await sys.QueryAsync<string>($"""
                SELECT {SqlCompat.JsonValue("AfterJson", "$.format")} FROM core.AuditLog WHERE EntityName = 'rpt.SavedReport' AND EntityId = @Id AND Action = 'EXPORT' ORDER BY Id
                """, new { saved.Id })).ToList();
            Assert.Equal(["XLSX", "CSV"], formats);
        }
    }

    /// <summary>A configured mail server that keeps the messages.</summary>
    private sealed class CapturingEmailSender : IEmailSender
    {
        public ConcurrentQueue<EmailMessage> Sent { get; } = new();
        public bool IsConfigured => true;
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) { Sent.Enqueue(message); return Task.CompletedTask; }
    }

    private static Dictionary<string, string> SheetCells(byte[] xlsx)
    {
        using var doc = SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        return doc.WorkbookPart!.WorksheetParts.Single().Worksheet.Descendants<Cell>()
            .ToDictionary(c => c.CellReference!.Value!, c => c.CellValue?.Text ?? c.InnerText);
    }

    [SkippableFact]
    public async Task Report_studio_schedule_delivers_each_recipient_their_own_scope_and_skips_unauthorised_ones()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var all = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var (owner, ownerId) = await UserAsync(t, "owner4", await RoleAsync(t, "BI4", "prj.project.view", "prj.project.create", "crm.lead.view",
            "rpt.report.view", "rpt.report.manage", "rpt.report.export"), all);
        var p1 = await ProjectAsync(owner, "B41");
        var p2 = await ProjectAsync(owner, "B42");
        var tenantId = await TenantIdAsync(t);
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync("""
            INSERT crm.Lead (TenantId, LegalEntityId, LeadCode, ProjectId, FullName, SourceChannel, Status)
            VALUES (@t, @le, 'S1', @p1, N'Lead', 'FACEBOOK', 'NEW'), (@t, @le, 'S2', @p1, N'Lead', 'FACEBOOK', 'NEW'), (@t, @le, 'S3', @p2, N'Lead', 'ZALO', 'NEW');
            """, new { t = tenantId, le = t.LegalEntityId, p1, p2 }));
        var (_, scopedId) = await UserAsync(t, "scoped4", await RoleAsync(t, "BI4_P1", "crm.lead.view", "rpt.report.view"), new { v = 1, projectIds = new[] { p1 } });
        var (_, noLeadId) = await UserAsync(t, "nolead4", await RoleAsync(t, "BI4_NOLEAD", "rpt.report.view"), all);
        var (other, _) = await UserAsync(t, "other4", await RoleAsync(t, "BI4_OTHER", "crm.lead.view", "rpt.report.view", "rpt.report.manage", "rpt.report.export"), all);
        var (manager, _) = await UserAsync(t, "manager4", await RoleAsync(t, "BI4_MGR", "crm.lead.view", "rpt.report.view", "rpt.report.manage"), all);

        var report = await TenantScenario.Ok(owner.Post("/api/v1/rpt/studio/reports", new { name = "Lead theo dự án", visibility = "SHARED",
            query = new { dataset = "LEADS", dimensions = new[] { "ProjectId" }, measures = new[] { new { column = "Id", agg = "count" } } } }), Created);
        var url = $"/api/v1/rpt/studio/reports/{report.Id}/schedule";
        var body = new { frequency = "DAILY", sendHour = 7, format = "XLSX", recipientUserIds = new[] { ownerId, scopedId, noLeadId }, isEnabled = true,
            dayOfWeek = (int?)null, dayOfMonth = (int?)null };

        // ------------------------------------------------------------------ who may schedule, what is accepted
        Assert.Equal("FORBIDDEN", (await manager.Put(url, body)).ErrorCode);                  // no rpt.report.export
        Assert.Equal("RPT_REPORT_NOT_OWNER", (await other.Put(url, body)).ErrorCode);        // not the report's owner
        Assert.Equal("VALIDATION_ERROR", (await owner.Put(url, body with { recipientUserIds = new[] { ownerId, 987654321L } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await owner.Put(url, body with { frequency = "WEEKLY" })).ErrorCode);   // day of week missing
        Assert.Equal("VALIDATION_ERROR", (await owner.Put(url, body with { sendHour = 24 })).ErrorCode);
        var schedule = (await TenantScenario.Ok(owner.Put(url, body), Ok)).Data.GetProperty("schedule");
        var nextRunAt = schedule.GetProperty("nextRunAt").GetDateTime();
        Assert.Equal((0, 0), (nextRunAt.Hour, nextRunAt.Minute));   // stored in UTC: 07:00 Vietnam time = 00:00 UTC
        Assert.InRange(nextRunAt, DateTime.UtcNow, DateTime.UtcNow.AddDays(1));
        Assert.Equal(["owner4", "scoped4", "nolead4"], schedule.GetProperty("recipients").EnumerateArray().Select(r => r.GetProperty("fullName").GetString()));

        // ------------------------------------------------------------------ the scheduler run (triggered explicitly; disabled in the harness)
        var mail = new CapturingEmailSender();
        await using var mailApi = Api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IEmailSender>(mail)));
        async Task<string> RunJobAsync(DateTime at)
        {
            await using var scope = mailApi.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(null, "test"));
            return await scope.ServiceProvider.GetRequiredService<ReportScheduleJob>().RunAsync(at);
        }
        Assert.Contains("runs=0", await RunJobAsync(nextRunAt.AddMinutes(-1)));   // not due yet
        Assert.Contains("runs=1 sent=2 skipped=1", await RunJobAsync(nextRunAt.AddMinutes(1)));
        Assert.Contains("runs=0", await RunJobAsync(nextRunAt.AddMinutes(2)));    // the slot was claimed: no second delivery

        var toOwner = Assert.Single(mail.Sent, m => m.To == "owner4@example.test");
        var toScoped = Assert.Single(mail.Sent, m => m.To == "scoped4@example.test");
        Assert.DoesNotContain(mail.Sent, m => m.To == "nolead4@example.test");
        Assert.Contains("Lead theo dự án", toOwner.Subject);
        var ownerCells = SheetCells(toOwner.Attachments!.Single().Content);
        Assert.Equal(("Dự án", "Số lead"), (ownerCells["A1"], ownerCells["B1"]));
        Assert.Equal([$"{p1}", "2", $"{p2}", "1"], new[] { "A2", "B2", "A3", "B3" }.Select(k => ownerCells[k]));
        var scopedCells = SheetCells(toScoped.Attachments!.Single().Content);
        Assert.Equal([$"{p1}", "2"], new[] { "A2", "B2" }.Select(k => scopedCells[k]));
        Assert.False(scopedCells.ContainsKey("A3"));   // P2 is outside the recipient's own scope
        Assert.Equal(StudioXlsx.ContentType, toScoped.Attachments!.Single().ContentType);

        var view = (await TenantScenario.Ok(owner.Get(url), Ok)).Data;
        var deliveries = view.GetProperty("deliveries").EnumerateArray()
            .ToDictionary(d => d.GetProperty("recipientUserId").GetInt64(), d => (Status: d.GetProperty("status").GetString(), Reason: d.GetProperty("reason").GetString(),
                Rows: d.GetProperty("rowCount").ValueKind == JsonValueKind.Null ? (int?)null : d.GetProperty("rowCount").GetInt32()));
        Assert.Equal(("SENT", (string?)null, (int?)2), deliveries[ownerId]);
        Assert.Equal(("SENT", (string?)null, (int?)1), deliveries[scopedId]);
        Assert.Equal(("SKIPPED", (string?)"NO_DATASET_PERMISSION", (int?)null), deliveries[noLeadId]);
        Assert.True(view.GetProperty("schedule").GetProperty("nextRunAt").GetDateTime() > nextRunAt);

        // ------------------------------------------------------------------ a private report reaches only its owner; without SMTP nothing is sent
        var rv = report.Data.GetProperty("rowVersion").GetString();
        await TenantScenario.Ok(owner.Put($"/api/v1/rpt/studio/reports/{report.Id}", new { name = "Lead theo dự án", visibility = "PRIVATE",
            query = new { dataset = "LEADS", dimensions = new[] { "ProjectId" }, measures = new[] { new { column = "Id", agg = "count" } } }, rowVersion = rv }), Ok);
        var run = (await TenantScenario.Ok(owner.Post($"{url}/run"), Ok)).Data;   // the default harness has no mail server
        Assert.Equal((0, 2, 1), (run.GetProperty("sent").GetInt32(), run.GetProperty("skipped").GetInt32(), run.GetProperty("notSent").GetInt32()));
        var manual = (await TenantScenario.Ok(owner.Get(url), Ok)).Data.GetProperty("deliveries").EnumerateArray()
            .Where(d => d.GetProperty("isManual").GetBoolean())
            .ToDictionary(d => d.GetProperty("recipientUserId").GetInt64(), d => $"{d.GetProperty("status").GetString()}/{d.GetProperty("reason").GetString()}");
        Assert.Equal("NOT_SENT/EMAIL_NOT_CONFIGURED", manual[ownerId]);
        Assert.Equal("SKIPPED/REPORT_NOT_VISIBLE", manual[scopedId]);
        Assert.Equal("SKIPPED/NO_DATASET_PERMISSION", manual[noLeadId]);

        // ------------------------------------------------------------------ the owner removes the schedule; the job no longer sends it
        await TenantScenario.Ok(owner.Delete(url), Ok);
        Assert.Equal(JsonValueKind.Null, (await TenantScenario.Ok(owner.Get(url), Ok)).Data.GetProperty("schedule").ValueKind);
        Assert.Contains("runs=0", await RunJobAsync(DateTime.UtcNow.AddDays(3)));
    }
}
