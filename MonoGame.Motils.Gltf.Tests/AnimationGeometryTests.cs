using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Matrix = System.Numerics.Matrix4x4;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;
using Quaternion = System.Numerics.Quaternion;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 7 tests: Core geometry edit helpers, Core animation edit helpers, save and
    // reload of edited or added clips, and the Runtime clip list update. CPU only.
    internal static class AnimationGeometryTests
    {
        private static string _tempDir;

        public static void RunAll(string root, string[] models, string tempDir)
        {
            _tempDir = tempDir;
            Console.WriteLine();
            Console.WriteLine("Phase 7 animation and geometry helper tests (CPU only, no GPU):");

            Harness.Run("Geometry_Bounds_MinMaxSizeCenter", GeometryBounds);
            Harness.Run("Geometry_ApplyTransform_VerticesNormalsTangentsMorphs", GeometryApplyTransform);
            Harness.Run("Geometry_RecalculateNormals_AreaWeighted", GeometryNormals);
            Harness.Run("Geometry_RecalculateTangents_UVFrame", GeometryTangents);
            Harness.Run("Geometry_RemoveUnusedVertices_CompactsMorphs", GeometryRemoveUnused);
            Harness.Run("Geometry_DocumentWrappers_UpdateModelView", GeometryDocumentWrappers);
            Harness.Run("Animation_AddChannel_InsertKeys_Sample", AnimationInsertSample);
            Harness.Run("Animation_Interpolation_Rotation_Weights_Pointers", AnimationKindsAndInterpolation);
            Harness.Run("Animation_RemoveKey_SetTime_SetValue", AnimationKeyEdits);
            Harness.Run("Animation_Document_AddRemoveClip", AnimationDocumentClips);
            Harness.Run("Animation_Save_NewClip_RoundTrips", AnimationSaveNewClip);
            Harness.Run("Animation_Save_PointerChannel_RoundTrips", AnimationSavePointer);
            Harness.Run("Animation_Save_EditedClip_KeepsUntouchedClips", () => AnimationSaveEditedClip(root, models, tempDir));
            Harness.Run("Runtime_UpdateAnimations_RebuildsClips", RuntimeUpdateAnimations);
            Harness.Run("Geometry_Tangent_LoaderUsesDeclaredValues", GeometryDeclaredTangentsLoad);
            Harness.Run("Geometry_RecalculateNormals_UpdatesMorphNormals", GeometryNormalsMorphDeltas);
            Harness.Run("Animation_CubicScalarAndUvTangents_SampleAndRoundTrip", AnimationCubicTangents);
            Harness.Run("Runtime_PerClipLoopModes", RuntimePerClipLoopModes);
            Harness.Run("Runtime_CrossFadeBlendsPoses", RuntimeCrossFadePose);
            Harness.Run("Runtime_AnimationEventsFire", RuntimeAnimationEvents);
        }

        // ---- geometry ----------------------------------------------------------------------

        private static GltfVertex V(float x, float y, float z, float u = 0f, float v = 0f)
        {
            return new GltfVertex
            {
                Position = new Vector3(x, y, z),
                Normal = new Vector3(0f, 0f, 1f),
                TextureCoordinate = new System.Numerics.Vector2(u, v)
            };
        }

        private static GltfDocumentPrimitive QuadPrimitive()
        {
            return new GltfDocumentPrimitive
            {
                Vertices = new[]
                {
                    V(-1f, -1f, 0f, 0f, 0f),
                    V(1f, -1f, 0f, 1f, 0f),
                    V(1f, 1f, 0f, 1f, 1f),
                    V(-1f, 1f, 0f, 0f, 1f)
                },
                Indices = new[] { 0, 1, 2, 0, 2, 3 },
                HasDeclaredNormals = true,
                HasTexCoord0 = true
            };
        }

        private static void GeometryBounds()
        {
            var primitive = new GltfDocumentPrimitive
            {
                Vertices = new[] { V(-1f, -2f, -3f), V(4f, 5f, 6f), V(0f, 0f, 0f) },
                Indices = new[] { 0, 1, 2 }
            };

            GltfBounds bounds = GltfGeometryEdit.Bounds(primitive);
            Assert.True(!bounds.IsEmpty, "bounds not empty");
            Assert.True(bounds.Min == new Vector3(-1f, -2f, -3f), "bounds min");
            Assert.True(bounds.Max == new Vector3(4f, 5f, 6f), "bounds max");
            Assert.True(bounds.Size == new Vector3(5f, 7f, 9f), "bounds size");
            Assert.True(bounds.Center == new Vector3(1.5f, 1.5f, 1.5f), "bounds center");

            var empty = new GltfDocumentPrimitive { Vertices = Array.Empty<GltfVertex>() };
            Assert.True(GltfGeometryEdit.Bounds(empty).IsEmpty, "empty primitive bounds are empty");
        }

        private static void GeometryApplyTransform()
        {
            var primitive = QuadPrimitive();
            primitive.MorphTargets = new List<GltfMorphTarget>
            {
                new GltfMorphTarget
                {
                    Positions = new[] { new Vector3(1f, 0f, 0f) },
                    Normals = new[] { new Vector3(1f, 0f, 0f) }
                }
            };
            primitive.Vertices[0].Normal = new Vector3(1f, 0f, 0f);
            primitive.Vertices[0].Tangent = new Vector3(0f, 0f, 1f);
            primitive.Vertices[0].BiTangent = new Vector3(0f, 1f, 0f);

            // Quarter turn about Z, then move up by 3.
            Matrix rotate = Matrix.CreateRotationZ(MathF.PI / 2f);
            Matrix transform = rotate * Matrix.CreateTranslation(0f, 3f, 0f);
            GltfGeometryEdit.ApplyTransform(primitive, transform);

            GltfVertex v = primitive.Vertices[0];
            AssertClose(v.Position.X, 1f, 1e-4f, "position X (-1, -1) rotated to (1, -1)");
            AssertClose(v.Position.Y, 2f, 1e-4f, "position Y moved up by 3");
            AssertClose(v.Position.Z, 0f, 1e-4f, "position Z");
            AssertClose(v.Normal.X, 0f, 1e-4f, "normal X rotated");
            AssertClose(v.Normal.Y, 1f, 1e-4f, "normal Y rotated");
            AssertClose(v.Tangent.Z, 1f, 1e-4f, "tangent Z unchanged");
            AssertClose(v.BiTangent.X, -1f, 1e-4f, "bitangent rotated to -X");
            Assert.True(primitive.IsEdited, "primitive marked edited");

            GltfMorphTarget target = primitive.MorphTargets[0];
            AssertClose(target.Positions[0].X, 0f, 1e-4f, "morph position X rotated");
            AssertClose(target.Positions[0].Y, 4f, 1e-4f, "morph position Y rotated and moved");
            AssertClose(target.Normals[0].Y, 1f, 1e-4f, "morph normal rotated");

            // Non-uniform scale keeps normals perpendicular: scale X by 2 on a 45 degree normal.
            var scaled = new GltfDocumentPrimitive
            {
                Vertices = new[] { V(1f, 0f, 0f), V(0f, 1f, 0f), V(0f, 0f, 1f) },
                Indices = new[] { 0, 1, 2 }
            };
            scaled.Vertices[0].Normal = Vector3.Normalize(new Vector3(1f, 1f, 0f));
            GltfGeometryEdit.ApplyTransform(scaled, Matrix.CreateScale(2f, 1f, 1f));
            Vector3 n = scaled.Vertices[0].Normal;
            AssertClose(n.X, 1f / MathF.Sqrt(5f), 1e-4f, "inverse transpose normal X");
            AssertClose(n.Y, 2f / MathF.Sqrt(5f), 1e-4f, "inverse transpose normal Y");

            bool threw = false;
            try { GltfGeometryEdit.ApplyTransform(QuadPrimitive(), new Matrix()); }
            catch (ArgumentException) { threw = true; }
            Assert.True(threw, "singular matrix is rejected");
        }

        private static void AssertClose(float actual, float expected, float tolerance, string message)
        {
            Assert.Close(expected, actual, tolerance, message);
        }

        private static void GeometryNormals()
        {
            // Two triangles sharing vertex 0, at right angles, equal area.
            var primitive = new GltfDocumentPrimitive
            {
                Vertices = new[]
                {
                    V(0f, 0f, 0f), V(1f, 0f, 0f), V(0f, 1f, 0f), V(0f, 0f, 1f), V(5f, 5f, 5f)
                },
                Indices = new[] { 0, 1, 2, 0, 3, 1 }
            };
            primitive.Vertices[1].Normal = Vector3.Zero;

            GltfGeometryEdit.RecalculateNormals(primitive);

            Vector3 n0 = primitive.Vertices[0].Normal;
            float expected = 1f / MathF.Sqrt(2f);
            AssertClose(n0.X, 0f, 1e-4f, "vertex 0 normal X");
            AssertClose(n0.Y, expected, 1e-4f, "vertex 0 normal Y");
            AssertClose(n0.Z, expected, 1e-4f, "vertex 0 normal Z");
            AssertClose(primitive.Vertices[1].Normal.Y, expected, 1e-4f, "vertex 1 shares both faces: Y");
            AssertClose(primitive.Vertices[1].Normal.Z, expected, 1e-4f, "vertex 1 shares both faces: Z");
            AssertClose(primitive.Vertices[2].Normal.Z, 1f, 1e-4f, "vertex 2 normal");
            AssertClose(primitive.Vertices[3].Normal.Y, 1f, 1e-4f, "vertex 3 normal");
            Assert.True(primitive.Vertices[4].Normal.Length() < 1e-6f, "unused vertex has zero normal");
            Assert.True(primitive.HasDeclaredNormals, "normals marked present");
            Assert.True(primitive.IsEdited, "primitive marked edited");
        }

        private static void GeometryTangents()
        {
            GltfDocumentPrimitive primitive = QuadPrimitive();
            GltfGeometryEdit.RecalculateTangents(primitive);

            foreach (GltfVertex v in primitive.Vertices)
            {
                AssertClose(v.Tangent.X, 1f, 1e-4f, "tangent follows +U (+X)");
                AssertClose(v.Tangent.Y, 0f, 1e-4f, "tangent Y");
                AssertClose(v.BiTangent.Y, 1f, 1e-4f, "bitangent follows +V (+Y)");
                AssertClose(v.BiTangent.X, 0f, 1e-4f, "bitangent X");
                AssertClose(1f, v.Tangent.Length(), 1e-4f, "unit tangent");
                AssertClose(1f, v.BiTangent.Length(), 1e-4f, "unit bitangent");
            }
            Assert.True(primitive.HasDeclaredTangents, "tangents marked present");

            // Zero normals still give a perpendicular, unit-length frame.
            GltfDocumentPrimitive noNormals = QuadPrimitive();
            for (int i = 0; i < noNormals.Vertices.Length; i++)
            {
                GltfVertex v = noNormals.Vertices[i];
                v.Normal = Vector3.Zero;
                noNormals.Vertices[i] = v;
            }
            GltfGeometryEdit.RecalculateTangents(noNormals);
            foreach (GltfVertex v in noNormals.Vertices)
            {
                AssertClose(1f, v.Tangent.Length(), 1e-4f, "fallback unit tangent");
                Assert.True(MathF.Abs(Vector3.Dot(v.Tangent, v.BiTangent)) < 1e-4f,
                    "fallback tangent and bitangent are perpendicular");
            }
        }

        private static void GeometryRemoveUnused()
        {
            var primitive = QuadPrimitive();
            var five = primitive.Vertices.ToList();
            five.Add(V(9f, 9f, 9f));
            primitive.Vertices = five.ToArray();
            primitive.MorphTargets = new List<GltfMorphTarget>
            {
                new GltfMorphTarget
                {
                    Positions = new[]
                    {
                        new Vector3(0.1f, 0f, 0f), new Vector3(0.2f, 0f, 0f), new Vector3(0.3f, 0f, 0f),
                        new Vector3(0.4f, 0f, 0f), new Vector3(9f, 0f, 0f)
                    },
                    Normals = new[]
                    {
                        new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f),
                        new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 0f)
                    }
                }
            };

            bool removed = GltfGeometryEdit.RemoveUnusedVertices(primitive);
            Assert.True(removed, "unused vertex removed");
            Assert.Equal(4, primitive.Vertices.Length, "four vertices kept");
            Assert.Equal(6, primitive.Indices.Length, "indices kept");
            Assert.Equal(4, primitive.MorphTargets[0].Positions.Length, "morph positions follow");
            Assert.Equal(4, primitive.MorphTargets[0].Normals.Length, "morph normals follow");
            Assert.True(primitive.MorphTargets[0].Positions[3] == new Vector3(0.4f, 0f, 0f),
                "morph values keep their vertex order");
            Assert.True(!GltfGeometryEdit.RemoveUnusedVertices(primitive), "second pass changes nothing");
        }

        private static void GeometryDocumentWrappers()
        {
            GltfDocument doc = NewQuadDocument("geo", out GltfDocumentNode node, out GltfDocumentPrimitive primitive);

            // Add one unused vertex through the shared primitive, then refresh the view.
            var vertices = primitive.Vertices.ToList();
            vertices.Add(V(9f, 9f, 9f));
            primitive.Vertices = vertices.ToArray();
            primitive.MorphTargets[0].Positions = new Vector3[5];
            primitive.MorphTargets[0].Normals = new Vector3[5];
            primitive.MarkEdited();
            doc.Refresh();

            doc.TransformPrimitive(primitive.Id, Matrix.CreateTranslation(1f, 2f, 3f));
            GltfBounds bounds = doc.ComputePrimitiveBounds(primitive.Id);
            Assert.True(bounds.Min == new Vector3(0f, 1f, 3f), "transformed bounds min");
            Assert.True(bounds.Max == new Vector3(10f, 11f, 12f), "transformed bounds max includes the unused vertex");
            Assert.True(doc.Model.Meshes[0].Vertices[0].Position == new Vector3(0f, 1f, 3f),
                "document refresh rebuilt the model view");

            doc.RecalculatePrimitiveNormals(primitive.Id);
            AssertClose(primitive.Vertices[0].Normal.Z, 1f, 1e-4f, "normals moved to +Z");

            doc.RecalculatePrimitiveTangents(primitive.Id);
            AssertClose(primitive.Vertices[0].Tangent.X, 1f, 1e-4f, "tangents follow +U");

            int removed = doc.RemoveUnusedPrimitiveVertices(primitive.Id);
            Assert.Equal(1, removed, "one unused vertex removed");
            Assert.Equal(4, primitive.Vertices.Length, "four vertices remain");
            Assert.Equal(4, doc.Model.Meshes[0].Vertices.Length, "model view follows vertex removal");
            Assert.Equal(0, doc.RemoveUnusedPrimitiveVertices(primitive.Id), "second pass removes nothing");
            Assert.Equal(0, doc.Validate().Count, "document still validates");
            _ = node;
        }

        // ---- animation ---------------------------------------------------------------------

        private static GltfPoseEntry FindEntry(GltfAnimation animation, float time, string path)
        {
            GltfPose pose = animation.Sample(time, false);
            return pose.Entries.FirstOrDefault(e => e.Kind == GltfPoseEntryKind.NodeTransform && e.Path == path);
        }

        private static void AnimationInsertSample()
        {
            var animation = new GltfAnimation { Name = "Move" };
            GltfAnimationChannel channel = GltfAnimationEdit.AddChannel(animation, 0, "translation");
            Assert.True(animation.IsEdited, "adding a channel marks the clip edited");

            int second = GltfAnimationEdit.InsertKey(animation, channel, 1f, new Vector3(1f, 0f, 0f));
            Assert.Equal(0, second, "first key goes to index 0");
            int first = GltfAnimationEdit.InsertKey(animation, channel, 0f, new Vector3(0f, 0f, 0f));
            Assert.Equal(0, first, "earlier time sorts before the existing key");
            Assert.Equal(2, channel.KeyframeTimes.Count, "two keys");
            AssertClose(channel.KeyframeTimes[0], 0f, 1e-5f, "time 0 first");
            AssertClose(channel.KeyframeTimes[1], 1f, 1e-5f, "time 1 second");

            GltfPoseEntry middle = FindEntry(animation, 0.5f, "translation");
            Assert.NotNull(middle, "sampled translation entry");
            AssertClose(middle.Vector.X, 0.5f, 1e-4f, "half way X");

            int last = GltfAnimationEdit.InsertKey(animation, channel, 2f, new Vector3(0f, 0f, 2f));
            Assert.Equal(2, last, "later key appends");
            GltfPoseEntry between = FindEntry(animation, 1.5f, "translation");
            AssertClose(between.Vector.X, 0.5f, 1e-4f, "between keys X");
            AssertClose(between.Vector.Z, 1f, 1e-4f, "between keys Z");

            GltfAnimationEdit.RecalculateTiming(animation);
            AssertClose(animation.StartTime, 0f, 1e-5f, "start time");
            AssertClose(animation.Duration, 2f, 1e-5f, "duration");
        }

        private static void AnimationKindsAndInterpolation()
        {
            var animation = new GltfAnimation { Name = "Kinds" };

            GltfAnimationChannel rotation = GltfAnimationEdit.AddChannel(animation, 1, "rotation");
            GltfAnimationEdit.InsertKey(animation, rotation, 0f, Quaternion.Identity);
            GltfAnimationEdit.InsertKey(animation, rotation, 1f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f));
            AssertClose(rotation.QuaternionKeyframes.Count, 2f, 0.01f, "two rotation keys");
            AssertClose(rotation.KeyframeTimes.Count, 2f, 0.01f, "two rotation times");

            GltfAnimationEdit.SetInterpolation(animation, rotation, GltfAnimationEdit.Step);
            GltfPoseEntry step = FindEntry(animation, 0.5f, "rotation");
            Assert.True(MathF.Abs(step.Rotation.W) > 0.999f, "STEP holds the first rotation");

            GltfAnimationEdit.SetInterpolation(animation, rotation, GltfAnimationEdit.CubicSpline);
            GltfPoseEntry cubic = FindEntry(animation, 0.5f, "rotation");
            Assert.NotNull(cubic, "cubic rotation samples");

            GltfAnimationChannel scale = GltfAnimationEdit.AddChannel(animation, 1, "scale", GltfAnimationEdit.CubicSpline);
            GltfAnimationEdit.InsertKey(animation, scale, 0f, new Vector3(1f, 1f, 1f));
            GltfAnimationEdit.InsertKey(animation, scale, 1f, new Vector3(2f, 2f, 2f));
            Assert.Equal(2, scale.InTangents.Count, "cubic tangent list follows keys");
            Assert.Equal(2, scale.OutTangents.Count, "cubic out tangent list follows keys");

            GltfAnimationChannel weights = GltfAnimationEdit.AddChannel(animation, 1, "weights");
            GltfAnimationEdit.InsertKey(animation, weights, 0f, new[] { 0f, 0f });
            GltfAnimationEdit.InsertKey(animation, weights, 1f, new[] { 1f, 0.5f });
            bool widthThrew = false;
            try { GltfAnimationEdit.InsertKey(animation, weights, 2f, new[] { 1f }); }
            catch (ArgumentException) { widthThrew = true; }
            Assert.True(widthThrew, "wrong morph weight width is rejected");
            GltfPose pose = animation.Sample(0.5f, false);
            GltfPoseEntry weightsEntry = pose.Entries.FirstOrDefault(e => e.Kind == GltfPoseEntryKind.MorphWeights);
            Assert.NotNull(weightsEntry, "weights entry sampled");
            AssertClose(weightsEntry.Weights[0], 0.5f, 1e-4f, "weights key 0 half way");
            AssertClose(weightsEntry.Weights[1], 0.25f, 1e-4f, "weights key 1 half way");

            // Pointer channels: visibility scalar, colour Vector4, UV Vector3 stored as Vector2.
            var visibility = new GltfAnimationChannel
            {
                Pointer = "/nodes/0/extensions/KHR_node_visibility/visible",
                PointerIsVisibility = true,
                PointerNodeIndex = 0,
                Interpolation = GltfAnimationEdit.Step
            };
            animation.Channels.Add(visibility);
            GltfAnimationEdit.InsertKey(animation, visibility, 0f, 0f);
            GltfAnimationEdit.InsertKey(animation, visibility, 1f, 1f);
            Assert.Equal(2, visibility.ScalarKeyframes.Count, "scalar pointer keys");

            var color = new GltfAnimationChannel
            {
                Pointer = "/materials/0/pbrMetallicRoughness/baseColorFactor",
                PointerMaterial = 0,
                ColorComponents = 4
            };
            animation.Channels.Add(color);
            GltfAnimationEdit.InsertKey(animation, color, 0f, new Vector4(1f, 0f, 0f, 1f));
            AssertClose(color.ColorKeyframes[0].X, 1f, 1e-5f, "colour pointer key");

            var uv = new GltfAnimationChannel
            {
                Pointer = "/materials/0/pbrMetallicRoughness/baseColorTexture/extensions/KHR_texture_transform/offset",
                PointerMaterial = 0,
                PointerIsUvTransform = true,
                PointerUvComponent = 0
            };
            animation.Channels.Add(uv);
            GltfAnimationEdit.InsertKey(animation, uv, 0f, new Vector3(0.25f, 0.5f, 0f));
            AssertClose(uv.UvKeyframes[0].X, 0.25f, 1e-5f, "UV pointer X");
            AssertClose(uv.UvKeyframes[0].Y, 0.5f, 1e-5f, "UV pointer Y");

            bool bad = false;
            try { GltfAnimationEdit.SetInterpolation(animation, rotation, "BEZIER"); }
            catch (ArgumentException) { bad = true; }
            Assert.True(bad, "unknown interpolation is rejected");

            bool wrongPath = false;
            try { GltfAnimationEdit.AddChannel(animation, 0, "morph"); }
            catch (ArgumentException) { wrongPath = true; }
            Assert.True(wrongPath, "unknown node path is rejected");
        }

        private static void AnimationKeyEdits()
        {
            var animation = new GltfAnimation { Name = "Edit" };
            GltfAnimationChannel channel = GltfAnimationEdit.AddChannel(animation, 0, "translation");
            GltfAnimationEdit.InsertKey(animation, channel, 0f, new Vector3(0f, 0f, 0f));
            GltfAnimationEdit.InsertKey(animation, channel, 1f, new Vector3(1f, 0f, 0f));
            GltfAnimationEdit.InsertKey(animation, channel, 2f, new Vector3(2f, 0f, 0f));

            Assert.True(GltfAnimationEdit.SetKeyTime(animation, channel, 2, -1f), "move last key to the front");
            AssertClose(channel.KeyframeTimes[0], -1f, 1e-5f, "time sorted front");
            AssertClose(channel.KeyframeTimes[1], 0f, 1e-5f, "time sorted middle");
            AssertClose(channel.KeyframeTimes[2], 1f, 1e-5f, "time sorted end");
            Assert.True(channel.VectorKeyframes[0] == new Vector3(2f, 0f, 0f), "value followed its time");

            Assert.True(GltfAnimationEdit.SetKeyValue(animation, channel, 1, new Vector3(0f, 5f, 0f)), "set key value");
            Assert.True(channel.VectorKeyframes[1] == new Vector3(0f, 5f, 0f), "value replaced");

            Assert.True(GltfAnimationEdit.RemoveKey(animation, channel, 1), "remove middle key");
            Assert.Equal(2, channel.KeyframeTimes.Count, "two keys remain");
            Assert.True(!GltfAnimationEdit.RemoveKey(animation, channel, 9), "out of range remove returns false");
            Assert.True(!GltfAnimationEdit.SetKeyTime(animation, channel, -1, 0f), "out of range set time returns false");

            GltfAnimationChannel rotation = GltfAnimationEdit.AddChannel(animation, 0, "rotation");
            GltfAnimationEdit.InsertKey(animation, rotation, 0f, Quaternion.Identity);
            GltfAnimationEdit.InsertKey(animation, rotation, 1f, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f));
            Assert.True(GltfAnimationEdit.SetKeyValue(animation, rotation, 1, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1f)),
                "set rotation value");
            AssertClose(rotation.QuaternionKeyframes[1].X, MathF.Sin(0.5f), 1e-4f, "rotation value replaced");

            bool threw = false;
            try { GltfAnimationEdit.InsertKey(animation, rotation, 2f, new Vector3(1f, 0f, 0f)); }
            catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "wrong key type for a rotation channel is rejected");

            Assert.True(GltfAnimationEdit.RemoveChannel(animation, channel), "remove channel");
            Assert.Equal(1, animation.Channels.Count, "one channel remains");
            Assert.True(!GltfAnimationEdit.RemoveChannel(animation, channel), "second remove returns false");
        }

        private static void AnimationDocumentClips()
        {
            GltfDocument doc = GltfDocument.CreateNew("clips");
            doc.AddNode("Root");

            GltfAnimation first = doc.AddAnimation("Walk");
            Assert.True(first.IsAdded && first.IsEdited, "new clip is added and edited");
            GltfAnimationChannel channel = GltfAnimationEdit.AddChannel(first, 0, "translation");
            GltfAnimationEdit.InsertKey(first, channel, 0f, new Vector3(0f, 0f, 0f));
            GltfAnimationEdit.InsertKey(first, channel, 1f, new Vector3(0f, 0f, 1f));
            Assert.Equal(1, doc.Animations.Count, "one clip in the document");

            GltfAnimation second = doc.AddAnimation("Idle");
            Assert.Equal(2, doc.Animations.Count, "two clips in the document");
            Assert.True(doc.RemoveAnimation(second), "remove clip");
            Assert.Equal(1, doc.Animations.Count, "one clip remains");
            Assert.True(!doc.RemoveAnimation(second), "second remove returns false");
        }

        private static GltfDocument NewQuadDocument(string name, out GltfDocumentNode node, out GltfDocumentPrimitive primitive)
        {
            GltfDocument doc = GltfDocument.CreateNew(name);
            node = doc.AddNode("Root");
            GltfDocumentMesh mesh = doc.AddMesh("Quad");
            var vertices = new[]
            {
                V(-1f, -1f, 0f, 0f, 0f), V(1f, -1f, 0f, 1f, 0f),
                V(1f, 1f, 0f, 1f, 1f), V(-1f, 1f, 0f, 0f, 1f)
            };
            primitive = doc.AddPrimitive(mesh.Id, vertices, new[] { 0, 1, 2, 0, 2, 3 },
                -1, new List<GltfMorphTarget> { new GltfMorphTarget { Name = "up", Positions = new Vector3[4], Normals = new Vector3[4] } });
            doc.AttachMesh(node.Id, mesh.Id);
            return doc;
        }

        private static void AnimationSaveNewClip()
        {
            GltfDocument doc = NewQuadDocument("anim", out GltfDocumentNode node, out _);
            int nodeIndex = node.Node.Index;

            GltfAnimation anim = doc.AddAnimation("Move");
            GltfAnimationChannel translation = GltfAnimationEdit.AddChannel(anim, nodeIndex, "translation");
            GltfAnimationEdit.InsertKey(anim, translation, 0f, new Vector3(0f, 0f, 0f));
            GltfAnimationEdit.InsertKey(anim, translation, 1f, new Vector3(1f, 2f, 3f));

            GltfAnimationChannel rotation = GltfAnimationEdit.AddChannel(anim, nodeIndex, "rotation");
            GltfAnimationEdit.InsertKey(anim, rotation, 0f, Quaternion.Identity);
            GltfAnimationEdit.InsertKey(anim, rotation, 1f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f));

            GltfAnimationChannel weights = GltfAnimationEdit.AddChannel(anim, nodeIndex, "weights");
            GltfAnimationEdit.InsertKey(anim, weights, 0f, new[] { 0f });
            GltfAnimationEdit.InsertKey(anim, weights, 1f, new[] { 1f });
            GltfAnimationEdit.RecalculateTiming(anim);

            Directory.CreateDirectory(_tempDir);
            string path = Path.Combine(_tempDir, "phase7-new-animation.glb");
            doc.SaveGlb(path);

            GltfModel reloaded = new GltfLoader().Load(path);
            Assert.Equal(1, reloaded.Animations.Count, "one clip after reload");
            GltfAnimation back = reloaded.Animations[0];
            Assert.Equal("Move", back.Name, "clip name");
            Assert.Equal(3, back.Channels.Count, "three channels after reload");
            AssertClose(back.Duration, 1f, 1e-4f, "clip duration");

            GltfPoseEntry mid = FindEntry(back, 0.5f, "translation");
            Assert.NotNull(mid, "translation channel reloaded");
            AssertClose(mid.Vector.X, 0.5f, 1e-4f, "translation half X");
            AssertClose(mid.Vector.Y, 1f, 1e-4f, "translation half Y");
            AssertClose(mid.Vector.Z, 1.5f, 1e-4f, "translation half Z");

            GltfPoseEntry rot = FindEntry(back, 0.5f, "rotation");
            Assert.NotNull(rot, "rotation channel reloaded");
            // Half way between 0 and 90 degrees is 45 degrees; a quaternion stores the half angle.
            AssertClose(rot.Rotation.W, MathF.Cos(MathF.PI / 8f), 1e-4f, "rotation half W");
            AssertClose(rot.Rotation.Z, MathF.Sin(MathF.PI / 8f), 1e-4f, "rotation half Z");

            GltfPose pose = back.Sample(0.5f, false);
            GltfPoseEntry weightEntry = pose.Entries.FirstOrDefault(e => e.Kind == GltfPoseEntryKind.MorphWeights);
            Assert.NotNull(weightEntry, "weights channel reloaded");
            AssertClose(weightEntry.Weights[0], 0.5f, 1e-4f, "weights half");

            GltfDocument reloadedDoc = GltfDocument.Load(path);
            Assert.True(File.ReadAllBytes(path).SequenceEqual(reloadedDoc.ToGlbBytes()),
                "save-load-save of a file with an added clip gives the same bytes");
        }

        private static void AnimationSavePointer()
        {
            GltfDocument doc = GltfDocument.CreateNew("pointer");
            doc.AddNode("Root");

            GltfAnimation anim = doc.AddAnimation("Visibility");
            var visibility = new GltfAnimationChannel
            {
                Pointer = "/nodes/0/extensions/KHR_node_visibility/visible",
                PointerIsVisibility = true,
                PointerNodeIndex = 0,
                Interpolation = GltfAnimationEdit.Step
            };
            anim.Channels.Add(visibility);
            GltfAnimationEdit.InsertKey(anim, visibility, 0f, 0f);
            GltfAnimationEdit.InsertKey(anim, visibility, 1f, 1f);
            anim.MarkEdited();

            Directory.CreateDirectory(_tempDir);
            string path = Path.Combine(_tempDir, "phase7-pointer-animation.glb");
            doc.SaveGlb(path);

            GltfModel reloaded = new GltfLoader().Load(path);
            Assert.Equal(1, reloaded.Animations.Count, "one clip after reload");
            GltfAnimationChannel back = reloaded.Animations[0].Channels[0];
            Assert.True(back.PointerIsVisibility, "visibility pointer restored");
            Assert.Equal(0, back.PointerNodeIndex, "pointer node restored");
            Assert.True(back.Pointer != null && back.Pointer.Contains("/nodes/0/"), "pointer text restored");

            GltfPose early = reloaded.Animations[0].Sample(0.25f, false);
            GltfPoseEntry earlyEntry = early.Entries.FirstOrDefault(e => e.Kind == GltfPoseEntryKind.NodeVisibility);
            Assert.NotNull(earlyEntry, "visibility entry sampled");
            AssertClose(earlyEntry.Scalar, 0f, 1e-5f, "STEP holds 0 before the second key");

            GltfPose late = reloaded.Animations[0].Sample(1f, false);
            GltfPoseEntry lateEntry = late.Entries.FirstOrDefault(e => e.Kind == GltfPoseEntryKind.NodeVisibility);
            Assert.NotNull(lateEntry, "late visibility entry sampled");
            AssertClose(lateEntry.Scalar, 1f, 1e-5f, "second key gives 1");
        }

        private static void AssertPoseClose(GltfPose expected, GltfPose actual)
        {
            Assert.Equal(expected.Entries.Count, actual.Entries.Count, "pose entry count");
            for (int i = 0; i < expected.Entries.Count; i++)
            {
                GltfPoseEntry a = expected.Entries[i];
                GltfPoseEntry b = actual.Entries[i];
                Assert.Equal(a.Kind, b.Kind, $"entry {i} kind");
                switch (a.Kind)
                {
                    case GltfPoseEntryKind.NodeTransform:
                        Assert.Equal(a.Path, b.Path, $"entry {i} path");
                        AssertClose(a.Vector.X, b.Vector.X, 1e-4f, $"entry {i} vector X");
                        AssertClose(a.Vector.Y, b.Vector.Y, 1e-4f, $"entry {i} vector Y");
                        AssertClose(a.Vector.Z, b.Vector.Z, 1e-4f, $"entry {i} vector Z");
                        AssertClose(a.Rotation.X, b.Rotation.X, 1e-4f, $"entry {i} rotation X");
                        AssertClose(a.Rotation.Y, b.Rotation.Y, 1e-4f, $"entry {i} rotation Y");
                        AssertClose(a.Rotation.Z, b.Rotation.Z, 1e-4f, $"entry {i} rotation Z");
                        AssertClose(a.Rotation.W, b.Rotation.W, 1e-4f, $"entry {i} rotation W");
                        break;
                    case GltfPoseEntryKind.MorphWeights:
                        Assert.Equal(a.Weights.Length, b.Weights.Length, $"entry {i} weight count");
                        for (int k = 0; k < a.Weights.Length; k++)
                            AssertClose(a.Weights[k], b.Weights[k], 1e-4f, $"entry {i} weight {k}");
                        break;
                    case GltfPoseEntryKind.NodeVisibility:
                        AssertClose(a.Scalar, b.Scalar, 1e-4f, $"entry {i} visibility");
                        break;
                    case GltfPoseEntryKind.MaterialColor:
                        AssertClose(a.Color.X, b.Color.X, 1e-4f, $"entry {i} color R");
                        AssertClose(a.Color.Y, b.Color.Y, 1e-4f, $"entry {i} color G");
                        AssertClose(a.Color.Z, b.Color.Z, 1e-4f, $"entry {i} color B");
                        AssertClose(a.Color.W, b.Color.W, 1e-4f, $"entry {i} color A");
                        break;
                    case GltfPoseEntryKind.UvTransform:
                        AssertClose(a.UvVector.X, b.UvVector.X, 1e-4f, $"entry {i} UV X");
                        AssertClose(a.UvVector.Y, b.UvVector.Y, 1e-4f, $"entry {i} UV Y");
                        AssertClose(a.Scalar, b.Scalar, 1e-4f, $"entry {i} scalar");
                        break;
                }
            }
        }

        private static void AnimationSaveEditedClip(string root, string[] models, string tempDir)
        {
            GltfDocument doc = null;
            foreach (string rel in models)
            {
                GltfDocument candidate = GltfDocument.Load(Path.Combine(root, rel));
                if (candidate.Model.Animations.Count >= 2)
                {
                    doc = candidate;
                    break;
                }
            }
            Assert.NotNull(doc, "a shipped model with two clips exists");

            GltfAnimation edited = doc.Model.Animations[0];
            GltfAnimation untouched = doc.Model.Animations[1];
            int targetNode = 0;
            foreach (GltfAnimationChannel existing in edited.Channels)
            {
                if (existing.Pointer == null && existing.NodeIndex >= 0 && existing.Path != "weights")
                {
                    targetNode = existing.NodeIndex;
                    break;
                }
            }

            GltfAnimationChannel added = GltfAnimationEdit.AddChannel(edited, targetNode, "translation");
            GltfAnimationEdit.InsertKey(edited, added, 0f, new Vector3(4f, 5f, 6f));
            GltfAnimationEdit.InsertKey(edited, added, 1f, new Vector3(4f, 5f, 6f));
            GltfAnimationEdit.RecalculateTiming(edited);

            GltfPose before = untouched.Sample(untouched.Duration * 0.5f, true);

            Directory.CreateDirectory(tempDir);
            string outPath = Path.Combine(tempDir, "phase7-edited-clip.glb");
            doc.SaveGlb(outPath);

            GltfModel reloaded = new GltfLoader().Load(outPath);
            Assert.Equal(2, reloaded.Animations.Count, "both clips kept");

            GltfAnimation backEdited = reloaded.Animations[0];
            GltfAnimationChannel backChannel = backEdited.Channels.FirstOrDefault(c =>
                c.Pointer == null && c.Path == "translation" && c.NodeIndex == targetNode &&
                c.VectorKeyframes.Count == 2 && MathF.Abs(c.VectorKeyframes[0].X - 4f) < 1e-4f &&
                MathF.Abs(c.VectorKeyframes[0].Y - 5f) < 1e-4f && MathF.Abs(c.VectorKeyframes[0].Z - 6f) < 1e-4f);
            Assert.NotNull(backChannel, "added translation channel exists after reload");

            GltfPose after = reloaded.Animations[1].Sample(untouched.Duration * 0.5f, true);
            AssertPoseClose(before, after);

            GltfDocument reloadedDoc = GltfDocument.Load(outPath);
            Assert.True(File.ReadAllBytes(outPath).SequenceEqual(reloadedDoc.ToGlbBytes()),
                "save after reload of an edited clip is byte stable");
        }

        private static void RuntimeUpdateAnimations()
        {
            GltfDocument doc = GltfDocument.CreateNew("rt");
            doc.AddNode("Root");

            GltfAnimation walk = doc.AddAnimation("Walk");
            GltfAnimationChannel channel = GltfAnimationEdit.AddChannel(walk, 0, "translation");
            GltfAnimationEdit.InsertKey(walk, channel, 0f, new Vector3(0f, 0f, 0f));
            GltfAnimationEdit.InsertKey(walk, channel, 1f, new Vector3(0f, 0f, 1f));

            var model = new RuntimeModel("hand");
            model.UpdateAnimations(doc);
            Assert.Equal(1, model.Animations.Count, "one runtime clip");
            Assert.Equal("Walk", model.AnimationName(0), "clip name");
            Assert.Equal(0, model.CurrentAnimationIndex, "first clip current");
            Assert.True(!model.IsAnimationPlaying, "not playing");

            GltfAnimation idle = doc.AddAnimation("Idle");
            GltfAnimationEdit.AddChannel(idle, 0, "scale");
            model.UpdateAnimations(doc);
            Assert.Equal(2, model.Animations.Count, "two runtime clips");
            Assert.Equal("Idle", model.AnimationName(1), "new clip visible");

            doc.RemoveAnimation(walk);
            model.UpdateAnimations(doc);
            Assert.Equal(1, model.Animations.Count, "removed clip dropped");
            Assert.Equal("Idle", model.AnimationName(0), "remaining clip first");

            doc.RemoveAnimation(idle);
            model.UpdateAnimations(doc);
            Assert.Equal(0, model.Animations.Count, "no clips");
            Assert.Equal(-1, model.CurrentAnimationIndex, "no current clip");
        }

        // ---- extra foundation tests ---------------------------------------------------------

        private static void GeometryDeclaredTangentsLoad()
        {
            GltfDocument doc = NewQuadDocument("tangent", out GltfDocumentNode node, out GltfDocumentPrimitive primitive);
            _ = node;
            GltfVertex[] vertices = (GltfVertex[])primitive.Vertices.Clone();
            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                v.Tangent = Vector3.UnitY;
                v.BiTangent = Vector3.UnitX; // Cross(UnitZ, UnitY) is -X, so this needs handedness -1.
                vertices[i] = v;
            }
            primitive.HasDeclaredTangents = true;
            doc.SetPrimitiveGeometry(primitive.Id, vertices, (int[])primitive.Indices.Clone(), primitive.MorphTargets);

            Directory.CreateDirectory(_tempDir);
            string path = Path.Combine(_tempDir, "declared-tangents.glb");
            doc.SaveGlb(path);

            GltfModel reloaded = new GltfLoader().Load(path);
            GltfMesh mesh = reloaded.Meshes[0];
            Assert.True(mesh.HasDeclaredTangents, "declared tangent flag reloads");
            GltfVertex back = mesh.Vertices[0];
            AssertClose(back.Tangent.X, 0f, 1e-4f, "saved tangent X");
            AssertClose(back.Tangent.Y, 1f, 1e-4f, "loader uses the saved tangent Y");
            AssertClose(back.Tangent.Z, 0f, 1e-4f, "saved tangent Z");
            AssertClose(back.BiTangent.X, 1f, 1e-4f, "handedness -1 gives bitangent +X");
            AssertClose(back.BiTangent.Y, 0f, 1e-4f, "bitangent Y");
            AssertClose(back.BiTangent.Z, 0f, 1e-4f, "bitangent Z");
        }

        private static void GeometryNormalsMorphDeltas()
        {
            GltfDocumentPrimitive primitive = QuadPrimitive();
            primitive.MorphTargets = new List<GltfMorphTarget>
            {
                new GltfMorphTarget
                {
                    Name = "lift",
                    Positions = new[]
                    {
                        Vector3.Zero, Vector3.Zero,
                        new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, 1f)
                    },
                    Normals = new Vector3[4]
                }
            };

            GltfGeometryEdit.RecalculateNormals(primitive);

            Vector3 expected = Vector3.Normalize(new Vector3(0f, -2f, 4f));
            for (int i = 0; i < primitive.Vertices.Length; i++)
            {
                GltfVertex v = primitive.Vertices[i];
                AssertClose(v.Normal.X, 0f, 1e-4f, $"vertex {i} base normal X");
                AssertClose(v.Normal.Y, 0f, 1e-4f, $"vertex {i} base normal Y");
                AssertClose(v.Normal.Z, 1f, 1e-4f, $"vertex {i} base normal Z");

                Vector3 morphed = v.Normal + primitive.MorphTargets[0].Normals[i];
                AssertClose(morphed.X, expected.X, 1e-4f, $"vertex {i} morph normal X");
                AssertClose(morphed.Y, expected.Y, 1e-4f, $"vertex {i} morph normal Y");
                AssertClose(morphed.Z, expected.Z, 1e-4f, $"vertex {i} morph normal Z");
            }
        }

        private static void AnimationCubicTangents()
        {
            var animation = new GltfAnimation { Name = "Cubic" };
            var rotation = new GltfAnimationChannel
            {
                Pointer = "/materials/0/pbrMetallicRoughness/baseColorTexture/extensions/KHR_texture_transform/rotation",
                PointerMaterial = 0,
                PointerIsUvTransform = true,
                PointerUvSlot = "BaseColor",
                PointerUvComponent = 1,
                Interpolation = GltfAnimationEdit.CubicSpline
            };
            animation.Channels.Add(rotation);
            GltfAnimationEdit.InsertKey(animation, rotation, 0f, 0f);
            GltfAnimationEdit.InsertKey(animation, rotation, 1f, 1f);
            Assert.Equal(2, rotation.InScalarTangents.Count, "scalar tangent list follows keys");
            GltfAnimationEdit.SetScalarTangents(animation, rotation, 0, 0f, 4f);
            GltfAnimationEdit.SetScalarTangents(animation, rotation, 1, -4f, 0f);

            GltfPoseEntry scalar = animation.Sample(0.5f, false).Entries
                .FirstOrDefault(e => e.Kind == GltfPoseEntryKind.UvTransform && e.UvComponent == 1);
            Assert.NotNull(scalar, "scalar UV pointer sampled");
            AssertClose(scalar.Scalar, 1.5f, 1e-4f, "cubic scalar uses its tangents, not linear 0.5");

            var offset = new GltfAnimationChannel
            {
                Pointer = "/materials/0/pbrMetallicRoughness/baseColorTexture/extensions/KHR_texture_transform/offset",
                PointerMaterial = 0,
                PointerIsUvTransform = true,
                PointerUvSlot = "BaseColor",
                PointerUvComponent = 0,
                Interpolation = GltfAnimationEdit.CubicSpline
            };
            animation.Channels.Add(offset);
            GltfAnimationEdit.InsertKey(animation, offset, 0f, new Vector3(0f, 0f, 0f));
            GltfAnimationEdit.InsertKey(animation, offset, 1f, new Vector3(1f, 1f, 0f));
            Assert.Equal(2, offset.InUvTangents.Count, "UV tangent list follows keys");
            GltfAnimationEdit.SetUvTangents(animation, offset, 0, System.Numerics.Vector2.Zero, new System.Numerics.Vector2(4f, 0f));
            GltfAnimationEdit.SetUvTangents(animation, offset, 1, new System.Numerics.Vector2(-4f, 0f), System.Numerics.Vector2.Zero);

            GltfPoseEntry uv = animation.Sample(0.5f, false).Entries
                .FirstOrDefault(e => e.Kind == GltfPoseEntryKind.UvTransform && e.UvComponent == 0);
            Assert.NotNull(uv, "UV vector pointer sampled");
            AssertClose(uv.UvVector.X, 1.5f, 1e-4f, "cubic UV X uses its tangents");
            AssertClose(uv.UvVector.Y, 0.5f, 1e-4f, "cubic UV Y with zero tangents stays linear");

            // Save and reload keeps the scalar tangents instead of writing zeros.
            GltfDocument doc = GltfDocument.CreateNew("cubic");
            doc.AddNode("Root");
            GltfAnimation clip = doc.AddAnimation("CubicVisibility");
            var visibility = new GltfAnimationChannel
            {
                Pointer = "/nodes/0/extensions/KHR_node_visibility/visible",
                PointerIsVisibility = true,
                PointerNodeIndex = 0,
                Interpolation = GltfAnimationEdit.CubicSpline
            };
            clip.Channels.Add(visibility);
            GltfAnimationEdit.InsertKey(clip, visibility, 0f, 0f);
            GltfAnimationEdit.InsertKey(clip, visibility, 1f, 1f);
            GltfAnimationEdit.SetScalarTangents(clip, visibility, 0, 0f, 4f);
            GltfAnimationEdit.SetScalarTangents(clip, visibility, 1, -4f, 0f);

            Directory.CreateDirectory(_tempDir);
            string path = Path.Combine(_tempDir, "cubic-scalar-tangents.glb");
            doc.SaveGlb(path);

            GltfModel reloaded = new GltfLoader().Load(path);
            GltfAnimationChannel back = reloaded.Animations[0].Channels[0];
            Assert.Equal(2, back.InScalarTangents.Count, "scalar in tangents reload");
            Assert.Equal(2, back.OutScalarTangents.Count, "scalar out tangents reload");
            AssertClose(back.OutScalarTangents[0], 4f, 1e-4f, "key 0 out tangent is not zero");
            AssertClose(back.InScalarTangents[1], -4f, 1e-4f, "key 1 in tangent is not zero");
            GltfDocument reloadedDoc = GltfDocument.Load(path);
            Assert.True(File.ReadAllBytes(path).SequenceEqual(reloadedDoc.ToGlbBytes()),
                "cubic scalar tangents save byte stable");
        }

        private static RuntimeModel RuntimeModelWithTwoClips(out RuntimeNode node)
        {
            GltfDocument doc = GltfDocument.CreateNew("runtime-anim");
            doc.AddNode("Root");

            GltfAnimation first = doc.AddAnimation("A");
            GltfAnimationChannel firstChannel = GltfAnimationEdit.AddChannel(first, 0, "translation");
            GltfAnimationEdit.InsertKey(first, firstChannel, 0f, new Vector3(0f, 0f, 0f));
            GltfAnimationEdit.InsertKey(first, firstChannel, 2f, new Vector3(20f, 0f, 0f));

            GltfAnimation second = doc.AddAnimation("B");
            GltfAnimationChannel secondChannel = GltfAnimationEdit.AddChannel(second, 0, "translation");
            GltfAnimationEdit.InsertKey(second, secondChannel, 0f, new Vector3(100f, 0f, 0f));
            GltfAnimationEdit.InsertKey(second, secondChannel, 2f, new Vector3(120f, 0f, 0f));

            var model = new RuntimeModel("runtime-anim");
            node = new RuntimeNode { Name = "Root" };
            model.AddNode(node);
            model.UpdateAnimations(doc);
            return model;
        }

        private static GameTime Seconds(float seconds) =>
            new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(seconds));

        private static void RuntimePerClipLoopModes()
        {
            RuntimeModel model = RuntimeModelWithTwoClips(out RuntimeNode node);
            model.LoopAnimation = false;
            model.Animations[0].LoopMode = AnimationLoopMode.Loop;
            model.PlayAnimation(0);
            model.Update(Seconds(2.5f));
            Assert.True(model.IsAnimationPlaying, "clip loop override keeps playing past the clip end");
            AssertClose(model.AnimationTime, 0.5f, 1e-3f, "clip loop override wraps to 0.5");
            AssertClose(node.Translation.X, 5f, 1e-2f, "wrapped clip pose follows the wrapped time");

            model.LoopAnimation = true;
            model.Animations[1].LoopMode = AnimationLoopMode.Once;
            model.PlayAnimation(1);
            model.Update(Seconds(3f));
            Assert.True(!model.IsAnimationPlaying, "clip once override stops at the clip end");
            AssertClose(model.AnimationTime, 2f, 1e-3f, "clip once override clamps to the duration");
            AssertClose(node.Translation.X, 120f, 1e-2f, "once clip holds its last pose");

            model.Animations[0].LoopMode = AnimationLoopMode.PingPong;
            model.PlayAnimation(0);
            model.Update(Seconds(2.5f));
            AssertClose(model.AnimationTime, 1.5f, 1e-3f, "ping-pong reflects off the clip end");
            model.Update(Seconds(1f));
            AssertClose(model.AnimationTime, 0.5f, 1e-3f, "ping-pong plays backward");
            model.Update(Seconds(1f));
            AssertClose(model.AnimationTime, 0.5f, 1e-3f, "ping-pong reflects off zero");
        }

        private static void RuntimeCrossFadePose()
        {
            RuntimeModel model = RuntimeModelWithTwoClips(out RuntimeNode node);
            model.LoopAnimation = false;
            model.SelectAnimation(0);
            model.SeekAnimation(1f);
            AssertClose(node.Translation.X, 10f, 1e-2f, "old clip at time 1");

            model.CrossFadeAnimation(1, 1f);
            Assert.True(model.IsCrossFading, "crossfade starts");

            model.Update(Seconds(0f));
            AssertClose(node.Translation.X, 10f, 1e-2f, "blend starts on the old pose");

            model.Update(Seconds(0.5f));
            AssertClose(node.Translation.X, 57.5f, 1e-2f, "halfway blends old pose 10 with new pose 105");

            model.Update(Seconds(0.5f));
            AssertClose(node.Translation.X, 110f, 1e-2f, "blend ends on the new clip pose");
            Assert.True(!model.IsCrossFading, "crossfade finish clears the blend");
        }

        private static void RuntimeAnimationEvents()
        {
            RuntimeModel model = RuntimeModelWithTwoClips(out _);
            model.LoopAnimation = true;
            RuntimeAnimation clip = model.Animations[0];
            clip.AddEvent("half", 0.5f, "payload");
            clip.AddEvent("late", 1.5f);

            var fired = new List<string>();
            model.AnimationEvent += (animation, marker) => fired.Add($"{animation.Name}:{marker.Name}:{marker.UserData}");
            model.PlayAnimation(0);

            model.Update(Seconds(0.6f));
            Assert.Equal(1, fired.Count, "event at 0.5 fires once");
            Assert.Equal("A:half:payload", fired[0], "event carries name and user data");

            model.Update(Seconds(0.6f));
            Assert.Equal(1, fired.Count, "no event between 0.6 and 1.2");

            model.Update(Seconds(1.0f));
            Assert.Equal(2, fired.Count, "loop wrap fires the event it crosses near the clip end");
            Assert.Equal("A:late:", fired[1], "second event fires at 1.5");

            model.Update(Seconds(0.4f));
            Assert.Equal(3, fired.Count, "event fires again after the wrap");
        }
    }
}
