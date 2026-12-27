import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Button, Card, Table, type TableColumn } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';

import { BoardgameVotingApi, BoardgameVotingRow, BoardgameVotingResults } from './boardgame-voting-api';

@Component({
  selector: 'app-boardgame-voting',
  imports: [Button, Card, Table, TranslatePipe],
  templateUrl: './boardgame-voting.html',
  styles: `
    .table-scroll {
      max-inline-size: 100%;
      overflow-x: auto;
    }
  `,
})
export class BoardgameVotingComponent implements OnInit {
  private readonly api = inject(BoardgameVotingApi);
  private readonly i18n = inject(TranslationService);
  private readonly untilDestroyed = takeUntilDestroyed<BoardgameVotingResults>();
  protected readonly results = signal<BoardgameVotingResults | null>(null);
  protected readonly loading = signal(false);
  protected readonly loadError = signal(false);

  protected readonly columns = computed<readonly TableColumn<BoardgameVotingRow>[]>(() => [
    {
      key: 'place',
      title: this.i18n.translate('boardgameVoting.place'),
      sort: (a, b) => (a.place ?? Number.MAX_SAFE_INTEGER) - (b.place ?? Number.MAX_SAFE_INTEGER),
    },
    {
      key: 'title',
      title: this.i18n.translate('boardgameVoting.game'),
      sort: (a, b) => a.title.localeCompare(b.title, this.i18n.currentLang()),
    },
    {
      key: 'firstPreferences',
      title: this.i18n.translate('boardgameVoting.firstPreferences'),
      sort: (a, b) => a.firstPreferences - b.firstPreferences,
    },
    {
      key: 'appearances',
      title: this.i18n.translate('boardgameVoting.appearances'),
      sort: (a, b) => a.ballotAppearances - b.ballotAppearances,
    },
  ]);

  public ngOnInit(): void {
    this.refresh();
  }

  protected refresh(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.loadError.set(false);
    this.api
      .results()
      .pipe(this.untilDestroyed)
      .subscribe({
        next: results => {
          this.results.set(results);
          this.loading.set(false);
        },
        error: () => {
          this.results.set(null);
          this.loadError.set(true);
          this.loading.set(false);
        },
      });
  }
}
