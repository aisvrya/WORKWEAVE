import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { environment } from '../../../../environments/environment';
import { InstanceDetailPanelComponent } from './instance-detail-panel.component';

describe('InstanceDetailPanelComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [InstanceDetailPanelComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('renders instance metadata, input JSON, step history, SLA badges, attachments, and emits close', () => {
    const fixture = TestBed.createComponent(InstanceDetailPanelComponent);
    const closeSpy = vi.fn();
    fixture.componentInstance.close.subscribe(closeSpy);

    fixture.componentRef.setInput('loading', false);
    fixture.componentRef.setInput('instance', {
      id: 'inst-100',
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Claim',
      workflowVersionId: 'ver-1',
      versionNumber: 2,
      currentStepId: 's-2',
      currentStepKey: 'mgr_review',
      currentStepName: 'Manager Review',
      correlationKey: 'EXP-100',
      status: 'WaitingForApproval',
      priority: 'High',
      startedByUserId: 'emp-1',
      outcomeReason: 'Escalated after timeout',
      createdAtUtc: '2026-12-14T08:00:00Z',
      startedAtUtc: '2026-12-14T08:00:00Z',
      dueAtUtc: '2026-12-14T10:00:00Z',
      completedAtUtc: null,
      lastUpdatedAtUtc: '2026-12-14T09:00:00Z',
      inputPayloadJson: '{"amount":450}',
      contextDataJson: null,
      stepExecutions: [
        {
          id: 'se-1',
          workflowStepId: 's-1',
          stepKey: 'start',
          stepName: 'Start',
          stepType: 'Start',
          attemptNumber: 1,
          status: 'Completed',
          executedByUserId: 'emp-1',
          takenTransitionId: null,
          inputDataJson: null,
          outputDataJson: null,
          errorMessage: null,
          durationMs: 12,
          isSlaBreached: true,
          startedAtUtc: '2026-12-14T08:00:00Z',
          completedAtUtc: '2026-12-14T08:00:01Z'
        }
      ],
      eventLogs: [
        {
          id: 'ev-1',
          eventType: 'TransitionEvaluated',
          actorUserId: 'emp-1',
          stepExecutionId: 'se-1',
          humanTaskId: null,
          stepKey: 'start',
          fromStepKey: 'start',
          toStepKey: 'mgr_review',
          summary: 'Routed to manager review',
          detailsJson: null,
          occurredAtUtc: '2026-12-14T08:00:01Z',
          recordedAtUtc: '2026-12-14T08:00:01Z'
        }
      ]
    });
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/attachments/instances/inst-100`).flush([]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Expense Claim');
    expect(fixture.nativeElement.textContent).toContain('"amount": 450');
    expect(fixture.nativeElement.textContent).toContain('Breached');
    expect(fixture.nativeElement.textContent).toContain('Routed to manager review');

    const closeBtn = fixture.nativeElement.querySelector('button') as HTMLButtonElement;
    closeBtn.click();
    expect(closeSpy).toHaveBeenCalled();
  });
});
