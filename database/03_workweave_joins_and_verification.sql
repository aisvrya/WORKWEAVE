-- ============================================================================
-- WORKWEAVE SQL Joins, Filtering, Grouping, Execution Plans & Verification
-- Non-Destructive Read-Only Queries + Procedure Verification
-- ============================================================================

-- 1. INNER JOIN + GROUP BY + HAVING + BETWEEN + LIKE + IN
SELECT
    wd.Code AS WorkflowCode,
    wi.Status,
    COUNT(wi.Id) AS InstanceCount,
    MIN(wi.CreatedAtUtc) AS FirstSubmittedUtc,
    MAX(wi.CreatedAtUtc) AS LastSubmittedUtc
FROM dbo.WorkflowInstances AS wi
INNER JOIN dbo.WorkflowDefinitions AS wd
    ON wd.Id = wi.WorkflowDefinitionId
WHERE wi.Status IN ('Completed', 'WaitingForApproval', 'WaitingForRevision', 'Rejected')
  AND wd.Name LIKE '%Leave%'
  AND wi.CreatedAtUtc BETWEEN DATEADD(DAY, -90, SYSUTCDATETIME()) AND SYSUTCDATETIME()
GROUP BY wd.Code, wi.Status
HAVING COUNT(wi.Id) >= 1
ORDER BY InstanceCount DESC;

-- 2. LEFT JOIN: All workflow definitions including definitions with zero executions
SELECT
    wd.Code,
    wd.Name,
    COUNT(wi.Id) AS ExecutionCount
FROM dbo.WorkflowDefinitions AS wd
LEFT JOIN dbo.WorkflowInstances AS wi
    ON wi.WorkflowDefinitionId = wd.Id
GROUP BY wd.Code, wd.Name
ORDER BY ExecutionCount DESC, wd.Code ASC;

-- 3. RIGHT JOIN: All roles mapped against currently assigned pending human tasks
SELECT
    r.Name AS RoleName,
    COUNT(ht.Id) AS PendingTaskCount
FROM dbo.HumanTasks AS ht
RIGHT JOIN dbo.Roles AS r
    ON r.Id = ht.AssignedRoleId
   AND ht.Status IN ('Pending', 'Claimed')
GROUP BY r.Name
ORDER BY PendingTaskCount DESC;

-- 4. FULL OUTER JOIN: Reconcile started workflow instances vs completed step executions by user
SELECT
    COALESCE(uStarted.Email, uExec.Email) AS UserEmail,
    COUNT(DISTINCT wi.Id) AS InstancesStarted,
    COUNT(DISTINCT se.Id) AS StepsExecuted
FROM dbo.WorkflowInstances AS wi
INNER JOIN dbo.Users AS uStarted
    ON uStarted.Id = wi.StartedByUserId
FULL OUTER JOIN (
    dbo.StepExecutions AS se
    INNER JOIN dbo.Users AS uExec
        ON uExec.Id = se.ExecutedByUserId
)
    ON uStarted.Id = uExec.Id
GROUP BY COALESCE(uStarted.Email, uExec.Email)
HAVING COUNT(DISTINCT wi.Id) > 0 OR COUNT(DISTINCT se.Id) > 0;

-- 5. Verify Views, UDF, Inline TVF & Stored Procedure
SELECT TOP (20) * FROM dbo.vw_WorkflowExecutionSummary ORDER BY TotalInstances DESC;
SELECT TOP (20) * FROM dbo.vw_PendingHumanTasks ORDER BY CreatedAtUtc DESC;
SELECT dbo.fn_CalculateSlaBreachRatePercent(3, 30) AS SampleBreachRatePercent;
SELECT * FROM dbo.tvf_GetWorkflowBottlenecksByCode(N'LEAVE_DRAFT') ORDER BY AvgDurationMs DESC;
EXEC dbo.usp_GetWorkflowLatencySummary @WorkflowCode = NULL;

-- 6. Execution Plan / Index Efficiency Check (run interactively in SSMS / Azure Data Studio)
-- SET STATISTICS IO ON;
-- SET SHOWPLAN_ALL ON;
-- SELECT Id, WorkflowDefinitionId, Status FROM dbo.WorkflowInstances WHERE Status = 'WaitingForApproval';
-- SET SHOWPLAN_ALL OFF;
