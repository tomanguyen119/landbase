using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LandBase.ArchitectureTests;

/// <summary>Structural rules of 01-ARCHITECTURE §3 checked on every build.</summary>
public sealed class DependencyRulesTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LandBase.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LandBase.sln not found");
    }

    private static IEnumerable<(string Project, string Reference)> References() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories)
            .SelectMany(p => XDocument.Load(p).Descendants("ProjectReference")
                .Select(r => (Path.GetFileNameWithoutExtension(p), Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/')))));

    [Fact]
    public void SharedKernel_and_Abstractions_have_no_infrastructure_dependency()
    {
        foreach (var asm in new[] { "LandBase.SharedKernel", "LandBase.Platform.Abstractions" })
        {
            var refs = Assembly.Load(asm).GetReferencedAssemblies().Select(a => a.Name!).ToList();
            Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.Data.SqlClient") || r == "Dapper" || r.StartsWith("Microsoft.AspNetCore"));
        }
    }

    [Fact]
    public void Only_hosts_may_reference_hosts_and_platform_never_references_modules()
    {
        foreach (var (project, reference) in References())
        {
            if (reference.StartsWith("LandBase.Api") || reference.StartsWith("LandBase.Migrator") || reference.StartsWith("LandBase.Worker"))
                Assert.Fail($"{project} must not reference host {reference}");
            if (project.StartsWith("LandBase.Platform") || project == "LandBase.SharedKernel")
                Assert.True(reference.StartsWith("LandBase.Platform") || reference == "LandBase.SharedKernel",
                    $"{project} must not reference business module {reference}");
        }
    }

    [Fact]
    public void A_module_references_another_module_only_through_its_Contracts()
    {
        foreach (var (project, reference) in References())
        {
            if (!project.StartsWith("LandBase.Modules.") || !reference.StartsWith("LandBase.Modules.")) continue;
            var own = project.Split('.')[2];
            var other = reference.Split('.')[2];
            if (own != other) Assert.EndsWith(".Contracts", reference);
        }
    }

    [Fact]
    public void No_secret_is_committed_in_configuration_files()
    {
        var pattern = new Regex(@"(Password|Pwd|ApiKey|Secret)[""']?[ \t]*[=:][ \t]*[""']?[^""'\s;{}$<]{4,}", RegexOptions.IgnoreCase);
        var files = Directory.EnumerateFiles(Root, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}") && !f.Contains("node_modules")
                        // UI translations, not configuration: English labels such as "changePassword": "Change password" match the pattern
                        && !f.Contains(Path.Combine("web", "src", "platform", "i18n")))
            .Where(f => f.EndsWith(".json") || f.EndsWith(".yml") || f.EndsWith(".yaml") || f.EndsWith(".env") || f.EndsWith(".config"));
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            Assert.False(pattern.IsMatch(text), $"Possible secret in {Path.GetRelativePath(Root, f)}");
        }
    }

    [Fact]
    public void Rls_exempt_identity_tables_are_queried_only_by_Platform_Identity()
    {
        // 05 §10 (3): core.AppUser and core.UserSession have no row-level security, so a missing tenant filter elsewhere would leak.
        var offenders = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}LandBase.Platform.Identity{Path.DirectorySeparatorChar}"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"(FROM|JOIN|UPDATE|INTO)\s+core\.(AppUser|UserSession)\b", RegexOptions.IgnoreCase))
            .Select(f => Path.GetRelativePath(Root, f)).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Rls_exempt_share_links_are_queried_only_by_Platform_Documents()
    {
        // ADR-070: doc.ShareLink is looked up by token hash before the tenant is known (no RLS); only Platform.Documents may touch it.
        var offenders = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}LandBase.Platform.Documents{Path.DirectorySeparatorChar}"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"(FROM|JOIN|UPDATE|INTO)\s+doc\.ShareLink\b", RegexOptions.IgnoreCase))
            .Select(f => Path.GetRelativePath(Root, f)).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void A_module_queries_only_its_own_schema()
    {
        // 01 §3.1: a module's SQL stays in its schema; other modules are reached through their Contracts. Platform tables (core, doc, wf…) are
        // reached through platform services as well.
        var own = new Dictionary<string, string[]> { ["Project"] = ["prj"], ["Property"] = ["prop"], ["Legal"] = ["lgl"], ["Crm"] = ["crm"], ["Sales"] = ["sal"],
            ["Collection"] = ["col", "pay"], ["Contract"] = ["ctr"], ["Handover"] = ["hdo"], ["Agency"] = ["agy"], ["Marketing"] = ["mkt"], ["Accounting"] = ["gl", "fin"], ["Procurement"] = ["pur"], ["Budget"] = ["bud"], ["Asset"] = ["ast"], ["Hr"] = ["hr"], ["Construction"] = ["ops"], ["Land"] = ["land", "ivm"], ["CustomerService"] = ["cs"], ["Reporting"] = ["rpt"] };
        var modules = Path.Combine(Root, "src", "Modules");
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(modules, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            var module = Path.GetRelativePath(modules, file).Split(Path.DirectorySeparatorChar)[0];
            var allowed = own.TryGetValue(module, out var schemas) ? schemas : [];
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\b(?:FROM|JOIN|UPDATE|INTO|EXEC|DELETE)\s+([a-z]+)\.[A-Za-z_]+", RegexOptions.IgnoreCase))
                if (!allowed.Contains(m.Groups[1].Value))
                    offenders.Add($"{Path.GetRelativePath(Root, file)}: {m.Value}");
        }
        Assert.Empty(offenders);
    }

    [Fact]
    public void Only_the_legal_module_moves_the_sales_gate()
    {
        // 02 §4: the sales gate changes only by an approved M05 decision. M04 implements the writer; any other module using it is a bypass.
        var modules = Path.Combine(Root, "src", "Modules");
        var offenders = Directory.EnumerateFiles(modules, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains("ISubdivisionSalesGateWriter"))
            .Select(f => Path.GetRelativePath(modules, f).Split(Path.DirectorySeparatorChar)[0])
            .Where(m => m is not ("Legal" or "Project"))
            .ToList();
        Assert.Empty(offenders);
        var hosts = Directory.EnumerateFiles(Path.Combine(Root, "src", "Hosts"), "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("ISubdivisionSalesGateWriter")).ToList();
        Assert.Empty(hosts);
    }

    [Fact]
    public void The_api_never_runs_migrations()
    {
        var program = File.ReadAllText(Path.Combine(Root, "src", "Hosts", "LandBase.Api", "Program.cs"));
        Assert.DoesNotContain(".RunAsync(", program);
    }
}
