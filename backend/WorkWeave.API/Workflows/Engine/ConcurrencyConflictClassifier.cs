using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace WorkWeave.API.Workflows.Engine;

/// <summary>
/// Classifies optimistic concurrency failures and narrow duplicate-step/task unique-index
/// race exceptions so concurrent workflow transitions map to HTTP 409 Conflict without
/// masking unrelated database constraint or storage errors.
/// </summary>
public static class ConcurrencyConflictClassifier
{
    public static bool IsWorkflowConcurrencyConflict(Exception exception)
    {
        if (exception is DbUpdateConcurrencyException)
        {
            return true;
        }

        if (exception is not DbUpdateException dbUpdateException || dbUpdateException.InnerException is null)
        {
            return false;
        }

        var inner = dbUpdateException.InnerException;
        var message = inner.Message;

        if (inner is SqlException sqlEx && (sqlEx.Number == 2601 || sqlEx.Number == 2627))
        {
            return ReferencesStepOrTaskConcurrencyIndex(message);
        }

        // Support SQLite relational integration tests without taking a direct Microsoft.Data.Sqlite reference.
        if (string.Equals(inner.GetType().Name, "SqliteException", StringComparison.Ordinal)
            && message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
        {
            return message.Contains("StepExecutions", StringComparison.OrdinalIgnoreCase)
                || message.Contains("HumanTasks", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static bool ReferencesStepOrTaskConcurrencyIndex(string message) =>
        message.Contains("IX_StepExecutions_Instance_Step_Attempt", StringComparison.OrdinalIgnoreCase)
        || message.Contains("IX_HumanTasks_StepExecutionId", StringComparison.OrdinalIgnoreCase);
}
