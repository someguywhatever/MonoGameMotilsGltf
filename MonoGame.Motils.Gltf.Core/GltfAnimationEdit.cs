using System;
using System.Collections.Generic;
using System.Numerics;

namespace MonoGame.Motils.Gltf.Core
{
    // CPU animation edit helpers. They change one GltfAnimation in the loaded model and
    // mark it edited, so the next save rebuilds only that clip. Loaded untouched clips
    // keep their original JSON and bytes.
    public static class GltfAnimationEdit
    {
        public const string Step = "STEP";
        public const string Linear = "LINEAR";
        public const string CubicSpline = "CUBICSPLINE";

        private static readonly string[] NodePaths = { "translation", "rotation", "scale", "weights" };

        public static bool IsValidInterpolation(string interpolation) =>
            interpolation == Step || interpolation == Linear || interpolation == CubicSpline;

        private static void RequireInterpolation(string interpolation)
        {
            if (!IsValidInterpolation(interpolation))
                throw new ArgumentException($"Interpolation '{interpolation}' is not STEP, LINEAR or CUBICSPLINE.", nameof(interpolation));
        }

        // Adds a node channel. path is translation, rotation, scale or weights. The
        // channel starts with no keys; use InsertKey to add them.
        public static GltfAnimationChannel AddChannel(GltfAnimation animation, int nodeIndex, string path,
            string interpolation = Linear)
        {
            if (animation == null) throw new ArgumentNullException(nameof(animation));
            if (nodeIndex < 0) throw new ArgumentOutOfRangeException(nameof(nodeIndex), "A channel needs a target node.");
            if (Array.IndexOf(NodePaths, path) < 0)
                throw new ArgumentException($"Path '{path}' is not translation, rotation, scale or weights.", nameof(path));
            RequireInterpolation(interpolation);

            var channel = new GltfAnimationChannel
            {
                NodeIndex = nodeIndex,
                Path = path,
                Interpolation = interpolation
            };
            animation.Channels.Add(channel);
            animation.MarkEdited();
            return channel;
        }

        public static bool RemoveChannel(GltfAnimation animation, GltfAnimationChannel channel)
        {
            if (animation == null) throw new ArgumentNullException(nameof(animation));
            if (channel == null || !animation.Channels.Remove(channel)) return false;
            animation.MarkEdited();
            return true;
        }

        public static void SetInterpolation(GltfAnimation animation, GltfAnimationChannel channel, string interpolation)
        {
            if (animation == null) throw new ArgumentNullException(nameof(animation));
            if (channel == null) throw new ArgumentNullException(nameof(channel));
            RequireInterpolation(interpolation);

            channel.Interpolation = interpolation;
            if (interpolation == CubicSpline) PadTangents(channel);
            animation.MarkEdited();
        }

        // ---- insert keys ---------------------------------------------------------------

        // Translation, scale and colour keys. Path decides where the value is stored.
        public static int InsertKey(GltfAnimation animation, GltfAnimationChannel channel, float time, Vector3 value)
        {
            RequireChannel(animation, channel);
            ChannelKind kind = KindOf(channel);
            if (kind != ChannelKind.Vector && kind != ChannelKind.Color && kind != ChannelKind.Uv)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take a Vector3 key.");

            int index = InsertTime(channel.KeyframeTimes, time);
            if (kind == ChannelKind.Vector) channel.VectorKeyframes.Insert(index, value);
            else if (kind == ChannelKind.Uv) channel.UvKeyframes.Insert(index, new Vector2(value.X, value.Y));
            else channel.ColorKeyframes.Insert(index, new Vector4(value, 1f));
            InsertTangents(channel, kind, index);
            RecalculateTiming(animation);
            return index;
        }

        public static int InsertKey(GltfAnimation animation, GltfAnimationChannel channel, float time, Quaternion value)
        {
            RequireChannel(animation, channel);
            ChannelKind kind = KindOf(channel);
            if (kind != ChannelKind.Rotation)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take a Quaternion key.");

            int index = InsertTime(channel.KeyframeTimes, time);
            channel.QuaternionKeyframes.Insert(index, value);
            InsertTangents(channel, kind, index);
            RecalculateTiming(animation);
            return index;
        }

        public static int InsertKey(GltfAnimation animation, GltfAnimationChannel channel, float time, float[] weights)
        {
            RequireChannel(animation, channel);
            ChannelKind kind = KindOf(channel);
            if (kind != ChannelKind.Weights)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take morph weights.");
            if (weights == null || weights.Length == 0)
                throw new ArgumentException("Morph weights are required.", nameof(weights));

            if (channel.WeightKeyframes.Count > 0 && channel.WeightKeyframes[0] != null &&
                channel.WeightKeyframes[0].Length != weights.Length)
            {
                throw new ArgumentException(
                    $"Morph weight width {weights.Length} does not match the channel width {channel.WeightKeyframes[0].Length}.",
                    nameof(weights));
            }

            int index = InsertTime(channel.KeyframeTimes, time);
            channel.WeightKeyframes.Insert(index, (float[])weights.Clone());
            InsertTangents(channel, kind, index);
            RecalculateTiming(animation);
            return index;
        }

        public static int InsertKey(GltfAnimation animation, GltfAnimationChannel channel, float time, float scalar)
        {
            RequireChannel(animation, channel);
            ChannelKind kind = KindOf(channel);
            if (kind != ChannelKind.Scalar)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take a scalar key.");

            int index = InsertTime(channel.KeyframeTimes, time);
            channel.ScalarKeyframes.Insert(index, scalar);
            InsertTangents(channel, kind, index);
            RecalculateTiming(animation);
            return index;
        }

        public static int InsertKey(GltfAnimation animation, GltfAnimationChannel channel, float time, Vector4 color)
        {
            RequireChannel(animation, channel);
            if (KindOf(channel) != ChannelKind.Color)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take a colour key.");

            int index = InsertTime(channel.KeyframeTimes, time);
            channel.ColorKeyframes.Insert(index, color);
            InsertTangents(channel, ChannelKind.Color, index);
            RecalculateTiming(animation);
            return index;
        }

        // ---- edit and remove keys ------------------------------------------------------

        public static bool RemoveKey(GltfAnimation animation, GltfAnimationChannel channel, int keyIndex)
        {
            RequireChannel(animation, channel);
            if (keyIndex < 0 || keyIndex >= channel.KeyframeTimes.Count) return false;

            channel.KeyframeTimes.RemoveAt(keyIndex);
            RemoveFrom(channel.VectorKeyframes, keyIndex);
            RemoveFrom(channel.QuaternionKeyframes, keyIndex);
            RemoveFrom(channel.ScalarKeyframes, keyIndex);
            RemoveFrom(channel.UvKeyframes, keyIndex);
            RemoveFrom(channel.ColorKeyframes, keyIndex);
            RemoveFrom(channel.WeightKeyframes, keyIndex);
            RemoveFrom(channel.InTangents, keyIndex);
            RemoveFrom(channel.OutTangents, keyIndex);
            RemoveFrom(channel.InQuatTangents, keyIndex);
            RemoveFrom(channel.OutQuatTangents, keyIndex);
            RemoveFrom(channel.InColorTangents, keyIndex);
            RemoveFrom(channel.OutColorTangents, keyIndex);
            RemoveFrom(channel.InScalarTangents, keyIndex);
            RemoveFrom(channel.OutScalarTangents, keyIndex);
            RemoveFrom(channel.InUvTangents, keyIndex);
            RemoveFrom(channel.OutUvTangents, keyIndex);
            RemoveFrom(channel.InWeightTangents, keyIndex);
            RemoveFrom(channel.OutWeightTangents, keyIndex);
            RecalculateTiming(animation);
            return true;
        }

        // Moves a key to a new time and keeps the channel sorted by time.
        public static bool SetKeyTime(GltfAnimation animation, GltfAnimationChannel channel, int keyIndex, float time)
        {
            RequireChannel(animation, channel);
            if (keyIndex < 0 || keyIndex >= channel.KeyframeTimes.Count) return false;

            channel.KeyframeTimes[keyIndex] = time;
            SortKeys(channel);
            RecalculateTiming(animation);
            return true;
        }

        public static bool SetKeyValue(GltfAnimation animation, GltfAnimationChannel channel, int keyIndex, Vector3 value)
        {
            RequireChannel(animation, channel);
            ChannelKind kind = KindOf(channel);
            if (keyIndex < 0 || keyIndex >= channel.KeyframeTimes.Count) return false;

            if (kind == ChannelKind.Vector)
            {
                if (keyIndex >= channel.VectorKeyframes.Count) return false;
                channel.VectorKeyframes[keyIndex] = value;
            }
            else if (kind == ChannelKind.Uv)
            {
                if (keyIndex >= channel.UvKeyframes.Count) return false;
                channel.UvKeyframes[keyIndex] = new Vector2(value.X, value.Y);
            }
            else if (kind == ChannelKind.Color)
            {
                if (keyIndex >= channel.ColorKeyframes.Count) return false;
                Vector4 old = channel.ColorKeyframes[keyIndex];
                channel.ColorKeyframes[keyIndex] = new Vector4(value, old.W);
            }
            else
            {
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take a Vector3 key.");
            }

            animation.MarkEdited();
            return true;
        }

        public static bool SetKeyValue(GltfAnimation animation, GltfAnimationChannel channel, int keyIndex, Quaternion value)
        {
            RequireChannel(animation, channel);
            if (KindOf(channel) != ChannelKind.Rotation)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take a Quaternion key.");
            if (keyIndex < 0 || keyIndex >= channel.QuaternionKeyframes.Count) return false;

            channel.QuaternionKeyframes[keyIndex] = value;
            animation.MarkEdited();
            return true;
        }

        public static bool SetKeyValue(GltfAnimation animation, GltfAnimationChannel channel, int keyIndex, float[] weights)
        {
            RequireChannel(animation, channel);
            if (KindOf(channel) != ChannelKind.Weights)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take morph weights.");
            if (keyIndex < 0 || keyIndex >= channel.WeightKeyframes.Count) return false;
            if (weights == null || weights.Length != channel.WeightKeyframes[keyIndex].Length)
                throw new ArgumentException("Morph weight width must match the key width.", nameof(weights));

            channel.WeightKeyframes[keyIndex] = (float[])weights.Clone();
            animation.MarkEdited();
            return true;
        }

        public static bool SetKeyValue(GltfAnimation animation, GltfAnimationChannel channel, int keyIndex, float scalar)
        {
            RequireChannel(animation, channel);
            if (KindOf(channel) != ChannelKind.Scalar)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take a scalar key.");
            if (keyIndex < 0 || keyIndex >= channel.ScalarKeyframes.Count) return false;

            channel.ScalarKeyframes[keyIndex] = scalar;
            animation.MarkEdited();
            return true;
        }

        public static bool SetKeyValue(GltfAnimation animation, GltfAnimationChannel channel, int keyIndex, Vector4 color)
        {
            RequireChannel(animation, channel);
            if (KindOf(channel) != ChannelKind.Color)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take a colour key.");
            if (keyIndex < 0 || keyIndex >= channel.ColorKeyframes.Count) return false;

            channel.ColorKeyframes[keyIndex] = color;
            animation.MarkEdited();
            return true;
        }

        // Sets the in and out cubic tangents of one scalar pointer key (visibility or UV
        // rotation). The writer stores them in the CUBICSPLINE output accessor.
        public static void SetScalarTangents(GltfAnimation animation, GltfAnimationChannel channel,
            int keyIndex, float inTangent, float outTangent)
        {
            RequireChannel(animation, channel);
            if (KindOf(channel) != ChannelKind.Scalar)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take scalar tangents.");
            if (keyIndex < 0 || keyIndex >= channel.KeyframeTimes.Count)
                throw new ArgumentOutOfRangeException(nameof(keyIndex));

            AlignTangent(channel.InScalarTangents, channel.KeyframeTimes.Count, keyIndex, 0f);
            AlignTangent(channel.OutScalarTangents, channel.KeyframeTimes.Count, keyIndex, 0f);
            channel.InScalarTangents[keyIndex] = inTangent;
            channel.OutScalarTangents[keyIndex] = outTangent;
            animation.MarkEdited();
        }

        // Sets the in and out cubic tangents of one UV vector pointer key (offset or scale).
        public static void SetUvTangents(GltfAnimation animation, GltfAnimationChannel channel,
            int keyIndex, Vector2 inTangent, Vector2 outTangent)
        {
            RequireChannel(animation, channel);
            if (KindOf(channel) != ChannelKind.Uv)
                throw new InvalidOperationException($"Channel '{DescribeTarget(channel)}' does not take UV tangents.");
            if (keyIndex < 0 || keyIndex >= channel.KeyframeTimes.Count)
                throw new ArgumentOutOfRangeException(nameof(keyIndex));

            AlignTangent(channel.InUvTangents, channel.KeyframeTimes.Count, keyIndex, Vector2.Zero);
            AlignTangent(channel.OutUvTangents, channel.KeyframeTimes.Count, keyIndex, Vector2.Zero);
            channel.InUvTangents[keyIndex] = inTangent;
            channel.OutUvTangents[keyIndex] = outTangent;
            animation.MarkEdited();
        }

        // Recomputes StartTime and Duration from every channel's key times. An empty or
        // one-time clip gets 0 and 0, the same rule the loader uses.
        public static void RecalculateTiming(GltfAnimation animation)
        {
            if (animation == null) throw new ArgumentNullException(nameof(animation));

            float min = float.MaxValue;
            float max = float.MinValue;
            foreach (GltfAnimationChannel channel in animation.Channels)
            {
                if (channel?.KeyframeTimes == null) continue;
                foreach (float time in channel.KeyframeTimes)
                {
                    if (time < min) min = time;
                    if (time > max) max = time;
                }
            }

            if (max > min)
            {
                animation.StartTime = min;
                animation.Duration = max - min;
            }
            else
            {
                animation.StartTime = 0f;
                animation.Duration = 0f;
            }

            animation.MarkEdited();
        }

        // ---- helpers -------------------------------------------------------------------

        private enum ChannelKind
        {
            Vector,
            Rotation,
            Weights,
            Color,
            Scalar,
            Uv
        }

        private static void RequireChannel(GltfAnimation animation, GltfAnimationChannel channel)
        {
            if (animation == null) throw new ArgumentNullException(nameof(animation));
            if (channel == null) throw new ArgumentNullException(nameof(channel));
        }

        private static ChannelKind KindOf(GltfAnimationChannel channel)
        {
            if (channel.Pointer != null)
            {
                if (channel.PointerIsUvTransform)
                    return channel.PointerUvComponent == 1 ? ChannelKind.Scalar : ChannelKind.Uv;
                if (channel.PointerIsVisibility) return ChannelKind.Scalar;
                return ChannelKind.Color;
            }

            switch (channel.Path)
            {
                case "rotation": return ChannelKind.Rotation;
                case "weights": return ChannelKind.Weights;
                case "translation":
                case "scale": return ChannelKind.Vector;
                default: throw new InvalidOperationException($"Channel path '{channel.Path}' has no key type.");
            }
        }

        private static string DescribeTarget(GltfAnimationChannel channel) =>
            channel.Pointer ?? channel.Path ?? "(none)";

        private static int InsertTime(List<float> times, float time)
        {
            int index = 0;
            while (index < times.Count && times[index] <= time) index++;
            times.Insert(index, time);
            return index;
        }

        private static void RemoveFrom<T>(List<T> list, int index)
        {
            if (list == null || index < 0 || index >= list.Count) return;
            list.RemoveAt(index);
        }

        private static void InsertTangents(GltfAnimationChannel channel, ChannelKind kind, int index)
        {
            if (channel.Interpolation != CubicSpline) return;
            int count = channel.KeyframeTimes.Count;
            switch (kind)
            {
                case ChannelKind.Vector:
                    AlignTangent(channel.InTangents, count, index, Vector3.Zero);
                    AlignTangent(channel.OutTangents, count, index, Vector3.Zero);
                    break;
                case ChannelKind.Rotation:
                    AlignTangent(channel.InQuatTangents, count, index, Quaternion.Identity);
                    AlignTangent(channel.OutQuatTangents, count, index, Quaternion.Identity);
                    break;
                case ChannelKind.Color:
                    AlignTangent(channel.InColorTangents, count, index, Vector4.Zero);
                    AlignTangent(channel.OutColorTangents, count, index, Vector4.Zero);
                    break;
                case ChannelKind.Scalar:
                    AlignTangent(channel.InScalarTangents, count, index, 0f);
                    AlignTangent(channel.OutScalarTangents, count, index, 0f);
                    break;
                case ChannelKind.Uv:
                    AlignTangent(channel.InUvTangents, count, index, Vector2.Zero);
                    AlignTangent(channel.OutUvTangents, count, index, Vector2.Zero);
                    break;
                case ChannelKind.Weights:
                    BreakWeights(channel, index);
                    break;
            }
        }

        private static void AlignTangent<T>(List<T> list, int count, int index, T zero)
        {
            if (list.Count == count - 1)
            {
                list.Insert(Math.Min(index, list.Count), zero);
                return;
            }

            while (list.Count < count) list.Add(zero);
            while (list.Count > count) list.RemoveAt(list.Count - 1);
        }

        private static void BreakWeights(GltfAnimationChannel channel, int index)
        {
            int count = channel.KeyframeTimes.Count;
            int width = channel.WeightKeyframes.Count > 0 && channel.WeightKeyframes[0] != null
                ? channel.WeightKeyframes[0].Length
                : 0;
            if (width == 0)
            {
                channel.InWeightTangents.Clear();
                channel.OutWeightTangents.Clear();
                return;
            }

            AlignWeightTangent(channel.InWeightTangents, count, index, width);
            AlignWeightTangent(channel.OutWeightTangents, count, index, width);
        }

        private static void AlignWeightTangent(List<float[]> list, int count, int index, int width)
        {
            while (list.Count < count) list.Add(new float[width]);
            while (list.Count > count) list.RemoveAt(list.Count - 1);
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == null || list[i].Length != width) list[i] = new float[width];
            }
        }

        private static void PadTangents(GltfAnimationChannel channel)
        {
            int count = channel.KeyframeTimes.Count;
            ChannelKind kind = KindOf(channel);
            switch (kind)
            {
                case ChannelKind.Vector:
                    while (channel.InTangents.Count < count) channel.InTangents.Add(Vector3.Zero);
                    while (channel.OutTangents.Count < count) channel.OutTangents.Add(Vector3.Zero);
                    break;
                case ChannelKind.Rotation:
                    while (channel.InQuatTangents.Count < count) channel.InQuatTangents.Add(Quaternion.Identity);
                    while (channel.OutQuatTangents.Count < count) channel.OutQuatTangents.Add(Quaternion.Identity);
                    break;
                case ChannelKind.Color:
                    while (channel.InColorTangents.Count < count) channel.InColorTangents.Add(Vector4.Zero);
                    while (channel.OutColorTangents.Count < count) channel.OutColorTangents.Add(Vector4.Zero);
                    break;
                case ChannelKind.Scalar:
                    while (channel.InScalarTangents.Count < count) channel.InScalarTangents.Add(0f);
                    while (channel.OutScalarTangents.Count < count) channel.OutScalarTangents.Add(0f);
                    break;
                case ChannelKind.Uv:
                    while (channel.InUvTangents.Count < count) channel.InUvTangents.Add(Vector2.Zero);
                    while (channel.OutUvTangents.Count < count) channel.OutUvTangents.Add(Vector2.Zero);
                    break;
                case ChannelKind.Weights:
                    if (count > 0 && channel.WeightKeyframes.Count > 0 && channel.WeightKeyframes[0] != null)
                    {
                        int width = channel.WeightKeyframes[0].Length;
                        AlignWeightTangent(channel.InWeightTangents, count, count, width);
                        AlignWeightTangent(channel.OutWeightTangents, count, count, width);
                    }
                    break;
            }
        }

        // Keeps every key list in time order after a key time changes.
        private static void SortKeys(GltfAnimationChannel channel)
        {
            List<float> times = channel.KeyframeTimes;
            int count = times.Count;
            if (count < 2) return;

            var order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                int cmp = times[a].CompareTo(times[b]);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });

            bool changed = false;
            for (int i = 0; i < count; i++)
                if (order[i] != i) { changed = true; break; }
            if (!changed) return;

            Reorder(times, order, count);
            Reorder(channel.VectorKeyframes, order, count);
            Reorder(channel.QuaternionKeyframes, order, count);
            Reorder(channel.ScalarKeyframes, order, count);
            Reorder(channel.UvKeyframes, order, count);
            Reorder(channel.ColorKeyframes, order, count);
            Reorder(channel.WeightKeyframes, order, count);
            Reorder(channel.InTangents, order, count);
            Reorder(channel.OutTangents, order, count);
            Reorder(channel.InQuatTangents, order, count);
            Reorder(channel.OutQuatTangents, order, count);
            Reorder(channel.InColorTangents, order, count);
            Reorder(channel.OutColorTangents, order, count);
            Reorder(channel.InScalarTangents, order, count);
            Reorder(channel.OutScalarTangents, order, count);
            Reorder(channel.InUvTangents, order, count);
            Reorder(channel.OutUvTangents, order, count);
            Reorder(channel.InWeightTangents, order, count);
            Reorder(channel.OutWeightTangents, order, count);
        }

        private static void Reorder<T>(List<T> list, int[] order, int count)
        {
            if (list == null || list.Count != count) return;
            var copy = new T[count];
            for (int i = 0; i < count; i++) copy[i] = list[order[i]];
            for (int i = 0; i < count; i++) list[i] = copy[i];
        }
    }
}
