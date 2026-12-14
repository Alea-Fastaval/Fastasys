import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  DrawerControls,
  ModalControls,
  TableControls,
  Badge,
  Button,
  Input,
  Select,
  SelectChoice,
} from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { FestivalYearService } from '@shared/services/festival-year.service';
import { NzDrawerModule } from 'ng-zorro-antd/drawer';
import { NzModalModule } from 'ng-zorro-antd/modal';
import { NzTableModule } from 'ng-zorro-antd/table';
import { firstValueFrom } from 'rxjs';

interface Contact {
  userId: number | null;
  name: string | null;
}
interface Assignment {
  hagContacts: Contact[];
  areaLeads: Contact[];
  organizers?: Contact[];
  notes: string | null;
}
interface Area {
  nameDanish: string;
  nameEnglish: string | null;
  subcategory: string | null;
  areaEmail: string | null;
}
interface AreaRow {
  area: Area & { id: number };
  assignment: Assignment | null;
  budgetStage: 'empty' | 'draft' | 'submitted' | 'approved';
  approvedRevision: number;
  canRemove: boolean;
}
interface Person {
  id: number;
  name: string;
}

const endpoint = '/api/organizer-areas';

@Component({
  selector: 'app-organizer-areas',
  imports: [
    DrawerControls,
    ModalControls,
    TableControls,
    Select,
    SelectChoice,
    FormsModule,
    Badge,
    Button,
    Input,
    TranslatePipe,
    NzDrawerModule,
    NzModalModule,
    NzTableModule,
  ],
  templateUrl: './organizer-areas.html',
  styleUrl: './organizer-areas.scss',
})
export class OrganizerAreasComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly festivalYear = inject(FestivalYearService);
  readonly rows = signal<AreaRow[]>([]);
  readonly people = signal<Person[]>([]);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly year = signal<number | null>(null);
  readonly drawerWidth = 'min(100vw, 36rem)';
  editor: { id: number | null; input: Area & Assignment & { organizers: Contact[] } } | null = null;
  removing: AreaRow | null = null;
  confirmation = '';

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
      const result = await firstValueFrom(this.http.get<{ year: number; rows: AreaRow[] }>(endpoint));
      this.year.set(result.year);
      this.festivalYear.set(result.year);
      this.rows.set(result.rows);
    } catch (error) {
      this.rows.set([]);
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 409
          ? 'festivalBudget.noYear'
          : 'organizerAreas.loadError',
      );
    } finally {
      this.loading.set(false);
    }
  }

  readonly contactGroups = [
    { key: 'hagContacts', label: 'organizerAreas.hag' },
    { key: 'areaLeads', label: 'organizerAreas.lead' },
    { key: 'organizers', label: 'organizerAreas.organizers' },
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
    const { nameDanish = '', nameEnglish = null, subcategory = null, areaEmail = null } = row?.area ?? {};
    this.editor = {
      id: row?.area.id ?? null,
      input: {
        nameDanish,
        nameEnglish,
        subcategory,
        areaEmail,
        hagContacts: row?.assignment?.hagContacts.map(contact => ({ ...contact })) ?? [],
        areaLeads: row?.assignment?.areaLeads.map(contact => ({ ...contact })) ?? [],
        organizers: row?.assignment?.organizers?.map(contact => ({ ...contact })) ?? [],
        notes: row?.assignment?.notes ?? null,
      },
    };
    this.error.set('');
  }

  public closeEditor() {
    if (this.busy()) return;
    this.editor = null;
    this.error.set('');
  }

  public async saveArea() {
    const editor = this.editor;
    if (!editor || this.busy() || !this.year()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const { organizers, ...details } = editor.input;
      const organizerUserIds = organizers.flatMap(contact => (contact.userId === null ? [] : [contact.userId]));
      const input = { ...details, organizerUserIds, year: this.year() };
      await firstValueFrom(
        editor.id === null ? this.http.post(endpoint, input) : this.http.put(endpoint + '/' + editor.id, input),
      );
      this.editor = null;
      await this.refresh();
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 409
          ? 'organizerAreas.yearChanged'
          : 'organizerAreas.saveError',
      );
    } finally {
      this.busy.set(false);
    }
  }

  public beginRemoval(row: AreaRow) {
    this.removing = row;
    this.confirmation = '';
    this.error.set('');
  }

  public closeRemoval() {
    if (this.busy()) return;
    this.removing = null;
    this.error.set('');
  }

  public async removeArea() {
    const row = this.removing;
    if (!row?.canRemove || this.confirmation !== row.area.nameDanish || this.busy() || !this.year()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(
        this.http.post(endpoint + '/' + row.area.id + '/remove', {
          confirmation: this.confirmation,
          year: this.year(),
        }),
      );
      this.removing = null;
      await this.refresh();
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 409
          ? 'organizerAreas.removeBlocked'
          : 'organizerAreas.saveError',
      );
    } finally {
      this.busy.set(false);
    }
  }
}
