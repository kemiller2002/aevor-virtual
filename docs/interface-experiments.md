# Interface experiments (WI-0009)

Package C, experiments stage: AV-059, AV-103, AV-104, AV-105, AV-106, AV-156. Each choice here is
the participant's own and is remembered on their device (`aevor.prefs`); none changes what another
participant sees.

## Theme packs (AV-103)

A theme pack is a Forma brand manifest with a `pack` block: `brand/<id>.brand.json`.

- `pack.version` is `major.minor.patch`. A stored choice names `id@version`; another version is
  never substituted silently.
- `themes.light` / `themes.dark` carry the token values. Forma's `BrandCompiler` rejects a manifest
  below its contrast targets at build time (`brand/compile.sh`); the engine validates the same
  manifest again before activating it (`src/engine/Theming.fs`): every required token present,
  every value a `#rrggbb` colour, text and accent at 4.5:1 and borders and focus ring at 3:1 on the
  page, section and card surfaces, primary-button label at 4.5:1. A pack that fails is listed with
  its reasons and cannot be chosen; a stored choice that names it returns to the base theme with the
  reason in the preferences panel.
- `pack.assets.logo | frame | art` are optional `{url, description}` files under
  `brand/assets/<id>/`. A missing or unsafe URL (anything but `brand/<id>/<file>.svg|png|webp`) is
  dropped and the base emblem and rule stand in. Frame and art sit in their own boxes, never under
  text (AV-085).
- High contrast and forced colours ignore packs. Limen cannot bind inline `style`, so a pack reaches
  the page as compiled CSS selected by `data-forma-brand`; add a pack by adding a manifest, its
  assets, `<link>` in `src/kernel/index.html`, then `npm run build:brand`.

Shipped: `aevor` (base), `lanternlit` (with logo, frame and art), `slate-hall` (tokens only).

## Density and the hand (AV-104, AV-105)

Compact tightens spacing and the type scale one step. Touch targets stay 44 CSS px and no rules text
is clamped or truncated in either density. The text-first hand and the illustrated hand are two
templates over one projected list (`hand`), so card order, timing, cost, eligibility and the
play/discard controls are the same facts; selection is engine state (`Draft.Inspected`) and survives
a switch.

## Print view (AV-059, AV-106, AV-156)

Route `#/room/{room}/print` (seated viewers only; the table has an "Open the print view" link). The
document is built by Folio 0.4.1 (`ef-print-document`, `-title-page`, `-section`, `-table`,
`-columns`, `-keep`); the engine's print model (`src/engine/Printing.fs`) holds only what the viewer
may see: a player's own hand and cards in play, an encounter card once revealed, handout portions
shown to them; a game master also the package's whole card list and prepared portions. Excluded
content is absent from the DOM, not hidden. The view always prints in the light scheme of the active
pack, with Folio's tokens mapped onto Aevor's. A category is a word, a mark and a border style
(solid, double, dashed), so it survives grayscale; page numbers use `@page` margin boxes (Folio P1).

### Folio gaps (owner: kemiller2002/folio)

Folio 0.4.1 has no card or card-sheet primitive. Missing: (1) a fixed physical-size card face (for
example 63.5 x 88.9 mm) with a visible cut boundary; (2) a sheet layout that places cards on a grid
and paginates whole sheets; (3) an actual-size assertion or preview. Aevor does not build a
substitute: cards print as `ef-print-keep` blocks at column width, so "actual-size cards" (AV-156)
is not met until Folio supplies the primitive. The cards' own anatomy (`aevor-card`) is Aevor's.
`ef-print-callout` has an inline-start rule only, so it does not give a card a full boundary.

### Limits

- At a real table the printed card list is the room's pinned package as the host serves it to
  this seat (`GET /api/rooms/{room}/rules`, `Package.fs`, WI-0060): a game master's is the whole
  package, a player's only what they may see. A practice table prints its own reference package
  (`Catalogue.fs`).
- Physical-table usability testing (AV-059) needs people at a table with printed cards; it has not
  been run. The automated checks cover only the print output.
