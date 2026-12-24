using System;
using System.Collections.Generic;
using System.IO;
using MonoGame.Motils.Gltf.Core;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace MonoGame.Motils.Gltf.Runtime
{
    // Default setup for a first-time consumer. One call creates the renderer from the
    // compiled shaders packed in this assembly, loads the environment map, sets the
    // showroom look and makes a framed orbit camera. Everything stays reachable:
    // Renderer, Loader, Camera, ModelEffect and DisplayEffect are public, and
    // Game1-style code can keep using the lower-level API directly.
    public sealed class GltfRuntime : IDisposable
    {
        // Basic defaults fit each model to this extent and arrange several actors in a grid.
        private const float DefaultExtent = 1.6f;
        private const float GridCellSize = 2.0f;

        private readonly Effect _modelEffect;
        private readonly Effect _displayEffect;
        private readonly List<GltfActor> _actors = new List<GltfActor>();
        private readonly Dictionary<GltfActor, Vector3> _fitOffsets = new Dictionary<GltfActor, Vector3>();
        private readonly Dictionary<GltfActor, (int Column, int Row)> _gridCells =
            new Dictionary<GltfActor, (int Column, int Row)>();
        private readonly GraphicsDeviceManager _graphics;
        private MouseState _previousMouse;
        private bool _mousePrimed;
        private bool _framePending;
        private bool _cameraFramed;
        private bool _applyingClientSize;
        private bool _multiActorView;
        private bool _disposed;

        public GraphicsDevice GraphicsDevice { get; }
        public GameWindow Window { get; }
        public GLTFLoader Loader { get; }
        public GltfRenderer Renderer { get; }
        public GltfDefaultCamera Camera { get; }
        public Texture2D Environment { get; }
        public Effect ModelEffect => _modelEffect;
        public Effect DisplayEffect => _displayEffect;
        public bool UseBasicDefaults { get; }
        public bool EnableMouseInput { get; }
        public bool EnableDragDrop { get; }
        public bool EnableAutoResize => _graphics != null && Window != null;

        /// <summary>
        /// Multi-actor view, on by default. This is the normal mode for a game: every model
        /// you load stays in the scene, and basic defaults arrange the models in a grid.
        /// Set it to false when the app should act like a web viewer: each new model
        /// replaces the previous one, so only the newest model is shown.
        /// </summary>
        public bool MultiActorView
        {
            get => _multiActorView;
            set
            {
                if (_multiActorView == value) return;
                _multiActorView = value;
                if (value) return;

                GltfActor keep = CurrentActor ?? (_actors.Count > 0 ? _actors[_actors.Count - 1] : null);
                RemoveOtherActors(keep);
                if (UseBasicDefaults) ArrangeGrid();
                _framePending = true;
            }
        }

        public IReadOnlyList<GltfActor> Actors => _actors;
        public GltfActor CurrentActor { get; private set; }
        public event Action<GltfActor> ActorChanged;

        /// <summary>
        /// Creates the runtime with the effects embedded in this assembly, the environment
        /// map, the reference look and a framed orbit camera.
        /// </summary>
        /// <param name="device">Graphics device of the game.</param>
        /// <param name="window">Game window. Needed for mouse input, drag and drop and auto resize.</param>
        /// <param name="useBasicDefaults">
        /// True applies the reference look, environment, camera and automatic model placement.
        /// Basic defaults fit each loaded or dropped model to a 1.6 unit extent, center it,
        /// arrange several models in a grid and start its first animation.
        /// </param>
        /// <param name="enableMouseInput">True makes <c>Update</c> orbit with a left-drag and zoom with the wheel.</param>
        /// <param name="enableDragDrop">True lets dropped .glb files load as new actors.</param>
        /// <param name="environmentPath">Optional path to your own panorama image.</param>
        /// <param name="graphics">
        /// Optional GraphicsDeviceManager. Pass yours (the <c>_graphics</c> field) and the
        /// runtime keeps the back buffer at the window size when the window is resized.
        /// </param>
        /// <param name="multiActorView">
        /// Multi-actor view, on by default. This is the normal mode for a game: every loaded
        /// model stays in the scene and basic defaults arrange the models in a grid. Set it
        /// to false to act like a web viewer: each new model replaces the previous one, so
        /// only the newest model is shown. Also available as the <see cref="MultiActorView"/>
        /// property.
        /// </param>
        public static GltfRuntime DefaultInitialization(GraphicsDevice device, GameWindow window = null,
            bool useBasicDefaults = true, bool enableMouseInput = false, bool enableDragDrop = false,
            string environmentPath = null, GraphicsDeviceManager graphics = null, bool multiActorView = true)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));

            Effect modelEffect = null;
            Effect displayEffect = null;
            Texture2D environment = null;
            GltfRenderer renderer = null;

            try
            {
                modelEffect = CompiledEffects.CreateModelEffect(device);
                displayEffect = CompiledEffects.CreateDisplayEffect(device);
                renderer = new GltfRenderer(device, modelEffect, displayEffect);

                if (useBasicDefaults)
                {
                    renderer.ClearColor = new Color(40, 40, 50);
                    renderer.ToneCurve = 1;
                    renderer.AutoExposure = false;
                    renderer.ExposureScale = 1f;
                    renderer.EnableBloom = false;
                    renderer.EnvironmentIntensity = 1.25f;

                    environment = string.IsNullOrEmpty(environmentPath)
                        ? EnvironmentMap.LoadDefaultEquirect(device)
                        : EnvironmentMap.LoadEquirect(device, environmentPath);
                }
                else if (!string.IsNullOrEmpty(environmentPath))
                {
                    environment = EnvironmentMap.LoadEquirect(device, environmentPath);
                }

                if (environment != null)
                {
                    renderer.EnvironmentRadiance = environment;
                    renderer.EnvironmentDiffuse = environment;
                    // Basic defaults keep the default sun while shadows are on (same look and
                    // shadow light as the demo apps); without it the ground has no cast shadow.
                    // Plain defaults keep the environment only.
                    renderer.EnableDefaultLight = useBasicDefaults && renderer.EnableShadows;
                }
                else
                {
                    renderer.EnableDefaultLight = true;
                }

                return new GltfRuntime(device, window, graphics, modelEffect, displayEffect, renderer,
                    environment, useBasicDefaults, enableMouseInput, enableDragDrop, multiActorView);
            }
            catch
            {
                renderer?.Dispose();
                environment?.Dispose();
                displayEffect?.Dispose();
                modelEffect?.Dispose();
                throw;
            }
        }

        private GltfRuntime(GraphicsDevice device, GameWindow window, GraphicsDeviceManager graphics,
            Effect modelEffect, Effect displayEffect, GltfRenderer renderer, Texture2D environment,
            bool useBasicDefaults, bool enableMouseInput, bool enableDragDrop, bool multiActorView)
        {
            GraphicsDevice = device;
            Window = window;
            _graphics = graphics;
            _modelEffect = modelEffect;
            _displayEffect = displayEffect;
            Renderer = renderer;
            Environment = environment;
            UseBasicDefaults = useBasicDefaults;
            EnableMouseInput = enableMouseInput && window != null;
            EnableDragDrop = enableDragDrop && window != null;
            _multiActorView = multiActorView;
            Camera = new GltfDefaultCamera { EnableInput = EnableMouseInput };

            Loader = new GLTFLoader(device, modelEffect) { Runtime = this };

            if (EnableDragDrop) Window.FileDrop += OnFileDrop;
            if (EnableAutoResize) Window.ClientSizeChanged += OnClientSizeChanged;
        }

        // Loads a model, adds it to Actors and makes it the current actor. With basic
        // defaults the model is fitted to 1.6 units, centered, placed in the grid and its
        // first animation starts. With MultiActorView false the previous actors are removed
        // first, so only the newest model is shown.
        public GltfActor Load(string filePath)
        {
            return Add(Loader.Load(filePath));
        }

        // Adds an actor already loaded from this runtime's Loader. Without basic defaults
        // the actor keeps its current Position, Scale and Orientation. With basic defaults
        // the runtime fits and places it like Load. The actor becomes the current actor.
        public GltfActor Add(GltfActor actor)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));

            if (!MultiActorView) RemoveOtherActors(actor);

            if (!_actors.Contains(actor)) _actors.Add(actor);
            SetCurrentActor(actor);

            if (UseBasicDefaults)
            {
                FitActor(actor);
                ArrangeGrid();
                if (actor.HasAnimations)
                {
                    if (actor.AnimationIndex < 0) actor.SelectAnimation(0);
                    actor.Animate(true);
                }
            }

            _framePending = true;
            return actor;
        }

        // Disposes and removes one actor from Actors. With basic defaults the remaining
        // actors keep their grid cells and the freed cell becomes free for the next actor.
        public bool Remove(GltfActor actor)
        {
            if (actor == null || !_actors.Remove(actor)) return false;

            _fitOffsets.Remove(actor);
            _gridCells.Remove(actor);
            if (ReferenceEquals(CurrentActor, actor))
            {
                CurrentActor = _actors.Count > 0 ? _actors[_actors.Count - 1] : null;
                ActorChanged?.Invoke(CurrentActor);
            }

            actor.Dispose();
            if (UseBasicDefaults) ArrangeGrid();
            _framePending = true;
            return true;
        }

        // Fits it to a 1.6 unit extent, centers it at the origin and stores the fit offset.
        // Basic defaults call this for each loaded model, then start its first animation.
        // Public so apps can reuse the same fit for their own actors.
        public void FitActor(GltfActor actor)
        {
            if (actor == null || actor.Model == null) return;

            ModelBounds.Result bounds = ModelBounds.Compute(actor.Model);
            Vector3 size = bounds.Box.Max - bounds.Box.Min;
            float maxExtent = Math.Max(size.X, Math.Max(size.Y, size.Z));
            float scale = maxExtent > 1e-6f ? DefaultExtent / maxExtent : 1f;
            Vector3 center = (bounds.Box.Min + bounds.Box.Max) * 0.5f;

            actor.Scale(scale);
            actor.Orientation(Matrix.Identity);
            Vector3 offset = -center * scale;
            _fitOffsets[actor] = offset;
            actor.Position(offset);
        }

        // Places each actor in a grid cell on the ground plane, one model per cell. The grid
        // grows outward from the origin: actors keep their cell and only new actors take a
        // free cell. Basic defaults call this after each add or remove. Public so apps can
        // place actors they added or moved themselves.
        public void ArrangeGrid()
        {
            int count = _actors.Count;
            if (count == 0)
            {
                _gridCells.Clear();
                return;
            }

            HashSet<(int Column, int Row)> used = new HashSet<(int Column, int Row)>();
            foreach (KeyValuePair<GltfActor, (int Column, int Row)> entry in _gridCells)
            {
                if (_actors.Contains(entry.Key)) used.Add(entry.Value);
            }

            int nextCell = 0;
            for (int i = 0; i < count; i++)
            {
                GltfActor actor = _actors[i];
                if (!_fitOffsets.TryGetValue(actor, out Vector3 offset))
                {
                    FitActor(actor);
                    offset = _fitOffsets[actor];
                }

                if (!_gridCells.TryGetValue(actor, out (int Column, int Row) cell))
                {
                    do
                    {
                        cell = GridCellAt(nextCell++);
                    }
                    while (used.Contains(cell));
                    _gridCells[actor] = cell;
                    used.Add(cell);
                }

                float x = cell.Column * GridCellSize;
                float z = cell.Row * GridCellSize;
                actor.Position(offset + new Vector3(x, 0f, z));
            }

            // Drop cells of actors that are no longer in the list.
            List<GltfActor> stale = null;
            foreach (GltfActor actor in _gridCells.Keys)
            {
                if (_actors.Contains(actor)) continue;
                stale ??= new List<GltfActor>();
                stale.Add(actor);
            }
            if (stale != null)
            {
                foreach (GltfActor actor in stale) _gridCells.Remove(actor);
            }

            _framePending = true;
        }

        // Cell of one grid index. Indices walk a square spiral from the origin, so cell 0 is
        // the origin and later cells only fill free ground around the existing ones.
        private static (int Column, int Row) GridCellAt(int index)
        {
            int column = 0;
            int row = 0;
            int stepX = 1;
            int stepZ = 0;
            int segmentLength = 1;
            int segmentPassed = 0;
            int segmentCount = 0;

            for (int i = 0; i < index; i++)
            {
                column += stepX;
                row += stepZ;
                segmentPassed++;
                if (segmentPassed < segmentLength) continue;

                segmentPassed = 0;
                segmentCount++;
                if (segmentCount % 2 == 0) segmentLength++;
                int nextX = -stepZ;
                int nextZ = stepX;
                stepX = nextX;
                stepZ = nextZ;
            }

            return (column, row);
        }

        // Frames the camera on one actor's current placement, or on all actors when actor
        // is null. Called automatically on the first draw after Load or a dropped file.
        public void FrameCamera(GltfActor actor = null)
        {
            FrameCamera(actor, false);
        }

        private void FrameCamera(GltfActor actor, bool keepOrbit)
        {
            if (actor == null && _actors.Count == 0) actor = CurrentActor;
            if (actor?.Model == null && _actors.Count == 0) return;

            BoundingBox box = actor != null && actor.Model != null
                ? TransformBox(ModelBounds.Compute(actor.Model).Box, actor.World)
                : ComputeActorsBounds();
            if (box.Min.X > box.Max.X) return;

            float radius = Vector3.Distance(box.Min, box.Max) * 0.5f;
            float yaw = Camera.Yaw;
            float pitch = Camera.Pitch;
            Camera.Frame(box, radius, GraphicsDevice.Viewport.AspectRatio);
            if (keepOrbit && _cameraFramed)
            {
                Camera.Yaw = yaw;
                Camera.Pitch = pitch;
            }
            _cameraFramed = true;
        }

        private BoundingBox ComputeActorsBounds()
        {
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);

            foreach (GltfActor actor in _actors)
            {
                if (actor?.Model == null) continue;
                BoundingBox box = TransformBox(ModelBounds.Compute(actor.Model).Box, actor.World);
                min = Vector3.Min(min, box.Min);
                max = Vector3.Max(max, box.Max);
            }

            return new BoundingBox(min, max);
        }

        // Applies queued model updates for every actor on the calling thread. Called at the
        // start of Update and Draw, so GPU work happens on the thread that owns the device.
        // Returns the number of updates applied.
        public int FlushUpdates()
        {
            int applied = 0;
            foreach (GltfActor actor in _actors)
                if (actor?.Model != null && !actor.Model.IsGpuReleased) applied += actor.Model.ApplyPendingUpdates();
            if (CurrentActor != null && !_actors.Contains(CurrentActor) && !CurrentActor.Model.IsGpuReleased)
                applied += CurrentActor.Model.ApplyPendingUpdates();
            return applied;
        }

        // Makes a debug line overlay that draws with this runtime's device. The caller
        // owns it and disposes it. See GltfDebugOverlay for layers and options.
        public GltfDebugOverlay CreateDebugOverlay()
        {
            return new GltfDebugOverlay(GraphicsDevice);
        }

        // Picks the nearest visible actor and mesh under a viewport pixel with the default
        // camera. Returns null when nothing is hit. See GltfPicker.Pick for options.
        public GltfPickHit Pick(Vector2 screenPosition, GltfPickOptions options = null)
        {
            return GltfPicker.Pick(this, screenPosition, options);
        }

        // Updates the default camera input when mouse input is on. Call once per frame.
        // Actor animation clocks advance in GltfActor.Update.
        public void Update(GameTime gameTime)
        {
            if (_disposed) return;
            FlushUpdates();
            if (Window == null || !Camera.EnableInput) return;
            UpdateMouseInput(Mouse.GetState());
        }

        // Same as Update(GameTime), but uses the supplied mouse state instead of
        // Mouse.GetState(). Use it for recorded input or a fake mouse that must not touch
        // the desktop. Call once per frame.
        public void Update(GameTime gameTime, MouseState mouse)
        {
            if (_disposed) return;
            FlushUpdates();
            if (Window == null || !Camera.EnableInput) return;
            UpdateMouseInput(mouse);
        }

        private void UpdateMouseInput(MouseState mouse)
        {
            if (!_mousePrimed)
            {
                _previousMouse = mouse;
                _mousePrimed = true;
            }
            else
            {
                Camera.Update(mouse, _previousMouse, GraphicsDevice.Viewport.Width,
                    GraphicsDevice.Viewport.Height);
                _previousMouse = mouse;
            }
        }

        // Draws all actors in one scene with the default camera. Each actor keeps its own
        // Position, Scale, Orientation and animation.
        public void Draw()
        {
            if (_disposed) return;
            FlushUpdates();

            if (_actors.Count == 0)
            {
                if (CurrentActor != null) DrawActor(CurrentActor);
                else
                {
                    GraphicsDevice.SetRenderTarget(null);
                    GraphicsDevice.Clear(Renderer.ClearColor);
                }
                return;
            }

            if (_framePending)
            {
                FrameCamera(null, true);
                _framePending = false;
            }

            float aspect = GraphicsDevice.Viewport.AspectRatio;
            Matrix view = Camera.GetView();
            Matrix projection = Camera.GetProjection(aspect);
            Renderer.Draw(_actors, view, projection, Camera.Position);
        }

        internal void DrawActor(GltfActor actor)
        {
            if (_disposed || actor?.Model == null || actor.Model.IsGpuReleased) return;

            if (_framePending)
            {
                FrameCamera(actor, true);
                _framePending = false;
            }

            float aspect = GraphicsDevice.Viewport.AspectRatio;
            Matrix view = Camera.GetView();
            Matrix projection = Camera.GetProjection(aspect);
            actor.Draw(Renderer, view, projection, Camera.Position);
        }

        private void SetCurrentActor(GltfActor actor)
        {
            if (ReferenceEquals(CurrentActor, actor)) return;

            CurrentActor = actor;
            ActorChanged?.Invoke(actor);
        }

        private void RemoveOtherActors(GltfActor keep)
        {
            for (int i = _actors.Count - 1; i >= 0; i--)
            {
                GltfActor actor = _actors[i];
                if (ReferenceEquals(actor, keep)) continue;

                _actors.RemoveAt(i);
                _fitOffsets.Remove(actor);
                actor.Dispose();
            }

            // In single-actor view the remaining actor starts again at the origin.
            _gridCells.Clear();
        }

        private void OnClientSizeChanged(object sender, EventArgs e)
        {
            ResizeToWindow();
        }

        // Keeps the back buffer at the window size so models do not stretch. Basic setup
        // calls this from Window.ClientSizeChanged when DefaultInitialization gets a
        // GraphicsDeviceManager. Public so apps can call it after their own resize.
        public void ResizeToWindow()
        {
            if (_disposed || Window == null || _graphics == null || _applyingClientSize) return;

            int width = Math.Max(320, Window.ClientBounds.Width);
            int height = Math.Max(240, Window.ClientBounds.Height);
            if (width == _graphics.PreferredBackBufferWidth &&
                height == _graphics.PreferredBackBufferHeight) return;

            _applyingClientSize = true;
            try
            {
                _graphics.PreferredBackBufferWidth = width;
                _graphics.PreferredBackBufferHeight = height;
                _graphics.ApplyChanges();
            }
            finally
            {
                _applyingClientSize = false;
            }
        }

        // Each dropped file adds a new actor. Dropping one file several times or several
        // files at once gives several actors placed with Position, Scale and Orientation.
        // With MultiActorView false each drop replaces the previous model.
        private void OnFileDrop(object sender, FileDropEventArgs e)
        {
            if (e.Files == null) return;

            foreach (string file in e.Files)
            {
                if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) continue;

                try
                {
                    GltfActor actor = Load(file);
                    if (actor.HasAnimations) actor.SelectAnimation(0).Animate(true);
                }
                catch (Exception ex)
                {
                    Log.Line($"[runtime] could not load dropped file '{file}': {ex.Message}");
                }
            }
        }

        private static BoundingBox TransformBox(BoundingBox box, Matrix transform)
        {
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? box.Min.X : box.Max.X,
                    (i & 2) == 0 ? box.Min.Y : box.Max.Y,
                    (i & 4) == 0 ? box.Min.Z : box.Max.Z);
                Vector3 point = Vector3.Transform(corner, transform);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            return new BoundingBox(min, max);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (Window != null)
            {
                if (EnableDragDrop) Window.FileDrop -= OnFileDrop;
                if (EnableAutoResize) Window.ClientSizeChanged -= OnClientSizeChanged;
            }

            GltfActor current = CurrentActor;
            CurrentActor = null;
            foreach (GltfActor actor in _actors) actor.Dispose();
            if (current != null && !_actors.Contains(current)) current.Dispose();
            _actors.Clear();
            _fitOffsets.Clear();
            _gridCells.Clear();

            // Every actor has released its uses; dispose the shared pool's leftovers.
            Loader?.Dispose();

            Renderer?.Dispose();
            Environment?.Dispose();
            _displayEffect?.Dispose();
            _modelEffect?.Dispose();
        }
    }
}
