import { HttpParams } from '@angular/common/http';

const endpoints: Readonly<Record<string, string>> = {
  'Activities.Get': 'readActivity',
  'Activities.Create': 'createActivity',
  'Activities.Update': 'updateActivity',
  'Activities.Delete': 'deleteActivity',
  'Auth.Login': 'login',
  'Auth.Refresh': 'refreshLogin',
  'Lodging.UpdateAssignments': 'updateLodging',
  'Lodging.ApplyDefaults': 'applyLodgingDefaults',
  'Participants.Get': 'readParticipant',
  'Participants.Create': 'createParticipant',
  'Participants.Update': 'updateParticipant',
  'Participants.Search': 'searchParticipants',
  'Rooms.GetRoom': 'readRoom',
  'Rooms.GetRooms': 'readRooms',
  'Rooms.CreateRoom': 'createRoom',
  'Rooms.UpdateRoom': 'updateRoom',
  'Rooms.DeleteRoom': 'deleteRoom',
  'Users.Create': 'createUser',
  'Users.Update': 'updateUser',
  'Users.UpdateRole': 'updateRole',
};

const statuses = ['400', '401', '403', '404', '405', '409', '422', '429', '500', '502', '503', '504'] as const;
const storedMessage = /^([\w]+)\.([\w]+) · HTTP ([45]\d{2}) · (\d+) ms$/;

export function describeDiagnostic(message: string, translate: (key: string) => string) {
  const match = storedMessage.exec(message);
  if (!match) return null;
  const [, controller, action, code, milliseconds] = match;
  const key = endpoints[controller + '.' + action];
  const validStatus = statuses.some(status => status === code);
  const words = (value: string) => value.replace(/([a-z0-9])([A-Z])/g, '$1 $2').replaceAll('_', ' ');
  return {
    operation: key ? translate('log.operation.' + key) : words(controller) + ' · ' + words(action),
    reason: translate('log.http.' + (validStatus ? code : code.startsWith('5') ? 'server' : 'request')),
    code,
    milliseconds,
    endpoint: controller + '.' + action,
  };
}

export function appendDiagnosticSearch(
  params: HttpParams,
  query: string,
  translate: (key: string) => string,
): HttpParams {
  let result = params.set('filter', query);
  if (!query) return result;
  const term = query.toLocaleLowerCase();
  for (const [endpoint, key] of Object.entries(endpoints)) {
    if (
      translate('log.operation.' + key)
        .toLocaleLowerCase()
        .includes(term)
    )
      result = result.append('matchingEndpoints', endpoint);
  }
  for (const status of statuses) {
    if (
      translate('log.http.' + status)
        .toLocaleLowerCase()
        .includes(term)
    )
      result = result.append('matchingStatuses', status);
  }
  return result;
}
