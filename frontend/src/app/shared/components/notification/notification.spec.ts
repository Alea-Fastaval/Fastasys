import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { NzNotificationService } from 'ng-zorro-antd/notification';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { TranslationService } from '../../services/translation.service';
import { NotificationOutlet, Notifications } from './notification';

@Component({
  imports: [NotificationOutlet],
  template: `
    @if (message(); as text) {
      <app-notification variant="warning" [message]="text" duration="2500" [persist]="persist()" />
    }
  `,
})
class Host {
  readonly message = signal<string | null>(null);
  readonly persist = signal(false);
}

describe('Fastasys notifications', () => {
  const vendor = { error: vi.fn(), warning: vi.fn(), info: vi.fn(), success: vi.fn() };

  beforeEach(() => {
    vi.clearAllMocks();
    TestBed.configureTestingModule({
      providers: [
        { provide: NzNotificationService, useValue: vendor },
        { provide: TranslationService, useValue: { translate: (key: string) => key } },
      ],
    });
  });

  it('uses the library duration by default, even for an error', () => {
    TestBed.inject(Notifications).showTranslated('error', 'participants.messages.createFailed');
    const [title, , options] = vendor.error.mock.calls[0];
    expect(title).toContain('role="alert"');
    expect(title).toContain('participants.messages.createFailed');
    expect(options).toMatchObject({ nzPlacement: 'topRight' });
    expect(options).not.toHaveProperty('nzDuration');
  });

  it('keeps content plain text and allows persistent notices to override duration', () => {
    const service = TestBed.inject(Notifications);
    service.show('success', '<example> & another', { duration: 1800 });
    service.show('success', 'Keep this', { duration: 1800, persist: true });
    expect(vendor.success).toHaveBeenNthCalledWith(
      1,
      expect.stringContaining('&lt;example&gt; &amp; another'),
      '',
      expect.objectContaining({ nzDuration: 1800 }),
    );
    expect(vendor.success).toHaveBeenNthCalledWith(
      2,
      expect.stringContaining('role="status"'),
      '',
      expect.objectContaining({ nzDuration: 0 }),
    );
  });

  it('connects template inputs without replaying the same notice when the view updates', () => {
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    expect(vendor.warning).not.toHaveBeenCalled();
    fixture.componentInstance.message.set('First');
    fixture.detectChanges();
    fixture.detectChanges();
    expect(vendor.warning).toHaveBeenCalledTimes(1);
    expect(vendor.warning.mock.calls[0][2]).toMatchObject({ nzDuration: 2500 });
    fixture.componentInstance.persist.set(true);
    fixture.componentInstance.message.set('Next');
    fixture.detectChanges();
    expect(vendor.warning).toHaveBeenCalledTimes(2);
    expect(vendor.warning.mock.calls[1][2]).toMatchObject({ nzDuration: 0 });
  });
});
