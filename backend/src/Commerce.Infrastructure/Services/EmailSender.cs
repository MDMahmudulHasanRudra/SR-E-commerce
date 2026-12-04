using System.Net;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Commerce.Domain.Notifications;
using Commerce.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Commerce.Infrastructure.Services;

/// <summary>Delivers one queued email. Swapped for a recorder in integration tests.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

public sealed partial class SmtpEmailSender : IEmailSender
{
    private readonly EmailOptions _options;

    public SmtpEmailSender(IOptions<EmailOptions> options) => _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (!_options.IsConfigured)
            throw new InvalidOperationException("SMTP is not configured (Email:Enabled, Email:Host, Email:From).");

        using var client = new SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = _options.UseSsl,
            UseDefaultCredentials = false,
            Credentials = string.IsNullOrWhiteSpace(_options.Username)
                ? null
                : new NetworkCredential(_options.Username, _options.Password),
            DeliveryMethod = SmtpDeliveryMethod.Network
        };

        using var mail = new MailMessage
        {
            From = new MailAddress(_options.From, _options.FromName),
            Subject = message.Subject,
            Body = message.Body,
            IsBodyHtml = true
        };
        mail.To.Add(message.To);
        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(PlainText(message.Body),
            new System.Net.Mime.ContentType("text/plain")));

        await client.SendMailAsync(mail, ct);
    }

    /// <summary>Minimal HTML → text so mail clients without an HTML view stay readable.</summary>
    private static string PlainText(string html)
    {
        var withBreaks = TagBreaks().Replace(html, "\n");
        var text = TagStrip().Replace(withBreaks, string.Empty);
        return System.Net.WebUtility.HtmlDecode(text).Trim();
    }

    [GeneratedRegex("<(br|/p|/div|/li|/tr|/h[1-6])\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex TagBreaks();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagStrip();
}
