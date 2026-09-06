// screwMount.mjs — the Deskware Screw Mount as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/DeskwareScrewMount.scad`. A rounded plate with a 2 mm chamfer round
// its top, two countersunk screw holes, and a HALF HOK connector standing on it as a fin: the
// connector's cut face sits on the plate (0.01 mm into it, as the SCAD's attach overlap has it)
// and its tab end points up. The fin's 16.35 mm width runs along the plate's short axis unless
// `rotateConnector` turns it along the long one, matching Rotate_HOK_Connector.
//
// The connector is not redrawn here: it is DERIVED from the HOK Connector studio with its `half`
// input set, which is the "library of amalgams" route this port is meant to prove. Configuration
// inputs mirror the SCAD parameters; Plate_Width stays derived as screwDistance + 20 mm.
// Reference volumes are OpenSCAD renders (development snapshot, roof enabled); see
// docs/specs/DESKWARE_PORT_SPEC.md.
import { SketchBuilder } from '../../sketch.mjs';
import { extrude, chamfer, revolve, mirrorFeatures, rotateBodies, translateBodies, booleanBodies, derivePartStudio, queryVariable, suppressedByInput, q } from '../../features.mjs';
import { quantityInput, booleanInput } from '../../lib.mjs';
import { booleanParam, quantityParam } from '../../sketch.mjs';

const DEFAULTS = {
  screwDistance: 20, screwDiameter: 4.1, screwHeadDiameter: 7.2, screwHeadInset: 1,
  plateThickness: 2.75, plateDepth: 20, rotateConnector: false,
};
const CORNER_RADIUS = 2.2;
// BOSL2's mask2d_chamfer(2) takes the chamfer's edge length (its hypotenuse), so each leg is 2/sqrt(2).
const TOP_CHAMFER_EXPRESSION = '2 mm / sqrt(2)';
const OVERLAP = 0.01;

/** The plate outline: a rounded rectangle (screwDistance + 20) by plateDepth, corners 2.2 mm. */
function plateSketch({ screwDistance, plateDepth }) {
  const width = screwDistance + 20;
  const sketch = new SketchBuilder({ name: 'Plate outline', plane: 'Top' });
  const loop = sketch.loop('plate', {
    start: [-width / 2 + CORNER_RADIUS, -plateDepth / 2],
    heading: 0,
    anchor: { x: `(#screwDistance + 20 mm)/2 - ${CORNER_RADIUS} mm`, y: '#plateDepth/2' },
  });
  const long = ['move', width - 2 * CORNER_RADIUS, `#screwDistance + 20 mm - ${2 * CORNER_RADIUS} mm`];
  const short = ['move', plateDepth - 2 * CORNER_RADIUS, `#plateDepth - ${2 * CORNER_RADIUS} mm`];
  const corner = ['arcLeft', CORNER_RADIUS, 90];
  loop.run([long, corner, short, corner, long, corner, short, corner]).close();
  return { sketch, loop };
}

/**
 * Half-section of one countersunk hole on the Front plane, revolved about its own axis. The
 * SCAD's screw_hole starts 0.01 mm above the plate (attach shiftout), so the recess floor is at
 * plateThickness + 0.01 - inset, the 45-degree cone runs (head - screw)/2 below that, and the
 * through hole overshoots the underside by 0.01 mm.
 */
function holeSketch({ screwDistance, screwDiameter, screwHeadDiameter, screwHeadInset, plateThickness }) {
  const x0 = screwDistance / 2;
  const top = plateThickness + OVERLAP;
  const headRadius = screwHeadDiameter / 2;
  const screwRadius = screwDiameter / 2;
  const cone = headRadius - screwRadius;
  const sketch = new SketchBuilder({ name: 'Countersink section', plane: 'Front' });
  sketch.polygon('hole', [
    [x0, top],
    [x0 + headRadius, top],
    [x0 + headRadius, top - screwHeadInset],
    [x0 + screwRadius, top - screwHeadInset - cone],
    [x0 + screwRadius, -OVERLAP],
    [x0, -OVERLAP],
  ], {
    anchor: { x: '#screwDistance/2', y: `#plateThickness + ${OVERLAP} mm` },
    exprs: {
      0: '#screwHeadDiameter/2',
      1: '#screwHeadInset',
      2: { dx: '(#screwHeadDiameter - #screwDiameter)/2', dy: '(#screwHeadDiameter - #screwDiameter)/2' },
      3: `#plateThickness + ${2 * OVERLAP} mm - #screwHeadInset - (#screwHeadDiameter - #screwDiameter)/2`,
      4: '#screwDiameter/2',
    },
  });
  sketch.constructionLine('axis', [x0, -2], [x0, top + 2], { throughPoint: 'hole0.start' });
  return { sketch };
}

/** A fixed construction line through the origin, on `plane`, along the plane's y axis. */
function axisSketch(name, plane) {
  const sketch = new SketchBuilder({ name, plane });
  sketch.constructionLine('axis', [0, -10], [0, 10]);
  return { sketch };
}

const connectorBody = (ids) => q.bodiesOf(ids.connector);

// OpenSCAD renders (snapshot 2026.09.03, --enable=roof). The assembled DeskwareScrewMount.scad
// renders at 2338.367 mm3, but its fin has lost the connector's slot ridge: the same module rendered
// on its own keeps it (a 10 mm slab of the half connector is 315.526 mm3 standalone, 281.408 inside
// the mount), a BOSL2 tag leak between the plate's diff() and the connector's own. The reference is
// therefore composed from renders that carry the design intent: the plate alone (1911.634; the two
// holes and the corner arcs are faceted at $fn=25, which makes it about 2.2 mm3 heavy against exact
// geometry) plus the standalone half connector (473.023) less the 0.01 mm seat overlap (0.41).
// The spacing and rotation variants shift by what the assembled renders shift by.
const PLATE = 1911.634;
const HALF_CONNECTOR = 473.023;
const SEAT_OVERLAP = 0.41;
const MOUNT = PLATE + HALF_CONNECTOR - SEAT_OVERLAP;
const REFERENCE = {
  defaults: { volume: MOUNT, min: [-20, -10, 0], max: [20, 10, 17.763] },
  spacing30: { volume: MOUNT + (2868.367 - 2338.367), min: [-25, -10, 0], max: [25, 10, 17.763] },
  rotated: { volume: MOUNT + (2338.317 - 2338.367), min: [-20, -10, 0], max: [20, 10, 17.763] },
  finAlongY: { min: [-1.375, -8.175, 7], max: [1.375, 8.175, 17] },
  finAlongX: { min: [-8.175, -1.375, 7], max: [8.175, 1.375, 17] },
  finSlab: 315.526,
};

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const boxMatches = (body, ref, tol = 0.02) => body.min.every((v, i) => near(v, ref.min[i], tol)) && body.max.every((v, i) => near(v, ref.max[i], tol));

const expectMount = (ref) => (bodies) => {
  const results = [{ name: 'one solid body', ok: bodies.length === 1, detail: `${bodies.length} found` }];
  const body = bodies[0];
  if (!body) return results;
  results.push({ name: 'bounding box', ok: boxMatches(body, ref), detail: `${body.min.map((v) => v.toFixed(3))} to ${body.max.map((v) => v.toFixed(3))}` });
  const err = (body.volume - ref.volume) / ref.volume;
  results.push({ name: 'volume against OpenSCAD', ok: Math.abs(err) < 0.002, detail: `${body.volume.toFixed(3)} mm3 vs ${ref.volume} (${(err * 100).toFixed(3)}%)` });
  return results;
};

/** The material between z = 7 and z = 17: the fin alone, which tells its orientation. */
const FIN_SLAB = `function(context is Context, queries)
{
    const solids = qBodyType(qEverything(EntityType.BODY), BodyType.SOLID);
    fCuboid(context, makeId("slab"), { "corner1" : vector(-100, -100, 7) * millimeter, "corner2" : vector(100, 100, 17) * millimeter });
    opBoolean(context, makeId("fin"), {
                "tools" : qUnion([solids, qCreatedBy(makeId("slab"), EntityType.BODY)]),
                "operationType" : BooleanOperationType.INTERSECTION
            });
    var report = [];
    for (var body in evaluateQuery(context, qBodyType(qEverything(EntityType.BODY), BodyType.SOLID)))
    {
        const bounds = evBox3d(context, { "topology" : body });
        report = append(report, {
                    "volume" : evVolume(context, { "entities" : body }) / (millimeter * millimeter * millimeter),
                    "min" : [bounds.minCorner[0] / millimeter, bounds.minCorner[1] / millimeter, bounds.minCorner[2] / millimeter],
                    "max" : [bounds.maxCorner[0] / millimeter, bounds.maxCorner[1] / millimeter, bounds.maxCorner[2] / millimeter]
                });
    }
    return report;
}`;

const expectFin = (ref) => (bodies) => {
  const body = bodies[0];
  if (!body) return [{ name: 'fin present above the plate', ok: false, detail: 'no body in the slab' }];
  const err = (body.volume - REFERENCE.finSlab) / REFERENCE.finSlab;
  return [
    { name: 'fin orientation', ok: boxMatches(body, ref), detail: `${body.min.map((v) => v.toFixed(3))} to ${body.max.map((v) => v.toFixed(3))}` },
    { name: 'fin slab volume against the standalone connector', ok: Math.abs(err) < 0.002, detail: `${body.volume.toFixed(3)} mm3 vs ${REFERENCE.finSlab} (${(err * 100).toFixed(3)}%)` },
  ];
};

export const model = {
  name: 'Screw Mount',
  references: { hokConnector: 'HOK Connector' },
  configuration: [
    quantityInput('screwDistance', 'Screw distance apart', DEFAULTS.screwDistance, [8, 200]),
    quantityInput('screwDiameter', 'Screw diameter', DEFAULTS.screwDiameter, [2, 10]),
    quantityInput('screwHeadDiameter', 'Screw head diameter', DEFAULTS.screwHeadDiameter, [3, 16]),
    quantityInput('screwHeadInset', 'Screw head inset', DEFAULTS.screwHeadInset, [0.2, 5]),
    quantityInput('plateThickness', 'Plate thickness', DEFAULTS.plateThickness, [1.5, 10]),
    quantityInput('plateDepth', 'Plate depth', DEFAULTS.plateDepth, [10, 100]),
    booleanInput('rotateConnector', 'Rotate HOK connector', DEFAULTS.rotateConnector),
  ],
  steps: [
    { key: 'plateOutline', make: () => plateSketch(DEFAULTS).sketch.build() },
    { key: 'plate', make: (ids) => extrude({ name: 'Plate', regions: q.sketchRegions(ids.plateOutline), depth: '#plateThickness' }) },
    { key: 'plateTopEdges', make: (ids) => queryVariable({ name: 'plateTopEdges', description: 'The plate outline at the top face', query: `query=qCapEntity(makeId("${ids.plate}"), CapType.END, EntityType.EDGE);` }) },
    { key: 'plateChamfer', make: () => chamfer({ name: 'Top chamfer', edges: q.variable('plateTopEdges'), width: TOP_CHAMFER_EXPRESSION }) },
    { key: 'holeSection', make: () => holeSketch(DEFAULTS).sketch.build() },
    { key: 'hole', make: (ids) => revolve({ name: 'Countersunk hole', regions: q.sketchRegions(ids.holeSection), axis: q.constructionEdges(ids.holeSection), operation: 'REMOVE' }) },
    { key: 'holeMirror', make: (ids) => mirrorFeatures({ name: 'Second hole', featureIds: [ids.hole], plane: q.plane('Right') }) },
    { key: 'yAxis', make: () => axisSketch('Y axis', 'Top').sketch.build() },
    { key: 'zAxis', make: () => axisSketch('Z axis', 'Front').sketch.build() },
    {
      key: 'connector',
      make: (ids, refs) => derivePartStudio({
        name: 'Half HOK connector',
        reference: refs.hokConnector,
        // The body the source's "Connector body" extrude made. A derive re-resolves its part query with a
        // restricted evaluator: creation queries (qCreatedBy, qEverything, qBodyType, qSubtraction of
        // those) resolve; a geometric pick such as qFarthestAlong does not.
        partQuery: `query = qUnion([ qCreatedBy(makeId("${refs.hokConnector.features['Connector body']}"), EntityType.BODY) ]);`,
        configuration: [
          quantityParam('sideDepth', '15 mm'),
          quantityParam('preTabWidth', '15 mm'),
          quantityParam('totalThickness', '2.75 mm'),
          quantityParam('cutoutThickness', '3 mm'),
          booleanParam('half', true),
        ],
      }),
    },
    // The half connector arrives lying flat along +x from its cut face at x = 0. Stand it up: +x to +z is
    // a negative quarter turn about +y.
    { key: 'standUp', make: (ids) => rotateBodies({ name: 'Stand connector up', bodies: connectorBody(ids), axis: q.constructionEdges(ids.yAxis), angle: '90 deg', oppositeDirection: true }) },
    { key: 'seat', make: (ids) => translateBodies({ name: 'Seat on plate', bodies: connectorBody(ids), dz: `#plateThickness - ${OVERLAP} mm` }) },
    { key: 'spin', make: (ids) => suppressedByInput(rotateBodies({ name: 'Rotate connector', bodies: connectorBody(ids), axis: q.constructionEdges(ids.zAxis), angle: '90 deg' }), 'rotateConnector', false) },
    { key: 'join', make: () => booleanBodies({ name: 'Join fin to plate', operation: 'UNION', tools: q.allSolids() }) },
  ],
  partName: () => 'Screw Mount',
  checks: [
    { label: 'defaults', configuration: null, expect: expectMount(REFERENCE.defaults) },
    { label: 'fin along y', configuration: null, measure: FIN_SLAB, expect: expectFin(REFERENCE.finAlongY) },
    { label: 'screwDistance 30', configuration: { screwDistance: 30 }, expect: expectMount(REFERENCE.spacing30) },
    { label: 'rotated connector', configuration: { rotateConnector: true }, expect: expectMount(REFERENCE.rotated) },
    { label: 'fin along x when rotated', configuration: { rotateConnector: true }, measure: FIN_SLAB, expect: expectFin(REFERENCE.finAlongX) },
  ],
};
