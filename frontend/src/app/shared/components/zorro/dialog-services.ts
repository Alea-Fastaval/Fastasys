import { Injectable, Type, inject } from '@angular/core';
import { da_DK, en_GB, NZ_DATE_LOCALE, NZ_I18N, NzI18nService } from 'ng-zorro-antd/i18n';
import { NZ_MODAL_DATA, NzModalRef, NzModalService } from 'ng-zorro-antd/modal';
import { NzNotificationService } from 'ng-zorro-antd/notification';
import { TranslationService } from '../../services/translation.service';

interface DialogOptions<C, D> {
  content: Type<C>;
  title: string;
  data?: D;
  canClose?: (component: C) => boolean;
}

@Injectable()
export class Dialogs {
  private readonly modal = inject(NzModalService);

  public open<C, D, R>(options: DialogOptions<C, D>) {
    const ref = this.modal.create<C, D, R>({
      nzContent: options.content,
      nzTitle: options.title,
      nzData: options.data,
      nzFooter: null,
      nzOnCancel: component => (options.canClose?.(component) === false ? false : undefined),
    });
    return { afterClose: ref.afterClose };
  }
}

export const dialogProviders = [NzModalService, Dialogs];

export function injectDialogData<T>(): T {
  return inject<T>(NZ_MODAL_DATA);
}

export function injectDialogClose<T>(): (value?: T) => void {
  const ref = inject(NzModalRef<unknown, T>);
  return value => ref.close(value);
}

@Injectable({ providedIn: 'root' })
export class Notifications {
  private readonly service = inject(NzNotificationService);

  public error(text: string): void {
    this.service.error(text, '');
  }

  public success(text: string): void {
    this.service.success(text, '');
  }
}

@Injectable({ providedIn: 'root' })
export class ComponentLocale {
  private readonly service = inject(NzI18nService);

  public setLanguage(language: string): void {
    this.service.setLocale(language === 'da' ? da_DK : en_GB);
  }
}

// A long-lived dish-editing dialog uses the language selected when it opens.
export const dialogLocaleProviders = [
  NzI18nService,
  {
    provide: NZ_DATE_LOCALE,
    useFactory: () => (inject(TranslationService).currentLang() === 'da' ? 'da-DK' : 'en-GB'),
  },
  { provide: NZ_I18N, useFactory: () => (inject(TranslationService).currentLang() === 'da' ? da_DK : en_GB) },
];
