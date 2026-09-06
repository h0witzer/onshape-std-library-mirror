// hokConnector.mjs — the Deskware HOK connector as a configurable Part Studio.
//
// Source: QuackWorks `Deskware/HOK Connector.scad` (module HOKConnector) for the connector, and
// `Deskware/Deskware_Main.scad` (module HOKConnectorDeleteTool) for the cutout tool that every
// other Deskware part subtracts to receive a connector. The two live in one studio as two bodies,
// both centred on the origin, so a derive can take the cutout as a tool and the connector as the
// mating part from one place.
//
// Configuration inputs mirror the SCAD parameters: Side_1_Depth, Pre_Tab_Width, Total_Thickness,
// Half, plus HOK_Connector_Thickness for the cutout tool. The port plan and the parity ledger are
// in docs/specs/DESKWARE_PORT_SPEC.md.
import { SketchBuilder, mirrorProgram } from '../../sketch.mjs';
import { extrude, chamfer, booleanBodies, queryVariable, suppressedByInput, q } from '../../features.mjs';
import { quantityInput, booleanInput } from '../../lib.mjs';

const DEFAULTS = { sideDepth: 15, preTabWidth: 15, totalThickness: 2.75, cutoutThickness: 3, half: false };
const CHAMFER_MM = 0.5;

/**
 * Half of the connector outline as a turtle program, straight from HOKOutsideProfileHalf_Turtle.
 * The full outline is this program run twice: the second pass starts where the first ends, heading
 * the opposite way, so the loop closes with 180-degree rotational symmetry. `sideDepth` shortens the
 * flats that lead to the tabs; `preTabWidth` sets the middle span.
 */
function outlineHalf(sideDepth, preTabWidth) {
  const lead = ['move', 5 - (15 - sideDepth) / 2, '5 mm - (15 mm - #sideDepth)/2'];
  const shoulder = ['move', 3.156 - (15 - sideDepth) / 2, '3.156 mm - (15 mm - #sideDepth)/2'];
  return [
    lead,
    ['left', 45], ['move', 0.54], ['arcRight', 1, 45], ['move', 1.86], ['arcRight', 1, 45], ['move', 0.54], ['left', 45],
    shoulder,
    ['arcRight', 2, 45], ['move', 1.172], ['arcRight', 2, 45],
    ['move', preTabWidth - 5.657, '#preTabWidth - 5.657 mm'],
    ['arcRight', 2, 45], ['move', 1.172], ['arcRight', 2, 45],
    shoulder,
    ['left', 45], ['move', 0.54], ['arcRight', 1, 45], ['move', 1.8], ['arcRight', 1, 45], ['move', 0.54], ['left', 45],
    lead,
  ];
}

/** The connector outline sketch on the Top plane; the turtle starts at the middle of the +y flat. */
function outlineSketch({ sideDepth, preTabWidth }) {
  const sketch = new SketchBuilder({ name: 'Connector outline', plane: 'Top', featureId: 'hokOutline' });
  const half = outlineHalf(sideDepth, preTabWidth);
  const loop = sketch.loop('outline', { start: [0, preTabWidth / 2], heading: 0, anchor: { y: '#preTabWidth/2' } });
  loop.run(half).run(half).close();
  return { sketch, loop };
}

/**
 * One spring slot as a turtle program (HOKInsideCutoutProfile). OpenSCAD closes the polygon with
 * a straight segment back to the start, which the sketch compiler reproduces as an implied line.
 */
function slotProgram(sideDepth) {
  return [
    ['move', sideDepth - 1.5, '#sideDepth - 1.5 mm'],
    ['right', 135],
    ['move', 3.474],
    ['arcRight', 1, 45],
    ['move', 9.336 - (15 - sideDepth), '9.336 mm - (15 mm - #sideDepth)'],
    ['arcRight', 1, 90],
  ];
}

/**
 * The four slots: the SCAD places one at (0.95, -(preTabWidth - 7)/2), then mirrors it across
 * y = 0 and x = 0. Mirroring a turtle program swaps its turns; the start point and heading are
 * mirrored here.
 */
function slotSketch({ sideDepth, preTabWidth }) {
  const sketch = new SketchBuilder({ name: 'Spring slots', plane: 'Top', featureId: 'hokSlots' });
  const program = slotProgram(sideDepth);
  const mirrored = mirrorProgram(program);
  const x = 1 - 0.05;
  const y = (preTabWidth - 7) / 2;
  const anchor = { x: '0.95 mm', y: '(#preTabWidth - 7 mm)/2' };
  const loops = [
    sketch.loop('slotA', { start: [x, -y], heading: 0, anchor }).run(program).close(),
    sketch.loop('slotB', { start: [x, y], heading: 0, anchor }).run(mirrored).close(),
    sketch.loop('slotC', { start: [-x, -y], heading: 180, anchor }).run(mirrored).close(),
    sketch.loop('slotD', { start: [-x, y], heading: 180, anchor }).run(program).close(),
  ];
  return { sketch, loops };
}

/**
 * The ridge block the SCAD unions back after the slots ("cutout inside chamfer"): a rectangle
 * 2*sideDepth - 1.05 by preTabWidth - 5, centred 0.05 mm to +x, whose +y and -y faces get 1 mm
 * chamfers so each slot keeps a chamfered inner wall.
 */
function ridgeSketch({ sideDepth, preTabWidth }) {
  const sketch = new SketchBuilder({ name: 'Slot ridge', plane: 'Top', featureId: 'hokRidge' });
  const length = 2 * sideDepth - 1.05;
  const width = preTabWidth - 5;
  const loop = sketch.loop('ridge', {
    start: [0.05 - length / 2, -width / 2],
    heading: 0,
    anchor: { x: '(2*#sideDepth - 1.05 mm)/2 - 0.05 mm', y: '(#preTabWidth - 5 mm)/2' },
  });
  loop.run([
    ['move', length, '2*#sideDepth - 1.05 mm'], ['left', 90],
    ['move', width, '#preTabWidth - 5 mm'], ['left', 90],
    ['move', length, '2*#sideDepth - 1.05 mm'], ['left', 90],
    ['move', width, '#preTabWidth - 5 mm'],
  ]).close();
  return { sketch, loop };
}

/**
 * The half option (right_half in the SCAD): a rectangle covering everything at x < 0, removed
 * from the connector. A subtraction rather than a split keeps the connector body's identity, which
 * a derive in another studio resolves by; a split hands the surviving side a new identity.
 */
function halfCutSketch({ sideDepth, preTabWidth }) {
  const sketch = new SketchBuilder({ name: 'Half cut', plane: 'Top', featureId: 'hokHalfCut' });
  const reach = sideDepth + 2;
  const span = preTabWidth + 4;
  const loop = sketch.loop('halfCut', {
    start: [-reach, -span / 2],
    heading: 0,
    anchor: { x: '#sideDepth + 2 mm', y: '#preTabWidth/2 + 2 mm' },
  });
  loop.run([
    ['move', reach, '#sideDepth + 2 mm'], ['left', 90],
    ['move', span, '#preTabWidth + 4 mm'], ['left', 90],
    ['move', reach, '#sideDepth + 2 mm'], ['left', 90],
    ['move', span, '#preTabWidth + 4 mm'],
  ]).close();
  return { sketch, loop };
}

/**
 * The cutout tool outline (connector_path_full mirrored about x), on the Front plane so the tool
 * stands 15.2 mm tall in z and is extruded through its thickness along y, as the SCAD's
 * `xrot(90)` places it. Centred in z; the SCAD's numbers are fixed, so they stay literal here.
 */
const CUTOUT_HALF = [[-7.9, 0], [-7.9, 4.875], [-8.9, 5.862], [-8.9, 8.084], [-7.9, 9.097], [-7.9, 13.083], [-5.783, 15.2]];
function cutoutSketch() {
  const sketch = new SketchBuilder({ name: 'Cutout tool outline', plane: 'Front', featureId: 'hokCutoutOutline' });
  const points = [...CUTOUT_HALF, ...CUTOUT_HALF.slice().reverse().map(([x, y]) => [-x, y])].map(([x, y]) => [x, y - 15.2 / 2]);
  const loop = sketch.polygon('cutout', points, {
    anchor: { x: '7.9 mm', y: '7.6 mm' },
    exprs: {
      1: { dx: '1 mm', dy: '0.987 mm' },
      3: { dx: '1 mm', dy: '1.013 mm' },
      5: { dx: '2.117 mm', dy: '2.117 mm' },
      7: { dx: '2.117 mm', dy: '2.117 mm' },
      9: { dx: '1 mm', dy: '1.013 mm' },
      11: { dx: '1 mm', dy: '0.987 mm' },
    },
  });
  return { sketch, loop };
}

/**
 * Reference numbers for a configuration, from the same turtle programs the sketches use.
 * The connector volume is an estimate: outline area times thickness, less the cap chamfers
 * (perimeter times half the chamfer squared, per cap), less the four through slots, plus the
 * ridge material that lands inside each slot. Exact figures come from OpenSCAD once it is
 * installed; until then the volume tolerance is wide and the bounding boxes are the hard checks.
 */
export function reference(values) {
  const v = { ...DEFAULTS, ...values };
  const outline = outlineSketch(v).loop.stats();
  const slot = slotSketch(v).loops[0].stats();
  const cutout = cutoutSketch().loop.stats();
  const chamferCaps = 2 * outline.perimeter * (CHAMFER_MM * CHAMFER_MM / 2);
  // Ridge inside one slot: a 1 mm band whose thickness tapers from full to full - 2 mm over the
  // band, along a slot length that tapers by 1 mm over the same band.
  const slotLength = v.sideDepth - 1.5;
  const ridgeInSlot = slotLength * (v.totalThickness - 1) - (v.totalThickness / 2) + (2 / 3);
  const connectorVolume = outline.area * v.totalThickness - chamferCaps - 4 * slot.area * v.totalThickness + 4 * ridgeInSlot;
  // The base edge (15.8 mm on each cap) is not chamfered.
  const cutoutVolume = cutout.area * v.cutoutThickness - 2 * (cutout.perimeter - 15.8) * (CHAMFER_MM * CHAMFER_MM / 2);
  return {
    connector: {
      volume: v.half ? connectorVolume / 2 : connectorVolume,
      min: [v.half ? 0 : outline.bbox.minX, outline.bbox.minY, -v.totalThickness / 2],
      max: [outline.bbox.maxX, outline.bbox.maxY, v.totalThickness / 2],
    },
    cutout: {
      volume: cutoutVolume,
      min: [cutout.bbox.minX, -v.cutoutThickness / 2, cutout.bbox.minY],
      max: [cutout.bbox.maxX, v.cutoutThickness / 2, cutout.bbox.maxY],
    },
  };
}

const near = (a, b, tol) => Math.abs(a - b) <= tol;
const boxMatches = (body, ref, tol = 0.02) => body.min.every((v, i) => near(v, ref.min[i], tol)) && body.max.every((v, i) => near(v, ref.max[i], tol));

function expectBodies(values) {
  return (bodies) => {
    const ref = reference(values);
    const results = [{ name: 'two solid bodies', ok: bodies.length === 2, detail: `${bodies.length} found` }];
    for (const [name, want] of Object.entries(ref)) {
      const body = bodies.find((b) => boxMatches(b, want));
      if (!body) {
        results.push({ name: `${name} bounding box`, ok: false, detail: `no body spans ${want.min.map((v) => v.toFixed(3))} to ${want.max.map((v) => v.toFixed(3))}` });
        continue;
      }
      results.push({ name: `${name} bounding box`, ok: true, detail: `matches within 0.02 mm` });
      const err = (body.volume - want.volume) / want.volume;
      results.push({ name: `${name} volume`, ok: Math.abs(err) < 0.06, detail: `${body.volume.toFixed(2)} mm3 vs estimate ${want.volume.toFixed(2)} (${(err * 100).toFixed(1)}%)` });
    }
    return results;
  };
}

export const model = {
  name: 'HOK Connector',
  configuration: [
    quantityInput('sideDepth', 'Side depth', DEFAULTS.sideDepth, [6, 60]),
    quantityInput('preTabWidth', 'Pre-tab width', DEFAULTS.preTabWidth, [8, 60]),
    quantityInput('totalThickness', 'Total thickness', DEFAULTS.totalThickness, [1.5, 10]),
    quantityInput('cutoutThickness', 'Cutout tool thickness', DEFAULTS.cutoutThickness, [1.5, 10]),
    booleanInput('half', 'Half connector', DEFAULTS.half),
  ],
  steps: [
    { key: 'outline', make: () => outlineSketch(DEFAULTS).sketch.build() },
    { key: 'body', make: (ids) => extrude({ name: 'Connector body', featureId: 'hokBody', regions: q.sketchRegions(ids.outline), depth: '#totalThickness', symmetric: true }) },
    { key: 'bodyEdges', make: (ids) => queryVariable({ name: 'connectorFaceEdges', featureId: 'hokBodyEdges', description: 'The connector outline on both faces', query: q.capEdges(ids.body) }) },
    { key: 'bodyChamfer', make: () => chamfer({ name: 'Edge chamfer', featureId: 'hokBodyChamfer', edges: q.variable('connectorFaceEdges'), width: `${CHAMFER_MM} mm` }) },
    { key: 'slots', make: () => slotSketch(DEFAULTS).sketch.build() },
    { key: 'slotCut', make: (ids) => extrude({ name: 'Spring slots cut', featureId: 'hokSlotCut', regions: q.sketchRegions(ids.slots), operation: 'REMOVE', depth: '#totalThickness + 2 mm', symmetric: true }) },
    { key: 'ridge', make: () => ridgeSketch(DEFAULTS).sketch.build() },
    { key: 'ridgeBody', make: (ids) => extrude({ name: 'Slot ridge body', featureId: 'hokRidgeBody', regions: q.sketchRegions(ids.ridge), depth: '#totalThickness', symmetric: true }) },
    { key: 'ridgeEdges', make: (ids) => queryVariable({ name: 'ridgeEdges', featureId: 'hokRidgeEdges', description: 'The ridge edges that run across the slot', query: q.edgesNotParallelTo(ids.ridgeBody, [0, 1, 0]) }) },
    { key: 'ridgeChamfer', make: () => chamfer({ name: 'Slot ridge chamfer', featureId: 'hokRidgeChamfer', edges: q.variable('ridgeEdges'), width: '1 mm' }) },
    { key: 'ridgeUnion', make: (ids) => booleanBodies({ name: 'Join ridge', featureId: 'hokRidgeUnion', operation: 'UNION', tools: q.bodiesOfAll([ids.body, ids.ridgeBody]) }) },
    { key: 'halfCut', make: () => halfCutSketch(DEFAULTS).sketch.build() },
    { key: 'halfRemove', make: (ids) => suppressedByInput(extrude({ name: 'Half remove', featureId: 'hokHalfRemove', regions: q.sketchRegions(ids.halfCut), operation: 'REMOVE', depth: '#totalThickness + 2 mm', symmetric: true }), 'half', false) },
    { key: 'cutoutOutline', make: () => cutoutSketch().sketch.build() },
    { key: 'cutoutBody', make: (ids) => extrude({ name: 'Cutout tool body', featureId: 'hokCutoutBody', regions: q.sketchRegions(ids.cutoutOutline), depth: '#cutoutThickness', symmetric: true }) },
    // Every cap edge except the two at the tool's base (z = -7.6): the SCAD's hand-mapped "chamfered"
    // profile keeps its base points at y = 0, so the mouth of the cutout stays sharp. With the base
    // excluded the tool measures 715.161 mm3, the SCAD render's figure exactly.
    { key: 'cutoutEdges', make: (ids) => queryVariable({ name: 'cutoutFaceEdges', featureId: 'hokCutoutEdges', description: 'The cutout tool outline on both faces, less its base', query: `query=qSubtraction(qCapEntity(makeId("${ids.cutoutBody}"), CapType.EITHER, EntityType.EDGE), qCoincidesWithPlane(qCreatedBy(makeId("${ids.cutoutBody}"), EntityType.EDGE), plane(vector(0, 0, -7.6) * millimeter, vector(0, 0, 1))));` }) },
    { key: 'cutoutChamfer', make: () => chamfer({ name: 'Cutout tool chamfer', featureId: 'hokCutoutChamfer', edges: q.variable('cutoutFaceEdges'), width: `${CHAMFER_MM} mm` }) },
  ],
  // The cutout tool is the tall one: it stands 15.2 mm in z, the connector lies flat.
  partName: (bbox) => (bbox.max[2] - bbox.min[2] > 10 ? 'HOK Connector Cutout' : 'HOK Connector'),
  // Two renders per check, one per body: `HOK Connector.scad` draws the connector at its top level,
  // and the cutout tool comes from Deskware_Main.scad. Both sit on the origin, so a single render
  // would union them and lose the tool's faces inside the connector.
  checks: [
    { label: 'defaults', configuration: null, expect: expectBodies({}), scad: scad({}) },
    { label: 'sideDepth 20', configuration: { sideDepth: 20 }, expect: expectBodies({ sideDepth: 20 }), scad: scad({ Side_1_Depth: 20 }) },
    { label: 'preTabWidth 20, totalThickness 3.5', configuration: { preTabWidth: 20, totalThickness: 3.5 }, expect: expectBodies({ preTabWidth: 20, totalThickness: 3.5 }), scad: scad({ Pre_Tab_Width: 20, Total_Thickness: 3.5 }) },
    // The SCAD re-centres its half connector by side1depth/2; the render is shifted back before matching.
    { label: 'half', configuration: { half: true }, expect: expectBodies({ half: true }), scad: scad({ Half: true }, [DEFAULTS.sideDepth / 2, 0, 0]) },
  ],
};

/** The OpenSCAD renders of the connector (with customizer overrides) and of the cutout tool. */
function scad(assignments, translate = [0, 0, 0]) {
  return [
    { include: 'Deskware/HOK Connector.scad', assignments, call: '', translate },
    { include: 'Deskware/Deskware_Main.scad', assignments: { Show_Plate: 99, MakerWorld_Render_Mode: true }, call: 'HOKConnectorDeleteTool();' },
  ];
}
