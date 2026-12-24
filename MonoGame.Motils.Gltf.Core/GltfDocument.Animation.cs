using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Numerics;

namespace MonoGame.Motils.Gltf.Core
{
    // Animation clips at document level and the rebuild of edited or added clips on save.
    // Untouched clips keep their original JSON. Channels that target KHR_animation_pointer
    // are written again with their pointer, including node index remaps.
    public sealed partial class GltfDocument
    {
        public IReadOnlyList<GltfAnimation> Animations => Model.Animations;

        // Adds a new clip with no channels. Its keys are edited through GltfAnimationEdit.
        public GltfAnimation AddAnimation(string name)
        {
            var animation = new GltfAnimation
            {
                Name = string.IsNullOrEmpty(name) ? "Animation" : name,
                EditId = NewEditId(),
                SourceAnimationIndex = -1,
                IsAdded = true
            };
            animation.MarkEdited();
            Model.Animations.Add(animation);
            return animation;
        }

        public bool RemoveAnimation(GltfAnimation animation)
        {
            if (animation == null) return false;
            bool removed = Model.Animations.Remove(animation);
            if (removed) _identityChanged = true;
            return removed;
        }

        // ---- save ---------------------------------------------------------------------------

        // Called after SaveNodeReferences, so reused clips already have remapped node
        // indices and edited or added clips use the current document node indices.
        private void SaveAnimations(SaveContext ctx)
        {
            JsonArray sourceAnimations = ctx.Root["animations"] as JsonArray;
            int sourceCount = sourceAnimations?.Count ?? 0;
            List<GltfAnimation> animations = Model.Animations;

            var usedSource = new HashSet<int>();
            bool changed = false;
            foreach (GltfAnimation animation in animations)
            {
                if (animation == null) continue;
                if (animation.IsAdded)
                {
                    changed = true;
                    continue;
                }

                bool reusable = !animation.IsEdited &&
                                animation.SourceAnimationIndex >= 0 &&
                                animation.SourceAnimationIndex < sourceCount;
                if (reusable) usedSource.Add(animation.SourceAnimationIndex);
                else changed = true;
            }

            if (usedSource.Count != sourceCount) changed = true;
            if (!changed)
            {
                // An unchanged set in a different order still needs a rebuilt array.
                for (int i = 0; i < animations.Count; i++)
                {
                    GltfAnimation animation = animations[i];
                    if (animation == null) continue;
                    if (animation.IsAdded || animation.SourceAnimationIndex != i)
                    {
                        changed = true;
                        break;
                    }
                }
            }
            if (!changed) return;

            var built = new JsonArray();
            foreach (GltfAnimation animation in animations)
            {
                if (animation == null) continue;

                bool reusable = !animation.IsAdded && !animation.IsEdited &&
                                animation.SourceAnimationIndex >= 0 &&
                                animation.SourceAnimationIndex < sourceCount;
                if (reusable)
                {
                    built.Add(sourceAnimations[animation.SourceAnimationIndex].DeepClone());
                    continue;
                }

                built.Add(BuildAnimationJson(ctx, animation));
            }

            if (built.Count == 0) ctx.Root.Remove("animations");
            else ctx.Root["animations"] = built;
            ctx.JsonChanged = true;
        }

        private JsonObject BuildAnimationJson(SaveContext ctx, GltfAnimation animation)
        {
            if (animation.Channels == null || animation.Channels.Count == 0)
                throw new InvalidOperationException($"Animation '{animation.Name}' has no channels. Add a channel or remove the clip before saving.");

            var channels = new JsonArray();
            var samplers = new JsonArray();

            foreach (GltfAnimationChannel channel in animation.Channels)
            {
                if (channel == null) continue;

                JsonObject sampler = BuildSamplerJson(ctx, channel, animation);
                JsonObject channelJson = BuildChannelJson(channel);
                channelJson["sampler"] = samplers.Count;
                channels.Add(channelJson);
                samplers.Add(sampler);
            }

            if (channels.Count == 0)
                throw new InvalidOperationException($"Animation '{animation.Name}' has no channels to save.");

            var json = new JsonObject();
            if (!string.IsNullOrEmpty(animation.Name)) json["name"] = animation.Name;
            json["channels"] = channels;
            json["samplers"] = samplers;
            return json;
        }

        private JsonObject BuildChannelJson(GltfAnimationChannel channel)
        {
            var target = new JsonObject();

            if (channel.Pointer != null)
            {
                if (channel.PointerIsVisibility || channel.Pointer.StartsWith("/nodes/", StringComparison.Ordinal))
                {
                    if (channel.PointerNodeIndex < 0 || channel.PointerNodeIndex >= _nodes.Count)
                        throw new InvalidOperationException(
                            $"Animation channel pointer '{channel.Pointer}' targets a node that is not in the document.");
                }

                target["path"] = "pointer";
                target["extensions"] = new JsonObject
                {
                    ["KHR_animation_pointer"] = new JsonObject
                    {
                        ["pointer"] = SavePointerText(channel)
                    }
                };
                return new JsonObject { ["target"] = target };
            }

            if (channel.NodeIndex < 0 || channel.NodeIndex >= _nodes.Count)
                throw new InvalidOperationException(
                    $"Animation channel '{channel.Path}' targets node {channel.NodeIndex}, which is not in the document. Remove the channel or fix its target.");

            string path = channel.Path;
            if (path != "translation" && path != "rotation" && path != "scale" && path != "weights")
                throw new NotSupportedException($"Animation channel path '{path}' cannot be saved by the document.");

            target["node"] = channel.NodeIndex;
            target["path"] = path;
            return new JsonObject { ["target"] = target };
        }

        // Pointer text with the current node index. Material index is unchanged because
        // material removal does not renumber materials.
        private static string SavePointerText(GltfAnimationChannel channel)
        {
            string pointer = channel.Pointer;
            if (string.IsNullOrEmpty(pointer)) throw new InvalidOperationException("Animation pointer channel has no pointer text.");

            const string prefix = "/nodes/";
            if (pointer.StartsWith(prefix, StringComparison.Ordinal))
            {
                int start = prefix.Length;
                int end = pointer.IndexOf('/', start);
                string tail = end < 0 ? string.Empty : pointer.Substring(end);
                return prefix + channel.PointerNodeIndex + tail;
            }

            return pointer;
        }

        private JsonObject BuildSamplerJson(SaveContext ctx, GltfAnimationChannel channel, GltfAnimation animation)
        {
            string interpolation = channel.Interpolation ?? GltfAnimationEdit.Linear;
            if (!GltfAnimationEdit.IsValidInterpolation(interpolation))
                throw new InvalidOperationException(
                    $"Animation '{animation.Name}' channel uses interpolation '{interpolation}'. Use STEP, LINEAR or CUBICSPLINE.");

            List<float> times = channel.KeyframeTimes;
            if (times == null || times.Count == 0)
                throw new InvalidOperationException(
                    $"Animation '{animation.Name}' has a channel with no keys. Add a key or remove the channel before saving.");

            bool cubic = interpolation == GltfAnimationEdit.CubicSpline;
            int keyCount = times.Count;

            byte[] inputBytes = new byte[keyCount * 4];
            float minTime = float.MaxValue;
            float maxTime = float.MinValue;
            for (int i = 0; i < keyCount; i++)
            {
                float time = times[i];
                if (time < minTime) minTime = time;
                if (time > maxTime) maxTime = time;
                WriteFloat(inputBytes, i * 4, time);
            }
            int inputAccessor = ctx.AddAccessor(inputBytes, "SCALAR", 5126, keyCount, null,
                new[] { minTime }, new[] { maxTime });

            int outputAccessor;
            if (channel.Pointer != null)
            {
                outputAccessor = BuildPointerOutput(ctx, channel, keyCount, cubic, animation.Name);
            }
            else
            {
                switch (channel.Path)
                {
                    case "translation":
                    case "scale":
                        outputAccessor = BuildVectorOutput(ctx, channel, keyCount, cubic, animation.Name);
                        break;
                    case "rotation":
                        outputAccessor = BuildRotationOutput(ctx, channel, keyCount, cubic, animation.Name);
                        break;
                    case "weights":
                        outputAccessor = BuildWeightsOutput(ctx, channel, keyCount, cubic, animation.Name);
                        break;
                    default:
                        throw new NotSupportedException($"Animation channel path '{channel.Path}' cannot be saved by the document.");
                }
            }

            return new JsonObject
            {
                ["input"] = inputAccessor,
                ["interpolation"] = interpolation,
                ["output"] = outputAccessor
            };
        }

        private static int BuildVectorOutput(SaveContext ctx, GltfAnimationChannel channel, int keyCount, bool cubic,
            string animationName)
        {
            List<Vector3> keys = channel.VectorKeyframes;
            if (keys == null || keys.Count != keyCount)
                throw new InvalidOperationException(
                    $"Animation '{animationName}' channel '{channel.Path}' has {keys?.Count ?? 0} values for {keyCount} key times.");

            int stride = cubic ? 3 : 1;
            byte[] bytes = new byte[keyCount * stride * 12];
            int at = 0;
            for (int k = 0; k < keyCount; k++)
            {
                if (!cubic)
                {
                    WriteVector3(bytes, at, keys[k]);
                    at += 12;
                    continue;
                }

                WriteVector3(bytes, at, channel.InTangents.Count > k ? channel.InTangents[k] : Vector3.Zero);
                WriteVector3(bytes, at + 12, keys[k]);
                WriteVector3(bytes, at + 24, channel.OutTangents.Count > k ? channel.OutTangents[k] : Vector3.Zero);
                at += 36;
            }

            return ctx.AddAccessor(bytes, "VEC3", 5126, keyCount * stride, null);
        }

        private static int BuildRotationOutput(SaveContext ctx, GltfAnimationChannel channel, int keyCount, bool cubic,
            string animationName)
        {
            List<Quaternion> keys = channel.QuaternionKeyframes;
            if (keys == null || keys.Count != keyCount)
                throw new InvalidOperationException(
                    $"Animation '{animationName}' rotation channel has {keys?.Count ?? 0} values for {keyCount} key times.");

            int stride = cubic ? 3 : 1;
            byte[] bytes = new byte[keyCount * stride * 16];
            int at = 0;
            Quaternion zero = new Quaternion(0f, 0f, 0f, 0f);
            for (int k = 0; k < keyCount; k++)
            {
                if (!cubic)
                {
                    WriteQuaternion(bytes, at, keys[k]);
                    at += 16;
                    continue;
                }

                WriteQuaternion(bytes, at, channel.InQuatTangents.Count > k ? channel.InQuatTangents[k] : zero);
                WriteQuaternion(bytes, at + 16, keys[k]);
                WriteQuaternion(bytes, at + 32, channel.OutQuatTangents.Count > k ? channel.OutQuatTangents[k] : zero);
                at += 48;
            }

            return ctx.AddAccessor(bytes, "VEC4", 5126, keyCount * stride, null);
        }

        private static int BuildWeightsOutput(SaveContext ctx, GltfAnimationChannel channel, int keyCount, bool cubic,
            string animationName)
        {
            List<float[]> keys = channel.WeightKeyframes;
            if (keys == null || keys.Count != keyCount)
                throw new InvalidOperationException(
                    $"Animation '{animationName}' weights channel has {keys?.Count ?? 0} values for {keyCount} key times.");

            int width = keys[0]?.Length ?? 0;
            if (width == 0) throw new InvalidOperationException($"Animation '{animationName}' weights channel has empty keys.");
            for (int k = 0; k < keyCount; k++)
                if (keys[k] == null || keys[k].Length != width)
                    throw new InvalidOperationException($"Animation '{animationName}' weights channel keys have different widths.");

            int stride = cubic ? 3 : 1;
            byte[] bytes = new byte[keyCount * stride * width * 4];
            int at = 0;
            for (int k = 0; k < keyCount; k++)
            {
                if (!cubic)
                {
                    WriteWeights(bytes, at, keys[k]);
                    at += width * 4;
                    continue;
                }

                // Matches the loader's slot order: first slot uses OutWeightTangents,
                // middle uses the key, last uses InWeightTangents.
                WriteWeights(bytes, at, WeightTangent(channel.OutWeightTangents, k, width));
                WriteWeights(bytes, at + width * 4, keys[k]);
                WriteWeights(bytes, at + width * 8, WeightTangent(channel.InWeightTangents, k, width));
                at += width * 12;
            }

            return ctx.AddAccessor(bytes, "SCALAR", 5126, keyCount * stride * width, null);
        }

        private static float[] WeightTangent(List<float[]> tangents, int index, int width)
        {
            if (tangents != null && index < tangents.Count && tangents[index] != null &&
                tangents[index].Length == width)
            {
                return tangents[index];
            }
            return new float[width];
        }

        private static int BuildPointerOutput(SaveContext ctx, GltfAnimationChannel channel, int keyCount, bool cubic,
            string animationName)
        {
            if (channel.PointerIsUvTransform && channel.PointerUvComponent != 1)
            {
                List<Vector2> keys = channel.UvKeyframes;
                if (keys == null || keys.Count != keyCount)
                    throw new InvalidOperationException(
                        $"Animation '{animationName}' UV channel has {keys?.Count ?? 0} values for {keyCount} key times.");

                int stride = cubic ? 3 : 1;
                byte[] bytes = new byte[keyCount * stride * 8];
                int at = 0;
                for (int k = 0; k < keyCount; k++)
                {
                    if (cubic)
                    {
                        Vector2 inTan = k < channel.InUvTangents.Count ? channel.InUvTangents[k] : Vector2.Zero;
                        Vector2 outTan = k < channel.OutUvTangents.Count ? channel.OutUvTangents[k] : Vector2.Zero;
                        WriteFloat(bytes, at, inTan.X);
                        WriteFloat(bytes, at + 4, inTan.Y);
                        WriteFloat(bytes, at + 8, keys[k].X);
                        WriteFloat(bytes, at + 12, keys[k].Y);
                        WriteFloat(bytes, at + 16, outTan.X);
                        WriteFloat(bytes, at + 20, outTan.Y);
                        at += 24;
                    }
                    else
                    {
                        WriteFloat(bytes, at, keys[k].X);
                        WriteFloat(bytes, at + 4, keys[k].Y);
                        at += 8;
                    }
                }
                return ctx.AddAccessor(bytes, "VEC2", 5126, keyCount * stride, null);
            }

            if (channel.PointerIsVisibility || channel.PointerIsUvTransform)
            {
                List<float> keys = channel.ScalarKeyframes;
                if (keys == null || keys.Count != keyCount)
                    throw new InvalidOperationException(
                        $"Animation '{animationName}' scalar channel has {keys?.Count ?? 0} values for {keyCount} key times.");

                int stride = cubic ? 3 : 1;
                byte[] bytes = new byte[keyCount * stride * 4];
                int at = 0;
                for (int k = 0; k < keyCount; k++)
                {
                    if (cubic)
                    {
                        float inTan = k < channel.InScalarTangents.Count ? channel.InScalarTangents[k] : 0f;
                        float outTan = k < channel.OutScalarTangents.Count ? channel.OutScalarTangents[k] : 0f;
                        WriteFloat(bytes, at, inTan);
                        WriteFloat(bytes, at + 4, keys[k]);
                        WriteFloat(bytes, at + 8, outTan);
                        at += 12;
                    }
                    else
                    {
                        WriteFloat(bytes, at, keys[k]);
                        at += 4;
                    }
                }
                return ctx.AddAccessor(bytes, "SCALAR", 5126, keyCount * stride, null);
            }

            List<Vector4> colors = channel.ColorKeyframes;
            if (colors == null || colors.Count != keyCount)
                throw new InvalidOperationException(
                    $"Animation '{animationName}' colour channel has {colors?.Count ?? 0} values for {keyCount} key times.");

            int components = channel.ColorComponents == 3 ? 3 : 4;
            int strideColors = cubic ? 3 : 1;
            byte[] colorBytes = new byte[keyCount * strideColors * components * 4];
            int cursor = 0;
            for (int k = 0; k < keyCount; k++)
            {
                if (cubic)
                {
                    WriteColor(colorBytes, cursor, channel.InColorTangents.Count > k ? channel.InColorTangents[k] : Vector4.Zero, components);
                    WriteColor(colorBytes, cursor + components * 4, colors[k], components);
                    WriteColor(colorBytes, cursor + components * 8, channel.OutColorTangents.Count > k ? channel.OutColorTangents[k] : Vector4.Zero, components);
                    cursor += components * 12;
                }
                else
                {
                    WriteColor(colorBytes, cursor, colors[k], components);
                    cursor += components * 4;
                }
            }

            return ctx.AddAccessor(colorBytes, components == 3 ? "VEC3" : "VEC4", 5126, keyCount * strideColors, null);
        }

        private static void WriteFloat(byte[] bytes, int offset, float value)
        {
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, bytes, offset, 4);
        }

        private static void WriteVector3(byte[] bytes, int offset, Vector3 value)
        {
            WriteFloat(bytes, offset, value.X);
            WriteFloat(bytes, offset + 4, value.Y);
            WriteFloat(bytes, offset + 8, value.Z);
        }

        private static void WriteQuaternion(byte[] bytes, int offset, Quaternion value)
        {
            WriteFloat(bytes, offset, value.X);
            WriteFloat(bytes, offset + 4, value.Y);
            WriteFloat(bytes, offset + 8, value.Z);
            WriteFloat(bytes, offset + 12, value.W);
        }

        private static void WriteColor(byte[] bytes, int offset, Vector4 value, int components)
        {
            WriteFloat(bytes, offset, value.X);
            WriteFloat(bytes, offset + 4, value.Y);
            WriteFloat(bytes, offset + 8, value.Z);
            if (components >= 4) WriteFloat(bytes, offset + 12, value.W);
        }

        private static void WriteWeights(byte[] bytes, int offset, float[] weights)
        {
            for (int i = 0; i < weights.Length; i++) WriteFloat(bytes, offset + i * 4, weights[i]);
        }
    }
}
