using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// Audit A07 / ADR-118 – contractor contracts: the BOQ value becomes a budget commitment only when a second person puts the signed contract in
/// force; a variation order changes the committed cost only once approved by another person; quantities are paid only after an approved work
/// acceptance (never past the contract quantity); a payment certificate = accepted value − advance recovery − retention (rates typed from the
/// contract) approved by another person; contractor invoices of a registered contract refer to an approved certificate and never exceed its net;
/// the settlement (quyết toán) needs the advance recovered and another person; the retention is released only after settlement.
/// </summary>
public sealed partial class SalesTests
{
    private static JsonElement Last(ApiUser.Result r, string list) => r.Data.GetProperty(list).EnumerateArray().Last();
    private static decimal Pos(ApiUser.Result r, string field) => r.Data.GetProperty("position").GetProperty(field).GetDecimal();

    [SkippableFact]
    public async Task Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, tenantId, _, _, _, _, _, _, project, _, _, _, _, _) = await ArrangeAsync(1);
        var qsRole = await RoleAsync(t, "A07_QS", "prj.project.view", "doc.document.view", "doc.document.upload", "pur.supplier.view", "pur.supplier.manage",
            "pur.contract.view", "pur.contract.manage", "pur.acceptance.manage", "pur.certificate.manage", "pur.invoice.record", "bud.budget.view");
        var dirRole = await RoleAsync(t, "A07_DIRECTOR", "prj.project.view", "doc.document.view", "doc.document.upload", "pur.supplier.view", "pur.contract.view",
            "pur.contract.manage", "pur.contract.approve", "pur.certificate.approve", "pur.invoice.review", "bud.budget.view");
        var tvgsRole = await RoleAsync(t, "A07_SUPERVISOR", "prj.project.view", "pur.contract.view", "pur.acceptance.approve");
        var qs = await UserWithRoleAsync(t, "a07qs", qsRole);
        var dir = await UserWithRoleAsync(t, "a07dir", dirRole);
        var tvgs = await UserWithRoleAsync(t, "a07tvgs", tvgsRole);
        await dir.StepUp(TenantScenario.NewPassword);
        async Task<long> DocAsync(string title) => (await TenantScenario.Ok(qs.Upload("/api/v1/doc/documents", "bb.pdf", DocumentTests.Pdf(title),
            new Dictionary<string, string> { ["title"] = title, ["category"] = "EVIDENCE", ["confidentiality"] = "INTERNAL" }), Created)).Id;
        async Task<decimal> CommittedAsync() =>
            (await TenantScenario.Ok(qs.Get($"/api/v1/bud/projects/{project}/comparison"), Ok)).Data.GetProperty("committedAmount").GetDecimal();

        var sup = await TenantScenario.Ok(qs.Post("/api/v1/pur/suppliers", new { supplierCode = "NT-A07", supplierName = "Công ty Xây dựng A07",
            taxCode = "0109997007" }), Created);
        var committedBefore = await CommittedAsync();
        object Contract(decimal advance = 40_000_000m, string? rowVersion = null) => new { rowVersion, supplierId = sup.Id, projectId = project, contractType = "CONSTRUCTION", priceType = "FIXED_UNIT_PRICE",
            title = "Thi công phần móng và thân", advanceAmount = advance, advanceRecoveryPct = 20m, retentionPct = 5m, paymentTermDays = 15,
            lines = new object[]
            {
                new { itemCode = "M01", description = "Bê tông móng", unit = "m3", quantity = 100m, unitPrice = 2_000_000m, costCode = "XD.MONG" },
                new { itemCode = "T01", description = "Cốt thép thân", unit = "tấn", quantity = 10m, unitPrice = 20_000_000m, costCode = "XD.THAN" },
            } };

        // ------------------------------------------------------------------ contract: draft → active by a second person with the signed copy
        Assert.Equal("VALIDATION_ERROR", (await qs.Post("/api/v1/pur/contracts", Contract(advance: 500_000_000m))).ErrorCode);
        Assert.Equal("FORBIDDEN", (await tvgs.Post("/api/v1/pur/contracts", Contract())).ErrorCode);
        var c = await TenantScenario.Ok(qs.Post("/api/v1/pur/contracts", Contract()), Created);
        Assert.Equal(("DRAFT", 400_000_000m), (Status(c), c.Data.GetProperty("currentValue").GetDecimal()));
        Assert.Equal(committedBefore, await CommittedAsync());                              // a draft commits nothing
        Assert.Equal("FORBIDDEN", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/activate", new { rowVersion = Rv(c) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await dir.Post($"/api/v1/pur/contracts/{c.Id}/activate", new { rowVersion = Rv(c) })).ErrorCode);   // no signed copy
        var own = await TenantScenario.Ok(dir.Post("/api/v1/pur/contracts", Contract()), Created);
        var signed = await DocAsync("Hợp đồng thi công đã ký");
        Assert.Equal("SOD_VIOLATION", (await dir.Post($"/api/v1/pur/contracts/{own.Id}/activate", new { rowVersion = Rv(own), documentId = signed, signedDate = Today })).ErrorCode);
        c = await TenantScenario.Ok(dir.Post($"/api/v1/pur/contracts/{c.Id}/activate", new { rowVersion = Rv(c), documentId = signed, signedDate = Today }), Ok);
        Assert.Equal("ACTIVE", Status(c));
        Assert.Equal(committedBefore + 400_000_000m, await CommittedAsync());               // the contract hits the budget commitment
        Assert.Equal("PUR_CONTRACT_LOCKED", (await qs.Put($"/api/v1/pur/contracts/{c.Id}", Contract(rowVersion: Rv(c)))).ErrorCode);
        var contractNo = c.Data.GetProperty("contractNo").GetString()!;
        var l1 = c.Data.GetProperty("lines")[0].GetProperty("id").GetInt64();
        var l2 = c.Data.GetProperty("lines")[1].GetProperty("id").GetInt64();

        // a registered contract is not paid by reference only
        Assert.Equal("PUR_CERTIFICATE_REQUIRED", (await qs.Post("/api/v1/pur/supplier-invoices", new { supplierId = sup.Id, contractRef = contractNo, projectId = project,
            invoiceNo = "A07-0000", invoiceDate = Today, amountBeforeTax = 10_000_000m, vatAmount = 1_000_000m, totalAmount = 11_000_000m })).ErrorCode);

        // ------------------------------------------------------------------ advance within the contract advance, approved by another person
        Assert.Equal("PUR_OVER_ADVANCE", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/certificates", new { kind = "ADVANCE", advanceAmount = 50_000_000m })).ErrorCode);
        c = await TenantScenario.Ok(qs.Post($"/api/v1/pur/contracts/{c.Id}/certificates", new { kind = "ADVANCE", advanceAmount = 40_000_000m }), Created);
        var adv = Last(c, "certificates");
        Assert.Equal(40_000_000m, adv.GetProperty("netAmount").GetDecimal());
        Assert.Equal("FORBIDDEN", (await qs.Post($"/api/v1/pur/certificates/{adv.GetProperty("id").GetInt64()}/approve",
            new { rowVersion = adv.GetProperty("rowVersion").GetString() })).ErrorCode);
        c = await TenantScenario.Ok(dir.Post($"/api/v1/pur/certificates/{adv.GetProperty("id").GetInt64()}/approve",
            new { rowVersion = adv.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal((40_000_000m, 40_000_000m), (Pos(c, "advancePaid"), Pos(c, "advanceOutstanding")));

        // ------------------------------------------------------------------ work acceptance: record + second person; never past the contract quantity
        var record = await DocAsync("Biên bản nghiệm thu đợt 1");
        Assert.Equal("PUR_OVER_ACCEPTANCE", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/acceptances", new { acceptanceDate = Today, documentId = record,
            lines = new[] { new { contractLineId = l1, quantity = 120m } } })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/acceptances", new { acceptanceDate = Today,
            lines = new[] { new { contractLineId = l1, quantity = 50m } } })).ErrorCode);                                          // no acceptance record
        c = await TenantScenario.Ok(qs.Post($"/api/v1/pur/contracts/{c.Id}/acceptances", new { acceptanceDate = Today, documentId = record,
            lines = new[] { new { contractLineId = l1, quantity = 50m }, new { contractLineId = l2, quantity = 5m } } }), Created);
        var acc = Last(c, "acceptances");
        var accId = acc.GetProperty("id").GetInt64();
        Assert.Equal(200_000_000m, acc.GetProperty("amount").GetDecimal());
        // acceptance before payment: a draft acceptance cannot be certified
        Assert.Equal("PUR_ACCEPTANCE_NOT_APPROVED", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/certificates", new { kind = "INTERIM", acceptanceId = accId })).ErrorCode);
        Assert.Equal("FORBIDDEN", (await qs.Post($"/api/v1/pur/acceptances/{accId}/approve", new { rowVersion = acc.GetProperty("rowVersion").GetString() })).ErrorCode);
        c = await TenantScenario.Ok(tvgs.Post($"/api/v1/pur/acceptances/{accId}/approve", new { rowVersion = acc.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal((50m, 200_000_000m), (c.Data.GetProperty("lines")[0].GetProperty("acceptedQuantity").GetDecimal(), Pos(c, "acceptedValue")));

        // ------------------------------------------------------------------ interim certificate: 200M − 20% recovery (40M) − 5% retention (10M) = 150M
        c = await TenantScenario.Ok(qs.Post($"/api/v1/pur/contracts/{c.Id}/certificates", new { kind = "INTERIM", acceptanceId = accId }), Created);
        var cert = Last(c, "certificates");
        var certId = cert.GetProperty("id").GetInt64();
        Assert.Equal((200_000_000m, 40_000_000m, 10_000_000m, 150_000_000m), (cert.GetProperty("grossAmount").GetDecimal(),
            cert.GetProperty("advanceRecovery").GetDecimal(), cert.GetProperty("retentionHeld").GetDecimal(), cert.GetProperty("netAmount").GetDecimal()));
        Assert.Equal("PUR_ACCEPTANCE_CERTIFIED", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/certificates", new { kind = "INTERIM", acceptanceId = accId })).ErrorCode);
        object Invoice(string no, decimal before) => new { supplierId = sup.Id, paymentCertificateId = certId, invoiceNo = no, invoiceDate = Today,
            amountBeforeTax = before, vatAmount = before / 10, totalAmount = before + before / 10 };
        Assert.Equal("PUR_CERTIFICATE_NOT_APPROVED", (await qs.Post("/api/v1/pur/supplier-invoices", Invoice("A07-0001", 150_000_000m))).ErrorCode);
        c = await TenantScenario.Ok(dir.Post($"/api/v1/pur/certificates/{certId}/approve", new { rowVersion = cert.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal((0m, 150_000_000m + 40_000_000m), (Pos(c, "advanceOutstanding"), Pos(c, "certifiedNet")));

        // ------------------------------------------------------------------ the contractor invoice stays within the certificate (payment ≤ accepted value)
        Assert.Equal("PUR_OVER_CERTIFIED", (await qs.Post("/api/v1/pur/supplier-invoices", Invoice("A07-0001", 160_000_000m))).ErrorCode);
        var inv = await TenantScenario.Ok(qs.Post("/api/v1/pur/supplier-invoices", Invoice("A07-0001", 150_000_000m)), Created);
        Assert.Equal((contractNo, project, certId), (inv.Data.GetProperty("contractRef").GetString(), inv.Data.GetProperty("projectId").GetInt64(),
            inv.Data.GetProperty("paymentCertificateId").GetInt64()));
        Assert.Equal(BusinessToday.AddDays(15).ToString("yyyy-MM-dd"), inv.Data.GetProperty("dueDate").GetString());   // the contract's payment days
        Assert.Equal("PUR_OVER_CERTIFIED", (await qs.Post("/api/v1/pur/supplier-invoices", Invoice("A07-0002", 10m))).ErrorCode);
        inv = await TenantScenario.Ok(dir.Post($"/api/v1/pur/supplier-invoices/{inv.Id}/accept", new { rowVersion = Rv(inv) }), Ok);
        Assert.Equal("ACCEPTED", Status(inv));
        cert = Last(c, "certificates");
        Assert.Equal("PUR_CERTIFICATE_INVOICED", (await dir.Post($"/api/v1/pur/certificates/{certId}/cancel", new { rowVersion = cert.GetProperty("rowVersion").GetString(),
            reason = "Lập lại chứng nhận" })).ErrorCode);

        // ------------------------------------------------------------------ variation: changes the committed cost only once approved by another person
        Assert.Equal("PUR_VARIATION_BELOW_ACCEPTED", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/variations", new { title = "Giảm thép", reason = "Đổi thiết kế",
            lines = new[] { new { contractLineId = (long?)l2, quantityDelta = -6m } } })).ErrorCode);
        c = await TenantScenario.Ok(qs.Post($"/api/v1/pur/contracts/{c.Id}/variations", new { title = "Phát sinh số 1", reason = "Điều chỉnh thiết kế móng",
            lines = new object[]
            {
                new { contractLineId = l1, quantityDelta = 20m },
                new { contractLineId = l2, quantityDelta = -4m },
                new { quantityDelta = 100m, description = "Chống thấm sàn", unit = "m2", unitPrice = 300_000m, costCode = "XD.CHONGTHAM" },
            } }), Created);
        var vo = Last(c, "variations");
        Assert.Equal(("DRAFT", -10_000_000m), (vo.GetProperty("status").GetString(), vo.GetProperty("amount").GetDecimal()));
        Assert.Equal(committedBefore + 400_000_000m, await CommittedAsync());               // not yet approved
        Assert.Equal("FORBIDDEN", (await qs.Post($"/api/v1/pur/variations/{vo.GetProperty("id").GetInt64()}/approve",
            new { rowVersion = vo.GetProperty("rowVersion").GetString() })).ErrorCode);
        c = await TenantScenario.Ok(dir.Post($"/api/v1/pur/variations/{vo.GetProperty("id").GetInt64()}/approve",
            new { rowVersion = vo.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal((390_000_000m, 400_000_000m, -10_000_000m), (c.Data.GetProperty("currentValue").GetDecimal(), c.Data.GetProperty("originalValue").GetDecimal(),
            Pos(c, "approvedVariations")));
        Assert.Equal(3, c.Data.GetProperty("lines").GetArrayLength());
        Assert.Equal((120m, 6m), (c.Data.GetProperty("lines")[0].GetProperty("quantity").GetDecimal(), c.Data.GetProperty("lines")[1].GetProperty("quantity").GetDecimal()));
        Assert.Equal(committedBefore + 390_000_000m, await CommittedAsync());               // the approved variation moved the committed cost
        var byCode = (await TenantScenario.Ok(qs.Get($"/api/v1/bud/projects/{project}/comparison"), Ok)).Data.GetProperty("lines").EnumerateArray()
            .ToDictionary(x => x.GetProperty("costCode").GetString() ?? "", x => x.GetProperty("committedAmount").GetDecimal());
        Assert.Equal(30_000_000m, byCode["XD.CHONGTHAM"]);

        // ------------------------------------------------------------------ settlement: second person; then the retention is released
        Assert.Equal("VALIDATION_ERROR", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/settlement/request", new { rowVersion = Rv(c) })).ErrorCode);
        var settlementDoc = await DocAsync("Biên bản quyết toán");
        c = await TenantScenario.Ok(qs.Post($"/api/v1/pur/contracts/{c.Id}/settlement/request", new { rowVersion = Rv(c), documentId = settlementDoc }), Ok);
        Assert.Equal(("SETTLEMENT_PENDING", 200_000_000m), (Status(c), c.Data.GetProperty("settledValue").GetDecimal()));
        Assert.Equal("PUR_CONTRACT_NOT_ACTIVE", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/acceptances", new { acceptanceDate = Today, documentId = record,
            lines = new[] { new { contractLineId = l1, quantity = 1m } } })).ErrorCode);
        Assert.Equal("PUR_CONTRACT_NOT_SETTLED", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/certificates", new { kind = "RETENTION_RELEASE",
            retentionReleased = 10_000_000m })).ErrorCode);
        c = await TenantScenario.Ok(dir.Post($"/api/v1/pur/contracts/{c.Id}/settlement/approve", new { rowVersion = Rv(c) }), Ok);
        Assert.Equal("SETTLED", Status(c));
        Assert.Equal(committedBefore + 200_000_000m, await CommittedAsync());               // a settled contract commits its settled value
        Assert.Equal("PUR_OVER_RETENTION_RELEASE", (await qs.Post($"/api/v1/pur/contracts/{c.Id}/certificates", new { kind = "RETENTION_RELEASE",
            retentionReleased = 10_000_001m })).ErrorCode);
        c = await TenantScenario.Ok(qs.Post($"/api/v1/pur/contracts/{c.Id}/certificates", new { kind = "RETENTION_RELEASE", retentionReleased = 10_000_000m }), Created);
        var rel = Last(c, "certificates");
        c = await TenantScenario.Ok(dir.Post($"/api/v1/pur/certificates/{rel.GetProperty("id").GetInt64()}/approve",
            new { rowVersion = rel.GetProperty("rowVersion").GetString() }), Ok);
        // everything certified = the accepted value: advance 40M + interim 150M + retention 10M = 200M
        Assert.Equal((200_000_000m, 200_000_000m), (Pos(c, "certifiedNet"), Pos(c, "acceptedValue")));
        Assert.Equal(150_000_000m, Pos(c, "invoicedAmount"));
        var list = await TenantScenario.Ok(dir.Get($"/api/v1/pur/contracts?projectId={project}&status=SETTLED"), Ok);
        Assert.Contains(list.Data.EnumerateArray(), x => x.GetProperty("id").GetInt64() == c.Id);

        // ------------------------------------------------------------------ the database refuses what the service refuses
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], async cn =>
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => cn.ExecuteAsync("UPDATE pur.PaymentCertificate SET ApprovedBy = CreatedBy WHERE Id = @certId;", new { certId }));
            Assert.Equal(547, e.Number);                                                       // four eyes on certificates
            e = await Assert.ThrowsAsync<SqlException>(() => cn.ExecuteAsync("UPDATE pur.ContractorContractLine SET AcceptedQuantity = Quantity + 1 WHERE Id = @l1;", new { l1 }));
            Assert.True(e.Number is 547 or 51773);                                             // never past the contract quantity
            e = await Assert.ThrowsAsync<SqlException>(() => cn.ExecuteAsync("UPDATE pur.ContractorContract SET Status = 'ACTIVE' WHERE Id = @Id;", new { c.Id }));
            Assert.Equal(51770, e.Number);                                                     // a settled contract is final
            var audits = await cn.QuerySingleAsync<int>("SELECT COUNT(*) FROM core.AuditLog WHERE EntityName IN ('pur.ContractorContract','pur.VariationOrder','pur.WorkAcceptance','pur.PaymentCertificate') AND EntityId IN (SELECT Id FROM pur.ContractorContract WHERE Id = @Id UNION ALL SELECT Id FROM pur.PaymentCertificate WHERE ContractId = @Id UNION ALL SELECT Id FROM pur.WorkAcceptance WHERE ContractId = @Id UNION ALL SELECT Id FROM pur.VariationOrder WHERE ContractId = @Id);", new { c.Id });
            Assert.True(audits >= 10, $"audit rows: {audits}");
            return 0;
        });
    }
}
