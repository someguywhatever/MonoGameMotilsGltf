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

        public int DocumentNodeId { get; internal set; } = -1;
        public int DocumentMeshId { get; internal set; } = -1;
        public int DocumentPrimitiveId { get; internal set; } = -1;
        public int DocumentNodeEditId { get; internal set; } = -1;
        public int DocumentMeshEditId { get; internal set; } = -1;
        public int DocumentPrimitiveEditId { get; internal set; } = -1;

        public bool HasMesh => Mesh != null;
        public bool HasNode => Node != null;
        public bool HasTriangle => TriangleIndex >= 0;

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
            return true;
        }

        internal bool SameTarget(GltfSelectionTarget other)
        {
            if (other == null) return false;
            return ReferenceEquals(Actor, other.Actor) &&
                   ReferenceEquals(Model, other.Model) &&
                   ReferenceEquals(Node, other.Node) &&
                   ReferenceEquals(Mesh, other.Mesh) &&
                   InstanceIndex == other.InstanceIndex &&
                   TriangleIndex == other.TriangleIndex;
        }
    }

    // Application selection state: an ordered set of targets plus a separate active
    // target. It holds no input behavior and no drawing state. The app calls it from
    // its own click and key handling, then asks GltfInspection or GltfDebugOverlay for
    // highlight lines.
    public sealed class GltfSelection
    {
        private readonly List<GltfSelectionTarget> _targets = new List<GltfSelectionTarget>();

        public IReadOnlyList<GltfSelectionTarget> Targets => _targets;
        public GltfSelectionTarget Active { get; private set; }
        public int Count => _targets.Count;
        public bool HasSelection => _targets.Count > 0;

        // Replaces the selection with one target and makes it active.
        public void Select(GltfSelectionTarget target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            _targets.Clear();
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

        // Removes a target. When the active target is removed, the last remaining target
        // becomes active, or the active target becomes null.
        public bool Remove(GltfSelectionTarget target)
        {
            if (target == null) return false;
            int index = IndexOf(target);
            if (index < 0) return false;

            GltfSelectionTarget removed = _targets[index];
            _targets.RemoveAt(index);
            if (ReferenceEquals(Active, removed) || Active != null && Active.SameTarget(removed))
                Active = _targets.Count > 0 ? _targets[_targets.Count - 1] : null;
            return true;
        }

        // Adds the target when absent, removes it when present. Returns true when the
        // target is selected at the end.
        public bool Toggle(GltfSelectionTarget target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (Contains(target))
            {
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

        public void Clear()
        {
            _targets.Clear();
            Active = null;
        }

        public bool Contains(GltfSelectionTarget target)
        {
            if (target == null) return false;
            return IndexOf(target) >= 0;
        }

        // True when a pick hit is covered by any selected target.
        public bool IsSelected(GltfPickHit hit)
        {
            if (hit == null) return false;
            for (int i = 0; i < _targets.Count; i++)
                if (_targets[i].MatchesHit(hit)) return true;
            return false;
        }

        // Adds every candidate not selected and removes every candidate selected.
        // Returns the selected count after the change.
        public int Invert(IEnumerable<GltfSelectionTarget> candidates)
        {
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            foreach (GltfSelectionTarget candidate in candidates)
            {
                if (candidate == null) continue;
                int index = IndexOf(candidate);
                if (index >= 0) _targets.RemoveAt(index);
                else _targets.Add(candidate);
            }

            if (Active != null && !Contains(Active))
                Active = _targets.Count > 0 ? _targets[_targets.Count - 1] : null;
            return _targets.Count;
        }

        // Maps selected targets from an old actor to a new actor loaded from the same
        // document (usually after a reload). Targets use persistent EditIds to find the
        // matching node, mesh and primitive in the new model. Targets that cannot be
        // resolved are dropped. Returns the number of remapped targets.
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

            _targets.Clear();
            _targets.AddRange(updated);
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
                DocumentNodeId = node?.DocumentNodeId ?? mesh?.DocumentNodeId ?? -1,
                DocumentMeshId = mesh?.DocumentMeshId ?? -1,
                DocumentPrimitiveId = mesh?.DocumentPrimitiveId ?? -1,
                DocumentNodeEditId = node?.DocumentNodeEditId ?? mesh?.DocumentNodeEditId ?? source.DocumentNodeEditId,
                DocumentMeshEditId = mesh?.DocumentMeshEditId ?? -1,
                DocumentPrimitiveEditId = mesh?.DocumentPrimitiveEditId ?? -1
            };
            return true;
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
