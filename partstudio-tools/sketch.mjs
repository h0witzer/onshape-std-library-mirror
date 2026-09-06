// sketch.mjs — compile 2D outlines into fully constrained Onshape sketches.
//
// Deskware's OpenSCAD profiles are BOSL2 turtle paths, so the input here is a turtle program too:
// move / left / right / arcLeft / arcRight, each step carrying an Onshape expression alongside its
// nominal millimetre value. The output is a `BTMSketch-151` whose geometry sits at the nominal
// values and whose constraints carry the expressions, so a configuration change moves the sketch
// and every feature built on it.
//
// Constraint scheme, per closed loop:
//   * consecutive segments are joined with COINCIDENT constraints;
//   * an axis-aligned line gets HORIZONTAL or VERTICAL plus a LENGTH dimension;
//   * a diagonal line gets two DISTANCE dimensions between its endpoints (horizontal and vertical
//     projections), which fix both its length and its direction without an ANGLE constraint;
//   * an arc gets a RADIUS dimension and a TANGENT constraint to each neighbour it is tangent to;
//   * the loop's start point is placed from a construction point FIXed at the sketch origin, with
//     DISTANCE dimensions (or a plain alignment when an offset is zero).
// A loop whose last step returns exactly to its start carries two redundant equations (the
// closure is implied by the lengths and directions), so one length-type equation is dropped from
// each of the last two non-parallel lines. A loop closed by an implied straight segment
// (OpenSCAD's `polygon()` closing) has exactly two free numbers in that segment, so nothing is
// dropped and the closing segment carries no dimension of its own.

const MM = 0.001;
const DEG = Math.PI / 180;
const EPSILON_MM = 1e-6;

const mm = (v) => `${Number(v.toFixed(6))} mm`;
const dist = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
const normalizeAngle = (a) => ((a % 360) + 360) % 360;
const isAxisAligned = (heading) => normalizeAngle(heading) % 90 < 1e-7 || 90 - (normalizeAngle(heading) % 90) < 1e-7;
const isHorizontal = (heading) => normalizeAngle(heading) % 180 < 1e-7 || 180 - (normalizeAngle(heading) % 180) < 1e-7;

export const stringParam = (parameterId, value) => ({ btType: 'BTMParameterString-149', parameterId, value });
export const enumParam = (parameterId, enumName, value, namespace = '') => ({ btType: 'BTMParameterEnum-145', parameterId, enumName, value, namespace });
export const quantityParam = (parameterId, expression, isInteger = false) => ({ btType: 'BTMParameterQuantity-147', parameterId, expression, isInteger, value: 0, units: '' });
export const booleanParam = (parameterId, value) => ({ btType: 'BTMParameterBoolean-144', parameterId, value });
// A reference to a query variable has its own node type, carrying the variable's name alongside
// the call that reads it. That name is what the UI shows on the selection chip; sent as a plain
// query string the same selection resolves identically but reads as "Unknown of ...".
const QUERY_VARIABLE = /^query ?= ?getQueryVariable\(context, "([^"]+)"\);?$/;
export const fsQuery = (source) => {
  const named = QUERY_VARIABLE.exec(source);
  if (named) {
    return {
      btType: 'BTMIndividualParametricQuery-3477', queryVariableName: named[1],
      queryStatement: null, queryString: `query = getQueryVariable(context, "${named[1]}");`,
    };
  }
  return { btType: 'BTMIndividualQuery-138', queryStatement: null, queryString: source };
};
export const queryParam = (parameterId, ...sources) => ({ btType: 'BTMParameterQueryList-148', parameterId, queries: sources.map(fsQuery) });

/** A default plane's face, by name: 'Top', 'Front', 'Right'. */
export const planeQuery = (name) => `query=qCreatedBy(makeId("${name}"), EntityType.FACE);`;

const constraintNode = (constraintType, entityId, parameters, extra = {}) => ({
  btType: 'BTMSketchConstraint-2',
  constraintType,
  entityId,
  namespace: '',
  name: '',
  parameters,
  helpParameters: [],
  hasOffsetData1: false, offsetOrientation1: false, offsetDistance1: 0,
  hasOffsetData2: false, offsetOrientation2: false, offsetDistance2: 0,
  hasPierceParameter: false, pierceParameter: 0,
  ...extra,
});

/**
 * One sketch. `plane` is a default plane name or a full `query=...;` string.
 *
 *   const sketch = new SketchBuilder({ name: 'Profile', plane: 'Top' });
 *   sketch.loop('profile', { start: [0, 7.5], heading: 0, anchor: { y: '#preTabWidth/2' } })
 *       .move(5, '5 mm - (15 mm - #sideDepth)/2').left(45) ... .close();
 *   const feature = sketch.build();
 */
export class SketchBuilder {
  constructor({ name, plane = 'Top', featureId = null }) {
    this.name = name;
    this.planeSource = plane.startsWith('query=') ? plane : planeQuery(plane);
    this.featureId = featureId;
    this.entities = [];
    this.constraints = [];
    this.loops = [];
    this.constraintCount = 0;
    this.warnings = [];
    // Every loop is placed from this fixed construction point at the sketch origin.
    this.anchorId = 'anchor';
    this.entities.push({
      btType: 'BTMSketchPoint-158', entityId: this.anchorId, x: 0, y: 0,
      isConstruction: true, isUserPoint: true, namespace: '', name: '', parameters: [],
    });
    this.addConstraint('FIX', [stringParam('localFirst', this.anchorId)]);
  }

  addConstraint(constraintType, parameters, extra = {}) {
    this.constraintCount += 1;
    this.constraints.push(constraintNode(constraintType, `c${this.constraintCount}`, parameters, extra));
  }

  /**
   * A fixed construction line from `from` to `to` (millimetres), for use as a rotation axis or
   * mirror line by later features. It is pinned in place rather than dimensioned.
   */
  constructionLine(id, from, to, { throughPoint = null } = {}) {
    const d = [to[0] - from[0], to[1] - from[1]];
    const length = Math.hypot(d[0], d[1]);
    const heading = Math.atan2(d[1], d[0]) / DEG;
    this.entities.push({
      btType: 'BTMSketchCurveSegment-155', entityId: id,
      geometry: { btType: 'BTCurveGeometryLine-117', pntX: from[0] * MM, pntY: from[1] * MM, dirX: d[0] / length, dirY: d[1] / length },
      startParam: 0, endParam: length * MM,
      startPointId: `${id}.start`, endPointId: `${id}.end`, centerId: '',
      isConstruction: true, namespace: '', name: '', parameters: [],
    });
    if (!throughPoint) {
      this.addConstraint('FIX', [stringParam('localFirst', id)]);
      return this;
    }
    // An axis-aligned line that passes through a point of some loop (a revolve axis, say): its
    // direction is fixed, the point pins it across, and its start is placed along it from the anchor.
    if (!isAxisAligned(heading)) throw new Error(`constructionLine ${id}: a through-point line must be axis-aligned`);
    const horizontal = isHorizontal(heading);
    this.addConstraint(horizontal ? 'HORIZONTAL' : 'VERTICAL', [stringParam('localFirst', id)]);
    this.addConstraint('COINCIDENT', [stringParam('localFirst', throughPoint), stringParam('localSecond', id)]);
    this.addConstraint('LENGTH', [
      stringParam('localFirst', id),
      enumParam('direction', 'DimensionDirection', 'MINIMUM'),
      quantityParam('length', mm(length)),
      enumParam('alignment', 'DimensionAlignment', 'ALIGNED'),
      quantityParam('labelRatio', '0.5'),
      quantityParam('labelDistance', '0.002*m'),
    ]);
    const along = horizontal ? from[0] : from[1];
    if (Math.abs(along) < EPSILON_MM) {
      this.addConstraint(horizontal ? 'VERTICAL' : 'HORIZONTAL', [stringParam('localFirst', this.anchorId), stringParam('localSecond', `${id}.start`)]);
    } else {
      this.addConstraint('DISTANCE', [
        stringParam('localFirst', this.anchorId),
        stringParam('localSecond', `${id}.start`),
        enumParam('direction', 'DimensionDirection', horizontal ? 'HORIZONTAL' : 'VERTICAL'),
        quantityParam('length', mm(Math.abs(along))),
        quantityParam('labelRatio', '0.5'),
        quantityParam('labelDistance', '0.002*m'),
      ]);
    }
    return this;
  }

  /**
   * A fixed ORDINARY line from `from` to `to` (millimetres), bounding nothing.
   *
   * A sweep path has to be one of these: the standard sweep's path filter is `ConstructionObject.NO`,
   * so it refuses a construction line, and refuses it by erroring with nothing to say.
   */
  line(id, from, to) {
    const d = [to[0] - from[0], to[1] - from[1]];
    const length = Math.hypot(d[0], d[1]);
    this.entities.push({
      btType: 'BTMSketchCurveSegment-155', entityId: id,
      geometry: { btType: 'BTCurveGeometryLine-117', pntX: from[0] * MM, pntY: from[1] * MM, dirX: d[0] / length, dirY: d[1] / length },
      startParam: 0, endParam: length * MM,
      startPointId: `${id}.start`, endPointId: `${id}.end`, centerId: '',
      isConstruction: false, namespace: '', name: '', parameters: [],
    });
    this.addConstraint('FIX', [stringParam('localFirst', id)]);
    return this;
  }

  /** Start a closed loop. `start` is in millimetres, `heading` in degrees, `anchor` holds expressions. */
  loop(id, { start = [0, 0], heading = 0, anchor = {} } = {}) {
    const loop = new LoopBuilder(this, id, start, heading, anchor);
    this.loops.push(loop);
    return loop;
  }

  /**
   * An axis-aligned rectangle given by its CENTRE and size (millimetres), with expressions for
   * each: `exprs.cx` / `exprs.cy` are SIGNED expressions for the centre, `exprs.w` / `exprs.h` for
   * the size. The loop starts at the low corner, and the anchor distance is derived from the
   * corner's sign, so a mirrored pair (centres +c and -c) each land where their centre says.
   * Anchoring a mirrored loop with the other side's corner distance was how two pockets ended up
   * on one side of a riser.
   */
  rectangle(id, { center, size, exprs = {} }) {
    const [cx, cy] = center;
    const [w, h] = size;
    const cxExpr = exprs.cx ?? mm(cx);
    const cyExpr = exprs.cy ?? mm(cy);
    const wExpr = exprs.w ?? mm(w);
    const hExpr = exprs.h ?? mm(h);
    const start = [cx - w / 2, cy - h / 2];
    const distanceOf = (value, centreExpr, sizeExpr) => {
      if (Math.abs(value) < EPSILON_MM) return null; // on the axis: the loop compiler aligns it instead
      return value > 0 ? `(${centreExpr}) - (${sizeExpr})/2` : `(${sizeExpr})/2 - (${centreExpr})`;
    };
    return this.loop(id, { start, heading: 0, anchor: { x: distanceOf(start[0], cxExpr, wExpr), y: distanceOf(start[1], cyExpr, hExpr) } })
      .run([['move', w, wExpr], ['left', 90], ['move', h, hExpr], ['left', 90], ['move', w, wExpr], ['left', 90], ['move', h, hExpr]])
      .close();
  }

  /**
   * A rectangle with all four corners rounded, traced counter-clockwise from the bottom edge.
   * Same arguments as `rectangle` plus `radius` and `exprs.radius`.
   *
   * BOSL2 writes this as `rect(size, rounding=r)`, and `radius(r)` — an `offset(r)` of an
   * `offset(delta=-r)` — says it about any outline. An inset copy takes the radius reduced by the
   * inset, floored at a hairline, because OpenSCAD squares off a corner whose radius would go
   * negative rather than reporting anything.
   */
  roundedRectangle(id, { center = [0, 0], size, radius, exprs = {} }) {
    const [cx, cy] = center;
    const [w, h] = size;
    const cxExpr = exprs.cx ?? mm(cx);
    const cyExpr = exprs.cy ?? mm(cy);
    const wExpr = exprs.w ?? mm(w);
    const hExpr = exprs.h ?? mm(h);
    const rExpr = exprs.radius ?? mm(radius);
    const start = [cx - w / 2 + radius, cy - h / 2];
    // The corner the loop starts from is on a straight run, so its distance from the origin is the
    // centre less half the size plus the radius; signed the same way `rectangle` signs its corner.
    const distanceOf = (value, expr) => {
      if (Math.abs(value) < EPSILON_MM) return null;
      return value > 0 ? expr : `-(${expr})`;
    };
    const across = `(${wExpr}) - 2*(${rExpr})`;
    const along = `(${hExpr}) - 2*(${rExpr})`;
    return this.loop(id, {
      start,
      heading: 0,
      anchor: {
        x: distanceOf(start[0], `(${cxExpr}) - (${wExpr})/2 + (${rExpr})`),
        y: distanceOf(start[1], `(${cyExpr}) - (${hExpr})/2`),
      },
    }).run([
      ['move', w - 2 * radius, across], ['arcLeft', radius, 90, rExpr],
      ['move', h - 2 * radius, along], ['arcLeft', radius, 90, rExpr],
      ['move', w - 2 * radius, across], ['arcLeft', radius, 90, rExpr],
      ['move', h - 2 * radius, along], ['arcLeft', radius, 90, rExpr],
    ]).close();
  }

  /**
   * A full circle given by its CENTRE and radius (millimetres). `exprs.radius`, `exprs.cx` and
   * `exprs.cy` carry the Onshape expressions. A circle is the one closed shape a turtle loop
   * cannot hold: with no straight neighbour to be tangent to, a radius alone leaves the sweep
   * free, so it is emitted as a single entity with its own radius dimension instead.
   */
  circle(id, { center = [0, 0], radius, exprs = {} }) {
    const [cx, cy] = center;
    this.entities.push({
      btType: 'BTMSketchCurve-4', entityId: id,
      geometry: { btType: 'BTCurveGeometryCircle-115', radius: radius * MM, clockwise: false, xCenter: cx * MM, yCenter: cy * MM, xDir: 1, yDir: 0 },
      centerId: `${id}.center`,
      isConstruction: false, namespace: '', name: '', parameters: [],
    });
    this.addConstraint('RADIUS', [
      stringParam('localFirst', id),
      quantityParam('length', exprs.radius ?? mm(radius)),
      quantityParam('labelRatio', '1.3'),
      quantityParam('labelAngle', '0.6*rad'),
    ]);
    const place = (axis, value, expr) => {
      if (Math.abs(value) < EPSILON_MM && !expr) {
        this.addConstraint(axis === 'x' ? 'VERTICAL' : 'HORIZONTAL', [stringParam('localFirst', this.anchorId), stringParam('localSecond', `${id}.center`)]);
        return;
      }
      this.addConstraint('DISTANCE', [
        stringParam('localFirst', this.anchorId),
        stringParam('localSecond', `${id}.center`),
        enumParam('direction', 'DimensionDirection', axis === 'x' ? 'HORIZONTAL' : 'VERTICAL'),
        quantityParam('length', expr ?? mm(Math.abs(value))),
        quantityParam('labelRatio', '0.5'),
        quantityParam('labelDistance', '0.002*m'),
      ]);
    };
    place('x', cx, exprs.cx ?? null);
    place('y', cy, exprs.cy ?? null);
    return this;
  }

  /**
   * A closed polygon whose every VERTEX is placed from the sketch origin, rather than one whose
   * EDGES are dimensioned. `exprs` gives `{ x, y }` per vertex, in the same order as `points`.
   *
   * This exists for a shape that changes which edges are axis-aligned as its inputs move. A loop
   * compiles its constraints from the geometry it is built with — an edge that lies vertical there
   * gets a vertical constraint and one length, a diagonal gets a projection on each axis — and that
   * choice is frozen into the sketch. A tapered thread's tooth is upright only where the taper is
   * zero, which is exactly its default, so neither scheme can be dimensioned to cover both.
   * Placing the vertices instead leaves every edge free to take whatever angle its ends imply.
   * A coordinate that is zero and unnamed is aligned to the origin rather than dimensioned to it.
   */
  polygonByPoints(id, points, exprs = []) {
    const loop = this.loop(id, { start: points[0], heading: 0 });
    for (let i = 1; i < points.length; i += 1) loop.lineTo(points[i]);
    loop.lineTo(points[0]);
    return loop.closeByVertices(exprs);
  }

  /**
   * A closed polygon from millimetre points. `exprs` may name, per edge index, the expression
   * for that edge's length (axis-aligned edge) or its { dx, dy } projections (diagonal edge);
   * unnamed edges use their nominal values.
   */
  polygon(id, points, { anchor = {}, exprs = {} } = {}) {
    const loop = this.loop(id, { start: points[0], heading: 0, anchor });
    for (let i = 0; i < points.length; i += 1) {
      const a = points[i];
      const b = points[(i + 1) % points.length];
      if (i === points.length - 1 && dist(a, b) < EPSILON_MM) break;
      loop.lineTo(b, exprs[i]);
    }
    loop.close();
    return loop;
  }

  build() {
    for (const loop of this.loops) if (!loop.closed) throw new Error(`loop ${loop.id} was never closed`);
    const feature = {
      btType: 'BTMSketch-151',
      featureType: 'newSketch',
      name: this.name,
      namespace: '',
      suppressed: false,
      parameters: [
        { btType: 'BTMParameterQueryList-148', parameterId: 'sketchPlane', queries: [fsQuery(this.planeSource)] },
        booleanParam('disableImprinting', false),
      ],
      entities: this.entities,
      constraints: this.constraints,
    };
    if (this.featureId) feature.featureId = this.featureId;
    return feature;
  }
}

class LoopBuilder {
  constructor(sketch, id, start, heading, anchor) {
    this.sketch = sketch;
    this.id = id;
    this.start = start.slice();
    this.startHeading = heading;
    this.position = start.slice();
    this.heading = heading;
    this.anchor = anchor;
    this.segments = [];
    this.closed = false;
  }

  nextId() { return `${this.id}${this.segments.length}`; }

  /** Straight step of `length` mm along the current heading; `expr` is its Onshape length. */
  move(length, expr = null) {
    const to = [this.position[0] + length * Math.cos(this.heading * DEG), this.position[1] + length * Math.sin(this.heading * DEG)];
    this.segments.push({ kind: 'line', id: this.nextId(), from: this.position.slice(), to, heading: this.heading, length, expr: expr ?? mm(length) });
    this.position = to;
    return this;
  }

  /** Straight step to an absolute point (mm). `expr` is a length expression or { dx, dy } for a diagonal. */
  lineTo(to, expr = null) {
    const d = [to[0] - this.position[0], to[1] - this.position[1]];
    const length = Math.hypot(d[0], d[1]);
    const heading = Math.atan2(d[1], d[0]) / DEG;
    const seg = { kind: 'line', id: this.nextId(), from: this.position.slice(), to: to.slice(), heading, length, expr: null };
    if (typeof expr === 'string') seg.expr = expr;
    else if (expr && typeof expr === 'object') seg.projections = expr;
    else seg.expr = mm(length);
    this.segments.push(seg);
    this.position = to.slice();
    this.heading = heading;
    return this;
  }

  left(angle) { this.heading += angle; return this; }
  right(angle) { this.heading -= angle; return this; }

  arcLeft(radius, angle, expr = null) { return this.arc(radius, angle, +1, expr); }
  arcRight(radius, angle, expr = null) { return this.arc(radius, angle, -1, expr); }

  /** Tangent arc of `radius` mm sweeping `angle` degrees; `turn` +1 turns left, -1 turns right. */
  arc(radius, angle, turn, expr) {
    const h = this.heading * DEG;
    const p = this.position;
    const center = [p[0] - turn * radius * Math.sin(h), p[1] + turn * radius * Math.cos(h)];
    const sweep = turn * angle * DEG;
    const rel = [p[0] - center[0], p[1] - center[1]];
    const to = [center[0] + rel[0] * Math.cos(sweep) - rel[1] * Math.sin(sweep), center[1] + rel[0] * Math.sin(sweep) + rel[1] * Math.cos(sweep)];
    this.segments.push({
      kind: 'arc', id: this.nextId(), from: p.slice(), to, center, radius, turn, angle,
      headingIn: this.heading, headingOut: this.heading + turn * angle, expr: expr ?? mm(radius),
    });
    this.position = to;
    this.heading += turn * angle;
    return this;
  }

  /** Run a program of [op, ...args] steps, as produced by `mirrorProgram`. */
  run(program) {
    for (const [op, ...args] of program) this[op](...args);
    return this;
  }

  /** Close the loop, emitting entities and constraints into the sketch. */
  close() {
    if (this.closed) return this;
    const gap = dist(this.position, this.start);
    let explicit = true;
    if (gap > EPSILON_MM) {
      // OpenSCAD's polygon() closes with a straight segment; that segment carries no dimension.
      const d = [this.start[0] - this.position[0], this.start[1] - this.position[1]];
      this.segments.push({
        kind: 'line', id: this.nextId(), from: this.position.slice(), to: this.start.slice(),
        heading: Math.atan2(d[1], d[0]) / DEG, length: gap, expr: null, implied: true,
      });
      explicit = false;
    }
    this.emitEntities();
    this.emitConstraints(explicit);
    this.closed = true;
    return this;
  }

  /**
   * Close the loop with every VERTEX dimensioned from the sketch origin and no edge dimensioned at
   * all: four line segments joined end to end carry eight degrees of freedom, and two dimensions
   * per corner spend exactly those. See `SketchBuilder.polygonByPoints` for why a shape would want
   * this rather than dimensioned edges.
   */
  closeByVertices(exprs) {
    if (this.closed) return this;
    if (dist(this.position, this.start) > EPSILON_MM) throw new Error(`loop ${this.id}: a vertex-placed polygon has to return to its start`);
    this.emitEntities();
    const s = this.sketch;
    const segs = this.segments;
    for (let i = 0; i < segs.length; i += 1) {
      s.addConstraint('COINCIDENT', [
        stringParam('localFirst', this.exitPoint(segs[i])),
        stringParam('localSecond', this.entryPoint(segs[(i + 1) % segs.length])),
      ]);
    }
    segs.forEach((seg, i) => {
      const point = this.entryPoint(seg);
      const named = exprs[i] ?? {};
      for (const [axis, index, direction] of [['x', 0, 'HORIZONTAL'], ['y', 1, 'VERTICAL']]) {
        const value = seg.from[index];
        const expr = named[axis] ?? null;
        if (Math.abs(value) < EPSILON_MM && !expr) {
          s.addConstraint(axis === 'x' ? 'VERTICAL' : 'HORIZONTAL', [stringParam('localFirst', s.anchorId), stringParam('localSecond', point)]);
          continue;
        }
        s.addConstraint('DISTANCE', [
          stringParam('localFirst', s.anchorId),
          stringParam('localSecond', point),
          enumParam('direction', 'DimensionDirection', direction),
          quantityParam('length', expr ?? mm(Math.abs(value))),
          quantityParam('labelRatio', '0.5'),
          quantityParam('labelDistance', '0.002*m'),
        ]);
      }
    });
    this.closed = true;
    return this;
  }

  /**
   * Nominal geometry of the loop in millimetres: { area, perimeter, bbox: { minX, maxX, minY, maxY } }.
   * Arcs are sampled for the area and bounding box; the perimeter uses exact arc lengths. This is
   * what a model's expectations are computed from, so they follow the same turtle program as the
   * sketch itself.
   */
  stats() {
    const points = [];
    let perimeter = 0;
    for (const seg of this.segments) {
      points.push(seg.from);
      if (seg.kind === 'line') { perimeter += seg.length; continue; }
      const sweep = seg.turn * seg.angle * DEG;
      perimeter += seg.radius * seg.angle * DEG;
      const rel = [seg.from[0] - seg.center[0], seg.from[1] - seg.center[1]];
      for (let k = 1; k < 32; k += 1) {
        const t = sweep * k / 32;
        points.push([seg.center[0] + rel[0] * Math.cos(t) - rel[1] * Math.sin(t), seg.center[1] + rel[0] * Math.sin(t) + rel[1] * Math.cos(t)]);
      }
    }
    let twiceArea = 0;
    for (let i = 0; i < points.length; i += 1) {
      const a = points[i];
      const b = points[(i + 1) % points.length];
      twiceArea += a[0] * b[1] - b[0] * a[1];
    }
    const xs = points.map((p) => p[0]);
    const ys = points.map((p) => p[1]);
    return {
      area: Math.abs(twiceArea) / 2,
      perimeter,
      bbox: { minX: Math.min(...xs), maxX: Math.max(...xs), minY: Math.min(...ys), maxY: Math.max(...ys) },
    };
  }

  entryPoint(seg) { return seg.kind === 'arc' && seg.turn < 0 ? `${seg.id}.end` : `${seg.id}.start`; }
  exitPoint(seg) { return seg.kind === 'arc' && seg.turn < 0 ? `${seg.id}.start` : `${seg.id}.end`; }

  emitEntities() {
    for (const seg of this.segments) {
      if (seg.kind === 'line') {
        const dir = [Math.cos(seg.heading * DEG), Math.sin(seg.heading * DEG)];
        this.sketch.entities.push({
          btType: 'BTMSketchCurveSegment-155', entityId: seg.id,
          geometry: { btType: 'BTCurveGeometryLine-117', pntX: seg.from[0] * MM, pntY: seg.from[1] * MM, dirX: dir[0], dirY: dir[1] },
          startParam: 0, endParam: seg.length * MM,
          startPointId: `${seg.id}.start`, endPointId: `${seg.id}.end`, centerId: '',
          isConstruction: false, namespace: '', name: '', parameters: [],
        });
      } else {
        // Onshape arcs are parameterised counter-clockwise from the +x direction. A right turn is
        // travelled clockwise, so its counter-clockwise start is the turtle's exit point; the
        // entryPoint / exitPoint helpers hand the right ids to the constraints.
        const angleOf = (pt) => Math.atan2(pt[1] - seg.center[1], pt[0] - seg.center[0]);
        const ccwFirst = seg.turn > 0 ? seg.from : seg.to;
        const ccwSecond = seg.turn > 0 ? seg.to : seg.from;
        let a0 = angleOf(ccwFirst);
        let a1 = angleOf(ccwSecond);
        while (a1 <= a0) a1 += 2 * Math.PI;
        this.sketch.entities.push({
          btType: 'BTMSketchCurveSegment-155', entityId: seg.id,
          geometry: { btType: 'BTCurveGeometryCircle-115', radius: seg.radius * MM, clockwise: false, xCenter: seg.center[0] * MM, yCenter: seg.center[1] * MM, xDir: 1, yDir: 0 },
          startParam: a0, endParam: a1,
          startPointId: `${seg.id}.start`, endPointId: `${seg.id}.end`, centerId: `${seg.id}.center`,
          isConstruction: false, namespace: '', name: '', parameters: [],
        });
      }
    }
  }

  emitConstraints(explicit) {
    const s = this.sketch;
    const segs = this.segments;
    const n = segs.length;

    // Chain.
    for (let i = 0; i < n; i += 1) {
      const a = segs[i];
      const b = segs[(i + 1) % n];
      s.addConstraint('COINCIDENT', [stringParam('localFirst', this.exitPoint(a)), stringParam('localSecond', this.entryPoint(b))]);
    }

    // Which equation to drop from which segment, for an explicit closure. A closed loop's closure
    // implies exactly two equations, ONE IN X AND ONE IN Y, so one of each has to go: drop two of
    // the same axis and that axis is left a constraint short while the other carries a redundant
    // one, which Onshape reports as a warning rather than an error. An axis-aligned line can only
    // give up its own axis; a diagonal carries one equation per axis and can give up either.
    const dropEquation = new Map();
    if (explicit) {
      const chosen = [];
      for (let i = n - 1; i >= 0 && chosen.length < 2; i -= 1) {
        const seg = segs[i];
        if (seg.kind !== 'line') continue;
        if (chosen.length === 1 && isHorizontal(seg.heading) === isHorizontal(chosen[0].heading) && isAxisAligned(seg.heading) && isAxisAligned(chosen[0].heading)) continue;
        if (chosen.length === 1 && Math.abs(normalizeAngle(seg.heading - chosen[0].heading) % 180) < 1e-7) continue;
        chosen.push(seg);
      }
      if (chosen.length < 2) s.warnings.push(`${this.id}: could not find two non-parallel lines to absorb the closure; the sketch may be over-defined`);
      const axisOf = (seg) => (isAxisAligned(seg.heading) ? (isHorizontal(seg.heading) ? 'x' : 'y') : null);
      const other = (axis) => (axis === 'x' ? 'VERTICAL' : 'HORIZONTAL');
      const [first, second] = chosen;
      if (first && second) {
        const firstAxis = axisOf(first);
        const secondAxis = axisOf(second);
        if (firstAxis && secondAxis) { dropEquation.set(first.id, 'LENGTH'); dropEquation.set(second.id, 'LENGTH'); }
        else if (firstAxis) { dropEquation.set(first.id, 'LENGTH'); dropEquation.set(second.id, other(firstAxis)); }
        else if (secondAxis) { dropEquation.set(second.id, 'LENGTH'); dropEquation.set(first.id, other(secondAxis)); }
        else { dropEquation.set(first.id, 'HORIZONTAL'); dropEquation.set(second.id, 'VERTICAL'); }
      } else if (first) {
        dropEquation.set(first.id, axisOf(first) ? 'LENGTH' : 'HORIZONTAL');
      }
    }

    // Segments.
    for (let i = 0; i < n; i += 1) {
      const seg = segs[i];
      const prev = segs[(i + n - 1) % n];
      const next = segs[(i + 1) % n];
      if (seg.kind === 'line') {
        if (seg.implied) {
          // Direction fixed by an adjacent tangent arc, or by its endpoints; dimensioned by nothing.
          const tangentToPrev = prev.kind === 'arc' && Math.abs(normalizeAngle(prev.headingOut - seg.heading)) < 1e-6;
          const tangentToNext = next.kind === 'arc' && Math.abs(normalizeAngle(next.headingIn - seg.heading)) < 1e-6;
          if (!tangentToPrev && !tangentToNext && (prev.kind === 'arc' || next.kind === 'arc')) {
            if (isAxisAligned(seg.heading)) s.addConstraint(isHorizontal(seg.heading) ? 'HORIZONTAL' : 'VERTICAL', [stringParam('localFirst', seg.id)]);
            else s.warnings.push(`${this.id}: implied closing segment ${seg.id} is diagonal next to an arc; one degree of freedom is left open`);
          }
          continue;
        }
        if (isAxisAligned(seg.heading)) {
          s.addConstraint(isHorizontal(seg.heading) ? 'HORIZONTAL' : 'VERTICAL', [stringParam('localFirst', seg.id)]);
          if (dropEquation.get(seg.id) !== 'LENGTH') {
            s.addConstraint('LENGTH', [
              stringParam('localFirst', seg.id),
              enumParam('direction', 'DimensionDirection', 'MINIMUM'),
              quantityParam('length', seg.expr),
              enumParam('alignment', 'DimensionAlignment', 'ALIGNED'),
              quantityParam('labelRatio', '0.5'),
              quantityParam('labelDistance', '0.002*m'),
            ]);
          }
        } else {
          const acute = Math.min(normalizeAngle(seg.heading) % 180, 180 - (normalizeAngle(seg.heading) % 180));
          const dx = seg.projections?.dx ?? `(${seg.expr})*cos(${Number(acute.toFixed(6))} deg)`;
          const dy = seg.projections?.dy ?? `(${seg.expr})*sin(${Number(acute.toFixed(6))} deg)`;
          const dropped = dropEquation.get(seg.id);
          const pair = [['HORIZONTAL', dx], ['VERTICAL', dy]].filter(([direction]) => direction !== dropped);
          for (const [direction, expr] of pair) {
            s.addConstraint('DISTANCE', [
              stringParam('localFirst', `${seg.id}.start`),
              stringParam('localSecond', `${seg.id}.end`),
              enumParam('direction', 'DimensionDirection', direction),
              quantityParam('length', expr),
              quantityParam('labelRatio', '0.5'),
              quantityParam('labelDistance', '0.002*m'),
            ]);
          }
        }
      } else {
        s.addConstraint('RADIUS', [
          stringParam('localFirst', seg.id),
          quantityParam('length', seg.expr),
          quantityParam('labelRatio', '1.3'),
          quantityParam('labelAngle', '0.6*rad'),
        ]);
        const headingBefore = prev.kind === 'arc' ? prev.headingOut : prev.heading;
        const headingAfter = next.kind === 'arc' ? next.headingIn : next.heading;
        if (Math.abs(normalizeAngle(headingBefore - seg.headingIn)) < 1e-6) {
          s.addConstraint('TANGENT', [stringParam('localFirst', seg.id), stringParam('localSecond', prev.id)]);
        }
        if (Math.abs(normalizeAngle(headingAfter - seg.headingOut)) < 1e-6) {
          s.addConstraint('TANGENT', [stringParam('localFirst', seg.id), stringParam('localSecond', next.id)]);
        }
      }
    }

    // Anchor the loop's start point from the fixed origin point.
    const startPoint = this.entryPoint(segs[0]);
    const place = (axis, value, expr) => {
      const direction = axis === 'x' ? 'HORIZONTAL' : 'VERTICAL';
      if (Math.abs(value) < EPSILON_MM && !expr) {
        // Zero offset along this axis: the two points line up vertically (same x) or horizontally (same y).
        s.addConstraint(axis === 'x' ? 'VERTICAL' : 'HORIZONTAL', [stringParam('localFirst', s.anchorId), stringParam('localSecond', startPoint)]);
        return;
      }
      s.addConstraint('DISTANCE', [
        stringParam('localFirst', s.anchorId),
        stringParam('localSecond', startPoint),
        enumParam('direction', 'DimensionDirection', direction),
        quantityParam('length', expr ?? mm(Math.abs(value))),
        quantityParam('labelRatio', '0.5'),
        quantityParam('labelDistance', '0.002*m'),
      ]);
    };
    place('x', this.start[0], this.anchor.x ?? null);
    place('y', this.start[1], this.anchor.y ?? null);
  }
}

/**
 * Mirror a turtle program: swapping left and right turns mirrors the traced shape, once the
 * caller mirrors the loop's start point and heading as well (x-mirror: heading -> 180 - heading;
 * y-mirror: heading -> -heading).
 */
export function mirrorProgram(program) {
  const swap = { left: 'right', right: 'left', arcLeft: 'arcRight', arcRight: 'arcLeft' };
  return program.map(([op, ...args]) => [swap[op] ?? op, ...args]);
}
