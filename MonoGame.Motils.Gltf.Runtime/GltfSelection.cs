using System;
using System.Collections.Generic;
using System.Linq;

namespace MonoGame.Motils.Gltf.Runtime
{
    // One selected thing in a Runtime scene. It names an actor target, a node, a mesh
    // copy or one triangle of a mesh. Document identities are kept so the target can be
    // mapped onto a reloaded actor. The selection itself is application state; this type
    // only describes a target.
    public sealed class GltfSelectionTarget
    {
        internal GltfSelectionTarget()
        {
        }

        public GltfActor Actor { get; internal set; }
        public RuntimeModel Model { get; internal set; }
        public RuntimeNode Node { get; internal set; }
        public RuntimeMesh Mesh { get; internal set; }

        // Mesh copy, or -1 for every copy.
        public int InstanceIndex { get; internal set; } = -1;

        // Triangle number, or -1 for the whole target.
        public int TriangleIndex { get; internal set; } = -1;

        // One vertex of Mesh, or -1 for the whole target.
        public int VertexIndex { get; internal set; } = -1;

        // One mesh edge between two vertices, normalized low to high, or -1 when absent.
        public int EdgeVertexA { get; internal set; } = -1;
        public int EdgeVertexB { get; internal set; } = -1;

        public int DocumentNodeId { get; internal set; } = -1;
        public int DocumentMeshId { get; internal set; } = -1;
        public int DocumentPrimitiveId { get; internal set; } = -1;
        public int DocumentNodeEditId { get; internal set; } = -1;
        public int DocumentMeshEditId { get; internal set; } = -1;
        public int DocumentPrimitiveEditId { get; internal set; } = -1;

        public bool HasMesh => Mesh != null;
        public bool HasNode => Node != null;
        public bool HasTriangle => TriangleIndex >= 0;
        public bool HasVertex => VertexIndex >= 0;
        public bool HasEdge => EdgeVertexA >= 0 && EdgeVertexB >= 0;

        // True when the target still points at live model objects and its mesh copy,
        // vertex, edge and triangle indices exist in the current mesh.
        public bool IsValid
        {
            get
            {
                if (Model == null) return false;
                if (Actor != null && !ReferenceEquals(Actor.Model, Model)) return false;
                if (Node != null && !Model.Nodes.Contains(Node)) return false;
                if (Mesh != null && !Model.Meshes.Contains(Mesh)) return false;
                if (Mesh == null) return !HasVertex && !HasEdge && TriangleIndex < 0;
                if (InstanceIndex >= 0 && InstanceIndex >= Math.Max(1, Mesh.InstanceCount)) return false;

                int vertexCount = Mesh.Vertices?.Length ?? 0;
                int indexCount = Mesh.Indices?.Length ?? 0;
                if (VertexIndex >= 0 && VertexIndex >= vertexCount) return false;
                if (HasEdge)
                {
                    if (EdgeVertexA < 0 || EdgeVertexB < 0 || EdgeVertexA >= vertexCount ||
                        EdgeVertexB >= vertexCount || EdgeVertexA == EdgeVertexB)
                        return false;
                    if (!MeshHasEdge(Mesh, EdgeVertexA, EdgeVertexB)) return false;
                }
                if (TriangleIndex >= 0)
                {
                    int at = TriangleIndex * 3;
                    if (TriangleIndex < 0 || at + 2 >= indexCount) return false;
                    int a = Mesh.Indices[at];
                    int b = Mesh.Indices[at + 1];
                    int c = Mesh.Indices[at + 2];
                    if (a < 0 || b < 0 || c < 0 || a >= vertexCount || b >= vertexCount || c >= vertexCount)
                        return false;
                }
                return true;
            }
        }

        private static bool MeshHasEdge(RuntimeMesh mesh, int edgeA, int edgeB)
        {
            int[] indices = mesh.Indices;
            if (indices == null) return false;
            int low = Math.Min(edgeA, edgeB);
            int high = Math.Max(edgeA, edgeB);
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                int a = indices[t];
                int b = indices[t + 1];
                int c = indices[t + 2];
                if (SameEdge(a, b, low, high) || SameEdge(b, c, low, high) || SameEdge(c, a, low, high))
                    return true;
            }
            return false;
        }

        private static bool SameEdge(int a, int b, int low, int high)
        {
            int min = Math.Min(a, b);
            int max = Math.Max(a, b);
            return min == low && max == high;
        }

        // Selects a whole actor.
        public static GltfSelectionTarget FromActor(GltfActor actor)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (actor.Model == null) throw new ArgumentException("Actor has no model.", nameof(actor));
            return new GltfSelectionTarget
            {
                Actor = actor,
                Model = actor.Model
            };
        }

        // Selects a whole model in its own space, with no actor.
        public static GltfSelectionTarget FromModel(RuntimeModel model)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            return new GltfSelectionTarget { Model = model };
        }

        // Selects the actor of a hit, or the model when the hit has no actor.
        public static GltfSelectionTarget FromHitActor(GltfPickHit hit)
        {
            if (hit == null) throw new ArgumentNullException(nameof(hit));
            return hit.Actor != null ? FromActor(hit.Actor) : FromModel(hit.Model);
        }

        // Selects one node on an actor.
        public static GltfSelectionTarget FromNode(GltfActor actor, RuntimeNode node)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (node == null) throw new ArgumentNullException(nameof(node));
            return new GltfSelectionTarget
            {
                Actor = actor,
                Model = actor.Model,
                Node = node,
                DocumentNodeId = node.DocumentNodeId,
                DocumentNodeEditId = node.DocumentNodeEditId
            };
        }

        // Selects a mesh copy (or every copy with -1) on an actor.
        public static GltfSelectionTarget FromMesh(GltfActor actor, RuntimeMesh mesh, int instanceIndex = -1)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            return new GltfSelectionTarget
            {
                Actor = actor,
                Model = actor.Model,
                Mesh = mesh,
                InstanceIndex = instanceIndex,
                DocumentNodeId = mesh.DocumentNodeId,
                DocumentMeshId = mesh.DocumentMeshId,
                DocumentPrimitiveId = mesh.DocumentPrimitiveId,
                DocumentNodeEditId = mesh.DocumentNodeEditId,
                DocumentMeshEditId = mesh.DocumentMeshEditId,
                DocumentPrimitiveEditId = mesh.DocumentPrimitiveEditId
            };
        }

        // Selects the mesh under a pick hit. The node and mesh copy are included.
        // triangle = true selects only the hit triangle.
        public static GltfSelectionTarget FromHit(GltfPickHit hit, bool triangle = false)
        {
            if (hit == null) throw new ArgumentNullException(nameof(hit));
            if (hit.Model == null) throw new ArgumentException("Hit has no model.", nameof(hit));
            return new GltfSelectionTarget
            {
                Actor = hit.Actor,
                Model = hit.Model,
                Node = hit.Node,
                Mesh = hit.Mesh,
                InstanceIndex = hit.Mesh != null ? hit.InstanceIndex : -1,
                TriangleIndex = triangle ? hit.TriangleIndex : -1,
                DocumentNodeId = hit.DocumentNodeId,
                DocumentMeshId = hit.DocumentMeshId,
                DocumentPrimitiveId = hit.DocumentPrimitiveId,
                DocumentNodeEditId = hit.DocumentNodeEditId,
                DocumentMeshEditId = hit.DocumentMeshEditId,
                DocumentPrimitiveEditId = hit.DocumentPrimitiveEditId
            };
        }

        // Selects one vertex of a mesh copy (or all copies with instanceIndex = -1).
        public static GltfSelectionTarget FromVertex(GltfActor actor, RuntimeMesh mesh, int vertexIndex,
            int instanceIndex = 0)
        {
            GltfSelectionTarget target = CreateMeshTarget(actor, mesh, instanceIndex);
            if (mesh.Vertices == null || vertexIndex < 0 || vertexIndex >= mesh.Vertices.Length)
                throw new ArgumentOutOfRangeException(nameof(vertexIndex));
            target.VertexIndex = vertexIndex;
            return target;
        }

        // Selects one mesh edge between two vertex indices. The endpoints are stored
        // low to high, so (a, b) and (b, a) are the same target.
        public static GltfSelectionTarget FromEdge(GltfActor actor, RuntimeMesh mesh, int vertexA, int vertexB,
            int instanceIndex = 0)
        {
            GltfSelectionTarget target = CreateMeshTarget(actor, mesh, instanceIndex);
            int vertexCount = mesh.Vertices?.Length ?? 0;
            if (vertexA < 0 || vertexA >= vertexCount) throw new ArgumentOutOfRangeException(nameof(vertexA));
            if (vertexB < 0 || vertexB >= vertexCount) throw new ArgumentOutOfRangeException(nameof(vertexB));
            if (vertexA == vertexB) throw new ArgumentException("Edge endpoints must be different.", nameof(vertexB));
            target.EdgeVertexA = Math.Min(vertexA, vertexB);
            target.EdgeVertexB = Math.Max(vertexA, vertexB);
            return target;
        }

        // Selects the nearest corner of a hit triangle. A bounds-only hit throws.
        public static GltfSelectionTarget FromHitVertex(GltfPickHit hit)
        {
            if (hit == null) throw new ArgumentNullException(nameof(hit));
            if (hit.Mesh == null || !hit.HasTriangle)
                throw new ArgumentException("Hit has no triangle.", nameof(hit));
            GltfSelectionTarget target = FromHit(hit, triangle: true);
            target.VertexIndex = hit.NearestVertexIndex;
            return target;
        }

        // Selects one edge of a hit triangle: 0 = A-B, 1 = B-C, 2 = C-A.
        // A bounds-only hit throws.
        public static GltfSelectionTarget FromHitEdge(GltfPickHit hit, int triangleEdge)
        {
            if (hit == null) throw new ArgumentNullException(nameof(hit));
            if (hit.Mesh == null || !hit.HasTriangle)
                throw new ArgumentException("Hit has no triangle.", nameof(hit));
            if (triangleEdge < 0 || triangleEdge > 2)
                throw new ArgumentOutOfRangeException(nameof(triangleEdge));

            int a = triangleEdge == 0 ? hit.VertexIndexA : triangleEdge == 1 ? hit.VertexIndexB : hit.VertexIndexC;
            int b = triangleEdge == 0 ? hit.VertexIndexB : triangleEdge == 1 ? hit.VertexIndexC : hit.VertexIndexA;
            GltfSelectionTarget target = FromHit(hit, triangle: true);
            target.EdgeVertexA = Math.Min(a, b);
            target.EdgeVertexB = Math.Max(a, b);
            return target;
        }

        private static GltfSelectionTarget CreateMeshTarget(GltfActor actor, RuntimeMesh mesh, int instanceIndex)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            return new GltfSelectionTarget
            {
                Actor = actor,
                Model = actor.Model,
                Mesh = mesh,
                InstanceIndex = instanceIndex,
                DocumentNodeId = mesh.DocumentNodeId,
                DocumentMeshId = mesh.DocumentMeshId,
                DocumentPrimitiveId = mesh.DocumentPrimitiveId,
                DocumentNodeEditId = mesh.DocumentNodeEditId,
                DocumentMeshEditId = mesh.DocumentMeshEditId,
                DocumentPrimitiveEditId = mesh.DocumentPrimitiveEditId
            };
        }

        // True when a pick hit belongs to this target. Actor and model references must
        // match; node, mesh copy and triangle narrow the match when present.
        public bool MatchesHit(GltfPickHit hit)
        {
            if (hit == null) return false;
            if (!ReferenceEquals(Actor, hit.Actor)) return false;
            if (Model != null && !ReferenceEquals(Model, hit.Model)) return false;
            if (Node != null && !ReferenceEquals(Node, hit.Node)) return false;
            if (Mesh != null && !ReferenceEquals(Mesh, hit.Mesh)) return false;
            if (Mesh != null && InstanceIndex >= 0 && hit.InstanceIndex != InstanceIndex) return false;
            if (TriangleIndex >= 0 && hit.TriangleIndex != TriangleIndex) return false;
            if (VertexIndex >= 0)
            {
                if (!hit.HasTriangle) return false;
                if (hit.VertexIndexA != VertexIndex && hit.VertexIndexB != VertexIndex &&
                    hit.VertexIndexC != VertexIndex) return false;
            }
            if (EdgeVertexA >= 0 && EdgeVertexB >= 0)
            {
                if (!hit.HasTriangle) return false;
                int edgeA = Math.Min(EdgeVertexA, EdgeVertexB);
                int edgeB = Math.Max(EdgeVertexA, EdgeVertexB);
                if (!HitTriangleHasVertex(hit, edgeA) || !HitTriangleHasVertex(hit, edgeB)) return false;
            }
            return true;
        }

        private static bool HitTriangleHasVertex(GltfPickHit hit, int vertexIndex)
        {
            return hit.VertexIndexA == vertexIndex || hit.VertexIndexB == vertexIndex ||
                   hit.VertexIndexC == vertexIndex;
        }

        internal bool SameTarget(GltfSelectionTarget other)
        {
            if (other == null) return false;
            return ReferenceEquals(Actor, other.Actor) &&
                   ReferenceEquals(Model, other.Model) &&
                   ReferenceEquals(Node, other.Node) &&
                   ReferenceEquals(Mesh, other.Mesh) &&
                   InstanceIndex == other.InstanceIndex &&
                   TriangleIndex == other.TriangleIndex &&
                   VertexIndex == other.VertexIndex &&
                   EdgeVertexA == other.EdgeVertexA &&
                   EdgeVertexB == other.EdgeVertexB;
        }
    }

    // One mesh edge between two vertex indices. Endpoints are normalized low to high,
    // so (a, b) and (b, a) are equal.
    public readonly struct GltfSelectionEdge : IEquatable<GltfSelectionEdge>
    {
        public GltfSelectionEdge(int vertexA, int vertexB)
        {
            VertexA = Math.Min(vertexA, vertexB);
            VertexB = Math.Max(vertexA, vertexB);
        }

        public int VertexA { get; }
        public int VertexB { get; }

        public bool Equals(GltfSelectionEdge other) => VertexA == other.VertexA && VertexB == other.VertexB;
        public override bool Equals(object obj) => obj is GltfSelectionEdge other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(VertexA, VertexB);
        public static bool operator ==(GltfSelectionEdge a, GltfSelectionEdge b) => a.Equals(b);
        public static bool operator !=(GltfSelectionEdge a, GltfSelectionEdge b) => !a.Equals(b);
    }

    // Selected elements of one mesh copy. WholeMesh is true when a mesh, hit, node or
    // actor target covers the whole mesh copy; such a target adds no element indices.
    // Element lists are sorted and unique.
    public sealed class GltfSelectionGroup
    {
        internal GltfSelectionGroup(GltfActor actor, RuntimeModel model, RuntimeMesh mesh, int instanceIndex,
            bool wholeMesh, int[] vertices, GltfSelectionEdge[] edges, int[] triangles)
        {
            Actor = actor;
            Model = model;
            Mesh = mesh;
            InstanceIndex = instanceIndex;
            WholeMesh = wholeMesh;
            Vertices = vertices;
            Edges = edges;
            Triangles = triangles;
        }

        public GltfActor Actor { get; }
        public RuntimeModel Model { get; }
        public RuntimeMesh Mesh { get; }
        public int InstanceIndex { get; }
        public bool WholeMesh { get; }
        public IReadOnlyList<int> Vertices { get; }
        public IReadOnlyList<GltfSelectionEdge> Edges { get; }
        public IReadOnlyList<int> Triangles { get; }
        public int ElementCount => Vertices.Count + Edges.Count + Triangles.Count;
    }

    // Application selection state: an ordered set of targets, a separate active target
    // and an optional lock per target. A locked target stays selected: Remove, Clear,
    // Toggle and Invert keep it. Select clears the selection and all locks. It holds no
    // input behavior and no drawing state. The app calls it from
    // its own click and key handling, then asks GltfInspection or GltfDebugOverlay for
    // highlight lines.
    public sealed class GltfSelection
    {
        private readonly List<GltfSelectionTarget> _targets = new List<GltfSelectionTarget>();
        private readonly List<GltfSelectionTarget> _locks = new List<GltfSelectionTarget>();

        public IReadOnlyList<GltfSelectionTarget> Targets => _targets;
        public IReadOnlyList<GltfSelectionTarget> LockedTargets => _locks;
        public GltfSelectionTarget Active { get; private set; }
        public int Count => _targets.Count;
        public int LockedCount => _locks.Count;
        public bool HasSelection => _targets.Count > 0;

        // Replaces the selection with one target and makes it active.
        public void Select(GltfSelectionTarget target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            _targets.Clear();
            _locks.Clear();
            _targets.Add(target);
            Active = target;
        }

        // Adds a target when it is not already selected. The first selected target
        // becomes active when no target is active.
        public bool Add(GltfSelectionTarget target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (Contains(target)) return false;
            _targets.Add(target);
            if (Active == null) Active = target;
            return true;
        }

        // Adds every target that is not selected yet. Returns the number added. The first
        // added target becomes active when no target is active.
        public int AddRange(IEnumerable<GltfSelectionTarget> targets)
        {
            if (targets == null) throw new ArgumentNullException(nameof(targets));
            int added = 0;
            foreach (GltfSelectionTarget target in targets)
            {
                if (target == null) continue;
                if (Add(target)) added++;
            }
            return added;
        }

        // Adds node targets for a node and every node below it, in pre-order (the node
        // first, then each child branch). Nodes already selected are skipped. Returns
        // the number of added targets.
        public int AddSubtree(GltfActor actor, RuntimeNode node)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (node == null) throw new ArgumentNullException(nameof(node));
            int added = 0;
            var stack = new Stack<RuntimeNode>();
            stack.Push(node);
            while (stack.Count > 0)
            {
                RuntimeNode current = stack.Pop();
                if (Add(GltfSelectionTarget.FromNode(actor, current))) added++;
                for (int i = current.Children.Count - 1; i >= 0; i--) stack.Push(current.Children[i]);
            }
            return added;
        }

        // Adds node targets for the direct children of a node. Nodes already selected
        // are skipped. Returns the number of added targets.
        public int AddChildren(GltfActor actor, RuntimeNode node)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (node == null) throw new ArgumentNullException(nameof(node));
            int added = 0;
            for (int i = 0; i < node.Children.Count; i++)
            {
                if (Add(GltfSelectionTarget.FromNode(actor, node.Children[i]))) added++;
            }
            return added;
        }

        // Removes a target. A locked target is kept. When the active target is removed,
        // the last remaining target becomes active, or the active target becomes null.
        public bool Remove(GltfSelectionTarget target)
        {
            if (target == null) return false;
            int index = IndexOf(target);
            if (index < 0) return false;
            if (IsLocked(_targets[index])) return false;

            GltfSelectionTarget removed = _targets[index];
            _targets.RemoveAt(index);
            if (ReferenceEquals(Active, removed) || Active != null && Active.SameTarget(removed))
                Active = _targets.Count > 0 ? _targets[_targets.Count - 1] : null;
            return true;
        }

        // Adds the target when absent, removes it when present. A locked target stays
        // selected. Returns true when the target is selected at the end.
        public bool Toggle(GltfSelectionTarget target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (Contains(target))
            {
                if (ContainsLock(target)) return true;
                Remove(target);
                return false;
            }

            Add(target);
            return true;
        }

        // Makes a target active. A target that is not selected is added first. Null
        // clears the active target and leaves the selection unchanged.
        public void SetActive(GltfSelectionTarget target)
        {
            if (target == null)
            {
                Active = null;
                return;
            }

            if (!Contains(target)) _targets.Add(target);
            Active = target;
        }

        // Removes every unlocked target. Locked targets stay selected and keep their
        // locks.
        public void Clear()
        {
            for (int i = _targets.Count - 1; i >= 0; i--)
            {
                if (!IsLocked(_targets[i])) _targets.RemoveAt(i);
            }

            if (Active != null && IndexOf(Active) < 0)
                Active = _targets.Count > 0 ? _targets[_targets.Count - 1] : null;
        }

        // Locks a target so Remove, Clear, Toggle and Invert keep it selected. A target
        // that is not selected is added first. Duplicate locks are ignored.
        public void Lock(GltfSelectionTarget target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (!Contains(target)) Add(target);
            if (!ContainsLock(target)) _locks.Add(target);
        }

        // Removes the lock from a target. Returns false when it was not locked.
        public bool Unlock(GltfSelectionTarget target)
        {
            if (target == null) return false;
            int index = IndexOfLock(target);
            if (index < 0) return false;
            _locks.RemoveAt(index);
            return true;
        }

        public bool IsLocked(GltfSelectionTarget target)
        {
            if (target == null) return false;
            return IndexOfLock(target) >= 0;
        }

        public void ClearLocks()
        {
            _locks.Clear();
        }

        private bool ContainsLock(GltfSelectionTarget target) => IndexOfLock(target) >= 0;

        private int IndexOfLock(GltfSelectionTarget target)
        {
            for (int i = 0; i < _locks.Count; i++)
                if (_locks[i].SameTarget(target)) return i;
            return -1;
        }

        public bool Contains(GltfSelectionTarget target)
        {
            if (target == null) return false;
            return IndexOf(target) >= 0;
        }

        // Removes targets that are no longer valid, for example after a mesh edit
        // changes its vertex or triangle count. Returns the number of removed targets.
        public int Prune()
        {
            int removed = 0;
            for (int i = _targets.Count - 1; i >= 0; i--)
            {
                if (_targets[i].IsValid) continue;
                int lockIndex = IndexOfLock(_targets[i]);
                if (lockIndex >= 0) _locks.RemoveAt(lockIndex);
                _targets.RemoveAt(i);
                removed++;
            }

            if (Active != null && IndexOf(Active) < 0)
                Active = _targets.Count > 0 ? _targets[_targets.Count - 1] : null;
            return removed;
        }

        // Groups the selected mesh and element targets by mesh copy, in first-seen
        // order. A target with no element index covers the whole mesh copy and sets
        // WholeMesh. Element lists are sorted and unique. Invalid targets and targets
        // with no mesh (actor, model and node targets) are skipped.
        public IReadOnlyList<GltfSelectionGroup> GetGroups()
        {
            var groups = new List<GroupBuilder>();
            foreach (GltfSelectionTarget target in _targets)
            {
                if (target.Mesh == null || !target.IsValid) continue;
                GroupBuilder group = null;
                for (int i = 0; i < groups.Count; i++)
                {
                    if (ReferenceEquals(groups[i].Mesh, target.Mesh) &&
                        groups[i].InstanceIndex == target.InstanceIndex)
                    {
                        group = groups[i];
                        break;
                    }
                }

                if (group == null)
                {
                    group = new GroupBuilder(target.Actor, target.Model, target.Mesh, target.InstanceIndex);
                    groups.Add(group);
                }

                if (target.HasVertex) group.Vertices.Add(target.VertexIndex);
                if (target.HasEdge) group.Edges.Add(new GltfSelectionEdge(target.EdgeVertexA, target.EdgeVertexB));
                if (target.HasTriangle) group.Triangles.Add(target.TriangleIndex);
                if (!target.HasVertex && !target.HasEdge && !target.HasTriangle) group.WholeMesh = true;
            }

            var result = new List<GltfSelectionGroup>(groups.Count);
            foreach (GroupBuilder group in groups)
            {
                int[] vertices = group.Vertices.ToArray();
                Array.Sort(vertices);
                GltfSelectionEdge[] edges = group.Edges.ToArray();
                Array.Sort(edges, (a, b) => a.VertexA != b.VertexA ?
                    a.VertexA.CompareTo(b.VertexA) : a.VertexB.CompareTo(b.VertexB));
                int[] triangles = group.Triangles.ToArray();
                Array.Sort(triangles);
                result.Add(new GltfSelectionGroup(group.Actor, group.Model, group.Mesh,
                    group.InstanceIndex, group.WholeMesh, vertices, edges, triangles));
            }
            return result;
        }

        private sealed class GroupBuilder
        {
            public GroupBuilder(GltfActor actor, RuntimeModel model, RuntimeMesh mesh, int instanceIndex)
            {
                Actor = actor;
                Model = model;
                Mesh = mesh;
                InstanceIndex = instanceIndex;
            }

            public GltfActor Actor { get; }
            public RuntimeModel Model { get; }
            public RuntimeMesh Mesh { get; }
            public int InstanceIndex { get; }
            public bool WholeMesh { get; set; }
            public HashSet<int> Vertices { get; } = new HashSet<int>();
            public HashSet<GltfSelectionEdge> Edges { get; } = new HashSet<GltfSelectionEdge>();
            public HashSet<int> Triangles { get; } = new HashSet<int>();
        }

        // True when a pick hit is covered by any selected target.
        public bool IsSelected(GltfPickHit hit)
        {
            if (hit == null) return false;
            for (int i = 0; i < _targets.Count; i++)
                if (_targets[i].MatchesHit(hit)) return true;
            return false;
        }

        // Adds every candidate not selected and removes every candidate selected. A
        // locked candidate stays selected. Returns the selected count after the change.
        public int Invert(IEnumerable<GltfSelectionTarget> candidates)
        {
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            foreach (GltfSelectionTarget candidate in candidates)
            {
                if (candidate == null) continue;
                int index = IndexOf(candidate);
                if (index >= 0)
                {
                    if (!IsLocked(_targets[index])) _targets.RemoveAt(index);
                }
                else _targets.Add(candidate);
            }

            if (Active != null && !Contains(Active))
                Active = _targets.Count > 0 ? _targets[_targets.Count - 1] : null;
            return _targets.Count;
        }

        // Widens element targets by one connected step on each mesh copy. A selected
        // vertex adds every vertex that shares a triangle edge with it. A selected edge
        // adds every edge that shares a vertex with it. A selected triangle adds every
        // triangle that shares an edge with it. Whole-mesh, node, actor and model
        // targets do not change. Locked targets stay. Returns the number added.
        public int Grow()
        {
            IReadOnlyList<GltfSelectionGroup> groups = GetGroups();
            int added = 0;
            foreach (GltfSelectionGroup group in groups)
            {
                if (group.WholeMesh) continue;
                RuntimeMesh mesh = group.Mesh;
                if (mesh.Vertices == null || mesh.Indices == null) continue;
                int[] indices = mesh.Indices;
                int vertexCount = mesh.Vertices.Length;

                if (group.Vertices.Count > 0)
                {
                    var selected = new HashSet<int>(group.Vertices);
                    var next = new SortedSet<int>();
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        int a = indices[t];
                        int b = indices[t + 1];
                        int c = indices[t + 2];
                        if (!ValidTriangle(a, b, c, vertexCount)) continue;
                        AddVertexNeighbour(selected, next, a, b);
                        AddVertexNeighbour(selected, next, b, c);
                        AddVertexNeighbour(selected, next, c, a);
                    }
                    foreach (int vertex in next)
                    {
                        if (FindElementTarget(group, vertex, null, -1) != null) continue;
                        if (Add(VertexTarget(group, vertex))) added++;
                    }
                }

                if (group.Edges.Count > 0)
                {
                    var endpoints = new HashSet<int>();
                    foreach (GltfSelectionEdge edge in group.Edges)
                    {
                        endpoints.Add(edge.VertexA);
                        endpoints.Add(edge.VertexB);
                    }

                    var next = new HashSet<GltfSelectionEdge>();
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        int a = indices[t];
                        int b = indices[t + 1];
                        int c = indices[t + 2];
                        if (!ValidTriangle(a, b, c, vertexCount)) continue;
                        AddEdgeNeighbour(endpoints, next, a, b);
                        AddEdgeNeighbour(endpoints, next, b, c);
                        AddEdgeNeighbour(endpoints, next, c, a);
                    }
                    foreach (GltfSelectionEdge edge in SortEdges(next))
                    {
                        if (FindElementTarget(group, -1, edge, -1) != null) continue;
                        if (Add(EdgeTarget(group, edge))) added++;
                    }
                }

                if (group.Triangles.Count > 0)
                {
                    var selected = new HashSet<int>(group.Triangles);
                    var edges = new HashSet<GltfSelectionEdge>();
                    foreach (int triangle in group.Triangles)
                    {
                        int at = triangle * 3;
                        if (at + 2 >= indices.Length) continue;
                        int a = indices[at];
                        int b = indices[at + 1];
                        int c = indices[at + 2];
                        if (!ValidTriangle(a, b, c, vertexCount)) continue;
                        edges.Add(new GltfSelectionEdge(a, b));
                        edges.Add(new GltfSelectionEdge(b, c));
                        edges.Add(new GltfSelectionEdge(c, a));
                    }

                    var next = new SortedSet<int>();
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        if (selected.Contains(t / 3)) continue;
                        int a = indices[t];
                        int b = indices[t + 1];
                        int c = indices[t + 2];
                        if (!ValidTriangle(a, b, c, vertexCount)) continue;
                        if (edges.Contains(new GltfSelectionEdge(a, b)) ||
                            edges.Contains(new GltfSelectionEdge(b, c)) ||
                            edges.Contains(new GltfSelectionEdge(c, a)))
                            next.Add(t / 3);
                    }
                    foreach (int triangle in next)
                    {
                        if (FindElementTarget(group, -1, null, triangle) != null) continue;
                        if (Add(TriangleTarget(group, triangle))) added++;
                    }
                }
            }
            return added;
        }

        // Narrows element targets by one boundary step on each mesh copy. A selected
        // vertex is removed when one of its connected vertices is not selected. A
        // selected edge is removed when one of its endpoints has another edge that is
        // not selected. A selected triangle is removed when one of its edges has no
        // other selected triangle. Elements with no neighbours stay. Whole-mesh, node,
        // actor and model targets do not change. Locked targets are kept. Returns the
        // number removed.
        public int Shrink()
        {
            IReadOnlyList<GltfSelectionGroup> groups = GetGroups();
            int removed = 0;
            foreach (GltfSelectionGroup group in groups)
            {
                if (group.WholeMesh) continue;
                RuntimeMesh mesh = group.Mesh;
                if (mesh.Vertices == null || mesh.Indices == null) continue;
                int[] indices = mesh.Indices;
                int vertexCount = mesh.Vertices.Length;

                if (group.Vertices.Count > 0)
                {
                    var selected = new HashSet<int>(group.Vertices);
                    var neighbours = new Dictionary<int, HashSet<int>>();
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        int a = indices[t];
                        int b = indices[t + 1];
                        int c = indices[t + 2];
                        if (!ValidTriangle(a, b, c, vertexCount)) continue;
                        AddNeighbour(neighbours, a, b);
                        AddNeighbour(neighbours, a, c);
                        AddNeighbour(neighbours, b, c);
                    }
                    foreach (int vertex in group.Vertices)
                    {
                        if (!HasOutsideNeighbour(selected, neighbours, vertex)) continue;
                        GltfSelectionTarget found = FindElementTarget(group, vertex, null, -1);
                        if (found != null && Remove(found)) removed++;
                    }
                }

                if (group.Edges.Count > 0)
                {
                    var selected = new HashSet<GltfSelectionEdge>(group.Edges);
                    var incident = new Dictionary<int, HashSet<GltfSelectionEdge>>();
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        int a = indices[t];
                        int b = indices[t + 1];
                        int c = indices[t + 2];
                        if (!ValidTriangle(a, b, c, vertexCount)) continue;
                        AddIncident(incident, a, new GltfSelectionEdge(a, b));
                        AddIncident(incident, b, new GltfSelectionEdge(a, b));
                        AddIncident(incident, b, new GltfSelectionEdge(b, c));
                        AddIncident(incident, c, new GltfSelectionEdge(b, c));
                        AddIncident(incident, c, new GltfSelectionEdge(c, a));
                        AddIncident(incident, a, new GltfSelectionEdge(c, a));
                    }
                    foreach (GltfSelectionEdge edge in group.Edges)
                    {
                        if (!HasOutsideEdge(selected, incident, edge.VertexA) &&
                            !HasOutsideEdge(selected, incident, edge.VertexB))
                            continue;
                        GltfSelectionTarget found = FindElementTarget(group, -1, edge, -1);
                        if (found != null && Remove(found)) removed++;
                    }
                }

                if (group.Triangles.Count > 0)
                {
                    var edgeCounts = new Dictionary<GltfSelectionEdge, int>();
                    foreach (int triangle in group.Triangles)
                    {
                        int at = triangle * 3;
                        if (at + 2 >= indices.Length) continue;
                        int a = indices[at];
                        int b = indices[at + 1];
                        int c = indices[at + 2];
                        if (!ValidTriangle(a, b, c, vertexCount)) continue;
                        CountEdge(edgeCounts, a, b);
                        CountEdge(edgeCounts, b, c);
                        CountEdge(edgeCounts, c, a);
                    }
                    foreach (int triangle in group.Triangles)
                    {
                        int at = triangle * 3;
                        if (at + 2 >= indices.Length) continue;
                        int a = indices[at];
                        int b = indices[at + 1];
                        int c = indices[at + 2];
                        if (!ValidTriangle(a, b, c, vertexCount)) continue;
                        if (EdgeCount(edgeCounts, a, b) >= 2 && EdgeCount(edgeCounts, b, c) >= 2 &&
                            EdgeCount(edgeCounts, c, a) >= 2)
                            continue;
                        GltfSelectionTarget found = FindElementTarget(group, -1, null, triangle);
                        if (found != null && Remove(found)) removed++;
                    }
                }
            }
            return removed;
        }

        private static bool ValidTriangle(int a, int b, int c, int vertexCount)
        {
            return a >= 0 && b >= 0 && c >= 0 && a < vertexCount && b < vertexCount && c < vertexCount;
        }

        private static void AddVertexNeighbour(HashSet<int> selected, SortedSet<int> next, int a, int b)
        {
            if (a == b) return;
            if (selected.Contains(a) && !selected.Contains(b)) next.Add(b);
            if (selected.Contains(b) && !selected.Contains(a)) next.Add(a);
        }

        private static void AddEdgeNeighbour(HashSet<int> endpoints, HashSet<GltfSelectionEdge> next, int a, int b)
        {
            if (a == b) return;
            if (endpoints.Contains(a) || endpoints.Contains(b)) next.Add(new GltfSelectionEdge(a, b));
        }

        private static GltfSelectionEdge[] SortEdges(HashSet<GltfSelectionEdge> edges)
        {
            GltfSelectionEdge[] sorted = edges.ToArray();
            Array.Sort(sorted, (left, right) => left.VertexA != right.VertexA
                ? left.VertexA.CompareTo(right.VertexA)
                : left.VertexB.CompareTo(right.VertexB));
            return sorted;
        }

        private static void AddNeighbour(Dictionary<int, HashSet<int>> neighbours, int a, int b)
        {
            if (a == b) return;
            AddNeighbourOneWay(neighbours, a, b);
            AddNeighbourOneWay(neighbours, b, a);
        }

        private static void AddNeighbourOneWay(Dictionary<int, HashSet<int>> neighbours, int from, int to)
        {
            if (!neighbours.TryGetValue(from, out HashSet<int> set))
            {
                set = new HashSet<int>();
                neighbours.Add(from, set);
            }
            set.Add(to);
        }

        private static bool HasOutsideNeighbour(HashSet<int> selected, Dictionary<int, HashSet<int>> neighbours,
            int vertex)
        {
            if (!neighbours.TryGetValue(vertex, out HashSet<int> set)) return false;
            foreach (int neighbour in set)
                if (!selected.Contains(neighbour)) return true;
            return false;
        }

        private static void AddIncident(Dictionary<int, HashSet<GltfSelectionEdge>> incident, int vertex,
            GltfSelectionEdge edge)
        {
            if (!incident.TryGetValue(vertex, out HashSet<GltfSelectionEdge> set))
            {
                set = new HashSet<GltfSelectionEdge>();
                incident.Add(vertex, set);
            }
            set.Add(edge);
        }

        private static bool HasOutsideEdge(HashSet<GltfSelectionEdge> selected,
            Dictionary<int, HashSet<GltfSelectionEdge>> incident, int vertex)
        {
            if (!incident.TryGetValue(vertex, out HashSet<GltfSelectionEdge> set)) return false;
            foreach (GltfSelectionEdge edge in set)
                if (!selected.Contains(edge)) return true;
            return false;
        }

        private static void CountEdge(Dictionary<GltfSelectionEdge, int> edgeCounts, int a, int b)
        {
            if (a == b) return;
            var edge = new GltfSelectionEdge(a, b);
            edgeCounts.TryGetValue(edge, out int count);
            edgeCounts[edge] = count + 1;
        }

        private static int EdgeCount(Dictionary<GltfSelectionEdge, int> edgeCounts, int a, int b)
        {
            if (a == b) return 0;
            edgeCounts.TryGetValue(new GltfSelectionEdge(a, b), out int count);
            return count;
        }

        // Finds the selected target for one element of a mesh copy, so hit-based and
        // factory-based targets with the same element match. vertex, edge and triangle
        // are exclusive; -1 or null skips that kind.
        private GltfSelectionTarget FindElementTarget(GltfSelectionGroup group, int vertex,
            GltfSelectionEdge? edge, int triangle)
        {
            for (int i = 0; i < _targets.Count; i++)
            {
                GltfSelectionTarget target = _targets[i];
                if (!ReferenceEquals(target.Mesh, group.Mesh) || target.InstanceIndex != group.InstanceIndex)
                    continue;
                if (vertex >= 0 && target.HasVertex && target.VertexIndex == vertex) return target;
                if (edge.HasValue && target.HasEdge && target.EdgeVertexA == edge.Value.VertexA &&
                    target.EdgeVertexB == edge.Value.VertexB)
                    return target;
                if (triangle >= 0 && target.HasTriangle && target.TriangleIndex == triangle) return target;
            }
            return null;
        }

        private static GltfSelectionTarget VertexTarget(GltfSelectionGroup group, int vertex)
        {
            GltfSelectionTarget target = GroupTarget(group);
            target.VertexIndex = vertex;
            return target;
        }

        private static GltfSelectionTarget EdgeTarget(GltfSelectionGroup group, GltfSelectionEdge edge)
        {
            GltfSelectionTarget target = GroupTarget(group);
            target.EdgeVertexA = edge.VertexA;
            target.EdgeVertexB = edge.VertexB;
            return target;
        }

        private static GltfSelectionTarget TriangleTarget(GltfSelectionGroup group, int triangle)
        {
            GltfSelectionTarget target = GroupTarget(group);
            target.TriangleIndex = triangle;
            return target;
        }

        private static GltfSelectionTarget GroupTarget(GltfSelectionGroup group)
        {
            return new GltfSelectionTarget
            {
                Actor = group.Actor,
                Model = group.Model,
                Mesh = group.Mesh,
                InstanceIndex = group.InstanceIndex
            };
        }

        // Maps selected targets from an old actor to a new actor loaded from the same
        // document (usually after a reload). Targets use persistent EditIds to find the
        // matching node, mesh and primitive in the new model. Targets that cannot be
        // resolved, or whose element indices are no longer valid, are dropped. Returns
        // the number of remapped targets.
        public int Remap(GltfActor oldActor, GltfActor newActor)
        {
            if (oldActor == null) throw new ArgumentNullException(nameof(oldActor));
            if (newActor == null) throw new ArgumentNullException(nameof(newActor));
            if (newActor.Model == null) throw new ArgumentException("New actor has no model.", nameof(newActor));
            if (ReferenceEquals(oldActor, newActor)) return 0;

            int remapped = 0;
            var updated = new List<GltfSelectionTarget>(_targets.Count);
            foreach (GltfSelectionTarget target in _targets)
            {
                if (!IsRelated(target, oldActor))
                {
                    updated.Add(target);
                    continue;
                }

                if (TryResolve(target, oldActor, newActor, out GltfSelectionTarget mapped))
                {
                    updated.Add(mapped);
                    remapped++;
                }
            }

            GltfSelectionTarget active = Active;
            if (active != null && IsRelated(active, oldActor))
            {
                if (TryResolve(active, oldActor, newActor, out GltfSelectionTarget mapped)) active = mapped;
                else active = null;
            }

            var mappedLocks = new List<GltfSelectionTarget>(_locks.Count);
            foreach (GltfSelectionTarget locked in _locks)
            {
                GltfSelectionTarget mappedLock = locked;
                if (IsRelated(locked, oldActor))
                {
                    if (!TryResolve(locked, oldActor, newActor, out mappedLock)) continue;
                }

                bool duplicate = false;
                for (int i = 0; i < mappedLocks.Count; i++)
                    if (mappedLocks[i].SameTarget(mappedLock)) { duplicate = true; break; }
                if (!duplicate) mappedLocks.Add(mappedLock);
            }

            _targets.Clear();
            _targets.AddRange(updated);
            _locks.Clear();
            _locks.AddRange(mappedLocks);
            Active = active;
            return remapped;
        }

        private static bool IsRelated(GltfSelectionTarget target, GltfActor oldActor)
        {
            if (ReferenceEquals(target.Actor, oldActor)) return true;
            return target.Actor == null && ReferenceEquals(target.Model, oldActor.Model);
        }

        private static bool TryResolve(GltfSelectionTarget source, GltfActor oldActor, GltfActor newActor,
            out GltfSelectionTarget mapped)
        {
            mapped = null;
            RuntimeModel model = newActor.Model;

            RuntimeNode node = null;
            if (source.Node != null)
            {
                node = FindNode(model, source);
                if (node == null) return false;
            }

            RuntimeMesh mesh = null;
            if (source.Mesh != null)
            {
                mesh = FindMesh(model, source);
                if (mesh == null) return false;
            }

            bool keepActor = ReferenceEquals(source.Actor, oldActor);
            mapped = new GltfSelectionTarget
            {
                Actor = keepActor ? newActor : null,
                Model = model,
                Node = node,
                Mesh = mesh,
                InstanceIndex = source.InstanceIndex,
                TriangleIndex = source.TriangleIndex,
                VertexIndex = source.VertexIndex,
                EdgeVertexA = source.EdgeVertexA,
                EdgeVertexB = source.EdgeVertexB,
                DocumentNodeId = node?.DocumentNodeId ?? mesh?.DocumentNodeId ?? -1,
                DocumentMeshId = mesh?.DocumentMeshId ?? -1,
                DocumentPrimitiveId = mesh?.DocumentPrimitiveId ?? -1,
                DocumentNodeEditId = node?.DocumentNodeEditId ?? mesh?.DocumentNodeEditId ?? source.DocumentNodeEditId,
                DocumentMeshEditId = mesh?.DocumentMeshEditId ?? -1,
                DocumentPrimitiveEditId = mesh?.DocumentPrimitiveEditId ?? -1
            };
            return mapped.IsValid;
        }

        private static RuntimeNode FindNode(RuntimeModel model, GltfSelectionTarget target)
        {
            if (target.DocumentNodeEditId >= 0)
                return model.Nodes.FirstOrDefault(node => node.DocumentNodeEditId == target.DocumentNodeEditId);
            if (target.Node == null) return null;
            if (target.Node.Index >= 0 && target.Node.Index < model.Nodes.Count &&
                model.Nodes[target.Node.Index].Name == target.Node.Name)
                return model.Nodes[target.Node.Index];
            return null;
        }

        private static RuntimeMesh FindMesh(RuntimeModel model, GltfSelectionTarget target)
        {
            if (target.DocumentMeshEditId >= 0)
            {
                RuntimeMesh match = model.Meshes.FirstOrDefault(mesh =>
                    mesh.DocumentMeshEditId == target.DocumentMeshEditId &&
                    mesh.DocumentPrimitiveEditId == target.DocumentPrimitiveEditId &&
                    (target.DocumentNodeEditId < 0 ||
                     mesh.DocumentNodeEditId < 0 ||
                     mesh.DocumentNodeEditId == target.DocumentNodeEditId));
                if (match != null) return match;
            }

            // Hand-built models have no EditIds. Match the same mesh index and name.
            if (target.Mesh != null && target.DocumentMeshEditId < 0 &&
                target.Mesh.MeshIndex >= 0 && target.Mesh.MeshIndex < model.Meshes.Count)
            {
                RuntimeMesh byIndex = model.Meshes[target.Mesh.MeshIndex];
                if (byIndex.Name == target.Mesh.Name) return byIndex;
            }
            return null;
        }

        private int IndexOf(GltfSelectionTarget target)
        {
            for (int i = 0; i < _targets.Count; i++)
                if (_targets[i].SameTarget(target)) return i;
            return -1;
        }
    }
}
