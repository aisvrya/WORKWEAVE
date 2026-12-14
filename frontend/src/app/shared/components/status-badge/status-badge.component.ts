import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

@Component({
  selector: 'app-status-badge',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <span class="badge" [class]="'badge badge-' + variant()">
      {{ label() }}
    </span>
  `,
  styles: `
    .badge {
      display: inline-flex;
      align-items: center;
      padding: 3px 9px;
      border-radius: 999px;
      font-size: 11px;
      font-weight: 700;
      letter-spacing: 0.02em;
      border: 1px solid transparent;
      white-space: nowrap;
    }
    .badge-success {
      background: var(--ww-success-bg);
      color: var(--ww-success-text);
      border-color: var(--ww-success-border);
    }
    .badge-info {
      background: var(--ww-blue-50);
      color: var(--ww-blue-600);
      border-color: var(--ww-blue-100);
    }
    .badge-warn {
      background: var(--ww-warn-bg);
      color: var(--ww-warn-text);
      border-color: var(--ww-warn-border);
    }
    .badge-danger {
      background: var(--ww-danger-bg);
      color: var(--ww-danger-text);
      border-color: var(--ww-danger-border);
    }
    .badge-neutral {
      background: #f1f5f9;
      color: var(--ww-text-700);
      border-color: #cbd5e1;
    }
    .badge-navy {
      background: #e6ecf7;
      color: var(--ww-navy-900);
      border-color: #c2d0eb;
    }
  `
})
export class StatusBadgeComponent {
  readonly label = input.required<string>();
  readonly tone = input<'auto' | 'success' | 'info' | 'warn' | 'danger' | 'neutral' | 'navy'>('auto');

  readonly variant = computed(() => {
    const explicit = this.tone();
    if (explicit !== 'auto') {
      return explicit;
    }

    const normalized = this.label().trim().toLowerCase();
    switch (normalized) {
      case 'published':
      case 'active':
      case 'completed':
      case 'approved':
        return 'success';
      case 'draft':
      case 'pending':
      case 'waitingforapproval':
      case 'waitingforrevision':
      case 'revisionrequested':
        return 'warn';
      case 'inactive':
      case 'rejected':
      case 'failed':
        return 'danger';
      case 'admin':
        return 'navy';
      case 'approver':
      case 'running':
      case 'revisionsubmitted':
      case 'workflowresumed':
        return 'info';
      default:
        return 'neutral';
    }
  });
}
