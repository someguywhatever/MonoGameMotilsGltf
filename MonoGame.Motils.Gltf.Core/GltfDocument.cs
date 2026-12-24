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
    // One node in a GltfDocument. The typed GltfNode is the per-node data (transform,
    // visibility, skin). Mesh is the shared document mesh this node draws, or null.
    public sealed class GltfDocumentNode
    {
        internal readonly List<GltfDocumentNode> ChildList = new List<GltfDocumentNode>();

        public int Id { get; internal set; }

        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }

        public GltfNode Node { get; internal set; }
        public GltfDocumentMesh Mesh { get; internal set; }
        public GltfDocumentNode Parent { get; internal set; }

        // Index in the source JSON nodes array, or -1 for a node added after load.
        public int SourceNodeIndex { get; internal set; } = -1;
        public IReadOnlyList<GltfDocumentNode> Children => ChildList;

        // False when this node was added after load and has no matching JSON object yet.
        public bool IsSourceBacked { get; internal set; } = true;

        // Per-node morph weights. Null means the mesh default applies.
        public float[] MorphWeights { get; set; }

        // EXT_mesh_gpu_instancing copies for this node, or null.
        public IReadOnlyList<Matrix> InstanceTransforms { get; internal set; }

        public int Index => Node.Index;
        public string Name
        {
            get => Node.Name;
            set => Node.Name = value;
        }
    }

    // One glTF mesh: shared geometry used by one or more nodes.
    public sealed class GltfDocumentMesh
    {
        public int Id { get; internal set; }

        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }

        public string Name { get; set; }

        // The glTF mesh index in the file, or an allocated free index for an added mesh.
        public int SourceMeshIndex { get; internal set; }

        // False for a mesh made by AddMesh or MakeUnique. It has no JSON object yet.
        public bool IsSourceBacked { get; internal set; } = true;

        // The mesh's default morph weights (glTF mesh.weights), or null.
        public float[] DefaultMorphWeights { get; set; }

        public List<GltfDocumentPrimitive> Primitives { get; } = new List<GltfDocumentPrimitive>();
    }

    // One glTF primitive: a vertex array, an index array and one material.
    // The geometry here is shared by every node that uses the parent mesh.
    public sealed class GltfDocumentPrimitive
    {
        public int Id { get; internal set; }

        // Persistent editor identity. It survives save and reload and is not a glTF array index.
        public int EditId { get; internal set; }

        public GltfDocumentMesh Mesh { get; internal set; }

        // The glTF primitive index in the source mesh.
        public int SourcePrimitiveIndex { get; internal set; }

        // Base vertices as loaded (before morph weights). Unchanged arrays are the
        // original loader arrays; the Runtime view shares them.
        public GltfVertex[] Vertices { get; set; }
        public int[] Indices { get; set; }
        public List<GltfMorphTarget> MorphTargets { get; set; }

        public int MaterialIndex { get; set; } = -1;
        public string MaterialName { get; set; }

        public bool HasDeclaredNormals { get; set; } = true;
        public bool HasTexCoord0 { get; set; }
        public bool HasTexCoord1 { get; set; }
        public bool HasVertexColors { get; set; }
        public bool HasDeclaredTangents { get; set; }
        public bool HasSkinAttributes { get; set; }

        public List<GltfVariantMapping> VariantMappings { get; set; }

        // False when the primitive was added or copied. It has no source accessors.
        public bool IsSourceBacked { get; internal set; } = true;

        // True when the geometry was changed or created. Phase 2 writes only edited
        // primitives and keeps the original bytes for the rest.
        public bool IsEdited { get; private set; }

        public bool HasMorphTargets => MorphTargets != null && MorphTargets.Count > 0;

        public void MarkEdited() => IsEdited = true;
    }

    public enum GltfIssueSeverity
    {
        Error,
        Warning
    }

    public sealed class GltfValidationIssue
    {
        public GltfIssueSeverity Severity { get; set; }
        public string Message { get; set; }

        public override string ToString() => $"{Severity}: {Message}";
    }

    // The glTF-level document: mesh -> primitives, nodes, links and stable IDs.
    // It sits beside GltfModel. Model stays the Runtime-facing view; Model.Meshes
    // (one entry per primitive per node) is rebuilt from this document after each change.
    // The source JSON tree is kept as RootJson for the lossless save work in Phase 2.
    public sealed partial class GltfDocument
    {
        private readonly List<GltfDocumentNode> _nodes = new List<GltfDocumentNode>();
        private readonly List<GltfDocumentNode> _sceneRoots = new List<GltfDocumentNode>();
        private readonly List<GltfDocumentMesh> _meshes = new List<GltfDocumentMesh>();
        private readonly Dictionary<int, byte[]> _imageBytes = new Dictionary<int, byte[]>();
        private readonly Dictionary<int, string> _imageMime = new Dictionary<int, string>();
        private readonly HashSet<int> _loadedLightSources = new HashSet<int>();
        private bool _lightsChanged;
        private int _nextId = 1;

        // Original file bytes and buffer 0 bytes, kept so a save with no changes returns
        // the file untouched. For a .gltf input the file bytes are the JSON text.
        private byte[] _originalBytes;
        private byte[] _originalBin;
        private bool _originalIsGltf;

        public GltfModel Model { get; private set; }

        // The JSON root as parsed, key order and number text intact. Read-only for now.
        public JsonObject RootJson { get; private set; }

        public string SourcePath { get; private set; }
        public string Name => Model.Name;

        public IReadOnlyList<GltfDocumentNode> Nodes => _nodes;
        public IReadOnlyList<GltfDocumentMesh> Meshes => _meshes;
        public IReadOnlyList<GltfDocumentNode> SceneRoots => _sceneRoots;
        public IReadOnlyList<GltfMaterial> Materials => Model.Materials;

        // ---- load --------------------------------------------------------------------------

        public static GltfDocument Load(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) throw new ArgumentNullException(nameof(filePath));

            string fullPath = Path.GetFullPath(filePath);
            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            GltfModel model = new GltfLoader().Load(fullPath);
            byte[] fileBytes = File.ReadAllBytes(fullPath);

            if (extension == ".glb")
            {
                ParseGlbChunks(fileBytes, out string jsonText, out byte[] binChunk);
                return Build(model, ParseRoot(jsonText), fullPath, fileBytes, binChunk, false);
            }

            // .gltf input: the JSON file is the source document and buffer 0 is the sidecar.
            JsonObject gltfRoot = ParseRoot(Encoding.UTF8.GetString(fileBytes));
            string gltfFolder = Path.GetDirectoryName(fullPath) ?? string.Empty;
            return Build(model, gltfRoot, fullPath, fileBytes, LoadGltfBuffer0(gltfRoot, gltfFolder), true);
        }

        public static GltfDocument LoadGlb(byte[] fileData, string name = null, string basePath = null)
        {
            if (fileData == null) throw new ArgumentNullException(nameof(fileData));

            GltfModel model = new GltfLoader().LoadGlb(fileData, name, basePath);
            ParseGlbChunks(fileData, out string jsonText, out byte[] binChunk);
            return Build(model, ParseRoot(jsonText), null, (byte[])fileData.Clone(), binChunk, false);
        }

        // Makes an independent document from this document's current GLB bytes. The copy
        // shares no mutable JSON, wrappers or arrays with this document. Copying an unedited
        // document keeps its byte-identical GLB.
        public GltfDocument Copy(string name = null)
        {
            return LoadGlb(ToGlbBytes(), name ?? (Name + " copy"));
        }

        // A new empty document. It has no source file and no original bytes.
        public static GltfDocument CreateNew(string name = "Model")
        {
            var model = new GltfModel { Name = name };
            var document = new GltfDocument
            {
                Model = model,
                RootJson = new JsonObject { ["asset"] = new JsonObject { ["version"] = "2.0" } }
            };
            return document;
        }

        private static JsonObject ParseRoot(string jsonText)
        {
            if (string.IsNullOrEmpty(jsonText)) throw new InvalidDataException("glTF JSON is empty");
            JsonNode node = JsonNode.Parse(jsonText);
            if (node is not JsonObject root) throw new InvalidDataException("glTF JSON root is not an object");
            return root;
        }

        private static void ParseGlbChunks(byte[] glb, out string jsonText, out byte[] binChunk)
        {
            jsonText = null;
            binChunk = null;
            if (glb.Length < 12) throw new InvalidDataException("File too small to be a valid GLB");
            if (Encoding.ASCII.GetString(glb, 0, 4) != "glTF") throw new InvalidDataException("Invalid GLB file: missing glTF magic");

            int offset = 12;
            while (offset + 8 <= glb.Length)
            {
                int length = BitConverter.ToInt32(glb, offset);
                uint type = BitConverter.ToUInt32(glb, offset + 4);
                int start = offset + 8;
                if (length < 0 || start + length > glb.Length) break;

                if (type == 0x4E4F534A) jsonText = Encoding.UTF8.GetString(glb, start, length);
                else if (type == 0x004E4942)
                {
                    binChunk = new byte[length];
                    Array.Copy(glb, start, binChunk, 0, length);
                }

                int next = start + length;
                if ((next & 3) != 0) next = (next + 3) & ~3;
                offset = next;
            }

            if (jsonText == null) throw new InvalidDataException("No JSON chunk found in GLB file");
        }

        // Reads buffer 0 of a .gltf file as originally loaded. Relative URIs and data URIs
        // use the same rules as the loader.
        private static byte[] LoadGltfBuffer0(JsonObject root, string basePath)
        {
            if (root?["buffers"] is not JsonArray buffers || buffers.Count == 0) return null;
            if (buffers[0] is not JsonObject buffer) return null;
            string uri = ReadString(buffer["uri"]);
            if (string.IsNullOrEmpty(uri)) return null;
            return GltfLoader.LoadBufferUri(uri, basePath, "buffer 0");
        }

        private static GltfDocument Build(GltfModel model, JsonObject rootJson, string sourcePath,
            byte[] originalBytes, byte[] originalBin, bool originalIsGltf)
        {
            var document = new GltfDocument
            {
                Model = model,
                RootJson = rootJson,
                SourcePath = sourcePath,
                _originalBytes = originalBytes,
                _originalBin = originalBin,
                _originalIsGltf = originalIsGltf
            };
            var meshBySource = new Dictionary<int, GltfDocumentMesh>();

            // Group the loader's primitive-per-node entries back into glTF meshes and primitives.
            foreach (GltfMesh entry in model.Meshes)
            {
                if (!meshBySource.TryGetValue(entry.SourceMeshIndex, out GltfDocumentMesh docMesh))
                {
                    docMesh = new GltfDocumentMesh
                    {
                        Id = document.NewId(),
                        Name = entry.Name,
                        SourceMeshIndex = entry.SourceMeshIndex,
                        IsSourceBacked = true
                    };

                    JsonGLTFMesh sourceMesh = model.Root?.Meshes != null &&
                                              entry.SourceMeshIndex >= 0 &&
                                              entry.SourceMeshIndex < model.Root.Meshes.Count
                        ? model.Root.Meshes[entry.SourceMeshIndex]
                        : null;
                    if (sourceMesh?.Weights != null) docMesh.DefaultMorphWeights = (float[])sourceMesh.Weights.Clone();

                    document._meshes.Add(docMesh);
                    meshBySource[entry.SourceMeshIndex] = docMesh;
                }

                GltfDocumentPrimitive primitive =
                    docMesh.Primitives.FirstOrDefault(p => p.SourcePrimitiveIndex == entry.SourcePrimitiveIndex);
                if (primitive == null)
                {
                    primitive = new GltfDocumentPrimitive
                    {
                        Id = document.NewId(),
                        Mesh = docMesh,
                        SourcePrimitiveIndex = entry.SourcePrimitiveIndex,
                        Vertices = entry.MorphBaseVertices ?? entry.Vertices,
                        Indices = entry.Indices,
                        MorphTargets = entry.MorphTargets,
                        MaterialIndex = entry.MaterialIndex,
                        MaterialName = entry.MaterialName,
                        HasDeclaredNormals = entry.HasDeclaredNormals,
                        HasTexCoord0 = entry.HasTexCoord0,
                        HasTexCoord1 = entry.HasTexCoord1,
                        HasVertexColors = entry.HasVertexColors,
                        HasDeclaredTangents = entry.HasDeclaredTangents,
                        HasSkinAttributes = entry.HasSkinAttributes,
                        VariantMappings = entry.VariantMappings,
                        IsSourceBacked = true
                    };
                    docMesh.Primitives.Add(primitive);
                }
            }

            for (int nodeIndex = 0; nodeIndex < model.Nodes.Count; nodeIndex++)
            {
                GltfNode node = model.Nodes[nodeIndex];
                var wrapper = new GltfDocumentNode
                {
                    Id = document.NewId(),
                    Node = node,
                    IsSourceBacked = true,
                    SourceNodeIndex = nodeIndex
                };

                if (node.MeshIndex.HasValue)
                {
                    if (meshBySource.TryGetValue(node.MeshIndex.Value, out GltfDocumentMesh docMesh))
                        wrapper.Mesh = docMesh;
                    else
                        node.MeshIndex = null;
                }

                document._nodes.Add(wrapper);
            }

            // Parent links come from the loader's ParentIndex. Child order comes from the
            // source JSON children array when present, so a reload keeps the authored order.
            for (int i = 0; i < document._nodes.Count; i++)
            {
                GltfDocumentNode wrapper = document._nodes[i];
                int parentIndex = wrapper.Node.ParentIndex;
                if (parentIndex >= 0 && parentIndex < document._nodes.Count && parentIndex != i)
                    wrapper.Parent = document._nodes[parentIndex];
            }

            JsonArray sourceNodes = rootJson?["nodes"] as JsonArray;
            for (int i = 0; i < document._nodes.Count; i++)
            {
                GltfDocumentNode wrapper = document._nodes[i];
                if (sourceNodes != null && wrapper.SourceNodeIndex >= 0 && wrapper.SourceNodeIndex < sourceNodes.Count &&
                    sourceNodes[wrapper.SourceNodeIndex] is JsonObject sourceNode &&
                    sourceNode["children"] is JsonArray children)
                {
                    int[] childIndices = ReadIntArray(children);
                    if (childIndices != null)
                    {
                        foreach (int childIndex in childIndices)
                        {
                            if (childIndex < 0 || childIndex >= document._nodes.Count) continue;
                            GltfDocumentNode child = document._nodes[childIndex];
                            if (child.Parent == wrapper && !wrapper.ChildList.Contains(child))
                                wrapper.ChildList.Add(child);
                        }
                    }
                }
                foreach (GltfDocumentNode candidate in document._nodes)
                    if (candidate.Parent == wrapper && !wrapper.ChildList.Contains(candidate))
                        wrapper.ChildList.Add(candidate);
            }

            // Scene roots, in the order the model names them.
            foreach (int rootIndex in model.RootNodeIndices ?? new List<int>())
            {
                if (rootIndex < 0 || rootIndex >= document._nodes.Count) continue;
                GltfDocumentNode wrapper = document._nodes[rootIndex];
                if (wrapper.Parent == null && !document._sceneRoots.Contains(wrapper))
                    document._sceneRoots.Add(wrapper);
            }

            // Per-node morph weights and instancing copies come from the loaded entries.
            var entryByNode = new Dictionary<int, GltfMesh>();
            foreach (GltfMesh entry in model.Meshes)
                if (entry.SourceNodeIndex >= 0 && !entryByNode.ContainsKey(entry.SourceNodeIndex))
                    entryByNode[entry.SourceNodeIndex] = entry;

            foreach (GltfDocumentNode wrapper in document._nodes)
            {
                if (!entryByNode.TryGetValue(wrapper.Node.Index, out GltfMesh entry)) continue;
                if (entry.MorphWeights != null) wrapper.MorphWeights = (float[])entry.MorphWeights.Clone();
                if (entry.InstanceTransforms != null) wrapper.InstanceTransforms = entry.InstanceTransforms;
            }

            // Remember where each loaded clip came from, so an untouched clip keeps its
            // original JSON on save.
            int sourceAnimations = rootJson?["animations"] is JsonArray animationArray ? animationArray.Count : 0;
            for (int i = 0; i < model.Animations.Count; i++)
                model.Animations[i].SourceAnimationIndex = i < sourceAnimations ? i : -1;

            // Remember where each loaded image came from, so an untouched image keeps its
            // original JSON on save.
            for (int i = 0; i < model.Images.Count; i++)
                model.Images[i].SourceImageIndex = model.Images[i].ImageIndex;

            // Remember where each loaded skin came from, so an untouched skin keeps its
            // original JSON on save.
            int sourceSkins = rootJson?["skins"] is JsonArray skinArray ? skinArray.Count : 0;
            for (int i = 0; i < model.Skins.Count; i++)
                model.Skins[i].SourceSkinIndex = i < sourceSkins ? i : -1;

            // Remember which KHR_lights_punctual table entries the loader attached to nodes,
            // so save can tell a removed light from a table entry no node uses.
            foreach (GltfLight light in model.Lights)
                if (light != null && light.SourceLightIndex >= 0) document._loadedLightSources.Add(light.SourceLightIndex);

            // Assign persistent editor identities before the document is used.
            document.LoadEditorIdentity();

            // Rebuild the Runtime view from the document and prove it matches the loader's view.
            document.SyncFromDocument(new List<GltfMesh>(model.Meshes));
            return document;
        }

        // ---- lookups -----------------------------------------------------------------------

        public GltfDocumentNode FindNode(int id) => _nodes.FirstOrDefault(n => n.Id == id);
        public GltfDocumentMesh FindMesh(int id) => _meshes.FirstOrDefault(m => m.Id == id);
        public GltfDocumentPrimitive FindPrimitive(int id) =>
            _meshes.SelectMany(m => m.Primitives).FirstOrDefault(p => p.Id == id);

        public int CountMeshUsers(int meshId)
        {
            GltfDocumentMesh mesh = FindMesh(meshId);
            if (mesh == null) return 0;
            return _nodes.Count(n => n.Mesh == mesh);
        }

        // ---- hierarchy queries ---------------------------------------------------------------

        // Direct children of a node in document order.
        public IReadOnlyList<GltfDocumentNode> GetChildren(int nodeId)
        {
            return NodeOrThrow(nodeId).ChildList.ToList();
        }

        // Parent, grandparent and so on, nearest first.
        public IReadOnlyList<GltfDocumentNode> GetAncestors(int nodeId)
        {
            var result = new List<GltfDocumentNode>();
            for (GltfDocumentNode node = NodeOrThrow(nodeId).Parent; node != null; node = node.Parent)
                result.Add(node);
            return result;
        }

        // Every descendant of a node, depth first, excluding the node itself.
        public IReadOnlyList<GltfDocumentNode> GetDescendants(int nodeId)
        {
            var result = new List<GltfDocumentNode>();
            CollectDescendants(NodeOrThrow(nodeId), result);
            return result;
        }

        // The node and every descendant.
        public IReadOnlyList<GltfDocumentNode> GetSubtree(int nodeId)
        {
            GltfDocumentNode node = NodeOrThrow(nodeId);
            var result = new List<GltfDocumentNode> { node };
            CollectDescendants(node, result);
            return result;
        }

        // Other nodes with the same parent. Scene roots are siblings of each other.
        public IReadOnlyList<GltfDocumentNode> GetSiblings(int nodeId)
        {
            GltfDocumentNode node = NodeOrThrow(nodeId);
            if (node.Parent == null)
                return _sceneRoots.Where(root => !ReferenceEquals(root, node)).ToList();
            return node.Parent.ChildList.Where(sibling => !ReferenceEquals(sibling, node)).ToList();
        }

        private GltfDocumentNode NodeOrThrow(int nodeId)
        {
            GltfDocumentNode node = FindNode(nodeId);
            if (node == null) throw new ArgumentException($"No node with id {nodeId}.", nameof(nodeId));
            return node;
        }

        private static void CollectDescendants(GltfDocumentNode node, List<GltfDocumentNode> result)
        {
            foreach (GltfDocumentNode child in node.ChildList)
            {
                result.Add(child);
                CollectDescendants(child, result);
            }
        }

        // ---- node operations ---------------------------------------------------------------

        public GltfDocumentNode AddNode(string name = null, int? parentId = null)
        {
            GltfDocumentNode parent = null;
            if (parentId.HasValue)
            {
                parent = FindNode(parentId.Value);
                if (parent == null) throw new ArgumentException($"No node with id {parentId.Value}.", nameof(parentId));
            }

            var wrapper = new GltfDocumentNode
            {
                Id = NewId(),
                EditId = NewEditId(),
                Node = new GltfNode
                {
                    Name = name ?? $"Node_{_nodes.Count}",
                    IsVisible = true
                },
                Parent = parent,
                IsSourceBacked = false
            };

            _nodes.Add(wrapper);
            if (parent != null) parent.ChildList.Add(wrapper);
            else _sceneRoots.Add(wrapper);

            SyncFromDocument();
            return wrapper;
        }

        // Moves a node under a new parent, or to the scene root when parentId is null.
        // By default the node keeps its world position, orientation and scale.
        public void SetParent(int nodeId, int? parentId, bool preserveWorldTransform = true)
        {
            GltfDocumentNode node = FindNode(nodeId);
            if (node == null) throw new ArgumentException($"No node with id {nodeId}.", nameof(nodeId));

            GltfDocumentNode parent = null;
            if (parentId.HasValue)
            {
                parent = FindNode(parentId.Value);
                if (parent == null) throw new ArgumentException($"No node with id {parentId.Value}.", nameof(parentId));
                if (parent == node) throw new InvalidOperationException("A node cannot be its own parent.");
                for (GltfDocumentNode walk = parent; walk != null; walk = walk.Parent)
                    if (walk == node) throw new InvalidOperationException($"Node {nodeId} cannot move under its own child.");
            }

            if (node.Parent == parent) return;

            if (preserveWorldTransform)
            {
                Model.UpdateWorldTransforms();
                Matrix nodeWorld = node.Node.WorldTransform;
                Matrix parentWorld = parent != null ? parent.Node.WorldTransform : Matrix.Identity;
                if (!Matrix.Invert(parentWorld, out Matrix inverseParent))
                    throw new InvalidOperationException("The new parent transform cannot be inverted.");
                Matrix local = nodeWorld * inverseParent;
                SetLocalTransform(node.Node, local);
            }

            _sceneRoots.Remove(node);
            node.Parent?.ChildList.Remove(node);
            node.Parent = parent;

            if (parent != null) parent.ChildList.Add(node);
            else _sceneRoots.Add(node);

            SyncFromDocument();
        }

        // Removes a node. Its children move up to its parent, or to the scene root when
        // the node was a root. Animation channels that target the node are disabled.
        public void RemoveNode(int nodeId)
        {
            GltfDocumentNode node = FindNode(nodeId);
            if (node == null) throw new ArgumentException($"No node with id {nodeId}.", nameof(nodeId));

            int removedIndex = node.Node.Index;

            foreach (GltfSkin skin in Model.Skins)
            {
                if (skin.JointIndices != null && skin.JointIndices.Contains(removedIndex))
                    throw new InvalidOperationException($"Node {nodeId} is a joint of skin '{skin.Name}'. Remove it from the skin first.");
                if (skin.SkeletonRootIndex == removedIndex)
                    throw new InvalidOperationException($"Node {nodeId} is the skeleton root of skin '{skin.Name}'. Clear the skeleton first.");
            }

            foreach (GltfLight light in Model.Lights)
                if (light != null && light.NodeIndex == removedIndex)
                    throw new InvalidOperationException($"Node {nodeId} carries light '{light.Name}'. Remove the light first.");

            List<GltfDocumentNode> children = new List<GltfDocumentNode>(node.ChildList);
            GltfDocumentNode parent = node.Parent;

            // Children move up to the grandparent (or root). Keep their world transforms.
            if (children.Count > 0)
            {
                Model.UpdateWorldTransforms();
                Matrix newParentWorld = parent != null ? parent.Node.WorldTransform : Matrix.Identity;
                if (!Matrix.Invert(newParentWorld, out Matrix inverseParent))
                    throw new InvalidOperationException("The parent transform cannot be inverted.");
                foreach (GltfDocumentNode child in children)
                {
                    Matrix childWorld = child.Node.WorldTransform;
                    SetLocalTransform(child.Node, childWorld * inverseParent);
                }
            }

            if (parent != null)
            {
                int at = parent.ChildList.IndexOf(node);
                parent.ChildList.RemoveAt(at);
                parent.ChildList.InsertRange(at, children);
            }
            else
            {
                int at = _sceneRoots.IndexOf(node);
                if (at >= 0)
                {
                    _sceneRoots.RemoveAt(at);
                    _sceneRoots.InsertRange(at, children);
                }
            }

            foreach (GltfDocumentNode child in children) child.Parent = parent;

            node.ChildList.Clear();
            node.Parent = null;
            _nodes.Remove(node);
            _identityChanged = true;

            RemapAnimationsAfterRemoval(removedIndex);
            SyncFromDocument();
        }

        public void AttachMesh(int nodeId, int meshId)
        {
            GltfDocumentNode node = FindNode(nodeId);
            if (node == null) throw new ArgumentException($"No node with id {nodeId}.", nameof(nodeId));
            GltfDocumentMesh mesh = FindMesh(meshId);
            if (mesh == null) throw new ArgumentException($"No mesh with id {meshId}.", nameof(meshId));

            node.Mesh = mesh;
            SyncFromDocument();
        }

        public void DetachMesh(int nodeId)
        {
            GltfDocumentNode node = FindNode(nodeId);
            if (node == null) throw new ArgumentException($"No node with id {nodeId}.", nameof(nodeId));
            if (node.Mesh == null) return;

            node.Mesh = null;
            node.MorphWeights = null;
            SyncFromDocument();
        }

        // Gives the node a private copy of its mesh, its primitives and its morph targets.
        // Every other node keeps using the shared mesh. Returns the new mesh id.
        public int MakeUniqueMesh(int nodeId)
        {
            GltfDocumentNode node = FindNode(nodeId);
            if (node == null) throw new ArgumentException($"No node with id {nodeId}.", nameof(nodeId));
            if (node.Mesh == null) throw new InvalidOperationException($"Node {nodeId} has no mesh.");

            GltfDocumentMesh copy = CopyMeshInternal(node.Mesh, node.Mesh.Name);
            _meshes.Add(copy);
            node.Mesh = copy;
            SyncFromDocument();
            return copy.Id;
        }

        // ---- mesh and primitive operations --------------------------------------------------

        public GltfDocumentMesh AddMesh(string name = null)
        {
            var mesh = new GltfDocumentMesh
            {
                Id = NewId(),
                EditId = NewEditId(),
                Name = name ?? $"Mesh_{_meshes.Count}",
                SourceMeshIndex = AllocateMeshIndex(),
                IsSourceBacked = false
            };
            _meshes.Add(mesh);
            SyncFromDocument();
            return mesh;
        }

        public GltfDocumentPrimitive AddPrimitive(int meshId, GltfVertex[] vertices, int[] indices,
            int materialIndex = -1, List<GltfMorphTarget> morphTargets = null)
        {
            GltfDocumentMesh mesh = FindMesh(meshId);
            if (mesh == null) throw new ArgumentException($"No mesh with id {meshId}.", nameof(meshId));
            if (vertices == null || vertices.Length == 0) throw new ArgumentException("Vertices are required.", nameof(vertices));
            if (indices == null || indices.Length == 0) throw new ArgumentException("Indices are required.", nameof(indices));

            ValidateIndices(indices, vertices.Length);
            ValidateMorphTargets(morphTargets, vertices.Length);

            var primitive = new GltfDocumentPrimitive
            {
                Id = NewId(),
                EditId = NewEditId(),
                Mesh = mesh,
                SourcePrimitiveIndex = mesh.Primitives.Count,
                Vertices = vertices,
                Indices = indices,
                MorphTargets = morphTargets,
                MaterialIndex = materialIndex,
                MaterialName = materialIndex >= 0 && materialIndex < Model.Materials.Count
                    ? Model.Materials[materialIndex].Name
                    : null,
                HasDeclaredNormals = true,
                IsSourceBacked = false
            };
            primitive.MarkEdited();
            mesh.Primitives.Add(primitive);

            SyncFromDocument();
            return primitive;
        }

        public void RemovePrimitive(int primitiveId)
        {
            GltfDocumentPrimitive primitive = FindPrimitive(primitiveId);
            if (primitive == null) throw new ArgumentException($"No primitive with id {primitiveId}.", nameof(primitiveId));

            GltfDocumentMesh mesh = primitive.Mesh;
            if (mesh.Primitives.Count <= 1)
                throw new InvalidOperationException($"Primitive {primitiveId} is the last primitive of mesh {mesh.Id}. Remove the mesh instead.");
            if (_nodes.Any(n => n.Mesh == mesh))
                throw new InvalidOperationException($"Mesh {mesh.Id} is used by {CountMeshUsers(mesh.Id)} node(s). Detach or remove them first.");

            mesh.Primitives.Remove(primitive);
            _identityChanged = true;
            SyncFromDocument();
        }

        public void RemoveMesh(int meshId)
        {
            GltfDocumentMesh mesh = FindMesh(meshId);
            if (mesh == null) throw new ArgumentException($"No mesh with id {meshId}.", nameof(meshId));

            int users = CountMeshUsers(meshId);
            if (users > 0) throw new InvalidOperationException($"Mesh {meshId} is used by {users} node(s). Detach or remove them first.");

            _meshes.Remove(mesh);
            _identityChanged = true;
            SyncFromDocument();
        }

        // Writes a preserved local matrix as TRS when the matrix can be decomposed, so
        // node transform animation channels keep a valid TRS target. Otherwise it keeps
        // the local matrix.
        private static void SetLocalTransform(GltfNode node, Matrix local)
        {
            if (Matrix.Decompose(local, out Vector3 scale, out Quaternion rotation, out Vector3 translation))
            {
                float lengthSquared = rotation.LengthSquared();
                if (lengthSquared < 1e-12f) rotation = Quaternion.Identity;
                else if (MathF.Abs(lengthSquared - 1f) > 1e-6f) rotation = Quaternion.Normalize(rotation);

                node.HasAuthoredMatrix = false;
                node.Translation = translation;
                node.Rotation = rotation;
                node.Scale = scale;
                node.UpdateLocalTransform();
            }
            else
            {
                node.HasAuthoredMatrix = true;
                node.LocalTransform = local;
            }
        }

        // Rebuilds links, the Runtime view and world transforms after direct edits to
        // document data (for example primitive.Vertices after MarkEdited).
        public void Refresh() => SyncFromDocument();

        // ---- image data --------------------------------------------------------------------

        // Replaces the bytes of an existing image. The caller encodes the image (PNG or JPEG);
        // Core only checks the magic bytes and stores the data.
        public void SetImageData(int imageIndex, byte[] bytes, string mimeType)
        {
            ValidateImage(imageIndex, bytes, mimeType);
            GltfImage image = Model.Images.FirstOrDefault(i => i.ImageIndex == imageIndex);
            if (image == null) throw new ArgumentException($"No image with index {imageIndex}.", nameof(imageIndex));

            // Copy the caller's buffer. The caller may reuse or change its array after
            // the call; the document keeps its own bytes.
            byte[] copy = (byte[])bytes.Clone();
            image.Bytes = copy;
            image.MimeType = mimeType;
            _imageBytes[imageIndex] = copy;
            _imageMime[imageIndex] = mimeType;
        }

        // Adds a new image from caller-supplied encoded bytes. Returns the image index.
        public int AddImage(byte[] bytes, string mimeType, string name = null)
        {
            int index = Model.Images.Count;
            ValidateImage(index, bytes, mimeType);

            // Copy the caller's buffer, as SetImageData does.
            byte[] copy = (byte[])bytes.Clone();
            Model.Images.Add(new GltfImage
            {
                ImageIndex = index,
                EditId = NewEditId(),
                Name = name ?? $"Image_{index}",
                MimeType = mimeType,
                Bytes = copy
            });
            _imageBytes[index] = copy;
            _imageMime[index] = mimeType;
            return index;
        }

        // Removes an unused image. Later images move down one index, and textures that
        // name later images are renumbered. A used image is rejected.
        public void RemoveImage(int imageIndex)
        {
            int position = Model.Images.FindIndex(i => i.ImageIndex == imageIndex);
            if (position < 0)
                throw new ArgumentOutOfRangeException(nameof(imageIndex), $"No image with index {imageIndex}.");

            int uses = Model.Textures.Count(t => t.Source == imageIndex);
            if (uses > 0)
                throw new InvalidOperationException(
                    $"Image {imageIndex} is used by {uses} texture(s). Remove those textures first.");

            Model.Images.RemoveAt(position);
            _identityChanged = true;
            foreach (GltfImage image in Model.Images)
                if (image.ImageIndex > imageIndex) image.ImageIndex--;

            foreach (GltfTexture texture in Model.Textures)
                if (texture.Source.HasValue && texture.Source.Value > imageIndex)
                    texture.Source = texture.Source.Value - 1;

            var bytes = new Dictionary<int, byte[]>();
            var mimes = new Dictionary<int, string>();
            foreach (KeyValuePair<int, byte[]> pair in _imageBytes)
            {
                if (pair.Key < imageIndex)
                {
                    bytes[pair.Key] = pair.Value;
                    mimes[pair.Key] = _imageMime[pair.Key];
                }
                else if (pair.Key > imageIndex)
                {
                    bytes[pair.Key - 1] = pair.Value;
                    mimes[pair.Key - 1] = _imageMime[pair.Key];
                }
            }
            _imageBytes.Clear();
            _imageMime.Clear();
            foreach (KeyValuePair<int, byte[]> pair in bytes) _imageBytes[pair.Key] = pair.Value;
            foreach (KeyValuePair<int, string> pair in mimes) _imageMime[pair.Key] = pair.Value;
        }

        private static void ValidateImage(int imageIndex, byte[] bytes, string mimeType)
        {
            if (bytes == null || bytes.Length == 0) throw new ArgumentException("Image bytes are required.", nameof(bytes));
            if (mimeType == "image/png")
            {
                if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47 ||
                    bytes[4] != 0x0D || bytes[5] != 0x0A || bytes[6] != 0x1A || bytes[7] != 0x0A)
                    throw new ArgumentException($"Image {imageIndex} bytes are not a PNG.", nameof(bytes));
            }
            else if (mimeType == "image/jpeg")
            {
                if (bytes.Length < 3 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF)
                    throw new ArgumentException($"Image {imageIndex} bytes are not a JPEG.", nameof(bytes));
            }
            else
            {
                throw new ArgumentException($"Unsupported image mime type '{mimeType}'. Use image/png or image/jpeg.", nameof(mimeType));
            }
        }

        // ---- validation --------------------------------------------------------------------

        public IReadOnlyList<GltfValidationIssue> Validate()
        {
            var issues = new List<GltfValidationIssue>();

            if (Model.Nodes.Count != _nodes.Count)
                issues.Add(Error($"Model.Nodes has {Model.Nodes.Count} entries, document has {_nodes.Count} nodes."));

            for (int i = 0; i < _nodes.Count; i++)
            {
                GltfDocumentNode node = _nodes[i];
                if (node.Node.Index != i)
                    issues.Add(Error($"Node id {node.Id} has index {node.Node.Index}, expected {i}."));
                if (i < Model.Nodes.Count && !ReferenceEquals(Model.Nodes[i], node.Node))
                    issues.Add(Error($"Model.Nodes[{i}] is not the document node {node.Id}."));

                if (node.Parent != null)
                {
                    if (node.Node.ParentIndex != node.Parent.Node.Index)
                        issues.Add(Error($"Node id {node.Id} ParentIndex is {node.Node.ParentIndex}, parent {node.Parent.Id} is at {node.Parent.Node.Index}."));
                    if (!node.Parent.ChildList.Contains(node))
                        issues.Add(Error($"Parent {node.Parent.Id} does not list child {node.Id}."));
                    if (_sceneRoots.Contains(node))
                        issues.Add(Error($"Node id {node.Id} is in the scene roots and also has a parent."));
                }
                else if (node.Node.ParentIndex != -1)
                {
                    issues.Add(Error($"Node id {node.Id} has no parent object but ParentIndex {node.Node.ParentIndex}."));
                }

                foreach (GltfDocumentNode child in node.ChildList)
                {
                    if (child.Parent != node)
                        issues.Add(Error($"Node id {node.Id} lists child {child.Id} whose parent is another node."));
                    if (!_nodes.Contains(child))
                        issues.Add(Error($"Node id {node.Id} lists child {child.Id} that is not in the document."));
                }

                // A walk to the root proves there is no cycle.
                var seen = new HashSet<GltfDocumentNode>();
                for (GltfDocumentNode walk = node; walk != null; walk = walk.Parent)
                {
                    if (!seen.Add(walk))
                    {
                        issues.Add(Error($"Node id {node.Id} sits on a parent cycle."));
                        break;
                    }
                }

                if (node.Mesh != null)
                {
                    if (!_meshes.Contains(node.Mesh))
                        issues.Add(Error($"Node id {node.Id} uses mesh {node.Mesh.Id} that is not in the document."));
                    if (node.Node.MeshIndex != node.Mesh.SourceMeshIndex)
                        issues.Add(Error($"Node id {node.Id} MeshIndex {node.Node.MeshIndex} does not match mesh {node.Mesh.Id} source index {node.Mesh.SourceMeshIndex}."));
                }
                else if (node.Node.MeshIndex.HasValue)
                {
                    issues.Add(Error($"Node id {node.Id} has MeshIndex {node.Node.MeshIndex} but no mesh."));
                }

                if (node.Node.SkinIndex.HasValue &&
                    (node.Node.SkinIndex.Value < 0 || node.Node.SkinIndex.Value >= Model.Skins.Count))
                    issues.Add(Error($"Node id {node.Id} has skin index {node.Node.SkinIndex.Value}, model has {Model.Skins.Count} skins."));

                if (node.MorphWeights != null && node.Mesh != null)
                {
                    int targets = node.Mesh.Primitives.Count > 0 ? node.Mesh.Primitives[0].MorphTargets?.Count ?? 0 : 0;
                    if (node.MorphWeights.Length > targets)
                        issues.Add(Error($"Node id {node.Id} has {node.MorphWeights.Length} morph weights, mesh {node.Mesh.Id} has {targets} targets."));
                }
            }

            foreach (GltfDocumentNode root in _sceneRoots)
            {
                if (!_nodes.Contains(root))
                    issues.Add(Error($"Scene roots contain node {root.Id} that is not in the document."));
                if (root.Parent != null)
                    issues.Add(Error($"Scene root node {root.Id} has a parent."));
                if (!Model.RootNodeIndices.Contains(root.Node.Index))
                    issues.Add(Error($"Scene root node {root.Id} is missing from Model.RootNodeIndices."));
            }
            foreach (int index in Model.RootNodeIndices)
            {
                if (index < 0 || index >= _nodes.Count)
                    issues.Add(Error($"Model.RootNodeIndices has out-of-range index {index}."));
                else if (_nodes[index].Parent != null)
                    issues.Add(Error($"Model root index {index} names a node that has a parent."));
            }

            foreach (GltfDocumentMesh mesh in _meshes)
            {
                if (mesh.Primitives.Count == 0)
                    issues.Add(Error($"Mesh id {mesh.Id} has no primitives."));

                foreach (GltfDocumentPrimitive primitive in mesh.Primitives)
                {
                    if (primitive.Mesh != mesh)
                        issues.Add(Error($"Primitive id {primitive.Id} belongs to mesh {mesh.Id} but names another mesh."));
                    if (primitive.Vertices == null || primitive.Vertices.Length == 0)
                    {
                        issues.Add(Error($"Primitive id {primitive.Id} has no vertices."));
                        continue;
                    }
                    if (primitive.Indices == null)
                    {
                        issues.Add(Error($"Primitive id {primitive.Id} has no indices."));
                    }
                    else
                    {
                        for (int k = 0; k < primitive.Indices.Length; k++)
                        {
                            if (primitive.Indices[k] < 0 || primitive.Indices[k] >= primitive.Vertices.Length)
                            {
                                issues.Add(Error($"Primitive id {primitive.Id} index {primitive.Indices[k]} at {k} is outside 0..{primitive.Vertices.Length - 1}."));
                                break;
                            }
                        }
                    }
                    if (primitive.MaterialIndex >= Model.Materials.Count || primitive.MaterialIndex < -1)
                        issues.Add(Error($"Primitive id {primitive.Id} names material {primitive.MaterialIndex}, model has {Model.Materials.Count} materials."));
                    if (primitive.MorphTargets != null)
                    {
                        for (int t = 0; t < primitive.MorphTargets.Count; t++)
                        {
                            GltfMorphTarget target = primitive.MorphTargets[t];
                            if (target == null)
                            {
                                issues.Add(Error($"Primitive id {primitive.Id} morph target {t} is null."));
                                continue;
                            }
                            if (target.Positions != null && target.Positions.Length != primitive.Vertices.Length)
                                issues.Add(Error($"Primitive id {primitive.Id} morph target {t} positions length {target.Positions.Length} != vertices {primitive.Vertices.Length}."));
                            if (target.Normals != null && target.Normals.Length != primitive.Vertices.Length)
                                issues.Add(Error($"Primitive id {primitive.Id} morph target {t} normals length {target.Normals.Length} != vertices {primitive.Vertices.Length}."));
                        }
                    }
                }
            }

            // The Runtime-facing list must have exactly one entry per primitive per user node.
            int expectedEntries = 0;
            foreach (GltfDocumentMesh mesh in _meshes)
            {
                int users = CountMeshUsers(mesh.Id);
                if (users == 0) users = 1; // an unattached mesh still gets one entry
                expectedEntries += users * mesh.Primitives.Count;
            }
            if (Model.Meshes.Count != expectedEntries)
                issues.Add(Error($"Model.Meshes has {Model.Meshes.Count} entries, expected {expectedEntries}."));

            var meshById = _meshes.ToDictionary(m => m.Id);
            foreach (GltfMesh entry in Model.Meshes)
            {
                if (!meshById.TryGetValue(entry.DocumentMeshId, out GltfDocumentMesh owner))
                {
                    issues.Add(Error($"Runtime mesh '{entry.Name}' names document mesh {entry.DocumentMeshId} that does not exist."));
                    continue;
                }
                if (!owner.Primitives.Any(p => p.Id == entry.DocumentPrimitiveId))
                    issues.Add(Error($"Runtime mesh '{entry.Name}' names primitive {entry.DocumentPrimitiveId} that is not in mesh {owner.Id}."));
                if (entry.DocumentNodeId >= 0)
                {
                    GltfDocumentNode node = FindNode(entry.DocumentNodeId);
                    if (node == null || node.Mesh != owner)
                        issues.Add(Error($"Runtime mesh '{entry.Name}' names node {entry.DocumentNodeId} that does not use mesh {owner.Id}."));
                    if (entry.SourceNodeIndex != (node?.Node.Index ?? -1))
                        issues.Add(Error($"Runtime mesh '{entry.Name}' SourceNodeIndex {entry.SourceNodeIndex} does not match node index."));
                }
            }

            // Material texture references.
            for (int m = 0; m < Model.Materials.Count; m++)
            {
                GltfMaterial material = Model.Materials[m];
                if (material == null)
                {
                    issues.Add(Error($"Material {m} is null."));
                    continue;
                }
                foreach (MaterialTextureSlot slot in MaterialTextureSlots)
                {
                    GltfTextureRef reference = slot.Get(material);
                    if (reference == null || reference.TextureIndex < 0) continue;
                    if (reference.TextureIndex >= Model.Textures.Count)
                        issues.Add(Error($"Material {m} '{material.Name}' texture '{slot.Property}' names texture {reference.TextureIndex}, model has {Model.Textures.Count} textures."));
                }
            }

            // Texture to image and sampler references.
            for (int t = 0; t < Model.Textures.Count; t++)
            {
                GltfTexture texture = Model.Textures[t];
                if (texture == null)
                {
                    issues.Add(Error($"Texture {t} is null."));
                    continue;
                }
                if (texture.Index != t)
                    issues.Add(Error($"Texture {t} has index {texture.Index}."));
                if (texture.Source.HasValue && (texture.Source.Value < 0 || texture.Source.Value >= Model.Images.Count))
                    issues.Add(Error($"Texture {t} names image {texture.Source.Value}, model has {Model.Images.Count} images."));
                if (texture.Sampler.HasValue && (texture.Sampler.Value < 0 || texture.Sampler.Value >= Model.Samplers.Count))
                    issues.Add(Error($"Texture {t} names sampler {texture.Sampler.Value}, model has {Model.Samplers.Count} samplers."));
            }

            for (int i = 0; i < Model.Images.Count; i++)
            {
                if (Model.Images[i] == null) issues.Add(Error($"Image {i} is null."));
                else if (Model.Images[i].ImageIndex != i)
                    issues.Add(Error($"Image {i} has index {Model.Images[i].ImageIndex}."));
            }

            // Skin joints, inverse bind matrices and skeleton root.
            foreach (GltfSkin skin in Model.Skins)
            {
                if (skin == null)
                {
                    issues.Add(Error("A skin entry is null."));
                    continue;
                }
                int joints = skin.JointIndices?.Count ?? 0;
                if (skin.JointIndices != null)
                {
                    for (int j = 0; j < skin.JointIndices.Count; j++)
                    {
                        int joint = skin.JointIndices[j];
                        if (joint < 0 || joint >= _nodes.Count)
                        {
                            issues.Add(Error($"Skin '{skin.Name}' joint {j} names node {joint}, model has {_nodes.Count} nodes."));
                            break;
                        }
                    }
                }
                if (skin.InverseBindMatrices != null && skin.InverseBindMatrices.Count > 0 &&
                    skin.InverseBindMatrices.Count != joints)
                    issues.Add(Error($"Skin '{skin.Name}' has {skin.InverseBindMatrices.Count} inverse bind matrices for {joints} joints."));
                if (skin.SkeletonRootIndex.HasValue &&
                    (skin.SkeletonRootIndex.Value < 0 || skin.SkeletonRootIndex.Value >= _nodes.Count))
                    issues.Add(Error($"Skin '{skin.Name}' skeleton root {skin.SkeletonRootIndex.Value} is outside 0..{_nodes.Count - 1}."));
            }

            // Punctual lights: each light has one node, and a node carries at most one light.
            var litNodes = new HashSet<int>();
            for (int i = 0; i < Model.Lights.Count; i++)
            {
                GltfLight light = Model.Lights[i];
                if (light == null)
                {
                    issues.Add(Error($"Light {i} is null."));
                    continue;
                }
                if (light.NodeIndex < 0 || light.NodeIndex >= _nodes.Count)
                    issues.Add(Error($"Light '{light.Name}' names node {light.NodeIndex}, model has {_nodes.Count} nodes."));
                else if (!litNodes.Add(light.NodeIndex))
                    issues.Add(Error($"Node {light.NodeIndex} carries more than one light."));

                if (!float.IsFinite(light.Color.X) || !float.IsFinite(light.Color.Y) || !float.IsFinite(light.Color.Z) ||
                    !float.IsFinite(light.Intensity) || !float.IsFinite(light.Range) ||
                    !float.IsFinite(light.InnerConeAngle) || !float.IsFinite(light.OuterConeAngle))
                    issues.Add(Error($"Light '{light.Name}' has a non-finite value."));
                else if (light.Intensity < 0f || light.Range < 0f)
                    issues.Add(Error($"Light '{light.Name}' has a negative intensity or range."));
                else if (light.Type == GltfLightType.Spot &&
                         (light.InnerConeAngle < 0f || light.OuterConeAngle > MathF.PI / 2f ||
                          light.InnerConeAngle > light.OuterConeAngle))
                    issues.Add(Error(
                        $"Light '{light.Name}' spot cone inner {light.InnerConeAngle} / outer {light.OuterConeAngle} is outside the KHR_lights_punctual domain."));
            }

            // Animation channel targets, including KHR_animation_pointer targets.
            foreach (GltfAnimation animation in Model.Animations)
            {
                if (animation == null)
                {
                    issues.Add(Error("An animation entry is null."));
                    continue;
                }
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel == null)
                    {
                        issues.Add(Error($"Animation '{animation.Name}' has a null channel."));
                        continue;
                    }
                    if (channel.Pointer != null)
                    {
                        if (TryParsePointerIndex(channel.Pointer, "/nodes/", out int pointerNode) && pointerNode >= _nodes.Count)
                            issues.Add(Error($"Animation '{animation.Name}' pointer '{channel.Pointer}' names node {pointerNode}, model has {_nodes.Count} nodes."));
                        if (TryParsePointerIndex(channel.Pointer, "/materials/", out int pointerMaterial) && pointerMaterial >= Model.Materials.Count)
                            issues.Add(Error($"Animation '{animation.Name}' pointer '{channel.Pointer}' names material {pointerMaterial}, model has {Model.Materials.Count} materials."));
                        if (channel.PointerIsVisibility && channel.PointerNodeIndex < 0)
                            issues.Add(Error($"Animation '{animation.Name}' visibility pointer has no target node."));
                        if (channel.PointerIsVisibility && channel.PointerNodeIndex >= _nodes.Count)
                            issues.Add(Error($"Animation '{animation.Name}' visibility pointer names node {channel.PointerNodeIndex}, model has {_nodes.Count} nodes."));
                        if (channel.PointerMaterial >= Model.Materials.Count)
                            issues.Add(Error($"Animation '{animation.Name}' pointer names material {channel.PointerMaterial}, model has {Model.Materials.Count} materials."));
                    }
                    else if (channel.NodeIndex >= _nodes.Count)
                    {
                        issues.Add(Error($"Animation '{animation.Name}' channel '{channel.Path}' names node {channel.NodeIndex}, model has {_nodes.Count} nodes."));
                    }
                }
            }

            // Variant mappings name materials too.
            foreach (GltfDocumentMesh mesh in _meshes)
            {
                foreach (GltfDocumentPrimitive primitive in mesh.Primitives)
                {
                    if (primitive.VariantMappings == null) continue;
                    foreach (GltfVariantMapping mapping in primitive.VariantMappings)
                    {
                        if (mapping == null) continue;
                        if (mapping.Material < 0 || mapping.Material >= Model.Materials.Count)
                            issues.Add(Error($"Primitive id {primitive.Id} variant mapping names material {mapping.Material}, model has {Model.Materials.Count} materials."));
                    }
                }
            }

            return issues;
        }

        // ---- internals ---------------------------------------------------------------------

        private int NewId() => _nextId++;

        private int AllocateMeshIndex()
        {
            int next = RootJson?["meshes"] is JsonArray sourceMeshes ? sourceMeshes.Count : 0;
            foreach (GltfDocumentMesh mesh in _meshes)
                if (mesh.SourceMeshIndex >= next) next = mesh.SourceMeshIndex + 1;
            return next;
        }

        // Rebuilds links, the Runtime-facing Model view and world transforms from the document.
        // The loader's own entries are passed once at load so the rebuild can be compared with them.
        private void SyncFromDocument(List<GltfMesh> loaderEntries = null)
        {
            Model.Nodes.Clear();
            for (int i = 0; i < _nodes.Count; i++)
            {
                _nodes[i].Node.Index = i;
                _nodes[i].Node.DocumentNodeId = _nodes[i].Id;
                _nodes[i].Node.DocumentNodeEditId = _nodes[i].EditId;
                Model.Nodes.Add(_nodes[i].Node);
            }

            foreach (GltfDocumentNode node in _nodes)
            {
                node.Node.ParentIndex = node.Parent != null ? node.Parent.Node.Index : -1;
                node.Node.Children.Clear();
                foreach (GltfDocumentNode child in node.ChildList) node.Node.Children.Add(child.Node.Index);
                node.Node.MeshIndex = node.Mesh != null ? node.Mesh.SourceMeshIndex : null;
            }

            Model.RootNodeIndices ??= new List<int>();
            Model.RootNodeIndices.Clear();
            foreach (GltfDocumentNode root in _sceneRoots) Model.RootNodeIndices.Add(root.Node.Index);

            RebuildModelView(loaderEntries);
            Model.UpdateWorldTransforms();
            RelinkAnimationWeights();
        }

        private void RebuildModelView(List<GltfMesh> loaderEntries = null)
        {
            var built = new List<GltfMesh>(Model.Meshes.Count);

            foreach (GltfDocumentMesh docMesh in _meshes)
            {
                var users = new List<GltfDocumentNode>();
                foreach (GltfDocumentNode node in _nodes)
                    if (node.Mesh == docMesh) users.Add(node);

                foreach (GltfDocumentPrimitive primitive in docMesh.Primitives)
                {
                    if (primitive.Vertices == null || primitive.Vertices.Length == 0) continue;

                    if (users.Count == 0)
                    {
                        built.Add(BuildRuntimeMesh(docMesh, primitive, null, docMesh.Name, built.Count));
                        continue;
                    }

                    for (int inst = 0; inst < users.Count; inst++)
                    {
                        GltfDocumentNode node = users[inst];
                        string name = inst == 0 ? docMesh.Name : $"{docMesh.Name} [{node.Node.Name ?? "unattached"}]";
                        built.Add(BuildRuntimeMesh(docMesh, primitive, node, name, built.Count));
                    }
                }
            }

            if (loaderEntries != null && !SameMeshView(built, loaderEntries))
                Log.Line($"[document] rebuilt Runtime mesh view differs from loader entries ({built.Count} vs {loaderEntries.Count})");

            Model.Meshes.Clear();
            Model.Meshes.AddRange(built);
        }

        private GltfMesh BuildRuntimeMesh(GltfDocumentMesh docMesh, GltfDocumentPrimitive primitive,
            GltfDocumentNode node, string name, int meshIndex)
        {
            GltfVertex[] vertices = primitive.Vertices;
            float[] weights = null;
            float[] restWeights = null;

            if (primitive.HasMorphTargets)
            {
                weights = GltfLoader.BuildAuthoredWeights(primitive.MorphTargets.Count,
                    docMesh.DefaultMorphWeights, node?.MorphWeights);
                vertices = (GltfVertex[])primitive.Vertices.Clone();
                GltfLoader.ApplyMorphWeightsToVertices(vertices, primitive.Vertices, primitive.MorphTargets, weights);
                restWeights = (float[])weights.Clone();
            }

            int materialIndex = primitive.MaterialIndex;
            string materialName = materialIndex >= 0 && materialIndex < Model.Materials.Count
                ? Model.Materials[materialIndex].Name
                : null;

            return new GltfMesh
            {
                Name = name,
                MeshIndex = meshIndex,
                SourceMeshIndex = docMesh.SourceMeshIndex,
                SourcePrimitiveIndex = primitive.SourcePrimitiveIndex,
                SourceNodeIndex = node?.Node.Index ?? -1,
                SkinIndex = node?.Node.SkinIndex ?? -1,
                MaterialIndex = materialIndex,
                DefaultMaterialIndex = materialIndex,
                MaterialName = materialName,
                Vertices = vertices,
                Indices = primitive.Indices,
                MorphTargets = primitive.HasMorphTargets ? primitive.MorphTargets : null,
                MorphWeights = weights,
                MorphRestWeights = restWeights,
                MorphBaseVertices = primitive.HasMorphTargets ? primitive.Vertices : null,
                HasDeclaredNormals = primitive.HasDeclaredNormals,
                HasTexCoord0 = primitive.HasTexCoord0,
                HasTexCoord1 = primitive.HasTexCoord1,
                HasVertexColors = primitive.HasVertexColors,
                HasDeclaredTangents = primitive.HasDeclaredTangents,
                HasSkinAttributes = primitive.HasSkinAttributes,
                VariantMappings = primitive.VariantMappings,
                InstanceTransforms = node?.InstanceTransforms != null ? new List<Matrix>(node.InstanceTransforms) : null,
                DocumentNodeId = node?.Id ?? -1,
                DocumentMeshId = docMesh.Id,
                DocumentPrimitiveId = primitive.Id,
                DocumentNodeEditId = node?.EditId ?? -1,
                DocumentMeshEditId = docMesh.EditId,
                DocumentPrimitiveEditId = primitive.EditId
            };
        }

        // Compares the rebuilt view with the loader's own entries, field by field where it matters.
        private static bool SameMeshView(List<GltfMesh> a, List<GltfMesh> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                GltfMesh x = a[i], y = b[i];
                if (x.Name != y.Name || x.SourceMeshIndex != y.SourceMeshIndex ||
                    x.SourcePrimitiveIndex != y.SourcePrimitiveIndex ||
                    x.SourceNodeIndex != y.SourceNodeIndex || x.SkinIndex != y.SkinIndex ||
                    x.MaterialIndex != y.MaterialIndex || x.MaterialName != y.MaterialName ||
                    x.HasDeclaredNormals != y.HasDeclaredNormals || x.HasTexCoord0 != y.HasTexCoord0 ||
                    x.HasTexCoord1 != y.HasTexCoord1 || x.HasVertexColors != y.HasVertexColors ||
                    x.HasDeclaredTangents != y.HasDeclaredTangents || x.HasSkinAttributes != y.HasSkinAttributes ||
                    x.MorphTargets?.Count != y.MorphTargets?.Count ||
                    (x.Indices?.Length ?? 0) != (y.Indices?.Length ?? 0) ||
                    (x.Vertices?.Length ?? 0) != (y.Vertices?.Length ?? 0))
                    return false;
            }
            return true;
        }

        private void RelinkAnimationWeights()
        {
            foreach (GltfAnimation animation in Model.Animations)
            {
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel.Pointer != null || channel.Path != "weights") continue;
                    channel.WeightMeshIndices ??= new List<int>();
                    channel.WeightMeshIndices.Clear();
                    if (channel.NodeIndex < 0) continue;
                    foreach (GltfMesh mesh in Model.Meshes)
                        if (mesh.HasMorphTargets && mesh.SourceNodeIndex == channel.NodeIndex)
                            channel.WeightMeshIndices.Add(mesh.MeshIndex);
                }
            }
        }

        // After a node is removed, later nodes move down one index. Channels that target the
        // removed node are disabled; channels on later nodes and their pointer text are remapped.
        private void RemapAnimationsAfterRemoval(int removedIndex)
        {
            // Skin joint and skeleton indices name nodes too.
            foreach (GltfSkin skin in Model.Skins)
            {
                if (skin.JointIndices != null)
                    for (int i = 0; i < skin.JointIndices.Count; i++)
                        if (skin.JointIndices[i] > removedIndex) skin.JointIndices[i]--;
                if (skin.SkeletonRootIndex.HasValue && skin.SkeletonRootIndex.Value > removedIndex)
                    skin.SkeletonRootIndex--;
            }

            foreach (GltfLight light in Model.Lights)
                if (light != null && light.NodeIndex > removedIndex) light.NodeIndex--;

            foreach (GltfAnimation animation in Model.Animations)
            {
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel.Pointer != null)
                    {
                        if (channel.PointerIsVisibility)
                            channel.PointerNodeIndex = RemapNodeIndex(channel.PointerNodeIndex, removedIndex);
                        channel.Pointer = RemapNodePointer(channel.Pointer, removedIndex);
                        if (channel.Pointer == null)
                        {
                            channel.PointerIsVisibility = false;
                            channel.PointerNodeIndex = -1;
                            channel.PointerIsUvTransform = false;
                            channel.PointerMaterial = -1;
                        }
                    }
                    else if (channel.NodeIndex >= 0)
                    {
                        channel.NodeIndex = RemapNodeIndex(channel.NodeIndex, removedIndex);
                    }
                }
            }
        }

        private static int RemapNodeIndex(int index, int removedIndex)
        {
            if (index == removedIndex) return -1;
            return index > removedIndex ? index - 1 : index;
        }

        private static string RemapNodePointer(string pointer, int removedIndex)
        {
            const string prefix = "/nodes/";
            if (pointer == null || !pointer.StartsWith(prefix, StringComparison.Ordinal)) return pointer;

            int start = prefix.Length;
            int end = pointer.IndexOf('/', start);
            string number = end < 0 ? pointer.Substring(start) : pointer.Substring(start, end - start);
            if (!int.TryParse(number, out int index)) return pointer;

            int mapped = RemapNodeIndex(index, removedIndex);
            if (mapped < 0) return null;
            if (mapped == index) return pointer;

            return prefix + mapped.ToString() + (end < 0 ? string.Empty : pointer.Substring(end));
        }

        private static List<GltfMorphTarget> CloneMorphTargets(List<GltfMorphTarget> source)
        {
            if (source == null) return null;
            var copy = new List<GltfMorphTarget>(source.Count);
            foreach (GltfMorphTarget target in source)
            {
                if (target == null)
                {
                    copy.Add(null);
                    continue;
                }
                copy.Add(new GltfMorphTarget
                {
                    Name = target.Name,
                    Positions = target.Positions != null ? (Vector3[])target.Positions.Clone() : null,
                    Normals = target.Normals != null ? (Vector3[])target.Normals.Clone() : null
                });
            }
            return copy;
        }

        private static void ValidateIndices(int[] indices, int vertexCount)
        {
            for (int i = 0; i < indices.Length; i++)
                if (indices[i] < 0 || indices[i] >= vertexCount)
                    throw new ArgumentException($"Index {indices[i]} at {i} is outside 0..{vertexCount - 1}.", nameof(indices));
        }

        private static void ValidateMorphTargets(List<GltfMorphTarget> targets, int vertexCount)
        {
            if (targets == null) return;
            for (int t = 0; t < targets.Count; t++)
            {
                GltfMorphTarget target = targets[t];
                if (target == null) throw new ArgumentException($"Morph target {t} is null.", nameof(targets));
                if (target.Positions != null && target.Positions.Length != vertexCount)
                    throw new ArgumentException($"Morph target {t} positions length {target.Positions.Length} != vertices {vertexCount}.", nameof(targets));
                if (target.Normals != null && target.Normals.Length != vertexCount)
                    throw new ArgumentException($"Morph target {t} normals length {target.Normals.Length} != vertices {vertexCount}.", nameof(targets));
            }
        }

        private static GltfValidationIssue Error(string message) =>
            new GltfValidationIssue { Severity = GltfIssueSeverity.Error, Message = message };
    }
}
