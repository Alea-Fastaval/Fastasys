import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Button, Input, Select, Table, Tooltip } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import {
  ROOM_ATTRIBUTE_NAME_LIMIT,
  ROOM_ATTRIBUTE_TYPE_KEY,
  ROOM_ATTRIBUTE_TYPES,
  ROOM_ATTRIBUTES_API,
  type RoomAttributeDefinition,
  type RoomAttributeOption,
  type RoomAttributeType,
} from './room-attributes';

interface AttributeDraft {
  readonly id: number | null;
  readonly name: string;
  readonly type: RoomAttributeType;
  readonly options: readonly RoomAttributeOption[];
}

@Component({
  selector: 'app-room-attribute-catalog',
  imports: [Button, FormsModule, Input, Select, Table, Tooltip, TranslatePipe],
  templateUrl: './room-attribute-catalog.html',
  styleUrl: './room-attribute-catalog.scss',
})
export class RoomAttributeCatalog {
  readonly definitions = input.required<readonly RoomAttributeDefinition[]>();
  readonly usedOptions = input<ReadonlyMap<number, ReadonlyMap<string, readonly string[]>>>(new Map());
  readonly changed = output<RoomAttributeDefinition[]>();

  private readonly http = inject(HttpClient);
  private readonly destroy = inject(DestroyRef);
  private readonly i18n = inject(TranslationService);

  protected readonly draft = signal<AttributeDraft | null>(null);
  protected readonly deleteTarget = signal<RoomAttributeDefinition | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly maximumNameLength = ROOM_ATTRIBUTE_NAME_LIMIT;
  protected readonly maximumOptions = 50;
  protected readonly maximumOptionLength = 100;
  protected readonly typeKeys = ROOM_ATTRIBUTE_TYPE_KEY;
  protected readonly types = computed(() =>
    ROOM_ATTRIBUTE_TYPES.map(value => ({ value, label: this.i18n.translate(this.typeKeys[value]) })),
  );
  protected readonly sorted = computed(() =>
    [...this.definitions()].sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true })),
  );
  protected readonly validName = computed(() => {
    const name = this.draft()?.name.trim();
    return !!name && name.length <= this.maximumNameLength;
  });

  protected readonly optionListValid = computed(() => {
    const draft = this.draft();
    if (draft?.type !== 'dropdown') return true;
    const labels = draft.options.map(option => option.label.trim().toLowerCase());
    return (
      labels.length > 0 &&
      labels.length <= this.maximumOptions &&
      labels.every(label => label.length > 0 && label.length <= this.maximumOptionLength) &&
      new Set(labels).size === labels.length
    );
  });

  protected openCreate(): void {
    this.openEditor({ id: null, name: '', type: 'boolean', options: [] });
  }

  protected openEditor(draft: AttributeDraft): void {
    if (this.busy()) return;
    this.error.set(null);
    this.deleteTarget.set(null);
    this.draft.set({ ...draft });
  }

  protected patchDraft(patch: Partial<AttributeDraft>): void {
    this.draft.update(draft => (draft ? { ...draft, ...patch } : null));
  }

  protected changeType(type: RoomAttributeType): void {
    this.patchDraft({ type });
    if (type === 'dropdown' && !this.draft()?.options.length) this.addOption();
  }

  protected addOption(): void {
    const options = this.draft()?.options;
    if (!options || options.length >= this.maximumOptions || this.busy()) return;
    this.patchDraft({ options: [...options, { id: crypto.randomUUID(), label: '' }] });
  }

  protected editOption(id: string, label: string): void {
    const options = this.draft()?.options;
    if (!options || this.busy()) return;
    this.patchDraft({ options: options.map(option => (option.id === id ? { ...option, label } : option)) });
  }

  protected moveOption(id: string, direction: -1 | 1): void {
    const options = this.draft()?.options;
    if (!options || this.busy()) return;
    const index = options.findIndex(option => option.id === id);
    const destination = index + direction;
    if (index < 0 || destination < 0 || destination >= options.length) return;
    const sorted = [...options];
    [sorted[index], sorted[destination]] = [sorted[destination], sorted[index]];
    this.patchDraft({ options: sorted });
  }

  protected usedOptionRooms(id: string): readonly string[] | undefined {
    const definitionId = this.draft()?.id;
    return definitionId === null || definitionId === undefined
      ? undefined
      : this.usedOptions().get(definitionId)?.get(id);
  }

  protected usedOptionTooltip(rooms: readonly string[]): string {
    const warning = this.i18n.translate('resources.roomAttributeOptionInUse');
    return rooms.length ? [warning, rooms.join(', ')].join('\n\n') : warning;
  }

  protected removeOption(id: string): void {
    const options = this.draft()?.options;
    if (!options || this.usedOptionRooms(id) || this.busy()) return;
    this.patchDraft({ options: options.filter(option => option.id !== id) });
  }

  protected confirmDelete(definition: RoomAttributeDefinition): void {
    if (this.busy()) return;
    this.error.set(null);
    this.draft.set(null);
    this.deleteTarget.set(definition);
  }

  protected cancel(): void {
    if (this.busy()) return;
    this.error.set(null);
    this.draft.set(null);
    this.deleteTarget.set(null);
  }

  protected save(): void {
    const draft = this.draft();
    if (!draft || !this.validName() || !this.optionListValid() || this.busy()) return;
    const body = {
      name: draft.name.trim(),
      type: draft.type,
      ...(draft.type === 'dropdown'
        ? { options: draft.options.map(option => ({ ...option, label: option.label.trim() })) }
        : {}),
    };
    const request =
      draft.id === null
        ? this.http.post<RoomAttributeDefinition>(ROOM_ATTRIBUTES_API, body)
        : this.http.put<RoomAttributeDefinition>(`${ROOM_ATTRIBUTES_API}/${draft.id}`, body);

    this.startRequest();
    request.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: saved => {
        this.changed.emit([...this.definitions().filter(definition => definition.id !== saved.id), saved]);
        this.busy.set(false);
        this.cancel();
      },
      error: (error: unknown) => {
        const original = this.definitions().find(definition => definition.id === draft.id);
        const removedOption =
          draft.type === 'dropdown' &&
          original?.options.some(option => !draft.options.some(candidate => candidate.id === option.id));
        this.finishFailure(error, !!removedOption);
      },
    });
  }

  protected remove(): void {
    const definition = this.deleteTarget();
    if (!definition || this.busy()) return;

    this.startRequest();
    this.http
      .delete(`${ROOM_ATTRIBUTES_API}/${definition.id}`)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => {
          this.changed.emit(this.definitions().filter(candidate => candidate.id !== definition.id));
          this.busy.set(false);
          this.cancel();
        },
        error: (error: unknown) => this.finishFailure(error),
      });
  }

  private startRequest(): void {
    this.error.set(null);
    this.busy.set(true);
  }

  private finishFailure(error: unknown, removedOption = false): void {
    const details: unknown = error instanceof HttpErrorResponse && error.status === 409 ? error.error : null;
    const code = details && typeof details === 'object' && 'code' in details ? details.code : null;
    this.error.set(
      code === 'attribute_in_use'
        ? removedOption
          ? 'resources.roomAttributeOptionInUse'
          : 'resources.roomAttributeInUse'
        : code === 'attribute_name_exists'
          ? 'resources.roomAttributeNameExists'
          : 'resources.roomAttributeActionFailed',
    );
    this.busy.set(false);
  }
}
