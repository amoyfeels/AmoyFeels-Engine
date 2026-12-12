<script lang="ts">
  // AssetPreviewPanel — previews the file selected in Project Files (image, audio, tilemap, text).
  import { onDestroy, untrack } from 'svelte';
  import { api, ui } from '../state.svelte';
  import type { SelectedAsset } from '../state.svelte';
  import type { TilemapSummary } from '../api/types';

  const imageExts = new Set(['png', 'jpg', 'jpeg', 'gif', 'webp', 'bmp', 'svg']);
  const audioExts = new Set(['wav', 'ogg', 'mp3', 'opus']);
  const tilemapExts = new Set(['atil', 'csv', 'tmx', 'tmj', 'json']);
  const textExts = new Set([
    'txt', 'md', 'cs', 'csproj', 'props', 'targets', 'ts', 'js', 'svelte',
    'css', 'html', 'xml', 'csv', 'tmx', 'tmj', 'json', 'yml', 'yaml', 'sh', 'py', 'ini', 'toml'
  ]);

  let previewError = $state('');
  let previewLoading = $state(false);
  let previewKind = $state<'none' | 'image' | 'audio' | 'tilemap' | 'text' | 'binary'>('none');
  let previewUrl = $state<string | null>(null);
  let previewText = $state('');
  let tilemap = $state<TilemapSummary | null>(null);
  let previewSeq = 0;
  let lastPath: string | null = null;

  function clearPreviewUrl(): void {
    if (previewUrl) URL.revokeObjectURL(previewUrl);
    previewUrl = null;
  }

  async function showText(path: string, seq: number): Promise<void> {
    const blob = await api.assetFile(path);
    if (blob.size > 512 * 1024) throw new Error('File is larger than 512 KB for inline preview.');
    const text = await blob.text();
    if (seq !== previewSeq) return;
    previewText = text;
    previewKind = 'text';
  }

  async function loadAsset(asset: SelectedAsset): Promise<void> {
    const seq = ++previewSeq;
    previewError = '';
    previewLoading = true;
    previewText = '';
    tilemap = null;
    clearPreviewUrl();

    const ext = asset.ext.toLowerCase();
    try {
      if (imageExts.has(ext)) {
        const blob = await api.assetFile(asset.path);
        if (seq !== previewSeq) return;
        previewUrl = URL.createObjectURL(blob);
        previewKind = 'image';
      } else if (audioExts.has(ext)) {
        const blob = await api.assetFile(asset.path);
        if (seq !== previewSeq) return;
        previewUrl = URL.createObjectURL(blob);
        previewKind = 'audio';
      } else if (tilemapExts.has(ext)) {
        try {
          const summary = await api.assetTilemap(asset.path);
          if (seq !== previewSeq) return;
          tilemap = summary;
          previewKind = 'tilemap';
        } catch (e) {
          if (ext === 'json' || ext === 'tmj') {
            await showText(asset.path, seq);
          } else {
            throw e;
          }
        }
      } else if (textExts.has(ext)) {
        await showText(asset.path, seq);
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
    const asset = ui.selectedAsset;
    const key = asset ? `${ui.activeProjectPath ?? ''}::${asset.path}` : null;
    if (key === lastPath) return;
    lastPath = key;
    untrack(() => {
      if (!asset) {
        previewSeq++;
        previewKind = 'none';
        previewError = '';
        previewText = '';
        tilemap = null;
        clearPreviewUrl();
      } else {
        void loadAsset(asset);
      }
    });
  });

  onDestroy(() => {
    previewSeq++;
    clearPreviewUrl();
  });
</script>

<div class="preview">
  {#if ui.selectedAsset}
    <div class="head">
      <span class="mono path">{ui.selectedAsset.path}</span>
      <span class="meta">{ui.selectedAsset.ext.toUpperCase() || 'FILE'}</span>
    </div>
  {/if}

  <div class="body">
    {#if previewLoading}
      <p class="empty">Loading preview…</p>
    {:else if previewError}
      <p class="err">{previewError}</p>
    {:else if !ui.selectedAsset}
      <p class="empty">Click any file in <b>Project Files</b> to preview images, audio, tilemaps, or source code here.</p>
    {:else if previewKind === 'image' && previewUrl}
      <div class="media"><img src={previewUrl} alt={ui.selectedAsset.path} /></div>
    {:else if previewKind === 'audio' && previewUrl}
      <div class="audio"><audio controls src={previewUrl}></audio></div>
    {:else if previewKind === 'tilemap' && tilemap}
      <div class="tileinfo">
        <div class="facts">
          <span><b>{tilemap.format}</b></span>
          <span>{tilemap.width} × {tilemap.height} tiles</span>
          {#if tilemap.tileWidth > 0}<span>{tilemap.tileWidth} × {tilemap.tileHeight}px</span>{/if}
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
      <p class="empty">No inline preview for <code>.{ui.selectedAsset.ext || 'bin'}</code> files.</p>
    {/if}
  </div>
</div>

<style>
  .preview { display: flex; flex-direction: column; height: 100%; min-height: 0; }
  .head {
    display: flex; align-items: center; justify-content: space-between; gap: 10px;
    padding: 6px 12px; border-bottom: 1px solid var(--line); background: var(--panel);
  }
  .path { color: var(--txt); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .meta { color: var(--dim); font-size: 10px; font-weight: 600; letter-spacing: 0.05em; }
  .body { flex: 1; min-height: 0; overflow: auto; }
  .media { padding: 18px; display: grid; place-items: center; min-height: 100%; }
  .media img { max-width: 100%; max-height: 70vh; object-fit: contain; image-rendering: pixelated; }
  .audio { padding: 24px; }
  .audio audio { width: 100%; }
  .tileinfo { padding: 16px; }
  .facts { display: flex; flex-wrap: wrap; gap: 8px 18px; font-size: 12px; }
  .layers { color: var(--dim); font-size: 11px; margin-top: 4px; }
  .sample {
    display: grid; gap: 1px; width: max-content; margin-top: 12px; padding: 6px;
    background: var(--bg); border: 1px solid var(--line); border-radius: 6px;
  }
  .cell { width: 14px; height: 14px; border-radius: 2px; }
  .cell.empty { background: transparent; outline: 1px solid color-mix(in srgb, var(--line) 55%, transparent); }
  .hint { color: var(--dim); font-size: 10px; margin-top: 6px; }
  .text {
    margin: 0; padding: 12px 14px; white-space: pre-wrap; overflow-wrap: anywhere;
    font-family: var(--mono); font-size: 11.5px; line-height: 1.5;
  }
  .empty { color: var(--dim); padding: 18px; font-size: 12px; }
  .err { color: var(--bad); padding: 16px; font-size: 12px; overflow-wrap: anywhere; }
</style>
