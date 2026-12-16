import { describe, expect, it } from 'vitest';
import { accessGroups } from './access-catalog';

describe('accessGroups', () => {
  it.each([
    [{ id: 1, name: 'Scenario judge', key: 'scenario_vote_jury' }, 'Scenariedommer'],
    [{ id: 2, name: 'Board-game judge', key: 'boardgame_vote_view' }, 'Brætspilsdommer'],
  ])('groups %j with program rights and searches its readable name', (right, label) => {
    const translate = (key: string) => (key === 'access.named.' + right.key ? label : key);
    const expected = [{ title: 'access.domains.program', privileges: [right] }];

    expect(accessGroups([right], label.toLowerCase(), translate)).toEqual(expected);
    expect(accessGroups([right], right.key, translate)).toEqual(expected);
  });
});
