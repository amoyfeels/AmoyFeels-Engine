<script lang="ts">
  // ProjectFilesPanel — lazy project file tree (dockable left/bottom panel).
  import { untrack } from 'svelte';
  import { api, openWorkspacePanel, ui } from '../state.svelte';
  import type { AssetEntry } from '../api/types';

  interface Row {
    path: string;
    name: string;
    isDir: boolean;
    ext: string;
    size: number;
    depth: number;
  }

  let rootEntries = $state<AssetEntry[]>([]);
  let children = $state<Record<string, AssetEntry[]>>({});
  let expanded = $state<Set<string>>(new Set());
  let loadingDirs = $state<Set<string>>(new Set());
  let treeError = $state('');
  let treeLoading = $state(false);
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

  async function loadDir(path: string, force = false): Promise<void> {
    if (!force && path !== '' && children[path]) return;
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

  function pickFile(row: Row): void {
    ui.selectedAsset = { path: row.path, name: row.name, ext: row.ext, size: row.size };
    openWorkspacePanel('preview');
  }

  function refreshAll(): void {
    children = {};
    void loadDir('', true);
    for (const dir of expanded) void loadDir(dir, true);
  }

  $effect(() => {
    const project = ui.activeProjectPath;
    if (project === lastProject) return;
    lastProject = project;
    untrack(() => {
      rootEntries = [];
      children = {};
      expanded = new Set();
      treeError = '';
      ui.selectedAsset = null;
      if (project) void loadDir('', true);
    });
  });
</script>

<div class="files">
  <div class="bar">
    <span class="title">{ui.projects.find(p => p.path === ui.activeProjectPath)?.name ?? 'No project'}</span>
    <button class="mini" onclick={refreshAll} disabled={!ui.activeProjectPath || treeLoading}>↻</button>
  </div>

  {#if !ui.activeProjectPath}
    <p class="empty">Select or create a project in the <b>Projects</b> tab to browse its files.</p>
  {:else if treeLoading && rootEntries.length === 0}
    <p class="empty">Loading project files…</p>
  {:else if treeError && rootEntries.length === 0}
    <p class="err">{treeError}</p>
  {:else if rootEntries.length === 0}
    <p class="empty">No files found in project.</p>
  {:else}
    {#if treeError}<p class="err">{treeError}</p>{/if}
    <div class="tree">
      {#each rows as row (row.path)}
        <button
          class="row"
          class:selected={ui.selectedAsset?.path === row.path}
          style="padding-left: {8 + row.depth * 14}px"
          onclick={() => (row.isDir ? toggleDir(row.path) : pickFile(row))}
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
</div>

<style>
  .files { display: flex; flex-direction: column; height: 100%; min-height: 0; }
  .bar {
    display: flex; align-items: center; justify-content: space-between; gap: 6px;
    padding: 5px 8px; border-bottom: 1px solid var(--line); background: var(--panel);
  }
  .title {
    font-size: 11px; color: var(--dim); font-weight: 600;
    overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
  }
  .mini {
    background: none; border: 1px solid var(--line); border-radius: 5px;
    padding: 1px 6px; font-size: 11px; color: var(--dim);
  }
  .tree { flex: 1; overflow: auto; padding: 4px 0; }
  .row {
    display: flex; align-items: center; gap: 6px; width: 100%;
    background: none; border: none; border-radius: 0;
    padding: 3px 8px; color: var(--txt); text-align: left; font-size: 12px;
    white-space: nowrap;
  }
  .row:hover { background: var(--panel2); color: var(--txt); }
  .row.selected { background: color-mix(in srgb, var(--acc) 18%, transparent); color: var(--acc); }
  .tri { width: 12px; flex: none; color: var(--dim); font-size: 9px; }
  .name { overflow: hidden; text-overflow: ellipsis; }
  .meta { margin-left: auto; color: var(--dim); font-family: var(--mono); font-size: 9.5px; }
  .empty { color: var(--dim); padding: 12px; font-size: 11.5px; }
  .err { color: var(--bad); padding: 10px 12px; font-size: 11.5px; overflow-wrap: anywhere; }
</style>
