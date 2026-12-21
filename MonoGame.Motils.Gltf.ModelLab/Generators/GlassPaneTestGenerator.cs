using System.Numerics;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.ModelLab.Generators
{
    // GlassPaneTest.glb: one glass pane in a dark metal frame, with a bright emissive lamp
    // and a point light behind the glass. Built to reproduce bloom artifacts at some view
    // angles: the lamp blooms through the transmissive pane and the point light makes sharp
    // specular glints on the glass at grazing angles.
    public static class GlassPaneTestGenerator
    {
        public const float PaneWidth = 1.30f;
        public const float PaneHeight = 0.90f;

        public static GlbModelBuilder Build()
        {
            var b = new GlbModelBuilder("GlassPaneTest", "MonoGame.Motils.Gltf.ModelLab GlassPaneTestGenerator");

            int glass = b.AddMaterial("Glass_Pane", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.90f, 0.96f, 1.0f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.04f;
                m.DoubleSided = true;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.5f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.06f,
                    attenuationColor = new[] { 0.92f, 0.97f, 1f },
                    attenuationDistance = 0.8f
                });
            });

            int frame = b.AddMaterial("Frame_DarkMetal", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.10f, 0.11f, 0.13f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.22f;
            });

            int lamp = b.AddMaterial("Lamp_Emissive", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 0.92f, 0.80f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.3f;
                m.EmissiveFactor = new[] { 1f, 0.86f, 0.62f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 12f });
            });

            // Glass pane at z = 0.02, facing +Z.
            int paneMesh = b.AddMesh("GlassPane", glass,
                MeshShapes.Quad(PaneWidth, PaneHeight, Vector2.Zero, Vector2.One));
            b.AddNode("GlassPane", paneMesh, new Vector3(0f, 0f, 0.02f));

            // Frame bars around the pane.
            float bar = 0.06f;
            float frameDepth = 0.10f;
            float halfW = PaneWidth * 0.5f;
            float halfH = PaneHeight * 0.5f;
            b.AddBox("Frame_Top", new Vector3(0f, halfH + bar * 0.5f, 0f),
                new Vector3(PaneWidth + bar * 2f, bar, frameDepth), frame);
            b.AddBox("Frame_Bottom", new Vector3(0f, -halfH - bar * 0.5f, 0f),
                new Vector3(PaneWidth + bar * 2f, bar, frameDepth), frame);
            b.AddBox("Frame_Left", new Vector3(-halfW - bar * 0.5f, 0f, 0f),
                new Vector3(bar, PaneHeight, frameDepth), frame);
            b.AddBox("Frame_Right", new Vector3(halfW + bar * 0.5f, 0f, 0f),
                new Vector3(bar, PaneHeight, frameDepth), frame);

            // Bright lamp behind the glass, plus a point light at the same place.
            b.AddSphere("Lamp", new Vector3(0f, 0f, -0.12f), 0.075f, lamp, 24, 12);
            b.AddPointLight("LampLight", new Vector3(0f, 0f, -0.06f),
                new Vector3(1f, 0.90f, 0.75f), 1.6f, 2.5f);

            return b;
        }
    }
}
