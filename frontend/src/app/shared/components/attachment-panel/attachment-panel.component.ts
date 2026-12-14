import { DatePipe } from '@angular/common';
import { HttpEventType } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, effect, inject, input, model, signal } from '@angular/core';
import { finalize } from 'rxjs';
import {
  AttachmentDto,
  DEFAULT_ALLOWED_EXTENSIONS,
  DEFAULT_MAX_FILE_SIZE_BYTES,
  DEFAULT_MAX_FILES_PER_REQUEST
} from '../../../core/models/attachment.models';
import { parseApiError } from '../../../core/services/api-error.util';
import { AttachmentsApiService } from '../../../core/services/attachments-api.service';
import { ErrorBannerComponent } from '../error-banner/error-banner.component';
import { StatusBadgeComponent } from '../status-badge/status-badge.component';

@Component({
  selector: 'app-attachment-panel',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, StatusBadgeComponent, ErrorBannerComponent],
  styles: [
    `
      .attach-box { border: 1px solid #dbe4f0; border-radius: 10px; padding: 0.9rem; background: #f8fafc; margin-top: 0.75rem; }
      .attach-head { display: flex; justify-content: space-between; align-items: center; gap: 0.75rem; flex-wrap: wrap; margin-bottom: 0.5rem; }
      .attach-title { font-size: 0.875rem; font-weight: 700; color: #0f2942; margin: 0; }
      .attach-hint { font-size: 0.75rem; color: #475569; margin: 0; }
      .attach-progress { height: 6px; border-radius: 999px; background: #e2e8f0; overflow: hidden; margin: 0.5rem 0; }
      .attach-progress-fill { height: 100%; background: #2563eb; transition: width 0.15s ease; }
      .attach-list { display: flex; flex-direction: column; gap: 0.45rem; margin-top: 0.5rem; }
      .attach-row { display: flex; justify-content: space-between; align-items: center; gap: 0.75rem; flex-wrap: wrap; background: #fff; border: 1px solid #e2e8f0; border-radius: 8px; padding: 0.5rem 0.75rem; }
      .attach-meta { font-size: 0.75rem; color: #475569; }
      .attach-actions { display: flex; gap: 0.4rem; align-items: center; }
    `
  ],
  template: `
    <div class="attach-box">
      <div class="attach-head">
        <div>
          <h4 class="attach-title">{{ title() }} ({{ items().length }})</h4>
          @if (!readonly()) {
            <p class="attach-hint">Allowed: PDF, PNG, JPG/JPEG, DOCX · Max 10 MB per file · Up to {{ maxFiles() }} files</p>
          }
        </div>
        @if (!readonly()) {
          <label class="ww-btn ww-btn-secondary ww-btn-sm" style="cursor: pointer;">
            {{ uploading() ? 'Uploading...' : 'Select File(s)' }}
            <input
              type="file"
              style="display: none;"
              [multiple]="allowMultiple()"
              [disabled]="uploading()"
              accept=".pdf,.png,.jpg,.jpeg,.docx"
              (change)="onFilesSelected($event)"
            />
          </label>
        }
      </div>

      <app-error-banner [message]="errorMessage()" (dismiss)="errorMessage.set(null)" />

      @if (uploading()) {
        <div class="attach-progress" role="progressbar" [attr.aria-valuenow]="uploadProgress()" aria-valuemin="0" aria-valuemax="100">
          <div class="attach-progress-fill" [style.width.%]="uploadProgress()"></div>
        </div>
        <div class="attach-hint">Uploading attachment ({{ uploadProgress() }}%)...</div>
      }

      @if (loading()) {
        <div class="attach-hint">Loading attachments...</div>
      } @else if (items().length === 0) {
        <div class="attach-hint">No attachments linked to this request.</div>
      } @else {
        <div class="attach-list">
          @for (item of items(); track item.id) {
            <div class="attach-row">
              <div>
                <div><strong>{{ item.originalFileName }}</strong></div>
                <div class="attach-meta">
                  {{ formatSize(item.sizeBytes) }} · Attempt #{{ item.revisionAttemptNumber }} · {{ item.createdAtUtc | date: 'short' }}
                </div>
              </div>
              <div class="attach-actions">
                <app-status-badge
                  [label]="item.status"
                  [tone]="item.status === 'Superseded' ? 'warn' : item.status === 'Attached' ? 'success' : 'neutral'"
                />
                <button
                  type="button"
                  class="ww-btn ww-btn-secondary ww-btn-sm"
                  (click)="downloadItem(item)"
                >
                  Download
                </button>
                @if (!readonly() && item.status !== 'Superseded') {
                  <button
                    type="button"
                    class="ww-btn ww-btn-danger-outline ww-btn-sm"
                    [disabled]="removingId() === item.id"
                    (click)="removeItem(item)"
                  >
                    {{ removingId() === item.id ? 'Removing...' : 'Remove' }}
                  </button>
                }
              </div>
            </div>
          }
        </div>
      }
    </div>
  `
})
export class AttachmentPanelComponent {
  private readonly api = inject(AttachmentsApiService);

  readonly title = input('Attachments');
  readonly instanceId = input<string | null>(null);
  readonly fieldKey = input('attachments');
  readonly readonly = input(false);
  readonly allowMultiple = input(true);
  readonly maxFiles = input<number>(DEFAULT_MAX_FILES_PER_REQUEST);

  readonly items = model<AttachmentDto[]>([]);
  readonly loading = signal(false);
  readonly uploading = signal(false);
  readonly uploadProgress = signal(0);
  readonly removingId = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);

  constructor() {
    effect(() => {
      const id = this.instanceId();
      if (!id) {
        return;
      }

      this.loading.set(true);
      this.errorMessage.set(null);
      this.api
        .listByInstance(id)
        .pipe(finalize(() => this.loading.set(false)))
        .subscribe({
          next: (list) => this.items.set(list),
          error: (err) => this.errorMessage.set(parseApiError(err, 'Failed to load attachments.').message)
        });
    });
  }

  onFilesSelected(event: Event): void {
    const inputEl = event.target as HTMLInputElement | null;
    const files = inputEl?.files ? Array.from(inputEl.files) : [];
    if (inputEl) {
      inputEl.value = '';
    }
    if (files.length === 0) {
      return;
    }

    const activeCount = this.items().filter((i) => i.status !== 'Superseded' && i.status !== 'Deleted').length;
    if (!this.allowMultiple() && activeCount >= 1) {
      this.errorMessage.set('Only a single attachment is allowed for this field. Remove the existing file first.');
      return;
    }

    if (activeCount + files.length > this.maxFiles()) {
      this.errorMessage.set(`Maximum of ${this.maxFiles()} attachments allowed per request.`);
      return;
    }

    for (const file of files) {
      const ext = file.name.includes('.') ? `.${file.name.split('.').pop()!.toLowerCase()}` : '';
      if (!DEFAULT_ALLOWED_EXTENSIONS.includes(ext as (typeof DEFAULT_ALLOWED_EXTENSIONS)[number])) {
        this.errorMessage.set(`Unsupported file type '${file.name}'. Allowed: PDF, PNG, JPG, JPEG, DOCX.`);
        return;
      }
      if (file.size <= 0 || file.size > DEFAULT_MAX_FILE_SIZE_BYTES) {
        this.errorMessage.set(`File '${file.name}' must be between 1 byte and 10 MB.`);
        return;
      }
    }

    this.uploadSequential(files, 0);
  }

  downloadItem(item: AttachmentDto): void {
    this.errorMessage.set(null);
    this.api.download(item.id).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = item.originalFileName;
        link.click();
        URL.revokeObjectURL(url);
      },
      error: (err) => this.errorMessage.set(parseApiError(err, 'Failed to download attachment.').message)
    });
  }

  removeItem(item: AttachmentDto): void {
    this.errorMessage.set(null);
    this.removingId.set(item.id);
    this.api
      .remove(item.id)
      .pipe(finalize(() => this.removingId.set(null)))
      .subscribe({
        next: () => {
          if (item.status === 'Temporary') {
            this.items.update((prev) => prev.filter((x) => x.id !== item.id));
          } else {
            this.items.update((prev) =>
              prev.map((x) => (x.id === item.id ? { ...x, status: 'Superseded' } : x))
            );
          }
        },
        error: (err) => this.errorMessage.set(parseApiError(err, 'Failed to remove attachment.').message)
      });
  }

  formatSize(bytes: number): string {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
  }

  private uploadSequential(files: File[], idx: number): void {
    if (idx >= files.length) {
      this.uploading.set(false);
      this.uploadProgress.set(0);
      return;
    }

    this.errorMessage.set(null);
    this.uploading.set(true);
    this.uploadProgress.set(0);

    this.api.upload(files[idx], this.instanceId(), this.fieldKey()).subscribe({
      next: (ev) => {
        if (ev.type === HttpEventType.UploadProgress && ev.total) {
          this.uploadProgress.set(Math.round((100 * ev.loaded) / ev.total));
        } else if (ev.type === HttpEventType.Response && ev.body) {
          this.items.update((prev) => [ev.body!, ...prev]);
          this.uploadSequential(files, idx + 1);
        }
      },
      error: (err) => {
        this.uploading.set(false);
        this.uploadProgress.set(0);
        this.errorMessage.set(parseApiError(err, `Failed uploading '${files[idx].name}'.`).message);
      }
    });
  }
}
