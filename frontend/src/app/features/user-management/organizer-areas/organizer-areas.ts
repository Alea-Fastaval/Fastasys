import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Button, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { NzTableModule } from 'ng-zorro-antd/table';
import { firstValueFrom } from 'rxjs';

interface AreaInput {
  nameDanish: string;
  nameEnglish: string | null;
  subcategory: string | null;
  areaEmail: string | null;
}
interface Assignment {
  hagUserId: number | null;
  leadUserId: number | null;
  hagName: string | null;
  leadName: string | null;
  notes: string | null;
  budgetSubmitted: boolean;
}
interface AreaRow {
  area: AreaInput & { id: number; isArchived: boolean };
  assignment: Assignment | null;
}
interface Person {
  id: number;
  name: string;
}
const endpoint = '/api/organizer-areas';
const currentYear = Number(new Intl.DateTimeFormat('da', { timeZone: 'Europe/Copenhagen', year: 'numeric' }).format());

@Component({
  selector: 'app-organizer-areas',
  imports: [FormsModule, Button, Input, TranslatePipe, NzTableModule],
  templateUrl: './organizer-areas.html',
  styleUrl: './organizer-areas.scss',
})
export class OrganizerAreasComponent implements OnInit {
  private readonly http = inject(HttpClient);
  readonly rows = signal<AreaRow[]>([]);
  readonly people = signal<Person[]>([]);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly year = signal(currentYear);
  readonly years = Array.from({ length: 101 }, (_, index) => 2100 - index);
  readonly showArchived = signal(false);
  readonly visible = computed(() => this.rows().filter(row => this.showArchived() || !row.area.isArchived));
  areaEditor: { id: number | null; input: AreaInput } | null = null;
  yearEditor: { row: AreaRow; input: Assignment } | null = null;

  ngOnInit() {
    void this.refresh();
    void firstValueFrom(this.http.get<Person[]>(endpoint + '/people')).then(
      people => this.people.set(people),
      () => this.error.set('organizerAreas.peopleError'),
    );
  }

  public async refresh() {
    this.loading.set(true);
    this.error.set('');
    try {
      this.rows.set(await firstValueFrom(this.http.get<AreaRow[]>(endpoint, { params: { year: this.year() } })));
    } catch {
      this.rows.set([]);
      this.error.set('organizerAreas.loadError');
    } finally {
      this.loading.set(false);
    }
  }

  public contact(id: number | null | undefined, fallback: string | null | undefined) {
    return this.people().find(person => person.id === id)?.name || fallback || '–';
  }

  public editArea(row?: AreaRow) {
    this.yearEditor = null;
    const { nameDanish = '', nameEnglish = null, subcategory = null, areaEmail = null } = row?.area ?? {};
    this.areaEditor = { id: row?.area.id ?? null, input: { nameDanish, nameEnglish, subcategory, areaEmail } };
  }

  public editYear(row: AreaRow) {
    this.areaEditor = null;
    this.yearEditor = {
      row,
      input: row.assignment
        ? { ...row.assignment }
        : {
            hagUserId: null,
            leadUserId: null,
            hagName: null,
            leadName: null,
            notes: null,
            budgetSubmitted: false,
          },
    };
  }

  public async saveArea() {
    const editor = this.areaEditor;
    if (!editor || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(
        editor.id === null
          ? this.http.post(endpoint, editor.input)
          : this.http.put(endpoint + '/' + editor.id, editor.input),
      );
      this.areaEditor = null;
      await this.refresh();
    } catch {
      this.error.set('organizerAreas.saveError');
    } finally {
      this.busy.set(false);
    }
  }

  public async saveYear() {
    const editor = this.yearEditor;
    if (!editor || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.http.put(endpoint + '/' + editor.row.area.id + '/years/' + this.year(), editor.input));
      this.yearEditor = null;
      await this.refresh();
    } catch {
      this.error.set('organizerAreas.saveError');
    } finally {
      this.busy.set(false);
    }
  }

  public async archive(row: AreaRow) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(
        this.http.put(endpoint + '/' + row.area.id + '/archive', null, { params: { archived: !row.area.isArchived } }),
      );
      await this.refresh();
    } catch {
      this.error.set('organizerAreas.saveError');
    } finally {
      this.busy.set(false);
    }
  }
}
