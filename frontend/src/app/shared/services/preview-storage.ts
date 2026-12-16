import type { AuthUser } from '@shared/types';

export interface PreviewSession {
  ticket: string;
  actorId: number;
  expiresAt: string;
  user: AuthUser;
}

export const ACCESS_PREVIEW_HEADER = 'X-Fastasys-Access-Preview';
const key = 'fastasys_admin_access_preview';

export function readAccessPreview(): PreviewSession | null {
  if (typeof sessionStorage === 'undefined') return null;
  try {
    const raw = sessionStorage.getItem(key);
    if (!raw) return null;
    const value = JSON.parse(raw) as PreviewSession;
    if (
      typeof value.ticket === 'string' &&
      typeof value.actorId === 'number' &&
      typeof value.expiresAt === 'string' &&
      Array.isArray(value.user?.roles) &&
      Array.isArray(value.user?.privileges)
    )
      return value;
    return null;
  } catch {
    return null;
  }
}

export function storeAccessPreview(value: PreviewSession): void {
  sessionStorage.setItem(key, JSON.stringify(value));
}

export function clearAccessPreview(): void {
  if (typeof sessionStorage !== 'undefined') sessionStorage.removeItem(key);
}
