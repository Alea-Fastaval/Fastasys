import { Input } from '../../shared/components/input/input';
import { ButtonControl } from '../../shared/components/button/button-control';
import { Component, OnInit, signal, inject, computed } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Boardgame, BoardgameBorrower, BoardgameLoan } from './boardgames.types';
import { BoardgameApi } from './boardgame-api';
import { Badge, Card, Modal, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { BOARDGAME_DISTRIBUTION } from '@shared/types/module-privileges';

@Component({
  selector: 'app-boardgames',
  imports: [Input, ButtonControl, CommonModule, FormsModule, Card, Badge, Modal, Select, SelectChoice, TranslatePipe],
  templateUrl: './boardgames.html',
  styleUrl: './boardgames.scss',
})
export class BoardgamesComponent implements OnInit {
  private readonly api = inject(BoardgameApi);
  private readonly auth = inject(AuthService);
  protected readonly mayDistribute = computed(() => this.auth.hasPrivilege(...BOARDGAME_DISTRIBUTION));

  public readonly games = signal<Boardgame[]>([]);
  public readonly loans = signal<BoardgameLoan[]>([]);
  public searchQuery = '';
  protected readonly selectedGame = signal<Boardgame | null>(null);
  protected readonly borrowerQuery = signal('');
  protected readonly borrowerId = signal<number | null>(null);
  protected readonly borrowers = signal<BoardgameBorrower[]>([]);
  protected readonly searching = signal(false);
  protected readonly searched = signal(false);
  protected readonly saving = signal(false);
  protected readonly checkoutError = signal<string | null>(null);
  private lookupVersion = 0;

  public ngOnInit(): void {
    this.loadData();
  }

  public loadData(): void {
    this.api.catalog(this.searchQuery).subscribe(data => this.games.set(data));
    if (this.mayDistribute()) {
      this.api.loans().subscribe(data => this.loans.set(data));
    }
  }

  public onSearch(): void {
    this.loadData();
  }

  protected openCheckout(game: Boardgame): void {
    if (!this.mayDistribute() || !game.isPresent) return;
    this.selectedGame.set(game);
    this.changeBorrowerQuery('');
  }

  protected closeCheckout(): void {
    if (this.saving()) return;
    this.selectedGame.set(null);
    this.changeBorrowerQuery('');
  }

  protected changeBorrowerQuery(query: string): void {
    this.lookupVersion++;
    this.borrowerQuery.set(query);
    this.borrowerId.set(null);
    this.borrowers.set([]);
    this.searching.set(false);
    this.searched.set(false);
    this.checkoutError.set(null);
  }

  protected validBorrowerQuery(): boolean {
    const term = this.borrowerQuery().trim();
    return term.length >= 2 || /^\d$/.test(term);
  }

  protected searchBorrowers(): void {
    if (!this.mayDistribute() || !this.selectedGame() || !this.validBorrowerQuery() || this.saving()) return;
    const version = ++this.lookupVersion;
    this.borrowerId.set(null);
    this.borrowers.set([]);
    this.searching.set(true);
    this.searched.set(false);
    this.checkoutError.set(null);
    this.api.borrowers(this.borrowerQuery().trim()).subscribe({
      next: borrowers => {
        if (version !== this.lookupVersion) return;
        this.borrowers.set(borrowers);
        this.searching.set(false);
        this.searched.set(true);
      },
      error: () => {
        if (version !== this.lookupVersion) return;
        this.searching.set(false);
        this.checkoutError.set('boardgameCheckout.lookupFailed');
      },
    });
  }

  protected confirmCheckout(): void {
    const game = this.selectedGame();
    const id = this.borrowerId();
    if (
      !this.mayDistribute() ||
      !game ||
      !this.borrowers().some(row => row.id === id) ||
      id === null ||
      this.saving()
    ) {
      return;
    }

    this.saving.set(true);
    this.checkoutError.set(null);
    this.api.checkout(game.id, { participantId: id }).subscribe({
      next: () => {
        this.saving.set(false);
        this.closeCheckout();
        this.loadData();
      },
      error: err => {
        this.saving.set(false);
        if (err.error?.message === 'Boardgame is currently on loan') {
          this.checkoutError.set('boardgameCheckout.alreadyLoaned');
          this.borrowerId.set(null);
          this.borrowers.set([]);
          this.loadData();
          return;
        }
        this.checkoutError.set('boardgameCheckout.failed');
      },
    });
  }

  public returnGame(game: Boardgame): void {
    if (!this.mayDistribute()) return;
    this.api.returnGame(game.id).subscribe(() => this.loadData());
  }
}
