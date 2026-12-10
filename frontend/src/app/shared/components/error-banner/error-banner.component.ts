import { Component, input, output } from '@angular/core';

@Component({
  selector: 'app-error-banner',
  standalone: true,
  template: `
    @if (message()) {
      <div class="error-banner" role="alert">
        <div class="error-content">
          <strong>{{ message() }}</strong>
          @if (details().length > 0) {
            <ul>
              @for (item of details(); track item) {
                <li>{{ item }}</li>
              }
            </ul>
          }
        </div>
        <div class="error-actions">
          @if (showRetry()) {
            <button type="button" class="ww-btn ww-btn-secondary ww-btn-sm" (click)="retry.emit()">
              Retry
            </button>
          }
          @if (dismissible()) {
            <button type="button" class="close-btn" aria-label="Dismiss" (click)="dismiss.emit()">
              ✕
            </button>
          }
        </div>
      </div>
    }
  `,
  styles: `
    .error-banner {
      display: flex;
      align-items: flex-start;
      justify-content: space-between;
      gap: 12px;
      padding: 12px 16px;
      border-radius: var(--ww-radius-md);
      background: var(--ww-danger-bg);
      border: 1px solid var(--ww-danger-border);
      color: var(--ww-danger-text);
      margin-bottom: 16px;
      font-size: 13px;
    }
    ul {
      margin: 6px 0 0;
      padding-left: 18px;
      font-size: 12px;
    }
    .error-actions {
      display: flex;
      align-items: center;
      gap: 8px;
      flex-shrink: 0;
    }
    .close-btn {
      background: transparent;
      border: none;
      color: var(--ww-danger-text);
      cursor: pointer;
      font-size: 14px;
      padding: 2px 6px;
    }
  `
})
export class ErrorBannerComponent {
  readonly message = input<string | null>(null);
  readonly details = input<string[]>([]);
  readonly showRetry = input(false);
  readonly dismissible = input(true);
  readonly retry = output<void>();
  readonly dismiss = output<void>();
}
