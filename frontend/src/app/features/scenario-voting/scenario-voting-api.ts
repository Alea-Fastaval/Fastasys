import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

const api = '/api/scenario-voting';

export interface Title {
  title: string;
  titleEnglish: string;
}
export interface Session extends Title {
  id: number;
  startTime: string;
}
export interface Result extends Title {
  id: number;
  issued: number;
  yes: number;
  no: number;
}

@Injectable({ providedIn: 'root' })
export class ScenarioVotingApi {
  private readonly http = inject(HttpClient);

  public inspect(code: string) {
    return this.http.post<Title>(api + '/inspect', { code });
  }

  public cast(code: string, choice: boolean) {
    return this.http.post<null>(api + '/cast', { code, choice });
  }

  public sessions() {
    return this.http.get<Session[]>(api + '/sessions');
  }

  public results() {
    return this.http.get<Result[]>(api + '/results');
  }

  public issue(scheduleId: number, count: number, expiresAt: string) {
    return this.http.post<{ codes: string[] }>(api + '/issue', { scheduleId, count, expiresAt });
  }
}
