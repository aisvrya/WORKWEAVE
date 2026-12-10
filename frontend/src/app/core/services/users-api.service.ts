import { inject, Injectable } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  CreateUserRequest,
  RoleDto,
  UpdateUserStatusRequest,
  UserInfo
} from '../models/auth.models';

@Injectable({ providedIn: 'root' })
export class UsersApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  getUsers(): Observable<UserInfo[]> {
    return this.http.get<UserInfo[]>(`${this.baseUrl}/api/users`);
  }

  createUser(request: CreateUserRequest): Observable<UserInfo> {
    return this.http.post<UserInfo>(`${this.baseUrl}/api/users`, request);
  }

  updateUserStatus(userId: string, request: UpdateUserStatusRequest): Observable<UserInfo> {
    return this.http.patch<UserInfo>(`${this.baseUrl}/api/users/${userId}/status`, request);
  }

  getRoles(): Observable<RoleDto[]> {
    return this.http.get<RoleDto[]>(`${this.baseUrl}/api/auth/roles`);
  }
}
