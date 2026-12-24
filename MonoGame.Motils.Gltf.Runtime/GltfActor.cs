using System;
using Microsoft.Xna.Framework;

namespace MonoGame.Motils.Gltf.Runtime
{
    // One placed model instance: transform, animation playback and drawing. It wraps a
    // RuntimeModel and adds no renderer logic of its own. An actor created by a GltfRuntime
    // draws with the runtime's renderer and default camera through Draw(). The full
    // RuntimeModel API stays available through Model.
    public sealed class GltfActor : IDisposable
    {
        private readonly RuntimeModel _model;
        private readonly GltfRuntime _runtime;
        private Vector3 _position = Vector3.Zero;
        private Matrix _orientation = Matrix.Identity;
        private Vector3 _scale = Vector3.One;
        private bool _animationSelected;
        private bool _disposed;

        public GltfActor(RuntimeModel model, GltfRuntime runtime = null)
        {
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _runtime = runtime;
        }

        public RuntimeModel Model => _model;
        public GltfRuntime Runtime => _runtime;
        public bool IsDisposed => _disposed;
        public string Name => _model.Name;

        public Vector3 LocalPosition => _position;
        public Matrix OrientationMatrix => _orientation;
        public Vector3 LocalScale => _scale;
        public Matrix World =>
            Matrix.CreateScale(_scale) * _orientation * Matrix.CreateTranslation(_position);

        public int AnimationCount => _model.Animations.Count;
        public bool HasAnimations => _model.Animations.Count > 0;
        public int AnimationIndex => _animationSelected ? _model.CurrentAnimationIndex : -1;
        public bool IsAnimating => _model.IsAnimationPlaying;

        // ---- transform --------------------------------------------------------------------

        public GltfActor Position(Vector3 position)
        {
            _position = position;
            return this;
        }

        public GltfActor Position(float x, float y, float z)
        {
            _position = new Vector3(x, y, z);
            return this;
        }

        public GltfActor Orientation(Matrix orientation)
        {
            _orientation = orientation;
            return this;
        }

        public GltfActor Orientation(Quaternion rotation)
        {
            _orientation = Matrix.CreateFromQuaternion(rotation);
            return this;
        }

        // Creates an orientation whose forward axis points along direction.
        public GltfActor Orientation(Vector3 direction, Vector3 up)
        {
            if (direction.LengthSquared() < 1e-12f) return this;
            _orientation = Matrix.CreateWorld(Vector3.Zero, direction, up);
            return this;
        }

        public GltfActor Rotation(Quaternion rotation) => Orientation(rotation);

        public GltfActor Rotation(float yaw, float pitch, float roll) =>
            Orientation(Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll));

        public GltfActor Scale(float uniformScale)
        {
            _scale = new Vector3(uniformScale);
            return this;
        }

        public GltfActor Scale(float x, float y, float z)
        {
            _scale = new Vector3(x, y, z);
            return this;
        }

        public GltfActor Scale(Vector3 scale)
        {
            _scale = scale;
            return this;
        }

        // ---- animation --------------------------------------------------------------------

        // Selects a clip and shows its first frame. Does nothing when the model has no
        // animations or the index is out of range. Call Animate(true) to play it.
        public GltfActor SelectAnimation(int index)
        {
            if (index < 0 || index >= _model.Animations.Count) return this;

            _model.SelectAnimation(index);
            _animationSelected = true;
            return this;
        }

        // Starts, resumes or pauses playback. Animate(true) on a model with animations
        // selects clip 0 when nothing has been selected yet.
        public GltfActor Animate(bool enabled)
        {
            if (_model.Animations.Count == 0) return this;

            if (!enabled)
            {
                _model.StopAnimation();
                return this;
            }

            if (!_animationSelected)
            {
                _model.SelectAnimation(0);
                _animationSelected = true;
            }

            _model.ResumeAnimation();
            return this;
        }

        // Applies queued model updates, then advances the animation clock. Call once per frame.
        public void Update(GameTime gameTime)
        {
            if (_disposed || _model.IsGpuReleased) return;
            _model.ApplyPendingUpdates();
            _model.Update(gameTime);
        }

        // ---- drawing ----------------------------------------------------------------------

        // Draws with the runtime's renderer and default camera.
        public void Draw()
        {
            if (_disposed) return;
            if (_runtime == null)
            {
                throw new InvalidOperationException(
                    "This actor has no GltfRuntime. Use Draw(renderer, view, projection, cameraPosition) " +
                    "with your own camera, or load the actor through GltfRuntime.");
            }

            _runtime.DrawActor(this);
        }

        // Draws with the runtime's renderer and your own camera.
        public void Draw(Matrix view, Matrix projection, Vector3 cameraPosition)
        {
            if (_disposed) return;
            if (_runtime == null)
            {
                throw new InvalidOperationException(
                    "This actor has no GltfRuntime. Use Draw(renderer, view, projection, cameraPosition).");
            }

            Draw(_runtime.Renderer, view, projection, cameraPosition);
        }

        // Draws with any renderer and your own camera.
        public void Draw(GltfRenderer renderer, Matrix view, Matrix projection, Vector3 cameraPosition)
        {
            if (renderer == null) throw new ArgumentNullException(nameof(renderer));
            if (_disposed || _model.IsGpuReleased) return;
            _model.ApplyPendingUpdates();
            renderer.Draw(_model, view, projection, cameraPosition, World);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _model.ReleaseGpuResources();
        }
    }
}
