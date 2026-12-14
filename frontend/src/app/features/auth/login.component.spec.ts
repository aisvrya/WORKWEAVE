import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { LoginComponent } from './login.component';

describe('LoginComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [LoginComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    localStorage.removeItem('workweave_access_token');
    localStorage.removeItem('workweave_token_expires_utc');
    localStorage.removeItem('workweave_user');
    httpMock.verify();
  });

  it('displays Signing in... loading state while login request is pending and clears on error', () => {
    const fixture = TestBed.createComponent(LoginComponent);
    fixture.detectChanges();

    const component = fixture.componentInstance;
    component.form.setValue({
      email: 'employee@workweave.local',
      password: 'WrongPassword123!'
    });
    component.submit();
    fixture.detectChanges();

    const submitBtn = fixture.nativeElement.querySelector('button[type="submit"]') as HTMLButtonElement;
    expect(component.loading()).toBe(true);
    expect(submitBtn.disabled).toBe(true);
    expect(submitBtn.textContent?.trim()).toBe('Signing in...');

    const req = httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/login`);
    req.flush(
      { detail: 'Invalid email or password.' },
      { status: 401, statusText: 'Unauthorized' }
    );
    fixture.detectChanges();

    expect(component.loading()).toBe(false);
    expect(submitBtn.disabled).toBe(false);
    expect(submitBtn.textContent?.trim()).toBe('Sign In');
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Invalid email or password.');
  });
});
