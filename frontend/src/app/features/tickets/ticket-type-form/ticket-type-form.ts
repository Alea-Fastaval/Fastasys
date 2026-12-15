import { NotificationOutlet, Notifications, Button, Card, Input, Select, SelectChoice } from '@shared/components';
import { Checkbox } from '../../../shared/components/checkbox/checkbox';
import { Component, OnInit, computed, inject, signal, input, output } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  CreateTicketTypeDto,
  SignupStatus,
  TICKET_AGE_GROUPS,
  TICKET_KINDS,
  TicketAgeGroup,
  TicketCategory,
  TicketKind,
  TicketType,
  TicketTypeFieldsDto,
  UpdateTicketTypeDto,
} from '@shared/types';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { dayWithDate, hasAudience, hasOwnDay, ticketDayOptions, translatedLongDay } from '../ticket-texts';

// indgang.type is varchar(64)
export const MAX_TICKET_NAME_LENGTH = 64;

export interface TicketTypeForm {
  name: string;
  price: number | null;
  // "yyyy-mm-dd", or '' while not chosen
  day: string;
  kind: TicketKind | null;
  ticketCategoryId?: number | null;
  isAllConvention: boolean;
  ageGroup: TicketAgeGroup;
  isForAleaMembers: boolean;
  isForOrganizers: boolean;
  isFastaFamily: boolean;
  isOfferedInSignup: boolean;
}

// The previous system's create form starts empty. A new type is for everyone and offered in the signup.
export function newTicketTypeForm(): TicketTypeForm {
  return {
    name: '',
    price: null,
    day: '',
    kind: null,
    isAllConvention: false,
    ageGroup: 'All',
    isForAleaMembers: false,
    isForOrganizers: false,
    isFastaFamily: false,
    isOfferedInSignup: true,
  };
}

export function toForm(type: TicketType): TicketTypeForm {
  return {
    name: type.name,
    price: type.price,
    day: type.day,
    kind: type.kind,
    ...(type.ticketCategoryId != null ? { ticketCategoryId: type.ticketCategoryId } : {}),
    isAllConvention: type.isAllConvention,
    ageGroup: type.ageGroup,
    isForAleaMembers: type.isForAleaMembers,
    isForOrganizers: type.isForOrganizers,
    isFastaFamily: type.isFastaFamily,
    isOfferedInSignup: type.isOfferedInSignup,
  };
}

// A type without a day of its own (partout, or an Alea membership) sends no day: the API gives it the convention's
// first day (agreed 2026-11-25). The fields the kind hides are sent as their defaults, like the API stores them.
export function toDto(form: TicketTypeForm): TicketTypeFieldsDto {
  const audience = hasAudience(form.kind);
  return {
    name: form.name,
    price: form.price,
    day: !hasOwnDay(form) || form.day === '' ? null : form.day,
    kind: form.kind,
    ...(form.ticketCategoryId !== undefined ? { ticketCategoryId: form.ticketCategoryId } : {}),
    isAllConvention: form.isAllConvention,
    ageGroup: audience ? form.ageGroup : 'All',
    isForAleaMembers: audience && form.isForAleaMembers,
    isForOrganizers: audience && form.isForOrganizers,
    isFastaFamily: form.kind === 'Sleeping' && form.isFastaFamily,
    isOfferedInSignup: form.ticketCategoryId == null && form.isOfferedInSignup,
  };
}

// The rules the API checks (TicketTypesController.Validate): a type that isn't empty or "0" (PHP empty()), at most 64
// characters, a whole price of 0 or more, a kind, and a day for a type with a day of its own (not partout, not an Alea
// membership). The previous system's edit form didn't check the price, and an empty start became 1 January 1970 (both fixed
// 2026-11-24).
export function canSubmitTicketType(form: TicketTypeForm): boolean {
  return (
    form.name !== '' &&
    form.name !== '0' &&
    form.name.length <= MAX_TICKET_NAME_LENGTH &&
    form.price !== null &&
    Number.isInteger(form.price) &&
    form.price >= 0 &&
    (!hasOwnDay(form) || form.day !== '') &&
    form.kind !== null
  );
}

// The previous system indgang/createentry and indgang/editentry/:id: ("Opret indgang" / "Opdater indgang"), with the delete
// confirmation (displaydelete.phtml, "Slet indgang?"). The previous system's "Start" was a date picker that suggested the
// convention's days; here "Dag" is a dropdown of the convention's days (Convention:Start to Convention:End, agreed
// 2026-11-25), read from the signup status.
@Component({
  selector: 'app-ticket-type-form',
  imports: [NotificationOutlet, Checkbox, Select, SelectChoice, Button, Input, FormsModule, Card, TranslatePipe],
  templateUrl: './ticket-type-form.html',
  styleUrl: './ticket-type-form.scss',
})
export class TicketTypeFormComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notifications = inject(Notifications);

  // Undefined keeps the standalone form compatible; null starts a new type inside the drawer.
  public readonly inlineType = input<TicketType | null>();
  public readonly categories = input<TicketCategory[] | null>(null);
  public readonly completed = output<TicketType>();
  public readonly canceled = output();
  public readonly saving = output<boolean>();

  public readonly kinds = TICKET_KINDS;
  public readonly ageGroups = TICKET_AGE_GROUPS;
  public readonly maxNameLength = MAX_TICKET_NAME_LENGTH;
  public readonly typeId = signal<number | null>(null);
  public readonly form = signal<TicketTypeForm | null>(null);
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly errorKey = signal<string | null>(null);
  public readonly confirmingDelete = signal(false);
  private readonly conventionStart = signal<string | null>(null);
  private readonly conventionEnd = signal<string | null>(null);
  // The day of the type being edited, which stays choosable when it is outside the convention
  private readonly originalDay = signal<string | null>(null);
  // Whether the convention's dates have been asked for (they may not be set, or the request may fail)
  public readonly datesLoaded = signal(false);
  public readonly days = computed(() =>
    ticketDayOptions(this.conventionStart(), this.conventionEnd(), this.originalDay()),
  );
  private readonly translation = inject(TranslationService);
  private readonly longDay = translatedLongDay(this.translation);

  public categoryName(category: TicketCategory): string {
    return this.translation.currentLang() === 'da' ? category.nameDa : category.nameEn;
  }

  public chooseKind(form: TicketTypeForm, value: string): void {
    const custom = value.startsWith('category:');
    form.kind = custom ? 'Other' : (value as TicketKind);
    form.ticketCategoryId = custom ? Number(value.slice(9)) : null;
    if (custom) form.isOfferedInSignup = false;
  }

  public ngOnInit(): void {
    this.http.get<SignupStatus>('/api/signup/status').subscribe({
      next: status => {
        this.conventionStart.set(status.conventionStart);
        this.conventionEnd.set(status.conventionEnd);
        this.datesLoaded.set(true);
      },
      error: () => this.datesLoaded.set(true),
    });

    const inline = this.inlineType();
    if (inline !== undefined) {
      this.typeId.set(inline?.id ?? null);
      this.originalDay.set(inline?.day ?? null);
      this.form.set(inline ? toForm(inline) : newTicketTypeForm());
      return;
    }

    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.form.set(newTicketTypeForm());
      return;
    }

    this.typeId.set(Number(id));
    this.http.get<TicketType>(`/api/ticket-types/${id}`).subscribe({
      next: type => {
        this.originalDay.set(type.day);
        this.form.set(toForm(type));
      },
      error: () => this.notFound.set(true),
    });
  }

  // "Onsdag 24/03"
  public dayText(day: string): string {
    return dayWithDate(day, this.longDay);
  }

  // "Dag" is shown for a type with a day of its own
  public hasOwnDay(form: TicketTypeForm): boolean {
    return hasOwnDay(form);
  }

  // "Aldersgruppe", "Til Alea-medlemmer" and "Til arrangører" are shown for entrance and sleep tickets
  public hasAudience(form: TicketTypeForm): boolean {
    return hasAudience(form.kind);
  }

  public canSubmit(form: TicketTypeForm): boolean {
    return !this.busy() && canSubmitTicketType(form);
  }

  public submit(): void {
    const form = this.form();
    if (!form || !this.canSubmit(form)) return;

    const id = this.typeId();
    this.busy.set(true);
    this.saving.emit(true);
    this.errorKey.set(null);

    if (id === null) {
      this.create(toDto(form));
    } else {
      this.update(id, toDto(form));
    }
  }

  // The previous system "Fortryd" on the edit form reports "indgangs-typen blev ikke opdateret." on the type's page
  public cancel(): void {
    if (this.inlineType() !== undefined) {
      this.canceled.emit();
      return;
    }
    this.notifications.showTranslated('error', 'tickets.messages.notUpdated');
    void this.router.navigate(['/resources/tickets', this.typeId()]);
  }

  public askDelete(): void {
    this.confirmingDelete.set(true);
  }

  // The previous system goes to its Indgang page after a delete, and back to the type when it fails
  public confirmDelete(): void {
    const id = this.typeId();
    if (id === null) return;

    this.busy.set(true);
    this.http.delete(`/api/ticket-types/${id}`).subscribe({
      next: () => {
        this.notifications.showTranslated('success', 'tickets.messages.deleted');
        void this.router.navigate(['/resources/tickets']);
      },
      error: () => {
        this.notifications.showTranslated('error', 'tickets.messages.deleteFailed');
        void this.router.navigate(['/resources/tickets', id]);
      },
    });
  }

  // The previous system "Fortryd" on the delete confirmation goes back to the type, without a message
  public cancelDelete(): void {
    void this.router.navigate(['/resources/tickets', this.typeId()]);
  }

  private create(dto: CreateTicketTypeDto): void {
    this.http.post<TicketType>('/api/ticket-types', dto).subscribe({
      next: created => {
        if (this.inlineType() !== undefined) {
          this.savedInline(created);
          return;
        }
        this.notifications.showTranslated('success', 'tickets.messages.created');
        void this.router.navigate(['/resources/tickets', created.id]);
      },
      error: error => this.fail(error.error?.reason === 'categoryUnavailable' ? 'categoryUnavailable' : 'createFailed'),
    });
  }

  private update(id: number, dto: UpdateTicketTypeDto): void {
    this.http.put<TicketType>(`/api/ticket-types/${id}`, dto).subscribe({
      next: updated => {
        if (this.inlineType() !== undefined) {
          this.savedInline(updated);
          return;
        }
        this.notifications.showTranslated('success', 'tickets.messages.updated');
        void this.router.navigate(['/resources/tickets', id]);
      },
      error: error => this.fail(error.error?.reason === 'categoryUnavailable' ? 'categoryUnavailable' : 'updateFailed'),
    });
  }

  private savedInline(type: TicketType): void {
    this.busy.set(false);
    this.saving.emit(false);
    this.completed.emit(type);
  }

  // The form keeps what was typed, like the activity form (the previous system went to another page)
  private fail(key: string): void {
    this.busy.set(false);
    this.saving.emit(false);
    this.errorKey.set(key);
  }
}
