import { Routes } from '@angular/router';
import { authGuard, guestGuard, roleGuard } from './core/auth/auth.guard';
import { AdminOverviewComponent } from './features/admin/admin-overview.component';
import { AdminUsersComponent } from './features/admin/admin-users.component';
import { AdminWorkflowEditorComponent } from './features/admin/admin-workflow-editor.component';
import { AdminWorkflowsComponent } from './features/admin/admin-workflows.component';
import { ApproverDashboardComponent } from './features/approver/approver-dashboard.component';
import { LoginComponent } from './features/auth/login.component';
import { EmployeeDashboardComponent } from './features/employee/employee-dashboard.component';
import { UnauthorizedComponent } from './features/placeholders/unauthorized.component';
import { PulseDashboardComponent } from './features/pulse/pulse-dashboard.component';
import { DashboardShellComponent } from './layout/dashboard-shell/dashboard-shell.component';

export const routes: Routes = [
  {
    path: 'login',
    component: LoginComponent,
    canActivate: [guestGuard]
  },
  {
    path: 'unauthorized',
    component: UnauthorizedComponent
  },
  {
    path: '',
    component: DashboardShellComponent,
    canActivate: [authGuard],
    children: [
      {
        path: 'admin',
        canActivate: [roleGuard(['Admin'])],
        children: [
          { path: '', component: AdminOverviewComponent },
          { path: 'users', component: AdminUsersComponent },
          { path: 'workflows', component: AdminWorkflowsComponent },
          { path: 'workflows/new', component: AdminWorkflowEditorComponent },
          {
            path: 'workflows/ai',
            loadComponent: () =>
              import('./features/admin/admin-ai-workflow.component').then((m) => m.AdminAiWorkflowComponent)
          },
          {
            path: 'bootstrap-lab',
            loadComponent: () =>
              import('./features/admin/bootstrap-lab.component').then((m) => m.BootstrapLabComponent)
          },
          { path: 'workflows/:id', component: AdminWorkflowEditorComponent }
        ]
      },
      {
        path: 'employee',
        canActivate: [roleGuard(['Employee', 'Admin'])],
        component: EmployeeDashboardComponent
      },
      {
        path: 'approver',
        canActivate: [roleGuard(['Approver', 'Admin'])],
        component: ApproverDashboardComponent
      },
      {
        path: 'pulse',
        canActivate: [roleGuard(['Admin', 'Employee', 'Approver'])],
        component: PulseDashboardComponent
      },
      {
        path: '',
        pathMatch: 'full',
        redirectTo: 'login'
      }
    ]
  },
  {
    path: '**',
    redirectTo: 'login'
  }
];
