using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Small orbit camera used by GltfRuntime's basic defaults. It frames a model from its box
    // extents the same way the reference viewer does. Left-drag orbits and the wheel zooms.
    // The app chooses key bindings and calls Move or ToggleProjection.
    public sealed class GltfDefaultCamera
    {
        public Vector3 Target { get; set; }
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float Distance { get; set; } = 5f;
        public float FieldOfView { get; set; } = MathHelper.PiOver4;

        // Perspective is the original view. Orthographic keeps the same framing height at
        // the camera target: the visible height is 2 * Distance * tan(FieldOfView / 2).
        public GltfProjectionMode ProjectionMode { get; set; } = GltfProjectionMode.Perspective;
        public float OrbitSensitivity { get; set; } = 0.01f;
        public float ZoomSensitivity { get; set; } = 0.001f;
        public bool EnableInput { get; set; } = true;

        public BoundingBox Bounds { get; private set; } = new BoundingBox(new Vector3(-1f), new Vector3(1f));
        public float BoundsRadius { get; private set; } = 1f;

        public Vector3 Position
        {
            get
            {
                float cosPitch = MathF.Cos(Pitch);
                Vector3 offset = new Vector3(
                    cosPitch * MathF.Sin(Yaw),
                    MathF.Sin(Pitch),
                    cosPitch * MathF.Cos(Yaw)) * Distance;
                return Target + offset;
            }
        }

        // Sets target and distance from a world-space box and points the camera level.
        public void Frame(BoundingBox bounds, float radius, float aspect)
        {
            Bounds = bounds;
            BoundsRadius = Math.Max(radius, 1e-5f);
            Target = (bounds.Min + bounds.Max) * 0.5f;
            Yaw = 0f;
            Pitch = 0f;
            Distance = CalculateFitDistance(bounds, aspect);
        }

        public float CalculateFitDistance(BoundingBox bounds, float aspect)
        {
            aspect = Math.Max(aspect, 1e-4f);
            float fovY = MathHelper.Clamp(FieldOfView, 0.01f, MathF.PI - 0.01f);
            float fovX = 2f * MathF.Atan(MathF.Tan(fovY * 0.5f) * aspect);

            float halfX = Math.Max(bounds.Max.X - bounds.Min.X, 0f) * 0.5f;
            float halfY = Math.Max(bounds.Max.Y - bounds.Min.Y, 0f) * 0.5f;
            float halfZ = Math.Max(bounds.Max.Z - bounds.Min.Z, 0f) * 0.5f;

            float fitVertical = Math.Max(halfY, 1e-6f) / MathF.Tan(fovY * 0.5f);
            float fitHorizontal = Math.Max(halfX, 1e-6f) / MathF.Tan(fovX * 0.5f);

            // 1.1 leaves a small margin so the model does not touch the frame edge.
            return Math.Max((Math.Max(fitVertical, fitHorizontal) + halfZ) * 1.1f, 1e-4f);
        }

        public void Orbit(float deltaX, float deltaY)
        {
            Yaw -= deltaX * OrbitSensitivity;
            Pitch = MathHelper.Clamp(Pitch - deltaY * OrbitSensitivity, -1.45f, 1.45f);
        }

        public void Zoom(float wheelDelta)
        {
            Distance *= MathF.Exp(-wheelDelta * ZoomSensitivity);
            Distance = MathHelper.Clamp(Distance, BoundsRadius * 0.05f, BoundsRadius * 50f);
        }

        public void Update(MouseState current, MouseState previous, int viewportWidth, int viewportHeight)
        {
            if (!EnableInput) return;

            bool inside = current.X >= 0 && current.Y >= 0 &&
                          current.X < viewportWidth && current.Y < viewportHeight;

            if (inside && current.LeftButton == ButtonState.Pressed)
                Orbit(current.X - previous.X, current.Y - previous.Y);

            int wheel = current.ScrollWheelValue - previous.ScrollWheelValue;
            if (inside && wheel != 0) Zoom(wheel);
        }

        // Moves the orbit target along the camera's view axes: positive right, up, forward.
        // The app chooses key bindings and calls Move with its own step size.
        public void Move(float right, float up, float forward)
        {
            if (right == 0f && up == 0f && forward == 0f) return;

            Vector3 viewForward = Target - Position;
            if (viewForward.LengthSquared() < 1e-12f) return;
            viewForward.Normalize();
            Vector3 viewRight = Vector3.Cross(viewForward, Vector3.Up);
            if (viewRight.LengthSquared() < 1e-12f) viewRight = Vector3.Right;
            else viewRight.Normalize();

            Target += viewForward * forward + viewRight * right + Vector3.Up * up;
        }

        public void ToggleProjection() =>
            ProjectionMode = ProjectionMode == GltfProjectionMode.Perspective
                ? GltfProjectionMode.Orthographic
                : GltfProjectionMode.Perspective;

        public Matrix GetView() => Matrix.CreateLookAt(Position, Target, Vector3.Up);

        public void GetClipPlanes(out float nearPlane, out float farPlane)
        {
            Vector3 position = Position;
            float distance = Vector3.Distance(position, Target);
            float nearest = Math.Max(0f, distance - BoundsRadius);
            float farthest = distance + BoundsRadius;
            nearPlane = Math.Max(BoundsRadius * 0.02f, nearest * 0.5f);
            farPlane = Math.Max(Math.Max(BoundsRadius * 200f, farthest * 1.5f), 100f);
        }

        public Matrix GetProjection(float aspect)
        {
            Vector3 position = Position;
            float distance = Vector3.Distance(position, Target);
            GetClipPlanes(out float nearPlane, out float farPlane);

            if (ProjectionMode == GltfProjectionMode.Orthographic)
            {
                float fov = MathHelper.Clamp(FieldOfView, 0.01f, MathF.PI - 0.01f);
                float height = 2f * Math.Max(distance, 1e-4f) * MathF.Tan(fov * 0.5f);
                return Matrix.CreateOrthographic(height * aspect, height, nearPlane, farPlane);
            }

            return Matrix.CreatePerspectiveFieldOfView(FieldOfView, aspect, nearPlane, farPlane);
        }
    }
}
