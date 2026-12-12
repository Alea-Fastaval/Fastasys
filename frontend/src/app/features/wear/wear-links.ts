// Existing Wear bookmarks and their independent permissions, grouped by the work they support.
export interface WearLink {
  key: string;
  path: string;
  privileges: readonly string[];
}

export const WEAR_PRIVILEGES = ['wear_view', 'wear_edit', 'wear_list_view'] as const;
export const WEAR_HANDOUT_PRIVILEGE = 'wear_distribute_edit';
export const WEAR_ENTRY_PRIVILEGES = [...WEAR_PRIVILEGES, WEAR_HANDOUT_PRIVILEGE];

// Keep the existing order destinations until the unified order table is implemented.
export const WEAR_ORDER_LINKS: readonly WearLink[] = [
  { key: 'breakdown', path: '/wear/breakdown', privileges: ['wear_view', 'wear_edit'] },
  { key: 'orders', path: '/wear/orders', privileges: ['wear_list_view'] },
  { key: 'unfilled', path: '/wear/orders/unfilled', privileges: ['wear_list_view'] },
];
