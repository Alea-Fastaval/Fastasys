import { Location } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { TranslationService } from '@shared/services';
import { beforeEach, afterEach, describe, expect, it, vi } from 'vitest';
import { SignupCodeRecoveryComponent } from './signup-code-recovery';

describe('public signup code recovery', () => {
  let http: HttpTestingController;
  let route: { snapshot: { fragment: string | null } };
  let replaceState: ReturnType<typeof vi.fn>;
  let lang: ReturnType<typeof signal<'da' | 'en'>>;
  beforeEach(() => {
    route = { snapshot: { fragment: null } };
    replaceState = vi.fn();
    lang = signal<'da' | 'en'>('da');
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: route },
        { provide: Location, useValue: { replaceState } },
        {
          provide: TranslationService,
          useValue: { currentLang: lang, setLanguage: (value: 'da' | 'en') => lang.set(value) },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  function element<T extends HTMLElement>(host: HTMLElement, selector: string): T {
    const found = host.querySelector<T>(selector);
    if (!found) throw new Error('Missing test control: ' + selector);
    return found;
  }

  it.each(['da', 'en'] as const)('requires both addresses and returns the same generic message (%s)', language => {
    lang.set(language);
    const fixture = TestBed.createComponent(SignupCodeRecoveryComponent);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    const id = element<HTMLInputElement>(host, '#recovery-id');
    const email = element<HTMLInputElement>(host, '#recovery-email');
    const submit = element<HTMLButtonElement>(host, 'button[type=submit]');
    expect(submit.disabled).toBe(true);
    id.value = '123';
    id.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(submit.disabled).toBe(true);
    email.value = 'shared@example.invalid';
    email.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(submit.disabled).toBe(false);
    element<HTMLFormElement>(host, 'form').dispatchEvent(new Event('submit', { cancelable: true }));
    const request = http.expectOne('/api/signup/code-recovery/request');
    expect(request.request.body).toEqual({ participantId: 123, email: 'shared@example.invalid' });
    request.flush(null, { status: 202, statusText: 'Accepted' });
    fixture.detectChanges();
    expect(host.textContent).toContain(
      language === 'da' ? 'Hvis deltagernummer og e-mail passer' : 'If the participant number and email match',
    );
    expect(host.textContent).not.toContain('shared@example.invalid');
  });

  it('removes fragment immediately and waits for explicit reset POST before revealing one-time code', () => {
    const token = 'A'.repeat(64);
    route.snapshot.fragment = 'token=' + token;
    const fixture = TestBed.createComponent(SignupCodeRecoveryComponent);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(replaceState).toHaveBeenCalledWith('/signup/recovery');
    http.expectNone('/api/signup/code-recovery/redeem');
    expect(host.textContent).not.toContain(token);
    const button = element<HTMLButtonElement>(host, 'button.ant-btn-primary');
    button.click();
    fixture.detectChanges();
    expect(button.disabled).toBe(true);
    const request = http.expectOne('/api/signup/code-recovery/redeem');
    expect(request.request.body).toEqual({ token });
    request.flush({ participantId: 123, code: '654321' });
    fixture.detectChanges();
    expect(host.textContent).toContain('654321');
    expect(host.textContent).toContain('den gamle kode virker ikke længere');
    expect(host.textContent).not.toContain(token);
    fixture.destroy();
    http.expectNone('/api/signup/code-recovery/redeem');
  });

  it('never retries an uncertain redemption automatically', () => {
    route.snapshot.fragment = 'token=' + 'A'.repeat(64);
    const fixture = TestBed.createComponent(SignupCodeRecoveryComponent);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    element<HTMLButtonElement>(host, 'button.ant-btn-primary').click();
    http.expectOne('/api/signup/code-recovery/redeem').flush(null, { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();
    expect(host.textContent).toContain('nulstillingen kunne ikke bekræftes');
    expect(host.querySelector('button.ant-btn-primary')).toBeNull();
    http.expectNone('/api/signup/code-recovery/redeem');
  });
});
