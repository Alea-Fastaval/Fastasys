import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { NotificationOutlet, Badge, Button, Checkbox, Input, Select, SelectChoice } from '@shared/components';
import { TranslatePipe } from '@shared/pipes';
import { AuthService, TranslationService } from '@shared/services';
import { Observable, Subscription, forkJoin } from 'rxjs';
import {
  OutletDraft,
  OutletMember,
  OutletProduct,
  OutletRole,
  OutletUser,
  ProductDraft,
  SalesOutlet,
} from './sales-outlet.types';

type View = 'products' | 'members';
type Panel =
  | { kind: 'outlet'; outlet?: SalesOutlet }
  | { kind: 'product'; outlet: SalesOutlet; product?: OutletProduct }
  | { kind: 'archive'; outlet: SalesOutlet; product: OutletProduct }
  | { kind: 'member'; outlet: SalesOutlet; member?: OutletMember }
  | { kind: 'removeMember'; outlet: SalesOutlet; member: OutletMember };

const URL = '/api/sales-outlets';
const outletPath = (outlet: SalesOutlet): string => URL + '/' + outlet.id;
const validPrice = (value: number | null): boolean =>
  value !== null &&
  Number.isFinite(value) &&
  value >= 0 &&
  value <= 1_000_000_000 &&
  Math.abs(Math.round(value * 100) - value * 100) < 0.0001;
const validStock = (value: number | null): boolean =>
  value === null || (Number.isInteger(value) && value >= 0 && value <= 2_147_483_647);

@Component({
  selector: 'app-sales-outlets',
  imports: [
    NotificationOutlet,
    Select,
    SelectChoice,
    Badge,
    Button,
    Checkbox,
    FormsModule,
    Input,
    RouterLink,
    TranslatePipe,
  ],
  templateUrl: './shop.html',
  styleUrl: './shop.scss',
})
export class SalesOutletsComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly auth = inject(AuthService);
  private readonly translation = inject(TranslationService);
  private readonly editor = viewChild<ElementRef<HTMLDialogElement>>('editor');

  protected readonly canCreateOutlet = computed(() => this.auth.currentUser()?.roles.includes('Admin') ?? false);
  protected readonly outlets = signal<SalesOutlet[]>([]);
  protected readonly outletError = signal<string | null>(null);
  protected readonly outletLoading = signal(true);
  protected readonly selected = signal<SalesOutlet | null>(null);
  protected readonly view = signal<View>('products');
  protected readonly dataLoading = signal(false);
  protected readonly dataError = signal<string | null>(null);
  protected readonly products = signal<OutletProduct[]>([]);
  protected readonly members = signal<OutletMember[]>([]);
  protected readonly candidates = signal<OutletUser[]>([]);
  protected readonly search = signal('');
  protected readonly showArchived = signal(false);
  protected readonly panel = signal<Panel | null>(null);
  protected readonly working = signal(false);
  protected readonly actionError = signal<string | null>(null);
  protected readonly actionStatus = signal<string | null>(null);
  protected readonly outletDraft = signal<OutletDraft>({ name: '', description: '', isActive: true });
  protected readonly productDraft = signal<ProductDraft>({
    name: '',
    sku: '',
    description: '',
    category: '',
    price: null,
    stock: null,
    isActive: true,
  });
  protected readonly memberUserId = signal<number | null>(null);
  protected readonly memberRole = signal<OutletRole>('Viewer');

  private outletsRequest?: Subscription;
  private dataRequest?: Subscription;
  private requestedOutlet: number | null = null;
  private requestedView: View = 'products';

  protected readonly canWriteProducts = computed(() => {
    const outlet = this.selected();
    return !!outlet?.isActive && outlet.canManageProducts;
  });
  protected readonly visibleProducts = computed(() => {
    const term = this.search().trim().toLocaleLowerCase();
    return this.products().filter(
      product =>
        !term ||
        [product.name, product.sku, product.description, product.category].some(value =>
          value?.toLocaleLowerCase().includes(term),
        ),
    );
  });
  protected readonly availableUsers = computed(() => {
    const assigned = new Set(this.members().map(member => member.userId));
    return this.candidates().filter(user => !assigned.has(user.userId));
  });
  private readonly currency = computed(
    () => new Intl.NumberFormat(this.translation.currentLang(), { style: 'currency', currency: 'DKK' }),
  );
  protected readonly productDraftValid = computed(() => {
    const draft = this.productDraft();
    return !!draft.name.trim() && validPrice(draft.price) && validStock(draft.stock);
  });

  public ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(params => {
      const id = params.get('outlet');
      this.requestedOutlet = id && /^\d+$/.test(id) ? Number(id) : null;
      this.requestedView = params.get('view') === 'members' ? 'members' : 'products';
      this.syncContext();
    });
    this.loadOutlets();
  }

  protected loadOutlets(): void {
    this.outletsRequest?.unsubscribe();
    this.outletError.set(null);
    this.outletLoading.set(true);
    this.outletsRequest = this.http
      .get<SalesOutlet[]>(URL)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: outlets => {
          this.outlets.set(outlets);
          this.outletLoading.set(false);
          this.syncContext(true);
        },
        error: (error: HttpErrorResponse) => {
          this.dataRequest?.unsubscribe();
          this.selected.set(null);
          this.outlets.set([]);
          this.products.set([]);
          this.members.set([]);
          this.candidates.set([]);
          this.outletError.set(this.errorKey(error, 'loadOutletsError'));
          this.outletLoading.set(false);
        },
      });
  }

  protected selectOutlet(id: number): void {
    if (!this.outlets().some(outlet => outlet.id === id)) return;
    void this.router.navigate([], { relativeTo: this.route, queryParams: { outlet: id, view: this.view() } });
  }

  private syncContext(force = false): void {
    const outlets = this.outlets();
    const outlet = outlets.find(item => item.id === this.requestedOutlet) ?? outlets[0] ?? null;
    const view = this.requestedView === 'members' && outlet?.canManageMembers ? 'members' : 'products';
    const changedOutlet = this.selected()?.id !== outlet?.id;
    const changedView = this.view() !== view;
    this.selected.set(outlet);
    this.view.set(view);
    if (changedOutlet) {
      this.search.set('');
      this.showArchived.set(false);
      this.actionStatus.set(null);
    }
    if (changedOutlet || changedView || force) this.loadData();
  }

  protected loadData(): void {
    this.dataRequest?.unsubscribe();
    this.dataError.set(null);
    this.products.set([]);
    this.members.set([]);
    this.candidates.set([]);
    const outlet = this.selected();
    if (!outlet) {
      this.dataLoading.set(false);
      return;
    }
    this.dataLoading.set(true);
    const path = outletPath(outlet);
    if (this.view() === 'members' && outlet.canManageMembers) {
      this.dataRequest = forkJoin({
        members: this.http.get<OutletMember[]>(path + '/members'),
        candidates: this.http.get<OutletUser[]>(path + '/member-candidates'),
      })
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: result => {
            this.members.set(result.members);
            this.candidates.set(result.candidates);
            this.dataLoading.set(false);
          },
          error: (error: HttpErrorResponse) => this.failLoad(error),
        });
    } else {
      this.dataRequest = this.http
        .get<OutletProduct[]>(path + '/products', {
          params: outlet.canManageProducts && this.showArchived() ? { includeArchived: 'true' } : {},
        })
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: products => {
            this.products.set(products);
            this.dataLoading.set(false);
          },
          error: (error: HttpErrorResponse) => this.failLoad(error),
        });
    }
  }

  private failLoad(error: HttpErrorResponse): void {
    this.dataLoading.set(false);
    this.dataError.set(this.errorKey(error, 'loadDetailsError'));
  }

  protected includeArchived(yes: boolean): void {
    this.showArchived.set(yes);
    this.loadData();
  }

  protected amount(value: number): string {
    return this.currency().format(value);
  }

  protected editOutlet(outlet?: SalesOutlet): void {
    if (!this.canCreateOutlet()) return;
    this.outletDraft.set({
      name: outlet?.name ?? '',
      description: outlet?.description ?? '',
      isActive: outlet?.isActive ?? true,
    });
    this.openPanel({ kind: 'outlet', outlet });
  }

  protected editProduct(product?: OutletProduct): void {
    const outlet = this.selected();
    if (!outlet || !this.canWriteProducts()) return;
    this.productDraft.set({
      name: product?.name ?? '',
      sku: product?.sku ?? '',
      description: product?.description ?? '',
      category: product?.category ?? '',
      price: product?.price ?? null,
      stock: product?.stock ?? null,
      isActive: product?.isActive ?? true,
    });
    this.openPanel({ kind: 'product', outlet, product });
  }

  protected archiveProduct(product: OutletProduct): void {
    const outlet = this.selected();
    if (outlet && this.canWriteProducts() && product.isActive) this.openPanel({ kind: 'archive', outlet, product });
  }

  protected editMember(member?: OutletMember): void {
    const outlet = this.selected();
    if (!outlet?.canManageMembers) return;
    this.memberRole.set(member?.role ?? 'Viewer');
    this.memberUserId.set(member?.userId ?? null);
    this.openPanel({ kind: 'member', outlet, member });
  }

  protected removeMember(member: OutletMember): void {
    const outlet = this.selected();
    if (outlet?.canManageMembers) this.openPanel({ kind: 'removeMember', outlet, member });
  }

  private openPanel(panel: Panel): void {
    this.actionError.set(null);
    this.actionStatus.set(null);
    this.panel.set(panel);
    afterNextRender(
      () => {
        const dialog = this.editor()?.nativeElement;
        if (dialog && !dialog.open && this.panel()) dialog.showModal();
      },
      { injector: this.injector },
    );
  }

  protected cancelEvent(event: Event): void {
    if (this.working()) event.preventDefault();
  }

  protected closePanel(): void {
    if (!this.working()) this.editor()?.nativeElement.close();
  }

  protected acceptClose(): void {
    this.panel.set(null);
    this.actionError.set(null);
  }

  protected patchOutlet<K extends keyof OutletDraft>(field: K, value: OutletDraft[K]): void {
    this.outletDraft.update(draft => ({ ...draft, [field]: value }));
  }

  protected patchProduct<K extends keyof ProductDraft>(field: K, value: ProductDraft[K]): void {
    this.productDraft.update(draft => ({ ...draft, [field]: value }));
  }

  protected save(): void {
    const panel = this.panel();
    if (this.working() || !panel) return;
    switch (panel.kind) {
      case 'outlet': {
        const { name, description, isActive } = this.outletDraft();
        if (!this.canCreateOutlet() || !name.trim()) return;
        const request = panel.outlet
          ? this.http.put<SalesOutlet>(outletPath(panel.outlet), {
              name: name.trim(),
              description: description.trim(),
              isActive,
            })
          : this.http.post<SalesOutlet>(URL, { name: name.trim(), description: description.trim() });
        this.commit(request, 'outletSaved', saved => {
          this.outlets.update(outlets =>
            [...outlets.filter(outlet => outlet.id !== saved.id), saved].sort((a, b) => a.name.localeCompare(b.name)),
          );
          if (this.selected()?.id !== saved.id) this.selectOutlet(saved.id);
          else this.syncContext();
        });
        break;
      }
      case 'product': {
        const { name, sku, description, category, price, stock, isActive } = this.productDraft();
        if (!this.canWriteProducts() || !this.productDraftValid() || this.selected()?.id !== panel.outlet.id) return;
        const base = outletPath(panel.outlet) + '/products';
        const data = {
          name: name.trim(),
          sku: sku.trim() || null,
          description: description.trim(),
          category: category.trim(),
          price,
        };
        const request = panel.product
          ? this.http.put<OutletProduct>(base + '/' + panel.product.id, { ...data, isActive })
          : this.http.post<OutletProduct>(base, { ...data, stock });
        this.commit(request, 'productSaved');
        break;
      }
      case 'archive':
        if (this.canWriteProducts() && this.selected()?.id === panel.outlet.id) {
          this.commit(this.http.delete(outletPath(panel.outlet) + '/products/' + panel.product.id), 'productArchived');
        }
        break;
      case 'member': {
        const userId = this.memberUserId();
        if (!userId || !panel.outlet.canManageMembers || this.selected()?.id !== panel.outlet.id) return;
        this.commit(
          this.http.put(outletPath(panel.outlet) + '/members/' + userId, { role: this.memberRole() }),
          'memberSaved',
        );
        break;
      }
      case 'removeMember':
        if (panel.outlet.canManageMembers && this.selected()?.id === panel.outlet.id) {
          this.commit(this.http.delete(outletPath(panel.outlet) + '/members/' + panel.member.userId), 'memberRemoved');
        }
        break;
    }
  }

  private commit<T>(request: Observable<T>, status: string, onSuccess?: (value: T) => void): void {
    this.actionError.set(null);
    this.working.set(true);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: value => {
        this.working.set(false);
        this.closePanel();
        if (onSuccess) onSuccess(value);
        else this.loadData();
        this.actionStatus.set(status);
      },
      error: (error: HttpErrorResponse) => {
        this.working.set(false);
        this.actionError.set(this.errorKey(error, 'saveError'));
      },
    });
  }

  private errorKey(error: HttpErrorResponse, fallback: string): string {
    if (error.status === 403 || error.status === 404) return 'unavailable';
    if (error.status === 409) {
      switch ((error.error as { code?: unknown } | null)?.code) {
        case 'duplicate_sku':
          return 'duplicateSku';
        case 'duplicate_outlet_name':
          return 'duplicateOutlet';
        case 'outlet_membership_changed':
          return 'memberChanged';
        case 'outlet_archived':
          return 'outletUnavailable';
      }
    }
    return error.status === 400 ? 'invalid' : fallback;
  }
}
