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
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, RedirectFunction, Router } from '@angular/router';
import { ENTRANCE_KINDS, TICKET_KINDS, TicketKind, TicketType } from '@shared/types';
import { Button, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { priceText } from '../../participants/participant-price/participant-price';
import { TicketFlashService } from '../ticket-flash.service';
import { dayWithDate, hasAudience, hasOwnDay, translatedShortDay } from '../ticket-texts';
import { TicketTypeFormComponent } from '../ticket-type-form/ticket-type-form';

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
  imports: [Button, Input, TicketTypeFormComponent, TranslatePipe],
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
  public readonly panel = signal<TicketPanel | null>(null);
  public readonly saving = signal(false);
  public readonly panelError = signal<string | null>(null);
  public readonly priceText = priceText;
  public readonly hasAudience = hasAudience;

  public readonly stats = computed(() => {
    const data = this.types() ?? [];
    const result = { total: 0, entrance: 0, sleeping: 0, other: 0 };
    for (const ticket of data) {
      result.total += ticket.soldCount;
      const bucket = ENTRANCE_KINDS.includes(ticket.kind)
        ? 'entrance'
        : ticket.kind === 'Sleeping'
          ? 'sleeping'
          : 'other';
      result[bucket] += ticket.soldCount;
    }
    return result;
  });

  public readonly groups = computed(() => {
    const text = this.query().trim().toLocaleLowerCase();
    const kind = this.kindFilter();
    const signup = this.signupFilter();
    this.translation.translations();

    const grouped = new Map<string, TicketType[]>();
    for (const ticket of this.types() ?? []) {
      if (kind && ticket.kind !== kind) continue;
      if (signup && ticket.isOfferedInSignup !== (signup === 'offered')) continue;
      const search = [ticket.name, String(ticket.id), this.dayText(ticket), this.kindText(ticket.kind)].join(' ');
      if (text && !search.toLocaleLowerCase().includes(text)) continue;
      const existing = grouped.get(ticket.name);
      if (existing) existing.push(ticket);
      else grouped.set(ticket.name, [ticket]);
    }
    return [...grouped].map(([name, tickets]) => ({ name, tickets }));
  });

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

  public filter(event: Event, field: 'query' | 'kind' | 'signup'): void {
    const value = (event.target as HTMLInputElement | HTMLSelectElement).value;
    (field === 'kind' ? this.kindFilter : field === 'signup' ? this.signupFilter : this.query).set(value);
  }

  public resetFilters(): void {
    this.query.set('');
    this.kindFilter.set('');
    this.signupFilter.set('');
  }

  public open(action: TicketPanel): void {
    if (action.mode !== 'view' && !this.mayEdit()) return;
    if (this.saving()) return;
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
    if (hasOwnDay(ticket)) return dayWithDate(ticket.day, this.shortDay);
    return ticket.kind === 'AleaMembership'
      ? this.translation.translate('tickets.workspace.noDay')
      : this.translation.translate('tickets.partout');
  }

  private kindText(kind: TicketKind): string {
    return this.translation.translate('tickets.kinds.' + kind);
  }
}
