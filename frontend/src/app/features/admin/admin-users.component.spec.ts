import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth/auth.service';
import { AdminUsersComponent } from './admin-users.component';

describe('AdminUsersComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminUsersComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({ id: 'admin-1', role: 'Admin' }).asReadonly()
          }
        }
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('requires confirmation before toggling user status and aborts cleanly on cancel', () => {
    const fixture = TestBed.createComponent(AdminUsersComponent);
    fixture.detectChanges();

    httpMock.expectOne(`${environment.apiBaseUrl}/api/users`).flush([
      {
        id: 'admin-1',
        fullName: 'Primary Admin',
        email: 'admin@workweave.local',
        role: 'Admin',
        department: 'IT',
        isActive: true,
        createdAtUtc: '2026-12-01T00:00:00Z',
        lastLoginAtUtc: null
      },
      {
        id: 'emp-1',
        fullName: 'Alice Employee',
        email: 'alice@workweave.local',
        role: 'Employee',
        department: 'HR',
        isActive: true,
        createdAtUtc: '2026-12-01T00:00:00Z',
        lastLoginAtUtc: null
      }
    ]);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/roles`).flush([
      { id: 'r-1', name: 'Admin', description: null },
      { id: 'r-2', name: 'Employee', description: null }
    ]);
    fixture.detectChanges();

    const buttons = Array.from(fixture.nativeElement.querySelectorAll('tbody button')) as HTMLButtonElement[];
    const aliceBtn = buttons.find((b) => b.textContent?.includes('Deactivate'))!;
    expect(aliceBtn).toBeTruthy();

    aliceBtn.click();
    fixture.detectChanges();

    const dialog = fixture.nativeElement.querySelector('[role="dialog"]') as HTMLElement;
    expect(dialog).toBeTruthy();
    expect(dialog.textContent).toContain('Alice Employee (alice@workweave.local)');
    httpMock.expectNone(`${environment.apiBaseUrl}/api/users/emp-1/status`);

    const cancelBtn = dialog.querySelector('.dialog-footer .ww-btn-secondary') as HTMLButtonElement;
    cancelBtn.click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();

    aliceBtn.click();
    fixture.detectChanges();

    const confirmBtn = fixture.nativeElement.querySelector('[role="dialog"] .ww-btn-danger') as HTMLButtonElement;
    confirmBtn.click();
    fixture.detectChanges();

    // Second click while processing must not dispatch a duplicate PATCH request.
    confirmBtn.click();

    const patchReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/users/emp-1/status`);
    expect(patchReq.request.method).toBe('PATCH');
    expect(patchReq.request.body).toEqual({ isActive: false });
    patchReq.flush({
      id: 'emp-1',
      fullName: 'Alice Employee',
      email: 'alice@workweave.local',
      role: 'Employee',
      department: 'HR',
      isActive: false,
      createdAtUtc: '2026-12-01T00:00:00Z',
      lastLoginAtUtc: null
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Alice Employee is now Inactive.');
  });
});
