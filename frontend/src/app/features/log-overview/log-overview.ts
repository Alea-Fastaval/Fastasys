import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import { Button, Card, Select, SelectChoice, Table } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';

interface LogEntry {
  id: number;
  level: number;
  message: string;
  dateTime: number;
}

enum LogLevel {
  Trace = 0,
  Debug = 1,
  Information = 2,
  Warning = 3,
  Error = 4,
  Critical = 5,
}

export const LOGGING_PRIVILEGES = ['logging_view'] as const;
export const loggingViewGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(...LOGGING_PRIVILEGES) || inject(Router).createUrlTree(['/']);

@Component({
  selector: 'app-festival-log',
  imports: [Table, Select, SelectChoice, FormsModule, Button, Card, TranslatePipe],
  templateUrl: './log-overview.html',
  styleUrl: './log-overview.scss',
})
export class LogOverviewComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);

  protected readonly pageSize = signal<number>(10);
  protected readonly page = signal<number>(1);
  protected readonly filter = signal<string>('');
  protected readonly logLevel = signal<LogLevel>(LogLevel.Trace);

  protected readonly logEntries = signal<LogEntry[]>([]);
  protected readonly logEntryCount = signal<number>(0);

  ngOnInit(): void {
    this.readLogEntries();
  }

  protected readLogEntries() {
    const options = {
      params: new HttpParams()
        .set('page', this.page())
        .set('pageSize', this.pageSize())
        .set('filter', this.filter())
        .set('logLevel', this.logLevel()),
    };

    this.http.get<LogEntry[]>('/api/log', options).subscribe({
      next: result => {
        this.logEntries.set(result);
      },
    });
  }

  protected readLogCount() {
    this.http.get<number>('/api/log/count').subscribe({
      next: result => {
        this.logEntryCount.set(result);
      },
    });
  }
}
