import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';

@Component({
  selector: 'app-unauthorized',
  standalone: true,
  imports: [RouterLink],
  template: `
    <div class="unauth-wrap">
      <div class="ww-card unauth-card">
        <div class="ww-card-body">
          <h1>Access Restricted</h1>
          <p>
            Your current role ({{ role() ?? 'Guest' }}) does not have permission to open this area.
          </p>
          <a [routerLink]="homeRoute()" class="ww-btn ww-btn-primary">Return to Workspace</a>
        </div>
      </div>
    </div>
  `,
  styles: `
    .unauth-wrap {
      min-height: 100vh;
      display: grid;
      place-items: center;
      padding: 24px;
    }
    .unauth-card {
      max-width: 440px;
      width: 100%;
      text-align: center;
    }
    h1 {
      font-size: 20px;
      color: var(--ww-navy-900);
      margin-bottom: 8px;
    }
    p {
      color: var(--ww-text-500);
      margin-bottom: 18px;
    }
  `
})
export class UnauthorizedComponent {
  private readonly authService = inject(AuthService);
  readonly role = this.authService.userRole;
  readonly homeRoute = computed(() => this.authService.getDefaultRouteForRole(this.role()));
}
