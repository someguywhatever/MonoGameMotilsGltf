using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Bounding volume hierarchy over one mesh's triangles in a fixed vertex layout.
    // GltfPicker builds it lazily and caches it per mesh copy. A ray test skips every
    // subtree whose box is farther than the nearest hit so far.
    public sealed class GltfTriangleTree
    {
        private const int LeafSize = 8;

        private struct Node
        {
            public BoundingBox Bounds;
            public int Left;
            public int Right;
            public int Start;
            public int Count;
        }

        private readonly Vector3[] _positions;
        private readonly int[] _indices;
        private readonly int[] _order;
        private readonly Node[] _nodes;
        private readonly int _root;

        public int NodeCount => _nodes.Length;

        // Number of valid triangles stored in the tree.
        public int TriangleCount => _order.Length;

        public bool IsEmpty => _root < 0;

        private GltfTriangleTree(Vector3[] positions, int[] indices, int[] order, Node[] nodes, int root)
        {
            _positions = positions;
            _indices = indices;
            _order = order;
            _nodes = nodes;
            _root = root;
        }

        // Builds a tree over the valid triangles of indices. Invalid indices are skipped.
        public static GltfTriangleTree Build(Vector3[] positions, int[] indices)
        {
            if (positions == null || indices == null || positions.Length == 0 || indices.Length < 3)
                return new GltfTriangleTree(positions, indices, Array.Empty<int>(), Array.Empty<Node>(), -1);

            var triangles = new List<int>();
            int triangleCount = indices.Length / 3;
            var triangleBounds = new List<BoundingBox>(triangleCount);
            var centroids = new List<Vector3>(triangleCount);

            for (int t = 0; t < triangleCount; t++)
            {
                int ia = indices[t * 3];
                int ib = indices[t * 3 + 1];
                int ic = indices[t * 3 + 2];
                if (ia < 0 || ib < 0 || ic < 0 ||
                    ia >= positions.Length || ib >= positions.Length || ic >= positions.Length)
                {
                    continue;
                }

                Vector3 a = positions[ia];
                Vector3 b = positions[ib];
                Vector3 c = positions[ic];
                BoundingBox box = new BoundingBox(Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)));
                triangles.Add(t);
                triangleBounds.Add(box);
                centroids.Add((a + b + c) / 3f);
            }

            if (triangles.Count == 0)
                return new GltfTriangleTree(positions, indices, Array.Empty<int>(), Array.Empty<Node>(), -1);

            int[] order = triangles.ToArray();
            var nodes = new List<Node>();
            int root = BuildNode(nodes, order, triangleBounds, centroids, 0, order.Length);
            return new GltfTriangleTree(positions, indices, order, nodes.ToArray(), root);
        }

        private static int BuildNode(List<Node> nodes, int[] order, List<BoundingBox> triangleBounds,
            List<Vector3> centroids, int start, int count)
        {
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);
            Vector3 centroidMin = new Vector3(float.MaxValue);
            Vector3 centroidMax = new Vector3(float.MinValue);

            for (int i = start; i < start + count; i++)
            {
                int tri = order[i];
                min = Vector3.Min(min, triangleBounds[tri].Min);
                max = Vector3.Max(max, triangleBounds[tri].Max);
                centroidMin = Vector3.Min(centroidMin, centroids[tri]);
                centroidMax = Vector3.Max(centroidMax, centroids[tri]);
            }

            int nodeIndex = nodes.Count;
            nodes.Add(new Node
            {
                Bounds = new BoundingBox(min, max),
                Left = -1,
                Right = -1,
                Start = start,
                Count = count
            });

            if (count <= LeafSize) return nodeIndex;

            Vector3 extent = centroidMax - centroidMin;
            int axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;

            Array.Sort(order, start, count, new CentroidComparer(centroids, axis));
            int mid = start + count / 2;
            if (mid == start) mid = start + 1;
            if (mid >= start + count) mid = start + count - 1;

            int left = BuildNode(nodes, order, triangleBounds, centroids, start, mid - start);
            int right = BuildNode(nodes, order, triangleBounds, centroids, mid, start + count - mid);

            Node node = nodes[nodeIndex];
            node.Left = left;
            node.Right = right;
            node.Start = 0;
            node.Count = 0;
            nodes[nodeIndex] = node;
            return nodeIndex;
        }

        private sealed class CentroidComparer : IComparer<int>
        {
            private readonly List<Vector3> _centroids;
            private readonly int _axis;

            public CentroidComparer(List<Vector3> centroids, int axis)
            {
                _centroids = centroids;
                _axis = axis;
            }

            public int Compare(int a, int b)
            {
                Vector3 ca = _centroids[a];
                Vector3 cb = _centroids[b];
                float va = _axis == 0 ? ca.X : _axis == 1 ? ca.Y : ca.Z;
                float vb = _axis == 0 ? cb.X : _axis == 1 ? cb.Y : cb.Z;
                int cmp = va.CompareTo(vb);
                return cmp != 0 ? cmp : a.CompareTo(b);
            }
        }

        // One triangle hit returned by RaycastAll. TriangleIndex is the triangle number
        // (index / 3), the same value GltfPickHit.TriangleIndex carries.
        internal struct TriangleHit
        {
            public int TriangleIndex;
            public float Distance;
        }

        // Finds the nearest triangle hit along a ray. triangleIndex is the triangle
        // number (index / 3), the same value GltfPickHit.TriangleIndex carries.
        public bool Raycast(Ray ray, out int triangleIndex, out float distance, float maxDistance = float.MaxValue)
        {
            triangleIndex = -1;
            distance = 0f;
            if (_root < 0) return false;

            float best = maxDistance;
            bool hit = false;
            Visit(_root, ray, ref best, ref triangleIndex, ref hit);
            if (!hit) return false;

            distance = best;
            return true;
        }

        // Collects every triangle hit along a ray up to maxDistance. Results are not
        // sorted; the caller sorts by distance. Reuses the caller's list.
        internal void RaycastAll(Ray ray, List<TriangleHit> results, float maxDistance = float.MaxValue)
        {
            results.Clear();
            if (_root < 0) return;
            VisitAll(_root, ray, results, maxDistance);
        }

        private void VisitAll(int nodeIndex, Ray ray, List<TriangleHit> results, float maxDistance)
        {
            Node node = _nodes[nodeIndex];
            float? entry = ray.Intersects(node.Bounds);
            if (!entry.HasValue || entry.Value > maxDistance) return;

            if (node.Count > 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    int tri = _order[i];
                    int ia = _indices[tri * 3];
                    int ib = _indices[tri * 3 + 1];
                    int ic = _indices[tri * 3 + 2];
                    if (!GltfPicker.RayHitsTriangle(ray, _positions[ia], _positions[ib], _positions[ic], out float t))
                        continue;
                    if (t > maxDistance) continue;
                    results.Add(new TriangleHit { TriangleIndex = tri, Distance = t });
                }
                return;
            }

            VisitAll(node.Left, ray, results, maxDistance);
            VisitAll(node.Right, ray, results, maxDistance);
        }

        private void Visit(int nodeIndex, Ray ray, ref float best, ref int bestTriangle, ref bool hit)
        {
            Node node = _nodes[nodeIndex];
            float? entry = ray.Intersects(node.Bounds);
            if (!entry.HasValue || entry.Value > best) return;

            if (node.Count > 0)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    int tri = _order[i];
                    int ia = _indices[tri * 3];
                    int ib = _indices[tri * 3 + 1];
                    int ic = _indices[tri * 3 + 2];
                    if (!GltfPicker.RayHitsTriangle(ray, _positions[ia], _positions[ib], _positions[ic], out float t))
                        continue;
                    if (t >= best) continue;

                    best = t;
                    bestTriangle = tri;
                    hit = true;
                }

                return;
            }

            float? leftEntry = ray.Intersects(_nodes[node.Left].Bounds);
            float? rightEntry = ray.Intersects(_nodes[node.Right].Bounds);
            bool leftHit = leftEntry.HasValue && leftEntry.Value <= best;
            bool rightHit = rightEntry.HasValue && rightEntry.Value <= best;

            if (leftHit && rightHit)
            {
                if (leftEntry.Value <= rightEntry.Value)
                {
                    Visit(node.Left, ray, ref best, ref bestTriangle, ref hit);
                    if (rightEntry.Value <= best) Visit(node.Right, ray, ref best, ref bestTriangle, ref hit);
                }
                else
                {
                    Visit(node.Right, ray, ref best, ref bestTriangle, ref hit);
                    if (leftEntry.Value <= best) Visit(node.Left, ray, ref best, ref bestTriangle, ref hit);
                }
            }
            else if (leftHit)
            {
                Visit(node.Left, ray, ref best, ref bestTriangle, ref hit);
            }
            else if (rightHit)
            {
                Visit(node.Right, ray, ref best, ref bestTriangle, ref hit);
            }
        }
    }
}
