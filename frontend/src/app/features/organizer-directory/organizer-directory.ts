import { Input } from '../../shared/components/input/input';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router, RouterLink } from '@angular/router';
import { NzTableModule } from 'ng-zorro-antd/table';
import { TableControls, Button, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';

export const organizerDirectoryGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege('participant_view', 'participant_edit') || inject(Router).createUrlTree(['/']);

interface Organizer {
  id: number;
  name: string;
  areaId: number | null;
  area: string | null;
  areaEnglish: string | null;
  title: string | null;
  reportsToId: number | null;
}

@Component({
  selector: 'app-organizer-directory',
  imports: [TableControls, Input, Select, SelectChoice, FormsModule, RouterLink, NzTableModule, Button, TranslatePipe],
  templateUrl: './organizer-directory.html',
  styleUrl: './organizer-directory.scss',
})
export class OrganizerDirectoryComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly i18n = inject(TranslationService);
  private readonly destroy = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly titleInput = viewChild<ElementRef<HTMLInputElement>>('titleInput');
  protected readonly mayEdit = inject(AuthService).hasPrivilege('participant_edit');
  protected readonly entries = signal<Organizer[]>([]);
  protected readonly query = signal('');
  protected readonly loading = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly saving = signal(false);
  protected readonly saveError = signal('');
  protected readonly selected = signal<Organizer | null>(null);
  protected title = '';
  protected supervisorId: number | null = null;
  protected readonly byId = computed(() => new Map(this.entries().map(entry => [entry.id, entry])));
  protected readonly groups = computed(() => {
    const lang = this.i18n.currentLang();
    const collator = new Intl.Collator(lang, { sensitivity: 'base' });
    const fold = (text: string) => text.toLocaleLowerCase(lang);
    const search = fold(this.query().trim());
    const groups = new Map<number | null, { id: number | null; label: string; entries: Organizer[] }>();
    for (const entry of this.entries()) {
      const area =
        (lang === 'en' ? entry.areaEnglish || entry.area : entry.area) ||
        this.i18n.translate('organizerDirectory.noArea');
      const supervisor = this.byId().get(entry.reportsToId ?? -1);
      if (
        search &&
        ![entry.name, area, entry.title ?? '', supervisor?.name ?? ''].some(value => fold(value).includes(search))
      )
        continue;
      const group = groups.get(entry.areaId) ?? { id: entry.areaId, label: area, entries: [] };
      group.entries.push(entry);
      groups.set(entry.areaId, group);
    }
    return [...groups.values()]
      .map(group => ({
        ...group,
        entries: group.entries.sort(
          (a, b) => collator.compare(a.title ?? '', b.title ?? '') || collator.compare(a.name, b.name),
        ),
      }))
      .sort((a, b) => Number(a.id === null) - Number(b.id === null) || collator.compare(a.label, b.label));
  });

  public ngOnInit(): void {
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.loadFailed.set(false);
    this.http
      .get<Organizer[]>('/api/organizer-directory')
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: entries => {
          this.entries.set(entries);
          this.loading.set(false);
        },
        error: () => {
          this.loading.set(false);
          this.loadFailed.set(true);
        },
      });
  }

  protected edit(entry: Organizer): void {
    if (!this.mayEdit || this.saving()) return;
    this.title = entry.title ?? '';
    this.supervisorId = entry.reportsToId;
    this.saveError.set('');
    this.selected.set(entry);
    afterNextRender(() => this.titleInput()?.nativeElement.focus(), { injector: this.injector });
  }

  protected save(): void {
    const selected = this.selected();
    if (!selected || !this.mayEdit || this.saving()) return;
    this.saving.set(true);
    this.saveError.set('');
    this.http
      .put<null>(`/api/organizer-directory/${selected.id}`, {
        title: this.title.trim() || null,
        reportsToId: this.supervisorId,
      })
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.selected.set(null);
          this.load();
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          const payload: unknown = error.error;
          const code = payload && typeof payload === 'object' && 'code' in payload ? payload.code : undefined;
          this.saveError.set(
            code === 'reportingCycle' || code === 'unknownOrganizer' || code === 'directoryChanged'
              ? code
              : 'saveFailed',
          );
        },
      });
  }
}
