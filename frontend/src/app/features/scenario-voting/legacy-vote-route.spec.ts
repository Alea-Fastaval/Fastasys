import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { TranslationService } from '@shared/services';
import { describe, expect, it } from 'vitest';
import { routes } from '../../app.routes';
import { ScenarioBallotComponent } from './scenario-voting';

describe('Legacy participant award vote links', () => {
  it.each(['/vote', '/vote/done', '/vote/OLD-CODE?code=OLD-CODE'])(
    'opens the public Fastasys ballot from %s without forwarding a token or claiming a vote',
    async url => {
      TestBed.configureTestingModule({
        providers: [
          provideRouter(routes),
          provideHttpClient(),
          provideHttpClientTesting(),
          {
            provide: TranslationService,
            useValue: { currentLang: signal('en'), translations: signal({}), translate: (key: string) => key },
          },
        ],
      });
      const harness = await RouterTestingHarness.create();
      await harness.navigateByUrl(url, ScenarioBallotComponent);
      expect(TestBed.inject(Router).url).toBe('/vote');
      expect(harness.routeNativeElement?.querySelector('#scenario-vote-code')).not.toBeNull();
      expect(harness.routeNativeElement?.querySelector('[role=status]')).toBeNull();
      TestBed.inject(HttpTestingController).verify();
    },
  );
});
