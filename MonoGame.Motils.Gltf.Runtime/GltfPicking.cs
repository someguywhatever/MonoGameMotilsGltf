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

        public bool IsBoundsHit => TriangleIndex < 0;
        public RuntimeNode Node => Mesh?.MeshNode;
        public int DocumentNodeId => Mesh?.DocumentNodeId ?? -1;
        public int DocumentMeshId => Mesh?.DocumentMeshId ?? -1;
        public int DocumentPrimitiveId => Mesh?.DocumentPrimitiveId ?? -1;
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
                Vector3[] worldPositions = null;

                for (int copy = 0; copy < copies; copy++)
                {
                    Matrix copyWorld = skinned
                        ? mesh.InstanceOffset(copy) * rootWorld
                        : mesh.InstanceWorld(nodeWorld, copy);

                    worldPositions ??= new Vector3[mesh.Vertices.Length];

                    Vector3 min = new Vector3(float.MaxValue);
                    Vector3 max = new Vector3(float.MinValue);
                    for (int i = 0; i < mesh.Vertices.Length; i++)
                    {
                        VertexPositionColorNormalTextureTangentWeights vertex = mesh.Vertices[i];
                        Vector3 local = skinned ? ModelBounds.SkinVertex(mesh, vertex) : vertex.Position;
                        Vector3 world = Vector3.Transform(local, copyWorld);
                        worldPositions[i] = world;
                        min = Vector3.Min(min, world);
                        max = Vector3.Max(max, world);
                    }

                    var box = new BoundingBox(min, max);
                    float? boxDistance = ray.Intersects(box);
                    if (!boxDistance.HasValue) continue;

                    if (!options.TestTriangles)
                    {
                        float entry = Math.Max(boxDistance.Value, 0f);
                        if (entry >= bestDistance) continue;

                        bestDistance = entry;
                        best = new GltfPickHit
                        {
                            Actor = actor,
                            Model = model,
                            Mesh = mesh,
                            MeshIndex = meshIndex,
                            InstanceIndex = copy,
                            TriangleIndex = -1,
                            Position = ray.Position + ray.Direction * entry,
                            Distance = entry
                        };
                        continue;
                    }

                    int[] indices = mesh.Indices;
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        int ia = indices[t];
                        int ib = indices[t + 1];
                        int ic = indices[t + 2];
                        if (ia < 0 || ib < 0 || ic < 0 ||
                            ia >= worldPositions.Length || ib >= worldPositions.Length || ic >= worldPositions.Length)
                        {
                            continue;
                        }

                        if (!RayHitsTriangle(ray, worldPositions[ia], worldPositions[ib], worldPositions[ic],
                                out float distance))
                        {
                            continue;
                        }

                        if (distance >= bestDistance) continue;

                        bestDistance = distance;
                        best = new GltfPickHit
                        {
                            Actor = actor,
                            Model = model,
                            Mesh = mesh,
                            MeshIndex = meshIndex,
                            InstanceIndex = copy,
                            TriangleIndex = t / 3,
                            Position = ray.Position + ray.Direction * distance,
                            Distance = distance
                        };
                    }
                }
            }

            return best;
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
