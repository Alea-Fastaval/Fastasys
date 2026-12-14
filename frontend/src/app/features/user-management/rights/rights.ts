import { Input } from '../../../shared/components/input/input';
import { ButtonControl } from '../../../shared/components/button/button-control';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Component, DestroyRef, computed, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import type { Privilege } from '@shared/types';
import { accessGroups, privilegeName } from '../access-catalog';

@Component({
  selector: 'app-rights-catalog',
  imports: [Input, ButtonControl, RouterLink, TranslatePipe],
  templateUrl: './rights.html',
  styleUrl: './rights.scss',
})
export class RightsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly translations = inject(TranslationService);
  protected readonly catalog = signal<Privilege[]>([]);
  protected readonly query = signal('');
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly groups = computed(() =>
    accessGroups(this.catalog(), this.query(), key => this.translations.translate(key)),
  );
  protected readonly count = computed(() => this.groups().reduce((sum, group) => sum + group.privileges.length, 0));

  ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.http
      .get<Privilege[]>('/api/users/privileges')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: rights => {
          this.catalog.set(rights);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.error.set(
            error instanceof HttpErrorResponse && error.status === 403 ? 'access.denied' : 'access.loadFailed',
          );
          this.loading.set(false);
        },
      });
  }

  protected label(right: Privilege): string {
    return privilegeName(right, key => this.translations.translate(key));
  }
}
