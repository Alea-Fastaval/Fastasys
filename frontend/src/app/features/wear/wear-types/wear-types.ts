import { WearApi } from '../wear-api';
import {
  Component,
  computed,
  DestroyRef,
  ElementRef,
  OnInit,
  afterRenderEffect,
  inject,
  signal,
  viewChild,
  input,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { WearTypeSummary } from '@shared/types';
import { Notifications, Table, Button } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { WearTypeDetailComponent } from '../wear-type-detail/wear-type-detail';
import { WearTypeFormComponent } from '../wear-type-form/wear-type-form';

type CatalogPanel = { mode: 'new' } | { mode: 'details' | 'edit' | 'delete'; type: WearTypeSummary };

@Component({
  selector: 'app-wear-types',
  imports: [Table, Button, TranslatePipe, WearTypeDetailComponent, WearTypeFormComponent],
  templateUrl: './wear-types.html',
  styleUrl: './wear-types.scss',
})
export class WearTypesComponent implements OnInit {
  private readonly notifications = inject(Notifications);
  private readonly wearApi = inject(WearApi);
  private readonly destroy = inject(DestroyRef);
  private readonly translation = inject(TranslationService);
  private readonly dialog = viewChild<ElementRef<HTMLDialogElement>>('catalogDialog');
  private readonly title = viewChild<ElementRef<HTMLElement>>('dialogTitle');
  private readonly catalogTitle = viewChild<ElementRef<HTMLElement>>('catalogTitle');

  public readonly embedded = input(false);

  public readonly mayEdit = inject(AuthService).hasPrivilege('wear_edit');
  public readonly types = signal<WearTypeSummary[] | null>(null);
  public readonly failed = signal(false);
  public readonly sortedTypes = computed(() => {
    const types = this.types();
    if (!types) return null;
    const collator = new Intl.Collator(this.translation.currentLang(), { numeric: true, sensitivity: 'base' });
    return [...types].sort((a, b) => collator.compare(this.name(a), this.name(b)) || a.id - b.id);
  });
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
    this.wearApi
      .types()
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
    this.notifications.showTranslated('success', 'wear.messages.' + (isNew ? 'created' : 'updated'));
    this.close();
    this.load();
  }

  public deleteType(): void {
    const panel = this.panel();
    if (!this.mayEdit || this.saving() || this.deleteBlocked() || panel?.mode !== 'delete') return;
    this.deleteError.set(null);
    this.saving.set(true);
    this.wearApi
      .deleteType(panel.type.id)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.types.update(rows => rows?.filter(row => row.id !== panel.type.id) ?? null);
          this.notifications.showTranslated('success', 'wear.messages.deleted');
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

  public name(type: WearTypeSummary): string {
    return this.translation.currentLang() === 'en' ? type.nameEnglish || type.nameDanish : type.nameDanish;
  }

  public description(type: WearTypeSummary): string {
    return this.translation.currentLang() === 'en'
      ? type.descriptionEnglish || type.descriptionDanish
      : type.descriptionDanish;
  }
}
