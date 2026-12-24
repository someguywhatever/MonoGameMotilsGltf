using System;
using System.Collections.Generic;
using System.Linq;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Result of RuntimeModel.CheckDocumentSync.
    public sealed class RuntimeDocumentSyncResult
    {
        public IReadOnlyList<string> ReloadReasons { get; }

        public RuntimeDocumentSyncResult(IReadOnlyList<string> reloadReasons)
        {
            ReloadReasons = reloadReasons ?? Array.Empty<string>();
        }

        // True when at least one structural change cannot be applied in place and the
        // RuntimeModel must be built again from the document.
        public bool NeedsReload => ReloadReasons.Count > 0;

        // True when existing update methods are enough to push the document edits.
        public bool CanUpdateInPlace => ReloadReasons.Count == 0;
    }

    // The Runtime update/reload contract.
    //
    // Load a RuntimeModel with GLTFLoader.Load(GltfDocument) (or LoadCpu) so it is bound
    // to the document. After edits, call CheckDocumentSync(document).
    //
    // Updates that can be applied in place (NeedsReload == false):
    //   - node transform, visibility, name, morph weights: UpdateDocumentNode(document, nodeId)
    //   - primitive geometry and morph arrays: UpdatePrimitive(document, meshId, primitiveId[, nodeId])
    //   - material values and texture references: UpdateMaterial(index) or UpdateAllMaterials()
    //   - image bytes: UpdateImage(imageIndex, image)
    //   - animation clips added, edited or removed: UpdateAnimations(document)
    //   - direct morph weight change: SetNodeMorphWeights(runtimeMeshIndex, weights)
    //
    // Changes that require a new RuntimeModel (NeedsReload == true):
    //   - node added, removed, reordered, reparented, or its mesh or skin link changed
    //   - scene roots changed
    //   - mesh or primitive added, removed or reordered
    //   - a primitive's material assignment changed
    //   - material, texture, image, skin or light list changed
    //   - skin definition changed (joints, inverse bind matrices or skeleton root)
    //   - light definition changed (values or the node that carries it)
    //
    // To reload: dispose the old model or actor, then load the model again and bind it.
    public sealed partial class RuntimeModel
    {
        private DocumentBinding _documentBinding;

        private sealed class SkinSnapshot
        {
            public GltfSkin Skin;
            public int[] Joints;
            public System.Numerics.Matrix4x4[] InverseBindMatrices;
            public int? SkeletonRoot;

            public static SkinSnapshot Capture(GltfSkin skin)
            {
                return new SkinSnapshot
                {
                    Skin = skin,
                    Joints = skin?.JointIndices != null ? skin.JointIndices.ToArray() : Array.Empty<int>(),
                    InverseBindMatrices = skin?.InverseBindMatrices != null
                        ? skin.InverseBindMatrices.ToArray()
                        : Array.Empty<System.Numerics.Matrix4x4>(),
                    SkeletonRoot = skin?.SkeletonRootIndex
                };
            }

            public bool Matches(GltfSkin current)
            {
                if (!ReferenceEquals(Skin, current)) return false;
                if (current == null) return true;
                int[] joints = current.JointIndices != null ? current.JointIndices.ToArray() : Array.Empty<int>();
                System.Numerics.Matrix4x4[] matrices = current.InverseBindMatrices != null
                    ? current.InverseBindMatrices.ToArray()
                    : Array.Empty<System.Numerics.Matrix4x4>();
                return current.SkeletonRootIndex == SkeletonRoot &&
                       joints.SequenceEqual(Joints) &&
                       matrices.SequenceEqual(InverseBindMatrices);
            }
        }

        private sealed class LightSnapshot
        {
            public GltfLight Light;
            public string Name;
            public GltfLightType Type;
            public System.Numerics.Vector3 Color;
            public float Intensity;
            public float Range;
            public float InnerConeAngle;
            public float OuterConeAngle;
            public int NodeIndex;

            public static LightSnapshot Capture(GltfLight light)
            {
                if (light == null) return new LightSnapshot();
                return new LightSnapshot
                {
                    Light = light,
                    Name = light.Name,
                    Type = light.Type,
                    Color = light.Color,
                    Intensity = light.Intensity,
                    Range = light.Range,
                    InnerConeAngle = light.InnerConeAngle,
                    OuterConeAngle = light.OuterConeAngle,
                    NodeIndex = light.NodeIndex
                };
            }

            public bool Matches(GltfLight current)
            {
                if (!ReferenceEquals(Light, current)) return false;
                if (current == null) return true;
                return current.Name == Name && current.Type == Type && current.Color == Color &&
                       current.Intensity == Intensity && current.Range == Range &&
                       current.InnerConeAngle == InnerConeAngle && current.OuterConeAngle == OuterConeAngle &&
                       current.NodeIndex == NodeIndex;
            }
        }

        private sealed class DocumentBinding
        {
            public GltfDocument Document;
            public List<GltfDocumentNode> Nodes;
            public List<GltfDocumentNode> Parents;
            public List<GltfDocumentMesh> NodeMeshes;
            public List<int?> NodeSkins;
            public List<GltfDocumentNode> Roots;
            public List<GltfDocumentMesh> Meshes;
            public Dictionary<GltfDocumentMesh, List<GltfDocumentPrimitive>> Primitives;
            public Dictionary<GltfDocumentPrimitive, int> PrimitiveMaterials;
            public List<GltfMaterial> Materials;
            public List<GltfTexture> Textures;
            public List<GltfImage> Images;
            public List<LightSnapshot> Lights;
            public List<SkinSnapshot> Skins;

            public static DocumentBinding Capture(GltfDocument document)
            {
                var binding = new DocumentBinding
                {
                    Document = document,
                    Nodes = new List<GltfDocumentNode>(document.Nodes),
                    Parents = new List<GltfDocumentNode>(),
                    NodeMeshes = new List<GltfDocumentMesh>(),
                    NodeSkins = new List<int?>(),
                    Roots = new List<GltfDocumentNode>(document.SceneRoots),
                    Meshes = new List<GltfDocumentMesh>(document.Meshes),
                    Primitives = new Dictionary<GltfDocumentMesh, List<GltfDocumentPrimitive>>(),
                    PrimitiveMaterials = new Dictionary<GltfDocumentPrimitive, int>(),
                    Materials = new List<GltfMaterial>(document.Model.Materials),
                    Textures = new List<GltfTexture>(document.Model.Textures),
                    Images = new List<GltfImage>(document.Model.Images),
                    Lights = new List<LightSnapshot>(),
                    Skins = new List<SkinSnapshot>()
                };

                foreach (GltfDocumentNode node in document.Nodes)
                {
                    binding.Parents.Add(node.Parent);
                    binding.NodeMeshes.Add(node.Mesh);
                    binding.NodeSkins.Add(node.Node.SkinIndex);
                }
                foreach (GltfDocumentMesh mesh in document.Meshes)
                {
                    binding.Primitives[mesh] = new List<GltfDocumentPrimitive>(mesh.Primitives);
                    foreach (GltfDocumentPrimitive primitive in mesh.Primitives)
                        binding.PrimitiveMaterials[primitive] = primitive.MaterialIndex;
                }
                foreach (GltfSkin skin in document.Model.Skins)
                    binding.Skins.Add(SkinSnapshot.Capture(skin));
                foreach (GltfLight light in document.Model.Lights)
                    binding.Lights.Add(LightSnapshot.Capture(light));

                return binding;
            }
        }

        // Records the current document structure as the state this RuntimeModel matches.
        // GLTFLoader.Load(GltfDocument) calls this. Call it again only after you rebuild
        // the RuntimeModel from the document.
        public void BindDocument(GltfDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            _documentBinding = DocumentBinding.Capture(document);
        }

        public bool IsBoundToDocument(GltfDocument document) =>
            document != null && _documentBinding != null && ReferenceEquals(_documentBinding.Document, document);

        // Compares the document with the structure this RuntimeModel was built from.
        // An empty ReloadReasons list means the existing update methods can apply the edits.
        public RuntimeDocumentSyncResult CheckDocumentSync(GltfDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            var reasons = new List<string>();
            DocumentBinding bound = _documentBinding;
            if (bound == null)
            {
                reasons.Add("The RuntimeModel is not bound to a document. Load it with GLTFLoader.Load(GltfDocument) or call BindDocument first.");
                return new RuntimeDocumentSyncResult(reasons);
            }
            if (!ReferenceEquals(bound.Document, document))
            {
                reasons.Add("The document is not the document this RuntimeModel was bound to.");
                return new RuntimeDocumentSyncResult(reasons);
            }

            // Nodes: membership, order, hierarchy, mesh and skin links.
            if (document.Nodes.Count != bound.Nodes.Count || Nodes.Count != bound.Nodes.Count)
            {
                reasons.Add($"Node count changed from {bound.Nodes.Count} to {document.Nodes.Count}. Reload the model.");
            }
            else
            {
                bool nodeOrder = false, reparented = false, meshLink = false, skinLink = false;
                for (int i = 0; i < document.Nodes.Count; i++)
                {
                    GltfDocumentNode node = document.Nodes[i];
                    if (!ReferenceEquals(node, bound.Nodes[i])) nodeOrder = true;
                    if (!ReferenceEquals(node.Parent, bound.Parents[i])) reparented = true;
                    if (!ReferenceEquals(node.Mesh, bound.NodeMeshes[i])) meshLink = true;
                    if (node.Node.SkinIndex != bound.NodeSkins[i]) skinLink = true;
                }
                if (nodeOrder) reasons.Add("Nodes were added, removed or reordered in the node array. Reload the model.");
                if (reparented) reasons.Add("A node was reparented. Reload the model.");
                if (meshLink) reasons.Add("A node's mesh link changed. Reload the model.");
                if (skinLink) reasons.Add("A node's skin link changed. Reload the model.");
            }

            // Scene roots.
            if (document.SceneRoots.Count != bound.Roots.Count)
            {
                reasons.Add("Scene roots changed. Reload the model.");
            }
            else
            {
                for (int i = 0; i < bound.Roots.Count; i++)
                {
                    if (!ReferenceEquals(document.SceneRoots[i], bound.Roots[i]))
                    {
                        reasons.Add("Scene roots changed. Reload the model.");
                        break;
                    }
                }
            }

            // Meshes, primitives and material assignments.
            if (document.Meshes.Count != bound.Meshes.Count)
            {
                reasons.Add($"Mesh count changed from {bound.Meshes.Count} to {document.Meshes.Count}. Reload the model.");
            }
            else
            {
                bool meshOrder = false, primitiveChange = false, materialAssignment = false;
                for (int m = 0; m < document.Meshes.Count; m++)
                {
                    GltfDocumentMesh mesh = document.Meshes[m];
                    if (!ReferenceEquals(mesh, bound.Meshes[m]))
                    {
                        meshOrder = true;
                        continue;
                    }

                    List<GltfDocumentPrimitive> primitives = bound.Primitives[mesh];
                    if (mesh.Primitives.Count != primitives.Count)
                    {
                        primitiveChange = true;
                        continue;
                    }
                    for (int p = 0; p < primitives.Count; p++)
                    {
                        GltfDocumentPrimitive primitive = mesh.Primitives[p];
                        if (!ReferenceEquals(primitive, primitives[p]))
                        {
                            primitiveChange = true;
                            continue;
                        }
                        if (bound.PrimitiveMaterials.TryGetValue(primitive, out int material) &&
                            primitive.MaterialIndex != material)
                            materialAssignment = true;
                    }
                }
                if (meshOrder) reasons.Add("Meshes were added, removed or reordered. Reload the model.");
                if (primitiveChange) reasons.Add("A mesh's primitives were added, removed or reordered. Reload the model.");
                if (materialAssignment) reasons.Add("A primitive's material assignment changed. Reload the model.");
            }

            if (!SameReferences(document.Model.Materials, bound.Materials))
                reasons.Add("The material list changed (added, removed or reordered). Reload the model.");
            if (!SameReferences(document.Model.Textures, bound.Textures))
                reasons.Add("The texture list changed (added, removed or reordered). Reload the model.");
            if (!SameReferences(document.Model.Images, bound.Images))
                reasons.Add("The image list changed (added, removed or reordered). Reload the model.");
            if (document.Model.Lights.Count != bound.Lights.Count)
            {
                reasons.Add("The light list changed. Reload the model.");
            }
            else
            {
                for (int i = 0; i < bound.Lights.Count; i++)
                {
                    if (!bound.Lights[i].Matches(document.Model.Lights[i]))
                    {
                        reasons.Add("A light definition changed. Reload the model.");
                        break;
                    }
                }
            }

            if (document.Model.Skins.Count != bound.Skins.Count)
            {
                reasons.Add("The skin list changed. Reload the model.");
            }
            else
            {
                for (int s = 0; s < bound.Skins.Count; s++)
                {
                    if (!bound.Skins[s].Matches(document.Model.Skins[s]))
                    {
                        reasons.Add("A skin definition changed. Reload the model.");
                        break;
                    }
                }
            }

            return new RuntimeDocumentSyncResult(reasons);
        }

        private static bool SameReferences<T>(List<T> current, List<T> bound) where T : class
        {
            if (current == null || bound == null) return ReferenceEquals(current, bound);
            if (current.Count != bound.Count) return false;
            for (int i = 0; i < current.Count; i++)
                if (!ReferenceEquals(current[i], bound[i])) return false;
            return true;
        }
    }
}
