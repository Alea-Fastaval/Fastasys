import { BUDGET_PRIVILEGES, RECEIPT_MANAGE } from '@shared/types/finance-privileges';
import {
  ACTIVITY_SETTINGS_EDIT,
  ACTIVITY_VIEW,
  ANNUAL_CALENDAR_EDIT,
  BOARDGAME_VIEW,
  BOARDGAME_VOTE_VIEW,
  CHECK_IN,
  EMAIL_TEMPLATE_VIEW,
  ENTRANCE_VIEW,
  FOOD_PICKUP,
  FOOD_WORKSPACE,
  HERO_FORCE_VIEW,
  LODGING_VIEW,
  PARTICIPANT_EDIT,
  PARTICIPANT_VIEW,
  SALES_OUTLET_VIEW,
  SCENARIO_VOTE_VIEW,
} from '@shared/types/module-privileges';
import { ROOM_VIEW_PRIVILEGES } from '@shared/types/room-privileges';
import { WEAR_ENTRY_PRIVILEGES } from '../../../features/wear/wear-links';
import { AUDIT_LOG_PRIVILEGES, LOGGING_PRIVILEGES } from '@shared/types/log-privileges';

export interface NavigationLink {
  label: string;
  icon?: string;
  path: string;
  queryParams?: Record<string, string>;
  privileges?: readonly string[];
  adminOnly?: boolean;
  activePaths?: readonly string[];
  dividerBefore?: boolean;
}

export interface NavigationGroup {
  label: string;
  activePaths?: readonly string[];
  links: readonly NavigationLink[];
}

type NavigationItem = (NavigationLink | NavigationGroup) & { icon: string };

export const navigation: readonly NavigationItem[] = [
  { label: 'nav.overview', icon: 'dashboard', path: '/' },
  { label: 'annualCalendar.title', icon: 'calendar', path: '/aarshjul' },
  {
    label: 'nav.participants',
    icon: 'team',
    activePaths: ['/participants', '/id-card-templates', '/check-in'],
    links: [
      { label: 'participants.allParticipants', path: '/participants', privileges: PARTICIPANT_VIEW },
      {
        label: 'nav.participantSearch',
        path: '/participants',
        queryParams: { showSearch: 'true' },
        privileges: PARTICIPANT_VIEW,
      },
      { label: 'nav.lodging', path: '/participants/overnight', privileges: LODGING_VIEW },
      { label: 'organizerDirectory.title', path: '/participants/organizers', privileges: PARTICIPANT_VIEW },
      { label: 'participants.createTitle', path: '/participants/new', privileges: PARTICIPANT_EDIT },
      // The previous system: Infonaut and Admin. Here participant editors and the check-in privilege (agreed 2026-12-08).
      { label: 'nav.checkIn', path: '/check-in', privileges: CHECK_IN },
      {
        label: 'nav.outstandingPayments',
        path: '/participants/outstanding-payments',
        privileges: ['accounting_view', 'accounting_edit'],
      },
      { label: 'idCardTemplates.title', path: '/id-card-templates', privileges: PARTICIPANT_EDIT },
    ],
  },
  {
    label: 'nav.activities',
    icon: 'appstore',
    activePaths: ['/activities', '/runs', '/management/activity-settings'],
    links: [
      { label: 'nav.allActivities', path: '/activities', privileges: ACTIVITY_VIEW },
      { label: 'runs.allRuns', path: '/runs', privileges: ACTIVITY_VIEW },
      {
        label: 'scenarioVoting.juryTitle',
        path: '/activities/scenario-voting',
        privileges: SCENARIO_VOTE_VIEW,
      },
      {
        label: 'boardgameVoting.title',
        path: '/activities/boardgame-voting',
        privileges: BOARDGAME_VOTE_VIEW,
      },
      { label: 'activitySettings.title', path: '/management/activity-settings', privileges: ACTIVITY_SETTINGS_EDIT },
    ],
  },
  {
    label: 'nav.rooms',
    icon: 'home',
    activePaths: ['/resources/rooms'],
    path: '/resources/rooms',
    privileges: ROOM_VIEW_PRIVILEGES,
  },
  {
    label: 'nav.wear',
    icon: 'skin',
    activePaths: ['/wear'],
    path: '/wear',
    privileges: WEAR_ENTRY_PRIVILEGES,
  },
  {
    label: 'nav.foodMenu',
    icon: 'phosphor:fork-knife-fill',
    activePaths: ['/resources/food'],
    links: [
      {
        label: 'foodManagement.admin',
        path: '/resources/food/admin',
        privileges: FOOD_WORKSPACE,
      },
      { label: 'foodManagement.pickup', path: '/resources/food/pickup', privileges: FOOD_PICKUP },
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
      },
      {
        label: 'festivalBudget.title',
        path: '/economy/budget',
        privileges: BUDGET_PRIVILEGES,
      },
      {
        label: 'receipts.title',
        path: '/economy/receipts',
        privileges: [RECEIPT_MANAGE],
      },
    ],
  },
  {
    label: 'nav.heroForceMenu',
    icon: 'calendar',
    activePaths: ['/hero-force'],
    links: [
      { label: 'nav.shiftOverview', path: '/hero-force', privileges: HERO_FORCE_VIEW },
      {
        label: 'heroCoordination.title',
        path: '/hero-force/coordination',
        privileges: ['hero_force_management'],
      },
    ],
  },
  {
    label: 'nav.admission',
    icon: 'phosphor:ticket-fill',
    path: '/resources/tickets',
    privileges: ENTRANCE_VIEW,
  },
  { label: 'salesOutlets.title', icon: 'shopping-cart', path: '/sales-outlets', privileges: SALES_OUTLET_VIEW },
  { label: 'nav.boardgames', icon: 'phosphor:dice-five-bold', path: '/boardgames', privileges: BOARDGAME_VIEW },
  {
    label: 'nav.signup',
    icon: 'user-switch',
    activePaths: [
      '/management/signup-settings',
      '/management/signup-preview',
      '/management/signup-pages',
      '/management/signup-submissions',
      '/management/signup-reset',
      '/management/junior-waitlist',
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
      { label: 'nav.juniorWaitlist', path: '/management/junior-waitlist', privileges: ['junior_waitlist_manage'] },
      // The previous system had it in the Admin menu; moved here on 2026-12-07, still only for the Admin role
      { label: 'nav.resetSignup', path: '/management/signup-reset', adminOnly: true },
    ],
  },
  {
    label: 'nav.admin',
    icon: 'setting',
    activePaths: ['/user-management'],
    links: [
      {
        label: 'nav.usersAndRoles',
        icon: 'team',
        path: '/user-management/users',
        activePaths: ['/user-management/roles'],
        adminOnly: true,
      },
      {
        label: 'annualCalendar.title',
        icon: 'calendar',
        path: '/user-management/aarshjul',
        privileges: ANNUAL_CALENDAR_EDIT,
      },
      { label: 'organizerAreas.title', icon: 'profile', path: '/user-management/organizer-areas', adminOnly: true },
      {
        label: 'emailTemplates.title',
        icon: 'file-text',
        path: '/user-management/email-templates',
        privileges: EMAIL_TEMPLATE_VIEW,
      },
      {
        label: 'nav.loggingOverview',
        icon: 'safety',
        path: '/user-management/log',
        privileges: LOGGING_PRIVILEGES,
      },
      {
        label: 'nav.auditHistory',
        icon: 'safety',
        path: '/user-management/audit',
        privileges: AUDIT_LOG_PRIVILEGES,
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
];
