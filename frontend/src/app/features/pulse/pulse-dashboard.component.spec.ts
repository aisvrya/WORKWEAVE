import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { PulseDashboardComponent } from './pulse-dashboard.component';

describe('PulseDashboardComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PulseDashboardComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('loads overview and workflow deep-dive analytics and builds the Directly-Follows Graph layout', () => {
    const fixture = TestBed.createComponent(PulseDashboardComponent);
    fixture.detectChanges();

    const wfReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`);
    wfReq.flush([
      {
        id: 'wf-1',
        code: 'EXPENSE',
        name: 'Expense Approval',
        description: null,
        category: 'Finance',
        isActive: true,
        createdByUserId: 'admin-1',
        createdAtUtc: '2026-12-01T00:00:00Z',
        updatedAtUtc: null,
        latestVersionNumber: 1,
        publishedVersionNumber: 1,
        publishedVersionId: 'ver-1',
        versionCount: 1
      }
    ]);

    const overviewReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/overview`);
    overviewReq.flush({
      accessibleWorkflowCount: 1,
      summary: {
        totalInstances: 10,
        pendingCount: 1,
        runningCount: 1,
        waitingForApprovalCount: 2,
        waitingForRevisionCount: 1,
        completedCount: 4,
        rejectedCount: 1,
        failedCount: 0,
        cancelledCount: 0,
        averageCompletionTimeMs: 90000,
        completionRatePercent: 40,
        slaBreachCount: 2,
        slaBreachedInstanceCount: 2,
        slaBreachPercentage: 20,
        reworkCount: 1
      },
      topBottlenecks: [],
      workflowBreakdowns: [
        {
          workflowDefinitionId: 'wf-1',
          workflowCode: 'EXPENSE',
          workflowName: 'Expense Approval',
          totalInstances: 10,
          completedCount: 5,
          completionRatePercent: 50,
          slaBreachCount: 2,
          reworkCount: 1
        }
      ]
    });

    const detailReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/workflows/wf-1`);
    detailReq.flush({
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      summary: {
        totalInstances: 10,
        pendingCount: 1,
        runningCount: 1,
        waitingForApprovalCount: 2,
        waitingForRevisionCount: 1,
        completedCount: 4,
        rejectedCount: 1,
        failedCount: 0,
        cancelledCount: 0,
        averageCompletionTimeMs: 90000,
        completionRatePercent: 40,
        slaBreachCount: 2,
        slaBreachedInstanceCount: 2,
        slaBreachPercentage: 20,
        reworkCount: 1
      },
      stepMetrics: [],
      frequentPaths: [
        {
          path: 'start -> manager_approval -> end',
          steps: ['start', 'manager_approval', 'end'],
          frequency: 5,
          percentage: 50
        }
      ]
    });

    const bottlenecksReq = httpMock.expectOne(
      `${environment.apiBaseUrl}/api/analytics/workflows/wf-1/bottlenecks`
    );
    bottlenecksReq.flush({
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      bottlenecks: [
        {
          rank: 1,
          workflowDefinitionId: 'wf-1',
          workflowCode: 'EXPENSE',
          stepKey: 'manager_approval',
          stepName: 'Manager Approval',
          stepType: 'HumanApproval',
          executionCount: 8,
          completedCount: 6,
          averageDurationMs: 65000,
          minDurationMs: 12000,
          maxDurationMs: 180000,
          slaBreachCount: 2,
          reworkCount: 1
        }
      ]
    });

    const graphReq = httpMock.expectOne(
      `${environment.apiBaseUrl}/api/analytics/workflows/wf-1/process-graph`
    );
    graphReq.flush({
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      totalInstancesAnalyzed: 10,
      nodes: [
        {
          stepKey: 'start',
          stepName: 'Start',
          stepType: 'Start',
          executionCount: 10,
          averageDurationMs: 20,
          slaBreachCount: 0,
          reworkCount: 0
        },
        {
          stepKey: 'manager_approval',
          stepName: 'Manager Approval',
          stepType: 'HumanApproval',
          executionCount: 10,
          averageDurationMs: 65000,
          slaBreachCount: 2,
          reworkCount: 1
        }
      ],
      edges: [
        {
          sourceStepKey: 'start',
          targetStepKey: 'manager_approval',
          frequency: 10,
          percentageOfTransitions: 100,
          averageSourceDurationMs: 20
        }
      ]
    });

    const reworkReq = httpMock.expectOne(
      `${environment.apiBaseUrl}/api/analytics/workflows/wf-1/rework`
    );
    reworkReq.flush({
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      totalInstances: 10,
      instancesWithReworkCount: 1,
      reworkRatePercent: 10,
      totalReworkExecutions: 1,
      steps: [
        {
          stepKey: 'manager_approval',
          stepName: 'Manager Approval',
          totalExecutions: 10,
          reworkCount: 1,
          maxAttemptNumber: 2,
          reworkRatePercent: 10
        }
      ]
    });

    httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/sla-report`).flush({
      generatedAtUtc: '2026-12-14T12:00:00Z',
      summary: {
        totalTrackedTasks: 0,
        finalizedTrackedTasks: 0,
        completedWithinSlaCount: 0,
        breachedTasksCount: 0,
        currentlyOverdueCount: 0,
        atRiskTasksCount: 0,
        slaCompliancePercentage: 0,
        averageOverdueDurationMs: null,
        complianceDenominatorDefinition: 'CompletedWithinSlaCount / FinalizedTrackedTasks',
        warningThresholdMinutes: 60
      },
      dailyTrends: [],
      workflowPerformance: [],
      approverPerformance: [],
      taskDetails: [],
      availableApprovers: []
    });

    fixture.detectChanges();
    const component = fixture.componentInstance;

    expect(component.activeSummary()?.totalInstances).toBe(10);
    expect(component.activeSummary()?.waitingForRevisionCount).toBe(1);
    expect(component.bottleneckRankings().length).toBe(1);
    expect(component.graphLayout()?.nodes.length).toBe(2);
    expect(component.graphLayout()?.edges.length).toBe(1);
    expect(fixture.nativeElement.textContent).toContain('1 awaiting revision');
    expect(fixture.nativeElement.textContent).toContain('Waiting Revision');
  });

  it('keeps workflow selection synchronized across Inspect Workflow select, heading, and APIs on filter Apply and Reset', () => {
    const fixture = TestBed.createComponent(PulseDashboardComponent);
    fixture.detectChanges();

    const workflows = [
      {
        id: 'wf-1',
        code: 'EXPENSE',
        name: 'Expense Approval',
        description: null,
        category: 'Finance',
        isActive: true,
        createdByUserId: 'admin-1',
        createdAtUtc: '2026-12-01T00:00:00Z',
        updatedAtUtc: null,
        latestVersionNumber: 1,
        publishedVersionNumber: 1,
        publishedVersionId: 'ver-1',
        versionCount: 1
      },
      {
        id: 'wf-2',
        code: 'LEAVE',
        name: 'Leave Approval',
        description: null,
        category: 'HR',
        isActive: true,
        createdByUserId: 'admin-1',
        createdAtUtc: '2026-12-01T00:00:00Z',
        updatedAtUtc: null,
        latestVersionNumber: 1,
        publishedVersionNumber: 1,
        publishedVersionId: 'ver-2',
        versionCount: 1
      }
    ];

    const makeSummary = (total: number) => ({
      totalInstances: total,
      pendingCount: 0,
      runningCount: 0,
      waitingForApprovalCount: 0,
      waitingForRevisionCount: 0,
      completedCount: total,
      rejectedCount: 0,
      failedCount: 0,
      cancelledCount: 0,
      averageCompletionTimeMs: 5000,
      completionRatePercent: total > 0 ? 100 : 0,
      slaBreachCount: 0,
      slaBreachedInstanceCount: 0,
      slaBreachPercentage: 0,
      reworkCount: 0
    });

    const flushDetail = (wfId: string, wfCode: string, wfName: string, querySuffix = '') => {
      httpMock
        .expectOne(`${environment.apiBaseUrl}/api/analytics/workflows/${wfId}${querySuffix}`)
        .flush({
          workflowDefinitionId: wfId,
          workflowCode: wfCode,
          workflowName: wfName,
          summary: makeSummary(2),
          stepMetrics: [],
          frequentPaths: []
        });
      httpMock
        .expectOne(`${environment.apiBaseUrl}/api/analytics/workflows/${wfId}/bottlenecks${querySuffix}`)
        .flush({
          workflowDefinitionId: wfId,
          workflowCode: wfCode,
          workflowName: wfName,
          bottlenecks: []
        });
      httpMock
        .expectOne(`${environment.apiBaseUrl}/api/analytics/workflows/${wfId}/process-graph${querySuffix}`)
        .flush({
          workflowDefinitionId: wfId,
          workflowCode: wfCode,
          workflowName: wfName,
          totalInstancesAnalyzed: 2,
          nodes: [
            {
              stepKey: 'start',
              stepName: 'Start',
              stepType: 'Start',
              executionCount: 2,
              averageDurationMs: 10,
              slaBreachCount: 0,
              reworkCount: 0
            }
          ],
          edges: []
        });
      httpMock
        .expectOne(`${environment.apiBaseUrl}/api/analytics/workflows/${wfId}/rework${querySuffix}`)
        .flush({
          workflowDefinitionId: wfId,
          workflowCode: wfCode,
          workflowName: wfName,
          totalInstances: 2,
          instancesWithReworkCount: 0,
          reworkRatePercent: 0,
          totalReworkExecutions: 0,
          steps: []
        });
    };

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`).flush(workflows);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/overview`).flush({
      accessibleWorkflowCount: 2,
      summary: makeSummary(4),
      topBottlenecks: [],
      workflowBreakdowns: [
        {
          workflowDefinitionId: 'wf-1',
          workflowCode: 'EXPENSE',
          workflowName: 'Expense Approval',
          totalInstances: 2,
          completedCount: 2,
          completionRatePercent: 100,
          slaBreachCount: 0,
          reworkCount: 0
        }
      ]
    });
    flushDetail('wf-1', 'EXPENSE', 'Expense Approval');
    httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/sla-report`).flush({
      generatedAtUtc: '2026-12-14T12:00:00Z',
      summary: {
        totalTrackedTasks: 0,
        finalizedTrackedTasks: 0,
        completedWithinSlaCount: 0,
        breachedTasksCount: 0,
        currentlyOverdueCount: 0,
        atRiskTasksCount: 0,
        slaCompliancePercentage: 0,
        averageOverdueDurationMs: null,
        complianceDenominatorDefinition: 'CompletedWithinSlaCount / FinalizedTrackedTasks',
        warningThresholdMinutes: 60
      },
      dailyTrends: [],
      workflowPerformance: [],
      approverPerformance: [],
      taskDetails: [],
      availableApprovers: []
    });
    fixture.detectChanges();

    const component = fixture.componentInstance;
    component.onDeepDiveWorkflowChange('wf-2');
    flushDetail('wf-2', 'LEAVE', 'Leave Approval');
    fixture.detectChanges();

    const selectEl = fixture.nativeElement.querySelector('#deepdive-select') as HTMLSelectElement;
    expect(component.selectedWorkflowId()).toBe('wf-2');
    expect(selectEl.value).toBe('wf-2');
    expect(fixture.nativeElement.textContent).toContain('Directly-Follows Graph — Leave Approval');

    // Apply a status filter and verify Inspect Workflow stays synced to wf-2 after overview refresh.
    component.filterForm.controls.status.setValue('Completed');
    component.applyFilters();
    httpMock
      .expectOne(`${environment.apiBaseUrl}/api/analytics/overview?status=Completed`)
      .flush({
        accessibleWorkflowCount: 2,
        summary: makeSummary(2),
        topBottlenecks: [],
        workflowBreakdowns: []
      });
    flushDetail('wf-2', 'LEAVE', 'Leave Approval', '?status=Completed');
    fixture.detectChanges();

    const selectAfterApply = fixture.nativeElement.querySelector('#deepdive-select') as HTMLSelectElement;
    expect(component.selectedWorkflowId()).toBe('wf-2');
    expect(component.deepDiveWorkflowControl.value).toBe('wf-2');
    expect(selectAfterApply.value).toBe('wf-2');
    expect(fixture.nativeElement.textContent).toContain('Directly-Follows Graph — Leave Approval');

    // Reset filters and verify dropdown + heading remain synchronized to wf-2.
    component.resetFilters();
    httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/overview`).flush({
      accessibleWorkflowCount: 2,
      summary: makeSummary(4),
      topBottlenecks: [],
      workflowBreakdowns: []
    });
    flushDetail('wf-2', 'LEAVE', 'Leave Approval');
    fixture.detectChanges();

    const selectAfterReset = fixture.nativeElement.querySelector('#deepdive-select') as HTMLSelectElement;
    expect(component.selectedWorkflowId()).toBe('wf-2');
    expect(selectAfterReset.value).toBe('wf-2');
    expect(fixture.nativeElement.textContent).toContain('Directly-Follows Graph — Leave Approval');
  });
});
