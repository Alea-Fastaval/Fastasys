import { SignupAdminApi, SignupFormRepairResult } from '../signup-admin-api';
import { Checkbox } from '../../../shared/components/checkbox/checkbox';
import { HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Button, Card, Input, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { JsonObject, JsonValue, SignupConfigModule, UpdateSignupConfigValue } from '@shared/types';

export type ConfigKind = 'group' | 'number' | 'text' | 'boolean' | 'empty';

// A setting as the previous system's "Indstillinger" shows it (SignupConfigRender.render_children): a group of settings, a number,
// a text, or (not in the previous system's files, but possible) true/false or nothing
export interface ConfigNode {
  name: string;
  path: string[];
  kind: ConfigKind;
  value: string | number | boolean | null;
  children: ConfigNode[];
}

const kindOf = (value: JsonValue): ConfigKind => {
  if (value === null) return 'empty';
  if (typeof value === 'object') return 'group';
  if (typeof value === 'number') return 'number';
  if (typeof value === 'boolean') return 'boolean';
  return 'text';
};

// The settings in file order; list entries by their index, as the previous system listed them
export function configTree(value: JsonObject | JsonValue[], path: string[] = []): ConfigNode[] {
  return Object.entries(value).map(([name, child]: [string, JsonValue]) => {
    const kind = kindOf(child);
    const childPath = [...path, name];
    return {
      name,
      path: childPath,
      kind,
      value: kind === 'group' ? null : (child as string | number | boolean | null),
      children: kind === 'group' ? configTree(child as JsonObject | JsonValue[], childPath) : [],
    };
  });
}

/**
 * The previous system's "Indstillinger for tilmeldingssider" (Tilmelding → Indstillinger, signup_admin_controller signupConfig):
 * the values of a config module, one at a time. Keys can't be added or removed. Numbers stay numbers (the previous system saved them
 * as text) and list entries can be changed too (the previous system's save of them always failed); both fixed 2026-12-05.
 */
@Component({
  selector: 'app-signup-config',
  imports: [Checkbox, Select, SelectChoice, Button, Card, FormsModule, Input, NgTemplateOutlet, TranslatePipe],
  templateUrl: './signup-config.html',
  styleUrl: './signup-config.scss',
})
export class SignupConfigComponent implements OnInit {
  private readonly api = inject(SignupAdminApi);
  private readonly translation = inject(TranslationService);

  public readonly modules = signal<SignupConfigModule[]>([]);
  public readonly moduleKey = signal<string | null>(null);
  public readonly module = computed(() => this.modules().find(module => module.key === this.moduleKey()) ?? null);
  public readonly tree = computed(() => {
    const module = this.module();
    return module ? configTree(module.definition) : [];
  });
  // Unsaved values by module and path
  public readonly drafts = signal<Record<string, string>>({});
  public readonly errors = signal<Record<string, string>>({});
  public readonly loading = signal(false);
  public readonly busy = signal(false);
  public readonly loadError = signal<'loadFailed' | 'forbidden' | null>(null);
  public readonly repairOpen = signal(false);
  public readonly repairResult = signal<SignupFormRepairResult | null>(null);
  public readonly repairError = signal<string | null>(null);
  public readonly canRepair = computed(
    () => !this.busy() && !this.loading() && !this.loadError() && !Object.keys(this.drafts()).length,
  );

  public ngOnInit(): void {
    this.load();
  }

  public load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.api.configs().subscribe({
      next: modules => {
        this.modules.set(modules);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.loadError.set(error.status === 403 ? 'forbidden' : 'loadFailed');
        this.loading.set(false);
      },
    });
  }

  public repair(): void {
    if (!this.repairOpen() || !this.canRepair()) return;
    this.busy.set(true);
    this.repairError.set(null);
    this.repairResult.set(null);
    this.api.repairForm().subscribe({
      next: result => {
        this.repairOpen.set(false);
        this.repairResult.set(result);
        this.busy.set(false);
        this.moduleKey.set(this.moduleKey() ?? 'main');
        this.load();
      },
      error: (error: HttpErrorResponse) => {
        this.repairError.set(
          error.status === 400 && typeof error.error?.message === 'string'
            ? (error.error.message as string)
            : this.translation.translate(error.status === 403 ? 'signupConfig.forbidden' : 'signupConfig.loadFailed'),
        );
        this.busy.set(false);
      },
    });
  }

  public fieldId(node: ConfigNode): string {
    return `signup-config-${this.moduleKey()}-${node.path.join('-')}`;
  }

  public isLanguage(name: string): boolean {
    return name === 'en' || name === 'da';
  }

  public shownValue(node: ConfigNode): string {
    return this.drafts()[this.draftKey(node)] ?? String(node.value ?? '');
  }

  public isChanged(node: ConfigNode): boolean {
    return this.draftKey(node) in this.drafts();
  }

  public error(node: ConfigNode): string | null {
    return this.errors()[this.draftKey(node)] ?? null;
  }

  // A text area grows with its text, as in the previous system
  public rows(node: ConfigNode): number {
    return Math.max(1, this.shownValue(node).split('\n').length);
  }

  public change(node: ConfigNode, event: Event): void {
    const value = (event.target as HTMLInputElement | HTMLTextAreaElement).value;
    const key = this.draftKey(node);
    this.drafts.update(drafts => (value === String(node.value) ? without(drafts, key) : { ...drafts, [key]: value }));
    this.errors.update(errors => without(errors, key));
  }

  // Enter saves a number, Ctrl+Enter and Ctrl+S a text, and Esc undoes the change (the previous system: render_children)
  public keydown(event: KeyboardEvent, node: ConfigNode): void {
    const ctrl = event.ctrlKey || event.metaKey;
    if ((event.key === 'Enter' && (ctrl || node.kind === 'number')) || (event.key === 's' && ctrl)) {
      event.preventDefault();
      this.updateValue(node);
    } else if (event.key === 'Escape') {
      const key = this.draftKey(node);
      this.drafts.update(drafts => without(drafts, key));
      this.errors.update(errors => without(errors, key));
      (event.target as HTMLElement).blur();
    }
  }

  // "Gem" for a number or a text
  public updateValue(node: ConfigNode): void {
    const draft = this.drafts()[this.draftKey(node)];
    if (draft === undefined) return;
    if (node.kind === 'number') {
      const number = Number(draft);
      if (draft.trim() === '' || !Number.isFinite(number)) {
        this.errors.update(errors => ({
          ...errors,
          [this.draftKey(node)]: this.translation.translate('signupConfig.notANumber'),
        }));
        return;
      }
      this.send(node, number);
    } else {
      this.send(node, draft);
    }
  }

  // A tick saves at once
  public updateBoolean(node: ConfigNode, value: boolean): void {
    this.send(node, value);
  }

  private send(node: ConfigNode, value: string | number | boolean): void {
    const module = this.module();
    if (!module || this.busy()) return;
    const key = this.draftKey(node);
    const values: UpdateSignupConfigValue = { path: node.path, value };
    this.busy.set(true);
    this.api.updateConfig(module.key, values).subscribe({
      next: saved => {
        this.modules.update(modules => modules.map(entry => (entry.key === saved.key ? saved : entry)));
        this.drafts.update(drafts => without(drafts, key));
        this.errors.update(errors => without(errors, key));
        this.busy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        const message =
          error.status === 400 && typeof error.error?.message === 'string'
            ? this.translation.translate('signupConfig.refused', { message: error.error.message as string })
            : this.translation.translate(error.status === 403 ? 'signupConfig.forbidden' : 'signupConfig.loadFailed');
        this.errors.update(errors => ({ ...errors, [key]: message }));
        this.busy.set(false);
      },
    });
  }

  private draftKey(node: ConfigNode): string {
    return `${this.moduleKey()}|${node.path.join('::')}`;
  }
}

const without = (record: Record<string, string>, key: string): Record<string, string> =>
  Object.fromEntries(Object.entries(record).filter(([entry]) => entry !== key));
