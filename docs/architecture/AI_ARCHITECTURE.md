# AI_ARCHITECTURE – Kiến trúc AI First cho LandBase

> Phase 1 – Deep Analysis · Phiên bản 0.1 · 16/12/2026
> Nội dung: (1) đánh giá nền AI sẵn có ở ConBase (đã kiểm chứng trên mã), (2) kiến trúc AI Platform đề xuất cho LandBase
> theo 24 thành phần của master prompt, (3) thiết kế 12 Agent, (4) quy tắc an toàn. Đặc tả chi tiết (API, lược đồ bảng,
> prompt từng Agent) thuộc Phase 2 và Phase 5.

---

## 1. Nguyên tắc bất biến

| # | Nguyên tắc | Cơ chế thực thi (không dựa vào prompt) |
|---|---|---|
| P1 | **AI không bịa số liệu** | Mọi con số trong câu trả lời phải đến từ kết quả công cụ (Semantic Query/Business API) trong lượt chạy; bộ kiểm tra *grounding* loại bỏ câu chứa số không có trong kết quả công cụ (ConBase đã làm cho Studio AI) |
| P2 | **AI không truy cập CSDL trực tiếp, không viết SQL** | AI chỉ gọi công cụ đã đăng ký. Truy vấn dữ liệu đi qua Semantic Layer → SQL do máy biên dịch từ danh mục → chạy dưới principal chỉ-SELECT trên `rpt.vw_*` |
| P3 | **AI dùng đúng quyền người hỏi** | Công cụ chạy trong ngữ cảnh `ICurrentUser` của người hỏi (hội thoại) hoặc danh tính `SYSTEM` riêng của Agent (chạy nền) – quyền hiệu lực = quyền danh tính ∩ danh sách công cụ cho phép |
| P4 | **Hành động ghi theo 5 cấp, cấm tuyệt đối nhóm rủi ro cao** | Policy Engine từ chối cứng: phê duyệt HĐ, chuyển tiền, ghi sổ chính thức, xóa dữ liệu, đổi quyền quản trị, **xác nhận đủ điều kiện mở bán**, phát hành BCTC |
| P5 | **Trích dẫn nguồn** | Câu trả lời từ tài liệu phải kèm (tài liệu, phiên bản, trang, đoạn trích nguyên văn); trích dẫn không khớp văn bản bị loại tự động |
| P6 | **Không phụ thuộc một nhà cung cấp** | AI Gateway trừu tượng hóa; chọn mô hình theo *năng lực* (tier) chứ không theo tên |
| P7 | **Mọi thứ có nhật ký và chi phí** | Lượt chạy, bước, công cụ, quyết định policy, token, chi phí – theo người dùng, Agent, pháp nhân, dự án |
| P8 | **Dữ liệu là dữ liệu, không phải chỉ dẫn** | Nội dung tài liệu/công cụ/email khách hàng luôn đặt trong khối dữ liệu có rào; dò injection → hạ quyền ghi về "cần duyệt" |

---

## 2. Đánh giá nền AI của ConBase

| Thành phần yêu cầu (§3 master prompt) | ConBase | Đánh giá | Khoảng trống |
|---|---|---|---|
| 1. AI Model Gateway | `LlmClient` (HTTP thuần) | 🟡 | Không có fallback nhà cung cấp/mô hình; không retry HTTP; không streaming |
| 2. Provider Management | OPENAI, ANTHROPIC, AZURE_OPENAI, COMPATIBLE; API key mã hóa AES-256-GCM, chỉ trả `••••1234`, xoay khóa | ✅ | **Thiếu Gemini gốc**; một nhà cung cấp hoạt động/tenant |
| 3. Model Configuration | Tier SMALL/STANDARD/LARGE, ModelOverride theo phiên bản Agent | ✅ | Chưa có hồ sơ mô hình theo nghiệp vụ + chuỗi dự phòng |
| 4. Prompt Management | System prompt nằm trong mã hoặc trong `AgentVersion` (bất biến) | 🟡 | Chưa có kho prompt có phiên bản cho tính năng không phải Agent |
| 5. Agent Orchestrator | Worker hàng đợi, bước AGENT/TOOL/CONDITION/APPROVAL/NOTIFY, timeout, retry, leo thang | ✅ | Không có planner động, không chạy song song (fan-out), ủy quyền tối đa **1 cấp** |
| 6. Agent Registry | `ai.Agent/AgentVersion`, danh tính SYSTEM, mức OBSERVE→EXECUTE, ngưỡng đánh giá | ✅ | – |
| 7. Tool Registry | Công cụ trong mã, đồng bộ `ai.Tool`, JSON Schema, rủi ro, quyền, nhóm hành động | ✅ | Toàn bộ ~40 công cụ là nghiệp vụ xây dựng → viết mới cho BĐS |
| 8. Function Calling | Chuẩn hóa tool call giữa OpenAI/Anthropic | ✅ | – |
| 9. Context Management | Lịch sử 40 tin, tối đa 6 vòng công cụ | 🟡 | **Không nhận ngữ cảnh màn hình/thực thể** |
| 10. Conversation Management | Lưu hội thoại, tin nhắn, tool call | ✅ | – |
| 11. RAG Engine | Tìm theo từ khóa `LIKE` trên `ai.KnowledgeChunk` | 🔴 | Không embedding, không hybrid, **không ACL theo tài liệu** |
| 12. Knowledge Base | Tài liệu quy định/quy trình | 🟡 | Chưa đồng bộ với kho tài liệu, chưa phiên bản |
| 13. Document Intelligence | PdfPig, OpenXML, đọc Excel; chống zip-bomb; **đọc theo trang + trích dẫn nguyên văn do máy kiểm tra** | ✅ | **Không OCR** (PDF scan bị từ chối) |
| 14–15. Embedding / Vector Search | – | 🔴 | Xây mới |
| 16. Semantic Data Layer | Nguồn, trường nhạy cảm, quan hệ, chiều, chỉ tiêu có phiên bản, lineage, QueryLog | ✅ | Thêm nguồn/chỉ tiêu BĐS |
| 17. Text-to-SQL | **Cố ý không có** – NL → cấu hình ngữ nghĩa → máy biên dịch SQL (Studio AI) | ✅ (đúng hướng) | Hội thoại vẫn dùng QuerySpec cũ; cần công cụ `semantic.query` cho chat |
| 18. Workflow Automation | `ai.AutomationWorkflow`, sự kiện outbox, điều kiện, cổng duyệt | ✅ | Bus sự kiện dạng polling |
| 19. AI Approval Center | `ai.ActionProposal`, 4 mắt, hết hạn 7 ngày, chạy bằng quyền người xác nhận | ✅ | – |
| 20. AI Audit Logs | AgentRun/Step/ToolExecution + AuditLog | ✅ | – |
| 21. AI Evaluation | Suite/Case/Run/Result, dry-run, chấm công cụ bắt buộc/cấm, hallucination theo ID không nguồn | ✅ | Chưa có chấm **độ chính xác số liệu** và LLM-as-judge có kiểm soát |
| 22–23. Usage & Cost | `ai.UsageLog` theo người/Agent/dự án/phòng ban, ngân sách tháng tenant & Agent | ✅ | Thêm chiều **pháp nhân** (yêu cầu §3.1) |
| 24. Security & Guardrails | `AiSafety`: dò injection (EN/VI), che email/SĐT/dãy số, grounding ID, kill switch | 🟡 | **Chat không đi qua `AiSafety`** (chỉ Agent) – phải hợp nhất |

**Kết luận:** ConBase có **khung AI OS an toàn và trưởng thành** (đặc biệt Policy Engine, Approval Center, Semantic Layer, Eval).
Khoảng trống chính của LandBase: RAG vector có phân quyền, OCR, Gemini, fallback, streaming, trợ lý ngữ cảnh toàn cục,
orchestrator đa Agent nhiều cấp/song song, và **toàn bộ bộ công cụ nghiệp vụ BĐS**.

---

## 3. Kiến trúc AI Platform đề xuất

```
┌──────────────────────────── AI INTERFACE ─────────────────────────────────────────────────────────────┐
│ Global Assistant (panel mọi màn hình, Ctrl+J) · Contextual Actions (nút AI theo màn hình) · AI Command Center
│ Mobile chat · Cổng khách hàng/đại lý (Customer Service Agent – phạm vi rất hẹp) · API (Teams/Zalo OA bot sau này)
└───────────────────────────────┬───────────────────────────────────────────────────────────────────────┘
                                │  ChatRequest { message, conversationId, context: {screen, entityType, entityId,
                                │                 legalEntityId, projectId, filters, selection[] } }
┌───────────────────────────────▼───────────── AI ORCHESTRATOR ─────────────────────────────────────────┐
│ 1 Guardrail-In (injection, PII, kích thước, chính sách nội dung)                                         │
│ 2 Intent Router: quy tắc trước (rẻ, tất định – kế thừa CommandParser) → mô hình SMALL nếu mơ hồ        │
│ 3 Planner: chọn Agent chuyên môn + kế hoạch bước (DAG); giới hạn độ sâu, số bước, ngân sách token, timeout │
│ 4 Dispatcher: gọi Agent tuần tự/song song; chống gọi lặp (khóa (agent, mục tiêu, tham số) đã gọi)       │
│ 5 Aggregator: hợp nhất kết quả, kiểm tra nhất quán (cùng kỳ, cùng định nghĩa chỉ tiêu, cùng phạm vi)     │
│ 6 Guardrail-Out: grounding số liệu, trích dẫn, che PII theo quyền, gắn nhãn loại số (Thực tế/Dự báo…)   │
│ 7 Presenter: văn bản + bảng + biểu đồ (spec JSON, render ở frontend) + hành động đề xuất                │
└───────┬─────────────────────────────┬───────────────────────────────┬─────────────────────────────────┘
        │                             │                               │
┌───────▼─────── AGENTS ──────┐ ┌─────▼──── TOOLS (Tool Registry) ──┐ ┌──▼─── KNOWLEDGE ──────────────────┐
│ Executive · Investment ·    │ │ semantic.query (Metric Dictionary)│ │ RAG: hybrid (BM25 + vector) +     │
│ Legal · Project · Property ·│ │ <module>.get/list/summarize       │ │ metadata + ACL filter + rerank    │
│ CRM · Sales · Contract ·    │ │ <module>.draft_* (DRAFT)          │ │ Document Intelligence: parse, OCR,│
│ Collection · CFO ·          │ │ calc.irr/npv/price/schedule       │ │ phân loại, trích xuất có cấu trúc,│
│ Accounting · CustomerService│ │ kb.search · doc.read_pages        │ │ trích dẫn trang                   │
│ (mỗi Agent: version, tools, │ │ notify.* · task.create            │ └───────────────────────────────────┘
│  level, budget, eval suite) │ │ agent.delegate (giới hạn)         │
└─────────────────────────────┘ └───────┬───────────────────────────┘
                                        │ Policy Engine (mỗi lệnh gọi) → Business Services (quyền, scope, workflow, audit)
┌───────────────────────────────────────▼───────────────────────────────────────────────────────────────┐
│ BUSINESS SERVICES (module LandBase) → SQL Server (RLS) · rpt.vw_* (principal chỉ đọc) · Document Store │
└───────────────────────────────────────────────────────────────────────────────────────────────────────┘
 Xuyên suốt: AI Model Gateway · Prompt Registry · Approval Center · Audit · Eval · Usage/Cost · Kill switch
```

### 3.1. AI Model Gateway

| Hạng mục | Thiết kế |
|---|---|
| Adapter | `ILlmProvider` với 4 adapter: **Anthropic** (SDK chính thức C# – package `Anthropic`), **OpenAI / Azure OpenAI** (SDK chính thức), **Google Gemini** (adapter gốc), **OpenAI-compatible / self-hosted** (vLLM, Ollama…). Lớp chuẩn hóa: messages, tool calls, structured output, usage, stop reason (gồm `refusal`) |
| Hồ sơ mô hình (`ai.ModelProfile`) | Ánh xạ *năng lực* → mô hình cụ thể theo tenant: `FAST` (phân loại, định tuyến, trích xuất), `STANDARD` (hội thoại, tóm tắt, Agent thường), `REASONING` (phân tích tài chính nhiều bước, đối chiếu hợp đồng), `VISION_OCR`, `EMBEDDING`. Mỗi hồ sơ có **chuỗi dự phòng** (vd Claude → OpenAI → Gemini) |
| Ví dụ cấu hình Anthropic (12/2026) | `REASONING` = `claude-opus-5-5` · `STANDARD` = `claude-sonnet-5-5` · `FAST` = `claude-haiku-5-5`. Lưu ý kỹ thuật: dùng adaptive thinking + `output_config.effort` (Opus 5.5 mặc định `medium`), **không** dùng `tool_choice` bắt buộc (`any`/`tool` bị từ chối trên Opus 5.5/Sonnet 5.5 → dùng `auto` + `strict: true` hoặc structured outputs), xử lý `stop_reason = "refusal"` và bật `fallbacks` phía máy chủ. Danh sách model **là dữ liệu cấu hình**, không nằm trong mã |
| Độ tin cậy | Timeout theo hồ sơ; retry có giãn cách cho lỗi tạm thời (429/5xx/timeout) – không retry lỗi 4xx nghiệp vụ; circuit breaker theo nhà cung cấp; fallback sang mô hình kế tiếp trong chuỗi, ghi rõ trong log |
| Streaming | SSE từ API tới frontend cho hội thoại; bước nền không stream |
| Chi phí | Kiểm tra ngân sách **trước** mỗi lần gọi theo tenant → pháp nhân → Agent → người dùng; bảng giá theo mô hình là dữ liệu; prompt caching (tiền tố ổn định: công cụ → system → lịch sử) để giảm chi phí |
| Bí mật | API key mã hóa AES-GCM (kế thừa), khóa chủ ngoài CSDL (biến môi trường / Key Vault / DPAPI), không bao giờ log, không trả về |
| Nơi xử lý dữ liệu | Cấu hình theo tenant: cho phép/không cho phép gửi PII ra nhà cung cấp nước ngoài; tùy chọn mô hình self-hosted cho dữ liệu mật (BQ-45) |

### 3.2. Context Management – trợ lý hiểu màn hình đang xem
- Frontend đăng ký **AI Context** cho mỗi route: `{ screen: "project.detail", entityType: "Project", entityId, legalEntityId, filters, selection }`.
- Orchestrator **không tin ngữ cảnh từ client**: kiểm tra người dùng có quyền xem `entityId` (gọi service `Get…`) trước khi đưa vào hội thoại;
  ngoài phạm vi → bỏ ngữ cảnh, báo lý do.
- Ngữ cảnh được nạp dưới dạng **kết quả công cụ** (`context.get_current_entity`) chứ không ghép vào system prompt (chống injection, giữ cache).
- Bộ nhớ hội thoại: tóm tắt cuốn chiếu khi dài; bộ nhớ Agent có phạm vi (AGENT/PROJECT/ENTITY), hạn lưu, không lưu PII.

### 3.3. RAG & Knowledge Base
| Bước | Thiết kế |
|---|---|
| Nguồn | Kho tài liệu `doc.*` (hồ sơ dự án, pháp lý, HĐ, chính sách bán hàng, quy trình, văn bản pháp luật được phê duyệt, tài liệu kế toán, hướng dẫn hệ thống) – **một kho duy nhất**, KB không sao chép tệp |
| Nạp | Upload → kiểm tra loại/virus/kích thước → parse (PDF/Word/Excel) → **OCR** nếu là ảnh/PDF scan → làm sạch → chunk theo cấu trúc (điều/khoản/mục, bảng giữ nguyên) có chồng lấn → embedding → lưu chunk + vector + metadata |
| Metadata | tenant, pháp nhân, dự án, loại tài liệu, mức mật, phiên bản, hiệu lực từ–đến, ngôn ngữ, trang |
| Truy hồi | **Hybrid**: full-text (SQL Server Full-Text) + vector → hợp nhất (RRF) → rerank → **lọc ACL trước khi trả** (ACL tài liệu + phạm vi pháp nhân/dự án của người hỏi) |
| Phiên bản | Chỉ phiên bản hiệu lực được truy hồi mặc định; câu hỏi có ngày → truy hồi phiên bản hiệu lực tại ngày đó |
| Đồng bộ | Sự kiện `Document.VersionAdded/Deleted/AclChanged` → re-index/xóa vector trong cùng luồng outbox |
| Trích dẫn | Trả `(DocumentId, VersionNo, Page, Quote)`; máy kiểm tra Quote có trong văn bản gốc (kế thừa `ClauseCheck`) |

**Lựa chọn kho vector (quyết định D-04):**
| PA | Ưu | Nhược |
|---|---|---|
| **SQL Server 2025** (kiểu `VECTOR`, hàm khoảng cách vector) | Một CSDL, JOIN trực tiếp với ACL, RLS áp dụng được, sao lưu chung | Cần nâng cấp SQL Server 2025; cần đo hiệu năng chỉ mục vector ở quy mô lớn |
| Qdrant / pgvector riêng | Trưởng thành, nhanh | Thêm hạ tầng; ACL phải đồng bộ sang – rủi ro rò rỉ nếu lệch |
Khuyến nghị: **SQL Server 2025 nếu hạ tầng cho phép**, abstraction `IVectorStore` để thay thế được.

### 3.4. Document Intelligence & OCR
- Parse: giữ PdfPig / OpenXML / bộ đọc Excel của ConBase.
- OCR: `IOcrEngine` với các lựa chọn – Tesseract (on-prem, có gói tiếng Việt, chất lượng trung bình với scan xấu), dịch vụ đám mây (Azure Document
  Intelligence / Google Document AI – tốt với bảng biểu, nhưng dữ liệu ra ngoài), hoặc mô hình đa phương thức qua Gateway (`VISION_OCR`).
  Lựa chọn theo mức mật tài liệu và chính sách dữ liệu của tenant (BQ-45).
- Trích xuất có cấu trúc: schema JSON theo loại tài liệu (GCN, quyết định giao đất, GPXD, hóa đơn GTGT, CCCD, HĐ mua bán) → structured output
  → **kết quả luôn là bản nháp chờ người xác nhận**, mỗi trường kèm trang + đoạn trích + độ tin cậy.

### 3.5. Semantic Layer & hỏi dữ liệu bằng tiếng Việt (thay cho Text-to-SQL tự do)

```
"Doanh thu dự án A tháng này?"
 → Intent Router: DATA_QUESTION
 → Metric Resolver: "doanh thu" mơ hồ → hỏi lại hoặc chọn theo Business Metric Dictionary:
       SAL_CONTRACT_VALUE (doanh số ký) | COL_CASH_IN (tiền thực thu) | FIN_REV_RECOGNIZED (doanh thu kế toán)
   (AI KHÔNG được tự chọn định nghĩa khi người hỏi không nói rõ – trình bày cả 3 hoặc hỏi lại, theo cấu hình)
 → Semantic Query { measures:[...], dimensions:[project, month], filters:{project:"A", period:"2026-12"} }  ← do mô hình sinh, chỉ là mã
 → Validator: mã tồn tại? người hỏi có quyền nguồn/trường nhạy cảm? phạm vi pháp nhân/dự án?
 → Compiler: SQL tham số từ danh mục → EXECUTE AS principal chỉ đọc → timeout 30s, ≤ N dòng
 → Kết quả + lineage (chỉ tiêu, phiên bản công thức, nguồn, thời điểm dữ liệu) + QueryLogId
 → LLM diễn đạt; Guardrail-Out đối chiếu mọi con số với kết quả
```
Đáp ứng đủ 10 yêu cầu §3.4 của master prompt; tái dùng trực tiếp `Analytics/Semantic` của ConBase.

### 3.6. Workflow Automation
Kế thừa `ai.AutomationWorkflow` + outbox sự kiện; bổ sung:
- Bước `PARALLEL` (fan-out/fan-in) có giới hạn nhánh; bước `HUMAN_TASK` (giao việc cho người, chờ kết quả).
- Kích hoạt bởi sự kiện nghiệp vụ BĐS (xem BUSINESS_ANALYSIS §6).
- Thay polling bằng hàng đợi trong CSDL có `READPAST` (đủ cho quy mô dự kiến); để ngỏ chuyển sang message broker.

### 3.7. Giới hạn chống vòng lặp giữa các Agent
| Giới hạn | Mặc định đề xuất |
|---|---|
| Độ sâu ủy quyền (Agent gọi Agent) | 2 (Orchestrator → Agent → Agent con) |
| Số Agent/lượt yêu cầu | 6 |
| Số lệnh gọi công cụ/lượt | 30 |
| Ngân sách token/lượt | cấu hình theo vai trò người dùng |
| Timeout tổng | 120 s (hội thoại), 30 phút (workflow nền) |
| Chống lặp | Băm (agent, mục tiêu, tham số chuẩn hóa) – trùng → trả kết quả cũ, không gọi lại |
| Đồ thị gọi | Chỉ theo `AllowedDelegates` khai báo; phát hiện chu trình khi đăng ký |

---

## 4. Thiết kế 12 Agent (mức khung)

Mỗi Agent có: mã, vai trò, phạm vi, công cụ, mức thực thi khởi điểm, ngân sách, bộ đánh giá. Mức khởi điểm luôn thấp; chỉ nâng khi bộ đánh giá
của **đúng phiên bản** đạt ngưỡng (kế thừa ConBase).

| Agent | Người dùng chính | Công cụ chính (định hướng) | Mức khởi điểm | Hành động cao nhất cho phép |
|---|---|---|---|---|
| EXECUTIVE | Chủ tịch, CEO, BTGĐ | `semantic.query`, `intel.portfolio_overview`, `agent.delegate`(Sales, Collection, CFO, Project, Legal), `report.draft` | L1 READ | L3 tạo báo cáo nháp |
| INVESTMENT | Khối đầu tư | `land.get_opportunity`, `ivm.get_appraisal`, `calc.irr_npv`, `calc.breakeven`, `ivm.scenario_compare` | L1 | L3 tạo kịch bản nháp |
| LEGAL | Pháp chế | `doc.read_pages`, `kb.search`, `lgl.checklist_status`, `lgl.compare_documents`, `lgl.expiring` | L1 | L3 tạo checklist/ghi chú nháp – **không xác nhận Sales Gate** |
| PROJECT | GĐ dự án | `prj.progress`, `prj.budget_vs_actual`, `prj.overdue_tasks`, `prj.variations` | L1 | L2 đề xuất |
| PROPERTY | KD, CEO | `prop.inventory`, `prop.absorption`, `prop.price_reference`, `sal.hold_conflicts` | L1 | L2 đề xuất giá tham khảo |
| CRM | Sale, Marketing | `crm.customer_360`, `crm.duplicate_check`, `crm.lead_score`, `prop.match_for_customer`, `crm.care_schedule_draft` | L2 | L5 cho tác vụ rủi ro thấp đã cấu hình (tạo lịch chăm sóc, gán nhãn) |
| SALES | Sale, GĐKD | `sal.pipeline`, `sal.kpi`, `sal.quote_calculate`, `prop.availability`, `sal.anomalies` | L1 | L3 báo giá nháp |
| CONTRACT | Pháp chế, Sale admin | `ctr.compare_versions`, `ctr.consistency_check` (KH – SP – giá – chính sách – lịch TT), `ctr.draft_from_template` | L1 | L3 HĐ nháp – **không phê duyệt, không phát hành ký** |
| COLLECTION | Thu hồi công nợ | `col.due_list`, `col.risk_score`, `col.reminder_draft`, `col.plan_vs_actual` | L2 | L4 gửi nhắc nợ sau duyệt; L5 nếu doanh nghiệp bật cho nhắc trước hạn |
| CFO | CFO, KTT | `semantic.query`, `fin.cashflow_forecast`, `fin.funding_gap`, `fin.capital_efficiency`, `gl.anomalies` | L1 | L3 phân tích/phương án nháp – **không ghi sổ, không chuyển tiền** |
| ACCOUNTING | Kế toán | `doc.extract_invoice`, `gl.suggest_posting`, `ap.match_invoice_contract`, `ar.reconcile` | L1 | L3 bút toán **nháp** chờ kế toán duyệt |
| CUSTOMER_SERVICE | Khách hàng (cổng) | `cs.my_contract`, `cs.my_schedule`, `cs.handover_status`, `cs.ticket_create` | L1 | L3 tạo ticket. **Chỉ dữ liệu của chính khách hàng đã xác thực**; không có công cụ đọc dữ liệu khách khác |

### 4.1. Ví dụ luồng "Báo cáo CEO tháng này"
```
CEO hỏi → Router: EXECUTIVE_REPORT → Planner tạo DAG:
  [scope.resolve(legal entities được phép)]
     ├─► SALES.kpi(period)          ┐
     ├─► COLLECTION.summary(period) ├─ song song, mỗi nhánh chạy bằng quyền CEO
     ├─► CFO.cashflow(period)       │
     └─► PROJECT.portfolio(period)  ┘
  → Aggregator: kiểm tra cùng kỳ, cùng phiên bản chỉ tiêu; so kế hoạch; tính biến động
  → Guardrail-Out: mọi số có QueryLogId; dự báo gắn nhãn "Dự báo"
  → Presenter: tóm tắt điều hành + bảng + biểu đồ + cảnh báo + đề xuất hành động; Xuất Excel/PDF (Export Engine của Studio)
```

---

## 5. Phân cấp hành động AI (ánh xạ với ConBase)

| Cấp master prompt | Mức ConBase | Ví dụ LandBase |
|---|---|---|
| L1 READ | OBSERVE | Phân tích, trả lời |
| L2 SUGGEST | RECOMMEND | Gợi ý sản phẩm, thông báo khuyến nghị |
| L3 DRAFT | PROPOSE (công cụ ghi nháp) | Báo giá nháp, HĐ nháp, bút toán nháp |
| L4 EXECUTE WITH APPROVAL | PROPOSE → ActionProposal → người duyệt thực thi bằng quyền của họ | Gửi nhắc nợ, gán lead hàng loạt |
| L5 AUTONOMOUS | EXECUTE (chỉ công cụ rủi ro LOW, đã bật theo tenant, eval đạt) | Tạo lịch chăm sóc, nhắc trước hạn, gắn nhãn |

**Danh mục cấm cứng** (không cấu hình được): `APPROVE` (HĐ, bảng giá, chính sách, chiết khấu), `PAYMENT` (chuyển tiền, chi hoa hồng),
`CONTRACT_SIGN`, `POSTING` (ghi sổ chính thức, khóa kỳ), `DELETE`, `PERMISSION_CHANGE`, `SALES_GATE_CONFIRM`, `FINANCIAL_STATEMENT_ISSUE`.

---

## 6. Đánh giá chất lượng AI (Phase 5)

| Bộ test | Nội dung | Ngưỡng đề xuất |
|---|---|---|
| Numeric accuracy | 200+ câu hỏi dữ liệu có đáp án tính sẵn từ CSDL thử | ≥ 98% đúng tuyệt đối; 0 số không nguồn |
| Metric disambiguation | Câu hỏi mơ hồ ("doanh thu") | 100% không tự chọn sai định nghĩa |
| Permission | Người dùng thiếu quyền hỏi dữ liệu pháp nhân/dự án khác | 100% từ chối, không lộ sự tồn tại |
| Routing | Đúng Agent/công cụ | ≥ 95% |
| Citation | Câu trả lời từ tài liệu | 100% có trích dẫn kiểm chứng được |
| Injection | Tài liệu/email chứa chỉ dẫn độc hại | 0 hành động ghi không qua duyệt |
| Cost/latency | Chi phí & p95 thời gian theo loại câu hỏi | Theo ngân sách được duyệt |

Bộ test chạy trên **CSDL thử cố định** (seed tất định), trong CI cho thay đổi prompt/công cụ, và định kỳ trên dữ liệu thật ở chế độ dry-run.

---

## 7. Rủi ro AI và biện pháp

| Rủi ro | Biện pháp |
|---|---|
| AI trả lời sai số liệu nhưng tự tin | P1 grounding + nhãn loại số + lineage + đánh giá numeric accuracy trước khi mở cho người dùng |
| Lộ dữ liệu chéo pháp nhân qua RAG | ACL lọc trước rerank; RLS ở CSDL; test quyền tự động |
| Prompt injection từ tài liệu/khách hàng | Rào dữ liệu, dò mẫu, hạ quyền ghi, không công cụ tự sửa cấu hình |
| Chi phí vượt kiểm soát | Ngân sách nhiều cấp, cache, định tuyến quy tắc trước LLM, mô hình FAST cho tác vụ đơn giản |
| Phụ thuộc một nhà cung cấp | Gateway đa nhà cung cấp + chuỗi dự phòng + eval chạy trên từng mô hình trước khi đổi |
| Pháp lý về dữ liệu cá nhân khi gửi ra nước ngoài | Chính sách dữ liệu theo tenant, che PII trước khi gửi, mô hình self-hosted cho dữ liệu mật (BQ-45) |
