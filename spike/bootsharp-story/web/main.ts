import bootsharp from "story-wasm";
import { StoryApi } from "story-wasm/amoy-feels/spike/story-wasm";

const out = document.getElementById("out") as HTMLPreElement;
const src = document.getElementById("src") as HTMLTextAreaElement;

const t0 = performance.now();
await bootsharp.boot();
out.textContent = `WASM booted in ${(performance.now() - t0).toFixed(0)} ms — ready.`;

function show(label: string, data: unknown) {
    out.innerHTML = `<span class="ok">${label}</span>\n` + JSON.stringify(data, null, 2);
}

document.getElementById("parse")!.onclick = () => {
    const r = StoryApi.parse(src.value);
    show(r.ok ? "PARSE OK" : "PARSE FAILED", r);
};
document.getElementById("validate")!.onclick = () => {
    const r = StoryApi.validate(src.value);
    out.textContent = r.ok ? "✅ VALID" : "❌ INVALID\n" + r.errors.join("\n");
};
document.getElementById("play")!.onclick = () => {
    const r = StoryApi.playSmoke(src.value);
    show(r.ok ? `PLAY: visible text after 0.5s: "${r.visibleText}" (fullyRevealed=${r.fullyRevealed})` : "PLAY FAILED", r);
};
