import { CreateWorkflowRequest } from './workflow.models';

export type AiFieldType = 'string' | 'number' | 'boolean' | 'date' | 'select' | 'file';

export type AiGenerationMode = 'GenerativeAi' | 'RuleBasedFallback';

export interface GenerateWorkflowDraftRequest {
  description: string;
  workflowCodeHint?: string | null;
  categoryHint?: string | null;
  defaultSlaMinutes?: number | null;
}

export interface GeneratedFormValidation {
  required: boolean;
  min?: number | null;
  max?: number | null;
  minLength?: number | null;
  maxLength?: number | null;
  pattern?: string | null;
}

export interface GeneratedFormField {
  key: string;
  label: string;
  type: AiFieldType;
  validation: GeneratedFormValidation;
  options?: string[] | null;
  defaultValue?: string | null;
  description?: string | null;
  allowMultiple?: boolean | null;
  allowedExtensions?: string[] | null;
  maxFileSizeBytes?: number | null;
  maxFiles?: number | null;
}

export interface GraphValidationResult {
  isValid: boolean;
  errors: string[];
}

export interface AiGenerationProvenance {
  providerUsed: string;
  generationMode: AiGenerationMode;
  isGenerativeAi: boolean;
  fallbackUsed: boolean;
  modelUsed: string | null;
}

export interface GeneratedWorkflowDraftResponse {
  draft: CreateWorkflowRequest;
  formFields: GeneratedFormField[];
  validation: GraphValidationResult;
  provenance: AiGenerationProvenance;
  warnings: string[];
}
