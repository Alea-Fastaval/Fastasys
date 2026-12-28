import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Boardgame, BoardgameLoan, CheckoutBoardgameDto, BoardgameBorrower } from './boardgames.types';

@Injectable({ providedIn: 'root' })
export class BoardgameApi {
  private readonly http = inject(HttpClient);
  private readonly endpoint = '/api/boardgames';

  public catalog(search: string) {
    const url = search ? `${this.endpoint}?search=${encodeURIComponent(search)}` : this.endpoint;
    return this.http.get<Boardgame[]>(url);
  }

  public loans() {
    return this.http.get<BoardgameLoan[]>(this.endpoint + '/loans');
  }

  public borrowers(search: string) {
    return this.http.get<BoardgameBorrower[]>(this.endpoint + '/borrowers', { params: { search } });
  }

  public checkout(id: number, input: CheckoutBoardgameDto) {
    return this.http.post<{ message: string; loanId: number }>(`${this.endpoint}/${id}/checkout`, input);
  }

  public returnGame(id: number) {
    return this.http.post<{ message: string }>(`${this.endpoint}/${id}/return`, {});
  }
}
