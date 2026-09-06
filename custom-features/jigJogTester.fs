FeatureScript 3070;
// JigJog test suite — live probes and fixtures for the Sheet Metal JigJog feature
// (plan: docs/specs/SHEET_METAL_JIGJOG_SPEC.md). Selection-free by construction: the fixture
// features build sheet metal models, the probe features find those models by wall geometry,
// so the set inserts into an empty Part Studio with no picks.
//
// The probes answer the architecture's single load-bearing question: does
// updateSheetMetalGeometry fold an edge marked SMJointType.BEND when one of its two walls is
// cylindrical? The JigJog curved pipeline places sharp bend edges between the rolled wall,
// the planar riser, and the end wall, so everything downstream assumes the answer is yes.
// The planar control runs the identical pipeline on a flat wall, so a shared-pipeline defect
// fails both probes while a genuine cylinder-adjacency limit fails only the cylinder one.
// Fixture and probe are separate features on purpose: the probe modifies a model that a
// prior feature created, which is the situation JigJog itself runs in, and it keeps each
// feature evaluation to a single updateSheetMetalGeometry call.
//
// Insert order: jigJogFlatFixture, jigJogRolledFixture, jigJogEdgeBendControl,
// jigJogEdgeBendProbe. Each probe locates its wall by geometry (the one planar master wall /
// the one cylindrical master wall), so the order of the two probes does not matter.

import(path : "onshape/std/common.fs", version : "3070.0");
import(path : "onshape/std/geometry.fs", version : "3070.0");
import(path : "onshape/std/attributes.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalStart.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalFlange.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalJog.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalUtils.fs", version : "3070.0");
import(path : "onshape/std/sheetMetalAttribute.fs", version : "3070.0");
import(path : "onshape/std/wrapSurface.fs", version : "3070.0");
import(path : "onshape/std/properties.fs", version : "3070.0");

// Same-document import; Onshape rewrites the version to the tab's latest microversion on
// commit, so the read-back differs from this file on exactly this line.
import(path : "a5b638e0ee7f8624c3c448b1", version : "9be64178d6c3ac207c05235e"); //sheetMetalJigJog.fs

const PROBE_ARC_RADIUS = 50 * millimeter;

const PROBE_DEPTH = 60 * millimeter;

const PROBE_THICKNESS = 2 * millimeter;

const PROBE_BEND_RADIUS = 3 * millimeter;

const PROBE_PATCH_WIDTH = 25 * millimeter;

const PROBE_PATCH_TILT = 30 * degree;

/**
 * A flat sheet metal wall: one sketch line extruded as a sheet metal model.
 */
annotation { "Feature Type Name" : "JigJog fixture: flat wall" }
export const jigJogFlatFixture = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        buildWallFixture(context, id, false);
    }, {});

/**
 * A rolled sheet metal wall: one sketch arc extruded as a sheet metal model. The arc is not
 * listed in bendArcs, so it becomes a cylindrical WALL, not a bend.
 */
annotation { "Feature Type Name" : "JigJog fixture: rolled wall" }
export const jigJogRolledFixture = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        buildWallFixture(context, id, true);
    }, {});

/**
 * The environment control: runs the STD flange feature programmatically on the flat
 * fixture's wall. A pass proves the fixture models are valid sheet metal that std features
 * can extend; a fail points at the fixtures themselves rather than the edge-bend pipeline.
 */
annotation { "Feature Type Name" : "JigJog control: std flange on fixture" }
export const jigJogStdFlangeControl = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        println("[jigjog] stdFlangeOnFixture control");
        const allMasterFacesQ = qEntityFilter(qUnion(getSMDefinitionEntities(context, qOwnedByBody(qAllModifiableSolidBodies(), EntityType.FACE), EntityType.FACE)), EntityType.FACE);
        const planarMasterWalls = evaluateQuery(context, qGeometry(allMasterFacesQ, GeometryType.PLANE));
        if (size(planarMasterWalls) != 1)
        {
            println("VERDICT stdFlangeOnFixture: FAIL (expected exactly one planar master wall, found " ~ size(planarMasterWalls) ~ ")");
            return;
        }
        // The flange selection is a resultant solid edge; find one on a solid face that maps
        // to the fixture's wall.
        var flangeEdge = undefined;
        for (var solidFace in evaluateQuery(context, qOwnedByBody(qAllModifiableSolidBodies(), EntityType.FACE)))
        {
            const defFaces = evaluateQuery(context, qEntityFilter(qUnion(getSMDefinitionEntities(context, solidFace, EntityType.FACE)), EntityType.FACE));
            if (size(defFaces) == 1 && defFaces[0] == planarMasterWalls[0])
            {
                const faceEdges = evaluateQuery(context, qGeometry(qAdjacent(solidFace, AdjacencyType.EDGE, EntityType.EDGE), GeometryType.LINE));
                if (size(faceEdges) > 0)
                {
                    flangeEdge = faceEdges[0];
                    break;
                }
            }
        }
        if (flangeEdge == undefined)
        {
            println("VERDICT stdFlangeOnFixture: FAIL (no solid edge found on the fixture wall)");
            return;
        }
        var flangeError = undefined;
        try
        {
            sheetMetalFlange(context, id + "flange", {
                        "edges" : flangeEdge,
                        "distance" : PROBE_PATCH_WIDTH,
                        "bendAngle" : 90 * degree
                    });
        }
        catch (error)
        {
            flangeError = error;
        }
        if (flangeError != undefined)
        {
            println("VERDICT stdFlangeOnFixture: FAIL (std flange threw: " ~ toString(flangeError) ~ ")");
            throw flangeError;
        }
        println("VERDICT stdFlangeOnFixture: PASS (std flange regenerated on the fixture)");
    }, {});

/**
 * The planar control: welds a tilted planar patch onto a straight edge of the flat fixture's
 * wall, marks the shared edge SMJointType.BEND, rebuilds, and prints a VERDICT line.
 */
annotation { "Feature Type Name" : "JigJog control: edge bend on plane" }
export const jigJogEdgeBendControl = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        edgeBendProbeCore(context, id, "edgeBendOnPlane", GeometryType.PLANE);
    }, {});

/**
 * The cylinder probe: the identical pipeline on the rolled fixture's wall.
 */
annotation { "Feature Type Name" : "JigJog probe: edge bend on cylinder" }
export const jigJogEdgeBendProbe = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        edgeBendProbeCore(context, id, "edgeBendOnCylinder", GeometryType.CYLINDER);
    }, {});

/**
 * Probes 2 and 3 of the plan: opWrap unwrap of the rolled master wall onto its tangent plane
 * (landing anchored at a ruling, developed width and area measured against the analytic
 * values), and opExtractSurface with offset (concentric copy, radius delta measured). Both
 * are non-destructive — they read the master face, build new bodies, measure, and delete
 * them — so this probe can run after the edge-bend probes in the same studio.
 */
annotation { "Feature Type Name" : "JigJog probe: unwrap and offset copy" }
export const jigJogWrapOffsetProbe = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        println("[jigjog] wrapAndOffset probe");
        const allMasterFacesQ = qEntityFilter(qUnion(getSMDefinitionEntities(context, qOwnedByBody(qAllModifiableSolidBodies(), EntityType.FACE), EntityType.FACE)), EntityType.FACE);
        const masterCylWalls = evaluateQuery(context, qGeometry(allMasterFacesQ, GeometryType.CYLINDER));
        if (size(masterCylWalls) != 1)
        {
            println("VERDICT wrapAndOffset: FAIL (expected exactly one cylindrical master wall, found " ~ size(masterCylWalls) ~ ")");
            return;
        }
        const masterCylFace = masterCylWalls[0];
        const cylDef = evSurfaceDefinition(context, { "face" : masterCylFace });
        const axisLine = line(cylDef.coordSystem.origin, cylDef.coordSystem.zAxis);

        const rulingEdges = evaluateQuery(context, qGeometry(qAdjacent(masterCylFace, AdjacencyType.EDGE, EntityType.EDGE), GeometryType.LINE));
        if (size(rulingEdges) == 0)
        {
            println("VERDICT wrapAndOffset: FAIL (no ruling edge on the rolled wall)");
            return;
        }
        const edgeTangent = evEdgeTangentLine(context, { "edge" : rulingEdges[0], "parameter" : 0.5 });
        const anchorPoint = edgeTangent.origin;
        const anchorDirection = edgeTangent.direction;
        const radialAtAnchor = normalize(anchorPoint - project(axisLine, anchorPoint));

        // Unwrap the whole rolled wall onto its tangent plane at the anchor ruling.
        const sourceSurface = makeWrapCylinder(cylDef, anchorPoint, anchorDirection);
        const destinationSurface = makeWrapPlane(plane(anchorPoint, radialAtAnchor), anchorPoint, anchorDirection);
        var wrapError = undefined;
        try
        {
            opWrap(context, id + "unwrap", {
                        "wrapType" : WrapType.SIMPLE,
                        "entities" : masterCylFace,
                        "source" : sourceSurface,
                        "destination" : destinationSurface
                    });
        }
        catch (error)
        {
            wrapError = error;
        }
        if (wrapError != undefined)
        {
            println("VERDICT wrapAndOffset: FAIL (opWrap unwrap threw: " ~ toString(wrapError) ~ ")");
            throw wrapError;
        }

        // Isometry checks: area is preserved, and the developed width equals the arc length
        // at the master surface radius. The rolled fixture is a quarter cylinder.
        const wallArea = evArea(context, { "entities" : masterCylFace });
        const flatArea = evArea(context, { "entities" : qCreatedBy(id + "unwrap", EntityType.FACE) });
        const analyticWidth = cylDef.radius * PI / 2;
        const acrossDirection = normalize(cross(radialAtAnchor, anchorDirection));
        const flatBox = evBox3d(context, {
                    "topology" : qCreatedBy(id + "unwrap", EntityType.BODY),
                    "cSys" : coordSystem(anchorPoint, acrossDirection, radialAtAnchor)
                });
        const measuredWidth = flatBox.maxCorner[0] - flatBox.minCorner[0];
        const areaError = abs(flatArea - wallArea) / wallArea;
        const widthError = abs(measuredWidth - analyticWidth);
        println("[jigjog] unwrap area: wall " ~ roundToPrecision(wallArea / millimeter ^ 2, 2)
                ~ " mm2, flat " ~ roundToPrecision(flatArea / millimeter ^ 2, 2) ~ " mm2, relative error " ~ roundToPrecision(areaError, 6));
        println("[jigjog] unwrap width: measured " ~ roundToPrecision(measuredWidth / millimeter, 4)
                ~ " mm, analytic " ~ roundToPrecision(analyticWidth / millimeter, 4) ~ " mm");

        // Offset copy: a concentric cylinder whose radius moved by exactly the offset.
        const offsetDistance = 5 * millimeter;
        var offsetError = undefined;
        try
        {
            opExtractSurface(context, id + "offsetCopy", {
                        "faces" : masterCylFace,
                        "offset" : offsetDistance,
                        "useFacesAroundToTrimOffset" : false
                    });
        }
        catch (error)
        {
            offsetError = error;
        }
        if (offsetError != undefined)
        {
            println("VERDICT wrapAndOffset: FAIL (opExtractSurface offset threw: " ~ toString(offsetError) ~ ")");
            throw offsetError;
        }
        const offsetDef = evSurfaceDefinition(context, { "face" : qCreatedBy(id + "offsetCopy", EntityType.FACE) });
        var radiusDelta = -1 * millimeter;
        if (offsetDef is Cylinder)
        {
            radiusDelta = abs(offsetDef.radius - cylDef.radius);
        }
        println("[jigjog] offset copy radius: original " ~ roundToPrecision(cylDef.radius / millimeter, 4)
                ~ " mm, offset " ~ roundToPrecision(offsetDef.radius / millimeter, 4) ~ " mm");

        opDeleteBodies(context, id + "cleanup", {
                    "entities" : qUnion([qCreatedBy(id + "unwrap", EntityType.BODY), qCreatedBy(id + "offsetCopy", EntityType.BODY)])
                });

        if (areaError < 1e-6 && widthError < 1e-6 * meter && abs(radiusDelta - offsetDistance) < 1e-9 * meter)
        {
            println("VERDICT wrapAndOffset: PASS (unwrap isometric and anchored, offset copy concentric at the requested radius)");
        }
        else
        {
            println("VERDICT wrapAndOffset: FAIL (area error " ~ areaError ~ ", width error " ~ (widthError / millimeter) ~ " mm, radius delta " ~ (radiusDelta / millimeter) ~ " mm)");
        }
    }, {});

/**
 * Planar parity: two identical flat walls, one jogged by the STD Jog feature and one by
 * Sheet Metal JigJog's planar delegation path, with identical parameters. The delegation is
 * the same exported std machinery, so the results must match exactly: equal volume, equal
 * face and edge counts, and bounding boxes that coincide once fixture B is shifted back by
 * the fixture spacing.
 */
annotation { "Feature Type Name" : "JigJog test: planar parity" }
export const jigJogPlanarParity = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        println("[jigjog] planarParity test");
        const spacing = 100 * millimeter;
        const masterA = buildParityWall(context, id + "fixA", 0 * millimeter);
        const masterB = buildParityWall(context, id + "fixB", spacing);
        if (masterA == undefined || masterB == undefined)
        {
            println("VERDICT planarParity: FAIL (fixture wall did not resolve)");
            return;
        }

        // Bend lines drawn on the Front plane, which contains both walls (the profiles run
        // along X at y = 0, extruded in Z).
        var sketchA = newSketch(context, id + "lineA", {
                "sketchPlane" : qCreatedBy(makeId("Front"), EntityType.FACE)
            });
        skLineSegment(sketchA, "line1", {
                    "start" : vector(10, 30) * millimeter,
                    "end" : vector(50, 30) * millimeter
                });
        skSolve(sketchA);
        var sketchB = newSketch(context, id + "lineB", {
                "sketchPlane" : qCreatedBy(makeId("Front"), EntityType.FACE)
            });
        skLineSegment(sketchB, "line1", {
                    "start" : vector(110, 30) * millimeter,
                    "end" : vector(150, 30) * millimeter
                });
        skSolve(sketchB);

        const jogParameters = {
                "holdOtherSide" : false,
                "oppositeAngle" : false,
                "bendAlignment" : BendAlignment.BEND_LINE,
                "angleControlType" : BendAngleControlType.BEND_ANGLE,
                "bendAngle" : 90 * degree,
                "bendAngleSetProgrammatically" : false,
                "useDefaultRadius" : true,
                "useDefaultKFactor" : true,
                "offsetType" : JogOffsetBoundingType.BLIND,
                "bendOffset" : 10 * millimeter,
                "bendOffsetAnchor" : JogOffsetAnchor.NOMINAL,
                "jogEndStyle" : JigJogEndStyle.OFFSET,
                "preserveMaterial" : true
            };
        sheetMetalJog(context, id + "jogA", mergeMaps(jogParameters, {
                        "face" : pickWallFace(context, masterA),
                        "bendReference" : qCreatedBy(id + "lineA", EntityType.EDGE)
                    }));
        sheetMetalJigJog(context, id + "jogB", mergeMaps(jogParameters, {
                        "face" : pickWallFace(context, masterB),
                        "bendReference" : qCreatedBy(id + "lineB", EntityType.EDGE)
                    }));

        const solidA = solidForMaster(context, masterA);
        const solidB = solidForMaster(context, masterB);
        if (solidA == undefined || solidB == undefined)
        {
            println("VERDICT planarParity: FAIL (jogged solid did not resolve for A or B)");
            return;
        }
        const volumeA = evVolume(context, { "entities" : solidA });
        const volumeB = evVolume(context, { "entities" : solidB });
        const faceCountA = size(evaluateQuery(context, qOwnedByBody(solidA, EntityType.FACE)));
        const faceCountB = size(evaluateQuery(context, qOwnedByBody(solidB, EntityType.FACE)));
        const edgeCountA = size(evaluateQuery(context, qOwnedByBody(solidA, EntityType.EDGE)));
        const edgeCountB = size(evaluateQuery(context, qOwnedByBody(solidB, EntityType.EDGE)));
        const boxA = evBox3d(context, { "topology" : solidA });
        const boxB = evBox3d(context, { "topology" : solidB });
        const shift = vector(spacing, 0 * millimeter, 0 * millimeter);
        const cornerError = max(norm(boxB.minCorner - shift - boxA.minCorner), norm(boxB.maxCorner - shift - boxA.maxCorner));
        const volumeError = abs(volumeB - volumeA) / volumeA;

        println("[jigjog] parity volumes: A " ~ roundToPrecision(volumeA / millimeter ^ 3, 3)
                ~ " mm3, B " ~ roundToPrecision(volumeB / millimeter ^ 3, 3) ~ " mm3, relative error " ~ volumeError);
        println("[jigjog] parity counts: faces A " ~ faceCountA ~ " B " ~ faceCountB
                ~ ", edges A " ~ edgeCountA ~ " B " ~ edgeCountB);
        println("[jigjog] parity bounding box corner error: " ~ roundToPrecision(cornerError / millimeter, 6) ~ " mm");

        if (volumeError < 1e-9 && faceCountA == faceCountB && edgeCountA == edgeCountB && cornerError < 1e-6 * millimeter)
        {
            println("VERDICT planarParity: PASS (identical volume, topology counts, and shifted bounding box)");
        }
        else
        {
            println("VERDICT planarParity: FAIL (see the deltas above)");
        }
    }, {});

/**
 * Live test of the curved pipeline: a rolled wall jogged by Sheet Metal JigJog with an
 * OFFSET end. Measures the rebuilt master: exactly three walls (fixed cylinder at the
 * original radius, planar riser, end cylinder at exactly radius plus/minus the jog offset)
 * and BEND joints on both junction edges. The radius delta is the folded-offset exactness
 * check — it must equal the requested offset independent of the bend radius.
 */
annotation { "Feature Type Name" : "JigJog test: cylinder offset jog" }
export const jigJogCylinderOffsetTest = defineSheetMetalFeature(function(context is Context, id is Id, definition is map)
    precondition
    {
    }
    {
        println("[jigjog] cylinderOffsetJog test");
        const jogOffset = 10 * millimeter;
        const testBendAngle = 60 * degree;
        const arcCenter = vector(200, 0) * millimeter;

        // Rolled fixture: quarter arc about arcCenter, extruded to a sheet metal model.
        var sketch = newSketch(context, id + "profile", {
                "sketchPlane" : qCreatedBy(makeId("Top"), EntityType.FACE)
            });
        skArc(sketch, "arc1", {
                    "start" : arcCenter + vector(PROBE_ARC_RADIUS, 0 * millimeter),
                    "mid" : arcCenter + vector(PROBE_ARC_RADIUS, PROBE_ARC_RADIUS) / sqrt(2),
                    "end" : arcCenter + vector(0 * millimeter, PROBE_ARC_RADIUS)
                });
        skSolve(sketch);
        sheetMetalStart(context, id + "start", {
                    "process" : SMProcessType.EXTRUDE,
                    "sketchCurves" : qCreatedBy(id + "profile", EntityType.EDGE),
                    "endBound" : SMExtrudeBoundingType.BLIND,
                    "depth" : PROBE_DEPTH,
                    "thickness" : PROBE_THICKNESS,
                    "radius" : PROBE_BEND_RADIUS
                });
        const solidQ = qBodyType(qCreatedBy(id + "start", EntityType.BODY), BodyType.SOLID);
        const masterFaces = evaluateQuery(context, qEntityFilter(qUnion(getSMDefinitionEntities(context, qOwnedByBody(solidQ, EntityType.FACE), EntityType.FACE)), EntityType.FACE));
        if (size(masterFaces) != 1)
        {
            println("VERDICT cylinderOffsetJog: FAIL (fixture wall did not resolve)");
            reportInPartName(context, "FAIL fixture wall count " ~ size(masterFaces));
            return;
        }
        const masterTrack = qUnion([masterFaces[0], startTracking(context, masterFaces[0])]);

        // Jog line at the 45-degree position of the arc, drawn as a sketch line on a plane
        // containing that ruling (sketch x runs along the world Z ruling direction).
        const rulingRadial = normalize(vector(1, 1, 0));
        const rulingBase = vector(arcCenter[0], arcCenter[1], 0 * millimeter) + rulingRadial * PROBE_ARC_RADIUS;
        var lineSketch = newSketchOnPlane(context, id + "jogLine", {
                "sketchPlane" : plane(rulingBase, rulingRadial, vector(0, 0, 1))
            });
        skLineSegment(lineSketch, "line1", {
                    "start" : vector(10, 0) * millimeter,
                    "end" : vector(50, 0) * millimeter
                });
        skSolve(lineSketch);

        reportInPartName(context, "stage fixture: masterFaces " ~ size(masterFaces));
        const wallPick = pickAnyWallFace(context, masterFaces[0]);
        println("[jigjog] wall pick resolved: " ~ size(evaluateQuery(context, wallPick)));
        reportInPartName(context, "stage wallPick: " ~ size(evaluateQuery(context, wallPick)));
        var jogError = undefined;
        try
        {
            sheetMetalJigJog(context, id + "jog", {
                        "face" : wallPick,
                        "bendReference" : sketchEntityQuery(id + "jogLine", EntityType.EDGE, "line1"),
                        "holdOtherSide" : false,
                        "oppositeAngle" : false,
                        "bendAlignment" : BendAlignment.BEND_LINE,
                        "angleControlType" : BendAngleControlType.BEND_ANGLE,
                        "bendAngle" : testBendAngle,
                        "bendAngleSetProgrammatically" : false,
                        "useDefaultRadius" : true,
                        "useDefaultKFactor" : true,
                        "offsetType" : JogOffsetBoundingType.BLIND,
                        "bendOffset" : jogOffset,
                        "bendOffsetAnchor" : JogOffsetAnchor.NOMINAL,
                        "jogEndStyle" : JigJogEndStyle.OFFSET,
                        "preserveMaterial" : false
                    });
        }
        catch (error)
        {
            jogError = error;
        }
        if (jogError != undefined)
        {
            // Print-only during pipeline bring-up: a rethrow aborts this test feature and
            // can take its printlns with it, leaving the notices pane empty.
            println("VERDICT cylinderOffsetJog: FAIL (JigJog threw: " ~ toString(jogError) ~ ")");
            reportInPartName(context, "FAIL jog threw " ~ toString(jogError));
            return;
        }
        reportInPartName(context, "stage jogReturned");

        // Pre-weld seam audit (meaningful while the pipeline's bring-up switch returns before
        // the weld): the riser and end wall are still separate sheets, so the master's fixed
        // wall, the riser, and the end wall can be compared edge to edge and normal to
        // normal — which is what a sheet union actually requires.
        const preWeldSheets = evaluateQuery(context, qBodyType(qCreatedBy(id + "jog", EntityType.BODY), BodyType.SHEET));
        if (size(preWeldSheets) > 0)
        {
            var riserFace = undefined;
            var endFace = undefined;
            for (var sheet in preWeldSheets)
            {
                for (var sheetFace in evaluateQuery(context, qOwnedByBody(sheet, EntityType.FACE)))
                {
                    const sheetSurface = evSurfaceDefinition(context, { "face" : sheetFace });
                    if (sheetSurface is Plane)
                    {
                        riserFace = sheetFace;
                    }
                    else if (sheetSurface is Cylinder)
                    {
                        endFace = sheetFace;
                    }
                }
            }
            const masterWallFace = qEntityFilter(masterTrack, EntityType.FACE);
            var audit = "preweld";
            if (riserFace != undefined)
            {
                // Every boundary edge of the riser, and its distance to the master wall face:
                // a union needs one edge exactly coincident, not merely a body touching.
                const riserEdges = evaluateQuery(context, qAdjacent(riserFace, AdjacencyType.EDGE, EntityType.EDGE));
                var closest = 1e9 * millimeter;
                for (var riserEdge in riserEdges)
                {
                    const toWall = try silent(evDistance(context, { "side0" : riserEdge, "side1" : masterWallFace }));
                    if (toWall != undefined && toWall.distance < closest)
                    {
                        closest = toWall.distance;
                    }
                }
                audit = audit ~ " riserEdges " ~ size(riserEdges)
                    ~ " minEdgeToWall " ~ roundToPrecision(closest / millimeter, 6) ~ "mm";

                // Normal agreement across the seam: sample both faces near the seam and
                // report the dot product of their normals with the wall's radial direction.
                const riserPlane = evFaceTangentPlane(context, { "face" : riserFace, "parameter" : vector(0.5, 0.5) });
                const wallPlane = evFaceTangentPlane(context, { "face" : masterWallFace, "parameter" : vector(0.5, 0.5) });
                audit = audit ~ " riserN " ~ roundToPrecision(dot(riserPlane.normal, rulingRadial), 4)
                    ~ " wallN " ~ roundToPrecision(dot(wallPlane.normal, rulingRadial), 4);
            }
            if (endFace != undefined)
            {
                const endSurface = evSurfaceDefinition(context, { "face" : endFace });
                audit = audit ~ " endRadius " ~ roundToPrecision(endSurface.radius / millimeter, 4) ~ "mm";
            }
            // The decisive comparison: run the pipeline's own weld here, where a failure
            // carries readable text. Succeeding here while failing inside the feature points
            // at the feature's transaction state rather than at the geometry.
            if (riserFace != undefined)
            {
                const masterWallBody = qOwnerBody(masterWallFace);
                var plainError = undefined;
                try
                {
                    opBoolean(context, id + "auditWeld", {
                                "allowSheets" : true,
                                "makeSolid" : false,
                                "tools" : qUnion([masterWallBody, qOwnerBody(riserFace)]),
                                "operationType" : BooleanOperationType.UNION,
                                "eraseImprintedEdges" : false
                            });
                }
                catch (error)
                {
                    plainError = error;
                }
                if (plainError == undefined)
                {
                    audit = audit ~ " | testWeld OK faces "
                        ~ size(evaluateQuery(context, qOwnedByBody(qOwnerBody(qEntityFilter(masterTrack, EntityType.FACE)), EntityType.FACE)));
                }
                else
                {
                    audit = audit ~ " | testWeld threw " ~ toString(plainError);
                }
            }
            println("[jigjog] " ~ audit);
            reportInPartName(context, audit);
            println("VERDICT cylinderOffsetJog: FAIL (stopped before weld for the seam audit)");
            return;
        }

        // Direct look at the master sheet body: wall count, wall kinds, and bend joints on
        // its edges.
        const masterSheetBodyQ = qOwnerBody(qEntityFilter(masterTrack, EntityType.FACE));
        const masterSheetFaces = evaluateQuery(context, qOwnedByBody(masterSheetBodyQ, EntityType.FACE));
        var masterPlanarWalls = 0;
        var masterRadiiReport = "";
        for (var sheetFace in masterSheetFaces)
        {
            const sheetSurface = evSurfaceDefinition(context, { "face" : sheetFace });
            if (sheetSurface is Plane)
            {
                masterPlanarWalls += 1;
            }
            else if (sheetSurface is Cylinder)
            {
                masterRadiiReport = masterRadiiReport ~ " " ~ roundToPrecision(sheetSurface.radius / millimeter, 4);
            }
        }
        var masterBendEdges = 0;
        for (var sheetEdge in evaluateQuery(context, qOwnedByBody(masterSheetBodyQ, EntityType.EDGE)))
        {
            const sheetJoint = try silent(getJointAttribute(context, sheetEdge));
            if (sheetJoint != undefined && sheetJoint.jointType != undefined && sheetJoint.jointType.value == SMJointType.BEND)
            {
                masterBendEdges += 1;
            }
        }
        println("[jigjog] master sheet: " ~ size(masterSheetFaces) ~ " wall(s), planar " ~ masterPlanarWalls
                ~ ", cylinder radii mm" ~ masterRadiiReport ~ ", bend edges " ~ masterBendEdges);

        // Rebuilt master: classify its walls and measure.
        const joggedSolid = solidForMaster(context, masterTrack);
        if (joggedSolid == undefined)
        {
            println("VERDICT cylinderOffsetJog: FAIL (jogged solid did not resolve)");
            reportInPartName(context, "FAIL jogged solid unresolved; masterSheet " ~ size(masterSheetFaces)
                    ~ " planar " ~ masterPlanarWalls ~ " radii" ~ masterRadiiReport ~ " sheetBends " ~ masterBendEdges);
            return;
        }
        const liveDefFaces = evaluateQuery(context, qEntityFilter(qUnion(getSMDefinitionEntities(context, qOwnedByBody(joggedSolid, EntityType.FACE), EntityType.FACE)), EntityType.FACE));
        var planarWalls = 0;
        var fixedRadius = -1 * millimeter;
        var endRadius = -1 * millimeter;
        for (var defFace in liveDefFaces)
        {
            const surfaceDefinition = evSurfaceDefinition(context, { "face" : defFace });
            if (surfaceDefinition is Plane)
            {
                planarWalls += 1;
            }
            else if (surfaceDefinition is Cylinder)
            {
                if (abs(surfaceDefinition.radius - PROBE_ARC_RADIUS) < 1e-9 * meter)
                {
                    fixedRadius = surfaceDefinition.radius;
                }
                else
                {
                    endRadius = surfaceDefinition.radius;
                }
            }
        }
        const radiusDelta = abs(endRadius - PROBE_ARC_RADIUS);
        var bendJoints = 0;
        for (var defEdge in evaluateQuery(context, qEntityFilter(qUnion(getSMDefinitionEntities(context, qOwnedByBody(joggedSolid, EntityType.FACE), EntityType.EDGE)), EntityType.EDGE)))
        {
            const jointAttribute = try silent(getJointAttribute(context, defEdge));
            if (jointAttribute != undefined && jointAttribute.jointType != undefined && jointAttribute.jointType.value == SMJointType.BEND)
            {
                bendJoints += 1;
                println("[jigjog] bend joint angle: " ~ roundToPrecision(jointAttribute.angle.value / degree, 3) ~ " deg");
            }
        }
        println("[jigjog] master walls: " ~ size(liveDefFaces) ~ " (planar " ~ planarWalls ~ ")");
        println("[jigjog] fixed radius: " ~ roundToPrecision(fixedRadius / millimeter, 6)
                ~ " mm, end radius: " ~ roundToPrecision(endRadius / millimeter, 6)
                ~ " mm, radius delta: " ~ roundToPrecision(radiusDelta / millimeter, 6) ~ " mm");
        println("[jigjog] bend joints on master edges: " ~ bendJoints);

        const passed = size(liveDefFaces) == 3 && planarWalls == 1 && bendJoints == 2 &&
            fixedRadius > 0 * meter && abs(radiusDelta - jogOffset) < 1e-9 * meter;
        var verdict;
        if (passed)
        {
            verdict = "VERDICT cylinderOffsetJog: PASS (three walls, planar riser, exact offset radius, two edge bends)";
        }
        else
        {
            verdict = "VERDICT cylinderOffsetJog: FAIL (walls " ~ size(liveDefFaces) ~ ", planar " ~ planarWalls
                ~ ", bends " ~ bendJoints ~ ", radius delta " ~ roundToPrecision(radiusDelta / millimeter, 6) ~ " mm)";
        }
        println(verdict);

        // The parts list is one API call with no Part Studio watcher behind it, and watchers
        // are a limited resource, so the verdict and its measurements ride out in the part
        // name as well as through the notices pane.
        setProperty(context, {
                    "entities" : joggedSolid,
                    "propertyType" : PropertyType.NAME,
                    "value" : verdict ~ " | walls " ~ size(liveDefFaces) ~ " planar " ~ planarWalls
                        ~ " bends " ~ bendJoints ~ " radiusDelta " ~ roundToPrecision(radiusDelta / millimeter, 6) ~ "mm"
                        ~ " masterSheet " ~ size(masterSheetFaces) ~ " sheetBends " ~ masterBendEdges
                });
    }, {});

/**
 * Writes `text` as the name of every solid in the studio. The parts list is one API call
 * with no Part Studio watcher behind it, and watchers are a limited resource, so a test's
 * progress and verdict ride out this way as well as through the notices pane. Called at each
 * milestone, so the surviving name shows how far a run got even when it returned early.
 */
function reportInPartName(context is Context, text is string)
{
    const solids = qAllModifiableSolidBodies();
    if (!isQueryEmpty(context, solids))
    {
        setProperty(context, {
                    "entities" : solids,
                    "propertyType" : PropertyType.NAME,
                    "value" : text
                });
    }
}

/**
 * The first resultant solid face that maps to the given master face — either thickness side
 * serves as jog's face pick.
 */
function pickAnyWallFace(context is Context, masterFace is Query) returns Query
{
    for (var solidFace in evaluateQuery(context, qOwnedByBody(qAllModifiableSolidBodies(), EntityType.FACE)))
    {
        const defFaces = qEntityFilter(qUnion(getSMDefinitionEntities(context, solidFace, EntityType.FACE)), EntityType.FACE);
        if (!isQueryEmpty(context, qIntersection([defFaces, qUnion([masterFace])])))
        {
            return solidFace;
        }
    }
    throw regenError("No resultant face found for the fixture wall.");
}

/**
 * Extrudes one sketch line along X at the given offset into a flat sheet metal wall and
 * returns a tracking-robust query for its single master face, or undefined.
 */
function buildParityWall(context is Context, id is Id, xOffset is ValueWithUnits)
{
    var sketch = newSketch(context, id + "profile", {
            "sketchPlane" : qCreatedBy(makeId("Top"), EntityType.FACE)
        });
    skLineSegment(sketch, "line1", {
                "start" : vector(xOffset, 0 * millimeter),
                "end" : vector(xOffset + 60 * millimeter, 0 * millimeter)
            });
    skSolve(sketch);
    sheetMetalStart(context, id + "start", {
                "process" : SMProcessType.EXTRUDE,
                "sketchCurves" : qCreatedBy(id + "profile", EntityType.EDGE),
                "endBound" : SMExtrudeBoundingType.BLIND,
                "depth" : PROBE_DEPTH,
                "thickness" : PROBE_THICKNESS,
                "radius" : PROBE_BEND_RADIUS
            });
    const solidQ = qBodyType(qCreatedBy(id + "start", EntityType.BODY), BodyType.SOLID);
    const masterFaces = evaluateQuery(context, qEntityFilter(qUnion(getSMDefinitionEntities(context, qOwnedByBody(solidQ, EntityType.FACE), EntityType.FACE)), EntityType.FACE));
    if (size(masterFaces) != 1)
    {
        return undefined;
    }
    return qUnion([masterFaces[0], startTracking(context, masterFaces[0])]);
}

/**
 * The resultant solid face on the +Y side of the given master wall face — a deterministic
 * pick for jog's face parameter, the same rule for both fixtures.
 */
function pickWallFace(context is Context, masterFaceQ is Query) returns Query
{
    for (var solidFace in evaluateQuery(context, qOwnedByBody(qAllModifiableSolidBodies(), EntityType.FACE)))
    {
        const defFaces = qEntityFilter(qUnion(getSMDefinitionEntities(context, solidFace, EntityType.FACE)), EntityType.FACE);
        if (isQueryEmpty(context, qIntersection([defFaces, masterFaceQ])))
        {
            continue;
        }
        const facePlane = evFaceTangentPlane(context, { "face" : solidFace, "parameter" : vector(0.5, 0.5) });
        if (dot(facePlane.normal, vector(0, 1, 0)) > 0.5)
        {
            return solidFace;
        }
    }
    throw regenError("No +Y resultant face found for the fixture wall.");
}

/**
 * The resultant solid whose definition faces include the given master face, or undefined.
 */
function solidForMaster(context is Context, masterFaceQ is Query)
{
    for (var solid in evaluateQuery(context, qAllModifiableSolidBodies()))
    {
        const defFaces = qEntityFilter(qUnion(getSMDefinitionEntities(context, qOwnedByBody(solid, EntityType.FACE), EntityType.FACE)), EntityType.FACE);
        if (!isQueryEmpty(context, qIntersection([defFaces, masterFaceQ])))
        {
            return solid;
        }
    }
    return undefined;
}

/**
 * Extrudes one sketch curve (arc or line between the same two endpoints) into a sheet metal
 * model.
 */
function buildWallFixture(context is Context, id is Id, arcProfile is boolean)
{
    var sketch = newSketch(context, id + "profile", {
            "sketchPlane" : qCreatedBy(makeId("Top"), EntityType.FACE)
        });
    if (arcProfile)
    {
        skArc(sketch, "arc1", {
                    "start" : vector(PROBE_ARC_RADIUS, 0 * millimeter),
                    "mid" : vector(PROBE_ARC_RADIUS, PROBE_ARC_RADIUS) / sqrt(2),
                    "end" : vector(0 * millimeter, PROBE_ARC_RADIUS)
                });
    }
    else
    {
        skLineSegment(sketch, "line1", {
                    "start" : vector(-PROBE_ARC_RADIUS, -PROBE_ARC_RADIUS),
                    "end" : vector(-PROBE_ARC_RADIUS, 0 * millimeter)
                });
    }
    skSolve(sketch);

    sheetMetalStart(context, id + "start", {
                "process" : SMProcessType.EXTRUDE,
                "sketchCurves" : qCreatedBy(id + "profile", EntityType.EDGE),
                "endBound" : SMExtrudeBoundingType.BLIND,
                "depth" : PROBE_DEPTH,
                "thickness" : PROBE_THICKNESS,
                "radius" : PROBE_BEND_RADIUS
            });
}

/**
 * Shared probe pipeline: find the single master wall of the requested geometry among the
 * studio's sheet metal models, weld a tilted planar patch onto one straight boundary edge,
 * mark the shared edge SMJointType.BEND, rebuild, and report. A synthesized bend adds
 * exactly 2 cylindrical faces (inner and outer) to the studio's solids, so the verdict gates
 * on that delta — immune to whatever other fixtures share the Part Studio.
 */
function edgeBendProbeCore(context is Context, id is Id, verdictName is string, wallGeometry is GeometryType)
{
    println("[jigjog] " ~ verdictName ~ " probe");

    const allMasterFacesQ = qEntityFilter(qUnion(getSMDefinitionEntities(context, qOwnedByBody(qAllModifiableSolidBodies(), EntityType.FACE), EntityType.FACE)), EntityType.FACE);
    const masterWallFaces = evaluateQuery(context, qGeometry(allMasterFacesQ, wallGeometry));
    println("[jigjog] master wall faces of requested geometry: " ~ size(masterWallFaces));
    if (size(masterWallFaces) != 1)
    {
        println("VERDICT " ~ verdictName ~ ": FAIL (expected exactly one candidate master wall)");
        return;
    }
    const masterWallFace = masterWallFaces[0];
    const masterBodyQ = qOwnerBody(masterWallFace);
    const modParams = getModelParameters(context, masterBodyQ);

    // Snapshot before any master-surface edit: attribute diff baseline, the body-wide face
    // tracking that updateSheetMetalGeometry needs as associatedChanges, and a
    // tracking-robust body query — a plain qOwnerBody anchor can resolve empty after the
    // union restructures the body (SHEET_METAL_GOTCHAS section 5).
    const initialData = getInitialEntitiesAndAttributes(context, masterBodyQ);
    const associatedChanges = startTracking(context, qOwnedByBody(masterBodyQ, EntityType.FACE));
    const masterBodyRobustQ = qUnion([masterBodyQ, startTracking(context, masterBodyQ)]);

    // One straight boundary edge of the wall carries the patch. On the rolled wall these
    // are exactly the two rulings; on the flat wall any straight boundary edge serves.
    const straightEdges = evaluateQuery(context, qGeometry(qAdjacent(masterWallFace, AdjacencyType.EDGE, EntityType.EDGE), GeometryType.LINE));
    println("[jigjog] straight boundary edges: " ~ size(straightEdges));
    if (size(straightEdges) == 0)
    {
        println("VERDICT " ~ verdictName ~ ": FAIL (no straight boundary edge on the wall)");
        return;
    }
    const probeEdge = straightEdges[0];

    // The wall's own normal at the probe edge, oriented to the face's normal field (a rolled
    // master face's normal may point toward or away from the axis; the patch must agree with
    // the face, not with a geometric convention).
    const edgeTangent = evEdgeTangentLine(context, { "edge" : probeEdge, "parameter" : 0.5 });
    const faceMid = evFaceTangentPlane(context, { "face" : masterWallFace, "parameter" : vector(0.5, 0.5) });
    var wallNormalAtEdge;
    if (wallGeometry == GeometryType.CYLINDER)
    {
        const cylDef = evSurfaceDefinition(context, { "face" : masterWallFace });
        const axisLine = line(cylDef.coordSystem.origin, cylDef.coordSystem.zAxis);
        wallNormalAtEdge = normalize(edgeTangent.origin - project(axisLine, edgeTangent.origin));
        const radialAtMid = normalize(faceMid.origin - project(axisLine, faceMid.origin));
        if (dot(faceMid.normal, radialAtMid) < 0)
        {
            wallNormalAtEdge = -wallNormalAtEdge;
        }
    }
    else
    {
        wallNormalAtEdge = evPlane(context, { "face" : masterWallFace }).normal;
    }

    // Patch direction: the surface tangent perpendicular to the edge, pointed off the wall,
    // tilted PROBE_PATCH_TILT about the edge so the joint has a non-zero dihedral. The patch
    // normal is the wall normal carried through the same tilt, keeping the welded shell's
    // orientation consistent across the shared edge.
    var alongSurface = normalize(cross(wallNormalAtEdge, edgeTangent.direction));
    if (dot(faceMid.origin - edgeTangent.origin, alongSurface) > 0)
    {
        alongSurface = -alongSurface;
    }
    const tilt = rotationAround(line(edgeTangent.origin, edgeTangent.direction), PROBE_PATCH_TILT);
    const patchDir = tilt.linear * alongSurface;

    opExtrude(context, id + "patch", {
                "entities" : probeEdge,
                "direction" : patchDir,
                "endBound" : BoundingType.BLIND,
                "endDepth" : PROBE_PATCH_WIDTH
            });

    const expectedPatchNormal = tilt.linear * wallNormalAtEdge;
    const actualPatchNormal = evFaceTangentPlane(context, {
                    "face" : qCreatedBy(id + "patch", EntityType.FACE),
                    "parameter" : vector(0.5, 0.5)
                }).normal;
    const patchFlipped = dot(actualPatchNormal, expectedPatchNormal) < 0;
    if (patchFlipped)
    {
        opFlipOrientation(context, id + "orientPatch", {
                    "entities" : qCreatedBy(id + "patch", EntityType.BODY)
                });
    }
    println("[jigjog] patch normal flipped to match wall: " ~ patchFlipped);

    const baselineCylFaces = size(evaluateQuery(context, qGeometry(qOwnedByBody(qAllModifiableSolidBodies(), EntityType.FACE), GeometryType.CYLINDER)));

    // Wall attributes go on before the merge, mirroring flange's order.
    setAttribute(context, {
                "entities" : qCreatedBy(id + "patch", EntityType.FACE),
                "attribute" : makeSMWallAttribute(toAttributeId(id + "patchWall"))
            });

    const patchFaceTrack = startTracking(context, qCreatedBy(id + "patch", EntityType.FACE));
    const sharedEdgeTrack = startTracking(context, probeEdge);
    const bendEdgeRobustQ = qUnion([probeEdge, startTracking(context, probeEdge)]);

    // The std way to weld new wall surfaces into a master body (sheetMetalUtils.fs
    // mergeSheetMetal, the same call flange makes): allowSheets union with sanity checks,
    // then bend attributes on the tracked edges, then joint attributes for bare new edges.
    var attributeIdCounter = new box(0);
    var mergeError = undefined;
    try
    {
        mergeSheetMetal(context, id + "merge", {
                    "topLevelId" : id,
                    "surfacesToAdd" : qCreatedBy(id + "patch", EntityType.BODY),
                    "originalSurfaces" : masterBodyRobustQ,
                    "trackingBendEdges" : [bendEdgeRobustQ],
                    "bendRadius" : modParams.defaultBendRadius,
                    "attributeIdCounter" : attributeIdCounter,
                    "error" : ErrorStringEnum.SHEET_METAL_FLANGE_FAIL,
                    "errorParameters" : []
                });
    }
    catch (error)
    {
        mergeError = error;
    }
    if (mergeError != undefined)
    {
        println("VERDICT " ~ verdictName ~ ": FAIL (mergeSheetMetal threw: " ~ toString(mergeError) ~ ")");
        throw mergeError;
    }

    const patchFaceQ = qEntityFilter(patchFaceTrack, EntityType.FACE);
    const sharedEdgeQ = qEntityFilter(sharedEdgeTrack, EntityType.EDGE);
    const jointBefore = try silent(getJointAttribute(context, sharedEdgeQ));
    var mergedBendAngle = -1 * degree;
    if (jointBefore != undefined && jointBefore.angle != undefined)
    {
        mergedBendAngle = jointBefore.angle.value;
    }
    println("[jigjog] after merge: patch faces " ~ size(evaluateQuery(context, patchFaceQ))
            ~ ", shared edges " ~ size(evaluateQuery(context, sharedEdgeQ))
            ~ ", bend attribute angle " ~ roundToPrecision(mergedBendAngle / degree, 2) ~ " deg");

    // The live body comes from FACE tracking: body-level anchors (masterBodyQ and even its
    // tracked twin) resolve empty after the union restructures the body, which makes every
    // initial association attribute look deleted (SHEET_METAL_GOTCHAS section 5).
    const liveMasterBodyQ = qOwnerBody(associatedChanges);
    const toUpdate = assignSMAttributesToNewOrSplitEntities(context, liveMasterBodyQ, initialData, id);
    println("[jigjog] update input: modified entities " ~ size(evaluateQuery(context, toUpdate.modifiedEntities))
            ~ ", deleted attributes " ~ size(toUpdate.deletedAttributes)
            ~ ", live master faces " ~ size(evaluateQuery(context, qEntityFilter(qOwnedByBody(qOwnerBody(associatedChanges), EntityType.FACE), EntityType.FACE))));
    var updateError = undefined;
    try
    {
        // Base feature id on purpose: the sheet metal system keys context management to the
        // base id (SHEET_METAL_GOTCHAS section 3), and every std caller passes it.
        updateSheetMetalGeometry(context, id, {
                    "entities" : qUnion([toUpdate.modifiedEntities, patchFaceQ, sharedEdgeQ, associatedChanges]),
                    "deletedAttributes" : toUpdate.deletedAttributes,
                    "associatedChanges" : associatedChanges
                });
    }
    catch (error)
    {
        updateError = error;
    }
    if (updateError != undefined)
    {
        println("VERDICT " ~ verdictName ~ ": FAIL (updateSheetMetalGeometry threw: " ~ toString(updateError) ~ ")");
        // Rethrown so the kernel's own error text lands on the feature and stays readable
        // through feature-error-text.mjs.
        throw updateError;
    }

    // The rebuilt solid gains the bend's inner and outer cylinders on top of whatever
    // cylindrical faces the studio held before the weld.
    const solidCylFaces = size(evaluateQuery(context, qGeometry(qOwnedByBody(qAllModifiableSolidBodies(), EntityType.FACE), GeometryType.CYLINDER)));
    const cylFaceGain = solidCylFaces - baselineCylFaces;
    const jointAfter = try silent(getJointAttribute(context, sharedEdgeQ));
    var jointSurvived = false;
    if (jointAfter != undefined && jointAfter.jointType != undefined && jointAfter.jointType.value == SMJointType.BEND)
    {
        jointSurvived = true;
    }
    println("[jigjog] cylindrical face gain from rebuild: " ~ cylFaceGain);
    println("[jigjog] BEND joint attribute survived: " ~ jointSurvived);

    if (cylFaceGain >= 2 && jointSurvived)
    {
        println("VERDICT " ~ verdictName ~ ": PASS (bend cylinder present, joint attribute intact)");
    }
    else
    {
        println("VERDICT " ~ verdictName ~ ": FAIL (cylindrical face gain " ~ cylFaceGain ~ ", joint survived " ~ jointSurvived ~ ")");
    }
}
