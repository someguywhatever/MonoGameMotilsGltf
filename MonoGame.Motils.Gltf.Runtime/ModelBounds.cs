using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Measures a RuntimeModel exactly the way the renderer draws it: skinned position first,
    // then the mesh node's world matrix, over every copy the frame draws.
    public static class ModelBounds
    {
        public sealed class Result
        {
            public BoundingBox Box;
            public BoundingSphere Sphere;
            public int Copies;
            public int VertexTotal;
            public int GeometryCount;
            public int Pivots;
            public int PivotsOutside;
        }

        // meshes narrows the measurement to one actor's subtree. Null means the whole model.
        public static Result Compute(RuntimeModel model, IReadOnlyList<RuntimeMesh> meshes = null)
        {
            var result = new Result
            {
                Box = new BoundingBox(new Vector3(-1f), new Vector3(1f)),
                Sphere = new BoundingSphere(Vector3.Zero, 1f)
            };

            if (model == null) return result;

            IReadOnlyList<RuntimeMesh> source = meshes ?? model.Meshes;
            if (source.Count == 0) return result;

            Vector3 worldMin = new Vector3(float.MaxValue);
            Vector3 worldMax = new Vector3(float.MinValue);
            var geometries = new List<VertexPositionColorNormalTextureTangentWeights[]>();
            var pivots = new List<Vector3>();

            foreach (RuntimeMesh mesh in source)
            {
                if (mesh.Vertices == null || mesh.Vertices.Length == 0) continue;

                Matrix nodeWorld = mesh.MeshNode?.WorldTransform ?? Matrix.Identity;
                bool skinned = mesh.Bones.Count > 0 &&
                               (mesh.TechniqueName ?? string.Empty).StartsWith("Skinned");

                bool shared = false;
                foreach (var geometry in geometries)
                    if (ReferenceEquals(geometry, mesh.Vertices)) { shared = true; break; }

                if (!shared) geometries.Add(mesh.Vertices);

                int meshCopies = Math.Max(1, mesh.InstanceCount);
                result.Copies += meshCopies;
                result.VertexTotal += mesh.Vertices.Length * meshCopies;

                for (int copy = 0; copy < meshCopies; copy++)
                {
                    Matrix copyWorld = skinned
                        ? mesh.InstanceOffset(copy)
                        : mesh.InstanceWorld(nodeWorld, copy);

                    if (!skinned)
                        pivots.Add(Vector3.Transform(Vector3.Zero, copyWorld));

                    foreach (var v in mesh.Vertices)
                    {
                        Vector3 pos = skinned ? SkinVertex(mesh, v) : v.Position;
                        Vector3 worldPos = Vector3.Transform(pos, copyWorld);
                        worldMin = Vector3.Min(worldMin, worldPos);
                        worldMax = Vector3.Max(worldMax, worldPos);
                    }
                }
            }

            if (worldMin.X == float.MaxValue) return result;

            Vector3 center = (worldMin + worldMax) * 0.5f;
            float radius = Vector3.Distance(worldMin, worldMax) * 0.5f;

            result.Sphere = new BoundingSphere(center, radius);
            result.Box = new BoundingBox(worldMin, worldMax);
            result.GeometryCount = geometries.Count;
            result.Pivots = pivots.Count;

            foreach (Vector3 pivot in pivots)
            {
                if (pivot.X < result.Box.Min.X || pivot.X > result.Box.Max.X ||
                    pivot.Y < result.Box.Min.Y || pivot.Y > result.Box.Max.Y ||
                    pivot.Z < result.Box.Min.Z || pivot.Z > result.Box.Max.Z)
                    result.PivotsOutside++;
            }

            return result;
        }

        // Same blend the skinning shader performs: weighted sum of the bone matrices,
        // normalised by the total weight.
        public static Vector3 SkinVertex(RuntimeMesh mesh, VertexPositionColorNormalTextureTangentWeights v)
        {
            Vector3 sum = Vector3.Zero;
            float weightSum = 0f;

            sum += BoneContribution(mesh, v.BlendIndices.X, v.BlendWeights.X, v.Position, ref weightSum);
            sum += BoneContribution(mesh, v.BlendIndices.Y, v.BlendWeights.Y, v.Position, ref weightSum);
            sum += BoneContribution(mesh, v.BlendIndices.Z, v.BlendWeights.Z, v.Position, ref weightSum);
            sum += BoneContribution(mesh, v.BlendIndices.W, v.BlendWeights.W, v.Position, ref weightSum);

            return weightSum > 0.001f ? sum / weightSum : v.Position;
        }

        private static Vector3 BoneContribution(RuntimeMesh mesh, float boneIndex, float weight,
                                                Vector3 position, ref float weightSum)
        {
            if (weight <= 0.001f) return Vector3.Zero;

            int index = (int)boneIndex;
            if (index < 0 || index >= mesh.BoneMatrices.Length) return Vector3.Zero;

            weightSum += weight;
            return Vector3.Transform(position, mesh.BoneMatrices[index]) * weight;
        }
    }
}
