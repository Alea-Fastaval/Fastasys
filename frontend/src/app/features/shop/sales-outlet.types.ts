export interface SalesOutlet {
  id: number;
  name: string;
  description: string;
  isActive: boolean;
  canManageProducts: boolean;
  canManageMembers: boolean;
}

export interface OutletProduct {
  id: number;
  outletId: number;
  name: string;
  sku: string | null;
  description: string;
  price: number;
  stock: number | null;
  category: string;
  isActive: boolean;
}

export interface OutletUser {
  userId: number;
  username: string;
  displayName: string;
}

export type OutletRole = 'Viewer' | 'Manager';
export interface OutletMember extends OutletUser {
  role: OutletRole;
}

export interface OutletDraft {
  name: string;
  description: string;
  isActive: boolean;
}

export interface ProductDraft {
  name: string;
  sku: string;
  description: string;
  category: string;
  price: number | null;
  stock: number | null;
  isActive: boolean;
}
