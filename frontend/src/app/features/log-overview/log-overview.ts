import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import { Table, TableColumn, Input, Select, SelectOption } from '@shared/components';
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
  imports: [Table, FormsModule, TranslatePipe, Input, Select],
  templateUrl: './log-overview.html',
  styleUrl: './log-overview.scss',
})
export class LogOverviewComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);

  protected readonly pageSize = signal<number>(10);
  protected get pageSizeOptions(): SelectOption<number>[] {
    return [
      { value: 10, label: '10' },
      { value: 25, label: '25' },
      { value: 50, label: '50' },
      { value: 100, label: '100' },
    ];
  }

  protected get logLevelOptions(): SelectOption<number>[] {
    return [
      { value: 0, label: 'trace' },
      { value: 1, label: 'debug' },
      { value: 2, label: 'information' },
      { value: 3, label: 'warning' },
      { value: 4, label: 'error' },
      { value: 5, label: 'critical' },
    ];
  }
  protected readonly page = signal<number>(1);
  protected readonly filter = signal<string>('');
  protected readonly logLevel = signal<LogLevel>(LogLevel.Trace);

  protected readonly logEntries = signal<LogEntry[]>([]);
  protected readonly logEntryCount = signal<number>(0);
  protected readonly loading = signal(false);
  protected readonly tableColumns = computed<readonly TableColumn<LogEntry>[]>(() => [
    {
      key: 'timestamp',
      title: this.i18n.translate('log.timestamp'),
      sort: (left, right) => left.dateTime - right.dateTime,
      align: 'left',
    },
    {
      key: 'level',
      title: this.i18n.translate('log.loglevel'),
      align: 'left',
    },
    {
      key: 'message',
      title: this.i18n.translate('log.message'),
      align: 'left',
    },
  ]);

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
    this.loading.set(true);
    this.http
      .get<LogEntry[]>('/api/log', options)
      .subscribe({
        next: result => {
          this.logEntries.set(result);
        },
      })
      .add(() => this.loading.set(false));
  }

  protected readLogCount() {
    this.http.get<number>('/api/log/count').subscribe({
      next: result => {
        this.logEntryCount.set(result);
      },
    });
  }

  protected displayLogLevel(level: LogLevel): string {
    switch (level) {
      case LogLevel.Trace:
        return 'Trace';
      case LogLevel.Debug:
        return 'Debug';
      case LogLevel.Information:
        return 'Information';
      case LogLevel.Warning:
        return 'Warning';
      case LogLevel.Error:
        return 'Error';
      case LogLevel.Critical:
        return 'Critical';
      default:
        return 'N/A';
    }
  }
}
