import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, effect, inject, OnInit, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { Badge, Button, Drawer, Icon, Input, Modal, Notifications, Select, Table } from '@shared/components';
import { AuthService, TranslationService } from '@shared/services';
import { map, Observable } from 'rxjs';
import { sleepCopy } from './sleep-planning-copy';
import {
  Assignment,
  assignmentKey,
  assignmentsByNight,
  CapacityConflict,
  capacityKey,
  choiceOf,
  choiceToAssignment,
  LodgingParticipant,
  LodgingRoom,
  LodgingSnapshot,
  nightsWithCompany,
  projectCapacity,
  RoomChoice,
} from './sleep-planning-model';
import { SleepPlanningStatus } from './sleep-planning-status';

const endpoint = '/api/lodging';
type Filter = 'special' | 'all' | 'groups' | 'conflicts';
type NoteKey = keyof typeof sleepCopy.da;
const noSnapshot: LodgingSnapshot = { nights: [], rooms: [], participants: [], assignments: [], conflicts: [] };

@Component({
  selector: 'app-sleep-planning',
  imports: [Badge, Button, Drawer, Icon, Input, Modal, FormsModule, Select, Table],
  templateUrl: './sleep-planning.html',
  styleUrl: './sleep-planning.scss',
})
export class SleepPlanningComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly i18n = inject(TranslationService);
  private readonly notifications = inject(Notifications);
  private readonly destroy = inject(DestroyRef);
  private readonly badge = inject(SleepPlanningStatus);
  private readonly route = inject(ActivatedRoute);
  private readonly queryFilter = toSignal(
    this.route.queryParamMap.pipe(
      map(query =>
        query.get('conflicts') === '1' ? 'conflicts' : query.get('tab') === 'stats' ? 'stats' : 'planning',
      ),
    ),
    { initialValue: 'planning' as const },
  );

  protected readonly mayEdit = computed(() => this.auth.hasPrivilege('lodging_edit') && !this.auth.accessPreview());
  protected readonly copy = computed(() => sleepCopy[this.i18n.currentLang()]);
  protected readonly snapshot = signal<LodgingSnapshot | null>(null);
  protected readonly data = computed(() => this.snapshot() ?? noSnapshot);
  protected readonly drafts = signal<Assignment[]>([]);
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly loadError = signal(false);
  protected readonly error = signal<NoteKey | null>(null);
  protected readonly serverConflicts = signal<CapacityConflict[]>([]);
  protected readonly selectedDate = signal('');
  protected readonly filter = signal<Filter>('special');
  protected readonly tab = signal<'planning' | 'statistics'>('planning');
  protected readonly search = signal('');
  protected readonly activeRoomId = signal<number | null>(null);
  protected readonly activeParticipantId = signal<number | null>(null);
  protected readonly shownNoteId = signal<number | null>(null);
  protected readonly reviewing = signal(false);
  protected readonly confirmingDefaults = signal(false);
  protected readonly groupSearch = signal('');
  protected readonly mergeTargetId = signal<number | null>(null);
  protected readonly groupRoomId = signal<number | null>(null);

  protected readonly savedAssignments = computed(() => assignmentsByNight(this.data().assignments));
  protected readonly effectiveAssignments = computed(() =>
    assignmentsByNight([...this.data().assignments, ...this.drafts()]),
  );
  protected readonly capacity = computed(() => projectCapacity(this.data(), this.drafts()));
  protected readonly roomCards = computed(() => this.capacity().filter(row => row.date === this.selectedDate()));
  protected readonly blockers = computed(() => this.capacity().filter(row => row.blocking));
  protected readonly conflicts = computed(() => this.capacity().filter(row => row.remaining < 0));
  protected readonly defaultsCount = computed(() =>
    this.data().participants.reduce(
      (total, person) =>
        person.age !== null &&
        person.age >= 15 &&
        person.groupId === null &&
        !person.notes?.trim() &&
        !person.signupNote?.trim() &&
        person.preferredRoomTypes.length === 1 &&
        person.preferredRoomTypes[0] === 'regular'
          ? total + person.requestedNights.filter(date => this.choice(person.id, date) === 'pending').length
          : total,
      0,
    ),
  );
  protected readonly defaultRoom = computed(() => this.data().rooms.find(room => room.isDefault && room.capacity > 0));
  protected readonly activeParticipant = computed(() =>
    this.data().participants.find(participant => participant.id === this.activeParticipantId()),
  );
  protected readonly roomNames = computed(() => new Map(this.data().rooms.map(room => [room.id, room.name])));
  protected readonly participantNames = computed(() => new Map(this.data().participants.map(p => [p.id, p.name])));
  protected readonly groupSizes = computed(() => {
    const groups = new Map<number, number>();
    for (const p of this.data().participants) {
      if (p.groupId !== null) groups.set(p.groupId, (groups.get(p.groupId) ?? 0) + 1);
    }
    return groups;
  });
  protected readonly groupMembers = computed(() => {
    const person = this.activeParticipant();
    if (!person || person.groupId === null) return [];
    return this.data().participants.filter(p => p.groupId === person.groupId);
  });
  protected readonly sharedNights = computed(() => nightsWithCompany(this.groupMembers(), this.data().nights));
  protected readonly groupOptions = computed(() =>
    this.roomOptions(
      this.groupMembers().filter(p => p.requestedNights.some(date => this.sharedNights().includes(date))),
      this.sharedNights(),
    ).flatMap(option => (typeof option.value === 'number' ? [{ ...option, value: option.value }] : [])),
  );
  protected readonly groupSearchResults = computed(() => {
    const term = this.searchTerm(this.groupSearch());
    if (!term) return [];
    const excluded = new Set([this.activeParticipantId(), ...this.groupMembers().map(p => p.id)]);
    return this.data()
      .participants.filter(p => !excluded.has(p.id) && this.matchesSearch(p, term))
      .slice(0, 7);
  });
  protected readonly nights = computed(() => this.data().nights.map(date => ({ date, label: this.nightLabel(date) })));
  protected readonly statisticsDates = computed(() => this.data().statisticsNights ?? this.data().nights);
  protected readonly savedStatisticsRows = computed(() =>
    projectCapacity({ ...this.data(), nights: this.statisticsDates() }, []),
  );
  protected readonly statisticsCapacity = computed(
    () => new Map(this.savedStatisticsRows().map(row => [capacityKey(row.room.id, row.date), row])),
  );
  protected readonly statisticsTotals = computed(() => {
    const assigned = new Map<string, number>();
    for (const row of this.savedStatisticsRows()) {
      assigned.set(row.date, (assigned.get(row.date) ?? 0) + row.saved);
    }
    return {
      assigned,
      capacity: this.data().rooms.reduce((sum, room) => sum + room.capacity, 0),
    };
  });
  protected readonly capacityKey = capacityKey;
  protected readonly filterChoices = computed(() => [
    { value: 'special' as const, label: this.copy().special },
    { value: 'all' as const, label: this.copy().all },
    { value: 'groups' as const, label: this.copy().groups },
    { value: 'conflicts' as const, label: this.copy().conflicts },
  ]);
  protected readonly participants = computed(() => {
    const term = this.searchTerm(this.search());
    const conflicts = new Set(this.conflicts().map(row => row.room.id + ':' + row.date));
    const data = this.data();
    const filter = this.filter();
    const activeRoom = this.activeRoomId();
    const activeDate = this.selectedDate();
    const effective = this.effectiveAssignments();
    return data.participants.filter(p => {
      if (term && !this.matchesSearch(p, term)) return false;
      const nights = new Set(p.requestedNights);
      if (filter === 'special') {
        return (
          p.preferredRoomTypes.some(type => type !== 'regular') &&
          p.requestedNights.some(date => choiceOf(this.savedAssignments().get(assignmentKey(p.id, date))) === 'pending')
        );
      }
      if (filter === 'groups') return p.groupId !== null;
      if (filter !== 'conflicts') return true;
      // Assignments orphaned from a revised signup are still visible during conflict recovery.
      for (const date of data.nights) nights.add(date);
      return [...nights].some(date => {
        const assignment = effective.get(assignmentKey(p.id, date));
        if (assignment?.roomId === null || assignment === undefined) return false;
        if (activeRoom !== null) return assignment.roomId === activeRoom && date === activeDate;
        return conflicts.has(assignment.roomId + ':' + date);
      });
    });
  });
  protected readonly invalidDraft = computed(() => {
    const roster = new Map(this.data().participants.map(participant => [participant.id, participant]));
    const rooms = this.roomNames();
    return this.drafts().some(change => {
      const person = roster.get(change.participantId);
      const isExisting = this.savedAssignments().has(assignmentKey(change.participantId, change.date));
      return (
        !person ||
        (!person.requestedNights.includes(change.date) && !(isExisting && change.state === 'pending')) ||
        (change.state === 'assigned' && (change.roomId === null || !rooms.has(change.roomId)))
      );
    });
  });
  protected readonly cannotSave = computed(
    () =>
      !this.mayEdit() ||
      this.saving() ||
      this.loading() ||
      this.drafts().length === 0 ||
      this.blockers().length > 0 ||
      this.serverConflicts().length > 0 ||
      this.invalidDraft(),
  );

  constructor() {
    effect(() => {
      if (this.queryFilter() === 'conflicts') {
        this.filter.set('conflicts');
        this.activeRoomId.set(null);
        this.tab.set('planning');
        const conflict = untracked(() => this.snapshot()?.conflicts[0]);
        if (conflict) this.selectedDate.set(conflict.date);
      } else if (this.queryFilter() === 'stats') {
        this.tab.set('statistics');
      }
    });
  }

  public ngOnInit(): void {
    this.refresh();
  }

  protected refresh(): void {
    if (this.loading() || this.saving()) return;
    this.loading.set(true);
    this.loadError.set(false);
    this.http
      .get<LodgingSnapshot>(endpoint)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: snapshot => {
          this.applySnapshot(snapshot);
          this.serverConflicts.set([]);
          this.loading.set(false);
        },
        error: () => {
          this.loadError.set(true);
          this.loading.set(false);
        },
      });
  }

  protected nightLabel(date: string): string {
    return new Intl.DateTimeFormat(this.i18n.currentLang() === 'da' ? 'da-DK' : 'en-GB', {
      weekday: 'short',
      day: 'numeric',
      month: 'numeric',
      timeZone: 'UTC',
    }).format(new Date(date + 'T12:00:00Z'));
  }

  protected occupancyPercentage(assigned: number, capacity: number): number {
    return capacity > 0 ? Math.max(0, Math.min(100, (100 * assigned) / capacity)) : assigned > 0 ? 100 : 0;
  }

  protected filterBy(value: Filter): void {
    this.activeRoomId.set(null);
    this.filter.set(value);
  }

  protected focusConflict(roomId: number, date: string): void {
    this.tab.set('planning');
    this.selectedDate.set(date);
    this.activeRoomId.set(roomId);
    this.filter.set('conflicts');
    this.search.set('');
  }

  protected wishes(participant: LodgingParticipant): string {
    const dictionary = this.copy();
    const categories: Record<string, string> = {
      regular: dictionary.standard,
      sober: dictionary.quiet,
      youth: dictionary.youth,
      organizer: dictionary.organizer,
      family: dictionary.family,
    };
    return participant.preferredRoomTypes.map(type => categories[type] ?? type).join(', ') || dictionary.noWishes;
  }

  protected displayChoice(choice: RoomChoice): string {
    return typeof choice === 'number' ? (this.roomNames().get(choice) ?? '#' + choice) : this.copy()[choice];
  }

  protected choice(participantId: number, date: string): RoomChoice {
    return choiceOf(this.effectiveAssignments().get(assignmentKey(participantId, date)));
  }

  protected isDraft(participantId: number): boolean {
    return this.drafts().some(draft => draft.participantId === participantId);
  }

  protected rowChoice(participant: LodgingParticipant): RoomChoice | 'mixed' {
    const choices = new Set(participant.requestedNights.map(date => this.choice(participant.id, date)));
    return choices.size > 1 ? 'mixed' : (choices.values().next().value ?? 'pending');
  }

  protected isPartiallyAssigned(participant: LodgingParticipant): boolean {
    const choices = participant.requestedNights.map(date => this.choice(participant.id, date));
    return choices.includes('pending') && choices.some(choice => choice !== 'pending');
  }

  protected noteLabel(participant: LodgingParticipant): string {
    return this.copy().showNotes + ': ' + participant.name;
  }

  protected selectPerson(participant: LodgingParticipant): void {
    this.activeParticipantId.set(participant.id);
    this.groupSearch.set('');
    this.groupRoomId.set(null);
    this.mergeTargetId.set(null);
  }

  protected closePerson(): void {
    this.activeParticipantId.set(null);
  }

  protected setAllRequested(participant: LodgingParticipant, choice: RoomChoice | null): void {
    if (choice === null) return;
    this.stage(participant.requestedNights.map(date => choiceToAssignment(participant.id, date, choice)));
  }

  protected setNight(participant: LodgingParticipant, date: string, choice: RoomChoice | null): void {
    if (choice === null || !participant.requestedNights.includes(date)) return;
    this.stage([choiceToAssignment(participant.id, date, choice)]);
  }

  protected removeChange(change: Assignment): void {
    if (this.saving()) return;
    this.drafts.update(changes =>
      changes.filter(item => item.participantId !== change.participantId || item.date !== change.date),
    );
    this.serverConflicts.set([]);
  }

  protected resetDraft(): void {
    if (this.saving()) return;
    this.drafts.set([]);
    this.serverConflicts.set([]);
    this.error.set(null);
    this.reviewing.set(false);
  }

  protected clearNight(person: LodgingParticipant, date: string): void {
    this.stage([choiceToAssignment(person.id, date, 'pending')]);
  }

  protected memberNights(person: LodgingParticipant): string {
    return person.requestedNights.map(date => this.nightLabel(date)).join(' · ');
  }

  protected sharedNightLabel(): string {
    return this.sharedNights()
      .map(date => this.nightLabel(date))
      .join(' · ');
  }

  protected before(change: Assignment): string {
    return this.displayChoice(choiceOf(this.savedAssignments().get(assignmentKey(change.participantId, change.date))));
  }

  protected inlineOptions(participant: LodgingParticipant) {
    return this.detailOptions(participant, participant.requestedNights);
  }

  protected detailOptions(participant: LodgingParticipant, dates: readonly string[]) {
    const current = new Set(
      dates.flatMap(date => {
        const choice = this.choice(participant.id, date);
        return typeof choice === 'number' ? [choice] : [];
      }),
    );
    return this.roomOptions([participant], dates, current);
  }

  protected buildGroup(target: LodgingParticipant): void {
    const active = this.activeParticipant();
    if (!active || target.id === active.id || !this.mayEdit() || this.saving()) return;
    if (target.groupId !== null && active.groupId !== null && target.groupId !== active.groupId) {
      this.mergeTargetId.set(target.id);
      return;
    }
    this.linkGroup(active.id, target.id, false);
  }

  protected confirmMerge(): void {
    const active = this.activeParticipant();
    const target = this.mergeTargetId();
    if (active && target !== null) this.linkGroup(active.id, target, true);
  }

  protected unlink(member: LodgingParticipant): void {
    if (!this.mayEdit() || this.saving()) return;
    this.mutate(this.http.delete<LodgingSnapshot>(endpoint + '/groups/members/' + member.id), 'groupLinkFailed', false);
  }

  protected selectGroupRoom(roomId: number | null): void {
    this.groupRoomId.set(roomId);
  }

  protected stageGroup(): void {
    const roomId = this.groupRoomId();
    if (roomId === null || !this.groupOptions().some(option => option.value === roomId && !option.disabled)) return;
    const shared = this.sharedNights();
    this.stage(
      this.groupMembers().flatMap(member =>
        shared
          .filter(date => member.requestedNights.includes(date))
          .map(date => choiceToAssignment(member.id, date, roomId)),
      ),
    );
  }

  protected applyDefaults(): void {
    if (!this.mayEdit() || !this.defaultRoom() || this.saving() || this.drafts().length) return;
    this.mutate(this.http.post<LodgingSnapshot>(endpoint + '/defaults', {}), 'failed', false);
    this.confirmingDefaults.set(false);
  }

  protected save(): void {
    if (this.cannotSave()) return;
    this.mutate(this.http.put<LodgingSnapshot>(endpoint + '/assignments', { changes: this.drafts() }), 'failed', true);
  }

  protected showConflictSummary(): void {
    const first = this.blockers()[0];
    if (!first) return;
    this.reviewing.set(false);
    this.focusConflict(first.room.id, first.date);
  }

  private applySnapshot(snapshot: LodgingSnapshot): void {
    this.snapshot.set(snapshot);
    this.badge.conflictCount.set(snapshot.conflicts.length);
    if (!snapshot.nights.includes(this.selectedDate())) {
      const firstConflict = this.queryFilter() === 'conflicts' ? snapshot.conflicts[0]?.date : undefined;
      this.selectedDate.set(firstConflict ?? snapshot.nights[0] ?? '');
    }
  }

  private stage(values: readonly Assignment[]): void {
    if (!this.mayEdit() || this.saving() || this.loading()) return;
    this.serverConflicts.set([]);
    this.error.set(null);
    const baseline = this.savedAssignments();
    this.drafts.update(previous => {
      const map = assignmentsByNight(previous);
      for (const change of values) {
        const key = assignmentKey(change.participantId, change.date);
        if (choiceOf(baseline.get(key)) === choiceOf(change)) map.delete(key);
        else map.set(key, change);
      }
      return [...map.values()];
    });
  }

  private linkGroup(participantId: number, targetId: number, allowMerge: boolean): void {
    if (!this.mayEdit() || this.saving()) return;
    this.mutate(
      this.http.post<LodgingSnapshot>(endpoint + '/groups', { participantIds: [participantId, targetId], allowMerge }),
      'groupLinkFailed',
      false,
    );
    this.mergeTargetId.set(null);
    this.groupSearch.set('');
  }

  private mutate(request: Observable<LodgingSnapshot>, failure: NoteKey, clearDraft: boolean): void {
    this.saving.set(true);
    this.error.set(null);
    request.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: snapshot => {
        this.applySnapshot(snapshot);
        if (clearDraft) {
          this.drafts.set([]);
          this.reviewing.set(false);
        }
        this.serverConflicts.set([]);
        this.saving.set(false);
        this.notifications.success(this.copy().savedSuccess);
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        const payload = error.error as { code?: string; conflicts?: CapacityConflict[] } | null;
        if (error.status === 409 && payload?.code === 'capacity_conflict') {
          this.serverConflicts.set(payload.conflicts ?? []);
          this.error.set('serverConflict');
        } else if (error.status === 400 && payload?.code === 'room_type_not_eligible') {
          this.error.set('ineligibleRoom');
        } else if (
          error.status === 400 &&
          (payload?.code === 'night_not_requested' || payload?.code === 'room_not_available')
        ) {
          this.error.set('invalidDraft');
        } else {
          this.error.set(failure);
        }
      },
    });
  }

  private roomOptions(
    participants: readonly LodgingParticipant[],
    dates: readonly string[],
    current: ReadonlySet<number> = new Set(),
  ) {
    const roomList = this.data().rooms;
    const common = (room: LodgingRoom) => room.capacity > 0 && participants.every(p => this.canAssignRoom(p, room));
    const remaining = new Map(this.capacity().map(row => [row.room.id + ':' + row.date, row.remaining]));
    const outsideWishes = (room: LodgingRoom) =>
      participants.some(p => p.preferredRoomTypes.length > 0 && !p.preferredRoomTypes.includes(room.roomType ?? ''));
    const roomOptions = roomList
      .filter(room => current.has(room.id) || common(room))
      .sort(
        (a, b) =>
          Number(common(b)) - Number(common(a)) ||
          Number(outsideWishes(a)) - Number(outsideWishes(b)) ||
          a.name.localeCompare(b.name, this.i18n.currentLang()),
      )
      .map(room => {
        const relevant = dates.filter(date => participants.some(p => p.requestedNights.includes(date)));
        const free = relevant.length
          ? Math.min(...relevant.map(date => remaining.get(room.id + ':' + date) ?? 0))
          : null;
        return {
          value: room.id,
          disabled: !common(room),
          label:
            room.name +
            (outsideWishes(room) ? ' · ' + this.copy().outsideWishes : '') +
            (free === null ? '' : ' · ' + (free < 0 ? -free + ' ' + this.copy().over : free + ' ' + this.copy().left)),
        };
      });
    return participants.length === 1
      ? [
          { value: 'pending' as const, label: this.copy().pending },
          ...roomOptions,
          { value: 'notStaying' as const, label: this.copy().notStaying },
        ]
      : roomOptions;
  }

  private canAssignRoom(participant: LodgingParticipant, room: LodgingRoom): boolean {
    const type = room.roomType ?? '';
    if (participant.age !== null && participant.age < 15) return type === 'family';
    return (
      type === 'regular' || participant.preferredRoomTypes.length === 0 || participant.preferredRoomTypes.includes(type)
    );
  }

  private matchesSearch(participant: LodgingParticipant, term: string): boolean {
    return participant.id.toString().startsWith(term) || this.searchTerm(participant.name).includes(term);
  }

  private searchTerm(value: string): string {
    return value.trim().replace(/^#/, '').toLocaleLowerCase(this.i18n.currentLang());
  }
}
