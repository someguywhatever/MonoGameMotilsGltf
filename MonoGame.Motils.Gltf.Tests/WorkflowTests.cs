using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using MonoGame.Motils.Gltf.Core;

namespace MonoGame.Motils.Gltf.Tests
{
    // Combined edit/save/reload proof: load one GLB, make two independent copies, edit
    // geometry, node transform, material and morph weights in one copy, then check the
    // original and the other copy stay intact after saving and reloading the edited copy.
    // The RigSkinTest fixture carries a skin, a morph target, two clips and shared nodes.
    internal static class WorkflowTests
    {
        private const string Fixture = "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb";
        private const float Tol = 1e-4f;

        public static void RunAll(string root, string tempDir)
        {
            Console.WriteLine();
            Console.WriteLine("Combined edit and save workflow tests (CPU only, no GPU):");
            Harness.Run("Workflow_CopyEditSaveReload_IsolatesOriginalAndCopies",
                () => CopyEditSaveReload(root, tempDir));
        }

        private static void AssertValid(GltfDocument doc, string label)
        {
            IReadOnlyList<GltfValidationIssue> issues = doc.Validate();
            Assert.True(issues.Count == 0, $"{label}: validation issues:\n      " +
                string.Join("\n      ", issues));
        }

        private static void CopyEditSaveReload(string root, string tempDir)
        {
            string fixturePath = Path.Combine(root, Fixture);
            byte[] originalBytes = File.ReadAllBytes(fixturePath);
            Directory.CreateDirectory(tempDir);

            GltfDocument original = GltfDocument.Load(fixturePath);
            Assert.True(original.ToGlbBytes().SequenceEqual(originalBytes),
                "unedited loaded document keeps the original bytes");

            // Two copies from the one loaded document.
            GltfDocument copyA = original.Copy("EditedCopy");
            GltfDocument copyB = original.Copy("SecondCopy");
            Assert.True(!ReferenceEquals(original, copyA) && !ReferenceEquals(copyA, copyB),
                "copies are separate documents");
            Assert.True(copyA.ToGlbBytes().SequenceEqual(originalBytes),
                "untouched copy A keeps the original bytes");
            Assert.True(copyB.ToGlbBytes().SequenceEqual(originalBytes),
                "untouched copy B keeps the original bytes");

            GltfDocumentPrimitive originalPrim = original.Nodes.First(n => n.Name == "RigMesh")
                .Mesh.Primitives[0];
            Assert.True(originalPrim.HasSkinAttributes, "fixture primitive has skin attributes");
            Assert.True(originalPrim.HasMorphTargets, "fixture primitive has a morph target");
            Assert.Equal(2, original.Model.Animations.Count, "fixture has two clips");
            Assert.Equal(1, original.Model.Skins.Count, "fixture has one skin");

            Vector3 originalVertex = originalPrim.Vertices[0].Position;
            Vector4 originalColor = original.Materials[originalPrim.MaterialIndex].BaseColorFactor;
            Vector3 originalTip = original.Nodes.First(n => n.Name == "TipJoint").Node.Translation;
            int originalNodeCount = original.Nodes.Count;

            GltfDocumentNode copyAMeshNode = copyA.Nodes.First(n => n.Name == "RigMesh");
            GltfDocumentPrimitive copyAPrim = copyAMeshNode.Mesh.Primitives[0];
            GltfDocumentNode copyATip = copyA.Nodes.First(n => n.Name == "TipJoint");
            Assert.True(!ReferenceEquals(originalPrim, copyAPrim) &&
                        !ReferenceEquals(originalPrim.Vertices, copyAPrim.Vertices),
                "copy geometry is independent from the original");

            // Edit geometry in copy A.
            Vector3 moved = originalVertex + new Vector3(0.25f, 0f, 0f);
            copyAPrim.Vertices[0].Position = moved;
            copyAPrim.MarkEdited();

            // Add a second node instance that shares the same skinned mesh.
            GltfDocumentNode extraNode = copyA.AddNode("RigMesh2");
            copyA.AttachMesh(extraNode.Id, copyAMeshNode.Mesh.Id);
            extraNode.Node.SkinIndex = copyAMeshNode.Node.SkinIndex;
            copyAMeshNode.MorphWeights = new[] { 0f };
            extraNode.MorphWeights = new[] { 1f };

            // Edit a joint node transform and one material property in copy A.
            copyATip.Node.Translation = new Vector3(0f, 2f, 0f);
            copyATip.Node.UpdateLocalTransform();
            GltfMaterial copyAMaterial = copyA.Materials[copyAPrim.MaterialIndex];
            copyAMaterial.BaseColorFactor = new Vector4(0.9f, 0.15f, 0.1f, 1f);
            copyAMaterial.AlphaMode = "BLEND";
            copyA.Refresh();
            AssertValid(copyA, "copy A after edits");

            // Original and copy B must not see any of copy A's edits.
            Assert.True(originalPrim.Vertices[0].Position == originalVertex,
                "original vertex stays untouched after copy A edit");
            Assert.True(copyB.Nodes.First(n => n.Name == "RigMesh").Mesh.Primitives[0]
                    .Vertices[0].Position == originalVertex,
                "copy B vertex stays untouched after copy A edit");
            Assert.True(original.Materials[originalPrim.MaterialIndex].BaseColorFactor == originalColor &&
                        copyB.Materials[originalPrim.MaterialIndex].BaseColorFactor == originalColor,
                "original and copy B material stay untouched");
            Assert.True(original.Nodes.First(n => n.Name == "TipJoint").Node.Translation == originalTip &&
                        copyB.Nodes.First(n => n.Name == "TipJoint").Node.Translation == originalTip,
                "original and copy B joint stay untouched");
            Assert.Equal(originalNodeCount, original.Nodes.Count, "original node count stays");
            Assert.Equal(originalNodeCount, copyB.Nodes.Count, "copy B node count stays");
            Assert.Equal(originalNodeCount + 1, copyA.Nodes.Count, "copy A has the added node");

            // Save the edited copy as a new GLB and reload it.
            string savedPath = Path.Combine(tempDir, "workflow-rig-edited.glb");
            copyA.SaveGlb(savedPath);
            byte[] savedBytes = File.ReadAllBytes(savedPath);
            Assert.True(!savedBytes.SequenceEqual(originalBytes), "edited copy saved as a new GLB");
            Assert.True(File.ReadAllBytes(fixturePath).SequenceEqual(originalBytes),
                "source GLB file stays untouched on disk");

            GltfDocument reloaded = GltfDocument.Load(savedPath);
            AssertValid(reloaded, "reloaded edited copy");
            Assert.Equal(originalNodeCount + 1, reloaded.Nodes.Count, "node count survived reload");
            Assert.Equal(2, reloaded.Model.Animations.Count, "two clips survived reload");
            Assert.Equal(1, reloaded.Model.Skins.Count, "skin survived reload");

            GltfDocumentNode[] reloadedMeshNodes = reloaded.Nodes
                .Where(n => n.Mesh != null)
                .OrderBy(n => n.Name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(2, reloadedMeshNodes.Length, "two node instances survived reload");
            Assert.Equal(1, reloadedMeshNodes.Select(n => n.Mesh.Id).Distinct().Count(),
                "two nodes share one mesh after reload");
            Assert.True(reloadedMeshNodes.All(n => n.Node.SkinIndex == 0),
                "both node instances keep the skin after reload");

            GltfDocumentPrimitive reloadedPrim = reloaded.Nodes.First(n => n.Name == "RigMesh")
                .Mesh.Primitives[0];
            Assert.Close(moved.X, reloadedPrim.Vertices[0].Position.X, Tol,
                "edited vertex position survived reload");
            Assert.True(reloadedPrim.HasSkinAttributes, "skin attributes survived geometry edit save");
            Assert.True(reloadedPrim.HasMorphTargets && reloadedPrim.MorphTargets.Count == 1,
                "morph target survived geometry edit save");
            Assert.Close(0.4f, reloadedPrim.MorphTargets[0].Positions[5].Z, Tol,
                "morph delta survived save");

            GltfDocumentNode reloadedTip = reloaded.Nodes.First(n => n.Name == "TipJoint");
            Assert.Close(2f, reloadedTip.Node.Translation.Y, Tol, "joint translation survived reload");
            GltfDocumentNode reloadedExtra = reloaded.Nodes.First(n => n.Name == "RigMesh2");
            Assert.NotNull(reloadedExtra.MorphWeights, "added node keeps morph weights after reload");
            Assert.Close(1f, reloadedExtra.MorphWeights[0], Tol,
                "added node morph weight survived reload");

            GltfMaterial reloadedMaterial = reloaded.Materials[reloadedPrim.MaterialIndex];
            Assert.Close(0.9f, reloadedMaterial.BaseColorFactor.X, Tol,
                "edited material base color survived reload");
            Assert.Equal("BLEND", reloadedMaterial.AlphaMode, "edited alpha mode survived reload");

            // The original and copy B still save byte-identical to the source.
            string originalOut = Path.Combine(tempDir, "workflow-rig-original.glb");
            original.SaveGlb(originalOut);
            Assert.True(File.ReadAllBytes(originalOut).SequenceEqual(originalBytes),
                "original saved to a new path keeps the source bytes");
            Assert.True(copyB.ToGlbBytes().SequenceEqual(originalBytes),
                "copy B still saves byte-identical to the source");
            Assert.True(copyA.ToGlbBytes().SequenceEqual(savedBytes),
                "copy A still saves byte-identical to its new file");
            Assert.True(reloaded.ToGlbBytes().SequenceEqual(savedBytes),
                "reloaded edited copy saves identical bytes");
        }
    }
}
