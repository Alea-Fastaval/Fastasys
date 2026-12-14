import { ButtonControl } from '../../../shared/components/button/button-control';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnInit,
  afterRenderEffect,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgTemplateOutlet } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { NzTableModule } from 'ng-zorro-antd/table';
import { ActivatedRoute, RedirectFunction, Router } from '@angular/router';
import { ENTRANCE_KINDS, TICKET_KINDS, TicketCategory, TicketKind, TicketType } from '@shared/types';
import { TableControls, Button, Input, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { priceText } from '../../participants/participant-price/participant-price';
import { TicketFlashService } from '../ticket-flash.service';
import { dayWithDate, hasAudience, hasOwnDay, translatedShortDay } from '../ticket-texts';
import { TicketCategoriesComponent } from '../ticket-categories/ticket-categories';
import { TicketTypeFormComponent } from '../ticket-type-form/ticket-type-form';

const donationKinds = ['RichUncle', 'SecretUncle'] as const;
type DonationKind = (typeof donationKinds)[number];
type TicketSection = 'entrance' | 'sleeping' | 'donations' | 'other';
type CatalogGroup = TicketSection | DonationKind;
type Disclosure = Partial<Record<CatalogGroup, boolean>>;
type TicketSort = 'name' | 'price' | 'sold';

function isDonation(kind: TicketKind): kind is DonationKind {
  return kind === 'RichUncle' || kind === 'SecretUncle';
}

function sectionOf(kind: TicketKind): TicketSection {
  if (isDonation(kind)) return 'donations';
  if (ENTRANCE_KINDS.includes(kind)) return 'entrance';
  return kind === 'Sleeping' ? 'sleeping' : 'other';
}

type TicketPanel = { mode: 'new' } | { mode: 'view' | 'edit' | 'delete'; id: number };

export function ticketWorkspaceRedirect(mode: 'new' | 'view' | 'edit'): RedirectFunction {
  return ({ params }) =>
    inject(Router).createUrlTree(['/resources/tickets'], {
      queryParams: { ticketAction: mode, ticket: mode === 'new' ? null : params['id'] },
    });
}

const api = '/api/ticket-types';

@Component({
  selector: 'app-ticket-types',
  imports: [
    TableControls,
    ButtonControl,
    Select,
    SelectChoice,
    Button,
    Input,
    NgTemplateOutlet,
    NzTableModule,
    TicketCategoriesComponent,
    TicketTypeFormComponent,
    TranslatePipe,
  ],
  templateUrl: './ticket-types.html',
  styleUrl: './ticket-types.scss',
})
export class TicketTypesComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroy = inject(DestroyRef);
  private readonly translation = inject(TranslationService);
  private readonly auth = inject(AuthService);
  private readonly flashService = inject(TicketFlashService);
  private readonly shortDay = translatedShortDay(this.translation);
  private readonly panelDialog = viewChild<ElementRef<HTMLDialogElement>>('panelDialog');
  private readonly pageTitle = viewChild<ElementRef<HTMLElement>>('pageTitle');
  private requestId = 0;
  private lastPanel: TicketPanel | null = null;

  public readonly mayEdit = computed(() => this.auth.hasPrivilege('entrance_edit'));
  public readonly types = signal<TicketType[] | null>(null);
  public readonly failed = signal<string | null>(null);
  public readonly loading = signal(false);
  public readonly flash = signal(this.flashService.take());
  public readonly query = signal('');
  public readonly kindFilter = signal('');
  public readonly signupFilter = signal('');
  public readonly kinds = TICKET_KINDS;
  public readonly tab = signal<'tickets' | 'categories'>('tickets');
  public readonly categories = signal<TicketCategory[] | null>(null);
  public readonly categoryError = signal(false);
  public readonly sort = signal<TicketSort>('name');
  private readonly disclosure = signal<Disclosure>({});
  private readonly filteredDisclosure = signal<Disclosure>({});
  private readonly hasFilters = computed(() => !!(this.query().trim() || this.kindFilter() || this.signupFilter()));
  public readonly panel = signal<TicketPanel | null>(null);
  public readonly saving = signal(false);
  public readonly panelError = signal<string | null>(null);
  public readonly priceText = priceText;
  public readonly hasAudience = hasAudience;

  public readonly stats = computed(() => {
    const result = { total: 0, entrance: 0, sleeping: 0, donations: 0, other: 0 };
    for (const ticket of this.types() ?? []) {
      const bucket = sectionOf(ticket.kind);
      result[bucket] += ticket.soldCount;
      if (bucket !== 'donations') result.total += ticket.soldCount;
    }
    return result;
  });

  private readonly matchingTickets = computed(() => {
    const query = this.query().trim().toLocaleLowerCase();
    const kind = this.kindFilter();
    const signup = this.signupFilter();
    this.translation.translations();

    return (this.types() ?? []).filter(ticket => {
      if (kind.startsWith('category:')) {
        if (ticket.ticketCategoryId !== Number(kind.slice(9))) return false;
      } else if (kind && ticket.kind !== kind) return false;
      if (signup && ticket.isOfferedInSignup !== (signup === 'offered')) return false;
      if (!query) return true;
      const label = [ticket.name, this.dayText(ticket), this.kindText(ticket)].join(' ').toLocaleLowerCase();
      // A lookup for 500 should not also return the 1,500 kr tier.
      if (/^\d+$/.test(query) && isDonation(ticket.kind)) {
        return String(ticket.price) === query || String(ticket.id) === query;
      }
      return (label + ' #' + ticket.id + ' ' + ticket.price).includes(query);
    });
  });

  public readonly catalog = computed(() => {
    const rows = this.matchingTickets();
    const sort = this.sort();
    const nameOrder = (a: TicketType, b: TicketType) =>
      a.name.localeCompare(b.name) ||
      Number(b.isAllConvention) - Number(a.isAllConvention) ||
      a.day.localeCompare(b.day) ||
      a.id - b.id;
    const sections = (['entrance', 'sleeping', 'donations', 'other'] as const)
      .map(key => ({
        key,
        count: rows.filter(ticket => sectionOf(ticket.kind) === key).length,
        tickets:
          key === 'donations'
            ? []
            : rows
                .filter(ticket => sectionOf(ticket.kind) === key)
                .sort((a, b) => {
                  if (sort === 'price' && a.price !== b.price) return a.price - b.price;
                  if (sort === 'sold' && a.soldCount !== b.soldCount) return b.soldCount - a.soldCount;
                  return nameOrder(a, b);
                }),
      }))
      .filter(section => section.count > 0);

    const donations = donationKinds.flatMap(kind => {
      const tickets = rows.filter(ticket => ticket.kind === kind).sort((a, b) => a.price - b.price || a.id - b.id);
      if (!tickets.length) return [];
      return [
        {
          kind,
          tickets,
          min: tickets[0].price,
          max: tickets[tickets.length - 1].price,
          sold: tickets.reduce((sum, ticket) => sum + ticket.soldCount, 0),
          offered: tickets.filter(ticket => ticket.isOfferedInSignup).length,
        },
      ];
    });
    return { sections, donations };
  });

  public isGroupOpen(group: CatalogGroup): boolean {
    const filtered = this.hasFilters();
    const overrides = filtered ? this.filteredDisclosure() : this.disclosure();
    const isDonationFamily = group === 'RichUncle' || group === 'SecretUncle';
    return overrides[group] ?? (filtered || !isDonationFamily);
  }

  public toggleGroup(group: CatalogGroup): void {
    const target = this.hasFilters() ? this.filteredDisclosure : this.disclosure;
    const wasOpen = this.isGroupOpen(group);
    target.update(current => ({ ...current, [group]: !wasOpen }));
  }

  public sortBy(value: string): void {
    if (value === 'name' || value === 'price' || value === 'sold') this.sort.set(value);
  }

  public readonly selectedTicket = computed(() => {
    const panel = this.panel();
    if (!panel || panel.mode === 'new') return null;
    return this.types()?.find(ticket => ticket.id === panel.id) ?? null;
  });

  constructor() {
    afterRenderEffect(() => {
      const dialog = this.panelDialog()?.nativeElement;
      if (!dialog) return;
      const panel = this.panel();
      if (panel) {
        if (!dialog.open) dialog.showModal();
        if (panel !== this.lastPanel) dialog.querySelector<HTMLElement>('#ticket-panel-title')?.focus();
      } else if (dialog.open) {
        dialog.close();
        if (dialog.ownerDocument.activeElement === dialog.ownerDocument.body) this.pageTitle()?.nativeElement.focus();
      }
      this.lastPanel = panel;
    });
  }

  public ngOnInit(): void {
    this.load();
    this.loadCategories();
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroy)).subscribe(params => {
      const mode = params.get('ticketAction');
      const id = Number(params.get('ticket'));
      if (mode === 'new' && this.mayEdit()) {
        this.open({ mode: 'new' });
      } else if (Number.isSafeInteger(id) && id > 0) {
        if (mode === 'view' || (mode === 'edit' && this.mayEdit())) this.open({ mode, id });
        else if (mode === 'edit') this.open({ mode: 'view', id });
      } else if (!mode) {
        this.panel.set(null);
      }
    });
  }

  public load(force = false): void {
    if (this.loading() && !force) return;
    const id = ++this.requestId;
    this.loading.set(true);
    this.failed.set(null);
    this.http
      .get<TicketType[]>(api)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: rows => {
          if (id !== this.requestId) return;
          this.types.set(rows);
          this.loading.set(false);
        },
        error: (error: HttpErrorResponse) => {
          if (id !== this.requestId) return;
          this.loading.set(false);
          this.failed.set(error.status === 403 ? 'forbidden' : 'loadFailed');
        },
      });
  }

  public filter(value: string, field: 'query' | 'kind' | 'signup'): void {
    (field === 'kind' ? this.kindFilter : field === 'signup' ? this.signupFilter : this.query).set(value);
    this.filteredDisclosure.set({});
  }

  public resetFilters(): void {
    this.query.set('');
    this.kindFilter.set('');
    this.signupFilter.set('');
    this.filteredDisclosure.set({});
  }

  public open(action: TicketPanel): void {
    if (action.mode !== 'view' && !this.mayEdit()) return;
    if (this.saving()) return;
    this.tab.set('tickets');
    this.panelError.set(null);
    this.panel.set(action);
  }

  public closePanel(): void {
    if (this.saving()) return;
    this.panel.set(null);
    this.panelError.set(null);
    if (this.route.snapshot.queryParamMap.has('ticketAction')) {
      void this.router.navigate([], {
        relativeTo: this.route,
        replaceUrl: true,
        queryParamsHandling: 'merge',
        queryParams: { ticketAction: null, ticket: null },
      });
    }
  }

  public escapePanel(event: Event): void {
    event.preventDefault();
    this.closePanel();
  }

  public saved(type: TicketType): void {
    const mode = this.panel()?.mode;
    this.types.update(rows =>
      rows?.some(item => item.id === type.id)
        ? rows.map(item => (item.id === type.id ? type : item))
        : [...(rows ?? []), type],
    );
    this.flash.set({ type: 'success', key: mode === 'new' ? 'created' : 'updated' });
    this.closePanel();
    this.load(true);
  }

  public deleteSelected(): void {
    const ticket = this.selectedTicket();
    if (!ticket || this.panel()?.mode !== 'delete' || !this.mayEdit() || this.saving()) return;
    this.saving.set(true);
    this.panelError.set(null);
    this.http
      .delete(`${api}/${ticket.id}`)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.closePanel();
          this.types.update(rows => rows?.filter(item => item.id !== ticket.id) ?? null);
          this.flash.set({ type: 'success', key: 'deleted' });
          this.load(true);
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.panelError.set(
            error.status === 409 && error.error?.reason === 'inUse'
              ? 'deleteInUse'
              : error.status === 403
                ? 'forbidden'
                : 'deleteFailed',
          );
        },
      });
  }

  public dayText(ticket: TicketType): string {
    if (isDonation(ticket.kind)) return this.translation.translate('tickets.workspace.noDay');
    if (hasOwnDay(ticket)) return dayWithDate(ticket.day, this.shortDay);
    return ticket.kind === 'AleaMembership'
      ? this.translation.translate('tickets.workspace.noDay')
      : this.translation.translate('tickets.partout');
  }

  public loadCategories(): void {
    this.categoryError.set(false);
    this.http
      .get<TicketCategory[]>('/api/ticket-categories')
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: rows => this.categories.set(rows),
        error: () => this.categoryError.set(true),
      });
  }

  public categoryChanged(value: TicketCategory | number): void {
    this.categories.update(rows => {
      const remaining = (rows ?? []).filter(row => row.id !== (typeof value === 'number' ? value : value.id));
      return typeof value === 'number'
        ? remaining
        : [...remaining, value].sort((a, b) => a.nameDa.localeCompare(b.nameDa));
    });
    if (typeof value === 'number' && this.kindFilter() === 'category:' + value) this.kindFilter.set('');
    this.loadCategories();
  }

  public selectedCategory(ticket: TicketType): TicketCategory | undefined {
    return this.categories()?.find(category => category.id === ticket.ticketCategoryId);
  }

  public categoryName(category: TicketCategory): string {
    return this.translation.currentLang() === 'da' ? category.nameDa : category.nameEn;
  }

  private kindText(ticket: TicketType): string {
    const category = this.categories()?.find(item => item.id === ticket.ticketCategoryId);
    return category ? this.categoryName(category) : this.translation.translate('tickets.kinds.' + ticket.kind);
  }
}
