// Existing Wear bookmarks and their independent permissions, grouped by the work they support.
export interface WearLink {
  key: string;
  path: string;
  privileges: readonly string[];
}

export const WEAR_PRIVILEGES = ['wear_view', 'wear_edit', 'wear_list_view'] as const;
export const WEAR_HANDOUT_PRIVILEGE = 'wear_distribute_edit';
export const WEAR_ENTRY_PRIVILEGES = [...WEAR_PRIVILEGES, WEAR_HANDOUT_PRIVILEGE];

export const WEAR_SECTIONS: readonly { key: string; links: readonly WearLink[] }[] = [
  {
    key: 'catalog',
    links: [
      { key: 'types', path: '/wear/types', privileges: ['wear_view', 'wear_edit'] },
      { key: 'create', path: '/wear/types/new', privileges: ['wear_edit'] },
      { key: 'attributes', path: '/wear/attributes', privileges: ['wear_edit'] },
      { key: 'uploadImage', path: '/wear/images/upload', privileges: ['wear_edit'] },
    ],
  },
  {
    key: 'orders',
    links: [
      { key: 'breakdown', path: '/wear/breakdown', privileges: ['wear_view', 'wear_edit'] },
      { key: 'orders', path: '/wear/orders', privileges: ['wear_list_view'] },
      { key: 'unfilled', path: '/wear/orders/unfilled', privileges: ['wear_list_view'] },
    ],
  },
  {
    key: 'handout',
    links: [{ key: 'handout', path: '/wear/handout', privileges: [WEAR_HANDOUT_PRIVILEGE] }],
  },
];
