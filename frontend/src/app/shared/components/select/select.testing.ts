import { type ComponentFixture } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { NzSelectComponent } from 'ng-zorro-antd/select';

function control(fixture: ComponentFixture<unknown>, host: Element | null): NzSelectComponent {
  const selector = fixture.debugElement
    .queryAll(By.directive(NzSelectComponent))
    .find(item => (item.nativeElement as Element).parentElement === host);
  if (!selector) throw new Error('Missing app-select trigger');
  return selector.injector.get(NzSelectComponent);
}

/**
 * Read the options passed to NG-ZORRO and use the same event path as a click.
 * jsdom doesn't implement the viewport measurement needed by the virtualized overlay.
 */
export function selectOptions(fixture: ComponentFixture<unknown>, host: Element | null) {
  return control(fixture, host).nzOptions;
}

export function selectLabel(fixture: ComponentFixture<unknown>, host: Element | null, label: string): void {
  const selector = control(fixture, host);
  const option = selector.nzOptions.find(choice => choice.label === label);
  if (!option || option.disabled) throw new Error('Missing enabled app-select option: ' + label);
  selector.onItemClick(option.value);
  fixture.detectChanges();
}
