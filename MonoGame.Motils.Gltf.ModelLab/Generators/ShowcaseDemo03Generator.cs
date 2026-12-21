using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.ModelLab.Generators
{
    // ShowcaseDemo03.glb: a crystal palace built on the jewel-box theatre of ShowcaseDemo02.
    // The midnight wall is cut crystal facets between four tall arched hall-of-mirrors
    // panels with platinum frames. The starry porthole gains a ring of ice shards, the
    // velvet curtains and valance become frosted crystal silk, and the gold columns turn
    // into tall ice crystals with platinum caps and aqua lamps. The center performer is
    // now a glass star: a clear morphing blob with an aqua crystal heart that glows
    // inside it, circled by a platinum ring. A chorus of gem spheres in black top hats,
    // a platinum microphone, spinning rose-quartz and aqua prisms, glass bubbles,
    // crystal clusters on the stage front, icy sparkles and warm footlights fill the
    // stage. Above the valance, crystal towers flank a clearer glass sign, GLTF FOR
    // MONOGAME, and a crystal finial crowns the very top. Every mesh and texture comes
    // from this code.
    public static class ShowcaseDemo03Generator
    {
        private const string Label = "GLTF FOR MONOGAME";
        private const float LabelBaseY = 5.45f;
        private const float LabelScale = 0.122f;
        private const float LabelZ = 1.10f;
        private const float LabelDepth = 0.36f;
        private const float LabelStroke = 0.90f;
        private const float LabelGap = 1.4f;
        private static readonly (char Left, char Right, float Adjustment)[] LabelKerning =
        {
            ('G', 'L', 0.5f),
            ('L', 'T', -0.3f)
        };

        private const float StageTop = 0.30f;
        private const float StageWidth = 11.4f;
        private const float StageDepth = 5.6f;
        private const float StageZ = -0.5f;

        private const float BlobRadius = 0.60f;
        private static readonly Vector3 BlobCenter = new Vector3(0f, 1.72f, -0.55f);
        private static readonly Vector3 PortholeCenter = new Vector3(0f, 2.62f, -2.88f);

        public static GlbModelBuilder Build()
        {
            var b = new GlbModelBuilder("ShowcaseDemo03", "MonoGame.Motils.Gltf.ModelLab ShowcaseDemo03Generator");

            // --- embedded textures ---
            int samplerClamp = b.AddSampler(33071, 33071);
            int imgStars = b.AddImage("SD03_Starfield", PngWriter.CreateStarfield(256));
            int imgFloor = b.AddImage("SD03_CrystalFloor", PngWriter.CreateCrystalFloor(512, 256));
            int imgWall = b.AddImage("SD03_CrystalWall", PngWriter.CreateCrystalWall(256));
            int texStars = b.AddTexture("SD03_StarfieldTex", imgStars, samplerClamp);
            int texFloor = b.AddTexture("SD03_CrystalFloorTex", imgFloor, samplerClamp);
            int texWall = b.AddTexture("SD03_CrystalWallTex", imgWall, samplerClamp);

            // --- shared materials ---
            int stageDeck = b.AddMaterial("Stage_IceLacquer", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.05f, 0.09f, 0.16f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.45f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.10f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 1f,
                    clearcoatRoughnessFactor = 0.03f
                });
            });
            int floorArt = b.AddMaterial("Stage_CrystalMirrorFloor", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texFloor };
                m.PbrMetallicRoughness.MetallicFactor = 0.80f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.06f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 1f,
                    clearcoatRoughnessFactor = 0.02f
                });
            });
            int wall = b.AddMaterial("Wall_CrystalFacets", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1f, 1f, 1f, 1f };
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texWall };
                m.PbrMetallicRoughness.MetallicFactor = 0.30f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.35f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 0.6f,
                    clearcoatRoughnessFactor = 0.12f
                });
            });
            int platinum = Metal(b, "Metal_Platinum", 0.86f, 0.90f, 0.97f, 0.08f);
            int platinumBright = Metal(b, "Metal_PlatinumBright", 0.93f, 0.96f, 1.0f, 0.04f);
            int goldWarm = b.AddMaterial("Metal_ChampagneGold", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1.0f, 0.80f, 0.46f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.16f;
            });
            int frameIridescent = b.AddMaterial("Frame_IridescentPlatinum", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.90f, 0.94f, 1.0f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.07f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 0.9f,
                    iridescenceIor = 1.7f,
                    iridescenceThicknessMinimum = 260f,
                    iridescenceThicknessMaximum = 700f
                });
            });
            int mirror = b.AddMaterial("Mirror_SilverGlass", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.90f, 0.95f, 1.0f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.025f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 1f,
                    clearcoatRoughnessFactor = 0.01f
                });
            });
            int curtain = b.AddMaterial("Curtain_FrostSilk", m =>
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
            int starfield = b.AddMaterial("Porthole_StarrySky", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.06f, 0.07f, 0.12f, 1f };
                m.PbrMetallicRoughness.BaseColorTexture = new JsonGLTFMaterialTextureInfo { Index = texStars };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.65f;
                m.EmissiveFactor = new[] { 1f, 0.96f, 0.92f };
                m.EmissiveTexture = new JsonGLTFMaterialTextureInfo { Index = texStars };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 1.10f });
            });

            int iceCrystal = CrystalGlass(b, "Crystal_IceColumn", new[] { 0.82f, 0.92f, 1.0f },
                new[] { 0.55f, 0.82f, 1.0f }, 0.35f, 0.75f, 0.65f, 1.10f, 0.92f);
            int iceCrest = CrystalGlass(b, "Crystal_IceCrest", new[] { 0.92f, 0.97f, 1.0f },
                new[] { 0.72f, 0.90f, 1.0f }, 0.50f, 0.85f, 0.35f, 1.50f, 0.95f);

            int bulbMarquee = Emissive(b, "Bulb_MarqueeIce", new[] { 0.72f, 0.86f, 1.0f }, 3.0f);
            int bulbFoot = Emissive(b, "Bulb_Footlight", new[] { 1.0f, 0.52f, 0.18f }, 3.2f);
            int bulbPorthole = Emissive(b, "Bulb_PortholeIce", new[] { 0.70f, 0.88f, 1.0f }, 2.8f);
            int bulbColumn = Emissive(b, "Bulb_ColumnLamp", new[] { 0.55f, 0.90f, 1.0f }, 2.8f);
            int bulbSparkle = Emissive(b, "Bulb_SparkleIce", new[] { 0.85f, 0.93f, 1.0f }, 3.6f);
            int coreGlow = Emissive(b, "Core_AquaHeart", new[] { 0.55f, 0.88f, 1.0f }, 1.8f);

            // --- stage deck and crystal mirror floor ---
            b.AddBox("StageDeck", new Vector3(0f, StageTop * 0.5f, StageZ), new Vector3(StageWidth, StageTop, StageDepth), stageDeck);
            Quaternion flat = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI * 0.5f);
            int floorMesh = b.AddMesh("StageFloorCrystal", floorArt,
                MeshShapes.Quad(11.0f, 5.2f, new Vector2(0f, 0f), new Vector2(1f, 1f)));
            b.AddNode("StageFloorCrystal", floorMesh, new Vector3(0f, StageTop + 0.006f, StageZ), rotation: flat);

            // Platinum trim along the front lip of the stage.
            int trimLong = b.AddMesh("StageTrim_Front", platinum, MeshShapes.RoundedBar(11.42f, 0.055f, 10));
            b.AddNode("StageTrim_Front", trimLong, new Vector3(0f, StageTop, StageZ + StageDepth * 0.5f));
            b.AddNode("StageTrim_FrontLow", trimLong, new Vector3(0f, 0.062f, StageZ + StageDepth * 0.5f));

            // Two platinum rings on the floor below the glass star.
            int floorRingMesh = b.AddMesh("FloorRing", platinumBright, MeshShapes.Torus(0.68f, 0.03f, 64, 12));
            int floorRingInner = b.AddMesh("FloorRingInner", frameIridescent, MeshShapes.Torus(0.50f, 0.016f, 56, 10));
            b.AddNode("FloorRing", floorRingMesh, new Vector3(0f, StageTop + 0.018f, BlobCenter.Z), rotation: flat);
            b.AddNode("FloorRingInner", floorRingInner, new Vector3(0f, StageTop + 0.016f, BlobCenter.Z), rotation: flat);

            // --- faceted crystal back wall ---
            b.AddBox("BackWall", new Vector3(0f, StageTop + 2.20f, -3.06f), new Vector3(11.0f, 4.40f, 0.14f), wall);

            // --- hall-of-mirrors arches flanking the porthole ---
            MeshData bigFrame = MeshShapes.ArchPanel(1.30f, 3.12f, 28);
            MeshData bigMirror = MeshShapes.ArchPanel(1.12f, 2.94f, 28);
            MeshData smallFrame = MeshShapes.ArchPanel(1.02f, 2.46f, 24);
            MeshData smallMirror = MeshShapes.ArchPanel(0.86f, 2.30f, 24);
            int bigMirrorMesh = b.AddMesh("MirrorGlass_Tall", mirror, bigMirror);
            int smallMirrorMesh = b.AddMesh("MirrorGlass_Small", mirror, smallMirror);

            // The platinum frames sit just behind the glass as one fixed mesh with all four placed.
            var frameParts = new List<MeshData>();
            foreach (float side in new[] { -1f, 1f })
            {
                string tag = side < 0 ? "Left" : "Right";
                b.AddNode("MirrorTall" + tag + "_Glass", bigMirrorMesh, new Vector3(side * 2.80f, 0.60f, -2.955f));
                b.AddNode("MirrorSmall" + tag + "_Glass", smallMirrorMesh, new Vector3(side * 4.40f, 0.78f, -2.955f));
                frameParts.Add(MeshShapes.Transform(bigFrame, Quaternion.Identity, new Vector3(side * 2.80f, 0.60f, -2.975f)));
                frameParts.Add(MeshShapes.Transform(smallFrame, Quaternion.Identity, new Vector3(side * 4.40f, 0.78f, -2.975f)));
            }
            int frameMesh = b.AddMesh("MirrorFrames_Platinum", frameIridescent, MeshShapes.Merge(frameParts.ToArray()));
            b.AddFixedNode("MirrorFrames_Platinum", frameMesh);

            // --- starry porthole with iridescent platinum frame and ice shards ---
            int portholeMesh = b.AddMesh("PortholeSky", starfield, MeshShapes.Disc(1.64f, 96));
            b.AddNode("PortholeSky", portholeMesh, PortholeCenter);

            int portholeFrameMesh = b.AddMesh("PortholeFrame", frameIridescent, MeshShapes.Torus(1.70f, 0.13f, 96, 18));
            b.AddNode("PortholeFrame", portholeFrameMesh, new Vector3(0f, 2.62f, -2.80f));
            int outerRingMesh = b.AddMesh("PortholeOuterRing", platinumBright, MeshShapes.Torus(2.12f, 0.035f, 96, 12));
            b.AddNode("PortholeOuterRing", outerRingMesh, new Vector3(0f, 2.62f, -2.88f));

            int bulbMesh = b.AddMesh("Bulb_PortholeRow", bulbPorthole, MeshShapes.Sphere(0.06f, 20, 10));
            var portholeBulbs = new List<Vector3>();
            for (int i = 0; i < 24; i++)
            {
                double angle = i * Math.PI * 2.0 / 24.0;
                portholeBulbs.Add(new Vector3(
                    MathF.Cos((float)angle) * 1.97f,
                    2.62f + MathF.Sin((float)angle) * 1.97f,
                    -2.68f));
            }
            b.AddInstancedNode("PortholeBulbs", bulbMesh, Vector3.Zero, portholeBulbs);

            // A sunburst of 18 ice shards around the outer ring.
            MeshData shard = MeshShapes.Crystal(0.085f, 0.24f, 0.11f, -0.10f, -0.20f, 4);
            var shardParts = new List<MeshData>();
            for (int i = 0; i < 18; i++)
            {
                float angle = i * MathF.PI * 2f / 18f;
                float cx = MathF.Cos(angle);
                float cy = MathF.Sin(angle);
                Quaternion outward = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle - MathF.PI * 0.5f);
                shardParts.Add(MeshShapes.Transform(shard, outward,
                    new Vector3(cx * 2.34f, 2.62f + cy * 2.34f, -2.84f)));
            }
            int shardMesh = b.AddMesh("PortholeShards", iceCrest, MeshShapes.Merge(shardParts.ToArray()));
            b.AddFixedNode("PortholeShards", shardMesh);

            // --- ice-crystal columns with platinum bases, caps and aqua lamps ---
            int columnBaseMesh = b.AddMesh("ColumnBase", platinum, MeshShapes.Cylinder(0.32f, 0.36f, 0.16f, 32));
            int columnCapitalMesh = b.AddMesh("ColumnCapital", platinum, MeshShapes.Cylinder(0.38f, 0.20f, 0.22f, 32));
            int columnRingMesh = b.AddMesh("ColumnRing", platinumBright, MeshShapes.Torus(0.27f, 0.028f, 44, 12));
            int columnLampMesh = b.AddMesh("ColumnLamp", bulbColumn, MeshShapes.Sphere(0.10f, 24, 12));
            int columnShaftMesh = b.AddMesh("ColumnShaftCrystal",
                iceCrystal, MeshShapes.Crystal(0.26f, 1.82f, 1.15f, -1.22f, -1.82f, 6));
            int columnFinialMesh = b.AddMesh("ColumnFinialCrystal",
                iceCrest, MeshShapes.Crystal(0.11f, 0.34f, 0.18f, -0.10f, -0.20f, 6));

            foreach (float side in new[] { -1f, 1f })
            {
                string tag = side < 0 ? "Left" : "Right";
                float cx = side * 4.95f;
                b.AddNode("Column" + tag + "_Base", columnBaseMesh, new Vector3(cx, StageTop + 0.08f, 0.30f));
                b.AddNode("Column" + tag + "_Shaft", columnShaftMesh, new Vector3(cx, 2.28f, 0.30f));
                b.AddNode("Column" + tag + "_Capital", columnCapitalMesh, new Vector3(cx, 4.10f, 0.30f));
                b.AddNode("Column" + tag + "_RingLow", columnRingMesh, new Vector3(cx, 0.56f, 0.30f), rotation: flat);
                b.AddNode("Column" + tag + "_RingHigh", columnRingMesh, new Vector3(cx, 3.92f, 0.30f), rotation: flat);
                b.AddNode("Column" + tag + "_Lamp", columnLampMesh, new Vector3(cx, 2.95f, 0.62f));
                b.AddNode("Column" + tag + "_Finial", columnFinialMesh, new Vector3(cx, 4.41f, 0.30f));
            }

            // --- frosted crystal-silk curtains with platinum tie-backs and tassels ---
            int curtainMesh = b.AddMesh("CurtainFrostSilk", curtain,
                MeshShapes.Curtain(1.62f, 3.85f, 5, 0.14f, 0.95f, 0.42f, 0.74f, 64, 18));
            int ropeMesh = b.AddMesh("TieBackRope", platinum, MeshShapes.RoundedBar(1.06f, 0.055f, 12));
            int tasselKnotMesh = b.AddMesh("TasselKnot", platinumBright, MeshShapes.Sphere(0.058f, 20, 10));
            int tasselSkirtMesh = b.AddMesh("TasselSkirt", goldWarm, MeshShapes.Cylinder(0.03f, 0.085f, 0.24f, 20));
            int tasselBeadMesh = b.AddMesh("TasselBead", GlassAqua(b), MeshShapes.Sphere(0.045f, 20, 10));

            b.AddNode("CurtainLeft", curtainMesh, new Vector3(-3.90f, StageTop, 0.55f));
            b.AddNode("CurtainRight", curtainMesh, new Vector3(3.90f, StageTop, 0.55f));

            b.AddNode("TieBackLeft", ropeMesh, new Vector3(-3.90f, 1.30f, 0.70f),
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.10f));
            b.AddNode("TieBackRight", ropeMesh, new Vector3(3.90f, 1.30f, 0.70f),
                rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.10f));
            foreach (float side in new[] { -1f, 1f })
            {
                string tag = side < 0 ? "Left" : "Right";
                float tx = side * 3.42f;
                b.AddNode("Tassel" + tag + "_Knot", tasselKnotMesh, new Vector3(tx, 1.24f, 0.72f));
                b.AddNode("Tassel" + tag + "_Skirt", tasselSkirtMesh, new Vector3(tx, 1.08f, 0.72f));
                b.AddNode("Tassel" + tag + "_Bead", tasselBeadMesh, new Vector3(tx, 0.93f, 0.72f));
            }

            // --- scalloped crystal-silk valance ---
            int valanceMesh = b.AddMesh("ValanceFrostSilk", curtain,
                MeshShapes.Valance(10.5f, 0.30f, 0.40f, 7, 0.08f, 84, 10));
            b.AddNode("ValanceFrostSilk", valanceMesh, new Vector3(0f, 4.80f, 0.82f));

            // Platinum beads along the scalloped hem of the valance.
            int beadMesh = b.AddMesh("ValanceBead", platinumBright, MeshShapes.Sphere(0.032f, 16, 8));
            var beadOffsets = new List<Vector3>();
            const int beadCount = 65;
            for (int i = 0; i < beadCount; i++)
            {
                float u = i / (float)(beadCount - 1);
                float wave = 0.5f + 0.5f * MathF.Cos(u * 7f * MathF.PI * 2f);
                beadOffsets.Add(new Vector3(
                    (u - 0.5f) * 10.5f,
                    4.80f - (0.30f + 0.40f * wave),
                    0.835f));
            }
            b.AddInstancedNode("ValanceBeads", beadMesh, Vector3.Zero, beadOffsets);

            // --- marquee rail with icy bulbs, crystal towers and the clear glass sign ---
            int railMesh = b.AddMesh("MarqueeRail", platinum, MeshShapes.RoundedBar(9.6f, 0.035f, 10));
            b.AddNode("MarqueeRail", railMesh, new Vector3(0f, 5.32f, 0.98f));
            int marqueeBulbMesh = b.AddMesh("Bulb_MarqueeRow", bulbMarquee, MeshShapes.Sphere(0.052f, 18, 10));
            var marqueeBulbs = new List<Vector3>();
            for (int i = 0; i < 21; i++)
                marqueeBulbs.Add(new Vector3(-4.6f + i * 0.46f, 5.32f, 1.045f));
            b.AddInstancedNode("MarqueeBulbs", marqueeBulbMesh, Vector3.Zero, marqueeBulbs);

            // Crystal towers that climb past the rail and flank the sign.
            int towerMesh = b.AddMesh("CrystalTower", iceCrest,
                MeshShapes.CrystalCluster(1.32f, 0.18f, 6, 11, 6));
            int towerSmallMesh = b.AddMesh("CrystalTowerSmall", iceCrest,
                MeshShapes.CrystalCluster(0.74f, 0.16f, 5, 12, 6));
            int finialMesh = b.AddMesh("CrystalCrownFinial", iceCrest,
                MeshShapes.CrystalCluster(0.72f, 0.15f, 5, 13, 6));
            b.AddNode("CrystalTowerLeft", towerMesh, new Vector3(-5.32f, 4.36f, 0.74f));
            b.AddNode("CrystalTowerRight", towerMesh, new Vector3(5.32f, 4.36f, 0.74f));
            b.AddNode("CrystalTowerInnerLeft", towerSmallMesh, new Vector3(-4.52f, 4.70f, 0.70f));
            b.AddNode("CrystalTowerInnerRight", towerSmallMesh, new Vector3(4.52f, 4.70f, 0.70f));
            b.AddNode("CrystalCrownFinial", finialMesh, new Vector3(0f, 6.20f, 1.32f));

            int labelGlass = b.AddMaterial("Label_ClearCrystalText", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 1.0f, 0.97f, 0.93f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.015f;
                m.EmissiveFactor = new[] { 1.0f, 0.72f, 0.42f };
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.52f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.22f,
                    attenuationColor = new[] { 1.0f, 0.90f, 0.78f },
                    attenuationDistance = 3.20f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 0.85f,
                    iridescenceIor = 1.6f,
                    iridescenceThicknessMinimum = 220f,
                    iridescenceThicknessMaximum = 600f
                });
                m.Extensions.KhrMaterialsEmissiveStrength = b.UseExtension("KHR_materials_emissive_strength", new { emissiveStrength = 0.18f });
            });
            int labelMesh = b.AddMesh("Label_GLTFFormonogame", labelGlass,
                BlockText.Build(Label, 0f, LabelBaseY, LabelScale, LabelZ, LabelDepth, LabelStroke,
                    LabelGap, LabelKerning));
            b.AddFixedNode("Label_GLTFFormonogame", labelMesh);

            // --- glass morphing star with an aqua crystal heart ---
            int starMat = b.AddMaterial("Star_ClearGlass", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.88f, 0.95f, 1.0f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.01f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.52f });
                m.Extensions.KhrMaterialsDispersion = b.UseExtension("KHR_materials_dispersion", new { dispersion = 0.55f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 1.05f,
                    attenuationColor = new[] { 0.72f, 0.88f, 1.0f },
                    attenuationDistance = 1.40f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 0.85f,
                    iridescenceIor = 1.6f,
                    iridescenceThicknessMinimum = 200f,
                    iridescenceThicknessMaximum = 620f
                });
            });

            MeshData blob = MeshShapes.Sphere(BlobRadius, 48, 24);
            Vector3[] pulse = new Vector3[blob.Positions.Count];
            Vector3[] twist = new Vector3[blob.Positions.Count];
            Vector3[] ripple = new Vector3[blob.Positions.Count];
            for (int i = 0; i < blob.Positions.Count; i++)
            {
                Vector3 p = blob.Positions[i];
                Vector3 n = blob.Normals[i];
                pulse[i] = n * 0.14f;
                float angle = 1.1f * (p.Y / BlobRadius);
                float cos = MathF.Cos(angle);
                float sin = MathF.Sin(angle);
                float rx = p.X * cos + p.Z * sin;
                float rz = -p.X * sin + p.Z * cos;
                twist[i] = new Vector3(rx - p.X, 0f, rz - p.Z);
                float phi = MathF.Atan2(p.Z, p.X);
                float height = p.Y / BlobRadius;
                ripple[i] = n * (0.15f * MathF.Sin(4f * phi) * MathF.Cos(3.5f * height));
            }
            int blobMesh = b.AddMesh("MorphGlassStar", starMat, blob,
                new List<Vector3[]> { pulse, twist, ripple }, new[] { 0f, 0f, 0f });
            int blobNode = b.AddNode("MorphGlassStar", blobMesh, BlobCenter, new[] { 0f, 0f, 0f });

            // Aqua crystal heart that spins inside the glass star.
            int coreMesh = b.AddMesh("GlassStarHeart", coreGlow, MeshShapes.Crystal(0.13f, 0.25f, 0.15f, -0.15f, -0.25f, 8));
            int coreNode = b.AddNode("GlassStarHeart", coreMesh, BlobCenter);

            // A tilted platinum Saturn ring around the glass star.
            int starRingMesh = b.AddMesh("StarRing", frameIridescent, MeshShapes.Torus(0.82f, 0.028f, 72, 12));
            Quaternion ringTilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.30f) *
                                  Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1.05f);
            b.AddNode("StarRing", starRingMesh, BlobCenter, rotation: ringTilt);

            // --- platinum microphone ---
            int micBaseMesh = b.AddMesh("MicBase", platinumBright, MeshShapes.Cylinder(0.16f, 0.19f, 0.06f, 32));
            int micPoleMesh = b.AddMesh("MicPole", platinum, MeshShapes.Cylinder(0.022f, 0.022f, 0.90f, 20));
            int micHeadMesh = b.AddMesh("MicHead", platinumBright, MeshShapes.Sphere(0.105f, 32, 16));
            b.AddNode("Mic_Base", micBaseMesh, new Vector3(0f, StageTop + 0.03f, 0.15f));
            b.AddNode("Mic_Pole", micPoleMesh, new Vector3(0f, StageTop + 0.06f + 0.45f, 0.15f));
            b.AddNode("Mic_Head", micHeadMesh, new Vector3(0f, 1.335f, 0.15f), scale: new Vector3(1f, 1.22f, 1f));

            // --- chorus line of gem spheres in black top hats ---
            int diamondMat = b.AddMaterial("Chorus_Diamond", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.90f, 0.95f, 1.0f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0.35f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.03f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 1f,
                    clearcoatRoughnessFactor = 0.02f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.5f,
                    iridescenceThicknessMinimum = 180f,
                    iridescenceThicknessMaximum = 560f
                });
            });
            int amethystMat = Clearcoat(b, "Chorus_Amethyst", new[] { 0.36f, 0.14f, 0.74f, 1f }, 0.20f, 0.22f);
            int sapphireMat = Clearcoat(b, "Chorus_Sapphire", new[] { 0.04f, 0.15f, 0.66f, 1f }, 0.20f, 0.25f);
            int emeraldMat = Clearcoat(b, "Chorus_Emerald", new[] { 0.025f, 0.40f, 0.22f, 1f }, 0.20f, 0.22f);
            int citrineMat = Clearcoat(b, "Chorus_Citrine", new[] { 0.90f, 0.58f, 0.10f, 1f }, 0.25f, 0.18f);
            int roseQuartzMat = Clearcoat(b, "Chorus_RoseQuartz", new[] { 0.86f, 0.42f, 0.58f, 1f }, 0.15f, 0.20f);
            int hatMat = Clearcoat(b, "Hat_BlackPatent", new[] { 0.015f, 0.015f, 0.02f, 1f }, 0.05f, 0.35f);

            int hatCrownMesh = b.AddMesh("HatCrown", hatMat, MeshShapes.Cylinder(0.125f, 0.145f, 0.22f, 28));
            int hatBrimMesh = b.AddMesh("HatBrim", hatMat, MeshShapes.Cylinder(0.22f, 0.22f, 0.026f, 28));
            int hatBandMesh = b.AddMesh("HatBand", platinum, MeshShapes.Cylinder(0.149f, 0.149f, 0.045f, 28, false));

            (string Name, int Material)[] chorus =
            {
                ("Diamond", diamondMat),
                ("Amethyst", amethystMat),
                ("Sapphire", sapphireMat),
                ("Emerald", emeraldMat),
                ("Citrine", citrineMat),
                ("RoseQuartz", roseQuartzMat)
            };
            float[] chorusX = { -2.50f, -1.66f, -0.84f, 0.84f, 1.66f, 2.50f };
            float[] hatTilt = { 0.16f, -0.12f, 0.10f, 0.13f, -0.14f, 0.11f };
            for (int i = 0; i < chorus.Length; i++)
            {
                float x = chorusX[i];
                float z = 0.95f - 0.12f * MathF.Abs(x);
                Vector3 center = new Vector3(x, StageTop + 0.27f, z);
                b.AddSphere("Chorus" + i + "_" + chorus[i].Name, center, 0.27f, chorus[i].Material, 40, 20);

                Quaternion tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, hatTilt[i]) *
                                  Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.05f);
                Vector3 top = center + new Vector3(0f, 0.27f, 0f);
                Vector3 brimPos = top + Vector3.Transform(new Vector3(0f, 0.013f, 0f), tilt);
                Vector3 crownPos = top + Vector3.Transform(new Vector3(0f, 0.136f, 0f), tilt);
                Vector3 bandPos = top + Vector3.Transform(new Vector3(0f, 0.071f, 0f), tilt);
                b.AddNode("Chorus" + i + "_HatBrim", hatBrimMesh, brimPos, rotation: tilt);
                b.AddNode("Chorus" + i + "_HatCrown", hatCrownMesh, crownPos, rotation: tilt);
                b.AddNode("Chorus" + i + "_HatBand", hatBandMesh, bandPos, rotation: tilt);
            }

            // --- spinning glass prisms at the sides ---
            int crystalRose = Crystals(b, "Crystal_RoseQuartz", new[] { 1.0f, 0.78f, 0.92f }, new[] { 1.0f, 0.50f, 0.80f }, 0.55f, 0.80f);
            int crystalAqua = Crystals(b, "Crystal_AquaPrism", new[] { 0.80f, 0.94f, 1.0f }, new[] { 0.45f, 0.82f, 1.0f }, 0.75f, 0.85f);
            MeshData crystalShape = MeshShapes.Crystal(0.26f, 0.60f, 0.18f, -0.20f, -0.52f, 6);
            int crystalLeftMesh = b.AddMesh("CrystalRose", crystalRose, crystalShape);
            int crystalRightMesh = b.AddMesh("CrystalAqua", crystalAqua, crystalShape);
            Vector3 crystalLeftPos = new Vector3(-3.22f, 2.15f, 0.42f);
            Vector3 crystalRightPos = new Vector3(3.22f, 2.15f, 0.42f);
            int crystalLeftNode = b.AddNode("CrystalRose", crystalLeftMesh, crystalLeftPos);
            int crystalRightNode = b.AddNode("CrystalAqua", crystalRightMesh, crystalRightPos);

            // --- crystal clusters on the stage front, flanking the footlights ---
            int clusterRoseMesh = b.AddMesh("CrystalClusterRose", crystalRose,
                MeshShapes.CrystalCluster(0.78f, 0.24f, 5, 21, 6));
            int clusterAquaMesh = b.AddMesh("CrystalClusterAqua", crystalAqua,
                MeshShapes.CrystalCluster(0.78f, 0.24f, 5, 22, 6));
            b.AddNode("CrystalClusterLeft", clusterRoseMesh, new Vector3(-4.02f, StageTop + 0.01f, 1.90f));
            b.AddNode("CrystalClusterRight", clusterAquaMesh, new Vector3(4.02f, StageTop + 0.01f, 1.90f));

            // --- floating glass bubbles ---
            int bubbleAqua = GlassAqua(b);
            int bubbleRose = GlassRose(b);
            var bubbles = new (Vector3 Pos, float Radius, int Material, float Phase, float Amplitude)[]
            {
                (new Vector3(-3.05f, 3.60f, 0.75f), 0.23f, bubbleAqua, 0.0f, 0.11f),
                (new Vector3(3.15f, 3.40f, 0.80f), 0.19f, bubbleRose, 1.6f, 0.09f),
                (new Vector3(-2.30f, 1.28f, 1.15f), 0.16f, bubbleAqua, 3.1f, 0.08f),
                (new Vector3(2.55f, 1.50f, 1.20f), 0.18f, bubbleRose, 4.7f, 0.10f),
                (new Vector3(-1.35f, 4.05f, 1.00f), 0.12f, bubbleAqua, 2.2f, 0.07f),
                (new Vector3(1.55f, 4.08f, 1.00f), 0.14f, bubbleRose, 0.8f, 0.08f),
                (new Vector3(3.75f, 2.20f, 0.95f), 0.14f, bubbleAqua, 5.3f, 0.09f)
            };
            var bubbleNodes = new int[bubbles.Length];
            for (int i = 0; i < bubbles.Length; i++)
            {
                int mesh = b.AddMesh("Bubble" + i, bubbles[i].Material, MeshShapes.Sphere(bubbles[i].Radius, 36, 18));
                bubbleNodes[i] = b.AddNode("Bubble" + i, mesh, bubbles[i].Pos);
            }

            // --- instanced icy sparkles scattered through the air ---
            int sparkleMesh = b.AddMesh("SparkleDiamond", bulbSparkle, MeshShapes.Crystal(0.04f, 0.10f, 0.02f, -0.02f, -0.09f, 4));
            var rng = new Random(20261221);
            var sparkleOffsets = new List<Vector3>();
            while (sparkleOffsets.Count < 34)
            {
                float sx = (float)(rng.NextDouble() * 8.4 - 4.2);
                float sy = 1.05f + (float)rng.NextDouble() * 3.15f;
                float sz = -0.25f + (float)rng.NextDouble() * 1.30f;
                if (sx * sx + (sy - 1.75f) * (sy - 1.75f) < 0.90f * 0.90f) continue;
                sparkleOffsets.Add(new Vector3(sx, sy, sz));
            }
            b.AddInstancedNode("Sparkles", sparkleMesh, Vector3.Zero, sparkleOffsets);

            // --- warm footlights along the stage lip ---
            int cupMesh = b.AddMesh("FootlightCup", goldWarm, MeshShapes.Cylinder(0.11f, 0.085f, 0.07f, 24));
            int footBulbMesh = b.AddMesh("Bulb_FootlightRow", bulbFoot, MeshShapes.Sphere(0.085f, 24, 12));
            var cupOffsets = new List<Vector3>();
            var bulbOffsets = new List<Vector3>();
            for (int i = 0; i < 11; i++)
            {
                float fx = -3.65f + i * 0.73f;
                cupOffsets.Add(new Vector3(fx, StageTop + 0.035f, 2.16f));
                bulbOffsets.Add(new Vector3(fx, StageTop + 0.125f, 2.16f));
            }
            b.AddInstancedNode("FootlightCups", cupMesh, Vector3.Zero, cupOffsets);
            b.AddInstancedNode("FootlightBulbs", footBulbMesh, Vector3.Zero, bulbOffsets);

            // --- lights ---
            b.AddDirectionalLight("Light_SunKey", new Vector3(0.45f, 0.80f, 0.55f), new Vector3(1.0f, 0.95f, 0.88f), 1.0f);
            b.AddPointLight("Light_IceKey", new Vector3(0f, 3.2f, 1.8f), new Vector3(0.72f, 0.88f, 1.0f), 0.75f, 6.0f);
            b.AddPointLight("Light_CrystalCyan", new Vector3(-3.6f, 3.4f, -0.2f), new Vector3(0.20f, 0.75f, 1.0f), 0.75f, 5.0f);
            b.AddPointLight("Light_CrystalMagenta", new Vector3(3.6f, 3.3f, 0.0f), new Vector3(1.0f, 0.30f, 0.72f), 0.60f, 5.0f);
            b.AddPointLight("Light_WarmFront", new Vector3(0f, 1.0f, 2.1f), new Vector3(1.0f, 0.58f, 0.25f), 0.22f, 2.4f);
            b.AddPointLight("Light_VioletTop", new Vector3(0f, 4.6f, -1.6f), new Vector3(0.52f, 0.38f, 1.0f), 0.60f, 5.5f);
            b.AddPointLight("Light_AquaHeart", new Vector3(0f, 1.7f, 0.25f), new Vector3(0.45f, 0.90f, 1.0f), 0.35f, 2.2f);

            // --- one looping animation clip ---
            float[] morphTimes = { 0f, 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f };
            float[][] morphKeys =
            {
                new[] { 0f, 0f, 0f },
                new[] { 1f, 0f, 0.2f },
                new[] { 0.2f, 0.9f, 0.5f },
                new[] { 0.6f, 0.4f, 1f },
                new[] { 0.1f, 0.1f, 0.2f },
                new[] { 0.8f, 0f, 0.4f },
                new[] { 0.3f, 0.7f, 0.8f },
                new[] { 0.5f, 0.2f, 0.1f },
                new[] { 0f, 0f, 0f }
            };
            var morphValues = new List<float>();
            foreach (float[] key in morphKeys) morphValues.AddRange(key);

            var channels = new List<AnimationChannel>
            {
                new AnimationChannel
                {
                    Node = blobNode,
                    Path = "weights",
                    Times = morphTimes,
                    Values = morphValues.ToArray(),
                    Components = 3,
                    ValueType = JsonGLTFAccessorType.SCALAR
                },
                SpinY(blobNode, 1f, 8f),
                SpinY(coreNode, -2f, 8f),
                SpinY(crystalLeftNode, 1f, 8f),
                SpinY(crystalRightNode, -1f, 8f),
                BobY(crystalLeftNode, crystalLeftPos, 0.09f, 0.4f, 8f),
                BobY(crystalRightNode, crystalRightPos, 0.07f, 2.6f, 8f)
            };
            for (int i = 0; i < bubbles.Length; i++)
                channels.Add(BobY(bubbleNodes[i], bubbles[i].Pos, bubbles[i].Amplitude, bubbles[i].Phase, 8f));
            b.AddAnimation("ShowcaseLoop", channels.ToArray());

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

        private static int Metal(GlbModelBuilder b, string name, float r, float g, float bl, float roughness)
        {
            return b.AddMaterial(name, m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { r, g, bl, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 1f;
                m.PbrMetallicRoughness.RoughnessFactor = roughness;
            });
        }

        private static int Clearcoat(GlbModelBuilder b, string name, float[] color, float metallic, float roughness)
        {
            return b.AddMaterial(name, m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = color;
                m.PbrMetallicRoughness.MetallicFactor = metallic;
                m.PbrMetallicRoughness.RoughnessFactor = roughness;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsClearcoat = b.UseExtension("KHR_materials_clearcoat", new
                {
                    clearcoatFactor = 1f,
                    clearcoatRoughnessFactor = 0.04f
                });
            });
        }

        // Clear crystal glass with refraction, dispersion, an absorbing tinted volume and a
        // thin iridescent film. transmission is below 1 for frosted or milky crystal.
        private static int CrystalGlass(GlbModelBuilder b, string name, float[] baseColor, float[] attenuation,
            float dispersion, float iridescence, float thickness, float attenuationDistance, float transmission)
        {
            return b.AddMaterial(name, m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { baseColor[0], baseColor[1], baseColor[2], 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.02f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.60f });
                m.Extensions.KhrMaterialsDispersion = b.UseExtension("KHR_materials_dispersion", new { dispersion });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = transmission });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = thickness,
                    attenuationColor = attenuation,
                    attenuationDistance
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

        private static int GlassAqua(GlbModelBuilder b)
        {
            return b.AddMaterial("Glass_BubbleAqua", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.90f, 0.97f, 1.0f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.01f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.33f });
                m.Extensions.KhrMaterialsDispersion = b.UseExtension("KHR_materials_dispersion", new { dispersion = 0.15f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1.0f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.05f,
                    attenuationColor = new[] { 0.55f, 0.85f, 1.0f },
                    attenuationDistance = 2.0f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.4f,
                    iridescenceThicknessMinimum = 180f,
                    iridescenceThicknessMaximum = 520f
                });
            });
        }

        private static int GlassRose(GlbModelBuilder b)
        {
            return b.AddMaterial("Glass_BubbleRose", m =>
            {
                m.PbrMetallicRoughness.BaseColorFactor = new[] { 0.98f, 0.90f, 0.96f, 1f };
                m.PbrMetallicRoughness.MetallicFactor = 0f;
                m.PbrMetallicRoughness.RoughnessFactor = 0.01f;
                m.Extensions ??= new JsonGLTFMaterialExtensions();
                m.Extensions.KhrMaterialsIor = b.UseExtension("KHR_materials_ior", new { ior = 1.33f });
                m.Extensions.KhrMaterialsDispersion = b.UseExtension("KHR_materials_dispersion", new { dispersion = 0.10f });
                m.Extensions.KhrMaterialsTransmission = b.UseExtension("KHR_materials_transmission", new { transmissionFactor = 1.0f });
                m.Extensions.KhrMaterialsVolume = b.UseExtension("KHR_materials_volume", new
                {
                    thicknessFactor = 0.05f,
                    attenuationColor = new[] { 1.0f, 0.62f, 0.86f },
                    attenuationDistance = 1.8f
                });
                m.Extensions.KhrMaterialsIridescence = b.UseExtension("KHR_materials_iridescence", new
                {
                    iridescenceFactor = 1f,
                    iridescenceIor = 1.5f,
                    iridescenceThicknessMinimum = 220f,
                    iridescenceThicknessMaximum = 600f
                });
            });
        }

        private static int Crystals(GlbModelBuilder b, string name, float[] baseColor, float[] attenuation,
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
            int keys = 5;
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

        private static AnimationChannel BobY(int node, Vector3 basePos, float amplitude, float phase, float period)
        {
            int keys = 5;
            float[] times = new float[keys];
            float[] values = new float[keys * 3];
            for (int i = 0; i < keys; i++)
            {
                times[i] = period * i / (keys - 1);
                float offset = amplitude * MathF.Sin(phase + MathF.PI * 2f * i / (keys - 1));
                values[i * 3 + 0] = basePos.X;
                values[i * 3 + 1] = basePos.Y + offset;
                values[i * 3 + 2] = basePos.Z;
            }

            return new AnimationChannel
            {
                Node = node,
                Path = "translation",
                Times = times,
                Values = values,
                Components = 3,
                ValueType = JsonGLTFAccessorType.VEC3
            };
        }
    }
}
