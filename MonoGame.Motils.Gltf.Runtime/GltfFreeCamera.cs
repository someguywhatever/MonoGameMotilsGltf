using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Free-flying camera for scene navigation. Yaw and pitch steer the view, and moves go
    // along the camera's own right, up and forward axes. It has perspective and orthographic
    // projection and can frame a bounding box. Input in Update uses W/S/A/D, Space,
    // LeftControl and P (toggles perspective/orthographic), with optional mouse look
    // and wheel zoom.
    public sealed class GltfFreeCamera
    {
        public Vector3 Position { get; set; } = Vector3.Zero;

        // Yaw and pitch are radians. Yaw 0 with pitch 0 looks along -Z (glTF forward).
        public float Yaw { get; set; }
        public float Pitch { get; set; }

        public float FieldOfView { get; set; } = MathHelper.PiOver4;

        // World height seen by the orthographic view. Zoom changes this value.
        public float OrthographicHeight { get; set; } = 4f;

        public float MinOrthographicHeight { get; set; } = 0.05f;
        public float MaxOrthographicHeight { get; set; } = 100000f;

        public float NearPlane { get; set; } = 0.05f;
        public float FarPlane { get; set; } = 1000f;
        public GltfProjectionMode ProjectionMode { get; set; } = GltfProjectionMode.Perspective;

        public float MoveSpeed { get; set; } = 4f;
        public float LookSensitivity { get; set; } = 0.003f;
        public float ZoomSensitivity { get; set; } = 0.001f;
        public bool EnableInput { get; set; } = true;
        private bool _projectionKeyDown;

        public Vector3 Forward
        {
            get
            {
                float cosPitch = MathF.Cos(Pitch);
                return new Vector3(
                    -cosPitch * MathF.Sin(Yaw),
                    -MathF.Sin(Pitch),
                    -cosPitch * MathF.Cos(Yaw));
            }
        }

        public Vector3 Right
        {
            get
            {
                Vector3 right = Vector3.Cross(Forward, Vector3.Up);
                return right.LengthSquared() > 1e-12f ? Vector3.Normalize(right) : Vector3.Right;
            }
        }

        public Vector3 Up
        {
            get
            {
                Vector3 up = Vector3.Cross(Right, Forward);
                return up.LengthSquared() > 1e-12f ? Vector3.Normalize(up) : Vector3.Up;
            }
        }

        public Matrix GetView() => Matrix.CreateLookAt(Position, Position + Forward, Vector3.Up);

        public Matrix GetProjection(float aspect)
        {
            aspect = Math.Max(aspect, 1e-4f);
            float near = Math.Max(NearPlane, 1e-5f);
            float far = Math.Max(FarPlane, near + 1e-4f);

            if (ProjectionMode == GltfProjectionMode.Orthographic)
            {
                float height = MathHelper.Clamp(OrthographicHeight, MinOrthographicHeight, MaxOrthographicHeight);
                return Matrix.CreateOrthographic(height * aspect, height, near, far);
            }

            float fov = MathHelper.Clamp(FieldOfView, 0.01f, MathF.PI - 0.01f);
            return Matrix.CreatePerspectiveFieldOfView(fov, aspect, near, far);
        }

        // Mouse look: positive deltaX (mouse right) turns the view right, positive deltaY
        // (mouse down) looks down.
        public void Look(float deltaX, float deltaY)
        {
            Yaw -= deltaX * LookSensitivity;
            Pitch = MathHelper.Clamp(Pitch + deltaY * LookSensitivity, -1.5f, 1.5f);
        }

        // Moves along the camera's own axes: positive right, up, forward.
        public void Move(float right, float up, float forward)
        {
            if (right == 0f && up == 0f && forward == 0f) return;
            Position += Right * right + Vector3.Up * up + Forward * forward;
        }

        // Wheel zoom. Perspective mode narrows or widens the field of view; orthographic
        // mode changes the visible world height.
        public void Zoom(float wheelDelta)
        {
            if (wheelDelta == 0f) return;

            float factor = MathF.Exp(-wheelDelta * ZoomSensitivity);
            if (ProjectionMode == GltfProjectionMode.Orthographic)
            {
                OrthographicHeight = MathHelper.Clamp(OrthographicHeight * factor,
                    MinOrthographicHeight, MaxOrthographicHeight);
                return;
            }

            FieldOfView = MathHelper.Clamp(FieldOfView * factor, 0.05f, 2.8f);
        }

        // Places the camera in front of a world box and fits the box in view. The view
        // direction does not change. Orthographic mode also sets the visible height.
        public void Frame(BoundingBox bounds, float aspect)
        {
            aspect = Math.Max(aspect, 1e-4f);
            Vector3 center = (bounds.Min + bounds.Max) * 0.5f;
            float radius = Math.Max(Vector3.Distance(bounds.Min, bounds.Max) * 0.5f, 1e-4f);

            if (ProjectionMode == GltfProjectionMode.Orthographic)
            {
                OrthographicHeight = MathHelper.Clamp(radius * 2.2f, MinOrthographicHeight, MaxOrthographicHeight);
                Position = center - Forward * (radius * 2f + Math.Max(NearPlane, 0.05f) * 2f);
                return;
            }

            float fovY = MathHelper.Clamp(FieldOfView, 0.01f, MathF.PI - 0.01f);
            float fovX = 2f * MathF.Atan(MathF.Tan(fovY * 0.5f) * aspect);
            float fit = radius / MathF.Sin(MathF.Min(fovY, fovX) * 0.5f);
            Position = center - Forward * (fit * 1.1f);
        }

        // Per-frame input. Movement is W/S forward and back, A/D strafe, Space up and
        // LeftControl down. P toggles perspective and orthographic projection on a new
        // press. Mouse look turns only when mouseLook is true. The wheel zooms.
        public void Update(float deltaSeconds, KeyboardState keyboard, MouseState current, MouseState previous,
            bool mouseLook = false)
        {
            if (!EnableInput) return;

            bool projectionKeyDown = keyboard.IsKeyDown(Keys.P);
            if (projectionKeyDown && !_projectionKeyDown)
            {
                ProjectionMode = ProjectionMode == GltfProjectionMode.Perspective
                    ? GltfProjectionMode.Orthographic
                    : GltfProjectionMode.Perspective;
            }
            _projectionKeyDown = projectionKeyDown;

            if (mouseLook)
                Look(current.X - previous.X, current.Y - previous.Y);

            float forward = 0f;
            float right = 0f;
            float up = 0f;

            if (keyboard.IsKeyDown(Keys.W)) forward += 1f;
            if (keyboard.IsKeyDown(Keys.S)) forward -= 1f;
            if (keyboard.IsKeyDown(Keys.D)) right += 1f;
            if (keyboard.IsKeyDown(Keys.A)) right -= 1f;
            if (keyboard.IsKeyDown(Keys.Space)) up += 1f;
            if (keyboard.IsKeyDown(Keys.LeftControl)) up -= 1f;

            float step = deltaSeconds > 0f ? deltaSeconds * MoveSpeed : 0f;
            Move(right * step, up * step, forward * step);

            int wheel = current.ScrollWheelValue - previous.ScrollWheelValue;
            if (wheel != 0) Zoom(wheel);
        }
    }
}
