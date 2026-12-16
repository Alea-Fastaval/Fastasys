import { Injectable, computed, inject, signal } from '@angular/core';
import { AuthService } from './auth.service';

@Injectable({ providedIn: 'root' })
export class UserAccessPreview {
  private readonly auth = inject(AuthService);
  private readonly state = signal<{ actorId: number; username: string } | null>(null);

  readonly activeUsername = computed(() => {
    const actor = this.auth.currentUser();
    const preview = this.state();
    return preview && actor?.id === preview.actorId && actor.roles.includes('Admin') ? preview.username : null;
  });

  public show(actorId: number, username: string): void {
    this.state.set({ actorId, username });
  }

  public clear(): void {
    this.state.set(null);
  }
}
