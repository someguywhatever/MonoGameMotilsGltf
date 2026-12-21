using System;
using System.Numerics;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.ModelLab.Generators
{
    // CrystalCurtainTest.glb: a pleated glass curtain, faceted glass crystals and a crystal
    // cluster, with glowing lamps and six lights (one directional key and five colored point
    // lights). Built to reproduce the black and colored squares seen in ShowcaseDemo03:
    // glowing glass, iridescent glints, transmission and several lights that can be added or
    // removed. VulkanDebugging draws it in a grid.
    public static class CrystalCurtainTestGenerator
    {
        public static GlbModelBuilder Build()
        {
            var b = new GlbModelBuilder("CrystalCurtainTest", "MonoGame.Motils.Gltf.ModelLab CrystalCurtainTestGenerator");

            int curtain = b.AddMaterial("Curtain_GlassSilk", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.22f, 0.42f, 0.80f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.16f;
                m.DoubleSided = true;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 0.55f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.22f,
                    attenuationColor = new[] { 0.55f, 0.80f, 1.0f },
                    attenuationDistance = 1.4f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.55f,
                    iridescenceThicknessMinimum = 200f,
                    iridescenceThicknessMaximum = 560f
                });
                m.Extensions.KhrMaterialsSheen = b.UseExtension("KHR_materials_sheen", new
                {
                    sheenColorFactor = new[] { 0.55f, 0.80f, 1.0f },
                    sheenRoughnessFactor = 0.22f
                });
            });

            int crystalRose = CrystalGlass(b, "Crystal_RoseQuartz", new[] { 1.0f, 0.78f, 0.92f },
                new[] { 1.0f, 0.50f, 0.80f }, 0.55f, 0.80f);
            int crystalAqua = CrystalGlass(b, "Crystal_AquaPrism", new[] { 0.80f, 0.94f, 1.0f },
                new[] { 0.45f, 0.82f, 1.0f }, 0.75f, 0.85f);

            int lampCyan = Emissive(b, "Lamp_IceCyan", new[] { 0.70f, 0.88f, 1.0f }, 5f);
            int lampMagenta = Emissive(b, "Lamp_CrystalMagenta", new[] { 1.0f, 0.45f, 0.82f }, 5f);
            int lampWarm = Emissive(b, "Lamp_WarmBack", new[] { 1.0f, 0.72f, 0.38f }, 8f);

            // Pleated glass curtain. The mesh origin is the bottom centre.
            int curtainMesh = b.AddMesh("GlassCurtain", curtain,
                MeshShapes.Curtain(1.15f, 0.95f, 5, 0.13f, 0.50f, 0.62f, 1.0f, 36, 12));
            b.AddNode("GlassCurtain", curtainMesh, new Vector3(0f, -0.48f, 0.05f));

            // Two spinning faceted crystal prisms flanking the curtain.
            MeshData prism = MeshShapes.Crystal(0.14f, 0.36f, 0.12f, -0.12f, -0.32f, 6);
            int roseMesh = b.AddMesh("CrystalRose", crystalRose, prism);
            int aquaMesh = b.AddMesh("CrystalAqua", crystalAqua, prism);
            int roseNode = b.AddNode("CrystalRose", roseMesh, new Vector3(-0.70f, 0.10f, 0.12f));
            int aquaNode = b.AddNode("CrystalAqua", aquaMesh, new Vector3(0.70f, 0.10f, 0.12f));

            // Small crystal cluster in front of the curtain.
            int clusterMesh = b.AddMesh("CrystalCluster", crystalRose,
                MeshShapes.CrystalCluster(0.40f, 0.14f, 4, 31, 6));
            b.AddNode("CrystalCluster", clusterMesh, new Vector3(0f, -0.46f, 0.22f));

            // Glowing lamps around and behind the glass.
            b.AddSphere("Lamp_IceCyan", new Vector3(-0.86f, 0.42f, 0.10f), 0.05f, lampCyan, 20, 10);
            b.AddSphere("Lamp_CrystalMagenta", new Vector3(0.86f, 0.42f, 0.10f), 0.05f, lampMagenta, 20, 10);
            b.AddSphere("Lamp_WarmBack", new Vector3(0f, 0.05f, -0.10f), 0.06f, lampWarm, 20, 10);

            // Six lights: a directional key and five colored point lights. LightTest can
            // show only the first n of them or cycle them to add and remove lights.
            b.AddDirectionalLight("Light_SunKey", new Vector3(0.45f, 0.80f, 0.55f),
                new Vector3(1.0f, 0.95f, 0.88f), 1.0f);
            b.AddPointLight("Light_IceKey", new Vector3(0f, 0.75f, 0.65f),
                new Vector3(0.72f, 0.88f, 1.0f), 0.75f, 3.0f);
            b.AddPointLight("Light_CrystalCyan", new Vector3(-0.90f, 0.55f, 0.15f),
                new Vector3(0.20f, 0.75f, 1.0f), 0.75f, 2.5f);
            b.AddPointLight("Light_CrystalMagenta", new Vector3(0.90f, 0.50f, 0.15f),
                new Vector3(1.0f, 0.30f, 0.72f), 0.60f, 2.5f);
            b.AddPointLight("Light_WarmFront", new Vector3(0f, -0.35f, 0.60f),
                new Vector3(1.0f, 0.58f, 0.25f), 0.22f, 1.6f);
            b.AddPointLight("Light_VioletTop", new Vector3(0f, 0.95f, -0.35f),
                new Vector3(0.52f, 0.38f, 1.0f), 0.60f, 2.8f);

            b.AddAnimation("CrystalLoop",
                SpinY(roseNode, 1f, 4f),
                SpinY(aquaNode, -1f, 4f));

            return b;
        }

        private static int Emissive(GlbModelBuilder b, string name, float[] color, float strength)
        {
            return b.AddMaterial(name, m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { color[0] * 0.3f, color[1] * 0.3f, color[2] * 0.3f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.4f;
                m.EmissiveFactor = color;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = strength });
            });
        }

        private static int CrystalGlass(GlbModelBuilder b, string name, float[] baseColor, float[] attenuation,
            float dispersion, float iridescence)
        {
            return b.AddMaterial(name, m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { baseColor[0], baseColor[1], baseColor[2], 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.65f });
                m.Extensions.KhrMaterialsDispersion = b.UseExtension("KHR_materials_dispersion", new { dispersion });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.40f,
                    attenuationColor = attenuation,
                    attenuationDistance = 0.85f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = iridescence,
                    iridescenceIor = 1.7f,
                    iridescenceThicknessMinimum = 240f,
                    iridescenceThicknessMaximum = 600f
                });
            });
        }

        private static AnimationChannel SpinY(int node, float turns, float period)
        {
            int keys = 9;
            float[] times = new float[keys];
            float[] values = new float[keys * 4];
            for (int i = 0; i < keys; i++)
            {
                times[i] = period * i / (keys - 1);
                double angle = Math.PI * 2.0 * turns * i / (keys - 1);
                values[i * 4 + 0] = 0f;
                values[i * 4 + 1] = (float)Math.Sin(angle * 0.5);
                values[i * 4 + 2] = 0f;
                values[i * 4 + 3] = (float)Math.Cos(angle * 0.5);
            }

            return new AnimationChannel
            {
                Node = node,
                Path = "rotation",
                Times = times,
                Values = values,
                Components = 4,
                ValueType = JsonGLTFAccessorType.VEC4
            };
        }
    }
}
