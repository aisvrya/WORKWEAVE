import { Component, input } from '@angular/core';

@Component({
  selector: 'app-loading-state',
  standalone: true,
  template: `
    <div class="loading-box" role="status" aria-live="polite">
      <div class="spinner"></div>
      <span>{{ message() }}</span>
    </div>
  `,
  styles: `
    .loading-box {
      display: flex;
      align-items: center;
      justify-content: center;
      gap: 12px;
      padding: 36px 20px;
      color: var(--ww-text-500);
      font-size: 13px;
      font-weight: 500;
    }
    .spinner {
      width: 20px;
      height: 20px;
      border-radius: 50%;
      border: 2.5px solid var(--ww-blue-100);
      border-top-color: var(--ww-blue-600);
      animation: spin 0.7s linear infinite;
    }
    @keyframes spin {
      to { transform: rotate(360deg); }
    }
  `
})
export class LoadingStateComponent {
  readonly message = input('Loading data...');
}
