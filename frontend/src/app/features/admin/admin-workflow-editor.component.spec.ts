import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AdminWorkflowEditorComponent } from './admin-workflow-editor.component';

describe('AdminWorkflowEditorComponent', () => {
  let httpMock: HttpTestingController;

  const startSchemaJson = JSON.stringify({
    formFields: [
      {
        key: 'amount',
        label: 'Amount',
        type: 'number',
        validation: { required: true, min: 1 }
      },
      {
        key: 'department',
        label: 'Department',
        type: 'string',
        validation: { required: true }
      }
    ]
  });

  function setupTestBed(routeId: string): void {
    TestBed.configureTestingModule({
      imports: [AdminWorkflowEditorComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({ id: routeId })
            }
          }
        }
      ]
    });
    httpMock = TestBed.inject(HttpTestingController);
  }

  afterEach(() => {
    httpMock.verify();
  });

  it('preserves Start.ConfigurationJson and formFields when editing and saving a draft workflow', () => {
    setupTestBed('wf-rev');
    const fixture = TestBed.createComponent(AdminWorkflowEditorComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-rev`).flush({
      id: 'wf-rev',
      code: 'LEAVE_REV',
      name: 'Leave Revision Flow',
      description: 'AI generated draft',
      category: 'HR',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      updatedAtUtc: null,
      versions: [
        {
          id: 'ver-draft',
          workflowDefinitionId: 'wf-rev',
          versionNumber: 1,
          status: 'Draft',
          changeNotes: 'Initial AI draft',
          defaultSlaMinutes: 60,
          createdByUserId: 'admin-1',
          createdAtUtc: '2026-12-09T00:00:00Z',
          publishedAtUtc: null,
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
              configurationJson: startSchemaJson,
              positionX: 40,
              positionY: 20,
              createdAtUtc: '2026-12-09T00:00:00Z'
            },
            {
              id: 's-2',
              stepKey: 'manager_approval',
              name: 'Manager Approval',
              description: null,
              stepType: 'HumanApproval',
              sequenceOrder: 2,
              assignedRoleId: 'role-app',
              assignedRoleName: 'Approver',
              slaMinutes: 60,
              requiresApproval: true,
              allowRejection: true,
              configurationJson: null,
              positionX: 260,
              positionY: 20,
              createdAtUtc: '2026-12-09T00:00:00Z'
            },
            {
              id: 's-3',
              stepKey: 'revise_submission',
              name: 'Revise & Resubmit',
              description: null,
              stepType: 'EmployeeRevision',
              sequenceOrder: 3,
              assignedRoleId: null,
              assignedRoleName: null,
              slaMinutes: null,
              requiresApproval: false,
              allowRejection: false,
              configurationJson: null,
              positionX: 480,
              positionY: 20,
              createdAtUtc: '2026-12-09T00:00:00Z'
            },
            {
              id: 's-4',
              stepKey: 'end',
              name: 'Completed',
              description: null,
              stepType: 'End',
              sequenceOrder: 4,
              assignedRoleId: null,
              assignedRoleName: null,
              slaMinutes: null,
              requiresApproval: false,
              allowRejection: false,
              configurationJson: null,
              positionX: 700,
              positionY: 20,
              createdAtUtc: '2026-12-09T00:00:00Z'
            }
          ],
          transitions: [
            {
              id: 't-1',
              fromStepId: 's-1',
              fromStepKey: 'start',
              toStepId: 's-2',
              toStepKey: 'manager_approval',
              name: 'Submit',
              triggerType: 'Sequential',
              conditionExpression: null,
              priority: 1,
              isDefault: true,
              createdAtUtc: '2026-12-09T00:00:00Z'
            },
            {
              id: 't-2',
              fromStepId: 's-2',
              fromStepKey: 'manager_approval',
              toStepId: 's-4',
              toStepKey: 'end',
              name: 'Approve',
              triggerType: 'OnApproved',
              conditionExpression: null,
              priority: 1,
              isDefault: false,
              createdAtUtc: '2026-12-09T00:00:00Z'
            },
            {
              id: 't-3',
              fromStepId: 's-2',
              fromStepKey: 'manager_approval',
              toStepId: 's-3',
              toStepKey: 'revise_submission',
              name: 'Reject',
              triggerType: 'OnRejected',
              conditionExpression: null,
              priority: 2,
              isDefault: false,
              createdAtUtc: '2026-12-09T00:00:00Z'
            },
            {
              id: 't-4',
              fromStepId: 's-3',
              fromStepKey: 'revise_submission',
              toStepId: 's-2',
              toStepKey: 'manager_approval',
              name: 'Resubmit',
              triggerType: 'Sequential',
              conditionExpression: null,
              priority: 1,
              isDefault: true,
              createdAtUtc: '2026-12-09T00:00:00Z'
            }
          ]
        }
      ]
    });

    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/roles`).flush([
      { id: 'role-app', name: 'Approver', description: null }
    ]);

    fixture.detectChanges();

    const component = fixture.componentInstance;
    expect(component.stepsArray.at(0).controls['configurationJson'].value).toBe(startSchemaJson);
    expect(fixture.nativeElement.textContent).toContain('Schema Attached');

    // Modify approval SLA and save draft
    component.stepsArray.at(1).controls['slaMinutes'].setValue(120);
    component.saveOrCreate();

    const putReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-rev/versions/ver-draft`);
    expect(putReq.request.method).toBe('PUT');
    expect(putReq.request.body.steps[0].configurationJson).toBe(startSchemaJson);
    expect(JSON.parse(putReq.request.body.steps[0].configurationJson).formFields.length).toBe(2);
    expect(putReq.request.body.steps[0].positionX).toBe(40);
    expect(putReq.request.body.steps[1].slaMinutes).toBe(120);

    putReq.flush({
      id: 'ver-draft',
      workflowDefinitionId: 'wf-rev',
      versionNumber: 1,
      status: 'Draft',
      changeNotes: 'Initial AI draft',
      defaultSlaMinutes: 60,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      publishedAtUtc: null,
      archivedAtUtc: null,
      steps: putReq.request.body.steps,
      transitions: []
    });

    // saveDraft triggers a refresh
    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-rev`).flush({
      id: 'wf-rev',
      code: 'LEAVE_REV',
      name: 'Leave Revision Flow',
      description: 'AI generated draft',
      category: 'HR',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      updatedAtUtc: null,
      versions: []
    });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/roles`).flush([]);
  });

  it('preserves Start.ConfigurationJson when cloning a Published version to a new Draft', () => {
    setupTestBed('wf-pub');
    const fixture = TestBed.createComponent(AdminWorkflowEditorComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-pub`).flush({
      id: 'wf-pub',
      code: 'LEAVE_PUB',
      name: 'Published Leave Flow',
      description: null,
      category: 'HR',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      updatedAtUtc: null,
      versions: [
        {
          id: 'ver-pub',
          workflowDefinitionId: 'wf-pub',
          versionNumber: 1,
          status: 'Published',
          changeNotes: 'Published v1',
          defaultSlaMinutes: 60,
          createdByUserId: 'admin-1',
          createdAtUtc: '2026-12-09T00:00:00Z',
          publishedAtUtc: '2026-12-09T00:01:00Z',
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
              configurationJson: startSchemaJson,
              positionX: 0,
              positionY: 0,
              createdAtUtc: '2026-12-09T00:00:00Z'
            },
            {
              id: 's-2',
              stepKey: 'end',
              name: 'Done',
              description: null,
              stepType: 'End',
              sequenceOrder: 2,
              assignedRoleId: null,
              assignedRoleName: null,
              slaMinutes: null,
              requiresApproval: false,
              allowRejection: false,
              configurationJson: null,
              positionX: 220,
              positionY: 0,
              createdAtUtc: '2026-12-09T00:00:00Z'
            }
          ],
          transitions: [
            {
              id: 't-1',
              fromStepId: 's-1',
              fromStepKey: 'start',
              toStepId: 's-2',
              toStepKey: 'end',
              name: 'Finish',
              triggerType: 'Sequential',
              conditionExpression: null,
              priority: 1,
              isDefault: true,
              createdAtUtc: '2026-12-09T00:00:00Z'
            }
          ]
        }
      ]
    });

    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/roles`).flush([]);
    fixture.detectChanges();

    const component = fixture.componentInstance;
    component.createNewDraftVersion();

    const postReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-pub/versions`);
    expect(postReq.request.method).toBe('POST');
    expect(postReq.request.body.steps[0].configurationJson).toBe(startSchemaJson);

    postReq.flush({
      id: 'ver-draft-2',
      workflowDefinitionId: 'wf-pub',
      versionNumber: 2,
      status: 'Draft',
      changeNotes: 'Published v1',
      defaultSlaMinutes: 60,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:02:00Z',
      publishedAtUtc: null,
      archivedAtUtc: null,
      steps: [],
      transitions: []
    });

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-pub`).flush({
      id: 'wf-pub',
      code: 'LEAVE_PUB',
      name: 'Published Leave Flow',
      description: null,
      category: 'HR',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      updatedAtUtc: null,
      versions: []
    });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/roles`).flush([]);
  });

  it('commits non-empty From StepKey in starter graph and requires confirmation before publishing draft', () => {
    setupTestBed('new');
    const createFixture = TestBed.createComponent(AdminWorkflowEditorComponent);
    createFixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/roles`).flush([
      { id: 'role-app', name: 'Approver', description: null }
    ]);
    createFixture.detectChanges();

    const trFromInput = createFixture.nativeElement.querySelector('#tr-from-0') as HTMLInputElement;
    expect(trFromInput).toBeTruthy();
    expect(trFromInput.value).toBe('start');
    expect(createFixture.componentInstance.transitionsArray.at(0).get('fromStepKey')?.value).toBe('start');

    TestBed.resetTestingModule();
    setupTestBed('wf-draft');
    const editFixture = TestBed.createComponent(AdminWorkflowEditorComponent);
    editFixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-draft`).flush({
      id: 'wf-draft',
      code: 'TRAVEL_REQ',
      name: 'Travel Request',
      description: null,
      category: 'Operations',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      updatedAtUtc: null,
      versions: [
        {
          id: 'ver-1',
          workflowDefinitionId: 'wf-draft',
          versionNumber: 1,
          status: 'Draft',
          changeNotes: 'Initial',
          defaultSlaMinutes: 60,
          createdByUserId: 'admin-1',
          createdAtUtc: '2026-12-09T00:00:00Z',
          publishedAtUtc: null,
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
              configurationJson: null,
              positionX: 0,
              positionY: 0,
              createdAtUtc: '2026-12-09T00:00:00Z'
            },
            {
              id: 's-2',
              stepKey: 'end',
              name: 'End',
              description: null,
              stepType: 'End',
              sequenceOrder: 2,
              assignedRoleId: null,
              assignedRoleName: null,
              slaMinutes: null,
              requiresApproval: false,
              allowRejection: false,
              configurationJson: null,
              positionX: 220,
              positionY: 0,
              createdAtUtc: '2026-12-09T00:00:00Z'
            }
          ],
          transitions: [
            {
              id: 't-1',
              fromStepId: 's-1',
              fromStepKey: 'start',
              toStepId: 's-2',
              toStepKey: 'end',
              name: 'Finish',
              triggerType: 'Sequential',
              conditionExpression: null,
              priority: 1,
              isDefault: true,
              createdAtUtc: '2026-12-09T00:00:00Z'
            }
          ]
        }
      ]
    });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/roles`).flush([]);
    editFixture.detectChanges();

    editFixture.componentInstance.requestPublishSelectedDraft();
    editFixture.detectChanges();

    const dialog = editFixture.nativeElement.querySelector('[role="dialog"]') as HTMLElement;
    expect(dialog).toBeTruthy();
    expect(dialog.textContent).toContain('Travel Request (TRAVEL_REQ) — v1');
    httpMock.expectNone(`${environment.apiBaseUrl}/api/workflows/wf-draft/versions/ver-1/publish`);

    editFixture.componentInstance.cancelPublishDraft();
    editFixture.detectChanges();
    expect(editFixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();

    editFixture.componentInstance.requestPublishSelectedDraft();
    editFixture.detectChanges();
    editFixture.componentInstance.confirmPublishSelectedDraft();
    editFixture.detectChanges();

    const publishReq = httpMock.expectOne(
      `${environment.apiBaseUrl}/api/workflows/wf-draft/versions/ver-1/publish`
    );
    expect(publishReq.request.method).toBe('POST');
    publishReq.flush({
      id: 'ver-1',
      workflowDefinitionId: 'wf-draft',
      versionNumber: 1,
      status: 'Published',
      changeNotes: 'Initial',
      defaultSlaMinutes: 60,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      publishedAtUtc: '2026-12-09T00:05:00Z',
      archivedAtUtc: null,
      steps: [],
      transitions: []
    });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows/wf-draft`).flush({
      id: 'wf-draft',
      code: 'TRAVEL_REQ',
      name: 'Travel Request',
      description: null,
      category: 'Operations',
      isActive: true,
      createdByUserId: 'admin-1',
      createdAtUtc: '2026-12-09T00:00:00Z',
      updatedAtUtc: null,
      versions: []
    });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/roles`).flush([]);
  });
});
