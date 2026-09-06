# Wallpaper Pattern — rebuild plan

**Feature:** `custom-features/wallpaperPattern.fs` (`wallpaperPattern`, core to be exported as `buildWallpaperPattern`)
**Tester:** `custom-features/wallpaperPatternTester.fs` (to be written; selection-free, runs through the evaluation endpoint)
**Dev document:** `5be22075e358a4dd485ff287` / workspace `5ac56ef8f2e1463e5a60846b`; Feature Studio 1 is
`a66af0b01988a48a7cd7eb1d`, Part Studio 1 is `d21b81e6b147f72702a3cabb` (two extrudes and one broken
Wallpaper pattern feature).
**Target:** FeatureScript 3070.

## Status (2026-09-04)

Built and live-verified through §8 step 5 for part patterns. The feature compiles with zero
notices and the feature-specs endpoint lists all 27 parameters. The tester tab
(`37ee26ed87c326e2be32243f`, "Wallpaper Pattern Tests") passes every check through the evaluation
endpoint: all seventeen tables (size, identity, integrality, metric, closure, and the
group-identity oracle of §7.1), dialog resolution, frame, and the five geometry fixtures. The
feature function itself, run against Part Studio 1's extrude with p4g and the overlay on, created
the expected 31 bodies.

Not yet exercised live: face patterns and feature patterns through `applyPattern` (§7.4), the
dialog by hand, and everything in §6. The old draft this replaced is described in §2.

Two constraints of the precondition analyzer shaped the final dialog code and are worth knowing
before touching it (a feature that fails analysis still compiles but vanishes from the insert
list, and only the Feature Studio's notices pane says why; `profiler-tools/fs-annotations.mjs`
reads it):

- An enum used as a parameter type must be exported from the feature's own module. The standard
  `patternTypePredicate` and `booleanStepTypePredicate` declare `PatternType` and
  `NewBodyOperationType`, so the file carries `export import` of `patternCommon.fs` and `tool.fs`.
- A parameter may be declared exactly once in the whole precondition, however exclusive the
  branches are. Each question is therefore declared a single time under the union of the
  conditions that need it, the way Query Variable Plus declares its shared inputs.

---

## 0. TL;DR

1. **One mechanism for all seventeen groups.** Each wallpaper group is a *table* of 2x2 integer
   matrices with fractional translations, written in lattice coordinates straight out of the
   International Tables. Every group becomes data; the code that turns a table into world
   transforms is written once. The old feature hand-built each group from mirror planes and
   rotation axes and got most of them wrong (§2.2).
2. **The user answers at most three small questions, never picks from seventeen names.**
   Rotation order, then mirror lines, then one follow-up that depends on the first two
   (glides, staggered rows, or mirror placement). Every path ends at exactly one group and every
   group is reachable (§4). The group name is reported back in the feature info.
3. **The lattice is chosen by the group, not by the user.** Square groups get one length,
   hexagonal groups get one length, rectangular groups get two, oblique groups get two plus an
   angle. The dialog shows exactly the free parameters and nothing else, so it is impossible to
   ask for a p4 pattern on a non-square lattice.
4. **A frame pick, not a world origin.** Every symmetry operation acts about the cell origin.
   The old code rotated and mirrored about the *world* origin, so the pattern was only right when
   the seed sat there — the single biggest reason it "never worked" (§2.3). The rebuild takes one
   plane or mate connector for the frame plus an optional origin point.
5. **Part, face, and feature patterns for free** by reusing the standard library's
   `patternTypePredicate` and `applyPattern`, exactly as `linearPattern` does (§5).
6. **Correctness is checked arithmetically before any geometry is built.** A closure test over
   all seventeen tables (each product of two table entries must land back in the table modulo a
   lattice translation) catches the entire class of bug the old feature had, and it runs through
   the evaluation endpoint without a Part Studio watcher (§7).

---

## 1. What it is

Take a seed (parts, faces, or features) and tile the plane with it under one of the seventeen
wallpaper groups: the seed is copied under every symmetry of the group within a chosen window of
lattice cells. The result is a genuinely symmetric pattern — mirrors, glides, and rotation
centers all land where the group says they do — rather than a rectangular array with a few
extra copies sprinkled in.

Typical uses in this shop: perforated panels, decorative screens and grilles, textured
surfaces, and any repeating cutout where a plain linear pattern looks mechanical.

## 2. Postmortem of the existing feature

Read `custom-features/wallpaperPattern.fs` alongside this section; every defect below is
checkable against the file.

### 2.1 The dialog cannot express every group

The group is derived from three controls: rotation order (1, 2, 3, 4, 6), a Reflections
checkbox, and a Glide reflections checkbox. That is 5 x 2 x 2 = 20 combinations for 17 groups,
but the mapping in `determineWallpaperGroup` collapses several and never emits two of them:

| Group | Reachable? | Why |
| --- | --- | --- |
| cmm | **No** | Order 2 has four combinations and they are spent on p2, pmm, pgg, pmg. |
| p31m | **No** | Order 3 only distinguishes "reflection or not", which yields p3 and p3m1. |
| p4m | Yes | But the Glide checkbox is ignored whenever Reflections is on, so p4m and "p4m with glides" are the same thing while p4g needs Glide *without* Reflections — a distinction no user would guess. |
| cm vs pg vs pm | Yes | cm requires ticking both boxes; the difference between a mirror plus a glide (cm) and a mirror plus a *perpendicular* glide (pmg) is invisible in the UI. |

The rotation-order-plus-checkboxes model fails because two of the decisions that separate the
groups are missing from it: whether alternate rows are staggered by half a cell (pm vs cm,
pmm vs cmm), and whether the mirror lines pass through every rotation center or run between
them (p3m1 vs p31m, p4m vs p4g). The rebuild keeps the question-by-question shape, which is how
a user actually thinks about symmetry, and adds those two questions (§4).

### 2.2 The symmetry tables are wrong for most groups

`symmetryTransforms` should return a set of coset representatives of the lattice in the group
— the operations that, together with all lattice translations, generate the pattern. Checked
against the general positions in the International Tables (§3.3):

| Group | Expected size | Code size | Defect |
| --- | --- | --- | --- |
| pmg | 4 | 4 | Includes a 2-fold rotation about the origin. In pmg the rotation centers sit a quarter cell off the mirror lines; the origin rotation is not in the group, so the four copies do not have pmg symmetry. |
| pgg | 4 | 4 | Same defect: the 2-fold rotation is placed at the origin instead of at the quarter points. |
| cm, cmm | 2 / 4 (rhombic) or 4 / 8 (rectangular) | 2 / 4 | Uses a mirror across the cell diagonal, which is only a lattice symmetry when the two lattice vectors have equal length; the dialog lets them differ and forces a 90 degree angle, giving a rectangular lattice on which the diagonal mirror is not a symmetry. |
| p4g | 8 | 6 | Both glides use the same half-translation along direction one; the two diagonal mirrors are missing. |
| p3m1 | 6 | 6 | Built for a 60 degree basis with mirrors along direction one and both diagonals. Only one of the three mirror lines through the origin is chosen correctly for that basis. |
| p31m | 6 | 5 | One mirror short; only two of the three mirror lines through the origin are generated. |
| p6m | 12 | 9 | Three mirror lines instead of six. |
| p4, p6 | 4 / 6 | 4 / 6 | Correct, but the dialog allows a second length that breaks the square or hexagonal lattice, and the code silently accepts it. |

A wrong coset set does not fail. It regenerates green and produces a pattern whose symmetry
group is something other than the one in the feature's info string — the same "wrong answer
with a green check" failure this repo has already learned to distrust in tracking-query work.

### 2.3 Everything is about the world origin

`rotationAround` and `mirrorAcross` are built on an axis and planes through
`vector(0, 0, 0) * meter`. The base plane pick contributes only its normal. So mirrors are taken
about the world origin no matter where the seed or the base plane is, and the pattern is correct
only when the seed happens to be positioned there. There is no origin control at all.

### 2.4 Smaller things that also go

- The direction pick and the base plane are independent, so a direction not in the plane
  produces a skewed lattice with no warning.
- The lattice angle is fixed at 60 or 90 degrees; there is no oblique lattice, so p1 and p2 are
  restricted to rectangular cells.
- Only bodies can be patterned. No face patterns, no feature patterns, no boolean union with the
  seed.
- Debug lines for the cell are always drawn and cannot be turned off.
- Instance names are bare integers, which is fine for parts but gives feature patterns no stable
  identity across count changes.
- `append` in a triple loop; the repo's rule is to preallocate hot arrays.
- FeatureScript 2679 with a dozen fine-grained imports; the standard `geometry.fs` import at 3070
  covers all of it.

## 3. The mathematics

### 3.1 Lattice systems

Every wallpaper group lives on one of five lattice types. The lattice is a consequence of the
group and is never chosen independently.

| Lattice | Groups | Free parameters | Basis |
| --- | --- | --- | --- |
| Oblique | p1, p2 | lengths of a and b, angle between them | any |
| Rectangular | pm, pg, pmm, pmg, pgg | lengths of a and b | 90 degrees |
| Centered rectangular | cm, cmm | lengths of a and b (the rectangular conventional cell) | 90 degrees, with a centering translation of (1/2, 1/2) |
| Square | p4, p4m, p4g | length of a | b = a rotated 90 degrees |
| Hexagonal | p3, p3m1, p31m, p6, p6m | length of a | b = a rotated **120** degrees |

The hexagonal basis at 120 degrees is the International Tables convention and the one the
tables in §3.3 are written for. The old code used 60 degrees, which is a valid lattice but
makes every hexagonal table below wrong; the tester's metric check (§7.1) exists to catch
exactly that kind of mismatch.

For cm and cmm the rectangular conventional cell is used, with four and eight operations per
cell, rather than the primitive rhombic cell with two and four. Designers think of these as
"brick" or "diamond" patterns with a width and a height, and the conventional cell is what they
will measure. The cost is a slightly longer table; there is no other difference.

### 3.2 Frame

The user supplies a plane (planar face, construction plane, or mate connector). `evPlane` gives
its origin, x direction, and normal. Then

```
a = rotate(plane.x, plane.normal, rotationOffset) * lengthA
b = rotate(a / |a|, plane.normal, gamma) * lengthB
o = origin point pick if given, else plane.origin
```

with `gamma` fixed by the lattice system (§3.1) except for the oblique lattice, where it is a
dialog parameter. A mate connector is the recommended pick because its origin is exact; a planar
face's plane origin is wherever the kernel put it, which is why a separate origin pick exists.

The frame matrix has columns `a`, `b`, and `normal` (the first two divided by one meter so the
matrix is unitless), and maps lattice coordinates `(x, y, z)` to world points
`o + frame * (x, y, z)`.

### 3.3 The group tables

Each group is a list of pairs: a 2x2 integer matrix acting on lattice coordinates, and a
translation in fractions of a cell. A point at lattice coordinates `p` maps to
`matrix * p + translation`. The lists below are the general positions from the International
Tables, Volume A, with the standard origin choice for each group; the origin is always on a
highest-symmetry element (a rotation center where there is one, otherwise a mirror line). Written
as the image of `(x, y)`:

```
p1    (x,y)
p2    (x,y) (-x,-y)
pm    (x,y) (-x,y)
pg    (x,y) (-x,y+1/2)
cm    (x,y) (-x,y)  and each of those shifted by (1/2,1/2)
pmm   (x,y) (-x,-y) (-x,y) (x,-y)
pmg   (x,y) (-x,-y) (-x+1/2,y) (x+1/2,-y)
pgg   (x,y) (-x,-y) (-x+1/2,y+1/2) (x+1/2,-y+1/2)
cmm   (x,y) (-x,-y) (-x,y) (x,-y)  and each of those shifted by (1/2,1/2)
p4    (x,y) (-x,-y) (-y,x) (y,-x)
p4m   p4 plus (-x,y) (x,-y) (y,x) (-y,-x)
p4g   p4 plus (-x+1/2,y+1/2) (x+1/2,-y+1/2) (y+1/2,x+1/2) (-y+1/2,-x+1/2)
p3    (x,y) (-y,x-y) (-x+y,-x)
p3m1  p3 plus (-y,-x) (-x+y,y) (x,x-y)
p31m  p3 plus (y,x) (x-y,-y) (-x,-x+y)
p6    p3 plus (-x,-y) (y,-x+y) (x-y,x)
p6m   p6 plus (-y,-x) (-x+y,y) (x,x-y) (y,x) (x-y,-y) (-x,-x+y)
```

Sizes: 1, 2, 2, 2, 4, 4, 4, 4, 8, 4, 8, 8, 3, 6, 6, 6, 12. These are transcribed by hand and
must not be trusted until the closure test in §7.1 passes; that test is the reason the tables
can be trusted afterwards.

In pm, pg and pmg the two lattice directions are not interchangeable (the mirror lines of pm run
along b; the glides of pg run along b; the mirrors of pmg run along b and its glides along a). A
"Swap directions" toggle exchanges a and b for the user without adding a second table.

### 3.4 From table to world transform

For each table entry and each cell `(i, j)` in the window:

```
lifted      = the 2x2 matrix embedded in a 3x3 identity (the normal direction is fixed)
linear      = frame * lifted * inverse(frame)                      unitless 3x3
translation = o + (t1 + i) * a + (t2 + j) * b - linear * o          a length vector
instance    = transform(linear, translation)
```

`transform(Matrix, Vector)` is `transform.fs:53`. Mirrors come out with determinant -1 and
`opPattern` accepts them; the standard `mirror` feature patterns with such transforms. No
`rotationAround`, no `mirrorAcross`, no per-group geometry.

The identity entry with zero translation in cell `(0, 0)` is the seed and is skipped, as
`linearPattern` skips its own `(0, 0)`.

### 3.5 Symmetry overlay, derived not drawn

With the "Show symmetry" toggle on, the feature draws the cell outline and the symmetry
elements. These are computed from the table, never hand-placed:

- Determinant +1 and not the identity: a rotation. Its centers solve
  `(identity - matrix) * center = translation + shift` for integer shifts. The inverse is not
  integer, so the coset has more centers than lattice points: a half turn has four inequivalent
  centers per cell, a third turn three. Every center in the seed cell and its neighbors is drawn,
  colored by order (red 2, green 3, blue 4, magenta 6); a position shared by two orders shows the
  higher one. The identity-matrix entries of cm and cmm are pure translations and have no center.
- Determinant -1: a reflection. Writing the translation as `glide * along + offset * across`,
  with `along` the eigenvector of eigenvalue +1 and `across` that of -1, the operation maps the
  line through `(offset / 2) * across` with direction `along` onto itself, sliding it by `glide`.
  Lattice shifts of the translation reach the coset's other lines and change the slide by whole
  steps, so a line is a pure mirror when some member of the coset has a whole-number slide and a
  glide line (drawn dashed) otherwise. Getting this right matters: the diagonal of p4g is a glide
  for the table entry but a pure mirror for another member of the same coset.

Centers and lines are drawn for the seed cell and its eight neighbors, in the plane of the
frame, as debug entities. This is also how the user learns where to put the seed: a motif that
straddles a mirror line will overlap its own image. The same two analyses
(`rotationCenters`, `reflectionLines`) are exported and feed the tester's group-identity oracle
(§7.1).

## 4. Dialog

Ordered as the user thinks: what, which symmetry, where, how big, how many. The symmetry is
chosen by answering small questions in order; the group is never named in a control, only
reported back.

### 4.1 The symmetry questions

The standard identification flowchart for plane patterns (Washburn and Crowe's) is run
forwards. At most three questions, and later questions only appear once the earlier answers make
them meaningful.

**Question 1 — Rotation.** Horizontal enum, always shown. Description: "The smallest turn that
maps the pattern onto itself."

| Choice | Meaning |
| --- | --- |
| None | no rotational symmetry |
| Half turn | 2-fold centers |
| Third turn | 3-fold centers |
| Quarter turn | 4-fold centers |
| Sixth turn | 6-fold centers |

**Question 2 — Mirror lines.** Shape depends on Question 1.

| Rotation | Control | Choices |
| --- | --- | --- |
| None, Third, Quarter, Sixth | boolean "Mirror lines" | off / on |
| Half turn | enum "Mirror lines" | None / One direction / Two directions |

"Two directions" is offered only under Half turn because two perpendicular mirror lines always
produce a half turn; offering it under None would let the user describe a pattern that cannot
exist. A boolean and an enum with different names are used rather than one enum whose values
sometimes do not apply.

**Question 3 — the follow-up.** Exactly one of three controls appears, or none.

| Rotation | Mirror lines | Control shown | off → group | on → group |
| --- | --- | --- | --- | --- |
| None | off | boolean "Glide reflections" | p1 | pg |
| None | on | boolean "Staggered rows" | pm | cm |
| Half turn | None | boolean "Glide reflections" | p2 | pgg |
| Half turn | One direction | none — the group is fixed | pmg | |
| Half turn | Two directions | boolean "Staggered rows" | pmm | cmm |
| Third turn | off | none | p3 | |
| Third turn | on | enum "Mirror placement" | p3m1 (Through every rotation center) | p31m (Between some rotation centers) |
| Quarter turn | off | none | p4 | |
| Quarter turn | on | enum "Mirror placement" | p4m (Through every rotation center) | p4g (Between some rotation centers) |
| Sixth turn | off | none | p6 | |
| Sixth turn | on | none | p6m | |

Seventeen rows of outcomes, each group once, no dead ends. The three follow-up controls are
what the old dialog lacked:

- **Glide reflections** — "Alternate copies are flipped and shifted half a cell along the line."
  Without mirrors, this is the only way reflection can enter, and it changes p1 to pg and p2 to
  pgg.
- **Staggered rows** — "Every other row is offset by half a cell, like brickwork." This is the
  centered lattice; it turns pm into cm and pmm into cmm. Described in terms of what the user
  sees rather than as "centered rectangular", which means nothing to a designer.
- **Mirror placement** — "Through every rotation center" or "Between some rotation centers". In
  p3m1 and p4m every rotation center sits on a mirror line; in p31m the 3-fold centers inside
  each triangle are off the mirrors, and in p4g the 4-fold centers are off them. The Show
  symmetry overlay makes the difference visible in the model, which is where a user who is unsure
  will settle it.

Each control carries a `"Description"` annotation with the text quoted above, so the dialog
explains itself without this document.

The chosen group is reported with `reportFeatureInfo` as, for example,
"p4g (4*2), square lattice", so a user working from a reference can confirm the answers landed
where they expected. Both notations are given for that reason only; neither is ever an input.

### 4.2 Everything else

```
Pattern type          (patternTypePredicate: Part / Face / Feature)
Entities              (per pattern type)

Rotation              Question 1
Mirror lines          Question 2
Glide reflections / Staggered rows / Mirror placement     Question 3, when applicable
Show symmetry         boolean, default off

Plane                 ALLOWS_PLANE, 1 pick
Origin                optional vertex or mate connector, 1 pick
Angle                 default 0, rotates direction one in the plane
Swap directions       boolean, shown only for pm, pg, pmg (§3.3)

Cell                  follows from the group:
  Oblique             Length 1, Length 2, Angle between (1 to 179 degrees)      p1, p2
  Rectangular         Length 1, Length 2                                          pm, pg, pmm, pmg, pgg
  Staggered           Width, Height  (of the rectangular conventional cell)      cm, cmm
  Square              Length                                                     p4, p4m, p4g
  Hexagonal           Length                                                     p3, p3m1, p31m, p6, p6m

Count 1, Centered     PRIMARY_PATTERN_BOUNDS
Count 2, Centered     SECONDARY_PATTERN_BOUNDS

Boolean scope         (Part patterns only, booleanPatternScopePredicate)
Reapply features      (Feature patterns only)
```

Enum names are ASCII only, which the annotation lint requires. Everything an answer fixes is
hidden, not greyed out. Hidden parameters keep their values, so changing Half turn to Quarter
turn and back does not lose the second length.

In code the three answers resolve to a `WallpaperGroup` enum value in one pure function,
`resolveWallpaperGroup(definition)`, and everything downstream (§3, §5) sees only the group. The
tester checks that function against the table in §4.1 directly: eleven input combinations, one
expected group each, and the seventeen outputs must be distinct.

## 5. Regeneration pipeline

Mirror `linearPattern` step for step, because it already handles sheet metal, booleans, and
feature patterns correctly and those are the paths most likely to hold surprises:

1. `verifyNoMesh` on the frame pick.
2. `adjustPatternDefinitionEntities` to resolve the seed by pattern type.
3. `remainingTransform = getRemainderPatternTransform(...)` with the frame pick as the reference.
   Feature patterns require the frame to be adjusted by it (this is what `computePatternOffset`
   does with `withTransform`); part patterns since V518 do the same.
4. Build the frame (§3.2), the table (§3.3), and the transform list (§3.4) into a
   `PatternTransforms` map. Preallocate with `makeArray`; the count is known up front.
5. `verifyPatternSize` with `cells * tableSize - 1`.
6. `applyPattern(context, id, definition, remainingTransform)`.
7. `reportFeatureInfo` with the group name and instance count.

Instance names are `i ~ "_" ~ j ~ "_" ~ k` (cell indices and table index), so a feature pattern
instance keeps its identity when the count grows and only the new cells get new names. Centered
windows produce negative `i`, `j`; the string form carries the sign.

The core is an exported `buildWallpaperPattern(context, id, definition) returns map` taking an
already-resolved definition (frame plane, lengths, group, counts), with the feature a thin
wrapper. That is what lets the tester drive it without a dialog.

## 6. Out of scope for the first build, planned after

- **Manipulators**: two linear manipulators for the cell lengths, an angular one for the oblique
  angle and for the rotation offset. Straightforward once the frame exists; not needed to prove
  the feature.
- **Skip instances** with a `TOGGLE_POINTS` manipulator as in `linearPattern`. Needs a stable
  index-to-`(i, j, k)` mapping, which the instance naming above already provides.
- **Fundamental domain overlay**: shading the region of the cell that the seed should occupy.
  The symmetry-element overlay (§3.5) gets most of the value for much less work.
- **Non-planar frames** (patterning around a cylinder) — a different feature.

## 7. Testing

All fixtures live in `custom-features/wallpaperPatternTester.fs` as exported plain functions with
thin feature wrappers, and run through `profiler-tools/eval-fs.mjs` with `MODULE_EID` plus
`CALL`, pointed at the dev document with `OS_DID` / `OS_WID`. No Part Studio watcher.
`run-tests.mjs` is the fallback only if a fixture needs to be seen in the tree.

The loop, from the `profiler-tools` directory with `OS_DID`, `OS_WID`, `OS_UTILS_EID` (the
feature tab), `OS_TESTER_EID` (the tester tab) and `PS_EID` (Part Studio 1) in the environment:

```
FS_EID=<feature tab> SOURCE=../custom-features/wallpaperPattern.fs node push.mjs
FS_EID=<tester tab>  SOURCE=../custom-features/wallpaperPatternTester.fs node push.mjs
FS_EID=<tester tab> node commit-tab.mjs        # rewrites the tester's import to the feature tab's new microversion
FS_EID=<feature tab> node fs-annotations.mjs   # precondition analysis verdict; must show no notices
MODULE_EID=<tester tab> CALL='runAllWallpaperFixtures(context, newId())' node eval-fs.mjs
```

Two things the endpoint needs that were not obvious: the tester module is only resolvable once
the Part Studio references it, so one tester feature was inserted into Part Studio 1 once with
`insert-tests.mjs` and stays there; and a pushed tester's same-document import version is only
rewritten by an editor commit, which `commit-tab.mjs` performs.

### 7.1 Table verification — pure arithmetic, runs first

For each of the seventeen tables:

- **Size** equals the expected order (the list in §3.3).
- **Identity** is present exactly once.
- **Integrality**: every matrix entry is an integer, every determinant is +1 or -1.
- **Closure**: for every ordered pair of entries, the composition (matrix product, and the first
  matrix applied to the second translation plus the first translation) matches exactly one table
  entry with an integer translation difference. This is the test that would have failed pmg,
  pgg, p4g, p3m1, p31m and p6m in the old code.
- **Metric**: with the Gram matrix of the lattice system's basis (§3.1), every entry's matrix
  must preserve it (transpose times Gram times matrix equals Gram). This catches a hexagonal
  table paired with a 60 degree basis, or a square-only operation reaching a rectangular lattice.
- **Identity**: closure and size prove a table is *a* group, not *the* group; p3m1 and p31m, or
  p4m and p4g, have the same size on the same lattice. Two properties settle it, computed from
  the table with the §3.5 analyses: whether a pure mirror line exists, and whether every rotation
  center in the seed cell lies on one. Expected per group, from the groups' definitions (and
  readable off the orbifold names: a digit before the star is a center off the mirrors):

  | Group | pure mirror | all centers on mirrors |
  | --- | --- | --- |
  | p1, pg | no | no rotations |
  | pm, cm | yes | no rotations |
  | p2, pgg, p3, p4, p6 | no | no |
  | pmg, cmm, p4g, p31m | yes | no |
  | pmm, p4m, p3m1, p6m | yes | yes |

  This oracle earned its place on the first run: the plan originally expected cmm to have every
  center on a mirror, and the oracle refused; 2*22 has a half-turn center between the mirrors.

One verdict line per group, and the run fails if any group fails. This test never touches
geometry and takes no meaningful time.

### 7.2 Frame verification

Build a frame from a synthetic plane (origin off the world origin, x direction not along a world
axis), apply the world transform of one reflection entry to a known point, and compare with the
closed-form image. Confirms the conjugation by the frame and the translation term, including
that the origin is the cell origin and not the world origin — the regression for §2.3.

### 7.3 Geometry fixtures, one per lattice system

Each fixture builds an asymmetric motif (a box with a smaller box on one corner, so it has no
symmetry of its own) at a generic position inside the cell, runs `buildWallpaperPattern` for a
2 x 2 window, and asserts:

- **Count**: created bodies equal `4 * tableSize - 1`.
- **Volume**: every instance's volume equals the seed's within tolerance (the transforms are
  rigid).
- **Symmetry**: for each entry of the table as a world transform, map every instance's
  approximate centroid and check it lands on another instance's centroid or outside the 2 x 2
  window. Bodies inside the window that map to nothing mean the pattern does not have the
  claimed symmetry. Centroids come from `evApproximateCentroid`.

Groups to fix: p2 (oblique, 70 degree angle), pmg (rectangular; the old code's worst case),
cmm (centered rectangular; previously unreachable), p4g (square), p31m (hexagonal; previously
unreachable). The remaining groups are covered by §7.1, since the geometry path does not depend
on which table it is handed.

### 7.4 Acceptance on the dev document

Insert the feature on Part Studio 1 against the existing extrude with p6m, Show symmetry on, and
confirm by eye and with `dialog-shot.mjs` that mirror lines pass through the seed's images.
Then a feature pattern of a hole feature on a plate, and a face pattern of a boss, to exercise
the two `applyPattern` paths the old feature never had.

## 8. Build order

1. Done. `wallpaperPattern.fs` rewritten: group tables, lattice lookup, frame, transform builder
   (`buildWallpaperTransforms`, `wallpaperWorldTransform`), feature wrapper. Header references
   this spec.
2. Done. Tester with §7.1 and §7.2; all seventeen groups pass every table check including the
   identity oracle.
3. Done. §7.3 geometry fixtures green for p2, pmg, cmm, p4g, p31m.
4. Done. Full dialog with the three questions, `resolveWallpaperGroup` and its check, cell fields
   by lattice, swap toggle, origin pick, coset-aware symmetry overlay.
5. Part patterns done: the feature function on Part Studio 1's extrude produced 31 bodies for
   p4g. Face and feature patterns go through the same `applyPattern` call but have not been run
   live yet.
6. Done for the index; this document records the state.
7. Manipulators and skip instances (§6) as a separate pass.

Each step's done-when is a passing tester verdict or a named live check, per the repo's rule
against "agreement with the tester" as a completion criterion.

## 9. Decisions taken in this plan

Flagged here so they are visible; each can be reversed before step 1 starts.

- **Question-by-question symmetry choice** (owner's call, 2026-09-04) over a flat list of the
  seventeen group names. The flowchart in §4.1 was chosen because it is the standard way plane
  patterns are identified and each question has a visible meaning; the two questions the old
  dialog lacked are the staggered-rows and mirror-placement ones. The group name appears only in
  the feature info. If an expert path by name is ever wanted, it is a single boolean revealing a
  seventeen-entry enum that feeds the same `WallpaperGroup` value, and nothing downstream changes.
- **Rectangular conventional cell for cm and cmm** (§3.1), because it matches how the cell will
  be measured.
- **International Tables origin choices** for every table, so any external reference can be
  checked line by line against §3.3.
- **Same feature type name** "Wallpaper pattern". The one existing use in the dev document will
  fail on rewrite because its parameters change; it never regenerated correctly, so nothing is
  lost.
- **No backward compatibility** with the old parameter names (owner confirmed 2026-09-04; the
  feature is not deployed anywhere).
