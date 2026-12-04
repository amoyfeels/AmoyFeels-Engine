// API selection: real server when reachable, mock otherwise — and the mock is
// ALWAYS flagged (`simulated`) so the shell can say so honestly.
import type { Api } from './types';
import { MockApi } from './mock';
import { RealApi } from './real';

export type * from './types';

export interface ApiSelection {
  api: Api;
  simulated: boolean;
}

export function readStoredToken(): string {
  const url = new URL(window.location.href);
  const fromUrl = url.searchParams.get('token');
  if (fromUrl) {
    localStorage.setItem('amoyfeels.panel.token', fromUrl);
    url.searchParams.delete('token');
    window.history.replaceState({}, '', url.toString());
    return fromUrl;
  }
  return localStorage.getItem('amoyfeels.panel.token') ?? '';
}

export async function initApi(): Promise<ApiSelection> {
  const forceMock = new URLSearchParams(window.location.search).get('mock') === '1';
  const token = readStoredToken();
  if (!forceMock) {
    try {
      const real = new RealApi(token);
      const h = await real.health();
      if (h.ok) return { api: real, simulated: false };
    } catch {
      // fall through to mock
    }
  }
  return { api: new MockApi(), simulated: true };
}
