import { Input } from '../../../shared/components/input/input';
import { ButtonControl } from '../../../shared/components/button/button-control';
import {
  AfterViewInit,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  ViewChild,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { CanActivateFn, Router } from '@angular/router';
import { WearHandoutDecisionDto, WearHandoutReview } from '@shared/types';
import { Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService } from '@shared/services';

export const wearHandoutAccessGuard: CanActivateFn = () =>
  inject(AuthService).hasPrivilege('wear_distribute_edit') || inject(Router).createUrlTree(['/']);

const ERROR_KEYS: Record<string, string> = {
  noInput: 'noId',
  notFound: 'notFound',
  noShow: 'noShow',
  annulled: 'annulled',
  notCheckedIn: 'notCheckedIn',
  noWear: 'noWear',
  alreadyReceived: 'alreadyReceived',
  notReceived: 'notReceived',
  reviewChanged: 'reviewChanged',
};

const API = '/api/wear-handout';

@Component({
  selector: 'app-wear-handout',
  imports: [Input, ButtonControl, Button, FormsModule, Card, TranslatePipe],
  templateUrl: './wear-handout.html',
  styleUrl: './wear-handout.scss',
})
export class WearHandoutComponent implements AfterViewInit {
  private readonly http = inject(HttpClient);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  @ViewChild('userIdInput') private readonly userIdInput?: ElementRef<HTMLInputElement>;
  @ViewChild('reviewHeading') private readonly reviewHeading?: ElementRef<HTMLHeadingElement>;
  @ViewChild('confirmation') private readonly confirmation?: ElementRef<HTMLDialogElement>;

  public userId = '';
  public readonly busy = signal(false);
  public readonly review = signal<WearHandoutReview | null>(null);
  public readonly last = signal<{ participant: WearHandoutReview; undone: boolean } | null>(null);
  public readonly error = signal<{ key: string; id: string } | null>(null);
  public readonly intent = signal<'confirm' | 'undo' | null>(null);
  public readonly hasIssuedItems = computed(() => this.review()?.items.some(line => line.isReceived) ?? false);
  public readonly totalItems = computed(() => this.review()?.items.reduce((sum, line) => sum + line.amount, 0) ?? 0);

  public ngAfterViewInit(): void {
    this.focusScanner();
  }

  public scanChanged(value: string): void {
    this.userId = value;
    this.review.set(null);
    this.error.set(null);
  }

  public lookup(): void {
    if (this.busy() || this.intent()) return;
    this.review.set(null);
    this.error.set(null);
    const input = this.userId.trim();
    if (!input) {
      this.error.set({ key: 'noInput', id: '' });
      this.focusScanner();
      return;
    }

    this.busy.set(true);
    this.http
      .post<WearHandoutReview>(API + '/review', { input })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: review => {
          this.busy.set(false);
          this.review.set(review);
          afterNextRender(() => this.reviewHeading?.nativeElement.focus(), { injector: this.injector });
        },
        error: (error: HttpErrorResponse) => this.failed(error),
      });
  }

  public openConfirmation(intent: 'confirm' | 'undo'): void {
    if (this.busy() || this.intent()) return;
    if (intent === 'confirm' && (!this.review() || this.hasIssuedItems())) return;
    if (intent === 'undo' && this.last()?.undone !== false) return;
    this.intent.set(intent);
    this.confirmation?.nativeElement.showModal();
  }

  public closeConfirmation(event?: Event): void {
    event?.preventDefault();
    if (this.busy()) return;
    // The browser restores focus to the button that opened the dialog.
    this.confirmation?.nativeElement.close();
    this.intent.set(null);
  }

  public decide(): void {
    if (this.busy()) return;
    const intent = this.intent();
    const reviewed = intent === 'confirm' ? this.review() : this.last()?.participant;
    if (!intent || !reviewed || (intent === 'confirm' && this.hasIssuedItems())) return;
    const body: WearHandoutDecisionDto = { participantId: reviewed.participantId, revision: reviewed.revision };

    this.busy.set(true);
    this.error.set(null);
    const suffix = intent === 'confirm' ? '/confirm' : '/confirm/undo';
    this.http
      .post<WearHandoutReview>(API + suffix, body)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: participant => {
          this.busy.set(false);
          this.closeConfirmation();
          this.last.set({ participant, undone: intent === 'undo' });
          this.review.set(null);
          this.userId = '';
          this.focusScanner();
        },
        error: (error: HttpErrorResponse) => {
          this.busy.set(false);
          this.closeConfirmation();
          this.review.set(null);
          // The action may have succeeded despite a lost response. Never replay a decision from the old view.
          this.failed(error, 'confirmationUnknown');
          if (intent === 'undo') this.last.set(null);
        },
      });
  }

  private failed(error: HttpErrorResponse, fallback = 'unknown'): void {
    this.busy.set(false);
    const key = error.status === 403 ? 'forbidden' : (ERROR_KEYS[error.error?.reason] ?? fallback);
    this.error.set({ key, id: String(error.error?.participantId ?? '') });
    this.focusScanner();
  }

  private focusScanner(): void {
    this.userIdInput?.nativeElement.focus();
    this.userIdInput?.nativeElement.select();
  }
}
