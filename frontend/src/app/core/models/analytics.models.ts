import { WorkflowInstanceStatus } from './instance.models';
import { WorkflowStepType } from './workflow.models';

export interface AnalyticsFilterParams {
  workflowDefinitionId?: string;
  fromUtc?: string;
  toUtc?: string;
  status?: WorkflowInstanceStatus | '';
}

export interface WorkflowAnalyticsSummary {
  totalInstances: number;
  pendingCount: number;
  runningCount: number;
  waitingForApprovalCount: number;
  waitingForRevisionCount: number;
  completedCount: number;
  rejectedCount: number;
  failedCount: number;
  cancelledCount: number;
  averageCompletionTimeMs: number | null;
  completionRatePercent: number;
  slaBreachCount: number;
  slaBreachedInstanceCount: number;
  slaBreachPercentage: number;
  reworkCount: number;
}

export interface StepBottleneck {
  rank: number;
  workflowDefinitionId: string | null;
  workflowCode: string | null;
  stepKey: string;
  stepName: string;
  stepType: WorkflowStepType;
  executionCount: number;
  completedCount: number;
  averageDurationMs: number | null;
  minDurationMs: number | null;
  maxDurationMs: number | null;
  slaBreachCount: number;
  reworkCount: number;
}

export interface WorkflowBreakdown {
  workflowDefinitionId: string;
  workflowCode: string;
  workflowName: string;
  totalInstances: number;
  completedCount: number;
  completionRatePercent: number;
  slaBreachCount: number;
  reworkCount: number;
}

export interface ExecutionPath {
  path: string;
  steps: string[];
  frequency: number;
  percentage: number;
}

export interface AnalyticsOverview {
  accessibleWorkflowCount: number;
  summary: WorkflowAnalyticsSummary;
  topBottlenecks: StepBottleneck[];
  workflowBreakdowns: WorkflowBreakdown[];
}

export interface WorkflowDetailAnalytics {
  workflowDefinitionId: string;
  workflowCode: string;
  workflowName: string;
  summary: WorkflowAnalyticsSummary;
  stepMetrics: StepBottleneck[];
  frequentPaths: ExecutionPath[];
}

export interface WorkflowBottlenecks {
  workflowDefinitionId: string;
  workflowCode: string;
  workflowName: string;
  bottlenecks: StepBottleneck[];
}

export interface ProcessGraphNode {
  stepKey: string;
  stepName: string;
  stepType: WorkflowStepType;
  executionCount: number;
  averageDurationMs: number | null;
  slaBreachCount: number;
  reworkCount: number;
}

export interface ProcessGraphEdge {
  sourceStepKey: string;
  targetStepKey: string;
  frequency: number;
  percentageOfTransitions: number;
  averageSourceDurationMs: number | null;
}

export interface ProcessGraph {
  workflowDefinitionId: string;
  workflowCode: string;
  workflowName: string;
  totalInstancesAnalyzed: number;
  nodes: ProcessGraphNode[];
  edges: ProcessGraphEdge[];
}

export interface StepRework {
  stepKey: string;
  stepName: string;
  totalExecutions: number;
  reworkCount: number;
  maxAttemptNumber: number;
  reworkRatePercent: number;
}

export interface WorkflowReworkReport {
  workflowDefinitionId: string;
  workflowCode: string;
  workflowName: string;
  totalInstances: number;
  instancesWithReworkCount: number;
  reworkRatePercent: number;
  totalReworkExecutions: number;
  steps: StepRework[];
}

export type HumanTaskStatusFilter = 'Pending' | 'Claimed' | 'Approved' | 'Rejected' | 'Expired';
export type SlaState = 'Overdue' | 'AtRisk' | 'Breached' | 'OnTrack' | 'Met';

export interface SlaReportFilterParams {
  workflowDefinitionId?: string;
  approverUserId?: string;
  taskStatus?: HumanTaskStatusFilter | '';
  fromUtc?: string;
  toUtc?: string;
  warningThresholdMinutes?: number;
}

export interface SlaSummaryMetrics {
  totalTrackedTasks: number;
  finalizedTrackedTasks: number;
  completedWithinSlaCount: number;
  breachedTasksCount: number;
  currentlyOverdueCount: number;
  atRiskTasksCount: number;
  slaCompliancePercentage: number;
  averageOverdueDurationMs: number | null;
  complianceDenominatorDefinition: string;
  warningThresholdMinutes: number;
}

export interface SlaDailyTrend {
  dateUtc: string;
  trackedCount: number;
  withinSlaCount: number;
  breachedCount: number;
  compliancePercentage: number;
}

export interface WorkflowSlaPerformance {
  workflowDefinitionId: string;
  workflowCode: string;
  workflowName: string;
  trackedTasks: number;
  finalizedTasks: number;
  withinSlaCount: number;
  breachedCount: number;
  overdueCount: number;
  atRiskCount: number;
  compliancePercentage: number;
  averageOverdueDurationMs: number | null;
}

export interface ApproverOption {
  userId: string;
  fullName: string;
  email: string;
}

export interface ApproverSlaPerformance {
  approverUserId: string | null;
  approverName: string;
  approverEmail: string | null;
  handledTasks: number;
  finalizedTasks: number;
  withinSlaCount: number;
  breachedCount: number;
  overdueCount: number;
  compliancePercentage: number;
  averageOverdueDurationMs: number | null;
}

export interface SlaTaskDetail {
  taskId: string;
  workflowInstanceId: string;
  workflowCode: string;
  workflowName: string;
  taskTitle: string;
  status: string;
  assignedRoleName: string | null;
  approverUserId: string | null;
  approverName: string | null;
  approverEmail: string | null;
  dueAtUtc: string;
  completedAtUtc: string | null;
  slaState: SlaState;
  overdueDurationMs: number | null;
  attemptNumber: number;
}

export interface AdvancedSlaReport {
  generatedAtUtc: string;
  summary: SlaSummaryMetrics;
  dailyTrends: SlaDailyTrend[];
  workflowPerformance: WorkflowSlaPerformance[];
  approverPerformance: ApproverSlaPerformance[];
  taskDetails: SlaTaskDetail[];
  availableApprovers: ApproverOption[];
}
