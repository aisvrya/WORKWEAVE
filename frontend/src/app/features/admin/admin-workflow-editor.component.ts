import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormArray, FormBuilder, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { finalize, forkJoin, of, switchMap } from 'rxjs';
import { RoleDto } from '../../core/models/auth.models';
import {
  CreateWorkflowStepRequest,
  CreateWorkflowTransitionRequest,
  CreateWorkflowVersionRequest,
  TransitionTriggerType,
  WorkflowDefinitionDetail,
  WorkflowStepType,
  WorkflowVersionDetail
} from '../../core/models/workflow.models';
import { parseApiError } from '../../core/services/api-error.util';
import { UsersApiService } from '../../core/services/users-api.service';
import { WorkflowsApiService } from '../../core/services/workflows-api.service';
import { ConfirmDialogComponent } from '../../shared/components/confirm-dialog/confirm-dialog.component';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';

@Component({
  selector: 'app-admin-workflow-editor',
  standalone: true,
  imports: [
    DatePipe,
    ReactiveFormsModule,
    RouterLink,
    StatusBadgeComponent,
    LoadingStateComponent,
    ErrorBannerComponent,
    ConfirmDialogComponent
  ],
  templateUrl: './admin-workflow-editor.component.html',
  styleUrl: './admin-workflow-editor.component.css'
})
export class AdminWorkflowEditorComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly workflowsApi = inject(WorkflowsApiService);
  private readonly usersApi = inject(UsersApiService);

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

  readonly loading = signal(true);
  readonly saving = signal(false);
  readonly publishing = signal(false);
  readonly confirmPublishOpen = signal(false);
  readonly isCreateMode = signal(true);
  readonly workflow = signal<WorkflowDefinitionDetail | null>(null);
  readonly selectedVersionId = signal<string | null>(null);
  readonly roles = signal<RoleDto[]>([]);

  readonly errorMessage = signal<string | null>(null);
  readonly errorDetails = signal<string[]>([]);
  readonly successMessage = signal<string | null>(null);

  readonly selectedVersion = computed<WorkflowVersionDetail | null>(() => {
    const wf = this.workflow();
    const vid = this.selectedVersionId();
    if (!wf || !vid) {
      return null;
    }
    return wf.versions.find((v) => v.id === vid) ?? null;
  });

  readonly isVersionEditable = computed(() => {
    if (this.isCreateMode()) {
      return true;
    }
    return this.selectedVersion()?.status === 'Draft';
  });

  readonly definitionForm = this.fb.nonNullable.group({
    code: ['', [Validators.required, Validators.maxLength(64), Validators.pattern(/^[A-Za-z0-9_-]+$/)]],
    name: ['', [Validators.required, Validators.maxLength(150)]],
    category: ['', [Validators.maxLength(100)]],
    description: ['', [Validators.maxLength(1000)]]
  });

  readonly versionForm = this.fb.group({
    changeNotes: this.fb.control<string>('Initial draft configuration'),
    defaultSlaMinutes: this.fb.control<number | null>(60),
    steps: this.fb.array<FormGroup>([]),
    transitions: this.fb.array<FormGroup>([])
  });

  get stepsArray(): FormArray<FormGroup> {
    return this.versionForm.controls.steps;
  }

  get transitionsArray(): FormArray<FormGroup> {
    return this.versionForm.controls.transitions;
  }

  ngOnInit(): void {
    const id = this.route.snapshot.paramMap.get('id');
    if (id && id !== 'new') {
      this.isCreateMode.set(false);
      this.loadExistingWorkflow(id);
    } else {
      this.isCreateMode.set(true);
      this.loadRolesForCreateMode();
    }
  }

  loadRolesForCreateMode(): void {
    this.loading.set(true);
    this.usersApi
      .getRoles()
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (roles) => {
          this.roles.set(roles);
          this.seedStarterGraph(roles);
        },
        error: (err: unknown) => {
          this.errorMessage.set(parseApiError(err, 'Failed to load roles.').message);
          this.seedStarterGraph([]);
        }
      });
  }

  loadExistingWorkflow(workflowId: string, preferredVersionId?: string): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    forkJoin({
      workflow: this.workflowsApi.getWorkflowById(workflowId),
      roles: this.usersApi.getRoles()
    })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: ({ workflow, roles }) => {
          this.roles.set(roles);
          this.workflow.set(workflow);
          this.definitionForm.patchValue({
            code: workflow.code,
            name: workflow.name,
            category: workflow.category ?? '',
            description: workflow.description ?? ''
          });
          this.definitionForm.disable();

          const targetVersion =
            (preferredVersionId
              ? workflow.versions.find((v) => v.id === preferredVersionId)
              : undefined) ??
            workflow.versions.find((v) => v.status === 'Draft') ??
            workflow.versions[0] ??
            null;

          if (targetVersion) {
            this.selectVersion(targetVersion);
          }
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to load workflow definition.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  selectVersion(version: WorkflowVersionDetail): void {
    this.selectedVersionId.set(version.id);
    this.errorMessage.set(null);
    this.errorDetails.set([]);
    this.successMessage.set(null);
    this.populateVersionForm(version);
  }

  addStep(preset?: Partial<CreateWorkflowStepRequest>): void {
    const index = this.stepsArray.length + 1;
    this.stepsArray.push(
      this.fb.group({
        stepKey: this.fb.nonNullable.control(preset?.stepKey ?? `step_${index}`, [
          Validators.required,
          Validators.maxLength(64)
        ]),
        name: this.fb.nonNullable.control(preset?.name ?? `Step ${index}`, [
          Validators.required,
          Validators.maxLength(150)
        ]),
        stepType: this.fb.nonNullable.control<WorkflowStepType>(
          preset?.stepType ?? 'AutomatedTask'
        ),
        sequenceOrder: this.fb.nonNullable.control(preset?.sequenceOrder ?? index),
        assignedRoleId: this.fb.control<string | null>(preset?.assignedRoleId ?? null),
        slaMinutes: this.fb.control<number | null>(preset?.slaMinutes ?? null),
        allowRejection: this.fb.nonNullable.control(preset?.allowRejection ?? false),
        description: this.fb.control<string | null>(preset?.description ?? null),
        configurationJson: this.fb.control<string | null>(preset?.configurationJson ?? null),
        positionX: this.fb.nonNullable.control(preset?.positionX ?? index * 220),
        positionY: this.fb.nonNullable.control(preset?.positionY ?? 0)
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
        triggerType: this.fb.nonNullable.control<TransitionTriggerType>(
          preset?.triggerType ?? 'Sequential'
        ),
        conditionExpression: this.fb.control<string | null>(preset?.conditionExpression ?? null),
        priority: this.fb.nonNullable.control(preset?.priority ?? 0),
        isDefault: this.fb.nonNullable.control(preset?.isDefault ?? false)
      })
    );
  }

  removeTransition(index: number): void {
    this.transitionsArray.removeAt(index);
  }

  saveOrCreate(): void {
    if (this.isCreateMode()) {
      this.createNewWorkflow();
      return;
    }

    const wf = this.workflow();
    const version = this.selectedVersion();
    if (!wf || !version || version.status !== 'Draft') {
      return;
    }

    if (this.versionForm.invalid) {
      this.versionForm.markAllAsTouched();
      return;
    }

    this.saving.set(true);
    this.clearMessages();

    this.workflowsApi
      .updateDraftVersion(wf.id, version.id, this.buildVersionRequest())
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (updated) => {
          this.successMessage.set(`Draft v${updated.versionNumber} saved.`);
          this.loadExistingWorkflow(wf.id, updated.id);
        },
        error: (err: unknown) => this.handleApiError(err, 'Failed to save draft version.')
      });
  }

  createNewDraftVersion(): void {
    const wf = this.workflow();
    if (!wf) {
      return;
    }

    this.saving.set(true);
    this.clearMessages();

    const payload = this.buildVersionRequest();
    payload.changeNotes = `New draft created from v${this.selectedVersion()?.versionNumber ?? 1}`;

    this.workflowsApi
      .createDraftVersion(wf.id, payload)
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (createdVersion) => {
          this.successMessage.set(`Created Draft v${createdVersion.versionNumber}.`);
          this.loadExistingWorkflow(wf.id, createdVersion.id);
        },
        error: (err: unknown) => this.handleApiError(err, 'Failed to create new draft version.')
      });
  }

  requestPublishSelectedDraft(): void {
    const wf = this.workflow();
    const version = this.selectedVersion();
    if (!wf || !version || version.status !== 'Draft' || this.publishing()) {
      return;
    }

    if (this.versionForm.invalid) {
      this.versionForm.markAllAsTouched();
      return;
    }

    this.confirmPublishOpen.set(true);
  }

  cancelPublishDraft(): void {
    if (this.publishing()) {
      return;
    }
    this.confirmPublishOpen.set(false);
  }

  confirmPublishSelectedDraft(): void {
    if (this.publishing()) {
      return;
    }
    this.publishSelectedDraft();
  }

  publishSelectedDraft(): void {
    const wf = this.workflow();
    const version = this.selectedVersion();
    if (!wf || !version || version.status !== 'Draft' || this.publishing()) {
      return;
    }

    if (this.versionForm.invalid) {
      this.versionForm.markAllAsTouched();
      this.confirmPublishOpen.set(false);
      return;
    }

    this.publishing.set(true);
    this.clearMessages();

    const saveFirst$ = this.versionForm.dirty
      ? this.workflowsApi.updateDraftVersion(wf.id, version.id, this.buildVersionRequest())
      : of(version);

    saveFirst$
      .pipe(
        switchMap(() => this.workflowsApi.publishVersion(wf.id, version.id)),
        finalize(() => {
          this.publishing.set(false);
          this.confirmPublishOpen.set(false);
        })
      )
      .subscribe({
        next: (published) => {
          this.successMessage.set(
            `Version v${published.versionNumber} is now Published and locked against edits.`
          );
          this.loadExistingWorkflow(wf.id, published.id);
        },
        error: (err: unknown) => this.handleApiError(err, 'Failed to publish workflow version.')
      });
  }

  private createNewWorkflow(): void {
    if (this.definitionForm.invalid || this.versionForm.invalid) {
      this.definitionForm.markAllAsTouched();
      this.versionForm.markAllAsTouched();
      return;
    }

    this.saving.set(true);
    this.clearMessages();

    const defRaw = this.definitionForm.getRawValue();
    this.workflowsApi
      .createWorkflow({
        code: defRaw.code.trim(),
        name: defRaw.name.trim(),
        category: defRaw.category.trim() || null,
        description: defRaw.description.trim() || null,
        initialVersion: this.buildVersionRequest()
      })
      .pipe(finalize(() => this.saving.set(false)))
      .subscribe({
        next: (created) => {
          void this.router.navigate(['/admin/workflows', created.id]);
        },
        error: (err: unknown) => this.handleApiError(err, 'Failed to create workflow.')
      });
  }

  private populateVersionForm(version: WorkflowVersionDetail): void {
    this.versionForm.enable();
    this.versionForm.patchValue({
      changeNotes: version.changeNotes ?? '',
      defaultSlaMinutes: version.defaultSlaMinutes
    });

    this.stepsArray.clear();
    for (const step of version.steps) {
      this.addStep({
        stepKey: step.stepKey,
        name: step.name,
        stepType: step.stepType,
        sequenceOrder: step.sequenceOrder,
        assignedRoleId: step.assignedRoleId,
        slaMinutes: step.slaMinutes,
        allowRejection: step.allowRejection,
        description: step.description,
        configurationJson: step.configurationJson,
        positionX: step.positionX,
        positionY: step.positionY
      });
    }

    this.transitionsArray.clear();
    for (const tr of version.transitions) {
      this.addTransition({
        fromStepKey: tr.fromStepKey,
        toStepKey: tr.toStepKey,
        name: tr.name,
        triggerType: tr.triggerType,
        conditionExpression: tr.conditionExpression,
        priority: tr.priority,
        isDefault: tr.isDefault
      });
    }

    if (version.status !== 'Draft') {
      this.versionForm.disable();
    } else {
      this.versionForm.markAsPristine();
    }
  }

  private seedStarterGraph(roles: RoleDto[]): void {
    const approverRoleId = roles.find((r) => r.name === 'Approver')?.id ?? null;

    this.stepsArray.clear();
    this.addStep({ stepKey: 'start', name: 'Start Request', stepType: 'Start', sequenceOrder: 1 });
    this.addStep({
      stepKey: 'manager_approval',
      name: 'Manager Approval',
      stepType: 'HumanApproval',
      sequenceOrder: 2,
      assignedRoleId: approverRoleId,
      slaMinutes: 30,
      allowRejection: true
    });
    this.addStep({ stepKey: 'approved_end', name: 'Approved Complete', stepType: 'End', sequenceOrder: 3 });
    this.addStep({ stepKey: 'rejected_end', name: 'Rejected Complete', stepType: 'End', sequenceOrder: 4 });

    this.transitionsArray.clear();
    this.addTransition({
      fromStepKey: 'start',
      toStepKey: 'manager_approval',
      name: 'Submit for Approval',
      triggerType: 'Sequential',
      priority: 1
    });
    this.addTransition({
      fromStepKey: 'manager_approval',
      toStepKey: 'approved_end',
      name: 'On Approved',
      triggerType: 'OnApproved',
      priority: 1
    });
    this.addTransition({
      fromStepKey: 'manager_approval',
      toStepKey: 'rejected_end',
      name: 'On Rejected',
      triggerType: 'OnRejected',
      priority: 2
    });
  }

  private buildVersionRequest(): CreateWorkflowVersionRequest {
    const raw = this.versionForm.getRawValue();
    const steps: CreateWorkflowStepRequest[] = this.stepsArray.controls.map((ctrl, idx) => {
      const val = ctrl.getRawValue();
      const stepType = val['stepType'] as WorkflowStepType;
      return {
        stepKey: String(val['stepKey'] ?? '').trim(),
        name: String(val['name'] ?? '').trim(),
        description: (val['description'] as string | null)?.trim() || null,
        stepType,
        sequenceOrder: Number(val['sequenceOrder'] ?? idx + 1),
        assignedRoleId: (val['assignedRoleId'] as string | null) || null,
        slaMinutes: val['slaMinutes'] ? Number(val['slaMinutes']) : null,
        requiresApproval: stepType === 'HumanApproval',
        allowRejection: Boolean(val['allowRejection']),
        configurationJson: (val['configurationJson'] as string | null)?.trim() || null,
        positionX: Number(val['positionX'] ?? idx * 220),
        positionY: Number(val['positionY'] ?? 0)
      };
    });

    const transitions: CreateWorkflowTransitionRequest[] = this.transitionsArray.controls.map((ctrl) => {
      const val = ctrl.getRawValue();
      return {
        fromStepKey: String(val['fromStepKey'] ?? '').trim(),
        toStepKey: String(val['toStepKey'] ?? '').trim(),
        name: (val['name'] as string | null)?.trim() || null,
        triggerType: val['triggerType'] as TransitionTriggerType,
        conditionExpression: (val['conditionExpression'] as string | null)?.trim() || null,
        priority: Number(val['priority'] ?? 0),
        isDefault: Boolean(val['isDefault'])
      };
    });

    return {
      changeNotes: raw.changeNotes?.trim() || null,
      defaultSlaMinutes: raw.defaultSlaMinutes ? Number(raw.defaultSlaMinutes) : null,
      steps,
      transitions
    };
  }

  private clearMessages(): void {
    this.errorMessage.set(null);
    this.errorDetails.set([]);
    this.successMessage.set(null);
  }

  private handleApiError(err: unknown, fallback: string): void {
    const parsed = parseApiError(err, fallback);
    this.errorMessage.set(parsed.message);
    this.errorDetails.set(parsed.details);
  }
}
