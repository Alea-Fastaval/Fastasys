import { Checkbox } from '../../../shared/components/checkbox/checkbox';
import {
  Component,
  DestroyRef,
  ElementRef,
  EventEmitter,
  Input as NgInput,
  Output,
  afterRenderEffect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { NzTableModule } from 'ng-zorro-antd/table';
import { TableControls, Button, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TICKET_KINDS, TicketCategory } from '@shared/types';
import { TranslationService } from '@shared/services';

type CategoryEdit = Pick<TicketCategory, 'nameDa' | 'nameEn' | 'isArchived'>;

@Component({
  selector: 'app-ticket-categories',
  imports: [TableControls, Checkbox, Button, Input, FormsModule, NzTableModule, TranslatePipe],
  templateUrl: './ticket-categories.html',
  styleUrl: './ticket-categories.scss',
})
export class TicketCategoriesComponent {
  @NgInput({ required: true }) public categories: TicketCategory[] | null = null;
  @NgInput({ required: true }) public failed = false;
  @Output() public readonly refresh = new EventEmitter<void>();
  @Output() public readonly changed = new EventEmitter<TicketCategory | number>();

  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly translation = inject(TranslationService);
  private readonly dialog = viewChild<ElementRef<HTMLDialogElement>>('dialog');
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  public readonly kinds = TICKET_KINDS;
  public readonly editing = signal<{ id: number | null; fields: CategoryEdit } | null>(null);
  public readonly removing = signal<TicketCategory | null>(null);
  public readonly busy = signal(false);
  public readonly error = signal<string | null>(null);
  public readonly notice = signal<string | null>(null);
  public readonly maxLength = 64;

  constructor() {
    afterRenderEffect(() => {
      if (this.editing() || this.removing()) this.title()?.nativeElement.focus();
    });
  }

  public name(category: TicketCategory): string {
    return this.translation.currentLang() === 'da' ? category.nameDa : category.nameEn;
  }

  public edit(category?: TicketCategory): void {
    this.error.set(null);
    this.editing.set({
      id: category?.id ?? null,
      fields: {
        nameDa: category?.nameDa ?? '',
        nameEn: category?.nameEn ?? '',
        isArchived: category?.isArchived ?? false,
      },
    });
    this.dialog()?.nativeElement.showModal();
  }

  public remove(category: TicketCategory): void {
    this.error.set(null);
    this.removing.set(category);
    this.dialog()?.nativeElement.showModal();
  }

  public close(event?: Event): void {
    event?.preventDefault();
    if (this.busy()) return;
    this.editing.set(null);
    this.removing.set(null);
    this.dialog()?.nativeElement.close();
  }

  public save(): void {
    const form = this.editing();
    if (!form || this.busy()) return;
    const fields = { ...form.fields, nameDa: form.fields.nameDa.trim(), nameEn: form.fields.nameEn.trim() };
    if (
      !fields.nameDa ||
      !fields.nameEn ||
      fields.nameDa.length > this.maxLength ||
      fields.nameEn.length > this.maxLength
    ) {
      this.error.set('invalidNames');
      return;
    }

    const request =
      form.id === null
        ? this.http.post<TicketCategory>('/api/ticket-categories', fields)
        : this.http.put<TicketCategory>('/api/ticket-categories/' + form.id, fields);
    this.busy.set(true);
    this.error.set(null);
    request.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: row => this.finish(row, 'saved'),
      error: (error: HttpErrorResponse) => this.fail(error),
    });
  }

  public confirmRemove(): void {
    const category = this.removing();
    if (!category || this.busy() || category.ticketCount) return;
    this.busy.set(true);
    this.error.set(null);
    this.http
      .delete('/api/ticket-categories/' + category.id)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => this.finish(category.id, 'deleted'),
        error: (error: HttpErrorResponse) => {
          if (error.status === 409 && error.error?.reason === 'inUse') {
            this.removing.set({ ...category, ticketCount: Number(error.error.ticketCount) || 1 });
            this.busy.set(false);
          } else {
            this.fail(error);
          }
        },
      });
  }

  public archiveInstead(): void {
    const category = this.removing();
    if (!category || this.busy() || category.isArchived || !category.ticketCount) return;
    this.busy.set(true);
    this.error.set(null);
    this.http
      .patch<TicketCategory>('/api/ticket-categories/' + category.id + '/archive', {})
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: row => this.finish(row, 'saved'),
        error: (error: HttpErrorResponse) => this.fail(error),
      });
  }

  private finish(value: TicketCategory | number, notice: string): void {
    this.busy.set(false);
    this.changed.emit(value);
    this.notice.set(notice);
    this.close();
  }

  private fail(error: HttpErrorResponse): void {
    this.busy.set(false);
    this.error.set(error.error?.reason === 'invalidNames' ? 'invalidNames' : 'saveFailed');
  }
}
