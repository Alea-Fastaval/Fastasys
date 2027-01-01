import type { Privilege } from '@shared/types';

const domains = [
  { id: 'activityScope', prefixes: /^activity_(scenario|quest|boardgame|junior)_(view|manage)$/ },
  { id: 'participants', prefixes: /^(participant|checkin|entrance|nametag|tag_template)(_|$)/ },
  {
    id: 'program',
    prefixes:
      /^(annual_calendar|activity|programme|run|team_assignment|boardgame|scenario_vote|vote_list|room|sleeping_assignment|sleeping_participant)(_|$)/,
  },
  { id: 'signup', prefixes: /^(signup|junior_waitlist|email_template|send_participant)(_|$)/ },
  { id: 'logistics', prefixes: /^(food|wear|hero_force)(_|$)/ },
  { id: 'finance', prefixes: /^(accounting|budget|finance|payment|sales_outlet|shop)(_|$)/ },
  { id: 'administration', prefixes: /^(role|user|users|syslog)(_|$)/ },
  { id: 'other', prefixes: /./ },
] as const;

export interface AccessGroup {
  title: string;
  privileges: Privilege[];
}

export function searchText(value: string): string {
  return value
    .trim()
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLocaleLowerCase();
}

/** The API supplies the catalog. These labels only organize it; they do not grant rights or guess what an action does. */
export function accessGroups(
  catalog: readonly Privilege[],
  query: string,
  translate: (key: string) => string,
): AccessGroup[] {
  const match = searchText(query);
  const groups = new Map<string, Privilege[]>();
  for (const right of catalog) {
    const domain = domains.find(group => group.prefixes.test(right.key))?.id ?? 'other';
    const title = 'access.domains.' + domain;
    const displayedName = privilegeName(right, translate);
    if (!searchText([displayedName, right.name, right.key, translate(title)].join(' ')).includes(match)) continue;
    groups.set(title, [...(groups.get(title) ?? []), right]);
  }
  return domains.flatMap(domain => {
    const title = 'access.domains.' + domain.id;
    const privileges = groups.get(title);
    if (!privileges) return [];
    return [
      {
        title,
        privileges: privileges.sort((a, b) => privilegeName(a, translate).localeCompare(privilegeName(b, translate))),
      },
    ];
  });
}

export function privilegeName(right: Privilege, translate: (key: string) => string): string {
  const named = 'access.named.' + right.key;
  const localized = translate(named);
  return localized === named ? right.name || right.key : localized;
}
