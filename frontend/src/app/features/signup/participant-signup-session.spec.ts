import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import type { Observable } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ParticipantSignupApi, type SignupResult } from './participant-signup-api';
import { ParticipantSignupSession, signupQuoteDebounceMs } from './participant-signup-session';

const draft = { practical: { first_name: 'Test' }, entry: { 'entry:1': 'on' } };
const result: SignupResult = { errors: {}, categories: { entry: [{ price: 250 }] }, total: 250, paid: 0 };

describe('participant signup session', () => {
  let http: HttpTestingController;
  let session: ParticipantSignupSession;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), ParticipantSignupSession],
    });
    http = TestBed.inject(HttpTestingController);
    session = TestBed.inject(ParticipantSignupSession);
  });

  afterEach(() => http.verify());

  it('redeems a bookmark using POST and sends only the scoped session to later signup actions', () => {
    const bearer = 'A'.repeat(64);
    const accessSession = 'opaque-session';
    session.loadBookmark(bearer);
    const redeem = http.expectOne('/api/signup/access/redeem');
    expect(redeem.request.method).toBe('POST');
    expect(redeem.request.body).toEqual({ token: bearer });
    expect(redeem.request.url).not.toContain(bearer);
    redeem.flush({ accessSession });
    const load = http.expectOne('/api/signup/load');
    expect(load.request.body).toEqual({ accessSession });
    load.flush({ id: 21, signup: {}, warnings: [], errors: [], quoteAccess: 'scoped-quote' });
    session.review(draft, 'da');
    const review = http.expectOne('/api/signup/submit');
    expect(review.request.body).toEqual({ signup: draft, lang: 'da', info: { id: 21, accessSession } });
    review.flush({ token: 'review', result });
    session.confirm();
    const confirm = http.expectOne('/api/signup/confirm');
    expect(confirm.request.body).toEqual({ token: 'review', info: { id: 21, accessSession } });
    confirm.flush({ result, info: { id: 21, password: null } });
    expect(session.state().kind).toBe('confirmed');
  });

  it('renews the same identity without returning a replacement prefill', () => {
    session.loadBookmark('A'.repeat(64));
    http.expectOne('/api/signup/access/redeem').flush({ accessSession: 'expired-session' });
    http.expectOne('/api/signup/load').flush({ id: 21, signup: {}, warnings: [], errors: [] });
    session.refreshBookmark();
    const redeem = http.expectOne('/api/signup/access/redeem');
    expect(redeem.request.body).toEqual({ token: 'A'.repeat(64) });
    redeem.flush({ accessSession: 'renewed-session' });
    http
      .expectOne('/api/signup/load')
      .flush({ id: 21, signup: { first_name: 'Server value' }, warnings: [], errors: [] });
    expect(session.state().kind).toBe('draft');
    expect(session.refreshStatus()).toBe('success');
    session.review(draft, 'da');
    const review = http.expectOne('/api/signup/submit');
    expect(review.request.body).toEqual({
      signup: draft,
      lang: 'da',
      info: { id: 21, accessSession: 'renewed-session' },
    });
    review.flush({ token: 'review', result });
    session.refreshBookmark();
    http.expectOne('/api/signup/access/redeem').flush(null, { status: 400, statusText: 'Bad Request' });
    expect(session.refreshStatus()).toBe('failed');
    session.confirm();
    http.expectNone('/api/signup/confirm');
  });

  it('rejects unusable bookmarks without silently sending a new signup', () => {
    session.loadBookmark('B'.repeat(64));
    http.expectOne('/api/signup/access/redeem').flush(null, { status: 400, statusText: 'Bad Request' });
    expect(session.state().kind).toBe('load-rejected');
    session.review(draft, 'da');
    http.expectNone('/api/signup/submit');
    session.startNew();
    session.load(21, '123456');
    http.expectOne('/api/signup/load').flush({ id: 21, signup: {}, warnings: [], errors: [] });
    expect(session.state().kind).toBe('loaded');
  });

  it('debounces live estimates and dismisses a formerly current total while new choices are pending', () => {
    vi.useFakeTimers();
    try {
      session.quoteLater(draft, 'da');
      vi.advanceTimersByTime(signupQuoteDebounceMs);
      const old = http.expectOne('/api/signup/quote');
      expect(old.request.body).toEqual({ signup: draft, lang: 'da' });

      const changed = { ...draft, entry: { 'entry:2': 'on' } };
      session.quoteLater(changed, 'en');
      expect(old.cancelled).toBe(true);
      expect(session.estimate()).toEqual({ kind: 'pending' });
      vi.advanceTimersByTime(signupQuoteDebounceMs - 1);
      http.expectNone('/api/signup/quote');
      vi.advanceTimersByTime(1);
      const next = http.expectOne('/api/signup/quote');
      expect(next.request.body).toEqual({ signup: changed, lang: 'en' });
      next.flush({ total: 400, paid: 20 });
      expect(session.estimate()).toEqual({ kind: 'priced', total: 400, paid: 20 });

      session.invalidateReview();
      expect(session.estimate()).toEqual({ kind: 'hidden' });
      http.expectNone('/api/signup/submit');
      http.expectNone('/api/signup/confirm');
    } finally {
      vi.useRealTimers();
    }
  });

  it('uses a load-only capability without quoting another identity or re-sending the signup code', () => {
    vi.useFakeTimers();
    try {
      session.load(42, '123456');
      http.expectOne('/api/signup/load').flush({
        id: 42,
        signup: {},
        warnings: [],
        errors: [],
        quoteAccess: 'quote-only-token',
      });
      expect(session.state()).toEqual({ kind: 'loaded', prefill: { id: 42, signup: {}, warnings: [], errors: [] } });
      session.quoteLater(draft, 'en');
      vi.advanceTimersByTime(signupQuoteDebounceMs);
      const quote = http.expectOne('/api/signup/quote');
      expect(quote.request.body).toEqual({ signup: draft, lang: 'en', quoteAccess: 'quote-only-token' });

      session.load(43, '000000');
      expect(quote.cancelled).toBe(true);
      http
        .expectOne('/api/signup/load')
        .flush(
          { id: null, signup: {}, warnings: [], errors: [{ type: 'wrong_info' }] },
          { status: 400, statusText: 'Bad Request' },
        );
      session.quoteLater(draft, 'en');
      vi.advanceTimersByTime(signupQuoteDebounceMs);
      http.expectNone('/api/signup/quote');
      expect(session.estimate()).toEqual({ kind: 'hidden' });

      session.load(42, '123456');
      http.expectOne('/api/signup/load').flush({ id: 42, signup: {}, warnings: [], errors: [] });
      session.quoteLater(draft, 'en');
      vi.advanceTimersByTime(signupQuoteDebounceMs);
      http.expectNone('/api/signup/quote');
      expect(session.estimate()).toEqual({ kind: 'unavailable' });
    } finally {
      vi.useRealTimers();
    }
  });

  it('isolates a second participant from the first participant’s quote, review and confirmation', () => {
    vi.useFakeTimers();
    try {
      session.load(21, '000021');
      http.expectOne('/api/signup/load').flush({
        id: 21,
        signup: { first_name: 'First synthetic participant' },
        warnings: [],
        errors: [],
        quoteAccess: 'first-quote',
      });
      session.review(draft, 'da');
      http.expectOne('/api/signup/submit').flush({ token: 'first-review', result: { ...result, paid: 100 } });
      expect(session.state().kind).toBe('reviewed');

      session.load(22, '000022');
      expect(session.estimate()).toEqual({ kind: 'hidden' });
      session.confirm();
      http.expectNone('/api/signup/confirm');
      const secondPrefill = {
        id: 22,
        signup: { first_name: 'Second synthetic participant' },
        warnings: [],
        errors: [],
      };
      http.expectOne('/api/signup/load').flush({ ...secondPrefill, quoteAccess: 'second-quote' });
      expect(session.state()).toEqual({ kind: 'loaded', prefill: secondPrefill });
      session.confirm();
      http.expectNone('/api/signup/confirm');

      const secondDraft = { practical: { first_name: 'Second synthetic participant' }, entry: { 'entry:2': 'on' } };
      session.quoteLater(secondDraft, 'en');
      vi.advanceTimersByTime(signupQuoteDebounceMs);
      const quote = http.expectOne('/api/signup/quote');
      expect(quote.request.body).toEqual({ signup: secondDraft, lang: 'en', quoteAccess: 'second-quote' });
      quote.flush({ total: 250, paid: 25 });
      expect(session.estimate()).toEqual({ kind: 'priced', total: 250, paid: 25 });
      session.review(secondDraft, 'en');
      const review = http.expectOne('/api/signup/submit');
      expect(review.request.body).toEqual({ signup: secondDraft, lang: 'en', info: { id: 22, password: '000022' } });
      review.flush({ token: 'second-review', result: { ...result, paid: 25 } });
      session.confirm();
      const confirm = http.expectOne('/api/signup/confirm');
      expect(confirm.request.body).toEqual({ token: 'second-review', info: { id: 22, password: '000022' } });
      confirm.flush({ result: { ...result, paid: 25 }, info: { id: 22, password: null } });
      expect(session.state().kind).toBe('confirmed');
      http.expectNone(request => request.url.startsWith('/api/management/signup-form/preview'));
    } finally {
      vi.useRealTimers();
    }
  });

  it('uses the Fastasys read endpoints and safely encodes document keys', () => {
    const api = TestBed.inject(ParticipantSignupApi);
    const cases: readonly (readonly [string, () => Observable<unknown>])[] = [
      ['/api/signup/status', () => api.status()],
      ['/api/signup/pages', () => api.pages()],
      ['/api/signup/pages/a%2Fb', () => api.page('a/b')],
      ['/api/signup/config', () => api.configKeys()],
      ['/api/signup/config/main_signup_only', () => api.config('main_signup_only')],
      ['/api/signup/food', () => api.food()],
      ['/api/signup/activities', () => api.activities()],
      ['/api/signup/wear', () => api.wear()],
    ];
    for (const [url, subscribe] of cases) {
      subscribe().subscribe();
      const request = http.expectOne(url);
      expect(request.request.method).toBe('GET');
      request.flush({});
    }
    expect(api.wearImageUrl(42)).toBe('/api/signup/wear-images/42');
  });

  it('reviews with grouped payload, then confirms exactly once and returns the actual new signup receipt', () => {
    session.review(draft, 'da');
    const submit = http.expectOne('/api/signup/submit');
    expect(submit.request.body).toEqual({ signup: draft, lang: 'da' });
    expect(session.state().kind).toBe('reviewing');
    submit.flush({ token: 'test-token', result });
    expect(session.state()).toEqual({ kind: 'reviewed', result });

    session.confirm();
    session.confirm();
    const confirm = http.expectOne('/api/signup/confirm');
    expect(confirm.request.body).toEqual({ token: 'test-token' });
    const receipt = { result, info: { id: 21, password: '000123' } };
    confirm.flush(receipt);
    expect(session.state()).toEqual({ kind: 'confirmed', receipt });
  });

  it('loads by email and uses the returned participant number and unchanged code when editing', () => {
    session.load('person@example.test', '000123');
    const load = http.expectOne('/api/signup/load');
    expect(load.request.body).toEqual({ id: 'person@example.test', password: '000123' });
    const prefill = { id: 42, signup: { first_name: 'Test' }, warnings: [{ type: 'wear' }], errors: [] };
    load.flush(prefill);
    expect(session.state()).toEqual({ kind: 'loaded', prefill });

    const credentials = { id: 42, password: '000123' };
    session.review(draft, 'en');
    const submit = http.expectOne('/api/signup/submit');
    expect(submit.request.body).toEqual({ signup: draft, lang: 'en', info: credentials });
    submit.flush({ token: 'edit-token', result });
    session.confirm();
    const confirm = http.expectOne('/api/signup/confirm');
    expect(confirm.request.body).toEqual({ token: 'edit-token', info: credentials });
    const receipt = { result, info: { id: 42, password: null } };
    confirm.flush(receipt);
    expect(session.state()).toEqual({ kind: 'confirmed', receipt });
  });

  it('preserves structured validation or closed-signup errors instead of claiming success', () => {
    session.review(draft, 'en');
    const rejection = { ...result, errors: { confirm: [{ type: 'signup_closed' }] } };
    http
      .expectOne('/api/signup/submit')
      .flush({ result: rejection, token: null }, { status: 403, statusText: 'Forbidden' });
    expect(session.state()).toEqual({ kind: 'review-rejected', result: rejection });
    session.confirm();
    http.expectNone('/api/signup/confirm');
  });

  it('keeps form-module errors and distinguishes an already consumed token', () => {
    session.review(draft, 'en');
    const validation = { ...result, errors: { together: [{ type: 'required', module: 'activities', id: 'pick' }] } };
    http
      .expectOne('/api/signup/submit')
      .flush({ result: validation, token: null }, { status: 400, statusText: 'Bad Request' });
    expect(session.state()).toEqual({ kind: 'review-rejected', result: validation });

    session.review(draft, 'en');
    http.expectOne('/api/signup/submit').flush({ token: 'consumed', result });
    session.confirm();
    const consumed = { ...result, errors: { confirm: [{ type: 'already_confirmed' }] } };
    http
      .expectOne('/api/signup/confirm')
      .flush({ result: consumed, info: null }, { status: 409, statusText: 'Conflict' });
    expect(session.state()).toEqual({ kind: 'already-confirmed', result: consumed });
    session.confirm();
    session.review(draft, 'en');
    http.expectNone('/api/signup/confirm');
    http.expectNone('/api/signup/submit');
  });

  it('does not expose the reviewed total or permit confirmation after subsequent form changes', () => {
    session.review(draft, 'en');
    const stale = http.expectOne('/api/signup/submit');
    session.invalidateReview();
    stale.flush({ token: 'stale-token', result });
    expect(session.state()).toEqual({ kind: 'draft' });
    session.confirm();
    http.expectNone('/api/signup/confirm');
  });

  it('does not retry or start a fresh submission after a lost confirmation response', () => {
    session.review(draft, 'en');
    http.expectOne('/api/signup/submit').flush({ token: 'test-token', result });
    session.confirm();
    http.expectOne('/api/signup/confirm').error(new ProgressEvent('error'));
    expect(session.state()).toEqual({ kind: 'confirmation-unknown' });
    session.confirm();
    session.review(draft, 'en');
    http.expectNone('/api/signup/confirm');
    http.expectNone('/api/signup/submit');
  });

  it('keeps wrong credentials and rate-limit errors distinct from transport errors', () => {
    session.load(42, '000123');
    const prefill = { id: null, signup: {}, warnings: [], errors: [{ type: 'wrong_info' }] };
    http.expectOne('/api/signup/load').flush(prefill, { status: 400, statusText: 'Bad Request' });
    expect(session.state()).toEqual({ kind: 'load-rejected', prefill });

    session.load(42, '000123');
    const rateLimited = { ...prefill, errors: [{ type: 'too_many_attempts' }] };
    http.expectOne('/api/signup/load').flush(rateLimited, { status: 429, statusText: 'Too Many Requests' });
    expect(session.state()).toEqual({ kind: 'load-rejected', prefill: rateLimited });

    session.load(42, '000123');
    http.expectOne('/api/signup/load').flush(null, { status: 503, statusText: 'Unavailable' });
    expect(session.state()).toEqual({ kind: 'request-failed', operation: 'load' });
  });
  it('drops the first identity when a later participant switch fails', () => {
    session.load(21, '123456');
    http.expectOne('/api/signup/load').flush({ id: 21, signup: {}, warnings: [], errors: [] });
    session.load(42, '654321');
    http
      .expectOne('/api/signup/load')
      .flush(
        { id: null, signup: {}, warnings: [], errors: [{ type: 'wrong_info' }] },
        { status: 400, statusText: 'Bad Request' },
      );
    session.invalidateReview();
    session.review(draft, 'en');
    http.expectNone('/api/signup/submit');

    session.startNew();
    session.review(draft, 'en');
    const review = http.expectOne('/api/signup/submit');
    expect(review.request.body).toEqual({ signup: draft, lang: 'en' });
    review.flush({ token: 'new-signup', result });
  });
});
