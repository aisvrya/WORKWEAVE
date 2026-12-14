import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth/auth.service';
import { HumanTaskDto } from '../../core/models/task.models';
import { ApproverDashboardComponent } from './approver-dashboard.component';

describe('ApproverDashboardComponent', () => {
  let httpMock: HttpTestingController;

  const mockTask: HumanTaskDto = {
    id: 'task-1',
    workflowInstanceId: 'inst-1',
    workflowCode: 'EXPENSE',
    workflowName: 'Expense Approval',
    stepExecutionId: 'se-1',
    stepKey: 'manager_approval',
    stepName: 'Manager Approval',
    title: 'Approve Expense',
    instructions: 'Check receipt amount',
    status: 'Pending',
    assignedRoleId: 'role-approver',
    assignedRoleName: 'Approver',
    assignedToUserId: null,
    assignedToEmail: null,
    completedByUserId: null,
    decisionComment: null,
    allowRejection: true,
    isSlaBreached: false,
    createdAtUtc: '2026-12-09T00:00:00Z',
    claimedAtUtc: null,
    dueAtUtc: null,
    completedAtUtc: null
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ApproverDashboardComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({
              id: 'approver-1',
              email: 'approver@workweave.local',
              firstName: 'App',
              lastName: 'Rover',
              role: 'Approver'
            })
          }
        }
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('loads pending tasks and allows claiming and approving a task', () => {
    const fixture = TestBed.createComponent(ApproverDashboardComponent);
    fixture.detectChanges();

    const listReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/tasks`);
    listReq.flush([mockTask]);

    const component = fixture.componentInstance;
    expect(component.pendingCount()).toBe(1);

    component.claimTask(mockTask);
    const claimReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/tasks/task-1/claim`);
    expect(claimReq.request.method).toBe('POST');

    const claimedTask: HumanTaskDto = {
      ...mockTask,
      status: 'Claimed',
      assignedToUserId: 'approver-1',
      assignedToEmail: 'approver@workweave.local',
      claimedAtUtc: '2026-12-09T00:01:00Z'
    };

    claimReq.flush(claimedTask);

    const reloadAfterClaim = httpMock.expectOne(`${environment.apiBaseUrl}/api/tasks`);
    reloadAfterClaim.flush([claimedTask]);

    const detailReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances/inst-1`);
    detailReq.flush({
      id: 'inst-1',
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      workflowVersionId: 'ver-1',
      versionNumber: 1,
      currentStepId: 's-2',
      currentStepKey: 'manager_approval',
      currentStepName: 'Manager Approval',
      correlationKey: null,
      status: 'WaitingForApproval',
      priority: 'Normal',
      startedByUserId: 'emp-1',
      outcomeReason: null,
      createdAtUtc: '2026-12-09T00:00:00Z',
      startedAtUtc: '2026-12-09T00:00:00Z',
      dueAtUtc: null,
      completedAtUtc: null,
      lastUpdatedAtUtc: '2026-12-09T00:01:00Z',
      inputPayloadJson: '{"amount":1200}',
      stepExecutions: [],
      eventLogs: []
    });

    expect(component.canActOnSelected()).toBe(true);

    component.decisionForm.controls.comment.setValue('Verified receipt');
    component.submitDecision(true);

    const approveReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/tasks/task-1/approve`);
    expect(approveReq.request.method).toBe('POST');
    expect(approveReq.request.body).toEqual({ comment: 'Verified receipt' });
    approveReq.flush({
      task: { ...claimedTask, status: 'Approved', decisionComment: 'Verified receipt' },
      instanceStatus: 'Completed',
      nextStepKey: 'end'
    });

    const reloadAfterApprove = httpMock.expectOne(`${environment.apiBaseUrl}/api/tasks`);
    reloadAfterApprove.flush([]);

    const refreshDetail = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances/inst-1`);
    refreshDetail.flush({
      id: 'inst-1',
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      workflowVersionId: 'ver-1',
      versionNumber: 1,
      currentStepId: null,
      currentStepKey: null,
      currentStepName: null,
      correlationKey: null,
      status: 'Completed',
      priority: 'Normal',
      startedByUserId: 'emp-1',
      outcomeReason: null,
      createdAtUtc: '2026-12-09T00:00:00Z',
      startedAtUtc: '2026-12-09T00:00:00Z',
      dueAtUtc: null,
      completedAtUtc: '2026-12-09T00:02:00Z',
      lastUpdatedAtUtc: '2026-12-09T00:02:00Z',
      inputPayloadJson: '{"amount":1200}',
      stepExecutions: [],
      eventLogs: []
    });

    expect(component.successMessage()).toContain('approved');
  });

  it('supports task queue filters, inspects instance with attachments, rejects tasks, and blocks claimed-by-other actions', () => {
    const fixture = TestBed.createComponent(ApproverDashboardComponent);
    fixture.detectChanges();

    const overduePast = new Date(Date.now() - 3600_000).toISOString();
    const otherTask: HumanTaskDto = {
      ...mockTask,
      id: 'task-2',
      status: 'Claimed',
      assignedToUserId: 'approver-2',
      assignedToEmail: 'other@workweave.local',
      dueAtUtc: overduePast
    };
    const myClaimed: HumanTaskDto = {
      ...mockTask,
      id: 'task-3',
      status: 'Claimed',
      assignedToUserId: 'approver-1',
      assignedToEmail: 'approver@workweave.local'
    };

    httpMock.expectOne(`${environment.apiBaseUrl}/api/tasks`).flush([mockTask, otherTask, myClaimed]);
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    comp.activeFilter.set('Pending');
    expect(comp.filteredTasks().map((t) => t.id)).toEqual(['task-1']);
    comp.activeFilter.set('Mine');
    expect(comp.filteredTasks().map((t) => t.id)).toEqual(['task-3']);
    comp.activeFilter.set('Overdue');
    expect(comp.filteredTasks().map((t) => t.id)).toEqual(['task-2']);
    comp.activeFilter.set('All');

    // Inspect claimed-by-other task -> canActOnSelected false
    comp.inspectTask(otherTask);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/instances/inst-1`).flush({
      id: 'inst-1',
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      workflowVersionId: 'ver-1',
      versionNumber: 1,
      currentStepId: 's-2',
      currentStepKey: 'manager_approval',
      currentStepName: 'Manager Approval',
      correlationKey: null,
      status: 'WaitingForApproval',
      priority: 'Normal',
      startedByUserId: 'emp-1',
      outcomeReason: null,
      createdAtUtc: '2026-12-09T00:00:00Z',
      startedAtUtc: '2026-12-09T00:00:00Z',
      dueAtUtc: null,
      completedAtUtc: null,
      lastUpdatedAtUtc: '2026-12-09T00:01:00Z',
      inputPayloadJson: null,
      stepExecutions: [],
      eventLogs: []
    });
    fixture.detectChanges();
    httpMock.expectOne(`${environment.apiBaseUrl}/api/attachments/instances/inst-1`).flush([]);
    expect(comp.canActOnSelected()).toBe(false);

    // Reject own claimed task cleanly
    comp.selectedTask.set(myClaimed);
    comp.decisionForm.controls.comment.setValue('Insufficient documentation');
    comp.submitDecision(false);
    const rejReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/tasks/task-3/reject`);
    rejReq.flush({
      task: { ...myClaimed, status: 'Rejected' },
      instanceStatus: 'WaitingForRevision',
      nextStepKey: 'rev'
    });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/tasks`).flush([]);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/instances/inst-1`).flush({
      id: 'inst-1',
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      workflowVersionId: 'ver-1',
      versionNumber: 1,
      currentStepId: 's-3',
      currentStepKey: 'rev',
      currentStepName: 'Revise',
      correlationKey: null,
      status: 'WaitingForRevision',
      priority: 'Normal',
      startedByUserId: 'emp-1',
      outcomeReason: 'Insufficient documentation',
      createdAtUtc: '2026-12-09T00:00:00Z',
      startedAtUtc: '2026-12-09T00:00:00Z',
      dueAtUtc: null,
      completedAtUtc: null,
      lastUpdatedAtUtc: '2026-12-09T00:02:00Z',
      inputPayloadJson: null,
      stepExecutions: [],
      eventLogs: []
    });
    expect(comp.successMessage()).toContain('rejected');
  });
});
