using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using NexusWatch.Core;

namespace NexusWatch.Server.Services;

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "nexuswatch@localhost";
    /// <summary>StartTls, SslOnConnect or None (None is only appropriate for a local relay).</summary>
    public string Security { get; set; } = "StartTls";
}

public sealed class EmailSender(IOptions<SmtpOptions> options) : INotificationSender
{
    public ChannelType Type => ChannelType.Email;

    public async Task SendAsync(NotificationChannel channel, OutgoingNotification message, CancellationToken ct)
    {
        var smtp = options.Value;
        if (string.IsNullOrWhiteSpace(smtp.Host)) throw new InvalidOperationException("SMTP is not configured (set Smtp:Host).");
        var mail = new MimeMessage();
        mail.From.Add(MailboxAddress.Parse(smtp.From));
        foreach (var to in channel.Target.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            mail.To.Add(MailboxAddress.Parse(to));
        mail.Subject = message.Subject.ReplaceLineEndings(" ");
        mail.Body = new TextPart("plain") { Text = message.Body };

        using var client = new SmtpClient { Timeout = 15000 };
        var security = Enum.TryParse<SecureSocketOptions>(smtp.Security, true, out var parsed) ? parsed : SecureSocketOptions.StartTls;
        await client.ConnectAsync(smtp.Host, smtp.Port, security, ct);
        if (!string.IsNullOrEmpty(smtp.Username)) await client.AuthenticateAsync(smtp.Username, smtp.Password ?? "", ct);
        await client.SendAsync(mail, ct);
        await client.DisconnectAsync(true, ct);
    }
}
