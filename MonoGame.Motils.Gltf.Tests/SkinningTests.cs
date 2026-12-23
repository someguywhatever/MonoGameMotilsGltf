using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.Runtime;
using SysNum = System.Numerics;

namespace MonoGame.Motils.Gltf.Tests
{
    // Rig and skin fixture tests. They load the ModelLab-generated RigSkinTest.glb on CPU
    // only: no GraphicsDevice is made; GLTFLoader.LoadCpu builds the Runtime model.
    internal static class SkinningTests
    {
        private const string Fixture = "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb";
        private const float Tol = 1e-4f;

        public static void RunAll(string root)
        {
            Console.WriteLine();
            Console.WriteLine("Rig and skin fixture tests (CPU only, no GPU):");

            Harness.Run("Skin_Fixture_CoreLoadsRigAndSkin", () => CoreLoadsRigAndSkin(root));
            Harness.Run("Skin_Fixture_RuntimeLoadsBonesAndSkinnedTechnique", () => RuntimeLoadsBones(root));
            Harness.Run("Skin_JointTranslation_UpdatesBonesAndBounds", () => JointTranslationUpdates(root));
            Harness.Run("Skin_JointRotation_BlendsWeightsAcrossVertices", () => JointRotationBlends(root));
            Harness.Run("Skin_DocumentJointUpdate_ReachesRuntimeSkinning", () => DocumentJointUpdate(root));
            Harness.Run("Skin_Animation_BendDrivesJointsAndSkinning", () => AnimationBendDrivesSkinning(root));
            Harness.Run("Skin_Picking_UsesSkinnedPositionsAndActorWorld", () => PickingUsesSkinning(root));
            Harness.Run("Skin_Picking_PosedJointMovesHitArea", () => PickingPosedJoint(root));
            Harness.Run("Skin_ThreeModels_IndependentClipsAndPoses", () => ThreeModelsIndependent(root));
        }

        private static string FixturePath(string root) => Path.Combine(root, Fixture);

        private static GltfModel LoadCore(string root) => new GltfLoader().Load(FixturePath(root));

        private static RuntimeModel LoadRuntime(GltfModel core) => new GLTFLoader(null).LoadCpu(core);

        private static RuntimeMesh SingleMesh(RuntimeModel model)
        {
            Assert.Equal(1, model.Meshes.Count, "fixture has one runtime mesh");
            return model.Meshes[0];
        }

        private static void CoreLoadsRigAndSkin(string root)
        {
            GltfModel core = LoadCore(root);
            Assert.Equal(1, core.Skins.Count, "one skin");
            GltfSkin skin = core.Skins[0];
            Assert.Equal("RigSkin", skin.Name, "skin name");
            Assert.Equal(2, skin.JointIndices.Count, "two joints");

            GltfNode jointRoot = core.Nodes[skin.JointIndices[0]];
            GltfNode tipJoint = core.Nodes[skin.JointIndices[1]];
            Assert.Equal("JointRoot", jointRoot.Name, "first joint name");
            Assert.Equal("TipJoint", tipJoint.Name, "second joint name");
            Assert.True(jointRoot.IsJoint && tipJoint.IsJoint, "both joint nodes are marked as joints");
            Assert.True(jointRoot.Children.Contains(tipJoint.Index), "TipJoint is a child of JointRoot");
            Assert.Equal(jointRoot.Index, tipJoint.ParentIndex, "TipJoint parent index");
            Assert.Close(1f, tipJoint.Translation.Y, Tol, "TipJoint rest at y=1");
            Assert.Equal(jointRoot.Index, skin.SkeletonRootIndex ?? -1, "skeleton root index");

            Assert.Equal(2, skin.InverseBindMatrices.Count, "two inverse bind matrices");
            SysNum.Matrix4x4 bindRoot = skin.InverseBindMatrices[0];
            SysNum.Matrix4x4 bindTip = skin.InverseBindMatrices[1];
            Assert.Close(0f, bindRoot.M42, Tol, "JointRoot inverse bind translation Y");
            Assert.Close(-1f, bindTip.M42, Tol, "TipJoint inverse bind translation Y");

            GltfMesh mesh = core.Meshes.SingleOrDefault(m => m.SkinIndex == 0);
            Assert.NotNull(mesh, "one mesh entry uses the skin");
            Assert.Equal("RigPanel", mesh.Name, "mesh name");
            Assert.True(mesh.HasSkinAttributes, "mesh reports skin attributes");
            Assert.Equal(6, mesh.Vertices.Length, "six panel vertices");
            Assert.Equal(12, mesh.Indices.Length, "four panel triangles");

            GltfNode meshNode = core.Nodes[mesh.SourceNodeIndex];
            Assert.NotNull(meshNode, "mesh entry names its node");
            Assert.Equal(0, meshNode.SkinIndex ?? -1, "mesh node carries skin index 0");
            Assert.Close(2f, meshNode.Translation.X, Tol, "mesh node has an offset that skinning must ignore");

            Assert.Close(1f, mesh.Vertices[0].BlendWeights.X, Tol, "bottom row weight on joint 0");
            Assert.Close(0f, mesh.Vertices[0].BlendIndices.X, Tol, "bottom row index joint 0");
            Assert.Close(0.5f, mesh.Vertices[2].BlendWeights.X, Tol, "middle row weight on joint 0");
            Assert.Close(0.5f, mesh.Vertices[2].BlendWeights.Y, Tol, "middle row weight on joint 1");
            Assert.Close(0f, mesh.Vertices[2].BlendIndices.X, Tol, "middle row first joint index");
            Assert.Close(1f, mesh.Vertices[2].BlendIndices.Y, Tol, "middle row second joint index");
            Assert.Close(1f, mesh.Vertices[4].BlendWeights.X, Tol, "top row weight on joint 1");
            Assert.Close(1f, mesh.Vertices[4].BlendIndices.X, Tol, "top row index joint 1");

            Assert.Equal(2, core.Animations.Count, "two clips");
            Assert.Equal("Bend", core.Animations[0].Name, "first clip name");
            Assert.Equal("Lift", core.Animations[1].Name, "second clip name");
        }

        private static void RuntimeLoadsBones(string root)
        {
            GltfModel core = LoadCore(root);
            RuntimeModel model = LoadRuntime(core);

            Assert.Equal(1, model.Skins.Count, "runtime has one skin");
            RuntimeSkin skin = model.Skins[0];
            Assert.Equal(2, skin.Joints.Count, "runtime skin has two joints");
            Assert.Equal("JointRoot", skin.Joints[0].Name, "runtime joint 0 name");
            Assert.Equal("TipJoint", skin.Joints[1].Name, "runtime joint 1 name");
            Assert.True(skin.Joints[0].IsJoint && skin.Joints[1].IsJoint, "runtime joints are marked");

            RuntimeMesh mesh = SingleMesh(model);
            Assert.Equal(2, mesh.Bones.Count, "mesh has two bones");
            Assert.True(mesh.IsSkinned, "mesh takes the skinned technique path");
            Assert.True((mesh.TechniqueName ?? string.Empty).StartsWith("Skinned"),
                "technique name starts with Skinned");
            Assert.Equal(skin.JointIndices[0], mesh.Bones[0].NodeIndex, "bone 0 node index");
            Assert.Equal(skin.JointIndices[1], mesh.Bones[1].NodeIndex, "bone 1 node index");
            Assert.Close(-1f, mesh.Bones[1].InverseBindMatrix.M42, Tol, "bone 1 inverse bind translation Y");
            Assert.Close(0f, mesh.BoneMatrices[0].M42, Tol, "rest bone 0 matrix is identity at the joint");
            Assert.Close(0f, mesh.BoneMatrices[1].M42, Tol, "rest bone 1 matrix cancels the bind pose");

            ModelBounds.Result bounds = ModelBounds.Compute(model);
            Assert.Close(-0.5f, bounds.Box.Min.X, Tol, "rest skinned bounds min X ignores mesh node offset");
            Assert.Close(0.5f, bounds.Box.Max.X, Tol, "rest skinned bounds max X");
            Assert.Close(0f, bounds.Box.Min.Y, Tol, "rest skinned bounds min Y");
            Assert.Close(2f, bounds.Box.Max.Y, Tol, "rest skinned bounds max Y");

            Vector3 top = ModelBounds.SkinVertex(mesh, mesh.Vertices[5]);
            Assert.Close(0.5f, top.X, Tol, "rest top vertex X");
            Assert.Close(2f, top.Y, Tol, "rest top vertex Y");
            Vector3 bottom = ModelBounds.SkinVertex(mesh, mesh.Vertices[1]);
            Assert.Close(0f, bottom.Y, Tol, "rest bottom vertex stays at y=0");
        }

        private static void JointTranslationUpdates(string root)
        {
            RuntimeModel model = LoadRuntime(LoadCore(root));
            RuntimeMesh mesh = SingleMesh(model);
            int tipIndex = model.Skins[0].JointIndices[1];

            model.Nodes[tipIndex].Translation = new Vector3(0f, 2f, 0f);
            model.UpdateWorldTransforms();

            Assert.Close(2f, model.Nodes[tipIndex].WorldTransform.Translation.Y, Tol, "tip joint world Y moves to 2");
            Assert.Close(1f, mesh.BoneMatrices[1].M42, Tol, "tip bone matrix moves up one unit");

            Vector3 top = ModelBounds.SkinVertex(mesh, mesh.Vertices[5]);
            Assert.Close(0.5f, top.X, Tol, "top vertex X stays");
            Assert.Close(3f, top.Y, Tol, "top vertex follows the tip joint to y=3");

            Vector3 bottom = ModelBounds.SkinVertex(mesh, mesh.Vertices[1]);
            Assert.Close(0f, bottom.Y, Tol, "bottom vertex stays on joint 0 at y=0");

            Vector3 middle = ModelBounds.SkinVertex(mesh, mesh.Vertices[3]);
            Assert.Close(0.5f, middle.X, Tol, "middle vertex X stays");
            Assert.Close(1.5f, middle.Y, Tol, "middle vertex blends rest and moved joint");

            ModelBounds.Result bounds = ModelBounds.Compute(model);
            Assert.Close(0f, bounds.Box.Min.Y, Tol, "posed bounds min Y stays at 0");
            Assert.Close(3f, bounds.Box.Max.Y, Tol, "posed bounds max Y reaches 3");
        }

        private static void JointRotationBlends(string root)
        {
            RuntimeModel model = LoadRuntime(LoadCore(root));
            RuntimeMesh mesh = SingleMesh(model);
            int tipIndex = model.Skins[0].JointIndices[1];
            float angle = MathF.PI / 2f;

            model.Nodes[tipIndex].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
            model.UpdateWorldTransforms();

            Matrix expectedBone = Matrix.CreateTranslation(0f, -1f, 0f) *
                                  Matrix.CreateRotationZ(angle) *
                                  Matrix.CreateTranslation(0f, 1f, 0f);
            Assert.Close(expectedBone.M11, mesh.BoneMatrices[1].M11, Tol, "tip bone rotation cos");
            Assert.Close(expectedBone.M12, mesh.BoneMatrices[1].M12, Tol, "tip bone rotation sin");

            Vector3 topRest = new Vector3(-0.5f, 2f, 0f);
            Vector3 topExpected = Vector3.Transform(topRest, expectedBone);
            Vector3 top = ModelBounds.SkinVertex(mesh, mesh.Vertices[4]);
            Assert.Close(topExpected.X, top.X, Tol, "top vertex follows rotated bone X");
            Assert.Close(topExpected.Y, top.Y, Tol, "top vertex follows rotated bone Y");
            Assert.Close(topExpected.Z, top.Z, Tol, "top vertex follows rotated bone Z");

            Vector3 midRest = new Vector3(-0.5f, 1f, 0f);
            Vector3 midExpected = (midRest + Vector3.Transform(midRest, expectedBone)) * 0.5f;
            Vector3 middle = ModelBounds.SkinVertex(mesh, mesh.Vertices[2]);
            Assert.Close(midExpected.X, middle.X, Tol, "middle vertex blend X");
            Assert.Close(midExpected.Y, middle.Y, Tol, "middle vertex blend Y");
            Assert.Close(midExpected.Z, middle.Z, Tol, "middle vertex blend Z");

            Vector3 bottom = ModelBounds.SkinVertex(mesh, mesh.Vertices[0]);
            Assert.Close(-0.5f, bottom.X, Tol, "bottom vertex X does not move");
            Assert.Close(0f, bottom.Y, Tol, "bottom vertex Y does not move");

            ModelBounds.Result bounds = ModelBounds.Compute(model);
            Assert.True(bounds.Box.Min.X < -0.9f, "rotated top pulls the skinned bounds left");
        }

        private static void DocumentJointUpdate(string root)
        {
            GltfDocument document = GltfDocument.Load(FixturePath(root));
            RuntimeModel model = LoadRuntime(document.Model);
            RuntimeMesh mesh = SingleMesh(model);

            GltfDocumentNode tipNode = document.Nodes.FirstOrDefault(n => n.Name == "TipJoint");
            Assert.NotNull(tipNode, "document has the TipJoint node");
            tipNode.Node.Translation = new SysNum.Vector3(0f, 2f, 0f);
            tipNode.Node.UpdateLocalTransform();

            model.UpdateDocumentNode(document, tipNode.Id);

            RuntimeNode tip = model.Nodes[tipNode.Node.Index];
            Assert.Equal("TipJoint", tip.Name, "runtime node matched by document index");
            Assert.Close(2f, tip.Translation.Y, Tol, "document joint translation copied");
            Assert.Close(1f, mesh.BoneMatrices[1].M42, Tol, "bone matrix follows the document joint edit");
            Vector3 top = ModelBounds.SkinVertex(mesh, mesh.Vertices[5]);
            Assert.Close(3f, top.Y, Tol, "skinned top vertex moved after the document joint update");
        }

        private static void AnimationBendDrivesSkinning(string root)
        {
            GltfModel core = LoadCore(root);
            RuntimeModel model = LoadRuntime(core);
            RuntimeMesh mesh = SingleMesh(model);
            int tipIndex = core.Skins[0].JointIndices[1];

            Assert.Equal(2, model.Animations.Count, "runtime has two clips");
            Assert.Equal("Bend", model.AnimationName(0), "runtime first clip name");
            Assert.Equal("Lift", model.AnimationName(1), "runtime second clip name");

            model.SelectAnimation(0);
            Vector3 restTop = ModelBounds.SkinVertex(mesh, mesh.Vertices[5]);
            Assert.Close(2f, restTop.Y, 1e-3f, "frame 0 keeps the rest pose");

            model.SeekAnimation(0.5f);
            Assert.Close(0.5f, model.AnimationTime, 1e-3f, "seek time applied");
            Vector3 posedTop = ModelBounds.SkinVertex(mesh, mesh.Vertices[5]);
            Assert.True(Vector3.Distance(restTop, posedTop) > 0.2f, "clip midpoint moves the top vertices");
            Assert.True(MathF.Abs(model.Nodes[tipIndex].Rotation.Z) > 0.1f, "clip writes the tip joint rotation");

            GltfPose pose = core.Animations[0].Sample(0.5f, true);
            GltfPoseEntry rotationEntry = pose.Entries.FirstOrDefault(e =>
                e.NodeIndex == tipIndex && e.Path == "rotation");
            Assert.NotNull(rotationEntry, "core sample has the tip joint rotation");

            SysNum.Matrix4x4 bone = core.Skins[0].InverseBindMatrices[1] *
                                    SysNum.Matrix4x4.CreateFromQuaternion(rotationEntry.Rotation) *
                                    SysNum.Matrix4x4.CreateTranslation(0f, 1f, 0f);
            SysNum.Vector3 expectedTop = SysNum.Vector3.Transform(new SysNum.Vector3(0.5f, 2f, 0f), bone);
            Assert.Close(expectedTop.X, posedTop.X, 1e-3f, "posed top X matches sampled joint pose");
            Assert.Close(expectedTop.Y, posedTop.Y, 1e-3f, "posed top Y matches sampled joint pose");
            Assert.Close(expectedTop.Z, posedTop.Z, 1e-3f, "posed top Z matches sampled joint pose");

            SysNum.Vector3 midRest = new SysNum.Vector3(0.5f, 1f, 0f);
            SysNum.Vector3 midExpected = (midRest + SysNum.Vector3.Transform(midRest, bone)) * 0.5f;
            Vector3 posedMiddle = ModelBounds.SkinVertex(mesh, mesh.Vertices[3]);
            Assert.Close(midExpected.X, posedMiddle.X, 1e-3f, "posed middle vertex blend X");
            Assert.Close(midExpected.Y, posedMiddle.Y, 1e-3f, "posed middle vertex blend Y");

            model.SeekAnimation(1f);
            Vector3 endTop = ModelBounds.SkinVertex(mesh, mesh.Vertices[5]);
            Assert.Close(2f, endTop.Y, 1e-3f, "clip returns to the rest pose at t=1");
        }

        private static void PickingUsesSkinning(string root)
        {
            RuntimeModel model = LoadRuntime(LoadCore(root));
            RuntimeMesh mesh = SingleMesh(model);

            GltfPickHit hit = GltfPicker.Pick(model,
                new Ray(new Vector3(0.25f, 0.4f, 5f), new Vector3(0f, 0f, -1f)));
            Assert.NotNull(hit, "rest skinned panel is hit from the front");
            Assert.True(ReferenceEquals(mesh, hit.Mesh), "hit names the skinned mesh");
            Assert.True(hit.TriangleIndex >= 0, "skinned pick reports a triangle");
            Assert.Close(0.25f, hit.Position.X, 1e-3f, "skinned hit X uses rest geometry");
            Assert.Close(0.4f, hit.Position.Y, 1e-3f, "skinned hit Y uses rest geometry");
            Assert.Close(0f, hit.Position.Z, 1e-3f, "skinned hit Z uses rest geometry");

            Assert.True(GltfPicker.Pick(model,
                new Ray(new Vector3(2.25f, 0.4f, 5f), new Vector3(0f, 0f, -1f))) == null,
                "skinned pick ignores the mesh node translation");

            var actor = new GltfActor(model).Position(1f, 0f, 0f);
            GltfPickHit actorHit = GltfPicker.Pick(actor,
                new Ray(new Vector3(1.25f, 0.4f, 5f), new Vector3(0f, 0f, -1f)));
            Assert.NotNull(actorHit, "actor placement moves the skinned pick along with the actor");
            Assert.True(ReferenceEquals(actor, actorHit.Actor), "hit names the placed actor");
            Assert.Close(1.25f, actorHit.Position.X, 1e-3f, "actor world X is applied after skinning");
            Assert.Close(0.4f, actorHit.Position.Y, 1e-3f, "actor hit Y keeps the rest height");
        }

        private static void PickingPosedJoint(string root)
        {
            RuntimeModel model = LoadRuntime(LoadCore(root));
            int tipIndex = model.Skins[0].JointIndices[1];
            var highRay = new Ray(new Vector3(0.25f, 2.5f, 5f), new Vector3(0f, 0f, -1f));

            Assert.True(GltfPicker.Pick(model, highRay) == null,
                "rest panel ends at y=2, so a ray at y=2.5 misses");

            model.Nodes[tipIndex].Translation = new Vector3(0f, 2f, 0f);
            model.UpdateWorldTransforms();

            GltfPickHit hit = GltfPicker.Pick(model, highRay);
            Assert.NotNull(hit, "posed joint lifts the panel to y=3, so y=2.5 hits");
            Assert.True(hit.TriangleIndex >= 0, "posed pick reports a triangle");
            Assert.Close(2.5f, hit.Position.Y, 1e-3f, "posed pick hits at the lifted height");
            Assert.Close(0f, hit.Position.Z, 1e-3f, "posed pick stays in the panel plane");
        }

        private static void ThreeModelsIndependent(string root)
        {
            GltfModel core = LoadCore(root);
            var loader = new GLTFLoader(null);
            RuntimeModel standing = loader.LoadCpu(core);
            RuntimeModel bent = loader.LoadCpu(core);
            RuntimeModel lifted = loader.LoadCpu(core);

            bent.SelectAnimation(0);
            bent.SeekAnimation(0.25f);
            lifted.SelectAnimation(1);
            lifted.SeekAnimation(0.5f);

            int tipIndex = standing.Skins[0].JointIndices[1];
            RuntimeNode tipStanding = standing.Nodes[tipIndex];
            RuntimeNode tipBent = bent.Nodes[tipIndex];
            RuntimeNode tipLifted = lifted.Nodes[tipIndex];

            Assert.Close(0f, tipStanding.Rotation.Z, Tol, "standing instance keeps rest rotation");
            Assert.Close(1f, tipStanding.Translation.Y, Tol, "standing instance keeps rest translation");
            Assert.True(MathF.Abs(tipBent.Rotation.Z) > 0.1f, "bent instance rotates the tip joint");
            Assert.Close(1f, tipBent.Translation.Y, Tol, "bent instance keeps tip translation");
            Assert.Close(2f, tipLifted.Translation.Y, Tol, "lifted instance moves the tip joint to y=2");
            Assert.Close(0f, tipLifted.Rotation.Z, Tol, "lifted instance keeps rest rotation");

            RuntimeMesh standingMesh = SingleMesh(standing);
            RuntimeMesh bentMesh = SingleMesh(bent);
            RuntimeMesh liftedMesh = SingleMesh(lifted);
            Vector3 topStanding = ModelBounds.SkinVertex(standingMesh, standingMesh.Vertices[5]);
            Vector3 topBent = ModelBounds.SkinVertex(bentMesh, bentMesh.Vertices[5]);
            Vector3 topLifted = ModelBounds.SkinVertex(liftedMesh, liftedMesh.Vertices[5]);

            Assert.Close(2f, topStanding.Y, 1e-3f, "standing top stays at y=2");
            Assert.True(Vector3.Distance(topStanding, topBent) > 0.2f,
                "bent skinned top differs from the standing instance");
            Assert.Close(3f, topLifted.Y, 1e-3f, "lifted skinned top reaches y=3");

            bent.ReleaseGpuResources();
            Assert.Close(2f, ModelBounds.SkinVertex(standingMesh, standingMesh.Vertices[5]).Y, 1e-3f,
                "releasing one model leaves the standing pose intact");
            Assert.Close(3f, ModelBounds.SkinVertex(liftedMesh, liftedMesh.Vertices[5]).Y, 1e-3f,
                "releasing one model leaves the lifted pose intact");
        }
    }
}
