import { WearApi } from '../wear-api';
import { Component, OnDestroy, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { CreateWearImageDto, WearImage } from '@shared/types';
import { NotificationOutlet, Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';

// The largest image the API takes (ImageFiles.MaxBytes)
export const MAX_IMAGE_BYTES = 10 * 1024 * 1024;

// Why an upload failed, as a key under wear.messages. A request too large for the API is refused with 413 before
// it is read.
export function uploadErrorKey(err: HttpErrorResponse): string {
  if (err.status === 413) return 'tooLarge';
  const reason = String(err.error?.reason ?? '');
  return ['notImage', 'nameTaken', 'tooLarge'].includes(reason) ? reason : 'uploadFailed';
}

// The file as a data URL, for the API
export function readAsDataUrl(file: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result as string);
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(file);
  });
}

// The previous system wear/upload-image ("Upload billede til wear"): "Vælg billede" and "Upload". After an upload it says
// "Billedet {navn} blev uploaded." and shows the image. The previous system's messages are kept, "the previous system" included. An image over
// 10 MB is refused before it is sent (the previous system had no limit of its own).
@Component({
  selector: 'app-wear-image-upload',
  imports: [NotificationOutlet, Button, Card, TranslatePipe],
  templateUrl: './wear-image-upload.html',
  styleUrl: './wear-image-upload.scss',
})
export class WearImageUploadComponent implements OnDestroy {
  private readonly wearApi = inject(WearApi);

  public readonly file = signal<File | null>(null);
  public readonly busy = signal(false);
  public readonly uploaded = signal<WearImage | null>(null);
  public readonly imageUrl = signal<string | null>(null);
  public readonly errorKey = signal<string | null>(null);

  public ngOnDestroy(): void {
    this.revoke();
  }

  public choose(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.file.set(input.files?.[0] ?? null);
  }

  public async upload(): Promise<void> {
    const file = this.file();
    if (!file || this.busy()) return;

    this.errorKey.set(null);
    if (file.size > MAX_IMAGE_BYTES) {
      this.fail('tooLarge');
      return;
    }

    this.busy.set(true);
    let data: string;
    try {
      data = await readAsDataUrl(file);
    } catch {
      this.fail('uploadFailed');
      return;
    }

    const dto: CreateWearImageDto = { fileName: file.name, data };
    this.wearApi.uploadImage(dto).subscribe({
      next: image => {
        this.revoke();
        this.uploaded.set(image);
        this.imageUrl.set(URL.createObjectURL(file));
        this.busy.set(false);
      },
      error: (err: HttpErrorResponse) => this.fail(uploadErrorKey(err)),
    });
  }

  private fail(key: string): void {
    this.errorKey.set(key);
    this.busy.set(false);
  }

  private revoke(): void {
    const url = this.imageUrl();
    if (url) URL.revokeObjectURL(url);
    this.imageUrl.set(null);
  }
}
