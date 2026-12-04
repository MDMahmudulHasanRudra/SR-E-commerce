using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Integrations;
using Commerce.Infrastructure.Options;
using Commerce.Infrastructure.Persistence;
using Commerce.Infrastructure.Seeding;
using Commerce.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCommerceInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<AuthOptions>(config.GetSection("Auth"));
        services.Configure<IntegrationOptions>(config.GetSection("GetAssist"));
        services.Configure<HostPlatformOptions>(config.GetSection("HostPlatform"));
        services.Configure<EmailOptions>(config.GetSection("Email"));
        services.Configure<AutomationOptions>(config.GetSection("Automation"));

        services.AddSingleton(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var configured = configuration["Media:RootPath"];
            var root = string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Directory.GetCurrentDirectory(), "App_Data", "media")
                : Path.GetFullPath(configured);
            return new MediaOptions { RootPath = root };
        });

        var bootProvider = config["Database:Provider"]?.Trim().ToLowerInvariant() ?? "postgres";
        var bootConnectionString = config.GetConnectionString("Default")
            ?? "Host=localhost;Port=5433;Database=commerce;Username=commerce;Password=commerce";

        services.AddDbContext<CommerceDbContext>((sp, options) =>
        {
            // Resolve configuration at context construction time so test hosts and
            // late-bound configuration can switch providers without rebuilding DI.
            var configuration = sp.GetRequiredService<IConfiguration>();
            var provider = configuration["Database:Provider"]?.Trim().ToLowerInvariant() ?? bootProvider;
            var connectionString = configuration.GetConnectionString("Default") ?? bootConnectionString;
            if (provider == "sqlite")
                options.UseSqlite(connectionString);
            else
                options.UseNpgsql(connectionString, npgsql =>
                    npgsql.MigrationsAssembly(typeof(CommerceDbContext).Assembly.GetName().Name));
        });

        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

        services.AddScoped<DemoDataSeeder>();
        services.AddScoped<AuthService>();
        services.AddScoped<AuditService>();
        services.AddScoped<OutboxService>();
        services.AddScoped<PricingService>();
        services.AddScoped<CatalogService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<CustomerService>();
        services.AddScoped<OrderService>();
        services.AddScoped<PaymentService>();
        services.AddScoped<PurchasingService>();
        services.AddScoped<LedgerService>();
        services.AddScoped<LandedCostService>();
        services.AddScoped<DueService>();
        services.AddScoped<ReconciliationService>();
        services.AddScoped<FundService>();
        services.AddScoped<ProfitAndLossService>();
        services.AddScoped<MemoService>();
        services.AddScoped<HrService>();
        services.AddScoped<ManagementReportService>();
        services.AddScoped<ReportingService>();
        services.AddScoped<SettingsService>();
        services.AddScoped<NotificationService>();
        services.AddScoped<MediaService>();
        services.AddScoped<GiftCardService>();
        services.AddScoped<LoyaltyService>();
        services.AddScoped<AutomationService>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<ApiKeyService>();
        services.AddScoped<ProvisioningService>();
        services.AddScoped<HostSignInService>();
        services.AddScoped<HostConnectionService>();
        services.AddScoped<IntegrationQueryService>();
        services.AddScoped<IntegrationAdminService>();

        services.AddHttpClient("webhooks", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(12);
            client.DefaultRequestHeaders.Add("User-Agent", "Commerce-ERP/1.0");
        });
        services.AddHostedService<OutboxDispatcher>();

        // Email and scheduled automation follow the same singleton + hosted pattern
        // as the outbox so integration tests can drive one cycle directly.
        services.AddSingleton<EmailDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailDispatcher>());
        services.AddSingleton<AutomationScheduler>();
        services.AddHostedService(sp => sp.GetRequiredService<AutomationScheduler>());

        return services;
    }
}
