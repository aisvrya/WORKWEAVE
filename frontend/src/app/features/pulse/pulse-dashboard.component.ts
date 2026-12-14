import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { finalize, forkJoin } from 'rxjs';
import {
  AnalyticsFilterParams,
  AnalyticsOverview,
  ProcessGraph,
  ProcessGraphEdge,
  ProcessGraphNode,
  StepBottleneck,
  WorkflowBottlenecks,
  WorkflowDetailAnalytics,
  WorkflowReworkReport
} from '../../core/models/analytics.models';
import { WorkflowInstanceStatus } from '../../core/models/instance.models';
import { WorkflowDefinitionSummary } from '../../core/models/workflow.models';
import { AnalyticsApiService } from '../../core/services/analytics-api.service';
import { parseApiError } from '../../core/services/api-error.util';
import { WorkflowsApiService } from '../../core/services/workflows-api.service';
import { EmptyStateComponent } from '../../shared/components/empty-state/empty-state.component';
import { ErrorBannerComponent } from '../../shared/components/error-banner/error-banner.component';
import { LoadingStateComponent } from '../../shared/components/loading-state/loading-state.component';
import { StatCardComponent } from '../../shared/components/stat-card/stat-card.component';
import { StatusBadgeComponent } from '../../shared/components/status-badge/status-badge.component';
import { DurationPipe } from '../../shared/pipes/duration.pipe';
import { SlaReportingSectionComponent } from './sla-reporting-section.component';

interface StatusBarItem {
  label: string;
  count: number;
  percent: number;
  toneClass: string;
}

interface GraphLayoutNode extends ProcessGraphNode {
  x: number;
  y: number;
  width: number;
  height: number;
  hasWarning: boolean;
}

interface GraphLayoutEdge extends ProcessGraphEdge {
  pathD: string;
  labelX: number;
  labelY: number;
  isBackEdge: boolean;
}

interface GraphLayout {
  width: number;
  height: number;
  nodes: GraphLayoutNode[];
  edges: GraphLayoutEdge[];
}

@Component({
  selector: 'app-pulse-dashboard',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    DecimalPipe,
    DurationPipe,
    ReactiveFormsModule,
    StatCardComponent,
    StatusBadgeComponent,
    LoadingStateComponent,
    EmptyStateComponent,
    ErrorBannerComponent,
    SlaReportingSectionComponent
  ],
  templateUrl: './pulse-dashboard.component.html',
  styleUrl: './pulse-dashboard.component.css'
})
export class PulseDashboardComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly analyticsApi = inject(AnalyticsApiService);
  private readonly workflowsApi = inject(WorkflowsApiService);

  readonly statusOptions: WorkflowInstanceStatus[] = [
    'Pending',
    'Running',
    'WaitingForApproval',
    'WaitingForRevision',
    'Completed',
    'Rejected',
    'Failed',
    'Cancelled'
  ];

  readonly filterForm = this.fb.nonNullable.group({
    workflowDefinitionId: [''],
    fromUtc: [''],
    toUtc: [''],
    status: ['']
  });
  readonly deepDiveWorkflowControl = this.fb.nonNullable.control('');

  readonly workflows = signal<WorkflowDefinitionSummary[]>([]);
  readonly overview = signal<AnalyticsOverview | null>(null);
  readonly selectedWorkflowId = signal<string>('');
  readonly graphViewMode = signal<'fit' | 'actual'>('fit');
  readonly workflowAnalytics = signal<WorkflowDetailAnalytics | null>(null);
  readonly workflowBottlenecks = signal<WorkflowBottlenecks | null>(null);
  readonly workflowProcessGraph = signal<ProcessGraph | null>(null);
  readonly workflowRework = signal<WorkflowReworkReport | null>(null);

  readonly loadingOverview = signal(true);
  readonly loadingDetail = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly errorDetails = signal<string[]>([]);
  readonly detailErrorMessage = signal<string | null>(null);
  readonly detailErrorDetails = signal<string[]>([]);

  readonly activeSummary = computed(() => {
    const detail = this.workflowAnalytics();
    if (this.filterForm.controls.workflowDefinitionId.value && detail) {
      return detail.summary;
    }
    return this.overview()?.summary ?? null;
  });

  readonly statusDistribution = computed<StatusBarItem[]>(() => {
    const summary = this.activeSummary();
    if (!summary || summary.totalInstances === 0) {
      return [];
    }

    const total = summary.totalInstances;
    const rows: Array<{ label: string; count: number; toneClass: string }> = [
      { label: 'Completed', count: summary.completedCount, toneClass: 'bar-success' },
      { label: 'Waiting Approval', count: summary.waitingForApprovalCount, toneClass: 'bar-warn' },
      { label: 'Waiting Revision', count: summary.waitingForRevisionCount, toneClass: 'bar-revision' },
      { label: 'Running', count: summary.runningCount, toneClass: 'bar-info' },
      { label: 'Pending', count: summary.pendingCount, toneClass: 'bar-navy' },
      { label: 'Rejected', count: summary.rejectedCount, toneClass: 'bar-danger' },
      { label: 'Failed', count: summary.failedCount, toneClass: 'bar-danger-dark' },
      { label: 'Cancelled', count: summary.cancelledCount, toneClass: 'bar-neutral' }
    ];

    return rows
      .filter(
        (item) =>
          item.count > 0 || ['Completed', 'Waiting Approval', 'Waiting Revision', 'Rejected'].includes(item.label)
      )
      .map((item) => ({
        ...item,
        percent: Math.round((item.count / total) * 1000) / 10
      }));
  });

  readonly bottleneckRankings = computed<StepBottleneck[]>(() => {
    return this.workflowBottlenecks()?.bottlenecks ?? this.overview()?.topBottlenecks ?? [];
  });

  readonly maxBottleneckAvgMs = computed(() => {
    const items = this.bottleneckRankings();
    const max = items.reduce((acc, item) => Math.max(acc, item.averageDurationMs ?? 0), 0);
    return max > 0 ? max : 1;
  });

  readonly graphLayout = computed<GraphLayout | null>(() => {
    const graph = this.workflowProcessGraph();
    if (!graph || graph.nodes.length === 0) {
      return null;
    }
    return this.buildProcessGraphLayout(graph);
  });

  ngOnInit(): void {
    this.loadInitialData();
  }

  loadInitialData(): void {
    this.loadingOverview.set(true);
    this.errorMessage.set(null);
    this.errorDetails.set([]);

    const filter = this.buildFilterParams();

    forkJoin({
      workflows: this.workflowsApi.getWorkflows(),
      overview: this.analyticsApi.getOverview(filter)
    })
      .pipe(finalize(() => this.loadingOverview.set(false)))
      .subscribe({
        next: ({ workflows, overview }) => {
          this.workflows.set(workflows);
          this.overview.set(overview);

          const preferredWorkflowId = this.resolveTargetWorkflowId(
            filter.workflowDefinitionId,
            overview,
            workflows
          );

          if (preferredWorkflowId) {
            this.selectWorkflow(preferredWorkflowId, false);
          } else {
            this.clearWorkflowDetail();
          }
        },
        error: (err) => {
          const parsed = parseApiError(err, 'Failed to load PULSE analytics overview.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  applyFilters(): void {
    this.loadingOverview.set(true);
    this.errorMessage.set(null);
    this.errorDetails.set([]);

    const filter = this.buildFilterParams();

    this.analyticsApi
      .getOverview(filter)
      .pipe(finalize(() => this.loadingOverview.set(false)))
      .subscribe({
        next: (overview) => {
          this.overview.set(overview);
          const targetWorkflowId = this.resolveTargetWorkflowId(
            filter.workflowDefinitionId,
            overview,
            this.workflows()
          );

          if (targetWorkflowId) {
            this.selectWorkflow(targetWorkflowId, false);
          } else {
            this.clearWorkflowDetail();
          }
        },
        error: (err) => {
          const parsed = parseApiError(err, 'Failed to apply analytics filters.');
          this.errorMessage.set(parsed.message);
          this.errorDetails.set(parsed.details);
        }
      });
  }

  resetFilters(): void {
    this.filterForm.reset({
      workflowDefinitionId: '',
      fromUtc: '',
      toUtc: '',
      status: ''
    });
    this.applyFilters();
  }

  onDeepDiveWorkflowChange(workflowId: string): void {
    if (!workflowId) {
      this.clearWorkflowDetail();
      return;
    }
    this.selectWorkflow(workflowId, true);
  }

  selectWorkflow(workflowId: string, syncFilterIfScoped = false): void {
    this.selectedWorkflowId.set(workflowId);
    this.deepDiveWorkflowControl.setValue(workflowId, { emitEvent: false });
    if (syncFilterIfScoped && this.filterForm.controls.workflowDefinitionId.value) {
      this.filterForm.controls.workflowDefinitionId.setValue(workflowId);
    }

    this.loadingDetail.set(true);
    this.detailErrorMessage.set(null);
    this.detailErrorDetails.set([]);

    const detailFilter: AnalyticsFilterParams = {
      ...this.buildFilterParams(),
      workflowDefinitionId: undefined
    };

    forkJoin({
      analytics: this.analyticsApi.getWorkflowAnalytics(workflowId, detailFilter),
      bottlenecks: this.analyticsApi.getWorkflowBottlenecks(workflowId, detailFilter),
      processGraph: this.analyticsApi.getWorkflowProcessGraph(workflowId, detailFilter),
      rework: this.analyticsApi.getWorkflowRework(workflowId, detailFilter)
    })
      .pipe(finalize(() => this.loadingDetail.set(false)))
      .subscribe({
        next: ({ analytics, bottlenecks, processGraph, rework }) => {
          this.workflowAnalytics.set(analytics);
          this.workflowBottlenecks.set(bottlenecks);
          this.workflowProcessGraph.set(processGraph);
          this.workflowRework.set(rework);
        },
        error: (err) => {
          const parsed = parseApiError(err, 'Failed to load workflow intelligence details.');
          this.detailErrorMessage.set(parsed.message);
          this.detailErrorDetails.set(parsed.details);
        }
      });
  }

  formatDuration(durationMs: number | null | undefined): string {
    if (durationMs === null || durationMs === undefined || Number.isNaN(durationMs)) {
      return '—';
    }
    if (durationMs < 1000) {
      return `${Math.round(durationMs)} ms`;
    }
    const seconds = durationMs / 1000;
    if (seconds < 60) {
      return `${seconds.toFixed(1)} s`;
    }
    const minutes = seconds / 60;
    if (minutes < 60) {
      return `${minutes.toFixed(1)} min`;
    }
    const hours = minutes / 60;
    if (hours < 24) {
      return `${hours.toFixed(1)} hr`;
    }
    const days = hours / 24;
    return `${days.toFixed(1)} d`;
  }

  getBottleneckBarPercent(durationMs: number | null): number {
    if (durationMs === null || durationMs <= 0) {
      return 0;
    }
    return Math.max(4, Math.min(100, Math.round((durationMs / this.maxBottleneckAvgMs()) * 100)));
  }

  truncateLabel(text: string, maxLen = 20): string {
    return text.length > maxLen ? `${text.slice(0, maxLen - 1)}…` : text;
  }

  setGraphViewMode(mode: 'fit' | 'actual'): void {
    this.graphViewMode.set(mode);
  }

  private resolveTargetWorkflowId(
    filterWorkflowId: string | undefined,
    overview: AnalyticsOverview,
    workflows: WorkflowDefinitionSummary[]
  ): string {
    const availableIds = new Set(workflows.map((w) => w.id));
    const candidates = [
      filterWorkflowId,
      this.selectedWorkflowId(),
      overview.workflowBreakdowns[0]?.workflowDefinitionId,
      workflows[0]?.id
    ];
    return candidates.find((id): id is string => Boolean(id && availableIds.has(id))) ?? '';
  }

  private clearWorkflowDetail(): void {
    this.selectedWorkflowId.set('');
    this.deepDiveWorkflowControl.setValue('', { emitEvent: false });
    this.workflowAnalytics.set(null);
    this.workflowBottlenecks.set(null);
    this.workflowProcessGraph.set(null);
    this.workflowRework.set(null);
  }

  private buildFilterParams(): AnalyticsFilterParams {
    const raw = this.filterForm.getRawValue();
    return {
      workflowDefinitionId: raw.workflowDefinitionId || undefined,
      fromUtc: raw.fromUtc ? `${raw.fromUtc}T00:00:00Z` : undefined,
      toUtc: raw.toUtc ? `${raw.toUtc}T23:59:59Z` : undefined,
      status: (raw.status as WorkflowInstanceStatus | '') || undefined
    };
  }

  private buildProcessGraphLayout(graph: ProcessGraph): GraphLayout {
    const nodeWidth = 176;
    const nodeHeight = 68;
    const colGap = 76;
    const rowGap = 38;
    const padX = 28;
    const padY = 34;

    const outgoing = new Map<string, string[]>();
    const incomingCount = new Map<string, number>();

    for (const node of graph.nodes) {
      outgoing.set(node.stepKey, []);
      incomingCount.set(node.stepKey, 0);
    }

    for (const edge of graph.edges) {
      if (edge.sourceStepKey !== edge.targetStepKey) {
        outgoing.get(edge.sourceStepKey)?.push(edge.targetStepKey);
        incomingCount.set(
          edge.targetStepKey,
          (incomingCount.get(edge.targetStepKey) ?? 0) + 1
        );
      }
    }

    const layerMap = new Map<string, number>();
    const queue: string[] = [];

    const startNodes = graph.nodes.filter(
      (n) => n.stepType === 'Start' || (incomingCount.get(n.stepKey) ?? 0) === 0
    );

    if (startNodes.length > 0) {
      for (const n of startNodes) {
        layerMap.set(n.stepKey, 0);
        queue.push(n.stepKey);
      }
    } else if (graph.nodes[0]) {
      layerMap.set(graph.nodes[0].stepKey, 0);
      queue.push(graph.nodes[0].stepKey);
    }

    while (queue.length > 0) {
      const current = queue.shift()!;
      const currentLayer = layerMap.get(current) ?? 0;
      for (const next of outgoing.get(current) ?? []) {
        if (!layerMap.has(next)) {
          layerMap.set(next, currentLayer + 1);
          queue.push(next);
        }
      }
    }

    let maxAssignedLayer = Math.max(0, ...Array.from(layerMap.values()));
    for (const node of graph.nodes) {
      if (!layerMap.has(node.stepKey)) {
        maxAssignedLayer += 1;
        layerMap.set(node.stepKey, maxAssignedLayer);
      }
    }

    const columns = new Map<number, ProcessGraphNode[]>();
    for (const node of graph.nodes) {
      const col = layerMap.get(node.stepKey) ?? 0;
      const list = columns.get(col) ?? [];
      list.push(node);
      columns.set(col, list);
    }

    const colKeys = Array.from(columns.keys()).sort((a, b) => a - b);
    const maxRows = Math.max(1, ...Array.from(columns.values()).map((c) => c.length));
    const totalHeight = Math.max(260, padY * 2 + maxRows * nodeHeight + (maxRows - 1) * rowGap + 24);
    const totalWidth = Math.max(
      700,
      padX * 2 + colKeys.length * nodeWidth + Math.max(0, colKeys.length - 1) * colGap
    );

    const layoutNodes: GraphLayoutNode[] = [];
    const nodeIndex = new Map<string, GraphLayoutNode>();

    colKeys.forEach((colKey, colIdx) => {
      const colNodes = columns.get(colKey) ?? [];
      const colContentHeight =
        colNodes.length * nodeHeight + Math.max(0, colNodes.length - 1) * rowGap;
      const startY = Math.max(padY, (totalHeight - colContentHeight) / 2);

      colNodes.forEach((node, rowIdx) => {
        const placed: GraphLayoutNode = {
          ...node,
          x: padX + colIdx * (nodeWidth + colGap),
          y: startY + rowIdx * (nodeHeight + rowGap),
          width: nodeWidth,
          height: nodeHeight,
          hasWarning: node.slaBreachCount > 0 || node.reworkCount > 0
        };
        layoutNodes.push(placed);
        nodeIndex.set(node.stepKey, placed);
      });
    });

    const layoutEdges: GraphLayoutEdge[] = [];
    for (const edge of graph.edges) {
      const src = nodeIndex.get(edge.sourceStepKey);
      const dst = nodeIndex.get(edge.targetStepKey);
      if (!src || !dst) {
        continue;
      }

      if (src.stepKey === dst.stepKey) {
        const sx = src.x + src.width * 0.72;
        const sy = src.y;
        const ex = src.x + src.width * 0.28;
        const pathD = `M ${sx} ${sy} C ${sx} ${sy - 42}, ${ex} ${sy - 42}, ${ex} ${sy}`;
        layoutEdges.push({
          ...edge,
          pathD,
          labelX: src.x + src.width / 2,
          labelY: sy - 30,
          isBackEdge: true
        });
        continue;
      }

      const isBackEdge = dst.x <= src.x;
      if (!isBackEdge) {
        const sx = src.x + src.width;
        const sy = src.y + src.height / 2;
        const ex = dst.x - 4;
        const ey = dst.y + dst.height / 2;
        const dx = Math.max(32, (ex - sx) * 0.45);
        const pathD = `M ${sx} ${sy} C ${sx + dx} ${sy}, ${ex - dx} ${ey}, ${ex} ${ey}`;
        layoutEdges.push({
          ...edge,
          pathD,
          labelX: (sx + ex) / 2,
          labelY: (sy + ey) / 2 - 8,
          isBackEdge: false
        });
      } else {
        const sx = src.x + src.width / 2;
        const sy = src.y + src.height;
        const ex = dst.x + dst.width / 2;
        const ey = dst.y + dst.height + 4;
        const arcY = Math.max(sy, ey) + 42;
        const pathD = `M ${sx} ${sy} C ${sx} ${arcY}, ${ex} ${arcY}, ${ex} ${ey}`;
        layoutEdges.push({
          ...edge,
          pathD,
          labelX: (sx + ex) / 2,
          labelY: arcY - 8,
          isBackEdge: true
        });
      }
    }

    return {
      width: totalWidth,
      height: totalHeight,
      nodes: layoutNodes,
      edges: layoutEdges
    };
  }
}
