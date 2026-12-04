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

export const toolbarNavigation: readonly NavigationItem[] = [
  {
    label: 'nav.participants',
    icon: 'people',
    activePaths: ['/participants', '/id-card-templates'],
    links: [
      { label: 'infosysNav.overview', path: '/participants', privileges: participantView },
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
      { label: 'infosysNav.checkIn' },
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
    icon: 'casino',
    activePaths: ['/activities', '/runs', '/management/activity-settings'],
    links: [
      { label: 'infosysNav.overview', path: '/activities', privileges: activityView },
      { label: 'infosysNav.allActivities', path: '/activities', privileges: activityView },
      { label: 'infosysNav.graphicalOverview' },
      { label: 'activities.create', path: '/activities/new', privileges: activityEdit },
      { label: 'infosysNav.importExportActivities' },
      { label: 'infosysNav.activitySignupStatistics' },
      { label: 'infosysNav.gameMasterBriefings' },
      { label: 'infosysNav.exportGameMasters' },
      { label: 'infosysNav.runs', path: '/runs', privileges: activityView },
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
    icon: 'meeting_room',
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
    icon: 'checkroom',
    activePaths: ['/resources/wear'],
    links: [
      { label: 'infosysNav.overview', path: '/resources/wear' },
      { label: 'infosysNav.wearOrderOverview' },
      { label: 'infosysNav.allWearOrders' },
      { label: 'infosysNav.pendingWearOrders' },
      { label: 'infosysNav.wearTypes', path: '/resources/wear' },
      { label: 'infosysNav.createWearType' },
      { label: 'infosysNav.editWearProperties' },
      { label: 'infosysNav.uploadWearImage' },
      { label: 'infosysNav.wearPickup' },
    ],
  },
  {
    label: 'infosysNav.food',
    icon: 'restaurant',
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
    icon: 'payments',
    links: [
      { label: 'infosysNav.budgetOverview' },
      { label: 'infosysNav.accountingOverview' },
      { label: 'infosysNav.participantOverview' },
      { label: 'infosysNav.onlinePayments' },
    ],
  },
  {
    label: 'infosysNav.heroForce',
    icon: 'calendar_today',
    activePaths: ['/hero-force'],
    links: [{ label: 'infosysNav.shiftOverview', path: '/hero-force' }, { label: 'infosysNav.shiftCategories' }],
  },
  {
    label: 'infosysNav.admission',
    icon: 'confirmation_number',
    links: [
      { label: 'infosysNav.admissionTypes' },
      { label: 'infosysNav.createAdmissionType' },
      { label: 'infosysNav.statistics' },
    ],
  },
  { label: 'infosysNav.shop', icon: 'shopping_cart', path: '/shop' },
  { label: 'infosysNav.boardgames', icon: 'sports_esports', path: '/boardgames' },
  { label: 'infosysNav.loans', icon: 'assignment_return' },
  { label: 'infosysNav.log', icon: 'receipt_long' },
  {
    label: 'infosysNav.admin',
    icon: 'manage_accounts',
    activePaths: ['/user-management'],
    links: [
      { label: 'nav.users', path: '/user-management/users', adminOnly: true },
      { label: 'infosysNav.roles', path: '/user-management/roles', adminOnly: true },
      { label: 'infosysNav.privileges', path: '/user-management/roles', adminOnly: true },
      { label: 'infosysNav.generateNameBadges' },
      { label: 'infosysNav.evaluationEmail' },
      { label: 'infosysNav.resetSignup' },
    ],
  },
  {
    label: 'nav.signup',
    icon: 'how_to_reg',
    links: [{ label: 'infosysNav.customizeSignupPages' }, { label: 'infosysNav.signupSettings' }],
  },
  { label: 'infosysNav.tasks', icon: 'assignment', path: '/communications' },
];
