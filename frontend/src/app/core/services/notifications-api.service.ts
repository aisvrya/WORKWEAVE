import { inject, Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface NotificationOutboxItem {
  id: string;
  eventKey: string;
  notificationType: string;
  workflowInstanceId: string | null;
  humanTaskId: string | null;
  recipientEmail: string;
  subject: string;
  status: 'Pending' | 'Sent' | 'Failed';
  retryCount: number;
  nextAttemptAtUtc: string;
  sentAtUtc: string | null;
  lastError: string | null;
  createdAtUtc: string;
}

@Injectable({ providedIn: 'root' })
export class NotificationsApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  getOutbox(limit = 50): Observable<NotificationOutboxItem[]> {
    const params = new HttpParams().set('limit', String(limit));
    return this.http.get<NotificationOutboxItem[]>(`${this.baseUrl}/api/notifications/outbox`, { params });
  }
}
