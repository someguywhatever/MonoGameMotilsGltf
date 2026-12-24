using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Cached world positions and triangle tree for one copy of one runtime mesh.
    internal sealed class RuntimePickGeometry
    {
        public RuntimeMesh Mesh;
        public VertexPositionColorNormalTextureTangentWeights[] Vertices;
        public int[] Indices;
        public Matrix World;
        public int GeometryVersion;
        public int WorldVersion;
        public Vector3[] WorldPositions;
        public BoundingBox Bounds;
        public GltfTriangleTree Tree;

        public bool Matches(RuntimeMesh mesh, VertexPositionColorNormalTextureTangentWeights[] vertices,
            int[] indices, Matrix world, int geometryVersion, int worldVersion)
        {
            return ReferenceEquals(Mesh, mesh) &&
                   ReferenceEquals(Vertices, vertices) &&
                   ReferenceEquals(Indices, indices) &&
                   World == world &&
                   GeometryVersion == geometryVersion &&
                   WorldVersion == worldVersion;
        }
    }

    public partial class RuntimeModel
    {
        private readonly Dictionary<(RuntimeMesh Mesh, int Copy), RuntimePickGeometry> _pickGeometry =
            new Dictionary<(RuntimeMesh Mesh, int Copy), RuntimePickGeometry>();

        // Bumped whenever any node world transform changes. Skinned pick caches use it.
        private int _worldVersion;

        // Number of pick triangle trees built for this model. Tests use it to check reuse.
        internal int PickTreeBuilds { get; private set; }

        internal void ClearPickCache()
        {
            _pickGeometry.Clear();
        }

        // World positions, bounds and (on request) triangle tree for one copy of a mesh.
        // Unchanged meshes and poses reuse the cached arrays and tree.
        internal RuntimePickGeometry GetPickGeometry(RuntimeMesh mesh, int copy, Matrix copyWorld, bool skinned,
            bool needTree)
        {
            int geometryVersion = mesh.GeometryVersion;
            int worldVersion = _worldVersion;
            var key = (mesh, copy);

            if (_pickGeometry.TryGetValue(key, out RuntimePickGeometry cached) &&
                cached.Matches(mesh, mesh.Vertices, mesh.Indices, copyWorld, geometryVersion, worldVersion))
            {
                if (needTree && cached.Tree == null)
                {
                    cached.Tree = GltfTriangleTree.Build(cached.WorldPositions, mesh.Indices);
                    PickTreeBuilds++;
                }
                return cached;
            }

            int count = mesh.Vertices.Length;
            var worldPositions = new Vector3[count];
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);

            for (int i = 0; i < count; i++)
            {
                VertexPositionColorNormalTextureTangentWeights vertex = mesh.Vertices[i];
                Vector3 local = skinned ? ModelBounds.SkinVertex(mesh, vertex) : vertex.Position;
                Vector3 world = Vector3.Transform(local, copyWorld);
                worldPositions[i] = world;
                min = Vector3.Min(min, world);
                max = Vector3.Max(max, world);
            }

            var entry = new RuntimePickGeometry
            {
                Mesh = mesh,
                Vertices = mesh.Vertices,
                Indices = mesh.Indices,
                World = copyWorld,
                GeometryVersion = geometryVersion,
                WorldVersion = worldVersion,
                WorldPositions = worldPositions,
                Bounds = new BoundingBox(min, max)
            };

            if (needTree)
            {
                entry.Tree = GltfTriangleTree.Build(worldPositions, mesh.Indices);
                PickTreeBuilds++;
            }

            _pickGeometry[key] = entry;
            return entry;
        }
    }
}
