<script lang="ts">
  // AssetsScreen — lazy project file tree + previews (P3).
  import { onDestroy, untrack } from 'svelte';
  import { api, ui } from '../state.svelte';
  import type { AssetEntry, TilemapSummary } from '../api/types';

  interface Row {
    path: string;
    name: string;
    isDir: boolean;
    ext: string;
    size: number;
    depth: number;
  }

  const imageExts = new Set(['png', 'jpg', 'jpeg', 'gif', 'webp', 'bmp', 'svg']);
  const audioExts = new Set(['wav', 'ogg', 'mp3', 'opus']);
  const tilemapExts = new Set(['atil', 'csv', 'tmx', 'tmj', 'json']);
  const textExts = new Set(['txt', 'md', 'cs', 'ts', 'js', 'svelte', 'css', 'html', 'xml', 'csv', 'tmx', 'tmj', 'json']);

  let rootEntries = $state<AssetEntry[]>([]);
  let children = $state<Record<string, AssetEntry[]>>({});
  let expanded = $state<Set<string>>(new Set());
  let loadingDirs = $state<Set<string>>(new Set());
  let selected = $state<string | null>(null);
  let treeError = $state('');
  let previewError = $state('');
  let treeLoading = $state(false);
  let previewLoading = $state(false);
  let previewKind = $state<'none' | 'image' | 'audio' | 'tilemap' | 'text' | 'binary'>('none');
  let previewUrl = $state<string | null>(null);
  let previewText = $state('');
  let tilemap = $state<TilemapSummary | null>(null);
  let previewSeq = 0;
  let lastProject: string | null | undefined;

  const rows = $derived.by(() => {
    const out: Row[] = [];
    const walk = (entries: AssetEntry[], parent: string, depth: number): void => {
      for (const entry of entries) {
        const path = parent ? `${parent}/${entry.name}` : entry.name;
        out.push({ path, name: entry.name, isDir: entry.isDir, ext: entry.ext, size: entry.size, depth });
        if (entry.isDir && expanded.has(path)) walk(children[path] ?? [], path, depth + 1);
      }
    };
    walk(rootEntries, '', 0);
    return out;
  });

  function formatSize(bytes: number): string {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  function setDirLoading(path: string, on: boolean): void {
    const next = new Set(loadingDirs);
    if (on) next.add(path);
    else next.delete(path);
    loadingDirs = next;
  }

  async function loadDir(path: string): Promise<void> {
    if (path !== '' && children[path]) return;
    if (path === '') treeLoading = true;
    setDirLoading(path, true);
    try {
      const listing = await api.assetsList(path);
      if (path === '') rootEntries = listing.entries;
      else children = { ...children, [path]: listing.entries };
      treeError = '';
    } catch (e) {
      treeError = e instanceof Error ? e.message : String(e);
    } finally {
      if (path === '') treeLoading = false;
      setDirLoading(path, false);
    }
  }

  function toggleDir(path: string): void {
    const next = new Set(expanded);
    if (next.has(path)) next.delete(path);
    else {
      next.add(path);
      void loadDir(path);
    }
    expanded = next;
  }

  function clearPreviewUrl(): void {
    if (previewUrl) URL.revokeObjectURL(previewUrl);
    previewUrl = null;
  }

  function reset(): void {
    previewSeq++;
    rootEntries = [];
    children = {};
    expanded = new Set();
    selected = null;
    treeError = '';
    previewError = '';
    previewKind = 'none';
    previewText = '';
    tilemap = null;
    clearPreviewUrl();
  }

  async function showText(path: string, seq: number): Promise<void> {
    const blob = await api.assetFile(path);
    if (blob.size > 512 * 1024) throw new Error('file is too large for an inline text preview');
    const text = await blob.text();
    if (seq !== previewSeq) return;
    previewText = text;
    previewKind = 'text';
  }

  async function selectFile(row: Row): Promise<void> {
    const seq = ++previewSeq;
    selected = row.path;
    previewError = '';
    previewLoading = true;
    previewText = '';
    tilemap = null;
    clearPreviewUrl();

    try {
      if (imageExts.has(row.ext)) {
        const blob = await api.assetFile(row.path);
        if (seq !== previewSeq) return;
        previewUrl = URL.createObjectURL(blob);
        previewKind = 'image';
      } else if (audioExts.has(row.ext)) {
        const blob = await api.assetFile(row.path);
        if (seq !== previewSeq) return;
        previewUrl = URL.createObjectURL(blob);
        previewKind = 'audio';
      } else if (tilemapExts.has(row.ext)) {
        try {
          const summary = await api.assetTilemap(row.path);
          if (seq !== previewSeq) return;
          tilemap = summary;
          previewKind = 'tilemap';
        } catch (e) {
          // .json/.tmj may be ordinary JSON rather than a Tiled map.
          if (row.ext === 'json' || row.ext === 'tmj') {
            await showText(row.path, seq);
          } else {
            throw e;
          }
        }
      } else if (textExts.has(row.ext)) {
        await showText(row.path, seq);
      } else {
        previewKind = 'binary';
      }
    } catch (e) {
      if (seq === previewSeq) previewError = e instanceof Error ? e.message : String(e);
    } finally {
      if (seq === previewSeq) previewLoading = false;
    }
  }

  $effect(() => {
    const project = ui.activeProjectPath;
    if (project === lastProject) return;
    lastProject = project;
    untrack(() => {
      reset();
      if (project) void loadDir('');
    });
  });

  onDestroy(() => {
    previewSeq++;
    clearPreviewUrl();
  });
</script>

<div class="assets">
  <aside class="pane">
    <div class="panehead">
      <span>Project files</span>
      <button class="refresh" onclick={() => void loadDir('')} disabled={!ui.activeProjectPath || treeLoading}>Refresh</button>
    </div>
    {#if !ui.activeProjectPath}
      <p class="empty">No active project. Add or select one from the Project menu.</p>
    {:else if treeLoading && rootEntries.length === 0}
      <p class="empty">Loading project files…</p>
    {:else if treeError && rootEntries.length === 0}
      <p class="err">{treeError}</p>
    {:else if rootEntries.length === 0}
      <p class="empty">This project has no files to show.</p>
    {:else}
      {#if treeError}<p class="err">{treeError}</p>{/if}
      <div class="tree">
        {#each rows as row (row.path)}
          <button
            class="row"
            class:selected={selected === row.path}
            style="padding-left: {8 + row.depth * 14}px"
            onclick={() => (row.isDir ? toggleDir(row.path) : void selectFile(row))}
          >
            <span class="tri">{row.isDir ? (expanded.has(row.path) ? '▼' : '▶') : '·'}</span>
            <span class="name">{row.name}</span>
            {#if row.isDir && loadingDirs.has(row.path)}
              <span class="meta">…</span>
            {:else if !row.isDir}
              <span class="meta">{formatSize(row.size)}</span>
            {/if}
          </button>
        {/each}
      </div>
    {/if}
  </aside>

  <section class="pane preview">
    <div class="panehead">
      <span>Preview</span>
      {#if selected}<span class="path">{selected}</span>{/if}
    </div>
    {#if previewLoading}
      <p class="empty">Loading preview…</p>
    {:else if previewError}
      <p class="err">{previewError}</p>
    {:else if !selected}
      <p class="empty">Select a file to preview it.</p>
    {:else if previewKind === 'image' && previewUrl}
      <div class="media"><img src={previewUrl} alt={selected} /></div>
    {:else if previewKind === 'audio' && previewUrl}
      <div class="audio"><audio controls src={previewUrl}></audio></div>
    {:else if previewKind === 'tilemap' && tilemap}
      <div class="tileinfo">
        <div class="facts">
          <span><b>{tilemap.format}</b></span>
          <span>{tilemap.width} × {tilemap.height} tiles</span>
          {#if tilemap.tileWidth > 0}<span>{tilemap.tileWidth} × {tilemap.tileHeight}px tiles</span>{/if}
          <span>{tilemap.layers.length} layer{tilemap.layers.length === 1 ? '' : 's'}</span>
        </div>
        <p class="layers">{tilemap.layers.join(' · ')}</p>
        {#if tilemap.sample.length > 0}
          <div class="sample" style="grid-template-columns: repeat({tilemap.sample[0]?.length ?? 0}, 14px)">
            {#each tilemap.sample as row, y (y)}
              {#each row as cell, x (x)}
                <span
                  class="cell"
                  class:empty={cell < 0}
                  style={cell < 0 ? '' : `background: hsl(${(cell * 47) % 360} 62% 46%)`}
                  title={`(${x}, ${y}) tile ${cell}`}
                ></span>
              {/each}
            {/each}
          </div>
          <p class="hint">top-left {tilemap.sample[0]?.length ?? 0} × {tilemap.sample.length} sample</p>
        {/if}
      </div>
    {:else if previewKind === 'text'}
      <pre class="text">{previewText}</pre>
    {:else}
      <p class="empty">No inline preview for this file type.</p>
    {/if}
  </section>
</div>

<style>
  .assets {
    display: grid;
    grid-template-columns: minmax(240px, 340px) minmax(0, 1fr);
    gap: 14px;
    height: calc(100vh - 130px);
    min-height: 0;
  }
  .pane {
    background: var(--panel);
    border: 1px solid var(--line);
    border-radius: var(--radius-sm);
    display: flex;
    flex-direction: column;
    min-height: 0;
    overflow: hidden;
  }
  .panehead {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    padding: 7px 10px;
    border-bottom: 1px solid var(--line);
    font-size: 10.5px;
    text-transform: uppercase;
    letter-spacing: .6px;
    color: var(--acc);
  }
  .path {
    color: var(--dim);
    font-family: var(--mono);
    font-size: 10px;
    text-transform: none;
    letter-spacing: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
  .refresh {
    background: none;
    border: 1px solid var(--line);
    border-radius: 6px;
    color: var(--dim);
    font-size: 10px;
    padding: 2px 8px;
    cursor: pointer;
  }
  .refresh:disabled { opacity: .45; cursor: default; }
  .tree { overflow: auto; padding: 4px 0; }
  .row {
    display: flex;
    align-items: center;
    gap: 6px;
    width: 100%;
    background: none;
    border: none;
    border-radius: 0;
    padding: 3px 8px;
    color: var(--txt);
    text-align: left;
    font-size: 12px;
    cursor: pointer;
    white-space: nowrap;
  }
  .row:hover { background: var(--panel2); }
  .row.selected { background: color-mix(in srgb, var(--acc) 18%, transparent); color: var(--acc); }
  .tri { width: 12px; flex: none; color: var(--dim); font-size: 9px; }
  .name { overflow: hidden; text-overflow: ellipsis; }
  .meta { margin-left: auto; color: var(--dim); font-family: var(--mono); font-size: 9.5px; }
  .preview { overflow: auto; }
  .media { padding: 16px; display: grid; place-items: center; min-height: 0; }
  .media img { max-width: 100%; max-height: calc(100vh - 230px); object-fit: contain; image-rendering: pixelated; }
  .audio { padding: 24px; }
  .audio audio { width: 100%; }
  .tileinfo { padding: 16px; }
  .facts { display: flex; flex-wrap: wrap; gap: 8px 18px; font-size: 12px; }
  .layers { color: var(--dim); font-size: 11px; }
  .sample {
    display: grid;
    gap: 1px;
    width: max-content;
    margin-top: 12px;
    padding: 6px;
    background: var(--bg);
    border: 1px solid var(--line);
    border-radius: 6px;
  }
  .cell { width: 14px; height: 14px; border-radius: 2px; }
  .cell.empty { background: transparent; outline: 1px solid color-mix(in srgb, var(--line) 55%, transparent); }
  .hint { color: var(--dim); font-size: 10px; }
  .text {
    margin: 0;
    padding: 14px;
    overflow: auto;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
    font-family: var(--mono);
    font-size: 11px;
  }
  .empty { color: var(--dim); padding: 14px; font-size: 12px; }
  .err { color: var(--bad); padding: 14px; font-size: 12px; overflow-wrap: anywhere; }
  @media (max-width: 900px) {
    .assets { grid-template-columns: 1fr; height: auto; }
    .pane { min-height: 240px; }
  }
</style>