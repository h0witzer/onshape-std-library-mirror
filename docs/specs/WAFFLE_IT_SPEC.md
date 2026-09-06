# Waffle It: a slicing suite for laser-cut construction

Source: `custom-features/waffleIt.fs`. Live document: the "Waffle It" Feature Studio in
`https://cad.onshape.com/documents/c16d3c93a04943890983e5dd/w/e74b68f484941951d0f83953`.

Status, 2026-09-05: the refactor described here is written, live-verified in all five modes on
sphere and cylinder fixtures (section 9), and promoted to the shipped "Waffle It" tab at the
owner's request so that existing users can update their features in place. Pie and Banana carry
cross members and resolve their own self-intersections (sections 3.5 and 3.9), verified with an
interference check over every piece. On promotion, ten of the eleven pre-existing instances in the
document's Part Studios regenerated OK against the new code; the eleventh had an empty body
selection. Section 6 lists the checks that remain, chiefly the rotated frame, slot depth pairing,
islands and the sheet metal output. Linked documents see the update once a new version of this
document is created.

## 1. Purpose and lineage

Autodesk's retired 123D Make turned a solid into flat parts by four techniques: stacked slices in
one direction, interlocked slices in two directions with half-depth cross slots, radial slices
about an axis, and slices placed perpendicular to a curve. Waffle It shipped the interlocked case
only. This specification widens it into the full set, adds a three-family honeycomb interlock, and
replaces the parts that were brittle: how slabs are built, how slot depths are measured, and how
a slab is reduced to material that spans the full sheet thickness so it can be cut flat.

The modes are named for the food that slices the same way, one word each, settled by the owner on
2026-09-05: **Pancake** for stacked layers, **Waffle** for the two-direction interlock,
**Honeycomb** for the three-direction interlock, **Pie** for radial slabs, and **Banana** for slabs
along a curve. The enum values match (`WAFFLE`, `HONEYCOMB`, `PANCAKE`, `PIE`, `BANANA`); they were
renamed from `RADIAL` and `ALONG_CURVE` while no stored feature used either. The feature itself is
still called Waffle It. Dialog labels carry no parenthetical explanations.

Martin Kopplow's forum note about terrain models cut from plywood is the canonical Pancake case:
horizontal layers, contiguous, no slots.

## 2. The shipped version and where it is brittle

The shipped pipeline is: build slabs in the frame's X and Y directions, intersect them with the
body in one boolean, cut cross slots, normalize, convert to sheet metal. Each stage has a weak
point that the refactor removes.

- **Slab construction costs six operations per slab.** Each slab is a construction plane
  intersected with a bounding-box body, the intersection curve filled into a surface, the surface
  extruded, the caps tagged, and the helpers deleted. Two Onshape operations build every slab of
  every direction in the refactor: one seed sheet and one pattern.
- **The slab footprint is the world-aligned bounding box.** A rotated reference frame still gets
  a world-aligned box, so slabs can under-cover the body along their own plane. The refactor
  sizes slabs from the body's bounding sphere, which covers any orientation.
- **Slot depth comes from averaging edge midpoints.** The mid-height of each crossing cell was
  the mean of the midpoints of its edges parallel to the frame Z axis, which fails on cells whose
  vertical edges have unequal lengths and ignores non-line edges outright. The refactor reads the
  cell's tight bounding box in the slot frame.
- **Each cell costs a plane and a split, then two geometric picks.** The refactor builds every
  slot tool for a slab family in one non-rigid pattern of a unit cube and cuts them in one
  boolean.
- **Only two families can be slotted.** The refactor slots every pair of parallel families, with
  the slot direction the cross product of their normals.
- **Normalization projects extracted boundary patches.** It extracts every slab face that is not
  a cap or a wall parallel to the normal, outlines those open patches onto the start cap plane,
  thickens by exactly one thickness, and subtracts. Lana (Onshape) reviewed this routine in
  January 2026 and recommended the complement instead; the owner had already seen two failure
  modes, floating islands where the thickened tool did not reach through, and outline failures on
  saddle and dome patches. Section 3.6 has the replacement.
- **Cap attributes are named after a different feature.** `laserItStartCap` and `laserItEndCap`
  become `waffleItStartCap` and `waffleItEndCap`.

## 3. Pipeline architecture

Every mode produces slice sets. Everything after that is shared.

```
generate slice sets  ->  place slabs  ->  trim to body  ->  cap rule  ->  neighbor trimming
                     ->  cross slots  ->  normalize  ->  cap rule  ->  sheet metal  ->  delete input
```

### 3.1 Slice sets

A slice set is one family of slab mid-planes plus the metadata the later stages need:

| field | meaning |
| --- | --- |
| `label` | short string used in pattern instance names |
| `isParallel` | every plane shares one normal, which permits batched operations |
| `normal` | the shared unit normal in world coordinates, parallel sets only |
| `spacing` | distance between neighboring planes, parallel sets only |
| `planes` | array of `Plane`, one per slab, origin at the projection of the body center |
| `slabs` | filled by placement: one `{ query, plane }` per slab |

Each plane's origin is the projection of the body's bounding-box center onto the plane. A square
slab of half-side `R + t` centered there covers every possible section of a body that fits in a
sphere of radius `R`, so no per-plane sizing is needed. `R` is half the diagonal of the body's
tight world bounding box and `t` is the material thickness.

### 3.2 Mode generators

All parallel families come from one generator: planes perpendicular to a unit normal `n` at
depths `offset + k * s` from the frame origin, for every integer `k` whose plane lands inside the
body's extent along `n`. The extent is read from `evBox3d` in a frame whose Z axis is `n`, so the
grid stays anchored to the reference frame and never to the world.

**Pancake.** One family, `n` = frame Z, no offset. Horizontal layers.

**Waffle.** Two families, `n` = frame X and frame Y, no offset. This is the shipped behavior and
the default mode, so existing instances of the feature regenerate unchanged.

**Honeycomb.** Three vertical families whose normals lie in
the frame XY plane at 0, 60 and 120 degrees from frame X, so every slab contains the frame Z
direction and every pair of families crosses along Z. The third family is offset by half a
spacing. Writing the normals as `a`, `b`, `c`, the 60-degree geometry gives `a + c = b`, so a point
on planes of all three families satisfies `b . p = a . p + c . p`, that is `k_b s = k_a s + k_c s +
offset`: a triple crossing exists exactly when the offset is a multiple of `s`. With `offset =
s / 2` no three slabs ever meet, and the slabs form the trihexagonal (kagome) pattern of hexagons
and triangles. Without the offset, family B would lose its lower half to A and its upper half to C
in the same column at every lattice point and be cut through.

Every pair's slot direction is `+Z` (`cross(a, b)`, `cross(a, c)` and `cross(b, c)` all point along
frame Z for normals ordered by angle), and the first family of each pair loses the upper half of
each crossing. Family A therefore has upward-opening slots only, family C downward-opening slots
only, and B has both, so the honeycomb assembles by dropping B onto A and then C onto both, each a
single vertical motion.

**Pie.** `N` planes containing the frame Z axis, the first with its normal along frame X, then
rotated by `180 / N` degrees each, generated as `2N` half-slabs that start at the axis and point
outward (the plane's origin is the axis point nearest the body center and its `x` is the outward
direction; the half seed of section 3.3 covers only positive `x`). The half-ribs are ordered by
angle with normals rotating consistently, so consecutive entries are angular neighbors and the
last neighbors the first. Every half-rib overlaps its two neighbors near the axis; section 3.9
trims each to its own wedge, and with normalization on the ribs end at the clearance radius
`t / (2 sin(π / 2N))`, where the corners of adjacent ribs just meet (3.92 mm for 3 mm stock and four
planes, measured live). With cross members on, a second, parallel set of discs perpendicular to
the axis at the plane spacing is added; section 3.5 slots the ribs into the discs from the axis
side, which is the rib-and-ring construction 123D Make's radial technique produced.

The single-word label reads as pizza cuts seen from above; the ribs are the cut lines and the
discs are the layers of the pie.

**Banana.** The selected edges form one `Path`. Slices sit at arc-length positions `k * s`
for `k = 0 .. floor(L / s)`, with the last one dropped on a closed path when it would coincide with
the first. Each plane's normal is the path tangent there, from `evPathTangentLines`, and each
slab's anchor is its path point. Consecutive slabs cross each other inside every bend; section
3.9 trims them against each other, cyclically on a closed path. With cross members on, a parallel
set of layers perpendicular to frame Z at the plane spacing is added, and section 3.5 slots each
curve slab into the layers sideways across the path. The reference frame is therefore offered in
every mode.

### 3.3 Slab placement

One seed sheet is built at the world origin: a square sketch on the XY plane of half-side `R + t`,
extruded `t / 2` to each side. Its start cap (the face on the negative Z side) and end cap carry the
cap attributes. One `opPattern` then carries the seed onto every plane of every set with
`toWorld(coordSystem(plane))`, and the seed is deleted. Attributes copy to every instance.

Each slab is addressed afterwards by a persistent query anchored two ways: the pattern instance
itself, and the owner bodies of a tracking query started on the instance's faces before any
boolean runs. Trimming, slotting and normalization all modify the slab in place or split it, and
descent through those operations is what the tracking follows. This is the tracking idiom from
`docs/featurescript-guides/TRACKING_QUERIES.md`; nothing downstream identifies a slab by its
geometry.

Descent is also indiscriminate: a prism extruded from a slab's cap face, a complement box the slab
was subtracted from, and a surface extracted from the slab all descend from slab faces and would
resolve as "the slab", after which a boolean finds the same body among its tools and its targets
and fails with `BOOLEAN_INVALID` (measured live 2026-09-05 on every fast-method run, including a
single radial slab). Two restrictions close this: every helper body carries a `waffleItHelper`
body attribute the moment it exists (pattern instances inherit it from the tagged unit cube), and
the slab query is the solid bodies among the descendants minus the tagged ones. The sheet metal
conversion additionally pins the slab bodies to a concrete list before extracting surfaces from
them.

### 3.4 Trimming and the cap rule

One `SUBTRACT_COMPLEMENT` boolean with the body as the kept tool and every slab as a target
leaves each slab as the material it shares with the body, possibly in several pieces, and removes
slabs that miss the body entirely.

When normalization is on, the cap rule then deletes every piece that lacks a start cap face or an
end cap face, since such a piece never spans the full thickness. The rule runs again after
normalization, where it is also what removes the thin islands a subtraction can leave behind: an
island is exactly a piece with at most one cap. With normalization off the slabs are the raw
material the body occupies, single-cap pieces included; contiguous Pancake slices then tile the
body exactly (the live sphere run reproduces the sphere's volume to twelve digits), and dropping
the two polar caps would have been the cap rule's doing, not the user's.

### 3.5 Cross slots

For each pair of parallel sets `(A, B)`, the slot direction is `d = normalize(cross(nA, nB))`.
Where slab `A_i` crosses slab `B_j`, the crossing cell is a column running along `d`, bounded by
the body, with a parallelogram cross-section whose sides are one thickness (a `t x t` square for
perpendicular families, a 60-degree rhombus in the honeycomb). Family `A` loses the half of each
cell on the positive `d` side and family `B` loses the negative half, so the two families slide
together from opposite sides. For Waffle this puts slots into the X slabs from the frame's
positive Z side, which is what the shipped version did.

Cells are computed with two operations per pair: an identity `opPattern` copies the `B` slabs
without attributes, and a `SUBTRACT_COMPLEMENT` with the `A` slabs as kept tools reduces the copies
to the shared material. A cell that the body enters and leaves more than once along `d` arrives
as several bodies, each handled on its own.

Each cell body is measured with `evBox3d` in each family's own tool frame: X along that family's
normal, Z along `d`, so Y runs across the family's slab in its plane. With `m = 0.05 t`, in the
respective frames:

```
tool cut from A:  [x0 - m, x1 + m] x [y0, y1] x [mid, z1 + m]
tool cut from B:  [x0 - m, x1 + m] x [y0, y1] x [z0 - m, mid]
```

The X margin runs along the cut family's own normal, where it has no material beyond its caps, so
it only keeps tool faces off cap faces. The Y extent is the cell's extent across the slab, which is
the width a straight through-slot with walls perpendicular to the caps needs for the other slab to
pass: `t` for perpendicular families, and `t (1 + cos angle) / sin angle` in general, `5.196 mm`
for 3 mm stock at 60 degrees, where the crossing slab sits diagonally in the slot and touches it at
two corners. This is the same width the exact normalization would produce from an oblique cut, so
the slot is flat-cut before normalization and no oblique face ever exists. (A tool aligned with the
other family instead cuts the exact oblique intersection; the live run of that variant made
`opCreateOutline` fail with `IMPRINT_FAILED` on honeycomb complements, so it was dropped.) The
margin past the cell's end along `d` keeps the tool clear of a body face that happens to be flat
there. Two cell fragments in the same column closer than `m` along `d` would have that much nibbled
from the wrong half; the geometry that produces this, a void narrower than a twentieth of the sheet
inside the body, is not something a waffle can represent anyway.

**Individually oriented slabs against a parallel family (Pie ribs against discs, Banana slabs
against layers).** The same tool arithmetic applies with two changes. Cells are computed one slab
at a time (copy the family, keep what it shares with that slab), because slabs of such a set touch
each other along their bisectors after section 3.9 and a cell body shared by two slabs could not
be attributed to either. And the slot direction comes from the slab rather than from a cross
product of family normals: a rib's own outward direction (its plane `x`), and for a curve slab the
cross product of its normal with the family normal, sideways across the path. The family loses the
half of each crossing on the positive side of that direction and the slab the other half, so a
disc's slots open at its rim and a rib's slots open toward the axis, and a rib slides into the
disc stack radially, one rib at a time; a curve slab likewise slides into the layers from one side
of the path. Family tools are cut in one boolean; each slab is cut only by its own tools so that a
neighbor it touches is left alone. Live on the sphere: 13 Pie pieces and 10 Banana pieces, every
face flat-cut, zero interfering pairs among the pieces.

Every tool box for a family is one instance of a unit cube under a non-rigid transform: a
diagonal scaling to the box's side lengths, a translation to its minimum corner, then the cell
frame's `toWorld`. One `opPattern` per family, one `SUBTRACTION` per family. `opPattern`'s
documentation states that transforms need not be rigid; this is the one mechanism in the refactor
that no previous version of the feature exercised, and section 6 verifies it first. The fallback
if it proves unsupported is one `fCuboid` per box in the cell frame followed by one rigid
`opTransform` of all of them.

### 3.6 Normalization

A slab can be cut from flat stock only where it spans the full thickness. Define the slab's
**core** as the set of cap-plane points whose entire column through the thickness lies inside the
slab. Normalization replaces the slab by `core x [-t/2, +t/2]`. Slot walls are parallel to the
slab normal and so are already part of the core, which is why normalization runs after slotting.

**Exact method (the complement outline, Lana's recommendation).** Enclose the slab in a box whose
two large faces coincide with the cap planes and whose footprint exceeds the slab's by one
thickness on every side. Subtract the slab from the box, keeping the slab: the remainder is the
complement `C`, a solid whose projection along the normal is exactly the footprint minus the core,
because a cap-plane point is outside the core precisely when some point of its column is outside
the slab, that is, inside `C`. `opCreateOutline` of `C` onto a construction plane through the slab's
mid-plane gives that region as a sheet; thickening it `1.5 t` to each side and subtracting it from
the slab leaves the core. The oversized footprint guarantees `C` has a rim, so the outline is never
empty when the slab is not already full-thickness, and a slab with no core at all is removed
entirely. The target is a construction plane rather than one of the slab's own cap faces so that
no projected curve lands on an existing edge of the target.

This is more stable than outlining extracted boundary patches for two reasons. The outline
operates on a closed solid rather than on open surface patches, so saddles and domes are faces of a
body with a well-defined shadow. And no face classification is needed: the shipped version had to
decide which faces were "abnormal" with a parallel-to-direction query, which misses faces that are
nearly parallel and treats any face it cannot classify as needing projection.

The thicken reach of `1.5 t` from the mid-plane spans `[-1.5t, +1.5t]`, which is why islands
cannot survive: every column outside the core is cut through with a full thickness to spare on
each side. `offsetFaces`, the optional argument sheet metal's own boolean
passes to `opCreateOutline`, is not passed; its documented semantics concern non-planar targets,
and the plain shadow is the defined quantity here.

**Fast method (cap intersection).** The core is contained in the intersection of the two cap
regions, and equals it unless the slab boundary turns back on itself within one thickness (a
groove or dimple narrower than the sheet). The fast method extrudes every start cap face into a
prism reaching from `0.5 t` behind the cap to `1.5 t` past it, keeps the slab material inside those
prisms with one `SUBTRACT_COMPLEMENT`, and repeats from the end caps in the opposite direction.
Four operations per batch, no outline. It is exact for convex bodies and for any body whose
surface is monotone across each slab.

This is the precision-versus-performance choice Lana suggested. The dialog keeps the shipped
"Normalize geometry" toggle and adds a method selector under it, so existing instances keep
normalizing and default to the exact method.

**Fallback.** A slab whose complement outline throws is normalized by the fast method instead,
and the feature reports how many slabs did so as feature info. The count is reported even when
it is zero-free of surprises only because the report is skipped at zero; a run that fell back is
never silent.

**Batching.** Parallel slabs are processed in one batch per set whenever the spacing exceeds
`2.5 t`, the bound at which one slab's tools (reach `2 t` from its mid-plane) stay clear of its
neighbors' material (which begins `spacing - t / 2` away). Tighter spacing, including contiguous
stacked slices, processes each slab on its own. Radial and curve slabs always process singly,
since their slabs cross each other and a batched complement would subtract a neighbor's material
from the wrong box.

### 3.7 Sheet metal conversion

Unchanged in mechanism and still bound by `docs/featurescript-guides/SHEET_METAL_GOTCHAS.md`: the
feature function is named `sheetMetalStart`, the feature is defined with
`defineSheetMetalFeature`, the start cap faces are extracted with a sub-id, the solid slabs are
deleted, and `annotateSmSurfaceBodies` and `updateSheetMetalGeometry` are called with the base id.
Every helper body the pipeline creates is deleted before this stage so that `qCreatedBy(id,
EntityType.BODY)` resolves to the extracted surfaces alone.

### 3.8 Operation ids

Every operation id is `id + unstableIdComponent(n) + label`, from one generator per feature
invocation. The unstable component comes first so each operation has its own parent and no parent
id recurs at two separated points in the history, which is the contiguity rule that section 6 of
the sheet metal guide records. Labels are for reading the operation history in the profiler; they
carry no identity. Creating functions return the ids they used; nothing reconstructs a sibling's
id string. This follows the standing rule in the repository that a thrown operation still registers
its id, so any retry or fallback under a reused name would die on the duplicate and mask the real
failure.

### 3.9 Slabs of one set that cross each other

Pie ribs all contain the axis and Banana slabs converge inside every bend, so a single set can
intersect itself. Each such set is resolved before slotting by trimming consecutive slabs against
each other: for neighbors `k` and `k+1` the bisector is the plane through their crossing line
(`intersection(plane, plane)`) whose normal is the sum of the two normals, which for consistently
oriented normals is the plane of points equidistant in angle from both. Each slab keeps the side
of the bisector holding its anchor: `opSplitPart` with the bisector as a `Plane` tool, oriented so
the anchor is in front, and `KEEP_FRONT`. A slab the bisector does not touch is left alone. The
result is a Voronoi partition of the crossing region by slab, so no two slabs of the set share
volume: the live Pie run reports zero interfering pairs among eight half-ribs both raw and
normalized. Cyclic sets (Pie, closed Banana paths) also pair the last slab with the first.

The cut faces are oblique through the thickness. With normalization off they stay, and the slabs
are exact wedges that only abut. With normalization on, the exact method removes them and every
rib ends on a vertical inner edge at the clearance radius, which is why Pie needs no core-radius
parameter to keep ribs from colliding (a deliberate larger core for a central post remains an
option, section 7). For a Banana path whose body extends beyond a local center of curvature, the
material past the center is removed from every slab, since it belongs to none of them; the
typical use, slabs along the spine of an elongated body, never reaches it.

## 4. Dialog and compatibility

Parameter ids that existed in the shipped version keep their names so that existing instances
regenerate unchanged: `selectedBody`, `planeSpacing`, `matThick`, `defRefFrame`, `referenceFrame`,
`normalizeGeometry`, `outputSheetMetal`, `bendRadius`, `kFactor`, `minimalClearance`,
`deleteInputBody`.

New parameters, with the defaults an old instance receives through the feature's defaults map:

| parameter | shown when | default |
| --- | --- | --- |
| `slicingMode` | always | Waffle |
| `radialSliceCount` | Pie | 6 |
| `curveEdges`, `curveSpacing` | Banana | none |
| `crossMembers` | Pie, Banana | true |
| `cutCrossSlots` | Waffle, Honeycomb, and Pie or Banana with cross members | true |
| `normalizationMethod` | normalize geometry is on | Exact |

`planeSpacing` is shown for Pancake, Waffle and Honeycomb and, with cross members on, for Pie and
Banana, where it spaces the discs or layers. The reference frame is offered in every mode: it is
the Pie axis and the cross-member normal. The mode enum lists Waffle first so that it is the
default for both new and pre-existing instances. The enum values are `WAFFLE`, `HONEYCOMB`,
`PANCAKE`, `PIE`, `BANANA`; the normalization methods are labeled `Exact` and `Fast`.

## 5. Operation budget

Onshape operations per stage for a two-direction waffle of `N` slabs per direction with `N^2`
crossings, ignoring evaluations:

| stage | shipped | refactor |
| --- | --- | --- |
| slabs | `12 N` | 4 |
| trim | 1 | 1 + at most 1 delete |
| cross slots | `2 N + 2 N^2 + 4` | 7 |
| normalization, exact | `6 x 2 N` | `2 N + 8` (batched) |
| sheet metal | 3 | 3 |

For `N = 10` that is roughly 460 operations against roughly 45. This is an operation count, not a
timing; only the Onshape compute-time readout is a measurement, and none has been taken yet.

Pie with `N` planes (`2N` half-ribs) and `M` discs costs more per slab because ribs are neither
parallel nor batchable: neighbor trimming is `2` splits per rib, mixed slotting is `3` operations
per rib plus `2` for the disc tools plus `1` boolean per rib, and exact normalization is about `7`
operations per rib and `2M + 8` for the discs. Around `14 N + 2M + 15` in all; roughly 130 for four
planes and five discs. Banana with `K` slabs is the same shape with `K` in place of `2N`.

## 6. Verification plan

All live work goes through `profiler-tools/` over the browser session, into a fresh Feature
Studio and a fresh Part Studio in the live document so the shipped tab and its Part Studios are
untouched. The evaluation endpoint (`eval-fs.mjs`) runs each check against a scratch copy of the
Part Studio and returns console and result together.

Checks, each stating the quantity it reads:

1. **Non-rigid pattern.** Pattern a unit cube with one diagonal-scaling transform and read
   `evBox3d` of the instance: the side lengths must equal the scaling. This gates the slot tools
   and the complement boxes.
2. **Slab placement on a rotated frame.** A box body with a mate connector rotated 30 degrees;
   every slab's `evBox3d` in the frame must span exactly `t` along its normal, and the slab count
   must equal the analytic `floor(max / s) - ceil(min / s) + 1` per direction.
3. **Trim volume identity.** Stacked mode with spacing equal to the thickness on a convex body:
   the summed slab volume must equal the body volume to within tolerance, since contiguous slabs
   tile it.
4. **Slot pairing.** For every crossing, the upper slab's slot depth plus the lower slab's slot
   depth must equal the cell height, measured as the `d` extent of the cell before slotting. Slot
   count per slab must equal the number of slabs it crosses.
5. **Honeycomb has no triple crossings.** After slotting a cylinder in Honeycomb mode, every slab
   piece that was one body after trimming must still be one body; a triple crossing would sever a
   B slab. The three pairwise cell counts must equal the analytic line-crossing counts of the
   kagome pattern inside the cylinder's footprint.
6. **Exact normalization on a sphere.** Every face of every normalized slab must be either
   parallel to the slab plane or parallel to the slab normal (`qParallelPlanes` and
   `qFacesParallelToDirection` together must cover all faces). Each slab's cap area must equal the
   area of the smaller of its two cap regions before normalization, which for a sphere is the
   analytic core.
7. **Exact versus fast agreement.** On a sphere and on a torus the two methods must agree in
   volume per slab; on a body with a groove narrower than `t` they must disagree, and the exact
   result must be the smaller.
8. **Islands.** After exact normalization on a body with a shallow draft face, the number of
   bodies per slab must equal the number of connected core components, and no body may lack a
   cap.
9. **Radial and curve generators.** Radial: `N` planes all containing the frame Z axis (each
   plane's `origin` projected onto the axis equals itself and `dot(normal, zAxis) = 0`). Curve:
   plane normals equal the path tangents at the sampled parameters.
10. **Sheet metal.** The converted result must show the feature's own name in the flat pattern
    context and produce one flat per slab piece.
11. **No self-intersection within a set.** `evCollision` over all pieces of a Pie or Banana result
    must report no `INTERFERE` pair (abutting pairs are expected along the bisectors); the Pie
    ribs' inner edges must sit at `t / 2 tan(π / 2N)` along each rib, so that adjacent corners meet
    at `t / (2 sin(π / 2N))`.

## 7. Open questions and later work

- **Pie core.** Ribs now end at the clearance radius by construction (section 3.9). A larger,
  user-given core for a central post would be one more cylinder subtraction from the ribs, and
  the discs could optionally be bored to match.
- **Cross-member direction.** Cross members are always perpendicular to frame Z. Banana on a path
  that is not roughly planar in a frame-Z plane may want the layer normal chosen from the path's
  own best-fit plane instead.
- **Slot clearance and kerf.** The slot width is exactly `t` in Waffle and `t (1 + cos 60) /
  sin 60` in Honeycomb (section 3.5), with no clearance in either. A clearance parameter is one
  number in the tool box arithmetic and belongs in the dialog once the baseline is verified.
- **Suite or single feature.** The owner's intent was a suite of features. The refactor is one
  feature with a mode selector because every mode shares the pipeline; splitting the dialog into
  separate feature types is a presentation choice that can be made without touching the pipeline.
- **Performance.** Section 5 is an operation count. A profiled run of the shipped and refactored
  code on the same fixtures is the measurement that decides whether the fast normalization is
  worth its inexactness in practice.
- **`offsetFaces`.** Whether passing the complement's two cap-plane faces to `opCreateOutline`
  changes robustness on hard bodies is untested; it is the one lever the sheet metal boolean pulls
  that this design does not.

## 9. Live results, 2026-09-05

Code in the "Waffle It Refactor" Feature Studio (`5443b425b65e8708c194bbb5`), evaluated through
`profiler-tools/eval-fs.mjs` against a scratch copy of the "Waffle It Refactor Tests" Part Studio
(`d0377090f488c4f7544c093b`), whose one inserted instance exists only to make the module
resolvable. Fixtures are built inside the script: a sphere of radius 40 mm, a cylinder of radius
40 mm and height 30 mm, a circle of radius 20 mm as the curve, 3 mm stock throughout. "Flat-cut"
means every face of every piece is either parallel to the slab plane or parallel to the slab
normal.

| mode | fixture | pieces | flat-cut | total volume, mm^3 | note |
| --- | --- | --- | --- | --- | --- |
| Waffle, exact | sphere, spacing 10 | 14 | all | 128713.02 | central slab cap 4301.59 against 4301.4 analytic (core disk minus seven slot strips) |
| Waffle, fast | sphere, spacing 10 | 14 | not measured | 128713.02 | identical to exact |
| Honeycomb, exact | cylinder, spacing 12 | 20 (7, 7, 6) | all | 68128.74 | every slab one body, so no triple crossing; no outline fallback |
| Pancake, off | sphere, spacing 3 | 27 | not applicable | 268082.573 | equals the sphere's 268082.573 |
| Pie, off / exact / fast, before half-ribs | sphere, 4 planes | 4 | all (exact) | 60281.29 / 60233.76 / 60233.76 | exact and fast agree; full planes, overlapping at the axis |
| Banana, exact, before neighbor trimming | sphere, spacing 30 | 5 | all | 75292.19 | all five planes pass through the center by the fixture's construction |
| Pie ribs, raw | sphere, 4 planes | 8 | caps only | 56817.08 | zero interfering pairs after bisector trimming; each cap lost the 289 mm^2 wedge strip (2220.6 against 2509.6 untrimmed) |
| Pie ribs, exact | sphere, 4 planes | 8 | all | 53295.23 | inner edges at 3.621 mm along the rib, corners meeting at 3.92 mm = t / (2 sin 22.5 deg) |
| Pie with cross discs, exact | sphere, 4 planes, spacing 15 | 13 (5 discs, 8 ribs) | all | 94469.94 | zero interfering pairs after slotting; rib slots on the axis side, disc slots at the rim |
| Banana with cross layers, exact | sphere, spacing 30, layers 15 | 10 (5 layers, 5 slabs) | all | 76911.41 | zero interfering pairs; slabs are Voronoi wedges, two smaller at the 5.66 mm sampling gap of the closed path |

Every normalized piece's volume equals its start cap area times the thickness (for instance
4532.775 = 3 x 1510.925 on the central honeycomb slab), so each piece is a prism. No notices were
raised on the final run.

Section 6 checks covered so far: 1 (every slot tool and complement box is a non-rigid pattern
instance), 3 (volume identity), 5 (no triple crossings), 6 (flat-cut faces and the analytic cap on
the sphere), 7 (exact and fast agree on the sphere; the groove case is untested), and 9 in part
(radial normals lie in the frame XY plane at 0, 45, 90 and 135 degrees; curve normals equal the
tangents). Still open: 2 (rotated frame), 4 (slot depth pairing), 8 (islands on a draft face), 10
(sheet metal). The runs predate the final mode names; the geometry is unchanged by the renaming.

Three defects were found and fixed on the way, each recorded where it belongs: descent-based slab
queries absorbing helper bodies (section 3.3), other-family tool frames breaking the outline
(section 3.5), and the cap rule discarding raw material with normalization off (section 3.4).

## 8. Forum thread, December 2025 to January 2026

Lana (Onshape) first suggested shaving time off the sheet metal step by using the outline of the
complement to the slice, then, after reading `normalizeSliceGeometryForLasercutting`, recommended
replacing the projection approach with it: build an oversized box containing the slice with
coincident flat sides, subtract the slice keeping the tool, compute the outline of the complement,
thicken, subtract. She expected equal performance and better stability on thin slices and bad
geometry, and suggested a precision-versus-performance option. The owner reported floating islands
where the thicken did not fully clip, and outline failures on saddle and dome patches, and was
considering isocline or self-shadow splits for those. Section 3.6 adopts the complement, which
removes the need to classify or split boundary patches at all, and section 6 item 5 is the test
that decides whether saddles and domes still need any special handling.
