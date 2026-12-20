using System;
using System.Numerics;
using System.Text.Json;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.ModelLab.Generators
{
    // ReferenceDemo.glb: a lit display shelf with one sphere per material family over a
    // plinth and a dark floor. Every surface comes from this code, so the file carries no
    // third-party model data and can ship with the repo.
    public static class ReferenceDemoGenerator
    {
        private const int Columns = 4;
        private const int Rows = 3;
        private const float SpacingX = 1.45f;
        private const float SpacingZ = 1.35f;
        private const float SphereRadius = 0.27f;
        private const float PlinthHeight = 0.08f;

        public static GlbModelBuilder Build()
        {
            var b = new GlbModelBuilder("ReferenceDemo", "MonoGame.Motils.Gltf.ModelLab ReferenceDemoGenerator");

            int floor = b.AddMaterial("Floor", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.14f, 0.15f, 0.17f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.55f;
            });

            int plinth = b.AddMaterial("Plinth", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.72f, 0.71f, 0.68f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.7f;
            });

            int gold = Metal(b, "Metal_Gold", 1.00f, 0.77f, 0.34f, 0.12f);
            int copper = Metal(b, "Metal_Copper", 0.95f, 0.64f, 0.54f, 0.22f);
            int steel = Metal(b, "Metal_Steel", 0.56f, 0.57f, 0.58f, 0.30f);
            int chrome = Metal(b, "Metal_Chrome", 0.90f, 0.91f, 0.92f, 0.06f);

            int glass = b.AddMaterial("Glass_Clear", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.92f, 0.97f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.03f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.5f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.35f,
                    attenuationColor = new[] { 0.85f, 0.95f, 1f },
                    attenuationDistance = 0.6f
                });
            });

            int frosted = b.AddMaterial("Glass_Frosted", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.86f, 0.93f, 0.95f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.35f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 0.75f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new { thicknessFactor = 0.2f });
            });

            int ceramic = b.AddMaterial("Ceramic_Matte", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.93f, 0.92f, 0.89f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.85f;
            });

            int clearcoat = b.AddMaterial("Paint_ClearcoatRed", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.58f, 0.04f, 0.05f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.15f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.45f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 1f,
                    clearcoatRoughnessFactor = 0.04f
                });
            });

            int velvet = b.AddMaterial("Fabric_VelvetBlue", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.05f, 0.10f, 0.32f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.9f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsSheen = b.UseExtension("KHR_materials_sheen", new
                {
                    sheenColorFactor = new[] { 0.35f, 0.55f, 0.95f },
                    sheenRoughnessFactor = 0.35f
                });
            });

            int pearl = b.AddMaterial("Iridescent_Pearl", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.85f, 0.85f, 0.88f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.15f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.4f,
                    iridescenceThicknessMinimum = 180f,
                    iridescenceThicknessMaximum = 560f
                });
            });

            int skin = b.AddMaterial("Skin_Warm", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.78f, 0.52f, 0.40f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.5f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsSpecular = b.UseExtension("KHR_materials_specular", new { specularFactor = 0.5f });
            });

            int ember = b.AddMaterial("Emissive_Ember", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.25f, 0.06f, 0.02f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.4f;
                m.EmissiveFactor = new[] { 1f, 0.42f, 0.08f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 4f });
            });

            int unlit = b.AddMaterial("Unlit_Mint", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.20f, 0.82f, 0.62f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 1f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsUnlit = b.UseExtension("KHR_materials_unlit", new { });
            });

            int[] materials =
            {
                gold, copper, steel, chrome,
                glass, frosted, ceramic, clearcoat,
                velvet, pearl, skin, ember
            };

            float width = (Columns - 1) * SpacingX + 1.0f;
            float depth = (Rows - 1) * SpacingZ + 1.0f;
            b.AddBox("Floor", new Vector3(0f, -0.05f, 0f), new Vector3(width, 0.1f, depth), floor);

            // Row 0 is nearest to the camera at positive Z and holds the pure metals. The
            // other rows step back with the dielectric, layered and special materials.
            for (int row = 0; row < Rows; row++)
            {
                for (int column = 0; column < Columns; column++)
                {
                    int material = materials[row * Columns + column];
                    float x = (column - (Columns - 1) * 0.5f) * SpacingX;
                    float z = ((Rows - 1) * 0.5f - row) * SpacingZ;

                    b.AddBox("Plinth_" + material, new Vector3(x, PlinthHeight * 0.5f, z),
                        new Vector3(0.66f, PlinthHeight, 0.66f), plinth);
                    b.AddSphere("Sphere_" + material,
                        new Vector3(x, PlinthHeight + SphereRadius, z), SphereRadius, material);
                }
            }

            return b;
        }

        private static int Metal(GlbModelBuilder b, string name, float r, float g, float bl, float roughness)
        {
            return b.AddMaterial(name, m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { r, g, bl, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = roughness;
            });
        }
    }
}
