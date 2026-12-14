import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { environment } from '../../../../environments/environment';
import { AttachmentPanelComponent } from './attachment-panel.component';

describe('AttachmentPanelComponent', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AttachmentPanelComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('validates disallowed extension/size, uploads with progress, downloads, and removes temporary/revision attachments', () => {
    const fixture = TestBed.createComponent(AttachmentPanelComponent);
    fixture.componentRef.setInput('allowMultiple', false);
    fixture.componentRef.setInput('maxFiles', 2);
    fixture.detectChanges();

    const comp = fixture.componentInstance;

    // 1. Disallowed executable file rejected client-side without HTTP call
    const exeFile = new File([new Uint8Array([0x4d, 0x5a])], 'run.exe', { type: 'application/octet-stream' });
    comp.onFilesSelected({ target: { files: [exeFile], value: 'x' } } as unknown as Event);
    expect(comp.errorMessage()).toContain('Unsupported file type');
    httpMock.expectNone(`${environment.apiBaseUrl}/api/attachments/upload`);

    // 2. Valid PDF upload completes & adds item
    const pdfFile = new File([new Uint8Array([0x25, 0x50, 0x44, 0x46])], 'doc.pdf', { type: 'application/pdf' });
    comp.onFilesSelected({ target: { files: [pdfFile], value: 'x' } } as unknown as Event);
    const upReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/attachments/upload`);
    expect(upReq.request.method).toBe('POST');
    upReq.event({ type: 1, loaded: 2, total: 4 });
    fixture.detectChanges();
    expect(comp.uploadProgress()).toBe(50);

    upReq.flush({
      id: 'att-1',
      workflowInstanceId: null,
      fieldKey: 'attachments',
      originalFileName: 'doc.pdf',
      contentType: 'application/pdf',
      fileExtension: '.pdf',
      sizeBytes: 2048,
      sha256Hash: 'abc',
      uploadedByUserId: 'u-1',
      uploadedByEmail: 'emp@w.local',
      revisionAttemptNumber: 1,
      status: 'Temporary',
      createdAtUtc: '2026-12-14T00:00:00Z',
      attachedAtUtc: null,
      removedAtUtc: null
    });
    fixture.detectChanges();

    expect(comp.items().length).toBe(1);
    expect(comp.formatSize(2048)).toBe('2.0 KB');
    expect(comp.formatSize(500)).toBe('500 B');
    expect(comp.formatSize(2 * 1024 * 1024)).toBe('2.00 MB');

    // 3. Single-file guard prevents second upload
    const pdf2 = new File([new Uint8Array([0x25, 0x50, 0x44, 0x46])], 'second.pdf', { type: 'application/pdf' });
    comp.onFilesSelected({ target: { files: [pdf2], value: 'x' } } as unknown as Event);
    expect(comp.errorMessage()).toContain('Only a single attachment');

    // 4. Download item fetches Blob cleanly
    const origCreateObjectUrl = URL.createObjectURL;
    const origRevokeObjectUrl = URL.revokeObjectURL;
    URL.createObjectURL = vi.fn(() => 'blob:mock-url');
    URL.revokeObjectURL = vi.fn();
    comp.downloadItem(comp.items()[0]);
    const dlReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/attachments/att-1/download`);
    dlReq.flush(new Blob(['%PDF'], { type: 'application/pdf' }));
    expect(URL.createObjectURL).toHaveBeenCalled();
    URL.createObjectURL = origCreateObjectUrl;
    URL.revokeObjectURL = origRevokeObjectUrl;

    // 5. Remove temporary item removes from signal list
    comp.removeItem(comp.items()[0]);
    const delReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/attachments/att-1`);
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush(null);
    expect(comp.items().length).toBe(0);
  });

  it('loads instance attachments and marks removed attached files as Superseded', () => {
    const fixture = TestBed.createComponent(AttachmentPanelComponent);
    fixture.componentRef.setInput('instanceId', 'inst-1');
    fixture.detectChanges();

    const listReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/attachments/instances/inst-1`);
    listReq.flush([
      {
        id: 'att-2',
        workflowInstanceId: 'inst-1',
        fieldKey: 'attachments',
        originalFileName: 'contract.docx',
        contentType: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
        fileExtension: '.docx',
        sizeBytes: 4096,
        sha256Hash: 'def',
        uploadedByUserId: 'u-1',
        uploadedByEmail: 'emp@w.local',
        revisionAttemptNumber: 1,
        status: 'Attached',
        createdAtUtc: '2026-12-14T00:00:00Z',
        attachedAtUtc: '2026-12-14T00:01:00Z',
        removedAtUtc: null
      }
    ]);
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    comp.removeItem(comp.items()[0]);
    httpMock.expectOne(`${environment.apiBaseUrl}/api/attachments/att-2`).flush(null);
    expect(comp.items()[0].status).toBe('Superseded');
  });
});
