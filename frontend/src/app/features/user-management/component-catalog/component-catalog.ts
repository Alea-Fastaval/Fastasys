import { CdkMenuModule } from '@angular/cdk/menu';
import { DOCUMENT } from '@angular/common';
import { Component, Injector, afterNextRender, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  CellAlignment,
  DatePicker,
  Icon,
  Table,
  type TableColumn,
  Notifications,
  Badge,
  Button,
  Card,
  Checkbox,
  Switch,
  Divider,
  Input,
  Select,
} from '@shared/components';
import { fastasysIconExamples } from '@shared/components/icons';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';

@Component({
  selector: 'app-component-catalog',
  imports: [
    CellAlignment,
    DatePicker,
    Icon,
    Table,
    Badge,
    Button,
    Card,
    CdkMenuModule,
    Checkbox,
    Switch,
    Divider,
    FormsModule,
    Input,
    RouterLink,
    Select,
    TranslatePipe,
  ],
  templateUrl: './component-catalog.html',
  styleUrl: './component-catalog.scss',
})
export class ComponentCatalogComponent {
  private readonly notifications = inject(Notifications);
  private readonly i18n = inject(TranslationService);
  private readonly fragment = toSignal(inject(ActivatedRoute).fragment);
  private readonly document = inject(DOCUMENT);
  private readonly injector = inject(Injector);

  readonly sections = [
    { id: 'buttons', icon: 'plus' },
    { id: 'forms', icon: 'calendar' },
    { id: 'tables', icon: 'profile' },
    { id: 'cards', icon: 'appstore' },
    { id: 'feedback', icon: 'message' },
    { id: 'icons', icon: 'appstore' },
  ] as const;
  readonly appearances = ['primary', 'secondary', 'quiet', 'danger'] as const;
  readonly notificationVariants = ['info', 'success', 'warning', 'error'] as const;
  readonly persistentPreview = signal(false);
  readonly badges = ['primary', 'neutral', 'success', 'warning', 'danger'] as const;
  readonly icons = fastasysIconExamples;
  readonly rows = [
    { id: 'a', name: 'catalog.sampleRoom', quantity: 24, status: 'success' },
    { id: 'b', name: 'catalog.sampleWorkshop', quantity: 12, status: 'warning' },
    { id: 'c', name: 'catalog.sampleQuietRoom', quantity: 12, status: 'success' },
  ] as const;
  readonly options = computed(() => {
    this.i18n.translations();
    return [
      { value: 'room', label: this.i18n.translate('catalog.sampleRoom') },
      { value: 'workshop', label: this.i18n.translate('catalog.sampleWorkshop') },
    ];
  });
  readonly selected = signal<string | null>('room');
  readonly checked = signal(true);
  readonly switchChecked = signal(true);
  readonly pressed = signal(true);
  readonly tableStates = ['data', 'empty', 'loading'] as const;
  readonly disableStriping = signal(false);
  readonly tableState = signal<'data' | 'empty' | 'loading'>('data');
  readonly tableColumns = computed<readonly TableColumn<(typeof this.rows)[number]>[]>(() => [
    {
      key: 'name',
      title: this.i18n.translate('catalog.name'),
      sort: (left, right) =>
        this.i18n.translate(left.name).localeCompare(this.i18n.translate(right.name), this.i18n.currentLang()),
    },
    {
      key: 'quantity',
      title: this.i18n.translate('catalog.capacity'),
      align: 'right',
      sort: (left, right) => left.quantity - right.quantity,
    },
    {
      key: 'status',
      title: this.i18n.translate('catalog.status'),
      filter: {
        options: (['success', 'warning'] as const).map(value => ({
          label: this.i18n.translate('catalog.badge.' + value),
          value,
        })),
        matches: (row, value) => row.status === value,
      },
    },
  ]);
  readonly tableRows = computed(() => (this.tableState() === 'data' ? [...this.rows] : []));
  readonly exampleDate = signal<Date | null>(new Date(2027, 2, 24));

  public previewNotification(variant: (typeof this.notificationVariants)[number]): void {
    this.notifications.showTranslated(variant, 'catalog.alert.' + variant, undefined, {
      persist: this.persistentPreview(),
    });
  }

  constructor() {
    effect(() => {
      const fragment = this.fragment();
      if (!fragment || !this.sections.some(section => section.id === fragment)) return;
      afterNextRender(() => this.document.getElementById(fragment)?.scrollIntoView?.(), { injector: this.injector });
    });
  }
}
