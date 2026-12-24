using System;
using System.Collections.Generic;
using System.Numerics;
using Matrix = System.Numerics.Matrix4x4;

namespace MonoGame.Motils.Gltf.Core
{
    // Skin creation and editing for GltfDocument.
    // Joint node arguments are document node ids. Stored joint indices are node indices.
    public sealed partial class GltfDocument
    {
        // Creates a skin from document node ids. Without explicit matrices, each joint gets
        // an identity inverse bind matrix. Returns the skin index.
        public int AddSkin(string name, IList<int> jointNodeIds, IList<Matrix> inverseBindMatrices = null,
            int? skeletonNodeId = null)
        {
            List<int> joints = ResolveJointNodeIds(jointNodeIds);
            List<Matrix> matrices = ResolveBindMatrices(joints.Count, inverseBindMatrices);
            int? skeleton = skeletonNodeId.HasValue
                ? FindNodeOrThrow(skeletonNodeId.Value, nameof(skeletonNodeId)).Node.Index
                : (int?)null;

            int index = Model.Skins.Count;
            Model.Skins.Add(new GltfSkin
            {
                EditId = NewEditId(),
                Name = string.IsNullOrEmpty(name) ? $"Skin_{index}" : name,
                JointIndices = joints,
                InverseBindMatrices = matrices,
                SkeletonRootIndex = skeleton,
                SourceSkinIndex = -1,
                InverseBindMatricesDirty = true
            });
            RecomputeJointFlags();
            SyncFromDocument();
            return index;
        }

        // Replaces the skin's joints. Bind matrices follow the same joint node when it is
        // kept; new joints get an identity matrix.
        public void SetSkinJoints(int skinIndex, IList<int> jointNodeIds)
        {
            GltfSkin skin = FindSkinOrThrow(skinIndex);
            List<int> joints = ResolveJointNodeIds(jointNodeIds);

            var oldMatrices = new Dictionary<int, Matrix>();
            if (skin.JointIndices != null && skin.InverseBindMatrices != null)
            {
                int count = Math.Min(skin.JointIndices.Count, skin.InverseBindMatrices.Count);
                for (int i = 0; i < count; i++)
                    oldMatrices[skin.JointIndices[i]] = skin.InverseBindMatrices[i];
            }

            var matrices = new List<Matrix>(joints.Count);
            foreach (int joint in joints)
                matrices.Add(oldMatrices.TryGetValue(joint, out Matrix matrix) ? matrix : Matrix.Identity);

            skin.JointIndices = joints;
            skin.InverseBindMatrices = matrices;
            skin.InverseBindMatricesDirty = true;
            RecomputeJointFlags();
            SyncFromDocument();
        }

        // Replaces the skin's inverse bind matrices. The count must match the joint count.
        public void SetSkinInverseBindMatrices(int skinIndex, IList<Matrix> inverseBindMatrices)
        {
            GltfSkin skin = FindSkinOrThrow(skinIndex);
            int joints = skin.JointIndices?.Count ?? 0;
            List<Matrix> matrices = ResolveBindMatrices(joints, inverseBindMatrices);
            skin.InverseBindMatrices = matrices;
            skin.InverseBindMatricesDirty = true;
            SyncFromDocument();
        }

        // Sets or clears (null) the skin's skeleton root node.
        public void SetSkinSkeleton(int skinIndex, int? skeletonNodeId)
        {
            GltfSkin skin = FindSkinOrThrow(skinIndex);
            skin.SkeletonRootIndex = skeletonNodeId.HasValue
                ? FindNodeOrThrow(skeletonNodeId.Value, nameof(skeletonNodeId)).Node.Index
                : (int?)null;
            SyncFromDocument();
        }

        // Assigns a skin to a node, or clears it with -1.
        public void AssignSkin(int nodeId, int skinIndex)
        {
            GltfDocumentNode node = FindNodeOrThrow(nodeId, nameof(nodeId));
            if (skinIndex < -1 || skinIndex >= Model.Skins.Count)
                throw new ArgumentOutOfRangeException(nameof(skinIndex));

            node.Node.SkinIndex = skinIndex < 0 ? (int?)null : skinIndex;
            SyncFromDocument();
        }

        // Removes an unused skin. Nodes that use a later skin move down one index.
        public void RemoveSkin(int skinIndex)
        {
            GltfSkin skin = FindSkinOrThrow(skinIndex);
            int uses = 0;
            foreach (GltfDocumentNode node in _nodes)
                if (node.Node.SkinIndex == skinIndex) uses++;
            if (uses > 0)
                throw new InvalidOperationException(
                    $"Skin {skinIndex} '{skin.Name}' is used by {uses} node(s). Assign another skin first.");

            foreach (GltfAnimation animation in Model.Animations)
            {
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel.Pointer != null && TryParsePointerIndex(channel.Pointer, "/skins/", out int pointerSkin) &&
                        pointerSkin >= skinIndex)
                    {
                        throw new InvalidOperationException(
                            pointerSkin == skinIndex
                                ? $"Skin {skinIndex} is used by an animation pointer."
                                : "An animation pointer names a later skin. Skin renumbering is not supported while later skins are animated.");
                    }
                }
            }

            Model.Skins.RemoveAt(skinIndex);
            _identityChanged = true;
            foreach (GltfDocumentNode node in _nodes)
                if (node.Node.SkinIndex.HasValue && node.Node.SkinIndex.Value > skinIndex)
                    node.Node.SkinIndex--;

            RecomputeJointFlags();
            SyncFromDocument();
        }

        // Makes an independent copy of a skin, including its joints, skeleton and bind
        // matrices. The copy is not assigned to any node. Returns the new skin index.
        public int DuplicateSkin(int skinIndex, string name = null)
        {
            GltfSkin source = FindSkinOrThrow(skinIndex);
            int index = Model.Skins.Count;
            Model.Skins.Add(new GltfSkin
            {
                EditId = NewEditId(),
                Name = name ?? source.Name,
                JointIndices = source.JointIndices != null ? new List<int>(source.JointIndices) : new List<int>(),
                InverseBindMatrices = source.InverseBindMatrices != null
                    ? new List<Matrix>(source.InverseBindMatrices) : new List<Matrix>(),
                SkeletonRootIndex = source.SkeletonRootIndex,
                SourceSkinIndex = -1,
                InverseBindMatricesDirty = true
            });
            RecomputeJointFlags();
            SyncFromDocument();
            return index;
        }

        // Reorders the skins array. Node skin assignments and KHR_animation_pointer skin
        // pointers are remapped. EditIds stay with their skins.
        public void ReorderSkins(IList<int> orderedSkinIndices)
        {
            ValidatePermutation(orderedSkinIndices, Model.Skins.Count, "Skin");
            int[] oldToNew = BuildIndexMap(orderedSkinIndices);
            var order = new List<GltfSkin>(Model.Skins.Count);
            foreach (int old in orderedSkinIndices) order.Add(Model.Skins[old]);
            Model.Skins.Clear();
            Model.Skins.AddRange(order);

            foreach (GltfDocumentNode node in _nodes)
                if (node.Node.SkinIndex.HasValue)
                    node.Node.SkinIndex = MapIndex(oldToNew, node.Node.SkinIndex.Value, "Skin");

            RemapAnimationPointerPrefix("/skins/", oldToNew, "skin");

            _identityChanged = true;
            SyncFromDocument();
        }

        private GltfDocumentNode FindNodeOrThrow(int nodeId, string parameterName)
        {
            GltfDocumentNode node = FindNode(nodeId);
            if (node == null) throw new ArgumentException($"No node with id {nodeId}.", parameterName);
            return node;
        }

        private GltfSkin FindSkinOrThrow(int skinIndex)
        {
            if (skinIndex < 0 || skinIndex >= Model.Skins.Count)
                throw new ArgumentOutOfRangeException(nameof(skinIndex), $"No skin with index {skinIndex}.");
            return Model.Skins[skinIndex];
        }

        private List<int> ResolveJointNodeIds(IList<int> jointNodeIds)
        {
            if (jointNodeIds == null || jointNodeIds.Count == 0)
                throw new ArgumentException("A skin needs at least one joint node.", nameof(jointNodeIds));

            var seen = new HashSet<int>();
            var joints = new List<int>(jointNodeIds.Count);
            foreach (int id in jointNodeIds)
            {
                if (!seen.Add(id))
                    throw new ArgumentException($"Joint node id {id} appears more than once.", nameof(jointNodeIds));
                joints.Add(FindNodeOrThrow(id, nameof(jointNodeIds)).Node.Index);
            }
            return joints;
        }

        private static List<Matrix> ResolveBindMatrices(int jointCount, IList<Matrix> inverseBindMatrices)
        {
            if (inverseBindMatrices == null)
            {
                var identity = new List<Matrix>(jointCount);
                for (int i = 0; i < jointCount; i++) identity.Add(Matrix.Identity);
                return identity;
            }

            if (inverseBindMatrices.Count != jointCount)
                throw new ArgumentException(
                    $"Expected {jointCount} inverse bind matrices for {jointCount} joints, got {inverseBindMatrices.Count}.",
                    nameof(inverseBindMatrices));

            var matrices = new List<Matrix>(jointCount);
            for (int i = 0; i < jointCount; i++)
            {
                Matrix m = inverseBindMatrices[i];
                if (!IsFinite(m))
                    throw new ArgumentException($"Inverse bind matrix {i} has a non-finite value.", nameof(inverseBindMatrices));
                matrices.Add(m);
            }
            return matrices;
        }

        private static bool IsFinite(Matrix m)
        {
            for (int row = 0; row < 4; row++)
                for (int col = 0; col < 4; col++)
                    if (!float.IsFinite(m[row, col])) return false;
            return true;
        }

        private void RecomputeJointFlags()
        {
            var joints = new HashSet<int>();
            foreach (GltfSkin skin in Model.Skins)
                if (skin?.JointIndices != null)
                    foreach (int joint in skin.JointIndices) joints.Add(joint);
            foreach (GltfDocumentNode node in _nodes) node.Node.IsJoint = joints.Contains(node.Node.Index);
        }
    }
}
