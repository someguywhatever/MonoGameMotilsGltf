using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MonoGame.Motils.Gltf.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using NMatrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Demo.MySkinned
{
    // Proof sample: draws a glTF model with only MonoGame.Motils.Gltf.Core (file parsing and CPU
    // scene data) and MonoGame's stock SkinnedEffect. It does not reference
    // MonoGame.Motils.Gltf.Runtime. Features are reduced on purpose: no PBR, no environment
    // light, no tone mapping, no bloom, no morph targets, no transparency sorting, no
    // instancing and no glass transmission. Skinning, node transforms, base colour
    // textures and animation are shown to prove the Core data is enough for a custom
    // runtime implementation.
    public class StockEffectGame : Game
    {
        private const int MaxBones = 72;

        private readonly GraphicsDeviceManager _graphics;
        private readonly string _modelPath;
        private readonly string _screenshotPath;
        private readonly int _screenshotFrames = 4;

        private GltfModel _model;
        private readonly List<MeshGpu> _meshes = new List<MeshGpu>();
        private readonly Dictionary<int, Texture2D> _textures = new Dictionary<int, Texture2D>();
        private SkinnedEffect _effect;
        private Texture2D _whiteTexture;
        private RenderTarget2D _shotTarget;

        private int _frames;
        private float _time;
        private float _yaw;
        private float _pitch;
        private float _distance = 5f;
        private Vector3 _target;
        private float _radius = 1f;
        private MouseState _previousMouse;

        public StockEffectGame(string[] args)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (arg == "--screenshot" && i + 1 < args.Length)
                        _screenshotPath = Path.GetFullPath(args[++i]);
                    else if (arg == "--frames" && i + 1 < args.Length &&
                             int.TryParse(args[++i], out int frames) && frames > 0)
                        _screenshotFrames = frames;
                    else if (!string.IsNullOrWhiteSpace(arg))
                        _modelPath = Path.GetFullPath(arg);
                }
            }

            if (string.IsNullOrEmpty(_modelPath))
            {
                //_modelPath = Path.Combine(AppContext.BaseDirectory,
                //    "SampleModels", "SkinnedMetalRoughTest.glb");
                _modelPath = Path.Combine(AppContext.BaseDirectory,
                    "SampleModels", "ReferenceGrid.glb");
            }

            _graphics = new GraphicsDeviceManager(this)
            {
                GraphicsProfile = GraphicsProfile.HiDef,
                PreferredDepthStencilFormat = DepthFormat.Depth16,
                PreferredBackBufferWidth = 1280,
                PreferredBackBufferHeight = 720
            };
            IsMouseVisible = true;
            Window.AllowUserResizing = true;
            Window.Title = "Stock SkinnedEffect Demo (Core + MonoGame only)";
        }

        protected override void LoadContent()
        {
            _effect = new SkinnedEffect(GraphicsDevice) { WeightsPerVertex = 4 };
            _whiteTexture = new Texture2D(GraphicsDevice, 1, 1);
            _whiteTexture.SetData(new[] { Color.White });
            if (_screenshotPath != null)
            {
                _shotTarget = new RenderTarget2D(GraphicsDevice,
                    _graphics.PreferredBackBufferWidth, _graphics.PreferredBackBufferHeight,
                    false, SurfaceFormat.Color, DepthFormat.Depth16);
            }

            LoadModel(_modelPath);
        }

        private void LoadModel(string path)
        {
            ReleaseModel();

            try
            {
                _model = new GltfLoader().Load(path);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[stock] could not load '{path}': {ex.Message}");
                return;
            }

            foreach (GltfMesh mesh in _model.Meshes)
            {
                if (mesh.Vertices == null || mesh.Vertices.Length == 0 ||
                    mesh.Indices == null || mesh.Indices.Length == 0) continue;

                int count = mesh.Vertices.Length;
                var vertices = new StockVertex[count];
                for (int i = 0; i < count; i++)
                {
                    GltfVertex v = mesh.Vertices[i];
                    Vector4 indices = Vector4.Zero;
                    Vector4 weights = new Vector4(1f, 0f, 0f, 0f);

                    if (mesh.HasSkinAttributes)
                    {
                        indices = v.BlendIndices;
                        weights = v.BlendWeights;
                        float sum = weights.X + weights.Y + weights.Z + weights.W;
                        if (sum > 1e-6f) weights /= sum;
                    }

                    vertices[i] = new StockVertex
                    {
                        Position = ToMg(v.Position),
                        Normal = ToMg(v.Normal),
                        TextureCoordinate = ToMg(v.TextureCoordinate),
                        BlendIndices = new Color(
                            (byte)Math.Clamp((int)MathF.Round(indices.X), 0, 255),
                            (byte)Math.Clamp((int)MathF.Round(indices.Y), 0, 255),
                            (byte)Math.Clamp((int)MathF.Round(indices.Z), 0, 255),
                            (byte)Math.Clamp((int)MathF.Round(indices.W), 0, 255)),
                        BlendWeights = weights
                    };
                }

                var vertexBuffer = new VertexBuffer(GraphicsDevice, typeof(StockVertex),
                    count, BufferUsage.WriteOnly);
                vertexBuffer.SetData(vertices);

                var indexBuffer = new IndexBuffer(GraphicsDevice, IndexElementSize.ThirtyTwoBits,
                    mesh.Indices.Length, BufferUsage.WriteOnly);
                indexBuffer.SetData(mesh.Indices);

                GltfMaterial material = mesh.MaterialIndex >= 0 &&
                                        mesh.MaterialIndex < _model.Materials.Count
                    ? _model.Materials[mesh.MaterialIndex]
                    : null;

                Texture2D texture = LoadBaseColorTexture(material);
                Vector3 diffuse = material != null
                    ? new Vector3(material.BaseColorFactor.X, material.BaseColorFactor.Y,
                        material.BaseColorFactor.Z)
                    : Vector3.One;
                bool alphaBlend = material != null &&
                                  string.Equals(material.AlphaMode, "BLEND",
                                      StringComparison.OrdinalIgnoreCase);

                _meshes.Add(new MeshGpu
                {
                    VertexBuffer = vertexBuffer,
                    IndexBuffer = indexBuffer,
                    VertexCount = count,
                    IndexCount = mesh.Indices.Length,
                    SourceNodeIndex = mesh.SourceNodeIndex,
                    SkinIndex = mesh.SkinIndex,
                    Texture = texture,
                    DiffuseColor = diffuse,
                    AlphaBlend = alphaBlend,
                    DoubleSided = material?.IsDoubleSided ?? false
                });
            }

            FrameCamera();

            Console.WriteLine($"[stock] {Path.GetFileName(path)} meshes={_model.Meshes.Count} drawn={_meshes.Count} " +
                              $"skins={_model.Skins.Count} animations={_model.Animations.Count}");
        }

        private Texture2D LoadBaseColorTexture(GltfMaterial material)
        {
            int textureIndex = material?.BaseColorTexture?.TextureIndex ?? -1;
            if (textureIndex < 0 || textureIndex >= _model.Textures.Count) return null;

            int? source = _model.Textures[textureIndex].Source;
            if (!source.HasValue) return null;
            if (_textures.TryGetValue(source.Value, out Texture2D cached)) return cached;

            GltfImage image = null;
            foreach (GltfImage candidate in _model.Images)
            {
                if (candidate.ImageIndex == source.Value) { image = candidate; break; }
            }

            if (image?.Bytes == null || image.Bytes.Length == 0) return null;

            try
            {
                using (var stream = new MemoryStream(image.Bytes))
                {
                    Texture2D texture = Texture2D.FromStream(GraphicsDevice, stream);
                    _textures[source.Value] = texture;
                    return texture;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[stock] texture {source.Value} failed: {ex.Message}");
                return null;
            }
        }

        private void FrameCamera()
        {
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);

            foreach (GltfMesh mesh in _model.Meshes)
            {
                if (mesh.Vertices == null || mesh.Vertices.Length == 0) continue;

                Matrix nodeWorld = MeshNodeWorld(mesh.SourceNodeIndex);
                bool skinned = mesh.SkinIndex >= 0 && mesh.SkinIndex < _model.Skins.Count;
                if (skinned) nodeWorld = Matrix.Identity;

                foreach (GltfVertex v in mesh.Vertices)
                {
                    Vector3 p = Vector3.Transform(ToMg(v.Position), nodeWorld);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }

            if (min.X > max.X)
            {
                min = new Vector3(-1f);
                max = new Vector3(1f);
            }

            _target = (min + max) * 0.5f;
            _radius = Math.Max(Vector3.Distance(min, max) * 0.5f, 1e-4f);

            float aspect = GraphicsDevice.Viewport.Width / (float)Math.Max(1, GraphicsDevice.Viewport.Height);
            float fovY = MathHelper.PiOver4;
            float fovX = 2f * MathF.Atan(MathF.Tan(fovY * 0.5f) * aspect);
            float halfFov = Math.Min(fovY, fovX) * 0.5f;
            _distance = _radius / MathF.Tan(halfFov) * 1.1f;
            _yaw = 0f;
            _pitch = 0f;
        }

        private Matrix MeshNodeWorld(int nodeIndex)
        {
            if (nodeIndex < 0 || nodeIndex >= _model.Nodes.Count) return Matrix.Identity;
            return ToMg(_model.Nodes[nodeIndex].WorldTransform);
        }

        protected override void Update(GameTime gameTime)
        {
            MouseState mouse = Mouse.GetState();
            if (mouse.LeftButton == ButtonState.Pressed)
            {
                _yaw -= (mouse.X - _previousMouse.X) * 0.01f;
                _pitch = MathHelper.Clamp(_pitch - (mouse.Y - _previousMouse.Y) * 0.01f, -1.45f, 1.45f);
            }

            int wheel = mouse.ScrollWheelValue - _previousMouse.ScrollWheelValue;
            if (wheel != 0)
            {
                _distance *= MathF.Exp(-wheel * 0.001f);
                _distance = MathHelper.Clamp(_distance, _radius * 0.1f, _radius * 50f);
            }
            _previousMouse = mouse;

            if (_model != null && _model.Animations.Count > 0)
            {
                _time += (float)gameTime.ElapsedGameTime.TotalSeconds;
                ApplyAnimationPose(_time);
            }

            base.Update(gameTime);
        }

        // Samples the first clip and writes the channel values into the Core nodes. This is
        // the work a custom runtime does with the data Core already gives it.
        private void ApplyAnimationPose(float time)
        {
            GltfAnimation animation = _model.Animations[0];
            GltfPose pose = animation.Sample(time, true);
            bool touched = false;

            foreach (GltfPoseEntry entry in pose.Entries)
            {
                if (entry.Kind != GltfPoseEntryKind.NodeTransform) continue;
                if (entry.NodeIndex < 0 || entry.NodeIndex >= _model.Nodes.Count) continue;

                GltfNode node = _model.Nodes[entry.NodeIndex];
                switch (entry.Path)
                {
                    case "translation": node.Translation = entry.Vector; break;
                    case "rotation": node.Rotation = entry.Rotation; break;
                    case "scale": node.Scale = entry.Vector; break;
                    default: continue;
                }

                node.UpdateLocalTransform();
                touched = true;
            }

            if (touched) _model.UpdateWorldTransforms();
        }

        protected override void Draw(GameTime gameTime)
        {
            if (_shotTarget != null) GraphicsDevice.SetRenderTarget(_shotTarget);
            GraphicsDevice.Clear(new Color(40, 40, 50));

            if (_model != null && _effect != null && _meshes.Count > 0)
            {
                float aspect = GraphicsDevice.Viewport.AspectRatio;
                Vector3 position = _target + new Vector3(
                    MathF.Cos(_pitch) * MathF.Sin(_yaw),
                    MathF.Sin(_pitch),
                    MathF.Cos(_pitch) * MathF.Cos(_yaw)) * _distance;

                Matrix view = Matrix.CreateLookAt(position, _target, Vector3.Up);
                Matrix projection = Matrix.CreatePerspectiveFieldOfView(
                    MathHelper.PiOver4, aspect,
                    MathF.Max(_distance * 0.01f, 0.001f),
                    MathF.Max(_distance + _radius * 4f, 100f));

                _effect.View = view;
                _effect.Projection = projection;
                _effect.World = Matrix.Identity;
                _effect.EnableDefaultLighting();
                _effect.PreferPerPixelLighting = true;

                foreach (MeshGpu mesh in _meshes)
                {
                    _effect.Texture = mesh.Texture ?? _whiteTexture;
                    _effect.DiffuseColor = mesh.DiffuseColor;

                    if (mesh.SkinIndex >= 0 && mesh.SkinIndex < _model.Skins.Count)
                    {
                        _effect.SetBoneTransforms(BuildSkinBones(_model.Skins[mesh.SkinIndex]));
                    }
                    else
                    {
                        var bones = new Matrix[MaxBones];
                        for (int i = 0; i < bones.Length; i++) bones[i] = Matrix.Identity;
                        bones[0] = MeshNodeWorld(mesh.SourceNodeIndex);
                        _effect.SetBoneTransforms(bones);
                    }

                    GraphicsDevice.BlendState = mesh.AlphaBlend ? BlendState.AlphaBlend : BlendState.Opaque;
                    GraphicsDevice.DepthStencilState = DepthStencilState.Default;
                    GraphicsDevice.RasterizerState = mesh.DoubleSided
                        ? RasterizerState.CullNone
                        : RasterizerState.CullClockwise;

                    GraphicsDevice.SetVertexBuffer(mesh.VertexBuffer);
                    GraphicsDevice.Indices = mesh.IndexBuffer;

                    foreach (EffectPass pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        GraphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0,
                            mesh.IndexCount / 3);
                    }
                }
            }

            _frames++;
            if (_shotTarget != null)
            {
                GraphicsDevice.SetRenderTarget(null);
                if (_frames >= _screenshotFrames)
                {
                    using (var stream = File.Create(_screenshotPath))
                        _shotTarget.SaveAsPng(stream, _shotTarget.Width, _shotTarget.Height);
                    Console.WriteLine($"[stock] screenshot {_screenshotPath}");
                    Exit();
                }
            }

            base.Draw(gameTime);
        }

        private Matrix[] BuildSkinBones(GltfSkin skin)
        {
            var bones = new Matrix[MaxBones];
            for (int i = 0; i < bones.Length; i++) bones[i] = Matrix.Identity;

            int count = Math.Min(MaxBones, Math.Min(skin.JointIndices.Count, skin.InverseBindMatrices.Count));
            for (int i = 0; i < count; i++)
            {
                int joint = skin.JointIndices[i];
                Matrix jointWorld = joint >= 0 && joint < _model.Nodes.Count
                    ? ToMg(_model.Nodes[joint].WorldTransform)
                    : Matrix.Identity;
                bones[i] = ToMg(skin.InverseBindMatrices[i]) * jointWorld;
            }

            if (skin.JointIndices.Count > MaxBones)
                Console.WriteLine($"[stock] skin '{skin.Name}' has {skin.JointIndices.Count} joints; " +
                                  $"SkinnedEffect handles {MaxBones}");

            return bones;
        }

        private static Vector3 ToMg(System.Numerics.Vector3 v) => new Vector3(v.X, v.Y, v.Z);

        private static Vector2 ToMg(System.Numerics.Vector2 v) => new Vector2(v.X, v.Y);

        private static Matrix ToMg(NMatrix m) => new Matrix(
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44);

        protected override void UnloadContent()
        {
            ReleaseModel();
            _effect?.Dispose();
            _whiteTexture?.Dispose();
            _shotTarget?.Dispose();
            base.UnloadContent();
        }

        private void ReleaseModel()
        {
            foreach (MeshGpu mesh in _meshes)
            {
                mesh.VertexBuffer?.Dispose();
                mesh.IndexBuffer?.Dispose();
            }
            _meshes.Clear();

            foreach (Texture2D texture in _textures.Values) texture.Dispose();
            _textures.Clear();
            _model = null;
        }

        private sealed class MeshGpu
        {
            public VertexBuffer VertexBuffer;
            public IndexBuffer IndexBuffer;
            public int VertexCount;
            public int IndexCount;
            public int SourceNodeIndex = -1;
            public int SkinIndex = -1;
            public Texture2D Texture;
            public Vector3 DiffuseColor;
            public bool AlphaBlend;
            public bool DoubleSided;
        }
    }

    public struct StockVertex : IVertexType
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector2 TextureCoordinate;
        public Color BlendIndices;
        public Vector4 BlendWeights;

        public static readonly VertexDeclaration Declaration = new VertexDeclaration(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(24, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
            new VertexElement(32, VertexElementFormat.Byte4, VertexElementUsage.BlendIndices, 0),
            new VertexElement(36, VertexElementFormat.Vector4, VertexElementUsage.BlendWeight, 0));

        public VertexDeclaration VertexDeclaration => Declaration;
    }
}
