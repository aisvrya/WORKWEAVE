import { ChangeDetectionStrategy, Component, inject, signal, ViewEncapsulation } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { DomSanitizer } from '@angular/platform-browser';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-bootstrap-lab',
  standalone: true,
  imports: [ReactiveFormsModule, RouterLink],
  encapsulation: ViewEncapsulation.ShadowDom,
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: [
    `
      :host {
        display: block;
        color: #1e293b;
        --bs-blue: #0d6efd;
        --bs-primary: #0d6efd;
        --bs-primary-rgb: 13, 110, 253;
        --bs-success: #198754;
        --bs-success-rgb: 25, 135, 84;
        --bs-warning: #ffc107;
        --bs-warning-rgb: 255, 193, 7;
        --bs-light: #f8f9fa;
        --bs-light-rgb: 248, 249, 250;
        --bs-white-rgb: 255, 255, 255;
        --bs-secondary-color: #475569;
        --bs-secondary-rgb: 71, 85, 105;
        --bs-body-color: #1e293b;
        --bs-body-bg: #ffffff;
        --bs-border-color: #dee2e6;
        --bs-border-radius: 0.375rem;
        --bs-bg-opacity: 1;
      }
      .bg-primary,
      .text-bg-primary {
        background-color: #0d6efd !important;
        color: #ffffff !important;
      }
      .text-bg-success {
        background-color: #198754 !important;
        color: #ffffff !important;
      }
      .text-bg-warning {
        background-color: #ffc107 !important;
        color: #000000 !important;
      }
      .text-bg-light {
        background-color: #f8f9fa !important;
        color: #0f172a !important;
      }
    `
  ],
  template: `
    <link rel="stylesheet" [href]="bootstrapCssUrl" />
    <div class="container-fluid py-3" data-bs-theme="light">
      <nav class="navbar navbar-expand-lg navbar-dark bg-primary rounded-3 px-3 mb-4 shadow-sm">
        <span class="navbar-brand fw-bold">WORKWEAVE · Bootstrap 5 Lab</span>
        <div class="ms-auto d-flex align-items-center gap-2">
          <span class="badge text-bg-light">Isolated Shadow DOM</span>
          <a routerLink="/admin" class="btn btn-outline-light btn-sm">Back to Admin</a>
        </div>
      </nav>

      <div class="row g-3 mb-4">
        <div class="col-12 col-md-6 col-lg-4">
          <div class="card h-100 border-0 shadow-sm">
            <div class="card-body">
              <span class="badge text-bg-primary mb-2">Grid · col-lg-4</span>
              <h5 class="card-title">Responsive 12-Col Layout</h5>
              <p class="card-text text-secondary mb-0">
                Uses Bootstrap 5 container, row, and responsive breakpoints without altering the core WORKWEAVE theme.
              </p>
            </div>
          </div>
        </div>
        <div class="col-12 col-md-6 col-lg-4">
          <div class="card h-100 border-0 shadow-sm">
            <div class="card-body">
              <span class="badge text-bg-success mb-2">Utilities · Flex &amp; Spacing</span>
              <h5 class="card-title">Bootstrap Components</h5>
              <p class="card-text text-secondary mb-0">
                Demonstrates Bootstrap cards, navbars, badges, buttons, and utility classes.
              </p>
            </div>
          </div>
        </div>
        <div class="col-12 col-lg-4">
          <div class="card h-100 border-0 shadow-sm">
            <div class="card-body">
              <span class="badge text-bg-warning mb-2">Forms · Validation</span>
              <h5 class="card-title">Validation Feedback</h5>
              <p class="card-text text-secondary mb-0">
                Interactive reactive form below showcases Bootstrap <code>is-valid</code> and <code>is-invalid</code> states.
              </p>
            </div>
          </div>
        </div>
      </div>

      <div class="card border-0 shadow-sm">
        <div class="card-header bg-white fw-semibold">Bootstrap 5 Sample Workflow Request Form</div>
        <div class="card-body">
          <form [formGroup]="sampleForm" (ngSubmit)="submit()" novalidate>
            <div class="row g-3">
              <div class="col-md-6">
                <label class="form-label" for="bsCode">Workflow Code</label>
                <input
                  id="bsCode"
                  class="form-control"
                  [class.is-invalid]="sampleForm.controls.code.touched && sampleForm.controls.code.invalid"
                  [class.is-valid]="sampleForm.controls.code.touched && sampleForm.controls.code.valid"
                  formControlName="code"
                  placeholder="EXP_REVIEW"
                />
              </div>
              <div class="col-md-6">
                <label class="form-label" for="bsOwner">Owner Email</label>
                <input
                  id="bsOwner"
                  type="email"
                  class="form-control"
                  [class.is-invalid]="sampleForm.controls.email.touched && sampleForm.controls.email.invalid"
                  [class.is-valid]="sampleForm.controls.email.touched && sampleForm.controls.email.valid"
                  formControlName="email"
                  placeholder="owner@workweave.local"
                />
              </div>
            </div>
            <div class="d-flex justify-content-end gap-2 mt-3">
              <button type="submit" class="btn btn-primary btn-sm">Validate Form</button>
            </div>
          </form>
          @if (submittedMessage()) {
            <div class="alert alert-success mt-3 mb-0">{{ submittedMessage() }}</div>
          }
        </div>
      </div>
    </div>
  `
})
export class BootstrapLabComponent {
  private readonly fb = inject(FormBuilder);
  private readonly sanitizer = inject(DomSanitizer);
  readonly bootstrapCssUrl = this.sanitizer.bypassSecurityTrustResourceUrl('/bootstrap-demo.css');
  readonly submittedMessage = signal<string | null>(null);

  readonly sampleForm = this.fb.nonNullable.group({
    code: ['', [Validators.required, Validators.minLength(3)]],
    email: ['', [Validators.required, Validators.email]]
  });

  submit(): void {
    if (this.sampleForm.invalid) {
      this.sampleForm.markAllAsTouched();
      this.submittedMessage.set(null);
      return;
    }
    this.submittedMessage.set(`Validated ${this.sampleForm.controls.code.value} cleanly.`);
  }
}
