import { inject, Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  GeneratedWorkflowDraftResponse,
  GenerateWorkflowDraftRequest
} from '../models/ai-workflow.models';

@Injectable({ providedIn: 'root' })
export class WeaveAiApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  generateWorkflowDraft(
    request: GenerateWorkflowDraftRequest
  ): Observable<GeneratedWorkflowDraftResponse> {
    return this.http.post<GeneratedWorkflowDraftResponse>(
      `${this.baseUrl}/api/ai/workflows/generate`,
      request
    );
  }
}
