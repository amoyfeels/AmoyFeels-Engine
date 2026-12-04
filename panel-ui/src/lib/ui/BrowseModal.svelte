<script lang="ts">
  // BrowseModal — server-backed folder picker for "Add project".
  // The panel host lists directories (GET /api/fs/list) and flags folders that
  // are AmoyFeels projects, so nobody has to type absolute paths.
  import { api } from '../state.svelte';
  import type { FsListing } from '../api/types';

  let {
    open,
    onAdded,
    onClose
  }: { open: boolean; onAdded: () => void; onClose: () => void } = $props();

  let path = $state('');
  let listing: FsListing | null = $state(null);
  let error = $state('');
  let loading = $state(false);
  let confirmPath = $state('');
  let busy = $state(false);

  async function load(p: string): Promise<void> {
    loading = true;
    error = '';
    try {
      listing = await api.fsList(p);
      path = listing.path;
    } catch (e) {
      error = String(e instanceof Error ? e.message : e);
    } finally {
      loading = false;
    }
  }

  $effect(() => {
    if (open && !listing && !loading && !error) void load('');
  });

  function enter(name: string): void {
    void load(path.replace(/\/+$/, '') + '/' + name);
  }

  // Selecting a folder IS the add action. A folder that is not an AmoyFeels
  // game project gets a prompt instead of a dead-end error (user-requested UX).
  async function add(p: string, force: boolean): Promise<void> {
    busy = true;
    error = '';
    try {
      await api.addProject(p, force);
      confirmPath = '';
      onAdded();
      onClose();
    } catch (e) {
      const msg = String(e instanceof Error ? e.message : e);
      if (!force && msg.includes('not an AmoyFeels project')) confirmPath = p;
      else {
        error = msg;
        confirmPath = '';
      }
    } finally {
      busy = false;
    }
  }
</script>

{#if open}
  <div
    class="overlay"
    role="presentation"
    onclick={(e) => {
      if (e.target === e.currentTarget) onClose();
    }}
  >
    <div class="modal" role="dialog" aria-label="Browse for a project folder">
      <h3>📁 Browse for a project folder</h3>
      <div class="pathbar">
        <button onclick={() => listing?.parent && load(listing.parent)} disabled={!listing?.parent}>
          ⬆ Up
        </button>
        <code>{path || '…'}</code>
      </div>
      <div class="list">
        {#if loading}<p class="dim">Loading…</p>{/if}
        {#if listing}
          {#each listing.entries as e (e.name)}
            <button class="row" onclick={() => enter(e.name)}>
              <span>📁 {e.name}</span>
              {#if e.isProject}<span class="badge">✓ AmoyFeels project</span>{/if}
            </button>
          {:else}
            <p class="dim">No subfolders here.</p>
          {/each}
        {/if}
        {#if error}<p class="err">{error}</p>{/if}
      </div>
      {#if confirmPath}
        <div class="confirm">
          <p>⚠ <code>{confirmPath}</code> is not an AmoyFeels game project.</p>
          <p class="dim">Add it anyway? (It is registered as a plain folder root — any AmoyFeels projects inside it up to 3 levels deep will still be discovered.)</p>
          <div class="actions">
            <button class="primary" onclick={() => add(confirmPath, true)} disabled={busy}>Add anyway</button>
            <button onclick={() => (confirmPath = '')} disabled={busy}>Cancel</button>
          </div>
        </div>
      {:else}
        <div class="actions">
          <button class="primary" onclick={() => add(path, false)} disabled={!listing || busy}>
            Add this project
          </button>
          <button onclick={onClose} disabled={busy}>Cancel</button>
        </div>
      {/if}
    </div>
  </div>
{/if}

<style>
  .overlay {
    position: fixed; inset: 0; background: rgba(4, 8, 16, 0.6);
    display: grid; place-items: center; z-index: 50;
  }
  .modal {
    width: min(560px, 92vw); background: var(--panel);
    border: 1px solid var(--line); border-radius: 12px; padding: 16px 18px;
  }
  h3 { margin: 0 0 12px; font-size: 15px; }
  .pathbar { display: flex; gap: 8px; align-items: center; margin-bottom: 10px; }
  .pathbar code {
    flex: 1; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
    color: var(--acc); font-size: 12px;
  }
  .list {
    min-height: 180px; max-height: 320px; overflow: auto;
    border: 1px solid var(--line); border-radius: 8px; padding: 6px;
    background: var(--panel2);
  }
  .row {
    display: flex; width: 100%; justify-content: space-between; align-items: center;
    background: none; border: none; color: var(--txt); padding: 7px 10px;
    border-radius: 6px; cursor: pointer; font-size: 12.5px; text-align: left;
  }
  .row:hover { background: var(--panel); }
  .badge {
    color: var(--acc); border: 1px solid var(--acc); border-radius: 12px;
    padding: 1px 8px; font-size: 10.5px;
  }
  .actions { display: flex; gap: 8px; justify-content: flex-end; margin-top: 12px; }
  .confirm {
    border: 1px solid var(--warn); border-radius: 8px; padding: 10px 12px; margin-top: 12px;
  }
  .confirm p { margin: 0 0 6px; font-size: 12.5px; }
  .confirm code { color: var(--warn); word-break: break-all; }
  .dim { color: var(--dim); font-size: 12px; padding: 8px; }
  .err { color: var(--warn); font-size: 12px; padding: 8px; }
</style>
