import { WorkflowInstanceStatus } from './instance.models';

export type HumanTaskStatus =
  | 'Pending'
  | 'Claimed'
  | 'Approved'
  | 'Rejected'
  | 'Expired'
  | 'Cancelled';

export interface TaskDecisionRequest {
  comment?: string | null;
}

export interface HumanTaskDto {
  id: string;
  workflowInstanceId: string;
  workflowCode: string;
  workflowName: string;
  stepExecutionId: string;
  stepKey: string;
  stepName: string;
  title: string;
  instructions: string | null;
  status: HumanTaskStatus;
  assignedRoleId: string | null;
  assignedRoleName: string | null;
  assignedToUserId: string | null;
  assignedToEmail: string | null;
  completedByUserId: string | null;
  decisionComment: string | null;
  allowRejection: boolean;
  isSlaBreached: boolean;
  createdAtUtc: string;
  claimedAtUtc: string | null;
  dueAtUtc: string | null;
  completedAtUtc: string | null;
}

export interface TaskActionResponse {
  task: HumanTaskDto;
  instanceStatus: WorkflowInstanceStatus;
  nextStepKey: string | null;
}
