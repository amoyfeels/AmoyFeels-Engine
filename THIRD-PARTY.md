# Third-party components and obligations

AmoyFeels Engine redistributes third-party components. Their licences pass through
to every game shipped with the engine and cannot be waived by AmoyFeels. This file
carries the required attribution; the customer-facing shipping checklist (credits
notice, BRUTAL logo before gameplay, `NOTICE.txt`, third-party `LICENSES/` notices)
lives in
[docs/customer/LICENSING-AND-ATTRIBUTION.md](docs/customer/LICENSING-AND-ATTRIBUTION.md).

## BRUTAL game development framework

Copyright (c) 2024 Ahwoo Limited. The engine consumes the `Ahwoo.Brutal.*` NuGet
packages and redistributes them inside shipped games.

```
BRUTAL License v1.0

BRUTAL game development framework is Copyright (c) 2024 Ahwoo Limited.

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
of the Software, and to permit persons to whom the Software is furnished to do
so, subject to the following conditions:

1.0. The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

2.0. Any game, application, or other software product that is distributed to
end users and that incorporates, links to, or is built using the Software or
substantial portion of it (a "Product") is subject to the following
conditions:

2.1. The above copyright notice shall be included in the Credits screen or
equivalent for all copies of the Product.

2.2. The Brutal logo available from ahwoo.com/brutal-branding shall be
displayed in all copies of the Product prior to commencement of gameplay or the
Software's primary function, unless permission has been granted in writing by
Ahwoo Limited or the Product is not capable of displaying graphics. The logo
shall be shown unaltered except for scaling, for long enough to be legible, and
shall be no less prominent than logos for other parties.

2.3. The NOTICE.txt file shall be distributed alongside all copies of the
Product.

3.0. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

4.0. Where this package redistributes third-party components, they are listed,
together with the licences that govern them, in the LICENSES/ directory at the
root of this package. Those licences continue to apply to those components, and
nothing stated here limits any right they grant you.

5.0. Any person submitting any contribution to the Software, hereby grants
Ahwoo Limited and all recipients of this Software a perpetual, worldwide,
non-exclusive, no-charge, royalty-free, irrevocable license to include the
contribution in the Software and use it under the terms of this license. Any
person submitting any contribution represents that they are legally entitled to
grant this license and that their contribution does not infringe upon any
third-party rights.

6.0. This Agreement is governed by and shall be construed in accordance with
the laws of New Zealand, and the parties submit to the exclusive jurisdiction
of the courts of New Zealand.
```

## Other redistributed native components

The engine redistributes further third-party native components (FreeType, SDL3_mixer,
Box2D, RakNet and their dependencies). Their licences continue to apply — see
`LICENSES/` in shipped packages and the checklist in
[docs/customer/LICENSING-AND-ATTRIBUTION.md](docs/customer/LICENSING-AND-ATTRIBUTION.md).

Per-library summary (texts in `native/licenses/` and inside the upstream
`*.native` packages; game binaries carry these libraries beside the executable):

| Native library | Licence | Source |
|---|---|---|
| meshoptimizer | MIT | `Ahwoo.Brutal.MeshOptimizer.Native` / pinned upstream tag |
| Box2D | MIT | `Ahwoo.Brutal.Box2D.Native` / pinned upstream tag |
| FreeType | FTL or GPLv2 dual (FTL text: `native/licenses/FTL.txt`) | `Ahwoo.Brutal.FreeType` / pinned upstream tag |
| SDL3, SDL3_image, SDL3_mixer, SDL3_ttf | zlib | `Ahwoo.Brutal.Sdl*.Native` |
| RakNet | BSD-style (RakNet license) | `Ahwoo.Brutal.RakNet.Native` |
| OpenAL Soft | LGPLv2.1+ (dynamic linking) | `Ahwoo.Brutal.OpenAL.Native` |
| GLFW, Gli, Ktx, Stb, shaderc, Vulkan-Headers/VMA | permissive (MIT/CC0/Apache-2.0) | `Ahwoo.Brutal.*.Native` |

Binaries built by the CI `natives` job for the arm64 gaps are produced from the
projects' own pinned release tags and land in `native/<rid>/` with their license
texts (see `native/README.md`).
