# Sheet Metal JigJog — specification

A fork of the standard sheet metal **Jog** feature (`sheetMetalJog.fs`, FS 3058) that also
operates on **cylindrical** and **extruded** walls. Feature source:
`custom-features/sheetMetalJigJog.fs`; test suite: `custom-features/jigJogTester.fs`;
development document: "Sheet Metal JigJog Dev" (did `74b0e8f4077386c3f9b27435`).

## 1. Scope

- The jog reference line runs **along the wall's rulings** (parallel to the cylinder axis /
  extrusion direction). A straight line lying on a developable wall is necessarily a ruling;
  only ruling jogs keep a planar riser, straight bend lines, and a valid flat pattern.
  Circumferential joggles are out of scope (not developable — stretch-formed in reality).
- The intermediate **riser is always planar**.
- The wall beyond the second bend has a user-facing end-style choice:
  - **OFFSET** — an offset copy of the original surface (concentric cylinder at r ± d /
    offset extruded profile);
  - **FLATTEN** — the moving portion developed flat onto a plane parallel to the tangent
    plane at the jog line, at normal distance d. Exact for cylinders via `opWrap` unwrap;
    unavailable on extruded walls (no op develops a general extruded surface — `opWrap` is
    plane↔cylinder/cone only, geomOperations.fs:1870).
- **Planar picks delegate** to the exported std machinery verbatim (`checkInputs` →
  `doSheetMetalBend` ×2 → `transformBendReference`), giving exact std parity — verified live:
  identical volume (relative error 2e-16), topology counts, and bounding box against std Jog
  on twin fixtures.
- No cones in v1.

## 2. Architecture: the edge-bend route

Std Jog wraps flat bend strips into cylinders (`wrapBendSurface`). The planarity of that
pipeline is structural (~30 seams assume one global plane normal), and everything below
`doSheetMetalBend` is module-private. The curved path therefore rebuilds the master surface
with **sharp two-sided edges at the two jog lines marked `SMJointType.BEND`**, and
`updateSheetMetalGeometry` synthesizes the folds.

Why this is sound (all verified live, 2026-08-31, probes in `jigJogTester.fs`):

- The SM data model accepts PLANE / CYLINDER / EXTRUDED / CONE walls (`supportedWall`,
  sheetMetalUtils.fs:195). Only the bend/jog feature layer is planar-bound.
- An edge bend between a **cylindrical wall and a planar patch folds correctly** through
  `updateSheetMetalGeometry` (bend cylinders synthesized in solid and flat, joint attribute
  intact). `bendAngle` handles the non-planar dihedral via a trial fillet.
- Tangent-arc replacement preserves both adjacent wall surfaces, so the **folded jog offset
  is exact by construction, independent of bend radius**. The offset shows up as the end
  wall's radius delta and must equal the requested distance to solver precision.
- `opWrap` unwrap of a rolled wall is exactly isometric (area error 0; developed width equals
  the analytic arc length) and lands anchored at a chosen ruling — the FLATTEN mechanism.
- `opExtractSurface(offset)` produces an exact concentric copy — the OFFSET mechanism.

## 3. Curved pipeline (cylinder × OFFSET, the first slice)

1. **Frame.** Classify via `evSurfaceDefinition`; ruling direction = cylinder z-axis.
   Validate the reference line parallel to it; the radial through the line's origin selects
   the jog ruling L1. The wall's normal sign (toward/away from axis) is read from the face's
   own tangent plane, never assumed.
2. **Scalars.** Offset d per bounding type (BLIND / THICKNESS × factor) with INSIDE/OUTSIDE
   anchor ± thickness; offset radius r′ = r ± d (sign from `oppositeAngle` × normal sign).
   Riser direction w = cos θ · t_move + sin θ · (jog side normal). Riser span a solves
   a² + 2a·r·q·sinθ + (r² − r′²) = 0 (q = radial sign): outward jogs take the single positive
   root, inward jogs the nearer of two (discriminant < 0 ⇒ the riser cannot reach the offset
   wall at this angle — reject/clamp). The landing ruling L2 = L1 + a·w.
3. **Split at L1** with a bounded radial tool (two-point wire spanning the wall's axial
   extent, extruded a little way along the radial) — an infinite plane would cut the cylinder
   at a second ruling. Identify the moving side by a point rotated slightly toward the
   landing. v1 requires the moving side free-standing (attached walls rejected).
4. **End wall** = `opExtractSurface(offset)` of the moving face (footprint-preserving —
   preserve-material=false semantics), attributes stripped, orientation checked against the
   master's radial sense, trimmed at L2 with a second bounded radial split (the sliver
   between L1's image and L2 is deleted).
5. **Riser** = `opExtrude` of the fixed side's L1 edge along w by a — exact coincidence at
   both seams by construction. Orientation = wall normal carried through the same in-plane
   rotation: n_riser = cosθ·n − jogSign·sinθ·t_move.
6. **Weld** via `mergeSheetMetal` (the call behind std Flange): allowSheets union with
   no-new-body/no-split checks, bend attributes created on the tracked L1/L2 edges after the
   boolean, joint attributes stamped on bare edges. K-factor overrides are patched onto the
   joint attributes afterwards (field shape per sheetMetalJoint.fs:235).
7. **Rebuild**: `assignSMAttributesToNewOrSplitEntities` on the live master body derived from
   face-level tracking, then `updateSheetMetalGeometry` with the **base feature id** and
   body-wide `associatedChanges`.

Preserve-material=true is deferred until the flat-length audit calibrates the slide amount
against the kernel's actual bend deduction (measured, not derived). For cylinders the exact
mechanism is unwrap(r)→wrap(r′), which transfers arc length and all boundary detail.

## 4. Bookkeeping rules the pipeline lives by

All from `docs/featurescript-guides/SHEET_METAL_GOTCHAS.md` §3/§5/§11 and live confirmation:

- Body-level query anchors (even tracked ones) die across the union. The live master body is
  `qOwnerBody(<face-level tracking>)`. Failure signature: `assignSMAttributesToNewOrSplitEntities`
  returns 0 modified entities and every initial association attribute as deleted, then the
  update throws a location-less "Execution error".
- Tracking follows descent through `opExtractSurface`: a split-edge track resolves to the
  copied edge on the extracted body too, and must be re-scoped (`qSubtraction` against the
  copy's entities) before deriving the master body or extruding the riser.
- `updateSheetMetalGeometry` takes the base feature id; `associatedChanges` is body-wide face
  tracking captured before the first op.
- New-wall queries needed after the merge must be face/edge-level tracked before it; the
  added bodies are consumed by the union.

## 5. Validation and errors

| Trigger | Response |
| --- | --- |
| reference not a line | std `SHEET_METAL_BEND_NO_BEND_LINE` |
| reference not parallel to the rulings / on the axis | custom, highlights `bendReference` |
| unsupported wall class | `SHEET_METAL_INVALID_FACE` |
| FLATTEN on extruded | custom, highlights `jogEndStyle` |
| offset ≤ 0 after anchor, or ≥ radius inward | custom, highlights `bendOffset` |
| riser cannot reach the offset wall (inward, angle too shallow) | custom, highlights `bendAngle` |
| landing outside the moving wall | custom, highlights `bendOffset` |
| moving side has attached walls | custom, highlights `face` (v1 scope) |

## 6. Test suite

`custom-features/jigJogTester.fs`, run via `profiler-tools/run-tests.mjs` with
`TESTER_EID`/`TESTER_SOURCE` (generalized for this project). Fixtures and probes are separate
features (a probe modifies a model an earlier feature created — the situation the real
feature runs in — and each feature evaluation performs a single `updateSheetMetalGeometry`).

| Feature | What it defends |
| --- | --- |
| `jigJogFlatFixture` / `jigJogRolledFixture` | programmatic `sheetMetalStart` fixtures |
| `jigJogEdgeBendControl` / `jigJogEdgeBendProbe` | edge bend folds on plane↔plane and cylinder↔plane |
| `jigJogStdFlangeControl` | environment control: std flange works on the fixtures |
| `jigJogWrapOffsetProbe` | unwrap isometry + anchored landing; offset copy concentricity |
| `jigJogPlanarParity` | JigJog planar delegation ≡ std Jog (volume, counts, bbox) |
| `jigJogCylinderOffsetTest` | curved slice: 3 walls, planar riser, exact radius delta, 2 edge bends |

Every test prints named quantities and a `VERDICT <name>: PASS/FAIL (...)` line; zero is
printed as a number, never silence. `EXPECT` for run-tests must match a line that prints on
**every** outcome, or the run waits out its full window on failure.

**Debugging constraint discovered live:** printlns inside a same-document-imported module
(and inside any nested feature call) do not reach the notices pane — only the inserted test
feature's own printlns show. Diagnosis of the feature internals therefore goes through
test-side bisection and sentinel throws whose messages the test catches and reprints.

## 7. Status

- De-risk probes: all pass. Planar delegation: exact parity. Curved slice: under
  construction — pipeline reaches the merge; current failure being bisected via test-side
  sentinels (see memory `sheet-metal-jigjog` for the live state).
- Next after the cylinder OFFSET slice: FLATTEN (cylinder), extruded OFFSET (imprint-based
  landing, SOFT slide), preserve-material calibration, UP_TO_ENTITY, angle-from-geometry,
  editing-logic clamps, far-edge attachment transform.
