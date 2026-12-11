import { CdkDrag, CdkDragDrop, CdkDragHandle, CdkDropList } from '@angular/cdk/drag-drop';
import { CdkMenu, CdkMenuItem } from '@angular/cdk/menu';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import {
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { NzCheckboxModule } from 'ng-zorro-antd/checkbox';
import { NzSelectModule } from 'ng-zorro-antd/select';
import { Button, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { SignupFormPage, SignupFormPageSummary, SignupTexts, UpdateSignupFormPage } from '@shared/types';
import {
  AddableItemType,
  EditorItem,
  EditorNode,
  EditorPage,
  EditorSection,
  Lang,
  TextField,
  addableItemTypes,
  advancedText,
  canMove,
  fieldText,
  findNode,
  fromDocument,
  insertItem,
  insertOption,
  insertSection,
  languages,
  levelOf,
  moveNode,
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
type LanguageFilter = 'both' | Lang;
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

// The text field that had focus last, for the B button (Infosys: SignupAdminTools.bold_click)
interface FocusedField {
  uid: string;
  field: EditableField;
  element: HTMLInputElement | HTMLTextAreaElement;
}

/**
 * Infosys's "Tilpas sider" (Tilmelding → Tilpas sider, signup_admin_controller signupPages): the signup's pages with
 * their sections, items and options. As in Infosys every text has its own "Gem" (Enter, Ctrl+Enter or Ctrl+S; Esc
 * undoes) and the ticks save at once. New: moving and deleting elements, and "Avanceret" with the element's other keys
 * as JSON (agreed 2026-12-05). Infosys added elements from a context menu on the selected element; here every element
 * has its own Tilføj, Flyt op, Flyt ned and Slet under its texts, so nothing needs scrolling to a toolbar (asked for
 * 2026-12-06). Each change saves the whole page, and a page someone else has saved in the meantime is refused.
 */
@Component({
  selector: 'app-signup-pages',
  imports: [
    Button,
    CdkDrag,
    CdkDragHandle,
    CdkDropList,
    CdkMenu,
    CdkMenuItem,
    FormsModule,
    Input,
    NgTemplateOutlet,
    NzCheckboxModule,
    NzSelectModule,
    TranslatePipe,
  ],
  templateUrl: './signup-pages.html',
  styleUrl: './signup-pages.scss',
})
export class SignupPagesComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly translation = inject(TranslationService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly url = '/api/management/signup-form/pages';
  private focus: FocusedField | null = null;

  public readonly itemTypes = addableItemTypes;
  public readonly paletteType = signal<AddableItemType>('text_input');
  public readonly questionDropLists = computed(
    () => this.current()?.page.sections.map(section => this.questionDropListId(section.uid)) ?? [],
  );
  public readonly pages = signal<SignupFormPageSummary[]>([]);
  public readonly currentKey = signal<string | null>(null);
  // The pages opened so far, kept like Infosys kept every page in the browser, so unsaved texts survive a page switch
  public readonly loaded = signal<Record<string, LoadedPage>>({});
  public readonly current = computed(() => {
    const key = this.currentKey();
    return key ? (this.loaded()[key] ?? null) : null;
  });
  // Unsaved texts by page, element and field
  public readonly drafts = signal<Record<string, string>>({});
  public readonly advancedErrors = signal<Record<string, string>>({});
  public readonly language = signal<LanguageFilter>('both');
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
    return language === 'both' ? languages : [language];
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
    this.http.get<SignupFormPageSummary[]>(this.url).subscribe({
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
    this.http.post<SignupFormPage>(this.url, this.newPage()).subscribe({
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
    this.http
      .put<SignupFormPageSummary[]>('/api/management/signup-form/page-order', {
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
    const lang = this.language() === 'en' ? 'en' : 'da';
    return page.title?.[lang] || page.slug?.[lang] || page.key;
  }

  private structureFailure(error: HttpErrorResponse): string {
    return error.status === 403 ? 'signupPages.forbidden' : 'signupPages.communicationError';
  }

  public loadPage(key: string): void {
    if (this.loaded()[key]) return;
    this.loadError.set(null);
    this.http.get<SignupFormPage>(`${this.url}/${encodeURIComponent(key)}`).subscribe({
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

  public showsLanguage(lang: Lang): boolean {
    return this.language() === 'both' || this.language() === lang;
  }

  public hasTicks(item: EditorItem): boolean {
    return tickItemTypes.includes(item.type);
  }

  // Infosys shows "Kan være påkrævet" instead of the tick when a rule decides it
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

  public focused(node: EditorNode, field: EditableField, event: FocusEvent): void {
    this.focus = { uid: node.uid, field, element: event.target as HTMLInputElement | HTMLTextAreaElement };
  }

  // Enter saves a one-line text, Ctrl+Enter and Ctrl+S any text, and Esc undoes the change (Infosys: initEditables)
  public keydown(event: KeyboardEvent, node: EditorNode, field: EditableField, multiline: boolean): void {
    const ctrl = event.ctrlKey || event.metaKey;
    if ((event.key === 'Enter' && (ctrl || !multiline)) || (event.key === 's' && ctrl)) {
      event.preventDefault();
      this.updateText(node.uid, field);
    } else if (event.key === 'Escape') {
      this.dropDraft(this.draftKey(node.uid, field));
      this.clearAdvancedError(node.uid);
      (event.target as HTMLElement).blur();
    }
  }

  // Ctrl+B anywhere on the page, as in Infosys
  @HostListener('document:keydown', ['$event'])
  public shortcut(event: KeyboardEvent): void {
    if (event.key === 'b' && (event.ctrlKey || event.metaKey)) {
      event.preventDefault();
      this.bold();
    }
  }

  // Wraps the selected text of the focused field in [b]…[/b]
  public bold(): void {
    const focus = this.focus;
    const current = this.current();
    if (!focus || !current || document.activeElement !== focus.element) return;
    const node = findNode(current.page, focus.uid);
    if (!node) return;
    const element = focus.element;
    const start = element.selectionStart ?? element.value.length;
    const end = element.selectionEnd ?? start;
    const value = `${element.value.slice(0, start)}[b]${element.value.slice(start, end)}[/b]${element.value.slice(end)}`;
    element.value = value;
    element.setSelectionRange(start + 3, end + 3);
    this.setDraft(node, focus.field, value);
  }

  // "Gem": the text is trimmed as Infosys's server did; "Avanceret" must be a JSON object without the edited keys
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
      this.dropDraft(draftKey);
      this.clearAdvancedError(uid);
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

  // An element's "Tilføj" offers what Infosys's context menu offered with that element selected (need: 'page',
  // 'section', 'item:radio'), and puts the new element where Infosys did: a section after the element's section (last
  // from the page), an item first in the section or after the element's item, an option last or after the option.

  public canAddOption(fromUid: string): boolean {
    const current = this.current();
    const item = current ? selectionContext(current.page, fromUid).item : null;
    return !!item && optionItemTypes.includes(item.type);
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
    this.commitCurrent(removeNode(current.page, uid));
  }

  // A new element is scrolled into view with its first text field focused
  private reveal(uid: string): void {
    this.afterRender(() => {
      const element = this.elementOf(uid);
      if (!element) return;
      element.scrollIntoView({ block: 'nearest' });
      element.querySelector<HTMLElement>('.field input, .field textarea')?.focus({ preventScroll: true });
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
    this.http.put<SignupFormPage>(`${this.url}/${encodeURIComponent(key)}`, values).subscribe({
      next: response => {
        this.setPage(key, page, response.revision);
        this.pages.update(pages =>
          pages.map(summary =>
            summary.key === key
              ? { ...summary, slug: { ...page.slug }, title: { ...page.title }, revision: response.revision }
              : summary,
          ),
        );
        this.busy.set(false);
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
