import { inject, Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  CreateWorkflowRequest,
  CreateWorkflowVersionRequest,
  WorkflowDefinitionDetail,
  WorkflowDefinitionSummary,
  WorkflowVersionDetail
} from '../models/workflow.models';

@Injectable({ providedIn: 'root' })
export class WorkflowsApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  getWorkflows(): Observable<WorkflowDefinitionSummary[]> {
    return this.http.get<WorkflowDefinitionSummary[]>(`${this.baseUrl}/api/workflows`);
  }

  getWorkflowById(id: string): Observable<WorkflowDefinitionDetail> {
    return this.http.get<WorkflowDefinitionDetail>(`${this.baseUrl}/api/workflows/${id}`);
  }

  createWorkflow(request: CreateWorkflowRequest): Observable<WorkflowDefinitionDetail> {
    return this.http.post<WorkflowDefinitionDetail>(`${this.baseUrl}/api/workflows`, request);
  }

  createDraftVersion(
    workflowId: string,
    request: CreateWorkflowVersionRequest
  ): Observable<WorkflowVersionDetail> {
    return this.http.post<WorkflowVersionDetail>(
      `${this.baseUrl}/api/workflows/${workflowId}/versions`,
      request
    );
  }

  updateDraftVersion(
    workflowId: string,
    versionId: string,
    request: CreateWorkflowVersionRequest
  ): Observable<WorkflowVersionDetail> {
    return this.http.put<WorkflowVersionDetail>(
      `${this.baseUrl}/api/workflows/${workflowId}/versions/${versionId}`,
      request
    );
  }

  publishVersion(workflowId: string, versionId: string): Observable<WorkflowVersionDetail> {
    return this.http.post<WorkflowVersionDetail>(
      `${this.baseUrl}/api/workflows/${workflowId}/versions/${versionId}/publish`,
      {}
    );
  }
}
