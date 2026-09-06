FeatureScript 3070;
// Sheet Metal JigJog
// A fork of the standard sheet metal Jog feature (sheetMetalJog.fs) that also operates on
// cylindrical and extruded walls. The jog reference line must run along the wall's rulings
// (parallel to the cylinder axis / extrusion direction); the intermediate riser between the
// two bends is always planar; the wall beyond the second bend is either an offset copy of
// the original surface or, for cylinders, the moving portion developed flat (opWrap unwrap).
//
// Planar picks delegate to the std machinery verbatim (checkInputs -> doSheetMetalBend x2 ->
// transformBendReference, all exported from sheetMetalBendUtils.fs), so planar behavior is
// identical to std Jog. Curved walls run a separate pipeline that rebuilds the master
// surface with sharp edges at the two jog lines marked SMJointType.BEND, and lets
// updateSheetMetalGeometry synthesize the folds. Plan and construction details:
// docs/specs/SHEET_METAL_JIGJOG_SPEC.md.

// Imports used in interface
export import(path : "onshape/std/query.fs", version : "3070.0");
export import(path : "onshape/std/sheetMetalBendUtils.fs", version : "3070.0");

// Imports used internally
import(path : "onshape/std/attributes.fs", version : "3070.0");
import(path : "onshape/std/box.fs", version : "3070.0");
import(path : "onshape/std/containers.fs", version : "3070.0");
import(path : "onshape/std/coordSystem.fs", version : "3070.0");
import(path : "onshape/std/curveGeometry.fs", version : "3070.0");
import(path : "onshape/std/evaluate.fs", version : "3070.0");
import(path : "onshape/std/feature.fs", version : "3070.0");
import(path : "onshape/std/geomOperations.fs", version : "3070.0");
import(path : "onshape/std/math.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalAttribute.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalUtils.fs", version : "3070.0");
import(path : "onshape/std/surfaceGeometry.fs", version : "3070.0");
import(path : "onshape/std/topologyUtils.fs", version : "3070.0");
import(path : "onshape/std/transform.fs", version : "3070.0");
import(path : "onshape/std/units.fs", version : "3070.0");
import(path : "onshape/std/valueBounds.fs", version : "3070.0");
import(path : "onshape/std/vector.fs", version : "3070.0");

// Bring-up switch: return before the weld, leaving the split master, riser, and end wall as
// separate committed bodies so the test suite can measure the seams. Off for normal use.
const JIGJOG_STOP_BEFORE_WELD = false;

/**
 * What the wall beyond the second bend becomes on a curved wall. On a planar wall the two
 * choices coincide (the offset copy of a plane and its development are the same plane), so
 * the parameter is ignored there.
 */
export enum JigJogEndStyle
{
    annotation { "Name" : "Offset copy" }
    OFFSET,
    annotation { "Name" : "Flatten" }
    FLATTEN
}

/**
 * Offset a sheet metal model at a reference line with two bends in opposite directions.
 * Works on planar, cylindrical, and extruded walls; on curved walls the reference line must
 * be parallel to the wall's rulings.
 */
annotation { "Feature Type Name" : "Sheet Metal JigJog", "Editing Logic Function" : "onJigJogChange" }
export const sheetMetalJigJog = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        // The std sheetMetalBendTopPredicate with one change: the face filter also admits
        // cylindrical and extruded walls.
        annotation { "Name" : "Bend line", "Filter" : GeometryType.LINE, "MaxNumberOfPicks" : 1 }
        definition.bendReference is Query;
        annotation { "Name" : "Hold opposite side", "UIHint" : UIHint.OPPOSITE_DIRECTION }
        definition.holdOtherSide is boolean;
        annotation { "Name" : "Sheet metal face to bend",
                    "Filter" : EntityType.FACE && SheetMetalDefinitionEntityType.FACE &&
                        (GeometryType.PLANE || GeometryType.CYLINDER || GeometryType.EXTRUDED) &&
                        ModifiableEntityOnly.YES,
                    "MaxNumberOfPicks" : 1 }
        definition.face is Query;

        annotation { "Name" : "Bend alignment", "UIHint" : UIHint.SHOW_LABEL }
        definition.bendAlignment is BendAlignment;

        annotation { "Name" : "Angle control type" }
        definition.angleControlType is BendAngleControlType;
        annotation { "Name" : "Opposite angle", "UIHint" : UIHint.OPPOSITE_DIRECTION_CIRCULAR }
        definition.oppositeAngle is boolean;

        if (definition.angleControlType == BendAngleControlType.BEND_ANGLE)
        {
            annotation { "Name" : "Bend angle set programmatically", "UIHint" : [UIHint.ALWAYS_HIDDEN, UIHint.READ_ONLY] }
            definition.bendAngleSetProgrammatically is boolean;
            if (definition.bendAngleSetProgrammatically)
            {
                annotation { "Name" : "Bend angle", "UIHint" : UIHint.READ_ONLY }
                isAngle(definition.bendAngleReadOnly, SM_BEND_ANGLE_BOUNDS);
            }
            else
            {
                annotation { "Name" : "Bend angle", "UIHint" : UIHint.UNCONFIGURABLE }
                isAngle(definition.bendAngle, SM_BEND_ANGLE_BOUNDS);
            }
        }
        else if (definition.angleControlType == BendAngleControlType.ALIGN_GEOMETRY)
        {
            annotation { "Name" : "Parallel to", "Filter" : QueryFilterCompound.ALLOWS_DIRECTION && !BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
            definition.parallelEntity is Query;
        }
        else if (definition.angleControlType == BendAngleControlType.ANGLE_FROM_DIRECTION)
        {
            annotation { "Name" : "Direction", "Filter" : QueryFilterCompound.ALLOWS_DIRECTION && !BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
            definition.directionEntity is Query;
            annotation { "Name" : "Angle" }
            isAngle(definition.angleFromDirection, SM_BEND_DIRECTION_ANGLE_BOUNDS);
            annotation { "Name" : "Opposite direction angle", "UIHint" : UIHint.OPPOSITE_DIRECTION }
            definition.oppositeAngleFromDirection is boolean;
        }

        sheetMetalBendBottomPredicate(definition);

        annotation { "Name" : "Bounding type", "UIHint" : UIHint.SHOW_LABEL }
        definition.offsetType is JogOffsetBoundingType;
        if (definition.offsetType == JogOffsetBoundingType.BLIND)
        {
            annotation { "Name" : "Jog offset" }
            isLength(definition.bendOffset, ZERO_INCLUSIVE_OFFSET_BOUNDS);
        }
        else if (definition.offsetType == JogOffsetBoundingType.UP_TO_ENTITY)
        {
            annotation { "Name" : "Up to entity", "Filter" : (EntityType.VERTEX || EntityType.EDGE || EntityType.FACE || EntityType.BODY) && AllowMeshGeometry.YES, "MaxNumberOfPicks" : 1 }
            definition.jogLimit is Query;

            annotation { "Name" : "Offset distance", "Column Name" : "Has offset", "UIHint" : ["DISPLAY_SHORT", "FIRST_IN_ROW"] }
            definition.jogLimitOffset is boolean;

            if (definition.jogLimitOffset)
            {
                annotation { "Name" : "Offset distance", "UIHint" : UIHint.DISPLAY_SHORT }
                isLength(definition.jogLimitDistance, ZERO_INCLUSIVE_OFFSET_BOUNDS);

                annotation { "Name" : "Opposite direction", "Column Name" : "Offset opposite direction", "UIHint" : UIHint.OPPOSITE_DIRECTION }
                definition.jogLimitOppositeDirection is boolean;
            }
        }
        else // definition.offsetType == JogOffsetBoundingType.THICKNESS
        {
            annotation { "Name" : "Thickness factor" }
            isReal(definition.thicknessFactor, POSITIVE_REAL_BOUNDS);
        }

        annotation { "Name" : "Jog offset anchor", "UIHint" : UIHint.SHOW_LABEL }
        definition.bendOffsetAnchor is JogOffsetAnchor;

        annotation { "Name" : "Jog end shape", "UIHint" : UIHint.SHOW_LABEL }
        definition.jogEndStyle is JigJogEndStyle;

        annotation { "Name" : "Preserve material", "Default" : true }
        definition.preserveMaterial is boolean;
    }
    {
        // No println anywhere in this module: printing from a same-document-imported module
        // throws at run time (only the executing element's own printlns are permitted), so
        // diagnostics live in the test suite, never here.
        checkNotInFeaturePattern(context, definition.face, ErrorStringEnum.SHEET_METAL_NO_FEATURE_PATTERN);
        const masterFaceQ = resolveMasterFace(context, definition.face);
        if (try silent(evPlane(context, { "face" : masterFaceQ })) != undefined)
        {
            planarJigJog(context, id, definition);
        }
        else
        {
            curvedJigJog(context, id, definition, masterFaceQ);
        }
    }, {
            oppositeAngle : false,
            holdOtherSide : false,
            bendAngleSetProgrammatically : false,
            useDefaultRadius : true,
            useDefaultKFactor : true,
            bendAlignment : BendAlignment.BEND_LINE,
            angleControlType : BendAngleControlType.BEND_ANGLE,
            jogEndStyle : JigJogEndStyle.OFFSET
        });

/**
 * Maps the picked resultant face to its single sheet metal definition face.
 */
function resolveMasterFace(context is Context, face is Query) returns Query
{
    const masterFaces = evaluateQuery(context, qEntityFilter(qUnion(getSMDefinitionEntities(context, face, EntityType.FACE)), EntityType.FACE));
    if (size(masterFaces) != 1)
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_BEND_NO_FACE, ["face"]);
    }
    return masterFaces[0];
}

/**
 * The std jog pipeline, verbatim (sheetMetalJog.fs feature body): two doSheetMetalBend calls
 * joined by transformBendReference's offset fit wire, then attribute reassignment and the
 * sheet metal rebuild. Runs only for planar walls, where the std machinery's planarity
 * assumptions all hold.
 */
function planarJigJog(context is Context, id is Id, definition is map)
{
    const checkInputsReturn = checkInputs(context, id, definition, true);
    definition = checkInputsReturn.definition;
    const modelFaceQ = checkInputsReturn.modelFaceQ;
    const modelBodyQ = qOwnerBody(modelFaceQ);
    checkKFactorModificationForPcb(context, id, definition, modelBodyQ);
    const modParams = getModelParameters(context, modelBodyQ);

    const initialData = getInitialEntitiesAndAttributes(context, modelBodyQ);
    const smReturn1 = doSheetMetalBend(context, id + "bend1", definition, modelFaceQ, true, true);

    transformBendReference(context, id, modParams, definition, smReturn1);

    const bend2Id = id + "bend2";
    var bend2Definition = {};
    bend2Definition.bendReference = qCreatedBy(id + "fitWire", EntityType.EDGE);
    if (!tolerantEquals(evLine(context, { "edge" : definition.bendReference }).direction, evLine(context, { "edge" : bend2Definition.bendReference }).direction))
    {
        throw "Bend references not in the same direction";
    }
    bend2Definition.face = smReturn1.movingSurface;
    // BendAlignment.HELD_EDGE keeps the fixed and moving boundary planes intersecting the
    // model face even for bend angles near and beyond 180 degrees, where BENT_MIDPLANE fails.
    bend2Definition.bendAlignment = BendAlignment.HELD_EDGE;
    bend2Definition.oppositeAngle = !definition.oppositeAngle;
    bend2Definition.bendAngle = smReturn1.angle;
    bend2Definition.angleControlType = BendAngleControlType.BEND_ANGLE;
    bend2Definition = mergeMaps(definition, bend2Definition);

    const smReturn2 = doSheetMetalBend(context, bend2Id, bend2Definition, bend2Definition.face, true, false);

    opDeleteBodies(context, bend2Id + "deleteBodies", {
                "entities" : qCreatedBy(id + "fitWire", EntityType.BODY)
            });

    var toUpdate = assignSMAttributesToNewOrSplitEntities(context, qUnion(smReturn1.fixedSurface, smReturn2.fixedSurface), initialData, id);
    updateSheetMetalGeometry(context, id, { "entities" : toUpdate.modifiedEntities,
                "deletedAttributes" : toUpdate.deletedAttributes });
}

/**
 * The curved-wall pipeline. Classifies the wall, validates the reference line against the
 * ruling direction, and rebuilds the master surface with edge bends at the two jog lines.
 */
function curvedJigJog(context is Context, id is Id, definition is map, masterFaceQ is Query)
{
    const surfaceDef = evSurfaceDefinition(context, { "face" : masterFaceQ });
    var isCylinder = false;
    var isExtruded = false;
    if (surfaceDef is Cylinder)
    {
        isCylinder = true;
    }
    else if (surfaceDef.surfaceType == SurfaceType.EXTRUDED)
    {
        isExtruded = true;
    }
    if (!isCylinder && !isExtruded)
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_INVALID_FACE, ["face"]);
    }
    if (isExtruded && definition.jogEndStyle == JigJogEndStyle.FLATTEN)
    {
        throw regenError("Flatten is not available on extruded walls; use Offset copy.", ["jogEndStyle"]);
    }
    if (isExtruded)
    {
        throw regenError("JigJog on extruded walls lands after the cylinder pipeline.", ["face"]);
    }
    if (definition.jogEndStyle == JigJogEndStyle.FLATTEN)
    {
        throw regenError("The Flatten end shape lands after the Offset copy pipeline.", ["jogEndStyle"]);
    }
    if (definition.preserveMaterial)
    {
        throw regenError("Preserve material on curved walls lands after flat-length calibration; uncheck Preserve material.", ["preserveMaterial"]);
    }
    if (definition.angleControlType != BendAngleControlType.BEND_ANGLE)
    {
        throw regenError("Angle from geometry on curved walls lands after the fixed-angle pipeline.", ["angleControlType"]);
    }
    if (definition.offsetType == JogOffsetBoundingType.UP_TO_ENTITY)
    {
        throw regenError("Up-to-entity bounding on curved walls lands after the blind pipeline.", ["offsetType"]);
    }

    cylinderOffsetJigJog(context, id, definition, masterFaceQ, surfaceDef);
}

/**
 * Jog of a cylindrical wall with an offset-copy end: split the wall at the reference ruling,
 * replace the moving portion with a concentric offset copy trimmed at the riser landing, and
 * bridge with a planar riser; the two junction lines become edge bends the sheet metal
 * kernel folds. The folded offset equals the requested distance exactly, independent of the
 * bend radius, because the kernel's tangent-arc replacement preserves both wall surfaces.
 */
function cylinderOffsetJigJog(context is Context, id is Id, definition is map, masterFaceQ is Query, cylDef is Cylinder)
{
    const modelBodyQ = qOwnerBody(masterFaceQ);
    checkKFactorModificationForPcb(context, id, definition, modelBodyQ);
    const modParams = getModelParameters(context, modelBodyQ);
    const thickness = modParams.frontThickness + modParams.backThickness;
    const bendRadius = definition.useDefaultRadius ? modParams.defaultBendRadius : definition.bendRadius;

    // Snapshot before any master edit: attribute baseline plus body-wide face tracking (the
    // live body must later be re-derived from tracking, never from a body anchor).
    const initialData = getInitialEntitiesAndAttributes(context, modelBodyQ);
    const associatedChanges = startTracking(context, qOwnedByBody(modelBodyQ, EntityType.FACE));
    const masterFaceTrackQ = qUnion([masterFaceQ, startTracking(context, masterFaceQ)]);

    // ── Frame at the jog ruling ─────────────────────────────────────────────────────────
    const axisDirection = cylDef.coordSystem.zAxis;
    const axisLine = line(cylDef.coordSystem.origin, axisDirection);
    const referenceLine = try silent(evLine(context, { "edge" : definition.bendReference }));
    if (referenceLine == undefined)
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_BEND_NO_BEND_LINE, ["bendReference"]);
    }
    if (!parallelVectors(referenceLine.direction, axisDirection))
    {
        throw regenError("On a cylindrical wall the jog line must be parallel to the cylinder axis.", ["bendReference"]);
    }
    const referenceFoot = project(axisLine, referenceLine.origin);
    if (tolerantEquals(referenceLine.origin, referenceFoot))
    {
        throw regenError("The jog line lies on the cylinder axis; it does not select a ruling.", ["bendReference"]);
    }
    const radialAtJog = normalize(referenceLine.origin - referenceFoot);

    // The wall's own normal field may point toward or away from the axis.
    const faceMid = evFaceTangentPlane(context, { "face" : masterFaceQ, "parameter" : vector(0.5, 0.5) });
    const radialAtMid = normalize(faceMid.origin - project(axisLine, faceMid.origin));
    const normalSign = (dot(faceMid.normal, radialAtMid) > 0) ? 1 : -1;
    const wallNormalAtJog = normalSign * radialAtJog;

    // Extent of the wall along the axis, measured about the jog ruling.
    const surfacePointAtReference = referenceFoot + radialAtJog * cylDef.radius;
    const extentBox = evBox3d(context, {
                "topology" : masterFaceQ,
                "cSys" : coordSystem(surfacePointAtReference, radialAtJog, axisDirection)
            });
    const extentPad = 2 * thickness + cylDef.radius / 100;
    const axialMid = (extentBox.minCorner[2] + extentBox.maxCorner[2]) / 2;
    const jogPoint = surfacePointAtReference + axialMid * axisDirection;
    const jogFoot = project(axisLine, jogPoint);

    // Moving side and jog direction.
    var towardMoving = normalize(cross(wallNormalAtJog, referenceLine.direction));
    if (definition.holdOtherSide)
    {
        towardMoving = -towardMoving;
    }
    const jogSign = definition.oppositeAngle ? -1 : 1;
    const radialDelta = jogSign * normalSign; // +1 grows the radius, -1 shrinks it

    // ── Scalars: offset distance, radii, riser landing ──────────────────────────────────
    var offsetDistance = (definition.offsetType == JogOffsetBoundingType.BLIND) ? definition.bendOffset
        : thickness * definition.thicknessFactor;
    if (definition.bendOffsetAnchor == JogOffsetAnchor.INSIDE)
    {
        offsetDistance += thickness;
    }
    else if (definition.bendOffsetAnchor == JogOffsetAnchor.OUTSIDE)
    {
        offsetDistance -= thickness;
    }
    if (offsetDistance <= TOLERANCE.zeroLength * meter)
    {
        throw regenError("The jog offset resolves to zero or negative; increase the offset or change the anchor.", ["bendOffset"]);
    }
    const offsetRadius = cylDef.radius + radialDelta * offsetDistance;
    if (offsetRadius < TOLERANCE.zeroLength * meter)
    {
        throw regenError("The jog offset exceeds the wall radius; the offset wall would be inside out.", ["bendOffset"]);
    }

    const bendAngle = definition.bendAngle;
    // Riser direction in the plane perpendicular to the axis: leave the wall tangent by the
    // bend angle, climbing toward the offset side.
    const riserDirection = cos(bendAngle) * towardMoving + sin(bendAngle) * (jogSign * wallNormalAtJog);
    // Riser span to the offset cylinder: |r*radialAtJog + a*riserDirection| = offsetRadius.
    const linearCoefficient = cylDef.radius * jogSign * normalSign * sin(bendAngle);
    const discriminant = linearCoefficient ^ 2 + (offsetRadius ^ 2 - cylDef.radius ^ 2);
    if (discriminant < TOLERANCE.zeroLength * meter ^ 2)
    {
        throw regenError("The riser cannot reach the offset wall at this bend angle; increase the bend angle.", ["bendAngle"]);
    }
    // Two intersections with the offset cylinder; outward jogs have one positive root, and
    // inward jogs take the nearer of two positive roots.
    var riserSpan;
    if (radialDelta > 0)
    {
        riserSpan = -linearCoefficient + sqrt(discriminant);
    }
    else
    {
        riserSpan = -linearCoefficient - sqrt(discriminant);
    }
    if (riserSpan < TOLERANCE.zeroLength * meter)
    {
        throw regenError("The riser span resolved to zero; the jog is degenerate at these inputs.", ["bendAngle"]);
    }
    const landingPoint = jogPoint + riserSpan * riserDirection;
    const landingFoot = project(axisLine, landingPoint);
    const radialAtLanding = normalize(landingPoint - landingFoot);
    // Signed rotation from the jog ruling to the landing ruling about the axis.
    const landingAngle = atan2(dot(cross(radialAtJog, radialAtLanding), axisDirection), dot(radialAtJog, radialAtLanding));

    // ── Split the wall at the jog ruling and identify the moving side ───────────────────
    const splitEdgeTrack = buildRadialSplit(context, id + "jogSplit", masterFaceQ, surfacePointAtReference, radialAtJog, axisDirection,
        extentBox.minCorner[2] - extentPad, extentBox.maxCorner[2] + extentPad, extentPad);
    const jogEdgeQ = qEntityFilter(splitEdgeTrack, EntityType.EDGE);
    if (isQueryEmpty(context, jogEdgeQ))
    {
        throw regenError("The jog line does not cross the selected wall.", ["bendReference"]);
    }

    const testRotation = rotationAround(axisLine, landingAngle / 100);
    const movingProbePoint = jogFoot + (testRotation.linear * radialAtJog) * cylDef.radius;
    const splitFaces = qAdjacent(jogEdgeQ, AdjacencyType.EDGE, EntityType.FACE);
    const movingFaces = evaluateQuery(context, qContainsPoint(splitFaces, movingProbePoint));
    if (size(movingFaces) != 1)
    {
        throw regenError("Could not identify the moving side of the wall after the split.", ["bendReference"]);
    }
    const movingFace = movingFaces[0];
    const attachedFaces = qSubtraction(qAdjacent(movingFace, AdjacencyType.EDGE, EntityType.FACE), splitFaces);
    if (!isQueryEmpty(context, attachedFaces))
    {
        throw regenError("The moving side of the wall has other walls attached; JigJog currently requires a free-standing moving side.", ["face"]);
    }

    // The fixed side, captured and tracked BEFORE the destructive steps below. The master
    // body is derived from this face afterwards: an edge-based anchor cannot distinguish the
    // fixed side's jog edge from the copy the surface extraction inherits.
    const fixedFaces = evaluateQuery(context, qSubtraction(splitFaces, movingFace));
    if (size(fixedFaces) != 1)
    {
        throw regenError("Could not identify the fixed side of the wall after the split.", ["bendReference"]);
    }
    const fixedFaceTrackQ = qUnion([fixedFaces[0], startTracking(context, fixedFaces[0])]);

    // ── Offset copy of the moving portion, trimmed at the riser landing ─────────────────
    opExtractSurface(context, id + "endWall", {
                "faces" : movingFace,
                "offset" : radialDelta * normalSign * offsetDistance,
                "useFacesAroundToTrimOffset" : false
            });
    const endWallBodyQ = qCreatedBy(id + "endWall", EntityType.BODY);
    removeAttributes(context, { "entities" : qOwnedByBody(endWallBodyQ), "attributePattern" : asSMAttribute({}) });

    // The moving portion goes before the weld: with it still present, the fixed wall, the
    // moving wall, and the riser would all meet along the jog edge, and a sheet union cannot
    // produce that non-manifold edge.
    opDeleteFace(context, id + "detach", {
                "deleteFaces" : qSubtraction(movingFace, qOwnedByBody(endWallBodyQ, EntityType.FACE)),
                "includeFillet" : false,
                "capVoid" : false,
                "leaveOpen" : true
            });
    const liveMasterBodyQ = qOwnerBody(qEntityFilter(fixedFaceTrackQ, EntityType.FACE));
    const fixedJogEdgeQ = qOwnedByBody(qEntityFilter(jogEdgeQ, EntityType.EDGE), liveMasterBodyQ);
    if (isQueryEmpty(context, fixedJogEdgeQ))
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_BEND_NO_BEND_LINE, ["bendReference"]);
    }

    const landingSurfacePoint = landingFoot + radialAtLanding * offsetRadius;
    const endExtentBox = evBox3d(context, {
                "topology" : qOwnedByBody(endWallBodyQ, EntityType.FACE),
                "cSys" : coordSystem(landingSurfacePoint, radialAtLanding, axisDirection)
            });
    const trimEdgeTrack = buildRadialSplit(context, id + "trimSplit", qOwnedByBody(endWallBodyQ, EntityType.FACE),
        landingSurfacePoint, radialAtLanding, axisDirection,
        endExtentBox.minCorner[2] - extentPad, endExtentBox.maxCorner[2] + extentPad, extentPad);
    const landingEdgeQ = qEntityFilter(trimEdgeTrack, EntityType.EDGE);
    if (isQueryEmpty(context, landingEdgeQ))
    {
        throw regenError("The riser landing falls outside the moving wall; reduce the jog offset or increase the bend angle.", ["bendOffset"]);
    }
    const sliverRotation = rotationAround(axisLine, landingAngle / 2);
    const sliverProbePoint = jogFoot + (sliverRotation.linear * radialAtJog) * offsetRadius;
    const sliverFaces = evaluateQuery(context, qContainsPoint(qOwnedByBody(endWallBodyQ, EntityType.FACE), sliverProbePoint));
    if (size(sliverFaces) != 1)
    {
        throw regenError("Could not identify the trimmed strip of the offset wall.", ["bendOffset"]);
    }
    opDeleteFace(context, id + "trimEnd", {
                "deleteFaces" : qUnion([sliverFaces[0]]),
                "includeFillet" : false,
                "capVoid" : false,
                "leaveOpen" : true
            });
    // Orientation consistency: the end wall's normal field must keep the master's radial
    // sense, or the welded shell is non-orientable and the union refuses to sew.
    const endWallFaceList = evaluateQuery(context, qOwnedByBody(endWallBodyQ, EntityType.FACE));
    if (size(endWallFaceList) == 0)
    {
        throw regenError("The offset wall vanished while trimming at the riser landing.", ["bendOffset"]);
    }
    const endNormalActual = evFaceTangentPlane(context, {
                    "face" : endWallFaceList[0],
                    "parameter" : vector(0.5, 0.5)
                });
    const endRadialAtProbe = normalize(endNormalActual.origin - project(axisLine, endNormalActual.origin));
    if (dot(endNormalActual.normal, endRadialAtProbe) * normalSign < 0)
    {
        opFlipOrientation(context, id + "orientEndWall", { "entities" : endWallBodyQ });
    }
    // A flip can replace the body, so every query from here on admits both creators.
    const endWallBodyLiveQ = qUnion([endWallBodyQ, qCreatedBy(id + "orientEndWall", EntityType.BODY)]);

    const endWallFacesQ = qOwnedByBody(endWallBodyLiveQ, EntityType.FACE);
    setAttribute(context, {
                "entities" : endWallFacesQ,
                "attribute" : makeSMWallAttribute(toAttributeId(id + "endWallAttribute"))
            });

    // ── Planar riser from the jog edge to the landing edge ──────────────────────────────
    opExtrude(context, id + "riser", {
                "entities" : fixedJogEdgeQ,
                "direction" : riserDirection,
                "endBound" : BoundingType.BLIND,
                "endDepth" : riserSpan
            });
    const riserBodyQ = qCreatedBy(id + "riser", EntityType.BODY);
    const riserFaceQ = qCreatedBy(id + "riser", EntityType.FACE);
    // Orientation consistency across the jog edge: the wall normal carried through the same
    // in-plane rotation that took the tangent to the riser direction.
    const expectedRiserNormal = cos(bendAngle) * wallNormalAtJog - jogSign * sin(bendAngle) * towardMoving;
    const actualRiserNormal = evFaceTangentPlane(context, { "face" : riserFaceQ, "parameter" : vector(0.5, 0.5) }).normal;
    if (dot(actualRiserNormal, expectedRiserNormal) < 0)
    {
        opFlipOrientation(context, id + "orientRiser", { "entities" : riserBodyQ });
    }
    // A flip can replace the body, so every query from here on admits both creators.
    const riserBodyLiveQ = qUnion([riserBodyQ, qCreatedBy(id + "orientRiser", EntityType.BODY)]);
    const riserFaceLiveQ = qUnion([riserFaceQ, qCreatedBy(id + "orientRiser", EntityType.FACE)]);
    setAttribute(context, {
                "entities" : riserFaceLiveQ,
                "attribute" : makeSMWallAttribute(toAttributeId(id + "riserAttribute"))
            });

    // ── Weld, mark the bends, rebuild ────────────────────────────────────────────────────
    // Robust queries taken before the merge: the riser and end wall BODIES are consumed by
    // the union, so anything body-anchored dies there.
    const jogEdgeRobustQ = qUnion([fixedJogEdgeQ, startTracking(context, fixedJogEdgeQ)]);
    const landingEdgeRobustQ = qUnion([landingEdgeQ, startTracking(context, landingEdgeQ)]);
    const riserFaceRobustQ = qUnion([riserFaceLiveQ, startTracking(context, riserFaceLiveQ)]);
    const endWallFacesRobustQ = qUnion([endWallFacesQ, startTracking(context, endWallFacesQ)]);

    // One union over the three sheets, each resolved to a concrete body list first — the
    // form std's composeModelSurfaces uses after its own delete-face split.
    const masterBodies = evaluateQuery(context, liveMasterBodyQ);
    const riserBodies = evaluateQuery(context, riserBodyLiveQ);
    const endBodies = evaluateQuery(context, endWallBodyLiveQ);
    // Distinct enums so a failure names which of the three weld tools did not resolve to a
    // single body; a throw's enum is the only diagnostic that survives the rollback.
    if (size(masterBodies) != 1)
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_BEND_NO_FACE, ["face"]);
    }
    if (size(riserBodies) != 1)
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_BEND_BAD_BEND_LINE, ["face"]);
    }
    if (size(endBodies) != 1)
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_BEND_IMPRINT_FAILED, ["face"]);
    }
    const weldTools = concatenateArrays([masterBodies, riserBodies, endBodies]);

    if (JIGJOG_STOP_BEFORE_WELD)
    {
        return;
    }

    // Sequential two-body welds through the sheet metal system's own merge (the call behind
    // Flange), which runs the allowSheets union, verifies no body was gained or face split,
    // and creates the bend attribute on the tracked seam edge. Distinct error enums name the
    // seam: FLANGE_FAIL is the riser seam at the jog ruling, ROLL_FAILED the end-wall seam.
    // The seam bends are applied afterwards from the welded topology, so no bend edges are
    // handed to the merges: an edge-level tracking query does not survive a union as a single
    // entity, while the tracked FACES do and their shared edge is unambiguous.
    var attributeIdCounter = new box(0);
    mergeSheetMetal(context, id + "weldRiser", {
                "topLevelId" : id,
                "surfacesToAdd" : riserBodies[0],
                "originalSurfaces" : masterBodies[0],
                "bendRadius" : bendRadius,
                "attributeIdCounter" : attributeIdCounter,
                "error" : ErrorStringEnum.SHEET_METAL_FLANGE_FAIL,
                "errorParameters" : ["face"]
            });
    mergeSheetMetal(context, id + "weldEnd", {
                "topLevelId" : id,
                "surfacesToAdd" : endBodies[0],
                "originalSurfaces" : qOwnerBody(qEntityFilter(fixedFaceTrackQ, EntityType.FACE)),
                "bendRadius" : bendRadius,
                "attributeIdCounter" : attributeIdCounter,
                "error" : ErrorStringEnum.SHEET_METAL_BEND_ROLL_FAILED,
                "errorParameters" : ["face"]
            });


    // The merges create a bend attribute on each tracked seam edge only when the edge's bend
    // angle resolves; when it does not they leave the seam bare, and the rebuild then treats
    // it as a free boundary and splits the wall into separate parts. Require both.
    // Each seam is the edge shared by the two walls that meet there, read off the welded
    // body through the tracked faces.
    const fixedWallLiveQ = qEntityFilter(fixedFaceTrackQ, EntityType.FACE);
    const riserWallLiveQ = qEntityFilter(riserFaceRobustQ, EntityType.FACE);
    const endWallLiveQ = qEntityFilter(endWallFacesRobustQ, EntityType.FACE);
    const weldedJogEdgeQ = qIntersection([qAdjacent(fixedWallLiveQ, AdjacencyType.EDGE, EntityType.EDGE),
                qAdjacent(riserWallLiveQ, AdjacencyType.EDGE, EntityType.EDGE)]);
    const weldedLandingEdgeQ = qIntersection([qAdjacent(riserWallLiveQ, AdjacencyType.EDGE, EntityType.EDGE),
                qAdjacent(endWallLiveQ, AdjacencyType.EDGE, EntityType.EDGE)]);
    requireBendAtSeam(context, id + "jogSeamBend", weldedJogEdgeQ, bendRadius,
        toAttributeId(id + "jogBend"), ErrorStringEnum.SHEET_METAL_BEND_LINE_PERPENDICULAR_TO_FACE, "bendAngle");
    requireBendAtSeam(context, id + "landingSeamBend", weldedLandingEdgeQ, bendRadius,
        toAttributeId(id + "landingBend"), ErrorStringEnum.SHEET_METAL_JOG_BLIND_OUTSIDE, "bendOffset");

    if (!definition.useDefaultKFactor)
    {
        applyKFactorOverride(context, id, qUnion([weldedJogEdgeQ, weldedLandingEdgeQ]), definition.kFactor);
    }

    const liveMasterAfterWeld = qOwnerBody(weldedJogEdgeQ);
    const toUpdate = assignSMAttributesToNewOrSplitEntities(context, liveMasterAfterWeld, initialData, id);
    updateSheetMetalGeometry(context, id, {
                "entities" : qUnion([toUpdate.modifiedEntities, riserFaceRobustQ, endWallFacesRobustQ, jogEdgeRobustQ, landingEdgeRobustQ, associatedChanges]),
                "deletedAttributes" : toUpdate.deletedAttributes,
                "associatedChanges" : associatedChanges
            });
}

/**
 * Splits the given faces along the ruling through `surfacePoint`: a two-point wire spanning
 * the axial range, extruded a little way along the radial direction into a bounded tool that
 * crosses the surface at exactly one ruling. Returns the tracking query whose edges are the
 * imprinted split edges; the tool bodies are deleted.
 */
function buildRadialSplit(context is Context, id is Id, faceTargets is Query, surfacePoint is Vector,
    radialDirection is Vector, axisDirection is Vector, axialStart is ValueWithUnits, axialEnd is ValueWithUnits,
    radialPad is ValueWithUnits) returns Query
{
    opFitSpline(context, id + "wire", {
                "points" : [surfacePoint + axialStart * axisDirection,
                        surfacePoint + axialEnd * axisDirection]
            });
    opExtrude(context, id + "tool", {
                "entities" : qCreatedBy(id + "wire", EntityType.EDGE),
                "direction" : radialDirection,
                "endBound" : BoundingType.BLIND,
                "endDepth" : radialPad,
                "startBound" : BoundingType.BLIND,
                "isStartBoundOpposite" : true,
                "startDepth" : radialPad
            });
    const splitTrack = startTracking(context, {
                "subquery" : qCreatedBy(id + "tool", EntityType.FACE),
                "trackPartialDependency" : true
            });
    opSplitFace(context, id + "split", {
                "faceTargets" : faceTargets,
                "faceTools" : qCreatedBy(id + "tool", EntityType.FACE),
                "extendToCompletion" : true
            });
    opDeleteBodies(context, id + "cleanup", {
                "entities" : qUnion([qCreatedBy(id + "wire", EntityType.BODY), qCreatedBy(id + "tool", EntityType.BODY)])
            });
    return splitTrack;
}

/**
 * Ensures `seamEdge` carries a BEND joint attribute, creating one if the weld did not. A
 * seam left bare is not a recoverable state — the sheet metal rebuild reads it as a free
 * boundary and splits the wall into separate parts — so an unresolvable bend angle throws
 * with the caller's error rather than regenerating wrong geometry.
 */
function requireBendAtSeam(context is Context, id is Id, seamEdge is Query, bendRadius is ValueWithUnits,
    attributeId is string, failure is ErrorStringEnum, parameterName is string)
{
    const existing = try silent(getJointAttribute(context, seamEdge));
    if (existing != undefined && existing.jointType != undefined && existing.jointType.value == SMJointType.BEND)
    {
        return;
    }
    const edges = evaluateQuery(context, seamEdge);
    if (size(edges) != 1)
    {
        // Distinct from the caller's failure so a bad seam query is never mistaken for an
        // unresolvable bend angle.
        throw regenError(ErrorStringEnum.SHEET_METAL_BEND_NO_BEND_LINE, [parameterName]);
    }
    if (size(evaluateQuery(context, qAdjacent(seamEdge, AdjacencyType.EDGE, EntityType.FACE))) != 2)
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_BOTH_SIDES_CONNECTED, [parameterName]);
    }
    const bendAttribute = createBendAttribute(context, id, seamEdge, attributeId, bendRadius, false, false);
    if (bendAttribute == undefined)
    {
        throw regenError(failure, [parameterName]);
    }
    setAttribute(context, { "entities" : seamEdge, "attribute" : bendAttribute });
}

/**
 * Rewrites the k-factor field on the joint attributes of the given bend edges so the flat
 * pattern uses the feature's override instead of the model default. Mirrors the field shape
 * sheetMetalJoint.fs writes.
 */
function applyKFactorOverride(context is Context, id is Id, bendEdges is Query, kFactor is number)
{
    for (var edge in evaluateQuery(context, qEntityFilter(bendEdges, EntityType.EDGE)))
    {
        var jointAttribute = try silent(getJointAttribute(context, edge));
        if (jointAttribute == undefined || jointAttribute.jointType == undefined ||
            jointAttribute.jointType.value != SMJointType.BEND)
        {
            continue;
        }
        jointAttribute['k-factor'] = {
                "value" : kFactor,
                "canBeEdited" : true,
                "controllingFeatureId" : jointAttribute.attributeId,
                "parameterIdInFeature" : "kFactor",
                "defaultIdInFeature" : "useDefaultKFactor"
            };
        setAttribute(context, { "entities" : edge, "attribute" : jointAttribute });
    }
}

/**
 * @internal
 * Editing logic. Planar picks get the std jog editing logic (face auto-pick from the bend
 * line's sketch plane, bend-angle clamping to keep the requested offset reachable); curved
 * picks pass through unchanged until the curved pipeline's own clamping lands.
 */
export function onJigJogChange(context is Context, id is Id, oldDefinition is map, definition is map, isCreating is boolean, specifiedParameters is map, hiddenBodies is Query) returns map
{
    var masterIsCurved = false;
    const masterFaces = try silent(evaluateQuery(context, qEntityFilter(qUnion(getSMDefinitionEntities(context, definition.face, EntityType.FACE)), EntityType.FACE)));
    if (masterFaces != undefined && size(masterFaces) == 1 &&
        try silent(evPlane(context, { "face" : masterFaces[0] })) == undefined)
    {
        masterIsCurved = true;
    }
    if (masterIsCurved)
    {
        return definition;
    }
    return onJogChange(context, id, oldDefinition, definition, isCreating, specifiedParameters, hiddenBodies);
}
