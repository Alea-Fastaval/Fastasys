import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, OnDestroy, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import { Button, Drawer, Icon, Input, Select, Table } from '@shared/components';
import { ButtonControl } from '../../../shared/components/button/button-control';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import type { Room } from '@shared/types';
import { ROOM_EDIT, ROOM_MAP_EDIT, ROOM_VIEW_PRIVILEGES } from '@shared/types/room-privileges';
import {
  type MarkerPosition,
  type RoomMap,
  type RoomMapSnapshot,
  mapForRoom,
  markerPositions,
  movePosition,
  roomPinDragStarted,
  roomForMarker,
  roomMaps,
} from './room-maps';

export const roomViewGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(...ROOM_VIEW_PRIVILEGES) || inject(Router).createUrlTree(['/']);

const MAPS_API = '/api/room-maps';

interface MapPoint {
  readonly id: string;
  readonly label: string;
  readonly room?: Room;
  readonly pin?: MarkerPosition;
}

interface RoomDraft {
  readonly name: string;
  readonly location: string;
  readonly capacity: number | null;
  readonly description: string;
}
const emptyDraft: RoomDraft = { name: '', location: '', capacity: null, description: '' };

@Component({
  selector: 'app-rooms',
  imports: [Button, ButtonControl, Drawer, FormsModule, Icon, Input, Select, Table, TranslatePipe],
  templateUrl: './rooms.html',
  styleUrl: './rooms.scss',
})
export class RoomsComponent implements OnInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  protected readonly mayEditRooms = computed(() => this.auth.hasPrivilege(ROOM_EDIT));
  protected readonly mayEditMaps = computed(() => this.auth.hasPrivilege(ROOM_MAP_EDIT));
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
  protected readonly selectedPointId = signal<string | null>(null);
  protected readonly hoveredPointId = signal<string | null>(null);
  private readonly mapViewport = viewChild<ElementRef<HTMLElement>>('mapViewport');
  private readonly mapImage = viewChild<ElementRef<HTMLElement>>('mapImage');
  private readonly snapshots = signal<RoomMapSnapshot[]>([]);
  protected readonly mapDataReady = signal(false);
  protected readonly mapError = signal<string | null>(null);
  protected readonly mapSaved = signal<string | null>(null);
  protected readonly mapBusy = signal(false);
  protected readonly images = signal<Record<string, { version: string; url: string }>>({});
  protected readonly positionsDraft = signal<readonly MarkerPosition[] | null>(null);
  protected readonly pendingImage = signal<File | null>(null);
  private drag: { pointerId: number; pin: MarkerPosition; startX: number; startY: number; moved: boolean } | null =
    null;
  private disposed = false;
  protected readonly savedPositions = computed(() => {
    const map = this.selectedMap();
    return map ? markerPositions(map, this.snapshot(map.id)) : [];
  });
  protected readonly pins = computed(() => {
    const map = this.selectedMap();
    if (!map) return [];
    return (this.positionsDraft() ?? this.savedPositions())
      .map(position => {
        const room = this.pinnedRoom(map, position);
        return { ...position, room, label: room?.name ?? position.id };
      })
      .filter(pin => !pin.id.startsWith('room:') || !!pin.room);
  });
  protected readonly points = computed<readonly MapPoint[]>(() => {
    const map = this.selectedMap();
    if (!map) return [];
    const pins = this.pins();
    const boundRooms = new Set(pins.map(pin => pin.room?.id));
    const places = pins.map(pin => ({ id: pin.id, label: pin.label, room: pin.room, pin }));
    const unplaced = this.rooms()
      .filter(room => mapForRoom(room)?.id === map.id && !boundRooms.has(room.id))
      .map(room => ({ id: `room:${room.id}`, label: room.name, room }));
    return [...places, ...unplaced].sort((a, b) => a.label.localeCompare(b.label, undefined, { numeric: true }));
  });
  protected readonly pointOptions = computed(() => this.points().map(p => ({ value: p.id, label: p.label })));
  protected readonly activePoint = computed(() => this.points().find(p => p.id === this.selectedPointId()));
  protected readonly changed = computed(
    () => JSON.stringify(this.positionsDraft()) !== JSON.stringify(this.savedPositions()),
  );
  protected readonly zoom = signal(1);
  protected readonly draft = signal<RoomDraft | null>(null);
  protected readonly editingId = signal<number | null>(null);
  protected readonly deleteTarget = signal<Room | null>(null);
  protected readonly saving = signal(false);
  protected readonly saveFailed = signal(false);
  protected readonly deleteError = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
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
    this.loadMaps();
  }

  public ngOnDestroy(): void {
    this.disposed = true;
    Object.values(this.images()).forEach(image => URL.revokeObjectURL(image.url));
  }

  protected loadMaps(): void {
    this.mapError.set(null);
    this.http.get<RoomMapSnapshot[]>(MAPS_API).subscribe({
      next: maps => {
        this.snapshots.set(maps);
        this.mapDataReady.set(true);
        maps.forEach(map => this.loadImage(map));
      },
      error: () => this.mapError.set('resources.roomMapReadFailed'),
    });
  }

  protected snapshot(id: string): RoomMapSnapshot | undefined {
    return this.snapshots().find(map => map.id === id);
  }

  protected imagePath(map: RoomMap): string | null {
    if (!this.snapshot(map.id)?.hasCustomImage) return map.path;
    return this.images()[map.id]?.url ?? null;
  }

  private loadImage(map: RoomMapSnapshot): void {
    const version = map.imageVersion;
    if (!version || this.images()[map.id]?.version === version) return;
    this.http.get(`${MAPS_API}/${map.id}/image?v=${encodeURIComponent(version)}`, { responseType: 'blob' }).subscribe({
      next: blob => {
        if (this.disposed || this.snapshot(map.id)?.imageVersion !== version) return;
        const previous = this.images()[map.id];
        const url = URL.createObjectURL(blob);
        this.images.update(images => ({ ...images, [map.id]: { url, version } }));
        if (previous) URL.revokeObjectURL(previous.url);
      },
      error: () => this.mapError.set('resources.roomMapReadFailed'),
    });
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
    this.selectedPointId.set(pin);
    this.hoveredPointId.set(null);
    this.zoom.set(1);
    this.pendingImage.set(null);
    this.mapSaved.set(null);
    this.notice.set(null);
  }

  protected closeMap(): void {
    this.selectedMap.set(null);
    this.pendingImage.set(null);
  }

  private pinnedRoom(map: RoomMap, pin: MarkerPosition): Room | undefined {
    if (pin.id.startsWith('room:')) {
      const room = this.rooms().find(room => `room:${room.id}` === pin.id);
      return room && mapForRoom(room)?.id === map.id ? room : undefined;
    }
    const reference = map.pins.find(marker => marker.label === pin.id);
    return reference && roomForMarker(map, reference, this.rooms());
  }

  protected mapPin(room: Room): { map: RoomMap; label: string } | null {
    const map = mapForRoom(room);
    if (!map) return null;
    const pin = markerPositions(map, this.snapshot(map.id)).find(pin => this.pinnedRoom(map, pin)?.id === room.id);
    return pin ? { map, label: pin.id } : null;
  }

  protected changeMap(id: string | null): void {
    const map = roomMaps.find(candidate => candidate.id === id);
    if (map) this.open(map);
  }

  protected editMarkers(): void {
    this.mapError.set(null);
    this.mapSaved.set(null);
    this.pendingImage.set(null);
    this.positionsDraft.set(this.savedPositions());
  }

  protected cancelMarkers(): void {
    this.drag = null;
    this.positionsDraft.set(null);
    this.mapError.set(null);
  }

  protected choosePoint(id: string | null, reveal = false): void {
    if (this.selectedPointId() !== id) this.notice.set(null);
    this.selectedPointId.set(id);
    this.hoveredPointId.set(null);
    const pin = reveal ? this.activePoint()?.pin : undefined;
    const viewport = this.mapViewport()?.nativeElement;
    const image = this.mapImage()?.nativeElement;
    if (!pin || !viewport || !image) return;
    const left = pin.x * image.clientWidth;
    const top = pin.y * image.clientHeight;
    if (
      left < viewport.scrollLeft + 28 ||
      left > viewport.scrollLeft + viewport.clientWidth - 28 ||
      top < viewport.scrollTop + 40 ||
      top > viewport.scrollTop + viewport.clientHeight - 40
    ) {
      viewport.scrollTo({ left: left - viewport.clientWidth / 2, top: top - viewport.clientHeight / 2 });
    }
  }

  protected previewPoint(id: string, preview: boolean): void {
    if (preview) this.hoveredPointId.set(id);
    else if (this.hoveredPointId() === id) this.hoveredPointId.set(null);
  }

  protected addMarker(): void {
    const point = this.activePoint();
    if (!point?.room || point.pin || this.mapBusy()) return;
    const { id } = point;
    this.positionsDraft.update(pins => pins && [...pins.filter(pin => pin.id !== id), { id, x: 0.5, y: 0.5 }]);
    this.choosePoint(id, true);
  }

  protected startDrag(event: PointerEvent, pin: MarkerPosition): void {
    if (!this.positionsDraft() || this.mapBusy() || !event.isPrimary || event.button !== 0) return;
    this.choosePoint(pin.id);
    this.drag = { pointerId: event.pointerId, pin, startX: event.clientX, startY: event.clientY, moved: false };
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
  }

  protected dragMarker(event: PointerEvent, image: HTMLElement): void {
    if (this.drag?.pointerId !== event.pointerId) return;
    if (!this.drag.moved && !roomPinDragStarted(event.clientX - this.drag.startX, event.clientY - this.drag.startY))
      return;
    this.drag.moved = true;
    const { width, height } = image.getBoundingClientRect();
    if (width > 0 && height > 0)
      this.moveMarker(
        this.drag.pin.id,
        this.drag.pin.x + (event.clientX - this.drag.startX) / width,
        this.drag.pin.y + (event.clientY - this.drag.startY) / height,
      );
  }

  protected endDrag(event: PointerEvent, reset = false): void {
    if (this.drag?.pointerId !== event.pointerId) return;
    const { pin, moved } = this.drag;
    this.drag = null;
    if (reset && moved) this.moveMarker(pin.id, pin.x, pin.y);
  }

  protected nudgeMarker(event: KeyboardEvent, pin: MarkerPosition): void {
    if (!this.positionsDraft() || this.mapBusy()) return;
    const step = event.shiftKey ? 0.02 : 0.005;
    const directions: Record<string, readonly [number, number]> = {
      ArrowLeft: [-step, 0],
      ArrowRight: [step, 0],
      ArrowUp: [0, -step],
      ArrowDown: [0, step],
    };
    const delta = directions[event.key];
    if (!delta) return;
    event.preventDefault();
    this.selectedPointId.set(pin.id);
    this.moveMarker(pin.id, pin.x + delta[0], pin.y + delta[1]);
  }

  private moveMarker(id: string, x: number, y: number): void {
    this.positionsDraft.update(pins => pins && movePosition(id, x, y, pins));
  }

  protected saveMarkers(): void {
    const map = this.selectedMap();
    const draft = this.positionsDraft();
    if (!map || !draft || !this.changed() || this.mapBusy()) return;
    const markers = draft.filter(pin => !pin.id.startsWith('room:') || this.pinnedRoom(map, pin));
    this.mapBusy.set(true);
    this.mapError.set(null);
    this.http
      .put<RoomMapSnapshot>(`${MAPS_API}/${map.id}/markers`, {
        version: this.snapshot(map.id)?.version ?? null,
        markers,
      })
      .subscribe({
        next: saved => {
          this.applySnapshot(saved);
          this.cancelMarkers();
          this.mapSaved.set('resources.roomMapMarkersSaved');
        },
        error: (error: unknown) => this.mapWriteFailed(error),
      });
  }

  protected chooseImage(input: HTMLInputElement): void {
    this.mapError.set(null);
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    if (!['image/png', 'image/jpeg'].includes(file.type) || !file.size || file.size > 8 * 1024 * 1024) {
      this.pendingImage.set(null);
      this.mapError.set('resources.roomMapFileInvalid');
      return;
    }
    this.pendingImage.set(file);
  }

  protected replaceImage(): void {
    const map = this.selectedMap();
    const file = this.pendingImage();
    if (!map || !file || this.mapBusy() || this.positionsDraft()) return;
    const data = new FormData();
    data.append('image', file);
    const version = this.snapshot(map.id)?.version;
    if (version) data.append('version', version);
    this.mapBusy.set(true);
    this.mapError.set(null);
    this.http.put<RoomMapSnapshot>(`${MAPS_API}/${map.id}/image`, data).subscribe({
      next: saved => {
        this.applySnapshot(saved);
        this.pendingImage.set(null);
        this.mapSaved.set('resources.roomMapImageSaved');
      },
      error: (error: unknown) => this.mapWriteFailed(error),
    });
  }

  private applySnapshot(saved: RoomMapSnapshot): void {
    this.snapshots.update(maps => [...maps.filter(map => map.id !== saved.id), saved]);
    this.loadImage(saved);
    this.mapBusy.set(false);
  }

  private mapWriteFailed(error: unknown): void {
    this.mapBusy.set(false);
    this.mapError.set(
      error instanceof HttpErrorResponse && error.status === 409
        ? 'resources.roomMapConflict'
        : 'resources.roomMapWriteFailed',
    );
  }

  protected setCapacity(value: string | number | null): void {
    this.patchDraft({ capacity: value === '' || value === null ? null : Number(value) });
  }

  protected changeZoom(step: number): void {
    this.zoom.update(zoom => Math.min(3, Math.max(1, zoom + step)));
  }

  protected openCreate(): void {
    this.notice.set(null);
    this.editingId.set(null);
    this.saveFailed.set(false);
    this.draft.set(emptyDraft);
  }

  protected openEdit(room: Room): void {
    this.notice.set(null);
    this.saveFailed.set(false);
    this.editingId.set(room.id);
    this.draft.set({
      name: room.name,
      location: room.location,
      capacity: room.capacity,
      description: room.description,
    });
  }

  protected closeCreate(): void {
    if (!this.saving()) this.draft.set(null);
  }

  protected patchDraft(patch: Partial<RoomDraft>): void {
    this.draft.update(draft => draft && { ...draft, ...patch });
  }

  protected saveRoom(): void {
    const draft = this.draft();
    if (!draft || !this.validDraft() || this.saving()) return;
    this.saving.set(true);
    this.saveFailed.set(false);
    const id = this.editingId();
    const data = {
      name: draft.name.trim(),
      location: draft.location.trim(),
      capacity: draft.capacity,
      description: draft.description.trim(),
    };
    const request =
      id === null ? this.http.post<Room>('/api/rooms', data) : this.http.put<Room>(`/api/rooms/${id}`, data);
    request.subscribe({
      next: room => {
        this.rooms.update(rooms => [...rooms.filter(current => current.id !== room.id), room]);
        this.saving.set(false);
        this.draft.set(null);
        if (id === null) {
          this.query.set('');
          this.filter.set(null);
        } else if (this.selectedMap()) {
          this.choosePoint(this.points().find(point => point.room?.id === room.id)?.id ?? null);
        }
        this.notice.set(id === null ? 'resources.roomCreated' : 'resources.roomUpdated');
      },
      error: () => {
        this.saveFailed.set(true);
        this.saving.set(false);
      },
    });
  }

  protected confirmDelete(room: Room): void {
    this.notice.set(null);
    this.deleteError.set(null);
    this.deleteTarget.set(room);
  }

  protected closeDelete(): void {
    if (!this.saving()) this.deleteTarget.set(null);
  }

  protected deleteRoom(): void {
    const room = this.deleteTarget();
    if (!room || this.saving()) return;
    this.saving.set(true);
    this.deleteError.set(null);
    this.http.delete(`/api/rooms/${room.id}`).subscribe({
      next: () => {
        this.rooms.update(rooms => rooms.filter(current => current.id !== room.id));
        this.saving.set(false);
        this.deleteTarget.set(null);
        this.notice.set('resources.roomDeleted');
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        this.deleteError.set(error.status === 409 ? 'resources.roomInUse' : 'resources.roomDeleteFailed');
      },
    });
  }
}
