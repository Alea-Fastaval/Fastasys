import {
  ActivitiesComponent,
  ActivityDetailComponent,
  ActivityFormComponent,
  ParticipantSeatsComponent,
  ParticipantSignupsComponent,
  ScheduleFormComponent,
  ActivitySettingsComponent,
} from './features/activities/public-api';
import { loadPublicCalendar, loadAdminCalendar } from './features/annual-calendar/public-api';
import {
  FestivalEconomyComponent,
  FestivalReceiptsComponent,
  receiptGuard,
  FestivalBudgetComponent,
  budgetGuard,
  AccountingOverviewComponent,
  accountingViewGuard,
} from '@features/finance/public-api';
import { Routes } from '@angular/router';
import { authGuard, requireAllPrivileges, requireAnyPrivilege } from '@shared/guards';
import {
  SCOPED_ACTIVITY_EDIT,
  TEAM_ASSIGNMENT_EDIT,
  ACTIVITY_SETTINGS_EDIT,
  SCOPED_ACTIVITY_VIEW,
  ANNUAL_CALENDAR_EDIT,
  BOARDGAME_VIEW,
  BOARDGAME_VOTE_VIEW,
  CHECK_IN,
  ENTRANCE_VIEW,
  FOOD_PICKUP,
  FOOD_WORKSPACE,
  HERO_FORCE_VIEW,
  PARTICIPANT_EDIT,
  PARTICIPANT_VIEW,
  LODGING_VIEW,
  SALES_OUTLET_VIEW,
  SCENARIO_VOTE_VIEW,
} from '@shared/types/module-privileges';
import { OutstandingPaymentsComponent } from '@features/payments/public-api';
import { BoardgamesComponent } from './features/boardgames/public-api';
import { DashboardComponent } from './features/dashboard/dashboard';
import {
  HeroCoordinationComponent,
  heroCoordinationGuard,
  HeroForceComponent,
  ParticipantHeroAvailabilityComponent,
} from './features/hero-force/public-api';
import { LoginComponent } from './features/login/login';
import { ProfileComponent } from './features/profile/profile';
import { OrganizerDirectoryComponent, organizerDirectoryGuard } from '@features/organizer-areas/public-api';
import { ParticipantsComponent } from './features/participants/participants';
import { SignupSettingsComponent } from './features/signup/signup-settings/signup-settings';
import { SignupPagesComponent } from './features/signup/signup-pages/signup-pages';
import { SignupSubmissionsComponent } from './features/signup/signup-submissions/signup-submissions';
import { SignupResetComponent } from './features/signup/signup-reset/signup-reset';
import { ParticipantDetailComponent } from './features/participants/participant-detail/participant-detail';
import { ParticipantFormComponent } from './features/participants/participant-form/participant-form';
import { ParticipantPhotoComponent } from './features/participants/participant-photo/participant-photo';
import { IdCardTemplatesComponent } from './features/id-cards/id-card-templates/id-card-templates';
import { IdCardsPrintComponent } from './features/id-cards/id-cards-print/id-cards-print';
import { CheckInComponent } from './features/check-in/check-in';
import { FoodComponent } from './features/resources/food/food';
import { FoodPickupComponent } from './features/resources/food/food-pickup';
import { RoomsComponent, roomViewGuard } from './features/resources/rooms/rooms';
import { WearOverviewComponent, wearWorkspaceGuard } from './features/wear/wear-overview/wear-overview';
import { WearTypesComponent } from './features/wear/wear-types/wear-types';
import { WearTypeDetailComponent } from './features/wear/wear-type-detail/wear-type-detail';
import { WearTypeFormComponent } from './features/wear/wear-type-form/wear-type-form';
import { WearMiniListComponent } from './features/wear/wear-mini-list/wear-mini-list';
import { WearAttributesComponent } from './features/wear/wear-attributes/wear-attributes';
import { WearImageUploadComponent } from './features/wear/wear-image-upload/wear-image-upload';
import { WearBreakdownComponent } from './features/wear/wear-breakdown/wear-breakdown';
import { WearOrdersComponent } from './features/wear/wear-orders/wear-orders';
import { WearHandoutComponent, wearHandoutAccessGuard } from './features/wear/wear-handout/wear-handout';
import { TicketTypesComponent, ticketWorkspaceRedirect } from './features/tickets/ticket-types/ticket-types';
import { ParticipantEntranceFoodWearComponent } from './features/participants/participant-entrance-food-wear/participant-entrance-food-wear';
import { ScenarioBallotComponent, ScenarioJuryComponent } from './features/scenario-voting/public-api';
import { SignupClosedComponent } from './features/signup-closed/signup-closed';
import { publicSignupGuard } from './features/signup/public-signup-access';
import { staffSignupPreviewGuard } from './features/signup/signup-preview-access';
import { signupPreviewRoutes } from './features/signup/signup-preview.routes';
import { RunDetailComponent } from './features/runs/run-detail/run-detail';
import { RunFormComponent } from './features/runs/run-form/run-form';
import { RunsComponent } from './features/runs/runs';
import { RolesComponent, rolesUnsavedGuard } from './features/user-management/roles/roles';
import { AccountManagementComponent } from './features/user-management/account-management';
import { adminManagementGuard } from './features/user-management/admin-management.guard';
import {
  EmailTemplatesComponent,
  emailTemplateAccessGuard,
  emailTemplateUnsavedGuard,
} from './features/communications/public-api';
import { UsersComponent } from './features/user-management/users/users';
import { auditViewGuard, loggingViewGuard, LogOverviewComponent } from '@features/log-overview/log-overview';

export const routes: Routes = [
  {
    path: 'access-preview-ended',
    loadComponent: () => import('./features/user-management/preview-ended').then(m => m.AccessPreviewEnded),
    data: { page: ['accessPreview.endedTitle'] },
  },
  {
    path: '',
    component: DashboardComponent,
    pathMatch: 'full',
    canActivate: [authGuard],
    data: { page: ['nav.overview'] },
  },
  {
    path: 'aarshjul',
    loadComponent: loadPublicCalendar,
    data: { page: ['annualCalendar.title'], standalonePage: true },
  },
  { path: 'login', component: LoginComponent, data: { page: ['nav.login'], standalonePage: true } },
  {
    path: 'signup/recovery',
    canMatch: [publicSignupGuard],
    loadComponent: () =>
      import('./features/signup/signup-code-recovery/signup-code-recovery').then(
        module => module.SignupCodeRecoveryComponent,
      ),
    data: { page: ['nav.signup'], standalonePage: true },
  },
  {
    path: 'signup/recovery',
    component: SignupClosedComponent,
    data: { page: ['nav.signup'], standalonePage: true, recoveryClosed: true },
  },
  {
    path: 'signup',
    canMatch: [publicSignupGuard],
    loadComponent: () => import('./features/signup/signup-preview').then(module => module.SignupPreviewComponent),
    data: { page: ['nav.signup'], standalonePage: true, publicSignup: true },
  },
  { path: 'signup', component: SignupClosedComponent, data: { page: ['nav.signup'], standalonePage: true } },
  {
    path: 'payment',
    loadComponent: () =>
      import('./features/payments/public-payment/public-payment').then(module => module.PublicPaymentComponent),
    data: { page: ['publicPayment.title'], standalonePage: true },
  },
  ...signupPreviewRoutes,
  // The previous system participants' award used /vote. Do not copy old codes into the new ballot form or show
  // a success screen for a bookmark such as /vote/done: only a successful POST may confirm a vote.
  {
    path: 'vote',
    component: ScenarioBallotComponent,
    data: { page: ['scenarioVoting.ballotTitle'], standalonePage: true },
  },
  { path: 'vote/:legacyPath', redirectTo: '/vote', pathMatch: 'full' },
  {
    path: 'scenario-vote',
    component: ScenarioBallotComponent,
    data: { page: ['scenarioVoting.ballotTitle'], standalonePage: true },
  },
  {
    path: 'activities/boardgame-voting',
    loadComponent: () =>
      import('./features/boardgame-voting/public-api').then(module => module.BoardgameVotingComponent),
    canActivate: [requireAnyPrivilege(BOARDGAME_VOTE_VIEW)],
    data: { page: ['nav.activities', 'boardgameVoting.title'] },
  },
  {
    path: 'activities/scenario-voting',
    component: ScenarioJuryComponent,
    canActivate: [requireAnyPrivilege(SCENARIO_VOTE_VIEW)],
    data: { page: ['nav.activities', 'scenarioVoting.juryTitle'] },
  },
  {
    path: 'feedback',
    loadComponent: () => import('./features/communications/feedback/feedback').then(m => m.FeedbackComponent),
    canActivate: [authGuard],
    data: { page: ['feedback.title'] },
  },
  { path: 'profile', component: ProfileComponent, canActivate: [authGuard], data: { page: ['profile.edit'] } },
  {
    path: 'participants',
    component: ParticipantsComponent,
    canActivate: [requireAnyPrivilege(PARTICIPANT_VIEW)],
    data: { page: ['nav.participants', 'participants.allParticipants'] },
  },
  {
    path: 'management/activity-settings',
    component: ActivitySettingsComponent,
    canActivate: [requireAnyPrivilege(ACTIVITY_SETTINGS_EDIT)],
    data: { page: ['nav.activities', 'activitySettings.title'] },
  },
  {
    path: 'participants/new',
    component: ParticipantFormComponent,
    canActivate: [requireAnyPrivilege(PARTICIPANT_EDIT)],
    data: { page: ['nav.participants', 'participants.createTitle'] },
  },
  {
    path: 'participants/organizers',
    component: OrganizerDirectoryComponent,
    canActivate: [authGuard, organizerDirectoryGuard],
    data: { page: ['nav.participants', 'organizerDirectory.title'] },
  },
  {
    path: 'participants/outstanding-payments',
    component: OutstandingPaymentsComponent,
    canActivate: [authGuard, accountingViewGuard],
    data: { page: ['nav.participants', 'nav.outstandingPayments'] },
  },
  {
    path: 'participants/overnight',
    loadComponent: () =>
      import('./features/lodging/sleep-planning/sleep-planning').then(module => module.SleepPlanningComponent),
    canActivate: [requireAnyPrivilege(LODGING_VIEW)],
    data: { page: ['nav.participants', 'nav.lodging'] },
  },
  {
    path: 'participants/:id',
    component: ParticipantDetailComponent,
    canActivate: [requireAnyPrivilege(PARTICIPANT_VIEW)],
    data: { page: ['nav.participants', 'nav.participantRecord'] },
  },
  {
    path: 'participants/:id/edit',
    component: ParticipantFormComponent,
    canActivate: [requireAnyPrivilege(PARTICIPANT_EDIT)],
    data: { page: ['nav.participants', 'participants.editTitle'] },
  },
  {
    path: 'participants/:id/activities',
    component: ParticipantSeatsComponent,
    canActivate: [requireAllPrivileges([...PARTICIPANT_EDIT, ...TEAM_ASSIGNMENT_EDIT])],
    data: { page: ['nav.participants', 'participants.seats.title'] },
  },
  {
    path: 'participants/:id/signups',
    component: ParticipantSignupsComponent,
    canActivate: [requireAnyPrivilege(PARTICIPANT_EDIT)],
    data: { page: ['nav.participants', 'participants.signups.title'] },
  },
  {
    path: 'participants/:id/photo',
    component: ParticipantPhotoComponent,
    canActivate: [requireAnyPrivilege(PARTICIPANT_EDIT)],
    data: { page: ['nav.participants', 'participantPhoto.title'] },
  },
  {
    path: 'id-card-templates',
    component: IdCardTemplatesComponent,
    canActivate: [requireAnyPrivilege(PARTICIPANT_EDIT)],
    data: { page: ['nav.participants', 'idCardTemplates.title'] },
  },
  {
    path: 'id-cards',
    component: IdCardsPrintComponent,
    canActivate: [requireAnyPrivilege(PARTICIPANT_EDIT)],
    data: { page: ['nav.participants', 'idCards.title'] },
  },
  {
    path: 'check-in',
    component: CheckInComponent,
    canActivate: [requireAnyPrivilege(CHECK_IN)],
    data: { page: ['nav.participants', 'nav.checkIn'] },
  },
  {
    path: 'activities',
    component: ActivitiesComponent,
    canActivate: [requireAnyPrivilege(SCOPED_ACTIVITY_VIEW)],
    data: { page: ['nav.activities', 'nav.allActivities'] },
  },
  {
    path: 'activities/new',
    component: ActivityFormComponent,
    canActivate: [requireAnyPrivilege(SCOPED_ACTIVITY_EDIT)],
    data: { page: ['nav.activities', 'activities.createTitle'] },
  },
  {
    path: 'activities/:id',
    component: ActivityDetailComponent,
    canActivate: [requireAnyPrivilege(SCOPED_ACTIVITY_VIEW)],
    data: { page: ['nav.activities', 'nav.activityDetails'] },
  },
  {
    path: 'activities/:id/edit',
    component: ActivityFormComponent,
    canActivate: [requireAnyPrivilege(SCOPED_ACTIVITY_EDIT)],
    data: { page: ['nav.activities', 'activities.editTitle'] },
  },
  {
    path: 'activities/:id/schedules/:scheduleId/edit',
    component: ScheduleFormComponent,
    canActivate: [requireAnyPrivilege(SCOPED_ACTIVITY_EDIT)],
    data: { page: ['nav.activities', 'nav.scheduleDetails'] },
  },
  {
    path: 'runs',
    component: RunsComponent,
    canActivate: [requireAnyPrivilege(SCOPED_ACTIVITY_VIEW)],
    data: { page: ['nav.runs', 'runs.allRuns'] },
  },
  {
    path: 'runs/:id',
    component: RunDetailComponent,
    canActivate: [requireAnyPrivilege(SCOPED_ACTIVITY_VIEW)],
    data: { page: ['nav.runs', 'nav.runDetails'] },
  },
  {
    path: 'runs/:id/edit',
    component: RunFormComponent,
    canActivate: [requireAnyPrivilege(SCOPED_ACTIVITY_EDIT)],
    data: { page: ['nav.runs', 'runs.editTitle'] },
  },
  {
    path: 'hero-force',
    component: HeroForceComponent,
    canActivate: [requireAnyPrivilege(HERO_FORCE_VIEW)],
    data: { page: ['nav.heroForce'] },
  },
  {
    path: 'hero-force/coordination',
    component: HeroCoordinationComponent,
    canActivate: [authGuard, heroCoordinationGuard],
    data: { page: ['nav.heroForce', 'heroCoordination.title'] },
  },
  { path: 'shop', redirectTo: 'sales-outlets', pathMatch: 'full' },
  {
    path: 'sales-outlets',
    loadComponent: () => import('./features/sales-outlets/public-api').then(module => module.SalesOutletsComponent),
    canActivate: [requireAnyPrivilege(SALES_OUTLET_VIEW)],
    data: { page: ['salesOutlets.title'] },
  },
  { path: 'resources/food', redirectTo: 'resources/food/admin', pathMatch: 'full' },
  {
    path: 'resources/food/admin',
    component: FoodComponent,
    canActivate: [requireAnyPrivilege(FOOD_WORKSPACE)],
    data: { page: ['nav.food', 'foodManagement.admin'] },
  },
  {
    path: 'resources/food/pickup',
    component: FoodPickupComponent,
    canActivate: [requireAnyPrivilege(FOOD_PICKUP)],
    data: { page: ['nav.food', 'foodManagement.pickup'] },
  },
  {
    path: 'management/signup-preview',
    canActivate: [authGuard, staffSignupPreviewGuard],
    loadComponent: () => import('./features/signup/signup-preview').then(module => module.SignupPreviewComponent),
    data: { page: ['nav.signup', 'nav.signupPreview'], staffPreview: true },
  },
  {
    path: 'management/signup-settings',
    component: SignupSettingsComponent,
    canActivate: [authGuard],
    data: { page: ['nav.signup', 'nav.signupSettings'] },
  },
  {
    path: 'management/signup-pages',
    component: SignupPagesComponent,
    canActivate: [authGuard],
    data: { page: ['nav.signup', 'nav.customizeSignupPages'] },
  },
  {
    path: 'management/signup-pages/:key',
    component: SignupPagesComponent,
    canActivate: [authGuard],
    data: { page: ['nav.signup', 'nav.customizeSignupPages'] },
  },
  {
    path: 'management/signup-submissions',
    component: SignupSubmissionsComponent,
    canActivate: [authGuard],
    data: { page: ['nav.signup', 'nav.signupSubmissions'] },
  },
  {
    path: 'management/signup-reset',
    component: SignupResetComponent,
    canActivate: [authGuard],
    data: { page: ['nav.signup', 'nav.resetSignup'] },
  },
  {
    path: 'participants/:id/hero-availability',
    component: ParticipantHeroAvailabilityComponent,
    canActivate: [requireAnyPrivilege(['hero_force_participant_edit'])],
    data: { page: ['nav.participants', 'participants.heroAvailability.title'] },
  },
  {
    path: 'participants/:id/entrance-food-wear',
    component: ParticipantEntranceFoodWearComponent,
    canActivate: [requireAnyPrivilege(['entrance_participant_edit', 'food_participant_edit', 'wear_participant_edit'])],
    data: { page: ['nav.participants', 'participants.entranceFoodWear.editTitle'] },
  },
  { path: 'resources/wear', redirectTo: 'wear', pathMatch: 'full' },
  {
    path: 'wear',
    component: WearOverviewComponent,
    canActivate: [authGuard, wearWorkspaceGuard],
    data: { page: ['nav.wear'] },
  },
  {
    path: 'wear/types',
    component: WearTypesComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.menu.types'] },
  },
  {
    path: 'wear/types/new',
    component: WearTypeFormComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.menu.create'] },
  },
  {
    path: 'wear/types/:id',
    component: WearTypeDetailComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.menu.types'] },
  },
  {
    path: 'wear/types/:id/edit',
    component: WearTypeFormComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.editTitle'] },
  },
  {
    path: 'wear/types/:id/orders',
    component: WearMiniListComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.menu.orders'] },
  },
  {
    path: 'wear/attributes',
    component: WearAttributesComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.menu.attributes'] },
  },
  {
    path: 'wear/images/upload',
    component: WearImageUploadComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.menu.uploadImage'] },
  },
  {
    path: 'wear/breakdown',
    component: WearBreakdownComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.menu.breakdown'] },
  },
  {
    path: 'wear/orders',
    component: WearOrdersComponent,
    canActivate: [authGuard],
    data: { page: ['nav.wear', 'wear.menu.orders'] },
  },
  {
    path: 'wear/orders/unfilled',
    component: WearOrdersComponent,
    canActivate: [authGuard],
    data: { unfilled: true, page: ['nav.wear', 'wear.menu.unfilled'] },
  },
  {
    path: 'wear/handout',
    component: WearHandoutComponent,
    canActivate: [authGuard, wearHandoutAccessGuard],
    data: { page: ['nav.wear', 'wear.menu.handout'] },
  },
  {
    path: 'resources/tickets',
    component: TicketTypesComponent,
    canActivate: [requireAnyPrivilege(ENTRANCE_VIEW)],
    data: { page: ['nav.admission', 'nav.admissionTypes'] },
  },
  { path: 'resources/tickets/new', pathMatch: 'full', redirectTo: ticketWorkspaceRedirect('new') },
  { path: 'resources/tickets/stats', pathMatch: 'full', redirectTo: '/resources/tickets' },
  { path: 'resources/tickets/:id/edit', pathMatch: 'full', redirectTo: ticketWorkspaceRedirect('edit') },
  { path: 'resources/tickets/:id', pathMatch: 'full', redirectTo: ticketWorkspaceRedirect('view') },
  {
    path: 'resources/rooms',
    component: RoomsComponent,
    canActivate: [authGuard, roomViewGuard],
    data: { page: ['nav.rooms', 'nav.allRooms'] },
  },
  { path: 'resources', redirectTo: 'resources/food', pathMatch: 'full' },
  {
    path: 'boardgames',
    component: BoardgamesComponent,
    canActivate: [requireAnyPrivilege(BOARDGAME_VIEW)],
    data: { page: ['nav.boardgames'] },
  },
  {
    path: 'user-management',
    component: AccountManagementComponent,
    children: [
      { path: '', redirectTo: 'users', pathMatch: 'full' },
      { path: 'rights', redirectTo: 'roles', pathMatch: 'full' },
      {
        path: 'users',
        component: UsersComponent,
        canActivate: [authGuard, adminManagementGuard],
        data: { page: ['nav.admin', 'nav.usersAndRoles'] },
      },
      {
        path: 'roles',
        component: RolesComponent,
        canActivate: [authGuard, adminManagementGuard],
        canDeactivate: [rolesUnsavedGuard],
        data: { page: ['nav.admin', 'nav.usersAndRoles'] },
      },
    ],
  },
  {
    path: 'user-management/email-templates',
    component: EmailTemplatesComponent,
    canActivate: [authGuard, emailTemplateAccessGuard],
    canDeactivate: [emailTemplateUnsavedGuard],
    data: { page: ['nav.admin', 'emailTemplates.title'] },
  },
  {
    path: 'user-management/organizer-areas',
    loadComponent: () =>
      import('./features/organizer-areas/catalog/organizer-areas').then(module => module.OrganizerAreasComponent),
    canActivate: [authGuard, adminManagementGuard],
    data: { page: ['nav.admin', 'organizerAreas.title'] },
  },
  {
    path: 'user-management/components',
    loadComponent: () =>
      import('./features/user-management/component-catalog/component-catalog').then(
        module => module.ComponentCatalogComponent,
      ),
    canActivate: [authGuard, adminManagementGuard],
    data: { page: ['nav.admin', 'catalog.title'] },
  },
  {
    path: 'user-management/aarshjul',
    loadComponent: loadAdminCalendar,
    canActivate: [requireAnyPrivilege(ANNUAL_CALENDAR_EDIT)],
    data: { page: ['nav.admin', 'annualCalendar.title'] },
  },
  {
    path: 'user-management/log',
    component: LogOverviewComponent,
    canActivate: [authGuard, loggingViewGuard],
    data: { page: ['nav.admin', 'nav.loggingOverview'] },
  },
  {
    path: 'user-management/audit',
    component: LogOverviewComponent,
    canActivate: [authGuard, auditViewGuard],
    data: { page: ['nav.admin', 'nav.auditHistory'], audit: true },
  },
  {
    path: 'economy/accounting-overview',
    component: AccountingOverviewComponent,
    canActivate: [authGuard, accountingViewGuard],
    data: { page: ['nav.economy', 'nav.accountingOverview'] },
  },
  {
    path: 'economy/budget',
    component: FestivalBudgetComponent,
    canActivate: [authGuard, budgetGuard],
    data: { page: ['nav.economy', 'festivalBudget.title'] },
  },
  {
    path: 'economy/receipts',
    component: FestivalReceiptsComponent,
    canActivate: [authGuard, receiptGuard],
    data: { page: ['nav.economy', 'receipts.title'] },
  },
  {
    path: 'economy/overview',
    component: FestivalEconomyComponent,
    canActivate: [authGuard, accountingViewGuard],
    data: { page: ['nav.economy', 'economyDashboard.title'] },
  },
  { path: '**', redirectTo: '' },
];
