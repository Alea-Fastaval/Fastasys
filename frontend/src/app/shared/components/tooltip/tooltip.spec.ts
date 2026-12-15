import { OverlayContainer } from '@angular/cdk/overlay';
import '@angular/compiler';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { Tooltip } from './tooltip';

@Component({
  imports: [Tooltip],
  template: `
    <button id="plain" [appTooltip]="message">Information</button>
    <p id="clipped" tabindex="0" [appTooltip]="message" tooltipOnlyWhenClipped>Short excerpt</p>
  `,
})
class TooltipFixture {
  readonly message = 'Cannot be removed.\n\nB34, <Gym hall>';
}

function setup() {
  const fixture = TestBed.createComponent(TooltipFixture);
  fixture.detectChanges();
  const element: HTMLElement = fixture.nativeElement;
  const container = TestBed.inject(OverlayContainer).getContainerElement();
  return { fixture, element, container };
}

describe('Tooltip', () => {
  it('uses the shared overlay for hover, keeps newlines, and Esc dismisses it', async () => {
    const { fixture, element, container } = setup();
    const button = element.querySelector<HTMLElement>('#plain');
    if (!button) throw new Error('Tooltip trigger is missing');
    button.dispatchEvent(new Event('pointerenter'));
    await vi.waitFor(() =>
      expect(container.querySelector('.fs-tooltip .ant-tooltip-inner')?.textContent?.trim()).toBe(
        'Cannot be removed.\n\nB34, <Gym hall>',
      ),
    );
    expect(container.querySelector('.fs-tooltip gym')).toBeNull();
    expect(button.getAttribute('aria-describedby')).toBeTruthy();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    await vi.waitFor(() => expect(container.querySelector('.fs-tooltip')).toBeNull());
  });

  it('only opens a clipped-text tooltip when its host actually overflows', async () => {
    const { fixture, element, container } = setup();
    const text = element.querySelector<HTMLElement>('#clipped');
    if (!text) throw new Error('Clipped tooltip trigger is missing');
    Object.defineProperties(text, {
      clientHeight: { configurable: true, value: 30 },
      scrollHeight: { configurable: true, value: 30 },
    });
    text.focus();
    fixture.detectChanges();
    expect(container.querySelector('.fs-tooltip')).toBeNull();

    text.blur();
    Object.defineProperty(text, 'scrollHeight', { configurable: true, value: 60 });
    // jsdom does not model input-modality changes; emulate keyboard focus indication.
    const matches = text.matches.bind(text);
    vi.spyOn(text, 'matches').mockImplementation(selector => selector === ':focus-visible' || matches(selector));
    text.focus();
    fixture.detectChanges();
    await vi.waitFor(() => expect(container.querySelector('.fs-tooltip')).not.toBeNull());
    expect(text.getAttribute('aria-describedby')).toBeNull();
    vi.restoreAllMocks();
  });
});
