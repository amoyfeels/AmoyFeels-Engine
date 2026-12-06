#!/usr/bin/env python3
"""Phase-2 flatten sweep (one-shot, idempotent):
- using AmoyFeels.<Flattened>...  -> using AmoyFeels;   (deduped)
- namespace AmoyFeels.<Flattened>...;  -> namespace AmoyFeels;   (runtime projects only)
- qualified refs AmoyFeels.<Flattened>.  -> AmoyFeels.   (never .csproj strings; UI/Editor preserved)
Keeps: AmoyFeels.UI (surface exception), AmoyFeels.Editor.*, AmoyFeels.Generator*,
       example/test namespaces (DemoGame/Examples/Panel handled by the rehome step).
"""
import re, os, sys

ROOT = '/Users/restush/AmoyFeelsEngine'
FLATTEN = {'Animate','Assets','Audio','CrashLog','Ecs','Feel','GameLink','Input','Jobs',
           'Net','Numerics','Packs','Pathfinding','Permissions','Physics','Physics2D',
           'Render','Save','Settings','Story','Text','Tilemaps','Time','Tween','Core','Hosting'}
KEEP_NS_PREFIX = ('AmoyFeels.UI', 'AmoyFeels.Editor', 'AmoyFeels.Generator',
                  'AmoyFeels.DemoGame', 'AmoyFeels.Examples', 'AmoyFeels.Panel')

falt = '|'.join(sorted(FLATTEN))
using_re = re.compile(rf'^using AmoyFeels\.(?:{falt})[\w.]*;\s*$')
ns_re = re.compile(rf'^namespace AmoyFeels\.(?:{falt})[\w.]*;(\s*)$')
qual_re = re.compile(rf'\bAmoyFeels\.(?:{falt})\.(?!csproj\b)')

dirs = ['src', 'smoke', 'tools', 'vendor/night-shift/amoyfeels', 'docs']
changed = 0
for base in dirs:
    for root, ds, fs in os.walk(os.path.join(ROOT, base)):
        ds[:] = [d for d in ds if d not in ('bin','obj','node_modules','.git')]
        for fn in fs:
            if not fn.endswith(('.cs','.md')):
                continue
            p = os.path.join(root, fn)
            rel = p.replace(ROOT+'/', '')
            src = open(p, encoding='utf-8').read()
            out = src

            if fn.endswith('.cs'):
                # 1) usings -> single using AmoyFeels;
                lines = out.splitlines()
                new, saw_root = [], False
                dropped = False
                for ln in lines:
                    if using_re.match(ln):
                        dropped = True
                        continue
                    if ln.strip() == 'using AmoyFeels;':
                        if saw_root:
                            continue
                        saw_root = True
                    new.append(ln)
                if dropped and not saw_root:
                    # insert using AmoyFeels; after the last remaining using (or line 1)
                    last_using = max((i for i, l in enumerate(new) if l.startswith('using ')), default=-1)
                    insert = last_using + 1 if last_using >= 0 else 0
                    while insert < len(new) and (new[insert].strip() == '' or new[insert].startswith('#')):
                        insert += 1
                    new.insert(insert, 'using AmoyFeels;')
                out = '\n'.join(new) + ('\n' if src.endswith('\n') else '')

                # 2) namespace declarations (runtime flatten only; skip keep-prefix files)
                if not any(seg in rel for seg in ('AmoyFeels.UI/', 'AmoyFeels.Generator', 'AmoyFeels.DemoGame/', 'LoopExample/', 'AmoyFeels.Panel/')):
                    out = re.sub(r'^namespace AmoyFeels\.(?:' + falt + r')[\w.]*;',
                                 'namespace AmoyFeels;', out, flags=re.M)

            # 3) qualified refs (all file kinds; never .csproj, never keep-prefix)
            def qual_sub(m):
                return 'AmoyFeels.'
            out2 = qual_re.sub(qual_sub, out)
            # restore any keep-prefix damage (defensive: AmoyFeels.UI. must survive — it's not in FLATTEN so safe by construction)
            out = out2

            if out != src:
                open(p, 'w', encoding='utf-8').write(out)
                changed += 1
                print('swept', rel)
print(f'--- {changed} files swept')
