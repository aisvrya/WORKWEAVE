import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { WorkflowInstanceDetail } from '../../core/models/instance.models';
import { HumanTaskDto } from '../../core/models/task.models';
import { parseApiError } from '../../core/services/api-error.util';
import { InstancesApiService } from '../../core/services/instances-api.service';
import { TasksApiService } from '../../core/services/tasks-api.service';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { InstanceDetailPanelComponent } from '../../shared/components/instance-detail-panel/instance-detail-panel.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { StatCardComponent } from '../../shared/components/stat-card/stat-card.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';

type TaskQueueFilter = 'All' | 'Pending' | 'Mine' | 'Overdue';

@Component({
  selector: 'app-approver-dashboard',
  standalone: true,
  imports: [
    DatePipe,
    ReactiveFormsModule,
    StatCardComponent,
    StatusBadgeComponent,
    LoadingStateComponent,
    EmptyStateComponent,
    ErrorBannerComponent,
    InstanceDetailPanelComponent
  ],
  templateUrl: './approver-dashboard.component.html',
  styleUrl: './approver-dashboard.component.css'
})
export class ApproverDashboardComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly tasksApi = inject(TasksApiService);
  private readonly instancesApi = inject(InstancesApiService);
  private readonly authService = inject(AuthService);

  readonly loading = signal(true);
  readonly claimingTaskId = signal<string | null>(null);
  readonly submittingDecision = signal(false);
  readonly loadingDetail = signal(false);

  readonly errorMessage = signal<string | null>(null);
  readonly errorDetails = signal<string[]>([]);
  readonly detailError = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);

  readonly tasks = signal<HumanTaskDto[]>([]);
  readonly activeFilter = signal<TaskQueueFilter>('All');
  readonly selectedTask = signal<HumanTaskDto | null>(null);
  readonly selectedInstanceDetail = signal<WorkflowInstanceDetail | null>(null);

  readonly currentUserId = computed(() => this.authService.currentUser()?.id ?? null);

  readonly pendingCount = computed(
    () => this.tasks().filter((t) => t.status === 'Pending').length
  );
  readonly claimedByMeCount = computed(
    () => this.tasks().filter((t) => t.status === 'Claimed' && t.assignedToUserId === this.currentUserId()).length
  );
  readonly slaBreachedCount = computed(
    () => this.tasks().filter((t) => t.isSlaBreached || this.isPastDue(t)).length
  );

  readonly filteredTasks = computed(() => {
    const filter = this.activeFilter();
    const uid = this.currentUserId();

    return this.tasks().filter((task) => {
      switch (filter) {
        case 'Pending':
          return task.status === 'Pending';
        case 'Mine':
          return task.status === 'Claimed' && task.assignedToUserId === uid;
        case 'Overdue':
          return task.isSlaBreached || this.isPastDue(task);
        default:
          return true;
      }
    });
  });

  readonly canActOnSelected = computed(() => {
    const task = this.selectedTask();
    const uid = this.currentUserId();
    return Boolean(task && task.status === 'Claimed' && task.assignedToUserId === uid);
  });

  readonly decisionForm = this.fb.nonNullable.group({
    comment: ['', [Validators.maxLength(2000)]]
  });

  ngOnInit(): void {
    this.loadTasks();
  }

  loadTasks(preserveSelectionId?: string): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    this.tasksApi
      .getTasks()
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (tasks) => {
          this.tasks.set(tasks);

          const targetId = preserveSelectionId ?? this.selectedTask()?.id;
          if (targetId) {
            const match = tasks.find((t) => t.id === targetId) ?? null;
            this.selectedTask.set(match);
            if (!match && !preserveSelectionId) {
              this.selectedInstanceDetail.set(null);
            }
          }
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to load approval tasks.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  inspectTask(task: HumanTaskDto): void {
    this.selectedTask.set(task);
    this.decisionForm.reset({ comment: '' });
    this.detailError.set(null);
    this.loadingDetail.set(true);

    this.instancesApi
      .getInstanceById(task.workflowInstanceId)
      .pipe(finalize(() => this.loadingDetail.set(false)))
      .subscribe({
        next: (detail) => this.selectedInstanceDetail.set(detail),
        error: (err: unknown) => {
          this.selectedInstanceDetail.set(null);
          this.detailError.set(parseApiError(err, 'Failed to load request details.').message);
        }
      });
  }

  claimTask(task: HumanTaskDto): void {
    this.claimingTaskId.set(task.id);
    this.errorMessage.set(null);
    this.errorDetails.set([]);
    this.successMessage.set(null);

    this.tasksApi
      .claimTask(task.id)
      .pipe(finalize(() => this.claimingTaskId.set(null)))
      .subscribe({
        next: (updated) => {
          this.successMessage.set(`Claimed task '${updated.title}'. You can now approve or reject it.`);
          this.selectedTask.set(updated);
          this.loadTasks(updated.id);
          this.inspectTask(updated);
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to claim task.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  submitDecision(approve: boolean): void {
    const task = this.selectedTask();
    if (!task || !this.canActOnSelected()) {
      return;
    }

    if (!approve && !task.allowRejection) {
      this.errorMessage.set('Rejection is disabled for this approval step.');
      return;
    }

    if (this.decisionForm.invalid) {
      this.decisionForm.markAllAsTouched();
      return;
    }

    const comment = this.decisionForm.controls.comment.value.trim() || null;
    this.submittingDecision.set(true);
    this.errorMessage.set(null);
    this.errorDetails.set([]);
    this.successMessage.set(null);

    const request$ = approve
      ? this.tasksApi.approveTask(task.id, { comment })
      : this.tasksApi.rejectTask(task.id, { comment });

    request$
      .pipe(finalize(() => this.submittingDecision.set(false)))
      .subscribe({
        next: (response) => {
          this.successMessage.set(
            `Task ${approve ? 'approved' : 'rejected'}. Workflow status: ${response.instanceStatus}${
              response.nextStepKey ? ' → ' + response.nextStepKey : ''
            }.`
          );
          this.decisionForm.reset({ comment: '' });
          this.selectedTask.set(null);
          this.inspectInstanceById(task.workflowInstanceId);
          this.loadTasks();
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, `Failed to ${approve ? 'approve' : 'reject'} task.`);
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  isPastDue(task: HumanTaskDto): boolean {
    if (!task.dueAtUtc || task.completedAtUtc) {
      return false;
    }
    return Date.parse(task.dueAtUtc) < Date.now();
  }

  closeDetail(): void {
    this.selectedTask.set(null);
    this.selectedInstanceDetail.set(null);
    this.detailError.set(null);
  }

  private inspectInstanceById(instanceId: string): void {
    this.loadingDetail.set(true);
    this.instancesApi
      .getInstanceById(instanceId)
      .pipe(finalize(() => this.loadingDetail.set(false)))
      .subscribe({
        next: (detail) => this.selectedInstanceDetail.set(detail),
        error: () => {
          // Approver may no longer have active visibility after workflow transitions away.
          this.selectedInstanceDetail.set(null);
        }
      });
  }
}
