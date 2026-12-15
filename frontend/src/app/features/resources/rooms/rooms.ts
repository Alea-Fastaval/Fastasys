import { HttpClient } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Button, Drawer, Input, Select, Table } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import type { Room } from '@shared/types';
import { type RoomMap, mapForRoom, markerForRoom, roomForMarker, roomMaps } from './room-maps';

interface RoomDraft {
  readonly name: string;
  readonly location: string;
  readonly capacity: number | null;
  readonly description: string;
}
const emptyDraft: RoomDraft = { name: '', location: '', capacity: null, description: '' };

@Component({
  selector: 'app-rooms',
  imports: [Button, Drawer, FormsModule, Input, Select, Table, TranslatePipe],
  templateUrl: './rooms.html',
  styleUrl: './rooms.scss',
})
export class RoomsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);
  protected readonly rooms = signal<Room[]>([]);
  protected readonly maps = roomMaps;
  protected readonly mapOptions = roomMaps.map(map => ({ value: map.id, label: map.name }));
  protected readonly loading = signal(true);
  protected readonly loadFailed = signal(false);
  protected readonly query = signal('');
  protected readonly filter = signal<string | null>(null);
  protected readonly options = computed(() => [
    { value: null, label: this.i18n.translate('resources.roomMapAllSites') },
    ...roomMaps.map(map => ({ value: map.id, label: map.name })),
  ]);
  protected readonly filtered = computed(() => {
    const query = this.query().trim().toLocaleLowerCase();
    return this.rooms()
      .filter(
        room =>
          (!this.filter() || mapForRoom(room)?.id === this.filter()) &&
          (!query ||
            [room.name, room.location, room.description].some(value => value.toLocaleLowerCase().includes(query))),
      )
      .sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true }));
  });
  protected readonly selectedMap = signal<RoomMap | null>(null);
  protected readonly selectedPin = signal<string | null>(null);
  protected readonly activeRoom = computed(() => {
    const map = this.selectedMap();
    const pin = map?.pins.find(marker => marker.label === this.selectedPin());
    return map && pin ? roomForMarker(map, pin, this.rooms()) : undefined;
  });
  protected readonly zoom = signal(1);
  protected readonly draft = signal<RoomDraft | null>(null);
  protected readonly saving = signal(false);
  protected readonly saveFailed = signal(false);
  protected readonly created = signal(false);
  protected readonly validDraft = computed(() => {
    const draft = this.draft();
    return (
      !!draft?.name.trim() &&
      !!draft.location.trim() &&
      draft.capacity !== null &&
      Number.isInteger(draft.capacity) &&
      draft.capacity >= 0
    );
  });

  public ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.loadFailed.set(false);
    this.http.get<Room[]>('/api/rooms').subscribe({
      next: rooms => {
        this.rooms.set(rooms);
        this.loading.set(false);
      },
      error: () => {
        this.loadFailed.set(true);
        this.loading.set(false);
      },
    });
  }

  protected open(map: RoomMap, pin: string | null = null): void {
    this.selectedMap.set(map);
    this.selectedPin.set(pin);
    this.zoom.set(1);
  }

  protected mapPin(room: Room): { map: RoomMap; label: string } | null {
    const map = mapForRoom(room);
    const pin = map && markerForRoom(map, room);
    return map && pin && roomForMarker(map, pin, this.rooms())?.id === room.id ? { map, label: pin.label } : null;
  }

  protected changeMap(id: string | null): void {
    const map = roomMaps.find(candidate => candidate.id === id);
    if (map) this.open(map);
  }

  protected setCapacity(value: string | number | null): void {
    this.patchDraft({ capacity: value === '' || value === null ? null : Number(value) });
  }

  protected changeZoom(step: number): void {
    this.zoom.update(zoom => Math.min(3, Math.max(1, zoom + step)));
  }

  protected openCreate(): void {
    this.created.set(false);
    this.saveFailed.set(false);
    this.draft.set(emptyDraft);
  }

  protected closeCreate(): void {
    if (!this.saving()) this.draft.set(null);
  }

  protected patchDraft(patch: Partial<RoomDraft>): void {
    this.draft.update(draft => draft && { ...draft, ...patch });
  }

  protected create(): void {
    const draft = this.draft();
    if (!draft || !this.validDraft() || this.saving()) return;
    this.saving.set(true);
    this.saveFailed.set(false);
    this.http
      .post<Room>('/api/rooms', {
        name: draft.name.trim(),
        location: draft.location.trim(),
        capacity: draft.capacity,
        description: draft.description.trim(),
      })
      .subscribe({
        next: room => {
          this.rooms.update(rooms => [...rooms.filter(current => current.id !== room.id), room]);
          this.saving.set(false);
          this.draft.set(null);
          this.query.set('');
          this.filter.set(null);
          this.created.set(true);
        },
        error: () => {
          this.saveFailed.set(true);
          this.saving.set(false);
        },
      });
  }
}
