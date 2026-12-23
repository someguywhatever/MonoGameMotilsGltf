using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Matrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Core
{
    // Lossless GLB save for GltfDocument.
    // Rule (INITIAL_RULES.md, rule 4): an untouched item keeps its original JSON and its
    // original bytes. An edited or added item is rebuilt. Generated data (normals, tangents,
    // UV1 mirror, weights, alpha) is written only for edited primitives.
    // A save with no changes returns the original file bytes exactly.
    public sealed partial class GltfDocument
    {
        public void SaveGlb(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentNullException(nameof(filePath));

            byte[] bytes = ToGlbBytes();
            string folder = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllBytes(filePath, bytes);
        }

        public void Save(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            byte[] bytes = ToGlbBytes();
            stream.Write(bytes, 0, bytes.Length);
        }

        public byte[] ToGlbBytes()
        {
            if (_originalBytes == null && SourcePath != null)
                throw new NotSupportedException("Lossless save is implemented for GLB input files only. Convert the file to GLB first.");

            var root = RootJson != null ? (JsonObject)RootJson.DeepClone() : new JsonObject();
            if (root["asset"] == null) root["asset"] = new JsonObject { ["version"] = "2.0" };

            byte[] originalBin = _originalBin ?? Array.Empty<byte>();
            var ctx = new SaveContext
            {
                Root = root,
                Bin = new MemoryStream(),
                OriginalBinLength = originalBin.Length
            };
            ctx.Bin.Write(originalBin, 0, originalBin.Length);

            ctx.MeshIndexMap = SaveMeshes(ctx);
            SaveNodes(ctx);
            SaveNodeReferences(ctx);
            SaveAnimations(ctx);
            SaveScenes(ctx);
            SaveMaterials(ctx);
            SaveImages(ctx);

            if (ctx.BinChanged) UpdateBuffer(root, (int)ctx.Bin.Length);

            if (!ctx.JsonChanged && !ctx.BinChanged && _originalBytes != null)
                return (byte[])_originalBytes.Clone();

            return WriteGlb(root, ctx.Bin.ToArray());
        }

        // ---- save context ------------------------------------------------------------------

        private sealed class SaveContext
        {
            public JsonObject Root;
            public MemoryStream Bin;
            public int OriginalBinLength;
            public bool JsonChanged;
            public bool BinChanged;
            public Dictionary<int, int> MeshIndexMap;

            public JsonArray Accessors => (JsonArray)(Root["accessors"] ??= new JsonArray());
            public JsonArray BufferViews => (JsonArray)(Root["bufferViews"] ??= new JsonArray());

            public int AddBufferView(byte[] bytes, int? target)
            {
                Align(Bin, 4);
                int offset = (int)Bin.Position;
                Bin.Write(bytes, 0, bytes.Length);
                BinChanged = true;

                var view = new JsonObject
                {
                    ["buffer"] = 0,
                    ["byteOffset"] = offset,
                    ["byteLength"] = bytes.Length
                };
                if (target.HasValue) view["target"] = target.Value;

                BufferViews.Add(view);
                return BufferViews.Count - 1;
            }

            public int AddAccessor(byte[] bytes, string type, int componentType, int count, int? target,
                float[] min = null, float[] max = null)
            {
                int view = AddBufferView(bytes, target);
                var accessor = new JsonObject
                {
                    ["bufferView"] = view,
                    ["componentType"] = componentType,
                    ["count"] = count,
                    ["type"] = type
                };
                if (min != null) accessor["min"] = FloatArray(min);
                if (max != null) accessor["max"] = FloatArray(max);

                Accessors.Add(accessor);
                return Accessors.Count - 1;
            }
        }

        // ---- meshes and primitives ---------------------------------------------------------

        private Dictionary<int, int> SaveMeshes(SaveContext ctx)
        {
            JsonArray sourceMeshes = ctx.Root["meshes"] as JsonArray;
            int sourceCount = sourceMeshes?.Count ?? 0;

            var bySource = new Dictionary<int, GltfDocumentMesh>();
            foreach (GltfDocumentMesh mesh in _meshes)
                if (mesh.IsSourceBacked && mesh.SourceMeshIndex >= 0 && mesh.SourceMeshIndex < sourceCount)
                    bySource[mesh.SourceMeshIndex] = mesh;

            var ordered = new List<GltfDocumentMesh>();
            for (int i = 0; i < sourceCount; i++)
                if (bySource.TryGetValue(i, out GltfDocumentMesh kept)) ordered.Add(kept);

            var added = _meshes
                .Where(m => !bySource.ContainsValue(m))
                .OrderBy(m => m.SourceMeshIndex)
                .ToList();
            ordered.AddRange(added);

            var meshIndexMap = new Dictionary<int, int>();
            for (int k = 0; k < ordered.Count; k++) meshIndexMap[ordered[k].SourceMeshIndex] = k;

            bool arrayChanged = ordered.Count != sourceCount || added.Count > 0 || bySource.Count != sourceCount;
            var built = new JsonArray();

            for (int k = 0; k < ordered.Count; k++)
            {
                GltfDocumentMesh mesh = ordered[k];
                bool hasSource = mesh.IsSourceBacked && mesh.SourceMeshIndex >= 0 && mesh.SourceMeshIndex < sourceCount;
                JsonObject meshJson = hasSource
                    ? (JsonObject)sourceMeshes[mesh.SourceMeshIndex].DeepClone()
                    : new JsonObject();

                if (!hasSource)
                {
                    if (!string.IsNullOrEmpty(mesh.Name)) meshJson["name"] = mesh.Name;
                    if (mesh.DefaultMorphWeights != null) meshJson["weights"] = FloatArray(mesh.DefaultMorphWeights);
                    arrayChanged = true;
                }

                bool changed = SaveMeshPrimitives(ctx, mesh, hasSource, sourceMeshes, meshJson);

                if (hasSource && !FloatArrayEquals(mesh.DefaultMorphWeights, ReadFloats(meshJson["weights"])))
                {
                    if (mesh.DefaultMorphWeights == null) meshJson.Remove("weights");
                    else meshJson["weights"] = FloatArray(mesh.DefaultMorphWeights);
                    changed = true;
                }

                if (changed)
                {
                    arrayChanged = true;
                    ctx.JsonChanged = true;
                }

                built.Add(meshJson);
            }

            if (arrayChanged)
            {
                if (ordered.Count == 0) ctx.Root.Remove("meshes");
                else ctx.Root["meshes"] = built;
                ctx.JsonChanged = true;
            }

            return meshIndexMap;
        }

        // Returns true when the mesh JSON had to change.
        private bool SaveMeshPrimitives(SaveContext ctx, GltfDocumentMesh mesh, bool hasSource,
            JsonArray sourceMeshes, JsonObject meshJson)
        {
            JsonArray originalPrims = hasSource && mesh.SourceMeshIndex < sourceMeshes.Count
                ? sourceMeshes[mesh.SourceMeshIndex]?["primitives"] as JsonArray
                : null;

            bool sameMembership = hasSource && originalPrims != null &&
                mesh.Primitives.Count == originalPrims.Count &&
                mesh.Primitives.All(p => p.IsSourceBacked && p.SourcePrimitiveIndex >= 0 &&
                                         p.SourcePrimitiveIndex < originalPrims.Count) &&
                mesh.Primitives.Select((p, index) => p.SourcePrimitiveIndex == index).All(x => x);

            if (sameMembership && mesh.Primitives.All(p => !p.IsEdited))
            {
                bool changed = false;
                for (int i = 0; i < mesh.Primitives.Count; i++)
                {
                    GltfDocumentPrimitive primitive = mesh.Primitives[i];
                    JsonObject originalPrim = originalPrims[i] as JsonObject;
                    if (originalPrim == null) continue;

                    int originalMaterial = ReadInt(originalPrim["material"]) ?? -1;
                    if (primitive.MaterialIndex == originalMaterial) continue;

                    if (primitive.MaterialIndex >= 0) originalPrim["material"] = primitive.MaterialIndex;
                    else originalPrim.Remove("material");
                    changed = true;
                }
                return changed;
            }

            var primitives = new JsonArray();
            foreach (GltfDocumentPrimitive primitive in mesh.Primitives)
            {
                if (primitive.IsSourceBacked && !primitive.IsEdited && originalPrims != null &&
                    primitive.SourcePrimitiveIndex >= 0 && primitive.SourcePrimitiveIndex < originalPrims.Count)
                {
                    JsonObject reused = (JsonObject)originalPrims[primitive.SourcePrimitiveIndex].DeepClone();
                    int originalMaterial = ReadInt(reused["material"]) ?? -1;
                    if (primitive.MaterialIndex != originalMaterial)
                    {
                        if (primitive.MaterialIndex >= 0) reused["material"] = primitive.MaterialIndex;
                        else reused.Remove("material");
                    }
                    primitives.Add(reused);
                }
                else
                {
                    JsonObject originalForExtras = null;
                    if (primitive.IsSourceBacked && originalPrims != null &&
                        primitive.SourcePrimitiveIndex >= 0 && primitive.SourcePrimitiveIndex < originalPrims.Count)
                        originalForExtras = originalPrims[primitive.SourcePrimitiveIndex] as JsonObject;

                    primitives.Add(BuildEditedPrimitive(ctx, primitive, originalForExtras));
                }
            }

            meshJson["primitives"] = primitives;
            return true;
        }

        // Rebuilds one edited or added primitive with fresh accessors for its vertex data.
        private JsonObject BuildEditedPrimitive(SaveContext ctx, GltfDocumentPrimitive primitive, JsonObject original)
        {
            JsonObject json = original != null ? (JsonObject)original.DeepClone() : new JsonObject();
            json.Remove("attributes");
            json.Remove("indices");
            json.Remove("targets");
            json.Remove("material");

            GltfVertex[] vertices = primitive.Vertices;
            int vertexCount = vertices.Length;

            var attributes = new JsonObject();
            attributes["POSITION"] = AddPositionAccessor(ctx, vertices, withBounds: true);
            attributes["NORMAL"] = AddNormalAccessor(ctx, vertices);

            if (primitive.HasTexCoord0)
                attributes["TEXCOORD_0"] = AddVector2Accessor(ctx, vertices, Selectors.TexCoord0);
            if (primitive.HasTexCoord1)
                attributes["TEXCOORD_1"] = AddVector2Accessor(ctx, vertices, Selectors.TexCoord1);
            if (primitive.HasVertexColors)
                attributes["COLOR_0"] = AddColorAccessor(ctx, vertices);
            if (primitive.HasSkinAttributes)
            {
                attributes["JOINTS_0"] = AddJointsAccessor(ctx, vertices);
                attributes["WEIGHTS_0"] = AddWeightsAccessor(ctx, vertices);
            }

            json["attributes"] = attributes;
            json["indices"] = AddIndicesAccessor(ctx, primitive.Indices);

            if (primitive.MaterialIndex >= 0) json["material"] = primitive.MaterialIndex;

            if (primitive.HasMorphTargets)
            {
                var targets = new JsonArray();
                foreach (GltfMorphTarget target in primitive.MorphTargets)
                {
                    if (target == null)
                    {
                        targets.Add(new JsonObject());
                        continue;
                    }
                    var targetJson = new JsonObject();
                    if (target.Positions != null)
                        targetJson["POSITION"] = AddVector3Accessor(ctx, target.Positions);
                    if (target.Normals != null)
                        targetJson["NORMAL"] = AddVector3Accessor(ctx, target.Normals);
                    targets.Add(targetJson);
                }
                json["targets"] = targets;
            }

            return json;
        }

        private enum Selectors
        {
            TexCoord0,
            TexCoord1
        }

        private static byte[] PackFloats(int count, int components, Func<int, int, float> value)
        {
            using var stream = new MemoryStream(count * components * 4);
            using var writer = new BinaryWriter(stream);
            for (int i = 0; i < count; i++)
                for (int c = 0; c < components; c++)
                    writer.Write(value(i, c));
            writer.Flush();
            return stream.ToArray();
        }

        private static int AddPositionAccessor(SaveContext ctx, GltfVertex[] vertices, bool withBounds)
        {
            byte[] bytes = PackFloats(vertices.Length, 3, (i, c) =>
            {
                Vector3 p = vertices[i].Position;
                return c == 0 ? p.X : c == 1 ? p.Y : p.Z;
            });

            float[] min = null, max = null;
            if (withBounds)
            {
                min = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
                max = new[] { float.MinValue, float.MinValue, float.MinValue };
                foreach (GltfVertex vertex in vertices)
                {
                    Vector3 p = vertex.Position;
                    if (p.X < min[0]) min[0] = p.X;
                    if (p.Y < min[1]) min[1] = p.Y;
                    if (p.Z < min[2]) min[2] = p.Z;
                    if (p.X > max[0]) max[0] = p.X;
                    if (p.Y > max[1]) max[1] = p.Y;
                    if (p.Z > max[2]) max[2] = p.Z;
                }
            }

            return ctx.AddAccessor(bytes, "VEC3", 5126, vertices.Length, 34962, min, max);
        }

        private static int AddNormalAccessor(SaveContext ctx, GltfVertex[] vertices)
        {
            byte[] bytes = PackFloats(vertices.Length, 3, (i, c) =>
            {
                Vector3 v = vertices[i].Normal;
                return c == 0 ? v.X : c == 1 ? v.Y : v.Z;
            });
            return ctx.AddAccessor(bytes, "VEC3", 5126, vertices.Length, 34962);
        }

        private static int AddVector3Accessor(SaveContext ctx, Vector3[] values)
        {
            byte[] bytes = PackFloats(values.Length, 3, (i, c) =>
            {
                Vector3 v = values[i];
                return c == 0 ? v.X : c == 1 ? v.Y : v.Z;
            });
            return ctx.AddAccessor(bytes, "VEC3", 5126, values.Length, 34962);
        }

        private static int AddVector2Accessor(SaveContext ctx, GltfVertex[] vertices, Selectors selector)
        {
            byte[] bytes = PackFloats(vertices.Length, 2, (i, c) =>
            {
                Vector2 v = selector == Selectors.TexCoord0 ? vertices[i].TextureCoordinate : vertices[i].TextureCoordinateB;
                return c == 0 ? v.X : v.Y;
            });
            return ctx.AddAccessor(bytes, "VEC2", 5126, vertices.Length, 34962);
        }

        private static int AddColorAccessor(SaveContext ctx, GltfVertex[] vertices)
        {
            byte[] bytes = PackFloats(vertices.Length, 4, (i, c) =>
            {
                Vector4 v = vertices[i].Color;
                return c == 0 ? v.X : c == 1 ? v.Y : c == 2 ? v.Z : v.W;
            });
            return ctx.AddAccessor(bytes, "VEC4", 5126, vertices.Length, 34962);
        }

        private static int AddJointsAccessor(SaveContext ctx, GltfVertex[] vertices)
        {
            using var stream = new MemoryStream(vertices.Length * 8);
            using var writer = new BinaryWriter(stream);
            foreach (GltfVertex vertex in vertices)
            {
                Vector4 j = vertex.BlendIndices;
                writer.Write((ushort)Math.Clamp(j.X, 0f, 65535f));
                writer.Write((ushort)Math.Clamp(j.Y, 0f, 65535f));
                writer.Write((ushort)Math.Clamp(j.Z, 0f, 65535f));
                writer.Write((ushort)Math.Clamp(j.W, 0f, 65535f));
            }
            writer.Flush();
            return ctx.AddAccessor(stream.ToArray(), "VEC4", 5123, vertices.Length, 34962);
        }

        private static int AddWeightsAccessor(SaveContext ctx, GltfVertex[] vertices)
        {
            byte[] bytes = PackFloats(vertices.Length, 4, (i, c) =>
            {
                Vector4 v = vertices[i].BlendWeights;
                return c == 0 ? v.X : c == 1 ? v.Y : c == 2 ? v.Z : v.W;
            });
            return ctx.AddAccessor(bytes, "VEC4", 5126, vertices.Length, 34962);
        }

        private static int AddIndicesAccessor(SaveContext ctx, int[] indices)
        {
            using var stream = new MemoryStream(indices.Length * 4);
            using var writer = new BinaryWriter(stream);
            foreach (int index in indices) writer.Write((uint)index);
            writer.Flush();
            return ctx.AddAccessor(stream.ToArray(), "SCALAR", 5125, indices.Length, 34963);
        }

        // ---- nodes -------------------------------------------------------------------------

        private Dictionary<int, int> BuildNodeMap()
        {
            var nodeMap = new Dictionary<int, int>();
            for (int i = 0; i < _nodes.Count; i++)
                if (_nodes[i].SourceNodeIndex >= 0) nodeMap[_nodes[i].SourceNodeIndex] = i;
            return nodeMap;
        }

        // Skins and animations name nodes by index. Remap them when nodes were removed.
        // A joint and a skeleton root cannot be removed, so they must all resolve.
        private void SaveNodeReferences(SaveContext ctx)
        {
            JsonArray sourceNodes = ctx.Root["nodes"] as JsonArray;
            int sourceCount = sourceNodes?.Count ?? 0;
            bool sameShape = sourceNodes != null && _nodes.Count == sourceCount &&
                             _nodes.All(n => n.IsSourceBacked && n.SourceNodeIndex == n.Index);
            if (sameShape) return;

            Dictionary<int, int> nodeMap = BuildNodeMap();

            if (ctx.Root["skins"] is JsonArray skins)
            {
                foreach (JsonObject skin in skins.OfType<JsonObject>())
                {
                    int[] joints = ReadIntArray(skin["joints"]);
                    if (joints != null)
                    {
                        var mapped = new List<int>(joints.Length);
                        foreach (int old in joints)
                        {
                            if (!nodeMap.TryGetValue(old, out int mappedIndex))
                                throw new InvalidOperationException("A skin joint node is missing from the document. Remove the joint from the skin first.");
                            mapped.Add(mappedIndex);
                        }
                        if (!IntArrayEquals(joints, mapped))
                        {
                            skin["joints"] = IntArray(mapped);
                            ctx.JsonChanged = true;
                        }
                    }

                    int? skeleton = ReadInt(skin["skeleton"]);
                    if (skeleton.HasValue)
                    {
                        if (!nodeMap.TryGetValue(skeleton.Value, out int mappedIndex))
                            throw new InvalidOperationException("A skin skeleton node is missing from the document.");
                        if (mappedIndex != skeleton.Value)
                        {
                            skin["skeleton"] = mappedIndex;
                            ctx.JsonChanged = true;
                        }
                    }
                }
            }

            if (ctx.Root["animations"] is JsonArray animations)
            {
                foreach (JsonObject animation in animations.OfType<JsonObject>())
                {
                    if (animation["channels"] is not JsonArray channels) continue;

                    var kept = new JsonArray();
                    bool changed = false;

                    for (int i = 0; i < channels.Count; i++)
                    {
                        if (channels[i] is not JsonObject channel)
                        {
                            kept.Add(channels[i]?.DeepClone());
                            continue;
                        }

                        bool drop = false;
                        if (channel["target"] is JsonObject target)
                        {
                            int? nodeRef = ReadInt(target["node"]);
                            if (nodeRef.HasValue)
                            {
                                if (nodeMap.TryGetValue(nodeRef.Value, out int mappedIndex))
                                {
                                    if (mappedIndex != nodeRef.Value)
                                    {
                                        target["node"] = mappedIndex;
                                        changed = true;
                                    }
                                }
                                else
                                {
                                    drop = true;
                                    changed = true;
                                }
                            }

                            JsonObject pointerExtension = (target["extensions"] as JsonObject)?["KHR_animation_pointer"] as JsonObject;
                            string pointer = ReadString(pointerExtension?["pointer"]);
                            if (pointer != null && pointer.StartsWith("/nodes/", StringComparison.Ordinal))
                            {
                                int end = pointer.IndexOf('/', 7);
                                string number = end < 0 ? pointer.Substring(7) : pointer.Substring(7, end - 7);
                                if (int.TryParse(number, out int oldNode))
                                {
                                    if (nodeMap.TryGetValue(oldNode, out int mappedIndex))
                                    {
                                        if (mappedIndex != oldNode)
                                        {
                                            pointerExtension["pointer"] = "/nodes/" + mappedIndex + (end < 0 ? string.Empty : pointer.Substring(end));
                                            changed = true;
                                        }
                                    }
                                    else
                                    {
                                        drop = true;
                                        changed = true;
                                    }
                                }
                            }
                        }

                        if (drop) continue;
                        kept.Add(channel.DeepClone());
                    }

                    if (changed)
                    {
                        animation["channels"] = kept;
                        ctx.JsonChanged = true;
                    }
                }
            }
        }

        private void SaveNodes(SaveContext ctx)
        {
            JsonArray sourceNodes = ctx.Root["nodes"] as JsonArray;
            int sourceCount = sourceNodes?.Count ?? 0;
            Dictionary<int, int> nodeMap = BuildNodeMap();

            bool sameShape = sourceNodes != null && _nodes.Count == sourceCount &&
                             _nodes.All(n => n.IsSourceBacked && n.SourceNodeIndex == n.Index);

            if (sameShape)
            {
                for (int i = 0; i < _nodes.Count; i++)
                {
                    if (sourceNodes[i] is JsonObject nodeJson) PatchNodeJson(ctx, nodeJson, _nodes[i]);
                    else ctx.JsonChanged = true;
                }
                return;
            }

            var array = new JsonArray();
            for (int old = 0; old < sourceCount; old++)
            {
                if (!nodeMap.TryGetValue(old, out int newIndex)) continue;
                if (newIndex != array.Count)
                    throw new InvalidOperationException("Node order changed. Lossless save supports removal and appending, not reordering.");
                if (sourceNodes[old] is not JsonObject sourceJson)
                    throw new InvalidDataException($"Source node {old} is not a JSON object.");

                JsonObject nodeJson = (JsonObject)sourceJson.DeepClone();
                PatchNodeJson(ctx, nodeJson, _nodes[newIndex]);
                array.Add(nodeJson);
            }

            foreach (GltfDocumentNode node in _nodes.OrderBy(n => n.Index))
            {
                if (node.SourceNodeIndex >= 0) continue;
                var nodeJson = new JsonObject();
                PatchNodeJson(ctx, nodeJson, node);
                array.Add(nodeJson);
            }

            if (array.Count == 0) ctx.Root.Remove("nodes");
            else ctx.Root["nodes"] = array;
            ctx.JsonChanged = true;
        }

        private void PatchNodeJson(SaveContext ctx, JsonObject json, GltfDocumentNode wrapper)
        {
            GltfNode node = wrapper.Node;

            // Name. A source node without a JSON name keeps its synthesized typed name unread.
            string originalName = ReadString(json["name"]);
            if (originalName != null)
            {
                if (node.Name != originalName)
                {
                    json["name"] = node.Name;
                    ctx.JsonChanged = true;
                }
            }
            else if (!wrapper.IsSourceBacked && !string.IsNullOrEmpty(node.Name))
            {
                json["name"] = node.Name;
                ctx.JsonChanged = true;
            }

            // Transform. Compare the effective local matrix; write only when it moved.
            Matrix current = node.HasAuthoredMatrix
                ? node.LocalTransform
                : Matrix.CreateScale(node.Scale) * Matrix.CreateFromQuaternion(node.Rotation) * Matrix.CreateTranslation(node.Translation);
            Matrix original = OriginalLocalMatrix(json);

            if (!MatricesClose(current, original))
            {
                if (node.HasAuthoredMatrix)
                {
                    Matrix m = node.LocalTransform;
                    json["matrix"] = FloatArray(new[]
                    {
                        m.M11, m.M12, m.M13, m.M14,
                        m.M21, m.M22, m.M23, m.M24,
                        m.M31, m.M32, m.M33, m.M34,
                        m.M41, m.M42, m.M43, m.M44
                    });
                    json.Remove("translation");
                    json.Remove("rotation");
                    json.Remove("scale");
                }
                else
                {
                    json.Remove("matrix");
                    float[] originalT = ReadFloats(json["translation"]) ?? new[] { 0f, 0f, 0f };
                    if (originalT.Length < 3 || originalT[0] != node.Translation.X || originalT[1] != node.Translation.Y || originalT[2] != node.Translation.Z)
                        json["translation"] = FloatArray(new[] { node.Translation.X, node.Translation.Y, node.Translation.Z });

                    float[] originalR = ReadFloats(json["rotation"]) ?? new[] { 0f, 0f, 0f, 1f };
                    if (originalR.Length < 4 || originalR[0] != node.Rotation.X || originalR[1] != node.Rotation.Y ||
                        originalR[2] != node.Rotation.Z || originalR[3] != node.Rotation.W)
                        json["rotation"] = FloatArray(new[] { node.Rotation.X, node.Rotation.Y, node.Rotation.Z, node.Rotation.W });

                    float[] originalS = ReadFloats(json["scale"]) ?? new[] { 1f, 1f, 1f };
                    if (originalS.Length < 3 || originalS[0] != node.Scale.X || originalS[1] != node.Scale.Y || originalS[2] != node.Scale.Z)
                        json["scale"] = FloatArray(new[] { node.Scale.X, node.Scale.Y, node.Scale.Z });
                }
                ctx.JsonChanged = true;
            }

            // KHR_node_visibility.
            JsonObject extensions = json["extensions"] as JsonObject;
            JsonObject visibility = extensions?["KHR_node_visibility"] as JsonObject;
            bool originalVisible = ReadBool(visibility?["visible"]) ?? true;
            if (node.IsVisible != originalVisible)
            {
                if (json["extensions"] is not JsonObject ext)
                {
                    ext = new JsonObject();
                    json["extensions"] = ext;
                }
                if (ext["KHR_node_visibility"] is not JsonObject vis)
                {
                    vis = new JsonObject();
                    ext["KHR_node_visibility"] = vis;
                }
                vis["visible"] = node.IsVisible;
                ctx.JsonChanged = true;
            }

            // Mesh and skin.
            if (wrapper.Mesh != null)
            {
                if (!ctx.MeshIndexMap.TryGetValue(wrapper.Mesh.SourceMeshIndex, out int target))
                    throw new InvalidOperationException($"Node '{node.Name}' uses mesh id {wrapper.Mesh.Id} that is not in the document mesh list.");
                if (ReadInt(json["mesh"]) != target)
                {
                    json["mesh"] = target;
                    ctx.JsonChanged = true;
                }
            }
            else if (json["mesh"] != null)
            {
                json.Remove("mesh");
                ctx.JsonChanged = true;
            }

            if (node.SkinIndex.HasValue)
            {
                if (ReadInt(json["skin"]) != node.SkinIndex.Value)
                {
                    json["skin"] = node.SkinIndex.Value;
                    ctx.JsonChanged = true;
                }
            }
            else if (json["skin"] != null)
            {
                json.Remove("skin");
                ctx.JsonChanged = true;
            }

            // Children, mapped to current document indices.
            var currentChildren = new List<int>(wrapper.ChildList.Count);
            foreach (GltfDocumentNode child in wrapper.ChildList) currentChildren.Add(child.Node.Index);
            int[] originalChildren = ReadIntArray(json["children"]);
            if (!IntArrayEquals(originalChildren, currentChildren))
            {
                if (currentChildren.Count == 0) json.Remove("children");
                else json["children"] = IntArray(currentChildren);
                ctx.JsonChanged = true;
            }

            // Morph weights: per node, over the mesh default.
            if (wrapper.Mesh != null)
            {
                int targetCount = wrapper.Mesh.Primitives.Count > 0
                    ? wrapper.Mesh.Primitives[0].MorphTargets?.Count ?? 0
                    : 0;
                float[] originalWeights = ReadFloats(json["weights"]);

                if (targetCount == 0)
                {
                    if (originalWeights != null)
                    {
                        json.Remove("weights");
                        ctx.JsonChanged = true;
                    }
                }
                else
                {
                    float[] defaultWeights = GltfLoader.BuildAuthoredWeights(targetCount, wrapper.Mesh.DefaultMorphWeights, null);
                    float[] effective = GltfLoader.BuildAuthoredWeights(targetCount, null, wrapper.MorphWeights);

                    if (originalWeights == null)
                    {
                        if (wrapper.MorphWeights != null && !FloatArrayEquals(effective, defaultWeights))
                        {
                            json["weights"] = FloatArray(effective);
                            ctx.JsonChanged = true;
                        }
                    }
                    else if (wrapper.MorphWeights == null)
                    {
                        json.Remove("weights");
                        ctx.JsonChanged = true;
                    }
                    else if (!FloatArrayEquals(effective, originalWeights))
                    {
                        json["weights"] = FloatArray(effective);
                        ctx.JsonChanged = true;
                    }
                }
            }
        }

        private static Matrix OriginalLocalMatrix(JsonObject json)
        {
            float[] matrix = ReadFloats(json["matrix"]);
            if (matrix != null && matrix.Length == 16)
            {
                return new Matrix(
                    matrix[0], matrix[1], matrix[2], matrix[3],
                    matrix[4], matrix[5], matrix[6], matrix[7],
                    matrix[8], matrix[9], matrix[10], matrix[11],
                    matrix[12], matrix[13], matrix[14], matrix[15]);
            }

            float[] t = ReadFloats(json["translation"]) ?? new[] { 0f, 0f, 0f };
            float[] r = ReadFloats(json["rotation"]) ?? new[] { 0f, 0f, 0f, 1f };
            float[] s = ReadFloats(json["scale"]) ?? new[] { 1f, 1f, 1f };

            Vector3 translation = t.Length >= 3 ? new Vector3(t[0], t[1], t[2]) : Vector3.Zero;
            Quaternion rotation = r.Length >= 4
                ? new Quaternion(r[0], r[1], r[2], r[3])
                : Quaternion.Identity;
            Vector3 scale = s.Length >= 3 ? new Vector3(s[0], s[1], s[2]) : Vector3.One;

            return Matrix.CreateScale(scale) * Matrix.CreateFromQuaternion(rotation) * Matrix.CreateTranslation(translation);
        }

        private static bool MatricesClose(Matrix a, Matrix b)
        {
            // Compare in world terms: the effective matrix may come from TRS composition.
            const float tolerance = 1e-5f;
            for (int row = 0; row < 4; row++)
            for (int col = 0; col < 4; col++)
            {
                float x = a[row, col];
                float y = b[row, col];
                if (Math.Abs(x - y) > tolerance * (1f + Math.Max(Math.Abs(x), Math.Abs(y)))) return false;
            }
            return true;
        }

        // ---- scenes ------------------------------------------------------------------------

        private void SaveScenes(SaveContext ctx)
        {
            Dictionary<int, int> nodeMap = BuildNodeMap();

            List<int> currentRoots = _sceneRoots.Select(n => n.Node.Index).ToList();
            JsonArray scenes = ctx.Root["scenes"] as JsonArray;
            int sceneIndex = ReadInt(ctx.Root["scene"]) ?? -1;

            if (scenes != null && sceneIndex >= 0 && sceneIndex < scenes.Count && scenes[sceneIndex] is JsonObject scene)
            {
                int[] originalNodes = ReadIntArray(scene["nodes"]);
                var mappedOriginal = new List<int>();
                if (originalNodes != null)
                    foreach (int old in originalNodes)
                        if (nodeMap.TryGetValue(old, out int mapped)) mappedOriginal.Add(mapped);

                // A removed scene node leaves a stale index in the JSON even when the
                // remaining mapped roots match the document roots.
                bool sceneNodeRemoved = originalNodes != null && mappedOriginal.Count != originalNodes.Length;
                if (sceneNodeRemoved || !IntArrayEquals(mappedOriginal.ToArray(), currentRoots))
                {
                    if (currentRoots.Count == 0) scene.Remove("nodes");
                    else scene["nodes"] = IntArray(currentRoots);
                    ctx.JsonChanged = true;
                }
                return;
            }

            // No scene in the source. Add one only when the document added or changed roots.
            bool hasNewNodes = _nodes.Any(n => !n.IsSourceBacked || n.SourceNodeIndex < 0);
            bool hasSourceNodes = RootJson?["nodes"] != null;
            if (!hasNewNodes && hasSourceNodes) return;
            if (currentRoots.Count == 0) return;

            ctx.Root["scenes"] = new JsonArray(new JsonObject { ["nodes"] = IntArray(currentRoots) });
            ctx.Root["scene"] = 0;
            ctx.JsonChanged = true;
        }

        // ---- materials ---------------------------------------------------------------------

        private void SaveMaterials(SaveContext ctx)
        {
            JsonArray materials = ctx.Root["materials"] as JsonArray;
            if (materials == null) return;

            foreach (GltfMaterial material in Model.Materials)
            {
                int index = material?.MaterialIndex ?? -1;
                if (index < 0 || index >= materials.Count) continue;
                if (materials[index] is not JsonObject json) continue;
                if (!MaterialChanged(material, json)) continue;

                WriteMaterial(json, material);
                ctx.JsonChanged = true;
            }
        }

        private static bool MaterialChanged(GltfMaterial material, JsonObject json)
        {
            if (ReadString(json["name"]) != material.Name) return true;

            JsonObject pbr = json["pbrMetallicRoughness"] as JsonObject;
            float[] baseColor = ReadFloats(pbr?["baseColorFactor"]) ?? new[] { 1f, 1f, 1f, 1f };
            Vector4 f = material.BaseColorFactor;
            if (baseColor.Length < 4 || baseColor[0] != f.X || baseColor[1] != f.Y || baseColor[2] != f.Z || baseColor[3] != f.W)
                return true;

            float metallic = ReadFloat(pbr?["metallicFactor"]) ?? 1f;
            if (metallic != material.MetallicFactor) return true;
            float roughness = ReadFloat(pbr?["roughnessFactor"]) ?? 1f;
            if (roughness != material.RoughnessFactor) return true;

            if ((ReadString(json["alphaMode"]) ?? "OPAQUE") != (material.AlphaMode ?? "OPAQUE")) return true;
            float cutoff = ReadFloat(json["alphaCutoff"]) ?? 0.5f;
            if (cutoff != material.AlphaCutoff) return true;
            if ((ReadBool(json["doubleSided"]) ?? false) != material.IsDoubleSided) return true;

            // With KHR_materials_emissive_strength the typed colour already holds the strength;
            // that extension is left alone, as the old writer did.
            bool hasEmissiveStrength = (json["extensions"] as JsonObject)?["KHR_materials_emissive_strength"] != null;
            if (!hasEmissiveStrength)
            {
                float[] emissive = ReadFloats(json["emissiveFactor"]) ?? new[] { 0f, 0f, 0f };
                if (emissive.Length < 3 || emissive[0] != material.EmissiveColor.X ||
                    emissive[1] != material.EmissiveColor.Y || emissive[2] != material.EmissiveColor.Z)
                    return true;
            }

            return false;
        }

        private static void WriteMaterial(JsonObject json, GltfMaterial material)
        {
            if (material.Name == null) json.Remove("name");
            else json["name"] = material.Name;

            if (json["pbrMetallicRoughness"] is not JsonObject pbr)
            {
                pbr = new JsonObject();
                json["pbrMetallicRoughness"] = pbr;
            }
            Vector4 f = material.BaseColorFactor;
            pbr["baseColorFactor"] = FloatArray(new[] { f.X, f.Y, f.Z, f.W });
            pbr["metallicFactor"] = material.MetallicFactor;
            pbr["roughnessFactor"] = material.RoughnessFactor;

            json["alphaMode"] = material.AlphaMode ?? "OPAQUE";
            json["alphaCutoff"] = material.AlphaCutoff;
            json["doubleSided"] = material.IsDoubleSided;

            bool hasEmissiveStrength = (json["extensions"] as JsonObject)?["KHR_materials_emissive_strength"] != null;
            if (!hasEmissiveStrength)
                json["emissiveFactor"] = FloatArray(new[] { material.EmissiveColor.X, material.EmissiveColor.Y, material.EmissiveColor.Z });
        }

        // ---- images ------------------------------------------------------------------------

        private void SaveImages(SaveContext ctx)
        {
            if (_imageBytes.Count == 0) return;

            JsonArray images = ctx.Root["images"] as JsonArray;
            foreach (KeyValuePair<int, byte[]> pair in _imageBytes.OrderBy(p => p.Key))
            {
                int index = pair.Key;
                int view = ctx.AddBufferView(pair.Value, null);
                JsonObject json;

                if (images != null && index < images.Count && images[index] is JsonObject existing)
                {
                    json = existing;
                }
                else
                {
                    if (images == null)
                    {
                        images = new JsonArray();
                        ctx.Root["images"] = images;
                    }
                    while (images.Count < index) images.Add(new JsonObject());
                    json = new JsonObject();
                    GltfImage typed = Model.Images.FirstOrDefault(i => i.ImageIndex == index);
                    if (typed != null && !string.IsNullOrEmpty(typed.Name)) json["name"] = typed.Name;
                    images.Add(json);
                }

                json["mimeType"] = _imageMime[index];
                json["bufferView"] = view;
                json.Remove("uri");
                ctx.JsonChanged = true;
            }
        }

        // ---- buffers and GLB container -----------------------------------------------------

        private static void UpdateBuffer(JsonObject root, int byteLength)
        {
            if (root["buffers"] is not JsonArray buffers)
            {
                buffers = new JsonArray();
                root["buffers"] = buffers;
            }
            if (buffers.Count == 0) buffers.Add(new JsonObject());
            if (buffers[0] is not JsonObject buffer)
            {
                buffer = new JsonObject();
                buffers[0] = buffer;
            }
            buffer.Remove("uri");
            buffer["byteLength"] = byteLength;
        }

        private static byte[] WriteGlb(JsonObject root, byte[] bin)
        {
            byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
            int jsonPadded = (json.Length + 3) & ~3;
            int binPadded = bin.Length > 0 ? (bin.Length + 3) & ~3 : 0;
            int total = 12 + 8 + jsonPadded + (binPadded > 0 ? 8 + binPadded : 0);

            using var stream = new MemoryStream(total);
            using var writer = new BinaryWriter(stream);
            writer.Write(0x46546C67); // "glTF"
            writer.Write(2u);
            writer.Write((uint)total);

            writer.Write((uint)jsonPadded);
            writer.Write(0x4E4F534A); // JSON
            writer.Write(json);
            for (int i = json.Length; i < jsonPadded; i++) writer.Write((byte)0x20);

            if (binPadded > 0)
            {
                writer.Write((uint)binPadded);
                writer.Write(0x004E4942); // BIN\0
                writer.Write(bin);
                for (int i = bin.Length; i < binPadded; i++) writer.Write((byte)0);
            }

            writer.Flush();
            return stream.ToArray();
        }

        // ---- small JSON and binary helpers -------------------------------------------------

        private static void Align(Stream stream, int alignment)
        {
            while ((stream.Position & (alignment - 1)) != 0) stream.WriteByte(0);
        }

        private static JsonArray FloatArray(IEnumerable<float> values) =>
            new JsonArray(values.Select(v => (JsonNode)JsonValue.Create(v)).ToArray());

        private static JsonArray IntArray(IEnumerable<int> values) =>
            new JsonArray(values.Select(v => (JsonNode)JsonValue.Create(v)).ToArray());

        private static string ReadString(JsonNode node) =>
            node is JsonValue value && value.TryGetValue(out string text) ? text : null;

        private static int? ReadInt(JsonNode node) =>
            node is JsonValue value && value.TryGetValue(out int number) ? number : (int?)null;

        private static float? ReadFloat(JsonNode node) =>
            node is JsonValue value && value.TryGetValue(out float number) ? number : (float?)null;

        private static bool? ReadBool(JsonNode node) =>
            node is JsonValue value && value.TryGetValue(out bool flag) ? flag : (bool?)null;

        private static float[] ReadFloats(JsonNode node)
        {
            if (node is not JsonArray array) return null;
            var result = new float[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                if (array[i] is not JsonValue value || !value.TryGetValue(out float number)) return null;
                result[i] = number;
            }
            return result;
        }

        private static int[] ReadIntArray(JsonNode node)
        {
            if (node is not JsonArray array) return null;
            var result = new int[array.Count];
            for (int i = 0; i < array.Count; i++)
            {
                if (array[i] is not JsonValue value || !value.TryGetValue(out int number)) return null;
                result[i] = number;
            }
            return result;
        }

        private static bool FloatArrayEquals(float[] a, float[] b)
        {
            if (a == null || a.Length == 0) return b == null || b.Length == 0;
            if (b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static bool IntArrayEquals(int[] a, IList<int> b)
        {
            if (a == null || a.Length == 0) return b == null || b.Count == 0;
            if (b == null || a.Length != b.Count) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }
}
