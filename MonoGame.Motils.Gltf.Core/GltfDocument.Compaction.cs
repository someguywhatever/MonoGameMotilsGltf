using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;

namespace MonoGame.Motils.Gltf.Core
{
    // BIN compaction for explicit compact saves. The document rebuild drops accessors and
    // bufferViews that no mesh, skin, animation, image or instancing block uses, and
    // repacks the used binary data in old bufferView order.
    // Supported data is the ordinary glTF feature set this library reads and writes.
    // Compaction refuses compression extensions, sparse accessors and bufferView
    // extensions with a clear error, because those data layouts are not rebuilt here.
    public sealed partial class GltfDocument
    {
        private static readonly string[] UnsupportedCompactionExtensions =
        {
            "KHR_draco_mesh_compression",
            "EXT_meshopt_compression"
        };

        private static void CheckCompactionSupport(JsonObject root)
        {
            for (int list = 0; list < 2; list++)
            {
                JsonArray extensions = root[list == 0 ? "extensionsUsed" : "extensionsRequired"] as JsonArray;
                if (extensions == null) continue;
                foreach (JsonNode entry in extensions)
                {
                    string name = ReadString(entry);
                    foreach (string unsupported in UnsupportedCompactionExtensions)
                    {
                        if (name == unsupported)
                            throw new NotSupportedException(
                                $"BIN compaction does not support '{unsupported}'. Save without compact for this file.");
                    }
                }
            }

            if (root["buffers"] is JsonArray buffers && buffers.Count > 1)
                throw new NotSupportedException("BIN compaction supports one buffer only.");

            if (root["accessors"] is JsonArray accessors)
            {
                for (int i = 0; i < accessors.Count; i++)
                {
                    if (accessors[i] is JsonObject accessor && accessor["sparse"] != null)
                        throw new NotSupportedException(
                            $"BIN compaction does not support sparse accessors (accessor {i}). Save without compact for this file.");
                }
            }

            if (root["bufferViews"] is JsonArray views)
            {
                for (int i = 0; i < views.Count; i++)
                {
                    if (views[i] is JsonObject view && view["extensions"] != null)
                    {
                        foreach (KeyValuePair<string, JsonNode> pair in (JsonObject)view["extensions"])
                        {
                            if (pair.Key == "EXT_meshopt_compression")
                                throw new NotSupportedException(
                                    $"BIN compaction does not support compression on bufferView {i}. Save without compact for this file.");
                        }
                    }
                }
            }

            if (root["meshes"] is JsonArray meshes)
            {
                for (int m = 0; m < meshes.Count; m++)
                {
                    if (meshes[m] is not JsonObject mesh || mesh["primitives"] is not JsonArray primitives) continue;
                    for (int p = 0; p < primitives.Count; p++)
                    {
                        if (primitives[p] is JsonObject primitive &&
                            (primitive["extensions"] as JsonObject)?["KHR_draco_mesh_compression"] != null)
                            throw new NotSupportedException(
                                $"BIN compaction does not support KHR_draco_mesh_compression (mesh {m} primitive {p}). Save without compact for this file.");
                    }
                }
            }
        }

        private static byte[] CompactBuffers(JsonObject root, byte[] oldBin)
        {
            CheckCompactionSupport(root);

            JsonArray accessors = root["accessors"] as JsonArray;
            JsonArray bufferViews = root["bufferViews"] as JsonArray;
            var usedAccessors = new SortedSet<int>();
            var usedViews = new SortedSet<int>();

            void AddAccessorRef(JsonNode node, string where)
            {
                int? index = ReadInt(node);
                if (!index.HasValue) return;
                if (accessors == null || index.Value < 0 || index.Value >= accessors.Count)
                    throw new InvalidOperationException(
                        $"Compaction failed: {where} names accessor {index.Value}, which does not exist.");
                usedAccessors.Add(index.Value);
            }

            void AddAttributeAccessors(JsonNode attributesNode, string where)
            {
                if (attributesNode is not JsonObject attributes) return;
                foreach (KeyValuePair<string, JsonNode> pair in attributes)
                    AddAccessorRef(pair.Value, where + " attribute " + pair.Key);
            }

            if (root["meshes"] is JsonArray meshes)
            {
                for (int m = 0; m < meshes.Count; m++)
                {
                    if (meshes[m] is not JsonObject mesh || mesh["primitives"] is not JsonArray primitives) continue;
                    for (int p = 0; p < primitives.Count; p++)
                    {
                        if (primitives[p] is not JsonObject primitive) continue;
                        string where = $"mesh {m} primitive {p}";
                        AddAttributeAccessors(primitive["attributes"], where);
                        if (primitive["indices"] != null) AddAccessorRef(primitive["indices"], where + " indices");
                        if (primitive["targets"] is JsonArray targets)
                        {
                            for (int t = 0; t < targets.Count; t++)
                                AddAttributeAccessors(targets[t], where + " target " + t);
                        }
                    }
                }
            }

            if (root["skins"] is JsonArray skins)
            {
                for (int s = 0; s < skins.Count; s++)
                {
                    if (skins[s] is JsonObject skin && skin["inverseBindMatrices"] != null)
                        AddAccessorRef(skin["inverseBindMatrices"], $"skin {s} inverseBindMatrices");
                }
            }

            if (root["animations"] is JsonArray animations)
            {
                for (int a = 0; a < animations.Count; a++)
                {
                    if (animations[a] is not JsonObject animation || animation["samplers"] is not JsonArray samplers) continue;
                    for (int s = 0; s < samplers.Count; s++)
                    {
                        if (samplers[s] is not JsonObject sampler) continue;
                        if (sampler["input"] != null) AddAccessorRef(sampler["input"], $"animation {a} sampler {s} input");
                        if (sampler["output"] != null) AddAccessorRef(sampler["output"], $"animation {a} sampler {s} output");
                    }
                }
            }

            if (root["nodes"] is JsonArray nodes)
            {
                for (int n = 0; n < nodes.Count; n++)
                {
                    if (nodes[n] is JsonObject node &&
                        (node["extensions"] as JsonObject)?["EXT_mesh_gpu_instancing"] is JsonObject instancing)
                        AddAttributeAccessors(instancing["attributes"], $"node {n} EXT_mesh_gpu_instancing");
                }
            }

            void AddViewRef(int view, string where)
            {
                if (bufferViews == null || view < 0 || view >= bufferViews.Count)
                    throw new InvalidOperationException(
                        $"Compaction failed: {where} names bufferView {view}, which does not exist.");
                usedViews.Add(view);
            }

            if (accessors != null)
            {
                foreach (int index in usedAccessors)
                {
                    if (accessors[index] is JsonObject accessor && accessor["bufferView"] != null)
                    {
                        int? view = ReadInt(accessor["bufferView"]);
                        if (!view.HasValue)
                            throw new InvalidOperationException($"Compaction failed: accessor {index} has a bad bufferView.");
                        AddViewRef(view.Value, $"accessor {index}");
                    }
                }
            }

            if (root["images"] is JsonArray images)
            {
                for (int i = 0; i < images.Count; i++)
                {
                    if (images[i] is not JsonObject image || image["bufferView"] == null) continue;
                    int? view = ReadInt(image["bufferView"]);
                    if (!view.HasValue)
                        throw new InvalidOperationException($"Compaction failed: image {i} has a bad bufferView.");
                    AddViewRef(view.Value, $"image {i}");
                }
            }

            // Repack used bufferViews in old order.
            var viewMap = new Dictionary<int, int>();
            var newViews = new JsonArray();
            using var binStream = new MemoryStream();
            foreach (int oldIndex in usedViews)
            {
                if (bufferViews[oldIndex] is not JsonObject oldView)
                    throw new InvalidOperationException($"Compaction failed: bufferView {oldIndex} does not exist.");
                int byteOffset = ReadInt(oldView["byteOffset"]) ?? 0;
                int byteLength = ReadInt(oldView["byteLength"]) ??
                    throw new InvalidOperationException($"Compaction failed: bufferView {oldIndex} has no byteLength.");
                if (byteOffset < 0 || byteLength < 0 || (long)byteOffset + byteLength > oldBin.Length)
                    throw new InvalidOperationException(
                        $"Compaction failed: bufferView {oldIndex} runs outside the binary chunk ({byteOffset}+{byteLength} > {oldBin.Length}).");

                Align(binStream, 4);
                int newOffset = (int)binStream.Position;
                binStream.Write(oldBin, byteOffset, byteLength);

                var newView = (JsonObject)oldView.DeepClone();
                newView["buffer"] = 0;
                newView["byteOffset"] = newOffset;
                newView["byteLength"] = byteLength;
                viewMap[oldIndex] = newViews.Count;
                newViews.Add(newView);
            }
            byte[] newBin = binStream.ToArray();

            // Keep used accessors in old order, pointed at the new views.
            var accessorMap = new Dictionary<int, int>();
            var newAccessors = new JsonArray();
            foreach (int oldIndex in usedAccessors)
            {
                if (accessors[oldIndex] is not JsonObject oldAccessor)
                    throw new InvalidOperationException($"Compaction failed: accessor {oldIndex} does not exist.");
                var newAccessor = (JsonObject)oldAccessor.DeepClone();
                if (oldAccessor["bufferView"] != null)
                    newAccessor["bufferView"] = viewMap[ReadInt(oldAccessor["bufferView"]).Value];
                accessorMap[oldIndex] = newAccessors.Count;
                newAccessors.Add(newAccessor);
            }

            int RemapAccessor(int oldIndex, string where)
            {
                if (!accessorMap.TryGetValue(oldIndex, out int mapped))
                    throw new InvalidOperationException(
                        $"Compaction failed: {where} names accessor {oldIndex}, which is not in the rebuilt accessor list.");
                return mapped;
            }

            void RemapAttributeAccessors(JsonNode attributesNode, string where)
            {
                if (attributesNode is not JsonObject attributes) return;
                var keys = new List<string>();
                foreach (KeyValuePair<string, JsonNode> pair in attributes) keys.Add(pair.Key);
                foreach (string key in keys)
                {
                    int? oldIndex = ReadInt(attributes[key]);
                    if (!oldIndex.HasValue)
                        throw new InvalidOperationException($"Compaction failed: {where} attribute {key} has a bad accessor index.");
                    attributes[key] = RemapAccessor(oldIndex.Value, where + " attribute " + key);
                }
            }

            if (root["meshes"] is JsonArray meshesOut)
            {
                for (int m = 0; m < meshesOut.Count; m++)
                {
                    if (meshesOut[m] is not JsonObject mesh || mesh["primitives"] is not JsonArray primitives) continue;
                    for (int p = 0; p < primitives.Count; p++)
                    {
                        if (primitives[p] is not JsonObject primitive) continue;
                        string where = $"mesh {m} primitive {p}";
                        RemapAttributeAccessors(primitive["attributes"], where);
                        if (primitive["indices"] != null)
                        {
                            int? oldIndex = ReadInt(primitive["indices"]);
                            if (!oldIndex.HasValue)
                                throw new InvalidOperationException($"Compaction failed: {where} indices has a bad accessor index.");
                            primitive["indices"] = RemapAccessor(oldIndex.Value, where + " indices");
                        }
                        if (primitive["targets"] is JsonArray targets)
                        {
                            for (int t = 0; t < targets.Count; t++)
                                RemapAttributeAccessors(targets[t], where + " target " + t);
                        }
                    }
                }
            }

            if (root["skins"] is JsonArray skinsOut)
            {
                for (int s = 0; s < skinsOut.Count; s++)
                {
                    if (skinsOut[s] is JsonObject skin && skin["inverseBindMatrices"] != null)
                        skin["inverseBindMatrices"] = RemapAccessor(ReadInt(skin["inverseBindMatrices"]).Value, $"skin {s} inverseBindMatrices");
                }
            }

            if (root["animations"] is JsonArray animationsOut)
            {
                for (int a = 0; a < animationsOut.Count; a++)
                {
                    if (animationsOut[a] is not JsonObject animation || animation["samplers"] is not JsonArray samplers) continue;
                    for (int s = 0; s < samplers.Count; s++)
                    {
                        if (samplers[s] is not JsonObject sampler) continue;
                        if (sampler["input"] != null)
                            sampler["input"] = RemapAccessor(ReadInt(sampler["input"]).Value, $"animation {a} sampler {s} input");
                        if (sampler["output"] != null)
                            sampler["output"] = RemapAccessor(ReadInt(sampler["output"]).Value, $"animation {a} sampler {s} output");
                    }
                }
            }

            if (root["nodes"] is JsonArray nodesOut)
            {
                for (int n = 0; n < nodesOut.Count; n++)
                {
                    if (nodesOut[n] is JsonObject node &&
                        (node["extensions"] as JsonObject)?["EXT_mesh_gpu_instancing"] is JsonObject instancing)
                        RemapAttributeAccessors(instancing["attributes"], $"node {n} EXT_mesh_gpu_instancing");
                }
            }

            if (root["images"] is JsonArray imagesOut)
            {
                for (int i = 0; i < imagesOut.Count; i++)
                {
                    if (imagesOut[i] is not JsonObject image || image["bufferView"] == null) continue;
                    image["bufferView"] = viewMap[ReadInt(image["bufferView"]).Value];
                }
            }

            if (newAccessors.Count == 0) root.Remove("accessors");
            else root["accessors"] = newAccessors;
            if (newViews.Count == 0) root.Remove("bufferViews");
            else root["bufferViews"] = newViews;

            return newBin;
        }
    }
}
