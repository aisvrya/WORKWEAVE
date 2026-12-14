import { inject, Injectable } from '@angular/core';
import { HttpClient, HttpEvent } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AttachmentDto } from '../models/attachment.models';

@Injectable({ providedIn: 'root' })
export class AttachmentsApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  upload(
    file: File,
    workflowInstanceId?: string | null,
    fieldKey = 'attachments'
  ): Observable<HttpEvent<AttachmentDto>> {
    const formData = new FormData();
    formData.append('file', file, file.name);
    formData.append('fieldKey', fieldKey);
    if (workflowInstanceId) {
      formData.append('workflowInstanceId', workflowInstanceId);
    }

    return this.http.post<AttachmentDto>(`${this.baseUrl}/api/attachments/upload`, formData, {
      reportProgress: true,
      observe: 'events'
    });
  }

  listByInstance(instanceId: string): Observable<AttachmentDto[]> {
    return this.http.get<AttachmentDto[]>(`${this.baseUrl}/api/attachments/instances/${instanceId}`);
  }

  download(attachmentId: string): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/api/attachments/${attachmentId}/download`, {
      responseType: 'blob'
    });
  }

  remove(attachmentId: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/api/attachments/${attachmentId}`);
  }
}
