import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { DashboardShellComponent } from './dashboard-shell.component';

@Component({ standalone: true, template: '' })
class DummyRouteComponent {}

describe('DashboardShellComponent', () => {
  const userSignal = signal({
    id: 'u-1',
    fullName: 'Very Long Employee Display Name For Mobile Overflow Check',
    email: 'employee@workweave.local',
    role: 'Employee',
    department: 'Operations',
    isActive: true,
    createdAtUtc: '2026-12-01T00:00:00Z',
    lastLoginAtUtc: null
  });

  const logoutSpy = vi.fn();

  beforeEach(async () => {
    logoutSpy.mockClear();

    await TestBed.configureTestingModule({
      imports: [DashboardShellComponent],
      providers: [
        provideRouter([{ path: '**', component: DummyRouteComponent }]),
        {
          provide: AuthService,
          useValue: {
            currentUser: userSignal.asReadonly(),
            userRole: () => 'Employee',
            logout: logoutSpy
          }
        }
      ]
    }).compileComponents();
  });

  it('opens mobile nav drawer, locks background main-area with inert, and closes on Escape', () => {
    const fixture = TestBed.createComponent(DashboardShellComponent);
    fixture.detectChanges();

    const menuBtn = fixture.nativeElement.querySelector('.menu-btn') as HTMLButtonElement;
    const mainArea = fixture.nativeElement.querySelector('.main-area') as HTMLElement;
    const sidebar = fixture.nativeElement.querySelector('#primary-sidebar-nav') as HTMLElement;

    expect(menuBtn.getAttribute('aria-expanded')).toBe('false');
    expect(mainArea.hasAttribute('inert')).toBe(false);
    expect(sidebar.classList.contains('open')).toBe(false);

    menuBtn.click();
    fixture.detectChanges();

    expect(menuBtn.getAttribute('aria-expanded')).toBe('true');
    expect(sidebar.classList.contains('open')).toBe(true);
    expect(mainArea.hasAttribute('inert')).toBe(true);
    expect(mainArea.getAttribute('aria-hidden')).toBe('true');

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();

    expect(fixture.componentInstance.mobileNavOpen()).toBe(false);
    expect(sidebar.classList.contains('open')).toBe(false);
    expect(mainArea.hasAttribute('inert')).toBe(false);
  });

  it('closes mobile nav drawer when a navigation link or backdrop is clicked and keeps sign out accessible', async () => {
    const fixture = TestBed.createComponent(DashboardShellComponent);
    fixture.detectChanges();

    fixture.componentInstance.toggleMobileNav();
    fixture.detectChanges();
    expect(fixture.componentInstance.mobileNavOpen()).toBe(true);

    const navLink = fixture.nativeElement.querySelector('.nav-item') as HTMLAnchorElement;
    navLink.click();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(fixture.componentInstance.mobileNavOpen()).toBe(false);

    const signoutBtn = fixture.nativeElement.querySelector('.signout-btn') as HTMLButtonElement;
    expect(signoutBtn.textContent?.trim()).toBe('Sign out');
    signoutBtn.click();
    expect(logoutSpy).toHaveBeenCalledWith(true);
  });
});
