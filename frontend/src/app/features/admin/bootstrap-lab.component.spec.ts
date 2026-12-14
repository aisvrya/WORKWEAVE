import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BootstrapLabComponent } from './bootstrap-lab.component';

describe('BootstrapLabComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [BootstrapLabComponent],
      providers: [provideRouter([])]
    }).compileComponents();
  });

  it('validates Bootstrap sample reactive form cleanly inside Shadow DOM', () => {
    const fixture = TestBed.createComponent(BootstrapLabComponent);
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    comp.submit();
    expect(comp.sampleForm.invalid).toBe(true);
    expect(comp.submittedMessage()).toBeNull();

    comp.sampleForm.setValue({ code: 'BS_DEMO', email: 'demo@workweave.local' });
    comp.submit();
    expect(comp.submittedMessage()).toBe('Validated BS_DEMO cleanly.');
  });
});
