import {
  Component,
  effect,
  ElementRef,
  HostListener,
  input,
  output,
  viewChild
} from '@angular/core';

@Component({
  selector: 'app-confirm-dialog',
  standalone: true,
  templateUrl: './confirm-dialog.component.html',
  styleUrl: './confirm-dialog.component.css'
})
export class ConfirmDialogComponent {
  readonly open = input(false);
  readonly title = input.required<string>();
  readonly message = input.required<string>();
  readonly subjectLabel = input<string | null>(null);
  readonly consequences = input<string[]>([]);
  readonly confirmLabel = input('Confirm');
  readonly cancelLabel = input('Cancel');
  readonly processing = input(false);
  readonly tone = input<'primary' | 'danger' | 'warn'>('primary');

  readonly confirm = output<void>();
  readonly cancel = output<void>();

  private readonly cancelBtn = viewChild<ElementRef<HTMLButtonElement>>('cancelBtn');
  private readonly confirmBtn = viewChild<ElementRef<HTMLButtonElement>>('confirmBtn');

  private wasOpen = false;
  private previousFocusedElement: HTMLElement | null = null;

  constructor() {
    effect(() => {
      const isOpen = this.open();
      if (isOpen && !this.wasOpen) {
        this.wasOpen = true;
        this.previousFocusedElement =
          typeof document !== 'undefined' ? (document.activeElement as HTMLElement | null) : null;
        queueMicrotask(() => {
          this.cancelBtn()?.nativeElement.focus();
        });
      } else if (!isOpen && this.wasOpen) {
        this.wasOpen = false;
        const target = this.previousFocusedElement;
        this.previousFocusedElement = null;
        if (target && target.isConnected) {
          queueMicrotask(() => {
            target.focus();
          });
        }
      }
    });
  }

  @HostListener('document:keydown', ['$event'])
  onDocumentKeydown(event: KeyboardEvent): void {
    if (!this.open()) {
      return;
    }

    if (event.key === 'Escape') {
      event.preventDefault();
      if (!this.processing()) {
        this.cancel.emit();
      }
      return;
    }

    if (event.key === 'Tab') {
      const focusables = [this.cancelBtn()?.nativeElement, this.confirmBtn()?.nativeElement].filter(
        (el): el is HTMLButtonElement => Boolean(el && !el.disabled)
      );
      if (focusables.length === 0) {
        event.preventDefault();
        return;
      }

      const first = focusables[0];
      const last = focusables[focusables.length - 1];
      const active = document.activeElement;

      if (event.shiftKey && (active === first || !focusables.includes(active as HTMLButtonElement))) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && (active === last || !focusables.includes(active as HTMLButtonElement))) {
        event.preventDefault();
        first.focus();
      }
    }
  }

  onBackdropClick(): void {
    if (!this.processing()) {
      this.cancel.emit();
    }
  }

  onCancel(): void {
    if (!this.processing()) {
      this.cancel.emit();
    }
  }

  onConfirm(): void {
    if (!this.processing()) {
      this.confirm.emit();
    }
  }
}
