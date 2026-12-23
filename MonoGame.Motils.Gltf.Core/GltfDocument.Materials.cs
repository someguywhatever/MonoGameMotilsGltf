using System;
using System.Collections.Generic;
using System.Linq;

namespace MonoGame.Motils.Gltf.Core
{
    // Material and texture list edits for GltfDocument.
    // Materials and textures keep their source JSON position so a save can reuse untouched
    // entries and remove or append entries at the end.
    public sealed partial class GltfDocument
    {
        private sealed class MaterialTextureSlot
        {
            public string Extension;
            public bool Pbr;
            public string Property;
            public Func<GltfMaterial, GltfTextureRef> Get;
            public Action<GltfMaterial, GltfTextureRef> Set;
        }

        private static readonly MaterialTextureSlot[] MaterialTextureSlots =
        {
            new MaterialTextureSlot { Pbr = true, Property = "baseColorTexture",
                Get = m => m.BaseColorTexture, Set = (m, r) => m.BaseColorTexture = r },
            new MaterialTextureSlot { Pbr = true, Property = "metallicRoughnessTexture",
                Get = m => m.MetallicRoughnessTexture, Set = (m, r) => m.MetallicRoughnessTexture = r },
            new MaterialTextureSlot { Property = "normalTexture",
                Get = m => m.NormalTexture, Set = (m, r) => m.NormalTexture = r },
            new MaterialTextureSlot { Property = "emissiveTexture",
                Get = m => m.EmissiveTexture, Set = (m, r) => m.EmissiveTexture = r },
            new MaterialTextureSlot { Property = "occlusionTexture",
                Get = m => m.OcclusionTexture, Set = (m, r) => m.OcclusionTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_specular", Property = "specularColorTexture",
                Get = m => m.SpecularColorTexture, Set = (m, r) => m.SpecularColorTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_specular", Property = "specularTexture",
                Get = m => m.SpecularWeightTexture, Set = (m, r) => m.SpecularWeightTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_iridescence", Property = "iridescenceTexture",
                Get = m => m.IridescenceTexture, Set = (m, r) => m.IridescenceTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_iridescence", Property = "iridescenceThicknessTexture",
                Get = m => m.IridescenceThicknessTexture, Set = (m, r) => m.IridescenceThicknessTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_sheen", Property = "sheenColorTexture",
                Get = m => m.SheenColorTexture, Set = (m, r) => m.SheenColorTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_sheen", Property = "sheenRoughnessTexture",
                Get = m => m.SheenRoughnessTexture, Set = (m, r) => m.SheenRoughnessTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_clearcoat", Property = "clearcoatTexture",
                Get = m => m.ClearcoatTexture, Set = (m, r) => m.ClearcoatTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_clearcoat", Property = "clearcoatRoughnessTexture",
                Get = m => m.ClearcoatRoughnessTexture, Set = (m, r) => m.ClearcoatRoughnessTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_clearcoat", Property = "clearcoatNormalTexture",
                Get = m => m.ClearcoatNormalTexture, Set = (m, r) => m.ClearcoatNormalTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_volume", Property = "thicknessTexture",
                Get = m => m.ThicknessTexture, Set = (m, r) => m.ThicknessTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_transmission", Property = "transmissionTexture",
                Get = m => m.TransmissionTexture, Set = (m, r) => m.TransmissionTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_diffuse_transmission", Property = "diffuseTransmissionFactorTexture",
                Get = m => m.DiffuseTransmissionFactorTexture, Set = (m, r) => m.DiffuseTransmissionFactorTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_diffuse_transmission", Property = "diffuseTransmissionColorTexture",
                Get = m => m.DiffuseTransmissionColorTexture, Set = (m, r) => m.DiffuseTransmissionColorTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_anisotropy", Property = "anisotropyTexture",
                Get = m => m.AnisotropyTexture, Set = (m, r) => m.AnisotropyTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_pbrSpecularGlossiness", Property = "diffuseTexture",
                Get = m => m.SpecGlossDiffuseTexture, Set = (m, r) => m.SpecGlossDiffuseTexture = r },
            new MaterialTextureSlot { Extension = "KHR_materials_pbrSpecularGlossiness", Property = "specularGlossinessTexture",
                Get = m => m.SpecGlossTexture, Set = (m, r) => m.SpecGlossTexture = r }
        };

        // Adds a new material with default PBR values. Returns the material object.
        public GltfMaterial AddMaterial(string name = null)
        {
            int index = Model.Materials.Count;
            var material = new GltfMaterial
            {
                MaterialIndex = index,
                EditId = NewEditId(),
                SourceMaterialIndex = -1,
                Name = name ?? $"Material_{index}"
            };
            Model.Materials.Add(material);
            return material;
        }

        // Removes an unused material. Later materials move down one index, and primitives
        // and variant mappings that name later materials are renumbered.
        public void RemoveMaterial(int materialIndex)
        {
            if (materialIndex < 0 || materialIndex >= Model.Materials.Count)
                throw new ArgumentOutOfRangeException(nameof(materialIndex));

            int uses = _meshes.SelectMany(m => m.Primitives)
                .Count(p => p.MaterialIndex == materialIndex ||
                            (p.VariantMappings != null && p.VariantMappings.Any(v => v.Material == materialIndex)));
            if (uses > 0)
                throw new InvalidOperationException(
                    $"Material {materialIndex} is used by {uses} primitive(s). Assign another material first.");

            // Material index remapping inside variant mappings is not saved for old JSON.
            foreach (GltfDocumentMesh mesh in _meshes)
            {
                foreach (GltfDocumentPrimitive primitive in mesh.Primitives)
                {
                    if (primitive.VariantMappings == null) continue;
                    foreach (GltfVariantMapping mapping in primitive.VariantMappings)
                        if (mapping.Material > materialIndex)
                            throw new InvalidOperationException(
                                "A material variant mapping names a later material. Remove that variant mapping first.");
                }
            }

            foreach (GltfAnimation animation in Model.Animations)
            {
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel.Pointer != null && TryGetMaterialPointerIndex(channel.Pointer, out int pointerMaterial) &&
                        pointerMaterial >= materialIndex)
                    {
                        throw new InvalidOperationException(
                            pointerMaterial == materialIndex
                                ? $"Material {materialIndex} is used by an animation pointer."
                                : "An animation pointer names a later material. Material renumbering is not supported while later materials are animated.");
                    }
                }
            }

            Model.Materials.RemoveAt(materialIndex);
            _identityChanged = true;
            for (int i = materialIndex; i < Model.Materials.Count; i++)
                Model.Materials[i].MaterialIndex = i;

            foreach (GltfDocumentMesh mesh in _meshes)
            {
                foreach (GltfDocumentPrimitive primitive in mesh.Primitives)
                {
                    if (primitive.MaterialIndex > materialIndex) primitive.MaterialIndex--;
                    primitive.MaterialName = primitive.MaterialIndex >= 0 && primitive.MaterialIndex < Model.Materials.Count
                        ? Model.Materials[primitive.MaterialIndex].Name
                        : null;
                    if (primitive.VariantMappings == null) continue;
                    foreach (GltfVariantMapping mapping in primitive.VariantMappings)
                        if (mapping.Material > materialIndex) mapping.Material--;
                }
            }

            SyncFromDocument();
        }

        // Assigns a material index to a document primitive. Use -1 to clear the material.
        public void AssignMaterial(int primitiveId, int materialIndex)
        {
            GltfDocumentPrimitive primitive = FindPrimitive(primitiveId);
            if (primitive == null) throw new ArgumentException($"No primitive with id {primitiveId}.", nameof(primitiveId));
            if (materialIndex < -1 || materialIndex >= Model.Materials.Count)
                throw new ArgumentOutOfRangeException(nameof(materialIndex));

            primitive.MaterialIndex = materialIndex;
            primitive.MaterialName = materialIndex >= 0 ? Model.Materials[materialIndex].Name : null;
            SyncFromDocument();
        }

        // Adds a texture entry that points at an existing image. Returns the texture index.
        public int AddTexture(int imageIndex, string name = null, int? sampler = null)
        {
            if (!Model.Images.Any(i => i.ImageIndex == imageIndex))
                throw new ArgumentException($"No image with index {imageIndex}.", nameof(imageIndex));
            if (sampler.HasValue && (sampler.Value < 0 || sampler.Value >= Model.Samplers.Count))
                throw new ArgumentOutOfRangeException(nameof(sampler));

            int index = Model.Textures.Count;
            Model.Textures.Add(new GltfTexture
            {
                Index = index,
                EditId = NewEditId(),
                SourceTextureIndex = -1,
                Name = name ?? $"Texture_{index}",
                Source = imageIndex,
                Sampler = sampler
            });
            return index;
        }

        // Removes an unused texture. Later textures move down one index, and material
        // texture references to later textures are renumbered.
        public void RemoveTexture(int textureIndex)
        {
            if (textureIndex < 0 || textureIndex >= Model.Textures.Count)
                throw new ArgumentOutOfRangeException(nameof(textureIndex));

            int uses = 0;
            foreach (GltfMaterial material in Model.Materials)
            {
                foreach (MaterialTextureSlot slot in MaterialTextureSlots)
                {
                    GltfTextureRef reference = slot.Get(material);
                    if (reference != null && reference.TextureIndex == textureIndex) uses++;
                }
            }
            if (uses > 0)
                throw new InvalidOperationException(
                    $"Texture {textureIndex} is used by {uses} material reference(s). Clear those references first.");

            Model.Textures.RemoveAt(textureIndex);
            _identityChanged = true;
            for (int i = textureIndex; i < Model.Textures.Count; i++)
                Model.Textures[i].Index = i;

            foreach (GltfMaterial material in Model.Materials)
            {
                foreach (MaterialTextureSlot slot in MaterialTextureSlots)
                {
                    GltfTextureRef reference = slot.Get(material);
                    if (reference != null && reference.TextureIndex > textureIndex)
                        reference.TextureIndex--;
                }
            }
        }

        private static bool TryGetMaterialPointerIndex(string pointer, out int materialIndex)
        {
            materialIndex = -1;
            const string prefix = "/materials/";
            if (pointer == null || !pointer.StartsWith(prefix, StringComparison.Ordinal)) return false;

            int start = prefix.Length;
            int end = pointer.IndexOf('/', start);
            string number = end < 0 ? pointer.Substring(start) : pointer.Substring(start, end - start);
            return int.TryParse(number, out materialIndex) && materialIndex >= 0;
        }
    }
}
