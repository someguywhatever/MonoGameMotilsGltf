using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MonoGame.Motils.Gltf.Core
{
    // Phase 2 geometry foundation: validated geometry replacement, primitive merge and
    // primitive split. Higher-level modeling tools (extrude, subdivide, procedural
    // construction) belong to the workshop layer and call these operations.
    public sealed partial class GltfDocument
    {
        // Attributes rebuilt from the document primitive on save. Any other attribute is
        // preserved from the source primitive when it is edited.
        private static readonly HashSet<string> RegeneratedAttributes = new HashSet<string>(StringComparer.Ordinal)
        {
            "POSITION", "NORMAL", "TANGENT", "TEXCOORD_0", "TEXCOORD_1", "COLOR_0", "JOINTS_0", "WEIGHTS_0"
        };

        // Replaces a primitive's geometry after checking the relationships between
        // vertices, indices and morph targets. The arrays are adopted as new objects, so
        // the Runtime vertex conversion cache sees fresh data. Morph targets are cleared
        // when morphTargets is null. Attribute presence flags on the primitive stay as set.
        public void SetPrimitiveGeometry(int primitiveId, GltfVertex[] vertices, int[] indices,
            List<GltfMorphTarget> morphTargets = null)
        {
            GltfDocumentPrimitive primitive = RequirePrimitive(primitiveId);
            if (vertices == null || vertices.Length == 0) throw new ArgumentException("Vertices are required.", nameof(vertices));
            if (indices == null || indices.Length == 0) throw new ArgumentException("Indices are required.", nameof(indices));
            if (indices.Length % 3 != 0)
                throw new ArgumentException("Triangle indices are required: the index count must be a multiple of 3.", nameof(indices));

            ValidateIndices(indices, vertices.Length);
            ValidateMorphTargets(morphTargets, vertices.Length);

            primitive.Vertices = vertices;
            primitive.Indices = indices;
            primitive.MorphTargets = morphTargets;
            primitive.MarkEdited();
            SyncFromDocument();
        }

        // Merges primitives into one new primitive in a new, unattached mesh. The merged
        // primitive gets a combined vertex and index array and combined morph targets.
        // The attribute flags are the union of the source flags. Materials are shared only
        // when every source uses the same material, or when materialIndex overrides it;
        // mixed materials without an override are rejected. Source primitives stay intact.
        // Returns the new mesh id.
        public int MergePrimitives(IList<int> primitiveIds, int materialIndex = -1, string name = null)
        {
            if (primitiveIds == null) throw new ArgumentNullException(nameof(primitiveIds));
            if (primitiveIds.Count == 0) throw new ArgumentException("At least one primitive is required.", nameof(primitiveIds));
            if (materialIndex < -1 || materialIndex >= Model.Materials.Count)
                throw new ArgumentOutOfRangeException(nameof(materialIndex));

            var primitives = new List<GltfDocumentPrimitive>(primitiveIds.Count);
            var seen = new HashSet<int>();
            foreach (int id in primitiveIds)
            {
                GltfDocumentPrimitive primitive = FindPrimitive(id);
                if (primitive == null) throw new ArgumentException($"No primitive with id {id}.", nameof(primitiveIds));
                if (!seen.Add(id)) throw new ArgumentException($"Primitive id {id} appears more than once.", nameof(primitiveIds));
                if (primitive.Vertices == null || primitive.Vertices.Length == 0)
                    throw new InvalidOperationException($"Primitive id {id} has no vertices.");
                if (primitive.Indices == null || primitive.Indices.Length == 0)
                    throw new InvalidOperationException($"Primitive id {id} has no indices.");
                if (primitive.Indices.Length % 3 != 0)
                    throw new InvalidOperationException($"Primitive id {id} is not a triangle list.");
                ValidateIndices(primitive.Indices, primitive.Vertices.Length);
                ValidateMorphTargets(primitive.MorphTargets, primitive.Vertices.Length);
                primitives.Add(primitive);
            }

            int morphCount = primitives[0].MorphTargets?.Count ?? 0;
            foreach (GltfDocumentPrimitive primitive in primitives)
            {
                int count = primitive.MorphTargets?.Count ?? 0;
                if (count != morphCount)
                    throw new InvalidOperationException(
                        $"Primitives have different morph target counts ({morphCount} and {count}).");
            }

            int resolvedMaterial = materialIndex;
            if (resolvedMaterial < 0)
            {
                resolvedMaterial = primitives[0].MaterialIndex;
                foreach (GltfDocumentPrimitive primitive in primitives)
                {
                    if (primitive.MaterialIndex == resolvedMaterial) continue;
                    throw new InvalidOperationException(
                        "The primitives use different materials. Pass a material index to merge them.");
                }
            }

            int totalVertices = 0, totalIndices = 0;
            foreach (GltfDocumentPrimitive primitive in primitives)
            {
                totalVertices += primitive.Vertices.Length;
                totalIndices += primitive.Indices.Length;
            }

            var vertices = new GltfVertex[totalVertices];
            var indices = new int[totalIndices];
            int vertexOffset = 0, indexOffset = 0;
            bool hasNormals = false, hasTexCoord0 = false, hasTexCoord1 = false,
                hasColors = false, hasTangents = false, hasSkin = false;

            foreach (GltfDocumentPrimitive primitive in primitives)
            {
                Array.Copy(primitive.Vertices, 0, vertices, vertexOffset, primitive.Vertices.Length);
                for (int i = 0; i < primitive.Indices.Length; i++)
                    indices[indexOffset + i] = primitive.Indices[i] + vertexOffset;

                hasNormals |= primitive.HasDeclaredNormals;
                hasTexCoord0 |= primitive.HasTexCoord0;
                hasTexCoord1 |= primitive.HasTexCoord1;
                hasColors |= primitive.HasVertexColors;
                hasTangents |= primitive.HasDeclaredTangents;
                hasSkin |= primitive.HasSkinAttributes;

                vertexOffset += primitive.Vertices.Length;
                indexOffset += primitive.Indices.Length;
            }

            List<GltfMorphTarget> morphTargets = null;
            if (morphCount > 0)
            {
                morphTargets = new List<GltfMorphTarget>(morphCount);
                for (int t = 0; t < morphCount; t++)
                {
                    bool anyPositions = false, anyNormals = false;
                    string targetName = null;
                    foreach (GltfDocumentPrimitive primitive in primitives)
                    {
                        GltfMorphTarget target = primitive.MorphTargets[t];
                        if (target == null) continue;
                        if (targetName == null) targetName = target.Name;
                        if (target.Positions != null) anyPositions = true;
                        if (target.Normals != null) anyNormals = true;
                    }

                    var merged = new GltfMorphTarget { Name = targetName };
                    if (anyPositions) merged.Positions = new Vector3[totalVertices];
                    if (anyNormals) merged.Normals = new Vector3[totalVertices];

                    vertexOffset = 0;
                    foreach (GltfDocumentPrimitive primitive in primitives)
                    {
                        GltfMorphTarget target = primitive.MorphTargets[t];
                        if (target != null && merged.Positions != null && target.Positions != null)
                            Array.Copy(target.Positions, 0, merged.Positions, vertexOffset, target.Positions.Length);
                        if (target != null && merged.Normals != null && target.Normals != null)
                            Array.Copy(target.Normals, 0, merged.Normals, vertexOffset, target.Normals.Length);
                        vertexOffset += primitive.Vertices.Length;
                    }
                    morphTargets.Add(merged);
                }
            }

            var mesh = new GltfDocumentMesh
            {
                Id = NewId(),
                EditId = NewEditId(),
                Name = name ?? "MergedMesh",
                SourceMeshIndex = AllocateMeshIndex(),
                IsSourceBacked = false
            };
            var mergedPrimitive = new GltfDocumentPrimitive
            {
                Id = NewId(),
                EditId = NewEditId(),
                Mesh = mesh,
                SourcePrimitiveIndex = 0,
                Vertices = vertices,
                Indices = indices,
                MorphTargets = morphTargets,
                MaterialIndex = resolvedMaterial,
                MaterialName = resolvedMaterial >= 0 && resolvedMaterial < Model.Materials.Count
                    ? Model.Materials[resolvedMaterial].Name : null,
                HasDeclaredNormals = hasNormals,
                HasTexCoord0 = hasTexCoord0,
                HasTexCoord1 = hasTexCoord1,
                HasVertexColors = hasColors,
                HasDeclaredTangents = hasTangents,
                HasSkinAttributes = hasSkin,
                IsSourceBacked = false
            };
            mergedPrimitive.MarkEdited();
            mesh.Primitives.Add(mergedPrimitive);
            _meshes.Add(mesh);
            SyncFromDocument();
            return mesh.Id;
        }

        // Splits triangles out of a primitive. The selected triangles move to a new
        // primitive in the same mesh; the source primitive keeps the remaining triangles.
        // Both sides get compacted vertices and matching morph targets. The new primitive
        // keeps the source material unless materialIndex is given (-1 clears it). Editing
        // the mesh is shared by every node that uses it. At least one triangle must stay
        // on each side. Returns the new primitive.
        public GltfDocumentPrimitive SplitPrimitive(int primitiveId, IList<int> triangleIndices, int? materialIndex = null)
        {
            GltfDocumentPrimitive primitive = RequirePrimitive(primitiveId);
            if (primitive.Vertices == null || primitive.Vertices.Length == 0)
                throw new InvalidOperationException($"Primitive id {primitiveId} has no vertices.");
            if (primitive.Indices == null || primitive.Indices.Length == 0)
                throw new InvalidOperationException($"Primitive id {primitiveId} has no indices.");
            if (primitive.Indices.Length % 3 != 0)
                throw new InvalidOperationException($"Primitive id {primitiveId} is not a triangle list.");
            ValidateIndices(primitive.Indices, primitive.Vertices.Length);
            ValidateMorphTargets(primitive.MorphTargets, primitive.Vertices.Length);

            int triangleCount = primitive.Indices.Length / 3;
            if (triangleIndices == null) throw new ArgumentNullException(nameof(triangleIndices));
            if (triangleIndices.Count == 0 || triangleIndices.Count >= triangleCount)
                throw new ArgumentException(
                    $"Split needs between 1 and {triangleCount - 1} triangles; got {triangleIndices.Count}.", nameof(triangleIndices));

            var selected = new HashSet<int>();
            foreach (int triangle in triangleIndices)
            {
                if (triangle < 0 || triangle >= triangleCount)
                    throw new ArgumentOutOfRangeException(nameof(triangleIndices),
                        $"Triangle {triangle} is outside 0..{triangleCount - 1}.");
                if (!selected.Add(triangle))
                    throw new ArgumentException($"Triangle {triangle} appears more than once.", nameof(triangleIndices));
            }

            var remainingTriangles = new List<int>(triangleCount - selected.Count);
            for (int t = 0; t < triangleCount; t++)
                if (!selected.Contains(t)) remainingTriangles.Add(t);

            int newMaterial = materialIndex ?? primitive.MaterialIndex;
            if (newMaterial < -1 || newMaterial >= Model.Materials.Count)
                throw new ArgumentOutOfRangeException(nameof(materialIndex));

            GltfGeometryEdit.ExtractTriangles(primitive.Vertices, primitive.Indices, primitive.MorphTargets,
                triangleIndices, out GltfVertex[] selectedVertices, out int[] selectedIndices, out List<GltfMorphTarget> selectedMorphs);
            GltfGeometryEdit.ExtractTriangles(primitive.Vertices, primitive.Indices, primitive.MorphTargets,
                remainingTriangles, out GltfVertex[] remainingVertices, out int[] remainingIndices, out List<GltfMorphTarget> remainingMorphs);

            GltfDocumentMesh mesh = primitive.Mesh;
            primitive.Vertices = remainingVertices;
            primitive.Indices = remainingIndices;
            primitive.MorphTargets = remainingMorphs;
            primitive.MarkEdited();

            var added = new GltfDocumentPrimitive
            {
                Id = NewId(),
                EditId = NewEditId(),
                Mesh = mesh,
                SourcePrimitiveIndex = mesh.Primitives.Count,
                Vertices = selectedVertices,
                Indices = selectedIndices,
                MorphTargets = selectedMorphs,
                MaterialIndex = newMaterial,
                MaterialName = newMaterial >= 0 && newMaterial < Model.Materials.Count
                    ? Model.Materials[newMaterial].Name : null,
                HasDeclaredNormals = primitive.HasDeclaredNormals,
                HasTexCoord0 = primitive.HasTexCoord0,
                HasTexCoord1 = primitive.HasTexCoord1,
                HasVertexColors = primitive.HasVertexColors,
                HasDeclaredTangents = primitive.HasDeclaredTangents,
                HasSkinAttributes = primitive.HasSkinAttributes,
                VariantMappings = CloneVariantMappings(primitive.VariantMappings),
                IsSourceBacked = false
            };
            added.MarkEdited();
            mesh.Primitives.Add(added);

            SyncFromDocument();
            return added;
        }
    }
}
