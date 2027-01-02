import { HttpParams } from '@angular/common/http';

export const auditActions = [
  'create',
  'update',
  'delete',
  'checkInChanged',
  'signupState',
  'passwordChanged',
  'accountStatus',
  'scheduleStatus',
] as const;

const targetTypes = [
  'participant',
  'participantPayment',
  'activity',
  'activityArtwork',
  'programmePublication',
  'scheduleVisibility',
  'schedule',
  'room',
  'lodgingAssignment',
  'roomAttribute',
  'roomAttributeValue',
  'roomAttachment',
  'venueRoomMap',
  'team',
  'teamSeat',
  'user',
  'role',
  'userRole',
  'rolePrivilege',
  'payment',
  'bankPayment',
] as const;

/** The API stores language-neutral codes; match user-visible labels using the active UI language. */
export function appendAuditSearch(params: HttpParams, query: string, translate: (key: string) => string): HttpParams {
  if (!query) return params;
  let result = params.set('search', query).set('timeZone', Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC');
  const term = query.toLocaleLowerCase();
  const targetWithId = /^(.*?)\s+#([\w/-]+)$/.exec(term);
  const targetTerm = targetWithId?.[1] ?? term;
  if (targetWithId?.[2]) result = result.set('labeledTargetId', targetWithId[2]);
  for (const action of auditActions) {
    if (
      translate('log.action.' + action)
        .toLocaleLowerCase()
        .includes(term)
    )
      result = result.append('matchingActions', action);
  }
  for (const type of targetTypes) {
    if (
      translate('log.target.' + type)
        .toLocaleLowerCase()
        .includes(targetTerm)
    )
      result = result.append('matchingTargets', type);
  }
  return result;
}
