// ============================================================================
// EDITOR (Pipeline A) - the main GLB viewer, meant to grow into a full editor.
// Self-contained: owns its loader, runtime model types and UI helpers.
// Hosted by Game1 (see MenuMode); every IMode implementation lives in this file.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace MonoGame.Motils.Gltf.Core
{
    public enum JsonGLTFComponentType
    {
        Byte = 5120,
        UnsignedByte = 5121,
        Short = 5122,
        UnsignedShort = 5123,
        UnsignedInt = 5125,
        Float = 5126
    }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum JsonGLTFAccessorType
    {
        SCALAR, VEC2, VEC3, VEC4, MAT2, MAT3, MAT4
    }

    public class JsonGLTFBuffer
    {
        [JsonPropertyName("byteLength")] public int? ByteLength { get; set; }
        [JsonPropertyName("uri")] public string Uri { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFBufferView
    {
        [JsonPropertyName("buffer")] public int Buffer { get; set; }
        [JsonPropertyName("byteOffset")] public int? ByteOffset { get; set; }
        [JsonPropertyName("byteLength")] public int ByteLength { get; set; }
        [JsonPropertyName("byteStride")] public int? ByteStride { get; set; }
        [JsonPropertyName("target")] public int? Target { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFAccessor
    {
        [JsonPropertyName("bufferView")] public int? BufferView { get; set; }
        [JsonPropertyName("byteOffset")] public int? ByteOffset { get; set; }
        [JsonPropertyName("componentType")] public JsonGLTFComponentType ComponentType { get; set; }
        [JsonPropertyName("normalized")] public bool Normalized { get; set; }
        [JsonPropertyName("count")] public int Count { get; set; }
        [JsonPropertyName("type")] public JsonGLTFAccessorType Type { get; set; }
        [JsonPropertyName("max")] public float[] Max { get; set; }
        [JsonPropertyName("min")] public float[] Min { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFMeshPrimitive
    {
        [JsonPropertyName("attributes")] public Dictionary<string, int> Attributes { get; set; }
        [JsonPropertyName("indices")] public int? Indices { get; set; }
        [JsonPropertyName("material")] public int? Material { get; set; }
        [JsonPropertyName("mode")] public int Mode { get; set; } = 4;
        [JsonPropertyName("targets")] public List<Dictionary<string, int>> Targets { get; set; }
        [JsonPropertyName("extensions")] public JsonGLTFMeshPrimitiveExtensions Extensions { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    // KHR_materials_variants (D-79). The mapping table lives on the primitive and points at
    // materials the file already declares, so a variant is a material swap, not new data.
    public class JsonGLTFMeshPrimitiveExtensions
    {
        [JsonPropertyName("KHR_materials_variants")] public JsonGLTFMaterialVariants KhrMaterialsVariants { get; set; }
    }

    public class JsonGLTFMaterialVariants
    {
        [JsonPropertyName("mappings")] public List<JsonGLTFVariantMapping> Mappings { get; set; }
    }

    public class JsonGLTFVariantMapping
    {
        [JsonPropertyName("material")] public int Material { get; set; }
        [JsonPropertyName("variants")] public List<int> Variants { get; set; }
    }

    public class JsonGLTFMesh
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("primitives")] public List<JsonGLTFMeshPrimitive> Primitives { get; set; }
        [JsonPropertyName("weights")] public float[] Weights { get; set; }
        [JsonPropertyName("extensions")] public JsonGLTFMeshExtensions Extensions { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFMeshExtensions
    {
        [JsonPropertyName("KHR_xmp_json_ld")] public JsonGLTFXmpReference KhrXmpJsonLd { get; set; }
    }

    public class JsonGLTFNode
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("mesh")] public int? Mesh { get; set; }
        [JsonPropertyName("skin")] public int? Skin { get; set; }
        // Morph targets: the mesh carries a default weight per target, and a node may override
        // the whole set for its own copy (D-202). Read as authored; nothing here is a count.
        [JsonPropertyName("weights")] public float[] Weights { get; set; }
        [JsonPropertyName("matrix")] public float[] Matrix { get; set; }
        [JsonPropertyName("translation")] public float[] Translation { get; set; }
        [JsonPropertyName("rotation")] public float[] Rotation { get; set; }
        [JsonPropertyName("scale")] public float[] Scale { get; set; }
        [JsonPropertyName("children")] public List<int> Children { get; set; }
        [JsonPropertyName("extensions")] public JsonGLTFNodeExtensions Extensions { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    // KHR_lights_punctual (D-74): the node carries only the light's index. It is the node
    // that positions the light, since the light itself is defined in the root extension.
    public class JsonGLTFNodeExtensions
    {
        [JsonPropertyName("KHR_lights_punctual")] public JsonElement? KhrLightsPunctual { get; set; }
        // KHR_xmp_json_ld: the node carries only the index of the packet it points at (D-78).
        [JsonPropertyName("KHR_xmp_json_ld")] public JsonGLTFXmpReference KhrXmpJsonLd { get; set; }
        // KHR_node_visibility: the node's own on/off flag, which an animation pointer can
        // drive as well (D-115, D-117).
        [JsonPropertyName("KHR_node_visibility")] public JsonGLTFNodeVisibility KhrNodeVisibility { get; set; }
        // EXT_mesh_gpu_instancing: the node's list of copies, as three optional accessors.
        [JsonPropertyName("EXT_mesh_gpu_instancing")] public JsonGLTFInstancing ExtMeshGpuInstancing { get; set; }
    }

    // EXT_mesh_gpu_instancing (Notes/InstancingPlan.txt I-02). Each component is an accessor
    // index: one TRANSLATION (VEC3), ROTATION (VEC4 quaternion, xyzw) or SCALE (VEC3) per
    // instance. Only these three are read; the spec lets a file add its own attributes, and
    // those are the plan's stated non-goal.
    public class JsonGLTFInstancingAttributes
    {
        [JsonPropertyName("TRANSLATION")] public int? Translation { get; set; }
        [JsonPropertyName("ROTATION")] public int? Rotation { get; set; }
        [JsonPropertyName("SCALE")] public int? Scale { get; set; }
    }

    public class JsonGLTFInstancing
    {
        [JsonPropertyName("attributes")] public JsonGLTFInstancingAttributes Attributes { get; set; }
    }

    public class JsonGLTFNodeVisibility
    {
        [JsonPropertyName("visible")] public bool? Visible { get; set; }
    }

    // KHR_xmp_json_ld (D-78). The packets are declared once in the root extension and
    // every other object points at one by index, exactly the way KHR_lights_punctual
    // works - which is why nothing renders: this is a table of JSON-LD and a set of
    // references into it.
    public class JsonGLTFXmpReference
    {
        [JsonPropertyName("packet")] public int? Packet { get; set; }
    }

    public class JsonGLTFXmp
    {
        [JsonPropertyName("packets")] public List<JsonElement> Packets { get; set; }
    }

    public class JsonGLTFLightsPunctual
    {
        [JsonPropertyName("lights")] public List<JsonGLTFLight> Lights { get; set; }
    }

    public class JsonGLTFLight
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("type")] public string Type { get; set; }
        [JsonPropertyName("color")] public float[] Color { get; set; }
        [JsonPropertyName("intensity")] public float? Intensity { get; set; }
        [JsonPropertyName("range")] public float? Range { get; set; }
        [JsonPropertyName("spot")] public JsonGLTFSpotLight Spot { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFSpotLight
    {
        [JsonPropertyName("innerConeAngle")] public float? InnerConeAngle { get; set; }
        [JsonPropertyName("outerConeAngle")] public float? OuterConeAngle { get; set; }
    }

    public class JsonGLTFTexture
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("source")] public int? Source { get; set; }
        [JsonPropertyName("sampler")] public int? Sampler { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFImage
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("uri")] public string Uri { get; set; }
        [JsonPropertyName("bufferView")] public int? BufferView { get; set; }
        [JsonPropertyName("mimeType")] public string MimeType { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFSampler
    {
        [JsonPropertyName("magFilter")] public int? MagFilter { get; set; }
        [JsonPropertyName("minFilter")] public int? MinFilter { get; set; }
        [JsonPropertyName("wrapS")] public int? WrapS { get; set; } = 10497;
        [JsonPropertyName("wrapT")] public int? WrapT { get; set; } = 10497;
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFMaterialTextureInfo
    {
        [JsonPropertyName("index")] public int Index { get; set; }
        [JsonPropertyName("texCoord")] public int TexCoord { get; set; } = 0;
        [JsonPropertyName("extensions")] public JsonGLTFTextureInfoExtensions Extensions { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFTextureInfoExtensions
    {
        [JsonPropertyName("KHR_texture_transform")] public JsonGLTFTextureTransform KhrTextureTransform { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    // KHR_texture_transform: a 2D affine transform per texture info, which also
    // carries its own texCoord override (Notes/Decisions.txt D-21).
    public class JsonGLTFTextureTransform
    {
        [JsonPropertyName("offset")] public float[] Offset { get; set; }
        [JsonPropertyName("rotation")] public float Rotation { get; set; }
        [JsonPropertyName("scale")] public float[] Scale { get; set; }
        [JsonPropertyName("texCoord")] public int? TexCoord { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFPBRMaterial
    {
        [JsonPropertyName("baseColorFactor")] public float[] BaseColorFactor { get; set; } = new float[] { 1, 1, 1, 1 };
        [JsonPropertyName("baseColorTexture")] public JsonGLTFMaterialTextureInfo BaseColorTexture { get; set; }
        [JsonPropertyName("metallicFactor")] public float MetallicFactor { get; set; } = 1.0f;
        [JsonPropertyName("roughnessFactor")] public float RoughnessFactor { get; set; } = 1.0f;
        [JsonPropertyName("metallicRoughnessTexture")] public JsonGLTFMaterialTextureInfo MetallicRoughnessTexture { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFMaterial
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("pbrMetallicRoughness")] public JsonGLTFPBRMaterial PbrMetallicRoughness { get; set; }
        [JsonPropertyName("normalTexture")] public JsonGLTFMaterialTextureInfo NormalTexture { get; set; }
        [JsonPropertyName("emissiveTexture")] public JsonGLTFMaterialTextureInfo EmissiveTexture { get; set; }
        [JsonPropertyName("occlusionTexture")] public JsonGLTFMaterialTextureInfo OcclusionTexture { get; set; }
        [JsonPropertyName("emissiveFactor")] public float[] EmissiveFactor { get; set; } = new float[] { 0, 0, 0 };
        [JsonPropertyName("alphaMode")] public string AlphaMode { get; set; } = "OPAQUE";
        [JsonPropertyName("alphaCutoff")] public float AlphaCutoff { get; set; } = 0.5f;
        [JsonPropertyName("doubleSided")] public bool DoubleSided { get; set; } = false;
        [JsonPropertyName("extensions")] public JsonGLTFMaterialExtensions Extensions { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFMaterialExtensions
    {
        // KHR_materials_unlit is a flag with no properties of its own: the material
        // is shaded by its baseColor term alone (Notes/Decisions.txt D-12).
        [JsonPropertyName("KHR_materials_unlit")] public JsonElement? KhrMaterialsUnlit { get; set; }
        // KHR_materials_transmission: the factor drives the refraction pass in
        // GltfEffect.fx over a copy of the frame, so it is not folded into alpha
        // (D-48). The old alpha fallback let the glass skip depth writes (T-26).
        [JsonPropertyName("KHR_materials_transmission")] public JsonElement? KhrMaterialsTransmission { get; set; }
        // KHR_materials_volume's thicknessFactor is the distance the refracted ray
        // travels, which is what makes a solid glass interior displace the image
        // behind it. Without the extension the material is thin-walled and the ray
        // does not move (D-48).
        [JsonPropertyName("KHR_materials_volume")] public JsonElement? KhrMaterialsVolume { get; set; }
        // KHR_materials_diffuse_transmission: a Lambertian lobe for the light that crosses
        // a thin surface and scatters - leaves, paper, cloth held to a lamp (D-66).
        [JsonPropertyName("KHR_materials_diffuse_transmission")]
        public JsonElement? KhrMaterialsDiffuseTransmission { get; set; }
        // KHR_materials_volume_scatter (draft): the albedo of the light that scatters inside
        // a volume rather than crossing it straight. ScatteringSkull is authored for it, and
        // with the absorption ignored its translucent body rendered as the room behind it
        // (D-198).
        [JsonPropertyName("KHR_materials_volume_scatter")]
        public JsonElement? KhrMaterialsVolumeScatter { get; set; }
        // KHR_materials_ior moves the dielectric reflectance away from its 1.5 default,
        // and KHR_materials_specular tints and scales that same reflectance. Together
        // they are the only signal in IORTestGrid, whose spheres differ in nothing else
        // (D-33).
        [JsonPropertyName("KHR_materials_ior")] public JsonElement? KhrMaterialsIor { get; set; }
        // KHR_materials_dispersion (D-67): one scalar and no texture, so it costs no slot.
        [JsonPropertyName("KHR_materials_dispersion")] public JsonElement? KhrMaterialsDispersion { get; set; }
        // KHR_materials_anisotropy (D-68): strength and rotation, plus the texture this
        // factors-only pass does not read.
        [JsonPropertyName("KHR_materials_anisotropy")] public JsonElement? KhrMaterialsAnisotropy { get; set; }
        [JsonPropertyName("KHR_materials_specular")] public JsonElement? KhrMaterialsSpecular { get; set; }
        // KHR_materials_pbrSpecularGlossiness (archived): the material is described by
        // diffuse + specular-glossiness and usually omits pbrMetallicRoughness entirely,
        // so ignoring the extension left the mesh white rather than merely untextured
        // (D-62).
        [JsonPropertyName("KHR_materials_pbrSpecularGlossiness")]
        public JsonElement? KhrMaterialsPbrSpecularGlossiness { get; set; }
        // KHR_xmp_json_ld on a material is the same index a mesh or node can carry; it
        // is read for display only (D-78).
        [JsonPropertyName("KHR_xmp_json_ld")] public JsonGLTFXmpReference KhrXmpJsonLd { get; set; }
        // KHR_materials_clearcoat: a second dielectric lobe over the base BRDF, with its
        // own roughness, textures and normal (D-39).
        [JsonPropertyName("KHR_materials_clearcoat")] public JsonElement? KhrMaterialsClearcoat { get; set; }
        // KHR_materials_sheen: the retro-reflective cloth rim (D-40).
        [JsonPropertyName("KHR_materials_sheen")] public JsonElement? KhrMaterialsSheen { get; set; }
        // KHR_materials_iridescence: thin-film interference over the specular lobe (D-41).
        [JsonPropertyName("KHR_materials_iridescence")] public JsonElement? KhrMaterialsIridescence { get; set; }
        // KHR_materials_emissive_strength multiplies emissiveFactor, which alone cannot
        // exceed 1. CompareEmissiveStrength is exactly the pair of spheres this
        // extension exists to separate (D-34).
        [JsonPropertyName("KHR_materials_emissive_strength")] public JsonElement? KhrMaterialsEmissiveStrength { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFSkin
    {
        [JsonPropertyName("inverseBindMatrices")] public int? InverseBindMatrices { get; set; }
        [JsonPropertyName("skeleton")] public int? Skeleton { get; set; }
        [JsonPropertyName("joints")] public List<int> Joints { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFAnimationChannel
    {
        [JsonPropertyName("sampler")] public int Sampler { get; set; }
        [JsonPropertyName("target")] public JsonGLTFAnimationTarget Target { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFAnimationTarget
    {
        [JsonPropertyName("node")] public int? Node { get; set; }
        [JsonPropertyName("path")] public string Path { get; set; }
        // KHR_animation_pointer retargets a channel away from a node property and at any
        // property a JSON pointer can name, so a channel may have no node at all (D-30).
        [JsonPropertyName("extensions")] public JsonGLTFAnimationTargetExtensions Extensions { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFAnimationTargetExtensions
    {
        [JsonPropertyName("KHR_animation_pointer")] public JsonGLTFAnimationPointer KhrAnimationPointer { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFAnimationPointer
    {
        [JsonPropertyName("pointer")] public string Pointer { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFAnimationSampler
    {
        [JsonPropertyName("input")] public int Input { get; set; }
        [JsonPropertyName("output")] public int Output { get; set; }
        [JsonPropertyName("interpolation")] public string Interpolation { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFAnimation
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("channels")] public List<JsonGLTFAnimationChannel> Channels { get; set; }
        [JsonPropertyName("samplers")] public List<JsonGLTFAnimationSampler> Samplers { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFAsset
    {
        [JsonPropertyName("version")] public string Version { get; set; }
        [JsonPropertyName("generator")] public string Generator { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFScene
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("nodes")] public List<int> Nodes { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    public class JsonGLTFRoot
    {
        [JsonPropertyName("asset")] public JsonGLTFAsset Asset { get; set; }
        [JsonPropertyName("buffers")] public List<JsonGLTFBuffer> Buffers { get; set; }
        [JsonPropertyName("bufferViews")] public List<JsonGLTFBufferView> BufferViews { get; set; }
        [JsonPropertyName("accessors")] public List<JsonGLTFAccessor> Accessors { get; set; }
        [JsonPropertyName("meshes")] public List<JsonGLTFMesh> Meshes { get; set; }
        [JsonPropertyName("nodes")] public List<JsonGLTFNode> Nodes { get; set; }
        [JsonPropertyName("materials")] public List<JsonGLTFMaterial> Materials { get; set; }
        [JsonPropertyName("textures")] public List<JsonGLTFTexture> Textures { get; set; }
        [JsonPropertyName("images")] public List<JsonGLTFImage> Images { get; set; }
        [JsonPropertyName("samplers")] public List<JsonGLTFSampler> Samplers { get; set; }
        [JsonPropertyName("skins")] public List<JsonGLTFSkin> Skins { get; set; }
        [JsonPropertyName("animations")] public List<JsonGLTFAnimation> Animations { get; set; }
        [JsonPropertyName("scene")] public int? Scene { get; set; }
        [JsonPropertyName("scenes")] public List<JsonGLTFScene> Scenes { get; set; }
        // glTF's cameras are never loaded (the viewer owns its own, CapabilityMatrix); the table is
        // read so a save can report them instead of quietly dropping them (T-78).
        [JsonPropertyName("cameras")] public List<JsonElement> Cameras { get; set; }
        [JsonPropertyName("extensionsUsed")] public List<string> ExtensionsUsed { get; set; }
        [JsonPropertyName("extensionsRequired")] public List<string> ExtensionsRequired { get; set; }
        [JsonPropertyName("extensions")] public JsonGLTFRootExtensions Extensions { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> ExtensionData { get; set; }
    }

    // KHR_lights_punctual declares the lights here; the nodes that reference them are
    // what gives each one a position and a direction (D-74).
    public class JsonGLTFRootExtensions
    {
        [JsonPropertyName("KHR_lights_punctual")] public JsonGLTFLightsPunctual KhrLightsPunctual { get; set; }
        // KHR_xmp_json_ld declares the packet table here; objects reference it by index (D-78).
        [JsonPropertyName("KHR_xmp_json_ld")] public JsonGLTFXmp KhrXmpJsonLd { get; set; }
        // KHR_materials_variants declares the variant names here; primitives map them (D-79).
        [JsonPropertyName("KHR_materials_variants")] public JsonGLTFVariants KhrMaterialsVariants { get; set; }
    }

    public class JsonGLTFVariants
    {
        [JsonPropertyName("variants")] public List<JsonGLTFVariant> Variants { get; set; }
    }

    public class JsonGLTFVariant
    {
        [JsonPropertyName("name")] public string Name { get; set; }
    }

    // ============================================================================
    // RUNTIME GLTF CLASSES
    // ============================================================================

}
