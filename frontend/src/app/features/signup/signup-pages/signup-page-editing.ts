import { JsonObject, JsonValue, SignupTexts } from '@shared/types';

// The editor's copy of a signup page (the previous system: include/signup/pages/<key>.json). The fields the previous system's "Tilpas sider"
// edits are typed; every other key (display_logic, required_if, excludes …) stays in `advanced`, which the editor shows
// as JSON. Every section, item and option gets a uid, so unsaved texts stay with their element when elements are
// added, moved or deleted.

export type Lang = 'en' | 'da';
export const languages: readonly Lang[] = ['en', 'da'];

// Item types the editor can add, in menu order.
export const addableItemTypes = [
  'paragraph',
  'text_input',
  'text_area',
  'checkbox',
  'date',
  'telephone',
  'email',
  'radio',
  'select',
  'list',
] as const;
export type AddableItemType = (typeof addableItemTypes)[number];

// Items without an input, which get no infosys_id
export const textItemTypes: readonly string[] = ['paragraph', 'list'];

// Items with "Påkrævet" and "Deaktiveret" (SignupAdminRender.item)
export const tickItemTypes: readonly string[] = ['text_input', 'telephone', 'checkbox', 'date', 'email', 'radio'];

// Items with options. The previous system's editor meant to offer "Tilføj Valgmulighed" for both, but a typo ('tiem:select') left
// select out; fixed (agreed 2026-12-05).
export const optionItemTypes: readonly string[] = ['radio', 'select'];

export interface EditorOption {
  uid: string;
  value: string;
  text: SignupTexts;
  advanced: JsonObject;
}

export interface EditorItem {
  uid: string;
  type: string;
  text: SignupTexts;
  fieldKey: string | null;
  required: boolean;
  disabled: boolean;
  options: EditorOption[] | null;
  advanced: JsonObject;
}

export interface EditorSection {
  uid: string;
  headline: SignupTexts | null;
  module: string | null;
  items: EditorItem[] | null;
  advanced: JsonObject;
}

export interface EditorPage {
  uid: typeof pageUid;
  slug: SignupTexts;
  title: SignupTexts;
  order: number;
  sections: EditorSection[];
  advanced: JsonObject;
}

export type EditorNode = EditorPage | EditorSection | EditorItem | EditorOption;

export const pageUid = 'page';

// Stored signup definitions and the signup API use this JSON key.
export const signupFieldKeyProperty = 'infosys_id';

// The keys each level edits directly; the rest is "Avanceret"
export const reservedKeys = {
  page: ['slug', 'title', 'order', 'sections'],
  section: ['headline', 'module', 'items'],
  item: ['type', 'text', signupFieldKeyProperty, 'required', 'disabled', 'options'],
  option: ['value', 'text'],
} as const;

export type NodeLevel = keyof typeof reservedKeys;

// The texts an element has, as the previous system's editor shows them
export type TextField =
  | 'slug.en'
  | 'slug.da'
  | 'title.en'
  | 'title.da'
  | 'headline.en'
  | 'headline.da'
  | 'module'
  | 'text.en'
  | 'text.da'
  | 'fieldKey'
  | 'value';

let lastUid = 0;
const newUid = () => `n${++lastUid}`;

const texts = (value: JsonValue | undefined): SignupTexts => {
  const object = (value ?? {}) as Partial<SignupTexts>;
  return { en: object.en ?? '', da: object.da ?? '' };
};

const text = (value: JsonValue | undefined): string | null =>
  typeof value === 'string' || typeof value === 'number' || typeof value === 'boolean' ? String(value) : null;

// "true" as text counts too: that is how the previous system's editor saved the ticks
const flag = (value: JsonValue | undefined): boolean => value === true || value === 'true';

export function fromDocument(document: JsonObject): EditorPage {
  const { slug, title, order, sections, ...advanced } = document;
  return {
    uid: pageUid,
    slug: texts(slug),
    title: texts(title),
    order: typeof order === 'number' ? order : 0,
    sections: ((sections ?? []) as JsonObject[]).map(sectionFromDocument),
    advanced,
  };
}

function sectionFromDocument(document: JsonObject): EditorSection {
  const { headline, module, items, ...advanced } = document;
  return {
    uid: newUid(),
    headline: headline ? texts(headline) : null,
    module: text(module),
    items: items ? (items as JsonObject[]).map(itemFromDocument) : null,
    advanced,
  };
}

function itemFromDocument(document: JsonObject): EditorItem {
  const {
    type,
    text: itemText,
    [signupFieldKeyProperty]: storedFieldKey,
    required,
    disabled,
    options,
    ...advanced
  } = document;
  return {
    uid: newUid(),
    type: typeof type === 'string' ? type : '',
    text: texts(itemText),
    fieldKey: text(storedFieldKey),
    required: flag(required),
    disabled: flag(disabled),
    options: options ? (options as JsonObject[]).map(optionFromDocument) : null,
    advanced,
  };
}

function optionFromDocument(document: JsonObject): EditorOption {
  const { value, text: optionText, ...advanced } = document;
  return { uid: newUid(), value: text(value) ?? '', text: texts(optionText), advanced };
}

export function toDocument(page: EditorPage): JsonObject {
  return {
    slug: { ...page.slug },
    title: { ...page.title },
    order: page.order,
    sections: page.sections.map(sectionToDocument),
    ...page.advanced,
  };
}

function sectionToDocument(section: EditorSection): JsonObject {
  return {
    ...(section.headline ? { headline: { ...section.headline } } : {}),
    ...(section.module !== null ? { module: section.module } : {}),
    ...(section.items ? { items: section.items.map(itemToDocument) } : {}),
    ...section.advanced,
  };
}

// Påkrævet/Deaktiveret are stored as true, and left out when off as the previous system did
function itemToDocument(item: EditorItem): JsonObject {
  return {
    type: item.type,
    text: { ...item.text },
    ...(item.fieldKey !== null ? { [signupFieldKeyProperty]: item.fieldKey } : {}),
    ...(item.required ? { required: true } : {}),
    ...(item.disabled ? { disabled: true } : {}),
    ...(item.options ? { options: item.options.map(optionToDocument) } : {}),
    ...item.advanced,
  };
}

function optionToDocument(option: EditorOption): JsonObject {
  return { value: option.value, text: { ...option.text }, ...option.advanced };
}

export function levelOf(node: EditorNode): NodeLevel {
  if ('sections' in node) return 'page';
  if ('module' in node) return 'section';
  if ('type' in node) return 'item';
  return 'option';
}

// The selected element and the elements around it, as the previous system's context menu looked them up (closest fieldset)
export interface SelectionContext {
  section: EditorSection | null;
  item: EditorItem | null;
  option: EditorOption | null;
}

export function selectionContext(page: EditorPage, uid: string | null): SelectionContext {
  for (const section of page.sections) {
    if (section.uid === uid) return { section, item: null, option: null };
    for (const item of section.items ?? []) {
      if (item.uid === uid) return { section, item, option: null };
      const option = item.options?.find(candidate => candidate.uid === uid);
      if (option) return { section, item, option };
    }
  }
  return { section: null, item: null, option: null };
}

export function findNode(page: EditorPage, uid: string): EditorNode | null {
  if (uid === pageUid) return page;
  const context = selectionContext(page, uid);
  return context.option ?? context.item ?? context.section;
}

// The node with this uid, changed
export function updateNode(page: EditorPage, uid: string, change: (node: EditorNode) => EditorNode): EditorPage {
  if (uid === pageUid) return change(page) as EditorPage;
  return {
    ...page,
    sections: page.sections.map(section => {
      if (section.uid === uid) return change(section) as EditorSection;
      if (!section.items) return section;
      return {
        ...section,
        items: section.items.map(item => {
          if (item.uid === uid) return change(item) as EditorItem;
          if (!item.options) return item;
          return {
            ...item,
            options: item.options.map(option => (option.uid === uid ? (change(option) as EditorOption) : option)),
          };
        }),
      };
    }),
  };
}

export function fieldText(node: EditorNode, field: TextField): string {
  const [name, lang] = field.split('.') as [string, Lang | undefined];
  const value = (node as unknown as Record<string, unknown>)[name];
  if (lang) return (value as SignupTexts | null)?.[lang] ?? '';
  return (value as string | null) ?? '';
}

export function withText(page: EditorPage, uid: string, field: TextField, value: string): EditorPage {
  const [key, lang] = field.split('.') as [string, Lang | undefined];
  return updateNode(page, uid, node => {
    const current = (node as unknown as Record<string, unknown>)[key];
    const next = lang ? { ...(current as SignupTexts), [lang]: value } : value;
    return { ...node, [key]: next };
  });
}

export function withFlag(page: EditorPage, uid: string, name: 'required' | 'disabled', on: boolean): EditorPage {
  return updateNode(page, uid, node => ({ ...node, [name]: on }));
}

export function withAdvanced(page: EditorPage, uid: string, advanced: JsonObject): EditorPage {
  return updateNode(page, uid, node => ({ ...node, advanced }));
}

// "Avanceret" as the editor shows it: nothing when there is nothing
export function advancedText(advanced: JsonObject): string {
  return Object.keys(advanced).length ? JSON.stringify(advanced, null, 2) : '';
}

export type AdvancedResult = { advanced: JsonObject } | { error: 'invalidJson' | 'notAnObject' } | { reserved: string };

// The JSON typed into "Avanceret": an object, without the keys the editor edits directly. The server checks the rest.
export function parseAdvanced(text: string, level: NodeLevel): AdvancedResult {
  if (text.trim() === '') return { advanced: {} };
  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch {
    return { error: 'invalidJson' };
  }
  if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) return { error: 'notAnObject' };
  const reserved = Object.keys(parsed).find(key => (reservedKeys[level] as readonly string[]).includes(key));
  return reserved ? { reserved } : { advanced: parsed as JsonObject };
}

// ---- Adding, moving and deleting ----

// The previous system's defaults for new elements (SignupPageControls.add_section, insert_item, add_option)
const catalogueModulesByPage = {
  activity: 'activities',
  food: 'food',
  wear: 'wear',
  together: 'hero',
} as const;

export type CatalogueModule = (typeof catalogueModulesByPage)[keyof typeof catalogueModulesByPage];

export function catalogueModuleForPage(key: string | null): CatalogueModule | null {
  return key && Object.hasOwn(catalogueModulesByPage, key)
    ? catalogueModulesByPage[key as keyof typeof catalogueModulesByPage]
    : null;
}

export function newCatalogueSection(module: CatalogueModule): EditorSection {
  // The actual catalogue fills this section at runtime. Do not copy its options or add placeholder text.
  if (module === 'hero') {
    // The existing Fælles Fastaval module is opt-in. Preserve the seed's conditional section and bilingual headline.
    return {
      uid: newUid(),
      headline: { da: 'Heltestyrken', en: 'The Hero Force' },
      module,
      items: null,
      advanced: {
        display_logic: [
          { type: 'default', status: 'hidden' },
          { type: 'checkbox', status: 'normal', input: 'together:hero' },
        ],
      },
    };
  }
  return { uid: newUid(), headline: null, module, items: null, advanced: {} };
}

export function newSection(): EditorSection {
  return {
    uid: newUid(),
    headline: { en: 'New Section', da: 'Ny Sektion' },
    module: null,
    items: null,
    advanced: {},
  };
}

export function newItem(type: AddableItemType): EditorItem {
  return {
    uid: newUid(),
    type,
    text: { en: 'New Item', da: 'Nyt Element' },
    fieldKey: textItemTypes.includes(type) ? null : 'unknown',
    required: false,
    disabled: false,
    options: null,
    advanced: {},
  };
}

export function newOption(): EditorOption {
  return { uid: newUid(), value: 'unknown', text: { en: 'New Option', da: 'Ny Mulighed' }, advanced: {} };
}

const insertAt = <T>(list: readonly T[], index: number, entry: T): T[] => [
  ...list.slice(0, index),
  entry,
  ...list.slice(index),
];

// A new section goes after the selected one, or last
export function insertSection(page: EditorPage, afterUid: string | null, section: EditorSection): EditorPage {
  const index = page.sections.findIndex(candidate => candidate.uid === afterUid);
  return { ...page, sections: insertAt(page.sections, index < 0 ? page.sections.length : index + 1, section) };
}

// A new item goes after the selected item, or first in the selected section
export function insertItem(
  page: EditorPage,
  sectionUid: string,
  afterUid: string | null,
  item: EditorItem,
): EditorPage {
  return updateNode(page, sectionUid, node => {
    const items = (node as EditorSection).items ?? [];
    const index = items.findIndex(candidate => candidate.uid === afterUid);
    return { ...node, items: insertAt(items, index + 1, item) };
  });
}

// Drag works within the same section: changing a question's section would change section rules.
export function placeQuestion(
  page: EditorPage,
  sectionUid: string,
  item: EditorItem,
  insertionIndex: number,
): EditorPage {
  return updateNode(page, sectionUid, node => {
    const section = node as EditorSection;
    const items = section.items ?? [];
    const others = items.filter(candidate => candidate.uid !== item.uid);
    return { ...section, items: insertAt(others, Math.max(0, Math.min(insertionIndex, others.length)), item) };
  });
}

// Keep every other rule, including display_logic, maxlength and required_if.
export function withDigitsOnly(page: EditorPage, uid: string, enabled: boolean): EditorPage {
  return updateNode(page, uid, node => {
    const item = node as EditorItem;
    if (item.type !== 'text_input') return node;
    const advanced = { ...item.advanced };
    if (enabled) advanced['digits_only'] = true;
    else delete advanced['digits_only'];
    return { ...item, advanced };
  });
}

// A new option goes after the selected option, or last
export function insertOption(
  page: EditorPage,
  itemUid: string,
  afterUid: string | null,
  option: EditorOption,
): EditorPage {
  return updateNode(page, itemUid, node => {
    const options = (node as EditorItem).options ?? [];
    const index = options.findIndex(candidate => candidate.uid === afterUid);
    return { ...node, options: insertAt(options, index < 0 ? options.length : index + 1, option) };
  });
}

// The list the element is in, changed (sections, a section's items or an item's options)
function editOwnList(page: EditorPage, uid: string, edit: <T>(list: T[], index: number) => T[]): EditorPage {
  const sectionIndex = page.sections.findIndex(section => section.uid === uid);
  if (sectionIndex >= 0) return { ...page, sections: edit(page.sections, sectionIndex) };
  const context = selectionContext(page, uid);
  if (context.option && context.item) {
    const options = context.item.options ?? [];
    return updateNode(page, context.item.uid, node => ({
      ...(node as EditorItem),
      options: edit(options, options.indexOf(context.option as EditorOption)),
    }));
  }
  if (context.item && context.section) {
    const items = context.section.items ?? [];
    return updateNode(page, context.section.uid, node => ({
      ...(node as EditorSection),
      items: edit(items, items.indexOf(context.item as EditorItem)),
    }));
  }
  return page;
}

export function removeNode(page: EditorPage, uid: string): EditorPage {
  return editOwnList(page, uid, (list, index) => list.filter((_, position) => position !== index));
}

// Up (-1) or down (1) within its own list; nothing at the ends
export function moveNode(page: EditorPage, uid: string, direction: -1 | 1): EditorPage {
  return editOwnList(page, uid, (list, index) => {
    const target = index + direction;
    if (target < 0 || target >= list.length) return list;
    const moved = [...list];
    [moved[index], moved[target]] = [moved[target], moved[index]];
    return moved;
  });
}

export function canMove(page: EditorPage, uid: string, direction: -1 | 1): boolean {
  const context = selectionContext(page, uid);
  const list: readonly { uid: string }[] | null = context.option
    ? (context.item?.options ?? null)
    : context.item
      ? (context.section?.items ?? null)
      : context.section
        ? page.sections
        : null;
  if (!list) return false;
  const target = list.findIndex(entry => entry.uid === uid) + direction;
  return target >= 0 && target < list.length;
}
