import { ComponentFixture, TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { Badge } from './badge';

describe('Badge Component', () => {
  let component: Badge;
  let fixture: ComponentFixture<Badge>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [Badge],
    }).compileComponents();

    fixture = TestBed.createComponent(Badge);
    component = fixture.componentInstance;
  });

  it('should create the badge component', () => {
    fixture.detectChanges();
    expect(component).toBeTruthy();
  });

  it('should default to neutral variant', () => {
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    const badgeElement = compiled.querySelector('.atom-badge');
    expect(badgeElement?.classList.contains('neutral')).toBe(true);
  });

  it('should update variant class when set', () => {
    fixture.componentRef.setInput('variant', 'primary');
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const badgeElement = compiled.querySelector('.atom-badge');
    expect(badgeElement?.classList.contains('primary')).toBe(true);
  });
});
