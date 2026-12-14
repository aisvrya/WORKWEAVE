import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormArray, FormBuilder, FormGroup, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { finalize, forkJoin } from 'rxjs';
import { AiFieldType, GeneratedFormField } from '../../core/models/ai-workflow.models';
import { AttachmentDto } from '../../core/models/attachment.models';
import {
  RevisionContext,
  WorkflowInstanceDetail,
  WorkflowInstanceStatus,
  WorkflowInstanceSummary,
  WorkflowPriority
} from '../../core/models/instance.models';
import { AuthService } from '../../core/auth/auth.service';
import { WorkflowDefinitionDetail, WorkflowDefinitionSummary } from '../../core/models/workflow.models';
import { parseApiError } from '../../core/services/api-error.util';
import { InstancesApiService } from '../../core/services/instances-api.service';
import { WorkflowsApiService } from '../../core/services/workflows-api.service';
import { AttachmentPanelComponent } from '../../shared/components/attachment-panel/attachment-panel.component';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { InstanceDetailPanelComponent } from '../../shared/components/instance-detail-panel/instance-detail-panel.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { StatCardComponent } from '../../shared/components/stat-card/stat-card.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';

type DynamicFieldType = AiFieldType;

@Component({
  selector: 'app-employee-dashboard',
  standalone: true,
  imports: [
    DatePipe,
    ReactiveFormsModule,
    AttachmentPanelComponent,
    StatCardComponent,
    StatusBadgeComponent,
    LoadingStateComponent,
    EmptyStateComponent,
    ErrorBannerComponent,
    InstanceDetailPanelComponent
  ],
  templateUrl: './employee-dashboard.component.html',
  styleUrl: './employee-dashboard.component.css'
})
export class EmployeeDashboardComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly authService = inject(AuthService);
  private readonly workflowsApi = inject(WorkflowsApiService);
  private readonly instancesApi = inject(InstancesApiService);

  readonly currentUserId = computed(() => this.authService.currentUser()?.id ?? null);

  readonly priorities: WorkflowPriority[] = ['Low', 'Normal', 'High', 'Critical'];
  readonly statuses: WorkflowInstanceStatus[] = [
    'Pending',
    'Running',
    'WaitingForApproval',
    'WaitingForRevision',
    'Completed',
    'Rejected',
    'Failed',
    'Cancelled'
  ];

  readonly loading = signal(true);
  readonly submitting = signal(false);
  readonly loadingSelectedWorkflow = signal(false);
  readonly loadingDetail = signal(false);
  readonly loadingRevision = signal(false);
  readonly submittingRevision = signal(false);

  readonly errorMessage = signal<string | null>(null);
  readonly errorDetails = signal<string[]>([]);
  readonly detailError = signal<string | null>(null);
  readonly revisionError = signal<string | null>(null);
  readonly revisionErrorDetails = signal<string[]>([]);
  readonly successMessage = signal<string | null>(null);

  readonly workflows = signal<WorkflowDefinitionSummary[]>([]);
  readonly requests = signal<WorkflowInstanceSummary[]>([]);
  readonly selectedWorkflowDetail = signal<WorkflowDefinitionDetail | null>(null);
  readonly selectedInstanceDetail = signal<WorkflowInstanceDetail | null>(null);
  readonly activeRevisionContext = signal<RevisionContext | null>(null);
  readonly stagedSubmitAttachments = signal<AttachmentDto[]>([]);
  readonly revisionAttachments = signal<AttachmentDto[]>([]);

  readonly statusFilter = signal<'All' | WorkflowInstanceStatus>('All');
  readonly searchTerm = signal('');

  readonly availableWorkflows = computed(() =>
    this.workflows().filter((w) => w.isActive && w.publishedVersionId !== null)
  );

  readonly filteredRequests = computed(() => {
    const status = this.statusFilter();
    const search = this.searchTerm().trim().toLowerCase();

    return this.requests().filter((r) => {
      const matchesStatus = status === 'All' || r.status === status;
      const matchesSearch =
        !search ||
        r.workflowName.toLowerCase().includes(search) ||
        r.workflowCode.toLowerCase().includes(search) ||
        (r.correlationKey?.toLowerCase().includes(search) ?? false) ||
        (r.currentStepKey?.toLowerCase().includes(search) ?? false);
      return matchesStatus && matchesSearch;
    });
  });

  readonly activeCount = computed(
    () =>
      this.requests().filter(
        (r) =>
          r.status === 'Pending' ||
          r.status === 'Running' ||
          r.status === 'WaitingForApproval' ||
          r.status === 'WaitingForRevision'
      ).length
  );
  readonly completedCount = computed(
    () => this.requests().filter((r) => r.status === 'Completed').length
  );
  readonly rejectedCount = computed(
    () => this.requests().filter((r) => r.status === 'Rejected').length
  );

  readonly submitForm = this.fb.group({
    workflowDefinitionId: this.fb.nonNullable.control('', [Validators.required]),
    correlationKey: this.fb.nonNullable.control('', [Validators.maxLength(128)]),
    priority: this.fb.nonNullable.control<WorkflowPriority>('Normal'),
    fields: this.fb.array<FormGroup>([])
  });

  readonly revisionForm = this.fb.group({
    revisionComment: this.fb.nonNullable.control('', [Validators.maxLength(2000)]),
    fields: this.fb.array<FormGroup>([])
  });

  get revisionFields(): FormArray<FormGroup> {
    return this.revisionForm.controls.fields;
  }

  get dynamicFields(): FormArray<FormGroup> {
    return this.submitForm.controls.fields;
  }

  ngOnInit(): void {
    this.loadData();
  }

  loadData(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    forkJoin({
      workflows: this.workflowsApi.getWorkflows(),
      instances: this.instancesApi.getInstances()
    })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: ({ workflows, instances }) => {
          this.workflows.set(workflows);
          this.requests.set(instances);

          const published = workflows.filter((w) => w.isActive && w.publishedVersionId !== null);
          const currentSelected = this.submitForm.controls.workflowDefinitionId.value;
          if (published.length > 0 && !published.some((w) => w.id === currentSelected)) {
            this.selectWorkflowForSubmission(published[0].id);
          }
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to load workflows and requests.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  selectWorkflowForSubmission(workflowId: string): void {
    this.submitForm.controls.workflowDefinitionId.setValue(workflowId);
    this.successMessage.set(null);

    if (!workflowId) {
      this.selectedWorkflowDetail.set(null);
      this.dynamicFields.clear();
      this.stagedSubmitAttachments.set([]);
      return;
    }

    this.stagedSubmitAttachments.set([]);

    this.loadingSelectedWorkflow.set(true);
    this.workflowsApi
      .getWorkflowById(workflowId)
      .pipe(finalize(() => this.loadingSelectedWorkflow.set(false)))
      .subscribe({
        next: (detail) => {
          this.selectedWorkflowDetail.set(detail);
          this.populateInferredFields(detail);
        },
        error: () => {
          this.selectedWorkflowDetail.set(null);
        }
      });
  }

  addDynamicField(
    key = '',
    type: DynamicFieldType = 'string',
    value = '',
    schema?: GeneratedFormField
  ): void {
    this.dynamicFields.push(this.createDynamicFieldGroup(key, type, value, schema));
  }

  removeDynamicField(index: number): void {
    this.dynamicFields.removeAt(index);
  }

  canRevise(req: WorkflowInstanceSummary): boolean {
    const userId = this.currentUserId();
    return req.status === 'WaitingForRevision' && Boolean(userId) && req.startedByUserId === userId;
  }

  openRevision(instanceId: string): void {
    this.loadingRevision.set(true);
    this.revisionError.set(null);
    this.revisionErrorDetails.set([]);
    this.activeRevisionContext.set(null);
    this.revisionFields.clear();
    this.revisionForm.controls.revisionComment.setValue('');

    this.instancesApi
      .getRevisionContext(instanceId)
      .pipe(finalize(() => this.loadingRevision.set(false)))
      .subscribe({
        next: (ctx) => {
          this.activeRevisionContext.set(ctx);
          this.populateRevisionFields(ctx);
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to load revision form.');
          this.revisionError.set(parsed.message);
          this.revisionErrorDetails.set(parsed.details);
        }
      });
  }

  closeRevision(): void {
    this.activeRevisionContext.set(null);
    this.revisionError.set(null);
    this.revisionErrorDetails.set([]);
    this.revisionFields.clear();
    this.revisionAttachments.set([]);
    this.revisionForm.controls.revisionComment.setValue('');
  }

  addRevisionField(): void {
    this.revisionFields.push(this.createDynamicFieldGroup('', 'string', ''));
  }

  removeRevisionField(index: number): void {
    this.revisionFields.removeAt(index);
  }

  submitRevision(): void {
    const ctx = this.activeRevisionContext();
    if (!ctx) {
      return;
    }

    if (this.revisionForm.invalid) {
      this.revisionForm.markAllAsTouched();
      return;
    }

    const payload = this.buildPayloadFromFieldArray(this.revisionFields, (msg) => {
      this.revisionError.set(msg);
    });
    if (!payload) {
      return;
    }

    const activeRevAttachIds = this.revisionAttachments()
      .filter((a) => a.status !== 'Superseded' && a.status !== 'Deleted')
      .map((a) => a.id);
    this.syncFileFieldValues(this.revisionFields, payload, activeRevAttachIds);

    const revisionComment = this.revisionForm.controls.revisionComment.value.trim();

    this.submittingRevision.set(true);
    this.revisionError.set(null);
    this.revisionErrorDetails.set([]);
    this.successMessage.set(null);

    this.instancesApi
      .reviseInstance(ctx.instanceId, {
        inputPayload: payload,
        revisionComment: revisionComment || null,
        ...(activeRevAttachIds.length > 0 ? { attachmentIds: activeRevAttachIds } : {})
      })
      .pipe(finalize(() => this.submittingRevision.set(false)))
      .subscribe({
        next: (updated) => {
          this.successMessage.set(
            `Revised request submitted for ${updated.workflowName} (status: ${updated.status}).`
          );
          if (this.selectedInstanceDetail()?.id === updated.id) {
            this.selectedInstanceDetail.set(updated);
          }
          this.closeRevision();
          this.loadRequestsOnly();
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to submit revised request.');
          this.revisionError.set(parsed.message);
          this.revisionErrorDetails.set(parsed.details);
        }
      });
  }

  submitRequest(): void {
    if (this.submitForm.invalid) {
      this.submitForm.markAllAsTouched();
      return;
    }

    const raw = this.submitForm.getRawValue();
    const payload = this.buildPayloadFromFieldArray(this.dynamicFields, (msg) => {
      this.errorMessage.set(msg);
    });
    if (!payload) {
      return;
    }

    const attachmentIds = this.stagedSubmitAttachments().map((a) => a.id);
    this.syncFileFieldValues(this.dynamicFields, payload, attachmentIds);

    this.submitting.set(true);
    this.errorMessage.set(null);
    this.errorDetails.set([]);
    this.successMessage.set(null);

    this.instancesApi
      .startInstance({
        workflowDefinitionId: raw.workflowDefinitionId,
        correlationKey: raw.correlationKey.trim() || null,
        priority: raw.priority,
        inputPayload: Object.keys(payload).length > 0 ? payload : undefined,
        ...(attachmentIds.length > 0 ? { attachmentIds } : {})
      })
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (created) => {
          this.successMessage.set(
            `Request submitted (${created.workflowCode}). Current status: ${created.status}${
              created.currentStepName ? ' — ' + created.currentStepName : ''
            }.`
          );
          this.submitForm.controls.correlationKey.setValue('');
          this.stagedSubmitAttachments.set([]);
          this.selectedInstanceDetail.set(created);
          this.loadRequestsOnly();
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to submit workflow request.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  inspectRequest(instanceId: string): void {
    this.loadingDetail.set(true);
    this.detailError.set(null);

    this.instancesApi
      .getInstanceById(instanceId)
      .pipe(finalize(() => this.loadingDetail.set(false)))
      .subscribe({
        next: (detail) => this.selectedInstanceDetail.set(detail),
        error: (err: unknown) => {
          this.detailError.set(parseApiError(err, 'Failed to load request history.').message);
        }
      });
  }

  closeDetail(): void {
    this.selectedInstanceDetail.set(null);
    this.detailError.set(null);
  }

  private loadRequestsOnly(): void {
    this.instancesApi.getInstances().subscribe({
      next: (instances) => this.requests.set(instances)
    });
  }

  private populateInferredFields(detail: WorkflowDefinitionDetail): void {
    this.dynamicFields.clear();
    const published = detail.versions.find((v) => v.status === 'Published') ?? detail.versions[0];
    if (!published) {
      return;
    }

    const schemaFields = this.extractStartStepFormFields(published);
    if (schemaFields.length > 0) {
      for (const schema of schemaFields) {
        const defaultVal =
          schema.defaultValue ??
          (schema.type === 'boolean' ? 'false' : schema.type === 'select' ? (schema.options?.[0] ?? '') : '');
        this.addDynamicField(schema.key, schema.type, defaultVal, schema);
      }
      return;
    }

    const detected = new Map<string, DynamicFieldType>();
    const comparisonRegex = /([A-Za-z_][A-Za-z0-9_.]*)\s*(?:==|!=|>=|<=|>|<|=)\s*("[^"]*"|'[^']*'|-?\d+(?:\.\d+)?|true|false)/gi;

    for (const transition of published.transitions) {
      if (!transition.conditionExpression) {
        continue;
      }

      for (const match of transition.conditionExpression.matchAll(comparisonRegex)) {
        const fieldName = match[1];
        const literal = match[2];
        const lowerField = fieldName.toLowerCase();
        if (lowerField === 'and' || lowerField === 'or' || lowerField === 'true' || lowerField === 'false' || lowerField === 'null') {
          continue;
        }

        let inferredType: DynamicFieldType = 'string';
        if (/^-?\d+(?:\.\d+)?$/.test(literal)) {
          inferredType = 'number';
        } else if (literal.toLowerCase() === 'true' || literal.toLowerCase() === 'false') {
          inferredType = 'boolean';
        }

        if (!detected.has(fieldName)) {
          detected.set(fieldName, inferredType);
        }
      }
    }

    if (detected.size === 0) {
      this.addDynamicField('notes', 'string', '');
      return;
    }

    for (const [key, type] of detected.entries()) {
      const defaultValue = type === 'number' ? '0' : type === 'boolean' ? 'false' : '';
      this.addDynamicField(key, type, defaultValue);
    }
  }

  private extractStartStepFormFields(version: WorkflowDefinitionDetail['versions'][number]): GeneratedFormField[] {
    const startStep = version.steps.find((s) => s.stepType === 'Start');
    if (!startStep?.configurationJson) {
      return [];
    }

    try {
      const parsed = JSON.parse(startStep.configurationJson) as { formFields?: unknown };
      if (!Array.isArray(parsed?.formFields)) {
        return [];
      }

      return parsed.formFields.filter(
        (item): item is GeneratedFormField =>
          Boolean(item && typeof item === 'object' && typeof (item as GeneratedFormField).key === 'string')
      );
    } catch {
      return [];
    }
  }

  private buildFieldValidators(schema?: GeneratedFormField): ValidatorFn[] {
    const rules = schema?.validation;
    if (!rules || schema?.type === 'file') {
      return [];
    }

    const validators: ValidatorFn[] = [];
    if (rules.required) {
      validators.push(Validators.required);
    }
    if (rules.min !== null && rules.min !== undefined) {
      validators.push(Validators.min(rules.min));
    }
    if (rules.max !== null && rules.max !== undefined) {
      validators.push(Validators.max(rules.max));
    }
    if (rules.minLength !== null && rules.minLength !== undefined) {
      validators.push(Validators.minLength(rules.minLength));
    }
    if (rules.maxLength !== null && rules.maxLength !== undefined) {
      validators.push(Validators.maxLength(rules.maxLength));
    }
    if (rules.pattern) {
      try {
        new RegExp(rules.pattern);
        validators.push(Validators.pattern(rules.pattern));
      } catch {
        // Ignore invalid pattern cleanly
      }
    }
    return validators;
  }

  private createDynamicFieldGroup(
    key: string,
    type: DynamicFieldType,
    value: string,
    schema?: GeneratedFormField
  ): FormGroup {
    const validators = this.buildFieldValidators(schema);
    return this.fb.group({
      key: this.fb.nonNullable.control(key, [Validators.required, Validators.maxLength(64)]),
      label: this.fb.nonNullable.control(schema?.label ?? ''),
      description: this.fb.nonNullable.control(schema?.description ?? ''),
      type: this.fb.nonNullable.control<DynamicFieldType>(type),
      required: this.fb.nonNullable.control(Boolean(schema?.validation?.required)),
      options: this.fb.nonNullable.control<string[]>(schema?.options ?? []),
      value: this.fb.nonNullable.control(value, validators)
    });
  }

  private buildPayloadFromFieldArray(
    fields: FormArray<FormGroup>,
    onError: (message: string) => void
  ): Record<string, unknown> | null {
    const payload: Record<string, unknown> = {};

    for (const ctrl of fields.controls) {
      const f = ctrl.getRawValue();
      const key = String(f['key'] ?? '').trim();
      if (!key) {
        continue;
      }

      const fieldType = f['type'] as DynamicFieldType;
      const rawVal = String(f['value'] ?? '');

      if (fieldType === 'number') {
        const isRequired = Boolean(f['required']);
        if (rawVal.trim() === '' && !isRequired) {
          continue;
        }
        const parsedNum = Number(rawVal);
        if (rawVal.trim() === '' || Number.isNaN(parsedNum)) {
          onError(`Field '${key}' must be a valid number.`);
          return null;
        }
        this.assignNestedProperty(payload, key, parsedNum);
      } else if (fieldType === 'boolean') {
        const normalized = rawVal.trim().toLowerCase();
        this.assignNestedProperty(payload, key, normalized === 'true' || normalized === '1' || normalized === 'yes');
      } else if (fieldType === 'file') {
        // File field IDs are synchronized from attached file items prior to submission.
      } else {
        this.assignNestedProperty(payload, key, rawVal);
      }
    }

    return payload;
  }

  private syncFileFieldValues(
    fields: FormArray<FormGroup>,
    payload: Record<string, unknown>,
    attachmentIds: string[]
  ): void {
    for (const ctrl of fields.controls) {
      const f = ctrl.getRawValue();
      const key = String(f['key'] ?? '').trim();
      const fieldType = f['type'] as DynamicFieldType;
      if (!key || fieldType !== 'file') {
        continue;
      }

      if (attachmentIds.length > 0) {
        this.assignNestedProperty(
          payload,
          key,
          attachmentIds.length === 1 ? attachmentIds[0] : attachmentIds
        );
      }
    }
  }

  private populateRevisionFields(ctx: RevisionContext): void {
    this.revisionFields.clear();
    const existingPayload = this.parsePayloadObject(ctx.currentInputPayloadJson);

    if (ctx.formFields.length > 0) {
      for (const schema of ctx.formFields) {
        const existingVal = this.readNestedValue(existingPayload, schema.key);
        const initialValue =
          existingVal !== undefined && existingVal !== null
            ? String(existingVal)
            : (schema.defaultValue ??
              (schema.type === 'boolean' ? 'false' : schema.type === 'select' ? (schema.options?.[0] ?? '') : ''));
        this.revisionFields.push(this.createDynamicFieldGroup(schema.key, schema.type, initialValue, schema));
      }
      return;
    }

    const flattened = this.flattenPayloadEntries(existingPayload);
    if (flattened.length > 0) {
      for (const entry of flattened) {
        this.revisionFields.push(this.createDynamicFieldGroup(entry.key, entry.type, entry.value));
      }
      return;
    }

    this.revisionFields.push(this.createDynamicFieldGroup('notes', 'string', ''));
  }

  private parsePayloadObject(json: string | null | undefined): Record<string, unknown> {
    if (!json) {
      return {};
    }

    try {
      const parsed = JSON.parse(json) as unknown;
      if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
        return parsed as Record<string, unknown>;
      }
    } catch {
      // Ignore malformed payload JSON safely
    }

    return {};
  }

  private readNestedValue(source: Record<string, unknown>, path: string): unknown {
    const parts = path.split('.').filter(Boolean);
    let current: unknown = source;
    for (const part of parts) {
      if (!current || typeof current !== 'object' || Array.isArray(current)) {
        return undefined;
      }
      current = (current as Record<string, unknown>)[part];
    }
    return current;
  }

  private flattenPayloadEntries(
    source: Record<string, unknown>,
    prefix = ''
  ): Array<{ key: string; type: DynamicFieldType; value: string }> {
    const entries: Array<{ key: string; type: DynamicFieldType; value: string }> = [];
    for (const [key, val] of Object.entries(source)) {
      const fullKey = prefix ? `${prefix}.${key}` : key;
      if (val !== null && typeof val === 'object' && !Array.isArray(val)) {
        entries.push(...this.flattenPayloadEntries(val as Record<string, unknown>, fullKey));
        continue;
      }

      let type: DynamicFieldType = 'string';
      if (typeof val === 'number') {
        type = 'number';
      } else if (typeof val === 'boolean') {
        type = 'boolean';
      }
      entries.push({ key: fullKey, type, value: val === null || val === undefined ? '' : String(val) });
    }
    return entries;
  }

  private assignNestedProperty(target: Record<string, unknown>, path: string, value: unknown): void {
    const parts = path.split('.').filter(Boolean);
    if (parts.length === 0) {
      return;
    }

    let cursor: Record<string, unknown> = target;
    for (let i = 0; i < parts.length - 1; i++) {
      const segment = parts[i];
      const existing = cursor[segment];
      if (!existing || typeof existing !== 'object' || Array.isArray(existing)) {
        cursor[segment] = {};
      }
      cursor = cursor[segment] as Record<string, unknown>;
    }

    cursor[parts[parts.length - 1]] = value;
  }
}
