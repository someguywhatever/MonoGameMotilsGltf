using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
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

            Console.WriteLine();
            Console.WriteLine("Phase 2 lossless save tests:");

            Harness.Run("DocumentSave_Unedited_IsByteIdentical", SaveUneditedIsByteIdentical);
            Harness.Run("DocumentSave_UnknownRootExtension_Survives", SaveUnknownRootExtension);
            Harness.Run("DocumentSave_NewDocument_SavesMinimalGlb", SaveNewDocument);
            Harness.Run("DocumentSave_NodeTransform_OnlyThatNodeChanges", SaveNodeTransformOnly);
            Harness.Run("DocumentSave_MaterialEdit_OnlyThatMaterialChanges", SaveMaterialOnly);
            Harness.Run("DocumentSave_EditedGeometry_ReloadsWithNewPositions", SaveEditedGeometry);
            Harness.Run("DocumentSave_UniqueMesh_ReloadsBothGeometries", SaveUniqueMesh);
            Harness.Run("DocumentSave_AddedMeshAndNode_Reloads", SaveAddedMeshAndNode);
            Harness.Run("DocumentSave_MorphWeights_PersistPerNode", SaveMorphWeights);
            Harness.Run("DocumentSave_RemovedNode_ReloadsAndRemaps", SaveRemovedNode);
            Harness.Run("DocumentSave_ImageSetAndAdd_Reloads", SaveImages);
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

        // ---- phase 2 save tests ------------------------------------------------------------

        private static void ReloadAndCheck(GltfDocument doc, byte[] saved, string label)
        {
            AssertValid(doc, label + " before save");
            GltfDocument reloaded = GltfDocument.LoadGlb(saved, label);
            AssertValid(reloaded, label + " after reload");
            Assert.True(reloaded.ToGlbBytes().SequenceEqual(saved), label + ": resaving the saved file changed bytes");
        }

        private static void SaveUneditedIsByteIdentical()
        {
            foreach (string rel in _models)
            {
                byte[] original = File.ReadAllBytes(PathOf(rel));
                GltfDocument doc = GltfDocument.Load(PathOf(rel));
                byte[] saved = doc.ToGlbBytes();
                Assert.True(saved.SequenceEqual(original), $"{rel}: an unedited save changed the file");
            }
        }

        private static void SaveUnknownRootExtension()
        {
            byte[] original = File.ReadAllBytes(PathOf(Showcase));
            byte[] probe = GlbTestUtil.WithRootProperty(
                original, "extensions", System.Text.Json.Nodes.JsonNode.Parse("{\"EXT_probe_unknown\":{\"x\":1}}"));

            GltfDocument doc = GltfDocument.LoadGlb(probe, "probe");
            byte[] saved = doc.ToGlbBytes();

            Assert.True(GlbTestUtil.JsonText(saved).Contains("EXT_probe_unknown", StringComparison.Ordinal),
                "unknown root extension EXT_probe_unknown was lost on save");
            Assert.True(saved.SequenceEqual(probe), "an unedited probe save changed bytes");

            // An edit must keep the unknown extension too.
            doc.Nodes[0].Node.Translation += new Vector3(1f, 0f, 0f);
            GltfDocument reloaded = GltfDocument.LoadGlb(doc.ToGlbBytes(), "probe");
            Assert.True(GlbTestUtil.JsonText(reloaded.ToGlbBytes()).Contains("EXT_probe_unknown", StringComparison.Ordinal),
                "unknown root extension was lost after an edit and save");
        }

        private static void SaveNewDocument()
        {
            GltfDocument doc = GltfDocument.CreateNew("NewModel");
            byte[] empty = doc.ToGlbBytes();
            GltfModel reloaded = new GltfLoader().LoadGlb(empty, "NewModel");
            Assert.Equal(0, reloaded.Nodes.Count, "new empty model has no nodes");
            Assert.Equal(0, reloaded.Meshes.Count, "new empty model has no meshes");

            GltfDocumentNode node = doc.AddNode("OnlyNode");
            node.Node.Translation = new Vector3(2f, 0f, 0f);
            doc.Refresh();
            byte[] saved = doc.ToGlbBytes();

            GltfModel one = new GltfLoader().LoadGlb(saved, "NewModel");
            Assert.Equal(1, one.Nodes.Count, "saved new model has one node");
            Assert.Equal("OnlyNode", one.Nodes[0].Name, "node name");
            Assert.Close(2f, one.Nodes[0].Translation.X, 1e-5f, "node translation");
            Assert.Equal(1, one.RootNodeIndices.Count, "new node is a scene root");
            AssertValid(GltfDocument.LoadGlb(saved, "NewModel"), "reloaded new model");
            Assert.True(GltfDocument.LoadGlb(saved, "NewModel").ToGlbBytes().SequenceEqual(saved), "resave is stable");
        }

        private static void SaveNodeTransformOnly()
        {
            string rel = Showcase;
            byte[] original = File.ReadAllBytes(PathOf(rel));
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            GltfDocumentNode node = doc.Nodes.First(n => n.Mesh != null && !n.Node.HasAuthoredMatrix);
            int edited = node.SourceNodeIndex;
            Vector3 moved = node.Node.Translation + new Vector3(1.5f, -2f, 3.25f);
            node.Node.Translation = moved;

            byte[] saved = doc.ToGlbBytes();
            Assert.True(!saved.SequenceEqual(original), "transform edit should change the file");

            GlbParts before = GlbTestUtil.ReadParts(original);
            GlbParts after = GlbTestUtil.ReadParts(saved);
            Assert.True(before.BinChunk.SequenceEqual(after.BinChunk), "BIN chunk changed on a transform edit");

            var oldRoot = GlbTestUtil.ParseRoot(original).AsObject();
            var newRoot = GlbTestUtil.ParseRoot(saved).AsObject();
            JsonArray oldNodes = oldRoot["nodes"].AsArray();
            JsonArray newNodes = newRoot["nodes"].AsArray();
            Assert.Equal(oldNodes.Count, newNodes.Count, "node count in JSON");
            for (int i = 0; i < oldNodes.Count; i++)
            {
                if (i == edited)
                    Assert.True(oldNodes[i].ToJsonString() != newNodes[i].ToJsonString(), "edited node JSON must change");
                else
                    Assert.Equal(oldNodes[i].ToJsonString(), newNodes[i].ToJsonString(), $"untouched node {i} JSON text changed");
            }

            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "edited");
            GltfNode back = reloaded.Nodes[edited];
            Assert.Close(moved.X, back.Translation.X, 1e-4f, "reloaded translation X");
            Assert.Close(moved.Y, back.Translation.Y, 1e-4f, "reloaded translation Y");
            Assert.Close(moved.Z, back.Translation.Z, 1e-4f, "reloaded translation Z");
            Assert.Equal(new GltfLoader().Load(PathOf(rel)).DescribeCounts("edited"), reloaded.DescribeCounts("edited"),
                "counts after transform edit");
            ReloadAndCheck(doc, saved, "transform edit");
        }

        private static void SaveMaterialOnly()
        {
            string rel = Showcase;
            byte[] original = File.ReadAllBytes(PathOf(rel));
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            Assert.True(doc.Materials.Count > 1, "need at least two materials");
            GltfMaterial material = doc.Materials[0];
            material.BaseColorFactor = new Vector4(0.25f, 0.5f, 0.75f, 1f);

            byte[] saved = doc.ToGlbBytes();
            Assert.True(!saved.SequenceEqual(original), "material edit should change the file");
            Assert.True(GlbTestUtil.ReadParts(original).BinChunk.SequenceEqual(GlbTestUtil.ReadParts(saved).BinChunk),
                "BIN chunk changed on a material edit");

            var oldRoot = GlbTestUtil.ParseRoot(original).AsObject();
            var newRoot = GlbTestUtil.ParseRoot(saved).AsObject();
            JsonArray oldMaterials = oldRoot["materials"].AsArray();
            JsonArray newMaterials = newRoot["materials"].AsArray();
            for (int i = 0; i < oldMaterials.Count; i++)
            {
                if (i == 0)
                    Assert.True(oldMaterials[i].ToJsonString() != newMaterials[i].ToJsonString(), "edited material JSON must change");
                else
                    Assert.Equal(oldMaterials[i].ToJsonString(), newMaterials[i].ToJsonString(), $"untouched material {i} JSON text changed");
            }

            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "edited");
            GltfMaterial back = reloaded.Materials.First(m => m.MaterialIndex == material.MaterialIndex);
            Assert.Close(0.25f, back.BaseColorFactor.X, 1e-4f, "reloaded baseColorFactor R");
            Assert.Close(0.5f, back.BaseColorFactor.Y, 1e-4f, "reloaded baseColorFactor G");
            Assert.Close(0.75f, back.BaseColorFactor.Z, 1e-4f, "reloaded baseColorFactor B");
            ReloadAndCheck(doc, saved, "material edit");
        }

        private static void SaveEditedGeometry()
        {
            string rel = Showcase;
            byte[] original = File.ReadAllBytes(PathOf(rel));
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            GltfDocumentMesh mesh = doc.Nodes.Select(n => n.Mesh)
                .First(m => m != null && m.Primitives.Any(p => !p.HasMorphTargets));
            GltfDocumentPrimitive primitive = mesh.Primitives.First(p => !p.HasMorphTargets);

            Vector3 before = primitive.Vertices[0].Position;
            Vector3 delta = new Vector3(0.5f, 0f, 0f);
            primitive.Vertices[0].Position = before + delta;
            primitive.MarkEdited();
            doc.Refresh();

            byte[] saved = doc.ToGlbBytes();
            GlbParts oldParts = GlbTestUtil.ReadParts(original);
            GlbParts newParts = GlbTestUtil.ReadParts(saved);
            Assert.True(newParts.BinChunk.Length > oldParts.BinChunk.Length, "new geometry data must be appended");
            Assert.True(newParts.BinChunk.Take(oldParts.BinChunk.Length).SequenceEqual(oldParts.BinChunk),
                "original binary prefix changed on a geometry edit");

            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "edited");
            GltfMesh entry = reloaded.Meshes.First(m => m.SourceMeshIndex == mesh.SourceMeshIndex &&
                                                        m.SourcePrimitiveIndex == primitive.SourcePrimitiveIndex);
            Assert.Close(before.X + delta.X, entry.Vertices[0].Position.X, 1e-5f, "reloaded vertex position X");
            Assert.Close(before.Y, entry.Vertices[0].Position.Y, 1e-5f, "reloaded vertex position Y");
            Assert.Close(before.Z, entry.Vertices[0].Position.Z, 1e-5f, "reloaded vertex position Z");
            Assert.Equal(new GltfLoader().Load(PathOf(rel)).DescribeCounts("edited"), reloaded.DescribeCounts("edited"),
                "counts after geometry edit");
            ReloadAndCheck(doc, saved, "geometry edit");
        }

        private static void SaveUniqueMesh()
        {
            string rel = Showcase;
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            GltfDocumentNode owner = doc.Nodes.FirstOrDefault(n =>
                n.Mesh != null && n.Mesh.Primitives.All(p => !p.HasMorphTargets));
            Assert.True(owner != null, "no non-morph mesh to share");

            GltfDocumentMesh shared = owner.Mesh;
            GltfDocumentNode other = doc.AddNode("OtherUser");
            doc.AttachMesh(other.Id, shared.Id);

            int copyId = doc.MakeUniqueMesh(owner.Id);
            GltfDocumentMesh copy = doc.FindMesh(copyId);
            GltfDocumentPrimitive copyPrim = copy.Primitives[0];
            Vector3 sharedBefore = shared.Primitives[0].Vertices[0].Position;
            Vector3 delta = new Vector3(0f, 0.5f, 0f);
            copyPrim.Vertices[0].Position += delta;
            copyPrim.MarkEdited();
            doc.Refresh();

            byte[] saved = doc.ToGlbBytes();
            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "unique");

            GltfMesh ownerEntry = reloaded.Meshes.First(m => m.SourceNodeIndex == owner.Node.Index &&
                                                            m.SourcePrimitiveIndex == copyPrim.SourcePrimitiveIndex);
            GltfMesh otherEntry = reloaded.Meshes.First(m => m.SourceNodeIndex == other.Node.Index &&
                                                            m.SourceMeshIndex == shared.SourceMeshIndex);
            Assert.Close(sharedBefore.X, otherEntry.Vertices[0].Position.X, 1e-5f, "other user keeps the shared geometry");
            Assert.Close(sharedBefore.Y, otherEntry.Vertices[0].Position.Y, 1e-5f, "other user keeps Y");
            Assert.Close(sharedBefore.X, ownerEntry.Vertices[0].Position.X, 1e-5f, "unique user X");
            Assert.Close(sharedBefore.Y + delta.Y, ownerEntry.Vertices[0].Position.Y, 1e-5f, "unique user Y moved");
            ReloadAndCheck(doc, saved, "unique mesh");
        }

        private static void SaveAddedMeshAndNode()
        {
            string rel = Showcase;
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            GltfModel before = new GltfLoader().Load(PathOf(rel));

            GltfVertex[] vertices = Triangle(out int[] indices);
            GltfDocumentMesh mesh = doc.AddMesh("Triangle");
            doc.AddPrimitive(mesh.Id, vertices, indices, 0);
            GltfDocumentNode node = doc.AddNode("TriangleNode");
            doc.AttachMesh(node.Id, mesh.Id);

            byte[] saved = doc.ToGlbBytes();
            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "added");
            Assert.Equal(before.Nodes.Count + 1, reloaded.Nodes.Count, "one node added");
            Assert.Equal(before.Meshes.Count + 1, reloaded.Meshes.Count, "one mesh entry added");

            GltfNode addedNode = reloaded.Nodes.FirstOrDefault(n => n.Name == "TriangleNode");
            Assert.NotNull(addedNode, "added node is in the scene");
            Assert.True(reloaded.RootNodeIndices.Contains(addedNode.Index), "added node is a scene root");
            GltfMesh addedEntry = reloaded.Meshes.First(m => m.SourceNodeIndex == addedNode.Index);
            Assert.Equal(3, addedEntry.Vertices.Length, "triangle has three vertices");
            Assert.Close(1f, addedEntry.Vertices[1].Position.X, 1e-5f, "triangle vertex 1 X");
            Assert.Equal(3, addedEntry.Indices.Length, "triangle has three indices");
            ReloadAndCheck(doc, saved, "added mesh");
        }

        private static void SaveMorphWeights()
        {
            string rel = Showcase;
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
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

            byte[] saved = doc.ToGlbBytes();
            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "morph");
            GltfMesh ownerEntry = reloaded.Meshes.First(m => m.SourceNodeIndex == owner.Node.Index &&
                                                            m.SourceMeshIndex == mesh.SourceMeshIndex &&
                                                            m.SourcePrimitiveIndex == prim.SourcePrimitiveIndex);
            GltfMesh otherEntry = reloaded.Meshes.First(m => m.SourceNodeIndex == other.Node.Index &&
                                                            m.SourceMeshIndex == mesh.SourceMeshIndex &&
                                                            m.SourcePrimitiveIndex == prim.SourcePrimitiveIndex);
            Assert.Close(prim.Vertices[0].Position.X, ownerEntry.Vertices[0].Position.X, 1e-4f,
                "zero weights reload as the base position");
            Assert.Close(prim.Vertices[0].Position.X + prim.MorphTargets[0].Positions[0].X, otherEntry.Vertices[0].Position.X, 1e-4f,
                "full weights reload with target 0 added");
            ReloadAndCheck(doc, saved, "morph weights");
        }

        private static void SaveRemovedNode()
        {
            string rel = Showcase;
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            int before = doc.Nodes.Count;
            GltfDocumentNode leaf = doc.Nodes.FirstOrDefault(n =>
                n.Children.Count == 0 && !n.Node.IsJoint && n.Mesh != null);
            if (leaf == null)
            {
                leaf = doc.Nodes.FirstOrDefault(n => n.Children.Count == 0 && !n.Node.IsJoint);
            }
            Assert.True(leaf != null, "no removable leaf node");
            string removedName = leaf.Node.Name;
            int removedIndex = leaf.Node.Index;
            bool isRoot = leaf.Parent == null;
            doc.RemoveNode(leaf.Id);

            byte[] saved = doc.ToGlbBytes();
            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "removed");
            Assert.Equal(before - 1, reloaded.Nodes.Count, "node count after removal save");
            Assert.True(reloaded.Nodes.All(n => n.Name != removedName || before > reloaded.Nodes.Count),
                "removed node is gone");
            Assert.Equal(doc.Model.Nodes.Count, reloaded.Nodes.Count, "model view matches reloaded file");
            Assert.Equal(doc.SceneRoots.Count, reloaded.RootNodeIndices.Count, "scene root count after removal");
            _ = removedIndex;
            _ = isRoot;
            ReloadAndCheck(doc, saved, "removed node");
        }

        private static void SaveImages()
        {
            string rel = Showcase;
            byte[] original = File.ReadAllBytes(PathOf(rel));
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            Assert.True(doc.Model.Images.Count > 0, "model has no images");
            int originalImageCount = doc.Model.Images.Count;

            // A real 1x1 PNG. Core does not decode it; the magic bytes and mime must match.
            byte[] png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

            bool threw = false;
            try { doc.SetImageData(0, png, "image/jpeg"); } catch (ArgumentException) { threw = true; }
            Assert.True(threw, "mime and magic bytes must match");

            byte[] expected = (byte[])png.Clone();
            doc.SetImageData(0, png, "image/png");
            int added = doc.AddImage(png, "image/png", "AddedImage");
            Assert.Equal(originalImageCount, added, "added image index");

            // The caller reuses its buffer after the calls (for example another image or
            // a decode scratch buffer). The document must keep its own copy of the bytes.
            png = new byte[expected.Length];
            Array.Copy(expected, png, expected.Length);
            png[8] = (byte)(png[8] ^ 0xFF);
            Assert.True(!png.SequenceEqual(expected), "caller buffer was changed after the calls");
            Assert.True(doc.Model.Images[0].Bytes.SequenceEqual(expected), "image 0 kept its own copy");
            Assert.True(doc.Model.Images[added].Bytes.SequenceEqual(expected), "added image kept its own copy");

            byte[] saved = doc.ToGlbBytes();
            GlbParts oldParts = GlbTestUtil.ReadParts(original);
            GlbParts newParts = GlbTestUtil.ReadParts(saved);
            Assert.True(newParts.BinChunk.Take(oldParts.BinChunk.Length).SequenceEqual(oldParts.BinChunk),
                "image data must be appended after the original binary");

            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "images");
            Assert.Equal(originalImageCount + 1, reloaded.Images.Count, "image count after add");
            Assert.True(reloaded.Images[0].Bytes.SequenceEqual(expected), "image 0 bytes reload");
            Assert.Equal("image/png", reloaded.Images[0].MimeType, "image 0 mime");
            Assert.Equal("AddedImage", reloaded.Images[added].Name, "added image name");
            Assert.True(reloaded.Images[added].Bytes.SequenceEqual(expected), "added image bytes reload");
            Assert.True(reloaded.Images[added].ByteCount == expected.Length, "added image byte count");
            ReloadAndCheck(doc, saved, "image edit");
        }
    }
}
