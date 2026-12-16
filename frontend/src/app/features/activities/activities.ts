import { Component, OnInit, computed, signal, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { ACTIVITY_TYPES, ActivitySummary, ActivityType } from '@shared/types';
import { Badge, Button, Input, Select, SelectChoice, Table, TableColumn } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { ACTIVITY_EDIT } from '@shared/types/module-privileges';

const normalize = (text: string): string => text.normalize('NFC').trim().toLocaleLowerCase('da');

export function filterActivities(
  activities: readonly ActivitySummary[],
  search: string,
  type: ActivityType | null,
): ActivitySummary[] {
  const query = normalize(search);
  return activities.filter(
    item =>
      (type === null || item.type === type) &&
      (normalize(item.title).includes(query) || normalize(item.titleEnglish).includes(query)),
  );
}

@Component({
  selector: 'app-activities',
  imports: [Badge, Button, Input, Select, SelectChoice, RouterLink, FormsModule, Table, TranslatePipe],
  templateUrl: './activities.html',
  styleUrl: './activities.scss',
})
export class ActivitiesComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly translation = inject(TranslationService);
  protected readonly mayCreate = computed(() => this.auth.hasPrivilege(...ACTIVITY_EDIT));
  protected readonly types = ACTIVITY_TYPES;
  protected readonly search = signal('');
  protected readonly typeFilter = signal<ActivityType | null>(null);
  protected readonly loadError = signal(false);
  public readonly activities = signal<ActivitySummary[] | null>(null);
  public readonly visibleActivities = computed(() =>
    filterActivities(this.activities() ?? [], this.search(), this.typeFilter()),
  );

  protected readonly columns = computed<readonly TableColumn<ActivitySummary>[]>(() => {
    this.translation.translations();
    const t = (key: string) => this.translation.translate(key);
    const collator = new Intl.Collator(this.translation.currentLang(), { numeric: true });
    const text = (get: (item: ActivitySummary) => string) => (a: ActivitySummary, b: ActivitySummary) =>
      collator.compare(get(a), get(b));
    return [
      { key: 'activity', title: t('runs.fields.activity'), sort: text(row => row.title || row.titleEnglish) },
      { key: 'type', title: t('activities.fields.type'), sort: text(row => t('activities.types.' + row.type)) },
      {
        key: 'occurrences',
        title: t('activityLists.occurrences'),
        sort: (a, b) => (a.scheduleCount ?? -1) - (b.scheduleCount ?? -1),
      },
      {
        key: 'visibility',
        title: t('activityLists.visibility'),
        sort: (a, b) => Number(a.isHidden ?? -1) - Number(b.isHidden ?? -1),
      },
    ];
  });

  public ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loadError.set(false);
    this.http.get<ActivitySummary[]>('/api/activities').subscribe({
      next: rows => this.activities.set(rows),
      error: () => this.loadError.set(true),
    });
  }
}
