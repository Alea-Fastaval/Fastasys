import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export interface BoardgameVotingRow {
  gameId: number;
  title: string;
  place: number | null;
  firstPreferences: number;
  ballotAppearances: number;
}

export interface BoardgameVotingResults {
  year: number | null;
  ballotCount: number;
  rows: BoardgameVotingRow[];
}

@Injectable({ providedIn: 'root' })
export class BoardgameVotingApi {
  private readonly http = inject(HttpClient);

  public results() {
    return this.http.get<BoardgameVotingResults>('/api/boardgame-voting/results');
  }
}
