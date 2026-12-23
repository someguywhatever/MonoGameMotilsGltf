using MonoGame.Motils.Gltf.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MonoGame.Motils.Gltf.Demo.OpenGL
{
    // Demo application. Window, camera, input, loop and sample models live here; loading,
    // GPU resources, playback and rendering come from MonoGame.Motils.Gltf.Runtime.
    public class Game1 : Game
    {
        // Each actor is resized to this largest extent and placed in a row along X.
        private const float ActorTargetExtent = 1.6f;
        private const float ActorGap = 0.4f;

        private static readonly string[] DefaultSampleNames =
        {
            "ShowcaseDemo03.glb",
            "ShowcaseDemo.glb",
            "ShowcaseDemo02.glb",
            "SkinnedMetalRoughTest.glb",
            "GlassOrderTest.glb",
            "SyntheticFoldTest.glb",
            "SimpleInstancingRts.glb",
            "ReferenceGrid.glb",
            "SkinnedNormalMapTest.glb"
        };

        private readonly GraphicsDeviceManager _graphics;
        private readonly List<string> _modelPaths = new List<string>();
        private readonly List<GltfActor> _actors = new List<GltfActor>();
        private bool _pathsFromArgs;
        private int _modelIndex;
        private float _rowCursorX;

        private GLTFLoader _loader;
        private GltfRenderer _renderer;
        private Texture2D _environment;

        private KeyboardState _previousKeys;
        private MouseState _previousMouse;
        private bool _applyingClientSize;

        private readonly GltfDefaultCamera _camera = new GltfDefaultCamera();
        private Vector2 _mousePressPosition;
        private bool _mousePressMoved;
        private GltfDebugOverlay _selectionOverlay;
        private GltfPickHit _selectedHit;

        private readonly string _screenshotPath;
        private readonly string _logPath;
        private readonly string _environmentPath;
        private readonly int _screenshotFrames = 6;
        private readonly float? _seekTime;
        private readonly bool _autoplay;
        private readonly bool _enablePointLights = true;
        private readonly bool _enableShadows = true;
        private readonly bool _showGround = true;
        private readonly bool _enableBloom;
        private readonly float _bloomThreshold = 1f;
        private int _renderedFrames;

        public Game1(string[] args)
        {
            bool pauseRequested = false;
            bool autoplayRequested = false;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (arg == "--screenshot" && i + 1 < args.Length)
                    {
                        _screenshotPath = Path.GetFullPath(args[++i]);
                    }
                    else if (arg == "--frames" && i + 1 < args.Length &&
                             int.TryParse(args[++i], out int frames) && frames > 0)
                    {
                        _screenshotFrames = frames;
                    }
                    else if (arg == "--anim-time" && i + 1 < args.Length &&
                             float.TryParse(args[++i], NumberStyles.Float,
                                 CultureInfo.InvariantCulture, out float time))
                    {
                        _seekTime = time;
                    }
                    else if (arg == "--env" && i + 1 < args.Length)
                    {
                        _environmentPath = Path.GetFullPath(args[++i]);
                    }
                    else if (arg == "--pause")
                    {
                        pauseRequested = true;
                    }
                    else if (arg == "--autoplay")
                    {
                        autoplayRequested = true;
                    }
                    else if (arg == "--no-point-lights")
                    {
                        _enablePointLights = false;
                    }
                    else if (arg == "--no-shadows")
                    {
                        _enableShadows = false;
                    }
                    else if (arg == "--no-ground")
                    {
                        _showGround = false;
                    }
                    else if (arg == "--bloom")
                    {
                        _enableBloom = true;
                    }
                    else if (arg == "--bloom-threshold" && i + 1 < args.Length &&
                             float.TryParse(args[++i], NumberStyles.Float,
                                 CultureInfo.InvariantCulture, out float bloomThreshold))
                    {
                        _bloomThreshold = bloomThreshold;
                    }
                    else if (!string.IsNullOrWhiteSpace(arg))
                    {
                        _modelPaths.Add(arg);
                        _pathsFromArgs = true;
                    }
                }
            }

            if (_screenshotPath != null) _logPath = _screenshotPath + ".log";
            _autoplay = autoplayRequested ||
                        (!pauseRequested && !_seekTime.HasValue && _screenshotPath == null);

            if (string.IsNullOrEmpty(_environmentPath))
            {
                _environmentPath = Path.Combine(AppContext.BaseDirectory,
                    "Assets", "Images", "Default", "Eqr_004_sanGiuseppeBridge.png");
            }

            _graphics = new GraphicsDeviceManager(this)
            {
                GraphicsProfile = GraphicsProfile.HiDef,
                PreferredDepthStencilFormat = DepthFormat.Depth16,
                PreferredBackBufferWidth = 1280,
                PreferredBackBufferHeight = 720
            };
            Content.RootDirectory = "Content";
            Window.AllowUserResizing = true;
            IsMouseVisible = true;
        }

        protected override void Initialize()
        {
            Window.ClientSizeChanged += OnClientSizeChanged;
            base.Initialize();
        }

        private void OnClientSizeChanged(object sender, EventArgs e)
        {
            if (_applyingClientSize) return;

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

        protected override void LoadContent()
        {
            _loader = new GLTFLoader(GraphicsDevice);
            Effect modelEffect = Content.Load<Effect>("MonoGame.Motils.Gltf/GltfEffect");
            Effect displayEffect = Content.Load<Effect>("MonoGame.Motils.Gltf/DisplayEffect");
            _renderer = new GltfRenderer(GraphicsDevice, modelEffect, displayEffect)
            {
                // Same backdrop, tone curve, exposure and IBL defaults as the reference viewer.
                ClearColor = new Color(40, 40, 50),
                ToneCurve = 1,
                AutoExposure = false,
                ExposureScale = 1f,
                // Bloom is off unless --bloom is passed; there is no key for it. Lower the
                // threshold with --bloom-threshold <value> (for example 0.2) to see the halo.
                EnableBloom = _enableBloom,
                BloomThreshold = _bloomThreshold,
                EnvironmentIntensity = 1.25f,
                EnablePointLights = _enablePointLights,
                // Directional shadow pass and default ground quad. Turn them off with
                // EnableShadows / ShowGround, or --no-shadows / --no-ground on the command line.
                EnableShadows = _enableShadows,
                ShowGround = _showGround
            };
            _selectionOverlay = new GltfDebugOverlay(GraphicsDevice) { DepthTest = false };
            _selectionOverlay.Options.Bounds = true;
            _selectionOverlay.Options.Wireframe = true;
            WriteLog($"[options] shadows={(_enableShadows ? "on" : "off")} ground={(_showGround ? "on" : "off")} " +
                     $"bloom={(_enableBloom ? "on" : "off")} bloomThreshold={_bloomThreshold.ToString("G", CultureInfo.InvariantCulture)}");

            _environment = EnvironmentMap.LoadEquirect(GraphicsDevice, _environmentPath);
            if (_environment != null)
            {
                _renderer.EnvironmentRadiance = _environment;
                _renderer.EnvironmentDiffuse = _environment;
                // The default sun gives the shadow pass a light; --no-shadows keeps IBL only.
                _renderer.EnableDefaultLight = _enableShadows;
                WriteLog($"[env] {Path.GetFileName(_environmentPath)} {_environment.Width}x{_environment.Height} " +
                         $"{_environment.LevelCount} mips");
            }
            else
            {
                _renderer.EnableDefaultLight = true;
                WriteLog($"[env] could not load '{_environmentPath}', using default light");
            }

            // Every dropped file adds a new actor. Dropping the same model again proves
            // several actors of one model; dropping several files proves several models.
            Window.FileDrop += (_, drop) =>
            {
                if (drop.Files == null || drop.Files.Length == 0) return;
                foreach (string file in drop.Files)
                    if (!string.IsNullOrWhiteSpace(file) && File.Exists(file))
                        AddModel(file);
            };

            if (_modelPaths.Count == 0) CollectSampleModels();

            if (_modelPaths.Count > 0)
            {
                if (_pathsFromArgs)
                {
                    foreach (string path in _modelPaths) AddModel(path);
                }
                else
                {
                    AddModel(_modelPaths[0]);
                }
            }
            else
            {
                UpdateTitle();
            }
        }

        private void CollectSampleModels()
        {
            string folder = Path.Combine(AppContext.BaseDirectory, "SampleModels");
            if (!Directory.Exists(folder)) return;

            foreach (string name in DefaultSampleNames)
            {
                string path = Path.Combine(folder, name);
                if (File.Exists(path)) _modelPaths.Add(path);
            }

            if (_modelPaths.Count > 0) return;

            string[] files = Directory.GetFiles(folder, "*.glb");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            _modelPaths.AddRange(files);
        }

        // Loads one actor, resizes it to ActorTargetExtent and places it at the right end
        // of the row. Each actor owns its own model, so the same file can be added again.
        private GltfActor AddModel(string path)
        {
            GltfActor actor;
            try
            {
                actor = _loader.Load(path);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[test] could not load '{path}': {ex.Message}");
                WriteLog($"[test] load failed '{path}': {ex.Message}");
                Window.Title = $"MonoGame.Motils.Gltf.Demo.OpenGL - load failed: {Path.GetFileName(path)}";
                return null;
            }

            ModelBounds.Result bounds = ModelBounds.Compute(actor.Model);
            float modelRadius = Math.Max(bounds.Sphere.Radius, 1e-5f);
            Vector3 size = bounds.Box.Max - bounds.Box.Min;
            float maxExtent = Math.Max(size.X, Math.Max(size.Y, size.Z));
            float scale = maxExtent > 1e-6f ? ActorTargetExtent / maxExtent : 1f;

            Vector3 center = (bounds.Box.Min + bounds.Box.Max) * 0.5f;
            float halfWidth = Math.Max(size.X * scale * 0.5f, 0.05f);
            float centerX = _actors.Count == 0 ? 0f : _rowCursorX + ActorGap + halfWidth;
            _rowCursorX = centerX + halfWidth;

            Vector3 position = new Vector3(centerX, 0f, 0f) - center * scale;
            actor.Scale(scale);
            actor.Orientation(Matrix.Identity);
            actor.Position(position);
            _actors.Add(actor);

            // The reference frames a model from its rest pose before any clip seek or playback.
            ResetCamera();

            if (actor.Model.Animations.Count > 0)
            {
                if (_seekTime.HasValue)
                {
                    actor.Model.SeekAnimation(_seekTime.Value);
                    WriteLog($"[anim] seek '{actor.Model.AnimationName(actor.Model.CurrentAnimationIndex)}' " +
                             $"to {_seekTime.Value.ToString(CultureInfo.InvariantCulture)}s");
                }
                else if (_autoplay)
                {
                    actor.Model.PlayAnimation(0);
                }
            }

            WriteLog($"[model] {Path.GetFileName(path)} meshes={actor.Model.Meshes.Count} " +
                     $"animations={actor.Model.Animations.Count} lights={actor.Model.Lights.Count} " +
                     $"bounds min {F(bounds.Box.Min)} max {F(bounds.Box.Max)} radius {modelRadius.ToString("F3", CultureInfo.InvariantCulture)}");
            WriteLog($"[actor] {_actors.Count} {Path.GetFileName(path)} scale {scale.ToString("F3", CultureInfo.InvariantCulture)} " +
                     $"position {F(position)}");
            WriteLog($"[camera] target {F(_camera.Target)} zoom {_camera.Distance.ToString("F3", CultureInfo.InvariantCulture)}");

            UpdateTitle();
            return actor;
        }

        private void UpdateTitle()
        {
            if (_actors.Count == 0)
            {
                Window.Title = "MonoGame.Motils.Gltf.Demo.OpenGL - pass a .glb path or drop a model";
                return;
            }

            Window.Title = $"MonoGame.Motils.Gltf.Demo.OpenGL - {_actors.Count} actor(s) " +
                           "(Tab/Right add model, Left remove last, Enter play/pause, R reset camera, " +
                           "W/A/S/D/Space/Ctrl move camera, P projection, click pick, H shadows, G ground, Esc exit)";
        }

        private static string F(Vector3 v) =>
            v.X.ToString("F3", CultureInfo.InvariantCulture) + " " +
            v.Y.ToString("F3", CultureInfo.InvariantCulture) + " " +
            v.Z.ToString("F3", CultureInfo.InvariantCulture);

        private void ResetCamera()
        {
            if (_actors.Count == 0)
            {
                _camera.Target = Vector3.Zero;
                _camera.Yaw = 0f;
                _camera.Pitch = 0f;
                _camera.Distance = 5f;
                return;
            }

            BoundingBox bounds = ComputeSceneBounds();
            Vector3 extent = bounds.Max - bounds.Min;
            float radius = Math.Max(extent.Length() * 0.5f, 1e-5f);
            float aspect = GraphicsDevice.Viewport.Width / (float)Math.Max(1, GraphicsDevice.Viewport.Height);
            _camera.Frame(bounds, radius, aspect);
        }

        private BoundingBox ComputeSceneBounds()
        {
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);

            foreach (GltfActor actor in _actors)
            {
                BoundingBox box = TransformBox(ModelBounds.Compute(actor.Model).Box, actor.World);
                min = Vector3.Min(min, box.Min);
                max = Vector3.Max(max, box.Max);
            }

            return min.X > max.X ? new BoundingBox(new Vector3(-1f), new Vector3(1f)) : new BoundingBox(min, max);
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

        private void WriteLog(string message)
        {
            Console.WriteLine("[test] " + message);
            if (_logPath == null) return;
            try { File.AppendAllText(_logPath, message + Environment.NewLine); }
            catch { }
        }

        protected override void Update(GameTime gameTime)
        {
            KeyboardState keys = Keyboard.GetState();
            MouseState mouse = Mouse.GetState();

            if (keys.IsKeyDown(Keys.Escape))
            {
                Exit();
                return;
            }

            if (WasPressed(keys, Keys.Tab) || WasPressed(keys, Keys.Right))
                AddNextModel();
            if (WasPressed(keys, Keys.Left))
                RemoveLastActor();

            if (_actors.Count > 0)
            {
                if (WasPressed(keys, Keys.Enter))
                {
                    foreach (GltfActor actor in _actors)
                        ToggleAnimation(actor);
                }

                if (WasPressed(keys, Keys.R))
                    ResetCamera();

                UpdateCameraKeys(keys, gameTime);

                if (WasPressed(keys, Keys.H))
                {
                    _renderer.EnableShadows = !_renderer.EnableShadows;
                    WriteLog($"[render] shadows {(_renderer.EnableShadows ? "on" : "off")}");
                }

                if (WasPressed(keys, Keys.G))
                {
                    _renderer.ShowGround = !_renderer.ShowGround;
                    WriteLog($"[render] ground {(_renderer.ShowGround ? "on" : "off")}");
                }

                foreach (GltfActor actor in _actors)
                    actor.Update(gameTime);
            }

            _camera.Update(mouse, _previousMouse, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
            UpdateClickPicking(mouse);
            _previousKeys = keys;
            _previousMouse = mouse;

            base.Update(gameTime);
        }

        private bool WasPressed(KeyboardState keys, Keys key) =>
            keys.IsKeyDown(key) && _previousKeys.IsKeyUp(key);

        // The demo owns its key map. The camera only exposes actions.
        private void UpdateCameraKeys(KeyboardState keys, GameTime gameTime)
        {
            if (WasPressed(keys, Keys.P))
            {
                _camera.ToggleProjection();
                WriteLog($"[camera] projection {(_camera.ProjectionMode == GltfProjectionMode.Orthographic ? "orthographic" : "perspective")}");
            }

            float forward = (keys.IsKeyDown(Keys.W) ? 1f : 0f) - (keys.IsKeyDown(Keys.S) ? 1f : 0f);
            float right = (keys.IsKeyDown(Keys.D) ? 1f : 0f) - (keys.IsKeyDown(Keys.A) ? 1f : 0f);
            float up = (keys.IsKeyDown(Keys.Space) ? 1f : 0f) - (keys.IsKeyDown(Keys.LeftControl) ? 1f : 0f);
            if (forward == 0f && right == 0f && up == 0f) return;

            float delta = MathF.Min(MathF.Max((float)gameTime.ElapsedGameTime.TotalSeconds, 0f), 0.1f);
            float step = MathF.Max(_camera.Distance * 0.5f, 0.5f) * delta;
            _camera.Move(right * step, up * step, forward * step);
        }

        private void AddNextModel()
        {
            if (_modelPaths.Count == 0) return;

            _modelIndex = (_modelIndex + 1) % _modelPaths.Count;
            AddModel(_modelPaths[_modelIndex]);
        }

        private void RemoveLastActor()
        {
            if (_actors.Count == 0) return;

            GltfActor last = _actors[_actors.Count - 1];
            _actors.RemoveAt(_actors.Count - 1);
            last.Dispose();
            if (_selectedHit != null && ReferenceEquals(_selectedHit.Actor, last))
                _selectedHit = null;

            _rowCursorX = _actors.Count > 0 ? ComputeSceneBounds().Max.X : 0f;
            ResetCamera();
            UpdateTitle();
        }

        private static void ToggleAnimation(GltfActor actor)
        {
            RuntimeModel model = actor.Model;
            if (model.Animations.Count == 0) return;

            if (model.IsAnimationPlaying)
            {
                model.StopAnimation();
            }
            else if (model.CurrentAnimationIndex < 0)
            {
                model.PlayAnimation(0);
            }
            else
            {
                model.ResumeAnimation();
            }
        }

        private void UpdateClickPicking(MouseState mouse)
        {
            bool inside = mouse.X >= 0 && mouse.Y >= 0 &&
                          mouse.X < GraphicsDevice.Viewport.Width && mouse.Y < GraphicsDevice.Viewport.Height;

            if (mouse.LeftButton == ButtonState.Pressed && _previousMouse.LeftButton == ButtonState.Released)
            {
                _mousePressPosition = new Vector2(mouse.X, mouse.Y);
                _mousePressMoved = false;
            }
            else if (mouse.LeftButton == ButtonState.Pressed)
            {
                Vector2 delta = new Vector2(mouse.X, mouse.Y) - _mousePressPosition;
                if (delta.LengthSquared() > 9f) _mousePressMoved = true;
            }
            else if (mouse.LeftButton == ButtonState.Released && _previousMouse.LeftButton == ButtonState.Pressed)
            {
                if (!_mousePressMoved && inside && _actors.Count > 0)
                    PickAtScreen(new Vector2(mouse.X, mouse.Y));
            }
        }

        private void PickAtScreen(Vector2 screenPosition)
        {
            Viewport viewport = GraphicsDevice.Viewport;
            Matrix view = _camera.GetView();
            Matrix projection = _camera.GetProjection(viewport.AspectRatio);
            Ray ray = GltfCameraMath.ScreenPointToRay(screenPosition, view, projection, viewport);
            GltfPickHit hit = GltfPicker.Pick(_actors, ray);
            _selectedHit = hit;
            if (hit == null)
            {
                WriteLog($"[pick] screen=({screenPosition.X.ToString("F0", CultureInfo.InvariantCulture)},{screenPosition.Y.ToString("F0", CultureInfo.InvariantCulture)}) none");
                return;
            }

            int actorIndex = _actors.IndexOf(hit.Actor);
            WriteLog($"[pick] screen=({screenPosition.X.ToString("F0", CultureInfo.InvariantCulture)},{screenPosition.Y.ToString("F0", CultureInfo.InvariantCulture)}) " +
                     $"actor={actorIndex + 1} mesh={hit.MeshIndex} '{hit.Mesh?.Name}' instance={hit.InstanceIndex} " +
                     $"triangle={hit.TriangleIndex} distance={hit.Distance.ToString("F3", CultureInfo.InvariantCulture)}");
        }

        protected override void Draw(GameTime gameTime)
        {
            if (_actors.Count == 0 || _renderer == null)
            {
                GraphicsDevice.SetRenderTarget(null);
                GraphicsDevice.Clear(new Color(30, 30, 40));
                base.Draw(gameTime);
                return;
            }

            Viewport viewport = GraphicsDevice.Viewport;
            float aspect = viewport.AspectRatio;
            Vector3 cameraPosition = _camera.Position;
            _camera.GetClipPlanes(out float nearPlane, out float farPlane);
            Matrix view = _camera.GetView();
            Matrix projection = _camera.GetProjection(aspect);

            _renderer.Draw(_actors, view, projection, cameraPosition);
            if (_selectedHit != null && _selectionOverlay != null)
            {
                _selectionOverlay.Clear();
                _selectionOverlay.Add(_selectedHit);
                RenderTarget2D frameTarget = _renderer.FrameTarget;
                if (frameTarget != null && _selectionOverlay.LineCount > 0)
                {
                    GraphicsDevice.SetRenderTarget(frameTarget);
                    GraphicsDevice.Viewport = new Viewport(0, 0, frameTarget.Width, frameTarget.Height);
                    _selectionOverlay.Draw(view, projection);
                    GraphicsDevice.SetRenderTarget(null);
                    GraphicsDevice.Viewport = viewport;
                }
            }

            _renderedFrames++;
            if (_screenshotPath != null && _renderedFrames >= _screenshotFrames)
            {
                CaptureScreenshot(cameraPosition, nearPlane, farPlane);
                Exit();
            }

            base.Draw(gameTime);
        }

        private void CaptureScreenshot(Vector3 cameraPosition, float nearPlane, float farPlane)
        {
            try
            {
                string folder = Path.GetDirectoryName(_screenshotPath);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

                RenderTarget2D frame = _renderer.FrameTarget;
                using (var stream = File.Create(_screenshotPath))
                    frame.SaveAsPng(stream, frame.Width, frame.Height);

                WriteLog($"[screenshot] {_screenshotPath} ({frame.Width}x{frame.Height}) " +
                         $"zoom {_camera.Distance.ToString("F3", CultureInfo.InvariantCulture)} " +
                         $"near {nearPlane.ToString("G4", CultureInfo.InvariantCulture)} " +
                         $"far {farPlane.ToString("G4", CultureInfo.InvariantCulture)} " +
                         $"eye {F(cameraPosition)} draws {_renderer.LastDrawCalls} batched {_renderer.LastBatchedMeshes}");
            }
            catch (Exception ex)
            {
                WriteLog($"[screenshot] failed: {ex.Message}");
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (GltfActor actor in _actors)
                    actor.Dispose();
                _actors.Clear();
                _selectedHit = null;
                _selectionOverlay?.Dispose();
                _selectionOverlay = null;

                _renderer?.Dispose();
                _renderer = null;
                _environment?.Dispose();
                _environment = null;
            }

            base.Dispose(disposing);
        }
    }
}

