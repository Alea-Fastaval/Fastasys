import {
  Component,
  DestroyRef,
  ElementRef,
  Input,
  OnInit,
  afterRenderEffect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { NzTableModule } from 'ng-zorro-antd/table';
import { MoveWearTypeDto, WearTypeSummary } from '@shared/types';
import { TableControls, Button } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';
import { WearFlash, WearFlashService } from '../wear-flash.service';
import { WearTypeDetailComponent } from '../wear-type-detail/wear-type-detail';
import { WearTypeFormComponent } from '../wear-type-form/wear-type-form';

type CatalogPanel = { mode: 'new' } | { mode: 'details' | 'edit' | 'delete'; type: WearTypeSummary };

const api = '/api/wear-types';

@Component({
  selector: 'app-wear-types',
  imports: [TableControls, Button, NzTableModule, TranslatePipe, WearTypeDetailComponent, WearTypeFormComponent],
  templateUrl: './wear-types.html',
  styleUrl: './wear-types.scss',
})
export class WearTypesComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog = viewChild<ElementRef<HTMLDialogElement>>('catalogDialog');
  private readonly title = viewChild<ElementRef<HTMLElement>>('dialogTitle');
  private readonly catalogTitle = viewChild<ElementRef<HTMLElement>>('catalogTitle');

  @Input() public embedded = false;

  public readonly flash = signal<WearFlash | null>(inject(WearFlashService).take());
  public readonly mayEdit = inject(AuthService).hasPrivilege('wear_edit');
  public readonly types = signal<WearTypeSummary[] | null>(null);
  public readonly failed = signal(false);
  public readonly moveFailed = signal(false);
  public readonly busy = signal(false);
  public readonly saving = signal(false);
  public readonly panel = signal<CatalogPanel | null>(null);
  public readonly deleteBlocked = signal(false);
  public readonly deleteError = signal<string | null>(null);

  constructor() {
    afterRenderEffect(() => {
      if (this.panel()) this.title()?.nativeElement.focus();
    });
  }

  public ngOnInit(): void {
    this.load();
  }

  public load(): void {
    this.busy.set(true);
    this.failed.set(false);
    this.http
      .get<WearTypeSummary[]>(api)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: types => {
          this.types.set(types);
          this.busy.set(false);
        },
        error: () => {
          this.failed.set(true);
          this.busy.set(false);
        },
      });
  }

  public show(panel: CatalogPanel): void {
    if (this.busy() || this.saving() || (!this.mayEdit && panel.mode !== 'details')) return;
    this.deleteBlocked.set(false);
    this.deleteError.set(null);
    this.panel.set(panel);
    const dialog = this.dialog()?.nativeElement;
    if (dialog && !dialog.open) dialog.showModal();
  }

  public close(event?: Event): void {
    event?.preventDefault();
    if (this.saving()) return;

    const dialog = this.dialog()?.nativeElement;
    this.panel.set(null);
    dialog?.close();
    if (dialog?.ownerDocument.activeElement === dialog?.ownerDocument.body) {
      this.catalogTitle()?.nativeElement.focus();
    }
  }

  public saved(): void {
    const isNew = this.panel()?.mode === 'new';
    this.flash.set({ type: 'success', key: isNew ? 'created' : 'updated' });
    this.close();
    this.load();
  }

  public deleteType(): void {
    const panel = this.panel();
    if (!this.mayEdit || this.saving() || this.deleteBlocked() || panel?.mode !== 'delete') return;
    this.deleteError.set(null);
    this.saving.set(true);
    this.http
      .delete(`${api}/${panel.type.id}`)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.types.update(rows => rows?.filter(row => row.id !== panel.type.id) ?? null);
          this.flash.set({ type: 'success', key: 'deleted' });
          this.close();
          this.load();
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          const inUse = error.status === 409 && error.error?.reason === 'inUse';
          this.deleteBlocked.set(inUse);
          this.deleteError.set(inUse ? 'wear.workspace.catalog.deleteInUse' : 'wear.messages.deleteFailed');
        },
      });
  }

  public move(type: WearTypeSummary, direction: MoveWearTypeDto['direction']): void {
    if (!this.mayEdit || this.busy() || this.saving()) return;
    this.busy.set(true);
    this.moveFailed.set(false);
    const dto: MoveWearTypeDto = { direction };
    this.http
      .put(`${api}/${type.id}/position`, dto)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => this.load(),
        error: () => {
          this.busy.set(false);
          this.moveFailed.set(true);
        },
      });
  }
}
