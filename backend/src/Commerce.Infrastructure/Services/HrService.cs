using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Hr;
using Commerce.Domain.Payments;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record EmployeeInput(string Name, string? Phone, string? Email, string? Designation,
    string? Department, DateTime? JoinedAtUtc, decimal MonthlySalary, bool IsActive, string? Address,
    string? Notes);
public sealed record EmployeeView(Guid Id, string Name, string? Phone, string? Email, string? Designation,
    string? Department, DateTime? JoinedAtUtc, decimal MonthlySalary, bool IsActive, string? Address,
    string? Notes, decimal TotalPaid, decimal TotalAdvance, decimal PendingAmount, DateTime? LastPaidAtUtc);
public sealed record SalaryInput(Guid EmployeeId, SalaryKind Kind, string? Period, decimal Amount, string? Note);
public sealed record SalaryPayInput(string Method, DateTime? PaidAtUtc);
public sealed record SalaryView(Guid Id, Guid EmployeeId, string EmployeeName, SalaryKind Kind,
    string? Period, decimal Amount, SalaryStatus Status, string Method, DateTime? PaidAtUtc,
    string? Note, Guid? ExpenseId);
public sealed record EmployeeLedger(Guid EmployeeId, string Name, string? Designation, decimal MonthlySalary,
    decimal TotalPaid, decimal TotalAdvance, decimal PendingAmount, IReadOnlyList<SalaryView> Lines);

/// <summary>
/// Employees &amp; salary (spec §17). Salary Generate creates Pending monthly rows
/// for active employees; paying one records a real Expense so cash/bank, expense
/// summaries and the P&amp;L all read the same money movement, and the employee
/// ledger shows salary, advance and bonus history per person.
/// </summary>
public sealed class HrService
{
    private static readonly string[] Methods = ["cash", "bank", "card", "mobile"];

    private readonly CommerceDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly AuditService _audit;

    public HrService(CommerceDbContext db, ITenantContext tenant, AuditService audit)
    {
        _db = db;
        _tenant = tenant;
        _audit = audit;
    }

    // ---- Employees ----

    public async Task<IReadOnlyList<EmployeeView>> ListEmployeesAsync(string? search, bool? activeOnly,
        CancellationToken ct = default)
    {
        var query = _db.Employees.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(e => e.Name.ToLower().Contains(term)
                || (e.Phone != null && e.Phone.Contains(term))
                || (e.Designation != null && e.Designation.ToLower().Contains(term)));
        }
        if (activeOnly == true) query = query.Where(e => e.IsActive);

        var employees = await query.OrderBy(e => e.Name).ToListAsync(ct);
        var payments = await _db.SalaryPayments.AsNoTracking().ToListAsync(ct);
        return employees.Select(e =>
        {
            var rows = payments.Where(p => p.EmployeeId == e.Id).ToList();
            var paid = rows.Where(p => p.Status == SalaryStatus.Paid).ToList();
            return new EmployeeView(e.Id, e.Name, e.Phone, e.Email, e.Designation, e.Department,
                e.JoinedAtUtc, e.MonthlySalary, e.IsActive, e.Address, e.Notes,
                Money.Round(paid.Sum(p => p.Amount)),
                Money.Round(paid.Where(p => p.Kind == SalaryKind.Advance).Sum(p => p.Amount)),
                Money.Round(rows.Where(p => p.Status == SalaryStatus.Pending).Sum(p => p.Amount)),
                paid.Count == 0 ? null : paid.Max(p => p.PaidAtUtc));
        }).ToList();
    }

    public async Task<EmployeeView> CreateEmployeeAsync(EmployeeInput input, CancellationToken ct = default)
    {
        var name = input.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException(DomainErrors.Validation, "Employee name is required.");
        if (input.MonthlySalary < 0)
            throw new DomainException(DomainErrors.Validation, "Monthly salary cannot be negative.");

        var employee = new Employee
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            Name = name,
            Phone = input.Phone?.Trim(),
            Email = input.Email?.Trim(),
            Designation = input.Designation?.Trim(),
            Department = input.Department?.Trim(),
            JoinedAtUtc = input.JoinedAtUtc,
            MonthlySalary = Money.Round(input.MonthlySalary),
            IsActive = input.IsActive,
            Address = input.Address?.Trim(),
            Notes = input.Notes?.Trim()
        };
        _db.Employees.Add(employee);
        _audit.Record("employee.created", "Employee", employee.Id.ToString(), employee.Name);
        await _db.SaveChangesAsync(ct);
        return await GetEmployeeAsync(employee.Id, ct);
    }

    public async Task<EmployeeView> UpdateEmployeeAsync(Guid id, EmployeeInput input,
        CancellationToken ct = default)
    {
        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Employee not found.");
        var name = input.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException(DomainErrors.Validation, "Employee name is required.");
        if (input.MonthlySalary < 0)
            throw new DomainException(DomainErrors.Validation, "Monthly salary cannot be negative.");

        employee.Name = name;
        employee.Phone = input.Phone?.Trim();
        employee.Email = input.Email?.Trim();
        employee.Designation = input.Designation?.Trim();
        employee.Department = input.Department?.Trim();
        employee.JoinedAtUtc = input.JoinedAtUtc;
        employee.MonthlySalary = Money.Round(input.MonthlySalary);
        employee.IsActive = input.IsActive;
        employee.Address = input.Address?.Trim();
        employee.Notes = input.Notes?.Trim();
        employee.UpdatedAtUtc = DateTime.UtcNow;
        _audit.Record("employee.updated", "Employee", id.ToString(), employee.Name);
        await _db.SaveChangesAsync(ct);
        return await GetEmployeeAsync(id, ct);
    }

    /// <summary>Removes an employee with no salary history; otherwise deactivates
    /// so past salary rows and the ledger stay intact.</summary>
    public async Task DeleteEmployeeAsync(Guid id, CancellationToken ct = default)
    {
        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Employee not found.");
        if (await _db.SalaryPayments.AnyAsync(p => p.EmployeeId == id, ct))
        {
            employee.IsActive = false;
            employee.UpdatedAtUtc = DateTime.UtcNow;
            _audit.Record("employee.deactivated", "Employee", id.ToString(), employee.Name);
        }
        else
        {
            _db.Employees.Remove(employee);
            _audit.Record("employee.deleted", "Employee", id.ToString(), employee.Name);
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<EmployeeView> GetEmployeeAsync(Guid id, CancellationToken ct = default)
    {
        var employees = await ListEmployeesAsync(null, null, ct);
        return employees.FirstOrDefault(e => e.Id == id)
            ?? throw new DomainException(DomainErrors.NotFound, "Employee not found.");
    }

    public async Task<EmployeeLedger> GetEmployeeLedgerAsync(Guid id, CancellationToken ct = default)
    {
        var employee = await GetEmployeeAsync(id, ct);
        var lines = await ListSalariesAsync(id, null, null, ct);
        return new EmployeeLedger(employee.Id, employee.Name, employee.Designation,
            employee.MonthlySalary, employee.TotalPaid, employee.TotalAdvance,
            employee.PendingAmount, lines);
    }

    // ---- Salaries ----

    public async Task<IReadOnlyList<SalaryView>> ListSalariesAsync(Guid? employeeId, SalaryStatus? status,
        string? period, CancellationToken ct = default)
    {
        var query = _db.SalaryPayments.AsNoTracking().AsQueryable();
        if (employeeId is not null) query = query.Where(p => p.EmployeeId == employeeId);
        if (status is not null) query = query.Where(p => p.Status == status);
        if (!string.IsNullOrWhiteSpace(period)) query = query.Where(p => p.Period == period.Trim());

        var rows = await query.OrderByDescending(p => p.CreatedAtUtc).Take(500).ToListAsync(ct);
        var names = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        return rows.Select(p => new SalaryView(p.Id, p.EmployeeId,
            names.GetValueOrDefault(p.EmployeeId, "Unknown"), p.Kind, p.Period, p.Amount, p.Status,
            p.Method, p.PaidAtUtc, p.Note, p.ExpenseId)).ToList();
    }

    public async Task<SalaryView> CreateSalaryAsync(SalaryInput input, CancellationToken ct = default)
    {
        if (input.Amount <= 0)
            throw new DomainException(DomainErrors.Validation, "Amount must be greater than zero.");
        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == input.EmployeeId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Employee not found.");

        var period = input.Kind == SalaryKind.Salary ? NormalizePeriod(input.Period) : null;
        if (period is not null && await _db.SalaryPayments.AnyAsync(p =>
                p.EmployeeId == input.EmployeeId && p.Period == period
                && p.Kind == SalaryKind.Salary && p.Status != SalaryStatus.Cancelled, ct))
            throw new DomainException(DomainErrors.Conflict,
                $"A salary row for {period} already exists for this employee.");

        var row = new SalaryPayment
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            EmployeeId = employee.Id,
            Kind = input.Kind,
            Period = period,
            Amount = Money.Round(input.Amount),
            Status = SalaryStatus.Pending,
            Note = input.Note?.Trim()
        };
        _db.SalaryPayments.Add(row);
        _audit.Record("salary.created", "SalaryPayment", row.Id.ToString(),
            $"{employee.Name} {row.Kind} {row.Amount:0.00}");
        await _db.SaveChangesAsync(ct);
        return (await ListSalariesAsync(employee.Id, null, null, ct)).First(p => p.Id == row.Id);
    }

    /// <summary>Salary Generate: one Pending salary row per active employee for a
    /// yyyy-MM period, skipping employees who already have that month.</summary>
    public async Task<IReadOnlyList<SalaryView>> GenerateSalariesAsync(string period,
        CancellationToken ct = default)
    {
        var normalized = NormalizePeriod(period)
            ?? throw new DomainException(DomainErrors.Validation, "A payroll period (yyyy-MM) is required.");
        var employees = await _db.Employees.Where(e => e.IsActive && e.MonthlySalary > 0).ToListAsync(ct);
        var existing = await _db.SalaryPayments
            .Where(p => p.Period == normalized && p.Kind == SalaryKind.Salary
                && p.Status != SalaryStatus.Cancelled)
            .Select(p => p.EmployeeId).ToListAsync(ct);

        var created = new List<SalaryPayment>();
        foreach (var employee in employees.Where(e => !existing.Contains(e.Id)))
        {
            var row = new SalaryPayment
            {
                TenantId = _db.CurrentTenantId,
                WorkspaceId = _db.CurrentWorkspaceId,
                EmployeeId = employee.Id,
                Kind = SalaryKind.Salary,
                Period = normalized,
                Amount = employee.MonthlySalary,
                Status = SalaryStatus.Pending
            };
            _db.SalaryPayments.Add(row);
            created.Add(row);
        }
        _audit.Record("salary.generated", "SalaryPayment", normalized,
            $"{created.Count} row(s) for {normalized}");
        await _db.SaveChangesAsync(ct);
        if (created.Count == 0) return [];
        return (await ListSalariesAsync(null, null, normalized, ct));
    }

    /// <summary>Pays a pending salary/advance/bonus row: books an Expense (the one
    /// money movement cash/bank, expense summaries and P&amp;L all read) and links it.</summary>
    public async Task<SalaryView> PaySalaryAsync(Guid id, SalaryPayInput input, CancellationToken ct = default)
    {
        var method = string.IsNullOrWhiteSpace(input.Method)
            ? "cash" : input.Method.Trim().ToLowerInvariant();
        if (!Methods.Contains(method))
            throw new DomainException(DomainErrors.Validation, "Method must be cash, bank, card or mobile.");

        var row = await _db.SalaryPayments.FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Salary row not found.");
        if (row.Status != SalaryStatus.Pending)
            throw new DomainException(DomainErrors.InvalidState, "Only pending salary rows can be paid.");
        var employee = await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == row.EmployeeId, ct);

        var paidAt = input.PaidAtUtc ?? DateTime.UtcNow;
        var category = row.Kind switch
        {
            SalaryKind.Advance => "Salary advance",
            SalaryKind.Bonus => "Bonus",
            _ => "Salary"
        };
        var description = $"{employee.Name} · {row.Kind}" + (row.Period is null ? "" : $" {row.Period}");
        var expense = new Expense
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            Category = category,
            Description = description,
            Amount = row.Amount,
            PaidAtUtc = paidAt,
            Method = method,
            Reference = $"EMP-{employee.Id.ToString()[..8]}"
        };
        _db.Expenses.Add(expense);

        row.Status = SalaryStatus.Paid;
        row.Method = method;
        row.PaidAtUtc = paidAt;
        row.ExpenseId = expense.Id;
        row.UpdatedAtUtc = DateTime.UtcNow;
        _audit.Record("salary.paid", "SalaryPayment", row.Id.ToString(),
            $"{employee.Name} {row.Kind} {row.Amount:0.00} {method}");
        await _db.SaveChangesAsync(ct);
        return (await ListSalariesAsync(row.EmployeeId, null, null, ct)).First(p => p.Id == row.Id);
    }

    public async Task CancelSalaryAsync(Guid id, CancellationToken ct = default)
    {
        var row = await _db.SalaryPayments.FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Salary row not found.");
        if (row.Status != SalaryStatus.Pending)
            throw new DomainException(DomainErrors.InvalidState, "Only pending rows can be cancelled.");
        row.Status = SalaryStatus.Cancelled;
        row.UpdatedAtUtc = DateTime.UtcNow;
        _audit.Record("salary.cancelled", "SalaryPayment", id.ToString(), row.Kind.ToString());
        await _db.SaveChangesAsync(ct);
    }

    private static string? NormalizePeriod(string? period)
    {
        if (string.IsNullOrWhiteSpace(period)) return null;
        var value = period.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d{4}-(0[1-9]|1[0-2])$"))
            throw new DomainException(DomainErrors.Validation, "Period must be a month like 2026-11.");
        return value;
    }
}
