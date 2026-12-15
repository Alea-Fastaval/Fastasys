import { BUDGET_PRIVILEGES, RECEIPT_MANAGE } from '@shared/types/finance-privileges';
import { ROOM_VIEW_PRIVILEGES } from '@shared/types/room-privileges';
import { WEAR_ENTRY_PRIVILEGES } from '../../../features/wear/wear-links';

export interface NavigationLink {
  label: string;
  icon?: string;
  path?: string;
  queryParams?: Record<string, string>;
  privileges?: readonly string[];
  adminOnly?: boolean;
  activePaths?: readonly string[];
  hideWhenUnavailable?: boolean;
  dividerBefore?: boolean;
}

export interface NavigationGroup {
  label: string;
  activePaths?: readonly string[];
  links: readonly NavigationLink[];
}

type NavigationItem = (NavigationLink | NavigationGroup) & { icon: string };

const participantView = ['participant_view', 'participant_edit'] as const;
const participantEdit = ['participant_edit'] as const;
const activityView = ['activity_view', 'activity_edit'] as const;
const activityEdit = ['activity_edit'] as const;
const entranceView = ['entrance_view', 'entrance_edit'] as const;

export const navigation: readonly NavigationItem[] = [
  { label: 'infosysNav.overview', icon: 'dashboard', path: '/' },
  { label: 'annualCalendar.title', icon: 'calendar', path: '/aarshjul' },
  {
    label: 'nav.participants',
    icon: 'team',
    activePaths: ['/participants', '/id-card-templates', '/check-in'],
    links: [
      { label: 'participants.allParticipants', path: '/participants', privileges: participantView },
      {
        label: 'infosysNav.participantSearch',
        path: '/participants',
        queryParams: { showSearch: 'true' },
        privileges: participantView,
      },
      { label: 'organizerDirectory.title', path: '/participants/organizers', privileges: participantView },
      { label: 'infosysNav.gameMasters' },
      { label: 'participants.createTitle', path: '/participants/new', privileges: participantEdit },
      { label: 'infosysNav.createAndCheckIn' },
      // Infosys: Infonaut and Admin. Here participant editors and the check-in privilege (agreed 2026-12-08).
      { label: 'infosysNav.checkIn', path: '/check-in', privileges: ['participant_edit', 'checkin_edit'] },
      { label: 'infosysNav.doubleBookings' },
      { label: 'infosysNav.refunds' },
      {
        label: 'infosysNav.outstandingPayments',
        path: '/participants/outstanding-payments',
        privileges: ['accounting_view', 'accounting_edit'],
        hideWhenUnavailable: true,
      },
      { label: 'idCardTemplates.title', path: '/id-card-templates', privileges: participantEdit },
      { label: 'infosysNav.missingIdPhotos' },
      { label: 'infosysNav.downloadIdPhotos' },
      { label: 'infosysNav.nameBadgeList' },
      { label: 'infosysNav.registerPayments' },
    ],
  },
  {
    label: 'nav.activities',
    icon: 'appstore',
    activePaths: ['/activities', '/runs', '/management/activity-settings'],
    links: [
      { label: 'infosysNav.allActivities', path: '/activities', privileges: activityView },
      { label: 'infosysNav.graphicalOverview' },
      { label: 'activities.create', path: '/activities/new', privileges: activityEdit },
      { label: 'infosysNav.importExportActivities' },
      { label: 'infosysNav.activitySignupStatistics' },
      { label: 'infosysNav.gameMasterBriefings' },
      { label: 'infosysNav.exportGameMasters' },
      { label: 'runs.allRuns', path: '/runs', privileges: activityView },
      { label: 'infosysNav.createRun' },
      {
        label: 'infosysNav.boardgameRuns',
        path: '/runs',
        queryParams: { type: 'BoardGame' },
        privileges: activityView,
      },
      {
        label: 'scenarioVoting.juryTitle',
        path: '/activities/scenario-voting',
        privileges: ['scenario_vote_jury'],
        hideWhenUnavailable: true,
      },
      { label: 'infosysNav.boardgameVoting' },
      { label: 'infosysNav.downloadBallots' },
      { label: 'activitySettings.title', path: '/management/activity-settings', privileges: activityEdit },
    ],
  },
  {
    label: 'infosysNav.rooms',
    icon: 'home',
    activePaths: ['/resources/rooms'],
    links: [
      { label: 'infosysNav.allRooms', path: '/resources/rooms', privileges: ROOM_VIEW_PRIVILEGES },
      { label: 'infosysNav.roomUsage' },
      { label: 'infosysNav.createRoom' },
      { label: 'infosysNav.sleepingStatistics' },
    ],
  },
  {
    label: 'infosysNav.wear',
    icon: 'skin',
    activePaths: ['/wear'],
    path: '/wear',
    privileges: WEAR_ENTRY_PRIVILEGES,
    hideWhenUnavailable: true,
  },
  {
    label: 'infosysNav.food',
    icon: 'phosphor:fork-knife-fill',
    activePaths: ['/resources/food'],
    links: [
      {
        label: 'foodManagement.admin',
        path: '/resources/food/admin',
        privileges: [
          'food_view',
          'food_edit',
          'food_participant_edit',
          'food_marketplace_view',
          'food_marketplace_edit',
        ],
      },
      { label: 'foodManagement.pickup', path: '/resources/food/pickup', privileges: ['food_distribute_edit'] },
    ],
  },
  {
    label: 'infosysNav.economy',
    icon: 'dollar',
    activePaths: ['/economy'],
    links: [
      {
        label: 'economyDashboard.title',
        path: '/economy/overview',
        activePaths: ['/economy/accounting-overview'],
        privileges: ['accounting_view', 'accounting_edit'],
        hideWhenUnavailable: true,
      },
      {
        label: 'festivalBudget.title',
        path: '/economy/budget',
        privileges: BUDGET_PRIVILEGES,
        hideWhenUnavailable: true,
      },
      {
        label: 'receipts.title',
        path: '/economy/receipts',
        privileges: [RECEIPT_MANAGE],
        hideWhenUnavailable: true,
      },
    ],
  },
  {
    label: 'infosysNav.heroForce',
    icon: 'calendar',
    activePaths: ['/hero-force'],
    links: [
      { label: 'infosysNav.shiftOverview', path: '/hero-force' },
      {
        label: 'heroCoordination.title',
        path: '/hero-force/coordination',
        privileges: ['hero_force_management'],
        hideWhenUnavailable: true,
      },
    ],
  },
  {
    label: 'infosysNav.admission',
    icon: 'phosphor:ticket-fill',
    path: '/resources/tickets',
    privileges: entranceView,
  },
  { label: 'salesOutlets.title', icon: 'shopping-cart', path: '/sales-outlets' },
  { label: 'infosysNav.boardgames', icon: 'phosphor:dice-five-bold', path: '/boardgames' },
  { label: 'infosysNav.loans', icon: 'rollback' },
  { label: 'infosysNav.log', icon: 'file-text' },
  {
    label: 'infosysNav.admin',
    icon: 'setting',
    activePaths: ['/user-management'],
    links: [
      { label: 'nav.users', icon: 'user', path: '/user-management/users', adminOnly: true },
      { label: 'infosysNav.roles', icon: 'team', path: '/user-management/roles', adminOnly: true },
      { label: 'infosysNav.privileges', icon: 'key', path: '/user-management/rights', adminOnly: true },
      { label: 'annualCalendar.title', icon: 'calendar', path: '/user-management/aarshjul', adminOnly: true },
      { label: 'infosysNav.generateNameBadges', icon: 'idcard' },
      { label: 'infosysNav.evaluationEmail', icon: 'message' },
      { label: 'organizerAreas.title', icon: 'profile', path: '/user-management/organizer-areas', adminOnly: true },
      {
        label: 'emailTemplates.title',
        icon: 'file-text',
        path: '/user-management/email-templates',
        privileges: ['email_template_edit'],
      },
      {
        label: 'catalog.title',
        icon: 'appstore',
        path: '/user-management/components',
        adminOnly: true,
        dividerBefore: true,
      },
    ],
  },
  {
    label: 'nav.signup',
    icon: 'user-switch',
    activePaths: [
      '/management/signup-settings',
      '/management/signup-preview',
      '/management/signup-pages',
      '/management/signup-submissions',
      '/management/signup-reset',
    ],
    links: [
      { label: 'infosysNav.customizeSignupPages', path: '/management/signup-pages', privileges: ['signup_form_edit'] },
      {
        label: 'infosysNav.signupPreview',
        path: '/management/signup-preview',
        privileges: ['signup_form_edit'],
      },
      { label: 'infosysNav.signupSettings', path: '/management/signup-settings', privileges: ['signup_form_edit'] },
      {
        label: 'infosysNav.signupSubmissions',
        path: '/management/signup-submissions',
        privileges: ['signup_form_edit'],
      },
      // Infosys had it in the Admin menu; moved here on 2026-12-07, still only for the Admin role
      { label: 'infosysNav.resetSignup', path: '/management/signup-reset', adminOnly: true },
    ],
  },
];
