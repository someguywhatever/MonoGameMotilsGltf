using System;
using System.Collections.Generic;
using System.Numerics;

namespace MonoGame.Motils.Gltf.Core
{
    // Punctual light creation and editing for GltfDocument (KHR_lights_punctual).
    // Light node arguments are document node ids. Stored NodeIndex is a node index.
    public sealed partial class GltfDocument
    {
        // Creates a KHR_lights_punctual light on a document node. Returns the light index
        // in Model.Lights. A node carries at most one light.
        public int AddLight(string name, GltfLightType type, int nodeId, Vector3? color = null,
            float intensity = 1f, float range = 0f, float innerConeAngle = 0f,
            float outerConeAngle = MathF.PI / 4f)
        {
            GltfDocumentNode node = FindNodeOrThrow(nodeId, nameof(nodeId));
            int existing = FindLightIndexOnNode(node.Node.Index);
            if (existing >= 0)
                throw new InvalidOperationException(
                    $"Node {nodeId} already carries light {existing} '{Model.Lights[existing]?.Name}'. Remove that light first.");

            Vector3 lightColor = color ?? Vector3.One;
            ValidateLightValues(type, lightColor, intensity, range, innerConeAngle, outerConeAngle);

            int index = Model.Lights.Count;
            Model.AddLight(new GltfLight
            {
                EditId = NewEditId(),
                Name = string.IsNullOrEmpty(name) ? $"Light_{index}" : name,
                Type = type,
                Color = lightColor,
                Intensity = intensity,
                Range = range,
                InnerConeAngle = innerConeAngle,
                OuterConeAngle = outerConeAngle,
                NodeIndex = node.Node.Index,
                SourceLightIndex = -1
            });
            _lightsChanged = true;
            SyncFromDocument();
            return index;
        }

        // Moves a light to another document node. The target node must not carry a light.
        public void SetLightNode(int lightIndex, int nodeId)
        {
            GltfLight light = FindLightOrThrow(lightIndex);
            GltfDocumentNode node = FindNodeOrThrow(nodeId, nameof(nodeId));
            int existing = FindLightIndexOnNode(node.Node.Index);
            if (existing >= 0 && existing != lightIndex)
                throw new InvalidOperationException(
                    $"Node {nodeId} already carries light {existing} '{Model.Lights[existing]?.Name}'. Remove that light first.");

            light.NodeIndex = node.Node.Index;
            _lightsChanged = true;
            SyncFromDocument();
        }

        // Removes a light. Later lights move down one index. Animation pointers to the
        // removed light or to a later light are rejected while renumbering.
        public void RemoveLight(int lightIndex)
        {
            FindLightOrThrow(lightIndex);
            const string prefix = "/extensions/KHR_lights_punctual/lights/";
            foreach (GltfAnimation animation in Model.Animations)
            {
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel.Pointer != null && TryParsePointerIndex(channel.Pointer, prefix, out int pointerLight) &&
                        pointerLight >= lightIndex)
                    {
                        throw new InvalidOperationException(
                            pointerLight == lightIndex
                                ? $"Light {lightIndex} is used by an animation pointer."
                                : "An animation pointer names a later light. Light renumbering is not supported while later lights are animated.");
                    }
                }
            }

            Model.Lights.RemoveAt(lightIndex);
            Model.RecomputeLightExposure();
            _identityChanged = true;
            _lightsChanged = true;
            SyncFromDocument();
        }

        // Makes an independent copy of a light on another document node. The target node
        // must not carry a light. Returns the new light index.
        public int DuplicateLight(int lightIndex, int nodeId, string name = null)
        {
            GltfLight source = FindLightOrThrow(lightIndex);
            GltfDocumentNode node = FindNodeOrThrow(nodeId, nameof(nodeId));
            int existing = FindLightIndexOnNode(node.Node.Index);
            if (existing >= 0)
                throw new InvalidOperationException(
                    $"Node {nodeId} already carries light {existing} '{Model.Lights[existing]?.Name}'. Remove that light first.");
            ValidateLightValues(source.Type, source.Color, source.Intensity, source.Range,
                source.InnerConeAngle, source.OuterConeAngle);

            int index = Model.Lights.Count;
            Model.AddLight(new GltfLight
            {
                EditId = NewEditId(),
                Name = name ?? source.Name,
                Type = source.Type,
                Color = source.Color,
                Intensity = source.Intensity,
                Range = source.Range,
                InnerConeAngle = source.InnerConeAngle,
                OuterConeAngle = source.OuterConeAngle,
                NodeIndex = node.Node.Index,
                SourceLightIndex = -1
            });
            _lightsChanged = true;
            SyncFromDocument();
            return index;
        }

        private GltfLight FindLightOrThrow(int lightIndex)
        {
            if (lightIndex < 0 || lightIndex >= Model.Lights.Count)
                throw new ArgumentOutOfRangeException(nameof(lightIndex), $"No light with index {lightIndex}.");
            GltfLight light = Model.Lights[lightIndex];
            if (light == null) throw new InvalidOperationException($"Light {lightIndex} is null.");
            return light;
        }

        private int FindLightIndexOnNode(int nodeIndex)
        {
            for (int i = 0; i < Model.Lights.Count; i++)
                if (Model.Lights[i] != null && Model.Lights[i].NodeIndex == nodeIndex) return i;
            return -1;
        }

        private static void ValidateLightValues(GltfLightType type, Vector3 color, float intensity, float range,
            float innerConeAngle, float outerConeAngle)
        {
            if (!float.IsFinite(color.X) || !float.IsFinite(color.Y) || !float.IsFinite(color.Z))
                throw new ArgumentException("Light color must be finite.", nameof(color));
            if (!float.IsFinite(intensity) || intensity < 0f)
                throw new ArgumentException("Light intensity must be finite and not negative.", nameof(intensity));
            if (!float.IsFinite(range) || range < 0f)
                throw new ArgumentException("Light range must be finite and not negative.", nameof(range));
            if (!float.IsFinite(innerConeAngle) || !float.IsFinite(outerConeAngle) ||
                innerConeAngle < 0f || outerConeAngle > MathF.PI / 2f || innerConeAngle > outerConeAngle)
                throw new ArgumentException(
                    "Spot cone angles must be finite with 0 <= inner <= outer <= PI/2.", nameof(innerConeAngle));
            if (type == GltfLightType.Directional && range != 0f)
                throw new ArgumentException("Directional lights do not use a range.", nameof(range));
        }
    }
}
