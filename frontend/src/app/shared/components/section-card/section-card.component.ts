import { ChangeDetectionStrategy, Component, input } from '@angular/core';

@Component({
  selector: 'app-section-card',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="ww-card">
      <div class="ww-card-header">
        <div>
          <h2 class="ww-card-title">{{ title() }}</h2>
          @if (subtitle()) {
            <p class="ww-card-subtitle">{{ subtitle() }}</p>
          }
        </div>
        <ng-content select="[cardActions]" />
      </div>
      <div class="section-card-content">
        <ng-content />
      </div>
    </section>
  `
})
export class SectionCardComponent {
  readonly title = input.required<string>();
  readonly subtitle = input<string | null>(null);
}
