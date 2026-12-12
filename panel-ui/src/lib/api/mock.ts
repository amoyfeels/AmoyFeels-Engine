// MockApi — in-memory simulation of the Panel API so the UI runs standalone
// (before the C# server exists, or when no game is attached). The UI must never
// pass mock data off as real: initApi() flags `simulated` and the shell shows a banner.
import type {
  Api, AssetListing, BuildStatus, ConsoleResult, FsListing, GameLinkInfo, Health, HelpDoc,
  LogEntry, NativeBrowseResult, ProjectInfo, ProjectsState, RunningGame, SdkStatus, ShipResult, SigningStatus, StatsSnapshot, TilemapSummary, Verb, WorldData
} from './types';

const VERBS: Verb[] = [
  { name: 'help', help: 'list available commands', usage: 'help' },
  { name: 'stats', help: 'print one stats snapshot', usage: 'stats' },
  { name: 'volume', help: 'set a mixer bus gain (0..1)', usage: 'volume <master|music|sfx|ui> <0..1>' },
  { name: 'music', help: 'switch the music track', usage: 'music <off|calm|upbeat>' },
  { name: 'fx', help: 'palette swap / flash demo effects', usage: 'fx <palette N|flash>' },
  { name: 'transition', help: 'play a scene transition', usage: 'transition <fade|wipeleft|wiperight|slideup>' },
  { name: 'stress', help: 'set the stress-scene sprite count', usage: 'stress <N>' },
  { name: 'pause', help: 'freeze the update clock (render keeps presenting)', usage: 'pause' },
  { name: 'resume', help: 'unfreeze the update clock', usage: 'resume' },
  { name: 'step', help: 'advance exactly N fixed updates while paused', usage: 'step [N]' },
  { name: 'timescale', help: 'set the clock scale', usage: 'timescale <0.25|0.5|1|2>' },
  { name: 'time', help: 'report clock state (running/paused, scale, frame)', usage: 'time' },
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
  private frameNo = 1024;
  private paused = false;
  private timescale = 1;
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
    if (!this.paused) this.frameNo += Math.max(1, Math.round(6 * this.timescale));
    s.fps = Math.min(60, Math.max(52, s.fps + (Math.random() - 0.5) * 1.6));
    s.frameMs = 1000 / s.fps + (Math.random() - 0.5) * 0.4;
    s.renderer.drawCalls = Math.max(2, Math.round(26 + (Math.random() - 0.5) * 6));
    s.renderer.batches = Math.max(1, s.renderer.drawCalls - 1);
    s.renderer.sprites = Math.max(100, Math.round(s.renderer.sprites + (Math.random() - 0.5) * 400));
    s.world.entities = Math.max(3, s.renderer.sprites + 23);
    s.memory.managedBytes = Math.max(10_000_000, s.memory.managedBytes + Math.round((Math.random() - 0.45) * 300_000));
    s.game.frame = this.frameNo;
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

  async frame(): Promise<Blob> {
    const svg =
      `<svg xmlns="http://www.w3.org/2000/svg" width="960" height="540" viewBox="0 0 960 540">` +
      `<rect width="960" height="540" fill="#0b1220"/>` +
      `<rect x="24" y="24" width="912" height="492" rx="16" fill="#121c2e" stroke="#24344f"/>` +
      `<text x="480" y="250" fill="#38d0c4" font-family="sans-serif" font-size="34" text-anchor="middle">SIMULATED FRAME</text>` +
      `<text x="480" y="300" fill="#7c9cff" font-family="monospace" font-size="22" text-anchor="middle">frame ${this.frameNo}</text>` +
      `</svg>`;
    return new Blob([svg], { type: 'image/svg+xml' });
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
    if (verb === 'pause') {
      this.paused = true;
      return { ok: true, output: `time: paused scale=${jn(this.timescale, 2)} frame=${this.frameNo}` };
    }
    if (verb === 'resume') {
      this.paused = false;
      return { ok: true, output: `time: running scale=${jn(this.timescale, 2)} frame=${this.frameNo}` };
    }
    if (verb === 'step') {
      const n = Math.max(1, Math.round(Number(parts[1] ?? '1')) || 1);
      this.frameNo += n;
      return { ok: true, output: `stepped ${n} update(s) — frame=${this.frameNo}` };
    }
    if (verb === 'timescale') {
      const x = Number(parts[1]);
      if (!Number.isFinite(x) || x <= 0) return { ok: false, output: 'usage: timescale <0.25|0.5|1|2>' };
      this.timescale = x;
      return { ok: true, output: `time: scale=${jn(x, 2)}` };
    }
    if (verb === 'time') {
      return { ok: true, output: `time: ${this.paused ? 'paused' : 'running'} scale=${jn(this.timescale, 2)} frame=${this.frameNo}` };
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

  // ---- world introspection (Hierarchy/Inspector) --------------------------
  private worldSeq = 1;

  private mockWorld: WorldData = {
    seq: 1,
    entities: [
      {
        id: 1, name: 'Player', parent: 0,
        components: [
          { typeName: 'Transform', fields: [
            { name: 'position', kind: 'vec2', value: '3.2, 3.5', writable: true },
            { name: 'rotation', kind: 'float', value: '0.0', writable: true },
            { name: 'scale', kind: 'vec2', value: '1.0, 1.0', writable: true }
          ] },
          { typeName: 'PhysicsBody', fields: [
            { name: 'bodyType', kind: 'enum', value: 'dynamic', writable: true },
            { name: 'velocity', kind: 'vec2', value: '0.0, 0.0', writable: true }
          ] },
          { typeName: 'Sprite2D', fields: [
            { name: 'texture', kind: 'string', value: 'player.png', writable: true },
            { name: 'layer', kind: 'int', value: '4', writable: true },
            { name: 'blend', kind: 'enum', value: 'alpha', writable: true }
          ] }
        ]
      },
      {
        id: 2, name: 'Sword', parent: 1,
        components: [
          { typeName: 'Transform', fields: [
            { name: 'position', kind: 'vec2', value: '0.5, 0.1', writable: true },
            { name: 'rotation', kind: 'float', value: '35.0', writable: true },
            { name: 'scale', kind: 'vec2', value: '1.0, 1.0', writable: true }
          ] },
          { typeName: 'Sprite2D', fields: [
            { name: 'texture', kind: 'string', value: 'sword.png', writable: true },
            { name: 'layer', kind: 'int', value: '5', writable: true },
            { name: 'blend', kind: 'enum', value: 'alpha', writable: true }
          ] }
        ]
      },
      {
        id: 3, name: 'Cape', parent: 1,
        components: [
          { typeName: 'Transform', fields: [
            { name: 'position', kind: 'vec2', value: '-0.2, 0.3', writable: true },
            { name: 'rotation', kind: 'float', value: '0.0', writable: true },
            { name: 'scale', kind: 'vec2', value: '1.0, 1.0', writable: true }
          ] },
          { typeName: 'Sprite2D', fields: [
            { name: 'texture', kind: 'string', value: 'cape.png', writable: true },
            { name: 'layer', kind: 'int', value: '3', writable: true },
            { name: 'blend', kind: 'enum', value: 'alpha', writable: true }
          ] }
        ]
      },
      {
        id: 4, name: 'Main Camera', parent: 0,
        components: [
          { typeName: 'Transform', fields: [
            { name: 'position', kind: 'vec2', value: '0.0, 0.0', writable: true },
            { name: 'rotation', kind: 'float', value: '0.0', writable: true },
            { name: 'scale', kind: 'vec2', value: '1.0, 1.0', writable: true }
          ] },
          { typeName: 'Camera', fields: [
            { name: 'zoom', kind: 'float', value: '2.0', writable: true },
            { name: 'shaking', kind: 'bool', value: 'false', writable: false }
          ] }
        ]
      },
      {
        id: 5, name: 'Tilemap', parent: 0,
        components: [
          { typeName: 'Transform', fields: [
            { name: 'position', kind: 'vec2', value: '0.0, 0.0', writable: false },
            { name: 'rotation', kind: 'float', value: '0.0', writable: false },
            { name: 'scale', kind: 'vec2', value: '1.0, 1.0', writable: false }
          ] },
          { typeName: 'Tilemap', fields: [
            { name: 'size', kind: 'vec2', value: '64, 36', writable: false },
            { name: 'layers', kind: 'int', value: '3', writable: false }
          ] }
        ]
      },
      ...['Crate A', 'Crate B', 'Crate C'].map((name, i): WorldData['entities'][number] => ({
        id: 6 + i, name, parent: 0,
        components: [
          { typeName: 'Transform', fields: [
            { name: 'position', kind: 'vec2', value: `${(8 + i * 1.5).toFixed(1)}, 5.0`, writable: true },
            { name: 'rotation', kind: 'float', value: '0.0', writable: true },
            { name: 'scale', kind: 'vec2', value: '1.0, 1.0', writable: true }
          ] },
          { typeName: 'PhysicsBody', fields: [
            { name: 'bodyType', kind: 'enum', value: 'dynamic', writable: true },
            { name: 'velocity', kind: 'vec2', value: '0.0, 0.0', writable: true }
          ] },
          { typeName: 'Sprite2D', fields: [
            { name: 'texture', kind: 'string', value: 'crate.png', writable: true },
            { name: 'layer', kind: 'int', value: '2', writable: true },
            { name: 'blend', kind: 'enum', value: 'alpha', writable: true }
          ] }
        ]
      })),
      ...['Tree 1', 'Tree 2', 'Tree 3'].map((name, i): WorldData['entities'][number] => ({
        id: 9 + i, name, parent: 0,
        components: [
          { typeName: 'Transform', fields: [
            { name: 'position', kind: 'vec2', value: `${(2 + i * 6).toFixed(1)}, 1.5`, writable: true },
            { name: 'rotation', kind: 'float', value: '0.0', writable: true },
            { name: 'scale', kind: 'vec2', value: '1.0, 1.0', writable: true }
          ] },
          { typeName: 'Sprite2D', fields: [
            { name: 'texture', kind: 'string', value: 'tree.png', writable: true },
            { name: 'layer', kind: 'int', value: '1', writable: true },
            { name: 'blend', kind: 'enum', value: 'alpha', writable: true }
          ] }
        ]
      })),
      {
        id: 12, name: 'Villager', parent: 0,
        components: [
          { typeName: 'Transform', fields: [
            { name: 'position', kind: 'vec2', value: '12.0, 7.5', writable: true },
            { name: 'rotation', kind: 'float', value: '0.0', writable: true },
            { name: 'scale', kind: 'vec2', value: '1.0, 1.0', writable: true }
          ] },
          { typeName: 'Sprite2D', fields: [
            { name: 'texture', kind: 'string', value: 'villager.png', writable: true },
            { name: 'layer', kind: 'int', value: '4', writable: true },
            { name: 'blend', kind: 'enum', value: 'alpha', writable: true }
          ] }
        ]
      }
    ]
  };

  async setField(_port: number, _token: string, entity: number, type: string, field: string, value: string): Promise<void> {
    const e = this.mockWorld.entities.find(x => x.id === entity);
    const comp = e?.components.find(c => c.typeName === type);
    const f = comp?.fields.find(x => x.name === field);
    if (!e || !comp || !f) throw new Error(`unknown field ${type}.${field}`);
    if (!f.writable) throw new Error(`${type}.${field} is not writable`);
    if (f.kind === 'float' || f.kind === 'int') {
      const n = Number(value);
      if (!Number.isFinite(n)) throw new Error(`invalid ${f.kind}: ${value}`);
      f.value = String(n);
    } else if (f.kind === 'bool') {
      if (value !== 'true' && value !== 'false') throw new Error('invalid bool: use true|false');
      f.value = value;
    } else if (f.kind === 'vec2') {
      const parts = value.split(',');
      if (parts.length !== 2 || parts.some(p => !Number.isFinite(Number(p.trim()))))
        throw new Error('invalid vec2: use "x,y"');
      f.value = `${Number(parts[0]!.trim()).toFixed(2)}, ${Number(parts[1]!.trim()).toFixed(2)}`;
    } else {
      f.value = value;
    }
    this.mockWorld.seq = ++this.worldSeq; // streams see the change
  }

  async world(_port: number, _token: string, _since?: number): Promise<WorldData> {
    // The mock world "lives": the player drifts while the clock runs (paused = frozen).
    const player = this.mockWorld.entities.find(e => e.name === 'Player');
    const pos = player?.components.find(c => c.typeName === 'Transform')?.fields.find(f => f.name === 'position');
    if (pos && !this.paused) {
      const x = Number(pos.value.split(',')[0]) + this.timescale * 0.4;
      pos.value = `${x.toFixed(2)}, 3.50`;
    }
    this.mockWorld.seq = ++this.worldSeq;
    return structuredClone(this.mockWorld);
  }

  streamWorld(_port: number, _token: string, onData: (w: WorldData) => void): () => void {
    let last = -1;
    const id = setInterval(() => {
      void this.world(0, '').then(w => {
        if (w.seq !== last) {
          last = w.seq;
          onData(w);
        }
      });
    }, 500);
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
        { method: 'POST', path: '/api/world/field', description: 'write one inspector field: {"entity":1,"type":"Transform","field":"rotation","value":"45"}' },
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

  async fsList(path: string): Promise<FsListing> {
    const base = '/mock/home/games';
    const dirs: Record<string, { name: string; isProject: boolean }[]> = {
      '/mock/home': [{ name: 'games', isProject: false }],
      [base]: [
        { name: 'SpaceGame', isProject: true },
        { name: 'PuzzleGame', isProject: true },
        { name: 'assets', isProject: false }
      ],
      [base + '/SpaceGame']: [{ name: 'Content', isProject: false }],
      [base + '/PuzzleGame']: []
    };
    const key = path === '' ? base : path;
    if (!dirs[key]) throw new Error('no such folder');
    return {
      ok: true,
      path: key,
      parent: key === '/mock/home' ? null : key === base ? '/mock/home' : base,
      entries: (dirs[key] ?? []).map(d => ({ name: d.name, isDir: true, isProject: d.isProject }))
    };
  }

  async assetsList(path: string): Promise<AssetListing> {
    const tree: Record<string, { name: string; isDir: boolean; size: number; ext: string }[]> = {
      '': [
        { name: 'assets', isDir: true, size: 0, ext: '' },
        { name: 'README.md', isDir: false, size: 128, ext: 'md' }
      ],
      assets: [
        { name: 'maps', isDir: true, size: 0, ext: '' },
        { name: 'hero.png', isDir: false, size: 2048, ext: 'png' },
        { name: 'theme.ogg', isDir: false, size: 4096, ext: 'ogg' },
        { name: 'level.csv', isDir: false, size: 64, ext: 'csv' }
      ],
      'assets/maps': [
        { name: 'world.tmx', isDir: false, size: 512, ext: 'tmx' }
      ]
    };
    const key = path || '';
    const entries = tree[key];
    if (!entries) throw new Error('no such folder');
    const parent = key === '' ? null : key.includes('/') ? key.slice(0, key.lastIndexOf('/')) : '';
    return { ok: true, path: key, parent, entries };
  }

  async assetFile(path: string): Promise<Blob> {
    const name = (path.split('/').pop() ?? path).replace(/[<&"]/g, '');
    if (/\.(png|jpe?g|gif|webp|bmp|svg)$/i.test(path)) {
      const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="320" height="180"><rect width="100%" height="100%" fill="#122033"/><text x="50%" y="50%" fill="#38d0c4" font-family="sans-serif" font-size="18" text-anchor="middle">${name}</text></svg>`;
      return new Blob([svg], { type: 'image/svg+xml' });
    }
    if (/\.csv$/i.test(path)) {
      return new Blob(['1,2,3,4\n5,6,7,8\n'], { type: 'text/csv' });
    }
    if (/\.(tmx|tmj|json|txt|md|cs|ts|svelte|css|html)$/i.test(path)) {
      return new Blob([`mock preview: ${name}\n`], { type: 'text/plain' });
    }
    return new Blob([`mock:${name}`], { type: 'application/octet-stream' });
  }

  async assetTilemap(_path: string): Promise<TilemapSummary> {
    const sample = Array.from({ length: 8 }, (_, y) =>
      Array.from({ length: 8 }, (_, x) => (x + y) % 5 === 0 ? -1 : (x + y) % 4));
    return {
      ok: true,
      format: 'Mock tilemap',
      width: 8,
      height: 8,
      tileWidth: 16,
      tileHeight: 16,
      layers: ['ground', 'objects'],
      sample
    };
  }

  async nativeBrowse(): Promise<NativeBrowseResult> {
    return { ok: true, path: '/mock/home/games/SpaceGame', cancelled: false };
  }

  async addProject(path: string, force = false): Promise<ProjectInfo> {
    const name = path.split(/[\\/]/).filter(Boolean).pop() ?? path;
    if (!name || path.trim() === '') throw new Error('not an AmoyFeels project');
    const isProject = name === 'SpaceGame' || name === 'PuzzleGame';
    if (!isProject && !force) throw new Error('not an AmoyFeels project');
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

  async sdkStatus(): Promise<SdkStatus> {
    return {
      ok: true,
      hostRid: 'osx-arm64',
      os: 'macOS (mock)',
      dotnetVersion: '10.0.102',
      sdkRoot: '/usr/local/amoyfeels',
      versions: ['0.1.0-ci.22', '0.1.0-ci.21'],
      feedPath: '/usr/local/amoyfeels/feed',
      feedPackageCount: 54,
      feedRegistered: true,
      registeredFeedPath: '/usr/local/amoyfeels/feed',
      feedMatches: true,
      vulkanOk: true,
      vulkanStatus: 'KosmicKrisp verified',
      aotToolchain: 'Apple clang (mock)'
    };
  }

  async createProject(name: string, parentDir: string, sdkVersion = '0.1.0-ci.22'): Promise<ProjectInfo> {
    const path = `${parentDir || '~/amoyfeels-projects'}/${name}`;
    const p: ProjectInfo = { name, path, engineVersion: sdkVersion, lastOpened: new Date().toISOString() };
    this.mockProjects.push(p);
    this.mockActive = path;
    return p;
  }

  async removeProject(path: string): Promise<void> {
    this.mockProjects = this.mockProjects.filter(p => p.path !== path);
    if (this.mockActive === path) this.mockActive = null;
  }

  async playProject(path: string): Promise<{ pid: number; path: string }> {
    return { pid: 9001, path };
  }

  async stopProject(_path: string): Promise<void> {}

  async runningProjects(): Promise<RunningGame[]> {
    return [];
  }

  async openProject(_path: string, _target: 'folder' | 'vscode' | 'rider'): Promise<void> {}

  async upgradeProjectSdk(path: string, version: string): Promise<string> {
    const p = this.mockProjects.find(x => x.path === path);
    if (p) p.engineVersion = version;
    return version;
  }

  async shipProject(path: string, rid: string, hardened: boolean): Promise<ShipResult> {
    return {
      ok: true,
      exitCode: 0,
      rid,
      hardened,
      outputDir: `${path}/_publish/${rid}`,
      log: 'Mock publish succeeded.',
      artifacts: [{ name: 'MockGame', size: 12_400_000, when: new Date().toISOString() }]
    };
  }
}
