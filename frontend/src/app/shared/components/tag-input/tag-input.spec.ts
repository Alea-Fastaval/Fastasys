import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { describe, expect, it } from 'vitest';
import { TagInput, splitTags } from './tag-input';

@Component({
  imports: [TagInput],
  template: `
    <label for="tag-test">Authors</label>
    <app-tag-input inputId="tag-test" separator="; " [maxLength]="18" [(values)]="authors" />
  `,
})
class Host {
  readonly authors = signal<string[]>(['Mads']);
}

describe('TagInput', () => {
  it('reads legacy lines and keeps commas inside names intact', () => {
    expect(splitTags('Røg\r\n\n Mørke ', '\n')).toEqual(['Røg', 'Mørke']);
    expect(splitTags('Jensen, Mads; Anne', '; ')).toEqual(['Jensen, Mads', 'Anne']);
  });

  it('adds on Enter, refuses overlong text, and removes with the close button', async () => {
    await TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    const fixture = TestBed.createComponent(Host);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController)
      .match('/assets/i18n/en.json')
      .forEach(req => req.flush({ tagInput: { remove: 'Remove {{tag}}' } }));
    await fixture.whenStable();
    const field = fixture.nativeElement.querySelector('input') as HTMLInputElement;
    const enter = (value: string) => {
      field.value = value;
      field.dispatchEvent(new Event('input'));
      field.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }));
      fixture.detectChanges();
    };

    enter('Anne');
    expect(fixture.componentInstance.authors()).toEqual(['Mads', 'Anne']);
    enter('A very long author');
    expect(fixture.componentInstance.authors()).toEqual(['Mads', 'Anne']);
    expect(field.getAttribute('aria-invalid')).toBe('true');

    const remove = fixture.nativeElement.querySelector('button[aria-label="Remove Anne"]') as HTMLButtonElement;
    remove.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.authors()).toEqual(['Mads']);
    expect(document.activeElement).toBe(field);
  });
});
