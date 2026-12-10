import { Component, computed, inject } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';

@Component({
  selector: 'app-role-workspace',
  standalone: true,
  imports: [RouterLink],
  template: `
    <div class="ww-page-header">
      <div>
        <h1 class="ww-page-title">{{ title() }}</h1>
        <p class="ww-page-subtitle">{{ description() }}</p>
      </div>
      @if (isAdmin()) {
        <a routerLink="/admin" class="ww-btn ww-btn-primary">Back to Admin Overview</a>
      }
    </div>

    <div class="ww-card">
      <div class="ww-card-body">
        <div class="ww-notice ww-notice-info">
          Signed in as <strong>{{ user()?.fullName }}</strong> ({{ user()?.role }}).
          This workspace route is wired into role-based navigation and ready for the upcoming screen module.
        </div>
      </div>
    </div>
  `
})
export class RoleWorkspaceComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly authService = inject(AuthService);

  readonly user = this.authService.currentUser;
  readonly isAdmin = this.authService.isAdmin;
  readonly title = computed(() => (this.route.snapshot.data['title'] as string) ?? 'Workspace');
  readonly description = computed(
    () => (this.route.snapshot.data['description'] as string) ?? 'Role-scoped workspace.'
  );
}
