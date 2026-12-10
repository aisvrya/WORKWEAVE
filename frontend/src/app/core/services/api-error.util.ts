import { HttpErrorResponse } from '@angular/common/http';

export interface ParsedApiError {
  message: string;
  details: string[];
}

export function parseApiError(error: unknown, fallback = 'An unexpected error occurred.'): ParsedApiError {
  if (!(error instanceof HttpErrorResponse)) {
    return { message: fallback, details: [] };
  }

  if (error.status === 0) {
    return {
      message: 'Unable to reach the WorkWeave API server. Verify the backend is running.',
      details: []
    };
  }

  const body = error.error;
  if (typeof body === 'string' && body.trim().length > 0) {
    return { message: body, details: [] };
  }

  if (body && typeof body === 'object') {
    const record = body as Record<string, unknown>;
    const details: string[] = [];

    const errorsMap = record['errors'];
    if (errorsMap && typeof errorsMap === 'object') {
      for (const value of Object.values(errorsMap as Record<string, unknown>)) {
        if (Array.isArray(value)) {
          for (const item of value) {
            if (typeof item === 'string' && item.trim().length > 0) {
              details.push(item);
            }
          }
        }
      }
    }

    const detail = record['detail'];
    const title = record['title'];
    const message =
      (typeof detail === 'string' && detail.trim().length > 0 ? detail : null) ??
      (typeof title === 'string' && title.trim().length > 0 ? title : null) ??
      (details.length > 0 ? details[0] : fallback);

    return { message, details };
  }

  return { message: error.message || fallback, details: [] };
}
