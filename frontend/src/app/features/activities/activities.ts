import { Component, OnInit, computed, signal, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { ACTIVITY_TYPES, ActivitySummary, ActivityType } from '@shared/types';
import { Card, Button } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { ACTIVITY_EDIT } from '@shared/types/module-privileges';

export interface ActivityGroup {
  type: ActivityType;
  activities: ActivitySummary[];
}

// The previous system "Alle aktiviteter" shows one list per activity type. The API already returns the activities sorted by title.
export function groupByType(activities: ActivitySummary[]): ActivityGroup[] {
  return ACTIVITY_TYPES.map(type => ({ type, activities: activities.filter(a => a.type === type) })).filter(
    group => group.activities.length > 0,
  );
}

@Component({
  selector: 'app-activities',
  imports: [Button, RouterLink, Card, TranslatePipe],
  templateUrl: './activities.html',
  styleUrl: './activities.scss',
})
export class ActivitiesComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  protected readonly mayCreate = computed(() => this.auth.hasPrivilege(...ACTIVITY_EDIT));

  public readonly activities = signal<ActivitySummary[] | null>(null);
  public readonly groups = computed(() => groupByType(this.activities() ?? []));

  public ngOnInit(): void {
    this.http.get<ActivitySummary[]>('/api/activities').subscribe({
      next: data => this.activities.set(data),
      error: err => console.error('Failed to load activities:', err),
    });
  }
}
