using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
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
    // Usage: MonoGame.Motils.Gltf.Demo.SelectionProof [--out <folder>] [--model <glb path>]
    public sealed class SelectionDemoGame : Game
    {
        private const int BackBufferWidth = 1280;
        private const int BackBufferHeight = 720;

        private readonly GraphicsDeviceManager _graphics;
        private readonly string _modelPath;
        private readonly string _outputDirectory;
        private readonly List<GltfActor> _actors = new List<GltfActor>();
        private readonly List<string> _pendingLog = new List<string>();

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
        }

        // One stage runs per frame, and each stage renders at most once. The game loop
        // presents between frames, which real GPU targets need.
        protected override void Draw(GameTime gameTime)
        {
            if (!_finished)
            {
                try
                {
                    RunStage();
                }
                catch (Exception ex)
                {
                    Check(false, "unexpected exception: " + ex.GetType().Name + ": " + ex.Message);
                    WriteLog("[selection] exception stack:" + Environment.NewLine + ex);
                    Finish();
                }

                if (_finished) Exit();
                return;
            }

            base.Draw(gameTime);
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
                _overlay?.Dispose();
                _fontTexture?.Dispose();
                _runtime?.Dispose();
            }
            catch (Exception ex)
            {
                WriteLog("[selection] dispose error: " + ex.Message);
            }
            WriteLog($"[selection] result failures={_failures} status={(_failures == 0 ? "PROOF PASS" : "PROOF FAIL")}");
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
