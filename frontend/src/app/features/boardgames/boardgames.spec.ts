import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { BoardgamesComponent } from './boardgames';

function requiredElement<T extends HTMLElement>(parent: ParentNode, selector: string): T {
  const match = parent.querySelector<T>(selector);
  if (!match) throw new Error('Missing test control: ' + selector);
  return match;
}

describe('Boardgames access', () => {
  it.each([
    ['boardgame_view', false],
    ['boardgame_edit', false],
    ['boardgame_distribute_edit', true],
  ] as const)('only loads loan details with distribution permission (%s)', (privilege, canDistribute) => {
    TestBed.configureTestingModule({
      imports: [BoardgamesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(AuthService).currentUser.set({
      id: 2,
      username: 'helper',
      firstName: 'Test',
      lastName: 'Helper',
      email: '',
      roles: [],
      privileges: [privilege],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(BoardgamesComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(r => r.flush({}));
    http.expectOne('/api/boardgames').flush([{ id: 1, title: 'Test game', isPresent: true }]);
    if (canDistribute) {
      http.expectOne('/api/boardgames/loans').flush([]);
    } else {
      http.expectNone('/api/boardgames/loans');
    }
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(!!element.querySelector('.loans-section')).toBe(canDistribute);
    expect(!!element.querySelector('.action-bar button')).toBe(canDistribute);
    http.verify();
  });

  it('only checks out to the participant explicitly selected from an authorized lookup', async () => {
    TestBed.configureTestingModule({
      imports: [BoardgamesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(AuthService).currentUser.set({
      id: 2,
      username: 'helper',
      firstName: 'Test',
      lastName: 'Helper',
      email: '',
      roles: [],
      privileges: ['boardgame_distribute_edit'],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(BoardgamesComponent);
    fixture.detectChanges();
    http.match('/assets/i18n/en.json').forEach(r => r.flush({}));
    http.expectOne('/api/boardgames').flush([{ id: 1, title: 'Test game', isPresent: true }]);
    http.expectOne('/api/boardgames/loans').flush([]);
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    requiredElement<HTMLButtonElement>(page, '.action-bar button').click();
    fixture.detectChanges();
    await fixture.whenStable();
    const dialog = requiredElement(document, '.ant-modal');
    const ok = requiredElement<HTMLButtonElement>(dialog, '.ant-modal-footer button:last-child');
    expect(ok.disabled).toBe(true);
    http.expectNone('/api/boardgames/1/checkout');
    const search = requiredElement<HTMLInputElement>(dialog, '#boardgame-borrower-search');
    search.value = 'Borrower';
    search.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();
    requiredElement<HTMLButtonElement>(dialog, 'form button').click();
    http.expectOne('/api/boardgames/borrowers?search=Borrower').flush([{ id: 42, name: 'Borrower Example' }]);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(ok.disabled).toBe(true);
    const select = requiredElement<HTMLSelectElement>(dialog, '#boardgame-borrower');
    expect(select.selectedIndex).toBe(0);
    expect(select.options[1].textContent).toContain('Borrower Example (#42)');
    select.selectedIndex = 1;
    select.dispatchEvent(new Event('change', { bubbles: true }));
    fixture.detectChanges();
    await fixture.whenStable();
    expect(ok.disabled).toBe(false);

    ok.click();
    const checkout = http.expectOne('/api/boardgames/1/checkout');
    expect(checkout.request.body).toEqual({ participantId: 42 });
    checkout.flush({}, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(dialog.querySelector('[role="alert"]')?.textContent).toContain('boardgameCheckout.failed');
    expect(ok.disabled).toBe(false);

    ok.click();
    const retry = http.expectOne('/api/boardgames/1/checkout');
    expect(retry.request.body).toEqual({ participantId: 42 });
    retry.flush({ message: 'Saved', loanId: 15 });
    http.expectOne('/api/boardgames').flush([{ id: 1, title: 'Test game', isPresent: false }]);
    http
      .expectOne('/api/boardgames/loans')
      .flush([{ id: 15, boardgameTitle: 'Test game', participantName: 'Borrower Example', participantId: 42 }]);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(page.querySelector('.status-chip')?.textContent).toContain('On Loan');
    expect(page.querySelector('.loans-list')?.textContent).toContain('Borrower Example');
    expect(page.querySelector('.action-bar button')?.textContent).toContain('Return');
    http.verify();
  });
});
