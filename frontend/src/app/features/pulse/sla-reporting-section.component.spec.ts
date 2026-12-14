import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { environment } from '../../../environments/environment';
import { SlaReportingSectionComponent } from './sla-reporting-section.component';

describe('SlaReportingSectionComponent', () => {
  let httpMock: HttpTestingController;

  const sampleReport = {
    generatedAtUtc: '2026-12-14T12:00:00Z',
    summary: {
      totalTrackedTasks: 4,
      finalizedTrackedTasks: 3,
      completedWithinSlaCount: 2,
      breachedTasksCount: 2,
      currentlyOverdueCount: 1,
      atRiskTasksCount: 1,
      slaCompliancePercentage: 66.67,
      averageOverdueDurationMs: 1800000,
      complianceDenominatorDefinition: 'CompletedWithinSlaCount / FinalizedTrackedTasks',
      warningThresholdMinutes: 60
    },
    dailyTrends: [
      { dateUtc: '2026-12-13', trackedCount: 2, withinSlaCount: 2, breachedCount: 0, compliancePercentage: 100 },
      { dateUtc: '2026-12-14', trackedCount: 2, withinSlaCount: 0, breachedCount: 2, compliancePercentage: 0 }
    ],
    workflowPerformance: [
      {
        workflowDefinitionId: 'wf-1',
        workflowCode: 'EXP',
        workflowName: 'Expense Approval',
        trackedTasks: 4,
        finalizedTasks: 3,
        withinSlaCount: 2,
        breachedCount: 2,
        overdueCount: 1,
        atRiskCount: 1,
        compliancePercentage: 66.67,
        averageOverdueDurationMs: 1800000
      }
    ],
    approverPerformance: [
      {
        approverUserId: 'app-1',
        approverName: 'Jane Approver',
        approverEmail: 'jane@w.local',
        handledTasks: 4,
        finalizedTasks: 3,
        withinSlaCount: 2,
        breachedCount: 2,
        overdueCount: 1,
        compliancePercentage: 66.67,
        averageOverdueDurationMs: 1800000
      }
    ],
    taskDetails: [
      {
        taskId: 't-1',
        workflowInstanceId: 'inst-1',
        workflowCode: 'EXP',
        workflowName: 'Expense Approval',
        taskTitle: 'Manager Review',
        status: 'Claimed',
        assignedRoleName: 'Approver',
        approverUserId: 'app-1',
        approverName: 'Jane Approver',
        approverEmail: 'jane@w.local',
        dueAtUtc: '2026-12-14T11:30:00Z',
        completedAtUtc: null,
        slaState: 'Overdue' as const,
        overdueDurationMs: 1800000,
        attemptNumber: 1
      }
    ],
    availableApprovers: [{ userId: 'app-1', fullName: 'Jane Approver', email: 'jane@w.local' }]
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SlaReportingSectionComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders KPI cards, trend bars, tables, applies/resets filters, and exports CSV', () => {
    const fixture = TestBed.createComponent(SlaReportingSectionComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/sla-report`).flush(sampleReport);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('66.7%');
    expect(fixture.nativeElement.textContent).toContain('Jane Approver');
    expect(fixture.nativeElement.textContent).toContain('Manager Review');

    const comp = fixture.componentInstance;
    expect(comp.stateTone('Met')).toBe('success');
    expect(comp.stateTone('AtRisk')).toBe('warn');
    expect(comp.stateTone('Overdue')).toBe('danger');
    expect(comp.stateTone('OnTrack')).toBe('info');
    expect(comp.barPercent(0)).toBe(4);

    // Apply filters
    comp.filterForm.patchValue({
      workflowDefinitionId: 'wf-1',
      approverUserId: 'app-1',
      taskStatus: 'Claimed',
      fromUtc: '2026-12-13',
      toUtc: '2026-12-14'
    });
    comp.applyFilters();
    const filteredReq = httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/api/analytics/sla-report`);
    expect(filteredReq.request.params.get('approverUserId')).toBe('app-1');
    expect(filteredReq.request.params.get('taskStatus')).toBe('Claimed');
    filteredReq.flush(sampleReport);

    // Export CSV
    const origCreate = URL.createObjectURL;
    const origRevoke = URL.revokeObjectURL;
    URL.createObjectURL = vi.fn(() => 'blob:csv');
    URL.revokeObjectURL = vi.fn();
    comp.exportCsv();
    const csvReq = httpMock.expectOne((req) => req.url === `${environment.apiBaseUrl}/api/analytics/sla-report/export`);
    csvReq.flush(new Blob(['TaskId\nt-1'], { type: 'text/csv' }));
    expect(URL.createObjectURL).toHaveBeenCalled();
    URL.createObjectURL = origCreate;
    URL.revokeObjectURL = origRevoke;

    // Reset filters -> empty dataset state
    comp.resetFilters();
    httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/sla-report`).flush({
      ...sampleReport,
      summary: { ...sampleReport.summary, totalTrackedTasks: 0 },
      dailyTrends: [],
      workflowPerformance: [],
      approverPerformance: [],
      taskDetails: []
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No SLA-tracked tasks match your filters');
  });

  it('displays error banner when SLA report API fails', () => {
    const fixture = TestBed.createComponent(SlaReportingSectionComponent);
    fixture.detectChanges();

    httpMock
      .expectOne(`${environment.apiBaseUrl}/api/analytics/sla-report`)
      .flush({ title: 'Invalid filter' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(fixture.componentInstance.errorMessage()).toBeTruthy();
  });
});
