using LandBase.Modules.Crm;
using LandBase.Modules.Legal;
using LandBase.Modules.Project;
using LandBase.Modules.Property;
using LandBase.Modules.Collection;
using LandBase.Modules.Contract;
using LandBase.Modules.Agency;
using LandBase.Modules.Marketing;
using LandBase.Modules.CustomerService;
using LandBase.Modules.Accounting;
using LandBase.Modules.Procurement;
using LandBase.Modules.Budget;
using LandBase.Modules.Asset;
using LandBase.Modules.Hr;
using LandBase.Modules.Construction;
using LandBase.Modules.Land;
using LandBase.Modules.Handover;
using LandBase.Modules.Reporting;
using LandBase.Modules.Sales;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI;
using LandBase.Platform.Authorization;
using LandBase.Platform.Formulas;
using LandBase.Platform.Rules;

namespace LandBase.Api;

/// <summary>
/// Composition root of the modules (01-ARCHITECTURE §3.1). Each business module adds its own registration (rule definitions, permissions,
/// event handlers) here as it is implemented.
/// </summary>
internal static class LandBaseModules
{
    public static IModuleRegistry Build()
    {
        var registry = new ModuleRegistry();
        PlatformModule.Register(registry);
        ProjectModule.Register(registry);
        LegalModule.Register(registry);
        PropertyModule.Register(registry);
        CrmModule.Register(registry);
        SalesModule.Register(registry);
        CollectionModule.Register(registry);
        ContractModule.Register(registry);
        HandoverModule.Register(registry);
        AgencyModule.Register(registry);
        MarketingModule.Register(registry);
        CustomerServiceModule.Register(registry);
        AccountingModule.Register(registry);
        ProcurementModule.Register(registry);
        BudgetModule.Register(registry);
        AssetModule.Register(registry);
        HrModule.Register(registry);
        ConstructionModule.Register(registry);
        LandModule.Register(registry);
        ReportingModule.Register(registry);
        return registry;
    }
}

internal static class PlatformModule
{
    public static void Register(IModuleRegistry registry)
    {
        foreach (var p in PlatformPermissions.All()) registry.AddPermission(p);

        // Workflow document types of the platform (03 §4). Tenants configure who approves; the approve permission is fixed here.
        registry.AddWorkflowDocumentType(new WorkflowDocumentType(BusinessRuleWorkflow.DocumentType, "Phiên bản quy tắc nghiệp vụ", "PL",
            PlatformPermissions.RuleApprove, BusinessRuleWorkflow.Categories,
            SelfApprovalForbidden: true));   // ADR-129: administration (tax / accounting / legal rules), never self-approved
        registry.AddWorkflowDocumentType(RoleAssignmentWorkflowHandler.Registration);
        registry.AddWorkflowDocumentType(DataPolicyWorkflowHandler.Registration);
        // ADR-092: formula versions are confirmed directly (no workflow document type FORMULA_VERSION any more).

        // Business Rule Engine (LD-060, ADR-123): the catalogue of extension points (each registers its rule definition BRE.<point>).
        if (registry is IExtensionPointRegistry points) LandBase.Platform.Rules.Engine.ExtensionPointCatalog.Register(points);

        // Rule definitions of the platform itself. Values must be configured per tenant and approved (no default, ADR-005).
        registry.AddRuleDefinition(new BusinessRuleDefinition(
            RuleCode: "PRICE_ROUNDING", Category: "ACCOUNTING", Name: "Quy tắc làm tròn tiền",
            Description: "Số chữ số thập phân, cách làm tròn và cấp làm tròn (từng dòng / tổng) khi tính giá, thuế, phân bổ (02 §2.1). " +
                         "Do kế toán trưởng phê duyệt; chưa cấu hình thì không tính giá.",
            ValueSchemaJson: """{"type":"object","required":["currency","decimals","mode","level"],"properties":{"currency":{"const":"VND"},"decimals":{"type":"integer","minimum":0,"maximum":4},"mode":{"enum":["AWAY_FROM_ZERO","TO_EVEN","DOWN","UP"]},"level":{"enum":["LINE","TOTAL"]}}}""",
            AllowedScopes: "LEGAL_ENTITY", OwnerModule: "PL"));
    }
}
