import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Button, Checkbox, Select } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';

export interface PhotoWalkRoom {
  readonly id: number;
  readonly name: string;
  readonly location: string;
  readonly photoCount: number;
}

interface PhotoDraft {
  readonly file: File;
  readonly fileName: string;
  readonly room: PhotoWalkRoom;
  readonly url: string;
}

const maxFileSize = 8 * 1024 * 1024;

@Component({
  selector: 'app-room-photo-walk',
  imports: [Button, Checkbox, Select, TranslatePipe],
  templateUrl: './room-photo-walk.html',
  styleUrl: './room-photo-walk.scss',
})
export class RoomPhotoWalk {
  readonly rooms = input.required<readonly PhotoWalkRoom[]>();
  readonly photoSaved = output<{ roomId: number }>();
  readonly navigationLocked = output<boolean>();

  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly i18n = inject(TranslationService);
  private readonly savedRoomIds = signal<ReadonlySet<number>>(new Set());
  private readonly queueIds = signal<readonly number[] | null>(null);
  private readonly selectedId = signal<number | null>(null);
  private pickerRoomId: number | null = null;

  protected readonly location = signal<string | null>(null);
  protected readonly missingOnly = signal(true);
  protected readonly complete = signal(false);
  protected readonly draft = signal<PhotoDraft | null>(null);
  protected readonly previewReady = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly locations = computed(() => {
    const locations = [
      ...new Set(
        this.rooms()
          .map(room => room.location)
          .filter(Boolean),
      ),
    ].sort((a, b) => a.localeCompare(b, this.i18n.currentLang(), { numeric: true }));
    return [
      { value: null, label: this.i18n.translate('resources.roomPhotoAllLocations') },
      ...locations.map(location => ({ value: location, label: location })),
    ];
  });
  private readonly eligible = computed(() =>
    this.rooms()
      .filter(
        room =>
          (this.location() === null || room.location === this.location()) &&
          (!this.missingOnly() || (room.photoCount === 0 && !this.savedRoomIds().has(room.id))),
      )
      .sort(
        (a, b) =>
          a.location.localeCompare(b.location, this.i18n.currentLang()) ||
          a.name.localeCompare(b.name, this.i18n.currentLang(), { numeric: true }) ||
          a.id - b.id,
      ),
  );
  protected readonly roomOptions = computed(() =>
    this.eligible().map(room => ({
      value: room.id,
      label: this.location() === null && room.location ? `${room.name} · ${room.location}` : room.name,
    })),
  );
  private readonly queue = computed(() => this.queueIds() ?? this.eligible().map(room => room.id));
  protected readonly room = computed(() => {
    if (this.complete()) return null;
    const draft = this.draft();
    if (draft) return draft.room;
    const eligible = new Map(this.eligible().map(room => [room.id, room]));
    const selected = this.selectedId();
    const queue = this.queue();
    if (selected !== null && queue.includes(selected) && eligible.has(selected)) return eligible.get(selected) ?? null;
    const first = queue.find(id => eligible.has(id));
    return first === undefined ? null : (eligible.get(first) ?? null);
  });
  protected readonly position = computed(() => this.queue().indexOf(this.room()?.id ?? -1) + 1);
  protected readonly total = computed(() => this.queue().length);
  protected readonly progressText = computed(() =>
    this.i18n.translate('resources.roomPhotoProgress', {
      position: String(this.position()),
      total: String(this.total()),
    }),
  );
  protected readonly canRestart = computed(() => this.eligible().length > 0);
  protected readonly canPrevious = computed(() => this.findAdjacent(-1) !== undefined);
  protected readonly locked = computed(() => this.saving() || this.draft() !== null);

  constructor() {
    this.destroy.onDestroy(() => {
      const draft = this.draft();
      if (draft) URL.revokeObjectURL(draft.url);
    });
  }

  protected changeLocation(location: string | null): void {
    if (this.locked()) return;
    this.location.set(location);
    this.restart();
  }

  protected changeMissing(missing: boolean): void {
    if (this.locked()) return;
    this.missingOnly.set(missing);
    this.restart();
  }

  protected jumpToRoom(id: number | null): void {
    if (this.locked() || id === null || !this.eligible().some(room => room.id === id)) return;
    this.rememberQueue();
    this.selectNext(id, 1);
  }

  protected restart(): void {
    if (this.locked()) return;
    this.pickerRoomId = null;
    this.queueIds.set(null);
    this.selectedId.set(null);
    this.complete.set(false);
    this.error.set(null);
  }

  protected beginPicker(input: HTMLInputElement): void {
    const room = this.room();
    if (!room || this.locked()) return;
    this.rememberQueue();
    this.pickerRoomId = room.id;
    input.click();
  }

  protected photoChosen(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    const target = this.pickerRoomId;
    this.pickerRoomId = null;
    const room = this.room();
    if (!file || !room || room.id !== target || this.locked()) return;

    this.error.set(null);
    if (file.size > maxFileSize) {
      this.error.set('resources.roomPhotoTooLarge');
      return;
    }

    const extension = /\.(png|jpe?g)$/i.exec(file.name)?.[1]?.toLowerCase();
    const png = file.type === 'image/png' || (!file.type && extension === 'png');
    const jpeg = file.type === 'image/jpeg' || (!file.type && (extension === 'jpg' || extension === 'jpeg'));
    if (!file.size || (!png && !jpeg)) {
      this.error.set('resources.roomPhotoInvalid');
      return;
    }

    const suitableExtension = png ? extension === 'png' : extension === 'jpg' || extension === 'jpeg';
    const fileName =
      suitableExtension && file.name.length <= 180 && !/[\r\n]/.test(file.name)
        ? file.name
        : `room-${room.id}.${png ? 'png' : 'jpg'}`;
    this.previewReady.set(false);
    this.draft.set({ file, fileName, room, url: URL.createObjectURL(file) });
    this.navigationLocked.emit(true);
  }

  protected checkPreview(image: HTMLImageElement): void {
    const { naturalWidth, naturalHeight } = image;
    if (naturalWidth > 8000 || naturalHeight > 8000 || naturalWidth * naturalHeight > 32_000_000) {
      this.rejectPreview('resources.roomPhotoDimensions');
    } else {
      this.previewReady.set(naturalWidth > 0 && naturalHeight > 0);
    }
  }

  protected rejectPreview(message: string): void {
    if (this.saving()) return;
    this.clearDraft();
    this.error.set(message);
  }

  protected discard(): void {
    if (this.saving()) return;
    this.clearDraft();
    this.error.set(null);
  }

  protected move(direction: -1 | 1): void {
    if (this.locked() || !this.room()) return;
    this.rememberQueue();
    this.selectNext(this.findAdjacent(direction), direction);
  }

  protected saveAndNext(): void {
    const draft = this.draft();
    if (!draft || !this.previewReady() || this.saving()) return;
    const form = new FormData();
    form.append('file', draft.file, draft.fileName);
    this.saving.set(true);
    this.error.set(null);

    this.http
      .post(`/api/rooms/${draft.room.id}/attachments`, form)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          const nextRoom = this.findAdjacent(1);
          this.savedRoomIds.update(saved => new Set([...saved, draft.room.id]));
          this.saving.set(false);
          this.clearDraft();
          const remaining = this.missingOnly() ? this.eligible()[0]?.id : undefined;
          this.selectNext(nextRoom ?? remaining, 1);
          this.photoSaved.emit({ roomId: draft.room.id });
        },
        error: (error: unknown) => {
          this.saving.set(false);
          const status = error instanceof HttpErrorResponse ? error.status : null;
          this.error.set(
            status === 413
              ? 'resources.roomPhotoTooLarge'
              : status === 400
                ? 'resources.roomPhotoInvalid'
                : 'resources.roomPhotoSaveFailed',
          );
        },
      });
  }

  private rememberQueue(): void {
    if (this.queueIds() === null) this.queueIds.set(this.queue());
  }

  private findAdjacent(direction: -1 | 1): number | undefined {
    const room = this.room();
    if (!room) return undefined;
    const queue = this.queue();
    const index = queue.indexOf(room.id);
    if (index < 0) return undefined;

    const available = new Set(this.eligible().map(room => room.id));
    for (let i = index + direction; i >= 0 && i < queue.length; i += direction) {
      if (available.has(queue[i])) return queue[i];
    }
    return undefined;
  }

  private selectNext(id: number | undefined, direction: -1 | 1): void {
    if (id === undefined && direction === -1) return;
    this.pickerRoomId = null;
    this.selectedId.set(id ?? null);
    this.complete.set(id === undefined);
    this.error.set(null);
  }

  private clearDraft(): void {
    const draft = this.draft();
    this.draft.set(null);
    this.previewReady.set(false);
    if (draft) {
      URL.revokeObjectURL(draft.url);
      this.navigationLocked.emit(false);
    }
  }
}
