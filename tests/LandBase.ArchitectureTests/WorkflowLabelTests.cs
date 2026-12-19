using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using LandBase.Platform.Abstractions;

namespace LandBase.ArchitectureTests;

/// <summary>
/// ADR-103: every workflow document type a module handles has a Vietnamese label in the approval inbox (web vi.json approval.documentTypes).
/// The document type of a handler is read without its dependencies (the property returns a constant).
/// </summary>
public sealed class WorkflowLabelTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LandBase.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LandBase.sln not found");
    }

    public static IReadOnlyList<string> HandledDocumentTypes()
    {
        var types = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "LandBase.*.dll"))
        {
            Assembly asm;
            try { asm = Assembly.Load(AssemblyName.GetAssemblyName(file)); }
            catch (BadImageFormatException) { continue; }
            Type?[] all;
            try { all = asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { all = e.Types; }
            foreach (var t in all)
            {
                if (t is null || t.IsAbstract || t.IsInterface || !typeof(IWorkflowDocumentHandler).IsAssignableFrom(t)) continue;
                var handler = (IWorkflowDocumentHandler)RuntimeHelpers.GetUninitializedObject(t);
                types.Add(handler.DocumentType);
            }
        }
        return types.ToList();
    }

    [Fact]
    public void Every_workflow_document_type_has_a_Vietnamese_label_in_the_approval_inbox()
    {
        var handled = HandledDocumentTypes();
        Assert.True(handled.Count >= 20, $"Only {handled.Count} handlers found – the scan is broken.");
        using var vi = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "web", "src", "platform", "i18n", "vi.json")));
        var labels = vi.RootElement.GetProperty("approval").GetProperty("documentTypes");
        var missing = handled.Where(code => !labels.TryGetProperty(code, out var l) || string.IsNullOrWhiteSpace(l.GetString())).ToList();
        Assert.True(missing.Count == 0, "approval.documentTypes in web/src/platform/i18n/vi.json lacks: " + string.Join(", ", missing));
    }
}
