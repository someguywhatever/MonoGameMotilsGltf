
// =============================================================================
// GltfEffect.fx  —  MonoGame HLSL Shader
// Physically Based Rendering (PBR) Shader for MonoGame
// Compiled by the MonoGame Content Pipeline to GltfEffect.xnb
// Place this file in your Content/ folder and add it to Content.mgcb
// =============================================================================
//
// note.
//Old versus  New HLSL
//texture sampling
//Deprecated Modern
//HLSL
//tex2D(sampler, uv)	            Texture.Sample(sampler, uv)
//tex2Dlod(sampler, uv)	            Texture.SampleLevel(sampler, uv, lod)
//tex2Dgrad(sampler, uv, dx, dy)	Texture.SampleGrad(sampler, uv, dx, dy)
//
//
// TECHNIQUES (referenced by RuntimeMesh.TechniqueName):
//   VertexColorDraw
//   TextureDraw
//   ColorTextureDraw
//   ColorTextureLighting
//   SkinnedColorBaseNormEmissive
//   SkinnedColorBaseMetalRoughEmissiveNormalMap
//
// PARAMETERS:
//   float4x4 World, View, Projection
//   float3   CameraPosition
//   float4x4 Bones[256]              — skinning matrices
//   float3   Lights[12]              — toward the light: a point's position, or a direction
//   float3   LightsRadiance[12]      — color * intensity (candela / lux), before exposure
//   float    LightsRange[12]         — point cutoff distance, 0 = no cutoff
//   float    LightsDirectional[12]   — 1 when that entry is directional
//   float    LightsSpot[12]          — 1 when that entry is a spot light
//   float3   LightsAxis[12]          — spot only: the direction its cone points down
//   float2   LightsCone[12]          — spot only: x = cos(outer), y = cos(inner)
//   int      NumLights               — how many entries the loop reads
//   float    Exposure                — scales the punctual term only (D-74)
//   float4   MaterialColor           — base color factor (RGBA)
//   float4   DefaultAoMetalRoughness — (AO, roughness, metallic, unused)
//   Texture2D TextureBaseColor       — baseColorTexture (albedo)
//   Texture2D TextureNormalMap
//   Texture2D TextureMetalRoughness  — G=roughness, B=metallic
//   Texture2D TextureEmissive
//
// SKINNING NOTE:
//   The bone matrix formula is controlled by RuntimeMesh.ActiveSkinFormula
//   (toggled at runtime via the "Skin: ..." button in the viewer).
//   The shader itself does:
//
//     float4x4 skinMatrix =
//         Bones[BlendIndices.x] * BlendWeights.x +
//         Bones[BlendIndices.y] * BlendWeights.y +
//         Bones[BlendIndices.z] * BlendWeights.z +
//         Bones[BlendIndices.w] * BlendWeights.w;
//
//     float4 pos  = mul(input.Position, skinMatrix);
//     float3 norm = mul(input.Normal,   (float3x3)skinMatrix);
//     float4 worldPos = mul(pos, World);
//
//   Because MonoGame uses ROW vectors, mul(vec, mat) = vec * mat.
//   The GLTF spec (column vectors) says:
//     skinned = sum( weight_j * jointWorld_j * inverseBind_j * bindPos )
//   Transposing for row-vector convention:
//     Bones[j] = jointWorld_j * inverseBind_j    (both already transposed on load)
//   This is the "J*IB (standard)" formula in the C# toggle.
//
// =============================================================================
// YOUR EXISTING SHADER SOURCE GOES HERE
// (This file is provided as documentation — replace with your actual .fx source)
// =============================================================================
//
//=============================================================================
// REFERENCES & DOCUMENTATION
//=============================================================================

/*
// Reference Links and Resources:
//
// https://www.khronos.org/gltf/pbr
// https://github.com/KhronosGroup/ToneMapping/blob/main/PBR_Neutral/README.md#pbr-neutral-specification
// https://github.com/KhronosGroup/ToneMapping/blob/main/PBR_Neutral/pbrNeutral.glsl

// https://hastebin.com/ginenilupu.cs   https://hastebin.com/kuqikujeku.cs
// https://github.com/willmotil/MonoGameUtilityClasses

// PBR References:
// https://www.youtube.com/watch?v=5p0e7YNONr8
// https://www.jordanstevenstechart.com/physically-based-rendering
// http://brabl.com/ibl/
// https://docs.google.com/document/d/1Fb9_KgCo0noxROKN4iT8ntTbx913e-t4Wc2nMRWPzNk/edit
// https://marmoset.co/posts/physically-based-rendering-and-you-can-too/
// https://www.trentreed.net/blog/physically-based-shading-and-image-based-lighting/
// https://learnopengl.com/PBR/Theory
// https://github.com/cx20/gltf-test#extension-test-models

// Material F0 Values (Linear):
// Water      (0.02, 0.02, 0.02)
// Plastic    (0.03-0.05, 0.03-0.05, 0.03-0.05)
// Glass      (0.08, 0.08, 0.08)
// Diamond    (0.17, 0.17, 0.17)
// Iron       (0.56, 0.57, 0.58)
// Copper     (0.95, 0.64, 0.54)
// Gold       (1.00, 0.71, 0.29)
// Aluminium  (0.91, 0.92, 0.92)
// Silver     (0.95, 0.93, 0.88)

// Index of Refraction (IOR):
// Vacuum     1.0
// Air        1.00029
// Ice        1.31
// Water      1.333
// Quartz     1.46
// Glass      1.5-1.6
// Sapphire   1.77
// Diamond    2.42
*/

//=============================================================================
// COMPILER DEFINES
//=============================================================================

// SREG(sN) pins a sampler to its register on Vulkan and DX12. DesktopGL compiles
// ps_3_0 through MojoShader, where explicit sampler registers are capped at 8 pairs;
// there the sampler is left unregistered and gets its slots in declaration order.
#if OPENGL
#define SV_POSITION POSITION
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#define SREG(s)
#else
#define VS_SHADERMODEL vs_6_0
#define PS_SHADERMODEL ps_6_0
#define SREG(s) : register(s)
#endif

//=============================================================================
// CONSTANTS & UTILITY DEFINES
//=============================================================================

#define PI 3.14159265359f
#define RECIPROCAL_PI 0.31830988618f
#define EPSILON 1e-6
#define DEFAULT_SPECULAR_COEFFICIENT 0.04f

// Common color constants
static const float3 dieletricSpecular = float3(0.04f, 0.04f, 0.04f);
static const float3 white = float3(1.0f, 1.0f, 1.0f);
static const float3 gray = float3(0.5f, 0.5f, 0.5f);
static const float3 black = float3(0.0f, 0.0f, 0.0f);
static const float3 red = float3(1.0f, 0.0f, 0.0f);
static const float3 green = float3(0.0f, 1.0f, 0.0f);
static const float3 blue = float3(0.0f, 0.0f, 1.0f);

//=============================================================================
// GLOBAL VARIABLES
//=============================================================================

// Transformation matrices
matrix World;
matrix View;
matrix Projection;
// Bones[256] is declared at the end of the globals (search for "DX12 REFLECTION"):
// MonoGame's DX12 effect compiler keeps only $Globals entries whose reflection
// offset is below 10000 bytes.

// ---------------------------------------------------------------------------
// W-49: THE BONE PALETTE TEXTURE (big rigs only).
//
// A rig can bind more joints than the array above holds - the witch binds 874, elise 605.
// Those matrices come from a texture instead. t0/s0 are the VERTEX stage's own registers:
// the pixel stage below also starts at t0, and Vulkan keeps one descriptor set per stage,
// so the two do not collide and no pixel register moves. UseBonePalette is 0 for every rig
// that fits the array, so that path costs exactly what it did before.
//
// Layout: one joint is FOUR texels tall, one per matrix row, and 256 joints wide. Joint j
// is column (j % 256) and its first row is (j / 256) * 4. Point sampling, clamped, so a
// texel centre is read exactly.
// ---------------------------------------------------------------------------
#if !OPENGL
Texture2D BonePalette : register(t0);
SamplerState BonePaletteSampler SREG(s0)
{
    Filter = Point;
    AddressU = Clamp;
    AddressV = Clamp;
};

int UseBonePalette;             // 1 = read the texture, 0 = read Bones[]
float BonePaletteWidth;         // texels per row of joints (256)
float BonePaletteInverseHeight; // 1 / texture height in texels
#endif

// Effect parameters carry no initializers. The shader compiler ignores them - MGFX treats
// every global as a constant-buffer entry, so a value written here never reaches the GPU -
// and a rebuild printed one warning per declaration per variant. Removing them changed no
// pixel (verified by capturing the same scene before and after). The values each parameter
// needs are the ones Editor.cs writes; where a material omits a value the shader's own
// fallbacks handle it (D-101).

// KHR_lights_punctual (D-74). These are the file's own lights; the fixed rig that used
// to live here is gone, so a file without the extension is lit by its IBL alone. The
// capacity is a literal because HLSL arrays have a fixed size - 12 is four more than the
// largest test scene, and Editor.cs binds exactly this many entries.
int NumLights;
float3 Lights[12];             // toward the light: a point's world position, or a direction
float3 LightsRadiance[12];     // color * intensity - candela for point, lux for directional
float LightsRange[12];         // point only: distance cutoff, 0 = no cutoff
float LightsDirectional[12];   // 1 = directional, so position and falloff are not used
float LightsSpot[12];          // 1 = spot, so the cone gates the point falloff
float3 LightsAxis[12];         // spot only: the direction the cone points down
float2 LightsCone[12];         // spot only: x = cos(outer), y = cos(inner) (D-76)

// A-06: the shadow map. One directional light, one R32F map per actor holding raw light-space
// clip depth (D-345 measured that this backend grants and samples that shape; D-346 built the
// pass). The switch is a uniform rather than a second technique, unlike bloom: a lit technique
// reads the texture only when ShadowEnabled is 1, so off costs no sample, and the frame is the
// pre-A-06 one, which is checked by a capture diff rather than argued.
int ShadowEnabled;
int ShadowLightIndex;              // which entry of the arrays above owns the map; -1 = none
matrix ShadowViewProjection;
float2 ShadowTexelSize;            // 1 / map size
float ShadowDepthBias;             // one texel of slant, in the map's own depth units
float ShadowNormalOffset;          // world units, about a texel and a half
Texture2D ShadowMap : register(t14);
SamplerState ShadowSampler SREG(s14);   // point, clamp

// D-351: WHAT A POINT SHADOW COSTS AT THE PIXEL.
//
// D-350 priced the round-robin cube's six depth passes (+0.34 ms) but no light sampled them, so the
// per-pixel half of a point shadow was missing. This is that half: find the face a direction falls
// on, fetch nine texels from it, compare. Measurement only - PointShadowEnabled is 0 unless
// GLTF_POINT_SHADOW_BENCH_SAMPLE is set, and no light in the editor sets it.
//
// ONE texture, not six. Six separate 2D faces is what the capability probe granted (D-349), but this
// effect already binds fifteen textures (t0..t14) and the content pipeline refuses a sixteenth-plus:
// six more faces was an IndexOutOfRangeException in EffectProcessor, not a shader error. A cube builds
// with ONE binding (TextureCube, hardware face selection) so one fetch per tap is the real price, and
// that is what this samples: the direction is projected to a uv and fetched nine times.
//
// The faces hold distance / far (see Content/ShadowEffect.fx), so the pixel needs no per-face matrix:
// the uv and the distance both come out of the direction.
//
// 3x3 PCF, the same nine taps the sun's map takes - one tap per pixel reads as a staircase for the
// same reason (D-345). Unlike the sun's map there is no uv early-out: a cube covers every
// direction, so every pixel that reaches this branch pays all nine.
int PointShadowEnabled;
int PointShadowLightIndex;                  // an index into the arrays above; -1 never matches
float3 PointShadowLightPosition;            // the cube's centre
float PointShadowInverseFar;
float PointShadowTexelSize;                 // 1 / face size
// Two unit conventions, on purpose: PointShadowFactor (the one-face bench path, D-351) takes these
// as an absolute fraction of far and as world units, while PointAtlasFactor (the demo's atlas path,
// D-356/D-357) takes them as a fraction of the pixel's own distance and as a number of texels. A
// point light's texel footprint grows with distance, so the atlas path cannot use one absolute bias
// without erasing every shadow near the lamp.
float PointShadowDepthBias;                 // fraction of far (one face) / of distance (atlas)
float PointShadowNormalOffset;              // world units (one face) / texels (atlas)
Texture2D PointShadowFace : register(t15);          // one face, or the six-cell atlas (D-356)
SamplerState PointShadowSampler SREG(s15);   // point, clamp

// D-356: THE SIX-CELL ATLAS, SAMPLED.
//
// The demo's point light moves, so one face cannot answer for it: the surface's direction picks the
// cell (major axis, the same six axes the cells are drawn with), that cell's own view-projection - the
// very matrix the pass drew it with - gives the uv, and the atlas offset is (cell + uv) / (3, 2).
// PointShadowAtlas is 0 in every normal run, which keeps the bench's one-face price on the code it was
// measured on.
int PointShadowAtlas;
float4x4 PointFaceViewProjection[6];
// D-367: a diagnostic, not a feature. 0 paints nothing; 1 paints the atlas path's own answer as grey
// (white = lit, black = shadowed), 2 paints red = the stored texel and green = the receiver's own
// stored distance, 3 paints the cell-local uv (red = u, green = v). A factor that answers "lit"
// everywhere is then a white floor in mode 1 and a red texel of 1.0 in mode 2, instead of two frames
// that look identical.
int PointShadowDebug;
float Exposure;         // provisional camera scale, 1 / strongest intensity (D-74)
// A-04: no ToneCurve uniform here any more. The curve left the object shaders and runs once,
// in Content/DisplayEffect.fx, over the linear frame - which is where D-324's choice lives now
// (ToneCurveDisplay.Curve supplies that pass's uniform). What everything below this line writes
// is RADIANCE, and the only place it becomes display values is that pass.
float3 CameraPosition;

// Material parameters
float4 MaterialColor;
float4 DefaultAoMetalRoughness;   // (1, 1, 0, 0)

// KHR_materials_ior / KHR_materials_specular: the dielectric reflectance at normal
// incidence, computed on the CPU as ((ior-1)/(ior+1))^2 * specularColorFactor *
// specularFactor (D-33). 0.04 is glTF's default for ior 1.5 - which is where the old
// hardcoded 0.03 was already slightly off, since it describes no real dielectric.
float3 DielectricSpecular;

// KHR_materials_specular's specularFactor scales the whole specular lobe rather than
// the reflectance at normal incidence, so it cannot live inside F0 (D-33).
float SpecularWeight;

// KHR_materials_specular names two DIFFERENT maps whose channels mean different
// things: specularColorTexture.rgb multiplies specularColorFactor, specularTexture.a
// multiplies specularFactor. Reading one map as if it carried both tints the lobe from
// a grey map or dims it from an opaque one, so each role is flagged separately (D-38).
int HasSpecularColor;
int HasSpecularAlpha;
int SpecularUvSet;
float4 SpecularUvTransform;
float2 SpecularUvScale;

// KHR_materials_clearcoat: a second, smoother dielectric lobe sitting on top of the base
// BRDF, with its own factor, roughness, textures and normal (D-39). Both factors default
// to 0, so a material that names the extension but no factor stays uncoated.
int HasClearcoat;
int HasClearcoatTexture;
int HasClearcoatRoughnessTexture;
int HasClearcoatNormalTexture;
float ClearcoatFactor;
float ClearcoatRoughnessFactor;

// clearcoatTexture (R) and clearcoatRoughnessTexture (G) share one UV set here; the
// normal map keeps its own, which is the pair the extension's assets actually use
// (T-34 records the assumption).
int ClearcoatUvSet;
float4 ClearcoatUvTransform;
float2 ClearcoatUvScale;

// KHR_materials_sheen: the retro-reflective cloth rim. sheenColorFactor defaults to
// black, so naming the extension without a colour leaves the material matte (D-40).
int HasSheen;
int HasSheenColorTexture;
int HasSheenRoughnessTexture;
float3 SheenColorFactor;
float SheenRoughnessFactor;
// Both sheen maps share one UV set; no test asset splits them (T-36).
int SheenUvSet;
float4 SheenUvTransform;
float2 SheenUvScale;

// KHR_materials_iridescence: thin-film interference tinting the specular reflection.
// iridescenceFactor defaults to 0 (no film). The two maps are held in one slot, like
// specular's, because the extension's assets name one image per material (T-37).
int HasIridescence;
int HasIridescenceTexture;
int HasIridescenceThicknessTexture;
float IridescenceFactor;
float IridescenceIor;
float IridescenceThicknessMinimum;   // nanometres
float IridescenceThicknessMaximum;   // nanometres
int IridescenceUvSet;
float4 IridescenceUvTransform;
float2 IridescenceUvScale;

// emissiveFactor * KHR_materials_emissive_strength: the same vector, unclamped, because
// the extension exists precisely to push emission above 1 (D-34).
float3 EmissiveColor;

// glTF alpha: MASK discards texels below this value; OPAQUE and BLEND pass a
// negative value so clip() never fires.
float AlphaCutoff;

// glTF sampler wrap modes: 10497 REPEAT, 33071 CLAMP_TO_EDGE, 33648 MIRRORED_REPEAT.
// MGFX bakes one sampler state per declaration at compile time, and a material can
// wrap S and T differently, so the modes are folded into the UVs here instead.
int WrapS;
int WrapT;

// Every texture can name its own UV set (textureInfo.texCoord). MGFX binds one
// sampler per declaration and has no per-draw texCoord switch, so the set is
// passed as a uniform and chosen in the pixel shader (Notes/Decisions.txt D-16).
int BaseColorUvSet;
int NormalUvSet;
int MetalRoughUvSet;
int EmissiveUvSet;
int OcclusionUvSet;

// A map the file does not provide must fall back to a factor or to neutral: sampling
// it anyway returns whatever texture the previous mesh left bound (T-21).
int HasNormalMap;
int HasMetalRough;
int HasEmissive;
int HasOcclusion;

// KHR_texture_transform, one set per map. xyz of the first vector is offset.xy plus
// rotation in radians; the scale is kept separate so the two stay readable (T-18).
float4 BaseColorUvTransform;
float2 BaseColorUvScale;
float4 NormalUvTransform;
float2 NormalUvScale;
float4 MetalRoughUvTransform;
float2 MetalRoughUvScale;
float4 EmissiveUvTransform;
float2 EmissiveUvScale;
float4 OcclusionUvTransform;
float2 OcclusionUvScale;

float2 SelectUv(float2 uv0, float2 uv1, int set)
{
    // Only two sets exist; anything above 1 falls back to the second, and a mesh
    // with no TEXCOORD_1 has set 1 filled from set 0 by the loader.
    return set >= 1 ? uv1 : uv0;
}
float WrapUvAxis(float u, int mode)
{
    if (mode == 33071)
        return saturate(u);
    if (mode == 33648)
    {
        float f = frac(u * 0.5f) * 2.0f;
        return f > 1.0f ? 2.0f - f : f;
    }
    return frac(u);
}

float2 WrapUv(float2 uv)
{
    return float2(WrapUvAxis(uv.x, WrapS), WrapUvAxis(uv.y, WrapT));
}

// KHR_texture_transform: glTF composes the matrix as translation * rotation * scale
// and applies it to the texture coordinates of that one map, before wrapping (D-21).
//
// The rotation is NOT the usual counter-clockwise matrix: the spec writes it as
// mat3(cos, sin, 0, -sin, cos, 0, 0, 0, 1), which in column-major GLSL is
//     | cos  sin |
//     |-sin  cos |
// so u' = c*u + s*v and v' = -s*u + c*v. UV space has V pointing down, so this is the
// matrix that turns the image counter-clockwise on screen. Using the ordinary CCW
// form here rotates every transformed box the wrong way (T-22).
float2 UvFor(float2 uv0, float2 uv1, int set, float4 offsetRotation, float2 scale)
{
    float2 uv = SelectUv(uv0, uv1, set) * scale;
    float c = cos(offsetRotation.z);
    float s = sin(offsetRotation.z);
    uv = float2(uv.x * c + uv.y * s, -uv.x * s + uv.y * c);
    return WrapUv(uv + offsetRotation.xy);
}

// Debug parameters
float boneIdToSee;
int testValue1;
int testValue2;
int testValue3;
float3 poi;

//=============================================================================
// TEXTURES & SAMPLERS
//=============================================================================

// NOTE: the explicit register() bindings are required on DesktopVK. Without them the
// effect compiler assigns textures/samplers into a shifted descriptor space (slots
// 225/227/233...), and EffectPass.Apply() then indexes those into the device's
// 16-slot TextureCollection and throws IndexOutOfRangeException.
// ---------------------------------------------------------------------------
// SLOT LEDGER (kept in step with Notes/TextureBudget.txt). Material maps run t0..t8
// in declaration order, IBL t9..t10, and the transmission slots t11..t13. Fourteen of
// the sixteen textures the effect compiler accepts are bound, contiguously from t0;
// t14 is the A-06 shadow map (D-346) and t15 is the last spare (D-107).
//
//   t0  TextureBaseColor       RGBA  RGB albedo,            A alpha cutout
//   t1  TextureEmissive        RGB   emissive colour
//   t2  TextureMetalRoughness  RGBA  R occlusion (folded),  G roughness, B metallic
//   t3  TextureNormalMap       RGB   tangent-space normal
//   t4  TextureSpecular        RGBA  RGB specular colour,   A specular weight
//   t5  TextureClearcoat       RGBA  R coat factor,         G coat roughness,
//                                    B,A coat normal XY, rebuilt to a unit vector
//   t6  TextureAnisotropy      RGB   R,G anisotropy direction, B its strength
//   t7  TextureSheenColor      RGBA  RGB sheen colour,      A sheen roughness
//   t8  TextureIridescence     RG    R film factor,         G thickness
//   t9  EnvRadiance            RGB   equirect radiance
//   t10 EnvDiffuse             RGB   equirect irradiance
//   t11 TransmissionBackdrop   RGB   the frame behind the glass
//   t12 TextureTransmission    RG    R transmission mask, G thickness scale (D-71)
//   t13 TextureDiffuseTransmission RGBA RGB colour (KHR_materials_diffuse_transmission),
//                                      A its strength (that extension's alpha channel)
//   t14 free
//   t15 free                         (the LUT's register went to the backdrop, D-107)
// ---------------------------------------------------------------------------
Texture2D TextureBaseColor : register(t0);           // RGBA: RGB albedo, A alpha
SamplerState TextureSamplerBaseColor SREG(s0); // linear, mirror UV

Texture2D TextureEmissive : register(t1);
SamplerState TextureSamplerEmissive SREG(s1);  // linear, mirror UV

Texture2D TextureMetalRoughness : register(t2); // R=Occlusion, G=Roughness, B=Metalness
SamplerState TextureSamplerMetalRoughness SREG(s2); // linear, mirror UV

Texture2D TextureNormalMap : register(t3);
SamplerState TextureSamplerNormalMap SREG(s3); // linear, clamp UV

// RGB = KHR_materials_specular's specularColorTexture, A = specularTexture (the
// weight); composed at load when the two name different images (T-33, T-45).
Texture2D TextureSpecular : register(t4);            // RGB=specular colour, A=weight
SamplerState TextureSamplerSpecular SREG(s4);  // linear, mirror UV

// One composed map: R = clearcoatTexture (factor), G = clearcoatRoughnessTexture,
// folded by the loader so the two cost one slot (D-52).
Texture2D TextureClearcoat : register(t5);           // R=coat factor, G=coat roughness, BA=coat normal XY
SamplerState TextureSamplerClearcoat SREG(s5);           // linear, mirror UV
// KHR_materials_anisotropy's map (D-69). It took this register from the coat normal,
// whose X and Y now ride in the coat map's free B and A channels - glTF leaves both
// unused in clearcoatTexture (R) and clearcoatRoughnessTexture (G).
Texture2D TextureAnisotropy : register(t6);          // RG=direction, B=strength
SamplerState TextureSamplerAnisotropy SREG(s6);          // linear, clamp UV

// One composed map: RGB = sheenColorTexture, A = sheenRoughnessTexture, folded by the
// loader so the pair costs one slot (D-56).
Texture2D TextureSheenColor : register(t7);          // RGB=sheen colour, A=sheen roughness
SamplerState TextureSamplerSheenColor SREG(s7);          // linear, mirror UV

Texture2D TextureIridescence : register(t8);         // R=film factor, G=thickness
SamplerState TextureSamplerIridescence SREG(s8);         // linear, clamp UV

// ---------------------------------------------------------------------------
// KHR_materials_transmission + KHR_materials_volume (S1/S2, Notes/Transmission.txt)
// It owns t12 (D-50), so a transmissive material keeps its iridescence film.
// The transmission mask took t12 (T-43): it scales the transmitted fraction per texel.
//
// The transmission pass reads a copy of the frame taken with every transmissive
// mesh left out - a target cannot sample itself here (D-45) - so refraction sees
// real scene colour instead of the environment map.
//
// ---------------------------------------------------------------------------

float TransmissionFactor;        // 0 keeps the old opaque path exactly
float TransmissionIor;
float TransmissionThickness;     // world units; 0 is the thin-walled case

// KHR_materials_dispersion (D-67): how far the ior spreads across the spectrum, in the
// extension's own units. A scalar, not a map - the extension has no texture - so it costs
// no slot. 0 is the extension's default and keeps the single refraction tap.
float TransmissionDispersion;

// KHR_materials_volume's absorption (D-64). attenuationColor is the colour white light
// becomes after travelling attenuationDistance, and a distance of 0 is the extension's
// own default of no absorption, so the thin-walled path stays exactly as it was.
float3 TransmissionAttenuationColor;
float TransmissionAttenuationDistance;
// KHR_materials_volume_scatter (draft, D-198): the albedo of the light that scatters back
// out of a volume. Zero is the extension absent, which is every material but ScatteringSkull.
float3 MultiscatterColor;

// Beer-Lambert along the refracted path, the same form TestShader.fx uses: the
// coefficient is -log(colour)/distance, so a distance of 0 means no absorption.
float3 TransmissionBeer(float pathLength)
{
    if (TransmissionAttenuationDistance <= 0.0f)
        return float3(1.0f, 1.0f, 1.0f);

    float3 safeColor = max(TransmissionAttenuationColor, float3(0.0001f, 0.0001f, 0.0001f));
    float3 coefficient = -log(safeColor) / TransmissionAttenuationDistance;
    return exp(-coefficient * pathLength);
}

// Absorption happens in the MEDIUM, so the transmittance meets the light in linear space.
// Multiplying a display value by a transmittance T keeps only T^(1 - 1/2.2) of the linear product
// per channel, so the darker the channel the more of it is lost: on DragonAttenuation's
// attenuationColor [0.921, 0.64, 0.064] over 0.155 m the blue went to nothing and amber read as
// orange, which is the whole of that model looking deeper and redder than every reference render
// (D-305). The refractive composite has decoded its copy once since T-106, and since A-04 the
// whole scene target is linear, so both lobes multiply the transmittance directly and the round
// trip this file used to spell out (TransmissionAbsorbInLinear) is gone with the display-space
// diffuse lerp that needed it.

// The transmission backdrop copy is LINEAR since A-04 (it is a copy of an RGBA16F target that
// holds radiance), so there is nothing to decode here any more: what was a Reinhard inversion -
// c = x / (1 - x) with x = display^2.2, capped just below white because 8 bits cannot hold the
// headroom - is now just the value itself, still linear and still carrying the highlights the old
// copy clipped. This is the function A-11's linear composite was waiting on.

// The display curve is not here (A-04). It lives in Content/DisplayEffect.fx and runs once per
// frame over the whole linear scene, where the camera no longer has to hope the shader below
// remembered to call it - the reason the file used to have two call sites and an approximation
// between them (T-60).

// KHR_materials_transmission's transmissionTexture (T-43). The mask scales the
// transmitted fraction per texel, so glass can be partly opaque without a second pass.
int HasTransmissionTexture;
int TransmissionUvSet;
float4 TransmissionUvTransform;
float2 TransmissionUvScale;

// thicknessTexture's presence flag (D-65). The map itself now lives in t12's green
// channel (D-71), so it borrows the transmission map's UV set and transform: the loader
// composes it into that space at load.
int HasThicknessTexture;

// KHR_materials_diffuse_transmission (D-66): the share of light that crosses a thin
// surface and scatters, and the colour it picks up on the way. The two maps share one
// texture, so the flags stay per channel - a material may carry either alone (T-45).
float DiffuseTransmissionFactor;
float3 DiffuseTransmissionColor;
int HasDiffuseTransmissionColorTexture;
int HasDiffuseTransmissionFactorTexture;
int DiffuseTransmissionUvSet;
float4 DiffuseTransmissionUvTransform;
float2 DiffuseTransmissionUvScale;

// ---------------------------------------------------------------------------
// KHR_materials_anisotropy (D-68). The direction is the material's tangent rotated by the
// rotation, and the strength scales how far the lobe stretches along it; the map that
// varies both per texel owns t6 (D-69). Strength 0 leaves the isotropic lobe as it was.
float AnisotropyStrength;   // [0,1] - scales the along-direction roughness
float AnisotropyRotation;   // radians counter-clockwise from the tangent

// KHR_materials_anisotropy's texture, which owns t6 since D-69. R,G are the direction
// dequantised from [0,1] to [-1,1] in tangent space, B scales the strength. Without a
// map the spec's default texel is (1, 0.5, 1) - the +X direction at full strength -
// which is exactly what the two scalars alone described before the map was read.
int HasAnisotropyTexture;
int AnisotropyUvSet;
float4 AnisotropyUvTransform;
float2 AnisotropyUvScale;

// IBL from equirectangular images (Pipeline A). See Notes/Decisions.txt D-13.
//
// The lat-long image is sampled directly, so no TextureCube has to be built at
// runtime. Longitude wraps (the image is seamless in u); latitude clamps (the top
// and bottom rows are the poles). EnvMapMode 0 means no environment at all: the
// TextureCube path that used to back it was removed (D-51).
// ---------------------------------------------------------------------------
int EnvMapMode;
float EnvRoughnessMipScale;
float EnvDiffuseMip;
float EnvIntensity;

// The backdrop copy's mip count minus one, measured when the target is created (D-108).
// Roughness picks the level, so what is seen through a surface blurs as the surface
// itself roughens; 0 means the copy has a single level and nothing can blur.
// No initializer, for the reason the block at the top of this file gives: MGFX treats every
// global as a constant-buffer entry, ignores the value and warns once per variant.
float TransmissionBackdropMaxMip;

// 1/width of the radiance (x) and diffuse (y) equirect images. Only the GL build reads
// it, to pick an environment mip level with a gradient (see ENV_RADIANCE_LOD below).
// It sits last before Bones[256] so the offsets of the earlier uniforms do not move.
float2 EnvTexelWidth;

// DX12 REFLECTION: this matrix array is 16 KiB, so it must come after every other
// uniform. MonoGame 3.8.5 to 3.8.7 parses the DX12 cbuffer reflection with a regex
// that needs a space between "Offset:" and the number; DXC prints offsets of
// 10000 or more with no space. Any uniform placed after Bones[256] is dropped from
// the compiled effect (the shader reads zero). Keep it last.
matrix Bones[256];

Texture2D EnvRadiance : register(t9);
SamplerState EnvRadianceSampler SREG(s9)
{
    Filter = Linear;
    AddressU = Wrap;
    AddressV = Clamp;
};

// ---------------------------------------------------------------------------
// Split-sum BRDF terms, analytic (Karis / UE4 EnvBRDFApprox). These are the same
// scale and bias the baked 400x400 LUT held: x multiplies F, y is added. No
// texture, no sampler and no register to spend - the LUT's own slot went to the
// refraction backdrop when the list was repacked (D-100, D-107).
// ---------------------------------------------------------------------------
float2 EnvBRDFApprox(float roughness, float NdotV)
{
    const float4 c0 = float4(-1.0f, -0.0275f, -0.572f, 0.022f);
    const float4 c1 = float4(1.0f, 0.0425f, 1.04f, -0.04f);

    float4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28f * NdotV)) * r.x + r.y;

    return float2(-1.04f, 1.04f) * a004 + r.zw;
}

Texture2D EnvDiffuse : register(t10);
SamplerState EnvDiffuseSampler SREG(s10)
{
    Filter = Linear;
    AddressU = Wrap;
    AddressV = Clamp;
};

// Environment level lookups.
//
// The DesktopGL path drops the explicit level: MojoShader turns SampleLevel into a plain
// texture2D, so a GL build reads level 0 for every environment tap and roughness no
// longer blurs the reflection. The GL build reads the level through tex2Dgrad instead:
// GL_ARB_shader_texture_lod's texture2DGrad picks the level from the gradient length in
// texels, so a fixed gradient of 2^lod texels reads exactly level lod. EnvTexelWidth.x
// and .y hold 1/width of the radiance and diffuse images; both are equirect, so the
// vertical texel width is half of that.
#if OPENGL
#define ENV_RADIANCE_LOD(uv, lod) EnvRadiance.SampleGrad(EnvRadianceSampler, (uv), float2(exp2(lod) * EnvTexelWidth.x, 0.0f), float2(0.0f, exp2(lod) * EnvTexelWidth.x * 0.5f)).rgb
#define ENV_DIFFUSE_LOD(uv, lod) EnvDiffuse.SampleGrad(EnvDiffuseSampler, (uv), float2(exp2(lod) * EnvTexelWidth.y, 0.0f), float2(0.0f, exp2(lod) * EnvTexelWidth.y * 0.5f)).rgb
#else
#define ENV_RADIANCE_LOD(uv, lod) EnvRadiance.SampleLevel(EnvRadianceSampler, (uv), (lod)).rgb
#define ENV_DIFFUSE_LOD(uv, lod) EnvDiffuse.SampleLevel(EnvDiffuseSampler, (uv), (lod)).rgb
#endif

// ---------------------------------------------------------------------------
// t11..t13: everything that is not a material map. These follow t10 with no gap, so the
// registers in use run contiguously from t0 and the spare ones are the last two - which
// is what a reader needs to know before adding a map (D-107). The BRDF LUT that used to
// own t11 is gone entirely; its terms are computed (D-100).
// ---------------------------------------------------------------------------

// t11/s11: the copy of the scene target taken before transmissive meshes draw
// (D-50). Refraction samples it, so it must not be the target being written.
// The copy carries a mip chain since D-108: which level a tap reads is chosen from the
// surface's roughness, which is what makes a rough pane show a soft backdrop instead of
// a sharp one. No extra register is spent - only levels of this same image.
Texture2D TransmissionBackdrop : register(t11);
SamplerState TransmissionBackdropSampler SREG(s11)      // linear min/mag/mip, clamp UV
{
    // Linear already covers the mip levels in this dialect: min, mag and mip are all
    // linear, which is what lets SampleLevel read a blurred level (D-108).
    Filter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};

// t12/s12: the transmission pair, composed into one image at load (D-71). R is
// KHR_materials_transmission's transmissionTexture, which masks the transmitted fraction
// per texel (T-43); G is KHR_materials_volume's thicknessTexture, which scales
// thicknessFactor (D-65). Both are per-material scalars read in
// TransmissionBackdropColor, so one lookup serves both - which is what freed a slot.
Texture2D TextureTransmission : register(t12);   // R = transmission mask, G = thickness
SamplerState TextureSamplerTransmission SREG(s12); // linear, mirror UV

// t13/s13: KHR_materials_diffuse_transmission, composed at load the same way sheen is
// (D-56, D-66). RGB is diffuseTransmissionColorTexture, which the extension encodes in
// sRGB; A is diffuseTransmissionTexture, which it stores in the alpha channel rather
// than in red, so neither half has to be moved and one slot carries both. It moved down
// with this block rather than staying at the end (D-107).
Texture2D TextureDiffuseTransmission : register(t13);  // RGB=colour, A=strength
SamplerState TextureSamplerDiffuseTransmission SREG(s13);  // linear, mirror UV

// t14/t15: free. Fourteen of the sixteen registers are bound and they run without a hole
// from t0, so the next map takes t14 and this block stays packed (D-107).


//=============================================================================
// UTILITY FUNCTIONS
//=============================================================================

float average(float3 col)
{
    return (col.r + col.g + col.b) / 3.0f;
}

float FunctionRoughnessSquared(float roughness)
{
    return pow(roughness, 2.0f);
}

float MaxDot(float3 a, float3 b)
{
    return max(0.0, dot(a, b));
}

float pow2(const in float x)
{
    return x * x;
}

float pow5(float x)
{
    float x2 = x * x;
    return x2 * x2 * x;
}

float3 HalfNormal(float3 pixelToLight, float3 pixelToCamera)
{
    return normalize(pixelToLight + pixelToCamera);
}

float Falloff(float distance, float lightRadius)
{
    return pow(saturate(1.0f - pow(distance / lightRadius, 4)), 2) / (distance * distance + 1);
}

float IsFrontFace(float3 L, float3 N)
{
    return sign(saturate(dot(L, N)));
}

float ReflectionTheta(float3 L, float3 N, float3 V)
{
    return dot(V, reflect(-L, N));
}

float3 InflectionPositionFromPlane(float3 anyPositionOnPlaneP, float3 theSurfaceNormalN, float3 theCameraPostionC)
{
    float camToPlaneDist = dot(theSurfaceNormalN, theCameraPostionC - anyPositionOnPlaneP);
    return theCameraPostionC - theSurfaceNormalN * camToPlaneDist * 2;
}

float3 Function2dSphericalUvCoordinatesTo3dCubeMapNormal(float2 uvCoords)
{
    float pi = 3.14159265358f;
    float3 v = float3(0.0f, 0.0f, 0.0f);
    float2 uv = uvCoords;
    uv *= float2(2.0f * pi, pi);
    float siny = sin(uv.y);
    v.x = -sin(uv.x) * siny;
    v.y = cos(uv.y);
    v.z = -cos(uv.x) * siny;
    return v;
}

float2 Function3dCubeMapNormalTo2dSphericalUvCoordinates(float3 normal)
{
    const float2 INVERT_ATAN = float2(0.1591f, 0.3183f);
    // v is negated: an equirectangular image stores +Y at its top row (v=0), while
    // asin() returns +pi/2 for straight up, so without the sign the whole environment
    // is sampled upside down - the sky showed the floor and reflections showed the
    // ceiling. The inverse function above already assumes v=0 is up, so negating here
    // makes the pair consistent again (D-32).
    float2 uv = float2(atan2(normal.z, normal.x), -asin(normal.y));
    uv *= INVERT_ATAN;
    uv += 0.5f;
    return uv;
}

float3 BRDF_Diffuse_Lambert(float3 diffuseColor)
{
    return RECIPROCAL_PI * diffuseColor;
}

float BackFaceDebugLightAdditive(float NdotL, float percentageOfIllumination)
{
    return max(sign(-(NdotL - 0.01f)), 0.0f) * percentageOfIllumination;
}

float CurveFit(float NdotH, float sharpness)
{
    float n = NdotH;
    float t = sharpness;
    float i = 1.0f - t;
    float b = (((n - 1.0f) + n) + n + n) * .5f;
    return (i * i) + b * 2.0f * (i * t) + (t * t);
}

float SpecularSharpener(float specular, float scalar)
{
    return saturate(specular - scalar) * (1.0f / (1.0f - scalar));
}

float3 GetV(float3 currentPixelPosition)
{
    return normalize(CameraPosition - currentPixelPosition);
}

float3 gammaToLinear(float3 gammaColor)
{
    return pow(gammaColor, 2.2f);
}

// glTF 2.0 keeps baseColorTexture in sRGB and baseColorFactor in linear (spec 5.24/5.25),
// and this loader hands textures over as SurfaceFormat.Color, i.e. encoded bytes. Decoding
// the texel is what lets the two join: an encoded texel multiplied by a linear factor and
// then gamma-encoded at the end of the shader has been encoded twice, which is why textured
// skin read as bronze plastic - too bright in shadow, chalky and over-saturated, with the
// environment's warm specular sitting on top of a colour that no longer had room to darken
// (D-126). The unlit paths at the bottom of this file deliberately do not use this: under
// KHR_materials_unlit the sRGB texel is the answer and is written out unchanged.
float4 SampleBaseColorLinear(float2 uv)
{
    float4 texel = TextureBaseColor.Sample(TextureSamplerBaseColor, uv);
    texel.rgb = gammaToLinear(texel.rgb);
    return texel;
}

//=============================================================================
// SKINNING FUNCTIONS
//=============================================================================

#if !OPENGL
// One matrix from the four texels its joint owns, in the same row order the array path
// reads: row 0 of the matrix is the first texel. That is what makes the two paths agree
// texel for float, so a rig that switches from the array to the texture does not move.
float4x4 LoadBonePaletteMatrix(float joint)
{
    float band = floor(joint / BonePaletteWidth);
    float column = joint - band * BonePaletteWidth;
    float u = (column + 0.5f) / BonePaletteWidth;
    float row = band * 4.0f;

    return float4x4(
        BonePalette.SampleLevel(BonePaletteSampler, float2(u, (row + 0.5f) * BonePaletteInverseHeight), 0.0f),
        BonePalette.SampleLevel(BonePaletteSampler, float2(u, (row + 1.5f) * BonePaletteInverseHeight), 0.0f),
        BonePalette.SampleLevel(BonePaletteSampler, float2(u, (row + 2.5f) * BonePaletteInverseHeight), 0.0f),
        BonePalette.SampleLevel(BonePaletteSampler, float2(u, (row + 3.5f) * BonePaletteInverseHeight), 0.0f));
}
#endif

float4x4 FunctionBoneMatrixCalculation(float4 BlendIndices, float4 BlendWeights)
{
    float sum = BlendWeights.x + BlendWeights.y + BlendWeights.z + BlendWeights.w;
    float4x4 mbones;

#if !OPENGL
    // A big rig has no matrix in the array for its tail joints, so every term comes from
    // the texture. The branch is per vertex and reads only one of the two sources.
    if (UseBonePalette != 0)
    {
        mbones =
            LoadBonePaletteMatrix(BlendIndices.x) * (float)BlendWeights.x / sum +
            LoadBonePaletteMatrix(BlendIndices.y) * (float)BlendWeights.y / sum +
            LoadBonePaletteMatrix(BlendIndices.z) * (float)BlendWeights.z / sum +
            LoadBonePaletteMatrix(BlendIndices.w) * (float)BlendWeights.w / sum;
    }
    else
#endif
    {
        mbones =
            Bones[BlendIndices.x] * (float)BlendWeights.x / sum +
            Bones[BlendIndices.y] * (float)BlendWeights.y / sum +
            Bones[BlendIndices.z] * (float)BlendWeights.z / sum +
            Bones[BlendIndices.w] * (float)BlendWeights.w / sum;
    }

    return mbones;
}

//=============================================================================
// NORMAL MAPPING FUNCTIONS
//=============================================================================

// Was a TextureCube lookup; the environment is the equirect radiance image now, so
// this addresses it with the same normal-to-lat-long mapping the IBL path uses.
float4 FunctionGetTextureCubeTexel(float3 lightToSurfaceNormal)
{
    float2 uv = Function3dCubeMapNormalTo2dSphericalUvCoordinates(normalize(-lightToSurfaceNormal));
    return float4(ENV_RADIANCE_LOD(uv, 0.0f), 1.0f);
}

float3 FunctionNormalMap(float3 normal, float3 tangent, float3 bitangent, float2 texCoords)
{
    // The caller passes coordinates that already carry the map's own transform and
    // wrap (UvFor), so this only converts the texel into a tangent-space normal.
    float3 NormalMap = TextureNormalMap.Sample(TextureSamplerNormalMap, texCoords).rgb;
    
    NormalMap.g = 1.0f - NormalMap.g;
    NormalMap = NormalMap * 2.0 - 1.0;
    
    float3x3 mat;
    mat[0] = bitangent;
    mat[1] = tangent;
    mat[2] = normal;
    
    NormalMap = mul(NormalMap, mat);
    NormalMap = normalize(NormalMap);
    return NormalMap;
}

float3 FunctionNormalMapGeneratedBiTangent(float3 normal, float3 tangent, float2 texCoords)
{
    // The caller passes coordinates that already carry the map's own transform and
    // wrap (UvFor), so this only converts the texel into a tangent-space normal.
    float3 NormalMap = TextureNormalMap.Sample(TextureSamplerNormalMap, texCoords).rgb;
    
    NormalMap.g = 1.0f - NormalMap.g;
    NormalMap = NormalMap * 2.0 - 1.0;
    
    float3x3 mat;
    mat[0] = cross(normal, tangent);
    mat[1] = tangent;
    mat[2] = normal;
    
    return normalize(mul(NormalMap, mat));
}

// A tangent that follows a UV parameterisation instead of the vertex stream. The loader
// synthesises a tangent from the normal when the file declares none - cross(N, Up), or
// cross(N, Right) when N is nearly Up - which is perpendicular to the normal but has no
// relationship to any map's UVs, so a normal map read through it rotates in place around
// the normal. Screen-space derivatives of the world position and of the map's own UVs give
// the frame the file would have carried had it authored one (T-21d). Degenerate UVs - a
// pixel whose triangle has no UV area - fall back to the normal-derived axis, so the basis
// handed to FunctionNormalMapGeneratedBiTangent is never the zero vector that would make
// cross(N, 0) collapse the frame.
float3 TangentFromUv(float3 normal, float3 position, float2 uv)
{
    float3 dp1 = ddx(position);
    float3 dp2 = ddy(position);
    float2 duv1 = ddx(uv);
    float2 duv2 = ddy(uv);

    float3 t = cross(dp2, normal) * duv1.x + cross(normal, dp1) * duv2.x;
    if (dot(t, t) < 1e-12f)
    {
        return normalize(cross(normal,
            abs(normal.y) < 0.999f ? float3(0.0f, 1.0f, 0.0f) : float3(1.0f, 0.0f, 0.0f)));
    }
    return normalize(t);
}

// Amplitude of occlusionTexture, or 1.0 when the material has none. The punctual
// lights are unaffected: glTF applies occlusion to the indirect term only.
float SampleOcclusion(float2 uv0, float2 uv1)
{
    if (HasOcclusion <= 0 || HasMetalRough <= 0)
        return 1.0f;

    // AO is the red channel of the metal/rough map, so it arrives at that map's UVs
    // (D-49). The loader folds a separate occlusionTexture into this channel.
    return TextureMetalRoughness.Sample(TextureSamplerMetalRoughness,
        UvFor(uv0, uv1, MetalRoughUvSet, MetalRoughUvTransform, MetalRoughUvScale)).r;
}

// Metallic/roughness for every lit pass: the factors when there is no map, and the map
// modulated by them when there is one, which is what the spec asks for (T-20b). Nothing
// samples t2 directly, so no pass can ignore the factors by accident.
float4 ResolveMetalRoughness(float2 uv0, float2 uv1)
{
    if (HasMetalRough <= 0)
        return DefaultAoMetalRoughness;
    float4 sampled = TextureMetalRoughness.Sample(TextureSamplerMetalRoughness,
        UvFor(uv0, uv1, MetalRoughUvSet, MetalRoughUvTransform, MetalRoughUvScale));
    return float4(sampled.r, sampled.g * DefaultAoMetalRoughness.g,
                  sampled.b * DefaultAoMetalRoughness.b, 1.0f);
}

//=============================================================================
// SPECULAR FUNCTIONS
//=============================================================================

float SpecularBlinnPhong(float3 pos, float3 lightDir, float shininess, float3 normal)
{
    float3 viewDir = normalize(-pos);
    float3 halfDir = normalize(lightDir + viewDir);
    float specAngle = max(dot(halfDir, normal), 0.0f);
    return pow(specAngle, shininess);
}

float4 SpecularPhong(float3 pos, float3 lightDir, float shininess, float3 normal)
{
    float3 viewDir = normalize(-pos);
    float3 reflectDir = reflect(-lightDir, normal);
    float specAngle = max(dot(reflectDir, viewDir), 0.0f);
    return pow(specAngle, shininess / 4.0f);
}

//=============================================================================
// PBR CORE FUNCTIONS (DGF)
//=============================================================================

// Normal Distribution Function - GGX/Trowbridge-Reitz
float xDistributionGGX(float3 N, float3 H, float roughness)
{
    float a = roughness * roughness;
    float a2 = a * a;
    float NdotH = max(dot(N, H), 0.0f);
    float NdotH2 = NdotH * NdotH;
    float num = a2;
    float denom = (NdotH2 * (a2 - 1.0f) + 1.0f);
    denom = PI * denom * denom;
    return num / denom;
}

// Geometric Shadowing - Schlick-GGX
float xGeometrySchlickGGX(float NdotV, float roughness)
{
    float r = (roughness + 1.0f);
    float k = (r * r) / 8.0f;
    float num = NdotV;
    float denom = NdotV * (1.0f - k) + k;
    return num / denom;
}

// Geometric Shadowing - Smith
float xGeometrySmith(float3 N, float3 V, float3 L, float roughness)
{
    float NdotV = max(dot(N, V), 0.0f);
    float NdotL = max(dot(N, L), 0.0f);
    float ggx2 = xGeometrySchlickGGX(NdotV, roughness);
    float ggx1 = xGeometrySchlickGGX(NdotL, roughness);
    return ggx1 * ggx2;
}

// Fresnel - Schlick
float3 xfresnelSchlick(float cosTheta, float3 F0)
{
    return F0 + (1.0f - F0) * pow(saturate(1.0f - cosTheta), 5.0f);
}

// Fresnel - Schlick with Roughness
float3 xfresnelSchlickRoughness(float cosTheta, float3 F0, float roughness)
{
    return F0 + (max((float3(1.0f, 1.0f, 1.0f) - roughness), F0) - F0) * pow(saturate(1.0f - cosTheta), 5.0f);
}

//=============================================================================
// IRIDESCENCE FUNCTIONS
//=============================================================================

// Airy two-beam interference in a film of thickness d and index n: the two reflected
// waves differ by 2*n*d*cos(theta_t), and because that path is measured in nanometres
// the visible spectrum wraps into fringes - red first, then green, then blue as the
// film thickens. This is the cheap single-bounce form, not the full Belcour-Barla
// dielectric solver (D-41, T-38).
float3 xThinFilmTint(float cosTheta, float thicknessNm, float ior)
{
    float3 wavelength = float3(680.0f, 550.0f, 440.0f);
    float sinTheta2 = 1.0f - saturate(cosTheta) * saturate(cosTheta);
    float cosThetaT = sqrt(max(1.0f - sinTheta2 / (ior * ior), 0.0f));
    float3 phase = 4.0f * PI * ior * thicknessNm * cosThetaT / wavelength;
    return saturate(0.5f + 0.5f * cos(phase));
}

// (factor, film thickness in nm, film IOR). The colour map scales the factor; the
// thickness map's green channel sweeps the film between the two limits its material
// declares, which is exactly how _CompareIridescence varies its tint (D-41).
float3 SampleIridescence(float2 uv0, float2 uv1)
{
    if (HasIridescence <= 0)
        return float3(0.0f, 0.0f, 1.3f);

    float factor = IridescenceFactor;
    float thickness = IridescenceThicknessMaximum;
    float2 uv = UvFor(uv0, uv1, IridescenceUvSet, IridescenceUvTransform, IridescenceUvScale);
    if (HasIridescenceTexture > 0)
        factor *= TextureIridescence.Sample(TextureSamplerIridescence, uv).r;
    if (HasIridescenceThicknessTexture > 0)
        thickness = lerp(IridescenceThicknessMinimum, IridescenceThicknessMaximum,
            TextureIridescence.Sample(TextureSamplerIridescence, uv).g);
    return float3(saturate(factor), thickness, max(IridescenceIor, 1.0f));
}

//=============================================================================
// SHEEN FUNCTIONS
//=============================================================================

// (sheen colour rgb, sheen roughness a). The maps scale the factors, so both are
// sampled here rather than baked on the CPU (D-40).
float4 SampleSheen(float2 uv0, float2 uv1)
{
    if (HasSheen <= 0)
        return float4(0.0f, 0.0f, 0.0f, 0.0f);

    float3 color = SheenColorFactor;
    float roughness = SheenRoughnessFactor;
    float2 uv = UvFor(uv0, uv1, SheenUvSet, SheenUvTransform, SheenUvScale);

    // Both halves come from the one composed map (D-56). The flags stay per channel,
    // because a material may carry only one of the two maps.
    float4 texel = TextureSheenColor.Sample(TextureSamplerSheenColor, uv);
    if (HasSheenColorTexture > 0)
        color *= texel.rgb;
    if (HasSheenRoughnessTexture > 0)
        roughness *= texel.a;
    return float4(saturate(color), saturate(roughness));
}

// Charlie, the cloth lobe: it widens as the roughness rises and, unlike GGX, it peaks
// away from the mirror direction, which is what gives cloth its soft rim (D-40).
float xDistributionCharlie(float3 N, float3 H, float alpha)
{
    float NdotH = saturate(dot(N, H));
    float sinTheta = sqrt(max(1.0f - NdotH * NdotH, 0.0f));
    float invAlpha = 1.0f / alpha;
    return (2.0f + invAlpha) * pow(sinTheta, invAlpha) / (2.0f * PI);
}

//=============================================================================
// CLEARCOAT FUNCTIONS
//=============================================================================

// (factor, perceptual roughness) for this fragment. The maps scale the factors, which
// is why both are sampled here rather than being baked on the CPU (D-39).
float2 SampleClearcoatParams(float2 uv0, float2 uv1)
{
    if (HasClearcoat <= 0)
        return float2(0.0f, 0.0f);

    float factor = ClearcoatFactor;
    float roughness = ClearcoatRoughnessFactor;
    float2 uv = UvFor(uv0, uv1, ClearcoatUvSet, ClearcoatUvTransform, ClearcoatUvScale);

    // Both channels come from the one composed map (D-52). The flags are still
    // per channel, because a material may carry only one of the two maps.
    float2 texel = TextureClearcoat.Sample(TextureSamplerClearcoat, uv).rg;
    if (HasClearcoatTexture > 0)
        factor *= texel.r;
    if (HasClearcoatRoughnessTexture > 0)
        roughness *= texel.g;
    return float2(saturate(factor), saturate(roughness));
}

// clearcoatNormalTexture perturbs the coat only. The tangent frame is rebuilt from
// screen-space derivatives of the position and the base UVs (Schueler's cotangent
// frame), because the shared BRDF has no TANGENT to work with - that is what lets all
// six pixel shaders share one implementation instead of each passing a bitangent.
float3 SampleClearcoatNormal(float3 N, float3 P, float2 uv0, float2 uv1)
{
    if (HasClearcoatNormalTexture <= 0)
        return N;

    float2 baseUv = UvFor(uv0, uv1, BaseColorUvSet, BaseColorUvTransform, BaseColorUvScale);
    float3 dp1 = ddx(P);
    float3 dp2 = ddy(P);
    float2 duv1 = ddx(baseUv);
    float2 duv2 = ddy(baseUv);

    float3 dp2perp = cross(dp2, N);
    float3 dp1perp = cross(N, dp1);
    float3 T = dp2perp * duv1.x + dp1perp * duv2.x;
    float3 B = dp2perp * duv1.y + dp1perp * duv2.y;

    // Degenerate derivatives (flat, head-on or tiny triangles) leave no frame: keep the
    // unperturbed normal rather than normalising a zero vector.
    if (dot(T, T) < 1e-12f || dot(B, B) < 1e-12f)
        return N;

    T = normalize(T);
    B = normalize(B);

    // The coat normal rides in the composed coat map's B and A channels, which glTF
    // leaves unused in the factor (R) and roughness (G) maps, so the normal map's own
    // register could go to anisotropy (D-69). Two channels carry X and Y and Z is
    // rebuilt, so the fold costs the 8-bit precision the third channel would have
    // carried - not the vector itself.
    float4 coatTexel = TextureClearcoat.Sample(TextureSamplerClearcoat,
        UvFor(uv0, uv1, ClearcoatUvSet, ClearcoatUvTransform, ClearcoatUvScale));

    // A holds the normal's raw G, which is flipped here exactly as it was when the map
    // had a register of its own: the assets are OpenGL-convention, D3D is not.
    float2 texelXy = float2(coatTexel.b, 1.0f - coatTexel.a) * 2.0f - 1.0f;
    float3 texel = float3(texelXy, sqrt(saturate(1.0f - dot(texelXy, texelXy))));

    float3x3 mat;
    mat[0] = B;
    mat[1] = T;
    mat[2] = N;
    return normalize(mul(texel, mat));
}

//=============================================================================
// TRANSMISSION (KHR_materials_transmission, D-48)
//=============================================================================

// What is behind the surface, seen along the refracted view ray, and how much of
// the surface it replaces.
//
//   ray   = refract(-V, N, 1/ior), mirrored when refract() degenerates (TIR)
//   exit  = P + ray * thickness
//   uv    = project(exit) through View*Projection, NDC -> 0..1 with y flipped
//   weight= (1 - Fresnel) * transmission; the green channel carries the scalar the
//           caller lerps with, so the ior can spread without a float3 weight (D-67)
//
// The path and the y flip are not guessed: Capability Test 8 reproduces a
// synthetic backdrop pixel-exactly at ior 1.0 through this same code (D-47).
// Absorption is KHR_materials_volume's attenuationColor over attenuationDistance,
// applied to the sampled backdrop along the same path length (D-64).
// Where the refracted view ray leaves the medium, projected into the frame copy. The
// path and the y flip are not guessed: Capability Test 8 reproduces a synthetic backdrop
// pixel-exactly at ior 1.0 through this same projection (D-47).
float2 TransmissionBackdropUv(float3 P, float3 Nf, float3 V, float ior, float pathLength)
{
    float3 ray = refract(-V, Nf, 1.0f / max(ior, 1.0001f));
    if (dot(ray, ray) < 1e-8f)
        ray = reflect(-V, Nf);

    float4 clip = mul(float4(P + ray * pathLength, 1.0f), mul(View, Projection));
#if OPENGL
    // GL register-gap workaround: only x, y and w of clip are read, so fxc drops the
    // part of Projection that feeds clip.z. MojoShader then leaves that constant register
    // out of the GL uniform array while MonoGame still counts it, and every later
    // constant-buffer offset moves by 16 bytes (see GL_CONSTANT_OFFSET_BUG.txt in
    // MonoGame.Motils.Gltf.Demo.OpenGL). Reading clip.z keeps all four Projection registers used.
    if (clip.z > 65536.0f)
        return float2(0.0f, 0.0f);
#endif
    float w = max(abs(clip.w), 1e-5f) * sign(clip.w);
    return saturate(float2(clip.x / w * 0.5f + 0.5f, 0.5f - clip.y / w * 0.5f));
}

// The backdrop colour behind the surface along that same path, read at the level its
// roughness chose. SampleLevel rather than Sample because the backdrop is a screen copy:
// the pixel's own derivatives say nothing about how blurred the glass is, so an implicit
// mip selection would give a rough pane the same sharp room as a clean one (D-108).
float3 TransmissionBackdropAt(float3 P, float3 Nf, float3 V, float ior, float pathLength,
    float mip)
{
    return TransmissionBackdrop.SampleLevel(TransmissionBackdropSampler,
        TransmissionBackdropUv(P, Nf, V, ior, pathLength), mip).rgb;
}

// The share of the surface the transmission lobe replaces, computed from the same terms
// TransmissionBackdropColor weights with: the green channel of (1 - Fresnel) * factor, times
// the mask. It exists separately so the shaded diffuse can be dimmed by it before shading,
// which is what lets the specular lobe survive the composite (D-110). Dispersion keeps the
// base ior in the green channel, so this matches the composite's weight exactly.
float TransmissionShare(float3 N, float3 V, float2 uv0, float2 uv1)
{
    if (TransmissionFactor <= 0.0f)
        return 0.0f;

    float factor = TransmissionFactor;
    if (HasTransmissionTexture > 0)
    {
        float2 uv = UvFor(uv0, uv1, TransmissionUvSet, TransmissionUvTransform,
            TransmissionUvScale);
        factor *= TextureTransmission.Sample(TextureSamplerTransmission, uv).r;
    }

    if (factor <= 0.0f)
        return 0.0f;

    float3 Nf = dot(N, V) < 0.0f ? -N : N;
    float ior = max(TransmissionIor, 1.0001f);
    float f0 = pow((ior - 1.0f) / (ior + 1.0f), 2.0f);
    float3 F = xfresnelSchlick(saturate(dot(Nf, V)), float3(f0, f0, f0));

    return saturate((1.0f - F.g) * factor);
}

float3 TransmissionBackdropColor(float3 P, float3 N, float3 V, float2 uv0, float2 uv1,
    float3 baseColor, float roughness, out float weight)
{
    weight = 0.0f;
    if (TransmissionFactor <= 0.0f)
        return float3(0.0f, 0.0f, 0.0f);

    float factor = TransmissionFactor;

    // The transmission pair shares one texel (D-71): R masks the transmitted fraction
    // (T-43) and G scales the volume's thickness (D-65). Sampled once, and only when one
    // of the halves is present, so a material with neither never pays for the lookup.
    float4 transmissionTexel = float4(1.0f, 1.0f, 1.0f, 1.0f);
    if (HasTransmissionTexture > 0 || HasThicknessTexture > 0)
        transmissionTexel = TextureTransmission.Sample(TextureSamplerTransmission,
            UvFor(uv0, uv1, TransmissionUvSet, TransmissionUvTransform, TransmissionUvScale));

    if (HasTransmissionTexture > 0)
        factor *= transmissionTexel.r;

    if (factor <= 0.0f)
        return float3(0.0f, 0.0f, 0.0f);

    // Back faces refract as well, so face the normal at the viewer first.
#if OPENGL
    // GL: the ternary form compiles to a register rewrite that MojoShader turns into a
    // non-overlapping-looking sequence of in-place component moves, and the overlapping
    // fields corrupt the normal (one half of a cylinder then has dot(Nf, V) <= 0, so its
    // Fresnel is 1 and nothing is transmitted). The branch form compiles to a plain
    // negate and keeps the normal intact.
    float3 Nf = N;
    if (dot(N, V) < 0.0f)
        Nf = -N;
#else
    float3 Nf = dot(N, V) < 0.0f ? -N : N;
#endif

    float ior = max(TransmissionIor, 1.0001f);

    // Roughness decides how far the surface blurs what it passes, scaled by the IOR the
    // way three.js and Babylon both do it: an ior of 1.0 bends nothing and so blurs
    // nothing, and the default 1.5 leaves the authored roughness as it is (D-108).
    float backdropMip = saturate(roughness * saturate(ior * 2.0f - 2.0f)) *
        TransmissionBackdropMaxMip;

    // KHR_materials_dispersion (D-67). A real medium's ior varies with wavelength, so the
    // three channels refract to slightly different places and a bright backdrop splits into
    // coloured fringes at the silhouette. The spread is a fraction of (ior - 1), so an ior
    // of 1.0 stays undisplaced whatever the dispersion, and dispersion 0 keeps the single
    // tap the else branch below still takes - the path Capability Test 8 pins down (D-47).
    float3 iors = float3(ior, ior, ior);
    if (TransmissionDispersion > 0.0f)
    {
        float halfSpread = (ior - 1.0f) * 0.025f * TransmissionDispersion;
        iors = float3(ior - halfSpread, ior, ior + halfSpread);
    }

    // Fresnel is per channel too now, because each channel has its own ior.
    float3 F = xfresnelSchlick(saturate(dot(Nf, V)),
        pow((iors - 1.0f) / (iors + 1.0f), 2.0f));

    // KHR_materials_volume's thicknessTexture scales thicknessFactor per texel (D-65),
    // so the exit point and the absorption below follow the map. The extension stores
    // the thickness in the GREEN channel of the composed map - the channel its iridescence
    // sibling uses, and the reason reading R produced a flat row on AttenuationTest before
    // D-70. A factor of 0 is the spec's thin-walled case and stays 0 whatever the map
    // says, so a thin-walled material takes the same path it always did.
    float pathLength = TransmissionThickness;
    if (pathLength > 0.0f && HasThicknessTexture > 0)
        pathLength *= transmissionTexel.g;

    float3 backdrop;
    if (TransmissionDispersion > 0.0f)
    {
        // One tap per channel, so no dynamic vector indexing is needed. TestShader.fx has
        // driven this same form through the capability suite since D-47.
        backdrop = float3(
            TransmissionBackdropAt(P, Nf, V, iors.x, pathLength, backdropMip).r,
            TransmissionBackdropAt(P, Nf, V, iors.y, pathLength, backdropMip).g,
            TransmissionBackdropAt(P, Nf, V, iors.z, pathLength, backdropMip).b);
    }
    else
    {
        backdrop = TransmissionBackdropAt(P, Nf, V, ior, pathLength, backdropMip);
    }
    // The copy is LINEAR since A-04 - it comes from the RGBA16F scene target - so it needs no
    // decode and everything below this line is radiance: the absorption, the boundary tint and
    // the sum with the shaded surface, which is what T-106 asked for and what the 8-bit copy
    // could only approximate. Weight is untouched by any of it - absorption darkens what is
    // transmitted, it does not make the surface more reflective.
    // The backdrop is seen through pathLength of the medium, so it is absorbed before it
    // replaces the surface - in linear light, which is the difference D-305 measured.
    backdrop *= TransmissionBeer(pathLength);
    // The boundary tints what crosses it before the volume absorbs it. The spec's
    // dielectric_brdf multiplies the specular BTDF by baseColor - the "Tinting" section
    // of KHR_materials_transmission, where a thin surface's absorption is the constant
    // 1 - baseColor - so a tinted glass shows its colour with no volume at all (D-70).
    // Without this the reference swatch row of AttenuationTest, whose only signal is its
    // base colour, rendered as a bare backdrop. Both sides are linear since T-106, which
    // is the space the tint was always written for.
    backdrop *= baseColor;
    // The caller's lerp takes one scalar weight, so the green channel carries it and the
    // backdrop keeps each channel's own share: the transmitted fraction stays
    // (1 - F_channel) * factor per channel, as if the weight were a float3.
    float3 transmit = saturate((1.0f - F) * factor);
    weight = transmit.g;
    return backdrop * (transmit / max(weight, 1e-4f));
}

// KHR_materials_diffuse_transmission (D-66). Light that crosses a thin surface and
// scatters leaves in the opposite hemisphere's direction, so the best signal a raster
// pass has for it is what is behind the pixel - the backdrop copy, sampled straight along
// the view ray rather than along a refracted one. It is tinted by the transmission colour
// and weighted by the factor, which is what makes a leaf read green from the front and
// red from behind.
//
//   factor = diffuseTransmissionFactor * diffuseTransmissionTexture.a
//   colour = diffuseTransmissionColorFactor * diffuseTransmissionColorTexture.rgb
//
// The scatter itself is not simulated, only softened: since D-108 the backdrop copy has a
// mip chain, so a rough scattering surface reads a coarser level of what is behind it
// rather than a sharp one. Same class of approximation as D-50's screen-space backdrop,
// not a physical model.
float3 DiffuseTransmissionBackdrop(float3 P, float2 uv0, float2 uv1, float roughness,
    float3 scatteredLight, out float weight)
{
    weight = 0.0f;
    if (DiffuseTransmissionFactor <= 0.0f)
        return float3(0.0f, 0.0f, 0.0f);

    float2 uv = UvFor(uv0, uv1, DiffuseTransmissionUvSet,
        DiffuseTransmissionUvTransform, DiffuseTransmissionUvScale);

    float factor = DiffuseTransmissionFactor;
    float3 color = DiffuseTransmissionColor;
    if (HasDiffuseTransmissionColorTexture > 0 || HasDiffuseTransmissionFactorTexture > 0)
    {
        float4 texel = TextureDiffuseTransmission.Sample(TextureSamplerDiffuseTransmission, uv);
        if (HasDiffuseTransmissionColorTexture > 0)
            color *= texel.rgb;
        if (HasDiffuseTransmissionFactorTexture > 0)
            factor *= texel.a;
    }

    if (factor <= 0.0f)
        return float3(0.0f, 0.0f, 0.0f);

    // Straight through: the pixel's own screen position, so this is the same projection
    // and y flip TransmissionBackdropColor uses.
    float4 clip = mul(float4(P, 1.0f), mul(View, Projection));
#if OPENGL
    // GL register-gap workaround (see TransmissionBackdropUv above and
    // GL_CONSTANT_OFFSET_BUG.txt in MonoGame.Motils.Gltf.Demo.OpenGL): read clip.z so fxc keeps the
    // whole Projection matrix in the pixel-shader constant registers.
    if (clip.z > 65536.0f)
        return float3(0.0f, 0.0f, 0.0f);
#endif
    float w = max(abs(clip.w), 1e-5f) * sign(clip.w);
    float2 screenUv = saturate(float2(clip.x / w * 0.5f + 0.5f, 0.5f - clip.y / w * 0.5f));

    weight = saturate(factor);
    float mip = saturate(roughness) * TransmissionBackdropMaxMip;
    float3 result = TransmissionBackdrop.SampleLevel(TransmissionBackdropSampler, screenUv, mip).rgb * color;

    // KHR_materials_volume (D-198). The diffuse transmission spec is explicit about the
    // split of duties: "The light transport inside the volume is solely handled by
    // KHR_materials_volume and is not affected by the surface BSDF". The lobe therefore
    // only carries light across the boundary, and what it carries is absorbed over the same
    // thickness the refractive lobe uses. Without this the lobe returned an untouched copy
    // of the frame, so ScatteringSkull - attenuationDistance 0.0169 m on a 0.2 m skull, a
    // thousand-fold absorption - showed the wall behind it instead of its own body.
    float pathLength = TransmissionThickness;
    if (pathLength > 0.0f && HasThicknessTexture > 0)
    {
        float4 thicknessTexel = TextureTransmission.Sample(TextureSamplerTransmission,
            UvFor(uv0, uv1, TransmissionUvSet, TransmissionUvTransform, TransmissionUvScale));
        pathLength *= thicknessTexel.g;
    }
    float3 transmittance = TransmissionBeer(pathLength);
    result *= transmittance;

    // KHR_materials_volume_scatter (draft, D-198): what the volume does not pass straight
    // through scatters inside it and leaves again in every direction, so it reads as a
    // Lambertian body whose albedo is multiscatterColor - not as the view through the
    // object. scatteredLight is the local shading of a white surface, the cheapest honest
    // stand-in for the irradiance that seeded the scattering.
    if (MultiscatterColor.r > 0.0f || MultiscatterColor.g > 0.0f || MultiscatterColor.b > 0.0f)
        result += MultiscatterColor * scatteredLight * (1.0f - transmittance) * color;

    return result;
}

//=============================================================================
// MAIN PBR FUNCTION
//=============================================================================

// KHR_materials_anisotropy's distribution and masking terms, exactly as the extension's
// non-normative implementation gives them (D-68):
//   at = mix(alphaRoughness, 1, strength^2)   along the anisotropy direction
//   ab = alphaRoughness                       perpendicular to it
// so full strength flattens the lobe along one axis only, and a material already at
// roughness 1 cannot get any rougher there - which is why the strength test's white column
// shows no change.
float xDistributionGGXAnisotropic(float NdotH, float TdotH, float BdotH, float at, float ab)
{
    float a2 = at * ab;
    float3 f = float3(ab * TdotH, at * BdotH, a2 * NdotH);
    float w2 = a2 / max(dot(f, f), 1e-8f);
    return a2 * w2 * w2 * RECIPROCAL_PI;
}

float xVisibilityGGXAnisotropic(float NdotL, float NdotV, float BdotV, float TdotV,
    float TdotL, float BdotL, float at, float ab)
{
    float GGXV = NdotL * length(float3(at * TdotV, ab * BdotV, NdotV));
    float GGXL = NdotV * length(float3(at * TdotL, ab * BdotL, NdotL));
    return saturate(0.5f / max(GGXV + GGXL, 1e-6f));
}

// The tangent frame anisotropy needs. The vertex format carries no TANGENT, so the frame
// comes from the same screen-space cotangent construction the coat normal uses (D-52).
// Returns 0 when the derivatives degenerate, which leaves the material isotropic rather than
// handing the BRDF a zero frame.
float AnisotropyFrame(float3 N, float3 P, float2 tangentUv, out float3 T, out float3 B)
{
    T = float3(0.0f, 0.0f, 0.0f);
    B = float3(0.0f, 0.0f, 0.0f);

    float3 dp1 = ddx(P);
    float3 dp2 = ddy(P);
    float2 duv1 = ddx(tangentUv);
    float2 duv2 = ddy(tangentUv);

    float3 dp2perp = cross(dp2, N);
    float3 dp1perp = cross(N, dp1);
    float3 t = dp2perp * duv1.x + dp1perp * duv2.x;
    float3 b = dp2perp * duv1.y + dp1perp * duv2.y;

    if (dot(t, t) < 1e-12f || dot(b, b) < 1e-12f)
        return 0.0f;

    T = normalize(t);
    B = normalize(b);
    return 1.0f;
}

// A-06: how much of this light reaches the surface - 1 is fully lit, 0 fully shadowed.
//
// The map holds raw clip depth along the light, and its rows run the way the framebuffer's do:
// a quad in world +y lands in the FIRST rows (measured, ShadowTargetProbe leg D), so v is
// flipped here and nowhere else. A surface offset along its own normal by a texel and a half is
// what keeps a lit wall from shadowing itself; the depth bias then grows with the slope, because
// a texel's footprint along the light stretches as the surface turns away from it.
float ShadowFactor(float3 P, float3 N, float3 L)
{
    float3 offset = P + N * ShadowNormalOffset;
    float4 lightSpace = mul(float4(offset, 1.0f), ShadowViewProjection);
    if (lightSpace.w <= 0.0f) return 1.0f;

    float2 uv = float2(lightSpace.x * 0.5f + 0.5f, 0.5f - lightSpace.y * 0.5f);
    if (uv.x < 0.0f || uv.x > 1.0f || uv.y < 0.0f || uv.y > 1.0f) return 1.0f;

    float depth = lightSpace.z / lightSpace.w;

    // D-391: PAST THE MAP'S FAR PLANE THE MAP HOLDS NOTHING, so nothing there is shadowed - the same
    // early-out D-386 gave the point faces. The fit is a box round the casters, and a surface beyond it
    // along the light still has uv inside 0..1: its reference lands above 1 while every stored value is
    // at most the clear's 1.0, so the compare failed and the surface read as fully shadowed. A low sun
    // lays the box's far end ACROSS the ground - a 20 degree sun on a 1.5 m actor spans only about four
    // metres of light-space depth - which is why it appeared as a hard-edged black rectangle beside the
    // caster, growing as the angle came down.
    if (depth >= 1.0f) return 1.0f;

    float nDotL = saturate(dot(N, L));
    float slope = sqrt(saturate(1.0f - nDotL * nDotL)) / max(nDotL, 0.08f);
    float reference = depth - ShadowDepthBias * min(slope, 4.0f);

    float lit = 0.0f;
    [unroll]
    for (int row = -1; row <= 1; row++)
    {
        [unroll]
        for (int column = -1; column <= 1; column++)
        {
            float stored = ShadowMap.SampleLevel(ShadowSampler,
                uv + float2(column, row) * ShadowTexelSize, 0.0f).r;
            lit += reference <= stored ? 1.0f : 0.0f;
        }
    }

    return lit / 9.0f;
}

// 1 fully lit, 0 fully shadowed - ShadowFactor's meaning, against a cube instead of one map.
//
// The direction-to-uv projection stands in for the cube's own face selection: same one fetch per tap,
// same compare, which is what a TextureCube binding would cost. Whether the face boundary lands in the
// right place is not what this prices.
float PointShadowFactor(float3 P, float3 N)
{
    float3 d = P + N * PointShadowNormalOffset - PointShadowLightPosition;
    float reach = length(d);

    // The map's rows run with +y first (ShadowTargetProbe leg D), so v flips once, here.
    float2 uv = d.xy / max(abs(d.z), 1e-4f) * 0.5f;
    uv = float2(uv.x + 0.5f, 0.5f - uv.y);
    float reference = reach * PointShadowInverseFar - PointShadowDepthBias;

    // D-386: past the far plane the face holds nothing, so nothing there is shadowed (see PointAtlasFactor).
    if (reference >= 1.0f) return 1.0f;

    float lit = 0.0f;
    [unroll]
    for (int row = -1; row <= 1; row++)
    {
        [unroll]
        for (int column = -1; column <= 1; column++)
        {
            float stored = PointShadowFace.SampleLevel(PointShadowSampler,
                uv + float2(column, row) * PointShadowTexelSize, 0.0f).r;
            lit += reference <= stored ? 1.0f : 0.0f;
        }
    }

    return lit / 9.0f;
}

// D-356: the same compare against the six-cell atlas - 1 fully lit, 0 fully shadowed.
//
// The cells hold distance / far, so the pixel needs no depth reconstruction from the face matrix: the
// matrix is used for the uv only, and the compare is against the same distance the one-face function
// uses. Taps are clamped inside their cell, because a tap that walks off a 25%-slanted edge would read
// the neighbouring face's depth and shadow the boundary.
//
// Both tolerances are per-pixel and proportional to the distance, not absolute world units (D-357).
// A point light's texel footprint grows with the distance to the surface, so one absolute bias is
// acne near the lamp and no shadow at all beyond it: at this scene's size a far-plane texel came to
// 1.9 cm, which erased every 2 cm tile shadow the map actually held. PointShadowTexelSize is 1/size,
// so two texels at this distance is 2 * reach / size, and the normal offset parameter is the number
// of texels to step along the normal (1.5 there, about 2 mm at arm's length on a 1024 face).
float PointAtlasFactor(float3 P, float3 N)
{
    float lightDistance = length(P - PointShadowLightPosition);
    float texel = 2.0f * lightDistance * PointShadowTexelSize;

    float3 surface = P + N * texel * PointShadowNormalOffset;
    float3 d = surface - PointShadowLightPosition;
    float reach = length(d);
    float3 a = abs(d);

    int face;
    if (a.x >= a.y && a.x >= a.z)
        face = d.x >= 0.0f ? 0 : 1;
    else if (a.y >= a.z)
        face = d.y >= 0.0f ? 2 : 3;
    else
        face = d.z >= 0.0f ? 4 : 5;

    float4 world = float4(surface, 1.0f);
    float4 clip;
    if (face == 0) clip = mul(world, PointFaceViewProjection[0]);
    else if (face == 1) clip = mul(world, PointFaceViewProjection[1]);
    else if (face == 2) clip = mul(world, PointFaceViewProjection[2]);
    else if (face == 3) clip = mul(world, PointFaceViewProjection[3]);
    else if (face == 4) clip = mul(world, PointFaceViewProjection[4]);
    else clip = mul(world, PointFaceViewProjection[5]);

    if (clip.w <= 0.0f) return 1.0f;

    // D-365: THE PERSPECTIVE DIVIDE, which this path was missing. clip.xy is the view coordinate in world
    // units - the width of the cell in metres at that distance - not the normalised device coordinate, so
    // without /w the uv only fell inside 0..1 within a metre of the lamp and clamped to the cell's edge
    // (the cleared 1.0, i.e. "nothing here") everywhere else. That is what made a floor under a distant
    // point light read its own depth and look lit, with one small false shadow where the un-divided uv
    // happened to land on the caster. Painted for one frame (red = shipped u in range, green = shipped v,
    // blue = x/w in range): the floor was blue on every pixel and red/green only in that metre-wide patch.
    //

    // v is minus: with the divide in place the + D-362 chose threw the shadow into the mirror - the
    // floor's band ran up and left of the light's bearing at -22.94 deg where the sun's reads -0.31, and
    // the wall sampled the obelisk's silhouette where what it should read is the floor at its own foot.
    // That + was measured against the un-divided uv, where every sample landed within a metre of the
    // lamp and the sign only moved artifacts around. One divide, and the - is the one that matches.
    float2 ndc = clip.xy / clip.w;
    float2 uv = float2(0.5f + ndc.x * 0.5f, 0.5f - ndc.y * 0.5f);

    // The sun's slope-scaled bias, from the same normal offset: a surface turned away from the light
    // has a longer texel footprint along the light and needs the larger tolerance.
    float3 L = -d / max(reach, 1e-4f);
    float nDotL = saturate(dot(N, L));
    float slope = sqrt(saturate(1.0f - nDotL * nDotL)) / max(nDotL, 0.08f);
    // The bias is a fraction of THIS pixel's stored distance, so it scales with the footprint the
    // texel actually covers instead of with the map's far plane.
    float storedReach = reach * PointShadowInverseFar;
    float reference = storedReach - PointShadowDepthBias * min(slope, 4.0f) * storedReach;

    // D-386: A PIXEL BEYOND THE MAP'S FAR PLANE IS NOT IN SHADOW.
    //
    // The cells hold distance / far and are cleared to 1.0, which is the map's way of saying "nothing was
    // drawn here". A pixel farther from the lamp than the far plane therefore came out ABOVE 1 against every
    // tap's stored value and read as shadowed - so the lamp's light stopped dead at a circle. That circle's
    // radius was the far plane, which is fitted to the CASTERS (reach * 1.05 + 0.05), not to the lamp: with
    // the casters standing at the world origin the edge of the pool tracked the origin, and it grew every
    // time the lamp was moved away from it. That is the whole of "the radius grows as the light leaves 0,0,0".
    //
    // The far plane holds every caster by construction, so anything past it is outside the map and unshadowed
    // (1), exactly like the sun map's out-of-range early out above.
    if (reference >= 1.0f) return 1.0f;

    float2 cell = float2((float)(face % 3), (float)(face / 3));
    float half = PointShadowTexelSize * 0.5f;

    float lit = 0.0f;
    [unroll]
    for (int row = -1; row <= 1; row++)
    {
        [unroll]
        for (int column = -1; column <= 1; column++)
        {
            float2 tap = clamp(uv + float2(column, row) * PointShadowTexelSize, half, 1.0f - half);
            float2 atlas = (cell + tap) * float2(1.0f / 3.0f, 1.0f / 2.0f);
            float stored = PointShadowFace.SampleLevel(PointShadowSampler, atlas, 0.0f).r;
            lit += reference <= stored ? 1.0f : 0.0f;
        }
    }

    return lit / 9.0f;
}

// D-367: the same lookup PointAtlasFactor makes, painted. The face choice, the divide, the cell and
// the clamp are copied from it on purpose - a probe that computed its uv differently would answer a
// question nobody asked.
float3 PointAtlasProbeColour(float3 P, float3 N)
{
    float lightDistance = length(P - PointShadowLightPosition);
    float texel = 2.0f * lightDistance * PointShadowTexelSize;

    float3 surface = P + N * texel * PointShadowNormalOffset;
    float3 d = surface - PointShadowLightPosition;
    float reach = length(d);
    float3 a = abs(d);

    int face;
    if (a.x >= a.y && a.x >= a.z)
        face = d.x >= 0.0f ? 0 : 1;
    else if (a.y >= a.z)
        face = d.y >= 0.0f ? 2 : 3;
    else
        face = d.z >= 0.0f ? 4 : 5;

    float4 world = float4(surface, 1.0f);
    float4 clip;
    if (face == 0) clip = mul(world, PointFaceViewProjection[0]);
    else if (face == 1) clip = mul(world, PointFaceViewProjection[1]);
    else if (face == 2) clip = mul(world, PointFaceViewProjection[2]);
    else if (face == 3) clip = mul(world, PointFaceViewProjection[3]);
    else if (face == 4) clip = mul(world, PointFaceViewProjection[4]);
    else clip = mul(world, PointFaceViewProjection[5]);

    if (clip.w <= 0.0f) return float3(0.0f, 0.0f, 1.0f);

    float2 ndc = clip.xy / clip.w;
    float2 uv = float2(0.5f + ndc.x * 0.5f, 0.5f - ndc.y * 0.5f);

    float storedReach = reach * PointShadowInverseFar;
    float2 cell = float2((float)(face % 3), (float)(face / 3));
    float half = PointShadowTexelSize * 0.5f;
    float2 tap = clamp(uv, half, 1.0f - half);
    float2 atlas = (cell + tap) * float2(1.0f / 3.0f, 1.0f / 2.0f);
    float stored = PointShadowFace.SampleLevel(PointShadowSampler, atlas, 0.0f).r;

    if (PointShadowDebug == 2) return float3(stored, storedReach, 0.0f);
    return float3(uv.x, uv.y, 1.0f);
}

float4 PbrWithLightsAndEnvMap(float3 P, float4 baseColor, float4 aoMetalRoughness, float4 emissiveTexelColor, float3 N, float occlusion, float2 uv0, float2 uv1, float objectAlpha)
{
    float3 V = normalize(CameraPosition - P);
    float3 albedo = baseColor.rgb;
    float roughness = aoMetalRoughness.g * 0.98f + 0.01f;
    float smoothness = 1.0f - roughness;
    float metalness = aoMetalRoughness.b * 0.96f + 0.02f;
    float dielectricity = 1.0f - metalness;

    // KHR_materials_transmission (D-110). The transmitted share comes out of the diffuse
    // *before* the surface is shaded, and the backdrop is added back after the tone curve.
    // The reference BRDF is laid out the same way - a fresnel_mix of (diffuse *
    // (1 - transmission) + specular_btdf) with the specular term left untouched - whereas
    // replacing the whole shaded colour also replaced the highlight, which is why a glass
    // lamp lost its sun.
    float transmissionShare = TransmissionShare(N, V, uv0, uv1) * dielectricity;
    float3 baseAlbedo = albedo;
    albedo *= (1.0f - transmissionShare);
    
    // Calculate F0 (reflectance at normal incidence). The dielectric value is a
    // uniform now, not a constant, so KHR_materials_ior and KHR_materials_specular
    // reach the Fresnel term for both the punctual lights and the IBL (D-33).
    float3 dielectricF0 = DielectricSpecular;
    float specularWeight = SpecularWeight;
    if (HasSpecularColor > 0 || HasSpecularAlpha > 0)
    {
        float4 specularTexel = TextureSpecular.Sample(TextureSamplerSpecular,
            UvFor(uv0, uv1, SpecularUvSet, SpecularUvTransform, SpecularUvScale));
        if (HasSpecularColor > 0)
            dielectricF0 *= specularTexel.rgb;
        if (HasSpecularAlpha > 0)
            specularWeight *= specularTexel.a;
    }

    float3 F0 = lerp(saturate(dielectricF0), albedo, metalness);

    // KHR_materials_clearcoat (D-39). Sampled once per fragment, before the light loop,
    // because both the punctual and the IBL contribution need the coat roughness and
    // the coat normal. A factor of 0 degenerates to exactly the old shading path.
    float2 clearcoat = SampleClearcoatParams(uv0, uv1);
    float3 Nc = clearcoat.x > 0.0f ? SampleClearcoatNormal(N, P, uv0, uv1) : N;
    float ccRoughness = clamp(clearcoat.y, 0.089f, 1.0f);

    // KHR_materials_sheen (D-40). Like clearcoat, factor 0 leaves the old shading path
    // untouched, so no existing asset changed.
    float4 sheen = SampleSheen(uv0, uv1);
    float3 sheenColor = sheen.rgb;
    float sheenRough = sheen.a;

    // KHR_materials_iridescence (D-41): sampled once per fragment, because both the
    // punctual and the IBL reflection have to carry the same film tint.
    float3 iridescence = SampleIridescence(uv0, uv1);

    // KHR_materials_anisotropy (D-68, D-69). Resolved once per fragment, before the light
    // loop, because the punctual lights and the environment must agree on the same frame.
    // The map varies direction and strength per texel; the material's rotation is applied
    // on top of that direction, counter-clockwise from the tangent, and the bitangent is
    // rebuilt from the normal so the frame stays orthonormal.
    float3 anisoT = N;
    float3 anisoB = N;
    float anisoAt = 0.0f;
    float anisoAb = 0.0f;
    float anisoStrength = AnisotropyStrength;
    if (AnisotropyStrength > 0.0f)
    {
        float2 direction = float2(1.0f, 0.0f);
        float2 anisoUv = UvFor(uv0, uv1, AnisotropyUvSet, AnisotropyUvTransform, AnisotropyUvScale);
        if (HasAnisotropyTexture > 0)
        {
            float3 anisoTexel = TextureAnisotropy.Sample(TextureSamplerAnisotropy, anisoUv).rgb;
            direction = anisoTexel.rg * 2.0f - 1.0f;
            anisoStrength = saturate(anisoStrength * anisoTexel.b);

            // A texel that dequantises to (0, 0) names no direction; the spec's default
            // is (1, 0), so that is what a degenerate texel falls back to.
            if (dot(direction, direction) < 1e-6f)
                direction = float2(1.0f, 0.0f);
        }

        // The frame is measured in the map's own UV space when there is a map, because
        // that is the parameterisation its directions were authored in. Without one it
        // stays in the base colour's space, which is what the factor-only path used, so
        // that path is bit-for-bit what it was (D-68).
        float2 tangentUv = HasAnisotropyTexture > 0
            ? anisoUv
            : UvFor(uv0, uv1, BaseColorUvSet, BaseColorUvTransform, BaseColorUvScale);

        float3 frameT, frameB;
        if (AnisotropyFrame(N, P, tangentUv, frameT, frameB) > 0.5f)
        {
            float anisoCos = cos(AnisotropyRotation);
            float anisoSin = sin(AnisotropyRotation);

            // Rotate the direction in tangent space, then map it into world space. For a
            // material with no map the direction is (1, 0), so this reduces to
            // frameT*cos + frameB*sin - the form D-68 shipped.
            float2 rotated = float2(
                direction.x * anisoCos - direction.y * anisoSin,
                direction.x * anisoSin + direction.y * anisoCos);

            anisoT = normalize(frameT * rotated.x + frameB * rotated.y);
            anisoB = normalize(cross(N, anisoT));

            float alphaRoughness = roughness * roughness;
            anisoAt = lerp(alphaRoughness, 1.0f, anisoStrength * anisoStrength);
            anisoAb = alphaRoughness;
        }
    }
    
    float NdotV = max(0.0, dot(N, V));
    float3 R = 2.0 * NdotV * N - V;

    // KHR_materials_anisotropy's environment response (D-68): the spec's bent-normal
    // heuristic, which tilts the reflection towards the anisotropy direction rather than
    // stretching it. Gated, so an isotropic material reflects from exactly the mirror
    // direction it always did.
    if (anisoAt > 0.0f)
    {
        float3 bentN = normalize(cross(anisoB, V));
        bentN = normalize(cross(bentN, anisoB));

        // The spec's a = pow2(pow2(1 - strength * (1 - roughness))): flat-strength
        // materials keep the bend, ones already at roughness 1 fall back to N. The
        // strength is the per-texel one, so a map that fades the anisotropy out also
        // fades the tilt with it.
        float bend = 1.0f - anisoStrength * (1.0f - roughness);
        bend = bend * bend;
        bend = bend * bend;
        bentN = normalize(lerp(bentN, N, bend));

        float3 anisoReflect = reflect(-V, bentN);
        R = normalize(lerp(anisoReflect, bentN, roughness * roughness));
    }
    
    // Punctual lights (KHR_lights_punctual, D-74). Radiance is color * intensity, summed
    // linearly here and tone mapped once at the end - which is what makes three co-located
    // red, green and blue lights equal one white light of the same intensity.
    float3 Lo = float3(0.0f, 0.0f, 0.0f);

    // KHR_materials_diffuse_transmission replaces the diffuse lobe and nothing else: the spec's
    // dielectric_brdf is fresnel_mix(base = mix(diffuse_brdf, diffuse_btdf), layer = specular_brdf),
    // so the reflective layer sits on top of whatever the base ends up being. That needs the
    // specular part of the shading on its own, which is what these accumulate - direct and indirect
    // kept apart, because occlusion scales the indirect half only (D-200).
    float3 specularOnly = float3(0.0f, 0.0f, 0.0f);
    float3 specularIndirect = float3(0.0f, 0.0f, 0.0f);

    for (int i = 0; i < NumLights; i++)
    {
        float3 L;
        float3 radiance;
        if (LightsDirectional[i] > 0.5f)
        {
            // Lux already describes what arrives, so a directional light has neither a
            // position nor a falloff.
            L = Lights[i];
            radiance = LightsRadiance[i];
        }
        else
        {
            float3 toLight = Lights[i] - P;
            float distanceSquared = max(dot(toLight, toLight), 1e-8f);
            L = toLight * rsqrt(distanceSquared);

            // Candela spread over a sphere: inverse square is the whole of the dimming.
            float attenuation = 1.0f / distanceSquared;
            if (LightsRange[i] > 0.0f)
            {
                // range is where the light ends. A windowed falloff reaches zero there
                // instead of stepping, so the cutoff does not band.
                float normalized = sqrt(distanceSquared) / LightsRange[i];
                float window = saturate(1.0f - normalized * normalized * normalized * normalized);
                attenuation *= window * window;
            }

            if (LightsSpot[i] > 0.5f)
            {
                // KHR_lights_punctual's cone, in the spec's own terms: the angle is
                // measured from the axis, so -L (which points the way the light travels)
                // dotted with the axis is 1 on centre and cos(angle) off it. Feathering
                // from the outer angle in to the inner one keeps the rim soft instead of
                // cutting it off, and the clamp guards a file whose inner equals outer.
                float cosAngle = dot(-L, LightsAxis[i]);
                float innerCos = LightsCone[i].y;
                float outerCos = min(LightsCone[i].x, innerCos - 1e-4f);
                attenuation *= smoothstep(outerCos, innerCos, cosAngle);
            }

            // D-394: AFTER THE GATE, NOT BEFORE IT. This line used to sit above the spot block, so
            // the cone multiplied an attenuation that had already been spent and every spot shaded
            // as a plain point light. The self-check could not see it: those legs test the numbers
            // that are packed and not the picture those numbers make.
            radiance = LightsRadiance[i] * attenuation;
        }

        // Exposure scales this term only, so the IBL and every file without lights keep
        // exactly the output they had.
        radiance *= Exposure;

        // A-06: the one light that casts. Both operands are uniform, so a file with no map and a
        // switch that is off never reach the texture at all. This path compiles on DesktopGL too:
        // ps_3_0 has enough registers for the single sun map (checked with checkglsl.pl: no
        // constant-register gaps, 16 texture parameters). GltfRenderer renders the map and turns
        // ShadowEnabled on.
        if (ShadowEnabled > 0 && i == ShadowLightIndex)
        {
            radiance *= ShadowFactor(P, N, L);
        }

        // The point shadow paths stay off on DesktopGL: ps_3_0 has only 32 temp registers and the
        // 6-face atlas fails to compile there (X4507: maximum constant register index exceeded).
        // The renderer keeps the point shadow off on every backend.
#if !OPENGL
        // D-351 measurement: the same radiance through a cube lookup instead of the sun's one map.
        // Shadowing the sun's light on purpose - it lights nearly every surface in the corpus, so
        // the pixels that pay for the cube are the pixels the sun's own price was measured on.
        if (PointShadowEnabled > 0 && i == PointShadowLightIndex)
        {
            float pointShadow = PointShadowAtlas > 0 ? PointAtlasFactor(P, N) : PointShadowFactor(P, N);

            // D-367: the diagnostic paints instead of shading, so the branch's own answer is the frame.
            if (PointShadowDebug == 1) return float4(pointShadow, pointShadow, pointShadow, 1.0f);
            if (PointShadowDebug == 2 || PointShadowDebug == 3) return float4(PointAtlasProbeColour(P, N), 1.0f);
            // 4 is the A/B control a real map cannot give: the same light, the same frame, its own map
            // ignored. On minus 4 is exactly what the shadow costs, in the frame's own values.
            if (PointShadowDebug == 4) pointShadow = 1.0f;

            radiance *= pointShadow;
        }
#endif

        float3 H = normalize(L + V);
        float NdotL = max(0.0001f, dot(N, L));
        
        
        // Cook-Torrance BRDF. Anisotropy swaps only the distribution and masking terms for
        // the extension's own pair (D-68); the isotropic pair stays computed so the branch
        // below picks between them and the no-anisotropy path is unchanged.
        float NDF = xDistributionGGX(N, H, roughness);
        float G = xGeometrySmith(N, V, L, roughness);
        float vDotH = saturate(dot(H, V));
        float3 F = xfresnelSchlick(vDotH, F0);
        
        float3 kS = F;
        // The direct diffuse keeps only the dielectric Fresnel, for the reason the IBL
        // block below gives (T-105, D-310): F0 already carries the metal's share of the
        // base colour, so charging (1 - F0) * (1 - metallic) takes it out twice. The
        // reference mixes the dielectric and metal lobes - (1 - metallic) *
        // (1 - F_dielectric) - and uses the dielectric Fresnel on its punctual path too.
        float3 kD = (1.0f - xfresnelSchlick(vDotH, saturate(dielectricF0))) * (1.0f - metalness);
        
        // KHR_materials_anisotropy (D-68). Fresnel and the kS/kD split stay shared with the
        // isotropic path - only D and the Smith visibility change, which is what makes the
        // highlight stretch along the rotated tangent instead of staying round.
        float3 specular;
        if (anisoAt > 0.0f)
        {
            float anisoNdotV = max(dot(N, V), 0.0f);
            float anisoNdotL = max(dot(N, L), 0.0f);
            float D = xDistributionGGXAnisotropic(saturate(dot(N, H)), dot(anisoT, H),
                dot(anisoB, H), anisoAt, anisoAb);
            float Vis = xVisibilityGGXAnisotropic(anisoNdotL, anisoNdotV,
                dot(anisoB, V), dot(anisoT, V), dot(anisoT, L), dot(anisoB, L),
                anisoAt, anisoAb);
            specular = D * Vis * F;
        }
        else
        {
            float3 numerator = NDF * G * F;
            float denominator = 4.0f * max(dot(N, V), 0.0f) * max(dot(N, L), 0.0f);
            specular = numerator / max(denominator, 0.001f);
        }
        if (iridescence.x > 0.0f)
        {
            // The film tints the reflected lobe rather than the base: the interference
            // happens inside the coating, so only light reflected back out of it shifts
            // colour (D-41).
            specular *= lerp(float3(1.0f, 1.0f, 1.0f),
                xThinFilmTint(max(dot(H, V), 0.0f), iridescence.y, iridescence.z), iridescence.x);
        }
        
        float3 diffuseLayer = kD * albedo / PI;
        if (any(sheenColor > 0.0f))
        {
            // The sheen lobe is additive over the base, never a replacement for it (D-118).
            // This used to dim the diffuse by (1 - sheenColor), which at a white sheen
            // removed the diffuse entirely while the lobe itself is nearly zero head-on -
            // so Sheen_1 came out darker than Sheen_0 in the reference grid, where
            // Babylon's is brighter. glTF defines no diffuse attenuation for sheen, and
            // Babylon applies none.

            // Charlie distribution with the Ashikhmin visibility term and the
            // (1 - LoH)^5 Fresnel that glTF's sheen reference uses.
            float snNdotL = saturate(dot(N, L));
            float snNdotV = saturate(dot(N, V));
            float snLoH = saturate(dot(L, H));
            float alphaS = max(sheenRough * sheenRough, 1e-4f);
            float Ds = xDistributionCharlie(N, H, alphaS);
            float Vs = 1.0f / (4.0f * max(snNdotL + snNdotV - snNdotL * snNdotV, 0.001f));
            float3 Fs = sheenColor * pow(1.0f - snLoH, 5.0f);
            Lo += Fs * Ds * Vs * radiance * snNdotL;
            specularOnly += Fs * Ds * Vs * radiance * snNdotL;
        }

        float3 specularLayer = specular * specularWeight * radiance * NdotL;
        float3 baseLayer = (diffuseLayer + specular * specularWeight) * radiance * NdotL;
        if (clearcoat.x > 0.0f)
        {
            // Coat lobe, in the Filament/Khronos form: D_GGX with the coat roughness,
            // the Kelemen visibility term (which is what makes a coat read as smooth),
            // and Schlick with the coat's fixed 0.04 reflectance. The base layer is
            // dimmed by (1 - Fc) because the coat reflects part of the light first.
            float ccLoH = saturate(dot(L, H));
            float ccNdotL = saturate(dot(Nc, L));
            float Dc = xDistributionGGX(Nc, H, ccRoughness);
            float Vc = 0.25f / max(ccLoH * ccLoH, 0.001f);
            float Fc = (0.04f + 0.96f * pow(1.0f - ccLoH, 5.0f)) * clearcoat.x;
            Lo += baseLayer * (1.0f - Fc);
            Lo += Dc * Vc * Fc * radiance * ccNdotL;

            specularOnly += specularLayer * (1.0f - Fc);
            specularOnly += Dc * Vc * Fc * radiance * ccNdotL;
        }
        else
        {
            Lo += baseLayer;
            specularOnly += specularLayer;
        }
    }
    
    // Environment lighting (IBL)
    float maxMipLevel = 9;
    float mipLevel = roughness * maxMipLevel;
    float scaledRoughness = (roughness * 0.5f + 0.5f);
    
    // The specular lobe carries the mixed Fresnel, but the diffuse must not. F0 already
    // holds the metal's share of the base colour, so extinguishing the irradiance by
    // (1 - F0) on top of (1 - metalness) takes the metal's energy out twice: at a white
    // base colour that is 0.96 * (1 - m)^2 against the reference's 0.96 * (1 - m), which
    // is half the environment's diffuse at metallic 0.5 and is the mid-metallic sag the
    // lightless grid showed (T-105). The reference builds the dielectric lobe with the
    // DIELECTRIC Fresnel and mixes it against the metal lobe by metalness - that mixing
    // is what (1 - metalness) does here - so the diffuse keeps only the dielectric
    // reflectance, which is Appendix B's f_diffuse once the BRDFs are mixed rather than
    // collapsed into one premixed F0 (Khronos glTF issue 2386).
    float iblNdotV = max(dot(N, V), 0.0f);
    float3 F = xfresnelSchlickRoughness(iblNdotV, F0, roughness);
    float3 kS = F;
    float3 kD = (1.0f - xfresnelSchlickRoughness(iblNdotV, saturate(dielectricF0), roughness)) * dielectricity;
    float3 NR = N * roughness + R * smoothness;
    float3 ambient;

    if (EnvMapMode > 0)
    {
        // Split-sum IBL from the equirectangular sources (D-13): radiance sampled at a
        // mip chosen by roughness, a blurred lat-long image standing in for the
        // irradiance convolution, and the analytic split-sum fit for the scale/bias.
        float2 specularUv = Function3dCubeMapNormalTo2dSphericalUvCoordinates(NR);
        float3 prefiltered = gammaToLinear(
            ENV_RADIANCE_LOD(specularUv, roughness * EnvRoughnessMipScale));

        float2 irradianceUv = Function3dCubeMapNormalTo2dSphericalUvCoordinates(N);
        float3 irradianceIdr = gammaToLinear(
            ENV_DIFFUSE_LOD(irradianceUv, EnvDiffuseMip));

        float2 brdfTerms = EnvBRDFApprox(roughness, NdotV);

        // The split-sum's single-scattering lobe loses the energy a rough surface sends
        // back through further bounces, and on a metal that is all of its reflectance, so
        // the loss shows up as dark rough metal: the grid's metallic-1 roughness-1 cell read
        // 30% below Babylon while roughness 0 matched within 5% (D-121). Fdez-Aguera's
        // compensation (JCGT 8(1), the form three.js and the Khronos IBL helper use): the
        // share single scattering misses, Ems = 1 - Ess, comes back as a lobe of its own,
        // carrying the average Fresnel Favg = F0 + (1 - F0)/21 over the diffuse irradiance.
        float3 FssEss = F * brdfTerms.x + float3(brdfTerms.y, brdfTerms.y, brdfTerms.y);
        float Ess = brdfTerms.x + brdfTerms.y;
        float Ems = max(1.0f - Ess, 0.0f);
        float3 Favg = F0 + (1.0f - F0) * 0.047619f;
        float3 Fms = FssEss * Favg / max(1.0f - Ems * Favg, float3(0.001f, 0.001f, 0.001f));

        float3 diffuseIdr = irradianceIdr * albedo * EnvIntensity;
        float3 specularIdr = prefiltered * FssEss * EnvIntensity * specularWeight
            + irradianceIdr * (Fms * Ems) * EnvIntensity * specularWeight;
        if (iridescence.x > 0.0f)
        {
            specularIdr *= lerp(float3(1.0f, 1.0f, 1.0f),
                xThinFilmTint(NdotV, iridescence.y, iridescence.z), iridescence.x);
        }

        ambient = kD * diffuseIdr + specularIdr;
        specularIndirect = specularIdr;
    }
    else
    {
        // No environment image, so there is no indirect light to add. The cube-map
        // fallback this replaced needed a TextureCube this editor never bound (D-51).
        ambient = float3(0.0f, 0.0f, 0.0f);
    }
    
    // Occlusion scales the indirect term only, so a shadowed crease keeps its direct
    // highlight. Until now R was read into a variable nothing then used (T-20d).
    ambient *= occlusion;
    specularIndirect *= occlusion;

    // Sheen under the environment reads as a rim that grows towards grazing angles, so
    // it is the prefiltered radiance at N weighted by (1 - NdotV)^3 and the sheen colour.
    // A stand-in for a full Charlie IBL response, recorded as T-35 (D-40).
    if (any(sheenColor > 0.0f))
    {
        float sheenNdotV = saturate(dot(N, V));
        float sheenRim = pow(1.0f - sheenNdotV, 3.0f);
        float3 sheenEnv;
        if (EnvMapMode > 0)
        {
            sheenEnv = gammaToLinear(
                ENV_RADIANCE_LOD(Function3dCubeMapNormalTo2dSphericalUvCoordinates(N),
                    sheenRough * EnvRoughnessMipScale)) * EnvIntensity;
        }
        else
        {
            sheenEnv = float3(0.0f, 0.0f, 0.0f);
        }
        ambient += sheenEnv * sheenColor * sheenRim;
        specularIndirect += sheenEnv * sheenColor * sheenRim;

        // The rim vanishes head-on, which left a white-sheen patch no brighter than its
        // uncoated twin once the old (1 - sheenColor) dimming was gone. Charlie peaks at
        // grazing, but the environment arrives from every direction, so a flat patch keeps
        // a little sheen: 0.10 * roughness^2 of the irradiance is the fit that puts this
        // grid's white-sheen tile about 2% above Sheen_0, which is the size of the lift
        // the Babylon capture shows in its sampled box (T-35, D-118).
        float3 sheenIrradiance = float3(0.0f, 0.0f, 0.0f);
        if (EnvMapMode > 0)
        {
            float2 sheenIrradianceUv = Function3dCubeMapNormalTo2dSphericalUvCoordinates(N);
            sheenIrradiance = gammaToLinear(
                ENV_DIFFUSE_LOD(sheenIrradianceUv, EnvDiffuseMip)) * EnvIntensity;
        }
        ambient += sheenIrradiance * sheenColor * (0.10f * sheenRough * sheenRough);
        specularIndirect += sheenIrradiance * sheenColor * (0.10f * sheenRough * sheenRough);
    }

    // The coat also reflects the environment, and it hides part of the base IBL. The
    // split-sum terms are reused with the coat's own NdotV and roughness (D-39).
    if (clearcoat.x > 0.0f)
    {
        float ccNdotV = saturate(dot(Nc, V));
        float coatFresnel = (0.04f + 0.96f * pow(1.0f - ccNdotV, 5.0f)) * clearcoat.x;
        ambient *= (1.0f - coatFresnel);
        specularIndirect *= (1.0f - coatFresnel);

        float3 ccR = 2.0f * ccNdotV * Nc - V;
        if (EnvMapMode > 0)
        {
            float2 ccUv = Function3dCubeMapNormalTo2dSphericalUvCoordinates(ccR);
            float3 ccPrefiltered = gammaToLinear(
                ENV_RADIANCE_LOD(ccUv, ccRoughness * EnvRoughnessMipScale));
            float2 ccBrdf = EnvBRDFApprox(ccRoughness, ccNdotV);
            ambient += ccPrefiltered * (0.04f * ccBrdf.x + ccBrdf.y) * clearcoat.x * EnvIntensity;
            specularIndirect += ccPrefiltered * (0.04f * ccBrdf.x + ccBrdf.y) * clearcoat.x * EnvIntensity;
        }
    }

    // Combine lighting. Emission is deliberately NOT part of this sum - see below.
    // emissiveTexelColor is white when the material has no emissiveTexture, so emission
    // reduces to emissiveFactor * strength. It used to fall back to black, which multiplied
    // the factor away and left all six cubes of EmissiveStrengthTest identical grey - the
    // material there is baseColor 0 with a factor and a strength but no map (D-37).
    float3 emission = emissiveTexelColor.rgb * EmissiveColor;
    float3 linearOut = ambient + Lo;

    // KHR_materials_transmission (D-48, D-110) - and since T-106 this is a sum of RADIANCE, not
    // of two tonemapped numbers. The surface arrives already dimmed by the share its diffuse
    // gave up, the backdrop arrives decoded to linear by TransmissionBackdropColor, and the
    // curve runs once over the total. Before this the composite was
    // (tone map of S) + w * (tone map of B), which inverts to more than S + w * B and by more
    // the brighter the tile: the grid's transmission row scaled x3.2-3.95 with a tripled
    // punctual term where an opaque tile scaled x2.95-3.00 (D-312 measured it, T-106 named it).
    // A metal transmits nothing: the spec puts it plainly - at metallicFactor 1.0 the value of
    // transmissionFactor does not matter - because what a metal does not reflect it absorbs.
    // Scaling both weights by the dielectric share is what makes the metallic row of
    // TransmissionTest read as metal instead of glass (D-108).
    float transmissionWeight;
    float3 transmitted = TransmissionBackdropColor(P, N, V, uv0, uv1, baseAlbedo, roughness,
        transmissionWeight);
    transmissionWeight *= dielectricity;
    linearOut += transmitted * transmissionWeight;

    // Emission is radiance like every other term now, so it joins the sum here instead of being
    // added after a curve that no longer exists in this shader. It used to be added in display
    // space on purpose (D-36), and the reason is worth keeping in view: under Reinhard, tone
    // mapping emission first sent strength 3.0 to 0.75 (0.88 after gamma) however large the
    // strength grew, so a strength-3 sphere of CompareEmissiveStrength landed within a few percent
    // of the plain one; added after the curve it clipped to the glowing white patch the Khronos
    // screenshot shows. PBR Neutral does not normalise that way - 3.0 arrives at about 0.95 after
    // gamma, 30 at about 0.99 - so with the HDR target the authored strength still reads without
    // any of it being clipped on the way in. The texel needs no gamma decode, which is the
    // convention every other map here follows (D-323: an authored 0.82 albedo reaches 225 counts
    // because the map is read as linear).
    //
    // A-04: above this line everything is RADIANCE in a linear RGBA16F target. The display curve
    // is gone from this file; Content/DisplayEffect.fx runs it once over the whole frame, after
    // this pass and before the 2D panels.
    float3 outColor = linearOut + emission;

    // KHR_materials_diffuse_transmission (D-66): the share of light the surface passes
    // through replaces the same share of its shaded colour, so at factor 1 only the tinted
    // backdrop remains - and since D-198 that backdrop has crossed the volume's thickness
    // first, so an absorbing body shows its own scattered colour rather than what is behind
    // it. A material may carry both lobes; the diffuse one is applied last, because it is
    // the light that scattered on the way out.
    float diffuseTransmissionWeight;
    float3 diffuseTransmitted = DiffuseTransmissionBackdrop(P, uv0, uv1, roughness,
        ambient + Lo, diffuseTransmissionWeight);
    diffuseTransmissionWeight *= dielectricity;

    // Only the diffuse half is replaced. The specular layer is taken back out of the shading, the
    // transmitted light goes in its place, and the layer goes back on top - which is what the spec
    // asks for and what makes a translucent body read frosted rather than matte (D-200). A material
    // with the factor at 0 takes the old line to the letter, so nothing else in the corpus moves.
    if (diffuseTransmissionWeight > 0.0f)
    {
        // A-04: both sides are radiance, so the subtraction is exact. It used to run in display
        // space - the specular had to cross the curve before it could be taken out and put back,
        // and the two did not quite cancel (T-60, which this closes).
        float3 specularRadiance = specularOnly + specularIndirect;

        outColor = lerp(max(outColor - specularRadiance, 0.0f), diffuseTransmitted,
            diffuseTransmissionWeight) + specularRadiance;
    }
    else
    {
        outColor = lerp(outColor, diffuseTransmitted, diffuseTransmissionWeight);
    }

    // Alpha used to be forced to 1.0 here, which made every BLEND material opaque no
    // matter what the draw state said. The material alpha now reaches the blend unit,
    // so alphaMode BLEND can show. KHR_materials_transmission is not folded into alpha
    // any more (D-48): a transmissive material composites through the refraction above
    // and writes opaque here, so the glass keeps its depth (T-26).
    if (transmissionWeight > 0.0f || diffuseTransmissionWeight > 0.0f)
        return float4(outColor, 1.0f);

    // T-49: coverage is the base colour factor times baseColorTexture's alpha, passed in
    // as objectAlpha. COLOR_0's alpha stays out of it on purpose - glTF gives vertex colour
    // no coverage meaning, and folding it in would start fading materials that ignore it.
    return float4(outColor, objectAlpha);
}

//=============================================================================
// VERTEX SHADER INPUT STRUCTURES
//=============================================================================

// Structure for skinned meshes with full tangent basis
struct VsInSkinColTexNormTanBiTanWeights
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float3 Normal : NORMAL0;
    float3 Tangent : NORMAL1;
    float3 BiTangent : NORMAL2;
    float4 BlendIndices : BLENDINDICES0;
    float4 BlendWeights : BLENDWEIGHT0;
};

// Structure for skinned meshes with normals only
struct VsInSkinColTexNormWeights
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float3 Normal : NORMAL0;
    float4 BlendIndices : BLENDINDICES0;
    float4 BlendWeights : BLENDWEIGHT0;
};

// Structure for non-skinned meshes with normals
struct VsInColTexNorm
{
    float4 Position : POSITION0;
    float4 Color : Color0;
    float3 Normal : NORMAL0;
    float3 Tangent : NORMAL1;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
};

// Structure for normal mapped primitives
struct VsNormMapInput
{
    float4 Position : POSITION0;
    float3 Normal : NORMAL0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float3 Tangent : NORMAL1;
};

// Structure for color + texture (no lighting)
struct VsInColTex
{
    float4 Position : POSITION0;
    float4 Color : Color0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
};

// Structure for texture only
struct VsInTex
{
    float4 Position : POSITION0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
};

// Structure for color only
struct VsInCol
{
    float4 Position : POSITION0;
    float4 Color : Color0;
};

//=============================================================================
// INSTANCED VARIANTS (Notes/InstancingPlan.txt I-05)
//
// A batch draws one geometry N times in a single call. The per-instance world matrix
// arrives on a second vertex stream bound at instance frequency: four float4 rows, which
// are the rows of the same matrix the single-draw shaders take from World, so
// mul(pos, m) places an instance exactly where the per-mesh path placed it. Four, not
// three: with row vectors the translation is the fourth row, and a float4x3 stream drops
// it - the nine cubes of InterpolationTest all landed on the origin when this stream
// carried three.
//
// The rows sit on TEXCOORD2..4 because geometry already owns POSITION0, COLOR0,
// TEXCOORD0..1, NORMAL0..2, BLENDINDICES0 and BLENDWEIGHT0, and these inputs read
// nothing else from that stream.
//
// Inside #if !OPENGL on purpose: the GL profile compiles vs_3_0, which has no
// SV_InstanceID, so instancing is not available there (T-51). A GL build simply has
// no Inst technique and RuntimeModel.Draw falls back to one draw per mesh.
//=============================================================================

#if !OPENGL

// Row-vector convention, as everywhere else in this file: mul(vec, mat).
float4x4 InstanceWorldFromRows(float4 row0, float4 row1, float4 row2, float4 row3)
{
    return float4x4(row0, row1, row2, row3);
}

struct VsInColTexInst
{
    float4 Position : POSITION0;
    float4 Color : Color0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float4 InstanceRow0 : TEXCOORD2;
    float4 InstanceRow1 : TEXCOORD3;
    float4 InstanceRow2 : TEXCOORD4;
    float4 InstanceRow3 : TEXCOORD5;
};

struct VsInColTexNormInst
{
    float4 Position : POSITION0;
    float4 Color : Color0;
    float3 Normal : NORMAL0;
    float3 Tangent : NORMAL1;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float4 InstanceRow0 : TEXCOORD2;
    float4 InstanceRow1 : TEXCOORD3;
    float4 InstanceRow2 : TEXCOORD4;
    float4 InstanceRow3 : TEXCOORD5;
};

struct VsInNormMapInst
{
    float4 Position : POSITION0;
    float3 Normal : NORMAL0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float3 Tangent : NORMAL1;
    float4 InstanceRow0 : TEXCOORD2;
    float4 InstanceRow1 : TEXCOORD3;
    float4 InstanceRow2 : TEXCOORD4;
    float4 InstanceRow3 : TEXCOORD5;
};

struct VsInTexInst
{
    float4 Position : POSITION0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float4 InstanceRow0 : TEXCOORD2;
    float4 InstanceRow1 : TEXCOORD3;
    float4 InstanceRow2 : TEXCOORD4;
    float4 InstanceRow3 : TEXCOORD5;
};

struct VsInColInst
{
    float4 Position : POSITION0;
    float4 Color : Color0;
    float4 InstanceRow0 : TEXCOORD2;
    float4 InstanceRow1 : TEXCOORD3;
    float4 InstanceRow2 : TEXCOORD4;
    float4 InstanceRow3 : TEXCOORD5;
};

// The skinned twins. Every geometry semantic the plain skinned shader reads is here
// unchanged, because the palette comes from the same Bones array; the instance rows are
// additive, so the only thing that varies per copy is the world matrix.
struct VsInSkinColTexNormTanBiTanWeightsInst
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float3 Normal : NORMAL0;
    float3 Tangent : NORMAL1;
    float3 BiTangent : NORMAL2;
    float4 BlendIndices : BLENDINDICES0;
    float4 BlendWeights : BLENDWEIGHT0;
    float4 InstanceRow0 : TEXCOORD2;
    float4 InstanceRow1 : TEXCOORD3;
    float4 InstanceRow2 : TEXCOORD4;
    float4 InstanceRow3 : TEXCOORD5;
};

struct VsInSkinColTexNormWeightsInst
{
    float4 Position : POSITION0;
    float4 Color : COLOR0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float3 Normal : NORMAL0;
    float4 BlendIndices : BLENDINDICES0;
    float4 BlendWeights : BLENDWEIGHT0;
    float4 InstanceRow0 : TEXCOORD2;
    float4 InstanceRow1 : TEXCOORD3;
    float4 InstanceRow2 : TEXCOORD4;
    float4 InstanceRow3 : TEXCOORD5;
};

#endif

//=============================================================================
// VERTEX SHADER OUTPUT STRUCTURES
//=============================================================================

// Output for skinned meshes with full tangent basis
struct VsOutSkinTexNormalMapTanBiTan
{
    float4 Position : SV_Position;
    float4 Color : COLOR0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD5;
    float3 Position3D : TEXCOORD1;
    float3 Normal3D : TEXCOORD2;
    float3 Tangent3D : TEXCOORD3;
    float3 BiTangent3D : TEXCOORD4;
};

// Output for skinned meshes with normals only
struct VsOutSkinColTexNorm
{
    float4 Position : SV_Position;
    float4 Color : COLOR0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD5;
    float3 Position3D : TEXCOORD1;
    float3 Normal3D : TEXCOORD2;
};

// Output for non-skinned meshes with normals
struct VsOutColTexNorm
{
    float4 Position : SV_Position;
    float4 Color : Color0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD5;
    float3 Position3D : TEXCOORD1;
    float3 Normal3D : TEXCOORD2;
    float3 Tangent3D : TEXCOORD3;
};

// Output for normal mapped primitives
struct VsNormMapOutput
{
    float4 Position : SV_Position;
    float4 Position3D : TEXCOORD4;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD5;
    float3 Normal : TEXCOORD1;
    float3 Tangent : TEXCOORD2;
};

// Output for color + texture
struct VsOutColTex
{
    float4 Position : SV_Position;
    float4 Color : Color0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD5;
};

// Output for texture only
struct VsOutTex
{
    float4 Position : SV_Position;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD5;
};

// Output for color only
struct VsOutCol
{
    float4 Position : SV_Position;
    float4 Color : Color0;
};

//=============================================================================
// VERTEX SHADERS
//=============================================================================

// Vertex shader for skinned meshes with full tangent basis
VsOutSkinTexNormalMapTanBiTan VsSkinTexTanBiTanNormalMap(VsInSkinColTexNormTanBiTanWeights input)
{
    VsOutSkinTexNormalMapTanBiTan output;
    
    float4x4 mbones = FunctionBoneMatrixCalculation(input.BlendIndices, input.BlendWeights);
    
    float4 pos = mul(input.Position, mbones);
    float3 norm = mul(float4(input.Normal, 0.0f), mbones).xyz;
    float3 tan = mul(float4(input.Tangent, 0.0f), mbones).xyz;
    float3 bitan = mul(float4(input.BiTangent, 0.0f), mbones).xyz;
    
    pos = mul(pos, World);
    norm = normalize(mul(float4(norm, 0.0f), World)).xyz;
    tan = normalize(mul(float4(tan, 0.0f), World)).xyz;
    bitan = normalize(mul(float4(bitan, 0.0f), World)).xyz;
    
    output.Color = input.Color;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    output.Position3D = pos.xyz;
    output.Normal3D = norm;
    output.Tangent3D = tan;
    output.BiTangent3D = bitan;
    
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    
    return output;
}

// Vertex shader for skinned meshes with normals only
VsOutSkinColTexNorm VsSkinBaseTexNormals(VsInSkinColTexNormWeights input)
{
    VsOutSkinColTexNorm output;
    
    float4x4 mbones = FunctionBoneMatrixCalculation(input.BlendIndices, input.BlendWeights);
    
    float4 pos = mul(input.Position, mbones);
    float3 norm = mul(float4(input.Normal, 0.0f), mbones).xyz;
    
    pos = mul(pos, World);
    norm = normalize(mul(float4(norm, 0.0f), World)).xyz;
    
    output.Color = input.Color;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    output.Position3D = pos.xyz;
    output.Normal3D = norm;
    
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    
    return output;
}

// Vertex shader for non-skinned meshes with normals
VsOutColTexNorm VsColorTextureNorm(VsInColTexNorm input)
{
    VsOutColTexNorm output;
    
    float4 pos = mul(input.Position, World);
    output.Color = input.Color;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    output.Position3D = pos.xyz;
    output.Normal3D = normalize(mul(float4(input.Normal, 0.0f), World)).xyz;
    output.Tangent3D = normalize(mul(float4(input.Tangent, 0.0f), World)).xyz;
    
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    
    return output;
}

// Vertex shader for normal mapped primitives
VsNormMapOutput VsNormMap(VsNormMapInput input)
{
    VsNormMapOutput output;
    
    output.Position3D = mul(input.Position, World);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(output.Position3D, vp);
    output.Normal = normalize(mul(float4(input.Normal, 0.0f), World)).xyz;
    output.Tangent = normalize(mul(float4(input.Tangent, 0.0f), World)).xyz;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    
    return output;
}

// Vertex shader for color + texture (no lighting)
VsOutColTex VsColorTexture(VsInColTex input)
{
    VsOutColTex output;
    
    float4 pos = mul(input.Position, World);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    output.Color = input.Color;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    
    return output;
}

// Vertex shader for texture only
VsOutTex VsTexture(VsInTex input)
{
    VsOutTex output;
    
    float4 pos = mul(input.Position, World);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    
    return output;
}

// Vertex shader for color only
VsOutCol VsColor(VsInCol input)
{
    VsOutCol output;
    
    float4 pos = mul(input.Position, World);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    output.Color = input.Color;
    
    return output;
}

//=============================================================================
// SHADOW DEPTH PASS
//
// GltfRenderer.RenderShadowMap sets View and Projection to the directional light's
// view and orthographic projection, so mul(pos, mul(View, Projection)) is the same
// transform ShadowFactor uses with ShadowViewProjection. The pixel shader writes raw
// light-space clip depth z/w, which is what the shadow map stores and compares.
// No pixel registers are spent on anything else, which is what lets it compile on
// DesktopGL as ps_3_0.
//=============================================================================

struct ShadowVsOut
{
    float4 Position : SV_Position;
    float ClipDepth : TEXCOORD0;
};

ShadowVsOut VsShadowDepth(VsInColTexNorm input)
{
    ShadowVsOut output;
    // Keep every vertex input referenced. The DX12 shader compiler strips unused
    // inputs from the shader signature, and MonoGame's DX12 pipeline then fails to
    // build the input layout for the full vertex declaration (E_INVALIDARG on the first
    // shadow draw). The branch is never taken for normal data and costs nothing.
    float keep = input.Color.x + input.Normal.x + input.Tangent.x
        + input.TexureCoordinateA.x + input.TexureCoordinateB.x;
    float4 pos = mul(input.Position, World);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    if (keep < -65536.0f) output.Position = float4(0.0f, 0.0f, 0.0f, 0.0f);
    float w = output.Position.w;
    if (abs(w) < 1e-6f) w = 1e-6f;
    output.ClipDepth = output.Position.z / w;
    return output;
}

ShadowVsOut VsShadowDepthSkinned(VsInSkinColTexNormWeights input)
{
    ShadowVsOut output;
    // Same input-signature guard as VsShadowDepth above.
    float keep = input.Color.x + input.Normal.x
        + input.TexureCoordinateA.x + input.TexureCoordinateB.x;
    float4x4 mbones = FunctionBoneMatrixCalculation(input.BlendIndices, input.BlendWeights);
    float4 pos = mul(input.Position, mbones);
    pos = mul(pos, World);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    if (keep < -65536.0f) output.Position = float4(0.0f, 0.0f, 0.0f, 0.0f);
    float w = output.Position.w;
    if (abs(w) < 1e-6f) w = 1e-6f;
    output.ClipDepth = output.Position.z / w;
    return output;
}

float4 PsShadowDepth(ShadowVsOut input) : SV_TARGET
{
    return float4(input.ClipDepth, 0.0f, 0.0f, 1.0f);
}

#if !OPENGL
//=============================================================================
// INSTANCED VERTEX SHADERS (I-05)
//
// Each is the pass above with World replaced by the instance's own rows from stream 1;
// the pixel shaders are untouched, which is why a batched frame has to match the
// per-mesh frame pixel for pixel rather than merely looking alike.
//
// The two skinned passes have Inst twins too. A skinned mesh does not need one palette per
// copy: UpdateBoneMatrices already folds inverse(meshWorld) into each bone, so the palette
// is in mesh-local space and the copies of one node share it exactly. What differs per copy
// is the world matrix, which is what the rows carry - so the batch binds Bones once, skins
// each vertex with the shared palette, and places the result with the instance's rows,
// in the same order the plain pass applies World.
//=============================================================================

VsOutColTex VsColorTextureInst(VsInColTexInst input)
{
    VsOutColTex output;
    
    float4x4 world = InstanceWorldFromRows(input.InstanceRow0, input.InstanceRow1, input.InstanceRow2, input.InstanceRow3);
    float4 pos = mul(input.Position, world);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    output.Color = input.Color;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    
    return output;
}

VsOutColTexNorm VsColorTextureNormInst(VsInColTexNormInst input)
{
    VsOutColTexNorm output;
    
    float4x4 world = InstanceWorldFromRows(input.InstanceRow0, input.InstanceRow1, input.InstanceRow2, input.InstanceRow3);
    float4 pos = mul(input.Position, world);
    output.Color = input.Color;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    output.Position3D = pos.xyz;
    output.Normal3D = normalize(mul(float4(input.Normal, 0.0f), world)).xyz;
    output.Tangent3D = normalize(mul(float4(input.Tangent, 0.0f), world)).xyz;
    
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    
    return output;
}

VsNormMapOutput VsNormMapInst(VsInNormMapInst input)
{
    VsNormMapOutput output;
    
    float4x4 world = InstanceWorldFromRows(input.InstanceRow0, input.InstanceRow1, input.InstanceRow2, input.InstanceRow3);
    output.Position3D = mul(input.Position, world);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(output.Position3D, vp);
    output.Normal = normalize(mul(float4(input.Normal, 0.0f), world)).xyz;
    output.Tangent = normalize(mul(float4(input.Tangent, 0.0f), world)).xyz;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    
    return output;
}

VsOutTex VsTextureInst(VsInTexInst input)
{
    VsOutTex output;
    
    float4x4 world = InstanceWorldFromRows(input.InstanceRow0, input.InstanceRow1, input.InstanceRow2, input.InstanceRow3);
    float4 pos = mul(input.Position, world);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    
    return output;
}

VsOutCol VsColorInst(VsInColInst input)
{
    VsOutCol output;
    
    float4x4 world = InstanceWorldFromRows(input.InstanceRow0, input.InstanceRow1, input.InstanceRow2, input.InstanceRow3);
    float4 pos = mul(input.Position, world);
    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);
    output.Color = input.Color;
    
    return output;
}

// Skinned twins: identical to VsSkinTexTanBiTanNormalMap and VsSkinBaseTexNormals above,
// including the shared Bones lookup, with World taken from the instance's rows instead of
// the uniform. Anything else would make a batched frame differ from the per-copy frame.
VsOutSkinTexNormalMapTanBiTan VsSkinTexTanBiTanNormalMapInst(VsInSkinColTexNormTanBiTanWeightsInst input)
{
    VsOutSkinTexNormalMapTanBiTan output;

    float4x4 mbones = FunctionBoneMatrixCalculation(input.BlendIndices, input.BlendWeights);
    float4x4 world = InstanceWorldFromRows(input.InstanceRow0, input.InstanceRow1, input.InstanceRow2, input.InstanceRow3);

    float4 pos = mul(input.Position, mbones);
    float3 norm = mul(float4(input.Normal, 0.0f), mbones).xyz;
    float3 tan = mul(float4(input.Tangent, 0.0f), mbones).xyz;
    float3 bitan = mul(float4(input.BiTangent, 0.0f), mbones).xyz;

    pos = mul(pos, world);
    norm = normalize(mul(float4(norm, 0.0f), world)).xyz;
    tan = normalize(mul(float4(tan, 0.0f), world)).xyz;
    bitan = normalize(mul(float4(bitan, 0.0f), world)).xyz;

    output.Color = input.Color;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    output.Position3D = pos.xyz;
    output.Normal3D = norm;
    output.Tangent3D = tan;
    output.BiTangent3D = bitan;

    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);

    return output;
}

VsOutSkinColTexNorm VsSkinBaseTexNormalsInst(VsInSkinColTexNormWeightsInst input)
{
    VsOutSkinColTexNorm output;

    float4x4 mbones = FunctionBoneMatrixCalculation(input.BlendIndices, input.BlendWeights);
    float4x4 world = InstanceWorldFromRows(input.InstanceRow0, input.InstanceRow1, input.InstanceRow2, input.InstanceRow3);

    float4 pos = mul(input.Position, mbones);
    float3 norm = mul(float4(input.Normal, 0.0f), mbones).xyz;

    pos = mul(pos, world);
    norm = normalize(mul(float4(norm, 0.0f), world)).xyz;

    output.Color = input.Color;
    output.TexureCoordinateA = input.TexureCoordinateA;
    output.TexureCoordinateB = input.TexureCoordinateB;
    output.Position3D = pos.xyz;
    output.Normal3D = norm;

    float4x4 vp = mul(View, Projection);
    output.Position = mul(pos, vp);

    return output;
}

#endif

//=============================================================================
// PIXEL SHADERS
//   
//   latest big change
//     float4 baseColor = tex2D(TextureSamplerBaseColor, WrapUv(input.TexureCoordinateA));
//     this seems to be the gltf way or close to it. there may additionally be a factor value.
//     float4 baseColor = tex2D(TextureSamplerBaseColor, WrapUv(input.TexureCoordinateA)) * MaterialColor * input.Color; 
//=============================================================================

// The one place a normal-mapped pass builds its basis. The vertex stream's tangent comes from
// the normal, not from the map's UVs, so shading with it turns the detail around the surface
// normal instead of following the texture (T-21d). TangentFromUv reads the frame back out of
// screen-space derivatives of the world position and of the map's own UVs, and falls back to
// the vertex axis only where those UVs degenerate.
float3 NormalBasisFromUv(float3 normal, float3 position, float2 uvA, float2 uvB)
{
    float2 normalUv = UvFor(uvA, uvB, NormalUvSet, NormalUvTransform, NormalUvScale);
    float3 T = TangentFromUv(normal, position, normalUv);
    return FunctionNormalMapGeneratedBiTangent(normal, T, normalUv);
}

// PBR pixel shader for skinned meshes with normal maps and metal/roughness
float4 PsBaseTanBiTanNormalMapMetalRoughEmissive(VsOutSkinTexNormalMapTanBiTan input) : SV_TARGET
{
    float4 baseTexel = SampleBaseColorLinear(UvFor(input.TexureCoordinateA, input.TexureCoordinateB, BaseColorUvSet, BaseColorUvTransform, BaseColorUvScale));
    float4 baseColor = baseTexel * MaterialColor * input.Color;
    float objectAlpha = MaterialColor.a * baseTexel.a;
    clip(baseColor.a - AlphaCutoff);
    
    float3 N = NormalBasisFromUv(input.Normal3D, input.Position3D, input.TexureCoordinateA, input.TexureCoordinateB);
    float4 emissiveTexelColor = HasEmissive > 0
        ? TextureEmissive.Sample(TextureSamplerEmissive, UvFor(input.TexureCoordinateA, input.TexureCoordinateB, EmissiveUvSet, EmissiveUvTransform, EmissiveUvScale))
        : float4(1.0f, 1.0f, 1.0f, 1.0f);
    float4 metalRoughness = ResolveMetalRoughness(input.TexureCoordinateA, input.TexureCoordinateB);
    
    return PbrWithLightsAndEnvMap(input.Position3D, baseColor, metalRoughness, emissiveTexelColor, N,
        SampleOcclusion(input.TexureCoordinateA, input.TexureCoordinateB),
        input.TexureCoordinateA, input.TexureCoordinateB, objectAlpha);
}

//// PBR pixel shader for skinned meshes (basic)
//float4 PsBaseTanBiTanNormEmissive(VsOutSkinColTexNorm input) : COLOR0
//{
//    float3 N = input.Normal3D;
//    float4 baseColor = tex2D(TextureSamplerBaseColor, WrapUv(input.TexureCoordinateA)) * MaterialColor * input.Color;
//    float4 emissiveTexelColor = tex2D(TextureSamplerEmissive, WrapUv(input.TexureCoordinateA));
    
//    return PbrWithLightsAndEnvMap(input.Position3D, baseColor,
//        ResolveMetalRoughness(input.TexureCoordinateA, input.TexureCoordinateB), emissiveTexelColor, N,
//        SampleOcclusion(input.TexureCoordinateA, input.TexureCoordinateB));
//}

float4 PsBaseTanBiTanNormEmissive(VsOutSkinColTexNorm input) : SV_TARGET
{
    float3 N = input.Normal3D;
    float4 baseTexel = SampleBaseColorLinear(UvFor(input.TexureCoordinateA, input.TexureCoordinateB, BaseColorUvSet, BaseColorUvTransform, BaseColorUvScale));
    float4 baseColor = baseTexel * MaterialColor * input.Color;
    float objectAlpha = MaterialColor.a * baseTexel.a;
    clip(baseColor.a - AlphaCutoff);
    float4 emissiveTexelColor = HasEmissive > 0
        ? TextureEmissive.Sample(TextureSamplerEmissive, UvFor(input.TexureCoordinateA, input.TexureCoordinateB, EmissiveUvSet, EmissiveUvTransform, EmissiveUvScale))
        : float4(1.0f, 1.0f, 1.0f, 1.0f);
    
    return PbrWithLightsAndEnvMap(input.Position3D, baseColor,
        ResolveMetalRoughness(input.TexureCoordinateA, input.TexureCoordinateB), emissiveTexelColor, N,
        SampleOcclusion(input.TexureCoordinateA, input.TexureCoordinateB),
        input.TexureCoordinateA, input.TexureCoordinateB, objectAlpha);
}

// PBR pixel shader for non-skinned meshes. Every map is optional: the loader sends a
// Has* flag per texture, so an absent one falls back to a factor or to neutral
// instead of sampling whatever the previous mesh left bound (T-21).
float4 PsColorTextureNorm(VsOutColTexNorm input) : SV_TARGET
{
    float3 N = input.Normal3D;
    if (HasNormalMap > 0)
    {
        // Not input.Tangent3D: the frame comes from this map's own UVs (T-21d).
        N = NormalBasisFromUv(N, input.Position3D, input.TexureCoordinateA, input.TexureCoordinateB);
    }
    float4 baseTexel = SampleBaseColorLinear(UvFor(input.TexureCoordinateA, input.TexureCoordinateB, BaseColorUvSet, BaseColorUvTransform, BaseColorUvScale));
    float4 baseColor = baseTexel * MaterialColor * input.Color;
    float objectAlpha = MaterialColor.a * baseTexel.a;
    clip(baseColor.a - AlphaCutoff);
    float4 emissiveTexelColor = HasEmissive > 0
        ? TextureEmissive.Sample(TextureSamplerEmissive, UvFor(input.TexureCoordinateA, input.TexureCoordinateB, EmissiveUvSet, EmissiveUvTransform, EmissiveUvScale))
        : float4(1.0f, 1.0f, 1.0f, 1.0f);
    
    //float3 debugColor = float3(1, 1, 1); // added for a test can be simply removed
    //return float4(debugColor, 1); // added for a test can be simply removed
    
    return PbrWithLightsAndEnvMap(input.Position3D, baseColor,
        ResolveMetalRoughness(input.TexureCoordinateA, input.TexureCoordinateB), emissiveTexelColor, N,
        SampleOcclusion(input.TexureCoordinateA, input.TexureCoordinateB),
        input.TexureCoordinateA, input.TexureCoordinateB, objectAlpha);
}

// PBR pixel shader for primitives with normal maps
float4 PsNormMap(VsNormMapOutput input) : SV_TARGET
{
    // Same material path as the other lit passes (T-20e): the base colour factor instead of a
    // fixed tint, the material's emissive map, and the alpha cut that MASK and BLEND need.
    float4 baseTexel = SampleBaseColorLinear(UvFor(input.TexureCoordinateA, input.TexureCoordinateB, BaseColorUvSet, BaseColorUvTransform, BaseColorUvScale));
    float4 baseColor = baseTexel * MaterialColor;
    float objectAlpha = MaterialColor.a * baseTexel.a;
    clip(baseColor.a - AlphaCutoff);
    float3 N = NormalBasisFromUv(input.Normal, input.Position3D.xyz, input.TexureCoordinateA, input.TexureCoordinateB);
    float4 emissiveTexelColor = HasEmissive > 0
        ? TextureEmissive.Sample(TextureSamplerEmissive, UvFor(input.TexureCoordinateA, input.TexureCoordinateB, EmissiveUvSet, EmissiveUvTransform, EmissiveUvScale))
        : float4(1.0f, 1.0f, 1.0f, 1.0f);

    return PbrWithLightsAndEnvMap(input.Position3D.xyz, baseColor,
        ResolveMetalRoughness(input.TexureCoordinateA, input.TexureCoordinateB), emissiveTexelColor, N,
        SampleOcclusion(input.TexureCoordinateA, input.TexureCoordinateB),
        input.TexureCoordinateA, input.TexureCoordinateB, objectAlpha);
}


// Basic color + texture pixel shader (no lighting)
//
// A-04: the unlit paths - KHR_materials_unlit, and the fallback for a material with no base-colour
// map - used to return the authored texel straight to the screen, which was right while the target
// held display values and is not now. The scene target is linear radiance, so the map is decoded
// here exactly as the lit paths decode it (SampleBaseColorLinear) and the display pass curves it
// once with everything else. Under Reinhard that round trip returns the authored number; under PBR
// Neutral the darkest unlit texels read darker, because that curve crushes shadows and always did
// (D-323: the 0.06 tile, 79 -> 60). Leaving the texel raw instead lifted the reference grid's label
// plates from 14 counts to 66 under Reinhard, which is how this was found.
float4 PsColorTexture(VsOutColTex input) : SV_TARGET
{
    float4 texel = SampleBaseColorLinear(UvFor(input.TexureCoordinateA, input.TexureCoordinateB, BaseColorUvSet, BaseColorUvTransform, BaseColorUvScale));
    float4 result = float4(texel.rgb * MaterialColor.rgb * input.Color.rgb,
        texel.a * MaterialColor.a * input.Color.a);
    clip(result.a - AlphaCutoff);
    return result;
}

// Basic texture pixel shader (no lighting)
float4 PsTexture(VsOutTex input) : SV_TARGET
{
    float4 texel = SampleBaseColorLinear(UvFor(input.TexureCoordinateA, input.TexureCoordinateB, BaseColorUvSet, BaseColorUvTransform, BaseColorUvScale));
    clip(texel.a - AlphaCutoff);
    return texel;
}

// Basic color pixel shader (no lighting)
float4 PsColor(VsOutCol input) : SV_TARGET
{
    // COLOR_0 only; the glTF base colour factor still applies.
    float4 result = input.Color * MaterialColor;
    clip(result.a - AlphaCutoff);
    return result;
}

//=============================================================================
// DEVELOPMENT DISPLAY PASSES (S-0e, EditorAreasPlan 10.2)
//
// DISPLAY OVERRIDES, not material routes: SelectTechnique never returns one, the
// editor's Environment > Display row picks one for the frame, and nothing about
// them journals, dirties a document or reaches a world file. Each is unlit by
// construction - no Exposure, no lights, no shadow sample, no alpha sample, no
// clip - so what is drawn is the vertex number itself, before any lighting or
// tone mapping touches it.
//
// They exist for one defect: FunctionBoneMatrixCalculation divides by the sum of
// the four weights, so a vertex whose weights sum to 0.4 draws exactly as if they
// summed to 1.0. The renderer hides that, and the first pose reveals it.
//
// No Inst twin on purpose: a debug display is one draw per mesh (RuntimeModel.
// CanBatch refuses while one is on), and the missing suffix is what makes that
// true even if a caller forgets.
//=============================================================================

struct VsInDebug
{
    float4 Position : POSITION0;
    float2 TexureCoordinateA : TEXCOORD0;
    float2 TexureCoordinateB : TEXCOORD1;
    float4 BlendIndices : BLENDINDICES0;
    float4 BlendWeights : BLENDWEIGHT0;
};

struct VsOutDebug
{
    float4 Position : SV_Position;
    float4 Facts : TEXCOORD0;       // x weight sum, y dominant bone (-1 none), z/w UV0
    float SecondUv : TEXCOORD1;     // 1 when TEXCOORD1 carries anything at all
};

VsOutDebug VsDebug(VsInDebug input)
{
    VsOutDebug output;

    float weightSum = input.BlendWeights.x + input.BlendWeights.y +
                      input.BlendWeights.z + input.BlendWeights.w;

    // A vertex with no influence is drawn where it stands rather than where the lit
    // pass's division by a zero sum would send it: that is how an unweighted vertex
    // stays visible, and black, instead of vanishing.
    float4 pos = input.Position;
    if (weightSum > 0.00001f)
        pos = mul(input.Position, FunctionBoneMatrixCalculation(input.BlendIndices, input.BlendWeights));

    pos = mul(pos, World);
    output.Position = mul(pos, mul(View, Projection));

    // The dominant bone is the largest of the four weights - the one the lit pass
    // leans on - and its index is what DevBoneIndex colours.
    float best = input.BlendWeights.x;
    float dominant = input.BlendIndices.x;
    if (input.BlendWeights.y > best) { best = input.BlendWeights.y; dominant = input.BlendIndices.y; }
    if (input.BlendWeights.z > best) { best = input.BlendWeights.z; dominant = input.BlendIndices.z; }
    if (input.BlendWeights.w > best) { best = input.BlendWeights.w; dominant = input.BlendIndices.w; }

    output.Facts = float4(weightSum, weightSum > 0.00001f ? dominant : -1.0f,
                          input.TexureCoordinateA.x, input.TexureCoordinateA.y);
    output.SecondUv = abs(input.TexureCoordinateB.x) + abs(input.TexureCoordinateB.y) > 0.00001f
        ? 1.0f : 0.0f;

    return output;
}

// 0 black, 0.5 cold, 1 neutral, then hot above it. One continuous ramp, so a sum of
// 0.9 does not read as healthy and 1.1 does not read as a different fault: the
// picture answers "how far from 1" before it answers "which side".
float3 FunctionDebugWeightRamp(float sum)
{
    float3 neutral = float3(0.62f, 0.62f, 0.62f);
    float3 cold = float3(0.05f, 0.22f, 0.85f);
    float3 hot = float3(0.95f, 0.16f, 0.03f);

    float k = saturate(sum);
    float3 below = lerp(float3(0.0f, 0.0f, 0.0f), cold, saturate(k * 2.0f));
    float3 ramp = lerp(below, neutral, saturate(k * 2.0f - 1.0f));

    return lerp(ramp, hot, saturate((sum - 1.0f) * 0.5f));
}

float4 PsDevWeightSum(VsOutDebug input) : SV_TARGET
{
    return float4(FunctionDebugWeightRamp(input.Facts.x), 1.0f);
}

// A deterministic hash, so one bone index is one colour in every frame and every
// run and two photographs can be compared.
float3 FunctionDebugBoneColour(float bone)
{
    if (bone < 0.0f) return float3(0.0f, 0.0f, 0.0f);

    return saturate(float3(frac(bone * 0.6180339f + 0.31f),
                           frac(bone * 0.4142136f + 0.17f),
                           frac(bone * 0.7320508f + 0.53f)));
}

float4 PsDevBoneIndex(VsOutDebug input) : SV_TARGET
{
    return float4(FunctionDebugBoneColour(input.Facts.y), 1.0f);
}

float4 PsDevUvSet(VsOutDebug input) : SV_TARGET
{
    // U red, V green: the 0..1 square the maps expect is the readable one, and a
    // coordinate that left it climbs to white or falls to black on that axis.
    float3 colour = float3(input.Facts.z, input.Facts.w, 0.0f);

    // Blue marks the vertices that carry a second set at all. A missing TEXCOORD1 is
    // zero-filled, so without this "no second set" and "a second set of zeros" look
    // the same.
    colour.b = input.SecondUv * 0.6f;

    return float4(colour, 1.0f);
}

//=============================================================================
// TECHNIQUES
//=============================================================================

// PBR Techniques
technique SkinnedColorBaseMetalRoughEmissiveNormalMap
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsSkinTexTanBiTanNormalMap();
        PixelShader = compile PS_SHADERMODEL PsBaseTanBiTanNormalMapMetalRoughEmissive();
    }
}

// this one uses material color and input color in the pixel shader 
technique SkinnedColorBaseNormEmissive
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsSkinBaseTexNormals();
        PixelShader = compile PS_SHADERMODEL PsBaseTanBiTanNormEmissive();
    }
}

// Primitive technique
technique NormalMap
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsNormMap();
        PixelShader = compile PS_SHADERMODEL PsNormMap();
    }
}

// Basic drawing techniques
technique ColorTextureLighting
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsColorTextureNorm();
        PixelShader = compile PS_SHADERMODEL PsColorTextureNorm();
    }
}

technique ColorTextureDraw
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsColorTexture();
        PixelShader = compile PS_SHADERMODEL PsColorTexture();
    }
}

technique TextureDraw
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsTexture();
        PixelShader = compile PS_SHADERMODEL PsTexture();
    }
}

technique VertexColorDraw
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsColor();
        PixelShader = compile PS_SHADERMODEL PsColor();
    }
}

// Shadow depth pass (GltfRenderer.RenderShadowMap). No Inst twins: the depth pass draws
// one copy at a time into an R32F target.
technique ShadowDepth
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsShadowDepth();
        PixelShader = compile PS_SHADERMODEL PsShadowDepth();
    }
}

technique ShadowDepthSkinned
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsShadowDepthSkinned();
        PixelShader = compile PS_SHADERMODEL PsShadowDepth();
    }
}

// S-0e's development display passes (plan 10.2). No Inst twin, on purpose.
technique DevWeightSum
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsDebug();
        PixelShader = compile PS_SHADERMODEL PsDevWeightSum();
    }
}

technique DevBoneIndex
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsDebug();
        PixelShader = compile PS_SHADERMODEL PsDevBoneIndex();
    }
}

technique DevUvSet
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsDebug();
        PixelShader = compile PS_SHADERMODEL PsDevUvSet();
    }
}

#if !OPENGL
// Instanced variants of the five unskinned passes (I-05). The "Inst" suffix is the
// contract the batcher looks for and the reason TechniqueCatalog keeps them out of the
// menus: an Inst pass reads an instance stream that only RuntimeModel.Draw binds, so
// handing one to a mesh by hand would draw nothing.
technique ColorTextureLightingInst
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsColorTextureNormInst();
        PixelShader = compile PS_SHADERMODEL PsColorTextureNorm();
    }
}

technique ColorTextureDrawInst
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsColorTextureInst();
        PixelShader = compile PS_SHADERMODEL PsColorTexture();
    }
}

technique TextureDrawInst
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsTextureInst();
        PixelShader = compile PS_SHADERMODEL PsTexture();
    }
}

technique VertexColorDrawInst
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsColorInst();
        PixelShader = compile PS_SHADERMODEL PsColor();
    }
}

technique NormalMapInst
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsNormMapInst();
        PixelShader = compile PS_SHADERMODEL PsNormMap();
    }
}

// The skinned twins share the pixel shaders of their plain passes, so a batch of one
// skinned mesh has to shade exactly as N plain draws did.
technique SkinnedColorBaseNormEmissiveInst
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsSkinBaseTexNormalsInst();
        PixelShader = compile PS_SHADERMODEL PsBaseTanBiTanNormEmissive();
    }
}

technique SkinnedColorBaseMetalRoughEmissiveNormalMapInst
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsSkinTexTanBiTanNormalMapInst();
        PixelShader = compile PS_SHADERMODEL PsBaseTanBiTanNormalMapMetalRoughEmissive();
    }
}
#endif

//=============================================================================
// SKY BACKGROUND (Pipeline A)
//
// A screen-space quad whose four corners carry the world-space view ray for that
// corner. The pixel shader turns that ray into the same equirectangular coordinates
// the IBL path uses, so the sky and the reflections agree by construction, and no
// cube map or sphere mesh has to be built. The editor draws it first with depth
// testing off and depth writes disabled (Notes/Decisions.txt D-31), so it is a
// background and can never occlude geometry.
//=============================================================================

struct SkyVsIn
{
    float4 Position : POSITION0;    // clip-space corner, already in -1..1
    float3 Direction : NORMAL0;     // world-space view ray for that corner
};

struct SkyVsOut
{
    float4 Position : SV_Position;
    float3 Direction : TEXCOORD0;
};

SkyVsOut VsSky(SkyVsIn input)
{
    SkyVsOut output;
    output.Position = input.Position;
    output.Direction = input.Direction;
    return output;
}

float4 PsSky(SkyVsOut input) : SV_TARGET
{
    float3 direction = normalize(input.Direction);
    float2 uv = Function3dCubeMapNormalTo2dSphericalUvCoordinates(direction);
    // LOD 0: the sky is a backdrop, not a blurred reflection, and an explicit level
    // also keeps the automatic derivative away from the u seam at +-pi.
    float3 colour = ENV_RADIANCE_LOD(uv, 0.0f);
    // The source image is sRGB and the IBL path decodes it with gammaToLinear before it becomes
    // irradiance, so the background has to be decoded the same way or the sky and the reflections
    // of that same sky disagree by a gamma curve. Before A-04 this pass returned the raw texel
    // because it was writing display values and deliberately skipped the tone map; now it writes
    // radiance into a linear target and the display pass curves it like the rest of the frame.
    return float4(gammaToLinear(colour), 1.0f);
}

technique Skybox
{
    pass
    {
        VertexShader = compile VS_SHADERMODEL VsSky();
        PixelShader = compile PS_SHADERMODEL PsSky();
    }
}
