import { Directive, HostBinding, input } from '@angular/core';

@Directive({
  selector: '[appHighlightStatus]',
  standalone: true
})
export class HighlightStatusDirective {
  readonly status = input<string | null | undefined>(null, { alias: 'appHighlightStatus' });

  @HostBinding('style.borderLeft')
  get borderLeft(): string {
    switch (this.status()) {
      case 'Published':
      case 'Completed':
      case 'Approved':
        return '3px solid #16a34a';
      case 'Draft':
      case 'WaitingForApproval':
      case 'WaitingForRevision':
        return '3px solid #d97706';
      case 'Rejected':
      case 'Failed':
        return '3px solid #dc2626';
      default:
        return '3px solid transparent';
    }
  }
}
