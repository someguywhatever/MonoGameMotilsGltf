using System;
using System.Collections.Generic;
using System.Numerics;

namespace MonoGame.Motils.Gltf.Core
{
    // One parsed animation channel: sampled keyframes plus what they drive.
    public class GltfAnimationChannel
    {
        // Target node for translation, rotation, scale and weights channels; -1 when none.
        public int NodeIndex { get; set; } = -1;
        public string Path { get; set; }

        // KHR_animation_pointer: a material or node property instead of a node transform.
        public string Pointer { get; set; }
        public int PointerMaterial { get; set; } = -1;
        public bool PointerIsVisibility { get; set; }
        public int PointerNodeIndex { get; set; } = -1;
        public bool PointerIsUvTransform { get; set; }
        public string PointerUvSlot { get; set; }
        public int PointerUvComponent { get; set; }

        public List<float> KeyframeTimes { get; set; } = new List<float>();
        public List<Vector3> VectorKeyframes { get; set; } = new List<Vector3>();
        public List<Quaternion> QuaternionKeyframes { get; set; } = new List<Quaternion>();
        public List<Vector3> InTangents { get; set; } = new List<Vector3>();
        public List<Vector3> OutTangents { get; set; } = new List<Vector3>();
        public List<Quaternion> InQuatTangents { get; set; } = new List<Quaternion>();
        public List<Quaternion> OutQuatTangents { get; set; } = new List<Quaternion>();
        public List<Vector4> ColorKeyframes { get; set; } = new List<Vector4>();
        public List<Vector4> InColorTangents { get; set; } = new List<Vector4>();
        public List<Vector4> OutColorTangents { get; set; } = new List<Vector4>();
        public List<float> ScalarKeyframes { get; set; } = new List<float>();
        public List<float> InScalarTangents { get; set; } = new List<float>();
        public List<float> OutScalarTangents { get; set; } = new List<float>();
        public List<Vector2> UvKeyframes { get; set; } = new List<Vector2>();
        public List<Vector2> InUvTangents { get; set; } = new List<Vector2>();
        public List<Vector2> OutUvTangents { get; set; } = new List<Vector2>();
        public List<float[]> WeightKeyframes { get; set; } = new List<float[]>();
        public List<float[]> InWeightTangents { get; set; } = new List<float[]>();
        public List<float[]> OutWeightTangents { get; set; } = new List<float[]>();

        // The runtime mesh entries a weights channel drives (meshes hung off its node).
        public List<int> WeightMeshIndices { get; set; } = new List<int>();

        public string Interpolation { get; set; } = "LINEAR";

        // Colour pointer channels: 3 for VEC3 colours, 4 for VEC4 (baseColorFactor).
        public int ColorComponents { get; set; } = 4;

        // KHR_animation_pointer names the texture info; this turns it into the slot the draw code uses.
        public static string UvSlotForTextureName(string textureName)
        {
            switch (textureName)
            {
                case "baseColorTexture": return "BaseColor";
                case "metallicRoughnessTexture": return "MetalRough";
                case "normalTexture": return "Normal";
                case "emissiveTexture": return "Emissive";
                case "occlusionTexture": return "Occlusion";
                case "specularTexture":
                case "specularColorTexture": return "Specular";
                case "clearcoatTexture":
                case "clearcoatRoughnessTexture": return "Clearcoat";
                case "clearcoatNormalTexture": return "ClearcoatNormal";
                case "sheenColorTexture":
                case "sheenRoughnessTexture": return "Sheen";
                case "iridescenceTexture":
                case "iridescenceThicknessTexture": return "Iridescence";
                case "anisotropyTexture": return "Anisotropy";
                case "transmissionTexture": return "Transmission";
                case "thicknessTexture": return "Thickness";
                case "diffuseTransmissionTexture":
                case "diffuseTransmissionColorTexture": return "DiffuseTransmission";
                default: return null;
            }
        }

        // A VEC3 colour has no alpha in the file; a missing alpha means opaque.
        public static Vector4 ReadColorAt(byte[] data, int offset, int components)
        {
            float r = BitConverter.ToSingle(data, offset);
            float g = BitConverter.ToSingle(data, offset + 4);
            float b = BitConverter.ToSingle(data, offset + 8);
            float a = components > 3 ? BitConverter.ToSingle(data, offset + 12) : 1.0f;
            return new Vector4(r, g, b, a);
        }

        // A visibility or UV rotation key is one scalar and may be an integer or a float.
        public static float ReadScalarAt(byte[] data, int offset, JsonGLTFComponentType componentType, bool normalized)
        {
            switch (componentType)
            {
                case JsonGLTFComponentType.UnsignedByte:
                    return normalized ? data[offset] / 255f : data[offset];
                case JsonGLTFComponentType.Byte:
                    { sbyte v = (sbyte)data[offset]; return normalized ? v / 127f : v; }
                case JsonGLTFComponentType.UnsignedShort:
                    return normalized ? BitConverter.ToUInt16(data, offset) / 65535f : BitConverter.ToUInt16(data, offset);
                case JsonGLTFComponentType.Short:
                    { short v = BitConverter.ToInt16(data, offset); return normalized ? v / 32767f : v; }
                case JsonGLTFComponentType.UnsignedInt:
                    return BitConverter.ToUInt32(data, offset);
                default:
                    return BitConverter.ToSingle(data, offset);
            }
        }
    }

    // A clip: name, time range and channels. Sample() is pure; it does not change the model.
    public class GltfAnimation
    {
        public string Name { get; set; }

        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }

        // Keyframes can start below zero; StartTime carries the clip's own origin.
        public float StartTime { get; set; }
        public float Duration { get; set; }
        public List<GltfAnimationChannel> Channels { get; set; } = new List<GltfAnimationChannel>();

        // Index in the source file's animations array, or -1 for a clip made by AddAnimation.
        public int SourceAnimationIndex { get; set; } = -1;

        // True when a clip was changed or created. An untouched clip keeps its original
        // JSON and bytes on save; an edited or added clip is rebuilt.
        public bool IsEdited { get; private set; }
        public bool IsAdded { get; internal set; }

        public void MarkEdited() => IsEdited = true;

        public GltfPose Sample(float time, bool loop = true)
        {
            float sampleTime;
            if (loop && Duration > 0)
            {
                sampleTime = time % Duration;
                if (sampleTime < 0) sampleTime += Duration;
                sampleTime += StartTime;
            }
            else
            {
                sampleTime = Math.Clamp(time, 0f, Duration) + StartTime;
            }

            var pose = new GltfPose { Time = sampleTime, AnimationIndex = -1 };

            foreach (GltfAnimationChannel channel in Channels)
            {
                if (channel.Pointer != null)
                {
                    SamplePointer(channel, sampleTime, pose);
                    continue;
                }

                if (channel.WeightKeyframes.Count > 0)
                {
                    float[] weights = InterpolateWeights(channel, sampleTime);
                    if (weights != null)
                        pose.Entries.Add(new GltfPoseEntry
                        {
                            Kind = GltfPoseEntryKind.MorphWeights,
                            Channel = channel,
                            Weights = weights
                        });
                    continue;
                }

                if (channel.NodeIndex < 0) continue;

                switch (channel.Path)
                {
                    case "translation":
                        pose.Entries.Add(new GltfPoseEntry
                        {
                            Kind = GltfPoseEntryKind.NodeTransform,
                            Channel = channel,
                            NodeIndex = channel.NodeIndex,
                            Path = channel.Path,
                            Vector = InterpolateVector(channel, sampleTime)
                        });
                        break;
                    case "rotation":
                        pose.Entries.Add(new GltfPoseEntry
                        {
                            Kind = GltfPoseEntryKind.NodeTransform,
                            Channel = channel,
                            NodeIndex = channel.NodeIndex,
                            Path = channel.Path,
                            Rotation = InterpolateQuaternion(channel, sampleTime)
                        });
                        break;
                    case "scale":
                        pose.Entries.Add(new GltfPoseEntry
                        {
                            Kind = GltfPoseEntryKind.NodeTransform,
                            Channel = channel,
                            NodeIndex = channel.NodeIndex,
                            Path = channel.Path,
                            Vector = InterpolateVector(channel, sampleTime)
                        });
                        break;
                }
            }

            return pose;
        }

        private static void SamplePointer(GltfAnimationChannel channel, float time, GltfPose pose)
        {
            if (channel.PointerIsUvTransform)
            {
                var entry = new GltfPoseEntry
                {
                    Kind = GltfPoseEntryKind.UvTransform,
                    Channel = channel,
                    MaterialIndex = channel.PointerMaterial,
                    UvSlot = channel.PointerUvSlot,
                    UvComponent = channel.PointerUvComponent
                };

                if (channel.PointerUvComponent == 1)
                    entry.Scalar = InterpolateScalar(channel, time);
                else
                    entry.UvVector = InterpolateVector2(channel, time);

                pose.Entries.Add(entry);
                return;
            }

            if (channel.PointerIsVisibility)
            {
                if (channel.PointerNodeIndex < 0 || channel.ScalarKeyframes.Count == 0) return;

                pose.Entries.Add(new GltfPoseEntry
                {
                    Kind = GltfPoseEntryKind.NodeVisibility,
                    Channel = channel,
                    NodeIndex = channel.PointerNodeIndex,
                    Scalar = InterpolateScalar(channel, time) >= 0.5f ? 1f : 0f
                });
                return;
            }

            if (channel.ColorKeyframes.Count == 0) return;

            pose.Entries.Add(new GltfPoseEntry
            {
                Kind = GltfPoseEntryKind.MaterialColor,
                Channel = channel,
                MaterialIndex = channel.PointerMaterial,
                Color = InterpolateColor(channel, time)
            });
        }

        private static float[] InterpolateWeights(GltfAnimationChannel channel, float time)
        {
            var times = channel.KeyframeTimes;
            var keys = channel.WeightKeyframes;
            int count = Math.Min(times.Count, keys.Count);
            if (count == 0) return null;
            if (count == 1) return keys[0];
            if (time <= times[0]) return keys[0];
            if (time >= times[count - 1]) return keys[count - 1];

            int k = 0;
            while (k < count - 1 && times[k + 1] < time) k++;

            if (channel.Interpolation == "STEP") return keys[k];

            float t0 = times[k];
            float t1 = times[k + 1];
            float dt = t1 - t0;
            float t = (dt > 0) ? (time - t0) / dt : 0f;

            float[] a = keys[k];
            float[] b = keys[k + 1];
            int width = Math.Min(a.Length, b.Length);
            var result = new float[width];

            if (channel.Interpolation == "CUBICSPLINE" &&
                channel.OutWeightTangents.Count > k && channel.InWeightTangents.Count > k + 1)
            {
                float t2 = t * t;
                float t3 = t2 * t;
                float h00 = 2f * t3 - 3f * t2 + 1f;
                float h10 = t3 - 2f * t2 + t;
                float h01 = -2f * t3 + 3f * t2;
                float h11 = t3 - t2;

                float[] outTan = channel.OutWeightTangents[k];
                float[] inTan = channel.InWeightTangents[k + 1];

                for (int i = 0; i < width; i++)
                {
                    float m0 = i < outTan.Length ? outTan[i] : 0f;
                    float m1 = i < inTan.Length ? inTan[i] : 0f;
                    result[i] = a[i] * h00 + m0 * (h10 * dt) + b[i] * h01 + m1 * (h11 * dt);
                }

                return result;
            }

            for (int i = 0; i < width; i++)
                result[i] = a[i] + (b[i] - a[i]) * t;

            return result;
        }

        private static Vector2 InterpolateVector2(GltfAnimationChannel channel, float time)
        {
            var times = channel.KeyframeTimes;
            var keys = channel.UvKeyframes;
            int count = Math.Min(times.Count, keys.Count);
            if (count == 0) return Vector2.Zero;
            if (count == 1) return keys[0];
            if (time <= times[0]) return keys[0];
            if (time >= times[count - 1]) return keys[count - 1];

            int k = 0;
            while (k < count - 1 && times[k + 1] < time) k++;

            if (channel.Interpolation == "STEP") return keys[k];

            float t0 = times[k];
            float t1 = times[k + 1];
            float dt = t1 - t0;
            float t = (dt > 0) ? (time - t0) / dt : 0f;

            if (channel.Interpolation == "CUBICSPLINE" &&
                channel.OutUvTangents.Count > k && channel.InUvTangents.Count > k + 1)
            {
                float t2 = t * t;
                float t3 = t2 * t;
                float h00 = 2f * t3 - 3f * t2 + 1f;
                float h10 = t3 - 2f * t2 + t;
                float h01 = -2f * t3 + 3f * t2;
                float h11 = t3 - t2;

                Vector2 v0 = keys[k];
                Vector2 outTan = channel.OutUvTangents[k];
                Vector2 v1 = keys[k + 1];
                Vector2 inTan = channel.InUvTangents[k + 1];
                return h00 * v0 + h10 * dt * outTan + h01 * v1 + h11 * dt * inTan;
            }

            return Vector2.Lerp(keys[k], keys[k + 1], t);
        }

        private static float InterpolateScalar(GltfAnimationChannel channel, float time)
        {
            var times = channel.KeyframeTimes;
            var keys = channel.ScalarKeyframes;
            int count = Math.Min(times.Count, keys.Count);
            if (count == 0) return 1f;
            if (count == 1) return keys[0];
            if (time <= times[0]) return keys[0];
            if (time >= times[count - 1]) return keys[count - 1];

            int k = 0;
            while (k < count - 1 && times[k + 1] < time) k++;

            if (channel.Interpolation == "STEP") return keys[k];

            float t0 = times[k];
            float t1 = times[k + 1];
            float dt = t1 - t0;
            float t = (dt > 0) ? (time - t0) / dt : 0f;

            if (channel.Interpolation == "CUBICSPLINE" &&
                channel.OutScalarTangents.Count > k && channel.InScalarTangents.Count > k + 1)
            {
                float t2 = t * t;
                float t3 = t2 * t;
                float h00 = 2f * t3 - 3f * t2 + 1f;
                float h10 = t3 - 2f * t2 + t;
                float h01 = -2f * t3 + 3f * t2;
                float h11 = t3 - t2;

                float v0 = keys[k];
                float outTan = channel.OutScalarTangents[k];
                float v1 = keys[k + 1];
                float inTan = channel.InScalarTangents[k + 1];
                return h00 * v0 + h10 * dt * outTan + h01 * v1 + h11 * dt * inTan;
            }

            return keys[k] + (keys[k + 1] - keys[k]) * t;
        }

        private static Vector4 InterpolateColor(GltfAnimationChannel channel, float time)
        {
            var times = channel.KeyframeTimes;
            var keys = channel.ColorKeyframes;
            int count = Math.Min(times.Count, keys.Count);
            if (count == 0) return Vector4.One;
            if (count == 1) return keys[0];
            if (time <= times[0]) return keys[0];
            if (time >= times[count - 1]) return keys[count - 1];

            int k = 0;
            while (k < count - 1 && times[k + 1] < time) k++;

            float t0 = times[k];
            float t1 = times[k + 1];
            float dt = t1 - t0;
            float t = (dt > 0) ? (time - t0) / dt : 0f;

            if (channel.Interpolation == "STEP")
                return keys[k];

            if (channel.Interpolation == "CUBICSPLINE" &&
                channel.OutColorTangents.Count > k && channel.InColorTangents.Count > k + 1)
            {
                float t2 = t * t;
                float t3 = t2 * t;
                float h00 = 2f * t3 - 3f * t2 + 1f;
                float h10 = t3 - 2f * t2 + t;
                float h01 = -2f * t3 + 3f * t2;
                float h11 = t3 - t2;

                Vector4 v0 = keys[k];
                Vector4 outTan = channel.OutColorTangents[k];
                Vector4 v1 = keys[k + 1];
                Vector4 inTan = channel.InColorTangents[k + 1];

                return v0 * h00 + outTan * (h10 * dt) + v1 * h01 + inTan * (h11 * dt);
            }

            return Vector4.Lerp(keys[k], keys[k + 1], t);
        }

        private static Vector3 InterpolateVector(GltfAnimationChannel channel, float time)
        {
            var times = channel.KeyframeTimes;
            var keys = channel.VectorKeyframes;
            int count = Math.Min(times.Count, keys.Count);
            if (count == 0) return Vector3.Zero;
            if (count == 1) return keys[0];
            if (time <= times[0]) return keys[0];
            if (time >= times[count - 1]) return keys[count - 1];

            int k = 0;
            while (k < count - 1 && times[k + 1] < time) k++;

            float t0 = times[k];
            float t1 = times[k + 1];
            float dt = t1 - t0;
            float t = (dt > 0) ? (time - t0) / dt : 0f;

            if (channel.Interpolation == "STEP")
                return keys[k];
            else if (channel.Interpolation == "CUBICSPLINE" &&
                     channel.OutTangents.Count > k && channel.InTangents.Count > k + 1)
            {
                float t2 = t * t;
                float t3 = t2 * t;
                float h00 = 2f * t3 - 3f * t2 + 1f;
                float h10 = t3 - 2f * t2 + t;
                float h01 = -2f * t3 + 3f * t2;
                float h11 = t3 - t2;

                Vector3 v0 = keys[k];
                Vector3 outTan = channel.OutTangents[k];
                Vector3 v1 = keys[k + 1];
                Vector3 inTan = channel.InTangents[k + 1];

                return h00 * v0 + h10 * dt * outTan + h01 * v1 + h11 * dt * inTan;
            }
            else
                return Vector3.Lerp(keys[k], keys[k + 1], t);
        }

        private static Quaternion InterpolateQuaternion(GltfAnimationChannel channel, float time)
        {
            var times = channel.KeyframeTimes;
            var keys = channel.QuaternionKeyframes;
            int count = Math.Min(times.Count, keys.Count);
            if (count == 0) return Quaternion.Identity;
            if (count == 1) return keys[0];
            if (time <= times[0]) return keys[0];
            if (time >= times[count - 1]) return keys[count - 1];

            int k = 0;
            while (k < count - 1 && times[k + 1] < time) k++;

            float t0 = times[k];
            float t1 = times[k + 1];
            float dt = t1 - t0;
            float t = (dt > 0) ? (time - t0) / dt : 0f;

            if (channel.Interpolation == "STEP")
                return keys[k];
            else if (channel.Interpolation == "CUBICSPLINE" &&
                     channel.OutQuatTangents.Count > k && channel.InQuatTangents.Count > k + 1)
            {
                float t2 = t * t;
                float t3 = t2 * t;
                float h00 = 2f * t3 - 3f * t2 + 1f;
                float h10 = t3 - 2f * t2 + t;
                float h01 = -2f * t3 + 3f * t2;
                float h11 = t3 - t2;

                Quaternion q0 = keys[k];
                Quaternion outTan = channel.OutQuatTangents[k];
                Quaternion q1 = keys[k + 1];
                Quaternion inTan = channel.InQuatTangents[k + 1];

                var result = new Quaternion(
                    h00 * q0.X + h10 * dt * outTan.X + h01 * q1.X + h11 * dt * inTan.X,
                    h00 * q0.Y + h10 * dt * outTan.Y + h01 * q1.Y + h11 * dt * inTan.Y,
                    h00 * q0.Z + h10 * dt * outTan.Z + h01 * q1.Z + h11 * dt * inTan.Z,
                    h00 * q0.W + h10 * dt * outTan.W + h01 * q1.W + h11 * dt * inTan.W);
                result = Quaternion.Normalize(result);
                return result;
            }
            else
                return Quaternion.Slerp(keys[k], keys[k + 1], t);
        }
    }

    public enum GltfPoseEntryKind
    {
        NodeTransform,
        NodeVisibility,
        MorphWeights,
        MaterialColor,
        UvTransform
    }

    // One sampled channel value. The host applies it to its own runtime objects.
    public sealed class GltfPoseEntry
    {
        public GltfPoseEntryKind Kind { get; set; }
        public GltfAnimationChannel Channel { get; set; }
        public int NodeIndex { get; set; } = -1;
        public int MaterialIndex { get; set; } = -1;
        public string Path { get; set; }

        public Vector3 Vector { get; set; }
        public Quaternion Rotation { get; set; } = Quaternion.Identity;
        public Vector4 Color { get; set; }
        public float Scalar { get; set; }
        public Vector2 UvVector { get; set; }
        public string UvSlot { get; set; }
        public int UvComponent { get; set; }
        public float[] Weights { get; set; }
    }

    // The sampled result of one clip at one time.
    public sealed class GltfPose
    {
        public int AnimationIndex { get; set; } = -1;
        public float Time { get; set; }
        public List<GltfPoseEntry> Entries { get; } = new List<GltfPoseEntry>();
    }
}
