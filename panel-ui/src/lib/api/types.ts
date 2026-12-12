// API contract for the AmoyFeels Panel — engine-side truth lives in
// engine/tools/AmoyFeels.Panel (server) and engine/src/AmoyFeels.GameLink (game seam).
// Both realApi and mockApi implement exactly these shapes.

export interface Health {
  ok: boolean;
  version: string;
}

export interface GameLinkInfo {
  name: string;
  pid: number;
  port: number;
  token: string;
  startedAt: string;
}

export interface RendererStats {
  drawCalls: number;
  batches: number;
  sprites: number;
  textureBinds: number;
  vertices: number;
  indices: number;
}

export interface WorldStats {
  entities: number;
  bodies: number;
  particles: number;
}

export interface StatsSnapshot {
  fps: number;
  frameMs: number;
  renderer: RendererStats;
  world: WorldStats;
  memory: { managedBytes: number };
  game: { name: string; frame: number };
}

export interface Verb {
  name: string;
  help: string;
  usage: string;
}

export interface ConsoleResult {
  ok: boolean;
  output: string;
}

export interface LogEntry {
  seq: number;
  t: string;
  level: 'debug' | 'info' | 'warn' | 'error';
  msg: string;
}

export interface BuildArtifact {
  name: string;
  size: number;
  when: string;
}

export interface BuildStatus {
  artifacts?: BuildArtifact[];
  note?: string;
}

export interface SigningStatus {
  appleEnv: boolean;
  signingId: boolean;
}

export interface HelpEndpoint {
  method: string;
  path: string;
  description: string;
}

export interface HelpDoc {
  endpoints: HelpEndpoint[];
}

export interface FsEntry { name: string; isDir: boolean; isProject: boolean; }
export interface NativeBrowseResult { ok: boolean; path: string | null; cancelled: boolean; error?: string; }
export interface FsListing {
  ok: boolean; path: string; parent: string | null; entries: FsEntry[]; error?: string;
}

export interface AssetEntry {
  name: string;
  isDir: boolean;
  size: number;
  ext: string;
}

export interface AssetListing {
  ok: boolean;
  path: string;
  parent: string | null;
  entries: AssetEntry[];
  error?: string;
}

export interface TilemapSummary {
  ok: boolean;
  format: string;
  width: number;
  height: number;
  tileWidth: number;
  tileHeight: number;
  layers: string[];
  sample: number[][];
  error?: string;
}

export interface ProjectInfo {
  name: string;
  path: string;
  engineVersion: string;
  lastOpened: string | null;
}

export interface ProjectsState {
  projects: ProjectInfo[];
  roots: string[];
  active: string | null;
}

export type FieldKind = 'float' | 'int' | 'bool' | 'string' | 'vec2' | 'enum';

export interface FieldDesc {
  name: string;
  kind: FieldKind;
  value: string;
  writable: boolean;
}

export interface ComponentDesc {
  typeName: string;
  fields: FieldDesc[];
}

export interface EntityDesc {
  id: number;
  name: string;
  /** Parent entity id, or 0 for roots (flat list — the client builds the tree). */
  parent: number;
  components: ComponentDesc[];
}

export interface WorldData {
  seq: number;
  entities: EntityDesc[];
}


export interface SdkStatus {
  ok: boolean;
  hostRid: string;
  os: string;
  dotnetVersion: string | null;
  sdkRoot: string | null;
  versions: string[];
  feedPath: string | null;
  feedPackageCount: number;
  feedRegistered: boolean;
  registeredFeedPath: string | null;
  feedMatches: boolean;
  vulkanOk: boolean;
  vulkanStatus: string;
  aotToolchain: string | null;
}

export interface RunningGame {
  path: string;
  pid: number;
  alive: boolean;
  exitCode: number | null;
  startedAt: string;
  logs: string[];
}

export interface ShipResult {
  ok: boolean;
  exitCode: number;
  rid: string;
  hardened: boolean;
  outputDir: string;
  log: string;
  artifacts: BuildArtifact[];
  error?: string | null;
}

/** One interface, two implementations: realApi (HTTP/SSE) and mockApi (simulation). */
export interface Api {
  health(): Promise<Health>;
  games(): Promise<GameLinkInfo[]>;
  stats(port: number, token: string): Promise<StatsSnapshot>;
  /** Read-only framebuffer capture from the attached game (PNG bytes). */
  frame(port: number, token: string): Promise<Blob>;
  commands(port: number, token: string): Promise<Verb[]>;
  console(port: number, token: string, cmd: string): Promise<ConsoleResult>;
  /** SSE-style stream of stats snapshots (~250ms). Returns an unsubscribe fn. */
  streamStats(port: number, token: string, onData: (s: StatsSnapshot) => void): () => void;
  /** SSE-style stream of log entries. Returns an unsubscribe fn. */
  streamLogs(port: number, token: string, since: number, onData: (entries: LogEntry[]) => void): () => void;
  /** World introspection snapshot: entity tree + inspectable components. */
  world(port: number, token: string, since?: number): Promise<WorldData>;
  /** Write one inspector field (P2 write-back). Throws the server's error text on failure. */
  setField(port: number, token: string, entity: number, type: string, field: string, value: string): Promise<void>;
  /** Poll-based world stream (~500ms; /api/world has no SSE — polling is enough). Returns an unsubscribe fn. */
  streamWorld(port: number, token: string, onData: (w: WorldData) => void): () => void;
  buildStatus(): Promise<BuildStatus>;
  signing(): Promise<SigningStatus>;
  help(): Promise<HelpDoc>;
  projects(): Promise<ProjectsState>;
  /** Register a project folder (it becomes a scan root). Throws the server's error text on failure. */
  addProject(path: string, force?: boolean): Promise<ProjectInfo>;
  fsList(path: string): Promise<FsListing>;
  /** Lazy directory listing inside the active project. */
  assetsList(path: string): Promise<AssetListing>;
  /** Raw project file bytes for image/audio/text previews. */
  assetFile(path: string): Promise<Blob>;
  /** ATIL/CSV/TMX/Tiled JSON summary + a small tile sample. */
  assetTilemap(path: string): Promise<TilemapSummary>;
  nativeBrowse(): Promise<NativeBrowseResult>;
  /** Switch the active project (persisted server-side). */
  setActiveProject(path: string): Promise<void>;
  /** Live SDK installs, feed registration, Vulkan & AOT toolchain status. */
  sdkStatus(): Promise<SdkStatus>;
  /** Scaffold & register a new standalone AmoyFeels project. */
  createProject(name: string, parentDir: string, sdkVersion?: string): Promise<ProjectInfo>;
  /** Remove a project from the Hub list (does not delete files). */
  removeProject(path: string): Promise<void>;
  /** Launch `dotnet run` for a project from the Hub. */
  playProject(path: string): Promise<{ pid: number; path: string }>;
  /** Stop a Hub-launched project process. */
  stopProject(path: string): Promise<void>;
  /** Poll Hub-launched running game processes & log tails. */
  runningProjects(): Promise<RunningGame[]>;
  /** Open a project in OS folder / VS Code / Rider. */
  openProject(path: string, target: 'folder' | 'vscode' | 'rider'): Promise<void>;
  /** Update pinned AmoyFeels SDK version in the project's .csproj. */
  upgradeProjectSdk(path: string, version: string): Promise<string>;
  /** Publish a hardened NativeAOT build for a project. */
  shipProject(path: string, rid: string, hardened: boolean): Promise<ShipResult>;
}
