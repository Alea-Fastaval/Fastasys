import { Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class SleepPlanningStatus {
  public readonly conflictCount = signal<number | null>(null);
  public readonly refreshRequest = signal(0);

  public requestRefresh(): void {
    this.refreshRequest.update(count => count + 1);
  }
}
