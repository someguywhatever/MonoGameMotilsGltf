using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.Runtime;

namespace MonoGame.Motils.Gltf.Tests
{
    // Selection, richer pick details and hierarchy query tests. CPU only: no GraphicsDevice.
    internal static class SelectionTests
    {
        private const string RigFixture = "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb";

        public static void RunAll(string root)
        {
            Console.WriteLine();
            Console.WriteLine("Selection and pick detail tests (CPU only, no GPU):");

            Harness.Run("Select_PickDetails_MeshNodeMaterialBones", () => PickDetails(root));
            Harness.Run("Select_StateAndActiveTarget", StateAndActive);
            Harness.Run("Select_PickIdentityAndTriangle", PickIdentityAndTriangle);
            Harness.Run("Pick_PickAllAndHitFilter", PickAllAndHitFilter);
            Harness.Run("Pick_HitCycle", HitCycle);
            Harness.Run("Select_VertexEdgeFaceTargets", VertexEdgeFaceTargets);
            Harness.Run("Select_ValidationAndPrune", ValidationAndPrune);
            Harness.Run("Select_RegionMarquee", RegionMarquee);
            Harness.Run("Select_LassoMarquee", LassoMarquee);
            Harness.Run("Select_BrushMarquee", BrushMarquee);
            Harness.Run("Select_GroupedElements", GroupedElements);
            Harness.Run("Select_Locks", Locks);
            Harness.Run("Select_GrowAndShrink", GrowAndShrink);
            Harness.Run("Select_HierarchyTargets", HierarchyTargets);
            Harness.Run("Select_BoxAndWhere", BoxAndWhere);
            Harness.Run("Select_Bounds", SelectionBounds);
            Harness.Run("Select_RemapAcrossReload", () => RemapAcrossReload(root));
            Harness.Run("Select_MultiHighlight", MultiHighlight);
            Harness.Run("Document_HierarchyQueries", () => HierarchyQueries(root));
        }

        private static string RigPath(string root) => Path.Combine(root, RigFixture);

        private static void PickDetails(string root)
        {
            GltfDocument doc = GltfDocument.Load(RigPath(root));
            var loader = new GLTFLoader(null);
            RuntimeModel model = loader.LoadCpu(doc);
            var actor = new GltfActor(model);

            GltfPickHit hit = GltfPicker.Pick(actor,
                new Ray(new Vector3(0.25f, 0.4f, 5f), new Vector3(0f, 0f, -1f)));
            Assert.NotNull(hit, "rest skinned panel is hit");
            RuntimeMesh mesh = model.Meshes[0];

            Assert.Equal("RigPanel", hit.MeshName, "hit reports the mesh name");
            Assert.Equal(mesh.MeshNode.Name, hit.NodeName, "hit reports the node name");
            Assert.Equal(mesh.MeshNode.Index, hit.NodeIndex, "hit reports the node index");
            Assert.Equal(mesh.MaterialName, hit.MaterialName, "hit reports the material name");
            Assert.Equal(mesh.MaterialIndex, hit.MaterialIndex, "hit reports the material index");
            Assert.Equal(mesh.TechniqueName, hit.TechniqueName, "hit reports the technique");
            Assert.True(hit.IsSkinned, "hit reports the skinned path");
            Assert.Equal(2, hit.BoneCount, "hit reports both bones");
            Assert.Equal("JointRoot", hit.Bones[0].Name, "first bone name");
            Assert.Equal("TipJoint", hit.Bones[1].Name, "second bone name");
            Assert.True(hit.DocumentNodeId > 0, "hit has a document node id");
            Assert.True(hit.DocumentMeshId > 0, "hit has a document mesh id");
            Assert.True(hit.DocumentPrimitiveId > 0, "hit has a document primitive id");
            Assert.True(hit.DocumentNodeEditId > 0, "hit has a persistent node edit id");
            Assert.True(hit.DocumentMeshEditId > 0, "hit has a persistent mesh edit id");
            Assert.True(hit.DocumentPrimitiveEditId > 0, "hit has a persistent primitive edit id");

            Assert.True(hit.HasTriangle, "exact hit names a triangle");
            Assert.True(hit.TriangleIndex >= 0, "triangle index is valid");
            int at = hit.TriangleIndex * 3;
            Assert.Equal(mesh.Indices[at], hit.VertexIndexA, "triangle vertex A");
            Assert.Equal(mesh.Indices[at + 1], hit.VertexIndexB, "triangle vertex B");
            Assert.Equal(mesh.Indices[at + 2], hit.VertexIndexC, "triangle vertex C");
            Assert.Close(1f, hit.Barycentric.X + hit.Barycentric.Y + hit.Barycentric.Z, 1e-3f,
                "barycentric weights sum to one");
            Assert.True(hit.Barycentric.X >= -1e-3f && hit.Barycentric.Y >= -1e-3f &&
                        hit.Barycentric.Z >= -1e-3f, "barycentric weights are non-negative");

            Vector2 expectedUv = mesh.Vertices[hit.VertexIndexA].TextureCoordinate * hit.Barycentric.X +
                                 mesh.Vertices[hit.VertexIndexB].TextureCoordinate * hit.Barycentric.Y +
                                 mesh.Vertices[hit.VertexIndexC].TextureCoordinate * hit.Barycentric.Z;
            Assert.Close(expectedUv.X, hit.Uv.X, 1e-4f, "interpolated hit UV X");
            Assert.Close(expectedUv.Y, hit.Uv.Y, 1e-4f, "interpolated hit UV Y");

            GltfPickHit bounds = GltfPicker.Pick(actor,
                new Ray(new Vector3(0.25f, 0.4f, 5f), new Vector3(0f, 0f, -1f)),
                new GltfPickOptions { TestTriangles = false });
            Assert.NotNull(bounds, "bounds-only pick still hits");
            Assert.True(!bounds.HasTriangle, "bounds hit has no triangle details");
            Assert.Equal(-1, bounds.VertexIndexA, "bounds hit has no vertex A");
            Assert.True(bounds.Barycentric == Vector3.Zero, "bounds hit barycentric is zero");
            Assert.Equal(2, bounds.BoneCount, "bounds hit still reports bones");
        }

        private static (RuntimeModel Model, RuntimeMesh Mesh, RuntimeNode Node) MakeQuad()
        {
            var model = new RuntimeModel("select-quad");
            var node = new RuntimeNode { Name = "quad" };
            node.UpdateLocalTransform();
            model.AddNode(node);

            var mesh = new RuntimeMesh
            {
                Name = "quad",
                MeshNode = node,
                TechniqueName = "ColorBaseNormEmissive",
                MaterialName = "quad-material",
                MaterialIndex = 0
            };
            mesh.Vertices = new[]
            {
                Vertex(-1f, -1f, 0f),
                Vertex(1f, -1f, 0f),
                Vertex(1f, 1f, 0f),
                Vertex(-1f, 1f, 0f)
            };
            mesh.Indices = new[] { 0, 1, 2, 0, 2, 3 };

            model.AddMesh(mesh);
            model.UpdateWorldTransforms();
            return (model, mesh, node);
        }

        private static VertexPositionColorNormalTextureTangentWeights Vertex(float x, float y, float z)
        {
            return new VertexPositionColorNormalTextureTangentWeights
            {
                Position = new Vector3(x, y, z),
                Normal = Vector3.UnitZ
            };
        }

        private static Ray DownRay(float x, float y, float z = 3f) =>
            new Ray(new Vector3(x, y, z), new Vector3(0f, 0f, -1f));

        private static (RuntimeModel Model, RuntimeMesh Mesh) MakeGrid()
        {
            var model = new RuntimeModel("select-grid");
            var node = new RuntimeNode { Name = "grid" };
            node.UpdateLocalTransform();
            model.AddNode(node);

            var mesh = new RuntimeMesh
            {
                Name = "grid",
                MeshNode = node,
                TechniqueName = "ColorBaseNormEmissive",
                MaterialName = "grid-material",
                MaterialIndex = 0
            };
            var vertices = new List<VertexPositionColorNormalTextureTangentWeights>();
            for (int y = 0; y < 3; y++)
                for (int x = 0; x < 3; x++)
                    vertices.Add(Vertex(x, y, 0f));
            var indices = new List<int>();
            for (int y = 0; y < 2; y++)
            {
                for (int x = 0; x < 2; x++)
                {
                    int v = y * 3 + x;
                    indices.AddRange(new[] { v, v + 1, v + 4, v, v + 4, v + 3 });
                }
            }
            mesh.Vertices = vertices.ToArray();
            mesh.Indices = indices.ToArray();
            model.AddMesh(mesh);
            model.UpdateWorldTransforms();
            return (model, mesh);
        }

        private static void StateAndActive()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actor = new GltfActor(model);
            GltfPickHit hit = GltfPicker.Pick(actor, DownRay(0.5f, 0.25f));
            Assert.NotNull(hit, "quad is hit");

            GltfSelectionTarget actorTarget = GltfSelectionTarget.FromActor(actor);
            GltfSelectionTarget nodeTarget = GltfSelectionTarget.FromNode(actor, node);
            GltfSelectionTarget meshTarget = GltfSelectionTarget.FromMesh(actor, mesh);
            var selection = new GltfSelection();

            Assert.True(!selection.HasSelection && selection.Count == 0 && selection.Active == null,
                "new selection is empty with no active target");
            Assert.True(!selection.IsSelected(hit), "new selection does not select the hit");

            selection.Select(actorTarget);
            Assert.Equal(1, selection.Count, "single select holds one target");
            Assert.True(ReferenceEquals(actorTarget, selection.Active), "single select sets active");
            Assert.True(selection.IsSelected(hit), "actor target matches a hit on the actor");

            Assert.True(selection.Add(nodeTarget), "add node target");
            Assert.True(!selection.Add(nodeTarget), "duplicate add is rejected");
            Assert.Equal(2, selection.Count, "node target was added");
            Assert.True(ReferenceEquals(actorTarget, selection.Active), "active stays on the actor");

            selection.SetActive(meshTarget);
            Assert.Equal(3, selection.Count, "set active adds an unselected target");
            Assert.True(ReferenceEquals(meshTarget, selection.Active), "active is the mesh target");
            Assert.True(selection.IsSelected(hit), "mesh target matches its mesh hit");

            Assert.True(selection.Remove(nodeTarget), "remove node target");
            Assert.True(ReferenceEquals(meshTarget, selection.Active), "active stays when another target is removed");
            Assert.True(selection.Remove(meshTarget), "remove the active mesh target");
            Assert.True(ReferenceEquals(actorTarget, selection.Active), "last remaining target becomes active");

            Assert.True(selection.Toggle(nodeTarget), "toggle adds an absent target");
            Assert.True(selection.Contains(nodeTarget), "toggled target is selected");
            Assert.True(!selection.Toggle(nodeTarget), "second toggle removes the target");
            Assert.True(!selection.Contains(nodeTarget), "toggled target is removed");

            selection.Clear();
            Assert.True(selection.Count == 0 && selection.Active == null, "clear drops targets and active");

            int selected = selection.Invert(new[] { actorTarget, nodeTarget });
            Assert.Equal(2, selected, "invert adds every absent candidate");
            Assert.True(selection.Contains(actorTarget) && selection.Contains(nodeTarget), "both candidates selected");
            selected = selection.Invert(new[] { actorTarget, nodeTarget });
            Assert.Equal(0, selected, "second invert removes every selected candidate");
            Assert.True(selection.Active == null, "empty selection has no active target");
        }

        private static void PickIdentityAndTriangle()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actor = new GltfActor(model);
            GltfPickHit hitTriangle0 = GltfPicker.Pick(actor, DownRay(0.5f, 0.25f));
            GltfPickHit hitTriangle1 = GltfPicker.Pick(actor, DownRay(-0.5f, 0.25f));
            Assert.NotNull(hitTriangle0, "triangle 0 hit");
            Assert.NotNull(hitTriangle1, "triangle 1 hit");
            Assert.Equal(0, hitTriangle0.TriangleIndex, "first hit is triangle 0");
            Assert.Equal(1, hitTriangle1.TriangleIndex, "second hit is triangle 1");

            var selection = new GltfSelection();
            selection.Select(GltfSelectionTarget.FromHit(hitTriangle0));
            Assert.True(selection.IsSelected(hitTriangle0), "mesh target selects the hit mesh");
            Assert.True(selection.IsSelected(hitTriangle1), "whole-mesh target selects another triangle on the same copy");

            selection.Select(GltfSelectionTarget.FromHit(hitTriangle0, triangle: true));
            Assert.True(selection.Active.HasTriangle, "triangle target keeps the triangle");
            Assert.True(selection.IsSelected(hitTriangle0), "triangle target matches its own triangle");
            Assert.True(!selection.IsSelected(hitTriangle1), "triangle target does not match another triangle");

            selection.Select(GltfSelectionTarget.FromMesh(actor, mesh, instanceIndex: 0));
            Assert.True(selection.IsSelected(hitTriangle0), "mesh copy 0 matches a hit on copy 0");
            mesh.InstanceCount = 2;
            mesh.InstanceSpacing = new Vector3(4f, 0f, 0f);
            GltfPickHit copy1 = GltfPicker.Pick(actor, DownRay(4.5f, 0.25f));
            Assert.NotNull(copy1, "second copy hit");
            Assert.True(!selection.IsSelected(copy1), "mesh copy 0 does not match copy 1");

            selection.Select(GltfSelectionTarget.FromNode(actor, node));
            Assert.True(selection.IsSelected(copy1), "node target matches every copy on that node");

            selection.Select(GltfSelectionTarget.FromActor(actor));
            Assert.True(selection.IsSelected(copy1), "actor target matches every mesh hit on the actor");

            selection.Select(GltfSelectionTarget.FromHitActor(hitTriangle0));
            Assert.True(selection.IsSelected(copy1), "hit-actor target selects the actor");

            selection.Select(GltfSelectionTarget.FromModel(model));
            GltfPickHit modelHit = GltfPicker.Pick(model, DownRay(0.5f, 0.25f));
            Assert.True(selection.IsSelected(modelHit), "model target matches a direct model pick");
            Assert.True(!selection.IsSelected(hitTriangle0), "model target does not match an actor hit");

            GltfPickHit bounds = GltfPicker.Pick(actor, DownRay(0.5f, 0.25f),
                new GltfPickOptions { TestTriangles = false });
            GltfSelectionTarget boundsTarget = GltfSelectionTarget.FromHit(bounds, triangle: true);
            Assert.True(!boundsTarget.HasTriangle, "bounds hit cannot form a triangle target");
        }

        private static void PickAllAndHitFilter()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var near = new GltfActor(model).Position(0f, 0f, 1f);
            var far = new GltfActor(model).Position(0f, 0f, -1f);
            Ray ray = DownRay(0.5f, 0.25f, 5f);
            var actors = new List<GltfActor> { near, far };

            List<GltfPickHit> all = GltfPicker.PickAll(actors, ray);
            Assert.Equal(2, all.Count, "all hits from two overlapping actors");
            Assert.True(ReferenceEquals(near, all[0].Actor), "nearest actor is first");
            Assert.True(ReferenceEquals(far, all[1].Actor), "far actor is second");
            Assert.Close(4f, all[0].Distance, 1e-3f, "near hit distance");
            Assert.Close(6f, all[1].Distance, 1e-3f, "far hit distance");
            Assert.Equal(0, all[0].TriangleIndex, "near hit triangle index");
            Assert.True(all[0].BoneCount == 0 && all[0].MeshName == "quad", "hit carries full details");

            all = GltfPicker.PickAll(new List<GltfActor> { far, near }, ray);
            Assert.True(ReferenceEquals(near, all[0].Actor), "PickAll sorts by distance regardless of actor order");

            var filterOptions = new GltfPickOptions { HitFilter = h => ReferenceEquals(h.Actor, far) };
            GltfPickHit filtered = GltfPicker.Pick(actors, ray, filterOptions);
            Assert.NotNull(filtered, "hit filter skips the nearer actor");
            Assert.True(ReferenceEquals(far, filtered.Actor), "hit filter returns the allowed actor");
            Assert.Close(6f, filtered.Distance, 1e-3f, "filtered hit distance is the far actor");

            var rejectAll = new GltfPickOptions { HitFilter = _ => false };
            Assert.True(GltfPicker.Pick(actors, ray, rejectAll) == null,
                "hit filter that rejects every candidate returns null");
            Assert.Equal(0, GltfPicker.PickAll(actors, ray, rejectAll).Count,
                "filtered PickAll returns an empty list");

            all = GltfPicker.PickAll(actors, ray, filterOptions);
            Assert.Equal(1, all.Count, "PickAll applies the hit filter");
            Assert.True(ReferenceEquals(far, all[0].Actor), "filtered PickAll returns only the far actor");

            var wrongTriangle = new GltfPickOptions { HitFilter = h => h.TriangleIndex == 1 };
            Assert.True(GltfPicker.Pick(actors, ray, wrongTriangle) == null,
                "hit filter can reject a triangle and find no other triangle on that ray");

            List<GltfPickHit> bounds = GltfPicker.PickAll(actors, ray,
                new GltfPickOptions { TestTriangles = false });
            Assert.Equal(2, bounds.Count, "bounds-only PickAll returns one box hit per actor");
            Assert.True(bounds.All(h => h.IsBoundsHit), "bounds hits have no triangle");

            Assert.Equal(1, GltfPicker.PickAll(near, ray).Count, "single actor PickAll returns its hit");
            Assert.Equal(1, GltfPicker.PickAll(model, ray).Count, "model PickAll returns its hit");
            Assert.Equal(0, GltfPicker.PickAll(actors, new Ray(Vector3.Zero, Vector3.Zero)).Count,
                "zero ray returns an empty list");
        }

        private static void HitCycle()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var near = new GltfActor(model).Position(0f, 0f, 1f);
            var far = new GltfActor(model).Position(0f, 0f, -1f);
            Ray ray = DownRay(0.5f, 0.25f, 5f);
            var hits = GltfPicker.PickAll(new List<GltfActor> { near, far }, ray);
            Assert.Equal(2, hits.Count, "two overlapping hits");

            var cycle = new GltfPickCycle(hits);
            Assert.True(cycle.Count == 2 && cycle.Index == -1 && cycle.Current == null,
                "new cycle has hits but no current hit");

            GltfPickHit first = cycle.Next();
            Assert.True(ReferenceEquals(first, hits[0]) && ReferenceEquals(near, first.Actor),
                "first next returns the nearest hit");
            Assert.Equal(0, cycle.Index, "first next sets index 0");
            GltfPickHit second = cycle.Next();
            Assert.True(ReferenceEquals(second, hits[1]) && ReferenceEquals(far, second.Actor),
                "second next returns the far hit");
            Assert.Equal(1, cycle.Index, "second next sets index 1");
            Assert.True(ReferenceEquals(first, cycle.Next()) && cycle.Index == 0,
                "next wraps around to the first hit");
            Assert.True(ReferenceEquals(second, cycle.Previous()) && cycle.Index == 1,
                "previous wraps back to the last hit");
            Assert.True(ReferenceEquals(second, cycle.Current), "current matches the last move");

            var back = new GltfPickCycle();
            Assert.True(back.Count == 0 && back.Next() == null && back.Previous() == null,
                "empty cycle returns null");
            back.Reset(hits);
            Assert.True(ReferenceEquals(second, back.Previous()) && back.Index == 1,
                "first previous returns the last hit");
            back.Reset(hits);
            Assert.True(back.Count == 2 && back.Index == -1 && back.Current == null,
                "reset clears the current hit");

            hits.Clear();
            Assert.Equal(2, cycle.Count, "cycle keeps its own copy of the hits");
            cycle.Reset(new GltfPickHit[] { null, hits.Count > 0 ? hits[0] : first });
            Assert.Equal(1, cycle.Count, "reset skips null hits");
            cycle.Clear();
            Assert.True(cycle.Count == 0 && cycle.Current == null && cycle.Next() == null,
                "clear drops the hits");

            bool threw = false;
            try { cycle.Reset(null); }
            catch (ArgumentNullException) { threw = true; }
            Assert.True(threw, "reset with null hits throws");
        }

        private static void VertexEdgeFaceTargets()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actor = new GltfActor(model).Position(2f, 0f, 0f);
            GltfPickHit hit0 = GltfPicker.Pick(actor, DownRay(2.5f, 0.25f));
            GltfPickHit hit1 = GltfPicker.Pick(actor, DownRay(1.5f, 0.25f));
            Assert.NotNull(hit0, "triangle 0 hit");
            Assert.NotNull(hit1, "triangle 1 hit");
            Assert.Equal(2, hit0.NearestVertexIndex, "nearest corner of hit 0 is vertex C");
            Assert.Equal(hit0.VertexIndexC, hit0.NearestVertexIndex, "nearest corner matches the hit triangle");

            GltfPickHit bounds = GltfPicker.Pick(actor, DownRay(2.5f, 0.25f),
                new GltfPickOptions { TestTriangles = false });
            Assert.Equal(-1, bounds.NearestVertexIndex, "bounds hit has no nearest vertex");

            GltfSelectionTarget vertex = GltfSelectionTarget.FromHitVertex(hit0);
            Assert.True(vertex.HasVertex && vertex.VertexIndex == 2, "hit vertex target names corner C");
            Assert.True(vertex.HasTriangle && vertex.TriangleIndex == 0, "hit vertex target keeps its triangle");
            Assert.True(vertex.MatchesHit(hit0), "vertex target matches a hit on its triangle");

            GltfSelectionTarget vertexB = GltfSelectionTarget.FromVertex(actor, mesh, 1);
            Assert.True(vertexB.MatchesHit(hit0), "vertex 1 is on triangle 0");
            Assert.True(!vertexB.MatchesHit(hit1), "vertex 1 is not on triangle 1");
            Assert.True(!vertexB.MatchesHit(bounds), "vertex target does not match a bounds hit");

            GltfSelectionTarget edge = GltfSelectionTarget.FromHitEdge(hit0, 0);
            Assert.True(edge.HasEdge, "hit edge target has endpoints");
            Assert.Equal(0, edge.EdgeVertexA, "edge 0 starts at triangle vertex A");
            Assert.Equal(1, edge.EdgeVertexB, "edge 0 ends at triangle vertex B");
            Assert.True(edge.MatchesHit(hit0), "hit edge matches its triangle");
            Assert.True(!edge.MatchesHit(hit1), "hit edge does not match another triangle");

            GltfSelectionTarget edgeBC = GltfSelectionTarget.FromEdge(actor, mesh, 2, 1);
            Assert.Equal(1, edgeBC.EdgeVertexA, "edge endpoints are stored low to high");
            Assert.Equal(2, edgeBC.EdgeVertexB, "edge endpoints are stored low to high");
            Assert.True(edgeBC.MatchesHit(hit0), "edge (2,1) matches triangle 0");
            Assert.True(!edgeBC.MatchesHit(hit1), "edge (2,1) is not on triangle 1");
            Assert.True(GltfSelectionTarget.FromEdge(actor, mesh, 1, 2).SameTarget(edgeBC),
                "reversed edge endpoints are the same target");

            var selection = new GltfSelection();
            selection.Add(edgeBC);
            Assert.True(!selection.Add(GltfSelectionTarget.FromEdge(actor, mesh, 2, 1)),
                "reversed duplicate edge is rejected");

            bool threw = false;
            try { GltfSelectionTarget.FromHitVertex(bounds); }
            catch (ArgumentException) { threw = true; }
            Assert.True(threw, "bounds hit cannot form a vertex target");
            threw = false;
            try { GltfSelectionTarget.FromHitEdge(bounds, 0); }
            catch (ArgumentException) { threw = true; }
            Assert.True(threw, "bounds hit cannot form an edge target");
            threw = false;
            try { GltfSelectionTarget.FromHitEdge(hit0, 3); }
            catch (ArgumentOutOfRangeException) { threw = true; }
            Assert.True(threw, "hit edge index is limited to 0..2");
            threw = false;
            try { GltfSelectionTarget.FromVertex(actor, mesh, 4); }
            catch (ArgumentOutOfRangeException) { threw = true; }
            Assert.True(threw, "vertex index must be inside the mesh");
            threw = false;
            try { GltfSelectionTarget.FromEdge(actor, mesh, 1, 1); }
            catch (ArgumentException) { threw = true; }
            Assert.True(threw, "edge endpoints must be different");

            GltfInspectionOptions options = new GltfInspectionOptions();
            List<GltfDebugLine> vertexLines = GltfInspection.BuildSelection(vertex, options);
            Assert.Equal(3, vertexLines.Count, "vertex target draws a three-line cross");
            Vector3 expectedCenter = new Vector3(3f, 1f, 0f);
            Assert.True(vertexLines.All(line =>
                    Vector3.Distance((line.A + line.B) * 0.5f, expectedCenter) < 1e-4f),
                "vertex cross is centered on the selected vertex");

            List<GltfDebugLine> edgeLines = GltfInspection.BuildSelection(edge, options);
            Assert.Equal(1, edgeLines.Count, "edge target draws one line");
            GltfDebugLine line = edgeLines[0];
            bool endsMatch = (Vector3.Distance(line.A, new Vector3(1f, -1f, 0f)) < 1e-4f &&
                              Vector3.Distance(line.B, new Vector3(3f, -1f, 0f)) < 1e-4f) ||
                             (Vector3.Distance(line.B, new Vector3(1f, -1f, 0f)) < 1e-4f &&
                              Vector3.Distance(line.A, new Vector3(3f, -1f, 0f)) < 1e-4f);
            Assert.True(endsMatch, "edge line joins the two selected vertices in world space");

            GltfSelectionTarget face = GltfSelectionTarget.FromHit(hit0, triangle: true);
            Assert.True(GltfInspection.BuildSelection(face, options).Count == 3,
                "face target keeps drawing the triangle outline");

            (RuntimeModel newModel, RuntimeMesh newMesh, RuntimeNode newNode) = MakeQuad();
            var newActor = new GltfActor(newModel).Position(2f, 2f, 0f);
            var remapSelection = new GltfSelection();
            remapSelection.Select(vertex);
            remapSelection.Add(edge);
            int remapped = remapSelection.Remap(actor, newActor);
            Assert.Equal(2, remapped, "element targets remap to a reloaded actor");
            Assert.Equal(2, remapSelection.Count, "both element targets survive remap");
            Assert.True(remapSelection.Active != null && remapSelection.Active.HasVertex &&
                        remapSelection.Active.VertexIndex == 2, "vertex index is kept across remap");
            Assert.True(ReferenceEquals(newActor, remapSelection.Active.Actor), "remapped target points at the new actor");
            Assert.True(ReferenceEquals(newMesh, remapSelection.Active.Mesh), "remapped target points at the new mesh");
            Assert.True(remapSelection.Targets.Any(t => t.HasEdge && t.EdgeVertexA == 0 && t.EdgeVertexB == 1),
                "edge endpoints are kept across remap");
        }

        private static void ValidationAndPrune()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actor = new GltfActor(model);
            mesh.InstanceCount = 2;
            GltfPickHit hit = GltfPicker.Pick(actor, DownRay(0.5f, 0.25f));
            Assert.NotNull(hit, "quad copy 0 is hit");

            GltfSelectionTarget actorTarget = GltfSelectionTarget.FromActor(actor);
            GltfSelectionTarget nodeTarget = GltfSelectionTarget.FromNode(actor, node);
            GltfSelectionTarget meshTarget = GltfSelectionTarget.FromMesh(actor, mesh, 0);
            GltfSelectionTarget vertex = GltfSelectionTarget.FromVertex(actor, mesh, 3, 0);
            GltfSelectionTarget edge = GltfSelectionTarget.FromEdge(actor, mesh, 0, 1, 0);
            GltfSelectionTarget face = GltfSelectionTarget.FromHit(hit, triangle: true);
            GltfSelectionTarget copy1 = GltfSelectionTarget.FromVertex(actor, mesh, 0, 1);

            Assert.True(actorTarget.IsValid, "actor target is valid");
            Assert.True(nodeTarget.IsValid, "node target is valid");
            Assert.True(meshTarget.IsValid, "mesh target is valid");
            Assert.True(vertex.IsValid, "vertex target is valid");
            Assert.True(edge.IsValid, "edge target is valid");
            Assert.True(face.IsValid, "triangle target is valid");
            Assert.True(copy1.IsValid, "copy 1 target is valid with two copies");

            mesh.InstanceCount = 1;
            Assert.True(!copy1.IsValid, "copy 1 target becomes invalid when the copy is gone");
            Assert.True(meshTarget.IsValid, "copy 0 target stays valid with one copy");

            GltfSelectionTarget unusedEdge = GltfSelectionTarget.FromEdge(actor, mesh, 1, 3, 0);
            Assert.True(!unusedEdge.IsValid, "an edge must exist in the mesh triangles");
            Assert.True(edge.IsValid, "edge (0,1) exists in triangle 0");

            mesh.Vertices = new[] { Vertex(-1f, -1f, 0f), Vertex(1f, -1f, 0f), Vertex(1f, 1f, 0f) };
            mesh.Indices = new[] { 0, 1, 2 };
            Assert.True(!vertex.IsValid, "vertex 3 is invalid after the mesh shrinks");
            Assert.True(vertex.HasVertex && vertex.VertexIndex == 3, "validation does not change the target fields");
            Assert.True(edge.IsValid, "edge (0,1) stays valid after the mesh shrinks");
            Assert.True(face.IsValid, "triangle 0 stays valid after the mesh shrinks");

            var selection = new GltfSelection();
            selection.Add(actorTarget);
            selection.Add(vertex);
            selection.Add(copy1);
            selection.SetActive(vertex);
            Assert.Equal(3, selection.Count, "selection holds three targets");
            int removed = selection.Prune();
            Assert.Equal(2, removed, "prune removes vertex 3 and gone copy 1");
            Assert.Equal(1, selection.Count, "one valid target remains");
            Assert.True(ReferenceEquals(actorTarget, selection.Active),
                "pruned active target moves to the last remaining target");
            Assert.True(selection.Prune() == 0, "second prune removes nothing");

            selection.Select(vertex);
            selection.Prune();
            Assert.True(selection.Count == 0 && selection.Active == null,
                "pruning the only invalid target clears the selection and active target");

            var oldSelection = new GltfSelection();
            oldSelection.Select(GltfSelectionTarget.FromVertex(actor, mesh, 0));
            GltfSelectionTarget oldVertex2 = GltfSelectionTarget.FromVertex(actor, mesh, 2);
            oldSelection.Add(oldVertex2);
            Assert.True(oldVertex2.IsValid, "old vertex 2 target is valid before the remap");

            (RuntimeModel newModel, RuntimeMesh newMesh, RuntimeNode newNode) = MakeQuad();
            newMesh.Vertices = new[] { Vertex(-1f, -1f, 0f), Vertex(1f, -1f, 0f) };
            newMesh.Indices = new[] { 0, 1, 0 };
            var newActor = new GltfActor(newModel);
            int remapped = oldSelection.Remap(actor, newActor);
            Assert.Equal(1, remapped, "remap drops an element whose vertex no longer exists");
            Assert.Equal(1, oldSelection.Count, "only the valid remapped target remains");
            Assert.True(oldSelection.Active != null && oldSelection.Active.VertexIndex == 0,
                "valid target is kept after remap");
            Assert.True(ReferenceEquals(newActor, oldSelection.Active.Actor),
                "remapped target points at the new actor");
        }

        private static void RegionMarquee()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actorA = new GltfActor(model);
            var actorB = new GltfActor(model).Position(3f, 0f, 0f);
            var actors = new[] { actorA, actorB };
            var viewport = new Viewport(0, 0, 200, 200);
            Matrix view = Matrix.CreateLookAt(new Vector3(0f, 0f, 5f), Vector3.Zero, Vector3.Up);
            Matrix projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver4, 1f, 0.1f, 100f);
            var full = new Rectangle(0, 0, 200, 200);

            List<GltfSelectionTarget> meshes = GltfPicker.PickRegion(actors, full, view, projection, viewport);
            Assert.Equal(2, meshes.Count, "full screen rectangle selects both actor meshes");
            Assert.True(meshes.All(t => t.HasMesh && t.InstanceIndex == 0 && t.IsValid),
                "mesh region targets are valid mesh copy targets");
            Assert.True(ReferenceEquals(actorA, meshes[0].Actor) && ReferenceEquals(actorB, meshes[1].Actor),
                "region results keep actor order");

            meshes = GltfPicker.PickRegion(actors, new Rectangle(40, 40, 120, 120),
                view, projection, viewport);
            Assert.Equal(1, meshes.Count, "rectangle around the left quad selects only it");
            Assert.True(ReferenceEquals(actorA, meshes[0].Actor), "selected mesh belongs to actor A");

            Assert.Equal(0, GltfPicker.PickRegion(actors, new Rectangle(160, 20, 20, 20),
                view, projection, viewport).Count, "rectangle away from both quads selects nothing");

            meshes = GltfPicker.PickRegion(actors, new Rectangle(160, 40, -120, 120),
                view, projection, viewport);
            Assert.Equal(1, meshes.Count, "rectangle with negative width is normalized");
            Assert.True(ReferenceEquals(actorA, meshes[0].Actor), "normalized rectangle selects actor A");

            meshes = GltfPicker.PickRegion(actors, full, view, projection, viewport,
                new GltfRegionOptions { ActorFilter = a => ReferenceEquals(a, actorB) });
            Assert.Equal(1, meshes.Count, "actor filter limits the region to actor B");
            Assert.True(ReferenceEquals(actorB, meshes[0].Actor), "filtered region returns actor B");

            var onlyA = new[] { actorA };
            mesh.MeshNode.IsVisible = false;
            Assert.Equal(0, GltfPicker.PickRegion(onlyA, full, view, projection, viewport).Count,
                "hidden mesh is skipped by default");
            Assert.Equal(1, GltfPicker.PickRegion(onlyA, full, view, projection, viewport,
                new GltfRegionOptions { IncludeHidden = true }).Count,
                "IncludeHidden selects a hidden mesh");
            mesh.MeshNode.IsVisible = true;

            Assert.Equal(0, GltfPicker.PickRegion(onlyA, new Rectangle(40, 40, 120, 120),
                view, projection, viewport, new GltfRegionOptions { TargetFilter = _ => false }).Count,
                "target filter can reject a region mesh");

            Assert.True(GltfCameraMath.TryWorldToScreen(new Vector3(-1f, 1f, 0f), view, projection,
                viewport, out Vector2 corner, out _), "quad corner projects to the screen");
            var cornerRect = new Rectangle((int)MathF.Floor(corner.X) - 2, (int)MathF.Floor(corner.Y) - 2, 5, 5);
            List<GltfSelectionTarget> vertices = GltfPicker.PickRegion(onlyA, cornerRect,
                view, projection, viewport, new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(1, vertices.Count, "corner rectangle selects one vertex");
            Assert.True(vertices[0].HasVertex && vertices[0].VertexIndex == 3 && vertices[0].InstanceIndex == 0,
                "region vertex target names vertex 3 on copy 0");
            Assert.True(vertices[0].IsValid && ReferenceEquals(actorA, vertices[0].Actor),
                "region vertex target is valid and belongs to actor A");

            List<GltfSelectionTarget> rightVertices = GltfPicker.PickRegion(onlyA,
                new Rectangle(100, 40, 100, 120), view, projection, viewport,
                new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(2, rightVertices.Count, "right rectangle selects the two right-side vertices");
            Assert.True(rightVertices.All(t => t.VertexIndex == 1 || t.VertexIndex == 2),
                "selected vertices are the right-side pair");

            List<GltfSelectionTarget> filteredVertices = GltfPicker.PickRegion(onlyA,
                new Rectangle(100, 40, 100, 120), view, projection, viewport,
                new GltfRegionOptions
                {
                    Mode = GltfRegionMode.Vertex,
                    TargetFilter = t => t.VertexIndex != 1
                });
            Assert.Equal(1, filteredVertices.Count, "target filter can reject one region vertex");
            Assert.Equal(2, filteredVertices[0].VertexIndex, "only vertex 2 remains after the filter");

            var selection = new GltfSelection();
            Assert.Equal(2, selection.AddRange(rightVertices), "region targets can be added as a batch");
            Assert.True(ReferenceEquals(rightVertices[0], selection.Active),
                "first batch target becomes active when none is active");
            Assert.Equal(0, selection.AddRange(rightVertices), "batch add skips duplicate targets");

            Assert.Equal(0, GltfPicker.PickRegion(actors, full, view, projection,
                new Viewport(0, 0, 0, 0)).Count, "empty viewport returns no region targets");
        }

        private static void LassoMarquee()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actorA = new GltfActor(model);
            var actorB = new GltfActor(model).Position(3f, 0f, 0f);
            var actors = new[] { actorA, actorB };
            var onlyA = new[] { actorA };
            var viewport = new Viewport(0, 0, 200, 200);
            Matrix view = Matrix.CreateLookAt(new Vector3(0f, 0f, 5f), Vector3.Zero, Vector3.Up);
            Matrix projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver4, 1f, 0.1f, 100f);
            Vector2[] full = FullScreenPolygon();

            List<GltfSelectionTarget> meshes = GltfPicker.PickLasso(actors, full, view, projection, viewport);
            Assert.Equal(2, meshes.Count, "full screen lasso selects both actor meshes");
            Assert.True(meshes.All(t => t.HasMesh && t.InstanceIndex == 0 && t.IsValid),
                "lasso mesh targets are valid mesh copy targets");
            Assert.True(ReferenceEquals(actorA, meshes[0].Actor) && ReferenceEquals(actorB, meshes[1].Actor),
                "lasso results keep actor order");

            Vector2[] left =
            {
                new Vector2(35f, 35f), new Vector2(160f, 35f),
                new Vector2(160f, 165f), new Vector2(35f, 165f)
            };
            meshes = GltfPicker.PickLasso(actors, left, view, projection, viewport);
            Assert.Equal(1, meshes.Count, "lasso around the left quad selects only it");
            Assert.True(ReferenceEquals(actorA, meshes[0].Actor), "selected lasso mesh belongs to actor A");

            Vector2[] away = { new Vector2(0f, 0f), new Vector2(25f, 0f), new Vector2(0f, 25f) };
            Assert.Equal(0, GltfPicker.PickLasso(actors, away, view, projection, viewport).Count,
                "lasso away from both quads selects nothing");
            Assert.Equal(0, GltfPicker.PickLasso(actors, new[] { new Vector2(0f, 0f), new Vector2(200f, 200f) },
                view, projection, viewport).Count, "lasso with fewer than three points selects nothing");
            Assert.Equal(0, GltfPicker.PickLasso(onlyA, full, view, projection, viewport,
                new GltfRegionOptions { TargetFilter = _ => false }).Count,
                "target filter can reject a lasso mesh");

            Vector2[] cornerLasso =
            {
                new Vector2(30f, 30f), new Vector2(100f, 30f), new Vector2(30f, 100f)
            };
            List<GltfSelectionTarget> vertices = GltfPicker.PickLasso(onlyA, cornerLasso,
                view, projection, viewport, new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(1, vertices.Count, "corner lasso selects one vertex");
            Assert.True(vertices[0].HasVertex && vertices[0].VertexIndex == 3 && vertices[0].InstanceIndex == 0,
                "corner lasso target names vertex 3 on copy 0");

            Assert.True(GltfCameraMath.TryWorldToScreen(new Vector3(-1f, 1f, 0f), view, projection,
                viewport, out Vector2 corner, out _), "quad corner projects to the screen");
            Vector2[] boundary =
            {
                new Vector2(corner.X - 20f, corner.Y),
                new Vector2(corner.X + 20f, corner.Y),
                new Vector2(corner.X, corner.Y - 20f)
            };
            List<GltfSelectionTarget> boundaryVertices = GltfPicker.PickLasso(onlyA, boundary,
                view, projection, viewport, new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(1, boundaryVertices.Count, "a vertex on the lasso edge counts as inside");
            Assert.Equal(3, boundaryVertices[0].VertexIndex, "boundary lasso selects the corner vertex");

            // A concave U-shaped lasso with a notch at the screen center. The small mesh
            // sits inside the notch, so its bounds overlap the convex hull but not the lasso.
            var smallModel = new RuntimeModel("select-small");
            var smallNode = new RuntimeNode { Name = "small" };
            smallNode.UpdateLocalTransform();
            smallModel.AddNode(smallNode);
            var smallMesh = new RuntimeMesh { Name = "small", MeshNode = smallNode };
            smallMesh.Vertices = new[]
            {
                Vertex(-0.2f, -0.2f, 0f), Vertex(0.2f, -0.2f, 0f),
                Vertex(0.2f, 0.2f, 0f), Vertex(-0.2f, 0.2f, 0f)
            };
            smallMesh.Indices = new[] { 0, 1, 2, 0, 2, 3 };
            smallModel.AddMesh(smallMesh);
            smallModel.UpdateWorldTransforms();
            var smallActor = new GltfActor(smallModel);

            Vector2[] notch =
            {
                new Vector2(40f, 40f), new Vector2(80f, 40f), new Vector2(80f, 120f),
                new Vector2(120f, 120f), new Vector2(120f, 40f), new Vector2(160f, 40f),
                new Vector2(160f, 160f), new Vector2(40f, 160f)
            };
            Assert.Equal(0, GltfPicker.PickLasso(smallActor, notch, view, projection, viewport).Count,
                "a concave lasso does not select a mesh inside its notch");
            var pair = new[] { actorA, smallActor };
            meshes = GltfPicker.PickLasso(pair, notch, view, projection, viewport);
            Assert.Equal(1, meshes.Count, "concave lasso selects only the mesh outside its notch");
            Assert.True(ReferenceEquals(actorA, meshes[0].Actor),
                "concave lasso keeps actor A and skips the mesh in the notch");
            List<GltfSelectionTarget> notchVertices = GltfPicker.PickLasso(pair, notch,
                view, projection, viewport, new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(4, notchVertices.Count, "concave lasso vertex mode takes the four outer quad corners");
            Assert.True(notchVertices.All(t => ReferenceEquals(actorA, t.Actor)),
                "concave lasso takes no vertex from the mesh inside the notch");

            Assert.Equal(0, GltfPicker.PickLasso(pair, full, view, projection,
                new Viewport(0, 0, 0, 0)).Count, "empty viewport returns no lasso targets");
            Assert.Equal(0, GltfPicker.PickLasso(actors, full, view, projection, viewport,
                new GltfRegionOptions { ActorFilter = a => ReferenceEquals(a, actorB) })
                .Count(t => !ReferenceEquals(actorB, t.Actor)), "actor filter limits the lasso to actor B");
            Assert.Equal(1, GltfPicker.PickLasso(actors, full, view, projection, viewport,
                new GltfRegionOptions { ActorFilter = a => ReferenceEquals(a, actorB) }).Count,
                "filtered lasso returns only actor B");
        }

        private static void BrushMarquee()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actorA = new GltfActor(model);
            var actorB = new GltfActor(model).Position(3f, 0f, 0f);
            var actors = new[] { actorA, actorB };
            var viewport = new Viewport(0, 0, 200, 200);
            Matrix view = Matrix.CreateLookAt(new Vector3(0f, 0f, 5f), Vector3.Zero, Vector3.Up);
            Matrix projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver4, 1f, 0.1f, 100f);

            List<GltfSelectionTarget> meshes = GltfPicker.PickBrush(actorA, new Vector2(100f, 100f), 10f,
                view, projection, viewport);
            Assert.Equal(1, meshes.Count, "brush inside the quad bounds selects the mesh copy");
            Assert.True(meshes[0].HasMesh && meshes[0].InstanceIndex == 0 && meshes[0].IsValid,
                "brush mesh target is a valid copy target");

            meshes = GltfPicker.PickBrush(actors, new Vector2(55f, 55f), 5f, view, projection, viewport);
            Assert.Equal(1, meshes.Count, "brush near one corner selects only the left quad");
            Assert.True(ReferenceEquals(actorA, meshes[0].Actor), "selected brush mesh belongs to actor A");

            Assert.Equal(0, GltfPicker.PickBrush(actors, new Vector2(10f, 10f), 5f, view, projection, viewport)
                .Count, "brush away from both quads selects nothing");
            Assert.Equal(0, GltfPicker.PickBrush(actors, new Vector2(100f, 100f), 0f, view, projection, viewport)
                .Count, "zero radius selects nothing");
            Assert.Equal(0, GltfPicker.PickBrush(actors, new Vector2(100f, 100f), -5f, view, projection, viewport)
                .Count, "negative radius selects nothing");
            Assert.Equal(0, GltfPicker.PickBrush(actors, new Vector2(100f, 100f), 10f, view, projection,
                new Viewport(0, 0, 0, 0)).Count, "empty viewport returns no brush targets");
            Assert.Equal(0, GltfPicker.PickBrush(actors, new Vector2(100f, 100f), 10f, view, projection,
                viewport, new GltfRegionOptions { TargetFilter = _ => false }).Count,
                "target filter can reject a brush mesh");
            Assert.Equal(1, GltfPicker.PickBrush(actors, new Vector2(100f, 100f), 80f, view, projection,
                viewport, new GltfRegionOptions { ActorFilter = a => ReferenceEquals(a, actorA) }).Count,
                "actor filter limits the brush to actor A");

            Assert.True(GltfCameraMath.TryWorldToScreen(new Vector3(-1f, 1f, 0f), view, projection,
                viewport, out Vector2 corner, out _), "quad corner projects to the screen");
            List<GltfSelectionTarget> vertices = GltfPicker.PickBrush(actorA, corner, 20f, view, projection,
                viewport, new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(1, vertices.Count, "brush around one corner selects one vertex");
            Assert.True(vertices[0].HasVertex && vertices[0].VertexIndex == 3 && vertices[0].InstanceIndex == 0,
                "brush vertex target names vertex 3 on copy 0");

            List<GltfSelectionTarget> boundary = GltfPicker.PickBrush(actorA,
                new Vector2(corner.X + 10f, corner.Y), 10f, view, projection, viewport,
                new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(1, boundary.Count, "a vertex on the circle edge counts as inside");
            Assert.Equal(3, boundary[0].VertexIndex, "boundary brush selects the corner vertex");

            List<GltfSelectionTarget> middle = GltfPicker.PickBrush(actorA, new Vector2(100f, 100f), 40f,
                view, projection, viewport, new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(0, middle.Count, "brush inside the quad away from corners selects no vertex");

            var smallModel = new RuntimeModel("select-small");
            var smallNode = new RuntimeNode { Name = "small" };
            smallNode.UpdateLocalTransform();
            smallModel.AddNode(smallNode);
            var smallMesh = new RuntimeMesh { Name = "small", MeshNode = smallNode };
            smallMesh.Vertices = new[]
            {
                Vertex(-0.2f, -0.2f, 0f), Vertex(0.2f, -0.2f, 0f),
                Vertex(0.2f, 0.2f, 0f), Vertex(-0.2f, 0.2f, 0f)
            };
            smallMesh.Indices = new[] { 0, 1, 2, 0, 2, 3 };
            smallModel.AddMesh(smallMesh);
            smallModel.UpdateWorldTransforms();
            var smallActor = new GltfActor(smallModel);
            var vertexOptions = new GltfRegionOptions { Mode = GltfRegionMode.Vertex };
            Assert.Equal(0, GltfPicker.PickBrush(smallActor, new Vector2(100f, 100f), 5f, view, projection,
                viewport, vertexOptions).Count, "small brush misses the small quad corners");
            Assert.Equal(4, GltfPicker.PickBrush(smallActor, new Vector2(100f, 100f), 15f, view, projection,
                viewport, vertexOptions).Count, "larger brush takes all four small quad corners");

            var selection = new GltfSelection();
            selection.AddRange(GltfPicker.PickBrush(actorA, corner, 20f, view, projection, viewport,
                vertexOptions));
            selection.AddRange(GltfPicker.PickBrush(actorA, new Vector2(100f, 100f), 80f, view, projection,
                viewport, vertexOptions));
            Assert.Equal(4, selection.Count, "paint strokes add vertices and skip duplicates");
        }

        private static Vector2[] FullScreenPolygon()
        {
            return new[]
            {
                new Vector2(0f, 0f), new Vector2(200f, 0f),
                new Vector2(200f, 200f), new Vector2(0f, 200f)
            };
        }

        private static void AssertBoxClose(BoundingBox box, Vector3 min, Vector3 max, string name)
        {
            Assert.True(Vector3.Distance(box.Min, min) < 1e-3f, name + " min corner");
            Assert.True(Vector3.Distance(box.Max, max) < 1e-3f, name + " max corner");
        }

        private static void Locks()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actor = new GltfActor(model);
            GltfSelectionTarget actorTarget = GltfSelectionTarget.FromActor(actor);
            GltfSelectionTarget nodeTarget = GltfSelectionTarget.FromNode(actor, node);
            GltfSelectionTarget meshTarget = GltfSelectionTarget.FromMesh(actor, mesh, 0);
            var selection = new GltfSelection();
            selection.Select(actorTarget);
            selection.Add(nodeTarget);
            selection.Add(meshTarget);

            Assert.True(!selection.IsLocked(nodeTarget), "new target is not locked");
            selection.Lock(nodeTarget);
            Assert.True(selection.IsLocked(nodeTarget), "locked target reports locked");
            Assert.Equal(1, selection.LockedCount, "one locked target");
            selection.Lock(nodeTarget);
            selection.Lock(GltfSelectionTarget.FromNode(actor, node));
            Assert.Equal(1, selection.LockedCount, "duplicate lock is ignored, also for a fresh target");
            Assert.True(selection.IsLocked(GltfSelectionTarget.FromNode(actor, node)),
                "a fresh target for the same node reports locked");

            Assert.True(!selection.Remove(nodeTarget), "locked target cannot be removed");
            Assert.True(selection.Contains(nodeTarget), "locked target stays selected");
            Assert.True(selection.Toggle(nodeTarget) && selection.Contains(nodeTarget),
                "toggle keeps a locked target selected");
            selection.Invert(new[] { nodeTarget, actorTarget });
            Assert.True(selection.Contains(nodeTarget), "invert keeps a locked target selected");
            Assert.True(!selection.Contains(actorTarget), "invert removes an unlocked target");
            Assert.True(selection.Contains(meshTarget), "invert leaves targets not in the candidate list");

            selection.Clear();
            Assert.Equal(1, selection.Count, "clear removes unlocked targets only");
            Assert.True(selection.Contains(nodeTarget), "clear keeps the locked target");
            Assert.True(ReferenceEquals(nodeTarget, selection.Active), "kept locked target becomes active");

            GltfSelectionTarget vertexTarget = GltfSelectionTarget.FromVertex(actor, mesh, 3, 0);
            selection.Lock(vertexTarget);
            Assert.True(selection.Contains(vertexTarget), "locking an unselected target adds it");
            Assert.Equal(2, selection.Count, "locked target was added to the selection");
            Assert.Equal(2, selection.LockedCount, "two locked targets");

            Assert.True(selection.Unlock(nodeTarget), "unlock reports the removed lock");
            Assert.True(!selection.Unlock(nodeTarget), "second unlock reports no lock");
            Assert.True(!selection.IsLocked(nodeTarget), "unlocked target is not locked");
            Assert.True(selection.Remove(nodeTarget), "unlocked target can be removed");

            selection.ClearLocks();
            Assert.Equal(0, selection.LockedCount, "clear locks drops every lock");
            Assert.True(selection.Contains(vertexTarget), "clear locks keeps targets selected");
            selection.Clear();
            Assert.True(!selection.HasSelection && selection.Active == null, "clear now removes everything");

            selection.Select(actorTarget);
            selection.Lock(actorTarget);
            selection.Select(nodeTarget);
            Assert.Equal(0, selection.LockedCount, "select clears locks");
            Assert.Equal(1, selection.Count, "select replaces the selection");

            var stale = new GltfSelection();
            stale.Select(vertexTarget);
            stale.Lock(vertexTarget);
            mesh.Vertices = new[] { Vertex(-1f, -1f, 0f), Vertex(1f, -1f, 0f), Vertex(1f, 1f, 0f) };
            stale.Add(GltfSelectionTarget.FromVertex(actor, mesh, 2, 0));
            Assert.Equal(1, stale.Prune(), "prune removes the locked invalid vertex target");
            Assert.Equal(0, stale.LockedCount, "prune drops the lock of an invalid target");

            // Remap keeps locks on targets that resolve on the reloaded actor.
            (RuntimeModel oldModel, RuntimeMesh oldMesh, RuntimeNode oldNode) = MakeQuad();
            oldMesh.DocumentNodeEditId = 7;
            oldMesh.DocumentMeshEditId = 5;
            var oldActor = new GltfActor(oldModel);
            (RuntimeModel newModel, RuntimeMesh newMesh, RuntimeNode newNode) = MakeQuad();
            newMesh.DocumentNodeEditId = 7;
            newMesh.DocumentMeshEditId = 5;
            var newActor = new GltfActor(newModel);

            var remapSelection = new GltfSelection();
            GltfSelectionTarget oldVertex = GltfSelectionTarget.FromVertex(oldActor, oldMesh, 1, 0);
            GltfSelectionTarget oldActorTarget = GltfSelectionTarget.FromActor(oldActor);
            remapSelection.Select(oldVertex);
            remapSelection.Add(oldActorTarget);
            remapSelection.Lock(oldVertex);
            remapSelection.Lock(oldActorTarget);
            Assert.Equal(2, remapSelection.Remap(oldActor, newActor), "both locked targets remap");
            Assert.Equal(2, remapSelection.LockedCount, "locks follow the remapped targets");
            Assert.True(remapSelection.Targets.All(t => ReferenceEquals(newActor, t.Actor) ||
                ReferenceEquals(newModel, t.Model)), "remapped targets use the new actor and model");
            Assert.True(remapSelection.LockedTargets.Any(t => t.HasVertex && t.VertexIndex == 1 &&
                ReferenceEquals(newMesh, t.Mesh) && ReferenceEquals(newActor, t.Actor)),
                "vertex lock points at the new mesh");

            var lost = new GltfSelection();
            lost.Select(oldVertex);
            lost.Lock(oldVertex);
            lost.Remap(oldActor, new GltfActor(new RuntimeModel("empty")));
            Assert.Equal(0, lost.Count, "unresolved locked target is dropped");
            Assert.Equal(0, lost.LockedCount, "unresolved lock is dropped");
        }

        private static void SelectionBounds()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actorA = new GltfActor(model).Position(2f, 0f, 0f);
            var actorB = new GltfActor(model).Position(-2f, 0f, 0f);

            Assert.True(GltfInspection.TryGetSelectionBounds(GltfSelectionTarget.FromActor(actorA),
                out BoundingBox actorBox), "actor target has bounds");
            AssertBoxClose(actorBox, new Vector3(1f, -1f, 0f), new Vector3(3f, 1f, 0f), "actor bounds");

            Assert.True(GltfInspection.TryGetSelectionBounds(GltfSelectionTarget.FromNode(actorA, node),
                out BoundingBox nodeBox), "node target has bounds");
            AssertBoxClose(nodeBox, new Vector3(1f, -1f, 0f), new Vector3(3f, 1f, 0f), "node bounds");

            Assert.True(GltfInspection.TryGetSelectionBounds(GltfSelectionTarget.FromMesh(actorA, mesh, 0),
                out BoundingBox copy0Box), "mesh copy 0 has bounds");
            AssertBoxClose(copy0Box, new Vector3(1f, -1f, 0f), new Vector3(3f, 1f, 0f), "mesh copy 0 bounds");

            mesh.InstanceCount = 2;
            mesh.InstanceSpacing = new Vector3(4f, 0f, 0f);
            Assert.True(GltfInspection.TryGetSelectionBounds(GltfSelectionTarget.FromMesh(actorA, mesh, 1),
                out BoundingBox copy1Box), "mesh copy 1 has bounds");
            AssertBoxClose(copy1Box, new Vector3(5f, -1f, 0f), new Vector3(7f, 1f, 0f), "mesh copy 1 bounds");
            Assert.True(GltfInspection.TryGetSelectionBounds(GltfSelectionTarget.FromMesh(actorA, mesh),
                out BoundingBox allCopiesBox), "all mesh copies have bounds");
            AssertBoxClose(allCopiesBox, new Vector3(1f, -1f, 0f), new Vector3(7f, 1f, 0f),
                "all mesh copies bounds");
            mesh.InstanceCount = 1;
            mesh.InstanceSpacing = Vector3.Zero;

            GltfSelectionTarget vertex = GltfSelectionTarget.FromVertex(actorA, mesh, 2, 0);
            Assert.True(GltfInspection.TryGetSelectionBounds(vertex, out BoundingBox vertexBox),
                "vertex target has bounds");
            AssertBoxClose(vertexBox, new Vector3(3f, 1f, 0f), new Vector3(3f, 1f, 0f), "vertex bounds");

            GltfSelectionTarget edge = GltfSelectionTarget.FromEdge(actorA, mesh, 0, 1, 0);
            Assert.True(GltfInspection.TryGetSelectionBounds(edge, out BoundingBox edgeBox),
                "edge target has bounds");
            AssertBoxClose(edgeBox, new Vector3(1f, -1f, 0f), new Vector3(3f, -1f, 0f), "edge bounds");

            GltfPickHit hit = GltfPicker.Pick(actorA, DownRay(2.5f, 0.25f));
            Assert.NotNull(hit, "quad hit for face bounds");
            GltfSelectionTarget face = GltfSelectionTarget.FromHit(hit, triangle: true);
            Assert.True(GltfInspection.TryGetSelectionBounds(face, out BoundingBox faceBox),
                "triangle target has bounds");
            AssertBoxClose(faceBox, new Vector3(1f, -1f, 0f), new Vector3(3f, 1f, 0f), "triangle bounds");

            Assert.True(GltfInspection.TryGetSelectionBounds(GltfSelectionTarget.FromModel(model),
                out BoundingBox modelBox), "model target has bounds");
            AssertBoxClose(modelBox, new Vector3(-1f, -1f, 0f), new Vector3(1f, 1f, 0f), "model bounds");

            var selection = new GltfSelection();
            Assert.True(!GltfInspection.TryGetSelectionBounds(selection, out _),
                "empty selection has no bounds");
            selection.Add(GltfSelectionTarget.FromActor(actorA));
            selection.Add(GltfSelectionTarget.FromActor(actorB));
            Assert.True(GltfInspection.TryGetSelectionBounds(selection, out BoundingBox unionBox),
                "selection with two actors has bounds");
            AssertBoxClose(unionBox, new Vector3(-3f, -1f, 0f), new Vector3(3f, 1f, 0f), "selection union bounds");
            Assert.True(Vector3.Distance(unionBox.Min, unionBox.Max) > 0f, "selection bounds have size");

            var pointNode = new RuntimeNode { Name = "point" };
            pointNode.UpdateLocalTransform();
            model.AddNode(pointNode);
            model.UpdateWorldTransforms();
            Assert.True(GltfInspection.TryGetSelectionBounds(GltfSelectionTarget.FromNode(actorB, pointNode),
                out BoundingBox pointBox), "node without mesh has a point box at its origin");
            AssertBoxClose(pointBox, new Vector3(-2f, 0f, 0f), new Vector3(-2f, 0f, 0f),
                "empty node bounds");

            mesh.Vertices = new[] { Vertex(-1f, -1f, 0f), Vertex(1f, -1f, 0f) };
            mesh.Indices = new[] { 0, 1, 0 };
            Assert.True(!GltfInspection.TryGetSelectionBounds(vertex, out _),
                "invalid vertex target has no bounds");
            Assert.True(!GltfInspection.TryGetSelectionBounds(GltfSelectionTarget.FromModel(new RuntimeModel("empty")),
                out _), "empty model has no bounds");
            selection.Clear();
            selection.Add(vertex);
            selection.Add(GltfSelectionTarget.FromActor(actorA));
            Assert.True(GltfInspection.TryGetSelectionBounds(selection, out BoundingBox validBox),
                "selection bounds skip an invalid target");
            AssertBoxClose(validBox, new Vector3(1f, -1f, 0f), new Vector3(3f, -1f, 0f),
                "selection bounds use the valid actor only");
        }

        private static void GrowAndShrink()
        {
            (RuntimeModel model, RuntimeMesh mesh) = MakeGrid();
            var actor = new GltfActor(model);

            var selection = new GltfSelection();
            GltfSelectionTarget corner = GltfSelectionTarget.FromVertex(actor, mesh, 0, 0);
            selection.Select(corner);
            Assert.Equal(3, selection.Grow(), "corner vertex grow adds its three triangle neighbours");
            Assert.Equal(4, selection.Count, "four vertices selected after one grow");
            Assert.True(selection.Contains(GltfSelectionTarget.FromVertex(actor, mesh, 1, 0)) &&
                        selection.Contains(GltfSelectionTarget.FromVertex(actor, mesh, 3, 0)) &&
                        selection.Contains(GltfSelectionTarget.FromVertex(actor, mesh, 4, 0)),
                "neighbours 1, 3 and 4 are selected");
            Assert.Equal(5, selection.Grow(), "second grow adds the remaining five vertices");
            Assert.Equal(9, selection.Count, "all nine grid vertices are selected after two grows");
            Assert.True(ReferenceEquals(corner, selection.Active), "active target stays");
            Assert.Equal(0, selection.Shrink(), "shrink keeps a full vertex selection");
            Assert.Equal(9, selection.Count, "all nine vertices stay after shrink");

            var ring = new GltfSelection();
            ring.Select(corner);
            ring.Grow();
            ring.Lock(GltfSelectionTarget.FromVertex(actor, mesh, 1, 0));
            Assert.Equal(2, ring.Shrink(), "shrink drops the two unlocked ring vertices");
            Assert.Equal(2, ring.Count, "locked vertex stays with the corner");
            Assert.True(ring.Contains(GltfSelectionTarget.FromVertex(actor, mesh, 1, 0)),
                "locked vertex is kept by shrink");
            Assert.True(!ring.Contains(GltfSelectionTarget.FromVertex(actor, mesh, 3, 0)) &&
                        !ring.Contains(GltfSelectionTarget.FromVertex(actor, mesh, 4, 0)),
                "unlocked ring vertices are removed by shrink");

            var edges = new GltfSelection();
            GltfSelectionTarget firstEdge = GltfSelectionTarget.FromEdge(actor, mesh, 0, 1, 0);
            edges.Select(firstEdge);
            Assert.Equal(5, edges.Grow(), "edge grow adds every edge that shares an endpoint");
            Assert.Equal(6, edges.Count, "six edges selected after one grow");
            Assert.Equal(5, edges.Shrink(), "edge shrink removes the ring back to the first edge");
            Assert.Equal(1, edges.Count, "only the first edge stays");
            Assert.True(edges.Contains(firstEdge), "first edge is kept");

            (RuntimeModel quadModel, RuntimeMesh quadMesh, RuntimeNode quadNode) = MakeQuad();
            var quadActor = new GltfActor(quadModel);
            GltfPickHit hit = GltfPicker.Pick(quadActor, DownRay(0.5f, 0.25f));
            Assert.NotNull(hit, "quad triangle is hit");
            Assert.Equal(0, hit.TriangleIndex, "hit is triangle 0");
            GltfSelectionTarget triangle = GltfSelectionTarget.FromHit(hit, triangle: true);
            var faces = new GltfSelection();
            faces.Select(triangle);
            Assert.Equal(1, faces.Grow(), "triangle grow adds the triangle across the shared diagonal");
            Assert.Equal(2, faces.Count, "two triangles selected after one grow");
            Assert.Equal(0, faces.Grow(), "both quad triangles are already selected");
            faces.Lock(triangle);
            Assert.Equal(1, faces.Shrink(), "shrink removes the unlocked boundary triangle");
            Assert.Equal(1, faces.Count, "locked triangle stays");
            Assert.True(faces.Contains(triangle), "locked triangle is kept");

            var whole = new GltfSelection();
            whole.Select(GltfSelectionTarget.FromMesh(quadActor, quadMesh, 0));
            Assert.Equal(0, whole.Grow(), "whole mesh target does not grow");
            Assert.Equal(0, whole.Shrink(), "whole mesh target does not shrink");
            Assert.Equal(1, whole.Count, "whole mesh target stays selected");
        }

        private static void HierarchyTargets()
        {
            var model = new RuntimeModel("select-hierarchy");
            var root = new RuntimeNode { Name = "root" };
            var childA = new RuntimeNode { Name = "childA" };
            var childB = new RuntimeNode { Name = "childB" };
            var grand = new RuntimeNode { Name = "grand" };
            model.AddNode(root);
            model.AddNode(childA);
            model.AddNode(childB);
            model.AddNode(grand);
            root.Children.Add(childA);
            root.Children.Add(childB);
            childA.Parent = root;
            childB.Parent = root;
            childA.Children.Add(grand);
            grand.Parent = childA;
            model.UpdateWorldTransforms();
            var actor = new GltfActor(model);

            var selection = new GltfSelection();
            selection.Select(GltfSelectionTarget.FromNode(actor, root));
            Assert.Equal(3, selection.AddSubtree(actor, root), "subtree skips the already selected root");
            Assert.Equal(4, selection.Count, "subtree adds the root and every node below it");
            Assert.True(selection.Contains(GltfSelectionTarget.FromNode(actor, grand)), "grandchild is in the subtree");
            Assert.True(selection.Contains(GltfSelectionTarget.FromNode(actor, childB)), "second child is in the subtree");
            Assert.True(selection.Targets.All(t => t.Node != null), "every target is a node target");
            Assert.True(selection.Targets[1].Node == childA && selection.Targets[2].Node == grand &&
                        selection.Targets[3].Node == childB, "subtree order is pre-order");

            var children = new GltfSelection();
            Assert.Equal(2, children.AddChildren(actor, root), "children adds the two direct children");
            Assert.True(!children.Contains(GltfSelectionTarget.FromNode(actor, root)), "children excludes the parent");
            Assert.True(!children.Contains(GltfSelectionTarget.FromNode(actor, grand)), "children excludes grandchildren");

            var leaf = new GltfSelection();
            Assert.Equal(1, leaf.AddSubtree(actor, grand), "a leaf subtree holds the leaf only");
            Assert.Equal(0, leaf.AddChildren(actor, grand), "a leaf has no children");

            bool threw = false;
            try { leaf.AddSubtree(null, root); }
            catch (ArgumentNullException) { threw = true; }
            Assert.True(threw, "subtree rejects a null actor");
        }

        private static void BoxAndWhere()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actor = new GltfActor(model).Position(2f, 0f, 0f);
            var actors = new[] { actor };
            var meshFilter = new Func<GltfSelectionTarget, bool>(target => target.Mesh?.MaterialName == "quad-material");

            List<GltfSelectionTarget> meshes = GltfPicker.PickWhere(actors, meshFilter);
            Assert.Equal(1, meshes.Count, "property pick returns the mesh copy");
            Assert.True(ReferenceEquals(mesh, meshes[0].Mesh) && meshes[0].InstanceIndex == 0,
                "property pick names the mesh copy");
            Assert.Equal(0, GltfPicker.PickWhere(actors, t => t.Mesh?.Name == "missing").Count,
                "property pick returns nothing when no target matches");
            Assert.Equal(1, GltfPicker.PickWhere(actor, meshFilter).Count, "single actor property pick matches");

            var vertexOptions = new GltfRegionOptions { Mode = GltfRegionMode.Vertex };
            List<GltfSelectionTarget> vertices = GltfPicker.PickWhere(actors, meshFilter, vertexOptions);
            Assert.Equal(4, vertices.Count, "vertex property mode returns every vertex target");
            Assert.True(vertices.All(t => t.HasVertex), "vertex property mode only returns vertex targets");

            var rejected = new GltfRegionOptions { TargetFilter = _ => false };
            Assert.Equal(0, GltfPicker.PickWhere(actors, meshFilter, rejected).Count,
                "target filter and property filter must both pass");

            node.IsVisible = false;
            Assert.Equal(0, GltfPicker.PickWhere(actors, meshFilter).Count, "hidden mesh is skipped by property pick");
            Assert.Equal(1, GltfPicker.PickWhere(actors, meshFilter,
                    new GltfRegionOptions { IncludeHidden = true }).Count, "include hidden returns the hidden mesh");
            node.IsVisible = true;

            var wholeBox = new BoundingBox(new Vector3(0f, -2f, -1f), new Vector3(4f, 2f, 1f));
            List<GltfSelectionTarget> boxMeshes = GltfPicker.PickBox(actors, wholeBox);
            Assert.Equal(1, boxMeshes.Count, "world box picks the overlapping mesh copy");
            Assert.True(ReferenceEquals(mesh, boxMeshes[0].Mesh), "box pick names the mesh");
            Assert.Equal(1, GltfPicker.PickBox(actor, wholeBox).Count, "single actor box pick matches");
            var farBox = new BoundingBox(new Vector3(10f, 10f, 10f), new Vector3(11f, 11f, 11f));
            Assert.Equal(0, GltfPicker.PickBox(actors, farBox).Count, "far box picks nothing");
            var emptyBox = new BoundingBox(new Vector3(4f, 2f, 1f), new Vector3(0f, -2f, -1f));
            Assert.Equal(0, GltfPicker.PickBox(actors, emptyBox).Count, "empty box picks nothing");

            var cornerBox = new BoundingBox(new Vector3(0.9f, -1.1f, -0.1f), new Vector3(1.1f, -0.9f, 0.1f));
            List<GltfSelectionTarget> boxVertices = GltfPicker.PickBox(actors, cornerBox,
                new GltfRegionOptions { Mode = GltfRegionMode.Vertex });
            Assert.Equal(1, boxVertices.Count, "world box selects the vertex inside it");
            Assert.Equal(0, boxVertices[0].VertexIndex, "box picks the corner vertex at world (1, -1, 0)");

            bool threw = false;
            try { GltfPicker.PickWhere(actors, null); }
            catch (ArgumentNullException) { threw = true; }
            Assert.True(threw, "property pick rejects a null filter");
        }

        private static void RemapAcrossReload(string root)
        {
            string path = RigPath(root);
            GltfDocument doc = GltfDocument.Load(path);
            var loader = new GLTFLoader(null);
            RuntimeModel model = loader.LoadCpu(doc);
            var oldActor = new GltfActor(model).Position(1f, 0f, 0f);
            RuntimeModel otherModel = loader.LoadCpu(doc);
            var otherActor = new GltfActor(otherModel);

            GltfPickHit oldHit = GltfPicker.Pick(oldActor,
                new Ray(new Vector3(1.25f, 0.4f, 5f), new Vector3(0f, 0f, -1f)));
            Assert.NotNull(oldHit, "old actor skinned panel is hit");
            GltfSelectionTarget triangleTarget = GltfSelectionTarget.FromHit(oldHit, triangle: true);
            int oldTriangle = oldHit.TriangleIndex;

            var selection = new GltfSelection();
            selection.Select(GltfSelectionTarget.FromActor(oldActor));
            selection.Add(GltfSelectionTarget.FromNode(oldActor, oldHit.Node));
            selection.Add(triangleTarget);
            selection.Add(GltfSelectionTarget.FromActor(otherActor));
            selection.SetActive(triangleTarget);
            Assert.Equal(4, selection.Count, "selection holds three old-actor targets and one other actor");

            GltfDocument reloaded = GltfDocument.Load(path);
            RuntimeModel newModel = loader.LoadCpu(reloaded);
            var newActor = new GltfActor(newModel).Position(1f, 0f, 0f);
            GltfPickHit newHit = GltfPicker.Pick(newActor,
                new Ray(new Vector3(1.25f, 0.4f, 5f), new Vector3(0f, 0f, -1f)));
            Assert.NotNull(newHit, "new actor skinned panel is hit");

            int remapped = selection.Remap(oldActor, newActor);
            Assert.Equal(3, remapped, "three targets belong to the old actor");
            Assert.Equal(4, selection.Count, "all targets survived remap");
            Assert.True(selection.Active != null && selection.Active.HasTriangle, "active triangle target survives");
            Assert.Equal(oldTriangle, selection.Active.TriangleIndex, "triangle index is kept across reload");
            Assert.True(ReferenceEquals(newActor, selection.Active.Actor), "active target points at the new actor");
            Assert.True(ReferenceEquals(newModel.Meshes[0], selection.Active.Mesh), "active target points at the new mesh");
            Assert.True(selection.Active.DocumentMeshEditId > 0, "active target keeps a persistent mesh edit id");
            Assert.True(selection.IsSelected(newHit), "remapped selection matches the new hit");
            Assert.True(!selection.IsSelected(oldHit), "remapped selection does not match the old hit");

            bool otherActorKept = selection.Targets.Any(t => ReferenceEquals(t.Actor, otherActor));
            Assert.True(otherActorKept, "targets on another actor are not changed");

            var lost = new GltfSelection();
            lost.Select(triangleTarget);
            var emptyActor = new GltfActor(new RuntimeModel("empty"));
            int lostCount = lost.Remap(oldActor, emptyActor);
            Assert.Equal(0, lostCount, "unresolvable target is not remapped");
            Assert.Equal(0, lost.Count, "unresolvable target is dropped");
            Assert.True(lost.Active == null, "dropped active target becomes null");
        }

        private static void GroupedElements()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            mesh.InstanceCount = 2;
            mesh.InstanceSpacing = new Vector3(4f, 0f, 0f);
            var actor = new GltfActor(model);

            Assert.True(new GltfSelectionEdge(2, 1) == new GltfSelectionEdge(1, 2),
                "edge endpoints are normalized low to high");
            Assert.Equal(1, new GltfSelectionEdge(2, 1).VertexA, "low endpoint is stored first");
            Assert.True(new GltfSelectionEdge(0, 1) != new GltfSelectionEdge(0, 2),
                "different edges are not equal");

            var selection = new GltfSelection();
            selection.Select(GltfSelectionTarget.FromVertex(actor, mesh, 3, 0));
            selection.Add(GltfSelectionTarget.FromVertex(actor, mesh, 0, 0));
            selection.Add(GltfSelectionTarget.FromVertex(actor, mesh, 3, 0));
            selection.Add(GltfSelectionTarget.FromEdge(actor, mesh, 2, 1, 0));
            selection.Add(GltfSelectionTarget.FromEdge(actor, mesh, 1, 2, 0));
            GltfPickHit hit = GltfPicker.Pick(actor, DownRay(-0.5f, 0.25f));
            Assert.NotNull(hit, "quad is hit");
            Assert.Equal(1, hit.TriangleIndex, "hit is triangle 1");
            selection.Add(GltfSelectionTarget.FromHit(hit, triangle: true));
            selection.Add(GltfSelectionTarget.FromVertex(actor, mesh, 1, 1));
            selection.Add(GltfSelectionTarget.FromActor(actor));
            selection.Add(GltfSelectionTarget.FromNode(actor, node));
            selection.Add(GltfSelectionTarget.FromModel(model));

            IReadOnlyList<GltfSelectionGroup> groups = selection.GetGroups();
            Assert.Equal(2, groups.Count, "targets group into two mesh copies; actor, node and model targets are skipped");

            GltfSelectionGroup copy0 = groups[0];
            Assert.True(ReferenceEquals(actor, copy0.Actor) && ReferenceEquals(mesh, copy0.Mesh),
                "first group names the actor and mesh");
            Assert.Equal(0, copy0.InstanceIndex, "first group is copy 0");
            Assert.True(!copy0.WholeMesh, "element targets do not cover the whole mesh");
            Assert.Equal(2, copy0.Vertices.Count, "duplicate vertex targets are merged");
            Assert.Equal(0, copy0.Vertices[0], "vertices are sorted");
            Assert.Equal(3, copy0.Vertices[1], "second vertex is the highest index");
            Assert.Equal(1, copy0.Edges.Count, "reversed edge targets are merged");
            Assert.Equal(1, copy0.Edges[0].VertexA, "edge low endpoint");
            Assert.Equal(2, copy0.Edges[0].VertexB, "edge high endpoint");
            Assert.Equal(1, copy0.Triangles.Count, "one triangle target");
            Assert.Equal(1, copy0.Triangles[0], "triangle index is kept");
            Assert.Equal(4, copy0.ElementCount, "element count adds vertices, edges and triangles");

            GltfSelectionGroup copy1 = groups[1];
            Assert.Equal(1, copy1.InstanceIndex, "second group is copy 1");
            Assert.True(!copy1.WholeMesh, "vertex target does not cover the whole mesh");
            Assert.Equal(1, copy1.Vertices.Count, "copy 1 has its own vertex list");
            Assert.Equal(1, copy1.Vertices[0], "copy 1 vertex index");
            Assert.True(copy1.Edges.Count == 0 && copy1.Triangles.Count == 0, "copy 1 has no edges or triangles");

            var whole = new GltfSelection();
            whole.Select(GltfSelectionTarget.FromMesh(actor, mesh, 1));
            IReadOnlyList<GltfSelectionGroup> wholeGroups = whole.GetGroups();
            Assert.Equal(1, wholeGroups.Count, "mesh target makes one group");
            Assert.True(wholeGroups[0].WholeMesh, "mesh target covers the whole mesh copy");
            Assert.Equal(0, wholeGroups[0].ElementCount, "whole mesh adds no element indices");

            var actorOnly = new GltfSelection();
            actorOnly.Select(GltfSelectionTarget.FromActor(actor));
            Assert.Equal(0, actorOnly.GetGroups().Count, "actor target has no mesh group");

            var stale = new GltfSelection();
            stale.Select(GltfSelectionTarget.FromVertex(actor, mesh, 3, 0));
            stale.Add(GltfSelectionTarget.FromMesh(actor, mesh, 0));
            mesh.Vertices = new[] { Vertex(-1f, -1f, 0f), Vertex(1f, -1f, 0f), Vertex(1f, 1f, 0f) };
            stale.Add(GltfSelectionTarget.FromVertex(actor, mesh, 2, 0));
            IReadOnlyList<GltfSelectionGroup> pruned = stale.GetGroups();
            Assert.Equal(1, pruned.Count, "invalid targets are skipped");
            Assert.Equal(1, pruned[0].Vertices.Count, "only the valid vertex is listed");
            Assert.Equal(2, pruned[0].Vertices[0], "valid vertex index is kept");
            Assert.True(pruned[0].WholeMesh, "valid whole mesh target is kept");
        }

        private static void MultiHighlight()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            var actorA = new GltfActor(model).Position(2f, 0f, 0f);
            var actorB = new GltfActor(model).Position(-2f, 0f, 0f);
            var options = new GltfInspectionOptions();

            GltfSelectionTarget actorTargetA = GltfSelectionTarget.FromActor(actorA);
            GltfSelectionTarget actorTargetB = GltfSelectionTarget.FromActor(actorB);
            List<GltfDebugLine> actorLines = GltfInspection.BuildSelection(actorTargetA, options);
            Assert.Equal(12, actorLines.Count, "one actor target draws 12 object-bound edges");

            var selection = new GltfSelection();
            selection.Select(actorTargetA);
            selection.Add(actorTargetB);
            List<GltfDebugLine> multiLines = GltfInspection.BuildSelection(selection, options);
            Assert.Equal(24, multiLines.Count, "two actor targets draw twice the bounds");
            bool hasA = multiLines.Any(line =>
                line.A.X > 0.9f && line.A.X < 3.1f || line.B.X > 0.9f && line.B.X < 3.1f);
            bool hasB = multiLines.Any(line =>
                line.A.X < -0.9f && line.A.X > -3.1f || line.B.X < -0.9f && line.B.X > -3.1f);
            Assert.True(hasA && hasB, "both selected actors have highlight lines");

            GltfPickHit hit = GltfPicker.Pick(actorA, DownRay(2.5f, 0.25f));
            Assert.NotNull(hit, "actor A is hit");
            List<GltfDebugLine> triangleLines = GltfInspection.BuildSelection(
                GltfSelectionTarget.FromHit(hit, triangle: true), options);
            Assert.Equal(3, triangleLines.Count, "triangle target draws three edges");
            Assert.True(triangleLines.All(line => MathF.Abs(line.A.Z) < 1e-4f && MathF.Abs(line.B.Z) < 1e-4f),
                "triangle outline stays in the quad plane");

            GltfSelectionTarget meshTarget = GltfSelectionTarget.FromMesh(actorA, mesh, 0);
            Assert.True(GltfInspection.BuildSelection(meshTarget, options).Count > 3,
                "mesh target draws bounds and wireframe");

            GltfSelectionTarget nodeTarget = GltfSelectionTarget.FromNode(actorA, node);
            Assert.True(GltfInspection.BuildSelection(nodeTarget, options).Count > 3,
                "node target draws its mesh bounds and wireframe");

            GltfSelectionTarget modelTarget = GltfSelectionTarget.FromModel(model);
            Assert.True(GltfInspection.BuildSelection(modelTarget, options).Count > 0,
                "model target draws model bounds");

            List<GltfDebugLine> targetLines = GltfInspection.BuildSelection(
                GltfSelectionTarget.FromHit(hit), options);
            Assert.Equal(12 + 5, targetLines.Count, "mesh hit target draws bounds plus 5 unique quad edges");
        }

        private static void HierarchyQueries(string root)
        {
            GltfDocument doc = GltfDocument.Load(RigPath(root));
            GltfDocumentNode tip = doc.Nodes.Single(n => n.Name == "TipJoint");
            GltfDocumentNode jointRoot = doc.Nodes.Single(n => n.Name == "JointRoot");

            IReadOnlyList<GltfDocumentNode> ancestors = doc.GetAncestors(tip.Id);
            Assert.True(ancestors.Count >= 1, "TipJoint has ancestors");
            Assert.True(ReferenceEquals(jointRoot, ancestors[0]), "nearest ancestor is JointRoot");
            GltfDocumentNode hierarchyRoot = ancestors[ancestors.Count - 1];

            IReadOnlyList<GltfDocumentNode> children = doc.GetChildren(jointRoot.Id);
            Assert.True(children.Any(child => ReferenceEquals(child, tip)), "TipJoint is a child of JointRoot");

            IReadOnlyList<GltfDocumentNode> descendants = doc.GetDescendants(hierarchyRoot.Id);
            Assert.True(descendants.Any(node => ReferenceEquals(node, tip)), "TipJoint is a descendant of the root");
            Assert.True(!descendants.Any(node => ReferenceEquals(node, hierarchyRoot)), "descendants exclude the node itself");

            IReadOnlyList<GltfDocumentNode> subtree = doc.GetSubtree(jointRoot.Id);
            Assert.True(subtree.Count == 1 + doc.GetDescendants(jointRoot.Id).Count, "subtree is the node and its descendants");
            Assert.True(subtree.Any(node => ReferenceEquals(node, tip)), "subtree includes TipJoint");

            IReadOnlyList<GltfDocumentNode> siblings = doc.GetSiblings(tip.Id);
            Assert.True(!siblings.Any(node => ReferenceEquals(node, tip)), "siblings exclude the node itself");
            Assert.True(siblings.All(node => ReferenceEquals(node.Parent, jointRoot)), "all siblings share the parent");
            Assert.Equal(Math.Max(0, jointRoot.Children.Count - 1), siblings.Count, "sibling count matches parent children");

            IReadOnlyList<GltfDocumentNode> rootSiblings = doc.GetSiblings(hierarchyRoot.Id);
            Assert.True(!rootSiblings.Any(node => ReferenceEquals(node, hierarchyRoot)), "root siblings exclude the root");
            Assert.True(rootSiblings.All(node => node.Parent == null), "root siblings are scene roots");

            bool threw = false;
            try { doc.GetChildren(999999); }
            catch (ArgumentException) { threw = true; }
            Assert.True(threw, "hierarchy query rejects an unknown node id");
        }
    }
}
