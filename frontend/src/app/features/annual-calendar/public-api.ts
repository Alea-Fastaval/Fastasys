export const loadPublicCalendar = () => import('./annual-calendar').then(module => module.AnnualCalendarComponent);
export const loadAdminCalendar = () =>
  import('./annual-calendar-admin').then(module => module.AnnualCalendarAdminComponent);
