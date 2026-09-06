# Deskware port: OpenSCAD models as configurable Onshape Part Studios

Owner's brief (2026-09-05): nobody has published a working port of OpenSCAD models to Onshape.
Attempt one with the open-source Deskware system (Hands on Katie's design, BlackjackDuck's OpenSCAD,
in the QuackWorks repository under `Deskware/`), redrawing its models as **configurable Part
Studios** in the Deskware document rather than importing STEP. The Part Studios are the deliverable:
anyone can derive or amalgamate them and change the target, which is what the earlier gridfinity
work (hard-coded, not user-extensible) lacked. If it works, the studios become the seed of a
FeatureScript feature or a library of amalgams later.

Document: `d09e75d5b9534b801a533938` / workspace `fa336e4768970e8b13c6e96e`. The tab
"Connector v0.5 v3" holds the STEP the owner imported for comparison (three bodies: positive
connector, negative, negative test), exported from Hands on Katie's Fusion design.

Tooling lives in `partstudio-tools/` (its README covers usage). This document holds the method,
the mapping rules from OpenSCAD idioms to Onshape features, the parity ledger, and the queue.

## 1. Method

1. **Read the SCAD as a program, not as a mesh.** Every Deskware profile is a BOSL2 turtle path
   or a point polygon; every solid is an extrusion, a `roof()` chamfer, a `diff()` with tagged
   removes and keeps, a mirror copy, or an attach. Each of those has a native Onshape feature.
2. **Sketches are compiled, fully constrained, and expression-driven.** `partstudio-tools/sketch.mjs`
   turns a turtle program into sketch entities at the nominal values plus the constraints that
   carry the Onshape expressions (`5 mm - (15 mm - #sideDepth)/2`). Nothing is identified by
   deterministic id; every feature selects its inputs by query on an earlier feature's id, so a
   studio can be rebuilt from nothing and come out identical.
3. **Configuration inputs are the SCAD's customizer variables**, same names in camel case, same
   defaults, sensible ranges. Derived SCAD variables (Plate_Width = Screw_Distance_Apart + 20)
   stay expressions, not inputs.
4. **Parity is measured, not eyeballed.** Each model carries checks that evaluate the studio at
   several configurations through the FeatureScript endpoint and compare every body's volume and
   bounding box against a reference. The reference is OpenSCAD itself rendering the original SCAD
   (`scad-reference.mjs`; development snapshot with `--enable=roof`, BOSL2 on `OPENSCADPATH`),
   read back from STL. The Fusion STEP is a second opinion, not the target: the SCAD is what is
   being ported. Where a part is curved everywhere the planar-face inventory has almost nothing to
   compare, and neither volume nor bounding box can see a MIRROR: a left-handed thread weighs
   exactly what a right-handed one does. A property no measure in the standard set can see needs a
   probe of its own — the thread studio walks a ring of points at the radius only a tooth reaches,
   at two heights, and reads which way the tooth turns as it rises.
5. **One SCAD module, one studio; shared modules are derived.** The HOK connector and its cutout
   tool live in one studio as two bodies; every other part that takes a connector derives the tool
   (or the half connector) with the configuration it needs, which is the amalgam route the owner
   wants to prove.

6. **A BOSL2 primitive that is a construction in its own right becomes its own importable
   element, not geometry inlined into whichever part first needed it** (owner, 2026-09-06, on
   `trapezoidal_threaded_rod`). The test is whether the thing would have to be built again by the
   next OpenSCAD port that calls the same library function. A thread form, a gear tooth, a
   knurl — these are library geometry, and a port tool that rebuilt them per project would be
   doing the work once per caller. They get a configurable studio with the library function's own
   parameters as its inputs, and every part that needs one derives it.

## 2. Mapping rules (OpenSCAD and BOSL2 idiom to Onshape)

| SCAD | Onshape | note |
| --- | --- | --- |
| `turtle([...])` outline, `polygon(pts)` | one constrained sketch loop | `polygon()`'s implied closing edge becomes an undimensioned line; a loop that returns exactly to its start drops one length equation on each of its last two non-parallel lines (closure is implied) |
| `linear_extrude(h)`, `cuboid(anchor=BOT)` | extrude, `depth` expression | `anchor=CENTER` in z is a symmetric extrude (depth is the full depth) |
| `roof()` intersected with the straight extrusion (`chamferProfile`) | chamfer on the cap edges, `qCapEntity(id, CapType.EITHER, EntityType.EDGE)` | identical for chamfers shorter than the thinnest feature; concave corners mitre the same way |
| `cuboid(chamfer=c, edges=[FRONT, BACK])` | chamfer on the edges of those faces: all edges not parallel to the face normal, `qSubtraction(edges, qParallelEdges(edges, normal))` | |
| `face_profile(TOP) mask2d_chamfer(e)` | chamfer of `e / sqrt(2)` on the top cap's edges | `mask2d_chamfer`'s first argument is the chamfer's EDGE (hypotenuse), not its leg; taking it as the leg cost 113 mm3 on the screw mount plate |
| `diff()` with `tag("remove")` / `force_tag("cutout")` | extrude REMOVE (merge scope: everything) | |
| `diff()` with `tag("keep")` | build as a NEW body, shape it, then `booleanBodies` UNION | keeps are unioned after the removes, so the order is remove, then new body, then union |
| `xflip_copy(offset)`, `yflip_copy(offset)` | mirrored turtle program in the same sketch (swap left and right turns; mirror the start and heading), or a feature mirror | `offset` moves the children before mirroring across the plane through the origin |
| `right_half()`, `half_of()` | extrude REMOVE of a half-space rectangle, configured suppression | a split hands the surviving side a new identity, which breaks a configured derive of that body |
| `attach(TOP, LEFT, overlap)` + `spin` | derive at origin, then rotate about a sketched axis line and translate; overlap becomes a `#thickness - 0.01 mm` seat | orientation is read off an OpenSCAD render of the assembled part before it is coded |
| `screw_hole()` (cyl + cone + cyl) | one revolved half-section about its own construction axis, REMOVE | the axis line is constrained through the section's first point so it follows the hole's position |
| `xcopies(n=2)` of a hole | feature mirror across the Right plane | |
| `skin()` between a full profile and a hand-mapped "chamfered" profile (`HOKConnectorDeleteTool`) | extrude plus 0.5 mm chamfer on the cap edges, minus the base edges | the mapped points are exact 0.5 mm offsets except along the base, which stays at y = 0; read the mapped profile edge by edge before assuming "all edges" |
| `path_sweep(profile, [a, b])` along a straight path | extrude of the profile sketch, `depth` the path's length | the profile is drawn on the plane the sweep runs normal to (Right for a part whose width runs along x) |
| `topPlateBuilderShape()` over a 2D outline (roof up, roof down, offset recess) | extrude of the outline, chamfer on each cap's loop of edges, and a REMOVE extrude of the outline offset inward | a straight skeleton truncated at the chamfer height equals a constant-offset chamfer over a CONVEX outline; over a corner rounded tighter than the chamfer is wide it does not, and Onshape refuses where roof() carries on |
| `ellipse(d=)` / `circle()` | a sketch circle, `BTMSketchCurve-4` | a turtle loop cannot hold one: with no straight neighbour to be tangent to, a radius alone leaves the sweep angle free |
| `offset(delta=-d)` on a rounded outline | the same outline drawn with each half-extent and the radius reduced by `d` | OpenSCAD squares off a corner whose radius would go negative, so the radius expression needs a `max(..., 0.05 mm)` floor |
| the same part placed several times (`xcopies` of a delete tool) | ONE derive with mate connectors in its `location` parameter | a second derive of the same source errors; a mate connector carries position and rotation, so no rotate-and-mirror chain is needed |
| `dovetail(taper = ...)`, and any section that shifts along ONE axis as it is swept | a loft between the two end sections | a drafted extrude tilts EVERY side face by the draft angle, which a taper does not; the volumes agree either way, the face normals do not |
| `minkowski(A, B)` | depends entirely on B, and always reduces to a SWEEP or a ROUND | see the note below |
| `cyl()` with chamfers and coaxial cuts (`BasePlateEndRounded`) | ONE revolve of the section those chamfers describe | reading the chamfers back as a section is shorter and exact, where an extrude plus chamfer features would approximate the same thing in several steps |
| `intersection(stretch(A), stretch(B), prism)` (`baseplateEndSquared`) | build the prism, then subtract each roof's COMPLEMENT | `stretch` makes a roof a trim, and a trim wants the solid BELOW the surface, which is a loft and not a chamfer: a chamfer always leaves its inset face on the side it cut from, where a roof's skirt runs the other way, wide at the roof's edge and narrow at its plateau |
| a `roof()` over a shape that is then `rotate()`d | a PLANE at that angle (`cPlane`, line and angle), with everything drawn on it | every number stays at its nominal value and the sketches can be reused; building flat and rotating the body afterwards costs a throwaway body to carry the profile through the rotation, plus the delete |
| `minkowski(A, segment)` where A has been rotated | `sweep` A's profile along an ordinary sketch line | the standard extrude has no direction parameter, so a prism leaning away from its own profile is a sweep or a loft. The sweep's path filter is `ConstructionObject.NO`: hand it a construction line and it errors with nothing to say |
| `trapezoidal_threaded_rod()`, `generic_threaded_rod()` | the thread's tooth as a section in the plane through the axis, swept along a `helix` with the profile direction LOCKED to that axis | an unlocked sweep stands the section normal to the path, which tilts it by the helix's lead angle; BOSL2 turns the section about the axis without tilting it. The core is one extrude, and every end treatment is a revolve |
| `internal = true` on a thread | the SAME construction at `d/2 + 2*$slop`, with the end bevel's sense reversed | an external rod is chamfered IN to its root; an internal mask flares OUT to its crest, filling the last of the grooves so the hole it cuts gets a lead-in |
| `blunt_start = false` | sweep the thread a pitch past each end and trim it with a revolved envelope | that is what the option means: the thread runs full and is cut off square rather than tapering away |
| `blunt_start = true` with any `lead_in_shape` | sweep the thread its OWN length, so its tooth ends on a flat face, and BLEND that face into the crest — a fillet for the curved shapes, a chamfer for the linear one, nothing for the abrupt one | the lead-in is given as an arc length along the helix over which the tooth rises its whole depth, and those are a blend's two setbacks. A shape stated as a length along one face and a depth into another is a blend, whatever curve is drawn through it |
| a lead-in shape's "minimum scale" (BOSL2 stops each curve at 0.05, 0.1, or whatever its radius leaves) | nothing — the blend's own setback leaves the stub | a blend that sets back less than the full depth leaves the rest of the face standing, which is the stub. Asking for it separately would be asking twice |
| a faceting compensation — `1/cos(180/sides)`, `circum = true` | NOT reproduced | it exists so a faceted polygon circumscribes the circle it stands for, and an exact kernel has nothing to compensate. Copied, it would put an internal thread 0.007 mm oversize; the reference render is taken at a resolution where it has all but vanished instead |
| `cuboid(chamfer = c, edges = [...])` where every named edge is PARALLEL | the section those chamfers describe, extruded along them | the shape is a prism, so it is one sketch and one extrude in the axis the section does not vary in — not a loft and not a draft. Both drawer dovetails are this: the box's slot is a plan trapezoid dropped in z, the front's tail the same trapezoid across the drawer, run along it |
| `rect_tube(size, h, wall)` | ONE sketch holding the footprint and its bore, extruded once | `qSketchRegion(id, true)` drops the region inside the inner loop, so a tube is a single profile; the floor `attach`ed inside the bottom is a second extrude, ADD |
| `cuboid(rounding = r, edges = [...])` used as a REMOVE tool | the rounding traced into the cut profile as tangent arcs | the tool's rounded corner is the cut's corner, so `rounding` on a remove reads as a fillet in the material |
| `edge_profile_asym(edges) xflip() mask2d_roundover(r)` on a REMOVE tool | a ROUNDOVER of the finished part's edge, traced into the same cut profile | the `xflip` is what turns a mask that would scoop a fillet into one that rolls the corner over. Where the roll is tangent to the face it rolls into, the profile has to carry on PAST that face rather than close on it: a profile closed on the face meets it at zero angle, in a cusp |
| `attach(..., align = SIDE, shiftout = s)` | `s` clears the ALIGN direction as well as the attach normal | a tool aligned to a face and shifted out stands `s` proud of that face too, so its far end lands `s` past where `inset` alone would put it; that is where the drawer's 0.02 mm offsets come from |
| `0.01` / `0.02` fudge factors | reproduce when they move geometry (attach overlap, shiftout on a hole), drop when they only avoid coincident faces | |

**On `minkowski`.** A Minkowski sum is A translated by every point of B and unioned, so B alone
decides what it means, and every case is either a sweep or a round:

| B | what it is | Onshape |
| --- | --- | --- |
| a segment (a degenerate cylinder or cone of length h) | A swept along that segment | extrude or sweep A by h along the axis |
| a ball of radius r | A offset outward by r with every convex edge rounded to r | offset the body by r, then fillet r |
| a cylinder (r, h) | both at once | offset r in the plane, extrude h along the axis |
| a convex polyhedron | A swept along its edges | no single feature; sweep per edge direction |

Deskware has exactly one, and it is the segment case. `stretch()` in `baseplateEndSquared` sums with
`mirror([0,0,1]) cylinder(r1=0, r2=0.001, h=100)` — a 100 mm segment pointing down, the 0.001 only
there because Minkowski needs a solid rather than a line. So `stretch(X)` means "X and everything
below it", and the module uses it inside an `intersection()` to say "the solid bounded above by this
surface". In Onshape that is a trim: build the prism and cut it with the surface, or subtract a tool
swept down from it. Nothing about it needs a Minkowski operator. Built out in the squared baseplate
end's ledger entry below, where the trim's direction turns out to be the whole difficulty.

Not yet mapped (needed by the queue below): `path_sweep` along an arc (a revolve about the arc's
centre), `trapezoidal_threaded_rod` (the drawer
handle thread; Onshape has a thread cosmetic but no native cut thread — a helix sweep), `rect_tube`
(shell or two extrudes), `edge_profile_asym` roundovers (fillet), `dovetail()` (a lofted or
tapered extrude).

## 3. What Onshape's API required

Recorded in `partstudio-tools/README.md` so the next model does not rediscover them: feature
types are FeatureScript function names (`booleanBodies`); sent featureIds are replaced; configured
suppression JSON; part naming through the `/p` metadata items with the href verbatim; the derive's
deterministic-id resolution; the evaluation endpoint's `configuration=` parameter.

## 4. Parity ledger

Volumes in mm3, bounding boxes in mm. "SCAD" is OpenSCAD 2026.09.03 with `--enable=roof`.

### HOK Connector (tab "HOK Connector", built 2026-09-05)

Inputs: sideDepth 15, preTabWidth 15, totalThickness 2.75, cutoutThickness 3, half false.
Fourteen features: outline sketch (43 entities, 143 constraints), body, edge chamfer, four spring
slots in one sketch, slot cut, ridge sketch, ridge body, ridge chamfer, union, half cut sketch,
half remove (suppressed unless `half`), cutout tool sketch on the Front plane, cutout body,
cutout chamfer. Parts named "HOK Connector" and "HOK Connector Cutout".

| body / configuration | Onshape | SCAD | STEP (Fusion) | verdict |
| --- | --- | --- | --- | --- |
| connector, defaults | 943.396, 29.985 x 16.350 x 2.750 | 943.414, same box | 944.557, 30.0 x 16.4 x 2.75 | parity (0.002%) |
| connector, half | 472.964, x from 0 to 15.023 | 472.973 | — | parity |
| connector, sideDepth 20 | 1234.693, 39.985 wide | (not rendered) | — | scales as the SCAD's expressions do |
| connector, preTabWidth 20 and thickness 3.5 | 1742.743, 21.350 x 3.500 | (not rendered) | — | as above |
| cutout tool | 715.161, 17.8 x 3.0 x 15.2 | 715.161 | 763.586 at 3.2 thick | parity; STEP is a 3.2 mm variant |

The connector agrees with the Fusion original to 0.12%, which says the OpenSCAD re-creation is
faithful and so is this port of it.

The cutout tool was first built with every cap edge chamfered (711.377). The owner narrowed the
selection in the UI to all cap edges except the two at the tool's base, and the volume landed on
the SCAD's 715.161 exactly: the SCAD's hand-mapped "chamfered" profile keeps its base points at
y = 0, so the mouth of the cutout is meant to stay sharp, and the mapped points are exact 0.5 mm
offsets everywhere else. The model now encodes that selection (cap edges minus the edges in the
plane z = -7.6).

### Screw Mount (tab "Screw Mount")

Inputs: screwDistance 20, screwDiameter 4.1, screwHeadDiameter 7.2, screwHeadInset 1,
plateThickness 2.75, plateDepth 20, rotateConnector false. Plate outline, plate, top chamfer
(`2 mm / sqrt(2)`), countersink section, revolved hole, mirrored hole, two axis sketches, derived
half connector (configured derive of the HOK Connector with `half`), stand-up rotation, seat
translation, optional 90-degree spin (suppressed unless `rotateConnector`), union.

SCAD references: whole part 2338.367 (40 x 20 x 17.763), plate alone 1911.634, fin above z = 7
281.408 with the fin's width along y (x when rotated), screwDistance 30 gives 2868.367,
rotated 2338.317.

| body / configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| plate alone (holes and top chamfer, no fin) | 1909.480 | 1911.634 | parity: the 2.15 mm3 is the SCAD render's faceting — its `$fn=25` hole cylinders remove 1.7 mm3 less than true cylinders (analytic 165.83 against the rendered 164.09) and its corner arcs carry 0.35 mm3 less; the bare rounded plate is 2188.575 analytic against 2188.225 rendered |
| whole part, defaults | 2382.037, 40 x 20 x 17.763 | 2338.367 assembled; 2384.25 as plate + standalone half connector - seat overlap | parity with the design intent; see below |
| whole part, screwDistance 30 | 2912.037, 50 wide | 2868.367 assembled (+530 for the wider plate) | as above |
| whole part, rotated connector | 2382.087 | 2338.317 assembled | as above; the fin's 16.35 mm width lies along x |
| fin slab, z from 7 to 17 | 315.554, width along y | 315.526 standalone module; 281.408 inside the assembled mount | the assembled SCAD has lost the ridge |

**A finding in the source.** The assembled `DeskwareScrewMount.scad` renders its fin 34 mm3 lighter
than the same `HOKConnector` module rendered on its own, and the missing volume is exactly the
ridge the connector unions back inside its slots (`tag("keep")`). The module text is identical in
both files apart from the tag name; nested inside the plate's `diff()`, the ridge is lost — a BOSL2
tag-scoping leak, not a design decision (the Fusion original carries the ridge too). The Onshape
studio derives the connector as designed, so it is 44 mm3 heavier than the SCAD's assembled
render and matches the plate-plus-connector composition to 0.09%. Worth reporting to QuackWorks.

An OpenSCAD reference is a polygonal mesh: every comparison at the 0.1% level has to allow for
the `$fn` the SCAD chose. The checks use 0.2%.

### Riser (tab "Riser", built 2026-09-05)

Inputs: coreSectionDepth 196.5, totalHeight 107.5, slideSides (Both / Left / Right / None),
chamferFront false, frontChamfer 2. Twenty-three features: footprint and body; the front chamfer
(suppressed unless `chamferFront`); a groove section, cut and feature pattern per side, each trio
suppressed by the `slideSides` enum; the HOK cutout tool derived from the connector studio, turned
along the depth, seated at the bottom face and mirrored across the Right plane, the Front plane and
an offset plane at mid-height, then subtracted (eight cutouts); two tab-pocket tools built here
(TopPlateTab's delete tool: a box chamfered on every edge but its base), seated in the back face and
subtracted. Pattern count and connector spacing are expressions of the inputs:
`floor((height - 39 mm)/(40 mm) + 1)` grooves per side, and the cutouts sit 84 mm apart when the
baseplate's openGrid depth count is even, 56 mm when odd. Part named "Riser".

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults | 295586.113, 21.7 x 189 x 80 | 295670.533 | parity to 0.03% |
| totalHeight 147.5 (three grooves per side) | 446786.113, 120 high | 446910.204 | parity |
| coreSectionDepth 280.5 (cutouts 56 mm apart) | 429986.113, 273 deep | 430105.796 | parity |
| front chamfer 2 mm | 295344.779 | 295429.120 | parity |
| slides left only | 308438.113 | 308482.862 | parity |
| no slides | 321290.113 | 321295.191 | parity |

The steady 0.03% is the SCAD's `shiftout=0.01` fudge: its grooves are 3.99 mm deep, its cutouts
15.19 and its pockets 8.29, where this studio uses the design values 4, 15.2 and 8.3. The no-slides
row, with no grooves to carry that difference, closes to 0.002%. Policy: a 0.01 that only avoids a
coincident face is dropped; a 0.01 that moves a body (the screw mount's seat) is kept.

### openGrid Board (tab "openGrid Board", built 2026-09-05)

David D's openGrid tile as Deskware embeds it (modules openGrid, openGridTileAp1, openGridLite),
one studio the Backer and Baseplate derive. Inputs: tileSize 28, tileThickness 6.8, boardWidth 1,
boardHeight 1, lite false. Built as cuts into a solid square rather than the SCAD's swept rail
plus corner prisms: the lip-level octagon (walls 1.5 mm in, diagonals 5.57 mm from each corner
along the diagonal) through the tile; 0.4 mm mouth chamfers on the straight walls and 1.4 mm on
the diagonals; the recess octagon (0.8 mm walls) through the middle `tileThickness - 4.8 mm`; a
two-offset chamfer 1.0 up by 0.7 across on the ledge edges for the slopes; the lite trim as a
translated tool so it follows the thickness; the board as two expression-guarded ADD patterns
(a pattern of one instance is an error).

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| one tile | 1223.196 | 1223.196 | exact |
| one tile, 11.5 thick (the baseplate's) | 2002.646 | 2002.646 | exact |
| lite tile | 711.102 | 711.102 | exact |
| board 2 x 2 | 4892.785 | 4892.784 | exact |
| board 6 x 2 (the backer's) | 14678.356 | 14678.352 | exact |

The first build was 4.0 mm3 heavy per tile because the two-offset chamfer put its widths on the
opposite faces; a planar-face inventory of the Onshape body against the same inventory of the
STL located it to the slopes (normal (0.57, 0, 0.82) instead of (0.82, 0, 0.57)) in one pass.
That inventory comparison is now the standard way to find a discrepancy.

### Backer (tab "Backer", built 2026-09-05)

Inputs: coreSectionWidth 196, totalHeight 107.5. Twenty-six features: plate; grid window;
the openGrid board derived with its tile counts as expressions of the inputs
(`floor((width - 22 mm)/(28 mm) + 0.0001)` across, `floor((height - 4 mm)/(28 mm) + 0.0001)` up),
stood up and seated flush with the back face; riser notches; riser tabs built as chamfered tool
bodies and unioned; HOK blocks (tool bodies, chamfered on three front edges) active by expression
only when the grid comes within 17 mm of the top; the HOK cutout tool derived, pointed down,
seated 4.5 mm off the back and mirrored. The connector spacing expression takes the smaller of the
outer grid columns and 84 or 112 mm by the grid count's parity.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults (six by two tiles) | 85777.601, 195.7 x 16.85 x 80 | 85815.119 | parity to 0.04% |
| totalHeight 87.5 (blocks active) | 49890.075, 60 high | 49917.128 | parity to 0.05% |
| coreSectionWidth 280 (nine tiles, 112 mm spacing) | 118316.779, 279.7 wide | 118358.159 | parity to 0.04% |

Every planar face of the render has a counterpart in the Onshape body; the only differences are
the SCAD's 0.01 to 0.02 mm gaps between board and window and around the blocks, which expose
faces a flush union cannot have.

### Top Plate (tab "Top Plate", built 2026-09-05)

`topPlateBuilderPath` with arc = 0: a twelve-sided profile swept along a straight path, which is
one extrude of that profile on the Right plane. Inputs: coreSectionWidth 196, coreSectionDepth
196.5, topPlateRecess 1, topPlateLipWidth 0.5. The profile is a 6 mm chamfer up from the bottom, a
short vertical side, a 2 mm chamfer in to the top, a 0.5 mm lip, and a 1 mm recess between the
lips; because it is swept, the recess runs the full width and is open at both ends. Two tab
pockets in the bottom face, cut with the SCAD's own TopPlateTab delete tool.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults | 343597.716 | 343599.046 | -0.000%, 34 of 34 faces matched |
| coreSectionWidth 280 | 491311.716 | 491313.046 | -0.000%, 34 faces |
| coreSectionDepth 280.5 | 483327.516 | 483328.846 | -0.000%, 34 faces |
| topPlateRecess 3 | 345554.716 | 345556.046 | -0.000%, 34 faces |
| topPlateLipWidth 2 | 344184.816 | 344186.146 | -0.000%, 34 faces |

At parity on the first build. The 1.3 mm3 shortfall is the 0.01 mm the SCAD sinks its tab tool by
to avoid a coincident face, which leaves its pockets 4.14 deep against this studio's 4.15.

### Top Plate End (tab "Top Plate End", built 2026-09-05)

`TopPlateEndSquared` and `TopPlateEndRoundNew`, one studio. Both hand a flat outline to
`topPlateBuilderShape`, so each becomes an extrude, a chamfer on each cap's loop of edges, a recess
cut from an offset plane at the top, and a REMOVE extrude that halves the plate. Inputs:
coreSectionDepth 196.5, endStyle, cornerRadius 50, topPlateRecess 1, topPlateLipWidth 0.5.

The SCAD's three End_Style values are two modules called with a different rounding, and they do not
survive as three rounded rectangles. `roof()` keeps offsetting inward and simply runs out of arc,
mitering the two straight edges; Onshape's chamfer wants one offset valid across the whole face and
refuses with "Distance of chamfer on face too large". Swept against a 6 mm chamfer, the corner
radius fails at 3, 5 and 5.9 and succeeds at 6, 6.1, 6.5 and 7: the limit is exactly radius >=
chamfer width, which is where the input's floor now sits. The demonstration is the tab "Chamfer
limit demo" in the document — one outline at two radii, the same 6 mm chamfer on each.

So Squared is drawn with square corners, and that is not an approximation. Measured on the SCAD's
own render at a 1 mm rounding, the bottom face's corner is pulled in 0.000 mm — exactly square,
because the 6 mm chamfer has consumed the 1 mm arc long before it gets there. The only real
difference is the rounding surviving on the vertical band and the top chamfer, 17.5 mm3 of 152703.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| rounded square | 144281.630 | 144294.837 | -0.009% |
| squared | 152680.466 | 152703.006 | -0.015% (the 1 mm rounding, as same-plane extent differences) |
| rounded | 142645.461 | 142624.758 | +0.015% (the render's outline is a 150-gon) |
| coreSectionDepth 280.5 | 206357.630 | 206378.103 | -0.010% |
| topPlateRecess 3 | 145992.393 | 146005.541 | -0.009% |
| topPlateLipWidth 2 | 144785.434 | 144798.118 | -0.009% |

Every configuration matches every planar face of the render but one, which is declared (below).

Two places where the source disagrees with itself, both resolved towards the assembly view rather
than the plate view, because only the assembly's numbers fit: `mw_plate_5` gives the round end
`Base_Plate_Depth` where the assembly gives it `Top_Plate_Depth`, 4 mm larger and the only one that
meets the core plate's depth; and the tab pocket, below.

**The tab pocket, and the one declared deviation.** Both plates cut with the same tool: the delete
form of `TopPlateTab` is 3.3 x 20.3 x 4.15, the width and depth grown by two clearances each and
the height by one. They place it differently. The core plate attaches it base-down on the bottom
face and sinks it 0.01 (`topPlateBuilderPath`, line 989), cutting 4.140. The end plates raise it
with `up(TabProtrusionHeight/2 - 0.01)` (lines 922 and 939), cutting 4.065. Two things make that:
`TopPlateTab` declares an `anchor` parameter and never passes it to its `cuboid` (line 1623), so
`anchor=BOT` is ignored and the cuboid centres itself — which is what makes the pocket work at all,
since honouring it would put the tool's base at z = 1.99 and leave a sealed void inside the plate;
and the `up()` raises by half the NOMINAL tab height where the tool is a clearance taller, so it
sits clearance/2 = 0.075 low.

The same 4 mm tab goes into both plates, so on the owner's call (2026-09-05) both studios cut the
design depth of 4.15 rather than inherit the 0.075 split. That is the only place either top plate
departs from its render, and `build.mjs` carries it as a DECLARED DEVIATION: a check may name a
face it means to place differently, with the reason, and the comparison reports it and passes while
still failing on anything else — a deliberate departure never has to be bought by loosening a
tolerance for everything. Worth reporting upstream along with the screw mount's ridge.

The round style's faces are checked with a 40 mm2 floor: its outline renders as a 150-gon whose
chamfer facets are about 37 mm2 each, and below that floor they flood the comparison. Seven real
planar faces survive it, and the volume carries the rest.

### Baseplate (tab "Baseplate", built 2026-09-05)

The largest part: `basePlateBuilderPath` with arc = 0. An eleven-sided profile swept along the
width, a tray sunk into its middle holding an openGrid board, a support block under each end of the
top plate with two dovetail keyways in its outer face, a tab at each end standing up into the top
plate's pockets, and six HOK connector cutouts — two in each side wall, two in the back. Inputs:
coreSectionWidth 196, coreSectionDepth 196.5, additionalTopPlateSupport 1.

The profile is not symmetric: the front has a 5 mm bottom chamfer and the back has none, and the
plate sits 2 mm forward of centre so its front lines up with the top plate's while its back stops
4 mm short. That 2 mm is `Top_Plate_Baseplate_Depth_Difference`/2 and holds at any depth.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults | 332756.959 | 332759.943 | -0.001%, 411 faces matched |
| coreSectionWidth 280 | 424139.589 | 424142.148 | -0.001%, 483 faces |
| coreSectionDepth 280.5 | 373782.570 | 373785.545 | -0.001%, 483 faces |
| two support units | 399507.834 | 399510.820 | -0.001%, 411 faces |

Both size configurations land the grid on an ODD number of units, which flips the HOK side spacing
to 56 mm, the back spacing to 112 mm and the support blocks to three grid units deep — so the
parity holds through every branch of the source's even/odd arithmetic, not just the default one.

Declared deviations: the grid pocket's 0.01 mm shiftout, which the SCAD sinks past the tray floor
to avoid a coincident face and which this studio cuts flush.

**The grid is not centred on the plate, and this studio corrects it.** The profile puts the plate
2 mm forward of the origin while the grid pocket is centred ON the origin, so the tray has 3.50 mm
in front of the grid and -0.50 mm behind it: the pocket overhangs the tray's back edge and bites
into the base of the back chamfer, at every width and depth tried. The owner's call (2026-09-05) was
to fix it rather than carry it. `centreGridOnPlate` does that and is ON by default, giving 1.5 mm at
both ends; turning it off reproduces the source's placement, which is what the four checks above
ask for so they can still be compared face for face against the render. A fifth check holds the
default to a square grid. See [DESKWARE_UPSTREAM_FINDINGS.md](DESKWARE_UPSTREAM_FINDINGS.md).

**Two things this one taught.** A second derive of the same Part Studio is rejected outright — the
supported way to place a part more than once is ONE derive with several LOCATIONS, mate connectors
selected in its `location` parameter, each carrying its own position and rotation. That replaced a
derive, a rotate, a translate and three mirrors with six mate connectors and one derive. And a
drafted extrude is not a substitute for BOSL2's `taper`: a draft tilts every side face by its
angle, while `taper` shifts the section along one axis only, so the dovetail keyway's deep wall
stays square. Both give the same volume to a rounding error; only the face normals tell them apart,
which is what the face comparison is for. The keyway is lofted between the two sections its render
actually produces. (A draft feature applied to chosen faces after an extrude is the other route,
but a section drawn to specific proportions rather than a true draft belongs in a loft.)

**A defect in this project's own sketch compiler, found here.** A closed loop's closure implies two
equations, ONE IN X AND ONE IN Y, so exactly one of each has to be dropped. The compiler dropped
"one length equation on each of the last two non-parallel lines", which happens to be one of each
only when those lines are a horizontal and a diagonal, or a horizontal and a vertical — every loop
in the port until the dovetail keyway, whose last two are a VERTICAL and a diagonal. Both dropped
equations were then in y, leaving y a constraint short and x carrying a redundant one. Onshape
reports that as a sketch WARNING, not an error, and the geometry still comes out right, so nothing
downstream failed: the owner spotted the two warned sketches in the tree. `emitConstraints` now
picks the axis to drop per segment.

### Baseplate End, rounded (tab "Baseplate End Round", built 2026-09-06)

`BasePlateEndRounded` with style = "Rounded": the half-disc that closes each end of the baseplate.
Input: coreSectionDepth 196.5.

Everything about the body is round, so rather than an extrude with chamfer features cut into it the
whole body is ONE revolve of the section those chamfers describe — which turns out to be the
baseplate's own swept profile read from the axis outwards. Onto it go the same pieces the baseplate
carries: a support block with two dovetail keyways, a tab, and two HOK cutouts placed by mate
connectors on a single derive. The keyways open on the face that meets the core plate, opposite the
ones in the baseplate's own support blocks, so a male dovetail bridges the joint. The plate is
halved last, as the source does, so the copies that fall outside simply go.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults | 245389.960 | 245469.915 | -0.033%, 9 planar faces matched, none unmatched |

The volume sits 0.033% under the render because the render's outline is a 100-gon, which is 0.066%
under a true circle; the rest of the difference is the shiftouts. Only nine planar faces survive the
comparison's area floor: the body is mostly curved, and the floor has to clear the 110 mm2 facets of
the render's cylinder wall. On a solid of revolution the volume carries most of the weight, which is
why the section is drawn once and revolved rather than assembled from features.

The keyway sections and their placement now live in `models/deskware/dovetail.mjs`, shared with the
baseplate, since both parts carry the same joint.

### Baseplate End, squared and rounded square (tab "Baseplate End Squared", built 2026-09-06)

`baseplateEndSquared`: the end that ramps, 22 mm thick where it meets the core plate and 5 mm at
its outer edge, its underside tilted 11 degrees. One SCAD module serves both end styles and so does
the studio — `cornerRadius` is the source's `radius`, called with 1 for "Squared" and 50 for
"Rounded Square". Inputs: coreSectionDepth 196.5, cornerRadius 1.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| squared (cornerRadius 1) | 160681.666 | 160854.884 | -0.108%, 63 planar faces matched, none unmatched |
| rounded square (cornerRadius 50) | 186432.067 | 186585.830 | -0.082%, 26 matched, none unmatched |
| squared, coreSectionDepth 280.5 | 216041.036 | 216293.948 | -0.117%, 63 matched, none unmatched |
| rounded square, coreSectionDepth 280.5 | 257226.456 | 257459.894 | -0.091%, 26 matched, none unmatched |

The two depths take opposite branches of `Grid_Depth_is_Odd`, so both HOK connector spacings are
exercised. The whole deficit is the source's 0.01 mm shiftouts, which all run the same way: every
pocket in the render is 0.01 shallower than its design value, and the port cuts the design value.
The same shiftouts are all of the same-plane-extent differences the check reports — a 0.01 gap
splits into two coplanar groups in the render what Onshape keeps as one face. The rounded square's
face floor is 32 mm2 rather than 2, because most of its outline is arc and the render facets it at
`$fn = 150`; the squared style checks the small features face by face and they are the same code.

The one part in the system that is not a swept profile. The source builds the body as
`intersection(tilt(), base(), prism)`, where tilt and base are each a `roof()` truncated at a bevel
height and then `stretch()`ed. `base()` and the prism collapse into ONE six-sided section swept the
plate's width — the 5 mm bottom chamfer on the front and the back, and nothing else. `tilt()` stays
a trim, and it contributes two separate things:

* Its ROOF is the underside: the 11 degree plateau and a 2.5 mm rim around it. The tool wanted
  there is the roof's COMPLEMENT, everything below the surface, which is a loft and never a
  chamfer — a chamfer always leaves its inset face on the side it cut from, where the skirt under a
  roof runs the other way, wide at the roof's edge and narrow at its plateau. Built as a chamfer
  the trimmed plane came out exactly one bevel off, with EVERY FACE NORMAL CORRECT and the volume
  25% light; only the plane offsets said which way round it was.
* Its FOOTPRINT is the plate's outline. `stretch()` sweeps straight down in WORLD z, after the
  11 degree turn, so the outline is the tilted rectangle seen from above: its corner arcs
  projected, which are ellipses. At radius 1 that is a 1 mm corner and a circle is within 0.02 mm
  of it, but at radius 50 it is most of the plate's plan and a circle of the same radius misses by
  0.92 mm. So the outline is swept, which is what a minkowski with a segment is.

Both roof surfaces genuinely matter, which is what rules out a single chamfered prism: along the
front and back edges the floor is whichever of the two is higher, and they change places 26 mm in
from the joint — outboard the tilt's own rim wins, inboard the 5 mm bottom chamfer does. Getting
one of them everywhere costs 240 mm3 and puts two faces on wrong planes.

**The rim cannot be a chamfer on the finished plate either**, which is worth stating because it
looks like it should be. Its offset is 2.5 mm in the TILTED frame; read back in the world that is
2.5 mm along the front and back, 2.01 mm at the outer end, and everything in between around the
corner arcs — constant only in the frame it was drawn in. That is the general shape of the problem:
a feature drawn before a rotation is uniform only there, so the whole tilt is drawn on a PLANE at
the end's angle (`cPlane`, line and angle) and the rectangle on it is used three times over — the
block below it, the roof lofted off that block, and the outline swept straight up from it.

The first build did it the other way, flat and then rotated, which needed a wafer body to carry the
profile into the rotated frame and a delete afterwards. The owner called the result contrived and
was right: the angled plane is four features shorter and leaves nothing behind. Nothing is declared
as a deviation here — with the outline swept rather than approximated, every face matches.

`Additional_Top_Plate_Support` is not an input. The source uses it as a plain on/off in this module
and the block is a fixed 20 x 112, so the studio always builds it, which is the default. The corner
radius is capped at 50 rather than the source's 100: at the shallowest plate the tilted rectangle is
only 123 mm along, so a corner wider than 61.5 would have nothing left to round.

### Drawer (tab "Drawer", built 2026-09-06)

`drawer`: the drawer box. A `rect_tube` as wide as the core section less the riser, as deep as the
space between the riser's side cutouts floored to a Gridfinity 42 mm multiple, 40 mm per slide unit
less the vertical clearance, with a 2 mm floor, a slide rail down each side, a cut-down and notched
front wall, two dovetail slots for the drawer front, a cable port and keeper in the back wall, and
the printed handle's screw seats. Inputs: coreSectionWidth 196, coreSectionDepth 196.5,
heightUnits 1, mounting method, and the pull screw's diameter, spacing and height adjustment.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults | 136390.043, 181.5 x 174 x 38.5 | 136375.792 | 0.010%, 32 planar faces matched, none unmatched |
| two slide units high | 216520.043, 78.5 high | 216502.797 | 0.008%, 32 matched, none unmatched |
| coreSectionWidth 280 | 182884.043, 265.5 wide | 182874.832 | 0.005%, 32 matched, none unmatched |
| coreSectionDepth 280.5 | 189136.793, 258 deep | 189105.750 | 0.016%, 32 matched, none unmatched |
| single screw hole | 137312.067 | 137293.613 | 0.013%, 31 matched, none unmatched |
| double screw holes | 137194.258 | 137177.039 | 0.013%, 31 matched, none unmatched |

Nothing lands on a different plane and nothing lands with a different extent, at any of the six —
the first part in the port where the render and the studio agree face for face. The studio runs
about 15 mm3 heavy because it uses design values: the source's `attach(overlap = 0.01)` buries a
hundredth of each rail in the wall it stands on, and its `shiftout` fudges put every pocket 0.01
to 0.03 short. All of those stay inside the comparison's 0.06 mm tolerance, which is why nothing
shows up as an extent difference here where it did on earlier parts.

Two things about this module needed the source read rather than measured.

* **`shiftout` clears the align direction too.** The front wall's cut-down tool is
  `attach(FRONT, FRONT, inside = true, shiftout = 0.01, align = TOP, inset = -0.01)`, and its top
  lands 0.02 above the drawer, not 0.01: the inset gives one hundredth and the shiftout gives
  another, because it clears the aligned face as well as the attached one. Every pocket in this
  part is offset that way.
* **The roundovers roll OUT, into the face above the cut.** `mask2d_roundover` behind an `xflip`
  on a remove tool rounds the finished part's edge rather than scooping the tool's. On the pull
  that roll runs tangentially into the cut-down wall top, which is part of the same profile, so it
  traces straight in. On the cable port it is tangent to the drawer's top face, which is not: that
  profile carries on one roundover radius past the top face, since a profile closed on a face it is
  tangent to meets it in a cusp, and there is nothing above the drawer for the extra to cut.

The front wall's holes are cut before the wall is cut down. The single-screw hole sits at the
middle of the front wall, exactly where the pull notch will be, and the source leaves it removing
nothing at the default height (see the upstream findings); cutting it first gives the same solid
and keeps the feature meaningful at the heights and adjustments where the hole clears the notch.

Everything else reaches its wall from a default plane rather than an offset one. The handle seats,
the handle screw holes, the pull screw holes and the cable port all cut from the Front plane
through a bore that is already open, so the only material in their way is the wall they are for.
Only two cuts need a plane of their own: the front cut-down, which has to stop inside the wall
because it takes the side walls' front 3 mm with it, and the dovetail slots, which are plan shapes
dropped from the drawer's top.

`drawerInsideRounding = 3.75` is declared in the module and never used; the bore's corners are
square. `Drawer_Front_Chamfer` and the recess inputs belong to the drawer FRONT and do not reach
this part.

### Drawer Front (tab "Drawer Front", built 2026-09-06)

`drawerFront`: the face that goes on the drawer box. A slab as wide as the core section less a
2 mm lateral clearance each side, as tall as the drawer, 3.5 mm thick, chamfered around the face
that shows, with two dovetail tails standing off its back and either the printed handle's screw
clearance holes or a hardware pull's screw holes through it. An inlay recess in the visible face is
an alternative to the tails, which the source drops when the recess is on because the part then
prints the other way up. Inputs: coreSectionWidth 196, heightUnits 1, frontChamfer 1, the mounting
method with its screw diameter, spacing and height adjustment, and the recess with depth and inset.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults | 27267.243, 192 x 38.5 x 6.5 | 27280.847 | -0.050%, 17 planar faces matched, none unmatched |
| two slide units high | 56012.243, 78.5 tall | 56036.692 | -0.044%, 17 matched, none unmatched |
| coreSectionWidth 280 | 38502.243, 276 wide | 38515.847 | -0.035%, 17 matched, none unmatched |
| single screw hole | 27467.681 | 27479.182 | -0.042%, 17 matched, none unmatched |
| double screw holes | 27398.959 | 27411.181 | -0.045%, 17 matched, none unmatched |
| inlay recess | 22034.904, 3.5 thick | 22037.325 | -0.011%, 15 matched, none unmatched |
| front chamfer 3 mm | 25457.909, 192 x 38.5 x 6.5 | — | one body, right size; no render can answer, see below |

Face for face at every configuration a render can answer for, like the drawer box. The studio runs
about 13 mm3 light because the source's `overlap = 0.01` makes each tail 3.02 mm thick and flares
it over only the first 3; the design tail is 3.00 and flares over all of it.

Built as it prints and as the source models it — flat, thickness along z, the chamfered face on
the bed. The one departure from the source's frame is that the slab's bottom edge sits at y = 0
rather than straddling it. That buys two things: every height then reads as the drawer's own (the
tails stop at `drawer height - 4.5`, which is exactly where the box's front wall was cut down,
rather than at an opaque 14.75), and the pull screw hole's position becomes a real distance from a
datum instead of a dimension of zero, which is what `Drawer_Pull_Height_Adjustement` at its default
would otherwise ask a sketch for. The reference render is moved into the same frame by the render
call, with `back()`, rather than by the comparison.

A tail's taper runs in ONE axis: 9.7 mm against the slab, 15.7 at its tip, the same length up the
drawer throughout. So it is a section — a trapezoid in the plane across the drawer — extruded
along the drawer's height. The box's slot is the same shape read the other way, a plan trapezoid
dropped in z.

Two things in the source do nothing, both measured rather than assumed, and both in the upstream
findings. `Drawer_Front_Chamfer` is a customizer input the module shadows with a local `= 1`, so
the render is identical at any value; this studio takes it as a live input defaulting to the 1 mm
the source actually uses, which agrees with every render that can be made and leaves the input
doing what its description says. That is why the chamfer check carries no reference: there is no
render to compare against, so it asks only that the studio still makes one solid body of the right
size. And the handle screw's counterbore is attached OUTSIDE the slab, so only the through hole
under it survives; this studio does not build it.

### Trapezoidal Thread (tab "Trapezoidal Thread", built 2026-09-06)

`trapezoidalThread`: BOSL2's `trapezoidal_threaded_rod`, not a Deskware part. Library geometry that
Deskware calls three ways and that any other port calling the same function would otherwise build
again, so by method rule 6 it stands on its own with the library function's parameters as its
inputs: outer diameter 6.747, length 10, pitch 3, flank angle 60, thread depth 0.5, fit allowance,
internal, teardrop, left handed.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| external screw | 305.700, 6.747 across, 10 long | 305.6944 | 0.002% |
| no bevels | 307.699 | 307.7033 | -0.001% |
| bevels of 1 mm | 296.615 | 296.6114 | 0.001% |
| internal mask, fit allowance 0.075 | 204.758, 7.047 across, 6 long | 204.8298 | -0.035% |
| internal mask, bevelled inward | 200.606 | 200.6098 | -0.002% |
| internal mask with teardrop | 218.246, 7.047 x 7.223 x 6 | 218.3221 | -0.035% |
| pitch 2, flank angle 30 | 305.822 | 305.8173 | 0.002% |
| thread depth 1 on a 10 mm rod | 629.357 | 629.3634 | -0.001% |
| tapered, 8 mm to 6 mm | 333.215, 7.790 x 7.758 x 10 | 333.5600 | -0.103% |
| tapered the other way, 6 mm to 8 mm | 333.208 | 333.5600 | -0.106% |
| tapered hard, 10 mm to 5 mm | 399.842, 9.579 x 9.529 x 10 | 400.1575 | -0.079% |
| tapered, two starts | 333.479 | 333.5662 | -0.026% |
| tapered, pitch 2 and flank angle 30 | 333.638 | 333.6734 | -0.011% |
| tapered, faded ends | 323.366 | 323.3888 | -0.007% |
| faded ends | 296.141 | 295.9031 | 0.081% |
| faded ends, linear | 296.008 | 295.8118 | 0.066% |
| faded ends, smooth | 296.254 | 296.1187 | 0.046% |
| thread starting abruptly | 296.278 | 296.2091 | 0.023% |
| faded ends, lead-in 2 mm | 295.083 | 294.9614 | 0.041% |
| faded ends, 1 mm unthreaded | 286.481 | 286.2285 | 0.088% |
| two starts | 305.695 | 305.7006 | -0.002% |
| two starts, two teeth around the rod | 2 | — | as many teeth as starts |
| one start, one tooth around the rod | 1 | — | |
| right handed by default | tooth turns +90.0 degrees per quarter pitch | — | as BOSL2 has it |
| left handed on request | -90.0 degrees | — | the exact mirror |

Every input of the library function is mirrored, and the mapping is in the model's own header. Several arrive under a different name because the library's are
implicit: `internal` is not a switch here, because all it decides is the radius — `2*$slop`, which
is the fit-allowance input — and which way the end bevels face, which the bevel inputs say
outright; and `bevel1`/`bevel2` become a sense apiece (NONE, INWARD or OUTWARD) with a size, since
BOSL2's `true` means "chamfer in" on a rod and "flare out" on a mask, and `"reverse"` swaps them.

The reference renders are taken at `$fn = 400`, not Deskware's `$fn = 50`. On a part that is curved
everywhere, faceting is worth 0.25% at 50 and 0.004% at 400, and the studio should be compared
against the shape the render is approximating rather than against its facets. The residual -0.035%
on the internal masks is the last of that on their lead-in cones.

The thread's tooth is a section in the plane through the axis — wide at the root, narrow at the
crest, its flanks running `threadDepth*tan(flankAngle)` for every `threadDepth` they rise — swept
along a helix with the sweep's profile direction LOCKED to the axis. Locking is the whole
difference: an unlocked sweep stands the section normal to its path, which tilts it by the helix's
lead angle, where BOSL2 turns the section about the axis without tilting it. Everything else is one
extrude for the core and three revolves for the ends.

External and internal are the same construction at different radii, which is how BOSL2 has it
(`islop = internal ? 2*$slop : 0`). Here the allowance is simply added twice and an external thread
leaves it at zero, so what the `internal` input really switches is the end treatment: both ends
carry a bevel of one thread depth at 45 degrees, and its sense follows the thread. An external rod
is chamfered IN to the root; an internal mask flares OUT to the crest.

The tapered form cost two lessons that generalize past this part.

* **A union of bodies that only TOUCH is a union of bodies that do not intersect.** The tooth's
  root sits exactly on the core: on a parallel thread that is a swept straight line against a
  cylinder and Onshape takes it, but on a tapered one the swept root and the cone are the same
  surface arrived at two different ways and the union is refused. The tooth is now buried a tenth
  of its depth into the core, which changes nothing — the buried part is inside the core — and
  gives the boolean something to work with.
* **Burying it means widening it.** Sunk without widening its root, the tooth's flanks span the
  extra depth at the same width, so they come out shallower than the flank angle asks for: 57.6
  degrees rather than 60, and every configuration between 0.4% and 0.9% light. The root's
  half-width has to carry a flank's run for the buried depth as well.

Three things had to be measured rather than read.

* **`bevel2 = true` is not what turns the bevel on.** With `blunt_start = false` the bevel branch
  is taken whatever `bevel2` says, unless it is a number or exactly `false` — rendered with the
  argument and without it, the rod is identical to the milligram. Both ends are bevelled either way.
* **BOSL2's internal radius carries a faceting compensation.** `1/cos(180/sides)` circumscribes the
  faceted cylinder about the nominal one, which is a rendering concern and not design; at `$fn = 50`
  it is worth 0.007 mm on the radius and at 400 it is 0.0001. It is not reproduced.
* **The teardrop's skirt is not redundant.** The roof is a 45 degree cap springing from the bore's
  own 45 degree points; under it BOSL2 draws a skirt down to the centre line, every part of which
  lies inside the bore's CREST radius. It looks like it can be dropped — but the bore is a thread,
  not a cylinder, so wherever the skirt stands over a groove it fills it. Left off, the mask came
  out 0.6 mm3 light, which is -0.31% against a body the rest of this studio matches to -0.035%.

Handedness is the one property none of the standard measures can see, since a left-handed thread is
the right-handed one's mirror and weighs the same. Both hands are the same sweep of the same tooth
along one of two helices, the other suppressed, so each is exactly the other's mirror; and a check
of its own walks a ring of probe points at the radius only a tooth reaches, at two heights a quarter
pitch apart, and reads which way the tooth turns as it rises. Onshape's clockwise helix comes out
right handed, as BOSL2's default is.

**A FADE IS A FILLET.** BOSL2's `blunt_start` shrinks the thread away over a lead-in instead of
cutting it off square, and it states that lead-in as an ARC LENGTH along the helix over which the
tooth rises its whole depth. Those are the two setbacks a blend takes. So a faded thread is swept
along a helix that runs the thread's own length rather than a lead past each end — which leaves its
tooth ending on a flat face through the axis, as BOSL2's does — and the lead-in is the blend between
that end face and the crest: the lead-in arc along the crest, the depth the shape gives up into the
end face. Each of BOSL2's four shapes is a section a blend already has: the default and the smooth
one a circular blend at different setbacks, the linear one a chamfer, the abrupt one no blend at all.

This replaced a revolved trim through sampled points, and the trim was wrong twice over. It was
sampling curves that are conics, and it made the fade a function of z when the fade is a function of
arc — which is only the same thing to the extent the tooth is thin. Reaching for the blend was the
owner's call, and it deleted four sketches and every expression in them.

Three things had to be measured to make it work.

* **A blend's two setbacks land on the edge's two faces in an order nothing states.** Volume cannot
  tell you which way round it went, because swapping a blend's legs leaves its section's area alone.
  The tooth's end face can: BOSL2's smooth shape stops at 0.769 of full depth, so the end face
  should still stand 0.385 mm above the root, and it only lands there one way round.
* **A conic blend is far less robust than a circular one.** `FilletCrossSection.CONIC` at rho 0.5 is
  a parabola, which is exactly the curve BOSL2's default lead-in draws — and Onshape will not build
  it on this edge past a setback of about 0.7 mm, where a circular blend reaches 2 mm. Since the
  lead-in defaults to one thread depth, the conic rules out any thread deeper than 0.7 mm. The
  circular section is used instead, and measured it is also the CLOSER of the two to BOSL2's curve,
  being the fuller: 0.081% against the source where the parabola scored 0.097%.
* **The blend stops at about 2 mm whatever the thread's size**, and errors rather than
  approximating. That is four times BOSL2's own default; the checks stop there rather than pretend.

**One declared deviation, the only one in the port so far.** BOSL2's fade has a second half: it
narrows the tooth ALONG THE AXIS as well, by three quarters of the depth scale plus a quarter. That
would be a second blend on the two flank edges at a different setback again, meeting the first in a
corner. It is left out and measured rather than approximated silently. The abrupt shape is the
control — having no lead-in at all, it has no width taper either — and it lands at 0.023%, so the
fade-specific residual is what the others carry above that: 0.06% at the default lead-in, 0.02% at
the linear one, 0.02% at the smooth one, and 0.02% at a lead-in four times the default. Every one of
them is inside the ordinary 0.2% bar; none needs an allowance of its own any more.

A TAPERED thread is a second way of generating the whole part — the tooth is sheared, the core and
the envelope are cones, and the helix changes radius as it climbs — so it carries six cases rather
than one, walking it both ways round, hard over, against a second start, against a different pitch
and flank angle, and against the faded ends. They land between -0.011% and -0.106%.

One thing a tapered thread's checks must NOT assert is its bounding box across the axis. Its widest
point is the crest at the lowest z the thread reaches; the helix passes each side of the axis once
every half turn; and the cone gains half a turn's worth of taper between one pass and the next. So
where the widest crest lands is a question about the helix's phase, and it moves by a tenth of a
millimetre between renders of what is otherwise the same thread — the reference renders themselves
disagree by that much across cases that are geometrically near-identical. Those checks give x and y
their own allowance, sized to half a turn of taper, and keep z tight.

The thread form's own limit is not enforced — BOSL2 asserts that `threadDepth*tan(flankAngle)`
cannot exceed half the pitch, which is the point where the crest would be narrower than nothing.

There is a SECOND limit that neither enforces, found while checking the parts that derive this one:
where the tooth is nearly as tall along the axis as the whole pitch and the rod is small enough that
one turn of its root is barely longer than the tooth, the rib runs into itself and the end bevels
fail to cut. Measured at the default pitch of 3, outer diameters between about 2.6 and 3.1 error on
"Bevel the base" or "Bevel the top"; 3.2 and above are clean, and the whole band goes away at a
pitch of 2. It is nowhere near anything Deskware asks for — its own thread is 6.747 across — and a
3 mm rod carrying a 2.5 mm tooth on a 3 mm pitch is not a thread anyone would cut, but it is a real
hole in the input range and it is listed here rather than left to be found again.

### Drawer Handle (tab "Drawer Handle", built 2026-09-06)

`drawerHandle`: the printed handle. A bar to pull on with two pegs standing off the back of it, each
peg bored with a female thread the T-Screw goes into from behind the drawer front. Inputs: outside
width 100, peg depth 15, thickness 10, distance between screw centres 70, and the Small Screw
Profile the bore is cut to.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| standard handle | 12562.309, 100 x 24.99 x 10 | 12561.3600 | 0.008% |
| narrow handle (70 x 12 x 8) | 5579.668, 78 x 19.99 x 8 | 5578.7200 | 0.017% |
| screw centres 50 apart | 12562.314 | 12561.3600 | 0.008% |
| thread 8 mm across | 12384.896 | 12383.5496 | 0.011% |

Every face matched at every case. The residual is the one thing this studio deliberately does not
copy: Deskware threads at `$fn = 50`, and BOSL2 scales an internal radius by `1/cos(180/sides)` so
its faceted bore circumscribes the nominal one. The studio cuts the nominal bore, which is 0.007 mm
tighter on the radius and about 1 mm3 across the two holes.

The narrow case is worth its place because it is not narrow: asked for 70 wide, it renders 78. The
peg spacing is a global that the module's width parameter knows nothing about, so at 70 wide the
pegs at plus and minus 35 hang 4 mm past each end of the bar.

Two hairs of the source's are reproduced rather than rounded off, because between them they decide
where the hole starts. The peg is drawn 0.01 short (`back(D/2 + T/2 - 0.01)`), which is why the part
measures 24.99 deep rather than 25 and why the peg overlaps the bar instead of meeting it on a
coincident face; the mask is then shifted 0.01 the other way (`shiftout=0.01`), which cancels it, so
the hole's mouth lands on 12.5 while the peg's own back face stops at 12.49.

### T-Screw (tab "T-Screw", built 2026-09-06)

`tScrew`: the screw that holds the handle on. A bar for a head with a threaded shank standing off
it, the whole of it milled flat on two sides so the shank passes through the same 4 mm slot the head
does; turn it a quarter turn and the head bears on the inside. Inputs: the Small Screw Profile, the
head being literals of the source's.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| standard T-screw | 367.729, 4 x 14 x 12.5 | 367.3909 | 0.092% |
| thread 8 mm across | 421.341 | 420.9405 | 0.095% |
| pitch 2, flank angle 30 | 367.626 | 367.2876 | 0.092% |

Every face matched at every case, with the comparison's floor at 2 mm2 — Deskware sets `$fn = 50`
inside the module, so no render can raise it, and the facets that leaves are about 1.3 mm2 once the
thread has broken them up. Every face the screw really has is larger; the smallest is a head chamfer
at 2.7.

The milling is one cut across the finished screw rather than a section the shank is swept from,
which is what the source does and what it has to be: `left_half(x=2) right_half(x=-2)` takes the
flats off the thread's ROOT as well as its crest wherever the root is wider than the slot.

### Deriving a studio at a configuration

The handle and the T-Screw are the first parts to derive a studio AND set its configuration, and
that turned up a rule worth stating. A derive's configuration takes the plain parameters any feature
would take — a quantity with an expression in the deriving studio's own inputs works, which is what
carries the Small Screw Profile through to both parts and keeps them to the same thread. An ENUM
does not: it has to name the SOURCE studio's namespace as well, because the enum type belongs to the
studio being derived. Without it the derive does not complain about the parameter, it simply errors,
with the same message-less state a missing body gives. `derivedEnum` in `features.mjs` is the way to
write one.

The handle also shows the other half of the derive rules already in the ledger: one derive placed at
two mate connectors, not two derives, since a second derive of the same source is refused. A quarter
turn about x on each connector lays the mask's axis along -y and stands its teardrop roof up the z
axis, which is the whole of the orientation the part needs.

Both parts inherit the thread studio's limits. The handle's bore must also FIT the peg it goes in:
at the default 10 mm thickness a 10 mm thread with a 1 mm depth puts the teardrop's roof outside the
peg and the boolean fails, where 9 mm is clean. That is the design being impossible rather than the
port being wrong — the source would cut the peg clean through — but it is the boundary, and it is
the roof rather than the bore that reaches it first.

### Shared geometry belongs in an Amalgam tool, not in every studio that uses it

The keyway was being redrawn four times, the tab pocket three, and each consumer separately
remembered that its copy was a cut. That is what AMALGAMATE is for (owner, 2026-09-06: *"why are we
redrawing the same keyway a million times? This is what Amalgamate exists for"*). One Part Studio
holds the shape; an Amalgam Tag in it says what its bodies are FOR — subtract, union, insert as new;
every consumer places one Amalgamate at a list of mate connectors. The boolean travels with the
geometry, which is the difference from a derive: a derive hands over the shape and leaves the intent
to be repeated at every call site.

`dovetailKeyway` is the first, and the arc baseplate is the first consumer: seven steps of offset
planes, two sections, a loft, a copy and a boolean became two mate connectors and one Amalgamate,
and the volumes did not move by a digit — 314201.424 before and after. The rest follow: the tab and
its pocket, and the HOK cutout, are the same case.

**The tool studio's frame is a standard.** The negative solids are drawn in the SAME frame as the
positive and insert solids, so a consumer can insert the real part at the connector that placed the
cut and have it land without assembly alignment; and everything is drawn about the origin so that a
mate connector's own +Z does the intended thing, a connector on a planar face giving +Z out of that
face. `hokConnector` is in violation and is on the list: measured, its connector body lies in the
x-y plane with thickness along Z (29.985 x 16.350 x 2.750) while its cutout tool has thickness along
Y (17.800 x 3.000 x 15.200) — the tool is the part's frame turned 90 degrees about x, and the two
cannot be placed at one connector. Fixing it moves every consumer's cutout connectors.

**Place the connector where the geometry goes; do not transform away from it** (owner, same day:
*"you transformed bodies that don't exist. The mate connectors didn't move with the transformed
body"*). A transform moves bodies and leaves behind the connectors that positioned them, so the two
stop agreeing as soon as a driving input moves. The arc baseplate now rotates only its two SKETCHED
bodies — a rectangle's constraint scheme freezes its axis alignment, so a rectangle cannot be drawn
turned — and places everything else at connectors carrying the half arc in their own rotation.

### Reading the source with OpenSCAD instead of by eye

Up to here every studio was ported by reading the SCAD and inferring what it built. The mapping
rules that came out of that are real, but there was no tool: the reading was the bottleneck and the
place mistakes came from. `partstudio-tools/scad-csg.mjs` closes that.

`openscad --export-format csg` runs the whole program — every module expanded, every variable
resolved, every `attach` and `anchor` and `$idx` worked out — and writes the result as a plain CSG
tree of booleans, 4x4 transforms and primitives with their numbers filled in. The reader parses it,
carries each transform down to the leaves, and reports one line per placed primitive: what it is,
how big, where, and which way round, with the chain of booleans above it so a body can be told from
a tool. `compareRuns` dumps the same model at two sets of inputs and reports which numbers moved,
which is how an evaluated dump gives up its parametrics.

**What it can and cannot tell you is the useful part.** A `cube`, `cylinder` or `sphere` comes
through analytic and ports across as itself. A `polyhedron` comes through as a MESH — a
`rotate_extrude`, a `path_sweep`, a `roof`, an `offset`, a hull and BOSL2's own rounded primitives
all collapse to one — and the dump says where it is and how big, and nothing about the construction
that made it. So the tool does not remove the reading; it removes the GUESSING, and it says which
is which. It also does the arithmetic a person gets wrong: a placement is the product of every
transform above it, decomposed back into a translation, an axis and an angle.

Two things it settled immediately on the curved parts. The arc baseplate's end pieces are placed by
numbers nobody would have guessed right — the top plate's tab pocket is offset along the end cap's
own TANGENT rather than by an arc length, so it sits at sqrt(R^2 + 7.5^2) from the arc centre, not
at R. And the source's frame is an artifact: BOSL2 anchors a swept solid to its bounding box, a box
that for the top plate even depends on Core_Section_Width, which the curved geometry never uses.
`frameShift` reads where the arc centre landed and moves the render onto the studio's frame, so no
check has to reason about it.

### An arc is a REVOLVE, not a swept path

The first arc studio drew its path as a sketched arc and swept the profile along it. That was wrong
twice, and the owner called both. An arc placed by its centre and both endpoints is over-defined by
its own radius — Onshape takes it as a WARNING and then ignores the input meant to drive it, so at
20, 45 and 90 degrees the studio returned the same solid, and the volume check duly reported 126%,
0% and -50%. A partial revolve about the arc centre takes the angle as a parameter and has no sketch
to solve at all. The open-path sketch builder that produced the arc was deleted rather than fixed.

The same pass took out the drawn axis sketches. Anywhere a construction line was standing in for an
axis, a MATE CONNECTOR does it with nothing drawn: `QueryFilterCompound.ALLOWS_AXIS` accepts one
directly, so a connector at the origin is the z axis for every revolve, rotation and pattern about
it. `features.mjs` `mateConnector` already made them for derive locations; they are the axis now too.

### Arc Top Plate (tab "Arc Top Plate", built 2026-09-06)

`arcTopPlate`: the straight top plate's twelve-sided profile revolved through Degrees_of_Arc about a
centre the riser's half depth plus Core_Radius away, with a tab pocket in the bottom face at each
end. Half is built and mirrored, the profile sitting on the Right plane at the arc's midpoint.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults (45 degrees, radius 50) | 199031.492 | 198975.99 | 0.028% |
| arc 60, radius 70 | 302385.505 | 302298.26 | 0.029% |
| arc 90 | 398603.718 | 398491.39 | 0.028% |
| arc 20 | 88158.033 | 88137.13 | 0.024% |
| core depth 280.5 | 361623.049 | 361521.25 | 0.028% |
| recess 3 | 200166.393 | 200110.57 | 0.028% |
| lip 2 | 199371.962 | 199316.37 | 0.028% |

Every face matched at every case. The residual is one-sided and constant at 0.028% because it is
the render's own faceting: the source sweeps at `$fn = 150`, so its arc is chords and sits inside
the true arc the studio revolves.

Core_Section_Width is not an input. The arc branch never reads it — it only moves the anchoring that
`frameShift` takes back out.

### Arc Baseplate (tab "Arc Baseplate", built 2026-09-06)

`arcBaseplate`: the same treatment of the baseplate's profile, with, at each end, a tab standing up
into the top plate's pocket, a support block carrying two dovetail keyways that open on the end
face, and two HOK connector cutouts in that face. Everything the source attaches to an end cap is
drawn as if that cap were the arc's midpoint and turned through half the arc about the axis.

| configuration | Onshape | SCAD | verdict |
| --- | --- | --- | --- |
| defaults | 314201.424 | 314120.27 | 0.026% |
| arc 60, radius 70 | 466803.317 | 466675.28 | 0.027% |
| arc 90 | 609225.478 | 609060.31 | 0.027% |
| arc 20 | 150277.093 | 150247.1 | 0.020% |
| core depth 280.5 | 541570.659 | 541424.74 | 0.027% |

Every face matched — 76 of them at the defaults, including both keyways and all four cutouts.

What the arc branch does NOT have is the straight plate's grid pocket, its openGrid board or its
back-wall cutouts. That is not an omission here: OpenSCAD's own evaluation of the module places
nothing of the kind, and the source's arc branch never asks for them.

Both arc plates fail at `coreRadius = 0`, and honestly: the arc centre is then only the riser's half
depth from the axis while the plate reaches half its own depth inside that, so the profile crosses
the axis and there is no revolve to make. The source fares no better — its sweep folds through
itself. The smallest radius that works is half the plate's depth less half the riser's, about 11 mm
at the defaults.

### The Arc Riser: correct the source, do not copy it

The owner's call, 2026-09-06: *"we're not constrained by OpenSCAD logic. If the author chose to do
bounding box logic for wall thickness, we need not follow their example. We can correct their design
that they've already flagged as flawed."*

So the wall gets a THICKNESS INPUT and the arc riser is a revolve of a section that already has the
wall in it, rather than a solid arc carved by a second sweep. The section is the same rectangle the
source sweeps, less the middle — which makes the whole part one revolve between two tail extrudes,
and makes the wall a number a user can set instead of a consequence of two bounding boxes.

The note below records what the source does, because the port's job is to say where it departs.

### What the source does, and why the ledger says so

The riser's curved form is a `rect([Riser_Depth, Riser_Height])` swept along a straight-arc-straight
path, so the riser's WIDTH becomes two 11 mm tails and the arc is the body — a 189 by 80 section
carried round. That much is a revolve between two extrudes and holds no surprises, and the end caps
carry sixteen HOK cutouts, the slide grooves and the backer tab pockets, all of which the CSG dump
places exactly.

The blocker is the middle. The source carves the solid arc down to a wall with a second sweep of
the same section, and places it like this:

```scad
if(arc >= 15)
tag("remove") down(0.01) back(arc < 25 ? 30 + 25 - arc : 30) zrot(180-arc/2)
    path_sweep(riserDeleteSize, riserDeletePath, anchor=anchor, spin=spin, orient=orient);
```

with its own comment above it: *"warning - bad math to remove the middle section of the arc - could
use improvements"*. Both sweeps are anchored to their OWN bounding boxes, which differ, so the 30 mm
`back` is not the offset that results: measured off the evaluation at arc 60 and radius 70, the
delete arc's centre sits 26.079 mm from the body's, not 30. The remaining wall's thickness is
therefore a function of two bounding boxes rather than of any stated dimension, and it steps at
arc = 15 and again at arc = 25.

That is a decision, not a task. Reproducing it means porting an artifact the author already calls
bad; building the wall properly means choosing a thickness the source never states. It wants the
owner's call — and it is exactly the kind of thing the checkpoint after the first push is for.

### Query variables, not baked ids

Selections go to Onshape as FeatureScript query strings, which regenerate correctly but draw in the
UI as "Unknown of <feature>" — the thing the owner flagged first. Rewriting each resolved selection
into the deterministic ids Onshape recorded for it fixed the display, and was wrong: those ids
belong to ONE configuration. The Top Plate End proved it. Three outlines, two of them suppressed by
the style enum, and the ids its body resolved to at the default style named nothing at the other
two, so both chamfers, the recess and the pocket failed there while every check at the default
passed. The dependency is transitive — the body extrude is itself unconditional and still hands out
ids that are — so no rule about which features to skip rescues it.

The answer, as the owner put it, is query variables. `queryVariable` is a STANDARD feature, so it
costs the document no custom-feature import: it names a query, and the features that use it select
`getQueryVariable(context, "name")`, re-evaluated on every regeneration. The reference has its own
node type, `BTMIndividualParametricQuery-3477` with `queryVariableName` beside the call, which is
what the UI draws as `#name`; sent as a plain query the same selection resolves identically but the
chip still reads "Unknown of". Baking is gone from `build.mjs`, and every chamfer in every studio
now points at a named query variable.

### Two defects the volume checks could not see

1. **Mirrored sketches anchored on the wrong side.** A rectangle's loop starts at its low corner,
   and the anchor is that corner's distance from the origin. For the left-hand copy of a mirrored
   pair that distance is centre PLUS half the width, not minus; three sketches (the riser's tab
   pockets, the backer's tabs, the backer's HOK blocks) used the right-hand expression for both,
   so the left copy solved to the wrong side. Two pockets on one side weigh the same as one on
   each, so every volume check passed. The owner saw it in the model. `SketchBuilder.rectangle`
   now takes a signed centre and derives each corner's distance from its own sign.
2. **Exact-integer length ratios floor one short.** Expressions evaluate in metres, so
   `floor((56 mm)/(28 mm))` came out as floor(1.9999999) = 1 and the backer at 87.5 mm got one grid
   row instead of two. Every floor of a length ratio now carries `+ 0.0001`.

Both are now caught mechanically: every check can name the OpenSCAD render it corresponds to
(`scad: { include, assignments, call }`), and `build.mjs` matches the render's planar faces
against the Onshape body's by normal, plane offset, extent and area, reporting same-plane extent
differences and sliver-gap faces separately from faces with no counterpart. A misplaced pocket
puts faces on planes the render does not have.

## 5. Queue

Ordered by what each one proves, not by size.

1. **Riser** — done; see the ledger.
2. **Backer** and the **openGrid Board** — done; see the ledger.
3. **Top plate** and **Top plate ends** — done; see the ledger.
4. **Baseplate core** and all three of its ends — done; see the ledger. Squared and rounded square
   are one studio with a corner radius input, since they are one module in the source.
5. **Drawers, drawer fronts, handle, T-screw** — all four done; see the ledger.

6. **A trapezoidal threaded rod studio** — done; see the ledger. The handle and the T-screw derive
   it rather than building a thread of their own, and pass the Small Screw Profile through to it so
   that the two parts cannot drift apart.

7. **Curved sections** — the Arc Top Plate and the Arc Baseplate are done; see the ledger. The Arc
   Riser is open, and the reason is in its own note below: its middle is carved out by a second
   sweep whose placement is an artifact of two independent bounding-box anchorings, which the
   source itself flags as bad math. NEXT, and it needs a decision rather than more work.

Then: a Deskware Variable Studio for the shared numbers (clearance 0.15, openGridSize 28, slide
dimensions), an assembly that mates the studios, and the FeatureScript or amalgam library the
owner has in mind.

## 6. Status

- 2026-09-05: tooling built and proven. HOK Connector (tab `448626062ebc3d6097524f16`) at parity
  with both OpenSCAD and the Fusion STEP. Screw Mount (tab `40160f2472ce8c506f9e1d09`) built with a
  configured derive of the half connector, every feature regenerating, bounding boxes and fin
  orientation exact in both configurations, volume at parity with the design intent and 44 mm3
  above the SCAD's assembled render for the reason given in the ledger. Part Studio 1 in the
  document is still the empty tab the owner created.
- 2026-09-05, later: the owner found the cutout chamfer overselected (all cap edges; the SCAD keeps
  the base sharp) and that query-string selections display as "Unknown of <feature>" in the UI.
  Both fixed: the model excludes the base edges (715.161 = SCAD), and the selection is now a named
  query variable (see "Query variables, not baked ids"). The first attempt at the display, baking
  each resolved selection into deterministic ids after insert, was later found to be wrong.
  OpenSCAD development snapshot, BOSL2 and the QuackWorks sources installed in permanent user-level
  locations (`partstudio-tools/README.md`, "Reference renders").
- Deviations chosen, for the owner to confirm: the screw mount's fin keeping its slot ridge (44 mm3
  over the SCAD's assembled render); the half connector not re-centred after the cut (the SCAD moves
  it by side1depth/2; the Screw Mount places it itself, so nothing depends on it yet).
- 2026-09-05, later still: Riser built (tab `aa6e2ea1841b03e0427e1ce6`), proving the derived
  cutout tool as a subtraction tool, feature patterns with an expression count, enum-driven
  suppression, offset planes and part mirrors. Mirrors were chosen over patterns wherever a
  direction sign would have had to be guessed.
- 2026-09-05, evening: openGrid Board (tab `ea544900b8fc12caffce70c9`) and Backer (tab
  `402bec527da2a0ca721c3ee1`) built, both at parity; the Backer derives the board with expression
  tile counts, which proves a configured derive can follow the deriving studio's inputs. The
  owner caught the mirrored-anchor defect in the Riser; face comparison against the render is now
  part of every check (see "Two defects" above). OpenSCAD development snapshot installed
  permanently.
- 2026-09-05, night: Top Plate (tab `4626b040dce2c9f26e3f8645`) and Top Plate End (tab
  `71ae2d260e20c07ffaeae3e1`) built, both at parity, which maps `path_sweep` along a straight path
  and `topPlateBuilderShape` over an arbitrary outline. Building them turned up two things about
  the tooling: a full circle needs its own sketch entity type, and baking deterministic ids is
  unsound for a configurable studio. The owner named query variables as the answer; baking is
  removed and all seven studios now carry named selections, each rebuilt and re-verified.
- 2026-09-05, night, after review: the owner asked for both discrepancies to be shown rather than
  asserted. The tab pocket is now unified at the design 4.15 in both top plates on their call, and
  `build.mjs` grew declared deviations to carry that honestly. The chamfer limit was measured
  rather than guessed — it is exactly radius >= chamfer width, so the corner radius input's floor
  moved from 6.5 to 6 — and left standing as the tab "Chamfer limit demo" in the document, with
  the OpenSCAD counterparts exported to `partstudio-tools/out/top-plate-end-radius-{1,6,50}.stl`.
- 2026-09-05, late: Baseplate core built (tab in the document, four configurations at parity, 411
  to 483 faces matched with one declared deviation). Two mechanisms learned, both recorded in the
  mapping rules: derive LOCATIONS instead of repeated derives, and a loft instead of a drafted
  extrude where a taper shifts along one axis.
- 2026-09-05, later: on the owner's reading of the model, the baseplate's grid offset is corrected
  (`centreGridOnPlate`, on by default) and the sketch compiler's closure rule fixed after the owner
  spotted two warned sketches. Upstream findings collected in DESKWARE_UPSTREAM_FINDINGS.md, to be
  sent to the Deskware author; nothing reported yet.
- 2026-09-06: the baseplate's ROUNDED end built and at parity, as a single revolve. `minkowski`
  mapped in general (it is always a sweep or a round; Deskware's only use is the segment case, and
  it means "everything below this surface"). The dovetail keyway factored into its own module now
  that two parts share it.
- 2026-09-06, later: the SQUARED baseplate end built and at parity in both configurations, which
  closes the `minkowski` case: `stretch()` used inside an `intersection()` is a trim, and a trim
  wants the roof's COMPLEMENT, which is a loft and never a chamfer. Ten studios now at parity.
- 2026-09-06, later still: the rounded square style folded into the same studio behind a corner
  radius input, and the body rebuilt around a PLANE at the end's angle rather than a flat build and
  a rotation — on the owner's read that the tree had gone contrived. Four features shorter, no
  throwaway body, and the corner deviation the first version carried is gone because the outline is
  now swept rather than approximated. `sweep`, `anglePlane`, `SketchBuilder.roundedRectangle` and
  `SketchBuilder.line` added to the tooling; the top plate end now shares the rounded rectangle.
- 2026-09-06, later again: the **drawer box** built and at parity across all six configurations,
  first try, with nothing on a different plane and nothing on a different extent — the first part
  where the render and the studio agree face for face. It closed out `rect_tube`, `rounding=` on a
  remove tool, and the `edge_profile_asym` roundover, and it turned up two BOSL2 behaviours worth
  the mapping table: `shiftout` clears the align direction as well as the attach normal, and an
  `xflip`ped roundover mask rolls the finished part's corner out rather than scooping the tool's.
  Eleven studios at parity.
- 2026-09-06, last: the **drawer front** built and at parity, first try, face for face at all six
  configurations a render can answer for. Two dead things in the source measured rather than
  assumed and written up: `Drawer_Front_Chamfer` is shadowed by a local `= 1`, and the handle
  screw's counterbore is attached outside the slab. The chamfer becomes a live input at the value
  the source uses; the counterbore is not built. Twelve studios at parity. The owner's call on the
  handle thread went into the method as rule 6: a BOSL2 primitive that is a construction in its
  own right gets its own importable element, because the next OpenSCAD port that calls the same
  library function should not have to build it again.
- 2026-09-06, last of the day: the **trapezoidal threaded rod** built and at parity — 0.002% on
  the external forms, -0.035% on the internal masks, which is the last of the render's own
  faceting. The first studio whose reference is a BOSL2 function rather than a Deskware module, and
  the first with a check for something no volume can see: a chirality probe, since a left-handed
  thread weighs exactly what a right-handed one does. `helix`, a sweep that locks its profile
  direction, and an angle configuration input added to the tooling. Owner's steer taken on the left
  hand: it is the same sweep along the opposite helix, so the two are exact mirrors. Thirteen
  studios at parity.
- Owner's call, 2026-09-06: **parity until the first version is pushed**, then a checkpoint and a
  deliberate pass over the geometry. Only obvious errors get corrected before that, so weaknesses
  found on the way — the drawer handle's thin walls, the slide pitch's 0.5 mm miss against
  Gridfinity's vertical unit — are written up and left alone.
- 2026-09-06, finishing the thread: EVERY input of `trapezoidal_threaded_rod` mirrored but the
  blunt-start family, on the owner's call not to have to come back to it — starts, taper, per-end
  bevel sense and size, handedness, fit allowance, teardrop. 14 checks, 44 assertions, none
  failing. `circularPatternParts`, a helix end radius and `SketchBuilder.polygonByPoints` added to
  the tooling; the last of those exists because a sketch's constraint scheme is frozen at build
  time and a tapered tooth's edges are upright only where the taper is zero.
- 2026-09-06, the thread finished properly: `blunt_start` and all four `lead_in_shape` values
  built, after the owner pushed back on calling them unbuildable. They are a REVOLVED TRIM, not a
  varying sweep — the fade scales the tooth's depth by a function of how far round the helix it is,
  and how far round the helix is how far along the axis, so it is a function of z alone. 20 checks,
  68 assertions, none failing, and one declared deviation: the fade's width taper, measured at
  0.072% and 0.319% and proved to be the whole residual by the abrupt shape's 0.024%.
- Next: the printed handle and the T-screw, both deriving the thread, then the curved sections.
