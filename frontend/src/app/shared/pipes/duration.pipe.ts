import { Pipe, PipeTransform } from '@angular/core';

@Pipe({
  name: 'duration',
  standalone: true
})
export class DurationPipe implements PipeTransform {
  transform(durationMs: number | null | undefined): string {
    if (durationMs === null || durationMs === undefined || Number.isNaN(durationMs)) {
      return '—';
    }
    if (durationMs < 1000) {
      return `${Math.round(durationMs)} ms`;
    }
    const seconds = durationMs / 1000;
    if (seconds < 60) {
      return `${seconds.toFixed(1)} s`;
    }
    const minutes = seconds / 60;
    if (minutes < 60) {
      return `${minutes.toFixed(1)} min`;
    }
    const hours = minutes / 60;
    if (hours < 24) {
      return `${hours.toFixed(1)} hr`;
    }
    const days = hours / 24;
    return `${days.toFixed(1)} d`;
  }
}
