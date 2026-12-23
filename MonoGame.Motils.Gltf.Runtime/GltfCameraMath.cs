using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace MonoGame.Motils.Gltf.Runtime
{
    public enum GltfProjectionMode
    {
        Perspective,
        Orthographic
    }

    // Shared screen and world conversions. The same matrices that draw a frame convert
    // screen pixels to world points and rays, and world points back to screen pixels.
    // Depth is in [0, 1]: 0 is the near plane, 1 is the far plane.
    public static class GltfCameraMath
    {
        // Projects a world point to viewport pixels. Returns false when the point is at or
        // behind the camera plane, where a screen position has no meaning.
        public static bool TryWorldToScreen(Vector3 world, Matrix view, Matrix projection, Viewport viewport,
            out Vector2 screen, out float depth)
        {
            screen = default;
            depth = 0f;
            if (viewport.Width <= 0 || viewport.Height <= 0) return false;

            Vector4 clip = Vector4.Transform(new Vector4(world, 1f), view * projection);
            if (clip.W <= 1e-7f) return false;

            float ndcX = clip.X / clip.W;
            float ndcY = clip.Y / clip.W;
            depth = clip.Z / clip.W;
            screen = new Vector2(
                viewport.X + (ndcX * 0.5f + 0.5f) * viewport.Width,
                viewport.Y + (0.5f - ndcY * 0.5f) * viewport.Height);
            return true;
        }

        // Converts a viewport pixel and a depth in [0, 1] back to a world point.
        public static Vector3 ScreenToWorld(Vector2 screen, Matrix view, Matrix projection, Viewport viewport,
            float depth = 0f)
        {
            if (viewport.Width <= 0 || viewport.Height <= 0)
                throw new ArgumentException("Viewport has no area.", nameof(viewport));

            float ndcX = (screen.X - viewport.X) / viewport.Width * 2f - 1f;
            float ndcY = 1f - (screen.Y - viewport.Y) / viewport.Height * 2f;

            Matrix inverse = Matrix.Invert(view * projection);
            Vector4 world = Vector4.Transform(new Vector4(ndcX, ndcY, depth, 1f), inverse);
            if (MathF.Abs(world.W) < 1e-12f) return new Vector3(world.X, world.Y, world.Z);
            return new Vector3(world.X / world.W, world.Y / world.W, world.Z / world.W);
        }

        // Makes a world-space ray from a viewport pixel. The origin is on the near plane
        // and the direction is normalised. Works with perspective and orthographic cameras.
        public static Ray ScreenPointToRay(Vector2 screen, Matrix view, Matrix projection, Viewport viewport)
        {
            Vector3 nearPoint = ScreenToWorld(screen, view, projection, viewport, 0f);
            Vector3 farPoint = ScreenToWorld(screen, view, projection, viewport, 1f);
            Vector3 direction = farPoint - nearPoint;
            float length = direction.Length();
            if (length < 1e-12f)
                throw new InvalidOperationException("View and projection do not make a valid ray.");
            return new Ray(nearPoint, direction / length);
        }
    }
}
