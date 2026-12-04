namespace Commerce.Infrastructure.Options;

public sealed class AuthOptions
{
    public string Issuer { get; set; } = "commerce";
    public string Audience { get; set; } = "commerce-api";
    public string SigningKey { get; set; } = string.Empty;
    /// <summary>Domain appended to bare usernames such as "admin" so they resolve to an email login.</summary>
    public string UsernameDomain { get; set; } = "commerce.local";
    public int AccessTokenMinutes { get; set; } = 30;
    public int RefreshTokenDays { get; set; } = 14;
}

public sealed class IntegrationOptions
{
    public string ProvisioningSecret { get; set; } = string.Empty;
    public string SignatureHeader { get; set; } = "X-GetAssist-Signature";
    public bool RequireActiveConnection { get; set; } = true;
    public int EventDispatchSeconds { get; set; } = 10;
    public int MaxDeliveryAttempts { get; set; } = 8;
    public bool WebhookSignatureEnabled { get; set; } = true;
}

public sealed class HostPlatformOptions
{
    public string Name { get; set; } = "Get Assist";
    public string? WorkspaceLaunchUrl { get; set; }
    public string? AllowedParentOrigins { get; set; }
    public bool OidcEnabled { get; set; }
    public string? OidcAuthority { get; set; }
    public string? OidcClientId { get; set; }
    public string? OidcAudience { get; set; }
}

/// <summary>Deployment-wide outbound SMTP. Per-workspace switches live on <c>WorkspaceAutomation</c>.</summary>
public sealed class EmailOptions
{
    public bool Enabled { get; set; }
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    public string FromName { get; set; } = "Commerce";
    public bool UseSsl { get; set; } = true;
    /// <summary>Public origin of the dashboard, used to build absolute links in email bodies.</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:3000";
    public int DispatchSeconds { get; set; } = 30;
    public int MaxAttempts { get; set; } = 5;

    public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(From);
}

/// <summary>Background scheduling knobs (auto-reorder scanning).</summary>
public sealed class AutomationOptions
{
    /// <summary>How often the scheduler looks for due workspaces. 0 disables the jobs.</summary>
    public int ScanSeconds { get; set; } = 120;
}
