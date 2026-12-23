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
        }

        // Sets or clears (null) the skin's skeleton root node.
        public void SetSkinSkeleton(int skinIndex, int? skeletonNodeId)
        {
            GltfSkin skin = FindSkinOrThrow(skinIndex);
            skin.SkeletonRootIndex = skeletonNodeId.HasValue
                ? FindNodeOrThrow(skeletonNodeId.Value, nameof(skeletonNodeId)).Node.Index
                : (int?)null;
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
                    if (channel.Pointer != null && TryGetSkinPointerIndex(channel.Pointer, out int pointerSkin) &&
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
            foreach (GltfDocumentNode node in _nodes)
                if (node.Node.SkinIndex.HasValue && node.Node.SkinIndex.Value > skinIndex)
                    node.Node.SkinIndex--;

            RecomputeJointFlags();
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

        private static bool IsFinite(Matrix m) =>
            float.IsFinite(m.M11) && float.IsFinite(m.M12) && float.IsFinite(m.M13) && float.IsFinite(m.M14) &&
            float.IsFinite(m.M21) && float.IsFinite(m.M22) && float.IsFinite(m.M23) && float.IsFinite(m.M24) &&
            float.IsFinite(m.M31) && float.IsFinite(m.M32) && float.IsFinite(m.M33) && float.IsFinite(m.M34) &&
            float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43) && float.IsFinite(m.M44);

        private void RecomputeJointFlags()
        {
            foreach (GltfDocumentNode node in _nodes) node.Node.IsJoint = false;
            foreach (GltfSkin skin in Model.Skins)
            {
                if (skin?.JointIndices == null) continue;
                foreach (int joint in skin.JointIndices)
                {
                    foreach (GltfDocumentNode node in _nodes)
                    {
                        if (node.Node.Index == joint)
                        {
                            node.Node.IsJoint = true;
                            break;
                        }
                    }
                }
            }
        }

        private static bool TryGetSkinPointerIndex(string pointer, out int skinIndex)
        {
            skinIndex = -1;
            const string prefix = "/skins/";
            if (pointer == null || !pointer.StartsWith(prefix, StringComparison.Ordinal)) return false;

            int start = prefix.Length;
            int end = pointer.IndexOf('/', start);
            string number = end < 0 ? pointer.Substring(start) : pointer.Substring(start, end - start);
            return int.TryParse(number, out skinIndex) && skinIndex >= 0;
        }
    }
}
