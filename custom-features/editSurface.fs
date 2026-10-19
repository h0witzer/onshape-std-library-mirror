FeatureScript 3044;
import(path : "onshape/std/common.fs", version : "3044.0");
import(path : "onshape/std/evaluate.fs", version : "3044.0");
import(path : "onshape/std/geomOperations.fs", version : "3044.0");
import(path : "onshape/std/query.fs", version : "3044.0");
import(path : "onshape/std/vector.fs", version : "3044.0");
import(path : "onshape/std/units.fs", version : "3044.0");
import(path : "onshape/std/valueBounds.fs", version : "3044.0");
import(path : "onshape/std/surfaceGeometry.fs", version : "3044.0");
import(path : "onshape/std/curveGeometry.fs", version : "3044.0");
import(path : "onshape/std/error.fs", version : "3044.0");
import(path : "onshape/std/containers.fs", version : "3044.0");
import(path : "onshape/std/manipulator.fs", version : "3044.0");
import(path : "onshape/std/coordSystem.fs", version : "3044.0");   // WORLD_ORIGIN, toWorld, fromWorld
import(path : "onshape/std/transform.fs", version : "3044.0");     // transform, identityTransform
import(path : "onshape/std/matrix.fs", version : "3044.0");        // matrix, svd, for the planarize fit
import(path : "onshape/std/math.fs", version : "3044.0");
import(path : "onshape/std/debug.fs", version : "3044.0");
import(path : "onshape/std/approximationUtils.fs", version : "3044.0"); // DEGREE_BOUND, MAX_DEGREE
import(path : "onshape/std/surfacetype.gen.fs", version : "3044.0");

// splineRefinementUtils.fs, imported as a same-document tab.
import(path : "9a2b77793cdc37bace6d915a", version : "ebcf4b64455a175610228d39");

/*
 * EDIT SURFACE - the surface analog of std editCurve.fs.
 *
 * Reads a face's B-spline definition, optionally approximates, elevates and refines it, applies
 * control point edits, and writes the result back as a replaced face or as a new surface body.
 * Several selected faces are merged into one patch.
 *
 * Control points are indexed by (u, v). A periodic direction exposes only its fundamental control
 * points, never the stored wrap padding - see applyControlPointEdits.
 */

/** Ceiling for control point indices and per-direction targets. std's MAX_CONTROL_POINTS (100)
    caps approximation inputs only; exact refinement can legitimately produce more. */
export const MAX_SURFACE_CONTROL_POINTS = 1000;

export const CONTROL_POINT_INDEX_BOUND =
{
            (unitless) : [0, 0, MAX_SURFACE_CONTROL_POINTS - 1]
        } as IntegerBoundSpec;

/** Target degree per direction, minimum 1. Degree 1 is legal here, unlike std's DEGREE_BOUND,
    because a ruled or planar direction is degree 1. */
export const SURFACE_DEGREE_BOUND =
{
            (unitless) : [1, 3, MAX_DEGREE]
        } as IntegerBoundSpec;

/** Target control point count per direction, for the Refine group. Minimum 2, since a direction
    needs at least degree + 1 and degree >= 1. */
export const SURFACE_CONTROL_POINT_COUNT_BOUND =
{
            (unitless) : [2, 4, MAX_SURFACE_CONTROL_POINTS]
        } as IntegerBoundSpec;

/** The tolerance evApproximateBSplineSurface uses when none is supplied: the accuracy a face is
    converted to a B-spline at. Distinct from the tolerance in the UI, which is how far the RESULT
    may sit from the input. */
const KERNEL_READ_TOLERANCE = 1e-6 * meter;

/** Assembly thresholds for the merge: how close two pieces must be to count as meeting, and how far
    a shared edge may sit from a surface's parameter boundary to be recognized as that boundary. */
const SEAM_JOIN_TOLERANCE = 4 * KERNEL_READ_TOLERANCE;
const SEAM_IDENTIFICATION_TOLERANCE = 20 * KERNEL_READ_TOLERANCE;

/**
 * How the control net gets its density. Sizing to a tolerance and sizing to a count both decide the
 * same number, so only one of them is ever in force.
 */
export enum EditSurfaceNetSource
{
    annotation { "Name" : "As read" }
    AS_READ,
    annotation { "Name" : "Fit to tolerance" }
    FIT_TO_TOLERANCE,
    annotation { "Name" : "Fit to control point count" }
    FIT_TO_COUNT
}

/** Edit point mode: an XYZ multi-point selection, or UVN tangent drags on a single point. */
export enum EditPointMode
{
    annotation { "Name" : "XYZ" }
    XYZ,
    annotation { "Name" : "UVN (Tangent)" }
    UVN_TANGENT
}

/**
 * What one click on a control point selects, in XYZ mode: the point alone, or the whole row through
 * it. ROW_ALONG_U holds v and sweeps u; ROW_ALONG_V holds u and sweeps v.
 *
 * Read at the moment of the click. Changing it leaves an existing selection alone.
 */
export enum EditSurfaceSelectionScope
{
    annotation { "Name" : "Point" }
    POINT,
    annotation { "Name" : "Row along U" }
    ROW_ALONG_U,
    annotation { "Name" : "Row along V" }
    ROW_ALONG_V
}

/**
 * Where the rebuilt surface goes. REPLACE_FACE swaps the surface underneath the original face,
 * keeping its perimeter, holes and inner loops. NEW_BODY creates the full untrimmed surface the
 * control net describes. NEW_BODY_TRIMMED carries the extracted trim loops through.
 */
export enum EditSurfaceResult
{
    annotation { "Name" : "Replace face" }
    REPLACE_FACE,
    annotation { "Name" : "New surface body (untrimmed)" }
    NEW_BODY,
    annotation { "Name" : "New surface body (trimmed) [experimental]" }
    NEW_BODY_TRIMMED
}

const INDEX_MANIPULATOR = "indexManipulator";
const INDICES_MANIPULATOR = "indicesManipulator";
const SELECTION_TRANSFORM_MANIPULATOR = "selectionTransformManipulator";

const U_TANGENT_MANIPULATOR = "UTangentManipulator";
const V_TANGENT_MANIPULATOR = "VTangentManipulator";
const N_MANIPULATOR = "NTangentManipulator";
const LINEAR_MANIPULATORS = [U_TANGENT_MANIPULATOR, V_TANGENT_MANIPULATOR, N_MANIPULATOR];

/** The identity for the stored selection rotation: a flat nine-value array, row by row. A
    precondition cannot hold a Transform, so the rotation is stored decomposed. */
const IDENTITY_ROTATION = [1, 0, 0, 0, 1, 0, 0, 0, 1];

/**
 * A surface editing feature.
 */
annotation { "Feature Type Name" : "Edit surface",
        "Feature Type Description" : "Edits a face's B-spline control net directly.",
        "Editing Logic Function" : "editSurfaceEditLogic",
        "Manipulator Change Function" : "onEditSurfaceManipulatorChange" }
export const editSurface = defineFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
        // The parameter id stays `face` although it takes several. Selecting more than one turns
        // this into a merge.
        annotation { "Name" : "Faces", "Filter" : EntityType.FACE && ConstructionObject.NO && SketchObject.NO }
        definition.face is Query;

        annotation { "Name" : "Control net", "Default" : EditSurfaceNetSource.AS_READ,
                     "Description" : "How the net gets its density. \"As read\" leaves it as the face supplies it. \"Fit to tolerance\" uses as few control points per direction as it takes to stay within the tolerance, up to the maximums. \"Fit to control point count\" gives the requested count, whatever that costs in deviation." , "UIHint" : UIHint.SHOW_LABEL}
        definition.netSource is EditSurfaceNetSource;

        if (definition.netSource == EditSurfaceNetSource.FIT_TO_TOLERANCE)
        {
            annotation { "Name" : "U target degree", "Column Name" : "Fit U degree" }
            isInteger(definition.approximationUDegree, SURFACE_DEGREE_BOUND);

            annotation { "Name" : "V target degree", "Column Name" : "Fit V degree" }
            isInteger(definition.approximationVDegree, SURFACE_DEGREE_BOUND);

            annotation { "Name" : "Tolerance",
                         "Description" : "How far the result may sit from the input face. Drives the control point count: loosening it produces a coarser net." }
            isLength(definition.approximationTolerance, TOLERANCE_BOUND);

            annotation { "Name" : "Maximum U control points" }
            isInteger(definition.approximationMaxUCPs, { (unitless) : [2, 15, MAX_SURFACE_CONTROL_POINTS] } as IntegerBoundSpec);

            annotation { "Name" : "Maximum V control points" }
            isInteger(definition.approximationMaxVCPs, { (unitless) : [2, 15, MAX_SURFACE_CONTROL_POINTS] } as IntegerBoundSpec);
        }
        else if (definition.netSource == EditSurfaceNetSource.FIT_TO_COUNT)
        {
            annotation { "Name" : "U control points", "Column Name" : "U control point target" }
            isInteger(definition.uControlPointCount, SURFACE_CONTROL_POINT_COUNT_BOUND);

            annotation { "Name" : "V control points", "Column Name" : "V control point target" }
            isInteger(definition.vControlPointCount, SURFACE_CONTROL_POINT_COUNT_BOUND);
        }

        annotation { "Name" : "Elevate",
                     "Description" : "Raise the degree. Exact, and applies whichever control net mode is selected." }
        definition.elevate is boolean;
        annotation { "Group Name" : "Elevation parameters", "Driving Parameter" : "elevate", "Collapsed By Default" : false }
        {
            if (definition.elevate)
            {
                annotation { "Name" : "U target degree", "Column Name" : "Elevation U target degree" }
                isInteger(definition.uElevationDegree, SURFACE_DEGREE_BOUND);

                annotation { "Name" : "V target degree", "Column Name" : "Elevation V target degree" }
                isInteger(definition.vElevationDegree, SURFACE_DEGREE_BOUND);
            }
        }

        annotation { "Name" : "Edit control points" }
        definition.editControlPoints is boolean;
        annotation { "Group Name" : "Edit control points", "Driving Parameter" : "editControlPoints", "Collapsed By Default" : false }
        {
            if (definition.editControlPoints)
            {
                annotation { "Name" : "Edit mode" }
                definition.editPointMode is EditPointMode;

                if (definition.editPointMode == EditPointMode.XYZ)
                {
                    // XYZ mode only: it governs a multi-point selection, and UVN mode drives a
                    // single point through its own two index fields.
                    annotation { "Name" : "Selection scope",
                                 "Description" : "What clicking a control point selects: that point alone, or every point in the row through it along u or along v. Applies as each click happens - changing it leaves the current selection alone." }
                    definition.selectionScope is EditSurfaceSelectionScope;

                    annotation { "Name" : "Control point indices", "Item name" : "index", "Item label template" : "Control point (#uIndexValue, #vIndexValue)", "Show labels only" : true, "UIHint" : [UIHint.INITIAL_FOCUS, UIHint.PREVENT_ARRAY_REORDER, UIHint.ALLOW_ARRAY_FOCUS] }
                    definition.selectedIndices is array;
                    for (var selectedIndex in definition.selectedIndices)
                    {
                        annotation { "Name" : "U index" }
                        isInteger(selectedIndex.uIndexValue, CONTROL_POINT_INDEX_BOUND);

                        annotation { "Name" : "V index" }
                        isInteger(selectedIndex.vIndexValue, CONTROL_POINT_INDEX_BOUND);
                    }

                    // isButton is satisfied by the value staying undefined, which is why
                    // planarizeSelection is absent from the defaults map below. It reaches
                    // editSurfaceEditLogic as its `clickedButton` argument. XYZ mode only.
                    annotation { "Name" : "Planarize selection",
                                 "Description" : "Move every selected control point onto the least-squares plane through them. Acts once, on press, and writes ordinary point overrides: there is no persistent planar constraint afterwards." }
                    isButton(definition.planarizeSelection);
                }
                else
                {
                    annotation { "Name" : "U index" }
                    isInteger(definition.selectedUIndex, CONTROL_POINT_INDEX_BOUND);

                    annotation { "Name" : "V index" }
                    isInteger(definition.selectedVIndex, CONTROL_POINT_INDEX_BOUND);
                }

                // The cumulative transform of the current XYZ selection, live until the selection
                // changes and then baked into the point overrides below. Declared outside the mode
                // branch so a transform left live by XYZ mode is still readable in UVN mode.
                annotation { "Name" : "Selection rotation", "UIHint" : UIHint.ALWAYS_HIDDEN }
                isAnything(definition.selectionRotation);

                annotation { "Name" : "Selection translation X", "UIHint" : UIHint.ALWAYS_HIDDEN }
                isLength(definition.selectionTranslateX, ZERO_DEFAULT_LENGTH_BOUNDS);
                annotation { "Name" : "Selection translation Y", "UIHint" : UIHint.ALWAYS_HIDDEN }
                isLength(definition.selectionTranslateY, ZERO_DEFAULT_LENGTH_BOUNDS);
                annotation { "Name" : "Selection translation Z", "UIHint" : UIHint.ALWAYS_HIDDEN }
                isLength(definition.selectionTranslateZ, ZERO_DEFAULT_LENGTH_BOUNDS);

                annotation { "Name" : "Points overrides", "Item name" : "point override", "Item label template" : "(#uIndex, #vIndex): #x;#y;#z", "UIHint" : [UIHint.PREVENT_ARRAY_REORDER, UIHint.COLLAPSE_ARRAY_ITEMS] }
                definition.controlPointEdits is array;
                for (var controlPointEdit in definition.controlPointEdits)
                {
                    annotation { "Name" : "U index" }
                    isInteger(controlPointEdit.uIndex, CONTROL_POINT_INDEX_BOUND);

                    annotation { "Name" : "V index" }
                    isInteger(controlPointEdit.vIndex, CONTROL_POINT_INDEX_BOUND);

                    annotation { "Name" : "Reference", "Filter" : QueryFilterCompound.ALLOWS_VERTEX, "MaxNumberOfPicks" : 1 }
                    controlPointEdit.reference is Query;

                    annotation { "Name" : "X offset" }
                    isLength(controlPointEdit.x, ZERO_DEFAULT_LENGTH_BOUNDS);
                    annotation { "Name" : "Y offset" }
                    isLength(controlPointEdit.y, ZERO_DEFAULT_LENGTH_BOUNDS);
                    annotation { "Name" : "Z offset" }
                    isLength(controlPointEdit.z, ZERO_DEFAULT_LENGTH_BOUNDS);

                    annotation { "Name" : "Weight" }
                    isReal(controlPointEdit.weight, SCALE_BOUNDS);
                }
            }
        }

        annotation { "Name" : "Show details", "Default" : true }
        definition.showDetails is boolean;
        annotation { "Group Name" : "Show details", "Driving Parameter" : "showDetails", "Collapsed By Default" : false }
        {
            if (definition.showDetails)
            {
                annotation { "Name" : "U degree", "UIHint" : UIHint.READ_ONLY }
                isInteger(definition.surfaceUDegree, { (unitless) : [0, 0, MAX_DEGREE] } as IntegerBoundSpec);

                annotation { "Name" : "V degree", "UIHint" : UIHint.READ_ONLY }
                isInteger(definition.surfaceVDegree, { (unitless) : [0, 0, MAX_DEGREE] } as IntegerBoundSpec);

                annotation { "Name" : "U control points", "UIHint" : UIHint.READ_ONLY }
                isInteger(definition.surfaceNumUCPs, CONTROL_POINT_INDEX_BOUND);

                annotation { "Name" : "V control points", "UIHint" : UIHint.READ_ONLY }
                isInteger(definition.surfaceNumVCPs, CONTROL_POINT_INDEX_BOUND);

                // The counts before the control net mode acted, so the two numbers above can be read
                // as what the mode did.
                annotation { "Name" : "U control points as read", "UIHint" : UIHint.READ_ONLY }
                isInteger(definition.surfaceReadNumUCPs, CONTROL_POINT_INDEX_BOUND);

                annotation { "Name" : "V control points as read", "UIHint" : UIHint.READ_ONLY }
                isInteger(definition.surfaceReadNumVCPs, CONTROL_POINT_INDEX_BOUND);
            }
        }

        annotation { "Name" : "Show deviation" }
        definition.approximationShowDeviation is boolean;
        annotation { "Group Name" : "Show deviation", "Driving Parameter" : "approximationShowDeviation", "Collapsed By Default" : false }
        {
            if (definition.approximationShowDeviation)
            {
                annotation { "Name" : "Maximum deviation", "UIHint" : UIHint.READ_ONLY }
                isLength(definition.maxDeviation, NONNEGATIVE_ZERO_DEFAULT_LENGTH_BOUNDS);
            }
        }

        annotation { "Name" : "Result", "Default" : EditSurfaceResult.REPLACE_FACE }
        definition.result is EditSurfaceResult;
    }
    {
        if (isQueryEmpty(context, definition.face))
        {
            throw regenError("Select a face to edit.", ["face"]);
        }

        const selectedFaces = evaluateQuery(context, definition.face);
        const isMerge = size(selectedFaces) > 1;

        if (isMerge && definition.netSource == EditSurfaceNetSource.AS_READ)
        {
            throw regenError("Merging " ~ size(selectedFaces) ~ " faces into one patch smooths the creases between " ~
                    "them, and no single B-spline patch reproduces a crease exactly. Set \"Control net\" to a fit " ~
                    "mode, the same way Edit curve requires \"Approximate\" for a chain of edges.",
                ["face", "netSource"]);
        }

        var extraction = undefined;
        var surface;
        var mergeResult = undefined;
        if (isMerge)
        {
            mergeResult = buildMergedSurface(context, definition, selectedFaces);
            surface = mergeResult.surface;
        }
        else
        {
            extraction = readSurfaceAndTrim(context, definition);
            surface = normalizeSurfaceDefinition(extraction.surface);
        }

        // The trim loops live in the surface's PARAMETER space, so they stay valid only for as long
        // as the parameter DOMAIN does. Captured here and compared after.
        const domainBeforeEdits = surfaceDomains(surface);
        const countsAsRead = fundamentalControlPointCounts(surface);

        // The seams a merge must keep as knot lines. The fit collapses them to multiplicity 1 as part
        // of its own projection, which is the merge's only lossy step.
        surface = prepareSurface(context, surface, definition,
            isMerge ? mergeResult.seamParameters : []);

        // Measured against the real faces, before any control point edit moves the surface on
        // purpose, and before REPLACE_FACE consumes the faces it is measured against. The tolerance
        // fit has already measured the net it settled on, so that number is reused where it exists.
        const certifiedDeviation = surface.certifiedDeviation != undefined ? surface.certifiedDeviation :
            (definition.approximationShowDeviation || isMerge ?
                certifiedDeviationAgainstFaces(context, surface, definition.face) : undefined);
        if (definition.approximationShowDeviation)
        {
            setFeatureComputedParameter(context, id, { "name" : "maxDeviation", "value" : certifiedDeviation });
        }

        if (definition.editControlPoints)
        {
            //   surfaceBeforeEdits - prepared, nothing applied. The frame the manipulators read.
            //   committedSurface   - the stored point overrides applied. The triad's base.
            //   surface            - committed plus the live transform. What gets emitted.
            const surfaceBeforeEdits = surface;
            const committedSurface = applyControlPointEdits(context, surface, definition.controlPointEdits);
            if (definition.editPointMode == EditPointMode.XYZ)
            {
                surface = applySelectionTransform(committedSurface, surfaceBeforeEdits, definition);
                showSelectionTransformManipulator(context, id, definition, committedSurface, surfaceBeforeEdits);
            }
            else
            {
                surface = committedSurface;
                showUVNTangentEditManipulators(context, id, surfaceBeforeEdits, surface, definition);
            }
        }
        showIndexManipulators(context, id, surface, definition);

        showControlNet(context, surface);
        updateSurfaceData(context, id, surface, countsAsRead);

        // Fitting to a count is the one step that can MOVE the surface without being asked to hold an
        // accuracy, so the price is always stated rather than left to be discovered. The tolerance
        // fit states its own price through the deviation below.
        if (definition.netSource == EditSurfaceNetSource.FIT_TO_COUNT &&
            surface.deviation != undefined && surface.deviation > 0 * meter)
        {
            reportFeatureInfo(context, id, "Fitting to " ~ definition.uControlPointCount ~ " x " ~
                definition.vControlPointCount ~ " control points moved the surface by up to " ~
                toString(surface.deviation) ~ ". Raise the counts to reduce that.");
        }
        // The tolerance could not be met inside the requested budget, so the budget is what the
        // result honours.
        if (surface.budgetCapped == true)
        {
            reportFeatureWarning(context, id, "The closest fit within " ~ definition.approximationMaxUCPs ~ " x " ~
                definition.approximationMaxVCPs ~ " control points deviates from the input by " ~
                toString(certifiedDeviation) ~ ", above the requested tolerance of " ~
                toString(definition.approximationTolerance) ~ ". Raise the maximums, or accept the deviation.",
                ["approximationMaxUCPs", "approximationMaxVCPs"]);
        }
        // The other step that moves the surface, reported separately: it also changes the u/v
        // parameterization, which no other step here does.
        if (surface.reparameterized == true)
        {
            reportFeatureInfo(context, id, "A closed (periodic) direction was re-fitted onto an even, arc-length " ~
                "knot vector, moving the surface by up to " ~ toString(surface.uniformizationDeviation) ~
                ". This also re-maps u and v.");
        }
        if (surface.uniformizationCapped == true)
        {
            reportFeatureWarning(context, id, "Evening out a closed (periodic) direction hit the control point " ~
                "ceiling before it reached the requested tolerance. The deviation reported is what was achieved, " ~
                "not what was asked for. Raise the tolerance.", ["approximationTolerance"]);
        }
        if (surface.periodicBudgetSkipped == true)
        {
            reportFeatureWarning(context, id, "A closed (periodic) direction is above the requested control point " ~
                "count and was left at its own count. Removing knots from a closed direction has to preserve the " ~
                "wrap, which is not built yet; refining a closed direction upward is unaffected and works.");
        }
        if (surface.elevationBelowCurrent == true)
        {
            reportFeatureInfo(context, id, "The elevation target is at or below the degree the surface already " ~
                "carries in that direction, so it was left alone. Degree elevation only raises.");
        }

        // One id generator for every operation this feature performs, disambiguated by the
        // selected face so downstream references survive a regeneration. The number of operations
        // varies with which path runs, so order-based identity would not.
        const disambiguatedId = getDisambiguatedIncrementingId(context, id + "op");
        const idGenerator = function()
            {
                return disambiguatedId(definition.face);
            };

        if (isMerge)
        {
            const templateId = emitSurface(context, idGenerator, surface);

            // The assembly and the fit are reported as one number: the seams are smoothed inside the
            // fit, so there is no separate heal cost to attribute.
            reportFeatureInfo(context, id, "Merged " ~ size(selectedFaces) ~ " faces across " ~ mergeResult.seamCount ~
                " seam(s), joined within " ~ toString(mergeResult.joinDeviation) ~ ". Certified worst deviation from " ~
                "the original faces: " ~ toString(certifiedDeviation) ~ ".");

            if (definition.result == EditSurfaceResult.REPLACE_FACE)
            {
                // All selected faces at once: opReplaceFace substitutes the surface beneath every
                // one of them and heals the shared boundaries against the unselected neighbours.
                replaceTargetFace(context, id, idGenerator, definition.face, templateId);
            }
            else if (definition.result == EditSurfaceResult.NEW_BODY_TRIMMED)
            {
                reportFeatureInfo(context, id, "A merged patch has no extracted trim loops yet, so the trimmed " ~
                    "result mode produced the untrimmed patch. Trimming the merge to the strip's outline is the " ~
                    "next piece.");
            }
        }
        else if (definition.result == EditSurfaceResult.NEW_BODY_TRIMMED)
        {
            emitTrimmedSurface(context, id, idGenerator, surface, extraction, domainBeforeEdits);
        }
        else
        {
            const templateId = emitSurface(context, idGenerator, surface);
            if (definition.result == EditSurfaceResult.REPLACE_FACE)
            {
                replaceTargetFace(context, id, idGenerator, definition.face, templateId);
            }
        }
    }, { "netSource" : EditSurfaceNetSource.AS_READ,
            "approximationUDegree" : 3, "approximationVDegree" : 3,
            "approximationMaxUCPs" : 15, "approximationMaxVCPs" : 15,
            "elevate" : false, "editControlPoints" : false, "showDetails" : true,
            "approximationShowDeviation" : false,
            "editPointMode" : EditPointMode.XYZ, "selectionScope" : EditSurfaceSelectionScope.POINT,
            "selectedIndices" : [], "controlPointEdits" : [],
            "selectedUIndex" : 0, "selectedVIndex" : 0,
            "selectionRotation" : IDENTITY_ROTATION,
            "selectionTranslateX" : 0 * meter, "selectionTranslateY" : 0 * meter, "selectionTranslateZ" : 0 * meter,
            "result" : EditSurfaceResult.REPLACE_FACE });
// `planarizeSelection` is absent from the defaults above: isButton is satisfied by the value being
// undefined, and giving it a default would turn the button into an ordinary parameter.

//==================================================================
//======================== Input Processing ========================
//==================================================================

/**
 * Read the face's B-spline definition. A SPLINE face has one exactly; any other surface type is
 * converted by the kernel at KERNEL_READ_TOLERANCE.
 *
 * surfaceType reports how the kernel STORES the surface, so an extruded or revolved spline profile
 * comes back EXTRUDED or REVOLVED and is converted here.
 */
function readSurfaceDefinition(context is Context, definition is map) returns map
{
    return readFaceSurface(context, definition, definition.face);
}

/** The same read for an EXPLICIT face, so each chain face in a merge is read the same way. */
function readFaceSurface(context is Context, definition is map, face is Query) returns map
{
    const surfaceDefinition = evSurfaceDefinition(context, { "face" : face });
    if (surfaceDefinition.surfaceType == SurfaceType.SPLINE)
    {
        return surfaceDefinition;
    }

    // No tolerance key: the evaluator's own default is KERNEL_READ_TOLERANCE.
    return evApproximateBSplineSurface(context, { "face" : face }).bSplineSurface;
}

/**
 * Read the surface together with its trim loops as a matched pair, both from
 * evApproximateBSplineSurface so the 2D loops are expressed in the parameter space of the surface
 * returned with them.
 *
 * @returns {map} : `surface`; `outerLoop`, an array of 2D BSplineCurves forming one closed loop and
 *                  possibly empty; `innerLoops`, an array OF such loops, one per hole
 */
function readSurfaceAndTrim(context is Context, definition is map) returns map
{
    if (definition.result != EditSurfaceResult.NEW_BODY_TRIMMED)
    {
        return { "surface" : readSurfaceDefinition(context, definition), "outerLoop" : [], "innerLoops" : [] };
    }

    const approximation = evApproximateBSplineSurface(context, { "face" : definition.face });
    return {
            "tolerance" : KERNEL_READ_TOLERANCE,
            "surface" : approximation.bSplineSurface,
            "outerLoop" : approximation.boundaryBSplineCurves == undefined ? [] : approximation.boundaryBSplineCurves,
            "innerLoops" : approximation.innerLoopBSplineCurves == undefined ? [] : approximation.innerLoopBSplineCurves
        };
}

/**
 * True when a PERIODIC direction sits above its requested STORED control point count, which is the
 * one case no sizing here can serve: the clamped projection cannot touch a closed direction, and
 * knot removal there would have to preserve the wrap overlap, which is not built. Recorded on the
 * prepared surface for the feature body to report rather than silently ignored.
 */
function periodicDirectionOverBudget(surface is map, targetUCount is number, targetVCount is number) returns boolean
{
    const uOver = targetUCount > 0 && surface.isUPeriodic == true && size(surface.controlPoints) > targetUCount;
    const vOver = targetVCount > 0 && surface.isVPeriodic == true && size(surface.controlPoints[0]) > targetVCount;
    return uOver || vOver;
}

/**
 * Bring the read net to the degree and density the definition asks for.
 *
 * Degree comes from Elevate and applies whichever control net mode is in force. Density comes from
 * the mode, and the three modes are alternatives rather than stages: AS_READ leaves it alone,
 * FIT_TO_TOLERANCE derives it from the tolerance, FIT_TO_COUNT is given it directly.
 *
 * Elevation runs before any density work, since elevation adds control points in proportion to the
 * segment count it is handed.
 */
function prepareSurface(context is Context, surface is map, definition is map, seamParameters is array) returns map
{
    // The degree the net is built at. FIT_TO_TOLERANCE names it outright and may LOWER it, which is
    // what reachTargetDegrees is for; the other modes keep the degree the surface arrived with.
    const baseUDegree = definition.netSource == EditSurfaceNetSource.FIT_TO_TOLERANCE ?
        definition.approximationUDegree : surface.uDegree;
    const baseVDegree = definition.netSource == EditSurfaceNetSource.FIT_TO_TOLERANCE ?
        definition.approximationVDegree : surface.vDegree;

    // Elevation is orthogonal to the net source and applies in all three modes. It only raises: a
    // target at or below the degree already chosen is recorded for the feature body to report.
    const targetUDegree = definition.elevate ? max(baseUDegree, definition.uElevationDegree) : baseUDegree;
    const targetVDegree = definition.elevate ? max(baseVDegree, definition.vElevationDegree) : baseVDegree;
    const elevationBelowCurrent = definition.elevate &&
        (definition.uElevationDegree <= baseUDegree || definition.vElevationDegree <= baseVDegree);

    var prepared;
    if (definition.netSource == EditSurfaceNetSource.FIT_TO_TOLERANCE)
    {
        prepared = fitSurfaceToTolerance(context, surface, definition, targetUDegree, targetVDegree, seamParameters);
    }
    else if (definition.netSource == EditSurfaceNetSource.FIT_TO_COUNT)
    {
        checkControlPointCounts(definition, targetUDegree, targetVDegree, seamParameters);
        prepared = fitSurfaceToControlPointCounts(surface, definition, targetUDegree, targetVDegree, seamParameters);
    }
    else
    {
        prepared = prepareSurfaceForDeformation(surface, targetUDegree, targetVDegree, 0, 0);
    }

    prepared.elevationBelowCurrent = elevationBelowCurrent;
    return prepared;
}

/**
 * Throw by name on a requested control point count a direction cannot hold. A direction of degree p
 * needs at least p + 1 control points, so the floor moves with the degree and cannot be expressed in
 * SURFACE_CONTROL_POINT_COUNT_BOUND. Mirrors approximationUtils.fs's checkApproximationParameters.
 *
 * A merge raises the U floor further: every seam has to survive as a knot line, and each one costs a
 * control point on top of the degree's own p + 1.
 */
function checkControlPointCounts(definition is map, targetUDegree is number, targetVDegree is number,
    seamParameters is array)
{
    if (definition.uControlPointCount < targetUDegree + 1)
    {
        throw regenError("A U direction of degree " ~ targetUDegree ~ " needs at least " ~ (targetUDegree + 1) ~
                " control points.", ["uControlPointCount"]);
    }
    if (definition.vControlPointCount < targetVDegree + 1)
    {
        throw regenError("A V direction of degree " ~ targetVDegree ~ " needs at least " ~ (targetVDegree + 1) ~
                " control points.", ["vControlPointCount"]);
    }
    checkSeamBudget(seamParameters, targetUDegree, definition.uControlPointCount, "uControlPointCount");
}

/** Throw by name when the U budget cannot even hold one knot line per seam. Named separately because
    the tolerance mode spends the same floor out of a differently named parameter. */
function checkSeamBudget(seamParameters is array, targetUDegree is number, budget is number, parameterName is string)
{
    const floorCount = targetUDegree + 1 + size(seamParameters);
    if (size(seamParameters) > 0 && budget < floorCount)
    {
        throw regenError("Merging across " ~ size(seamParameters) ~ " seam(s) at U degree " ~ targetUDegree ~
                " needs at least " ~ floorCount ~ " U control points: one knot line per seam on top of the " ~
                (targetUDegree + 1) ~ " the degree itself costs.", [parameterName]);
    }
}

//==================================================================
//================== Sizing the net by projection ==================
//==================================================================
// Both fit modes ask the same question - which spline space should this surface live in - and answer
// it the same way: least-squares projection onto a target space (projectSurfaceOntoKnotVectors),
// with the target's knots placed where the projection's own residual says the space is too poor.
// This is the feature's only lossy step; everything upstream of it is exact.
//
// A merge's seams arrive as knot lines at multiplicity == degree and are collapsed to multiplicity 1
// inside this projection, so smoothing a seam and sizing the net are one operation against one
// budget. Forcing C^(degree-1) across a crease of angle theta rounds that corner inside the spans the
// seam knot supports, and the displacement goes as those spans' PHYSICAL width times theta - so the
// corner tightens as the budget shortens those spans, and no crease is too deep to smooth.
//
// PROJECTION RATHER THAN KNOT REMOVAL. Removal walks a sequence of local eliminations and lands on A
// member of the coarser space; the projection lands on the BEST one, with a structural error bound
// rather than a sampled one. The module's CLAMPED SIMPLIFICATION block comment carries the
// derivation, and NURBS Book A5.8's per-removal bound is the same inequality applied once per
// elimination. The corollary this feature rests on: a larger target space CONTAINS the smaller one,
// so its best member is at least as close - more control points cannot be worse.
//
// DIRECTIONS ARE FITTED ONE AT A TIME, the other held on its own knots - the identity, which
// projectSurfaceOntoKnotVectors takes as a fast path. A residual measured with both directions moving
// does not say which of them is short. The price is two projections against one tolerance, so the
// bound on the pair is their SUM, and V is given whatever U did not spend.

/** How many refinement rounds the tolerance fit may take. Each round bisects every span still over
    the tolerance, and across a crease the error goes as the span's physical width, so the round
    count is logarithmic in how far off the tolerance still is. */
const TOLERANCE_REFINEMENT_ROUNDS = 10;

/** How many rounds a count fit spreads its control point budget over. More than one because the
    residual measured on the starting net only says where the surface is short of THAT net; each
    round re-measures on the net as it stands and places the rest of the budget against it. */
const COUNT_ALLOCATION_ROUNDS = 3;

/** Spans carrying less than this share of the worst residual get no part of a count fit's budget.
    The count is a budget to spend where the surface is short, not to spread evenly. */
const RESIDUAL_ALLOCATION_FLOOR = 0.1;

/** The share of the tolerance the U fit may spend before V is fitted. V is then given the remainder
    the U fit actually left, so the pair honours the tolerance rather than each direction honouring
    it separately. */
const U_TOLERANCE_SHARE = 0.5;

/** A floor under V's share, for a U fit that used the whole tolerance and would otherwise hand V
    nothing to work to. */
const MINIMUM_DIRECTION_TOLERANCE_SHARE = 0.1;

/** No span is subdivided into pieces narrower than this share of the direction's domain: knots
    closer together than KNOT_PARAMETER_TOLERANCE are not distinct knots at all. */
const MINIMUM_SPAN_WIDTH_SHARE = 1e-6;

/** The largest target one direction's projection is asked to solve for.

    The projection factors an n x n normal matrix and solves it against one right-hand side per
    common-refinement control point, dense and without exploiting the band, so the cost grows as n^2
    per solve. Sixty is where that stops being interactive.

    A requested count above this is still delivered in full: the fit places its sixty where the
    residual wants them and exact knot insertion supplies the rest. A tolerance the fit cannot reach
    inside sixty comes back as an unmet tolerance. */
const PROJECTION_TARGET_CEILING = 60;

/**
 * Size the net so its MEASURED deviation from the input faces stays within
 * `definition.approximationTolerance`, spending up to the requested control point maximums to get
 * there.
 *
 * Degree is reached first, since every later step works under it. A closed direction is then sized
 * by the arc-length refit, the only route that preserves the wrap; the clamped directions are sized
 * by the projection fit.
 *
 * @param seamParameters {array} : U parameters that must stay knot lines - a merge's seams, empty
 *                                 for a single face
 * @returns {map} : the surface, plus `deviation`, `certifiedDeviation`, `budgetCapped`,
 *                  `uniformizationDeviation`, `reparameterized`, `uniformizationCapped` and
 *                  `periodicBudgetSkipped`
 */
function fitSurfaceToTolerance(context is Context, surface is map, definition is map,
    targetUDegree is number, targetVDegree is number, seamParameters is array) returns map
{
    const tolerance = definition.approximationTolerance;

    // Elevation is deliberately unminimized, so the knots it leaves behind are removable for
    // nothing. Sweeping them here is exact, and it shrinks the common refinement every projection
    // below has to solve against - which is the projection's whole cost.
    const atDegree = removeRedundantSurfaceKnots(reachTargetDegrees(surface, targetUDegree, targetVDegree),
        TOLERANCE.zeroLength * meter);

    const uniformization = uniformizePeriodicSurfaceDirections(atDegree, tolerance);
    const evened = uniformization.uniformized == true ? uniformization : atDegree;

    const maxUCount = definition.approximationMaxUCPs + (evened.isUPeriodic == true ? targetUDegree : 0);
    const maxVCount = definition.approximationMaxVCPs + (evened.isVPeriodic == true ? targetVDegree : 0);
    checkSeamBudget(seamParameters, targetUDegree, maxUCount, "approximationMaxUCPs");

    const uFit = fitDirectionToTolerance(evened, true, seamParameters, maxUCount, tolerance * U_TOLERANCE_SHARE);
    const vTolerance = max(tolerance - uFit.deviation, tolerance * MINIMUM_DIRECTION_TOLERANCE_SHARE);
    const vFit = fitDirectionToTolerance(uFit.surface, false, [], maxVCount, vTolerance);

    // The fit bounds itself structurally, from control nets alone. The number reported to the user is
    // the kernel's closest-point measurement against the real faces, taken once on the net the fit
    // settled on, so it also carries whatever the assembly of a merge cost.
    var fitted = vFit.surface;
    fitted.deviation = uFit.deviation + vFit.deviation;
    fitted.certifiedDeviation = certifiedDeviationAgainstFaces(context, fitted, definition.face);
    fitted.budgetCapped = fitted.certifiedDeviation > tolerance;
    fitted.periodicBudgetSkipped = periodicDirectionOverBudget(fitted, maxUCount, maxVCount);
    // Re-attached rather than relied on to survive the intervening calls, each of which returns a
    // map derived from its input.
    fitted.uniformizationDeviation = uniformization.uniformized == true ? uniformization.deviation : 0 * meter;
    fitted.reparameterized = uniformization.uniformized == true;
    fitted.uniformizationCapped = uniformization.uniformizationCapped == true;
    return fitted;
}

/**
 * Give each direction exactly the requested number of control points, and get as close to `surface`
 * as that number allows.
 *
 * A direction already at or below its count with no seam to collapse only needs knot INSERTION,
 * which is exact and costs nothing; that case is left to the top-up refinement at the end. Every
 * other direction is fitted, so the count buys accuracy monotonically instead of being spent on a
 * sequence of local knot removals whose damage a later refinement cannot undo.
 *
 * @returns {map} : the surface, plus `deviation` and `periodicBudgetSkipped`
 */
function fitSurfaceToControlPointCounts(surface is map, definition is map, targetUDegree is number,
    targetVDegree is number, seamParameters is array) returns map
{
    // Clean the representation before sizing it, so the fit reads the smallest exact net. The
    // tolerance is tight: this step is meant to cost nothing.
    const cleaned = removeRedundantSurfaceKnots(surface, TOLERANCE.zeroLength * meter);

    // Elevation adds control points in proportion to the segment count it is handed, so it runs
    // before any density work rather than after it.
    const elevated = elevateSurfaceDegrees(cleaned, targetUDegree, targetVDegree);

    // The count controls are quoted in EDITABLE control points, so periodic padding is added back
    // here, against the TARGET degree rather than the current one.
    const targetUCount = definition.uControlPointCount + (elevated.isUPeriodic == true ? targetUDegree : 0);
    const targetVCount = definition.vControlPointCount + (elevated.isVPeriodic == true ? targetVDegree : 0);

    const uFit = fitDirectionToCount(elevated, true, seamParameters, targetUCount);
    const vFit = fitDirectionToCount(uFit.surface, false, [], targetVCount);

    // Whatever a fit left short - a direction it declined to touch, or one whose last round could not
    // place a knot - is topped up by exact insertion, so the result lands on the number the user
    // typed. Insertion cannot move the surface, so this cannot cost anything.
    var fitted = refineSurfaceToControlPointCounts(vFit.surface, targetUCount, targetVCount);
    fitted.deviation = uFit.deviation + vFit.deviation;
    fitted.periodicBudgetSkipped = periodicDirectionOverBudget(fitted, targetUCount, targetVCount);
    return fitted;
}

/**
 * Fit one direction to `tolerance`, growing its target space a round at a time and stopping at the
 * first space that holds - the coarsest net the search visits within the tolerance, since the target
 * only ever grows.
 *
 * @returns {map} : `surface` and `deviation` (the structural bound this direction contributed)
 */
function fitDirectionToTolerance(surface is map, isUDirection is boolean, mandatoryParameters is array,
    budget is number, tolerance is ValueWithUnits) returns map
{
    const degree = isUDirection ? surface.uDegree : surface.vDegree;
    if (isUDirection ? surface.isUPeriodic == true : surface.isVPeriodic == true)
    {
        // A closed direction is sized by uniformizePeriodicSurfaceDirections, whose projection is
        // cyclic; the clamped projection cannot touch it.
        return { "surface" : surface, "deviation" : 0 * meter };
    }

    const knots = isUDirection ? surface.uKnots : surface.vKnots;
    var target = initialTargetKnots(knots, degree, mandatoryParameters);
    // A budget below what the degree alone costs is not a budget the direction can honour; the
    // starting net is then the floor, and the deviation the feature reports says what that cost.
    const ceiling = max(min(budget, PROJECTION_TARGET_CEILING), size(target) - degree - 1);
    var fitted = projectOntoDirection(surface, isUDirection, target);

    for (var round = 0; round < TOLERANCE_REFINEMENT_ROUNDS; round += 1)
    {
        if (fitted.deviation <= tolerance)
        {
            break;
        }
        const room = ceiling - (size(target) - degree - 1);
        if (room <= 0)
        {
            break;
        }
        const spans = targetSpanResiduals(target, degree, directionResidualProfile(fitted, isUDirection));
        const insertions = insertionsFromSplitCounts(spans, splitCountsOverTolerance(spans, tolerance, room), knots, degree);
        if (size(insertions) == 0)
        {
            break;
        }
        target = knotsWithInsertions(target, insertions);
        fitted = projectOntoDirection(surface, isUDirection, target);
    }
    return { "surface" : fitted, "deviation" : fitted.deviation };
}

/**
 * Fit one direction to exactly `targetCount` control points, placing them where the residual says
 * the surface needs them.
 *
 * A direction that is already inside the count and has no knot line it is obliged to collapse is
 * returned untouched, for the caller's exact refinement to bring up to the count - fitting it would
 * throw away an exact representation to approximate the same shape.
 *
 * The starting space is the source's own knots with the mandatory parameters collapsed to
 * multiplicity one whenever the count can hold it, since that is the closest space to the surface
 * that satisfies what the fit is obliged to change. A count too small for it starts from
 * initialTargetKnots and places every knot by measurement instead.
 *
 * @returns {map} : `surface` and `deviation` (the structural bound this direction contributed)
 */
function fitDirectionToCount(surface is map, isUDirection is boolean, mandatoryParameters is array,
    targetCount is number) returns map
{
    const degree = isUDirection ? surface.uDegree : surface.vDegree;
    const knots = isUDirection ? surface.uKnots : surface.vKnots;
    const currentCount = size(knots) - degree - 1;
    if ((isUDirection ? surface.isUPeriodic == true : surface.isVPeriodic == true) ||
        (currentCount <= targetCount && size(mandatoryParameters) == 0))
    {
        return { "surface" : surface, "deviation" : 0 * meter };
    }

    const minimalTarget = initialTargetKnots(knots, degree, mandatoryParameters);
    const ceiling = max(min(targetCount, PROJECTION_TARGET_CEILING), size(minimalTarget) - degree - 1);
    const collapsed = seamsCollapsedToSimpleKnots(knots, degree, mandatoryParameters);

    var target = size(collapsed) - degree - 1 <= ceiling ? collapsed : minimalTarget;
    var fitted = projectOntoDirection(surface, isUDirection, target);

    for (var round = 0; round < COUNT_ALLOCATION_ROUNDS; round += 1)
    {
        const room = ceiling - (size(target) - degree - 1);
        if (room <= 0)
        {
            break;
        }
        const spans = targetSpanResiduals(target, degree, directionResidualProfile(fitted, isUDirection));
        // Spend a share of what is left this round and the rest on the rounds after it, rounded so
        // the last round spends everything. Committing the whole budget off the first residual would
        // place it against a net that no longer exists once the first knots land.
        const share = ceil(room / (COUNT_ALLOCATION_ROUNDS - round));
        const insertions = insertionsFromSplitCounts(spans, splitCountsByResidual(spans, share), knots, degree);
        if (size(insertions) == 0)
        {
            break;
        }
        target = knotsWithInsertions(target, insertions);
        fitted = projectOntoDirection(surface, isUDirection, target);
    }
    return { "surface" : fitted, "deviation" : fitted.deviation };
}

/** Project `surface` onto `targetKnots` in one direction, holding the other on its own knots. */
function projectOntoDirection(surface is map, isUDirection is boolean, targetKnots is array) returns map
{
    return isUDirection ?
        projectSurfaceOntoKnotVectors(surface, targetKnots, surface.vKnots) :
        projectSurfaceOntoKnotVectors(surface, surface.uKnots, targetKnots);
}

/** The residual profile of the direction that was just projected. */
function directionResidualProfile(projected is map, isUDirection is boolean) returns array
{
    return isUDirection ? projected.uResidualProfile : projected.vResidualProfile;
}

/**
 * The knot vector the fit starts from: clamped ends over the same domain, plus one simple knot at
 * each parameter the result MUST keep a knot line at - a merge's seams, and nothing else.
 *
 * None of the source's own knot structure is carried over, which is what separates a fit from a
 * reduction: the rounds that follow decide where knots belong by measuring, and they can only add, so
 * the starting net is also the floor the budget is spent from. Seeding it with the source's
 * breakpoints would put a densely-read face past its budget before a single knot had been placed.
 *
 * A seam is mandatory on both counts: collapsing it to multiplicity one IS the merge, and a crease
 * needs a knot line there to bend at.
 */
function initialTargetKnots(knots is array, degree is number, mandatoryParameters is array) returns array
{
    const domain = knotDomain(knots, degree);
    const interior = ascendingDistinctInterior(mandatoryParameters, domain);
    return concatenateArrays([makeArray(degree + 1, domain.start), interior, makeArray(degree + 1, domain.end)]);
}

/** `knots` with every value in `mandatoryParameters` reduced to multiplicity one - the source's own
    structure, with exactly the knot lines the fit is obliged to smooth collapsed and nothing else
    touched. */
function seamsCollapsedToSimpleKnots(knots is array, degree is number, mandatoryParameters is array) returns array
{
    var collapsed = [];
    for (var index = 0; index < size(knots); index += 1)
    {
        var isRepeat = false;
        for (var parameter in mandatoryParameters)
        {
            if (abs(knots[index] - parameter) <= KNOT_PARAMETER_TOLERANCE && size(collapsed) > 0 &&
                abs(collapsed[size(collapsed) - 1] - parameter) <= KNOT_PARAMETER_TOLERANCE)
            {
                isRepeat = true;
            }
        }
        if (!isRepeat)
        {
            collapsed = append(collapsed, knots[index]);
        }
    }
    return collapsed;
}

/** `parameters` strictly inside `domain`, ascending, with duplicates dropped. */
function ascendingDistinctInterior(parameters is array, domain is map) returns array
{
    var ordered = [];
    for (var parameter in parameters)
    {
        if (parameter - domain.start <= KNOT_PARAMETER_TOLERANCE || domain.end - parameter <= KNOT_PARAMETER_TOLERANCE)
        {
            continue;
        }
        var position = 0;
        var duplicate = false;
        for (var index = 0; index < size(ordered); index += 1)
        {
            if (abs(ordered[index] - parameter) <= KNOT_PARAMETER_TOLERANCE)
            {
                duplicate = true;
            }
            if (ordered[index] < parameter)
            {
                position = index + 1;
            }
        }
        if (!duplicate)
        {
            ordered = concatenateArrays([subArray(ordered, 0, position), [parameter],
                        subArray(ordered, position, size(ordered))]);
        }
    }
    return ordered;
}

/**
 * The worst residual sitting in each span of `targetKnots`, read off the per-index profile one
 * projection returns.
 *
 * A residual is attributed to the span containing its Greville abscissa - the parameter its control
 * point effectively lives at - and to both neighbours when it lands on a knot, since the error there
 * belongs to neither span alone.
 *
 * @returns {array} : one `{start, end, residual}` per span of positive width, in order
 */
function targetSpanResiduals(targetKnots is array, degree is number, profile is array) returns array
{
    var starts = [];
    var ends = [];
    for (var index = degree; index < size(targetKnots) - degree - 1; index += 1)
    {
        if (targetKnots[index + 1] - targetKnots[index] > KNOT_PARAMETER_TOLERANCE)
        {
            starts = append(starts, targetKnots[index]);
            ends = append(ends, targetKnots[index + 1]);
        }
    }

    var residuals = makeArray(size(starts), 0 * meter);
    for (var entry in profile)
    {
        for (var spanIndex = 0; spanIndex < size(starts); spanIndex += 1)
        {
            if (entry.parameter >= starts[spanIndex] - KNOT_PARAMETER_TOLERANCE &&
                entry.parameter <= ends[spanIndex] + KNOT_PARAMETER_TOLERANCE)
            {
                residuals[spanIndex] = max(residuals[spanIndex], entry.residual);
            }
        }
    }

    var spans = makeArray(size(starts), 0);
    for (var spanIndex = 0; spanIndex < size(starts); spanIndex += 1)
    {
        spans[spanIndex] = { "start" : starts[spanIndex], "end" : ends[spanIndex], "residual" : residuals[spanIndex] };
    }
    return spans;
}

/**
 * One split for every span whose residual is above `tolerance`, worst first, up to `room` of them.
 *
 * Refining only the spans that actually violate is what keeps the result the coarsest net within the
 * tolerance rather than a uniformly fine one, and bisecting each of them once per round is what makes
 * the round count logarithmic: across a crease the displacement goes as the span's physical width, so
 * halving the width halves the error.
 */
function splitCountsOverTolerance(spans is array, tolerance is ValueWithUnits, room is number) returns array
{
    var splitCounts = makeArray(size(spans), 0);
    var placed = 0;
    while (placed < room)
    {
        var chosen = -1;
        for (var spanIndex = 0; spanIndex < size(spans); spanIndex += 1)
        {
            if (splitCounts[spanIndex] == 0 && spans[spanIndex].residual > tolerance &&
                (chosen == -1 || spans[spanIndex].residual > spans[chosen].residual))
            {
                chosen = spanIndex;
            }
        }
        if (chosen == -1)
        {
            break;
        }
        splitCounts[chosen] = 1;
        placed += 1;
    }
    return splitCounts;
}

/**
 * `share` splits distributed across `spans` in proportion to the residual each carries, by largest
 * remainder, ignoring anything below RESIDUAL_ALLOCATION_FLOOR of the worst.
 *
 * Proportional rather than one span per round because a count is a budget to SPEND: bisecting the
 * single worst span per projection would need one projection per control point, and it is that cost
 * which kept the requested count from ever being reached.
 */
function splitCountsByResidual(spans is array, share is number) returns array
{
    var splitCounts = makeArray(size(spans), 0);
    var peak = 0 * meter;
    for (var span in spans)
    {
        peak = max(peak, span.residual);
    }
    if (peak <= 0 * meter || share <= 0)
    {
        return splitCounts;
    }

    var total = 0 * meter;
    for (var span in spans)
    {
        if (span.residual >= RESIDUAL_ALLOCATION_FLOOR * peak)
        {
            total = total + span.residual;
        }
    }

    var remainders = makeArray(size(spans), 0);
    var placed = 0;
    for (var spanIndex = 0; spanIndex < size(spans); spanIndex += 1)
    {
        if (spans[spanIndex].residual < RESIDUAL_ALLOCATION_FLOOR * peak)
        {
            continue;
        }
        const exact = share * spans[spanIndex].residual / total;
        splitCounts[spanIndex] = floor(exact);
        remainders[spanIndex] = exact - splitCounts[spanIndex];
        placed += splitCounts[spanIndex];
    }

    while (placed < share)
    {
        var chosen = -1;
        for (var spanIndex = 0; spanIndex < size(spans); spanIndex += 1)
        {
            if (spans[spanIndex].residual >= RESIDUAL_ALLOCATION_FLOOR * peak &&
                (chosen == -1 || remainders[spanIndex] > remainders[chosen]))
            {
                chosen = spanIndex;
            }
        }
        if (chosen == -1)
        {
            break;
        }
        splitCounts[chosen] = splitCounts[chosen] + 1;
        remainders[chosen] = -1;
        placed += 1;
    }
    return splitCounts;
}

/**
 * The new knot values a round of splitting places: each span divided into `splitCounts + 1` equal
 * parts, ascending.
 *
 * A span is never divided into pieces narrower than MINIMUM_SPAN_WIDTH_SHARE of the domain, since
 * knots closer together than the module's knot tolerance are not distinct knots and the refinement
 * operator would refuse them.
 */
function insertionsFromSplitCounts(spans is array, splitCounts is array, knots is array, degree is number) returns array
{
    const domain = knotDomain(knots, degree);
    const minimumWidth = (domain.end - domain.start) * MINIMUM_SPAN_WIDTH_SHARE;

    var insertions = [];
    for (var spanIndex = 0; spanIndex < size(spans); spanIndex += 1)
    {
        const width = spans[spanIndex].end - spans[spanIndex].start;
        var splits = splitCounts[spanIndex];
        while (splits > 0 && width / (splits + 1) < minimumWidth)
        {
            splits -= 1;
        }
        for (var step = 1; step <= splits; step += 1)
        {
            insertions = append(insertions, spans[spanIndex].start + width * step / (splits + 1));
        }
    }
    return insertions;
}

/** `knots` with the ascending `insertions` merged in, still ascending. Every inserted value lies
    strictly inside a span, so no existing multiplicity changes. */
function knotsWithInsertions(knots is array, insertions is array) returns array
{
    if (size(insertions) == 0)
    {
        return knots;
    }
    var merged = makeArray(size(knots) + size(insertions), 0);
    var knotIndex = 0;
    var insertionIndex = 0;
    for (var writeIndex = 0; writeIndex < size(merged); writeIndex += 1)
    {
        if (insertionIndex < size(insertions) &&
            (knotIndex >= size(knots) || insertions[insertionIndex] < knots[knotIndex]))
        {
            merged[writeIndex] = insertions[insertionIndex];
            insertionIndex += 1;
        }
        else
        {
            merged[writeIndex] = knots[knotIndex];
            knotIndex += 1;
        }
    }
    return merged;
}

/**
 * Bring both directions to the target degrees. Raising is exact degree elevation. LOWERING has to go
 * through a resample, since no exact operation removes a degree: the surface is sampled at the
 * Greville abscissae of a clamped knot vector built at the target degree and interpolated back over
 * those same knots, which reproduces the surface exactly wherever the lower degree can represent it.
 *
 * NEITHER direction is lowered on a surface that is periodic in either one. The interpolation is a
 * tensor fit over the whole grid and returns a clamped, non-rational surface, so it would declamp
 * the closed direction as well as the one being lowered. Such a surface keeps its degrees, and
 * raising still works normally.
 */
function reachTargetDegrees(surface is map, targetUDegree is number, targetVDegree is number) returns map
{
    const anyPeriodic = surface.isUPeriodic == true || surface.isVPeriodic == true;
    const lowersU = targetUDegree < surface.uDegree && !anyPeriodic;
    const lowersV = targetVDegree < surface.vDegree && !anyPeriodic;
    if (!lowersU && !lowersV)
    {
        return elevateSurfaceDegrees(surface, targetUDegree, targetVDegree);
    }

    const uDegree = lowersU ? targetUDegree : surface.uDegree;
    const vDegree = lowersV ? targetVDegree : surface.vDegree;

    // One control point per sample, so the sample counts ARE the counts of the rebuilt net. Holding
    // the current counts keeps the resample from coarsening on its own; sizing to the tolerance is
    // the caller's next step and the only step allowed to decide the density.
    const uCount = max(size(surface.controlPoints), uDegree + 1);
    const vCount = max(size(surface.controlPoints[0]), vDegree + 1);

    const uDomain = knotDomain(surface.uKnots, surface.uDegree);
    const vDomain = knotDomain(surface.vKnots, surface.vDegree);
    const uKnots = clampedUniformKnots(uDegree, uCount, uDomain.start, uDomain.end);
    const vKnots = clampedUniformKnots(vDegree, vCount, vDomain.start, vDomain.end);
    const uParameters = grevilleAbscissae(uKnots, uDegree);
    const vParameters = grevilleAbscissae(vKnots, vDegree);

    var grid = makeArray(uCount, 0);
    for (var uIndex = 0; uIndex < uCount; uIndex += 1)
    {
        var row = makeArray(vCount, WORLD_ORIGIN);
        for (var vIndex = 0; vIndex < vCount; vIndex += 1)
        {
            row[vIndex] = evaluateBSplineSurfacePoint(surface, uParameters[uIndex], vParameters[vIndex]);
        }
        grid[uIndex] = row;
    }

    const rebuilt = interpolateBSplineSurfaceThroughGridAtParameters(grid, uDegree, vDegree,
        uParameters, vParameters, uKnots, vKnots);

    // Only the lowered directions came down; anything still short of its target is raised here.
    return elevateSurfaceDegrees(normalizeSurfaceDefinition(rebuilt), targetUDegree, targetVDegree);
}

/** A clamped knot vector of `count` control points at `degree`, evenly spaced over the domain:
    degree + 1 copies of each end and count - degree - 1 interior values between them. */
function clampedUniformKnots(degree is number, count is number, start is number, end is number) returns array
{
    var knots = makeArray(degree + 1, start);
    const interiorCount = count - degree - 1;
    for (var index = 1; index <= interiorCount; index += 1)
    {
        knots = append(knots, start + (end - start) * index / (interiorCount + 1));
    }
    return concatenateArrays([knots, makeArray(degree + 1, end)]);
}

//==================================================================
//=============== Merging several faces into one patch =============
//==================================================================
// EXACT ASSEMBLY ONLY, on the faces' own B-spline definitions. Feature-side work is topology and
// orientation: order the faces into a strip along their shared edges, turn each piece so the chain
// runs +u with transverse directions aligned, and hand the ordered pieces to the module.
// concatenateBSplineSurfaces joins them with each seam at multiplicity == degree, which is the C0
// crease the faces genuinely have.
//
// Turning that into one smooth patch is the projection upstream in "Sizing the net by projection",
// not a step here. The seam parameters travel with the assembled surface for it to collapse.

/**
 * Which end of the chain to walk from, decided by geometry rather than by selection order, so the
 * same faces give the same patch however they were picked. The tiebreak is the lexicographically
 * smaller bounding-box minimum corner, falling back to selection order on an exact tie.
 */
function canonicalChainStart(context is Context, faces is array, chainEnds is array) returns number
{
    const firstCorner = evBox3d(context, { "topology" : faces[chainEnds[0]] }).minCorner;
    const secondCorner = evBox3d(context, { "topology" : faces[chainEnds[1]] }).minCorner;
    for (var axis = 0; axis < 3; axis += 1)
    {
        if (abs(firstCorner[axis] - secondCorner[axis]) > TOLERANCE.zeroLength * meter)
        {
            return firstCorner[axis] < secondCorner[axis] ? chainEnds[0] : chainEnds[1];
        }
    }
    return chainEnds[0];
}

/**
 * Order the selected faces into a chain by their shared edges. The result depends only on which
 * faces were selected, never on the order they were selected in - see canonicalChainStart.
 *
 * Throws by name on anything that is not a simple open chain: branching, disconnection, closed
 * rings, and pairs sharing more than one edge.
 *
 * @returns {map} : `orderedFaces` and `seamEdges`, seamEdges[i] joining orderedFaces[i] to [i + 1]
 */
function orderFacesIntoChain(context is Context, faces is array) returns map
{
    const faceCount = size(faces);
    var neighborLists = makeArray(faceCount, []);
    var seamEdgeByPair = {};
    for (var i = 0; i < faceCount; i += 1)
    {
        for (var j = i + 1; j < faceCount; j += 1)
        {
            const shared = evaluateQuery(context, qIntersection([
                            qAdjacent(faces[i], AdjacencyType.EDGE, EntityType.EDGE),
                            qAdjacent(faces[j], AdjacencyType.EDGE, EntityType.EDGE)]));
            if (size(shared) == 0)
            {
                continue;
            }
            if (size(shared) > 1)
            {
                throw regenError("Two of the selected faces share " ~ size(shared) ~ " edges, so the seam between " ~
                        "them is ambiguous. The merge currently needs each adjacent pair to meet along exactly one " ~
                        "edge.", ["face"]);
            }
            neighborLists[i] = append(neighborLists[i], j);
            neighborLists[j] = append(neighborLists[j], i);
            seamEdgeByPair[cellKey(i, j)] = shared[0];
        }
    }

    var chainEnds = [];
    for (var i = 0; i < faceCount; i += 1)
    {
        if (size(neighborLists[i]) == 0)
        {
            throw regenError("The selected faces are not all connected - at least one face shares no edge with any " ~
                    "other. Select a connected strip of faces.", ["face"]);
        }
        if (size(neighborLists[i]) > 2)
        {
            throw regenError("One of the selected faces meets " ~ size(neighborLists[i]) ~ " other selected faces. " ~
                    "The merge currently handles a STRIP - a chain of faces each meeting at most two others. Grids " ~
                    "and junctions are a later phase.", ["face"]);
        }
        if (size(neighborLists[i]) == 1)
        {
            chainEnds = append(chainEnds, i);
        }
    }
    if (size(chainEnds) != 2)
    {
        throw regenError("The selected faces form a closed ring, which needs the periodic concatenation path - not " ~
                "built yet. Leave one face out to open the ring.", ["face"]);
    }

    var order = makeArray(faceCount, -1);
    order[0] = canonicalChainStart(context, faces, chainEnds);
    var previous = -1;
    for (var step = 1; step < faceCount; step += 1)
    {
        const current = order[step - 1];
        var next = neighborLists[current][0];
        if (next == previous)
        {
            next = neighborLists[current][size(neighborLists[current]) - 1];
        }
        order[step] = next;
        previous = current;
    }
    // A disconnected selection where every face HAS a neighbour (two separate strips) walks one
    // strip and leaves the other untouched - catch it by the repeat.
    var visited = {};
    for (var index in order)
    {
        if (visited[index] == true)
        {
            throw regenError("The selected faces form more than one separate strip. Merge one strip at a time.", ["face"]);
        }
        visited[index] = true;
    }

    var orderedFaces = makeArray(faceCount, 0);
    var seamEdges = makeArray(faceCount - 1, 0);
    for (var step = 0; step < faceCount; step += 1)
    {
        orderedFaces[step] = faces[order[step]];
        if (step > 0)
        {
            seamEdges[step - 1] = seamEdgeByPair[cellKey(min(order[step - 1], order[step]), max(order[step - 1], order[step]))];
        }
    }
    return { "orderedFaces" : orderedFaces, "seamEdges" : seamEdges };
}

/**
 * Read one chain face as the sub-surface its TRIM occupies, rather than its whole underlying
 * surface, so a shared edge bounds the surface rather than landing in its interior.
 *
 * evApproximateBSplineSurface returns the surface and its trim loops in one parameter space. The
 * loops' UV bounding box is the face's own parameter rectangle, and extractSubSurface cuts to it
 * exactly. A face whose trim is not a UV-aligned rectangle gets its bounding box, which is larger
 * than the face, and identifySeamBoundary then refuses it.
 */
function readChainPieceSurface(context is Context, definition is map, face is Query) returns map
{
    const approximation = evApproximateBSplineSurface(context, { "face" : face });
    const surface = normalizeSurfaceDefinition(approximation.bSplineSurface);

    const outerLoop = approximation.boundaryBSplineCurves;
    if (outerLoop == undefined || size(outerLoop) == 0)
    {
        return surface; // untrimmed: the face IS the surface
    }

    const extent = loopUVExtent(outerLoop);
    const uDomain = knotDomain(surface.uKnots, surface.uDegree);
    const vDomain = knotDomain(surface.vKnots, surface.vDegree);
    const uStart = max(extent.uMin, uDomain.start);
    const uEnd = min(extent.uMax, uDomain.end);
    const vStart = max(extent.vMin, vDomain.start);
    const vEnd = min(extent.vMax, vDomain.end);

    // A trim that already fills the domain needs no cut; extractSubSurface skips whole-domain
    // requests anyway, but checking here keeps a degenerate box from ever reaching it.
    if (uEnd - uStart <= KNOT_PARAMETER_TOLERANCE || vEnd - vStart <= KNOT_PARAMETER_TOLERANCE)
    {
        return surface;
    }
    return extractSubSurface(surface, uStart, uEnd, vStart, vEnd);
}

/** The two 3D endpoints of a seam edge. A closed seam edge has no vertices and no endpoints -
    that is the closed-transverse case the concatenation names as unbuilt, so say so here. */
function seamEndpoints(context is Context, seamEdge is Query) returns array
{
    const vertices = evaluateQuery(context, qAdjacent(seamEdge, AdjacencyType.VERTEX, EntityType.VERTEX));
    if (size(vertices) != 2)
    {
        throw regenError("A seam between two of the selected faces is a closed curve (it has " ~ size(vertices) ~
                " endpoints instead of 2). Closed-section strips need the periodic concatenation path, which is not " ~
                "built yet.", ["face"]);
    }
    return [evVertexPoint(context, { "vertex" : vertices[0] }), evVertexPoint(context, { "vertex" : vertices[1] })];
}

/** The four corners of a piece's parameter domain, evaluated from its own definition - the
    module's evaluator, no kernel. */
function surfaceCorners(piece is map) returns map
{
    const uDomain = knotDomain(piece.uKnots, piece.uDegree);
    const vDomain = knotDomain(piece.vKnots, piece.vDegree);
    return {
            "uStartVStart" : evaluateBSplineSurfacePoint(piece, uDomain.start, vDomain.start),
            "uStartVEnd" : evaluateBSplineSurfacePoint(piece, uDomain.start, vDomain.end),
            "uEndVStart" : evaluateBSplineSurfacePoint(piece, uDomain.end, vDomain.start),
            "uEndVEnd" : evaluateBSplineSurfacePoint(piece, uDomain.end, vDomain.end)
        };
}

/**
 * Which parameter boundary of `piece` carries the seam whose 3D endpoints are `endpointPair`,
 * decided by corner matching: the seam boundary's two surface corners must coincide with the edge's
 * two endpoints, in either order. A face whose shared edge does not bound its surface fails here.
 */
function identifySeamBoundary(piece is map, endpointPair is array, tolerance is ValueWithUnits) returns map
{
    const corners = surfaceCorners(piece);
    const candidates = [
            { "boundary" : "U_START", "cornerA" : corners.uStartVStart, "cornerB" : corners.uStartVEnd },
            { "boundary" : "U_END", "cornerA" : corners.uEndVStart, "cornerB" : corners.uEndVEnd },
            { "boundary" : "V_START", "cornerA" : corners.uStartVStart, "cornerB" : corners.uEndVStart },
            { "boundary" : "V_END", "cornerA" : corners.uStartVEnd, "cornerB" : corners.uEndVEnd }
        ];
    var best = undefined;
    for (var candidate in candidates)
    {
        const forward = max(norm(candidate.cornerA - endpointPair[0]), norm(candidate.cornerB - endpointPair[1]));
        const crossed = max(norm(candidate.cornerA - endpointPair[1]), norm(candidate.cornerB - endpointPair[0]));
        const score = min(forward, crossed);
        if (best == undefined || score < best.score)
        {
            best = { "boundary" : candidate.boundary, "score" : score };
        }
    }
    if (best.score > tolerance)
    {
        throw regenError("A shared edge between the selected faces does not reach a parameter boundary of one " ~
                "face's surface (nearest boundary corners are " ~ toString(best.score) ~ " away). The strip merge " ~
                "needs four-sided pieces whose shared edges bound their surfaces - a trimmed face whose seam runs " ~
                "through its interior needs sub-surface extraction that is not wired in yet.", ["face"]);
    }
    return best;
}

/**
 * Read every chain face and turn each piece so the chain runs +u - piece k's u-end row meeting piece
 * k+1's u-start row - with all transverse (v) directions aligned. Pure reparameterization, so
 * orientation costs nothing.
 */
function orientedChainPieces(context is Context, definition is map, chain is map) returns array
{
    const pieceCount = size(chain.orderedFaces);

    var seamPointPairs = makeArray(pieceCount - 1, 0);
    for (var index = 0; index < pieceCount - 1; index += 1)
    {
        seamPointPairs[index] = seamEndpoints(context, chain.seamEdges[index]);
    }

    var pieces = makeArray(pieceCount, 0);
    for (var k = 0; k < pieceCount; k += 1)
    {
        pieces[k] = readChainPieceSurface(context, definition, chain.orderedFaces[k]);

        // Piece 0 is oriented by its NEXT seam (which must land at u-end); every other piece by
        // its PREVIOUS seam (which must land at u-start).
        const anchorPair = k == 0 ? seamPointPairs[0] : seamPointPairs[k - 1];
        var identified = identifySeamBoundary(pieces[k], anchorPair, SEAM_IDENTIFICATION_TOLERANCE);
        if (identified.boundary == "V_START" || identified.boundary == "V_END")
        {
            pieces[k] = transposeSurface(pieces[k]);
            identified.boundary = identified.boundary == "V_START" ? "U_START" : "U_END";
        }
        const wantsUEnd = k == 0;
        if (wantsUEnd ? identified.boundary == "U_START" : identified.boundary == "U_END")
        {
            pieces[k] = reverseSurfaceDirection(pieces[k], true);
        }

        // Transverse alignment: piece k's seam row must run the same way as piece k-1's. Piece 0
        // sets the chain's transverse sense; everyone after follows it.
        if (k > 0)
        {
            const previousCorners = surfaceCorners(pieces[k - 1]);
            const currentCorners = surfaceCorners(pieces[k]);
            if (norm(previousCorners.uEndVStart - currentCorners.uStartVStart) >
                norm(previousCorners.uEndVStart - currentCorners.uStartVEnd))
            {
                pieces[k] = reverseSurfaceDirection(pieces[k], false);
            }
        }

        // An interior piece must meet its NEXT neighbour on the boundary OPPOSITE its previous one.
        // A piece whose two seams sit on adjacent boundaries corners the chain in its own parameter
        // space, which a single tensor patch cannot represent.
        if (k > 0 && k < pieceCount - 1)
        {
            const nextIdentified = identifySeamBoundary(pieces[k], seamPointPairs[k], SEAM_IDENTIFICATION_TOLERANCE);
            if (nextIdentified.boundary != "U_END")
            {
                throw regenError("Face " ~ (k + 1) ~ " of the chain meets its two neighbours on non-opposite sides " ~
                        "of its own parameterization, so the strip turns a corner in parameter space. A single " ~
                        "patch cannot represent that; merge the straight runs separately.", ["face"]);
            }
        }
    }
    return pieces;
}

/**
 * The degrees the merge assembles at, read from whichever control net mode is in force. Needed
 * BEFORE the fit, since the degree sets the continuity ceiling a collapsed seam can reach.
 *
 * No counts: the density is decided downstream, by the mode, on the assembled patch - the assembly
 * itself is exact and has no use for a budget.
 *
 * @returns {map} : `uDegree`, `vDegree`
 */
function mergeTargets(definition is map, assembledUDegree is number, assembledVDegree is number) returns map
{
    if (definition.netSource == EditSurfaceNetSource.FIT_TO_TOLERANCE)
    {
        return {
                "uDegree" : max(assembledUDegree, definition.approximationUDegree),
                "vDegree" : max(assembledVDegree, definition.approximationVDegree)
            };
    }
    return {
            "uDegree" : definition.elevate ? max(assembledUDegree, definition.uElevationDegree) : assembledUDegree,
            "vDegree" : definition.elevate ? max(assembledVDegree, definition.vElevationDegree) : assembledVDegree
        };
}

/**
 * The merge: order, orient, concatenate, elevate to the requested degrees. EXACT throughout - every
 * step is a reparameterization, an exact join or a degree elevation - so the patch that comes out
 * still carries each seam at multiplicity == degree and is still only C0 across it.
 *
 * SMOOTHING THOSE SEAMS IS NOT DONE HERE. It is the same operation the control net mode performs - a
 * least-squares projection onto a coarser space - and doing it twice would put two lossy steps
 * against one tolerance neither could see whole. The seam parameters travel downstream instead, and
 * the mode collapses them inside its own single projection, where the control point budget is known
 * and every extra point shortens the spans beside the seam.
 *
 * Degree runs before that projection: the target degree sets the continuity ceiling at the seams, so
 * a seam collapsed to multiplicity 1 on a degree-p surface is C^(p-1) there.
 *
 * Reports nothing, since the manipulator handler calls this too.
 *
 * @returns {map} : `surface`, the assembled patch; `seamParameters`, the U parameters the pieces meet
 *                  at; `seamCount`; `joinDeviation`
 */
function buildMergedSurface(context is Context, definition is map, faces is array) returns map
{
    const chain = orderFacesIntoChain(context, faces);
    var pieces = orientedChainPieces(context, definition, chain);

    // Arc-length domain sizing, before assembly. Concatenation translates each piece's domain to
    // abut its neighbour but never rescales it, so each piece is given a chain-domain length
    // proportional to its physical extent. Affine reparameterization: no geometry moves.
    var chainStart = 0;
    for (var index = 0; index < size(pieces); index += 1)
    {
        const pieceLength = approximateDirectionArcLength(pieces[index], true) / meter;
        const chainEnd = chainStart + max(pieceLength, 1e-9);
        pieces[index] = rescaleSurfaceDirectionDomain(pieces[index], true, chainStart, chainEnd);
        chainStart = chainEnd;
    }

    var merged = concatenateBSplineSurfaces(pieces, true, SEAM_JOIN_TOLERANCE);
    const seamParameters = merged.seamParameters;
    const joinDeviation = merged.joinDeviation;

    const targets = mergeTargets(definition, merged.uDegree, merged.vDegree);
    merged = elevateSurfaceDegrees(merged, targets.uDegree, targets.vDegree);

    return {
            "surface" : merged,
            "seamParameters" : seamParameters,
            "seamCount" : size(seamParameters),
            "joinDeviation" : joinDeviation
        };
}

/**
 * Sampling sites across one direction, capped: every distinct knot and, between each neighbouring
 * pair, `perSpan` interior points.
 *
 * The knots themselves are included because a seam that has been smoothed leaves its worst error AT
 * the former knot line, which midpoints alone step over. The interior points are included because
 * midpoints are where a control-net comparison is blind.
 */
function surfaceSampleParameters(knots is array, degree is number, perSpan is number, maximumCount is number) returns array
{
    var distinctValues = [];
    for (var index = degree; index < size(knots) - degree; index += 1)
    {
        if (size(distinctValues) == 0 || knots[index] - distinctValues[size(distinctValues) - 1] > 1e-10)
        {
            distinctValues = append(distinctValues, knots[index]);
        }
    }

    var parameters = [];
    for (var index = 0; index < size(distinctValues) - 1; index += 1)
    {
        parameters = append(parameters, distinctValues[index]);
        for (var step = 1; step <= perSpan; step += 1)
        {
            parameters = append(parameters,
                distinctValues[index] + (distinctValues[index + 1] - distinctValues[index]) * step / (perSpan + 1));
        }
    }
    parameters = append(parameters, distinctValues[size(distinctValues) - 1]);

    if (size(parameters) <= maximumCount)
    {
        return parameters;
    }
    var sampled = makeArray(maximumCount, 0);
    for (var index = 0; index < maximumCount; index += 1)
    {
        sampled[index] = parameters[floor(index * (size(parameters) - 1) / (maximumCount - 1))];
    }
    return sampled;
}

/** The kernel-measured worst distance from the surface to the original faces - one evPointsDeviation
    call, closest-point projection, the honest number. */
function certifiedDeviationAgainstFaces(context is Context, surface is map, facesQuery is Query) returns ValueWithUnits
{
    const uParameters = surfaceSampleParameters(surface.uKnots, surface.uDegree, 3, 40);
    const vParameters = surfaceSampleParameters(surface.vKnots, surface.vDegree, 3, 40);
    var points = makeArray(size(uParameters) * size(vParameters), WORLD_ORIGIN);
    for (var i = 0; i < size(uParameters); i += 1)
    {
        for (var j = 0; j < size(vParameters); j += 1)
        {
            points[i * size(vParameters) + j] = evaluateBSplineSurfacePoint(surface, uParameters[i], vParameters[j]);
        }
    }
    return evPointsDeviation(context, { "points" : points, "topologies" : facesQuery })[0].deviation;
}

/** The parameter domain of both directions, as plain numbers, for before/after comparison. */
function surfaceDomains(surface is map) returns map
{
    return {
            "u" : knotDomain(surface.uKnots, surface.uDegree),
            "v" : knotDomain(surface.vKnots, surface.vDegree)
        };
}

/**
 * Re-read the surface the edits apply on top of, for the manipulator handler and the editing logic,
 * neither of which can see what the feature body computed. Returns `{}` if the read throws.
 *
 * Goes through readSurfaceAndTrim rather than readSurfaceDefinition so that it produces the same net
 * the feature body does: the trimmed result mode reads through evApproximateBSplineSurface, which is
 * a different control net with its own count.
 */
function computeSurfaceBeforeEdit(context is Context, definition is map) returns map
{
    if (isQueryEmpty(context, definition.face))
    {
        return {};
    }
    // Both the read and prepareSurface throw by name on a half-set control net mode - a count below
    // the degree, a merge selection that cannot be chained. Those are ordinary states during
    // interactive editing, so failing quietly to {} is right; the next regeneration raises them
    // against the right parameter.
    var surface;
    try
    {
        // Multi-face input is the merge: rebuild the SAME merged net the feature body built, so a
        // clicked handle maps to the right (u, v) on it. buildMergedSurface has no reporting for
        // exactly this reason - this caller has no feature to report against.
        const faces = evaluateQuery(context, definition.face);
        if (size(faces) > 1)
        {
            const merged = buildMergedSurface(context, definition, faces);
            surface = prepareSurface(context, merged.surface, definition, merged.seamParameters);
        }
        else
        {
            surface = prepareSurface(context, normalizeSurfaceDefinition(readSurfaceAndTrim(context, definition).surface),
                definition, []);
        }
    }
    catch
    {
        return {};
    }
    return surface;
}

//==================================================================
//======================= Control point edit =======================
//==================================================================

/**
 * The number of INDEPENDENT control points per direction - the ones a user may move.
 *
 * For a clamped direction that is every stored row or column. A periodic direction's stored form
 * carries `degree` extra rows that are copies of the first `degree`, the overlap condition
 * P[i] == P[i + n] that tells the evaluator to wrap, and those are not counted.
 */
function fundamentalControlPointCounts(surface is map) returns map
{
    return {
            "u" : surface.isUPeriodic == true ? size(surface.controlPoints) - surface.uDegree : size(surface.controlPoints),
            "v" : surface.isVPeriodic == true ? size(surface.controlPoints[0]) - surface.vDegree : size(surface.controlPoints[0])
        };
}

/**
 * Every STORED index that is a copy of the given FUNDAMENTAL index in one direction: the index
 * itself for a clamped direction, and that index plus every image one period further along for a
 * periodic one. Editing all images together keeps the overlap condition intact.
 */
function storedImagesOfFundamentalIndex(fundamentalIndex is number, fundamentalCount is number, storedCount is number, isPeriodic is boolean) returns array
{
    if (!isPeriodic)
    {
        return [fundamentalIndex];
    }
    var images = [];
    for (var storedIndex = fundamentalIndex; storedIndex < storedCount; storedIndex += fundamentalCount)
    {
        images = append(images, storedIndex);
    }
    return images;
}

/** A map key for a (u, v) cell. FeatureScript maps want a scalar key, and the net is 2D. */
function cellKey(uIndex is number, vIndex is number) returns string
{
    return uIndex ~ "," ~ vIndex;
}

/**
 * Apply the user's offsets and weight overrides to the control net. Throws a regenError on an
 * override out of bounds and on two overrides targeting the same control point.
 *
 * Takes no `id`, which is what lets the manipulator and editing-logic paths call it.
 */
function applyControlPointEdits(context is Context, surface is map, controlPointEdits is array) returns map
{
    const counts = fundamentalControlPointCounts(surface);
    const storedUCount = size(surface.controlPoints);
    const storedVCount = size(surface.controlPoints[0]);

    var editedCells = {};
    for (var i = 0; i < size(controlPointEdits); i += 1)
    {
        const controlPointEdit = controlPointEdits[i];
        if (controlPointEdit.uIndex >= counts.u || controlPointEdit.vIndex >= counts.v)
        {
            throw regenError("Control point edit (" ~ controlPointEdit.uIndex ~ ", " ~ controlPointEdit.vIndex ~
                    ") is out of bounds; this net has " ~ counts.u ~ " x " ~ counts.v ~ " editable control points.",
                ["controlPointEdits"]);
        }
        const key = cellKey(controlPointEdit.uIndex, controlPointEdit.vIndex);
        if (editedCells[key] == true)
        {
            throw regenError("Multiple edits targeting control point (" ~ controlPointEdit.uIndex ~ ", " ~
                    controlPointEdit.vIndex ~ ")", ["controlPointEdits"]);
        }
        editedCells[key] = true;

        var point = surface.controlPoints[controlPointEdit.uIndex][controlPointEdit.vIndex];
        if (!isQueryEmpty(context, controlPointEdit.reference))
        {
            point = evVertexPoint(context, { "vertex" : controlPointEdit.reference });
        }
        const offset = [controlPointEdit.x, controlPointEdit.y, controlPointEdit.z] as Vector;
        const editedPoint = point + offset;

        // Write the same value to every stored image of this fundamental cell, so a periodic
        // direction's overlap condition survives by construction.
        const rowImages = storedImagesOfFundamentalIndex(controlPointEdit.uIndex, counts.u, storedUCount, surface.isUPeriodic == true);
        const columnImages = storedImagesOfFundamentalIndex(controlPointEdit.vIndex, counts.v, storedVCount, surface.isVPeriodic == true);
        for (var row in rowImages)
        {
            for (var column in columnImages)
            {
                surface.controlPoints[row][column] = editedPoint;
                surface.weights[row][column] = controlPointEdit.weight;
            }
        }
    }
    return surface;
}

//==================================================================
//========================== Manipulators ==========================
//==================================================================

/** The editable control points, row-major, as the flat array every manipulator wants, plus the
    counts needed to map a flat index back to (u, v). */
function fundamentalControlPointArray(surface is map) returns map
{
    const counts = fundamentalControlPointCounts(surface);
    var points = makeArray(counts.u * counts.v, surface.controlPoints[0][0]);
    for (var uIndex = 0; uIndex < counts.u; uIndex += 1)
    {
        for (var vIndex = 0; vIndex < counts.v; vIndex += 1)
        {
            points[uIndex * counts.v + vIndex] = surface.controlPoints[uIndex][vIndex];
        }
    }
    return { "points" : points, "uCount" : counts.u, "vCount" : counts.v };
}

/** Flat manipulator index -> (u, v). The inverse of fundamentalControlPointArray's packing, and the
    only place outside it that is allowed to know the packing. */
function cellFromFlatIndex(flatIndex is number, vCount is number) returns map
{
    const uIndex = floor(flatIndex / vCount);
    return { "uIndexValue" : uIndex, "vIndexValue" : flatIndex - uIndex * vCount };
}

/** (u, v) -> flat manipulator index. */
function flatIndexFromCell(uIndex is number, vIndex is number, vCount is number) returns number
{
    return uIndex * vCount + vIndex;
}

/**
 * The handle for XYZ mode: a full triad, translation arrows and rotation rings, on the selection's
 * own centre in the surface's own frame.
 *
 * Its base is the COMMITTED net - point overrides applied, live transform not - which is the frame
 * the stored transform was measured in. Handing it the already-transformed positions would compound
 * the transform against itself on every regeneration.
 *
 * @param context {Context}
 * @param id {Id}
 * @param definition {map}
 * @param committedSurface {map} : the net with point overrides applied and no live transform
 * @param surfaceBeforeEdits {map} : the prepared net with nothing applied, for the frame directions
 */
function showSelectionTransformManipulator(context is Context, id is Id, definition is map,
    committedSurface is map, surfaceBeforeEdits is map)
{
    if (!indicesAreValid(context, id, definition.selectedIndices, committedSurface))
    {
        return;
    }
    // Duplicates in the list need no warning of their own any more: validSelectedCells collapses
    // them, and one cell transformed once is exactly what a duplicate should mean. The old
    // translate-only triad had to refuse them because a repeated cell skewed the average it took.
    const selectedCells = validSelectedCells(definition.selectedIndices, fundamentalControlPointCounts(committedSurface));
    if (size(selectedCells) == 0)
    {
        return;
    }

    const base = selectionBaseCoordSystem(committedSurface, surfaceBeforeEdits, selectedCells);
    const stored = storedSelectionTransform(definition);

    addManipulators(context, id, {
                (SELECTION_TRANSFORM_MANIPULATOR) : fullTriadManipulator({
                            "base" : base,
                            "transform" : stored == undefined ? identityTransform() : stored,
                            "displayEditView" : true
                        })
            });
}

/**
 * The frame the live selection transform acts in: origin at the selection's centroid on the
 * committed net, axes from the surface's own frame at the selection's central control point.
 *
 * `coordSystem` requires its two named axes to be perpendicular, and they are exactly: the normal is
 * `normalize(cross(uTangent, vTangent))`. The v tangent is not used as an axis, since u and v are
 * not orthogonal on a general surface.
 *
 * The directions come from the unedited net and the centroid from the committed one, so the frame
 * does not chase the edits the stored transform is measured against. Falls back to world axes where
 * the surface has no frame at all, such as a cone apex or a pole.
 *
 * @param committedSurface {map} : the net the centroid is taken from
 * @param surfaceBeforeEdits {map} : the net the directions are taken from
 * @param selectedCells {array} : cells, already range-checked and de-duplicated
 * @returns {CoordSystem}
 */
function selectionBaseCoordSystem(committedSurface is map, surfaceBeforeEdits is map, selectedCells is array) returns CoordSystem
{
    var centroid = WORLD_ORIGIN;
    var uIndexSum = 0;
    var vIndexSum = 0;
    for (var cell in selectedCells)
    {
        centroid += committedSurface.controlPoints[cell.uIndexValue][cell.vIndexValue];
        uIndexSum += cell.uIndexValue;
        vIndexSum += cell.vIndexValue;
    }
    centroid /= size(selectedCells);

    const central = centralSelectedCell(selectedCells, uIndexSum / size(selectedCells), vIndexSum / size(selectedCells));
    // try silent, matching showUVNTangentEditManipulators' call to the same function: the only thing
    // it throws is "degenerate here", which is a shape the surface is allowed to have and which the
    // fallback below is the answer to.
    const frame = try silent(surfaceFrameAtControlPoint(surfaceBeforeEdits, central.uIndexValue, central.vIndexValue));
    if (frame == undefined)
    {
        return coordSystem(centroid, X_DIRECTION, Z_DIRECTION);
    }
    return coordSystem(centroid, frame.uDirection, frame.normal);
}

/**
 * The selected cell nearest the selection's average index, whose surface frame represents the whole
 * selection. Ties break on the lower u then the lower v, so the frame does not depend on the order
 * the cells were clicked in.
 *
 * @param selectedCells {array} : at least one cell
 * @param averageUIndex {number}
 * @param averageVIndex {number}
 * @returns {map} : the chosen cell
 */
function centralSelectedCell(selectedCells is array, averageUIndex is number, averageVIndex is number) returns map
{
    var best = selectedCells[0];
    var bestDistanceSquared = squaredIndexDistance(best, averageUIndex, averageVIndex);
    for (var cell in selectedCells)
    {
        const distanceSquared = squaredIndexDistance(cell, averageUIndex, averageVIndex);
        if (distanceSquared < bestDistanceSquared ||
            (distanceSquared == bestDistanceSquared &&
                    (cell.uIndexValue < best.uIndexValue ||
                        (cell.uIndexValue == best.uIndexValue && cell.vIndexValue < best.vIndexValue))))
        {
            best = cell;
            bestDistanceSquared = distanceSquared;
        }
    }
    return best;
}

/** A cell's squared distance from a point in INDEX space, which is unitless and unrelated to how
    far apart the control points are in model space.

    @param cell {map} : `uIndexValue`, `vIndexValue`
    @param averageUIndex {number}
    @param averageVIndex {number}
    @returns {number} */
function squaredIndexDistance(cell is map, averageUIndex is number, averageVIndex is number) returns number
{
    const uOffset = cell.uIndexValue - averageUIndex;
    const vOffset = cell.vIndexValue - averageVIndex;
    return uOffset * uOffset + vOffset * vOffset;
}

/**
 * Apply the live selection transform on top of the committed point overrides.
 *
 * A fullTriadManipulator reports one CUMULATIVE transform relative to the base it was last handed,
 * not an increment, so it is kept live here and baked into per-point overrides once, when the
 * selection changes. bakeSelectionTransformOnSurface performs that bake; both go through
 * selectionTransformInWorld so the two stay in step.
 *
 * @param committedSurface {map} : the net with point overrides applied
 * @param surfaceBeforeEdits {map} : the prepared net, for the base frame's directions
 * @param definition {map}
 * @returns {map} : the net with the transform applied to the selected control points
 */
function applySelectionTransform(committedSurface is map, surfaceBeforeEdits is map, definition is map) returns map
{
    var surface = committedSurface;
    const counts = fundamentalControlPointCounts(surface);
    const selectedCells = validSelectedCells(definition.selectedIndices, counts);
    if (size(selectedCells) == 0)
    {
        return surface;
    }

    const worldTransform = selectionTransformInWorld(committedSurface, surfaceBeforeEdits, selectedCells, definition);
    if (worldTransform == undefined)
    {
        return surface;
    }

    const storedUCount = size(surface.controlPoints);
    const storedVCount = size(surface.controlPoints[0]);
    for (var cell in selectedCells)
    {
        const moved = worldTransform * surface.controlPoints[cell.uIndexValue][cell.vIndexValue];
        // Every stored image of the cell, so a periodic direction's overlap condition survives by
        // construction - the same rule applyControlPointEdits follows, for the same reason. Reading
        // before writing is safe because distinct fundamental cells have disjoint image sets.
        const rowImages = storedImagesOfFundamentalIndex(cell.uIndexValue, counts.u, storedUCount, surface.isUPeriodic == true);
        const columnImages = storedImagesOfFundamentalIndex(cell.vIndexValue, counts.v, storedVCount, surface.isVPeriodic == true);
        for (var row in rowImages)
        {
            for (var column in columnImages)
            {
                surface.controlPoints[row][column] = moved;
            }
        }
    }
    return surface;
}

/**
 * The selection transform, sandwiched into world space, or undefined when it is the identity. The
 * same reconstruction drives the control points and redisplays the manipulator, which is what makes
 * a drag land where the handle went.
 *
 * @param committedSurface {map}
 * @param surfaceBeforeEdits {map}
 * @param selectedCells {array} : cells, already range-checked
 * @param definition {map}
 * @returns {Transform} : world-space transform, or `undefined` if there is nothing to apply
 */
function selectionTransformInWorld(committedSurface is map, surfaceBeforeEdits is map, selectedCells is array,
    definition is map)
{
    const localTransform = storedSelectionTransform(definition);
    if (localTransform == undefined)
    {
        return undefined;
    }
    const base = selectionBaseCoordSystem(committedSurface, surfaceBeforeEdits, selectedCells);
    return toWorld(base) * localTransform * fromWorld(base);
}

/**
 * Reconstruct the stored selection transform, or undefined when it is the identity.
 *
 * Every field is checked rather than assumed: these parameters live inside the "Edit control
 * points" group, so a definition whose editing group has never been opened does not carry them.
 *
 * @param definition {map}
 * @returns {Transform} : the transform in the selection's local frame, or `undefined`
 */
function storedSelectionTransform(definition is map)
{
    if (!(definition.selectionTranslateX is ValueWithUnits) || !(definition.selectionTranslateY is ValueWithUnits) ||
        !(definition.selectionTranslateZ is ValueWithUnits))
    {
        return undefined;
    }
    const rotation = definition.selectionRotation;
    const translation = vector(definition.selectionTranslateX, definition.selectionTranslateY,
        definition.selectionTranslateZ);
    const translationIsZero = tolerantEquals(translation, WORLD_ORIGIN);

    if (!(rotation is array) || size(rotation) != 9)
    {
        return translationIsZero ? undefined : transform(identityMatrix(3), translation);
    }
    if (translationIsZero && rotationIsIdentity(rotation))
    {
        return undefined;
    }
    return transform(matrix([
                    [rotation[0], rotation[1], rotation[2]],
                    [rotation[3], rotation[4], rotation[5]],
                    [rotation[6], rotation[7], rotation[8]]
                ]), translation);
}

/** Whether a stored flat rotation is the identity, and so whether there is any rotation to apply.

    @param rotation {array} : nine unitless values, row by row
    @returns {boolean} */
function rotationIsIdentity(rotation is array) returns boolean
{
    for (var index = 0; index < 9; index += 1)
    {
        if (abs(rotation[index] - IDENTITY_ROTATION[index]) > 1e-10)
        {
            return false;
        }
    }
    return true;
}

/**
 * The selection, filtered to cells the current net actually has, and de-duplicated. Silent, since
 * indicesAreValid warns about an out-of-range selection on the display path.
 *
 * The parameter is untyped because `selectedIndices` is declared inside a driven group and is
 * legitimately absent from a definition whose editing group has never been opened.
 *
 * @param selectedIndices {array} : the definition's selection, or `undefined`
 * @param counts {map} : `u` and `v` fundamental control point counts
 * @returns {array} : cells
 */
function validSelectedCells(selectedIndices, counts is map) returns array
{
    if (!(selectedIndices is array))
    {
        return [];
    }
    var seen = {};
    var cells = [];
    for (var cell in selectedIndices)
    {
        if (cell.uIndexValue < 0 || cell.uIndexValue >= counts.u ||
            cell.vIndexValue < 0 || cell.vIndexValue >= counts.v)
        {
            continue;
        }
        const key = cellKey(cell.uIndexValue, cell.vIndexValue);
        if (seen[key] == true)
        {
            continue;
        }
        seen[key] = true;
        cells = append(cells, cell);
    }
    return cells;
}

/**
 * Three linear manipulators at the selected control point, along the surface's own frame: the two
 * isoparametric tangents and the normal. U and V are not orthogonal in general, which is correct
 * here - these are three independent one-dimensional drags, not a triad.
 *
 * The frame comes from the surface BEFORE the edits, so it stays put while a point is dragged
 * instead of chasing the geometry the drag is changing.
 */
function showUVNTangentEditManipulators(context is Context, id is Id, surfaceBeforeEdit is map, surface is map, definition is map)
{
    if (!indexIsValid(context, id, definition.selectedUIndex, definition.selectedVIndex, surface))
    {
        return;
    }

    const frame = try silent(surfaceFrameAtControlPoint(surfaceBeforeEdit, definition.selectedUIndex, definition.selectedVIndex));
    if (frame == undefined)
    {
        reportFeatureWarning(context, id, "The surface is degenerate at control point (" ~ definition.selectedUIndex ~
            ", " ~ definition.selectedVIndex ~ "), so it has no tangent frame there. Use XYZ mode for this point.",
            ["editPointMode"]);
        return;
    }

    const base = surface.controlPoints[definition.selectedUIndex][definition.selectedVIndex];

    addManipulators(context, id, {
                (U_TANGENT_MANIPULATOR) : linearManipulator({ "base" : base, "direction" : frame.uDirection, "offset" : 0 * meter })
            });
    addManipulators(context, id, {
                (V_TANGENT_MANIPULATOR) : linearManipulator({ "base" : base, "direction" : frame.vDirection, "offset" : 0 * meter })
            });
    addManipulators(context, id, {
                (N_MANIPULATOR) : linearManipulator({ "base" : base, "direction" : frame.normal, "offset" : 0 * meter })
            });
}

/**
 * The clickable control point dots: a toggle points manipulator (multi-select) in XYZ mode, a plain
 * points manipulator (single select) in UVN mode, and a plain one with nothing selected when editing
 * is off, so the points are still clickable as a way to turn editing on.
 */
function showIndexManipulators(context is Context, id is Id, surface is map, definition is map)
{
    const packed = fundamentalControlPointArray(surface);

    if (!definition.editControlPoints)
    {
        addManipulators(context, id, {
                    (INDEX_MANIPULATOR) : pointsManipulator({ "points" : packed.points, "index" : -1 })
                });
    }
    else if (definition.editPointMode == EditPointMode.XYZ)
    {
        var selectedFlatIndices = [];
        for (var selectedIndex in definition.selectedIndices)
        {
            selectedFlatIndices = append(selectedFlatIndices,
                flatIndexFromCell(selectedIndex.uIndexValue, selectedIndex.vIndexValue, packed.vCount));
        }
        addManipulators(context, id, {
                    (INDICES_MANIPULATOR) : togglePointsManipulator({
                                "points" : packed.points,
                                "selectedIndices" : selectedFlatIndices,
                                "suppressedIndices" : []
                            })
                });
    }
    else
    {
        addManipulators(context, id, {
                    (INDEX_MANIPULATOR) : pointsManipulator({
                                "points" : packed.points,
                                "index" : flatIndexFromCell(definition.selectedUIndex, definition.selectedVIndex, packed.vCount)
                            })
                });
    }
}

/**
 * Manipulator change handling: write the clicked selection, the single selected index, or the
 * reported triad transform into the definition, and bake any live transform before the selection it
 * belongs to is replaced.
 *
 * editSurfaceEditLogic runs after this returns with an `oldDefinition` that predates everything
 * written here; bakeAgainstPreviousState reconciles the two.
 */
export function onEditSurfaceManipulatorChange(context is Context, definition is map, newManipulators is map) returns map
{
    // Read the surface once for the whole handler and thread it through, rather than re-reading and
    // re-normalizing the face for every point in the selection. The bakes below take it as an
    // argument for the same reason.
    const surfaceBeforeEdit = computeSurfaceBeforeEdit(context, definition);
    const packed = try silent(fundamentalControlPointArray(surfaceBeforeEdit));
    // Both counts, because the scope expansion sweeps whichever direction the row runs along. The
    // 1 x 1 fallback is the existing `vCount == 1` fallback in map form: an unreadable net leaves
    // every row one point long, so a click still selects the point it reported and nothing throws.
    const counts = packed == undefined ? { "u" : 1, "v" : 1 } : { "u" : packed.uCount, "v" : packed.vCount };
    const vCount = counts.v;

    if (newManipulators[INDEX_MANIPULATOR] is map)
    {
        // Clicking a control point turns control point editing on.
        definition.editControlPoints = true;
        const cell = cellFromFlatIndex(newManipulators[INDEX_MANIPULATOR].index, vCount);
        if (definition.editPointMode == EditPointMode.XYZ)
        {
            // Any live transform belongs to the selection that is about to be replaced, so it is
            // committed to that selection's overrides before the selection changes underneath it.
            definition = bakeSelectionTransformOnSurface(context, definition, surfaceBeforeEdit);
            // scopeMembers rather than expandSelection: this manipulator is the SINGLE-select one,
            // reached with editing off, and it REPLACES the selection rather than toggling within
            // it. There is no previous selection to diff against - the click is pure addition.
            definition.selectedIndices = scopeMembers(cell, definition.selectionScope, counts);
        }
        else
        {
            definition.selectedUIndex = cell.uIndexValue;
            definition.selectedVIndex = cell.vIndexValue;
        }
    }
    if (newManipulators[INDICES_MANIPULATOR] is map)
    {
        definition = bakeSelectionTransformOnSurface(context, definition, surfaceBeforeEdit);
        // Reads the PREVIOUS `definition.selectedIndices`, so it has to run before the assignment
        // overwrites it - which is also why the bake above, which never touches the selection, is
        // free to sit in between.
        definition.selectedIndices = expandSelection(definition,
            newManipulators[INDICES_MANIPULATOR].selectedIndices, counts);
    }
    if (newManipulators[SELECTION_TRANSFORM_MANIPULATOR] is map)
    {
        // Stored verbatim, in the same decomposition routingCurve.fs uses. It stays live - applied
        // at regeneration by applySelectionTransform - until the selection changes.
        const reported = newManipulators[SELECTION_TRANSFORM_MANIPULATOR].transform;
        const transposedLinear = transpose(reported.linear);
        definition.selectionRotation = [
                transposedLinear[0][0], transposedLinear[0][1], transposedLinear[0][2],
                transposedLinear[1][0], transposedLinear[1][1], transposedLinear[1][2],
                transposedLinear[2][0], transposedLinear[2][1], transposedLinear[2][2]
            ];
        definition.selectionTranslateX = reported.translation[0];
        definition.selectionTranslateY = reported.translation[1];
        definition.selectionTranslateZ = reported.translation[2];
    }
    for (var linearManipulatorName in LINEAR_MANIPULATORS)
    {
        if (newManipulators[linearManipulatorName] is map)
        {
            definition = processSingleDirectionEdit(definition, newManipulators[linearManipulatorName], surfaceBeforeEdit);
        }
    }
    return definition;
}

/**
 * A drag along one of the UVN manipulators: find the existing edit for the selected point and add
 * the offset to it, or create one seeded with the surface's weight at that point.
 */
function processSingleDirectionEdit(definition is map, manip is map, surfaceBeforeEdit is map) returns map
{
    const offset = manip.direction * manip.offset;
    for (var i = 0; i < size(definition.controlPointEdits); i += 1)
    {
        var edit = definition.controlPointEdits[i];
        if (edit.uIndex != definition.selectedUIndex || edit.vIndex != definition.selectedVIndex)
        {
            continue;
        }
        edit.x += offset[0];
        edit.y += offset[1];
        edit.z += offset[2];
        definition.controlPointEdits[i] = edit;
        return definition;
    }
    // We haven't found an existing edit, we add a new one.
    definition.controlPointEdits = append(definition.controlPointEdits,
        newEdit(definition.selectedUIndex, definition.selectedVIndex, offset,
            weightAt(surfaceBeforeEdit, definition.selectedUIndex, definition.selectedVIndex)));
    return definition;
}

/**
 * The selection a click on the toggle points manipulator produces, under the current scope.
 *
 * The manipulator reports the complete list of dots it now considers selected, not a delta, so the
 * expansion is applied to the DIFFERENCE against the stored selection: an added cell expands its row
 * in, a removed cell expands its row out.
 *
 * @param definition {map} : carrying the previous selection and the scope
 * @param reportedFlatIndices {array} : what the manipulator says is selected now
 * @param counts {map} : `u` and `v` fundamental control point counts
 * @returns {array} : cells, in net index order
 */
function expandSelection(definition is map, reportedFlatIndices is array, counts is map) returns array
{
    // Keyed by cell rather than by flat index, and holding the CELL rather than a flag, so that a
    // cell can be read back out of the leftovers without having to parse its own key.
    var previousCellByKey = {};
    const previousSelection = definition.selectedIndices is array ? definition.selectedIndices : [];
    for (var cell in previousSelection)
    {
        previousCellByKey[cellKey(cell.uIndexValue, cell.vIndexValue)] = cell;
    }

    var selected = {};
    var addedCells = [];
    for (var flatIndex in reportedFlatIndices)
    {
        const cell = cellFromFlatIndex(flatIndex, counts.v);
        const key = cellKey(cell.uIndexValue, cell.vIndexValue);
        selected[key] = true;
        if (previousCellByKey[key] == undefined)
        {
            addedCells = append(addedCells, cell);
        }
        // Clearing the entry marks this cell as accounted for. Cleared keys still appear in keys(),
        // reading back as undefined, which is what the leftover sweep below relies on.
        previousCellByKey[key] = undefined;
    }

    // Whatever is left was selected before and is not now: the user deselected it.
    var removedCells = [];
    for (var key in keys(previousCellByKey))
    {
        if (previousCellByKey[key] != undefined)
        {
            removedCells = append(removedCells, previousCellByKey[key]);
        }
    }

    for (var cell in addedCells)
    {
        for (var member in scopeMembers(cell, definition.selectionScope, counts))
        {
            selected[cellKey(member.uIndexValue, member.vIndexValue)] = true;
        }
    }
    // After the additions, so that a click which adds one row and drops another cannot resurrect
    // the dropped one through a shared point.
    for (var cell in removedCells)
    {
        for (var member in scopeMembers(cell, definition.selectionScope, counts))
        {
            selected[cellKey(member.uIndexValue, member.vIndexValue)] = undefined;
        }
    }

    // Emitted in net index order rather than map key order, so the dialog's list is stable and reads
    // across the net instead of alphabetically by key - "10,0" sorts before "2,0" as a string.
    var result = [];
    for (var uIndex = 0; uIndex < counts.u; uIndex += 1)
    {
        for (var vIndex = 0; vIndex < counts.v; vIndex += 1)
        {
            if (selected[cellKey(uIndex, vIndex)] == true)
            {
                result = append(result, { "uIndexValue" : uIndex, "vIndexValue" : vIndex });
            }
        }
    }
    return result;
}

/**
 * Every control point one click brings in, under the current scope.
 *
 * @param cell {map} : the clicked cell
 * @param scope {EditSurfaceSelectionScope}
 * @param counts {map} : `u` and `v` fundamental control point counts
 * @returns {array} : cells, `cell` alone under POINT
 */
function scopeMembers(cell is map, scope is EditSurfaceSelectionScope, counts is map) returns array
{
    if (scope == EditSurfaceSelectionScope.POINT)
    {
        return [cell];
    }

    var members = [];
    if (scope == EditSurfaceSelectionScope.ROW_ALONG_U)
    {
        // Along u means u varies and v is held: the row through the click at constant v.
        for (var uIndex = 0; uIndex < counts.u; uIndex += 1)
        {
            members = append(members, { "uIndexValue" : uIndex, "vIndexValue" : cell.vIndexValue });
        }
        return members;
    }
    for (var vIndex = 0; vIndex < counts.v; vIndex += 1)
    {
        members = append(members, { "uIndexValue" : cell.uIndexValue, "vIndexValue" : vIndex });
    }
    return members;
}

/**
 * Commit the live selection transform into per-point overrides and reset it to the identity, given
 * the prepared net it was measured against. The counterpart of applySelectionTransform; both go
 * through selectionTransformInWorld. Runs when the selection changes and when the dialog opens,
 * never once per drag frame.
 *
 * An unreadable net leaves the transform alone rather than resetting it, since the overrides never
 * received it and a reset would delete the edit. An empty selection still resets.
 *
 * @param context {Context}
 * @param definition {map}
 * @param surfaceBeforeEdits {map} : the prepared net with nothing applied, or `{}` if unreadable
 * @returns {map} : the updated definition, with the transform reset unless it could not be baked
 */
function bakeSelectionTransformOnSurface(context is Context, definition is map, surfaceBeforeEdits is map) returns map
{
    if (storedSelectionTransform(definition) == undefined)
    {
        return definition;
    }
    if (surfaceBeforeEdits.controlPoints == undefined)
    {
        return definition;
    }

    // try silent because the feature body's call is the one that reports: applyControlPointEdits
    // throws regenErrors, which the next regeneration raises against the right parameter.
    const committedSurface = try silent(applyControlPointEdits(context, surfaceBeforeEdits, definition.controlPointEdits));
    if (committedSurface == undefined)
    {
        return definition;
    }

    // An EMPTY selection falls through to the reset below rather than returning early.
    // selectionTransformInWorld is not called at all in that case - its base is the selection's
    // centroid, which needs at least one point to average.
    const selectedCells = validSelectedCells(definition.selectedIndices, fundamentalControlPointCounts(committedSurface));
    if (size(selectedCells) > 0)
    {
        const worldTransform = selectionTransformInWorld(committedSurface, surfaceBeforeEdits, selectedCells, definition);
        for (var cell in selectedCells)
        {
            const current = committedSurface.controlPoints[cell.uIndexValue][cell.vIndexValue];
            definition = addToControlPointEdit(definition, cell.uIndexValue, cell.vIndexValue,
                (worldTransform * current) - current,
                weightAt(surfaceBeforeEdits, cell.uIndexValue, cell.vIndexValue));
        }
    }

    return resetSelectionTransform(definition);
}

/** The same bake, for callers that do not already hold the prepared net, which it reads.

    @param context {Context}
    @param definition {map}
    @returns {map} */
function bakeSelectionTransform(context is Context, definition is map) returns map
{
    if (storedSelectionTransform(definition) == undefined)
    {
        return definition;
    }
    return bakeSelectionTransformOnSurface(context, definition, computeSurfaceBeforeEdit(context, definition));
}

/**
 * Add a displacement to one control point's stored override, creating the record if there is none.
 * The override is a displacement from whatever the record's origin is, so adding to `x`/`y`/`z` is
 * correct whether or not the record carries a reference vertex.
 *
 * @param definition {map}
 * @param uIndex {number}
 * @param vIndex {number}
 * @param increment {Vector} : a displacement with length units
 * @param weight {number} : the weight a newly created record should carry
 * @returns {map} : the updated definition
 */
function addToControlPointEdit(definition is map, uIndex is number, vIndex is number, increment is Vector,
    weight is number) returns map
{
    for (var editIndex = 0; editIndex < size(definition.controlPointEdits); editIndex += 1)
    {
        var edit = definition.controlPointEdits[editIndex];
        if (edit.uIndex != uIndex || edit.vIndex != vIndex)
        {
            continue;
        }
        edit.x += increment[0];
        edit.y += increment[1];
        edit.z += increment[2];
        definition.controlPointEdits[editIndex] = edit;
        return definition;
    }

    definition.controlPointEdits = append(definition.controlPointEdits,
        newEdit(uIndex, vIndex, increment, weight));
    return definition;
}

/** Clear the live selection transform back to the identity.

    @param definition {map}
    @returns {map} */
function resetSelectionTransform(definition is map) returns map
{
    definition.selectionRotation = IDENTITY_ROTATION;
    definition.selectionTranslateX = 0 * meter;
    definition.selectionTranslateY = 0 * meter;
    definition.selectionTranslateZ = 0 * meter;
    return definition;
}

/** One control point edit record, shaped exactly like the precondition declares it. */
function newEdit(uIndex is number, vIndex is number, offset is Vector, weight is number) returns map
{
    return {
            "uIndex" : uIndex,
            "vIndex" : vIndex,
            "reference" : qNothing(),
            "x" : offset[0],
            "y" : offset[1],
            "z" : offset[2],
            "weight" : weight
        };
}

/** The weight a brand-new edit should carry: whatever the surface already has there, so creating an
    edit by dragging never silently changes the weight too. Falls back to 1, as editCurve does. */
function weightAt(surfaceBeforeEdit is map, uIndex is number, vIndex is number) returns number
{
    if (surfaceBeforeEdit.weights == undefined || uIndex >= size(surfaceBeforeEdit.weights) ||
        vIndex >= size(surfaceBeforeEdit.weights[0]))
    {
        return 1;
    }
    return surfaceBeforeEdit.weights[uIndex][vIndex];
}

//==================================================================
//=========================== Edit Logic ===========================
//==================================================================

/**
 * Editing logic. Two jobs:
 *
 *   - when the user changes an edit's reference vertex, reset that edit's offset, since an offset
 *     measured from the old reference means nothing from the new one. This is why array reordering
 *     is turned off for controlPointEdits: the reset is positional.
 *
 *   - bake the live selection transform into overrides whenever the state it was measured against is
 *     about to change. The stored numbers are relative to the selection's centroid in the surface's
 *     own frame, so four moments qualify: the dialog opening (`oldDefinition == {}`), the selection
 *     changing through the dialog, the prepared net changing (face, approximate, elevate, refine,
 *     result), and the edit mode changing.
 *
 * The Planarize button arrives as `clickedButton` and does its own bake.
 */
export function editSurfaceEditLogic(context is Context, id is Id, oldDefinition is map, definition is map,
    isCreating is boolean, clickedButton is string) returns map
{
    if (!definition.editControlPoints)
    {
        return definition;
    }

    // Case 1. There is no previous state to bake against, and none is needed: nothing has moved yet
    // this edit round, so the transform still means what it meant when it was stored and the current
    // definition IS the state it was measured in.
    if (oldDefinition == {})
    {
        return bakeSelectionTransform(context, definition);
    }

    // Checked before the tests below, not after: a button press is not a selection change those
    // tests would see, and planarizeSelection does its own bake anyway.
    if (clickedButton == "planarizeSelection")
    {
        return planarizeSelection(context, definition);
    }

    const referenceReset = resetEditWithChangedReference(context, oldDefinition, definition);
    if (referenceReset != undefined)
    {
        return referenceReset;
    }

    // Cases 2, 3 and 4.
    if (definition.editPointMode != oldDefinition.editPointMode ||
        !selectionsMatch(oldDefinition.selectedIndices, definition.selectedIndices) ||
        preparedNetChanged(context, oldDefinition, definition))
    {
        return bakeAgainstPreviousState(context, oldDefinition, definition);
    }
    return definition;
}

/**
 * Reset the offset of any edit whose reference vertex changed, since an offset is measured from its
 * reference.
 *
 * Returns `undefined` rather than the definition when nothing changed, so the caller can tell "I
 * handled this round" from "carry on" - a reference change must not also provoke a bake.
 *
 * @param context {Context}
 * @param oldDefinition {map}
 * @param definition {map}
 * @returns {map} : the updated definition, or `undefined` if no reference changed
 */
function resetEditWithChangedReference(context is Context, oldDefinition is map, definition is map)
{
    const controlPointEditSize = size(definition.controlPointEdits);
    if (controlPointEditSize != size(oldDefinition.controlPointEdits))
    {
        return undefined;
    }
    for (var i = 0; i < controlPointEditSize; i += 1)
    {
        if (!areQueriesEquivalent(context, definition.controlPointEdits[i].reference, oldDefinition.controlPointEdits[i].reference))
        {
            definition.controlPointEdits[i].x = 0 * meter;
            definition.controlPointEdits[i].y = 0 * meter;
            definition.controlPointEdits[i].z = 0 * meter;
            return definition;
        }
    }
    return undefined;
}

/**
 * Bake the live selection transform against the state it was authored in, and return the CURRENT
 * definition carrying the result with the transform cleared.
 *
 * The OLD definition supplies the selection and the net's geometry - the face, the approximation,
 * elevation and refinement settings - because those are what the stored numbers were measured
 * against. The CURRENT definition supplies the overrides, which onEditSurfaceManipulatorChange may
 * already have written to this edit round.
 *
 * When the manipulator has already baked, the transform copied across is the identity and this is a
 * no-op on the overrides it just wrote.
 *
 * @param context {Context}
 * @param oldDefinition {map} : the state the transform was measured against
 * @param definition {map} : the current state, whose overrides are authoritative
 * @returns {map} : the current definition, overrides baked and transform reset - or untouched and
 *                  the transform still live, if the old net could not be read
 */
function bakeAgainstPreviousState(context is Context, oldDefinition is map, definition is map) returns map
{
    var previous = oldDefinition;
    previous.controlPointEdits = definition.controlPointEdits;
    previous.selectionRotation = definition.selectionRotation;
    previous.selectionTranslateX = definition.selectionTranslateX;
    previous.selectionTranslateY = definition.selectionTranslateY;
    previous.selectionTranslateZ = definition.selectionTranslateZ;

    const bakedPrevious = bakeSelectionTransform(context, previous);
    definition.controlPointEdits = bakedPrevious.controlPointEdits;

    // A transform still live on the way back out means the bake could not run - see
    // bakeSelectionTransformOnSurface, which keeps it rather than deleting it - so resetting here
    // would lose the drag.
    if (storedSelectionTransform(bakedPrevious) != undefined)
    {
        return definition;
    }
    return resetSelectionTransform(definition);
}

/**
 * Whether anything that DEFINES the prepared net has changed, and so whether a live selection
 * transform has stopped describing the displacement it described before. Every input listed feeds
 * the net the transform's base was computed on.
 *
 * `result` is in the list because NEW_BODY_TRIMMED reads the face through evApproximateBSplineSurface
 * rather than evSurfaceDefinition, which is a different control net.
 *
 * @param context {Context}
 * @param oldDefinition {map}
 * @param definition {map}
 * @returns {boolean}
 */
function preparedNetChanged(context is Context, oldDefinition is map, definition is map) returns boolean
{
    if (definition.netSource != oldDefinition.netSource ||
        definition.elevate != oldDefinition.elevate ||
        definition.result != oldDefinition.result)
    {
        return true;
    }
    // Each group's own parameters are only compared when the group is on, because they are declared
    // inside a driving-parameter group and a definition that has never had it on carries only the
    // defaults. The mode and the toggle themselves are already covered above.
    if (definition.netSource == EditSurfaceNetSource.FIT_TO_TOLERANCE &&
        (definition.approximationUDegree != oldDefinition.approximationUDegree ||
                definition.approximationVDegree != oldDefinition.approximationVDegree ||
                definition.approximationMaxUCPs != oldDefinition.approximationMaxUCPs ||
                definition.approximationMaxVCPs != oldDefinition.approximationMaxVCPs ||
                definition.approximationTolerance != oldDefinition.approximationTolerance))
    {
        return true;
    }
    if (definition.elevate &&
        (definition.uElevationDegree != oldDefinition.uElevationDegree ||
                definition.vElevationDegree != oldDefinition.vElevationDegree))
    {
        return true;
    }
    if (definition.netSource == EditSurfaceNetSource.FIT_TO_COUNT &&
        (definition.uControlPointCount != oldDefinition.uControlPointCount ||
                definition.vControlPointCount != oldDefinition.vControlPointCount))
    {
        return true;
    }
    return definition.face is Query && oldDefinition.face is Query &&
        !areQueriesEquivalent(context, definition.face, oldDefinition.face);
}

/** Whether two selections name the same cells in the same order.

    @param first {array}
    @param second {array}
    @returns {boolean} */
function selectionsMatch(first, second) returns boolean
{
    if (!(first is array) || !(second is array) || size(first) != size(second))
    {
        return false;
    }
    for (var index = 0; index < size(first); index += 1)
    {
        if (first[index].uIndexValue != second[index].uIndexValue ||
            first[index].vIndexValue != second[index].vIndexValue)
        {
            return false;
        }
    }
    return true;
}

/**
 * Flatten the selected control points onto the least-squares plane through them, once, by writing
 * ordinary per-point overrides through addToControlPointEdit. Nothing keeps them coplanar
 * afterwards.
 *
 * The live selection transform is baked first, since the button acts on where the points visibly are.
 *
 * Collinear selections need no special case: the covariance matrix has rank 1, so the fitted normal
 * is perpendicular to the line, the plane contains it, and the projection moves nothing. A selection
 * too small to span a plane at all is rejected.
 *
 * @param context {Context}
 * @param definition {map}
 * @returns {map} : the updated definition
 */
function planarizeSelection(context is Context, definition is map) returns map
{
    var baked = bakeSelectionTransform(context, definition);

    const surfaceBeforeEdits = computeSurfaceBeforeEdit(context, baked);
    if (surfaceBeforeEdits.controlPoints == undefined)
    {
        return baked;
    }
    // Same try silent reasoning as the bake: an override that is out of bounds or doubled up is a
    // regenError the next regeneration raises against the right parameter, and the button doing
    // nothing is better than the dialog throwing.
    const committedSurface = try silent(applyControlPointEdits(context, surfaceBeforeEdits, baked.controlPointEdits));
    if (committedSurface == undefined)
    {
        return baked;
    }

    const selectedCells = validSelectedCells(baked.selectedIndices, fundamentalControlPointCounts(committedSurface));
    if (size(selectedCells) < 3)
    {
        return baked;
    }

    var points = [];
    for (var cell in selectedCells)
    {
        points = append(points, committedSurface.controlPoints[cell.uIndexValue][cell.vIndexValue]);
    }

    const fitted = leastSquaresPlane(points);
    for (var cellIndex = 0; cellIndex < size(selectedCells); cellIndex += 1)
    {
        const cell = selectedCells[cellIndex];
        // The signed distance to the plane, removed along the normal - the shortest move that lands
        // the point on it, so the selection keeps its shape in plan as far as flattening allows.
        const displacement = -dot(points[cellIndex] - fitted.origin, fitted.normal) * fitted.normal;
        baked = addToControlPointEdit(baked, cell.uIndexValue, cell.vIndexValue, displacement,
            weightAt(surfaceBeforeEdits, cell.uIndexValue, cell.vIndexValue));
    }
    return baked;
}

/**
 * The least-squares plane through a set of points: the centroid for the origin, and for the normal
 * the eigenvector of the smallest eigenvalue of the covariance matrix `sum (p - o)(p - o)^t`. The
 * SVD orders singular values largest first, hence the LAST row of `transpose(u)`.
 *
 * Points are divided by `meter` before accumulating, because a Matrix holds plain numbers.
 *
 * @param points {array} : Vectors with length units, at least three of them
 * @returns {map} : `origin` {Vector} with length units, `normal` {Vector} unitless and unit length
 */
function leastSquaresPlane(points is array) returns map
{
    var centre = WORLD_ORIGIN;
    for (var point in points)
    {
        centre += point;
    }
    centre /= size(points);

    var covariance = zeroMatrix(3, 3);
    for (var point in points)
    {
        const offsetRow = matrix([(point - centre) / meter]);
        covariance = covariance + transpose(offsetRow) * offsetRow;
    }

    const uTransposed = transpose(svd(covariance).u);
    return { "origin" : centre, "normal" : normalize(uTransposed[2] as Vector) };
}

//==================================================================
//============================ Emission ============================
//==================================================================

/**
 * Build the kernel-facing BSplineSurface and create it.
 *
 * A periodic direction is emitted in the CLOSED CLAMPED form, which is the form the kernel returns
 * and accepts; isPeriodic stays true through the conversion, since it is smoothness metadata about
 * the closure rather than a claim about the knot array's shape.
 *
 * The knot arrays need an explicit `is KnotArray` cast: typecheck types do not propagate through
 * array operations, so a knot array that has been through a module function arrives as a plain array.
 */
function kernelSurface(surface is map) returns BSplineSurface
{
    var emitted = surface;
    if (emitted.isUPeriodic == true)
    {
        emitted = toClosedClampedSurfaceDirection(emitted, true);
    }
    if (emitted.isVPeriodic == true)
    {
        emitted = toClosedClampedSurfaceDirection(emitted, false);
    }

    // No "isRational" field: bSplineSurface DERIVES it from whether weights were supplied and
    // ignores anything passed under that name.
    return bSplineSurface({
                "uDegree" : emitted.uDegree,
                "vDegree" : emitted.vDegree,
                "isUPeriodic" : emitted.isUPeriodic == true,
                "isVPeriodic" : emitted.isVPeriodic == true,
                "controlPoints" : controlPointMatrix(emitted.controlPoints),
                "weights" : matrix(emitted.weights),
                "uKnots" : emitted.uKnots is KnotArray ? emitted.uKnots : knotArray(emitted.uKnots),
                "vKnots" : emitted.vKnots is KnotArray ? emitted.vKnots : knotArray(emitted.vKnots)
            });
}

/** Create the untrimmed surface and RETURN the id it was created under, so the caller never has to
    reconstruct the string. */
function emitSurface(context is Context, idGenerator is function, surface is map) returns Id
{
    const createId = idGenerator();
    opCreateBSplineSurface(context, createId, { "bSplineSurface" : kernelSurface(surface) });
    return createId;
}

//==================================================================
//=================== Trimmed emission (experiment) ================
//==================================================================

/**
 * The UV bounding box of every control point in a loop, as plain numbers. Reported against the
 * surface's own knot domain, which is what shows whether evApproximateBSplineSurface's boundary
 * curves are in knot-domain or normalized coordinates.
 */
function loopUVExtent(loop is array) returns map
{
    var uMin = undefined;
    var uMax = undefined;
    var vMin = undefined;
    var vMax = undefined;
    for (var curve in loop)
    {
        for (var controlPoint in curve.controlPoints)
        {
            uMin = uMin == undefined ? controlPoint[0] : min(uMin, controlPoint[0]);
            uMax = uMax == undefined ? controlPoint[0] : max(uMax, controlPoint[0]);
            vMin = vMin == undefined ? controlPoint[1] : min(vMin, controlPoint[1]);
            vMax = vMax == undefined ? controlPoint[1] : max(vMax, controlPoint[1]);
        }
    }
    return { "uMin" : uMin, "uMax" : uMax, "vMin" : vMin, "vMax" : vMax };
}

/** One line describing a loop's shape, for the diagnostic report. */
function describeLoop(loop is array) returns string
{
    if (size(loop) == 0)
    {
        return "empty";
    }
    var degrees = "";
    for (var curve in loop)
    {
        degrees ~= (degrees == "" ? "" : ",") ~ curve.degree ~ (curve.isRational ? "R" : "");
    }
    const extent = loopUVExtent(loop);
    return size(loop) ~ " curves (deg " ~ degrees ~ ", dim " ~ loop[0].dimension ~ "), u [" ~
        extent.uMin ~ ", " ~ extent.uMax ~ "] v [" ~ extent.vMin ~ ", " ~ extent.vMax ~ "]";
}

/**
 * Emit the surface WITH its trim, carrying the extracted loops through untouched. Experimental.
 *
 * Reports the loop structure (how many loops, how many curves each, degrees, dimension), the loops'
 * UV extent against the surface's knot domain, and whether the parameter domain survived
 * normalization, elevation and editing - the loops are only valid for as long as it does.
 *
 * Builds the outer-trimmed sheet from the outer loop, one patch per inner loop as its own body, and
 * one all-loops-concatenated attempt.
 */
function emitTrimmedSurface(context is Context, id is Id, idGenerator is function, surface is map, extraction is map, domainBeforeEdits is map)
{
    const domainNow = surfaceDomains(surface);
    // A held domain is necessary and not sufficient: uniformizing a closed direction re-maps
    // parameter to point INSIDE a domain it preserves exactly, so every loop coordinate can name a
    // different place on the surface while all four comparisons pass. prepareSurface's flag is
    // therefore part of the verdict.
    const domainHeld = abs(domainNow.u.start - domainBeforeEdits.u.start) < 1e-10 &&
        abs(domainNow.u.end - domainBeforeEdits.u.end) < 1e-10 &&
        abs(domainNow.v.start - domainBeforeEdits.v.start) < 1e-10 &&
        abs(domainNow.v.end - domainBeforeEdits.v.end) < 1e-10 &&
        surface.reparameterized != true;

    // Trimmed mode approximates unconditionally - evSurfaceDefinition returns no loops, so the
    // matched pair can only come from evApproximateBSplineSurface. Say so rather than let the
    // no-silent-approximation rule be quietly bypassed by a result mode.
    var report = "TRIM PROBE (surface + loops both read at " ~ toString(extraction.tolerance) ~
        ", since only evApproximateBSplineSurface returns loops). Surface domain u [" ~
        domainNow.u.start ~ ", " ~ domainNow.u.end ~ "] v [" ~ domainNow.v.start ~ ", " ~ domainNow.v.end ~ "]. " ~
        "Parameter map preserved through normalize/uniformize/elevate/edit: " ~
        (domainHeld ? "YES" : (surface.reparameterized == true ?
                "NO - a closed direction was re-parameterized to arc length, loops are invalid" :
                "NO - loops are invalid")) ~ ". " ~
        "Outer loop: " ~ describeLoop(extraction.outerLoop) ~ ". Inner loops: " ~ size(extraction.innerLoops);
    for (var loopIndex = 0; loopIndex < size(extraction.innerLoops); loopIndex += 1)
    {
        report ~= " | #" ~ loopIndex ~ " " ~ describeLoop(extraction.innerLoops[loopIndex]);
    }
    reportFeatureInfo(context, id, report);

    const surfaceToCreate = kernelSurface(surface);

    // No holes: the ordinary case, and the one already confirmed working.
    if (size(extraction.innerLoops) == 0)
    {
        if (size(extraction.outerLoop) == 0)
        {
            opCreateBSplineSurface(context, idGenerator(), { "bSplineSurface" : surfaceToCreate });
        }
        else
        {
            opCreateBSplineSurface(context, idGenerator(), {
                        "bSplineSurface" : surfaceToCreate,
                        "boundaryBSplineCurves" : extraction.outerLoop
                    });
        }
        return;
    }

    // Holes are made topologically, after construction, and without a boolean.
    // `boundaryBSplineCurves` is single-closed-loop by contract and there is no inner-loop input, so
    // inner loops cannot be carried through a B-spline surface definition at construction time.
    //
    //   1. build the outer-trimmed sheet;
    //   2. build each hole's own patch from that hole's loop, legal as one closed loop each;
    //   3. imprint each patch's boundary EDGES onto the outer sheet with opSplitFace;
    //   4. delete the patch bodies, which were only ever tools;
    //   5. opDeleteFace the enclosed face with leaveOpen, leaving a genuine hole.
    //
    // Step 3 uses the patches' EDGES as `edgeTools`, not the patches as `bodyTools`: the patches
    // share their surface with the target exactly, so intersecting them as bodies would be a
    // coincident-surface intersection, while their edges already lie exactly on the target face.
    const outerSheetId = idGenerator();
    opCreateBSplineSurface(context, outerSheetId, {
                "bSplineSurface" : surfaceToCreate,
                "boundaryBSplineCurves" : extraction.outerLoop
            });

    // Captured BEFORE the imprint: these stay attributed to the sheet's own creation, while the
    // imprinted edges will belong to the split. That difference is what identifies the hole later.
    const outerBoundaryEdges = qCreatedBy(outerSheetId, EntityType.EDGE);
    const sheetBody = qCreatedBy(outerSheetId, EntityType.BODY);

    var patchBodies = [];
    for (var loopIndex = 0; loopIndex < size(extraction.innerLoops); loopIndex += 1)
    {
        const patchId = idGenerator();
        try
        {
            opCreateBSplineSurface(context, patchId, {
                        "bSplineSurface" : surfaceToCreate,
                        "boundaryBSplineCurves" : extraction.innerLoops[loopIndex]
                    });
            patchBodies = append(patchBodies, qCreatedBy(patchId, EntityType.BODY));
            opSplitFace(context, idGenerator(), {
                        "faceTargets" : qOwnedByBody(sheetBody, EntityType.FACE),
                        "edgeTools" : qCreatedBy(patchId, EntityType.EDGE)
                    });
        }
        catch (holeError)
        {
            reportFeatureWarning(context, id, "Hole " ~ loopIndex ~ " could not be imprinted: " ~ holeError);
        }
    }

    if (size(patchBodies) > 0)
    {
        opDeleteBodies(context, idGenerator(), { "entities" : qUnion(patchBodies) });
    }

    // The face to keep is the one still carrying the sheet's ORIGINAL outer boundary; everything
    // else on the body is enclosed by an imprinted loop and is a hole. A topological test, so it
    // holds for a hole of any shape.
    const keptFace = qIntersection(qOwnedByBody(sheetBody, EntityType.FACE),
        qAdjacent(outerBoundaryEdges, AdjacencyType.EDGE, EntityType.FACE));
    const holeFaces = qSubtraction(qOwnedByBody(sheetBody, EntityType.FACE), keptFace);

    if (!isQueryEmpty(context, holeFaces))
    {
        try
        {
            opDeleteFace(context, idGenerator(), {
                        "deleteFaces" : holeFaces,
                        "includeFillet" : false,
                        "capVoid" : false,
                        "leaveOpen" : true
                    });
            reportFeatureInfo(context, id, "TRIM PROBE: holes made by imprint + delete face - " ~
                size(evaluateQuery(context, holeFaces)) ~ " enclosed face(s) removed, no boolean used.");
        }
        catch (deleteError)
        {
            reportFeatureWarning(context, id, "Enclosed faces were imprinted but could not be deleted: " ~ deleteError);
        }
    }
    else
    {
        reportFeatureWarning(context, id, "No enclosed face appeared after imprinting the inner loops, so no hole " ~
            "was made. The imprint likely did not split the face - check that the inner loop edges lie on it.");
    }
}

/**
 * Swap the target face's underlying surface for the one just created. The target keeps its trim
 * loops, holes and inner loops, because opReplaceFace substitutes the surface beneath loops that
 * already exist rather than rebuilding topology.
 *
 * The target must be a face on a real body. opReplaceFace is a direct edit and re-derives the
 * replaced face's boundary by intersecting with the faces around it, which a single-face sheet body
 * has none of - its edges are all free.
 *
 * One orientation is tried, then the other, since opReplaceFace cares which way the template's
 * normal points. Plain try/catch, never `try silent`, which swallows the first failure without
 * running the catch. The retry takes a distinct id, because a thrown op still registers its id. The
 * template is deleted only if the replace actually happened.
 */
function replaceTargetFace(context is Context, id is Id, idGenerator is function, face is Query, templateId is Id)
{
    const templateFace = qCreatedBy(templateId, EntityType.FACE);

    // Compute the sense rather than guessing it by retrying: the sign of
    // dot(targetNormal, templateNormal), each read by evFaceTangentPlane at the face's parameter
    // midpoint, as std replaceFace.fs does. Multi-face targets and multi-face templates are both
    // supported natively, so replacing a whole strip with one surface needs no per-face loop.
    var oppositeSense = false;
    const targetPlane = try(evFaceTangentPlane(context, { "face" : face, "parameter" : vector(0.5, 0.5) }));
    const templatePlane = try(evFaceTangentPlane(context, { "face" : templateFace, "parameter" : vector(0.5, 0.5) }));
    if (targetPlane != undefined && templatePlane != undefined)
    {
        oppositeSense = dot(targetPlane.normal, templatePlane.normal) < 0;
    }

    // Only the replace is inside the try, so that a throw from the template delete - the template
    // already consumed, the query already empty - is not read as a replace failure and sent into the
    // flipped retry.
    var replaced = false;
    try
    {
        opReplaceFace(context, idGenerator(), {
                    "replaceFaces" : face,
                    "templateFace" : templateFace,
                    "oppositeSense" : oppositeSense
                });
        replaced = true;
    }
    catch (firstError)
    {
        // One flipped retry, for the case where the normal comparison was degenerate rather than
        // wrong - a merged strip whose midpoint normal is not representative of the whole. This is
        // a fallback for an unreadable measurement, not a substitute for taking one.
        try
        {
            opReplaceFace(context, idGenerator(), {
                        "replaceFaces" : face,
                        "templateFace" : templateFace,
                        "oppositeSense" : !oppositeSense
                    });
            replaced = true;
        }
        catch (secondError)
        {
            reportFeatureWarning(context, id, "Replace face failed with the computed sense (" ~ oppositeSense ~
                ") and with it flipped; the rebuilt surface has been left in place so it can be inspected. " ~
                "Computed: " ~ firstError ~ " Flipped: " ~ secondError);
        }
    }

    // Tidying up the template is not part of deciding whether the replace worked, so its own
    // failure is silent - there is nothing for a user to do about it and nothing wrong with the
    // result if the body is already gone.
    if (replaced)
    {
        try silent
        {
            opDeleteBodies(context, idGenerator(), { "entities" : qCreatedBy(templateId, EntityType.BODY) });
        }
    }
}

//==================================================================
//=========================== Utilities ============================
//==================================================================

/**
 * The Greville abscissa of a control point in one direction - the parameter at which that control
 * point has the most influence, and so the parameter to evaluate a frame at. The knot array already
 * carries the periodic padding, so no special handling is needed to compute it.
 *
 * For a periodic direction the first few abscissae land below the domain start, out in the padding;
 * those are wrapped forward by one period to the geometrically identical location.
 */
function grevilleParameterInDomain(knots is array, degree is number, controlPointIndex is number, isPeriodic is boolean) returns number
{
    var sum = 0;
    for (var j = 1; j <= degree; j += 1)
    {
        sum += knots[controlPointIndex + j];
    }
    var parameter = sum / degree;

    const domain = knotDomain(knots, degree);
    if (isPeriodic)
    {
        const period = domain.end - domain.start;
        while (parameter < domain.start)
        {
            parameter += period;
        }
        while (parameter >= domain.end)
        {
            parameter -= period;
        }
        return parameter;
    }
    return min(max(parameter, domain.start), domain.end);
}

/**
 * The surface's own frame at a control point: the two isoparametric tangents and the normal, from
 * the module's exact derivative evaluation. Throws where the surface is degenerate (a cone apex or
 * pole), which the caller turns into a warning and a fall back to XYZ mode.
 */
function surfaceFrameAtControlPoint(surface is map, uIndex is number, vIndex is number) returns map
{
    const uParameter = grevilleParameterInDomain(surface.uKnots, surface.uDegree, uIndex, surface.isUPeriodic == true);
    const vParameter = grevilleParameterInDomain(surface.vKnots, surface.vDegree, vIndex, surface.isVPeriodic == true);
    const derivatives = evaluateBSplineSurfaceDerivatives(surface, uParameter, vParameter, 1, 1);
    const uTangent = derivatives[1][0];
    const vTangent = derivatives[0][1];
    const crossProduct = cross(uTangent, vTangent);
    if (squaredNorm(crossProduct) <= 1e-20 * squaredNorm(uTangent) * squaredNorm(vTangent))
    {
        throw "Degenerate surface frame";
    }
    return {
            "uDirection" : normalize(uTangent),
            "vDirection" : normalize(vTangent),
            "normal" : normalize(crossProduct)
        };
}

/**
 * Draw the control net: every net edge in both directions, over the EDITABLE points only, so a
 * periodic net does not draw its padding twice. U net lines are MAGENTA and V lines are CYAN,
 * matching how Onshape colours U and V isoparametric curves elsewhere in the product.
 */
function showControlNet(context is Context, surface is map)
{
    const counts = fundamentalControlPointCounts(surface);
    const closeU = surface.isUPeriodic == true;
    const closeV = surface.isVPeriodic == true;

    for (var uIndex = 0; uIndex < counts.u; uIndex += 1)
    {
        for (var vIndex = 0; vIndex < counts.v; vIndex += 1)
        {
            const point = surface.controlPoints[uIndex][vIndex];
            if (uIndex + 1 < counts.u || closeU)
            {
                const next = surface.controlPoints[(uIndex + 1) % counts.u][vIndex];
                if (!tolerantEquals(point, next))
                {
                    addDebugLine(context, point, next, DebugColor.MAGENTA); // along U
                }
            }
            if (vIndex + 1 < counts.v || closeV)
            {
                const next = surface.controlPoints[uIndex][(vIndex + 1) % counts.v];
                if (!tolerantEquals(point, next))
                {
                    addDebugLine(context, point, next, DebugColor.CYAN); // along V
                }
            }
        }
    }
}

/** Populate the read-only "Show details" fields. Mirrors editCurve.fs's updateCurveData. Counts are
    the EDITABLE ones, so they match the number of handles on screen rather than the stored arrays'
    padded size. `countsAsRead` are the same counts before the control net mode acted, so the pair
    reads as what the mode did.

    @param countsAsRead {map} : `u` and `v`, from fundamentalControlPointCounts on the net as read */
function updateSurfaceData(context is Context, id is Id, surface is map, countsAsRead is map)
{
    const counts = fundamentalControlPointCounts(surface);
    setFeatureComputedParameter(context, id, { "name" : "surfaceUDegree", "value" : surface.uDegree });
    setFeatureComputedParameter(context, id, { "name" : "surfaceVDegree", "value" : surface.vDegree });
    setFeatureComputedParameter(context, id, { "name" : "surfaceNumUCPs", "value" : counts.u });
    setFeatureComputedParameter(context, id, { "name" : "surfaceNumVCPs", "value" : counts.v });
    setFeatureComputedParameter(context, id, { "name" : "surfaceReadNumUCPs", "value" : countsAsRead.u });
    setFeatureComputedParameter(context, id, { "name" : "surfaceReadNumVCPs", "value" : countsAsRead.v });
}

/** Mirrors editCurve.fs's indexIsValid, for a (u, v) pair. */
function indexIsValid(context is Context, id is Id, uIndex is number, vIndex is number, surface is map) returns boolean
{
    const counts = fundamentalControlPointCounts(surface);
    if (uIndex < 0 || uIndex > counts.u - 1 || vIndex < 0 || vIndex > counts.v - 1)
    {
        reportFeatureWarning(context, id, "Control point index is out of range; this net has " ~ counts.u ~ " x " ~
            counts.v ~ " editable control points.", ["selectedUIndex", "selectedVIndex"]);
        return false;
    }
    return true;
}

/** Mirrors editCurve.fs's indicesAreValid, for (u, v) pairs. */
function indicesAreValid(context is Context, id is Id, indices is array, surface is map) returns boolean
{
    const counts = fundamentalControlPointCounts(surface);
    for (var index in indices)
    {
        if (index.uIndexValue < 0 || index.uIndexValue > counts.u - 1 ||
            index.vIndexValue < 0 || index.vIndexValue > counts.v - 1)
        {
            reportFeatureWarning(context, id, "Control point index is out of range; this net has " ~ counts.u ~ " x " ~
                counts.v ~ " editable control points.", ["selectedIndices"]);
            return false;
        }
    }
    return true;
}
