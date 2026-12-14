import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, OnInit, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { WorkflowDefinitionSummary } from '../../core/models/workflow.models';
import { parseApiError } from '../../core/services/api-error.util';
import { WorkflowsApiService } from '../../core/services/workflows-api.service';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';

@Component({
  selector: 'app-admin-workflows',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DatePipe,
    RouterLink,
    StatusBadgeComponent,
    LoadingStateComponent,
    EmptyStateComponent,
    ErrorBannerComponent
  ],
  templateUrl: './admin-workflows.component.html',
  styleUrl: './admin-workflows.component.css'
})
export class AdminWorkflowsComponent implements OnInit {
  private readonly workflowsApi = inject(WorkflowsApiService);
  private readonly router = inject(Router);

  readonly loading = signal(true);
  readonly errorMessage = signal<string | null>(null);
  readonly searchTerm = signal('');
  readonly statusFilter = signal<'All' | 'Published' | 'DraftOnly'>('All');
  readonly workflows = signal<WorkflowDefinitionSummary[]>([]);

  readonly filteredWorkflows = computed(() => {
    const search = this.searchTerm().trim().toLowerCase();
    const filter = this.statusFilter();

    return this.workflows().filter((wf) => {
      const matchesFilter =
        filter === 'All' ||
        (filter === 'Published' && wf.publishedVersionId !== null) ||
        (filter === 'DraftOnly' && wf.publishedVersionId === null);

      const matchesSearch =
        !search ||
        wf.code.toLowerCase().includes(search) ||
        wf.name.toLowerCase().includes(search) ||
        (wf.category?.toLowerCase().includes(search) ?? false);

      return matchesFilter && matchesSearch;
    });
  });

  ngOnInit(): void {
    this.loadWorkflows();
  }

  loadWorkflows(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    this.workflowsApi
      .getWorkflows()
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (list) => this.workflows.set(list),
        error: (err: unknown) => {
          this.errorMessage.set(parseApiError(err, 'Failed to load workflows.').message);
        }
      });
  }

  goToNewWorkflow(): void {
    void this.router.navigate(['/admin/workflows/new']);
  }
}
