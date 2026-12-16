import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { describe, expect, it } from 'vitest';
import { of } from 'rxjs';
import { AuthService } from '@shared/services';
import { UserAccessPreview } from '@shared/services/user-access-preview.service';
import type { AuthUser } from '@shared/types';
import { previewLinkStatus, UserAccessPreviewPage } from './access-preview';

const admin: AuthUser = {
  id: 8,
  username: 'admin',
  email: 'admin@example.test',
  firstName: 'Test',
  lastName: 'Admin',
  roles: ['Admin'],
  privileges: [],
};

const organizer = {
  username: 'organizer',
  isActive: true,
  roles: [
    {
      id: 1,
      name: 'FastaQuest Arrangør',
      description: '',
      privileges: [{ id: 1, name: 'Budget', key: 'budget_area_view' }],
    },
  ],
};

describe('User access preview', () => {
  it('distinguishes effective role grants from administrator-only links and disabled accounts', () => {
    const budget = { label: 'budget', path: '/economy/budget', privileges: ['budget_area_edit', 'budget_area_view'] };
    expect(previewLinkStatus(organizer, budget)).toBe('available');
    expect(previewLinkStatus(organizer, { ...budget, adminOnly: true })).toBe('unavailable');
    expect(previewLinkStatus({ ...organizer, isActive: false }, budget)).toBe('unavailable');
    expect(previewLinkStatus(organizer, { label: 'future' })).toBe('unimplemented');
  });

  it('loads the target via an admin-only read and clears the banner on exit without changing who is signed in', () => {
    const currentUser = signal<AuthUser | null>(admin);
    TestBed.configureTestingModule({
      imports: [UserAccessPreviewPage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser } },
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ id: 17 })) } },
      ],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(UserAccessPreviewPage);
    http.expectOne('/assets/i18n/en.json').flush({});
    const request = http.expectOne('/api/users/17/access-preview');
    expect(request.request.method).toBe('GET');
    request.flush(organizer);
    const preview = TestBed.inject(UserAccessPreview);
    expect(preview.activeUsername()).toBe('organizer');
    expect(fixture.componentInstance.canOpenBudget()).toBe(true);
    expect(currentUser()).toBe(admin);
    fixture.destroy();
    expect(preview.activeUsername()).toBeNull();
    http.verify();
  });

  it('does not request the target or show a preview for a non-admin', () => {
    TestBed.configureTestingModule({
      imports: [UserAccessPreviewPage],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { currentUser: signal({ ...admin, roles: [] }) } },
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ id: 17 })) } },
      ],
    });
    const fixture = TestBed.createComponent(UserAccessPreviewPage);
    const http = TestBed.inject(HttpTestingController);
    http.expectOne('/assets/i18n/en.json').flush({});
    http.expectNone('/api/users/17/access-preview');
    expect(fixture.componentInstance.account()).toBeNull();
    expect(TestBed.inject(UserAccessPreview).activeUsername()).toBeNull();
    http.verify();
  });
});
