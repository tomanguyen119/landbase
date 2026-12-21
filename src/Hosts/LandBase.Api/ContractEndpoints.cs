using LandBase.Modules.Contract;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Api;

/// <summary>/api/v1/ctr – contract templates and sale contracts, slice 1 (06 §3.11, ADR-020).</summary>
internal static class ContractEndpoints
{
    public static void Map(WebApplication app)
    {
        var ctr = app.MapGroup("/api/v1/ctr");

        ctr.MapGet("/templates", async (string? contractKind, string? status, long? projectId, int? page, int? pageSize, string? documentType, bool? mergeOnly,
                HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.ListAsync(new TemplateListQuery(contractKind, status, projectId, page ?? 1, pageSize ?? 50, documentType, mergeOnly),
                http.RequestAborted)));
        ctr.MapGet("/templates/{id:long}", async (long id, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        ctr.MapPost("/templates", async (TemplateRequest body, HttpContext http, TemplateService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ctr/templates/{r.Id}", r);
        });
        ctr.MapPost("/templates/{id:long}/submit", async (long id, TemplateActionRequest body, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.SubmitAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/templates/{id:long}/discard", async (long id, TemplateActionRequest body, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.DiscardAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/templates/{id:long}/retire", async (long id, TemplateActionRequest body, HttpContext http, TemplateService svc) =>
            Envelope.Ok(http, await svc.RetireAsync(id, body, http.RequestAborted)));

        // ADR-085: .docx merge templates (same table, approval DOC_TEMPLATE), field reference, preview, generation and generated documents.
        ctr.MapPost("/templates/merge", async (HttpContext http, TemplateService svc) =>
        {
            if (!http.Request.HasFormContentType) throw ValidationException.For("file", "Gửi mẫu bằng multipart/form-data.");
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (form.Files.Count != 1 || form.Files[0].Name != "file") throw ValidationException.For("file", "Gửi đúng một tệp trong trường 'file'.");
            var f = form.Files[0];
            string? Text(string k) => string.IsNullOrWhiteSpace(form[k]) ? null : form[k].ToString().Trim();
            T? Parse<T>(string k) where T : struct, IParsable<T> =>
                Text(k) is not { } t ? null : T.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x
                    : throw ValidationException.For(char.ToLowerInvariant(k[0]) + k[1..], "Giá trị không hợp lệ.");
            // ADR-096: optional handwriting blanks (handover minutes) and amount-in-words variants frozen with the template version.
            var words = Text("numberWordsZero") is null && Text("numberWordsThousand") is null && Text("numberWordsFour") is null ? null
                : new LandBase.SharedKernel.VietnameseNumberWordsOptions(Text("numberWordsZero") ?? "linh", Text("numberWordsThousand") ?? "nghìn",
                    Text("numberWordsFour") ?? "tư");
            var r = await svc.UploadMergeTemplateAsync(new MergeTemplateRequest(Parse<long>("legalEntityId"), Text("templateCode"), Text("templateName"),
                Text("documentType"), Text("contractKind"), Parse<long>("projectId"), Parse<DateOnly>("effectiveFrom"), Parse<DateOnly>("effectiveTo"),
                Parse<bool>("allowHandwriting"), words),
                new TemplateFile(f.FileName, f.Length, f.OpenReadStream()), http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ctr/templates/{r.Id}", r);
        }).DisableAntiforgery().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(TemplateService.MaxTemplateBytes + 1024 * 1024));
        // ADR-096 (BQ-179): tenant default of the amount-in-words variants.
        ctr.MapGet("/settings/number-words", async (HttpContext http, NumberWordsSettings svc) => Envelope.Ok(http, await svc.GetAsync(http.RequestAborted)));
        ctr.MapPut("/settings/number-words", async (LandBase.SharedKernel.VietnameseNumberWordsOptions body, HttpContext http, NumberWordsSettings svc) =>
            Envelope.Ok(http, await svc.SaveAsync(body, http.RequestAborted)));
        ctr.MapGet("/document-fields", async (string? documentType, HttpContext http, DocumentGenerationService svc) =>
            Envelope.Ok(http, await svc.FieldReferenceAsync(documentType, http.RequestAborted)));
        // The preview may print personal data: never cached, never kept by the idempotency store (no-store).
        ctr.MapPost("/templates/{id:long}/preview", async (long id, PreviewDocumentRequest body, HttpContext http, DocumentGenerationService svc) =>
        {
            var f = await svc.PreviewAsync(id, body, http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(f.Content, f.ContentType, f.FileName);
        });
        ctr.MapPost("/documents/generate", async (GenerateDocumentRequest body, HttpContext http, DocumentGenerationService svc) =>
        {
            var r = await svc.GenerateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/doc/documents/{r.DocumentId}", r);
        }).RequireIdempotencyKey();
        ctr.MapGet("/documents", async (string? documentType, long? recordId, HttpContext http, DocumentGenerationService svc) =>
            Envelope.Ok(http, await svc.ListAsync(documentType, recordId, http.RequestAborted)));

        // ADR-127: settled (Đã tất toán – from M12), sort, signed/expected date range; all optional, the default list is unchanged.
        ctr.MapGet("/contracts", async (long? transactionId, long? projectId, string? status, string? q, int? page, int? pageSize, bool? settled,
                string? sort, DateOnly? dateFrom, DateOnly? dateTo, HttpContext http, ContractService svc, ContractOverviewService overview) =>
            Envelope.Ok(http, await svc.ListAsync(new ContractListQuery(transactionId, projectId, status, page ?? 1, pageSize ?? 50,
                CustomFieldFilterParser.Parse(http.Request.Query.Select(kv => new KeyValuePair<string, string?>(kv.Key, kv.Value.ToString()))), q,
                settled == true ? await overview.SettledIdsAsync(projectId, http.RequestAborted) : null, sort, dateFrom, dateTo),
                http.RequestAborted)));
        ctr.MapGet("/contracts/summary", async (long? projectId, HttpContext http, ContractOverviewService svc) =>
            Envelope.Ok(http, await svc.SummaryAsync(projectId, http.RequestAborted)));
        ctr.MapGet("/contracts/progress", async (string? ids, HttpContext http, ContractOverviewService svc) =>
            Envelope.Ok(http, await svc.ProgressAsync((ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().ToList(), http.RequestAborted)));
        ctr.MapGet("/contracts/{id:long}", async (long id, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        ctr.MapPost("/contracts", async (ContractCreateRequest body, HttpContext http, ContractService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ctr/contracts/{r.Id}", r);
        }).RequireIdempotencyKey().RequiresModuleEnabled("contract");
        ctr.MapPost("/contracts/{id:long}/versions", async (long id, ContractVersionRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.NewVersionAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/checks/run", async (long id, ContractRunChecksRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.RunChecksAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/legal-review", async (long id, ContractLegalReviewRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.LegalReviewAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/record-signed", async (long id, ContractRecordSignedRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.RecordSignedAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/verify-signed", async (long id, ContractActionRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.VerifySignedAsync(id, body, http.RequestAborted)));
        ctr.MapPost("/contracts/{id:long}/cancel", async (long id, ContractActionRequest body, HttpContext http, ContractService svc) =>
            Envelope.Ok(http, await svc.CancelAsync(id, body, http.RequestAborted)));

        // ADR-090: payment method change after the quotation was accepted (approval through the workflow inbox, PAYMENT_METHOD_CHANGE).
        ctr.MapGet("/payment-method-changes", async (long? transactionId, HttpContext http, PaymentMethodChangeService svc) =>
            Envelope.Ok(http, await svc.ListAsync(transactionId, http.RequestAborted)));
        ctr.MapGet("/payment-method-changes/{id:long}", async (long id, HttpContext http, PaymentMethodChangeService svc) =>
            Envelope.Ok(http, await svc.GetAsync(id, http.RequestAborted)));
        // Nothing is stored: the recomputation and the before / after comparison.
        ctr.MapPost("/payment-method-changes/preview", async (PaymentMethodChangePreviewRequest body, HttpContext http, PaymentMethodChangeService svc) =>
            Envelope.Ok(http, await svc.PreviewAsync(body, http.RequestAborted)));
        ctr.MapPost("/payment-method-changes", async (PaymentMethodChangeCreateRequest body, HttpContext http, PaymentMethodChangeService svc) =>
        {
            var r = await svc.CreateAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/ctr/payment-method-changes/{r.Id}", r);
        }).RequireIdempotencyKey();
        ctr.MapPost("/payment-method-changes/{id:long}/withdraw", async (long id, PaymentMethodChangeActionRequest body, HttpContext http,
                PaymentMethodChangeService svc) =>
            Envelope.Ok(http, await svc.WithdrawAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        // ADR-092 (BQ-192): the approved amendment after signing applies from the signing date recorded here.
        ctr.MapPost("/payment-method-changes/{id:long}/sign", async (long id, PaymentMethodChangeSignRequest body, HttpContext http,
                PaymentMethodChangeService svc) =>
            Envelope.Ok(http, await svc.SignAsync(id, body, http.RequestAborted))).RequireIdempotencyKey();
        // ADR-094 (BQ-200 / BQ-201): what signing on that date would apply – installments overdue at once, schedule split again. Nothing written.
        ctr.MapPost("/payment-method-changes/{id:long}/sign-preview", async (long id, PaymentMethodChangeSignRequest body, HttpContext http,
                PaymentMethodChangeService svc) =>
            Envelope.Ok(http, await svc.SignPreviewAsync(id, body, http.RequestAborted)));
    }
}
