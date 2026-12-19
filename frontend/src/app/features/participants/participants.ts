import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { toObservable } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { catchError, of, switchMap } from 'rxjs';
import { Icon, Card, Input, Button, Checkbox, Select, Table, Drawer } from '@shared/components';
import {
  CriteriaSearchStep,
  GameOption,
  OrganizerArea,
  ParticipantCategory,
  ParticipantLodgingSearchOptions,
  ParticipantOptions,
  ParticipantRow,
  ParticipantSearchResult,
  ParticipantSearchStep,
  TicketTypeOption,
} from '@shared/types';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, QueryParamsService, TranslationService } from '@shared/services';
import { sortByDanish } from './participant-format';
import {
  EDITOR_COLUMNS,
  LIST_COLUMNS,
  ListColumn,
  SORT_DIRECTIONS,
  SORT_KEYS,
  cellText,
  DEFAULT_LIST_COLUMNS,
  LOOKUP_COLUMNS,
  columnsUsedBy,
  filterRows,
  parseSearch,
  hasRetiredGameCriterion,
  serializeSearch,
  sortRows,
  toApiSteps,
} from './participant-list';
import {
  activityOptionLabel,
  filterCounts,
  ParticipantSearchFormComponent,
} from './participant-search-form/participant-search-form';

// The previous system DataTables offers 10, 25, 50, 100 and All rows per page, 25 to start with; 0 is All here
export const PAGE_SIZES = [10, 25, 50, 100, 0] as const;

interface SearchRequest {
  steps: ParticipantSearchStep[];
  columns: ListColumn[];
}

// The previous system deltager/visalle ("Alle deltagere") and deltager/search_result ("Søgning"): the participants found by the
// searches, with id, name and the added columns. Explicit searches, columns and sorting
// are kept in the URL. The live lookup stays local so typed contact details are not shared in links.
@Component({
  selector: 'app-participants',
  imports: [
    Icon,
    FormsModule,
    RouterLink,
    Button,
    Checkbox,
    Select,
    Table,
    Card,
    Input,
    TranslatePipe,
    ParticipantSearchFormComponent,
    Drawer,
  ],
  providers: [QueryParamsService],
  templateUrl: './participants.html',
  styleUrl: './participants.scss',
})
export class ParticipantsComponent {
  private readonly http = inject(HttpClient);
  private readonly query = inject(QueryParamsService);
  private readonly injector = inject(Injector);
  private readonly searchTrigger = viewChild<ElementRef<HTMLSpanElement>>('advancedSearchTrigger');
  private readonly translation = inject(TranslationService);
  private readonly canEdit = inject(AuthService).hasPrivilege('participant_edit');
  // The previous system's "ID skabeloner" (Deltagere menu, Infonaut and Admin); the API asks for the right to edit participants
  public readonly mayEditIdCards = this.canEdit;

  public readonly steps = this.query.parsed('search', parseSearch);
  protected readonly retiredSearch = computed(() => hasRetiredGameCriterion(this.steps() ?? []));
  protected readonly initialSearch = computed(() => {
    const steps = this.steps();
    const step = steps?.[0];
    return !this.retiredSearch() && steps?.length === 1 && step && 'criteria' in step ? step : null;
  });
  protected readonly drawerBodyStyle = { padding: '0', overflow: 'hidden' };
  private readonly chosenColumns = this.query.listOf('columns', LIST_COLUMNS);
  public readonly sortKey = this.query.oneOf('sort', SORT_KEYS);
  public readonly sortDirection = this.query.oneOf('dir', SORT_DIRECTIONS);
  private readonly legacyFilter = this.query.text('filter');
  private readonly lookup = signal<string | null>(null);
  public readonly filter = computed(() => this.lookup() ?? this.legacyFilter() ?? '');
  private readonly showSearchParam = this.query.oneOf('showSearch', ['true']);

  public readonly pageSizeOptions = computed(() =>
    PAGE_SIZES.map(size => ({
      value: size,
      label: size === 0 ? this.translation.translate('participants.list.all') : String(size),
    })),
  );
  public readonly rows = signal<ParticipantRow[] | null>(null);
  public readonly failed = signal(false);
  public readonly pageSize = signal<number>(25);
  public readonly page = signal(0);
  public readonly showColumns = signal(false);
  public readonly columnFilter = signal('');
  public readonly showSearch = computed(() => this.showSearchParam() === 'true');
  public readonly categories = signal<ParticipantCategory[]>([]);
  protected readonly activities = signal<GameOption[] | null>(null);
  protected readonly appliedChips = computed(() => {
    if (this.retiredSearch()) return [];
    this.translation.translations();
    const lang = this.translation.currentLang();
    return (this.steps() ?? []).flatMap(step => {
      if ('quick' in step) return [];
      const criteria = step.criteria;
      const title = this.activities()?.find(activity => activity.id === criteria.activityId);
      const counts = filterCounts(criteria);
      const labels: string[] = [];
      if (criteria.activityId != null) {
        const name = title ? activityOptionLabel(title, lang) : '#' + criteria.activityId;
        labels.push(this.translation.translate('participants.search.activity') + ': ' + name);
      }
      if (counts.contact)
        labels.push(this.translation.translate('participants.search.groups.contact') + ' · ' + counts.contact);
      if (counts.role) labels.push(this.translation.translate('participants.search.groups.role') + ' · ' + counts.role);
      if (counts.practical)
        labels.push(this.translation.translate('participants.search.groups.practical') + ' · ' + counts.practical);
      return labels;
    });
  });
  private optionsLoadingOrLoaded = false;
  public readonly organizerAreas = signal<OrganizerArea[]>([]);
  public readonly ticketTypes = signal<TicketTypeOption[]>([]);
  public readonly lodging = signal<ParticipantLodgingSearchOptions | null>(null);

  // The columns the user may add, by their name as the previous system lists them (asort)
  public readonly availableColumns = computed(() => {
    this.translation.translations();
    return LIST_COLUMNS.filter(c => this.canEdit || !EDITOR_COLUMNS.includes(c))
      .map(c => ({ column: c, label: this.translation.translate(`participants.listColumns.${c}`) }))
      .sort((a, b) => (a.label < b.label ? -1 : a.label > b.label ? 1 : 0));
  });

  public readonly matchingColumns = computed(() => {
    const term = this.columnFilter().trim().toLocaleLowerCase();
    return this.availableColumns().filter(column => column.label.toLocaleLowerCase().includes(term));
  });

  public readonly columns = computed(() =>
    (this.chosenColumns() ?? DEFAULT_LIST_COLUMNS).filter(c => this.canEdit || !EDITOR_COLUMNS.includes(c)),
  );

  private readonly activeSort = computed(() => {
    const key = this.sortKey();
    return key === 'id' || key === 'name' || (key && this.columns().includes(key)) ? key : 'id';
  });

  // Only a change of the searches or the columns fetches the list again
  private readonly request = computed<SearchRequest | null>(
    () =>
      this.retiredSearch()
        ? null
        : { steps: this.steps() ?? [], columns: [...new Set([...LOOKUP_COLUMNS, ...this.columns()])].sort() },
    {
      equal: (a, b) => JSON.stringify(a) === JSON.stringify(b),
    },
  );

  // ja and nej in the user's language
  private readonly yesNo = computed(() => {
    this.translation.translations();
    return { yes: this.translation.translate('participants.yes'), no: this.translation.translate('participants.no') };
  });

  private readonly texts = computed(() => {
    const { yes, no } = this.yesNo();
    const columns = [...new Set([...LOOKUP_COLUMNS, ...this.columns()])];
    return (row: ParticipantRow) => columns.map(c => cellText(c, row.values[c], yes, no));
  });

  public readonly filtered = computed(() => filterRows(this.rows() ?? [], this.filter() ?? '', this.texts()));
  private readonly sorted = computed(() => sortRows(this.filtered(), this.activeSort(), this.activeDirection()));
  public readonly pageCount = computed(() =>
    this.pageSize() === 0 ? 1 : Math.max(1, Math.ceil(this.sorted().length / this.pageSize())),
  );
  public readonly visibleRows = computed(() => {
    const size = this.pageSize();
    if (size === 0) return this.sorted();
    const start = Math.min(this.page(), this.pageCount() - 1) * size;
    return this.sorted().slice(start, start + size);
  });
  private readonly activeDirection = computed(() =>
    this.activeSort() === this.sortKey() ? (this.sortDirection() ?? 'asc') : 'asc',
  );
  public readonly firstShown = computed(() =>
    this.visibleRows().length === 0 ? 0 : Math.min(this.page(), this.pageCount() - 1) * (this.pageSize() || 0) + 1,
  );
  public readonly lastShown = computed(() =>
    this.firstShown() === 0 ? 0 : this.firstShown() + this.visibleRows().length - 1,
  );

  // "Søgning: <term>" for a quick search, "Søgning" for the search box, null without a search
  public readonly searchLabel = computed(() => {
    const steps = this.steps();
    if (!steps || steps.length === 0) return null;
    const first = steps[0];
    return steps.length === 1 && 'quick' in first ? first.quick : '';
  });

  public readonly unknownQueryValues = computed(() =>
    this.query
      .unknownValues()
      .map(error => `${error.param}=${error.value}`)
      .join(', '),
  );

  constructor() {
    effect(() => {
      if (
        this.showSearch() ||
        (this.steps() ?? []).some(step => 'criteria' in step && step.criteria.activityId != null)
      ) {
        untracked(() => this.loadSearchOptions());
      }
    });

    // The drawer can close through apply, Escape, its close button, or URL state.
    // Restore the opener after its aria-expanded state and the drawer have been rendered.
    let wasOpen = false;
    effect(() => {
      const open = this.showSearch();
      if (wasOpen && !open) {
        afterNextRender(
          () => {
            if (!this.showSearch()) {
              this.searchTrigger()?.nativeElement.querySelector('button')?.focus({ preventScroll: true });
            }
          },
          { injector: this.injector },
        );
      }
      wasOpen = open;
    });

    toObservable(this.request)
      .pipe(
        switchMap(request => {
          this.rows.set(null);
          this.failed.set(false);
          if (request === null) return of(null);
          return this.http
            .post<ParticipantSearchResult>('/api/participants/search', {
              steps: toApiSteps(request.steps),
              columns: request.columns,
            })
            .pipe(
              catchError(err => {
                console.error('Failed to load participants:', err);
                this.failed.set(true);
                return of(null);
              }),
            );
        }),
      )
      .subscribe(result => {
        if (result) this.rows.set(result.rows);
      });

    // Like DataTables, the list goes back to the first page when its rows, filter or sorting change
    effect(() => {
      this.filtered();
      this.activeSort();
      this.activeDirection();
      untracked(() => this.page.set(0));
    });
  }

  public text(row: ParticipantRow, column: ListColumn): string {
    const { yes, no } = this.yesNo();
    return cellText(column, row.values[column], yes, no);
  }

  public columnLabel(column: ListColumn): string {
    return `participants.listColumns.${column}`;
  }

  public isShown(column: ListColumn): boolean {
    return this.columns().includes(column);
  }

  public toggleColumn(column: ListColumn): void {
    const columns = this.isShown(column) ? this.columns().filter(c => c !== column) : [...this.columns(), column];
    this.query.update({
      columns: columns.join(','),
      ...(this.sortKey() === column && !columns.includes(column) ? { sort: null, dir: null } : {}),
    });
  }

  // Restore the standard columns and clear any sort on a hidden column.
  public resetColumns(): void {
    this.showColumns.set(false);
    this.columnFilter.set('');
    const sort = this.activeSort();
    this.query.update({
      columns: null,
      ...(sort !== 'id' && sort !== 'name' && !DEFAULT_LIST_COLUMNS.includes(sort) ? { sort: null, dir: null } : {}),
    });
  }

  public resetSearch(): void {
    this.query.update({ search: null });
  }

  public closeSearch(): void {
    this.query.update({ showSearch: null });
  }

  public toggleSearch(): void {
    this.query.update({ showSearch: this.showSearch() ? null : 'true' });
  }

  private loadSearchOptions(): void {
    if (this.optionsLoadingOrLoaded) return;
    this.optionsLoadingOrLoaded = true;
    this.http.get<ParticipantOptions>('/api/participants/options').subscribe({
      next: options => {
        this.categories.set(options.categories);
        this.activities.set(options.activities?.length ? options.activities : null);
        this.organizerAreas.set(sortByDanish(options.organizerAreas, a => a.nameDanish));
        this.ticketTypes.set(options.ticketTypes);
        this.lodging.set(options.lodging ?? null);
      },
      error: err => {
        this.optionsLoadingOrLoaded = false;
        console.error('Failed to load participant options:', err);
      },
    });
  }

  // The previous system search box: a new search replaces the searches so far; the others are combined with their result. The
  // columns of the fields searched on are added to the list.
  public search(step: CriteriaSearchStep): void {
    const current = this.retiredSearch() ? [] : (this.steps() ?? []);
    const steps = step.combination === 'New' || current.length === 0 ? [step] : [...current, step];
    const columns = [...new Set([...this.columns(), ...columnsUsedBy(step.criteria)])];
    this.query.update({
      search: step.combination === 'New' && Object.keys(step.criteria).length === 0 ? null : serializeSearch(steps),
      columns: columns.join(','),
      showSearch: null,
    });
  }

  public setFilter(filter: string | null): void {
    this.lookup.set(filter ?? '');
    if (this.legacyFilter() !== null) this.query.update({ filter: null });
  }

  public sortBy(column: string): void {
    this.query.update({ sort: column, dir: this.sortState(column) === 'ascending' ? 'desc' : 'asc' });
  }

  public sortState(column: string): 'ascending' | 'descending' | null {
    const direction = this.activeDirection();
    if (this.activeSort() !== column) return null;
    return direction === 'asc' ? 'ascending' : 'descending';
  }

  public sortIcon(column: string): string {
    const state = this.sortState(column);
    return state === 'ascending' ? 'arrow-up' : state === 'descending' ? 'arrow-down' : 'swap';
  }

  public setPageSize(size: number): void {
    this.pageSize.set(size);
    this.page.set(0);
  }

  public goTo(page: number): void {
    this.page.set(Math.max(0, Math.min(page, this.pageCount() - 1)));
  }
}
