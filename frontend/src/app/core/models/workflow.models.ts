export type WorkflowVersionStatus = 'Draft' | 'Published' | 'Archived';

export type WorkflowStepType =
  | 'Start'
  | 'AutomatedTask'
  | 'HumanApproval'
  | 'Decision'
  | 'Notification'
  | 'End'
  | 'EmployeeRevision';

export type TransitionTriggerType =
  | 'Sequential'
  | 'Conditional'
  | 'OnApproved'
  | 'OnRejected'
  | 'OnTimeout';

export interface CreateWorkflowStepRequest {
  stepKey: string;
  name: string;
  description?: string | null;
  stepType: WorkflowStepType;
  sequenceOrder: number;
  assignedRoleId?: string | null;
  slaMinutes?: number | null;
  requiresApproval: boolean;
  allowRejection: boolean;
  configurationJson?: string | null;
  positionX: number;
  positionY: number;
}

export interface CreateWorkflowTransitionRequest {
  fromStepKey: string;
  toStepKey: string;
  name?: string | null;
  triggerType: TransitionTriggerType;
  conditionExpression?: string | null;
  priority: number;
  isDefault: boolean;
}

export interface CreateWorkflowVersionRequest {
  changeNotes?: string | null;
  defaultSlaMinutes?: number | null;
  steps: CreateWorkflowStepRequest[];
  transitions?: CreateWorkflowTransitionRequest[];
}

export interface CreateWorkflowRequest {
  code: string;
  name: string;
  description?: string | null;
  category?: string | null;
  initialVersion?: CreateWorkflowVersionRequest | null;
}

export interface WorkflowDefinitionSummary {
  id: string;
  code: string;
  name: string;
  description: string | null;
  category: string | null;
  isActive: boolean;
  createdByUserId: string;
  createdAtUtc: string;
  updatedAtUtc: string | null;
  latestVersionNumber: number | null;
  publishedVersionNumber: number | null;
  publishedVersionId: string | null;
  versionCount: number;
}

export interface WorkflowStepDto {
  id: string;
  stepKey: string;
  name: string;
  description: string | null;
  stepType: WorkflowStepType;
  sequenceOrder: number;
  assignedRoleId: string | null;
  assignedRoleName: string | null;
  slaMinutes: number | null;
  requiresApproval: boolean;
  allowRejection: boolean;
  configurationJson: string | null;
  positionX: number;
  positionY: number;
  createdAtUtc: string;
}

export interface WorkflowTransitionDto {
  id: string;
  fromStepId: string;
  fromStepKey: string;
  toStepId: string;
  toStepKey: string;
  name: string | null;
  triggerType: TransitionTriggerType;
  conditionExpression: string | null;
  priority: number;
  isDefault: boolean;
  createdAtUtc: string;
}

export interface WorkflowVersionDetail {
  id: string;
  workflowDefinitionId: string;
  versionNumber: number;
  status: WorkflowVersionStatus;
  changeNotes: string | null;
  defaultSlaMinutes: number | null;
  createdByUserId: string;
  createdAtUtc: string;
  publishedAtUtc: string | null;
  archivedAtUtc: string | null;
  steps: WorkflowStepDto[];
  transitions: WorkflowTransitionDto[];
}

export interface WorkflowDefinitionDetail {
  id: string;
  code: string;
  name: string;
  description: string | null;
  category: string | null;
  isActive: boolean;
  createdByUserId: string;
  createdAtUtc: string;
  updatedAtUtc: string | null;
  versions: WorkflowVersionDetail[];
}
