// trapezoidalThread.mjs — BOSL2's `trapezoidal_threaded_rod` as a configurable Part Studio.
//
// Not a Deskware part. It is library geometry that Deskware calls three ways — the printed
// handle's female thread, the same thread's mating T-screw, and a dead module that never runs —
// and that any other OpenSCAD port calling the same function would otherwise have to build again.
// So it stands on its own with the library function's parameters as its inputs, and the parts that
// need a thread derive it.
//
// Source: BOSL2 `threading.scad`, `trapezoidal_threaded_rod` and the `generic_threaded_rod` it
// hands off to. The thread form is a symmetric trapezoid: from the crest, each flank falls
// `threadDepth` while running `threadDepth*tan(flankAngle)` along the axis, and the crest and root
// share what is left of the pitch. So the tooth is a section in the plane through the axis, swept
// along a helix — the sweep locks its profile to the axis direction, because an unlocked sweep
// tilts the section by the helix's lead angle and BOSL2's does not tilt.
//
// The rod runs from z = 0 to its length, about the world z axis. A thread that is CUT SQUARE —
// BOSL2's `blunt_start = false` — is swept a lead past each end and then trimmed back, so that it
// runs full and is cut off rather than tapering away. A thread that FADES is swept exactly its own
// length and blended at each end; see below.
//
// WHAT MAPS TO WHAT. Every input of the library function is here except the blunt-start family;
// several arrive under a different name because the library's are implicit or redundant:
//
//   d, l, pitch, thread_depth   outerDiameter, length, pitch, threadDepth
//   flank_angle                 flankAngle. `thread_angle` is twice it and BOSL2 refuses both
//   starts                      starts. The lead is `pitch*starts`, and the extra starts are the
//                               thread patterned about the axis — a turn of 360/starts moves a
//                               start along by exactly one pitch
//   left_handed                 leftHanded, as the same sweep of the same tooth along the
//                               opposite helix, so the two hands are exact mirrors
//   internal, $slop             slop, added twice to the radius, which is all `internal` does to
//                               the size (`islop = internal ? 2*$slop : 0`). The other thing it
//                               decides is which way the end bevels face, and the bevel inputs
//                               below say that outright, so there is no separate `internal`
//                               switch to get out of step with them
//   bevel1, bevel2              bevelStart, bevelEnd, each NONE, INWARD or OUTWARD, with a size
//                               apiece. BOSL2's sense is implicit — `true` chamfers an external
//                               rod IN and flares an internal mask OUT, and "reverse" swaps them —
//                               so: external `bevel = true` is INWARD, internal `bevel = true` is
//                               OUTWARD, `bevel = false` is NONE, and a number sets the size
//   teardrop                    teardrop
//   d1/d2                       outerDiameter and endDiameter, the second zero for "the same".
//                               A tapered thread also SHEARS its tooth: BOSL2 places the profile
//                               at the mean radius and skews it, so a point's radius follows the
//                               cone at its own axial position rather than at the tooth's centre.
//                               That shear is drawn into the tooth here, which is why the tooth is
//                               placed by its corners rather than by its edges — two of them are
//                               upright only where the taper is zero, and a sketch's constraints
//                               are fixed when it is built
//   blunt_start, lead_in_shape  threadEnds: cut square, or faded with the shape named. BOSL2's own
//                               default is a fade; this studio's is the square cut, which is the
//                               form Deskware uses and what most of the checks exercise
//   lead_in, end_len            leadInLength (an arc length, zero for BOSL2's default of one
//                               thread depth) and endLength. Given per end in the library, one
//                               setting for both here
//   thread_angle                not an input; give the flank angle, which is half of it
//   anchor, spin, orient        not inputs; the studio has its own frame, base at z = 0
//   length, h, height           not inputs; aliases of `l`
//
// A FADE IS A FILLET. BOSL2 gives its lead-in as an ARC LENGTH along the helix, and over that arc
// the tooth rises its whole depth — so in the helix's own frame the lead-in is a blend between two
// faces the thread already has, and the two setbacks a blend needs are exactly the two numbers
// BOSL2 states. A faded thread is therefore swept along a helix that runs the thread's own length
// rather than a lead past each end, which leaves the tooth ending on a flat face through the axis,
// as BOSL2's does; the lead-in is then the blend between that end face and the crest, running the
// lead-in arc along the crest and the depth the shape gives up into the end face. Each of the four
// shapes is a section a blend already has:
//
//   default, sqrt   a circular blend, asymmetric. BOSL2's curve is a parabola, which is a conic at
//                   rho 0.5, and the fillet takes a conic cross section with a rho — but Onshape
//                   will not BUILD one here past a setback of about 0.7 mm where a circular blend
//                   reaches 2 mm, which rules the conic out for any thread deeper than that (the
//                   lead-in defaults to one thread depth). Measured, the circular section is also
//                   the closer of the two to BOSL2's curve, being the fuller
//   smooth, ogive   a circular blend, and asymmetric, which makes it the ellipse BOSL2 draws
//   linear          a chamfer between the same two setbacks
//   cut             no blend at all; the thread is there at full depth or not there
//
// None of the four reaches zero depth: BOSL2 stops each at a minimum scale (0.05, 0.1, and for the
// ogive whatever its radius leaves, 0.769 at the default lead-in), which is why the setback into
// the end face is less than the whole thread depth and why the tooth ends on a stub rather than a
// knife edge. The blend's own setback leaves that stub without being asked to.
//
// What the blend does not carry is the fade's other half: BOSL2 also narrows the tooth ALONG THE
// AXIS by three quarters of the depth scale plus a quarter. That would be a second blend on the
// two flank edges, at a different setback again, meeting the first in a corner. It is left out and
// measured, and the abrupt shape is the control: having no lead-in at all, it has no width taper
// either, so what it scores is what the rest of the construction is worth.
//
// The two shapes a blend cannot draw exactly are the two that are not tangent to the faces they
// run between. BOSL2's sqrt leaves the crest at about 27 degrees rather than along it, and its
// ogive leaves the end face at about 30 degrees rather than square to it; a fillet is tangent to
// both by construction. The endpoints are exact either way, so what this costs is the curvature
// between them, and it is measured rather than argued about.
//
// The blend has a LIMIT, and it is a solver limit rather than a geometric one: no lead-in longer
// than about 2 mm will build on this edge, whatever the thread's size, and the feature errors
// rather than approximating. That is four times BOSL2's own default and past the point where the
// width taper this leaves out is the larger error anyway, but it is a real ceiling and the checks
// stop at it rather than pretending otherwise.
//
// BOSL2 also scales an internal radius by `1/cos(180/sides)` so its faceted cylinder circumscribes
// the nominal one. That is a compensation for faceting, not design, and an exact kernel has
// nothing to compensate; it is not reproduced here, and the reference renders are taken at a
// resolution where it has all but vanished.
//
// The teardrop, for an internal thread that has to print as a horizontal hole, is a 45 degree roof
// springing from the bore's own 45 degree points, on a skirt that drops to the bore's centre line.
// The skirt looks redundant — it is inside the bore's own crest radius throughout — but the bore is
// a thread, not a cylinder, so wherever the skirt stands over a groove it fills it. Left off, the
// mask comes out 0.6 mm3 light on Deskware's own bore.
//
// The thread form has a limit BOSL2 asserts and this studio does not: the crest cannot be narrower
// than nothing, so `threadDepth*tan(flankAngle)` must not exceed half the pitch.
import { SketchBuilder } from '../../sketch.mjs';
import {
  revolve, sweep, helix, loft, offsetPlane, translateBodies, booleanBodies, circularPatternParts,
  fillet, chamferTwoOffsets, queryVariable, suppressedByInput, suppressedByEnumValues, q,
} from '../../features.mjs';
import { quantityInput, angleInput, integerInput, booleanInput, enumInput } from '../../lib.mjs';

const DEFAULTS = {
  outerDiameter: 6.747, endDiameter: 0, length: 10, pitch: 3, flankAngle: 60, threadDepth: 0.5,
  starts: 1, slop: 0, teardrop: false, leftHanded: false,
  bevelStart: 'INWARD', bevelStartSize: 0, bevelEnd: 'INWARD', bevelEndSize: 0,
  threadEnds: 'CUT_SQUARE', leadInLength: 0, endLength: 0,
};
const THREAD_ENDS = ['CUT_SQUARE', 'FADE', 'FADE_LINEAR', 'FADE_OGIVE', 'FADE_STEP'];

const BEVELS = ['NONE', 'INWARD', 'OUTWARD'];

// BOSL2's `teardrop = true`: the roof rises this fraction of the bore's radius above the chord
// joining its 45 degree points. A number in place of `true` would add to the 0.05.
const TEARDROP_RISE_FRACTION = '(1 - 1/sqrt(2) + 0.05)';
const TEARDROP_FRACTION = 1 - 1 / Math.SQRT2 + 0.05;

// Expressions shared by several features. A bevel size of zero means the size BOSL2 gives a
// blunt-start-off bevel, which is one thread depth.
const MAJOR = '#outerDiameter/2 + 2*#slop';
const MAJOR_END = '(#endDiameter == 0 mm ? #outerDiameter : #endDiameter)/2 + 2*#slop';
const MINOR = `(${MAJOR}) - #threadDepth`;
const MINOR_END = `(${MAJOR_END}) - #threadDepth`;
// Radius gained per unit of length, zero on a parallel thread.
const TAPER = `((${MAJOR_END}) - (${MAJOR}))/#length`;
const FLANK_RUN = '#threadDepth*tan(#flankAngle)';
const CREST_HALF = `#pitch/4 - (${FLANK_RUN})/2`;
// The tooth's half-width where it meets the true root. BOSL2 calls it the profile's margin, and it
// is how far in from each end a faded thread starts.
const TOOTH_HALF = `#pitch/4 + (${FLANK_RUN})/2`;
const LEAD = '#pitch*#starts';
const SWEEP_HEIGHT = `#length + 2*(${LEAD})`;
// A lead-in is given as an ARC length, which is what a blend along the crest wants and so needs no
// converting. Zero means BOSL2's default of one thread depth.
const LEAD_IN_ARC = '(#leadInLength == 0 mm ? #threadDepth : #leadInLength)';
// The divisor is parenthesised on purpose: `x/1 mm` parses as `(x/1) mm`, which is a length again.
// BOSL2's ogive does its arithmetic on the lead-in's millimetre value with no units at all, so its
// radius has to be read the same way to come out the same shape.
const LEAD_IN_NUMBER = `((${LEAD_IN_ARC})/(1 mm))`;
const OGIVE_RADIUS = `(((${LEAD_IN_NUMBER})*(${LEAD_IN_NUMBER}) + 0.9975)/1.9)`;
// Where a faded thread starts: one tooth half-width in from the end, plus any unthreaded length
// asked for. It is the tooth's CENTRE, which is what the helix carries.
const FADE_START = `#pitch/4 + (${FLANK_RUN})/2 + #endLength`;
// How deep into the end face each lead-in reaches — the depth the shape gives up, which is all of
// it bar the stub BOSL2 leaves at its minimum scale.
const FADE_DEPTH = {
  FADE: '0.95*#threadDepth',
  FADE_LINEAR: '0.9*#threadDepth',
  FADE_OGIVE: `#threadDepth*((${OGIVE_RADIUS}) - sqrt((${OGIVE_RADIUS})*(${OGIVE_RADIUS}) - (${LEAD_IN_NUMBER})*(${LEAD_IN_NUMBER})))`,
};
const BEVEL_START = '(#bevelStartSize == 0 mm ? #threadDepth : #bevelStartSize)';
const BEVEL_END = '(#bevelEndSize == 0 mm ? #threadDepth : #bevelEndSize)';
// The tooth is buried a tenth of its depth into the core rather than standing exactly on it. The
// two meet along a surface either way, and the buried part is inside the core, so the solid is the
// same — but a union of bodies that only touch is a union of bodies that do not intersect, and on
// a tapered thread, where the swept root and the cone are the same surface arrived at two
// different ways, Onshape refuses it.
const CORE_OVERLAP = '#threadDepth/10';
// The tooth's half-width where it is drawn, a flank's run further out than the crest's for every
// bit of depth it has — the buried part included, or the flanks would come out shallower than the
// flank angle asks for.
const ROOT_HALF = `#pitch/4 + tan(#flankAngle)*(#threadDepth/2 + (${CORE_OVERLAP}))`;

// A sweep carries the profile along the path keeping the offset it starts with, and the helix
// starts at the axis line's own origin, so a thread that has to begin anywhere else is swept from
// z = 0 and moved there afterwards. Every radius below therefore comes in a pair: where the tooth
// is DRAWN and where the helix STARTS, both read at the height the sweep will end up at. On a
// tapered thread the cone has already drawn in or out by the move, so the move is what they are
// measured from — which is why a thread cut square (moved down a lead) and one that fades (moved
// up to its own start) cannot share a profile.
const SEAT_MINOR = (moved) => `(${MINOR}) - (${CORE_OVERLAP}) + (${TAPER})*(${moved})`;
const SEAT_MAJOR = (moved) => `(${MAJOR}) + (${TAPER})*(${moved})`;
const HELIX_START_RADIUS = (moved) => `(${MINOR}) + (${TAPER})*(${moved})`;
const HELIX_END_RADIUS = (moved, height) => `(${MINOR}) + (${TAPER})*((${moved}) + (${height}))`;
// A thread cut square is swept a lead past each end and trimmed back; a faded one is swept exactly
// its own length, which is what leaves its tooth ending on a flat face for the lead-in to blend.
const RUN_MOVE = `-(${LEAD})`;
const FADE_MOVE = FADE_START;
const FADE_HEIGHT = `#length - 2*(${FADE_START})`;
// The skirt's shoulders are drawn in from the roof's springing by three quarters of a thread depth,
// along the 45 degree ray they sit on.
const TEARDROP_DRAW_IN = '0.75*#threadDepth/sqrt(2)';
const teardropExprs = (major) => ({
  base: `(${major})/sqrt(2)`,
  rise: `(${major})*${TEARDROP_RISE_FRACTION}`,
  top: `(${major})/sqrt(2) - (${major})*${TEARDROP_RISE_FRACTION}`,
  shoulder: `(${major})/sqrt(2) - (${TEARDROP_DRAW_IN})`,
  drawIn: TEARDROP_DRAW_IN,
});
const teardropNominal = (major, depth) => {
  const base = major / Math.SQRT2;
  const rise = major * TEARDROP_FRACTION;
  return { base, rise, top: base - rise, shoulder: base - (0.75 * depth) / Math.SQRT2 };
};

const nominal = (() => {
  const major = DEFAULTS.outerDiameter / 2 + 2 * DEFAULTS.slop;
  const majorEnd = (DEFAULTS.endDiameter === 0 ? DEFAULTS.outerDiameter : DEFAULTS.endDiameter) / 2 + 2 * DEFAULTS.slop;
  const flankRun = DEFAULTS.threadDepth * Math.tan((DEFAULTS.flankAngle * Math.PI) / 180);
  const taper = (majorEnd - major) / DEFAULTS.length;
  const lead = DEFAULTS.pitch * DEFAULTS.starts;
  const fadeStart = DEFAULTS.pitch / 4 + flankRun / 2 + DEFAULTS.endLength;
  return {
    major,
    majorEnd,
    minor: major - DEFAULTS.threadDepth,
    minorEnd: majorEnd - DEFAULTS.threadDepth,
    taper,
    seatMinor: (moved) => major - DEFAULTS.threadDepth - DEFAULTS.threadDepth / 10 + taper * moved,
    seatMajor: (moved) => major + taper * moved,
    crestHalf: DEFAULTS.pitch / 4 - flankRun / 2,
    rootHalf: DEFAULTS.pitch / 4 + Math.tan((DEFAULTS.flankAngle * Math.PI) / 180) * (DEFAULTS.threadDepth / 2 + DEFAULTS.threadDepth / 10),
    bevel: DEFAULTS.threadDepth,
    length: DEFAULTS.length,
    toothHalf: DEFAULTS.pitch / 4 + flankRun / 2,
    fadeStart,
    runMove: -lead,
    fadeMove: fadeStart,
    teardrop: teardropNominal(major, DEFAULTS.threadDepth),
    teardropEnd: teardropNominal(majorEnd, DEFAULTS.threadDepth),
  };
})();

/** The helix axis: a fixed construction line up the world z axis from the origin. */
function axisSketch() {
  const sketch = new SketchBuilder({ name: 'Thread axis', plane: 'Front' });
  sketch.constructionLine('axis', [0, 0], [0, 10]);
  return sketch;
}

/**
 * One thread tooth, as a section in the plane through the axis (x is the radius, y the axial
 * position): wide at the root, narrow at the crest, its flanks running `threadDepth*tan(flankAngle)`
 * for every `threadDepth` they rise, and the whole of it sheared by the taper so that each corner
 * sits at the cone's radius for its own axial position. Placed corner by corner, because the two
 * edges that are upright on a parallel thread are not on a tapered one.
 *
 * The corners run root, crest, crest, root, so the segments run flank, CREST, flank, root, and the
 * crest is the second. The lead-in's blend names it to find the edge it has to run along.
 */
const TOOTH_CREST = 'tooth1';
function toothSketch(name, movedExpr, movedMm) {
  const { rootHalf, crestHalf, taper } = nominal;
  const minor = nominal.seatMinor(movedMm);
  const major = nominal.seatMajor(movedMm);
  const minorExpr = SEAT_MINOR(movedExpr);
  const majorExpr = SEAT_MAJOR(movedExpr);
  const sketch = new SketchBuilder({ name, plane: 'Front' });
  sketch.polygonByPoints('tooth', [
    [minor - taper * rootHalf, -rootHalf],
    [major - taper * crestHalf, -crestHalf],
    [major + taper * crestHalf, crestHalf],
    [minor + taper * rootHalf, rootHalf],
  ], [
    { x: `(${minorExpr}) - (${TAPER})*(${ROOT_HALF})`, y: ROOT_HALF },
    { x: `(${majorExpr}) - (${TAPER})*(${CREST_HALF})`, y: CREST_HALF },
    { x: `(${majorExpr}) + (${TAPER})*(${CREST_HALF})`, y: CREST_HALF },
    { x: `(${minorExpr}) + (${TAPER})*(${ROOT_HALF})`, y: ROOT_HALF },
  ]);
  return sketch;
}

/**
 * A half-section against the axis, from the axis out to `startRadius` at the base and `endRadius`
 * at the top: the rod's core at the root of the thread, or the envelope it is trimmed to at the
 * crest. Corner-placed for the same reason the tooth is — its outer edge is upright only where
 * the taper is zero.
 */
function sectionSketch(name, id, startMm, endMm, startExpr, endExpr) {
  const sketch = new SketchBuilder({ name, plane: 'Front' });
  const { length } = nominal;
  sketch.polygonByPoints(id, [[0, 0], [startMm, 0], [endMm, length], [0, length]], [
    {}, { x: startExpr }, { x: endExpr, y: '#length' }, { y: '#length' },
  ]);
  return sketch;
}

/**
 * One end's bevel tool, as a half-section against the axis. An INWARD bevel is the ring outside a
 * 45 degree cone, to be cut away, which leaves the end face at the crest radius less the bevel; an
 * OUTWARD one is the solid under that cone, to be added, which fills the last of the thread's
 * grooves so the end opens out to the full crest.
 */
function bevelSketch({ atEnd, outward, sizeExpr, sizeMm, majorExpr, majorMm }) {
  const name = `${atEnd ? 'End' : 'Start'} bevel, ${outward ? 'outward' : 'inward'}`;
  const sketch = new SketchBuilder({ name, plane: 'Front' });
  const { length } = nominal;
  const major = majorMm;
  const b = sizeMm;
  const near = atEnd ? length - b : 0;
  const far = atEnd ? length : b;
  const diagonal = { dx: sizeExpr, dy: sizeExpr };
  const farEdge = atEnd ? `#length - (${sizeExpr})` : `${sizeExpr}`;
  if (outward) {
    const points = atEnd
      ? [[0, near], [major - b, near], [major, far], [0, far]]
      : [[0, near], [major, near], [major - b, far], [0, far]];
    sketch.polygon('bevel', points, {
      anchor: { x: null, y: atEnd ? farEdge : null },
      exprs: atEnd
        ? { 0: `(${majorExpr}) - (${sizeExpr})`, 1: diagonal, 2: majorExpr, 3: sizeExpr }
        : { 0: majorExpr, 1: diagonal, 2: `(${majorExpr}) - (${sizeExpr})`, 3: sizeExpr },
    });
  } else {
    const points = atEnd
      ? [[major, near], [2 * major, near], [2 * major, far], [major - b, far]]
      : [[major - b, near], [2 * major, near], [2 * major, far], [major, far]];
    sketch.polygon('bevel', points, {
      anchor: {
        x: atEnd ? majorExpr : `(${majorExpr}) - (${sizeExpr})`,
        y: atEnd ? farEdge : null,
      },
      exprs: atEnd
        ? { 0: majorExpr, 1: sizeExpr, 2: `(${majorExpr}) + (${sizeExpr})`, 3: diagonal }
        : { 0: `(${majorExpr}) + (${sizeExpr})`, 1: sizeExpr, 2: majorExpr, 3: diagonal },
    });
  }
  return sketch;
}

/**
 * The teardrop, in plan: a 45 degree roof springing from the bore's 45 degree points, standing on
 * a skirt that drops to the centre line from shoulders drawn in along the same rays. One of these
 * sits at each end of the bore and they are lofted, since a tapered bore's ends differ.
 */
function teardropSketch(name, plane, shape, exprs) {
  const sketch = new SketchBuilder({ name, plane });
  const { base, rise, top, shoulder } = shape;
  sketch.polygon('roof', [
    [-shoulder, shoulder], [-shoulder, 0], [shoulder, 0], [shoulder, shoulder],
    [base, base], [top, base + rise], [-top, base + rise], [-base, base],
  ], {
    anchor: { x: exprs.shoulder, y: exprs.shoulder },
    exprs: {
      0: exprs.shoulder,
      1: `2*(${exprs.shoulder})`,
      2: exprs.shoulder,
      3: { dx: exprs.drawIn, dy: exprs.drawIn },
      4: { dx: exprs.rise, dy: exprs.rise },
      5: `2*(${exprs.top})`,
      6: { dx: exprs.rise, dy: exprs.rise },
      7: { dx: exprs.drawIn, dy: exprs.drawIn },
    },
  });
  return sketch;
}

const whenTeardrop = (featureJson) => suppressedByInput(featureJson, 'teardrop', false);
const whenBevel = (input, value) => (featureJson) =>
  suppressedByEnumValues(featureJson, input, `${input}_conf`, BEVELS, BEVELS.filter((v) => v !== value));
const whenEnds = (...values) => (featureJson) =>
  suppressedByEnumValues(featureJson, 'threadEnds', 'threadEnds_conf', THREAD_ENDS, THREAD_ENDS.filter((v) => !values.includes(v)));
const FADED = THREAD_ENDS.filter((v) => v !== 'CUT_SQUARE');
const whenFaded = whenEnds(...FADED);

/**
 * What no volume or bounding box can tell: which way the thread winds, and how many starts it has.
 * Both are invisible to the standard measures — a left-handed thread is the right-handed one's
 * mirror and weighs the same, and a two-start thread of the same pitch weighs the same as a
 * one-start thread because it has the same tooth per unit length. This walks a ring of probe
 * points at the radius only a tooth can reach, and reports where the tooth is at two heights a
 * quarter pitch apart, and how many separate teeth the ring crosses.
 *
 * The probe radius and heights are the default configuration's: midway between the root at 2.8735
 * and the crest at 3.3735, at 2 mm and 2.75 mm up a 3 mm pitch.
 */
const PROBE = `function(context is Context, queries)
{
    const solids = qBodyType(qEverything(EntityType.BODY), BodyType.SOLID);
    const body = evaluateQuery(context, solids)[0];
    const bounds = evBox3d(context, { "topology" : body });
    const probeRadius = 3.2235 * millimeter;
    const steps = 180;
    var crest = [];
    var teeth = 0;
    for (var k = 0; k < 2; k += 1)
    {
        const height = (2 + k * 0.75) * millimeter;
        var alongX = 0;
        var alongY = 0;
        var inside = makeArray(steps, false);
        for (var i = 0; i < steps; i += 1)
        {
            const around = i * 360 / steps * degree;
            const probe = vector(probeRadius * cos(around), probeRadius * sin(around), height);
            inside[i] = size(evaluateQuery(context, qContainsPoint(solids, probe))) > 0;
            if (inside[i])
            {
                alongX = alongX + cos(around);
                alongY = alongY + sin(around);
            }
        }
        crest = append(crest, atan2(alongY, alongX) / degree);
        if (k == 0)
        {
            for (var i = 0; i < steps; i += 1)
            {
                if (inside[i] && !inside[(i + steps - 1) % steps])
                {
                    teeth = teeth + 1;
                }
            }
        }
    }
    return [{
                "volume" : evVolume(context, { "entities" : solids }) / (millimeter * millimeter * millimeter),
                "min" : [bounds.minCorner[0] / millimeter, bounds.minCorner[1] / millimeter, bounds.minCorner[2] / millimeter],
                "max" : [bounds.maxCorner[0] / millimeter, bounds.maxCorner[1] / millimeter, bounds.maxCorner[2] / millimeter],
                "crest" : crest,
                "teeth" : teeth
            }];
}`;

const expectHand = (rightHanded) => (bodies) => {
  const body = bodies[0];
  if (!body || !Array.isArray(body.crest)) return [{ name: 'thread found to probe', ok: false, detail: 'no crest reading' }];
  let advance = body.crest[1] - body.crest[0];
  while (advance <= -180) advance += 360;
  while (advance > 180) advance -= 360;
  const ok = rightHanded ? advance > 60 && advance < 120 : advance < -60 && advance > -120;
  return [{
    name: `tooth turns ${rightHanded ? 'counterclockwise' : 'clockwise'} as it rises`,
    ok,
    detail: `${advance.toFixed(1)} degrees over a quarter pitch`,
  }];
};

const expectStarts = (count) => (bodies) => {
  const body = bodies[0];
  if (!body) return [{ name: 'thread found to probe', ok: false, detail: 'no reading' }];
  return [{ name: `${count} tooth around the rod`, ok: body.teeth === count, detail: `${body.teeth} found` }];
};

// Half a turn of taper on the steepest case here, which is what a tapered thread's widest crest
// can move by; z keeps the tight allowance.
const TAPERED_SIZE = [0.12, 0.12, 0.03];

// OpenSCAD renders of trapezoidal_threaded_rod (snapshot 2026.09.03), taken at $fn = 400 so that
// faceting is worth about 0.004% rather than the 0.25% Deskware's own $fn = 50 costs on a part
// that is curved everywhere. The internal renders run from z = -0.001 to length + 0.001, the
// shiftout BOSL2 gives its lead-in flares; this studio ends them flush.
const REFERENCE = {
  external: { volume: 305.6944, size: [6.747, 6.747, 10.000] },
  noBevels: { volume: 307.7033, size: [6.747, 6.747, 10.000] },
  bigBevels: { volume: 296.6114, size: [6.747, 6.747, 10.000] },
  twoStarts: { volume: 305.7006, size: [6.747, 6.747, 10.000] },
  internal: { volume: 204.8298, size: [7.047, 7.047, 6.002] },
  internalInward: { volume: 200.6098, size: [7.047, 7.047, 6.000] },
  teardrop: { volume: 218.3221, size: [7.047, 7.223, 6.002] },
  finePitch: { volume: 305.8173, size: [6.747, 6.747, 10.000] },
  deep: { volume: 629.3634, size: [10.000, 10.000, 10.000] },
  fadeDefault: { volume: 295.9031, size: [6.747, 6.747, 10.000] },
  fadeLinear: { volume: 295.8118, size: [6.747, 6.747, 10.000] },
  fadeOgive: { volume: 296.1187, size: [6.747, 6.747, 10.000] },
  fadeStep: { volume: 296.2091, size: [6.747, 6.747, 10.000] },
  fadeLongLeadIn: { volume: 294.9614, size: [6.747, 6.747, 10.000] },
  fadeEndLength: { volume: 286.2285, size: [6.747, 6.747, 10.000] },
  // A tapered thread's crest leans, so its widest point falls short of the diameter asked for and
  // lands where the helix's phase puts it; the render is 7.775 by 7.757 across for that reason,
  // and every tapered case below is a little out of round for the same reason.
  tapered: { volume: 333.5600, size: [7.775, 7.757, 10.000], sizeTol: TAPERED_SIZE },
  taperedReversed: { volume: 333.5600, size: [7.714, 7.807, 10.000], sizeTol: TAPERED_SIZE },
  taperedSteep: { volume: 400.1575, size: [9.532, 9.496, 10.000], sizeTol: TAPERED_SIZE },
  taperedTwoStarts: { volume: 333.5662, size: [7.805, 7.766, 10.000], sizeTol: TAPERED_SIZE },
  taperedFinePitch: { volume: 333.6734, size: [7.807, 7.836, 10.000], sizeTol: TAPERED_SIZE },
  taperedFade: { volume: 323.3888, size: [7.614, 7.464, 10.000], sizeTol: TAPERED_SIZE },
};

// A TAPERED thread's bounding box across the axis does not measure its size. Its widest point is
// the crest at the lowest z the thread reaches, the helix passes each side of the axis once every
// half turn, and the cone gains half a turn's worth of taper between one pass and the next — so
// where the widest crest lands is a question about the helix's phase, and it moves by a tenth of a
// millimetre between renders that are otherwise the same thread. The tapered checks say so by
// giving x and y their own allowance, sized to half a turn of taper, while z keeps the tight one.
const near = (a, b, tol) => Math.abs(a - b) <= tol;
const expectThread = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  const size = body.max.map((v, i) => v - body.min[i]);
  const sizeTol = (i) => (Array.isArray(ref.sizeTol) ? ref.sizeTol[i] : ref.sizeTol) ?? 0.03;
  results.push({
    name: 'size',
    ok: size.every((v, i) => near(v, ref.size[i], sizeTol(i))) && near(body.min[2], 0, 0.02),
    detail: `${size.map((v) => v.toFixed(3)).join(' x ')} from z = ${body.min[2].toFixed(3)}`,
  });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({
    name: 'volume against OpenSCAD',
    ok: Math.abs(err) < (ref.volumeTol ?? 0.002),
    detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)${ref.because ? ` — allowed to ${(100 * ref.volumeTol).toFixed(1)}%: ${ref.because}` : ''}`,
  });
  return results;
};

const MASK = { slop: 0.075, length: 6, bevelStart: 'OUTWARD', bevelEnd: 'OUTWARD' };

export const model = {
  name: 'Trapezoidal Thread',
  configuration: [
    quantityInput('outerDiameter', 'Outer diameter', DEFAULTS.outerDiameter, [0.5, 500]),
    quantityInput('endDiameter', 'Outer diameter at the top', DEFAULTS.endDiameter, [0, 500]),
    quantityInput('length', 'Length', DEFAULTS.length, [0.5, 500]),
    quantityInput('pitch', 'Pitch', DEFAULTS.pitch, [0.1, 100]),
    angleInput('flankAngle', 'Flank angle', DEFAULTS.flankAngle, [1, 80]),
    quantityInput('threadDepth', 'Thread depth', DEFAULTS.threadDepth, [0.05, 50]),
    integerInput('starts', 'Starts', DEFAULTS.starts, [1, 20]),
    quantityInput('slop', 'Fit allowance', DEFAULTS.slop, [0, 5]),
    enumInput('bevelStart', 'Bevel at the base', [
      { id: 'NONE', name: 'None' }, { id: 'INWARD', name: 'Inward' }, { id: 'OUTWARD', name: 'Outward' },
    ], DEFAULTS.bevelStart),
    quantityInput('bevelStartSize', 'Base bevel size', DEFAULTS.bevelStartSize, [0, 50]),
    enumInput('bevelEnd', 'Bevel at the top', [
      { id: 'NONE', name: 'None' }, { id: 'INWARD', name: 'Inward' }, { id: 'OUTWARD', name: 'Outward' },
    ], DEFAULTS.bevelEnd),
    quantityInput('bevelEndSize', 'Top bevel size', DEFAULTS.bevelEndSize, [0, 50]),
    enumInput('threadEnds', 'Thread ends', [
      { id: 'CUT_SQUARE', name: 'Cut square' },
      { id: 'FADE', name: 'Fade out' },
      { id: 'FADE_LINEAR', name: 'Fade out, linear' },
      { id: 'FADE_OGIVE', name: 'Fade out, smooth' },
      { id: 'FADE_STEP', name: 'Start abruptly' },
    ], DEFAULTS.threadEnds),
    quantityInput('leadInLength', 'Lead-in length', DEFAULTS.leadInLength, [0, 200]),
    quantityInput('endLength', 'Unthreaded length at each end', DEFAULTS.endLength, [0, 200]),
    booleanInput('teardrop', 'Teardrop roof', DEFAULTS.teardrop),
    booleanInput('leftHanded', 'Left handed', DEFAULTS.leftHanded),
  ],
  steps: [
    { key: 'axis', make: () => axisSketch().build() },
    // The helix starts at the axis line's own origin, so the thread is swept from z = 0 and moved
    // to where it belongs afterwards. A thread cut square is moved DOWN a lead, which puts a full
    // lead of over-run below the rod and above it for the trim to take back; a faded one is moved
    // UP to its own start, and runs only its own length, so its tooth ends on a flat face.
    // The hand is not a second helix but the same helix wound the other way, which is why it comes
    // through as a configured parameter rather than as a suppressed pair: suppression answers to
    // one input, and these already spend theirs on which kind of end the thread has. The two hands
    // are therefore the same sweep of the same tooth, and each is exactly the other's mirror.
    { key: 'path', make: (ids) => whenEnds('CUT_SQUARE')(helix({ name: 'Thread path', axis: q.constructionEdges(ids.axis), pitch: LEAD, height: SWEEP_HEIGHT, startRadius: HELIX_START_RADIUS(RUN_MOVE), endRadius: HELIX_END_RADIUS(RUN_MOVE, SWEEP_HEIGHT), oppositeHandWhen: 'leftHanded' })) },
    { key: 'fadePath', make: (ids) => whenFaded(helix({ name: 'Faded thread path', axis: q.constructionEdges(ids.axis), pitch: LEAD, height: FADE_HEIGHT, startRadius: HELIX_START_RADIUS(FADE_MOVE), endRadius: HELIX_END_RADIUS(FADE_MOVE, FADE_HEIGHT), oppositeHandWhen: 'leftHanded' })) },
    // Two tooth sketches for the two moves, because on a tapered thread the cone has drawn in or
    // out by the distance the sweep is moved, and the tooth is drawn where it lands.
    { key: 'tooth', make: () => whenEnds('CUT_SQUARE')(toothSketch('Thread tooth', RUN_MOVE, nominal.runMove).build()) },
    { key: 'fadeTooth', make: () => whenFaded(toothSketch('Faded thread tooth', FADE_MOVE, nominal.fadeMove).build()) },
    { key: 'rib', make: (ids) => sweep({ name: 'Thread', profiles: q.plus(q.sketchRegions(ids.tooth), q.sketchRegions(ids.fadeTooth)), path: q.plus(q.edgesOf(ids.path), q.edgesOf(ids.fadePath)), lockDirection: q.plane('Top') }) },
    { key: 'ribSeat', make: (ids) => whenEnds('CUT_SQUARE')(translateBodies({ name: 'Seat the thread', bodies: q.bodiesOf(ids.rib), dz: RUN_MOVE })) },
    { key: 'fadeSeat', make: (ids) => whenFaded(translateBodies({ name: 'Seat the faded thread', bodies: q.bodiesOf(ids.rib), dz: FADE_MOVE })) },

    // The lead-in blends the tooth's end face into its crest. Naming that edge is the whole trick:
    // what names it is the LINE THAT MADE IT: of the four edges the tooth's end face has, the crest
    // and the root are the two that run the way the sketch's crest line runs — the flanks cross it —
    // and of those two the crest is always the shorter, because the root stands a flank's run wider
    // on each side. Nothing here reads a surface type or a radius, which is what makes it survive a
    // taper: the crest of a tapered thread is geometrically a cone, but a sweep hands it back as a
    // spline and every question asked about its shape gets the wrong answer.
    //
    // It is a named query because it has to be re-read at every configuration, and it runs before
    // the starts are patterned so that one blend serves them all. Only a faded thread has anything
    // to select: a thread cut square is swept past both ends, so the caps it would be asking after
    // are over-run that the trim takes away.
    { key: 'runout', make: (ids) => whenFaded(queryVariable({ name: 'threadRunoutEdges', query: q.smallest(q.parallelTo(q.capEdges(ids.rib), q.sketchEdge(ids.fadeTooth, TOOTH_CREST))), description: 'Where the tooth ends, at the crest' })) },
    // `flip` is what puts the lead-in arc on the crest and the depth into the end face rather than
    // the other way about; which of an edge's two faces takes which setback is the edge's own
    // business and nothing states it, so it was measured — the tooth's end face still stands 0.385
    // above the root on the smooth shape, which is the stub BOSL2 leaves and only lands there one
    // way round.
    { key: 'fadeRound', make: () => whenEnds('FADE')(fillet({ name: 'Lead-in', edges: q.variable('threadRunoutEdges'), radius: LEAD_IN_ARC, otherRadius: FADE_DEPTH.FADE, flip: true, tangentPropagation: false })) },
    { key: 'fadeSmooth', make: () => whenEnds('FADE_OGIVE')(fillet({ name: 'Smooth lead-in', edges: q.variable('threadRunoutEdges'), radius: LEAD_IN_ARC, otherRadius: FADE_DEPTH.FADE_OGIVE, flip: true, tangentPropagation: false })) },
    { key: 'fadeBevel', make: () => whenEnds('FADE_LINEAR')(chamferTwoOffsets({ name: 'Linear lead-in', edges: q.variable('threadRunoutEdges'), width1: LEAD_IN_ARC, width2: FADE_DEPTH.FADE_LINEAR, oppositeDirection: true, tangentPropagation: false })) },

    // A turn of 360/starts carries a start along the axis by exactly one pitch, which is what makes
    // the extra starts a pattern about the axis rather than a second sweep.
    { key: 'ribStarts', make: (ids) => circularPatternParts({ name: 'Thread starts', bodies: q.bodiesOf(ids.rib), axis: q.constructionEdges(ids.axis), count: '#starts' }) },
    { key: 'coreProfile', make: () => sectionSketch('Thread core', 'core', nominal.minor, nominal.minorEnd, MINOR, MINOR_END).build() },
    { key: 'core', make: (ids) => revolve({ name: 'Thread core', regions: q.sketchRegions(ids.coreProfile), axis: q.constructionEdges(ids.axis) }) },
    // From here the booleans take every solid there is rather than naming bodies by the feature
    // that made them: an intersection hands its result back under a new identity, and this tree
    // has one in the middle of it.
    { key: 'joinRib', make: () => booleanBodies({ name: 'Thread on the core', operation: 'UNION', tools: q.allSolids() }) },
    // One envelope, whatever the ends do: the rod at its crest, from base to top. A thread cut
    // square is swept past both ends and needs this to cut it back; a faded one already stops
    // where it should, bar the corner of the first tooth, which reaches a little below the base
    // because the tooth is buried in the core and its buried corner is the widest part of it.
    // BOSL2 clamps that same corner off.
    { key: 'envelope', make: () => sectionSketch('Thread envelope', 'envelope', nominal.major, nominal.majorEnd, MAJOR, MAJOR_END).build() },
    { key: 'envelopeBody', make: (ids) => revolve({ name: 'Thread envelope', regions: q.sketchRegions(ids.envelope), axis: q.constructionEdges(ids.axis) }) },
    { key: 'trim', make: () => booleanBodies({ name: 'Trim to length', operation: 'INTERSECTION', tools: q.allSolids() }) },

    { key: 'startIn', make: () => whenBevel('bevelStart', 'INWARD')(bevelSketch({ atEnd: false, outward: false, sizeExpr: BEVEL_START, sizeMm: nominal.bevel, majorExpr: MAJOR, majorMm: nominal.major }).build()) },
    { key: 'startInBody', make: (ids) => whenBevel('bevelStart', 'INWARD')(revolve({ name: 'Base bevel tool', regions: q.sketchRegions(ids.startIn), axis: q.constructionEdges(ids.axis) })) },
    { key: 'startInCut', make: (ids) => whenBevel('bevelStart', 'INWARD')(booleanBodies({ name: 'Bevel the base', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.startInBody), targets: q.solidsExcept(ids.startInBody) })) },
    { key: 'startOut', make: () => whenBevel('bevelStart', 'OUTWARD')(bevelSketch({ atEnd: false, outward: true, sizeExpr: BEVEL_START, sizeMm: nominal.bevel, majorExpr: MAJOR, majorMm: nominal.major }).build()) },
    { key: 'startOutBody', make: (ids) => whenBevel('bevelStart', 'OUTWARD')(revolve({ name: 'Base lead-in', regions: q.sketchRegions(ids.startOut), axis: q.constructionEdges(ids.axis) })) },
    { key: 'startOutJoin', make: () => whenBevel('bevelStart', 'OUTWARD')(booleanBodies({ name: 'Open the base', operation: 'UNION', tools: q.allSolids() })) },

    { key: 'endIn', make: () => whenBevel('bevelEnd', 'INWARD')(bevelSketch({ atEnd: true, outward: false, sizeExpr: BEVEL_END, sizeMm: nominal.bevel, majorExpr: MAJOR_END, majorMm: nominal.majorEnd }).build()) },
    { key: 'endInBody', make: (ids) => whenBevel('bevelEnd', 'INWARD')(revolve({ name: 'Top bevel tool', regions: q.sketchRegions(ids.endIn), axis: q.constructionEdges(ids.axis) })) },
    { key: 'endInCut', make: (ids) => whenBevel('bevelEnd', 'INWARD')(booleanBodies({ name: 'Bevel the top', operation: 'SUBTRACTION', tools: q.bodiesOf(ids.endInBody), targets: q.solidsExcept(ids.endInBody) })) },
    { key: 'endOut', make: () => whenBevel('bevelEnd', 'OUTWARD')(bevelSketch({ atEnd: true, outward: true, sizeExpr: BEVEL_END, sizeMm: nominal.bevel, majorExpr: MAJOR_END, majorMm: nominal.majorEnd }).build()) },
    { key: 'endOutBody', make: (ids) => whenBevel('bevelEnd', 'OUTWARD')(revolve({ name: 'Top lead-in', regions: q.sketchRegions(ids.endOut), axis: q.constructionEdges(ids.axis) })) },
    { key: 'endOutJoin', make: () => whenBevel('bevelEnd', 'OUTWARD')(booleanBodies({ name: 'Open the top', operation: 'UNION', tools: q.allSolids() })) },

    { key: 'roof', make: () => whenTeardrop(teardropSketch('Teardrop roof', 'Top', nominal.teardrop, teardropExprs(MAJOR)).build()) },
    { key: 'roofTopPlane', make: () => whenTeardrop(offsetPlane({ name: 'Bore top', plane: q.plane('Top'), offset: '#length' })) },
    { key: 'roofTop', make: (ids) => whenTeardrop(teardropSketch('Teardrop roof at the top', `query=qCreatedBy(makeId("${ids.roofTopPlane}"), EntityType.FACE);`, nominal.teardropEnd, teardropExprs(MAJOR_END)).build()) },
    { key: 'roofBody', make: (ids) => whenTeardrop(loft({ name: 'Teardrop roof', profiles: [q.sketchRegions(ids.roof), q.sketchRegions(ids.roofTop)] })) },
    { key: 'joinRoof', make: () => whenTeardrop(booleanBodies({ name: 'Roof on the bore', operation: 'UNION', tools: q.allSolids() })) },
  ],
  partName: () => 'Thread',
  checks: [
    { label: 'external screw', configuration: null, expect: expectThread(REFERENCE.external), scad: scad({}), minFaceArea: 5 },
    { label: 'no bevels', configuration: { bevelStart: 'NONE', bevelEnd: 'NONE' }, expect: expectThread(REFERENCE.noBevels), scad: scad({ bevel: 'false' }), minFaceArea: 5 },
    { label: 'bevels of 1 mm', configuration: { bevelStartSize: 1, bevelEndSize: 1 }, expect: expectThread(REFERENCE.bigBevels), scad: scad({ bevel: '1' }), minFaceArea: 5 },
    { label: 'internal mask', configuration: MASK, expect: expectThread(REFERENCE.internal), scad: scad({ l: 6, internal: true, slop: 0.075 }), minFaceArea: 5 },
    { label: 'internal mask, bevelled inward', configuration: { ...MASK, bevelStart: 'INWARD', bevelEnd: 'INWARD' }, expect: expectThread(REFERENCE.internalInward), scad: scad({ l: 6, internal: true, slop: 0.075, bevel: '"reverse"' }), minFaceArea: 5 },
    { label: 'internal mask with teardrop', configuration: { ...MASK, teardrop: true }, expect: expectThread(REFERENCE.teardrop), scad: scad({ l: 6, internal: true, teardrop: true, slop: 0.075 }), minFaceArea: 5 },
    { label: 'pitch 2, flank angle 30', configuration: { pitch: 2, flankAngle: '30+degree' }, expect: expectThread(REFERENCE.finePitch), scad: scad({ pitch: 2, flank: 30 }), minFaceArea: 5 },
    { label: 'thread depth 1 on a 10 mm rod', configuration: { outerDiameter: 10, flankAngle: '30+degree', threadDepth: 1 }, expect: expectThread(REFERENCE.deep), scad: scad({ d: 10, flank: 30, depth: 1 }), minFaceArea: 5 },
    { label: 'faded ends', configuration: { threadEnds: 'FADE', ...{ bevelStart: 'NONE', bevelEnd: 'NONE' } }, expect: expectThread(REFERENCE.fadeDefault), scad: scad({ blunt: true }), minFaceArea: 5 },
    { label: 'faded ends, linear', configuration: { threadEnds: 'FADE_LINEAR', ...{ bevelStart: 'NONE', bevelEnd: 'NONE' } }, expect: expectThread(REFERENCE.fadeLinear), scad: scad({ blunt: true, shape: 'linear' }), minFaceArea: 5 },
    { label: 'faded ends, smooth', configuration: { threadEnds: 'FADE_OGIVE', ...{ bevelStart: 'NONE', bevelEnd: 'NONE' } }, expect: expectThread(REFERENCE.fadeOgive), scad: scad({ blunt: true, shape: 'smooth' }), minFaceArea: 5 },
    { label: 'thread starting abruptly', configuration: { threadEnds: 'FADE_STEP', ...{ bevelStart: 'NONE', bevelEnd: 'NONE' } }, expect: expectThread(REFERENCE.fadeStep), scad: scad({ blunt: true, shape: 'cut' }), minFaceArea: 5 },
    { label: 'faded ends, lead-in 2 mm', configuration: { threadEnds: 'FADE', leadInLength: 2, ...{ bevelStart: 'NONE', bevelEnd: 'NONE' } }, expect: expectThread(REFERENCE.fadeLongLeadIn), scad: scad({ blunt: true, leadIn: 2 }), minFaceArea: 5 },
    { label: 'faded ends, 1 mm unthreaded', configuration: { threadEnds: 'FADE', endLength: 1, ...{ bevelStart: 'NONE', bevelEnd: 'NONE' } }, expect: expectThread(REFERENCE.fadeEndLength), scad: scad({ blunt: true, endLen: 1 }), minFaceArea: 5 },
    // The taper is a whole second way of generating the thread — the tooth is sheared, the core and
    // the envelope are cones, and the helix changes radius as it climbs — so it is worth more than
    // one case. These walk it both ways round, hard over, against a second start, against a
    // different pitch and flank angle, and against the new faded ends.
    { label: 'tapered, 8 mm to 6 mm', configuration: { outerDiameter: 8, endDiameter: 6 }, expect: expectThread(REFERENCE.tapered), scad: scad({ d: 8, d2: 6 }), minFaceArea: 5 },
    { label: 'tapered the other way, 6 mm to 8 mm', configuration: { outerDiameter: 6, endDiameter: 8 }, expect: expectThread(REFERENCE.taperedReversed), scad: scad({ d: 6, d2: 8 }), minFaceArea: 5 },
    { label: 'tapered hard, 10 mm to 5 mm', configuration: { outerDiameter: 10, endDiameter: 5 }, expect: expectThread(REFERENCE.taperedSteep), scad: scad({ d: 10, d2: 5 }), minFaceArea: 5 },
    { label: 'tapered, two starts', configuration: { outerDiameter: 8, endDiameter: 6, starts: '2' }, expect: expectThread(REFERENCE.taperedTwoStarts), scad: scad({ d: 8, d2: 6, starts: 2 }), minFaceArea: 5 },
    { label: 'tapered, pitch 2 and flank angle 30', configuration: { outerDiameter: 8, endDiameter: 6, pitch: 2, flankAngle: '30+degree' }, expect: expectThread(REFERENCE.taperedFinePitch), scad: scad({ d: 8, d2: 6, pitch: 2, flank: 30 }), minFaceArea: 5 },
    { label: 'tapered, faded ends', configuration: { outerDiameter: 8, endDiameter: 6, threadEnds: 'FADE', bevelStart: 'NONE', bevelEnd: 'NONE' }, expect: expectThread(REFERENCE.taperedFade), scad: scad({ d: 8, d2: 6, blunt: true, bevel: 'false' }), minFaceArea: 5 },
    { label: 'two starts', configuration: { starts: '2' }, expect: expectThread(REFERENCE.twoStarts), scad: scad({ starts: 2 }), minFaceArea: 5 },
    { label: 'two starts, two teeth around', configuration: { starts: '2' }, measure: PROBE, expect: expectStarts(2) },
    { label: 'one start, one tooth around', configuration: null, measure: PROBE, expect: expectStarts(1) },
    { label: 'right handed by default', configuration: null, measure: PROBE, expect: expectHand(true) },
    { label: 'left handed on request', configuration: { leftHanded: true }, measure: PROBE, expect: expectHand(false) },
  ],
};

/**
 * The OpenSCAD render of the BOSL2 function itself, raised so its base sits at z = 0 as the studio
 * has it. Rendered through Deskware's file only because that is what includes BOSL2.
 */
export function scad({ d = 6.747, d2 = null, l = 10, pitch = 3, flank = 60, depth = 0.5, starts = 1, internal = false, teardrop = false, slop = 0, bevel = null, blunt = false, shape = null, leadIn = null, endLen = null }) {
  const args = [d2 === null ? `d=${d}` : `d1=${d}, d2=${d2}`, `l=${l}`, `pitch=${pitch}`, `flank_angle=${flank}`, `thread_depth=${depth}`, '$fn=400'];
  if (!blunt) args.push('blunt_start=false');
  if (shape) args.push(`lead_in_shape="${shape}"`);
  if (leadIn !== null) args.push(`lead_in=${leadIn}`);
  if (endLen !== null) args.push(`end_len=${endLen}`);
  if (starts !== 1) args.push(`starts=${starts}`);
  if (internal) args.push('internal=true', `$slop=${slop}`);
  if (teardrop) args.push('teardrop=true');
  if (bevel !== null) args.push(`bevel=${bevel}`);
  return {
    include: 'Deskware/Deskware_Main.scad',
    assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true },
    call: `up(${l / 2}) trapezoidal_threaded_rod(${args.join(', ')});`,
  };
}
