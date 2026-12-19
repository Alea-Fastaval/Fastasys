import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  OnDestroy,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, CanActivateFn, ParamMap, Router, UrlTree } from '@angular/router';
import {
  Button,
  Checkbox,
  Drawer,
  Icon,
  Input,
  Modal,
  Notifications,
  Select,
  Table,
  Tabs,
  Tooltip,
} from '@shared/components';
import { ButtonControl } from '../../../shared/components/button/button-control';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import type { Room as CatalogRoom } from '@shared/types';
import { LODGING_VIEW } from '@shared/types/module-privileges';
import { SleepPlanningStatus } from '../../participants/sleep-planning/sleep-planning-status';
import { ROOM_EDIT, ROOM_MAP_EDIT, ROOM_VIEW_PRIVILEGES } from '@shared/types/room-privileges';
import {
  type MarkerPosition,
  type RoomMap,
  type RoomMapSnapshot,
  type RoomMarker,
  mapForLocation,
  mapForRoom,
  markerPositions,
  movePosition,
  roomMarkers,
  roomPinDragStarted,
  roomForMarker,
  roomMaps,
} from './room-maps';
import { RoomAttributeCatalog } from './room-attribute-catalog';
import { RoomDetails } from './room-details';
import { RoomPhotoWalk } from './room-photo-walk';
import { RoomUsage } from './room-usage';
import { RoomMapPan } from './room-map-pan';
import type { RoomAttributeDefinition, RoomAttributeValue } from './room-attributes';

type Room = CatalogRoom & {
  readonly attributes?: readonly RoomAttributeValue[];
  readonly allowsSleeping?: boolean;
  readonly sleepingCapacity?: number | null;
  readonly isBookable?: boolean;
  readonly photoCount?: number;
  readonly lodgingRoomType?: string | null;
  readonly isDefaultLodgingRoom?: boolean;
};
type AttributeDraft = Readonly<Partial<Record<number, RoomAttributeValue['value'] | null>>>;

export const roomViewGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(...ROOM_VIEW_PRIVILEGES) || inject(Router).createUrlTree(['/']);

const MAPS_API = '/api/room-maps';
const ATTRIBUTES_API = '/api/room-attributes';
const MAX_ROOM_CAPACITY = 9999;

interface RoomCapacityConflict {
  readonly date: string;
  readonly assigned: number;
  readonly capacity: number;
  readonly over: number;
}

const lodgingCategories = ['', 'regular', 'sober', 'youth', 'organizer', 'family'] as const;

interface RoomDraft {
  readonly name: string;
  readonly location: string;
  readonly capacity: number | null;
  readonly sleepingCapacity: number | null;
  readonly lodgingRoomType: string;
  readonly isDefaultLodgingRoom: boolean;
  readonly isBookable: boolean;
  readonly description: string;
  readonly attributes: AttributeDraft;
}
const emptyDraft: RoomDraft = {
  name: '',
  location: roomMaps[0].name,
  capacity: 0,
  sleepingCapacity: null,
  lodgingRoomType: '',
  isDefaultLodgingRoom: false,
  isBookable: true,
  description: '',
  attributes: {},
};

@Component({
  selector: 'app-rooms',
  imports: [
    Button,
    ButtonControl,
    Checkbox,
    Drawer,
    FormsModule,
    Icon,
    Input,
    Modal,
    RoomAttributeCatalog,
    RoomDetails,
    RoomMapPan,
    RoomPhotoWalk,
    RoomUsage,
    Select,
    Table,
    Tabs,
    Tooltip,
    TranslatePipe,
  ],
  templateUrl: './rooms.html',
  styleUrl: './rooms.scss',
})
export class RoomsComponent implements OnInit, OnDestroy {
  private readonly http = inject(HttpClient);
  private readonly lodgingStatus = inject(SleepPlanningStatus);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private linkRoomId: number | null = null;
  private readonly auth = inject(AuthService);
  protected readonly mayEditRooms = computed(() => this.auth.hasPrivilege(ROOM_EDIT));
  protected readonly mayEditMaps = computed(() => this.auth.hasPrivilege(ROOM_MAP_EDIT));
  private readonly i18n = inject(TranslationService);
  private readonly notifications = inject(Notifications);
  protected readonly rooms = signal<Room[]>([]);
  protected readonly maps = roomMaps;
  protected readonly mapOptions = computed(() =>
    roomMaps.map(map => ({ value: map.id, label: this.i18n.translate(map.siteLabelKey) })),
  );
  protected readonly loading = signal(true);
  protected readonly loadFailed = signal(false);
  protected readonly query = signal('');
  protected readonly bookableOnly = signal(false);
  protected readonly filter = signal<string | null>(null);
  protected readonly options = computed(() => [
    { value: null, label: this.i18n.translate('resources.roomMapAllSites') },
    ...roomMaps.map(map => ({ value: map.id, label: map.name })),
  ]);
  protected readonly filtered = computed(() => {
    const query = this.query().trim().toLocaleLowerCase();
    const site = this.filter();
    const bookableOnly = this.bookableOnly();
    const attributes = query ? this.tableAttributeValues() : null;
    return this.rooms()
      .filter(room => {
        const venue = mapForRoom(room);
        if (site && venue?.id !== site) return false;
        if (bookableOnly && !this.isRoomBookable(room)) return false;
        if (!query) return true;
        const values = [
          room.name,
          room.description,
          room.location,
          this.roomLocationLabel(room, venue),
          room.capacity,
          this.roomSleepingCapacity(room),
          this.i18n.translate(this.isRoomBookable(room) ? 'resources.roomBookable' : 'resources.roomNotBookable'),
          ...(attributes?.get(room.id)?.values() ?? []),
        ];
        return values.some(value => value != null && String(value).toLocaleLowerCase().includes(query));
      })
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
  protected readonly pendingImage = signal<{ readonly file: File; readonly url: string } | null>(null);
  private drag: { pointerId: number; pin: RoomMarker<Room>; startX: number; startY: number; moved: boolean } | null =
    null;
  private disposed = false;
  protected readonly savedPositions = computed(() => {
    const map = this.selectedMap();
    return map ? markerPositions(map, this.snapshot(map.id)) : [];
  });
  protected readonly pins = computed(() => {
    const map = this.selectedMap();
    return map ? roomMarkers(map, this.rooms(), this.positionsDraft() ?? this.savedPositions()) : [];
  });
  protected readonly points = computed(() =>
    [...this.pins()].sort((a, b) => a.label.localeCompare(b.label, undefined, { numeric: true })),
  );
  protected readonly pointOptions = computed(() => this.points().map(p => ({ value: p.id, label: p.label })));
  protected readonly activePoint = computed(() => this.points().find(p => p.id === this.selectedPointId()));
  protected readonly changed = computed(
    () => JSON.stringify(this.positionsDraft()) !== JSON.stringify(this.savedPositions()),
  );
  protected readonly zoom = signal(1);
  protected readonly definitions = signal<RoomAttributeDefinition[] | null>(null);
  protected readonly definitionsFailed = signal(false);
  protected readonly editingDefinitions = signal(false);
  protected readonly yesNo = computed(() => [
    { value: true, label: this.i18n.translate('resources.roomAttributeYes') },
    { value: false, label: this.i18n.translate('resources.roomAttributeNo') },
  ]);
  private readonly definitionById = computed(() => new Map(this.definitions()?.map(def => [def.id, def])));
  protected readonly tableAttributes = computed(() =>
    [...(this.definitions() ?? [])].sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true })),
  );
  protected readonly tableAttributeValues = computed(
    () =>
      new Map(
        this.rooms().map(room => [
          room.id,
          new Map(this.readAttributes(room).map(attribute => [attribute.id, attribute.value])),
        ]),
      ),
  );

  protected readonly usedDropdownOptions = computed(() => {
    const byDefinition = new Map<number, Map<string, Room[]>>();
    for (const room of this.rooms()) {
      for (const { definitionId, value } of room.attributes ?? []) {
        if (typeof value !== 'string' || this.definitionById().get(definitionId)?.type !== 'dropdown') continue;
        const byOption = byDefinition.get(definitionId) ?? new Map<string, Room[]>();
        const assigned = byOption.get(value) ?? [];
        assigned.push(room);
        byOption.set(value, assigned);
        byDefinition.set(definitionId, byOption);
      }
    }
    return new Map(
      [...byDefinition].map(([definitionId, byOption]) => [
        definitionId,
        new Map(
          [...byOption].map(([optionId, rooms]) => {
            const counts = new Map<string, number>();
            for (const room of rooms) counts.set(room.name, (counts.get(room.name) ?? 0) + 1);
            const names = rooms
              .map(room =>
                (counts.get(room.name) ?? 0) > 1 && room.location ? `${room.name} (${room.location})` : room.name,
              )
              .sort((a, b) => a.localeCompare(b, undefined, { numeric: true }));
            return [optionId, names];
          }),
        ),
      ]),
    );
  });
  protected readonly detailsId = signal<number | null>(null);
  protected readonly detailsOverlay = signal(false);
  protected readonly detailsRoom = computed(() => this.rooms().find(room => room.id === this.detailsId()));
  protected readonly photoWalkOpen = signal(false);
  protected readonly photoNavigationLocked = signal(false);
  protected readonly photoRooms = computed(() => {
    const site = this.filter();
    return this.rooms()
      .filter(room => !site || mapForRoom(room)?.id === site)
      .map(room => ({
        id: room.id,
        name: room.name,
        location: this.roomLocationLabel(room, mapForRoom(room)),
        photoCount: room.photoCount ?? 0,
      }))
      .sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true }));
  });

  protected readonly draft = signal<RoomDraft | null>(null);
  protected readonly maxRoomCapacity = MAX_ROOM_CAPACITY;
  protected readonly draftSite = computed(() => mapForLocation(this.draft()?.location ?? '')?.id ?? null);
  protected readonly invalidCapacity = computed(() => {
    const draft = this.draft();
    if (!draft) return false;
    return (
      (draft.capacity !== null && !this.roomCapacityValid(draft.capacity)) ||
      (draft.sleepingCapacity !== null && !this.roomCapacityValid(draft.sleepingCapacity))
    );
  });
  protected readonly sleepingStatisticsLink = this.router.createUrlTree(['/participants/overnight'], {
    queryParams: { tab: 'stats' },
  });
  protected readonly mayViewLodging = computed(() => this.auth.hasPrivilege(...LODGING_VIEW));
  protected readonly lodgingTypes = computed(() =>
    lodgingCategories.map(value => ({
      value,
      label: this.i18n.translate('resources.roomLodgingTypes.' + (value || 'none')),
    })),
  );
  protected readonly roomCapacityImpact = signal<{
    readonly conflicts: readonly RoomCapacityConflict[];
    readonly token: string | null;
  } | null>(null);

  protected changeLodgingRoomType(value: string | null): void {
    this.patchDraft({ lodgingRoomType: value ?? '', ...(value !== 'regular' ? { isDefaultLodgingRoom: false } : {}) });
  }

  protected readonly editingId = signal<number | null>(null);
  protected readonly editingRoom = computed(() => {
    const id = this.editingId();
    return id === null ? undefined : this.rooms().find(room => room.id === id);
  });
  protected readonly deleteTarget = signal<Room | null>(null);
  protected readonly saving = signal(false);
  protected readonly deleteError = signal<string | null>(null);
  protected readonly attributeLimitExceeded = computed(() => Object.keys(this.draft()?.attributes ?? {}).length > 64);
  protected readonly validDraft = computed(() => {
    const draft = this.draft();
    return (
      !!draft?.name.trim() &&
      !!this.draftSite() &&
      this.roomCapacityValid(draft.capacity) &&
      (draft.sleepingCapacity === null || this.roomCapacityValid(draft.sleepingCapacity)) &&
      !this.attributeLimitExceeded() &&
      (this.definitions() ?? []).every(def => this.validAttribute(def, draft.attributes[def.id]))
    );
  });

  public ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(params => this.applyMapUrl(params));
    this.load();
    this.loadMaps();
    this.loadDefinitions();
  }

  public ngOnDestroy(): void {
    this.disposed = true;
    this.discardImagePreview();
    Object.values(this.images()).forEach(image => URL.revokeObjectURL(image.url));
  }

  protected loadMaps(): void {
    this.mapError.set(null);
    this.http.get<RoomMapSnapshot[]>(MAPS_API).subscribe({
      next: maps => {
        this.snapshots.set(maps);
        this.restoreLinkedPoint();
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

  protected previewImagePath(map: RoomMap): string | null {
    return this.pendingImage()?.url ?? this.imagePath(map);
  }

  protected discardImagePreview(): void {
    const preview = this.pendingImage();
    if (preview) URL.revokeObjectURL(preview.url);
    this.pendingImage.set(null);
  }

  protected previewImageFailed(url: string): void {
    if (url !== this.pendingImage()?.url) return;
    this.discardImagePreview();
    this.mapError.set('resources.roomMapFileInvalid');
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
        this.restoreLinkedPoint();
        this.loading.set(false);
      },
      error: () => {
        this.loadFailed.set(true);
        this.loading.set(false);
      },
    });
  }

  protected mapUrl(map: RoomMap | null, roomId: number | null = null): UrlTree {
    return this.router.createUrlTree([], {
      relativeTo: this.route,
      queryParams: { map: map?.id ?? null, room: roomId },
      queryParamsHandling: 'merge',
    });
  }

  private applyMapUrl(params: ParamMap): void {
    const map = roomMaps.find(candidate => candidate.id === params.get('map')) ?? null;
    const rawRoom = params.get('room');
    const roomId = rawRoom && /^[1-9]\d*$/.test(rawRoom) ? Number(rawRoom) : null;
    const previousRoom = this.linkRoomId;
    this.linkRoomId = roomId !== null && Number.isSafeInteger(roomId) ? roomId : null;
    if (map?.id !== this.selectedMap()?.id) {
      this.selectedMap.set(map);
      this.selectedPointId.set(null);
      this.hoveredPointId.set(null);
      this.positionsDraft.set(null);
      this.drag = null;
      this.zoom.set(1);
      this.discardImagePreview();
      this.mapSaved.set(null);
    }
    if (!map || (previousRoom !== this.linkRoomId && this.linkRoomId === null)) this.setSelectedPoint(null);
    else this.restoreLinkedPoint();
  }

  private restoreLinkedPoint(): void {
    if (this.linkRoomId === null) return;
    const point = this.points().find(candidate => candidate.room?.id === this.linkRoomId);
    if (point && point.id !== this.selectedPointId()) {
      this.setSelectedPoint(point.id);
      this.revealSelectedPoint();
    } else if (!point) {
      this.setSelectedPoint(null);
    }
  }

  protected closeMap(): void {
    void this.router.navigateByUrl(this.mapUrl(null));
  }

  private pinnedRoom(map: RoomMap, pin: MarkerPosition): Room | undefined {
    if (pin.id.startsWith('room:')) {
      const room = this.rooms().find(room => `room:${room.id}` === pin.id);
      return room && mapForRoom(room)?.id === map.id ? room : undefined;
    }
    const reference = map.pins.find(marker => marker.label === pin.id);
    return reference && roomForMarker(map, reference, this.rooms());
  }

  protected readonly venueMapFor = mapForRoom;

  protected roomLocationLabel(room: Room, venue: RoomMap | undefined): string {
    return venue ? this.i18n.translate(venue.siteLabelKey) : room.location;
  }

  protected isRoomBookable(room: Room): boolean {
    return room.isBookable ?? true;
  }

  protected roomSleepingCapacity(room: Room): number | null {
    return room.allowsSleeping ? (room.sleepingCapacity ?? null) : null;
  }

  protected changeMap(id: string | null): void {
    const map = roomMaps.find(candidate => candidate.id === id);
    if (map) void this.router.navigateByUrl(this.mapUrl(map));
  }

  protected editMarkers(): void {
    this.mapError.set(null);
    this.mapSaved.set(null);
    this.discardImagePreview();
    this.positionsDraft.set(this.savedPositions());
  }

  protected cancelMarkers(): void {
    this.drag = null;
    this.positionsDraft.set(null);
    this.mapError.set(null);
  }

  protected choosePoint(id: string | null, reveal = false): void {
    this.setSelectedPoint(id);
    const map = this.selectedMap();
    const roomId = this.activePoint()?.room?.id ?? null;
    if (map && roomId !== this.linkRoomId) {
      void this.router.navigateByUrl(this.mapUrl(map, roomId), { replaceUrl: true });
    }
    if (reveal) this.revealSelectedPoint();
  }

  private setSelectedPoint(id: string | null): void {
    this.selectedPointId.set(id);
    this.hoveredPointId.set(null);
  }

  protected revealSelectedPoint(): void {
    const pin = this.activePoint();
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

  protected startDrag(event: PointerEvent, pin: RoomMarker<Room>): void {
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
    if (reset && moved) {
      if (pin.unplaced) this.positionsDraft.update(pins => pins?.filter(p => p.id !== pin.id) ?? null);
      else this.moveMarker(pin.id, pin.x, pin.y);
    }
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
    this.choosePoint(pin.id);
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
          this.notifications.showTranslated('success', 'resources.roomMapMarkersSaved');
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
      this.discardImagePreview();
      this.mapError.set('resources.roomMapFileInvalid');
      return;
    }
    this.discardImagePreview();
    this.mapSaved.set(null);
    this.pendingImage.set({ file, url: URL.createObjectURL(file) });
  }

  protected replaceImage(): void {
    const map = this.selectedMap();
    const preview = this.pendingImage();
    if (!map || !preview || this.mapBusy() || this.positionsDraft()) return;
    const data = new FormData();
    data.append('image', preview.file);
    const version = this.snapshot(map.id)?.version;
    if (version) data.append('version', version);
    this.mapBusy.set(true);
    this.mapError.set(null);
    this.http.put<RoomMapSnapshot>(`${MAPS_API}/${map.id}/image`, data).subscribe({
      next: saved => {
        if (this.disposed) return;
        const imageVersion = saved.imageVersion;
        if (imageVersion) {
          const previous = this.images()[map.id];
          this.images.update(images => ({ ...images, [map.id]: { url: preview.url, version: imageVersion } }));
          if (previous) URL.revokeObjectURL(previous.url);
          this.pendingImage.set(null); // The saved image now owns this object URL.
        } else {
          this.discardImagePreview();
        }
        this.applySnapshot(saved);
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

  protected changeDraftSite(id: string | null): void {
    this.patchDraft({ location: roomMaps.find(map => map.id === id)?.name ?? '' });
  }

  private roomCapacityValid(value: number | null): boolean {
    return value !== null && Number.isInteger(value) && value >= 0 && value <= MAX_ROOM_CAPACITY;
  }

  protected changeZoom(step: number): void {
    this.zoom.update(zoom => Math.min(3, Math.max(1, zoom + step)));
  }

  protected loadDefinitions(): void {
    this.definitionsFailed.set(false);
    this.http.get<RoomAttributeDefinition[]>(ATTRIBUTES_API).subscribe({
      next: definitions => this.definitions.set(definitions),
      error: () => this.definitionsFailed.set(true),
    });
  }

  protected readAttributes(room: Room): {
    readonly id: number;
    readonly name: string;
    readonly value: string;
    readonly type: RoomAttributeDefinition['type'];
  }[] {
    return (room.attributes ?? []).flatMap(({ definitionId, value }) => {
      const definition = this.definitionById().get(definitionId);
      if (!definition) return [];
      const formatted =
        definition.type === 'dropdown'
          ? definition.options.find(option => option.id === value)?.label
          : typeof value === 'boolean'
            ? this.i18n.translate(value ? 'resources.roomAttributeYes' : 'resources.roomAttributeNo')
            : String(value);
      return formatted === undefined
        ? []
        : [{ id: definitionId, name: definition.name, value: formatted, type: definition.type }];
    });
  }

  protected enableAttribute(definition: RoomAttributeDefinition, enabled: boolean): void {
    this.changeAttribute(definition.id, enabled ? (definition.type === 'boolean' ? true : null) : undefined);
  }

  protected changeAttribute(id: number, value: RoomAttributeValue['value'] | null | undefined): void {
    const draft = this.draft();
    if (!draft) return;
    const attributes =
      value === undefined
        ? Object.fromEntries(Object.entries(draft.attributes).filter(([key]) => Number(key) !== id))
        : { ...draft.attributes, [id]: value };
    this.patchDraft({ attributes });
  }

  protected booleanAttribute(value: AttributeDraft[number]): boolean | null {
    return typeof value === 'boolean' ? value : null;
  }

  protected stringAttribute(value: AttributeDraft[number]): string | null {
    return typeof value === 'string' ? value : null;
  }

  protected dropdownOptions(definition: RoomAttributeDefinition) {
    return definition.options.map(option => ({ value: option.id, label: option.label }));
  }

  protected changeIntegerAttribute(id: number, value: string | number | null): void {
    this.changeAttribute(id, value === '' || value === null ? null : Number(value));
  }

  private validAttribute(definition: RoomAttributeDefinition, value: AttributeDraft[number]): boolean {
    if (value === undefined) return true;
    switch (definition.type) {
      case 'boolean':
        return typeof value === 'boolean';
      case 'integer':
        return typeof value === 'number' && Number.isInteger(value) && value >= 0 && value <= 2147483647;
      case 'text':
      case 'longText':
        return (
          typeof value === 'string' &&
          value.trim().length > 0 &&
          value.trim().length <= (definition.type === 'text' ? 240 : 4000)
        );
      case 'dropdown':
        return definition.options.some(option => option.id === value);
    }
  }

  protected openDetails(room: Room): void {
    this.detailsOverlay.set(false);
    this.detailsId.set(room.id);
  }

  protected closeDetails(): void {
    if (!this.detailsOverlay()) this.detailsId.set(null);
  }

  protected closePhotoWalk(): void {
    if (!this.photoNavigationLocked()) this.photoWalkOpen.set(false);
  }

  protected updatePhotoCount(roomId: number, count?: number): void {
    this.rooms.update(rooms =>
      rooms.map(room => (room.id === roomId ? { ...room, photoCount: count ?? (room.photoCount ?? 0) + 1 } : room)),
    );
  }

  protected openCreate(): void {
    this.editingId.set(null);
    this.draft.set(emptyDraft);
  }

  protected openEdit(room: Room): void {
    this.detailsOverlay.set(false);
    this.detailsId.set(null);
    this.editingId.set(room.id);
    this.draft.set({
      name: room.name,
      location: room.location,
      capacity: room.capacity,
      sleepingCapacity: this.roomSleepingCapacity(room),
      lodgingRoomType: room.lodgingRoomType ?? '',
      isDefaultLodgingRoom: room.isDefaultLodgingRoom ?? false,
      isBookable: this.isRoomBookable(room),
      description: room.description,
      attributes: Object.fromEntries((room.attributes ?? []).map(a => [a.definitionId, a.value])),
    });
  }

  protected closeCreate(): void {
    if (!this.saving() && !this.roomCapacityImpact()) this.draft.set(null);
  }

  protected patchDraft(patch: Partial<RoomDraft>): void {
    if (this.saving() || this.roomCapacityImpact()) return;
    this.draft.update(draft => draft && { ...draft, ...patch });
  }

  protected saveRoom(): void {
    const draft = this.draft();
    if (!draft || !this.validDraft() || this.saving() || this.roomCapacityImpact()) return;
    const id = this.editingId();
    const original = this.editingRoom();
    if (id === null || !original || (draft.sleepingCapacity ?? 0) >= (this.roomSleepingCapacity(original) ?? 0)) {
      this.persistRoom(draft, id);
      return;
    }
    this.saving.set(true);
    this.http
      .get<readonly RoomCapacityConflict[]>(`/api/rooms/${id}/lodging-impact`, {
        params: { sleepingCapacity: draft.sleepingCapacity ?? 0 },
        observe: 'response',
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.saving.set(false);
          if (result.body?.length) {
            this.roomCapacityImpact.set({
              conflicts: result.body,
              token: result.headers.get('X-Lodging-Impact-Token'),
            });
          } else {
            this.persistRoom(draft, id);
          }
        },
        error: () => {
          this.saving.set(false);
          this.notifications.showTranslated('error', 'resources.roomLodgingImpactFailed');
        },
      });
  }

  protected cancelCapacityChange(): void {
    if (!this.saving()) this.roomCapacityImpact.set(null);
  }

  protected confirmCapacityChange(): void {
    const draft = this.draft();
    const impact = this.roomCapacityImpact();
    if (!draft || !impact || !this.validDraft() || this.saving()) return;
    this.persistRoom(draft, this.editingId(), impact.token ?? undefined);
  }

  private persistRoom(draft: RoomDraft, id: number | null, lodgingImpactToken?: string): void {
    this.saving.set(true);
    const activeLodging = (draft.sleepingCapacity ?? 0) > 0;
    const data = {
      name: draft.name.trim(),
      location: draft.location.trim(),
      capacity: draft.capacity,
      allowsSleeping: draft.sleepingCapacity !== null,
      sleepingCapacity: draft.sleepingCapacity,
      lodgingRoomType: activeLodging ? draft.lodgingRoomType : '',
      isDefaultLodgingRoom: activeLodging && draft.lodgingRoomType === 'regular' && draft.isDefaultLodgingRoom,
      lodgingImpactToken,
      isBookable: draft.isBookable,
      description: draft.description.trim(),
      attributes:
        this.definitions() === null
          ? undefined
          : Object.entries(draft.attributes).flatMap(([id, value]) =>
              value === undefined || value === null
                ? []
                : [{ definitionId: Number(id), value: typeof value === 'string' ? value.trim() : value }],
            ),
    };
    const request =
      id === null ? this.http.post<Room>('/api/rooms', data) : this.http.put<Room>(`/api/rooms/${id}`, data);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: room => {
        this.roomCapacityImpact.set(null);
        this.lodgingStatus.requestRefresh();
        this.rooms.update(rooms => [...rooms.filter(current => current.id !== room.id), room]);
        this.saving.set(false);
        this.draft.set(null);
        if (id === null) {
          this.query.set('');
          this.filter.set(null);
        } else if (this.selectedMap()) {
          this.choosePoint(this.points().find(point => point.room?.id === room.id)?.id ?? null);
        }
        this.notifications.showTranslated('success', id === null ? 'resources.roomCreated' : 'resources.roomUpdated');
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        const impact = error.error as {
          code?: string;
          conflicts?: RoomCapacityConflict[];
          impactToken?: string;
        } | null;
        if (
          error.status === 409 &&
          impact?.code === 'lodging_capacity_confirmation_required' &&
          impact.conflicts?.length
        ) {
          this.roomCapacityImpact.set({ conflicts: impact.conflicts, token: impact.impactToken ?? null });
          return;
        }
        this.notifications.showTranslated('error', 'resources.roomSaveFailed');
      },
    });
  }

  protected confirmDelete(room: Room): void {
    if (!this.mayEditRooms() || this.saving()) return;
    this.deleteError.set(null);
    this.deleteTarget.set(room);
  }

  protected closeDelete(): void {
    if (!this.saving()) this.deleteTarget.set(null);
  }

  protected deleteRoom(): void {
    const room = this.deleteTarget();
    if (!room || !this.mayEditRooms() || this.saving()) return;
    this.saving.set(true);
    this.deleteError.set(null);
    this.http.delete(`/api/rooms/${room.id}`).subscribe({
      next: () => {
        this.lodgingStatus.requestRefresh();
        const deletedSelectedRoom = this.activePoint()?.room?.id === room.id || this.linkRoomId === room.id;
        this.rooms.update(rooms => rooms.filter(current => current.id !== room.id));
        if (this.editingId() === room.id) {
          this.draft.set(null);
          this.editingId.set(null);
        }
        if (deletedSelectedRoom) this.choosePoint(null);
        this.saving.set(false);
        this.deleteTarget.set(null);
        this.notifications.showTranslated('success', 'resources.roomDeleted');
      },
      error: (error: HttpErrorResponse) => {
        this.saving.set(false);
        this.deleteError.set(error.status === 409 ? 'resources.roomInUse' : 'resources.roomDeleteFailed');
      },
    });
  }
}
