using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace MonoGame.Motils.Gltf.Core
{
    // Persistent editor identity for GltfDocument.
    // The session Id values are lookup keys only. EditId values are saved in the GLB root
    // extras under "MonoGame.Motils.Gltf" -> "editIds", so they survive save and reload.
    // They are document-scoped: they do not name glTF array indices and are not unique
    // across separate documents. Duplicated objects get a new EditId. Reordering keeps
    // EditId values. Removing an object drops its EditId and the number is never reused.
    public sealed partial class GltfDocument
    {
        // Root extras key that holds editor metadata. Other tools ignore it.
        public const string EditorExtrasKey = "MonoGame.Motils.Gltf";
        private const string EditIdsKey = "editIds";

        private int _nextEditId = 1;
        private bool _identityChanged;

        // Allocates a new persistent identity. Only called for objects added after load.
        internal int NewEditId()
        {
            _identityChanged = true;
            return _nextEditId++;
        }

        // Reads the stored identities after the document objects are built. Missing or
        // invalid entries get a fresh identity. Loading never marks the document changed.
        private void LoadEditorIdentity()
        {
            _identityChanged = false;
            _nextEditId = 1;

            JsonObject store = GetStoredEditIds();
            int storedNext = ReadInt(store?["next"]) ?? 1;
            _nextEditId = Math.Max(1, storedNext);

            var used = new HashSet<int>();

            int Take(int[] ids, int index)
            {
                if (ids != null && index >= 0 && index < ids.Length && ids[index] > 0 && used.Add(ids[index]))
                    return ids[index];
                return Fresh();
            }

            int Fresh()
            {
                int id;
                do { id = _nextEditId++; } while (!used.Add(id));
                return id;
            }

            int[] nodeIds = ReadIntArray(store?["nodes"]);
            for (int i = 0; i < _nodes.Count; i++) _nodes[i].EditId = Take(nodeIds, i);

            int[] meshIds = ReadIntArray(store?["meshes"]);
            for (int i = 0; i < _meshes.Count; i++) _meshes[i].EditId = Take(meshIds, i);

            JsonArray primitiveIds = store?["primitives"] as JsonArray;
            for (int m = 0; m < _meshes.Count; m++)
            {
                int[] ids = primitiveIds != null && m < primitiveIds.Count ? ReadIntArray(primitiveIds[m]) : null;
                for (int p = 0; p < _meshes[m].Primitives.Count; p++)
                    _meshes[m].Primitives[p].EditId = Take(ids, p);
            }

            int[] materialIds = ReadIntArray(store?["materials"]);
            for (int i = 0; i < Model.Materials.Count; i++) Model.Materials[i].EditId = Take(materialIds, i);

            int[] textureIds = ReadIntArray(store?["textures"]);
            for (int i = 0; i < Model.Textures.Count; i++) Model.Textures[i].EditId = Take(textureIds, i);

            int[] imageIds = ReadIntArray(store?["images"]);
            for (int i = 0; i < Model.Images.Count; i++) Model.Images[i].EditId = Take(imageIds, i);

            int[] animationIds = ReadIntArray(store?["animations"]);
            for (int i = 0; i < Model.Animations.Count; i++) Model.Animations[i].EditId = Take(animationIds, i);

            int[] skinIds = ReadIntArray(store?["skins"]);
            for (int i = 0; i < Model.Skins.Count; i++) Model.Skins[i].EditId = Take(skinIds, i);

            int[] lightIds = ReadIntArray(store?["lights"]);
            for (int i = 0; i < Model.Lights.Count; i++) Model.Lights[i].EditId = Take(lightIds, i);
        }

        private JsonObject GetStoredEditIds()
        {
            if (RootJson?["extras"] is not JsonObject extras) return null;
            if (extras[EditorExtrasKey] is not JsonObject ns) return null;
            return ns[EditIdsKey] as JsonObject;
        }

        private JsonObject BuildEditIdMap()
        {
            var meshPrimitives = new JsonArray();
            foreach (GltfDocumentMesh mesh in _meshes)
                meshPrimitives.Add(IntArray(mesh.Primitives.Select(p => p.EditId)));

            return new JsonObject
            {
                ["next"] = _nextEditId,
                ["nodes"] = IntArray(_nodes.Select(n => n.EditId)),
                ["meshes"] = IntArray(_meshes.Select(m => m.EditId)),
                ["primitives"] = meshPrimitives,
                ["materials"] = IntArray(Model.Materials.Select(m => m.EditId)),
                ["textures"] = IntArray(Model.Textures.Select(t => t.EditId)),
                ["images"] = IntArray(Model.Images.Select(i => i.EditId)),
                ["animations"] = IntArray(Model.Animations.Select(a => a.EditId)),
                ["skins"] = IntArray(Model.Skins.Select(s => s.EditId)),
                // Save and reload order lights by node index, so the map uses the same order.
                ["lights"] = IntArray(Model.Lights.OrderBy(l => l?.NodeIndex ?? int.MaxValue).Select(l => l.EditId))
            };
        }

        // Writes the identity map only when the document content or identities changed.
        // An unedited document loaded from a file without identities keeps its bytes.
        private void SaveEditorIdentity(SaveContext ctx)
        {
            JsonObject existing = GetStoredEditIds();

            // An untouched document keeps its stored map, also when an older map has
            // fewer sections (for example no skins or lights yet).
            if (existing != null && !_identityChanged && !ctx.JsonChanged && !ctx.BinChanged) return;

            JsonObject map = BuildEditIdMap();
            if (existing != null && JsonNode.DeepEquals(existing, map)) return;

            bool hasIds = _nodes.Count > 0 || _meshes.Count > 0 || Model.Materials.Count > 0 ||
                          Model.Textures.Count > 0 || Model.Images.Count > 0 || Model.Animations.Count > 0 ||
                          Model.Skins.Count > 0 || Model.Lights.Count > 0;
            if (existing == null && (!hasIds || !(ctx.JsonChanged || ctx.BinChanged || _identityChanged))) return;

            if (ctx.Root["extras"] is not JsonObject extras)
            {
                extras = new JsonObject();
                ctx.Root["extras"] = extras;
            }
            if (extras[EditorExtrasKey] is not JsonObject ns)
            {
                ns = new JsonObject();
                extras[EditorExtrasKey] = ns;
            }
            ns[EditIdsKey] = map;
            ctx.JsonChanged = true;
        }
    }
}
