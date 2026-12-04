// MockApi — in-memory simulation of the Panel API so the UI runs standalone
// (before the C# server exists, or when no game is attached). The UI must never
// pass mock data off as real: initApi() flags `simulated` and the shell shows a banner.
import type {
  Api, BuildStatus, ConsoleResult, GameLinkInfo, Health, HelpDoc,
  LogEntry, ProjectInfo, ProjectsState, SigningStatus, StatsSnapshot, Verb
} from './types';

const VERBS: Verb[] = [
  { name: 'help', help: 'list available commands', usage: 'help' },
  { name: 'stats', help: 'print one stats snapshot', usage: 'stats' },
  { name: 'volume', help: 'set a mixer bus gain (0..1)', usage: 'volume <master|music|sfx|ui> <0..1>' },
  { name: 'music', help: 'switch the music track', usage: 'music <off|calm|upbeat>' },
  { name: 'fx', help: 'palette swap / flash demo effects', usage: 'fx <palette N|flash>' },
  { name: 'transition', help: 'play a scene transition', usage: 'transition <fade|wipeleft|wiperight|slideup>' },
  { name: 'stress', help: 'set the stress-scene sprite count', usage: 'stress <N>' },
  { name: 'quit', help: 'close the game', usage: 'quit' }
];

const LOG_LINES: Array<[LogEntry['level'], string]> = [
  ['info', 'frame loop steady — vsync on'],
  ['debug', 'batcher flushed 25 batches'],
  ['info', 'music: calm (loop start 3.2s, end 41.7s)'],
  ['warn', 'texture atlas 75% full — consider splitting'],
  ['debug', 'job system: 9 workers idle'],
  ['info', 'transition fade -> SceneMenu complete'],
  ['error', 'sfx handle reused after release (recovered)'],
  ['debug', 'GC compacted 12 MB']
];

function jn(n: number, digits = 1): string {
  return n.toFixed(digits);
}

export class MockApi implements Api {
  private frame = 1024;
  private seq = 0;
  private mockProjects: ProjectInfo[] = [
    { name: 'DemoGame', path: '~/games/DemoGame', engineVersion: 'source', lastOpened: new Date(Date.now() - 3_600_000).toISOString() },
    { name: 'SpaceGame', path: '~/games/SpaceGame', engineVersion: '1.2.0', lastOpened: null }
  ];
  private mockActive: string | null = '~/games/DemoGame';
  private current: StatsSnapshot = {
    fps: 59.8, frameMs: 16.7,
    renderer: { drawCalls: 26, batches: 25, sprites: 50000, textureBinds: 25, vertices: 200000, indices: 300000 },
    world: { entities: 50231, bodies: 40, particles: 300 },
    memory: { managedBytes: 42_000_000 },
    game: { name: 'AmoyFeels.DemoGame', frame: 1024 }
  };

  private walk(): StatsSnapshot {
    const s = this.current;
    this.frame += 6;
    s.fps = Math.min(60, Math.max(52, s.fps + (Math.random() - 0.5) * 1.6));
    s.frameMs = 1000 / s.fps + (Math.random() - 0.5) * 0.4;
    s.renderer.drawCalls = Math.max(2, Math.round(26 + (Math.random() - 0.5) * 6));
    s.renderer.batches = Math.max(1, s.renderer.drawCalls - 1);
    s.renderer.sprites = Math.max(100, Math.round(s.renderer.sprites + (Math.random() - 0.5) * 400));
    s.world.entities = Math.max(3, s.renderer.sprites + 23);
    s.memory.managedBytes = Math.max(10_000_000, s.memory.managedBytes + Math.round((Math.random() - 0.45) * 300_000));
    s.game.frame = this.frame;
    return structuredClone(s);
  }

  async health(): Promise<Health> {
    return { ok: true, version: 'mock' };
  }

  async games(): Promise<GameLinkInfo[]> {
    return [
      { name: 'AmoyFeels.DemoGame', pid: 4242, port: 51771, token: 'mock-token', startedAt: new Date(Date.now() - 120_000).toISOString() },
      { name: 'SpaceGame (dev)', pid: 4243, port: 51772, token: 'mock-token-2', startedAt: new Date(Date.now() - 30_000).toISOString() }
    ];
  }

  async stats(): Promise<StatsSnapshot> {
    return this.walk();
  }

  async commands(): Promise<Verb[]> {
    return VERBS;
  }

  async console(_port: number, _token: string, cmd: string): Promise<ConsoleResult> {
    const parts = cmd.trim().split(/\s+/);
    const verb = (parts[0] ?? '').toLowerCase();
    if (verb === 'help') {
      return { ok: true, output: VERBS.map(v => `${v.usage} — ${v.help}`).join('\n') };
    }
    if (verb === 'stats') {
      const s = this.walk();
      return {
        ok: true,
        output: `fps ${jn(s.fps)} · frame ${jn(s.frameMs)}ms · draws ${s.renderer.drawCalls} · sprites ${s.renderer.sprites} · entities ${s.world.entities} · mem ${(s.memory.managedBytes / 1e6).toFixed(0)}MB`
      };
    }
    if (verb === 'volume') {
      const [, bus, gain] = parts;
      if (!bus || gain === undefined) return { ok: false, output: 'usage: volume <master|music|sfx|ui> <0..1>' };
      return { ok: true, output: `${bus} bus = ${gain}` };
    }
    if (verb === 'music') {
      return { ok: true, output: `music: ${parts[1] ?? 'off'}` };
    }
    if (verb === 'fx') {
      return { ok: true, output: `fx: ${parts[1] ?? 'palette 0'} applied` };
    }
    if (verb === 'transition') {
      return { ok: true, output: `transition ${parts[1] ?? 'fade'} -> next scene` };
    }
    if (verb === 'stress') {
      return { ok: true, output: `stress sprites = ${parts[1] ?? '2000'}` };
    }
    if (verb === 'quit') {
      return { ok: true, output: 'quit requested' };
    }
    return { ok: false, output: `unknown command: ${verb || '(empty)'} — try help` };
  }

  streamStats(_port: number, _token: string, onData: (s: StatsSnapshot) => void): () => void {
    const id = setInterval(() => onData(this.walk()), 250);
    return () => clearInterval(id);
  }

  streamLogs(_port: number, _token: string, _since: number, onData: (entries: LogEntry[]) => void): () => void {
    const id = setInterval(() => {
      const [level, msg] = LOG_LINES[this.seq % LOG_LINES.length]!;
      onData([{ seq: ++this.seq, t: new Date().toLocaleTimeString(), level, msg }]);
    }, 900);
    return () => clearInterval(id);
  }

  async buildStatus(): Promise<BuildStatus> {
    return {
      artifacts: [
        { name: 'AmoyFeelsDemo.app (osx-arm64, hardened)', size: 14_800_000, when: new Date(Date.now() - 86_400_000).toISOString() },
        { name: 'AmoyFeelsSDK-0.1.0.pkg', size: 9_600_000, when: new Date(Date.now() - 86_400_000).toISOString() }
      ]
    };
  }

  async signing(): Promise<SigningStatus> {
    return { appleEnv: false, signingId: false };
  }

  async help(): Promise<HelpDoc> {
    return {
      endpoints: [
        { method: 'GET', path: '/api/health', description: 'panel liveness + version' },
        { method: 'GET', path: '/api/games', description: 'discovered game links (dev builds)' },
        { method: 'GET', path: '/api/stats?port=&token=', description: 'one stats snapshot from a game' },
        { method: 'GET', path: '/api/commands?port=&token=', description: 'console verb registry (help text included)' },
        { method: 'POST', path: '/api/console', description: 'run a console verb: {"cmd":"music calm"}' },
        { method: 'SSE', path: '/api/stream/stats?port=&token=', description: 'stats every 250ms' },
        { method: 'SSE', path: '/api/stream/logs?port=&token=&since=', description: 'log tail' },
        { method: 'GET', path: '/api/build/status', description: 'built artifacts on disk' },
        { method: 'GET', path: '/api/build/signing', description: 'signing env presence (never values)' },
        { method: 'GET', path: '/api/help', description: 'this endpoint list' }
      ]
    };
  }

  async projects(): Promise<ProjectsState> {
    return { projects: [...this.mockProjects], roots: this.mockProjects.map(p => p.path), active: this.mockActive };
  }

  async addProject(path: string): Promise<ProjectInfo> {
    const name = path.split(/[\\/]/).filter(Boolean).pop() ?? path;
    if (!name || path.trim() === '') throw new Error('not an AmoyFeels project');
    const existing = this.mockProjects.find(p => p.path === path);
    if (existing) return existing;
    const p: ProjectInfo = { name, path, engineVersion: 'mock', lastOpened: null };
    this.mockProjects.push(p);
    return p;
  }

  async setActiveProject(path: string): Promise<void> {
    if (!this.mockProjects.some(p => p.path === path)) throw new Error('unknown project');
    this.mockActive = path;
    const p = this.mockProjects.find(x => x.path === path);
    if (p) p.lastOpened = new Date().toISOString();
  }
}
