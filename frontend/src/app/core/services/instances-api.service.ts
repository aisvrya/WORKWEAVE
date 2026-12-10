import { inject, Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ReviseWorkflowInstanceRequest,
  RevisionContext,
  StartWorkflowInstanceRequest,
  WorkflowInstanceDetail,
  WorkflowInstanceSummary
} from '../models/instance.models';

@Injectable({ providedIn: 'root' })
export class InstancesApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  startInstance(request: StartWorkflowInstanceRequest): Observable<WorkflowInstanceDetail> {
    return this.http.post<WorkflowInstanceDetail>(`${this.baseUrl}/api/instances`, request);
  }

  getInstances(): Observable<WorkflowInstanceSummary[]> {
    return this.http.get<WorkflowInstanceSummary[]>(`${this.baseUrl}/api/instances`);
  }

  getInstanceById(id: string): Observable<WorkflowInstanceDetail> {
    return this.http.get<WorkflowInstanceDetail>(`${this.baseUrl}/api/instances/${id}`);
  }

  getRevisionContext(id: string): Observable<RevisionContext> {
    return this.http.get<RevisionContext>(`${this.baseUrl}/api/instances/${id}/revision`);
  }

  reviseInstance(id: string, request: ReviseWorkflowInstanceRequest): Observable<WorkflowInstanceDetail> {
    return this.http.post<WorkflowInstanceDetail>(`${this.baseUrl}/api/instances/${id}/revise`, request);
  }
}
