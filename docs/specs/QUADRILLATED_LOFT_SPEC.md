# Quadrillated Loft — planar-quad strip between two profiles

**Feature:** `custom-features/quadrillatedLoft.fs` (`quadrillatedLoft`, core exported as `buildQuadrillatedLoft`)
**Tester:** `custom-features/quadrillatedLoftTester.fs` (5 verdicts, selection-free fixtures)
**Status:** all five tester verdicts PASS live, and the owner's Pumpkin model emits 50 faces, 50
of them kernel-planar, 0 non-planar. See §8.

## 1. What it is

A loft between two profile curves whose facets are **planar quadrilaterals** — the machinery a
sheet metal loft can be built on.

**Quads only. Triangles are never an acceptable fallback.** `opTessellatedLoft` already emits
triangles; that is exactly the output being avoided. Triangulated facets make bends intersect
each other, the kernel generates a corner relief at every such intersection, the edge comes out
chewed up, and the press brake operator has to cross-bend every other facet. Quads need no
corner relief. If a planar-quad strip cannot be built inside tolerance, the feature **refuses**
— it never degrades to triangles and never emits a non-planar face.

## 2. The invariant (the contract)

**A non-planar face is impossible output.** Not measured-and-warned. Enforced three ways:

1. *By construction* — the strip is built from a sequence of planes, so each quad's four
   vertices lie in one plane identically (§4).
2. *By refusal* — if the required strip exceeds the tolerance, or a quad self-intersects, the
   feature throws with the measured number.
3. *By post-emission rollback* — after the loft, if the kernel classifies any created face as
   non-planar, the feature throws rather than leaving it in the model.

The cost of non-developability is charged to **vertex drift off the input profiles, on both
rails**, bounded by the dialog's `tolerance`. Per the owner: vertices need not lie on the input
paths at all, as long as they stay within a user-specified tolerance.

## 3. Postmortem — two failed architectures

**v1 (original):** closest-point correspondence, ruled patches, per-segment lofts, planarity
attempted as a post-hoc "planarize" repair. Nearest-point matching is neither monotonic nor
injective (an S beside its mirror folds it back); ruled patches between arbitrary chords are
hyperbolic paraboloids, and refilling from non-coplanar boundary edges cannot flatten them.

**v2 (this session, superseded):** plane-crossing propagation + a *shooting* closure — one
forward chain of projections, with the last quad's residual driven to zero by bisecting
station 1's in-plane tilt. This failed the invariant: the closure is a root-find, and when no
root exists in range it kept the best tilt, warned, and emitted anyway. That is the
non-planar face the Pumpkin showed. Also rejected on the way: Gauss–Seidel over adjacent-plane
intersection lines, which is 1/sin² ill-conditioned precisely for smooth strips (measured
50 mm excursions on a 3 mm fixture).

**Lesson worth keeping:** any architecture whose planarity depends on a solver *succeeding*
cannot state planarity as an invariant. Planarity has to be structural.

## 4. The plane-first construction (current)

A planar-quad strip *is* a sequence of planes P₀…P₍ₙ₋₁₎, one per facet. Interior ruling i is
P₍ᵢ₋₁₎ ∩ Pᵢ, and quad i's four vertices lie on rulings i and i+1 — both of which lie in Pᵢ. So
every facet is planar for **any** choice of planes, and a closed band closes automatically
(ruling 0 comes from the pair (P₍ₙ₋₁₎, P₀) like any other). There is no closure sub-problem,
no root-find, nothing that can fail.

Pipeline:

1. **Acquire** — each profile → one normalized B-spline (`normalizeSplineDefinition`);
   multi-edge chains ordered by `constructPath`, joined by `concatenateBSplineCurves`.
2. **Align** — open: reverse profile 2 if the crossed endpoint pairing is closer. Closed: seam
   = parameter of profile 2 nearest profile 1's start, reversed first if seam tangents oppose.
3. **Stations** — cumulative turning angle tabulated for both curves; stations spread evenly
   over the pointwise max of the two cumulative turns, so facet boundaries land where *either*
   wall bends. `n = max(minSegments, ceil(totalTurn / facetAngle − 1e-6))`.
4. **Correspondence** — the classical developability condition
   `dot(cross(A'(t), B'(s)), B(s) − A(t)) = 0` (ruling and both tangents coplanar), solved by
   bisection on the exact spline. Each station searches a **window** around its arc-proportional
   position (±0.5 station spacings) and strictly forward of its predecessor, so monotonicity is
   structural. No root in the window → the station stays at its proportional position and is
   counted (`leastTwistStationCount`). The window matters: an unbounded forward search on a
   mirrored pair pairs early profile 1 with mid profile 2 and exhausts the curve halfway
   (measured: 20 mm drift and crossed rulings).
5. **Planes** — per quad, a plane fitted to its four corner stations: centroid, normal from the
   consistently-oriented sum of the four corner cross products. Exact for coplanar corners.
6. **Merge near-coplanar neighbors** — planes whose normals differ by less than sin² 1e-8 become
   literally the same plane, swept to a fixed point. Two nearly parallel planes cannot be
   intersected stably, and a shared ruling must lie exactly in both.
7. **Rulings** — interior ruling = intersection line of its two planes, vertices at the points of
   that line nearest the two station points. **Twist guard:** if either vertex lands farther
   than half the ruling length from its station, the intersection line is running *along* the
   strip rather than across it (a twist, which cannot be creased) — the two planes are merged
   and the vertices are projected into the single plane instead. End rulings of an open strip
   project the end stations into the one end plane.
8. **Enforce** — tolerance check (refusal), bowtie check per quad (refusal).
9. **Emit** — one degree-1 `opCreateBSplineCurve` per segment, one surface `opLoft` between the
   two matched polylines. Closed strips pin the seam via a loft `connections` entry, retrying
   unpinned if the kernel rejects it (`seamPinned` reports which ran).
10. **Verify** — kernel-planar face count must equal face count, or throw.

**Reduction property:** when a quad's four station points are already coplanar (a developable
pair), both neighboring fitted planes contain the two shared stations, their intersection *is*
the station-to-station ruling, and the vertices land exactly on the curves. Zero drift — this is
why the exact fixtures stay exact.

## 5. Kernel facts learned live (rely on these)

* `opLoft` between matched polylines classifies exactly-coplanar-corner faces as `PLANE`, so the
  kernel-planar face count is a real assertable invariant. Adjacent exactly coplanar quads may
  **merge** into one face (face count ≤ quad count — the gentleTwist fixture emits 10 quads as
  7 faces).
* A closed curve for `opCreateBSplineCurve` must be in **closed clamped form with
  `isPeriodic : true`** (clamped knots, duplicated end control point). The same points with
  `isPeriodic : false` are rejected as a self-touching open curve (`BAD_GEOMETRY`).
* A loft `connections` map must carry `connectionEdges : []` and `connectionEdgeParameters : []`
  alongside `connectionEntities`, or the loft dies `LOFT_INVALID`.
* `opCircle3d` / `opArc3d` are 3dArcUtils library functions, **not** std.

## 6. Intrinsic limitation (not a bug)

A planar strip of ruling length L across profiles whose tangents twist against each other by
angle θ must leave a profile by roughly **L·θ**. Twisted pairs therefore emit with a large
reported drift or refuse. The manufacturing-correct escape is subdividing the strip lengthwise
(an intermediate profile), which is future work. Triangle-splitting is **not** on the table
(§1).

## 7. Test harness: `profiler-tools/eval-fs.mjs` (prefer this over run-tests.mjs)

`run-tests.mjs` routes printlns through the FeatureScript notices pane, which requires a Feature
Studio to **watch** a Part Studio — and a workspace has a hard watcher cap. "Failed to watch
Part Studio. Possibly too many clients watching Part Studios in this workspace" is a real
refusal that the owner's own open browser tab can trigger; it cost two dead six-minute runs this
session.

`eval-fs.mjs` uses the FeatureScript evaluation endpoint instead: it runs a script against a
scratch copy of a Part Studio's context and returns `console` and `result` directly. No watcher,
no inserts, no modification of the Part Studio, and it works on any Part Studio in the document
— including the owner's Pumpkin.

Endpoint limits, each found the hard way:
* the script must be **one bare function expression** — a `FeatureScript <version>;` header is a
  parse error, and so is an `import(...)` statement;
* code in another tab is reached through its **namespace**: `e<elementId>::m<microversion>::name`;
* that microversion is the **element's** (`/elements?elementId=…` → `microversionId`), not the
  document's current microversion, which resolves to `<eid>@<mv> not found`;
* `queries` must be a **map**, not an array (an array is rejected by the deserializer).

## 8. Validation (all live)

| Fixture | Geometry | Result |
|---|---|---|
| `qpLoftCone` | coaxial exact-rational circles r60/r25, 80 mm apart, 15°, tol 0.001 mm | PASS: 24 planar quads, 1 body, drift 2e-7 mm both rails, every ruling through the analytic apex within 4.7e-7 mm, chord sum = inscribed 24-gon |
| `qpLoftObliqueCone` | same but centers offset (20, 0, 80) — non-proportional correspondence | PASS: 24 planar quads, drift 3.4e-7 mm, rulings through the homothety center within 8.2e-7 mm |
| `qpLoftCylinder` | half-circle arcs r50 translated 60 mm, 15°, tol 0.001 mm | PASS: 12 planar quads, correspondence = exact translation (0 mm miss) |
| `qpLoftGentleTwist` | S ±3 mm beside its mirror, tol 30 mm | PASS: all faces planar, monotonic stations, 25.2 mm drift reported (≈ L·θ), 10 quads merged to 7 faces |
| `qpLoftHarshTwist` | S ±10 mm beside its mirror, tol 1 mm | PASS: named refusal — "needs vertices up to 27.16 mm … above the allowed 1 mm" |
| **Pumpkin (owner's model)** | production model, one `quadrillatedLoft` feature | **50 faces, 50 kernel-planar, 0 non-planar, 1 body** |

Run the suite:

```
OS_DID=c41e0ccd9005be745db27079 OS_WID=bba2a7edcaad8318d56f3357 \
PS_EID=06c7b6ba6c9f9d6ed0bd6571 MODULE_EID=fbb0c3a66d3600e371e9a382 \
CALL='runAllQuadrillatedLoftFixtures(context, newId())' TAG=qploft \
node profiler-tools/eval-fs.mjs
```

Audit any model's faces (this is the acceptance test that matters — it reads the real emitted
geometry, not the tester's own arithmetic): point `PS_EID` at the Part Studio and evaluate a
script that compares `qCreatedBy(makeId("<featureId>"), EntityType.FACE)` against
`qGeometry(..., GeometryType.PLANE)`. Scope it to the feature's own id — a model carrying std
lofts has plenty of non-planar faces that say nothing about this feature (the Pumpkin has 52,
all from `loft`, `tessellatedLoft`, and `sheetMetalLoft`).

## 9. Document topology

Playground document "Non Sheet Metal Loft": did `c41e0ccd9005be745db27079`, workspace
`bba2a7edcaad8318d56f3357`. Tabs: feature `706dcc724d3e5f9e7922b402` (Quadrillated Loft),
tester `fbb0c3a66d3600e371e9a382`, test Part Studio `06c7b6ba6c9f9d6ed0bd6571` ("QP Loft
Tests"), owner's Pumpkin Part Studio `3f6edccbd4452d078c689247` (its QP loft feature is
`FzUhssCRvO0zBR4_3`), reference "Tessellated Loft Standalone" studio
`8b48d1bd9f8d2cf2e851c3ce`. splineRefinementUtils is imported cross-document at the same pin
solidSweepUtils uses.
