# partstudio-tools

Builds configurable Onshape Part Studios from model files, over a logged-in browser session. No
API key, nothing metered — the same route as `profiler-tools/` and `drawing-tools/`. Built for the
Deskware port (`docs/specs/DESKWARE_PORT_SPEC.md`), where OpenSCAD models are redrawn as native
Onshape features with configuration inputs instead of being imported as STEP.

## The loop

```bash
MODEL=deskware/hokConnector FRESH=1 node build.mjs
```

That finds or creates the tab named by the model, clears it (`FRESH=1`), writes the configuration
inputs, adds every feature in order, prints each feature's regeneration state, then evaluates the
studio at several configurations and compares the bodies it finds against the model's
expectations. Sessions are short-lived, so expect an assisted login.

| command | what it does |
| --- | --- |
| `MODEL=<path> node build.mjs` | build (or rebuild into the existing tab) and check |
| `MODEL=<path> FRESH=1 node build.mjs` | delete the tab's features first |
| `MODEL=<path> PS_EID=<eid> node build.mjs` | build into a specific tab |
| `MODEL=<path> CHECK_ONLY=1 node build.mjs` | run the checks and part naming on an already built tab |
| `MODEL=<path> CONFIG='{"endStyle":"ROUNDED"}' node feature-states.mjs` | every feature's state at one configuration, which `build.mjs` reports only at the defaults |
| `MODEL=<path> FEATURE="Bottom chamfer" node shot.mjs` | photograph the studio, optionally with one feature's dialog open |
| `OPENSCAD=... OPENSCADPATH=... node scad-reference.mjs <file.scad> [-D ...]` | render the SCAD source and print its volume and bounding box, the figures the checks compare against |

`OS_DID` / `OS_WID` point the tools at another document. Reports land in `out/<model>.json`.

Selections are sent as FeatureScript query strings, which the regen engine resolves but the UI
shows as "Unknown of <feature>". The answer is a QUERY VARIABLE: a `queryVariable` step names the
query, and the features that use it select `q.variable(name)`, which the UI draws as `#name`.

Freezing the deterministic ids a query resolved to is the other way to make a selection readable,
and it is wrong here. Those ids belong to one configuration. In a studio that switches geometry on
and off, ids resolved at the defaults name nothing at the other configurations and every feature
built on them fails — and the dependency is transitive, so a feature that is itself unconditional
still hands out ids that are, which is why no heuristic rescues it. A query variable is
re-evaluated on every regeneration instead.

## Reference renders

`scad-reference.mjs` renders with the OpenSCAD development snapshot installed at
`%LOCALAPPDATA%\Programs\OpenSCAD-Nightly` (portable unpack, on the user PATH, Start Menu shortcut
"OpenSCAD (Nightly)"; `OPENSCAD=` overrides). BOSL2 is cloned into `Documents\OpenSCAD\libraries`,
OpenSCAD's default library folder, so `include <BOSL2/std.scad>` resolves in the GUI and the CLI
alike. The QuackWorks sources are a sparse checkout (Deskware only) at `C:\Github\QuackWorks`. To
render one module of `Deskware_Main.scad`, write a wrapper that `include`s it, sets
`Show_Plate = 99;` (the including file's assignment overrides the included one, so the assembly view
stays off) and calls the module.

## Amalgamate, for geometry the whole ecosystem shares

A dovetail keyway, a tab, a connector cutout: these belong to the system, not to one part, and the
wrong answer is for every consuming studio to redraw the section. AMALGAMATE — the owner's custom
feature, public document `0e895d7eacdacb4177ac69da` — is the right one. One Part Studio holds the
shape once; an AMALGAM TAG in it says which of its bodies are tools to SUBTRACT, which to UNION and
which to insert as new; every consumer places one Amalgamate at a list of mate connectors.

**The boolean travels with the geometry.** That is the whole difference from a derive: a derive
brings the shape over and leaves the intent to be repeated at every call site, so each consumer has
to remember that this body is a cut. A tagged tool cannot be misused that way.

`features.mjs` has `amalgamTag` (in the tool studio) and `amalgamate` (in the consumer), over a
general `customFeature` builder that takes a `library` of `{ did, vid, eid, microversion }` — a
VERSION, because that is what a document may reference and what will not move underneath a studio
built against it. Two things about the parameter shape had to be read off a real feature rather than
guessed, and both are the same trap the derive's configuration enum sets:

* the `formPartStudio` reference still carries a `partQuery` even though its filter is
  ENTIRE_PART_STUDIO, and an EMPTY one is read as nothing, not as all of it. It wants
  `query = qEverything(EntityType.BODY);`.
* `secondaryAxisType` is an enum belonging to the feature studio that declares the feature, so it
  carries THAT namespace. Without it Amalgamate simply errors.

### The tool studio's frame is a standard, not a preference

Owner's rule, and it is what makes the tools worth having:

* **The negative solids are drawn in the same coordinate frame as the positive and insert solids.**
  A studio holds the cut AND the part that goes in it, co-located, so a consumer can insert the real
  part at the same connector that placed the cut and have it land — no assembly alignment.
* **Everything is drawn about the origin so a mate connector's own +Z does the intended thing.** A
  connector on a planar face gives +Z out of that face; a cutting tool drawn below z = 0 therefore
  cuts inward with no orientation argument at all.

`models/deskware/dovetailKeyway.mjs` is the pattern: mouth on z = 0, tool below it, running along +X
from the face it opens on.

**`hokConnector` is currently in violation** and needs fixing. Measured: the connector is
29.985 x 16.350 x 2.750 lying in the x-y plane with its thickness along Z, while its cutout tool is
17.800 x 3.000 x 15.200 with its thickness along Y — the tool is the part's frame turned 90 degrees
about x. The two cannot be placed at one connector, which is exactly what the standard exists to
prevent. Fixing it moves every consumer's cutout connectors, so it is a change to make deliberately.

### Place the connector where the geometry goes; do not transform away from it

A transform moves BODIES. The mate connectors that positioned them stay where they were, so the two
stop agreeing the moment a driving input changes — and a studio that draws a tool at a convenient
place and rotates it into position has left its own connectors behind. Put the rotation IN the
connector instead: a connector that already knows where it goes cannot come apart from it.

Only geometry that must be sketched is exempt, and for the reason the sketch section gives: a
rectangle's constraint scheme freezes its axis alignment, so a rectangle cannot be drawn turned. The
arc baseplate draws its tab and support block at the arc's midpoint and rotates those two bodies,
and places everything else — keyways, connector cutouts — at connectors that carry the half arc
themselves.

## Reading the source with OpenSCAD, not by eye

`scad-csg.mjs` asks OpenSCAD what the model actually is, instead of inferring it from the source.
`openscad --export-format csg` runs the whole program — modules expanded, variables resolved,
`attach` and `anchor` and `$idx` worked out — and writes a plain CSG tree; the reader parses it,
carries every transform down to the leaves and reports one line per placed primitive: what it is,
how big, where, which way round, and the chain of booleans above it so a body reads apart from a
tool.

```
node scad-csg.mjs "Deskware/Deskware_Main.scad" "riserBuilderPath(70, 107.5, arc=45);" -D Show_Plate=99
```

Know what it can and cannot say, because the split is the point:

* a `cube`, `cylinder` or `sphere` comes back ANALYTIC, with its dimensions and its exact placement,
  and ports across as itself;
* a `polyhedron` comes back a MESH — `rotate_extrude`, `path_sweep`, `roof`, `offset`, hull and
  BOSL2's rounded primitives all collapse to one — and the dump gives its position and size and
  nothing about the construction. Those are the parts to go and read the source for.

So it does not remove the reading, it removes the guessing, and it says which is which. Two helpers
go with it. `compareRuns(specA, specB)` dumps the same model at two sets of inputs and reports which
numbers moved, which is how an evaluated dump gives up its parametrics. `frameShift(spec, { local })`
reports how far a named point of the model's body — an arc centre, say — landed from where a studio
wants it, so a check can move the render onto the studio's frame instead of reasoning about BOSL2's
bounding-box anchoring; a model's `scad()` may hand `translate` over as a FUNCTION for that.

`reference.mjs` `dropFacetRuns` is the other half of comparing against a curved render: a surface of
revolution comes out of OpenSCAD as a ring of equal facets, and a kernel model has nothing planar
for them to match. A check that names `facetedAbout: [0, 0, 1]` has those rings taken out of the
render's inventory. Only rings of three or more identical faces go, and an unmatched Onshape face
still reports, so a ring wrongly dropped shows up as a failure rather than hiding one.

## Model files

`models/<family>/<name>.mjs` exports `model = { name, configuration, steps, checks, partName,
references }`:

- `configuration` — `quantityInput(id, label, defaultMm, [min, max])`, `booleanInput`, `enumInput`
  from `lib.mjs`. Features reference an input as `#id` inside any expression.
- `steps` — `{ key, make(ids, refs) }` in build order. `make` returns a feature JSON from
  `features.mjs` or a `SketchBuilder`. `ids` maps earlier keys to the featureIds Onshape
  returned — the server renames every feature on insert, so queries are always built from `ids`.
- `references` — `{ key: 'Tab name' }`; each resolves to `{ eid, microversion, namespace }` for a
  derive (`derivePartStudio`), read fresh because the microversion moves with every edit.
- `checks` — `{ label, configuration, expect(bodies), measure?, scad?, minFaceArea?, knownDeviations? }`. `configuration` is
  `{ id: mm | bool | 'enumId' | 'integer' }` or null for the defaults; `bodies` is every solid's
  `{ volume, min, max }` in millimetres; `measure` is an optional FeatureScript function of
  `(context, queries)` when the default report is not enough (the evaluation runs on a scratch
  copy, so it may cut and measure). `scad: { include, assignments, call }` names the OpenSCAD
  render of the same configuration (`reference.mjs` renders it); every planar face of the render
  is then matched against the Onshape body's faces by normal, plane offset, extent and area.
  Faces on the same plane with a different extent, and faces that are one side of a sliver gap in
  the render (the SCAD's 0.01 mm fudges), are reported but do not fail; a face with no counterpart
  does. A volume check cannot see a feature mirrored to the wrong side; this can.
  `knownDeviations` names faces the model MEANS to place differently from the render, each with a
  `reason` and a `matches(face)` predicate: they are reported and allowed while anything else
  unmatched still fails, so a deliberate departure never costs a loosened tolerance everywhere.
- `partName(bbox)` — names parts from their bounding boxes after the build.

## Sketches

`sketch.mjs` compiles turtle programs (BOSL2's `move / left / right / arcleft / arcright`, which is
how Deskware's profiles are written) and point polygons into fully constrained sketches: coincident
chains, HORIZONTAL / VERTICAL plus LENGTH on axis-aligned lines, a pair of DISTANCE projections on
diagonals, RADIUS plus TANGENT on arcs, and a FIXed construction point at the origin that every loop
is placed from. Each step carries the Onshape expression that drives it, so the nominal geometry is
only a starting point for the solver. The header comment in `sketch.mjs` states the degree-of-freedom
rule for closed loops.

## Things Onshape's API taught us here

- A standard feature's `featureType` is its FeatureScript FUNCTION name: `extrude`, `chamfer`,
  `revolve`, `mirror`, `transform`, `splitPart`, `deleteBodies`, `importDerived` — and the Boolean
  is `booleanBodies`, not `boolean`.
- A `featureId` sent on insert is not kept; use the one in the response.
- Configured suppression is `suppressionState: BTMSuppressionStateConfigured-2598` with one
  `BTMConfiguredValueByBoolean-1501` per input value (`suppressedByInput` in `features.mjs`).
- A derive stores the deterministic ids its part query resolved to at insert time and resolves
  THOSE on regeneration. A body whose identity changes with the source's configuration (a split
  hands one side a new identity) cannot be derived at that configuration; subtract instead.
- A derive's part query is re-evaluated by a restricted evaluator: `qCreatedBy`, `qEverything`,
  `qBodyType` and `qSubtraction` of those resolve; a geometric pick (`qFarthestAlong`) regenerates
  as CANNOT_RESOLVE_ENTITIES. `build.mjs` hands every model `refs.<key>.features` (the source's
  feature names to ids) so a part query can name the extrude that made the body.
- Part names are per configuration: a part named at the default configuration reads "Part 1"
  again when the studio is evaluated at another one.
- An integer parameter (a pattern's `instanceCount`) takes `floor(...)` of a length ratio, but the
  unit divisor must be parenthesised: `floor((#h - 66.5 mm)/(40 mm) + 1)` is accepted,
  `.../40 mm + 1` is "does not match its feature spec".
- `qParallelPlanes(faces, normal)` with two arguments allows antiparallel planes; pass `false` as
  the third argument to get one face of a box.
- Configured suppression by an enum input works with `BTMConfiguredValueByEnum-1923` entries
  (`enumValue`, `enumName` as declared on the input) — `suppressedByEnumValues` in `features.mjs`.
- Suppression by expression works: `suppressionState: BTMSuppressionStateExpression-1811` with a
  quantity parameter holding a comparison such as `#gap < 17 mm`; the feature is ACTIVE while the
  expression is true (`activeWhenExpression`). A pattern of one instance with `ADD` is
  BOOLEAN_BAD_INPUT, so guard patterns whose count can reach one.
- Default plane normals as pattern directions: Right is +x, Front is -y, Top is +z.
- Integer inputs are `BTMConfigurationParameterQuantity-1826` with `quantityType: INTEGER` and
  empty units (`integerInput`); in a `configuration=` string their value is a bare integer.
- Expressions evaluate lengths in metres, so `floor((56 mm)/(28 mm))` can be floor(1.9999999) = 1.
  Every floor of a length ratio carries `+ 0.0001` inside it (the SCAD's `quantdn` lands on 2).
  Found by measuring the studio after each feature with `rollbackBarIndex=` on the FeatureScript
  endpoint, which is the fastest way to locate a volume jump to a feature.
- `queryVariable` is a STANDARD feature, so naming a selection needs no custom feature imported
  into the document. Its `selectionType: SELECTION` branch takes an ordinary query-list parameter,
  which means a FeatureScript query string can be handed straight to it.
- A feature reads a query variable with `getQueryVariable(context, "name")`, not `getVariable`
  (which is the other variable store and throws) and not a bare `#name` (which does not parse
  inside a query string). `context` IS in scope in a query string.
- The reference the UI writes is its own node type, `BTMIndividualParametricQuery-3477`, carrying
  `queryVariableName` beside the call. Sent as a plain `BTMIndividualQuery-138` the same selection
  resolves identically but the chip still reads "Unknown of ..."; with the parametric type it
  reads `#name`. `fsQuery` in `sketch.mjs` recognises the call and emits the right node.
- A full circle in a sketch is `BTMSketchCurve-4` with circle geometry and a `centerId` — no start
  or end point and no parameter range. Sent as a `BTMSketchCurveSegment-155` spanning 0 to 2*pi it
  is accepted and drawn but bounds no region, so the extrude that follows finds nothing.
- An equal-offset chamfer cannot be wider than the corner radius it runs into: 2 mm into a 1 mm
  rounding fails, where OpenSCAD's `roof()` collapses that corner to a ridge and carries on. A
  shape meant to be chamfered has to be drawn with a square corner or a radius above the chamfer.
- A SECOND derive of the same Part Studio is rejected — the first regenerates, every later one
  errors, and distinct `partIdentity` values do not help. Placing a part more than once is what the
  derive's `location` parameter is for: it takes mate connectors and puts one instance at each.
- A `mateConnector` needs `entityInferenceType` alongside its `originQuery` (POINT, over the origin
  vertex). Without it the feature errors with nothing at all to say, in the API or the UI. Its
  `transform` block takes translation EXPRESSIONS and a rotation, so a connector is a parametric
  place to put something.
- An extrude's draft is not a general taper: it tilts EVERY side face by the draft angle. A section
  that shifts along one axis as it is swept (BOSL2's `taper`) leaves the faces square to that axis,
  so it is a loft between the two end sections. The volumes agree to a rounding error; only the
  face normals separate them, which is what the face comparison catches.
- The Part Studio page signals its own readiness: the feature list header appears when the tree
  has loaded and the parts list header when regeneration has produced something, both about five
  seconds in. `shot.mjs` waits on those rather than sleeping.
- A two-offset chamfer's `width1` lands on the face the edge shares with the EARLIER feature, `width2`
  on the face of the later one; read the result's face normals before trusting the assignment.
- The FeatureScript endpoint can inventory a body's planar faces (`evPlane`, `evArea`, `evBox3d`);
  set against the same inventory of the OpenSCAD STL, it locates a volume discrepancy to the face.
- Part names are written through `/metadata/.../e/{eid}/p` items, posting each item's `href` back
  verbatim — host and `?configuration=default` included.
- The FeatureScript evaluation endpoint accepts `configuration=` and runs on a scratch copy, so
  one call measures the studio at any configuration without touching it.
- The standard extrude has NO direction parameter: it always runs along its sketch plane's normal.
  A prism that leans away from its own profile is a `sweep` along a line, or a loft between two
  profiles.
- A sweep's PATH filter is `ConstructionObject.NO`, so a construction line is refused — and refused
  by erroring with nothing to say in the API or the UI. `SketchBuilder.line` draws the ordinary
  fixed line a path needs.
- For a feature at an angle, reach for a PLANE at that angle (`cPlane`, line and angle:
  `anglePlane`) rather than building flat and rotating the body. Both keep the sketch numbers
  nominal, but the rotation also needs a throwaway body to carry a profile into the rotated frame,
  and a delete afterwards.
- A BOOLEAN INTERSECTION hands its result back under a NEW identity: `qCreatedBy(<the extrude that
  made the target>, EntityType.BODY)` stops resolving, and every later feature that selected the
  body that way silently loses its target. Union and subtraction both keep it. Either put the
  intersection last, or name the result with a query variable.
- A chamfer cannot make the solid BELOW a chamfered surface. It always leaves its inset face on the
  side it cut from, so the skirt under a roof — wide at the roof's edge, narrow at its plateau —
  is a loft between the outline and the outline inset by the chamfer. Both shapes have identical
  face normals, so only the plane offsets say which one was built.
- A sweep's PROFILE CONTROL decides whether the section tilts. Left at `NONE` it stands normal to
  the path, which on a helix tilts it by the lead angle; `LOCK_DIRECTION` against a direction — a
  plane will do — keeps it upright, which is what a thread wants. The twist and scale parameters
  are only declared when the profile is not locked, so do not send them when it is.
- A `helix` starts at its axis entity's own ORIGIN, so a sketch line from the origin puts the
  helix's start there. Anything that has to begin elsewhere is swept from the origin and moved
  afterwards; a sketch construction line is fixed at its nominal position and cannot carry an
  expression, where `translateBodies` can.
- Where the geometry is curved everywhere, take the boolean's operands as EVERY SOLID —
  `qBodyType(qEverything(EntityType.BODY), BodyType.SOLID)` — rather than naming bodies by the
  feature that made them. It reads as what it is, and it is immune to the intersection identity
  problem above. A helix's curve is a wire body, so it is not swept up by that query.
- Configuration inputs are not all lengths: `quantityType: 'ANGLE'` with `units: 'degree'` gives a
  real angle input (`angleInput`), and a check passes one as the string `'30+degree'`.
- A UNION of bodies that only TOUCH is a union of bodies that do not intersect, and Onshape refuses
  it. Where two features are meant to meet exactly on a surface, sink one of them into the other by
  a hair — chosen so the sunk part is inside the other and the result is unchanged. Whether it is
  refused depends on how the two surfaces were arrived at: the same rib on the same cylinder unions
  happily, and on a cone, where one side is swept and the other revolved, it does not.
- A sketch's CONSTRAINT SCHEME is chosen from the geometry it is built with and frozen there: an
  edge lying axis-aligned gets a vertical or horizontal constraint and one length, a diagonal gets a
  projection on each axis. A shape whose edges change from one to the other as its inputs move
  cannot be dimensioned either way — place its VERTICES instead (`polygonByPoints`), which leaves
  every edge free to take whatever angle its ends imply.
- An expression can branch: `#bevelSize == 0 mm ? #threadDepth : #bevelSize` is accepted, so a
  numeric input can carry a "use the default" value. A BOOLEAN configuration input cannot appear in
  an expression at all, and suppression is keyed to ONE input.
- A feature that has to answer to TWO configuration inputs answers to one by being suppressed and to
  the other by having a PARAMETER configured: `BTMParameterConfigured-2222` carries `parameterId`
  and `configurationParameterId` and a `values` list of the same `BTMConfiguredValueByBoolean-1501`
  entries suppression uses (`configuredByBoolean` in `features.mjs`). The parameters INSIDE those
  values must not carry a `parameterId` of their own — only the wrapper may name the parameter, and
  a value that names one is refused with "has configured values using parameters that are assigned
  parameterId values". This is what collapsed two helices per thread end into one: the end
  suppresses it, the hand rewrites its `handedness`.
- A `queryVariable`'s NAME has to be a valid variable name — letters, digits and underscores, not
  starting with a digit. "Thread runout" is refused and the feature simply reads ERROR with no
  message; `threadRunoutEdges` is fine. It is the one place in these models where a feature's name
  is not free text.
- **A swept face that is geometrically a cone still comes back as a SPLINE.** The crest of a
  tapered thread lies exactly on a cone — every point's radius is the same linear function of its
  height — and `evSurfaceDefinition` reports SPLINE for it, so `qGeometry(..., GeometryType.CONE)`
  finds nothing. On the parallel version of the same thread the same face reports CYLINDER. Never
  identify a swept face by its surface type.
- What DOES identify it is the line that made it. `sketchEntityQuery(makeId(sketchId),
  EntityType.EDGE, "<entity id>")` names one segment of a sketch by the id the sketch builder gave
  it, and `qParallelEdges(candidates, thatEdge)` picks out the swept edges that run the same way.
  The thread's runout is "the shortest cap edge running the way the tooth's crest line runs" — no
  surface type, no radius, no area, so it survives a taper.
- Onshape's fillet does ASYMMETRIC blends: `isAsymmetric` with `otherRadius` and `flipAsymmetric`,
  and for a non-circular cross section the size parameter is `nonCircularRadius`, not `radius`.
  Which of the edge's two faces takes which setback is the edge's own business and nothing states
  it — measure the result and set `flipAsymmetric` from what you see. Volume will not tell you:
  swapping a blend's legs leaves its section's area alone.
- A derive can SET the source studio's configuration, and the values are the plain parameters any
  feature would take — a quantity whose expression names the deriving studio's own inputs works, so
  a shared profile can be passed down rather than copied. An ENUM is the exception: it has to carry
  the SOURCE studio's `namespace` as well as `enumName: "<parameterId>_conf"`, because the enum type
  belongs to the studio being derived. Without the namespace the derive does not complain about the
  parameter — it errors, with the same message-less state a missing body gives. `derivedEnum` in
  `features.mjs` writes one correctly. Booleans and quantities need no namespace.
- **A profile swept round a circular arc is a PARTIAL REVOLVE, and should be built as one.** An
  arc drawn as a sweep path — centre on the origin, both endpoints dimensioned — is over-constrained
  by one (the radius is implied twice), reaches Onshape as a WARNING, and the solver then simply
  ignores the input that was meant to drive it: at 20, 45 and 90 degrees the studio returned the
  same solid. A revolve about the arc centre takes the angle as a parameter and has no sketch to
  solve. The open-path builder that produced the arc has been removed rather than fixed.
- **`FilletCrossSection.CONIC` is far less robust than CIRCULAR.** On a thread's runout edge a conic
  blend at rho 0.5 would not build past a setback of about 0.7 mm where a circular one reached 2 mm.
  Neither `allowEdgeOverflow` nor `smoothTransition` moved it. Where a conic is the right section on
  paper, check that it builds at the sizes the inputs allow before committing to it.
