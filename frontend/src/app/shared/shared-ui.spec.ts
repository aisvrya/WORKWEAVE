import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { UnauthorizedComponent } from '../features/placeholders/unauthorized.component';
import { RoleWorkspaceComponent } from '../features/placeholders/role-workspace.component';
import { EmptyStateComponent } from './components/empty-state/empty-state.component';
import { ErrorBannerComponent } from './components/error-banner/error-banner.component';
import { HighlightStatusDirective } from './directives/highlight-status.directive';

@Component({
  standalone: true,
  imports: [HighlightStatusDirective],
  template: `
    <span [appHighlightStatus]="'Completed'">Completed</span>
    <span [appHighlightStatus]="'Rejected'">Rejected</span>
    <span [appHighlightStatus]="'WaitingForApproval'">Pending</span>
    <span [appHighlightStatus]="'Other'">Other</span>
  `
})
class DirectiveHostComponent {}

describe('Shared UI Components, Directives & Placeholders', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [
        DirectiveHostComponent,
        ErrorBannerComponent,
        EmptyStateComponent,
        UnauthorizedComponent,
        RoleWorkspaceComponent
      ],
      providers: [provideRouter([])]
    }).compileComponents();
  });

  it('HighlightStatusDirective sets left border colors across workflow statuses', () => {
    const fixture = TestBed.createComponent(DirectiveHostComponent);
    fixture.detectChanges();
    const spans = fixture.nativeElement.querySelectorAll('span') as NodeListOf<HTMLSpanElement>;
    expect(spans[0].style.borderLeft).toContain('solid');
    expect(spans[1].style.borderLeft).toContain('solid');
    expect(spans[2].style.borderLeft).toContain('solid');
    expect(spans[3].style.borderLeft).toContain('transparent');
  });

  it('ErrorBannerComponent and EmptyStateComponent emit retry/dismiss/action events', () => {
    const errFixture = TestBed.createComponent(ErrorBannerComponent);
    const retrySpy = vi.fn();
    const dismissSpy = vi.fn();
    errFixture.componentInstance.retry.subscribe(retrySpy);
    errFixture.componentInstance.dismiss.subscribe(dismissSpy);
    errFixture.componentRef.setInput('message', 'Request failed');
    errFixture.componentRef.setInput('details', ['Detail 1']);
    errFixture.componentRef.setInput('showRetry', true);
    errFixture.detectChanges();

    const buttons = errFixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>;
    buttons.forEach((b) => b.click());
    expect(retrySpy).toHaveBeenCalled();
    expect(dismissSpy).toHaveBeenCalled();

    const emptyFixture = TestBed.createComponent(EmptyStateComponent);
    const actSpy = vi.fn();
    emptyFixture.componentInstance.action.subscribe(actSpy);
    emptyFixture.componentRef.setInput('title', 'Nothing here');
    emptyFixture.componentRef.setInput('message', 'Try later');
    emptyFixture.componentRef.setInput('actionLabel', 'Reload');
    emptyFixture.detectChanges();
    (emptyFixture.nativeElement.querySelector('button') as HTMLButtonElement).click();
    expect(actSpy).toHaveBeenCalled();
  });

  it('UnauthorizedComponent renders access restriction view', () => {
    const fixture = TestBed.createComponent(UnauthorizedComponent);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toBeTruthy();
  });
});
