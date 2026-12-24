using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Matrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Core
{
    // Parses a .glb or .gltf file into a GltfModel. CPU data only; no graphics device.
    public sealed partial class GltfLoader
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public GltfModel Load(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) throw new ArgumentNullException(nameof(filePath));

            string fullPath = Path.GetFullPath(filePath);
            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            string basePath = Path.GetDirectoryName(fullPath) ?? string.Empty;
            byte[] fileData = File.ReadAllBytes(fullPath);

            JsonGLTFRoot root;
            byte[][] buffers;

            if (extension == ".glb")
                (root, buffers) = ParseGlb(fileData, basePath);
            else if (extension == ".gltf")
                (root, buffers) = ParseGltf(fileData, basePath);
            else
                throw new NotSupportedException($"Unsupported file format: {extension}");

            if (root == null) throw new InvalidDataException("glTF JSON could not be read");

            return BuildModel(root, buffers, Path.GetFileNameWithoutExtension(fullPath), fullPath, basePath);
        }

        // Reads a GLB from memory. External URIs, if any, resolve against basePath.
        public GltfModel LoadGlb(byte[] fileData, string name = null, string basePath = null)
        {
            if (fileData == null) throw new ArgumentNullException(nameof(fileData));

            var (root, buffers) = ParseGlb(fileData, basePath ?? string.Empty);
            if (root == null) throw new InvalidDataException("glTF JSON could not be read");

            return BuildModel(root, buffers, name ?? "Model", null, basePath ?? string.Empty);
        }

        private static JsonGLTFRoot DeserializeRoot(string json)
        {
            return JsonSerializer.Deserialize<JsonGLTFRoot>(json, JsonOptions);
        }

        private static (JsonGLTFRoot Root, byte[][] Buffers) ParseGlb(byte[] fileData, string basePath)
        {
            if (fileData.Length < 12)
                throw new InvalidDataException("File too small to be a valid GLB");

            string magic = Encoding.UTF8.GetString(fileData, 0, 4);
            if (magic != "glTF")
                throw new InvalidDataException("Invalid GLB file: missing glTF magic");

            uint version = BitConverter.ToUInt32(fileData, 4);
            uint length = BitConverter.ToUInt32(fileData, 8);
            Log.Line($"GLB Version: {version}, Total Length: {length}");

            int offset = 12;
            string jsonString = null;
            byte[] binaryChunk = null;

            while (offset + 8 <= fileData.Length)
            {
                uint chunkLength = BitConverter.ToUInt32(fileData, offset);
                uint chunkType = BitConverter.ToUInt32(fileData, offset + 4);
                long dataStart = (long)offset + 8;

                // Bound the chunk before reading it so a short or corrupt file cannot overrun.
                if (dataStart + chunkLength > fileData.Length)
                {
                    Log.Line($"GLB chunk at {offset} claims {chunkLength} bytes past the end of the file; ignored");
                    break;
                }

                if (chunkType == 0x4E4F534A)
                {
                    jsonString = Encoding.UTF8.GetString(fileData, (int)dataStart, (int)chunkLength);
                }
                else if (chunkType == 0x004E4942)
                {
                    binaryChunk = new byte[chunkLength];
                    Array.Copy(fileData, dataStart, binaryChunk, 0, chunkLength);
                }

                long next = dataStart + chunkLength;
                if ((next & 3) != 0) next = (next + 3) & ~3L;
                offset = next > int.MaxValue ? fileData.Length : (int)next;
            }

            if (string.IsNullOrEmpty(jsonString))
                throw new InvalidDataException("No JSON chunk found in GLB file");

            JsonGLTFRoot root = DeserializeRoot(jsonString);
            if (root == null) return (null, null);

            int bufferCount = root.Buffers?.Count ?? 0;
            if (bufferCount == 0 && binaryChunk != null) bufferCount = 1;

            var buffers = new byte[bufferCount][];
            for (int i = 0; i < bufferCount; i++)
            {
                JsonGLTFBuffer buffer = root.Buffers != null && i < root.Buffers.Count ? root.Buffers[i] : null;

                if (buffer != null && !string.IsNullOrEmpty(buffer.Uri))
                {
                    buffers[i] = LoadBufferUri(buffer.Uri, basePath, $"buffer {i}");
                }
                else if (i == 0 && binaryChunk != null)
                {
                    buffers[i] = binaryChunk;
                }
            }

            return (root, buffers);
        }

        private static (JsonGLTFRoot Root, byte[][] Buffers) ParseGltf(byte[] fileData, string basePath)
        {
            string jsonString = Encoding.UTF8.GetString(fileData);
            JsonGLTFRoot root = DeserializeRoot(jsonString);
            if (root == null) return (null, null);

            int bufferCount = root.Buffers?.Count ?? 0;
            var buffers = new byte[bufferCount][];

            for (int i = 0; i < bufferCount; i++)
            {
                JsonGLTFBuffer buffer = root.Buffers[i];
                if (buffer == null || string.IsNullOrEmpty(buffer.Uri))
                {
                    Log.Line($"WARNING: buffer {i} has no URI and no embedded chunk");
                    continue;
                }

                buffers[i] = LoadBufferUri(buffer.Uri, basePath, $"buffer {i}");
            }

            return (root, buffers);
        }

        internal static byte[] LoadBufferUri(string uri, string basePath, string label)
        {
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                byte[] decoded = DecodeDataUri(uri);
                if (decoded == null) Log.Line($"Failed to decode embedded {label}");
                return decoded;
            }

            string path = ResolveRelativePath(basePath, uri);
            if (!File.Exists(path))
            {
                Log.Line($"Buffer file not found: {path}");
                return null;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                Log.Line($"Loaded external buffer: {uri}, size: {bytes.Length} bytes");
                return bytes;
            }
            catch (Exception ex)
            {
                Log.Line($"Failed to load buffer {uri}: {ex.Message}");
                return null;
            }
        }

        private static byte[] DecodeDataUri(string uri)
        {
            int comma = uri.IndexOf(',');
            if (comma < 0) return null;

            string header = uri.Substring(0, comma);
            string payload = uri.Substring(comma + 1);

            try
            {
                if (header.IndexOf(";base64", StringComparison.OrdinalIgnoreCase) >= 0)
                    return Convert.FromBase64String(payload);

                return Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
            }
            catch (Exception ex)
            {
                Log.Line($"Failed to decode data URI: {ex.Message}");
                return null;
            }
        }

        private static string ResolveRelativePath(string basePath, string uri)
        {
            if (uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                try { return new Uri(uri).LocalPath; }
                catch { /* fall through to the relative path */ }
            }

            return Path.Combine(basePath ?? string.Empty, Uri.UnescapeDataString(uri));
        }

        private static string MimeFor(JsonGLTFImage image, string uri)
        {
            if (!string.IsNullOrEmpty(image?.MimeType)) return image.MimeType;

            if (!string.IsNullOrEmpty(uri) && uri.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                int end = uri.IndexOf(';');
                if (end > 11) return uri.Substring(5, end - 5);
            }

            switch (Path.GetExtension(uri ?? string.Empty).ToLowerInvariant())
            {
                case ".jpg":
                case ".jpeg":
                    return "image/jpeg";
                case ".webp":
                    return "image/webp";
                default:
                    return "image/png";
            }
        }

        private GltfModel BuildModel(JsonGLTFRoot root, byte[][] buffers, string name, string filePath, string basePath)
        {
            var model = new GltfModel
            {
                Name = name,
                FilePath = filePath,
                Root = root,
                Buffers = buffers,
                ExtensionsUsed = root.ExtensionsUsed ?? new List<string>(),
                ExtensionsRequired = root.ExtensionsRequired ?? new List<string>(),
                SourceCameraCount = root.Cameras?.Count ?? 0,
                DefaultSceneIndex = root.Scene
            };

            CreateImages(root, model, buffers, basePath);
            CreateTexturesAndSamplers(root, model);
            CreateMaterials(root, model);
            CreateNodes(root, model);
            CreateSkins(root, model, buffers);
            CreateMeshes(root, model, buffers);
            CreateAnimations(root, model, buffers);
            SelectScene(root, model);
            model.UpdateWorldTransforms();
            CreateLights(root, model);
            CreateVariants(root, model);

            Log.Line(model.DescribeCounts(name));
            return model;
        }

        private static void SelectScene(JsonGLTFRoot root, GltfModel model)
        {
            if (root.Scenes != null && root.Scene.HasValue &&
                root.Scene.Value >= 0 && root.Scene.Value < root.Scenes.Count)
            {
                var scene = root.Scenes[root.Scene.Value];
                if (scene?.Nodes != null)
                    model.SetRootNodes(scene.Nodes);
            }
        }

        private static void CreateTexturesAndSamplers(JsonGLTFRoot root, GltfModel model)
        {
            if (root.Samplers != null)
            {
                foreach (JsonGLTFSampler sampler in root.Samplers)
                {
                    model.Samplers.Add(new GltfSampler
                    {
                        MagFilter = sampler?.MagFilter,
                        MinFilter = sampler?.MinFilter,
                        WrapS = sampler?.WrapS ?? 10497,
                        WrapT = sampler?.WrapT ?? 10497
                    });
                }
            }

            if (root.Textures != null)
            {
                for (int i = 0; i < root.Textures.Count; i++)
                {
                    JsonGLTFTexture texture = root.Textures[i];
                    model.Textures.Add(new GltfTexture
                    {
                        Index = i,
                        SourceTextureIndex = i,
                        Name = texture?.Name,
                        Source = texture?.Source,
                        Sampler = texture?.Sampler
                    });
                }
            }
        }

        private static void CreateImages(JsonGLTFRoot root, GltfModel model, byte[][] buffers, string basePath)
        {
            if (root.Images == null) return;

            for (int i = 0; i < root.Images.Count; i++)
            {
                JsonGLTFImage image = root.Images[i];
                byte[] bytes = null;
                string uri = image?.Uri;

                if (image == null) continue;

                if (!string.IsNullOrEmpty(uri))
                {
                    if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        bytes = DecodeDataUri(uri);
                        if (bytes != null) Log.Line($"Loaded embedded base64 image [{i}]");
                    }
                    else
                    {
                        string imagePath = ResolveRelativePath(basePath, uri);
                        if (File.Exists(imagePath))
                        {
                            try
                            {
                                bytes = File.ReadAllBytes(imagePath);
                                Log.Line($"Loaded image [{i}]: {uri}");
                            }
                            catch (Exception ex)
                            {
                                Log.Line($"Failed to load image {uri}: {ex.Message}");
                            }
                        }
                        else
                        {
                            Log.Line($"Image file not found: {imagePath}");
                        }
                    }
                }
                else if (image.BufferView.HasValue)
                {
                    int bvIndex = image.BufferView.Value;
                    if (root.BufferViews != null && bvIndex >= 0 && bvIndex < root.BufferViews.Count)
                    {
                        JsonGLTFBufferView view = root.BufferViews[bvIndex];
                        if (view != null && view.Buffer >= 0 && view.Buffer < buffers.Length && buffers[view.Buffer] != null)
                        {
                            byte[] bufferData = buffers[view.Buffer];
                            int start = view.ByteOffset ?? 0;
                            int len = view.ByteLength;

                            if (start >= 0 && len >= 0 && (long)start + len <= bufferData.Length)
                            {
                                bytes = new byte[len];
                                Array.Copy(bufferData, start, bytes, 0, len);
                                Log.Line($"Loaded embedded image [{i}] from bufferView {bvIndex}, size={len}");
                            }
                            else
                            {
                                Log.Line($"Embedded image [{i}] reads past its buffer");
                            }
                        }
                    }
                }

                model.Images.Add(new GltfImage
                {
                    ImageIndex = i,
                    Name = image.Name ?? $"Image_{i}",
                    MimeType = MimeFor(image, uri),
                    Bytes = bytes
                });
            }
        }

        private static void CreateVariants(JsonGLTFRoot root, GltfModel model)
        {
            var variants = root.Extensions?.KhrMaterialsVariants?.Variants;
            if (variants == null) return;

            foreach (var variant in variants)
                model.VariantNames.Add(variant?.Name ?? string.Empty);
        }

        // ---- MATERIALS -------------------------------------------------------------------------

        private static void CreateMaterials(JsonGLTFRoot root, GltfModel model)
        {
            if (root.Materials == null) return;

            for (int i = 0; i < root.Materials.Count; i++)
            {
                JsonGLTFMaterial json = root.Materials[i];
                if (json == null) continue;
                model.Materials.Add(CreateMaterial(root, json, i));
            }
        }

        private static GltfMaterial CreateMaterial(JsonGLTFRoot root, JsonGLTFMaterial json, int index)
        {
            var mat = new GltfMaterial
            {
                MaterialIndex = index,
                SourceMaterialIndex = index,
                Name = json.Name,
                AlphaMode = json.AlphaMode ?? "OPAQUE",
                AlphaCutoff = json.AlphaCutoff,
                IsDoubleSided = json.DoubleSided
            };

            var pbr = json.PbrMetallicRoughness;
            if (pbr != null)
            {
                if (pbr.BaseColorFactor != null && pbr.BaseColorFactor.Length >= 4)
                {
                    mat.BaseColorFactor = new Vector4(
                        pbr.BaseColorFactor[0], pbr.BaseColorFactor[1],
                        pbr.BaseColorFactor[2], pbr.BaseColorFactor[3]);
                }

                mat.MetallicFactor = pbr.MetallicFactor;
                mat.RoughnessFactor = pbr.RoughnessFactor;
                mat.HasPbrFactorOverride = mat.MetallicFactor != 1f || mat.RoughnessFactor != 1f;
            }

            if (json.EmissiveFactor != null && json.EmissiveFactor.Length >= 3)
            {
                float r = json.EmissiveFactor[0];
                float g = json.EmissiveFactor[1];
                float b = json.EmissiveFactor[2];
                mat.EmissiveFactor = (r + g + b) / 3f;
                mat.EmissiveColor = new Vector3(r, g, b) * ReadEmissiveStrength(json);
            }

            // Core maps.
            mat.BaseColorTexture = MakeTextureRef(pbr?.BaseColorTexture);
            mat.NormalTexture = MakeTextureRef(json.NormalTexture);
            mat.MetallicRoughnessTexture = MakeTextureRef(pbr?.MetallicRoughnessTexture);
            mat.EmissiveTexture = MakeTextureRef(json.EmissiveTexture);
            mat.OcclusionTexture = MakeTextureRef(json.OcclusionTexture);

            // KHR_materials_pbrSpecularGlossiness (archived).
            ReadSpecGloss(json, out Vector4 sgDiffuse, out Vector3 sgSpecular, out float sgGloss,
                out JsonGLTFMaterialTextureInfo sgDiffuseInfo, out JsonGLTFMaterialTextureInfo sgInfo);
            mat.SpecGlossActive = json.Extensions?.KhrMaterialsPbrSpecularGlossiness != null;
            mat.SpecGlossDiffuseFactor = sgDiffuse;
            mat.SpecGlossSpecularFactor = sgSpecular;
            mat.SpecGlossGlossiness = sgGloss;
            mat.SpecGlossDiffuseTexture = MakeTextureRef(sgDiffuseInfo);
            mat.SpecGlossTexture = MakeTextureRef(sgInfo);

            // KHR_materials_specular maps.
            JsonElement? specularExt = json.Extensions?.KhrMaterialsSpecular;
            JsonGLTFMaterialTextureInfo specularColorInfo = ReadExtensionTextureInfo(specularExt, "specularColorTexture");
            JsonGLTFMaterialTextureInfo specularWeightInfo = ReadExtensionTextureInfo(specularExt, "specularTexture");
            mat.SpecularColorTexture = MakeTextureRef(specularColorInfo);
            mat.SpecularWeightTexture = MakeTextureRef(specularWeightInfo);

            // KHR_materials_iridescence.
            ReadIridescence(json, out float irFactor, out float irIor, out float irMin, out float irMax);
            mat.IridescenceFactor = irFactor;
            mat.IridescenceIor = irIor;
            mat.IridescenceThicknessMinimum = irMin;
            mat.IridescenceThicknessMaximum = irMax;
            JsonElement? irExt = json.Extensions?.KhrMaterialsIridescence;
            mat.IridescenceTexture = MakeTextureRef(ReadExtensionTextureInfo(irExt, "iridescenceTexture"));
            mat.IridescenceThicknessTexture = MakeTextureRef(ReadExtensionTextureInfo(irExt, "iridescenceThicknessTexture"));

            // KHR_materials_sheen.
            ReadSheen(json, out Vector3 sheenColor, out float sheenRoughness);
            mat.SheenColor = sheenColor;
            mat.SheenRoughnessFactor = sheenRoughness;
            JsonElement? sheenExt = json.Extensions?.KhrMaterialsSheen;
            mat.SheenColorTexture = MakeTextureRef(ReadExtensionTextureInfo(sheenExt, "sheenColorTexture"));
            mat.SheenRoughnessTexture = MakeTextureRef(ReadExtensionTextureInfo(sheenExt, "sheenRoughnessTexture"));

            // KHR_materials_clearcoat.
            ReadClearcoat(json, out float ccFactor, out float ccRoughness);
            mat.ClearcoatFactor = ccFactor;
            mat.ClearcoatRoughnessFactor = ccRoughness;
            JsonElement? ccExt = json.Extensions?.KhrMaterialsClearcoat;
            mat.ClearcoatTexture = MakeTextureRef(ReadExtensionTextureInfo(ccExt, "clearcoatTexture"));
            mat.ClearcoatRoughnessTexture = MakeTextureRef(ReadExtensionTextureInfo(ccExt, "clearcoatRoughnessTexture"));
            mat.ClearcoatNormalTexture = MakeTextureRef(ReadExtensionTextureInfo(ccExt, "clearcoatNormalTexture"));

            // KHR_materials_transmission, volume, dispersion.
            mat.TransmissionFactor = ReadTransmissionFactor(json);
            mat.TransmissionIor = ReadIor(json);
            mat.Dispersion = ReadDispersion(json);
            ReadVolume(json, out float thickness, out Vector3 attenuationColor, out float attenuationDistance,
                out JsonGLTFMaterialTextureInfo thicknessInfo);
            mat.Thickness = thickness;
            mat.AttenuationColor = attenuationColor;
            mat.AttenuationDistance = attenuationDistance;
            mat.MultiscatterColor = ReadVolumeScatter(json);
            mat.ThicknessTexture = MakeTextureRef(thicknessInfo);
            mat.TransmissionTexture = MakeTextureRef(
                ReadExtensionTextureInfo(json.Extensions?.KhrMaterialsTransmission, "transmissionTexture"));

            // KHR_materials_diffuse_transmission.
            ReadDiffuseTransmission(json, out float dtFactor, out Vector3 dtColor,
                out JsonGLTFMaterialTextureInfo dtFactorInfo, out JsonGLTFMaterialTextureInfo dtColorInfo);
            mat.DiffuseTransmissionFactor = dtFactor;
            mat.DiffuseTransmissionColor = dtColor;
            mat.DiffuseTransmissionFactorTexture = MakeTextureRef(dtFactorInfo);
            mat.DiffuseTransmissionColorTexture = MakeTextureRef(dtColorInfo);

            // KHR_materials_anisotropy.
            ReadAnisotropy(json, out float anStrength, out float anRotation, out JsonGLTFMaterialTextureInfo anInfo);
            mat.AnisotropyStrength = anStrength;
            mat.AnisotropyRotation = anRotation;
            mat.AnisotropyTexture = MakeTextureRef(anInfo);

            // KHR_materials_ior + KHR_materials_specular.
            mat.DielectricSpecular = ComputeDielectricF0(json);
            ReadSpecular(json, out Vector3 specularColor, out float specularStrength);
            mat.SpecularColorFactor = specularColor;
            mat.SpecularWeight = specularStrength;
            mat.HasSpecularDescriptor =
                json.Extensions?.KhrMaterialsIor != null || json.Extensions?.KhrMaterialsSpecular != null;

            mat.IsUnlit = json.Extensions?.KhrMaterialsUnlit != null;

            var sampler = ResolveSamplerMode(root, json);
            mat.WrapS = sampler.S;
            mat.WrapT = sampler.T;
            mat.MagFilter = sampler.Mag;
            mat.MinFilter = sampler.Min;

            return mat;
        }

        private static GltfTextureRef MakeTextureRef(JsonGLTFMaterialTextureInfo info)
        {
            if (info == null) return null;

            return new GltfTextureRef
            {
                TextureIndex = info.Index,
                UvSet = ResolveUvSet(info),
                UvTransform = ResolveUvTransform(info)
            };
        }

        private static int ResolveUvSet(JsonGLTFMaterialTextureInfo info)
        {
            int set = info?.Extensions?.KhrTextureTransform?.TexCoord ?? info?.TexCoord ?? 0;
            return Math.Min(1, set);
        }

        private static GltfTextureUvTransform ResolveUvTransform(JsonGLTFMaterialTextureInfo info)
        {
            var transform = GltfTextureUvTransform.Identity;
            var extension = info?.Extensions?.KhrTextureTransform;
            if (extension == null) return transform;

            if (extension.Offset != null && extension.Offset.Length >= 2)
                transform.Offset = new Vector2(extension.Offset[0], extension.Offset[1]);
            if (extension.Scale != null && extension.Scale.Length >= 2)
                transform.Scale = new Vector2(extension.Scale[0], extension.Scale[1]);
            transform.Rotation = extension.Rotation;
            return transform;
        }

        private static (int S, int T, int Mag, int Min) ResolveSamplerMode(JsonGLTFRoot gltfRoot, JsonGLTFMaterial material)
        {
            int? textureIndex = material?.PbrMetallicRoughness?.BaseColorTexture?.Index;
            if (textureIndex == null && material?.NormalTexture != null)
                textureIndex = material.NormalTexture.Index;
            if (textureIndex == null && material?.PbrMetallicRoughness?.MetallicRoughnessTexture != null)
                textureIndex = material.PbrMetallicRoughness.MetallicRoughnessTexture.Index;
            if (textureIndex == null && material?.EmissiveTexture != null)
                textureIndex = material.EmissiveTexture.Index;

            if (textureIndex == null || gltfRoot.Textures == null ||
                textureIndex.Value < 0 || textureIndex.Value >= gltfRoot.Textures.Count)
                return (10497, 10497, 0, 0);

            var texture = gltfRoot.Textures[textureIndex.Value];
            if (!texture.Sampler.HasValue || gltfRoot.Samplers == null ||
                texture.Sampler.Value < 0 || texture.Sampler.Value >= gltfRoot.Samplers.Count)
                return (10497, 10497, 0, 0);

            var sampler = gltfRoot.Samplers[texture.Sampler.Value];
            return (sampler?.WrapS ?? 10497, sampler?.WrapT ?? 10497, sampler?.MagFilter ?? 0, sampler?.MinFilter ?? 0);
        }

        private static JsonGLTFMaterialTextureInfo ReadExtensionTextureInfo(JsonElement? extension, string property)
        {
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return null;

            if (!extension.Value.TryGetProperty(property, out var info) || info.ValueKind != JsonValueKind.Object)
                return null;

            if (!info.TryGetProperty("index", out var index) || index.ValueKind != JsonValueKind.Number)
                return null;

            var textureInfo = new JsonGLTFMaterialTextureInfo { Index = index.GetInt32() };
            if (info.TryGetProperty("texCoord", out var texCoord) && texCoord.ValueKind == JsonValueKind.Number)
                textureInfo.TexCoord = texCoord.GetInt32();
            if (info.TryGetProperty("extensions", out var extensions) && extensions.ValueKind == JsonValueKind.Object)
            {
                textureInfo.Extensions =
                    JsonSerializer.Deserialize<JsonGLTFTextureInfoExtensions>(extensions.GetRawText());
            }

            return textureInfo;
        }

        private static void ReadDiffuseTransmission(JsonGLTFMaterial material,
            out float factor, out Vector3 color,
            out JsonGLTFMaterialTextureInfo factorInfo, out JsonGLTFMaterialTextureInfo colorInfo)
        {
            factor = 0f;
            color = Vector3.One;
            factorInfo = null;
            colorInfo = null;

            JsonElement? extension = material?.Extensions?.KhrMaterialsDiffuseTransmission;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return;

            if (extension.Value.TryGetProperty("diffuseTransmissionFactor", out var factorElement) &&
                factorElement.ValueKind == JsonValueKind.Number)
            {
                factor = Math.Clamp(factorElement.GetSingle(), 0f, 1f);
            }

            if (extension.Value.TryGetProperty("diffuseTransmissionColorFactor", out var colorElement) &&
                colorElement.ValueKind == JsonValueKind.Array && colorElement.GetArrayLength() >= 3)
            {
                color = new Vector3(
                    Math.Clamp(colorElement[0].GetSingle(), 0f, 1f),
                    Math.Clamp(colorElement[1].GetSingle(), 0f, 1f),
                    Math.Clamp(colorElement[2].GetSingle(), 0f, 1f));
            }

            factorInfo = ReadExtensionTextureInfo(extension, "diffuseTransmissionTexture");
            colorInfo = ReadExtensionTextureInfo(extension, "diffuseTransmissionColorTexture");
        }

        private static Vector3 ReadVolumeScatter(JsonGLTFMaterial material)
        {
            JsonElement? extension = material?.Extensions?.KhrMaterialsVolumeScatter;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return Vector3.Zero;

            Vector3 color = Vector3.One;
            if (extension.Value.TryGetProperty("multiscatterColorFactor", out var factor) &&
                factor.ValueKind == JsonValueKind.Array && factor.GetArrayLength() >= 3)
            {
                color = new Vector3(
                    Math.Clamp(factor[0].GetSingle(), 0f, 1f),
                    Math.Clamp(factor[1].GetSingle(), 0f, 1f),
                    Math.Clamp(factor[2].GetSingle(), 0f, 1f));
            }

            return color;
        }

        private static void ReadVolume(JsonGLTFMaterial material, out float thickness,
            out Vector3 attenuationColor, out float attenuationDistance,
            out JsonGLTFMaterialTextureInfo thicknessInfo)
        {
            thickness = 0f;
            attenuationColor = Vector3.One;
            attenuationDistance = 0f;
            thicknessInfo = null;

            JsonElement? extension = material?.Extensions?.KhrMaterialsVolume;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return;

            if (extension.Value.TryGetProperty("thicknessFactor", out var thicknessElement) &&
                thicknessElement.ValueKind == JsonValueKind.Number)
            {
                thickness = MathF.Max(thicknessElement.GetSingle(), 0f);
            }

            if (extension.Value.TryGetProperty("attenuationColor", out var color) &&
                color.ValueKind == JsonValueKind.Array && color.GetArrayLength() >= 3)
            {
                attenuationColor = new Vector3(
                    Math.Clamp(color[0].GetSingle(), 0f, 1f),
                    Math.Clamp(color[1].GetSingle(), 0f, 1f),
                    Math.Clamp(color[2].GetSingle(), 0f, 1f));
            }

            if (extension.Value.TryGetProperty("attenuationDistance", out var distance) &&
                distance.ValueKind == JsonValueKind.Number)
            {
                float value = distance.GetSingle();
                attenuationDistance = value > 0f && !float.IsInfinity(value) ? value : 0f;
            }

            thicknessInfo = ReadExtensionTextureInfo(extension, "thicknessTexture");
        }

        private static float ReadTransmissionFactor(JsonGLTFMaterial material)
        {
            JsonElement? extension = material?.Extensions?.KhrMaterialsTransmission;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return 0f;

            if (extension.Value.TryGetProperty("transmissionFactor", out var factor) &&
                factor.ValueKind == JsonValueKind.Number)
            {
                return Math.Clamp(factor.GetSingle(), 0f, 1f);
            }

            // The extension's own default for the factor is 1.0.
            return 1f;
        }

        private static float ReadIor(JsonGLTFMaterial material)
        {
            JsonElement? extension = material?.Extensions?.KhrMaterialsIor;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return 1.5f;

            if (extension.Value.TryGetProperty("ior", out var ior) && ior.ValueKind == JsonValueKind.Number)
                return MathF.Max(ior.GetSingle(), 1.0f);

            return 1.5f;
        }

        private static void ReadAnisotropy(JsonGLTFMaterial material, out float strength,
            out float rotation, out JsonGLTFMaterialTextureInfo textureInfo)
        {
            strength = 0f;
            rotation = 0f;
            textureInfo = null;

            JsonElement? extension = material?.Extensions?.KhrMaterialsAnisotropy;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return;

            if (extension.Value.TryGetProperty("anisotropyStrength", out var strengthValue) &&
                strengthValue.ValueKind == JsonValueKind.Number)
            {
                strength = Math.Clamp(strengthValue.GetSingle(), 0f, 1f);
            }

            if (extension.Value.TryGetProperty("anisotropyRotation", out var rotationValue) &&
                rotationValue.ValueKind == JsonValueKind.Number)
            {
                rotation = rotationValue.GetSingle();
            }

            textureInfo = ReadExtensionTextureInfo(extension, "anisotropyTexture");
        }

        private static float ReadDispersion(JsonGLTFMaterial material)
        {
            JsonElement? extension = material?.Extensions?.KhrMaterialsDispersion;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return 0f;

            if (extension.Value.TryGetProperty("dispersion", out var dispersion) &&
                dispersion.ValueKind == JsonValueKind.Number)
            {
                return MathF.Max(dispersion.GetSingle(), 0f);
            }

            return 0f;
        }

        private static void ReadSpecGloss(JsonGLTFMaterial material,
            out Vector4 diffuseFactor, out Vector3 specularFactor, out float glossinessFactor,
            out JsonGLTFMaterialTextureInfo diffuseInfo, out JsonGLTFMaterialTextureInfo specGlossInfo)
        {
            diffuseFactor = Vector4.One;
            specularFactor = Vector3.One;
            glossinessFactor = 1f;
            diffuseInfo = null;
            specGlossInfo = null;

            JsonElement? extension = material?.Extensions?.KhrMaterialsPbrSpecularGlossiness;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return;

            if (extension.Value.TryGetProperty("diffuseFactor", out var diffuse) &&
                diffuse.ValueKind == JsonValueKind.Array && diffuse.GetArrayLength() >= 3)
            {
                diffuseFactor = new Vector4(
                    Math.Clamp(diffuse[0].GetSingle(), 0f, 1f),
                    Math.Clamp(diffuse[1].GetSingle(), 0f, 1f),
                    Math.Clamp(diffuse[2].GetSingle(), 0f, 1f),
                    diffuse.GetArrayLength() >= 4
                        ? Math.Clamp(diffuse[3].GetSingle(), 0f, 1f)
                        : 1f);
            }

            if (extension.Value.TryGetProperty("specularFactor", out var specular) &&
                specular.ValueKind == JsonValueKind.Array && specular.GetArrayLength() >= 3)
            {
                specularFactor = new Vector3(
                    Math.Clamp(specular[0].GetSingle(), 0f, 1f),
                    Math.Clamp(specular[1].GetSingle(), 0f, 1f),
                    Math.Clamp(specular[2].GetSingle(), 0f, 1f));
            }

            if (extension.Value.TryGetProperty("glossinessFactor", out var glossiness) &&
                glossiness.ValueKind == JsonValueKind.Number)
            {
                glossinessFactor = Math.Clamp(glossiness.GetSingle(), 0f, 1f);
            }

            diffuseInfo = ReadExtensionTextureInfo(extension, "diffuseTexture");
            specGlossInfo = ReadExtensionTextureInfo(extension, "specularGlossinessTexture");
        }

        private static void ReadSpecular(JsonGLTFMaterial material, out Vector3 color, out float strength)
        {
            color = Vector3.One;
            strength = 1f;

            JsonElement? extension = material?.Extensions?.KhrMaterialsSpecular;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return;

            if (extension.Value.TryGetProperty("specularFactor", out var factor) &&
                factor.ValueKind == JsonValueKind.Number)
            {
                strength = Math.Clamp(factor.GetSingle(), 0f, 1f);
            }

            if (extension.Value.TryGetProperty("specularColorFactor", out var colorFactor) &&
                colorFactor.ValueKind == JsonValueKind.Array && colorFactor.GetArrayLength() >= 3)
            {
                // Values above 1 are allowed: the spec lets the factor reach reflectances above F0.
                color = new Vector3(
                    Math.Clamp(colorFactor[0].GetSingle(), 0f, 1000f),
                    Math.Clamp(colorFactor[1].GetSingle(), 0f, 1000f),
                    Math.Clamp(colorFactor[2].GetSingle(), 0f, 1000f));
            }
        }

        private static void ReadIridescence(JsonGLTFMaterial material,
            out float factor, out float ior, out float thicknessMinimum, out float thicknessMaximum)
        {
            factor = 0f;
            ior = 1.3f;
            thicknessMinimum = 100f;
            thicknessMaximum = 400f;

            JsonElement? extension = material?.Extensions?.KhrMaterialsIridescence;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return;

            if (extension.Value.TryGetProperty("iridescenceFactor", out var iridescenceFactor) &&
                iridescenceFactor.ValueKind == JsonValueKind.Number)
            {
                factor = Math.Clamp(iridescenceFactor.GetSingle(), 0f, 1f);
            }

            if (extension.Value.TryGetProperty("iridescenceIor", out var iridescenceIor) &&
                iridescenceIor.ValueKind == JsonValueKind.Number)
            {
                ior = MathF.Max(iridescenceIor.GetSingle(), 1f);
            }

            if (extension.Value.TryGetProperty("iridescenceThicknessMinimum", out var thicknessMin) &&
                thicknessMin.ValueKind == JsonValueKind.Number)
            {
                thicknessMinimum = MathF.Max(thicknessMin.GetSingle(), 0f);
            }

            if (extension.Value.TryGetProperty("iridescenceThicknessMaximum", out var thicknessMax) &&
                thicknessMax.ValueKind == JsonValueKind.Number)
            {
                thicknessMaximum = MathF.Max(thicknessMax.GetSingle(), 0f);
            }
        }

        private static void ReadSheen(JsonGLTFMaterial material, out Vector3 color, out float roughness)
        {
            color = Vector3.Zero;
            roughness = 0f;

            JsonElement? extension = material?.Extensions?.KhrMaterialsSheen;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return;

            if (extension.Value.TryGetProperty("sheenColorFactor", out var sheenColor) &&
                sheenColor.ValueKind == JsonValueKind.Array && sheenColor.GetArrayLength() >= 3)
            {
                color = new Vector3(
                    Math.Clamp(sheenColor[0].GetSingle(), 0f, 1f),
                    Math.Clamp(sheenColor[1].GetSingle(), 0f, 1f),
                    Math.Clamp(sheenColor[2].GetSingle(), 0f, 1f));
            }

            if (extension.Value.TryGetProperty("sheenRoughnessFactor", out var sheenRoughness) &&
                sheenRoughness.ValueKind == JsonValueKind.Number)
            {
                roughness = Math.Clamp(sheenRoughness.GetSingle(), 0f, 1f);
            }
        }

        private static void ReadClearcoat(JsonGLTFMaterial material, out float factor, out float roughness)
        {
            factor = 0f;
            roughness = 0f;

            JsonElement? extension = material?.Extensions?.KhrMaterialsClearcoat;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return;

            if (extension.Value.TryGetProperty("clearcoatFactor", out var clearcoatFactor) &&
                clearcoatFactor.ValueKind == JsonValueKind.Number)
            {
                factor = Math.Clamp(clearcoatFactor.GetSingle(), 0f, 1f);
            }

            if (extension.Value.TryGetProperty("clearcoatRoughnessFactor", out var clearcoatRoughness) &&
                clearcoatRoughness.ValueKind == JsonValueKind.Number)
            {
                roughness = Math.Clamp(clearcoatRoughness.GetSingle(), 0f, 1f);
            }
        }

        private static float ReadEmissiveStrength(JsonGLTFMaterial material)
        {
            JsonElement? extension = material?.Extensions?.KhrMaterialsEmissiveStrength;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return 1f;

            if (extension.Value.TryGetProperty("emissiveStrength", out var strength) &&
                strength.ValueKind == JsonValueKind.Number)
            {
                return MathF.Max(strength.GetSingle(), 0f);
            }

            return 1f;
        }

        private static Vector3 ComputeDielectricF0(JsonGLTFMaterial material)
        {
            float ior = ReadIor(material);
            ReadSpecular(material, out Vector3 specularColor, out _);

            float f0 = (ior - 1f) / (ior + 1f);
            f0 *= f0;

            return Vector3.Clamp(specularColor * f0, Vector3.Zero, Vector3.One);
        }

        // ---- NODES, SKINS, MESHES --------------------------------------------------------------

        private static void CreateNodes(JsonGLTFRoot root, GltfModel model)
        {
            if (root.Nodes == null) return;

            for (int i = 0; i < root.Nodes.Count; i++)
            {
                JsonGLTFNode jsonNode = root.Nodes[i] ?? new JsonGLTFNode();
                var node = new GltfNode
                {
                    Name = jsonNode.Name ?? $"Node_{i}",
                    MeshIndex = jsonNode.Mesh,
                    SkinIndex = jsonNode.Skin,
                    IsVisible = jsonNode.Extensions?.KhrNodeVisibility?.Visible ?? true
                };

                if (jsonNode.Matrix != null && jsonNode.Matrix.Length == 16)
                {
                    float[] m = jsonNode.Matrix;

                    // glTF stores node.matrix column-major; the array read straight through is
                    // already the row-vector matrix, so it is not transposed again.
                    node.LocalTransform = new Matrix(
                        m[0], m[1], m[2], m[3],
                        m[4], m[5], m[6], m[7],
                        m[8], m[9], m[10], m[11],
                        m[12], m[13], m[14], m[15]);

                    node.HasAuthoredMatrix = true;
                    node.Translation = node.LocalTransform.Translation;

                    Vector3 basisX = new Vector3(node.LocalTransform.M11, node.LocalTransform.M12, node.LocalTransform.M13);
                    Vector3 basisY = new Vector3(node.LocalTransform.M21, node.LocalTransform.M22, node.LocalTransform.M23);
                    Vector3 basisZ = new Vector3(node.LocalTransform.M31, node.LocalTransform.M32, node.LocalTransform.M33);

                    float scaleX = basisX.Length();
                    float scaleY = basisY.Length();
                    float scaleZ = basisZ.Length();

                    bool mirroredBasis = node.LocalTransform.GetDeterminant() < 0f;
                    if (mirroredBasis) basisX = -basisX;

                    node.Scale = new Vector3(mirroredBasis ? -scaleX : scaleX, scaleY, scaleZ);

                    if (scaleX > 1e-6f && scaleY > 1e-6f && scaleZ > 1e-6f)
                    {
                        Matrix rotationMatrix = Matrix.Identity;
                        rotationMatrix.M11 = basisX.X / scaleX;
                        rotationMatrix.M12 = basisX.Y / scaleX;
                        rotationMatrix.M13 = basisX.Z / scaleX;
                        rotationMatrix.M21 = basisY.X / scaleY;
                        rotationMatrix.M22 = basisY.Y / scaleY;
                        rotationMatrix.M23 = basisY.Z / scaleY;
                        rotationMatrix.M31 = basisZ.X / scaleZ;
                        rotationMatrix.M32 = basisZ.Y / scaleZ;
                        rotationMatrix.M33 = basisZ.Z / scaleZ;
                        node.Rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(rotationMatrix));
                    }
                }
                else
                {
                    if (jsonNode.Translation != null && jsonNode.Translation.Length == 3)
                        node.Translation = new Vector3(jsonNode.Translation[0], jsonNode.Translation[1], jsonNode.Translation[2]);
                    if (jsonNode.Rotation != null && jsonNode.Rotation.Length == 4)
                        node.Rotation = new Quaternion(jsonNode.Rotation[0], jsonNode.Rotation[1], jsonNode.Rotation[2], jsonNode.Rotation[3]);
                    if (jsonNode.Scale != null && jsonNode.Scale.Length == 3)
                        node.Scale = new Vector3(jsonNode.Scale[0], jsonNode.Scale[1], jsonNode.Scale[2]);

                    node.LocalTransform = Matrix.CreateScale(node.Scale) *
                                          Matrix.CreateFromQuaternion(node.Rotation) *
                                          Matrix.CreateTranslation(node.Translation);
                }

                model.AddNode(node);
            }

            for (int i = 0; i < root.Nodes.Count; i++)
            {
                var jsonNode = root.Nodes[i];
                if (jsonNode?.Children == null) continue;

                foreach (int childIndex in jsonNode.Children)
                {
                    if (childIndex < 0 || childIndex >= model.Nodes.Count) continue;

                    GltfNode child = model.Nodes[childIndex];
                    child.ParentIndex = i;
                    model.Nodes[i].Children.Add(childIndex);
                }
            }

            var rootIndices = new List<int>();
            foreach (GltfNode node in model.Nodes)
                if (node.ParentIndex < 0)
                    rootIndices.Add(node.Index);

            model.SetRootNodes(rootIndices);

            if (rootIndices.Count > 1)
                Log.Line($"Warning: Found {rootIndices.Count} root nodes in GLTF");
        }

        private static void CreateSkins(JsonGLTFRoot root, GltfModel model, byte[][] buffers)
        {
            if (root.Skins == null) return;

            for (int s = 0; s < root.Skins.Count; s++)
            {
                JsonGLTFSkin jsonSkin = root.Skins[s];
                if (jsonSkin == null) continue;

                var skin = new GltfSkin
                {
                    Name = jsonSkin.Name ?? $"Skin_{s}",
                    SkeletonRootIndex = jsonSkin.Skeleton
                };

                if (jsonSkin.InverseBindMatrices.HasValue)
                {
                    int accessorIndex = jsonSkin.InverseBindMatrices.Value;

                    if (TryGetAccessorData(root, buffers, accessorIndex,
                        out JsonGLTFAccessor accessor, out JsonGLTFBufferView view, out byte[] data, out int start))
                    {
                        int stride = view.ByteStride ?? 64;

                        if (accessor.Count > 0 && RangeFits(data, start, accessor.Count, stride, 64))
                        {
                            for (int i = 0; i < accessor.Count; i++)
                            {
                                int pos = start + i * stride;
                                float[] m = new float[16];
                                for (int j = 0; j < 16; j++)
                                    m[j] = BitConverter.ToSingle(data, pos + j * 4);

                                skin.InverseBindMatrices.Add(new Matrix(
                                    m[0], m[1], m[2], m[3],
                                    m[4], m[5], m[6], m[7],
                                    m[8], m[9], m[10], m[11],
                                    m[12], m[13], m[14], m[15]));
                            }
                        }
                        else
                        {
                            Log.Line($"Skin '{skin.Name}': inverse bind matrix accessor reads past its buffer");
                        }
                    }
                }

                if (jsonSkin.Joints != null)
                {
                    skin.JointIndices.AddRange(jsonSkin.Joints);

                    foreach (int jointIndex in skin.JointIndices)
                    {
                        if (jointIndex >= 0 && jointIndex < model.Nodes.Count)
                            model.Nodes[jointIndex].IsJoint = true;
                    }

                    // A skin without inverse bind matrices uses identity matrices, not accessor 0.
                    while (skin.InverseBindMatrices.Count < skin.JointIndices.Count)
                        skin.InverseBindMatrices.Add(Matrix.Identity);
                }

                model.Skins.Add(skin);
            }
        }

        private static void CreateMeshes(JsonGLTFRoot root, GltfModel model, byte[][] buffers)
        {
            if (root.Meshes == null) return;

            List<JsonGLTFNode> jsonNodes = root.Nodes ?? new List<JsonGLTFNode>();

            for (int jsonMeshIndex = 0; jsonMeshIndex < root.Meshes.Count; jsonMeshIndex++)
            {
                JsonGLTFMesh jsonMesh = root.Meshes[jsonMeshIndex];
                if (jsonMesh?.Primitives == null) continue;

                var instances = new List<(int NodeIndex, int SkinIndex, float[] Weights)>();
                for (int i = 0; i < jsonNodes.Count && i < model.Nodes.Count; i++)
                {
                    if (jsonNodes[i] != null && jsonNodes[i].Mesh == jsonMeshIndex)
                        instances.Add((i, jsonNodes[i].Skin ?? -1, jsonNodes[i].Weights));
                }

                // A mesh no node references is still loadable; it just has no node transform.
                if (instances.Count == 0)
                    instances.Add((-1, -1, null));

                for (int primitiveIndex = 0; primitiveIndex < jsonMesh.Primitives.Count; primitiveIndex++)
                {
                    JsonGLTFMeshPrimitive primitive = jsonMesh.Primitives[primitiveIndex];
                    if (primitive?.Attributes == null || !primitive.Attributes.ContainsKey("POSITION"))
                    {
                        Log.Line("  No POSITION attribute, skipping mesh");
                        continue;
                    }

                    int posAccessorIndex = primitive.Attributes["POSITION"];
                    if (root.Accessors == null || posAccessorIndex < 0 || posAccessorIndex >= root.Accessors.Count)
                        continue;

                    int vertexCount = root.Accessors[posAccessorIndex].Count;
                    if (vertexCount <= 0)
                        continue;

                    int[] indices;
                    if (primitive.Indices.HasValue)
                    {
                        indices = ReadIndices(root, buffers, primitive.Indices.Value);
                        if (indices == null) continue;
                    }
                    else
                    {
                        indices = new int[vertexCount];
                        for (int i = 0; i < vertexCount; i++) indices[i] = i;
                    }

                    string baseName = jsonMesh.Name ?? $"Mesh_{model.Meshes.Count}";

                    GltfVertex[] vertices = ReadVertices(root, buffers, primitive.Attributes, vertexCount);

                    bool hasValidNormals = false;
                    for (int i = 0; i < Math.Min(10, vertices.Length); i++)
                    {
                        if (vertices[i].Normal != Vector3.Zero)
                        {
                            hasValidNormals = true;
                            break;
                        }
                    }

                    if (!hasValidNormals)
                    {
                        Log.Line($"  No valid normals found for mesh {baseName}, generating from geometry...");
                        CalculateNormals(vertices, indices);
                    }

                    List<GltfMorphTarget> morphTargets =
                        ReadMorphTargets(root, buffers, primitive.Targets, vertices.Length, baseName);

                    GltfVertex[] morphBaseVertices = morphTargets.Count > 0
                        ? (GltfVertex[])vertices.Clone()
                        : null;

                    bool hasTexCoord0 = primitive.Attributes.ContainsKey("TEXCOORD_0");
                    bool hasTexCoord1 = primitive.Attributes.ContainsKey("TEXCOORD_1");
                    bool hasVertexColors = primitive.Attributes.ContainsKey("COLOR_0");
                    bool hasDeclaredTangents = primitive.Attributes.ContainsKey("TANGENT");
                    bool hasSkinAttributes = primitive.Attributes.ContainsKey("JOINTS_0") &&
                                             primitive.Attributes.ContainsKey("WEIGHTS_0");

                    int materialIndex = primitive.Material ?? -1;
                    string materialName = materialIndex >= 0 && materialIndex < model.Materials.Count
                        ? model.Materials[materialIndex].Name
                        : null;

                    List<GltfVariantMapping> variantMappings = ReadVariantMappings(primitive);

                    for (int inst = 0; inst < instances.Count; inst++)
                    {
                        var (nodeIndex, skinIndex, nodeWeights) = instances[inst];
                        string nodeName = nodeIndex >= 0 && nodeIndex < model.Nodes.Count
                            ? model.Nodes[nodeIndex].Name
                            : "unattached";

                        GltfVertex[] instanceVertices = vertices;
                        float[] weights = null;
                        float[] restWeights = null;

                        if (morphTargets.Count > 0)
                        {
                            weights = BuildAuthoredWeights(morphTargets.Count, jsonMesh.Weights, nodeWeights);
                            instanceVertices = (GltfVertex[])morphBaseVertices.Clone();
                            ApplyMorphWeightsToVertices(instanceVertices, morphBaseVertices, morphTargets, weights);
                            restWeights = (float[])weights.Clone();
                        }

                        string name = inst == 0 ? baseName : $"{baseName} [{nodeName}]";

                        var mesh = new GltfMesh
                        {
                            Name = name,
                            MeshIndex = model.Meshes.Count,
                            SourceMeshIndex = jsonMeshIndex,
                            SourcePrimitiveIndex = primitiveIndex,
                            SourceNodeIndex = nodeIndex,
                            SkinIndex = skinIndex,
                            MaterialIndex = materialIndex,
                            DefaultMaterialIndex = materialIndex,
                            MaterialName = materialName,
                            Vertices = instanceVertices,
                            Indices = indices,
                            MorphTargets = morphTargets.Count > 0 ? morphTargets : null,
                            MorphWeights = weights,
                            MorphRestWeights = restWeights,
                            MorphBaseVertices = morphBaseVertices,
                            HasDeclaredNormals = hasValidNormals,
                            HasTexCoord0 = hasTexCoord0,
                            HasTexCoord1 = hasTexCoord1,
                            HasVertexColors = hasVertexColors,
                            HasDeclaredTangents = hasDeclaredTangents,
                            HasSkinAttributes = hasSkinAttributes,
                            VariantMappings = variantMappings,
                            InstanceTransforms = ReadInstancing(root, buffers, nodeIndex, name)
                        };

                        model.Meshes.Add(mesh);
                    }
                }
            }
        }

        private static List<GltfVariantMapping> ReadVariantMappings(JsonGLTFMeshPrimitive primitive)
        {
            var mappings = primitive?.Extensions?.KhrMaterialsVariants?.Mappings;
            if (mappings == null || mappings.Count == 0) return null;

            var result = new List<GltfVariantMapping>(mappings.Count);
            foreach (JsonGLTFVariantMapping mapping in mappings)
            {
                if (mapping == null) continue;
                result.Add(new GltfVariantMapping
                {
                    Material = mapping.Material,
                    Variants = mapping.Variants != null ? new List<int>(mapping.Variants) : new List<int>()
                });
            }

            return result.Count > 0 ? result : null;
        }

        // EXT_mesh_gpu_instancing: one node-space matrix per copy, or null when absent.
        private static List<Matrix> ReadInstancing(JsonGLTFRoot root, byte[][] buffers, int nodeIndex, string meshName)
        {
            if (nodeIndex < 0 || root?.Nodes == null || nodeIndex >= root.Nodes.Count) return null;

            JsonGLTFNode jsonNode = root.Nodes[nodeIndex];
            var attributes = jsonNode?.Extensions?.ExtMeshGpuInstancing?.Attributes;
            if (attributes == null || root.Accessors == null) return null;

            string nodeName = jsonNode.Name ?? "(unnamed)";
            var read = new List<string>();
            int count = -1;

            Vector3[] translations = null;
            Quaternion[] rotations = null;
            Vector3[] scales = null;

            if (attributes.Translation.HasValue)
            {
                if (!ReadFloatComponents(root, buffers, attributes.Translation.Value, 3,
                    out float[] values, out int n))
                {
                    Log.Line($"[Instancing] mesh '{meshName}' node '{nodeName}': TRANSLATION unreadable - drawing one instance");
                    return null;
                }

                translations = ToVectors(values);
                count = n;
                read.Add("TRANSLATION");
            }

            if (attributes.Rotation.HasValue)
            {
                if (!ReadFloatComponents(root, buffers, attributes.Rotation.Value, 4,
                    out float[] values, out int n) || (count >= 0 && n != count))
                {
                    Log.Line($"[Instancing] mesh '{meshName}' node '{nodeName}': ROTATION unreadable - drawing one instance");
                    return null;
                }

                rotations = ToRotations(values);
                count = n;
                read.Add("ROTATION");
            }

            if (attributes.Scale.HasValue)
            {
                if (!ReadFloatComponents(root, buffers, attributes.Scale.Value, 3,
                    out float[] values, out int n) || (count >= 0 && n != count))
                {
                    Log.Line($"[Instancing] mesh '{meshName}' node '{nodeName}': SCALE unreadable - drawing one instance");
                    return null;
                }

                scales = ToVectors(values);
                count = n;
                read.Add("SCALE");
            }

            if (count <= 0)
            {
                Log.Line($"[Instancing] mesh '{meshName}' node '{nodeName}': no instances declared - drawing one instance");
                return null;
            }

            // Scale, then rotation, then translation, as the spec composes them.
            var transforms = new List<Matrix>(count);
            for (int i = 0; i < count; i++)
            {
                Vector3 scale = scales != null ? scales[i] : Vector3.One;
                Quaternion rotation = rotations != null ? rotations[i] : Quaternion.Identity;
                Vector3 translation = translations != null ? translations[i] : Vector3.Zero;

                transforms.Add(Matrix.CreateScale(scale) *
                               Matrix.CreateFromQuaternion(rotation) *
                               Matrix.CreateTranslation(translation));
            }

            Log.Line($"[Instancing] mesh '{meshName}' node '{nodeName}': {count} instances ({string.Join(", ", read)})");
            return transforms;
        }

        private static Vector3[] ToVectors(float[] values)
        {
            var result = new Vector3[values.Length / 3];
            for (int i = 0; i < result.Length; i++)
                result[i] = new Vector3(values[i * 3], values[i * 3 + 1], values[i * 3 + 2]);
            return result;
        }

        private static Quaternion[] ToRotations(float[] values)
        {
            var result = new Quaternion[values.Length / 4];
            for (int i = 0; i < result.Length; i++)
            {
                var q = new Quaternion(values[i * 4], values[i * 4 + 1], values[i * 4 + 2], values[i * 4 + 3]);
                result[i] = q.LengthSquared() < 1e-12f ? Quaternion.Identity : Quaternion.Normalize(q);
            }

            return result;
        }

        // ---- LIGHTS ----------------------------------------------------------------------------

        private static void CreateLights(JsonGLTFRoot root, GltfModel model)
        {
            var punctual = root.Extensions?.KhrLightsPunctual;
            model.SourceLightCount = punctual?.Lights?.Count ?? 0;

            if (punctual?.Lights == null || punctual.Lights.Count == 0 || root.Nodes == null)
                return;

            for (int i = 0; i < root.Nodes.Count && i < model.Nodes.Count; i++)
            {
                int? lightIndex = ReadNodeLightIndex(root.Nodes[i]);
                if (!lightIndex.HasValue) continue;

                if (lightIndex.Value < 0 || lightIndex.Value >= punctual.Lights.Count)
                {
                    model.SourceLightReferencesDropped++;
                    continue;
                }

                JsonGLTFLight json = punctual.Lights[lightIndex.Value];
                if (json == null) continue;

                var light = new GltfLight
                {
                    Name = json.Name ?? $"Light_{lightIndex.Value}",
                    SourceLightIndex = lightIndex.Value,
                    NodeIndex = i
                };

                string type = json.Type ?? "point";
                if (string.Equals(type, "directional", StringComparison.OrdinalIgnoreCase))
                    light.Type = GltfLightType.Directional;
                else if (string.Equals(type, "spot", StringComparison.OrdinalIgnoreCase))
                    light.Type = GltfLightType.Spot;
                else
                    light.Type = GltfLightType.Point;

                if (json.Color != null && json.Color.Length >= 3)
                    light.Color = new Vector3(json.Color[0], json.Color[1], json.Color[2]);

                light.Intensity = json.Intensity ?? 1f;
                light.Range = json.Range ?? 0f;

                if (json.Spot != null)
                {
                    light.InnerConeAngle = json.Spot.InnerConeAngle ?? 0f;
                    light.OuterConeAngle = json.Spot.OuterConeAngle ?? MathF.PI / 4f;
                }

                if (light.Type == GltfLightType.Spot)
                {
                    float innerWas = light.InnerConeAngle;
                    float outerWas = light.OuterConeAngle;
                    if (light.NormalizeSpotCone())
                    {
                        Log.Line(
                            $"[lights] '{light.Name}' cone inner {ToDegrees(innerWas):F1} / outer {ToDegrees(outerWas):F1} deg " +
                            $"is outside KHR_lights_punctual's 0..90 deg domain; read as {ToDegrees(light.InnerConeAngle):F1} / " +
                            $"{ToDegrees(light.OuterConeAngle):F1} deg");
                    }
                }

                model.AddLight(light);
            }
        }

        private static float ToDegrees(float radians) => radians * (180f / MathF.PI);

        private static int? ReadNodeLightIndex(JsonGLTFNode node)
        {
            var extension = node?.Extensions?.KhrLightsPunctual;
            if (extension == null || extension.Value.ValueKind != JsonValueKind.Object)
                return null;

            if (extension.Value.TryGetProperty("light", out var lightElement) &&
                lightElement.TryGetInt32(out int index))
            {
                return index;
            }

            return null;
        }

        private static void LogCounts(GltfModel model, string fileName)
        {
            Log.Line(model.DescribeCounts(fileName));
        }
    }
}
