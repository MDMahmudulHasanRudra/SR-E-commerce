using Commerce.Domain.Common;

namespace Commerce.Domain.Hr;

public enum SalaryKind
{
    Salary,
    Advance,
    Bonus
}

public enum SalaryStatus
{
    Pending,
    Paid,
    Cancelled
}

/// <summary>An employee record (spec §17). Salary amounts are paid through
/// SalaryPayment rows so history, advances and the employee ledger stay tied
/// to the same records.</summary>
public class Employee : WorkspaceEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Designation { get; set; }
    public string? Department { get; set; }
    public DateTime? JoinedAtUtc { get; set; }
    public decimal MonthlySalary { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Address { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Salary, advance or bonus for one employee. "Salary Generate" creates
/// Pending monthly rows; paying one records an Expense (so cash/bank, expense
/// summaries and P&amp;L all read the same money movement) and links it here.</summary>
public class SalaryPayment : WorkspaceEntity
{
    public Guid EmployeeId { get; set; }
    public SalaryKind Kind { get; set; } = SalaryKind.Salary;
    /// <summary>yyyy-MM payroll period for Salary rows; null for advances/bonuses.</summary>
    public string? Period { get; set; }
    public decimal Amount { get; set; }
    public SalaryStatus Status { get; set; } = SalaryStatus.Pending;
    public string Method { get; set; } = "cash";
    public DateTime? PaidAtUtc { get; set; }
    public string? Note { get; set; }
    public Guid? ExpenseId { get; set; }
}
