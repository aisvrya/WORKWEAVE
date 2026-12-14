import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ConfirmDialogComponent } from './confirm-dialog.component';

@Component({
  standalone: true,
  imports: [ConfirmDialogComponent],
  template: `
    <button type="button" class="trigger-btn" (click)="open.set(true)">Open</button>
    <app-confirm-dialog
      [open]="open()"
      title="Confirm Action"
      subjectLabel="Target Item"
      message="Are you sure?"
      [consequences]="['First consequence', 'Second consequence']"
      confirmLabel="Proceed"
      cancelLabel="Keep"
      [processing]="processing()"
      tone="danger"
      (confirm)="confirmedCount.update((v) => v + 1)"
      (cancel)="cancelled()"
    />
  `
})
class ConfirmDialogHostComponent {
  readonly open = signal(false);
  readonly processing = signal(false);
  readonly confirmedCount = signal(0);

  cancelled(): void {
    this.open.set(false);
  }
}

describe('ConfirmDialogComponent', () => {
  beforeEach(async () => {
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ConfirmDialogHostComponent]
    }).compileComponents();
  });

  it('renders dialog metadata when open, cancels on Escape, and blocks duplicate clicks while processing', () => {
    const fixture = TestBed.createComponent(ConfirmDialogHostComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();

    fixture.componentInstance.open.set(true);
    fixture.detectChanges();

    const dialog = fixture.nativeElement.querySelector('[role="dialog"]') as HTMLElement;
    expect(dialog).toBeTruthy();
    expect(dialog.getAttribute('aria-modal')).toBe('true');
    expect(dialog.textContent).toContain('Target Item');
    expect(dialog.textContent).toContain('First consequence');

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(fixture.componentInstance.open()).toBe(false);

    fixture.componentInstance.open.set(true);
    fixture.componentInstance.processing.set(true);
    fixture.detectChanges();

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(fixture.componentInstance.open()).toBe(true);

    const confirmBtn = fixture.nativeElement.querySelector('.dialog-footer .ww-btn-danger') as HTMLButtonElement;
    expect(confirmBtn.disabled).toBe(true);
    confirmBtn.click();
    expect(fixture.componentInstance.confirmedCount()).toBe(0);

    fixture.componentInstance.processing.set(false);
    fixture.detectChanges();
    confirmBtn.click();
    expect(fixture.componentInstance.confirmedCount()).toBe(1);
  });
});
