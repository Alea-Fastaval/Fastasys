import { describe, expect, it } from 'vitest';
import { accessGroups } from './access-catalog';

describe('accessGroups', () => {
  it('groups the existing scenario jury right with program rights and searches its readable name', () => {
    const right = { id: 1, name: 'View Scenario Votes', key: 'scenario_vote_jury' };
    const translate = (key: string) => (key === 'access.named.scenario_vote_jury' ? 'Se scenariestemmer' : key);
    const expected = [{ title: 'access.domains.program', privileges: [right] }];

    expect(accessGroups([right], 'scenariestemmer', translate)).toEqual(expected);
    expect(accessGroups([right], 'scenario_vote_jury', translate)).toEqual(expected);
  });
});
