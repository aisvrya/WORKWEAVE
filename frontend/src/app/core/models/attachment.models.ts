export type AttachmentStatus = 'Temporary' | 'Attached' | 'Superseded' | 'Deleted';

export interface AttachmentDto {
  id: string;
  workflowInstanceId: string | null;
  fieldKey: string;
  originalFileName: string;
  contentType: string;
  fileExtension: string;
  sizeBytes: number;
  sha256Hash: string;
  uploadedByUserId: string;
  uploadedByEmail: string;
  revisionAttemptNumber: number;
  status: AttachmentStatus;
  createdAtUtc: string;
  attachedAtUtc: string | null;
  removedAtUtc: string | null;
}

export const DEFAULT_ALLOWED_EXTENSIONS = ['.pdf', '.png', '.jpg', '.jpeg', '.docx'] as const;
export const DEFAULT_MAX_FILE_SIZE_BYTES = 10 * 1024 * 1024;
export const DEFAULT_MAX_FILES_PER_REQUEST = 5;
