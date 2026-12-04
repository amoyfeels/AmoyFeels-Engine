#!/usr/bin/env python3
"""md-mirror: publish the docs as Markdown at the SAME paths as the HTML site.

For every human page at engine.amoyfeels.com/<path>.html there is an agent page
at engine.amoyfeels.com/<path>.md. The extensionless URL also serves Markdown to
clients that send `Accept: text/markdown` (Caddy rewrite rule). /API.md is the
whole public API in one fetch.

Outputs (engine/_site/):
  index.md, articles/<GUIDE>.md, README.md, ARCHITECTURE.md, ROADMAP.md
  api/index.md, api/<Namespace>.md, api/<Type>.md   (1:1 with the HTML pages)
  API.md                                            (all-in-one)

Site build order:  dotnet tool run docfx && ./md-mirror.sh && ./pretty-links.sh
"""
import pathlib, re, shutil, subprocess, sys
import xml.etree.ElementTree as ET

ENGINE = pathlib.Path(__file__).resolve().parents[1]
SITE = ENGINE / "_site"

# ------------------------------------------------------------- build XML docs
def build_xml_docs() -> list[pathlib.Path]:
    for csproj in sorted((ENGINE / "src").glob("*/AmoyFeels.*.csproj")):
        if "DemoGame" in csproj.name:
            continue
        subprocess.run(["dotnet", "build", str(csproj), "-c", "Debug",
                        "-p:GenerateDocumentationFile=true", "-p:NoWarn=1591",
                        "-v", "q", "--nologo"], check=True,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    # MSBuild copies referenced assemblies' XML docs into consumers' bin dirs —
    # keep only each assembly's own copy (its path contains /<Assembly>/).
    seen: dict[str, pathlib.Path] = {}
    for p in sorted((ENGINE / "src").glob("*/bin/Debug/net10.0/AmoyFeels.*.xml")):
        if f"/{p.stem}/" in str(p) and p.stem not in seen:
            seen[p.stem] = p
    return sorted(seen.values())

# ------------------------------------------------------------- parse XML docs
def text(el) -> str:
    if el is None:
        return ""
    def walk(node) -> str:
        out = [node.text or ""]
        for child in node:
            ref = child.get("cref") or child.get("name")
            if child.tag in ("see", "paramref") and ref:
                short = ref.split(":")[-1].split("(")[0].split(".")[-1]
                out.append("`" + short + "`")
            else:
                out.append(walk(child))
            out.append(child.tail or "")
        return "".join(out)
    return re.sub(r"\s+", " ", walk(el)).strip()

def member_sig(raw: str) -> str:
    """M:AmoyFeels.Jobs.JobSystem.Schedule(System.Action) -> `Schedule(Action)`"""
    kind, rest = raw[0], raw[2:]
    if kind == "T":
        return ""
    if "(" in rest:
        head, args = rest.split("(", 1)
        args = args.rstrip(")").split(",") if args.rstrip(")") else []
        args = [a.split(".")[-1] for a in args]
        tail = f"({', '.join(args)})"
    else:
        head, tail = rest, ""
    return f"`{head.split('.')[-1]}{tail}`"

def parse_types() -> tuple[dict, dict]:
    types: dict[str, tuple[str, list]] = {}    # flat name -> (summary, members)
    members_of: dict[str, list] = {}
    xmls = build_xml_docs()
    for xf in xmls:
        root = ET.parse(xf).getroot()
        for m in root.iter("member"):
            name = m.get("name", "")
            if name.startswith("T:AmoyFeels."):
                types[name[2:]] = (text(m.find("summary")), [])
    for xf in xmls:
        root = ET.parse(xf).getroot()
        for m in root.iter("member"):
            name = m.get("name", "")
            if name[:2] in ("M:", "P:", "F:", "E:"):
                owner = name[2:].split("(")[0]
                owner = owner.rsplit(".", 1)[0] if "." in owner else owner
                if owner in types:
                    types[owner][1].append((member_sig(name), text(m.find("summary"))))
    for t in types:
        types[t] = (types[t][0], sorted(types[t][1]))
    return types, members_of

# ------------------------------------------------------------- link rewriting
def fix_links(body: str, place: str) -> str:
    """Map repo-relative markdown links onto the published site paths."""
    subs = {
        "root":     [(r"\]\(engine/docs/customer/", "](articles/"),
                     (r"\]\(docs/customer/", "](articles/"),
                     (r"\]\(\.\./docs/customer/", "](articles/"),
                     (r"\]\(engine/docfx/api/", "](api/"),
                     (r"\]\(docfx/api/", "](api/"),
                     (r"\]\(engine/docfx/", "]("),
                     (r"\]\(docfx/", "](")],
        "articles": [(r"\]\(\.\./docs/customer/", "]("),
                     (r"\]\(docs/customer/", "]("),
                     (r"\]\(\.\./docfx/api/", "](../api/"),
                     (r"\]\(\.\./docfx/", "](../")],
        "index":    [(r"\]\(\.\./docs/customer/", "](articles/"),
                     (r"\]\(\.\./docfx/api/", "](api/"),
                     (r"\]\(\.\./docfx/", "](")],
    }[place]
    for pat, rep in subs:
        body = re.sub(pat, rep, body)
    return body

def copy_md(src: pathlib.Path, dest: pathlib.Path, place: str) -> None:
    dest.parent.mkdir(parents=True, exist_ok=True)
    dest.write_text(fix_links(src.read_text(), place))

# ------------------------------------------------------------- API pages
NAV = ("> **AmoyFeels Engine** — a 2D game engine built on the "
       "[BRUTAL](https://github.com/ahwootech/BRUTAL) framework. "
       "[API index](index.md) · [entire API in one file](../API.md) · "
       "[Getting Started](../articles/GETTING-STARTED.md)\n")

NS_SET: set[str] = set()

def real_namespaces() -> set[str]:
    """Namespace declarations from the source — the ground truth that keeps nested
    types (Renderer.GpuVertex) from masquerading as namespaces (AmoyFeels.Render.Renderer)."""
    found: set[str] = set()
    for cs in (ENGINE / "src").glob("*/**/*.cs"):
        if "bin" in cs.parts or "obj" in cs.parts:
            continue
        for m in re.finditer(r"^namespace\s+([A-Za-z0-9_.]+)", cs.read_text(), re.M):
            found.add(m.group(1))
    return found

def ns_of(flat: str) -> str:
    best = ""
    for n in NS_SET:
        if (flat == n or flat.startswith(n + ".")) and len(n) > len(best):
            best = n
    return best or (flat.rsplit(".", 1)[0] if "." in flat else flat)

def type_pages(types: dict) -> dict[str, str]:
    pages: dict[str, list[str]] = {}
    nested: dict[str, list[str]] = {}
    for flat, (summary, members) in sorted(types.items()):
        parts = flat.split(".")
        # a nested type page (Renderer.GpuVertex) hangs off its parent page
        parent = None
        for i in range(len(parts) - 1, 0, -1):
            cand = ".".join(parts[:i])
            if cand in types:
                parent = cand
                break
        lines = [f"# {flat}", "", NAV, "",
                 f"**Namespace:** [{ns_of(flat)}]({ns_of(flat)}.md)", "",
                 summary or "*(no summary)*", ""]
        if members:
            lines += ["## Members", ""]
            for sig, s in members:
                line = f"- {sig}"
                if s:
                    line += f" — {s}"
                lines.append(line)
            lines.append("")
        if parent:
            lines += [f"Part of [{parent}]({parent}.md).", ""]
        pages[flat] = "\n".join(lines)
        if parent:
            nested.setdefault(parent, []).append(flat)
    for parent, kids in nested.items():
        section = ["## Nested types", ""]
        for k in kids:
            section.append(f"- [{k}]({k}.md)")
        section.append("")
        pages[parent] = pages[parent].rstrip() + "\n\n" + "\n".join(section) + "\n"
    return pages

def ns_pages(types: dict) -> dict[str, str]:
    by_ns: dict[str, list[str]] = {}
    for flat in types:
        by_ns.setdefault(ns_of(flat), []).append(flat)
    pages = {}
    for ns, names in sorted(by_ns.items()):
        top = sorted(n for n in names if n.startswith(ns + ".") and "." not in n[len(ns) + 1:])
        lines = [f"# Namespace {ns}", "", NAV, "",
                 f"{len(names)} documented types in this namespace.", ""]
        for n in sorted(set(top)):
            summary = types[n][0]
            line = f"- [{n}]({n}.md)"
            if summary:
                line += f" — {summary}"
            lines.append(line)
        lines.append("")
        lines += ["## Other namespaces", "",
                  ", ".join(f"[{n}]({n}.md)" for n in sorted(by_ns) if n != ns), ""]
        pages[ns] = "\n".join(lines)
    return pages

def all_in_one(types: dict) -> str:
    out = ["# AmoyFeels Engine — API Reference (Markdown)", "",
           "> Machine-generated from the assemblies' XML doc comments. **This file is the",
           "> entire public API in one fetch** — prefer it to paging. Per-type pages live at",
           "> their HTML twins' paths (`/api/<Type>.md`) and every URL also serves Markdown",
           "> to requests with `Accept: text/markdown`. New here? "
           "[Getting Started](articles/GETTING-STARTED.md) · "
           "[API index](api/index.md) · [README](README.md).",
           "> Regenerate with `engine/docfx/md-mirror.sh`.", ""]
    by_ns: dict[str, list[str]] = {}
    for flat in types:
        by_ns.setdefault(ns_of(flat), []).append(flat)
    for ns in sorted(by_ns):
        out.append(f"## {ns}")
        out.append("")
        for flat in sorted(by_ns[ns]):
            summary, members = types[flat]
            out.append(f"### {flat}")
            if summary:
                out.append(summary)
            if members:
                out.append("")
                for sig, s in members:
                    line = f"- {sig}"
                    if s:
                        line += f" — {s}"
                    out.append(line)
            out.append("")
    return "\n".join(out)

# ------------------------------------------------------------- main
def main() -> int:
    global NS_SET
    NS_SET = real_namespaces()
    types, _ = parse_types()
    if not types:
        print("md-mirror: no XML docs found", file=sys.stderr)
        return 1
    (SITE / "api").mkdir(parents=True, exist_ok=True)
    (SITE / "articles").mkdir(parents=True, exist_ok=True)

    # hand-written pages at the HTML pages' paths
    copy_md(ENGINE / "docfx" / "index.md", SITE / "index.md", "index")
    for g in (ENGINE / "docs" / "customer").glob("*.md"):
        copy_md(g, SITE / "articles" / g.name, "articles")
    for name in ("README.md", "ARCHITECTURE.md", "ROADMAP.md"):
        copy_md(ENGINE / name, SITE / name, "root")

    # generated API pages, 1:1 with the HTML pages (plus nested types) —
    # assembled fully in memory, then written, so re-runs are idempotent.
    final: dict[str, str] = {}
    pages = type_pages(types)
    for flat, body in pages.items():
        final[f"api/{flat}.md"] = body
    for ns, body in ns_pages(types).items():
        key = f"api/{ns}.md"
        if key in final:   # a type shares this name (e.g. type + namespace Input)
            final[key] = final[key].rstrip() + "\n\n---\n\n" + body
        else:
            final[key] = body
    index = ["# AmoyFeels Engine — API index", "", NAV, "",
             "All namespaces below. **Agents:** this page and every type page have Markdown",
             "twins at the same paths — append `.md` or send `Accept: text/markdown`.", "",
             "New to the engine? [Getting Started](../articles/GETTING-STARTED.md) · "
             "[README](../README.md) · [entire API in one file](../API.md).", "",
             "Namespaces:", ""]
    by_ns: dict[str, int] = {}
    for flat in types:
        by_ns[ns_of(flat)] = by_ns.get(ns_of(flat), 0) + 1
    for ns in sorted(by_ns):
        index.append(f"- [{ns}]({ns}.md) — {by_ns[ns]} types")
    index.append("")
    final["api/index.md"] = "\n".join(index)
    final["API.md"] = all_in_one(types)
    # agent-discovery files (the "how does an AI know to navigate?" layer)
    base = "https://engine.amoyfeels.com"
    llms = [
        "# AmoyFeels Engine", "",
        "> Open-source 2D game engine (C# / .NET 10, NativeAOT-safe) built on the BRUTAL",
        "> framework. This site is the documentation. **Every page has a Markdown twin at",
        "> the same path** — append `.md` or send `Accept: text/markdown`. The entire API is",
        "> one fetch: " + base + "/API.md (or /llms-full.txt for guides + API together).", "",
        "## Entry points", "",
        f"- [Getting Started]({base}/articles/GETTING-STARTED.md) — build and run your first game",
        f"- [README]({base}/README.md) — what the engine is and its package list",
        f"- [API index]({base}/api/index.md) — every namespace",
        f"- [Entire API in one file]({base}/API.md)",
        f"- [Support matrix]({base}/articles/SUPPORT-MATRIX.md) — platforms, art styles, limits",
        "",
        "## Namespaces", "",
    ]
    by_ns: dict[str, int] = {}
    for flat in types:
        by_ns[ns_of(flat)] = by_ns.get(ns_of(flat), 0) + 1
    for ns in sorted(by_ns):
        llms.append(f"- [{ns}]({base}/api/{ns}.md) — {by_ns[ns]} types")
    llms.append("")
    final["llms.txt"] = "\n".join(llms)
    guides = []
    for g in sorted((ENGINE / "docs" / "customer").glob("*.md")):
        guides.append(fix_links(g.read_text(), "articles"))
    final["llms-full.txt"] = "\n\n".join(
        [fix_links((ENGINE / "README.md").read_text(), "root")] + guides +
        [final["API.md"]])
    final["robots.txt"] = ("User-agent: *\nAllow: /\n\n"
                          "# Agents: start at /llms.txt — every page has a Markdown twin"
                          " (.md) and content negotiation via Accept: text/markdown.\n")

    for rel, body in final.items():
        (SITE / rel).parent.mkdir(parents=True, exist_ok=True)
        (SITE / rel).write_text(body)
    for stale in (SITE / "api").glob("*.md"):   # drop pages of removed types
        if f"api/{stale.name}" not in final:
            stale.unlink()

    stale = SITE / "md"
    if stale.exists():
        shutil.rmtree(stale)
    n_html = len(list((SITE / "api").glob("*.html")))
    n_md = len(list((SITE / "api").glob("*.md")))
    print(f"md-mirror: {len(types)} type pages, {n_md} md vs {n_html} html in api/, "
          f"guides + index + API.md -> {SITE}")
    return 0

if __name__ == "__main__":
    sys.exit(main())
