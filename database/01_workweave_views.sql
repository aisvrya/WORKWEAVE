-- ============================================================================
-- WORKWEAVE Database Views (Non-Destructive, Repeatable T-SQL)
-- Target Database: WorkWeaveDb (SQL Server 2022)
-- ============================================================================

CREATE OR ALTER VIEW dbo.vw_WorkflowExecutionSummary
AS
SELECT
    d.Id AS WorkflowDefinitionId,
    d.Code AS WorkflowCode,
    d.Name AS WorkflowName,
    d.Category,
    d.IsActive,
    COUNT(i.Id) AS TotalInstances,
    SUM(CASE WHEN i.Status = 'Completed' THEN 1 ELSE 0 END) AS CompletedCount,
    SUM(CASE WHEN i.Status = 'WaitingForApproval' THEN 1 ELSE 0 END) AS WaitingForApprovalCount,
    SUM(CASE WHEN i.Status = 'WaitingForRevision' THEN 1 ELSE 0 END) AS WaitingForRevisionCount,
    SUM(CASE WHEN i.Status = 'Rejected' THEN 1 ELSE 0 END) AS RejectedCount,
    AVG(
        CASE
            WHEN i.CompletedAtUtc IS NOT NULL AND i.StartedAtUtc IS NOT NULL
                THEN CAST(DATEDIFF_BIG(MILLISECOND, i.StartedAtUtc, i.CompletedAtUtc) AS FLOAT)
            ELSE NULL
        END
    ) AS AvgCompletionTimeMs
FROM dbo.WorkflowDefinitions AS d
LEFT JOIN dbo.WorkflowInstances AS i
    ON i.WorkflowDefinitionId = d.Id
GROUP BY
    d.Id,
    d.Code,
    d.Name,
    d.Category,
    d.IsActive;
GO

CREATE OR ALTER VIEW dbo.vw_PendingHumanTasks
AS
SELECT
    ht.Id AS TaskId,
    ht.Title,
    ht.Status AS TaskStatus,
    ht.DueAtUtc,
    se.IsSlaBreached,
    ht.CreatedAtUtc,
    d.Code AS WorkflowCode,
    d.Name AS WorkflowName,
    i.CorrelationKey,
    r.Name AS AssignedRoleName,
    assignee.Email AS AssignedToEmail,
    starter.Email AS StartedByEmail
FROM dbo.HumanTasks AS ht
INNER JOIN dbo.StepExecutions AS se
    ON se.Id = ht.StepExecutionId
INNER JOIN dbo.WorkflowInstances AS i
    ON i.Id = ht.WorkflowInstanceId
INNER JOIN dbo.WorkflowDefinitions AS d
    ON d.Id = i.WorkflowDefinitionId
INNER JOIN dbo.Roles AS r
    ON r.Id = ht.AssignedRoleId
INNER JOIN dbo.Users AS starter
    ON starter.Id = i.StartedByUserId
LEFT JOIN dbo.Users AS assignee
    ON assignee.Id = ht.AssignedToUserId
WHERE ht.Status IN ('Pending', 'Claimed');
GO
