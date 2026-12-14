using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace WorkWeave.API.Workflows.Notifications;

public sealed class MailKitSmtpEmailSender(
    IOptions<NotificationOptions> options,
    ILogger<MailKitSmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            throw new InvalidOperationException("Email notifications are disabled.");
        }

        if (string.IsNullOrWhiteSpace(settings.SmtpHost))
        {
            throw new InvalidOperationException("Notifications:SmtpHost is not configured.");
        }

        var mimeMessage = new MimeMessage();
        mimeMessage.From.Add(new MailboxAddress(
            string.IsNullOrWhiteSpace(settings.SenderName) ? "WORKWEAVE" : settings.SenderName.Trim(),
            string.IsNullOrWhiteSpace(settings.SenderEmail) ? "no-reply@workweave.local" : settings.SenderEmail.Trim()));
        mimeMessage.To.Add(MailboxAddress.Parse(message.RecipientEmail));
        mimeMessage.Subject = message.Subject;

        var bodyBuilder = new BodyBuilder
        {
            HtmlBody = message.HtmlBody,
            TextBody = message.TextBody
        };
        mimeMessage.Body = bodyBuilder.ToMessageBody();

        var socketOption = settings.UseSsl
            ? SecureSocketOptions.SslOnConnect
            : settings.UseStartTls
                ? SecureSocketOptions.StartTls
                : SecureSocketOptions.Auto;

        using var client = new SmtpClient();
        await client.ConnectAsync(settings.SmtpHost.Trim(), settings.SmtpPort, socketOption, cancellationToken);

        if (!string.IsNullOrWhiteSpace(settings.Username))
        {
            await client.AuthenticateAsync(settings.Username, settings.Password ?? string.Empty, cancellationToken);
        }

        await client.SendAsync(mimeMessage, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);

        logger.LogDebug(
            "Delivered workflow notification '{Subject}' via SMTP host {SmtpHost}:{SmtpPort}.",
            message.Subject,
            settings.SmtpHost,
            settings.SmtpPort);
    }
}
