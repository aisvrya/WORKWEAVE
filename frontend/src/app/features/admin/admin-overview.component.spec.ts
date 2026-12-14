import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AdminOverviewComponent } from './admin-overview.component';

describe('AdminOverviewComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminOverviewComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('loads overview metrics, renders SectionCard content projection, and applies HighlightStatusDirective', () => {
    const fixture = TestBed.createComponent(AdminOverviewComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`).flush([
      {
        id: 'wf-1',
        code: 'LEAVE_V1',
        name: 'Leave Request',
        description: null,
        category: 'HR',
        isActive: true,
        createdByUserId: 'a-1',
        createdAtUtc: '2026-12-01T00:00:00Z',
        updatedAtUtc: null,
        latestVersionNumber: 1,
        publishedVersionNumber: 1,
        publishedVersionId: 'v-1',
        versionCount: 1
      }
    ]);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/users`).flush([
      {
        id: 'u-1',
        email: 'admin@workweave.local',
        fullName: 'Admin',
        role: 'Admin',
        department: 'IT',
        isActive: true,
        lastLoginAtUtc: null
      }
    ]);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/analytics/overview`).flush({
      accessibleWorkflowCount: 1,
      summary: {
        totalInstances: 5,
        pendingCount: 0,
        runningCount: 0,
        waitingForApprovalCount: 1,
        waitingForRevisionCount: 0,
        completedCount: 4,
        rejectedCount: 0,
        failedCount: 0,
        cancelledCount: 0,
        averageCompletionTimeMs: 12000,
        completionRatePercent: 80,
        slaBreachCount: 0,
        slaBreachedInstanceCount: 0,
        slaBreachPercentage: 0,
        reworkCount: 1
      },
      topBottlenecks: [],
      workflowBreakdowns: []
    });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/notifications/outbox?limit=20`).flush([
      {
        id: 'msg-1',
        eventKey: 'k-1',
        notificationType: 'HumanTaskAssigned',
        workflowInstanceId: null,
        humanTaskId: null,
        recipientEmail: 'app@w.local',
        subject: 'Approval Required',
        status: 'Sent',
        retryCount: 0,
        nextAttemptAtUtc: '2026-12-14T00:00:00Z',
        sentAtUtc: '2026-12-14T00:00:05Z',
        lastError: null,
        createdAtUtc: '2026-12-14T00:00:00Z'
      }
    ]);

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Email Notifications');
    expect(fixture.nativeElement.textContent).toContain('1 / 0 / 0');

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Configured Workflows');
    expect(text).toContain('LEAVE_V1');
    expect(text).toContain('80%');

    const row = fixture.nativeElement.querySelector('tbody tr') as HTMLTableRowElement;
    expect(row).toBeTruthy();
    expect(row.style.borderLeft).toContain('solid');
  });
});
