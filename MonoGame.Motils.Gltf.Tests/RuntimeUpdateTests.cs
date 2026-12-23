using System;
using System.Collections.Generic;
using System.Linq;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 3 tests: Runtime update APIs and the update queue. CPU only: no GraphicsDevice
    // is created, so GPU buffer and texture work is not covered here.
    internal static class RuntimeUpdateTests
    {
        public static void RunAll()
        {
            Console.WriteLine();
            Console.WriteLine("Phase 3 runtime update tests (CPU only, no GPU):");

            Harness.Run("Runtime_UpdateQueue_RunsInOrderAndDrains", QueueOrderAndDrain);
            Harness.Run("Runtime_UpdateNode_CopiesTransformVisibilityAndWorld", UpdateNodeCopies);
            Harness.Run("Runtime_UpdateMaterial_ReappliesEveryMeshWithIndex", UpdateMaterialReapplies);
            Harness.Run("Runtime_UpdateGeometry_ReplacesArraysAndMorphs", UpdateGeometryReplaces);
            Harness.Run("Runtime_RemoveMesh_ReindexesAndKeepsOthers", RemoveMeshReindexes);
            Harness.Run("Runtime_UpdateGeometry_RejectsMissingHook", UpdateGeometryNeedsHook);
            Harness.Run("Runtime_UpdateImage_CallsHookAndRefreshes", UpdateImageCallsHook);
            Harness.Run("Runtime_ActorUpdate_FlushesQueueFirst", ActorUpdateFlushes);
            Harness.Run("Runtime_PruneGeometryBuffers_NoDeviceIsSafe", PruneIsSafeWithoutDevice);
        }

        private static void QueueOrderAndDrain()
        {
            var model = new RuntimeModel("queue");
            var log = new List<int>();

            model.QueueUpdate(() =>
            {
                log.Add(1);
                model.QueueUpdate(() => log.Add(3));
            });
            model.QueueUpdate(() => log.Add(2));

            Assert.Equal(2, model.PendingUpdateCount, "two updates pending before the flush");
            int applied = model.ApplyPendingUpdates();
            Assert.Equal(3, applied, "a nested update runs in the same pass");
            Assert.True(log.SequenceEqual(new[] { 1, 2, 3 }), "updates run in first-in first-out order, nested last");
            Assert.Equal(0, model.PendingUpdateCount, "queue drained");
            Assert.Equal(0, model.ApplyPendingUpdates(), "second flush has nothing to do");
        }

        private static void UpdateNodeCopies()
        {
            var model = new RuntimeModel("nodes");
            var parent = new RuntimeNode { Name = "P" };
            var child = new RuntimeNode { Name = "C" };
            model.AddNode(parent);
            model.AddNode(child);
            child.Parent = parent;
            parent.Children.Add(child);

            model.UpdateNode(0, new GltfNode
            {
                Name = "Renamed",
                Translation = new System.Numerics.Vector3(2f, 0f, 0f)
            });

            Assert.Equal("Renamed", parent.Name, "name copied");
            Assert.Close(2f, parent.Translation.X, 1e-6f, "translation copied");
            Assert.Close(2f, child.WorldTransform.Translation.X, 1e-5f, "child world transform follows the parent");

            model.UpdateNode(0, new GltfNode
            {
                Name = "Renamed",
                Translation = new System.Numerics.Vector3(5f, 0f, 0f),
                IsVisible = false
            });

            Assert.Close(5f, parent.Translation.X, 1e-6f, "second translation copied");
            Assert.Close(5f, child.WorldTransform.Translation.X, 1e-5f, "child world follows again");
            Assert.True(!parent.IsVisible, "visibility copied");
            Assert.True(!child.IsEffectivelyVisible, "child inherits hidden parent");

            bool threw = false;
            try { model.UpdateNode(99, new GltfNode()); } catch (ArgumentOutOfRangeException) { threw = true; }
            Assert.True(threw, "out-of-range node index is rejected");
        }

        private static void UpdateMaterialReapplies()
        {
            var model = new RuntimeModel("materials");
            model.AddMesh(new RuntimeMesh { MaterialIndex = 2 });
            model.AddMesh(new RuntimeMesh { MaterialIndex = 2 });
            model.AddMesh(new RuntimeMesh { MaterialIndex = 5 });
            model.AddMesh(new RuntimeMesh { MaterialIndex = -1 });

            bool threw = false;
            try { model.UpdateMaterial(2); } catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "UpdateMaterial needs the loader hook");

            var calls = new List<(int Mesh, int Material)>();
            model.ApplyMaterialIndex = (mesh, index) => calls.Add((mesh.MeshIndex, index));

            model.UpdateMaterial(2);
            Assert.Equal(2, calls.Count, "only meshes with material 2 are re-applied");
            Assert.True(calls.All(c => c.Material == 2), "material index passed through");
            Assert.True(calls.Select(c => c.Mesh).SequenceEqual(new[] { 0, 1 }), "mesh 0 and 1 re-applied");

            calls.Clear();
            model.UpdateAllMaterials();
            Assert.Equal(3, calls.Count, "all material meshes re-applied; -1 skipped");
            Assert.True(calls.Contains((0, 2)) && calls.Contains((1, 2)) && calls.Contains((2, 5)), "expected pairs");
        }

        private static void UpdateGeometryReplaces()
        {
            var model = new RuntimeModel("geometry");
            var oldVertices = new[] { new VertexPositionColorNormalTextureTangentWeights { Position = new Vector3(9f, 0f, 0f) } };
            var oldIndices = new[] { 0 };
            var mesh = new RuntimeMesh { Vertices = oldVertices, Indices = oldIndices, MaterialIndex = 0 };
            model.AddMesh(mesh);
            model.ConvertVertices = source =>
            {
                var result = new VertexPositionColorNormalTextureTangentWeights[source.Length];
                for (int i = 0; i < source.Length; i++)
                    result[i] = new VertexPositionColorNormalTextureTangentWeights
                    {
                        Position = new Vector3(source[i].Position.X, source[i].Position.Y, source[i].Position.Z)
                    };
                return result;
            };

            GltfVertex[] coreVertices =
            {
                new GltfVertex { Position = new System.Numerics.Vector3(1f, 2f, 3f) },
                new GltfVertex { Position = new System.Numerics.Vector3(4f, 5f, 6f) },
                new GltfVertex { Position = new System.Numerics.Vector3(7f, 8f, 9f) }
            };
            int[] indices = { 0, 1, 2 };

            model.UpdateGeometry(mesh, coreVertices, indices, null, null);
            Assert.Equal(3, mesh.Vertices.Length, "new vertex count");
            Assert.Close(1f, mesh.Vertices[0].Position.X, 1e-6f, "new vertex X");
            Assert.True(ReferenceEquals(mesh.Indices, indices), "indices array adopted");
            Assert.True(mesh.MorphTargets == null && mesh.MorphBaseVertices == null, "no morph state on a plain mesh");
            Assert.Equal(0, model.PruneGeometryBuffers(), "no device buffers exist in this test");

            var targets = new List<GltfMorphTarget>
            {
                new GltfMorphTarget
                {
                    Positions = new[]
                    {
                        new System.Numerics.Vector3(0.5f, 0f, 0f),
                        new System.Numerics.Vector3(0f, 0f, 0f),
                        new System.Numerics.Vector3(0f, 0f, 0f)
                    }
                }
            };
            model.UpdateGeometry(mesh, coreVertices, indices, targets, new[] { 1f });
            Assert.True(mesh.HasMorphTargets, "morph targets attached");
            Assert.Close(1f, mesh.MorphWeights[0], 1e-6f, "weight copied");
            Assert.Close(1f, mesh.MorphBaseVertices[0].Position.X, 1e-6f, "base position kept");
            Assert.Close(1.5f, mesh.Vertices[0].Position.X, 1e-5f, "morph weight applied to the new vertices");
            Assert.True(!mesh.MorphDirty, "morph is applied, not left dirty");
            Assert.True(mesh.MorphRestWeights != null && mesh.MorphRestWeights.Length == 1, "rest weights set");

            model.UpdateGeometry(mesh, coreVertices, indices, null, null);
            Assert.True(!mesh.HasMorphTargets, "morphs removed again");
            Assert.True(mesh.MorphBaseVertices == null && mesh.MorphWeights == null, "morph state cleared");
            Assert.Close(1f, mesh.Vertices[0].Position.X, 1e-6f, "plain position restored");

            bool threw = false;
            try { model.UpdateGeometry(null, coreVertices, indices, null); } catch (ArgumentNullException) { threw = true; }
            Assert.True(threw, "null mesh is rejected");
        }

        private static void RemoveMeshReindexes()
        {
            var model = new RuntimeModel("remove-mesh");
            var first = new RuntimeMesh { Name = "First" };
            var second = new RuntimeMesh { Name = "Second" };
            model.AddMesh(first);
            model.AddMesh(second);

            Assert.True(model.RemoveMesh(first), "RemoveMesh reports true for a mesh in the model");
            Assert.Equal(1, model.Meshes.Count, "mesh count after remove");
            Assert.True(ReferenceEquals(second, model.Meshes[0]), "remaining mesh is kept");
            Assert.Equal(0, model.Meshes[0].MeshIndex, "remaining mesh is renumbered");
            Assert.True(!model.RemoveMesh(first), "removing a missing mesh returns false");

            bool threw = false;
            try { model.RemoveMesh(null); } catch (ArgumentNullException) { threw = true; }
            Assert.True(threw, "RemoveMesh rejects null");
        }

        private static void UpdateGeometryNeedsHook()
        {
            var model = new RuntimeModel("nohook");
            var mesh = new RuntimeMesh
            {
                Vertices = new[] { new VertexPositionColorNormalTextureTangentWeights() },
                Indices = new[] { 0 }
            };
            model.AddMesh(mesh);

            bool threw = false;
            try
            {
                model.UpdateGeometry(mesh,
                    new[] { new GltfVertex { Position = new System.Numerics.Vector3(1f, 0f, 0f) } },
                    new[] { 0 }, null);
            }
            catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "UpdateGeometry needs the loader conversion hook");
        }

        private static void UpdateImageCallsHook()
        {
            var model = new RuntimeModel("images");
            bool threw = false;
            try { model.UpdateImage(0, new GltfImage { Bytes = new byte[] { 1 } }); }
            catch (InvalidOperationException) { threw = true; }
            Assert.True(threw, "UpdateImage needs the loader hook");

            int calledIndex = -1;
            GltfImage seen = null;
            model.ReloadImage = (index, image) => { calledIndex = index; seen = image; };

            var image = new GltfImage { ImageIndex = 4, Bytes = new byte[] { 1 } };
            model.UpdateImage(4, image);
            Assert.Equal(4, calledIndex, "image index passed to the hook");
            Assert.True(ReferenceEquals(image, seen), "image passed to the hook");

            threw = false;
            try { model.UpdateImage(4, null); } catch (ArgumentNullException) { threw = true; }
            Assert.True(threw, "null image is rejected");
        }

        private static void ActorUpdateFlushes()
        {
            var model = new RuntimeModel("actor");
            int ran = 0;
            model.QueueUpdate(() => ran++);

            var actor = new GltfActor(model);
            actor.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(0.016)));

            Assert.Equal(1, ran, "actor Update flushes queued updates");
            Assert.Equal(0, model.PendingUpdateCount, "queue drained by the actor update");
        }

        private static void PruneIsSafeWithoutDevice()
        {
            var model = new RuntimeModel("prune");
            model.AddMesh(new RuntimeMesh
            {
                Vertices = new[] { new VertexPositionColorNormalTextureTangentWeights() },
                Indices = new[] { 0 }
            });
            Assert.Equal(0, model.PruneGeometryBuffers(), "no buffers to prune");
        }
    }
}
