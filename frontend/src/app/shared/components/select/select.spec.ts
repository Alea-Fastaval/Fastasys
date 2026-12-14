import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormsModule } from '@angular/forms';
import { describe, expect, it } from 'vitest';
import { Select, SelectChoice, SelectGroup } from './select';
import { selectOptions, selectLabel } from './select.testing';

@Component({
  imports: [FormsModule, Select, SelectChoice, SelectGroup],
  template: `
    <form>
      <label
        >Post
        <app-select
          inputId="post"
          name="post"
          required
          [(ngModel)]="post"
          [disabled]="disabled()"
          ariaDescribedBy="help"
        >
          <app-select-option [value]="null" label="Vælg en post" />
          <app-select-option [value]="0" label="Fælles poster" />
          @if (showAreas()) {
            <app-select-group label="Arrangørområder">
              <app-select-option [value]="17" label="FastaQuest" />
              <app-select-option [value]="18" label="Arkiveret" disabled />
            </app-select-group>
          }
        </app-select>
        <span id="help">Vælg hvem posten tilhører</span>
      </label>
    </form>
  `,
})
class TestForm {
  post: number | null = null;
  readonly disabled = signal(false);
  readonly showAreas = signal(true);
}

@Component({
  imports: [Select, SelectChoice],
  template: `
    <form>
      <label for="meal">Mad</label>
      <app-select inputId="meal" native required [value]="meal" (valueChange)="meal = $event">
        <app-select-option value="" label="Vælg" />
        <app-select-option value="veg" label="Vegetarisk" />
      </app-select>
    </form>
  `,
})
class NativeForm {
  meal = '';
}

describe('app-select', () => {
  it('keeps form registration, group labels, disabled choices, and numeric/null values', async () => {
    const fixture = TestBed.createComponent(TestForm);
    fixture.detectChanges();
    await fixture.whenStable();
    const host = (fixture.nativeElement as HTMLElement).querySelector('app-select');
    const control = host?.querySelector<HTMLInputElement>('#post');
    expect(control?.labels?.length).toBe(1);
    expect(control?.getAttribute('aria-describedby')).toBe('help');
    expect(control?.getAttribute('aria-required')).toBe('true');
    const options = selectOptions(fixture, host);
    expect(options[2]?.groupLabel).toBe('Arrangørområder');
    expect(options.map(o => o.label)).toEqual(['Vælg en post', 'Fælles poster', 'FastaQuest', 'Arkiveret']);
    expect(options[3].disabled).toBe(true);
    selectLabel(fixture, host, 'Fælles poster');
    expect(fixture.componentInstance.post).toBe(0);
    expect(host?.classList.contains('ng-valid')).toBe(true);
    selectLabel(fixture, host, 'FastaQuest');
    expect(fixture.componentInstance.post).toBe(17);
    selectLabel(fixture, host, 'Vælg en post');
    expect(fixture.componentInstance.post).toBeNull();
    expect(host?.classList.contains('ng-invalid')).toBe(true);
    fixture.componentInstance.disabled.set(true);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(host?.querySelector<HTMLInputElement>('#post')?.disabled).toBe(true);
  });

  it('refreshes available options when a projected group is removed and restored', async () => {
    const fixture = TestBed.createComponent(TestForm);
    fixture.detectChanges();
    await fixture.whenStable();
    const host = (fixture.nativeElement as HTMLElement).querySelector('app-select');
    const labels = () => selectOptions(fixture, host).map(option => option.label);
    expect(labels()).toEqual(['Vælg en post', 'Fælles poster', 'FastaQuest', 'Arkiveret']);

    fixture.componentInstance.showAreas.set(false);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(labels()).toEqual(['Vælg en post', 'Fælles poster']);

    fixture.componentInstance.showAreas.set(true);
    fixture.detectChanges();
    await fixture.whenStable();
    expect(labels()).toEqual(['Vælg en post', 'Fælles poster', 'FastaQuest', 'Arkiveret']);
  });

  it('preserves actual HTML required validation for the native fallback', async () => {
    const fixture = TestBed.createComponent(NativeForm);
    fixture.detectChanges();
    await fixture.whenStable();
    const field = (fixture.nativeElement as HTMLElement).querySelector<HTMLSelectElement>('#meal');
    if (!field) throw new Error('Missing native control');
    expect(field.validity.valueMissing).toBe(true);
    field.value = 'veg';
    field.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(fixture.componentInstance.meal).toBe('veg');
    expect(field.validity.valid).toBe(true);
  });
});
