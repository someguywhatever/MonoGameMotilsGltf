using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.ModelLab.Generators
{
    // ShowcaseDemo.glb: a stage built to show the runtime in one file. It has a glowing tan
    // semi-transparent metal backboard rimmed with iridescence and filled with small proof
    // tiles between two framed glass windows, two spinning crystals, clear and frosted glass
    // spheres, a row of PBR material spheres, a blob with three animated morph targets, and
    // the words GLTF FOR MONOGAME in large orange glass text. Every surface comes from this
    // code, so the file carries no third-party model data.
    public static class ShowcaseDemoGenerator
    {
        private const string Label = "GLTF FOR MONOGAME";
        private const float LabelScale = 0.140f;
        private const float LabelBaseY = 4.62f;
        private const float LabelZ = 0.85f;
        private const float LabelDepth = 0.42f;
        private const float LabelStroke = 0.90f;

        private const float BoardWidth = 10.4f;
        private const float BoardHeight = 4.2f;
        private const float BoardCenterY = 2.2f;
        private const float BoardZ = -3.55f;

        private const float BlobRadius = 0.42f;
        private static readonly Vector3 BlobCenter = new Vector3(0f, 0.97f, -1.0f);

        public static GlbModelBuilder Build()
        {
            var b = new GlbModelBuilder("ShowcaseDemo", "MonoGame.Motils.Gltf.ModelLab ShowcaseDemoGenerator");

            // --- stage floor and brass inlay ---
            int floor = b.AddMaterial("Stage_Slate", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.10f, 0.11f, 0.13f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.15f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.32f;
            });
            int brass = b.AddMaterial("Stage_Brass", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.83f, 0.66f, 0.36f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.25f;
            });
            int plinth = b.AddMaterial("Plinth_Stone", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.70f, 0.69f, 0.66f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.65f;
            });
            int pedestal = b.AddMaterial("Pedestal_Dark", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.07f, 0.075f, 0.085f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.5f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.3f;
            });

            b.AddBox("Floor", new Vector3(0f, -0.05f, -0.35f), new Vector3(11.6f, 0.1f, 7.4f), floor);
            b.AddBox("Inlay_Front", new Vector3(0f, 0f, 3.0f), new Vector3(9.66f, 0.012f, 0.06f), brass);
            b.AddBox("Inlay_Back", new Vector3(0f, 0f, -3.3f), new Vector3(9.66f, 0.012f, 0.06f), brass);
            b.AddBox("Inlay_Left", new Vector3(-4.8f, 0f, -0.15f), new Vector3(0.06f, 0.012f, 6.3f), brass);
            b.AddBox("Inlay_Right", new Vector3(4.8f, 0f, -0.15f), new Vector3(0.06f, 0.012f, 6.3f), brass);

            // --- amber semi-transparent metal backboard with an iridescent rim ---
            int backdrop = b.AddMaterial("Backdrop_AmberMetal", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1.0f, 0.80f, 0.48f, 0.40f };
                m.PbrMetallicRoughness.MetallicFactor = 0.92f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.14f;
                m.AlphaMode = "BLEND";
                m.EmissiveFactor = new[] { 0.70f, 0.44f, 0.18f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 0.82f });
            });
            int rim = b.AddMaterial("Backboard_RimIridescent", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.80f, 0.82f, 0.88f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.04f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.7f,
                    iridescenceThicknessMinimum = 280f,
                    iridescenceThicknessMaximum = 680f
                });
            });
            b.AddBox("Backdrop", new Vector3(0f, BoardCenterY, BoardZ), new Vector3(BoardWidth, BoardHeight, 0.10f), backdrop);

            // The rim is a rounded molding: its smooth arc sweeps the view angle across the
            // iridescent film, so the colours shift from edge to centre all around the board.
            float rimX = BoardWidth * 0.5f;
            float rimBottom = BoardCenterY - BoardHeight * 0.5f;
            float rimTop = BoardCenterY + BoardHeight * 0.5f;
            float rimZ = BoardZ + 0.05f;
            float rimRadius = 0.24f;
            int rimLongMesh = b.AddMesh("BackdropRim_Long", rim, MeshShapes.RoundedBar(BoardWidth + 0.50f, rimRadius, 12));
            int rimSideMesh = b.AddMesh("BackdropRim_Side", rim, MeshShapes.RoundedBar(BoardHeight, rimRadius, 12));
            Quaternion rimSideTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * 0.5f);
            b.AddNode("BackdropRim_Top", rimLongMesh, new Vector3(0f, rimTop, rimZ));
            b.AddNode("BackdropRim_Bottom", rimLongMesh, new Vector3(0f, rimBottom, rimZ));
            b.AddNode("BackdropRim_Left", rimSideMesh, new Vector3(-rimX, BoardCenterY, rimZ), rotation: rimSideTurn);
            b.AddNode("BackdropRim_Right", rimSideMesh, new Vector3(rimX, BoardCenterY, rimZ), rotation: rimSideTurn);

            // --- two framed glass windows, clear panes on the left and frosted on the right ---
            int frame = b.AddMaterial("Frame_Graphite", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.05f, 0.06f, 0.07f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.8f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.35f;
            });
            int windowClear = b.AddMaterial("Glass_WindowClear", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.82f, 0.95f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.5f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.08f,
                    attenuationColor = new[] { 0.55f, 0.85f, 1f },
                    attenuationDistance = 1.2f
                });
            });
            int windowFrosted = b.AddMaterial("Glass_WindowFrosted", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.80f, 0.96f, 0.88f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.42f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 0.72f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.08f,
                    attenuationColor = new[] { 0.60f, 0.95f, 0.82f },
                    attenuationDistance = 1.0f
                });
            });

            int windowGlow = b.AddMaterial("Window_AmberGlow", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.28f, 0.10f, 0.02f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.4f;
                m.EmissiveFactor = new[] { 1f, 0.42f, 0.10f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 2.2f });
            });

            float windowZ = -2.9f;
            BuildWindow(b, "Left", -3.86f, 2.14f, 1.86f, 1.40f, windowZ, frame, windowClear, windowGlow);
            BuildWindow(b, "Right", 3.86f, 2.14f, 1.86f, 1.40f, windowZ, frame, windowFrosted, windowGlow);

            // --- spinning crystals in front of the two side windows ---
            int crystalPrism = b.AddMaterial("Crystal_Prism", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.85f, 0.93f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.7f });
                m.Extensions.KhrMaterialsDispersion = b.UseExtension("KHR_materials_dispersion", new { dispersion = 0.35f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.45f,
                    attenuationColor = new[] { 0.55f, 0.75f, 1f },
                    attenuationDistance = 0.9f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 0.5f,
                    iridescenceIor = 1.3f,
                    iridescenceThicknessMinimum = 200f,
                    iridescenceThicknessMaximum = 500f
                });
            });
            int crystalAurora = b.AddMaterial("Crystal_Aurora", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.95f, 0.86f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.55f });
                m.Extensions.KhrMaterialsDispersion = b.UseExtension("KHR_materials_dispersion", new { dispersion = 0.1f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.45f,
                    attenuationColor = new[] { 1f, 0.7f, 0.95f },
                    attenuationDistance = 1.0f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.8f,
                    iridescenceThicknessMinimum = 250f,
                    iridescenceThicknessMaximum = 600f
                });
            });

            MeshData crystalShape = MeshShapes.Crystal(0.24f, 0.50f, 0.14f, -0.20f, -0.45f, 6);
            int crystalLeftMesh = b.AddMesh("CrystalPrism", crystalPrism, crystalShape);
            int crystalRightMesh = b.AddMesh("CrystalAurora", crystalAurora, crystalShape);

            b.AddBox("Plinth_CrystalLeft", new Vector3(-3.86f, 0.175f, -2.35f), new Vector3(0.62f, 0.35f, 0.62f), pedestal);
            b.AddBox("Plinth_CrystalRight", new Vector3(3.86f, 0.175f, -2.35f), new Vector3(0.62f, 0.35f, 0.62f), pedestal);
            int crystalLeft = b.AddNode("CrystalPrism", crystalLeftMesh, new Vector3(-3.86f, 0.80f, -2.35f));
            int crystalRight = b.AddNode("CrystalAurora", crystalRightMesh, new Vector3(3.86f, 0.80f, -2.35f));

            // --- glass spheres on the middle row ---
            int glassClear = b.AddMaterial("GlassSphere_Clear", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.94f, 0.98f, 1f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.5f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.55f,
                    attenuationColor = new[] { 0.70f, 0.92f, 1f },
                    attenuationDistance = 1.2f
                });
            });
            int glassFrosted = b.AddMaterial("GlassSphere_Frosted", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.88f, 0.93f, 0.90f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.32f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 0.8f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.5f,
                    attenuationColor = new[] { 0.78f, 0.95f, 0.85f },
                    attenuationDistance = 1.0f
                });
            });

            b.AddBox("Plinth_GlassClear", new Vector3(-2.7f, 0.06f, -1.0f), new Vector3(0.64f, 0.12f, 0.64f), plinth);
            b.AddBox("Plinth_GlassFrosted", new Vector3(2.7f, 0.06f, -1.0f), new Vector3(0.64f, 0.12f, 0.64f), plinth);
            b.AddSphere("GlassSphere_Clear", new Vector3(-2.7f, 0.44f, -1.0f), 0.32f, glassClear, 40, 20);
            b.AddSphere("GlassSphere_Frosted", new Vector3(2.7f, 0.44f, -1.0f), 0.32f, glassFrosted, 40, 20);

            // --- morph target blob on its pedestal ---
            int morphMaterial = b.AddMaterial("Morph_Amber", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.95f, 0.52f, 0.10f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.4f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.16f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 1f,
                    clearcoatRoughnessFactor = 0.04f
                });
            });

            b.AddBox("MorphPedestal", new Vector3(0f, 0.275f, -1.0f), new Vector3(1.05f, 0.55f, 1.05f), pedestal);

            MeshData blob = MeshShapes.Sphere(BlobRadius, 40, 20);
            Vector3[] pulse = new Vector3[blob.Positions.Count];
            Vector3[] twist = new Vector3[blob.Positions.Count];
            Vector3[] ripple = new Vector3[blob.Positions.Count];

            for (int i = 0; i < blob.Positions.Count; i++)
            {
                Vector3 p = blob.Positions[i];
                Vector3 n = blob.Normals[i];

                // Target 0: the whole surface swells along its normal.
                pulse[i] = n * 0.10f;

                // Target 1: the top and bottom turn in opposite directions around Y.
                float angle = 1.1f * (p.Y / BlobRadius);
                float cos = MathF.Cos(angle);
                float sin = MathF.Sin(angle);
                float rx = p.X * cos + p.Z * sin;
                float rz = -p.X * sin + p.Z * cos;
                twist[i] = new Vector3(rx - p.X, 0f, rz - p.Z);

                // Target 2: four lobes around the sides with bands from pole to pole.
                float phi = MathF.Atan2(p.Z, p.X);
                float height = p.Y / BlobRadius;
                ripple[i] = n * (0.11f * MathF.Sin(4f * phi) * MathF.Cos(3.5f * height));
            }

            int blobMesh = b.AddMesh("MorphBlob", morphMaterial, blob,
                new List<Vector3[]> { pulse, twist, ripple }, new[] { 0f, 0f, 0f });
            int blobNode = b.AddNode("MorphBlob", blobMesh, BlobCenter, new[] { 0f, 0f, 0f });

            // --- PBR material spheres on the front row ---
            int gold = Metal(b, "Metal_Gold", 1.00f, 0.77f, 0.34f, 0.12f);
            int chrome = Metal(b, "Metal_Chrome", 0.90f, 0.91f, 0.92f, 0.06f);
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
            int ember = b.AddMaterial("Emissive_Ember", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.25f, 0.06f, 0.02f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.4f;
                m.EmissiveFactor = new[] { 1f, 0.42f, 0.08f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 3f });
            });

            (string Name, int Material)[] frontRow =
            {
                ("Sphere_Gold", gold),
                ("Sphere_Chrome", chrome),
                ("Sphere_ClearcoatRed", clearcoat),
                ("Sphere_VelvetBlue", velvet),
                ("Sphere_Pearl", pearl),
                ("Sphere_Ember", ember)
            };

            for (int i = 0; i < frontRow.Length; i++)
            {
                float x = -3.0f + i * 1.2f;
                b.AddBox("Plinth_" + frontRow[i].Name, new Vector3(x, 0.05f, 0.15f), new Vector3(0.64f, 0.10f, 0.64f), plinth);
                b.AddSphere(frontRow[i].Name, new Vector3(x, 0.38f, 0.15f), 0.28f, frontRow[i].Material);
            }

            // --- glass text label ---
            int labelGlass = b.AddMaterial("Label_OrangeGlassText", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1.0f, 0.50f, 0.18f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.EmissiveFactor = new[] { 0.95f, 0.32f, 0.07f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.5f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.45f,
                    attenuationColor = new[] { 1.0f, 0.32f, 0.07f },
                    attenuationDistance = 1.05f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.65f,
                    iridescenceThicknessMinimum = 240f,
                    iridescenceThicknessMaximum = 620f
                });
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 0.40f });
            });

            int labelMesh = b.AddMesh("Label_GLTFFormonogame", labelGlass,
                BuildText(Label, 0f, LabelBaseY, LabelScale, LabelZ, LabelDepth, LabelStroke));
            b.AddFixedNode("Label_GLTFFormonogame", labelMesh);

            // --- proof wall: small tiles around the window, each with its own test ---
            List<int> proofSpinners = ProofWall.Build(b, BoardZ);

            // --- animations ---
            float[] morphTimes = { 0f, 1f, 2f, 3f, 4f, 6f };
            float[][] morphKeys =
            {
                new[] { 0f, 0f, 0f },
                new[] { 1f, 0f, 0f },
                new[] { 0.25f, 1f, 0f },
                new[] { 0f, 0.3f, 1f },
                new[] { 0.5f, 0f, 0.4f },
                new[] { 0f, 0f, 0f }
            };
            var morphValues = new List<float>();
            foreach (float[] key in morphKeys) morphValues.AddRange(key);

            b.AddAnimation("MorphLoop", new AnimationChannel
            {
                Node = blobNode,
                Path = "weights",
                Times = morphTimes,
                Values = morphValues.ToArray(),
                Components = 3,
                ValueType = JsonGLTFAccessorType.SCALAR
            });

            float[] spinTimes = { 0f, 2f, 4f, 6f, 8f };
            float[] spinValues = new float[spinTimes.Length * 4];
            for (int i = 0; i < spinTimes.Length; i++)
            {
                double angle = i * Math.PI * 0.5;
                spinValues[i * 4 + 0] = 0f;
                spinValues[i * 4 + 1] = (float)Math.Sin(angle * 0.5);
                spinValues[i * 4 + 2] = 0f;
                spinValues[i * 4 + 3] = (float)Math.Cos(angle * 0.5);
            }

            var spinChannels = new List<AnimationChannel>
            {
                new AnimationChannel
                {
                    Node = crystalLeft,
                    Path = "rotation",
                    Times = spinTimes,
                    Values = spinValues,
                    Components = 4,
                    ValueType = JsonGLTFAccessorType.VEC4
                },
                new AnimationChannel
                {
                    Node = crystalRight,
                    Path = "rotation",
                    Times = spinTimes,
                    Values = spinValues,
                    Components = 4,
                    ValueType = JsonGLTFAccessorType.VEC4
                }
            };
            foreach (int node in proofSpinners)
            {
                spinChannels.Add(new AnimationChannel
                {
                    Node = node,
                    Path = "rotation",
                    Times = spinTimes,
                    Values = spinValues,
                    Components = 4,
                    ValueType = JsonGLTFAccessorType.VEC4
                });
            }
            b.AddAnimation("CrystalSpin", spinChannels.ToArray());

            return b;
        }

        // Builds one framed window with four glass panes and an amber light strip under the sill.
        private static void BuildWindow(GlbModelBuilder b, string side, float cx, float width, float height,
            float cy, float z, int frameMat, int glassMat, int glowMat)
        {
            float x0 = cx - width * 0.5f;
            float x1 = cx + width * 0.5f;
            float y0 = cy - height * 0.5f;
            float y1 = cy + height * 0.5f;

            b.AddBox("Window" + side + "_Sill", new Vector3(cx, y0, z), new Vector3(width + 0.04f, 0.14f, 0.34f), frameMat);
            b.AddBox("Window" + side + "_Top", new Vector3(cx, y1, z), new Vector3(width, 0.10f, 0.16f), frameMat);
            b.AddBox("Window" + side + "_PostLeft", new Vector3(x0 + 0.055f, cy, z), new Vector3(0.11f, height, 0.16f), frameMat);
            b.AddBox("Window" + side + "_PostRight", new Vector3(x1 - 0.055f, cy, z), new Vector3(0.11f, height, 0.16f), frameMat);
            b.AddBox("Window" + side + "_Mullion", new Vector3(cx, cy, z), new Vector3(0.055f, height - 0.14f, 0.12f), frameMat);
            b.AddBox("Window" + side + "_Transom", new Vector3(cx, cy, z), new Vector3(width - 0.22f, 0.05f, 0.12f), frameMat);

            float innerW = width - 0.24f;
            float innerH = height - 0.16f;
            float paneW = (innerW - 0.035f) * 0.5f;
            float paneH = (innerH - 0.035f) * 0.5f;
            float offX = paneW * 0.5f + 0.00875f;
            float offY = paneH * 0.5f + 0.00875f;
            float paneDepth = 0.03f;
            b.AddBox("Window" + side + "_PaneLowerLeft", new Vector3(cx - offX, cy - offY, z), new Vector3(paneW, paneH, paneDepth), glassMat);
            b.AddBox("Window" + side + "_PaneLowerRight", new Vector3(cx + offX, cy - offY, z), new Vector3(paneW, paneH, paneDepth), glassMat);
            b.AddBox("Window" + side + "_PaneUpperLeft", new Vector3(cx - offX, cy + offY, z), new Vector3(paneW, paneH, paneDepth), glassMat);
            b.AddBox("Window" + side + "_PaneUpperRight", new Vector3(cx + offX, cy + offY, z), new Vector3(paneW, paneH, paneDepth), glassMat);

            // Thin amber strip under the sill that ties the windows to the sign.
            b.AddBox("Window" + side + "_Glow", new Vector3(cx, y0 - 0.085f, z + 0.17f), new Vector3(width + 0.02f, 0.045f, 0.06f), glowMat);
        }

        // Builds text as one mesh of extruded bars around centerX. Coordinates come from a
        // 4x6 grid per letter with flat block strokes.
        private static MeshData BuildText(string text, float centerX, float baseY, float scale,
            float z, float depth, float stroke)
        {
            float gap = 1.2f;
            float pen = 0f;
            foreach (char c in text) pen += Advance(c);
            float startX = centerX - (pen - gap) * scale * 0.5f;

            var parts = new List<MeshData>();
            pen = 0f;
            foreach (char c in text)
            {
                foreach (var s in Strokes(c))
                {
                    var a = new Vector2(startX + (pen + s.X0) * scale, baseY + s.Y0 * scale);
                    var e = new Vector2(startX + (pen + s.X1) * scale, baseY + s.Y1 * scale);
                    parts.Add(MeshShapes.Bar(a, e, stroke * scale, depth, z));
                }
                pen += Advance(c);
            }

            return MeshShapes.Merge(parts.ToArray());
        }

        private static float Advance(char c) => c == ' ' ? 2.6f : 5.2f;

        private static (float X0, float Y0, float X1, float Y1)[] Strokes(char c)
        {
            switch (c)
            {
                case 'G':
                    return new[]
                    {
                        (0f, 6f, 4f, 6f), (0f, 6f, 0f, 0f), (0f, 0f, 4f, 0f), (4f, 0f, 4f, 2.6f), (4f, 2.6f, 2f, 2.6f)
                    };
                case 'L':
                    return new[] { (0f, 6f, 0f, 0f), (0f, 0f, 4f, 0f) };
                case 'T':
                    return new[] { (0f, 6f, 4f, 6f), (2f, 6f, 2f, 0f) };
                case 'F':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 4f, 6f), (0f, 3f, 3f, 3f) };
                case 'O':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 4f, 6f), (4f, 6f, 4f, 0f), (4f, 0f, 0f, 0f) };
                case 'R':
                    return new[]
                    {
                        (0f, 0f, 0f, 6f), (0f, 6f, 4f, 6f), (4f, 6f, 4f, 3f), (4f, 3f, 0f, 3f), (2f, 3f, 4f, 0f)
                    };
                case 'M':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 2f, 2.6f), (2f, 2.6f, 4f, 6f), (4f, 6f, 4f, 0f) };
                case 'N':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 4f, 0f), (4f, 0f, 4f, 6f) };
                case 'A':
                    return new[] { (0f, 0f, 2f, 6f), (2f, 6f, 4f, 0f), (0.67f, 2f, 3.33f, 2f) };
                case 'E':
                    return new[] { (0f, 0f, 0f, 6f), (0f, 6f, 4f, 6f), (0f, 3f, 3f, 3f), (0f, 0f, 4f, 0f) };
                case 'C':
                    return new[] { (4f, 6f, 0f, 6f), (0f, 6f, 0f, 0f), (0f, 0f, 4f, 0f) };
                case 'I':
                    return new[] { (2f, 0f, 2f, 6f), (1f, 6f, 3f, 6f), (1f, 0f, 3f, 0f) };
                case 'S':
                    return new[]
                    {
                        (4f, 6f, 0f, 6f), (0f, 6f, 0f, 3f), (0f, 3f, 4f, 3f), (4f, 3f, 4f, 0f), (4f, 0f, 0f, 0f)
                    };
                case 'U':
                    return new[] { (0f, 6f, 0f, 0f), (0f, 0f, 4f, 0f), (4f, 0f, 4f, 6f) };
                case 'V':
                    return new[] { (0f, 6f, 2f, 0f), (2f, 0f, 4f, 6f) };
                case 'X':
                    return new[] { (0f, 6f, 4f, 0f), (0f, 0f, 4f, 6f) };
                case ' ':
                    return new (float, float, float, float)[0];
                default:
                    throw new NotSupportedException($"No glyph for '{c}'.");
            }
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
