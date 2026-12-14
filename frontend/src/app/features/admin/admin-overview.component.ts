import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { catchError, finalize, forkJoin, of } from 'rxjs';
import { AnalyticsOverview } from '../../core/models/analytics.models';
import { UserInfo } from '../../core/models/auth.models';
import { WorkflowDefinitionSummary } from '../../core/models/workflow.models';
import { parseApiError } from '../../core/services/api-error.util';
import { AnalyticsApiService } from '../../core/services/analytics-api.service';
import { NotificationOutboxItem, NotificationsApiService } from '../../core/services/notifications-api.service';
import { UsersApiService } from '../../core/services/users-api.service';
import { WorkflowsApiService } from '../../core/services/workflows-api.service';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { SectionCardComponent } from '../../shared/components/section-card/section-card.component';
import { StatCardComponent } from '../../shared/components/stat-card/stat-card.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';
import { HighlightStatusDirective } from '../../shared/directives/highlight-status.directive';

@Component({
  selector: 'app-admin-overview',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DatePipe,
    RouterLink,
    StatCardComponent,
    StatusBadgeComponent,
    LoadingStateComponent,
    EmptyStateComponent,
    ErrorBannerComponent,
    SectionCardComponent,
    HighlightStatusDirective
  ],
  templateUrl: './admin-overview.component.html',
  styleUrl: './admin-overview.component.css'
})
export class AdminOverviewComponent implements OnInit {
  private readonly workflowsApi = inject(WorkflowsApiService);
  private readonly usersApi = inject(UsersApiService);
  private readonly analyticsApi = inject(AnalyticsApiService);
  private readonly notificationsApi = inject(NotificationsApiService);

  readonly loading = signal(true);
  readonly errorMessage = signal<string | null>(null);
  readonly workflows = signal<WorkflowDefinitionSummary[]>([]);
  readonly users = signal<UserInfo[]>([]);
  readonly overview = signal<AnalyticsOverview | null>(null);
  readonly outbox = signal<NotificationOutboxItem[]>([]);
  readonly outboxSentCount = computed(() => this.outbox().filter((m) => m.status === 'Sent').length);
  readonly outboxPendingCount = computed(() => this.outbox().filter((m) => m.status === 'Pending').length);
  readonly outboxFailedCount = computed(() => this.outbox().filter((m) => m.status === 'Failed').length);

  readonly publishedWorkflowCount = computed(
    () => this.workflows().filter((w) => w.publishedVersionId !== null).length
  );
  readonly draftOnlyWorkflowCount = computed(
    () => this.workflows().filter((w) => w.publishedVersionId === null).length
  );
  readonly activeUsersCount = computed(() => this.users().filter((u) => u.isActive).length);
  readonly recentWorkflows = computed(() => this.workflows().slice(0, 6));

  ngOnInit(): void {
    this.loadOverview();
  }

  loadOverview(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    forkJoin({
      workflows: this.workflowsApi.getWorkflows(),
      users: this.usersApi.getUsers(),
      analytics: this.analyticsApi.getOverview().pipe(catchError(() => of(null))),
      outbox: this.notificationsApi.getOutbox(20).pipe(catchError(() => of([])))
    })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: ({ workflows, users, analytics, outbox }) => {
          this.workflows.set(workflows);
          this.users.set(users);
          this.overview.set(analytics);
          this.outbox.set(outbox);
        },
        error: (err: unknown) => {
          this.errorMessage.set(parseApiError(err, 'Failed to load admin overview data.').message);
        }
      });
  }
}
