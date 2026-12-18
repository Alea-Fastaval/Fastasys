import { DatePipe } from '@angular/common';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, CanActivateFn, Router } from '@angular/router';
import { Button, Input, Select, SelectOption, Table, TableColumn, TablePagination } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { AUDIT_LOG_PRIVILEGES, LOGGING_PRIVILEGES } from '@shared/types/log-privileges';
import { catchError, finalize, map, Observable, of, Subject, switchMap } from 'rxjs';

interface DiagnosticEntry {
  id: number;
  level: number;
  message: string;
  dateTime: string;
}

interface AuditEntry {
  id: number;
  occurredAtUtc: string;
  actorUserId: number;
  actorName: string | null;
  targetType: string;
  targetId: string;
  action: string;
}

interface LogPage<T> {
  items: T[];
  total: number;
}

export const loggingViewGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(...LOGGING_PRIVILEGES) || inject(Router).createUrlTree(['/']);

export const auditViewGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege(...AUDIT_LOG_PRIVILEGES) || inject(Router).createUrlTree(['/']);

@Component({
  selector: 'app-festival-log',
  imports: [Button, Table, FormsModule, TranslatePipe, Input, Select, DatePipe, TablePagination],
  templateUrl: './log-overview.html',
  styleUrl: './log-overview.scss',
})
export class LogOverviewComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();

  protected readonly isAudit = inject(ActivatedRoute).snapshot.data['audit'] === true;
  protected readonly page = signal(1);
  protected readonly pageSize = signal(25);
  protected readonly filter = signal('');
  protected readonly actor = signal('');
  protected readonly auditAction = signal('');
  protected readonly logLevel = signal(3);
  protected readonly diagnosticEntries = signal<DiagnosticEntry[]>([]);
  protected readonly auditEntries = signal<AuditEntry[]>([]);
  protected readonly total = signal(0);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);

  protected readonly pageSizeOptions: SelectOption<number>[] = [10, 25, 50, 100].map(value => ({
    value,
    label: String(value),
  }));
  protected readonly logLevelOptions = computed<SelectOption<number>[]>(() =>
    [0, 3, 4].map(value => ({ value, label: this.i18n.translate('log.level' + value) })),
  );
  protected readonly auditActionOptions = computed<SelectOption<string>[]>(() =>
    [
      '',
      'create',
      'update',
      'delete',
      'checkInChanged',
      'signupState',
      'passwordChanged',
      'accountStatus',
      'scheduleStatus',
    ].map(value => ({ value, label: this.i18n.translate(value ? 'log.action.' + value : 'log.allActions') })),
  );
  protected readonly diagnosticColumns = computed<TableColumn<DiagnosticEntry>[]>(() =>
    ['timestamp', 'loglevel', 'message'].map(key => ({ key, title: this.i18n.translate('log.' + key) })),
  );
  protected readonly auditColumns = computed<TableColumn<AuditEntry>[]>(() =>
    ['timestamp', 'actor', 'auditAction', 'auditTarget'].map(key => ({
      key,
      title: this.i18n.translate('log.' + key),
    })),
  );

  ngOnInit(): void {
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          let params = new HttpParams().set('page', this.page()).set('pageSize', this.pageSize());
          if (this.isAudit) {
            params = params.set('target', this.filter().trim()).set('action', this.auditAction());
            if (this.actor().trim()) params = params.set('actor', this.actor().trim());
          } else {
            params = params.set('filter', this.filter()).set('logLevel', this.logLevel());
          }

          const request: Observable<{ audit: LogPage<AuditEntry> } | { diagnostic: LogPage<DiagnosticEntry> }> = this
            .isAudit
            ? this.http.get<LogPage<AuditEntry>>('/api/log/audit', { params }).pipe(map(result => ({ audit: result })))
            : this.http
                .get<LogPage<DiagnosticEntry>>('/api/log', { params })
                .pipe(map(result => ({ diagnostic: result })));
          return request.pipe(
            catchError(() => of(null)),
            finalize(() => this.loading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(result => {
        this.failed.set(result === null);
        this.auditEntries.set(result && 'audit' in result ? result.audit.items : []);
        this.diagnosticEntries.set(result && 'diagnostic' in result ? result.diagnostic.items : []);
        this.total.set(result ? ('audit' in result ? result.audit.total : result.diagnostic.total) : 0);
      });

    this.refresh();
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected applyFilters(): void {
    this.page.set(1);
    this.refresh();
  }

  protected changePage(page: number): void {
    if (page === this.page()) return;
    this.page.set(page);
    this.refresh();
  }

  protected setPageSize(size: number): void {
    if (this.pageSizeOptions.some(option => option.value === size)) {
      this.pageSize.set(size);
      this.applyFilters();
    }
  }

  protected setLevel(level: number): void {
    if (this.logLevelOptions().some(option => option.value === level)) {
      this.logLevel.set(level);
      this.applyFilters();
    }
  }
}
