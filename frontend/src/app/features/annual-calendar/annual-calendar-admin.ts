import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DrawerControls, ModalControls, TableControls, Button, Input, Badge, Select } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { NzDrawerModule } from 'ng-zorro-antd/drawer';
import { NzModalModule } from 'ng-zorro-antd/modal';
import { NzTableModule } from 'ng-zorro-antd/table';
import { firstValueFrom } from 'rxjs';
import { CalendarData, CalendarEntry, calendarCategories, calendarDate } from './annual-calendar';

interface AdminEntry extends CalendarEntry {
  isPublic: boolean;
  stamp: string;
}

const endpoint = '/api/annual-calendar';

@Component({
  selector: 'app-annual-calendar-admin',
  imports: [
    DrawerControls,
    ModalControls,
    TableControls,
    FormsModule,
    Button,
    Input,
    Badge,
    Select,
    TranslatePipe,
    NzDrawerModule,
    NzModalModule,
    NzTableModule,
  ],
  templateUrl: './annual-calendar-admin.html',
  styleUrl: './annual-calendar-admin.scss',
})
export class AnnualCalendarAdminComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);
  protected readonly categoryOptions = computed(() =>
    calendarCategories.map(value => ({ value, label: this.i18n.translate('annualCalendar.category.' + value) })),
  );
  protected readonly visibilityOptions = computed(() =>
    (['all', 'public', 'draft'] as const).map(value => ({
      value,
      label: this.i18n.translate('annualCalendar.' + value),
    })),
  );
  protected readonly data = signal<CalendarData<AdminEntry> | null>(null);
  protected readonly visibility = signal<'all' | 'public' | 'draft'>('all');
  protected readonly rows = computed(() =>
    (this.data()?.entries ?? []).filter(
      entry => this.visibility() === 'all' || entry.isPublic === (this.visibility() === 'public'),
    ),
  );
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected editing: AdminEntry | null = null;
  protected removing: AdminEntry | null = null;

  ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    await this.run(async () => this.data.set(await firstValueFrom(this.http.get<CalendarData<AdminEntry>>(endpoint))));
  }

  protected open(entry?: AdminEntry): void {
    if (!this.data()?.year || this.busy()) return;
    this.error.set('');
    this.notice.set('');
    this.editing = entry
      ? { ...entry, startTime: entry.startTime?.slice(0, 5) ?? null }
      : {
          id: 0,
          titleDa: '',
          titleEn: null,
          descriptionDa: null,
          descriptionEn: null,
          category: 'deadline',
          startDate: '',
          endDate: null,
          startTime: null,
          isPublic: false,
          stamp: '',
        };
  }

  protected close(): void {
    if (this.busy()) return;
    this.editing = null;
    this.error.set('');
  }

  protected async save(): Promise<void> {
    const form = this.editing;
    const year = this.data()?.year;
    if (!form || !year || !form.titleDa.trim() || !form.startDate || this.invalidRange(form)) return;
    const payload = {
      ...form,
      year,
      endDate: form.endDate || null,
      startTime: form.startTime ? form.startTime + ':00' : null,
      stamp: form.stamp || null,
    };
    await this.run(async () => {
      const row = await firstValueFrom(
        form.id
          ? this.http.put<AdminEntry>(endpoint + '/' + form.id, payload)
          : this.http.post<AdminEntry>(endpoint, payload),
      );
      this.data.update(current =>
        current
          ? { ...current, entries: [...current.entries.filter(entry => entry.id !== row.id), row].sort(compare) }
          : current,
      );
      this.editing = null;
      this.notice.set('annualCalendar.saved');
    });
  }

  protected askRemove(entry: AdminEntry): void {
    this.error.set('');
    this.notice.set('');
    this.removing = entry;
  }

  protected async remove(): Promise<void> {
    const entry = this.removing;
    if (!entry) return;
    await this.run(async () => {
      await firstValueFrom(this.http.delete(endpoint + '/' + entry.id, { params: { stamp: entry.stamp } }));
      this.data.update(
        current => current && { ...current, entries: current.entries.filter(row => row.id !== entry.id) },
      );
      this.removing = null;
      this.notice.set('annualCalendar.deleted');
    });
  }

  protected invalidRange(entry: AdminEntry): boolean {
    return !!entry.endDate && entry.endDate < entry.startDate;
  }

  protected displayDate(entry: AdminEntry): string {
    return calendarDate(entry, this.i18n.currentLang()) + (entry.startTime ? ' · ' + entry.startTime.slice(0, 5) : '');
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await action();
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 409
          ? 'annualCalendar.conflict'
          : error instanceof HttpErrorResponse && error.status === 400
            ? 'annualCalendar.invalid'
            : 'annualCalendar.loadFailed',
      );
    } finally {
      this.busy.set(false);
    }
  }
}

function compare(a: AdminEntry, b: AdminEntry): number {
  return a.startDate.localeCompare(b.startDate) || (a.startTime ?? '').localeCompare(b.startTime ?? '') || a.id - b.id;
}
