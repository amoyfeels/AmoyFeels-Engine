# Licensing and Attribution — AmoyFeels Engine

**Read this before you ship a game.** AmoyFeels Engine is built on the
[BRUTAL framework](https://github.com/ahwootech/BRUTAL), and BRUTAL's licence
obligations **pass through to any game you build with this engine**. This document
explains what that means in plain language. (Not legal advice — have your counsel
review your release checklist.)

The authoritative text is the **BRUTAL License v1.0** (`LICENSE.txt` in the repository
root); section references below point at it.

## The chain, in one sentence

BRUTAL License §2.0: *"Any game, application, or other software product that is
distributed to end users and that incorporates, links to, or is built using the
Software or substantial portion of it (a “Product”) is subject to the following
conditions:"* — your shipped game is such a Product, because the engine is built
using BRUTAL.

## What YOUR shipped game must do

Three conditions (quoted verbatim from `LICENSE.txt`, repository root):

1. **§2.1 — Credits notice.** *"The above copyright notice shall be included in the
   Credits screen or equivalent for all copies of the Product."* The notice to include:
   *"BRUTAL game development framework is Copyright (c) 2024 Ahwoo Limited."*
2. **§2.2 — Logo before gameplay.** *"The Brutal logo available from
   ahwoo.com/brutal-branding shall be displayed in all copies of the Product prior to
   commencement of gameplay or the Software’s primary function, unless permission has
   been granted in writing by Ahwoo Limited or the Product is not capable of displaying
   graphics. The logo shall be shown unaltered except for scaling, for long enough to
   be legible, and shall be no less prominent than logos for other parties."*
3. **§2.3 — NOTICE.txt.** *"The NOTICE.txt file shall be distributed alongside all
   copies of the Product."*

Additionally, §1.0 requires that the licence text itself accompany copies of the
Software: *"The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software."*

## What the AmoyFeels Engine handles for you

- **NOTICE.txt content** — planned: the engine's packaging will carry the required
  `NOTICE.txt` so you can ship it without assembling it yourself.
  > ⚠️ TODO(THE BUSINESS DECISION): packaging flow not implemented yet — today you
  > must copy `NOTICE.txt` from the BRUTAL sources yourself.
- **The attribution guide (this document)** and the branding link above, so your
  release checklist has one source of truth.

## Waivers and commercial licences (handled by Ahwoo, not us)

From BRUTAL's `CONTRIBUTING.md` (repository root): *"For a logo waiver (for
example non-profit projects, or where the logo would get in the way of the product's
purpose) or a separate commercial licence, contact Ahwoo at **brutal@ahwoo.com**."*
Any waiver must come **in writing from Ahwoo Limited** (§2.2).

## Third-party components

BRUTAL redistributes native third-party libraries (GLFW, SDL, Dear ImGui, shaderc,
FreeType, Box2D, zlib, and others). §4.0: *"Where this package redistributes
third-party components, they are listed, together with the licences that govern them,
in the LICENSES/ directory at the root of this package. Those licences continue to
apply to those components…"* — those `LICENSES/` folders travel with the packages your
game uses; review them as part of your compliance pass.

## Governing law and warranty

BRUTAL's licence is governed by New Zealand law (§6.0) and the Software is provided
*"AS IS"* without warranty (§3.0) — read §3.0 in full with your counsel.

## AmoyFeels Engine's own terms

The engine's own licence is the **AmoyFeels Engine License v1.0** (`LICENSE.md`
in the repository root). In plain language:

- **Free forever** — no fee, no paid tier: use, modify, and fork the engine for
  anything, including commercial game development.
- **Your Outputs are yours** — your games carry no AmoyFeels obligations beyond
  the BRUTAL pass-through above.
- **The engine is not for sale** — you may not sell or commercialize the engine
  (or a modified engine) as a product or service. Free redistribution/forks are
  fine.
- **Give-back** — engine Modifications you use or distribute (including in
  private repositories) must be published under the same terms (a PR upstream is
  the preferred form) within 30 days.
- **Contributions** — PRs welcome; see `CONTRIBUTING.md` for the contributor grant.

> Not legal advice — have your counsel review your release checklist and these
> terms.

## Your shipping checklist (summary)

- [ ] Credits screen: *"BRUTAL game development framework is Copyright (c) 2024 Ahwoo Limited."* (§2.1)
- [ ] BRUTAL logo shown unaltered before gameplay (download: [ahwoo.com/brutal-branding](https://ahwoo.com/brutal-branding)) (§2.2)
- [ ] `NOTICE.txt` shipped alongside the game binary (§2.3)
- [ ] Licence text included with distributed Software copies (§1.0)
- [ ] Third-party `LICENSES/` notices reviewed (§4.0)
- [ ] Waivers? Confirmation e-mail from brutal@ahwoo.com on file
