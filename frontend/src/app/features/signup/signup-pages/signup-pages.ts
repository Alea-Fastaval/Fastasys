import { SignupAdminApi } from '../signup-admin-api';
import { Checkbox } from '../../../shared/components/checkbox/checkbox';
import { ButtonControl } from '../../../shared/components/button/button-control';
import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList } from '@angular/cdk/drag-drop';
import { CdkMenu, CdkMenuItem } from '@angular/cdk/menu';
import { HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Button, Input, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { SignupFormPageSummary, SignupTexts, UpdateSignupFormPage } from '@shared/types';
import {
  AddableItemType,
  CatalogueModule,
  EditorItem,
  EditorNode,
  EditorPage,
  EditorSection,
  EditorOption,
  Lang,
  TextField,
  addableItemTypes,
  advancedText,
  canMove,
  catalogueModuleForPage,
  fieldText,
  findNode,
  fromDocument,
  insertItem,
  insertOption,
  insertSection,
  languages,
  levelOf,
  moveNode,
  newCatalogueSection,
  newItem,
  newOption,
  newSection,
  optionItemTypes,
  parseAdvanced,
  placeQuestion,
  removeNode,
  selectionContext,
  tickItemTypes,
  toDocument,
  withAdvanced,
  withDigitsOnly,
  withFlag,
  withText,
} from './signup-page-editing';

export type EditableField = TextField | 'advanced';
type LanguageView = 'both' | Lang;
type LocalizedProperty = 'slug' | 'title' | 'headline' | 'text';
interface MissingTranslation {
  node: EditorNode;
  property: LocalizedProperty;
  language: Lang;
  sourceLanguage: Lang;
  source: string;
}
type QuestionDrag = { type: AddableItemType } | { uid: string };
type LoadError = 'loadFailed' | 'forbidden' | 'unknownPage';
interface NewPage {
  key: string;
  slug: SignupTexts;
  title: SignupTexts;
}
const blankPage = (): NewPage => ({ key: '', slug: { da: '', en: '' }, title: { da: '', en: '' } });

const without = <T>(record: Record<string, T>, key: string): Record<string, T> =>
  Object.fromEntries(Object.entries(record).filter(([entry]) => entry !== key));

interface LoadedPage {
  page: EditorPage;
  revision: number;
}

/**
 * Signup editor. The language and layout controls never modify the saved page.
 * Field edits and keyboard/drag actions retain existing signup document format and
 * its revision check; a stale editor cannot replace somebody else's work.
 */
@Component({
  selector: 'app-signup-pages',
  imports: [
    Checkbox,
    ButtonControl,
    Select,
    SelectChoice,
    Button,
    CdkDrag,
    CdkDragHandle,
    CdkDropList,
    CdkMenu,
    CdkMenuItem,
    FormsModule,
    Input,
    NgTemplateOutlet,

    RouterLink,
    TranslatePipe,
  ],
  templateUrl: './signup-pages.html',
  styleUrl: './signup-pages.scss',
})
export class SignupPagesComponent implements OnInit {
  private readonly api = inject(SignupAdminApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly translation = inject(TranslationService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  public readonly itemTypes = addableItemTypes;
  public readonly paletteType = signal<AddableItemType>('text_input');
  public readonly questionDropLists = computed(
    () => this.current()?.page.sections.map(section => this.questionDropListId(section.uid)) ?? [],
  );
  public readonly pages = signal<SignupFormPageSummary[]>([]);
  public readonly currentKey = signal<string | null>(null);
  // The pages opened so far, kept like the previous system kept every page in the browser, so unsaved texts survive a page switch
  public readonly loaded = signal<Record<string, LoadedPage>>({});
  public readonly current = computed(() => {
    const key = this.currentKey();
    return key ? (this.loaded()[key] ?? null) : null;
  });
  // Unsaved texts by page, element and field
  public readonly drafts = signal<Record<string, string>>({});
  public readonly advancedErrors = signal<Record<string, string>>({});
  public readonly language = signal<LanguageView>('da');
  public readonly editorLanguages: readonly Lang[] = ['da', 'en'];
  public readonly lastSavedPage = signal<string | null>(null);
  public readonly catalogueModule = computed(() => catalogueModuleForPage(this.currentKey()));
  public readonly catalogueModuleElsewhere = computed(() => {
    const module = this.catalogueModule();
    return !!module && this.pages().some(page => page.key !== this.currentKey() && page.modules?.includes(module));
  });
  public readonly hasCatalogueModule = computed(() => {
    const module = this.catalogueModule();
    return !!module && this.current()?.page.sections.some(section => section.module === module);
  });
  public readonly draftCount = computed(() => {
    const key = this.currentKey();
    return key ? Object.keys(this.drafts()).filter(field => field.startsWith(key + '|')).length : 0;
  });
  public readonly currentPosition = computed(() => this.pages().findIndex(page => page.key === this.currentKey()) + 1);
  public readonly missingTranslations = computed(() => {
    const page = this.current()?.page;
    return page ? this.findMissing(page, true) : [];
  });
  public readonly loading = signal(false);
  public readonly busy = signal(false);
  public readonly loadError = signal<LoadError | null>(null);
  public readonly saveError = signal<string | null>(null);
  public readonly conflict = signal(false);
  public readonly creationOpen = signal(false);
  public readonly newPage = signal<NewPage>(blankPage());
  public readonly pendingOrder = signal<SignupFormPageSummary[] | null>(null);
  public readonly structureError = signal<string | null>(null);
  public readonly structureStatus = signal<string | null>(null);
  public readonly canCreate = computed(() => {
    const { key, title, slug } = this.newPage();
    return /^[a-z][a-z0-9-]{0,31}$/.test(key) && [title.da, title.en, slug.da, slug.en].every(text => !!text.trim());
  });
  public readonly orderChanged = computed(
    () => this.pendingOrder()?.some((entry, index) => entry.key !== this.pages()[index]?.key) ?? false,
  );
  public readonly structureFields: readonly ('title' | 'slug')[] = ['title', 'slug'];
  public readonly structureLanguages = languages;

  public readonly shownLanguages = computed(() => {
    const language = this.language();
    return language === 'both' ? this.editorLanguages : [language];
  });

  public ngOnInit(): void {
    this.loadList();
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(params => {
      const key = params.get('key');
      this.currentKey.set(key);
      this.saveError.set(null);
      this.conflict.set(false);
      if (key) this.loadPage(key);
    });
  }

  public loadList(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.api.pages().subscribe({
      next: pages => {
        this.pages.set(pages);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.loadError.set(error.status === 403 ? 'forbidden' : 'loadFailed');
        this.loading.set(false);
      },
    });
  }

  public openCreate(): void {
    this.pendingOrder.set(null);
    this.structureError.set(null);
    this.structureStatus.set(null);
    this.creationOpen.set(true);
    this.afterRender(() => this.host.nativeElement.querySelector<HTMLElement>('#new-signup-page-key')?.focus());
  }

  public closeStructure(): void {
    const wasCreating = this.creationOpen();
    this.creationOpen.set(false);
    this.pendingOrder.set(null);
    this.structureError.set(null);
    this.newPage.set(blankPage());
    this.afterRender(() =>
      this.host.nativeElement
        .querySelector<HTMLElement>((wasCreating ? '.create-page' : '.edit-page-order') + ' button')
        ?.focus(),
    );
  }

  public setNewKey(event: Event): void {
    this.newPage.update(page => ({ ...page, key: (event.target as HTMLInputElement).value }));
  }

  public setNewText(field: 'title' | 'slug', language: Lang, event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.newPage.update(page => ({ ...page, [field]: { ...page[field], [language]: value } }));
  }

  public createPage(): void {
    if (this.busy() || !this.canCreate()) return;
    this.busy.set(true);
    this.structureError.set(null);
    this.structureStatus.set(null);
    this.api.createPage(this.newPage()).subscribe({
      next: result => {
        const page = fromDocument(result.definition);
        this.setPage(result.key, page, result.revision);
        this.pages.update(pages => [
          ...pages,
          { key: result.key, order: page.order, title: page.title, slug: page.slug, revision: result.revision },
        ]);
        this.busy.set(false);
        this.closeStructure();
        this.structureStatus.set('signupPages.pageCreated');
        void this.router.navigate(['/management/signup-pages', result.key]);
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.structureError.set(error.status === 409 ? 'signupPages.keyExists' : this.structureFailure(error));
      },
    });
  }

  public openOrder(): void {
    this.creationOpen.set(false);
    this.structureError.set(null);
    this.structureStatus.set(null);
    this.pendingOrder.set([...this.pages()]);
  }

  public movePage(index: number, direction: -1 | 1): void {
    const order = this.pendingOrder();
    if (!order || this.busy() || index + direction < 0 || index + direction >= order.length) return;
    const updated = [...order];
    const moved = updated[index];
    [updated[index], updated[index + direction]] = [updated[index + direction], moved];
    this.pendingOrder.set(updated);
    this.afterRender(() => {
      const row = this.host.nativeElement.querySelectorAll<HTMLElement>('.page-order-row')[index + direction];
      const preferred = (direction < 0 ? '.page-up' : '.page-down') + ' button:not([disabled])';
      (
        row?.querySelector<HTMLElement>(preferred) ??
        row?.querySelector<HTMLElement>('.page-order-move button:not([disabled])')
      )?.focus();
    });
  }

  public saveOrder(): void {
    const order = this.pendingOrder();
    if (!order || !this.orderChanged() || this.busy()) return;
    this.busy.set(true);
    this.structureError.set(null);
    this.structureStatus.set(null);
    const revisions = new Map(order.map(entry => [entry.key, entry.revision]));
    this.api
      .reorderPages({
        pages: order.map(({ key, revision }) => ({ key, revision })),
      })
      .subscribe({
        next: pages => {
          this.loaded.update(cache => {
            const updated = { ...cache };
            for (const summary of pages) {
              const entry = updated[summary.key];
              // Only advance revisions for documents based on the submitted snapshot.
              if (entry && entry.revision === revisions.get(summary.key)) {
                updated[summary.key] = { revision: summary.revision, page: { ...entry.page, order: summary.order } };
              }
            }
            return updated;
          });
          this.pages.set(pages);
          this.busy.set(false);
          this.closeStructure();
          this.structureStatus.set('signupPages.orderSaved');
        },
        error: (error: HttpErrorResponse) => {
          this.busy.set(false);
          if (error.status === 409) {
            this.pendingOrder.set(null);
            this.structureError.set('signupPages.orderConflict');
            this.loadList();
          } else {
            this.structureError.set(this.structureFailure(error));
          }
        },
      });
  }

  public pageLabel(page: SignupFormPageSummary): string {
    return this.label(page.slug) || this.label(page.title) || page.key;
  }

  private structureFailure(error: HttpErrorResponse): string {
    return error.status === 403 ? 'signupPages.forbidden' : 'signupPages.communicationError';
  }

  public loadPage(key: string): void {
    if (this.loaded()[key]) return;
    this.loadError.set(null);
    this.api.page(key).subscribe({
      next: page => this.setPage(key, fromDocument(page.definition), page.revision),
      error: (error: HttpErrorResponse) => {
        this.loadError.set(error.status === 403 ? 'forbidden' : error.status === 404 ? 'unknownPage' : 'loadFailed');
      },
    });
  }

  // After a refused change: fetch the page as it is saved now. Unsaved texts on it are dropped.
  public reloadPage(): void {
    const key = this.currentKey();
    if (!key) return;
    this.loaded.update(loaded => without(loaded, key));
    this.drafts.update(drafts =>
      Object.fromEntries(Object.entries(drafts).filter(([draftKey]) => !draftKey.startsWith(`${key}|`))),
    );
    this.conflict.set(false);
    this.saveError.set(null);
    this.loadPage(key);
  }

  public pageTranslationCount(summary: SignupFormPageSummary): number | null {
    if (summary.key === this.currentKey() && this.current()) return this.missingTranslations().length;
    const cached = this.loaded()[summary.key];
    // Reports for pages that have been read include every item, not just titles.
    if (cached) return this.findMissing(cached.page, false).length;
    return null;
  }

  public sectionLabel(section: EditorSection): string {
    return this.label(section.headline) || section.module || this.translation.translate('signupPages.untitledSection');
  }

  public itemLabel(item: EditorItem): string {
    return this.label(item.text) || this.itemTypeLabel(item);
  }

  public itemTypeLabel(item: EditorItem): string {
    const key = 'signupPages.itemTypes.' + item.type;
    const value = this.translation.translate(key);
    return value === key ? item.type : value;
  }

  public optionLabel(option: EditorOption): string {
    return this.label(option.text) || option.value;
  }

  public savedPageLabel(page: EditorPage): string {
    return this.label(page.title) || this.label(page.slug) || (this.currentKey() ?? '');
  }

  public goToTranslation({ node, property, language }: MissingTranslation): void {
    this.language.set(language);
    this.afterRender(() => {
      const field = this.host.nativeElement.querySelector<HTMLElement>(
        '#' + this.fieldId(node.uid, `${property}.${language}`),
      );
      field?.scrollIntoView({ block: 'center' });
      field?.focus({ preventScroll: true });
    });
  }

  public translationMissing(node: EditorNode, name: LocalizedProperty, lang: Lang): boolean {
    return (
      !this.shownText(node, `${name}.${lang}`).trim() &&
      !!this.shownText(node, `${name}.${lang === 'da' ? 'en' : 'da'}`).trim()
    );
  }

  private label(value: SignupTexts | null): string {
    const locale = this.language() === 'en' ? 'en' : 'da';
    return value?.[locale]?.trim() || value?.[locale === 'da' ? 'en' : 'da']?.trim() || '';
  }

  private findMissing(page: EditorPage, includeDrafts: boolean): MissingTranslation[] {
    const values: MissingTranslation[] = [];
    const collect = (node: EditorNode, property: LocalizedProperty) => {
      const get = (lang: Lang) => {
        const field: EditableField = `${property}.${lang}`;
        return (includeDrafts ? this.shownText(node, field) : this.savedText(node, field)).trim();
      };
      for (const language of this.editorLanguages) {
        const sourceLanguage = language === 'da' ? 'en' : 'da';
        const source = get(sourceLanguage);
        if (!get(language) && source) values.push({ node, property, language, sourceLanguage, source });
      }
    };
    collect(page, 'title');
    collect(page, 'slug');
    for (const section of page.sections) {
      if (section.headline) collect(section, 'headline');
      for (const item of section.items ?? []) {
        collect(item, 'text');
        for (const option of item.options ?? []) collect(option, 'text');
      }
    }
    return values;
  }

  public hasTicks(item: EditorItem): boolean {
    return tickItemTypes.includes(item.type);
  }

  // The previous system shows "Kan være påkrævet" instead of the tick when a rule decides it
  public mayBeRequired(item: EditorItem): boolean {
    return item.advanced['required_if'] !== undefined;
  }

  public fieldId(uid: string, field: EditableField): string {
    return `signup-${uid}-${field.replace('.', '-')}`;
  }

  // ---- Texts ----

  public shownText(node: EditorNode, field: EditableField): string {
    return this.drafts()[this.draftKey(node.uid, field)] ?? this.savedText(node, field);
  }

  public isChanged(uid: string, field: EditableField): boolean {
    return this.draftKey(uid, field) in this.drafts();
  }

  public change(node: EditorNode, field: EditableField, event: Event): void {
    this.setDraft(node, field, (event.target as HTMLInputElement | HTMLTextAreaElement).value);
  }

  // Enter saves a one-line text, Ctrl+Enter and Ctrl+S any text, and Esc undoes the change (the previous system: initEditables)
  public keydown(event: KeyboardEvent, node: EditorNode, field: EditableField, multiline: boolean): void {
    const ctrl = event.ctrlKey || event.metaKey;
    if (multiline && field.startsWith('text.') && ctrl && event.key.toLowerCase() === 'b') {
      event.preventDefault();
      this.bold(node, field);
    } else if ((event.key === 'Enter' && (ctrl || !multiline)) || (event.key === 's' && ctrl)) {
      event.preventDefault();
      this.updateText(node.uid, field);
    } else if (event.key === 'Escape') {
      this.dropDraft(this.draftKey(node.uid, field));
      this.clearAdvancedError(node.uid);
      (event.target as HTMLElement).blur();
    }
  }

  // Legacy markup still renders on the participant form; no HTML is inserted.
  public bold(node: EditorNode, field: EditableField): void {
    if (!field.startsWith('text.')) return;
    const input = this.host.nativeElement.querySelector<HTMLTextAreaElement>('#' + this.fieldId(node.uid, field));
    if (!input) return;
    const start = input.selectionStart;
    const end = input.selectionEnd;
    input.focus({ preventScroll: true });
    if (start === end) return;
    const value = `${input.value.slice(0, start)}[b]${input.value.slice(start, end)}[/b]${input.value.slice(end)}`;
    input.value = value;
    input.setSelectionRange(start + 3, end + 3);
    this.setDraft(node, field, value);
  }

  // "Gem": the text is trimmed as the previous system's server did; "Avanceret" must be a JSON object without the edited keys
  public updateText(uid: string, field: EditableField): void {
    const key = this.currentKey();
    const current = this.current();
    const draftKey = this.draftKey(uid, field);
    const draft = this.drafts()[draftKey];
    if (!key || !current || draft === undefined || this.busy()) return;

    let page: EditorPage;
    if (field === 'advanced') {
      const node = findNode(current.page, uid);
      if (!node) return;
      const result = parseAdvanced(draft, levelOf(node));
      if (!('advanced' in result)) {
        const message =
          'reserved' in result
            ? this.translation.translate('signupPages.advancedErrors.reserved', { key: result.reserved })
            : this.translation.translate(`signupPages.advancedErrors.${result.error}`);
        this.advancedErrors.update(errors => ({ ...errors, [uid]: message }));
        return;
      }
      page = withAdvanced(current.page, uid, result.advanced);
    } else {
      page = withText(current.page, uid, field, draft.trim());
    }
    this.commit(key, page, () => {
      if (this.drafts()[draftKey] === draft) this.dropDraft(draftKey);
      this.clearAdvancedError(uid);
    });
  }

  public savePageDrafts(): void {
    const key = this.currentKey();
    const current = this.current();
    if (!key || !current || this.busy() || this.conflict()) return;

    const pending = Object.entries(this.drafts()).filter(([draftKey]) => draftKey.startsWith(key + '|'));
    let page = current.page;
    const submitted: [string, string][] = [];
    let invalid = false;
    for (const [draftKey, value] of pending) {
      const [, uid, field] = draftKey.split('|') as [string, string, EditableField];
      const node = findNode(page, uid);
      if (!node) continue;
      if (field === 'advanced') {
        const result = parseAdvanced(value, levelOf(node));
        if (!('advanced' in result)) {
          invalid = true;
          const message =
            'reserved' in result
              ? this.translation.translate('signupPages.advancedErrors.reserved', { key: result.reserved })
              : this.translation.translate(`signupPages.advancedErrors.${result.error}`);
          this.advancedErrors.update(errors => ({ ...errors, [uid]: message }));
          continue;
        }
        page = withAdvanced(page, uid, result.advanced);
      } else {
        page = withText(page, uid, field, value.trim());
      }
      submitted.push([draftKey, value]);
    }
    if (invalid) {
      this.saveError.set(this.translation.translate('signupPages.fixInvalidDraft'));
      return;
    }
    if (!submitted.length) return;
    this.commit(key, page, () => {
      const sent = new Map(submitted);
      this.drafts.update(drafts =>
        Object.fromEntries(Object.entries(drafts).filter(([draftKey, value]) => sent.get(draftKey) !== value)),
      );
    });
  }

  // ---- Ticks ----

  // Påkrævet/Deaktiveret save at once; the tick goes back if the page couldn't be saved
  public updateFlag(uid: string, name: 'required' | 'disabled', on: boolean): void {
    const key = this.currentKey();
    const current = this.current();
    if (!key || !current || this.busy()) return;
    const page = withFlag(current.page, uid, name, on);
    this.setPage(key, page, current.revision);
    this.commit(key, page, undefined, () => {
      const latest = this.loaded()[key];
      if (latest?.page === page) this.setPage(key, current.page, latest.revision);
    });
  }

  public updateDigitsOnly(item: EditorItem, on: boolean): void {
    const key = this.currentKey();
    const current = this.current();
    if (!key || !current || item.type !== 'text_input' || on === (item.advanced['digits_only'] === true) || this.busy())
      return;
    const page = withDigitsOnly(current.page, item.uid, on);
    this.setPage(key, page, current.revision);
    this.commit(key, page, undefined, () => {
      const latest = this.loaded()[key];
      if (latest?.page === page) this.setPage(key, current.page, latest.revision);
    });
  }

  public questionDropListId(sectionUid: string): string {
    return 'signup-question-list-' + sectionUid;
  }

  // The keyboard Add and Move controls use the same whole-page, revision-checked save.
  public dropQuestion(event: CdkDragDrop<EditorSection, EditorSection | null, QuestionDrag>): void {
    const current = this.current();
    if (!current || !event.isPointerOverContainer || this.busy()) return;
    const section = event.container.data;
    const data = event.item.data;
    if ('type' in data) {
      const added = newItem(data.type);
      this.commitCurrent(placeQuestion(current.page, section.uid, added, event.currentIndex), () =>
        this.reveal(added.uid),
      );
      return;
    }
    const question = section.items?.find(item => item.uid === data.uid);
    if (!question || event.previousContainer !== event.container || event.previousIndex === event.currentIndex) return;
    this.commitCurrent(placeQuestion(current.page, section.uid, question, event.currentIndex));
  }

  // ---- Adding, moving and deleting ----

  // An element's "Tilføj" offers what the previous system's context menu offered with that element selected (need: 'page',
  // 'section', 'item:radio'), and puts the new element where the previous system did: a section after the element's section (last
  // from the page), an item first in the section or after the element's item, an option last or after the option.

  public canAddOption(fromUid: string): boolean {
    const current = this.current();
    const item = current ? selectionContext(current.page, fromUid).item : null;
    return !!item && optionItemTypes.includes(item.type);
  }

  public catalogueModuleLabel(module: CatalogueModule): string {
    switch (module) {
      case 'activities':
        return this.translation.translate('nav.activities');
      case 'food':
        return this.translation.translate('nav.foodMenu');
      case 'wear':
        return this.translation.translate('signupPages.wearCatalogue');
      case 'hero':
        return this.translation.translate('nav.heroForceMenu');
    }
  }

  public addCatalogueModule(): void {
    const current = this.current();
    const module = this.catalogueModule();
    if (!current || !module || this.busy() || this.hasCatalogueModule() || this.catalogueModuleElsewhere()) return;
    const added = newCatalogueSection(module);
    this.commitCurrent(insertSection(current.page, null, added), () => this.reveal(added.uid));
  }

  public addSection(fromUid: string | null): void {
    const current = this.current();
    if (!current) return;
    const section = fromUid ? selectionContext(current.page, fromUid).section : null;
    const added = newSection();
    this.commitCurrent(insertSection(current.page, section?.uid ?? null, added), () => this.reveal(added.uid));
  }

  public addItem(fromUid: string, type: AddableItemType): void {
    const current = this.current();
    if (!current) return;
    const { section, item } = selectionContext(current.page, fromUid);
    if (!section) return;
    const added = newItem(type);
    this.commitCurrent(insertItem(current.page, section.uid, item?.uid ?? null, added), () => this.reveal(added.uid));
  }

  public addOption(fromUid: string): void {
    const current = this.current();
    if (!current || !this.canAddOption(fromUid)) return;
    const { item, option } = selectionContext(current.page, fromUid);
    if (!item) return;
    const added = newOption();
    this.commitCurrent(insertOption(current.page, item.uid, option?.uid ?? null, added), () => this.reveal(added.uid));
  }

  public canMove(uid: string, direction: -1 | 1): boolean {
    const current = this.current();
    return !!current && canMove(current.page, uid, direction);
  }

  // The page scrolls along with the moved element, so the button stays under the pointer for the next click
  public move(uid: string, direction: -1 | 1): void {
    const current = this.current();
    if (!current || !this.canMove(uid, direction)) return;
    const before = this.moveButton(uid, direction)?.getBoundingClientRect().top;
    this.commitCurrent(moveNode(current.page, uid, direction), () =>
      this.afterRender(() => {
        const button = this.moveButton(uid, direction);
        if (!button) return;
        const shift = before === undefined ? 0 : button.getBoundingClientRect().top - before;
        if (shift !== 0) window.scrollBy(0, shift);
        button.focus({ preventScroll: true });
      }),
    );
  }

  public remove(uid: string): void {
    const current = this.current();
    if (!current || this.busy()) return;
    if (!confirm(this.translation.translate('signupPages.confirmDelete'))) return;
    const key = this.currentKey();
    const updated = removeNode(current.page, uid);
    this.commitCurrent(updated, () =>
      this.drafts.update(drafts =>
        Object.fromEntries(
          Object.entries(drafts).filter(
            ([draftKey]) => !draftKey.startsWith(key + '|') || !!findNode(updated, draftKey.split('|')[1]),
          ),
        ),
      ),
    );
  }

  // A new element is scrolled into view with its first text field focused
  private reveal(uid: string): void {
    this.afterRender(() => {
      const element = this.elementOf(uid);
      if (!element) return;
      element.scrollIntoView({ block: 'nearest' });
      element
        .querySelector<HTMLElement>(
          ':scope > .localized-fields input, :scope > .localized-fields textarea, :scope > .field input, :scope > .field textarea',
        )
        ?.focus({ preventScroll: true });
    });
  }

  private elementOf(uid: string): HTMLElement | null {
    return this.host.nativeElement.querySelector<HTMLElement>(`[data-uid="${uid}"]`);
  }

  private moveButton(uid: string, direction: -1 | 1): HTMLButtonElement | null {
    const name = direction < 0 ? 'move-up' : 'move-down';
    return this.elementOf(uid)?.querySelector<HTMLButtonElement>(`:scope > .element-actions .${name} button`) ?? null;
  }

  private afterRender(action: () => void): void {
    afterNextRender(action, { injector: this.injector });
  }

  // ---- Saving ----

  private commitCurrent(page: EditorPage, saved?: () => void): void {
    const key = this.currentKey();
    if (key && !this.busy()) this.commit(key, page, saved);
  }

  // Saves the whole page from the revision it was loaded at (PUT); on success the editor shows the saved page
  private commit(key: string, page: EditorPage, saved?: () => void, failed?: () => void): void {
    const revision = this.loaded()[key]?.revision;
    if (revision === undefined) return;
    const values: UpdateSignupFormPage = { revision, definition: toDocument(page) };
    this.busy.set(true);
    this.saveError.set(null);
    this.api.updatePage(key, values).subscribe({
      next: response => {
        this.setPage(key, page, response.revision);
        this.pages.update(pages =>
          pages.map(summary =>
            summary.key === key
              ? {
                  ...summary,
                  slug: { ...page.slug },
                  title: { ...page.title },
                  revision: response.revision,
                  modules: page.sections.flatMap(section => (section.module ? [section.module] : [])),
                }
              : summary,
          ),
        );
        this.busy.set(false);
        this.lastSavedPage.set(key);
        saved?.();
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        failed?.();
        if (error.status === 409) {
          this.conflict.set(true);
        } else if (error.status === 400 && typeof error.error?.message === 'string') {
          this.saveError.set(
            this.translation.translate('signupPages.refused', { message: error.error.message as string }),
          );
        } else if (error.status === 403) {
          this.saveError.set(this.translation.translate('signupPages.forbidden'));
        } else {
          this.saveError.set(this.translation.translate('signupPages.communicationError'));
        }
      },
    });
  }

  private setPage(key: string, page: EditorPage, revision: number): void {
    this.loaded.update(loaded => ({ ...loaded, [key]: { page, revision } }));
  }

  private savedText(node: EditorNode, field: EditableField): string {
    return field === 'advanced' ? advancedText(node.advanced) : fieldText(node, field);
  }

  private draftKey(uid: string, field: EditableField): string {
    return `${this.currentKey()}|${uid}|${field}`;
  }

  // A text that is back to its saved value is no longer a change
  private setDraft(node: EditorNode, field: EditableField, value: string): void {
    const key = this.draftKey(node.uid, field);
    if (value === this.savedText(node, field)) {
      this.dropDraft(key);
    } else {
      this.drafts.update(drafts => ({ ...drafts, [key]: value }));
    }
    if (field === 'advanced') this.clearAdvancedError(node.uid);
  }

  private dropDraft(key: string): void {
    this.drafts.update(drafts => without(drafts, key));
  }

  private clearAdvancedError(uid: string): void {
    if (uid in this.advancedErrors()) this.advancedErrors.update(errors => without(errors, uid));
  }
}
