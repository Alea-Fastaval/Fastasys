import { Component, booleanAttribute, input, output } from '@angular/core';

// Controlled Boolean switch: the native button supplies keyboard activation and focus;
// role/aria-checked communicates the state without changing the accessible label.
@Component({
  selector: 'app-switch',
  template: `
    <button
      type="button"
      role="switch"
      [attr.aria-checked]="checked()"
      [disabled]="disabled()"
      (click)="checkedChange.emit(!checked())"
    >
      <span class="switch-label"><ng-content /></span>
      <span class="track" aria-hidden="true"><span class="thumb"></span></span>
    </button>
  `,
  styles: `
    :host {
      display: inline-flex;
      max-inline-size: 100%;
    }
    button {
      display: inline-flex;
      align-items: center;
      gap: var(--fs-space-2);
      min-block-size: 44px;
      padding: 0;
      border: 0;
      border-radius: var(--fs-radius);
      background: transparent;
      color: inherit;
      font: inherit;
      cursor: pointer;
      text-align: start;
    }
    button:focus-visible {
      outline: 2px solid var(--fs-focus);
      outline-offset: 3px;
    }
    button:disabled {
      cursor: not-allowed;
      color: var(--fs-muted);
    }
    .switch-label {
      overflow-wrap: anywhere;
    }
    .track {
      flex: 0 0 auto;
      display: flex;
      align-items: center;
      inline-size: 42px;
      block-size: 24px;
      padding: 3px;
      border: 1px solid var(--fs-control-border);
      border-radius: 999px;
      background: var(--fs-surface);
    }
    .thumb {
      display: block;
      inline-size: 16px;
      block-size: 16px;
      border-radius: 50%;
      background: var(--fs-muted);
    }
    button[aria-checked='true'] .track {
      justify-content: flex-end;
      background: var(--fs-primary);
      border-color: var(--fs-primary);
    }
    button[aria-checked='true'] .thumb {
      background: var(--fs-on-primary);
    }
    button:disabled .track {
      opacity: 0.6;
    }
  `,
})
export class Switch {
  readonly checked = input(false, { transform: booleanAttribute });
  readonly disabled = input(false, { transform: booleanAttribute });
  readonly checkedChange = output<boolean>();
}
