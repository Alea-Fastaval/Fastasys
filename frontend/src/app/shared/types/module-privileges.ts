export const PARTICIPANT_VIEW = ['participant_view', 'participant_edit'] as const;
export const PARTICIPANT_EDIT = ['participant_edit'] as const;
export const LODGING_VIEW = ['lodging_view', 'lodging_edit'] as const;
export const CHECK_IN = ['participant_edit', 'checkin_edit'] as const;

export const TEAM_ASSIGNMENT_EDIT = ['team_assignment_edit'] as const;
export const ACTIVITY_VIEW = ['activity_view', 'activity_edit', ...TEAM_ASSIGNMENT_EDIT] as const;
export const ACTIVITY_EDIT = ['activity_edit'] as const;
export const ACTIVITY_SETTINGS_EDIT = ['activity_settings_edit'] as const;

export const FOOD_WORKSPACE = [
  'food_view',
  'food_edit',
  'food_participant_edit',
  'food_marketplace_view',
  'food_marketplace_edit',
] as const;
export const FOOD_PICKUP = ['food_distribute_edit'] as const;

export const HERO_FORCE_VIEW = ['hero_force_view', 'hero_force_edit', 'hero_force_management'] as const;
export const SCENARIO_VOTE_VIEW = ['scenario_vote_jury'] as const;
export const BOARDGAME_VOTE_VIEW = ['boardgame_vote_view'] as const;
export const BOARDGAME_DISTRIBUTION = ['boardgame_distribute_edit'] as const;
export const BOARDGAME_VIEW = ['boardgame_view', 'boardgame_edit', ...BOARDGAME_DISTRIBUTION] as const;
export const SALES_OUTLET_VIEW = ['sales_outlet_view', 'sales_outlet_edit'] as const;
export const EMAIL_TEMPLATE_EDIT = 'email_template_edit';
export const EMAIL_TEMPLATE_VIEW = ['email_template_view', EMAIL_TEMPLATE_EDIT] as const;
export const ANNUAL_CALENDAR_EDIT = ['annual_calendar_edit'] as const;
export const ENTRANCE_VIEW = ['entrance_view', 'entrance_edit'] as const;
