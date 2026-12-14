using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WorkWeave.API.Data;
using WorkWeave.API.Domain.Constants;
using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Engine;

namespace WorkWeave.API.Workflows.Analytics;

public record SlaReportFilterRequest(
    Guid? WorkflowDefinitionId = null,
    Guid? ApproverUserId = null,
    HumanTaskStatus? TaskStatus = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int? WarningThresholdMinutes = null
);

public record SlaSummaryMetricsDto(
    int TotalTrackedTasks,
    int FinalizedTrackedTasks,
    int CompletedWithinSlaCount,
    int BreachedTasksCount,
    int CurrentlyOverdueCount,
    int AtRiskTasksCount,
    double SlaCompliancePercentage,
    double? AverageOverdueDurationMs,
    string ComplianceDenominatorDefinition,
    int WarningThresholdMinutes
);

public record SlaDailyTrendDto(
    string DateUtc,
    int TrackedCount,
    int WithinSlaCount,
    int BreachedCount,
    double CompliancePercentage
);

public record WorkflowSlaPerformanceDto(
    Guid WorkflowDefinitionId,
    string WorkflowCode,
    string WorkflowName,
    int TrackedTasks,
    int FinalizedTasks,
    int WithinSlaCount,
    int BreachedCount,
    int OverdueCount,
    int AtRiskCount,
    double CompliancePercentage,
    double? AverageOverdueDurationMs
);

public record ApproverOptionDto(
    Guid UserId,
    string FullName,
    string Email
);

public record ApproverSlaPerformanceDto(
    Guid? ApproverUserId,
    string ApproverName,
    string? ApproverEmail,
    int HandledTasks,
    int FinalizedTasks,
    int WithinSlaCount,
    int BreachedCount,
    int OverdueCount,
    double CompliancePercentage,
    double? AverageOverdueDurationMs
);

public record SlaTaskDetailDto(
    Guid TaskId,
    Guid WorkflowInstanceId,
    string WorkflowCode,
    string WorkflowName,
    string TaskTitle,
    HumanTaskStatus Status,
    string? AssignedRoleName,
    Guid? ApproverUserId,
    string? ApproverName,
    string? ApproverEmail,
    DateTimeOffset DueAtUtc,
    DateTimeOffset? CompletedAtUtc,
    string SlaState,
    long? OverdueDurationMs,
    int AttemptNumber
);

public record AdvancedSlaReportDto(
    DateTimeOffset GeneratedAtUtc,
    SlaSummaryMetricsDto Summary,
    IReadOnlyList<SlaDailyTrendDto> DailyTrends,
    IReadOnlyList<WorkflowSlaPerformanceDto> WorkflowPerformance,
    IReadOnlyList<ApproverSlaPerformanceDto> ApproverPerformance,
    IReadOnlyList<SlaTaskDetailDto> TaskDetails,
    IReadOnlyList<ApproverOptionDto> AvailableApprovers
);

public interface ISlaReportingService
{
    Task<EngineServiceResult<AdvancedSlaReportDto>> GetSlaReportAsync(
        SlaReportFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default);

    string GenerateCsv(AdvancedSlaReportDto report);
}

public sealed class SlaReportingService(
    WorkWeaveDbContext dbContext,
    IOptions<AnalyticsOptions> options) : ISlaReportingService
{
    public async Task<EngineServiceResult<AdvancedSlaReportDto>> GetSlaReportAsync(
        SlaReportFilterRequest filter,
        Guid actorUserId,
        string actorRole,
        DateTimeOffset? asOfUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (filter.FromUtc.HasValue && filter.ToUtc.HasValue && filter.FromUtc.Value > filter.ToUtc.Value)
        {
            return EngineServiceResult<AdvancedSlaReportDto>.Fail(
                EngineFailureReason.ValidationError,
                "FromUtc must not be later than ToUtc.");
        }

        if (filter.WarningThresholdMinutes.HasValue && filter.WarningThresholdMinutes.Value <= 0)
        {
            return EngineServiceResult<AdvancedSlaReportDto>.Fail(
                EngineFailureReason.ValidationError,
                "WarningThresholdMinutes must be greater than zero.");
        }

        var nowUtc = (asOfUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var warningMinutes = filter.WarningThresholdMinutes
            ?? (options.Value.UpcomingSlaWarningMinutes > 0 ? options.Value.UpcomingSlaWarningMinutes : 60);
        var warningHorizonUtc = nowUtc.AddMinutes(warningMinutes);

        Guid? actorRoleId = null;
        if (string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase))
        {
            actorRoleId = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == actorUserId)
                .Select(u => (Guid?)u.RoleId)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var query = dbContext.HumanTasks
            .AsNoTracking()
            .Where(t => t.DueAtUtc != null && t.Status != HumanTaskStatus.Cancelled);

        if (string.Equals(actorRole, SystemRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            // Admin sees all tracked tasks.
        }
        else if (string.Equals(actorRole, SystemRoles.Approver, StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(t =>
                t.WorkflowInstance.StartedByUserId == actorUserId ||
                t.AssignedToUserId == actorUserId ||
                t.CompletedByUserId == actorUserId ||
                (t.AssignedToUserId == null && actorRoleId.HasValue && t.AssignedRoleId == actorRoleId.Value));
        }
        else
        {
            query = query.Where(t => t.WorkflowInstance.StartedByUserId == actorUserId);
        }

        if (filter.WorkflowDefinitionId.HasValue)
        {
            query = query.Where(t => t.WorkflowInstance.WorkflowDefinitionId == filter.WorkflowDefinitionId.Value);
        }

        if (filter.ApproverUserId.HasValue)
        {
            var targetApproverId = filter.ApproverUserId.Value;
            query = query.Where(t =>
                t.CompletedByUserId == targetApproverId || t.AssignedToUserId == targetApproverId);
        }

        if (filter.TaskStatus.HasValue)
        {
            query = query.Where(t => t.Status == filter.TaskStatus.Value);
        }

        if (filter.FromUtc.HasValue)
        {
            var from = filter.FromUtc.Value;
            query = query.Where(t => t.DueAtUtc >= from);
        }

        if (filter.ToUtc.HasValue)
        {
            var to = filter.ToUtc.Value;
            query = query.Where(t => t.DueAtUtc <= to);
        }

        var rows = await query
            .Select(t => new ProjectedTaskRow(
                t.Id,
                t.WorkflowInstanceId,
                t.WorkflowInstance.WorkflowDefinitionId,
                t.WorkflowInstance.WorkflowDefinition.Code,
                t.WorkflowInstance.WorkflowDefinition.Name,
                t.Title,
                t.Status,
                t.AssignedRole != null ? t.AssignedRole.Name : null,
                t.CompletedByUserId ?? t.AssignedToUserId,
                t.CompletedByUser != null
                    ? t.CompletedByUser.FullName
                    : (t.AssignedToUser != null ? t.AssignedToUser.FullName : null),
                t.CompletedByUser != null
                    ? t.CompletedByUser.Email
                    : (t.AssignedToUser != null ? t.AssignedToUser.Email : null),
                t.DueAtUtc!.Value,
                t.CompletedAtUtc,
                t.StepExecution.IsSlaBreached,
                t.StepExecution.AttemptNumber))
            .ToListAsync(cancellationToken);

        var evaluated = rows
            .Select(r => EvaluateTask(r, nowUtc, warningHorizonUtc))
            .ToList();

        var totalTracked = evaluated.Count;
        var finalized = evaluated.Where(x => x.IsFinalized).ToList();
        var withinSla = finalized.Count(x => x.IsWithinSla);
        var breached = evaluated.Count(x => x.IsBreached);
        var currentlyOverdue = evaluated.Count(x => x.IsCurrentlyOverdue);
        var atRisk = evaluated.Count(x => x.IsAtRisk);

        var compliancePct = finalized.Count > 0
            ? Math.Round(withinSla * 100.0 / finalized.Count, 2)
            : 0.0;

        var overdueDurations = evaluated
            .Where(x => x.OverdueDurationMs.HasValue && x.OverdueDurationMs.Value > 0)
            .Select(x => (double)x.OverdueDurationMs!.Value)
            .ToList();
        double? avgOverdueMs = overdueDurations.Count > 0
            ? Math.Round(overdueDurations.Average(), 2)
            : null;

        var summary = new SlaSummaryMetricsDto(
            totalTracked,
            finalized.Count,
            withinSla,
            breached,
            currentlyOverdue,
            atRisk,
            compliancePct,
            avgOverdueMs,
            "CompletedWithinSlaCount / FinalizedTrackedTasks (Approved + Rejected + Expired)",
            warningMinutes);

        var dailyTrends = evaluated
            .GroupBy(x => x.Row.DueAtUtc.UtcDateTime.Date)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var fin = g.Count(x => x.IsFinalized);
                var ok = g.Count(x => x.IsFinalized && x.IsWithinSla);
                var br = g.Count(x => x.IsBreached);
                var pct = fin > 0 ? Math.Round(ok * 100.0 / fin, 2) : 0.0;
                return new SlaDailyTrendDto(g.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), g.Count(), ok, br, pct);
            })
            .ToList();

        var workflowPerf = evaluated
            .GroupBy(x => new { x.Row.WorkflowDefinitionId, x.Row.WorkflowCode, x.Row.WorkflowName })
            .Select(g =>
            {
                var fin = g.Count(x => x.IsFinalized);
                var ok = g.Count(x => x.IsFinalized && x.IsWithinSla);
                var br = g.Count(x => x.IsBreached);
                var od = g.Count(x => x.IsCurrentlyOverdue);
                var ar = g.Count(x => x.IsAtRisk);
                var pct = fin > 0 ? Math.Round(ok * 100.0 / fin, 2) : 0.0;
                var durs = g.Where(x => x.OverdueDurationMs > 0).Select(x => (double)x.OverdueDurationMs!.Value).ToList();
                return new WorkflowSlaPerformanceDto(
                    g.Key.WorkflowDefinitionId,
                    g.Key.WorkflowCode,
                    g.Key.WorkflowName,
                    g.Count(),
                    fin,
                    ok,
                    br,
                    od,
                    ar,
                    pct,
                    durs.Count > 0 ? Math.Round(durs.Average(), 2) : null);
            })
            .OrderByDescending(w => w.BreachedCount)
            .ThenBy(w => w.WorkflowCode)
            .ToList();

        var approverPerf = evaluated
            .GroupBy(x => new
            {
                x.Row.ApproverUserId,
                Name = string.IsNullOrWhiteSpace(x.Row.ApproverName) ? "Unassigned (Role Queue)" : x.Row.ApproverName!,
                x.Row.ApproverEmail
            })
            .Select(g =>
            {
                var fin = g.Count(x => x.IsFinalized);
                var ok = g.Count(x => x.IsFinalized && x.IsWithinSla);
                var br = g.Count(x => x.IsBreached);
                var od = g.Count(x => x.IsCurrentlyOverdue);
                var pct = fin > 0 ? Math.Round(ok * 100.0 / fin, 2) : 0.0;
                var durs = g.Where(x => x.OverdueDurationMs > 0).Select(x => (double)x.OverdueDurationMs!.Value).ToList();
                return new ApproverSlaPerformanceDto(
                    g.Key.ApproverUserId,
                    g.Key.Name,
                    g.Key.ApproverEmail,
                    g.Count(),
                    fin,
                    ok,
                    br,
                    od,
                    pct,
                    durs.Count > 0 ? Math.Round(durs.Average(), 2) : null);
            })
            .OrderByDescending(a => a.BreachedCount)
            .ThenByDescending(a => a.HandledTasks)
            .ToList();

        var details = evaluated
            .OrderBy(x => x.UrgencyRank)
            .ThenBy(x => x.Row.DueAtUtc)
            .Take(100)
            .Select(x => new SlaTaskDetailDto(
                x.Row.TaskId,
                x.Row.WorkflowInstanceId,
                x.Row.WorkflowCode,
                x.Row.WorkflowName,
                x.Row.TaskTitle,
                x.Row.Status,
                x.Row.AssignedRoleName,
                x.Row.ApproverUserId,
                x.Row.ApproverName,
                x.Row.ApproverEmail,
                x.Row.DueAtUtc,
                x.Row.CompletedAtUtc,
                x.SlaState,
                x.OverdueDurationMs,
                x.Row.AttemptNumber))
            .ToList();

        var approvers = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.IsActive && (u.Role.Name == SystemRoles.Approver || u.Role.Name == SystemRoles.Admin))
            .OrderBy(u => u.FullName)
            .Select(u => new ApproverOptionDto(u.Id, u.FullName, u.Email))
            .ToListAsync(cancellationToken);

        return EngineServiceResult<AdvancedSlaReportDto>.Success(new AdvancedSlaReportDto(
            nowUtc,
            summary,
            dailyTrends,
            workflowPerf,
            approverPerf,
            details,
            approvers));
    }

    public string GenerateCsv(AdvancedSlaReportDto report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("TaskId,WorkflowInstanceId,WorkflowCode,WorkflowName,TaskTitle,Status,AssignedRole,ApproverName,ApproverEmail,DueAtUtc,CompletedAtUtc,SlaState,OverdueDurationMs,AttemptNumber");

        foreach (var item in report.TaskDetails)
        {
            sb.Append(EscapeCsvCell(item.TaskId.ToString())).Append(',')
              .Append(EscapeCsvCell(item.WorkflowInstanceId.ToString())).Append(',')
              .Append(EscapeCsvCell(item.WorkflowCode)).Append(',')
              .Append(EscapeCsvCell(item.WorkflowName)).Append(',')
              .Append(EscapeCsvCell(item.TaskTitle)).Append(',')
              .Append(EscapeCsvCell(item.Status.ToString())).Append(',')
              .Append(EscapeCsvCell(item.AssignedRoleName ?? string.Empty)).Append(',')
              .Append(EscapeCsvCell(item.ApproverName ?? "Unassigned")).Append(',')
              .Append(EscapeCsvCell(item.ApproverEmail ?? string.Empty)).Append(',')
              .Append(EscapeCsvCell(item.DueAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))).Append(',')
              .Append(EscapeCsvCell(item.CompletedAtUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? string.Empty)).Append(',')
              .Append(EscapeCsvCell(item.SlaState)).Append(',')
              .Append(item.OverdueDurationMs?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(',')
              .Append(item.AttemptNumber.ToString(CultureInfo.InvariantCulture))
              .AppendLine();
        }

        return sb.ToString();
    }

    // Neutralizes Excel/Google Sheets formula injection (=, +, -, @, Tab, CR) while wrapping fields RFC-4180 safely.
    public static string EscapeCsvCell(string? raw)
    {
        var value = raw ?? string.Empty;
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        var escaped = value.Replace("\"", "\"\"");
        return $"\"{escaped}\"";
    }

    private static EvaluatedTask EvaluateTask(ProjectedTaskRow row, DateTimeOffset nowUtc, DateTimeOffset warningHorizonUtc)
    {
        var isOpen = row.Status is HumanTaskStatus.Pending or HumanTaskStatus.Claimed;
        var isFinalized = row.Status is HumanTaskStatus.Approved or HumanTaskStatus.Rejected or HumanTaskStatus.Expired;
        var effectiveEnd = row.CompletedAtUtc ?? nowUtc;
        var overdueMs = effectiveEnd > row.DueAtUtc
            ? (long?)(long)(effectiveEnd - row.DueAtUtc).TotalMilliseconds
            : null;

        var isCurrentlyOverdue = isOpen && row.DueAtUtc < nowUtc;
        var isAtRisk = isOpen && row.DueAtUtc >= nowUtc && row.DueAtUtc <= warningHorizonUtc;
        var isBreached = row.StepIsSlaBreached
            || row.Status == HumanTaskStatus.Expired
            || (row.CompletedAtUtc.HasValue && row.CompletedAtUtc.Value > row.DueAtUtc)
            || isCurrentlyOverdue;

        var isWithinSla = isFinalized && !isBreached;
        var state = isCurrentlyOverdue
            ? "Overdue"
            : isBreached
                ? "Breached"
                : isAtRisk
                    ? "AtRisk"
                    : isFinalized
                        ? "Met"
                        : "OnTrack";

        var rank = state switch
        {
            "Overdue" => 0,
            "AtRisk" => 1,
            "Breached" => 2,
            "OnTrack" => 3,
            _ => 4
        };

        return new EvaluatedTask(row, isFinalized, isWithinSla, isBreached, isCurrentlyOverdue, isAtRisk, overdueMs, state, rank);
    }

    private sealed record ProjectedTaskRow(
        Guid TaskId,
        Guid WorkflowInstanceId,
        Guid WorkflowDefinitionId,
        string WorkflowCode,
        string WorkflowName,
        string TaskTitle,
        HumanTaskStatus Status,
        string? AssignedRoleName,
        Guid? ApproverUserId,
        string? ApproverName,
        string? ApproverEmail,
        DateTimeOffset DueAtUtc,
        DateTimeOffset? CompletedAtUtc,
        bool StepIsSlaBreached,
        int AttemptNumber
    );

    private sealed record EvaluatedTask(
        ProjectedTaskRow Row,
        bool IsFinalized,
        bool IsWithinSla,
        bool IsBreached,
        bool IsCurrentlyOverdue,
        bool IsAtRisk,
        long? OverdueDurationMs,
        string SlaState,
        int UrgencyRank
    );
}
