using System;
using System.Collections.Generic;
using System.Linq;
using MonoGame.Motils.Gltf.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Runtime updates driven by Core document edits.
    // CPU data changes (mesh, material, image) can be made on any thread. GPU objects
    // (buffers, textures) are only created, changed or disposed by ApplyPendingUpdates,
    // which the runtime and actor call on the draw thread at the start of Update and Draw.
    public partial class RuntimeModel
    {
        private readonly Queue<Action> _pendingUpdates = new Queue<Action>();
        private bool _applyingUpdates;

        // The device used for geometry buffer uploads. Set by GLTFLoader.
        public GraphicsDevice Device { get; internal set; }

        // Shared GPU resource pool this model borrows textures and geometry from. Null for
        // hand-built models, which own their resources directly. Set by GLTFLoader.
        internal GltfResourcePool ResourcePool { get; set; }

        public int PendingUpdateCount => _pendingUpdates.Count;

        // Loader-supplied hooks. They read the Core model this RuntimeModel was built from.
        public Func<GltfVertex[], VertexPositionColorNormalTextureTangentWeights[]> ConvertVertices { get; set; }
        public Action<int, GltfImage> ReloadImage { get; set; }

        // Queues one update. The action runs at the start of the next Update or Draw
        // (GltfRuntime.FlushUpdates, GltfActor.Update, GltfActor.Draw).
        public void QueueUpdate(Action update)
        {
            if (update == null) throw new ArgumentNullException(nameof(update));
            _pendingUpdates.Enqueue(update);
        }

        // Runs every queued update in order on the calling thread. Updates queued by an
        // update run in the same pass. Returns the number of updates applied.
        public int ApplyPendingUpdates()
        {
            if (_applyingUpdates) return 0;

            _applyingUpdates = true;
            int applied = 0;
            try
            {
                while (_pendingUpdates.Count > 0)
                {
                    Action update = _pendingUpdates.Dequeue();
                    update?.Invoke();
                    applied++;
                }
            }
            finally
            {
                _applyingUpdates = false;
            }

            if (applied > 0)
            {
                int released = PruneGeometryBuffers();
                if (released > 0)
                    Log.Line($"[runtime] '{_name}' applied {applied} update(s) and released {released} geometry buffer pair(s)");
            }
            return applied;
        }

        public void InvalidateTransmissiveCache()
        {
            _hasTransmissiveKnown = false;
        }

        // ---- node updates ------------------------------------------------------------------

        // Copies one node's current Core values (transform, visibility, skin link) into the
        // Runtime node and recomputes world transforms. Call after editing the Core node.
        public void UpdateNode(int nodeIndex, GltfNode source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (nodeIndex < 0 || nodeIndex >= _nodes.Count)
                throw new ArgumentOutOfRangeException(nameof(nodeIndex), $"Node index {nodeIndex} is outside 0..{_nodes.Count - 1}.");

            RuntimeNode node = _nodes[nodeIndex];
            node.Name = source.Name ?? node.Name;
            node.HasAuthoredMatrix = source.HasAuthoredMatrix;
            node.Translation = ToXna(source.Translation);
            node.Rotation = ToXna(source.Rotation);
            node.Scale = ToXna(source.Scale);
            node.LocalTransform = ToXna(source.LocalTransform);
            node.IsVisible = source.IsVisible;
            node.HasMesh = source.HasMesh;
            node.MeshIndex = source.MeshIndex;
            node.SkinIndex = source.SkinIndex;

            UpdateWorldTransforms();
        }

        // ---- morph updates -----------------------------------------------------------------

        // Sets one runtime mesh's morph weights and uploads the morphed vertices.
        public void SetNodeMorphWeights(int runtimeMeshIndex, float[] weights)
        {
            if (runtimeMeshIndex < 0 || runtimeMeshIndex >= _meshes.Count)
                throw new ArgumentOutOfRangeException(nameof(runtimeMeshIndex));

            _meshes[runtimeMeshIndex].SetMorphWeights(weights);
            UpdateWorldTransforms();
        }

        // ---- material updates --------------------------------------------------------------

        // Re-resolves one material from Core for every mesh that uses it.
        public void UpdateMaterial(int materialIndex)
        {
            if (ApplyMaterialIndex == null)
                throw new InvalidOperationException(
                    "This model was not built by GLTFLoader, so materials cannot be re-resolved.");

            foreach (RuntimeMesh mesh in _meshes)
                if (mesh.MaterialIndex == materialIndex)
                    ApplyMaterialIndex(mesh, materialIndex);

            InvalidateTransmissiveCache();
            RecomputeRequirements();
        }

        // Re-resolves every material on the model.
        public void UpdateAllMaterials()
        {
            if (ApplyMaterialIndex == null)
                throw new InvalidOperationException(
                    "This model was not built by GLTFLoader, so materials cannot be re-resolved.");

            var indices = new SortedSet<int>();
            foreach (RuntimeMesh mesh in _meshes)
                if (mesh.MaterialIndex >= 0) indices.Add(mesh.MaterialIndex);

            foreach (int materialIndex in indices)
                foreach (RuntimeMesh mesh in _meshes)
                    if (mesh.MaterialIndex == materialIndex)
                        ApplyMaterialIndex(mesh, materialIndex);

            InvalidateTransmissiveCache();
            RecomputeRequirements();
        }

        // ---- image and texture updates -----------------------------------------------------

        // Decodes the image's new bytes into a new texture on the device, swaps it in and
        // re-applies every material that uses the image. The old texture is disposed.
        public void UpdateImage(int imageIndex, GltfImage image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (ReloadImage == null)
                throw new InvalidOperationException(
                    "This model was not built by GLTFLoader, so images cannot be replaced.");

            ReloadImage(imageIndex, image);
            InvalidateTransmissiveCache();
            RecomputeRequirements();
        }

        // ---- geometry updates --------------------------------------------------------------

        // Finds the runtime mesh instances of one document primitive, optionally only for
        // one document node.
        public IEnumerable<RuntimeMesh> MeshesForDocument(int documentMeshId, int documentPrimitiveId,
            int documentNodeId = -1)
        {
            foreach (RuntimeMesh mesh in _meshes)
            {
                if (mesh.DocumentMeshId != documentMeshId || mesh.DocumentPrimitiveId != documentPrimitiveId) continue;
                if (documentNodeId >= 0 && mesh.DocumentNodeId != documentNodeId) continue;
                yield return mesh;
            }
        }

        // Replaces one runtime mesh's geometry from Core data. The new vertex array is a
        // new object, so a new GPU buffer pair is made and the old pair is released once no
        // other mesh uses it. Morph targets are converted too when present.
        public void UpdateGeometry(RuntimeMesh mesh, GltfVertex[] baseVertices, int[] indices,
            List<GltfMorphTarget> morphTargets, float[] morphWeights = null)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (!_meshes.Contains(mesh)) throw new ArgumentException("Mesh does not belong to this model.", nameof(mesh));
            if (ConvertVertices == null)
                throw new InvalidOperationException(
                    "This model was not built by GLTFLoader, so geometry cannot be converted.");
            if (baseVertices == null || baseVertices.Length == 0)
                throw new ArgumentException("Vertices are required.", nameof(baseVertices));
            if (indices == null || indices.Length == 0)
                throw new ArgumentException("Indices are required.", nameof(indices));

            var oldKey = (mesh.Vertices, mesh.Indices);
            VertexPositionColorNormalTextureTangentWeights[] converted = ConvertVertices(baseVertices);

            if (morphTargets != null && morphTargets.Count > 0)
            {
                var targets = new List<RuntimeMorphTarget>(morphTargets.Count);
                foreach (GltfMorphTarget target in morphTargets)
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
                mesh.MorphBaseVertices = converted;

                if (morphWeights != null) mesh.MorphWeights = (float[])morphWeights.Clone();
                if (mesh.MorphWeights == null || mesh.MorphWeights.Length != targets.Count)
                {
                    var weights = new float[targets.Count];
                    if (mesh.MorphWeights != null)
                        Array.Copy(mesh.MorphWeights, weights, Math.Min(mesh.MorphWeights.Length, targets.Count));
                    mesh.MorphWeights = weights;
                }

                if (mesh.MorphRestWeights == null || mesh.MorphRestWeights.Length != targets.Count)
                    mesh.MorphRestWeights = (float[])mesh.MorphWeights.Clone();

                mesh.Vertices = (VertexPositionColorNormalTextureTangentWeights[])converted.Clone();
                mesh.ApplyMorphWeights();
            }
            else
            {
                mesh.MorphTargets = null;
                mesh.MorphBaseVertices = null;
                mesh.MorphWeights = null;
                mesh.MorphRestWeights = null;
                mesh.MorphDirty = false;
                mesh.Vertices = converted;
            }

            mesh.Indices = indices;
            ClearPickCache();

            if (Device != null) GetOrCreateGeometryBuffers(Device, mesh);
            ReleaseOldGeometry(oldKey, mesh);

            InvalidateTransmissiveCache();
            RecomputeRequirements();
        }

        // Replaces the geometry of every runtime mesh instance of one document primitive.
        // Pass the node id to update only one node's instance.
        public void UpdatePrimitive(GltfDocument document, int documentMeshId, int documentPrimitiveId,
            int documentNodeId = -1)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            GltfDocumentPrimitive primitive = document.FindPrimitive(documentPrimitiveId);
            if (primitive == null || primitive.Mesh == null || primitive.Mesh.Id != documentMeshId)
                throw new ArgumentException($"Primitive {documentPrimitiveId} is not part of document mesh {documentMeshId}.");

            foreach (RuntimeMesh mesh in MeshesForDocument(documentMeshId, documentPrimitiveId, documentNodeId))
                UpdateGeometry(mesh, primitive.Vertices, primitive.Indices, primitive.MorphTargets,
                    mesh.MorphWeights);
        }

        // Rebuilds the clip list after animation edits in the document. The current clip
        // stays selected when it still exists; otherwise the first clip is selected and
        // playback stops. Call after editing clips with GltfAnimationEdit or
        // GltfDocument.AddAnimation.
        public void UpdateAnimations(GltfDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            ClearCrossFade();
            _animations.Clear();
            foreach (GltfAnimation source in document.Model.Animations)
                if (source != null) _animations.Add(new RuntimeAnimation(source));

            if (_animations.Count == 0)
            {
                _currentAnimation = 0;
                _animationTime = 0f;
                _animationPlaying = false;
                return;
            }

            if (_currentAnimation < 0 || _currentAnimation >= _animations.Count)
            {
                _currentAnimation = 0;
                _animationTime = 0f;
                _animationPlaying = false;
            }
        }

        // Applies a document node's transform, visibility and morph weights to the Runtime.
        public void UpdateDocumentNode(GltfDocument document, int documentNodeId)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            GltfDocumentNode node = document.FindNode(documentNodeId);
            if (node == null) throw new ArgumentException($"No document node with id {documentNodeId}.", nameof(documentNodeId));
            if (node.Node.Index < 0 || node.Node.Index >= _nodes.Count)
                throw new InvalidOperationException(
                    $"Document node index {node.Node.Index} does not exist in the runtime model. Reload the model first.");

            UpdateNode(node.Node.Index, node.Node);

            if (node.Mesh == null || !node.Mesh.Primitives.Any(p => p.HasMorphTargets)) return;
            foreach (GltfDocumentPrimitive primitive in node.Mesh.Primitives)
            foreach (RuntimeMesh mesh in MeshesForDocument(node.Mesh.Id, primitive.Id, node.Id))
                mesh.SetMorphWeights(node.MorphWeights);

            UpdateWorldTransforms();
        }

        // Releases GPU geometry buffers that no current runtime mesh uses and returns how
        // many pairs were released.
        public int PruneGeometryBuffers()
        {
            if (_geometryBuffers.Count == 0) return 0;

            var inUse = new HashSet<(VertexPositionColorNormalTextureTangentWeights[], int[])>();
            foreach (RuntimeMesh mesh in _meshes)
                if (mesh.Vertices != null && mesh.Indices != null)
                    inUse.Add((mesh.Vertices, mesh.Indices));

            List<(VertexPositionColorNormalTextureTangentWeights[], int[])> stale = null;
            foreach (var key in _geometryBuffers.Keys)
            {
                if (inUse.Contains(key)) continue;
                stale ??= new List<(VertexPositionColorNormalTextureTangentWeights[], int[])>();
                stale.Add(key);
            }
            if (stale == null) return 0;

            int released = 0;
            foreach (var key in stale)
            {
                if (!_geometryBuffers.Remove(key, out RuntimeGeometryBuffers buffers)) continue;
                ReleaseLocalGeometry(key.Item1, key.Item2, buffers);
                released++;
            }
            return released;
        }

        private void ReleaseOldGeometry((VertexPositionColorNormalTextureTangentWeights[], int[]) oldKey,
            RuntimeMesh updated)
        {
            if (oldKey.Item1 == null || oldKey.Item2 == null) return;
            if (ReferenceEquals(oldKey.Item1, updated.Vertices) && ReferenceEquals(oldKey.Item2, updated.Indices)) return;

            foreach (RuntimeMesh other in _meshes)
                if (ReferenceEquals(other.Vertices, oldKey.Item1) && ReferenceEquals(other.Indices, oldKey.Item2))
                    return;

            if (_geometryBuffers.Remove(oldKey, out RuntimeGeometryBuffers buffers))
                ReleaseLocalGeometry(oldKey.Item1, oldKey.Item2, buffers);
        }

        internal static Vector3[] ConvertVectors(System.Numerics.Vector3[] source)
        {
            if (source == null) return null;

            var result = new Vector3[source.Length];
            for (int i = 0; i < source.Length; i++)
                result[i] = new Vector3(source[i].X, source[i].Y, source[i].Z);
            return result;
        }
    }
}
