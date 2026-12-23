using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 1 tests: the Core document layer beside GltfModel.
    internal static class DocumentTests
    {
        private static string _root;
        private static string[] _models;

        public static void RunAll(string root, string[] models)
        {
            _root = root;
            _models = models;

            Console.WriteLine();
            Console.WriteLine("Phase 1 document tests:");

            Harness.Run("Document_Load_RebuildsTheSameViewAsLoader", LoadMatchesLoader);
            Harness.Run("Document_AddNode_LinksParentChildAndRoots", AddNodeLinks);
            Harness.Run("Document_SetParent_MovesNodeAndRejectsCycles", SetParentRules);
            Harness.Run("Document_RemoveNode_ReparentsChildrenAndRenumbers", RemoveNodeReparents);
            Harness.Run("Document_AttachMesh_SharesMeshAcrossNodes", AttachMeshShares);
            Harness.Run("Document_MakeUnique_CopiesMeshAndMorphs", MakeUniqueCopies);
            Harness.Run("Document_MorphWeights_ArePerNode", MorphWeightsPerNode);
            Harness.Run("Document_EditSharedMesh_ChangesEveryUser", EditSharedMesh);
            Harness.Run("Document_AddMeshAndPrimitive_BuildsRuntimeView", AddMeshAndPrimitive);
            Harness.Run("Document_RemoveMesh_RejectsWhenUsed", RemoveMeshRules);
            Harness.Run("Document_Validation_DetectsBrokenLinks", ValidationDetectsBroken);
            Harness.Run("Document_RemoveNode_RemapsAnimationChannels", RemoveNodeRemapsAnimations);
        }

        private static string PathOf(string rel) => Path.Combine(_root, rel);

        private static string Showcase =>
            _models.FirstOrDefault(m => m.EndsWith("ModelLab/Models/ShowcaseDemo03.glb", StringComparison.Ordinal))
            ?? _models[0];

        private static void AssertValid(GltfDocument doc, string label)
        {
            IReadOnlyList<GltfValidationIssue> issues = doc.Validate();
            Assert.True(issues.Count == 0, $"{label}: validation issues:\n      " + string.Join("\n      ", issues));
        }

        private static int FirstModelWithAnimation()
        {
            for (int i = 0; i < _models.Length; i++)
            {
                GltfModel model = new GltfLoader().Load(PathOf(_models[i]));
                if (model.Animations.Any(a => a.Channels.Any(c => c.Pointer == null && c.NodeIndex >= 0))) return i;
            }
            return -1;
        }

        // ---- tests -------------------------------------------------------------------------

        private static void LoadMatchesLoader()
        {
            foreach (string rel in _models)
            {
                GltfModel loader = new GltfLoader().Load(PathOf(rel));
                GltfDocument doc = GltfDocument.Load(PathOf(rel));

                string name = Path.GetFileName(rel);
                Assert.Equal(loader.DescribeCounts(name), doc.Model.DescribeCounts(name), $"{rel}: document view differs from loader");
                Assert.Equal(loader.Nodes.Count, doc.Nodes.Count, $"{rel}: node count");
                Assert.Equal(loader.Meshes.Count, doc.Model.Meshes.Count, $"{rel}: runtime mesh count");
                Assert.Equal(loader.RootNodeIndices.Count, doc.SceneRoots.Count, $"{rel}: scene roots");

                int sourceMeshes = loader.Meshes.Select(m => m.SourceMeshIndex).Distinct().Count();
                Assert.Equal(sourceMeshes, doc.Meshes.Count, $"{rel}: glTF mesh count");

                AssertValid(doc, $"{rel} after load");
            }
        }

        private static void AddNodeLinks()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            int before = doc.Nodes.Count;

            GltfDocumentNode rootNode = doc.AddNode("NewRoot");
            GltfDocumentNode child = doc.AddNode("NewChild", rootNode.Id);

            Assert.Equal(before + 2, doc.Model.Nodes.Count, "Model.Nodes count");
            Assert.True(ReferenceEquals(child.Parent, rootNode), "child.Parent");
            Assert.True(rootNode.Children.Contains(child), "rootNode.Children");
            Assert.Equal(rootNode.Node.Index, child.Node.ParentIndex, "child ParentIndex");
            Assert.True(doc.SceneRoots.Contains(rootNode), "new parentless node is a scene root");
            Assert.True(doc.Model.RootNodeIndices.Contains(rootNode.Node.Index), "Model.RootNodeIndices");
            Assert.True(!rootNode.IsSourceBacked, "new node is not source backed");

            rootNode.Node.Translation = new Vector3(10f, 0f, 0f);
            child.Node.Translation = new Vector3(0f, 5f, 0f);
            doc.Model.UpdateWorldTransforms();
            Vector3 world = child.Node.WorldTransform.Translation;
            Assert.Close(10f, world.X, 1e-4f, "child world X");
            Assert.Close(5f, world.Y, 1e-4f, "child world Y");

            AssertValid(doc, "after AddNode");
        }

        private static void SetParentRules()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentNode a = doc.AddNode("A");
            GltfDocumentNode b = doc.AddNode("B");
            GltfDocumentNode c = doc.AddNode("C", a.Id);

            bool threw = false;
            try { doc.SetParent(a.Id, c.Id); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "SetParent must reject a move under the node's own child");

            threw = false;
            try { doc.SetParent(a.Id, a.Id); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "SetParent must reject a node as its own parent");

            doc.SetParent(c.Id, b.Id);
            Assert.True(ReferenceEquals(c.Parent, b), "c.Parent is b");
            Assert.True(!a.Children.Contains(c), "a no longer lists c");
            Assert.True(b.Children.Contains(c), "b lists c");
            Assert.True(!doc.SceneRoots.Contains(c), "parented node is not a scene root");

            doc.SetParent(b.Id, null);
            Assert.True(b.Parent == null, "b is a scene root again");
            Assert.True(doc.SceneRoots.Contains(b), "SceneRoots contains b");
            Assert.True(doc.Model.RootNodeIndices.Contains(b.Node.Index), "RootNodeIndices contains b");

            AssertValid(doc, "after SetParent");
        }

        private static void RemoveNodeReparents()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentNode r = doc.AddNode("R");
            GltfDocumentNode p = doc.AddNode("P", r.Id);
            GltfDocumentNode c1 = doc.AddNode("C1", p.Id);
            GltfDocumentNode c2 = doc.AddNode("C2", p.Id);
            doc.AddNode("S", r.Id);

            int pIndex = p.Index;
            int total = doc.Nodes.Count;
            doc.RemoveNode(p.Id);

            Assert.Equal(total - 1, doc.Nodes.Count, "node count after remove");
            Assert.True(doc.FindNode(p.Id) == null, "removed node is gone");
            Assert.True(ReferenceEquals(c1.Parent, r) && ReferenceEquals(c2.Parent, r), "children moved to grandparent");
            Assert.Equal(pIndex, c1.Index, "c1 took the removed node's index");
            Assert.Equal(pIndex + 1, c2.Index, "c2 followed");
            Assert.True(r.Children.Contains(c1) && r.Children.Contains(c2), "grandparent lists both children");
            AssertValid(doc, "after RemoveNode");

            // Removing a loaded node with children must leave the document and model consistent.
            GltfDocument loaded = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentNode branch = loaded.Nodes
                .Where(n => n.Children.Count > 0)
                .OrderBy(n => n.Index)
                .FirstOrDefault();
            if (branch != null)
            {
                int childCount = branch.Children.Count;
                int before = loaded.Nodes.Count;
                loaded.RemoveNode(branch.Id);
                Assert.Equal(before - 1, loaded.Nodes.Count, "loaded node removed");
                Assert.Equal(before - 1 + childCount - childCount, loaded.Nodes.Count, "count is stable");
                AssertValid(loaded, "after removing a loaded branch node");
            }
        }

        private static void FirstSharedMesh(GltfDocument doc, out GltfDocumentNode nodeA, out GltfDocumentNode nodeB, out GltfDocumentMesh mesh)
        {
            GltfDocumentNode source = doc.Nodes.FirstOrDefault(n => n.Mesh != null && n.Mesh.Primitives.Count > 0);
            Assert.True(source != null, "model has no mesh to share");
            nodeA = source;
            mesh = source.Mesh;
            nodeB = doc.AddNode("SharedUser");
            doc.AttachMesh(nodeB.Id, nodeA.Mesh.Id);
        }

        private static void AttachMeshShares()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            FirstSharedMesh(doc, out GltfDocumentNode nodeA, out GltfDocumentNode nodeB, out GltfDocumentMesh mesh);
            int users = doc.CountMeshUsers(mesh.Id);
            Assert.True(users >= 2, $"expected at least 2 users, got {users}");

            int entries = doc.Model.Meshes.Count(m => m.DocumentMeshId == mesh.Id);
            Assert.Equal(users * mesh.Primitives.Count, entries, "runtime entries for the shared mesh");

            GltfMesh entryB = doc.Model.Meshes.FirstOrDefault(m => m.DocumentNodeId == nodeB.Id && m.DocumentMeshId == mesh.Id);
            Assert.NotNull(entryB, "new node has a runtime entry");
            Assert.Equal(nodeB.Node.Index, entryB.SourceNodeIndex, "runtime entry node index");
            Assert.Equal(mesh.SourceMeshIndex, entryB.SourceMeshIndex, "runtime entry source mesh index");

            foreach (GltfMesh entry in doc.Model.Meshes.Where(m => m.DocumentMeshId == mesh.Id && m.DocumentNodeId >= 0))
                Assert.True(entry.Vertices != null && entry.Indices != null, "runtime entry has geometry");

            AssertValid(doc, "after sharing a mesh");
        }

        private static void MakeUniqueCopies()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            FirstSharedMesh(doc, out GltfDocumentNode nodeA, out GltfDocumentNode nodeB, out GltfDocumentMesh shared);

            int usersBefore = doc.CountMeshUsers(shared.Id);
            int sharedId = shared.Id;
            GltfDocumentPrimitive sharedPrim = shared.Primitives[0];

            int copyId = doc.MakeUniqueMesh(nodeA.Id);
            GltfDocumentMesh copy = doc.FindMesh(copyId);
            Assert.NotNull(copy, "new mesh exists");
            Assert.True(ReferenceEquals(nodeA.Mesh, copy), "nodeA uses the copy");
            Assert.True(ReferenceEquals(nodeB.Mesh, shared), "nodeB still uses the shared mesh");
            Assert.Equal(1, doc.CountMeshUsers(copyId), "copy has one user");
            Assert.Equal(usersBefore - 1, doc.CountMeshUsers(sharedId), "shared mesh lost one user");
            Assert.True(!copy.IsSourceBacked, "copy has no source JSON");
            Assert.Equal(shared.Primitives.Count, copy.Primitives.Count, "primitive count copied");

            GltfDocumentPrimitive copyPrim = copy.Primitives[0];
            Assert.True(!ReferenceEquals(copyPrim.Vertices, sharedPrim.Vertices), "vertices were cloned");
            Assert.True(!ReferenceEquals(copyPrim.Indices, sharedPrim.Indices), "indices were cloned");
            Assert.Equal(sharedPrim.Vertices.Length, copyPrim.Vertices.Length, "vertex count copied");
            Assert.Equal(sharedPrim.Vertices[0].Position, copyPrim.Vertices[0].Position, "first position copied");
            Assert.True(!copyPrim.IsSourceBacked && copyPrim.IsEdited, "copy is new and marked edited");

            if (sharedPrim.HasMorphTargets)
            {
                Assert.Equal(sharedPrim.MorphTargets.Count, copyPrim.MorphTargets.Count, "morph target count copied");
                Assert.True(!ReferenceEquals(sharedPrim.MorphTargets[0].Positions, copyPrim.MorphTargets[0].Positions),
                    "morph deltas were cloned");
            }

            Vector3 delta = new Vector3(0.5f, 0f, 0f);
            copyPrim.Vertices[0].Position += delta;
            copyPrim.MarkEdited();
            doc.Refresh();

            GltfMesh entryA = doc.Model.Meshes.First(m => m.DocumentNodeId == nodeA.Id && m.DocumentMeshId == copyId);
            GltfMesh entryB = doc.Model.Meshes.First(m => m.DocumentNodeId == nodeB.Id && m.DocumentMeshId == sharedId);
            Vector3 sharedBase = sharedPrim.Vertices[0].Position;
            float tolerance = sharedPrim.HasMorphTargets ? 1e-3f : 1e-6f;
            Assert.Close(sharedBase.X, entryB.Vertices[0].Position.X, 1e-6f, "shared user keeps the old position");
            Assert.Close(sharedBase.X + delta.X, entryA.Vertices[0].Position.X, tolerance, "unique user moved by the delta");

            AssertValid(doc, "after MakeUniqueMesh");
        }

        private static void MorphWeightsPerNode()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentNode owner = doc.Nodes.FirstOrDefault(n =>
                n.Mesh != null && n.Mesh.Primitives.Any(p => p.HasMorphTargets));
            if (owner == null)
            {
                Console.WriteLine("      skipped: model has no morph mesh in this fixture");
                return;
            }

            GltfDocumentMesh mesh = owner.Mesh;
            GltfDocumentPrimitive prim = mesh.Primitives.First(p => p.HasMorphTargets);
            int targetCount = prim.MorphTargets.Count;

            GltfDocumentNode other = doc.AddNode("MorphUser");
            doc.AttachMesh(other.Id, mesh.Id);

            owner.MorphWeights = new float[targetCount];
            other.MorphWeights = Enumerable.Repeat(1f, targetCount).ToArray();
            doc.Refresh();

            GltfMesh entryOwner = doc.Model.Meshes.First(m => m.DocumentNodeId == owner.Id && m.DocumentPrimitiveId == prim.Id);
            GltfMesh entryOther = doc.Model.Meshes.First(m => m.DocumentNodeId == other.Id && m.DocumentPrimitiveId == prim.Id);

            Assert.Close(prim.Vertices[0].Position.X, entryOwner.Vertices[0].Position.X, 1e-4f,
                "zero weights give the base position");
            Assert.Close(prim.Vertices[0].Position.X + prim.MorphTargets[0].Positions[0].X, entryOther.Vertices[0].Position.X, 1e-4f,
                "full weights add target 0 to the base position");
            Assert.Equal(targetCount, other.MorphWeights.Length, "other node keeps its own weight array");
            Assert.Equal(0f, owner.MorphWeights[0], "owner weights unchanged by other node");

            AssertValid(doc, "after per-node morph weights");
        }

        private static void EditSharedMesh()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentNode owner = doc.Nodes.FirstOrDefault(n =>
                n.Mesh != null && n.Mesh.Primitives.Any(p => !p.HasMorphTargets));
            Assert.True(owner != null, "model has no non-morph mesh");

            GltfDocumentMesh mesh = owner.Mesh;
            GltfDocumentPrimitive prim = mesh.Primitives.First(p => !p.HasMorphTargets);
            GltfDocumentNode other = doc.AddNode("EditUser");
            doc.AttachMesh(other.Id, mesh.Id);

            Vector3 delta = new Vector3(0.25f, 0f, 0f);
            prim.Vertices[0].Position += delta;
            prim.MarkEdited();
            doc.Refresh();

            foreach (GltfDocumentNode node in new[] { owner, other })
            {
                GltfMesh entry = doc.Model.Meshes.First(m => m.DocumentNodeId == node.Id && m.DocumentPrimitiveId == prim.Id);
                Assert.Close(prim.Vertices[0].Position.X, entry.Vertices[0].Position.X, 1e-6f,
                    "shared mesh edit shows on every user");
            }
            AssertValid(doc, "after editing a shared mesh");
        }

        private static GltfVertex[] Triangle(out int[] indices)
        {
            indices = new[] { 0, 1, 2 };
            return new[]
            {
                new GltfVertex { Position = new Vector3(0f, 0f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One },
                new GltfVertex { Position = new Vector3(1f, 0f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One },
                new GltfVertex { Position = new Vector3(0f, 1f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One }
            };
        }

        private static void AddMeshAndPrimitive()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentMesh mesh = doc.AddMesh("Triangle");
            Assert.True(!mesh.IsSourceBacked, "new mesh has no source JSON");
            Assert.Equal(0, mesh.Primitives.Count, "new mesh starts empty");

            GltfVertex[] vertices = Triangle(out int[] indices);
            GltfDocumentPrimitive prim = doc.AddPrimitive(mesh.Id, vertices, indices, 0);
            Assert.True(prim.IsEdited && !prim.IsSourceBacked, "added primitive is edited");

            GltfMesh entry = doc.Model.Meshes.First(m => m.DocumentMeshId == mesh.Id);
            Assert.True(ReferenceEquals(entry.Vertices, vertices), "runtime entry shares the document vertices");
            Assert.True(ReferenceEquals(entry.Indices, indices), "runtime entry shares the document indices");
            Assert.Equal(0, entry.MaterialIndex, "material index copied");
            Assert.Equal(-1, entry.SourceNodeIndex, "unattached mesh entry has no node");
            AssertValid(doc, "after AddMesh and AddPrimitive");

            GltfDocumentNode node = doc.AddNode("TriangleNode");
            doc.AttachMesh(node.Id, mesh.Id);
            GltfMesh attached = doc.Model.Meshes.First(m => m.DocumentMeshId == mesh.Id);
            Assert.Equal(node.Node.Index, attached.SourceNodeIndex, "entry points at the new node");
            Assert.Equal(node.Id, attached.DocumentNodeId, "entry carries the node id");
            AssertValid(doc, "after attaching the new mesh");

            bool threw = false;
            try { doc.AddPrimitive(mesh.Id, vertices, new[] { 0, 1, 3 }, 0); } catch (ArgumentException) { threw = true; }
            Assert.True(threw, "AddPrimitive must reject an out-of-range index");

            AssertValid(doc, "triangle mesh stays valid");
        }

        private static void RemoveMeshRules()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentMesh mesh = doc.AddMesh("TwoPrims");
            GltfDocumentPrimitive p1 = doc.AddPrimitive(mesh.Id, Triangle(out int[] i1), i1, 0);
            GltfDocumentPrimitive p2 = doc.AddPrimitive(mesh.Id, Triangle(out int[] i2), i2, 0);
            GltfDocumentNode node = doc.AddNode("User");
            doc.AttachMesh(node.Id, mesh.Id);

            bool threw = false;
            try { doc.RemoveMesh(mesh.Id); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "RemoveMesh must reject a used mesh");

            threw = false;
            try { doc.RemovePrimitive(p1.Id); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "RemovePrimitive must reject a used mesh");

            doc.DetachMesh(node.Id);
            doc.RemovePrimitive(p1.Id);
            Assert.Equal(1, mesh.Primitives.Count, "one primitive left");
            Assert.True(ReferenceEquals(mesh.Primitives[0], p2), "p2 is the remaining primitive");

            threw = false;
            try { doc.RemovePrimitive(p2.Id); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "RemovePrimitive must reject the last primitive");

            doc.RemoveMesh(mesh.Id);
            Assert.True(doc.FindMesh(mesh.Id) == null, "mesh removed");
            Assert.True(doc.Model.Meshes.All(m => m.DocumentMeshId != mesh.Id), "no runtime entries left for the removed mesh");
            AssertValid(doc, "after RemoveMesh");
        }

        private static void ValidationDetectsBroken()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            AssertValid(doc, "clean document");

            doc.Model.Nodes[0].ParentIndex = 9999;
            Assert.True(doc.Validate().Count > 0, "a broken ParentIndex must be reported");

            GltfDocument doc2 = GltfDocument.Load(PathOf(Showcase));
            doc2.Model.Meshes[0].DocumentMeshId = 9999;
            Assert.True(doc2.Validate().Count > 0, "a broken runtime entry must be reported");

            GltfDocument doc3 = GltfDocument.Load(PathOf(Showcase));
            doc3.AddNode("A");
            doc3.Model.RootNodeIndices.Add(9999);
            Assert.True(doc3.Validate().Count > 0, "an out-of-range root index must be reported");
        }

        private static void RemoveNodeRemapsAnimations()
        {
            int modelIndex = FirstModelWithAnimation();
            Assert.True(modelIndex >= 0, "no model with a node animation channel");
            string rel = _models[modelIndex];

            // Remove a node before the animated node: the channel index must move down one.
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            GltfAnimation animation = doc.Model.Animations.First(a => a.Channels.Any(c => c.Pointer == null && c.NodeIndex >= 0));
            GltfAnimationChannel channel = animation.Channels.First(c => c.Pointer == null && c.NodeIndex >= 0);
            int target = channel.NodeIndex;
            int removeIndex = target == 0 ? 1 : 0;
            GltfDocumentNode removeNode = doc.Nodes.First(n => n.Index == removeIndex);

            doc.RemoveNode(removeNode.Id);
            int expected = target > removeIndex ? target - 1 : target;
            Assert.Equal(expected, channel.NodeIndex, $"{rel}: channel node index after removing an earlier node");
            Assert.NotNull(animation.Sample(0f, true), "animation still samples");
            AssertValid(doc, $"{rel}: after removing an earlier node");

            // Remove the animated node itself: the channel must be disabled.
            GltfDocument doc2 = GltfDocument.Load(PathOf(rel));
            GltfAnimation animation2 = doc2.Model.Animations.First(a => a.Channels.Any(c => c.Pointer == null && c.NodeIndex >= 0));
            GltfAnimationChannel channel2 = animation2.Channels.First(c => c.Pointer == null && c.NodeIndex >= 0);
            GltfDocumentNode targetNode = doc2.Nodes.First(n => n.Index == channel2.NodeIndex);

            doc2.RemoveNode(targetNode.Id);
            Assert.Equal(-1, channel2.NodeIndex, $"{rel}: channel targeting a removed node is disabled");
            Assert.NotNull(animation2.Sample(0f, true), "animation still samples after target removal");
            AssertValid(doc2, $"{rel}: after removing the animated node");
        }
    }
}
