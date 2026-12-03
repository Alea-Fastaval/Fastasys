import {
  AfterViewInit,
  Component,
  DestroyRef,
  ElementRef,
  QueryList,
  ViewChild,
  ViewChildren,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink, RouterLinkActive } from '@angular/router';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatButtonModule } from '@angular/material/button';
import { MatDividerModule } from '@angular/material/divider';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule, MatMenuTrigger } from '@angular/material/menu';
import { AuthService, TranslationService, SupportedLang } from '@shared/services';
import { TranslatePipe } from '@shared/pipes';
import { ParticipantSearchResult, ParticipantSearchStep } from '@shared/types';
import { serializeSearch, toApiSteps } from '@features/participants/participant-list';

interface NavigationLink {
  path: string;
  label: string;
  icon: string;
  privilege?: string;
}

interface NavigationGroup {
  label: string;
  icon: string;
  activePaths: string[];
  links: NavigationLink[];
}

@Component({
  selector: 'app-toolbar',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    RouterLinkActive,
    MatToolbarModule,
    MatButtonModule,
    MatDividerModule,
    MatIconModule,
    MatMenuModule,
    TranslatePipe,
  ],
  templateUrl: './toolbar.html',
  styleUrl: './toolbar.scss',
})
export class Toolbar implements AfterViewInit {
  readonly authService = inject(AuthService);
  readonly translationService = inject(TranslationService);
  readonly compact = signal(false);
  readonly searchTerm = signal('');
  readonly canSearchParticipants = computed(
    () => this.authService.isAuthenticated() && this.authService.hasPrivilege('participant_view', 'participant_edit'),
  );
  readonly languages: { code: SupportedLang; label: string; flag: string }[] = [
    { code: 'en', label: 'nav.english', flag: '/assets/img/flag_en.svg' },
    { code: 'da', label: 'nav.danish', flag: '/assets/img/flag_dk.svg' },
  ];
  readonly navigation: (NavigationLink | NavigationGroup)[] = [
    { path: '/participants', label: 'nav.participants', icon: 'people' },
    { path: '/activities', label: 'nav.activities', icon: 'casino' },
    { path: '/hero-force', label: 'nav.heroForce', icon: 'calendar_today' },
    { path: '/shop', label: 'nav.shop', icon: 'shopping_cart' },
    {
      label: 'nav.resources',
      icon: 'inventory_2',
      activePaths: ['/resources'],
      links: [
        { path: '/resources/food', label: 'nav.food', icon: 'restaurant' },
        { path: '/resources/wear', label: 'nav.wear', icon: 'checkroom' },
        { path: '/resources/rooms', label: 'nav.rooms', icon: 'meeting_room' },
      ],
    },
    { path: '/boardgames', label: 'nav.boardgames', icon: 'sports_esports' },
    { path: '/communications', label: 'nav.communications', icon: 'chat' },
    {
      label: 'nav.management',
      icon: 'manage_accounts',
      activePaths: ['/management', '/user-management'],
      links: [
        { path: '/user-management/users', label: 'nav.users', icon: 'people' },
        {
          path: '/management/activity-settings',
          label: 'activitySettings.title',
          icon: 'tune',
          privilege: 'activity_edit',
        },
        { path: '/user-management/roles', label: 'nav.roles', icon: 'security' },
      ],
    },
  ];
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
  private readonly destroyRef = inject(DestroyRef);
  @ViewChild('toolbar', { read: ElementRef }) private readonly toolbar?: ElementRef<HTMLElement>;
  @ViewChildren('desktopItem', { read: ElementRef }) private readonly desktopItems?: QueryList<ElementRef<HTMLElement>>;
  @ViewChildren('desktopTrigger', { read: MatMenuTrigger })
  private readonly desktopMenuTriggers?: QueryList<MatMenuTrigger>;

  private closeTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    effect(() => {
      if (!this.canSearchParticipants()) this.searchTerm.set('');
    });
  }

  ngAfterViewInit(): void {
    this.destroyRef.onDestroy(() => this.cancelClose());
    const toolbar = this.toolbar?.nativeElement;
    const desktopItems = this.desktopItems;
    if (!toolbar || !desktopItems || typeof ResizeObserver === 'undefined') return;

    let items: HTMLElement[] = [];
    const observer = new ResizeObserver(() => this.updateLayout(toolbar, items));
    const observeLayout = () => {
      observer.disconnect();
      items = desktopItems.map(item => item.nativeElement);
      observer.observe(toolbar);
      for (const item of items) observer.observe(item);
    };

    observeLayout();
    const subscription = desktopItems.changes.subscribe(observeLayout);
    this.destroyRef.onDestroy(() => {
      subscription.unsubscribe();
      observer.disconnect();
    });
  }

  public isGroupActive(paths: string[]): boolean {
    return paths.some(path => this.router.url.startsWith(path));
  }

  private updateLayout(toolbar: HTMLElement, items: HTMLElement[]): void {
    const styles = getComputedStyle(toolbar);
    const availableWidth =
      toolbar.clientWidth - (parseFloat(styles.paddingLeft) || 0) - (parseFloat(styles.paddingRight) || 0);
    const desktopWidth = items.reduce((width, item) => width + item.getBoundingClientRect().width, 0);
    const compact = this.authService.isAuthenticated() && desktopWidth > availableWidth;

    if (compact && !this.compact()) {
      this.cancelClose();
      this.desktopMenuTriggers?.forEach(trigger => trigger.closeMenu());
    }
    this.compact.set(compact);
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

  public searchParticipants(): void {
    const term = this.searchTerm();
    // Infosys ignores an empty query and the string "0".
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
    this.router.navigate(['/login']);
  }
}
