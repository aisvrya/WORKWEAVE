import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AdminWorkflowsComponent } from './admin-workflows.component';

describe('AdminWorkflowsComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminWorkflowsComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('loads workflows and filters by search text and publication status', () => {
    const fixture = TestBed.createComponent(AdminWorkflowsComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`).flush([
      {
        id: 'wf-1',
        code: 'INV_APP',
        name: 'Invoice Approval',
        description: 'Vendor invoices',
        category: 'Finance',
        isActive: true,
        createdByUserId: 'a-1',
        createdAtUtc: '2026-12-01T00:00:00Z',
        updatedAtUtc: null,
        latestVersionNumber: 1,
        publishedVersionNumber: 1,
        publishedVersionId: 'ver-1',
        versionCount: 1
      },
      {
        id: 'wf-2',
        code: 'HR_DRAFT',
        name: 'Draft Onboarding',
        description: null,
        category: 'HR',
        isActive: true,
        createdByUserId: 'a-1',
        createdAtUtc: '2026-12-02T00:00:00Z',
        updatedAtUtc: null,
        latestVersionNumber: 1,
        publishedVersionNumber: null,
        publishedVersionId: null,
        versionCount: 1
      }
    ]);
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    expect(comp.filteredWorkflows().length).toBe(2);

    comp.statusFilter.set('DraftOnly');
    expect(comp.filteredWorkflows().map((w) => w.code)).toEqual(['HR_DRAFT']);

    comp.statusFilter.set('All');
    comp.searchTerm.set('finance');
    expect(comp.filteredWorkflows().map((w) => w.code)).toEqual(['INV_APP']);
  });
});
