<script lang="ts">
  // Hand-rolled canvas sparkline (no chart lib) — live history of one metric.
  let {
    values = [],
    color = 'var(--acc)',
    height = 56
  }: { values?: number[]; color?: string; height?: number } = $props();

  let canvas: HTMLCanvasElement | undefined = $state();
  const W = 280;

  $effect(() => {
    const c = canvas;
    const vals = values;
    if (!c) return;
    const ctx = c.getContext('2d');
    if (!ctx) return;
    ctx.clearRect(0, 0, W, height);
    if (vals.length < 2) return;
    const min = Math.min(...vals);
    const max = Math.max(...vals);
    const span = max - min || 1;
    const step = W / (vals.length - 1);
    const y = (v: number) => height - 4 - ((v - min) / span) * (height - 8);

    ctx.beginPath();
    ctx.moveTo(0, y(vals[0]!));
    for (let i = 1; i < vals.length; i++) ctx.lineTo(i * step, y(vals[i]!));
    ctx.strokeStyle = color;
    ctx.lineWidth = 1.5;
    ctx.stroke();

    ctx.lineTo(W, height);
    ctx.lineTo(0, height);
    ctx.closePath();
    const grad = ctx.createLinearGradient(0, 0, 0, height);
    grad.addColorStop(0, `${color}44`);
    grad.addColorStop(1, `${color}00`);
    ctx.fillStyle = grad;
    ctx.fill();
  });
</script>

<canvas bind:this={canvas} width={W} {height}></canvas>

<style>
  canvas { display: block; width: 100%; max-width: 280px; }
</style>
