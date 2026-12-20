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
    // showroom look and makes a framed orbit camera. Load a model, place it and draw it.
    // Everything stays reachable: Renderer, Loader, Camera, ModelEffect and DisplayEffect
    // are public, and Game1-style code can keep using the lower-level API directly.
    public sealed class GltfRuntime : IDisposable
    {
        private readonly Effect _modelEffect;
        private readonly Effect _displayEffect;
        private readonly List<GltfActor> _actors = new List<GltfActor>();
        private MouseState _previousMouse;
        private bool _mousePrimed;
        private bool _framePending;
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
        public IReadOnlyList<GltfActor> Actors => _actors;
        public GltfActor CurrentActor { get; private set; }
        public event Action<GltfActor> ActorChanged;

        // Basic defaults on: built-in environment, reference look and a framed orbit camera.
        // Mouse camera input and drag and drop are opt-in: pass enableMouseInput: true and/or
        // enableDragDrop: true (a window is required for both). The package never reads the
        // keyboard.
        public static GltfRuntime DefaultInitialization(GraphicsDevice device, GameWindow window = null,
            bool useBasicDefaults = true, bool enableMouseInput = false, bool enableDragDrop = false,
            string environmentPath = null)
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

                return new GltfRuntime(device, window, modelEffect, displayEffect, renderer,
                    environment, useBasicDefaults, enableMouseInput, enableDragDrop);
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

        private GltfRuntime(GraphicsDevice device, GameWindow window, Effect modelEffect,
            Effect displayEffect, GltfRenderer renderer, Texture2D environment,
            bool useBasicDefaults, bool enableMouseInput, bool enableDragDrop)
        {
            GraphicsDevice = device;
            Window = window;
            _modelEffect = modelEffect;
            _displayEffect = displayEffect;
            Renderer = renderer;
            Environment = environment;
            UseBasicDefaults = useBasicDefaults;
            EnableMouseInput = enableMouseInput && window != null;
            EnableDragDrop = enableDragDrop && window != null;
            Camera = new GltfDefaultCamera { EnableInput = EnableMouseInput };

            Loader = new GLTFLoader(device, modelEffect) { Runtime = this };

            if (EnableDragDrop) Window.FileDrop += OnFileDrop;
        }

        // Loads a model, adds it to Actors and makes it the current actor. Earlier actors
        // stay in Actors and are drawn too. Place each actor with Position, Scale and
        // Orientation. Call Animate(true) to start its first animation.
        public GltfActor Load(string filePath)
        {
            return Add(Loader.Load(filePath));
        }

        // Adds an actor already loaded from this runtime's Loader. The actor is placed at
        // its current Position, Scale and Orientation and becomes the current actor.
        public GltfActor Add(GltfActor actor)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            if (!_actors.Contains(actor)) _actors.Add(actor);
            SetCurrentActor(actor);
            _framePending = true;
            return actor;
        }

        // Disposes and removes one actor from Actors.
        public bool Remove(GltfActor actor)
        {
            if (actor == null || !_actors.Remove(actor)) return false;

            if (ReferenceEquals(CurrentActor, actor))
            {
                CurrentActor = _actors.Count > 0 ? _actors[_actors.Count - 1] : null;
                ActorChanged?.Invoke(CurrentActor);
            }

            actor.Dispose();
            _framePending = true;
            return true;
        }

        // Frames the camera on one actor's current placement, or on all actors when actor
        // is null. Called automatically on the first draw after Load or a dropped file.
        public void FrameCamera(GltfActor actor = null)
        {
            if (actor == null && _actors.Count == 0) actor = CurrentActor;
            if (actor?.Model == null && _actors.Count == 0) return;

            BoundingBox box = actor != null && actor.Model != null
                ? TransformBox(ModelBounds.Compute(actor.Model).Box, actor.World)
                : ComputeActorsBounds();
            if (box.Min.X > box.Max.X) return;

            float radius = Vector3.Distance(box.Min, box.Max) * 0.5f;
            Camera.Frame(box, radius, GraphicsDevice.Viewport.AspectRatio);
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

        // Updates the default camera input when mouse input is on. Call once per frame.
        // Actor animation clocks advance in GltfActor.Update.
        public void Update(GameTime gameTime)
        {
            if (_disposed || Window == null || !Camera.EnableInput) return;

            MouseState mouse = Mouse.GetState();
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
                FrameCamera();
                _framePending = false;
            }

            float aspect = GraphicsDevice.Viewport.AspectRatio;
            Matrix view = Camera.GetView();
            Matrix projection = Camera.GetProjection(aspect);
            Renderer.Draw(_actors, view, projection, Camera.Position);
        }

        internal void DrawActor(GltfActor actor)
        {
            if (_disposed || actor?.Model == null) return;

            if (_framePending)
            {
                FrameCamera(actor);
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

        // Each dropped file adds a new actor. Dropping one file several times or several
        // files at once gives several actors placed with Position, Scale and Orientation.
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

            if (Window != null && EnableDragDrop) Window.FileDrop -= OnFileDrop;

            GltfActor current = CurrentActor;
            CurrentActor = null;
            foreach (GltfActor actor in _actors) actor.Dispose();
            if (current != null && !_actors.Contains(current)) current.Dispose();
            _actors.Clear();

            Renderer?.Dispose();
            Environment?.Dispose();
            _displayEffect?.Dispose();
            _modelEffect?.Dispose();
        }
    }
}
