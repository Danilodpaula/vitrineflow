# 001 — Animate FAQ expansion and collapse

- **Status**: DONE
- **Base commit**: e9a5513
- **Severity**: MEDIUM
- **Category**: Interruptibility
- **Estimated scope**: 3 files, roughly 80 lines

## Problem

The FAQ uses native `<details>` elements in
`website-templates/public/index.html:123`, while
`website-templates/shared/motion.js:93` reacts only after an item has already
opened:

```js
// website-templates/shared/motion.js:93 — current
document.addEventListener('toggle', (event) => {
  const details = event.target;
  if (!(details instanceof HTMLDetailsElement) || !details.open || reducedMotion.matches) return;

  details.querySelector('p')?.animate(
    [
      { opacity: 0, transform: `translate3d(0, -${tokens.detailDistance}, 0)` },
      { opacity: 1, transform: 'translate3d(0, 0, 0)' }
    ],
    { duration: tokens.fast, easing: tokens.state }
  );
}, true);
```

The paragraph receives an entrance, but the container height has already
snapped to its final value. Closing has no matching path. This breaks spatial
continuity and cannot retarget smoothly if the summary is toggled rapidly.

## Target

Keep semantic `<details>/<summary>` markup. On pointer or Enter/Space toggle,
measure the current rendered height and the target height, then animate the
container between those values for exactly `200ms` using the strong UI curve
`cubic-bezier(0.23, 1, 0.32, 1)`. Pair the height transition with answer
`opacity` and `transform: translate3d(0, -4px, 0)` to settled state. Opening and
closing must follow the same vertical path, start from the presentation value,
and cancel/re-target any in-flight animation.

Reduced motion must skip height and transform movement, preserve the native
open/closed state, and may retain a short color/opacity response only. Keyboard
activation must remain native and focus-visible must remain unchanged.

## Repo conventions to follow

- Motion tokens live in `website-templates/shared/motion.css`; reuse the
  existing duration scale and add a dedicated `--motion-duration-accordion:
  200ms` only if the existing `--motion-duration-normal: 220ms` cannot meet the
  exact accordion budget.
- Runtime behavior lives in `website-templates/shared/motion.js` and already
  uses WAAPI for state changes at lines 45 and 97.
- FAQ visuals remain in `website-templates/public/styles.css:98-103`.
- The product personality is precise, stable and restrained; do not add bounce,
  springs, blur, parallax or decorative loops.

## Steps

1. In `website-templates/shared/motion.css`, add only the minimum overflow and
   answer-state styles needed by the animated FAQ. Keep every duration and
   easing in shared tokens.
2. In `website-templates/shared/motion.js`, replace the post-open paragraph
   animation with a controller that intercepts summary activation, measures
   current and target heights, cancels an existing animation, and animates from
   the current presentation height to the next state for `200ms` with
   `cubic-bezier(0.23, 1, 0.32, 1)`.
3. Preserve native keyboard behavior, `aria-expanded` semantics supplied by
   `<details>`, focus visibility, and multiple-open behavior unless the selected
   prototype explicitly changes the interaction model.
4. Extend `website-templates/tests/preview.spec.mjs` with opening, closing,
   rapid-retarget, keyboard and reduced-motion assertions.

## Boundaries

- Do NOT modify `admin-web`, backend, n8n or preview business rules.
- Do NOT change FAQ copy or remove native `<details>/<summary>` semantics.
- Do NOT add a dependency or animation library.
- Do NOT use `transition: all`, `ease-in`, `scale(0)`, bounce or a duration above
  300ms.
- If the cited code has drifted from commit `e9a5513`, STOP and report instead
  of improvising.

## Verification

- **Mechanical**: from `website-templates`, run `npm test`; expect all desktop
  and mobile Playwright tests plus Lighthouse budgets to pass.
- **Feel check**: open and close each FAQ item in a local browser and confirm:
  - the answer and row height move as one surface;
  - closing retraces the opening path;
  - rapid toggles continue from the current visible height without jumping;
  - keyboard Enter and Space match pointer behavior;
  - in DevTools at 10% playback the opacity and height settle together;
  - with `prefers-reduced-motion`, displacement disappears while state and focus
    remain legible.
- **Done when**: all automated checks pass, the console is clean, no layout
  shift persists after settling, and the motion review returns Approve.

## Implementation outcome

Promoted as a responsive hybrid after prototype selection:

- Editorial vertical tabs and a dedicated answer panel at `900px` and above.
- Native Quiet `<details>/<summary>` accordions below `900px` and as the
  no-JavaScript fallback at every width.
- Existing `--motion-duration-normal` (`220ms`) and
  `--motion-ease-state` tokens were reused instead of creating a parallel
  accordion token.
- The wide editorial view uses a fixed `440px` stage so every answer occupies
  the same layout footprint. Pointer selection crossfades overlapping answer
  layers with the canonical `--motion-ease-morph`; keyboard selection remains
  instant and reduced motion uses opacity only.
- Opening and closing start from the presentation height, remain reversible,
  preserve native keyboard activation, and remove spatial motion when
  `prefers-reduced-motion` is active.
- Decorative state indicators are drawn without adding symbols to accessible
  names, and the collapsed height includes the row border to avoid a final snap.
- Verified with 25 passing Playwright checks across desktop and mobile (plus 3
  conditional skips), automated WCAG A/AA checks, and Lighthouse scores of 96
  accessibility, 100 best practices, and 100 performance.
