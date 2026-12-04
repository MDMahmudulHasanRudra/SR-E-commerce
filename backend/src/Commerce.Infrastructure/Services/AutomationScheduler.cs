using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Identity;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Options;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Commerce.Infrastructure.Services;

/// <summary>
/// Runs scheduled workspace automation: it periodically recomputes workspace
/// signals (low stock, unpaid orders, webhook failures) so alerts — and their
/// emails — go out without anyone opening the dashboard, and it builds reorder
/// drafts from low stock for workspaces that opted in.
/// Every workspace runs with its own tenant context and its most privileged
/// active member as the acting user.
/// </summary>
public sealed class AutomationScheduler : BackgroundService
{
    private static readonly TimeSpan SignalRefreshInterval = TimeSpan.FromMinutes(15);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<AutomationOptions> _options;
    private readonly ILogger<AutomationScheduler> _logger;

    public AutomationScheduler(IServiceScopeFactory scopeFactory, IOptions<AutomationOptions> options,
        ILogger<AutomationScheduler> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    private sealed record Leader(Guid UserId, UserRole Role);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.Value.ScanSeconds <= 0) return;

        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Automation scan failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(15, _options.Value.ScanSeconds)),
                    stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Processes every workspace that has automation settings. Returns the workspaces handled.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        List<WorkspaceAutomation> automations;
        Dictionary<Guid, Leader> leaders;

        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var tenant = (TenantContext)scope.ServiceProvider.GetRequiredService<ITenantContext>();
            tenant.SetSystem();

            automations = await db.Automations.AsNoTracking().ToListAsync(ct);
            if (automations.Count == 0) return 0;

            var workspaceIds = automations.Select(a => a.WorkspaceId).ToList();
            var memberships = await db.Memberships.AsNoTracking()
                .Where(m => workspaceIds.Contains(m.WorkspaceId) && m.IsActive)
                .ToListAsync(ct);
            leaders = new Dictionary<Guid, Leader>();
            foreach (var group in memberships.GroupBy(m => m.WorkspaceId))
            {
                var leader = group.OrderByDescending(m => m.Role).First();
                leaders[group.Key] = new Leader(leader.UserId, leader.Role);
            }
        }

        var handled = 0;
        foreach (var automation in automations)
        {
            if (!leaders.TryGetValue(automation.WorkspaceId, out var leader)) continue;
            try
            {
                if (await ProcessAsync(automation, leader, ct)) handled++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Automation for workspace {WorkspaceId} failed.", automation.WorkspaceId);
            }
        }

        return handled;
    }

    private async Task<bool> ProcessAsync(WorkspaceAutomation automation, Leader leader, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var tenant = (TenantContext)scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenant.Set(automation.TenantId, automation.WorkspaceId, leader.UserId, leader.Role);

        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var row = await db.Automations.FirstOrDefaultAsync(a => a.Id == automation.Id, ct);
        if (row is null) return false;

        var now = DateTime.UtcNow;
        var changed = false;

        if (row.LastSignalRefreshAtUtc is null ||
            now - row.LastSignalRefreshAtUtc >= SignalRefreshInterval)
        {
            await scope.ServiceProvider.GetRequiredService<NotificationService>().RefreshAsync(ct);
            row.LastSignalRefreshAtUtc = now;
            changed = true;
        }

        var interval = TimeSpan.FromMinutes(Math.Max(5, row.AutoReorderIntervalMinutes));
        if (row.AutoReorderEnabled &&
            (row.LastAutoReorderAtUtc is null || now - row.LastAutoReorderAtUtc >= interval))
        {
            await TryBuildReorderDraftAsync(scope, db, row, ct);
            // Stamp the attempt even when there was nothing to reorder, so a quiet
            // warehouse does not spin the job.
            row.LastAutoReorderAtUtc = now;
            changed = true;
        }

        if (changed) await db.SaveChangesAsync(ct);
        return true;
    }

    private static async Task TryBuildReorderDraftAsync(IServiceScope scope, CommerceDbContext db,
        WorkspaceAutomation row, CancellationToken ct)
    {
        var supplierId = row.AutoReorderSupplierId;
        if (supplierId is null)
        {
            supplierId = await db.Suppliers.AsNoTracking()
                .Where(s => s.IsActive)
                .OrderBy(s => s.Name)
                .Select(s => (Guid?)s.Id)
                .FirstOrDefaultAsync(ct);
            if (supplierId is null) return;
            // Remember the supplier we picked so drafts stay consistent.
            row.AutoReorderSupplierId = supplierId;
        }

        try
        {
            var purchasing = scope.ServiceProvider.GetRequiredService<PurchasingService>();
            var result = await purchasing.CreateReorderDraftAsync(new ReorderDraftInput(supplierId.Value, null), ct);
            await scope.ServiceProvider.GetRequiredService<NotificationService>().NotifyWorkspaceAsync(
                "info",
                $"Auto-reorder draft {result.PurchaseOrder.PoNumber} created",
                $"{result.LineCount} low-stock line(s) queued for {result.PurchaseOrder.SupplierName}",
                "/purchasing",
                $"auto-reorder:{result.PurchaseOrder.Id}",
                "low-stock",
                ct);
        }
        catch (DomainException)
        {
            // Nothing at or below its reorder point, or every candidate is already
            // on an open purchase order. Both are normal outcomes.
        }
    }
}
