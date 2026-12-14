import { DatePipe, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, OnInit, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { finalize } from 'rxjs';
import {
  AdvancedSlaReport,
  HumanTaskStatusFilter,
  SlaReportFilterParams,
  SlaState
} from '../../core/models/analytics.models';
import { WorkflowDefinitionSummary } from '../../core/models/workflow.models';
import { AnalyticsApiService } from '../../core/services/analytics-api.service';
import { parseApiError } from '../../core/services/api-error.util';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { StatCardComponent } from '../../shared/components/stat-card/stat-card.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';
import { DurationPipe } from '../../shared/pipes/duration.pipe';

@Component({
  selector: 'app-sla-reporting-section',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DatePipe,
    DecimalPipe,
    DurationPipe,
    ReactiveFormsModule,
    StatCardComponent,
    StatusBadgeComponent,
    LoadingStateComponent,
    EmptyStateComponent,
    ErrorBannerComponent
  ],
  styles: [
    `
      .sla-card { margin-top: 1.5rem; }
      .sla-filters { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 0.75rem; margin-bottom: 1rem; align-items: end; }
      .sla-actions { display: flex; gap: 0.5rem; flex-wrap: wrap; }
      .sla-kpi-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 0.85rem; margin-bottom: 1rem; }
      .sla-caption { font-size: 0.75rem; color: #475569; margin: 0 0 1rem; }
      .sla-trend-bars { display: flex; align-items: flex-end; gap: 0.75rem; min-height: 140px; padding: 0.75rem; background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 10px; overflow-x: auto; margin-bottom: 1.25rem; }
      .sla-day-col { display: flex; flex-direction: column; align-items: center; min-width: 64px; gap: 0.3rem; }
      .sla-day-stack { display: flex; align-items: flex-end; gap: 3px; height: 92px; }
      .sla-bar-ok { width: 14px; background: #16a34a; border-radius: 4px 4px 0 0; min-height: 2px; }
      .sla-bar-bad { width: 14px; background: #dc2626; border-radius: 4px 4px 0 0; min-height: 2px; }
      .sla-day-lbl { font-size: 0.7rem; color: #475569; white-space: nowrap; }
      .sla-two-col { display: grid; grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)); gap: 1rem; margin-bottom: 1.25rem; }
      .sla-subhead { margin: 0 0 0.5rem; font-size: 0.95rem; font-weight: 700; color: #0f2942; }
    `
  ],
  template: `
    <section class="ww-card sla-card">
      <div class="ww-card-header" style="display:flex;justify-content:space-between;align-items:center;gap:1rem;flex-wrap:wrap;">
        <div>
          <h2 class="ww-card-title">Advanced SLA Reporting</h2>
          <p class="ww-card-subtitle">
            Role-scoped SLA compliance, overdue queues, at-risk windows, daily trends, and approver accountability (UTC)
          </p>
        </div>
        <button
          type="button"
          class="ww-btn ww-btn-secondary ww-btn-sm"
          [disabled]="loading() || exporting()"
          (click)="exportCsv()"
        >
          {{ exporting() ? 'Exporting CSV...' : 'Export CSV' }}
        </button>
      </div>

      <div class="ww-card-body">
        <form class="sla-filters" [formGroup]="filterForm" (ngSubmit)="applyFilters()" novalidate>
          <div>
            <label class="ww-label" for="sla-wf">Workflow</label>
            <select id="sla-wf" class="ww-select" formControlName="workflowDefinitionId">
              <option value="">All Workflows</option>
              @for (wf of workflows(); track wf.id) {
                <option [value]="wf.id">{{ wf.name }} ({{ wf.code }})</option>
              }
            </select>
          </div>

          <div>
            <label class="ww-label" for="sla-approver">Approver</label>
            <select id="sla-approver" class="ww-select" formControlName="approverUserId">
              <option value="">All Approvers</option>
              @for (app of report()?.availableApprovers ?? []; track app.userId) {
                <option [value]="app.userId">{{ app.fullName }}</option>
              }
            </select>
          </div>

          <div>
            <label class="ww-label" for="sla-status">Task Status</label>
            <select id="sla-status" class="ww-select" formControlName="taskStatus">
              <option value="">All Tracked States</option>
              @for (st of taskStatuses; track st) {
                <option [value]="st">{{ st }}</option>
              }
            </select>
          </div>

          <div>
            <label class="ww-label" for="sla-from">From (UTC Date)</label>
            <input id="sla-from" type="date" class="ww-input" formControlName="fromUtc" />
          </div>

          <div>
            <label class="ww-label" for="sla-to">To (UTC Date)</label>
            <input id="sla-to" type="date" class="ww-input" formControlName="toUtc" />
          </div>

          <div class="sla-actions">
            <button type="submit" class="ww-btn ww-btn-primary ww-btn-sm" [disabled]="loading()">Apply</button>
            <button type="button" class="ww-btn ww-btn-secondary ww-btn-sm" [disabled]="loading()" (click)="resetFilters()">Reset</button>
          </div>
        </form>

        <app-error-banner [message]="errorMessage()" (dismiss)="errorMessage.set(null)" />

        @if (loading()) {
          <app-loading-state message="Computing SLA compliance, trends, and approver performance..." />
        } @else if (report(); as data) {
          <div class="sla-kpi-grid">
            <app-stat-card
              label="SLA Compliance"
              [value]="(data.summary.slaCompliancePercentage | number: '1.0-1') + '%'"
              [tone]="data.summary.slaCompliancePercentage >= 85 ? 'success' : data.summary.slaCompliancePercentage >= 60 ? 'warn' : 'danger'"
              [hint]="data.summary.completedWithinSlaCount + ' / ' + data.summary.finalizedTrackedTasks + ' finalized'"
            />
            <app-stat-card
              label="Tracked Tasks"
              [value]="data.summary.totalTrackedTasks"
              [hint]="data.summary.completedWithinSlaCount + ' within SLA'"
            />
            <app-stat-card
              label="Breached Tasks"
              [value]="data.summary.breachedTasksCount"
              tone="danger"
            />
            <app-stat-card
              label="Currently Overdue"
              [value]="data.summary.currentlyOverdueCount"
              tone="danger"
            />
            <app-stat-card
              label="At-Risk Open"
              [value]="data.summary.atRiskTasksCount"
              tone="warn"
              [hint]="'Within ' + data.summary.warningThresholdMinutes + 'm window'"
            />
            <app-stat-card
              label="Avg Overdue Duration"
              [value]="(data.summary.averageOverdueDurationMs | duration)"
              tone="navy"
            />
          </div>

          <p class="sla-caption">Denominator: {{ data.summary.complianceDenominatorDefinition }}</p>

          @if (data.summary.totalTrackedTasks === 0) {
            <app-empty-state
              title="No SLA-tracked tasks match your filters"
              message="Submit or assign human approval tasks with configured SLA minutes or widen your date range."
            />
          } @else {
            <div>
              <h3 class="sla-subhead">Daily SLA Compliance Trend (Green = Within SLA, Red = Breached)</h3>
              <div class="sla-trend-bars">
                @for (day of data.dailyTrends; track day.dateUtc) {
                  <div class="sla-day-col" [title]="day.dateUtc + ': ' + day.withinSlaCount + ' met, ' + day.breachedCount + ' breached'">
                    <div class="sla-day-stack">
                      <div class="sla-bar-ok" [style.height.%]="barPercent(day.withinSlaCount)"></div>
                      <div class="sla-bar-bad" [style.height.%]="barPercent(day.breachedCount)"></div>
                    </div>
                    <span class="sla-day-lbl ww-mono">{{ day.dateUtc }}</span>
                    <span class="sla-day-lbl">{{ day.compliancePercentage | number: '1.0-0' }}%</span>
                  </div>
                }
              </div>
            </div>

            <div class="sla-two-col">
              <div>
                <h3 class="sla-subhead">Workflow-Wise SLA Performance</h3>
                <div class="ww-table-wrap">
                  <table class="ww-table">
                    <thead>
                      <tr>
                        <th>Workflow</th>
                        <th>Tracked</th>
                        <th>Met</th>
                        <th>Breached</th>
                        <th>Compliance</th>
                      </tr>
                    </thead>
                    <tbody>
                      @for (wf of data.workflowPerformance; track wf.workflowDefinitionId) {
                        <tr>
                          <td>
                            <div><strong>{{ wf.workflowName }}</strong></div>
                            <div class="ww-mono" style="font-size:0.75rem;color:#64748b;">{{ wf.workflowCode }}</div>
                          </td>
                          <td>{{ wf.trackedTasks }}</td>
                          <td>{{ wf.withinSlaCount }}</td>
                          <td>{{ wf.breachedCount }}</td>
                          <td>{{ wf.compliancePercentage | number: '1.0-1' }}%</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              </div>

              <div>
                <h3 class="sla-subhead">Approver-Wise SLA Performance</h3>
                <div class="ww-table-wrap">
                  <table class="ww-table">
                    <thead>
                      <tr>
                        <th>Approver</th>
                        <th>Handled</th>
                        <th>Met</th>
                        <th>Breached</th>
                        <th>Compliance</th>
                      </tr>
                    </thead>
                    <tbody>
                      @for (app of data.approverPerformance; track app.approverName + ($index)) {
                        <tr>
                          <td>
                            <div><strong>{{ app.approverName }}</strong></div>
                            @if (app.approverEmail) {
                              <div class="ww-mono" style="font-size:0.75rem;color:#64748b;">{{ app.approverEmail }}</div>
                            }
                          </td>
                          <td>{{ app.handledTasks }}</td>
                          <td>{{ app.withinSlaCount }}</td>
                          <td>{{ app.breachedCount }}</td>
                          <td>{{ app.compliancePercentage | number: '1.0-1' }}%</td>
                        </tr>
                      }
                    </tbody>
                  </table>
                </div>
              </div>
            </div>

            <div>
              <h3 class="sla-subhead">SLA Deadline &amp; Breach Details ({{ data.taskDetails.length }})</h3>
              <div class="ww-table-wrap">
                <table class="ww-table">
                  <thead>
                    <tr>
                      <th>Task</th>
                      <th>Workflow</th>
                      <th>Assignee</th>
                      <th>Status</th>
                      <th>SLA State</th>
                      <th>Due (UTC)</th>
                      <th>Overdue</th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (t of data.taskDetails; track t.taskId) {
                      <tr>
                        <td>
                          <div><strong>{{ t.taskTitle }}</strong></div>
                          <div class="ww-mono" style="font-size:0.75rem;color:#64748b;">Attempt #{{ t.attemptNumber }}</div>
                        </td>
                        <td class="ww-mono">{{ t.workflowCode }}</td>
                        <td>{{ t.approverName || t.assignedRoleName || 'Unassigned' }}</td>
                        <td><app-status-badge [label]="t.status" /></td>
                        <td><app-status-badge [label]="t.slaState" [tone]="stateTone(t.slaState)" /></td>
                        <td class="ww-mono">{{ t.dueAtUtc | date: 'short' }}</td>
                        <td>{{ t.overdueDurationMs | duration }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            </div>
          }
        }
      </div>
    </section>
  `
})
export class SlaReportingSectionComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly analyticsApi = inject(AnalyticsApiService);

  readonly workflows = input<WorkflowDefinitionSummary[]>([]);
  readonly taskStatuses: HumanTaskStatusFilter[] = ['Pending', 'Claimed', 'Approved', 'Rejected', 'Expired'];

  readonly filterForm = this.fb.nonNullable.group({
    workflowDefinitionId: [''],
    approverUserId: [''],
    taskStatus: [''],
    fromUtc: [''],
    toUtc: ['']
  });

  readonly report = signal<AdvancedSlaReport | null>(null);
  readonly loading = signal(true);
  readonly exporting = signal(false);
  readonly errorMessage = signal<string | null>(null);

  readonly maxTrendBar = computed(() => {
    const days = this.report()?.dailyTrends ?? [];
    return Math.max(1, ...days.map((d) => Math.max(d.withinSlaCount, d.breachedCount)));
  });

  ngOnInit(): void {
    this.loadReport();
  }

  applyFilters(): void {
    this.loadReport();
  }

  resetFilters(): void {
    this.filterForm.reset({
      workflowDefinitionId: '',
      approverUserId: '',
      taskStatus: '',
      fromUtc: '',
      toUtc: ''
    });
    this.loadReport();
  }

  loadReport(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    this.analyticsApi
      .getSlaReport(this.buildFilter())
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (data) => this.report.set(data),
        error: (err) => this.errorMessage.set(parseApiError(err, 'Failed to load advanced SLA report.').message)
      });
  }

  exportCsv(): void {
    this.errorMessage.set(null);
    this.exporting.set(true);

    this.analyticsApi
      .exportSlaReportCsv(this.buildFilter())
      .pipe(finalize(() => this.exporting.set(false)))
      .subscribe({
        next: (blob) => {
          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url;
          a.download = `workweave-sla-report-${new Date().toISOString().slice(0, 10)}.csv`;
          a.click();
          URL.revokeObjectURL(url);
        },
        error: (err) => this.errorMessage.set(parseApiError(err, 'Failed to export SLA CSV report.').message)
      });
  }

  barPercent(count: number): number {
    if (count <= 0) return 4;
    return Math.max(10, Math.round((count / this.maxTrendBar()) * 100));
  }

  stateTone(state: SlaState): 'success' | 'warn' | 'danger' | 'info' | 'neutral' {
    switch (state) {
      case 'Met':
        return 'success';
      case 'AtRisk':
        return 'warn';
      case 'Overdue':
      case 'Breached':
        return 'danger';
      case 'OnTrack':
        return 'info';
      default:
        return 'neutral';
    }
  }

  private buildFilter(): SlaReportFilterParams {
    const raw = this.filterForm.getRawValue();
    return {
      workflowDefinitionId: raw.workflowDefinitionId || undefined,
      approverUserId: raw.approverUserId || undefined,
      taskStatus: (raw.taskStatus || undefined) as HumanTaskStatusFilter | undefined,
      fromUtc: raw.fromUtc ? `${raw.fromUtc}T00:00:00Z` : undefined,
      toUtc: raw.toUtc ? `${raw.toUtc}T23:59:59Z` : undefined
    };
  }
}
