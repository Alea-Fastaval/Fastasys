import {
  ChangeDetectionStrategy,
  Component,
  Injectable,
  Input,
  OnChanges,
  booleanAttribute,
  inject,
  numberAttribute,
} from '@angular/core';
import { NzNotificationService } from 'ng-zorro-antd/notification';
import { TranslationService } from '../../services/translation.service';

export type NotificationVariant = 'info' | 'success' | 'warning' | 'error';

export interface NotificationOptions {
  duration?: number;
  persist?: boolean;
}

// NG ZORRO renders string titles as HTML. Notifications treat all text as plain text.
function escapeHtml(text: string): string {
  return text.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;');
}

@Injectable({ providedIn: 'root' })
export class Notifications {
  private readonly service = inject(NzNotificationService);
  private readonly translation = inject(TranslationService);

  public show(variant: NotificationVariant, message: string, options: NotificationOptions = {}): void {
    if (!message.trim()) return;
    const urgency = variant === 'error' ? 'alert' : 'status';
    const type = escapeHtml(this.translation.translate('notification.kind.' + variant));
    const title =
      `<span role="${urgency}" aria-atomic="true">` +
      `<span class="fastasys-notification-kind">${type}: </span>${escapeHtml(message)}</span>`;
    const duration = options.persist ? 0 : options.duration;
    this.service[variant](title, '', {
      nzPlacement: 'topRight',
      ...(duration !== undefined && Number.isFinite(duration) && duration >= 0 ? { nzDuration: duration } : {}),
      nzClass: `fastasys-notification fastasys-notification--${variant}`,
    });
  }

  public showTranslated(
    variant: NotificationVariant,
    key: string,
    params?: Record<string, string>,
    options?: NotificationOptions,
  ): void {
    this.show(variant, this.translation.translate(key, params), options);
  }

  public error(text: string): void {
    this.show('error', text);
  }

  public success(text: string): void {
    this.show('success', text);
  }
}

// For message state already bound in a template. Prefer calling the service for repeatable actions.
@Component({
  selector: 'app-notification',
  template: '',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { style: 'display: none' },
})
export class NotificationOutlet implements OnChanges {
  @Input() public variant: NotificationVariant = 'info';
  @Input({ required: true }) public message = '';
  @Input({ transform: numberAttribute }) public duration?: number;
  @Input({ transform: booleanAttribute }) public persist = false;

  private readonly notifications = inject(Notifications);

  public ngOnChanges(): void {
    this.notifications.show(this.variant, this.message, { duration: this.duration, persist: this.persist });
  }
}
