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
    // Lossless save for GltfDocument: GLB and .gltf.
    // Rule (INITIAL_RULES.md, rule 4): an untouched item keeps its original JSON and its
    // original bytes. An edited or added item is rebuilt. Generated data (normals, tangents,
    // UV1 mirror, weights, alpha) is written only for edited primitives.
    // A save with no changes in the same format returns the original file bytes exactly.
    public sealed partial class GltfDocument
    {
        // Validates and builds the complete GLB first, writes it to a temporary file next to
        // the destination, then replaces the destination. A failed save leaves the old file
        // untouched. With compact true, unused accessors and bufferViews are dropped and
        // the binary chunk is rebuilt from the data still in use.
        public void SaveGlb(string filePath, bool compact = false)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentNullException(nameof(filePath));

            byte[] bytes = ToGlbBytes(compact);
            string fullPath = Path.GetFullPath(filePath);
            string folder = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            string tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(tempPath, bytes);
                File.Move(tempPath, fullPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch { }
                throw;
            }
        }

        // Throws GltfValidationException when the document has validation errors.
        // Warnings never block a save.
        public void EnsureValidForSave()
        {
            var errors = Validate().Where(i => i.Severity == GltfIssueSeverity.Error).ToList();
            if (errors.Count > 0) throw new GltfValidationException(errors);
        }

        public void Save(Stream stream, bool compact = false)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            byte[] bytes = ToGlbBytes(compact);
            stream.Write(bytes, 0, bytes.Length);
        }

        public byte[] ToGlbBytes(bool compact = false)
        {
            SaveBuild build = BuildSave(compact);
            JsonObject root = build.Root;
            byte[] binBytes = build.Bin;

            if (!_originalIsGltf && !build.Changed && _originalBytes != null)
                return (byte[])_originalBytes.Clone();

            // A GLB embeds buffer 0 and names no URI for it. A document loaded from a .gltf
            // file is converted here, so its buffer 0 URI is dropped.
            if (build.BinChanged || build.Compacted || _originalIsGltf)
                SetBuffer(root, binBytes.Length, null);

            return WriteGlb(root, binBytes);
        }

        // Saves the document as a .gltf file plus its buffer file. Buffer 0 keeps its
        // source form: a relative URI writes the buffer file relative to the .gltf folder,
        // and a data URI stays embedded. A document without a buffer gets a sidecar
        // <name>.bin file when it has binary data. A save with no changes writes the
        // original .gltf bytes exactly and leaves the buffer file untouched when it stays
        // in the same folder. With compact true, unused accessors and bufferViews are
        // dropped, like the GLB save. A failed save leaves the old files untouched and
        // removes the temporary files.
        public void SaveGltf(string filePath, bool compact = false)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentNullException(nameof(filePath));

            string fullPath = Path.GetFullPath(filePath);
            string folder = Path.GetDirectoryName(fullPath) ?? string.Empty;
            Directory.CreateDirectory(folder);

            SaveBuild build = BuildSave(compact);
            bool reuseOriginal = _originalIsGltf && !build.Changed && _originalBytes != null;
            string bufferUri = ReadGltfBufferUri();

            byte[] jsonBytes;
            string binTargetPath = null;
            byte[] binBytes = build.Bin;
            bool writeBin = false;

            if (reuseOriginal)
            {
                jsonBytes = (byte[])_originalBytes.Clone();
                if (_originalBin != null && IsRelativeFileUri(bufferUri))
                {
                    binTargetPath = Path.GetFullPath(Path.Combine(folder, Uri.UnescapeDataString(bufferUri)));
                    if (!string.Equals(OriginalBufferPath(bufferUri), binTargetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        binBytes = _originalBin;
                        writeBin = true;
                    }
                }
            }
            else
            {
                JsonObject root = build.Root;
                bool hasBuffer = root["buffers"] is JsonArray buffers && buffers.Count > 0;

                if (!string.IsNullOrEmpty(bufferUri) && bufferUri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    if (hasBuffer || binBytes.Length > 0)
                        SetBuffer(root, binBytes.Length, RewriteDataUri(bufferUri, binBytes));
                }
                else if (hasBuffer || binBytes.Length > 0)
                {
                    if (!string.IsNullOrEmpty(bufferUri) && !IsRelativeFileUri(bufferUri))
                        throw new NotSupportedException(
                            $"Cannot save buffer URI '{bufferUri}'. Use a relative file URI or a data URI.");
                    string outputUri = string.IsNullOrEmpty(bufferUri)
                        ? Path.GetFileNameWithoutExtension(fullPath) + ".bin"
                        : bufferUri;
                    binTargetPath = Path.GetFullPath(Path.Combine(folder, Uri.UnescapeDataString(outputUri)));
                    SetBuffer(root, binBytes.Length, outputUri);
                    bool sameFile = _originalIsGltf && !string.IsNullOrEmpty(bufferUri) &&
                        string.Equals(OriginalBufferPath(bufferUri), binTargetPath, StringComparison.OrdinalIgnoreCase);
                    writeBin = !(sameFile && !build.BinChanged && !build.Compacted);
                }

                jsonBytes = Encoding.UTF8.GetBytes(root.ToJsonString());
            }

            WriteGltfFiles(fullPath, jsonBytes, writeBin ? binTargetPath : null, binBytes);
        }

        private sealed class SaveBuild
        {
            public JsonObject Root;
            public byte[] Bin;
            public bool BinChanged;
            public bool Compacted;
            public bool Changed;
        }

        // Shared save pass for GLB and .gltf: validates, clones the source JSON, keeps the
        // original buffer bytes and appends rebuilt data. An unchanged document reports
        // Changed false so the caller can reuse the original bytes for its own format.
        private SaveBuild BuildSave(bool compact)
        {
            EnsureValidForSave();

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
            SaveLights(ctx);
            SaveNodes(ctx);
            SaveSkins(ctx);
            SaveNodeReferences(ctx);
            SaveAnimations(ctx);
            SaveScenes(ctx);
            SaveTextures(ctx);
            SaveMaterials(ctx);
            SaveImages(ctx);

            SaveEditorIdentity(ctx);

            bool untouched = !ctx.JsonChanged && !ctx.BinChanged;
            byte[] binBytes = ctx.Bin.ToArray();
            bool compacted = false;
            if (compact && !untouched)
            {
                binBytes = CompactBuffers(root, binBytes);
                compacted = true;
            }

            return new SaveBuild
            {
                Root = root,
                Bin = binBytes,
                BinChanged = ctx.BinChanged,
                Compacted = compacted,
                Changed = !untouched || compacted
            };
        }

        private string ReadGltfBufferUri()
        {
            if (RootJson?["buffers"] is not JsonArray buffers || buffers.Count == 0) return null;
            if (buffers[0] is not JsonObject buffer) return null;
            return ReadString(buffer["uri"]);
        }

        private string OriginalBufferPath(string uri)
        {
            if (SourcePath == null || !IsRelativeFileUri(uri)) return null;
            string folder = Path.GetDirectoryName(SourcePath) ?? string.Empty;
            return Path.GetFullPath(Path.Combine(folder, Uri.UnescapeDataString(uri)));
        }

        // Writes the buffer file first, then the .gltf JSON file. Both go through a
        // temporary file next to the destination; a failed save removes the temporary files.
        private static void WriteGltfFiles(string jsonPath, byte[] jsonBytes, string binPath, byte[] binBytes)
        {
            string jsonTemp = null;
            string binTemp = null;
            try
            {
                if (binPath != null)
                {
                    string binFolder = Path.GetDirectoryName(binPath);
                    if (!string.IsNullOrEmpty(binFolder)) Directory.CreateDirectory(binFolder);
                    binTemp = binPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllBytes(binTemp, binBytes);
                }

                jsonTemp = jsonPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(jsonTemp, jsonBytes);

                if (binTemp != null)
                {
                    File.Move(binTemp, binPath, overwrite: true);
                    binTemp = null;
                }
                File.Move(jsonTemp, jsonPath, overwrite: true);
                jsonTemp = null;
            }
            catch
            {
                try { if (binTemp != null && File.Exists(binTemp)) File.Delete(binTemp); }
                catch { }
                try { if (jsonTemp != null && File.Exists(jsonTemp)) File.Delete(jsonTemp); }
                catch { }
                throw;
            }
        }

        private static bool IsRelativeFileUri(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return false;
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return false;
            if (uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return false;
            if (uri.IndexOf("://", StringComparison.Ordinal) >= 0) return false;
            return !Path.IsPathRooted(uri);
        }

        private static string RewriteDataUri(string originalUri, byte[] bytes)
        {
            int comma = originalUri.IndexOf(',');
            string header = comma > 0 ? originalUri.Substring(0, comma) : "data:application/octet-stream";
            if (header.IndexOf(";base64", StringComparison.OrdinalIgnoreCase) < 0) header += ";base64";
            return header + "," + Convert.ToBase64String(bytes);
        }

        private static void SetBuffer(JsonObject root, int byteLength, string uri)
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
            if (uri == null) buffer.Remove("uri");
            else buffer["uri"] = uri;
            buffer["byteLength"] = byteLength;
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
            public Dictionary<int, int> NodeLightSlots;
            public bool RemoveNodeLightLinks;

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
                JsonArray targetPrims = meshJson["primitives"] as JsonArray;
                if (targetPrims == null) return false;

                bool changed = false;
                for (int i = 0; i < mesh.Primitives.Count; i++)
                {
                    GltfDocumentPrimitive primitive = mesh.Primitives[i];
                    if (targetPrims[i] is not JsonObject originalPrim) continue;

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
            if (primitive.HasDeclaredTangents)
                attributes["TANGENT"] = AddTangentAccessor(ctx, vertices);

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

            // Keep attributes this document does not model (for example a third UV set,
            // JOINTS_1 or underscore-prefixed data). Their accessors and bufferViews are
            // still in the file, so their original accessor index stays valid.
            if (original?["attributes"] is JsonObject originalAttributes)
            {
                foreach (KeyValuePair<string, JsonNode> pair in originalAttributes)
                {
                    if (RegeneratedAttributes.Contains(pair.Key)) continue;
                    attributes[pair.Key] = pair.Value != null ? pair.Value.DeepClone() : null;
                }
            }

            json["attributes"] = attributes;
            json["indices"] = AddIndicesAccessor(ctx, primitive.Indices);

            if (primitive.MaterialIndex >= 0) json["material"] = primitive.MaterialIndex;

            if (primitive.HasMorphTargets)
            {
                var targets = new JsonArray();
                JsonArray originalTargets = original?["targets"] as JsonArray;
                for (int t = 0; t < primitive.MorphTargets.Count; t++)
                {
                    GltfMorphTarget target = primitive.MorphTargets[t];
                    if (target == null)
                    {
                        targets.Add(new JsonObject());
                        continue;
                    }
                    JsonObject originalTarget = originalTargets != null && t < originalTargets.Count
                        ? originalTargets[t] as JsonObject
                        : null;
                    var targetJson = originalTarget != null ? (JsonObject)originalTarget.DeepClone() : new JsonObject();
                    targetJson.Remove("POSITION");
                    targetJson.Remove("NORMAL");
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

        // TANGENT is VEC4: the xyz direction plus handedness (+1 or -1).
        private static int AddTangentAccessor(SaveContext ctx, GltfVertex[] vertices)
        {
            byte[] bytes = new byte[vertices.Length * 16];
            int at = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                GltfVertex v = vertices[i];
                Vector3 tangent = v.Tangent;
                float handedness = 1f;
                if (tangent.LengthSquared() > 1e-12f && v.Normal.LengthSquared() > 1e-12f &&
                    v.BiTangent.LengthSquared() > 1e-12f &&
                    Vector3.Dot(Vector3.Cross(v.Normal, tangent), v.BiTangent) < 0f)
                    handedness = -1f;

                WriteFloat(bytes, at, tangent.X);
                WriteFloat(bytes, at + 4, tangent.Y);
                WriteFloat(bytes, at + 8, tangent.Z);
                WriteFloat(bytes, at + 12, handedness);
                at += 16;
            }
            return ctx.AddAccessor(bytes, "VEC4", 5126, vertices.Length, 34962);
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

        // Animations name nodes by index. Remap them when nodes were removed.
        private void SaveNodeReferences(SaveContext ctx)
        {
            JsonArray sourceNodes = ctx.Root["nodes"] as JsonArray;
            int sourceCount = sourceNodes?.Count ?? 0;
            bool sameShape = sourceNodes != null && _nodes.Count == sourceCount &&
                             _nodes.All(n => n.IsSourceBacked && n.SourceNodeIndex == n.Index);
            if (sameShape) return;

            Dictionary<int, int> nodeMap = BuildNodeMap();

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

            // The document order can differ from the source order after removal, appending
            // or reordering. Build the array in document order and reuse each source node
            // JSON by its source index.
            var array = new JsonArray();
            foreach (GltfDocumentNode node in _nodes)
            {
                JsonObject nodeJson;
                if (node.IsSourceBacked && node.SourceNodeIndex >= 0 && node.SourceNodeIndex < sourceCount &&
                    sourceNodes[node.SourceNodeIndex] is JsonObject sourceJson)
                    nodeJson = (JsonObject)sourceJson.DeepClone();
                else
                    nodeJson = new JsonObject();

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

            // KHR_lights_punctual: the node names one light by its table slot.
            JsonObject nodeExtensions = json["extensions"] as JsonObject;
            JsonObject nodePunctual = nodeExtensions?["KHR_lights_punctual"] as JsonObject;
            int lightSlot = ctx.NodeLightSlots != null &&
                            ctx.NodeLightSlots.TryGetValue(node.Index, out int mappedLight) ? mappedLight : -1;
            if (lightSlot >= 0)
            {
                if (ReadInt(nodePunctual?["light"]) != lightSlot)
                {
                    if (json["extensions"] is not JsonObject ext)
                    {
                        ext = new JsonObject();
                        json["extensions"] = ext;
                    }
                    if (ext["KHR_lights_punctual"] is not JsonObject lightExt)
                    {
                        lightExt = new JsonObject();
                        ext["KHR_lights_punctual"] = lightExt;
                    }
                    lightExt["light"] = lightSlot;
                    EnsureExtensionUsed(ctx, "KHR_lights_punctual");
                    ctx.JsonChanged = true;
                }
            }
            else if (ctx.RemoveNodeLightLinks && nodePunctual != null && nodePunctual["light"] != null)
            {
                nodePunctual.Remove("light");
                if (nodePunctual.Count == 0) nodeExtensions.Remove("KHR_lights_punctual");
                if (nodeExtensions.Count == 0) json.Remove("extensions");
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
                // remaining mapped roots match the document roots. Compare the JSON text
                // with the current indices too, because a reordered node index can differ
                // from its source index without changing which nodes are roots.
                bool sceneNodeRemoved = originalNodes != null && mappedOriginal.Count != originalNodes.Length;
                bool jsonMatches = originalNodes == null
                    ? currentRoots.Count == 0
                    : IntArrayEquals(originalNodes, currentRoots);
                if (sceneNodeRemoved || !jsonMatches)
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

        // ---- textures ----------------------------------------------------------------------

        private void SaveTextures(SaveContext ctx)
        {
            JsonArray sourceTextures = ctx.Root["textures"] as JsonArray;
            if (Model.Textures.Count == 0)
            {
                if (sourceTextures != null && sourceTextures.Count > 0)
                {
                    ctx.Root.Remove("textures");
                    ctx.JsonChanged = true;
                }
                return;
            }

            var rebuilt = new JsonArray();
            bool changed = false;
            for (int i = 0; i < Model.Textures.Count; i++)
            {
                GltfTexture texture = Model.Textures[i];
                if (texture == null) throw new InvalidOperationException($"Texture {i} is null.");
                texture.Index = i;

                JsonObject json = null;
                if (texture.SourceTextureIndex >= 0 && sourceTextures != null &&
                    texture.SourceTextureIndex < sourceTextures.Count &&
                    sourceTextures[texture.SourceTextureIndex] is JsonObject sourceTexture)
                    json = (JsonObject)sourceTexture.DeepClone();
                bool added = json == null;
                if (added) json = new JsonObject();
                if (added || TextureChanged(texture, json))
                {
                    WriteTexture(json, texture);
                    changed = true;
                }
                rebuilt.Add(json);
            }

            if (sourceTextures == null || sourceTextures.Count != rebuilt.Count)
                changed = true;
            else
            {
                for (int i = 0; i < Model.Textures.Count; i++)
                    if (Model.Textures[i].SourceTextureIndex != i) { changed = true; break; }
            }

            if (changed)
            {
                ctx.Root["textures"] = rebuilt;
                ctx.JsonChanged = true;
            }
        }

        private static bool TextureChanged(GltfTexture texture, JsonObject json)
        {
            if (ReadString(json["name"]) != texture.Name) return true;
            if ((ReadInt(json["source"]) ?? -1) != (texture.Source ?? -1)) return true;
            if ((ReadInt(json["sampler"]) ?? -1) != (texture.Sampler ?? -1)) return true;
            return false;
        }

        private static void WriteTexture(JsonObject json, GltfTexture texture)
        {
            if (texture.Name == null) json.Remove("name");
            else json["name"] = texture.Name;
            if (texture.Source.HasValue) json["source"] = texture.Source.Value;
            else json.Remove("source");
            if (texture.Sampler.HasValue) json["sampler"] = texture.Sampler.Value;
            else json.Remove("sampler");
        }

        // ---- materials ---------------------------------------------------------------------

        private void SaveMaterials(SaveContext ctx)
        {
            JsonArray sourceMaterials = ctx.Root["materials"] as JsonArray;
            if (Model.Materials.Count == 0)
            {
                if (sourceMaterials != null && sourceMaterials.Count > 0)
                {
                    ctx.Root.Remove("materials");
                    ctx.JsonChanged = true;
                }
                return;
            }

            var rebuilt = new JsonArray();
            bool changed = false;
            for (int i = 0; i < Model.Materials.Count; i++)
            {
                GltfMaterial material = Model.Materials[i];
                if (material == null) throw new InvalidOperationException($"Material {i} is null.");
                material.MaterialIndex = i;

                JsonObject json = null;
                if (material.SourceMaterialIndex >= 0 && sourceMaterials != null &&
                    material.SourceMaterialIndex < sourceMaterials.Count &&
                    sourceMaterials[material.SourceMaterialIndex] is JsonObject sourceMaterial)
                    json = (JsonObject)sourceMaterial.DeepClone();
                bool added = json == null;
                if (added) json = new JsonObject();
                bool force = material.SourceMaterialIndex < 0 || added;
                if (force || MaterialChanged(material, json))
                {
                    WriteMaterial(json, material, force, ctx);
                    changed = true;
                }
                rebuilt.Add(json);
            }

            if (sourceMaterials == null || sourceMaterials.Count != rebuilt.Count)
                changed = true;
            else
            {
                for (int i = 0; i < Model.Materials.Count; i++)
                    if (Model.Materials[i].SourceMaterialIndex != i) { changed = true; break; }
            }

            if (changed)
            {
                ctx.Root["materials"] = rebuilt;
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

            foreach (MaterialTextureSlot slot in MaterialTextureSlots)
            {
                JsonObject owner = GetMaterialTextureOwner(json, slot, create: false);
                if (TextureRefChanged(owner, slot.Property, slot.Get(material))) return true;
            }

            if (AdvancedMaterialChanged(material, json)) return true;
            return false;
        }

        private static JsonObject GetMaterialTextureOwner(JsonObject json, MaterialTextureSlot slot, bool create)
        {
            if (slot.Extension != null)
            {
                JsonObject extensions = json["extensions"] as JsonObject;
                if (extensions == null)
                {
                    if (!create) return null;
                    extensions = new JsonObject();
                    json["extensions"] = extensions;
                }
                JsonObject extension = extensions[slot.Extension] as JsonObject;
                if (extension == null)
                {
                    if (!create) return null;
                    extension = new JsonObject();
                    extensions[slot.Extension] = extension;
                }
                return extension;
            }

            if (slot.Pbr)
            {
                JsonObject pbr = json["pbrMetallicRoughness"] as JsonObject;
                if (pbr == null)
                {
                    if (!create) return null;
                    pbr = new JsonObject();
                    json["pbrMetallicRoughness"] = pbr;
                }
                return pbr;
            }

            return json;
        }

        private static bool TextureRefChanged(JsonObject owner, string property, GltfTextureRef reference)
        {
            JsonObject info = owner?[property] as JsonObject;
            bool hasReference = reference != null && reference.TextureIndex >= 0;
            if (info == null) return hasReference;
            if (!hasReference) return true;
            if ((ReadInt(info["index"]) ?? -1) != reference.TextureIndex) return true;

            JsonObject transform = (info["extensions"] as JsonObject)?["KHR_texture_transform"] as JsonObject;
            int textureCoordinate = ReadInt(info["texCoord"]) ?? 0;
            int transformCoordinate = ReadInt(transform?["texCoord"]) ?? -1;
            int effectiveCoordinate = transformCoordinate >= 0 ? transformCoordinate : textureCoordinate;
            if (Math.Min(1, effectiveCoordinate) != Math.Min(1, reference.UvSet)) return true;

            Vector2 offset = Vector2.Zero;
            Vector2 scale = Vector2.One;
            float rotation = 0f;
            if (transform != null)
            {
                float[] offsetValues = ReadFloats(transform["offset"]);
                if (offsetValues != null && offsetValues.Length >= 2)
                    offset = new Vector2(offsetValues[0], offsetValues[1]);
                float[] scaleValues = ReadFloats(transform["scale"]);
                if (scaleValues != null && scaleValues.Length >= 2)
                    scale = new Vector2(scaleValues[0], scaleValues[1]);
                rotation = ReadFloat(transform["rotation"]) ?? 0f;
            }
            GltfTextureUvTransform value = reference.UvTransform;
            return offset != value.Offset || scale != value.Scale || rotation != value.Rotation;
        }

        private static void WriteMaterial(JsonObject json, GltfMaterial material, bool writeAllTextures, SaveContext ctx)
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

            foreach (MaterialTextureSlot slot in MaterialTextureSlots)
            {
                GltfTextureRef reference = slot.Get(material);
                JsonObject owner = GetMaterialTextureOwner(json, slot, create: false);
                if (!writeAllTextures && !TextureRefChanged(owner, slot.Property, reference)) continue;

                bool hasReference = reference != null && reference.TextureIndex >= 0;
                if (!hasReference)
                {
                    if (owner != null) owner.Remove(slot.Property);
                    continue;
                }

                owner = GetMaterialTextureOwner(json, slot, create: true);
                WriteTextureRef(owner, slot.Property, reference);
            }

            WriteAdvancedMaterialExtensions(json, material, ctx);
        }

        private static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);

        private static JsonObject MaterialExtension(JsonObject json, string name) =>
            (json["extensions"] as JsonObject)?[name] as JsonObject;

        private static float ExtensionNumber(JsonObject extension, string property, float fallback)
        {
            if (extension != null && extension[property] is JsonValue value && value.TryGetValue(out float number))
                return number;
            return fallback;
        }

        private static Vector3 ExtensionColor(JsonObject extension, string property, Vector3 fallback, float max = 1f)
        {
            float[] values = ReadFloats(extension?[property]);
            if (values == null || values.Length < 3) return fallback;
            return new Vector3(
                Math.Clamp(values[0], 0f, max),
                Math.Clamp(values[1], 0f, max),
                Math.Clamp(values[2], 0f, max));
        }

        private static Vector4 ExtensionColor4(JsonObject extension, string property, Vector4 fallback, float max = 1f)
        {
            float[] values = ReadFloats(extension?[property]);
            if (values == null || values.Length < 3) return fallback;
            return new Vector4(
                Math.Clamp(values[0], 0f, max),
                Math.Clamp(values[1], 0f, max),
                Math.Clamp(values[2], 0f, max),
                values.Length >= 4 ? Math.Clamp(values[3], 0f, max) : fallback.W);
        }

        private static float EffectiveTransmission(JsonObject extension) =>
            extension == null ? 0f : Clamp01(ExtensionNumber(extension, "transmissionFactor", 1f));

        private static float EffectiveThickness(JsonObject extension) =>
            extension == null ? 0f : MathF.Max(ExtensionNumber(extension, "thicknessFactor", 0f), 0f);

        private static Vector3 EffectiveAttenuationColor(JsonObject extension) =>
            extension == null ? Vector3.One : ExtensionColor(extension, "attenuationColor", Vector3.One);

        private static float EffectiveAttenuationDistance(JsonObject extension)
        {
            if (extension == null) return 0f;
            float value = ExtensionNumber(extension, "attenuationDistance", 0f);
            return value > 0f && !float.IsInfinity(value) ? value : 0f;
        }

        private static Vector3 EffectiveVolumeScatter(JsonObject extension) =>
            extension == null ? Vector3.Zero : ExtensionColor(extension, "multiscatterColorFactor", Vector3.One);

        private static float EffectiveClearcoatFactor(JsonObject extension) =>
            extension == null ? 0f : Clamp01(ExtensionNumber(extension, "clearcoatFactor", 0f));

        private static float EffectiveClearcoatRoughness(JsonObject extension) =>
            extension == null ? 0f : Clamp01(ExtensionNumber(extension, "clearcoatRoughnessFactor", 0f));

        private static Vector3 EffectiveSheenColor(JsonObject extension) =>
            extension == null ? Vector3.Zero : ExtensionColor(extension, "sheenColorFactor", Vector3.Zero);

        private static float EffectiveSheenRoughness(JsonObject extension) =>
            extension == null ? 0f : Clamp01(ExtensionNumber(extension, "sheenRoughnessFactor", 0f));

        private static float EffectiveIridescenceFactor(JsonObject extension) =>
            extension == null ? 0f : Clamp01(ExtensionNumber(extension, "iridescenceFactor", 0f));

        private static float EffectiveIridescenceIor(JsonObject extension) =>
            extension == null ? 1.3f : MathF.Max(ExtensionNumber(extension, "iridescenceIor", 1.3f), 1f);

        private static float EffectiveIridescenceThicknessMin(JsonObject extension) =>
            extension == null ? 100f : MathF.Max(ExtensionNumber(extension, "iridescenceThicknessMinimum", 100f), 0f);

        private static float EffectiveIridescenceThicknessMax(JsonObject extension) =>
            extension == null ? 400f : MathF.Max(ExtensionNumber(extension, "iridescenceThicknessMaximum", 400f), 0f);

        private static float EffectiveAnisotropyStrength(JsonObject extension) =>
            extension == null ? 0f : Clamp01(ExtensionNumber(extension, "anisotropyStrength", 0f));

        private static float EffectiveAnisotropyRotation(JsonObject extension) =>
            extension == null ? 0f : ExtensionNumber(extension, "anisotropyRotation", 0f);

        private static float EffectiveIor(JsonObject extension) =>
            extension == null ? 1.5f : MathF.Max(ExtensionNumber(extension, "ior", 1.5f), 1f);

        private static float EffectiveDispersion(JsonObject extension) =>
            extension == null ? 0f : MathF.Max(ExtensionNumber(extension, "dispersion", 0f), 0f);

        private static float EffectiveSpecularWeight(JsonObject extension) =>
            extension == null ? 1f : Clamp01(ExtensionNumber(extension, "specularFactor", 1f));

        private static Vector3 EffectiveSpecularColor(JsonObject extension) =>
            extension == null ? Vector3.One : ExtensionColor(extension, "specularColorFactor", Vector3.One, 1000f);

        private static float EffectiveDiffuseTransmissionFactor(JsonObject extension) =>
            extension == null ? 0f : Clamp01(ExtensionNumber(extension, "diffuseTransmissionFactor", 0f));

        private static Vector3 EffectiveDiffuseTransmissionColor(JsonObject extension) =>
            extension == null ? Vector3.One : ExtensionColor(extension, "diffuseTransmissionColorFactor", Vector3.One);

        private static Vector4 EffectiveSpecGlossDiffuse(JsonObject extension) =>
            extension == null ? Vector4.One : ExtensionColor4(extension, "diffuseFactor", Vector4.One);

        private static Vector3 EffectiveSpecGlossSpecular(JsonObject extension) =>
            extension == null ? Vector3.One : ExtensionColor(extension, "specularFactor", Vector3.One);

        private static float EffectiveSpecGlossGlossiness(JsonObject extension) =>
            extension == null ? 1f : Clamp01(ExtensionNumber(extension, "glossinessFactor", 1f));

        private static bool AdvancedMaterialChanged(GltfMaterial material, JsonObject json)
        {
            JsonObject extension = MaterialExtension(json, "KHR_materials_transmission");
            if (EffectiveTransmission(extension) != material.TransmissionFactor) return true;

            extension = MaterialExtension(json, "KHR_materials_volume");
            if (EffectiveThickness(extension) != material.Thickness ||
                EffectiveAttenuationColor(extension) != material.AttenuationColor ||
                EffectiveAttenuationDistance(extension) != material.AttenuationDistance) return true;

            extension = MaterialExtension(json, "KHR_materials_volume_scatter");
            if (EffectiveVolumeScatter(extension) != material.MultiscatterColor) return true;

            extension = MaterialExtension(json, "KHR_materials_clearcoat");
            if (EffectiveClearcoatFactor(extension) != material.ClearcoatFactor ||
                EffectiveClearcoatRoughness(extension) != material.ClearcoatRoughnessFactor) return true;

            extension = MaterialExtension(json, "KHR_materials_sheen");
            if (EffectiveSheenColor(extension) != material.SheenColor ||
                EffectiveSheenRoughness(extension) != material.SheenRoughnessFactor) return true;

            extension = MaterialExtension(json, "KHR_materials_iridescence");
            if (EffectiveIridescenceFactor(extension) != material.IridescenceFactor ||
                EffectiveIridescenceIor(extension) != material.IridescenceIor ||
                EffectiveIridescenceThicknessMin(extension) != material.IridescenceThicknessMinimum ||
                EffectiveIridescenceThicknessMax(extension) != material.IridescenceThicknessMaximum) return true;

            extension = MaterialExtension(json, "KHR_materials_anisotropy");
            if (EffectiveAnisotropyStrength(extension) != material.AnisotropyStrength ||
                EffectiveAnisotropyRotation(extension) != material.AnisotropyRotation) return true;

            extension = MaterialExtension(json, "KHR_materials_ior");
            if (EffectiveIor(extension) != material.TransmissionIor) return true;

            extension = MaterialExtension(json, "KHR_materials_dispersion");
            if (EffectiveDispersion(extension) != material.Dispersion) return true;

            extension = MaterialExtension(json, "KHR_materials_specular");
            if (EffectiveSpecularWeight(extension) != material.SpecularWeight ||
                EffectiveSpecularColor(extension) != material.SpecularColorFactor) return true;

            extension = MaterialExtension(json, "KHR_materials_diffuse_transmission");
            if (EffectiveDiffuseTransmissionFactor(extension) != material.DiffuseTransmissionFactor ||
                EffectiveDiffuseTransmissionColor(extension) != material.DiffuseTransmissionColor) return true;

            extension = MaterialExtension(json, "KHR_materials_pbrSpecularGlossiness");
            bool hasSpecGloss = extension != null;
            if (hasSpecGloss != material.SpecGlossActive) return true;
            if (hasSpecGloss &&
                (EffectiveSpecGlossDiffuse(extension) != material.SpecGlossDiffuseFactor ||
                 EffectiveSpecGlossSpecular(extension) != material.SpecGlossSpecularFactor ||
                 EffectiveSpecGlossGlossiness(extension) != material.SpecGlossGlossiness)) return true;

            bool hasUnlit = MaterialExtension(json, "KHR_materials_unlit") != null;
            if (hasUnlit != material.IsUnlit) return true;
            return false;
        }

        private static void EnsureExtensionUsed(SaveContext ctx, string extensionName)
        {
            if (ctx?.Root == null) return;
            if (ctx.Root["extensionsUsed"] is not JsonArray used)
            {
                used = new JsonArray();
                ctx.Root["extensionsUsed"] = used;
            }
            for (int i = 0; i < used.Count; i++)
                if (ReadString(used[i]) == extensionName) return;
            used.Add(extensionName);
            ctx.JsonChanged = true;
        }

        private static JsonObject EnsureMaterialExtension(JsonObject json, string extensionName, SaveContext ctx)
        {
            if (json["extensions"] is not JsonObject extensions)
            {
                extensions = new JsonObject();
                json["extensions"] = extensions;
            }
            if (extensions[extensionName] is not JsonObject extension)
            {
                extension = new JsonObject();
                extensions[extensionName] = extension;
            }
            EnsureExtensionUsed(ctx, extensionName);
            return extension;
        }

        private static void WriteAdvancedMaterialExtensions(JsonObject json, GltfMaterial material, SaveContext ctx)
        {
            JsonObject extension = MaterialExtension(json, "KHR_materials_transmission");
            if (EffectiveTransmission(extension) != material.TransmissionFactor)
                EnsureMaterialExtension(json, "KHR_materials_transmission", ctx)["transmissionFactor"] = material.TransmissionFactor;

            extension = MaterialExtension(json, "KHR_materials_volume");
            bool thicknessChanged = EffectiveThickness(extension) != material.Thickness;
            bool attenuationColorChanged = EffectiveAttenuationColor(extension) != material.AttenuationColor;
            bool attenuationDistanceChanged = EffectiveAttenuationDistance(extension) != material.AttenuationDistance;
            if (thicknessChanged || attenuationColorChanged || attenuationDistanceChanged)
            {
                JsonObject target = EnsureMaterialExtension(json, "KHR_materials_volume", ctx);
                if (thicknessChanged) target["thicknessFactor"] = material.Thickness;
                if (attenuationColorChanged)
                    target["attenuationColor"] = FloatArray(new[]
                    { material.AttenuationColor.X, material.AttenuationColor.Y, material.AttenuationColor.Z });
                if (attenuationDistanceChanged) target["attenuationDistance"] = material.AttenuationDistance;
            }

            extension = MaterialExtension(json, "KHR_materials_volume_scatter");
            if (EffectiveVolumeScatter(extension) != material.MultiscatterColor)
                EnsureMaterialExtension(json, "KHR_materials_volume_scatter", ctx)["multiscatterColorFactor"] =
                    FloatArray(new[] { material.MultiscatterColor.X, material.MultiscatterColor.Y, material.MultiscatterColor.Z });

            extension = MaterialExtension(json, "KHR_materials_clearcoat");
            bool clearcoatChanged = EffectiveClearcoatFactor(extension) != material.ClearcoatFactor;
            bool clearcoatRoughnessChanged = EffectiveClearcoatRoughness(extension) != material.ClearcoatRoughnessFactor;
            if (clearcoatChanged || clearcoatRoughnessChanged)
            {
                JsonObject target = EnsureMaterialExtension(json, "KHR_materials_clearcoat", ctx);
                if (clearcoatChanged) target["clearcoatFactor"] = material.ClearcoatFactor;
                if (clearcoatRoughnessChanged) target["clearcoatRoughnessFactor"] = material.ClearcoatRoughnessFactor;
            }

            extension = MaterialExtension(json, "KHR_materials_sheen");
            bool sheenColorChanged = EffectiveSheenColor(extension) != material.SheenColor;
            bool sheenRoughnessChanged = EffectiveSheenRoughness(extension) != material.SheenRoughnessFactor;
            if (sheenColorChanged || sheenRoughnessChanged)
            {
                JsonObject target = EnsureMaterialExtension(json, "KHR_materials_sheen", ctx);
                if (sheenColorChanged)
                    target["sheenColorFactor"] = FloatArray(new[]
                    { material.SheenColor.X, material.SheenColor.Y, material.SheenColor.Z });
                if (sheenRoughnessChanged) target["sheenRoughnessFactor"] = material.SheenRoughnessFactor;
            }

            extension = MaterialExtension(json, "KHR_materials_iridescence");
            bool irFactorChanged = EffectiveIridescenceFactor(extension) != material.IridescenceFactor;
            bool irIorChanged = EffectiveIridescenceIor(extension) != material.IridescenceIor;
            bool irMinChanged = EffectiveIridescenceThicknessMin(extension) != material.IridescenceThicknessMinimum;
            bool irMaxChanged = EffectiveIridescenceThicknessMax(extension) != material.IridescenceThicknessMaximum;
            if (irFactorChanged || irIorChanged || irMinChanged || irMaxChanged)
            {
                JsonObject target = EnsureMaterialExtension(json, "KHR_materials_iridescence", ctx);
                if (irFactorChanged) target["iridescenceFactor"] = material.IridescenceFactor;
                if (irIorChanged) target["iridescenceIor"] = material.IridescenceIor;
                if (irMinChanged) target["iridescenceThicknessMinimum"] = material.IridescenceThicknessMinimum;
                if (irMaxChanged) target["iridescenceThicknessMaximum"] = material.IridescenceThicknessMaximum;
            }

            extension = MaterialExtension(json, "KHR_materials_anisotropy");
            bool anisotropyStrengthChanged = EffectiveAnisotropyStrength(extension) != material.AnisotropyStrength;
            bool anisotropyRotationChanged = EffectiveAnisotropyRotation(extension) != material.AnisotropyRotation;
            if (anisotropyStrengthChanged || anisotropyRotationChanged)
            {
                JsonObject target = EnsureMaterialExtension(json, "KHR_materials_anisotropy", ctx);
                if (anisotropyStrengthChanged) target["anisotropyStrength"] = material.AnisotropyStrength;
                if (anisotropyRotationChanged) target["anisotropyRotation"] = material.AnisotropyRotation;
            }

            extension = MaterialExtension(json, "KHR_materials_ior");
            if (EffectiveIor(extension) != material.TransmissionIor)
                EnsureMaterialExtension(json, "KHR_materials_ior", ctx)["ior"] = material.TransmissionIor;

            extension = MaterialExtension(json, "KHR_materials_dispersion");
            if (EffectiveDispersion(extension) != material.Dispersion)
                EnsureMaterialExtension(json, "KHR_materials_dispersion", ctx)["dispersion"] = material.Dispersion;

            extension = MaterialExtension(json, "KHR_materials_specular");
            bool specularWeightChanged = EffectiveSpecularWeight(extension) != material.SpecularWeight;
            bool specularColorChanged = EffectiveSpecularColor(extension) != material.SpecularColorFactor;
            if (specularWeightChanged || specularColorChanged)
            {
                JsonObject target = EnsureMaterialExtension(json, "KHR_materials_specular", ctx);
                if (specularWeightChanged) target["specularFactor"] = material.SpecularWeight;
                if (specularColorChanged)
                    target["specularColorFactor"] = FloatArray(new[]
                    { material.SpecularColorFactor.X, material.SpecularColorFactor.Y, material.SpecularColorFactor.Z });
            }

            extension = MaterialExtension(json, "KHR_materials_diffuse_transmission");
            bool diffuseFactorChanged = EffectiveDiffuseTransmissionFactor(extension) != material.DiffuseTransmissionFactor;
            bool diffuseColorChanged = EffectiveDiffuseTransmissionColor(extension) != material.DiffuseTransmissionColor;
            if (diffuseFactorChanged || diffuseColorChanged)
            {
                JsonObject target = EnsureMaterialExtension(json, "KHR_materials_diffuse_transmission", ctx);
                if (diffuseFactorChanged) target["diffuseTransmissionFactor"] = material.DiffuseTransmissionFactor;
                if (diffuseColorChanged)
                    target["diffuseTransmissionColorFactor"] = FloatArray(new[]
                    { material.DiffuseTransmissionColor.X, material.DiffuseTransmissionColor.Y, material.DiffuseTransmissionColor.Z });
            }

            extension = MaterialExtension(json, "KHR_materials_pbrSpecularGlossiness");
            bool hasSpecGloss = extension != null;
            if (hasSpecGloss || material.SpecGlossActive)
            {
                bool createSpecGloss = !hasSpecGloss;
                bool diffuseChanged = EffectiveSpecGlossDiffuse(extension) != material.SpecGlossDiffuseFactor;
                bool specularChanged = EffectiveSpecGlossSpecular(extension) != material.SpecGlossSpecularFactor;
                bool glossinessChanged = EffectiveSpecGlossGlossiness(extension) != material.SpecGlossGlossiness;
                if (createSpecGloss || diffuseChanged || specularChanged || glossinessChanged)
                {
                    JsonObject target = EnsureMaterialExtension(json, "KHR_materials_pbrSpecularGlossiness", ctx);
                    if (createSpecGloss || diffuseChanged)
                        target["diffuseFactor"] = FloatArray(new[]
                        {
                            material.SpecGlossDiffuseFactor.X, material.SpecGlossDiffuseFactor.Y,
                            material.SpecGlossDiffuseFactor.Z, material.SpecGlossDiffuseFactor.W
                        });
                    if (createSpecGloss || specularChanged)
                        target["specularFactor"] = FloatArray(new[]
                        {
                            material.SpecGlossSpecularFactor.X, material.SpecGlossSpecularFactor.Y,
                            material.SpecGlossSpecularFactor.Z
                        });
                    if (createSpecGloss || glossinessChanged)
                        target["glossinessFactor"] = material.SpecGlossGlossiness;
                }
            }

            bool hasUnlit = MaterialExtension(json, "KHR_materials_unlit") != null;
            if (hasUnlit != material.IsUnlit)
            {
                if (material.IsUnlit)
                {
                    EnsureMaterialExtension(json, "KHR_materials_unlit", ctx);
                }
                else if (json["extensions"] is JsonObject extensions)
                {
                    extensions.Remove("KHR_materials_unlit");
                    if (extensions.Count == 0) json.Remove("extensions");
                }
            }
        }

        private static void WriteTextureRef(JsonObject owner, string property, GltfTextureRef reference)
        {
            if (owner[property] is not JsonObject info)
            {
                info = new JsonObject();
                owner[property] = info;
            }
            info["index"] = reference.TextureIndex;
            if (reference.UvSet != 0) info["texCoord"] = reference.UvSet;
            else info.Remove("texCoord");

            JsonObject extensions = info["extensions"] as JsonObject;
            JsonObject transform = extensions?["KHR_texture_transform"] as JsonObject;
            GltfTextureUvTransform value = reference.UvTransform;
            if (value.IsIdentity)
            {
                if (transform != null)
                {
                    transform.Remove("offset");
                    transform.Remove("scale");
                    transform.Remove("rotation");
                    transform.Remove("texCoord");
                    if (transform.Count == 0) extensions.Remove("KHR_texture_transform");
                }
                if (extensions != null && extensions.Count == 0) info.Remove("extensions");
                return;
            }

            if (extensions == null)
            {
                extensions = new JsonObject();
                info["extensions"] = extensions;
            }
            if (transform == null)
            {
                transform = new JsonObject();
                extensions["KHR_texture_transform"] = transform;
            }
            transform.Remove("texCoord");
            if (value.Offset != Vector2.Zero)
                transform["offset"] = FloatArray(new[] { value.Offset.X, value.Offset.Y });
            else transform.Remove("offset");
            if (value.Scale != Vector2.One)
                transform["scale"] = FloatArray(new[] { value.Scale.X, value.Scale.Y });
            else transform.Remove("scale");
            if (value.Rotation != 0f) transform["rotation"] = value.Rotation;
            else transform.Remove("rotation");
        }

        // ---- images ------------------------------------------------------------------------

        private void SaveImages(SaveContext ctx)
        {
            JsonArray sourceImages = ctx.Root["images"] as JsonArray;
            if (Model.Images.Count == 0)
            {
                if (sourceImages != null && sourceImages.Count > 0)
                {
                    ctx.Root.Remove("images");
                    ctx.JsonChanged = true;
                }
                return;
            }

            var rebuilt = new JsonArray();
            bool changed = false;
            for (int i = 0; i < Model.Images.Count; i++)
            {
                GltfImage image = Model.Images[i];
                if (image == null) throw new InvalidOperationException($"Image {i} is null.");
                image.ImageIndex = i;

                JsonObject json = null;
                if (image.SourceImageIndex >= 0 && sourceImages != null &&
                    image.SourceImageIndex < sourceImages.Count &&
                    sourceImages[image.SourceImageIndex] is JsonObject sourceImage)
                    json = (JsonObject)sourceImage.DeepClone();
                bool added = json == null;
                if (added)
                {
                    json = new JsonObject();
                    if (!string.IsNullOrEmpty(image.Name)) json["name"] = image.Name;
                }

                if (_imageBytes.TryGetValue(i, out byte[] bytes))
                {
                    int view = ctx.AddBufferView(bytes, null);
                    json["mimeType"] = _imageMime[i];
                    json["bufferView"] = view;
                    json.Remove("uri");
                    changed = true;
                }
                else if (added)
                {
                    changed = true;
                }
                rebuilt.Add(json);
            }

            if (sourceImages == null || sourceImages.Count != rebuilt.Count)
                changed = true;
            else
            {
                for (int i = 0; i < Model.Images.Count; i++)
                    if (Model.Images[i].SourceImageIndex != i) { changed = true; break; }
            }

            if (changed)
            {
                ctx.Root["images"] = rebuilt;
                ctx.JsonChanged = true;
            }
        }

        // ---- skins -------------------------------------------------------------------------

        private void SaveSkins(SaveContext ctx)
        {
            JsonArray sourceSkins = ctx.Root["skins"] as JsonArray;
            if (Model.Skins.Count == 0)
            {
                if (sourceSkins != null && sourceSkins.Count > 0)
                {
                    ctx.Root.Remove("skins");
                    ctx.JsonChanged = true;
                }
                return;
            }

            Dictionary<int, int> nodeMap = BuildNodeMap();
            int[] MapJoints(int[] joints)
            {
                if (joints == null) return Array.Empty<int>();
                var mapped = new int[joints.Length];
                for (int k = 0; k < joints.Length; k++)
                    mapped[k] = nodeMap.TryGetValue(joints[k], out int current) ? current : joints[k];
                return mapped;
            }

            var rebuilt = new JsonArray();
            bool changed = false;
            for (int i = 0; i < Model.Skins.Count; i++)
            {
                GltfSkin skin = Model.Skins[i];
                if (skin == null) throw new InvalidOperationException($"Skin {i} is null.");
                int[] joints = skin.JointIndices != null ? skin.JointIndices.ToArray() : Array.Empty<int>();

                JsonObject json = null;
                if (skin.SourceSkinIndex >= 0 && sourceSkins != null &&
                    skin.SourceSkinIndex < sourceSkins.Count &&
                    sourceSkins[skin.SourceSkinIndex] is JsonObject sourceSkin)
                    json = (JsonObject)sourceSkin.DeepClone();
                bool added = json == null;
                if (added) json = new JsonObject();

                bool skinChanged = added;
                int[] sourceJoints = ReadIntArray(json["joints"]);
                bool sameJointNodes = sourceJoints != null && IntArrayEquals(MapJoints(sourceJoints), joints);
                if (added || !IntArrayEquals(sourceJoints, joints))
                {
                    json["joints"] = IntArray(joints);
                    skinChanged = true;
                }

                int? originalSkeleton = ReadInt(json["skeleton"]);
                if (skin.SkeletonRootIndex.HasValue)
                {
                    if (added || originalSkeleton != skin.SkeletonRootIndex.Value)
                    {
                        json["skeleton"] = skin.SkeletonRootIndex.Value;
                        skinChanged = true;
                    }
                }
                else if (json["skeleton"] != null)
                {
                    json.Remove("skeleton");
                    skinChanged = true;
                }

                string originalName = ReadString(json["name"]);
                if (originalName != null)
                {
                    if (skin.Name == null)
                    {
                        json.Remove("name");
                        skinChanged = true;
                    }
                    else if (skin.Name != originalName)
                    {
                        json["name"] = skin.Name;
                        skinChanged = true;
                    }
                }
                else if (added && !string.IsNullOrEmpty(skin.Name))
                {
                    json["name"] = skin.Name;
                    skinChanged = true;
                }

                bool bindMatricesChanged = added || skin.InverseBindMatricesDirty ||
                                           (sourceJoints != null && !sameJointNodes);
                if (bindMatricesChanged)
                {
                    if (skin.InverseBindMatrices != null && skin.InverseBindMatrices.Count > 0)
                    {
                        int accessor = ctx.AddAccessor(BindMatrixBytes(skin.InverseBindMatrices), "MAT4", 5126,
                            skin.InverseBindMatrices.Count, null);
                        json["inverseBindMatrices"] = accessor;
                    }
                    else
                    {
                        json.Remove("inverseBindMatrices");
                    }
                    skinChanged = true;
                }

                if (skinChanged)
                {
                    changed = true;
                    ctx.JsonChanged = true;
                }
                rebuilt.Add(json);
            }

            if (sourceSkins == null || sourceSkins.Count != rebuilt.Count)
                changed = true;
            else
            {
                for (int i = 0; i < Model.Skins.Count; i++)
                    if (Model.Skins[i].SourceSkinIndex != i) { changed = true; break; }
            }

            if (changed)
            {
                ctx.Root["skins"] = rebuilt;
                ctx.JsonChanged = true;
            }
        }

        private static byte[] BindMatrixBytes(IList<Matrix> matrices)
        {
            byte[] bytes = new byte[matrices.Count * 64];
            using (var stream = new MemoryStream(bytes))
            using (var writer = new BinaryWriter(stream))
            {
                foreach (Matrix m in matrices)
                {
                    writer.Write(m.M11); writer.Write(m.M12); writer.Write(m.M13); writer.Write(m.M14);
                    writer.Write(m.M21); writer.Write(m.M22); writer.Write(m.M23); writer.Write(m.M24);
                    writer.Write(m.M31); writer.Write(m.M32); writer.Write(m.M33); writer.Write(m.M34);
                    writer.Write(m.M41); writer.Write(m.M42); writer.Write(m.M43); writer.Write(m.M44);
                }
            }
            return bytes;
        }

        // ---- lights ------------------------------------------------------------------------

        // Rebuilds the KHR_lights_punctual table only when a light was added, removed or
        // edited. Untouched source entries keep their JSON and table slot. The node links
        // written by PatchNodeJson use the same slot map.
        private void SaveLights(SaveContext ctx)
        {
            JsonObject rootExtensions = ctx.Root["extensions"] as JsonObject;
            JsonObject rootPunctual = rootExtensions?["KHR_lights_punctual"] as JsonObject;
            JsonArray sourceLights = rootPunctual?["lights"] as JsonArray;

            int count = Model.Lights.Count;
            var slots = new int[count];
            for (int i = 0; i < count; i++) slots[i] = -1;

            var table = new JsonArray();
            bool needsRebuild = sourceLights == null && count > 0;
            var usersBySource = new Dictionary<int, List<int>>();
            for (int i = 0; i < count; i++)
            {
                GltfLight light = Model.Lights[i];
                if (light == null) throw new InvalidOperationException($"Light {i} is null.");
                int source = light.SourceLightIndex;
                if (sourceLights != null && source >= 0 && source < sourceLights.Count)
                {
                    if (!usersBySource.TryGetValue(source, out List<int> users))
                        usersBySource[source] = users = new List<int>();
                    users.Add(i);
                }
                else
                {
                    needsRebuild = true;
                }
            }

            if (sourceLights != null)
            {
                for (int s = 0; s < sourceLights.Count; s++)
                {
                    if (!usersBySource.TryGetValue(s, out List<int> users))
                    {
                        if (_loadedLightSources.Contains(s))
                        {
                            // The light that used this entry was removed.
                            needsRebuild = true;
                            continue;
                        }
                        // A source table entry that no node used stays in place with its slot.
                        table.Add(sourceLights[s]?.DeepClone());
                        continue;
                    }

                    int firstIndex = users[0];
                    GltfLight first = Model.Lights[firstIndex];
                    JsonObject slotJson = sourceLights[s] is JsonObject sourceJson
                        ? (JsonObject)sourceJson.DeepClone()
                        : new JsonObject();
                    bool slotChanged = sourceLights[s] is not JsonObject || LightChanged(first, slotJson, s);
                    if (slotChanged) WriteLight(slotJson, first);
                    int slot = table.Count;
                    if (slotChanged || slot != s) needsRebuild = true;
                    slots[firstIndex] = slot;

                    for (int u = 1; u < users.Count; u++)
                    {
                        int otherIndex = users[u];
                        if (SameLightValues(first, Model.Lights[otherIndex]))
                            slots[otherIndex] = slot;
                        else
                            needsRebuild = true; // edited copy gets its own entry below
                    }

                    // Keep an unnamed light's typed name stable when its table slot moves.
                    if (!slotChanged && ReadString(slotJson["name"]) == null &&
                        !string.IsNullOrEmpty(first.Name) && slot != s)
                    {
                        slotJson["name"] = first.Name;
                        needsRebuild = true;
                    }
                    table.Add(slotJson);
                }
            }

            for (int i = 0; i < count; i++)
            {
                if (slots[i] >= 0) continue;
                var json = new JsonObject();
                WriteLight(json, Model.Lights[i]);
                slots[i] = table.Count;
                table.Add(json);
            }

            // Each node names the table slot of the light it carries.
            ctx.NodeLightSlots = new Dictionary<int, int>();
            for (int i = 0; i < count; i++)
            {
                GltfLight light = Model.Lights[i];
                if (light.NodeIndex >= 0) ctx.NodeLightSlots[light.NodeIndex] = slots[i];
            }
            // Unmanaged node light links (for example in a file without a light table)
            // stay untouched until a light edit gives the document ownership.
            ctx.RemoveNodeLightLinks = _lightsChanged || needsRebuild;

            if (!needsRebuild) return;

            if (table.Count == 0)
            {
                if (rootPunctual != null && rootPunctual.Remove("lights"))
                {
                    if (rootPunctual.Count == 0) rootExtensions.Remove("KHR_lights_punctual");
                    if (rootExtensions.Count == 0) ctx.Root.Remove("extensions");
                    ctx.JsonChanged = true;
                }
                return;
            }

            if (ctx.Root["extensions"] is not JsonObject extensions)
            {
                extensions = new JsonObject();
                ctx.Root["extensions"] = extensions;
            }
            if (extensions["KHR_lights_punctual"] is not JsonObject punctual)
            {
                punctual = new JsonObject();
                extensions["KHR_lights_punctual"] = punctual;
            }
            punctual["lights"] = table;
            EnsureExtensionUsed(ctx, "KHR_lights_punctual");
            ctx.JsonChanged = true;
        }

        private static bool LightChanged(GltfLight light, JsonObject json, int sourceSlot)
        {
            string originalName = ReadString(json["name"]);
            if (originalName == null)
            {
                // The loader gives an unnamed light a typed name.
                if (light.Name != null && light.Name != $"Light_{sourceSlot}") return true;
            }
            else if (light.Name != originalName)
            {
                return true;
            }

            if (EffectiveLightType(json) != light.Type) return true;

            float[] color = ReadFloats(json["color"]) ?? new[] { 1f, 1f, 1f };
            if (color.Length < 3 || color[0] != light.Color.X || color[1] != light.Color.Y || color[2] != light.Color.Z)
                return true;

            if ((ReadFloat(json["intensity"]) ?? 1f) != light.Intensity) return true;
            if ((ReadFloat(json["range"]) ?? 0f) != light.Range) return true;

            float inner = 0f, outer = MathF.PI / 4f;
            if (json["spot"] is JsonObject spot)
            {
                inner = ReadFloat(spot["innerConeAngle"]) ?? 0f;
                outer = ReadFloat(spot["outerConeAngle"]) ?? MathF.PI / 4f;
            }
            if (light.InnerConeAngle != inner || light.OuterConeAngle != outer) return true;
            return false;
        }

        private static GltfLightType EffectiveLightType(JsonObject json)
        {
            string type = ReadString(json["type"]) ?? "point";
            if (string.Equals(type, "directional", StringComparison.OrdinalIgnoreCase)) return GltfLightType.Directional;
            if (string.Equals(type, "spot", StringComparison.OrdinalIgnoreCase)) return GltfLightType.Spot;
            return GltfLightType.Point;
        }

        private static void WriteLight(JsonObject json, GltfLight light)
        {
            if (light.Name == null) json.Remove("name");
            else json["name"] = light.Name;

            json["type"] = light.Type switch
            {
                GltfLightType.Directional => "directional",
                GltfLightType.Spot => "spot",
                _ => "point"
            };
            json["color"] = FloatArray(new[] { light.Color.X, light.Color.Y, light.Color.Z });
            json["intensity"] = light.Intensity;

            if (light.Type != GltfLightType.Directional && light.Range > 0f) json["range"] = light.Range;
            else json.Remove("range");

            if (light.Type == GltfLightType.Spot)
            {
                JsonObject spot = json["spot"] as JsonObject ?? new JsonObject();
                if (light.InnerConeAngle > 0f) spot["innerConeAngle"] = light.InnerConeAngle;
                else spot.Remove("innerConeAngle");
                if (light.OuterConeAngle != MathF.PI / 4f) spot["outerConeAngle"] = light.OuterConeAngle;
                else spot.Remove("outerConeAngle");
                if (spot.Count > 0) json["spot"] = spot;
                else json.Remove("spot");
            }
            else
            {
                json.Remove("spot");
            }
        }

        private static bool SameLightValues(GltfLight a, GltfLight b) =>
            a.Name == b.Name && a.Type == b.Type && a.Color == b.Color &&
            a.Intensity == b.Intensity && a.Range == b.Range &&
            a.InnerConeAngle == b.InnerConeAngle && a.OuterConeAngle == b.OuterConeAngle;

        // ---- buffers and GLB container -----------------------------------------------------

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
