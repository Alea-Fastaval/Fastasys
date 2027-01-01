import { Component, OnInit, computed, signal, inject } from '@angular/core';
import { HttpErrorResponse, HttpStatusCode } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ActivitySummary, ActivityType } from '@shared/types';
import {
  Badge,
  Button,
  Input,
  Modal,
  Notifications,
  Select,
  SelectChoice,
  Table,
  TableColumn,
} from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { allowedActivityTypes, canManageActivity, SCOPED_ACTIVITY_EDIT } from '@shared/types/module-privileges';

import { ActivityApi } from './activity-api';
import { activityErrorKey } from './activity-errors';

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
  imports: [Badge, Button, Input, Select, SelectChoice, Modal, FormsModule, RouterLink, Table, TranslatePipe],
  templateUrl: './activities.html',
  styleUrl: './activities.scss',
})
export class ActivitiesComponent implements OnInit {
  private readonly api = inject(ActivityApi);
  private readonly auth = inject(AuthService);
  private readonly translation = inject(TranslationService);
  private readonly notifications = inject(Notifications);
  protected readonly pendingDelete = signal<ActivitySummary | null>(null);
  protected readonly deleting = signal(false);
  protected readonly mayCreate = computed(() => this.auth.hasPrivilege(...SCOPED_ACTIVITY_EDIT));
  protected readonly types = computed(() => allowedActivityTypes(this.auth));
  protected mayManage(type: ActivityType): boolean {
    return canManageActivity(this.auth, type);
  }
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
      { key: 'actions', title: t('activityLists.actions') },
    ];
  });

  public ngOnInit(): void {
    this.load();
  }

  protected dismissDelete(): void {
    if (!this.deleting()) this.pendingDelete.set(null);
  }

  protected confirmDelete(): void {
    const activity = this.pendingDelete();
    if (!activity || !this.mayManage(activity.type) || this.deleting()) return;

    this.deleting.set(true);
    this.api.remove(activity.id).subscribe({
      next: () => {
        this.activities.update(rows => rows?.filter(row => row.id !== activity.id) ?? null);
        this.deleting.set(false);
        this.dismissDelete();
        this.notifications.showTranslated('success', 'activities.messages.deleted');
      },
      error: (error: unknown) => {
        this.deleting.set(false);
        this.dismissDelete();
        const key =
          error instanceof HttpErrorResponse && error.status === HttpStatusCode.Conflict
            ? 'deleteHasSchedules'
            : activityErrorKey(error, 'deleteFailed');
        this.notifications.showTranslated('error', 'activities.messages.' + key);
      },
    });
  }

  protected load(): void {
    this.loadError.set(false);
    this.api.list().subscribe({
      next: rows => this.activities.set(rows),
      error: () => this.loadError.set(true),
    });
  }
}
