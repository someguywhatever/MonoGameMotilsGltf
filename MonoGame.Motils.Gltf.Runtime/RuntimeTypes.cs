using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // The vertex layout the model shaders read: position, colour, two UV sets, normal, tangent,
    // bitangent and four skin entries.
    public struct VertexPositionColorNormalTextureTangentWeights : IVertexType
    {
        public Vector3 Position;
        public Vector4 Color;
        public Vector2 TextureCoordinate;
        public Vector2 TextureCoordinateB;
        public Vector3 Normal;
        public Vector3 Tangent;
        public Vector3 BiTangent;
        public Vector4 BlendIndices;
        public Vector4 BlendWeights;

        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector4, VertexElementUsage.Color, 0),
            new VertexElement(28, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(36, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 1),
            new VertexElement(44, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(56, VertexElementFormat.Vector3, VertexElementUsage.Normal, 1),
            new VertexElement(68, VertexElementFormat.Vector3, VertexElementUsage.Normal, 2),
            new VertexElement(80, VertexElementFormat.Vector4, VertexElementUsage.BlendIndices, 0),
            new VertexElement(96, VertexElementFormat.Vector4, VertexElementUsage.BlendWeight, 0)
        );

        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
    }

    // Stream 1 of an instanced draw: the four rows of one world matrix. Geometry owns
    // TEXCOORD0..1, so the rows live on TEXCOORD2..5 at instance frequency.
    public struct InstanceTransformVertex : IVertexType
    {
        public Vector4 Row0;
        public Vector4 Row1;
        public Vector4 Row2;
        public Vector4 Row3;

        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration
        (
            new VertexElement(0, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2),
            new VertexElement(16, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 3),
            new VertexElement(32, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 4),
            new VertexElement(48, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 5)
        );

        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;

        public static InstanceTransformVertex FromMatrix(Matrix world)
        {
            return new InstanceTransformVertex
            {
                Row0 = new Vector4(world.M11, world.M12, world.M13, world.M14),
                Row1 = new Vector4(world.M21, world.M22, world.M23, world.M24),
                Row2 = new Vector4(world.M31, world.M32, world.M33, world.M34),
                Row3 = new Vector4(world.M41, world.M42, world.M43, world.M44)
            };
        }
    }

    public enum MeshPass
    {
        All,
        Opaque,
        Transmissive
    }

    public class RuntimeNode
    {
        public string Name { get; set; }
        public int Index { get; set; }

        // Document identity copied from Core. -1 for hand-built nodes.
        public int DocumentNodeId { get; set; } = -1;
        public int DocumentNodeEditId { get; set; } = -1;
        public RuntimeNode Parent { get; set; }
        public List<RuntimeNode> Children { get; set; } = new List<RuntimeNode>();

        // The glTF mesh index this node names, not the runtime mesh index.
        public int? MeshIndex { get; set; }
        public int? SkinIndex { get; set; }

        public Matrix LocalTransform { get; set; } = Matrix.Identity;
        public Matrix WorldTransform { get; set; } = Matrix.Identity;

        public bool HasRestPose;
        public Vector3 RestTranslation;
        public Quaternion RestRotation;
        public Vector3 RestScale;

        public bool HasBindPose;
        public Vector3 BindTranslation;
        public Quaternion BindRotation = Quaternion.Identity;
        public Vector3 BindWorldTranslation;

        // A node authored with node.matrix keeps that exact matrix; the TRS fields describe it.
        public bool HasAuthoredMatrix { get; set; }

        public Vector3 Translation { get; set; } = Vector3.Zero;
        public Quaternion Rotation { get; set; } = Quaternion.Identity;
        public Vector3 Scale { get; set; } = Vector3.One;

        public bool IsJoint { get; set; }
        public bool HasMesh { get; set; }

        // KHR_node_visibility: absent means visible.
        public bool IsVisible { get; set; } = true;

        public bool IsEffectivelyVisible
        {
            get
            {
                for (RuntimeNode current = this; current != null; current = current.Parent)
                {
                    if (!current.IsVisible) return false;
                }

                return true;
            }
        }

        public void UpdateLocalTransform()
        {
            HasAuthoredMatrix = false;
            LocalTransform = Matrix.CreateScale(Scale) *
                             Matrix.CreateFromQuaternion(Rotation) *
                             Matrix.CreateTranslation(Translation);
        }

        public void UpdateWorldTransform()
        {
            if (!HasAuthoredMatrix)
                UpdateLocalTransform();

            WorldTransform = Parent != null ? LocalTransform * Parent.WorldTransform : LocalTransform;
        }
    }

    public enum RuntimeLightType
    {
        Point,
        Directional,
        Spot
    }

    public class RuntimeLight
    {
        public string Name { get; set; }
        public RuntimeLightType Type { get; set; } = RuntimeLightType.Point;
        public Vector3 Color { get; set; } = Vector3.One;
        public float Intensity { get; set; } = 1f;
        public float Range { get; set; }
        public float InnerConeAngle { get; set; }
        public float OuterConeAngle { get; set; } = MathHelper.PiOver4;
        public RuntimeNode Node { get; set; }
        public int SourceLightIndex { get; set; } = -1;

        public bool NormalizeSpotCone()
        {
            float outer = Math.Clamp(OuterConeAngle, 0f, MathHelper.PiOver2);
            float inner = Math.Clamp(InnerConeAngle, 0f, outer);

            bool changed = outer != OuterConeAngle || inner != InnerConeAngle;
            OuterConeAngle = outer;
            InnerConeAngle = inner;
            return changed;
        }

        public Vector3 WorldPosition =>
            Node != null ? Node.WorldTransform.Translation : Vector3.Zero;

        public Vector3 WorldPositionIn(Matrix place) => Vector3.Transform(WorldPosition, place);

        public Vector3 WorldDirectionIn(Matrix place)
        {
            if (place == Matrix.Identity) return WorldDirection;

            Vector3 travel = Vector3.TransformNormal(WorldDirection, place);
            return travel.LengthSquared() > 1e-12f ? Vector3.Normalize(travel) : WorldDirection;
        }

        // glTF points a node's -Z away from it.
        public Vector3 WorldDirection
        {
            get
            {
                if (Node == null)
                    return new Vector3(0f, 0f, -1f);

                Vector3 forward = Vector3.TransformNormal(new Vector3(0f, 0f, -1f), Node.WorldTransform);
                return forward.LengthSquared() > 1e-12f
                    ? Vector3.Normalize(forward)
                    : new Vector3(0f, 0f, -1f);
            }
        }
    }

    public class RuntimeBone
    {
        public string Name { get; set; }
        public int NodeIndex { get; set; }
        public int MeshIndex { get; set; }
        public int BoneIndexInMesh { get; set; }
        public Matrix InverseBindMatrix { get; set; }
        public RuntimeNode Node { get; set; }
    }

    public class RuntimeSkin
    {
        public string Name { get; set; }
        public List<int> JointIndices { get; set; } = new List<int>();
        public List<RuntimeNode> Joints { get; set; } = new List<RuntimeNode>();
        public List<Matrix> InverseBindMatrices { get; set; } = new List<Matrix>();
        public int? SkeletonRootIndex { get; set; }
    }

    // Morph target deltas in MonoGame types.
    public sealed class RuntimeMorphTarget
    {
        public string Name { get; set; }
        public Vector3[] Positions { get; set; }
        public Vector3[] Normals { get; set; }

        public int VertexCount => Positions?.Length ?? Normals?.Length ?? 0;
    }

    public sealed class RuntimeVariantMapping
    {
        public int MaterialIndex { get; }
        public List<int> Variants { get; }

        public RuntimeVariantMapping(int materialIndex, List<int> variants)
        {
            MaterialIndex = materialIndex;
            Variants = variants;
        }
    }

    public class RuntimeMesh
    {
        public string Name { get; set; }
        public int MeshIndex { get; set; }

        // Document ids copied from the Core GltfMesh entry, so updates can find this mesh.
        public int DocumentNodeId { get; set; } = -1;
        public int DocumentMeshId { get; set; } = -1;
        public int DocumentPrimitiveId { get; set; } = -1;

        // Persistent editor identities. They survive save and reload, so a selection
        // can be mapped onto a reloaded model.
        public int DocumentNodeEditId { get; set; } = -1;
        public int DocumentMeshEditId { get; set; } = -1;
        public int DocumentPrimitiveEditId { get; set; } = -1;

        public List<RuntimeMorphTarget> MorphTargets { get; set; }
        public float[] MorphWeights { get; set; }
        public float[] MorphRestWeights { get; set; }
        public VertexPositionColorNormalTextureTangentWeights[] MorphBaseVertices { get; set; }
        public bool MorphDirty { get; set; }

        // Bumped when morphed vertices change, so pick acceleration caches rebuild.
        internal int GeometryVersion { get; private set; }

        public bool HasMorphTargets => MorphTargets != null && MorphTargets.Count > 0;

        public RuntimeNode MeshNode { get; set; }
        public VertexPositionColorNormalTextureTangentWeights[] Vertices { get; set; }
        public int[] Indices { get; set; }

        public int MaterialIndex { get; set; } = -1;
        public string MaterialName { get; set; }

        public int DefaultMaterialIndex { get; set; } = -1;
        public List<RuntimeVariantMapping> VariantMappings { get; set; }

        // Maps folded for this mesh; the file's shared images are not in this list.
        private List<Texture2D> _ownedTextures = new List<Texture2D>();
        public List<Texture2D> OwnedTextures => _ownedTextures;

        // Everything ApplyMaterial can write, back to the no-material defaults.
        public void ResetMaterialState()
        {
            MaterialName = null;

            BaseColorFactor = Vector4.One;
            MetallicFactor = 0.1f;
            RoughnessFactor = 0.5f;
            EmissiveFactor = 0f;
            EmissiveColor = Vector3.Zero;

            BaseColorTexture = null;
            NormalTexture = null;
            MetallicRoughnessTexture = null;
            EmissiveTexture = null;
            OcclusionTexture = null;
            HasOcclusion = false;

            SpecularTexture = null;
            SpecularWeightTexture = null;
            SpecularColorChannel = false;
            SpecularAlphaChannel = false;

            ClearcoatFactor = 0f;
            ClearcoatRoughnessFactor = 0f;
            ClearcoatTexture = null;
            ClearcoatRoughnessTexture = null;
            ClearcoatNormalTexture = null;
            ClearcoatUvSet = 0;
            ClearcoatNormalUvSet = 0;
            ClearcoatUv = TextureUvTransform.Identity;
            ClearcoatNormalUv = TextureUvTransform.Identity;
            ClearcoatFactorChannel = false;
            ClearcoatRoughnessChannel = false;

            SheenColor = Vector3.Zero;
            SheenRoughnessFactor = 0f;
            SheenColorTexture = null;
            SheenRoughnessTexture = null;
            SheenColorChannel = false;
            SheenRoughnessChannel = false;
            SheenUvSet = 0;
            SheenUv = TextureUvTransform.Identity;

            AnisotropyStrength = 0f;
            AnisotropyRotation = 0f;
            AnisotropyTexture = null;
            AnisotropyUvSet = 0;
            AnisotropyUv = TextureUvTransform.Identity;

            IridescenceFactor = 0f;
            IridescenceIor = 1.3f;
            IridescenceThicknessMinimum = 100f;
            IridescenceThicknessMaximum = 400f;
            IridescenceTexture = null;
            IridescenceTextureRoleColor = false;
            IridescenceTextureRoleThickness = false;
            IridescenceUvSet = 0;
            IridescenceUv = TextureUvTransform.Identity;

            AlphaMode = "OPAQUE";
            AlphaCutoff = 0.5f;
            IsDoubleSided = false;

            TransmissionFactor = 0f;
            TransmissionIor = 1.5f;
            Dispersion = 0f;
            Thickness = 0f;
            AttenuationColor = Vector3.One;
            AttenuationDistance = 0f;
            ThicknessTexture = null;
            ThicknessUvSet = 0;
            ThicknessUv = TextureUvTransform.Identity;
            HasThicknessChannel = false;
            HasTransmissionMaskChannel = false;

            DiffuseTransmissionFactor = 0f;
            DiffuseTransmissionColor = Vector3.One;
            DiffuseTransmissionColorTexture = null;
            DiffuseTransmissionFactorTexture = null;
            DiffuseTransmissionColorChannel = false;
            DiffuseTransmissionFactorChannel = false;
            DiffuseTransmissionUvSet = 0;
            DiffuseTransmissionUv = TextureUvTransform.Identity;

            TransmissionTexture = null;
            TransmissionUvSet = 0;
            TransmissionUv = TextureUvTransform.Identity;

            SpecGlossTexture = null;

            DielectricSpecular = new Vector3(0.04f);
            SpecularWeight = 1f;

            BaseColorUvSet = 0;
            NormalUvSet = 0;
            MetalRoughUvSet = 0;
            EmissiveUvSet = 0;
            OcclusionUvSet = 0;
            SpecularUvSet = 0;
            BaseColorUv = TextureUvTransform.Identity;
            NormalUv = TextureUvTransform.Identity;
            MetalRoughUv = TextureUvTransform.Identity;
            EmissiveUv = TextureUvTransform.Identity;
            OcclusionUv = TextureUvTransform.Identity;
            SpecularUv = TextureUvTransform.Identity;

            HasSpecularDescriptor = false;
            HasPbrFactorOverride = false;
            IsUnlit = false;
            WrapS = 10497;
            WrapT = 10497;
            MagFilter = 0;
            MinFilter = 0;
        }

        public List<RuntimeBone> Bones { get; set; } = new List<RuntimeBone>();

        public const int MaxBoneMatrices = 256;
        public Matrix[] BoneMatrices { get; set; } = CreateIdentityBoneMatrices(MaxBoneMatrices);

        private static Matrix[] CreateIdentityBoneMatrices(int length)
        {
            var matrices = new Matrix[length];
            for (int i = 0; i < length; i++) matrices[i] = Matrix.Identity;
            return matrices;
        }

        public const int BonePaletteWidth = 256;
        public Texture2D BonePaletteTexture { get; private set; }

        private Vector4[] _bonePaletteData;
        private bool _bonePaletteReported;

        public bool UploadBonePalette(GraphicsDevice device)
        {
            if (BoneMatrices == null || Bones == null || Bones.Count <= MaxBoneMatrices)
                return false;

            int joints = BoneMatrices.Length;
            int rows = ((joints + BonePaletteWidth - 1) / BonePaletteWidth) * 4;
            int texels = rows * BonePaletteWidth;

            if (BonePaletteTexture == null || BonePaletteTexture.IsDisposed ||
                BonePaletteTexture.Width != BonePaletteWidth || BonePaletteTexture.Height != rows)
            {
                if (BonePaletteTexture != null)
                {
                    // The old texture leaves the owned list with the swap, so releasing the
                    // mesh later cannot count it twice.
                    OwnedTextures.Remove(BonePaletteTexture);
                    if (!BonePaletteTexture.IsDisposed) BonePaletteTexture.Dispose();
                }
                BonePaletteTexture = new Texture2D(device, BonePaletteWidth, rows, false, SurfaceFormat.Vector4);
                OwnedTextures.Add(BonePaletteTexture);
                _bonePaletteData = null;
            }

            if (_bonePaletteData == null || _bonePaletteData.Length != texels)
                _bonePaletteData = new Vector4[texels];

            for (int i = 0; i < joints; i++)
            {
                Matrix m = BoneMatrices[i];
                int at = (i / BonePaletteWidth) * BonePaletteWidth * 4 + (i % BonePaletteWidth);
                _bonePaletteData[at] = new Vector4(m.M11, m.M12, m.M13, m.M14);
                _bonePaletteData[at + BonePaletteWidth] = new Vector4(m.M21, m.M22, m.M23, m.M24);
                _bonePaletteData[at + BonePaletteWidth * 2] = new Vector4(m.M31, m.M32, m.M33, m.M34);
                _bonePaletteData[at + BonePaletteWidth * 3] = new Vector4(m.M41, m.M42, m.M43, m.M44);
            }

            BonePaletteTexture.SetData(_bonePaletteData);

            if (!_bonePaletteReported)
            {
                _bonePaletteReported = true;
                MonoGame.Motils.Gltf.Core.Log.Line(
                    $"[skin] '{Name}' reads the bone palette texture: {joints} joints, " +
                    $"{rows} rows of {BonePaletteWidth} texels");
            }

            return true;
        }

        public Vector4 BaseColorFactor { get; set; } = Vector4.One;
        public float MetallicFactor { get; set; } = 0.1f;
        public float RoughnessFactor { get; set; } = 0.5f;
        public float EmissiveFactor { get; set; }

        // Drops every material and palette texture reference after their uses are
        // released, so a stale reference cannot reach a draw call.
        public void ClearReleasedTextureReferences()
        {
            BaseColorTexture = null;
            NormalTexture = null;
            MetallicRoughnessTexture = null;
            EmissiveTexture = null;
            OcclusionTexture = null;
            SpecularTexture = null;
            SpecularWeightTexture = null;
            ClearcoatTexture = null;
            ClearcoatRoughnessTexture = null;
            ClearcoatNormalTexture = null;
            SheenColorTexture = null;
            SheenRoughnessTexture = null;
            AnisotropyTexture = null;
            IridescenceTexture = null;
            ThicknessTexture = null;
            DiffuseTransmissionColorTexture = null;
            DiffuseTransmissionFactorTexture = null;
            TransmissionTexture = null;
            SpecGlossTexture = null;
            BonePaletteTexture = null;
            _bonePaletteData = null;
        }

        public Texture2D BaseColorTexture { get; set; }
        public Texture2D NormalTexture { get; set; }
        public Texture2D MetallicRoughnessTexture { get; set; }
        public Texture2D EmissiveTexture { get; set; }
        public Texture2D OcclusionTexture { get; set; }
        public bool HasOcclusion { get; set; }

        public Texture2D SpecularTexture { get; set; }
        public Texture2D SpecularWeightTexture { get; set; }
        public bool SpecularColorChannel { get; set; }
        public bool SpecularAlphaChannel { get; set; }

        public float ClearcoatFactor { get; set; }
        public float ClearcoatRoughnessFactor { get; set; }
        public Texture2D ClearcoatTexture { get; set; }
        public Texture2D ClearcoatRoughnessTexture { get; set; }
        public Texture2D ClearcoatNormalTexture { get; set; }
        public int ClearcoatUvSet { get; set; }
        public int ClearcoatNormalUvSet { get; set; }
        public TextureUvTransform ClearcoatUv = TextureUvTransform.Identity;
        public TextureUvTransform ClearcoatNormalUv = TextureUvTransform.Identity;
        public bool ClearcoatFactorChannel { get; set; }
        public bool ClearcoatRoughnessChannel { get; set; }

        public Vector3 SheenColor { get; set; }
        public float SheenRoughnessFactor { get; set; }
        public Texture2D SheenColorTexture { get; set; }
        public Texture2D SheenRoughnessTexture { get; set; }
        public bool SheenColorChannel { get; set; }
        public bool SheenRoughnessChannel { get; set; }
        public int SheenUvSet { get; set; }
        public TextureUvTransform SheenUv = TextureUvTransform.Identity;

        public float AnisotropyStrength { get; set; }
        public float AnisotropyRotation { get; set; }
        public Texture2D AnisotropyTexture { get; set; }
        public int AnisotropyUvSet { get; set; }
        public TextureUvTransform AnisotropyUv = TextureUvTransform.Identity;

        public float IridescenceFactor { get; set; }
        public float IridescenceIor { get; set; } = 1.3f;
        public float IridescenceThicknessMinimum { get; set; } = 100f;
        public float IridescenceThicknessMaximum { get; set; } = 400f;
        public Texture2D IridescenceTexture { get; set; }
        public bool IridescenceTextureRoleColor { get; set; }
        public bool IridescenceTextureRoleThickness { get; set; }
        public int IridescenceUvSet { get; set; }
        public TextureUvTransform IridescenceUv = TextureUvTransform.Identity;

        public string AlphaMode { get; set; } = "OPAQUE";
        public float AlphaCutoff { get; set; } = 0.5f;
        public bool IsDoubleSided { get; set; }

        public float TransmissionFactor { get; set; }
        public float TransmissionIor { get; set; } = 1.5f;
        public float Dispersion { get; set; }
        public float Thickness { get; set; }
        public Vector3 AttenuationColor { get; set; } = Vector3.One;
        public float AttenuationDistance { get; set; }
        public Texture2D ThicknessTexture { get; set; }
        public int ThicknessUvSet { get; set; }
        public TextureUvTransform ThicknessUv = TextureUvTransform.Identity;
        public bool HasThicknessChannel { get; set; }
        public bool HasTransmissionMaskChannel { get; set; }
        public Vector3 MultiscatterColor { get; set; } = Vector3.Zero;

        public float DiffuseTransmissionFactor { get; set; }
        public Vector3 DiffuseTransmissionColor { get; set; } = Vector3.One;
        public Texture2D DiffuseTransmissionColorTexture { get; set; }
        public Texture2D DiffuseTransmissionFactorTexture { get; set; }
        public bool DiffuseTransmissionColorChannel { get; set; }
        public bool DiffuseTransmissionFactorChannel { get; set; }
        public int DiffuseTransmissionUvSet { get; set; }
        public TextureUvTransform DiffuseTransmissionUv = TextureUvTransform.Identity;

        public Texture2D TransmissionTexture { get; set; }
        public int TransmissionUvSet { get; set; }
        public TextureUvTransform TransmissionUv = TextureUvTransform.Identity;

        // specular-glossiness map, held only until it is folded into base colour and metal/rough.
        public Texture2D SpecGlossTexture { get; set; }

        public Vector3 DielectricSpecular { get; set; } = new Vector3(0.04f);
        public float SpecularWeight { get; set; } = 1f;
        public Vector3 EmissiveColor { get; set; } = Vector3.Zero;

        public int BaseColorUvSet { get; set; }
        public int NormalUvSet { get; set; }
        public int MetalRoughUvSet { get; set; }
        public int EmissiveUvSet { get; set; }
        public int OcclusionUvSet { get; set; }
        public int SpecularUvSet { get; set; }

        public struct TextureUvTransform
        {
            public Vector2 Offset;
            public Vector2 Scale;
            public float Rotation;

            public static TextureUvTransform Identity =>
                new TextureUvTransform { Offset = Vector2.Zero, Scale = Vector2.One, Rotation = 0f };

            public bool IsIdentity =>
                Offset == Vector2.Zero && Scale == Vector2.One && Rotation == 0f;

            // Rotation rides in the fourth component of the offset vector.
            public static void Apply(Effect effect, string prefix, TextureUvTransform transform)
            {
                effect.Parameters[prefix + "UvTransform"]?.SetValue(
                    new Vector4(transform.Offset.X, transform.Offset.Y, transform.Rotation, 0f));
                effect.Parameters[prefix + "UvScale"]?.SetValue(transform.Scale);
            }
        }

        public TextureUvTransform BaseColorUv = TextureUvTransform.Identity;
        public TextureUvTransform NormalUv = TextureUvTransform.Identity;
        public TextureUvTransform MetalRoughUv = TextureUvTransform.Identity;
        public TextureUvTransform EmissiveUv = TextureUvTransform.Identity;
        public TextureUvTransform OcclusionUv = TextureUvTransform.Identity;
        public TextureUvTransform SpecularUv = TextureUvTransform.Identity;

        public static string UvSlotForTextureName(string textureName)
        {
            switch (textureName)
            {
                case "baseColorTexture": return "BaseColor";
                case "metallicRoughnessTexture": return "MetalRough";
                case "normalTexture": return "Normal";
                case "emissiveTexture": return "Emissive";
                case "occlusionTexture": return "Occlusion";
                case "specularTexture":
                case "specularColorTexture": return "Specular";
                case "clearcoatTexture":
                case "clearcoatRoughnessTexture": return "Clearcoat";
                case "clearcoatNormalTexture": return "ClearcoatNormal";
                case "sheenColorTexture":
                case "sheenRoughnessTexture": return "Sheen";
                case "iridescenceTexture":
                case "iridescenceThicknessTexture": return "Iridescence";
                case "anisotropyTexture": return "Anisotropy";
                case "transmissionTexture": return "Transmission";
                case "thicknessTexture": return "Thickness";
                case "diffuseTransmissionTexture":
                case "diffuseTransmissionColorTexture": return "DiffuseTransmission";
                default: return null;
            }
        }

        // Component: 0 offset, 1 rotation, 2 scale.
        public void SetUv(string slot, int component, Vector2 vector, float scalar)
        {
            switch (slot)
            {
                case "BaseColor": UpdateUv(ref BaseColorUv, component, vector, scalar); break;
                case "Normal": UpdateUv(ref NormalUv, component, vector, scalar); break;
                case "MetalRough": UpdateUv(ref MetalRoughUv, component, vector, scalar); break;
                case "Emissive": UpdateUv(ref EmissiveUv, component, vector, scalar); break;
                case "Occlusion": UpdateUv(ref OcclusionUv, component, vector, scalar); break;
                case "Specular": UpdateUv(ref SpecularUv, component, vector, scalar); break;
                case "Clearcoat": UpdateUv(ref ClearcoatUv, component, vector, scalar); break;
                case "ClearcoatNormal": UpdateUv(ref ClearcoatNormalUv, component, vector, scalar); break;
                case "Anisotropy": UpdateUv(ref AnisotropyUv, component, vector, scalar); break;
                case "Sheen": UpdateUv(ref SheenUv, component, vector, scalar); break;
                case "Iridescence": UpdateUv(ref IridescenceUv, component, vector, scalar); break;
                case "Transmission": UpdateUv(ref TransmissionUv, component, vector, scalar); break;
                case "Thickness": UpdateUv(ref ThicknessUv, component, vector, scalar); break;
                case "DiffuseTransmission": UpdateUv(ref DiffuseTransmissionUv, component, vector, scalar); break;
            }
        }

        private static void UpdateUv(ref TextureUvTransform transform, int component, Vector2 vector, float scalar)
        {
            if (component == 0) transform.Offset = vector;
            else if (component == 2) transform.Scale = vector;
            else transform.Rotation = scalar;
        }

        public bool MirrorLogged { get; set; }
        public bool HasDeclaredNormals { get; set; } = true;
        public bool HasSpecularDescriptor { get; set; }
        public bool HasPbrFactorOverride { get; set; }
        public bool HasTexCoord0 { get; set; }
        public bool HasTexCoord1 { get; set; }
        public bool HasVertexColors { get; set; }
        public bool HasSkinAttributes { get; set; }
        public bool HasDeclaredTangents { get; set; }
        public bool HasDeclaredBitangents => HasDeclaredTangents;

        public string DescribeAttributes()
        {
            return string.Join(" ",
                "pos",
                HasDeclaredNormals ? "nrm" : "nrm*",
                HasTexCoord0 ? "uv0" : "uv0-",
                HasTexCoord1 ? "uv1" : "uv1-",
                HasVertexColors ? "col" : "col-",
                "tan*",
                "bitan*",
                HasSkinAttributes ? "skin" : "skin-");
        }

        public bool IsUnlit { get; set; }
        public int WrapS { get; set; } = 10497;
        public int WrapT { get; set; } = 10497;
        public int MagFilter { get; set; }
        public int MinFilter { get; set; }
        public string TechniqueName { get; set; } = "SkinnedColorBaseNormEmissive";

        public List<Matrix> InstanceTransforms { get; set; }
        private int _instanceCount = 1;

        public int InstanceCount
        {
            get => InstanceTransforms?.Count ?? _instanceCount;
            set => _instanceCount = Math.Max(1, value);
        }

        public Vector3 InstanceSpacing { get; set; } = Vector3.Zero;
        public Matrix ExtraTransform { get; set; } = Matrix.Identity;
        public Vector3 ExtraTranslation { get; set; } = Vector3.Zero;
        public Matrix? NodeWorld { get; set; }
        public RuntimeMesh SourceMesh { get; set; }

        public Matrix InstanceOffset(int index) => InstanceWorld(Matrix.Identity, index);

        public Matrix InstanceWorld(Matrix nodeWorld, int index)
        {
            if (ExtraTransform != Matrix.Identity)
                nodeWorld = nodeWorld * ExtraTransform;

            if (ExtraTranslation != Vector3.Zero)
                nodeWorld = nodeWorld * Matrix.CreateTranslation(ExtraTranslation);

            if (InstanceTransforms != null && index >= 0 && index < InstanceTransforms.Count)
                return InstanceTransforms[index] * nodeWorld;

            return index == 0 || InstanceSpacing == Vector3.Zero
                ? nodeWorld
                : nodeWorld * Matrix.CreateTranslation(InstanceSpacing * index);
        }

        public RuntimeMesh CloneInstance()
        {
            var clone = (RuntimeMesh)MemberwiseClone();
            // Folded/composed maps stay owned by the source mesh. The clone borrows the
            // same texture references but owns none, so disposing the clone never disposes
            // the source's textures a second time.
            clone._ownedTextures = new List<Texture2D>();
            clone.Bones = new List<RuntimeBone>();
            clone.BoneMatrices = new Matrix[BoneMatrices.Length];
            for (int i = 0; i < clone.BoneMatrices.Length; i++)
                clone.BoneMatrices[i] = Matrix.Identity;
            clone.MirrorLogged = false;

            if (HasMorphTargets && MorphBaseVertices != null && Vertices != null)
            {
                clone.Vertices = (VertexPositionColorNormalTextureTangentWeights[])Vertices.Clone();
                clone.MorphBaseVertices = MorphBaseVertices;
                clone.MorphWeights = MorphWeights != null
                    ? (float[])MorphWeights.Clone()
                    : new float[MorphTargets.Count];
                clone.MorphDirty = true;
            }

            return clone;
        }

        public void AttachMorphTargets(List<RuntimeMorphTarget> targets)
        {
            MorphTargets = targets;
            MorphWeights = new float[targets.Count];
            MorphBaseVertices = Vertices != null
                ? (VertexPositionColorNormalTextureTangentWeights[])Vertices.Clone()
                : null;
            MorphDirty = true;
        }

        public void SetMorphWeights(float[] weights)
        {
            if (!HasMorphTargets) return;
            if (MorphWeights == null || MorphWeights.Length != MorphTargets.Count)
                MorphWeights = new float[MorphTargets.Count];

            if (weights == null)
            {
                MorphDirty = true;
                return;
            }

            bool changed = MorphDirty;
            int count = Math.Min(weights.Length, MorphWeights.Length);
            for (int i = 0; i < count; i++)
            {
                if (Math.Abs(MorphWeights[i] - weights[i]) <= 1e-6f) continue;
                MorphWeights[i] = weights[i];
                changed = true;
            }

            MorphDirty = changed;
        }

        public string DescribeMorphWeights()
        {
            if (!HasMorphTargets) return "-";
            var parts = new List<string>(MorphWeights?.Length ?? 0);
            if (MorphWeights != null)
                foreach (float weight in MorphWeights) parts.Add(weight.ToString("F2"));
            return string.Join(",", parts);
        }

        public int ApplyMorphWeights()
        {
            if (!HasMorphTargets || MorphBaseVertices == null || Vertices == null)
                return 0;

            int count = Math.Min(MorphWeights?.Length ?? 0, MorphTargets.Count);
            int length = Math.Min(MorphBaseVertices.Length, Vertices.Length);
            Array.Copy(MorphBaseVertices, Vertices, length);

            bool touchedNormals = false;
            for (int t = 0; t < count; t++)
            {
                float weight = MorphWeights[t];
                if (Math.Abs(weight) < 1e-6f) continue;

                RuntimeMorphTarget target = MorphTargets[t];
                if (target == null) continue;

                if (target.Positions != null)
                {
                    int n = Math.Min(target.Positions.Length, length);
                    for (int i = 0; i < n; i++)
                        Vertices[i].Position += target.Positions[i] * weight;
                }

                if (target.Normals != null)
                {
                    int n = Math.Min(target.Normals.Length, length);
                    for (int i = 0; i < n; i++)
                        Vertices[i].Normal += target.Normals[i] * weight;
                    touchedNormals = true;
                }
            }

            if (touchedNormals)
            {
                for (int i = 0; i < length; i++)
                {
                    Vector3 normal = Vertices[i].Normal;
                    float squared = normal.LengthSquared();
                    if (squared > 1e-12f) Vertices[i].Normal = normal / (float)Math.Sqrt(squared);
                    else Vertices[i].Normal = MorphBaseVertices[i].Normal;
                }
            }

            GeometryVersion++;
            MorphDirty = false;
            return count;
        }

        // Palette matrices are world-space inverseBind * jointWorld.
        public void UpdateBoneMatrices(List<RuntimeNode> allNodes)
        {
            if (BoneMatrices == null || BoneMatrices.Length < Bones.Count)
                BoneMatrices = new Matrix[Math.Max(MaxBoneMatrices, Bones.Count)];

            for (int i = 0; i < BoneMatrices.Length; i++)
                BoneMatrices[i] = Matrix.Identity;

            foreach (RuntimeBone bone in Bones)
            {
                if (bone.Node != null && bone.BoneIndexInMesh >= 0 && bone.BoneIndexInMesh < BoneMatrices.Length)
                {
                    BoneMatrices[bone.BoneIndexInMesh] =
                        bone.InverseBindMatrix * bone.Node.WorldTransform;
                }
            }
        }

        private Vector3? _sortCentre;

        public bool IsSkinned => Bones.Count > 0 &&
            (TechniqueName ?? string.Empty).StartsWith("Skinned", StringComparison.Ordinal);

        public Vector3 SortCentre()
        {
            if (IsSkinned && BoneMatrices != null)
            {
                Vector3 posed = Vector3.Zero;
                int joints = 0;

                foreach (RuntimeBone bone in Bones)
                {
                    if (bone.Node == null) continue;
                    if (bone.BoneIndexInMesh < 0 || bone.BoneIndexInMesh >= BoneMatrices.Length) continue;

                    posed += BoneMatrices[bone.BoneIndexInMesh].Translation;
                    joints++;
                }

                if (joints > 0) return posed / joints;
            }

            if (_sortCentre.HasValue) return _sortCentre.Value;

            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);

            if (Vertices != null)
            {
                foreach (VertexPositionColorNormalTextureTangentWeights vertex in Vertices)
                {
                    min = Vector3.Min(min, vertex.Position);
                    max = Vector3.Max(max, vertex.Position);
                }
            }

            _sortCentre = min.X == float.MaxValue ? Vector3.Zero : (min + max) * 0.5f;
            return _sortCentre.Value;
        }
    }

    [Flags]
    public enum MaterialRequirements
    {
        None = 0,
        DiffuseTexture = 1 << 0,
        NormalMap = 1 << 1,
        MetallicRoughnessTexture = 1 << 2,
        EmissiveTexture = 1 << 3,
        OcclusionTexture = 1 << 4,
        VertexColors = 1 << 5,
        SkinData = 1 << 6,
        MultipleUVSets = 1 << 7,
        TangentSpace = 1 << 8,
        AlphaMask = 1 << 9,
        AlphaBlend = 1 << 10,
        DoubleSided = 1 << 11,
        SpecularGlossiness = 1 << 12,
        ClearCoat = 1 << 13,
        Sheen = 1 << 14,
        Transmission = 1 << 15,
        Volume = 1 << 16,
        IOR = 1 << 17,
        EmissiveStrength = 1 << 18,
        MultiTexture = 1 << 19
    }
}
