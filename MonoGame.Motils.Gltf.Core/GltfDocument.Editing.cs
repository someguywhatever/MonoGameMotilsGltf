using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Matrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Core
{
    // Phase 1 editing foundation: duplication, deletion of common elements and safe
    // reordering with reference remapping.
    public sealed partial class GltfDocument
    {
        // ---- duplication ---------------------------------------------------------------------

        // Duplicates a node and its whole child hierarchy under the same parent, directly
        // after the source node. By default the copy shares meshes, materials, textures and
        // skins with the source. Morph weights, instance transforms, transform and
        // visibility are independent. When independentMesh is true each copied node that
        // has a mesh gets its own private mesh copy (like MakeUniqueMesh).
        // Animation channels are not copied: channels target specific nodes, so copying
        // them is an explicit operation.
        public GltfDocumentNode DuplicateNode(int nodeId, bool independentMesh = false, string name = null)
        {
            GltfDocumentNode source = FindNode(nodeId);
            if (source == null) throw new ArgumentException($"No node with id {nodeId}.", nameof(nodeId));

            GltfDocumentNode parent = source.Parent;
            GltfDocumentNode copy = CloneNodeTree(source, parent, independentMesh, name);

            if (parent != null)
            {
                int at = parent.ChildList.IndexOf(source);
                parent.ChildList.Insert(at + 1, copy);
            }
            else
            {
                int at = _sceneRoots.IndexOf(source);
                if (at >= 0) _sceneRoots.Insert(at + 1, copy);
                else _sceneRoots.Add(copy);
            }

            SyncFromDocument();
            return copy;
        }

        private GltfDocumentNode CloneNodeTree(GltfDocumentNode source, GltfDocumentNode parent,
            bool independentMesh, string rootName)
        {
            GltfNode data = CloneNodeData(source.Node);
            if (rootName != null) data.Name = rootName;

            var copy = new GltfDocumentNode
            {
                Id = NewId(),
                EditId = NewEditId(),
                Node = data,
                Parent = parent,
                IsSourceBacked = false,
                SourceNodeIndex = -1,
                MorphWeights = source.MorphWeights != null ? (float[])source.MorphWeights.Clone() : null,
                InstanceTransforms = source.InstanceTransforms != null ? new List<Matrix>(source.InstanceTransforms) : null
            };
            _nodes.Add(copy);

            if (source.Mesh != null)
            {
                if (independentMesh)
                {
                    GltfDocumentMesh meshCopy = CopyMeshInternal(source.Mesh, source.Mesh.Name);
                    _meshes.Add(meshCopy);
                    copy.Mesh = meshCopy;
                }
                else
                {
                    copy.Mesh = source.Mesh;
                }
            }

            foreach (GltfDocumentNode child in source.ChildList)
                copy.ChildList.Add(CloneNodeTree(child, copy, independentMesh, null));

            return copy;
        }

        private static GltfNode CloneNodeData(GltfNode source)
        {
            return new GltfNode
            {
                Name = source.Name,
                MeshIndex = source.MeshIndex,
                SkinIndex = source.SkinIndex,
                LocalTransform = source.LocalTransform,
                WorldTransform = source.WorldTransform,
                HasAuthoredMatrix = source.HasAuthoredMatrix,
                Translation = source.Translation,
                Rotation = source.Rotation,
                Scale = source.Scale,
                IsJoint = source.IsJoint,
                IsVisible = source.IsVisible
            };
        }

        // Makes an independent copy of a mesh, including its vertices, indices and morph
        // targets. Materials are shared by index. The copy is not attached to any node.
        public int DuplicateMesh(int meshId, string name = null)
        {
            GltfDocumentMesh source = FindMesh(meshId);
            if (source == null) throw new ArgumentException($"No mesh with id {meshId}.", nameof(meshId));

            GltfDocumentMesh copy = CopyMeshInternal(source, name ?? source.Name);
            _meshes.Add(copy);
            SyncFromDocument();
            return copy.Id;
        }

        private GltfDocumentMesh CopyMeshInternal(GltfDocumentMesh source, string name)
        {
            var copy = new GltfDocumentMesh
            {
                Id = NewId(),
                EditId = NewEditId(),
                Name = name,
                SourceMeshIndex = AllocateMeshIndex(),
                IsSourceBacked = false,
                DefaultMorphWeights = source.DefaultMorphWeights != null ? (float[])source.DefaultMorphWeights.Clone() : null
            };

            foreach (GltfDocumentPrimitive primitive in source.Primitives)
            {
                var primitiveCopy = new GltfDocumentPrimitive
                {
                    Id = NewId(),
                    EditId = NewEditId(),
                    Mesh = copy,
                    SourcePrimitiveIndex = primitive.SourcePrimitiveIndex,
                    Vertices = (GltfVertex[])primitive.Vertices.Clone(),
                    Indices = (int[])primitive.Indices.Clone(),
                    MorphTargets = CloneMorphTargets(primitive.MorphTargets),
                    MaterialIndex = primitive.MaterialIndex,
                    MaterialName = primitive.MaterialName,
                    HasDeclaredNormals = primitive.HasDeclaredNormals,
                    HasTexCoord0 = primitive.HasTexCoord0,
                    HasTexCoord1 = primitive.HasTexCoord1,
                    HasVertexColors = primitive.HasVertexColors,
                    HasDeclaredTangents = primitive.HasDeclaredTangents,
                    HasSkinAttributes = primitive.HasSkinAttributes,
                    VariantMappings = CloneVariantMappings(primitive.VariantMappings),
                    IsSourceBacked = false
                };
                primitiveCopy.MarkEdited();
                copy.Primitives.Add(primitiveCopy);
            }

            return copy;
        }

        private static List<GltfVariantMapping> CloneVariantMappings(List<GltfVariantMapping> source)
        {
            if (source == null) return null;
            var copy = new List<GltfVariantMapping>(source.Count);
            foreach (GltfVariantMapping mapping in source)
            {
                copy.Add(mapping == null
                    ? null
                    : new GltfVariantMapping
                    {
                        Material = mapping.Material,
                        Variants = mapping.Variants != null ? new List<int>(mapping.Variants) : new List<int>()
                    });
            }
            return copy;
        }

        // Makes an independent copy of a material, including all values and texture
        // references. Returns the new material index. The copy is not assigned anywhere.
        public int DuplicateMaterial(int materialIndex, string name = null)
        {
            if (materialIndex < 0 || materialIndex >= Model.Materials.Count)
                throw new ArgumentOutOfRangeException(nameof(materialIndex));

            GltfMaterial source = Model.Materials[materialIndex];
            GltfMaterial copy = CloneMaterial(source);
            copy.Name = name ?? source.Name;
            copy.MaterialIndex = Model.Materials.Count;
            copy.SourceMaterialIndex = -1;
            copy.EditId = NewEditId();
            Model.Materials.Add(copy);
            SyncFromDocument();
            return copy.MaterialIndex;
        }

        private static GltfMaterial CloneMaterial(GltfMaterial s)
        {
            GltfTextureRef Ref(GltfTextureRef r) =>
                r == null ? null : new GltfTextureRef { TextureIndex = r.TextureIndex, UvSet = r.UvSet, UvTransform = r.UvTransform };

            return new GltfMaterial
            {
                Name = s.Name,
                BaseColorFactor = s.BaseColorFactor,
                MetallicFactor = s.MetallicFactor,
                RoughnessFactor = s.RoughnessFactor,
                EmissiveFactor = s.EmissiveFactor,
                EmissiveColor = s.EmissiveColor,
                AlphaMode = s.AlphaMode,
                AlphaCutoff = s.AlphaCutoff,
                IsDoubleSided = s.IsDoubleSided,
                IsUnlit = s.IsUnlit,
                HasSpecularDescriptor = s.HasSpecularDescriptor,
                HasPbrFactorOverride = s.HasPbrFactorOverride,
                DielectricSpecular = s.DielectricSpecular,
                SpecularWeight = s.SpecularWeight,
                SpecularColorFactor = s.SpecularColorFactor,
                BaseColorTexture = Ref(s.BaseColorTexture),
                NormalTexture = Ref(s.NormalTexture),
                MetallicRoughnessTexture = Ref(s.MetallicRoughnessTexture),
                EmissiveTexture = Ref(s.EmissiveTexture),
                OcclusionTexture = Ref(s.OcclusionTexture),
                SpecularColorTexture = Ref(s.SpecularColorTexture),
                SpecularWeightTexture = Ref(s.SpecularWeightTexture),
                ClearcoatTexture = Ref(s.ClearcoatTexture),
                ClearcoatRoughnessTexture = Ref(s.ClearcoatRoughnessTexture),
                ClearcoatNormalTexture = Ref(s.ClearcoatNormalTexture),
                SheenColorTexture = Ref(s.SheenColorTexture),
                SheenRoughnessTexture = Ref(s.SheenRoughnessTexture),
                IridescenceTexture = Ref(s.IridescenceTexture),
                IridescenceThicknessTexture = Ref(s.IridescenceThicknessTexture),
                AnisotropyTexture = Ref(s.AnisotropyTexture),
                TransmissionTexture = Ref(s.TransmissionTexture),
                ThicknessTexture = Ref(s.ThicknessTexture),
                DiffuseTransmissionColorTexture = Ref(s.DiffuseTransmissionColorTexture),
                DiffuseTransmissionFactorTexture = Ref(s.DiffuseTransmissionFactorTexture),
                SpecGlossDiffuseTexture = Ref(s.SpecGlossDiffuseTexture),
                SpecGlossTexture = Ref(s.SpecGlossTexture),
                ClearcoatFactor = s.ClearcoatFactor,
                ClearcoatRoughnessFactor = s.ClearcoatRoughnessFactor,
                SheenColor = s.SheenColor,
                SheenRoughnessFactor = s.SheenRoughnessFactor,
                AnisotropyStrength = s.AnisotropyStrength,
                AnisotropyRotation = s.AnisotropyRotation,
                IridescenceFactor = s.IridescenceFactor,
                IridescenceIor = s.IridescenceIor,
                IridescenceThicknessMinimum = s.IridescenceThicknessMinimum,
                IridescenceThicknessMaximum = s.IridescenceThicknessMaximum,
                TransmissionFactor = s.TransmissionFactor,
                TransmissionIor = s.TransmissionIor,
                Dispersion = s.Dispersion,
                Thickness = s.Thickness,
                AttenuationColor = s.AttenuationColor,
                AttenuationDistance = s.AttenuationDistance,
                MultiscatterColor = s.MultiscatterColor,
                DiffuseTransmissionFactor = s.DiffuseTransmissionFactor,
                DiffuseTransmissionColor = s.DiffuseTransmissionColor,
                SpecGlossActive = s.SpecGlossActive,
                SpecGlossDiffuseFactor = s.SpecGlossDiffuseFactor,
                SpecGlossSpecularFactor = s.SpecGlossSpecularFactor,
                SpecGlossGlossiness = s.SpecGlossGlossiness,
                WrapS = s.WrapS,
                WrapT = s.WrapT,
                MagFilter = s.MagFilter,
                MinFilter = s.MinFilter
            };
        }

        // Makes an independent copy of an animation clip, including every channel and key.
        // The copy is added to the model with no shared mutable data. Returns the new clip.
        public GltfAnimation DuplicateAnimation(GltfAnimation animation, string name = null)
        {
            if (animation == null) throw new ArgumentNullException(nameof(animation));
            if (!Model.Animations.Contains(animation))
                throw new ArgumentException("The animation is not part of this document.", nameof(animation));

            var copy = new GltfAnimation
            {
                Name = name ?? animation.Name,
                EditId = NewEditId(),
                StartTime = animation.StartTime,
                Duration = animation.Duration,
                SourceAnimationIndex = -1,
                IsAdded = true,
                Channels = new List<GltfAnimationChannel>()
            };
            foreach (GltfAnimationChannel channel in animation.Channels)
                if (channel != null) copy.Channels.Add(CloneAnimationChannel(channel));
            copy.MarkEdited();
            Model.Animations.Add(copy);
            SyncFromDocument();
            return copy;
        }

        private static GltfAnimationChannel CloneAnimationChannel(GltfAnimationChannel s)
        {
            static List<T> ListOf<T>(List<T> source) => source != null ? new List<T>(source) : new List<T>();
            static List<float[]> CloneArrays(List<float[]> source)
            {
                if (source == null) return new List<float[]>();
                var result = new List<float[]>(source.Count);
                foreach (float[] values in source) result.Add(values != null ? (float[])values.Clone() : null);
                return result;
            }

            return new GltfAnimationChannel
            {
                NodeIndex = s.NodeIndex,
                Path = s.Path,
                Pointer = s.Pointer,
                PointerMaterial = s.PointerMaterial,
                PointerIsVisibility = s.PointerIsVisibility,
                PointerNodeIndex = s.PointerNodeIndex,
                PointerIsUvTransform = s.PointerIsUvTransform,
                PointerUvSlot = s.PointerUvSlot,
                PointerUvComponent = s.PointerUvComponent,
                KeyframeTimes = ListOf(s.KeyframeTimes),
                VectorKeyframes = ListOf(s.VectorKeyframes),
                QuaternionKeyframes = ListOf(s.QuaternionKeyframes),
                InTangents = ListOf(s.InTangents),
                OutTangents = ListOf(s.OutTangents),
                InQuatTangents = ListOf(s.InQuatTangents),
                OutQuatTangents = ListOf(s.OutQuatTangents),
                ColorKeyframes = ListOf(s.ColorKeyframes),
                InColorTangents = ListOf(s.InColorTangents),
                OutColorTangents = ListOf(s.OutColorTangents),
                ScalarKeyframes = ListOf(s.ScalarKeyframes),
                UvKeyframes = ListOf(s.UvKeyframes),
                WeightKeyframes = CloneArrays(s.WeightKeyframes),
                InWeightTangents = CloneArrays(s.InWeightTangents),
                OutWeightTangents = CloneArrays(s.OutWeightTangents),
                WeightMeshIndices = ListOf(s.WeightMeshIndices),
                Interpolation = s.Interpolation,
                ColorComponents = s.ColorComponents
            };
        }

        // ---- reordering ----------------------------------------------------------------------

        // Reorders the whole nodes array. Every reference that names a node by index is
        // remapped: parent/child links, scene roots, skin joints and skeleton, light
        // nodes, animation channel targets and KHR_animation_pointer node pointers.
        // EditIds stay attached to their objects.
        public void ReorderNodes(IList<int> orderedNodeIds)
        {
            if (orderedNodeIds == null) throw new ArgumentNullException(nameof(orderedNodeIds));
            if (orderedNodeIds.Count != _nodes.Count)
                throw new ArgumentException($"Node order has {orderedNodeIds.Count} entries, expected {_nodes.Count}.", nameof(orderedNodeIds));

            var byId = new Dictionary<int, GltfDocumentNode>();
            var oldIndex = new Dictionary<GltfDocumentNode, int>();
            for (int i = 0; i < _nodes.Count; i++)
            {
                byId[_nodes[i].Id] = _nodes[i];
                oldIndex[_nodes[i]] = i;
            }

            var order = new List<GltfDocumentNode>(_nodes.Count);
            var seen = new HashSet<int>();
            foreach (int id in orderedNodeIds)
            {
                if (!byId.TryGetValue(id, out GltfDocumentNode node))
                    throw new ArgumentException($"Node id {id} is not in the document.", nameof(orderedNodeIds));
                if (!seen.Add(id))
                    throw new ArgumentException($"Node id {id} appears more than once.", nameof(orderedNodeIds));
                order.Add(node);
            }

            var oldToNew = new int[_nodes.Count];
            for (int newIndex = 0; newIndex < order.Count; newIndex++)
                oldToNew[oldIndex[order[newIndex]]] = newIndex;

            int Map(int old)
            {
                if (old < 0) return old;
                if (old >= oldToNew.Length) throw new InvalidOperationException($"Node index {old} is outside 0..{oldToNew.Length - 1}.");
                return oldToNew[old];
            }

            _nodes.Clear();
            _nodes.AddRange(order);

            foreach (GltfSkin skin in Model.Skins)
            {
                if (skin.JointIndices != null)
                    for (int i = 0; i < skin.JointIndices.Count; i++)
                        skin.JointIndices[i] = Map(skin.JointIndices[i]);
                if (skin.SkeletonRootIndex.HasValue)
                    skin.SkeletonRootIndex = Map(skin.SkeletonRootIndex.Value);
            }

            foreach (GltfLight light in Model.Lights)
                if (light != null && light.NodeIndex >= 0) light.NodeIndex = Map(light.NodeIndex);

            foreach (GltfAnimation animation in Model.Animations)
            {
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel == null) continue;
                    if (channel.Pointer != null)
                    {
                        if (channel.PointerIsVisibility && channel.PointerNodeIndex >= 0)
                            channel.PointerNodeIndex = Map(channel.PointerNodeIndex);
                        channel.Pointer = RemapPointerIndex(channel.Pointer, "/nodes/", Map);
                    }
                    else if (channel.NodeIndex >= 0)
                    {
                        channel.NodeIndex = Map(channel.NodeIndex);
                    }
                }
            }

            _identityChanged = true;
            SyncFromDocument();
        }

        // Reorders the primitives of one mesh. Primitive ids stay with their objects.
        public void ReorderPrimitives(int meshId, IList<int> orderedPrimitiveIds)
        {
            GltfDocumentMesh mesh = FindMesh(meshId);
            if (mesh == null) throw new ArgumentException($"No mesh with id {meshId}.", nameof(meshId));
            if (orderedPrimitiveIds == null) throw new ArgumentNullException(nameof(orderedPrimitiveIds));

            if (orderedPrimitiveIds.Count != mesh.Primitives.Count)
                throw new ArgumentException($"Primitive order has {orderedPrimitiveIds.Count} entries, expected {mesh.Primitives.Count}.", nameof(orderedPrimitiveIds));
            var byId = mesh.Primitives.ToDictionary(p => p.Id);
            var seen = new HashSet<int>();
            var order = new List<GltfDocumentPrimitive>(mesh.Primitives.Count);
            foreach (int id in orderedPrimitiveIds)
            {
                if (!byId.TryGetValue(id, out GltfDocumentPrimitive primitive))
                    throw new ArgumentException($"Primitive id {id} is not in mesh {meshId}.", nameof(orderedPrimitiveIds));
                if (!seen.Add(id))
                    throw new ArgumentException($"Primitive id {id} appears more than once.", nameof(orderedPrimitiveIds));
                order.Add(primitive);
            }

            mesh.Primitives.Clear();
            mesh.Primitives.AddRange(order);
            _identityChanged = true;
            SyncFromDocument();
        }

        // Reorders the materials array. Primitive material assignments, variant mappings and
        // KHR_animation_pointer material pointers are remapped. EditIds stay with materials.
        public void ReorderMaterials(IList<int> orderedMaterialIndices)
        {
            ValidatePermutation(orderedMaterialIndices, Model.Materials.Count, "Material");
            int[] oldToNew = BuildIndexMap(orderedMaterialIndices);
            var order = new List<GltfMaterial>(Model.Materials.Count);
            foreach (int old in orderedMaterialIndices) order.Add(Model.Materials[old]);

            Model.Materials.Clear();
            Model.Materials.AddRange(order);
            for (int i = 0; i < Model.Materials.Count; i++) Model.Materials[i].MaterialIndex = i;

            foreach (GltfDocumentMesh mesh in _meshes)
            {
                foreach (GltfDocumentPrimitive primitive in mesh.Primitives)
                {
                    if (primitive.MaterialIndex >= 0) primitive.MaterialIndex = MapMaterial(oldToNew, primitive.MaterialIndex);
                    if (primitive.VariantMappings == null) continue;
                    foreach (GltfVariantMapping mapping in primitive.VariantMappings)
                        if (mapping != null && mapping.Material >= 0) mapping.Material = MapMaterial(oldToNew, mapping.Material);
                }
            }

            foreach (GltfAnimation animation in Model.Animations)
            {
                bool changed = false;
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel?.Pointer == null) continue;
                    if (!TryParsePointerIndex(channel.Pointer, "/materials/", out int oldMaterial)) continue;
                    if (oldMaterial >= oldToNew.Length)
                        throw new InvalidOperationException($"Animation pointer '{channel.Pointer}' names material {oldMaterial}, which does not exist.");
                    int mapped = oldToNew[oldMaterial];
                    channel.Pointer = ReplacePointerIndex(channel.Pointer, "/materials/", mapped);
                    if (channel.PointerMaterial >= 0) channel.PointerMaterial = mapped;
                    if (mapped != oldMaterial) changed = true;
                }
                if (changed) animation.MarkEdited();
            }

            _identityChanged = true;
            SyncFromDocument();
        }

        // Reorders the textures array. Material texture references are remapped with the
        // texture objects. EditIds stay with textures.
        public void ReorderTextures(IList<int> orderedTextureIndices)
        {
            ValidatePermutation(orderedTextureIndices, Model.Textures.Count, "Texture");
            int[] oldToNew = BuildIndexMap(orderedTextureIndices);
            var order = new List<GltfTexture>(Model.Textures.Count);
            foreach (int old in orderedTextureIndices) order.Add(Model.Textures[old]);

            Model.Textures.Clear();
            Model.Textures.AddRange(order);
            for (int i = 0; i < Model.Textures.Count; i++) Model.Textures[i].Index = i;

            foreach (GltfMaterial material in Model.Materials)
            {
                foreach (MaterialTextureSlot slot in MaterialTextureSlots)
                {
                    GltfTextureRef reference = slot.Get(material);
                    if (reference != null && reference.TextureIndex >= 0)
                        reference.TextureIndex = MapMaterial(oldToNew, reference.TextureIndex);
                }
            }

            _identityChanged = true;
            SyncFromDocument();
        }

        // Reorders the animation clip list. Clip contents and EditIds stay with the clips.
        public void ReorderAnimations(IList<int> orderedAnimationIndices)
        {
            ValidatePermutation(orderedAnimationIndices, Model.Animations.Count, "Animation");
            var order = new List<GltfAnimation>(Model.Animations.Count);
            foreach (int old in orderedAnimationIndices) order.Add(Model.Animations[old]);
            Model.Animations.Clear();
            Model.Animations.AddRange(order);
            SyncFromDocument();
        }

        private static void ValidatePermutation(IList<int> order, int count, string label)
        {
            if (order.Count != count)
                throw new ArgumentException($"{label} order has {order.Count} entries, expected {count}.", nameof(order));
            var seen = new bool[count];
            foreach (int index in order)
            {
                if (index < 0 || index >= count)
                    throw new ArgumentOutOfRangeException(nameof(order), $"{label} index {index} is outside 0..{count - 1}.");
                if (seen[index])
                    throw new ArgumentException($"{label} index {index} appears more than once.", nameof(order));
                seen[index] = true;
            }
        }

        private static int[] BuildIndexMap(IList<int> order)
        {
            var oldToNew = new int[order.Count];
            for (int newIndex = 0; newIndex < order.Count; newIndex++) oldToNew[order[newIndex]] = newIndex;
            return oldToNew;
        }

        private static int MapMaterial(int[] oldToNew, int old)
        {
            if (old < 0 || old >= oldToNew.Length)
                throw new InvalidOperationException($"Material index {old} is outside 0..{oldToNew.Length - 1}.");
            return oldToNew[old];
        }

        private static int MapIndex(int[] oldToNew, int old, string label)
        {
            if (old < 0 || old >= oldToNew.Length)
                throw new InvalidOperationException($"{label} index {old} is outside 0..{oldToNew.Length - 1}.");
            return oldToNew[old];
        }

        private void RemapAnimationPointerPrefix(string prefix, int[] oldToNew, string label)
        {
            foreach (GltfAnimation animation in Model.Animations)
            {
                bool changed = false;
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel?.Pointer == null) continue;
                    if (!TryParsePointerIndex(channel.Pointer, prefix, out int oldIndex)) continue;
                    if (oldIndex >= oldToNew.Length)
                        throw new InvalidOperationException(
                            $"Animation pointer '{channel.Pointer}' names {label} {oldIndex}, which does not exist.");
                    int mapped = oldToNew[oldIndex];
                    channel.Pointer = ReplacePointerIndex(channel.Pointer, prefix, mapped);
                    if (mapped != oldIndex) changed = true;
                }
                if (changed) animation.MarkEdited();
            }
        }

        private static bool TryParsePointerIndex(string pointer, string prefix, out int index)
        {
            index = -1;
            if (string.IsNullOrEmpty(pointer) || !pointer.StartsWith(prefix, StringComparison.Ordinal)) return false;
            int start = prefix.Length;
            int end = pointer.IndexOf('/', start);
            string number = end < 0 ? pointer.Substring(start) : pointer.Substring(start, end - start);
            return int.TryParse(number, out index) && index >= 0;
        }

        private static string ReplacePointerIndex(string pointer, string prefix, int newIndex)
        {
            if (string.IsNullOrEmpty(pointer) || !pointer.StartsWith(prefix, StringComparison.Ordinal)) return pointer;
            int start = prefix.Length;
            int end = pointer.IndexOf('/', start);
            string tail = end < 0 ? string.Empty : pointer.Substring(end);
            return prefix + newIndex + tail;
        }

        private static string RemapPointerIndex(string pointer, string prefix, Func<int, int> map)
        {
            if (!TryParsePointerIndex(pointer, prefix, out int old)) return pointer;
            int mapped = map(old);
            if (mapped < 0) return null;
            return ReplacePointerIndex(pointer, prefix, mapped);
        }
    }
}
