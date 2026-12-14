import { ChangeDetectionStrategy, Component, input } from '@angular/core';

@Component({
  selector: 'app-stat-card',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="stat-card" [class]="'stat-card tone-' + tone()">
      <div class="stat-label">{{ label() }}</div>
      <div class="stat-value">
        @if (loading()) {
          <span class="stat-skeleton"></span>
        } @else {
          {{ value() }}
        }
      </div>
      @if (hint()) {
        <div class="stat-hint">{{ hint() }}</div>
      }
    </div>
  `,
  styles: `
    .stat-card {
      background: var(--ww-surface);
      border: 1px solid var(--ww-border);
      border-top: 3px solid var(--ww-blue-500);
      border-radius: var(--ww-radius-lg);
      padding: 16px 18px;
      box-shadow: var(--ww-shadow-sm);
    }
    .tone-navy { border-top-color: var(--ww-navy-900); }
    .tone-success { border-top-color: #16a34a; }
    .tone-warn { border-top-color: #d97706; }
    .tone-danger { border-top-color: #dc2626; }
    .stat-label {
      font-size: 12px;
      font-weight: 600;
      color: var(--ww-text-500);
      text-transform: uppercase;
      letter-spacing: 0.04em;
    }
    .stat-value {
      font-size: 26px;
      font-weight: 700;
      color: var(--ww-navy-900);
      margin-top: 6px;
      line-height: 1.2;
    }
    .stat-hint {
      font-size: 12px;
      color: var(--ww-text-500);
      margin-top: 6px;
    }
    .stat-skeleton {
      display: inline-block;
      width: 64px;
      height: 24px;
      border-radius: 6px;
      background: linear-gradient(90deg, #e2e8f0 25%, #f1f5f9 50%, #e2e8f0 75%);
    }
  `
})
export class StatCardComponent {
  readonly label = input.required<string>();
  readonly value = input.required<string | number>();
  readonly hint = input<string | null>(null);
  readonly tone = input<'blue' | 'navy' | 'success' | 'warn' | 'danger'>('blue');
  readonly loading = input(false);
}
