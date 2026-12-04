using Commerce.Domain;
using Commerce.Domain.Notifications;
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
/// Drains the email queue with bounded exponential backoff, mirroring the event
/// outbox. A mail server outage never breaks the request that queued the message.
/// </summary>
public sealed class EmailDispatcher : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<EmailOptions> _options;
    private readonly ILogger<EmailDispatcher> _logger;

    public EmailDispatcher(IServiceScopeFactory scopeFactory, IOptions<EmailOptions> options,
        ILogger<EmailDispatcher> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A non-positive interval turns the job off (used by tests, which drive
        // SendOnceAsync directly).
        if (_options.Value.DispatchSeconds <= 0) return;

        await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (_options.Value.IsConfigured)
                    await SendOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Email dispatch cycle failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, _options.Value.DispatchSeconds)),
                    stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Sends up to one batch of due messages. Returns the number delivered.</summary>
    public async Task<int> SendOnceAsync(CancellationToken ct = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var tenant = (TenantContext)scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenant.SetSystem();
        var options = _options.Value;

        if (!options.IsConfigured)
        {
            // Nothing can leave the building; retire the queue instead of growing it.
            return await db.EmailMessages
                .Where(m => m.Status == EmailStatus.Pending)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(m => m.Status, EmailStatus.Skipped)
                    .SetProperty(m => m.LastError, "Email is not configured on this deployment."), ct);
        }

        var now = DateTime.UtcNow;
        var due = await db.EmailMessages.AsNoTracking()
            .Where(m => m.Status == EmailStatus.Pending && m.NextAttemptAtUtc <= now)
            .OrderBy(m => m.CreatedAtUtc)
            .Take(25)
            .ToListAsync(ct);
        if (due.Count == 0) return 0;

        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var sent = 0;
        foreach (var queued in due)
        {
            var message = await db.EmailMessages.FirstAsync(m => m.Id == queued.Id, ct);
            try
            {
                await sender.SendAsync(message, ct);
                message.Status = EmailStatus.Sent;
                message.SentAtUtc = DateTime.UtcNow;
                message.LastError = null;
                sent++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                if (message.Attempts >= options.MaxAttempts)
                {
                    message.Status = EmailStatus.Failed;
                }
                else
                {
                    var backoff = Math.Min(3600, 30 * Math.Pow(2, message.Attempts));
                    message.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(backoff);
                }
                _logger.LogWarning(ex, "Email {Id} to {To} failed (attempt {Attempt}).",
                    message.Id, message.To, message.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        return sent;
    }
}
