import { Component, input, output } from '@angular/core';

@Component({
  selector: 'app-empty-state',
  standalone: true,
  template: `
    <div class="empty-box">
      <div class="empty-icon">◇</div>
      <h3>{{ title() }}</h3>
      <p>{{ message() }}</p>
      @if (actionLabel()) {
        <button type="button" class="ww-btn ww-btn-primary ww-btn-sm" (click)="action.emit()">
          {{ actionLabel() }}
        </button>
      }
    </div>
  `,
  styles: `
    .empty-box {
      text-align: center;
      padding: 40px 20px;
      color: var(--ww-text-500);
    }
    .empty-icon {
      width: 42px;
      height: 42px;
      margin: 0 auto 12px;
      border-radius: 12px;
      background: var(--ww-blue-50);
      color: var(--ww-blue-600);
      display: grid;
      place-items: center;
      font-size: 18px;
      font-weight: 700;
    }
    h3 {
      font-size: 15px;
      font-weight: 600;
      color: var(--ww-navy-900);
      margin-bottom: 6px;
    }
    p {
      font-size: 13px;
      max-width: 420px;
      margin: 0 auto 14px;
    }
  `
})
export class EmptyStateComponent {
  readonly title = input.required<string>();
  readonly message = input.required<string>();
  readonly actionLabel = input<string | null>(null);
  readonly action = output<void>();
}
