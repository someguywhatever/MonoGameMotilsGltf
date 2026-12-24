using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Options for GltfPicker. Defaults pick the nearest visible mesh by triangle.
    public sealed class GltfPickOptions
    {
        // True also tests nodes hidden with KHR_node_visibility.
        public bool IncludeHidden { get; set; }

        // True tests triangles and returns the exact hit point. False tests only the
        // mesh bounds and returns the entry point (TriangleIndex is -1).
        public bool TestTriangles { get; set; } = true;

        // Optional per-actor filter for selection rules. Return false to skip an actor.
        public Func<GltfActor, bool> ActorFilter { get; set; }

        // Optional per-hit filter for selection rules (for example locked meshes).
        // Return false to skip the hit and keep testing other candidates.
        public Func<GltfPickHit, bool> HitFilter { get; set; }
    }

    // What a screen rectangle selects: whole mesh copies, or mesh vertices.
    public enum GltfRegionMode
    {
        Mesh,
        Vertex
    }

    // Options for GltfPicker.PickRegion. Defaults select whole mesh copies.
    public sealed class GltfRegionOptions
    {
        // True also tests nodes hidden with KHR_node_visibility.
        public bool IncludeHidden { get; set; }

        // Optional per-actor filter. Return false to skip an actor.
        public Func<GltfActor, bool> ActorFilter { get; set; }

        // Optional per-target filter, for example locked meshes. Return false to skip
        // the target.
        public Func<GltfSelectionTarget, bool> TargetFilter { get; set; }

        public GltfRegionMode Mode { get; set; } = GltfRegionMode.Mesh;
    }

    // One pick result. It names the actor, model, mesh and node, plus the instance copy
    // and triangle when the hit is exact.
    public sealed class GltfPickHit
    {
        public GltfActor Actor { get; internal set; }
        public RuntimeModel Model { get; internal set; }
        public RuntimeMesh Mesh { get; internal set; }

        // Index in Model.Meshes.
        public int MeshIndex { get; internal set; } = -1;

        // Copy index for instanced meshes. 0 for a single mesh.
        public int InstanceIndex { get; internal set; }

        // Index of the hit triangle in Mesh.Indices (triangle number, not index number).
        // -1 when the hit came from a bounds test only.
        public int TriangleIndex { get; internal set; } = -1;

        public Vector3 Position { get; internal set; }
        public float Distance { get; internal set; }

        // Exact triangle details. Zero/-1 for a bounds-only hit.
        // Barycentric weights are X = vertex A, Y = vertex B, Z = vertex C.
        public Vector3 Barycentric { get; internal set; }
        public Vector2 Uv { get; internal set; }
        public int VertexIndexA { get; internal set; } = -1;
        public int VertexIndexB { get; internal set; } = -1;
        public int VertexIndexC { get; internal set; } = -1;

        public bool IsBoundsHit => TriangleIndex < 0;
        public bool HasTriangle => TriangleIndex >= 0;

        // Corner of the hit triangle with the largest barycentric weight, or -1 for
        // a bounds hit.
        public int NearestVertexIndex
        {
            get
            {
                if (!HasTriangle) return -1;
                if (Barycentric.X >= Barycentric.Y && Barycentric.X >= Barycentric.Z) return VertexIndexA;
                return Barycentric.Y >= Barycentric.Z ? VertexIndexB : VertexIndexC;
            }
        }
        public RuntimeNode Node => HitNode ?? Mesh?.MeshNode;
        public RuntimeNode HitNode { get; internal set; }
        public string ActorName => Actor?.Name ?? Model?.Name;
        public string MeshName => Mesh?.Name;
        public string NodeName => Node?.Name;
        public int NodeIndex => Node?.Index ?? -1;
        public int MaterialIndex => Mesh?.MaterialIndex ?? -1;
        public string MaterialName => Mesh?.MaterialName;
        public string TechniqueName => Mesh?.TechniqueName;
        public bool IsSkinned => Mesh?.IsSkinned ?? false;
        public int BoneCount => Mesh?.Bones?.Count ?? 0;
        public IReadOnlyList<RuntimeBone> Bones => Mesh?.Bones;
        public int DocumentNodeId => Mesh?.DocumentNodeId ?? -1;
        public int DocumentMeshId => Mesh?.DocumentMeshId ?? -1;
        public int DocumentPrimitiveId => Mesh?.DocumentPrimitiveId ?? -1;
        public int DocumentNodeEditId => Node != null && Node.DocumentNodeEditId >= 0
            ? Node.DocumentNodeEditId
            : Mesh?.DocumentNodeEditId ?? -1;
        public int DocumentMeshEditId => Mesh?.DocumentMeshEditId ?? -1;
        public int DocumentPrimitiveEditId => Mesh?.DocumentPrimitiveEditId ?? -1;
    }

    // CPU ray picking against runtime meshes. Transforms match the renderer: skinned
    // meshes use bone matrices, other meshes use their node world matrix, and every copy
    // of an instanced mesh gets its own world matrix. Skinning and morph positions come
    // from the current runtime vertex arrays.
    public static class GltfPicker
    {
        private const float TriangleEpsilon = 1e-7f;

        // Picks under a viewport pixel using the runtime's default camera.
        public static GltfPickHit Pick(GltfRuntime runtime, Vector2 screenPosition, GltfPickOptions options = null)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            Viewport viewport = runtime.GraphicsDevice.Viewport;
            float aspect = viewport.Width / (float)Math.Max(1, viewport.Height);
            Matrix view = runtime.Camera.GetView();
            Matrix projection = runtime.Camera.GetProjection(aspect);
            Ray ray = GltfCameraMath.ScreenPointToRay(screenPosition, view, projection, viewport);
            return Pick(runtime.Actors, ray, options);
        }

        // Picks with a world ray against all actors of the runtime, nearest first.
        public static GltfPickHit Pick(GltfRuntime runtime, Ray ray, GltfPickOptions options = null)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            return Pick(runtime.Actors, ray, options);
        }

        // Picks every hit under a viewport pixel, nearest first.
        public static List<GltfPickHit> PickAll(GltfRuntime runtime, Vector2 screenPosition,
            GltfPickOptions options = null)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            Viewport viewport = runtime.GraphicsDevice.Viewport;
            float aspect = viewport.Width / (float)Math.Max(1, viewport.Height);
            Matrix view = runtime.Camera.GetView();
            Matrix projection = runtime.Camera.GetProjection(aspect);
            Ray ray = GltfCameraMath.ScreenPointToRay(screenPosition, view, projection, viewport);
            return PickAll(runtime.Actors, ray, options);
        }

        // Picks every hit under a world ray against all actors of the runtime, nearest first.
        public static List<GltfPickHit> PickAll(GltfRuntime runtime, Ray ray, GltfPickOptions options = null)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            return PickAll(runtime.Actors, ray, options);
        }

        // Selects targets under a screen rectangle using the runtime's default camera.
        // It does not change any GltfSelection; the app decides how to apply the list.
        public static List<GltfSelectionTarget> PickRegion(GltfRuntime runtime, Rectangle screenRect,
            GltfRegionOptions options = null)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            Viewport viewport = runtime.GraphicsDevice.Viewport;
            float aspect = viewport.Width / (float)Math.Max(1, viewport.Height);
            Matrix view = runtime.Camera.GetView();
            Matrix projection = runtime.Camera.GetProjection(aspect);
            return PickRegion(runtime.Actors, screenRect, view, projection, viewport, options);
        }

        // Selects targets under a screen rectangle against a list of actors.
        public static List<GltfSelectionTarget> PickRegion(IReadOnlyList<GltfActor> actors,
            Rectangle screenRect, Matrix view, Matrix projection, Viewport viewport,
            GltfRegionOptions options = null)
        {
            if (actors == null) throw new ArgumentNullException(nameof(actors));
            var results = new List<GltfSelectionTarget>();
            options ??= new GltfRegionOptions();
            if (viewport.Width <= 0 || viewport.Height <= 0) return results;

            NormalizeRect(screenRect, out float minX, out float maxX, out float minY, out float maxY);
            for (int i = 0; i < actors.Count; i++)
            {
                GltfActor actor = actors[i];
                if (actor?.Model == null) continue;
                if (options.ActorFilter != null && !options.ActorFilter(actor)) continue;
                CollectRegion(results, actor, actor.Model, actor.World, minX, maxX, minY, maxY,
                    view, projection, viewport, options);
            }
            return results;
        }

        // Selects targets under a screen rectangle against one actor.
        public static List<GltfSelectionTarget> PickRegion(GltfActor actor, Rectangle screenRect,
            Matrix view, Matrix projection, Viewport viewport, GltfRegionOptions options = null)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            var results = new List<GltfSelectionTarget>();
            if (actor.Model == null) return results;
            options ??= new GltfRegionOptions();
            if (viewport.Width <= 0 || viewport.Height <= 0) return results;

            NormalizeRect(screenRect, out float minX, out float maxX, out float minY, out float maxY);
            CollectRegion(results, actor, actor.Model, actor.World, minX, maxX, minY, maxY,
                view, projection, viewport, options);
            return results;
        }

        private static void NormalizeRect(Rectangle rect, out float minX, out float maxX,
            out float minY, out float maxY)
        {
            float x0 = rect.X;
            float x1 = rect.X + rect.Width;
            float y0 = rect.Y;
            float y1 = rect.Y + rect.Height;
            minX = Math.Min(x0, x1);
            maxX = Math.Max(x0, x1);
            minY = Math.Min(y0, y1);
            maxY = Math.Max(y0, y1);
        }

        private static void CollectRegion(List<GltfSelectionTarget> results, GltfActor actor, RuntimeModel model,
            Matrix actorWorld, float minX, float maxX, float minY, float maxY,
            Matrix view, Matrix projection, Viewport viewport, GltfRegionOptions options)
        {
            List<RuntimeMesh> meshes = model.Meshes;
            for (int meshIndex = 0; meshIndex < meshes.Count; meshIndex++)
            {
                RuntimeMesh mesh = meshes[meshIndex];
                if (mesh?.MeshNode == null || mesh.Vertices == null || mesh.Vertices.Length == 0) continue;
                if (!options.IncludeHidden && !mesh.MeshNode.IsEffectivelyVisible) continue;

                bool skinned = mesh.IsSkinned;
                int copies = Math.Max(1, mesh.InstanceCount);

                for (int copy = 0; copy < copies; copy++)
                {
                    Matrix copyWorld = GltfInspection.MeshCopyWorld(mesh, actorWorld, copy);

                    if (options.Mode == GltfRegionMode.Vertex)
                    {
                        for (int v = 0; v < mesh.Vertices.Length; v++)
                        {
                            Vector3 world = GltfInspection.VertexWorld(mesh, mesh.Vertices[v], copyWorld, skinned);
                            if (!GltfCameraMath.TryWorldToScreen(world, view, projection, viewport,
                                    out Vector2 screen, out _))
                                continue;
                            if (screen.X < minX || screen.X > maxX || screen.Y < minY || screen.Y > maxY)
                                continue;

                            GltfSelectionTarget target = GltfSelectionTarget.FromVertex(actor, mesh, v, copy);
                            if (options.TargetFilter != null && !options.TargetFilter(target)) continue;
                            results.Add(target);
                        }
                        continue;
                    }

                    bool any = false;
                    float screenMinX = float.MaxValue;
                    float screenMaxX = float.MinValue;
                    float screenMinY = float.MaxValue;
                    float screenMaxY = float.MinValue;
                    for (int v = 0; v < mesh.Vertices.Length; v++)
                    {
                        Vector3 world = GltfInspection.VertexWorld(mesh, mesh.Vertices[v], copyWorld, skinned);
                        if (!GltfCameraMath.TryWorldToScreen(world, view, projection, viewport,
                                out Vector2 screen, out _))
                            continue;
                        any = true;
                        screenMinX = Math.Min(screenMinX, screen.X);
                        screenMaxX = Math.Max(screenMaxX, screen.X);
                        screenMinY = Math.Min(screenMinY, screen.Y);
                        screenMaxY = Math.Max(screenMaxY, screen.Y);
                    }

                    if (!any || screenMaxX < minX || screenMinX > maxX ||
                        screenMaxY < minY || screenMinY > maxY)
                        continue;

                    GltfSelectionTarget meshTarget = GltfSelectionTarget.FromMesh(actor, mesh, copy);
                    if (options.TargetFilter != null && !options.TargetFilter(meshTarget)) continue;
                    results.Add(meshTarget);
                }
            }
        }

        // Picks every hit under a world ray against a list of actors, nearest first.
        public static List<GltfPickHit> PickAll(IReadOnlyList<GltfActor> actors, Ray ray,
            GltfPickOptions options = null)
        {
            if (actors == null) throw new ArgumentNullException(nameof(actors));
            var results = new List<GltfPickHit>();
            options ??= new GltfPickOptions();
            if (!TryNormalize(ray, out Ray unitRay)) return results;

            for (int i = 0; i < actors.Count; i++)
            {
                GltfActor actor = actors[i];
                if (actor?.Model == null) continue;
                if (options.ActorFilter != null && !options.ActorFilter(actor)) continue;
                CollectWithin(results, actor.Model, actor.World, unitRay, options, actor);
            }

            SortHits(results);
            return results;
        }

        // Picks every hit under a world ray against one actor, nearest first.
        public static List<GltfPickHit> PickAll(GltfActor actor, Ray ray, GltfPickOptions options = null)
        {
            var results = new List<GltfPickHit>();
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (actor.Model == null) return results;
            options ??= new GltfPickOptions();
            if (!TryNormalize(ray, out Ray unitRay)) return results;
            CollectWithin(results, actor.Model, actor.World, unitRay, options, actor);
            SortHits(results);
            return results;
        }

        // Picks every hit under a world ray against a model in its own space.
        public static List<GltfPickHit> PickAll(RuntimeModel model, Ray ray, GltfPickOptions options = null)
        {
            return PickAll(model, ray, Matrix.Identity, options);
        }

        // Picks every hit under a world ray against a placed model, nearest first.
        public static List<GltfPickHit> PickAll(RuntimeModel model, Ray ray, Matrix world,
            GltfPickOptions options = null)
        {
            var results = new List<GltfPickHit>();
            if (model == null) throw new ArgumentNullException(nameof(model));
            options ??= new GltfPickOptions();
            if (!TryNormalize(ray, out Ray unitRay)) return results;
            CollectWithin(results, model, world, unitRay, options, null);
            SortHits(results);
            return results;
        }

        private static void SortHits(List<GltfPickHit> hits)
        {
            hits.Sort((left, right) => left.Distance.CompareTo(right.Distance));
        }

        // Picks with a world ray against a list of actors, nearest first.
        public static GltfPickHit Pick(IReadOnlyList<GltfActor> actors, Ray ray, GltfPickOptions options = null)
        {
            if (actors == null) throw new ArgumentNullException(nameof(actors));
            options ??= new GltfPickOptions();

            if (!TryNormalize(ray, out Ray unitRay)) return null;

            GltfPickHit best = null;
            float bestDistance = float.MaxValue;

            for (int i = 0; i < actors.Count; i++)
            {
                GltfActor actor = actors[i];
                if (actor?.Model == null) continue;
                if (options.ActorFilter != null && !options.ActorFilter(actor)) continue;

                GltfPickHit hit = PickWithin(actor.Model, actor.World, unitRay, options, actor, bestDistance);
                if (hit == null) continue;
                best = hit;
                bestDistance = hit.Distance;
            }

            return best;
        }

        // Picks with a world ray against one actor at its current placement.
        public static GltfPickHit Pick(GltfActor actor, Ray ray, GltfPickOptions options = null)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (actor.Model == null) return null;
            options ??= new GltfPickOptions();
            if (!TryNormalize(ray, out Ray unitRay)) return null;
            return PickWithin(actor.Model, actor.World, unitRay, options, actor, float.MaxValue);
        }

        // Picks with a world ray against a model in its own space (identity placement).
        public static GltfPickHit Pick(RuntimeModel model, Ray ray, GltfPickOptions options = null)
        {
            return Pick(model, ray, Matrix.Identity, options);
        }

        // Picks with a world ray against a model placed by world (for example actor.World).
        public static GltfPickHit Pick(RuntimeModel model, Ray ray, Matrix world, GltfPickOptions options = null)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            options ??= new GltfPickOptions();
            if (!TryNormalize(ray, out Ray unitRay)) return null;
            return PickWithin(model, world, unitRay, options, null, float.MaxValue);
        }

        private static bool TryNormalize(Ray ray, out Ray unitRay)
        {
            float length = ray.Direction.Length();
            if (!(length > 1e-12f) || !float.IsFinite(length))
            {
                unitRay = default;
                return false;
            }

            unitRay = new Ray(ray.Position, ray.Direction / length);
            return true;
        }

        private static GltfPickHit PickWithin(RuntimeModel model, Matrix rootWorld, Ray ray, GltfPickOptions options,
            GltfActor actor, float limit)
        {
            GltfPickHit best = null;
            float bestDistance = limit;
            List<RuntimeMesh> meshes = model.Meshes;

            for (int meshIndex = 0; meshIndex < meshes.Count; meshIndex++)
            {
                RuntimeMesh mesh = meshes[meshIndex];
                if (mesh?.MeshNode == null || mesh.Vertices == null || mesh.Indices == null) continue;
                if (mesh.Vertices.Length == 0 || mesh.Indices.Length == 0) continue;
                if (!options.IncludeHidden && !mesh.MeshNode.IsEffectivelyVisible) continue;

                bool skinned = mesh.IsSkinned;
                Matrix nodeWorld = skinned
                    ? rootWorld
                    : (mesh.NodeWorld ?? mesh.MeshNode.WorldTransform) * rootWorld;

                int copies = Math.Max(1, mesh.InstanceCount);

                for (int copy = 0; copy < copies; copy++)
                {
                    Matrix copyWorld = skinned
                        ? mesh.InstanceOffset(copy) * rootWorld
                        : mesh.InstanceWorld(nodeWorld, copy);

                    RuntimePickGeometry geometry = model.GetPickGeometry(mesh, copy, copyWorld, skinned,
                        options.TestTriangles);
                    BoundingBox box = geometry.Bounds;
                    float? boxDistance = ray.Intersects(box);
                    if (!boxDistance.HasValue) continue;

                    if (!options.TestTriangles)
                    {
                        float entry = Math.Max(boxDistance.Value, 0f);
                        if (entry >= bestDistance) continue;

                        var boundsHit = new GltfPickHit
                        {
                            Actor = actor,
                            Model = model,
                            Mesh = mesh,
                            MeshIndex = meshIndex,
                            InstanceIndex = copy,
                            TriangleIndex = -1,
                            Position = ray.Position + ray.Direction * entry,
                            Distance = entry,
                            HitNode = mesh.MeshNode
                        };
                        if (options.HitFilter != null && !options.HitFilter(boundsHit)) continue;

                        bestDistance = entry;
                        best = boundsHit;
                        continue;
                    }

                    if (geometry.Tree == null) continue;

                    if (options.HitFilter == null)
                    {
                        if (!geometry.Tree.Raycast(ray, out int triangleIndex, out float distance, bestDistance) ||
                            distance >= bestDistance)
                        {
                            continue;
                        }

                        GltfPickHit hit = CreateTriangleHit(actor, model, mesh, meshIndex, copy, geometry,
                            triangleIndex, distance, ray);
                        bestDistance = distance;
                        best = hit;
                        continue;
                    }

                    var candidates = new List<GltfTriangleTree.TriangleHit>();
                    geometry.Tree.RaycastAll(ray, candidates, bestDistance);
                    candidates.Sort((left, right) => left.Distance.CompareTo(right.Distance));
                    for (int c = 0; c < candidates.Count; c++)
                    {
                        GltfTriangleTree.TriangleHit candidate = candidates[c];
                        if (candidate.Distance >= bestDistance) break;

                        GltfPickHit hit = CreateTriangleHit(actor, model, mesh, meshIndex, copy, geometry,
                            candidate.TriangleIndex, candidate.Distance, ray);
                        if (options.HitFilter != null && !options.HitFilter(hit)) continue;

                        bestDistance = candidate.Distance;
                        best = hit;
                        break;
                    }
                }
            }

            return best;
        }

        private static GltfPickHit CreateTriangleHit(GltfActor actor, RuntimeModel model, RuntimeMesh mesh,
            int meshIndex, int copy, RuntimePickGeometry geometry, int triangleIndex, float distance, Ray ray)
        {
            Vector3 hitPosition = ray.Position + ray.Direction * distance;
            var hit = new GltfPickHit
            {
                Actor = actor,
                Model = model,
                Mesh = mesh,
                MeshIndex = meshIndex,
                InstanceIndex = copy,
                TriangleIndex = triangleIndex,
                Position = hitPosition,
                Distance = distance,
                HitNode = mesh.MeshNode
            };
            FillTriangleDetails(hit, geometry, mesh, triangleIndex, hitPosition);
            return hit;
        }

        private static void CollectWithin(List<GltfPickHit> results, RuntimeModel model, Matrix rootWorld, Ray ray,
            GltfPickOptions options, GltfActor actor)
        {
            List<RuntimeMesh> meshes = model.Meshes;
            var triangleHits = new List<GltfTriangleTree.TriangleHit>();

            for (int meshIndex = 0; meshIndex < meshes.Count; meshIndex++)
            {
                RuntimeMesh mesh = meshes[meshIndex];
                if (mesh?.MeshNode == null || mesh.Vertices == null || mesh.Indices == null) continue;
                if (mesh.Vertices.Length == 0 || mesh.Indices.Length == 0) continue;
                if (!options.IncludeHidden && !mesh.MeshNode.IsEffectivelyVisible) continue;

                bool skinned = mesh.IsSkinned;
                Matrix nodeWorld = skinned
                    ? rootWorld
                    : (mesh.NodeWorld ?? mesh.MeshNode.WorldTransform) * rootWorld;

                int copies = Math.Max(1, mesh.InstanceCount);

                for (int copy = 0; copy < copies; copy++)
                {
                    Matrix copyWorld = skinned
                        ? mesh.InstanceOffset(copy) * rootWorld
                        : mesh.InstanceWorld(nodeWorld, copy);

                    RuntimePickGeometry geometry = model.GetPickGeometry(mesh, copy, copyWorld, skinned,
                        options.TestTriangles);
                    float? boxDistance = ray.Intersects(geometry.Bounds);
                    if (!boxDistance.HasValue) continue;

                    if (!options.TestTriangles)
                    {
                        float entry = Math.Max(boxDistance.Value, 0f);
                        var boundsHit = new GltfPickHit
                        {
                            Actor = actor,
                            Model = model,
                            Mesh = mesh,
                            MeshIndex = meshIndex,
                            InstanceIndex = copy,
                            TriangleIndex = -1,
                            Position = ray.Position + ray.Direction * entry,
                            Distance = entry,
                            HitNode = mesh.MeshNode
                        };
                        if (options.HitFilter == null || options.HitFilter(boundsHit))
                            results.Add(boundsHit);
                        continue;
                    }

                    if (geometry.Tree == null) continue;
                    geometry.Tree.RaycastAll(ray, triangleHits);
                    for (int h = 0; h < triangleHits.Count; h++)
                    {
                        GltfTriangleTree.TriangleHit triangleHit = triangleHits[h];
                        GltfPickHit hit = CreateTriangleHit(actor, model, mesh, meshIndex, copy, geometry,
                            triangleHit.TriangleIndex, triangleHit.Distance, ray);
                        if (options.HitFilter != null && !options.HitFilter(hit)) continue;
                        results.Add(hit);
                    }
                }
            }
        }

        private static void FillTriangleDetails(GltfPickHit hit, RuntimePickGeometry geometry, RuntimeMesh mesh,
            int triangleIndex, Vector3 hitPosition)
        {
            int at = triangleIndex * 3;
            if (at < 0 || at + 2 >= geometry.Indices.Length || at + 2 >= mesh.Indices.Length) return;

            int a = geometry.Indices[at];
            int b = geometry.Indices[at + 1];
            int c = geometry.Indices[at + 2];
            if (a < 0 || b < 0 || c < 0 ||
                a >= geometry.WorldPositions.Length || b >= geometry.WorldPositions.Length ||
                c >= geometry.WorldPositions.Length ||
                a >= mesh.Vertices.Length || b >= mesh.Vertices.Length || c >= mesh.Vertices.Length)
                return;

            Vector3 barycentric = Barycentric(hitPosition,
                geometry.WorldPositions[a], geometry.WorldPositions[b], geometry.WorldPositions[c]);
            hit.VertexIndexA = a;
            hit.VertexIndexB = b;
            hit.VertexIndexC = c;
            hit.Barycentric = barycentric;
            hit.Uv = mesh.Vertices[a].TextureCoordinate * barycentric.X +
                     mesh.Vertices[b].TextureCoordinate * barycentric.Y +
                     mesh.Vertices[c].TextureCoordinate * barycentric.Z;
        }

        private static Vector3 Barycentric(Vector3 point, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 v0 = b - a;
            Vector3 v1 = c - a;
            Vector3 v2 = point - a;
            float d00 = Vector3.Dot(v0, v0);
            float d01 = Vector3.Dot(v0, v1);
            float d11 = Vector3.Dot(v1, v1);
            float d20 = Vector3.Dot(v2, v0);
            float d21 = Vector3.Dot(v2, v1);
            float denominator = d00 * d11 - d01 * d01;
            if (MathF.Abs(denominator) < 1e-12f) return new Vector3(1f, 0f, 0f);

            float weightB = (d11 * d20 - d01 * d21) / denominator;
            float weightC = (d00 * d21 - d01 * d20) / denominator;
            return new Vector3(1f - weightB - weightC, weightB, weightC);
        }

        // Moller-Trumbore ray and triangle test, both sides. Returns the distance along
        // the unit ray direction.
        public static bool RayHitsTriangle(Ray ray, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            distance = 0f;

            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 direction = ray.Direction;
            Vector3 p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            if (MathF.Abs(determinant) < TriangleEpsilon) return false;

            float inverse = 1f / determinant;
            Vector3 toVertex = ray.Position - a;
            float u = Vector3.Dot(toVertex, p) * inverse;
            if (u < 0f || u > 1f) return false;

            Vector3 q = Vector3.Cross(toVertex, edge1);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f) return false;

            float t = Vector3.Dot(edge2, q) * inverse;
            if (t < 0f) return false;

            distance = t;
            return true;
        }
    }
}
