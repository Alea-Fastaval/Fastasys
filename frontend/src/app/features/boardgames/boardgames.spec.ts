import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { BoardgamesComponent } from './boardgames';

describe('Boardgames access', () => {
  it.each([
    ['boardgame_view', false],
    ['boardgame_edit', false],
    ['boardgame_distribute_edit', true],
  ] as const)('only loads loan details with distribution permission (%s)', (privilege, canDistribute) => {
    TestBed.configureTestingModule({
      imports: [BoardgamesComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(AuthService).currentUser.set({
      id: 2,
      username: 'helper',
      firstName: 'Test',
      lastName: 'Helper',
      email: '',
      roles: [],
      privileges: [privilege],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(BoardgamesComponent);
    fixture.detectChanges();
    http.expectOne('/api/boardgames').flush([{ id: 1, title: 'Test game', isPresent: true }]);
    if (canDistribute) {
      http.expectOne('/api/boardgames/loans').flush([]);
    } else {
      http.expectNone('/api/boardgames/loans');
    }
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(!!element.querySelector('.loans-section')).toBe(canDistribute);
    expect(!!element.querySelector('.action-bar button')).toBe(canDistribute);
    http.verify();
  });
});
