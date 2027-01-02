import { NgTemplateOutlet } from '@angular/common';
import { TEAM_ASSIGNMENT_EDIT, allowedActivityTypes, canManageActivity } from '@shared/types/module-privileges';
import { AuthService } from '@shared/services';
import { FestivalYearService } from '@shared/services/festival-year.service';
import {
  NotificationOutlet,
  Notifications,
  RadioChoice,
  RadioGroup,
  Card,
  Checkbox,
  Button,
  Input,
  Select,
  SelectChoice,
  TagInput,
  splitTags,
} from '@shared/components';
import { Component, DestroyRef, OnInit, signal, inject, computed, viewChildren } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import {
  ACTIVITY_LANGUAGES,
  AUTO_SIGNUP_CATEGORIES,
  KARMA_TYPES,
  Activity,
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

import { ActivityApi, ArtworkMetadata } from '../activity-api';

const artworkLimit = 8 * 1024 * 1024;

// Number inputs can be left empty, so they are nullable until the form is submitted
export interface ActivityForm {
  title: string;
  titleEnglish: string;
  author: string;
  type: ActivityType;
  descriptionDanish: string;
  descriptionEnglish: string;
  teaserDanish: string;
  teaserEnglish: string;
  contentWarningsDanish: string;
  contentWarningsEnglish: string;
  note: string;
  durationHours: number | null;
  minPlayersPerTeam: number | null;
  maxPlayersPerTeam: number | null;
  gameMastersPerTeam: number | null;
  price: number | null;
  maxSignups: number | null;
  minAge: number | null;
  maxAge: number | null;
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

// Ordinary new activities are visible in signup by default. System activities are never shown.
// Sprog radios default to dansk, karmatype to Ingen and max tilmeldinger to 0.
export function newActivityForm(): ActivityForm {
  return {
    title: '',
    titleEnglish: '',
    author: '',
    type: 'BoardGame',
    descriptionDanish: '',
    descriptionEnglish: '',
    teaserDanish: '',
    teaserEnglish: '',
    contentWarningsDanish: '',
    contentWarningsEnglish: '',
    note: '',
    durationHours: null,
    minPlayersPerTeam: null,
    maxPlayersPerTeam: null,
    gameMastersPerTeam: null,
    price: null,
    maxSignups: 0,
    minAge: null,
    maxAge: null,
    canSignUp: true,
    isHidden: false,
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
    teaserDanish: activity.teaserDanish ?? '',
    teaserEnglish: activity.teaserEnglish ?? '',
    contentWarningsDanish: activity.contentWarningsDanish ?? '',
    contentWarningsEnglish: activity.contentWarningsEnglish ?? '',
    note: activity.note,
    durationHours: activity.durationHours,
    minPlayersPerTeam: activity.minPlayersPerTeam,
    maxPlayersPerTeam: activity.maxPlayersPerTeam,
    gameMastersPerTeam: activity.gameMastersPerTeam,
    price: activity.price,
    maxSignups: activity.maxSignups,
    minAge: activity.minAge,
    maxAge: activity.maxAge ?? null,
    canSignUp: activity.canSignUp,
    isHidden: activity.isHidden,
    isRoomExclusive: activity.isRoomExclusive,
    isTimeExclusive: activity.isTimeExclusive,
    isReplayable: activity.isReplayable,
    playerLanguage: activity.playerLanguage,
    gameMasterLanguage: activity.gameMasterLanguage,
    karmaType: activity.karmaType ?? 'None',
    autoSignupCategory: activity.autoSignupCategory,
    wordPressId: activity.wordPressId,
  };
}

// Empty number fields become 0 like PHP intval(''); an empty age means no age requirement.
export function toDto(form: ActivityForm): ActivityFieldsDto {
  return {
    ...form,
    title: form.title.trim(),
    isHidden: form.type === 'System' || form.isHidden,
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
    Checkbox,
    TranslatePipe,
    TagInput,
    NgTemplateOutlet,
  ],
  templateUrl: './activity-form.html',
  styleUrl: './activity-form.scss',
})
export class ActivityFormComponent implements OnInit {
  private readonly api = inject(ActivityApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly notifications = inject(Notifications);
  private readonly destroy = inject(DestroyRef);
  private savedArtwork: ArtworkMetadata | null = null;
  private savedBlob: Blob | null = null;
  private selectedArtwork: File | null = null;
  private removeSavedArtwork = false;
  public readonly artworkPreview = signal('');
  public readonly artworkAlt = signal('');
  public readonly artworkPublic = signal(false);
  public readonly artworkLoading = signal(false);
  public readonly artworkError = signal<string | null>(null);
  public canPublishArtwork(): boolean {
    const form = this.form();
    return !!form && form.type !== 'System' && (!form.isHidden || this.programmeVisible());
  }

  public artworkValid(): boolean {
    return !this.artworkPreview() || !this.canPublishArtwork() || !this.artworkPublic() || !!this.artworkAlt().trim();
  }

  public constructor() {
    this.destroy.onDestroy(() => this.replacePreview(null));
  }

  private readonly auth = inject(AuthService);
  private readonly festivalYear = inject(FestivalYearService);
  public readonly mayPublishProgramme = computed(() => this.auth.hasPrivilege('programme_publish'));
  public readonly programmeVisible = signal(false);
  public readonly programmeYear = signal<number | null>(null);
  private originalProgrammeVisible = false;
  protected readonly mayPlaceTeams = computed(() => this.auth.hasPrivilege(...TEAM_ASSIGNMENT_EDIT));
  public readonly types = computed(() => allowedActivityTypes(this.auth, true));
  public readonly languages = ACTIVITY_LANGUAGES;
  public readonly karmaTypes = KARMA_TYPES;
  public readonly karmaPoints = signal<Record<KarmaType, number> | null>(null);
  public readonly autoSignupCategories = AUTO_SIGNUP_CATEGORIES;
  protected readonly splitTags = splitTags;
  protected readonly authorSeparator = '; ';
  protected readonly warningSeparator = '\n';
  protected readonly maxAuthorLength = 256;
  public readonly maxContentWarningsLength = 1500;
  private readonly tagInputs = viewChildren(TagInput);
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
    if (this.mayPlaceTeams())
      this.api.karmaDefaults().subscribe({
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
      const form = newActivityForm();
      const permitted = this.types();
      if (!permitted.length) {
        this.notFound.set(true);
        return;
      }
      if (!permitted.includes(form.type)) form.type = permitted[0];
      this.form.set(form);
      if (this.mayPublishProgramme()) {
        const year = this.festivalYear.year();
        this.programmeYear.set(year);
        if (year !== null) this.programmeVisible.set(true);
        else
          void this.festivalYear.refresh().then(resolvedYear => {
            this.programmeYear.set(resolvedYear);
            this.programmeVisible.set(resolvedYear !== null && this.mayPublishProgramme());
          });
      }
      return;
    }

    this.activityId.set(Number(id));
    this.api.get(id).subscribe({
      next: activity => {
        if (!canManageActivity(this.auth, activity.type)) {
          this.notFound.set(true);
          return;
        }
        this.activityTitle.set(activity.title);
        this.form.set(toForm(activity));
        this.originalProgrammeVisible = activity.programmeVisible ?? false;
        this.programmeVisible.set(this.originalProgrammeVisible);
        this.programmeYear.set(activity.programmeYear ?? null);
        this.loadArtwork(Number(id));
      },
      error: () => this.notFound.set(true),
    });
  }

  public pickArtwork(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (file) this.selectArtwork(file);
  }

  public selectArtwork(file: File): void {
    if (this.busy() || this.artworkLoading()) return;
    if (!['image/jpeg', 'image/png'].includes(file.type) || !file.size || file.size > artworkLimit) {
      this.artworkError.set('artworkInvalid');
      return;
    }
    this.artworkError.set(null);
    this.selectedArtwork = file;
    this.removeSavedArtwork = false;
    this.replacePreview(file);
  }

  public clearArtwork(): void {
    if (this.busy() || this.artworkLoading()) return;
    this.selectedArtwork = null;
    this.removeSavedArtwork = !!this.savedArtwork;
    this.artworkAlt.set('');
    this.artworkPublic.set(false);
    this.artworkError.set(null);
    this.replacePreview(null);
  }

  public submit(): void {
    const form = this.form();
    if (
      !form?.title.trim() ||
      !canManageActivity(this.auth, form.type) ||
      !this.artworkValid() ||
      this.artworkLoading() ||
      this.busy()
    )
      return;
    if (!this.tagInputs().every(field => field.commitDraft())) return;
    if (
      form.contentWarningsDanish.length > this.maxContentWarningsLength ||
      form.contentWarningsEnglish.length > this.maxContentWarningsLength
    )
      return;

    const id = this.activityId();
    this.busy.set(true);
    this.errorKey.set(null);

    const dto = toDto(form);
    const programmeYear = this.programmeYear();
    if (
      this.mayPublishProgramme() &&
      programmeYear !== null &&
      form.type !== 'System' &&
      (id === null || this.programmeVisible() !== this.originalProgrammeVisible)
    ) {
      dto.programmeVisible = this.programmeVisible();
      dto.programmeYear = programmeYear;
    }
    if (!this.mayPlaceTeams()) delete dto.karmaType;
    if (id === null) {
      this.create(dto);
    } else {
      this.update(id, dto);
    }
  }

  public cancel(): void {
    const id = this.activityId();
    this.router.navigate(id === null ? ['/activities'] : ['/activities', id]);
  }

  public askDelete(): void {
    this.confirmingDelete.set(true);
  }

  public confirmDelete(): void {
    const id = this.activityId();
    if (id === null) return;

    this.busy.set(true);
    this.api.remove(id).subscribe({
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
    this.api.create(dto).subscribe({
      next: created => {
        this.activityTitle.set(created.title);
        this.activityId.set(created.id);
        this.finishSave(created.id, 'created');
      },
      error: err => this.fail(activityErrorKey(err, 'createFailed')),
    });
  }

  private update(id: number, dto: UpdateActivityDto): void {
    this.api.update(id, dto).subscribe({
      next: () => this.finishSave(id, 'updated'),
      error: err => this.fail(activityErrorKey(err, 'updateFailed')),
    });
  }

  private loadArtwork(id: number): void {
    this.artworkLoading.set(true);
    this.api
      .artwork(id)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: metadata => {
          this.api
            .artworkContent(id)
            .pipe(takeUntilDestroyed(this.destroy))
            .subscribe({
              next: blob => {
                this.savedArtwork = metadata;
                this.savedBlob = blob;
                this.artworkAlt.set(metadata.altText);
                this.artworkPublic.set(metadata.isPublic);
                this.replacePreview(blob);
                this.artworkLoading.set(false);
              },
              error: () => {
                this.artworkError.set('artworkLoadFailed');
                this.artworkLoading.set(false);
              },
            });
        },
        error: (error: HttpErrorResponse) => {
          if (error.status !== 404) this.artworkError.set('artworkLoadFailed');
          this.artworkLoading.set(false);
        },
      });
  }

  private finishSave(id: number, success: 'created' | 'updated'): void {
    const done = () => {
      this.notifications.showTranslated('success', 'activities.messages.' + success);
      void this.router.navigate(['/activities', id]);
    };
    const artworkFailed = (error: unknown) => {
      const result = error instanceof HttpErrorResponse ? (error.error as { code?: string } | null) : null;
      const reasons: Readonly<Record<string, string>> = {
        invalid_activity_artwork: 'artworkSaveInvalid',
        invalid_activity_artwork_alt: 'artworkSaveAlt',
        activity_artwork_not_public: 'artworkSaveNotPublic',
        activity_artwork_changed: 'artworkSaveConflict',
      };
      this.artworkError.set((result?.code && reasons[result.code]) || 'artworkSaveFailed');
      this.busy.set(false);
    };
    if (this.removeSavedArtwork) {
      this.api.deleteArtwork(id).pipe(takeUntilDestroyed(this.destroy)).subscribe({ next: done, error: artworkFailed });
      return;
    }
    const altText = this.artworkAlt().trim();
    const isPublic = this.artworkPublic() && this.canPublishArtwork();
    const changed =
      !!this.savedArtwork && (altText !== this.savedArtwork.altText || isPublic !== this.savedArtwork.isPublic);
    const file = this.selectedArtwork ?? (changed ? this.savedBlob : null);
    if (!file) {
      done();
      return;
    }
    const body = new FormData();
    body.set('file', file, this.selectedArtwork?.name ?? (file.type === 'image/png' ? 'cover.png' : 'cover.jpg'));
    body.set('altText', altText);
    body.set('isPublic', String(isPublic));
    this.api.updateArtwork(id, body).pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: done,
      error: artworkFailed,
    });
  }

  private replacePreview(blob: Blob | null): void {
    if (this.artworkPreview()) URL.revokeObjectURL(this.artworkPreview());
    this.artworkPreview.set(blob ? URL.createObjectURL(blob) : '');
  }

  private fail(key: string): void {
    this.busy.set(false);
    this.errorKey.set(key);
  }
}
