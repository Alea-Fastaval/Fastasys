import { Input } from '../../shared/components/input/input';
import { CheckboxControl } from '../../shared/components/checkbox/checkbox';
import { Button } from '@shared/components';
import {
  PRONOUN_CODES,
  PRONOUN_FIRST_CHOICES,
  changeFirstPronoun,
  hasSecondPronoun,
  pronounText,
  pronounValue,
  pronounWord,
  toPronounChoice,
} from '@features/participants/public-api';
import { internalPaymentLink } from '../payments/public-api';
import { ButtonControl } from '../../shared/components/button/button-control';
import { Select, SelectChoice } from '@shared/components/select/select';
import { CommonModule, Location } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  effect,
  inject,
  linkedSignal,
  signal,
  untracked,
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslationService } from '@shared/services';
import { formatDkk } from '@shared/utils';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { JsonObject, JsonValue } from '@shared/types/signup.types';
import type { SignupStatus } from '@shared/types/signup-settings.types';
import { catchError, forkJoin, map, of, switchMap, throwError, type Observable } from 'rxjs';
import {
  ParticipantSignupApi,
  type SignupActivity,
  type SignupFoodServing,
  type SignupRetainedFood,
  type SignupIssue,
  type SignupLanguage,
  type SignupRun,
  type SignupJuniorGroup,
  type SignupWearItem,
} from './participant-signup-api';
import { ParticipantSignupSession } from './participant-signup-session';
import {
  orderedWearAttributes,
  orderedWearItems,
  wearCompatibleAttributes,
  wearGroupChoices,
  wearKindLabel,
  wearOptionLabel,
} from './signup-wear-options';
import {
  checked,
  childLodgingPolicy,
  conventionDays,
  configuredModule,
  dayLabel,
  display,
  draftFrom,
  flag,
  isInput,
  isSleepingTicket,
  juniorMinimum,
  juniorProgrammeEnvelopes,
  lodgingCards,
  makePage,
  optionStatus,
  payload,
  prefillWearOrders,
  required,
  signupParticipantType,
  signupAgeOn,
  signupWearCategory,
  signupWearPrice,
  translated,
  unsupported,
  updateDraft,
  type LodgingCard,
  type LodgingKind,
  type PreviewDraft,
  type PreviewField,
  type PreviewPage,
  type WearOrderDraft,
} from './signup-preview-form';

const reachable = (status: JsonValue): boolean => status !== 'hidden' && status !== 'disabled';

interface PreviewConfig {
  status: SignupStatus;
  pages: { key: string; data: JsonObject }[];
  activities: SignupActivity[];
  runs: SignupRun[];
  juniorGroups: SignupJuniorGroup[];
  hero: JsonObject;
  food: SignupFoodServing[];
  wear: SignupWearItem[];
  activityConfig: JsonObject;
  main: JsonObject;
}

@Component({
  selector: 'app-signup-preview',
  imports: [Input, CheckboxControl, Button, ButtonControl, Select, SelectChoice, CommonModule, RouterLink],
  providers: [ParticipantSignupSession],
  templateUrl: './signup-preview.html',
  styleUrl: './signup-preview.scss',
})
export class SignupPreviewComponent {
  private readonly api = inject(ParticipantSignupApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly element = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly visited = signal(new Set<string>());
  private readonly route = inject(ActivatedRoute, { optional: true });
  protected readonly staffPreview = this.route?.snapshot.data['staffPreview'] === true;
  protected readonly publicSignup = this.route?.snapshot.data['publicSignup'] === true;
  private readonly location = inject(Location);
  private readonly bookmarkToken = signal(
    this.publicSignup ? this.readBookmark(this.route?.snapshot.fragment ?? null) : null,
  );
  protected readonly hasBookmark = computed(() => this.bookmarkToken() !== null);
  private readonly translation = this.publicSignup ? inject(TranslationService) : undefined;
  protected readonly session = inject(ParticipantSignupSession);
  protected readonly lang = signal<SignupLanguage>(this.translation?.currentLang() ?? 'da');
  protected readonly formatDkk = formatDkk;
  protected readonly sendTestEmail = signal(this.staffPreview);
  protected readonly draft = signal<PreviewDraft>({});
  protected readonly pronounFirstChoices = PRONOUN_FIRST_CHOICES;
  protected readonly pronounCodes = PRONOUN_CODES;
  protected readonly pronounChoice = toPronounChoice;
  protected readonly hasSecondPronoun = hasSecondPronoun;
  protected readonly activityDay = signal<string | null>(null);
  protected readonly activityType = signal('');
  private readonly assignedJuniorGroupIds = signal<ReadonlySet<number>>(new Set());
  protected readonly openedActivity = signal<string | null>(null);
  protected readonly openedActivityChoice = signal<string | null>(null);
  private activityChoiceTrigger = '';
  protected readonly loadedFoodUnavailable = signal(false);
  protected readonly retainedFood = signal<SignupRetainedFood[]>([]);
  protected readonly loadedWearUnavailable = signal(false);
  protected readonly wearOrders = signal<WearOrderDraft[]>([]);
  private wearSequence = 0;
  protected readonly prior = signal<JsonObject>({});
  protected readonly fetched = signal<PreviewConfig | null>(null);
  protected readonly failed = signal(false);
  protected readonly missingMainConfig = signal(false);
  protected readonly editId = signal<number | null>(null);
  protected readonly retrievalOpen = signal(false);
  protected readonly allowDraftReplacement = signal(false);
  protected readonly canResumeDraft = signal(false);
  protected readonly retrievalNeedsConfirmation = computed(
    () =>
      this.publicSignup &&
      this.editId() === null &&
      (JSON.stringify(this.draft()) !== JSON.stringify(draftFrom(this.pages())) || this.wearOrders().length > 0),
  );
  protected readonly context = computed(() => ({
    draft: this.draft(),
    previous: this.prior(),
    config: this.fetched()?.main ?? {},
    start: this.fetched()?.status.conventionStart ?? null,
    wearOrders: this.wearOrders(),
  }));
  protected readonly pages = computed(() => {
    const data = this.fetched();
    if (!data) return [];
    const dates = conventionDays(data.status.conventionStart, data.status.conventionEnd);
    const food = data.food.filter(
      serving =>
        !this.retainedFood().some(order => order.date === serving.date && order.mealPeriod === serving.mealPeriod),
    );
    return data.pages
      .map(page =>
        makePage(page.key, page.data, data.activities, data.runs, data.hero, dates, this.lang(), data.main, {
          ...data,
          food,
        }),
      )
      .filter(
        page =>
          !this.publicSignup ||
          !data.status.isLateSignup ||
          (!['activity', 'food', 'wear', 'junior'].includes(page.key) &&
            !page.sections.some(section => ['activities', 'food', 'wear'].includes(section.module ?? ''))),
      );
  });
  protected readonly minimumJuniorWishes = computed(() =>
    signupParticipantType(this.pages(), this.context()) === 'Juniordeltager'
      ? juniorMinimum(this.fetched()?.activityConfig ?? {})
      : 0,
  );
  protected readonly selectedJuniorWishes = computed(() => {
    const pages = this.pages();
    const submitted = payload(pages, this.context());
    // Count selections, not accepted wishes. Only the server can determine acceptance.
    return new Set(
      pages.flatMap(page =>
        page.sections.flatMap(section =>
          section.fields
            .filter(field => field.activityType === 'Junior' && !!submitted[page.key]?.[field.id])
            .map(field => field.id),
        ),
      ),
    ).size;
  });
  protected readonly wearCategory = computed(() => signupWearCategory(this.pages(), this.context()));
  private readonly submittedPages = computed(() => Object.values(payload(this.pages(), this.context())));
  private readonly activityAge = computed(() => {
    const birth = this.submittedPages().find(page => typeof page['birthdate'] === 'string')?.['birthdate'];
    // The engine uses convention start (Danish calendar day), or today when it is not configured.
    const reference =
      this.context().start ??
      new Intl.DateTimeFormat('sv-SE', {
        timeZone: 'Europe/Copenhagen',
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
      }).format(new Date());
    return signupAgeOn(typeof birth === 'string' ? birth : undefined, reference);
  });
  private readonly juniorPlus = computed(() => this.submittedPages().some(page => page['junior:plus'] === 'on'));
  private readonly juniorFields = computed(() =>
    this.pages()
      .flatMap(page => page.sections.flatMap(section => section.fields))
      .filter(f => f.activityType === 'Junior'),
  );
  private readonly juniorProgramme = computed(() =>
    juniorProgrammeEnvelopes(
      this.juniorFields()
        .filter(field => !this.activityKnownAgeExcluded(field))
        .flatMap(field => field.activityCandidateWindows ?? field.activityBlocks ?? []),
      this.fetched()?.activityConfig['day_cutoff'],
    ),
  );
  protected readonly availableWear = computed(() =>
    orderedWearItems(
      (this.fetched()?.wear ?? []).filter(item => this.wearPrice(item) !== undefined),
      this.lang(),
    ),
  );
  protected readonly activePages = computed(() => this.pages().filter(page => reachable(this.visibility(page.data))));
  protected readonly issuedWearOrders = computed(() => this.wearOrders().filter(order => !!order.issued));
  protected readonly hasVisibleWear = computed(() =>
    this.pages().some(
      page =>
        this.visibility(page.data) === 'normal' &&
        page.sections.some(section => section.module === 'wear' && this.visibility(section.data) === 'normal'),
    ),
  );

  private readonly selectedKey = linkedSignal<PreviewPage[], string | null>({
    source: this.activePages,
    computation: (pages, previous) => pages.find(page => page.key === previous?.value)?.key ?? pages[0]?.key ?? null,
  });
  protected readonly currentPage = computed(
    () => this.activePages().find(page => page.key === this.selectedKey()) ?? this.activePages()[0],
  );
  protected readonly stepIndex = computed(() => this.activePages().indexOf(this.currentPage()));
  protected readonly previousPage = computed(() => this.activePages()[this.stepIndex() - 1]);
  protected readonly nextPage = computed(() => this.activePages()[this.stepIndex() + 1]);
  protected readonly visitedCount = computed(
    () =>
      this.activePages().filter(page => page.key !== this.currentPage()?.key && this.visited().has(page.key)).length,
  );
  protected readonly foodReplacementUnsafe = computed(
    () =>
      this.loadedFoodUnavailable() &&
      this.pages().some(page => page.key === 'food' && this.visibility(page.data) === 'normal'),
  );
  protected readonly wearReplacementUnsafe = computed(
    () =>
      this.loadedWearUnavailable() &&
      this.pages().some(
        page =>
          this.visibility(page.data) === 'normal' &&
          page.sections.some(section => section.module === 'wear' && this.visibility(section.data) === 'normal'),
      ),
  );
  protected readonly editClosed = computed(() => {
    const status = this.fetched()?.status;
    return this.editId() !== null && !!status && (!status.signupEnd || status.isLateSignup || !status.isSignupOpen);
  });
  protected readonly canWrite = computed(
    () =>
      !this.staffPreview &&
      this.fetched()?.status.isSignupOpen === true &&
      (!this.publicSignup || this.fetched()?.status.publicSignupReleased === true) &&
      !this.editClosed() &&
      this.activePages().length > 0 &&
      !this.hasUnsupported() &&
      !this.foodReplacementUnsafe() &&
      !this.wearReplacementUnsafe(),
  );
  protected readonly hasUnsupported = computed(() =>
    this.pages().some(
      page =>
        this.visibility(page.data) === 'normal' &&
        page.sections.some(section => this.visibility(section.data) === 'normal' && unsupported(section.module)),
    ),
  );
  protected readonly paymentLink = internalPaymentLink;
  protected readonly state = this.session.state;
  protected readonly estimate = this.session.estimate;
  protected readonly bookmarkActive = this.session.bookmarkActive;
  protected readonly refreshStatus = this.session.refreshStatus;
  protected readonly busy = computed(
    () => this.refreshStatus() === 'pending' || ['loading', 'reviewing', 'confirming'].includes(this.state().kind),
  );
  protected readonly finished = computed(() =>
    ['confirmed', 'confirmation-unknown', 'already-confirmed'].includes(this.state().kind),
  );
  protected readonly identityFailed = computed(() => {
    const state = this.state();
    return state.kind === 'load-rejected' || (state.kind === 'request-failed' && state.operation === 'load');
  });
  protected readonly messageRows = computed(() => {
    const state = this.state();
    if (state.kind === 'loaded' || state.kind === 'load-rejected') {
      return (state.kind === 'loaded' ? state.prefill.warnings : state.prefill.errors).map(issue => ({
        page: '',
        issue,
      }));
    }
    if (state.kind === 'review-rejected' || state.kind === 'confirm-rejected') {
      return Object.entries(state.result.errors).flatMap(([page, list]) => list.map(issue => ({ page, issue })));
    }
    return [];
  });
  protected readonly isInput = isInput;
  protected readonly checked = checked;
  protected readonly moduleUnavailable = unsupported;

  constructor() {
    this.fetchConfig();
    if (this.publicSignup && this.route?.snapshot.fragment && !this.hasBookmark())
      this.location.replaceState('/signup');
    effect(() => {
      const current = this.state();
      if (current.kind === 'reviewed') this.focusAfterRender('preview-price');
      if (current.kind === 'review-rejected' || current.kind === 'confirm-rejected') {
        this.focusAfterRender('signup-review-errors');
      }
      if (current.kind === 'confirmed') {
        if (this.publicSignup) this.applyRegistrationLink(current.receipt.registrationLink);
        this.focusAfterRender('signup-confirmed');
      }
      if (
        this.publicSignup &&
        (current.kind === 'load-rejected' || (current.kind === 'request-failed' && current.operation === 'load'))
      ) {
        this.clearBookmark();
        this.retrievalOpen.set(true);
        this.focusAfterRender('signup-retrieval-error');
      }
      if (current.kind === 'loaded') {
        untracked(() => {
          this.retainedFood.set(current.prefill.retainedFood ?? []);
          this.assignedJuniorGroupIds.set(new Set(current.prefill.assignedJuniorGroupIds ?? []));
          const foodFields = this.pages().flatMap(page => page.sections.flatMap(section => section.fields));
          this.loadedFoodUnavailable.set(
            current.prefill.warnings.some(warning => warning.type === 'unknown_food') ||
              Object.entries(current.prefill.signup).some(
                ([key, value]) =>
                  key.startsWith('food:') &&
                  !foodFields.some(
                    field =>
                      field.id === key &&
                      field.options.some(
                        option =>
                          option.value ===
                          (typeof value === 'string' || typeof value === 'number' ? String(value) : ''),
                      ),
                  ),
              ),
          );
          const wear = prefillWearOrders(current.prefill.signup['wear_orders'], this.fetched()?.wear ?? []);
          this.wearOrders.set(wear.orders);
          this.wearSequence = Math.max(0, ...wear.orders.map(order => order.key));
          this.loadedWearUnavailable.set(wear.unavailable);
          this.prior.set(current.prefill.signup);
          this.draft.set(draftFrom(this.pages(), current.prefill.signup));
          this.editId.set(current.prefill.id);
          if (this.publicSignup) {
            this.bookmarkToken.set(null);
            this.applyRegistrationLink(current.prefill.registrationLink);
            this.retrievalOpen.set(false);
            this.canResumeDraft.set(false);
            this.allowDraftReplacement.set(false);
            this.resetProgress();
            this.focusAfterRender('signup-loaded-status');
          }
        });
      }
    });
    effect(() => {
      const current = this.state();
      const quoteWanted =
        this.refreshStatus() !== 'pending' &&
        this.canWrite() &&
        ['draft', 'loaded', 'review-rejected', 'confirm-rejected'].includes(current.kind);
      const submission = quoteWanted ? payload(this.pages(), this.context()) : null;
      const language = this.lang();
      untracked(() => (submission ? this.session.quoteLater(submission, language) : this.session.clearQuote()));
    });
  }

  protected fetchConfig(): void {
    this.failed.set(false);
    this.missingMainConfig.set(false);
    this.fetched.set(null);
    this.resetProgress();
    const pages = this.staffPreview
      ? this.api.staffPreviewPages()
      : this.api.pages().pipe(
          switchMap(links => {
            const sorted = [...links].sort((a, b) => a.order - b.order || a.key.localeCompare(b.key));
            return sorted.length
              ? forkJoin(sorted.map(link => this.api.page(link.key).pipe(map(data => ({ key: link.key, data })))))
              : of([]);
          }),
        );
    // Resolve the guarded resource first. A rejected staff preview does not load any other form data.
    pages
      .pipe(
        switchMap(definitions =>
          forkJoin({
            status: this.api.status(),
            pages: of(definitions),
            activities: this.api.activities(),
            hero: this.optionalConfig('hero'),
            food: configuredModule(definitions, 'food') ? this.api.food() : of([]),
            wear: configuredModule(definitions, 'wear') ? this.api.wear() : of([]),
            activityConfig: configuredModule(definitions, 'activities') ? this.api.config('activities') : of({}),
            main: this.api.config('main').pipe(
              catchError((error: unknown) => {
                if (error instanceof HttpErrorResponse && error.status === 404) this.missingMainConfig.set(true);
                return throwError(() => error);
              }),
            ),
          }),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: ({ status, pages, activities, hero, main, food, wear, activityConfig }) => {
          this.fetched.set({
            status,
            pages,
            activities: activities.activities,
            runs: activities.runs,
            juniorGroups: activities.juniorGroups ?? [],
            hero,
            food,
            wear,
            activityConfig,
            main: this.staffPreview ? { ...main, junior_signup_open: true } : main,
          });
          this.wearOrders.set([]);
          this.loadedWearUnavailable.set(false);
          this.draft.set(draftFrom(this.pages()));
        },
        error: () => this.failed.set(true),
      });
  }

  private readBookmark(fragment: string | null): string | null {
    return fragment && /^access=[A-F0-9]{64}$/.test(fragment) ? fragment.slice('access='.length) : null;
  }

  private applyRegistrationLink(path?: string): void {
    if (path && /^\/signup#access=[A-F0-9]{64}$/.test(path)) this.location.replaceState(path);
  }

  private clearBookmark(): void {
    this.bookmarkToken.set(null);
    if (this.publicSignup) this.location.replaceState('/signup');
  }

  protected openBookmark(): void {
    const token = this.bookmarkToken();
    if (!token || this.staffPreview || this.busy() || this.finished()) return;
    if (this.retrievalNeedsConfirmation() && !this.allowDraftReplacement()) return;
    this.allowDraftReplacement.set(false);
    this.canResumeDraft.set(this.editId() === null);
    this.session.loadBookmark(token);
  }

  protected refreshBookmark(): void {
    if (!this.busy()) this.session.refreshBookmark();
  }

  protected toggleRetrieval(): void {
    this.retrievalOpen.update(open => !open);
    this.allowDraftReplacement.set(false);
  }

  protected continueDraft(): void {
    if (!this.canResumeDraft() || !this.identityFailed() || this.busy()) return;
    this.session.startNew();
    this.clearBookmark();
    this.canResumeDraft.set(false);
    this.retrievalOpen.set(false);
    this.allowDraftReplacement.set(false);
    this.focusAfterRender('signup-step-title');
  }

  protected loadFrom(event: Event, id: Input, code: Input): void {
    event.preventDefault();
    if (this.staffPreview || this.busy() || this.finished()) return;
    if (this.retrievalNeedsConfirmation() && !this.allowDraftReplacement()) return;
    this.allowDraftReplacement.set(false);
    const preserveDraft =
      this.publicSignup && this.editId() === null && (!this.identityFailed() || this.canResumeDraft());
    this.canResumeDraft.set(preserveDraft);
    if (!preserveDraft) {
      this.loadedFoodUnavailable.set(false);
      this.retainedFood.set([]);
      this.loadedWearUnavailable.set(false);
      this.wearOrders.set([]);
      this.prior.set({});
      this.assignedJuniorGroupIds.set(new Set());
      this.draft.set(draftFrom(this.pages()));
      this.editId.set(null);
      this.resetProgress();
    }
    const value = code.currentValue;
    code.writeValue('');
    this.clearBookmark();
    this.session.load(id.currentValue.trim(), value);
    id.writeValue('');
  }

  protected reset(): void {
    this.session.startNew();
    this.clearBookmark();
    this.retrievalOpen.set(false);
    this.allowDraftReplacement.set(false);
    this.canResumeDraft.set(false);
    this.sendTestEmail.set(this.staffPreview);
    this.loadedFoodUnavailable.set(false);
    this.retainedFood.set([]);
    this.loadedWearUnavailable.set(false);
    this.wearOrders.set([]);
    this.prior.set({});
    this.assignedJuniorGroupIds.set(new Set());
    this.draft.set(draftFrom(this.pages()));
    this.editId.set(null);
    this.resetProgress();
  }

  protected pronounLabel(code: string): string {
    return pronounWord(code, this.lang() === 'da' ? 'Danish' : 'English');
  }

  protected updatePronoun(page: string, field: string, part: 'first' | 'second', value: string): void {
    const choice = toPronounChoice(this.fieldValue(page, field));
    if (part === 'first') {
      if (value && !PRONOUN_FIRST_CHOICES.some(code => code === value)) return;
      this.update(page, field, pronounValue(changeFirstPronoun(choice, value, false)));
    } else if (
      hasSecondPronoun(choice) &&
      (!value || PRONOUN_CODES.some(code => code === value && code !== choice.first))
    ) {
      this.update(page, field, pronounValue({ ...choice, second: value }));
    }
  }

  protected update(page: string, field: string, value: string): void {
    this.session.invalidateReview();
    this.draft.update(draft => updateDraft(this.pages(), draft, page, field, value));
  }

  protected advance(event: Event): void {
    event.preventDefault();
    if (this.busy()) return;
    const next = this.nextPage();
    if (next) {
      this.goToStep(next.key);
      return;
    }
    if (this.staffPreview) {
      this.sendTestEmail.set(this.staffPreview);
      this.session.reviewStaff(payload(this.pages(), this.context()), this.lang());
      return;
    }
    if (!this.canWrite() || this.identityFailed()) return;
    this.session.review(payload(this.pages(), this.context()), this.lang());
  }

  protected goToIssue(page: string, issue: SignupIssue): void {
    const wearId = issue['wear_id'];
    const module =
      issue.type === 'min_selection' && issue['module'] === 'hero'
        ? 'hero'
        : issue.type === 'missing_task' && issue['module'] === 'activities'
          ? 'activities'
          : '';
    const sectionIndex = this.pages()
      .find(item => item.key === page)
      ?.sections.findIndex(section => section.module === module);
    const target =
      module && sectionIndex !== undefined && sectionIndex >= 0
        ? `preview-section-${page}-${sectionIndex}`
        : issue.type === 'missing_junior' && this.minimumJuniorWishes()
          ? 'junior-requirement-' + page
          : issue.type === 'required_wear' &&
              typeof wearId === 'number' &&
              this.availableWear().some(item => item.id === wearId)
            ? 'wear-add-' + wearId
            : undefined;
    this.goToStep(page, typeof issue['id'] === 'string' ? issue['id'] : undefined, target);
  }

  protected goToStep(key: string, issueId?: string, issueTarget?: string): void {
    if (this.busy() || !this.activePages().some(page => page.key === key)) return;
    const leaving = this.currentPage();
    if (leaving?.key !== key) this.rememberStep(leaving);
    if (this.state().kind === 'reviewed') this.session.invalidateReview();
    this.selectedKey.set(key);
    if (leaving?.key !== key || issueId || issueTarget) {
      this.activityDay.set(null);
      this.activityType.set('');
      this.openedActivity.set(null);
      this.openedActivityChoice.set(null);
    }
    let focusId = issueId ? (this.controlId(key, issueId) ?? 'signup-step-title') : 'signup-step-title';
    if (!issueTarget && (issueId?.startsWith('activity:') || issueId?.startsWith('activity-group:'))) {
      const field = this.pages()
        .find(p => p.key === key)
        ?.sections.flatMap(s => s.fields)
        .find(f => f.id === issueId);
      if (field?.activityDay) {
        this.activityDay.set(field.activityDay);
        this.activityChoiceTrigger = focusId + '-choice-0';
        const unavailable = this.activityUnavailableReason(field);
        if (unavailable) {
          focusId = this.fieldValue(key, field.id) ? 'activity-stale-' + field.id : focusId + '-toggle';
        } else {
          this.openedActivityChoice.set(this.activityProjection(field, field.activityDay));
          focusId = this.activityChoiceTrigger;
        }
      }
    }
    this.element.nativeElement.querySelector('details.step-menu')?.removeAttribute('open');
    this.focusAfterRender(issueTarget ?? focusId);
  }

  protected hasJuniorProgrammeRestriction(): boolean {
    return this.wearCategory() === 3 && this.juniorPlus() && this.juniorProgramme().length > 0;
  }

  protected hasJuniorGroups(fields: PreviewField[]): boolean {
    return fields.some(field => field.juniorGroup);
  }

  protected daysForActivities(fields: PreviewField[]): string[] {
    return [
      ...new Set(fields.flatMap(field => (this.activityCalendarAllowed(field) ? this.activityDays(field) : []))),
    ].sort();
  }

  protected activityWeekday(day: string): string {
    const date = new Date(day + 'T12:00:00Z');
    return Number.isFinite(date.valueOf())
      ? new Intl.DateTimeFormat(this.lang() === 'da' ? 'da-DK' : 'en-GB', {
          weekday: 'short',
          timeZone: 'Europe/Copenhagen',
        }).format(date)
      : day;
  }

  protected activityDayLabel(day: string): string {
    return dayLabel(day, this.lang());
  }

  protected activityTypes(fields: PreviewField[]): string[] {
    const present = new Set(
      fields.filter(field => this.activityCalendarAllowed(field)).map(field => field.activityType),
    );
    const types: SignupActivity['type'][] = ['Scenario', 'BoardGame', 'Quest', 'Junior'];
    return types.filter(type => present.has(type));
  }

  protected activityTypeLabel(type: string): string {
    switch (type) {
      case 'Scenario':
        return this.copy('Rollespil', 'Roleplaying');
      case 'BoardGame':
        return this.copy('Brætspil', 'Board games');
      case 'Quest':
        return 'FastaQuests';
      case 'Junior':
        return 'Junior';
      default:
        return '';
    }
  }

  protected selectedActivityDay(fields: PreviewField[]): string {
    const selected = this.activityDay();
    const days = this.daysForActivities(fields);
    return selected === '' || (selected && days.includes(selected)) ? selected : (days[0] ?? '');
  }

  protected showsActivity(field: PreviewField, day: string): boolean {
    return (
      (!field.activityDay || !day || this.activityDays(field).includes(day)) &&
      (!field.activityType || !this.activityType() || field.activityType === this.activityType())
    );
  }

  protected hasActivityChoices(field: PreviewField): boolean {
    return field.options.some(
      option => !this.activityOptionDisabled(option, field) && this.choiceVisibility(option, field) !== 'hidden',
    );
  }

  protected activityGroups(
    fields: PreviewField[],
    page: string,
  ): { day: string; slots: { time: string; fields: { field: PreviewField; index: number }[] }[] }[] {
    const groups = new Map<string, Map<string, { field: PreviewField; index: number }[]>>();
    const day = this.selectedActivityDay(fields);
    fields.forEach((field, index) => {
      if (!field.activityDay || !this.showsActivity(field, day) || this.visibility(field.data, field.id) === 'hidden')
        return;
      if (!this.activityCalendarAllowed(field) && !this.fieldValue(page, field.id)) return;
      for (const projectedDay of this.activityDays(field).filter(d => !day || d === day)) {
        const time =
          (field.activityBlocks ?? [])
            .filter(block => block.day === projectedDay)
            .map(block => block.startsAt)
            .sort()[0] ?? '';
        const slots = groups.get(projectedDay) ?? new Map<string, { field: PreviewField; index: number }[]>();
        const cards = slots.get(time) ?? [];
        cards.push({ field, index });
        slots.set(time, cards);
        groups.set(projectedDay, slots);
      }
    });
    return [...groups]
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([day, slots]) => ({
        day,
        slots: [...slots].sort(([a], [b]) => a.localeCompare(b)).map(([time, fields]) => ({ time, fields })),
      }));
  }

  protected staleActivityFields(fields: PreviewField[], page: string): PreviewField[] {
    return fields.filter(
      field => field.activityDay && this.fieldValue(page, field.id) && !!this.activityUnavailableReason(field),
    );
  }

  protected activityTimeline(
    fields: PreviewField[],
    day: string,
  ): { start: number; end: number; ticks: { label: string; position: number }[] } | null {
    const blocks = fields
      .filter(field => this.activityCalendarAllowed(field))
      .flatMap(field => field.activityBlocks ?? [])
      .filter(block => block.day === day);
    const times = blocks.flatMap(b => [Date.parse(b.startsAt), Date.parse(b.endsAt)]).filter(Number.isFinite);
    if (!times.length) return null;
    const hour = 3600000;
    const start = Math.floor(Math.min(...times) / hour) * hour;
    const end = Math.max(start + hour, Math.ceil(Math.max(...times) / hour) * hour);
    const interval = Math.max(1, Math.ceil((end - start) / hour / 6)) * hour;
    const ticks = [];
    for (let time = start; time <= end; time += interval)
      ticks.push({
        label: this.activityStart(new Date(time).toISOString()),
        position: ((time - start) * 100) / (end - start),
      });
    return { start, end, ticks };
  }

  protected activityBars(
    field: PreviewField,
    timeline: { start: number; end: number },
    day: string,
  ): { left: number; width: number; time: string }[] {
    const duration = timeline.end - timeline.start;
    return (field.activityBlocks ?? [])
      .filter(block => block.day === day)
      .flatMap(block => {
        const start = Date.parse(block.startsAt),
          end = Date.parse(block.endsAt);
        if (!Number.isFinite(start) || !Number.isFinite(end) || end <= start) return [];
        return [
          {
            left: ((start - timeline.start) * 100) / duration,
            width: ((end - start) * 100) / duration,
            time: this.activityStart(block.startsAt) + '–' + this.activityStart(block.endsAt),
          },
        ];
      });
  }

  private activityDays(field: PreviewField): string[] {
    if (field.juniorGroup && field.activityDay) return [field.activityDay];
    return [...new Set((field.activityBlocks ?? []).map(block => block.day))];
  }

  protected activityProjection(field: PreviewField, day: string): string {
    return `${field.id}/${day}`;
  }

  protected activityDetailForDay(field: PreviewField, day: string): string {
    if (field.juniorGroup) return field.detail ?? this.activityDayLabel(day);
    const format = new Intl.DateTimeFormat(this.lang() === 'da' ? 'da-DK' : 'en-GB', {
      timeZone: 'Europe/Copenhagen',
      weekday: 'short',
      hour: '2-digit',
      minute: '2-digit',
    });
    return (field.activityBlocks ?? [])
      .filter(block => block.day === day)
      .flatMap(block => {
        const start = new Date(block.startsAt),
          end = new Date(block.endsAt);
        return Number.isFinite(start.valueOf()) && Number.isFinite(end.valueOf()) && end >= start
          ? [format.formatRange(start, end)]
          : [];
      })
      .join(' · ');
  }

  protected activityStart(time: string): string {
    const date = new Date(time);
    return Number.isFinite(date.valueOf())
      ? new Intl.DateTimeFormat(this.lang() === 'da' ? 'da-DK' : 'en-GB', {
          timeZone: 'Europe/Copenhagen',
          hour: '2-digit',
          minute: '2-digit',
        }).format(date)
      : this.copy('Ukendt tid', 'Unknown time');
  }

  protected toggleActivityDetail(projection: string): void {
    this.openedActivityChoice.set(null);
    this.openedActivity.set(this.openedActivity() === projection ? null : projection);
  }

  protected toggleActivityChoice(
    projection: string,
    inputId: string,
    trigger: string,
    page: string,
    field: PreviewField,
  ): void {
    if (this.activityAgeReason(field)) return;
    if (this.openedActivityChoice() === projection) {
      this.closeActivityChoice();
      return;
    }
    this.openedActivity.set(null);
    this.openedActivityChoice.set(projection);
    this.activityChoiceTrigger = trigger;
    const value = this.fieldValue(page, field.id);
    const selected = field.options.find(
      option =>
        option.value === value &&
        !this.activityOptionDisabled(option, field) &&
        this.choiceVisibility(option, field) !== 'hidden',
    );
    const first = field.options.find(
      option => !this.activityOptionDisabled(option, field) && this.choiceVisibility(option, field) !== 'hidden',
    );
    this.focusAfterRender(inputId + '-wish-' + (selected?.value ?? first?.value ?? 'none'));
  }

  protected closeActivityChoice(): void {
    this.openedActivityChoice.set(null);
    if (this.activityChoiceTrigger) this.focusAfterRender(this.activityChoiceTrigger);
  }

  protected isAssignedJuniorGroup(field: PreviewField): boolean {
    return (
      field.juniorGroup === true && this.assignedJuniorGroupIds().has(Number(field.id.slice('activity-group:'.length)))
    );
  }

  private sameAssignedGroupRoles(field: PreviewField, value: string): boolean {
    if (!this.isAssignedJuniorGroup(field)) return true;
    const previous = Number(this.prior()[field.id]);
    const next = Number(value);
    const count = this.activityPriorityCount();
    const roles = (choice: number) =>
      choice > 0 && choice <= count ? 'player' : choice === count + 1 ? 'gm' : choice === count + 2 ? 'both' : '';
    return roles(previous) !== '' && roles(previous) === roles(next);
  }

  protected chooseActivity(page: string, field: PreviewField, value: string): void {
    if (!this.sameAssignedGroupRoles(field, value)) return;
    const option = field.options.find(item => item.value === value);
    if (
      value &&
      (!option || this.activityOptionDisabled(option, field) || this.choiceVisibility(option, field) === 'hidden')
    )
      return;
    this.update(page, field.id, value);
    this.closeActivityChoice();
  }

  protected activityShortChoice(field: PreviewField, value: string): string {
    if (!value) return this.copy('Vælg', 'Choose');
    const count = this.activityPriorityCount();
    const number = Number(value);
    if (number >= 1 && number <= count) return this.copy(`${number}. prio`, `P${number}`);
    const role = field.activityType === 'BoardGame' ? this.copy('RF', 'GG') : this.copy('SL', 'GM');
    if (number === count + 1) return role;
    if (number === count + 2) return role + ' + 1';
    return value;
  }

  protected activityCompactChoice(value: string): string {
    const number = Number(value);
    return number >= 1 && number <= this.activityPriorityCount() ? value : '✓';
  }

  private activityPriorityCount(): number {
    const choices = this.fetched()?.activityConfig['choices'] as JsonObject | undefined;
    const priorities = choices?.['prio'] as JsonObject | undefined;
    const values = priorities?.[this.lang()];
    return Array.isArray(values) ? values.length : 0;
  }

  protected activityChoiceLabel(page: string, field: PreviewField): string {
    const value = this.fieldValue(page, field.id);
    return this.label(field.options.find(option => option.value === value)?.text) || value;
  }

  protected activityCategoryAllowed(field: PreviewField): boolean {
    const category = this.wearCategory();
    if (category === undefined) return true;
    if (category === 4) return false;
    if (category !== 3) return field.activityType !== 'Junior';
    if (field.activityType === 'Junior') return true;
    if (!this.juniorPlus()) return false;
    // Keep the full relevant Junior day programme free, including breaks. Existing stale
    // choices are still shown by activityCalendarAllowed so they can be removed explicitly.
    return !(field.activityBlocks ?? []).some(window =>
      this.juniorProgramme().some(
        envelope => Date.parse(window.startsAt) < envelope.end && Date.parse(window.endsAt) > envelope.start,
      ),
    );
  }

  private activityKnownAgeExcluded(field: PreviewField): boolean {
    const age = this.activityAge();
    const minimum = field.activityMinAge ?? null;
    const maximum = field.activityMaxAge ?? null;
    return age !== undefined && ((minimum !== null && age < minimum) || (maximum !== null && age > maximum));
  }

  private activityCalendarAllowed(field: PreviewField): boolean {
    return (
      (this.activityCategoryAllowed(field) && !this.activityKnownAgeExcluded(field)) ||
      this.submittedPages().some(page => !!page[field.id])
    );
  }

  protected activityAgeReason(field: PreviewField): string {
    const minimum = field.activityMinAge ?? null;
    const maximum = field.activityMaxAge ?? null;
    if (minimum === null && maximum === null) return '';
    const age = this.activityAge();
    if (age === undefined) {
      return minimum !== null
        ? this.copy(
            `Minimumsalder: ${minimum} år. Angiv din fødselsdato først.`,
            `Minimum age: ${minimum}. Enter your date of birth first.`,
          )
        : this.copy(
            `Maksimumsalder: ${maximum} år. Angiv din fødselsdato først.`,
            `Maximum age: ${maximum}. Enter your date of birth first.`,
          );
    }
    if (minimum !== null && age < minimum) return this.copy(`Minimumsalder: ${minimum} år`, `Minimum age: ${minimum}`);
    if (maximum !== null && age > maximum) return this.copy(`Maksimumsalder: ${maximum} år`, `Maximum age: ${maximum}`);
    return '';
  }

  protected activityUnavailableReason(field: PreviewField): string {
    return !this.activityCategoryAllowed(field)
      ? this.copy('Ikke tilgængelig med din deltagertype', 'Unavailable for your participant type')
      : this.activityAgeReason(field);
  }

  protected hasOverlappingActivity(field: PreviewField, fields: PreviewField[], day: string): boolean {
    return fields.some(
      other =>
        field.id !== other.id &&
        this.activityCategoryAllowed(other) &&
        !this.activityKnownAgeExcluded(other) &&
        (field.activityCandidateWindows ?? (field.activityBlocks ?? []).filter(a => a.day === day)).some(a =>
          (other.activityCandidateWindows ?? other.activityBlocks ?? []).some(
            b => Date.parse(a.startsAt) < Date.parse(b.endsAt) && Date.parse(a.endsAt) > Date.parse(b.startsAt),
          ),
        ),
    );
  }

  protected activityOptionDisabled(option: PreviewField['options'][number], field: PreviewField): boolean {
    if (
      !this.sameAssignedGroupRoles(field, option.value) ||
      this.activityUnavailableReason(field) ||
      this.choiceVisibility(option, field) === 'disabled'
    )
      return true;
    const count = this.activityPriorityCount();
    if (!count || Number(option.value) <= count) return false;
    if (childLodgingPolicy(this.context())) return true;
    const language = field.activityGmLanguage;
    if (language === 'Danish' || language === 'English') {
      const code = language === 'Danish' ? 'da' : 'en';
      const key = language === 'Danish' ? 'activity_language:dansk' : 'activity_language:engelsk';
      return !this.submittedPages().some(page => page['main_lang'] === code || page[key] === 'on');
    }
    return false;
  }

  protected hasStep(key: string): boolean {
    return this.activePages().some(page => page.key === key);
  }

  protected pageTitle(page: PreviewPage): string {
    return this.label(page.data['title']) || this.label(page.data['slug']) || page.key;
  }

  protected stepStatus(page: PreviewPage): string {
    if (page.key === this.currentPage()?.key) return this.copy('Aktuelt trin', 'Current step');
    if (this.visited().has(page.key)) return this.copy('Besøgt', 'Visited');
    return this.copy('Kommende', 'Upcoming');
  }

  protected controlId(page: string, issueId: string): string | undefined {
    if (!issueId) return undefined;
    const definition = this.activePages().find(item => item.key === page);
    for (const [sectionIndex, section] of definition?.sections.entries() ?? []) {
      if (!reachable(this.visibility(section.data))) continue;
      const fieldIndex = section.fields.findIndex(
        item => item.id === issueId && isInput(item) && reachable(this.visibility(item.data, item.id)),
      );
      if (fieldIndex >= 0) return `preview-${page}-${sectionIndex}-${fieldIndex}`;
    }
    return undefined;
  }

  protected answersForReview(page: PreviewPage): { title: string; value: string }[] {
    const submitted = payload([page], this.context())[page.key] ?? {};
    const answers = page.sections.flatMap(section =>
      section.fields.flatMap(field => {
        const value = submitted[field.id];
        if (typeof value !== 'string' || !value || (field.type === 'checkbox' && !checked(value))) return [];
        const choice = field.options.find(option => option.value === value);
        return [
          {
            title: [
              this.label(field.text) || field.id,
              field.activityType || field.id.startsWith('hero:') ? field.detail : undefined,
            ]
              .filter(Boolean)
              .join(' · '),
            value:
              field.type === 'checkbox'
                ? this.copy('Valgt', 'Selected')
                : field.type === 'pronouns'
                  ? pronounText(value, this.lang() === 'da' ? 'Danish' : 'English')
                  : this.label(choice?.text) || value,
          },
        ];
      }),
    );
    if (page.key === 'food') {
      answers.push(
        ...this.retainedFood().map(order => ({
          title: dayLabel(order.date, this.lang()) + ' · ' + this.label({ ...order.name }),
          value:
            order.quantity +
            ' × ' +
            this.copy('Tildelt af arrangør (kan ikke ændres)', 'Assigned by staff (read-only)'),
        })),
      );
    }
    if (Array.isArray(submitted['wear_orders'])) {
      for (const order of this.wearOrders()) {
        if (order.issued) {
          answers.push({
            title: this.wearLabel(order.issued.name),
            value: `${this.issuedWearText(order)} · ${this.copy('Udleveret', 'Issued')}`,
          });
          continue;
        }
        const item = this.wearItem(order.wearId);
        if (!item) continue;
        const variant = this.wearVariant(order);
        const attributes = (variant?.kinds ?? []).map(kind =>
          this.wearLabel(kind.attributes.find(a => a.id === order.attributes[kind.kind.toLowerCase()])?.name),
        );
        answers.push({
          title: this.wearLabel(item.name),
          value: [String(order.amount) + ' ×', ...attributes.filter(Boolean)].join(' '),
        });
      }
    }
    return answers;
  }

  protected remainingFor(total: number, paid: number): number {
    return Math.max(0, total - paid);
  }

  protected issuedWearText(order: WearOrderDraft): string {
    return [
      String(order.amount) + ' ×',
      ...(order.issued?.attributeNames ?? []).map(name => this.wearLabel(name)).filter(Boolean),
    ].join(' ');
  }

  protected wearLabel(value: { da?: string | null; en?: string | null } | undefined): string {
    return wearOptionLabel(value, this.lang());
  }

  protected wearKind(kind: SignupWearItem['variants'][number]['kinds'][number]['kind']): string {
    return wearKindLabel(kind, this.lang());
  }

  protected wearGroup(item: SignupWearItem) {
    return wearGroupChoices(item, this.lang());
  }

  protected wearAttributes(kind: SignupWearItem['variants'][number]['kinds'][number]) {
    return orderedWearAttributes(kind, this.lang());
  }

  protected wearItem(id: number): SignupWearItem | undefined {
    return this.fetched()?.wear.find(item => item.id === id);
  }

  protected wearPrice(item: SignupWearItem): number | undefined {
    return signupWearPrice(item, this.wearCategory());
  }

  protected wearVariant(order: WearOrderDraft) {
    return this.wearItem(order.wearId)?.variants.find(v => v.variant === order.variant);
  }

  protected addWear(item: SignupWearItem): void {
    if (this.wearPrice(item) === undefined) return;
    this.session.invalidateReview();
    const key = ++this.wearSequence;
    const variant = item.variants.length === 1 ? item.variants[0] : undefined;
    this.wearOrders.update(rows => [
      ...rows,
      {
        key,
        wearId: item.id,
        variant: variant?.variant ?? null,
        amount: 1,
        attributes: wearCompatibleAttributes(variant, {}),
      },
    ]);
    const firstChoice = variant?.kinds.find(kind => kind.attributes.length > 1);
    this.focusAfterRender(
      item.variants.length > 1
        ? `wear-variant-${key}`
        : firstChoice
          ? `wear-attribute-${key}-${firstChoice.kind}`
          : `wear-quantity-${key}`,
    );
  }

  protected changeWearVariant(order: WearOrderDraft, value: string): void {
    if (order.issued) return;
    const variant = value ? this.wearItem(order.wearId)?.variants.find(v => v.variant === Number(value)) : undefined;
    this.session.invalidateReview();
    this.wearOrders.update(rows =>
      rows.map(row =>
        row.key === order.key
          ? {
              ...row,
              variant: variant?.variant ?? null,
              attributes: wearCompatibleAttributes(variant, row.attributes),
            }
          : row,
      ),
    );
  }

  protected changeWearAttribute(order: WearOrderDraft, kind: string, value: string): void {
    if (order.issued) return;
    this.session.invalidateReview();
    const variant = this.wearVariant(order);
    const key = kind.toLowerCase();
    this.wearOrders.update(rows =>
      rows.map(row => {
        if (row.key !== order.key) return row;
        const attributes = { ...row.attributes, [key]: value ? Number(value) : 0 };
        return { ...row, attributes: wearCompatibleAttributes(variant, attributes) };
      }),
    );
  }

  protected changeWearAmount(order: WearOrderDraft, value: string): void {
    if (order.issued) return;
    this.session.invalidateReview();
    this.wearOrders.update(rows => rows.map(row => (row.key === order.key ? { ...row, amount: Number(value) } : row)));
  }

  protected removeWear(order: WearOrderDraft): void {
    if (order.issued) return;
    this.session.invalidateReview();
    this.wearOrders.update(rows => rows.filter(row => row.key !== order.key));
    this.focusAfterRender(`wear-add-${order.wearId}`);
  }

  protected readonly lodgingCards = lodgingCards;
  protected readonly isSleepingTicket = isSleepingTicket;

  protected familyOnly(): boolean {
    return childLodgingPolicy(this.context());
  }

  protected lodgingTitle(card: LodgingCard): string {
    const names: Record<LodgingKind, [string, string]> = {
      regular: ['Almindelig sovesal', 'Standard dormitory'],
      sober: ['Stille- og ædrusovesal', 'Quiet and sober dormitory'],
      youth: ['Ungdomssovesal', 'Youth dormitory'],
      organizer: ['Arrangørsovesal', 'Organizer dormitory'],
      family: ['FastaFamily', 'FastaFamily'],
    };
    return this.copy(...names[card.kind]);
  }

  protected lodgingDescription(card: LodgingCard): string {
    return card.description ? this.label(card.description.text).split('\n').slice(1).join('\n').trim() : '';
  }

  protected lodgingRule(card: LodgingCard): string {
    const rules: Record<LodgingKind, [string, string]> = {
      regular: ['Ikke tilgængelig med dine nuværende valg.', 'Unavailable with your current choices.'],
      sober: ['Ikke tilgængelig med dine nuværende valg.', 'Unavailable with your current choices.'],
      youth: ['For deltagere på 15–17 år.', 'For participants aged 15–17.'],
      organizer: ['For deltagere, der tilmelder sig som arrangør.', 'For participants signing up as organizers.'],
      family: ['Kræver overnatning alle dage.', 'Requires an all-nights accommodation ticket.'],
    };
    return this.copy(...rules[card.kind]);
  }

  protected lodgingFieldVisible(field: PreviewField, cards: LodgingCard[]): boolean {
    return !cards.some(card => card.field === field || card.description === field);
  }

  protected fieldIssues(page: string, id: string): SignupIssue[] {
    return this.messageRows()
      .filter(row => row.page === page && row.issue['id'] === id)
      .map(row => row.issue);
  }

  private focusAfterRender(id: string): void {
    afterNextRender(
      () => {
        const root = this.element.nativeElement;
        const match = root.ownerDocument.getElementById(id);
        if (match instanceof HTMLElement && root.contains(match)) match.focus();
        else root.querySelector<HTMLElement>('#signup-step-title')?.focus();
      },
      { injector: this.injector },
    );
  }

  private rememberStep(page: PreviewPage | undefined): void {
    if (page) this.visited.update(previous => new Set([...previous, page.key]));
  }

  private resetProgress(): void {
    this.selectedKey.set(null);
    this.visited.set(new Set());
    this.openedActivity.set(null);
    this.openedActivityChoice.set(null);
  }

  protected confirm(): void {
    if (this.staffPreview) this.session.confirmStaff(this.sendTestEmail());
    else if (this.canWrite()) this.session.confirm();
  }

  protected changeLanguage(lang: SignupLanguage): void {
    this.session.invalidateReview();
    this.sendTestEmail.set(this.staffPreview);
    this.lang.set(lang);
    this.translation?.setLanguage(lang);
  }

  protected label(value: JsonValue | undefined): string {
    const config = this.fetched()?.main['text_replacement'];
    return translated(value, this.lang()).replace(/\[replace\](\w+)\[\/replace\]/g, (_, key: string) =>
      config && typeof config === 'object' && !Array.isArray(config)
        ? translated(config[key], this.lang()) || this.copy('snart', 'soon')
        : this.copy('snart', 'soon'),
    );
  }

  protected copy(da: string, en: string): string {
    return this.lang() === 'da' ? da : en;
  }

  protected visibility(data: JsonObject, ownId?: string): JsonValue {
    if (
      this.publicSignup &&
      this.fetched()?.status.isLateSignup &&
      (data['text_id'] === 'practical-junior-reserve-text' || data['text_id'] === 'practical-junior-closed-text')
    )
      return 'hidden';
    return display(data, this.context(), ownId);
  }

  protected choiceVisibility(option: PreviewField['options'][number], field: PreviewField): JsonValue {
    if (
      this.publicSignup &&
      this.fetched()?.status.isLateSignup &&
      field.id === 'participant' &&
      (option.value === 'Juniordeltager' || option.value === '')
    )
      return option.value ? 'disabled' : 'hidden';
    return optionStatus(option, field, this.context());
  }

  protected required(field: PreviewField): boolean {
    return required(field, this.context());
  }

  protected digits(field: PreviewField): boolean {
    return flag(field.data['digits_only']);
  }

  protected fieldValue(page: string, field: string): string {
    return this.draft()[page]?.[field] ?? '';
  }

  protected inputType(type: string): string {
    return { date: 'date', email: 'email', telephone: 'tel' }[type] ?? 'text';
  }

  protected warning(page: string, issue: SignupIssue): string {
    if (issue.type === 'min_selection' && issue['module'] === 'hero') {
      const minimum = Number(this.fetched()?.hero['min_select']);
      return Number.isInteger(minimum) && minimum > 0
        ? this.copy(`Heltestyrken: Vælg mindst ${minimum} vagter.`, `Hero Force: Choose at least ${minimum} shifts.`)
        : this.copy('Heltestyrken: Vælg de krævede vagter.', 'Hero Force: Choose the required shifts.');
    }
    if (issue.type === 'missing_task' && issue['module'] === 'activities') {
      return issue['category'] === 'gm'
        ? this.copy(
            'Vælg mindst en aktivitet som spilleder, fordi du har valgt at være spilleder.',
            'Choose at least one activity as a game master because you opted to be a game master.',
          )
        : this.copy(
            'Vælg mindst en aktivitet som regelformidler, fordi du har valgt at være regelformidler.',
            'Choose at least one activity as a rules facilitator because you opted to be a rules facilitator.',
          );
    }
    if (issue.type === 'junior_group_retained') {
      const title = this.label(issue['name']);
      return this.copy(
        `Dit tidligere Junior-ønske (${title}) kan ikke vælges lige nu. Det er bevaret i din tilmelding.`,
        `Your previous Junior preference (${title}) cannot be selected right now. It has been retained in your registration.`,
      );
    }
    if (issue.type === 'missing_junior') {
      const minimum = issue['minimum'];
      const accepted = issue['accepted'];
      if (
        typeof minimum === 'number' &&
        Number.isInteger(minimum) &&
        minimum > 0 &&
        typeof accepted === 'number' &&
        Number.isInteger(accepted) &&
        accepted >= 0 &&
        accepted < minimum
      ) {
        return this.copy(
          `Du har ${accepted} af mindst ${minimum} gyldige Junior-aktivitetsvalg. Vælg ${minimum - accepted} mere for at fortsætte.`,
          `You have ${accepted} of at least ${minimum} valid Junior activity choices. Select ${minimum - accepted} more to continue.`,
        );
      }
      const configured = this.minimumJuniorWishes();
      return configured
        ? this.copy(
            `Vælg mindst ${configured} gyldige Junior-aktiviteter.`,
            `Select at least ${configured} valid Junior activities.`,
          )
        : this.copy('Vælg de krævede Junior-aktiviteter.', 'Select the required Junior activities.');
    }
    if (issue.type === 'wear_received') {
      return this.copy(
        'Udleveret wear kan kun ændres af en arrangør. Hent din tilmelding igen, og kontakt Wear ved behov for ombytning eller returnering.',
        'Only staff can change issued wear. Load your signup again and contact Wear if you need an exchange or return.',
      );
    }
    if (issue.type === 'wear_order_fail') {
      const item = typeof issue['wear_id'] === 'number' ? this.wearItem(issue['wear_id']) : undefined;
      const name = this.wearLabel(item?.name);
      const message = this.copy(
        'Vælg alle de nødvendige egenskaber til bestillingen.',
        'Choose every required option for the order.',
      );
      return name ? `${name}: ${message}` : message;
    }
    if (issue.type === 'required_wear') {
      const item = typeof issue['wear_id'] === 'number' ? this.wearItem(issue['wear_id']) : undefined;
      const name = this.wearLabel(item?.name);
      return name
        ? this.copy(`Tilføj den påkrævede vare: ${name}.`, `Add the required item: ${name}.`)
        : this.copy('Tilføj den påkrævede wear-vare.', 'Add the required wear item.');
    }
    const id = typeof issue['id'] === 'string' ? issue['id'] : '';
    const field = this.pages()
      .find(item => item.key === page)
      ?.sections.flatMap(section => section.fields)
      .find(item => item.id === id);
    const section = this.pages()
      .find(item => item.key === page)
      ?.sections.find(item => item.data['section_id'] === id);
    const local = field?.data['errors'];
    const explanation =
      local && typeof local === 'object' && !Array.isArray(local) ? this.label(local[issue.type]) : '';
    if (explanation) return [this.label(field?.text), explanation].filter(Boolean).join(': ');
    const messages: Record<string, [string, string]> = {
      continuation_attendance: [
        typeof issue['day'] === 'string'
          ? `Aktiviteten fortsætter ${this.activityDayLabel(issue['day'])}. Vælg også indgang til den dag, eller vælg en anden aktivitet.`
          : 'Vælg indgang til alle dage, hvor aktiviteten har spilleblokke, eller vælg en anden aktivitet.',
        typeof issue['day'] === 'string'
          ? `The activity continues on ${this.activityDayLabel(issue['day'])}. Add admission for that day or choose another activity.`
          : 'Choose admission for every day the activity has play blocks, or choose another activity.',
      ],
      junior_continuation_overlap: [
        'En spilleblok i aktiviteten overlapper med en Junior-aktivitet. Vælg en anden aktivitet.',
        'A block of this activity overlaps with a Junior activity. Choose another activity.',
      ],
      exclusive_overlap: [
        'Du har valgt to tidseksklusive aktiviteter med samme prioritet, som overlapper. Vælg en anden prioritet for den ene.',
        'Two time-exclusive activities with the same priority overlap. Choose another priority for one of them.',
      ],
      unknown_food: [
        'Et allerede bestilt måltid kan ikke vises i formularen.',
        'An existing meal order cannot be represented in the form.',
      ],
      no_food: ['Det valgte måltid findes ikke længere.', 'The selected meal is no longer available.'],
      junior_group_assigned: [
        'Du har en tildelt plads i dette Junior-spil. Kontakt Junior-holdet for at fjerne ønsket eller ændre rolle.',
        'You have an assigned place in this Junior game. Contact the Junior team to remove the preference or change role.',
      ],
      grouped_run: [
        'Vælg Junior-aktiviteten for dagen, ikke en bestemt afvikling.',
        'Choose the Junior activity for the day, not a specific occurrence.',
      ],
      full_run: id.startsWith('activity-group:')
        ? [
            'Der er ikke flere ledige spillerønsker til dette Junior-spil.',
            'This Junior game has no remaining player preferences.',
          ]
        : ['Der er ikke flere spillerpladser til denne afvikling.', 'This occurrence has no remaining player places.'],
      no_game_masters: [
        'Denne aktivitet tilbyder ikke spilleder- eller regelformidlerpladser.',
        'This activity does not offer facilitator or game master places.',
      ],
      game_master_language: [
        'Vælg et sprog, som passer med spillederens sprogkrav.',
        'Choose a language meeting the game master language requirement.',
      ],
      game_master_age: [
        'Du opfylder ikke alderskravet til spilledere.',
        'You do not meet the age requirement for game masters.',
      ],
      age_min: [
        typeof issue['min_age'] === 'number'
          ? `Minimumsalderen er ${issue['min_age']} år. Fjern ønsket, eller vælg en anden aktivitet.`
          : 'Du opfylder ikke aktivitetens alderskrav.',
        typeof issue['min_age'] === 'number'
          ? `The minimum age is ${issue['min_age']}. Remove the preference or choose another activity.`
          : 'You do not meet the activity age requirement.',
      ],
      age_max: [
        typeof issue['max_age'] === 'number'
          ? `Maksimumsalderen er ${issue['max_age']} år. Fjern ønsket, eller vælg en anden aktivitet.`
          : 'Du opfylder ikke aktivitetens alderskrav.',
        typeof issue['max_age'] === 'number'
          ? `The maximum age is ${issue['max_age']}. Remove the preference or choose another activity.`
          : 'You do not meet the activity age requirement.',
      ],
      junior_transition_staff: [
        'Din tidligere tilmelding har entré, overnatning eller bestillinger, som vi ikke kan ændre her. Kontakt Fastaval IT, eller behold deltagelse i resten af Fastaval.',
        'Your previous signup has admission, accommodation or orders we cannot change here. Contact Fastaval IT, or keep admission to the rest of Fastaval.',
      ],
      family_sleeping_required: [
        'Vælg FastaFamily med en ledsagende voksen for at købe overnatning til en deltager under 15 år. FastaFamily kræver overnatning alle dage.',
        'Choose FastaFamily with an accompanying adult to purchase accommodation for someone under 15. FastaFamily requires an all-nights accommodation ticket.',
      ],
      price_changed: [
        'Prisen har ændret sig. Gennemgå tilmeldingen igen før du bekræfter.',
        'The price changed. Review the signup again before confirming.',
      ],
      signup_changed: [
        'Tilmeldingen er ændret siden din gennemgang. Hent din tilmelding igen, hvis du redigerer den, eller genindlæs siden, før du fortsætter.',
        'The signup changed since your review. Load your existing signup again if editing, or reload the page before continuing.',
      ],
      review_required: [
        'Gennemgå tilmeldingen igen, før du kan bekræfte.',
        'Review the signup again before confirming.',
      ],
      signup_closed: ['Tilmeldingen er lukket.', 'Signup is closed.'],
      signup_edit_closed: [
        'Fristen for at ændre din tilmelding er overskredet.',
        'The deadline for editing your signup has passed.',
      ],
      access_unavailable: [
        'Linket er udløbet eller ikke længere gyldigt. Hent din tilmelding med nummer og kode.',
        'This link has expired or is no longer valid. Find your signup with your number and code.',
      ],
      wrong_info: ['Nummer/e-mail og kode passer ikke sammen.', 'The number/email and code do not match.'],
      required: ['Feltet skal udfyldes.', 'This field is required.'],
      wrong_enum: ['Vælg en gyldig mulighed på listen.', 'Choose a valid option from the list.'],
      late_selection_closed: [
        'Aktiviteter, mad, wear og Fastaval Junior er nu lukket. Genindlæs tilmeldingen, før du fortsætter.',
        'Activities, food, wear and Fastaval Junior have now closed. Reload the signup before continuing.',
      ],
      admission_invalid: [
        'Din billettype og deltagertype stemmer ikke overens. Kontakt Fastaval, før du fortsætter.',
        'Your ticket and participant types do not match. Contact Fastaval before continuing.',
      ],
      pronouns_fail: ['Vælg gyldige pronomener eller Spørg mig.', 'Choose valid pronouns or Ask me.'],
      no_entry: [
        'Der er ikke konfigureret en tilgængelig billet til dette valg. Kontakt arrangøren.',
        'No available ticket is configured for this choice. Contact the organizer.',
      ],
      several_entries: [
        'Flere tilgængelige billetter passer til dette valg. Kontakt arrangøren.',
        'More than one available ticket matches this choice. Contact the organizer.',
      ],
      signup_config_missing: [
        'Tilmeldingens hovedkonfiguration mangler. Kontakt arrangøren.',
        'The main signup configuration is missing. Contact the organizer.',
      ],
      require_one: ['Vælg mindst en mulighed.', 'Choose at least one option.'],
      excludes: [
        'Dette valg kan ikke kombineres med det andet valg.',
        'This choice cannot be combined with the other choice.',
      ],
      input_disabled: [
        'Dette felt er ikke tilgængeligt med dine nuværende valg.',
        'This field is not available with your current choices.',
      ],
      option_disabled: [
        'Vælg en mulighed, der er åben for din tilmelding.',
        'Choose an option available for your signup.',
      ],
      digits_only: ['Brug kun cifre.', 'Use digits only.'],
      too_many_attempts: [
        'For mange forsøg. Vent, før du prøver igen.',
        'Too many attempts. Wait before trying again.',
      ],
      password_locked: ['Koden er midlertidigt låst.', 'The code is temporarily locked.'],
    };
    const translated = messages[issue.type];
    return [
      this.label(field?.text) || this.label(section?.data['headline']) || id || (page === 'confirm' ? '' : page),
      translated ? this.copy(...translated) : issue.type,
    ]
      .filter(Boolean)
      .join(': ');
  }

  protected priceLabel(group: string, line: JsonObject, lines: JsonObject[]): string {
    if (line['key'] === 'junior_removed_ticket') {
      return this.copy('Fjernes: ', 'Removed: ') + this.label(line['value']);
    }
    if (line['key'] === 'staff_food') {
      return (
        (typeof line['date'] === 'string' ? dayLabel(line['date'], this.lang()) + ' · ' : '') +
        this.label(line['value']) +
        (typeof line['amount'] === 'number' ? ' × ' + line['amount'] : '')
      );
    }
    if (line['key'] === 'parent') {
      return this.copy(
        'Fastaval Junior – voksen (forælder eller spilleder)',
        'Fastaval Junior – adult (parent or game master)',
      );
    }
    if (
      line['key'] === 'sleeping:partout' &&
      lines.some(item => item['key'] === 'sleeping_area:family' && item['value'] === 'on')
    ) {
      return this.copy('FastaFamily – alle nætter', 'FastaFamily – all nights');
    }
    if (line['special_module'] === 'wear') {
      const item = this.wearItem(Number(line['wear_id']));
      const name = this.label(line['name']) || this.wearLabel(item?.name);
      if (name) return name + (typeof line['amount'] === 'number' ? ' × ' + line['amount'] : '');
    }
    const page = this.pages().find(item => item.key === group);
    const field = page?.sections.flatMap(section => section.fields).find(item => item.id === line['key']);
    const title = this.label(field?.text) || this.label(line['value']) || this.label(page?.data['title']) || group;
    return field?.activityType && field.detail ? title + ' · ' + field.detail : title;
  }

  protected showPriceLine(line: JsonObject): boolean {
    const price = this.priceAmount(line);
    if (price === null) return false;
    if (price !== 0) return true;
    // Free admissions and accommodation are actual tickets, unlike zero-valued preference or note lines.
    const key = line['key'];
    return (
      typeof key === 'string' &&
      (key === 'junior_removed_ticket' ||
        key === 'staff_food' ||
        key === 'parent' ||
        key === 'junior:entrance' ||
        key.startsWith('entry:') ||
        key.startsWith('sleeping:'))
    );
  }

  protected priceAmount(line: JsonObject): number | null {
    return typeof line['price'] === 'number' ? line['price'] : null;
  }

  private optionalConfig(key: string): Observable<JsonObject> {
    return this.api
      .config(key)
      .pipe(
        catchError((error: unknown) =>
          error instanceof HttpErrorResponse && error.status === 404 ? of({}) : throwError(() => error),
        ),
      );
  }
}
