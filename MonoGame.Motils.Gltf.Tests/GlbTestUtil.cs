using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace MonoGame.Motils.Gltf.Tests
{
    // Raw GLB chunks, so tests can compare a file before and after a save.
    internal sealed class GlbParts
    {
        public byte[] JsonText;   // JSON chunk without the trailing 0x20 padding
        public byte[] BinChunk;   // BIN chunk with its padding, or null
    }

    internal static class GlbTestUtil
    {
        public const uint ChunkJson = 0x4E4F534A;
        public const uint ChunkBin = 0x004E4942;

        public static GlbParts ReadParts(byte[] glb)
        {
            if (glb == null || glb.Length < 12) throw new AssertFailed("GLB is too short");
            if (Encoding.ASCII.GetString(glb, 0, 4) != "glTF") throw new AssertFailed("not a GLB: bad magic");

            var parts = new GlbParts();
            int offset = 12;
            while (offset + 8 <= glb.Length)
            {
                int length = BitConverter.ToInt32(glb, offset);
                uint type = BitConverter.ToUInt32(glb, offset + 4);
                int start = offset + 8;
                if (start + length > glb.Length) throw new AssertFailed("GLB chunk runs past the end");

                if (type == ChunkJson)
                {
                    int textLength = length;
                    while (textLength > 0 && glb[start + textLength - 1] == 0x20) textLength--;
                    parts.JsonText = new byte[textLength];
                    Array.Copy(glb, start, parts.JsonText, 0, textLength);
                }
                else if (type == ChunkBin)
                {
                    parts.BinChunk = new byte[length];
                    Array.Copy(glb, start, parts.BinChunk, 0, length);
                }

                int next = start + length;
                if ((next & 3) != 0) next = (next + 3) & ~3;
                offset = next;
            }

            if (parts.JsonText == null) throw new AssertFailed("GLB has no JSON chunk");
            return parts;
        }

        public static string JsonText(byte[] glb) => Encoding.UTF8.GetString(ReadParts(glb).JsonText);

        public static JsonNode ParseRoot(byte[] glb) => JsonNode.Parse(JsonText(glb));

        // Rebuilds a GLB from a JSON root node and the original BIN chunk.
        public static byte[] Build(JsonNode root, byte[] binChunk)
        {
            byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
            int jsonPadded = (json.Length + 3) & ~3;
            int binPadded = binChunk != null ? (binChunk.Length + 3) & ~3 : 0;
            int total = 12 + 8 + jsonPadded + (binChunk != null ? 8 + binPadded : 0);

            using var stream = new MemoryStream(total);
            using var writer = new BinaryWriter(stream);
            writer.Write(0x46546C67);          // "glTF"
            writer.Write(2u);
            writer.Write((uint)total);

            writer.Write((uint)jsonPadded);
            writer.Write(ChunkJson);
            writer.Write(json);
            for (int i = json.Length; i < jsonPadded; i++) writer.Write((byte)0x20);

            if (binChunk != null)
            {
                writer.Write((uint)binPadded);
                writer.Write(ChunkBin);
                writer.Write(binChunk);
                for (int i = binChunk.Length; i < binPadded; i++) writer.Write((byte)0);
            }

            writer.Flush();
            return stream.ToArray();
        }

        // Copies a GLB and puts one property on the JSON root. Used to plant data the
        // loader does not know about, so a save can be checked for loss.
        public static byte[] WithRootProperty(byte[] glb, string name, JsonNode value)
        {
            GlbParts parts = ReadParts(glb);
            JsonNode root = JsonNode.Parse(Encoding.UTF8.GetString(parts.JsonText));
            root[name] = value;
            return Build(root, parts.BinChunk);
        }
    }
}
