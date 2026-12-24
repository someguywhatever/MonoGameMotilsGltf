using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.Runtime;

namespace MonoGame.Motils.Gltf.Tests
{
    // Runtime refinement tests: playback loop and controls, resource ownership through updates
    // and reloads, and inspection helpers for the workshop. CPU only: no GraphicsDevice.
    internal static class RuntimeRefinementTests
    {
        private const string RigFixture = "MonoGame.Motils.Gltf.ModelLab/Models/RigSkinTest.glb";
        private static string _root;

        public static void RunAll(string root)
        {
            _root = root;

            Console.WriteLine();
            Console.WriteLine("Runtime refinement tests (CPU only, no GPU):");

            Harness.Run("Refine_Playback_LoopWrapsAndKeepsPlaying", LoopWraps);
            Harness.Run("Refine_Playback_NonLoopStopsAtEndAndResumesFromStart", NonLoopStops);
            Harness.Run("Refine_Playback_ControlsAndActorPath", PlaybackControls);
            Harness.Run("Refine_ResourceOwnership_ReleaseDropsPendingUpdates", ReleaseDropsUpdates);
            Harness.Run("Refine_ResourceOwnership_GeometryUpdateKeepsSiblingAndReload", GeometryUpdateOwnership);
            Harness.Run("Refine_ResourceOwnership_StructuralEditReloadsCleanly", StructuralReload);
            Harness.Run("Refine_ResourceOwnership_ReleasedModelIsNotDrawn", ReleasedModelNotDrawn);
            Harness.Run("Refine_Inspection_MeshSelectionBoundsAndDocumentReports", InspectionExtras);
        }

        private static string RigPath => Path.Combine(_root, RigFixture);

        private static GameTime Seconds(float seconds) =>
            new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(seconds));

        private static void AssertTipMatches(RuntimeModel left, RuntimeModel right, string message)
        {
            RuntimeNode leftTip = left.Nodes.Single(n => n.Name == "TipJoint");
            RuntimeNode rightTip = right.Nodes.Single(n => n.Name == "TipJoint");
            Assert.Close(leftTip.Translation.X, rightTip.Translation.X, 1e-3f, message + ": X");
            Assert.Close(leftTip.Translation.Y, rightTip.Translation.Y, 1e-3f, message + ": Y");
            Assert.Close(leftTip.Translation.Z, rightTip.Translation.Z, 1e-3f, message + ": Z");
            Assert.Close(leftTip.Rotation.Z, rightTip.Rotation.Z, 1e-3f, message + ": rotation Z");
        }

        // ---- playback and loop behavior ------------------------------------------------------

        private static void LoopWraps()
        {
            GltfDocument doc = GltfDocument.Load(RigPath);
            var loader = new GLTFLoader(null);
            RuntimeModel model = loader.LoadCpu(doc);
            Assert.True(model.LoopAnimation, "loop is on by default");

            RuntimeAnimation clip = model.Animations[0];
            float duration = clip.Duration;
            Assert.True(duration > 0f, "fixture clip has a positive duration");

            model.SelectAnimation(0);
            model.PlayAnimation(0);
            model.Update(Seconds(duration * 0.25f));
            Assert.True(model.IsAnimationPlaying, "clip plays mid-way");
            Assert.Close(duration * 0.25f, model.AnimationTime, 1e-3f, "time advances with the frame delta");

            model.Update(Seconds(duration * 0.75f));
            Assert.True(model.IsAnimationPlaying, "looping keeps playing at the clip end");
            Assert.Close(0f, model.AnimationTime, 1e-3f, "loop wraps the clip end back to 0");

            RuntimeModel reference = loader.LoadCpu(doc);
            reference.SelectAnimation(0);
            AssertTipMatches(model, reference, "wrapped loop pose equals the clip start pose");

            model.Update(Seconds(duration * 3.5f));
            Assert.True(model.IsAnimationPlaying, "large time steps stay inside the loop");
            Assert.Close(duration * 0.5f, model.AnimationTime, 1e-2f, "large time steps wrap into the clip");
        }

        private static void NonLoopStops()
        {
            GltfDocument doc = GltfDocument.Load(RigPath);
            var loader = new GLTFLoader(null);
            RuntimeModel model = loader.LoadCpu(doc);
            model.LoopAnimation = false;
            Assert.True(!model.LoopAnimation, "loop can be turned off");

            float duration = model.Animations[0].Duration;
            model.SelectAnimation(0);
            model.PlayAnimation(0);
            model.Update(Seconds(duration * 0.5f));
            Assert.True(model.IsAnimationPlaying, "non-loop clip plays before the end");
            Assert.Close(duration * 0.5f, model.AnimationTime, 1e-3f, "non-loop time advances");

            model.Update(Seconds(duration * 0.75f));
            Assert.True(!model.IsAnimationPlaying, "non-loop playback stops at the clip end");
            Assert.Close(duration, model.AnimationTime, 1e-3f, "non-loop time clamps to the duration");

            RuntimeModel reference = loader.LoadCpu(doc);
            reference.LoopAnimation = false;
            reference.SelectAnimation(0);
            reference.SeekAnimation(duration);
            AssertTipMatches(model, reference, "stopped non-loop pose equals the clip end pose");

            model.Update(Seconds(duration));
            Assert.Close(duration, model.AnimationTime, 1e-3f, "a stopped clip does not advance");

            model.ResumeAnimation();
            Assert.True(model.IsAnimationPlaying && model.AnimationTime < 1e-4f,
                "resume after the end restarts the clip at 0");
            model.Update(Seconds(duration * 0.25f));
            Assert.Close(duration * 0.25f, model.AnimationTime, 1e-3f, "replayed clip advances again");

            model.SeekAnimation(duration * 5f);
            Assert.Close(duration, model.AnimationTime, 1e-3f, "non-loop seek clamps to the duration");
            model.SeekAnimation(-2f);
            Assert.Close(0f, model.AnimationTime, 1e-4f, "non-loop seek clamps negative time to 0");

            model.SeekAnimation(duration * 0.5f);
            model.StopAnimation();
            Assert.True(!model.IsAnimationPlaying, "stop pauses playback");
            Assert.Close(duration * 0.5f, model.AnimationTime, 1e-3f, "pause keeps the current time");
            model.Update(Seconds(duration));
            Assert.Close(duration * 0.5f, model.AnimationTime, 1e-3f, "a paused clip does not advance");
            model.ResumeAnimation();
            Assert.Close(duration * 0.5f, model.AnimationTime, 1e-3f, "resume mid-clip keeps the time");
            model.Update(Seconds(duration * 0.25f));
            Assert.Close(duration * 0.75f, model.AnimationTime, 1e-3f, "resumed clip continues from the pause time");
        }

        private static void PlaybackControls()
        {
            GltfDocument doc = GltfDocument.Load(RigPath);
            RuntimeModel model = new GLTFLoader(null).LoadCpu(doc);
            var actor = new GltfActor(model);

            Assert.Equal(-1, actor.AnimationIndex, "no clip is selected before playback starts");
            Assert.True(!actor.IsAnimating, "actor starts paused");
            actor.Animate(true);
            Assert.Equal(0, actor.AnimationIndex, "Animate(true) selects clip 0");
            Assert.True(actor.IsAnimating, "Animate(true) starts playback");

            actor.SelectAnimation(1);
            Assert.Equal(1, actor.AnimationIndex, "SelectAnimation selects clip 1");
            Assert.Close(0f, model.AnimationTime, 1e-4f, "SelectAnimation resets to the clip start");
            Assert.True(actor.IsAnimating, "SelectAnimation keeps the play state");

            model.LoopAnimation = false;
            float duration = model.Animations[1].Duration;
            actor.Update(Seconds(duration * 2f));
            Assert.True(!actor.IsAnimating, "non-loop actor stops after the clip end");
            Assert.Close(duration, model.AnimationTime, 1e-3f, "actor clip end time is clamped");

            actor.Animate(true);
            Assert.True(actor.IsAnimating, "Animate(true) starts a finished clip again");
            Assert.True(model.AnimationTime < 1e-4f, "Animate(true) after the end restarts at 0");

            actor.Animate(false);
            Assert.True(!model.IsAnimationPlaying, "Animate(false) pauses playback");

            model.PlayAnimation(0);
            Assert.Equal(0, model.CurrentAnimationIndex, "PlayAnimation selects the requested clip");
            Assert.True(model.IsAnimationPlaying && model.AnimationTime < 1e-4f, "PlayAnimation restarts at 0");
            model.RewindAnimation();
            Assert.Close(0f, model.AnimationTime, 1e-4f, "RewindAnimation returns to 0");

            model.LoopAnimation = true;
            model.PlayAnimation(0);
            Assert.True(model.LoopAnimation, "loop can be turned back on");
            model.SelectAnimation(0);
            Assert.True(model.IsAnimationPlaying, "SelectAnimation keeps playing when loop is on");
        }

        // ---- resource ownership --------------------------------------------------------------

        private static void ReleaseDropsUpdates()
        {
            var model = new RuntimeModel("release-drops-updates");
            int ran = 0;
            model.QueueUpdate(() => ran++);
            model.QueueUpdate(() => ran++);
            Assert.Equal(2, model.PendingUpdateCount, "two updates are queued");

            model.ReleaseGpuResources();
            Assert.Equal(0, model.PendingUpdateCount, "release drops queued updates");
            Assert.Equal(0, model.ApplyPendingUpdates(), "nothing runs after release");
            Assert.Equal(0, ran, "dropped update actions did not run");

            model.QueueUpdate(() => ran++);
            model.ReleaseGpuResources();
            model.ReleaseGpuResources();
            Assert.Equal(0, ran, "repeated release is safe and still drops updates");
        }

        private static void GeometryUpdateOwnership()
        {
            GltfDocument doc = GltfDocument.Load(RigPath);
            var loader = new GLTFLoader(null);
            RuntimeModel first = loader.LoadCpu(doc);
            RuntimeModel second = loader.LoadCpu(doc);

            RuntimeMesh firstMesh = first.Meshes.First(m => m.Vertices != null && m.DocumentPrimitiveId >= 0);
            RuntimeMesh secondMesh = second.Meshes.First(m => m.Vertices != null && m.DocumentPrimitiveId >= 0);
            Assert.True(ReferenceEquals(firstMesh.Vertices, secondMesh.Vertices),
                "models built from one document share converted vertex arrays");

            var oldVertices = firstMesh.Vertices;
            GltfDocumentPrimitive primitive = doc.FindPrimitive(firstMesh.DocumentPrimitiveId);
            Assert.NotNull(primitive, "runtime mesh maps to a document primitive");
            if (primitive == null) return;

            float oldX = primitive.Vertices[0].Position.X;
            float newX = oldX + 0.3f;
            GltfVertex[] edited = (GltfVertex[])primitive.Vertices.Clone();
            edited[0].Position = new System.Numerics.Vector3(newX, edited[0].Position.Y, edited[0].Position.Z);
            doc.SetPrimitiveGeometry(primitive.Id, edited, (int[])primitive.Indices.Clone(), primitive.MorphTargets);

            first.UpdatePrimitive(doc, firstMesh.DocumentMeshId, primitive.Id);
            Assert.True(!ReferenceEquals(firstMesh.Vertices, oldVertices), "update replaces the runtime vertex arrays");
            Assert.True(ReferenceEquals(secondMesh.Vertices, oldVertices), "the sibling model keeps its arrays");
            Assert.Close(newX, firstMesh.Vertices[0].Position.X, 1e-4f, "updated model shows the new position");
            Assert.Close(oldX, secondMesh.Vertices[0].Position.X, 1e-4f, "sibling model keeps the old position");
            Assert.True(secondMesh.MorphTargets.Count == 1 && secondMesh.Bones.Count == 2,
                "sibling model keeps its morph target and skin bones");
            Assert.True(firstMesh.MorphTargets.Count == 1 && firstMesh.Bones.Count == 2,
                "updated model keeps its morph target and skin bones");

            first.ReleaseGpuResources();
            second.ReleaseGpuResources();
            first.ReleaseGpuResources();

            RuntimeModel reloaded = loader.LoadCpu(doc);
            Assert.True(reloaded.IsBoundToDocument(doc), "reloaded model is bound to the document");
            RuntimeDocumentSyncResult sync = reloaded.CheckDocumentSync(doc);
            Assert.True(sync.CanUpdateInPlace,
                "reloaded model matches the edited document: " + string.Join("; ", sync.ReloadReasons));
            RuntimeMesh reloadedMesh = reloaded.Meshes.First(m => m.DocumentPrimitiveId == primitive.Id);
            Assert.Close(newX, reloadedMesh.Vertices[0].Position.X, 1e-4f, "reloaded model has the edited position");
            Assert.True(reloadedMesh.MorphTargets.Count == 1 && reloadedMesh.Bones.Count == 2,
                "reloaded model keeps morph and skin data");
            RuntimeModel reloadedAgain = loader.LoadCpu(doc);
            RuntimeMesh reloadedAgainMesh = reloadedAgain.Meshes.First(m => m.DocumentPrimitiveId == primitive.Id);
            Assert.True(ReferenceEquals(reloadedMesh.Vertices, reloadedAgainMesh.Vertices),
                "two reloads from the edited document share the converted vertex arrays");
            Assert.Close(newX, reloadedAgainMesh.Vertices[0].Position.X, 1e-4f,
                "shared reloaded arrays carry the edited position");
            reloaded.ReleaseGpuResources();
            reloadedAgain.ReleaseGpuResources();
        }

        private static void StructuralReload()
        {
            GltfDocument doc = GltfDocument.Load(RigPath);
            var loader = new GLTFLoader(null);
            RuntimeModel model = loader.LoadCpu(doc);
            Assert.True(model.CheckDocumentSync(doc).CanUpdateInPlace, "fresh model matches the document");

            doc.AddNode("RefineExtraNode");
            RuntimeDocumentSyncResult result = model.CheckDocumentSync(doc);
            Assert.True(result.NeedsReload, "an added node requires a reload");
            Assert.True(!result.CanUpdateInPlace, "a structural edit cannot update in place");
            Assert.True(result.ReloadReasons.Any(r => r.Contains("Node count")),
                "reload reason names the node count: " + string.Join("; ", result.ReloadReasons));

            model.ReleaseGpuResources();
            RuntimeModel reloaded = loader.LoadCpu(doc);
            RuntimeDocumentSyncResult after = reloaded.CheckDocumentSync(doc);
            Assert.True(after.CanUpdateInPlace,
                "reloaded model matches after the structural edit: " + string.Join("; ", after.ReloadReasons));
            Assert.Equal(doc.Nodes.Count, reloaded.Nodes.Count, "reloaded node count");
            Assert.True(reloaded.Nodes.Any(n => n.Name == "RefineExtraNode"), "the added node exists after reload");
            Assert.Equal(model.Nodes.Count, doc.Nodes.Count - 1, "old model kept its node count before release");
            reloaded.ReleaseGpuResources();
        }

        private static void ReleasedModelNotDrawn()
        {
            GltfDocument doc = GltfDocument.Load(RigPath);
            var loader = new GLTFLoader(null);

            RuntimeModel model = loader.LoadCpu(doc);
            Assert.True(GltfRenderer.CanDrawModel(model), "a loaded model is drawable");
            Assert.True(!model.IsGpuReleased, "a new model is not released");

            var actor = new GltfActor(model);
            Assert.True(!actor.IsDisposed, "a new actor is not disposed");
            actor.Dispose();
            Assert.True(actor.IsDisposed, "actor reports disposed after Dispose");
            Assert.True(model.IsGpuReleased, "actor Dispose releases the model GPU resources");
            Assert.True(!GltfRenderer.CanDrawModel(model), "a model released by actor Dispose is not drawn");
            actor.Dispose();
            Assert.True(!GltfRenderer.CanDrawModel(model), "a second actor Dispose keeps the model released");

            RuntimeModel direct = loader.LoadCpu(doc);
            Assert.True(GltfRenderer.CanDrawModel(direct), "second model is drawable before release");
            direct.ReleaseGpuResources();
            Assert.True(direct.IsGpuReleased, "direct ReleaseGpuResources marks the model released");
            Assert.True(!GltfRenderer.CanDrawModel(direct), "a directly released model is not drawn");

            Assert.True(!GltfRenderer.IsTextureReady(null), "a null texture is not ready");
            direct.ReleaseGpuResources();
            Assert.True(direct.IsGpuReleased, "repeated release stays released");
            _ = actor;
            _ = model;
        }

        // ---- inspection ----------------------------------------------------------------------

        private static void InspectionExtras()
        {
            GltfDocument doc = GltfDocument.Load(RigPath);
            RuntimeModel model = new GLTFLoader(null).LoadCpu(doc);
            RuntimeMesh mesh = model.Meshes.First(m => m.Vertices != null && m.Vertices.Length > 0);
            var options = new GltfInspectionOptions { SelectionColor = Color.Lime };

            List<GltfDebugLine> selection = GltfInspection.BuildSelection(mesh, Matrix.CreateTranslation(2f, 0f, 0f), -1, options);
            Assert.True(selection.Count > 0, "mesh selection builds lines");
            Assert.True(selection.All(l => l.Color == Color.Lime), "mesh selection uses the selection color");

            mesh.InstanceCount = 2;
            mesh.InstanceSpacing = new Vector3(4f, 0f, 0f);
            List<GltfDebugLine> copyOne = GltfInspection.BuildSelection(mesh, Matrix.Identity, 1, options);
            Assert.True(copyOne.Count > 0, "single-copy mesh selection builds lines");
            Assert.True(copyOne.Min(l => MathF.Min(l.A.X, l.B.X)) >= 3f - 1e-3f,
                "copy 1 selection sits at the spaced copy");
            mesh.InstanceCount = 1;
            mesh.InstanceSpacing = Vector3.Zero;
            Assert.Equal(0, GltfInspection.BuildSelection((RuntimeMesh)null, Matrix.Identity).Count,
                "null mesh gives no selection lines");

            List<string> bounds = GltfInspectionReport.Bounds(model);
            Assert.Equal(1, bounds.Count, "bounds report is one line");
            ModelBounds.Result expected = ModelBounds.Compute(model);
            string minX = expected.Box.Min.X.ToString("F3", CultureInfo.InvariantCulture);
            Assert.True(bounds[0].StartsWith("Bounds min=(" + minX),
                "bounds report shows the model minimum X: " + bounds[0]);
            Assert.True(bounds[0].Contains("max=(") && bounds[0].Contains("size=(") && bounds[0].Contains("center=("),
                "bounds line shows max, size and center: " + bounds[0]);
            Assert.Equal("Bounds (empty)", GltfInspectionReport.Bounds(new RuntimeModel("empty"))[0], "empty model bounds");

            List<string> meshes = GltfInspectionReport.Meshes(model);
            Assert.True(meshes[0].Contains($"docMesh={mesh.DocumentMeshId} docPrimitive={mesh.DocumentPrimitiveId}"),
                "mesh report shows document ids: " + meshes[0]);

            List<string> animationOn = GltfInspectionReport.Animation(model);
            Assert.True(animationOn[0].Contains("loop=True"), "animation report shows loop on: " + animationOn[0]);
            model.LoopAnimation = false;
            List<string> animationOff = GltfInspectionReport.Animation(model);
            Assert.True(animationOff[0].Contains("loop=False"), "animation report shows loop off: " + animationOff[0]);
        }
    }
}
