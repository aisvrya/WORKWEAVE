-- ============================================================================
-- WORKWEAVE User-Defined Functions & Stored Procedures (Repeatable T-SQL)
-- Target Database: WorkWeaveDb (SQL Server 2022)
-- ============================================================================

CREATE OR ALTER FUNCTION dbo.fn_CalculateSlaBreachRatePercent
(
    @BreachedCount INT,
    @TotalCount INT
)
RETURNS DECIMAL(5, 2)
AS
BEGIN
    IF @TotalCount IS NULL OR @TotalCount <= 0
        RETURN 0.00;

    RETURN CAST(
        ROUND((CAST(@BreachedCount AS DECIMAL(10, 2)) * 100.0) / @TotalCount, 2)
        AS DECIMAL(5, 2)
    );
END;
GO

CREATE OR ALTER FUNCTION dbo.tvf_GetWorkflowBottlenecksByCode
(
    @WorkflowCode NVARCHAR(64)
)
RETURNS TABLE
AS
RETURN
(
    SELECT
        ws.StepKey,
        ws.Name AS StepName,
        ws.StepType,
        COUNT(se.Id) AS ExecutionCount,
        AVG(CAST(se.DurationMs AS FLOAT)) AS AvgDurationMs,
        MIN(se.DurationMs) AS MinDurationMs,
        MAX(se.DurationMs) AS MaxDurationMs,
        SUM(CASE WHEN se.AttemptNumber > 1 THEN 1 ELSE 0 END) AS ReworkCount
    FROM dbo.StepExecutions AS se
    INNER JOIN dbo.WorkflowInstances AS wi
        ON wi.Id = se.WorkflowInstanceId
    INNER JOIN dbo.WorkflowDefinitions AS wd
        ON wd.Id = wi.WorkflowDefinitionId
    INNER JOIN dbo.WorkflowSteps AS ws
        ON ws.Id = se.WorkflowStepId
    WHERE wd.Code = @WorkflowCode
    GROUP BY ws.StepKey, ws.Name, ws.StepType
);
GO

CREATE OR ALTER PROCEDURE dbo.usp_GetWorkflowLatencySummary
    @WorkflowCode NVARCHAR(64) = NULL,
    @FromUtc DATETIMEOFFSET = NULL,
    @ToUtc DATETIMEOFFSET = NULL
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        wd.Code AS WorkflowCode,
        wd.Name AS WorkflowName,
        COUNT(DISTINCT wi.Id) AS InstanceCount,
        COUNT(DISTINCT CASE WHEN wi.Status = 'Completed' THEN wi.Id END) AS CompletedCount,
        COUNT(DISTINCT CASE WHEN se.IsSlaBreached = 1 THEN se.Id END) AS SlaBreachCount,
        dbo.fn_CalculateSlaBreachRatePercent(
            COUNT(DISTINCT CASE WHEN se.IsSlaBreached = 1 THEN wi.Id END),
            COUNT(DISTINCT wi.Id)
        ) AS SlaBreachedInstancePercent,
        AVG(CAST(se.DurationMs AS FLOAT)) AS AvgStepDurationMs
    FROM dbo.WorkflowDefinitions AS wd
    INNER JOIN dbo.WorkflowInstances AS wi
        ON wi.WorkflowDefinitionId = wd.Id
    LEFT JOIN dbo.StepExecutions AS se
        ON se.WorkflowInstanceId = wi.Id
    WHERE (@WorkflowCode IS NULL OR wd.Code = @WorkflowCode)
      AND (@FromUtc IS NULL OR wi.CreatedAtUtc >= @FromUtc)
      AND (@ToUtc IS NULL OR wi.CreatedAtUtc <= @ToUtc)
    GROUP BY wd.Code, wd.Name
    HAVING COUNT(DISTINCT wi.Id) > 0
    ORDER BY AvgStepDurationMs DESC;
END;
GO
