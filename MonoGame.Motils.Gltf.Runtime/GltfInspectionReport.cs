using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Plain text inspection reports for the debug overlay. Each method returns one line
    // per item. Nothing here needs a GPU. Numbers use invariant culture.
    public static class GltfInspectionReport
    {
        // Node tree lines, two spaces per depth. Shows name, index, mesh, skin, joint and
        // hidden state. Roots come from the model; orphan nodes are skipped.
        public static List<string> Hierarchy(RuntimeModel model)
        {
            var lines = new List<string>();
            if (model?.Nodes == null) return lines;

            var visited = new HashSet<RuntimeNode>();
            foreach (int rootIndex in model.RootNodeIndices())
            {
                if (rootIndex < 0 || rootIndex >= model.Nodes.Count) continue;
                AddNode(lines, model.Nodes[rootIndex], 0, visited);
            }

            foreach (RuntimeNode node in model.Nodes)
            {
                if (node != null && node.Parent == null) AddNode(lines, node, 0, visited);
            }

            return lines;
        }

        private static void AddNode(List<string> lines, RuntimeNode node, int depth, HashSet<RuntimeNode> visited)
        {
            if (node == null || !visited.Add(node)) return;

            string indent = new string(' ', depth * 2);
            string line = $"{indent}{node.Index} '{node.Name ?? "(unnamed)"}'";
            if (node.HasMesh || node.MeshIndex.HasValue) line += $" mesh={node.MeshIndex}";
            if (node.SkinIndex.HasValue) line += $" skin={node.SkinIndex}";
            if (node.IsJoint) line += " joint";
            if (!node.IsVisible) line += " hidden";
            lines.Add(line);

            if (node.Children == null) return;
            foreach (RuntimeNode child in node.Children) AddNode(lines, child, depth + 1, visited);
        }

        // One line per runtime mesh: name, vertex and triangle counts, instance count,
        // technique, skin and morph state.
        public static List<string> Meshes(RuntimeModel model)
        {
            var lines = new List<string>();
            if (model?.Meshes == null) return lines;

            for (int i = 0; i < model.Meshes.Count; i++)
            {
                RuntimeMesh mesh = model.Meshes[i];
                if (mesh == null) continue;

                int vertices = mesh.Vertices?.Length ?? 0;
                int triangles = (mesh.Indices?.Length ?? 0) / 3;
                int instances = Math.Max(1, mesh.InstanceCount);

                string line = $"Mesh[{i}] '{mesh.Name ?? "(unnamed)"}' vertices={vertices} triangles={triangles} " +
                              $"instances={instances} technique={mesh.TechniqueName ?? "-"}";
                if (mesh.DocumentMeshId >= 0)
                    line += $" docMesh={mesh.DocumentMeshId} docPrimitive={mesh.DocumentPrimitiveId}";
                if (mesh.IsSkinned) line += $" skinned bones={mesh.Bones?.Count ?? 0}";
                if (mesh.HasMorphTargets)
                    line += $" morphs={mesh.MorphTargets.Count} weights=[{MorphWeights(mesh)}]";
                lines.Add(line);
            }

            return lines;
        }

        // One line per mesh: material index and name, technique, alpha mode, flags and the
        // main texture slots with their texture names.
        public static List<string> Materials(RuntimeModel model)
        {
            var lines = new List<string>();
            if (model?.Meshes == null) return lines;

            for (int i = 0; i < model.Meshes.Count; i++)
            {
                RuntimeMesh mesh = model.Meshes[i];
                if (mesh == null) continue;

                string line = $"Mesh[{i}] '{mesh.Name ?? "(unnamed)"}' material[{mesh.MaterialIndex}] " +
                              $"'{mesh.MaterialName ?? "(default)"}' alpha={mesh.AlphaMode ?? "OPAQUE"}";
                if (mesh.IsDoubleSided) line += " double-sided";
                if (mesh.IsUnlit) line += " unlit";
                line += $" baseColor={TextureLabel(mesh.BaseColorTexture)}" +
                        $" normal={TextureLabel(mesh.NormalTexture)}" +
                        $" metalRough={TextureLabel(mesh.MetallicRoughnessTexture)}" +
                        $" emissive={TextureLabel(mesh.EmissiveTexture)}" +
                        $" occlusion={TextureLabel(mesh.OcclusionTexture)}";
                lines.Add(line);
            }

            return lines;
        }

        // One line per texture entry the model holds.
        public static List<string> Textures(RuntimeModel model)
        {
            var lines = new List<string>();
            if (model?.Textures == null) return lines;

            foreach (KeyValuePair<int, Texture2D> pair in model.Textures)
            {
                Texture2D texture = pair.Value;
                if (texture == null)
                {
                    lines.Add($"Texture[{pair.Key}] (missing)");
                    continue;
                }

                if (texture.IsDisposed)
                {
                    lines.Add($"Texture[{pair.Key}] '{texture.Name ?? "(unnamed)"}' (disposed)");
                    continue;
                }

                lines.Add($"Texture[{pair.Key}] '{texture.Name ?? "(unnamed)"}' {texture.Width}x{texture.Height}");
            }

            return lines;
        }

        // Clip list with the current clip, time and play state, then skin and morph state.
        public static List<string> Animation(RuntimeModel model)
        {
            var lines = new List<string>();
            if (model?.Animations == null) return lines;

            if (model.Animations.Count == 0)
            {
                lines.Add("No animations");
            }
            else
            {
                int current = model.CurrentAnimationIndex;
                string currentName = current >= 0 && current < model.Animations.Count
                    ? model.Animations[current]?.Name ?? "(unnamed)"
                    : "(none)";
                lines.Add($"Current clip[{current}] '{currentName}' time={Number(model.AnimationTime)}s " +
                          $"playing={model.IsAnimationPlaying} loop={model.LoopAnimation}");

                for (int i = 0; i < model.Animations.Count; i++)
                {
                    RuntimeAnimation clip = model.Animations[i];
                    if (clip == null) continue;
                    string name = clip.Name ?? "(unnamed)";
                    lines.Add($"Clip[{i}] '{name}' start={Number(clip.StartTime)}s duration={Number(clip.Duration)}s");
                }
            }

            foreach (RuntimeMesh mesh in model.Meshes)
            {
                if (mesh == null) continue;
                if (mesh.Bones != null && mesh.Bones.Count > 0)
                {
                    lines.Add($"Mesh '{mesh.Name ?? "(unnamed)"}' has {mesh.Bones.Count} bone(s)");
                }

                if (mesh.HasMorphTargets)
                {
                    lines.Add($"Mesh '{mesh.Name ?? "(unnamed)"}' morph weights [{MorphWeights(mesh)}]");
                }
            }

            for (int i = 0; i < model.Skins.Count; i++)
            {
                RuntimeSkin skin = model.Skins[i];
                if (skin == null) continue;
                lines.Add($"Skin[{i}] '{skin.Name ?? "(unnamed)"}' joints={skin.Joints?.Count ?? 0}");
            }

            return lines;
        }

        // One line with whole-model bounds: min, max, size and center in model space.
        // Empty models report that there are no bounds.
        public static List<string> Bounds(RuntimeModel model)
        {
            var lines = new List<string>();
            if (model == null) return lines;

            ModelBounds.Result bounds = ModelBounds.Compute(model);
            if (bounds.GeometryCount == 0)
            {
                lines.Add("Bounds (empty)");
                return lines;
            }

            Vector3 min = bounds.Box.Min;
            Vector3 max = bounds.Box.Max;
            Vector3 size = max - min;
            Vector3 center = (min + max) * 0.5f;
            lines.Add($"Bounds min={Vec3(min)} max={Vec3(max)} size={Vec3(size)} center={Vec3(center)}");
            return lines;
        }

        private static string Vec3(Vector3 value) =>
            $"({Number3(value.X)},{Number3(value.Y)},{Number3(value.Z)})";

        private static string Number3(float value) => value.ToString("F3", CultureInfo.InvariantCulture);

        private static string TextureLabel(Texture2D texture)
        {
            if (texture == null) return "-";
            return $"'{texture.Name ?? "(unnamed)"}'";
        }

        private static string MorphWeights(RuntimeMesh mesh)
        {
            if (mesh.MorphWeights == null || mesh.MorphWeights.Length == 0) return string.Empty;
            var parts = new string[mesh.MorphWeights.Length];
            for (int i = 0; i < parts.Length; i++) parts[i] = Number(mesh.MorphWeights[i]);
            return string.Join(",", parts);
        }

        private static string Number(float value) => value.ToString("F2", CultureInfo.InvariantCulture);
    }
}
