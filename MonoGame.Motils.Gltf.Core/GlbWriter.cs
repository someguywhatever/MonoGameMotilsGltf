using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Numerics;
using Matrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Core
{
    // Writes a GltfModel back to a .glb file. The source JSON document in model.Root is
    // written as-is, so unknown fields, extras and extensions survive a save. Edits made
    // to GltfNode transforms and common GltfMaterial values are copied into the JSON
    // first. All loaded buffers are packed into one binary chunk, so the result is a
    // single self-contained file.
    public static class GlbWriter
    {
        private const uint GlbMagic = 0x46546C67;      // "glTF"
        private const uint ChunkJson = 0x4E4F534A;     // "JSON"
        private const uint ChunkBin = 0x004E4942;      // "BIN\0"

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false
        };

        // Saves model as a GLB file at filePath. The folder is created when missing.
        public static void Save(GltfModel model, string filePath)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentNullException(nameof(filePath));

            byte[] bytes = ToBytes(model);
            string folder = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllBytes(filePath, bytes);
        }

        public static void Write(GltfModel model, Stream stream)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            byte[] bytes = ToBytes(model);
            stream.Write(bytes, 0, bytes.Length);
        }

        public static byte[] ToBytes(GltfModel model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (model.Root == null)
                throw new InvalidOperationException("The model has no source JSON document to save.");

            // Work on a copy so a save does not change the model in memory.
            string rootJson = JsonSerializer.Serialize(model.Root, JsonOptions);
            JsonGLTFRoot root = JsonSerializer.Deserialize<JsonGLTFRoot>(rootJson, JsonOptions);
            if (root.Asset == null) root.Asset = new JsonGLTFAsset { Version = "2.0" };
            if (string.IsNullOrEmpty(root.Asset.Version)) root.Asset.Version = "2.0";

            ApplyModelEdits(model, root);

            byte[] binary = PackBuffers(model, root);

            byte[] jsonChunk = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(root, JsonOptions));
            int jsonPadded = Align4(jsonChunk.Length);
            int binPadded = binary != null ? Align4(binary.Length) : 0;
            int totalLength = 12 + 8 + jsonPadded + (binary != null ? 8 + binPadded : 0);

            using (var stream = new MemoryStream(totalLength))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(GlbMagic);
                writer.Write(2u);
                writer.Write((uint)totalLength);

                writer.Write((uint)jsonPadded);
                writer.Write(ChunkJson);
                writer.Write(jsonChunk);
                for (int i = jsonChunk.Length; i < jsonPadded; i++) writer.Write((byte)0x20);

                if (binary != null)
                {
                    writer.Write((uint)binPadded);
                    writer.Write(ChunkBin);
                    writer.Write(binary);
                    for (int i = binary.Length; i < binPadded; i++) writer.Write((byte)0);
                }

                writer.Flush();
                return stream.ToArray();
            }
        }

        // Copies edits made on the runtime model into the JSON document.
        private static void ApplyModelEdits(GltfModel model, JsonGLTFRoot root)
        {
            if (root.Nodes != null)
            {
                foreach (GltfNode node in model.Nodes)
                {
                    if (node == null || node.Index < 0 || node.Index >= root.Nodes.Count) continue;
                    JsonGLTFNode jsonNode = root.Nodes[node.Index];
                    if (jsonNode == null) continue;

                    if (!string.IsNullOrEmpty(node.Name)) jsonNode.Name = node.Name;

                    if (node.HasAuthoredMatrix)
                    {
                        Matrix m = node.LocalTransform;
                        jsonNode.Matrix = new[]
                        {
                            m.M11, m.M12, m.M13, m.M14,
                            m.M21, m.M22, m.M23, m.M24,
                            m.M31, m.M32, m.M33, m.M34,
                            m.M41, m.M42, m.M43, m.M44
                        };
                        jsonNode.Translation = null;
                        jsonNode.Rotation = null;
                        jsonNode.Scale = null;
                    }
                    else
                    {
                        jsonNode.Matrix = null;
                        jsonNode.Translation = new[] { node.Translation.X, node.Translation.Y, node.Translation.Z };
                        jsonNode.Rotation = new[]
                        {
                            node.Rotation.X, node.Rotation.Y, node.Rotation.Z, node.Rotation.W
                        };
                        jsonNode.Scale = new[] { node.Scale.X, node.Scale.Y, node.Scale.Z };
                    }
                }
            }

            if (root.Materials != null)
            {
                foreach (GltfMaterial material in model.Materials)
                {
                    int index = material?.MaterialIndex ?? -1;
                    if (index < 0 || index >= root.Materials.Count) continue;
                    JsonGLTFMaterial json = root.Materials[index];
                    if (json == null) continue;

                    if (!string.IsNullOrEmpty(material.Name)) json.Name = material.Name;
                    json.PbrMetallicRoughness ??= new JsonGLTFPBRMaterial();
                    JsonGLTFPBRMaterial pbr = json.PbrMetallicRoughness;
                    pbr.BaseColorFactor = new[]
                    {
                        material.BaseColorFactor.X, material.BaseColorFactor.Y,
                        material.BaseColorFactor.Z, material.BaseColorFactor.W
                    };
                    pbr.MetallicFactor = material.MetallicFactor;
                    pbr.RoughnessFactor = material.RoughnessFactor;
                    json.AlphaMode = material.AlphaMode ?? "OPAQUE";
                    json.AlphaCutoff = material.AlphaCutoff;
                    json.DoubleSided = material.IsDoubleSided;

                    // With KHR_materials_emissive_strength the factor is stored separately
                    // and is left alone; without it the emissive colour goes back as-is.
                    if (json.Extensions?.KhrMaterialsEmissiveStrength == null)
                    {
                        json.EmissiveFactor = new[]
                        {
                            material.EmissiveColor.X, material.EmissiveColor.Y, material.EmissiveColor.Z
                        };
                    }
                }
            }
        }

        // Packs every loaded buffer into buffer 0 and updates bufferView offsets. Buffers
        // without loaded bytes (missing external files) stay in the JSON with their URI.
        private static byte[] PackBuffers(GltfModel model, JsonGLTFRoot root)
        {
            byte[][] source = model.Buffers;
            if (source == null || source.Length == 0) return null;

            var map = new int[source.Length];
            var offsets = new int[source.Length];
            for (int i = 0; i < map.Length; i++) map[i] = -1;

            using (var merged = new MemoryStream())
            {
                bool anyEmbedded = false;

                for (int i = 0; i < source.Length; i++)
                {
                    if (source[i] == null) continue;

                    AlignStream(merged, 4);
                    offsets[i] = (int)merged.Position;
                    map[i] = 0;
                    merged.Write(source[i], 0, source[i].Length);
                    anyEmbedded = true;
                }

                if (!anyEmbedded) return null;

                AlignStream(merged, 4);
                byte[] binary = merged.ToArray();

                // External buffers that had no bytes keep their place after buffer 0.
                var rebuilt = new List<JsonGLTFBuffer>();
                rebuilt.Add(new JsonGLTFBuffer { ByteLength = binary.Length, Uri = null });

                for (int i = 0; i < source.Length; i++)
                {
                    if (map[i] >= 0) continue;
                    JsonGLTFBuffer old = root.Buffers != null && i < root.Buffers.Count ? root.Buffers[i] : null;
                    if (old == null) continue;
                    map[i] = rebuilt.Count;
                    rebuilt.Add(old);
                }

                if (root.BufferViews != null)
                {
                    foreach (JsonGLTFBufferView view in root.BufferViews)
                    {
                        if (view == null) continue;
                        int oldBuffer = view.Buffer;
                        if (oldBuffer < 0 || oldBuffer >= map.Length || map[oldBuffer] < 0) continue;

                        view.ByteOffset = (view.ByteOffset ?? 0) + offsets[oldBuffer];
                        view.Buffer = map[oldBuffer];
                    }
                }

                root.Buffers = rebuilt;
                return binary;
            }
        }

        private static int Align4(int value) => (value + 3) & ~3;

        private static void AlignStream(Stream stream, int alignment)
        {
            while (stream.Position % alignment != 0) stream.WriteByte(0);
        }
    }
}
