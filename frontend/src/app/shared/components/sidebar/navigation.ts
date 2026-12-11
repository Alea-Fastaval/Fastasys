import { WEAR_LINKS, WEAR_PRIVILEGES } from '../../../features/wear/wear-links';

export interface NavigationLink {
  label: string;
  path?: string;
  queryParams?: Record<string, string>;
  privileges?: readonly string[];
  adminOnly?: boolean;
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
const entranceEdit = ['entrance_edit'] as const;

export const navigation: readonly NavigationItem[] = [
  { label: 'infosysNav.overview', icon: 'dashboard', path: '/' },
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
      { label: 'infosysNav.gameMasters' },
      { label: 'participants.createTitle', path: '/participants/new', privileges: participantEdit },
      { label: 'infosysNav.createAndCheckIn' },
      // Infosys: Infonaut and Admin. Here participant editors and the check-in privilege (agreed 2026-12-08).
      { label: 'infosysNav.checkIn', path: '/check-in', privileges: ['participant_edit', 'checkin_edit'] },
      { label: 'infosysNav.doubleBookings' },
      { label: 'infosysNav.refunds' },
      { label: 'infosysNav.outstandingPayments' },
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
      { label: 'infosysNav.roleplayingVoting' },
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
      { label: 'infosysNav.allRooms', path: '/resources/rooms' },
      { label: 'infosysNav.roomUsage' },
      { label: 'infosysNav.createRoom' },
      { label: 'infosysNav.sleepingStatistics' },
    ],
  },
  {
    label: 'infosysNav.wear',
    icon: 'skin',
    activePaths: ['/wear'],
    links: [
      { label: 'wear.menu.overview', path: '/wear', privileges: WEAR_PRIVILEGES },
      ...WEAR_LINKS.map(link => ({ label: 'wear.menu.' + link.key, path: link.path, privileges: link.privileges })),
    ],
  },
  {
    label: 'infosysNav.food',
    icon: 'coffee',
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
    links: [
      { label: 'infosysNav.budgetOverview' },
      { label: 'infosysNav.accountingOverview' },
      { label: 'infosysNav.participantOverview' },
      { label: 'infosysNav.onlinePayments' },
    ],
  },
  {
    label: 'infosysNav.heroForce',
    icon: 'calendar',
    activePaths: ['/hero-force'],
    links: [{ label: 'infosysNav.shiftOverview', path: '/hero-force' }, { label: 'infosysNav.shiftCategories' }],
  },
  {
    label: 'infosysNav.admission',
    icon: 'phosphor:ticket-fill',
    activePaths: ['/resources/tickets'],
    links: [
      { label: 'infosysNav.admissionTypes', path: '/resources/tickets', privileges: entranceView },
      { label: 'infosysNav.createAdmissionType', path: '/resources/tickets/new', privileges: entranceEdit },
      { label: 'infosysNav.statistics', path: '/resources/tickets/stats', privileges: entranceView },
    ],
  },
  { label: 'salesOutlets.title', icon: 'shopping-cart', path: '/sales-outlets' },
  { label: 'infosysNav.boardgames', icon: 'code', path: '/boardgames' },
  { label: 'infosysNav.loans', icon: 'rollback' },
  { label: 'infosysNav.log', icon: 'file-text' },
  {
    label: 'infosysNav.admin',
    icon: 'setting',
    activePaths: ['/user-management'],
    links: [
      { label: 'nav.users', path: '/user-management/users', adminOnly: true },
      { label: 'infosysNav.roles', path: '/user-management/roles', adminOnly: true },
      { label: 'infosysNav.privileges', path: '/user-management/roles', adminOnly: true },
      { label: 'infosysNav.generateNameBadges' },
      { label: 'infosysNav.evaluationEmail' },
      {
        label: 'emailTemplates.title',
        path: '/user-management/email-templates',
        privileges: ['email_template_edit'],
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
