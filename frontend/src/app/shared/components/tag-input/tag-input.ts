import { Component, ElementRef, booleanAttribute, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TranslatePipe } from '@shared/pipes';
import { Button } from '../button/button';
import { Input } from '../input/input';

export function splitTags(value: string, separator: string): string[] {
  return value
    .split(separator.trim() || /\r?\n/)
    .map(tag => tag.trim())
    .filter(Boolean);
}

@Component({
  selector: 'app-tag-input',
  imports: [Button, FormsModule, Input, TranslatePipe],
  templateUrl: './tag-input.html',
  styleUrl: './tag-input.scss',
})
export class TagInput {
  readonly inputId = input.required<string>();
  readonly values = input<readonly string[]>([]);
  readonly separator = input('\n');
  readonly maxLength = input<number | null>(null);
  readonly disabled = input(false, { transform: booleanAttribute });
  readonly valuesChange = output<string[]>();

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  protected readonly draft = signal('');
  protected readonly tooLong = signal(false);

  protected enter(event: Event): void {
    if (event instanceof KeyboardEvent && event.isComposing) return;
    event.preventDefault();
    this.commitDraft();
  }

  public commitDraft(): boolean {
    if (this.disabled()) return true;
    const added = splitTags(this.draft(), this.separator()).filter(tag => !this.values().includes(tag));
    if (added.length === 0) {
      this.draft.set('');
      this.tooLong.set(false);
      return true;
    }

    const values = [...this.values(), ...new Set(added)];
    const limit = this.maxLength();
    if (limit !== null && values.join(this.separator()).length > limit) {
      this.tooLong.set(true);
      const section = this.host.nativeElement.closest('details');
      if (section) section.open = true;
      this.focusField();
      return false;
    }

    this.valuesChange.emit(values);
    this.draft.set('');
    this.tooLong.set(false);
    return true;
  }

  protected remove(index: number): void {
    if (this.disabled()) return;
    this.valuesChange.emit(this.values().filter((_, position) => position !== index));
    this.tooLong.set(false);
    this.focusField();
  }

  private focusField(): void {
    this.host.nativeElement.querySelector<HTMLInputElement>('input')?.focus();
  }
}
