// Shared app state (Svelte 5 runes in a module — shared across all dockable windows).
import type {
  Api,
  GameLinkInfo,
  LogEntry,
  ProjectInfo,
  RunningGame,
  SdkStatus,
  StatsSnapshot,
  WorldData
} from './api/types';

export interface SelectedAsset {
  path: string;
  name: string;
  ext: string;
  size: number;
}

export const ui = $state({
  attached: null as GameLinkInfo | null,
  manuallyDetachedPort: null as number | null,
  simulated: true,
  panelToken: '',
  projects: [] as ProjectInfo[],
  activeProjectPath: null as string | null,
  sdk: null as SdkStatus | null,
  detectedGames: [] as GameLinkInfo[],
  runningGames: [] as RunningGame[],
  world: null as WorldData | null,
  stats: null as StatsSnapshot | null,
  fpsHist: [] as number[],
  msHist: [] as number[],
  logs: [] as LogEntry[],
  logsPaused: false,
  selectedEntity: null as number | null,
  selectedAsset: null as SelectedAsset | null,
  consoleTab: 'output' as 'output' | 'console' | 'logs',
  outputProjectPath: null as string | null
});

// Non-reactive handles set at boot.
export let api: Api;
export function setApi(a: Api): void {
  api = a;
}

let focusPanelHandler: ((id: string) => void) | null = null;
export function registerFocusPanel(fn: ((id: string) => void) | null): void {
  focusPanelHandler = fn;
}

/** Open (if closed) and focus a dockable window by id. */
export function openWorkspacePanel(id: string): void {
  focusPanelHandler?.(id);
}

/** Refresh the shared project list + active pointer from the server. */
export async function refreshProjects(): Promise<void> {
  const s = await api.projects();
  ui.projects = s.projects;
  ui.activeProjectPath = s.active;
  if (!ui.outputProjectPath && s.active) {
    ui.outputProjectPath = s.active;
  }
}

/** Refresh SDK installation & toolchain health. */
export async function refreshSdk(): Promise<void> {
  try {
    ui.sdk = await api.sdkStatus();
  } catch {
    // Ignore transient errors while server starts.
  }
}

/** Poll detected GameLink sessions + Hub-launched game processes. */
export async function pollLiveState(): Promise<void> {
  try {
    const games = await api.games();
    ui.detectedGames = games;
    if (ui.attached) {
      const stillAlive = games.find(g => g.port === ui.attached!.port && g.pid === ui.attached!.pid);
      if (!stillAlive) {
        ui.attached = null;
        ui.world = null;
        ui.stats = null;
        ui.selectedEntity = null;
      }
    } else if (!ui.simulated && games.length === 1 && ui.manuallyDetachedPort !== games[0]!.port) {
      // Smooth UX: auto-attach when a single dev game announces itself.
      ui.attached = games[0]!;
    }
  } catch {
    // Ignore poll blips.
  }
  try {
    ui.runningGames = await api.runningProjects();
  } catch {
    // Ignore poll blips.
  }
}

/** Start or stop the given project (defaults to active project). */
export async function togglePlayProject(path?: string | null): Promise<string | null> {
  const target = path ?? ui.activeProjectPath;
  if (!target) return 'Select or add a project first.';
  const proc = ui.runningGames.find(r => r.path === target);
  if (proc?.alive) {
    await api.stopProject(target);
  } else {
    ui.manuallyDetachedPort = null;
    await api.playProject(target);
    ui.outputProjectPath = target;
    ui.consoleTab = 'output';
    openWorkspacePanel('console');
  }
  await pollLiveState();
  await refreshProjects();
  return null;
}

/** Attach to a detected GameLink session and focus the Game View. */
export function attachGame(g: GameLinkInfo, focusGame = true): void {
  ui.manuallyDetachedPort = null;
  ui.attached = g;
  if (focusGame) openWorkspacePanel('game');
}

/** Detach from the current GameLink session. */
export function detachGame(): void {
  if (ui.attached) ui.manuallyDetachedPort = ui.attached.port;
  ui.attached = null;
  ui.world = null;
  ui.stats = null;
  ui.selectedEntity = null;
}
