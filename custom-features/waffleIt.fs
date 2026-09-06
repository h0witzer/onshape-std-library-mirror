// Waffle It slices a solid into sheets of one material thickness for laser cutting, in the manner of the retired
// 123D Make. Modes: Pancake (layers stacked along the frame Z axis), Waffle (two vertical families of interlocked
// slabs with half-depth cross slots), Honeycomb (three vertical families at 60 degrees, offset so that no three
// slabs meet), Pie (half-ribs radiating from the frame Z axis, each trimmed to its own wedge, with cross discs
// perpendicular to the axis), and Banana (slabs perpendicular to a curve, trimmed against their neighbors inside
// bends, with cross layers perpendicular to frame Z). Every mode feeds one pipeline: slab placement, trimming to
// the body, neighbor trimming, cross slots, normalization to full-thickness material, and an optional sheet metal
// conversion. Design, derivations and the verification plan: docs/specs/WAFFLE_IT_SPEC.md
//
// Inputs:
//  - slicingMode : SlicingMode selecting how the slice planes are generated
//  - selectedBody : the solid body to slice
//  - radialSliceCount : number of planes through the reference frame Z axis, spread over 180 degrees (Pie)
//  - curveEdges, curveSpacing : the path and the arc-length spacing of slices along it (Banana)
//  - crossMembers : add a family of slabs perpendicular to frame Z that the ribs or curve slabs slot into (Pie, Banana)
//  - planeSpacing : distance between parallel slice planes, including the cross members
//  - matThick : material thickness, which is both the slab thickness and the sheet metal thickness
//  - defRefFrame, referenceFrame : optional mate connector defining the slicing frame; the world frame otherwise
//  - cutCrossSlots : cut half-depth slots where slabs of different families cross
//  - normalizeGeometry, normalizationMethod : reduce every slab to material spanning the full thickness, either by
//    the exact complement outline or by the faster intersection of the two cap regions
//  - outputSheetMetal, bendRadius, kFactor, minimalClearance : convert the slabs to sheet metal parts
//  - deleteInputBody : delete the sliced body afterwards
//
// STATUS 2026-09-05: refactored from the two-direction-only version. The mode generators, the single-pattern slab
// placement, the box-based cross-slot tools and the complement-outline normalization are new and awaiting live
// verification against the checks in the spec.
FeatureScript 3070;
import(path : "onshape/std/common.fs", version : "3070.0");
import(path : "onshape/std/attributes.fs", version : "3070.0");
import(path : "onshape/std/box.fs", version : "3070.0");
import(path : "onshape/std/containers.fs", version : "3070.0");
import(path : "onshape/std/context.fs", version : "3070.0");
import(path : "onshape/std/coordSystem.fs", version : "3070.0");
import(path : "onshape/std/curveGeometry.fs", version : "3070.0");
import(path : "onshape/std/error.fs", version : "3070.0");
import(path : "onshape/std/evaluate.fs", version : "3070.0");
import(path : "onshape/std/feature.fs", version : "3070.0");
import(path : "onshape/std/geomOperations.fs", version : "3070.0");
import(path : "onshape/std/math.fs", version : "3070.0");
import(path : "onshape/std/matrix.fs", version : "3070.0");
import(path : "onshape/std/path.fs", version : "3070.0");
import(path : "onshape/std/primitives.fs", version : "3070.0");
import(path : "onshape/std/query.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalAttribute.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalUtils.fs", version : "3070.0");
import(path : "onshape/std/sketch.fs", version : "3070.0");
import(path : "onshape/std/splitoperationkeeptype.gen.fs", version : "3070.0");
import(path : "onshape/std/surfaceGeometry.fs", version : "3070.0");
import(path : "onshape/std/transform.fs", version : "3070.0");
import(path : "onshape/std/units.fs", version : "3070.0");
import(path : "onshape/std/valueBounds.fs", version : "3070.0");
import(path : "onshape/std/vector.fs", version : "3070.0");

// How the slice planes are generated. Waffle is listed first so that it is the default for new features and for
// instances created before the mode existed.
export enum SlicingMode
{
    annotation { "Name" : "Waffle" }
    WAFFLE,
    annotation { "Name" : "Honeycomb" }
    HONEYCOMB,
    annotation { "Name" : "Pancake" }
    PANCAKE,
    annotation { "Name" : "Pie" }
    PIE,
    annotation { "Name" : "Banana" }
    BANANA
}

// How a slab is reduced to the material that spans the full thickness: the exact complement outline or the faster
// intersection of the two cap regions.
export enum NormalizationMethod
{
    annotation { "Name" : "Exact" }
    EXACT,
    annotation { "Name" : "Fast" }
    FAST
}

const START_CAP_ATTRIBUTE = "waffleItStartCap";
const END_CAP_ATTRIBUTE = "waffleItEndCap";
// Body attribute carried by every helper body (tool boxes, cells, prisms, planes, outlines). Slab queries follow the
// seed faces by descent, and a helper built from a slab face descends from it too, so helpers are excluded by tag.
const HELPER_ATTRIBUTE = "waffleItHelper";

// Slot tools reach this fraction of the thickness past a cell along the slot direction and along the slab's own
// normal, so that no tool face is coincident with a slab face.
const SLOT_TOOL_MARGIN_FACTOR = 0.05;
// Complement boxes extend this many thicknesses past the slab footprint so that the complement always has a rim.
const COMPLEMENT_FOOTPRINT_MARGIN_FACTOR = 1.0;
// Normalization tools extend this many thicknesses to either side of the cap plane they are built from.
const NORMALIZATION_TOOL_REACH_FACTOR = 1.5;
// Parallel slabs are normalized in one batch only when the spacing keeps one slab's tools clear of its neighbors.
const NORMALIZATION_BATCH_SPACING_FACTOR = 2.5;

const RADIAL_SLICE_COUNT_BOUNDS = { (unitless) : [1, 6, 360] } as IntegerBoundSpec;

annotation { "Feature Type Name" : "Waffle It" }
export const sheetMetalStart = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        annotation { "Name" : "Slicing mode", "UIHint" : UIHint.SHOW_LABEL }
        definition.slicingMode is SlicingMode;

        annotation { "Name" : "Body", "Filter" : EntityType.BODY && BodyType.SOLID, "MaxNumberOfPicks" : 1 }
        definition.selectedBody is Query;

        if (definition.slicingMode == SlicingMode.PIE)
        {
            annotation { "Name" : "Slice count" }
            isInteger(definition.radialSliceCount, RADIAL_SLICE_COUNT_BOUNDS);
        }

        if (definition.slicingMode == SlicingMode.BANANA)
        {
            annotation { "Name" : "Curve", "Filter" : EntityType.EDGE }
            definition.curveEdges is Query;

            annotation { "Name" : "Slice spacing along the curve" }
            isLength(definition.curveSpacing, LENGTH_BOUNDS);
        }

        if (definition.slicingMode == SlicingMode.PIE || definition.slicingMode == SlicingMode.BANANA)
        {
            annotation { "Name" : "Cross members", "Default" : true }
            definition.crossMembers is boolean;
        }

        if (definition.slicingMode == SlicingMode.WAFFLE ||
            definition.slicingMode == SlicingMode.HONEYCOMB ||
            definition.slicingMode == SlicingMode.PANCAKE ||
            ((definition.slicingMode == SlicingMode.PIE || definition.slicingMode == SlicingMode.BANANA) && definition.crossMembers))
        {
            annotation { "Name" : "Plane spacing" }
            isLength(definition.planeSpacing, LENGTH_BOUNDS);
        }

        annotation { "Name" : "Material thickness" }
        isLength(definition.matThick, LENGTH_BOUNDS);

        annotation { "Name" : "Define reference frame" }
        definition.defRefFrame is boolean;

        if (definition.defRefFrame)
        {
            annotation { "Name" : "Reference frame", "Filter" : BodyType.MATE_CONNECTOR, "MaxNumberOfPicks" : 1 }
            definition.referenceFrame is Query;
        }

        if (definition.slicingMode == SlicingMode.WAFFLE ||
            definition.slicingMode == SlicingMode.HONEYCOMB ||
            ((definition.slicingMode == SlicingMode.PIE || definition.slicingMode == SlicingMode.BANANA) && definition.crossMembers))
        {
            annotation { "Name" : "Cut cross slots", "Default" : true }
            definition.cutCrossSlots is boolean;
        }

        annotation { "Name" : "Normalize geometry", "Default" : true }
        definition.normalizeGeometry is boolean;

        if (definition.normalizeGeometry)
        {
            annotation { "Name" : "Normalization method", "UIHint" : UIHint.SHOW_LABEL }
            definition.normalizationMethod is NormalizationMethod;
        }

        annotation { "Name" : "Output as sheet metal" }
        definition.outputSheetMetal is boolean;

        if (definition.outputSheetMetal)
        {
            annotation { "Name" : "Bend radius" }
            isLength(definition.bendRadius, SM_BEND_RADIUS_BOUNDS);

            annotation { "Name" : "K factor" }
            isReal(definition.kFactor, K_FACTOR_BOUNDS);

            annotation { "Name" : "Minimal clearance" }
            isLength(definition.minimalClearance, SM_MINIMAL_CLEARANCE_BOUNDS);
        }

        annotation { "Name" : "Delete input body" }
        definition.deleteInputBody is boolean;
    }
    {
        const nextOperationId = operationIdGenerator(id);
        const materialThickness = definition.matThick;

        var referenceFrame = WORLD_COORD_SYSTEM;
        if (definition.defRefFrame)
        {
            referenceFrame = evMateConnector(context, { "mateConnector" : definition.referenceFrame });
        }

        const bodyExtent = measureBodyExtent(context, definition.selectedBody);
        var sliceSets = generateSliceSets(context, definition, referenceFrame, bodyExtent);

        var planeCount = 0;
        for (var sliceSet in sliceSets)
        {
            planeCount += size(sliceSet.planes);
        }
        if (planeCount == 0)
        {
            throw regenError("No slice plane crosses the body. Reduce the spacing or move the reference frame.");
        }

        sliceSets = placeSlabs(context, nextOperationId, sliceSets, bodyExtent, materialThickness);
        trimSlabsToBody(context, nextOperationId, sliceSets, definition.selectedBody);
        // Without normalization the slabs are the raw material the body occupies, including pieces thinner than
        // the sheet at its extremes; normalization is the switch that demands full-thickness pieces.
        if (definition.normalizeGeometry)
        {
            deleteSlabPiecesWithoutBothCaps(context, nextOperationId, sliceSets);
        }

        // Ribs meet at the axis and curve slabs meet inside bends; each such set partitions its own crossings.
        for (var sliceSet in sliceSets)
        {
            if (sliceSet.trimNeighbors == true)
            {
                resolveNeighborOverlaps(context, nextOperationId, sliceSet);
            }
        }

        const cutSlots = definition.cutCrossSlots == true && size(sliceSets) > 1;
        const normalizeExactly = definition.normalizeGeometry && definition.normalizationMethod == NormalizationMethod.EXACT;
        var unitCube = qNothing();
        if (cutSlots || normalizeExactly)
        {
            unitCube = createUnitCube(context, nextOperationId);
        }

        if (cutSlots)
        {
            cutCrossSlotsBetweenSets(context, nextOperationId, sliceSets, unitCube, materialThickness);
        }

        if (definition.normalizeGeometry)
        {
            normalizeSlabs(context, id, nextOperationId, sliceSets, unitCube, materialThickness, definition.normalizationMethod);
        }

        if (cutSlots || normalizeExactly)
        {
            deleteBodiesIfAny(context, nextOperationId("deleteUnitCube"), unitCube);
        }

        const allSlabs = allSlabBodies(sliceSets);
        if (isQueryEmpty(context, allSlabs))
        {
            throw regenError("Every slice was removed. Check the material thickness against the body.");
        }

        if (definition.outputSheetMetal)
        {
            convertSlabsToSheetMetal(context, id, nextOperationId, allSlabs, definition);
        }

        if (definition.deleteInputBody)
        {
            opDeleteBodies(context, nextOperationId("deleteInputBody"), { "entities" : definition.selectedBody });
        }
    }, {
            "slicingMode" : SlicingMode.WAFFLE,
            "crossMembers" : true,
            "cutCrossSlots" : true,
            "normalizationMethod" : NormalizationMethod.EXACT
        });

// ---------------------------------------------------------------------------------------------------------------
// Operation ids
// ---------------------------------------------------------------------------------------------------------------

// Returns a function that produces operation ids under `featureId`. Every id carries an unstable component ahead
// of its label, so each operation sits under its own parent and no parent id recurs later in the operation
// history. The label only makes the history readable.
// Inputs:
//  - featureId : the feature's Id
// Returns: function(label is string) returns Id
function operationIdGenerator(featureId is Id) returns function
{
    var operationCounter = new box(0);
    return function(label is string) returns Id
        {
            const operationId = featureId + unstableIdComponent(operationCounter[]) + label;
            operationCounter[] += 1;
            return operationId;
        };
}

// Deletes the bodies a query resolves to, and does nothing when it resolves to none, so that a helper an earlier
// operation already consumed does not fail the feature.
// Inputs:
//  - operationId : id for the delete
//  - bodies : the bodies to delete
function deleteBodiesIfAny(context is Context, operationId is Id, bodies is Query)
{
    if (!isQueryEmpty(context, bodies))
    {
        opDeleteBodies(context, operationId, { "entities" : bodies });
    }
}

// Tags helper bodies so that slab queries exclude them. Pattern instances of a tagged body inherit the tag.
// Inputs:
//  - bodies : the helper bodies
function markAsHelper(context is Context, bodies is Query)
{
    if (!isQueryEmpty(context, bodies))
    {
        setAttribute(context, { "entities" : bodies, "name" : HELPER_ATTRIBUTE, "attribute" : true });
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Slice set generation
// ---------------------------------------------------------------------------------------------------------------

// World-space center and bounding radius of the body. Every slab is a square of half-side radius plus one
// thickness, centered on the projection of this center onto its plane, so any plane section of the body fits.
// Inputs:
//  - body : the body to slice
// Returns: { center : Vector, radius : ValueWithUnits }
function measureBodyExtent(context is Context, body is Query) returns map
{
    const worldBox = evBox3d(context, { "topology" : body, "tight" : true });
    return { "center" : box3dCenter(worldBox), "radius" : box3dDiagonalLength(worldBox) / 2 };
}

// Builds the slice sets for the chosen mode. A slice set is a family of slab mid-planes with shared metadata:
//  - label : string used in pattern instance names
//  - isParallel : true when every plane shares one normal, which permits batched operations
//  - normal : the shared unit normal in world coordinates (parallel sets only)
//  - spacing : the distance between neighboring planes (parallel sets only)
//  - planes : array of Plane; for full slabs the origin is the projection of the body center, for half slabs it
//    is the point on the axis the slab starts from and `x` points outward
//  - anchors : array of points, one per plane, each on its own slab's side of any bisector with a neighbor
//  - halfSlab : true when slabs cover only the positive x side of their plane (Pie ribs)
//  - reach : how far a half slab must extend from its origin to cover the body
//  - trimNeighbors, cyclicNeighbors : whether consecutive slabs are trimmed against each other, and whether the
//    last neighbors the first
//  - slotDirectionForSlab : function(Plane) giving the slot direction against a parallel family, or undefined
//  - slabs : filled by placeSlabs, one { query, plane, anchor } per slab
// Inputs:
//  - definition : the feature definition
//  - referenceFrame : the slicing frame
//  - bodyExtent : from measureBodyExtent
// Returns: array of slice sets
function generateSliceSets(context is Context, definition is map, referenceFrame is CoordSystem, bodyExtent is map) returns array
{
    const frameX = normalize(referenceFrame.xAxis);
    const frameZ = normalize(referenceFrame.zAxis);
    const noOffset = 0 * meter;
    if (definition.slicingMode == SlicingMode.PANCAKE)
    {
        return [parallelSliceSet(context, "Z", referenceFrame.origin, frameZ, definition.planeSpacing, noOffset, definition.selectedBody, bodyExtent)];
    }
    if (definition.slicingMode == SlicingMode.PIE || definition.slicingMode == SlicingMode.BANANA)
    {
        var sliceSets = [];
        if (definition.slicingMode == SlicingMode.PIE)
        {
            sliceSets = [pieRibSet(referenceFrame, definition.radialSliceCount, bodyExtent)];
        }
        else
        {
            sliceSets = [bananaSliceSet(context, definition.curveEdges, definition.curveSpacing, frameZ, bodyExtent)];
        }
        if (definition.crossMembers)
        {
            sliceSets = append(sliceSets, parallelSliceSet(context, "cross", referenceFrame.origin, frameZ, definition.planeSpacing, noOffset, definition.selectedBody, bodyExtent));
        }
        return sliceSets;
    }
    if (definition.slicingMode == SlicingMode.WAFFLE)
    {
        return [
                parallelSliceSet(context, "X", referenceFrame.origin, frameX, definition.planeSpacing, noOffset, definition.selectedBody, bodyExtent),
                parallelSliceSet(context, "Y", referenceFrame.origin, cross(frameZ, frameX), definition.planeSpacing, noOffset, definition.selectedBody, bodyExtent)
            ];
    }
    if (definition.slicingMode == SlicingMode.HONEYCOMB)
    {
        // Three vertical families with normals 60 degrees apart. The third family is offset by half a spacing: the
        // three normals satisfy first + third = second, so a common crossing of all three families exists only
        // when the offsets sum to a multiple of the spacing, and the half-spacing offset rules that out.
        const axis = line(referenceFrame.origin, frameZ);
        const secondNormal = normalize(rotationAround(axis, 60 * degree).linear * frameX);
        const thirdNormal = normalize(rotationAround(axis, 120 * degree).linear * frameX);
        return [
                parallelSliceSet(context, "A", referenceFrame.origin, frameX, definition.planeSpacing, noOffset, definition.selectedBody, bodyExtent),
                parallelSliceSet(context, "B", referenceFrame.origin, secondNormal, definition.planeSpacing, noOffset, definition.selectedBody, bodyExtent),
                parallelSliceSet(context, "C", referenceFrame.origin, thirdNormal, definition.planeSpacing, definition.planeSpacing / 2, definition.selectedBody, bodyExtent)
            ];
    }
    throw regenError("Unknown slicing mode.");
}

// Planes perpendicular to `normal` at depths `offset + k * planeSpacing` from `anchorOrigin`, for every integer k
// that lands inside the body's extent along the normal.
// Inputs:
//  - label : set label
//  - anchorOrigin : the point the depths are measured from, in world coordinates
//  - normal : unit slab normal in world coordinates
//  - planeSpacing : distance between planes
//  - offset : depth of the k = 0 plane from the anchor
//  - body : the body being sliced
//  - bodyExtent : from measureBodyExtent
// Returns: a parallel slice set
function parallelSliceSet(context is Context, label is string, anchorOrigin is Vector, normal is Vector, planeSpacing is ValueWithUnits, offset is ValueWithUnits, body is Query, bodyExtent is map) returns map
{
    const depthFrame = coordSystem(plane(anchorOrigin, normal));
    const depthBox = evBox3d(context, { "topology" : body, "cSys" : depthFrame, "tight" : true });
    const firstPlaneIndex = ceil((depthBox.minCorner[2] - offset) / planeSpacing);
    const lastPlaneIndex = floor((depthBox.maxCorner[2] - offset) / planeSpacing);
    var planes = [];
    for (var planeIndex = firstPlaneIndex; planeIndex <= lastPlaneIndex; planeIndex += 1)
    {
        const pointOnPlane = anchorOrigin + (offset + planeIndex * planeSpacing) * normal;
        planes = append(planes, slabMidPlane(pointOnPlane, normal, bodyExtent.center));
    }
    return {
            "label" : label,
            "isParallel" : true,
            "normal" : normal,
            "spacing" : planeSpacing,
            "planes" : planes,
            "halfSlab" : false,
            "trimNeighbors" : false,
            "slabs" : []
        };
}

// Half-ribs radiating from the frame Z axis: `planeCount` planes containing the axis, spread by equal angles over
// 180 degrees, each contributing two half-slabs that start at the axis and point in opposite directions. The
// half-ribs are ordered by angle around the axis with their normals rotating consistently, so consecutive entries
// are angular neighbors and the last neighbors the first. Against a parallel family the slot direction of a rib
// is its own outward direction.
// Inputs:
//  - referenceFrame : slicing frame; its Z axis is the radial axis
//  - planeCount : number of planes through the axis
//  - bodyExtent : from measureBodyExtent
// Returns: a non-parallel slice set of half slabs
function pieRibSet(referenceFrame is CoordSystem, planeCount is number, bodyExtent is map) returns map
{
    const frameZ = normalize(referenceFrame.zAxis);
    const axis = line(referenceFrame.origin, frameZ);
    const axisPoint = project(axis, bodyExtent.center);
    var planes = [];
    var anchors = [];
    for (var ribIndex = 0; ribIndex < 2 * planeCount; ribIndex += 1)
    {
        const rotation = rotationAround(axis, (ribIndex * 180 / planeCount) * degree);
        const normal = normalize(rotation.linear * referenceFrame.xAxis);
        const outward = normalize(cross(frameZ, normal));
        planes = append(planes, plane(axisPoint, normal, outward));
        anchors = append(anchors, axisPoint + bodyExtent.radius * outward);
    }
    return {
            "label" : "rib",
            "isParallel" : false,
            "planes" : planes,
            "anchors" : anchors,
            "halfSlab" : true,
            "reach" : bodyExtent.radius + norm(bodyExtent.center - axisPoint),
            "trimNeighbors" : true,
            "cyclicNeighbors" : true,
            "slotDirectionForSlab" : function(slabPlane is Plane)
                {
                    return slabPlane.x;
                },
            "slabs" : []
        };
}

// Planes perpendicular to a path at equal arc-length spacing from its start. On a closed path the final sample is
// dropped when it would coincide with the first. Consecutive slabs are neighbors for trimming, cyclically on a
// closed path. Against a parallel family the slot direction of a slab is sideways across the path, the cross
// product of the slab normal with the family normal.
// Inputs:
//  - curveEdges : edges forming one connected path
//  - curveSpacing : arc length between slices
//  - crossMemberNormal : unit normal of the cross member family
//  - bodyExtent : from measureBodyExtent
// Returns: a non-parallel slice set
function bananaSliceSet(context is Context, curveEdges is Query, curveSpacing is ValueWithUnits, crossMemberNormal is Vector, bodyExtent is map) returns map
{
    const curvePath = try(constructPath(context, curveEdges));
    if (curvePath == undefined)
    {
        throw regenError("The selected edges must form one connected path.", ["curveEdges"]);
    }
    const pathLength = evPathLength(context, curvePath);
    var sliceCount = floor(pathLength / curveSpacing) + 1;
    if (curvePath.closed && (sliceCount - 1) * curveSpacing > pathLength - TOLERANCE.zeroLength * meter)
    {
        sliceCount -= 1;
    }
    var parameters = makeArray(sliceCount);
    for (var sliceIndex = 0; sliceIndex < sliceCount; sliceIndex += 1)
    {
        parameters[sliceIndex] = min(1, (sliceIndex * curveSpacing) / pathLength);
    }
    const tangentLines = evPathTangentLines(context, curvePath, parameters).tangentLines;
    var planes = [];
    var anchors = [];
    for (var tangentLine in tangentLines)
    {
        planes = append(planes, slabMidPlane(tangentLine.origin, normalize(tangentLine.direction), bodyExtent.center));
        anchors = append(anchors, tangentLine.origin);
    }
    return {
            "label" : "curve",
            "isParallel" : false,
            "planes" : planes,
            "anchors" : anchors,
            "halfSlab" : false,
            "trimNeighbors" : true,
            "cyclicNeighbors" : curvePath.closed,
            "slotDirectionForSlab" : function(slabPlane is Plane)
                {
                    const sideways = cross(slabPlane.normal, crossMemberNormal);
                    if (norm(sideways) < TOLERANCE.zeroAngle)
                    {
                        return undefined;
                    }
                    return normalize(sideways);
                },
            "slabs" : []
        };
}

// Plane through `pointOnPlane` with the given normal, with its origin moved to the projection of the body center
// so that a slab square centered on the origin covers the whole section.
// Inputs:
//  - pointOnPlane : any point of the plane
//  - normal : unit normal
//  - bodyCenter : world-space center of the body
// Returns: Plane
function slabMidPlane(pointOnPlane is Vector, normal is Vector, bodyCenter is Vector) returns Plane
{
    const anchoredPlane = plane(pointOnPlane, normal);
    return plane(project(anchoredPlane, bodyCenter), anchoredPlane.normal, anchoredPlane.x);
}

// ---------------------------------------------------------------------------------------------------------------
// Slab placement and trimming
// ---------------------------------------------------------------------------------------------------------------

// Creates every slab of every set from one or two seed sheets and one pattern per seed. The full seed is a square
// of half-side radius plus one thickness centered on the world origin; the half seed covers only positive x out to
// the sets' reach plus one thickness. Both are extruded half a thickness to each side of the XY plane with both
// caps tagged. Each slab's transform carries its seed from the world origin onto its mid-plane. The per-slab
// queries are anchored on the pattern instance and on tracking of its faces, so they keep resolving to whatever
// the later booleans leave of the slab, restricted to solid bodies that are not tagged helpers.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - sliceSets : slice sets with their planes
//  - bodyExtent : from measureBodyExtent
//  - materialThickness : slab thickness
// Returns: the slice sets with `slabs` filled in
function placeSlabs(context is Context, nextOperationId is function, sliceSets is array, bodyExtent is map, materialThickness is ValueWithUnits) returns array
{
    var needsFullSeed = false;
    var halfReach = 0 * meter;
    for (var sliceSet in sliceSets)
    {
        if (sliceSet.halfSlab == true)
        {
            halfReach = max(halfReach, sliceSet.reach);
        }
        else
        {
            needsFullSeed = true;
        }
    }
    const halfSide = bodyExtent.radius + materialThickness;
    var seeds = {};
    if (needsFullSeed)
    {
        seeds.full = createSeedSlab(context, nextOperationId, -halfSide, halfSide, halfSide, materialThickness);
    }
    if (halfReach > 0 * meter)
    {
        seeds.half = createSeedSlab(context, nextOperationId, 0 * meter, halfReach + materialThickness, halfReach + materialThickness, materialThickness);
    }

    var transformsBySeed = { "full" : [], "half" : [] };
    var namesBySeed = { "full" : [], "half" : [] };
    for (var sliceSet in sliceSets)
    {
        const seedKind = seedKindOf(sliceSet);
        for (var planeIndex = 0; planeIndex < size(sliceSet.planes); planeIndex += 1)
        {
            transformsBySeed[seedKind] = append(transformsBySeed[seedKind], toWorld(coordSystem(sliceSet.planes[planeIndex])));
            namesBySeed[seedKind] = append(namesBySeed[seedKind], sliceSet.label ~ planeIndex);
        }
    }
    var patternIds = {};
    for (var seedKind in ["full", "half"])
    {
        if (size(transformsBySeed[seedKind]) > 0)
        {
            patternIds[seedKind] = nextOperationId("placeSlabs");
            opPattern(context, patternIds[seedKind], {
                        "entities" : seeds[seedKind],
                        "transforms" : transformsBySeed[seedKind],
                        "instanceNames" : namesBySeed[seedKind]
                    });
        }
    }
    for (var seedKind in ["full", "half"])
    {
        if (seeds[seedKind] != undefined)
        {
            deleteBodiesIfAny(context, nextOperationId("deleteSeedSlab"), seeds[seedKind]);
        }
    }

    var placedSets = [];
    for (var sliceSet in sliceSets)
    {
        const patternId = patternIds[seedKindOf(sliceSet)];
        var slabs = [];
        for (var planeIndex = 0; planeIndex < size(sliceSet.planes); planeIndex += 1)
        {
            const instance = qPatternInstances(patternId, sliceSet.label ~ planeIndex, EntityType.BODY);
            const instanceFaces = qOwnedByBody(instance, EntityType.FACE);
            const descendants = qUnion([instance, qOwnerBody(qUnion([instanceFaces, startTracking(context, instanceFaces)]))]);
            const slabQuery = qSubtraction(qBodyType(descendants, BodyType.SOLID), qHasAttribute(HELPER_ATTRIBUTE));
            var anchor = sliceSet.planes[planeIndex].origin;
            if (sliceSet.anchors != undefined)
            {
                anchor = sliceSet.anchors[planeIndex];
            }
            slabs = append(slabs, { "query" : slabQuery, "plane" : sliceSet.planes[planeIndex], "anchor" : anchor });
        }
        var placedSet = sliceSet;
        placedSet.slabs = slabs;
        placedSets = append(placedSets, placedSet);
    }
    return placedSets;
}

// Which seed a set's slabs are patterned from.
function seedKindOf(sliceSet is map) returns string
{
    if (sliceSet.halfSlab == true)
    {
        return "half";
    }
    return "full";
}

// One seed sheet: a rectangle from `minX` to `maxX` and from `-halfHeight` to `halfHeight` on the XY plane,
// extruded half a thickness to each side, with the start cap (negative Z) and end cap (positive Z) tagged.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - minX, maxX, halfHeight : rectangle extents
//  - materialThickness : slab thickness
// Returns: the seed body
function createSeedSlab(context is Context, nextOperationId is function, minX is ValueWithUnits, maxX is ValueWithUnits, halfHeight is ValueWithUnits, materialThickness is ValueWithUnits) returns Query
{
    const seedId = nextOperationId("seedSlab");
    const sketchId = seedId + "sketch";
    const seedSketch = newSketchOnPlane(context, sketchId, { "sketchPlane" : XY_PLANE });
    skRectangle(seedSketch, "rectangle", {
                "firstCorner" : vector(minX, -halfHeight),
                "secondCorner" : vector(maxX, halfHeight)
            });
    skSolve(seedSketch);
    const extrudeId = seedId + "extrude";
    opExtrude(context, extrudeId, {
                "entities" : qSketchRegion(sketchId),
                "direction" : Z_DIRECTION,
                "endBound" : BoundingType.BLIND,
                "endDepth" : materialThickness / 2,
                "startBound" : BoundingType.BLIND,
                "startDepth" : materialThickness / 2
            });
    setAttribute(context, {
                "entities" : qCapEntity(extrudeId, CapType.START, EntityType.FACE),
                "name" : START_CAP_ATTRIBUTE,
                "attribute" : true
            });
    setAttribute(context, {
                "entities" : qCapEntity(extrudeId, CapType.END, EntityType.FACE),
                "name" : END_CAP_ATTRIBUTE,
                "attribute" : true
            });
    deleteBodiesIfAny(context, seedId + "deleteSketch", qCreatedBy(sketchId, EntityType.BODY));
    return qCreatedBy(extrudeId, EntityType.BODY);
}

// Trims each slab of a set against the bisector planes between it and its neighbors in the set's order, so that
// slabs of one family that cross each other, ribs at the axis or curve slabs inside a bend, partition the space
// between them instead of overlapping. The bisector of two crossing planes passes through their intersection
// line with the sum of their normals as its normal; each slab keeps the side that holds its anchor point. The
// cut faces are oblique through the thickness and normalization removes them, which leaves each rib ending where
// its full thickness first fits inside its wedge.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - sliceSet : a placed set with `trimNeighbors` set
function resolveNeighborOverlaps(context is Context, nextOperationId is function, sliceSet is map)
{
    const slabCount = size(sliceSet.slabs);
    if (slabCount < 2)
    {
        return;
    }
    var pairCount = slabCount - 1;
    if (sliceSet.cyclicNeighbors == true)
    {
        pairCount = slabCount;
    }
    for (var pairIndex = 0; pairIndex < pairCount; pairIndex += 1)
    {
        const first = sliceSet.slabs[pairIndex];
        const second = sliceSet.slabs[(pairIndex + 1) % slabCount];
        const crossingLine = intersection(first.plane, second.plane);
        const summedNormals = first.plane.normal + second.plane.normal;
        if (crossingLine == undefined || norm(summedNormals) < TOLERANCE.zeroAngle)
        {
            continue;
        }
        const bisector = plane(crossingLine.origin, normalize(summedNormals));
        keepAnchorSide(context, nextOperationId, first, bisector);
        keepAnchorSide(context, nextOperationId, second, bisector);
    }
}

// Splits one slab by a plane and keeps the side holding the slab's anchor. Nothing happens when the plane does
// not touch the slab.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - slab : { query, plane, anchor }
//  - bisector : the splitting plane, in either orientation
function keepAnchorSide(context is Context, nextOperationId is function, slab is map, bisector is Plane)
{
    var orientedBisector = bisector;
    if (dot(bisector.normal, slab.anchor - bisector.origin) < 0)
    {
        orientedBisector = plane(bisector.origin, -bisector.normal);
    }
    if (isQueryEmpty(context, qIntersectsPlane(slab.query, orientedBisector)))
    {
        return;
    }
    opSplitPart(context, nextOperationId("trimNeighborOverlap"), {
                "targets" : slab.query,
                "tool" : orientedBisector,
                "keepType" : SplitOperationKeepType.KEEP_FRONT
            });
}

// Reduces every slab to the material it shares with the body in one boolean. Slabs that miss the body vanish and
// slabs the body crosses more than once become several pieces, all still reachable through their slab query.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - sliceSets : placed slice sets
//  - body : the body being sliced, which is kept
function trimSlabsToBody(context is Context, nextOperationId is function, sliceSets is array, body is Query)
{
    opBoolean(context, nextOperationId("trimSlabsToBody"), {
                "tools" : body,
                "targets" : allSlabBodies(sliceSets),
                "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT,
                "keepTools" : true
            });
}

// Union of every slab query across the slice sets.
function allSlabBodies(sliceSets is array) returns Query
{
    var slabQueries = [];
    for (var sliceSet in sliceSets)
    {
        for (var slab in sliceSet.slabs)
        {
            slabQueries = append(slabQueries, slab.query);
        }
    }
    return qUnion(slabQueries);
}

// Deletes every slab piece that lacks a start cap face or an end cap face, since such a piece never spans the full
// material thickness. Runs after trimming and again after normalization, where it removes the thin islands a
// subtraction can leave behind.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - sliceSets : placed slice sets
function deleteSlabPiecesWithoutBothCaps(context is Context, nextOperationId is function, sliceSets is array)
{
    var partialPieces = [];
    for (var piece in evaluateQuery(context, allSlabBodies(sliceSets)))
    {
        const pieceFaces = qOwnedByBody(piece, EntityType.FACE);
        if (isQueryEmpty(context, qHasAttribute(pieceFaces, START_CAP_ATTRIBUTE)) ||
            isQueryEmpty(context, qHasAttribute(pieceFaces, END_CAP_ATTRIBUTE)))
        {
            partialPieces = append(partialPieces, piece);
        }
    }
    if (size(partialPieces) > 0)
    {
        deleteBodiesIfAny(context, nextOperationId("deletePartialThicknessPieces"), qUnion(partialPieces));
    }
}

// ---------------------------------------------------------------------------------------------------------------
// Tool boxes
// ---------------------------------------------------------------------------------------------------------------

// A one meter cube at the world origin. Tool boxes are non-rigid pattern instances of it: each transform scales
// the cube to a box's side lengths and moves it into place, so any number of boxes cost one operation.
// Inputs:
//  - nextOperationId : the feature's id generator
// Returns: the cube body
function createUnitCube(context is Context, nextOperationId is function) returns Query
{
    const cubeId = nextOperationId("unitCube");
    fCuboid(context, cubeId, {
                "corner1" : vector(0, 0, 0) * meter,
                "corner2" : vector(1, 1, 1) * meter
            });
    markAsHelper(context, qCreatedBy(cubeId, EntityType.BODY));
    return qCreatedBy(cubeId, EntityType.BODY);
}

// Transform carrying the unit cube onto the box spanning `minCorner` to `maxCorner`, both measured in `frame`.
// Inputs:
//  - frame : coordinate system the corners are expressed in
//  - minCorner, maxCorner : opposite corners of the box in `frame`, as length vectors
// Returns: Transform
function boxTransform(frame is CoordSystem, minCorner is Vector, maxCorner is Vector) returns Transform
{
    const sideLengths = maxCorner - minCorner;
    const scaling = diagonalMatrix([sideLengths[0] / meter, sideLengths[1] / meter, sideLengths[2] / meter]);
    return toWorld(frame) * transform(scaling, minCorner);
}

// ---------------------------------------------------------------------------------------------------------------
// Cross slots
// ---------------------------------------------------------------------------------------------------------------

// Cuts half-depth cross slots between every pair of slab sets. Two parallel families slot along the cross product
// of their normals; a set of individually oriented slabs slots against a parallel family along each slab's own
// slot direction. In both cases the first-named set loses the half of each crossing on the positive side of the
// slot direction and the other set loses the other half, so the two sides slide together from opposite
// directions. Two non-parallel sets never occur together.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - sliceSets : placed and trimmed slice sets
//  - unitCube : from createUnitCube
//  - materialThickness : slab thickness
function cutCrossSlotsBetweenSets(context is Context, nextOperationId is function, sliceSets is array, unitCube is Query, materialThickness is ValueWithUnits)
{
    for (var firstIndex = 0; firstIndex < size(sliceSets); firstIndex += 1)
    {
        for (var secondIndex = firstIndex + 1; secondIndex < size(sliceSets); secondIndex += 1)
        {
            const first = sliceSets[firstIndex];
            const second = sliceSets[secondIndex];
            if (first.isParallel && second.isParallel)
            {
                cutCrossSlotsBetweenPair(context, nextOperationId, first, second, unitCube, materialThickness);
            }
            else if (second.isParallel)
            {
                cutCrossSlotsBetweenSlabsAndFamily(context, nextOperationId, first, second, unitCube, materialThickness);
            }
            else if (first.isParallel)
            {
                cutCrossSlotsBetweenSlabsAndFamily(context, nextOperationId, second, first, unitCube, materialThickness);
            }
        }
    }
}

// Slots a set of individually oriented slabs (ribs or curve slabs) against a parallel family of cross members.
// Cells are computed one slab at a time, because slabs of such a set touch each other along their bisectors and a
// cell body shared by two slabs could not be attributed to either. The slot direction is the slab's own: outward
// along a rib, sideways across the path for a curve slab. The family loses the half of each crossing on the
// positive side of that direction and the slab the other half, so a rib slides into the discs from outside and a
// curve slab slides into the layers from one side. Family tools are cut in one boolean; each slab is cut only by
// its own tools, so a neighbor it touches is left alone.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - slabSet : the non-parallel set, carrying `slotDirectionForSlab`
//  - familySet : the parallel set
//  - unitCube : from createUnitCube
//  - materialThickness : slab thickness
function cutCrossSlotsBetweenSlabsAndFamily(context is Context, nextOperationId is function, slabSet is map, familySet is map, unitCube is Query, materialThickness is ValueWithUnits)
{
    const familySlabs = qUnion(mapArray(familySet.slabs, function(slab)
            {
                return slab.query;
            }));
    if (isQueryEmpty(context, familySlabs))
    {
        return;
    }
    const margin = SLOT_TOOL_MARGIN_FACTOR * materialThickness;
    var familyTransforms = [];
    var familyNames = [];
    var slabToolTransforms = [];
    var slabToolNames = [];
    var slabToolNamesBySlab = [];
    var toolIndex = 0;
    for (var slabIndex = 0; slabIndex < size(slabSet.slabs); slabIndex += 1)
    {
        const slab = slabSet.slabs[slabIndex];
        const slotDirection = slabSet.slotDirectionForSlab(slab.plane);
        var namesForSlab = [];
        if (slotDirection != undefined && !isQueryEmpty(context, slab.query))
        {
            const cellsId = nextOperationId("copyCrossMembers");
            opPattern(context, cellsId, {
                        "entities" : familySlabs,
                        "transforms" : [identityTransform()],
                        "instanceNames" : ["cells"],
                        "copyPropertiesAndAttributes" : false
                    });
            const cells = qCreatedBy(cellsId, EntityType.BODY);
            markAsHelper(context, cells);
            opBoolean(context, nextOperationId("intersectSlabWithCrossMembers"), {
                        "tools" : slab.query,
                        "targets" : cells,
                        "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT,
                        "keepTools" : true
                    });
            const familyFrame = coordSystem(WORLD_ORIGIN, familySet.normal, slotDirection);
            const slabFrame = coordSystem(WORLD_ORIGIN, slab.plane.normal, slotDirection);
            for (var cell in evaluateQuery(context, cells))
            {
                const familyCellBox = evBox3d(context, { "topology" : cell, "cSys" : familyFrame, "tight" : true });
                const slabCellBox = evBox3d(context, { "topology" : cell, "cSys" : slabFrame, "tight" : true });
                const midHeight = (familyCellBox.minCorner[2] + familyCellBox.maxCorner[2]) / 2;
                familyTransforms = append(familyTransforms, boxTransform(familyFrame,
                            vector(familyCellBox.minCorner[0] - margin, familyCellBox.minCorner[1], midHeight),
                            vector(familyCellBox.maxCorner[0] + margin, familyCellBox.maxCorner[1], familyCellBox.maxCorner[2] + margin)));
                slabToolTransforms = append(slabToolTransforms, boxTransform(slabFrame,
                            vector(slabCellBox.minCorner[0] - margin, slabCellBox.minCorner[1], slabCellBox.minCorner[2] - margin),
                            vector(slabCellBox.maxCorner[0] + margin, slabCellBox.maxCorner[1], midHeight)));
                const toolName = "cell" ~ toolIndex;
                familyNames = append(familyNames, toolName);
                slabToolNames = append(slabToolNames, toolName);
                namesForSlab = append(namesForSlab, toolName);
                toolIndex += 1;
            }
            deleteBodiesIfAny(context, nextOperationId("deleteCells"), cells);
        }
        slabToolNamesBySlab = append(slabToolNamesBySlab, namesForSlab);
    }
    if (toolIndex == 0)
    {
        return;
    }
    cutSlotsWithBoxes(context, nextOperationId, unitCube, familyTransforms, familyNames, familySlabs);

    const slabToolsId = nextOperationId("slabSlotTools");
    opPattern(context, slabToolsId, {
                "entities" : unitCube,
                "transforms" : slabToolTransforms,
                "instanceNames" : slabToolNames
            });
    for (var slabIndex = 0; slabIndex < size(slabSet.slabs); slabIndex += 1)
    {
        if (size(slabToolNamesBySlab[slabIndex]) > 0)
        {
            opBoolean(context, nextOperationId("cutSlabSlots"), {
                        "tools" : qPatternInstances(slabToolsId, slabToolNamesBySlab[slabIndex], EntityType.BODY),
                        "targets" : slabSet.slabs[slabIndex].query,
                        "operationType" : BooleanOperationType.SUBTRACTION
                    });
        }
    }
}

// Slots one pair of parallel slab families. The crossing cells are copies of the lower slabs reduced to the
// material they share with the upper slabs. Each cell yields one box per family, aligned with that family's own
// frame so that its walls run through the family's thickness: generous along the family's normal, exact along the
// family's in-plane direction across the cell, and spanning the cell from its mid-height to one end along the slot
// direction. The in-plane extent of the cell is the width a straight through-slot needs for the other slab to
// pass: one thickness for perpendicular families, `t (1 + cos angle) / sin angle` otherwise, where the other slab
// crosses the slot diagonally and touches it at two corners. Margins past the cell ends keep tool faces off body
// faces.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - upperSet, lowerSet : parallel slice sets; `upperSet` keeps the material on the negative side of the slot direction
//  - unitCube : from createUnitCube
//  - materialThickness : slab thickness
function cutCrossSlotsBetweenPair(context is Context, nextOperationId is function, upperSet is map, lowerSet is map, unitCube is Query, materialThickness is ValueWithUnits)
{
    const upperSlabs = qUnion(mapArray(upperSet.slabs, function(slab)
            {
                return slab.query;
            }));
    const lowerSlabs = qUnion(mapArray(lowerSet.slabs, function(slab)
            {
                return slab.query;
            }));
    if (isQueryEmpty(context, upperSlabs) || isQueryEmpty(context, lowerSlabs))
    {
        return;
    }

    const slotDirection = normalize(cross(upperSet.normal, lowerSet.normal));
    // Each tool frame has X along its own family's normal and Z along the slot direction, so Y runs across the
    // family's slab in its plane.
    const upperToolFrame = coordSystem(WORLD_ORIGIN, upperSet.normal, slotDirection);
    const lowerToolFrame = coordSystem(WORLD_ORIGIN, lowerSet.normal, slotDirection);

    const cellsId = nextOperationId("copyLowerSlabs");
    opPattern(context, cellsId, {
                "entities" : lowerSlabs,
                "transforms" : [identityTransform()],
                "instanceNames" : ["cells"],
                "copyPropertiesAndAttributes" : false
            });
    const cells = qCreatedBy(cellsId, EntityType.BODY);
    markAsHelper(context, cells);
    opBoolean(context, nextOperationId("intersectSlabFamilies"), {
                "tools" : upperSlabs,
                "targets" : cells,
                "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT,
                "keepTools" : true
            });

    const margin = SLOT_TOOL_MARGIN_FACTOR * materialThickness;
    var upperTransforms = [];
    var lowerTransforms = [];
    var instanceNames = [];
    var cellIndex = 0;
    for (var cell in evaluateQuery(context, cells))
    {
        const upperCellBox = evBox3d(context, { "topology" : cell, "cSys" : upperToolFrame, "tight" : true });
        const lowerCellBox = evBox3d(context, { "topology" : cell, "cSys" : lowerToolFrame, "tight" : true });
        const midHeight = (upperCellBox.minCorner[2] + upperCellBox.maxCorner[2]) / 2;
        upperTransforms = append(upperTransforms, boxTransform(upperToolFrame,
                    vector(upperCellBox.minCorner[0] - margin, upperCellBox.minCorner[1], midHeight),
                    vector(upperCellBox.maxCorner[0] + margin, upperCellBox.maxCorner[1], upperCellBox.maxCorner[2] + margin)));
        lowerTransforms = append(lowerTransforms, boxTransform(lowerToolFrame,
                    vector(lowerCellBox.minCorner[0] - margin, lowerCellBox.minCorner[1], lowerCellBox.minCorner[2] - margin),
                    vector(lowerCellBox.maxCorner[0] + margin, lowerCellBox.maxCorner[1], midHeight)));
        instanceNames = append(instanceNames, "cell" ~ cellIndex);
        cellIndex += 1;
    }

    if (cellIndex > 0)
    {
        cutSlotsWithBoxes(context, nextOperationId, unitCube, upperTransforms, instanceNames, upperSlabs);
        cutSlotsWithBoxes(context, nextOperationId, unitCube, lowerTransforms, instanceNames, lowerSlabs);
    }
    deleteBodiesIfAny(context, nextOperationId("deleteCells"), cells);
}

// Patterns the unit cube onto every tool box in one operation and subtracts the boxes from the slabs in another.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - unitCube : from createUnitCube
//  - transforms : one boxTransform per tool
//  - instanceNames : distinct names, one per transform
//  - slabs : the bodies to cut
function cutSlotsWithBoxes(context is Context, nextOperationId is function, unitCube is Query, transforms is array, instanceNames is array, slabs is Query)
{
    const toolsId = nextOperationId("slotTools");
    opPattern(context, toolsId, {
                "entities" : unitCube,
                "transforms" : transforms,
                "instanceNames" : instanceNames
            });
    opBoolean(context, nextOperationId("cutSlots"), {
                "tools" : qCreatedBy(toolsId, EntityType.BODY),
                "targets" : slabs,
                "operationType" : BooleanOperationType.SUBTRACTION
            });
}

// ---------------------------------------------------------------------------------------------------------------
// Normalization
// ---------------------------------------------------------------------------------------------------------------

// Reduces every slab to the material spanning the full thickness, so that each part can be cut flat from sheet
// stock. The full-thickness core of a slab is the set of cap-plane points whose whole column through the thickness
// lies inside the slab. EXACT computes it from the outline of the slab's complement inside an enclosing box; FAST
// approximates it as the intersection of the two cap regions, which agrees unless the boundary turns back on
// itself within one thickness. A slab whose complement outline throws is normalized by FAST instead, and the
// number of such slabs is reported.
// Inputs:
//  - id : feature id, for the report
//  - nextOperationId : the feature's id generator
//  - sliceSets : placed and trimmed slice sets
//  - unitCube : from createUnitCube (EXACT only)
//  - materialThickness : slab thickness
//  - method : NormalizationMethod
function normalizeSlabs(context is Context, id is Id, nextOperationId is function, sliceSets is array, unitCube is Query, materialThickness is ValueWithUnits, method is NormalizationMethod)
{
    var fallbackCount = 0;
    for (var sliceSet in sliceSets)
    {
        for (var group in slabGroups(context, sliceSet, materialThickness))
        {
            if (method == NormalizationMethod.EXACT)
            {
                fallbackCount += normalizeGroupByComplementOutline(context, nextOperationId, group, unitCube, materialThickness);
            }
            else
            {
                normalizeGroupByCapIntersection(context, nextOperationId, group.slabs, group.normal, materialThickness);
            }
        }
    }
    deleteSlabPiecesWithoutBothCaps(context, nextOperationId, sliceSets);
    if (fallbackCount > 0)
    {
        reportFeatureInfo(context, id, fallbackCount ~ " slab(s) used the fast normalization because their complement outline could not be created.");
    }
}

// Groups the slabs of a set for batched normalization. Parallel slabs whose spacing keeps each slab's tools clear
// of its neighbors form one group sharing the set normal; otherwise every slab that still has material is its own
// group with its own plane normal.
// Inputs:
//  - sliceSet : a placed slice set
//  - materialThickness : slab thickness
// Returns: array of { slabs : Query, normal : Vector, members : array of { query, plane } }
function slabGroups(context is Context, sliceSet is map, materialThickness is ValueWithUnits) returns array
{
    var liveSlabs = [];
    for (var slab in sliceSet.slabs)
    {
        if (!isQueryEmpty(context, slab.query))
        {
            liveSlabs = append(liveSlabs, slab);
        }
    }
    if (size(liveSlabs) == 0)
    {
        return [];
    }
    if (sliceSet.isParallel && sliceSet.spacing > NORMALIZATION_BATCH_SPACING_FACTOR * materialThickness)
    {
        const batchedSlabs = qUnion(mapArray(liveSlabs, function(slab)
                {
                    return slab.query;
                }));
        return [{ "slabs" : batchedSlabs, "normal" : sliceSet.normal, "members" : liveSlabs }];
    }
    var groups = [];
    for (var slab in liveSlabs)
    {
        groups = append(groups, { "slabs" : slab.query, "normal" : slab.plane.normal, "members" : [slab] });
    }
    return groups;
}

// Fast normalization of one group: keeps only the slab material inside prisms extruded from the start caps, then
// only the material inside prisms extruded from the end caps. The result is the intersection of the two cap
// regions through the full thickness.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - slabs : the group's slab bodies
//  - normal : the group's slab normal; start caps lie on its negative side
//  - materialThickness : slab thickness
function normalizeGroupByCapIntersection(context is Context, nextOperationId is function, slabs is Query, normal is Vector, materialThickness is ValueWithUnits)
{
    const slabFaces = qOwnedByBody(slabs, EntityType.FACE);
    keepCapColumns(context, nextOperationId, slabs, qHasAttribute(slabFaces, START_CAP_ATTRIBUTE), normal, materialThickness);
    keepCapColumns(context, nextOperationId, slabs, qHasAttribute(slabFaces, END_CAP_ATTRIBUTE), -normal, materialThickness);
}

// Extrudes the given cap faces into prisms reaching from half a thickness behind the cap to half a thickness past
// the opposite cap, then keeps only the slab material inside those prisms.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - slabs : the bodies to reduce
//  - capFaces : cap faces of those bodies, all on one side
//  - inwardDirection : unit vector from the caps into the slabs
//  - materialThickness : slab thickness
function keepCapColumns(context is Context, nextOperationId is function, slabs is Query, capFaces is Query, inwardDirection is Vector, materialThickness is ValueWithUnits)
{
    if (isQueryEmpty(context, capFaces))
    {
        return;
    }
    const prismsId = nextOperationId("capPrisms");
    opExtrude(context, prismsId, {
                "entities" : capFaces,
                "direction" : inwardDirection,
                "endBound" : BoundingType.BLIND,
                "endDepth" : NORMALIZATION_TOOL_REACH_FACTOR * materialThickness,
                "startBound" : BoundingType.BLIND,
                "startDepth" : (NORMALIZATION_TOOL_REACH_FACTOR - 1) * materialThickness
            });
    markAsHelper(context, qCreatedBy(prismsId, EntityType.BODY));
    opBoolean(context, nextOperationId("keepCapColumns"), {
                "tools" : qCreatedBy(prismsId, EntityType.BODY),
                "targets" : slabs,
                "operationType" : BooleanOperationType.SUBTRACT_COMPLEMENT
            });
}

// Exact normalization of one group. Each slab is enclosed in a box whose large faces coincide with the cap planes
// and whose footprint exceeds the slab's by one thickness on every side. Subtracting the slab leaves the
// complement, a solid whose projection along the normal is exactly the footprint minus the full-thickness core.
// The outline of the complement on the slab's mid-plane is thickened through the slab and subtracted, leaving the
// core. Boxes are patterned in one operation and, within a batched group, complemented in one boolean.
// Inputs:
//  - nextOperationId : the feature's id generator
//  - group : from slabGroups
//  - unitCube : from createUnitCube
//  - materialThickness : slab thickness
// Returns: the number of slabs that fell back to the cap intersection because their outline could not be created
function normalizeGroupByComplementOutline(context is Context, nextOperationId is function, group is map, unitCube is Query, materialThickness is ValueWithUnits) returns number
{
    const margin = COMPLEMENT_FOOTPRINT_MARGIN_FACTOR * materialThickness;
    var boxTransforms = [];
    var instanceNames = [];
    for (var memberIndex = 0; memberIndex < size(group.members); memberIndex += 1)
    {
        const slab = group.members[memberIndex];
        const slabFrame = coordSystem(slab.plane);
        const slabBox = evBox3d(context, { "topology" : slab.query, "cSys" : slabFrame, "tight" : true });
        boxTransforms = append(boxTransforms, boxTransform(slabFrame,
                    vector(slabBox.minCorner[0] - margin, slabBox.minCorner[1] - margin, slabBox.minCorner[2]),
                    vector(slabBox.maxCorner[0] + margin, slabBox.maxCorner[1] + margin, slabBox.maxCorner[2])));
        instanceNames = append(instanceNames, "complement" ~ memberIndex);
    }
    const boxesId = nextOperationId("complementBoxes");
    opPattern(context, boxesId, {
                "entities" : unitCube,
                "transforms" : boxTransforms,
                "instanceNames" : instanceNames
            });

    // Complements are tracked from their box faces so that pieces split off by the subtraction stay addressable.
    var complements = [];
    for (var memberIndex = 0; memberIndex < size(group.members); memberIndex += 1)
    {
        const boxFaces = qOwnedByBody(qPatternInstances(boxesId, instanceNames[memberIndex], EntityType.BODY), EntityType.FACE);
        complements = append(complements, qOwnerBody(qUnion([boxFaces, startTracking(context, boxFaces)])));
    }
    opBoolean(context, nextOperationId("complementSlabs"), {
                "tools" : group.slabs,
                "targets" : qCreatedBy(boxesId, EntityType.BODY),
                "operationType" : BooleanOperationType.SUBTRACTION,
                "keepTools" : true
            });

    var outlineFaces = [];
    var helperBodies = [qCreatedBy(boxesId, EntityType.BODY)];
    var fallbackCount = 0;
    for (var memberIndex = 0; memberIndex < size(group.members); memberIndex += 1)
    {
        const slab = group.members[memberIndex];
        helperBodies = append(helperBodies, complements[memberIndex]);
        // The outline lands on a construction plane through the slab's mid-plane, a face no slab edge lies on.
        const targetPlaneId = nextOperationId("outlinePlane");
        opPlane(context, targetPlaneId, { "plane" : slab.plane });
        markAsHelper(context, qCreatedBy(targetPlaneId, EntityType.BODY));
        helperBodies = append(helperBodies, qCreatedBy(targetPlaneId, EntityType.BODY));
        const outlineId = nextOperationId("complementOutline");
        var outlineCreated = false;
        try
        {
            opCreateOutline(context, outlineId, {
                        "tools" : complements[memberIndex],
                        "target" : qCreatedBy(targetPlaneId, EntityType.FACE)
                    });
            outlineCreated = true;
        }
        if (!outlineCreated)
        {
            normalizeGroupByCapIntersection(context, nextOperationId, slab.query, slab.plane.normal, materialThickness);
            fallbackCount += 1;
            continue;
        }
        markAsHelper(context, qCreatedBy(outlineId, EntityType.BODY));
        helperBodies = append(helperBodies, qCreatedBy(outlineId, EntityType.BODY));
        const faces = qCreatedBy(outlineId, EntityType.FACE);
        if (!isQueryEmpty(context, faces))
        {
            outlineFaces = append(outlineFaces, faces);
        }
    }

    if (size(outlineFaces) > 0)
    {
        const thickenId = nextOperationId("thickenOutlines");
        opThicken(context, thickenId, {
                    "entities" : qUnion(outlineFaces),
                    "thickness1" : NORMALIZATION_TOOL_REACH_FACTOR * materialThickness,
                    "thickness2" : NORMALIZATION_TOOL_REACH_FACTOR * materialThickness,
                    "keepTools" : false
                });
        markAsHelper(context, qCreatedBy(thickenId, EntityType.BODY));
        opBoolean(context, nextOperationId("removePartialThickness"), {
                    "tools" : qCreatedBy(thickenId, EntityType.BODY),
                    "targets" : group.slabs,
                    "operationType" : BooleanOperationType.SUBTRACTION
                });
    }

    deleteBodiesIfAny(context, nextOperationId("deleteComplements"), qUnion(helperBodies));
    return fallbackCount;
}

// ---------------------------------------------------------------------------------------------------------------
// Sheet metal conversion
// ---------------------------------------------------------------------------------------------------------------

// Converts the slab bodies to sheet metal parts following the sheetMetalStart pattern: extract the start cap faces
// as surfaces under a sub-id, delete the solids, then annotate and finalize with the base id so that the sheet
// metal system tracks the surfaces by the feature. See docs/featurescript-guides/SHEET_METAL_GOTCHAS.md.
// Inputs:
//  - id : the feature id (base id for the annotation and update queries)
//  - nextOperationId : the feature's id generator
//  - slabQueries : the union of every slab query
//  - definition : the feature definition (bendRadius, matThick, kFactor, minimalClearance)
function convertSlabsToSheetMetal(context is Context, id is Id, nextOperationId is function, slabQueries is Query, definition is map)
{
    // Pinned to the solids that exist now, so the extracted surfaces cannot join the query they are cut from.
    const slabBodies = qUnion(evaluateQuery(context, slabQueries));
    const startCapFaces = qHasAttribute(qOwnedByBody(slabBodies, EntityType.FACE), START_CAP_ATTRIBUTE);
    if (isQueryEmpty(context, startCapFaces))
    {
        return;
    }

    try
    {
        opExtractSurface(context, nextOperationId("extractSurface"), {
                    "faces" : startCapFaces,
                    "offset" : 0 * meter,
                    "useFacesAroundToTrimOffset" : false
                });
    }
    catch
    {
        throw regenError(ErrorStringEnum.SHEET_METAL_CANNOT_THICKEN);
    }

    // With the solids gone, the feature's created bodies are exactly the extracted surfaces.
    deleteBodiesIfAny(context, nextOperationId("deleteSlabSolids"), slabBodies);

    try
    {
        annotateSmSurfaceBodies(context, id, {
                    "surfaceBodies" : qCreatedBy(id, EntityType.BODY),
                    "bendEdgesAndFaces" : qNothing(),
                    "specialRadiiBends" : [],
                    "defaultRadius" : definition.bendRadius,
                    "controlsThickness" : true,
                    "thickness" : definition.matThick,
                    "thicknessDirection" : SMThicknessDirection.BACK,
                    "minimalClearance" : definition.minimalClearance,
                    "kFactor" : definition.kFactor,
                    "flipDirectionUp" : false,
                    "defaultTwoCornerStyle" : SMReliefStyle.SIMPLE,
                    "defaultThreeCornerStyle" : SMReliefStyle.SIMPLE,
                    "defaultBendReliefStyle" : SMReliefStyle.OBROUND,
                    "defaultCornerReliefScale" : 1.5,
                    "defaultRoundReliefDiameter" : 0 * meter,
                    "defaultSquareReliefWidth" : 0 * meter,
                    "defaultBendReliefDepthScale" : 2.0,
                    "defaultBendReliefScale" : 1.0625
                }, 0);
        if (getFeatureError(context, id) != undefined)
        {
            return;
        }
    }
    catch (error)
    {
        var messageAsEnum = try silent(error.message as ErrorStringEnum);
        if (messageAsEnum != undefined)
        {
            throw error;
        }
        throw regenError(ErrorStringEnum.SHEET_METAL_REBUILD_ERROR);
    }

    try
    {
        updateSheetMetalGeometry(context, id, {
                    "entities" : qUnion([qCreatedBy(id, EntityType.FACE), qCreatedBy(id, EntityType.EDGE)])
                });
    }
    catch (error)
    {
        var messageAsEnum = try silent(error.message as ErrorStringEnum);
        if (messageAsEnum == ErrorStringEnum.BOOLEAN_INVALID)
        {
            throw regenError(ErrorStringEnum.SHEET_METAL_REBUILD_ERROR);
        }
        else if (messageAsEnum == ErrorStringEnum.BAD_GEOMETRY || messageAsEnum == ErrorStringEnum.THICKEN_FAILED)
        {
            throw regenError(ErrorStringEnum.SHEET_METAL_CANNOT_THICKEN);
        }
        else
        {
            throw regenError(ErrorStringEnum.SHEET_METAL_REBUILD_ERROR);
        }
    }
}
