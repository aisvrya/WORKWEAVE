using System.Globalization;
using System.Text.RegularExpressions;
using WorkWeave.API.Domain.Constants;

namespace WorkWeave.API.Workflows.Ai;

/// <summary>
/// Deterministic rule-based workflow generator used when explicitly selected or configured as a fallback.
/// Produces valid draft specifications offline without external LLM APIs.
/// </summary>
public sealed partial class LocalHeuristicAiWorkflowProvider : IAiWorkflowProvider
{
    public string ProviderName => WeaveAiProviders.LocalHeuristic;
    public bool IsGenerativeAi => false;

    public Task<AiWorkflowSpec> GenerateWorkflowSpecAsync(
        AiWorkflowGenerationContext context,
        CancellationToken cancellationToken = default)
    {
        var lower = context.Description.ToLowerInvariant();
        var (category, titlePrefix, codePrefix) = InferDomain(lower, context.CategoryHint);

        var code = !string.IsNullOrWhiteSpace(context.WorkflowCodeHint)
            ? SanitizeCode(context.WorkflowCodeHint)
            : $"{codePrefix}_DRAFT";

        var slaMinutes = context.DefaultSlaMinutes ?? InferSlaMinutes(lower);
        var supportsRework = ContainsAny(lower, "rework", "revise", "revision", "resubmit", "send back", "return for edit");
        var supportsTimeout = ContainsAny(lower, "timeout", "escalat", "overdue", "sla breach");
        var allowRejection = !ContainsAny(lower, "no rejection", "cannot reject", "auto approve only");
        var thresholdAmount = ExtractThresholdAmount(lower);
        var mentionsUrgent = ContainsAny(lower, "urgent", "priority", "expedite");

        var formFields = BuildFormFields(lower, thresholdAmount.HasValue, mentionsUrgent);

        var approvalRole = context.AvailableRoleNames.Contains(SystemRoles.Approver, StringComparer.OrdinalIgnoreCase)
            ? SystemRoles.Approver
            : context.AvailableRoleNames.FirstOrDefault() ?? SystemRoles.Approver;

        var steps = new List<AiStepSpec>();
        var transitions = new List<AiTransitionSpec>();
        var seq = 1;

        steps.Add(new AiStepSpec(
            "start",
            $"Submit {titlePrefix}",
            "Employee submits request payload matching the workflow form fields.",
            "Start",
            seq++,
            null,
            null,
            false,
            false));

        var entryTarget = "manager_approval";

        if (thresholdAmount.HasValue)
        {
            steps.Add(new AiStepSpec(
                "evaluate_threshold",
                "Evaluate Amount Policy",
                $"Checks whether amount > {thresholdAmount.Value.ToString(CultureInfo.InvariantCulture)}.",
                "Decision",
                seq++,
                null,
                null,
                false,
                false));

            steps.Add(new AiStepSpec(
                "auto_processed",
                "Auto-Approve Standard Request",
                "Automatically clears low-value requests under the threshold.",
                "AutomatedTask",
                seq++,
                null,
                null,
                false,
                false));

            transitions.Add(new AiTransitionSpec(
                "start",
                "evaluate_threshold",
                "Submit for Evaluation",
                "Sequential",
                null,
                1,
                true));

            transitions.Add(new AiTransitionSpec(
                "evaluate_threshold",
                "manager_approval",
                "Requires Human Approval",
                "Conditional",
                $"amount > {thresholdAmount.Value.ToString(CultureInfo.InvariantCulture)}",
                1,
                false));

            transitions.Add(new AiTransitionSpec(
                "evaluate_threshold",
                "auto_processed",
                "Within Auto-Approval Limit",
                "Conditional",
                null,
                2,
                true));

            transitions.Add(new AiTransitionSpec(
                "auto_processed",
                "completed_end",
                "Finalize Auto-Approved",
                "Sequential",
                null,
                1,
                true));

            entryTarget = "evaluate_threshold";
        }
        else
        {
            transitions.Add(new AiTransitionSpec(
                "start",
                entryTarget,
                "Submit for Approval",
                "Sequential",
                null,
                1,
                true));
        }

        steps.Add(new AiStepSpec(
            "manager_approval",
            "Manager Approval",
            "Designated approver reviews request payload and decides.",
            "HumanApproval",
            seq++,
            approvalRole,
            slaMinutes,
            true,
            allowRejection));

        if (supportsRework && allowRejection)
        {
            steps.Add(new AiStepSpec(
                "revise_submission",
                "Revise & Resubmit",
                "Pauses for the submitting employee to edit form inputs and resubmit for approval.",
                "EmployeeRevision",
                seq++,
                null,
                null,
                false,
                false));

            transitions.Add(new AiTransitionSpec(
                "manager_approval",
                "revise_submission",
                "Return for Rework",
                "OnRejected",
                null,
                2,
                false));

            transitions.Add(new AiTransitionSpec(
                "revise_submission",
                "manager_approval",
                "Resubmit to Approver",
                "Sequential",
                null,
                1,
                true));
        }

        if (supportsTimeout)
        {
            steps.Add(new AiStepSpec(
                "sla_escalation_notify",
                "SLA Escalation Notification",
                "Notifies governance stakeholders after SLA timeout.",
                "Notification",
                seq++,
                null,
                null,
                false,
                false));

            transitions.Add(new AiTransitionSpec(
                "manager_approval",
                "sla_escalation_notify",
                "SLA Timeout Escalation",
                "OnTimeout",
                null,
                3,
                false));

            transitions.Add(new AiTransitionSpec(
                "sla_escalation_notify",
                "escalated_end",
                "Close as Escalated",
                "Sequential",
                null,
                1,
                true));
        }

        steps.Add(new AiStepSpec(
            "completed_end",
            "Approved & Completed",
            "Final approved completion state.",
            "End",
            seq++,
            null,
            null,
            false,
            false));

        transitions.Add(new AiTransitionSpec(
            "manager_approval",
            "completed_end",
            "Approve Request",
            "OnApproved",
            null,
            1,
            false));

        if (allowRejection && !supportsRework)
        {
            steps.Add(new AiStepSpec(
                "rejected_end",
                "Rejected",
                "Final rejected completion state.",
                "End",
                seq++,
                null,
                null,
                false,
                false));

            transitions.Add(new AiTransitionSpec(
                "manager_approval",
                "rejected_end",
                "Reject Request",
                "OnRejected",
                null,
                2,
                false));
        }

        if (supportsTimeout)
        {
            steps.Add(new AiStepSpec(
                "escalated_end",
                "Timed Out / Escalated",
                "Terminal state reached when approval exceeds SLA timeout.",
                "End",
                seq++,
                null,
                null,
                false,
                false));
        }

        var spec = new AiWorkflowSpec(
            code,
            $"{titlePrefix} Workflow",
            context.Description.Trim(),
            category,
            slaMinutes,
            "Generated by WEAVE AI (Rule-based heuristic fallback — Draft awaiting Admin review)",
            formFields,
            steps,
            transitions,
            "local-heuristic-v1");

        return Task.FromResult(spec);
    }

    private static List<GeneratedFormFieldDto> BuildFormFields(string lower, bool hasThreshold, bool mentionsUrgent)
    {
        var fields = new List<GeneratedFormFieldDto>();

        if (hasThreshold || ContainsAny(lower, "amount", "expense", "budget", "cost", "price", "invoice", "purchase", "reimburse"))
        {
            fields.Add(new GeneratedFormFieldDto(
                "amount",
                "Amount",
                "number",
                new GeneratedFormValidationDto(Required: true, Min: 0.01, Max: 1_000_000),
                Description: "Requested monetary amount"));
        }

        if (ContainsAny(lower, "leave", "pto", "vacation", "time off"))
        {
            fields.Add(new GeneratedFormFieldDto(
                "startDate",
                "Start Date",
                "date",
                new GeneratedFormValidationDto(Required: true)));
            fields.Add(new GeneratedFormFieldDto(
                "days",
                "Number of Days",
                "number",
                new GeneratedFormValidationDto(Required: true, Min: 1, Max: 90)));
        }

        if (ContainsAny(lower, "department", "finance", "hr", "it", "operations", "team"))
        {
            fields.Add(new GeneratedFormFieldDto(
                "department",
                "Department",
                "select",
                new GeneratedFormValidationDto(Required: true, MinLength: 2, MaxLength: 64),
                Options: ["Finance", "Engineering", "Operations", "HR", "IT"],
                DefaultValue: "Operations"));
        }

        if (mentionsUrgent)
        {
            fields.Add(new GeneratedFormFieldDto(
                "isUrgent",
                "Urgent Request",
                "boolean",
                new GeneratedFormValidationDto(Required: false),
                DefaultValue: "false"));
        }

        fields.Add(new GeneratedFormFieldDto(
            "reason",
            "Business Justification",
            "string",
            new GeneratedFormValidationDto(Required: true, MinLength: 5, MaxLength: 500),
            Description: "Explain the purpose of this request"));

        return fields;
    }

    private static (string Category, string Title, string CodePrefix) InferDomain(string lower, string? categoryHint)
    {
        var (defaultCategory, title, prefix) = lower switch
        {
            _ when ContainsAny(lower, "expense", "reimburse", "invoice") => ("Finance", "Expense Approval", "EXPENSE"),
            _ when ContainsAny(lower, "purchase", "procure", "vendor", "po ") => ("Procurement", "Purchase Order Approval", "PROCURE"),
            _ when ContainsAny(lower, "leave", "pto", "vacation", "absence") => ("HR", "Leave Request Approval", "LEAVE"),
            _ when ContainsAny(lower, "access", "permission", "onboard", "software", "laptop") => ("IT", "Access Provisioning", "IT_ACCESS"),
            _ => ("Operations", "Business Request Approval", "REQ_FLOW")
        };

        return (!string.IsNullOrWhiteSpace(categoryHint) ? categoryHint.Trim() : defaultCategory, title, prefix);
    }

    private static int InferSlaMinutes(string lower)
    {
        var dayMatch = DayPattern().Match(lower);
        if (dayMatch.Success && int.TryParse(dayMatch.Groups[1].Value, out var days) && days > 0)
        {
            return days * 1440;
        }

        var hourMatch = HourPattern().Match(lower);
        if (hourMatch.Success && int.TryParse(hourMatch.Groups[1].Value, out var hours) && hours > 0)
        {
            return hours * 60;
        }

        var minMatch = MinutePattern().Match(lower);
        if (minMatch.Success && int.TryParse(minMatch.Groups[1].Value, out var mins) && mins > 0)
        {
            return mins;
        }

        return 1440;
    }

    private static double? ExtractThresholdAmount(string lower)
    {
        var match = ThresholdPattern().Match(lower);
        if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
        {
            return val;
        }

        return null;
    }

    private static string SanitizeCode(string raw)
    {
        var cleaned = Regex.Replace(raw.Trim().ToUpperInvariant(), "[^A-Z0-9_-]", "_");
        return string.IsNullOrWhiteSpace(cleaned) ? "AI_WORKFLOW" : cleaned[..Math.Min(64, cleaned.Length)];
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(term => text.Contains(term, StringComparison.Ordinal));

    [GeneratedRegex(@"(?:over|above|greater than|exceeding|>|>=)\s*\$?\s*(\d+(?:\.\d+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex ThresholdPattern();

    [GeneratedRegex(@"(\d+)\s*(?:day|days)\b", RegexOptions.CultureInvariant)]
    private static partial Regex DayPattern();

    [GeneratedRegex(@"(\d+)\s*(?:hour|hours|hr|hrs)\b", RegexOptions.CultureInvariant)]
    private static partial Regex HourPattern();

    [GeneratedRegex(@"(\d+)\s*(?:minute|minutes|min|mins)\b", RegexOptions.CultureInvariant)]
    private static partial Regex MinutePattern();
}
