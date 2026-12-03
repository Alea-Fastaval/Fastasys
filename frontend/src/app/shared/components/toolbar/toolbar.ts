import { Component, computed, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule, MatMenuTrigger } from '@angular/material/menu';
import { AuthService, TranslationService, SupportedLang } from '@shared/services';
import { TranslatePipe } from '@shared/pipes';
// Infosys has the participant search field in its page header
import { ParticipantQuickSearchComponent } from '../../../features/participants/participant-quick-search/participant-quick-search';

@Component({
  selector: 'app-toolbar',
  standalone: true,
  imports: [
    CommonModule,
    RouterLink,
    RouterLinkActive,
    MatToolbarModule,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    TranslatePipe,
    ParticipantQuickSearchComponent,
  ],
  templateUrl: './toolbar.html',
  styleUrl: './toolbar.scss',
})
export class Toolbar {
  readonly authService = inject(AuthService);
  readonly translationService = inject(TranslationService);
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

  private closeTimer: ReturnType<typeof setTimeout> | null = null;

  public isResourcesActive(): boolean {
    return this.router.url.startsWith('/resources');
  }

  public isManagementActive(): boolean {
    const url = this.router.url;
    return url.startsWith('/management') || url.startsWith('/user-management');
  }

  public openMenu(trigger: MatMenuTrigger): void {
    this.cancelClose();
    if (!trigger.menuOpen) {
      trigger.openMenu();
    }
  }

  public closeMenu(trigger: MatMenuTrigger): void {
    this.closeTimer = setTimeout(() => {
      if (trigger.menuOpen) {
        trigger.closeMenu();
      }
    }, 150);
  }

  public cancelClose(): void {
    if (this.closeTimer) {
      clearTimeout(this.closeTimer);
      this.closeTimer = null;
    }
  }

  public setLang(lang: SupportedLang): void {
    void this.translationService.setLanguage(lang);
  }

  public logout(): void {
    this.authService.logout();
    this.router.navigate(['/login']);
  }
}
