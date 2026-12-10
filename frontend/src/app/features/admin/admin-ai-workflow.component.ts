import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormArray, FormBuilder, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import {
  AiFieldType,
  GeneratedFormField,
  GeneratedWorkflowDraftResponse,
  GraphValidationResult
} from '../../core/models/ai-workflow.models';
import { RoleDto } from '../../core/models/auth.models';
import {
  CreateWorkflowRequest,
  CreateWorkflowStepRequest,
  CreateWorkflowTransitionRequest,
  TransitionTriggerType,
  WorkflowStepType
} from '../../core/models/workflow.models';
import { parseApiError } from '../../core/services/api-error.util';
import { UsersApiService } from '../../core/services/users-api.service';
import { WeaveAiApiService } from '../../core/services/weave-ai-api.service';
import { WorkflowsApiService } from '../../core/services/workflows-api.service';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';

@Component({
  selector: 'app-admin-ai-workflow',
  standalone: true,
  imports: [
    ReactiveFormsModule,
    RouterLink,
    StatusBadgeComponent,
    LoadingStateComponent,
    ErrorBannerComponent
  ],
  templateUrl: './admin-ai-workflow.component.html',
  styleUrl: './admin-ai-workflow.component.css'
})
export class AdminAiWorkflowComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly router = inject(Router);
  private readonly weaveAiApi = inject(WeaveAiApiService);
  private readonly workflowsApi = inject(WorkflowsApiService);
  private readonly usersApi = inject(UsersApiService);

  readonly fieldTypes: AiFieldType[] = ['string', 'number', 'boolean', 'date', 'select'];
  readonly stepTypes: WorkflowStepType[] = [
    'Start',
    'AutomatedTask',
    'HumanApproval',
    'Decision',
    'Notification',
    'EmployeeRevision',
    'End'
  ];
  readonly triggerTypes: TransitionTriggerType[] = [
    'Sequential',
    'Conditional',
    'OnApproved',
    'OnRejected',
    'OnTimeout'
  ];

  readonly samplePrompts = [
    {
      label: 'Expense Over $1,000 + Rework',
      text: 'Expense reimbursement request with amount, department, and business justification. Requests over 1000 require manager approval within 24 hours; rejections return for revision and rework before completion.'
    },
    {
      label: 'HR Leave Approval + SLA',
      text: 'Employee leave request collecting startDate, days, and reason. Manager approval required within 2 days with SLA timeout escalation notification if overdue.'
    },
    {
      label: 'IT Access Provisioning',
      text: 'IT software and access provisioning workflow capturing system name, isUrgent flag, and justification, routed for Approver security sign-off with approval and rejection endpoints.'
    }
  ];

  readonly roles = signal<RoleDto[]>([]);
  readonly generating = signal(false);
  readonly saving = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly errorDetails = signal<string[]>([]);
  readonly statusMessage = signal<string | null>(null);
  readonly generatedResult = signal<GeneratedWorkflowDraftResponse | null>(null);
  readonly validationResult = signal<GraphValidationResult | null>(null);

  readonly hasDraft = computed(() => this.generatedResult() !== null);

  readonly promptForm = this.fb.group({
    description: this.fb.nonNullable.control('', [
      Validators.required,
      Validators.minLength(10),
      Validators.maxLength(4000)
    ]),
    workflowCodeHint: this.fb.control<string>('', [
      Validators.maxLength(64),
      Validators.pattern(/^[A-Za-z0-9_-]*$/)
    ]),
    categoryHint: this.fb.control<string>('', [Validators.maxLength(100)]),
    defaultSlaMinutes: this.fb.control<number | null>(null, [Validators.min(1)])
  });

  readonly metadataForm = this.fb.group({
    code: this.fb.nonNullable.control('', [
      Validators.required,
      Validators.maxLength(64),
      Validators.pattern(/^[A-Za-z0-9_-]+$/)
    ]),
    name: this.fb.nonNullable.control('', [Validators.required, Validators.maxLength(150)]),
    category: this.fb.control<string>(''),
    description: this.fb.control<string>(''),
    changeNotes: this.fb.control<string>(''),
    defaultSlaMinutes: this.fb.control<number | null>(1440)
  });

  readonly previewForm = this.fb.group({
    formFields: this.fb.array<FormGroup>([]),
    steps: this.fb.array<FormGroup>([]),
    transitions: this.fb.array<FormGroup>([])
  });

  get formFieldsArray(): FormArray<FormGroup> {
    return this.previewForm.controls.formFields;
  }

  get stepsArray(): FormArray<FormGroup> {
    return this.previewForm.controls.steps;
  }

  get transitionsArray(): FormArray<FormGroup> {
    return this.previewForm.controls.transitions;
  }

  ngOnInit(): void {
    this.usersApi.getRoles().subscribe({
      next: (roles) => this.roles.set(roles),
      error: () => this.roles.set([])
    });
  }

  applySamplePrompt(text: string): void {
    this.promptForm.controls.description.setValue(text);
    this.promptForm.controls.description.markAsDirty();
  }

  generateDraft(): void {
    if (this.promptForm.invalid) {
      this.promptForm.markAllAsTouched();
      return;
    }

    const raw = this.promptForm.getRawValue();
    this.generating.set(true);
    this.errorMessage.set(null);
    this.errorDetails.set([]);
    this.statusMessage.set('Generating structured workflow preview with WEAVE AI...');

    this.weaveAiApi
      .generateWorkflowDraft({
        description: raw.description.trim(),
        workflowCodeHint: raw.workflowCodeHint?.trim() || null,
        categoryHint: raw.categoryHint?.trim() || null,
        defaultSlaMinutes: raw.defaultSlaMinutes ? Number(raw.defaultSlaMinutes) : null
      })
      .pipe(finalize(() => this.generating.set(false)))
      .subscribe({
        next: (response) => {
          this.generatedResult.set(response);
          this.populateEditablePreview(response);
          this.validateEditedConfiguration();
          this.statusMessage.set(
            `Preview ready (${response.provenance.isGenerativeAi ? 'Generative AI' : 'Rule-Based Generation'} · ${response.provenance.providerUsed}). Review, edit if needed, and confirm to save as Draft.`
          );
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to generate AI workflow draft.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
          this.statusMessage.set(null);
        }
      });
  }

  addFormField(preset?: Partial<GeneratedFormField>): void {
    const idx = this.formFieldsArray.length + 1;
    this.formFieldsArray.push(
      this.fb.group({
        key: this.fb.nonNullable.control(preset?.key ?? `field_${idx}`, [Validators.required, Validators.maxLength(64)]),
        label: this.fb.nonNullable.control(preset?.label ?? `Field ${idx}`, [Validators.required, Validators.maxLength(120)]),
        type: this.fb.nonNullable.control<AiFieldType>(preset?.type ?? 'string'),
        required: this.fb.nonNullable.control(preset?.validation?.required ?? true),
        min: this.fb.control<number | null>(preset?.validation?.min ?? null),
        max: this.fb.control<number | null>(preset?.validation?.max ?? null),
        minLength: this.fb.control<number | null>(preset?.validation?.minLength ?? null),
        maxLength: this.fb.control<number | null>(preset?.validation?.maxLength ?? null),
        pattern: this.fb.control<string | null>(preset?.validation?.pattern ?? null),
        optionsCsv: this.fb.control<string>(preset?.options?.join(', ') ?? ''),
        defaultValue: this.fb.control<string | null>(preset?.defaultValue ?? null),
        description: this.fb.control<string | null>(preset?.description ?? null)
      })
    );
  }

  removeFormField(index: number): void {
    this.formFieldsArray.removeAt(index);
  }

  addStep(preset?: Partial<CreateWorkflowStepRequest>): void {
    const idx = this.stepsArray.length + 1;
    const stepType = preset?.stepType ?? 'AutomatedTask';
    this.stepsArray.push(
      this.fb.group({
        stepKey: this.fb.nonNullable.control(preset?.stepKey ?? `step_${idx}`, [Validators.required, Validators.maxLength(64)]),
        name: this.fb.nonNullable.control(preset?.name ?? `Step ${idx}`, [Validators.required, Validators.maxLength(150)]),
        stepType: this.fb.nonNullable.control<WorkflowStepType>(stepType),
        sequenceOrder: this.fb.nonNullable.control(preset?.sequenceOrder ?? idx),
        assignedRoleId: this.fb.control<string | null>(preset?.assignedRoleId ?? null),
        slaMinutes: this.fb.control<number | null>(preset?.slaMinutes ?? null),
        requiresApproval: this.fb.nonNullable.control(preset?.requiresApproval ?? stepType === 'HumanApproval'),
        allowRejection: this.fb.nonNullable.control(preset?.allowRejection ?? false),
        description: this.fb.control<string | null>(preset?.description ?? null)
      })
    );
  }

  removeStep(index: number): void {
    this.stepsArray.removeAt(index);
  }

  addTransition(preset?: Partial<CreateWorkflowTransitionRequest>): void {
    this.transitionsArray.push(
      this.fb.group({
        fromStepKey: this.fb.nonNullable.control(preset?.fromStepKey ?? '', [Validators.required]),
        toStepKey: this.fb.nonNullable.control(preset?.toStepKey ?? '', [Validators.required]),
        name: this.fb.control<string | null>(preset?.name ?? null),
        triggerType: this.fb.nonNullable.control<TransitionTriggerType>(preset?.triggerType ?? 'Sequential'),
        conditionExpression: this.fb.control<string | null>(preset?.conditionExpression ?? null),
        priority: this.fb.nonNullable.control(preset?.priority ?? 1),
        isDefault: this.fb.nonNullable.control(preset?.isDefault ?? false)
      })
    );
  }

  removeTransition(index: number): void {
    this.transitionsArray.removeAt(index);
  }

  validateEditedConfiguration(): GraphValidationResult {
    const errors: string[] = [];

    if (this.metadataForm.controls.code.invalid) {
      errors.push('Workflow code is required (letters, numbers, hyphens, or underscores only).');
    }
    if (this.metadataForm.controls.name.invalid) {
      errors.push('Workflow name is required.');
    }

    const fieldKeys = new Set<string>();
    this.formFieldsArray.controls.forEach((ctrl, i) => {
      const v = ctrl.getRawValue();
      const key = String(v['key'] ?? '').trim();
      const label = String(v['label'] ?? '').trim();
      if (!key) {
        errors.push(`Form field #${i + 1} must specify a key.`);
      } else if (fieldKeys.has(key.toLowerCase())) {
        errors.push(`Duplicate form field key '${key}'.`);
      } else {
        fieldKeys.add(key.toLowerCase());
      }

      if (!label) {
        errors.push(`Form field '${key || i + 1}' must specify a label.`);
      }

      const min = v['min'] as number | null;
      const max = v['max'] as number | null;
      if (min !== null && max !== null && Number(min) > Number(max)) {
        errors.push(`Form field '${key}': Min (${min}) cannot exceed Max (${max}).`);
      }

      const minLen = v['minLength'] as number | null;
      const maxLen = v['maxLength'] as number | null;
      if (minLen !== null && maxLen !== null && Number(minLen) > Number(maxLen)) {
        errors.push(`Form field '${key}': MinLength (${minLen}) cannot exceed MaxLength (${maxLen}).`);
      }

      const pattern = (v['pattern'] as string | null)?.trim();
      if (pattern) {
        try {
          new RegExp(pattern);
        } catch {
          errors.push(`Form field '${key}': Validation regex pattern '${pattern}' is invalid.`);
        }
      }
    });

    const stepKeys = new Set<string>();
    let startCount = 0;
    let endCount = 0;
    const validRoleIds = new Set(this.roles().map((r) => r.id));

    if (this.stepsArray.length === 0) {
      errors.push('Workflow must contain at least one step.');
    }

    this.stepsArray.controls.forEach((ctrl, i) => {
      const v = ctrl.getRawValue();
      const stepKey = String(v['stepKey'] ?? '').trim();
      const name = String(v['name'] ?? '').trim();
      const stepType = v['stepType'] as WorkflowStepType;
      const roleId = (v['assignedRoleId'] as string | null) || null;

      if (!stepKey) {
        errors.push(`Step #${i + 1} must have a non-empty StepKey.`);
      } else if (stepKeys.has(stepKey.toLowerCase())) {
        errors.push(`Duplicate StepKey '${stepKey}'.`);
      } else {
        stepKeys.add(stepKey.toLowerCase());
      }

      if (!name) {
        errors.push(`Step '${stepKey || i + 1}' must have a non-empty Name.`);
      }

      if (stepType === 'Start') {
        startCount += 1;
      } else if (stepType === 'End') {
        endCount += 1;
      } else if (stepType === 'HumanApproval') {
        if (!roleId) {
          errors.push(`HumanApproval step '${stepKey}' must specify an assigned role.`);
        } else if (validRoleIds.size > 0 && !validRoleIds.has(roleId)) {
          errors.push(`HumanApproval step '${stepKey}' references an unknown role.`);
        }
      }
    });

    if (startCount !== 1) {
      errors.push(`Workflow must contain exactly one Start step (found ${startCount}).`);
    }
    if (endCount < 1) {
      errors.push('Workflow must contain at least one End step.');
    }

    this.transitionsArray.controls.forEach((ctrl, i) => {
      const v = ctrl.getRawValue();
      const fromKey = String(v['fromStepKey'] ?? '').trim();
      const toKey = String(v['toStepKey'] ?? '').trim();

      if (!fromKey || !stepKeys.has(fromKey.toLowerCase())) {
        errors.push(`Transition #${i + 1} references unknown FromStepKey '${fromKey}'.`);
      }
      if (!toKey || !stepKeys.has(toKey.toLowerCase())) {
        errors.push(`Transition #${i + 1} references unknown ToStepKey '${toKey}'.`);
      }
      if (fromKey && toKey && fromKey.toLowerCase() === toKey.toLowerCase()) {
        errors.push(`Transition '${fromKey}' -> '${toKey}' cannot target the same step.`);
      }
    });

    const result: GraphValidationResult = {
      isValid: errors.length === 0,
      errors
    };
    this.validationResult.set(result);
    return result;
  }

  confirmAndSaveDraft(): void {
    this.errorMessage.set(null);
    this.errorDetails.set([]);
    this.metadataForm.markAllAsTouched();
    this.previewForm.markAllAsTouched();

    const validation = this.validateEditedConfiguration();
    if (!validation.isValid) {
      this.errorMessage.set('Please resolve the validation errors below before saving the draft.');
      this.errorDetails.set(validation.errors);
      return;
    }

    const request = this.buildCreateWorkflowRequest();
    this.saving.set(true);
    this.statusMessage.set('Saving edited configuration as a Draft workflow...');

    this.workflowsApi
      .createWorkflow(request)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (created) => {
          void this.router.navigate(['/admin/workflows', created.id]);
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to save generated workflow draft.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
          this.statusMessage.set(null);
        }
      });
  }

  private populateEditablePreview(response: GeneratedWorkflowDraftResponse): void {
    const draft = response.draft;
    const version = draft.initialVersion;

    this.metadataForm.reset({
      code: draft.code,
      name: draft.name,
      category: draft.category ?? '',
      description: draft.description ?? '',
      changeNotes: version?.changeNotes ?? '',
      defaultSlaMinutes: version?.defaultSlaMinutes ?? 1440
    });

    this.formFieldsArray.clear();
    for (const field of response.formFields) {
      this.addFormField(field);
    }

    this.stepsArray.clear();
    for (const step of version?.steps ?? []) {
      this.addStep(step);
    }

    this.transitionsArray.clear();
    for (const tr of version?.transitions ?? []) {
      this.addTransition(tr);
    }
  }

  private buildFormFieldsPayload(): GeneratedFormField[] {
    return this.formFieldsArray.controls.map((ctrl) => {
      const v = ctrl.getRawValue();
      const type = v['type'] as AiFieldType;
      const optionsRaw = String(v['optionsCsv'] ?? '')
        .split(',')
        .map((s) => s.trim())
        .filter(Boolean);

      return {
        key: String(v['key'] ?? '').trim(),
        label: String(v['label'] ?? '').trim(),
        type,
        validation: {
          required: Boolean(v['required']),
          min: v['min'] !== null && v['min'] !== '' ? Number(v['min']) : null,
          max: v['max'] !== null && v['max'] !== '' ? Number(v['max']) : null,
          minLength: v['minLength'] !== null && v['minLength'] !== '' ? Number(v['minLength']) : null,
          maxLength: v['maxLength'] !== null && v['maxLength'] !== '' ? Number(v['maxLength']) : null,
          pattern: (v['pattern'] as string | null)?.trim() || null
        },
        options: type === 'select' && optionsRaw.length > 0 ? optionsRaw : null,
        defaultValue: (v['defaultValue'] as string | null)?.trim() || null,
        description: (v['description'] as string | null)?.trim() || null
      };
    });
  }

  private buildCreateWorkflowRequest(): CreateWorkflowRequest {
    const meta = this.metadataForm.getRawValue();
    const formFields = this.buildFormFieldsPayload();
    const startConfigJson = formFields.length > 0 ? JSON.stringify({ formFields }) : null;

    const steps: CreateWorkflowStepRequest[] = this.stepsArray.controls.map((ctrl, idx) => {
      const v = ctrl.getRawValue();
      const stepType = v['stepType'] as WorkflowStepType;
      return {
        stepKey: String(v['stepKey'] ?? '').trim(),
        name: String(v['name'] ?? '').trim(),
        description: (v['description'] as string | null)?.trim() || null,
        stepType,
        sequenceOrder: Number(v['sequenceOrder'] ?? idx + 1),
        assignedRoleId: (v['assignedRoleId'] as string | null) || null,
        slaMinutes: v['slaMinutes'] ? Number(v['slaMinutes']) : null,
        requiresApproval: Boolean(v['requiresApproval']) || stepType === 'HumanApproval',
        allowRejection: Boolean(v['allowRejection']),
        configurationJson: stepType === 'Start' ? startConfigJson : null,
        positionX: idx * 240,
        positionY: 0
      };
    });

    const transitions: CreateWorkflowTransitionRequest[] = this.transitionsArray.controls.map((ctrl) => {
      const v = ctrl.getRawValue();
      return {
        fromStepKey: String(v['fromStepKey'] ?? '').trim(),
        toStepKey: String(v['toStepKey'] ?? '').trim(),
        name: (v['name'] as string | null)?.trim() || null,
        triggerType: v['triggerType'] as TransitionTriggerType,
        conditionExpression: (v['conditionExpression'] as string | null)?.trim() || null,
        priority: Number(v['priority'] ?? 1),
        isDefault: Boolean(v['isDefault'])
      };
    });

    return {
      code: meta.code.trim(),
      name: meta.name.trim(),
      category: meta.category?.trim() || null,
      description: meta.description?.trim() || null,
      initialVersion: {
        changeNotes: meta.changeNotes?.trim() || null,
        defaultSlaMinutes: meta.defaultSlaMinutes ? Number(meta.defaultSlaMinutes) : null,
        steps,
        transitions
      }
    };
  }
}
