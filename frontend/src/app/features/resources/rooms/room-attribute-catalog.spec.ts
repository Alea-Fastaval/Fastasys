import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Tooltip } from '@shared/components';
import { fastasysIcons } from '@shared/components/icons';
import { selectLabel } from '@shared/components/select/select.testing';
import { TranslationService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { RoomAttributeCatalog } from './room-attribute-catalog';
import { ROOM_ATTRIBUTES_API, type RoomAttributeDefinition } from './room-attributes';

const projector: RoomAttributeDefinition = { id: 27, name: 'Projektor', type: 'boolean', options: [] };

function setup() {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      fastasysIcons,
      {
        provide: TranslationService,
        useValue: { currentLang: signal('da'), translations: signal({}), translate: (key: string) => key },
      },
    ],
  });
  const fixture = TestBed.createComponent(RoomAttributeCatalog);
  const received: RoomAttributeDefinition[][] = [];
  const page = fixture.nativeElement as HTMLElement;
  const http = TestBed.inject(HttpTestingController);
  fixture.componentRef.setInput('definitions', [projector]);
  fixture.componentInstance.changed.subscribe(next => {
    received.push(next);
    fixture.componentRef.setInput('definitions', next);
  });

  function click(selector: string) {
    const button = page.querySelector<HTMLButtonElement>(selector);
    if (!button) throw new Error(`Missing button: ${selector}`);
    button.click();
    fixture.detectChanges();
  }

  async function fill(selector: string, value: string) {
    await fixture.whenStable();
    const field = page.querySelector<HTMLInputElement>(selector);
    if (!field) throw new Error('Missing attribute name field');
    field.value = value;
    field.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function submit() {
    page.querySelector('form')?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true }));
    fixture.detectChanges();
  }

  fixture.detectChanges();
  return {
    fixture,
    http,
    page,
    received,
    click,
    submit,
    fill,
    fillName: (name: string) => fill('form input:not([role="combobox"])', name),
  };
}

describe('Room attribute catalog', () => {
  it('creates a typed definition and updates the catalog after the API confirms it', async () => {
    const { fixture, page, http, received, click, fillName, submit } = setup();
    click('.toolbar button');
    await fillName('  Stole  ');
    selectLabel(fixture, page.querySelector('app-select'), 'resources.roomAttributeInteger');
    submit();
    expect(received).toHaveLength(0);
    const request = http.expectOne({ method: 'POST', url: ROOM_ATTRIBUTES_API });
    expect(request.request.body).toEqual({ name: 'Stole', type: 'integer' });
    const chairs: RoomAttributeDefinition = { id: 28, name: 'Stole', type: 'integer', options: [] };
    request.flush(chairs);
    fixture.detectChanges();
    expect(received).toEqual([[projector, chairs]]);
    expect(page.querySelector('tbody')?.textContent).toContain('Stole');
    expect(page.querySelector('form')).toBeNull();
    http.verify();
  });

  it('edits an existing definition without creating a second row', async () => {
    const { fixture, page, http, received, click, fillName, submit } = setup();
    click('button[aria-label="resources.roomAttributeEdit: Projektor"]');
    await fillName('Husets projektor');
    submit();
    const request = http.expectOne({ method: 'PUT', url: `${ROOM_ATTRIBUTES_API}/27` });
    expect(request.request.body).toEqual({ name: 'Husets projektor', type: 'boolean' });
    request.flush({ ...projector, name: 'Husets projektor' });
    fixture.detectChanges();
    expect(received.pop()).toEqual([{ ...projector, name: 'Husets projektor' }]);
    expect(page.querySelector('tbody')?.textContent).toContain('Husets projektor');
    http.verify();
  });

  it('keeps the name available to correct when the server rejects a duplicate', async () => {
    const { fixture, page, http, received, click, fillName, submit } = setup();
    click('.toolbar button');
    await fillName('projektor');
    submit();
    http
      .expectOne({ method: 'POST', url: ROOM_ATTRIBUTES_API })
      .flush({ code: 'attribute_name_exists' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(received).toHaveLength(0);
    expect(page.querySelector<HTMLInputElement>('form input')?.value).toBe('projektor');
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('resources.roomAttributeNameExists');
    http.verify();
  });

  it('does not delete without confirmation and preserves an attribute reported as in use', () => {
    const { fixture, page, http, received, click } = setup();
    click('button[aria-label="resources.roomAttributeDelete: Projektor"]');
    http.expectNone(`${ROOM_ATTRIBUTES_API}/27`);
    click('.delete-confirm .actions app-button:first-child button');
    expect(page.querySelector('.delete-confirm')).toBeNull();
    click('button[aria-label="resources.roomAttributeDelete: Projektor"]');
    const confirmButton = '.delete-confirm app-button[appearance="danger"] button';
    click(confirmButton);
    http
      .expectOne({ method: 'DELETE', url: `${ROOM_ATTRIBUTES_API}/27` })
      .flush({ code: 'attribute_in_use' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(received).toHaveLength(0);
    expect(page.querySelector('tbody')?.textContent).toContain('Projektor');
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('resources.roomAttributeInUse');
    click(confirmButton);
    http.expectOne({ method: 'DELETE', url: `${ROOM_ATTRIBUTES_API}/27` }).flush(null, {
      status: 204,
      statusText: 'No Content',
    });
    fixture.detectChanges();
    expect(received).toEqual([[]]);
    expect(page.querySelector('tbody')?.textContent).not.toContain('Projektor');
    http.verify();
  });
});

describe('Room attribute dropdown options', () => {
  const dropdown: RoomAttributeDefinition = {
    id: 33,
    name: 'Fløj',
    type: 'dropdown',
    options: [
      { id: '726d3134-496f-427f-b204-aea5127da521', label: 'Nord' },
      { id: '36a81c00-51d3-4f4f-82a6-e3a0231c51dc', label: 'Syd' },
    ],
  };

  it('creates distinct options with stable IDs and rejects invalid duplicate labels', async () => {
    const { fixture, page, http, received, click, fillName, fill, submit } = setup();
    click('.toolbar button');
    await fillName('Fløj');
    selectLabel(fixture, page.querySelector('app-select'), 'resources.roomAttributeSelect');
    click('.options > app-button button');
    await fill('.option-row:nth-of-type(1) input', '  Nord  ');
    await fill('.option-row:nth-of-type(2) input', 'nord');
    submit();
    http.expectNone({ method: 'POST', url: ROOM_ATTRIBUTES_API });
    expect(page.querySelector<HTMLButtonElement>('button[type="submit"]')?.disabled).toBe(true);
    await fill('.option-row:nth-of-type(2) input', 'Syd');
    submit();
    const request = http.expectOne({ method: 'POST', url: ROOM_ATTRIBUTES_API });
    const data = request.request.body as Omit<RoomAttributeDefinition, 'id'>;
    expect(data.type).toBe('dropdown');
    expect(data.options.map(option => option.label)).toEqual(['Nord', 'Syd']);
    const ids = data.options.map(option => option.id);
    expect(new Set(ids).size).toBe(2);
    expect(ids.every(id => /^[a-f0-9-]{36}$/.test(id))).toBe(true);
    request.flush({ ...data, id: 33 });
    expect(received[0]?.[1].options).toEqual(data.options);
    http.verify();
  });

  it('reorders existing options without changing their IDs or deleting an option in use', () => {
    const { fixture, page, http, received, click, submit } = setup();
    fixture.componentRef.setInput('definitions', [dropdown]);
    fixture.componentRef.setInput('usedOptions', new Map([[33, new Map([[dropdown.options[0].id, ['B34']]])]]));
    fixture.detectChanges();
    click('button[aria-label="resources.roomAttributeEdit: Fløj"]');
    expect(
      page.querySelector<HTMLButtonElement>('button[aria-label="resources.roomAttributeMoveOptionUp: Nord"]')?.disabled,
    ).toBe(true);
    expect(
      page.querySelector<HTMLButtonElement>('button[aria-label="resources.roomAttributeMoveOptionDown: Syd"]')
        ?.disabled,
    ).toBe(true);
    click('button[aria-label="resources.roomAttributeMoveOptionDown: Nord"]');
    click('button[aria-label="resources.roomAttributeMoveOptionUp: Nord"]');
    click('button[aria-label="resources.roomAttributeMoveOptionUp: Syd"]');
    const order = [...dropdown.options].reverse();
    submit();
    const request = http.expectOne({ method: 'PUT', url: `${ROOM_ATTRIBUTES_API}/33` });
    expect(request.request.body).toEqual({ name: 'Fløj', type: 'dropdown', options: order });
    request.flush({ ...dropdown, options: order });
    expect(received[0]?.[0].options).toEqual(order);
    http.verify();
  });

  it('keeps assigned options and saves a rename under the original ID', async () => {
    const { fixture, page, http, click, fill, submit } = setup();
    fixture.componentRef.setInput('definitions', [dropdown]);
    fixture.componentRef.setInput('usedOptions', new Map([[33, new Map([[dropdown.options[0].id, ['B34', 'C58']]])]]));
    fixture.detectChanges();
    click('button[aria-label="resources.roomAttributeEdit: Fløj"]');
    const used = page.querySelector<HTMLElement>('.option-row:nth-of-type(1) .used-option');
    expect(used?.getAttribute('tabindex')).toBe('0');
    expect(used?.getAttribute('aria-disabled')).toBe('true');
    expect(used?.querySelector('button')?.disabled).toBe(true);
    expect(used?.hasAttribute('title')).toBe(false);
    const tooltip = fixture.debugElement.query(By.css('.used-option')).injector.get(Tooltip);
    expect(tooltip.text()).toBe('resources.roomAttributeOptionInUse\n\nB34, C58');
    expect(page.textContent).not.toContain('resources.roomAttributeOptionInUse');
    click('.option-row:nth-of-type(2) button');
    await fill('.option-row:nth-of-type(1) input', 'Nordfløjen');
    submit();
    const request = http.expectOne({ method: 'PUT', url: `${ROOM_ATTRIBUTES_API}/33` });
    expect(request.request.body).toEqual({
      name: 'Fløj',
      type: 'dropdown',
      options: [{ id: dropdown.options[0].id, label: 'Nordfløjen' }],
    });
    request.flush({ code: 'attribute_in_use' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(page.querySelector('[role="alert"]')?.textContent).toContain('resources.roomAttributeOptionInUse');
    expect(page.querySelector('form')).not.toBeNull();
    http.verify();
  });
});
