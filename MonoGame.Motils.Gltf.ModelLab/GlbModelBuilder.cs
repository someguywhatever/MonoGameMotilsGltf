using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.ModelLab
{
    // One animation channel: a node property (weights, rotation, translation, scale) with
    // key times and flattened output values. For "weights", Components is the number of
    // morph targets and Values holds Components values per key.
    public sealed class AnimationChannel
    {
        public int Node { get; set; }
        public string Path { get; set; }
        public float[] Times { get; set; }
        public float[] Values { get; set; }
        public int Components { get; set; } = 1;
        public JsonGLTFAccessorType ValueType { get; set; } = JsonGLTFAccessorType.SCALAR;
    }

    // Small helper that builds a self-contained GLB from code: materials, meshes with
    // optional morph targets, nodes and animations. Generators use it instead of writing
    // bytes and JSON accessors by hand.
    public sealed class GlbModelBuilder
    {
        private const uint GlbMagic = 0x46546C67;      // "glTF"
        private const uint ChunkJson = 0x4E4F534A;     // "JSON"
        private const uint ChunkBin = 0x004E4942;      // "BIN\0"
        private const int TargetArrayBuffer = 34962;
        private const int TargetElementArrayBuffer = 34963;

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false
        };

        private readonly MemoryStream _bin = new MemoryStream();
        private readonly List<JsonGLTFBufferView> _views = new List<JsonGLTFBufferView>();
        private readonly List<JsonGLTFAccessor> _accessors = new List<JsonGLTFAccessor>();
        private readonly List<JsonGLTFMaterial> _materials = new List<JsonGLTFMaterial>();
        private readonly List<JsonGLTFMesh> _meshes = new List<JsonGLTFMesh>();
        private readonly List<JsonGLTFNode> _nodes = new List<JsonGLTFNode>();
        private readonly List<JsonGLTFAnimation> _animations = new List<JsonGLTFAnimation>();
        private readonly List<JsonGLTFImage> _images = new List<JsonGLTFImage>();
        private readonly List<JsonGLTFTexture> _textures = new List<JsonGLTFTexture>();
        private readonly List<JsonGLTFSampler> _samplers = new List<JsonGLTFSampler>();
        private readonly List<JsonGLTFLight> _lights = new List<JsonGLTFLight>();
        private readonly List<JsonGLTFSkin> _skins = new List<JsonGLTFSkin>();
        private readonly SortedSet<string> _extensionsUsed = new SortedSet<string>(StringComparer.Ordinal);
        private readonly string _sceneName;
        private readonly string _generator;

        public GlbModelBuilder(string sceneName, string generator = "MonoGame.Motils.Gltf.ModelLab")
        {
            _sceneName = sceneName;
            _generator = generator;
        }

        // Declares an extension in extensionsUsed and returns a JSON value for the
        // material extension slot. Call it for every extension the model uses.
        public JsonElement UseExtension(string name, object value)
        {
            _extensionsUsed.Add(name);
            return JsonSerializer.SerializeToElement(value, JsonOptions);
        }

        // Embeds a PNG image and returns its image index. Use it with AddTexture.
        public int AddImage(string name, byte[] pngBytes)
        {
            if (pngBytes == null || pngBytes.Length == 0) throw new ArgumentException("Image has no data.");
            int view = AddBufferView(pngBytes, 0);
            _images.Add(new JsonGLTFImage
            {
                Name = name,
                BufferView = view,
                MimeType = "image/png"
            });
            return _images.Count - 1;
        }

        // wrapS and wrapT use the glTF codes: 10497 repeat, 33071 clamp to edge, 33648 mirrored repeat.
        public int AddSampler(int wrapS, int wrapT, int? magFilter = 9729, int? minFilter = 9987)
        {
            _samplers.Add(new JsonGLTFSampler
            {
                WrapS = wrapS,
                WrapT = wrapT,
                MagFilter = magFilter,
                MinFilter = minFilter
            });
            return _samplers.Count - 1;
        }

        public int AddTexture(string name, int image, int? sampler = null)
        {
            _textures.Add(new JsonGLTFTexture
            {
                Name = name,
                Source = image,
                Sampler = sampler
            });
            return _textures.Count - 1;
        }

        public int AddMaterial(string name, Action<JsonGLTFMaterial> configure)
        {
            var material = new JsonGLTFMaterial
            {
                Name = name,
                PbrMetallicRoughness = new JsonGLTFPBRMaterial()
            };
            configure?.Invoke(material);
            _materials.Add(material);
            return _materials.Count - 1;
        }

        // Adds a mesh. morphDeltas holds one position delta array per morph target, each
        // with one delta per vertex. defaultWeights sets the starting morph weights.
        // vertexColors, when given, adds a COLOR_0 attribute with one RGBA per vertex.
        // jointIndices and weights, when given, add JOINTS_0 and WEIGHTS_0 skin attributes.
        public int AddMesh(string name, int material, MeshData data, IList<Vector3[]> morphDeltas = null,
            float[] defaultWeights = null, IList<Vector4> vertexColors = null,
            IList<Vector4> jointIndices = null, IList<Vector4> weights = null)
        {
            if (data == null || data.Positions.Count == 0) throw new ArgumentException("Mesh has no vertices.");
            if (data.Indices.Count == 0) throw new ArgumentException("Mesh has no indices.");

            int position = AddAccessor(FloatBytes(data.Positions), JsonGLTFAccessorType.VEC3,
                JsonGLTFComponentType.Float, data.Positions.Count, TargetArrayBuffer,
                MinOf(data.Positions), MaxOf(data.Positions));
            int normal = AddAccessor(FloatBytes(data.Normals), JsonGLTFAccessorType.VEC3,
                JsonGLTFComponentType.Float, data.Normals.Count, TargetArrayBuffer);
            int uv = AddAccessor(FloatBytes(data.Uvs), JsonGLTFAccessorType.VEC2,
                JsonGLTFComponentType.Float, data.Uvs.Count, TargetArrayBuffer);
            int indexAccessor = AddAccessor(UIntBytes(data.Indices), JsonGLTFAccessorType.SCALAR,
                JsonGLTFComponentType.UnsignedInt, data.Indices.Count, TargetElementArrayBuffer);

            var primitive = new JsonGLTFMeshPrimitive
            {
                Attributes = new Dictionary<string, int>
                {
                    ["POSITION"] = position,
                    ["NORMAL"] = normal,
                    ["TEXCOORD_0"] = uv
                },
                Indices = indexAccessor,
                Material = material,
                Mode = 4
            };

            if (vertexColors != null)
            {
                if (vertexColors.Count != data.Positions.Count)
                    throw new ArgumentException("Vertex colors need one RGBA per vertex.");
                int colorAccessor = AddAccessor(FloatBytes(vertexColors), JsonGLTFAccessorType.VEC4,
                    JsonGLTFComponentType.Float, vertexColors.Count, TargetArrayBuffer);
                primitive.Attributes["COLOR_0"] = colorAccessor;
            }

            if (jointIndices != null || weights != null)
            {
                if (jointIndices == null || weights == null)
                    throw new ArgumentException("Skin attributes need both joint indices and weights.");
                if (jointIndices.Count != data.Positions.Count || weights.Count != data.Positions.Count)
                    throw new ArgumentException("Skin attributes need one joint index and weight per vertex.");
                int jointsAccessor = AddAccessor(UShortBytes(jointIndices), JsonGLTFAccessorType.VEC4,
                    JsonGLTFComponentType.UnsignedShort, jointIndices.Count, TargetArrayBuffer);
                int weightsAccessor = AddAccessor(FloatBytes(weights), JsonGLTFAccessorType.VEC4,
                    JsonGLTFComponentType.Float, weights.Count, TargetArrayBuffer);
                primitive.Attributes["JOINTS_0"] = jointsAccessor;
                primitive.Attributes["WEIGHTS_0"] = weightsAccessor;
            }

            if (morphDeltas != null && morphDeltas.Count > 0)
            {
                primitive.Targets = new List<Dictionary<string, int>>();
                foreach (Vector3[] delta in morphDeltas)
                {
                    if (delta == null || delta.Length != data.Positions.Count)
                        throw new ArgumentException("Each morph target needs one delta per vertex.");
                    int deltaAccessor = AddAccessor(FloatBytes(delta), JsonGLTFAccessorType.VEC3,
                        JsonGLTFComponentType.Float, delta.Length, TargetArrayBuffer);
                    primitive.Targets.Add(new Dictionary<string, int> { ["POSITION"] = deltaAccessor });
                }
            }

            _meshes.Add(new JsonGLTFMesh
            {
                Name = name,
                Primitives = new List<JsonGLTFMeshPrimitive> { primitive },
                Weights = defaultWeights
            });
            return _meshes.Count - 1;
        }

        public int AddNode(string name, int mesh, Vector3 translation, float[] weights = null,
            Quaternion? rotation = null, Vector3? scale = null)
        {
            _nodes.Add(new JsonGLTFNode
            {
                Name = name,
                Mesh = mesh,
                Translation = new[] { translation.X, translation.Y, translation.Z },
                Rotation = rotation.HasValue
                    ? new[] { rotation.Value.X, rotation.Value.Y, rotation.Value.Z, rotation.Value.W }
                    : null,
                Scale = scale.HasValue
                    ? new[] { scale.Value.X, scale.Value.Y, scale.Value.Z }
                    : null,
                Weights = weights
            });
            return _nodes.Count - 1;
        }

        // Adds a node whose mesh is copied to each offset through EXT_mesh_gpu_instancing.
        // A viewer without the extension draws one copy at the node origin.
        public int AddInstancedNode(string name, int mesh, Vector3 translation, IList<Vector3> instanceTranslations)
        {
            if (instanceTranslations == null || instanceTranslations.Count == 0)
                throw new ArgumentException("Instanced node needs at least one instance.");

            int translationAccessor = AddAccessor(FloatBytes(instanceTranslations), JsonGLTFAccessorType.VEC3,
                JsonGLTFComponentType.Float, instanceTranslations.Count, 0, MinOf(instanceTranslations), MaxOf(instanceTranslations));

            _extensionsUsed.Add("EXT_mesh_gpu_instancing");
            _nodes.Add(new JsonGLTFNode
            {
                Name = name,
                Mesh = mesh,
                Translation = new[] { translation.X, translation.Y, translation.Z },
                Extensions = new JsonGLTFNodeExtensions
                {
                    ExtMeshGpuInstancing = new JsonGLTFInstancing
                    {
                        Attributes = new JsonGLTFInstancingAttributes { Translation = translationAccessor }
                    }
                }
            });
            return _nodes.Count - 1;
        }

        // Adds a node mesh with its geometry already in scene coordinates (no translation).
        public int AddFixedNode(string name, int mesh)
        {
            _nodes.Add(new JsonGLTFNode { Name = name, Mesh = mesh });
            return _nodes.Count - 1;
        }

        // Adds a transform-only node, for example a joint. parent is a node index, or -1
        // for a scene root.
        public int AddTransformNode(string name, Vector3 translation, Quaternion? rotation = null, int parent = -1)
        {
            _nodes.Add(new JsonGLTFNode
            {
                Name = name,
                Translation = new[] { translation.X, translation.Y, translation.Z },
                Rotation = rotation.HasValue
                    ? new[] { rotation.Value.X, rotation.Value.Y, rotation.Value.Z, rotation.Value.W }
                    : null
            });
            int index = _nodes.Count - 1;
            AttachChild(parent, index);
            return index;
        }

        // Adds a node that draws a mesh with a skin. parent is a node index, or -1 for a
        // scene root.
        public int AddSkinnedNode(string name, int mesh, int skin, Vector3 translation, int parent = -1)
        {
            _nodes.Add(new JsonGLTFNode
            {
                Name = name,
                Mesh = mesh,
                Skin = skin,
                Translation = new[] { translation.X, translation.Y, translation.Z }
            });
            int index = _nodes.Count - 1;
            AttachChild(parent, index);
            return index;
        }

        // Adds a skin. joints are node indices; inverseBindMatrices has one entry per joint.
        public int AddSkin(string name, IList<int> joints, IList<Matrix4x4> inverseBindMatrices = null,
            int? skeleton = null)
        {
            if (joints == null || joints.Count == 0) throw new ArgumentException("A skin needs at least one joint.");

            int? inverseBind = null;
            if (inverseBindMatrices != null)
            {
                if (inverseBindMatrices.Count != joints.Count)
                    throw new ArgumentException("One inverse bind matrix is needed per joint.");
                inverseBind = AddAccessor(MatrixBytes(inverseBindMatrices), JsonGLTFAccessorType.MAT4,
                    JsonGLTFComponentType.Float, inverseBindMatrices.Count, 0);
            }

            _skins.Add(new JsonGLTFSkin
            {
                Name = name,
                Joints = new List<int>(joints),
                InverseBindMatrices = inverseBind,
                Skeleton = skeleton
            });
            return _skins.Count - 1;
        }

        private void AttachChild(int parent, int child)
        {
            if (parent < 0) return;
            if (parent >= _nodes.Count) throw new ArgumentOutOfRangeException(nameof(parent));
            _nodes[parent].Children ??= new List<int>();
            _nodes[parent].Children.Add(child);
        }

        // Adds a point light through KHR_lights_punctual. Intensity is in candela and range
        // is the distance where the light reaches zero.
        public int AddPointLight(string name, Vector3 position, Vector3 color, float intensity, float range)
        {
            _extensionsUsed.Add("KHR_lights_punctual");
            _lights.Add(new JsonGLTFLight
            {
                Name = name,
                Type = "point",
                Color = new[] { color.X, color.Y, color.Z },
                Intensity = intensity,
                Range = range
            });
            int index = _lights.Count - 1;
            _nodes.Add(new JsonGLTFNode
            {
                Name = name,
                Translation = new[] { position.X, position.Y, position.Z },
                Extensions = new JsonGLTFNodeExtensions
                {
                    KhrLightsPunctual = JsonSerializer.SerializeToElement(new Dictionary<string, int> { ["light"] = index }, JsonOptions)
                }
            });
            return _nodes.Count - 1;
        }

        // Adds a directional light through KHR_lights_punctual. towardLight is the direction
        // from the scene toward the light, and intensity is in lux.
        public int AddDirectionalLight(string name, Vector3 towardLight, Vector3 color, float intensity)
        {
            Vector3 travel = -Vector3.Normalize(towardLight);
            Matrix4x4 look = Matrix4x4.CreateLookAt(Vector3.Zero, travel, Vector3.UnitY);
            Quaternion rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(look));

            _extensionsUsed.Add("KHR_lights_punctual");
            _lights.Add(new JsonGLTFLight
            {
                Name = name,
                Type = "directional",
                Color = new[] { color.X, color.Y, color.Z },
                Intensity = intensity
            });
            int index = _lights.Count - 1;
            _nodes.Add(new JsonGLTFNode
            {
                Name = name,
                Rotation = new[] { rotation.X, rotation.Y, rotation.Z, rotation.W },
                Extensions = new JsonGLTFNodeExtensions
                {
                    KhrLightsPunctual = JsonSerializer.SerializeToElement(new Dictionary<string, int> { ["light"] = index }, JsonOptions)
                }
            });
            return _nodes.Count - 1;
        }

        // Adds a UV sphere with outward normals, placed by the node translation. The mesh
        // data stays local to the node.
        public int AddSphere(string name, Vector3 center, float radius, int material,
            int slices = 32, int stacks = 16)
        {
            int mesh = AddMesh(name, material, MeshShapes.Sphere(radius, slices, stacks));
            return AddNode(name, mesh, center);
        }

        // Adds an axis-aligned box with outward normals, placed by the node translation.
        public int AddBox(string name, Vector3 center, Vector3 size, int material)
        {
            int mesh = AddMesh(name, material, MeshShapes.Box(size));
            return AddNode(name, mesh, center);
        }

        // Adds an animation from one or more channels. Every channel gets its own sampler
        // with LINEAR interpolation.
        public void AddAnimation(string name, params AnimationChannel[] channels)
        {
            if (channels == null || channels.Length == 0) throw new ArgumentException("Animation has no channels.");

            var animation = new JsonGLTFAnimation
            {
                Name = name,
                Channels = new List<JsonGLTFAnimationChannel>(),
                Samplers = new List<JsonGLTFAnimationSampler>()
            };

            foreach (AnimationChannel channel in channels)
            {
                if (channel.Times == null || channel.Times.Length == 0) throw new ArgumentException("Keys are empty.");
                if (channel.Values == null || channel.Values.Length % channel.Components != 0)
                    throw new ArgumentException("Value count does not match the value components.");

                int input = AddAccessor(FloatBytes(channel.Times), JsonGLTFAccessorType.SCALAR,
                    JsonGLTFComponentType.Float, channel.Times.Length, 0,
                    new[] { channel.Times[0] }, new[] { channel.Times[channel.Times.Length - 1] });
                // A SCALAR output (morph weights) has one float per key per target, so every
                // value is its own accessor element. A VEC3/VEC4 output groups values per key.
                int outputCount = channel.ValueType == JsonGLTFAccessorType.SCALAR
                    ? channel.Values.Length
                    : channel.Values.Length / channel.Components;
                int output = AddAccessor(FloatBytes(channel.Values), channel.ValueType,
                    JsonGLTFComponentType.Float, outputCount, 0);

                int sampler = animation.Samplers.Count;
                animation.Samplers.Add(new JsonGLTFAnimationSampler
                {
                    Input = input,
                    Output = output,
                    Interpolation = "LINEAR"
                });
                animation.Channels.Add(new JsonGLTFAnimationChannel
                {
                    Sampler = sampler,
                    Target = new JsonGLTFAnimationTarget { Node = channel.Node, Path = channel.Path }
                });
            }

            _animations.Add(animation);
        }

        public byte[] ToBytes()
        {
            AlignStream(_bin, 4);
            byte[] binary = _bin.Length > 0 ? _bin.ToArray() : null;

            var root = new JsonGLTFRoot
            {
                Asset = new JsonGLTFAsset { Version = "2.0", Generator = _generator },
                Scene = 0,
                Scenes = new List<JsonGLTFScene>
                {
                    new JsonGLTFScene
                    {
                        Name = _sceneName,
                        Nodes = SceneRootIndices()
                    }
                },
                Nodes = _nodes,
                Meshes = _meshes,
                Skins = _skins.Count > 0 ? _skins : null,
                Materials = _materials,
                Textures = _textures.Count > 0 ? _textures : null,
                Images = _images.Count > 0 ? _images : null,
                Samplers = _samplers.Count > 0 ? _samplers : null,
                Animations = _animations.Count > 0 ? _animations : null,
                Accessors = _accessors,
                BufferViews = _views,
                Buffers = binary != null
                    ? new List<JsonGLTFBuffer> { new JsonGLTFBuffer { ByteLength = binary.Length } }
                    : null,
                ExtensionsUsed = _extensionsUsed.Count > 0 ? new List<string>(_extensionsUsed) : null,
                Extensions = _lights.Count > 0
                    ? new JsonGLTFRootExtensions { KhrLightsPunctual = new JsonGLTFLightsPunctual { Lights = _lights } }
                    : null
            };

            byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(root, JsonOptions));
            int jsonPadded = Align4(json.Length);
            int binPadded = binary != null ? Align4(binary.Length) : 0;
            int total = 12 + 8 + jsonPadded + (binary != null ? 8 + binPadded : 0);

            using (var stream = new MemoryStream(total))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(GlbMagic);
                writer.Write(2u);
                writer.Write((uint)total);

                writer.Write((uint)jsonPadded);
                writer.Write(ChunkJson);
                writer.Write(json);
                for (int i = json.Length; i < jsonPadded; i++) writer.Write((byte)0x20);

                if (binary != null)
                {
                    writer.Write((uint)binPadded);
                    writer.Write(ChunkBin);
                    writer.Write(binary);
                    for (int i = binary.Length; i < binPadded; i++) writer.Write((byte)0);
                }

                writer.Flush();
                return stream.ToArray();
            }
        }

        public void Save(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentNullException(nameof(filePath));
            string folder = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllBytes(filePath, ToBytes());
        }

        private List<int> SceneRootIndices()
        {
            var children = new HashSet<int>();
            foreach (JsonGLTFNode node in _nodes)
                if (node.Children != null)
                    foreach (int child in node.Children) children.Add(child);

            var roots = new List<int>(_nodes.Count);
            for (int i = 0; i < _nodes.Count; i++)
                if (!children.Contains(i)) roots.Add(i);
            return roots;
        }

        // target 0 means the accessor is not bound directly to a vertex buffer.
        private int AddBufferView(byte[] bytes, int target)
        {
            AlignStream(_bin, 4);
            int offset = (int)_bin.Position;
            _bin.Write(bytes, 0, bytes.Length);

            JsonGLTFBufferView view = new JsonGLTFBufferView
            {
                Buffer = 0,
                ByteOffset = offset,
                ByteLength = bytes.Length
            };
            if (target != 0) view.Target = target;
            _views.Add(view);
            return _views.Count - 1;
        }

        private int AddAccessor(byte[] bytes, JsonGLTFAccessorType type, JsonGLTFComponentType componentType,
            int count, int target, float[] min = null, float[] max = null)
        {
            int view = AddBufferView(bytes, target);

            _accessors.Add(new JsonGLTFAccessor
            {
                BufferView = view,
                ComponentType = componentType,
                Count = count,
                Type = type,
                Min = min,
                Max = max
            });
            return _accessors.Count - 1;
        }

        private static byte[] FloatBytes(IList<Vector3> values)
        {
            using (var memory = new MemoryStream(values.Count * 12))
            using (var writer = new BinaryWriter(memory))
            {
                for (int i = 0; i < values.Count; i++)
                {
                    Vector3 v = values[i];
                    writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z);
                }
                writer.Flush();
                return memory.ToArray();
            }
        }

        private static byte[] FloatBytes(IReadOnlyList<Vector2> values)
        {
            using (var memory = new MemoryStream(values.Count * 8))
            using (var writer = new BinaryWriter(memory))
            {
                for (int i = 0; i < values.Count; i++)
                {
                    Vector2 v = values[i];
                    writer.Write(v.X); writer.Write(v.Y);
                }
                writer.Flush();
                return memory.ToArray();
            }
        }

        private static byte[] FloatBytes(IList<Vector4> values)
        {
            using (var memory = new MemoryStream(values.Count * 16))
            using (var writer = new BinaryWriter(memory))
            {
                for (int i = 0; i < values.Count; i++)
                {
                    Vector4 v = values[i];
                    writer.Write(v.X); writer.Write(v.Y); writer.Write(v.Z); writer.Write(v.W);
                }
                writer.Flush();
                return memory.ToArray();
            }
        }

        private static byte[] FloatBytes(float[] values)
        {
            using (var memory = new MemoryStream(values.Length * 4))
            using (var writer = new BinaryWriter(memory))
            {
                foreach (float value in values) writer.Write(value);
                writer.Flush();
                return memory.ToArray();
            }
        }

        private static byte[] UIntBytes(IReadOnlyList<uint> values)
        {
            using (var memory = new MemoryStream(values.Count * 4))
            using (var writer = new BinaryWriter(memory))
            {
                for (int i = 0; i < values.Count; i++) writer.Write(values[i]);
                writer.Flush();
                return memory.ToArray();
            }
        }

        private static byte[] UShortBytes(IList<Vector4> values)
        {
            using (var memory = new MemoryStream(values.Count * 8))
            using (var writer = new BinaryWriter(memory))
            {
                for (int i = 0; i < values.Count; i++)
                {
                    Vector4 v = values[i];
                    writer.Write((ushort)v.X);
                    writer.Write((ushort)v.Y);
                    writer.Write((ushort)v.Z);
                    writer.Write((ushort)v.W);
                }
                writer.Flush();
                return memory.ToArray();
            }
        }

        private static byte[] MatrixBytes(IList<Matrix4x4> matrices)
        {
            using (var memory = new MemoryStream(matrices.Count * 64))
            using (var writer = new BinaryWriter(memory))
            {
                for (int i = 0; i < matrices.Count; i++)
                {
                    Matrix4x4 m = matrices[i];
                    writer.Write(m.M11); writer.Write(m.M12); writer.Write(m.M13); writer.Write(m.M14);
                    writer.Write(m.M21); writer.Write(m.M22); writer.Write(m.M23); writer.Write(m.M24);
                    writer.Write(m.M31); writer.Write(m.M32); writer.Write(m.M33); writer.Write(m.M34);
                    writer.Write(m.M41); writer.Write(m.M42); writer.Write(m.M43); writer.Write(m.M44);
                }
                writer.Flush();
                return memory.ToArray();
            }
        }

        private static float[] MinOf(IList<Vector3> values)
        {
            var min = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
            for (int i = 0; i < values.Count; i++)
            {
                Vector3 v = values[i];
                min[0] = MathF.Min(min[0], v.X);
                min[1] = MathF.Min(min[1], v.Y);
                min[2] = MathF.Min(min[2], v.Z);
            }
            return min;
        }

        private static float[] MaxOf(IList<Vector3> values)
        {
            var max = new[] { float.MinValue, float.MinValue, float.MinValue };
            for (int i = 0; i < values.Count; i++)
            {
                Vector3 v = values[i];
                max[0] = MathF.Max(max[0], v.X);
                max[1] = MathF.Max(max[1], v.Y);
                max[2] = MathF.Max(max[2], v.Z);
            }
            return max;
        }

        private static int Align4(int value) => (value + 3) & ~3;

        private static void AlignStream(Stream stream, int alignment)
        {
            while (stream.Position % alignment != 0) stream.WriteByte(0);
        }
    }
}
