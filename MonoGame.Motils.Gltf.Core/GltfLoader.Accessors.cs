using System;
using System.Collections.Generic;
using System.Numerics;
using Matrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Core
{
    // Buffer, vertex and animation readers. Split from GltfLoader.cs to keep each file readable.
    public sealed partial class GltfLoader
    {
        private static bool TryGetAccessorData(JsonGLTFRoot root, byte[][] buffers, int accessorIndex,
            out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start)
        {
            accessor = null;
            view = null;
            data = null;
            start = 0;

            if (root?.Accessors == null || root.BufferViews == null || buffers == null) return false;
            if (accessorIndex < 0 || accessorIndex >= root.Accessors.Count)
            {
                Log.Line($"Accessor {accessorIndex} does not exist");
                return false;
            }

            accessor = root.Accessors[accessorIndex];
            if (accessor == null || !accessor.BufferView.HasValue) return false;

            int viewIndex = accessor.BufferView.Value;
            if (viewIndex < 0 || viewIndex >= root.BufferViews.Count) return false;

            view = root.BufferViews[viewIndex];
            if (view == null || view.Buffer < 0 || view.Buffer >= buffers.Length) return false;

            data = buffers[view.Buffer];
            if (data == null) return false;

            int viewOffset = view.ByteOffset ?? 0;
            if (viewOffset < 0 || view.ByteLength < 0 || (long)viewOffset + view.ByteLength > data.Length)
            {
                Log.Line($"Accessor {accessorIndex}: bufferView reads past its buffer");
                return false;
            }

            start = viewOffset + (accessor.ByteOffset ?? 0);
            if (start < 0 || start > data.Length)
            {
                Log.Line($"Accessor {accessorIndex}: byte offset reads past its buffer");
                return false;
            }

            return true;
        }

        private static bool RangeFits(byte[] data, int start, int count, int stride, int elementSize)
        {
            if (count <= 0) return true;
            if (stride <= 0 || elementSize <= 0 || start < 0) return false;
            long end = (long)start + (long)(count - 1) * stride + elementSize;
            return end <= data.Length;
        }

        private static int ComponentSize(JsonGLTFComponentType type)
        {
            switch (type)
            {
                case JsonGLTFComponentType.Byte:
                case JsonGLTFComponentType.UnsignedByte: return 1;
                case JsonGLTFComponentType.Short:
                case JsonGLTFComponentType.UnsignedShort: return 2;
                case JsonGLTFComponentType.UnsignedInt:
                case JsonGLTFComponentType.Float: return 4;
                default: return 0;
            }
        }

        private static int[] ReadIndices(JsonGLTFRoot root, byte[][] buffers, int accessorIndex)
        {
            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out _, out byte[] data, out int start))
                return null;

            int size = ComponentSize(accessor.ComponentType);
            if (size == 0)
            {
                Log.Line($"Unsupported index component type: {accessor.ComponentType}");
                return null;
            }

            if (!RangeFits(data, start, accessor.Count, size, size))
            {
                Log.Line($"Index accessor {accessorIndex} reads past its buffer");
                return null;
            }

            int[] result = new int[accessor.Count];

            switch (accessor.ComponentType)
            {
                case JsonGLTFComponentType.UnsignedByte:
                    for (int i = 0; i < accessor.Count; i++) result[i] = data[start + i];
                    break;
                case JsonGLTFComponentType.UnsignedShort:
                    for (int i = 0; i < accessor.Count; i++) result[i] = BitConverter.ToUInt16(data, start + i * 2);
                    break;
                case JsonGLTFComponentType.UnsignedInt:
                    for (int i = 0; i < accessor.Count; i++) result[i] = (int)BitConverter.ToUInt32(data, start + i * 4);
                    break;
                case JsonGLTFComponentType.Short:
                    for (int i = 0; i < accessor.Count; i++) result[i] = BitConverter.ToInt16(data, start + i * 2);
                    break;
                case JsonGLTFComponentType.Byte:
                    for (int i = 0; i < accessor.Count; i++) result[i] = (sbyte)data[start + i];
                    break;
            }

            return result;
        }

        private static bool ReadFloatComponents(JsonGLTFRoot root, byte[][] buffers, int accessorIndex,
            int components, out float[] values, out int count)
        {
            values = null;
            count = 0;

            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start))
                return false;

            if (accessor.ComponentType != JsonGLTFComponentType.Float)
            {
                Log.Line($"Accessor {accessorIndex} is not float ({accessor.ComponentType})");
                return false;
            }

            int stride = view.ByteStride ?? components * 4;
            int elementSize = components * 4;
            count = accessor.Count;

            if (!RangeFits(data, start, count, stride, elementSize))
            {
                Log.Line($"Accessor {accessorIndex} reads past the buffer ({count} entries, stride {stride})");
                count = 0;
                return false;
            }

            values = new float[count * components];
            for (int i = 0; i < count; i++)
            {
                int pos = start + i * stride;
                for (int c = 0; c < components; c++)
                    values[i * components + c] = BitConverter.ToSingle(data, pos + c * 4);
            }

            return true;
        }

        private static void ReadPositionAttribute(JsonGLTFRoot root, byte[][] buffers, int accessorIndex, Vector3[] output)
        {
            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start))
                return;

            int stride = view.ByteStride ?? 12;
            int n = Math.Min(accessor.Count, output.Length);
            if (!RangeFits(data, start, n, stride, 12)) return;

            for (int i = 0; i < n; i++)
            {
                int pos = start + i * stride;
                output[i] = new Vector3(
                    BitConverter.ToSingle(data, pos),
                    BitConverter.ToSingle(data, pos + 4),
                    BitConverter.ToSingle(data, pos + 8));
            }
        }

        private static void ReadVector3Attribute(JsonGLTFRoot root, byte[][] buffers, int accessorIndex, Vector3[] output)
        {
            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start))
                return;

            int stride = view.ByteStride ?? 12;
            int n = Math.Min(accessor.Count, output.Length);
            if (!RangeFits(data, start, n, stride, 12)) return;

            for (int i = 0; i < n; i++)
            {
                int pos = start + i * stride;
                output[i] = new Vector3(
                    BitConverter.ToSingle(data, pos),
                    BitConverter.ToSingle(data, pos + 4),
                    BitConverter.ToSingle(data, pos + 8));
            }
        }

        private static void ReadVector2Attribute(JsonGLTFRoot root, byte[][] buffers, int accessorIndex, Vector2[] output)
        {
            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start))
                return;

            int stride = view.ByteStride ?? 8;
            int n = Math.Min(accessor.Count, output.Length);
            if (!RangeFits(data, start, n, stride, 8)) return;

            for (int i = 0; i < n; i++)
            {
                int pos = start + i * stride;
                output[i] = new Vector2(
                    BitConverter.ToSingle(data, pos),
                    BitConverter.ToSingle(data, pos + 4));
            }
        }

        private static void ReadVector4Attribute(JsonGLTFRoot root, byte[][] buffers, int accessorIndex, Vector4[] output)
        {
            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start))
                return;

            int stride = view.ByteStride ?? 16;
            int n = Math.Min(accessor.Count, output.Length);
            if (!RangeFits(data, start, n, stride, 16)) return;

            for (int i = 0; i < n; i++)
            {
                int pos = start + i * stride;
                output[i] = new Vector4(
                    BitConverter.ToSingle(data, pos),
                    BitConverter.ToSingle(data, pos + 4),
                    BitConverter.ToSingle(data, pos + 8),
                    BitConverter.ToSingle(data, pos + 12));
            }
        }

        private static void ReadColorAttribute(JsonGLTFRoot root, byte[][] buffers, int accessorIndex, Vector4[] output)
        {
            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start))
                return;

            int n = Math.Min(accessor.Count, output.Length);

            if (accessor.ComponentType == JsonGLTFComponentType.Float)
            {
                int stride = view.ByteStride ?? (accessor.Type == JsonGLTFAccessorType.VEC4 ? 16 : 12);
                int elementSize = accessor.Type == JsonGLTFAccessorType.VEC4 ? 16 : 12;
                if (!RangeFits(data, start, n, stride, elementSize)) return;

                for (int i = 0; i < n; i++)
                {
                    int pos = start + i * stride;
                    float r = BitConverter.ToSingle(data, pos);
                    float g = BitConverter.ToSingle(data, pos + 4);
                    float b = BitConverter.ToSingle(data, pos + 8);
                    float a = (accessor.Type == JsonGLTFAccessorType.VEC4)
                        ? BitConverter.ToSingle(data, pos + 12) : 1.0f;
                    output[i] = new Vector4(r, g, b, a);
                }
            }
            else if (accessor.ComponentType == JsonGLTFComponentType.UnsignedByte)
            {
                int stride = view.ByteStride ?? (accessor.Type == JsonGLTFAccessorType.VEC4 ? 4 : 3);
                int elementSize = accessor.Type == JsonGLTFAccessorType.VEC4 ? 4 : 3;
                if (!RangeFits(data, start, n, stride, elementSize)) return;

                for (int i = 0; i < n; i++)
                {
                    int pos = start + i * stride;
                    float a = (accessor.Type == JsonGLTFAccessorType.VEC4) ? data[pos + 3] / 255.0f : 1.0f;
                    output[i] = new Vector4(data[pos] / 255.0f, data[pos + 1] / 255.0f, data[pos + 2] / 255.0f, a);
                }
            }
            else if (accessor.ComponentType == JsonGLTFComponentType.UnsignedShort)
            {
                int stride = view.ByteStride ?? (accessor.Type == JsonGLTFAccessorType.VEC4 ? 8 : 6);
                int elementSize = accessor.Type == JsonGLTFAccessorType.VEC4 ? 8 : 6;
                if (!RangeFits(data, start, n, stride, elementSize)) return;

                for (int i = 0; i < n; i++)
                {
                    int pos = start + i * stride;
                    float a = (accessor.Type == JsonGLTFAccessorType.VEC4)
                        ? BitConverter.ToUInt16(data, pos + 6) / 65535.0f : 1.0f;
                    output[i] = new Vector4(
                        BitConverter.ToUInt16(data, pos) / 65535.0f,
                        BitConverter.ToUInt16(data, pos + 2) / 65535.0f,
                        BitConverter.ToUInt16(data, pos + 4) / 65535.0f, a);
                }
            }
        }

        private static void ReadJointsAttribute(JsonGLTFRoot root, byte[][] buffers, int accessorIndex, Vector4[] output)
        {
            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start))
                return;

            int n = Math.Min(accessor.Count, output.Length);

            if (accessor.ComponentType == JsonGLTFComponentType.UnsignedShort)
            {
                int stride = view.ByteStride ?? 8;
                if (!RangeFits(data, start, n, stride, 8)) return;

                for (int i = 0; i < n; i++)
                {
                    int pos = start + i * stride;
                    output[i] = new Vector4(
                        BitConverter.ToUInt16(data, pos),
                        BitConverter.ToUInt16(data, pos + 2),
                        BitConverter.ToUInt16(data, pos + 4),
                        BitConverter.ToUInt16(data, pos + 6));
                }
            }
            else if (accessor.ComponentType == JsonGLTFComponentType.UnsignedByte)
            {
                int stride = view.ByteStride ?? 4;
                if (!RangeFits(data, start, n, stride, 4)) return;

                for (int i = 0; i < n; i++)
                {
                    int pos = start + i * stride;
                    output[i] = new Vector4(data[pos], data[pos + 1], data[pos + 2], data[pos + 3]);
                }
            }
        }

        private static GltfVertex[] ReadVertices(JsonGLTFRoot gltfRoot, byte[][] buffers,
            Dictionary<string, int> attributes, int vertexCount)
        {
            var vertices = new GltfVertex[vertexCount];

            for (int i = 0; i < vertexCount; i++)
            {
                vertices[i].Color = new Vector4(1, 1, 1, 1);
                vertices[i].BlendIndices = Vector4.Zero;
                vertices[i].BlendWeights = new Vector4(1, 0, 0, 0);
            }

            Vector3[] positions = null;
            Vector3[] normals = null;
            Vector2[] texCoords = null;
            Vector2[] texCoords1 = null;
            Vector4[] colors = null;
            Vector4[] joints = null;
            Vector4[] weights = null;
            Vector4[] tangents = null;

            if (attributes.ContainsKey("POSITION"))
            {
                positions = new Vector3[vertexCount];
                ReadPositionAttribute(gltfRoot, buffers, attributes["POSITION"], positions);
            }

            if (attributes.ContainsKey("NORMAL"))
            {
                normals = new Vector3[vertexCount];
                ReadVector3Attribute(gltfRoot, buffers, attributes["NORMAL"], normals);
            }

            if (attributes.ContainsKey("TANGENT"))
            {
                tangents = new Vector4[vertexCount];
                ReadVector4Attribute(gltfRoot, buffers, attributes["TANGENT"], tangents);
            }

            if (attributes.ContainsKey("TEXCOORD_0"))
            {
                texCoords = new Vector2[vertexCount];
                ReadVector2Attribute(gltfRoot, buffers, attributes["TEXCOORD_0"], texCoords);
            }

            if (attributes.ContainsKey("TEXCOORD_1"))
            {
                texCoords1 = new Vector2[vertexCount];
                ReadVector2Attribute(gltfRoot, buffers, attributes["TEXCOORD_1"], texCoords1);
            }

            if (attributes.ContainsKey("COLOR_0"))
            {
                colors = new Vector4[vertexCount];
                ReadColorAttribute(gltfRoot, buffers, attributes["COLOR_0"], colors);

                bool allBlack = true;
                for (int i = 0; i < Math.Min(10, colors.Length); i++)
                {
                    if (colors[i].X > 0.01f || colors[i].Y > 0.01f || colors[i].Z > 0.01f)
                    {
                        allBlack = false;
                        break;
                    }
                }

                if (allBlack)
                {
                    Log.Line("  WARNING: All vertex colors are black - forcing white");
                    colors = null;
                }
            }

            if (attributes.ContainsKey("JOINTS_0"))
            {
                joints = new Vector4[vertexCount];
                ReadJointsAttribute(gltfRoot, buffers, attributes["JOINTS_0"], joints);
            }

            if (attributes.ContainsKey("WEIGHTS_0"))
            {
                weights = new Vector4[vertexCount];
                ReadVector4Attribute(gltfRoot, buffers, attributes["WEIGHTS_0"], weights);
            }

            if (joints != null && weights == null)
            {
                Log.Line("Warning: JOINTS_0 present but WEIGHTS_0 missing - using equal weights.");
                float equalWeight = 1.0f / 4.0f;
                for (int i = 0; i < vertexCount; i++)
                    vertices[i].BlendWeights = new Vector4(equalWeight, equalWeight, equalWeight, equalWeight);
            }

            for (int i = 0; i < vertexCount; i++)
            {
                if (positions != null) vertices[i].Position = positions[i];
                if (normals != null) vertices[i].Normal = normals[i];
                if (texCoords != null) vertices[i].TextureCoordinate = texCoords[i];

                // No TEXCOORD_1: set 1 mirrors set 0.
                vertices[i].TextureCoordinateB = texCoords1 != null ? texCoords1[i] : vertices[i].TextureCoordinate;

                if (colors != null && i < colors.Length)
                {
                    var color = colors[i];
                    if (color.W < 0.01f) color.W = 1.0f;
                    vertices[i].Color = color;
                }

                if (joints != null) vertices[i].BlendIndices = joints[i];

                if (weights != null && i < weights.Length)
                {
                    Vector4 w = weights[i];
                    float sum = w.X + w.Y + w.Z + w.W;
                    if (sum > 0.0001f)
                        vertices[i].BlendWeights = w / sum;
                }
            }

            for (int i = 0; i < vertexCount; i++)
            {
                Vector3 normal = vertices[i].Normal;
                if (tangents != null && i < tangents.Length)
                {
                    Vector3 declared = new Vector3(tangents[i].X, tangents[i].Y, tangents[i].Z);
                    if (declared.LengthSquared() > 1e-12f)
                    {
                        Vector3 tangent = Vector3.Normalize(declared);
                        float handedness = tangents[i].W < 0f ? -1f : 1f;
                        vertices[i].Tangent = tangent;
                        vertices[i].BiTangent = normal.LengthSquared() > 1e-12f
                            ? Vector3.Cross(normal, tangent) * handedness
                            : Vector3.Zero;
                        continue;
                    }
                }

                if (normal != Vector3.Zero)
                {
                    vertices[i].Tangent = Math.Abs(Vector3.Dot(normal, Vector3.UnitY)) < 0.999f
                        ? Vector3.Normalize(Vector3.Cross(normal, Vector3.UnitY))
                        : Vector3.Normalize(Vector3.Cross(normal, Vector3.UnitX));
                    vertices[i].BiTangent = Vector3.Normalize(Vector3.Cross(normal, vertices[i].Tangent));
                }
            }

            return vertices;
        }

        private static void CalculateNormals(GltfVertex[] vertices, int[] indices)
        {
            for (int i = 0; i < vertices.Length; i++)
                vertices[i].Normal = Vector3.Zero;

            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int i1 = indices[i];
                int i2 = indices[i + 1];
                int i3 = indices[i + 2];

                if (i1 < 0 || i2 < 0 || i3 < 0 ||
                    i1 >= vertices.Length || i2 >= vertices.Length || i3 >= vertices.Length)
                    continue;

                Vector3 v1 = vertices[i1].Position;
                Vector3 v2 = vertices[i2].Position;
                Vector3 v3 = vertices[i3].Position;

                Vector3 normal = Vector3.Cross(v2 - v1, v3 - v1);
                if (normal.Length() < 0.0001f) continue;

                normal = Vector3.Normalize(normal);

                vertices[i1].Normal += normal;
                vertices[i2].Normal += normal;
                vertices[i3].Normal += normal;
            }

            for (int i = 0; i < vertices.Length; i++)
            {
                if (vertices[i].Normal != Vector3.Zero)
                    vertices[i].Normal = Vector3.Normalize(vertices[i].Normal);
                else
                    vertices[i].Normal = Vector3.UnitY;
            }

            Log.Line($"  Generated normals for {vertices.Length} vertices");
        }

        private static List<GltfMorphTarget> ReadMorphTargets(JsonGLTFRoot gltfRoot, byte[][] buffers,
            List<Dictionary<string, int>> targets, int vertexCount, string name)
        {
            var result = new List<GltfMorphTarget>();
            if (targets == null || targets.Count == 0) return result;

            for (int t = 0; t < targets.Count; t++)
            {
                var attributes = targets[t];
                if (attributes == null) continue;

                var target = new GltfMorphTarget { Name = $"{name} target {t}" };

                if (attributes.TryGetValue("POSITION", out int positionAccessor))
                {
                    target.Positions = new Vector3[vertexCount];
                    ReadVector3Attribute(gltfRoot, buffers, positionAccessor, target.Positions);
                }

                if (attributes.TryGetValue("NORMAL", out int normalAccessor))
                {
                    target.Normals = new Vector3[vertexCount];
                    ReadVector3Attribute(gltfRoot, buffers, normalAccessor, target.Normals);
                }

                if (target.Positions == null && target.Normals == null)
                {
                    Log.Line($"  Morph target {t}: only attributes this viewer does not morph " +
                             $"({string.Join(", ", attributes.Keys)})");
                }

                result.Add(target);
            }

            return result;
        }

        private static float[] ReadWeightKey(byte[] data, int offset, int width)
        {
            var key = new float[width];
            for (int i = 0; i < width; i++)
                key[i] = BitConverter.ToSingle(data, offset + i * 4);
            return key;
        }

        // The node's weights override the mesh's defaults; a partial list leaves the rest at zero.
        internal static float[] BuildAuthoredWeights(int targetCount, float[] meshWeights, float[] nodeWeights)
        {
            var weights = new float[targetCount];
            float[] source = nodeWeights ?? meshWeights;
            if (source == null) return weights;

            int count = Math.Min(source.Length, targetCount);
            for (int i = 0; i < count; i++)
                weights[i] = source[i];

            return weights;
        }

        // The CPU half of morphing: base shape plus every target scaled by its weight.
        internal static void ApplyMorphWeightsToVertices(GltfVertex[] vertices, GltfVertex[] baseVertices,
            List<GltfMorphTarget> targets, float[] weights)
        {
            if (vertices == null || baseVertices == null || targets == null || weights == null) return;

            int length = Math.Min(baseVertices.Length, vertices.Length);
            Array.Copy(baseVertices, vertices, length);

            int count = Math.Min(weights.Length, targets.Count);
            bool touchedNormals = false;

            for (int t = 0; t < count; t++)
            {
                float weight = weights[t];
                if (Math.Abs(weight) < 1e-6f) continue;

                GltfMorphTarget target = targets[t];
                if (target == null) continue;

                if (target.Positions != null)
                {
                    int n = Math.Min(target.Positions.Length, length);
                    for (int i = 0; i < n; i++)
                        vertices[i].Position += target.Positions[i] * weight;
                }

                if (target.Normals != null)
                {
                    int n = Math.Min(target.Normals.Length, length);
                    for (int i = 0; i < n; i++)
                        vertices[i].Normal += target.Normals[i] * weight;
                    touchedNormals = true;
                }
            }

            if (touchedNormals)
            {
                for (int i = 0; i < length; i++)
                {
                    Vector3 normal = vertices[i].Normal;
                    float squared = normal.LengthSquared();
                    if (squared > 1e-12f) vertices[i].Normal = normal / MathF.Sqrt(squared);
                    else vertices[i].Normal = baseVertices[i].Normal;
                }
            }
        }

        // ---- ANIMATIONS ------------------------------------------------------------------------

        private static bool TryReadAnimationTimes(JsonGLTFRoot root, byte[][] buffers, int accessorIndex, out float[] times)
        {
            times = null;

            if (!TryGetAccessorData(root, buffers, accessorIndex,
                out JsonGLTFAccessor accessor, out _, out byte[] data, out int start))
                return false;

            if (accessor.Count <= 0)
            {
                times = Array.Empty<float>();
                return true;
            }

            if (!RangeFits(data, start, accessor.Count, 4, 4))
            {
                Log.Line($"Animation input accessor {accessorIndex} reads past its buffer");
                return false;
            }

            times = new float[accessor.Count];
            for (int i = 0; i < accessor.Count; i++)
                times[i] = BitConverter.ToSingle(data, start + i * 4);

            return true;
        }

        private static int ScalarKeySize(JsonGLTFComponentType type)
        {
            switch (type)
            {
                case JsonGLTFComponentType.Byte:
                case JsonGLTFComponentType.UnsignedByte: return 1;
                case JsonGLTFComponentType.Short:
                case JsonGLTFComponentType.UnsignedShort: return 2;
                default: return 4;
            }
        }

        private static void CreateAnimations(JsonGLTFRoot gltfRoot, GltfModel model, byte[][] buffers)
        {
            if (gltfRoot.Animations == null) return;

            foreach (JsonGLTFAnimation jsonAnim in gltfRoot.Animations)
            {
                if (jsonAnim == null) continue;

                var anim = new GltfAnimation
                {
                    Name = jsonAnim.Name ?? "Animation",
                    Duration = 0
                };

                float animMinTime = float.MaxValue;
                float animMaxTime = float.MinValue;
                int channelCount = jsonAnim.Channels?.Count ?? 0;

                for (int c = 0; c < channelCount; c++)
                {
                    JsonGLTFAnimationChannel channel = jsonAnim.Channels[c];
                    if (channel?.Target == null) continue;
                    if (jsonAnim.Samplers == null || channel.Sampler < 0 || channel.Sampler >= jsonAnim.Samplers.Count) continue;

                    JsonGLTFAnimationSampler sampler = jsonAnim.Samplers[channel.Sampler];
                    if (sampler == null) continue;

                    if (!TryReadAnimationTimes(gltfRoot, buffers, sampler.Input, out float[] times))
                    {
                        Log.Line($"  Channel[{c}]: input accessor {sampler.Input} unreadable, channel skipped");
                        continue;
                    }

                    if (!TryGetAccessorData(gltfRoot, buffers, sampler.Output,
                        out JsonGLTFAccessor outputAccessor, out _, out byte[] outputData, out int outputStart))
                    {
                        Log.Line($"  Channel[{c}]: output accessor {sampler.Output} unreadable, channel skipped");
                        continue;
                    }

                    string pointer = channel.Target.Extensions?.KhrAnimationPointer?.Pointer;
                    bool isPointer = !string.IsNullOrEmpty(pointer);

                    var animChannel = new GltfAnimationChannel
                    {
                        NodeIndex = -1,
                        Path = channel.Target.Path,
                        Interpolation = sampler.Interpolation ?? "LINEAR"
                    };

                    if (isPointer)
                    {
                        string[] pointerParts = pointer.Split('/');

                        if (pointerParts.Length > 2 && pointerParts[1] == "nodes" &&
                            pointer.EndsWith("/extensions/KHR_node_visibility/visible", StringComparison.Ordinal))
                        {
                            int visibilityNode = -1;
                            int.TryParse(pointerParts[2], out visibilityNode);

                            if (visibilityNode < 0 || visibilityNode >= model.Nodes.Count)
                            {
                                Log.Line($"    KHR_animation_pointer {pointer}: node {visibilityNode} does not exist, channel skipped");
                                continue;
                            }

                            animChannel.Pointer = pointer;
                            animChannel.PointerIsVisibility = true;
                            animChannel.PointerNodeIndex = visibilityNode;
                        }
                        else
                        {
                            int pointerMaterial = -1;
                            if (pointerParts.Length > 2 && pointerParts[1] == "materials")
                                int.TryParse(pointerParts[2], out pointerMaterial);

                            if (pointerMaterial >= 0 && pointerParts.Length > 4 &&
                                pointer.Contains("/extensions/KHR_texture_transform/"))
                            {
                                string textureName = pointerParts[pointerParts.Length - 4];
                                string property = pointerParts[pointerParts.Length - 1];
                                string uvSlot = GltfAnimationChannel.UvSlotForTextureName(textureName);
                                int uvComponent = property == "offset" ? 0 : property == "rotation" ? 1 : property == "scale" ? 2 : -1;

                                if (uvSlot == null || uvComponent < 0)
                                {
                                    Log.Line($"    KHR_animation_pointer {pointer}: texture transform target not recognised, channel skipped");
                                    continue;
                                }

                                animChannel.Pointer = pointer;
                                animChannel.PointerMaterial = pointerMaterial;
                                animChannel.PointerIsUvTransform = true;
                                animChannel.PointerUvSlot = uvSlot;
                                animChannel.PointerUvComponent = uvComponent;
                            }
                            else if (pointerMaterial < 0 ||
                                     !pointer.EndsWith("/pbrMetallicRoughness/baseColorFactor", StringComparison.Ordinal))
                            {
                                Log.Line($"    KHR_animation_pointer {pointer}: not applied, baseColorFactor, texture transforms and node visibility are the only animated properties here");
                                continue;
                            }
                            else
                            {
                                animChannel.Pointer = pointer;
                                animChannel.PointerMaterial = pointerMaterial;
                            }
                        }
                    }

                    if (times.Length > 0)
                    {
                        animMinTime = Math.Min(animMinTime, times[0]);
                        animMaxTime = Math.Max(animMaxTime, times[times.Length - 1]);
                    }

                    bool isCubic = sampler.Interpolation == "CUBICSPLINE";

                    if (isCubic && outputAccessor.Count != 3 * times.Length)
                    {
                        Log.Line($"    WARNING: CUBICSPLINE output count {outputAccessor.Count} != 3*inputCount {3 * times.Length}. Skipping.");
                        continue;
                    }

                    ReadChannelKeys(outputData, times, outputAccessor, outputStart, isCubic, isPointer, animChannel);
                    LinkChannel(model, channel, isPointer, animChannel);

                    anim.Channels.Add(animChannel);
                }

                // Duration spans the whole keyframe range, including a start below zero.
                if (animMaxTime > animMinTime)
                {
                    anim.StartTime = animMinTime;
                    anim.Duration = animMaxTime - animMinTime;
                }

                model.Animations.Add(anim);
            }
        }

        // Reads one channel's keyframes. The branch order matches the viewer: pointer targets first,
        // then morph weights, rotation, and TRS for everything else.
        private static void ReadChannelKeys(byte[] outputData, float[] times, JsonGLTFAccessor outputAccessor,
            int outputStart, bool isCubic, bool isPointer, GltfAnimationChannel animChannel)
        {
            int inputCount = times.Length;

            if (isPointer && animChannel.PointerIsUvTransform)
            {
                int elementSize = animChannel.PointerUvComponent == 1 ? ScalarKeySize(outputAccessor.ComponentType) : 8;
                int elements = isCubic ? inputCount * 3 : inputCount;
                if (!RangeFits(outputData, outputStart, elements, elementSize, elementSize))
                {
                    Log.Line("    UV transform pointer keyframes read past the buffer, channel skipped");
                    return;
                }

                for (int k = 0; k < inputCount; k++)
                {
                    animChannel.KeyframeTimes.Add(times[k]);

                    int baseOffset = isCubic
                        ? outputStart + (k * 3 + 1) * elementSize
                        : outputStart + k * elementSize;

                    if (isCubic)
                    {
                        int inOffset = outputStart + (k * 3) * elementSize;
                        int outOffset = outputStart + (k * 3 + 2) * elementSize;
                        if (animChannel.PointerUvComponent == 1)
                        {
                            animChannel.InScalarTangents.Add(GltfAnimationChannel.ReadScalarAt(
                                outputData, inOffset, outputAccessor.ComponentType, outputAccessor.Normalized));
                            animChannel.OutScalarTangents.Add(GltfAnimationChannel.ReadScalarAt(
                                outputData, outOffset, outputAccessor.ComponentType, outputAccessor.Normalized));
                        }
                        else
                        {
                            animChannel.InUvTangents.Add(new Vector2(
                                BitConverter.ToSingle(outputData, inOffset),
                                BitConverter.ToSingle(outputData, inOffset + 4)));
                            animChannel.OutUvTangents.Add(new Vector2(
                                BitConverter.ToSingle(outputData, outOffset),
                                BitConverter.ToSingle(outputData, outOffset + 4)));
                        }
                    }

                    if (animChannel.PointerUvComponent == 1)
                    {
                        animChannel.ScalarKeyframes.Add(GltfAnimationChannel.ReadScalarAt(
                            outputData, baseOffset, outputAccessor.ComponentType, outputAccessor.Normalized));
                    }
                    else
                    {
                        animChannel.UvKeyframes.Add(new Vector2(
                            BitConverter.ToSingle(outputData, baseOffset),
                            BitConverter.ToSingle(outputData, baseOffset + 4)));
                    }
                }
            }
            else if (isPointer && animChannel.PointerIsVisibility)
            {
                int keySize = ScalarKeySize(outputAccessor.ComponentType);
                int elements = isCubic ? inputCount * 3 : inputCount;
                if (!RangeFits(outputData, outputStart, elements, keySize, keySize))
                {
                    Log.Line("    visibility pointer keyframes read past the buffer, channel skipped");
                    return;
                }

                for (int k = 0; k < inputCount; k++)
                {
                                        animChannel.KeyframeTimes.Add(times[k]);

                    if (isCubic)
                    {
                        animChannel.InScalarTangents.Add(GltfAnimationChannel.ReadScalarAt(
                            outputData, outputStart + (k * 3) * keySize, outputAccessor.ComponentType, outputAccessor.Normalized));
                        animChannel.OutScalarTangents.Add(GltfAnimationChannel.ReadScalarAt(
                            outputData, outputStart + (k * 3 + 2) * keySize, outputAccessor.ComponentType, outputAccessor.Normalized));
                    }

                    int baseOffset = isCubic
                        ? outputStart + (k * 3 + 1) * keySize
                        : outputStart + k * keySize;

                    animChannel.ScalarKeyframes.Add(GltfAnimationChannel.ReadScalarAt(
                        outputData, baseOffset, outputAccessor.ComponentType, outputAccessor.Normalized));
                }
            }
            else if (isPointer)
            {
                int components = outputAccessor.Type == JsonGLTFAccessorType.VEC4 ? 4 : 3;
                animChannel.ColorComponents = components;
                int stride = components * 4;
                int elements = isCubic ? inputCount * 3 : inputCount;
                if (!RangeFits(outputData, outputStart, elements, stride, stride))
                {
                    Log.Line("    colour pointer keyframes read past the buffer, channel skipped");
                    return;
                }

                for (int k = 0; k < inputCount; k++)
                {
                    float t = times[k];
                    animChannel.KeyframeTimes.Add(t);

                    int baseOffset = isCubic
                        ? outputStart + (k * 3) * stride
                        : outputStart + k * stride;

                    if (isCubic)
                    {
                        animChannel.InColorTangents.Add(GltfAnimationChannel.ReadColorAt(outputData, baseOffset, components));
                        animChannel.ColorKeyframes.Add(GltfAnimationChannel.ReadColorAt(outputData, baseOffset + stride, components));
                        animChannel.OutColorTangents.Add(GltfAnimationChannel.ReadColorAt(outputData, baseOffset + 2 * stride, components));
                    }
                    else
                    {
                        animChannel.ColorKeyframes.Add(GltfAnimationChannel.ReadColorAt(outputData, baseOffset, components));
                    }
                }
            }
            else if (animChannel.Path == "weights")
            {
                int keyCount = inputCount;
                int width = 0;
                if (keyCount > 0)
                {
                    int divisor = isCubic ? 3 * keyCount : keyCount;
                    width = divisor > 0 ? outputAccessor.Count / divisor : 0;
                }

                if (width <= 0)
                {
                    Log.Line("    morph weights channel: no target count to read, channel skipped");
                    return;
                }

                int stride = width * 4;
                int elements = keyCount * (isCubic ? 3 : 1);
                if (!RangeFits(outputData, outputStart, elements, stride, stride))
                {
                    Log.Line("    morph weight keyframes read past the buffer, channel skipped");
                    return;
                }

                for (int k = 0; k < keyCount; k++)
                {
                    animChannel.KeyframeTimes.Add(times[k]);

                    int element = isCubic ? k * 3 + 1 : k;
                    animChannel.WeightKeyframes.Add(
                        ReadWeightKey(outputData, outputStart + element * width * 4, width));

                    if (!isCubic) continue;

                    // Same tangent slots the viewer reads: element k*3 into OutWeightTangents and
                    // element k*3+2 into InWeightTangents. Sampling pairs Out[k] with In[k+1].
                    animChannel.OutWeightTangents.Add(
                        ReadWeightKey(outputData, outputStart + (k * 3) * width * 4, width));
                    animChannel.InWeightTangents.Add(
                        ReadWeightKey(outputData, outputStart + (k * 3 + 2) * width * 4, width));
                }
            }
            else if (animChannel.Path == "rotation")
            {
                int stride = 16;
                int elements = isCubic ? inputCount * 3 : inputCount;
                if (!RangeFits(outputData, outputStart, elements, stride, stride))
                {
                    Log.Line("    rotation keyframes read past the buffer, channel skipped");
                    return;
                }

                for (int k = 0; k < inputCount; k++)
                {
                    float t = times[k];
                    animChannel.KeyframeTimes.Add(t);

                    int baseOffset = isCubic
                        ? outputStart + (k * 3) * stride
                        : outputStart + k * stride;

                    if (isCubic)
                    {
                        animChannel.InQuatTangents.Add(new Quaternion(
                            BitConverter.ToSingle(outputData, baseOffset + 0),
                            BitConverter.ToSingle(outputData, baseOffset + 4),
                            BitConverter.ToSingle(outputData, baseOffset + 8),
                            BitConverter.ToSingle(outputData, baseOffset + 12)));
                        animChannel.QuaternionKeyframes.Add(new Quaternion(
                            BitConverter.ToSingle(outputData, baseOffset + 16),
                            BitConverter.ToSingle(outputData, baseOffset + 20),
                            BitConverter.ToSingle(outputData, baseOffset + 24),
                            BitConverter.ToSingle(outputData, baseOffset + 28)));
                        animChannel.OutQuatTangents.Add(new Quaternion(
                            BitConverter.ToSingle(outputData, baseOffset + 32),
                            BitConverter.ToSingle(outputData, baseOffset + 36),
                            BitConverter.ToSingle(outputData, baseOffset + 40),
                            BitConverter.ToSingle(outputData, baseOffset + 44)));
                    }
                    else
                    {
                        animChannel.QuaternionKeyframes.Add(new Quaternion(
                            BitConverter.ToSingle(outputData, baseOffset + 0),
                            BitConverter.ToSingle(outputData, baseOffset + 4),
                            BitConverter.ToSingle(outputData, baseOffset + 8),
                            BitConverter.ToSingle(outputData, baseOffset + 12)));
                    }
                }
            }
            else
            {
                int stride = 12;
                int elements = isCubic ? inputCount * 3 : inputCount;
                if (!RangeFits(outputData, outputStart, elements, stride, stride))
                {
                    Log.Line("    vector keyframes read past the buffer, channel skipped");
                    return;
                }

                for (int k = 0; k < inputCount; k++)
                {
                    float t = times[k];
                    animChannel.KeyframeTimes.Add(t);

                    int baseOffset = isCubic
                        ? outputStart + (k * 3) * stride
                        : outputStart + k * stride;

                    if (isCubic)
                    {
                        animChannel.InTangents.Add(new Vector3(
                            BitConverter.ToSingle(outputData, baseOffset + 0),
                            BitConverter.ToSingle(outputData, baseOffset + 4),
                            BitConverter.ToSingle(outputData, baseOffset + 8)));
                        animChannel.VectorKeyframes.Add(new Vector3(
                            BitConverter.ToSingle(outputData, baseOffset + 12),
                            BitConverter.ToSingle(outputData, baseOffset + 16),
                            BitConverter.ToSingle(outputData, baseOffset + 20)));
                        animChannel.OutTangents.Add(new Vector3(
                            BitConverter.ToSingle(outputData, baseOffset + 24),
                            BitConverter.ToSingle(outputData, baseOffset + 28),
                            BitConverter.ToSingle(outputData, baseOffset + 32)));
                    }
                    else
                    {
                        animChannel.VectorKeyframes.Add(new Vector3(
                            BitConverter.ToSingle(outputData, baseOffset + 0),
                            BitConverter.ToSingle(outputData, baseOffset + 4),
                            BitConverter.ToSingle(outputData, baseOffset + 8)));
                    }
                }
            }
        }

        // Binds a channel to its target node and to the mesh entries a weights channel drives.
        private static void LinkChannel(GltfModel model, JsonGLTFAnimationChannel channel,
            bool isPointer, GltfAnimationChannel animChannel)
        {
            if (isPointer) return;

            if (channel.Target.Node.HasValue &&
                channel.Target.Node.Value >= 0 && channel.Target.Node.Value < model.Nodes.Count)
            {
                animChannel.NodeIndex = channel.Target.Node.Value;

                if (channel.Target.Path == "weights")
                {
                    foreach (GltfMesh mesh in model.Meshes)
                        if (mesh.HasMorphTargets && mesh.SourceNodeIndex == animChannel.NodeIndex)
                            animChannel.WeightMeshIndices.Add(mesh.MeshIndex);
                }
            }
        }
    }
}
