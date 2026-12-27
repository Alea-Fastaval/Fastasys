import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import {
  OutletDraft,
  OutletMember,
  OutletProduct,
  OutletRole,
  OutletUser,
  ProductDraft,
  SalesOutlet,
} from './sales-outlet.types';

type ProductInput = Omit<ProductDraft, 'stock' | 'isActive' | 'sku'> & { sku: string | null };

@Injectable({ providedIn: 'root' })
export class SalesOutletApi {
  private readonly http = inject(HttpClient);
  private readonly endpoint = '/api/sales-outlets';

  public outlets() {
    return this.http.get<SalesOutlet[]>(this.endpoint);
  }

  public createOutlet(input: Omit<OutletDraft, 'isActive'>) {
    return this.http.post<SalesOutlet>(this.endpoint, input);
  }

  public updateOutlet(id: number, input: OutletDraft) {
    return this.http.put<SalesOutlet>(this.path(id), input);
  }

  public members(id: number) {
    return this.http.get<OutletMember[]>(this.path(id) + '/members');
  }

  public candidates(id: number) {
    return this.http.get<OutletUser[]>(this.path(id) + '/member-candidates');
  }

  public products(id: number, includeArchived: boolean) {
    return this.http.get<OutletProduct[]>(this.path(id) + '/products', {
      params: includeArchived ? { includeArchived: 'true' } : {},
    });
  }

  public createProduct(id: number, input: ProductInput & Pick<ProductDraft, 'stock'>) {
    return this.http.post<OutletProduct>(this.path(id) + '/products', input);
  }

  public updateProduct(id: number, productId: number, input: ProductInput & Pick<ProductDraft, 'isActive'>) {
    return this.http.put<OutletProduct>(this.path(id) + '/products/' + productId, input);
  }

  public archiveProduct(id: number, productId: number) {
    return this.http.delete<null>(this.path(id) + '/products/' + productId);
  }

  public setMember(id: number, userId: number, role: OutletRole) {
    return this.http.put<OutletMember>(this.path(id) + '/members/' + userId, { role });
  }

  public removeMember(id: number, userId: number) {
    return this.http.delete<null>(this.path(id) + '/members/' + userId);
  }

  private path(id: number): string {
    return this.endpoint + '/' + id;
  }
}
