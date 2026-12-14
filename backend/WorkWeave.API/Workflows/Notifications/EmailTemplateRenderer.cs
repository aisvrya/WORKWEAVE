using System.Net;
using System.Text;

namespace WorkWeave.API.Workflows.Notifications;

public sealed record EmailTemplateContext(
    string CategoryBadge,
    string Heading,
    string LeadParagraph,
    string WorkflowName,
    string WorkflowCode,
    string? CorrelationKey,
    string? StepName,
    string? StatusLabel,
    DateTimeOffset? DeadlineUtc,
    string? Notes
);

public interface IEmailTemplateRenderer
{
    (string Subject, string HtmlBody, string TextBody) Render(string subject, EmailTemplateContext context);
}

public sealed class EmailTemplateRenderer : IEmailTemplateRenderer
{
    public (string Subject, string HtmlBody, string TextBody) Render(string subject, EmailTemplateContext context)
    {
        var safeSubject = subject.Length > 300 ? subject[..300] : subject;
        var encBadge = WebUtility.HtmlEncode(context.CategoryBadge);
        var encHeading = WebUtility.HtmlEncode(context.Heading);
        var encLead = WebUtility.HtmlEncode(context.LeadParagraph);
        var encWorkflow = WebUtility.HtmlEncode($"{context.WorkflowName} ({context.WorkflowCode})");
        var encCorrelation = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(context.CorrelationKey) ? "N/A" : context.CorrelationKey);
        var encStep = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(context.StepName) ? "N/A" : context.StepName);
        var encStatus = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(context.StatusLabel) ? "Active" : context.StatusLabel);
        var encDeadline = context.DeadlineUtc.HasValue
            ? WebUtility.HtmlEncode(context.DeadlineUtc.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'"))
            : "None";

        var notesBlockHtml = string.IsNullOrWhiteSpace(context.Notes)
            ? string.Empty
            : $"<tr><td style=\"padding:8px 0;color:#475569;font-size:13px;font-weight:600;\">Summary</td><td style=\"padding:8px 0;color:#0f172a;font-size:13px;\">{WebUtility.HtmlEncode(context.Notes)}</td></tr>";

        var html = $$"""
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>{{WebUtility.HtmlEncode(safeSubject)}}</title>
</head>
<body style="margin:0;padding:0;background-color:#f1f5f9;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#0f172a;">
  <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="background-color:#f1f5f9;padding:24px 12px;">
    <tr>
      <td align="center">
        <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="max-width:600px;background-color:#ffffff;border-radius:10px;overflow:hidden;border:1px solid #e2e8f0;">
          <tr>
            <td style="background-color:#0f2942;padding:20px 24px;color:#ffffff;">
              <div style="font-size:12px;letter-spacing:0.08em;text-transform:uppercase;color:#93c5fd;font-weight:700;">WORKWEAVE · {{encBadge}}</div>
              <h1 style="margin:6px 0 0 0;font-size:20px;line-height:1.3;color:#ffffff;">{{encHeading}}</h1>
            </td>
          </tr>
          <tr>
            <td style="padding:24px;">
              <p style="margin:0 0 18px 0;font-size:15px;line-height:1.5;color:#334155;">{{encLead}}</p>
              <table role="presentation" width="100%" cellspacing="0" cellpadding="0" style="border-top:1px solid #e2e8f0;border-bottom:1px solid #e2e8f0;">
                <tr><td style="padding:8px 0;color:#475569;font-size:13px;font-weight:600;width:140px;">Workflow</td><td style="padding:8px 0;color:#0f172a;font-size:13px;">{{encWorkflow}}</td></tr>
                <tr><td style="padding:8px 0;color:#475569;font-size:13px;font-weight:600;">Reference</td><td style="padding:8px 0;color:#0f172a;font-size:13px;">{{encCorrelation}}</td></tr>
                <tr><td style="padding:8px 0;color:#475569;font-size:13px;font-weight:600;">Step</td><td style="padding:8px 0;color:#0f172a;font-size:13px;">{{encStep}}</td></tr>
                <tr><td style="padding:8px 0;color:#475569;font-size:13px;font-weight:600;">Status</td><td style="padding:8px 0;color:#0f172a;font-size:13px;">{{encStatus}}</td></tr>
                <tr><td style="padding:8px 0;color:#475569;font-size:13px;font-weight:600;">SLA Deadline</td><td style="padding:8px 0;color:#0f172a;font-size:13px;">{{encDeadline}}</td></tr>
                {{notesBlockHtml}}
              </table>
              <p style="margin:18px 0 0 0;font-size:12px;color:#64748b;">
                This automated WORKWEAVE notification excludes confidential request payload fields for security. Sign in to WORKWEAVE to view full details.
              </p>
            </td>
          </tr>
        </table>
      </td>
    </tr>
  </table>
</body>
</html>
""";

        var text = new StringBuilder()
            .AppendLine($"WORKWEAVE - {context.CategoryBadge}")
            .AppendLine(context.Heading)
            .AppendLine()
            .AppendLine(context.LeadParagraph)
            .AppendLine()
            .AppendLine($"Workflow: {context.WorkflowName} ({context.WorkflowCode})")
            .AppendLine($"Reference: {(string.IsNullOrWhiteSpace(context.CorrelationKey) ? "N/A" : context.CorrelationKey)}")
            .AppendLine($"Step: {(string.IsNullOrWhiteSpace(context.StepName) ? "N/A" : context.StepName)}")
            .AppendLine($"Status: {(string.IsNullOrWhiteSpace(context.StatusLabel) ? "Active" : context.StatusLabel)}")
            .AppendLine($"SLA Deadline: {(context.DeadlineUtc.HasValue ? context.DeadlineUtc.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'") : "None")}");

        if (!string.IsNullOrWhiteSpace(context.Notes))
        {
            text.AppendLine($"Summary: {context.Notes}");
        }

        return (safeSubject, html, text.ToString());
    }
}
