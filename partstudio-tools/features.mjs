// features.mjs — JSON builders for the standard Onshape features a Deskware part is made of.
//
// Every builder returns a `BTMFeature-134` ready for `addFeature`. Only the parameters that carry
// a choice are sent; the feature spec fills in the rest with its defaults. Entities are always
// selected by FeatureScript query strings built from feature ids (`makeId("...")`), never by the
// deterministic ids the UI records, so a studio can be rebuilt from scratch and stay identical.
import { enumParam, quantityParam, booleanParam, stringParam, queryParam, planeQuery } from './sketch.mjs';

/** A query string with its `query=` heading and trailing semicolon taken off, ready to nest. */
const bare = (source) => source.replace(/^query\s*=\s*/, '').replace(/;\s*$/, '');

/** Query strings. Each takes the featureId Onshape returned for the feature it refers to. */
export const q = {
  plane: planeQuery,
  sketchRegions: (sketchId) => `query=qSketchRegion(makeId("${sketchId}"), true);`,
  bodiesOf: (featureId) => `query=qCreatedBy(makeId("${featureId}"), EntityType.BODY);`,
  bodiesOfAll: (featureIds) => `query=qUnion([${featureIds.map((f) => `qCreatedBy(makeId("${f}"), EntityType.BODY)`).join(', ')}]);`,
  capEdges: (featureId) => `query=qCapEntity(makeId("${featureId}"), CapType.EITHER, EntityType.EDGE);`,
  edgesNotParallelTo: (featureId, [x, y, z]) => `query=qSubtraction(qCreatedBy(makeId("${featureId}"), EntityType.EDGE), qParallelEdges(qCreatedBy(makeId("${featureId}"), EntityType.EDGE), vector(${x}, ${y}, ${z})));`,
  allSolids: () => 'query=qBodyType(qEverything(EntityType.BODY), BodyType.SOLID);',
  solidFarthestAlong: ([x, y, z]) => `query=qFarthestAlong(qBodyType(qEverything(EntityType.BODY), BodyType.SOLID), vector(${x}, ${y}, ${z}));`,
  /** The mate connectors a `mateConnector` feature made, for a derive's locations. */
  mateConnectors: (featureIds) => `query=qUnion([${featureIds.map((f) => `qCreatedBy(makeId("${f}"), EntityType.BODY)`).join(', ')}]);`,
  /** The selection held by a `queryVariable` feature earlier in the studio. */
  variable: (name) => `query=getQueryVariable(context, "${name}");`,
  /** The union of other queries from this table, for a parameter that takes one query. */
  plus: (...queries) => `query=qUnion([${queries.map(bare).join(', ')}]);`,
  /** What two other queries have in common — the edge where one face meets another. */
  both: (...queries) => `query=qIntersection([${queries.map(bare).join(', ')}]);`,
  /**
   * One named segment of a sketch, by the entity id the sketch builder gave it. This is how a
   * swept or extruded feature's own faces and edges can be traced back to the line that made them
   * when nothing about the result tells them apart — surface type will not do it, because a swept
   * face that is geometrically a cone still comes back as a spline.
   */
  sketchEdge: (sketchId, entityId) => `query=sketchEntityQuery(makeId("${sketchId}"), EntityType.EDGE, "${entityId}");`,
  /** The straight edges a query selects that run the same way as the edges another selects. */
  parallelTo: (edges, reference) => `query=qParallelEdges(${bare(edges)}, ${bare(reference)});`,
  /** Whichever of the entities a query selects is the shortest, smallest or least. */
  smallest: (query) => `query=qSmallest(${bare(query)});`,
};

/**
 * Name a selection, so that the features which use it point at the name rather than repeat the
 * query. `query` is a query string; consumers select it with `q.variable(name)`.
 *
 * This is how a selection stays right across a configuration change. Onshape records the
 * deterministic ids a query string resolved to, and rewriting a feature with those ids is what
 * makes the UI show a real "Edge of ..." instead of "Unknown of ..." — but those ids belong to one
 * configuration. Where a studio switches geometry on and off, the ids from one configuration name
 * nothing in another and every feature built on them fails. A query variable is re-evaluated on
 * every regeneration instead, so it is both readable and correct.
 */
export function queryVariable({ name, query, description = '', featureId = null }) {
  return feature('queryVariable', name, [
    stringParam('name', name),
    stringParam('description', description),
    enumParam('selectionType', 'SelectionType', 'SELECTION'),
    queryParam('selectionQuery', query),
    booleanParam('addAdditionalQueries', false),
    booleanParam('evaluateOnUse', false),
    booleanParam('showSelection', true),
  ], { featureId });
}

const feature = (featureType, name, parameters, { featureId = null } = {}) => {
  const f = { btType: 'BTMFeature-134', featureType, name, namespace: '', suppressed: false, parameters };
  if (featureId) f.featureId = featureId;
  return f;
};

/**
 * Extrude sketch regions. `operation` is NEW, ADD, REMOVE or INTERSECT; `depth` an expression.
 * A symmetric extrude's depth is the full depth, split evenly about the sketch plane.
 */
export function extrude({ name, regions, operation = 'NEW', depth = '10 mm', symmetric = false, oppositeDirection = false, throughAll = false, draft = null, featureId = null }) {
  return feature('extrude', name, [
    enumParam('bodyType', 'ExtendedToolBodyType', 'SOLID'),
    enumParam('operationType', 'NewBodyOperationType', operation),
    queryParam('entities', regions),
    enumParam('endBound', 'BoundingType', throughAll ? 'THROUGH_ALL' : 'BLIND'),
    booleanParam('oppositeDirection', oppositeDirection),
    quantityParam('depth', depth),
    booleanParam('symmetric', symmetric),
    booleanParam('defaultScope', true),
    // A tapered prism: BOSL2's `taper` on a dovetail is a constant offset per unit length, which is
    // what a draft angle is. `outward` widens the section as the extrude runs.
    ...(draft ? [booleanParam('hasDraft', true), quantityParam('draftAngle', draft.angle), booleanParam('draftPullDirection', !draft.outward)] : []),
  ], { featureId });
}

/**
 * Revolve sketch regions about a sketch line selected by `axis`: a full turn, or through `angle`
 * when one is given. A profile carried round a circular arc is this and nothing else — an arc drawn
 * as a sweep path is a sketch to solve, and one placed by its centre and both ends is over-defined
 * by its own radius; a revolve takes the angle as a number.
 */
export function revolve({ name, regions, axis, angle = null, oppositeDirection = false, operation = 'NEW', featureId = null }) {
  return feature('revolve', name, [
    enumParam('bodyType', 'ExtendedToolBodyType', 'SOLID'),
    enumParam('operationType', 'NewBodyOperationType', operation),
    queryParam('entities', regions),
    queryParam('axis', axis),
    booleanParam('fullRevolve', angle === null),
    ...(angle === null ? [] : [
      enumParam('endBound', 'RevolveBoundingType', 'BLIND'),
      booleanParam('oppositeDirection', oppositeDirection),
      quantityParam('angle', angle),
      booleanParam('symmetric', false),
    ]),
    booleanParam('defaultScope', true),
  ], { featureId });
}

/** Rotate bodies about a line query by `angle`, right-handed about the line's direction unless `oppositeDirection`. */
export function rotateBodies({ name, bodies, axis, angle, oppositeDirection = false, makeCopy = false, featureId = null }) {
  return feature('transform', name, [
    queryParam('entities', bodies),
    enumParam('transformType', 'TransformType', 'ROTATION'),
    queryParam('transformAxis', axis),
    quantityParam('angle', angle),
    booleanParam('oppositeDirection', oppositeDirection),
    booleanParam('makeCopy', makeCopy),
  ], { featureId });
}

/**
 * Derive bodies from another Part Studio in this document, at that studio's origin.
 * `reference` is { namespace } as build.mjs resolves it; `partQuery` runs in the SOURCE studio;
 * `configuration` is a list of BTMParameter values naming the source's configuration inputs.
 */
/**
 * Loft through sketch regions, in order. Each entry of `profiles` is a query for one section.
 *
 * Reach for this rather than a drafted extrude when a taper is not the same all the way round: a
 * draft tilts EVERY side face by its angle, while an offset section (BOSL2's `taper` on a dovetail,
 * which shifts the profile along one axis only) leaves the faces square to that axis alone. The
 * volumes agree to a rounding error either way; the face normals do not.
 */
export function loft({ name, profiles, operation = 'NEW', featureId = null }) {
  return feature('loft', name, [
    enumParam('bodyType', 'ExtendedToolBodyType', 'SOLID'),
    enumParam('operationType', 'NewBodyOperationType', operation),
    {
      btType: 'BTMParameterArray-2025',
      parameterId: 'sheetProfilesArray',
      items: profiles.map((profile) => ({
        btType: 'BTMArrayParameterItem-1843',
        parameters: [queryParam('sheetProfileEntities', profile)],
      })),
    },
    booleanParam('defaultScope', true),
  ], { featureId });
}

/**
 * Sweep planar faces or sketch regions along a path.
 *
 * This is what `minkowski(A, segment)` means, and the only way to run a profile along a direction
 * that is not its own normal: the standard extrude has no direction parameter, so a prism leaning
 * away from its own profile is a sweep (or a loft between two profiles). `extendToFullPath` sweeps
 * both ways when the profile sits in the middle of the path rather than at one end.
 */
/**
 * Sweep profiles along a path. `lockDirection`, when given, is a query for something that names a
 * direction (a plane will do): the profile then keeps its orientation against that direction
 * instead of standing normal to the path. A thread wants this — its section lies in the plane
 * through the axis and turns about it, where an unlocked sweep would tilt the section by the
 * helix's lead angle.
 */
export function sweep({ name, profiles, path, operation = 'NEW', extendToFullPath = true, lockDirection = null, featureId = null }) {
  return feature('sweep', name, [
    enumParam('bodyType', 'ExtendedToolBodyType', 'SOLID'),
    enumParam('operationType', 'NewBodyOperationType', operation),
    queryParam('profiles', profiles),
    queryParam('path', path),
    booleanParam('allowExtendPath', true),
    booleanParam('pathOppositeDirection', false),
    booleanParam('extendToFullPath', extendToFullPath),
    enumParam('profileControl', 'ProfileControlMode', lockDirection ? 'LOCK_DIRECTION' : 'NONE'),
    // The twist and scale parameters are only declared when the profile is not locked.
    ...(lockDirection
      ? [queryParam('lockDirectionQuery', lockDirection)]
      : [booleanParam('hasTwist', false), booleanParam('hasScale', false)]),
    booleanParam('defaultScope', true),
  ], { featureId });
}

/**
 * A helical curve about `axis`, starting `startRadius` out from it at `startAngle`, rising
 * `height` at `pitch` per turn. The curve starts at the axis entity's own origin, so a sketch line
 * from the origin puts the helix's start there; anything that has to begin elsewhere is swept from
 * here and moved afterwards.
 *
 * `oppositeHandWhen` names a boolean configuration input that winds it the other way, so one helix
 * covers both hands instead of a suppressed pair.
 */
export function helix({ name, axis, pitch, height, startRadius, endRadius = null, startAngle = '0 deg', clockwise = true, oppositeHandWhen = null, oppositeDirection = false, featureId = null }) {
  const hand = (turning) => enumParam('handedness', 'Direction', turning ? 'CW' : 'CCW');
  return feature('helix', name, [
    enumParam('axisType', 'AxisType', 'AXIS'),
    queryParam('axis', axis),
    enumParam('pathType', 'PathType', 'PITCH'),
    booleanParam('oppositeDirection', oppositeDirection),
    enumParam('startType', 'StartType', 'START_ANGLE'),
    booleanParam('oppositeOrigin', false),
    quantityParam('startAngle', startAngle),
    quantityParam('startRadius', startRadius),
    enumParam('endType', 'EndType', 'HEIGHT'),
    quantityParam('height', height),
    // An end radius makes it conical; give one and it may still equal the start, which is a cylinder.
    booleanParam('endRadToggle', Boolean(endRadius)),
    ...(endRadius ? [quantityParam('endRadius', endRadius)] : []),
    quantityParam('helicalPitch', pitch),
    oppositeHandWhen
      ? configuredByBoolean('handedness', oppositeHandWhen, hand(!clockwise), hand(clockwise))
      : hand(clockwise),
    booleanParam('showStartEndProfiles', false),
  ], { featureId });
}

/**
 * A mate connector at the origin, moved and turned by expressions. Its use here is as a LOCATION
 * for a derive: one derive places an instance at each connector it is given, so a part that has to
 * appear several times in several orientations needs one derive, not one per copy — a second derive
 * of the same source is rejected outright.
 *
 * `originQuery` has to name an entity (the origin point will do), and `entityInferenceType` has to
 * say how to read it; without the inference type the feature fails with nothing to say.
 */
export function mateConnector({ name, dx = '0 mm', dy = '0 mm', dz = '0 mm', rotation = '0 deg', rotationAxis = 'ABOUT_Z', featureId = null }) {
  return feature('mateConnector', name, [
    enumParam('originType', 'OriginCreationType', 'ON_ENTITY'),
    queryParam('originQuery', 'query=qCreatedBy(makeId("Origin"), EntityType.VERTEX);'),
    enumParam('entityInferenceType', 'EntityInferenceType', 'POINT'),
    booleanParam('realign', false),
    booleanParam('transform', true),
    quantityParam('translationX', dx),
    quantityParam('translationY', dy),
    quantityParam('translationZ', dz),
    enumParam('rotationType', 'RotationType', rotationAxis),
    quantityParam('rotation', rotation),
    booleanParam('allowOwnerEntity', true),
    booleanParam('requireOwnerPart', false),
  ], { featureId });
}

/**
 * A feature from a published custom Feature Studio.
 *
 * `library` is { did, vid, eid, microversion } — a VERSION, not a workspace, because that is what a
 * document may reference and what will not move under a studio that has been built against it. The
 * `featureType` is the FeatureScript name the studio exports, exactly as a standard feature's is.
 */
export function customFeature({ name, featureType, library, parameters, featureId = null }) {
  const f = {
    btType: 'BTMFeature-134',
    featureType,
    name,
    namespace: libraryNamespace(library),
    suppressed: false,
    parameters,
  };
  if (featureId) f.featureId = featureId;
  return f;
}

export const libraryNamespace = ({ did, vid, eid, microversion }) => `d${did}::v${vid}::e${eid}::m${microversion}`;

/**
 * AMALGAMATE, the owner's custom feature (public document 0e895d7eacdacb4177ac69da, V19).
 *
 * It is the answer to geometry that belongs to a whole ecosystem rather than to one part: a
 * dovetail keyway, a tab, a connector cutout. One Part Studio holds the shape once, an AMALGAM TAG
 * in it says which of its bodies are tools to ADD, which to SUBTRACT and which to insert as new,
 * and every part that needs it places one Amalgamate at a list of mate connectors. The boolean
 * travels with the geometry, so a consumer neither redraws the shape nor decides what to do with
 * it — which is the difference between this and a derive, where the shape comes over but the
 * intent has to be repeated at every call site.
 */
export const AMALGAMATE = {
  feature: { did: '0e895d7eacdacb4177ac69da', vid: '49a93c4282a266c274819049', eid: '2b181bd24d8f9305651df88d', microversion: 'f6a8c980c5e970922749d6f5' },
  tag: { did: '0e895d7eacdacb4177ac69da', vid: '49a93c4282a266c274819049', eid: '36482fa0bae6dfc05743abce', microversion: 'fe1d8a3a366da021003b2186' },
};

/**
 * AMALGAM TAG, in the TOOL studio: says what each of its bodies is for. `negative` bodies are
 * subtracted where the tool is placed, `positive` bodies are unioned, `newBodies` are inserted as
 * they are. `origin` names the mate connector the tool is placed BY; without one the feature makes
 * its own at the studio origin, which is what these tools rely on.
 */
export function amalgamTag({ name = 'Amalgam Tag', positive = null, negative = null, newBodies = null, origin = null, featureName = '', featureId = null }) {
  const tagNamespace = libraryNamespace(AMALGAMATE.tag);
  return customFeature({
    name,
    featureType: 'tag',
    library: AMALGAMATE.tag,
    parameters: [
      enumParam('tagPurpose', 'TagPurpose', 'FORM', tagNamespace),
      queryParam('positivePart', positive ?? 'query=qNothing();'),
      queryParam('negativePart', negative ?? 'query=qNothing();'),
      queryParam('newPart', newBodies ?? 'query=qNothing();'),
      { btType: 'BTMParameterFeatureList-1749', parameterId: 'flatFormSketch', featureIds: [] },
      queryParam('cSysMateConnector', origin ?? 'query=qNothing();'),
      stringParam('featureName', featureName),
      stringParam('featureNameDisplay', ''),
    ],
    featureId,
  });
}

/**
 * AMALGAMATE, in the CONSUMING studio: place a tagged tool studio at each of `locations` and let it
 * do its own booleans. `reference` is { namespace } as build.mjs resolves it, and `configuration`
 * takes the same parameter values a derive's does.
 */
export function amalgamate({ name, reference, locations, configuration = [], subtractionTargets = null, unionTargets = null, createNewBodies = false, flip = false, featureId = null }) {
  const everything = 'query=qAllModifiableSolidBodies();';
  return customFeature({
    name,
    featureType: 'amalgamate',
    library: AMALGAMATE.feature,
    parameters: [
      {
        btType: 'BTMParameterReferencePartStudio-3302',
        parameterId: 'formPartStudio',
        namespace: reference.namespace,
        // The whole studio, said out loud. An ENTIRE_PART_STUDIO reference still carries a part
        // query, and an empty one is not read as "all of it" — it is read as nothing.
        partQuery: queryParam('partQuery', 'query = qEverything(EntityType.BODY);'),
        configuration,
        elementLibraryData: null,
        partIdentity: { btType: 'BTPSOIdentity-2741', theId: '' },
        standardContentParametersId: '',
      },
      queryParam('locations', locations),
      booleanParam('flipDirection', flip),
      // The enum belongs to the feature studio that declares the feature, so it carries that
      // namespace — the same rule a derive's configuration enum follows.
      enumParam('secondaryAxisType', 'MateConnectorAxisType', 'PLUS_X', libraryNamespace(AMALGAMATE.feature)),
      queryParam('subtractionTargets', subtractionTargets ?? everything),
      queryParam('unionTargets', unionTargets ?? everything),
      booleanParam('createNewBodies', createNewBodies),
      quantityParam('thickness', '1 mm'),
      stringParam('featureName', ''),
    ],
    featureId,
  });
}

/**
 * An ENUM value for a derive's configuration.
 *
 * Every other configured value is the plain parameter it would be anywhere else, but an enum has
 * to name the SOURCE studio's namespace as well: the enum type belongs to the studio being derived,
 * not to this one. Without it the derive does not complain about the parameter — it simply errors,
 * with the same message-less state a missing body would give, which is why this is a named helper
 * rather than a note. The enum's own name is the one `enumInput` declares, `<parameterId>_conf`.
 */
export const derivedEnum = (parameterId, reference, value) => ({
  btType: 'BTMParameterEnum-145',
  parameterId,
  enumName: `${parameterId}_conf`,
  namespace: reference.namespace,
  value,
});

export function derivePartStudio({ name, reference, partQuery, configuration = [], locations = null, featureId = null }) {
  return feature('importDerived', name, [
    booleanParam('newUI', true),
    {
      btType: 'BTMParameterReferencePartStudio-3302',
      parameterId: 'partStudio',
      namespace: reference.namespace,
      partQuery: { btType: 'BTMParameterQueryList-148', parameterId: 'partQuery', queries: [{ btType: 'BTMIndividualQuery-138', queryStatement: null, queryString: partQuery }] },
      configuration,
      elementLibraryData: null,
      partIdentity: { btType: 'BTPSOIdentity-2741', theId: '' },
      standardContentParametersId: '',
    },
    booleanParam('preserveActiveSheetMetal', false),
    enumParam('placement', 'DerivedPlacementType', 'AT_ORIGIN'),
    booleanParam('includeMateConnectors', false),
    booleanParam('includeProperties', true),
    { btType: 'BTMParameterDerived-864', parameterId: 'buildFunction', configuration: [], imports: [], namespace: '' },
    ...(locations ? [queryParam('location', locations)] : []),
  ], { featureId });
}

/** Construction edges of a sketch, for revolve and rotation axes. */
/** A sketch's ordinary (non-construction) edges — what a sweep path has to be. */
q.edgesOf = (featureId) => `query=qCreatedBy(makeId("${featureId}"), EntityType.EDGE);`;
/** Every solid but the ones a given feature made — the target for a cut whose tool is those. */
q.solidsExcept = (featureId) => `query=qSubtraction(qBodyType(qEverything(EntityType.BODY), BodyType.SOLID), qCreatedBy(makeId("${featureId}"), EntityType.BODY));`;
q.sketchEdges = (sketchId) => `query=qConstructionFilter(qCreatedBy(makeId("${sketchId}"), EntityType.EDGE), ConstructionObject.NO);`;
q.constructionEdges = (sketchId) => `query=qConstructionFilter(qCreatedBy(makeId("${sketchId}"), EntityType.EDGE), ConstructionObject.YES);`;

/** Equal-offset chamfer of `width` on the edges the query selects. */
export function chamfer({ name, edges, width, featureId = null }) {
  return feature('chamfer', name, [
    queryParam('entities', edges),
    enumParam('chamferMethod', 'ChamferMethod', 'FACE_OFFSET'),
    enumParam('chamferType', 'ChamferType', 'EQUAL_OFFSETS'),
    quantityParam('width', width),
    booleanParam('tangentPropagation', true),
  ], { featureId });
}

/**
 * Fillet the edges the query selects.
 *
 * `crossSection` is CIRCULAR or CONIC; a conic takes `rho`, the fullness of its section, where 0.5
 * is a parabola. Its size parameter has a different name from a circular one's, which is the only
 * reason this has to know the difference.
 *
 * `otherRadius` makes the blend ASYMMETRIC: it sets back `radius` on one of the edge's two faces
 * and `otherRadius` on the other, so a blend that has to reach a given distance along each face
 * separately is a fillet after all rather than a drawn section. Which face takes which is decided
 * by the edge's own face order, not by anything visible here, so `flip` is how a blend that came
 * out the wrong way round is turned about.
 */
export function fillet({ name, edges, radius, crossSection = 'CIRCULAR', rho = null, otherRadius = null, flip = false, tangentPropagation = true, featureId = null }) {
  const circular = crossSection === 'CIRCULAR';
  return feature('fillet', name, [
    enumParam('filletType', 'FilletType', 'EDGE'),
    queryParam('entities', edges),
    booleanParam('tangentPropagation', tangentPropagation),
    enumParam('blendControlType', 'BlendControlType', 'RADIUS'),
    enumParam('crossSection', 'FilletCrossSection', crossSection),
    quantityParam(circular ? 'radius' : 'nonCircularRadius', radius),
    ...(rho === null ? [] : [quantityParam('rho', String(rho))]),
    booleanParam('isAsymmetric', otherRadius !== null),
    ...(otherRadius === null ? [] : [quantityParam('otherRadius', otherRadius), booleanParam('flipAsymmetric', flip)]),
  ], { featureId });
}

/** Boolean. UNION merges `tools`; SUBTRACTION removes `tools` from `targets`. */
export function booleanBodies({ name, operation = 'UNION', tools, targets = null, keepTools = false, featureId = null }) {
  const parameters = [
    enumParam('operationType', 'BooleanOperationType', operation),
    queryParam('tools', tools),
  ];
  if (targets) parameters.push(queryParam('targets', targets));
  parameters.push(booleanParam('keepTools', keepTools));
  // Standard features are typed by their FeatureScript function name, and the Boolean's is booleanBodies.
  return feature('booleanBodies', name, parameters, { featureId });
}

/** Mirror whole features (cuts included) across a plane query. */
export function mirrorFeatures({ name, featureIds, plane, featureId = null }) {
  return feature('mirror', name, [
    enumParam('patternType', 'MirrorType', 'FEATURE'),
    { btType: 'BTMParameterFeatureList-1749', parameterId: 'instanceFunction', featureIds },
    queryParam('mirrorPlane', plane),
    booleanParam('defaultScope', true),
    booleanParam('fullFeaturePattern', false),
  ], { featureId });
}

/** Mirror bodies across a plane query, as new bodies or merged into their originals. */
export function mirrorParts({ name, bodies, plane, operation = 'NEW', featureId = null }) {
  return feature('mirror', name, [
    enumParam('patternType', 'MirrorType', 'PART'),
    enumParam('operationType', 'NewBodyOperationType', operation),
    queryParam('entities', bodies),
    queryParam('mirrorPlane', plane),
    booleanParam('defaultScope', true),
  ], { featureId });
}

/**
 * Linear pattern of bodies along a direction query, optionally in a second direction too.
 * Default plane normals point +x (Right), -y (Front) and +z (Top); `oppositeDirection` flips.
 * `operation` ADD merges the instances with the seed into one body.
 */
export function linearPatternParts({ name, bodies, direction, distance, count, oppositeDirection = false, second = null, operation = 'NEW', featureId = null }) {
  const parameters = [
    enumParam('patternType', 'PatternType', 'PART'),
    enumParam('operationType', 'NewBodyOperationType', operation),
    queryParam('entities', bodies),
    queryParam('directionOne', direction),
    quantityParam('distance', distance),
    quantityParam('instanceCount', String(count), true),
    booleanParam('oppositeDirection', oppositeDirection),
    booleanParam('hasSecondDir', Boolean(second)),
  ];
  if (second) {
    parameters.push(
      queryParam('directionTwo', second.direction),
      quantityParam('distanceTwo', second.distance),
      quantityParam('instanceCountTwo', String(second.count), true),
      booleanParam('oppositeDirectionTwo', Boolean(second.oppositeDirection)),
    );
  }
  parameters.push(booleanParam('defaultScope', true));
  return feature('linearPattern', name, parameters, { featureId });
}

/** Chamfer with two different offsets; `oppositeDirection` swaps which face takes which. */
/** Copies of `bodies` spaced evenly about `axis`. A count of one leaves the seed alone. */
export function circularPatternParts({ name, bodies, axis, count, angle = '360 deg', equalSpace = true, oppositeDirection = false, operation = 'NEW', featureId = null }) {
  return feature('circularPattern', name, [
    enumParam('patternType', 'PatternType', 'PART'),
    enumParam('operationType', 'NewBodyOperationType', operation),
    queryParam('entities', bodies),
    queryParam('axis', axis),
    quantityParam('angle', angle),
    quantityParam('instanceCount', String(count), true),
    booleanParam('oppositeDirection', oppositeDirection),
    booleanParam('equalSpace', equalSpace),
    booleanParam('isCentered', false),
    booleanParam('defaultScope', true),
  ], { featureId });
}

export function chamferTwoOffsets({ name, edges, width1, width2, oppositeDirection = false, tangentPropagation = true, featureId = null }) {
  return feature('chamfer', name, [
    queryParam('entities', edges),
    enumParam('chamferMethod', 'ChamferMethod', 'FACE_OFFSET'),
    enumParam('chamferType', 'ChamferType', 'TWO_OFFSETS'),
    quantityParam('width1', width1),
    quantityParam('width2', width2),
    booleanParam('oppositeDirection', oppositeDirection),
    booleanParam('tangentPropagation', tangentPropagation),
  ], { featureId });
}

/**
 * Keep a feature active only while `expression` is true (a comparison of inputs, such as
 * `#gap < 17 mm`); it is suppressed otherwise. Measured on 2026-09-05: with the expression true
 * the feature's body was present, with it false the body was gone.
 */
export function activeWhenExpression(featureJson, expression) {
  return {
    ...featureJson,
    suppressionState: { btType: 'BTMSuppressionStateExpression-1811', value: quantityParam('', expression) },
  };
}

/** Pattern whole features (cuts included) along a direction query, `count` an integer expression. */
export function linearPatternFeatures({ name, featureIds, direction, distance, count, oppositeDirection = false, featureId = null }) {
  return feature('linearPattern', name, [
    enumParam('patternType', 'PatternType', 'FEATURE'),
    { btType: 'BTMParameterFeatureList-1749', parameterId: 'instanceFunction', featureIds },
    queryParam('directionOne', direction),
    quantityParam('distance', distance),
    quantityParam('instanceCount', String(count), true),
    booleanParam('oppositeDirection', oppositeDirection),
    booleanParam('defaultScope', true),
    booleanParam('fullFeaturePattern', false),
  ], { featureId });
}

/** A construction plane offset from a plane query by an expression. */
export function offsetPlane({ name, plane, offset, oppositeDirection = false, featureId = null }) {
  return feature('cPlane', name, [
    queryParam('entities', plane),
    enumParam('cplaneType', 'CPlaneType', 'OFFSET'),
    quantityParam('offset', offset),
    booleanParam('oppositeDirection', oppositeDirection),
    booleanParam('flipAlignment', false),
    booleanParam('flipNormal', false),
  ], { featureId });
}

/**
 * A plane through a line, turned `angle` from a reference plane. `entities` selects both: the line
 * to turn about and the plane to measure from.
 *
 * Worth reaching for whenever a part has a feature at an angle: everything drawn on it stays at its
 * own nominal numbers, where building the shape flat and rotating the body afterwards costs a
 * throwaway body to hold the profile, the rotation, and a delete.
 */
export function anglePlane({ name, entities, angle, oppositeDirection = false, flipNormal = false, featureId = null }) {
  return feature('cPlane', name, [
    queryParam('entities', entities),
    enumParam('cplaneType', 'CPlaneType', 'LINE_ANGLE'),
    quantityParam('angle', angle),
    booleanParam('oppositeDirection', oppositeDirection),
    booleanParam('flipAlignment', false),
    booleanParam('flipNormal', flipNormal),
  ], { featureId });
}

/** Split bodies with a plane, keeping both sides. */
export function splitParts({ name, targets, plane, featureId = null }) {
  return feature('splitPart', name, [
    enumParam('splitType', 'SplitType', 'PART'),
    queryParam('targets', targets),
    queryParam('tool', plane),
    booleanParam('keepTools', true),
    booleanParam('keepBothSides', true),
  ], { featureId });
}

export function deleteBodies({ name, bodies, featureId = null }) {
  return feature('deleteBodies', name, [queryParam('entities', bodies)], { featureId });
}

/** Move or copy bodies by a translation given as three expressions. */
export function translateBodies({ name, bodies, dx = '0 mm', dy = '0 mm', dz = '0 mm', makeCopy = false, featureId = null }) {
  return feature('transform', name, [
    queryParam('entities', bodies),
    enumParam('transformType', 'TransformType', 'TRANSLATION_3D'),
    quantityParam('dx', dx),
    quantityParam('dy', dy),
    quantityParam('dz', dz),
    booleanParam('makeCopy', makeCopy),
  ], { featureId });
}

/**
 * Drive a feature's suppression from an enum configuration input: suppressed for the option ids in
 * `suppressWhen`. `options` lists every option id of the input; `enumName` is the input's enum name.
 */
export function suppressedByEnumValues(featureJson, configurationParameterId, enumName, options, suppressWhen) {
  return {
    ...featureJson,
    suppressionConfigured: true,
    suppressionState: {
      btType: 'BTMSuppressionStateConfigured-2598',
      configurationParameterId,
      values: options.map((option) => ({
        btType: 'BTMConfiguredValueByEnum-1923',
        enumName,
        namespace: '',
        enumValue: option,
        value: booleanParam('suppressed', suppressWhen.includes(option)),
      })),
    },
  };
}

/**
 * Drive one of a feature's PARAMETERS from a boolean configuration input, as a parameter in place
 * of the plain one it replaces.
 *
 * This is the way out of the corner suppression puts a feature in: a feature's suppression answers
 * to ONE configuration input and no more, so a feature that has to answer to two of them answers
 * to one by being suppressed and to the other by being reconfigured. A helix that is both a
 * particular kind of thread end and a particular hand is the case in point — the end suppresses
 * it, the hand rewrites it, and there is one helix rather than one per pairing.
 */
export function configuredByBoolean(parameterId, configurationParameterId, whenTrue, whenFalse) {
  // Only the wrapper is allowed to say which parameter this is; a value that names one too is
  // rejected outright, so each is stripped of its own id on the way in.
  const unnamed = ({ parameterId: _named, ...rest }) => rest;
  return {
    btType: 'BTMParameterConfigured-2222',
    parameterId,
    configurationParameterId,
    values: [
      { btType: 'BTMConfiguredValueByBoolean-1501', booleanValue: true, value: unnamed(whenTrue) },
      { btType: 'BTMConfiguredValueByBoolean-1501', booleanValue: false, value: unnamed(whenFalse) },
    ],
  };
}

/**
 * Drive a feature's suppression from a boolean configuration input: suppressed when the input
 * equals `suppressWhen`.
 */
export function suppressedByInput(featureJson, configurationParameterId, suppressWhen = false) {
  return {
    ...featureJson,
    suppressionConfigured: true,
    suppressionState: {
      btType: 'BTMSuppressionStateConfigured-2598',
      configurationParameterId,
      values: [true, false].map((booleanValue) => ({
        btType: 'BTMConfiguredValueByBoolean-1501',
        booleanValue,
        value: booleanParam('suppressed', booleanValue === suppressWhen),
      })),
    },
  };
}
