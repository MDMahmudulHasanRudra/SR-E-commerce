using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Identity;
using Commerce.Domain.Notifications;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Options;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Commerce.Infrastructure.Services;

public sealed record AutomationView(
    bool AutoReorderEnabled,
    Guid? AutoReorderSupplierId,
    int AutoReorderIntervalMinutes,
    DateTime? LastAutoReorderAtUtc,
    bool EmailNewOrders,
    bool EmailLowStock,
    bool EmailUnpaidOrders,
    bool EmailWebhookFailures,
    bool LoyaltyEnabled,
    decimal LoyaltyEarnRate,
    bool LoyaltyRedemptionEnabled,
    decimal LoyaltyPointValue,
    bool EmailConfigured,
    string? EmailHost,
    string EmailFrom);

public sealed record AutomationInput(
    bool AutoReorderEnabled,
    Guid? AutoReorderSupplierId,
    int AutoReorderIntervalMinutes,
    bool EmailNewOrders,
    bool EmailLowStock,
    bool EmailUnpaidOrders,
    bool EmailWebhookFailures,
    bool LoyaltyEnabled,
    decimal LoyaltyEarnRate,
    bool LoyaltyRedemptionEnabled,
    decimal LoyaltyPointValue);

public sealed record TestEmailResult(bool Configured, bool Queued, string? To, string? Reason);

/// <summary>
/// Workspace automation settings: scheduled reorder drafts, which notification
/// categories are emailed, and the loyalty programme's earn/redeem rates.
/// </summary>
public sealed class AutomationService
{
    private readonly CommerceDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly AuditService _audit;
    private readonly EmailOptions _email;

    public AutomationService(CommerceDbContext db, ITenantContext tenant, AuditService audit,
        IOptions<EmailOptions> email)
    {
        _db = db;
        _tenant = tenant;
        _audit = audit;
        _email = email.Value;
    }

    public async Task<AutomationView> GetAsync(CancellationToken ct = default)
    {
        var row = await _db.Automations.AsNoTracking()
            .FirstOrDefaultAsync(a => a.WorkspaceId == _db.CurrentWorkspaceId, ct);
        return ToView(row ?? new WorkspaceAutomation());
    }

    public async Task<AutomationView> UpdateAsync(AutomationInput input, CancellationToken ct = default)
    {
        if (input.AutoReorderIntervalMinutes < 5)
            throw new DomainException(DomainErrors.Validation,
                "The reorder scan interval must be at least 5 minutes.");
        if (input.AutoReorderEnabled && input.AutoReorderSupplierId is null)
            throw new DomainException(DomainErrors.Validation,
                "Choose the supplier that automatic reorder drafts should be sent to.");
        if (input.AutoReorderSupplierId is not null &&
            !await _db.Suppliers.AnyAsync(s => s.Id == input.AutoReorderSupplierId && s.IsActive, ct))
            throw new DomainException(DomainErrors.NotFound, "Supplier not found or inactive.");
        if (input.LoyaltyEarnRate < 0 || input.LoyaltyEarnRate > 1000)
            throw new DomainException(DomainErrors.Validation, "Earn rate must be between 0 and 1000 points per unit.");
        if (input.LoyaltyPointValue <= 0)
            throw new DomainException(DomainErrors.Validation, "A point must be worth more than zero.");

        var row = await _db.Automations.FirstOrDefaultAsync(a => a.WorkspaceId == _db.CurrentWorkspaceId, ct);
        if (row is null)
        {
            row = new WorkspaceAutomation
            {
                TenantId = _db.CurrentTenantId,
                WorkspaceId = _db.CurrentWorkspaceId
            };
            _db.Automations.Add(row);
        }

        row.AutoReorderEnabled = input.AutoReorderEnabled;
        row.AutoReorderSupplierId = input.AutoReorderSupplierId;
        row.AutoReorderIntervalMinutes = input.AutoReorderIntervalMinutes;
        row.EmailNewOrders = input.EmailNewOrders;
        row.EmailLowStock = input.EmailLowStock;
        row.EmailUnpaidOrders = input.EmailUnpaidOrders;
        row.EmailWebhookFailures = input.EmailWebhookFailures;
        row.LoyaltyEnabled = input.LoyaltyEnabled;
        row.LoyaltyEarnRate = input.LoyaltyEarnRate;
        row.LoyaltyRedemptionEnabled = input.LoyaltyRedemptionEnabled;
        row.LoyaltyPointValue = input.LoyaltyPointValue;

        _audit.Record("settings.automation", "Workspace", row.WorkspaceId.ToString(),
            $"reorder={(row.AutoReorderEnabled ? "on" : "off")} emails={(row.EmailNewOrders || row.EmailLowStock || row.EmailUnpaidOrders || row.EmailWebhookFailures ? "on" : "off")}");
        await _db.SaveChangesAsync(ct);
        return ToView(row);
    }

    /// <summary>Queues a message to the signed-in user so SMTP can be verified end to end.</summary>
    public async Task<TestEmailResult> QueueTestEmailAsync(CancellationToken ct = default)
    {
        if (!_email.IsConfigured)
            return new TestEmailResult(false, false, null,
                "Set Email:Enabled, Email:Host and Email:From in the API configuration.");

        var user = _tenant.UserId is null
            ? null
            : await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _tenant.UserId, ct);
        var to = user?.Email;
        if (string.IsNullOrWhiteSpace(to))
            return new TestEmailResult(true, false, null, "Your account has no email address.");

        var body = $"""
            <div style="font-family:Segoe UI,Helvetica,Arial,sans-serif;line-height:1.5;color:#171914">
              <h2 style="font-size:16px;margin:0 0 8px">Email is working</h2>
              <p style="margin:0 0 12px;color:#3d413a">
                Commerce can deliver workspace alerts to this address. New orders, low stock,
                unpaid orders and webhook failures will arrive here when their toggles are on.
              </p>
              <p style="margin:0;font-size:12px;color:#666b60">Sent from {_email.From}</p>
            </div>
            """;
        _db.EmailMessages.Add(new EmailMessage
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            To = to,
            Subject = "Commerce email test",
            Body = body,
            Category = "general"
        });
        await _db.SaveChangesAsync(ct);
        return new TestEmailResult(true, true, to, null);
    }

    private AutomationView ToView(WorkspaceAutomation row) => new(
        row.AutoReorderEnabled,
        row.AutoReorderSupplierId,
        row.AutoReorderIntervalMinutes,
        row.LastAutoReorderAtUtc,
        row.EmailNewOrders,
        row.EmailLowStock,
        row.EmailUnpaidOrders,
        row.EmailWebhookFailures,
        row.LoyaltyEnabled,
        row.LoyaltyEarnRate,
        row.LoyaltyRedemptionEnabled,
        row.LoyaltyPointValue,
        _email.IsConfigured,
        string.IsNullOrWhiteSpace(_email.Host) ? null : _email.Host,
        _email.From);
}
