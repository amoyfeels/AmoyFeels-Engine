<script lang="ts">
  // AddProjectButton — opens OS-native folder dialog via local host and registers the project.
  import { api } from '../state.svelte';

  let {
    onAdded,
    variant = 'primary',
    label = '+ Add Existing'
  }: {
    onAdded: () => void;
    variant?: 'primary' | 'secondary';
    label?: string;
  } = $props();

  let busy = $state(false);
  let confirmPath = $state('');
  let error = $state('');

  async function add(p: string, force: boolean): Promise<void> {
    busy = true;
    error = '';
    try {
      await api.addProject(p, force);
      confirmPath = '';
      onAdded();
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

  async function pickNative(): Promise<void> {
    busy = true;
    error = '';
    try {
      const r = await api.nativeBrowse();
      if (r.cancelled || !r.path) return;
      await add(r.path, false);
    } catch (e) {
      error = String(e instanceof Error ? e.message : e);
    } finally {
      busy = false;
    }
  }
</script>

<span class="wrap">
  <button class={variant === 'primary' ? 'primary' : 'secondary'} onclick={pickNative} disabled={busy}>{label}</button>
  {#if confirmPath}
    <span class="confirm">
      ⚠ <code>{confirmPath}</code> is not an AmoyFeels game project.
      <button class="primary" onclick={() => add(confirmPath, true)} disabled={busy}>Add anyway</button>
      <button onclick={() => (confirmPath = '')} disabled={busy}>Cancel</button>
    </span>
  {/if}
  {#if error}<span class="err">{error}</span>{/if}
</span>

<style>
  .wrap { display: inline-flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .secondary {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 8px;
    padding: 6px 12px; color: var(--txt); font-size: 12px; font-weight: 500; cursor: pointer;
  }
  .secondary:hover { border-color: var(--acc); color: var(--acc); }
  .confirm {
    display: inline-flex; align-items: center; gap: 8px;
    border: 1px solid var(--warn); border-radius: 8px; padding: 4px 10px;
    font-size: 12px;
  }
  .confirm code { color: var(--warn); word-break: break-all; }
  .err { color: var(--warn); font-size: 12px; }
</style>
