// Shared app state (Svelte 5 runes in a module — shared across components).
import type { Api, GameLinkInfo, ProjectInfo } from './api/types';

export type Screen = 'dashboard' | 'game' | 'live' | 'assets' | 'console' | 'build' | 'settings';

export const ui = $state({
  screen: 'dashboard' as Screen,
  attached: null as GameLinkInfo | null,
  simulated: true,
  panelToken: '',
  projects: [] as ProjectInfo[],
  activeProjectPath: null as string | null,
  selectedEntity: null as number | null
});

// Non-reactive handle set once at boot.
export let api: Api;
export function setApi(a: Api): void {
  api = a;
}

/** Refresh the shared project list + active pointer from the server. */
export async function refreshProjects(): Promise<void> {
  const s = await api.projects();
  ui.projects = s.projects;
  ui.activeProjectPath = s.active;
}
