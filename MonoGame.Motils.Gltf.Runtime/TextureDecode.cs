using System;
using System.IO;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    // The one way in for a file's encoded image bytes.
    //
    // Texture2D.FromStream(device, stream) forwards to DefaultColorProcessors.ZeroTransparentPixels,
    // which wipes the colour of every fully transparent texel. glTF keeps that colour and lets the
    // material alpha mode decide what to draw. A null processor keeps the texels as stored.
    public static class TextureDecode
    {
        public static Texture2D Decode(GraphicsDevice device, Stream stream)
        {
            return Texture2D.FromStream(device, stream, (Action<byte[]>)null);
        }
    }
}
