using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.Runtime;
using SysNum = System.Numerics;

namespace MonoGame.Motils.Gltf.Demo.SelectionProof
{
    // Small GPU proof scene for the selection helpers. It loads one model into two actors,
    // makes real picks, and builds selections from hits, elements, region, lasso and brush
    // picks. It draws highlight lines and overlay text on the GPU and saves PNG snapshots:
    //   00_scene_clean.png               scene with no overlay
    //   01_mesh_highlight_text.png       mesh selection highlight and text labels
    //   02_element_highlight_text.png    vertex, edge and triangle highlights and labels
    //   03_region_locks_text.png         brush, lasso and region picks, locks, groups
    //
    // --interactive runs a live window with simple mouse controls instead of the scripted
    // proof stages. It draws the selection highlight lines and world-anchored text every
    // frame and writes action lines to selection.log:
    //   left click        pick a mesh under the cursor (empty space clears the selection)
    //   Shift + left click  add or remove the picked mesh in the selection
    //   right button drag   brush select mesh vertices, painting as the cursor moves
    //   mouse wheel         change the brush radius (10 to 240 pixels)
    //   L key               lock or unlock the active target
    //   U key               unlock all locked targets at once
    //   C key               clear the unlocked selection
    // --interactive-check runs the same live input handler with fake mouse and keyboard
    // states (no real input), writes pass or fail lines to selection.log and exits.
    // Usage: MonoGame.Motils.Gltf.Demo.SelectionProof [--interactive | --interactive-check] [--out <folder>] [--model <glb path>]
    public sealed class SelectionDemoGame : Game
    {
        private const int BackBufferWidth = 1280;
        private const int BackBufferHeight = 720;

        private readonly GraphicsDeviceManager _graphics;
        private readonly string _modelPath;
        private readonly string _outputDirectory;
        private readonly List<GltfActor> _actors = new List<GltfActor>();
        private readonly List<string> _pendingLog = new List<string>();
        private readonly bool _interactive;
        private readonly bool _interactiveCheck;

        private StreamWriter _log;
        private GltfRuntime _runtime;
        private GLTFLoader _loader;
        private GltfDebugOverlay _overlay;
        private SpriteFont _font;
        private Texture2D _fontTexture;
        private GltfFreeCamera _camera;
        private Matrix _view;
        private Matrix _projection;
        private Vector3 _cameraPosition;
        private Viewport _viewport;
        private GltfActor _actorA;
        private GltfActor _actorB;
        private GltfPickHit _hitA;
        private GltfPickHit _hitB;
        private Vector2 _screenA;
        private Vector2 _screenB;
        private Color[] _clean;
        private int _failures;
        private int _stage;
        private bool _finished;
        private GltfSelection _selection;
        private SpriteBatch _presentBatch;
        private MouseState _previousMouse;
        private KeyboardState _previousKeyboard;
        private bool _mousePrimed;
        private float _brushRadius = 60f;
        private Vector2 _lastBrushPoint;
        private bool _hasBrushPoint;
        private string _lastTitle;

        public bool Failed => _failures > 0;

        public SelectionDemoGame(string[] args)
        {
            _graphics = new GraphicsDeviceManager(this)
            {
                PreferredBackBufferWidth = BackBufferWidth,
                PreferredBackBufferHeight = BackBufferHeight,
                GraphicsProfile = GraphicsProfile.HiDef,
                PreferredDepthStencilFormat = DepthFormat.Depth16,
                SynchronizeWithVerticalRetrace = true
            };

            _modelPath = Path.Combine(AppContext.BaseDirectory, "SampleModels", "RigSkinTest.glb");
            _outputDirectory = Path.Combine(Environment.CurrentDirectory, "selection-output");
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--out" && i + 1 < args.Length) _outputDirectory = args[++i];
                else if (args[i] == "--model" && i + 1 < args.Length) _modelPath = args[++i];
                else if (args[i] == "--interactive") _interactive = true;
                else if (args[i] == "--interactive-check")
                {
                    _interactive = true;
                    _interactiveCheck = true;
                }
            }

            IsMouseVisible = true;
        }

        protected override void Initialize()
        {
            Window.Title = "MonoGame.Motils.Gltf Selection Proof";
            base.Initialize();
        }

        protected override void LoadContent()
        {
            Directory.CreateDirectory(_outputDirectory);
            _log = new StreamWriter(Path.Combine(_outputDirectory, "selection.log"), false) { AutoFlush = true };
            foreach (string line in _pendingLog) _log.WriteLine(line);
            _pendingLog.Clear();

            WriteLog("[selection] demo start");
            WriteLog($"[selection] model={_modelPath}");
            WriteLog($"[selection] output={Path.GetFullPath(_outputDirectory)}");
            WriteLog($"[selection] adapter='{GraphicsDevice.Adapter.Description}' profile={GraphicsDevice.GraphicsProfile}");
            WriteLog($"[selection] viewport={GraphicsDevice.Viewport.Width}x{GraphicsDevice.Viewport.Height}");

            _font = RuntimeFont.Create(GraphicsDevice, out _fontTexture);
            _runtime = GltfRuntime.DefaultInitialization(
                GraphicsDevice,
                Window,
                useBasicDefaults: true,
                enableMouseInput: false,
                enableDragDrop: false,
                graphics: _graphics);
            _loader = _runtime.Loader;
            _viewport = GraphicsDevice.Viewport;
            _overlay = new GltfDebugOverlay(GraphicsDevice)
            {
                DepthTest = false,
                Font = _font
            };
            _overlay.Options.SelectionPointSize = 0.07f;

            GltfDocument document = GltfDocument.Load(_modelPath);
            RuntimeModel modelA = _loader.Load(document.Model);
            RuntimeModel modelB = _loader.Load(document.Model);
            WriteLog($"[selection] runtime meshes={modelA.Meshes.Count} textures={modelA.Textures.Count} " +
                     $"animations={modelA.Animations.Count}");
            WriteLog($"[selection] overlay font=runtime bitmap lineSpacing={_font.LineSpacing} spacing={_font.Spacing}");

            ModelBounds.Result bounds = ModelBounds.Compute(modelA);
            Vector3 size = bounds.Box.Max - bounds.Box.Min;
            float extent = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            float scale = extent > 1e-6f ? 1.8f / extent : 1f;
            Vector3 center = (bounds.Box.Min + bounds.Box.Max) * 0.5f;
            Vector3 offset = -center * scale;

            _actorA = new GltfActor(modelA, _runtime)
                .Scale(scale)
                .Orientation(Matrix.Identity)
                .Position(offset + new Vector3(-1.35f, 0f, 0f));
            _actorB = new GltfActor(modelB, _runtime)
                .Scale(scale)
                .Orientation(Matrix.Identity)
                .Position(offset + new Vector3(1.35f, 0f, 0f));
            _actors.Add(_actorA);
            _actors.Add(_actorB);

            BoundingBox boxA = TransformBox(bounds.Box, _actorA.World);
            BoundingBox boxB = TransformBox(bounds.Box, _actorB.World);
            BoundingBox combined = BoundingBox.CreateMerged(boxA, boxB);

            float aspect = _viewport.Width / (float)_viewport.Height;
            _camera = new GltfFreeCamera
            {
                ProjectionMode = GltfProjectionMode.Perspective,
                FieldOfView = MathHelper.PiOver4,
                Yaw = 0.42f,
                Pitch = 0.26f
            };
            _camera.Frame(combined, aspect);
            _view = _camera.GetView();
            _projection = _camera.GetProjection(aspect);
            _cameraPosition = _camera.Position;
            WriteLog($"[selection] camera position={F(_cameraPosition)} yaw={_camera.Yaw:F3} pitch={_camera.Pitch:F3}");

            if (_interactive)
            {
                _selection = new GltfSelection();
                _presentBatch = new SpriteBatch(GraphicsDevice);
                WriteLog("[selection] live mode controls: left click picks a mesh, Shift+left click toggles a mesh, " +
                         "right drag brushes vertices, mouse wheel changes the brush radius, L locks or unlocks the " +
                         "active target, U unlocks all targets, C clears the selection");
                WriteLog($"[selection] live brush radius={_brushRadius:F0}");
                UpdateTitle();
            }
        }

        // Live mode reads the mouse and keyboard for selection only. The camera stays fixed.
        protected override void Update(GameTime gameTime)
        {
            if (_interactive && !_finished)
            {
                try
                {
                    if (!_interactiveCheck) UpdateInteractive(Mouse.GetState(), Keyboard.GetState());
                }
                catch (Exception ex)
                {
                    Fail(ex);
                }

                if (_finished)
                {
                    Exit();
                    return;
                }
            }

            base.Update(gameTime);
        }

        // One stage runs per frame, and each stage renders at most once. The game loop
        // presents between frames, which real GPU targets need. In live mode the frame is
        // drawn and presented every loop instead.
        protected override void Draw(GameTime gameTime)
        {
            if (_interactive)
            {
                if (!_finished)
                {
                    try
                    {
                        if (_interactiveCheck) RunInteractiveCheckStage();
                        else DrawInteractive();
                    }
                    catch (Exception ex)
                    {
                        Fail(ex);
                    }

                    if (_finished) Exit();
                }
                return;
            }

            if (!_finished)
            {
                try
                {
                    RunStage();
                }
                catch (Exception ex)
                {
                    Fail(ex);
                }

                if (_finished) Exit();
                return;
            }

            base.Draw(gameTime);
        }

        private void Fail(Exception ex)
        {
            Check(false, "unexpected exception: " + ex.GetType().Name + ": " + ex.Message);
            WriteLog("[selection] exception stack:" + Environment.NewLine + ex);
            Finish();
        }

        // ---- live mouse controls -----------------------------------------------------------

        private void UpdateInteractive(MouseState mouse, KeyboardState keyboard)
        {
            if (_selection == null) return;
            if (!_mousePrimed)
            {
                _previousMouse = mouse;
                _previousKeyboard = keyboard;
                _mousePrimed = true;
                return;
            }

            bool inside = mouse.X >= 0 && mouse.Y >= 0 &&
                          mouse.X < _viewport.Width && mouse.Y < _viewport.Height;
            bool leftClicked = mouse.LeftButton == ButtonState.Pressed &&
                               _previousMouse.LeftButton == ButtonState.Released;
            bool rightHeld = mouse.RightButton == ButtonState.Pressed;
            bool shift = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
            var cursor = new Vector2(mouse.X, mouse.Y);

            if (inside && leftClicked)
            {
                if (shift) ToggleAt(cursor);
                else PickAt(cursor);
                UpdateTitle();
            }

            int scroll = mouse.ScrollWheelValue - _previousMouse.ScrollWheelValue;
            if (scroll != 0)
            {
                _brushRadius = MathHelper.Clamp(_brushRadius + Math.Sign(scroll) * 10f, 10f, 240f);
                WriteLog($"[selection] live brush radius={_brushRadius:F0}");
                UpdateTitle();
            }

            if (rightHeld && inside)
            {
                if (!_hasBrushPoint || Vector2.DistanceSquared(cursor, _lastBrushPoint) >= 1f)
                {
                    BrushAt(cursor);
                    _lastBrushPoint = cursor;
                    _hasBrushPoint = true;
                }
            }
            else
            {
                _hasBrushPoint = false;
            }

            if (IsNewKey(keyboard, _previousKeyboard, Keys.L))
            {
                ToggleLockActive();
                UpdateTitle();
            }

            if (IsNewKey(keyboard, _previousKeyboard, Keys.U))
            {
                UnlockAll();
                UpdateTitle();
            }

            if (IsNewKey(keyboard, _previousKeyboard, Keys.C))
            {
                _selection.Clear();
                WriteLog($"[selection] live clear selected={_selection.Count} locked={_selection.LockedCount}");
                UpdateTitle();
            }

            _previousMouse = mouse;
            _previousKeyboard = keyboard;
        }

        private void PickAt(Vector2 cursor)
        {
            Ray ray = GltfCameraMath.ScreenPointToRay(cursor, _view, _projection, _viewport);
            GltfPickHit hit = GltfPicker.Pick(_actors, ray);
            if (hit == null)
            {
                _selection.Clear();
                WriteLog($"[selection] live pick at {F(cursor)} hit nothing; selected={_selection.Count}");
                return;
            }

            _selection.Select(GltfSelectionTarget.FromHit(hit));
            WriteLog($"[selection] live pick at {F(cursor)} actor={HitActorName(hit.Actor)} mesh='{hit.MeshName}' " +
                     $"node='{hit.NodeName}' triangle={hit.TriangleIndex} selected={_selection.Count}");
        }

        private void ToggleAt(Vector2 cursor)
        {
            Ray ray = GltfCameraMath.ScreenPointToRay(cursor, _view, _projection, _viewport);
            GltfPickHit hit = GltfPicker.Pick(_actors, ray);
            if (hit == null)
            {
                WriteLog($"[selection] live toggle at {F(cursor)} hit nothing; selected={_selection.Count}");
                return;
            }

            bool selected = _selection.Toggle(GltfSelectionTarget.FromHit(hit));
            WriteLog($"[selection] live toggle at {F(cursor)} actor={HitActorName(hit.Actor)} mesh='{hit.MeshName}' " +
                     $"node='{hit.NodeName}' selected={selected} count={_selection.Count}");
        }

        private void BrushAt(Vector2 cursor)
        {
            var options = new GltfRegionOptions { Mode = GltfRegionMode.Vertex };
            List<GltfSelectionTarget> painted = GltfPicker.PickBrush(_actors, cursor, _brushRadius,
                _view, _projection, _viewport, options);
            int added = _selection.AddRange(painted);
            if (added == 0) return;
            WriteLog($"[selection] live brush at {F(cursor)} radius={_brushRadius:F0} painted={painted.Count} " +
                     $"added={added} selected={_selection.Count}");
        }

        // Locks or unlocks the active target. A locked target stays selected when C clears.
        private void ToggleLockActive()
        {
            GltfSelectionTarget active = _selection.Active;
            if (active == null)
            {
                WriteLog($"[selection] live lock key pressed with no active target; selected={_selection.Count}");
                return;
            }

            if (_selection.IsLocked(active))
            {
                _selection.Unlock(active);
                WriteLog($"[selection] live unlock active target mesh='{active.Mesh?.Name}' " +
                         $"node='{active.Node?.Name}' locked={_selection.LockedCount}");
            }
            else
            {
                _selection.Lock(active);
                WriteLog($"[selection] live lock active target mesh='{active.Mesh?.Name}' " +
                         $"node='{active.Node?.Name}' locked={_selection.LockedCount}");
            }
        }

        // Unlocks every locked target at once. The targets stay selected.
        private void UnlockAll()
        {
            int locked = _selection.LockedCount;
            if (locked == 0)
            {
                WriteLog($"[selection] live unlock all key pressed with no locked target; selected={_selection.Count}");
                return;
            }

            _selection.ClearLocks();
            WriteLog($"[selection] live unlock all removed {locked} locks; selected={_selection.Count} " +
                     $"locked={_selection.LockedCount}");
        }

        private void UpdateTitle()
        {
            int count = _selection?.Count ?? 0;
            int locked = _selection?.LockedCount ?? 0;
            string title = $"Selection Proof | brush radius {_brushRadius:F0} | selected {count} | " +
                           (locked > 0 ? $"locked {locked} | " : string.Empty) +
                           "left click pick, Shift+left click toggle, right drag brush, wheel radius, L lock, U unlock all, C clear";
            if (title == _lastTitle) return;
            _lastTitle = title;
            Window.Title = title;
        }

        // ---- live self-check with fake input ------------------------------------------------

        private void RunInteractiveCheckStage()
        {
            switch (_stage)
            {
                case 0:
                    InteractiveCheckSetup();
                    break;
                case 1:
                    InteractiveCheckPick();
                    break;
                case 2:
                    InteractiveCheckToggle();
                    break;
                case 3:
                    InteractiveCheckLock();
                    break;
                case 4:
                    InteractiveCheckWheelAndBrush();
                    break;
                case 5:
                    InteractiveCheckClear();
                    break;
                default:
                    Finish();
                    break;
            }
        }

        private void InteractiveCheckSetup()
        {
            WriteLog("[selection] live check 0: fake input setup");
            _screenA = ScreenPointForActor(_actorA);
            _screenB = ScreenPointForActor(_actorB);
            WriteLog($"[selection] live check sample screen points A={F(_screenA)} B={F(_screenB)}");
            UpdateInteractive(FakeMouse((int)MathF.Round(_screenA.X), (int)MathF.Round(_screenA.Y),
                ButtonState.Released, ButtonState.Released, 0), new KeyboardState());
            Check(_mousePrimed, "fake mouse and keyboard states are primed");
            DrawInteractive();
            _clean = ReadFramePixels();
            Check(_clean != null && _clean.Length == _viewport.Width * _viewport.Height,
                $"live clean frame has {_clean?.Length ?? 0} pixels");
            DrawInteractive();
            int repeatDiff = CountDifferentPixels(_clean, ReadFramePixels());
            WriteLog($"[selection] live check clean frame repeat difference={repeatDiff}");
            _stage = 1;
        }

        private void InteractiveCheckPick()
        {
            WriteLog("[selection] live check 1: fake left click pick");
            int x = (int)MathF.Round(_screenA.X);
            int y = (int)MathF.Round(_screenA.Y);
            UpdateInteractive(FakeMouse(x, y, ButtonState.Pressed, ButtonState.Released, 0), new KeyboardState());
            GltfSelectionTarget target = _selection.Count > 0 ? _selection.Targets[0] : null;
            Check(_selection.Count == 1 && target != null && ReferenceEquals(target.Actor, _actorA),
                $"fake left click at ({x},{y}) selects {_selection.Count} target on actor A");
            Check(target != null && target.IsValid && target.HasMesh && target.HasNode,
                $"picked target is valid with mesh='{target?.Mesh?.Name}' node='{target?.Node?.Name}'");

            DrawInteractive();
            WriteLog($"[selection] live check pick overlay lines={_overlay.LineCount} texts={_overlay.TextCount}");
            Check(_overlay.LineCount > 0 && _overlay.TextCount == 1,
                "picked mesh draws highlight lines and one label with mesh, node and elements");
            int diff = CountDifferentPixels(_clean, ReadFramePixels());
            WriteLog($"[selection] live check pick pixel difference={diff}");
            Check(diff > 200, $"picked mesh highlight and label changed {diff} pixels on the GPU target");
            _stage = 2;
        }

        private void InteractiveCheckToggle()
        {
            WriteLog("[selection] live check 2: fake Shift+left click toggle");
            int bx = (int)MathF.Round(_screenB.X);
            int by = (int)MathF.Round(_screenB.Y);
            var shift = new KeyboardState(Keys.LeftShift);

            UpdateInteractive(FakeMouse(bx, by, ButtonState.Released, ButtonState.Released, 0), shift);
            UpdateInteractive(FakeMouse(bx, by, ButtonState.Pressed, ButtonState.Released, 0), shift);
            Check(_selection.Count == 2 && _selection.Targets.Any(t => ReferenceEquals(t.Actor, _actorB)),
                $"fake Shift+left click at ({bx},{by}) adds actor B, selection={_selection.Count}");

            UpdateInteractive(FakeMouse(bx, by, ButtonState.Released, ButtonState.Released, 0), shift);
            UpdateInteractive(FakeMouse(bx, by, ButtonState.Pressed, ButtonState.Released, 0), shift);
            Check(_selection.Count == 1 && ReferenceEquals(_selection.Targets[0].Actor, _actorA),
                $"second fake Shift+left click removes actor B again, selection={_selection.Count}");
            _stage = 3;
        }

        private void InteractiveCheckLock()
        {
            WriteLog("[selection] live check 3: fake L key lock and unlock");
            int ax = (int)MathF.Round(_screenA.X);
            int ay = (int)MathF.Round(_screenA.Y);
            GltfSelectionTarget active = _selection.Active;
            Check(active != null && ReferenceEquals(active.Actor, _actorA),
                "active target is the mesh on actor A before the lock key");
            if (active == null)
            {
                _stage = 4;
                return;
            }

            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState());
            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState(Keys.L));
            Check(_selection.IsLocked(active) && _selection.LockedCount == 1,
                $"fake L key locks the active target mesh='{active.Mesh?.Name}' locked={_selection.LockedCount}");

            DrawInteractive();
            GltfSelectionGroup lockedGroup = _selection.GetGroups().FirstOrDefault();
            string lockedLabel = lockedGroup != null ? SelectionGroupLabel(lockedGroup) : string.Empty;
            WriteLog($"[selection] live check lock overlay lines={_overlay.LineCount} texts={_overlay.TextCount} " +
                     $"label='{lockedLabel}'");
            Check(lockedLabel.Contains("(LOCKED)"), "overlay label text shows the lock");
            Check(_overlay.TextCount == 2, $"locked selection draws {_overlay.TextCount} labels: group and locked count");

            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState());
            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState(Keys.C));
            Check(_selection.Count == 1 && _selection.IsLocked(active),
                "fake C key keeps the locked target selected");

            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState());
            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState(Keys.L));
            Check(!_selection.IsLocked(active) && _selection.LockedCount == 0 && _selection.Count == 1,
                "second fake L key unlocks the active target");
            DrawInteractive();
            GltfSelectionGroup unlockedGroup = _selection.GetGroups().FirstOrDefault();
            string unlockedLabel = unlockedGroup != null ? SelectionGroupLabel(unlockedGroup) : string.Empty;
            WriteLog($"[selection] live check unlock label='{unlockedLabel}' texts={_overlay.TextCount}");
            Check(!unlockedLabel.Contains("(LOCKED)"), "unlocked label text has no lock mark");
            Check(_overlay.TextCount == 1, "unlocked selection draws no locked count label");

            // Lock the active target again, then use U to unlock every target at once.
            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState());
            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState(Keys.L));
            Check(_selection.IsLocked(active) && _selection.LockedCount == 1,
                $"fake L key locks the active target again, locked={_selection.LockedCount}");
            DrawInteractive();
            Check(_overlay.TextCount == 2, "locked selection draws the locked count label before U");

            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState());
            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState(Keys.U));
            Check(_selection.LockedCount == 0 && !_selection.IsLocked(active) && _selection.Count == 1,
                $"fake U key unlocks all targets, locked={_selection.LockedCount} selected={_selection.Count}");
            DrawInteractive();
            Check(_overlay.TextCount == 1, "unlocked selection drops the locked count label after U");
            _stage = 4;
        }

        private void InteractiveCheckWheelAndBrush()
        {
            WriteLog("[selection] live check 4: fake mouse wheel and right drag brush");
            int ax = (int)MathF.Round(_screenA.X);
            int ay = (int)MathF.Round(_screenA.Y);
            int bx = (int)MathF.Round(_screenB.X);
            int by = (int)MathF.Round(_screenB.Y);
            float radius = _brushRadius;

            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 120), new KeyboardState());
            WriteLog($"[selection] live check fake wheel up radius {radius:F0}->{_brushRadius:F0}");
            Check(MathF.Abs(_brushRadius - (radius + 10f)) < 0.01f,
                $"fake mouse wheel up grows the brush radius to {_brushRadius:F0}");
            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState());
            Check(MathF.Abs(_brushRadius - radius) < 0.01f,
                $"fake mouse wheel down returns the brush radius to {_brushRadius:F0}");

            if (!TryScreenPointForFirstVertex(_actorA, out Vector2 vertexA, out int vertexIndexA) ||
                !TryScreenPointForFirstVertex(_actorB, out Vector2 vertexB, out int vertexIndexB))
            {
                Check(false, "no visible vertex found for the brush check");
                _stage = 5;
                return;
            }
            WriteLog($"[selection] live check brush points actorA vertex {vertexIndexA} at {F(vertexA)}, " +
                     $"actorB vertex {vertexIndexB} at {F(vertexB)}");

            // Clear the earlier mesh picks so the brush result is easy to count.
            UpdateInteractive(FakeMouse(ax, ay, ButtonState.Released, ButtonState.Released, 0), new KeyboardState(Keys.C));
            Check(_selection.Count == 0, $"fake C key clears before the brush check, selection={_selection.Count}");

            int vx = (int)MathF.Round(vertexA.X);
            int vy = (int)MathF.Round(vertexA.Y);
            UpdateInteractive(FakeMouse(vx, vy, ButtonState.Released, ButtonState.Pressed, 0), new KeyboardState());
            int firstPress = _selection.Count;
            GltfSelectionGroup firstGroup = _selection.GetGroups().FirstOrDefault();
            Check(firstPress > 0, $"fake right press at ({vx},{vy}) brushes {firstPress} vertex targets");
            Check(firstGroup != null && firstGroup.Vertices.Count > 0 && !firstGroup.WholeMesh &&
                  ReferenceEquals(firstGroup.Actor, _actorA),
                $"brush group has {firstGroup?.Vertices.Count ?? 0} vertices on actor A mesh '{firstGroup?.Mesh?.Name}'");

            int wx = (int)MathF.Round(vertexB.X);
            int wy = (int)MathF.Round(vertexB.Y);
            UpdateInteractive(FakeMouse(wx, wy, ButtonState.Released, ButtonState.Pressed, 0), new KeyboardState());
            IReadOnlyList<GltfSelectionGroup> groups = _selection.GetGroups();
            Check(_selection.Count > firstPress && groups.Count >= 2,
                $"fake right drag to ({wx},{wy}) paints more vertices, selection={_selection.Count} groups={groups.Count}");
            Check(groups.Any(g => ReferenceEquals(g.Actor, _actorB) && g.Vertices.Count > 0),
                "right drag painted vertex targets on actor B");
            UpdateInteractive(FakeMouse(wx, wy, ButtonState.Released, ButtonState.Released, 0), new KeyboardState());

            DrawInteractive();
            WriteLog($"[selection] live check brush overlay lines={_overlay.LineCount} texts={_overlay.TextCount}");
            Check(_overlay.LineCount > 0 && _overlay.TextCount == groups.Count,
                $"brushed mesh copies draw {_overlay.TextCount} labels for {groups.Count} groups");
            int diff = CountDifferentPixels(_clean, ReadFramePixels());
            WriteLog($"[selection] live check brush pixel difference={diff}");
            Check(diff > 200, $"brushed vertices and labels changed {diff} pixels on the GPU target");
            _stage = 5;
        }

        private void InteractiveCheckClear()
        {
            WriteLog("[selection] live check 5: fake C key clear");
            int bx = (int)MathF.Round(_screenB.X);
            int by = (int)MathF.Round(_screenB.Y);
            UpdateInteractive(FakeMouse(bx, by, ButtonState.Released, ButtonState.Released, 0), new KeyboardState(Keys.C));
            Check(_selection.Count == 0, $"fake C key clears the selection to {_selection.Count} targets");

            DrawInteractive();
            Check(_overlay.LineCount == 0 && _overlay.TextCount == 0,
                "cleared selection leaves no highlight lines or labels");
            Color[] cleared = ReadFramePixels();
            DrawInteractive();
            int repeatDiff = CountDifferentPixels(cleared, ReadFramePixels());
            WriteLog($"[selection] live check cleared frame repeat difference={repeatDiff}");
            _stage = 6;
        }

        private bool TryScreenPointForFirstVertex(GltfActor actor, out Vector2 screen, out int vertexIndex)
        {
            screen = default;
            vertexIndex = -1;
            if (actor?.Model == null) return false;
            for (int m = 0; m < actor.Model.Meshes.Count; m++)
            {
                RuntimeMesh mesh = actor.Model.Meshes[m];
                if (mesh?.Vertices == null) continue;
                Matrix copyWorld = GltfInspection.MeshCopyWorld(mesh, actor.World, 0);
                for (int i = 0; i < mesh.Vertices.Length; i++)
                {
                    Vector3 world = Vector3.Transform(MeshVertexPosition(mesh, i), copyWorld);
                    if (GltfCameraMath.TryWorldToScreen(world, _view, _projection, _viewport,
                            out Vector2 point, out _) &&
                        point.X >= 0f && point.X < _viewport.Width &&
                        point.Y >= 0f && point.Y < _viewport.Height)
                    {
                        screen = point;
                        vertexIndex = i;
                        return true;
                    }
                }
            }
            return false;
        }

        private Color[] ReadFramePixels()
        {
            RenderTarget2D frame = _runtime.Renderer.FrameTarget;
            if (frame == null) return null;
            var pixels = new Color[frame.Width * frame.Height];
            frame.GetData(pixels);
            return pixels;
        }

        private static MouseState FakeMouse(int x, int y, ButtonState left, ButtonState right, int scroll)
        {
            return new MouseState(x, y, scroll, left, ButtonState.Released, right,
                ButtonState.Released, ButtonState.Released);
        }

        private void DrawInteractive()
        {
            if (_selection == null) return;

            _overlay.Clear();
            if (_selection.HasSelection)
            {
                _overlay.Add(_selection);
                AddSelectionLabels();
            }

            _runtime.Renderer.Draw(_actors, _view, _projection, _cameraPosition);
            RenderTarget2D frame = _runtime.Renderer.FrameTarget;
            if (frame == null) return;

            // Draw the overlay on the finished frame, then copy that frame to the window.
            GraphicsDevice.SetRenderTarget(frame);
            GraphicsDevice.Viewport = new Viewport(0, 0, frame.Width, frame.Height);
            _overlay.Draw(_view, _projection);
            GraphicsDevice.SetRenderTarget(null);
            GraphicsDevice.Viewport = _viewport;

            _presentBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            _presentBatch.Draw(frame, new Rectangle(0, 0, _viewport.Width, _viewport.Height), Color.White);
            _presentBatch.End();
        }

        // Adds one label per selected mesh copy: mesh name, node name and element counts.
        private void AddSelectionLabels()
        {
            IReadOnlyList<GltfSelectionGroup> groups = _selection.GetGroups();
            for (int i = 0; i < groups.Count; i++)
            {
                GltfSelectionGroup group = groups[i];
                if (group.Actor == null || group.Mesh == null) continue;
                GltfSelectionTarget groupTarget = GltfSelectionTarget.FromMesh(group.Actor, group.Mesh,
                    group.InstanceIndex);
                if (!GltfInspection.TryGetSelectionBounds(groupTarget, out BoundingBox box)) continue;
                Vector3 anchor = new Vector3((box.Min.X + box.Max.X) * 0.5f, box.Max.Y + 0.14f,
                    (box.Min.Z + box.Max.Z) * 0.5f);
                _overlay.AddText(anchor, SelectionGroupLabel(group), Color.Yellow);
            }

            // One shared line above the selection shows how many targets are locked.
            if (_selection.LockedCount > 0 && GltfInspection.TryGetSelectionBounds(_selection, out BoundingBox lockedBox))
            {
                Vector3 top = new Vector3((lockedBox.Min.X + lockedBox.Max.X) * 0.5f, lockedBox.Max.Y + 0.32f,
                    (lockedBox.Min.Z + lockedBox.Max.Z) * 0.5f);
                _overlay.AddText(top, $"locked {_selection.LockedCount}", Color.Orange);
            }
        }

        // One label for a selected mesh copy: mesh name, node name, elements and lock state.
        private string SelectionGroupLabel(GltfSelectionGroup group)
        {
            string meshName = string.IsNullOrEmpty(group.Mesh?.Name) ? "(unnamed mesh)" : group.Mesh.Name;
            string nodeName = string.IsNullOrEmpty(group.Mesh?.MeshNode?.Name)
                ? "(unnamed node)"
                : group.Mesh.MeshNode.Name;
            string elements = group.WholeMesh && group.ElementCount == 0
                ? "whole mesh"
                : $"V{group.Vertices.Count} E{group.Edges.Count} T{group.Triangles.Count}";
            string locked = IsGroupLocked(group) ? " (LOCKED)" : string.Empty;
            return $"mesh {meshName} / node {nodeName} / {elements}{locked}";
        }

        // True when a locked target covers this mesh copy.
        private bool IsGroupLocked(GltfSelectionGroup group)
        {
            IReadOnlyList<GltfSelectionTarget> locked = _selection.LockedTargets;
            for (int i = 0; i < locked.Count; i++)
            {
                GltfSelectionTarget target = locked[i];
                if (!ReferenceEquals(target.Mesh, group.Mesh)) continue;
                if (target.InstanceIndex < 0 || target.InstanceIndex == group.InstanceIndex) return true;
            }
            return false;
        }

        private static bool IsNewKey(KeyboardState current, KeyboardState previous, Keys key)
        {
            return current.IsKeyDown(key) && previous.IsKeyUp(key);
        }

        private void RunStage()
        {
            switch (_stage)
            {
                case 0:
                    SetupPicks();
                    _stage = 1;
                    break;
                case 1:
                    ShowMeshHighlight();
                    _stage = 2;
                    break;
                case 2:
                    ShowElements();
                    _stage = 3;
                    break;
                case 3:
                    ShowRegionLocksAndGroups();
                    _stage = 4;
                    break;
                default:
                    Finish();
                    break;
            }
        }

        private void Finish()
        {
            if (_finished) return;
            _finished = true;
            try
            {
                foreach (GltfActor actor in _actors.ToArray()) actor.Dispose();
                _actors.Clear();
                _presentBatch?.Dispose();
                _presentBatch = null;
                _overlay?.Dispose();
                _fontTexture?.Dispose();
                _runtime?.Dispose();
            }
            catch (Exception ex)
            {
                WriteLog("[selection] dispose error: " + ex.Message);
            }
            string status = _failures > 0 ? "PROOF FAIL" :
                _interactiveCheck ? "LIVE CHECK PASS" :
                _interactive ? "LIVE END" : "PROOF PASS";
            WriteLog($"[selection] result failures={_failures} status={status}");
            if (_log != null)
            {
                _log.Flush();
                _log.Dispose();
                _log = null;
            }
        }

        private void SetupPicks()
        {
            WriteLog("[selection] step 0: scene and picks");
            _screenA = ScreenPointForActor(_actorA);
            _screenB = ScreenPointForActor(_actorB);
            WriteLog($"[selection] sample screen points A={F(_screenA)} B={F(_screenB)}");

            _hitA = GltfPicker.Pick(_actors, GltfCameraMath.ScreenPointToRay(_screenA, _view, _projection, _viewport));
            _hitB = GltfPicker.Pick(_actors, GltfCameraMath.ScreenPointToRay(_screenB, _view, _projection, _viewport));
            Check(_hitA != null && ReferenceEquals(_actorA, _hitA.Actor), "pick at actor A sample point hits actor A");
            Check(_hitB != null && ReferenceEquals(_actorB, _hitB.Actor), "pick at actor B sample point hits actor B");
            LogHit("hitA", _hitA);
            LogHit("hitB", _hitB);

            if (_hitA != null)
            {
                List<GltfPickHit> hits = GltfPicker.PickAll(_actors, GltfCameraMath.ScreenPointToRay(
                    _screenA, _view, _projection, _viewport));
                var cycle = new GltfPickCycle(hits);
                GltfPickHit first = cycle.Next();
                GltfPickHit second = cycle.Count > 1 ? cycle.Next() : first;
                WriteLog($"[selection] PickAll hits={hits.Count} cycle next={first?.MeshName ?? "null"} " +
                         $"then={second?.MeshName ?? "null"} index={cycle.Index}");
                Check(hits.Count > 0 && first != null, "PickAll and GltfPickCycle return hits");
            }

            _clean = RenderScene(overlay: false, "00_scene_clean.png");
            Check(_clean != null && _clean.Length == _viewport.Width * _viewport.Height,
                $"clean snapshot has {_clean?.Length ?? 0} pixels");
        }

        private void ShowMeshHighlight()
        {
            WriteLog("[selection] step 1: mesh selection highlight and text");
            if (_hitA == null || _hitB == null) return;

            _overlay.Clear();
            var selection = new GltfSelection();
            selection.Add(GltfSelectionTarget.FromHit(_hitA));
            selection.Add(GltfSelectionTarget.FromHit(_hitB));
            _overlay.Add(selection);

            AddTargetLabel(selection.Targets[0], "mesh " + _hitA.MeshName + " / node " + _hitA.NodeName,
                Color.Yellow, new Vector3(0f, 0.45f, 0f));
            AddTargetLabel(selection.Targets[1], "mesh " + _hitB.MeshName + " / node " + _hitB.NodeName,
                Color.Yellow, new Vector3(0f, 0.45f, 0f));
            AddTargetLabel(selection.Targets[0], "tri " + _hitA.TriangleIndex, Color.Cyan, new Vector3(0f, 0.25f, 0f));
            AddTargetLabel(selection.Targets[1], "tri " + _hitB.TriangleIndex, Color.Cyan, new Vector3(0f, 0.25f, 0f));

            WriteLog($"[selection] mesh overlay lines={_overlay.LineCount} texts={_overlay.TextCount}");
            Check(_overlay.LineCount > 0, $"mesh highlight built {_overlay.LineCount} lines");
            Check(_overlay.TextCount == 4, $"mesh overlay queued {_overlay.TextCount} text labels");
            Check(selection.Targets.All(t => t.IsValid), "mesh selection targets are valid");

            Color[] withOverlay = RenderScene(overlay: true, "01_mesh_highlight_text.png");
            int diff = CountDifferentPixels(_clean, withOverlay);
            WriteLog($"[selection] mesh overlay pixel difference={diff}");
            Check(diff > 200, $"mesh highlight and text changed {diff} pixels on the GPU target");
        }

        private void ShowElements()
        {
            WriteLog("[selection] step 2: vertex, edge and triangle highlight and text");
            if (_hitA == null || _hitB == null) return;

            _overlay.Clear();
            var selection = new GltfSelection();
            GltfSelectionTarget vertex = GltfSelectionTarget.FromHitVertex(_hitA);
            GltfSelectionTarget edge = GltfSelectionTarget.FromHitEdge(_hitA, 0);
            GltfSelectionTarget triangle = GltfSelectionTarget.FromHit(_hitB, triangle: true);
            selection.Add(vertex);
            selection.Add(edge);
            selection.Add(triangle);
            _overlay.Add(selection);

            AddTargetLabel(vertex, "vertex " + vertex.VertexIndex, Color.Lime, new Vector3(-0.75f, 0.45f, 0f));
            AddTargetLabel(edge, "edge " + edge.EdgeVertexA + "-" + edge.EdgeVertexB, Color.Orange,
                new Vector3(-0.75f, 0.1f, 0f));
            AddTargetLabel(triangle, "triangle " + triangle.TriangleIndex, Color.Magenta,
                new Vector3(0.75f, 0.45f, 0f));

            WriteLog($"[selection] element overlay lines={_overlay.LineCount} texts={_overlay.TextCount} " +
                     $"vertex={vertex.VertexIndex} edge={edge.EdgeVertexA}-{edge.EdgeVertexB} triangle={triangle.TriangleIndex}");
            Check(selection.Targets.All(t => t.IsValid), "element selection targets are valid");
            Check(_overlay.LineCount >= 7, $"element highlights built {_overlay.LineCount} lines");
            Check(_overlay.TextCount == 3, $"element overlay queued {_overlay.TextCount} text labels");

            Color[] withOverlay = RenderScene(overlay: true, "02_element_highlight_text.png");
            int diff = CountDifferentPixels(_clean, withOverlay);
            WriteLog($"[selection] element overlay pixel difference={diff}");
            Check(diff > 100, $"element highlights and text changed {diff} pixels on the GPU target");
        }

        private void ShowRegionLocksAndGroups()
        {
            WriteLog("[selection] step 3: brush, lasso, region, locks and groups");
            if (_hitA == null || _hitB == null) return;

            var vertexOptions = new GltfRegionOptions { Mode = GltfRegionMode.Vertex };
            List<GltfSelectionTarget> brush = GltfPicker.PickBrush(_actorA, _screenA, 70f,
                _view, _projection, _viewport, vertexOptions);
            List<GltfSelectionTarget> lasso = GltfPicker.PickLasso(_actorB, Square(_screenB, 60f),
                _view, _projection, _viewport, vertexOptions);
            List<GltfSelectionTarget> region = GltfPicker.PickRegion(_actorA,
                new Rectangle((int)(_screenA.X - 30f), (int)(_screenA.Y - 30f), 60, 60),
                _view, _projection, _viewport);

            var selection = new GltfSelection();
            int added = selection.AddRange(brush) + selection.AddRange(lasso) + selection.AddRange(region);
            Check(brush.Count + lasso.Count + region.Count == added, "AddRange adds every picked target");
            WriteLog($"[selection] brush={brush.Count} lasso={lasso.Count} region={region.Count} " +
                     $"selection={selection.Count}");
            Check(selection.Count > 0, $"region picks built a selection of {selection.Count} targets");

            GltfSelectionTarget locked = null;
            if (selection.Count > 0)
            {
                locked = selection.Targets[0];
                selection.Lock(locked);
                bool removed = selection.Remove(locked);
                Check(!removed && selection.Contains(locked) && selection.IsLocked(locked),
                    "locked target stays selected after Remove");
            }

            IReadOnlyList<GltfSelectionGroup> groups = selection.GetGroups();
            bool hasBounds = GltfInspection.TryGetSelectionBounds(selection, out BoundingBox selectionBox);
            WriteLog($"[selection] selection locks={selection.LockedCount} groups={groups.Count} " +
                     $"bounds={hasBounds} elementCount={groups.Sum(g => g.ElementCount)}");
            Check(groups.Count > 0, $"GetGroups returns {groups.Count} mesh copy groups");
            Check(hasBounds, "selection bounds are available");

            _overlay.Clear();
            _overlay.Add(selection);
            if (hasBounds)
            {
                Vector3 top = new Vector3((selectionBox.Min.X + selectionBox.Max.X) * 0.5f,
                    selectionBox.Max.Y + 0.75f, (selectionBox.Min.Z + selectionBox.Max.Z) * 0.5f);
                _overlay.AddText(top, $"selection {selection.Count} targets / {groups.Count} groups / " +
                    $"{selection.LockedCount} locked", Color.White);
            }
            _overlay.AddText(_hitA.Position + new Vector3(-0.85f, 0.35f, 0f), "brush " + brush.Count + " vertices", Color.Lime);
            _overlay.AddText(_hitB.Position + new Vector3(0.85f, 0.35f, 0f), "lasso " + lasso.Count + " vertices", Color.Cyan);

            for (int i = 0; i < groups.Count && i < 4; i++)
            {
                GltfSelectionGroup group = groups[i];
                GltfSelectionTarget groupTarget = GltfSelectionTarget.FromMesh(group.Actor, group.Mesh, group.InstanceIndex);
                if (!GltfInspection.TryGetSelectionBounds(groupTarget, out BoundingBox groupBox)) continue;
                Vector3 anchor = new Vector3((groupBox.Min.X + groupBox.Max.X) * 0.5f,
                    groupBox.Max.Y + 0.14f, (groupBox.Min.Z + groupBox.Max.Z) * 0.5f);
                string label = $"V{group.Vertices.Count} E{group.Edges.Count} T{group.Triangles.Count}" +
                    (group.WholeMesh ? " whole" : string.Empty);
                _overlay.AddText(anchor, label, Color.Yellow);
            }

            WriteLog($"[selection] combined overlay lines={_overlay.LineCount} texts={_overlay.TextCount}");
            Check(_overlay.LineCount > 0, $"combined selection highlight built {_overlay.LineCount} lines");
            Check(_overlay.TextCount >= 3, $"combined overlay queued {_overlay.TextCount} text labels");

            Color[] withOverlay = RenderScene(overlay: true, "03_region_locks_text.png");
            int diff = CountDifferentPixels(_clean, withOverlay);
            WriteLog($"[selection] combined overlay pixel difference={diff}");
            Check(diff > 200, $"combined selection overlay and text changed {diff} pixels on the GPU target");
        }

        private void AddTargetLabel(GltfSelectionTarget target, string text, Color color, Vector3 offset)
        {
            if (!GltfInspection.TryGetSelectionBounds(target, out BoundingBox box)) return;
            Vector3 anchor = new Vector3((box.Min.X + box.Max.X) * 0.5f,
                (box.Min.Y + box.Max.Y) * 0.5f, (box.Min.Z + box.Max.Z) * 0.5f) + offset;
            _overlay.AddText(anchor, text, color);
        }

        private static Vector2[] Square(Vector2 center, float half)
        {
            return new[]
            {
                new Vector2(center.X - half, center.Y - half),
                new Vector2(center.X + half, center.Y - half),
                new Vector2(center.X + half, center.Y + half),
                new Vector2(center.X - half, center.Y + half)
            };
        }

        private void LogHit(string name, GltfPickHit hit)
        {
            if (hit == null)
            {
                WriteLog($"[selection] {name}=null");
                return;
            }
            WriteLog($"[selection] {name} actor={HitActorName(hit.Actor)} mesh='{hit.MeshName}' " +
                     $"node='{hit.NodeName}' meshIndex={hit.MeshIndex} triangle={hit.TriangleIndex} " +
                     $"distance={hit.Distance:F3} world={F(hit.Position)}");
        }

        // ---- helpers ----------------------------------------------------------------------

        private Color[] RenderScene(bool overlay, string snapshotName)
        {
            _runtime.Renderer.Draw(_actors, _view, _projection, _cameraPosition);
            RenderTarget2D frame = _runtime.Renderer.FrameTarget;
            if (frame == null) return null;

            // The frame target keeps its pixels when bound again, so overlay lines and text
            // draw on top of the finished scene.
            if (overlay && _overlay.Visible && (_overlay.LineCount > 0 || _overlay.TextCount > 0))
            {
                GraphicsDevice.SetRenderTarget(frame);
                GraphicsDevice.Viewport = new Viewport(0, 0, frame.Width, frame.Height);
                _overlay.Draw(_view, _projection);
                GraphicsDevice.SetRenderTarget(null);
                GraphicsDevice.Viewport = _viewport;
            }

            var pixels = new Color[frame.Width * frame.Height];
            frame.GetData(pixels);

            if (!string.IsNullOrEmpty(snapshotName))
            {
                string path = Path.Combine(_outputDirectory, snapshotName);
                using (FileStream stream = File.Create(path))
                    frame.SaveAsPng(stream, frame.Width, frame.Height);
                WriteLog($"[selection] snapshot {snapshotName} {frame.Width}x{frame.Height}");
            }
            return pixels;
        }

        private Vector2 ScreenPointForActor(GltfActor actor)
        {
            RuntimeModel model = actor.Model;
            for (int m = 0; m < model.Meshes.Count; m++)
            {
                RuntimeMesh mesh = model.Meshes[m];
                if (mesh == null || mesh.Vertices == null || mesh.Indices == null || mesh.Indices.Length < 3)
                    continue;

                int i0 = mesh.Indices[0];
                int i1 = mesh.Indices[1];
                int i2 = mesh.Indices[2];
                if (i0 < 0 || i1 < 0 || i2 < 0 ||
                    i0 >= mesh.Vertices.Length || i1 >= mesh.Vertices.Length || i2 >= mesh.Vertices.Length)
                    continue;

                Matrix copyWorld = GltfInspection.MeshCopyWorld(mesh, actor.World, 0);
                Vector3 p0 = Vector3.Transform(MeshVertexPosition(mesh, i0), copyWorld);
                Vector3 p1 = Vector3.Transform(MeshVertexPosition(mesh, i1), copyWorld);
                Vector3 p2 = Vector3.Transform(MeshVertexPosition(mesh, i2), copyWorld);
                Vector3 centroid = (p0 + p1 + p2) / 3f;

                if (GltfCameraMath.TryWorldToScreen(centroid, _view, _projection, _viewport,
                        out Vector2 screen, out _) &&
                    screen.X >= 0f && screen.X < _viewport.Width &&
                    screen.Y >= 0f && screen.Y < _viewport.Height)
                {
                    return screen;
                }
            }

            throw new InvalidOperationException("No projected screen point found for actor " + HitActorName(actor));
        }

        private static Vector3 MeshVertexPosition(RuntimeMesh mesh, int index)
        {
            VertexPositionColorNormalTextureTangentWeights vertex = mesh.Vertices[index];
            return mesh.IsSkinned ? ModelBounds.SkinVertex(mesh, vertex) : vertex.Position;
        }

        private static BoundingBox TransformBox(BoundingBox box, Matrix matrix)
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            Vector3[] corners =
            {
                new Vector3(box.Min.X, box.Min.Y, box.Min.Z),
                new Vector3(box.Max.X, box.Min.Y, box.Min.Z),
                new Vector3(box.Min.X, box.Max.Y, box.Min.Z),
                new Vector3(box.Max.X, box.Max.Y, box.Min.Z),
                new Vector3(box.Min.X, box.Min.Y, box.Max.Z),
                new Vector3(box.Max.X, box.Min.Y, box.Max.Z),
                new Vector3(box.Min.X, box.Max.Y, box.Max.Z),
                new Vector3(box.Max.X, box.Max.Y, box.Max.Z)
            };
            foreach (Vector3 corner in corners)
            {
                Vector3 p = Vector3.Transform(corner, matrix);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            return new BoundingBox(min, max);
        }

        private static int CountDifferentPixels(Color[] a, Color[] b)
        {
            if (a == null || b == null) return 0;
            int count = Math.Min(a.Length, b.Length);
            int diff = 0;
            for (int i = 0; i < count; i++)
            {
                if (a[i] != b[i]) diff++;
            }
            return diff;
        }

        private static string HitActorName(GltfActor actor)
        {
            if (actor == null) return "null";
            string name = actor.Name;
            return string.IsNullOrEmpty(name) ? "(unnamed)" : name;
        }

        private static string F(Vector3 v) => $"({v.X:F3},{v.Y:F3},{v.Z:F3})";

        private static string F(Vector2 v) => $"({v.X:F1},{v.Y:F1})";

        private void WriteLog(string line)
        {
            if (_log == null)
            {
                _pendingLog.Add(line);
                Console.WriteLine(line);
                return;
            }
            _log.WriteLine(line);
            Console.WriteLine(line);
        }

        private void Check(bool condition, string message)
        {
            if (condition)
            {
                WriteLog("[selection] PASS " + message);
            }
            else
            {
                _failures++;
                WriteLog("[selection] FAIL " + message);
            }
        }
    }
}
