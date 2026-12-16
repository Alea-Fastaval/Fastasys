import { CdkMenuModule } from '@angular/cdk/menu';
import { ConnectedPosition } from '@angular/cdk/overlay';
import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, signal, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { serializeSearch, toApiSteps } from '@features/participants/participant-list';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { FestivalYearService } from '@shared/services/festival-year.service';
import { AppearanceService } from '@shared/services/appearance.service';
import { ParticipantSearchResult, ParticipantSearchStep } from '@shared/types';
import { Icon } from '../icon/icon';
import { Button } from '../button/button';
import { Divider } from '../divider/divider';
import { Input } from '../input/input';
import { UserAccessPreview } from '@shared/services/user-access-preview.service';

@Component({
  selector: 'app-toolbar',
  imports: [FormsModule, RouterLink, CdkMenuModule, Divider, Icon, Button, Input, TranslatePipe],
  templateUrl: './toolbar.html',
  styleUrl: './toolbar.scss',
})
export class Toolbar {
  readonly accessPreviewPage = input(false);
  readonly page = input<readonly string[]>([]);
  readonly navigationExpanded = input(false);
  readonly mobileNavigation = input(false);
  readonly navigationToggled = output();

  readonly festivalYear = inject(FestivalYearService);
  readonly appearance = inject(AppearanceService);
  readonly trailingMenuPositions: ConnectedPosition[] = [
    { originX: 'end', originY: 'bottom', overlayX: 'end', overlayY: 'top', offsetY: 4 },
    { originX: 'end', originY: 'top', overlayX: 'end', overlayY: 'bottom', offsetY: -4 },
  ];
  readonly authService = inject(AuthService);
  readonly accessPreview = inject(UserAccessPreview);
  readonly translationService = inject(TranslationService);
  readonly searchTerm = signal('');
  readonly canSearchParticipants = computed(
    () =>
      !this.accessPreviewPage() &&
      this.authService.isAuthenticated() &&
      this.authService.hasPrivilege('participant_view', 'participant_edit'),
  );
  readonly languageActionKey = computed(() =>
    this.translationService.currentLang() === 'da' ? 'nav.switchToEnglish' : 'nav.switchToDanish',
  );
  readonly themeActionKey = computed(() =>
    this.appearance.appearance() === 'light' ? 'appearance.switchToDark' : 'appearance.switchToLight',
  );
  readonly account = computed(() => {
    const user = this.authService.currentUser();
    if (!user) return null;

    const names = [user.firstName?.trim(), user.lastName?.trim()].filter((name): name is string => !!name);
    const initials = names.length
      ? names.map(name => Array.from(name)[0]).join('')
      : Array.from(user.username).slice(0, 2).join('');
    return { name: names.join(' ') || user.username, initials: initials.toUpperCase(), email: user.email };
  });
  private readonly router = inject(Router);
  private readonly http = inject(HttpClient);

  constructor() {
    effect(() => {
      if (this.authService.isAuthenticated()) void this.festivalYear.refresh();
    });
    effect(() => {
      if (!this.canSearchParticipants()) this.searchTerm.set('');
    });
  }

  public toggleLanguage(): void {
    this.translationService.setLanguage(this.translationService.currentLang() === 'da' ? 'en' : 'da');
  }

  public toggleAppearance(): void {
    this.appearance.setAppearance(this.appearance.appearance() === 'light' ? 'dark' : 'light');
  }

  public searchParticipants(): void {
    const term = this.searchTerm();
    // The previous system ignores an empty query and the string "0".
    if (!this.canSearchParticipants() || term === '' || term === '0') return;

    const token = this.authService.getToken();
    const canUseResult = () => this.canSearchParticipants() && this.authService.getToken() === token;
    const steps: ParticipantSearchStep[] = [{ quick: term }];
    const showList = (): void => {
      void this.router.navigate(['/participants'], { queryParams: { search: serializeSearch(steps) } });
    };
    this.http
      .post<ParticipantSearchResult>('/api/participants/search', { steps: toApiSteps(steps), columns: [] })
      .subscribe({
        next: result => {
          if (!canUseResult()) return;
          this.searchTerm.set('');
          if (result.directId !== null) {
            void this.router.navigate(['/participants', result.directId]);
          } else {
            showList();
          }
        },
        error: () => {
          if (canUseResult()) showList();
        },
      });
  }

  public logout(): void {
    this.authService.logout();
    void this.router.navigate(['/login']);
  }
}
