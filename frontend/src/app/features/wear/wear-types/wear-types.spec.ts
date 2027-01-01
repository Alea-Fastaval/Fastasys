import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { WearTypeSummary } from '@shared/types';
import { AuthService, TranslationService } from '@shared/services';
import { WearTypesComponent } from './wear-types';

const types: WearTypeSummary[] = [
  {
    id: 2,
    nameDanish: 'Kasket',
    descriptionDanish: 'Sort kasket',
    nameEnglish: 'Cap',
    descriptionEnglish: 'Black cap',
    position: 2,
  },
  { id: 1, nameDanish: 'T-shirt', descriptionDanish: '', nameEnglish: 'A shirt', descriptionEnglish: '', position: 1 },
];

describe('WearTypesComponent (the previous system wear/showwear)', () => {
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

  it('lists wear names and descriptions by localized name with view-only actions for wear_view', () => {
    const { element } = render(['wear_view'], types);

    expect([...element.querySelectorAll('tbody th')].map(name => name.textContent?.trim())).toEqual(['A shirt', 'Cap']);
    expect(element.textContent).toContain('Black cap');
    expect(element.querySelectorAll('.view-wear button')).toHaveLength(2);
    expect(element.querySelector('.move-up, .create-wear, .edit-wear, .delete-wear')).toBeNull();
  });

  it('sorts Danish and English displayed names independently and no longer offers manual reordering', () => {
    const { fixture, element } = render(['wear_edit'], types);
    const translation = TestBed.inject(TranslationService);
    translation.currentLang.set('da');
    fixture.detectChanges();
    expect([...element.querySelectorAll('tbody th')].map(name => name.textContent?.trim())).toEqual([
      'Kasket',
      'T-shirt',
    ]);
    translation.currentLang.set('en');
    fixture.detectChanges();
    expect([...element.querySelectorAll('tbody th')].map(name => name.textContent?.trim())).toEqual(['A shirt', 'Cap']);
    expect(element.querySelector('.move-up, .move-down, .position')).toBeNull();
    expect(element.querySelectorAll('.edit-wear button')).toHaveLength(2);
  });

  it('keeps the loading failure visible for retry', () => {
    const { element } = render(['wear_view'], null);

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

  it("shows the previous system's noResults page when there are no types", () => {
    const { element } = render(['wear_edit'], []);

    expect(element.textContent).toContain('wear.messages.notFound');
    expect(element.querySelector('.create-wear button')).not.toBeNull();
  });
});
