// dovetail.mjs — Deskware's female dovetail keyway, shared by the parts that carry one.
//
// BOSL2 builds it from a width, a height, a 1:4 slope and a 0.6 chamfer, but its chamfer
// construction does not reduce to those numbers, so both sections below are read off cross sections
// of the render. Every number in them is a Deskware constant, so the shape never varies with a
// configuration input; only where it sits does.
//
// The keyway tapers 3 degrees along its slide, and the taper shifts the section ACROSS the keyway
// only — its depth into the block is the same at both ends. A drafted extrude cannot do that, since
// a draft tilts every side face including the deep wall, so the two sections are lofted instead.
// See the mapping rules in docs/specs/DESKWARE_PORT_SPEC.md.
import { SketchBuilder } from '../../sketch.mjs';

/** `v` runs across the keyway, `u` inward from the face it opens on. */
export const KEYWAY_FLOOR_SECTION = [
  [3.5107, 0], [2.9341, 0.7385], [4.9995, 9], [-4.9995, 9], [-2.9341, 0.7385], [-3.5107, 0],
];
export const KEYWAY_MOUTH_SECTION = [
  [3.6768, 0], [3.1002, 0.7385], [5.1656, 9], [-5.1656, 9], [-3.1002, 0.7385], [-3.6768, 0],
];
export const DOVETAIL_SLIDE = 3.15;
export const DOVETAIL_SPACING = 40;

/**
 * One keyway section as a sketch, opening on a face perpendicular to x.
 *
 *   `faceAt`     the x of the face it opens on, nominal and as an expression
 *   `inward`     +1 when the keyway runs toward +x from that face, -1 toward -x
 *   `centre`     the keyway's centre across, nominal and as an expression
 */
export function keywaySketch({ name, plane, section, faceAt, inward, centre }) {
  const sketch = new SketchBuilder({ name, plane });
  const points = section.map(([v, u]) => [faceAt.value + inward * u, centre.value + v]);
  const [firstV] = section[0];
  // Anchored from the face and from the keyway's own centre, both signed, so a mirrored pair each
  // land where their own numbers say rather than where the first one did.
  const distance = (value, expr) => (value >= 0 ? expr : `-(${expr})`);
  sketch.polygon('keyway', points, {
    anchor: {
      x: Math.abs(faceAt.value) < 1e-6 ? null : distance(faceAt.value, faceAt.expression),
      y: distance(centre.value + firstV, `(${centre.expression}) + ${firstV} mm`),
    },
  });
  return sketch;
}
