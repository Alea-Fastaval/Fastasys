import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router, UrlTree, type ActivatedRouteSnapshot, type RouterStateSnapshot } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { AuthService } from '@shared/services';
import { WearOverviewComponent, wearWorkspaceGuard } from './wear-overview';

describe('Wear workspace', () => {
  const render = async (privileges: string[]) => {
    await TestBed.configureTestingModule({
      imports: [WearOverviewComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    TestBed.inject(AuthService).currentUser.set({
      id: 1,
      username: 'wear',
      email: '',
      firstName: '',
      lastName: '',
      roles: [],
      privileges,
    });
    const fixture = TestBed.createComponent(WearOverviewComponent);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    http.match(req => /\/assets\/i18n\/(da|en)\.json$/.test(req.url)).forEach(request => request.flush({}));
    if (privileges.includes('wear_view') || privileges.includes('wear_edit')) {
      http.expectOne('/api/wear-types').flush([{ id: 8, nameDanish: 'T-shirt', descriptionDanish: '', position: 1 }]);
    }
    fixture.detectChanges();
    http.verify();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  };

  const links = (element: HTMLElement) =>
    [...element.querySelectorAll('.wear-links a')].map(a => a.getAttribute('href'));

  it('opens the actual catalogue with its row actions and keeps existing order destinations in one tab', async () => {
    const { fixture, element } = await render(['wear_edit', 'wear_list_view', 'wear_distribute_edit']);
    expect(element.querySelector('.wear-table tbody')?.textContent).toContain('T-shirt');
    expect(element.querySelector('.create-wear button')).not.toBeNull();
    expect(element.querySelector('.edit-wear button')).not.toBeNull();
    expect(element.querySelector('.delete-wear button')).not.toBeNull();
    expect(element.querySelector('a[href="/wear/handout"]')).not.toBeNull();
    expect(links(element)).toEqual([]);

    element.querySelector<HTMLButtonElement>('.orders-tab button')?.click();
    fixture.detectChanges();
    expect(element.querySelector('.wear-table')).toBeNull();
    expect(links(element)).toEqual(['/wear/breakdown', '/wear/orders', '/wear/orders/unfilled']);
  });

  it('shows catalogue read-only for a viewer, and skips it when only order-list access is granted', async () => {
    const { fixture, element } = await render(['wear_view']);
    expect(element.querySelector('.view-wear button')).not.toBeNull();
    expect(element.querySelector('.create-wear, .edit-wear, .delete-wear')).toBeNull();
    expect(element.querySelector('a[href="/wear/handout"]')).toBeNull();
    element.querySelector<HTMLButtonElement>('.orders-tab button')?.click();
    fixture.detectChanges();
    expect(links(element)).toEqual(['/wear/breakdown']);
  });

  it('opens the orders tab directly if the user may only list orders', async () => {
    const { element } = await render(['wear_list_view']);
    expect(element.querySelector('.catalog-tab')).toBeNull();
    expect(links(element)).toEqual(['/wear/orders', '/wear/orders/unfilled']);
  });

  it('sends a handout-only volunteer straight to the scanner', async () => {
    await render(['wear_distribute_edit']);
    const destination = TestBed.runInInjectionContext(() =>
      wearWorkspaceGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
    expect(destination).toBeInstanceOf(UrlTree);
    if (destination instanceof UrlTree) expect(TestBed.inject(Router).serializeUrl(destination)).toBe('/wear/handout');
  });

  it('blocks the workspace for a user with unrelated permissions', async () => {
    const { element } = await render(['entrance_view']);
    expect(links(element)).toEqual([]);
    const destination = TestBed.runInInjectionContext(() =>
      wearWorkspaceGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
    expect(destination).toBeInstanceOf(UrlTree);
    if (destination instanceof UrlTree) expect(TestBed.inject(Router).serializeUrl(destination)).toBe('/');
  });
});
