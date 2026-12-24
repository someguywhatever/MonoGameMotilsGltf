using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using Matrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Core
{
    // CPU-side vertex data as parsed from the file. MonoGame converts it to its own vertex type.
    public struct GltfVertex
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector3 Tangent;
        public Vector3 BiTangent;
        public Vector4 Color;
        public Vector2 TextureCoordinate;
        public Vector2 TextureCoordinateB;
        public Vector4 BlendIndices;
        public Vector4 BlendWeights;
    }

    // Morph target deltas over the base shape.
    public sealed class GltfMorphTarget
    {
        public string Name { get; set; }
        public Vector3[] Positions { get; set; }
        public Vector3[] Normals { get; set; }

        public int VertexCount => Positions?.Length ?? Normals?.Length ?? 0;
    }

    // KHR_texture_transform's values for one texture reference.
    public struct GltfTextureUvTransform
    {
        public Vector2 Offset;
        public Vector2 Scale;
        public float Rotation;

        public static GltfTextureUvTransform Identity =>
            new GltfTextureUvTransform { Offset = Vector2.Zero, Scale = Vector2.One, Rotation = 0f };

        public bool IsIdentity =>
            Offset == Vector2.Zero && Scale == Vector2.One && Rotation == 0f;
    }

    // One parsed texture reference on a material: the glTF texture index plus its UV set and transform.
    public sealed class GltfTextureRef
    {
        public int TextureIndex { get; set; } = -1;
        public int UvSet { get; set; }
        public GltfTextureUvTransform UvTransform { get; set; } = GltfTextureUvTransform.Identity;

        public bool HasTexture => TextureIndex >= 0;
    }

    // One scene node as parsed. TRS fields are mutable so a host can pose it; MonoGame keeps its own copy.
    public class GltfNode
    {
        public string Name { get; set; }
        public int Index { get; set; }

        // Document wrapper identity and persistent editor identity. -1 for nodes made
        // outside a document.
        public int DocumentNodeId { get; set; } = -1;
        public int DocumentNodeEditId { get; set; } = -1;

        public int ParentIndex { get; set; } = -1;
        public List<int> Children { get; set; } = new List<int>();

        // The glTF mesh and skin index this node names. MeshIndex is the source glTF mesh, not a runtime mesh.
        public int? MeshIndex { get; set; }
        public int? SkinIndex { get; set; }

        public Matrix LocalTransform { get; set; } = Matrix.Identity;
        public Matrix WorldTransform { get; set; } = Matrix.Identity;
        public bool HasAuthoredMatrix { get; set; }

        public Vector3 Translation { get; set; } = Vector3.Zero;
        public Quaternion Rotation { get; set; } = Quaternion.Identity;
        public Vector3 Scale { get; set; } = Vector3.One;

        public bool IsJoint { get; set; }
        public bool HasMesh => MeshIndex.HasValue;

        // KHR_node_visibility's authored flag. Absent means visible.
        public bool IsVisible { get; set; } = true;

        // Rebuilds the local matrix from TRS, the same way an animation channel does.
        public void UpdateLocalTransform()
        {
            HasAuthoredMatrix = false;
            LocalTransform = Matrix.CreateScale(Scale) *
                             Matrix.CreateFromQuaternion(Rotation) *
                             Matrix.CreateTranslation(Translation);
        }
    }

    // One drawable mesh instance: a glTF primitive for one node that references its mesh.
    // The first node uses the glTF mesh's own data; further nodes get their own entry here.
    public class GltfMesh
    {
        public string Name { get; set; }

        // Position of this entry in GltfModel.Meshes.
        public int MeshIndex { get; set; }

        // Where it came from in the file.
        public int SourceMeshIndex { get; set; }
        public int SourcePrimitiveIndex { get; set; }
        public int SourceNodeIndex { get; set; } = -1;
        public int SkinIndex { get; set; } = -1;

        public int MaterialIndex { get; set; } = -1;
        public int DefaultMaterialIndex { get; set; } = -1;
        public string MaterialName { get; set; }

        public GltfVertex[] Vertices { get; set; }
        public int[] Indices { get; set; }

        public List<GltfMorphTarget> MorphTargets { get; set; }
        public float[] MorphWeights { get; set; }
        public float[] MorphRestWeights { get; set; }

        // The unmorphed shape; null when the primitive has no morph targets.
        public GltfVertex[] MorphBaseVertices { get; set; }

        public bool HasMorphTargets => MorphTargets != null && MorphTargets.Count > 0;

        // What the primitive declared, so the runtime can tell declared data from generated data.
        public bool HasDeclaredNormals { get; set; } = true;
        public bool HasTexCoord0 { get; set; }
        public bool HasTexCoord1 { get; set; }
        public bool HasVertexColors { get; set; }
        public bool HasDeclaredTangents { get; set; }
        public bool HasSkinAttributes { get; set; }

        // KHR_materials_variants: the primitive's mapping table.
        public List<GltfVariantMapping> VariantMappings { get; set; }

        // EXT_mesh_gpu_instancing: node-space copy matrices, or null when the file names none.
        public List<Matrix> InstanceTransforms { get; set; }

        // Document ids set by GltfDocument's Runtime view, so later phases can update a
        // Runtime mesh by document identity instead of by list position. -1 when unknown.
        public int DocumentNodeId { get; set; } = -1;
        public int DocumentMeshId { get; set; } = -1;
        public int DocumentPrimitiveId { get; set; } = -1;
        public int DocumentNodeEditId { get; set; } = -1;
        public int DocumentMeshEditId { get; set; } = -1;
        public int DocumentPrimitiveEditId { get; set; } = -1;
    }

    // KHR_materials_variants mapping on a primitive.
    public sealed class GltfVariantMapping
    {
        public int Material { get; set; }
        public List<int> Variants { get; set; } = new List<int>();
    }

    // One parsed material. Values only; texture folding and GPU upload belong to MonoGame.Motils.Gltf.Runtime.
    public class GltfMaterial
    {
        public int MaterialIndex { get; set; }
        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }
        // Position in the source JSON materials list, or -1 for a material added by the document.
        public int SourceMaterialIndex { get; internal set; } = -1;
        public string Name { get; set; }

        public Vector4 BaseColorFactor { get; set; } = Vector4.One;
        public float MetallicFactor { get; set; } = 1f;
        public float RoughnessFactor { get; set; } = 1f;

        // Average emissive factor, kept for parity with the viewer's readout; EmissiveColor is what is drawn.
        public float EmissiveFactor { get; set; }
        public Vector3 EmissiveColor { get; set; } = Vector3.Zero;

        public string AlphaMode { get; set; } = "OPAQUE";
        public float AlphaCutoff { get; set; } = 0.5f;
        public bool IsDoubleSided { get; set; }

        public bool IsUnlit { get; set; }
        public bool HasSpecularDescriptor { get; set; }
        public bool HasPbrFactorOverride { get; set; }

        // Dielectric F0 derived from KHR_materials_ior and KHR_materials_specular, and the lobe weight.
        public Vector3 DielectricSpecular { get; set; } = new Vector3(0.04f);
        public float SpecularWeight { get; set; } = 1f;
        public Vector3 SpecularColorFactor { get; set; } = Vector3.One;

        // Texture references. Null when the material names no such map.
        public GltfTextureRef BaseColorTexture { get; set; }
        public GltfTextureRef NormalTexture { get; set; }
        public GltfTextureRef MetallicRoughnessTexture { get; set; }
        public GltfTextureRef EmissiveTexture { get; set; }
        public GltfTextureRef OcclusionTexture { get; set; }
        public GltfTextureRef SpecularColorTexture { get; set; }
        public GltfTextureRef SpecularWeightTexture { get; set; }
        public GltfTextureRef ClearcoatTexture { get; set; }
        public GltfTextureRef ClearcoatRoughnessTexture { get; set; }
        public GltfTextureRef ClearcoatNormalTexture { get; set; }
        public GltfTextureRef SheenColorTexture { get; set; }
        public GltfTextureRef SheenRoughnessTexture { get; set; }
        public GltfTextureRef IridescenceTexture { get; set; }
        public GltfTextureRef IridescenceThicknessTexture { get; set; }
        public GltfTextureRef AnisotropyTexture { get; set; }
        public GltfTextureRef TransmissionTexture { get; set; }
        public GltfTextureRef ThicknessTexture { get; set; }
        public GltfTextureRef DiffuseTransmissionColorTexture { get; set; }
        public GltfTextureRef DiffuseTransmissionFactorTexture { get; set; }
        public GltfTextureRef SpecGlossDiffuseTexture { get; set; }
        public GltfTextureRef SpecGlossTexture { get; set; }

        // KHR_materials_clearcoat.
        public float ClearcoatFactor { get; set; }
        public float ClearcoatRoughnessFactor { get; set; }

        // KHR_materials_sheen.
        public Vector3 SheenColor { get; set; }
        public float SheenRoughnessFactor { get; set; }

        // KHR_materials_anisotropy.
        public float AnisotropyStrength { get; set; }
        public float AnisotropyRotation { get; set; }

        // KHR_materials_iridescence.
        public float IridescenceFactor { get; set; }
        public float IridescenceIor { get; set; } = 1.3f;
        public float IridescenceThicknessMinimum { get; set; } = 100f;
        public float IridescenceThicknessMaximum { get; set; } = 400f;

        // KHR_materials_transmission, volume, dispersion.
        public float TransmissionFactor { get; set; }
        public float TransmissionIor { get; set; } = 1.5f;
        public float Dispersion { get; set; }
        public float Thickness { get; set; }
        public Vector3 AttenuationColor { get; set; } = Vector3.One;
        public float AttenuationDistance { get; set; }
        public Vector3 MultiscatterColor { get; set; } = Vector3.Zero;

        // KHR_materials_diffuse_transmission.
        public float DiffuseTransmissionFactor { get; set; }
        public Vector3 DiffuseTransmissionColor { get; set; } = Vector3.One;

        // KHR_materials_pbrSpecularGlossiness (archived).
        public bool SpecGlossActive { get; set; }
        public Vector4 SpecGlossDiffuseFactor { get; set; } = Vector4.One;
        public Vector3 SpecGlossSpecularFactor { get; set; } = Vector3.One;
        public float SpecGlossGlossiness { get; set; } = 1f;

        // Sampler values the viewer carries: the base colour map's sampler, with fallbacks.
        public int WrapS { get; set; } = 10497;
        public int WrapT { get; set; } = 10497;
        public int MagFilter { get; set; }
        public int MinFilter { get; set; }
    }

    public sealed class GltfImage
    {
        public int ImageIndex { get; set; }
        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }
        // Position in the source JSON images list, or -1 for an image added by the document.
        public int SourceImageIndex { get; internal set; } = -1;
        public string Name { get; set; }
        public string MimeType { get; set; }
        public byte[] Bytes { get; set; }
        public int ByteCount => Bytes?.Length ?? 0;
    }

    public sealed class GltfTexture
    {
        public int Index { get; set; }
        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }
        // Position in the source JSON textures list, or -1 for a texture added by the document.
        public int SourceTextureIndex { get; internal set; } = -1;
        public string Name { get; set; }
        public int? Source { get; set; }
        public int? Sampler { get; set; }
    }

    public sealed class GltfSampler
    {
        public int? MagFilter { get; set; }
        public int? MinFilter { get; set; }
        public int WrapS { get; set; } = 10497;
        public int WrapT { get; set; } = 10497;
    }

    public sealed class GltfSkin
    {
        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }

        public string Name { get; set; }
        public List<int> JointIndices { get; set; } = new List<int>();
        public List<Matrix> InverseBindMatrices { get; set; } = new List<Matrix>();
        public int? SkeletonRootIndex { get; set; }

        // Position in the source JSON skins list, or -1 for a skin added by the document.
        public int SourceSkinIndex { get; internal set; } = -1;

        // True when the document changed the joints or bind matrices, so save writes a new
        // inverseBindMatrices accessor.
        internal bool InverseBindMatricesDirty { get; set; }
    }

    public enum GltfLightType
    {
        Point,
        Directional,
        Spot
    }

    public class GltfLight
    {
        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }

        public string Name { get; set; }
        public GltfLightType Type { get; set; } = GltfLightType.Point;
        public Vector3 Color { get; set; } = Vector3.One;
        public float Intensity { get; set; } = 1f;
        public float Range { get; set; }
        public float InnerConeAngle { get; set; }
        public float OuterConeAngle { get; set; } = MathF.PI / 4f;

        // The node that carries this light; -1 when none.
        public int NodeIndex { get; set; } = -1;

        // KHR_lights_punctual's table index.
        public int SourceLightIndex { get; set; } = -1;

        // KHR_lights_punctual's domain: inner in [0, outer], outer in [0, PI/2].
        public bool NormalizeSpotCone()
        {
            float outer = Math.Clamp(OuterConeAngle, 0f, MathF.PI / 2f);
            float inner = Math.Clamp(InnerConeAngle, 0f, outer);

            bool changed = outer != OuterConeAngle || inner != InnerConeAngle;
            OuterConeAngle = outer;
            InnerConeAngle = inner;
            return changed;
        }
    }

    // The parsed model: scene data, materials, clips and lights. No GPU or MonoGame types.
    public class GltfModel
    {
        public string Name { get; set; }
        public string FilePath { get; set; }

        // The root DTO as read, so unknown extension data stays reachable.
        public JsonGLTFRoot Root { get; set; }

        // Raw bytes of each buffer as loaded, kept so GlbWriter can write the file back.
        public byte[][] Buffers { get; set; }

        public List<GltfNode> Nodes { get; } = new List<GltfNode>();
        public List<GltfMesh> Meshes { get; } = new List<GltfMesh>();
        public List<GltfMaterial> Materials { get; } = new List<GltfMaterial>();
        public List<GltfTexture> Textures { get; } = new List<GltfTexture>();
        public List<GltfSampler> Samplers { get; } = new List<GltfSampler>();
        public List<GltfImage> Images { get; } = new List<GltfImage>();
        public List<GltfSkin> Skins { get; } = new List<GltfSkin>();
        public List<GltfAnimation> Animations { get; } = new List<GltfAnimation>();
        public List<GltfLight> Lights { get; } = new List<GltfLight>();
        public List<string> VariantNames { get; } = new List<string>();

        public List<string> ExtensionsUsed { get; set; } = new List<string>();
        public List<string> ExtensionsRequired { get; set; } = new List<string>();
        public List<int> RootNodeIndices { get; set; } = new List<int>();
        public int? DefaultSceneIndex { get; set; }
        public int SourceCameraCount { get; set; }
        public int SourceLightCount { get; set; }
        public int SourceLightReferencesDropped { get; set; }

        // One intensity scale for the whole file: 1 / the strongest light, capped at 1.
        public float LightExposure { get; set; } = 1f;

        public void SetRootNodes(IEnumerable<int> rootIndices)
        {
            if (rootIndices == null) return;
            RootNodeIndices = new List<int>(rootIndices);
        }

        // Walks the roots and rebuilds every node's local (unless authored as a matrix) and world matrix.
        public void UpdateWorldTransforms()
        {
            var visited = new bool[Nodes.Count];

            foreach (int rootIndex in RootNodeIndices)
                if (rootIndex >= 0 && rootIndex < Nodes.Count && !visited[rootIndex])
                    Walk(rootIndex, Matrix.Identity);

            void Walk(int index, Matrix parentWorld)
            {
                GltfNode node = Nodes[index];
                visited[index] = true;

                if (!node.HasAuthoredMatrix)
                    node.UpdateLocalTransform();

                node.WorldTransform = node.LocalTransform * parentWorld;

                foreach (int childIndex in node.Children)
                    if (childIndex >= 0 && childIndex < Nodes.Count && !visited[childIndex])
                        Walk(childIndex, node.WorldTransform);
            }
        }

        public void AddNode(GltfNode node)
        {
            node.Index = Nodes.Count;
            Nodes.Add(node);
        }

        public void AddLight(GltfLight light)
        {
            Lights.Add(light);
            RecomputeLightExposure();
        }

        public void RecomputeLightExposure()
        {
            float maxIntensity = 1f;
            foreach (GltfLight light in Lights)
                if (float.IsFinite(light.Intensity) && light.Intensity > maxIntensity)
                    maxIntensity = light.Intensity;

            LightExposure = 1f / maxIntensity;
        }

        // Saves this model as a GLB file. Edits to node transforms and common material
        // values are copied into the JSON before writing.
        public void SaveGlb(string filePath) => GlbWriter.Save(this, filePath);

        public byte[] ToGlbBytes() => GlbWriter.ToBytes(this);

        public IEnumerable<GltfMesh> MeshesUsingMaterial(int materialIndex)
        {
            foreach (GltfMesh mesh in Meshes)
                if (mesh.MaterialIndex == materialIndex)
                    yield return mesh;
        }

        // Samples a clip into a pose. Does not change the model.
        public GltfPose EvaluatePose(int animationIndex, float time, bool loop = true)
        {
            if (animationIndex < 0 || animationIndex >= Animations.Count) return null;
            return Animations[animationIndex].Sample(time, loop);
        }

        // The one-line count summary the viewer prints and the migration compares against.
        public string DescribeCounts(string fileName = null)
        {
            int vertices = 0, triangles = 0, morphs = 0, skinned = 0;
            var materials = new HashSet<string>(StringComparer.Ordinal);

            foreach (GltfMesh mesh in Meshes)
            {
                vertices += mesh.Vertices?.Length ?? 0;
                triangles += (mesh.Indices?.Length ?? 0) / 3;
                morphs += mesh.MorphTargets?.Count ?? 0;
                if (mesh.HasSkinAttributes) skinned++;

                if (mesh.MaterialIndex >= 0 || !string.IsNullOrEmpty(mesh.MaterialName))
                    materials.Add($"{mesh.MaterialIndex}|{mesh.MaterialName}");
            }

            var joints = new StringBuilder();
            foreach (GltfSkin skin in Skins)
            {
                if (joints.Length > 0) joints.Append(',');
                joints.Append(skin.JointIndices?.Count ?? 0);
            }

            string file = fileName ?? Name ?? string.Empty;

            return $"[counts] {file}: nodes {Nodes.Count}  meshes {Meshes.Count}  " +
                   $"vertices {vertices}  triangles {triangles}  materials {materials.Count}  " +
                   $"skins {Skins.Count}  joints {(joints.Length == 0 ? "-" : joints.ToString())}  " +
                   $"skinned {skinned}  clips {Animations.Count}  morphs {morphs}";
        }
    }
}
