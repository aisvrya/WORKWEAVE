import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { finalize, forkJoin } from 'rxjs';
import { AuthService } from '../../core/auth/auth.service';
import { RoleDto, UserInfo } from '../../core/models/auth.models';
import { parseApiError } from '../../core/services/api-error.util';
import { UsersApiService } from '../../core/services/users-api.service';
import { ConfirmDialogComponent } from '../../shared/components/confirm-dialog/confirm-dialog.component';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';

@Component({
  selector: 'app-admin-users',
  standalone: true,
  imports: [
    DatePipe,
    ReactiveFormsModule,
    StatusBadgeComponent,
    LoadingStateComponent,
    EmptyStateComponent,
    ErrorBannerComponent,
    ConfirmDialogComponent
  ],
  templateUrl: './admin-users.component.html',
  styleUrl: './admin-users.component.css'
})
export class AdminUsersComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly usersApi = inject(UsersApiService);
  private readonly authService = inject(AuthService);

  readonly loading = signal(true);
  readonly submitting = signal(false);
  readonly togglingUserId = signal<string | null>(null);
  readonly pendingStatusUser = signal<UserInfo | null>(null);
  readonly showCreateForm = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly errorDetails = signal<string[]>([]);
  readonly successMessage = signal<string | null>(null);
  readonly searchTerm = signal('');
  readonly roleFilter = signal('All');

  readonly users = signal<UserInfo[]>([]);
  readonly roles = signal<RoleDto[]>([]);
  readonly currentUserId = computed(() => this.authService.currentUser()?.id ?? null);

  readonly filteredUsers = computed(() => {
    const search = this.searchTerm().trim().toLowerCase();
    const role = this.roleFilter();

    return this.users().filter((u) => {
      const matchesRole = role === 'All' || u.role === role;
      const matchesSearch =
        !search ||
        u.fullName.toLowerCase().includes(search) ||
        u.email.toLowerCase().includes(search) ||
        (u.department?.toLowerCase().includes(search) ?? false);
      return matchesRole && matchesSearch;
    });
  });

  readonly createForm = this.fb.nonNullable.group({
    fullName: ['', [Validators.required, Validators.maxLength(128)]],
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
    password: ['', [Validators.required, Validators.minLength(8), Validators.maxLength(128)]],
    role: ['Employee', [Validators.required]],
    department: ['', [Validators.maxLength(100)]]
  });

  ngOnInit(): void {
    this.loadUsersAndRoles();
  }

  loadUsersAndRoles(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    forkJoin({
      users: this.usersApi.getUsers(),
      roles: this.usersApi.getRoles()
    })
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: ({ users, roles }) => {
          this.users.set(users);
          this.roles.set(roles);
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to load users.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  toggleCreatePanel(): void {
    this.showCreateForm.update((open) => !open);
    this.errorMessage.set(null);
    this.successMessage.set(null);
  }

  submitCreateUser(): void {
    if (this.createForm.invalid) {
      this.createForm.markAllAsTouched();
      return;
    }

    this.submitting.set(true);
    this.errorMessage.set(null);
    this.errorDetails.set([]);
    this.successMessage.set(null);

    const raw = this.createForm.getRawValue();
    this.usersApi
      .createUser({
        fullName: raw.fullName.trim(),
        email: raw.email.trim(),
        password: raw.password,
        role: raw.role,
        department: raw.department.trim() || null
      })
      .pipe(finalize(() => this.submitting.set(false)))
      .subscribe({
        next: (created) => {
          this.users.update((list) => [...list, created].sort((a, b) => a.fullName.localeCompare(b.fullName)));
          this.createForm.reset({
            fullName: '',
            email: '',
            password: '',
            role: 'Employee',
            department: ''
          });
          this.showCreateForm.set(false);
          this.successMessage.set(`Created ${created.role} account for ${created.email}.`);
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to create user.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  requestStatusToggle(user: UserInfo): void {
    if (this.togglingUserId() || user.id === this.currentUserId()) {
      return;
    }
    this.pendingStatusUser.set(user);
  }

  cancelStatusToggle(): void {
    if (this.togglingUserId()) {
      return;
    }
    this.pendingStatusUser.set(null);
  }

  confirmStatusToggle(): void {
    const user = this.pendingStatusUser();
    if (!user || this.togglingUserId()) {
      return;
    }
    this.toggleUserStatus(user);
  }

  toggleUserStatus(user: UserInfo): void {
    if (this.togglingUserId()) {
      return;
    }
    this.togglingUserId.set(user.id);
    this.errorMessage.set(null);
    this.successMessage.set(null);

    const nextStatus = !user.isActive;
    this.usersApi
      .updateUserStatus(user.id, { isActive: nextStatus })
      .pipe(
        finalize(() => {
          this.togglingUserId.set(null);
          this.pendingStatusUser.set(null);
        })
      )
      .subscribe({
        next: (updated) => {
          this.users.update((list) => list.map((item) => (item.id === updated.id ? updated : item)));
          this.successMessage.set(
            `${updated.fullName} is now ${updated.isActive ? 'Active' : 'Inactive'}.`
          );
        },
        error: (err: unknown) => {
          const parsed = parseApiError(err, 'Failed to update user status.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }
}
