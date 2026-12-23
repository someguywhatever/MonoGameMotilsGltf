using System;
using MonoGame.Motils.Gltf.Runtime;

namespace MonoGame.Motils.Gltf.Tests
{
    // Phase 4 tests: shared resource accounting and ownership rules. CPU only: the pool's
    // GPU resources (VertexBuffer, Texture2D) need a GraphicsDevice and are not made here.
    internal static class ResourcePoolTests
    {
        private sealed class FakeResource
        {
            public int Id;
            public bool Disposed;
        }

        public static void RunAll()
        {
            Console.WriteLine();
            Console.WriteLine("Phase 4 resource pool tests (CPU only, no GPU):");

            Harness.Run("Pool_SharedTable_SharesByKeyAndDisposesOnLastRelease", TableSharesAndDisposes);
            Harness.Run("Pool_SharedTable_ReleaseValueDropsOneUse", TableReleaseValue);
            Harness.Run("Pool_SharedTable_DisposeAllDisposesRemaining", TableDisposeAll);
            Harness.Run("Pool_TextureKey_MatchesSameBytesAndMime", TextureKeyEquality);
            Harness.Run("Pool_GeometryKey_MatchesByArrayIdentity", GeometryKeyIdentity);
            Harness.Run("Pool_Constructor_NeedsDevice", PoolNeedsDevice);
            Harness.Run("Runtime_CloneInstance_DoesNotOwnSourceTextures", CloneInstanceOwnsNothing);
            Harness.Run("Runtime_ReleaseGpuResources_IsSafeWithoutPool", ReleaseWithoutPoolSafe);
        }

        private static void TableSharesAndDisposes()
        {
            int created = 0, disposed = 0;
            var table = new SharedResourceTable<string, FakeResource>(
                key => { created++; return new FakeResource { Id = created }; },
                resource => { resource.Disposed = true; disposed++; });

            FakeResource a = table.Acquire("x");
            FakeResource b = table.Acquire("x");
            FakeResource c = table.Acquire("y");

            Assert.True(ReferenceEquals(a, b), "same key returns the same resource");
            Assert.True(!ReferenceEquals(a, c), "different keys get different resources");
            Assert.Equal(2, created, "factory ran once per key");
            Assert.Equal(2, table.Count, "two entries");
            Assert.Equal(2, table.UseCount("x"), "x has two uses");
            Assert.Equal(0, table.UseCount("missing"), "unknown key has zero uses");

            Assert.True(table.Release("x"), "first release finds the entry");
            Assert.True(!a.Disposed, "resource survives while one use remains");
            Assert.Equal(0, disposed, "nothing disposed yet");
            Assert.Equal(1, table.UseCount("x"), "x has one use left");

            Assert.True(table.Release("x"), "second release finds the entry");
            Assert.True(a.Disposed, "last release disposes the resource");
            Assert.Equal(1, disposed, "one disposal");
            Assert.Equal(1, table.Count, "x removed; y remains");
            Assert.Equal(0, table.UseCount("x"), "x is gone");

            FakeResource again = table.Acquire("x");
            Assert.True(!ReferenceEquals(a, again), "a released key makes a fresh resource");
            Assert.Equal(3, created, "factory ran again for the new x");

            Assert.True(!table.Release("missing"), "releasing an unknown key returns false");
        }

        private static void TableReleaseValue()
        {
            int disposed = 0;
            var table = new SharedResourceTable<string, FakeResource>(
                key => new FakeResource(),
                resource => { resource.Disposed = true; disposed++; });

            FakeResource x = table.Acquire("x");
            table.Acquire("x");
            table.Acquire("y");

            Assert.True(table.ReleaseValue(x), "release by value finds the entry");
            Assert.True(!x.Disposed, "one use remains");
            Assert.Equal(1, table.UseCount("x"), "x now has one use");
            Assert.True(table.ReleaseValue(x), "second release by value");
            Assert.True(x.Disposed, "disposed on the last use");
            Assert.Equal(1, disposed, "one disposal");
            Assert.Equal(0, table.UseCount("x"), "x removed");

            FakeResource unknown = new FakeResource();
            Assert.True(!table.ReleaseValue(unknown), "unknown value returns false");
            Assert.True(!unknown.Disposed, "unknown value is left alone");
        }

        private static void TableDisposeAll()
        {
            int disposed = 0;
            var table = new SharedResourceTable<string, FakeResource>(
                key => new FakeResource(),
                resource => { resource.Disposed = true; disposed++; });

            FakeResource x = table.Acquire("x");
            FakeResource y = table.Acquire("y");
            table.Acquire("x");

            table.DisposeAll();
            Assert.True(x.Disposed && y.Disposed, "all resources disposed");
            Assert.Equal(2, disposed, "each resource disposed once");
            Assert.Equal(0, table.Count, "table empty");
        }

        private static void TextureKeyEquality()
        {
            byte[] a = { 1, 2, 3, 4 };
            byte[] same = { 1, 2, 3, 4 };
            byte[] other = { 1, 2, 3, 5 };

            var comparer = TextureKeyComparer.Instance;
            var keyA = new TextureKey(a, "image/png");
            var keySame = new TextureKey(same, "image/png");
            var keyOther = new TextureKey(other, "image/png");
            var keyJpeg = new TextureKey(same, "image/jpeg");

            Assert.True(comparer.Equals(keyA, keySame), "same bytes and mime are equal");
            Assert.Equal(comparer.GetHashCode(keyA), comparer.GetHashCode(keySame), "equal keys share a hash");
            Assert.True(!comparer.Equals(keyA, keyOther), "different bytes are not equal");
            Assert.True(!comparer.Equals(keyA, keyJpeg), "same bytes with a different mime are not equal");
        }

        private static void GeometryKeyIdentity()
        {
            var v1 = new VertexPositionColorNormalTextureTangentWeights[1];
            var v2 = new VertexPositionColorNormalTextureTangentWeights[1];
            int[] i1 = { 0 };
            int[] i1Again = { 0 };
            int[] i2 = { 0 };

            var k1 = new GeometryKey(v1, i1);
            var k2 = new GeometryKey(v1, i1);
            var kV2 = new GeometryKey(v2, i1);
            var kI2 = new GeometryKey(v1, i2);
            var kSameContentOtherArray = new GeometryKey(v1, i1Again);

            Assert.True(k1.Equals(k2), "same array references are equal");
            Assert.Equal(k1.GetHashCode(), k2.GetHashCode(), "same key shares a hash");
            Assert.True(!k1.Equals(kV2), "a different vertex array is not equal");
            Assert.True(!k1.Equals(kI2), "a different index array is not equal");
            Assert.True(!k1.Equals(kSameContentOtherArray), "keys match by array identity, not content");
        }

        private static void PoolNeedsDevice()
        {
            bool threw = false;
            try { new GltfResourcePool(null); } catch (ArgumentNullException) { threw = true; }
            Assert.True(threw, "a pool needs a graphics device");
        }

        private static void CloneInstanceOwnsNothing()
        {
            var source = new RuntimeMesh();
            source.OwnedTextures.Add(null);

            RuntimeMesh clone = source.CloneInstance();

            Assert.True(!ReferenceEquals(source.OwnedTextures, clone.OwnedTextures), "clone has its own owned list");
            Assert.Equal(1, source.OwnedTextures.Count, "source keeps its owned textures");
            Assert.Equal(0, clone.OwnedTextures.Count, "clone owns none of the source's textures");
        }

        private static void ReleaseWithoutPoolSafe()
        {
            var model = new RuntimeModel("manual");
            model.AddMesh(new RuntimeMesh());
            model.ReleaseGpuResources();
            model.ReleaseGpuResources();
            Assert.True(model.Textures.Count == 0, "no textures left");
            Assert.Equal(0, model.PendingUpdateCount, "no pending updates");
        }
    }
}
