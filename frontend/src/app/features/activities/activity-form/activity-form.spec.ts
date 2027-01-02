import { AuthService } from '@shared/services';
import { FestivalYearService } from '@shared/services/festival-year.service';
import { selectOptions } from '@shared/components/select/select.testing';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { describe, afterEach, it, expect, vi } from 'vitest';
import { Activity, ActivitySettings } from '@shared/types';
import { Notifications } from '@shared/components';
import { ActivityFormComponent, newActivityForm, toDto, toForm } from './activity-form';

const existing: Activity = {
  id: 5,
  title: 'Gammel titel',
  titleEnglish: 'Old title',
  author: '',
  type: 'Quest',
  descriptionDanish: '',
  descriptionEnglish: '',
  teaserDanish: 'Teaser',
  teaserEnglish: '',
  note: '',
  durationHours: 2,
  minPlayersPerTeam: 1,
  maxPlayersPerTeam: 10,
  gameMastersPerTeam: 0,
  price: 0,
  maxSignups: 0,
  minAge: null,
  canSignUp: false,
  isHidden: false,
  isRoomExclusive: false,
  isTimeExclusive: true,
  isReplayable: false,
  playerLanguage: 'English',
  gameMasterLanguage: 'English',
  karmaType: 'Small',
  autoSignupCategory: 'None',
  wordPressId: 77,
  updatedAt: '2026-10-29T08:00:00Z',
  programmeVisible: true,
  programmeYear: 2027,
};

describe('newActivityForm', () => {
  it('starts with the values the previous system create form submits when untouched', () => {
    // Ordinary new activities are visible by default; replayable remains unchanged
    expect(newActivityForm()).toMatchObject({
      type: 'BoardGame',
      canSignUp: true,
      isHidden: false,
      isRoomExclusive: true,
      isTimeExclusive: true,
      isReplayable: true,
      playerLanguage: 'Danish',
      gameMasterLanguage: 'Danish',
      karmaType: 'None',
      autoSignupCategory: 'None',
      maxSignups: 0,
      minAge: null,
    });
  });
});

describe('toDto', () => {
  it('sends empty number fields as 0 and an empty age as no requirement', () => {
    expect(toDto(newActivityForm())).toMatchObject({
      durationHours: 0,
      minPlayersPerTeam: 0,
      maxPlayersPerTeam: 0,
      gameMastersPerTeam: 0,
      price: 0,
      maxSignups: 0,
      wordPressId: 0,
      minAge: null,
    });
  });

  it('starts warnings empty for legacy records and sends explicit empty values to clear saved warnings', () => {
    expect(toForm(existing)).toMatchObject({ contentWarningsDanish: '', contentWarningsEnglish: '' });
    const form = toForm({ ...existing, contentWarningsDanish: 'Røg\nMørke', contentWarningsEnglish: 'Smoke' });
    expect(form.contentWarningsDanish).toBe('Røg\nMørke');
    expect(toDto({ ...form, contentWarningsDanish: '' })).toMatchObject({
      contentWarningsDanish: '',
      contentWarningsEnglish: 'Smoke',
    });
  });

  it('preserves both bilingual teasers and sends a deliberate empty value', () => {
    const dto = toDto(toForm(existing));
    expect(dto).toMatchObject({ teaserDanish: 'Teaser', teaserEnglish: '' });
    expect(toDto({ ...toForm(existing), teaserDanish: '', teaserEnglish: 'New short text' })).toMatchObject({
      teaserDanish: '',
      teaserEnglish: 'New short text',
    });
  });

  it('round-trips maximum age and sends an explicit null to clear it', () => {
    expect(toDto(newActivityForm()).maxAge).toBeNull();
    const form = toForm({ ...existing, minAge: 10, maxAge: 12 });
    expect(toDto(form)).toMatchObject({ minAge: 10, maxAge: 12 });
    form.maxAge = null;
    expect(toDto(form).maxAge).toBeNull();
  });
});

describe('ActivityFormComponent', () => {
  let httpMock: HttpTestingController;

  afterEach(() => {
    httpMock.verify();
  });

  const setup = async (
    id: string | null,
    settings: ActivitySettings | null = { smallKarma: 7, mediumKarma: 0, bigKarma: 10 },
    holdlaegger = true,
    scopedPrivilege?: string,
    publisher = false,
    admin = false,
    yearAvailable = true,
  ) => {
    await TestBed.configureTestingModule({
      imports: [ActivityFormComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap(id ? { id } : {}) } },
        },
      ],
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const flash = vi.spyOn(TestBed.inject(Notifications), 'showTranslated').mockImplementation(() => undefined);
    if (admin) {
      // Use the real AuthService role semantics, as an existing administrator has no newly assigned publication grant.
      TestBed.inject(AuthService).currentUser.set({
        id: 1,
        username: 'admin',
        email: '',
        firstName: '',
        lastName: '',
        roles: ['Admin'],
        privileges: [],
      });
    } else {
      vi.spyOn(TestBed.inject(AuthService), 'hasPrivilege').mockImplementation(
        (...keys) =>
          (scopedPrivilege ? keys.includes(scopedPrivilege) : keys.includes('activity_edit')) ||
          (holdlaegger && keys.includes('team_assignment_edit')) ||
          (publisher && keys.includes('programme_publish')),
      );
    }
    if ((publisher || admin) && yearAvailable) TestBed.inject(FestivalYearService).set(2027);
    const fixture = TestBed.createComponent(ActivityFormComponent);
    fixture.detectChanges();
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    if (holdlaegger) {
      const settingsRequest = httpMock.expectOne('/api/activities/karma-defaults');
      if (settings) settingsRequest.flush(settings);
      else settingsRequest.flush({}, { status: 500, statusText: 'Server error' });
    } else {
      httpMock.expectNone('/api/activities/karma-defaults');
    }

    return { component: fixture.componentInstance, fixture, navigate, flash };
  };

  const loadExisting = () => {
    httpMock.expectOne('/api/activities/5').flush(existing);
    httpMock.expectOne('/api/activities/5/artwork').flush({}, { status: 404, statusText: 'Not Found' });
  };

  const loadedForm = (component: ActivityFormComponent) => {
    const form = component.form();
    if (!form) throw new Error('Form is not loaded');
    return form;
  };

  it('defaults a newly created ordinary activity to both visible for a publisher, with no separate approval request', async () => {
    const { component } = await setup(null, null, false, undefined, true);
    expect(loadedForm(component).isHidden).toBe(false);
    expect(component.programmeVisible()).toBe(true);
    loadedForm(component).title = 'New activity';
    component.submit();
    const req = httpMock.expectOne('/api/activities');
    expect(req.request.body).toMatchObject({ isHidden: false, programmeVisible: true, programmeYear: 2027 });
    req.flush(existing);
    httpMock.expectNone('/api/activities/5/programme-publication');
  });

  it('uses the existing Admin role authority even without an explicit new publication privilege', async () => {
    const { component } = await setup(null, null, true, undefined, false, true);
    expect(component.mayPublishProgramme()).toBe(true);
    expect(component.programmeVisible()).toBe(true);
    loadedForm(component).title = 'Administrator new activity';
    component.submit();
    const req = httpMock.expectOne('/api/activities');
    expect(req.request.body).toMatchObject({ isHidden: false, programmeVisible: true, programmeYear: 2027 });
    req.flush(existing);
  });

  it('does not present a checked publication option or send a flag if the festival year is unavailable', async () => {
    const { component, fixture } = await setup(null, null, true, undefined, false, true, false);
    expect(component.programmeYear()).toBeNull();
    expect(component.programmeVisible()).toBe(false);
    httpMock.expectOne('/api/signup/status').flush({}, { status: 503, statusText: 'Unavailable' });
    await fixture.whenStable();
    expect(component.programmeVisible()).toBe(false);
    loadedForm(component).title = 'Administrator activity without year';
    component.submit();
    const req = httpMock.expectOne('/api/activities');
    expect(req.request.body).not.toHaveProperty('programmeVisible');
    req.flush(existing);
  });

  it('checks publication by default only after the configured festival year resolves', async () => {
    const { component, fixture } = await setup(null, null, true, undefined, false, true, false);
    expect(component.programmeVisible()).toBe(false);
    httpMock.expectOne('/api/signup/status').flush({ conventionStart: '2027-03-24' });
    await fixture.whenStable();
    expect(component.programmeYear()).toBe(2027);
    expect(component.programmeVisible()).toBe(true);
  });

  it('saves independent programme-only visibility and ordinary edits without resubmitting unchanged visibility', async () => {
    const { component } = await setup('5', null, false, undefined, true);
    loadExisting();
    expect(component.programmeVisible()).toBe(true);
    loadedForm(component).isHidden = true;
    component.submit();
    const req = httpMock.expectOne('/api/activities/5');
    expect(req.request.body.isHidden).toBe(true);
    expect(req.request.body).not.toHaveProperty('programmeVisible');
    req.flush(existing);
  });

  it('can uncheck the programme independently of signup on the usual save', async () => {
    const { component } = await setup('5', null, false, undefined, true);
    loadExisting();
    component.programmeVisible.set(false);
    component.submit();
    const req = httpMock.expectOne('/api/activities/5');
    expect(req.request.body).toMatchObject({ isHidden: false, programmeVisible: false, programmeYear: 2027 });
    req.flush(existing);
  });

  it('does not send a programme visibility grant for an ordinary editor', async () => {
    const { component } = await setup(null, null, false);
    loadedForm(component).title = 'Ordinary editor activity';
    component.programmeVisible.set(true);
    component.submit();
    const req = httpMock.expectOne('/api/activities');
    expect(req.request.body.isHidden).toBe(false);
    expect(req.request.body).not.toHaveProperty('programmeVisible');
    req.flush(existing);
  });

  it('defaults a FastaQuest-only manager to Quest and never offers another type', async () => {
    const { component } = await setup(null, null, false, 'activity_quest_manage');
    expect(component.types()).toEqual(['Quest']);
    expect(loadedForm(component).type).toBe('Quest');
    loadedForm(component).title = 'My FastaQuest';
    loadedForm(component).type = 'Junior';
    component.submit();
    httpMock.expectNone('/api/activities');
    loadedForm(component).type = 'Quest';
    component.submit();
    const req = httpMock.expectOne('/api/activities');
    expect(req.request.body.type).toBe('Quest');
    req.flush({ ...existing, type: 'Quest' });
  });

  it('lets an ordinary activity editor save without loading or submitting karma', async () => {
    const { fixture, component } = await setup(null, null, false);
    loadedForm(component).title = 'Activity title';
    fixture.detectChanges();
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).querySelector('#activity-form-karmaType')).toBeNull();
    component.submit();
    const req = httpMock.expectOne('/api/activities');
    expect(req.request.body).not.toHaveProperty('karmaType');
    req.flush(existing);
  });

  it.each([null, '5'])('shows configured karma values in the dropdown for activity id %s', async id => {
    const { fixture, component } = await setup(id, { smallKarma: 2, mediumKarma: 0, bigKarma: 9 });
    if (id) loadExisting();
    fixture.detectChanges();
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));
    await fixture.whenStable();
    const page = fixture.nativeElement as HTMLElement;
    const options = selectOptions(fixture, page.querySelector('app-select[name="karmaType"]'));
    expect(options.map(option => option.label)).toEqual([
      'activities.karmaTypes.None (0)',
      'activities.karmaTypes.Small (2)',
      'activities.karmaTypes.Medium (0)',
      'activities.karmaTypes.Big (9)',
    ]);
    expect(loadedForm(component).karmaType).toBe(id ? 'Small' : 'None');
  });

  it('shows both optional warning fields and refuses oversized content before saving', async () => {
    const { component, fixture } = await setup(null);
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('#activity-form-contentWarningsDanish')).not.toBeNull();
    expect(page.querySelector('#activity-form-contentWarningsEnglish')).not.toBeNull();
    const form = loadedForm(component);
    component.form.set({ ...form, title: 'Nyt spil', contentWarningsEnglish: 'x'.repeat(1501) });
    component.submit();
    httpMock.expectNone('/api/activities');
    component.form.set({ ...form, title: 'Nyt spil', contentWarningsDanish: 'Røg' });
    component.submit();
    const create = httpMock.expectOne('/api/activities');
    expect(create.request.body).toMatchObject({ contentWarningsDanish: 'Røg', contentWarningsEnglish: '' });
    create.flush(existing);
  });

  it('keeps the activity form usable when karma values cannot be loaded', async () => {
    const { component } = await setup(null, null);
    expect(component.karmaPoints()).toBeNull();
    expect(loadedForm(component).karmaType).toBe('None');
  });

  it('creates an activity and opens it with a success message', async () => {
    const { component, navigate, flash } = await setup(null);
    loadedForm(component).title = 'Nyt spil';

    component.submit();

    const req = httpMock.expectOne('/api/activities');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toMatchObject({ title: 'Nyt spil', isHidden: false, type: 'BoardGame' });
    req.flush({ ...existing, id: 42 });

    expect(navigate).toHaveBeenCalledWith(['/activities', 42]);
    expect(flash).toHaveBeenLastCalledWith('success', 'activities.messages.created');
  });

  it('retries a rejected artwork upload without creating another activity', async () => {
    const originalUrl = URL;
    vi.stubGlobal(
      'URL',
      class extends originalUrl {
        static override createObjectURL = () => 'blob:artwork-test';
        static override revokeObjectURL = () => undefined;
      },
    );
    try {
      const { component, navigate } = await setup(null);
      loadedForm(component).title = 'Nyt spil';
      loadedForm(component).isHidden = false;
      component.selectArtwork(new File(['fixture'], 'cover.png', { type: 'image/png' }));
      component.artworkPublic.set(true);
      component.submit();
      httpMock.expectNone('/api/activities');

      component.artworkAlt.set('Syntetisk billede');
      component.submit();
      httpMock.expectOne('/api/activities').flush({ ...existing, id: 42 });
      const upload = httpMock.expectOne('/api/activities/42/artwork');
      expect(upload.request.method).toBe('PUT');
      expect((upload.request.body as FormData).get('isPublic')).toBe('true');
      upload.flush({}, { status: 500, statusText: 'Failed' });
      expect(component.activityId()).toBe(42);
      expect(component.artworkError()).toBe('artworkSaveFailed');
      expect(navigate).not.toHaveBeenCalled();

      component.submit();
      httpMock.expectNone('/api/activities');
      httpMock.expectOne('/api/activities/42').flush({ ...existing, id: 42 });
      httpMock.expectOne('/api/activities/42/artwork').flush({ isPublic: true, altText: 'Syntetisk billede' });
      expect(navigate).toHaveBeenCalledWith(['/activities', 42]);
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('stays on the form with an error when the create fails', async () => {
    const { component, navigate } = await setup(null);

    component.submit();
    httpMock.expectNone('/api/activities');
    const draft = component.form();
    if (!draft) throw new Error('Missing activity draft');
    component.form.set({ ...draft, title: 'Nyt spil' });
    component.submit();
    httpMock
      .expectOne('/api/activities')
      .flush({ code: 'access_preview_read_only' }, { status: 403, statusText: 'Forbidden' });

    expect(component.errorKey()).toBe('readOnlyPreview');
    expect(component.busy()).toBe(false);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('cancelling a create goes to the list without a notification', async () => {
    const { component, navigate, flash } = await setup(null);

    component.cancel();

    expect(navigate).toHaveBeenCalledWith(['/activities']);
    expect(flash).not.toHaveBeenCalled();
  });

  it('loads an existing activity and updates it', async () => {
    const { component, navigate, flash } = await setup('5');
    loadExisting();

    expect(component.form()).toMatchObject({ title: 'Gammel titel', type: 'Quest', wordPressId: 77 });
    loadedForm(component).title = 'Ny titel';
    component.submit();

    const req = httpMock.expectOne('/api/activities/5');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toMatchObject({ title: 'Ny titel', type: 'Quest' });
    req.flush({ ...existing, title: 'Ny titel' });

    expect(navigate).toHaveBeenCalledWith(['/activities', 5]);
    expect(flash).toHaveBeenLastCalledWith('success', 'activities.messages.updated');
  });

  it('cancelling an edit goes back to the activity without a notification', async () => {
    const { component, navigate, flash } = await setup('5');
    loadExisting();

    component.cancel();

    expect(navigate).toHaveBeenCalledWith(['/activities', 5]);
    expect(flash).not.toHaveBeenCalled();
  });

  it('offers matching submit buttons at both ends but deletion only in the header', async () => {
    const { fixture } = await setup('5');
    loadExisting();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelectorAll('.section-stack app-card')).toHaveLength(5);
    expect(page.querySelectorAll('.section-stack details:not([open])')).toHaveLength(4);
    expect(page.querySelector('.editor-header button[type="submit"]')).not.toBeNull();
    expect(page.querySelector('.save-row button[type="submit"]')).not.toBeNull();
    expect(page.querySelectorAll('.editor-header .form-actions app-button')).toHaveLength(3);
    expect(page.querySelectorAll('.save-row app-button')).toHaveLength(2);
  });

  it('deletes after confirmation and goes to the list', async () => {
    const { component, navigate, flash } = await setup('5');
    loadExisting();

    component.askDelete();
    expect(component.confirmingDelete()).toBe(true);
    component.confirmDelete();

    const req = httpMock.expectOne('/api/activities/5');
    expect(req.request.method).toBe('DELETE');
    req.flush({ message: 'Activity deleted successfully' });

    expect(navigate).toHaveBeenCalledWith(['/activities']);
    expect(flash).toHaveBeenLastCalledWith('success', 'activities.messages.deleted');
  });

  it('goes to the list with an error when the delete is refused', async () => {
    const { component, navigate, flash } = await setup('5');
    loadExisting();

    component.askDelete();
    component.confirmDelete();
    httpMock
      .expectOne('/api/activities/5')
      .flush({ message: 'Activity has schedules and cannot be deleted' }, { status: 409, statusText: 'Conflict' });

    expect(navigate).toHaveBeenCalledWith(['/activities']);
    expect(flash).toHaveBeenLastCalledWith('error', 'activities.messages.deleteFailed');
  });

  it('cancelling the delete confirmation goes to the list without a message', async () => {
    const { component, navigate, flash } = await setup('5');
    loadExisting();

    component.askDelete();
    component.cancelDelete();

    expect(navigate).toHaveBeenCalledWith(['/activities']);
    expect(flash).not.toHaveBeenCalled();
  });

  it('shows the not-found text when the activity does not exist', async () => {
    const { component, fixture } = await setup('999');

    httpMock.expectOne('/api/activities/999').flush({}, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    // Nothing translated was rendered while loading, so the dictionary is only requested now
    httpMock.match('/assets/i18n/en.json').forEach(req => req.flush({}));

    expect(component.notFound()).toBe(true);
    expect(component.form()).toBeNull();
  });
});
