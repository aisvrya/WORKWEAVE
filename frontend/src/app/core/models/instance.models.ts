import { GeneratedFormField } from './ai-workflow.models';
import { WorkflowStepType } from './workflow.models';

export type WorkflowInstanceStatus =
  | 'Pending'
  | 'Running'
  | 'WaitingForApproval'
  | 'WaitingForRevision'
  | 'Completed'
  | 'Rejected'
  | 'Failed'
  | 'Cancelled';

export type WorkflowPriority = 'Low' | 'Normal' | 'High' | 'Critical';

export type StepExecutionStatus =
  | 'Pending'
  | 'InProgress'
  | 'WaitingForHuman'
  | 'WaitingForRevision'
  | 'Completed'
  | 'Approved'
  | 'Rejected'
  | 'Skipped'
  | 'Failed'
  | 'TimedOut';

export interface StartWorkflowInstanceRequest {
  workflowDefinitionId: string;
  correlationKey?: string | null;
  priority: WorkflowPriority;
  inputPayload?: unknown;
  inputPayloadJson?: string | null;
  attachmentIds?: string[] | null;
}

export interface WorkflowInstanceSummary {
  id: string;
  workflowDefinitionId: string;
  workflowCode: string;
  workflowName: string;
  workflowVersionId: string;
  versionNumber: number;
  currentStepId: string | null;
  currentStepKey: string | null;
  currentStepName: string | null;
  correlationKey: string | null;
  status: WorkflowInstanceStatus;
  priority: WorkflowPriority;
  startedByUserId: string;
  outcomeReason: string | null;
  createdAtUtc: string;
  startedAtUtc: string | null;
  dueAtUtc: string | null;
  completedAtUtc: string | null;
  lastUpdatedAtUtc: string;
}

export interface StepExecutionDto {
  id: string;
  workflowStepId: string;
  stepKey: string;
  stepName: string;
  stepType: WorkflowStepType;
  attemptNumber: number;
  status: StepExecutionStatus;
  executedByUserId: string | null;
  takenTransitionId: string | null;
  inputDataJson: string | null;
  outputDataJson: string | null;
  errorMessage: string | null;
  durationMs: number | null;
  isSlaBreached: boolean;
  startedAtUtc: string;
  completedAtUtc: string | null;
}

export interface WorkflowEventLogDto {
  id: string;
  eventType: string;
  actorUserId: string | null;
  stepExecutionId: string | null;
  humanTaskId: string | null;
  stepKey: string | null;
  fromStepKey: string | null;
  toStepKey: string | null;
  summary: string;
  detailsJson: string | null;
  occurredAtUtc: string;
  recordedAtUtc: string;
}

export interface WorkflowInstanceDetail extends WorkflowInstanceSummary {
  inputPayloadJson: string | null;
  contextDataJson: string | null;
  stepExecutions: StepExecutionDto[];
  eventLogs: WorkflowEventLogDto[];
}

export interface RevisionContext {
  instanceId: string;
  workflowDefinitionId: string;
  workflowCode: string;
  workflowName: string;
  versionNumber: number;
  correlationKey: string | null;
  priority: WorkflowPriority;
  status: WorkflowInstanceStatus;
  currentStepKey: string | null;
  currentStepName: string | null;
  revisionNotes: string | null;
  currentInputPayloadJson: string | null;
  formFields: GeneratedFormField[];
  dueAtUtc: string | null;
  lastUpdatedAtUtc: string;
}

export interface ReviseWorkflowInstanceRequest {
  inputPayload?: unknown;
  inputPayloadJson?: string | null;
  revisionComment?: string | null;
  attachmentIds?: string[] | null;
}
