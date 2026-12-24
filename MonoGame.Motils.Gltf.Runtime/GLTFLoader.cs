using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using MonoGame.Motils.Gltf.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Builds a MonoGame RuntimeModel from a parsed Core GltfModel: decodes images, folds material
    // maps, uploads geometry buffers and prepares animation playback.
    public class GLTFLoader : IDisposable
    {
        private readonly GraphicsDevice _graphicsDevice;
        private readonly Effect _effect;
        private GltfResourcePool _pool;

        // One conversion cache per loader: two models loaded from the same Core model share
        // runtime vertex arrays, so they also share one pooled GPU buffer pair. Keys are
        // weak, so vertex arrays replaced by geometry edits or document reloads can be
        // collected once no runtime mesh uses them.
        private readonly ConditionalWeakTable<GltfVertex[], VertexPositionColorNormalTextureTangentWeights[]> _vertexCache =
            new ConditionalWeakTable<GltfVertex[], VertexPositionColorNormalTextureTangentWeights[]>();

        // Parsed Core models by path, so loading the same file again shares its resources.
        private readonly Dictionary<string, (long Stamp, long Length, GltfModel Model)> _coreCache =
            new Dictionary<string, (long Stamp, long Length, GltfModel Model)>();

        public GLTFLoader(GraphicsDevice graphicsDevice, Effect effect = null)
        {
            _graphicsDevice = graphicsDevice;
            _effect = effect;
        }

        public Effect Effect => _effect;

        // The shared GPU resource pool this loader hands to every model it builds.
        // Created on the first load. Disposed with the loader.
        public GltfResourcePool Pool => _pool;

        // Set when this loader belongs to a GltfRuntime. Actors it creates then draw with
        // the runtime's renderer and default camera.
        internal GltfRuntime Runtime { get; set; }

        public RuntimeModel LoadCompleteModel(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) throw new ArgumentNullException(nameof(filePath));

            string fullPath = Path.GetFullPath(filePath);
            var info = new FileInfo(fullPath);
            long stamp = info.Exists ? info.LastWriteTimeUtc.Ticks : 0;
            long length = info.Exists ? info.Length : 0;

            if (_coreCache.TryGetValue(fullPath, out var cached) && cached.Stamp == stamp && cached.Length == length)
                return Load(cached.Model);

            GltfModel parsed = new GltfLoader().Load(fullPath);
            _coreCache[fullPath] = (stamp, length, parsed);
            return Load(parsed);
        }

        // Loads a file and returns an actor ready to place, animate and draw.
        public GltfActor Load(string filePath)
        {
            return new GltfActor(LoadCompleteModel(filePath), Runtime);
        }

        // CPU-only load for tests and tools: same nodes, skins, meshes, materials and clips,
        // with no GraphicsDevice, textures or geometry buffers.
        internal RuntimeModel LoadCpu(GltfModel core)
        {
            if (core == null) throw new ArgumentNullException(nameof(core));
            return BuildModel(core, new Dictionary<int, Texture2D>());
        }

        // Builds a RuntimeModel from the document's current model and binds it to the
        // document, so CheckDocumentSync can report in-place updates versus reloads.
        public RuntimeModel Load(GltfDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            RuntimeModel model = Load(document.Model);
            model.BindDocument(document);
            return model;
        }

        internal RuntimeModel LoadCpu(GltfDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            RuntimeModel model = LoadCpu(document.Model);
            model.BindDocument(document);
            return model;
        }

        public RuntimeModel Load(GltfModel core)
        {
            if (core == null) throw new ArgumentNullException(nameof(core));
            if (_graphicsDevice == null)
                throw new InvalidOperationException("GLTFLoader needs a GraphicsDevice to create runtime resources.");

            _pool ??= new GltfResourcePool(_graphicsDevice);

            Dictionary<int, Texture2D> imageTextures = LoadAllImages(core);
            RuntimeModel model = BuildModel(core, imageTextures);
            try
            {
                model.Device = _graphicsDevice;
                model.ReloadImage = (imageIndex, image) => ReloadImage(model, core, imageTextures, imageIndex, image);
                model.EnsureGeometryBuffers(_graphicsDevice);
            }
            catch
            {
                // A failed load must not leave pooled texture or geometry uses behind.
                model.ReleaseGpuResources();
                throw;
            }

            Log.Line($"[runtime] {model.Name}: {model.GeometryBufferCount} geometry buffer(s), " +
                     $"{model.Textures.Count} texture(s), {model.Animations.Count} clip(s)");

            return model;
        }

        private RuntimeModel BuildModel(GltfModel core, Dictionary<int, Texture2D> imageTextures)
        {
            var model = new RuntimeModel(core.Name ?? "Model")
            {
                ResourcePool = _pool,
                ExtensionsUsed = core.ExtensionsUsed != null ? new List<string>(core.ExtensionsUsed) : new List<string>(),
                ExtensionsRequired = core.ExtensionsRequired != null ? new List<string>(core.ExtensionsRequired) : new List<string>(),
                SourceCameraCount = core.SourceCameraCount,
                SourceLightCount = core.SourceLightCount,
                SourceLightReferencesDropped = core.SourceLightReferencesDropped
            };

            // Transfer the pooled image uses to the model before any other build step, so a
            // failed build releases every texture use through ReleaseGpuResources.
            foreach (KeyValuePair<int, Texture2D> pair in imageTextures)
                model.AddTexture(pair.Key, pair.Value);

            try
            {
                CreateNodes(core, model);
                CreateSkins(core, model);
                // The loader's conversion cache is shared by every model it builds, so two models
                // from one Core model share runtime vertex arrays and pooled GPU buffers.
                CreateMeshes(core, model, imageTextures, _vertexCache);
                CreateAnimations(core, model);

                var roots = new List<int>(core.RootNodeIndices ?? new List<int>());
                if (roots.Count == 0)
                {
                    foreach (RuntimeNode node in model.Nodes)
                        if (node.Parent == null) roots.Add(node.Index);
                }
                model.SetRootNodes(roots);

                model.ApplyMaterialIndex = (mesh, index) =>
                {
                    if (mesh == null || core.Materials == null ||
                        index < 0 || index >= core.Materials.Count)
                    {
                        return;
                    }

                    ApplyMaterial(mesh, core, core.Materials[index], imageTextures);
                    mesh.TechniqueName = SelectTechnique(mesh);
                    model.RecomputeRequirements();
                };

                model.ConvertVertices = source => ConvertVertices(source, _vertexCache);

                CreateLights(core, model);
                CreateVariants(core, model);

                model.UpdateWorldTransforms();
                model.CaptureRestPose();
                model.CaptureBindPose();
                AnalyzeModelRequirements(core, model);

                return model;
            }
            catch
            {
                model.ReleaseGpuResources();
                throw;
            }
        }

        // ---- images -------------------------------------------------------------------------

        private Dictionary<int, Texture2D> LoadAllImages(GltfModel core)
        {
            var imageTextures = new Dictionary<int, Texture2D>();
            if (core.Images == null) return imageTextures;

            foreach (GltfImage image in core.Images)
            {
                if (image == null) continue;

                if (image.Bytes == null || image.Bytes.Length == 0)
                {
                    Log.Line($"Image [{image.ImageIndex}] '{image.Name}' has no encoded data");
                    continue;
                }

                try
                {
                    // Images with the same bytes share one pooled texture across loads.
                    Texture2D texture = _pool.AcquireTexture(image.Bytes, image.MimeType ?? "image/png",
                        image.Name ?? $"Image_{image.ImageIndex}");
                    imageTextures[image.ImageIndex] = texture;
                    Log.Line($"Loaded image [{image.ImageIndex}]: {texture.Name} ({texture.Width}x{texture.Height})");
                }
                catch (Exception ex)
                {
                    Log.Line($"Failed to load image [{image.ImageIndex}]: {ex.Message}");
                }
            }

            return imageTextures;
        }

        private static Texture2D ResolveTexture(GltfModel core, GltfTextureRef reference,
            Dictionary<int, Texture2D> imageTextures)
        {
            if (reference == null || !reference.HasTexture) return null;
            if (core.Textures == null || reference.TextureIndex < 0 ||
                reference.TextureIndex >= core.Textures.Count)
            {
                return null;
            }

            GltfTexture texture = core.Textures[reference.TextureIndex];
            if (texture == null || !texture.Source.HasValue) return null;

            return imageTextures.TryGetValue(texture.Source.Value, out Texture2D result) ? result : null;
        }

        // ---- nodes, skins, meshes, lights, animations ---------------------------------------

        private static void CreateNodes(GltfModel core, RuntimeModel model)
        {
            if (core.Nodes == null) return;

            var runtimeNodes = new RuntimeNode[core.Nodes.Count];

            for (int i = 0; i < core.Nodes.Count; i++)
            {
                GltfNode source = core.Nodes[i];
                if (source == null) source = new GltfNode { Index = i, Name = $"Node_{i}" };

                var node = new RuntimeNode
                {
                    Name = source.Name ?? $"Node_{i}",
                    DocumentNodeId = source.DocumentNodeId,
                    DocumentNodeEditId = source.DocumentNodeEditId,
                    MeshIndex = source.MeshIndex,
                    SkinIndex = source.SkinIndex,
                    LocalTransform = RuntimeModel.ToXna(source.LocalTransform),
                    WorldTransform = RuntimeModel.ToXna(source.WorldTransform),
                    HasAuthoredMatrix = source.HasAuthoredMatrix,
                    Translation = RuntimeModel.ToXna(source.Translation),
                    Rotation = RuntimeModel.ToXna(source.Rotation),
                    Scale = RuntimeModel.ToXna(source.Scale),
                    IsJoint = source.IsJoint,
                    HasMesh = source.HasMesh,
                    IsVisible = source.IsVisible
                };

                model.AddNode(node);
                runtimeNodes[i] = node;
            }

            for (int i = 0; i < core.Nodes.Count; i++)
            {
                GltfNode source = core.Nodes[i];
                if (source?.Children == null) continue;

                RuntimeNode parent = runtimeNodes[i];
                foreach (int childIndex in source.Children)
                {
                    if (childIndex < 0 || childIndex >= runtimeNodes.Length) continue;

                    RuntimeNode child = runtimeNodes[childIndex];
                    child.Parent = parent;
                    parent.Children.Add(child);
                }
            }
        }

        private static void CreateSkins(GltfModel core, RuntimeModel model)
        {
            if (core.Skins == null) return;

            for (int s = 0; s < core.Skins.Count; s++)
            {
                GltfSkin source = core.Skins[s];
                if (source == null) continue;

                var skin = new RuntimeSkin
                {
                    Name = source.Name ?? $"Skin_{s}",
                    SkeletonRootIndex = source.SkeletonRootIndex
                };

                if (source.InverseBindMatrices != null)
                {
                    foreach (System.Numerics.Matrix4x4 matrix in source.InverseBindMatrices)
                        skin.InverseBindMatrices.Add(RuntimeModel.ToXna(matrix));
                }

                if (source.JointIndices != null)
                {
                    foreach (int jointIndex in source.JointIndices)
                    {
                        skin.JointIndices.Add(jointIndex);

                        if (jointIndex >= 0 && jointIndex < model.Nodes.Count)
                        {
                            RuntimeNode joint = model.Nodes[jointIndex];
                            skin.Joints.Add(joint);
                            joint.IsJoint = true;
                        }
                    }
                }

                while (skin.InverseBindMatrices.Count < skin.JointIndices.Count)
                    skin.InverseBindMatrices.Add(Matrix.Identity);

                model.AddSkin(skin);
            }
        }

        private static void CreateMeshes(GltfModel core, RuntimeModel model,
            Dictionary<int, Texture2D> imageTextures,
            ConditionalWeakTable<GltfVertex[], VertexPositionColorNormalTextureTangentWeights[]> vertexCache)
        {
            if (core.Meshes == null) return;

            // Core shares its vertex array between node instances of a non-morph mesh. Keep that
            // sharing so one GPU vertex array and one GPU buffer pair serves every instance.
            foreach (GltfMesh source in core.Meshes)
            {
                if (source == null || source.Vertices == null || source.Indices == null) continue;

                RuntimeNode meshNode =
                    source.SourceNodeIndex >= 0 && source.SourceNodeIndex < model.Nodes.Count
                        ? model.Nodes[source.SourceNodeIndex]
                        : null;

                var mesh = new RuntimeMesh
                {
                    Name = source.Name,
                    MeshIndex = source.MeshIndex,
                    MeshNode = meshNode,
                    Vertices = ConvertVertices(source.Vertices, vertexCache),
                    Indices = source.Indices,
                    MaterialIndex = source.MaterialIndex,
                    MaterialName = source.MaterialName,
                    DefaultMaterialIndex = source.DefaultMaterialIndex,
                    DocumentNodeId = source.DocumentNodeId,
                    DocumentMeshId = source.DocumentMeshId,
                    DocumentPrimitiveId = source.DocumentPrimitiveId,
                    DocumentNodeEditId = source.DocumentNodeEditId,
                    DocumentMeshEditId = source.DocumentMeshEditId,
                    DocumentPrimitiveEditId = source.DocumentPrimitiveEditId,
                    HasDeclaredNormals = source.HasDeclaredNormals,
                    HasTexCoord0 = source.HasTexCoord0,
                    HasTexCoord1 = source.HasTexCoord1,
                    HasVertexColors = source.HasVertexColors,
                    HasDeclaredTangents = source.HasDeclaredTangents,
                    HasSkinAttributes = source.HasSkinAttributes
                };

                if (source.HasMorphTargets)
                {
                    var targets = new List<RuntimeMorphTarget>(source.MorphTargets.Count);
                    foreach (GltfMorphTarget target in source.MorphTargets)
                    {
                        if (target == null) continue;
                        targets.Add(new RuntimeMorphTarget
                        {
                            Name = target.Name,
                            Positions = ConvertVectors(target.Positions),
                            Normals = ConvertVectors(target.Normals)
                        });
                    }

                    mesh.MorphTargets = targets;
                    mesh.MorphWeights = source.MorphWeights != null
                        ? (float[])source.MorphWeights.Clone()
                        : new float[targets.Count];
                    mesh.MorphRestWeights = source.MorphRestWeights != null
                        ? (float[])source.MorphRestWeights.Clone()
                        : (float[])mesh.MorphWeights.Clone();
                    mesh.MorphBaseVertices = source.MorphBaseVertices != null
                        ? ConvertVertices(source.MorphBaseVertices, vertexCache)
                        : (VertexPositionColorNormalTextureTangentWeights[])mesh.Vertices.Clone();
                    mesh.MorphDirty = false;
                }

                if (source.InstanceTransforms != null)
                {
                    var transforms = new List<Matrix>(source.InstanceTransforms.Count);
                    foreach (System.Numerics.Matrix4x4 matrix in source.InstanceTransforms)
                        transforms.Add(RuntimeModel.ToXna(matrix));
                    mesh.InstanceTransforms = transforms;
                }

                if (source.VariantMappings != null)
                {
                    var mappings = new List<RuntimeVariantMapping>(source.VariantMappings.Count);
                    foreach (GltfVariantMapping mapping in source.VariantMappings)
                    {
                        if (mapping == null) continue;
                        mappings.Add(new RuntimeVariantMapping(
                            mapping.Material,
                            mapping.Variants ?? new List<int>()));
                    }

                    mesh.VariantMappings = mappings.Count > 0 ? mappings : null;
                }

                int runtimeMeshIndex = model.Meshes.Count;
                AttachSkinBones(mesh, source.SkinIndex, model, runtimeMeshIndex);

                if (source.MaterialIndex >= 0 && core.Materials != null &&
                    source.MaterialIndex < core.Materials.Count &&
                    core.Materials[source.MaterialIndex] != null)
                {
                    ApplyMaterial(mesh, core, core.Materials[source.MaterialIndex], imageTextures);
                }
                else
                {
                    mesh.BaseColorFactor = Vector4.One;
                    mesh.MetallicFactor = 0.1f;
                    mesh.RoughnessFactor = 0.5f;
                    mesh.EmissiveFactor = 0f;
                }

                mesh.TechniqueName = SelectTechnique(mesh);
                Log.Line($"  Mesh [{runtimeMeshIndex}] '{mesh.Name}': technique={mesh.TechniqueName} " +
                         $"bones={mesh.Bones.Count} alpha={mesh.AlphaMode} doubleSided={mesh.IsDoubleSided}");

                model.AddMesh(mesh);
            }
        }

        private static void AttachSkinBones(RuntimeMesh mesh, int skinIndex, RuntimeModel model,
            int runtimeMeshIndex)
        {
            mesh.Bones.Clear();

            if (skinIndex < 0 || model.Skins == null || skinIndex >= model.Skins.Count) return;

            RuntimeSkin skin = model.Skins[skinIndex];
            for (int j = 0; j < skin.JointIndices.Count; j++)
            {
                int jointNodeIndex = skin.JointIndices[j];
                if (jointNodeIndex < 0 || jointNodeIndex >= model.Nodes.Count) continue;

                mesh.Bones.Add(new RuntimeBone
                {
                    Name = model.Nodes[jointNodeIndex].Name ?? $"Bone_{j}",
                    NodeIndex = jointNodeIndex,
                    MeshIndex = runtimeMeshIndex,
                    BoneIndexInMesh = j,
                    InverseBindMatrix = j < skin.InverseBindMatrices.Count
                        ? skin.InverseBindMatrices[j]
                        : Matrix.Identity,
                    Node = model.Nodes[jointNodeIndex]
                });
            }

            Log.Line($"  Attached {mesh.Bones.Count} bones to mesh {runtimeMeshIndex}");
        }

        private static void CreateAnimations(GltfModel core, RuntimeModel model)
        {
            if (core.Animations == null) return;

            foreach (GltfAnimation source in core.Animations)
            {
                if (source == null) continue;
                model.AddAnimation(new RuntimeAnimation(source));
            }

            if (model.Animations.Count > 0)
            {
                Log.Line($"[animations] {model.Animations.Count} clip(s): " +
                         $"{string.Join(", ", model.Animations.ConvertAll(a => a.Name))}");
            }
        }

        private static void CreateLights(GltfModel core, RuntimeModel model)
        {
            if (core.Lights == null) return;

            foreach (GltfLight source in core.Lights)
            {
                if (source == null) continue;

                var light = new RuntimeLight
                {
                    Name = source.Name,
                    Type = source.Type switch
                    {
                        GltfLightType.Directional => RuntimeLightType.Directional,
                        GltfLightType.Spot => RuntimeLightType.Spot,
                        _ => RuntimeLightType.Point
                    },
                    Color = RuntimeModel.ToXna(source.Color),
                    Intensity = source.Intensity,
                    Range = source.Range,
                    InnerConeAngle = source.InnerConeAngle,
                    OuterConeAngle = source.OuterConeAngle,
                    SourceLightIndex = source.SourceLightIndex,
                    Node = source.NodeIndex >= 0 && source.NodeIndex < model.Nodes.Count
                        ? model.Nodes[source.NodeIndex]
                        : null
                };

                model.AddLight(light);
            }

            if (model.Lights.Count > 0)
            {
                Log.Line($"[lights] {model.Lights.Count} punctual light(s), exposure {model.LightExposure:F4}");
            }
        }

        private static void CreateVariants(GltfModel core, RuntimeModel model)
        {
            if (core.VariantNames == null) return;

            for (int i = 0; i < core.VariantNames.Count; i++)
                model.AddVariant(core.VariantNames[i] ?? $"Variant {i}");
        }

        private static void AnalyzeModelRequirements(GltfModel core, RuntimeModel model)
        {
            model.RecomputeRequirements();
        }

        // ---- material setup -----------------------------------------------------------------

        private static bool MaterialHasPbr(GltfModel core, GltfMaterial material)
        {
            var materials = core.Root?.Materials;
            if (materials == null || material.MaterialIndex < 0 || material.MaterialIndex >= materials.Count)
                return true;

            return materials[material.MaterialIndex]?.PbrMetallicRoughness != null;
        }

        private static int UvSet(GltfTextureRef reference)
        {
            return Math.Min(1, reference?.UvSet ?? 0);
        }

        private static RuntimeMesh.TextureUvTransform UvTransform(GltfTextureRef reference)
        {
            if (reference == null) return RuntimeMesh.TextureUvTransform.Identity;

            return new RuntimeMesh.TextureUvTransform
            {
                Offset = RuntimeModel.ToXna(reference.UvTransform.Offset),
                Scale = RuntimeModel.ToXna(reference.UvTransform.Scale),
                Rotation = reference.UvTransform.Rotation
            };
        }

        private static void ApplyMaterial(RuntimeMesh mesh, GltfModel core, GltfMaterial material,
            Dictionary<int, Texture2D> imageTextures)
        {
            mesh.MaterialIndex = material.MaterialIndex;

            foreach (Texture2D owned in mesh.OwnedTextures)
                if (owned != null && !owned.IsDisposed) owned.Dispose();
            mesh.OwnedTextures.Clear();
            mesh.ResetMaterialState();

            mesh.BaseColorFactor = Vector4.One;
            mesh.MetallicFactor = 0.1f;
            mesh.RoughnessFactor = 0.5f;
            mesh.EmissiveFactor = 0f;

            // Core maps.
            mesh.BaseColorTexture = ResolveTexture(core, material.BaseColorTexture, imageTextures);
            mesh.NormalTexture = ResolveTexture(core, material.NormalTexture, imageTextures);
            mesh.MetallicRoughnessTexture = ResolveTexture(core, material.MetallicRoughnessTexture, imageTextures);
            mesh.EmissiveTexture = ResolveTexture(core, material.EmissiveTexture, imageTextures);
            mesh.OcclusionTexture = ResolveTexture(core, material.OcclusionTexture, imageTextures);

            // KHR_materials_pbrSpecularGlossiness maps.
            if (material.SpecGlossDiffuseTexture != null)
                mesh.BaseColorTexture = ResolveTexture(core, material.SpecGlossDiffuseTexture, imageTextures);
            mesh.SpecGlossTexture = ResolveTexture(core, material.SpecGlossTexture, imageTextures);

            // KHR_materials_specular maps.
            mesh.SpecularTexture = ResolveTexture(core, material.SpecularColorTexture, imageTextures);
            mesh.SpecularWeightTexture = ResolveTexture(core, material.SpecularWeightTexture, imageTextures);

            // KHR_materials_iridescence.
            mesh.IridescenceFactor = material.IridescenceFactor;
            mesh.IridescenceIor = material.IridescenceIor;
            mesh.IridescenceThicknessMinimum = material.IridescenceThicknessMinimum;
            mesh.IridescenceThicknessMaximum = material.IridescenceThicknessMaximum;

            GltfTextureRef iridescenceColor = material.IridescenceTexture;
            GltfTextureRef iridescenceThickness = material.IridescenceThicknessTexture;
            bool sameIridescenceImage = iridescenceColor != null && iridescenceThickness != null &&
                                        iridescenceColor.TextureIndex == iridescenceThickness.TextureIndex;
            mesh.IridescenceTextureRoleColor = iridescenceColor != null &&
                (iridescenceThickness == null || sameIridescenceImage);
            mesh.IridescenceTextureRoleThickness = iridescenceThickness != null &&
                (iridescenceColor == null || sameIridescenceImage);
            GltfTextureRef iridescenceMap = iridescenceColor ?? iridescenceThickness;
            mesh.IridescenceTexture = ResolveTexture(core, iridescenceMap, imageTextures);

            // KHR_materials_sheen.
            mesh.SheenColor = RuntimeModel.ToXna(material.SheenColor);
            mesh.SheenRoughnessFactor = material.SheenRoughnessFactor;
            mesh.SheenColorTexture = ResolveTexture(core, material.SheenColorTexture, imageTextures);
            mesh.SheenRoughnessTexture = ResolveTexture(core, material.SheenRoughnessTexture, imageTextures);

            // KHR_materials_clearcoat.
            mesh.ClearcoatFactor = material.ClearcoatFactor;
            mesh.ClearcoatRoughnessFactor = material.ClearcoatRoughnessFactor;
            mesh.ClearcoatTexture = ResolveTexture(core, material.ClearcoatTexture, imageTextures);
            mesh.ClearcoatRoughnessTexture = ResolveTexture(core, material.ClearcoatRoughnessTexture, imageTextures);
            mesh.ClearcoatNormalTexture = ResolveTexture(core, material.ClearcoatNormalTexture, imageTextures);

            // PBR factors. A material without pbrMetallicRoughness keeps the loader defaults.
            if (MaterialHasPbr(core, material))
            {
                mesh.BaseColorFactor = RuntimeModel.ToXna(material.BaseColorFactor);
                mesh.MetallicFactor = material.MetallicFactor;
                mesh.RoughnessFactor = material.RoughnessFactor;
                mesh.HasPbrFactorOverride =
                    mesh.MetallicFactor != 1f || mesh.RoughnessFactor != 1f;
            }

            mesh.EmissiveFactor = material.EmissiveFactor;
            mesh.EmissiveColor = RuntimeModel.ToXna(material.EmissiveColor);

            mesh.MaterialName = material.Name;
            mesh.AlphaMode = material.AlphaMode ?? "OPAQUE";
            mesh.AlphaCutoff = material.AlphaCutoff;
            mesh.IsDoubleSided = material.IsDoubleSided;

            // KHR_materials_transmission, volume and dispersion.
            mesh.TransmissionFactor = material.TransmissionFactor;
            mesh.TransmissionIor = material.TransmissionIor;
            mesh.Dispersion = material.Dispersion;
            mesh.Thickness = material.Thickness;
            mesh.AttenuationColor = RuntimeModel.ToXna(material.AttenuationColor);
            mesh.AttenuationDistance = material.AttenuationDistance;
            mesh.MultiscatterColor = RuntimeModel.ToXna(material.MultiscatterColor);
            mesh.ThicknessTexture = ResolveTexture(core, material.ThicknessTexture, imageTextures);

            // KHR_materials_diffuse_transmission.
            mesh.DiffuseTransmissionFactor = material.DiffuseTransmissionFactor;
            mesh.DiffuseTransmissionColor = RuntimeModel.ToXna(material.DiffuseTransmissionColor);
            mesh.DiffuseTransmissionFactorTexture =
                ResolveTexture(core, material.DiffuseTransmissionFactorTexture, imageTextures);
            mesh.DiffuseTransmissionColorTexture =
                ResolveTexture(core, material.DiffuseTransmissionColorTexture, imageTextures);

            // KHR_materials_transmission's mask.
            mesh.TransmissionTexture = ResolveTexture(core, material.TransmissionTexture, imageTextures);

            // KHR_materials_ior and KHR_materials_specular.
            mesh.DielectricSpecular = RuntimeModel.ToXna(material.DielectricSpecular);
            mesh.SpecularWeight = material.SpecularWeight;

            // Per-map UV sets and transforms.
            GltfTextureRef baseInfo = material.BaseColorTexture;
            GltfTextureRef metalRoughInfo = material.MetallicRoughnessTexture;

            if (material.SpecGlossActive)
            {
                if (material.SpecGlossDiffuseTexture != null)
                    baseInfo = material.SpecGlossDiffuseTexture;
                metalRoughInfo = material.SpecGlossDiffuseTexture ?? material.SpecGlossTexture;
            }

            GltfTextureRef normalInfo = material.NormalTexture;
            GltfTextureRef emissiveInfo = material.EmissiveTexture;
            GltfTextureRef occlusionInfo = material.OcclusionTexture;
            GltfTextureRef specularInfo = material.SpecularColorTexture ?? material.SpecularWeightTexture;
            GltfTextureRef clearcoatUvInfo = material.ClearcoatTexture ?? material.ClearcoatRoughnessTexture;
            GltfTextureRef sheenUvInfo = material.SheenColorTexture ?? material.SheenRoughnessTexture;
            GltfTextureRef diffuseTransmissionUvInfo =
                material.DiffuseTransmissionColorTexture ?? material.DiffuseTransmissionFactorTexture;

            mesh.BaseColorUvSet = UvSet(baseInfo);
            mesh.NormalUvSet = UvSet(normalInfo);
            mesh.MetalRoughUvSet = UvSet(metalRoughInfo);
            mesh.EmissiveUvSet = UvSet(emissiveInfo);
            mesh.OcclusionUvSet = UvSet(occlusionInfo);
            mesh.SpecularUvSet = UvSet(specularInfo);
            mesh.ClearcoatUvSet = UvSet(clearcoatUvInfo);
            mesh.ClearcoatNormalUvSet = UvSet(material.ClearcoatNormalTexture);
            mesh.SheenUvSet = UvSet(sheenUvInfo);
            mesh.IridescenceUvSet = UvSet(iridescenceMap);
            mesh.TransmissionUvSet = UvSet(material.TransmissionTexture);
            mesh.ThicknessUvSet = UvSet(material.ThicknessTexture);
            mesh.DiffuseTransmissionUvSet = UvSet(diffuseTransmissionUvInfo);

            mesh.BaseColorUv = UvTransform(baseInfo);
            mesh.NormalUv = UvTransform(normalInfo);
            mesh.MetalRoughUv = UvTransform(metalRoughInfo);
            mesh.EmissiveUv = UvTransform(emissiveInfo);
            mesh.OcclusionUv = UvTransform(occlusionInfo);

            ConvertSpecGlossToMetalRough(mesh, material.SpecGlossActive,
                material.SpecGlossDiffuseTexture, material.SpecGlossTexture,
                RuntimeModel.ToXna(material.SpecGlossDiffuseFactor),
                RuntimeModel.ToXna(material.SpecGlossSpecularFactor),
                material.SpecGlossGlossiness);

            PackOcclusionIntoMetalRough(mesh, occlusionInfo);
            mesh.SpecularUv = UvTransform(specularInfo);
            ComposeSpecularMaps(mesh, material.SpecularColorTexture, material.SpecularWeightTexture);

            mesh.ClearcoatUv = UvTransform(clearcoatUvInfo);
            mesh.ClearcoatNormalUv = UvTransform(material.ClearcoatNormalTexture);
            ComposeClearcoatMaps(mesh, material.ClearcoatTexture,
                material.ClearcoatRoughnessTexture, material.ClearcoatNormalTexture);

            mesh.SheenUv = UvTransform(sheenUvInfo);
            ComposeSheenMaps(mesh, material.SheenColorTexture, material.SheenRoughnessTexture);

            mesh.DiffuseTransmissionUv = UvTransform(diffuseTransmissionUvInfo);
            ComposeDiffuseTransmissionMaps(mesh, material.DiffuseTransmissionColorTexture,
                material.DiffuseTransmissionFactorTexture);

            mesh.AnisotropyStrength = material.AnisotropyStrength;
            mesh.AnisotropyRotation = material.AnisotropyRotation;
            mesh.AnisotropyTexture = ResolveTexture(core, material.AnisotropyTexture, imageTextures);
            mesh.AnisotropyUvSet = UvSet(material.AnisotropyTexture);
            mesh.AnisotropyUv = UvTransform(material.AnisotropyTexture);

            mesh.IridescenceUv = UvTransform(iridescenceMap);
            mesh.TransmissionUv = UvTransform(material.TransmissionTexture);
            mesh.ThicknessUv = UvTransform(material.ThicknessTexture);
            ComposeTransmissionMaps(mesh, material.TransmissionTexture, material.ThicknessTexture);

            mesh.HasSpecularDescriptor = material.HasSpecularDescriptor;
            mesh.IsUnlit = material.IsUnlit;

            mesh.WrapS = material.WrapS;
            mesh.WrapT = material.WrapT;
            mesh.MagFilter = material.MagFilter;
            mesh.MinFilter = material.MinFilter;
        }

        private static void ComposeTransmissionMaps(RuntimeMesh mesh,
            GltfTextureRef maskInfo, GltfTextureRef thicknessInfo)
        {
            Texture2D maskTexture = mesh.TransmissionTexture;
            Texture2D thicknessTexture = mesh.ThicknessTexture;

            mesh.HasTransmissionMaskChannel = maskTexture != null;
            mesh.HasThicknessChannel = thicknessTexture != null;

            if (maskTexture == null && thicknessTexture == null)
            {
                mesh.TransmissionTexture = null;
                return;
            }

            if (maskTexture == null || thicknessTexture == null)
            {
                mesh.TransmissionTexture = maskTexture ?? thicknessTexture;
                if (maskTexture == null)
                {
                    mesh.TransmissionUvSet = mesh.ThicknessUvSet;
                    mesh.TransmissionUv = mesh.ThicknessUv;
                }
                return;
            }

            if (mesh.TransmissionUvSet != mesh.ThicknessUvSet)
            {
                Log.Line(
                    $"    KHR_materials_transmission: mask on TEXCOORD_{mesh.TransmissionUvSet}, " +
                    $"thickness on TEXCOORD_{mesh.ThicknessUvSet} - composed into the mask's UV space anyway");
            }

            Texture2D baseTexture = maskTexture;
            Texture2D otherTexture = thicknessTexture;
            RuntimeMesh.TextureUvTransform baseTransform = mesh.TransmissionUv;
            RuntimeMesh.TextureUvTransform otherTransform = mesh.ThicknessUv;
            int width = baseTexture.Width;
            int height = baseTexture.Height;

            Color[] result = ResampleIntoBase(baseTexture, baseTransform, otherTexture,
                otherTransform, 1, (mask, thickness) => new Color(mask.R, thickness, (byte)0, (byte)255));

            Texture2D composed = UploadComposed(mesh, baseTexture, result);
            mesh.TransmissionTexture = composed;
            Log.Line(
                $"    KHR_materials_transmission maps composed ({width}x{height}, " +
                $"mask R {maskTexture.Width}x{maskTexture.Height}, thickness G from " +
                $"{thicknessTexture.Width}x{thicknessTexture.Height}, G {ChannelRange(result, 1)})");
        }

        private static void ComposeSpecularMaps(RuntimeMesh mesh,
            GltfTextureRef colorInfo, GltfTextureRef weightInfo)
        {
            Texture2D colorTexture = mesh.SpecularTexture;
            Texture2D weightTexture = mesh.SpecularWeightTexture;

            mesh.SpecularColorChannel = colorTexture != null;
            mesh.SpecularAlphaChannel = weightTexture != null;
            mesh.SpecularWeightTexture = null;

            if (colorTexture == null)
            {
                mesh.SpecularTexture = weightTexture;
                return;
            }

            if (weightTexture == null) return;
            if (ReferenceEquals(colorTexture, weightTexture)) return;

            if (colorInfo != null && weightInfo != null &&
                UvSet(colorInfo) != UvSet(weightInfo))
            {
                Log.Line(
                    $"    KHR_materials_specular: colour map on TEXCOORD_{UvSet(colorInfo)}, " +
                    $"weight map on TEXCOORD_{UvSet(weightInfo)} - composed into the colour's UV space anyway");
            }

            RuntimeMesh.TextureUvTransform baseTransform = mesh.SpecularUv;
            RuntimeMesh.TextureUvTransform otherTransform = UvTransform(weightInfo);

            int width = colorTexture.Width;
            int height = colorTexture.Height;
            Color[] result = ResampleIntoBase(colorTexture, baseTransform, weightTexture,
                otherTransform, 3, (colour, weight) => new Color(colour.R, colour.G, colour.B, weight));

            Texture2D composed = UploadComposed(mesh, colorTexture, result);
            mesh.SpecularTexture = composed;
            Log.Line(
                $"    KHR_materials_specular maps composed ({width}x{height}, " +
                $"colour from {colorTexture.Width}x{colorTexture.Height}, weight A from " +
                $"{weightTexture.Width}x{weightTexture.Height}, A {ChannelRange(result, 3)})");
        }

        private static void ComposeSheenMaps(RuntimeMesh mesh,
            GltfTextureRef colorInfo, GltfTextureRef roughnessInfo)
        {
            Texture2D colorTexture = mesh.SheenColorTexture;
            Texture2D roughnessTexture = mesh.SheenRoughnessTexture;

            mesh.SheenColorChannel = colorTexture != null;
            mesh.SheenRoughnessChannel = roughnessTexture != null;

            if (colorTexture == null && roughnessTexture == null)
            {
                mesh.SheenColorTexture = null;
                return;
            }

            if (colorTexture == null || roughnessTexture == null)
            {
                mesh.SheenColorTexture = colorTexture ?? roughnessTexture;
                mesh.SheenRoughnessTexture = null;
                return;
            }

            if (ReferenceEquals(colorTexture, roughnessTexture))
            {
                mesh.SheenRoughnessTexture = null;
                return;
            }

            if (colorInfo != null && roughnessInfo != null &&
                UvSet(colorInfo) != UvSet(roughnessInfo))
            {
                Log.Line(
                    $"    KHR_materials_sheen: colour map on TEXCOORD_{UvSet(colorInfo)}, " +
                    $"roughness map on TEXCOORD_{UvSet(roughnessInfo)} - composed into the colour's UV space anyway");
            }

            Texture2D baseTexture = colorTexture;
            Texture2D otherTexture = roughnessTexture;
            RuntimeMesh.TextureUvTransform baseTransform = mesh.SheenUv;
            RuntimeMesh.TextureUvTransform otherTransform = UvTransform(roughnessInfo);
            int width = baseTexture.Width;
            int height = baseTexture.Height;

            Color[] result = ResampleIntoBase(baseTexture, baseTransform, otherTexture,
                otherTransform, 3, (colour, roughness) => new Color(colour.R, colour.G, colour.B, roughness));

            Texture2D composed = UploadComposed(mesh, baseTexture, result);
            mesh.SheenColorTexture = composed;
            mesh.SheenRoughnessTexture = null;
            Log.Line(
                $"    KHR_materials_sheen maps composed ({width}x{height}, A {ChannelRange(result, 3)})");
        }

        private static void ComposeDiffuseTransmissionMaps(RuntimeMesh mesh,
            GltfTextureRef colorInfo, GltfTextureRef factorInfo)
        {
            Texture2D colorTexture = mesh.DiffuseTransmissionColorTexture;
            Texture2D factorTexture = mesh.DiffuseTransmissionFactorTexture;

            mesh.DiffuseTransmissionColorChannel = colorTexture != null;
            mesh.DiffuseTransmissionFactorChannel = factorTexture != null;

            if (colorTexture == null && factorTexture == null)
            {
                mesh.DiffuseTransmissionColorTexture = null;
                return;
            }

            if (colorTexture == null || factorTexture == null)
            {
                mesh.DiffuseTransmissionColorTexture = colorTexture ?? factorTexture;
                mesh.DiffuseTransmissionFactorTexture = null;
                return;
            }

            if (colorInfo != null && factorInfo != null &&
                UvSet(colorInfo) != UvSet(factorInfo))
            {
                Log.Line(
                    $"    KHR_materials_diffuse_transmission: colour map on TEXCOORD_{UvSet(colorInfo)}, " +
                    $"factor map on TEXCOORD_{UvSet(factorInfo)} - composed into the colour's UV space anyway");
            }

            Texture2D baseTexture = colorTexture;
            Texture2D otherTexture = factorTexture;
            RuntimeMesh.TextureUvTransform baseTransform = mesh.DiffuseTransmissionUv;
            RuntimeMesh.TextureUvTransform otherTransform = UvTransform(factorInfo);
            int width = baseTexture.Width;
            int height = baseTexture.Height;

            Color[] result = ResampleIntoBase(baseTexture, baseTransform, otherTexture,
                otherTransform, 3, (colour, factor) => new Color(colour.R, colour.G, colour.B, factor));

            Texture2D composed = UploadComposed(mesh, baseTexture, result);
            mesh.DiffuseTransmissionColorTexture = composed;
            mesh.DiffuseTransmissionFactorTexture = null;
            Log.Line(
                $"    KHR_materials_diffuse_transmission maps composed ({width}x{height}, " +
                $"A {ChannelRange(result, 3)})");
        }

        private static void ComposeClearcoatMaps(RuntimeMesh mesh,
            GltfTextureRef factorInfo, GltfTextureRef roughnessInfo, GltfTextureRef normalInfo)
        {
            Texture2D factorTexture = mesh.ClearcoatTexture;
            Texture2D roughnessTexture = mesh.ClearcoatRoughnessTexture;
            Texture2D normalTexture = mesh.ClearcoatNormalTexture;

            mesh.ClearcoatFactorChannel = factorTexture != null;
            mesh.ClearcoatRoughnessChannel = roughnessTexture != null;

            if (factorTexture == null && roughnessTexture == null && normalTexture == null)
            {
                mesh.ClearcoatTexture = null;
                return;
            }

            if (normalTexture == null)
            {
                if (factorTexture == null || roughnessTexture == null)
                {
                    mesh.ClearcoatTexture = factorTexture ?? roughnessTexture;
                    mesh.ClearcoatRoughnessTexture = null;
                    return;
                }

                if (ReferenceEquals(factorTexture, roughnessTexture))
                {
                    mesh.ClearcoatRoughnessTexture = null;
                    return;
                }
            }

            if (factorInfo != null && roughnessInfo != null &&
                UvSet(factorInfo) != UvSet(roughnessInfo))
            {
                Log.Line(
                    $"    KHR_materials_clearcoat: factor map on TEXCOORD_{UvSet(factorInfo)}, " +
                    $"roughness map on TEXCOORD_{UvSet(roughnessInfo)} - composed into the base's UV space anyway");
            }

            bool baseIsFactor = factorTexture != null;
            bool baseIsRoughness = !baseIsFactor && roughnessTexture != null;
            bool baseIsNormal = !baseIsFactor && !baseIsRoughness;

            int baseUvSet = baseIsFactor ? UvSet(factorInfo)
                : baseIsRoughness ? UvSet(roughnessInfo)
                : UvSet(normalInfo);

            if (normalInfo != null && !baseIsNormal && UvSet(normalInfo) != baseUvSet)
            {
                Log.Line(
                    $"    KHR_materials_clearcoat: normal map on TEXCOORD_{UvSet(normalInfo)}, " +
                    $"coat maps on TEXCOORD_{baseUvSet} - normal XY composed into the coat map's UV space anyway");
            }

            Texture2D baseTexture = baseIsFactor ? factorTexture
                : baseIsRoughness ? roughnessTexture
                : normalTexture;
            RuntimeMesh.TextureUvTransform baseTransform = baseIsNormal ? mesh.ClearcoatNormalUv : mesh.ClearcoatUv;
            if (baseIsNormal)
            {
                mesh.ClearcoatUvSet = mesh.ClearcoatNormalUvSet;
                mesh.ClearcoatUv = mesh.ClearcoatNormalUv;
                baseTransform = mesh.ClearcoatUv;
            }

            RuntimeMesh.TextureUvTransform roughnessTransform = UvTransform(roughnessInfo);
            RuntimeMesh.TextureUvTransform normalTransform = UvTransform(normalInfo);

            int width = baseTexture.Width;
            int height = baseTexture.Height;
            var baseData = new Color[width * height];
            baseTexture.GetData(baseData);

            Color[] roughnessData = null;
            if (roughnessTexture != null && !baseIsRoughness)
            {
                roughnessData = new Color[roughnessTexture.Width * roughnessTexture.Height];
                roughnessTexture.GetData(roughnessData);
            }

            Color[] normalData = null;
            if (normalTexture != null && !baseIsNormal)
            {
                normalData = new Color[normalTexture.Width * normalTexture.Height];
                normalTexture.GetData(normalData);
            }

            var result = new Color[baseData.Length];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    var baseUv = new Vector2((x + 0.5f) / width, (y + 0.5f) / height);

                    byte factor = baseIsFactor ? baseData[index].R : (byte)255;

                    byte roughness = 255;
                    if (roughnessTexture != null)
                    {
                        roughness = baseIsRoughness
                            ? baseData[index].G
                            : SampleBilinear(roughnessData, roughnessTexture.Width,
                                roughnessTexture.Height,
                                TransformUv(InvertTransform(baseUv, baseTransform), roughnessTransform), 1);
                    }

                    byte normalX = 128;
                    byte normalY = 128;
                    if (normalTexture != null)
                    {
                        if (baseIsNormal)
                        {
                            normalX = baseData[index].R;
                            normalY = baseData[index].G;
                        }
                        else
                        {
                            Vector2 normalUv = TransformUv(
                                InvertTransform(baseUv, baseTransform), normalTransform);
                            normalX = SampleBilinear(normalData, normalTexture.Width,
                                normalTexture.Height, normalUv, 0);
                            normalY = SampleBilinear(normalData, normalTexture.Width,
                                normalTexture.Height, normalUv, 1);
                        }
                    }

                    result[index] = new Color(factor, roughness, normalX, normalY);
                }
            }

            var composed = new Texture2D(baseTexture.GraphicsDevice, width, height);
            composed.SetData(result);
            mesh.OwnedTextures.Add(composed);
            mesh.ClearcoatTexture = composed;
            mesh.ClearcoatRoughnessTexture = null;
            Log.Line(
                $"    KHR_materials_clearcoat maps composed ({width}x{height}, " +
                $"G {ChannelRange(result, 1)}, B {ChannelRange(result, 2)})");
        }

        private delegate Color ChannelPacker(Color baseTexel, byte otherValue);

        private static Color[] ResampleIntoBase(Texture2D baseTexture,
            RuntimeMesh.TextureUvTransform baseTransform, Texture2D otherTexture,
            RuntimeMesh.TextureUvTransform otherTransform, int otherChannel, ChannelPacker pack)
        {
            int width = baseTexture.Width;
            int height = baseTexture.Height;

            var baseData = new Color[width * height];
            baseTexture.GetData(baseData);

            var otherData = new Color[otherTexture.Width * otherTexture.Height];
            otherTexture.GetData(otherData);

            var result = new Color[baseData.Length];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    var baseUv = new Vector2((x + 0.5f) / width, (y + 0.5f) / height);
                    Vector2 otherUv = TransformUv(InvertTransform(baseUv, baseTransform), otherTransform);
                    byte value = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height,
                        otherUv, otherChannel);
                    result[index] = pack(baseData[index], value);
                }
            }

            return result;
        }

        private static Texture2D UploadComposed(RuntimeMesh mesh, Texture2D like, Color[] pixels)
        {
            var composed = new Texture2D(like.GraphicsDevice, like.Width, like.Height);
            composed.SetData(pixels);
            mesh.OwnedTextures.Add(composed);
            return composed;
        }

        private static Vector2 InvertTransform(Vector2 uv, RuntimeMesh.TextureUvTransform transform)
        {
            var moved = new Vector2(uv.X - transform.Offset.X, uv.Y - transform.Offset.Y);
            float c = (float)Math.Cos(transform.Rotation);
            float s = (float)Math.Sin(transform.Rotation);
            var unrotated = new Vector2(c * moved.X - s * moved.Y, s * moved.X + c * moved.Y);
            float scaleX = Math.Abs(transform.Scale.X) < 1e-5f ? 1f : transform.Scale.X;
            float scaleY = Math.Abs(transform.Scale.Y) < 1e-5f ? 1f : transform.Scale.Y;
            return new Vector2(unrotated.X / scaleX, unrotated.Y / scaleY);
        }

        private static void PackOcclusionIntoMetalRough(RuntimeMesh mesh, GltfTextureRef occlusionInfo)
        {
            Texture2D occlusion = mesh.OcclusionTexture;
            if (occlusionInfo == null || occlusion == null)
            {
                mesh.HasOcclusion = false;
                return;
            }

            Texture2D metalRough = mesh.MetallicRoughnessTexture;
            bool sameImage = metalRough != null && ReferenceEquals(metalRough, occlusion);
            bool sameMapping = mesh.OcclusionUvSet == mesh.MetalRoughUvSet &&
                               SameTransform(mesh.OcclusionUv, mesh.MetalRoughUv);

            if (sameImage && sameMapping)
            {
                mesh.HasOcclusion = true;
                return;
            }

            if (metalRough != null && mesh.OcclusionUvSet != mesh.MetalRoughUvSet)
            {
                Log.Line(
                    $"    occlusionTexture is on TEXCOORD_{mesh.OcclusionUvSet} and metal/rough on " +
                    $"TEXCOORD_{mesh.MetalRoughUvSet}: folded into the metal/rough UV space anyway");
            }

            var occlusionData = new Color[occlusion.Width * occlusion.Height];
            occlusion.GetData(occlusionData);

            if (metalRough == null)
            {
                byte roughness = (byte)MathHelper.Clamp(mesh.RoughnessFactor * 255f, 0f, 255f);
                byte metalness = (byte)MathHelper.Clamp(mesh.MetallicFactor * 255f, 0f, 255f);
                var packed = new Color[occlusionData.Length];
                for (int i = 0; i < packed.Length; i++)
                    packed[i] = new Color(occlusionData[i].R, roughness, metalness, (byte)255);

                var texture = new Texture2D(occlusion.GraphicsDevice, occlusion.Width, occlusion.Height);
                texture.SetData(packed);
                mesh.OwnedTextures.Add(texture);
                mesh.MetallicRoughnessTexture = texture;
                mesh.RoughnessFactor = 1f;
                mesh.MetallicFactor = 1f;
                mesh.HasOcclusion = true;
                mesh.MetalRoughUvSet = mesh.OcclusionUvSet;
                mesh.MetalRoughUv = mesh.OcclusionUv;

                Log.Line(
                    $"    occlusion folded into a new metal/rough map ({occlusion.Width}x{occlusion.Height}), " +
                    $"factors baked as G={roughness} B={metalness}");
                return;
            }

            int width = metalRough.Width;
            int height = metalRough.Height;
            var metalRoughData = new Color[width * height];
            metalRough.GetData(metalRoughData);

            var result = new Color[metalRoughData.Length];
            byte minAo = 255, maxAo = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    var baseUv = new Vector2((x + 0.5f) / width, (y + 0.5f) / height);
                    Vector2 occlUv = TransformUv(InvertTransform(baseUv, mesh.MetalRoughUv), mesh.OcclusionUv);
                    byte ao = SampleBilinear(occlusionData, occlusion.Width, occlusion.Height, occlUv);
                    if (ao < minAo) minAo = ao;
                    if (ao > maxAo) maxAo = ao;
                    result[index] = new Color(ao, metalRoughData[index].G, metalRoughData[index].B, (byte)255);
                }
            }

            var packedTexture = new Texture2D(metalRough.GraphicsDevice, width, height);
            packedTexture.SetData(result);
            mesh.OwnedTextures.Add(packedTexture);
            mesh.MetallicRoughnessTexture = packedTexture;
            mesh.HasOcclusion = true;
            Log.Line(
                $"    occlusion folded into metal/rough R ({width}x{height}, AO {minAo}..{maxAo})");
        }

        private static bool SameTransform(RuntimeMesh.TextureUvTransform a, RuntimeMesh.TextureUvTransform b)
            => Math.Abs(a.Offset.X - b.Offset.X) < 1e-5f &&
               Math.Abs(a.Offset.Y - b.Offset.Y) < 1e-5f &&
               Math.Abs(a.Scale.X - b.Scale.X) < 1e-5f &&
               Math.Abs(a.Scale.Y - b.Scale.Y) < 1e-5f &&
               Math.Abs(a.Rotation - b.Rotation) < 1e-5f;

        private static Vector2 TransformUv(Vector2 uv, RuntimeMesh.TextureUvTransform transform)
        {
            var scaled = new Vector2(uv.X * transform.Scale.X, uv.Y * transform.Scale.Y);
            float c = (float)Math.Cos(transform.Rotation);
            float s = (float)Math.Sin(transform.Rotation);
            var rotated = new Vector2(scaled.X * c + scaled.Y * s, -scaled.X * s + scaled.Y * c);
            Vector2 moved = rotated + transform.Offset;
            return new Vector2(MathHelper.Clamp(moved.X, 0f, 1f), MathHelper.Clamp(moved.Y, 0f, 1f));
        }

        private static byte SampleBilinear(Color[] data, int width, int height, Vector2 uv)
            => SampleBilinear(data, width, height, uv, 0);

        private static byte SampleBilinear(Color[] data, int width, int height, Vector2 uv, int channel)
        {
            float x = MathHelper.Clamp(uv.X, 0f, 1f) * (width - 1);
            float y = MathHelper.Clamp(uv.Y, 0f, 1f) * (height - 1);
            int x0 = (int)x, y0 = (int)y;
            int x1 = Math.Min(x0 + 1, width - 1);
            int y1 = Math.Min(y0 + 1, height - 1);
            float fx = x - x0, fy = y - y0;

            float top = MathHelper.Lerp(ChannelValue(data[y0 * width + x0], channel),
                                        ChannelValue(data[y0 * width + x1], channel), fx);
            float bottom = MathHelper.Lerp(ChannelValue(data[y1 * width + x0], channel),
                                           ChannelValue(data[y1 * width + x1], channel), fx);
            return (byte)MathHelper.Clamp(MathHelper.Lerp(top, bottom, fy), 0f, 255f);
        }

        private static string ChannelRange(Color[] pixels, int channel)
        {
            int min = 255, max = 0;
            foreach (Color pixel in pixels)
            {
                byte value = ChannelValue(pixel, channel);
                if (value < min) min = value;
                if (value > max) max = value;
            }
            return $"{min}..{max}";
        }

        private static byte ChannelValue(Color color, int channel)
        {
            switch (channel)
            {
                case 1: return color.G;
                case 2: return color.B;
                case 3: return color.A;
                default: return color.R;
            }
        }

        private static void ConvertSpecGlossToMetalRough(RuntimeMesh mesh, bool active,
            GltfTextureRef diffuseInfo, GltfTextureRef specGlossInfo,
            Vector4 diffuseFactor, Vector3 specularFactor, float glossinessFactor)
        {
            if (!active) return;

            Texture2D diffuseTexture = mesh.BaseColorTexture;
            Texture2D specGlossTexture = mesh.SpecGlossTexture;
            mesh.SpecGlossTexture = null;

            var diffuseRgb = new Vector3(diffuseFactor.X, diffuseFactor.Y, diffuseFactor.Z);

            if (diffuseTexture == null && specGlossTexture == null)
            {
                float uniformMetal = SolveMetallic(Luminance(diffuseRgb), Luminance(specularFactor),
                    1f - Math.Max(specularFactor.X, Math.Max(specularFactor.Y, specularFactor.Z)));
                Vector3 uniformBase = Vector3.Lerp(diffuseRgb, specularFactor, uniformMetal);

                mesh.BaseColorFactor = new Vector4(uniformBase, diffuseFactor.W);
                mesh.MetallicFactor = uniformMetal;
                mesh.RoughnessFactor = 1f - glossinessFactor;
                mesh.HasPbrFactorOverride = true;
                Log.Line(
                    $"    KHR_materials_pbrSpecularGlossiness (no maps) -> baseColor " +
                    $"{uniformBase} metallic {uniformMetal:F2} roughness {1f - glossinessFactor:F2}");
                return;
            }

            Texture2D baseTexture = diffuseTexture ?? specGlossTexture;
            bool baseIsDiffuse = diffuseTexture != null;
            Texture2D otherTexture = baseIsDiffuse ? specGlossTexture : diffuseTexture;
            RuntimeMesh.TextureUvTransform baseTransform = baseIsDiffuse
                ? UvTransform(diffuseInfo)
                : UvTransform(specGlossInfo);
            RuntimeMesh.TextureUvTransform otherTransform = baseIsDiffuse
                ? UvTransform(specGlossInfo)
                : UvTransform(diffuseInfo);

            int width = baseTexture.Width;
            int height = baseTexture.Height;
            var baseData = new Color[width * height];
            baseTexture.GetData(baseData);

            Color[] otherData = null;
            if (otherTexture != null)
            {
                otherData = new Color[otherTexture.Width * otherTexture.Height];
                otherTexture.GetData(otherData);
            }

            var baseOutput = new Color[baseData.Length];
            var metalRoughOutput = new Color[baseData.Length];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    var uv = new Vector2((x + 0.5f) / width, (y + 0.5f) / height);
                    Vector2 otherUv = otherData != null
                        ? TransformUv(InvertTransform(uv, baseTransform), otherTransform)
                        : uv;

                    byte diffuseR, diffuseG, diffuseB, diffuseA;
                    if (baseIsDiffuse)
                    {
                        Color texel = baseData[index];
                        diffuseR = texel.R;
                        diffuseG = texel.G;
                        diffuseB = texel.B;
                        diffuseA = texel.A;
                    }
                    else if (otherData != null)
                    {
                        diffuseR = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height, otherUv, 0);
                        diffuseG = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height, otherUv, 1);
                        diffuseB = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height, otherUv, 2);
                        diffuseA = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height, otherUv, 3);
                    }
                    else
                    {
                        diffuseR = 255;
                        diffuseG = 255;
                        diffuseB = 255;
                        diffuseA = 255;
                    }

                    byte specularR = 255, specularG = 255, specularB = 255, glossiness = 255;
                    if (baseIsDiffuse)
                    {
                        if (otherData != null)
                        {
                            specularR = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height, otherUv, 0);
                            specularG = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height, otherUv, 1);
                            specularB = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height, otherUv, 2);
                            glossiness = SampleBilinear(otherData, otherTexture.Width, otherTexture.Height, otherUv, 3);
                        }
                    }
                    else
                    {
                        Color texel = baseData[index];
                        specularR = texel.R;
                        specularG = texel.G;
                        specularB = texel.B;
                        glossiness = texel.A;
                    }

                    var diffuse = new Vector3(diffuseR / 255f, diffuseG / 255f, diffuseB / 255f) * diffuseRgb;
                    var specular = new Vector3(specularR / 255f, specularG / 255f, specularB / 255f) * specularFactor;
                    float gloss = glossiness / 255f * glossinessFactor;
                    float oneMinusSpecular = 1f - Math.Max(specular.X, Math.Max(specular.Y, specular.Z));
                    float metallic = SolveMetallic(Luminance(diffuse), Luminance(specular), oneMinusSpecular);
                    Vector3 baseColor = Vector3.Lerp(diffuse, specular, metallic);

                    baseOutput[index] = new Color(
                        ToByte255(baseColor.X), ToByte255(baseColor.Y), ToByte255(baseColor.Z),
                        ToByte255(diffuseA / 255f * diffuseFactor.W));
                    metalRoughOutput[index] = new Color(
                        (byte)255, ToByte255(1f - gloss), ToByte255(metallic), (byte)255);
                }
            }

            var baseComposed = new Texture2D(baseTexture.GraphicsDevice, width, height);
            baseComposed.SetData(baseOutput);
            mesh.OwnedTextures.Add(baseComposed);
            mesh.BaseColorTexture = baseComposed;

            var metalRoughComposed = new Texture2D(baseTexture.GraphicsDevice, width, height);
            metalRoughComposed.SetData(metalRoughOutput);
            mesh.OwnedTextures.Add(metalRoughComposed);
            mesh.MetallicRoughnessTexture = metalRoughComposed;

            mesh.BaseColorFactor = Vector4.One;
            mesh.MetallicFactor = 1f;
            mesh.RoughnessFactor = 1f;

            Log.Line(
                $"    KHR_materials_pbrSpecularGlossiness converted to baseColor + metal/rough " +
                $"({width}x{height} in the {(baseIsDiffuse ? "diffuse" : "specular-glossiness")} map's UV space)");
        }

        private static float SolveMetallic(float diffuseLuminance, float specularLuminance,
            float oneMinusSpecularStrength)
        {
            const float dielectricSpecular = 0.04f;
            if (specularLuminance < dielectricSpecular) return 0f;

            float a = dielectricSpecular;
            float b = diffuseLuminance * oneMinusSpecularStrength / (1f - a) +
                      specularLuminance - 2f * dielectricSpecular;
            float c = dielectricSpecular - specularLuminance;
            float discriminant = Math.Max(b * b - 4f * a * c, 0f);
            return MathHelper.Clamp((-b + (float)Math.Sqrt(discriminant)) / (2f * a), 0f, 1f);
        }

        private static float Luminance(Vector3 color) =>
            0.2126f * color.X + 0.7152f * color.Y + 0.0722f * color.Z;

        private static byte ToByte255(float value) =>
            (byte)MathHelper.Clamp(value * 255f + 0.5f, 0f, 255f);

        // ---- image replacement -------------------------------------------------------------

        // Decodes the image's new bytes, swaps the texture in the shared image table and
        // re-applies every material that names the image. The old texture is disposed when
        // nothing else in the model still points at it.
        private void ReloadImage(RuntimeModel model, GltfModel core,
            Dictionary<int, Texture2D> imageTextures, int imageIndex, GltfImage image)
        {
            if (image == null || image.Bytes == null || image.Bytes.Length == 0)
                throw new ArgumentException($"Image {imageIndex} has no encoded data.", nameof(image));

            // Acquire the texture for the new bytes from the shared pool (decoded once, or
            // reused when another model already holds the same bytes).
            Texture2D replacement = _pool.AcquireTexture(image.Bytes, image.MimeType ?? "image/png",
                image.Name ?? $"Image_{imageIndex}");

            imageTextures.TryGetValue(imageIndex, out Texture2D old);
            imageTextures[imageIndex] = replacement;
            model.AddTexture(imageIndex, replacement);

            foreach (int materialIndex in MaterialsUsingImage(core, imageIndex))
            {
                foreach (RuntimeMesh mesh in model.Meshes)
                {
                    if (mesh.MaterialIndex != materialIndex) continue;
                    ApplyMaterial(mesh, core, core.Materials[materialIndex], imageTextures);
                    mesh.TechniqueName = SelectTechnique(mesh);
                }
            }

            // Drop this model's use of the old texture. Other models keep theirs.
            if (old != null && !ReferenceEquals(old, replacement))
                _pool.ReleaseTexture(old);

            Log.Line($"[runtime] replaced image [{imageIndex}] '{replacement.Name}' ({replacement.Width}x{replacement.Height})");
        }

        // Material indices whose texture references resolve to this image.
        private static List<int> MaterialsUsingImage(GltfModel core, int imageIndex)
        {
            var result = new List<int>();
            if (core.Materials == null || core.Textures == null) return result;

            foreach (GltfMaterial material in core.Materials)
            {
                if (material == null) continue;

                bool uses = false;
                foreach (GltfTextureRef reference in EnumerateTextureRefs(material))
                {
                    if (reference == null || !reference.HasTexture) continue;
                    if (reference.TextureIndex < 0 || reference.TextureIndex >= core.Textures.Count) continue;
                    GltfTexture texture = core.Textures[reference.TextureIndex];
                    if (texture != null && texture.Source == imageIndex)
                    {
                        uses = true;
                        break;
                    }
                }

                if (uses) result.Add(material.MaterialIndex);
            }

            return result;
        }

        private static IEnumerable<GltfTextureRef> EnumerateTextureRefs(GltfMaterial m)
        {
            yield return m.BaseColorTexture;
            yield return m.NormalTexture;
            yield return m.MetallicRoughnessTexture;
            yield return m.EmissiveTexture;
            yield return m.OcclusionTexture;
            yield return m.SpecularColorTexture;
            yield return m.SpecularWeightTexture;
            yield return m.ClearcoatTexture;
            yield return m.ClearcoatRoughnessTexture;
            yield return m.ClearcoatNormalTexture;
            yield return m.SheenColorTexture;
            yield return m.SheenRoughnessTexture;
            yield return m.IridescenceTexture;
            yield return m.IridescenceThicknessTexture;
            yield return m.AnisotropyTexture;
            yield return m.TransmissionTexture;
            yield return m.ThicknessTexture;
            yield return m.DiffuseTransmissionColorTexture;
            yield return m.DiffuseTransmissionFactorTexture;
            yield return m.SpecGlossDiffuseTexture;
            yield return m.SpecGlossTexture;
        }

        // ---- technique selection ------------------------------------------------------------

        private static string SelectTechnique(RuntimeMesh mesh)
        {
            bool hasUv = mesh.HasTexCoord0 || mesh.HasTexCoord1;
            bool hasNormalMap = mesh.NormalTexture != null && hasUv;
            bool hasMetalRough = mesh.MetallicRoughnessTexture != null;
            bool hasBaseColor = mesh.BaseColorTexture != null;
            bool hasBones = mesh.Bones.Count > 0;

            if (hasBones)
                return hasNormalMap
                    ? "SkinnedColorBaseMetalRoughEmissiveNormalMap"
                    : "SkinnedColorBaseNormEmissive";

            if (mesh.IsUnlit)
                return hasBaseColor ? "ColorTextureDraw" : "VertexColorDraw";

            bool hasLitMaps = hasNormalMap || hasMetalRough ||
                              mesh.HasOcclusion ||
                              (mesh.EmissiveTexture != null && hasUv) ||
                              mesh.SpecularTexture != null ||
                              mesh.HasSpecularDescriptor || mesh.HasPbrFactorOverride;

            if (hasBaseColor && !hasLitMaps)
                return "ColorTextureDraw";

            if (!mesh.HasDeclaredNormals)
                return hasBaseColor ? "ColorTextureDraw" : "VertexColorDraw";

            return "ColorTextureLighting";
        }

        // ---- vertex conversion --------------------------------------------------------------

        private static VertexPositionColorNormalTextureTangentWeights[] ConvertVertices(
            GltfVertex[] source,
            ConditionalWeakTable<GltfVertex[], VertexPositionColorNormalTextureTangentWeights[]> cache)
        {
            if (source == null) return null;
            return cache.GetValue(source, ConvertVertexArray);
        }

        private static VertexPositionColorNormalTextureTangentWeights[] ConvertVertexArray(GltfVertex[] source)
        {
            var result = new VertexPositionColorNormalTextureTangentWeights[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                GltfVertex v = source[i];
                result[i] = new VertexPositionColorNormalTextureTangentWeights
                {
                    Position = new Vector3(v.Position.X, v.Position.Y, v.Position.Z),
                    Color = new Vector4(v.Color.X, v.Color.Y, v.Color.Z, v.Color.W),
                    TextureCoordinate = new Vector2(v.TextureCoordinate.X, v.TextureCoordinate.Y),
                    TextureCoordinateB = new Vector2(v.TextureCoordinateB.X, v.TextureCoordinateB.Y),
                    Normal = new Vector3(v.Normal.X, v.Normal.Y, v.Normal.Z),
                    Tangent = new Vector3(v.Tangent.X, v.Tangent.Y, v.Tangent.Z),
                    BiTangent = new Vector3(v.BiTangent.X, v.BiTangent.Y, v.BiTangent.Z),
                    BlendIndices = new Vector4(v.BlendIndices.X, v.BlendIndices.Y, v.BlendIndices.Z, v.BlendIndices.W),
                    BlendWeights = new Vector4(v.BlendWeights.X, v.BlendWeights.Y, v.BlendWeights.Z, v.BlendWeights.W)
                };
            }
            return result;
        }

        private static Vector3[] ConvertVectors(System.Numerics.Vector3[] source)
        {
            if (source == null) return null;

            var result = new Vector3[source.Length];
            for (int i = 0; i < source.Length; i++)
                result[i] = new Vector3(source[i].X, source[i].Y, source[i].Z);
            return result;
        }

        // Disposes the shared pool. Release or dispose every model built by this loader
        // first; the pool disposes whatever uses remain.
        public void Dispose()
        {
            _pool?.Dispose();
            _coreCache.Clear();
        }
    }
}
