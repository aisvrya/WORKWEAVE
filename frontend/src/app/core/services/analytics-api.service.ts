import { inject, Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AdvancedSlaReport,
  AnalyticsFilterParams,
  AnalyticsOverview,
  ProcessGraph,
  SlaReportFilterParams,
  WorkflowBottlenecks,
  WorkflowDetailAnalytics,
  WorkflowReworkReport
} from '../models/analytics.models';

@Injectable({ providedIn: 'root' })
export class AnalyticsApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  getOverview(filterOrWorkflowId?: AnalyticsFilterParams | string): Observable<AnalyticsOverview> {
    const filter: AnalyticsFilterParams =
      typeof filterOrWorkflowId === 'string'
        ? { workflowDefinitionId: filterOrWorkflowId }
        : (filterOrWorkflowId ?? {});

    return this.http.get<AnalyticsOverview>(`${this.baseUrl}/api/analytics/overview`, {
      params: this.buildParams(filter)
    });
  }

  getWorkflowAnalytics(
    workflowId: string,
    filter?: AnalyticsFilterParams
  ): Observable<WorkflowDetailAnalytics> {
    return this.http.get<WorkflowDetailAnalytics>(
      `${this.baseUrl}/api/analytics/workflows/${workflowId}`,
      { params: this.buildParams(filter) }
    );
  }

  getWorkflowBottlenecks(
    workflowId: string,
    filter?: AnalyticsFilterParams
  ): Observable<WorkflowBottlenecks> {
    return this.http.get<WorkflowBottlenecks>(
      `${this.baseUrl}/api/analytics/workflows/${workflowId}/bottlenecks`,
      { params: this.buildParams(filter) }
    );
  }

  getWorkflowProcessGraph(
    workflowId: string,
    filter?: AnalyticsFilterParams
  ): Observable<ProcessGraph> {
    return this.http.get<ProcessGraph>(
      `${this.baseUrl}/api/analytics/workflows/${workflowId}/process-graph`,
      { params: this.buildParams(filter) }
    );
  }

  getWorkflowRework(
    workflowId: string,
    filter?: AnalyticsFilterParams
  ): Observable<WorkflowReworkReport> {
    return this.http.get<WorkflowReworkReport>(
      `${this.baseUrl}/api/analytics/workflows/${workflowId}/rework`,
      { params: this.buildParams(filter) }
    );
  }

  getSlaReport(filter?: SlaReportFilterParams): Observable<AdvancedSlaReport> {
    return this.http.get<AdvancedSlaReport>(`${this.baseUrl}/api/analytics/sla-report`, {
      params: this.buildSlaParams(filter)
    });
  }

  exportSlaReportCsv(filter?: SlaReportFilterParams): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/api/analytics/sla-report/export`, {
      params: this.buildSlaParams(filter),
      responseType: 'blob'
    });
  }

  private buildSlaParams(filter?: SlaReportFilterParams): HttpParams {
    let params = new HttpParams();
    if (!filter) {
      return params;
    }

    if (filter.workflowDefinitionId) {
      params = params.set('workflowDefinitionId', filter.workflowDefinitionId);
    }
    if (filter.approverUserId) {
      params = params.set('approverUserId', filter.approverUserId);
    }
    if (filter.taskStatus) {
      params = params.set('taskStatus', filter.taskStatus);
    }
    if (filter.fromUtc) {
      params = params.set('fromUtc', filter.fromUtc);
    }
    if (filter.toUtc) {
      params = params.set('toUtc', filter.toUtc);
    }
    if (filter.warningThresholdMinutes) {
      params = params.set('warningThresholdMinutes', String(filter.warningThresholdMinutes));
    }

    return params;
  }

  private buildParams(filter?: AnalyticsFilterParams): HttpParams {
    let params = new HttpParams();
    if (!filter) {
      return params;
    }

    if (filter.workflowDefinitionId) {
      params = params.set('workflowDefinitionId', filter.workflowDefinitionId);
    }
    if (filter.fromUtc) {
      params = params.set('fromUtc', filter.fromUtc);
    }
    if (filter.toUtc) {
      params = params.set('toUtc', filter.toUtc);
    }
    if (filter.status) {
      params = params.set('status', filter.status);
    }

    return params;
  }
}
