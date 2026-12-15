import { Component, OnInit, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { RouterLink } from '@angular/router';
import { NotificationOutlet, Button, Card } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { DeletedSignupSubmissions, UnconfirmedSignupSubmission } from '@shared/types';
import { formatConventionDateTime } from '../../participants/participant-format';

type Message = 'deleted' | 'allDeleted';
type Failure = 'forbidden' | 'loadFailed' | 'deleteFailed' | 'notFound';

// The signups that were sent but never confirmed (agreed 2026-12-07). The previous system kept every sent signup as a file forever;
// here they can be deleted one by one or all at once. Confirmed signups are participants and are found under Deltagere.
@Component({
  selector: 'app-signup-submissions',
  imports: [NotificationOutlet, Button, Card, RouterLink, TranslatePipe],
  templateUrl: './signup-submissions.html',
  styleUrl: './signup-submissions.scss',
})
export class SignupSubmissionsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly translation = inject(TranslationService);
  private readonly url = '/api/management/signup-submissions';

  public readonly submissions = signal<UnconfirmedSignupSubmission[] | null>(null);
  public readonly loading = signal(false);
  public readonly busy = signal(false);
  public readonly error = signal<Failure | null>(null);
  public readonly message = signal<Message | null>(null);
  public readonly deletedCount = signal(0);

  public ngOnInit(): void {
    this.load();
  }

  public load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.http.get<UnconfirmedSignupSubmission[]>(this.url).subscribe({
      next: list => {
        this.submissions.set(list);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.error.set(error.status === 403 ? 'forbidden' : 'loadFailed');
        this.loading.set(false);
      },
    });
  }

  public delete(submission: UnconfirmedSignupSubmission): void {
    if (this.busy() || !confirm(this.translation.translate('signupSubmissions.confirmDelete'))) return;
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.http.delete(`${this.url}/${submission.id}`).subscribe({
      next: () => {
        this.submissions.update(list => (list ?? []).filter(s => s.id !== submission.id));
        this.message.set('deleted');
        this.busy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        // Already gone (deleted or confirmed meanwhile): show the list as it is now
        if (error.status === 404) {
          this.load();
          this.error.set('notFound');
          return;
        }
        this.error.set(error.status === 403 ? 'forbidden' : 'deleteFailed');
      },
    });
  }

  public deleteAll(): void {
    if (this.busy() || !confirm(this.translation.translate('signupSubmissions.confirmDeleteAll'))) return;
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.http.delete<DeletedSignupSubmissions>(this.url).subscribe({
      next: result => {
        this.submissions.set([]);
        this.deletedCount.set(result.deleted);
        this.message.set('allDeleted');
        this.busy.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.error.set(error.status === 403 ? 'forbidden' : 'deleteFailed');
        this.busy.set(false);
      },
    });
  }

  // Danish time, e.g. "2027-02-01 10:00"
  public createdText(submission: UnconfirmedSignupSubmission): string {
    return formatConventionDateTime(submission.createdAt);
  }

  public languageKey(submission: UnconfirmedSignupSubmission): string | null {
    return submission.language === 'da' || submission.language === 'en'
      ? `signupSubmissions.languages.${submission.language}`
      : null;
  }
}
