import { Input } from '../../shared/components/input/input';
import { DOCUMENT } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import { NzTableModule } from 'ng-zorro-antd/table';
import { TableControls, Button, Card, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { conventionLocalToIso, toConventionLocalInput } from '../../shared/utils/convention-time';

import { ScenarioBallotPrint, ScenarioPrintBatch } from './scenario-ballot-print';

const api = '/api/scenario-voting';
export const SCENARIO_JURY_PRIVILEGE = 'scenario_vote_jury';
export const scenarioJuryGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(SCENARIO_JURY_PRIVILEGE) || inject(Router).createUrlTree(['/']);

interface Title {
  title: string;
  titleEnglish: string;
}
interface Session extends Title {
  id: number;
  startTime: string;
}
interface Result extends Title {
  id: number;
  issued: number;
  yes: number;
  no: number;
}

@Component({
  selector: 'app-scenario-ballot',
  imports: [Input, FormsModule, Button, Card, TranslatePipe],
  templateUrl: './scenario-ballot.html',
  styleUrl: './scenario-voting.scss',
})
export class ScenarioBallotComponent {
  private readonly http = inject(HttpClient);
  protected readonly i18n = inject(TranslationService);
  protected readonly pending = signal(false);
  protected readonly error = signal('');
  protected readonly scenario = signal<Title | null>(null);
  protected readonly confirmed = signal(false);
  protected code = '';
  protected choice: boolean | null = null;
  private reviewedCode = '';

  protected inspect(): void {
    if (this.pending() || !this.code.trim()) return;
    this.pending.set(true);
    this.error.set('');
    const code = this.code.trim();
    this.http.post<Title>(api + '/inspect', { code }).subscribe({
      next: title => {
        this.reviewedCode = code;
        this.scenario.set(title);
        this.pending.set(false);
      },
      error: () => {
        this.error.set('cannotInspect');
        this.pending.set(false);
      },
    });
  }

  protected vote(): void {
    if (this.pending() || !this.scenario() || this.choice === null) return;
    this.pending.set(true);
    this.error.set('');
    this.http.post<null>(api + '/cast', { code: this.reviewedCode, choice: this.choice }).subscribe({
      next: () => {
        this.reset();
        this.confirmed.set(true);
      },
      error: () => {
        this.error.set('cannotVote');
        this.pending.set(false);
      },
    });
  }

  protected reset(): void {
    this.code = this.reviewedCode = '';
    this.choice = null;
    this.scenario.set(null);
    this.error.set('');
    this.confirmed.set(false);
    this.pending.set(false);
  }
}

@Component({
  selector: 'app-scenario-jury',
  imports: [
    TableControls,
    FormsModule,
    NzTableModule,
    Button,
    Card,
    TranslatePipe,
    ScenarioBallotPrint,
    Select,
    SelectChoice,
  ],
  templateUrl: './scenario-jury.html',
  styleUrl: './scenario-voting.scss',
})
export class ScenarioJuryComponent implements OnInit {
  private readonly document = inject(DOCUMENT);
  private readonly http = inject(HttpClient);
  protected readonly i18n = inject(TranslationService);
  protected readonly mayIssue = inject(AuthService).hasPrivilege();
  protected readonly results = signal<Result[]>([]);
  protected readonly sessions = signal<Session[]>([]);
  protected readonly codes = signal<string[]>([]);
  protected readonly batch = signal<ScenarioPrintBatch | null>(null);
  protected readonly loadError = signal('');
  protected readonly issueError = signal('');
  protected readonly issuing = signal(false);
  protected readonly formatSessionTime = toConventionLocalInput;
  protected scheduleId: number | null = null;
  protected count = 1;
  protected expires = '';

  public ngOnInit(): void {
    this.refresh();
    if (this.mayIssue) {
      this.http.get<Session[]>(api + '/sessions').subscribe({
        next: sessions => this.sessions.set(sessions),
        error: () => this.issueError.set('sessionsFailed'),
      });
    }
  }

  protected refresh(): void {
    this.loadError.set('');
    this.http.get<Result[]>(api + '/results').subscribe({
      next: rows => this.results.set(rows),
      error: () => this.loadError.set('resultsFailed'),
    });
  }

  protected printBallots(): void {
    if (this.batch()) this.document.defaultView?.print();
  }

  protected clearBatch(): void {
    this.codes.set([]);
    this.batch.set(null);
  }

  protected issue(): void {
    const expiresAt = conventionLocalToIso(this.expires);
    if (!this.mayIssue || this.issuing() || this.codes().length || this.scheduleId === null || !expiresAt) return;
    const session = this.sessions().find(item => item.id === this.scheduleId);
    if (!session) return;
    this.issuing.set(true);
    this.issueError.set('');
    this.http
      .post<{ codes: string[] }>(api + '/issue', { scheduleId: this.scheduleId, count: this.count, expiresAt })
      .subscribe({
        next: batch => {
          this.codes.set(batch.codes);
          this.batch.set({
            codes: batch.codes,
            title: session.title,
            englishTitle: session.titleEnglish,
            votingUrl: new URL('/scenario-vote', this.document.location.origin).href,
            expires: toConventionLocalInput(expiresAt),
          });
          this.issuing.set(false);
          this.refresh();
        },
        error: () => {
          this.issueError.set('issueFailed');
          this.issuing.set(false);
        },
      });
  }
}
