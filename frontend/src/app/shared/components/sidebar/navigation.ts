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
  { label: 'nav.overview', icon: 'dashboard', path: '/' },
  { label: 'annualCalendar.title', icon: 'calendar', path: '/aarshjul' },
  {
    label: 'nav.participants',
    icon: 'team',
    activePaths: ['/participants', '/id-card-templates', '/check-in'],
    links: [
      { label: 'participants.allParticipants', path: '/participants', privileges: participantView },
      {
        label: 'nav.participantSearch',
        path: '/participants',
        queryParams: { showSearch: 'true' },
        privileges: participantView,
      },
      { label: 'organizerDirectory.title', path: '/participants/organizers', privileges: participantView },
      { label: 'nav.gameMasters' },
      { label: 'participants.createTitle', path: '/participants/new', privileges: participantEdit },
      { label: 'nav.createAndCheckIn' },
      // The previous system: Infonaut and Admin. Here participant editors and the check-in privilege (agreed 2026-12-08).
      { label: 'nav.checkIn', path: '/check-in', privileges: ['participant_edit', 'checkin_edit'] },
      { label: 'nav.doubleBookings' },
      { label: 'nav.refunds' },
      {
        label: 'nav.outstandingPayments',
        path: '/participants/outstanding-payments',
        privileges: ['accounting_view', 'accounting_edit'],
        hideWhenUnavailable: true,
      },
      { label: 'idCardTemplates.title', path: '/id-card-templates', privileges: participantEdit },
      { label: 'nav.missingIdPhotos' },
      { label: 'nav.downloadIdPhotos' },
      { label: 'nav.nameBadgeList' },
      { label: 'nav.registerPayments' },
    ],
  },
  {
    label: 'nav.activities',
    icon: 'appstore',
    activePaths: ['/activities', '/runs', '/management/activity-settings'],
    links: [
      { label: 'nav.allActivities', path: '/activities', privileges: activityView },
      { label: 'nav.graphicalOverview' },
      { label: 'activities.create', path: '/activities/new', privileges: activityEdit },
      { label: 'nav.importExportActivities' },
      { label: 'nav.activitySignupStatistics' },
      { label: 'nav.gameMasterBriefings' },
      { label: 'nav.exportGameMasters' },
      { label: 'runs.allRuns', path: '/runs', privileges: activityView },
      { label: 'nav.createRun' },
      {
        label: 'nav.boardgameRuns',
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
      { label: 'nav.boardgameVoting' },
      { label: 'nav.downloadBallots' },
      { label: 'activitySettings.title', path: '/management/activity-settings', privileges: activityEdit },
    ],
  },
  {
    label: 'nav.rooms',
    icon: 'home',
    activePaths: ['/resources/rooms'],
    links: [
      { label: 'nav.allRooms', path: '/resources/rooms', privileges: ROOM_VIEW_PRIVILEGES },
      { label: 'nav.roomUsage' },
      { label: 'nav.createRoom' },
      { label: 'nav.sleepingStatistics' },
    ],
  },
  {
    label: 'nav.wear',
    icon: 'skin',
    activePaths: ['/wear'],
    path: '/wear',
    privileges: WEAR_ENTRY_PRIVILEGES,
    hideWhenUnavailable: true,
  },
  {
    label: 'nav.foodMenu',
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
    label: 'nav.economy',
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
    label: 'nav.heroForceMenu',
    icon: 'calendar',
    activePaths: ['/hero-force'],
    links: [
      { label: 'nav.shiftOverview', path: '/hero-force' },
      {
        label: 'heroCoordination.title',
        path: '/hero-force/coordination',
        privileges: ['hero_force_management'],
        hideWhenUnavailable: true,
      },
    ],
  },
  {
    label: 'nav.admission',
    icon: 'phosphor:ticket-fill',
    path: '/resources/tickets',
    privileges: entranceView,
  },
  { label: 'salesOutlets.title', icon: 'shopping-cart', path: '/sales-outlets' },
  { label: 'nav.boardgames', icon: 'phosphor:dice-five-bold', path: '/boardgames' },
  { label: 'nav.loans', icon: 'rollback' },
  { label: 'nav.log', icon: 'file-text' },
  {
    label: 'nav.admin',
    icon: 'setting',
    activePaths: ['/user-management'],
    links: [
      { label: 'nav.users', icon: 'user', path: '/user-management/users', adminOnly: true },
      { label: 'nav.roles', icon: 'team', path: '/user-management/roles', adminOnly: true },
      { label: 'nav.privileges', icon: 'key', path: '/user-management/rights', adminOnly: true },
      { label: 'annualCalendar.title', icon: 'calendar', path: '/user-management/aarshjul', adminOnly: true },
      { label: 'nav.generateNameBadges', icon: 'idcard' },
      { label: 'nav.evaluationEmail', icon: 'message' },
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
      { label: 'nav.customizeSignupPages', path: '/management/signup-pages', privileges: ['signup_form_edit'] },
      {
        label: 'nav.signupPreview',
        path: '/management/signup-preview',
        privileges: ['signup_form_edit'],
      },
      { label: 'nav.signupSettings', path: '/management/signup-settings', privileges: ['signup_form_edit'] },
      {
        label: 'nav.signupSubmissions',
        path: '/management/signup-submissions',
        privileges: ['signup_form_edit'],
      },
      // The previous system had it in the Admin menu; moved here on 2026-12-07, still only for the Admin role
      { label: 'nav.resetSignup', path: '/management/signup-reset', adminOnly: true },
    ],
  },
];
