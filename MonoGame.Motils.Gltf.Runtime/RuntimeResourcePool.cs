using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // One GPU vertex/index buffer pair. Geometry entries in the pool can be shared.
    internal sealed class RuntimeGeometryBuffers
    {
        public VertexBuffer Vertices;
        public IndexBuffer Indices;
        public int VertexCount;
        public int IndexCount;

        public bool IsValid =>
            Vertices != null && !Vertices.IsDisposed &&
            Indices != null && !Indices.IsDisposed;

        public void DisposeResources()
        {
            Vertices?.Dispose();
            Indices?.Dispose();
            Vertices = null;
            Indices = null;
        }
    }

    // Shared table with a use count per key. The factory makes a resource on first use;
    // Release drops one use and disposes the resource when the last use goes.
    internal sealed class SharedResourceTable<TKey, TValue> where TValue : class
    {
        private sealed class Entry
        {
            public TValue Value;
            public int Uses;
        }

        private readonly Dictionary<TKey, Entry> _entries;
        private readonly Func<TKey, TValue> _factory;
        private readonly Action<TValue> _disposer;

        public SharedResourceTable(Func<TKey, TValue> factory, Action<TValue> disposer = null,
            IEqualityComparer<TKey> comparer = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _disposer = disposer;
            _entries = comparer != null ? new Dictionary<TKey, Entry>(comparer) : new Dictionary<TKey, Entry>();
        }

        public int Count => _entries.Count;

        public bool Exists(TKey key) => _entries.ContainsKey(key);

        public int UseCount(TKey key) => _entries.TryGetValue(key, out Entry entry) ? entry.Uses : 0;

        public TValue Acquire(TKey key)
        {
            if (_entries.TryGetValue(key, out Entry entry))
            {
                entry.Uses++;
                return entry.Value;
            }

            TValue value = _factory(key);
            _entries[key] = new Entry { Value = value, Uses = 1 };
            return value;
        }

        // Drops one use of the entry that holds this exact value. Returns false when the
        // value is not in the table.
        public bool ReleaseValue(TValue value)
        {
            if (value == null) return false;

            TKey foundKey = default;
            Entry found = null;
            foreach (KeyValuePair<TKey, Entry> pair in _entries)
            {
                if (!ReferenceEquals(pair.Value.Value, value)) continue;
                foundKey = pair.Key;
                found = pair.Value;
                break;
            }

            if (found == null) return false;

            found.Uses--;
            if (found.Uses > 0) return true;

            _entries.Remove(foundKey);
            _disposer?.Invoke(found.Value);
            return true;
        }

        // Drops one use. Returns false when the key was not in the table.
        public bool Release(TKey key)
        {
            if (!_entries.TryGetValue(key, out Entry entry)) return false;

            entry.Uses--;
            if (entry.Uses > 0) return true;

            _entries.Remove(key);
            _disposer?.Invoke(entry.Value);
            return true;
        }

        public void DisposeAll()
        {
            foreach (Entry entry in _entries.Values) _disposer?.Invoke(entry.Value);
            _entries.Clear();
        }
    }

    // Texture key by content. Two images with the same bytes and mime share one texture.
    internal readonly struct TextureKey
    {
        public readonly byte[] Bytes;
        public readonly string Mime;

        public TextureKey(byte[] bytes, string mime)
        {
            Bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
            Mime = mime ?? string.Empty;
        }
    }

    internal sealed class TextureKeyComparer : IEqualityComparer<TextureKey>
    {
        public static readonly TextureKeyComparer Instance = new TextureKeyComparer();

        public bool Equals(TextureKey a, TextureKey b)
        {
            if (ReferenceEquals(a.Bytes, b.Bytes)) return ReferenceEquals(a.Mime, b.Mime) || a.Mime == b.Mime;
            if (a.Bytes.Length != b.Bytes.Length || !string.Equals(a.Mime, b.Mime, StringComparison.Ordinal)) return false;

            byte[] x = a.Bytes, y = b.Bytes;
            for (int i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(TextureKey key)
        {
            // FNV-1a 64-bit over the bytes and the mime. Length is folded in at the end.
            unchecked
            {
                const ulong offset = 14695981039346656037UL;
                const ulong prime = 1099511628211UL;
                ulong hash = offset;

                byte[] bytes = key.Bytes;
                for (int i = 0; i < bytes.Length; i++)
                {
                    hash ^= bytes[i];
                    hash *= prime;
                }

                string mime = key.Mime ?? string.Empty;
                for (int i = 0; i < mime.Length; i++)
                {
                    hash ^= (byte)mime[i];
                    hash *= prime;
                }

                hash ^= (ulong)bytes.Length;
                hash *= prime;
                return (int)(hash ^ (hash >> 32));
            }
        }
    }

    // Geometry key by array identity. Shared Core primitive arrays convert to the same
    // runtime array, so two models loaded from one Core model share one buffer pair.
    internal readonly struct GeometryKey : IEquatable<GeometryKey>
    {
        public readonly VertexPositionColorNormalTextureTangentWeights[] Vertices;
        public readonly int[] Indices;

        public GeometryKey(VertexPositionColorNormalTextureTangentWeights[] vertices, int[] indices)
        {
            Vertices = vertices;
            Indices = indices;
        }

        public bool Equals(GeometryKey other) =>
            ReferenceEquals(Vertices, other.Vertices) && ReferenceEquals(Indices, other.Indices);

        public override bool Equals(object obj) => obj is GeometryKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int a = RuntimeHelpers.GetHashCode(Vertices);
                int b = RuntimeHelpers.GetHashCode(Indices);
                return (a * 397) ^ b;
            }
        }
    }

    // Shared GPU resource pool for one GLTFLoader (and the GltfRuntime that owns it).
    // The pool owns textures decoded from image bytes and vertex/index buffer pairs.
    // Models borrow resources and release them in ReleaseGpuResources. A resource is
    // disposed only when its last use goes. Dispose the pool after every model is released.
    public sealed class GltfResourcePool : IDisposable
    {
        private readonly GraphicsDevice _device;
        private readonly object _sync = new object();
        private readonly SharedResourceTable<TextureKey, Texture2D> _textures;
        private readonly SharedResourceTable<GeometryKey, RuntimeGeometryBuffers> _geometry;
        private bool _disposed;

        public GltfResourcePool(GraphicsDevice device)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _textures = new SharedResourceTable<TextureKey, Texture2D>(
                CreateTexture, texture => texture?.Dispose(), TextureKeyComparer.Instance);
            _geometry = new SharedResourceTable<GeometryKey, RuntimeGeometryBuffers>(
                CreateGeometryBuffers, buffers => buffers?.DisposeResources());
        }

        public GraphicsDevice Device => _device;

        // Number of distinct textures and geometry buffer pairs alive in the pool.
        public int TextureCount { get { lock (_sync) return _textures.Count; } }
        public int GeometryCount { get { lock (_sync) return _geometry.Count; } }

        public int TextureUseCount(byte[] bytes, string mimeType)
        {
            lock (_sync) return _textures.UseCount(new TextureKey(bytes, mimeType));
        }

        public int GeometryUseCount(VertexPositionColorNormalTextureTangentWeights[] vertices, int[] indices)
        {
            lock (_sync) return _geometry.UseCount(new GeometryKey(vertices, indices));
        }

        // Decodes or reuses the texture for these image bytes. Each call adds one use;
        // the caller must call ReleaseTexture once when the model lets go of the image.
        public Texture2D AcquireTexture(byte[] bytes, string mimeType, string name = null)
        {
            if (bytes == null || bytes.Length == 0)
                throw new ArgumentException("Image bytes are required.", nameof(bytes));

            lock (_sync)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(GltfResourcePool));

                var key = new TextureKey(bytes, mimeType);
                bool existed = _textures.Exists(key);
                Texture2D texture = _textures.Acquire(key);
                if (!existed && !string.IsNullOrEmpty(name)) texture.Name = name;
                return texture;
            }
        }

        // Drops one use of a pooled texture. A texture the pool does not know (one the
        // caller made itself and added with RuntimeModel.AddTexture) is disposed directly.
        public void ReleaseTexture(Texture2D texture)
        {
            if (texture == null) return;

            lock (_sync)
            {
                if (!_textures.ReleaseValue(texture) && !texture.IsDisposed)
                    texture.Dispose();
            }
        }

        // Returns shared buffer pair for these arrays. Each call adds one use.
        internal RuntimeGeometryBuffers AcquireGeometry(VertexPositionColorNormalTextureTangentWeights[] vertices,
            int[] indices)
        {
            if (vertices == null || indices == null)
                throw new ArgumentException("Geometry arrays are required.");

            lock (_sync)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(GltfResourcePool));
                return _geometry.Acquire(new GeometryKey(vertices, indices));
            }
        }

        // Drops one use of the buffer pair for these arrays.
        public bool ReleaseGeometry(VertexPositionColorNormalTextureTangentWeights[] vertices, int[] indices)
        {
            if (vertices == null || indices == null) return false;
            lock (_sync) return _geometry.Release(new GeometryKey(vertices, indices));
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                _textures.DisposeAll();
                _geometry.DisposeAll();
            }
        }

        private Texture2D CreateTexture(TextureKey key)
        {
            using var stream = new MemoryStream(key.Bytes);
            return TextureDecode.Decode(_device, stream);
        }

        private RuntimeGeometryBuffers CreateGeometryBuffers(GeometryKey key)
        {
            var buffers = new RuntimeGeometryBuffers
            {
                Vertices = new VertexBuffer(_device,
                    VertexPositionColorNormalTextureTangentWeights.VertexDeclaration,
                    key.Vertices.Length, BufferUsage.WriteOnly),
                Indices = new IndexBuffer(_device, IndexElementSize.ThirtyTwoBits,
                    key.Indices.Length, BufferUsage.WriteOnly),
                VertexCount = key.Vertices.Length,
                IndexCount = key.Indices.Length
            };

            buffers.Vertices.SetData(key.Vertices);
            buffers.Indices.SetData(key.Indices);
            return buffers;
        }
    }
}
