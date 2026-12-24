using System;
using System.Collections.Generic;
using System.Linq;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 5 tests: camera projection, screen/world conversion, free camera and ray
    // picking. CPU only: no GraphicsDevice is made. Camera matrices come from the
    // camera classes and the viewport is a plain struct.
    internal static class CameraPickingTests
    {
        public static void RunAll()
        {
            Console.WriteLine();
            Console.WriteLine("Phase 5 camera and picking tests (CPU only, no GPU):");

            Harness.Run("Camera_Default_TargetProjectsToViewportCenter", DefaultCameraTargetAtCenter);
            Harness.Run("Camera_Default_Orthographic_LinearInDepth", DefaultCameraOrthographicLinear);
            Harness.Run("Camera_Math_WorldScreenRoundTrip_Perspective", WorldScreenRoundTripPerspective);
            Harness.Run("Camera_Math_WorldScreenRoundTrip_Orthographic", WorldScreenRoundTripOrthographic);
            Harness.Run("Camera_Math_PointBehindCamera_NotProjected", PointBehindCameraNotProjected);
            Harness.Run("Camera_Math_ScreenCenterRay_MatchesForward", ScreenCenterRayMatchesForward);
            Harness.Run("Camera_Free_MoveFollowsViewAxes", FreeCameraMoveFollowsViewAxes);
            Harness.Run("Camera_Free_LookTurnsAndClampsPitch", FreeCameraLookTurnsAndClamps);
            Harness.Run("Camera_Free_FrameCentersBoxAndFits", FreeCameraFrameCentersBox);
            Harness.Run("Camera_Free_OrthographicZoomChangesHeight", FreeCameraOrthographicZoom);
            Harness.Run("Camera_Free_ToggleProjection", FreeCameraToggleProjection);
            Harness.Run("Camera_Default_MoveAndProjectionToggle", DefaultCameraMoveAndProjectionToggle);
            Harness.Run("Pick_Model_RayHitsQuad_ReturnsTriangleAndPoint", PickQuadTriangle);
            Harness.Run("Pick_Model_RayMiss_ReturnsNull", PickMissReturnsNull);
            Harness.Run("Pick_Model_MeshBoundsLargerThanGeometry", PickBoundsVsTriangle);
            Harness.Run("Pick_Actor_TranslatedRotatedScaled", PickTransformedActor);
            Harness.Run("Pick_Model_InstancedMesh_ReturnsInstanceIndex", PickInstancedMesh);
            Harness.Run("Pick_Actors_SameModel_PicksNearestActor", PickNearestActor);
            Harness.Run("Pick_Model_HiddenSkipped_UnlessIncludeHidden", PickHiddenOption);
            Harness.Run("Pick_Actors_ActorFilter_Excludes", PickActorFilter);
            Harness.Run("Pick_Model_BoundsOnly_NoTriangleLevel", PickBoundsOnly);
            Harness.Run("Pick_Model_SkinnedMesh_UsesActorWorld", PickSkinnedMesh);
            Harness.Run("Pick_CameraCenterScreen_RayHitsQuad", PickFromCameraScreen);
            Harness.Run("Pick_TriangleTree_MatchesBruteForceAndCaches", PickTriangleTreeMatchesAndCaches);
        }

        // ---- camera ------------------------------------------------------------------------

        private static readonly Viewport View = new Viewport(0, 0, 200, 100);

        private static void DefaultCameraTargetAtCenter()
        {
            var camera = new GltfDefaultCamera { Target = Vector3.Zero, Distance = 5f };
            Matrix view = camera.GetView();

            foreach (GltfProjectionMode mode in new[] { GltfProjectionMode.Perspective, GltfProjectionMode.Orthographic })
            {
                camera.ProjectionMode = mode;
                Matrix projection = camera.GetProjection(View.AspectRatio);
                bool ok = GltfCameraMath.TryWorldToScreen(Vector3.Zero, view, projection, View,
                    out Vector2 screen, out _);
                Assert.True(ok, $"{mode}: target must project");
                Assert.Close(100f, screen.X, 1e-3f, $"{mode}: center X");
                Assert.Close(50f, screen.Y, 1e-3f, $"{mode}: center Y");
            }
        }

        private static void DefaultCameraOrthographicLinear()
        {
            var camera = new GltfDefaultCamera { Target = Vector3.Zero, Distance = 5f };
            Matrix view = camera.GetView();

            camera.ProjectionMode = GltfProjectionMode.Perspective;
            Matrix perspective = camera.GetProjection(View.AspectRatio);
            GltfCameraMath.TryWorldToScreen(new Vector3(0f, 1f, 0f), view, perspective, View, out Vector2 perspNear, out _);
            GltfCameraMath.TryWorldToScreen(new Vector3(0f, 1f, 2f), view, perspective, View, out Vector2 perspFar, out _);
            float atZero = MathF.Abs(perspNear.Y - 50f);
            float atTwo = MathF.Abs(perspFar.Y - 50f);
            Assert.True(atTwo > atZero * 1.2f,
                "perspective: a point nearer the camera (z=2) covers more screen height");

            camera.ProjectionMode = GltfProjectionMode.Orthographic;
            Matrix ortho = camera.GetProjection(View.AspectRatio);
            GltfCameraMath.TryWorldToScreen(new Vector3(0f, 1f, 0f), view, ortho, View, out Vector2 orthoNear, out _);
            GltfCameraMath.TryWorldToScreen(new Vector3(0f, 1f, 2f), view, ortho, View, out Vector2 orthoFar, out _);
            Assert.Close(MathF.Abs(orthoNear.Y - 50f), MathF.Abs(orthoFar.Y - 50f), 1e-3f,
                "orthographic: depth does not change screen size");

            Matrix perspMatrix = perspective;
            Matrix orthoMatrix = ortho;
            Assert.True(!perspMatrix.Equals(orthoMatrix), "the two modes make different projection matrices");
        }

        private static void WorldScreenRoundTripPerspective()
        {
            var camera = new GltfFreeCamera { Position = new Vector3(0f, 0f, 5f), FieldOfView = MathF.PI / 4f };
            Matrix view = camera.GetView();
            Matrix projection = camera.GetProjection(View.AspectRatio);
            var world = new Vector3(0.4f, 0.3f, -0.2f);

            bool ok = GltfCameraMath.TryWorldToScreen(world, view, projection, View,
                out Vector2 screen, out float depth);
            Assert.True(ok, "point in front of camera projects");
            Assert.True(depth > 0f && depth < 1f, "depth in range");
            Vector3 back = GltfCameraMath.ScreenToWorld(screen, view, projection, View, depth);
            Assert.Close(world.X, back.X, 1e-3f, "round trip X");
            Assert.Close(world.Y, back.Y, 1e-3f, "round trip Y");
            Assert.Close(world.Z, back.Z, 1e-3f, "round trip Z");
        }

        private static void WorldScreenRoundTripOrthographic()
        {
            var camera = new GltfFreeCamera
            {
                Position = new Vector3(1f, -2f, 4f),
                ProjectionMode = GltfProjectionMode.Orthographic,
                OrthographicHeight = 4f
            };
            Matrix view = camera.GetView();
            Matrix projection = camera.GetProjection(View.AspectRatio);
            var world = new Vector3(0.6f, -1.5f, 0.4f);

            bool ok = GltfCameraMath.TryWorldToScreen(world, view, projection, View,
                out Vector2 screen, out float depth);
            Assert.True(ok, "point in front of orthographic camera projects");
            Vector3 back = GltfCameraMath.ScreenToWorld(screen, view, projection, View, depth);
            Assert.Close(world.X, back.X, 1e-3f, "round trip X");
            Assert.Close(world.Y, back.Y, 1e-3f, "round trip Y");
            Assert.Close(world.Z, back.Z, 1e-3f, "round trip Z");
        }

        private static void PointBehindCameraNotProjected()
        {
            var camera = new GltfFreeCamera { Position = new Vector3(0f, 0f, 5f) };
            Matrix view = camera.GetView();
            Matrix projection = camera.GetProjection(View.AspectRatio);

            bool ok = GltfCameraMath.TryWorldToScreen(new Vector3(0f, 0f, 10f), view, projection, View,
                out _, out _);
            Assert.True(!ok, "a point behind the camera has no screen position");
        }

        private static void ScreenCenterRayMatchesForward()
        {
            var camera = new GltfFreeCamera { Position = new Vector3(0f, 0f, 5f) };
            Matrix view = camera.GetView();
            Matrix projection = camera.GetProjection(View.AspectRatio);

            Ray ray = GltfCameraMath.ScreenPointToRay(new Vector2(100f, 50f), view, projection, View);
            Vector3 forward = camera.Forward;
            Assert.Close(forward.X, ray.Direction.X, 1e-3f, "direction X");
            Assert.Close(forward.Y, ray.Direction.Y, 1e-3f, "direction Y");
            Assert.Close(forward.Z, ray.Direction.Z, 1e-3f, "direction Z");
            Assert.Close(1f, ray.Direction.Length(), 1e-4f, "direction is unit length");
            Assert.True(ray.Position.Z < 5f, "ray starts on the near plane in front of the camera");
        }

        private static void FreeCameraMoveFollowsViewAxes()
        {
            var camera = new GltfFreeCamera();
            Vector3 forward = camera.Forward;
            Vector3 right = camera.Right;
            Vector3 up = camera.Up;
            Assert.Close(0f, forward.X, 1e-5f, "forward X at yaw 0");
            Assert.Close(-1f, forward.Z, 1e-5f, "forward Z at yaw 0");
            Assert.Close(1f, right.X, 1e-5f, "right X at yaw 0");
            Assert.Close(1f, up.Y, 1e-5f, "up Y at yaw 0");

            camera.Move(2f, 0f, 0f);
            Assert.Close(2f, camera.Position.X, 1e-4f, "strafe right moves +X");
            camera.Move(0f, 1f, 3f);
            Assert.Close(2f, camera.Position.X, 1e-4f, "X unchanged");
            Assert.Close(1f, camera.Position.Y, 1e-4f, "move up moves +Y");
            Assert.Close(-3f, camera.Position.Z, 1e-4f, "move forward moves -Z");

            // Turn right by a quarter turn: forward becomes +X.
            camera.Look(MathF.PI / 2f / camera.LookSensitivity, 0f);
            Vector3 turned = camera.Forward;
            Assert.Close(1f, turned.X, 1e-3f, "turn right faces +X");
            Assert.Close(0f, turned.Z, 1e-3f, "turn right clears Z");
        }

        private static void FreeCameraLookTurnsAndClamps()
        {
            var camera = new GltfFreeCamera();
            float yaw = camera.Yaw;
            camera.Look(50f, 0f);
            Assert.True(camera.Yaw < yaw, "mouse right turns yaw down (view turns right)");
            Assert.True(camera.Forward.X > 0f, "forward moves toward +X");

            camera.Look(0f, 100000f);
            Assert.Close(1.5f, camera.Pitch, 1e-4f, "pitch clamps at +1.5");
            Assert.True(camera.Forward.Y < 0f, "positive pitch looks down");

            camera.Look(0f, -200000f);
            Assert.Close(-1.5f, camera.Pitch, 1e-4f, "pitch clamps at -1.5");
            Assert.True(camera.Forward.Y > 0f, "negative pitch looks up");
        }

        private static void FreeCameraFrameCentersBox()
        {
            var camera = new GltfFreeCamera { Position = new Vector3(9f, 9f, 9f) };
            var box = new BoundingBox(new Vector3(-1f), new Vector3(1f));
            camera.Frame(box, View.AspectRatio);

            Matrix view = camera.GetView();
            Matrix projection = camera.GetProjection(View.AspectRatio);
            bool ok = GltfCameraMath.TryWorldToScreen(Vector3.Zero, view, projection, View,
                out Vector2 screen, out _);
            Assert.True(ok, "box center projects");
            Assert.Close(100f, screen.X, 0.5f, "center X");
            Assert.Close(50f, screen.Y, 0.5f, "center Y");

            // Corners stay inside the frame.
            foreach (Vector3 corner in new[]
                     {
                         new Vector3(1f, 1f, 1f), new Vector3(-1f, -1f, -1f),
                         new Vector3(1f, -1f, 1f), new Vector3(-1f, 1f, -1f)
                     })
            {
                Assert.True(GltfCameraMath.TryWorldToScreen(corner, view, projection, View, out Vector2 cornerScreen, out _),
                    "corner projects");
                Assert.True(cornerScreen.X > 0f && cornerScreen.X < 200f &&
                            cornerScreen.Y > 0f && cornerScreen.Y < 100f, "corner inside the frame");
            }

            // Direction is kept.
            Assert.Close(0f, camera.Yaw, 1e-6f, "frame keeps yaw");
            Assert.Close(0f, camera.Pitch, 1e-6f, "frame keeps pitch");
        }

        private static void FreeCameraOrthographicZoom()
        {
            var camera = new GltfFreeCamera { ProjectionMode = GltfProjectionMode.Orthographic, OrthographicHeight = 4f };
            camera.Zoom(240f);
            Assert.True(camera.OrthographicHeight < 4f && camera.OrthographicHeight > 0f, "positive wheel zooms in");
            float zoomedIn = camera.OrthographicHeight;
            camera.Zoom(-240f);
            Assert.Close(4f, camera.OrthographicHeight, 1e-3f, "opposite wheel returns to the start height");
            camera.Zoom(1000000f);
            Assert.Close(camera.MinOrthographicHeight, camera.OrthographicHeight, 1e-5f, "height clamps at minimum");

            var perspective = new GltfFreeCamera();
            float fov = perspective.FieldOfView;
            perspective.Zoom(240f);
            Assert.True(perspective.FieldOfView < fov, "positive wheel narrows perspective field of view");

            var orthoCamera = new GltfFreeCamera { ProjectionMode = GltfProjectionMode.Orthographic, OrthographicHeight = 4f };
            Matrix ortho = orthoCamera.GetProjection(1f);
            var perspCamera = new GltfFreeCamera { Position = new Vector3(0f, 0f, 5f) };
            Matrix persp = perspCamera.GetProjection(1f);
            Assert.True(!ortho.Equals(persp), "projection modes give different matrices");

            Matrix view = orthoCamera.GetView();
            GltfCameraMath.TryWorldToScreen(new Vector3(0f, 1f, 0f), view, ortho, View, out Vector2 a, out _);
            GltfCameraMath.TryWorldToScreen(new Vector3(0f, 1f, 2f), view, ortho, View, out Vector2 b, out _);
            Assert.Close(MathF.Abs(a.Y - 50f), MathF.Abs(b.Y - 50f), 1e-3f, "orthographic size stays constant with depth");
        }

        // ---- picking -----------------------------------------------------------------------

        private static VertexPositionColorNormalTextureTangentWeights Vertex(float x, float y, float z)
        {
            return new VertexPositionColorNormalTextureTangentWeights
            {
                Position = new Vector3(x, y, z),
                Normal = Vector3.UnitZ
            };
        }

        private static (RuntimeModel Model, RuntimeMesh Mesh, RuntimeNode Node) MakeQuad()
        {
            var model = new RuntimeModel("pick-quad");
            var node = new RuntimeNode { Name = "quad" };
            node.UpdateLocalTransform();
            model.AddNode(node);

            var mesh = new RuntimeMesh
            {
                Name = "quad",
                MeshNode = node,
                TechniqueName = "ColorBaseNormEmissive"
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

        private static Ray DownRay(float x, float y, float z = 3f) =>
            new Ray(new Vector3(x, y, z), new Vector3(0f, 0f, -1f));

        private static void PickTriangleTreeMatchesAndCaches()
        {
            Assert.True(GltfTriangleTree.Build(new[] { new Vector3(0f, 0f, 0f) }, new[] { 0, 1, 9 }).IsEmpty,
                "invalid indices give an empty tree");

            // A wavy grid of 8x8 cells: 128 triangles, so the tree has several levels.
            const int cells = 8;
            var vertices = new List<VertexPositionColorNormalTextureTangentWeights>();
            var indices = new List<int>();
            for (int y = 0; y <= cells; y++)
            {
                for (int x = 0; x <= cells; x++)
                {
                    float z = MathF.Sin(x * 0.7f) * MathF.Cos(y * 0.6f) * 0.5f;
                    vertices.Add(Vertex(x - cells * 0.5f, y - cells * 0.5f, z));
                }
            }

            for (int y = 0; y < cells; y++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int a = y * (cells + 1) + x;
                    int b = a + 1;
                    int c = a + cells + 1;
                    int d = c + 1;
                    indices.AddRange(new[] { a, b, c, b, d, c });
                }
            }

            var model = new RuntimeModel("pick-grid");
            var node = new RuntimeNode { Name = "grid" };
            node.UpdateLocalTransform();
            model.AddNode(node);
            var mesh = new RuntimeMesh
            {
                Name = "grid",
                MeshNode = node,
                TechniqueName = "ColorBaseNormEmissive",
                Vertices = vertices.ToArray(),
                Indices = indices.ToArray()
            };
            model.AddMesh(mesh);
            model.UpdateWorldTransforms();

            Matrix world = node.WorldTransform;
            var random = new Random(7);
            int hits = 0;
            for (int i = 0; i < 60; i++)
            {
                float px = (float)(random.NextDouble() * cells) - cells * 0.5f;
                float py = (float)(random.NextDouble() * cells) - cells * 0.5f;
                Ray ray = DownRay(px, py, 5f);
                GltfPickHit hit = GltfPicker.Pick(model, ray);

                int bestTriangle = -1;
                float bestDistance = float.MaxValue;
                Vector3[] worldPositions = new Vector3[mesh.Vertices.Length];
                for (int v = 0; v < mesh.Vertices.Length; v++)
                    worldPositions[v] = Vector3.Transform(mesh.Vertices[v].Position, world);
                for (int t = 0; t + 2 < mesh.Indices.Length; t += 3)
                {
                    if (GltfPicker.RayHitsTriangle(ray, worldPositions[mesh.Indices[t]],
                            worldPositions[mesh.Indices[t + 1]], worldPositions[mesh.Indices[t + 2]], out float d) &&
                        d < bestDistance)
                    {
                        bestDistance = d;
                        bestTriangle = t / 3;
                    }
                }

                if (bestTriangle < 0)
                {
                    Assert.True(hit == null, "ray outside every triangle must miss");
                    continue;
                }

                hits++;
                Assert.NotNull(hit, "tree finds a hit the brute force found");
                Assert.Equal(bestTriangle, hit.TriangleIndex, "tree returns the nearest triangle");
                Assert.Close(bestDistance, hit.Distance, 1e-4f, "tree returns the brute force distance");
            }
            Assert.True(hits > 20, "the sampled rays hit the grid");
            Assert.Equal(1, model.PickTreeBuilds, "repeated picks reuse one cached tree");

            node.Translation = new Vector3(2f, 0f, 0f);
            model.UpdateWorldTransforms();
            Assert.NotNull(GltfPicker.Pick(model, DownRay(2f, 0f, 5f)), "moved mesh is still picked");
            Assert.Equal(2, model.PickTreeBuilds, "a moved mesh copy rebuilds its tree");

            // Morph changes bump the mesh geometry version and rebuild the cache.
            mesh.MorphTargets = new List<RuntimeMorphTarget>
            {
                new RuntimeMorphTarget
                {
                    Positions = Enumerable.Repeat(new Vector3(0f, 0f, 0f), mesh.Vertices.Length).ToArray(),
                    Normals = Enumerable.Repeat(new Vector3(0f, 0f, 1f), mesh.Vertices.Length).ToArray()
                }
            };
            mesh.MorphBaseVertices = (VertexPositionColorNormalTextureTangentWeights[])mesh.Vertices.Clone();
            mesh.MorphWeights = new[] { 1f };
            mesh.MorphDirty = true;
            model.UpdateWorldTransforms();
            Assert.NotNull(GltfPicker.Pick(model, DownRay(2f, 0f, 5f)), "morphed mesh is still picked");
            Assert.Equal(3, model.PickTreeBuilds, "a morphed mesh rebuilds its tree");
        }

        private static void DefaultCameraMoveAndProjectionToggle()
        {
            var camera = new GltfDefaultCamera { Target = Vector3.Zero, Distance = 5f };
            camera.Move(0f, 0f, 0.625f);
            Assert.True(camera.Target.Z < -0.5f && MathF.Abs(camera.Target.X) < 1e-5f,
                "forward move shifts the orbit target along -Z");
            camera.Target = Vector3.Zero;
            camera.Move(0.5f, 0f, 0f);
            Assert.Close(0.5f, camera.Target.X, 1e-5f, "right move shifts the orbit target along +X");
            camera.Target = Vector3.Zero;
            camera.Move(0.2f, 0.3f, -0.4f);
            Assert.Close(0.2f, camera.Target.X, 1e-5f, "combined move X");
            Assert.Close(0.3f, camera.Target.Y, 1e-5f, "combined move Y");
            Assert.Close(0.4f, camera.Target.Z, 1e-5f, "combined move Z");

            camera.ToggleProjection();
            Assert.True(camera.ProjectionMode == GltfProjectionMode.Orthographic,
                "toggle switches the default camera to orthographic");
            camera.ToggleProjection();
            Assert.True(camera.ProjectionMode == GltfProjectionMode.Perspective,
                "second toggle returns the default camera to perspective");
        }

        private static void FreeCameraToggleProjection()
        {
            var camera = new GltfFreeCamera();
            camera.ToggleProjection();
            Assert.True(camera.ProjectionMode == GltfProjectionMode.Orthographic,
                "toggle switches the free camera to orthographic");
            camera.ToggleProjection();
            Assert.True(camera.ProjectionMode == GltfProjectionMode.Perspective,
                "second toggle returns the free camera to perspective");
        }

        private static void PickQuadTriangle()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();

            GltfPickHit first = GltfPicker.Pick(model, DownRay(0.5f, 0.25f));
            Assert.NotNull(first, "ray inside triangle 0 hits");
            Assert.True(ReferenceEquals(model, first.Model), "hit names the model");
            Assert.True(ReferenceEquals(mesh, first.Mesh), "hit names the mesh");
            Assert.Equal(0, first.MeshIndex, "mesh index");
            Assert.Equal(0, first.InstanceIndex, "instance index");
            Assert.Equal(0, first.TriangleIndex, "triangle 0 is the lower-right half");
            Assert.Close(3f, first.Distance, 1e-3f, "distance along the unit ray");
            Assert.Close(0.5f, first.Position.X, 1e-3f, "hit X");
            Assert.Close(0.25f, first.Position.Y, 1e-3f, "hit Y");
            Assert.Close(0f, first.Position.Z, 1e-3f, "hit Z");
            Assert.True(ReferenceEquals(node, first.Node), "hit names the node");
            Assert.Equal(-1, first.DocumentMeshId, "hand-built mesh has no document id");

            GltfPickHit second = GltfPicker.Pick(model, DownRay(-0.5f, 0.25f));
            Assert.NotNull(second, "ray inside triangle 1 hits");
            Assert.Equal(1, second.TriangleIndex, "triangle 1 is the upper-left half");
            Assert.Close(-0.5f, second.Position.X, 1e-3f, "second hit X");
        }

        private static void PickMissReturnsNull()
        {
            (RuntimeModel model, _, _) = MakeQuad();
            Assert.True(GltfPicker.Pick(model, DownRay(3f, 3f)) == null, "ray outside the quad misses");
            Assert.True(GltfPicker.Pick(model, new Ray(new Vector3(0.5f, 0.25f, 3f), Vector3.UnitZ)) == null,
                "ray pointing away misses");
            Assert.True(GltfPicker.Pick(new RuntimeModel("empty"), DownRay(0f, 0f)) == null, "empty model misses");
            Assert.True(GltfPicker.Pick(model, new Ray(Vector3.Zero, Vector3.Zero)) == null, "zero direction misses");
        }

        private static void PickBoundsVsTriangle()
        {
            var model = new RuntimeModel("pick-tri");
            var node = new RuntimeNode { Name = "tri" };
            node.UpdateLocalTransform();
            model.AddNode(node);
            var mesh = new RuntimeMesh { Name = "tri", MeshNode = node, TechniqueName = "ColorBaseNormEmissive" };
            // One triangle in the lower-left half of a larger bounds box (unused vertex 3).
            mesh.Vertices = new[]
            {
                Vertex(0f, 0f, 0f),
                Vertex(1f, 0f, 0f),
                Vertex(0f, 1f, 0f),
                Vertex(1f, 1f, 0f)
            };
            mesh.Indices = new[] { 0, 1, 2 };
            model.AddMesh(mesh);
            model.UpdateWorldTransforms();

            Assert.True(GltfPicker.Pick(model, DownRay(0.8f, 0.8f)) == null,
                "ray in the bounds box but outside the triangle misses by triangle");

            GltfPickHit bounds = GltfPicker.Pick(model, DownRay(0.8f, 0.8f),
                new GltfPickOptions { TestTriangles = false });
            Assert.NotNull(bounds, "bounds-only pick hits the box");
            Assert.True(bounds.IsBoundsHit, "hit is flagged as a bounds hit");
            Assert.Equal(-1, bounds.TriangleIndex, "bounds hit has no triangle index");
            Assert.Close(3f, bounds.Distance, 1e-3f, "bounds hit distance");
            Assert.Close(0.8f, bounds.Position.X, 1e-3f, "bounds entry X");

            GltfPickHit exact = GltfPicker.Pick(model, DownRay(0.2f, 0.2f));
            Assert.NotNull(exact, "ray inside the triangle hits");
            Assert.True(!exact.IsBoundsHit, "triangle hit is exact");
            Assert.Equal(0, exact.TriangleIndex, "triangle index 0");
        }

        private static void PickTransformedActor()
        {
            (RuntimeModel model, _, _) = MakeQuad();
            var actor = new GltfActor(model).Position(5f, 0f, 0f).Scale(2f);

            GltfPickHit hit = GltfPicker.Pick(actor, DownRay(6f, 0.5f));
            Assert.NotNull(hit, "scaled and translated actor is hit");
            Assert.True(ReferenceEquals(actor, hit.Actor), "hit names the actor");
            Assert.Close(6f, hit.Position.X, 1e-3f, "hit X in actor space");
            Assert.Close(0.5f, hit.Position.Y, 1e-3f, "hit Y in actor space");
            Assert.Close(3f, hit.Distance, 1e-3f, "hit distance");
            Assert.True(GltfPicker.Pick(actor, DownRay(7.5f, 0.5f)) == null,
                "outside the scaled quad misses");

            // Quarter turn about Y puts the quad in the YZ plane, facing +X.
            actor.Position(0f, 0f, 0f).Scale(1f).Rotation(MathF.PI / 2f, 0f, 0f);
            var acrossX = new Ray(new Vector3(3f, 0.5f, 0.5f), new Vector3(-1f, 0f, 0f));
            GltfPickHit rotated = GltfPicker.Pick(actor, acrossX);
            Assert.NotNull(rotated, "rotated actor is hit from the side");
            Assert.Close(0f, rotated.Position.X, 1e-3f, "rotated hit X");
            Assert.Close(0.5f, rotated.Position.Z, 1e-3f, "rotated hit Z");
            Assert.True(GltfPicker.Pick(actor, DownRay(0.5f, 0.5f)) == null,
                "edge-on quad is not hit from +Z");
        }

        private static void PickInstancedMesh()
        {
            (RuntimeModel model, RuntimeMesh mesh, _) = MakeQuad();
            mesh.InstanceCount = 2;
            mesh.InstanceSpacing = new Vector3(4f, 0f, 0f);

            GltfPickHit copy0 = GltfPicker.Pick(model, DownRay(0.5f, 0.2f));
            Assert.NotNull(copy0, "first copy is hit");
            Assert.Equal(0, copy0.InstanceIndex, "first copy index");

            GltfPickHit copy1 = GltfPicker.Pick(model, DownRay(4.5f, 0.2f));
            Assert.NotNull(copy1, "second copy is hit");
            Assert.Equal(1, copy1.InstanceIndex, "second copy index");
            Assert.Close(4.5f, copy1.Position.X, 1e-3f, "second copy hit X");
            Assert.Close(0.2f, copy1.Position.Y, 1e-3f, "second copy hit Y");
            Assert.Close(3f, copy1.Distance, 1e-3f, "second copy distance");

            Assert.True(GltfPicker.Pick(model, DownRay(2.5f, 0.2f)) == null, "gap between copies misses");
        }

        private static void PickNearestActor()
        {
            (RuntimeModel model, _, _) = MakeQuad();
            var near = new GltfActor(model).Position(0f, 0f, 2f);
            var far = new GltfActor(model);

            var actors = new List<GltfActor> { far, near };
            GltfPickHit hit = GltfPicker.Pick(actors, DownRay(0.5f, 0.2f, 5f));
            Assert.NotNull(hit, "actor list pick hits");
            Assert.True(ReferenceEquals(near, hit.Actor), "the nearer actor is picked");
            Assert.Close(3f, hit.Distance, 1e-3f, "distance to the nearer actor");
            Assert.Close(2f, hit.Position.Z, 1e-3f, "hit on the nearer actor's quad");

            var onlyFar = new List<GltfActor> { far };
            GltfPickHit farHit = GltfPicker.Pick(onlyFar, DownRay(0.5f, 0.2f, 5f));
            Assert.NotNull(farHit, "far actor alone is hit");
            Assert.Close(5f, farHit.Distance, 1e-3f, "distance to the far actor");
        }

        private static void PickHiddenOption()
        {
            (RuntimeModel model, _, RuntimeNode node) = MakeQuad();
            node.IsVisible = false;

            Assert.True(GltfPicker.Pick(model, DownRay(0.5f, 0.2f)) == null, "hidden node is skipped by default");
            GltfPickHit hidden = GltfPicker.Pick(model, DownRay(0.5f, 0.2f),
                new GltfPickOptions { IncludeHidden = true });
            Assert.NotNull(hidden, "hidden node is picked when IncludeHidden is true");

            var actor = new GltfActor(model);
            Assert.True(GltfPicker.Pick(new List<GltfActor> { actor }, DownRay(0.5f, 0.2f)) == null,
                "hidden actor mesh is skipped in actor list too");
        }

        private static void PickActorFilter()
        {
            (RuntimeModel model, _, _) = MakeQuad();
            var near = new GltfActor(model).Position(0f, 0f, 2f);
            var far = new GltfActor(model);
            var actors = new List<GltfActor> { far, near };

            GltfPickHit filtered = GltfPicker.Pick(actors, DownRay(0.5f, 0.2f, 5f),
                new GltfPickOptions { ActorFilter = a => ReferenceEquals(a, far) });
            Assert.NotNull(filtered, "filtered pick hits the allowed actor");
            Assert.True(ReferenceEquals(far, filtered.Actor), "filtered out the nearer actor");
            Assert.Close(5f, filtered.Distance, 1e-3f, "distance to the allowed actor");

            Assert.True(GltfPicker.Pick(actors, DownRay(0.5f, 0.2f, 5f),
                new GltfPickOptions { ActorFilter = _ => false }) == null, "filter that excludes all returns null");
        }

        private static void PickBoundsOnly()
        {
            (RuntimeModel model, _, _) = MakeQuad();
            GltfPickHit hit = GltfPicker.Pick(model, DownRay(0.5f, 0.2f, 3f),
                new GltfPickOptions { TestTriangles = false });
            Assert.NotNull(hit, "bounds-only pick hits the quad box");
            Assert.True(hit.IsBoundsHit, "flagged as bounds hit");
            Assert.Equal(-1, hit.TriangleIndex, "no triangle index");
            Assert.Close(3f, hit.Distance, 1e-3f, "entry distance to the box");
            Assert.Close(0.5f, hit.Position.X, 1e-3f, "entry X");
            Assert.Close(0.2f, hit.Position.Y, 1e-3f, "entry Y");
            Assert.Close(0f, hit.Position.Z, 1e-3f, "entry Z");
        }

        private static void PickSkinnedMesh()
        {
            (RuntimeModel model, RuntimeMesh mesh, RuntimeNode node) = MakeQuad();
            // A skinned draw ignores the node transform and uses the actor root plus bones.
            node.LocalTransform = Matrix.CreateTranslation(10f, 0f, 0f);
            node.WorldTransform = node.LocalTransform;
            mesh.TechniqueName = "SkinnedColorBaseNormEmissive";
            mesh.Bones.Add(new RuntimeBone { Name = "joint", NodeIndex = 0 });

            var actor = new GltfActor(model).Position(2f, 0f, 0f);
            Assert.True(mesh.IsSkinned, "mesh takes the skinned path");

            GltfPickHit hit = GltfPicker.Pick(actor, DownRay(2.5f, 0.2f));
            Assert.NotNull(hit, "skinned mesh is hit at the actor root");
            Assert.Close(2.5f, hit.Position.X, 1e-3f, "skinned hit X follows actor world");
            Assert.True(GltfPicker.Pick(actor, DownRay(12.5f, 0.2f)) == null,
                "node transform is ignored for a skinned mesh");
        }

        private static void PickFromCameraScreen()
        {
            (RuntimeModel model, _, _) = MakeQuad();
            var camera = new GltfDefaultCamera { Target = Vector3.Zero, Distance = 5f };
            Matrix view = camera.GetView();
            Matrix projection = camera.GetProjection(View.AspectRatio);

            // Viewport center looks straight at the origin, which is inside the quad.
            Ray centerRay = GltfCameraMath.ScreenPointToRay(new Vector2(100f, 50f), view, projection, View);
            GltfPickHit hit = GltfPicker.Pick(model, centerRay);
            Assert.NotNull(hit, "center screen ray hits the quad");
            Assert.Close(0f, hit.Position.X, 1e-3f, "center hit X");
            Assert.Close(0f, hit.Position.Y, 1e-3f, "center hit Y");
            Assert.Close(0f, hit.Position.Z, 1e-3f, "center hit Z");

            // A pixel up and right of center hits the upper-right area of the quad.
            Ray offRay = GltfCameraMath.ScreenPointToRay(new Vector2(115f, 40f), view, projection, View);
            GltfPickHit off = GltfPicker.Pick(model, offRay);
            Assert.NotNull(off, "off-center screen ray hits the quad");
            Assert.True(off.Position.X > 0f && off.Position.Y > 0f, "upper-right pixel hits upper-right geometry");

            // A pixel far left misses the quad.
            Ray missRay = GltfCameraMath.ScreenPointToRay(new Vector2(1f, 50f), view, projection, View);
            Assert.True(GltfPicker.Pick(model, missRay) == null, "pixel outside the quad misses");
        }
    }
}
