import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  Activity,
  ActivitySchedule,
  ActivitySettings,
  ActivitySummary,
  CreateActivityDto,
  UpdateActivityDto,
  CreateScheduleDto,
  UpdateScheduleDto,
  KarmaType,
  ScheduleSignups,
} from '@shared/types';

export interface ArtworkMetadata {
  altText: string;
  isPublic: boolean;
}

export interface JuniorSignupDay {
  day: string;
  groupId: number | null;
  scheduleIds: number[];
  maxPlayerWishes: number;
  playerWishes: number;
  canConfigure: boolean;
  canRemove: boolean;
}

@Injectable({ providedIn: 'root' })
export class ActivityApi {
  private readonly http = inject(HttpClient);
  private readonly endpoint = '/api/activities';
  private readonly settingsEndpoint = '/api/management/activity-settings';

  public list() {
    return this.http.get<ActivitySummary[]>(this.endpoint);
  }

  public get(id: number | string) {
    return this.http.get<Activity>(this.path(id));
  }

  public create(dto: CreateActivityDto) {
    return this.http.post<Activity>(this.endpoint, dto);
  }

  public update(id: number, dto: UpdateActivityDto) {
    return this.http.put<Activity>(this.path(id), dto);
  }

  public remove(id: number) {
    return this.http.delete<null>(this.path(id));
  }

  public setKarma(id: number, karmaType: KarmaType) {
    return this.http.patch<{ karmaType: KarmaType }>(this.path(id) + '/karma', { karmaType });
  }

  public karmaDefaults() {
    return this.http.get<ActivitySettings>(this.endpoint + '/karma-defaults');
  }

  public settings() {
    return this.http.get<ActivitySettings>(this.settingsEndpoint);
  }

  public updateSettings(dto: ActivitySettings) {
    return this.http.put<ActivitySettings>(this.settingsEndpoint, dto);
  }

  public schedules(activityId: number | string) {
    return this.http.get<ActivitySchedule[]>(this.path(activityId) + '/schedules');
  }

  public schedule(activityId: number | string, scheduleId: number | string) {
    return this.http.get<ActivitySchedule>(this.schedulePath(activityId, scheduleId));
  }

  public createSchedule(activityId: number | string, dto: CreateScheduleDto) {
    return this.http.post<ActivitySchedule>(this.path(activityId) + '/schedules', dto);
  }

  public updateSchedule(activityId: number | string, scheduleId: number | string, dto: UpdateScheduleDto) {
    return this.http.put<ActivitySchedule>(this.schedulePath(activityId, scheduleId), dto);
  }

  public setCancellation(activityId: number | string, scheduleId: number, isCancelled: boolean) {
    return this.http.put<ActivitySchedule>(this.schedulePath(activityId, scheduleId) + '/cancellation', {
      isCancelled,
    });
  }

  public deleteSchedule(activityId: number | string, scheduleId: number | string) {
    return this.http.delete<null>(this.schedulePath(activityId, scheduleId));
  }

  public signups(activityId: number | string) {
    return this.http.get<ScheduleSignups[]>(this.path(activityId) + '/signups');
  }

  public juniorSignupDays(activityId: number | string) {
    return this.http.get<JuniorSignupDay[]>(this.path(activityId) + '/junior-signup-groups');
  }

  public saveJuniorSignupDay(activityId: number | string, day: JuniorSignupDay) {
    return this.http.put<null>(this.path(activityId) + '/junior-signup-groups/' + day.day, {
      scheduleIds: day.scheduleIds,
      maxPlayerWishes: day.maxPlayerWishes,
    });
  }

  public removeJuniorSignupDay(activityId: number | string, day: string) {
    return this.http.delete<null>(this.path(activityId) + '/junior-signup-groups/' + day);
  }

  public artwork(id: number | string) {
    return this.http.get<ArtworkMetadata>(this.path(id) + '/artwork');
  }

  public artworkContent(id: number | string) {
    return this.http.get(this.path(id) + '/artwork/content', { responseType: 'blob' });
  }

  public updateArtwork(id: number, body: FormData) {
    return this.http.put<ArtworkMetadata>(this.path(id) + '/artwork', body);
  }

  public deleteArtwork(id: number) {
    return this.http.delete<null>(this.path(id) + '/artwork');
  }

  private path(id: number | string) {
    return this.endpoint + '/' + id;
  }

  private schedulePath(activityId: number | string, scheduleId: number | string) {
    return this.path(activityId) + '/schedules/' + scheduleId;
  }
}
