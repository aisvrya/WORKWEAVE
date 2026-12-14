namespace WorkWeave.API.Workflows.Notifications;

public sealed record EmailMessage(
    string RecipientEmail,
    string Subject,
    string HtmlBody,
    string TextBody
);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
