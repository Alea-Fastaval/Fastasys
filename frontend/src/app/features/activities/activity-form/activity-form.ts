import {
  NotificationOutlet,
  Notifications,
  RadioChoice,
  RadioGroup,
  Card,
  Button,
  Input,
  Select,
  SelectChoice,
} from '@shared/components';
import { Component, OnInit, signal, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  ACTIVITY_LANGUAGES,
  ACTIVITY_TYPES,
  AUTO_SIGNUP_CATEGORIES,
  KARMA_TYPES,
  Activity,
  ActivitySettings,
  ActivityFieldsDto,
  ActivityLanguage,
  ActivityType,
  AutoSignupCategory,
  CreateActivityDto,
  KarmaType,
  UpdateActivityDto,
} from '@shared/types';
import { TranslatePipe } from '@shared/pipes';
import { activityErrorKey } from '../activity-errors';

// Number inputs can be left empty, so they are nullable until the form is submitted
export interface ActivityForm {
  title: string;
  titleEnglish: string;
  author: string;
  type: ActivityType;
  descriptionDanish: string;
  descriptionEnglish: string;
  note: string;
  durationHours: number | null;
  minPlayersPerTeam: number | null;
  maxPlayersPerTeam: number | null;
  gameMastersPerTeam: number | null;
  price: number | null;
  maxSignups: number | null;
  minAge: number | null;
  canSignUp: boolean;
  isHidden: boolean;
  isRoomExclusive: boolean;
  isTimeExclusive: boolean;
  isReplayable: boolean;
  playerLanguage: ActivityLanguage;
  gameMasterLanguage: ActivityLanguage;
  karmaType: KarmaType;
  autoSignupCategory: AutoSignupCategory;
  wordPressId: number | null;
}

// The previous system create form has no preselected value in its ja/nej and type selects, so the browser shows
// the first option: 'ja' (also for Skjult and Kan spilles flere gange) and type 'braet'.
// New activities starting hidden and replayable is intended, not a legacy bug to fix.
// Sprog radios default to dansk, karmatype to Ingen and max tilmeldinger to 0.
export function newActivityForm(): ActivityForm {
  return {
    title: '',
    titleEnglish: '',
    author: '',
    type: 'BoardGame',
    descriptionDanish: '',
    descriptionEnglish: '',
    note: '',
    durationHours: null,
    minPlayersPerTeam: null,
    maxPlayersPerTeam: null,
    gameMastersPerTeam: null,
    price: null,
    maxSignups: 0,
    minAge: null,
    canSignUp: true,
    isHidden: true,
    isRoomExclusive: true,
    isTimeExclusive: true,
    isReplayable: true,
    playerLanguage: 'Danish',
    gameMasterLanguage: 'Danish',
    karmaType: 'None',
    autoSignupCategory: 'None',
    wordPressId: null,
  };
}

export function toForm(activity: Activity): ActivityForm {
  return {
    title: activity.title,
    titleEnglish: activity.titleEnglish,
    author: activity.author,
    type: activity.type,
    descriptionDanish: activity.descriptionDanish,
    descriptionEnglish: activity.descriptionEnglish,
    note: activity.note,
    durationHours: activity.durationHours,
    minPlayersPerTeam: activity.minPlayersPerTeam,
    maxPlayersPerTeam: activity.maxPlayersPerTeam,
    gameMastersPerTeam: activity.gameMastersPerTeam,
    price: activity.price,
    maxSignups: activity.maxSignups,
    minAge: activity.minAge,
    canSignUp: activity.canSignUp,
    isHidden: activity.isHidden,
    isRoomExclusive: activity.isRoomExclusive,
    isTimeExclusive: activity.isTimeExclusive,
    isReplayable: activity.isReplayable,
    playerLanguage: activity.playerLanguage,
    gameMasterLanguage: activity.gameMasterLanguage,
    karmaType: activity.karmaType,
    autoSignupCategory: activity.autoSignupCategory,
    wordPressId: activity.wordPressId,
  };
}

// Empty number fields become 0 like PHP intval(''); an empty age means no age requirement.
export function toDto(form: ActivityForm): ActivityFieldsDto {
  return {
    ...form,
    title: form.title.trim(),
    durationHours: form.durationHours ?? 0,
    minPlayersPerTeam: form.minPlayersPerTeam ?? 0,
    maxPlayersPerTeam: form.maxPlayersPerTeam ?? 0,
    gameMastersPerTeam: form.gameMastersPerTeam ?? 0,
    price: form.price ?? 0,
    maxSignups: form.maxSignups ?? 0,
    wordPressId: form.wordPressId ?? 0,
  };
}

@Component({
  selector: 'app-activity-form',
  imports: [
    NotificationOutlet,
    RadioChoice,
    RadioGroup,
    Select,
    SelectChoice,
    Button,
    Input,
    FormsModule,
    Card,
    TranslatePipe,
  ],
  templateUrl: './activity-form.html',
  styleUrl: './activity-form.scss',
})
export class ActivityFormComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notifications = inject(Notifications);

  public readonly types = ACTIVITY_TYPES;
  public readonly languages = ACTIVITY_LANGUAGES;
  public readonly karmaTypes = KARMA_TYPES;
  public readonly karmaPoints = signal<Record<KarmaType, number> | null>(null);
  public readonly autoSignupCategories = AUTO_SIGNUP_CATEGORIES;
  public readonly highestAllowedAge = 200;
  public readonly maxSignupsLimit = 1000;

  public readonly activityId = signal<number | null>(null);
  public readonly activityTitle = signal('');
  public readonly form = signal<ActivityForm | null>(null);
  public readonly notFound = signal(false);
  public readonly busy = signal(false);
  public readonly errorKey = signal<string | null>(null);
  public readonly confirmingDelete = signal(false);

  public ngOnInit(): void {
    this.http.get<ActivitySettings>('/api/activities/karma-defaults').subscribe({
      next: settings =>
        this.karmaPoints.set({
          None: 0,
          Small: settings.smallKarma,
          Medium: settings.mediumKarma,
          Big: settings.bigKarma,
        }),
      error: () => this.karmaPoints.set(null),
    });

    const id = this.route.snapshot.paramMap.get('id');
    if (!id) {
      this.form.set(newActivityForm());
      return;
    }

    this.activityId.set(Number(id));
    this.http.get<Activity>(`/api/activities/${id}`).subscribe({
      next: activity => {
        this.activityTitle.set(activity.title);
        this.form.set(toForm(activity));
      },
      error: () => this.notFound.set(true),
    });
  }

  public submit(): void {
    const form = this.form();
    if (!form?.title.trim() || this.busy()) return;

    const id = this.activityId();
    this.busy.set(true);
    this.errorKey.set(null);

    if (id === null) {
      this.create(toDto(form));
    } else {
      this.update(id, toDto(form));
    }
  }

  // The previous system "Fortryd" on both the create and the edit form reports "Aktiviteten blev ikke opdateret."
  public cancel(): void {
    const id = this.activityId();
    this.notifications.showTranslated('error', 'activities.messages.notUpdated');
    this.router.navigate(id === null ? ['/activities'] : ['/activities', id]);
  }

  public askDelete(): void {
    this.confirmingDelete.set(true);
  }

  public confirmDelete(): void {
    const id = this.activityId();
    if (id === null) return;

    this.busy.set(true);
    this.http.delete(`/api/activities/${id}`).subscribe({
      next: () => {
        this.notifications.showTranslated('success', 'activities.messages.deleted');
        this.router.navigate(['/activities']);
      },
      error: () => {
        this.notifications.showTranslated('error', 'activities.messages.deleteFailed');
        this.router.navigate(['/activities']);
      },
    });
  }

  // The previous system "Fortryd" on the delete confirmation goes to the list of all activities, without a message
  public cancelDelete(): void {
    this.router.navigate(['/activities']);
  }

  private create(dto: CreateActivityDto): void {
    this.http.post<Activity>('/api/activities', dto).subscribe({
      next: created => {
        this.notifications.showTranslated('success', 'activities.messages.created');
        this.router.navigate(['/activities', created.id]);
      },
      error: err => this.fail(activityErrorKey(err, 'createFailed')),
    });
  }

  private update(id: number, dto: UpdateActivityDto): void {
    this.http.put<Activity>(`/api/activities/${id}`, dto).subscribe({
      next: () => {
        this.notifications.showTranslated('success', 'activities.messages.updated');
        this.router.navigate(['/activities', id]);
      },
      error: err => this.fail(activityErrorKey(err, 'updateFailed')),
    });
  }

  private fail(key: string): void {
    this.busy.set(false);
    this.errorKey.set(key);
  }
}
