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
            Harness.Run("Select_VertexEdgeFaceTargets", VertexEdgeFaceTargets);
            Harness.Run("Select_ValidationAndPrune", ValidationAndPrune);
            Harness.Run("Select_RegionMarquee", RegionMarquee);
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
