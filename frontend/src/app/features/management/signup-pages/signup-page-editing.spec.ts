import { describe, expect, it } from 'vitest';
import { JsonObject } from '@shared/types';
import {
  EditorItem,
  EditorNode,
  EditorOption,
  EditorPage,
  canMove,
  fieldText,
  findNode,
  fromDocument,
  insertItem,
  insertOption,
  insertSection,
  levelOf,
  moveNode,
  newItem,
  newOption,
  newSection,
  parseAdvanced,
  removeNode,
  selectionContext,
  toDocument,
  withAdvanced,
  withFlag,
  withText,
} from './signup-page-editing';

// A page in the previous system's shape, with the kinds of values its files have
const pageDocument = (): JsonObject => ({
  order: 2,
  slug: { en: 'Practical', da: 'Praktisk' },
  title: { en: 'Practical info', da: 'Praktisk info' },
  display_logic: [{ type: 'default', status: 'normal' }],
  sections: [
    {
      headline: { en: 'Contact', da: 'Kontakt' },
      items: [
        { type: 'paragraph', text: { en: 'Intro', da: 'Intro' } },
        {
          type: 'email',
          text: { en: 'Email', da: 'E-mail' },
          infosys_id: 'email',
          required: 'true',
          errors: { required: { en: 'Missing', da: 'Mangler' } },
        },
        {
          type: 'radio',
          text: { en: 'Choose', da: 'Vælg' },
          infosys_id: 'choice',
          options: [
            { value: 'a', text: { en: 'A', da: 'A' }, default: true },
            { value: 'b', text: { en: 'B', da: 'B' } },
          ],
        },
      ],
    },
    { module: 'food', folding: { show: { en: 'Show', da: 'Vis' }, hide: { en: 'Hide', da: 'Skjul' } } },
    { headline: { en: 'Last', da: 'Sidst' }, items: [{ type: 'select', text: { en: 'S', da: 'S' }, infosys_id: 's' }] },
  ],
});

const items = (page: EditorPage, section = 0): EditorItem[] => page.sections[section].items ?? [];
const options = (item: EditorItem): EditorOption[] => item.options ?? [];
const node = (page: EditorPage, uid: string): EditorNode => {
  const found = findNode(page, uid);
  if (!found) throw new Error(`No element ${uid}`);
  return found;
};

describe('fromDocument and toDocument', () => {
  it('keep every key, with the ticks as true and left out when off', () => {
    const page = fromDocument(pageDocument());

    expect(page.order).toBe(2);
    expect(page.advanced).toEqual({ display_logic: [{ type: 'default', status: 'normal' }] });
    expect(page.sections[1]).toMatchObject({ module: 'food', headline: null, items: null });
    expect(items(page)[1]).toMatchObject({ fieldKey: 'email', required: true, disabled: false });
    expect(items(page)[1].advanced).toEqual({ errors: { required: { en: 'Missing', da: 'Mangler' } } });
    expect(items(page)[2].options?.[0].advanced).toEqual({ default: true });
    expect(items(page)[0].fieldKey).toBeNull();

    const expected = pageDocument();
    const email = ((expected['sections'] as JsonObject[])[0]['items'] as JsonObject[])[1];
    email['required'] = true;
    expect(toDocument(page)).toEqual(expected);
  });

  it('gives every element its own uid', () => {
    const page = fromDocument(pageDocument());
    const uids = [
      ...page.sections.map(section => section.uid),
      ...page.sections.flatMap(section => (section.items ?? []).map(item => item.uid)),
      ...options(items(page)[2]).map(option => option.uid),
    ];
    expect(new Set(uids).size).toBe(uids.length);
    expect(levelOf(page)).toBe('page');
    expect(levelOf(page.sections[0])).toBe('section');
    expect(levelOf(items(page)[0])).toBe('item');
    expect(levelOf(options(items(page)[2])[0])).toBe('option');
  });
});

describe('texts, ticks and Avanceret', () => {
  it('changes one text and nothing else', () => {
    const page = fromDocument(pageDocument());
    const email = items(page)[1];

    const changed = withText(page, email.uid, 'text.da', 'Din e-mail');
    expect(fieldText(node(changed, email.uid), 'text.da')).toBe('Din e-mail');
    expect(fieldText(node(changed, email.uid), 'text.en')).toBe('Email');
    expect(fieldText(items(withText(page, email.uid, 'fieldKey', 'mail'))[1], 'fieldKey')).toBe('mail');
    expect(withText(page, 'page', 'slug.en', 'Info').slug).toEqual({ en: 'Info', da: 'Praktisk' });
    expect(fieldText(page.sections[1], 'module')).toBe('food');
    expect(fieldText(page.sections[1], 'headline.da')).toBe('');
    // The original is untouched
    expect(fieldText(email, 'text.da')).toBe('E-mail');
  });

  it('turns a tick off by leaving the key out', () => {
    const page = fromDocument(pageDocument());
    const email = items(page)[1];
    const off = toDocument(withFlag(page, email.uid, 'required', false));
    const disabled = toDocument(withFlag(page, email.uid, 'disabled', true));

    expect(((off['sections'] as JsonObject[])[0]['items'] as JsonObject[])[1]).not.toHaveProperty('required');
    expect(((disabled['sections'] as JsonObject[])[0]['items'] as JsonObject[])[1]['disabled']).toBe(true);
  });

  it('reads Avanceret as a JSON object without the keys edited above', () => {
    expect(parseAdvanced('', 'item')).toEqual({ advanced: {} });
    expect(parseAdvanced(' {"maxlength": 20} ', 'item')).toEqual({ advanced: { maxlength: 20 } });
    expect(parseAdvanced('{"maxlength": ', 'item')).toEqual({ error: 'invalidJson' });
    expect(parseAdvanced('[1]', 'item')).toEqual({ error: 'notAnObject' });
    expect(parseAdvanced('null', 'item')).toEqual({ error: 'notAnObject' });
    expect(parseAdvanced('{"infosys_id": "x"}', 'item')).toEqual({ reserved: 'infosys_id' });
    expect(parseAdvanced('{"sections": []}', 'page')).toEqual({ reserved: 'sections' });
    expect(parseAdvanced('{"text": {}}', 'option')).toEqual({ reserved: 'text' });
    // A key edited on another level is fine here; the server decides whether it belongs
    expect(parseAdvanced('{"module": "x"}', 'item')).toEqual({ advanced: { module: 'x' } });

    const page = fromDocument(pageDocument());
    const changed = withAdvanced(page, page.sections[1].uid, { section_id: 'food' });
    expect((toDocument(changed)['sections'] as JsonObject[])[1]).toEqual({ module: 'food', section_id: 'food' });
  });
});

describe('adding, moving and deleting', () => {
  it("adds elements with the previous system's defaults", () => {
    expect(newSection()).toMatchObject({ headline: { en: 'New Section', da: 'Ny Sektion' }, items: null });
    expect(newItem('email')).toMatchObject({
      type: 'email',
      text: { en: 'New Item', da: 'Nyt Element' },
      fieldKey: 'unknown',
      required: false,
    });
    expect(newItem('paragraph').fieldKey).toBeNull();
    expect(newItem('list').fieldKey).toBeNull();
    expect(newOption()).toMatchObject({ value: 'unknown', text: { en: 'New Option', da: 'Ny Mulighed' } });

    const section = toDocument({ ...fromDocument(pageDocument()), sections: [newSection()] })[
      'sections'
    ] as JsonObject[];
    expect(section[0]).toEqual({ headline: { en: 'New Section', da: 'Ny Sektion' } });
  });

  it('adds a section after the selected one, or last', () => {
    const page = fromDocument(pageDocument());
    const first = newSection();
    const last = newSection();

    expect(insertSection(page, page.sections[0].uid, first).sections[1]).toBe(first);
    expect(insertSection(page, null, last).sections[3]).toBe(last);
  });

  it('adds an item after the selected item, or first in the section, and creates the item list', () => {
    const page = fromDocument(pageDocument());
    const after = newItem('checkbox');
    const first = newItem('date');
    const inModule = newItem('paragraph');

    expect(items(insertItem(page, page.sections[0].uid, items(page)[0].uid, after))[1]).toBe(after);
    expect(items(insertItem(page, page.sections[0].uid, null, first))[0]).toBe(first);
    expect(items(insertItem(page, page.sections[1].uid, null, inModule), 1)).toEqual([inModule]);
  });

  it('adds an option after the selected option, or last; also to a select', () => {
    const page = fromDocument(pageDocument());
    const radio = items(page)[2];
    const after = newOption();
    const last = newOption();
    const select = items(page, 2)[0];

    expect(options(items(insertOption(page, radio.uid, options(radio)[0].uid, after))[2])[1]).toBe(after);
    expect(options(items(insertOption(page, radio.uid, null, last))[2])[2]).toBe(last);
    expect(items(insertOption(page, select.uid, null, last), 2)[0].options).toEqual([last]);
  });

  it('moves within its own list and not past the ends', () => {
    const page = fromDocument(pageDocument());
    const [paragraph, email] = items(page);
    const [a, b] = options(items(page)[2]);

    expect(
      items(moveNode(page, email.uid, -1))
        .map(item => item.uid)
        .slice(0, 2),
    ).toEqual([email.uid, paragraph.uid]);
    expect(options(items(moveNode(page, a.uid, 1))[2]).map(option => option.uid)).toEqual([b.uid, a.uid]);
    expect(moveNode(page, page.sections[2].uid, -1).sections[1].uid).toBe(page.sections[2].uid);

    expect(canMove(page, paragraph.uid, -1)).toBe(false);
    expect(canMove(page, paragraph.uid, 1)).toBe(true);
    expect(canMove(page, page.sections[2].uid, 1)).toBe(false);
    expect(canMove(page, b.uid, 1)).toBe(false);
    expect(canMove(page, 'page', 1)).toBe(false);
  });

  it('deletes the element with everything in it', () => {
    const page = fromDocument(pageDocument());
    const radio = items(page)[2];

    expect(items(removeNode(page, radio.uid)).map(item => item.type)).toEqual(['paragraph', 'email']);
    expect(options(items(removeNode(page, options(radio)[0].uid))[2]).map(option => option.value)).toEqual(['b']);
    expect(removeNode(page, page.sections[0].uid).sections.map(section => section.uid)).toEqual([
      page.sections[1].uid,
      page.sections[2].uid,
    ]);
  });

  it('finds the section, item and option around the selection', () => {
    const page = fromDocument(pageDocument());
    const radio = items(page)[2];
    const option = options(radio)[1];

    expect(selectionContext(page, option.uid)).toEqual({ section: page.sections[0], item: radio, option });
    expect(selectionContext(page, radio.uid)).toEqual({ section: page.sections[0], item: radio, option: null });
    expect(selectionContext(page, page.sections[1].uid)).toEqual({
      section: page.sections[1],
      item: null,
      option: null,
    });
    expect(selectionContext(page, 'page')).toEqual({ section: null, item: null, option: null });
    expect(selectionContext(page, null)).toEqual({ section: null, item: null, option: null });
  });
});
