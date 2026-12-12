import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { WearTypeSummary } from '@shared/types';
import { AuthService } from '@shared/services';
import { WearFlashService } from '../wear-flash.service';
import { WearTypesComponent } from './wear-types';

const types: WearTypeSummary[] = [
  { id: 2, nameDanish: 'Kasket', descriptionDanish: 'Sort kasket', position: 1 },
  { id: 1, nameDanish: 'T-shirt', descriptionDanish: '', position: 2 },
];

describe('WearTypesComponent (Infosys wear/showwear)', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [WearTypesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const render = (privileges: string[], list: WearTypeSummary[] | null) => {
    TestBed.inject(AuthService).currentUser.set({
      id: 1,
      username: 'wear',
      email: '',
      firstName: '',
      lastName: '',
      roles: [],
      privileges,
    });
    const fixture = TestBed.createComponent(WearTypesComponent);
    fixture.detectChanges();
    http.match(req => /\/assets\/i18n\/(da|en)\.json$/.test(req.url)).forEach(request => request.flush({}));
    const request = http.expectOne('/api/wear-types');
    if (list) request.flush(list);
    else request.flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  };

  it('lists wear names and descriptions by position with view-only actions for wear_view', () => {
    const { element } = render(['wear_view'], types);

    expect([...element.querySelectorAll('tbody th')].map(name => name.textContent?.trim())).toEqual([
      'Kasket',
      'T-shirt',
    ]);
    expect(element.querySelector('td.description')?.textContent).toContain('Sort kasket');
    expect(element.querySelectorAll('.view-wear button')).toHaveLength(2);
    expect(element.querySelector('.move-up, .create-wear, .edit-wear, .delete-wear')).toBeNull();
  });

  it('moves a type with the arrows and reloads the list (wearlist.js switch_row)', () => {
    const { fixture, element } = render(['wear_edit'], types);

    const up = element.querySelectorAll<HTMLButtonElement>('app-button.move-up button');
    const down = element.querySelectorAll<HTMLButtonElement>('app-button.move-down button');
    // The first type can't go up and the last can't go down
    expect(up[0].disabled).toBe(true);
    expect(down[1].disabled).toBe(true);
    down[0].click();

    const move = http.expectOne('/api/wear-types/2/position');
    expect(move.request.method).toBe('PUT');
    expect(move.request.body).toEqual({ direction: 'Down' });
    move.flush(null);
    http.expectOne('/api/wear-types').flush([types[1], types[0]]);
    fixture.detectChanges();

    expect(element.querySelector('tbody tr')?.getAttribute('data-id')).toBe('1');
  });

  it('says when a move fails', () => {
    const { fixture } = render(['wear_edit'], types);

    fixture.componentInstance.move(types[1], 'Up');
    http.expectOne('/api/wear-types/1/position').flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('.move-failed')).not.toBeNull();
  });

  it('shows the message from the page before, and says when loading fails', () => {
    TestBed.inject(WearFlashService).set('error', 'inUse', { count: '3' });
    const { element } = render(['wear_view'], null);

    expect(element.textContent).toContain('wear.messages.inUse');
    expect(element.textContent).toContain('wear.messages.loadFailed');
  });

  it('requires confirmation, keeps a used type on conflict and refreshes after a successful delete', () => {
    const { fixture, element } = render(['wear_edit'], types);
    const dialog = element.querySelector('dialog');
    if (!dialog) throw Error('Missing Wear drawer');
    dialog.showModal = () => dialog.setAttribute('open', '');
    dialog.close = () => dialog.removeAttribute('open');
    const chooseDelete = (id: number) => {
      element.querySelector<HTMLButtonElement>(`[data-id="${id}"] .delete-wear button`)?.click();
      fixture.detectChanges();
    };
    const confirm = () => {
      dialog.querySelector<HTMLButtonElement>('.confirm-delete button')?.click();
      fixture.detectChanges();
    };

    chooseDelete(2);
    http.expectNone({ method: 'DELETE', url: '/api/wear-types/2' });
    confirm();
    http
      .expectOne({ method: 'DELETE', url: '/api/wear-types/2' })
      .flush({ reason: 'inUse', orderCount: 1 }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(dialog.textContent).toContain('wear.workspace.catalog.deleteInUse');
    expect(element.querySelector('[data-id="2"]')).not.toBeNull();
    expect(dialog.querySelector('.confirm-delete')).toBeNull();

    fixture.componentInstance.close();
    fixture.detectChanges();
    chooseDelete(1);
    confirm();
    http.expectOne({ method: 'DELETE', url: '/api/wear-types/1' }).flush({});
    http.expectOne('/api/wear-types').flush([types[0]]);
    fixture.detectChanges();
    expect(element.querySelector('[data-id="1"]')).toBeNull();
  });

  it("shows Infosys's noResults page when there are no types", () => {
    const { element } = render(['wear_edit'], []);

    expect(element.textContent).toContain('wear.messages.notFound');
    expect(element.querySelector('.create-wear button')).not.toBeNull();
  });
});
