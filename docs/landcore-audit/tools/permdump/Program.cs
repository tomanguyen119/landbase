using System.Text.Json;
using LandBase.Platform.Abstractions;
var t = typeof(LandBase.Platform.Abstractions.ModuleRegistry);
var api = AppDomain.CurrentDomain.Load("LandBase.Api");
var reg = (IModuleRegistry)api.GetType("LandBase.Api.LandBaseModules")!.GetMethod("Build")!.Invoke(null, null)!;
var o = new {
  permissions = reg.Permissions.Select(p => new { p.Code, p.ModuleCode, p.Description, Risk = p.Risk.ToString(), p.RequiresStepUp, p.HumanOnly, p.AllowedUserTypes }).OrderBy(p => p.Code),
  docTypes = reg.WorkflowDocumentTypes.Select(d => new { d.Code, d.Name, d.ModuleCode, d.ApprovePermission, d.Variants }).OrderBy(d => d.Code),
};
File.WriteAllText(args[0], JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
