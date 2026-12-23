using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 2 geometry foundation tests: validated geometry edits and save-back,
    // tangent and custom attribute preservation, primitive merge and split, and explicit
    // BIN compaction across repeated edit/save/reload rounds.
    internal static class GeometryFoundationTests
    {
        private const string RigFixture = "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb";
        private static string _root;
        private static string _tempDir;

        public static void RunAll(string root, string tempDir)
        {
            _root = root;
            _tempDir = tempDir;

            Console.WriteLine();
            Console.WriteLine("Phase 2 geometry foundation tests:");

            Harness.Run("Phase2_SetPrimitiveGeometry_EditsAllAttributes_SaveReload", SetGeometrySaveReload);
            Harness.Run("Phase2_EditedPrimitive_KeepsTangentAndCustomAttributes", EditedPrimitiveKeepsTangentAndCustom);
            Harness.Run("Phase2_CustomAttribute_PreservedThroughCompaction", CustomAttributeThroughCompaction);
            Harness.Run("Phase2_MergePrimitives_CombinesGeometryMaterialsMorphs", MergePrimitivesRules);
            Harness.Run("Phase2_SplitPrimitive_SplitsTrianglesCompactsVertices", SplitPrimitiveRules);
            Harness.Run("Phase2_Compaction_RepeatedEditSaveReload_StaysBounded", CompactionRepeatedEdits);
            Harness.Run("Phase2_Compaction_UnsupportedFeature_ReportsClearError", CompactionUnsupported);
        }

        private static string RigPath => Path.Combine(_root, RigFixture);

        private static string Temp(string name)
        {
            Directory.CreateDirectory(_tempDir);
            return Path.Combine(_tempDir, name);
        }

        private static void AssertValid(GltfDocument doc, string label)
        {
            IReadOnlyList<GltfValidationIssue> issues = doc.Validate();
            Assert.True(issues.Count == 0, $"{label}: validation issues:\n      " +
                string.Join("\n      ", issues));
        }

        private static GltfDocumentPrimitive FirstRigPrimitive(GltfDocument doc) =>
            doc.Nodes.First(n => n.Mesh != null && n.Mesh.Primitives.Count > 0).Mesh.Primitives[0];

        private static void AssertThrows<T>(Action action, string message) where T : Exception
        {
            bool threw = false;
            try { action(); }
            catch (T) { threw = true; }
            Assert.True(threw, message);
        }

        // ---- geometry edit and save-back -----------------------------------------------------

        private static void SetGeometrySaveReload()
        {
            GltfDocument doc = GltfDocument.Load(RigPath);
            GltfDocumentPrimitive primitive = FirstRigPrimitive(doc);
            Assert.True(primitive.HasSkinAttributes, "fixture primitive needs skin attributes");
            Assert.True(primitive.HasMorphTargets, "fixture primitive needs a morph target");

            GltfVertex[] vertices = (GltfVertex[])primitive.Vertices.Clone();
            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                v.Position += new Vector3(0.2f, -0.1f, 0.3f);
                v.Normal = Vector3.UnitY;
                v.TextureCoordinate = new Vector2(0.25f, 0.75f);
                v.TextureCoordinateB = new Vector2(0.6f, 0.4f);
                v.Color = new Vector4(0.2f, 0.4f, 0.6f, 1f);
                v.BlendWeights = new Vector4(0.5f, 0.5f, 0f, 0f);
                vertices[i] = v;
            }

            List<GltfMorphTarget> morphs = null;
            Vector3 morph0 = Vector3.Zero;
            if (primitive.MorphTargets != null)
            {
                morphs = new List<GltfMorphTarget>();
                foreach (GltfMorphTarget source in primitive.MorphTargets)
                {
                    var copy = new GltfMorphTarget { Name = source.Name };
                    if (source.Positions != null)
                    {
                        copy.Positions = (Vector3[])source.Positions.Clone();
                        copy.Positions[0] += new Vector3(0.05f, 0.1f, 0.15f);
                        morph0 = copy.Positions[0];
                    }
                    if (source.Normals != null) copy.Normals = (Vector3[])source.Normals.Clone();
                    morphs.Add(copy);
                }
            }

            primitive.HasTexCoord1 = true;
            primitive.HasVertexColors = true;
            primitive.HasDeclaredTangents = true;
            primitive.HasDeclaredNormals = true;
            doc.SetPrimitiveGeometry(primitive.Id, vertices, (int[])primitive.Indices.Clone(), morphs);
            AssertValid(doc, "after SetPrimitiveGeometry");

            Vector3 expectedPosition = vertices[0].Position;
            Vector2 expectedUv0 = vertices[0].TextureCoordinate;
            Vector2 expectedUv1 = vertices[0].TextureCoordinateB;
            Vector4 expectedColor = vertices[0].Color;

            // Relationships are checked before the arrays are adopted.
            AssertThrows<ArgumentException>(() => doc.SetPrimitiveGeometry(primitive.Id, vertices, new[] { 0, 1, vertices.Length + 5 }, morphs),
                "an out-of-range index is rejected");
            AssertThrows<ArgumentException>(() => doc.SetPrimitiveGeometry(primitive.Id, vertices, new[] { 0, 1 }, morphs),
                "an index count that is not a triangle list is rejected");
            AssertThrows<ArgumentException>(() => doc.SetPrimitiveGeometry(primitive.Id, vertices,
                (int[])primitive.Indices.Clone(), new List<GltfMorphTarget> { new GltfMorphTarget { Name = "Bad", Positions = new[] { Vector3.Zero } } }),
                "a morph target with the wrong vertex count is rejected");
            AssertValid(doc, "after rejected edits");

            // Null morph targets clear the morph list.
            doc.SetPrimitiveGeometry(primitive.Id, vertices, (int[])primitive.Indices.Clone(), null);
            Assert.True(!primitive.HasMorphTargets, "null morph targets clear the morph list");

            // Restore the edited state with morph targets.
            doc.SetPrimitiveGeometry(primitive.Id, vertices, (int[])primitive.Indices.Clone(), morphs);
            AssertValid(doc, "after restoring edited geometry");

            string path = Temp("phase2-set-geometry.glb");
            doc.SaveGlb(path);
            GltfDocument reloaded = GltfDocument.Load(path);
            AssertValid(reloaded, "reloaded edited geometry");
            GltfDocumentPrimitive back = FirstRigPrimitive(reloaded);

            Assert.True(back.HasTexCoord0 && back.HasTexCoord1, "both UV sets reload");
            Assert.True(back.HasVertexColors, "vertex colors reload");
            Assert.True(back.HasDeclaredTangents, "declared tangents reload");
            Assert.True(back.HasSkinAttributes, "skin attributes reload");
            Assert.True(back.HasMorphTargets, "morph target reloads");
            Assert.Equal(vertices.Length, back.Vertices.Length, "vertex count reloads");
            Assert.Equal(primitive.Indices.Length, back.Indices.Length, "index count reloads");
            Assert.Close(expectedPosition.X, back.Vertices[0].Position.X, 1e-4f, "position X reloads");
            Assert.Close(expectedPosition.Y, back.Vertices[0].Position.Y, 1e-4f, "position Y reloads");
            Assert.Close(expectedPosition.Z, back.Vertices[0].Position.Z, 1e-4f, "position Z reloads");
            Assert.Close(1f, back.Vertices[0].Normal.Y, 1e-4f, "normal reloads");
            Assert.Close(expectedUv0.X, back.Vertices[0].TextureCoordinate.X, 1e-4f, "UV0 X reloads");
            Assert.Close(expectedUv0.Y, back.Vertices[0].TextureCoordinate.Y, 1e-4f, "UV0 Y reloads");
            Assert.Close(expectedUv1.X, back.Vertices[0].TextureCoordinateB.X, 1e-4f, "UV1 X reloads");
            Assert.Close(expectedUv1.Y, back.Vertices[0].TextureCoordinateB.Y, 1e-4f, "UV1 Y reloads");
            Assert.Close(expectedColor.X, back.Vertices[0].Color.X, 1e-4f, "color R reloads");
            Assert.Close(expectedColor.Y, back.Vertices[0].Color.Y, 1e-4f, "color G reloads");
            Assert.Close(expectedColor.Z, back.Vertices[0].Color.Z, 1e-4f, "color B reloads");
            Assert.Close(0.5f, back.Vertices[0].BlendWeights.X, 1e-4f, "skin weight X reloads");
            Assert.Close(0.5f, back.Vertices[0].BlendWeights.Y, 1e-4f, "skin weight Y reloads");
            Assert.Close(morph0.X, back.MorphTargets[0].Positions[0].X, 1e-4f, "morph delta X reloads");
            Assert.Close(morph0.Y, back.MorphTargets[0].Positions[0].Y, 1e-4f, "morph delta Y reloads");

            // Saved JSON carries the attributes that were requested.
            JsonObject root = GlbTestUtil.ParseRoot(File.ReadAllBytes(path)).AsObject();
            JsonObject savedAttributes = root["meshes"][0]["primitives"][0]["attributes"].AsObject();
            foreach (string key in new[] { "POSITION", "NORMAL", "TANGENT", "TEXCOORD_0", "TEXCOORD_1", "COLOR_0", "JOINTS_0", "WEIGHTS_0" })
                Assert.True(savedAttributes.ContainsKey(key), "saved primitive has " + key);
        }

        // ---- tangent and custom attribute preservation --------------------------------------

        private static byte[] PlantCustomAttributes(out int customAccessorIndex, out bool hasMorphTarget)
        {
            byte[] original = File.ReadAllBytes(RigPath);
            GlbTestUtil.ReadParts(original);
            JsonObject root = GlbTestUtil.ParseRoot(original).AsObject();
            JsonObject primitive = root["meshes"][0]["primitives"][0].AsObject();
            JsonObject attributes = primitive["attributes"].AsObject();
            customAccessorIndex = attributes["NORMAL"].GetValue<int>();
            attributes["_CUSTOM"] = customAccessorIndex;
            hasMorphTarget = false;
            if (primitive["targets"] is JsonArray targets && targets.Count > 0 && targets[0] is JsonObject target)
            {
                target["_MORPHCUSTOM"] = customAccessorIndex;
                hasMorphTarget = true;
            }
            return GlbTestUtil.Build(root, GlbTestUtil.ReadParts(original).BinChunk);
        }

        private static byte[] ReadAccessorBytes(byte[] glb, int accessorIndex)
        {
            JsonObject root = GlbTestUtil.ParseRoot(glb).AsObject();
            JsonObject accessor = root["accessors"][accessorIndex].AsObject();
            int count = accessor["count"].GetValue<int>();
            string type = accessor["type"].GetValue<string>();
            int components = type == "SCALAR" ? 1 : type == "VEC2" ? 2 : type == "VEC3" ? 3 : 4;
            int componentType = accessor["componentType"].GetValue<int>();
            int componentSize = componentType == 5126 || componentType == 5125 ? 4 :
                componentType == 5123 || componentType == 5122 ? 2 : 1;
            int viewIndex = accessor["bufferView"].GetValue<int>();
            JsonObject view = root["bufferViews"][viewIndex].AsObject();
            int viewOffset = view["byteOffset"]?.GetValue<int>() ?? 0;
            int accessorOffset = accessor["byteOffset"]?.GetValue<int>() ?? 0;
            int length = count * components * componentSize;
            byte[] bin = GlbTestUtil.ReadParts(glb).BinChunk;
            var result = new byte[length];
            Array.Copy(bin, viewOffset + accessorOffset, result, 0, length);
            return result;
        }

        private static void EditedPrimitiveKeepsTangentAndCustom()
        {
            byte[] planted = PlantCustomAttributes(out int customAccessor, out bool hasMorphTarget);
            byte[] originalCustomBytes = ReadAccessorBytes(planted, customAccessor);

            GltfDocument doc = GltfDocument.LoadGlb(planted, "planted");
            GltfDocumentPrimitive primitive = FirstRigPrimitive(doc);
            int vertexCount = primitive.Vertices.Length;
            GltfVertex[] vertices = (GltfVertex[])primitive.Vertices.Clone();
            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                v.Position += new Vector3(0.05f, 0f, 0f);
                v.Normal = Vector3.UnitY;
                v.Tangent = Vector3.UnitX;
                v.BiTangent = Vector3.Cross(v.Normal, v.Tangent);
                vertices[i] = v;
            }
            primitive.HasDeclaredTangents = true;
            doc.SetPrimitiveGeometry(primitive.Id, vertices, (int[])primitive.Indices.Clone(), primitive.MorphTargets);

            byte[] saved = doc.ToGlbBytes();
            JsonObject root = GlbTestUtil.ParseRoot(saved).AsObject();
            JsonObject savedPrimitive = root["meshes"][0]["primitives"][0].AsObject();
            JsonObject savedAttributes = savedPrimitive["attributes"].AsObject();

            Assert.True(savedAttributes.ContainsKey("TANGENT"), "edited primitive writes TANGENT");
            Assert.True(savedAttributes.ContainsKey("_CUSTOM"), "edited primitive keeps the custom attribute");
            Assert.Equal(customAccessor, savedAttributes["_CUSTOM"].GetValue<int>(), "custom attribute keeps its accessor");
            if (hasMorphTarget)
            {
                JsonObject savedTarget = savedPrimitive["targets"][0].AsObject();
                Assert.True(savedTarget.ContainsKey("_MORPHCUSTOM"), "edited morph target keeps its custom attribute");
                Assert.Equal(customAccessor, savedTarget["_MORPHCUSTOM"].GetValue<int>(), "custom target attribute keeps its accessor");
            }
            Assert.True(ReadAccessorBytes(saved, customAccessor).SequenceEqual(originalCustomBytes),
                "custom attribute bytes stay unchanged");

            int tangentAccessor = savedAttributes["TANGENT"].GetValue<int>();
            JsonObject tangentJson = root["accessors"][tangentAccessor].AsObject();
            Assert.Equal("VEC4", tangentJson["type"].GetValue<string>(), "TANGENT accessor is VEC4");
            byte[] tangentBytes = ReadAccessorBytes(saved, tangentAccessor);
            Assert.Close(1f, BitConverter.ToSingle(tangentBytes, 0), 1e-4f, "first tangent X");
            Assert.Close(0f, BitConverter.ToSingle(tangentBytes, 4), 1e-4f, "first tangent Y");
            Assert.Close(0f, BitConverter.ToSingle(tangentBytes, 8), 1e-4f, "first tangent Z");
            Assert.Close(1f, BitConverter.ToSingle(tangentBytes, 12), 1e-4f, "first tangent handedness");
            Assert.Equal(vertexCount * 16, tangentBytes.Length, "tangent accessor size");

            GltfDocument reloaded = GltfDocument.LoadGlb(saved, "planted-edited");
            AssertValid(reloaded, "reloaded planted edited primitive");
            Assert.True(FirstRigPrimitive(reloaded).HasDeclaredTangents, "tangent flag reloads");
            Assert.True(reloaded.ToGlbBytes().SequenceEqual(saved), "planted edit reloads and saves identically");
        }

        private static void CustomAttributeThroughCompaction()
        {
            byte[] planted = PlantCustomAttributes(out int customAccessor, out _);
            byte[] originalCustomBytes = ReadAccessorBytes(planted, customAccessor);

            GltfDocument doc = GltfDocument.LoadGlb(planted, "planted-compact");
            GltfDocumentPrimitive primitive = FirstRigPrimitive(doc);
            GltfVertex[] vertices = (GltfVertex[])primitive.Vertices.Clone();
            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                v.Position += new Vector3(0.1f, 0f, 0f);
                v.Normal = Vector3.UnitY;
                v.Tangent = Vector3.UnitX;
                v.BiTangent = Vector3.Cross(v.Normal, v.Tangent);
                vertices[i] = v;
            }
            primitive.HasDeclaredTangents = true;
            doc.SetPrimitiveGeometry(primitive.Id, vertices, (int[])primitive.Indices.Clone(), primitive.MorphTargets);

            byte[] nonCompact = doc.ToGlbBytes();
            byte[] compact = doc.ToGlbBytes(compact: true);
            Assert.True(compact.Length < nonCompact.Length, "compaction removes the replaced geometry data");

            JsonObject root = GlbTestUtil.ParseRoot(compact).AsObject();
            JsonObject savedAttributes = root["meshes"][0]["primitives"][0]["attributes"].AsObject();
            Assert.True(savedAttributes.ContainsKey("_CUSTOM"), "compaction keeps the custom attribute");
            Assert.True(savedAttributes.ContainsKey("TANGENT"), "compaction keeps TANGENT");
            int newCustomAccessor = savedAttributes["_CUSTOM"].GetValue<int>();
            Assert.True(newCustomAccessor >= 0 && newCustomAccessor < root["accessors"].AsArray().Count,
                "custom attribute points at a kept accessor");
            Assert.True(ReadAccessorBytes(compact, newCustomAccessor).SequenceEqual(originalCustomBytes),
                "custom attribute bytes survive compaction");

            GltfDocument reloaded = GltfDocument.LoadGlb(compact, "compacted-custom");
            AssertValid(reloaded, "reloaded compacted custom attribute document");
            Assert.True(reloaded.ToGlbBytes().SequenceEqual(compact), "compacted custom file reloads and saves identically");
            Assert.True(reloaded.Nodes.First(n => n.Mesh != null).Mesh.Primitives[0].HasMorphTargets,
                "morph targets survive compaction");
        }

        // ---- merge and split ------------------------------------------------------------------

        private static GltfVertex[] TriangleVertices(Vector3 offset)
        {
            return new[]
            {
                new GltfVertex { Position = offset + new Vector3(0f, 0f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One, TextureCoordinate = new Vector2(0f, 0f) },
                new GltfVertex { Position = offset + new Vector3(1f, 0f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One, TextureCoordinate = new Vector2(1f, 0f) },
                new GltfVertex { Position = offset + new Vector3(0f, 1f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One, TextureCoordinate = new Vector2(0f, 1f) }
            };
        }

        private static GltfDocumentPrimitive AddTriangle(GltfDocument doc, int meshId, int materialIndex,
            Vector3 offset, float morphDeltaX)
        {
            var morph = new GltfMorphTarget
            {
                Name = "Morph",
                Positions = new[] { new Vector3(morphDeltaX, 0f, 0f), Vector3.Zero, Vector3.Zero }
            };
            return doc.AddPrimitive(meshId, TriangleVertices(offset), new[] { 0, 1, 2 }, materialIndex,
                new List<GltfMorphTarget> { morph });
        }

        private static void MergePrimitivesRules()
        {
            GltfDocument doc = GltfDocument.CreateNew("merge");
            GltfMaterial shared = doc.AddMaterial("Shared");
            int sharedIndex = shared.MaterialIndex;
            GltfDocumentMesh meshA = doc.AddMesh("A");
            GltfDocumentMesh meshB = doc.AddMesh("B");
            GltfDocumentPrimitive p1 = AddTriangle(doc, meshA.Id, sharedIndex, new Vector3(0f, 0f, 0f), 1f);
            GltfDocumentPrimitive p2 = AddTriangle(doc, meshB.Id, sharedIndex, new Vector3(5f, 0f, 0f), 2f);
            p1.HasTexCoord0 = true;
            p2.HasVertexColors = true;

            int mergedMeshId = doc.MergePrimitives(new[] { p1.Id, p2.Id }, -1, "Merged");
            GltfDocumentMesh mergedMesh = doc.FindMesh(mergedMeshId);
            Assert.NotNull(mergedMesh, "merged mesh exists");
            Assert.Equal("Merged", mergedMesh.Name, "merged mesh name");
            Assert.Equal(1, mergedMesh.Primitives.Count, "merged mesh has one primitive");
            GltfDocumentPrimitive merged = mergedMesh.Primitives[0];
            Assert.Equal(6, merged.Vertices.Length, "merged vertex count");
            Assert.Equal(6, merged.Indices.Length, "merged index count");
            Assert.True(merged.Indices.SequenceEqual(new[] { 0, 1, 2, 3, 4, 5 }), "second index set is offset");
            Assert.True(merged.Vertices[0].Position == p1.Vertices[0].Position, "first vertex copied");
            Assert.True(merged.Vertices[3].Position == p2.Vertices[0].Position, "second primitive vertex copied");
            Assert.Equal(sharedIndex, merged.MaterialIndex, "shared material kept");
            Assert.True(merged.HasTexCoord0 && merged.HasVertexColors, "attribute flags are combined");
            Assert.True(merged.HasMorphTargets && merged.MorphTargets[0].Positions.Length == 6, "morph target combined");
            Assert.Close(1f, merged.MorphTargets[0].Positions[0].X, 1e-6f, "first morph delta");
            Assert.Close(2f, merged.MorphTargets[0].Positions[3].X, 1e-6f, "second morph delta offset");
            Assert.True(!ReferenceEquals(merged, p1) && !ReferenceEquals(merged, p2), "merged primitive is new");
            Assert.Equal(3, p1.Vertices.Length, "source primitive 1 stays intact");
            Assert.Equal(3, p2.Vertices.Length, "source primitive 2 stays intact");
            AssertValid(doc, "after MergePrimitives");

            GltfDocumentNode node = doc.AddNode("MergedNode");
            doc.AttachMesh(node.Id, mergedMeshId);
            string path = Temp("phase2-merge.glb");
            doc.SaveGlb(path);
            GltfDocument reloaded = GltfDocument.Load(path);
            AssertValid(reloaded, "reloaded merged mesh");
            GltfDocumentNode reloadedNode = reloaded.Nodes.First(n => n.Name == "MergedNode");
            Assert.NotNull(reloadedNode.Mesh, "merged mesh reloads on its node");
            GltfDocumentPrimitive back = reloadedNode.Mesh.Primitives[0];
            Assert.Equal(6, back.Vertices.Length, "merged vertex count reloads");
            Assert.Equal(3, back.Indices[3], "merged index offset reloads");
            Assert.Equal(sharedIndex, back.MaterialIndex, "merged material reloads");
            Assert.True(back.HasMorphTargets && back.MorphTargets[0].Positions.Length == 6, "merged morphs reload");
            Assert.Close(2f, back.MorphTargets[0].Positions[3].X, 1e-5f, "merged morph delta reloads");

            // Mixed materials need an explicit choice.
            GltfDocument mixed = GltfDocument.CreateNew("mixed");
            GltfMaterial matA = mixed.AddMaterial("A");
            GltfMaterial matB = mixed.AddMaterial("B");
            GltfDocumentMesh mixedMesh = mixed.AddMesh("Mixed");
            GltfDocumentPrimitive mp1 = AddTriangle(mixed, mixedMesh.Id, matA.MaterialIndex, Vector3.Zero, 0f);
            GltfDocumentPrimitive mp2 = AddTriangle(mixed, mixedMesh.Id, matB.MaterialIndex, Vector3.Zero, 0f);
            AssertThrows<InvalidOperationException>(() => mixed.MergePrimitives(new[] { mp1.Id, mp2.Id }),
                "mixed materials without an override are rejected");
            int overriddenMesh = mixed.MergePrimitives(new[] { mp1.Id, mp2.Id }, matA.MaterialIndex);
            Assert.Equal(matA.MaterialIndex, mixed.FindMesh(overriddenMesh).Primitives[0].MaterialIndex,
                "explicit material index overrides the source materials");
            AssertThrows<ArgumentException>(() => mixed.MergePrimitives(new[] { mp1.Id, mp1.Id }),
                "duplicate source primitive ids are rejected");
            AssertThrows<ArgumentException>(() => mixed.MergePrimitives(new[] { mp1.Id, mp1.Id + 999 }),
                "an unknown primitive id is rejected");
        }

        private static void SplitPrimitiveRules()
        {
            GltfDocument doc = GltfDocument.CreateNew("split");
            GltfDocumentNode node = doc.AddNode("Root");
            GltfDocumentMesh mesh = doc.AddMesh("Quad");
            GltfMaterial matA = doc.AddMaterial("A");
            GltfMaterial matB = doc.AddMaterial("B");

            var vertices = new[]
            {
                new GltfVertex { Position = new Vector3(-1f, -1f, 0f), Normal = Vector3.UnitZ, Color = new Vector4(1f, 0f, 0f, 1f), TextureCoordinate = new Vector2(0f, 0f), Tangent = Vector3.UnitX, BiTangent = Vector3.UnitY },
                new GltfVertex { Position = new Vector3(1f, -1f, 0f), Normal = Vector3.UnitZ, Color = new Vector4(0f, 1f, 0f, 1f), TextureCoordinate = new Vector2(1f, 0f), Tangent = Vector3.UnitX, BiTangent = Vector3.UnitY },
                new GltfVertex { Position = new Vector3(1f, 1f, 0f), Normal = Vector3.UnitZ, Color = new Vector4(0f, 0f, 1f, 1f), TextureCoordinate = new Vector2(1f, 1f), Tangent = Vector3.UnitX, BiTangent = Vector3.UnitY },
                new GltfVertex { Position = new Vector3(-1f, 1f, 0f), Normal = Vector3.UnitZ, Color = new Vector4(1f, 1f, 0f, 1f), TextureCoordinate = new Vector2(0f, 1f), Tangent = Vector3.UnitX, BiTangent = Vector3.UnitY }
            };
            var deltas = new[]
            {
                new Vector3(1f, 0f, 0f), new Vector3(2f, 0f, 0f), new Vector3(3f, 0f, 0f), new Vector3(4f, 0f, 0f)
            };
            GltfDocumentPrimitive primitive = doc.AddPrimitive(mesh.Id, vertices, new[] { 0, 1, 2, 0, 2, 3 },
                matA.MaterialIndex, new List<GltfMorphTarget> { new GltfMorphTarget { Name = "Morph", Positions = deltas } });
            primitive.HasTexCoord0 = true;
            primitive.HasVertexColors = true;
            primitive.HasDeclaredTangents = true;
            doc.AttachMesh(node.Id, mesh.Id);

            AssertThrows<ArgumentOutOfRangeException>(() => doc.SplitPrimitive(primitive.Id, new[] { 2 }),
                "an out-of-range triangle is rejected");
            AssertThrows<ArgumentException>(() => doc.SplitPrimitive(primitive.Id, new[] { 0, 0 }),
                "a duplicate triangle is rejected");
            AssertThrows<ArgumentException>(() => doc.SplitPrimitive(primitive.Id, Array.Empty<int>()),
                "an empty selection is rejected");
            AssertThrows<ArgumentException>(() => doc.SplitPrimitive(primitive.Id, new[] { 0, 1 }),
                "splitting off every triangle is rejected");

            GltfDocumentPrimitive added = doc.SplitPrimitive(primitive.Id, new[] { 0 }, matB.MaterialIndex);
            Assert.Equal(2, mesh.Primitives.Count, "mesh has two primitives after split");
            Assert.True(ReferenceEquals(mesh.Primitives[0], primitive), "source primitive stays first");
            Assert.True(ReferenceEquals(mesh.Primitives[1], added), "new primitive appended");
            Assert.Equal(matA.MaterialIndex, primitive.MaterialIndex, "source keeps its material");
            Assert.Equal(matB.MaterialIndex, added.MaterialIndex, "split primitive uses the override material");
            Assert.Equal(1, primitive.Indices.Length / 3, "source keeps one triangle");
            Assert.Equal(1, added.Indices.Length / 3, "new primitive gets one triangle");
            Assert.Equal(3, primitive.Vertices.Length, "source vertices compacted");
            Assert.Equal(3, added.Vertices.Length, "new vertices compacted");
            Assert.Equal(3, primitive.MorphTargets[0].Positions.Length, "source morphs compacted");
            Assert.Equal(3, added.MorphTargets[0].Positions.Length, "new morphs compacted");
            Assert.True(added.MorphTargets[0].Positions.Select(p => p.X).SequenceEqual(new[] { 1f, 2f, 3f }),
                "selected triangle keeps its morph deltas");
            Assert.True(primitive.MorphTargets[0].Positions.Select(p => p.X).SequenceEqual(new[] { 1f, 3f, 4f }),
                "remaining triangle vertices are compacted with their deltas");
            Assert.True(primitive.Vertices[1].Color == vertices[2].Color, "remaining vertex data follows the compacted order");
            Assert.True(added.HasTexCoord0 && added.HasVertexColors && added.HasDeclaredTangents,
                "attribute flags copied to the split primitive");
            AssertValid(doc, "after SplitPrimitive");

            string path = Temp("phase2-split.glb");
            doc.SaveGlb(path);
            GltfDocument reloaded = GltfDocument.Load(path);
            AssertValid(reloaded, "reloaded split mesh");
            GltfDocumentNode reloadedNode = reloaded.Nodes.First(n => n.Name == "Root");
            Assert.NotNull(reloadedNode.Mesh, "split mesh reloads");
            Assert.Equal(2, reloadedNode.Mesh.Primitives.Count, "two primitives reload");
            Assert.Equal(3, reloadedNode.Mesh.Primitives[0].Vertices.Length, "remaining primitive vertices reload");
            Assert.Equal(3, reloadedNode.Mesh.Primitives[1].Vertices.Length, "split primitive vertices reload");
            Assert.Equal(matA.MaterialIndex, reloadedNode.Mesh.Primitives[0].MaterialIndex, "remaining material reloads");
            Assert.Equal(matB.MaterialIndex, reloadedNode.Mesh.Primitives[1].MaterialIndex, "split material reloads");
            Assert.True(reloadedNode.Mesh.Primitives[1].MorphTargets[0].Positions.Select(p => p.X).SequenceEqual(new[] { 1f, 2f, 3f }),
                "split morph deltas reload");
            Assert.True(reloadedNode.Mesh.Primitives[1].HasTexCoord0 && reloadedNode.Mesh.Primitives[1].HasVertexColors &&
                        reloadedNode.Mesh.Primitives[1].HasDeclaredTangents,
                "split attribute flags reload");
        }

        // ---- compaction -----------------------------------------------------------------------

        private static void AssertBuffersInsideBin(byte[] glb, string label)
        {
            JsonObject root = GlbTestUtil.ParseRoot(glb).AsObject();
            byte[] bin = GlbTestUtil.ReadParts(glb).BinChunk ?? Array.Empty<byte>();
            int bufferLength = root["buffers"]?.AsArray()[0]?["byteLength"]?.GetValue<int>() ?? 0;
            Assert.True(bufferLength <= bin.Length, label + ": buffer byteLength fits the BIN chunk");
            if (root["bufferViews"] is JsonArray views)
            {
                for (int i = 0; i < views.Count; i++)
                {
                    JsonObject view = views[i].AsObject();
                    int offset = view["byteOffset"]?.GetValue<int>() ?? 0;
                    int length = view["byteLength"]?.GetValue<int>() ?? 0;
                    Assert.True(offset >= 0 && length >= 0 && (long)offset + length <= bufferLength,
                        $"{label}: bufferView {i} fits the buffer ({offset}+{length} <= {bufferLength})");
                }
            }
        }

        private static void EditAndSaveRound(GltfDocument doc, float deltaX)
        {
            GltfDocumentPrimitive primitive = FirstRigPrimitive(doc);
            GltfVertex[] vertices = (GltfVertex[])primitive.Vertices.Clone();
            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                v.Position += new Vector3(deltaX, 0f, 0f);
                vertices[i] = v;
            }
            doc.SetPrimitiveGeometry(primitive.Id, vertices, primitive.Indices, primitive.MorphTargets);
        }

        private static void CompactionRepeatedEdits()
        {
            byte[] original = File.ReadAllBytes(RigPath);
            GltfDocument unedited = GltfDocument.Load(RigPath);
            Assert.True(unedited.ToGlbBytes(compact: true).SequenceEqual(original),
                "a compact save of an unedited document keeps the original bytes");

            float startX = FirstRigPrimitive(GltfDocument.Load(RigPath)).Vertices[0].Position.X;

            GltfDocument doc = GltfDocument.LoadGlb(original, "compact-rounds");
            byte[] lastCompact = null;
            int firstCompactLength = 0;
            for (int round = 0; round < 5; round++)
            {
                EditAndSaveRound(doc, 0.25f);
                lastCompact = doc.ToGlbBytes(compact: true);
                AssertBuffersInsideBin(lastCompact, "compacted round " + round);
                doc = GltfDocument.LoadGlb(lastCompact, "compact-round-" + round);
                AssertValid(doc, "reloaded compacted round " + round);
                if (round == 0)
                {
                    firstCompactLength = lastCompact.Length;
                    Assert.Equal(1, doc.Model.Skins.Count, "skin survives compaction");
                    Assert.True(doc.Model.Animations.Count > 0 && doc.Model.Animations[0].Sample(0f, false) != null,
                        "animations survive compaction");
                }
                Assert.True(doc.ToGlbBytes().SequenceEqual(lastCompact),
                    $"round {round}: compacted file reloads and saves identically");
                GltfDocumentPrimitive check = FirstRigPrimitive(doc);
                Assert.Close(startX + 0.25f * (round + 1), check.Vertices[0].Position.X, 1e-3f,
                    $"round {round}: edited position survives compaction");
                Assert.True(check.HasMorphTargets && check.HasSkinAttributes,
                    $"round {round}: morph and skin data survive compaction");
            }

            Assert.True(lastCompact.Length <= firstCompactLength + 256,
                $"compacted file stays bounded across repeated edits ({firstCompactLength} then {lastCompact.Length})");

            // Non-compact saves keep the old data and grow each round.
            GltfDocument growing = GltfDocument.LoadGlb(original, "noncompact-rounds");
            byte[] lastNonCompact = null;
            for (int round = 0; round < 5; round++)
            {
                EditAndSaveRound(growing, 0.25f);
                lastNonCompact = growing.ToGlbBytes();
                growing = GltfDocument.LoadGlb(lastNonCompact, "noncompact-round-" + round);
            }
            Assert.True(lastCompact.Length < lastNonCompact.Length,
                $"compaction keeps the file smaller than repeated non-compact saves ({lastCompact.Length} < {lastNonCompact.Length})");
        }

        private static void CompactionUnsupported()
        {
            byte[] original = File.ReadAllBytes(RigPath);
            JsonObject root = GlbTestUtil.ParseRoot(original).AsObject();
            root["accessors"][0].AsObject()["sparse"] = new JsonObject { ["count"] = 0 };
            byte[] sparseGlb = GlbTestUtil.Build(root, GlbTestUtil.ReadParts(original).BinChunk);

            GltfDocument doc = GltfDocument.LoadGlb(sparseGlb, "sparse");
            doc.Nodes[0].Name = "SparseChanged";

            bool threw = false;
            string message = null;
            try { doc.ToGlbBytes(compact: true); }
            catch (NotSupportedException ex)
            {
                threw = true;
                message = ex.Message;
            }
            Assert.True(threw, "compaction refuses sparse accessors");
            Assert.True(message != null && message.Contains("sparse"), "error names sparse accessors: " + message);

            byte[] nonCompact = doc.ToGlbBytes();
            Assert.True(nonCompact.Length > 0, "a normal save still works for the sparse document");
        }
    }
}
