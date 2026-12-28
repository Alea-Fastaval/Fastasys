import { DatePipe } from '@angular/common';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, CanActivateFn, Router } from '@angular/router';
import { Badge, Button, Icon, Input, Select, SelectOption, Table, TableColumn, Tooltip } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { AUDIT_LOG_PRIVILEGES, LOGGING_PRIVILEGES } from '@shared/types/log-privileges';
import { appendDiagnosticSearch, describeDiagnostic, describeOperation } from './diagnostic-presentation';
import { appendAuditSearch, auditActions } from './audit-search';
import { catchError, finalize, map, Observable, of, Subject, switchMap } from 'rxjs';

interface DiagnosticEntry {
  id: number;
  level: number;
  message: string;
  dateTime: string;
  actorUserId: number | null;
  actorName: string | null;
}

interface AuditEntry {
  id: number;
  occurredAtUtc: string;
  actorUserId: number;
  actorName: string | null;
  actorFullName: string | null;
  targetType: string;
  targetId: string;
  action: string;
  changedFields?: string[] | null;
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
  imports: [Badge, Button, Icon, Table, FormsModule, TranslatePipe, Input, Select, DatePipe, Tooltip],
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
  private readonly appliedFilter = signal('');
  protected readonly actorFilter = signal('');
  private readonly appliedActorFilter = signal('');
  private paginationQueued = false;
  protected readonly auditAction = signal('');
  protected readonly logLevel = signal(3);
  protected readonly diagnosticOperation = signal('');
  protected readonly operations = signal<string[]>([]);
  private readonly diagnosticEntries = signal<DiagnosticEntry[]>([]);
  protected readonly diagnosticRows = computed(() =>
    this.diagnosticEntries().map(row => ({
      ...row,
      description: describeDiagnostic(row.message, key => this.i18n.translate(key)),
    })),
  );
  protected readonly auditEntries = signal<AuditEntry[]>([]);
  protected readonly total = signal(0);
  protected readonly loading = signal(false);
  protected readonly failed = signal(false);

  protected readonly logLevels = ['neutral', 'neutral', 'primary', 'warning', 'danger', 'danger'] as const;
  protected readonly logLevelOptions = computed<SelectOption<number>[]>(() =>
    this.logLevels.map((_, value) => ({
      value,
      label: this.i18n.translate(value === 0 ? 'log.allLevels' : 'log.level' + value),
    })),
  );
  protected readonly auditActionOptions = computed<SelectOption<string>[]>(() =>
    ['', ...auditActions].map(value => ({
      value,
      label: this.i18n.translate(value ? 'log.action.' + value : 'log.allActions'),
    })),
  );
  protected readonly operationOptions = computed<SelectOption<string>[]>(() => [
    { value: '', label: this.i18n.translate('log.allOperations') },
    ...this.operations()
      .map(value => ({ value, label: describeOperation(value, key => this.i18n.translate(key)) }))
      .sort((left, right) => left.label.localeCompare(right.label)),
  ]);
  protected readonly diagnosticColumns = computed<TableColumn<DiagnosticEntry>[]>(() =>
    ['timestamp', 'loglevel', 'diagnosticActor', 'message'].map(key => ({
      key,
      title: this.i18n.translate('log.' + key),
      width: key === 'message' ? undefined : '1%',
    })),
  );
  protected readonly auditColumns = computed<TableColumn<AuditEntry>[]>(() =>
    ['timestamp', 'actor', 'auditAction', 'auditTarget', 'auditChange'].map(key => ({
      key,
      title: this.i18n.translate('log.' + key),
      width: key === 'timestamp' ? '1%' : undefined,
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
            params = appendAuditSearch(params.set('action', this.auditAction()), this.appliedFilter(), key =>
              this.i18n.translate(key),
            );
          } else {
            const actor = this.appliedActorFilter();
            if (actor) params = params.set('actor', actor);
            const operation = this.diagnosticOperation();
            if (operation) params = params.set('operation', operation);
            params = appendDiagnosticSearch(params.set('logLevel', this.logLevel()), this.appliedFilter(), key =>
              this.i18n.translate(key),
            );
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

    if (!this.isAudit) {
      this.http
        .get<string[]>('/api/log/operations')
        .pipe(
          catchError(() => of([])),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe(operations => this.operations.set(operations));
    }
    this.refresh();
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected applyFilters(): void {
    this.appliedFilter.set(this.filter().trim());
    this.appliedActorFilter.set(this.actorFilter().trim());
    this.page.set(1);
    this.refresh();
  }

  protected changePage(page: number): void {
    if (page === this.page()) return;
    this.page.set(page);
    this.queuePageRefresh();
  }

  protected changePageSize(size: number): void {
    if (this.pageSize() === size) return;
    this.pageSize.set(size);
    this.queuePageRefresh();
  }

  private queuePageRefresh(): void {
    if (this.paginationQueued) return;
    this.paginationQueued = true;
    queueMicrotask(() => {
      this.paginationQueued = false;
      this.refresh();
    });
  }

  protected setOperation(operation: string): void {
    this.diagnosticOperation.set(operation);
    this.applyFilters();
  }

  protected setLevel(level: number): void {
    if (this.logLevelOptions().some(option => option.value === level)) {
      this.logLevel.set(level);
      this.applyFilters();
    }
  }
}
