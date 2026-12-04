// Node smoke: the same Bootsharp ES module running outside the browser.
// Proves the CI/tooling use case: validate dialogue scripts with the real engine C#.
// NOTE: module namespaces are reached via the package's "./*" subpath export
// (the generated modules index re-exports nothing — see README findings).
import bootsharp from "story-wasm";
import { StoryApi } from "story-wasm/amoy-feels/spike/story-wasm";

const SAMPLE = `!start greet

@greet
Guard: Halt! Who goes there?
-> brave "Step forward"
-> flee "Back away"

@brave
Hero: A friend. Let me pass.
-> end

@flee
Guard: Coward! *laughs*
-> end

@end
Guard: Very well. Go on.`;

const t0 = performance.now();
await bootsharp.boot();
const bootMs = performance.now() - t0;

const parsed = StoryApi.parse(SAMPLE);
console.log(`boot: ${bootMs.toFixed(0)} ms`);
console.log(`parse ok=${parsed.ok} nodes=${parsed.nodes.length} start="${parsed.startNode}"`);
for (const n of parsed.nodes) {
    const links = n.links.map(l => l.isChoice ? `"${l.label}"->${l.target}` : `->${l.target}`).join(" ");
    console.log(`  @${n.id}  ${n.speaker ? n.speaker + ": " : ""}${n.text}  ${links}`);
}

const bad = StoryApi.parse("@a\nHello\n-> missing");
console.log(`negative case: ok=${bad.ok} errors=${JSON.stringify(bad.errors)}`);

const play = StoryApi.playSmoke(SAMPLE);
console.log(`playSmoke: visible="${play.visibleText}" fullyRevealed=${play.fullyRevealed} finished=${play.finished}`);

if (!parsed.ok || parsed.nodes.length !== 4 || bad.ok || !play.ok) {
    console.error("SMOKE FAILED");
    process.exit(1);
}
console.log("StoryWasmSmoke OK");
