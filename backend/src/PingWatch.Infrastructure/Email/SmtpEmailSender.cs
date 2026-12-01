using System.Net;
using System.Net.Mail;
using PingWatch.Application.Email;

namespace PingWatch.Infrastructure.Email;

public sealed class SmtpOptions
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 25;
    public string From { get; init; } = "";

    /// <summary>Resend and Postmark need a login. Mailpit, in development, takes none.</summary>
    public string? Username { get; init; }

    public string? Password { get; init; }

    /// <summary>STARTTLS, normally on port 587. Port 465 isn't supported.</summary>
    public bool UseTls { get; init; }

    public void Validate()
    {
        if (string.IsNullOrEmpty(Username))
        {
            return;
        }

        if (!UseTls)
        {
            throw new InvalidOperationException(
                "Smtp:UseTls must be true when there is a username, or the password is sent unencrypted.");
        }

        if (string.IsNullOrEmpty(Password))
        {
            throw new InvalidOperationException("Smtp:Password is needed with Smtp:Username.");
        }
    }
}

// Works with Mailpit in development and with a provider's SMTP service in production.
internal sealed class SmtpEmailSender(SmtpOptions options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        // With TLS on, nothing is sent to a server that doesn't offer it.
        using var client = new SmtpClient(options.Host, options.Port) { EnableSsl = options.UseTls };
        if (!string.IsNullOrEmpty(options.Username))
        {
            client.Credentials = new NetworkCredential(options.Username, options.Password);
        }

        using var mail = new MailMessage(options.From, message.To, message.Subject, message.TextBody);

        await client.SendMailAsync(mail, cancellationToken);
    }
}