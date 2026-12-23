using System;
using System.Collections.Generic;
using MonoGame.Motils.Gltf.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // A runtime clip wraps the Core sampler. Sampling is pure and stays in Core.
    public class RuntimeAnimation
    {
        public string Name { get; set; }
        public float StartTime { get; set; }
        public float Duration { get; set; }
        public GltfAnimation Source { get; set; }
        public List<GltfAnimationChannel> Channels => Source?.Channels;

        public RuntimeAnimation()
        {
        }

        public RuntimeAnimation(GltfAnimation source)
        {
            Source = source;
            Name = source?.Name ?? "Animation";
            StartTime = source?.StartTime ?? 0f;
            Duration = source?.Duration ?? 0f;
        }

        public GltfPose Sample(float time, bool loop = true)
        {
            return Source?.Sample(time, loop);
        }
    }

    public partial class RuntimeModel
    {
        private string _name;
        private readonly List<RuntimeNode> _nodes = new List<RuntimeNode>();
        private readonly List<RuntimeMesh> _meshes = new List<RuntimeMesh>();
        private readonly List<RuntimeSkin> _skins = new List<RuntimeSkin>();
        private readonly List<RuntimeAnimation> _animations = new List<RuntimeAnimation>();
        private readonly List<RuntimeLight> _lights = new List<RuntimeLight>();
        private readonly List<string> _variants = new List<string>();
        private readonly Dictionary<int, Texture2D> _textures = new Dictionary<int, Texture2D>();
        private readonly List<int> _rootNodes = new List<int>();
        private RuntimeNode _rootNode;

        private readonly Dictionary<(VertexPositionColorNormalTextureTangentWeights[], int[]), RuntimeGeometryBuffers>
            _geometryBuffers =
                new Dictionary<(VertexPositionColorNormalTextureTangentWeights[], int[]), RuntimeGeometryBuffers>();

        private bool _restCaptured;
        private bool _bindCaptured;
        private bool _hasTransmissive;
        private bool _hasTransmissiveKnown;

        private int _currentAnimation;
        private float _animationTime;
        private bool _animationPlaying;
        private float _animationSpeed = 1f;

        public MaterialRequirements ModelRequirements { get; set; } = MaterialRequirements.None;
        public bool TransmissionEnabled { get; set; }
        public Texture2D TransmissionBackdrop { get; set; }

        public string Name => _name;
        public List<RuntimeNode> Nodes => _nodes;
        public List<RuntimeMesh> Meshes => _meshes;
        public List<RuntimeAnimation> Animations => _animations;
        public List<RuntimeSkin> Skins => _skins;
        public List<RuntimeLight> Lights => _lights;
        public IReadOnlyList<string> Variants => _variants;
        public IReadOnlyDictionary<int, Texture2D> Textures => _textures;

        public int ActiveVariant { get; set; } = -1;

        // Set by the loader so a material can be re-resolved after load.
        public Action<RuntimeMesh, int> ApplyMaterialIndex { get; set; }

        public float LightExposure { get; set; } = 1f;
        public List<string> ExtensionsUsed { get; set; } = new List<string>();
        public List<string> ExtensionsRequired { get; set; } = new List<string>();
        public int SourceCameraCount { get; set; }
        public int SourceLightCount { get; set; }
        public int SourceLightReferencesDropped { get; set; }

        public RuntimeNode RootNode => _rootNode;
        public int GeometryBufferCount => _geometryBuffers.Count;

        public RuntimeModel(string name)
        {
            _name = name;
        }

        public void SetRootNodes(List<int> rootIndices)
        {
            if (rootIndices == null) return;

            _rootNodes.Clear();
            _rootNodes.AddRange(rootIndices);

            if (_rootNodes.Count > 0 && _rootNodes[0] >= 0 && _rootNodes[0] < _nodes.Count)
                _rootNode = _nodes[_rootNodes[0]];
            else
                _rootNode = null;
        }

        public List<int> RootNodeIndices() => new List<int>(_rootNodes);

        public void AddNode(RuntimeNode node)
        {
            node.Index = _nodes.Count;
            _nodes.Add(node);
        }

        public void AddMesh(RuntimeMesh mesh)
        {
            mesh.MeshIndex = _meshes.Count;
            _meshes.Add(mesh);
            _hasTransmissiveKnown = false;
        }

        // Removes one runtime mesh from this model. Later meshes are renumbered and any
        // GPU geometry pair that no remaining mesh uses is released to the pool.
        public bool RemoveMesh(RuntimeMesh mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            int index = _meshes.IndexOf(mesh);
            if (index < 0) return false;

            _meshes.RemoveAt(index);
            for (int i = index; i < _meshes.Count; i++) _meshes[i].MeshIndex = i;
            _hasTransmissiveKnown = false;
            PruneGeometryBuffers();
            return true;
        }

        public void AddSkin(RuntimeSkin skin)
        {
            _skins.Add(skin);
        }

        public void AddAnimation(RuntimeAnimation animation)
        {
            _animations.Add(animation);
        }

        public void AddTexture(int index, Texture2D texture)
        {
            if (texture != null) _textures[index] = texture;
        }

        public Texture2D GetTexture(int index)
        {
            return _textures.TryGetValue(index, out Texture2D texture) ? texture : null;
        }

        public void AddVariant(string name)
        {
            _variants.Add(name);
        }

        public void AddLight(RuntimeLight light)
        {
            _lights.Add(light);
            RecomputeLightExposure();
        }

        public void RecomputeLightExposure()
        {
            float maxIntensity = 1f;
            foreach (RuntimeLight light in _lights)
                if (float.IsFinite(light.Intensity) && light.Intensity > maxIntensity)
                    maxIntensity = light.Intensity;

            LightExposure = 1f / maxIntensity;
        }

        // ---- GPU geometry buffers ---------------------------------------------------------

        // Creates one buffer pair per unique vertex/index array. Clones share the arrays, so
        // they also share the GPU buffers.
        public void EnsureGeometryBuffers(GraphicsDevice device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));

            foreach (RuntimeMesh mesh in _meshes)
                GetOrCreateGeometryBuffers(device, mesh);
        }

        private RuntimeGeometryBuffers GetOrCreateGeometryBuffers(GraphicsDevice device, RuntimeMesh mesh)
        {
            if (device == null || mesh?.Vertices == null || mesh.Indices == null ||
                mesh.Vertices.Length == 0 || mesh.Indices.Length == 0)
            {
                return null;
            }

            var key = (mesh.Vertices, mesh.Indices);
            if (_geometryBuffers.TryGetValue(key, out RuntimeGeometryBuffers existing) && existing.IsValid)
                return existing;

            // A stale local entry lost its buffers (device reset or disposal). Drop its use first.
            if (existing != null)
            {
                _geometryBuffers.Remove(key);
                ReleaseLocalGeometry(key.Item1, key.Item2);
            }

            RuntimeGeometryBuffers buffers = ResourcePool != null
                ? AcquirePooledGeometry(mesh.Vertices, mesh.Indices)
                : CreateGeometryBuffers(device, mesh.Vertices, mesh.Indices);

            _geometryBuffers[key] = buffers;
            return buffers;
        }

        private RuntimeGeometryBuffers AcquirePooledGeometry(
            VertexPositionColorNormalTextureTangentWeights[] vertices, int[] indices)
        {
            if (!ReferenceEquals(ResourcePool.Device, Device) && Device != null)
                throw new InvalidOperationException("The resource pool belongs to a different graphics device.");
            return ResourcePool.AcquireGeometry(vertices, indices);
        }

        internal static RuntimeGeometryBuffers CreateGeometryBuffers(GraphicsDevice device,
            VertexPositionColorNormalTextureTangentWeights[] vertices, int[] indices)
        {
            var buffers = new RuntimeGeometryBuffers
            {
                Vertices = new VertexBuffer(device,
                    VertexPositionColorNormalTextureTangentWeights.VertexDeclaration,
                    vertices.Length, BufferUsage.WriteOnly),
                Indices = new IndexBuffer(device, IndexElementSize.ThirtyTwoBits,
                    indices.Length, BufferUsage.WriteOnly),
                VertexCount = vertices.Length,
                IndexCount = indices.Length
            };

            buffers.Vertices.SetData(vertices);
            buffers.Indices.SetData(indices);
            return buffers;
        }

        public bool TryGetGeometryBuffers(RuntimeMesh mesh, out VertexBuffer vertexBuffer, out IndexBuffer indexBuffer)
        {
            vertexBuffer = null;
            indexBuffer = null;

            if (mesh?.Vertices == null || mesh.Indices == null) return false;

            var key = (mesh.Vertices, mesh.Indices);
            if (!_geometryBuffers.TryGetValue(key, out RuntimeGeometryBuffers buffers)) return false;
            if (!buffers.IsValid) return false;

            vertexBuffer = buffers.Vertices;
            indexBuffer = buffers.Indices;
            return true;
        }

        // Drops this model's use of every geometry buffer it holds. Buffers still used by
        // another model stay alive in the shared pool; unshared buffers are disposed.
        public void ReleaseGeometryBuffers()
        {
            foreach (KeyValuePair<(VertexPositionColorNormalTextureTangentWeights[], int[]), RuntimeGeometryBuffers> pair in _geometryBuffers)
                ReleaseLocalGeometry(pair.Key.Item1, pair.Key.Item2, pair.Value);

            _geometryBuffers.Clear();
        }

        private void ReleaseLocalGeometry(VertexPositionColorNormalTextureTangentWeights[] vertices, int[] indices,
            RuntimeGeometryBuffers known = null)
        {
            if (ResourcePool != null)
            {
                ResourcePool.ReleaseGeometry(vertices, indices);
                return;
            }

            _ = known;
            // Hand-built models with no pool own their buffers directly.
            if (known != null) known.DisposeResources();
        }

        public void ReleaseTextures()
        {
            var disposed = new HashSet<Texture2D>();
            int released = 0;

            // Model textures are borrowed from the shared pool (or added by the caller).
            // Release one use per dictionary entry; duplicates in one model were acquired
            // once per entry by the loader.
            foreach (Texture2D texture in _textures.Values)
            {
                if (texture == null) continue;
                released++;
                if (ResourcePool != null)
                {
                    ResourcePool.ReleaseTexture(texture);
                    continue;
                }

                if (disposed.Add(texture) && !texture.IsDisposed) texture.Dispose();
            }

            // Folded and composed maps are made per model and are never pooled.
            foreach (RuntimeMesh mesh in _meshes)
            {
                foreach (Texture2D owned in mesh.OwnedTextures)
                {
                    if (owned == null) continue;
                    if (ResourcePool != null && _textures.Values.Contains(owned)) continue;
                    if (disposed.Add(owned) && !owned.IsDisposed) owned.Dispose();
                    released++;
                }
                mesh.OwnedTextures.Clear();
            }

            _textures.Clear();

            if (released > 0)
                Log.Line($"[textures] released {released} texture use(s) with '{_name}'");
        }

        public void ReleaseGpuResources()
        {
            // Updates queued before release must not create GPU objects after the model
            // has handed its resources back.
            _pendingUpdates.Clear();
            ReleaseGeometryBuffers();
            ReleaseTextures();
        }

        // ---- world transforms, skinning and morphs ----------------------------------------

        public void UpdateWorldTransforms()
        {
            UpdateNodeWorldTransforms();
            AssignBonePalettes(_meshes);
            UploadDirtyMorphs();
        }

        private void UpdateNodeWorldTransforms()
        {
            if (_rootNodes.Count > 0)
            {
                foreach (int rootIndex in _rootNodes)
                    if (rootIndex >= 0 && rootIndex < _nodes.Count)
                        UpdateNodeWorldTransformOnly(_nodes[rootIndex]);
            }
            else if (_rootNode != null)
            {
                UpdateNodeWorldTransformOnly(_rootNode);
            }
            else
            {
                foreach (RuntimeNode node in _nodes)
                    if (node.Parent == null)
                        UpdateNodeWorldTransformOnly(node);
            }
        }

        private void UpdateNodeWorldTransformOnly(RuntimeNode node)
        {
            node.UpdateWorldTransform();
            foreach (RuntimeNode child in node.Children)
                UpdateNodeWorldTransformOnly(child);
        }

        private void AssignBonePalettes(List<RuntimeMesh> meshes)
        {
            RuntimeMesh skinnedMesh = null;
            Matrix[] masterBoneMatrices = null;

            foreach (RuntimeMesh mesh in meshes)
            {
                if (mesh.Bones.Count == 0) continue;

                mesh.UpdateBoneMatrices(_nodes);
                if (masterBoneMatrices == null)
                {
                    skinnedMesh = mesh;
                    masterBoneMatrices = mesh.BoneMatrices;
                }
            }

            if (masterBoneMatrices == null) return;

            foreach (RuntimeMesh mesh in meshes)
            {
                if (mesh.Bones.Count != 0 || mesh == skinnedMesh) continue;

                for (int i = 0; i < masterBoneMatrices.Length && i < mesh.BoneMatrices.Length; i++)
                    mesh.BoneMatrices[i] = masterBoneMatrices[i];
            }
        }

        private void UploadDirtyMorphs()
        {
            foreach (RuntimeMesh mesh in _meshes)
            {
                if (!mesh.HasMorphTargets || !mesh.MorphDirty) continue;

                mesh.ApplyMorphWeights();

                if (mesh.Vertices != null && mesh.Indices != null &&
                    _geometryBuffers.TryGetValue((mesh.Vertices, mesh.Indices), out RuntimeGeometryBuffers buffers) &&
                    buffers.Vertices != null && !buffers.Vertices.IsDisposed)
                {
                    buffers.Vertices.SetData(mesh.Vertices);
                }
            }
        }

        public void RecomputeRequirements()
        {
            MaterialRequirements requirements = MaterialRequirements.None;

            foreach (RuntimeMesh mesh in _meshes)
            {
                if (mesh.BaseColorTexture != null) requirements |= MaterialRequirements.DiffuseTexture;
                if (mesh.NormalTexture != null) requirements |= MaterialRequirements.NormalMap;
                if (mesh.MetallicRoughnessTexture != null) requirements |= MaterialRequirements.MetallicRoughnessTexture;
                if (mesh.EmissiveTexture != null) requirements |= MaterialRequirements.EmissiveTexture;
                if (mesh.Bones.Count > 0) requirements |= MaterialRequirements.SkinData;
                if (mesh.AlphaMode == "MASK") requirements |= MaterialRequirements.AlphaMask;
                if (mesh.AlphaMode == "BLEND") requirements |= MaterialRequirements.AlphaBlend;
                if (mesh.IsDoubleSided) requirements |= MaterialRequirements.DoubleSided;
            }

            ModelRequirements = requirements;
        }

        public bool HasTransmissiveMeshes()
        {
            if (_hasTransmissiveKnown) return _hasTransmissive;

            _hasTransmissiveKnown = true;
            _hasTransmissive = false;

            foreach (RuntimeMesh mesh in _meshes)
            {
                bool needsBackdrop = mesh.TransmissionFactor > 0f ||
                                     mesh.DiffuseTransmissionFactor > 0f;
                if (needsBackdrop && mesh.MeshNode != null)
                {
                    _hasTransmissive = true;
                    break;
                }
            }

            return _hasTransmissive;
        }

        // ---- rest and bind poses ----------------------------------------------------------

        public void CaptureRestPose()
        {
            if (_restCaptured) return;
            _restCaptured = true;

            foreach (RuntimeNode node in _nodes)
            {
                node.HasRestPose = true;
                node.RestTranslation = node.Translation;
                node.RestRotation = node.Rotation;
                node.RestScale = node.Scale;
            }
        }

        public void CaptureBindPose()
        {
            if (_bindCaptured) return;
            _bindCaptured = true;

            foreach (RuntimeNode node in _nodes)
            {
                node.HasBindPose = true;
                node.BindTranslation = node.Translation;
                node.BindRotation = node.Rotation;
                node.BindWorldTranslation = node.WorldTransform.Translation;
            }
        }

        public void RestoreRestPose()
        {
            if (!_restCaptured) CaptureRestPose();

            foreach (RuntimeMesh mesh in _meshes)
            {
                if (mesh.HasMorphTargets && mesh.MorphRestWeights != null)
                    mesh.SetMorphWeights(mesh.MorphRestWeights);
            }

            foreach (RuntimeNode node in _nodes)
            {
                if (!node.HasRestPose) continue;

                node.Translation = node.RestTranslation;
                node.Rotation = node.RestRotation;
                node.Scale = node.RestScale;
            }
        }

        // ---- animation playback -----------------------------------------------------------

        public string AnimationName(int index) =>
            index >= 0 && index < _animations.Count ? _animations[index].Name : "(none)";

        public float AnimationSpeed
        {
            get => _animationSpeed;
            set => _animationSpeed = MathHelper.Clamp(value, 0.01f, 20f);
        }

        public bool IsAnimationPlaying => _animationPlaying;
        public float AnimationTime => _animationTime;

        // True (default) makes playback wrap at the clip end. False stops playback at
        // the clip end and keeps the last frame.
        public bool LoopAnimation { get; set; } = true;

        public int CurrentAnimationIndex =>
            _animations.Count == 0 ? -1 : Math.Clamp(_currentAnimation, 0, _animations.Count - 1);

        public void RewindAnimation()
        {
            _animationTime = 0f;
        }

        public void SeekAnimation(float time)
        {
            if (_animations.Count == 0) return;

            RuntimeAnimation animation = _animations[CurrentAnimationIndex];
            _animationTime = FitAnimationTime(animation, time);
            UpdateAnimationCore(animation);
        }

        // Selects a clip and shows its first frame without changing the play state.
        public void SelectAnimation(int index)
        {
            if (index < 0 || index >= _animations.Count) return;

            _currentAnimation = index;
            _animationTime = 0f;
            UpdateAnimationCore(_animations[_currentAnimation]);
        }

        public void PlayAnimation(int index)
        {
            if (index < 0 || index >= _animations.Count) return;

            _currentAnimation = index;
            _animationTime = 0f;
            _animationPlaying = true;
        }

        public void StopAnimation()
        {
            _animationPlaying = false;
        }

        public void ResumeAnimation()
        {
            if (_animations.Count == 0) return;

            RuntimeAnimation animation = _animations[CurrentAnimationIndex];
            if (!LoopAnimation)
            {
                float duration = animation?.Duration ?? 0f;
                // A finished non-loop clip starts again from the beginning.
                if (duration <= 0f || _animationTime >= duration) _animationTime = 0f;
            }

            _animationPlaying = true;
        }

        public void Update(GameTime gameTime)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;

            if (!_animationPlaying || _animations.Count == 0) return;

            RuntimeAnimation animation = _animations[CurrentAnimationIndex];
            float duration = animation?.Duration ?? 0f;
            _animationTime += dt * _animationSpeed;

            if (LoopAnimation)
            {
                _animationTime = FitAnimationTime(animation, _animationTime);
            }
            else if (_animationTime >= duration)
            {
                _animationTime = duration;
                _animationPlaying = false;
            }
            else if (_animationTime < 0f)
            {
                _animationTime = 0f;
            }

            UpdateAnimationCore(animation);
        }

        // Runtime animation time stays in [0, duration): looping wraps it, non-looping
        // clamps it to the clip end.
        private float FitAnimationTime(RuntimeAnimation animation, float time)
        {
            float duration = animation?.Duration ?? 0f;
            if (duration <= 0f) return 0f;

            if (LoopAnimation)
            {
                float wrapped = time % duration;
                return wrapped < 0f ? wrapped + duration : wrapped;
            }

            return Math.Clamp(time, 0f, duration);
        }

        private void UpdateAnimationCore(RuntimeAnimation animation)
        {
            if (animation?.Source == null) return;

            RestoreRestPose();
            ApplySampledPose(animation.Source.Sample(_animationTime, LoopAnimation));
            UpdateWorldTransforms();
        }

        // Applies one sampled pose to the runtime nodes, meshes and materials. Sampling itself
        // is done by Core; this only writes the sampled values.
        public void ApplySampledPose(GltfPose pose)
        {
            if (pose == null) return;

            foreach (GltfPoseEntry entry in pose.Entries)
            {
                switch (entry.Kind)
                {
                    case GltfPoseEntryKind.NodeTransform:
                        ApplyNodeTransform(entry);
                        break;
                    case GltfPoseEntryKind.NodeVisibility:
                        if (entry.NodeIndex >= 0 && entry.NodeIndex < _nodes.Count)
                            _nodes[entry.NodeIndex].IsVisible = entry.Scalar >= 0.5f;
                        break;
                    case GltfPoseEntryKind.MorphWeights:
                        ApplyMorphWeights(entry);
                        break;
                    case GltfPoseEntryKind.MaterialColor:
                        if (entry.MaterialIndex < 0) break;
                        foreach (RuntimeMesh mesh in _meshes)
                            if (mesh.MaterialIndex == entry.MaterialIndex)
                                mesh.BaseColorFactor = ToXna(entry.Color);
                        break;
                    case GltfPoseEntryKind.UvTransform:
                        if (entry.MaterialIndex < 0) break;
                        foreach (RuntimeMesh mesh in _meshes)
                            if (mesh.MaterialIndex == entry.MaterialIndex)
                                mesh.SetUv(entry.UvSlot, entry.UvComponent,
                                    ToXna(entry.UvVector), entry.Scalar);
                        break;
                }
            }
        }

        private void ApplyNodeTransform(GltfPoseEntry entry)
        {
            if (entry.NodeIndex < 0 || entry.NodeIndex >= _nodes.Count) return;

            RuntimeNode node = _nodes[entry.NodeIndex];

            switch (entry.Path)
            {
                case "translation":
                    node.Translation = ToXna(entry.Vector);
                    break;
                case "rotation":
                    node.Rotation = ToXna(entry.Rotation);
                    break;
                case "scale":
                    node.Scale = ToXna(entry.Vector);
                    break;
                default:
                    return;
            }

            node.UpdateLocalTransform();
        }

        private void ApplyMorphWeights(GltfPoseEntry entry)
        {
            GltfAnimationChannel channel = entry.Channel;
            if (channel == null) return;

            if (channel.WeightMeshIndices != null)
            {
                foreach (int meshIndex in channel.WeightMeshIndices)
                    if (meshIndex >= 0 && meshIndex < _meshes.Count)
                        _meshes[meshIndex].SetMorphWeights(entry.Weights);
            }

            if (channel.NodeIndex >= 0)
            {
                foreach (RuntimeMesh mesh in _meshes)
                    if (mesh.HasMorphTargets && mesh.MeshNode != null &&
                        mesh.MeshNode.Index == channel.NodeIndex)
                        mesh.SetMorphWeights(entry.Weights);
            }
        }

        internal static Vector3 ToXna(System.Numerics.Vector3 v) => new Vector3(v.X, v.Y, v.Z);
        internal static Vector4 ToXna(System.Numerics.Vector4 v) => new Vector4(v.X, v.Y, v.Z, v.W);
        internal static Vector2 ToXna(System.Numerics.Vector2 v) => new Vector2(v.X, v.Y);
        internal static Quaternion ToXna(System.Numerics.Quaternion q) => new Quaternion(q.X, q.Y, q.Z, q.W);

        internal static Matrix ToXna(System.Numerics.Matrix4x4 m) => new Matrix(
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44);
    }
}
