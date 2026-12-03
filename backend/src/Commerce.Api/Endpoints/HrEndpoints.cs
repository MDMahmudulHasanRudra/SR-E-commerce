using Commerce.Domain.Hr;
using Commerce.Infrastructure.Services;

namespace Commerce.Api.Endpoints;

public sealed record GenerateSalariesRequest(string Period);

public static class HrEndpoints
{
    public static void MapHrEndpoints(this IEndpointRouteBuilder app)
    {
        // ---- Employees (spec §17) ----
        var employees = app.MapGroup("/api/v1/employees").WithTags("Employees");
        employees.MapGet("", async (string? search, bool? activeOnly, HrService service,
            CancellationToken ct) =>
            Results.Ok(await service.ListEmployeesAsync(search, activeOnly, ct)))
            .RequireAuthorization("Member");
        employees.MapGet("/{id:guid}", async (Guid id, HrService service, CancellationToken ct) =>
            Results.Ok(await service.GetEmployeeAsync(id, ct))).RequireAuthorization("Member");
        employees.MapGet("/{id:guid}/ledger", async (Guid id, HrService service, CancellationToken ct) =>
            Results.Ok(await service.GetEmployeeLedgerAsync(id, ct))).RequireAuthorization("Member");
        employees.MapPost("", async (EmployeeInput input, HrService service, CancellationToken ct) =>
        {
            var employee = await service.CreateEmployeeAsync(input, ct);
            return Results.Created($"/api/v1/employees/{employee.Id}", employee);
        }).RequireAuthorization("Manager");
        employees.MapPut("/{id:guid}", async (Guid id, EmployeeInput input, HrService service,
            CancellationToken ct) =>
            Results.Ok(await service.UpdateEmployeeAsync(id, input, ct))).RequireAuthorization("Manager");
        employees.MapDelete("/{id:guid}", async (Guid id, HrService service, CancellationToken ct) =>
        {
            await service.DeleteEmployeeAsync(id, ct);
            return Results.NoContent();
        }).RequireAuthorization("Manager");

        // ---- Salaries ----
        var salaries = app.MapGroup("/api/v1/salaries").WithTags("Salaries");
        salaries.MapGet("", async (Guid? employeeId, SalaryStatus? status, string? period,
            HrService service, CancellationToken ct) =>
            Results.Ok(await service.ListSalariesAsync(employeeId, status, period, ct)))
            .RequireAuthorization("Member");
        salaries.MapPost("", async (SalaryInput input, HrService service, CancellationToken ct) =>
        {
            var row = await service.CreateSalaryAsync(input, ct);
            return Results.Created($"/api/v1/salaries/{row.Id}", row);
        }).RequireAuthorization("Manager");
        salaries.MapPost("/generate", async (GenerateSalariesRequest input, HrService service,
            CancellationToken ct) =>
            Results.Ok(await service.GenerateSalariesAsync(input.Period, ct)))
            .RequireAuthorization("Manager");
        salaries.MapPost("/{id:guid}/pay", async (Guid id, SalaryPayInput input, HrService service,
            CancellationToken ct) =>
            Results.Ok(await service.PaySalaryAsync(id, input, ct))).RequireAuthorization("Manager");
        salaries.MapDelete("/{id:guid}", async (Guid id, HrService service, CancellationToken ct) =>
        {
            await service.CancelSalaryAsync(id, ct);
            return Results.NoContent();
        }).RequireAuthorization("Manager");
    }
}
