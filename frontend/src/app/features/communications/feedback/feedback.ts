import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Button, Card, Checkbox, Input } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { FeedbackCategory, feedbackCategories, FeedbackService } from './feedback.service';

@Component({
  selector: 'app-feedback',
  imports: [FormsModule, Button, Card, Checkbox, Input, TranslatePipe],
  templateUrl: './feedback.html',
  styleUrl: './feedback.scss',
})
export class FeedbackComponent {
  private readonly service = inject(FeedbackService);
  readonly categories = feedbackCategories;
  readonly name = signal('');
  readonly message = signal('');
  readonly selected = signal<FeedbackCategory[]>([]);
  readonly sending = signal(false);
  readonly sent = signal(false);
  readonly error = signal<'unavailable' | 'rateLimited' | null>(null);
  readonly valid = computed(
    () => this.name().trim().length <= 120 && this.message().trim().length > 0 && this.message().length <= 5000,
  );

  public toggle(category: FeedbackCategory, checked: boolean): void {
    this.selected.update(current =>
      checked ? [...new Set([...current, category])] : current.filter(value => value !== category),
    );
  }

  public send(): void {
    if (!this.valid() || this.sending()) return;
    this.sending.set(true);
    this.sent.set(false);
    this.error.set(null);
    this.service
      .send({ name: this.name().trim() || null, message: this.message().trim(), categories: this.selected() })
      .subscribe({
        next: () => {
          this.name.set('');
          this.message.set('');
          this.selected.set([]);
          this.sending.set(false);
          this.sent.set(true);
        },
        error: error => {
          this.sending.set(false);
          this.error.set(error.status === 429 ? 'rateLimited' : 'unavailable');
        },
      });
  }
}
