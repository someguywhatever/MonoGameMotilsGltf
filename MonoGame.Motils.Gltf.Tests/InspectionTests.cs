using System;
using System.Collections.Generic;
using System.Linq;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 6 tests: inspection line builders, selection highlight and text reports.
    // CPU only: the GPU line overlay (GltfDebugOverlay) needs a GraphicsDevice and is
    // not made here.
    internal static class InspectionTests
    {
        public static void RunAll()
        {
            Console.WriteLine();
            Console.WriteLine("Phase 6 inspection tests (CPU only, no GPU):");

            Harness.Run("Inspect_Bounds_BoxHas12Edges", BoundsBox);
            Harness.Run("Inspect_Axes_FollowWorldTransform", AxesTransform);
            Harness.Run("Inspect_Wireframe_UniqueEdgesPerCopy", WireframeEdges);
            Harness.Run("Inspect_Vertices_CrossPerVertex", VertexCrosses);
            Harness.Run("Inspect_NormalsAndTangents_FollowVertexVectors", NormalsAndTangents);
            Harness.Run("Inspect_Skeleton_ConnectsNearestJointAncestor", SkeletonLines);
            Harness.Run("Inspect_Morphs_LinesForMovedVerticesOnly", MorphLines);
            Harness.Run("Inspect_Build_OptionsControlLayers", BuildOptions);
            Harness.Run("Inspect_Selection_HighlightsHitCopy", SelectionHighlight);
            Harness.Run("Inspect_Selection_Actor_ObjectBounds", SelectionActor);
            Harness.Run("Inspect_Report_Hierarchy_NodesAndDepth", ReportHierarchy);
            Harness.Run("Inspect_Report_MeshesMaterialsTexturesAnimation", ReportDetails);
            Harness.Run("Inspect_OverlayText_ProjectsWorldAnchor", OverlayTextProjection);
        }

        private static void OverlayTextProjection()
        {
            var camera = new GltfDefaultCamera { Target = Vector3.Zero, Distance = 5f };
            var viewport = new Viewport(0, 0, 200, 100);
            Matrix view = camera.GetView();
            Matrix projection = camera.GetProjection(viewport.AspectRatio);

            bool ok = GltfDebugOverlay.TryProjectText(Vector3.Zero, view, projection, viewport, out Vector2 screen);
            Assert.True(ok, "a text anchor in front of the camera projects");
            Assert.Close(100f, screen.X, 1e-3f, "text anchor screen X at the target");
            Assert.Close(50f, screen.Y, 1e-3f, "text anchor screen Y at the target");

            bool behind = GltfDebugOverlay.TryProjectText(new Vector3(0f, 0f, 10f), view, projection, viewport,
                out _);
            Assert.True(!behind, "a text anchor behind the camera is skipped");

            var label = new GltfDebugText { WorldPosition = new Vector3(1f, 2f, 3f), Text = "node", Color = Color.White };
            Assert.Equal("node", label.Text, "text label carries its string");
            Assert.True(label.WorldPosition == new Vector3(1f, 2f, 3f), "text label carries its world anchor");
        }

        private static VertexPositionColorNormalTextureTangentWeights MakeVertex(float x, float y, float z,
            Vector3 normal = default, Vector3 tangent = default)
        {
            return new VertexPositionColorNormalTextureTangentWeights
            {
                Position = new Vector3(x, y, z),
                Normal = normal,
                Tangent = tangent
            };
        }

        private static (RuntimeModel Model, RuntimeMesh Mesh, RuntimeNode Node) MakeQuad()
        {
            var model = new RuntimeModel("inspect-quad");
            var node = new RuntimeNode { Name = "quad" };
            node.UpdateLocalTransform();
            model.AddNode(node);

            var mesh = new RuntimeMesh
            {
                Name = "quad",
                MeshNode = node,
                TechniqueName = "ColorBaseNormEmissive"
            };
            Vector3 normal = Vector3.UnitZ;
            Vector3 tangent = Vector3.UnitX;
            mesh.Vertices = new[]
            {
                MakeVertex(-1f, -1f, 0f, normal, tangent),
                MakeVertex(1f, -1f, 0f, normal, tangent),
                MakeVertex(1f, 1f, 0f, normal, tangent),
                MakeVertex(-1f, 1f, 0f, normal, tangent)
            };
            mesh.Indices = new[] { 0, 1, 2, 0, 2, 3 };

            model.AddMesh(mesh);
            model.UpdateWorldTransforms();
            return (model, mesh, node);
        }

        private static void BoundsBox()
        {
            var lines = new List<GltfDebugLine>();
            var box = new BoundingBox(new Vector3(-1f, -2f, -3f), new Vector3(4f, 5f, 6f));
            GltfInspection.AddBounds(lines, box, Color.Orange);

            Assert.Equal(12, lines.Count, "a box has 12 edges");
            foreach (GltfDebugLine line in lines)
            {
                Assert.True(line.Color == Color.Orange, "bounds color kept");
                AssertCloseInRange(line.A.X, box.Min.X, box.Max.X, "edge endpoint X");
                AssertCloseInRange(line.A.Y, box.Min.Y, box.Max.Y, "edge endpoint Y");
                AssertCloseInRange(line.A.Z, box.Min.Z, box.Max.Z, "edge endpoint Z");
                Assert.True(line.A != line.B, "edge has length");
            }

            (RuntimeModel model, _, _) = MakeQuad();
            List<GltfDebugLine> built = GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Bounds = true });
            Assert.Equal(12, built.Count, "quad bounds give 12 lines");
        }

        private static void AssertCloseInRange(float value, float min, float max, string message)
        {
            Assert.True(value >= min - 1e-4f && value <= max + 1e-4f,
                $"{message}: {value} outside [{min}, {max}]");
        }

        private static void AxesTransform()
        {
            var lines = new List<GltfDebugLine>();
            GltfInspection.AddAxes(lines, Vector3.Zero, Matrix.Identity, 2f, Color.Red, Color.Lime, Color.Blue);
            Assert.Equal(3, lines.Count, "three axes");
            Assert.True(lines[0].A == Vector3.Zero && lines[0].B == new Vector3(2f, 0f, 0f), "X axis line");
            Assert.True(lines[1].B == new Vector3(0f, 2f, 0f), "Y axis line");
            Assert.True(lines[2].B == new Vector3(0f, 0f, 2f), "Z axis line");
            Assert.True(lines[0].Color == Color.Red && lines[1].Color == Color.Lime && lines[2].Color == Color.Blue,
                "axis colors");

            var placed = new List<GltfDebugLine>();
            Matrix world = Matrix.CreateScale(2f) * Matrix.CreateTranslation(5f, 0f, 0f);
            GltfInspection.AddAxes(placed, Vector3.Zero, world, 1f, Color.Red, Color.Lime, Color.Blue);
            Assert.True(placed[0].A == new Vector3(5f, 0f, 0f), "origin follows translation");
            Assert.True(placed[0].B == new Vector3(7f, 0f, 0f), "X axis follows scale");
        }

        private static void WireframeEdges()
        {
            (RuntimeModel model, RuntimeMesh mesh, _) = MakeQuad();

            var lines = new List<GltfDebugLine>();
            GltfInspection.AddWireframe(lines, mesh, Matrix.Identity, Color.Cyan);
            Assert.Equal(5, lines.Count, "quad has 4 border edges and 1 diagonal");

            var scaled = new List<GltfDebugLine>();
            var actor = new GltfActor(model).Scale(2f).Position(1f, 0f, 0f);
            GltfInspection.AddWireframe(scaled, mesh, actor.World, Color.Cyan);
            float maxX = scaled.Max(l => MathF.Max(l.A.X, l.B.X));
            float minX = scaled.Min(l => MathF.Min(l.A.X, l.B.X));
            Assert.Close(3f, maxX, 1e-3f, "scaled edge reaches x=3");
            Assert.Close(-1f, minX, 1e-3f, "scaled edge reaches x=-1");

            mesh.InstanceCount = 2;
            mesh.InstanceSpacing = new Vector3(4f, 0f, 0f);
            var all = new List<GltfDebugLine>();
            GltfInspection.AddWireframe(all, mesh, Matrix.Identity, Color.Cyan);
            Assert.Equal(10, all.Count, "two copies give ten edges");

            var copyOne = new List<GltfDebugLine>();
            GltfInspection.AddWireframe(copyOne, mesh, Matrix.Identity, Color.Cyan, oneCopy: 1);
            Assert.Equal(5, copyOne.Count, "one copy gives five edges");
            Assert.True(copyOne.Min(l => MathF.Min(l.A.X, l.B.X)) >= 3f - 1e-3f, "copy 1 edges start at x=3");
        }

        private static void VertexCrosses()
        {
            (_, RuntimeMesh mesh, _) = MakeQuad();
            var lines = new List<GltfDebugLine>();
            GltfInspection.AddVertices(lines, mesh, Matrix.Identity, 0.05f, Color.Orange);
            Assert.Equal(12, lines.Count, "four vertices times three cross lines");
            Assert.True(lines[0].A == new Vector3(-1.05f, -1f, 0f) && lines[0].B == new Vector3(-0.95f, -1f, 0f),
                "small X cross at the first vertex");
        }

        private static void NormalsAndTangents()
        {
            (_, RuntimeMesh mesh, _) = MakeQuad();
            var normals = new List<GltfDebugLine>();
            GltfInspection.AddNormals(normals, mesh, Matrix.Identity, 0.25f, Color.Blue);
            Assert.Equal(4, normals.Count, "one normal line per vertex");
            foreach (GltfDebugLine line in normals)
            {
                Assert.True(line.B == line.A + new Vector3(0f, 0f, 0.25f), "normal line follows +Z");
            }

            var tangents = new List<GltfDebugLine>();
            GltfInspection.AddTangents(tangents, mesh, Matrix.Identity, 0.5f, Color.Lime);
            Assert.Equal(4, tangents.Count, "one tangent line per vertex");
            foreach (GltfDebugLine line in tangents)
            {
                Assert.True(line.B == line.A + new Vector3(0.5f, 0f, 0f), "tangent line follows +X");
            }

            var zeroModel = new RuntimeModel("zero");
            var node = new RuntimeNode { Name = "n" };
            node.UpdateLocalTransform();
            zeroModel.AddNode(node);
            var zeroMesh = new RuntimeMesh
            {
                Name = "zero", MeshNode = node, TechniqueName = "ColorBaseNormEmissive",
                Vertices = new[] { MakeVertex(0f, 0f, 0f) }, Indices = new[] { 0, 0, 0 }
            };
            zeroModel.AddMesh(zeroMesh);
            var zeroLines = new List<GltfDebugLine>();
            GltfInspection.AddNormals(zeroLines, zeroMesh, Matrix.Identity, 0.1f, Color.Blue);
            Assert.Equal(0, zeroLines.Count, "zero normal draws no line");
        }

        private static (RuntimeModel Model, RuntimeNode Root, RuntimeNode Leaf) MakeSkeleton()
        {
            var model = new RuntimeModel("skeleton");
            var root = new RuntimeNode { Name = "root", IsJoint = true };
            root.UpdateLocalTransform();
            var mid = new RuntimeNode { Name = "mid", Parent = root, Translation = new Vector3(0f, 1f, 0f) };
            mid.UpdateLocalTransform();
            var leaf = new RuntimeNode { Name = "leaf", IsJoint = true, Parent = mid, Translation = new Vector3(0f, 1f, 0f) };
            leaf.UpdateLocalTransform();

            root.Children.Add(mid);
            mid.Children.Add(leaf);
            model.AddNode(root);
            model.AddNode(mid);
            model.AddNode(leaf);
            model.UpdateWorldTransforms();
            return (model, root, leaf);
        }

        private static void SkeletonLines()
        {
            (RuntimeModel model, _, RuntimeNode leaf) = MakeSkeleton();
            Assert.True(leaf.WorldTransform.Translation == new Vector3(0f, 2f, 0f), "leaf world at y=2");

            var lines = new List<GltfDebugLine>();
            GltfInspection.AddSkeleton(lines, model, Matrix.Identity, Color.Magenta);
            Assert.Equal(1, lines.Count, "leaf connects to the nearest joint ancestor (root), mid is skipped");
            Assert.True(lines[0].A == new Vector3(0f, 2f, 0f) && lines[0].B == Vector3.Zero,
                "line runs from leaf joint to root joint");

            var joints = new List<GltfDebugLine>();
            GltfInspection.AddJoints(joints, model, Matrix.Identity, 0.05f, Color.Yellow);
            Assert.Equal(6, joints.Count, "two joints times three cross lines");

            var placed = new List<GltfDebugLine>();
            var actor = new GltfActor(model).Position(2f, 0f, 0f);
            GltfInspection.AddSkeleton(placed, model, actor.World, Color.Magenta);
            Assert.True(placed[0].A == new Vector3(2f, 2f, 0f) && placed[0].B == new Vector3(2f, 0f, 0f),
                "skeleton follows the actor world transform");
        }

        private static void MorphLines()
        {
            (RuntimeModel model, RuntimeMesh mesh, _) = MakeQuad();
            mesh.MorphTargets = new List<RuntimeMorphTarget>
            {
                new RuntimeMorphTarget { Name = "up", Positions = new[] { Vector3.Zero } }
            };
            mesh.MorphBaseVertices = (VertexPositionColorNormalTextureTangentWeights[])mesh.Vertices.Clone();
            mesh.MorphWeights = new[] { 1f };
            mesh.Vertices[1].Position = new Vector3(1f, -0.5f, 0f);

            var lines = new List<GltfDebugLine>();
            GltfInspection.AddMorphs(lines, mesh, Matrix.Identity, Color.Red);
            Assert.Equal(1, lines.Count, "only the moved vertex gets a line");
            Assert.True(lines[0].A == new Vector3(1f, -1f, 0f), "line starts at the base position");
            Assert.True(lines[0].B == new Vector3(1f, -0.5f, 0f), "line ends at the morphed position");

            var placed = new List<GltfDebugLine>();
            Matrix world = Matrix.CreateTranslation(0f, 0f, 3f);
            GltfInspection.AddMorphs(placed, mesh, world, Color.Red);
            Assert.True(placed[0].A == new Vector3(1f, -1f, 3f) && placed[0].B == new Vector3(1f, -0.5f, 3f),
                "morph lines follow the world transform");

            List<GltfDebugLine> built = GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Morphs = true });
            Assert.Equal(1, built.Count, "Build with Morphs includes the moved vertex");
        }

        private static void BuildOptions()
        {
            (RuntimeModel model, _, _) = MakeQuad();

            Assert.Equal(0, GltfInspection.Build(model, Matrix.Identity, new GltfInspectionOptions()).Count,
                "every layer off gives no lines");
            Assert.Equal(3, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Axes = true }).Count, "axes give 3 lines");
            Assert.Equal(5, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Wireframe = true }).Count, "wireframe gives 5 lines");
            Assert.Equal(12, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Bounds = true }).Count, "mesh bounds give 12 lines");
            Assert.Equal(12, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { ObjectBounds = true }).Count, "object bounds give 12 lines");
            Assert.Equal(3, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Origins = true }).Count, "one mesh origin gives 3 cross lines");
            Assert.Equal(17, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { ObjectBounds = true, Wireframe = true }).Count,
                "object bounds plus wireframe give 17 lines");
            Assert.Equal(12, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Vertices = true }).Count, "vertices give 12 cross lines");
            Assert.Equal(4, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Normals = true }).Count, "normals give 4 lines");
            Assert.Equal(4, GltfInspection.Build(model, Matrix.Identity,
                new GltfInspectionOptions { Tangents = true }).Count, "tangents give 4 lines");
        }

        private static void SelectionHighlight()
        {
            (RuntimeModel model, _, _) = MakeQuad();
            GltfPickHit hit = GltfPicker.Pick(model, new Ray(new Vector3(0.5f, 0.2f, 3f), new Vector3(0f, 0f, -1f)));
            Assert.NotNull(hit, "quad is hit");

            var options = new GltfInspectionOptions { SelectionColor = Color.Lime };
            List<GltfDebugLine> lines = GltfInspection.BuildSelection(hit, options);
            Assert.Equal(17, lines.Count, "selection is 12 bounds lines plus 5 wireframe lines");
            Assert.True(lines.All(l => l.Color == Color.Lime), "every selection line uses the selection color");

            mesh_InstanceSelection();
        }

        private static void mesh_InstanceSelection()
        {
            (RuntimeModel model, RuntimeMesh mesh, _) = MakeQuad();
            mesh.InstanceCount = 2;
            mesh.InstanceSpacing = new Vector3(4f, 0f, 0f);
            GltfPickHit hit = GltfPicker.Pick(model, new Ray(new Vector3(4.5f, 0.2f, 3f), new Vector3(0f, 0f, -1f)));
            Assert.NotNull(hit, "second copy is hit");
            Assert.Equal(1, hit.InstanceIndex, "hit is on copy 1");

            List<GltfDebugLine> lines = GltfInspection.BuildSelection(hit);
            Assert.Equal(17, lines.Count, "one copy highlighted");
            Assert.True(lines.Min(l => MathF.Min(l.A.X, l.B.X)) >= 3f - 1e-3f,
                "highlight covers only the hit copy at x in [3, 5]");
            Assert.True(GltfInspection.BuildSelection((GltfPickHit)null).Count == 0, "null hit gives no lines");
        }

        private static void SelectionActor()
        {
            (RuntimeModel model, _, _) = MakeQuad();
            var actor = new GltfActor(model).Position(5f, 0f, 0f);
            List<GltfDebugLine> lines = GltfInspection.BuildSelection(actor,
                new GltfInspectionOptions { SelectionColor = Color.Lime });
            Assert.Equal(12, lines.Count, "actor selection is the object bounds box");
            Assert.True(lines.All(l => l.Color == Color.Lime), "selection color");
            Assert.True(lines.Max(l => MathF.Max(l.A.X, l.B.X)) >= 5f + 1f - 1e-3f, "box follows the actor position");
        }

        private static void ReportHierarchy()
        {
            var model = new RuntimeModel("hierarchy");
            var root = new RuntimeNode { Name = "Root" };
            root.UpdateLocalTransform();
            var child = new RuntimeNode
            {
                Name = "Child", Parent = root, Translation = new Vector3(1f, 0f, 0f),
                HasMesh = true, MeshIndex = 0, IsJoint = true, IsVisible = false
            };
            child.UpdateLocalTransform();
            root.Children.Add(child);
            model.AddNode(root);
            model.AddNode(child);
            model.SetRootNodes(new List<int> { 0 });

            List<string> lines = GltfInspectionReport.Hierarchy(model);
            Assert.Equal(2, lines.Count, "two nodes in the tree");
            Assert.Equal("0 'Root'", lines[0], "root line");
            Assert.Equal("  1 'Child' mesh=0 joint hidden", lines[1], "child line with depth and flags");
            Assert.Equal(0, GltfInspectionReport.Hierarchy(null).Count, "null model gives no lines");
        }

        private static void ReportDetails()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            mesh.MaterialIndex = 3;
            mesh.MaterialName = "MatA";
            mesh.IsDoubleSided = true;
            mesh.MorphTargets = new List<RuntimeMorphTarget>
            {
                new RuntimeMorphTarget { Name = "a" },
                new RuntimeMorphTarget { Name = "b" }
            };
            mesh.MorphWeights = new[] { 0.5f, 0.25f };
            model.AddAnimation(new RuntimeAnimation { Name = "Idle", StartTime = 0f, Duration = 1.5f });
            model.AddSkin(new RuntimeSkin { Name = "SkinA", Joints = new List<RuntimeNode> { node } });

            List<string> meshes = GltfInspectionReport.Meshes(model);
            Assert.Equal(1, meshes.Count, "one mesh line");
            Assert.True(meshes[0].Contains("Mesh[0] 'quad'"), "mesh name and index");
            Assert.True(meshes[0].Contains("vertices=4 triangles=2"), "vertex and triangle counts");
            Assert.True(meshes[0].Contains("instances=1"), "instance count");
            Assert.True(meshes[0].Contains("morphs=2 weights=[0.50,0.25]"), "morph count and weights");

            List<string> materials = GltfInspectionReport.Materials(model);
            Assert.Equal(1, materials.Count, "one material line");
            Assert.True(materials[0].Contains("material[3] 'MatA'"), "material index and name");
            Assert.True(materials[0].Contains("double-sided"), "double-sided flag");
            Assert.True(materials[0].Contains("baseColor=-"), "empty texture slot shows a dash");
            Assert.True(materials[0].Contains("normal=- "), "normal slot shows a dash");

            Assert.Equal(0, GltfInspectionReport.Textures(model).Count, "hand-built model has no texture entries");

            List<string> animation = GltfInspectionReport.Animation(model);
            Assert.True(animation.Any(l => l.Contains("Clip[0] 'Idle'") && l.Contains("duration=1.50s")),
                "clip line with duration");
            Assert.True(animation.Any(l => l.Contains("morph weights [0.50,0.25]")), "morph weight line");
            Assert.True(animation.Any(l => l == "Skin[0] 'SkinA' joints=1"), "skin line");
            Assert.True(animation[0].StartsWith("Current clip["), "current clip line first");

            var empty = new RuntimeModel("empty");
            List<string> none = GltfInspectionReport.Animation(empty);
            Assert.True(none.Count == 1 && none[0] == "No animations", "no animations line");
        }
    }
}
