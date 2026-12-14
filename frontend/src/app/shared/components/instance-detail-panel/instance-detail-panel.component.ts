import { DatePipe } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { WorkflowInstanceDetail } from '../../../core/models/instance.models';
import { AttachmentPanelComponent } from '../attachment-panel/attachment-panel.component';
import { ErrorBannerComponent } from '../error-banner/error-banner.component';
import { LoadingStateComponent } from '../loading-state/loading-state.component';
import { StatusBadgeComponent } from '../status-badge/status-badge.component';

@Component({
  selector: 'app-instance-detail-panel',
  standalone: true,
  imports: [DatePipe, AttachmentPanelComponent, StatusBadgeComponent, LoadingStateComponent, ErrorBannerComponent],
  templateUrl: './instance-detail-panel.component.html',
  styleUrl: './instance-detail-panel.component.css'
})
export class InstanceDetailPanelComponent {
  readonly instance = input<WorkflowInstanceDetail | null>(null);
  readonly loading = input(false);
  readonly errorMessage = input<string | null>(null);
  readonly close = output<void>();

  readonly formattedInputPayload = computed(() => {
    const raw = this.instance()?.inputPayloadJson;
    if (!raw) {
      return null;
    }
    try {
      return JSON.stringify(JSON.parse(raw), null, 2);
    } catch {
      return raw;
    }
  });
}
