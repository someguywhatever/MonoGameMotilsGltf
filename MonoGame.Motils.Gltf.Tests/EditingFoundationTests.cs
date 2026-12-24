using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.Runtime;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 1 editing foundation tests: validation and save safety, persistent identity,
    // duplication, reordering with reference remapping, and the Runtime sync contract.
    internal static class EditingFoundationTests
    {
        private const string RigFixture = "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb";
        private const string ShowcaseFixture = "MonoGame.Motils.Gltf.ModelLab/Models/ShowcaseDemo03.glb";

        private static string _root;
        private static string _tempDir;

        public static void RunAll(string root, string tempDir)
        {
            _root = root;
            _tempDir = tempDir;

            Console.WriteLine();
            Console.WriteLine("Phase 1 editing foundation tests:");

            Harness.Run("Phase1_Validation_ReportsBrokenReferences", ValidationBrokenReferences);
            Harness.Run("Phase1_Save_ValidationFailureKeepsDestination", SaveFailureKeepsDestination);
            Harness.Run("Phase1_Identity_SurvivesSaveReload_AndRemovalInvalidates", IdentitySurvivesSaveReload);
            Harness.Run("Phase1_DuplicateNode_SharedAndIndependentCopies", DuplicateNodeRules);
            Harness.Run("Phase1_DuplicateMeshMaterialAnimation_IndependentCopies", DuplicateContentRules);
            Harness.Run("Phase1_ReorderNodes_RemapsReferencesAndSaves", ReorderNodesRemaps);
            Harness.Run("Phase1_ReorderMaterialsTexturesPrimitivesAnimations_Saves", ReorderLists);
            Harness.Run("Phase1_RuntimeSync_ContractReportsInPlaceAndReload", RuntimeSyncContract);
        }

        private static GltfDocument LoadRig() => GltfDocument.Load(Path.Combine(_root, RigFixture));
        private static GltfDocument LoadShowcase() => GltfDocument.Load(Path.Combine(_root, ShowcaseFixture));

        private static string Temp(string name)
        {
            Directory.CreateDirectory(_tempDir);
            return Path.Combine(_tempDir, name);
        }

        private static void AssertValid(GltfDocument doc, string label)
        {
            IReadOnlyList<GltfValidationIssue> issues = doc.Validate();
            Assert.True(issues.Count == 0, $"{label}: validation issues:\n      " +
                string.Join("\n      ", issues));
        }

        private static bool HasError(GltfDocument doc) =>
            doc.Validate().Any(i => i.Severity == GltfIssueSeverity.Error);

        // ---- validation and save safety ------------------------------------------------------

        private static void ValidationBrokenReferences()
        {
            GltfDocument clean = LoadRig();
            AssertValid(clean, "clean fixture");

            // Material to texture.
            GltfDocument doc = LoadRig();
            GltfMaterial material = doc.Materials.First(m => m.BaseColorTexture != null);
            int originalTexture = material.BaseColorTexture.TextureIndex;
            material.BaseColorTexture.TextureIndex = 999;
            Assert.True(HasError(doc), "a broken material texture reference must be reported");
            bool threw = false;
            try { doc.ToGlbBytes(); } catch (GltfValidationException) { threw = true; }
            Assert.True(threw, "save must reject an invalid document");
            material.BaseColorTexture.TextureIndex = originalTexture;
            AssertValid(doc, "fixed material texture reference");

            // Texture to image.
            GltfDocument docImage = LoadRig();
            docImage.Model.Textures[0].Source = 999;
            Assert.True(HasError(docImage), "a broken texture image reference must be reported");

            // Texture to sampler.
            GltfDocument docSampler = LoadRig();
            docSampler.Model.Textures[0].Sampler = 999;
            Assert.True(HasError(docSampler), "a broken texture sampler reference must be reported");

            // Skin joint and inverse bind matrix count.
            GltfDocument docSkin = LoadRig();
            GltfSkin skin = docSkin.Model.Skins[0];
            int originalJoint = skin.JointIndices[0];
            skin.JointIndices[0] = 999;
            Assert.True(HasError(docSkin), "a broken skin joint must be reported");
            skin.JointIndices[0] = originalJoint;
            AssertValid(docSkin, "restored skin");

            // Inverse bind matrix count against the joint count.
            GltfDocument docMatrix = LoadRig();
            GltfSkin matrixSkin = docMatrix.Model.Skins[0];
            if (matrixSkin.InverseBindMatrices.Count > 1)
            {
                matrixSkin.InverseBindMatrices.RemoveAt(matrixSkin.InverseBindMatrices.Count - 1);
                Assert.True(HasError(docMatrix), "an inverse bind matrix count mismatch must be reported");
            }

            // Animation channel target.
            GltfDocument docAnim = LoadRig();
            GltfAnimation animation = docAnim.Model.Animations.First(a =>
                a.Channels.Any(c => c.Pointer == null && c.NodeIndex >= 0));
            GltfAnimationChannel channel = animation.Channels.First(c => c.Pointer == null && c.NodeIndex >= 0);
            channel.NodeIndex = 999;
            Assert.True(HasError(docAnim), "a broken animation channel target must be reported");

            // Material pointer target.
            GltfDocument docPointer = LoadRig();
            GltfAnimationChannel pointerChannel = docPointer.Model.Animations
                .SelectMany(a => a.Channels)
                .FirstOrDefault(c => c.Pointer != null && c.PointerMaterial >= 0);
            if (pointerChannel != null)
            {
                int originalMaterial = pointerChannel.PointerMaterial;
                pointerChannel.PointerMaterial = 999;
                Assert.True(HasError(docPointer), "a broken material animation pointer must be reported");
                pointerChannel.PointerMaterial = originalMaterial;
            }
        }

        private static void SaveFailureKeepsDestination()
        {
            GltfDocument doc = LoadRig();
            doc.Materials.First(m => m.BaseColorTexture != null).BaseColorTexture.TextureIndex = 999;

            string path = Temp("phase1-bad-save.glb");
            byte[] sentinel = { 1, 2, 3, 4, 5 };
            File.WriteAllBytes(path, sentinel);

            bool threw = false;
            try { doc.SaveGlb(path); } catch (GltfValidationException) { threw = true; }
            Assert.True(threw, "SaveGlb must reject an invalid document");
            Assert.True(File.ReadAllBytes(path).SequenceEqual(sentinel), "the destination file must stay untouched");

            string folder = Path.GetDirectoryName(path);
            string pattern = Path.GetFileName(path) + ".*.tmp";
            Assert.Equal(0, Directory.GetFiles(folder, pattern).Length, "no temporary file must be left behind");

            // A valid save to the same path replaces the old file.
            GltfDocument good = LoadRig();
            good.Nodes[0].Name = "RenamedRootPhase1";
            good.SaveGlb(path);
            Assert.True(!File.ReadAllBytes(path).SequenceEqual(sentinel), "valid save replaces the destination");
            GltfDocument reloaded = GltfDocument.Load(path);
            Assert.Equal("RenamedRootPhase1", reloaded.Nodes[0].Name, "saved node name reloads");
        }

        // ---- persistent identity -------------------------------------------------------------

        private static List<int> AllEditIds(GltfDocument doc)
        {
            var ids = new List<int>();
            ids.AddRange(doc.Nodes.Select(n => n.EditId));
            ids.AddRange(doc.Meshes.Select(m => m.EditId));
            foreach (GltfDocumentMesh mesh in doc.Meshes) ids.AddRange(mesh.Primitives.Select(p => p.EditId));
            ids.AddRange(doc.Materials.Select(m => m.EditId));
            ids.AddRange(doc.Model.Textures.Select(t => t.EditId));
            ids.AddRange(doc.Model.Images.Select(i => i.EditId));
            ids.AddRange(doc.Model.Animations.Select(a => a.EditId));
            ids.AddRange(doc.Model.Skins.Select(s => s.EditId));
            ids.AddRange(doc.Model.Lights.Select(l => l.EditId));
            return ids;
        }

        private static void IdentitySurvivesSaveReload()
        {
            GltfDocument doc = LoadRig();
            List<int> allBefore = AllEditIds(doc);
            Assert.True(allBefore.All(id => id > 0), "every document object starts with a positive EditId");
            Assert.Equal(allBefore.Count, allBefore.Distinct().Count(), "EditIds are unique in one document");

            doc.Nodes[0].Name = "IdentityRoot";
            string path = Temp("phase1-identity.glb");
            doc.SaveGlb(path);

            GltfDocument reloaded = GltfDocument.Load(path);
            AssertValid(reloaded, "reloaded identity document");
            Assert.True(AllEditIds(reloaded).SequenceEqual(allBefore), "EditIds survive save and reload");
            Assert.True(reloaded.Nodes.Select(n => n.EditId).SequenceEqual(doc.Nodes.Select(n => n.EditId)), "node EditIds");
            Assert.True(reloaded.Meshes.Select(m => m.EditId).SequenceEqual(doc.Meshes.Select(m => m.EditId)), "mesh EditIds");
            Assert.True(reloaded.Materials.Select(m => m.EditId).SequenceEqual(doc.Materials.Select(m => m.EditId)), "material EditIds");
            Assert.True(reloaded.Model.Animations.Select(a => a.EditId).SequenceEqual(doc.Model.Animations.Select(a => a.EditId)), "animation EditIds");
            Assert.True(reloaded.Model.Skins.Select(s => s.EditId).SequenceEqual(doc.Model.Skins.Select(s => s.EditId)), "skin EditIds");

            int newId = reloaded.AddNode("AfterReload").EditId;
            Assert.True(!allBefore.Contains(newId), "a new object does not reuse an old EditId");

            // Removal drops the identity and it never returns.
            GltfDocument removed = LoadRig();
            GltfDocumentNode removedNode = removed.Nodes.First(n => n.Children.Count == 0 &&
                removed.Model.Skins.All(s => s.JointIndices == null || !s.JointIndices.Contains(n.Index)));
            int removedEditId = removedNode.EditId;
            HashSet<int> keptNodeIds = removed.Nodes.Where(n => n != removedNode).Select(n => n.EditId).ToHashSet();
            removed.RemoveNode(removedNode.Id);
            string removedPath = Temp("phase1-identity-removed.glb");
            removed.SaveGlb(removedPath);
            GltfDocument reloadedRemoved = GltfDocument.Load(removedPath);
            AssertValid(reloadedRemoved, "reloaded document after node removal");
            Assert.True(reloadedRemoved.Nodes.All(n => n.EditId != removedEditId), "removed identity is absent after save and reload");
            Assert.True(keptNodeIds.SetEquals(reloadedRemoved.Nodes.Select(n => n.EditId)), "remaining node identities survive removal");
            int candidate = reloadedRemoved.AddNode("AfterRemove").EditId;
            Assert.True(candidate != removedEditId, "removed identity is not reused");
        }

        // ---- duplication ---------------------------------------------------------------------

        private static GltfDocumentNode FirstMeshNode(GltfDocument doc) =>
            doc.Nodes.First(n => n.Mesh != null && n.Mesh.Primitives.Any(p => p.HasMorphTargets));

        private static int IndexOf(IReadOnlyList<GltfDocumentNode> list, GltfDocumentNode node)
        {
            for (int i = 0; i < list.Count; i++)
                if (ReferenceEquals(list[i], node)) return i;
            return -1;
        }

        private static void DuplicateNodeRules()
        {
            GltfDocument doc = LoadRig();
            GltfDocumentNode source = FirstMeshNode(doc);
            source.MorphWeights = new[] { 0.5f };
            doc.Refresh();

            int nodeCount = doc.Nodes.Count;
            int clipCount = doc.Model.Animations.Count;
            int channelCount = doc.Model.Animations.Sum(a => a.Channels.Count);
            var oldEditIds = doc.Nodes.Select(n => n.EditId).ToHashSet();

            GltfDocumentNode copy = doc.DuplicateNode(source.Id);
            Assert.Equal(nodeCount + 1, doc.Nodes.Count, "one node duplicated");
            Assert.True(copy.Name == source.Name, "duplicated node keeps its name by default");
            Assert.True(ReferenceEquals(copy.Mesh, source.Mesh), "default duplicate shares the mesh");
            Assert.True(!ReferenceEquals(copy.MorphWeights, source.MorphWeights), "morph weights are a new array");
            Assert.Close(0.5f, copy.MorphWeights[0], 1e-6f, "morph weight value copied");
            copy.MorphWeights[0] = 1f;
            Assert.Close(0.5f, source.MorphWeights[0], 1e-6f, "morph weights are independent");
            Assert.Equal(clipCount, doc.Model.Animations.Count, "clip count unchanged by node duplicate");
            Assert.Equal(channelCount, doc.Model.Animations.Sum(a => a.Channels.Count), "no animation channels are copied to the duplicate");
            Assert.True(copy.EditId > 0 && !oldEditIds.Contains(copy.EditId), "duplicate gets a new EditId");
            Assert.True(source.Parent == null
                ? IndexOf(doc.SceneRoots, copy) == IndexOf(doc.SceneRoots, source) + 1
                : IndexOf(source.Parent.Children, copy) == IndexOf(source.Parent.Children, source) + 1,
                "duplicate sits directly after its source");
            AssertValid(doc, "after DuplicateNode");

            string path = Temp("phase1-duplicate-node.glb");
            doc.SaveGlb(path);
            GltfDocument reloaded = GltfDocument.Load(path);
            AssertValid(reloaded, "reloaded duplicate node");
            Assert.Equal(nodeCount + 1, reloaded.Nodes.Count, "duplicate node count survives reload");
            var copies = reloaded.Nodes.Where(n => n.Name == source.Name && n.Mesh != null).ToList();
            Assert.Equal(2, copies.Count, "both mesh nodes reload");
            Assert.True(ReferenceEquals(copies[0].Mesh, copies[1].Mesh), "reloaded duplicates share one mesh");
            Assert.True(copies.All(n => n.MorphWeights != null && n.MorphWeights.Length == 1), "morph weights reload");
            var weights = copies.Select(n => n.MorphWeights[0]).OrderBy(v => v).ToArray();
            Assert.Close(0.5f, weights[0], 1e-5f, "original morph weight reloads");
            Assert.Close(1f, weights[1], 1e-5f, "duplicate morph weight reloads");

            // Independent mesh copy.
            GltfDocument doc2 = LoadRig();
            GltfDocumentNode source2 = FirstMeshNode(doc2);
            Vector3 originalPosition = source2.Mesh.Primitives[0].Vertices[0].Position;
            int meshCount = doc2.Meshes.Count;
            GltfDocumentNode independent = doc2.DuplicateNode(source2.Id, independentMesh: true, name: "IndependentCopy");
            Assert.Equal(meshCount + 1, doc2.Meshes.Count, "independent duplicate adds a mesh");
            Assert.True(independent.Mesh != null && !ReferenceEquals(independent.Mesh, source2.Mesh), "independent duplicate has its own mesh");
            GltfDocumentPrimitive independentPrim = independent.Mesh.Primitives[0];
            GltfDocumentPrimitive sourcePrim = source2.Mesh.Primitives[0];
            Assert.True(!ReferenceEquals(independentPrim.Vertices, sourcePrim.Vertices), "independent vertices are cloned");
            Assert.True(independentPrim.EditId != sourcePrim.EditId, "independent primitive has a new EditId");
            independentPrim.Vertices[0].Position += new Vector3(1f, 0f, 0f);
            independentPrim.MarkEdited();
            doc2.Refresh();
            Assert.True(sourcePrim.Vertices[0].Position == originalPosition, "editing the independent copy does not change the source");
            AssertValid(doc2, "after independent DuplicateNode");
            string path2 = Temp("phase1-duplicate-node-independent.glb");
            doc2.SaveGlb(path2);
            GltfDocument reloaded2 = GltfDocument.Load(path2);
            AssertValid(reloaded2, "reloaded independent duplicate");
            GltfDocumentNode back = reloaded2.Nodes.First(n => n.Name == "IndependentCopy");
            Assert.NotNull(back.Mesh, "independent duplicate mesh reloaded");
            Assert.Close(originalPosition.X + 1f, back.Mesh.Primitives[0].Vertices[0].Position.X, 1e-4f, "independent geometry survives reload");
            GltfDocumentNode backSource = reloaded2.Nodes.First(n => n.Name == source2.Name && n.Mesh != null && n.Id != back.Id);
            Assert.Close(originalPosition.X, backSource.Mesh.Primitives[0].Vertices[0].Position.X, 1e-4f, "source geometry stays unchanged after reload");

            // Whole hierarchy duplicate.
            GltfDocument doc3 = LoadRig();
            GltfDocumentNode parent = doc3.AddNode("DupParent");
            GltfDocumentNode childA = doc3.AddNode("DupChildA", parent.Id);
            GltfDocumentNode childB = doc3.AddNode("DupChildB", childA.Id);
            int total = doc3.Nodes.Count;
            var ids = doc3.Nodes.Select(n => n.EditId).ToHashSet();
            GltfDocumentNode hierarchyCopy = doc3.DuplicateNode(parent.Id, false, "DupParentCopy");
            Assert.Equal(total + 3, doc3.Nodes.Count, "whole hierarchy duplicated");
            Assert.Equal(1, hierarchyCopy.Children.Count, "child copied");
            GltfDocumentNode copiedA = hierarchyCopy.Children[0];
            Assert.Equal("DupChildA", copiedA.Name, "child keeps its name");
            Assert.True(ReferenceEquals(copiedA.Parent, hierarchyCopy), "child parent points at the copy");
            Assert.Equal(1, copiedA.Children.Count, "grandchild copied");
            Assert.Equal("DupChildB", copiedA.Children[0].Name, "grandchild keeps its name");
            foreach (GltfDocumentNode node in new[] { hierarchyCopy, copiedA, copiedA.Children[0] })
                Assert.True(!ids.Contains(node.EditId), "each copied node gets a new EditId");
            AssertValid(doc3, "after hierarchy DuplicateNode");
            Assert.True(childA.Parent == parent && childB.Parent == childA, "source hierarchy unchanged");
        }

        private static void DuplicateContentRules()
        {
            // Mesh copy.
            GltfDocument dm = LoadRig();
            GltfDocumentNode meshNode = dm.Nodes.First(n => n.Mesh != null);
            GltfDocumentMesh sourceMesh = meshNode.Mesh;
            int meshCount = dm.Meshes.Count;
            Vector3 originalPosition = sourceMesh.Primitives[0].Vertices[0].Position;
            int copyMeshId = dm.DuplicateMesh(sourceMesh.Id, "RigMeshCopy");
            GltfDocumentMesh meshCopy = dm.FindMesh(copyMeshId);
            Assert.NotNull(meshCopy, "duplicate mesh exists");
            Assert.Equal(meshCount + 1, dm.Meshes.Count, "duplicate mesh added");
            Assert.True(!ReferenceEquals(meshCopy, sourceMesh) && meshCopy.EditId != sourceMesh.EditId, "mesh copy has a new identity");
            Assert.Equal(sourceMesh.Primitives.Count, meshCopy.Primitives.Count, "primitive count copied");
            for (int i = 0; i < meshCopy.Primitives.Count; i++)
            {
                GltfDocumentPrimitive copyPrim = meshCopy.Primitives[i];
                GltfDocumentPrimitive sourcePrim = sourceMesh.Primitives[i];
                Assert.True(!ReferenceEquals(copyPrim.Vertices, sourcePrim.Vertices), "mesh copy vertices cloned");
                Assert.True(!ReferenceEquals(copyPrim.Indices, sourcePrim.Indices), "mesh copy indices cloned");
                Assert.Equal(sourcePrim.MaterialIndex, copyPrim.MaterialIndex, "mesh copy shares material index");
                Assert.True(copyPrim.Id != sourcePrim.Id && copyPrim.EditId != sourcePrim.EditId, "mesh copy primitive has a new identity");
                Assert.True(!copyPrim.IsSourceBacked && copyPrim.IsEdited, "mesh copy primitive is edited and not source backed");
            }
            meshCopy.Primitives[0].Vertices[0].Position += new Vector3(0.5f, 0f, 0f);
            meshCopy.Primitives[0].MarkEdited();
            dm.Refresh();
            Assert.True(sourceMesh.Primitives[0].Vertices[0].Position == originalPosition, "editing the mesh copy does not change the source");

            GltfDocumentNode node = dm.AddNode("MeshCopyNode");
            dm.AttachMesh(node.Id, copyMeshId);
            string meshPath = Temp("phase1-duplicate-mesh.glb");
            dm.SaveGlb(meshPath);
            GltfDocument reloadedMesh = GltfDocument.Load(meshPath);
            AssertValid(reloadedMesh, "reloaded duplicate mesh");
            GltfDocumentNode reloadedNode = reloadedMesh.Nodes.First(n => n.Name == "MeshCopyNode");
            Assert.NotNull(reloadedNode.Mesh, "mesh copy node keeps its mesh after reload");
            Assert.Close(originalPosition.X + 0.5f, reloadedNode.Mesh.Primitives[0].Vertices[0].Position.X, 1e-4f,
                "mesh copy edit survives save and reload");

            // Material copy on the Showcase model with advanced values and textures.
            GltfDocument ds = LoadShowcase();
            GltfMaterial sourceMaterial = ds.Materials.FirstOrDefault(m => m.TransmissionFactor > 0f && m.BaseColorTexture != null)
                ?? ds.Materials.FirstOrDefault(m => m.BaseColorTexture != null);
            Assert.NotNull(sourceMaterial, "showcase needs a textured material");
            int materialCount = ds.Materials.Count;
            int copyIndex = ds.DuplicateMaterial(sourceMaterial.MaterialIndex, "CopiedMaterial");
            Assert.Equal(materialCount, copyIndex, "duplicated material appended at the end");
            GltfMaterial materialCopy = ds.Materials[copyIndex];
            Assert.True(materialCopy.EditId != sourceMaterial.EditId && materialCopy.SourceMaterialIndex < 0, "material copy has a new identity");
            Assert.True(materialCopy.BaseColorFactor == sourceMaterial.BaseColorFactor, "base color factor copied");
            Assert.Close(sourceMaterial.TransmissionFactor, materialCopy.TransmissionFactor, 1e-6f, "transmission factor copied");
            Assert.Close(sourceMaterial.ClearcoatFactor, materialCopy.ClearcoatFactor, 1e-6f, "clearcoat factor copied");
            Assert.True(materialCopy.BaseColorTexture != null && !ReferenceEquals(materialCopy.BaseColorTexture, sourceMaterial.BaseColorTexture),
                "texture reference object is cloned");
            Assert.Equal(sourceMaterial.BaseColorTexture.TextureIndex, materialCopy.BaseColorTexture.TextureIndex,
                "texture index copied");
            int originalUv = sourceMaterial.BaseColorTexture.UvSet;
            materialCopy.BaseColorFactor = new Vector4(0.1f, 0.2f, 0.3f, 1f);
            materialCopy.BaseColorTexture.UvSet = originalUv + 1;
            Assert.True(sourceMaterial.BaseColorFactor != materialCopy.BaseColorFactor, "material copy values are independent");
            Assert.Equal(originalUv, sourceMaterial.BaseColorTexture.UvSet, "source texture reference is independent");

            GltfDocumentPrimitive showcasePrim = ds.Meshes.SelectMany(m => m.Primitives).First(p => p.Vertices.Length > 0);
            ds.AssignMaterial(showcasePrim.Id, copyIndex);
            AssertValid(ds, "after DuplicateMaterial");
            string materialPath = Temp("phase1-duplicate-material.glb");
            ds.SaveGlb(materialPath);
            GltfDocument reloadedMaterial = GltfDocument.Load(materialPath);
            AssertValid(reloadedMaterial, "reloaded duplicate material");
            Assert.Equal(materialCount + 1, reloadedMaterial.Materials.Count, "material count survives reload");
            GltfMaterial backMaterial = reloadedMaterial.Materials.FirstOrDefault(m => m.Name == "CopiedMaterial");
            Assert.NotNull(backMaterial, "copied material reloads");
            Assert.Close(0.1f, backMaterial.BaseColorFactor.X, 1e-5f, "copied base color reloads");
            Assert.Close(sourceMaterial.TransmissionFactor, backMaterial.TransmissionFactor, 1e-5f, "copied transmission reloads");
            Assert.NotNull(backMaterial.BaseColorTexture, "copied texture reference reloads");
            Assert.Equal(sourceMaterial.BaseColorTexture.TextureIndex, backMaterial.BaseColorTexture.TextureIndex, "copied texture index reloads");
            Assert.Equal(originalUv + 1, backMaterial.BaseColorTexture.UvSet, "copied UV set reloads");
            Assert.True(reloadedMaterial.Model.Meshes.Any(m => m.MaterialName == "CopiedMaterial"), "assigned copy is visible on the runtime view");

            // Animation clip copy.
            GltfDocument da = LoadRig();
            GltfAnimation sourceAnimation = da.Model.Animations.First(a => a.Channels.Count > 0);
            int animCount = da.Model.Animations.Count;
            List<float> sourceTimes = sourceAnimation.Channels[0].KeyframeTimes.ToList();
            GltfAnimation animationCopy = da.DuplicateAnimation(sourceAnimation, "CopyClip");
            Assert.Equal(animCount + 1, da.Model.Animations.Count, "animation copy added");
            Assert.True(animationCopy.IsAdded && animationCopy.IsEdited, "animation copy is marked added");
            Assert.True(animationCopy.EditId != sourceAnimation.EditId, "animation copy has a new identity");
            Assert.Equal(sourceAnimation.Channels.Count, animationCopy.Channels.Count, "channel count copied");
            Assert.True(!ReferenceEquals(sourceAnimation.Channels[0], animationCopy.Channels[0]), "channel object is cloned");
            Assert.True(sourceAnimation.Channels[0].KeyframeTimes.SequenceEqual(animationCopy.Channels[0].KeyframeTimes), "key times copied");
            animationCopy.Channels[0].KeyframeTimes[0] += 1f;
            Assert.True(sourceAnimation.Channels[0].KeyframeTimes.SequenceEqual(sourceTimes), "animation copy keys are independent");
            animationCopy.Channels[0].KeyframeTimes[0] -= 1f;
            AssertValid(da, "after DuplicateAnimation");
            string animPath = Temp("phase1-duplicate-animation.glb");
            da.SaveGlb(animPath);
            GltfDocument reloadedAnim = GltfDocument.Load(animPath);
            AssertValid(reloadedAnim, "reloaded duplicate animation");
            Assert.Equal(animCount + 1, reloadedAnim.Model.Animations.Count, "animation count survives reload");
            GltfAnimation backAnimation = reloadedAnim.Model.Animations.FirstOrDefault(a => a.Name == "CopyClip");
            Assert.NotNull(backAnimation, "copied animation reloads");
            Assert.Equal(sourceAnimation.Channels.Count, backAnimation.Channels.Count, "copied channel count reloads");
            Assert.Equal(sourceAnimation.Sample(0f, false).Entries.Count, backAnimation.Sample(0f, false).Entries.Count,
                "copied clip samples after reload");
        }

        // ---- reordering ----------------------------------------------------------------------

        // Semantic animation targets keyed by node EditId, so a node reorder can be checked.
        private static string AnimationTargetSignatures(GltfDocument doc)
        {
            var parts = new List<string>();
            foreach (GltfAnimation animation in doc.Model.Animations)
            {
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel.Pointer != null)
                    {
                        if (channel.PointerIsVisibility && channel.PointerNodeIndex >= 0 && channel.PointerNodeIndex < doc.Nodes.Count)
                            parts.Add(animation.Name + ":ptr-node@" + doc.Nodes[channel.PointerNodeIndex].EditId);
                        else if (channel.PointerMaterial >= 0 && channel.PointerMaterial < doc.Materials.Count)
                            parts.Add(animation.Name + ":ptr-material@" + doc.Materials[channel.PointerMaterial].EditId);
                        else
                            parts.Add(animation.Name + ":" + channel.Pointer);
                    }
                    else if (channel.NodeIndex >= 0 && channel.NodeIndex < doc.Nodes.Count)
                    {
                        parts.Add(animation.Name + ":" + channel.Path + "@" + doc.Nodes[channel.NodeIndex].EditId);
                    }
                }
            }
            return string.Join("|", parts);
        }

        private static void ReorderNodesRemaps()
        {
            GltfDocument doc = LoadRig();
            GltfSkin skin = doc.Model.Skins.FirstOrDefault();
            Assert.NotNull(skin, "fixture needs a skin");
            int[] jointEditIdsBefore = skin.JointIndices.Select(i => doc.Nodes[i].EditId).ToArray();
            int? skeletonEditIdBefore = skin.SkeletonRootIndex.HasValue ? doc.Nodes[skin.SkeletonRootIndex.Value].EditId : (int?)null;
            Dictionary<int, int> parentEditIds = doc.Nodes.ToDictionary(n => n.EditId, n => n.Parent?.EditId ?? -1);
            string targetsBefore = AnimationTargetSignatures(doc);
            int nodeCount = doc.Nodes.Count;

            List<int> reversed = doc.Nodes.Select(n => n.Id).Reverse().ToList();
            doc.ReorderNodes(reversed);

            AssertValid(doc, "after ReorderNodes");
            Assert.Equal(nodeCount, doc.Nodes.Count, "node count unchanged");
            Assert.True(skin.JointIndices.Select(i => doc.Nodes[i].EditId).SequenceEqual(jointEditIdsBefore),
                "skin joints follow their nodes");
            if (skeletonEditIdBefore.HasValue)
                Assert.Equal(skeletonEditIdBefore.Value, doc.Nodes[skin.SkeletonRootIndex.Value].EditId,
                    "skeleton root follows its node");
            foreach (GltfDocumentNode node in doc.Nodes)
                Assert.Equal(parentEditIds[node.EditId], node.Parent?.EditId ?? -1, "parent link kept after reorder");
            Assert.Equal(targetsBefore, AnimationTargetSignatures(doc), "animation targets follow their nodes");
            Assert.True(doc.SceneRoots.Count > 0 && doc.SceneRoots.All(n => n.Parent == null),
                "scene roots stay valid after reorder");

            byte[] saved = doc.ToGlbBytes();
            string path = Temp("phase1-reorder-nodes.glb");
            doc.SaveGlb(path);
            GltfDocument reloaded = GltfDocument.Load(path);
            AssertValid(reloaded, "reloaded reordered nodes");
            Assert.True(reloaded.ToGlbBytes().SequenceEqual(saved), "reordered document reloads and saves identically");
            Assert.True(reloaded.Nodes.Select(n => n.EditId).SequenceEqual(doc.Nodes.Select(n => n.EditId)),
                "node order and identities survive save and reload");
            GltfSkin reloadedSkin = reloaded.Model.Skins[0];
            Assert.True(reloadedSkin.JointIndices.Select(i => reloaded.Nodes[i].EditId).SequenceEqual(jointEditIdsBefore),
                "reloaded skin joints point at the same nodes");
            Assert.Equal(targetsBefore, AnimationTargetSignatures(reloaded), "reloaded animation targets point at the same nodes");
        }

        private static void ReorderLists()
        {
            // Materials and textures.
            GltfDocument ds = LoadShowcase();
            Assert.True(ds.Materials.Count > 1 && ds.Model.Textures.Count > 1, "showcase needs materials and textures");

            var materialTextureNamesBefore = new Dictionary<int, string>();
            foreach (GltfMaterial material in ds.Materials)
            {
                if (material.BaseColorTexture != null && material.BaseColorTexture.TextureIndex >= 0 &&
                    material.BaseColorTexture.TextureIndex < ds.Model.Textures.Count)
                    materialTextureNamesBefore[material.EditId] =
                        ds.Model.Textures[material.BaseColorTexture.TextureIndex].EditId.ToString();
            }
            Dictionary<GltfDocumentPrimitive, int> primitiveMaterialBefore = ds.Meshes
                .SelectMany(m => m.Primitives)
                .ToDictionary(p => p, p => p.MaterialIndex >= 0 && p.MaterialIndex < ds.Materials.Count
                    ? ds.Materials[p.MaterialIndex].EditId : -1);

            string pointerBefore = MaterialPointerSignatures(ds);
            List<int> reversedMaterials = Enumerable.Range(0, ds.Materials.Count).Reverse().ToList();
            ds.ReorderMaterials(reversedMaterials);
            AssertValid(ds, "after ReorderMaterials");

            foreach (GltfDocumentMesh reorderedMesh in ds.Meshes)
            {
                foreach (GltfDocumentPrimitive primitive in reorderedMesh.Primitives)
                {
                    int expected = primitiveMaterialBefore[primitive];
                    int actual = primitive.MaterialIndex >= 0 && primitive.MaterialIndex < ds.Materials.Count
                        ? ds.Materials[primitive.MaterialIndex].EditId : -1;
                    Assert.Equal(expected, actual, "primitive material follows its material after reorder");
                }
            }
            AssertMaterialTextures(ds, materialTextureNamesBefore, "after ReorderMaterials");
            Assert.Equal(pointerBefore, MaterialPointerSignatures(ds), "material animation pointers follow their materials");

            List<int> reversedTextures = Enumerable.Range(0, ds.Model.Textures.Count).Reverse().ToList();
            ds.ReorderTextures(reversedTextures);
            AssertValid(ds, "after ReorderTextures");
            AssertMaterialTextures(ds, materialTextureNamesBefore, "after ReorderTextures");

            string materialPath = Temp("phase1-reorder-materials-textures.glb");
            byte[] saved = ds.ToGlbBytes();
            ds.SaveGlb(materialPath);
            GltfDocument reloaded = GltfDocument.Load(materialPath);
            AssertValid(reloaded, "reloaded reordered materials and textures");
            Assert.True(reloaded.ToGlbBytes().SequenceEqual(saved), "reordered materials and textures reload and save identically");
            Assert.True(reloaded.Materials.Select(m => m.EditId).SequenceEqual(ds.Materials.Select(m => m.EditId)),
                "material order and identities survive reload");
            Assert.True(reloaded.Model.Textures.Select(t => t.EditId).SequenceEqual(ds.Model.Textures.Select(t => t.EditId)),
                "texture order and identities survive reload");
            Dictionary<int, string> materialTextureIds = materialTextureNamesBefore;
            AssertMaterialTextures(reloaded, materialTextureIds, "after reload");

            // Primitives: a fresh document with two primitives in one mesh.
            GltfDocument dp = GltfDocument.CreateNew("ReorderPrimitives");
            GltfDocumentNode root = dp.AddNode("Root");
            GltfDocumentMesh mesh = dp.AddMesh("TwoPrimitives");
            GltfMaterial matA = dp.AddMaterial("MatA");
            GltfMaterial matB = dp.AddMaterial("MatB");
            int materialA = matA.MaterialIndex;
            int materialB = matB.MaterialIndex;
            GltfVertex[] vertices = TriangleVertices(out int[] indices);
            GltfDocumentPrimitive p1 = dp.AddPrimitive(mesh.Id, CloneVertices(vertices), (int[])indices.Clone(), materialA);
            GltfDocumentPrimitive p2 = dp.AddPrimitive(mesh.Id, CloneVertices(vertices), (int[])indices.Clone(), materialB);
            dp.AttachMesh(root.Id, mesh.Id);
            dp.ReorderPrimitives(mesh.Id, new[] { p2.Id, p1.Id });
            AssertValid(dp, "after ReorderPrimitives");
            Assert.True(ReferenceEquals(mesh.Primitives[0], p2) && ReferenceEquals(mesh.Primitives[1], p1), "primitive order changed in the mesh");
            Assert.True(dp.Model.Meshes.Where(m => m.DocumentMeshId == mesh.Id)
                .Select(m => m.DocumentPrimitiveId).SequenceEqual(new[] { p2.Id, p1.Id }), "runtime view follows primitive order");
            string primPath = Temp("phase1-reorder-primitives.glb");
            dp.SaveGlb(primPath);
            GltfDocument reloadedPrim = GltfDocument.Load(primPath);
            AssertValid(reloadedPrim, "reloaded reordered primitives");
            GltfDocumentMesh reloadedMesh = reloadedPrim.Nodes.First(n => n.Name == "Root").Mesh;
            Assert.Equal(2, reloadedMesh.Primitives.Count, "reordered primitives reload");
            Assert.Equal(materialB, reloadedMesh.Primitives[0].MaterialIndex, "first reordered primitive keeps its material");
            Assert.Equal(materialA, reloadedMesh.Primitives[1].MaterialIndex, "second reordered primitive keeps its material");

            // Animation clips.
            GltfDocument da = LoadRig();
            Assert.True(da.Model.Animations.Count > 1, "fixture needs at least two clips");
            List<int> animationEditIdsBefore = da.Model.Animations.Select(a => a.EditId).ToList();
            List<int> reversedAnimations = Enumerable.Range(0, da.Model.Animations.Count).Reverse().ToList();
            da.ReorderAnimations(reversedAnimations);
            AssertValid(da, "after ReorderAnimations");
            Assert.True(da.Model.Animations.Select(a => a.EditId).SequenceEqual(animationEditIdsBefore.AsEnumerable().Reverse()),
                "animation order changed and identities stay attached");
            string animPath = Temp("phase1-reorder-animations.glb");
            da.SaveGlb(animPath);
            GltfDocument reloadedAnim = GltfDocument.Load(animPath);
            AssertValid(reloadedAnim, "reloaded reordered animations");
            Assert.True(reloadedAnim.Model.Animations.Select(a => a.EditId).SequenceEqual(da.Model.Animations.Select(a => a.EditId)),
                "reordered animation identities survive reload");
            Assert.True(reloadedAnim.Model.Animations.Select(a => a.Name).SequenceEqual(da.Model.Animations.Select(a => a.Name)),
                "reordered animation names survive reload");
        }

        private static string MaterialPointerSignatures(GltfDocument doc)
        {
            var parts = new List<string>();
            foreach (GltfAnimation animation in doc.Model.Animations)
            {
                foreach (GltfAnimationChannel channel in animation.Channels)
                {
                    if (channel.Pointer != null && channel.PointerMaterial >= 0 && channel.PointerMaterial < doc.Materials.Count)
                        parts.Add(animation.Name + ":material@" + doc.Materials[channel.PointerMaterial].EditId);
                }
            }
            return string.Join("|", parts);
        }

        private static void AssertMaterialTextures(GltfDocument doc, Dictionary<int, string> textureIdsByMaterialEditId, string label)
        {
            foreach (GltfMaterial material in doc.Materials)
            {
                if (!textureIdsByMaterialEditId.TryGetValue(material.EditId, out string expected)) continue;
                Assert.NotNull(material.BaseColorTexture, label + ": base color texture reference kept");
                int textureIndex = material.BaseColorTexture.TextureIndex;
                Assert.True(textureIndex >= 0 && textureIndex < doc.Model.Textures.Count, label + ": texture index in range");
                Assert.Equal(expected, doc.Model.Textures[textureIndex].EditId.ToString(), label + ": material points at the same texture");
            }
        }

        private static GltfVertex[] TriangleVertices(out int[] indices)
        {
            indices = new[] { 0, 1, 2 };
            return new[]
            {
                new GltfVertex { Position = new Vector3(0f, 0f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One },
                new GltfVertex { Position = new Vector3(1f, 0f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One },
                new GltfVertex { Position = new Vector3(0f, 1f, 0f), Normal = Vector3.UnitZ, Color = Vector4.One }
            };
        }

        private static GltfVertex[] CloneVertices(GltfVertex[] source) => (GltfVertex[])source.Clone();

        // ---- Runtime sync contract -----------------------------------------------------------

        private static bool IsAncestorOf(GltfDocumentNode candidate, GltfDocumentNode node)
        {
            for (GltfDocumentNode walk = node?.Parent; walk != null; walk = walk.Parent)
                if (ReferenceEquals(walk, candidate)) return true;
            return false;
        }

        private static void RuntimeSyncContract()
        {
            GltfDocument doc = LoadRig();
            var loader = new GLTFLoader(null);
            RuntimeModel model = loader.LoadCpu(doc);
            Assert.True(model.IsBoundToDocument(doc), "LoadCpu(document) binds the model to the document");
            RuntimeDocumentSyncResult initial = model.CheckDocumentSync(doc);
            Assert.True(initial.CanUpdateInPlace, "a fresh model syncs in place: " + string.Join("; ", initial.ReloadReasons));

            // Node transform edit: in place.
            GltfDocumentNode tip = doc.Nodes.First(n => n.Name == "TipJoint");
            tip.Node.Translation = new Vector3(0f, 2f, 0f);
            tip.Node.UpdateLocalTransform();
            doc.Refresh();
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "node transform edit can be applied in place");
            model.UpdateDocumentNode(doc, tip.Id);
            Assert.Close(2f, model.Nodes[tip.Node.Index].Translation.Y, 1e-4f, "UpdateDocumentNode applied the transform");

            // Geometry edit: in place.
            GltfDocumentNode meshNode = doc.Nodes.First(n => n.Mesh != null && n.Mesh.Primitives.Count > 0);
            GltfDocumentPrimitive primitive = meshNode.Mesh.Primitives[0];
            Vector3 editedPosition = primitive.Vertices[0].Position + new Vector3(0.1f, 0f, 0f);
            GltfVertex[] editedVertices = (GltfVertex[])primitive.Vertices.Clone();
            editedVertices[0].Position = editedPosition;
            primitive.Vertices = editedVertices;
            primitive.MarkEdited();
            doc.Refresh();
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "geometry edit can be applied in place");
            model.UpdatePrimitive(doc, primitive.Mesh.Id, primitive.Id);
            RuntimeMesh runtimeMesh = model.MeshesForDocument(primitive.Mesh.Id, primitive.Id, meshNode.Id).FirstOrDefault();
            Assert.NotNull(runtimeMesh, "runtime mesh for the edited primitive exists");
            Assert.Close(editedPosition.X, runtimeMesh.Vertices[0].Position.X, 1e-4f, "UpdatePrimitive applied the geometry edit");

            // Material value edit: in place.
            GltfMaterial material = doc.Materials[primitive.MaterialIndex];
            material.BaseColorFactor = new Vector4(0.9f, 0.2f, 0.1f, 1f);
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "material value edit can be applied in place");

            // Animation clip list edit: in place.
            GltfAnimation extraClip = doc.AddAnimation("TempClip");
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "animation list edit can be applied in place");
            model.UpdateAnimations(doc);
            Assert.Equal(doc.Model.Animations.Count, model.Animations.Count, "UpdateAnimations rebuilds the clip list");
            Assert.True(doc.RemoveAnimation(extraClip), "remove the temporary clip");
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "animation removal can be applied in place");

            // Node added: reload.
            GltfDocumentNode added = doc.AddNode("SyncExtraNode");
            RuntimeDocumentSyncResult addedResult = model.CheckDocumentSync(doc);
            Assert.True(addedResult.NeedsReload, "an added node requires a reload");
            Assert.True(addedResult.ReloadReasons.Any(r => r.Contains("Node count")),
                "reason names the node count: " + string.Join("; ", addedResult.ReloadReasons));
            doc.RemoveNode(added.Id);
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "removing the extra node restores the bound state");

            // Node duplicate: reload.
            GltfDocumentNode leaf = doc.Nodes.FirstOrDefault(n =>
                n.Children.Count == 0 &&
                doc.Model.Skins.All(s => s.JointIndices == null || !s.JointIndices.Contains(n.Index)));
            Assert.NotNull(leaf, "fixture needs a non-joint leaf node");
            GltfDocumentNode duplicate = doc.DuplicateNode(leaf.Id);
            Assert.True(model.CheckDocumentSync(doc).NeedsReload, "a duplicated node requires a reload");
            doc.RemoveNode(duplicate.Id);
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "removing the duplicate restores the bound state");

            // Reparent: reload, and moving back restores the bound state.
            GltfDocumentNode child = doc.Nodes.FirstOrDefault(n => n.Parent != null);
            if (child != null)
            {
                GltfDocumentNode oldParent = child.Parent;
                GltfDocumentNode newParent = doc.Nodes.FirstOrDefault(n =>
                    !ReferenceEquals(n, child) && !ReferenceEquals(n, oldParent) && !IsAncestorOf(child, n));
                if (newParent != null)
                {
                    doc.SetParent(child.Id, newParent.Id, preserveWorldTransform: false);
                    RuntimeDocumentSyncResult reparent = model.CheckDocumentSync(doc);
                    Assert.True(reparent.NeedsReload, "a reparented node requires a reload");
                    Assert.True(reparent.ReloadReasons.Any(r => r.Contains("reparented")),
                        "reason names the reparent: " + string.Join("; ", reparent.ReloadReasons));
                    doc.SetParent(child.Id, oldParent.Id, preserveWorldTransform: false);
                    Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "moving the node back restores the bound state");
                }
            }

            // Skin definition change: reload.
            GltfSkin skin = doc.Model.Skins.First();
            int originalJoint = skin.JointIndices[0];
            int otherNode = doc.Nodes.First(n => n.Index != originalJoint).Index;
            skin.JointIndices[0] = otherNode;
            RuntimeDocumentSyncResult skinResult = model.CheckDocumentSync(doc);
            Assert.True(skinResult.NeedsReload, "a skin joint change requires a reload");
            Assert.True(skinResult.ReloadReasons.Any(r => r.Contains("skin")),
                "reason names the skin: " + string.Join("; ", skinResult.ReloadReasons));
            skin.JointIndices[0] = originalJoint;
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "restoring the skin restores the bound state");

            // Skin inverse bind matrix value change with the same count: reload.
            int skinIndex = doc.Model.Skins.IndexOf(skin);
            Matrix4x4[] originalMatrices = skin.InverseBindMatrices.ToArray();
            Matrix4x4 movedMatrix = Matrix4x4.CreateTranslation(0f, -3f, 0f);
            doc.SetSkinInverseBindMatrices(skinIndex,
                new[] { movedMatrix }.Concat(originalMatrices.Skip(1)).ToArray());
            RuntimeDocumentSyncResult matrixResult = model.CheckDocumentSync(doc);
            Assert.True(matrixResult.NeedsReload, "a skin bind matrix value change requires a reload");
            Assert.True(matrixResult.ReloadReasons.Any(r => r.Contains("skin")),
                "reason names the bind matrix change: " + string.Join("; ", matrixResult.ReloadReasons));
            doc.SetSkinInverseBindMatrices(skinIndex, originalMatrices);
            Assert.True(!model.CheckDocumentSync(doc).NeedsReload, "restoring the bind matrices restores the bound state");

            // Material assignment change: reload.
            GltfDocument dm = LoadRig();
            int secondMaterial = dm.DuplicateMaterial(0, "SecondMaterial");
            RuntimeModel materialModel = new GLTFLoader(null).LoadCpu(dm);
            Assert.True(!materialModel.CheckDocumentSync(dm).NeedsReload, "model bound after adding the second material");
            GltfDocumentPrimitive prim = dm.Nodes.First(n => n.Mesh != null).Mesh.Primitives[0];
            int targetMaterial = prim.MaterialIndex == secondMaterial ? 0 : secondMaterial;
            dm.AssignMaterial(prim.Id, targetMaterial);
            RuntimeDocumentSyncResult assignment = materialModel.CheckDocumentSync(dm);
            Assert.True(assignment.NeedsReload, "a material assignment change requires a reload");
            Assert.True(assignment.ReloadReasons.Any(r => r.Contains("material assignment")),
                "reason names the material assignment: " + string.Join("; ", assignment.ReloadReasons));

            // Light value and node link change: reload.
            GltfDocument lightDoc = LoadShowcase();
            RuntimeModel lightModel = new GLTFLoader(null).LoadCpu(lightDoc);
            Assert.True(lightModel.CheckDocumentSync(lightDoc).CanUpdateInPlace, "showcase binds for light sync");
            GltfLight light = lightDoc.Model.Lights.First();
            int lightIndex = lightDoc.Model.Lights.IndexOf(light);
            float originalIntensity = light.Intensity;
            light.Intensity = originalIntensity + 0.5f;
            RuntimeDocumentSyncResult lightValue = lightModel.CheckDocumentSync(lightDoc);
            Assert.True(lightValue.NeedsReload, "a light value change requires a reload");
            Assert.True(lightValue.ReloadReasons.Any(r => r.Contains("light")),
                "reason names the light value change: " + string.Join("; ", lightValue.ReloadReasons));
            light.Intensity = originalIntensity;
            Assert.True(!lightModel.CheckDocumentSync(lightDoc).NeedsReload, "restoring the light value restores the bound state");

            int originalLightNode = light.NodeIndex;
            GltfDocumentNode freeNode = lightDoc.Nodes.First(n =>
                lightDoc.Model.Lights.All(l => l.NodeIndex != n.Index));
            lightDoc.SetLightNode(lightIndex, freeNode.Id);
            RuntimeDocumentSyncResult lightNode = lightModel.CheckDocumentSync(lightDoc);
            Assert.True(lightNode.NeedsReload, "a light node link change requires a reload");
            Assert.True(lightNode.ReloadReasons.Any(r => r.Contains("light")),
                "reason names the light node change: " + string.Join("; ", lightNode.ReloadReasons));
            lightDoc.SetLightNode(lightIndex, lightDoc.Nodes[originalLightNode].Id);
            Assert.True(!lightModel.CheckDocumentSync(lightDoc).NeedsReload, "restoring the light node restores the bound state");
        }
    }
}
