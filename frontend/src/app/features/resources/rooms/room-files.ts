import { DOCUMENT, NgTemplateOutlet } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, input, OnInit, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Button, Icon, Modal, Notifications } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';

interface RoomAttachment {
  readonly id: string;
  readonly fileName: string;
  readonly contentType: string;
  readonly size: number;
  readonly updatedAt: string;
}

interface FileDraft {
  readonly file: File;
  readonly replaces: RoomAttachment | null;
  readonly preview: string | null;
}

@Component({
  selector: 'app-room-files',
  imports: [Button, Icon, Modal, NgTemplateOutlet, TranslatePipe],
  templateUrl: './room-files.html',
  styleUrl: './room-files.scss',
})
export class RoomFiles implements OnInit {
  readonly roomId = input.required<number>();
  readonly mayEdit = input(false);
  readonly photoCountChange = output<number>();
  readonly overlayBusy = output<boolean>();

  private readonly http = inject(HttpClient);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private readonly notifications = inject(Notifications);
  private readonly base = computed(() => `/api/rooms/${this.roomId()}/attachments`);

  protected readonly files = signal<RoomAttachment[]>([]);
  protected readonly previews = signal<Record<string, string>>({});
  protected readonly photos = computed(() => this.files().filter(file => this.isPhoto(file)));
  protected readonly documents = computed(() => this.files().filter(file => !this.isPhoto(file)));
  protected readonly busy = signal(false);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);
  protected readonly draft = signal<FileDraft | null>(null);
  protected readonly removeTarget = signal<RoomAttachment | null>(null);
  protected readonly error = signal<string | null>(null);
  private replaceTarget: RoomAttachment | null = null;

  constructor() {
    this.destroyRef.onDestroy(() => {
      Object.values(this.previews()).forEach(url => URL.revokeObjectURL(url));
      const draft = this.draft();
      if (draft?.preview) URL.revokeObjectURL(draft.preview);
    });
  }

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.http
      .get<RoomAttachment[]>(this.base())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: files => {
          this.files.set(files);
          const photos = this.photos();
          this.photoCountChange.emit(photos.length);
          for (const id of Object.keys(this.previews())) {
            if (!photos.some(file => file.id === id)) this.clearPreview(id);
          }
          photos.slice(0, 8).forEach(file => this.loadPreview(file));
          this.loading.set(false);
        },
        error: () => {
          this.loading.set(false);
          this.failed.set(true);
        },
      });
  }

  protected choose(input: HTMLInputElement, replaces: RoomAttachment | null = null): void {
    if (!this.mayEdit() || this.busy() || this.draft()) return;
    this.replaceTarget = replaces;
    input.click();
  }

  protected selected(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file || this.busy() || !this.mayEdit()) return;
    this.cancelDraft();
    if (file.size === 0 || file.size > 8 * 1024 * 1024 || !/\.(?:png|jpe?g|pdf|txt)$/i.test(file.name)) {
      this.error.set('resources.roomFilesUnsupported');
      return;
    }
    const preview = /\.(?:png|jpe?g)$/i.test(file.name) ? URL.createObjectURL(file) : null;
    this.draft.set({ file, replaces: this.replaceTarget, preview });
    this.overlayBusy.emit(true);
  }

  protected cancelDraft(): void {
    if (this.busy()) return;
    const draft = this.draft();
    if (draft?.preview) URL.revokeObjectURL(draft.preview);
    this.draft.set(null);
    this.error.set(null);
    this.overlayBusy.emit(!!this.removeTarget());
  }

  protected save(): void {
    const draft = this.draft();
    if (!draft || this.busy() || !this.mayEdit()) return;
    const body = new FormData();
    body.set('file', draft.file);
    this.setBusy(true);
    this.error.set(null);
    const request = draft.replaces
      ? this.http.put<RoomAttachment>(`${this.base()}/${draft.replaces.id}`, body)
      : this.http.post<RoomAttachment>(this.base(), body);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: saved => {
        this.setBusy(false);
        this.cancelDraft();
        this.clearPreview(saved.id);
        this.load();
        this.notifications.showTranslated('success', 'resources.roomFilesSaved');
      },
      error: () => {
        this.setBusy(false);
        this.error.set('resources.roomFilesUploadFailed');
      },
    });
  }

  protected askRemove(file: RoomAttachment): void {
    if (!this.mayEdit() || this.busy() || this.draft()) return;
    this.error.set(null);
    this.removeTarget.set(file);
    this.overlayBusy.emit(true);
  }

  protected cancelRemove(): void {
    if (this.busy()) return;
    this.removeTarget.set(null);
    this.overlayBusy.emit(!!this.draft());
    this.error.set(null);
  }

  protected remove(): void {
    const target = this.removeTarget();
    if (!target || this.busy() || !this.mayEdit()) return;
    this.setBusy(true);
    this.error.set(null);
    this.http
      .delete(`${this.base()}/${target.id}`)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.setBusy(false);
          this.cancelRemove();
          this.load();
          this.notifications.showTranslated('success', 'resources.roomFilesDeleted');
        },
        error: () => {
          this.setBusy(false);
          this.error.set('resources.roomFilesDeleteFailed');
        },
      });
  }

  protected download(file: RoomAttachment): void {
    this.http
      .get(`${this.base()}/${file.id}/content`, { responseType: 'blob' })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: blob => {
          const url = URL.createObjectURL(blob);
          const link = this.document.createElement('a');
          link.href = url;
          link.download = file.fileName;
          link.click();
          setTimeout(() => URL.revokeObjectURL(url), 1000);
        },
        error: () => this.notifications.showTranslated('error', 'resources.roomFilesDownloadFailed'),
      });
  }

  protected formatSize(size: number): string {
    return size < 1024 ? `${size} B` : `${Math.ceil(size / 1024)} KB`;
  }

  private isPhoto(file: RoomAttachment): boolean {
    return file.contentType === 'image/png' || file.contentType === 'image/jpeg';
  }

  private setBusy(busy: boolean): void {
    this.busy.set(busy);
    this.overlayBusy.emit(busy || !!this.removeTarget() || !!this.draft());
  }

  private clearPreview(id: string): void {
    const url = this.previews()[id];
    if (!url) return;
    URL.revokeObjectURL(url);
    this.previews.update(current => Object.fromEntries(Object.entries(current).filter(([fileId]) => fileId !== id)));
  }

  private loadPreview(file: RoomAttachment): void {
    if (this.previews()[file.id]) return;
    this.http
      .get(`${this.base()}/${file.id}/content`, { responseType: 'blob' })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: blob => {
          if (!this.files().some(current => current.id === file.id && current.updatedAt === file.updatedAt)) return;
          const previous = this.previews()[file.id];
          if (previous) URL.revokeObjectURL(previous);
          this.previews.update(previews => ({ ...previews, [file.id]: URL.createObjectURL(blob) }));
        },
        error: () => {
          // A failed thumbnail leaves the named attachment and its explicit download action available.
        },
      });
  }
}
