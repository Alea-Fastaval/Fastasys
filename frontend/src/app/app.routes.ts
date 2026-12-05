import { Routes } from '@angular/router';
import { authGuard } from '@shared/guards';
import { ActivitiesComponent } from './features/activities/activities';
import { ActivityDetailComponent } from './features/activities/activity-detail/activity-detail';
import { ActivityFormComponent } from './features/activities/activity-form/activity-form';
import { ScheduleFormComponent } from './features/activities/schedule-form/schedule-form';
import { BoardgamesComponent } from './features/boardgames/boardgames';
import { CommunicationsComponent } from './features/communications/communications';
import { DashboardComponent } from './features/dashboard/dashboard';
import { HeroForceComponent } from './features/hero-force/hero-force';
import { LoginComponent } from './features/login/login';
import { ProfileComponent } from './features/profile/profile';
import { ParticipantsComponent } from './features/participants/participants';
import { ActivitySettingsComponent } from './features/management/activity-settings/activity-settings';
import { ParticipantDetailComponent } from './features/participants/participant-detail/participant-detail';
import { ParticipantFormComponent } from './features/participants/participant-form/participant-form';
import { ParticipantSeatsComponent } from './features/participants/participant-seats/participant-seats';
import { ParticipantSignupsComponent } from './features/participants/participant-signups/participant-signups';
import { ParticipantPhotoComponent } from './features/participants/participant-photo/participant-photo';
import { IdCardTemplatesComponent } from './features/id-cards/id-card-templates/id-card-templates';
import { IdCardsPrintComponent } from './features/id-cards/id-cards-print/id-cards-print';
import { FoodComponent } from './features/resources/food/food';
import { FoodPickupComponent } from './features/resources/food/food-pickup';
import { RoomsComponent } from './features/resources/rooms/rooms';
import { WearComponent } from './features/resources/wear/wear';
import { ShopComponent } from './features/shop/shop';
import { SignupComponent } from './features/signup/signup';
import { RunDetailComponent } from './features/runs/run-detail/run-detail';
import { RunFormComponent } from './features/runs/run-form/run-form';
import { RunsComponent } from './features/runs/runs';
import { RolesComponent } from './features/user-management/roles/roles';
import { UsersComponent } from './features/user-management/users/users';

export const routes: Routes = [
  {
    path: '',
    component: DashboardComponent,
    pathMatch: 'full',
    canActivate: [authGuard],
    data: { page: ['infosysNav.overview'] },
  },
  { path: 'login', component: LoginComponent, data: { page: ['nav.login'] } },
  { path: 'signup', component: SignupComponent, data: { page: ['nav.signup'] } },
  { path: 'profile', component: ProfileComponent, canActivate: [authGuard], data: { page: ['profile.edit'] } },
  {
    path: 'participants',
    component: ParticipantsComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'participants.allParticipants'] },
  },
  {
    path: 'management/activity-settings',
    component: ActivitySettingsComponent,
    canActivate: [authGuard],
    data: { page: ['nav.activities', 'activitySettings.title'] },
  },
  {
    path: 'participants/new',
    component: ParticipantFormComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'participants.createTitle'] },
  },
  {
    path: 'participants/:id',
    component: ParticipantDetailComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'nav.participantRecord'] },
  },
  {
    path: 'participants/:id/edit',
    component: ParticipantFormComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'participants.editTitle'] },
  },
  {
    path: 'participants/:id/activities',
    component: ParticipantSeatsComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'participants.seats.title'] },
  },
  {
    path: 'participants/:id/signups',
    component: ParticipantSignupsComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'participants.signups.title'] },
  },
  {
    path: 'participants/:id/photo',
    component: ParticipantPhotoComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'participantPhoto.title'] },
  },
  {
    path: 'id-card-templates',
    component: IdCardTemplatesComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'idCardTemplates.title'] },
  },
  {
    path: 'id-cards',
    component: IdCardsPrintComponent,
    canActivate: [authGuard],
    data: { page: ['nav.participants', 'idCards.title'] },
  },
  {
    path: 'activities',
    component: ActivitiesComponent,
    canActivate: [authGuard],
    data: { page: ['nav.activities', 'infosysNav.allActivities'] },
  },
  {
    path: 'activities/new',
    component: ActivityFormComponent,
    canActivate: [authGuard],
    data: { page: ['nav.activities', 'activities.createTitle'] },
  },
  {
    path: 'activities/:id',
    component: ActivityDetailComponent,
    canActivate: [authGuard],
    data: { page: ['nav.activities', 'nav.activityDetails'] },
  },
  {
    path: 'activities/:id/edit',
    component: ActivityFormComponent,
    canActivate: [authGuard],
    data: { page: ['nav.activities', 'activities.editTitle'] },
  },
  {
    path: 'activities/:id/schedules/:scheduleId/edit',
    component: ScheduleFormComponent,
    canActivate: [authGuard],
    data: { page: ['nav.activities', 'nav.scheduleDetails'] },
  },
  {
    path: 'runs',
    component: RunsComponent,
    canActivate: [authGuard],
    data: { page: ['infosysNav.runs', 'runs.allRuns'] },
  },
  {
    path: 'runs/:id',
    component: RunDetailComponent,
    canActivate: [authGuard],
    data: { page: ['infosysNav.runs', 'nav.runDetails'] },
  },
  {
    path: 'runs/:id/edit',
    component: RunFormComponent,
    canActivate: [authGuard],
    data: { page: ['infosysNav.runs', 'runs.editTitle'] },
  },
  { path: 'hero-force', component: HeroForceComponent, canActivate: [authGuard], data: { page: ['nav.heroForce'] } },
  { path: 'shop', component: ShopComponent, canActivate: [authGuard], data: { page: ['nav.shop'] } },
  { path: 'resources/food', redirectTo: 'resources/food/admin', pathMatch: 'full' },
  {
    path: 'resources/food/admin',
    component: FoodComponent,
    canActivate: [authGuard],
    data: { page: ['nav.food', 'foodManagement.admin'] },
  },
  {
    path: 'resources/food/pickup',
    component: FoodPickupComponent,
    canActivate: [authGuard],
    data: { page: ['nav.food', 'foodManagement.pickup'] },
  },
  { path: 'resources/wear', component: WearComponent, canActivate: [authGuard], data: { page: ['infosysNav.wear'] } },
  {
    path: 'resources/rooms',
    component: RoomsComponent,
    canActivate: [authGuard],
    data: { page: ['infosysNav.rooms', 'infosysNav.allRooms'] },
  },
  { path: 'resources', redirectTo: 'resources/food', pathMatch: 'full' },
  {
    path: 'boardgames',
    component: BoardgamesComponent,
    canActivate: [authGuard],
    data: { page: ['infosysNav.boardgames'] },
  },
  {
    path: 'communications',
    component: CommunicationsComponent,
    canActivate: [authGuard],
    data: { page: ['infosysNav.tasks'] },
  },
  {
    path: 'user-management/users',
    component: UsersComponent,
    canActivate: [authGuard],
    data: { page: ['infosysNav.admin', 'nav.users'] },
  },
  {
    path: 'user-management/roles',
    component: RolesComponent,
    canActivate: [authGuard],
    data: { page: ['infosysNav.admin', 'nav.roles'] },
  },
  { path: 'user-management', redirectTo: 'user-management/users', pathMatch: 'full' },
  { path: '**', redirectTo: 'participants' },
];
