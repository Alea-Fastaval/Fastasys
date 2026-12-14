import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Badge, Button, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { NzDrawerModule } from 'ng-zorro-antd/drawer';
import { NzTableModule } from 'ng-zorro-antd/table';
import { firstValueFrom } from 'rxjs';

interface AreaInput {
  nameDanish: string;
  nameEnglish: string | null;
  subcategory: string | null;
  areaEmail: string | null;
}
interface Contact {
  userId: number | null;
  name: string | null;
}
interface Assignment {
  hagContacts: Contact[];
  areaLeads: Contact[];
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
  imports: [FormsModule, Badge, Button, Input, TranslatePipe, NzDrawerModule, NzTableModule],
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
  readonly drawerWidth = 'min(100vw, 36rem)';
  readonly assignments = computed(() => {
    const people = this.people();
    const groups = new Map<string, { key: string; name: string | null; rows: AreaRow[] }>();
    for (const row of this.rows()) {
      if (row.area.isArchived) continue;
      const contacts = row.assignment?.hagContacts ?? [];
      if (contacts.length === 0) {
        const unassigned = groups.get('unassigned') ?? { key: 'unassigned', name: null, rows: [] };
        unassigned.rows.push(row);
        groups.set(unassigned.key, unassigned);
      }
      for (const contact of contacts) {
        const name = people.find(person => person.id === contact.userId)?.name || contact.name;
        if (!name) continue;
        const key = contact.userId === null ? 'name:' + name.toLowerCase() : 'user:' + contact.userId;
        const group = groups.get(key) ?? { key, name, rows: [] };
        if (!group.rows.includes(row)) group.rows.push(row);
        groups.set(key, group);
      }
    }
    return [...groups.values()].sort((a, b) => {
      if (!a.name) return 1;
      if (!b.name) return -1;
      return a.name.localeCompare(b.name, 'da');
    });
  });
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

  readonly contactGroups = [
    { key: 'hagContacts', label: 'organizerAreas.hag' },
    { key: 'areaLeads', label: 'organizerAreas.lead' },
  ] as const;

  public contactNames(contacts: Contact[] | undefined) {
    return (
      contacts
        ?.map(contact => this.people().find(person => person.id === contact.userId)?.name || contact.name)
        .filter(Boolean)
        .join(', ') || '–'
    );
  }

  public isListed(id: number) {
    return this.people().some(person => person.id === id);
  }

  public addContact(contacts: Contact[]) {
    contacts.push({ userId: null, name: null });
  }

  public removeContact(contacts: Contact[], index: number) {
    contacts.splice(index, 1);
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
        ? {
            ...row.assignment,
            hagContacts: row.assignment.hagContacts.map(contact => ({ ...contact })),
            areaLeads: row.assignment.areaLeads.map(contact => ({ ...contact })),
          }
        : { hagContacts: [], areaLeads: [], notes: null, budgetSubmitted: false },
    };
  }

  public closeEditor() {
    if (this.busy()) return;
    this.areaEditor = null;
    this.yearEditor = null;
    this.error.set('');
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
