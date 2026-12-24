using System;
using System.Collections.Generic;
using System.Numerics;
using Matrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Core
{
    // Axis-aligned bounds in Core types (no MonoGame reference).
    public struct GltfBounds
    {
        public Vector3 Min;
        public Vector3 Max;

        public bool IsEmpty =>
            Min.X > Max.X || Min.Y > Max.Y || Min.Z > Max.Z;

        public Vector3 Size => Max - Min;
        public Vector3 Center => (Min + Max) * 0.5f;
    }

    // CPU geometry helpers for document primitives. Edits change the shared primitive
    // and mark it edited, so every node that uses the mesh sees the change and the next
    // save rebuilds only that primitive.
    public static class GltfGeometryEdit
    {
        // Bounds of the base vertex positions. Morph deltas are not included.
        public static GltfBounds Bounds(GltfDocumentPrimitive primitive)
        {
            if (primitive == null) throw new ArgumentNullException(nameof(primitive));

            GltfVertex[] vertices = primitive.Vertices;
            if (vertices == null || vertices.Length == 0)
            {
                return new GltfBounds
                {
                    Min = new Vector3(float.MaxValue),
                    Max = new Vector3(float.MinValue)
                };
            }

            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);
            for (int i = 0; i < vertices.Length; i++)
            {
                min = Vector3.Min(min, vertices[i].Position);
                max = Vector3.Max(max, vertices[i].Position);
            }

            return new GltfBounds { Min = min, Max = max };
        }

        // Applies a matrix to vertex positions, normals, tangents, bitangents and morph
        // targets. Normals and morph normals use the inverse transpose so non-uniform
        // scale keeps them perpendicular. Zero vectors stay zero.
        public static void ApplyTransform(GltfDocumentPrimitive primitive, Matrix matrix)
        {
            if (primitive == null) throw new ArgumentNullException(nameof(primitive));
            if (primitive.Vertices == null) throw new InvalidOperationException("The primitive has no vertices.");
            if (!Matrix.Invert(matrix, out Matrix inverse))
                throw new ArgumentException("The transform matrix is singular and cannot be inverted.", nameof(matrix));

            Matrix normalMatrix = Matrix.Transpose(inverse);
            // Replace the array so runtime vertex-conversion caches see a new geometry object.
            GltfVertex[] vertices = (GltfVertex[])primitive.Vertices.Clone();
            primitive.Vertices = vertices;

            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                v.Position = Vector3.Transform(v.Position, matrix);
                v.Normal = NormalizeOrZero(Vector3.TransformNormal(v.Normal, normalMatrix));
                v.Tangent = NormalizeOrZero(Vector3.TransformNormal(v.Tangent, matrix));
                v.BiTangent = NormalizeOrZero(Vector3.TransformNormal(v.BiTangent, matrix));
                vertices[i] = v;
            }

            if (primitive.MorphTargets != null)
            {
                foreach (GltfMorphTarget target in primitive.MorphTargets)
                {
                    if (target == null) continue;

                    if (target.Positions != null)
                    {
                        for (int i = 0; i < target.Positions.Length; i++)
                            target.Positions[i] = Vector3.Transform(target.Positions[i], matrix);
                    }

                    if (target.Normals != null)
                    {
                        for (int i = 0; i < target.Normals.Length; i++)
                            target.Normals[i] = NormalizeOrZero(Vector3.TransformNormal(target.Normals[i], normalMatrix));
                    }
                }
            }

            primitive.MarkEdited();
        }

        // Area-weighted vertex normals from the triangles. Vertices that share a position
        // by index get a smooth normal; split vertices stay hard edged. Vertices that no
        // triangle uses get a zero normal. A morph target that has both position and
        // normal deltas gets its normal deltas rewritten against the new base normals:
        // the delta is the morphed normal at weight 1 minus the new base normal.
        public static void RecalculateNormals(GltfDocumentPrimitive primitive)
        {
            if (primitive == null) throw new ArgumentNullException(nameof(primitive));
            GltfVertex[] vertices = primitive.Vertices;
            if (vertices == null || vertices.Length == 0)
                throw new InvalidOperationException("The primitive has no vertices.");
            // Replace the array so runtime vertex-conversion caches see a new geometry object.
            vertices = (GltfVertex[])vertices.Clone();
            primitive.Vertices = vertices;

            int[] indices = primitive.Indices ?? Array.Empty<int>();
            var normals = new Vector3[vertices.Length];

            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                int ia = indices[t];
                int ib = indices[t + 1];
                int ic = indices[t + 2];
                if (!ValidIndex(ia, vertices.Length) || !ValidIndex(ib, vertices.Length) ||
                    !ValidIndex(ic, vertices.Length))
                {
                    throw new ArgumentException($"Triangle {t / 3} uses an index outside 0..{vertices.Length - 1}.");
                }

                Vector3 pa = vertices[ia].Position;
                Vector3 pb = vertices[ib].Position;
                Vector3 pc = vertices[ic].Position;
                Vector3 face = Vector3.Cross(pb - pa, pc - pa);
                normals[ia] += face;
                normals[ib] += face;
                normals[ic] += face;
            }

            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                v.Normal = NormalizeOrZero(normals[i]);
                vertices[i] = v;
            }

            if (primitive.MorphTargets != null)
            {
                foreach (GltfMorphTarget target in primitive.MorphTargets)
                {
                    if (target?.Positions == null || target.Normals == null) continue;
                    if (target.Positions.Length != vertices.Length || target.Normals.Length != vertices.Length)
                        continue;

                    var morphNormals = new Vector3[vertices.Length];
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        int ia = indices[t];
                        int ib = indices[t + 1];
                        int ic = indices[t + 2];
                        Vector3 pa = vertices[ia].Position + target.Positions[ia];
                        Vector3 pb = vertices[ib].Position + target.Positions[ib];
                        Vector3 pc = vertices[ic].Position + target.Positions[ic];
                        Vector3 face = Vector3.Cross(pb - pa, pc - pa);
                        morphNormals[ia] += face;
                        morphNormals[ib] += face;
                        morphNormals[ic] += face;
                    }

                    for (int i = 0; i < vertices.Length; i++)
                        target.Normals[i] = NormalizeOrZero(morphNormals[i]) - vertices[i].Normal;
                }
            }

            primitive.HasDeclaredNormals = true;
            primitive.MarkEdited();
        }

        // Per-vertex tangents and bitangents from the first UV set. Uses the current
        // normals to make the tangent perpendicular. Vertices with no UV triangle get a
        // stable fallback perpendicular to the normal. Degenerate UVs keep a valid frame.
        public static void RecalculateTangents(GltfDocumentPrimitive primitive)
        {
            if (primitive == null) throw new ArgumentNullException(nameof(primitive));
            GltfVertex[] vertices = primitive.Vertices;
            if (vertices == null || vertices.Length == 0)
                throw new InvalidOperationException("The primitive has no vertices.");
            // Replace the array so runtime vertex-conversion caches see a new geometry object.
            vertices = (GltfVertex[])vertices.Clone();
            primitive.Vertices = vertices;

            int[] indices = primitive.Indices ?? Array.Empty<int>();
            var tangents = new Vector3[vertices.Length];
            var bitangents = new Vector3[vertices.Length];

            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                int ia = indices[t];
                int ib = indices[t + 1];
                int ic = indices[t + 2];
                if (!ValidIndex(ia, vertices.Length) || !ValidIndex(ib, vertices.Length) ||
                    !ValidIndex(ic, vertices.Length))
                {
                    throw new ArgumentException($"Triangle {t / 3} uses an index outside 0..{vertices.Length - 1}.");
                }

                Vector3 pa = vertices[ia].Position;
                Vector3 pb = vertices[ib].Position;
                Vector3 pc = vertices[ic].Position;
                Vector2 ua = vertices[ia].TextureCoordinate;
                Vector2 ub = vertices[ib].TextureCoordinate;
                Vector2 uc = vertices[ic].TextureCoordinate;

                Vector3 e1 = pb - pa;
                Vector3 e2 = pc - pa;
                Vector2 du1 = ub - ua;
                Vector2 du2 = uc - ua;
                float det = du1.X * du2.Y - du2.X * du1.Y;
                if (MathF.Abs(det) < 1e-12f) continue;

                float r = 1f / det;
                Vector3 sdir = (e1 * du2.Y - e2 * du1.Y) * r;
                Vector3 tdir = (e2 * du1.X - e1 * du2.X) * r;
                tangents[ia] += sdir;
                tangents[ib] += sdir;
                tangents[ic] += sdir;
                bitangents[ia] += tdir;
                bitangents[ib] += tdir;
                bitangents[ic] += tdir;
            }

            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                Vector3 normal = NormalizeOrZero(v.Normal);
                if (normal.LengthSquared() < 1e-12f)
                {
                    // No normal yet: pick a stable normal so the frame is still valid.
                    normal = Vector3.UnitY;
                }

                Vector3 tangent = tangents[i];
                tangent -= normal * Vector3.Dot(normal, tangent);
                if (tangent.LengthSquared() < 1e-12f)
                {
                    Vector3 axis = MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
                    tangent = Vector3.Cross(axis, normal);
                }

                tangent = NormalizeOrZero(tangent);
                if (tangent.LengthSquared() < 1e-12f)
                {
                    Vector3 axis = MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
                    tangent = NormalizeOrZero(Vector3.Cross(axis, normal));
                }

                float handedness = 1f;
                if (bitangents[i].LengthSquared() > 1e-12f &&
                    Vector3.Dot(Vector3.Cross(normal, tangent), bitangents[i]) < 0f)
                {
                    handedness = -1f;
                }

                v.Tangent = tangent;
                v.BiTangent = Vector3.Cross(normal, tangent) * handedness;
                vertices[i] = v;
            }

            primitive.HasDeclaredTangents = true;
            primitive.MarkEdited();
        }

        // Drops vertices that no index uses. Indices and every morph target array follow
        // the new vertex order. Returns true when vertices were removed.
        public static bool RemoveUnusedVertices(GltfDocumentPrimitive primitive)
        {
            if (primitive == null) throw new ArgumentNullException(nameof(primitive));
            GltfVertex[] vertices = primitive.Vertices;
            int[] indices = primitive.Indices;
            if (vertices == null || indices == null || vertices.Length == 0 || indices.Length == 0)
                return false;

            var used = new bool[vertices.Length];
            foreach (int index in indices)
            {
                if (!ValidIndex(index, vertices.Length))
                    throw new ArgumentException($"Index {index} is outside 0..{vertices.Length - 1}.");
                used[index] = true;
            }

            int kept = 0;
            for (int i = 0; i < used.Length; i++)
                if (used[i]) kept++;
            if (kept == vertices.Length) return false;

            var remap = new int[vertices.Length];
            var newVertices = new GltfVertex[kept];
            int next = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!used[i])
                {
                    remap[i] = -1;
                    continue;
                }

                remap[i] = next;
                newVertices[next++] = vertices[i];
            }

            var newIndices = new int[indices.Length];
            for (int i = 0; i < indices.Length; i++) newIndices[i] = remap[indices[i]];
            primitive.Indices = newIndices;

            if (primitive.MorphTargets != null)
            {
                foreach (GltfMorphTarget target in primitive.MorphTargets)
                {
                    if (target == null) continue;
                    if (target.Positions != null)
                    {
                        if (target.Positions.Length != vertices.Length)
                            throw new InvalidOperationException("Morph target position count does not match the vertex count.");
                        var compact = new Vector3[kept];
                        for (int i = 0; i < vertices.Length; i++)
                            if (remap[i] >= 0) compact[remap[i]] = target.Positions[i];
                        target.Positions = compact;
                    }
                    if (target.Normals != null)
                    {
                        if (target.Normals.Length != vertices.Length)
                            throw new InvalidOperationException("Morph target normal count does not match the vertex count.");
                        var compact = new Vector3[kept];
                        for (int i = 0; i < vertices.Length; i++)
                            if (remap[i] >= 0) compact[remap[i]] = target.Normals[i];
                        target.Normals = compact;
                    }
                }
            }

            primitive.Vertices = newVertices;
            primitive.MarkEdited();
            return true;
        }

        // Extracts a set of triangles into compacted vertex, index and morph target arrays.
        // Vertices that no selected triangle uses are dropped, and vertices keep their
        // relative order. Every vertex field (position, normal, tangent, colour, UV sets,
        // skin data) is copied unchanged.
        public static void ExtractTriangles(GltfVertex[] vertices, int[] indices, List<GltfMorphTarget> morphTargets,
            IList<int> triangleIndices, out GltfVertex[] outVertices, out int[] outIndices, out List<GltfMorphTarget> outMorphTargets)
        {
            if (vertices == null || vertices.Length == 0) throw new ArgumentException("Vertices are required.", nameof(vertices));
            if (indices == null || indices.Length == 0) throw new ArgumentException("Indices are required.", nameof(indices));
            if (indices.Length % 3 != 0)
                throw new ArgumentException("Triangle indices are required: the index count must be a multiple of 3.", nameof(indices));
            if (triangleIndices == null) throw new ArgumentNullException(nameof(triangleIndices));

            int triangleCount = indices.Length / 3;
            var seenTriangles = new HashSet<int>();
            foreach (int triangle in triangleIndices)
            {
                if (triangle < 0 || triangle >= triangleCount)
                    throw new ArgumentOutOfRangeException(nameof(triangleIndices),
                        $"Triangle {triangle} is outside 0..{triangleCount - 1}.");
                if (!seenTriangles.Add(triangle))
                    throw new ArgumentException($"Triangle {triangle} appears more than once.", nameof(triangleIndices));
            }

            var used = new bool[vertices.Length];
            foreach (int triangle in triangleIndices)
            {
                for (int c = 0; c < 3; c++)
                {
                    int index = indices[triangle * 3 + c];
                    if (!ValidIndex(index, vertices.Length))
                        throw new ArgumentException($"Index {index} is outside 0..{vertices.Length - 1}.");
                    used[index] = true;
                }
            }

            var remap = new int[vertices.Length];
            int kept = 0;
            for (int i = 0; i < used.Length; i++)
            {
                if (!used[i])
                {
                    remap[i] = -1;
                    continue;
                }
                remap[i] = kept++;
            }

            outVertices = new GltfVertex[kept];
            for (int i = 0; i < vertices.Length; i++)
                if (remap[i] >= 0) outVertices[remap[i]] = vertices[i];

            outIndices = new int[triangleIndices.Count * 3];
            int at = 0;
            foreach (int triangle in triangleIndices)
            {
                for (int c = 0; c < 3; c++)
                    outIndices[at++] = remap[indices[triangle * 3 + c]];
            }

            outMorphTargets = null;
            if (morphTargets != null)
            {
                outMorphTargets = new List<GltfMorphTarget>(morphTargets.Count);
                foreach (GltfMorphTarget target in morphTargets)
                {
                    if (target == null)
                    {
                        outMorphTargets.Add(null);
                        continue;
                    }

                    var copy = new GltfMorphTarget { Name = target.Name };
                    if (target.Positions != null)
                    {
                        if (target.Positions.Length != vertices.Length)
                            throw new InvalidOperationException("Morph target position count does not match the vertex count.");
                        var positions = new Vector3[kept];
                        for (int i = 0; i < vertices.Length; i++)
                            if (remap[i] >= 0) positions[remap[i]] = target.Positions[i];
                        copy.Positions = positions;
                    }
                    if (target.Normals != null)
                    {
                        if (target.Normals.Length != vertices.Length)
                            throw new InvalidOperationException("Morph target normal count does not match the vertex count.");
                        var normals = new Vector3[kept];
                        for (int i = 0; i < vertices.Length; i++)
                            if (remap[i] >= 0) normals[remap[i]] = target.Normals[i];
                        copy.Normals = normals;
                    }
                    outMorphTargets.Add(copy);
                }
            }
        }

        private static bool ValidIndex(int index, int length) => index >= 0 && index < length;

        private static Vector3 NormalizeOrZero(Vector3 value)
        {
            float lengthSquared = value.LengthSquared();
            if (lengthSquared < 1e-20f || !float.IsFinite(lengthSquared)) return Vector3.Zero;
            return value / MathF.Sqrt(lengthSquared);
        }
    }

    // Document wrappers. They edit the shared primitive, mark it edited and rebuild the
    // Runtime-facing view (Model.Meshes) so runtime updates see the new arrays.
    public sealed partial class GltfDocument
    {
        public GltfBounds ComputePrimitiveBounds(int primitiveId)
        {
            return GltfGeometryEdit.Bounds(RequirePrimitive(primitiveId));
        }

        public void TransformPrimitive(int primitiveId, Matrix matrix)
        {
            GltfDocumentPrimitive primitive = RequirePrimitive(primitiveId);
            GltfGeometryEdit.ApplyTransform(primitive, matrix);
            SyncFromDocument();
        }

        public void RecalculatePrimitiveNormals(int primitiveId)
        {
            GltfDocumentPrimitive primitive = RequirePrimitive(primitiveId);
            GltfGeometryEdit.RecalculateNormals(primitive);
            SyncFromDocument();
        }

        public void RecalculatePrimitiveTangents(int primitiveId)
        {
            GltfDocumentPrimitive primitive = RequirePrimitive(primitiveId);
            GltfGeometryEdit.RecalculateTangents(primitive);
            SyncFromDocument();
        }

        // Returns how many vertices were removed.
        public int RemoveUnusedPrimitiveVertices(int primitiveId)
        {
            GltfDocumentPrimitive primitive = RequirePrimitive(primitiveId);
            int before = primitive.Vertices?.Length ?? 0;
            if (!GltfGeometryEdit.RemoveUnusedVertices(primitive)) return 0;
            SyncFromDocument();
            return before - primitive.Vertices.Length;
        }

        private GltfDocumentPrimitive RequirePrimitive(int primitiveId)
        {
            GltfDocumentPrimitive primitive = FindPrimitive(primitiveId);
            if (primitive == null) throw new ArgumentException($"No primitive with id {primitiveId}.", nameof(primitiveId));
            return primitive;
        }
    }
}
