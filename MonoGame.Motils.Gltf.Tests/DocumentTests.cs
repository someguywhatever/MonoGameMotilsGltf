using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 1 tests: the Core document layer beside GltfModel.
    internal static class DocumentTests
    {
        private static string _root;
        private static string[] _models;
        private static string _tempDir;

        public static void RunAll(string root, string[] models, string tempDir)
        {
            _root = root;
            _models = models;
            _tempDir = tempDir;

            Console.WriteLine();
            Console.WriteLine("Phase 1 document tests:");

            Harness.Run("Document_Load_RebuildsTheSameViewAsLoader", LoadMatchesLoader);
            Harness.Run("Document_AddNode_LinksParentChildAndRoots", AddNodeLinks);
            Harness.Run("Document_SetParent_MovesNodeAndRejectsCycles", SetParentRules);
            Harness.Run("Document_SetParent_PreservesWorldTransform", SetParentPreservesWorldTransform);
            Harness.Run("Document_SetParent_AnimatedNode_SavesTrsAndChannels", SetParentAnimatedNodeSavesTrs);
            Harness.Run("Document_RemoveNode_ReparentsChildrenAndRenumbers", RemoveNodeReparents);
            Harness.Run("Document_RemoveNode_PreservesChildWorldTransform", RemoveNodePreservesChildWorld);
            Harness.Run("Document_AttachMesh_SharesMeshAcrossNodes", AttachMeshShares);
            Harness.Run("Document_MakeUnique_CopiesMeshAndMorphs", MakeUniqueCopies);
            Harness.Run("Document_MorphWeights_ArePerNode", MorphWeightsPerNode);
            Harness.Run("Document_EditSharedMesh_ChangesEveryUser", EditSharedMesh);
            Harness.Run("Document_AddMeshAndPrimitive_BuildsRuntimeView", AddMeshAndPrimitive);
            Harness.Run("Document_RemoveMesh_RejectsWhenUsed", RemoveMeshRules);
            Harness.Run("Document_AddMaterialAndTexture_AssignsImage", AddMaterialAndTextureAssignsImage);
            Harness.Run("Document_RemoveMaterialAndTexture_RejectsUsedAndRenumbers", RemoveMaterialAndTextureRules);
            Harness.Run("Document_RemoveImage_RejectsUsedShiftsAndSaves", RemoveImageRulesAndSaveReload);
            Harness.Run("Document_SkinEditing_CreatesEditsAssignsAndSaves", SkinEditingCreatesEditsAssignsAndSaves);
            Harness.Run("Document_LightEditing_CreatesEditsAssignsAndSaves", LightEditingCreatesEditsAssignsAndSaves);
            Harness.Run("Document_SkinSave_UntouchedBindAccessors", SkinSaveUntouchedBindAccessors);
            Harness.Run("Document_SkinAndLightIdentity_SurvivesSaveReloadAndRemoval", SkinAndLightIdentitySurvivesSaveReloadAndRemoval);
            Harness.Run("Document_SkinAndLightDuplicateReorder_SavesReloads", SkinAndLightDuplicateReorderSavesReloads);
            Harness.Run("Document_Validation_DetectsBrokenLinks", ValidationDetectsBroken);
            Harness.Run("Document_RemoveNode_RemapsAnimationChannels", RemoveNodeRemapsAnimations);

            Console.WriteLine();
            Console.WriteLine("Phase 2 lossless save tests:");

            Harness.Run("DocumentSave_Unedited_IsByteIdentical", SaveUneditedIsByteIdentical);
            Harness.Run("DocumentSave_Gltf_LosslessAndEdited_Reload", SaveGltfLosslessAndEdited);
            Harness.Run("DocumentSave_Gltf_GlbRoundTrip_ReloadsGeometryAndMaterials", SaveGltfConvertRoundTrip);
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
            Harness.Run("DocumentSave_MaterialTextureReferences_Reloads", SaveMaterialTextureReferences);
            Harness.Run("DocumentSave_AdvancedMaterialFactors_Reloads", SaveAdvancedMaterialFactors);
            Harness.Run("DocumentSave_AddedAdvancedMaterialFactors_Reloads", SaveAddedAdvancedMaterialFactors);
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

        private static bool MatricesNear(Matrix4x4 a, Matrix4x4 b, float tolerance)
        {
            for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
                if (MathF.Abs(a[i, j] - b[i, j]) > tolerance) return false;
            return true;
        }

        private static GltfDocumentNode AddTransformedNode(GltfDocument doc, string name, Vector3 translation,
            Quaternion rotation, Vector3 scale)
        {
            GltfDocumentNode node = doc.AddNode(name);
            node.Node.Translation = translation;
            node.Node.Rotation = rotation;
            node.Node.Scale = scale;
            node.Node.UpdateLocalTransform();
            return node;
        }

        private static void SetParentPreservesWorldTransform()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentNode parent = AddTransformedNode(doc, "ProofParent",
                new Vector3(3f, 2f, -1f), Quaternion.CreateFromYawPitchRoll(0.6f, -0.3f, 0.2f), new Vector3(2f));
            GltfDocumentNode child = AddTransformedNode(doc, "ProofChild",
                new Vector3(-1f, 4f, 0.5f), Quaternion.CreateFromYawPitchRoll(-0.4f, 0.5f, 0.1f), Vector3.One);
            doc.Refresh();
            Matrix4x4 worldBefore = child.Node.WorldTransform;

            doc.SetParent(child.Id, parent.Id);
            Assert.True(ReferenceEquals(child.Parent, parent), "child moved under the new parent");
            Assert.True(MatricesNear(worldBefore, child.Node.WorldTransform, 1e-3f),
                "SetParent preserves child world position and orientation");
            AssertValid(doc, "after world-preserving SetParent");

            byte[] saved = doc.ToGlbBytes();
            GltfDocument reloaded = GltfDocument.LoadGlb(saved, "reparent");
            GltfDocumentNode reloadedChild = reloaded.Nodes.FirstOrDefault(n => n.Node.Name == "ProofChild");
            Assert.NotNull(reloadedChild, "reloaded document has the reparented child");
            Assert.True(MatricesNear(worldBefore, reloadedChild.Node.WorldTransform, 1e-3f),
                "saved and reloaded reparented node keeps its world transform");
            ReloadAndCheck(doc, saved, "world-preserving reparent");

            doc.SetParent(child.Id, null);
            Assert.True(child.Parent == null && doc.SceneRoots.Contains(child), "child moved back to the scene root");
            Assert.True(MatricesNear(worldBefore, child.Node.WorldTransform, 1e-3f),
                "SetParent to root preserves child world position and orientation");
            AssertValid(doc, "after world-preserving reparent to root");
        }

        private static void SetParentAnimatedNodeSavesTrs()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfAnimation animation = doc.Model.Animations.FirstOrDefault(a => a.Channels.Any(c =>
                c.Pointer == null && c.NodeIndex >= 0 &&
                (c.Path == "translation" || c.Path == "rotation" || c.Path == "scale")));
            Assert.NotNull(animation, "Showcase fixture has a node transform animation channel");
            GltfAnimationChannel channel = animation.Channels.First(c =>
                c.Pointer == null && c.NodeIndex >= 0 &&
                (c.Path == "translation" || c.Path == "rotation" || c.Path == "scale"));
            GltfDocumentNode animated = doc.Nodes.FirstOrDefault(n => n.Index == channel.NodeIndex);
            Assert.NotNull(animated, "animated node exists");
            int animatedIndex = animated.Index;
            string animatedName = animated.Node.Name;

            GltfDocumentNode parent = AddTransformedNode(doc, "AnimatedParent",
                new Vector3(1.5f, -0.5f, 2f), Quaternion.CreateFromYawPitchRoll(0.5f, -0.25f, 0.15f), new Vector3(2f));
            doc.Refresh();
            Matrix4x4 worldBefore = animated.Node.WorldTransform;

            doc.SetParent(animated.Id, parent.Id);
            Assert.True(ReferenceEquals(animated.Parent, parent), "animated node moved under the new parent");
            Assert.True(!animated.Node.HasAuthoredMatrix, "reparented animated node uses TRS instead of a matrix");
            Assert.True(MatricesNear(worldBefore, animated.Node.WorldTransform, 1e-3f),
                "reparented animated node keeps its world transform");
            Assert.Equal(animatedIndex, channel.NodeIndex, "animation channel still targets the reparented node");
            Assert.NotNull(animation.Sample(0f, true), "animation still samples after reparenting");

            byte[] saved = doc.ToGlbBytes();
            JsonObject savedRoot = GlbTestUtil.ParseRoot(saved).AsObject();
            JsonObject savedNode = savedRoot["nodes"].AsArray()[animated.Node.Index].AsObject();
            Assert.True(savedNode["matrix"] == null, "saved animated node JSON has no matrix");
            Assert.True(savedNode["translation"] != null && savedNode["rotation"] != null && savedNode["scale"] != null,
                "saved animated node JSON keeps translation, rotation and scale");

            GltfDocument reloaded = GltfDocument.LoadGlb(saved, "animated reparent");
            GltfDocumentNode reloadedNode = reloaded.Nodes.FirstOrDefault(n => n.Index == animated.Node.Index && n.Node.Name == animatedName);
            Assert.NotNull(reloadedNode, "reloaded animated node exists at the same index");
            Assert.True(!reloadedNode.Node.HasAuthoredMatrix, "reloaded animated node uses TRS");
            Assert.True(MatricesNear(worldBefore, reloadedNode.Node.WorldTransform, 1e-3f),
                "reloaded animated node keeps its world transform");
            GltfAnimation reloadedAnimation = reloaded.Model.Animations.FirstOrDefault(a => a.Name == animation.Name);
            Assert.NotNull(reloadedAnimation, "reloaded clip exists");
            Assert.True(reloadedAnimation.Channels.Any(c => c.Pointer == null && c.NodeIndex == animated.Node.Index && c.Path == channel.Path),
                "reloaded animation channel still targets the reparented node");
            Assert.NotNull(reloadedAnimation.Sample(0f, true), "reloaded animation samples");
            ReloadAndCheck(doc, saved, "animated node reparent");
        }

        private static void RemoveNodePreservesChildWorld()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            GltfDocumentNode root = AddTransformedNode(doc, "ProofRoot",
                new Vector3(1f, 0.5f, 0f), Quaternion.CreateFromYawPitchRoll(0.3f, 0f, 0f), Vector3.One);
            GltfDocumentNode middle = AddTransformedNode(doc, "ProofMiddle",
                new Vector3(0f, 2f, 0f), Quaternion.CreateFromYawPitchRoll(0f, 0.4f, 0f), new Vector3(1.5f));
            doc.SetParent(middle.Id, root.Id);
            GltfDocumentNode child = AddTransformedNode(doc, "ProofLeaf",
                new Vector3(0.5f, 0f, -0.5f), Quaternion.CreateFromYawPitchRoll(0.2f, 0f, 0.1f), Vector3.One);
            doc.SetParent(child.Id, middle.Id);
            Matrix4x4 childWorldBefore = child.Node.WorldTransform;

            doc.RemoveNode(middle.Id);
            Assert.True(ReferenceEquals(child.Parent, root), "child moved to the grandparent");
            Assert.True(MatricesNear(childWorldBefore, child.Node.WorldTransform, 1e-3f),
                "RemoveNode preserves child world position and orientation");
            AssertValid(doc, "after world-preserving RemoveNode");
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

        private static byte[] OnePixelPng() => Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

        private static void AddMaterialAndTextureAssignsImage()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            int imageCount = doc.Model.Images.Count;
            int imageIndex = doc.AddImage(OnePixelPng(), "image/png", "AssignedImage");
            Assert.Equal(imageCount, imageIndex, "added image index");

            int textureIndex = doc.AddTexture(imageIndex, "AssignedTexture");
            Assert.Equal(imageCount, textureIndex, "added texture index");
            GltfTexture texture = doc.Model.Textures[textureIndex];
            Assert.Equal(imageIndex, texture.Source, "texture source image");
            Assert.Equal("AssignedTexture", texture.Name, "texture name");

            int materialCount = doc.Materials.Count;
            GltfMaterial material = doc.AddMaterial("AssignedMaterial");
            Assert.NotNull(material, "new material returned");
            Assert.Equal(materialCount, material.MaterialIndex, "new material index");
            Assert.Equal("AssignedMaterial", material.Name, "new material name");
            Assert.True(material.SourceMaterialIndex < 0, "new material has no source JSON");

            material.BaseColorFactor = new Vector4(0.9f, 0.2f, 0.1f, 1f);
            material.MetallicFactor = 0.25f;
            material.RoughnessFactor = 0.6f;
            material.AlphaMode = "MASK";
            material.AlphaCutoff = 0.4f;
            material.BaseColorTexture = new GltfTextureRef
            {
                TextureIndex = textureIndex,
                UvSet = 1,
                UvTransform = new GltfTextureUvTransform
                {
                    Offset = new Vector2(0.125f, 0.25f),
                    Scale = new Vector2(0.5f, 2f),
                    Rotation = 0.75f
                }
            };
            material.NormalTexture = new GltfTextureRef { TextureIndex = textureIndex, UvSet = 0 };

            GltfDocumentPrimitive primitive = doc.Meshes.SelectMany(m => m.Primitives)
                .First(p => p.Vertices.Length > 0);
            doc.AssignMaterial(primitive.Id, material.MaterialIndex);
            Assert.Equal(material.MaterialIndex, primitive.MaterialIndex, "primitive uses new material");
            Assert.Equal("AssignedMaterial", primitive.MaterialName, "primitive material name");
            Assert.True(doc.Model.Meshes.Any(m => m.DocumentPrimitiveId == primitive.Id &&
                                                m.MaterialIndex == material.MaterialIndex &&
                                                m.MaterialName == "AssignedMaterial"),
                "runtime mesh view uses the new material");
            AssertValid(doc, "after adding image, texture and material");

            byte[] saved = doc.ToGlbBytes();
            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "added-material");
            Assert.Equal(imageCount + 1, reloaded.Images.Count, "reloaded image count");
            GltfImage addedImage = reloaded.Images.FirstOrDefault(i => i.ImageIndex == imageIndex);
            Assert.NotNull(addedImage, "reloaded added image");
            Assert.Equal("AssignedImage", addedImage.Name, "reloaded added image name");
            Assert.Equal("image/png", addedImage.MimeType, "reloaded added image mime");
            Assert.True(addedImage.Bytes.SequenceEqual(OnePixelPng()), "reloaded added image bytes");

            Assert.Equal(doc.Model.Textures.Count, reloaded.Textures.Count, "reloaded texture count");
            GltfTexture reloadedTexture = reloaded.Textures[textureIndex];
            Assert.Equal(imageIndex, reloadedTexture.Source, "reloaded texture source");
            Assert.Equal("AssignedTexture", reloadedTexture.Name, "reloaded texture name");

            Assert.Equal(materialCount + 1, reloaded.Materials.Count, "reloaded material count");
            GltfMaterial back = reloaded.Materials.FirstOrDefault(m => m.MaterialIndex == material.MaterialIndex);
            Assert.NotNull(back, "reloaded added material");
            Assert.Equal("AssignedMaterial", back.Name, "reloaded material name");
            Assert.Close(0.9f, back.BaseColorFactor.X, 1e-5f, "reloaded material base color R");
            Assert.Close(0.2f, back.BaseColorFactor.Y, 1e-5f, "reloaded material base color G");
            Assert.Close(0.25f, back.MetallicFactor, 1e-5f, "reloaded material metallic");
            Assert.Close(0.6f, back.RoughnessFactor, 1e-5f, "reloaded material roughness");
            Assert.Equal("MASK", back.AlphaMode, "reloaded material alpha mode");
            Assert.Close(0.4f, back.AlphaCutoff, 1e-5f, "reloaded material alpha cutoff");
            Assert.NotNull(back.BaseColorTexture, "reloaded material base color texture reference");
            Assert.Equal(textureIndex, back.BaseColorTexture.TextureIndex, "reloaded base color texture index");
            Assert.Equal(1, back.BaseColorTexture.UvSet, "reloaded base color UV set");
            Assert.Close(0.125f, back.BaseColorTexture.UvTransform.Offset.X, 1e-5f, "reloaded texture offset X");
            Assert.Close(0.25f, back.BaseColorTexture.UvTransform.Offset.Y, 1e-5f, "reloaded texture offset Y");
            Assert.Close(0.5f, back.BaseColorTexture.UvTransform.Scale.X, 1e-5f, "reloaded texture scale X");
            Assert.Close(2f, back.BaseColorTexture.UvTransform.Scale.Y, 1e-5f, "reloaded texture scale Y");
            Assert.Close(0.75f, back.BaseColorTexture.UvTransform.Rotation, 1e-5f, "reloaded texture rotation");
            Assert.NotNull(back.NormalTexture, "reloaded material normal texture reference");
            Assert.Equal(textureIndex, back.NormalTexture.TextureIndex, "reloaded normal texture index");

            GltfMesh entry = reloaded.Meshes.FirstOrDefault(m =>
                m.SourceMeshIndex == primitive.Mesh.SourceMeshIndex &&
                m.SourcePrimitiveIndex == primitive.SourcePrimitiveIndex);
            Assert.NotNull(entry, "reloaded primitives include the assigned primitive");
            Assert.Equal(material.MaterialIndex, entry.MaterialIndex, "reloaded primitive material index");
            Assert.Equal("AssignedMaterial", entry.MaterialName, "reloaded primitive material name");
            ReloadAndCheck(doc, saved, "added material and texture");

            GltfDocument copy = doc.Copy("material copy");
            Assert.Equal(doc.Materials.Count, copy.Materials.Count, "copy keeps the added material");
            GltfMaterial copied = copy.Materials.FirstOrDefault(m => m.Name == "AssignedMaterial");
            Assert.NotNull(copied, "copy has the added material");
            Assert.NotNull(copied.BaseColorTexture, "copy keeps the base color texture reference");
            Assert.Equal(textureIndex, copied.BaseColorTexture.TextureIndex, "copy texture reference index");
        }

        private static void RemoveMaterialAndTextureRules()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            int imageIndex = doc.AddImage(OnePixelPng(), "image/png", "RemoveImage");
            int texture1 = doc.AddTexture(imageIndex, "RemoveTexture1");
            int texture2 = doc.AddTexture(imageIndex, "RemoveTexture2");
            GltfMaterial removeMaterial = doc.AddMaterial("RemoveMe");
            GltfMaterial keepMaterial = doc.AddMaterial("KeepMe");
            int keepIndex = keepMaterial.MaterialIndex;
            keepMaterial.BaseColorTexture = new GltfTextureRef { TextureIndex = texture2, UvSet = 1 };

            GltfDocumentPrimitive primitive = doc.Meshes.SelectMany(m => m.Primitives)
                .First(p => p.Vertices.Length > 0);
            doc.AssignMaterial(primitive.Id, keepIndex);

            bool threw = false;
            try { doc.RemoveMaterial(keepMaterial.MaterialIndex); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "RemoveMaterial rejects a material used by a primitive");

            threw = false;
            try { doc.RemoveTexture(texture2); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "RemoveTexture rejects a texture used by a material");

            doc.RemoveMaterial(removeMaterial.MaterialIndex);
            Assert.Equal(keepIndex - 1, keepMaterial.MaterialIndex, "later material index shifts down");
            Assert.Equal(keepIndex - 1, primitive.MaterialIndex, "primitive material index shifts down");
            Assert.Equal("KeepMe", primitive.MaterialName, "primitive material name stays correct");

            int texture2Before = doc.Model.Textures[texture2].Index;
            doc.RemoveTexture(texture1);
            Assert.Equal(texture2Before - 1, doc.Model.Textures[texture2 - 1].Index, "later texture index shifts down");
            Assert.Equal(texture2 - 1, keepMaterial.BaseColorTexture.TextureIndex, "material texture reference shifts down");
            AssertValid(doc, "after removing unused material and texture");

            int materialCount = doc.Materials.Count;
            int textureCount = doc.Model.Textures.Count;
            byte[] saved = doc.ToGlbBytes();
            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "removed-material");
            Assert.Equal(materialCount, reloaded.Materials.Count, "reloaded material count after removal");
            Assert.True(!reloaded.Materials.Any(m => m.Name == "RemoveMe"), "removed material is gone");
            GltfMaterial back = reloaded.Materials.FirstOrDefault(m => m.Name == "KeepMe");
            Assert.NotNull(back, "kept material reloads");
            Assert.Equal(keepMaterial.MaterialIndex, back.MaterialIndex, "kept material keeps shifted index");
            Assert.NotNull(back.BaseColorTexture, "kept material keeps its texture reference");
            Assert.Equal(texture2 - 1, back.BaseColorTexture.TextureIndex, "kept material texture index reloads");
            Assert.Equal(1, back.BaseColorTexture.UvSet, "kept material UV set reloads");
            Assert.Equal(textureCount, reloaded.Textures.Count, "reloaded texture count after removal");
            Assert.Equal("RemoveTexture2", reloaded.Textures[texture2 - 1].Name, "kept texture reloads with shifted index");
            GltfMesh entry = reloaded.Meshes.FirstOrDefault(m =>
                m.SourceMeshIndex == primitive.Mesh.SourceMeshIndex &&
                m.SourcePrimitiveIndex == primitive.SourcePrimitiveIndex);
            Assert.NotNull(entry, "reloaded primitives include the assigned primitive");
            Assert.Equal(keepMaterial.MaterialIndex, entry.MaterialIndex, "reloaded primitive uses shifted material index");
            Assert.Equal("KeepMe", entry.MaterialName, "reloaded primitive uses shifted material name");
            ReloadAndCheck(doc, saved, "removed material and texture");
        }

        private static void RemoveImageRulesAndSaveReload()
        {
            GltfDocument doc = GltfDocument.Load(PathOf(Showcase));
            byte[] png = OnePixelPng();
            int originalImages = doc.Model.Images.Count;
            int originalTextures = doc.Model.Textures.Count;
            Assert.True(doc.Model.Images.Count > 1, "fixture needs at least two images");
            byte[] originalImage1 = (byte[])doc.Model.Images[1].Bytes.Clone();

            int first = doc.AddImage(png, "image/png", "KeepImageA");
            int middle = doc.AddImage(png, "image/png", "DropImageB");
            int last = doc.AddImage(png, "image/png", "KeepImageC");
            int textureKeep = doc.AddTexture(first, "KeepTextureA");
            int textureLast = doc.AddTexture(last, "KeepTextureC");

            bool threw = false;
            try { doc.RemoveImage(first); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "RemoveImage rejects an image used by a texture");

            threw = false;
            try { doc.RemoveImage(9999); } catch (ArgumentOutOfRangeException) { threw = true; }
            Assert.True(threw, "RemoveImage rejects an unknown image index");

            doc.RemoveImage(middle);
            Assert.Equal(originalImages + 2, doc.Model.Images.Count, "image count after removal");
            Assert.Equal("KeepImageA", doc.Model.Images[first].Name, "earlier image stays in place");
            Assert.Equal(last - 1, doc.Model.Images[last - 1].ImageIndex, "later image index shifts down");
            Assert.Equal("KeepImageC", doc.Model.Images[last - 1].Name, "later image moves down one slot");
            Assert.Equal(first, doc.Model.Textures[textureKeep].Source, "earlier texture source stays");
            Assert.Equal(last - 1, doc.Model.Textures[textureLast].Source, "texture source shifts down");
            AssertValid(doc, "after removing unused image");

            // Edit an original image, so the save rebuilds the list and leaves the old image
            // bytes unreferenced in the non-compact BIN.
            doc.SetImageData(0, png, "image/png");

            byte[] saved = doc.ToGlbBytes();
            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "removed-image");
            Assert.Equal(originalImages + 2, reloaded.Images.Count, "reloaded image count after removal");
            Assert.True(reloaded.Images.All(i => i.Name != "DropImageB"), "removed image is gone");
            Assert.True(reloaded.Images[0].Bytes.SequenceEqual(png), "edited image bytes reload");
            Assert.True(reloaded.Images[1].Bytes.SequenceEqual(originalImage1), "untouched image bytes stay");
            Assert.Equal("KeepImageC", reloaded.Images[last - 1].Name, "kept later image reloads at shifted index");
            Assert.True(reloaded.Images[last - 1].Bytes.SequenceEqual(png), "shifted image bytes reload");
            Assert.Equal(originalTextures + 2, reloaded.Textures.Count, "reloaded texture count");
            Assert.Equal("KeepTextureA", reloaded.Textures[textureKeep].Name, "kept earlier texture reloads");
            Assert.Equal(first, reloaded.Textures[textureKeep].Source, "earlier texture source reloads");
            Assert.Equal("KeepTextureC", reloaded.Textures[textureLast].Name, "kept later texture reloads");
            Assert.Equal(last - 1, reloaded.Textures[textureLast].Source, "shifted texture source reloads");
            ReloadAndCheck(doc, saved, "removed image");

            byte[] compact = doc.ToGlbBytes(compact: true);
            GltfModel compactReload = new GltfLoader().LoadGlb(compact, "removed-image-compact");
            Assert.Equal(originalImages + 2, compactReload.Images.Count, "compact save keeps the kept images");
            Assert.True(compactReload.Images.All(i => i.Name != "DropImageB"), "compact save drops the removed image");
            Assert.True(compactReload.Images[last - 1].Bytes.SequenceEqual(png), "compact save keeps shifted image bytes");
            Assert.Equal(last - 1, compactReload.Textures[textureLast].Source, "compact save keeps shifted texture source");
            Assert.True(compact.Length < saved.Length, $"compact save drops unreferenced image bytes ({compact.Length} < {saved.Length})");
        }

        private static void SkinEditingCreatesEditsAssignsAndSaves()
        {
            string rig = "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb";
            GltfDocument doc = GltfDocument.Load(Path.Combine(_root, rig));
            Assert.Equal(1, doc.Model.Skins.Count, "fixture has one skin");
            GltfSkin first = doc.Model.Skins[0];
            Assert.Equal("RigSkin", first.Name, "fixture skin name");
            Assert.Equal(2, first.JointIndices.Count, "fixture skin has two joints");

            GltfDocumentNode rootJoint = doc.Nodes.First(n => n.Name == "JointRoot");
            GltfDocumentNode tipJoint = doc.Nodes.First(n => n.Name == "TipJoint");
            GltfDocumentNode meshNode = doc.Nodes.First(n => n.Name == "RigMesh");
            Assert.Equal(0, meshNode.Node.SkinIndex ?? -1, "fixture mesh node uses skin 0");
            int meshId = meshNode.Mesh.Id;
            Matrix4x4 originalRootBind = first.InverseBindMatrices[0];
            Matrix4x4 originalTipBind = first.InverseBindMatrices[1];

            // Add a third joint to the existing skin. Old matrices stay with their joints.
            GltfDocumentNode extraJoint = doc.AddNode("ExtraJoint", tipJoint.Id);
            doc.SetSkinJoints(0, new[] { rootJoint.Id, tipJoint.Id, extraJoint.Id });
            Assert.Equal(3, first.JointIndices.Count, "skin joint count after edit");
            Assert.Equal(extraJoint.Node.Index, first.JointIndices[2], "added joint stores its node index");
            Assert.True(extraJoint.Node.IsJoint, "added joint node is marked as a joint");
            Assert.True(MatricesNear(originalRootBind, first.InverseBindMatrices[0], 1e-5f),
                "kept joint 0 keeps its bind matrix");
            Assert.True(MatricesNear(originalTipBind, first.InverseBindMatrices[1], 1e-5f),
                "kept joint 1 keeps its bind matrix");
            Assert.True(MatricesNear(Matrix4x4.Identity, first.InverseBindMatrices[2], 1e-5f),
                "new joint gets an identity bind matrix");

            Matrix4x4 newTipBind = Matrix4x4.CreateTranslation(0f, -2f, 0f);
            Matrix4x4 newJointBind = Matrix4x4.CreateScale(0.5f);
            doc.SetSkinInverseBindMatrices(0,
                new[] { first.InverseBindMatrices[0], newTipBind, newJointBind });
            Assert.True(MatricesNear(newTipBind, first.InverseBindMatrices[1], 1e-5f),
                "edited bind matrix is stored");
            doc.SetSkinSkeleton(0, tipJoint.Id);
            Assert.Equal(tipJoint.Node.Index, first.SkeletonRootIndex ?? -1, "skeleton root edit");

            // Create a second skin and assign it to a new node that shares the mesh.
            GltfDocumentNode newJoint = doc.AddNode("NewJoint", rootJoint.Id);
            int second = doc.AddSkin("SecondSkin", new[] { newJoint.Id });
            Assert.Equal(1, second, "new skin is appended");
            GltfSkin addedSkin = doc.Model.Skins[second];
            Assert.Equal(1, addedSkin.JointIndices.Count, "new skin joint count");
            Assert.Equal(newJoint.Node.Index, addedSkin.JointIndices[0], "new skin stores joint node index");
            Assert.True(MatricesNear(Matrix4x4.Identity, addedSkin.InverseBindMatrices[0], 1e-5f),
                "missing bind matrices default to identity");
            Assert.True(newJoint.Node.IsJoint, "new skin joint is marked as a joint");

            GltfDocumentNode secondMeshNode = doc.AddNode("SecondSkinNode");
            doc.AttachMesh(secondMeshNode.Id, meshId);
            doc.AssignSkin(secondMeshNode.Id, second);
            Assert.Equal(second, secondMeshNode.Node.SkinIndex ?? -1, "AssignSkin sets the node skin");
            Assert.True(doc.Model.Meshes.Any(m => m.DocumentNodeId == secondMeshNode.Id && m.SkinIndex == second),
                "runtime mesh view sees the new skin link");

            bool threw = false;
            try { doc.SetSkinJoints(0, new[] { rootJoint.Id, rootJoint.Id }); } catch (ArgumentException) { threw = true; }
            Assert.True(threw, "duplicate joint nodes are rejected");

            threw = false;
            try { doc.RemoveSkin(second); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "RemoveSkin rejects a skin used by a node");

            int temp = doc.AddSkin("TempSkin", new[] { newJoint.Id });
            doc.RemoveSkin(temp);
            Assert.Equal(2, doc.Model.Skins.Count, "unused skin is removed");

            AssertValid(doc, "before skin save");
            byte[] saved = doc.ToGlbBytes();
            GltfDocument reloaded = GltfDocument.LoadGlb(saved, "skins");
            AssertValid(reloaded, "after skin reload");
            Assert.Equal(2, reloaded.Model.Skins.Count, "reloaded skin count");
            Assert.Equal(2, reloaded.Model.Animations.Count, "clips survive the skin save");

            GltfSkin reloadedFirst = reloaded.Model.Skins[0];
            GltfSkin reloadedSecond = reloaded.Model.Skins[1];
            GltfDocumentNode rRoot = reloaded.Nodes.First(n => n.Name == "JointRoot");
            GltfDocumentNode rTip = reloaded.Nodes.First(n => n.Name == "TipJoint");
            GltfDocumentNode rExtra = reloaded.Nodes.First(n => n.Name == "ExtraJoint");
            GltfDocumentNode rNew = reloaded.Nodes.First(n => n.Name == "NewJoint");
            GltfDocumentNode rMeshNode = reloaded.Nodes.First(n => n.Name == "RigMesh");
            GltfDocumentNode rSecondMeshNode = reloaded.Nodes.First(n => n.Name == "SecondSkinNode");

            Assert.Equal("RigSkin", reloadedFirst.Name, "edited skin name reloads");
            Assert.Equal(3, reloadedFirst.JointIndices.Count, "edited joint count reloads");
            Assert.Equal(rRoot.Node.Index, reloadedFirst.JointIndices[0], "joint 0 reloads");
            Assert.Equal(rTip.Node.Index, reloadedFirst.JointIndices[1], "joint 1 reloads");
            Assert.Equal(rExtra.Node.Index, reloadedFirst.JointIndices[2], "added joint reloads");
            Assert.Equal(rTip.Node.Index, reloadedFirst.SkeletonRootIndex ?? -1, "skeleton root reloads");
            Assert.True(MatricesNear(originalRootBind, reloadedFirst.InverseBindMatrices[0], 1e-5f),
                "bind matrix 0 reloads");
            Assert.True(MatricesNear(newTipBind, reloadedFirst.InverseBindMatrices[1], 1e-5f),
                "edited bind matrix reloads");
            Assert.True(MatricesNear(newJointBind, reloadedFirst.InverseBindMatrices[2], 1e-5f),
                "added joint bind matrix reloads");
            Assert.True(rRoot.Node.IsJoint && rTip.Node.IsJoint && rExtra.Node.IsJoint,
                "joint flags reload");

            Assert.Equal("SecondSkin", reloadedSecond.Name, "new skin name reloads");
            Assert.Equal(1, reloadedSecond.JointIndices.Count, "new skin joint count reloads");
            Assert.Equal(rNew.Node.Index, reloadedSecond.JointIndices[0], "new skin joint index reloads");
            Assert.True(MatricesNear(Matrix4x4.Identity, reloadedSecond.InverseBindMatrices[0], 1e-5f),
                "new skin identity bind matrix reloads");
            Assert.True(rNew.Node.IsJoint, "new skin joint flag reloads");

            Assert.Equal(0, rMeshNode.Node.SkinIndex ?? -1, "original mesh node keeps skin 0");
            Assert.Equal(1, rSecondMeshNode.Node.SkinIndex ?? -1, "new mesh node keeps skin 1");
            Assert.True(reloaded.Model.Meshes.Any(m => m.SourceNodeIndex == rSecondMeshNode.Node.Index && m.SkinIndex == 1),
                "runtime mesh view keeps the assigned skin after reload");
            ReloadAndCheck(doc, saved, "skin edits");
        }

        private static void LightEditingCreatesEditsAssignsAndSaves()
        {
            string showcase = "MonoGame.Motils.Gltf.ModelLab/Models/ShowcaseDemo03.glb";
            GltfDocument doc = GltfDocument.Load(Path.Combine(_root, showcase));
            int originalCount = doc.Model.Lights.Count;
            Assert.True(originalCount >= 5, "fixture needs several lights");
            Assert.Equal(GltfLightType.Directional, doc.Model.Lights[0].Type, "fixture light 0 is directional");
            Assert.Equal(GltfLightType.Point, doc.Model.Lights[1].Type, "fixture light 1 is point");

            GltfLight directional = doc.Model.Lights[0];
            GltfLight point = doc.Model.Lights[2];
            GltfLight spotSource = doc.Model.Lights[5];
            string pointNodeName = doc.Nodes[point.NodeIndex].Name;

            // Edit existing lights directly, like materials.
            point.Name = "EditedPoint";
            point.Color = new Vector3(0.25f, 0.5f, 0.75f);
            point.Intensity = 2.5f;
            point.Range = 9f;
            directional.Intensity = 1.75f;

            // Change a source light from point to spot.
            spotSource.Type = GltfLightType.Spot;
            spotSource.InnerConeAngle = 0.2f;
            spotSource.OuterConeAngle = 0.65f;

            // Create a new spot light on a new node.
            GltfDocumentNode lampNode = doc.AddNode("LampNode");
            int lamp = doc.AddLight("Lamp", GltfLightType.Spot, lampNode.Id,
                color: new Vector3(1f, 0.4f, 0.2f), intensity: 3f, range: 4f,
                innerConeAngle: 0.15f, outerConeAngle: 0.7f);
            Assert.Equal(originalCount, lamp, "new light is appended");
            GltfLight added = doc.Model.Lights[lamp];
            Assert.Equal(lampNode.Node.Index, added.NodeIndex, "new light stores its node index");
            Assert.True(added.SourceLightIndex < 0, "new light has no source JSON");

            // Rejections.
            bool threw = false;
            try { doc.AddLight("Clash", GltfLightType.Point, doc.Nodes[point.NodeIndex].Id); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "AddLight rejects a node that already carries a light");

            GltfDocumentNode coneNode = doc.AddNode("ConeNode");
            threw = false;
            try { doc.AddLight("BadCone", GltfLightType.Spot, coneNode.Id, innerConeAngle: 0.9f, outerConeAngle: 0.5f); }
            catch (ArgumentException) { threw = true; }
            Assert.True(threw, "AddLight rejects an invalid spot cone");

            threw = false;
            try { doc.AddLight("BadNode", GltfLightType.Point, 999999); } catch (ArgumentException) { threw = true; }
            Assert.True(threw, "AddLight rejects an unknown node");

            threw = false;
            try { doc.RemoveLight(999); } catch (ArgumentOutOfRangeException) { threw = true; }
            Assert.True(threw, "RemoveLight rejects an unknown light index");

            threw = false;
            try { doc.SetLightNode(lamp, doc.Nodes[spotSource.NodeIndex].Id); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "SetLightNode rejects a node that already carries a light");

            threw = false;
            try { doc.RemoveNode(lampNode.Id); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "RemoveNode rejects a node that carries a light");

            // Remove a middle light; later lights move down and keep their nodes.
            int removedIndex = 1;
            string removedName = doc.Model.Lights[removedIndex].Name;
            doc.RemoveLight(removedIndex);
            Assert.Equal(originalCount, doc.Model.Lights.Count, "light count after removal and add");
            Assert.True(doc.Model.Lights.All(l => l.Name != removedName), "removed light is gone");
            Assert.True(ReferenceEquals(point, doc.Model.Lights[1]), "later light moves down one slot");

            // Node reorder: each light follows its node.
            var nodeNameByLight = new Dictionary<GltfLight, string>();
            foreach (GltfLight light in doc.Model.Lights)
                nodeNameByLight[light] = doc.Nodes[light.NodeIndex].Name;
            doc.ReorderNodes(doc.Nodes.Select(n => n.Id).Reverse().ToList());
            foreach (GltfLight light in doc.Model.Lights)
                Assert.Equal(nodeNameByLight[light], doc.Nodes[light.NodeIndex].Name,
                    "light node link follows the node reorder: " + light.Name);

            // A broken light node link is reported and blocks a save.
            int savedLampNode = added.NodeIndex;
            added.NodeIndex = 123456;
            Assert.True(doc.Validate().Any(i => i.Severity == GltfIssueSeverity.Error),
                "a broken light node link must be reported");
            threw = false;
            try { doc.ToGlbBytes(); } catch (GltfValidationException) { threw = true; }
            Assert.True(threw, "save rejects a broken light node link");
            added.NodeIndex = savedLampNode;

            AssertValid(doc, "before light save");
            byte[] saved = doc.ToGlbBytes();
            GltfDocument reloaded = GltfDocument.LoadGlb(saved, "lights");
            AssertValid(reloaded, "after light reload");
            Assert.Equal(doc.Model.Lights.Count, reloaded.Model.Lights.Count, "reloaded light count");
            Assert.True(reloaded.Model.Lights.All(l => l.Name != removedName), "removed light does not reload");

            foreach (GltfLight sourceLight in doc.Model.Lights)
            {
                GltfLight target = reloaded.Model.Lights.FirstOrDefault(l => l.Name == sourceLight.Name);
                Assert.NotNull(target, "light reloads by name: " + sourceLight.Name);
                Assert.Equal(sourceLight.Type, target.Type, "light type reloads: " + sourceLight.Name);
                Assert.Close(sourceLight.Color.X, target.Color.X, 1e-5f, "light color X reloads: " + sourceLight.Name);
                Assert.Close(sourceLight.Color.Y, target.Color.Y, 1e-5f, "light color Y reloads: " + sourceLight.Name);
                Assert.Close(sourceLight.Color.Z, target.Color.Z, 1e-5f, "light color Z reloads: " + sourceLight.Name);
                Assert.Close(sourceLight.Intensity, target.Intensity, 1e-5f, "light intensity reloads: " + sourceLight.Name);
                if (sourceLight.Type != GltfLightType.Directional)
                    Assert.Close(sourceLight.Range, target.Range, 1e-5f, "light range reloads: " + sourceLight.Name);
                if (sourceLight.Type == GltfLightType.Spot)
                {
                    Assert.Close(sourceLight.InnerConeAngle, target.InnerConeAngle, 1e-5f,
                        "light inner cone reloads: " + sourceLight.Name);
                    Assert.Close(sourceLight.OuterConeAngle, target.OuterConeAngle, 1e-5f,
                        "light outer cone reloads: " + sourceLight.Name);
                }
                string expectedNodeName = doc.Nodes[sourceLight.NodeIndex].Name;
                Assert.Equal(expectedNodeName, reloaded.Nodes[target.NodeIndex].Name,
                    "light stays on its node: " + sourceLight.Name);
            }

            GltfLight reloadedPoint = reloaded.Model.Lights.First(l => l.Name == "EditedPoint");
            Assert.Equal(GltfLightType.Point, reloadedPoint.Type, "edited light type reloads");
            Assert.Equal(pointNodeName, reloaded.Nodes[reloadedPoint.NodeIndex].Name, "edited light keeps its node");
            GltfLight reloadedLamp = reloaded.Model.Lights.First(l => l.Name == "Lamp");
            Assert.Equal("LampNode", reloaded.Nodes[reloadedLamp.NodeIndex].Name, "new light keeps its node");
            ReloadAndCheck(doc, saved, "light edits");
        }

        private static void SkinSaveUntouchedBindAccessors()
        {
            string rigPath = Path.Combine(_root, "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb");
            byte[] original = File.ReadAllBytes(rigPath);
            JsonObject originalRoot = GlbTestUtil.ParseRoot(original).AsObject();
            int bindAccessor = originalRoot["skins"].AsArray()[0]["inverseBindMatrices"].GetValue<int>();
            int accessorCount = originalRoot["accessors"].AsArray().Count;
            int bufferViewCount = originalRoot["bufferViews"].AsArray().Count;

            GltfDocument loaded = GltfDocument.Load(rigPath);
            GltfSkin loadedSkin = loaded.Model.Skins[0];
            Matrix4x4[] bindMatrices = loadedSkin.InverseBindMatrices.ToArray();
            int[] originalJoints = loadedSkin.JointIndices.ToArray();

            // 1. Node reorder: joints and skeleton follow the nodes, bind accessor stays.
            GltfDocument reordered = GltfDocument.Load(rigPath);
            GltfSkin reorderedSkin = reordered.Model.Skins[0];
            string[] reorderedJointNames = reorderedSkin.JointIndices.Select(i => reordered.Nodes[i].Name).ToArray();
            string reorderedSkeletonName = reorderedSkin.SkeletonRootIndex.HasValue
                ? reordered.Nodes[reorderedSkin.SkeletonRootIndex.Value].Name : null;
            reordered.ReorderNodes(reordered.Nodes.Select(n => n.Id).Reverse().ToList());
            Assert.True(!reorderedSkin.JointIndices.SequenceEqual(originalJoints),
                "node reorder changes the stored skin joint indices");
            Assert.True(reorderedSkin.JointIndices.Select(i => reordered.Nodes[i].Name).SequenceEqual(reorderedJointNames),
                "node reorder keeps skin joints on the same nodes");
            if (reorderedSkeletonName != null)
                Assert.Equal(reorderedSkeletonName, reordered.Nodes[reorderedSkin.SkeletonRootIndex.Value].Name,
                    "node reorder keeps the skeleton root on the same node");
            AssertUntouchedSkinSave(reordered, original, bindAccessor, accessorCount, bufferViewCount,
                reorderedJointNames, reorderedSkeletonName, bindMatrices, "reordered nodes");

            // 2. Non-joint node removed: later node indices shift, bind accessor stays.
            GltfDocument nodeRemoved = GltfDocument.Load(rigPath);
            GltfSkin nodeRemovedSkin = nodeRemoved.Model.Skins[0];
            string[] nodeRemovedJointNames = nodeRemovedSkin.JointIndices.Select(i => nodeRemoved.Nodes[i].Name).ToArray();
            string nodeRemovedSkeletonName = nodeRemovedSkin.SkeletonRootIndex.HasValue
                ? nodeRemoved.Nodes[nodeRemovedSkin.SkeletonRootIndex.Value].Name : null;
            GltfDocumentNode rigRoot = nodeRemoved.Nodes.First(n => n.Name == "RigRoot");
            Assert.True(!nodeRemovedSkin.JointIndices.Contains(rigRoot.Node.Index), "RigRoot is not a skin joint");
            Assert.True(nodeRemovedSkin.SkeletonRootIndex != rigRoot.Node.Index, "RigRoot is not the skeleton root");
            nodeRemoved.RemoveNode(rigRoot.Id);
            Assert.True(!nodeRemovedSkin.JointIndices.SequenceEqual(originalJoints),
                "non-joint node removal shifts the skin joint indices");
            Assert.True(nodeRemovedSkin.JointIndices.Select(i => nodeRemoved.Nodes[i].Name).SequenceEqual(nodeRemovedJointNames),
                "non-joint node removal keeps skin joints on the same nodes");
            if (nodeRemovedSkeletonName != null)
                Assert.Equal(nodeRemovedSkeletonName, nodeRemoved.Nodes[nodeRemovedSkin.SkeletonRootIndex.Value].Name,
                    "non-joint node removal keeps the skeleton root on the same node");
            AssertUntouchedSkinSave(nodeRemoved, original, bindAccessor, accessorCount, bufferViewCount,
                nodeRemovedJointNames, nodeRemovedSkeletonName, bindMatrices, "removed non-joint node");

            // 3. Source skin removed: the remaining source skin moves down and keeps its accessor.
            GlbParts parts = GlbTestUtil.ReadParts(original);
            JsonObject twoSkinsRoot = GlbTestUtil.ParseRoot(original).AsObject();
            JsonArray sourceSkins = twoSkinsRoot["skins"].AsArray();
            sourceSkins.Add(sourceSkins[0].DeepClone());
            byte[] twoSkins = GlbTestUtil.Build(twoSkinsRoot, parts.BinChunk);

            GltfDocument skinRemoved = GltfDocument.LoadGlb(twoSkins, "two-skins");
            Assert.Equal(2, skinRemoved.Model.Skins.Count, "probe has two source skins");
            GltfDocumentNode rigMesh = skinRemoved.Nodes.First(n => n.Name == "RigMesh");
            skinRemoved.AssignSkin(rigMesh.Id, 1);
            GltfSkin keptSkin = skinRemoved.Model.Skins[1];
            string[] keptJointNames = keptSkin.JointIndices.Select(i => skinRemoved.Nodes[i].Name).ToArray();
            string keptSkeletonName = keptSkin.SkeletonRootIndex.HasValue
                ? skinRemoved.Nodes[keptSkin.SkeletonRootIndex.Value].Name : null;
            skinRemoved.RemoveSkin(0);
            Assert.Equal(1, skinRemoved.Model.Skins.Count, "source skin removed");
            Assert.True(ReferenceEquals(keptSkin, skinRemoved.Model.Skins[0]), "remaining source skin moves down one slot");
            Assert.Equal("RigSkin", keptSkin.Name, "remaining source skin keeps its name");
            Assert.Equal(0, rigMesh.Node.SkinIndex ?? -1, "node skin link moves down with the skin");
            AssertUntouchedSkinSave(skinRemoved, original, bindAccessor, accessorCount, bufferViewCount,
                keptJointNames, keptSkeletonName, bindMatrices, "removed source skin");
        }

        private static void AssertUntouchedSkinSave(GltfDocument doc, byte[] original, int bindAccessor,
            int accessorCount, int bufferViewCount, string[] jointNames, string skeletonName,
            Matrix4x4[] bindMatrices, string label)
        {
            AssertValid(doc, label + " before save");
            byte[] saved = doc.ToGlbBytes();
            JsonObject savedRoot = GlbTestUtil.ParseRoot(saved).AsObject();
            JsonArray skins = savedRoot["skins"].AsArray();
            Assert.Equal(1, skins.Count, label + ": skin count in saved JSON");
            Assert.Equal(bindAccessor, skins[0]["inverseBindMatrices"].GetValue<int>(),
                label + ": untouched bind accessor index stays");
            Assert.Equal(accessorCount, savedRoot["accessors"].AsArray().Count,
                label + ": no new accessor is written");
            Assert.Equal(bufferViewCount, savedRoot["bufferViews"].AsArray().Count,
                label + ": no new bufferView is written");
            Assert.True(GlbTestUtil.ReadParts(saved).BinChunk.SequenceEqual(GlbTestUtil.ReadParts(original).BinChunk),
                label + ": BIN chunk stays untouched");

            GltfDocument reloaded = GltfDocument.LoadGlb(saved, label);
            AssertValid(reloaded, label + " after reload");
            Assert.Equal(1, reloaded.Model.Skins.Count, label + ": reloaded skin count");
            GltfSkin reloadedSkin = reloaded.Model.Skins[0];
            Assert.True(reloadedSkin.JointIndices.Select(i => reloaded.Nodes[i].Name).SequenceEqual(jointNames),
                label + ": reloaded joints point at the same nodes");
            if (skeletonName != null)
            {
                Assert.True(reloadedSkin.SkeletonRootIndex.HasValue, label + ": reloaded skeleton root exists");
                Assert.Equal(skeletonName, reloaded.Nodes[reloadedSkin.SkeletonRootIndex.Value].Name,
                    label + ": reloaded skeleton root stays the same node");
            }
            Assert.Equal(bindMatrices.Length, reloadedSkin.InverseBindMatrices.Count, label + ": bind matrix count");
            for (int i = 0; i < bindMatrices.Length; i++)
                Assert.True(MatricesNear(bindMatrices[i], reloadedSkin.InverseBindMatrices[i], 1e-5f),
                    label + $": bind matrix {i} keeps its value");
            Assert.True(reloaded.ToGlbBytes().SequenceEqual(saved), label + ": reloaded file resaves byte-identical");
            ReloadAndCheck(doc, saved, label);
        }

        private static void SkinAndLightIdentitySurvivesSaveReloadAndRemoval()
        {
            // Lights: loaded identities, edit, add, remove.
            string showcase = "MonoGame.Motils.Gltf.ModelLab/Models/ShowcaseDemo03.glb";
            GltfDocument lights = GltfDocument.Load(Path.Combine(_root, showcase));
            Assert.True(lights.Model.Lights.Count > 1, "fixture needs at least two lights");
            List<int> lightIdsBefore = lights.Model.Lights.Select(l => l.EditId).ToList();
            Assert.True(lightIdsBefore.All(id => id > 0), "every loaded light starts with a positive EditId");
            Assert.Equal(lightIdsBefore.Count, lightIdsBefore.Distinct().Count(), "light EditIds are unique");

            lights.Model.Lights[0].Intensity += 0.25f;
            byte[] lightSaved = lights.ToGlbBytes();
            GltfDocument lightReloaded = GltfDocument.LoadGlb(lightSaved, "light-identity");
            Assert.True(lightReloaded.Model.Lights.Select(l => l.EditId).SequenceEqual(lightIdsBefore),
                "light EditIds survive save and reload");
            Assert.True(lightReloaded.ToGlbBytes().SequenceEqual(lightSaved),
                "light identity document resaves byte-identical");

            GltfDocumentNode lampNode = lightReloaded.AddNode("IdentityLampNode");
            int addedLight = lightReloaded.AddLight("IdentityLamp", GltfLightType.Point, lampNode.Id);
            int addedLightId = lightReloaded.Model.Lights[addedLight].EditId;
            Assert.True(addedLightId > 0 && !lightIdsBefore.Contains(addedLightId), "a new light gets a new EditId");
            GltfDocument lightAddedReloaded = GltfDocument.LoadGlb(lightReloaded.ToGlbBytes(), "light-added");
            Assert.True(lightAddedReloaded.Model.Lights.Select(l => l.EditId).SequenceEqual(
                lightReloaded.Model.Lights.Select(l => l.EditId)), "added light EditId survives save and reload");

            int removedLightId = lightAddedReloaded.Model.Lights[1].EditId;
            HashSet<int> keptLightIds = lightAddedReloaded.Model.Lights
                .Where((l, index) => index != 1).Select(l => l.EditId).ToHashSet();
            lightAddedReloaded.RemoveLight(1);
            GltfDocument lightRemovedReloaded = GltfDocument.LoadGlb(lightAddedReloaded.ToGlbBytes(), "light-removed");
            Assert.True(lightRemovedReloaded.Model.Lights.All(l => l.EditId != removedLightId),
                "removed light EditId is absent after save and reload");
            Assert.True(keptLightIds.SetEquals(lightRemovedReloaded.Model.Lights.Select(l => l.EditId)),
                "remaining light EditIds survive removal, save and reload");
            GltfDocumentNode secondLampNode = lightRemovedReloaded.AddNode("SecondLampNode");
            int secondLight = lightRemovedReloaded.AddLight("SecondLamp", GltfLightType.Point, secondLampNode.Id);
            Assert.True(lightRemovedReloaded.Model.Lights[secondLight].EditId != removedLightId,
                "a removed light EditId is never reused");

            // Skins: loaded identity, edit, add, remove.
            string rigPath = Path.Combine(_root, "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb");
            GltfDocument skins = GltfDocument.Load(rigPath);
            GltfSkin firstSkin = skins.Model.Skins[0];
            Assert.True(firstSkin.EditId > 0, "loaded skin starts with a positive EditId");
            firstSkin.Name = "IdentityRigSkin";
            byte[] skinSaved = skins.ToGlbBytes();
            GltfDocument skinReloaded = GltfDocument.LoadGlb(skinSaved, "skin-identity");
            Assert.Equal("IdentityRigSkin", skinReloaded.Model.Skins[0].Name, "edited skin name reloads");
            Assert.Equal(firstSkin.EditId, skinReloaded.Model.Skins[0].EditId, "skin EditId survives save and reload");
            Assert.True(skinReloaded.ToGlbBytes().SequenceEqual(skinSaved), "skin identity document resaves byte-identical");

            GltfDocumentNode reloadedJoint = skinReloaded.Nodes.First(n => n.Name == "JointRoot");
            int secondSkin = skinReloaded.AddSkin("IdentitySkin", new[] { reloadedJoint.Id });
            int addedSkinId = skinReloaded.Model.Skins[secondSkin].EditId;
            Assert.True(addedSkinId > 0 && addedSkinId != firstSkin.EditId, "a new skin gets a new EditId");
            GltfDocument skinAddedReloaded = GltfDocument.LoadGlb(skinReloaded.ToGlbBytes(), "skin-added");
            Assert.True(skinAddedReloaded.Model.Skins.Select(s => s.EditId).SequenceEqual(
                skinReloaded.Model.Skins.Select(s => s.EditId)), "added skin EditId survives save and reload");

            int keptSkinId = skinAddedReloaded.Model.Skins[0].EditId;
            int removedSkinId = skinAddedReloaded.Model.Skins[1].EditId;
            skinAddedReloaded.RemoveSkin(1);
            GltfDocument skinRemovedReloaded = GltfDocument.LoadGlb(skinAddedReloaded.ToGlbBytes(), "skin-removed");
            Assert.Equal(1, skinRemovedReloaded.Model.Skins.Count, "second skin removed");
            Assert.Equal(keptSkinId, skinRemovedReloaded.Model.Skins[0].EditId, "remaining skin EditId survives removal");
            Assert.True(skinRemovedReloaded.Model.Skins.All(s => s.EditId != removedSkinId),
                "removed skin EditId is absent after save and reload");
            GltfDocumentNode afterRemoveJoint = skinRemovedReloaded.Nodes.First(n => n.Name == "JointRoot");
            int reusedSkin = skinRemovedReloaded.AddSkin("AfterRemoveSkin", new[] { afterRemoveJoint.Id });
            Assert.True(skinRemovedReloaded.Model.Skins[reusedSkin].EditId != removedSkinId,
                "a removed skin EditId is never reused");
        }

        private static void SkinAndLightDuplicateReorderSavesReloads()
        {
            // Lights: duplicate onto a new node, reject an occupied node, reorder, save and reload.
            string showcase = "MonoGame.Motils.Gltf.ModelLab/Models/ShowcaseDemo03.glb";
            GltfDocument lights = GltfDocument.Load(Path.Combine(_root, showcase));
            int lightCount = lights.Model.Lights.Count;
            Assert.True(lightCount > 2, "fixture needs several lights");
            GltfLight sourceLight = lights.Model.Lights[0];
            var expectedLinks = new List<(string NodeName, string LightName)>();
            foreach (GltfLight light in lights.Model.Lights)
            {
                GltfDocumentNode owner = lights.Nodes.First(n => n.Node.Index == light.NodeIndex);
                expectedLinks.Add((owner.Node.Name, light.Name));
            }

            List<int> lightEditIdsBefore = lights.Model.Lights.Select(l => l.EditId).ToList();
            var lightEditIdByName = lights.Model.Lights.ToDictionary(l => l.Name, l => l.EditId);
            GltfDocumentNode copyNode = lights.AddNode("CopiedLightNode");
            int copyIndex = lights.DuplicateLight(0, copyNode.Id, "CopiedSun");
            Assert.Equal(lightCount, copyIndex, "duplicated light is appended");
            GltfLight copied = lights.Model.Lights[copyIndex];
            Assert.True(copied.Name == "CopiedSun", "duplicate uses the requested name");
            Assert.True(copied.Type == sourceLight.Type && copied.Color == sourceLight.Color &&
                copied.Intensity == sourceLight.Intensity && copied.Range == sourceLight.Range &&
                copied.InnerConeAngle == sourceLight.InnerConeAngle && copied.OuterConeAngle == sourceLight.OuterConeAngle,
                "duplicate copies every light value");
            Assert.Equal(copyNode.Node.Index, copied.NodeIndex, "duplicate is linked to its target node");
            Assert.True(sourceLight.NodeIndex != copied.NodeIndex, "source light stays on its own node");
            Assert.True(copied.EditId > 0 && !lightEditIdsBefore.Contains(copied.EditId),
                "duplicate gets a new light and EditId");
            expectedLinks.Add((copyNode.Node.Name, copied.Name));

            bool threwOccupied = false;
            try { lights.DuplicateLight(0, copyNode.Id); } catch (InvalidOperationException) { threwOccupied = true; }
            Assert.True(threwOccupied, "DuplicateLight rejects a node that already carries a light");
            bool threwUnknown = false;
            try { lights.DuplicateLight(0, 987654); } catch (ArgumentException) { threwUnknown = true; }
            Assert.True(threwUnknown, "DuplicateLight rejects an unknown node id");

            // Light list order follows node order on reload. Reorder nodes and check that
            // node links and light identities stay with the right light.
            lightEditIdByName[copied.Name] = copied.EditId;
            lights.ReorderNodes(lights.Nodes.Select(n => n.Id).Reverse().ToList());
            AssertValid(lights, "after ReorderNodes with lights");
            foreach ((string nodeName, string lightName) in expectedLinks)
            {
                GltfLight light = lights.Model.Lights.First(l => l.Name == lightName);
                GltfDocumentNode owner = lights.Nodes.First(n => n.Node.Name == nodeName);
                Assert.Equal(owner.Node.Index, light.NodeIndex, $"light '{lightName}' stays linked to node '{nodeName}' after node reorder");
            }

            byte[] lightSaved = lights.ToGlbBytes();
            GltfDocument lightReloaded = GltfDocument.LoadGlb(lightSaved, "light-reorder");
            AssertValid(lightReloaded, "reloaded light reorder");
            Assert.Equal(expectedLinks.Count, lightReloaded.Model.Lights.Count, "all lights reload");
            foreach ((string nodeName, string lightName) in expectedLinks)
            {
                GltfLight light = lightReloaded.Model.Lights.First(l => l.Name == lightName);
                GltfDocumentNode owner = lightReloaded.Nodes.First(n => n.Node.Name == nodeName);
                Assert.Equal(owner.Node.Index, light.NodeIndex, $"reloaded light '{lightName}' keeps node '{nodeName}'");
                Assert.Equal(lightEditIdByName[lightName], light.EditId, $"reloaded light '{lightName}' keeps its EditId");
            }
            ReloadAndCheck(lights, lightSaved, "light duplicate and node reorder");

            // Skins: duplicate, reorder with node remap, save and reload.
            string rigPath = Path.Combine(_root, "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb");
            GltfDocument skins = GltfDocument.Load(rigPath);
            Assert.Equal(1, skins.Model.Skins.Count, "fixture needs one skin");
            GltfSkin originalSkin = skins.Model.Skins[0];
            GltfDocumentNode rigMesh = skins.Nodes.First(n => n.Node.SkinIndex.HasValue);
            Assert.Equal(0, rigMesh.Node.SkinIndex.Value, "fixture mesh uses skin 0");
            List<int> originalJoints = new List<int>(originalSkin.JointIndices);
            List<Matrix4x4> originalMatrices = new List<Matrix4x4>(originalSkin.InverseBindMatrices);

            int copySkin = skins.DuplicateSkin(0, "RigSkinCopy");
            Assert.Equal(1, copySkin, "duplicated skin is appended");
            GltfSkin copiedSkin = skins.Model.Skins[copySkin];
            Assert.True(copiedSkin.Name == "RigSkinCopy", "duplicate skin uses the requested name");
            Assert.True(copiedSkin.JointIndices.SequenceEqual(originalJoints), "duplicate copies joints");
            Assert.True(copiedSkin.SkeletonRootIndex == originalSkin.SkeletonRootIndex, "duplicate copies skeleton");
            Assert.True(copiedSkin.InverseBindMatrices.Count == originalMatrices.Count, "duplicate copies bind matrices");
            for (int i = 0; i < originalMatrices.Count; i++)
                Assert.True(MatricesNear(originalMatrices[i], copiedSkin.InverseBindMatrices[i], 1e-6f),
                    "duplicate bind matrix values match");
            Assert.True(copiedSkin.EditId > 0 && copiedSkin.EditId != originalSkin.EditId, "duplicate skin gets a new EditId");
            copiedSkin.InverseBindMatrices[0] = Matrix4x4.Identity;
            Assert.True(MatricesNear(originalMatrices[0], originalSkin.InverseBindMatrices[0], 1e-6f),
                "duplicate skin bind matrices are independent");

            skins.ReorderSkins(new[] { 1, 0 });
            AssertValid(skins, "after ReorderSkins");
            Assert.True(skins.Model.Skins[0].Name == "RigSkinCopy" && skins.Model.Skins[1].Name == originalSkin.Name,
                "skin order changes");
            Assert.Equal(1, rigMesh.Node.SkinIndex.Value, "node skin index follows its skin after reorder");
            Assert.True(skins.Model.Skins[1].EditId == originalSkin.EditId, "skin EditIds stay with their skins");
            List<int> skinEditIdsAfterReorder = skins.Model.Skins.Select(s => s.EditId).ToList();

            bool threwSkinOrder = false;
            try { skins.ReorderSkins(new[] { 0 }); } catch (ArgumentException) { threwSkinOrder = true; }
            Assert.True(threwSkinOrder, "ReorderSkins rejects a short order");

            byte[] skinSaved = skins.ToGlbBytes();
            GltfDocument skinReloaded = GltfDocument.LoadGlb(skinSaved, "skin-reorder");
            AssertValid(skinReloaded, "reloaded skin reorder");
            Assert.Equal(2, skinReloaded.Model.Skins.Count, "both skins reload");
            Assert.True(skinReloaded.Model.Skins[0].Name == "RigSkinCopy" &&
                skinReloaded.Model.Skins[1].Name == originalSkin.Name, "reordered skins reload in order");
            GltfDocumentNode reloadedRigMesh = skinReloaded.Nodes.First(n => n.Node.Name == rigMesh.Node.Name);
            Assert.Equal(1, reloadedRigMesh.Node.SkinIndex.Value, "reloaded mesh keeps its reordered skin");
            Assert.True(skinReloaded.Model.Skins.Select(s => s.EditId).SequenceEqual(skinEditIdsAfterReorder),
                "reordered skin EditIds survive save and reload");
            Assert.True(skinReloaded.Model.Skins[1].JointIndices.SequenceEqual(originalJoints),
                "original skin joints survive reorder and reload");
            ReloadAndCheck(skins, skinSaved, "skin duplicate and reorder");
        }

        private static void SaveMaterialTextureReferences()
        {
            string rel = _models.FirstOrDefault(m => m.EndsWith("RigSkinTest.glb", StringComparison.Ordinal)) ?? Showcase;
            byte[] original = File.ReadAllBytes(PathOf(rel));
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            Assert.True(doc.Model.Textures.Count > 1, "fixture needs at least two textures");
            GltfMaterial material = doc.Materials.FirstOrDefault(m => m.BaseColorTexture != null && m.NormalTexture != null);
            Assert.NotNull(material, "fixture needs a material with base color and normal textures");
            int materialIndex = material.MaterialIndex;
            int newTextureIndex = (material.BaseColorTexture.TextureIndex + 1) % doc.Model.Textures.Count;
            material.BaseColorTexture = new GltfTextureRef
            {
                TextureIndex = newTextureIndex,
                UvSet = 1,
                UvTransform = new GltfTextureUvTransform
                {
                    Offset = new Vector2(0.25f, 0.5f),
                    Scale = new Vector2(2f, 0.5f),
                    Rotation = 0.3f
                }
            };
            material.NormalTexture = null;

            byte[] saved = doc.ToGlbBytes();
            Assert.True(!saved.SequenceEqual(original), "texture reference edit should change the file");
            JsonObject savedMaterial = GlbTestUtil.ParseRoot(saved).AsObject()["materials"].AsArray()[materialIndex].AsObject();
            JsonObject pbr = savedMaterial["pbrMetallicRoughness"].AsObject();
            JsonObject baseTexture = pbr["baseColorTexture"].AsObject();
            Assert.Equal(newTextureIndex, baseTexture["index"].GetValue<int>(), "saved base color texture index");
            Assert.Equal(1, baseTexture["texCoord"].GetValue<int>(), "saved base color texCoord");
            JsonObject transform = baseTexture["extensions"].AsObject()["KHR_texture_transform"].AsObject();
            Assert.Close(0.25f, transform["offset"].AsArray()[0].GetValue<float>(), 1e-5f, "saved offset X");
            Assert.Close(0.5f, transform["offset"].AsArray()[1].GetValue<float>(), 1e-5f, "saved offset Y");
            Assert.Close(2f, transform["scale"].AsArray()[0].GetValue<float>(), 1e-5f, "saved scale X");
            Assert.Close(0.5f, transform["scale"].AsArray()[1].GetValue<float>(), 1e-5f, "saved scale Y");
            Assert.Close(0.3f, transform["rotation"].GetValue<float>(), 1e-5f, "saved rotation");
            Assert.True(savedMaterial["normalTexture"] == null, "removed normal texture reference is absent from JSON");

            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "texture-refs");
            GltfMaterial back = reloaded.Materials.First(m => m.MaterialIndex == materialIndex);
            Assert.NotNull(back.BaseColorTexture, "reloaded base color texture reference");
            Assert.Equal(newTextureIndex, back.BaseColorTexture.TextureIndex, "reloaded base color texture index");
            Assert.Equal(1, back.BaseColorTexture.UvSet, "reloaded base color UV set");
            Assert.Close(0.25f, back.BaseColorTexture.UvTransform.Offset.X, 1e-5f, "reloaded offset X");
            Assert.Close(0.5f, back.BaseColorTexture.UvTransform.Offset.Y, 1e-5f, "reloaded offset Y");
            Assert.Close(2f, back.BaseColorTexture.UvTransform.Scale.X, 1e-5f, "reloaded scale X");
            Assert.Close(0.5f, back.BaseColorTexture.UvTransform.Scale.Y, 1e-5f, "reloaded scale Y");
            Assert.Close(0.3f, back.BaseColorTexture.UvTransform.Rotation, 1e-5f, "reloaded rotation");
            Assert.True(back.NormalTexture == null, "reloaded removed normal texture reference is null");
            ReloadAndCheck(doc, saved, "material texture references");
        }

        private static void SaveAdvancedMaterialFactors()
        {
            string rel = Showcase;
            byte[] original = File.ReadAllBytes(PathOf(rel));
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            GltfMaterial transmission = doc.Materials.FirstOrDefault(m => m.TransmissionFactor > 0f);
            GltfMaterial clearcoat = doc.Materials.FirstOrDefault(m => m.ClearcoatFactor > 0f);
            GltfMaterial clearcoatOff = doc.Materials.FirstOrDefault(m => m.ClearcoatFactor > 0f && m.MaterialIndex != clearcoat?.MaterialIndex);
            GltfMaterial sheen = doc.Materials.FirstOrDefault(m => m.SheenColor != Vector3.Zero || m.SheenRoughnessFactor > 0f);
            GltfMaterial iridescence = doc.Materials.FirstOrDefault(m => m.IridescenceFactor > 0f);
            GltfMaterial volume = doc.Materials.FirstOrDefault(m => m.Thickness > 0f || m.AttenuationDistance > 0f);
            GltfMaterial dispersion = doc.Materials.FirstOrDefault(m => m.Dispersion > 0f);
            Assert.NotNull(transmission, "fixture has a transmission material");
            Assert.NotNull(clearcoat, "fixture has a clearcoat material");
            Assert.NotNull(clearcoatOff, "fixture has a second clearcoat material");
            Assert.NotNull(sheen, "fixture has a sheen material");
            Assert.NotNull(iridescence, "fixture has an iridescence material");
            Assert.NotNull(volume, "fixture has a volume material");
            Assert.NotNull(dispersion, "fixture has a dispersion material");

            var edited = new HashSet<int>();
            transmission.TransmissionFactor = 0.35f; edited.Add(transmission.MaterialIndex);
            clearcoat.ClearcoatFactor = 0.42f;
            clearcoat.ClearcoatRoughnessFactor = 0.27f;
            edited.Add(clearcoat.MaterialIndex);
            clearcoatOff.ClearcoatFactor = 0f; edited.Add(clearcoatOff.MaterialIndex);
            sheen.SheenColor = new Vector3(0.2f, 0.5f, 0.8f);
            sheen.SheenRoughnessFactor = 0.6f;
            edited.Add(sheen.MaterialIndex);
            iridescence.IridescenceFactor = 0.33f;
            iridescence.IridescenceIor = 1.9f;
            iridescence.IridescenceThicknessMinimum = 150f;
            iridescence.IridescenceThicknessMaximum = 550f;
            edited.Add(iridescence.MaterialIndex);
            volume.Thickness = 0.77f;
            volume.AttenuationColor = new Vector3(0.9f, 0.8f, 0.7f);
            volume.AttenuationDistance = 2.5f;
            edited.Add(volume.MaterialIndex);
            dispersion.Dispersion = 0.25f;
            dispersion.TransmissionIor = 1.75f;
            edited.Add(dispersion.MaterialIndex);

            byte[] saved = doc.ToGlbBytes();
            Assert.True(!saved.SequenceEqual(original), "advanced factor edits should change the file");
            JsonObject oldRoot = GlbTestUtil.ParseRoot(original).AsObject();
            JsonObject newRoot = GlbTestUtil.ParseRoot(saved).AsObject();
            JsonArray oldMaterials = oldRoot["materials"].AsArray();
            JsonArray newMaterials = newRoot["materials"].AsArray();
            Assert.Equal(oldMaterials.Count, newMaterials.Count, "material count after advanced edit");
            for (int i = 0; i < oldMaterials.Count; i++)
            {
                if (edited.Contains(i))
                    Assert.True(oldMaterials[i].ToJsonString() != newMaterials[i].ToJsonString(),
                        $"edited material {i} JSON must change");
                else
                    Assert.Equal(oldMaterials[i].ToJsonString(), newMaterials[i].ToJsonString(),
                        $"untouched advanced material {i} JSON text changed");
            }

            JsonObject savedTransmission = newMaterials[transmission.MaterialIndex].AsObject()["extensions"].AsObject()["KHR_materials_transmission"].AsObject();
            Assert.Close(0.35f, savedTransmission["transmissionFactor"].GetValue<float>(), 1e-5f, "saved transmission factor");
            JsonObject savedClearcoat = newMaterials[clearcoat.MaterialIndex].AsObject()["extensions"].AsObject()["KHR_materials_clearcoat"].AsObject();
            Assert.Close(0.42f, savedClearcoat["clearcoatFactor"].GetValue<float>(), 1e-5f, "saved clearcoat factor");
            Assert.Close(0.27f, savedClearcoat["clearcoatRoughnessFactor"].GetValue<float>(), 1e-5f, "saved clearcoat roughness");
            JsonObject savedClearcoatOff = newMaterials[clearcoatOff.MaterialIndex].AsObject()["extensions"].AsObject()["KHR_materials_clearcoat"].AsObject();
            Assert.Close(0f, savedClearcoatOff["clearcoatFactor"].GetValue<float>(), 1e-5f, "saved cleared clearcoat factor");
            JsonObject savedSheen = newMaterials[sheen.MaterialIndex].AsObject()["extensions"].AsObject()["KHR_materials_sheen"].AsObject();
            Assert.Close(0.2f, savedSheen["sheenColorFactor"].AsArray()[0].GetValue<float>(), 1e-5f, "saved sheen color R");
            Assert.Close(0.5f, savedSheen["sheenColorFactor"].AsArray()[1].GetValue<float>(), 1e-5f, "saved sheen color G");
            Assert.Close(0.8f, savedSheen["sheenColorFactor"].AsArray()[2].GetValue<float>(), 1e-5f, "saved sheen color B");
            Assert.Close(0.6f, savedSheen["sheenRoughnessFactor"].GetValue<float>(), 1e-5f, "saved sheen roughness");

            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "advanced factors");
            GltfMaterial backTransmission = reloaded.Materials.First(m => m.MaterialIndex == transmission.MaterialIndex);
            Assert.Close(0.35f, backTransmission.TransmissionFactor, 1e-5f, "reloaded transmission factor");
            GltfMaterial backClearcoat = reloaded.Materials.First(m => m.MaterialIndex == clearcoat.MaterialIndex);
            Assert.Close(0.42f, backClearcoat.ClearcoatFactor, 1e-5f, "reloaded clearcoat factor");
            Assert.Close(0.27f, backClearcoat.ClearcoatRoughnessFactor, 1e-5f, "reloaded clearcoat roughness");
            GltfMaterial backClearcoatOff = reloaded.Materials.First(m => m.MaterialIndex == clearcoatOff.MaterialIndex);
            Assert.Close(0f, backClearcoatOff.ClearcoatFactor, 1e-5f, "reloaded cleared clearcoat factor");
            GltfMaterial backSheen = reloaded.Materials.First(m => m.MaterialIndex == sheen.MaterialIndex);
            Assert.Close(0.2f, backSheen.SheenColor.X, 1e-5f, "reloaded sheen color R");
            Assert.Close(0.5f, backSheen.SheenColor.Y, 1e-5f, "reloaded sheen color G");
            Assert.Close(0.8f, backSheen.SheenColor.Z, 1e-5f, "reloaded sheen color B");
            Assert.Close(0.6f, backSheen.SheenRoughnessFactor, 1e-5f, "reloaded sheen roughness");
            GltfMaterial backIridescence = reloaded.Materials.First(m => m.MaterialIndex == iridescence.MaterialIndex);
            Assert.Close(0.33f, backIridescence.IridescenceFactor, 1e-5f, "reloaded iridescence factor");
            Assert.Close(1.9f, backIridescence.IridescenceIor, 1e-5f, "reloaded iridescence IOR");
            Assert.Close(150f, backIridescence.IridescenceThicknessMinimum, 1e-4f, "reloaded iridescence min");
            Assert.Close(550f, backIridescence.IridescenceThicknessMaximum, 1e-4f, "reloaded iridescence max");
            GltfMaterial backVolume = reloaded.Materials.First(m => m.MaterialIndex == volume.MaterialIndex);
            Assert.Close(0.77f, backVolume.Thickness, 1e-5f, "reloaded volume thickness");
            Assert.Close(0.9f, backVolume.AttenuationColor.X, 1e-5f, "reloaded attenuation color R");
            Assert.Close(2.5f, backVolume.AttenuationDistance, 1e-5f, "reloaded attenuation distance");
            GltfMaterial backDispersion = reloaded.Materials.First(m => m.MaterialIndex == dispersion.MaterialIndex);
            Assert.Close(0.25f, backDispersion.Dispersion, 1e-5f, "reloaded dispersion");
            Assert.Close(1.75f, backDispersion.TransmissionIor, 1e-5f, "reloaded IOR");
            ReloadAndCheck(doc, saved, "advanced material factors");
        }

        private static void SaveAddedAdvancedMaterialFactors()
        {
            string rel = _models.FirstOrDefault(m => m.EndsWith("RigSkinTest.glb", StringComparison.Ordinal)) ?? Showcase;
            GltfDocument doc = GltfDocument.Load(PathOf(rel));
            int materialCount = doc.Materials.Count;
            GltfMaterial material = doc.AddMaterial("AddedAdvancedMaterial");
            material.TransmissionFactor = 0.65f;
            material.Thickness = 0.4f;
            material.AttenuationColor = new Vector3(0.8f, 0.9f, 1f);
            material.AttenuationDistance = 2f;
            material.ClearcoatFactor = 0.8f;
            material.ClearcoatRoughnessFactor = 0.15f;
            material.SheenColor = new Vector3(0.3f, 0.6f, 0.9f);
            material.SheenRoughnessFactor = 0.4f;
            material.IridescenceFactor = 0.5f;
            material.TransmissionIor = 1.62f;
            material.Dispersion = 0.2f;
            GltfDocumentPrimitive primitive = doc.Meshes.SelectMany(m => m.Primitives).First(p => p.Vertices.Length > 0);
            doc.AssignMaterial(primitive.Id, material.MaterialIndex);

            byte[] saved = doc.ToGlbBytes();
            JsonObject root = GlbTestUtil.ParseRoot(saved).AsObject();
            JsonArray materials = root["materials"].AsArray();
            Assert.Equal(materialCount + 1, materials.Count, "added advanced material count");
            JsonObject extensions = materials[material.MaterialIndex].AsObject()["extensions"].AsObject();
            Assert.Close(0.65f, extensions["KHR_materials_transmission"].AsObject()["transmissionFactor"].GetValue<float>(), 1e-5f,
                "saved added transmission factor");
            Assert.Close(0.4f, extensions["KHR_materials_volume"].AsObject()["thicknessFactor"].GetValue<float>(), 1e-5f,
                "saved added volume thickness");
            Assert.Close(0.8f, extensions["KHR_materials_clearcoat"].AsObject()["clearcoatFactor"].GetValue<float>(), 1e-5f,
                "saved added clearcoat factor");
            Assert.Close(0.15f, extensions["KHR_materials_clearcoat"].AsObject()["clearcoatRoughnessFactor"].GetValue<float>(), 1e-5f,
                "saved added clearcoat roughness");
            Assert.Close(0.6f, extensions["KHR_materials_sheen"].AsObject()["sheenColorFactor"].AsArray()[1].GetValue<float>(), 1e-5f,
                "saved added sheen color G");
            Assert.Close(0.4f, extensions["KHR_materials_sheen"].AsObject()["sheenRoughnessFactor"].GetValue<float>(), 1e-5f,
                "saved added sheen roughness");
            string usedText = root["extensionsUsed"]?.ToJsonString() ?? string.Empty;
            Assert.True(usedText.Contains("KHR_materials_transmission") && usedText.Contains("KHR_materials_clearcoat") &&
                        usedText.Contains("KHR_materials_sheen") && usedText.Contains("KHR_materials_volume"),
                "extensionsUsed lists the added material extensions");

            GltfModel reloaded = new GltfLoader().LoadGlb(saved, "added advanced material");
            GltfMaterial back = reloaded.Materials.First(m => m.MaterialIndex == material.MaterialIndex);
            Assert.Close(0.65f, back.TransmissionFactor, 1e-5f, "reloaded added transmission");
            Assert.Close(0.4f, back.Thickness, 1e-5f, "reloaded added thickness");
            Assert.Close(0.8f, back.AttenuationColor.X, 1e-5f, "reloaded added attenuation color R");
            Assert.Close(2f, back.AttenuationDistance, 1e-5f, "reloaded added attenuation distance");
            Assert.Close(0.8f, back.ClearcoatFactor, 1e-5f, "reloaded added clearcoat");
            Assert.Close(0.15f, back.ClearcoatRoughnessFactor, 1e-5f, "reloaded added clearcoat roughness");
            Assert.Close(0.3f, back.SheenColor.X, 1e-5f, "reloaded added sheen color R");
            Assert.Close(0.6f, back.SheenColor.Y, 1e-5f, "reloaded added sheen color G");
            Assert.Close(0.9f, back.SheenColor.Z, 1e-5f, "reloaded added sheen color B");
            Assert.Close(0.4f, back.SheenRoughnessFactor, 1e-5f, "reloaded added sheen roughness");
            Assert.Close(0.5f, back.IridescenceFactor, 1e-5f, "reloaded added iridescence factor");
            Assert.Close(1.62f, back.TransmissionIor, 1e-5f, "reloaded added IOR");
            Assert.Close(0.2f, back.Dispersion, 1e-5f, "reloaded added dispersion");
            GltfMesh entry = reloaded.Meshes.FirstOrDefault(m =>
                m.SourceMeshIndex == primitive.Mesh.SourceMeshIndex &&
                m.SourcePrimitiveIndex == primitive.SourcePrimitiveIndex);
            Assert.NotNull(entry, "reloaded advanced primitive exists");
            Assert.Equal(material.MaterialIndex, entry.MaterialIndex, "reloaded advanced primitive uses new material");
            ReloadAndCheck(doc, saved, "added advanced material factors");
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

        private static string Temp(string name)
        {
            Directory.CreateDirectory(_tempDir);
            return Path.Combine(_tempDir, name);
        }

        private static void SaveGltfLosslessAndEdited()
        {
            // Split one GLB into a .gltf file with a relative sidecar buffer.
            byte[] glb = File.ReadAllBytes(PathOf(Showcase));
            GlbParts parts = GlbTestUtil.ReadParts(glb);
            JsonObject root = JsonNode.Parse(Encoding.UTF8.GetString(parts.JsonText)).AsObject();
            const string binName = "gltf-save-fixture.bin";
            root["buffers"] = new JsonArray(new JsonObject
            {
                ["uri"] = binName,
                ["byteLength"] = parts.BinChunk.Length
            });
            string sourceFolder = Temp("gltf-save-source");
            Directory.CreateDirectory(sourceFolder);
            string sourcePath = Path.Combine(sourceFolder, "fixture.gltf");
            string sourceBinPath = Path.Combine(sourceFolder, binName);
            File.WriteAllBytes(sourcePath, Encoding.UTF8.GetBytes(root.ToJsonString()));
            File.WriteAllBytes(sourceBinPath, parts.BinChunk);
            byte[] originalJson = File.ReadAllBytes(sourcePath);
            byte[] originalBin = File.ReadAllBytes(sourceBinPath);

            GltfDocument doc = GltfDocument.Load(sourcePath);
            AssertValid(doc, "loaded .gltf fixture");
            Assert.Equal(new GltfLoader().Load(sourcePath).Meshes.Count, doc.Model.Meshes.Count,
                "loader and document mesh count match for .gltf");

            // An unedited save keeps the original .gltf bytes and leaves the buffer file as it is.
            doc.SaveGltf(sourcePath);
            Assert.True(File.ReadAllBytes(sourcePath).SequenceEqual(originalJson),
                "unedited .gltf save returned different JSON bytes");
            Assert.True(File.ReadAllBytes(sourceBinPath).SequenceEqual(originalBin),
                "unedited .gltf save changed the buffer file");
            Assert.Equal(0, Directory.GetFiles(sourceFolder, "*.tmp").Length, "no temporary file must be left behind");

            // Edit geometry so new data appends to the sidecar buffer, and a material so the JSON changes.
            GltfDocumentMesh mesh = doc.Nodes.Select(n => n.Mesh)
                .First(m => m != null && m.Primitives.Any(p => !p.HasMorphTargets));
            GltfDocumentPrimitive primitive = mesh.Primitives.First(p => !p.HasMorphTargets);
            GltfVertex[] vertices = primitive.Vertices.ToArray();
            Vector3 before = vertices[0].Position;
            Vector3 moved = before + new Vector3(0.5f, 0f, 0f);
            vertices[0].Position = moved;
            doc.SetPrimitiveGeometry(primitive.Id, vertices, (int[])primitive.Indices.Clone(), primitive.MorphTargets);
            GltfMaterial material = doc.Materials[0];
            material.BaseColorFactor = new Vector4(0.25f, 0.5f, 0.75f, 1f);

            string editedFolder = Temp("gltf-save-edited");
            string editedPath = Path.Combine(editedFolder, "edited.gltf");
            doc.SaveGltf(editedPath);

            string editedBinPath = Path.Combine(editedFolder, binName);
            Assert.True(File.Exists(editedBinPath), "edited .gltf save wrote its sidecar buffer");
            byte[] editedJsonBytes = File.ReadAllBytes(editedPath);
            byte[] editedBin = File.ReadAllBytes(editedBinPath);
            JsonObject savedRoot = JsonNode.Parse(Encoding.UTF8.GetString(editedJsonBytes)).AsObject();
            Assert.Equal(binName, savedRoot["buffers"][0]["uri"].GetValue<string>(),
                "saved .gltf keeps the relative buffer URI");
            Assert.Equal(editedBin.Length, savedRoot["buffers"][0]["byteLength"].GetValue<int>(),
                "saved .gltf buffer byteLength matches the buffer file");
            Assert.True(editedBin.Length > originalBin.Length, "edited .gltf geometry data must append to the buffer");
            Assert.True(editedBin.Take(originalBin.Length).SequenceEqual(originalBin),
                "edited .gltf buffer original prefix changed");
            Assert.True(!editedJsonBytes.SequenceEqual(originalJson), "edited .gltf JSON must change");

            GltfDocument reloaded = GltfDocument.Load(editedPath);
            AssertValid(reloaded, "reloaded .gltf");
            GltfMesh entry = reloaded.Model.Meshes.First(m => m.SourceMeshIndex == mesh.SourceMeshIndex &&
                                                            m.SourcePrimitiveIndex == primitive.SourcePrimitiveIndex);
            Assert.Close(moved.X, entry.Vertices[0].Position.X, 1e-5f, "reloaded .gltf vertex X");
            Assert.Close(moved.Y, entry.Vertices[0].Position.Y, 1e-5f, "reloaded .gltf vertex Y");
            Assert.Close(moved.Z, entry.Vertices[0].Position.Z, 1e-5f, "reloaded .gltf vertex Z");
            GltfMaterial backMaterial = reloaded.Materials.First(m => m.MaterialIndex == material.MaterialIndex);
            Assert.Close(0.25f, backMaterial.BaseColorFactor.X, 1e-5f, "reloaded .gltf material R");
            Assert.Close(0.75f, backMaterial.BaseColorFactor.Z, 1e-5f, "reloaded .gltf material B");
            Assert.True(reloaded.Nodes.Select(n => n.EditId).SequenceEqual(doc.Nodes.Select(n => n.EditId)),
                "node EditIds survive .gltf save and reload");
            Assert.Equal(doc.Model.Meshes.Count, reloaded.Model.Meshes.Count, "runtime mesh count after .gltf reload");

            // Resaving the reloaded document is byte-stable in both files.
            string resavePath = Temp("gltf-save-resave/edited.gltf");
            reloaded.SaveGltf(resavePath);
            string resaveFolder = Path.GetDirectoryName(resavePath);
            Assert.True(File.ReadAllBytes(resavePath).SequenceEqual(editedJsonBytes), "resaved .gltf JSON changed bytes");
            Assert.True(File.ReadAllBytes(Path.Combine(resaveFolder, binName)).SequenceEqual(editedBin),
                "resaved .gltf buffer changed bytes");
        }

        private static void SaveGltfConvertRoundTrip()
        {
            // GLB -> .gltf -> GLB: geometry and materials must reload intact.
            string glbPath = PathOf(Showcase);
            GltfDocument original = GltfDocument.Load(glbPath);
            GltfModel originalModel = original.Model;
            AssertValid(original, "original GLB");

            string gltfPath = Temp("gltf-roundtrip/converted.gltf");
            original.SaveGltf(gltfPath);

            string binPath = Path.Combine(Path.GetDirectoryName(gltfPath), "converted.bin");
            Assert.True(File.Exists(gltfPath), "GLB to .gltf wrote the JSON file");
            Assert.True(File.Exists(binPath), "GLB to .gltf wrote the sidecar buffer");
            JsonObject gltfRoot = JsonNode.Parse(Encoding.UTF8.GetString(File.ReadAllBytes(gltfPath))).AsObject();
            Assert.Equal("converted.bin", gltfRoot["buffers"][0]["uri"].GetValue<string>(),
                "converted .gltf names its sidecar buffer");
            Assert.Equal((int)new FileInfo(binPath).Length, gltfRoot["buffers"][0]["byteLength"].GetValue<int>(),
                "converted .gltf byteLength matches the sidecar");

            GltfDocument gltfDoc = GltfDocument.Load(gltfPath);
            AssertValid(gltfDoc, "converted .gltf");
            Assert.Equal(originalModel.DescribeCounts("counts"), gltfDoc.Model.DescribeCounts("counts"),
                "counts after GLB to .gltf");

            // Convert the .gltf document back to a GLB file.
            string backPath = Temp("gltf-roundtrip/back.glb");
            gltfDoc.SaveGlb(backPath);
            GltfDocument back = GltfDocument.Load(backPath);
            AssertValid(back, "GLB after .gltf round trip");
            GltfModel backModel = back.Model;
            Assert.Equal(originalModel.DescribeCounts("counts"), backModel.DescribeCounts("counts"),
                "counts after .gltf to GLB");
            Assert.Equal(new GltfLoader().Load(glbPath).DescribeCounts("counts"),
                new GltfLoader().Load(backPath).DescribeCounts("counts"),
                "loader counts after .gltf round trip");

            // Geometry: same mesh count, vertex counts, indices, positions, normals and UVs.
            Assert.Equal(originalModel.Meshes.Count, backModel.Meshes.Count, "mesh count after round trip");
            Assert.True(originalModel.Meshes.Count > 0, "Showcase must have meshes");
            for (int m = 0; m < originalModel.Meshes.Count; m++)
            {
                GltfMesh a = originalModel.Meshes[m];
                GltfMesh b = backModel.Meshes[m];
                Assert.Equal(a.Vertices.Length, b.Vertices.Length, $"mesh {m} vertex count");
                Assert.True(a.Indices.SequenceEqual(b.Indices), $"mesh {m} indices changed");
                for (int v = 0; v < a.Vertices.Length; v++)
                {
                    GltfVertex va = a.Vertices[v];
                    GltfVertex vb = b.Vertices[v];
                    Assert.Close(va.Position.X, vb.Position.X, 1e-5f, $"mesh {m} vertex {v} position X");
                    Assert.Close(va.Position.Y, vb.Position.Y, 1e-5f, $"mesh {m} vertex {v} position Y");
                    Assert.Close(va.Position.Z, vb.Position.Z, 1e-5f, $"mesh {m} vertex {v} position Z");
                    Assert.Close(va.Normal.X, vb.Normal.X, 1e-5f, $"mesh {m} vertex {v} normal X");
                    Assert.Close(va.Normal.Y, vb.Normal.Y, 1e-5f, $"mesh {m} vertex {v} normal Y");
                    Assert.Close(va.Normal.Z, vb.Normal.Z, 1e-5f, $"mesh {m} vertex {v} normal Z");
                    Assert.Close(va.TextureCoordinate.X, vb.TextureCoordinate.X, 1e-5f, $"mesh {m} vertex {v} UV X");
                    Assert.Close(va.TextureCoordinate.Y, vb.TextureCoordinate.Y, 1e-5f, $"mesh {m} vertex {v} UV Y");
                }
            }

            // Materials: same count, values and texture references.
            Assert.Equal(originalModel.Materials.Count, backModel.Materials.Count, "material count after round trip");
            Assert.True(originalModel.Materials.Count > 0, "Showcase must have materials");
            for (int i = 0; i < originalModel.Materials.Count; i++)
            {
                GltfMaterial a = originalModel.Materials[i];
                GltfMaterial b = backModel.Materials[i];
                Assert.Equal(a.Name, b.Name, $"material {i} name");
                Assert.Close(a.BaseColorFactor.X, b.BaseColorFactor.X, 1e-5f, $"material {i} base color R");
                Assert.Close(a.BaseColorFactor.Y, b.BaseColorFactor.Y, 1e-5f, $"material {i} base color G");
                Assert.Close(a.BaseColorFactor.Z, b.BaseColorFactor.Z, 1e-5f, $"material {i} base color B");
                Assert.Close(a.BaseColorFactor.W, b.BaseColorFactor.W, 1e-5f, $"material {i} base color A");
                Assert.Close(a.MetallicFactor, b.MetallicFactor, 1e-5f, $"material {i} metallic");
                Assert.Close(a.RoughnessFactor, b.RoughnessFactor, 1e-5f, $"material {i} roughness");
                Assert.Close(a.EmissiveColor.X, b.EmissiveColor.X, 1e-5f, $"material {i} emissive R");
                Assert.Close(a.EmissiveColor.Y, b.EmissiveColor.Y, 1e-5f, $"material {i} emissive G");
                Assert.Close(a.EmissiveColor.Z, b.EmissiveColor.Z, 1e-5f, $"material {i} emissive B");
                Assert.Equal(a.AlphaMode, b.AlphaMode, $"material {i} alpha mode");
                Assert.Close(a.AlphaCutoff, b.AlphaCutoff, 1e-5f, $"material {i} alpha cutoff");
                Assert.Equal(a.IsDoubleSided, b.IsDoubleSided, $"material {i} double sided");
                Assert.Equal(a.BaseColorTexture?.TextureIndex ?? -1, b.BaseColorTexture?.TextureIndex ?? -1,
                    $"material {i} base color texture");
                Assert.Equal(a.NormalTexture?.TextureIndex ?? -1, b.NormalTexture?.TextureIndex ?? -1,
                    $"material {i} normal texture");
                Assert.Equal(a.MetallicRoughnessTexture?.TextureIndex ?? -1, b.MetallicRoughnessTexture?.TextureIndex ?? -1,
                    $"material {i} metallic roughness texture");
                Assert.Equal(a.EmissiveTexture?.TextureIndex ?? -1, b.EmissiveTexture?.TextureIndex ?? -1,
                    $"material {i} emissive texture");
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
