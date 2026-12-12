// realApi — talks to the AmoyFeels.Panel server (ASP.NET Core tool).
// Auth: Authorization: Bearer <panel token> on fetches. EventSource cannot send
// headers, so SSE endpoints also accept ?ptoken=<panel token> (query form).
import type {
  Api, AssetListing, BuildStatus, ConsoleResult, FsListing, GameLinkInfo, Health, HelpDoc,
  LogEntry, NativeBrowseResult, ProjectInfo, ProjectsState, RunningGame, SdkStatus, ShipResult, SigningStatus, StatsSnapshot, TilemapSummary, Verb, WorldData
} from './types';

async function parseJson<T>(res: Response, path: string): Promise<T> {
  // Never let an empty/garbage body surface as a raw browser JSON error.
  const text = await res.text();
  try {
    return JSON.parse(text) as T;
  } catch {
    throw new Error(
      `${path} -> empty or non-JSON response (HTTP ${res.status}). ` +
        'The panel server is likely an older build than this UI — restart the panel tool.'
    );
  }
}

export class RealApi implements Api {
  constructor(private panelToken: string) {}

  private async req<T>(path: string, init?: RequestInit): Promise<T> {
    const res = await fetch(path, {
      ...init,
      headers: {
        'Content-Type': 'application/json',
        Authorization: `Bearer ${this.panelToken}`,
        ...(init?.headers ?? {})
      }
    });
    if (!res.ok) throw new Error(`${path} -> HTTP ${res.status}`);
    return await parseJson<T>(res, path);
  }

  private sse(path: string, onMessage: (data: string) => void): () => void {
    const sep = path.includes('?') ? '&' : '?';
    const es = new EventSource(`${path}${sep}ptoken=${encodeURIComponent(this.panelToken)}`);
    es.onmessage = (ev: MessageEvent<string>) => onMessage(ev.data);
    return () => es.close();
  }

  health(): Promise<Health> {
    return this.req<Health>('/api/health');
  }

  games(): Promise<GameLinkInfo[]> {
    return this.req<GameLinkInfo[]>('/api/games');
  }

  stats(port: number, token: string): Promise<StatsSnapshot> {
    return this.req<StatsSnapshot>(`/api/stats?port=${port}&token=${encodeURIComponent(token)}`);
  }

  async frame(port: number, token: string): Promise<Blob> {
    const res = await fetch(`/api/frame?port=${port}&token=${encodeURIComponent(token)}`, {
      headers: { Authorization: `Bearer ${this.panelToken}` }
    });
    if (!res.ok) {
      let detail = `HTTP ${res.status}`;
      try {
        const body = await res.json() as { error?: string };
        if (body.error) detail = body.error;
      } catch {
        // non-JSON error body — keep the HTTP status
      }
      throw new Error(detail);
    }
    return await res.blob();
  }

  commands(port: number, token: string): Promise<Verb[]> {
    return this.req<{ verbs: Verb[] }>(`/api/commands?port=${port}&token=${encodeURIComponent(token)}`)
      .then(r => r.verbs);
  }

  console(port: number, token: string, cmd: string): Promise<ConsoleResult> {
    return this.req<ConsoleResult>(`/api/console?port=${port}&token=${encodeURIComponent(token)}`, {
      method: 'POST',
      body: JSON.stringify({ cmd })
    });
  }

  streamStats(port: number, token: string, onData: (s: StatsSnapshot) => void): () => void {
    return this.sse(
      `/api/stream/stats?port=${port}&token=${encodeURIComponent(token)}`,
      raw => onData(JSON.parse(raw) as StatsSnapshot)
    );
  }

  streamLogs(port: number, token: string, since: number, onData: (entries: LogEntry[]) => void): () => void {
    return this.sse(
      `/api/stream/logs?port=${port}&token=${encodeURIComponent(token)}&since=${since}`,
      raw => {
        const parsed = JSON.parse(raw) as { entries: Array<{ seq: number; t: number | string; level: LogEntry['level']; msg: string }> };
        onData(parsed.entries.map(e => ({
          ...e,
          t: typeof e.t === 'number' ? new Date(e.t).toLocaleTimeString() : String(e.t)
        })));
      }
    );
  }

  async world(port: number, token: string, since?: number): Promise<WorldData> {
    const s = since === undefined ? '' : `&since=${since}`;
    const raw = await this.req<{
      seq: number;
      entities?: Array<{
        id: number;
        name: string;
        parent: number;
        components?: Array<{ type?: string; typeName?: string; fields: WorldData['entities'][number]['components'][number]['fields'] }>;
      }>;
    }>(`/api/world?port=${port}&token=${encodeURIComponent(token)}${s}`);
    return {
      seq: raw.seq,
      entities: (raw.entities ?? []).map(e => ({
        ...e,
        components: (e.components ?? []).map(c => ({
          typeName: c.typeName ?? c.type ?? '',
          fields: c.fields ?? []
        }))
      }))
    };
  }

  async setField(port: number, token: string, entity: number, type: string, field: string, value: string): Promise<void> {
    // Surface the game's own error text (e.g. "field is not writable").
    const res = await fetch(`/api/world/field?port=${port}&token=${encodeURIComponent(token)}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ entity, type, field, value })
    });
    const body = await parseJson<{ ok: boolean; output?: string; error?: string }>(res, '/api/world/field');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
  }

  streamWorld(port: number, token: string, onData: (w: WorldData) => void): () => void {
    // P1: polling every 500ms — the world changes far slower than stats.
    let last = -1;
    let stopped = false;
    const tick = async (): Promise<void> => {
      try {
        const w = await this.world(port, token, last >= 0 ? last : undefined);
        if (!stopped && w.seq !== last) {
          last = w.seq;
          onData(w);
        }
      } catch {
        // game went away mid-poll — keep quiet, the next tick retries
      }
    };
    void tick();
    const id = setInterval(() => void tick(), 500);
    return () => {
      stopped = true;
      clearInterval(id);
    };
  }

  async buildStatus(): Promise<BuildStatus> {
    const raw = await this.req<{
      artifacts?: BuildStatus['artifacts'];
      publish?: Array<{ name: string; size: number; when?: string }>;
      installer?: Array<{ name: string; size: number; when?: string }>;
      note?: string;
    }>('/api/build/status');
    if (raw.artifacts) return raw;
    const merged = [...(raw.publish ?? []), ...(raw.installer ?? [])].map(a => ({
      name: a.name,
      size: a.size,
      when: a.when ?? ''
    }));
    return { artifacts: merged, note: raw.note };
  }

  signing(): Promise<SigningStatus> {
    return this.req<SigningStatus>('/api/build/signing');
  }

  async help(): Promise<HelpDoc> {
    const raw = await this.req<HelpDoc | Array<{ method: string; path: string; description?: string; note?: string }>>('/api/help');
    if (Array.isArray(raw)) {
      return {
        endpoints: raw.map(e => ({
          method: e.method,
          path: e.path,
          description: e.description ?? e.note ?? ''
        }))
      };
    }
    return raw;
  }

  projects(): Promise<ProjectsState> {
    return this.req<ProjectsState>('/api/projects');
  }

  async addProject(path: string, force = false): Promise<ProjectInfo> {
    // Surface the server's own error text (e.g. "not an AmoyFeels project").
    const res = await fetch('/api/projects', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ path, force })
    });
    const body = await parseJson<{ ok: boolean; project?: ProjectInfo; error?: string }>(res, '/api/projects');
    if (!res.ok || !body.ok || !body.project) throw new Error(body.error ?? `HTTP ${res.status}`);
    return body.project;
  }

  async fsList(path: string): Promise<FsListing> {
    // Surfacing the server's own error text, like addProject does.
    const res = await fetch(`/api/fs/list?path=${encodeURIComponent(path)}`, {
      headers: { Authorization: `Bearer ${this.panelToken}` }
    });
    const body = await parseJson<FsListing>(res, '/api/fs/list');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
    return body;
  }

  async assetsList(path: string): Promise<AssetListing> {
    const res = await fetch(`/api/assets/list?path=${encodeURIComponent(path)}`, {
      headers: { Authorization: `Bearer ${this.panelToken}` }
    });
    const body = await parseJson<AssetListing>(res, '/api/assets/list');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
    return body;
  }

  async assetFile(path: string): Promise<Blob> {
    const res = await fetch(`/api/assets/file?path=${encodeURIComponent(path)}`, {
      headers: { Authorization: `Bearer ${this.panelToken}` }
    });
    if (!res.ok) {
      let message = `HTTP ${res.status}`;
      try {
        const body = await parseJson<{ error?: string }>(res, '/api/assets/file');
        message = body.error ?? message;
      } catch {
        // keep the HTTP status message
      }
      throw new Error(message);
    }
    return await res.blob();
  }

  async assetTilemap(path: string): Promise<TilemapSummary> {
    const res = await fetch(`/api/assets/tilemap?path=${encodeURIComponent(path)}`, {
      headers: { Authorization: `Bearer ${this.panelToken}` }
    });
    const body = await parseJson<TilemapSummary>(res, '/api/assets/tilemap');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
    return body;
  }

  async nativeBrowse(): Promise<NativeBrowseResult> {
    // Opens the OS-native folder dialog via the local host (web pages cannot).
    const res = await fetch('/api/fs/native-browse', {
      method: 'POST',
      headers: { Authorization: `Bearer ${this.panelToken}` }
    });
    const body = await parseJson<NativeBrowseResult>(res, '/api/fs/native-browse');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
    return body;
  }

  async setActiveProject(path: string): Promise<void> {
    const res = await fetch('/api/projects/active', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ path })
    });
    const body = await parseJson<{ ok: boolean; error?: string }>(res, '/api/projects/active');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
  }

  sdkStatus(): Promise<SdkStatus> {
    return this.req<SdkStatus>('/api/sdk/status');
  }

  async createProject(name: string, parentDir: string, sdkVersion?: string): Promise<ProjectInfo> {
    const res = await fetch('/api/projects/create', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ name, parentDir, sdkVersion })
    });
    const body = await parseJson<{ ok: boolean; project?: ProjectInfo; error?: string }>(res, '/api/projects/create');
    if (!res.ok || !body.ok || !body.project) throw new Error(body.error ?? `HTTP ${res.status}`);
    return body.project;
  }

  async removeProject(path: string): Promise<void> {
    const res = await fetch('/api/projects/remove', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ path })
    });
    const body = await parseJson<{ ok: boolean; error?: string }>(res, '/api/projects/remove');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
  }

  async playProject(path: string): Promise<{ pid: number; path: string }> {
    const res = await fetch('/api/projects/play', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ path })
    });
    const body = await parseJson<{ ok: boolean; pid?: number; path?: string; error?: string }>(res, '/api/projects/play');
    if (!res.ok || !body.ok || body.pid === undefined) throw new Error(body.error ?? `HTTP ${res.status}`);
    return { pid: body.pid, path: body.path ?? path };
  }

  async stopProject(path: string): Promise<void> {
    const res = await fetch('/api/projects/stop', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ path })
    });
    const body = await parseJson<{ ok: boolean; error?: string }>(res, '/api/projects/stop');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
  }

  async runningProjects(): Promise<RunningGame[]> {
    const body = await this.req<{ ok: boolean; running: RunningGame[] }>('/api/projects/running');
    return body.running ?? [];
  }

  async openProject(path: string, target: 'folder' | 'vscode' | 'rider'): Promise<void> {
    const res = await fetch('/api/projects/open', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ path, target })
    });
    const body = await parseJson<{ ok: boolean; error?: string }>(res, '/api/projects/open');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
  }

  async upgradeProjectSdk(path: string, version: string): Promise<string> {
    const res = await fetch('/api/projects/upgrade-sdk', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ path, version })
    });
    const body = await parseJson<{ ok: boolean; engineVersion?: string; error?: string }>(res, '/api/projects/upgrade-sdk');
    if (!res.ok || !body.ok) throw new Error(body.error ?? `HTTP ${res.status}`);
    return body.engineVersion ?? version;
  }

  async shipProject(path: string, rid: string, hardened: boolean): Promise<ShipResult> {
    const res = await fetch('/api/build/ship', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${this.panelToken}` },
      body: JSON.stringify({ path, rid, hardened })
    });
    return await parseJson<ShipResult>(res, '/api/build/ship');
  }
}
