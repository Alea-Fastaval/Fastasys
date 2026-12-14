import { CdkMenuModule } from '@angular/cdk/menu';
import { DOCUMENT } from '@angular/common';
import { Component, Injector, afterNextRender, computed, effect, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  CellAlignment,
  DatePickerControls,
  IconControl,
  TableControls,
  Alert,
  Badge,
  Button,
  Card,
  Checkbox,
  Divider,
  Input,
  Select,
  DisableStripedRows,
} from '@shared/components';
import { fastasysIconExamples } from '@shared/components/icons';
import { TranslatePipe } from '@shared/pipes';
import { TranslationService } from '@shared/services';
import { NativeDateAdapter, NzDateAdapter } from 'ng-zorro-antd/core/time';
import { NzDatePickerModule } from 'ng-zorro-antd/date-picker';
import { NzIconModule } from 'ng-zorro-antd/icon';
import { NZ_DATE_CONFIG } from 'ng-zorro-antd/i18n';
import { NzTableModule } from 'ng-zorro-antd/table';

@Component({
  selector: 'app-component-catalog',
  imports: [
    CellAlignment,
    DatePickerControls,
    IconControl,
    TableControls,
    Alert,
    Badge,
    Button,
    Card,
    CdkMenuModule,
    Checkbox,
    Divider,
    FormsModule,
    Input,
    NzDatePickerModule,
    NzIconModule,
    NzTableModule,
    DisableStripedRows,
    RouterLink,
    Select,
    TranslatePipe,
  ],
  providers: [
    { provide: NzDateAdapter, useClass: NativeDateAdapter },
    { provide: NZ_DATE_CONFIG, useValue: { firstDayOfWeek: 1 } },
  ],
  templateUrl: './component-catalog.html',
  styleUrl: './component-catalog.scss',
})
export class ComponentCatalogComponent {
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
  readonly alerts = ['info', 'success', 'warning', 'error'] as const;
  readonly badges = ['primary', 'neutral', 'success', 'warning', 'danger'] as const;
  readonly icons = fastasysIconExamples;
  readonly rows = [
    { id: 'a', name: 'catalog.sampleRoom', quantity: 24, status: 'success' },
    { id: 'b', name: 'catalog.sampleWorkshop', quantity: 12, status: 'warning' },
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
  readonly pressed = signal(true);
  readonly tableStates = ['data', 'empty', 'loading'] as const;
  readonly disableStriping = signal(false);
  readonly tableState = signal<'data' | 'empty' | 'loading'>('data');
  readonly tableRows = computed(() => (this.tableState() === 'data' ? [...this.rows] : []));
  readonly exampleDate = signal<Date | null>(new Date(2027, 2, 24));

  constructor() {
    effect(() => {
      const fragment = this.fragment();
      if (!fragment || !this.sections.some(section => section.id === fragment)) return;
      afterNextRender(() => this.document.getElementById(fragment)?.scrollIntoView?.(), { injector: this.injector });
    });
  }
}
