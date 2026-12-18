using LandBase.Modules.Hr;

namespace LandBase.Api;

/// <summary>/api/v1/hr – organisation chart: departments, positions, employee profiles (ADR-074).</summary>
internal static class HrEndpoints
{
    public static void Map(WebApplication app)
    {
        var hr = app.MapGroup("/api/v1/hr");

        hr.MapGet("/departments", async (long? legalEntityId, HttpContext http, OrgService svc) =>
            Envelope.Ok(http, await svc.ListDepartmentsAsync(legalEntityId, http.RequestAborted)));
        hr.MapGet("/departments/{id:long}", async (long id, HttpContext http, OrgService svc) => Envelope.Ok(http, await svc.GetDepartmentAsync(id, http.RequestAborted)));
        hr.MapPost("/departments", async (DepartmentInput body, HttpContext http, OrgService svc) =>
        {
            var r = await svc.CreateDepartmentAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hr/departments/{r.Id}", r);
        });
        hr.MapPut("/departments/{id:long}", async (long id, DepartmentInput body, HttpContext http, OrgService svc) =>
            Envelope.Ok(http, await svc.UpdateDepartmentAsync(id, body, http.RequestAborted)));

        hr.MapGet("/positions", async (HttpContext http, OrgService svc) => Envelope.Ok(http, await svc.ListPositionsAsync(http.RequestAborted)));
        hr.MapPost("/positions", async (PositionInput body, HttpContext http, OrgService svc) =>
        {
            var r = await svc.CreatePositionAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hr/positions/{r.Id}", r);
        });
        hr.MapPut("/positions/{id:long}", async (long id, PositionInput body, HttpContext http, OrgService svc) =>
            Envelope.Ok(http, await svc.UpdatePositionAsync(id, body, http.RequestAborted)));

        hr.MapGet("/employees", async (long? departmentId, string? status, long? managerUserId, string? q, int? page, int? pageSize, HttpContext http, OrgService svc) =>
            Envelope.Ok(http, await svc.ListEmployeesAsync(departmentId, status, managerUserId, q, page ?? 1, pageSize ?? 50, http.RequestAborted)));
        hr.MapGet("/employees/{id:long}", async (long id, HttpContext http, OrgService svc) => Envelope.Ok(http, await svc.GetEmployeeAsync(id, http.RequestAborted)));
        hr.MapPost("/employees", async (EmployeeInput body, HttpContext http, OrgService svc) =>
        {
            var r = await svc.CreateEmployeeAsync(body, http.RequestAborted);
            return Envelope.Created(http, $"/api/v1/hr/employees/{r.Id}", r);
        });
        hr.MapPut("/employees/{id:long}", async (long id, EmployeeInput body, HttpContext http, OrgService svc) =>
            Envelope.Ok(http, await svc.UpdateEmployeeAsync(id, body, http.RequestAborted)));
    }
}
