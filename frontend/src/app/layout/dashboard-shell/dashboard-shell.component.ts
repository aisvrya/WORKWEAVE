import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';

interface NavItem {
  label: string;
  route: string;
  exact: boolean;
  icon: string;
  section: string;
}

@Component({
  selector: 'app-dashboard-shell',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, StatusBadgeComponent],
  templateUrl: './dashboard-shell.component.html',
  styleUrl: './dashboard-shell.component.css'
})
export class DashboardShellComponent {
  private readonly authService = inject(AuthService);

  readonly user = this.authService.currentUser;
  readonly mobileNavOpen = signal(false);

  readonly navItems = computed<NavItem[]>(() => {
    const role = this.authService.userRole();
    const items: NavItem[] = [];

    if (role === 'Admin') {
      items.push(
        { label: 'Overview', route: '/admin', exact: true, icon: '▦', section: 'Administration' },
        { label: 'User Management', route: '/admin/users', exact: false, icon: '◎', section: 'Administration' },
        { label: 'Workflows', route: '/admin/workflows', exact: false, icon: '⇄', section: 'NEXFLOW Engine' },
        { label: 'WEAVE AI Generator', route: '/admin/workflows/ai', exact: true, icon: '✦', section: 'NEXFLOW Engine' }
      );
    } else if (role === 'Approver') {
      items.push({
        label: 'Approval Queue',
        route: '/approver',
        exact: true,
        icon: '✓',
        section: 'Approvals'
      });
    } else if (role === 'Employee') {
      items.push({
        label: 'My Requests',
        route: '/employee',
        exact: true,
        icon: '☰',
        section: 'Workspace'
      });
    }

    items.push({
      label: 'PULSE Intelligence',
      route: '/pulse',
      exact: false,
      icon: '◈',
      section: 'Analytics'
    });

    return items;
  });

  readonly userInitials = computed(() => {
    const name = this.user()?.fullName?.trim();
    if (!name) {
      return 'WW';
    }
    const parts = name.split(/\s+/);
    if (parts.length === 1) {
      return parts[0].slice(0, 2).toUpperCase();
    }
    return `${parts[0][0]}${parts[parts.length - 1][0]}`.toUpperCase();
  });

  toggleMobileNav(): void {
    this.mobileNavOpen.update((open) => !open);
  }

  closeMobileNav(): void {
    this.mobileNavOpen.set(false);
  }

  logout(): void {
    this.authService.logout(true);
  }
}
