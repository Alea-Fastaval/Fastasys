import { Input } from '../../shared/components/input/input';
import { ButtonControl } from '../../shared/components/button/button-control';
import { Component, OnInit, signal, inject, computed } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Boardgame, BoardgameLoan } from '@shared/types';
import { Badge, Card } from '@shared/components';
import { AuthService } from '@shared/services';
import { BOARDGAME_DISTRIBUTION } from '@shared/types/module-privileges';

@Component({
  selector: 'app-boardgames',
  imports: [Input, ButtonControl, CommonModule, FormsModule, Card, Badge],
  templateUrl: './boardgames.html',
  styleUrl: './boardgames.scss',
})
export class BoardgamesComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  protected readonly mayDistribute = computed(() => this.auth.hasPrivilege(...BOARDGAME_DISTRIBUTION));

  public readonly games = signal<Boardgame[]>([]);
  public readonly loans = signal<BoardgameLoan[]>([]);
  public searchQuery = '';

  public ngOnInit(): void {
    this.loadData();
  }

  public loadData(): void {
    const url = this.searchQuery ? `/api/boardgames?search=${encodeURIComponent(this.searchQuery)}` : '/api/boardgames';
    this.http.get<Boardgame[]>(url).subscribe(data => this.games.set(data));
    if (this.mayDistribute()) {
      this.http.get<BoardgameLoan[]>('/api/boardgames/loans').subscribe(data => this.loans.set(data));
    }
  }

  public onSearch(): void {
    this.loadData();
  }

  public checkout(game: Boardgame): void {
    if (!this.mayDistribute()) return;
    this.http.post(`/api/boardgames/${game.id}/checkout`, { participantId: 1 }).subscribe(() => this.loadData());
  }

  public returnGame(game: Boardgame): void {
    if (!this.mayDistribute()) return;
    this.http.post(`/api/boardgames/${game.id}/return`, {}).subscribe(() => this.loadData());
  }
}
