using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.ModelLab.Generators
{
    // Fills the backboard around the window with small proof tiles. Every tile carries a
    // tiny picture that changes or disappears in a viewer that does not support that glTF
    // feature, plus a green tick. All pictures and textures come from this code.
    public static class ProofWall
    {
        public const float TileWidth = 0.64f;
        public const float TileHeight = 0.44f;

        private static readonly string[] TestNames =
        {
            "NegativeScale", "MorphTarget", "VertexColors", "DoubleSided",
            "AlphaMask", "AlphaBlend", "Instancing", "SpinAnimation",
            "BaseColorTexture", "TextureTransform", "TextureWrap", "NormalMap",
            "MetalRough", "Occlusion", "EmissiveTexture", "Unlit",
            "Clearcoat", "Sheen", "Iridescence", "Transmission",
            "Volume", "Dispersion", "EmissiveStrength", "Specular"
        };

        private const int TestCount = 24;

        // Returns the nodes that need the shared spin animation (the animated proof tile).
        public static List<int> Build(GlbModelBuilder b, float boardZ)
        {
            float boardFront = boardZ + 0.05f;
            float plateZ = boardFront + 0.025f;
            float flatZ = boardFront + 0.085f;
            float solidZ = boardFront + 0.10f;
            float tickZ = boardFront + 0.105f;

            // --- embedded textures, all generated here ---
            int samplerRepeat = b.AddSampler(10497, 10497);
            int samplerClamp = b.AddSampler(33071, 33071);
            int imgChecker = b.AddImage("PW_Checker", PngWriter.CreateTestPattern(64));
            int imgMask = b.AddImage("PW_AlphaMask", PngWriter.CreateAlphaMaskPattern(64));
            int imgBlend = b.AddImage("PW_AlphaBlend", PngWriter.CreateAlphaBlendPattern(64));
            int imgNormal = b.AddImage("PW_Normal", PngWriter.CreateNormalMap(64));
            int imgMetalRough = b.AddImage("PW_MetalRough", PngWriter.CreateMetalRoughPattern(64));
            int imgOcclusion = b.AddImage("PW_Occlusion", PngWriter.CreateOcclusionPattern(64));
            int imgEmissive = b.AddImage("PW_Emissive", PngWriter.CreateEmissivePattern(64));

            int texChecker = b.AddTexture("PW_CheckerRepeat", imgChecker, samplerRepeat);
            int texClamp = b.AddTexture("PW_CheckerClamp", imgChecker, samplerClamp);
            int texMask = b.AddTexture("PW_AlphaMaskTex", imgMask, samplerRepeat);
            int texBlend = b.AddTexture("PW_AlphaBlendTex", imgBlend, samplerRepeat);
            int texNormal = b.AddTexture("PW_NormalTex", imgNormal, samplerRepeat);
            int texMetalRough = b.AddTexture("PW_MetalRoughTex", imgMetalRough, samplerRepeat);
            int texOcclusion = b.AddTexture("PW_OcclusionTex", imgOcclusion, samplerRepeat);
            int texEmissive = b.AddTexture("PW_EmissiveTex", imgEmissive, samplerRepeat);

            // --- tile plate, tick and proof materials ---
            int tileMat = b.AddMaterial("PW_TilePlate", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.035f, 0.040f, 0.052f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.20f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.38f;
            });
            int checkMat = b.AddMaterial("PW_CheckGreen", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.08f, 0.45f, 0.16f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.4f;
                m.EmissiveFactor = new[] { 0.35f, 1.0f, 0.50f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 2.4f });
            });
            int goldMat = b.AddMaterial("PW_Gold", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1.0f, 0.72f, 0.28f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.20f;
            });
            int morphMat = b.AddMaterial("PW_MorphGold", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1.0f, 0.72f, 0.28f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.20f;
                m.DoubleSided = true;
            });
            int spinMat = b.AddMaterial("PW_SpinTeal", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.20f, 0.85f, 0.85f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.8f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.15f;
            });
            int clearcoatMat = b.AddMaterial("PW_ClearcoatRed", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.58f, 0.04f, 0.05f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.10f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.45f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 1f,
                    clearcoatRoughnessFactor = 0.03f
                });
            });
            int sheenMat = b.AddMaterial("PW_SheenBlue", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.05f, 0.10f, 0.32f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.9f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsSheen = b.UseExtension("KHR_materials_sheen", new
                {
                    sheenColorFactor = new[] { 0.35f, 0.55f, 0.95f },
                    sheenRoughnessFactor = 0.30f
                });
            });
            int iridescenceMat = b.AddMaterial("PW_IridescentPearl", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.82f, 0.82f, 0.86f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.15f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.12f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.4f,
                    iridescenceThicknessMinimum = 180f,
                    iridescenceThicknessMaximum = 560f
                });
            });
            int transmissionMat = b.AddMaterial("PW_GlassThin", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.90f, 0.96f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.5f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
            });
            int volumeMat = b.AddMaterial("PW_GlassEmerald", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.85f, 0.95f, 0.92f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.5f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.18f,
                    attenuationColor = new[] { 0.06f, 0.85f, 0.40f },
                    attenuationDistance = 0.12f
                });
            });
            int dispersionMat = b.AddMaterial("PW_PrismDispersion", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.90f, 0.95f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.7f });
                m.Extensions.KhrMaterialsDispersion = b.UseExtension("KHR_materials_dispersion", new { dispersion = 0.8f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.15f,
                    attenuationColor = new[] { 0.80f, 0.90f, 1f },
                    attenuationDistance = 1.0f
                });
            });
            int emissiveStrengthMat = b.AddMaterial("PW_EmissiveStrength", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.20f, 0.05f, 0.02f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.4f;
                m.EmissiveFactor = new[] { 1f, 0.40f, 0.08f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 4f });
            });
            int specularMat = b.AddMaterial("PW_SpecularTint", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.03f, 0.25f, 0.08f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.22f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsSpecular = b.UseExtension("KHR_materials_specular", new
                {
                    specularFactor = 1f,
                    specularColorFactor = new[] { 1.0f, 0.15f, 0.10f }
                });
            });

            int baseTexMat = b.AddMaterial("PW_BaseColorTexture", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texChecker };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });
            b.UseExtension("KHR_texture_transform", new { });
            int transformMat = b.AddMaterial("PW_TextureTransform", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo
                {
                    Index = texChecker,
                    Extensions = new JsonGLTFTextureInfoExtensions
                    {
                        KhrTextureTransform = new JsonGLTFTextureTransform
                        {
                            Offset = new[] { 0.20f, 0.20f },
                            Rotation = 0.7853982f,
                            Scale = new[] { 0.6f, 0.6f }
                        }
                    }
                };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });
            int repeatMat = b.AddMaterial("PW_TextureRepeat", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texChecker };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });
            int clampMat = b.AddMaterial("PW_TextureClamp", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texClamp };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });
            int normalMat = b.AddMaterial("PW_NormalMapped", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.72f, 0.72f, 0.78f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.20f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.32f;
                m.NormalTexture = new JsonGLTFMaterialTextureInfo { Index = texNormal };
            });
            int metalRoughMat = b.AddMaterial("PW_MetalRoughMap", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.PbrMetallicRoughness.MetallicRoughnessTexture = new JsonGLTFMaterialTextureInfo { Index = texMetalRough };
            });
            int occlusionMat = b.AddMaterial("PW_OcclusionMap", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.85f;
                m.OcclusionTexture = new JsonGLTFMaterialTextureInfo { Index = texOcclusion };
            });
            int emissiveTexMat = b.AddMaterial("PW_EmissiveMap", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.02f, 0.02f, 0.02f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.6f;
                m.EmissiveFactor = new[] { 1f, 1f, 1f };
                m.EmissiveTexture = new JsonGLTFMaterialTextureInfo { Index = texEmissive };
            });
            int unlitMat = b.AddMaterial("PW_UnlitNeon", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.20f, 1.0f, 0.55f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.8f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });
            int vertexColorMat = b.AddMaterial("PW_VertexColor", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.8f;
            });
            int doubleSidedMat = b.AddMaterial("PW_DoubleSided", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texChecker };
                m.DoubleSided = true;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });
            int alphaMaskMat = b.AddMaterial("PW_AlphaMask", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texMask };
                m.AlphaMode = "MASK";
                m.AlphaCutoff = 0.5f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });
            int alphaBlendMat = b.AddMaterial("PW_AlphaBlend", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texBlend };
                m.AlphaMode = "BLEND";
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });

            // --- shared meshes ---
            int plateMesh = b.AddMesh("PW_TilePlate", tileMat, MeshShapes.Box(new Vector3(TileWidth, TileHeight, 0.05f)));
            int checkMesh = b.AddMesh("PW_CheckMark", checkMat, BuildCheckMark(0.30f));
            int instSphereMesh = b.AddMesh("PW_InstSpheres", goldMat, MeshShapes.Sphere(0.045f, 12, 6));
            int fMesh = b.AddMesh("PW_FMark", goldMat, BuildFMark(0.40f));

            MeshData square = MeshShapes.Quad(0.25f, 0.25f, Vector2.Zero, Vector2.One);
            MeshData squareTwice = MeshShapes.Quad(0.25f, 0.25f, Vector2.Zero, new Vector2(2f, 2f));
            MeshData narrowTwice = MeshShapes.Quad(0.13f, 0.25f, Vector2.Zero, new Vector2(2f, 2f));
            MeshData wideQuad = MeshShapes.Quad(0.24f, 0.24f, Vector2.Zero, Vector2.One);

            int baseTexMesh = b.AddMesh("PW_BaseColorQuad", baseTexMat, square);
            int transformMesh = b.AddMesh("PW_TransformQuad", transformMat, square);
            int repeatMesh = b.AddMesh("PW_RepeatQuad", repeatMat, narrowTwice);
            int clampMesh = b.AddMesh("PW_ClampQuad", clampMat, narrowTwice);
            int normalMesh = b.AddMesh("PW_NormalQuad", normalMat, square);
            int metalRoughMesh = b.AddMesh("PW_MetalRoughQuad", metalRoughMat, square);
            int occlusionMesh = b.AddMesh("PW_OcclusionQuad", occlusionMat, square);
            int emissiveTexMesh = b.AddMesh("PW_EmissiveTexQuad", emissiveTexMat, square);
            int unlitMesh = b.AddMesh("PW_UnlitQuad", unlitMat, wideQuad);
            int doubleSidedMesh = b.AddMesh("PW_DoubleSidedQuad", doubleSidedMat, square);
            int alphaMaskMesh = b.AddMesh("PW_AlphaMaskQuad", alphaMaskMat, squareTwice);
            int alphaBlendMesh = b.AddMesh("PW_AlphaBlendQuad", alphaBlendMat, squareTwice);

            // Vertex colours: red, yellow, green, cyan in the four corners.
            MeshData colorQuad = MeshShapes.Quad(0.25f, 0.25f, Vector2.Zero, Vector2.One);
            var cornerColors = new List<Vector4>
            {
                new Vector4(1f, 0.15f, 0.10f, 1f),
                new Vector4(1f, 0.90f, 0.10f, 1f),
                new Vector4(0.10f, 0.90f, 0.25f, 1f),
                new Vector4(0.10f, 0.50f, 1f, 1f)
            };
            int vertexColorMesh = b.AddMesh("PW_VertexColorQuad", vertexColorMat, colorQuad, vertexColors: cornerColors);

            // Morph target: the base is a square; weight 1 turns its four corners into a
            // diamond. A viewer that ignores morph targets shows the square.
            MeshData morphBase = MeshShapes.Quad(0.18f, 0.18f, Vector2.Zero, Vector2.One);
            Vector3[] morphTarget =
            {
                new Vector3(-0.06f, 0.09f, 0f),
                new Vector3(-0.09f, -0.06f, 0f),
                new Vector3(0.06f, -0.09f, 0f),
                new Vector3(0.09f, 0.06f, 0f)
            };
            int morphMesh = b.AddMesh("PW_MorphDiamond", morphMat, morphBase,
                new List<Vector3[]> { morphTarget }, new[] { 1f });

            // 3D proof shapes.
            MeshData smallSphere = MeshShapes.Sphere(0.10f, 20, 10);
            int clearcoatMesh = b.AddMesh("PW_ClearcoatSphere", clearcoatMat, smallSphere);
            int sheenMesh = b.AddMesh("PW_SheenSphere", sheenMat, smallSphere);
            int iridescenceMesh = b.AddMesh("PW_IridescenceSphere", iridescenceMat, smallSphere);
            int transmissionMesh = b.AddMesh("PW_TransmissionSphere", transmissionMat, smallSphere);
            int specularMesh = b.AddMesh("PW_SpecularSphere", specularMat, smallSphere);
            int volumeMesh = b.AddMesh("PW_VolumeBlock", volumeMat, MeshShapes.Box(new Vector3(0.19f, 0.19f, 0.13f)));
            int dispersionMesh = b.AddMesh("PW_DispersionPrism", dispersionMat,
                MeshShapes.Crystal(0.07f, 0.15f, 0.05f, -0.05f, -0.15f, 6));
            int emissiveStrengthMesh = b.AddMesh("PW_EmissiveStrengthCube", emissiveStrengthMat,
                MeshShapes.Box(new Vector3(0.18f, 0.18f, 0.10f)));
            int spinMesh = b.AddMesh("PW_SpinCrystal", spinMat,
                MeshShapes.Crystal(0.07f, 0.14f, 0.04f, -0.04f, -0.14f, 4));

            // --- tile grid: top band and both wings beside the window ---
            List<(float X, float Y)> tiles = BuildTiles();
            var spinNodes = new List<int>();

            for (int k = 0; k < tiles.Count; k++)
            {
                float x = tiles[k].X;
                float y = tiles[k].Y;
                int test = (k * 5) % TestCount;
                string name = $"PW_{k:00}_{TestNames[test]}";
                float px = x - 0.10f;

                b.AddNode(name + "_Plate", plateMesh, new Vector3(x, y, plateZ));

                switch (test)
                {
                    case 0: // Negative scale
                        b.AddNode(name + "_F", fMesh, new Vector3(px, y, solidZ),
                            scale: new Vector3(-1f, 1f, 1f));
                        break;
                    case 1: // Morph target, default weight 1
                        b.AddNode(name + "_Morph", morphMesh, new Vector3(px, y, flatZ),
                            weights: new[] { 1f });
                        break;
                    case 2: // Vertex colours
                        b.AddNode(name + "_Quad", vertexColorMesh, new Vector3(px, y, flatZ));
                        break;
                    case 3: // Double-sided quad turned away from the camera
                        b.AddNode(name + "_Quad", doubleSidedMesh, new Vector3(px, y, flatZ),
                            rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI));
                        break;
                    case 4: // Alpha mask cutout
                        b.AddNode(name + "_Quad", alphaMaskMesh, new Vector3(px, y, flatZ));
                        break;
                    case 5: // Alpha blend
                        b.AddNode(name + "_Quad", alphaBlendMesh, new Vector3(px, y, flatZ));
                        break;
                    case 6: // GPU instancing: four balls in a 2x2 grid
                        b.AddInstancedNode(name + "_Instances", instSphereMesh, new Vector3(px, y, solidZ),
                            new List<Vector3>
                            {
                                new Vector3(-0.060f, -0.060f, 0f),
                                new Vector3(0.060f, -0.060f, 0f),
                                new Vector3(-0.060f, 0.060f, 0f),
                                new Vector3(0.060f, 0.060f, 0f)
                            });
                        break;
                    case 7: // Animated node rotation
                        spinNodes.Add(b.AddNode(name + "_Spin", spinMesh, new Vector3(px, y, solidZ)));
                        break;
                    case 8: // Base colour texture
                        b.AddNode(name + "_Quad", baseTexMesh, new Vector3(px, y, flatZ));
                        break;
                    case 9: // Texture transform
                        b.AddNode(name + "_Quad", transformMesh, new Vector3(px, y, flatZ));
                        break;
                    case 10: // Repeat sampler beside clamp sampler, both with UV 0..2
                        b.AddNode(name + "_Repeat", repeatMesh, new Vector3(px - 0.075f, y, flatZ));
                        b.AddNode(name + "_Clamp", clampMesh, new Vector3(px + 0.075f, y, flatZ));
                        break;
                    case 11: // Normal map
                        b.AddNode(name + "_Quad", normalMesh, new Vector3(px, y, flatZ));
                        break;
                    case 12: // Metallic/roughness map
                        b.AddNode(name + "_Quad", metalRoughMesh, new Vector3(px, y, flatZ));
                        break;
                    case 13: // Occlusion map
                        b.AddNode(name + "_Quad", occlusionMesh, new Vector3(px, y, flatZ));
                        break;
                    case 14: // Emissive map
                        b.AddNode(name + "_Quad", emissiveTexMesh, new Vector3(px, y, flatZ));
                        break;
                    case 15: // Unlit material
                        b.AddNode(name + "_Quad", unlitMesh, new Vector3(px, y, flatZ));
                        break;
                    case 16: // Clearcoat
                        b.AddNode(name + "_Sphere", clearcoatMesh, new Vector3(px, y, solidZ));
                        break;
                    case 17: // Sheen
                        b.AddNode(name + "_Sphere", sheenMesh, new Vector3(px, y, solidZ));
                        break;
                    case 18: // Iridescence
                        b.AddNode(name + "_Sphere", iridescenceMesh, new Vector3(px, y, solidZ));
                        break;
                    case 19: // Transmission
                        b.AddNode(name + "_Sphere", transmissionMesh, new Vector3(px, y, solidZ));
                        break;
                    case 20: // Volume absorption
                        b.AddNode(name + "_Block", volumeMesh, new Vector3(px, y, solidZ));
                        break;
                    case 21: // Dispersion
                        b.AddNode(name + "_Prism", dispersionMesh, new Vector3(px, y, solidZ));
                        break;
                    case 22: // Emissive strength
                        b.AddNode(name + "_Cube", emissiveStrengthMesh, new Vector3(px, y, solidZ));
                        break;
                    default: // Specular tint
                        b.AddNode(name + "_Sphere", specularMesh, new Vector3(px, y, solidZ));
                        break;
                }

                b.AddNode(name + "_Tick", checkMesh, new Vector3(x + 0.20f, y, tickZ));
            }

            return spinNodes;
        }

        private static List<(float X, float Y)> BuildTiles()
        {
            var tiles = new List<(float X, float Y)>();

            // Top band across the full board: 14 columns, 3 rows.
            float[] topRows = { 2.86f, 3.34f, 3.82f };
            foreach (float rowY in topRows)
                for (int col = 0; col < 14; col++)
                    tiles.Add((-4.55f + col * 0.70f, rowY));

            // Central block between the two side windows: 8 columns, 4 rows.
            float[] blockRows = { 0.62f, 1.10f, 1.58f, 2.06f };
            foreach (float rowY in blockRows)
                for (int col = 3; col <= 10; col++)
                    tiles.Add((-4.55f + col * 0.70f, rowY));

            return tiles;
        }

        private static MeshData BuildCheckMark(float scale)
        {
            return MeshShapes.Merge(
                MeshShapes.Bar(new Vector2(-0.22f, 0.02f) * scale, new Vector2(-0.05f, -0.16f) * scale,
                    0.13f * scale, 0.06f, 0f),
                MeshShapes.Bar(new Vector2(-0.05f, -0.16f) * scale, new Vector2(0.28f, 0.26f) * scale,
                    0.13f * scale, 0.06f, 0f));
        }

        private static MeshData BuildFMark(float scale)
        {
            return MeshShapes.Merge(
                MeshShapes.Bar(new Vector2(-0.20f, -0.30f) * scale, new Vector2(-0.20f, 0.30f) * scale,
                    0.105f * scale, 0.07f, 0f),
                MeshShapes.Bar(new Vector2(-0.20f, 0.28f) * scale, new Vector2(0.18f, 0.28f) * scale,
                    0.105f * scale, 0.07f, 0f),
                MeshShapes.Bar(new Vector2(-0.20f, 0.02f) * scale, new Vector2(0.06f, 0.02f) * scale,
                    0.105f * scale, 0.07f, 0f));
        }
    }
}
