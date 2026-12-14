import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

@Injectable({ providedIn: 'root' })
export class FestivalYearService {
  private readonly http = inject(HttpClient);
  private readonly current = signal<number | null>(null);
  private pending: Promise<number | null> | null = null;
  public readonly year = this.current.asReadonly();

  public refresh(): Promise<number | null> {
    this.pending ??= firstValueFrom(this.http.get<{ conventionStart: string | null }>('/api/signup/status'))
      .then(
        ({ conventionStart }) => {
          const year = conventionStart ? Number(conventionStart.slice(0, 4)) : null;
          this.set(year);
          return this.current();
        },
        () => null,
      )
      .finally(() => {
        this.pending = null;
      });
    return this.pending;
  }

  public set(year: number | null): void {
    this.current.set(year !== null && Number.isInteger(year) && year >= 2000 && year <= 2100 ? year : null);
  }
}
