#!/usr/bin/env python3
"""md-mirror: publish agent-friendly Markdown alongside the DocFX HTML site.

Runs after `dotnet tool run docfx` + `pretty-links.sh`. Produces engine/_site/md/:
  - README.md, ARCHITECTURE.md, ROADMAP.md, and the customer guides (as-is)
  - API.md generated from the assemblies' XML documentation files

The point: HTML is for humans with browsers; Markdown is for agents. An AI can
fetch https://engine.amoyfeels.com/md/API.md and read the entire public API.

Usage:  python3 md_mirror.py            (builds the XML docs first)
"""
import pathlib, re, shutil, subprocess, sys
import xml.etree.ElementTree as ET

ENGINE = pathlib.Path(__file__).resolve().parents[1]      # engine/
REPO = ENGINE.parent
SITE = ENGINE / "_site" / "md"

# ---------------------------------------------------------------- build XML docs
def build_xml_docs() -> list[pathlib.Path]:
    for csproj in sorted((ENGINE / "src").glob("*/AmoyFeels.*.csproj")):
        if "DemoGame" in csproj.name:
            continue
        subprocess.run(["dotnet", "build", str(csproj), "-c", "Debug",
                        "-p:GenerateDocumentationFile=true", "-p:NoWarn=1591",
                        "-v", "q", "--nologo"], check=True,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    return sorted((ENGINE / "src").glob("*/bin/Debug/net10.0/AmoyFeels.*.xml"))

# ---------------------------------------------------------------- API.md
def text(el) -> str:
    if el is None:
        return ""
    return re.sub(r"\s+", " ", "".join(el.itertext())).strip()

def member_name(raw: str) -> str:
    """M:AmoyFeels.Jobs.JobSystem.Schedule(System.Action) -> Schedule(Action)"""
    kind, rest = raw[0], raw[2:]
    if "(" in rest:
        head, args = rest.split("(", 1)
        args = args.rstrip(")").split(",") if args.rstrip(")") else []
        args = [a.split(".")[-1] for a in args]
        tail = f"({', '.join(args)})"
    else:
        head, tail = rest, ""
    short = head.split(".")[-1]
    if kind == "T":
        return ""
    return f"`{short}{tail}`"

def gen_api_md(xml_files: list[pathlib.Path]) -> str:
    ns: dict[str, list[tuple[str, str, list[tuple[str, str]]]]] = {}
    for xf in xml_files:
        if not xf.exists():
            continue
        root = ET.parse(xf).getroot()
        for m in root.iter("member"):
            name = m.get("name", "")
            if not name.startswith("T:AmoyFeels."):
                continue
            full = name[2:]
            if "." not in full:
                continue
            nspace, tname = full.rsplit(".", 1)
            children = []
            for c in root.iter("member"):
                cn = c.get("name", "")
                if cn.startswith(("M:", "P:", "F:", "E:")) and cn[2:].startswith(full + "."):
                    children.append((member_name(cn), text(c.find("summary"))))
            ns.setdefault(nspace, []).append((tname, text(m.find("summary")), sorted(children)))

    out = ["# AmoyFeels Engine — API Reference (Markdown)",
           "",
           "> Machine-generated from the assemblies' XML doc comments — agents: this is the",
           "> authoritative, fetchable API surface. Regenerate with `engine/docfx/md-mirror.sh`.",
           ""]
    for nspace in sorted(ns):
        out.append(f"## {nspace}")
        out.append("")
        for tname, summary, children in sorted(ns[nspace]):
            out.append(f"### {tname}")
            if summary:
                out.append(summary)
            if children:
                out.append("")
                for sig, s in children:
                    line = f"- {sig}"
                    if s:
                        line += f" — {s}"
                    out.append(line)
            out.append("")
    return "\n".join(out)

# ---------------------------------------------------------------- mirror
def main() -> int:
    xml_files = build_xml_docs()
    if not xml_files:
        print("md-mirror: no XML docs produced", file=sys.stderr)
        return 1
    SITE.mkdir(parents=True, exist_ok=True)
    copies = {
        ENGINE / "README.md": "README.md",
        ENGINE / "ARCHITECTURE.md": "ARCHITECTURE.md",
        ENGINE / "ROADMAP.md": "ROADMAP.md",
    }
    for g in (ENGINE / "docs" / "customer").glob("*.md"):
        copies[g] = g.name
    for src, name in copies.items():
        shutil.copyfile(src, SITE / name)
    api = gen_api_md(xml_files)
    (SITE / "API.md").write_text(api)
    n_types = sum(1 for line in api.splitlines() if line.startswith("### "))
    print(f"md-mirror: {len(copies)} markdown docs + API.md ({n_types} types) -> {SITE.relative_to(ENGINE)}/")
    return 0

if __name__ == "__main__":
    sys.exit(main())
