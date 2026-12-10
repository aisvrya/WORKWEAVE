import { inject, Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { HumanTaskDto, TaskActionResponse, TaskDecisionRequest } from '../models/task.models';

@Injectable({ providedIn: 'root' })
export class TasksApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  getTasks(): Observable<HumanTaskDto[]> {
    return this.http.get<HumanTaskDto[]>(`${this.baseUrl}/api/tasks`);
  }

  claimTask(taskId: string): Observable<HumanTaskDto> {
    return this.http.post<HumanTaskDto>(`${this.baseUrl}/api/tasks/${taskId}/claim`, {});
  }

  approveTask(taskId: string, request?: TaskDecisionRequest): Observable<TaskActionResponse> {
    return this.http.post<TaskActionResponse>(
      `${this.baseUrl}/api/tasks/${taskId}/approve`,
      request ?? {}
    );
  }

  rejectTask(taskId: string, request?: TaskDecisionRequest): Observable<TaskActionResponse> {
    return this.http.post<TaskActionResponse>(
      `${this.baseUrl}/api/tasks/${taskId}/reject`,
      request ?? {}
    );
  }
}
