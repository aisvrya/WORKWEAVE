import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { EmployeeDashboardComponent } from './employee-dashboard.component';

describe('EmployeeDashboardComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [EmployeeDashboardComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.removeItem('workweave_user');
    localStorage.removeItem('workweave_access_token');
    httpMock.verify();
  });

  it('loads published workflows, infers condition fields, and submits a workflow request', () => {
    const fixture = TestBed.createComponent(EmployeeDashboardComponent);
    fixture.detectChanges();

    const wfReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`);
    wfReq.flush([
      {
        id: 'wf-1',
        code: 'EXPENSE',
        name: 'Expense Approval',
        description: 'Approve employee expenses',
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

    const instReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`);
    instReq.flush([]);

    const wfDetailReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-1`);
    wfDetailReq.flush({
      id: 'wf-1',
      code: 'EXPENSE',
      name: 'Expense Approval',
      description: 'Approve employee expenses',
      category: 'Finance',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: null,
      versions: [
        {
          id: 'ver-1',
          workflowDefinitionId: 'wf-1',
          versionNumber: 1,
          status: 'Published',
          changeNotes: null,
          defaultSlaMinutes: 60,
          createdByUserId: 'admin-1',
          createdAtUtc: '2026-12-01T00:00:00Z',
          publishedAtUtc: '2026-12-01T01:00:00Z',
          archivedAtUtc: null,
          steps: [],
          transitions: [
            {
              id: 'tr-1',
              fromStepId: 's-1',
              fromStepKey: 'check',
              toStepId: 's-2',
              toStepKey: 'approve',
              name: 'High Value',
              triggerType: 'Conditional',
              conditionExpression: 'amount > 500 && department == "Finance"',
              priority: 1,
              isDefault: false,
              createdAtUtc: '2026-12-01T00:00:00Z'
            }
          ]
        }
      ]
    });

    const component = fixture.componentInstance;
    expect(component.availableWorkflows().length).toBe(1);
    expect(component.dynamicFields.length).toBe(2);

    component.dynamicFields.at(0).controls['value'].setValue('1200');
    component.dynamicFields.at(1).controls['value'].setValue('Finance');
    component.submitForm.controls.correlationKey.setValue('EXP-100');

    component.submitRequest();

    const postReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`);
    expect(postReq.request.method).toBe('POST');
    expect(postReq.request.body.inputPayload).toEqual({
      amount: 1200,
      department: 'Finance'
    });

    postReq.flush({
      id: 'inst-1',
      workflowDefinitionId: 'wf-1',
      workflowCode: 'EXPENSE',
      workflowName: 'Expense Approval',
      workflowVersionId: 'ver-1',
      versionNumber: 1,
      currentStepId: 's-2',
      currentStepKey: 'approve',
      currentStepName: 'Manager Approval',
      correlationKey: 'EXP-100',
      status: 'WaitingForApproval',
      priority: 'Normal',
      startedByUserId: 'emp-1',
      outcomeReason: null,
      createdAtUtc: '2026-12-09T00:00:00Z',
      startedAtUtc: '2026-12-09T00:00:00Z',
      dueAtUtc: null,
      completedAtUtc: null,
      lastUpdatedAtUtc: '2026-12-09T00:00:00Z',
      inputPayloadJson: '{"amount":1200,"department":"Finance"}',
      stepExecutions: [],
      eventLogs: []
    });

    const refreshInstReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`);
    refreshInstReq.flush([]);

    expect(component.successMessage()).toContain('EXPENSE');
  });

  it('reads Start.ConfigurationJson formFields and enforces validation rules when present', () => {
    const fixture = TestBed.createComponent(EmployeeDashboardComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`).flush([
      {
        id: 'wf-ai',
        code: 'AI_EXPENSE',
        name: 'AI Expense',
        description: null,
        category: 'Finance',
        isActive: true,
        createdByUserId: 'admin-1',
        createdAtUtc: '2026-12-09T00:00:00Z',
        updatedAtUtc: null,
        latestVersionNumber: 1,
        publishedVersionNumber: 1,
        publishedVersionId: 'ver-ai',
        versionCount: 1
      }
    ]);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`).flush([]);

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-ai`).flush({
      id: 'wf-ai',
      code: 'AI_EXPENSE',
      name: 'AI Expense',
      description: null,
      category: 'Finance',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      updatedAtUtc: null,
      versions: [
        {
          id: 'ver-ai',
          workflowDefinitionId: 'wf-ai',
          versionNumber: 1,
          status: 'Published',
          changeNotes: null,
          defaultSlaMinutes: 60,
          createdByUserId: 'admin-1',
          createdAtUtc: '2026-12-09T00:00:00Z',
          publishedAtUtc: '2026-12-09T00:05:00Z',
          archivedAtUtc: null,
          steps: [
            {
              id: 's-start',
              stepKey: 'start',
              name: 'Start',
              description: null,
              stepType: 'Start',
              sequenceOrder: 1,
              assignedRoleId: null,
              assignedRoleName: null,
              slaMinutes: null,
              requiresApproval: false,
              allowRejection: false,
              configurationJson: JSON.stringify({
                formFields: [
                  {
                    key: 'amount',
                    label: 'Expense Amount',
                    type: 'number',
                    validation: { required: true, min: 10 }
                  },
                  {
                    key: 'reason',
                    label: 'Justification',
                    type: 'string',
                    validation: { required: true, minLength: 5 }
                  }
                ]
              }),
              positionX: 0,
              positionY: 0,
              createdAtUtc: '2026-12-09T00:00:00Z'
            }
          ],
          transitions: []
        }
      ]
    });

    const component = fixture.componentInstance;
    expect(component.dynamicFields.length).toBe(2);
    expect(component.dynamicFields.at(0).controls['label'].value).toBe('Expense Amount');

    // Violates min:10 and minLength:5 -> blocks POST /api/instances
    component.dynamicFields.at(0).controls['value'].setValue('5');
    component.dynamicFields.at(1).controls['value'].setValue('hi');
    component.submitRequest();
    expect(component.submitForm.invalid).toBe(true);
    httpMock.expectNone(`${environment.apiBaseUrl}/api/instances`);

    // Valid values pass validation cleanly
    component.dynamicFields.at(0).controls['value'].setValue('250');
    component.dynamicFields.at(1).controls['value'].setValue('Conference travel');
    expect(component.submitForm.valid).toBe(true);
  });

  it('shows Revise Request only for owner instances WaitingForRevision and submits validated revision', () => {
    const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600 }));
    localStorage.setItem('workweave_access_token', `header.${payload}.sig`);
    localStorage.setItem(
      'workweave_user',
      JSON.stringify({
        id: 'emp-1',
        email: 'emp1@ww.local',
        fullName: 'Emp One',
        role: 'Employee',
        department: 'Engineering',
        isActive: true,
        lastLoginAtUtc: null
      })
    );

    const fixture = TestBed.createComponent(EmployeeDashboardComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`).flush([]);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`).flush([
      {
        id: 'inst-rev-1',
        workflowDefinitionId: 'wf-1',
        workflowCode: 'LEAVE',
        workflowName: 'Leave Approval',
        workflowVersionId: 'v1',
        versionNumber: 1,
        currentStepId: 'step-rev',
        currentStepKey: 'revise_submission',
        currentStepName: 'Revise & Resubmit',
        correlationKey: 'LEAVE-001',
        status: 'WaitingForRevision',
        priority: 'Normal',
        startedByUserId: 'emp-1',
        outcomeReason: 'Reduce days below 5',
        createdAtUtc: '2026-12-09T00:00:00Z',
        startedAtUtc: '2026-12-09T00:00:00Z',
        dueAtUtc: null,
        completedAtUtc: null,
        lastUpdatedAtUtc: '2026-12-09T00:01:00Z'
      },
      {
        id: 'inst-other-owner',
        workflowDefinitionId: 'wf-1',
        workflowCode: 'LEAVE',
        workflowName: 'Leave Approval',
        workflowVersionId: 'v1',
        versionNumber: 1,
        currentStepId: 'step-rev',
        currentStepKey: 'revise_submission',
        currentStepName: 'Revise & Resubmit',
        correlationKey: 'LEAVE-002',
        status: 'WaitingForRevision',
        priority: 'Normal',
        startedByUserId: 'emp-2',
        outcomeReason: 'Other user revision',
        createdAtUtc: '2026-12-09T00:00:00Z',
        startedAtUtc: '2026-12-09T00:00:00Z',
        dueAtUtc: null,
        completedAtUtc: null,
        lastUpdatedAtUtc: '2026-12-09T00:01:00Z'
      },
      {
        id: 'inst-waiting-approval',
        workflowDefinitionId: 'wf-1',
        workflowCode: 'LEAVE',
        workflowName: 'Leave Approval',
        workflowVersionId: 'v1',
        versionNumber: 1,
        currentStepId: 'step-app',
        currentStepKey: 'manager_approval',
        currentStepName: 'Manager Approval',
        correlationKey: 'LEAVE-003',
        status: 'WaitingForApproval',
        priority: 'Normal',
        startedByUserId: 'emp-1',
        outcomeReason: null,
        createdAtUtc: '2026-12-09T00:00:00Z',
        startedAtUtc: '2026-12-09T00:00:00Z',
        dueAtUtc: null,
        completedAtUtc: null,
        lastUpdatedAtUtc: '2026-12-09T00:01:00Z'
      }
    ]);

    fixture.detectChanges();

    const reviseButtons = Array.from(
      fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>
    ).filter((btn) => btn.textContent?.includes('Revise Request'));
    expect(reviseButtons.length).toBe(1);

    // Open revision editor
    reviseButtons[0].click();
    const getRevReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances/inst-rev-1/revision`);
    expect(getRevReq.request.method).toBe('GET');
    getRevReq.flush({
      instanceId: 'inst-rev-1',
      workflowDefinitionId: 'wf-1',
      workflowCode: 'LEAVE',
      workflowName: 'Leave Approval',
      versionNumber: 1,
      correlationKey: 'LEAVE-001',
      priority: 'Normal',
      status: 'WaitingForRevision',
      currentStepKey: 'revise_submission',
      currentStepName: 'Revise & Resubmit',
      revisionNotes: 'Please shorten trip to 4 days.',
      currentInputPayloadJson: '{"days":10,"reason":"Annual family vacation"}',
      formFields: [
        {
          key: 'days',
          label: 'Leave Days',
          type: 'number',
          validation: { required: true, min: 1, max: 30 }
        },
        {
          key: 'reason',
          label: 'Leave Reason',
          type: 'string',
          validation: { required: true, minLength: 4 }
        }
      ],
      dueAtUtc: null,
      lastUpdatedAtUtc: '2026-12-09T00:01:00Z'
    });

    fixture.detectChanges();
    httpMock.expectOne(`${environment.apiBaseUrl}/api/attachments/instances/inst-rev-1`).flush([]);

    const component = fixture.componentInstance;
    expect(fixture.nativeElement.textContent).toContain('Please shorten trip to 4 days.');
    expect(component.revisionFields.length).toBe(2);
    expect(component.revisionFields.at(0).controls['value'].value).toBe('10');
    expect(component.revisionFields.at(1).controls['value'].value).toBe('Annual family vacation');

    // Out-of-range value blocks POST /revise
    component.revisionFields.at(0).controls['value'].setValue('45');
    component.submitRevision();
    expect(component.revisionForm.invalid).toBe(true);
    httpMock.expectNone(`${environment.apiBaseUrl}/api/instances/inst-rev-1/revise`);

    // Valid edit + comment submits POST /revise and refreshes instances
    component.revisionFields.at(0).controls['value'].setValue('4');
    component.revisionFields.at(1).controls['value'].setValue('Short family trip');
    component.revisionForm.controls.revisionComment.setValue('Reduced to 4 days');
    component.submitRevision();

    const postRevReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances/inst-rev-1/revise`);
    expect(postRevReq.request.method).toBe('POST');
    expect(postRevReq.request.body).toEqual({
      inputPayload: { days: 4, reason: 'Short family trip' },
      revisionComment: 'Reduced to 4 days'
    });
    postRevReq.flush({
      id: 'inst-rev-1',
      workflowDefinitionId: 'wf-1',
      workflowCode: 'LEAVE',
      workflowName: 'Leave Approval',
      workflowVersionId: 'v1',
      versionNumber: 1,
      currentStepId: 'step-app',
      currentStepKey: 'manager_approval',
      currentStepName: 'Manager Approval',
      correlationKey: 'LEAVE-001',
      status: 'WaitingForApproval',
      priority: 'Normal',
      startedByUserId: 'emp-1',
      outcomeReason: null,
      createdAtUtc: '2026-12-09T00:00:00Z',
      startedAtUtc: '2026-12-09T00:00:00Z',
      dueAtUtc: null,
      completedAtUtc: null,
      lastUpdatedAtUtc: '2026-12-09T00:02:00Z',
      inputPayloadJson: '{"days":4,"reason":"Short family trip"}',
      contextDataJson: '{"days":4,"reason":"Short family trip"}',
      stepExecutions: [],
      eventLogs: []
    });

    httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`).flush([]);
    expect(component.activeRevisionContext()).toBeNull();
  });

  it('enforces FORMATRIX regex pattern validation and blocks invalid instance submission', () => {
    const fixture = TestBed.createComponent(EmployeeDashboardComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`).flush([
      {
        id: 'wf-regex',
        code: 'ASSET_TAG',
        name: 'Asset Tag Request',
        description: null,
        category: 'IT',
        isActive: true,
        createdByUserId: 'admin-1',
        createdAtUtc: '2026-12-01T00:00:00Z',
        updatedAtUtc: null,
        latestVersionNumber: 1,
        publishedVersionNumber: 1,
        publishedVersionId: 'ver-regex',
        versionCount: 1
      }
    ]);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`).flush([]);

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-regex`).flush({
      id: 'wf-regex',
      code: 'ASSET_TAG',
      name: 'Asset Tag Request',
      description: null,
      category: 'IT',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: null,
      versions: [
        {
          id: 'ver-regex',
          workflowDefinitionId: 'wf-regex',
          versionNumber: 1,
          status: 'Published',
          changeNotes: null,
          defaultSlaMinutes: 60,
          createdByUserId: 'admin-1',
          createdAtUtc: '2026-12-01T00:00:00Z',
          publishedAtUtc: '2026-12-01T01:00:00Z',
          archivedAtUtc: null,
          steps: [
            {
              id: 's-1',
              stepKey: 'start',
              name: 'Start',
              description: null,
              stepType: 'Start',
              sequenceOrder: 1,
              assignedRoleId: null,
              assignedRoleName: null,
              slaMinutes: null,
              requiresApproval: false,
              allowRejection: false,
              configurationJson: JSON.stringify({
                formFields: [
                  {
                    key: 'assetCode',
                    label: 'Asset Code',
                    type: 'string',
                    validation: {
                      required: true,
                      pattern: '^AST-[0-9]{4}$'
                    }
                  }
                ]
              }),
              positionX: 0,
              positionY: 0,
              createdAtUtc: '2026-12-01T00:00:00Z'
            }
          ],
          transitions: []
        }
      ]
    });

    const component = fixture.componentInstance;
    component.dynamicFields.at(0).controls['value'].setValue('INVALID-CODE');
    component.submitRequest();
    fixture.detectChanges();

    expect(component.submitForm.invalid).toBe(true);
    httpMock.expectNone(`${environment.apiBaseUrl}/api/instances`);

    component.dynamicFields.at(0).controls['value'].setValue('AST-1234');
    component.submitRequest();
    const postReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`);
    expect(postReq.request.body.inputPayload).toEqual({ assetCode: 'AST-1234' });
    postReq.flush({ id: 'inst-1', status: 'Completed' });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`).flush([]);
  });
});
