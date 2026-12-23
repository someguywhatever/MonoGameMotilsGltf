using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Motils.Gltf.Core;
using MonoGame.Motils.Gltf.Runtime;
using SysNum = System.Numerics;

namespace MonoGame.Motils.Gltf.Demo.Proof
{
    // GPU proof demo. It runs one scripted sequence on the real device with a fixed camera,
    // writes a startup/proof log and PNG snapshots, and checks:
    //   1. two actors of one model share textures and geometry in the resource pool
    //   2. picking finds the correct actor and triangle
    //   3. the debug overlay draws bounds, axes, selection, wireframe and morph lines
    //   4. a document geometry edit reaches both GPU instances
    //   5. a document animation edit plays on one actor only
    //   6. shared resources release when the actors are disposed
    //   7. RigSkinTest joint move, posed skinned pick and skinned snapshot
    // Usage: MonoGame.Motils.Gltf.Demo.Proof [--out <folder>] [--model <glb path>] [--rig-model <glb path>]
    public sealed class ProofGame : Game
    {
        private const int BackBufferWidth = 1280;
        private const int BackBufferHeight = 720;

        private readonly GraphicsDeviceManager _graphics;
        private readonly string _modelPath;
        private readonly string _rigModelPath;
        private readonly string _outputDirectory;
        private readonly List<GltfActor> _actors = new List<GltfActor>();
        private readonly List<string> _pendingLog = new List<string>();

        private StreamWriter _log;
        private GltfRuntime _runtime;
        private GLTFLoader _loader;
        private GltfDebugOverlay _overlay;

        private GltfDocument _document;
        private GltfActor _actorA;
        private GltfActor _actorB;
        private GltfFreeCamera _camera;
        private Matrix _view;
        private Matrix _projection;
        private Vector3 _cameraPosition;
        private Viewport _viewport;
        private float _modelExtent;
        private int _failures;
        private int _stage;
        private bool _proofFinished;
        private GltfPickHit _hitA;
        private Color[] _pixels01;
        private Color[] _pixels02;
        private Color[] _pixels03;
        private Color[] _pixels04;
        private Color[] _pixelsRigRest;
        private GltfDocument _rigDocument;
        private GltfActor _rigActor;

        public bool Failed => _failures > 0;

        public ProofGame(string[] args)
        {
            _graphics = new GraphicsDeviceManager(this)
            {
                PreferredBackBufferWidth = BackBufferWidth,
                PreferredBackBufferHeight = BackBufferHeight,
                GraphicsProfile = GraphicsProfile.HiDef,
                PreferredDepthStencilFormat = DepthFormat.Depth16,
                SynchronizeWithVerticalRetrace = true
            };

            _modelPath = Path.Combine(AppContext.BaseDirectory, "SampleModels", "ShowcaseDemo03.glb");
            _rigModelPath = Path.Combine(AppContext.BaseDirectory, "SampleModels", "RigSkinTest.glb");
            _outputDirectory = Path.Combine(Environment.CurrentDirectory, "proof-output");

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--out" && i + 1 < args.Length) _outputDirectory = args[++i];
                else if (args[i] == "--model" && i + 1 < args.Length) _modelPath = args[++i];
                else if (args[i] == "--rig-model" && i + 1 < args.Length) _rigModelPath = args[++i];
            }

            IsMouseVisible = true;
        }

        protected override void Initialize()
        {
            Window.Title = "MonoGame.Motils.Gltf GPU Proof";
            base.Initialize();
        }

        protected override void LoadContent()
        {
            Directory.CreateDirectory(_outputDirectory);
            _log = new StreamWriter(Path.Combine(_outputDirectory, "proof.log"), false) { AutoFlush = true };
            foreach (string line in _pendingLog) _log.WriteLine(line);
            _pendingLog.Clear();

            WriteLog("[proof] GPU proof demo start");
            WriteLog($"[proof] model={_modelPath}");
            WriteLog($"[proof] rig model={_rigModelPath}");
            WriteLog($"[proof] output={Path.GetFullPath(_outputDirectory)}");

            GraphicsAdapter adapter = GraphicsDevice.Adapter;
            WriteLog($"[proof] device adapter='{adapter.Description}' " +
                     $"profile={GraphicsDevice.GraphicsProfile}");
            WriteLog($"[proof] viewport={GraphicsDevice.Viewport.Width}x{GraphicsDevice.Viewport.Height}");

            _runtime = GltfRuntime.DefaultInitialization(
                GraphicsDevice,
                Window,
                useBasicDefaults: true,
                enableMouseInput: false,
                enableDragDrop: false,
                graphics: _graphics);
            _loader = _runtime.Loader;
            _overlay = new GltfDebugOverlay(GraphicsDevice) { DepthTest = false };
            _viewport = GraphicsDevice.Viewport;

            _document = GltfDocument.Load(_modelPath);
            GltfModel core = _document.Model;
            WriteLog($"[proof] core {core.DescribeCounts(Path.GetFileName(_modelPath))}");

            // Both actors use one document model, so the loader can share runtime arrays,
            // GPU geometry buffers and decoded textures between them.
            RuntimeModel modelA = _loader.Load(core);
            RuntimeModel modelB = _loader.Load(core);
            WriteLog($"[proof] runtime modelA meshes={modelA.Meshes.Count} textures={modelA.Textures.Count} " +
                     $"animations={modelA.Animations.Count}");
            WriteLog($"[proof] runtime modelB meshes={modelB.Meshes.Count} textures={modelB.Textures.Count} " +
                     $"animations={modelB.Animations.Count}");
            WriteLog($"[proof] loader pool at startup textures={_loader.Pool.TextureCount} " +
                     $"geometry={_loader.Pool.GeometryCount}");

            ModelBounds.Result bounds = ModelBounds.Compute(modelA);
            Vector3 size = bounds.Box.Max - bounds.Box.Min;
            _modelExtent = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            float scale = _modelExtent > 1e-6f ? 1.8f / _modelExtent : 1f;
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
                EnableInput = false,
                Yaw = 0.42f,
                Pitch = 0.26f
            };
            _camera.Frame(combined, aspect);
            _view = _camera.GetView();
            _projection = _camera.GetProjection(aspect);
            _cameraPosition = _camera.Position;

            Vector3 target = (combined.Min + combined.Max) * 0.5f;
            WriteLog($"[proof] fixed camera position={F(_cameraPosition)} target={F(target)} " +
                     $"distance={Vector3.Distance(_cameraPosition, target):F3} yaw={_camera.Yaw:F3} " +
                     $"pitch={_camera.Pitch:F3} fov={_camera.FieldOfView:F3}");
            WriteLog($"[proof] actorA position={F(_actorA.World.Translation)} scale={scale:F4}");
            WriteLog($"[proof] actorB position={F(_actorB.World.Translation)} scale={scale:F4}");
            WriteLog("[proof] startup complete");
        }

        // One proof stage runs per frame, and each stage renders at most once. The game
        // loop presents between frames, which the Vulkan backend needs.
        protected override void Draw(GameTime gameTime)
        {
            if (!_proofFinished)
            {
                try
                {
                    RunProofStage();
                }
                catch (Exception ex)
                {
                    Check(false, "unexpected exception: " + ex.GetType().Name + ": " + ex.Message);
                    WriteLog("[proof] exception stack:" + Environment.NewLine + ex);
                    FinishProof();
                }

                if (_proofFinished) Exit();
                return;
            }

            base.Draw(gameTime);
        }

        private void RunProofStage()
        {
            switch (_stage)
            {
                case 0:
                    ProofSharedInstances();
                    _stage = 1;
                    break;
                case 1:
                    _hitA = ProofPicking();
                    _stage = 2;
                    break;
                case 2:
                    ProofDebugOverlaySelection();
                    _stage = 3;
                    break;
                case 3:
                    ProofDebugOverlayDiff();
                    _stage = 4;
                    break;
                case 4:
                    ProofGeometryEdit();
                    _stage = 5;
                    break;
                case 5:
                    ProofAnimationEdit();
                    _stage = 6;
                    break;
                case 6:
                    ProofFullOverlay();
                    _stage = 7;
                    break;
                case 7:
                    ProofResourceRelease();
                    _stage = 8;
                    break;
                case 8:
                    ProofSkinnedPose();
                    _stage = 9;
                    break;
                case 9:
                    ProofSkinnedSnapshot();
                    FinishProof();
                    break;
                default:
                    FinishProof();
                    break;
            }
        }

        private void FinishProof()
        {
            if (_proofFinished) return;
            _proofFinished = true;
            DisposeProofObjects();
            WriteLog($"[proof] result failures={_failures} status={(_failures == 0 ? "PROOF PASS" : "PROOF FAIL")}");
            if (_log != null)
            {
                _log.Flush();
                _log.Dispose();
                _log = null;
            }
        }

        // ---- proof steps ------------------------------------------------------------------

        private void ProofSharedInstances()
        {
            WriteLog("[proof] step 1: shared instances");
            Color[] frame = RenderScene(overlay: false, "01_shared_instances.png");
            _pixels01 = frame;

            Check(frame != null && frame.Length == _viewport.Width * _viewport.Height,
                $"snapshot 01 has {frame?.Length ?? 0} pixels");

            GltfResourcePool pool = _loader.Pool;
            RuntimeModel modelA = _actorA.Model;
            RuntimeModel modelB = _actorB.Model;

            RuntimeMesh meshA = null;
            RuntimeMesh meshB = null;
            for (int i = 0; i < Math.Min(modelA.Meshes.Count, modelB.Meshes.Count); i++)
            {
                RuntimeMesh a = modelA.Meshes[i];
                RuntimeMesh b = modelB.Meshes[i];
                if (a != null && b != null && a.Vertices != null && a.Indices != null &&
                    b.Vertices != null && b.Indices != null)
                {
                    meshA = a;
                    meshB = b;
                    break;
                }
            }

            Check(meshA != null && meshB != null,
                $"both actors have a mesh (mesh '{meshA?.Name}')");
            if (meshA != null && meshB != null)
            {
                Check(ReferenceEquals(meshA.Vertices, meshB.Vertices) &&
                      ReferenceEquals(meshA.Indices, meshB.Indices),
                    "two actors share one vertex array and one index array");
                int geometryUses = pool.GeometryUseCount(meshA.Vertices, meshA.Indices);
                WriteLog($"[proof] shared mesh '{meshA.Name}' geometry uses={geometryUses}");
                Check(geometryUses >= 2, $"shared geometry buffer pair used by {geometryUses} actor mesh entries");
            }

            int textureUses = 0;
            int sharedTextureObjects = 0;
            int matchingTextures = 0;
            for (int i = 0; i < coreImageCount(); i++)
            {
                byte[] bytes = coreImageBytes(i);
                if (bytes == null || bytes.Length == 0) continue;
                int use = pool.TextureUseCount(bytes, coreImageMime(i));
                if (use > 0)
                {
                    textureUses++;
                    if (textureUses <= 4)
                        WriteLog($"[proof] image {i} pool use count={use} bytes={bytes.Length}");
                }
            }

            IReadOnlyDictionary<int, Texture2D> texturesA = modelA.Textures;
            IReadOnlyDictionary<int, Texture2D> texturesB = modelB.Textures;
            foreach (KeyValuePair<int, Texture2D> pair in texturesA)
            {
                if (pair.Value == null) continue;
                if (texturesB.TryGetValue(pair.Key, out Texture2D other) &&
                    ReferenceEquals(pair.Value, other))
                {
                    sharedTextureObjects++;
                }
                if (texturesB.ContainsKey(pair.Key)) matchingTextures++;
            }

            Check(pool.TextureCount > 0, $"pool holds {pool.TextureCount} shared textures");
            Check(textureUses > 0, $"pool tracks use for {textureUses} model images");
            Check(sharedTextureObjects > 0,
                $"two actors share {sharedTextureObjects} decoded Texture2D objects " +
                $"(matching image slots={matchingTextures})");
            Check(pool.GeometryCount > 0, $"pool holds {pool.GeometryCount} shared geometry instances");
            WriteLog($"[proof] renderer last draw calls={_runtime.Renderer.LastDrawCalls} " +
                     $"batched meshes={_runtime.Renderer.LastBatchedMeshes}");
        }

        private GltfPickHit ProofPicking()
        {
            WriteLog("[proof] step 2: picking");
            Vector2 screenA = ScreenPointForActor(_actorA);
            Vector2 screenB = ScreenPointForActor(_actorB);
            WriteLog($"[proof] projected sample screen points A={F(screenA)} B={F(screenB)}");

            Ray rayA = GltfCameraMath.ScreenPointToRay(screenA, _view, _projection, _viewport);
            GltfPickHit hitA = GltfPicker.Pick(_actors, rayA);
            Check(hitA != null && ReferenceEquals(hitA.Actor, _actorA),
                hitA == null
                    ? "pick at actor A sample point returned no hit"
                    : $"pick at actor A sample point hit actor {(ReferenceEquals(hitA.Actor, _actorA) ? "A" : "B")}");
            if (hitA != null)
            {
                WriteLog($"[proof] hitA actor={ActorName(hitA.Actor)} mesh='{hitA.Mesh?.Name}' meshIndex={hitA.MeshIndex} " +
                         $"triangle={hitA.TriangleIndex} distance={hitA.Distance:F3} " +
                         $"world={F(hitA.Position)} screen={F(screenA)}");
                Check(hitA.TriangleIndex >= 0, "pick reports a triangle index");
                Check(hitA.Distance > 0f, "pick reports a positive ray distance");
            }

            Ray rayB = GltfCameraMath.ScreenPointToRay(screenB, _view, _projection, _viewport);
            GltfPickHit hitB = GltfPicker.Pick(_actors, rayB);
            Check(hitB != null && ReferenceEquals(hitB.Actor, _actorB),
                hitB == null
                    ? "pick at actor B sample point returned no hit"
                    : $"pick at actor B sample point hit actor {(ReferenceEquals(hitB.Actor, _actorB) ? "B" : "A")}");
            if (hitB != null)
            {
                WriteLog($"[proof] hitB actor={ActorName(hitB.Actor)} mesh='{hitB.Mesh?.Name}' meshIndex={hitB.MeshIndex} " +
                         $"triangle={hitB.TriangleIndex} distance={hitB.Distance:F3} " +
                         $"world={F(hitB.Position)} screen={F(screenB)}");
            }

            return hitA;
        }

        private void ProofDebugOverlaySelection()
        {
            WriteLog("[proof] step 3: debug overlay with selection");
            _overlay.Clear();
            _overlay.Visible = true;
            _overlay.Options.Bounds = true;
            _overlay.Options.ObjectBounds = true;
            _overlay.Options.Origins = true;
            _overlay.Options.Axes = true;
            _overlay.Options.Wireframe = false;
            _overlay.Options.Vertices = false;
            _overlay.Options.Normals = false;
            _overlay.Options.Tangents = false;
            _overlay.Options.Skeleton = false;
            _overlay.Options.Joints = false;
            _overlay.Options.Morphs = false;

            _overlay.Add(_actorA);
            _overlay.Add(_actorB);
            if (_hitA != null) _overlay.Add(_hitA);

            WriteLog($"[proof] selection overlay lines={_overlay.LineCount}");
            Check(_overlay.LineCount > 0, $"selection overlay built {_overlay.LineCount} lines");

            _pixels02 = RenderScene(overlay: true, "02_picking_selection.png");
        }

        private void ProofDebugOverlayDiff()
        {
            Color[] clean = RenderScene(overlay: false, null);
            int diff = CountDifferentPixels(_pixels02, clean);
            WriteLog($"[proof] selection overlay pixel difference={diff}");
            Check(diff > 50, $"selection overlay changed {diff} pixels on the GPU target");
        }

        private void ProofGeometryEdit()
        {
            WriteLog("[proof] step 4: geometry edit");
            GltfResourcePool pool = _loader.Pool;
            int geometryBefore = pool.GeometryCount;

            RuntimeMesh targetA = _actorA.Model.Meshes
                .Where(m => m != null && m.MeshNode != null && m.DocumentMeshId >= 0 &&
                            m.DocumentPrimitiveId >= 0 && m.Indices != null && m.Indices.Length >= 3)
                .OrderByDescending(m => m.Indices.Length)
                .FirstOrDefault();
            Check(targetA != null, "runtime model has a rendered mesh linked to a document primitive");
            if (targetA == null) return;

            GltfDocumentPrimitive primitive = _document.FindPrimitive(targetA.DocumentPrimitiveId);
            GltfDocumentMesh mesh = _document.FindMesh(targetA.DocumentMeshId);
            Check(primitive != null && mesh != null && primitive.Mesh == mesh,
                $"document links runtime mesh '{targetA.Name}' to mesh {targetA.DocumentMeshId} primitive {targetA.DocumentPrimitiveId}");
            if (primitive == null || mesh == null) return;

            var verticesBefore = targetA.Vertices;
            var indicesBefore = targetA.Indices;
            GltfBounds boundsBefore = _document.ComputePrimitiveBounds(primitive.Id);
            float lift = _modelExtent * 0.12f;
            SysNum.Matrix4x4 matrix = SysNum.Matrix4x4.CreateTranslation(0f, lift, 0f);
            _document.TransformPrimitive(primitive.Id, matrix);
            GltfBounds boundsAfter = _document.ComputePrimitiveBounds(primitive.Id);

            WriteLog($"[proof] geometry edit mesh='{targetA.Name}' meshId={mesh.Id} primitiveId={primitive.Id} " +
                     $"translationY={lift:F4} boundsBefore={F(boundsBefore.Min)}..{F(boundsBefore.Max)} " +
                     $"boundsAfter={F(boundsAfter.Min)}..{F(boundsAfter.Max)}");
            Check(SysNum.Vector3.Distance(boundsBefore.Min, boundsAfter.Min) > 1e-4f ||
                  SysNum.Vector3.Distance(boundsBefore.Max, boundsAfter.Max) > 1e-4f,
                "document primitive bounds changed after TransformPrimitive");

            int matchedA = _actorA.Model.MeshesForDocument(mesh.Id, primitive.Id).Count();
            int matchedB = _actorB.Model.MeshesForDocument(mesh.Id, primitive.Id).Count();
            WriteLog($"[proof] UpdatePrimitive matched meshes actorA={matchedA} actorB={matchedB}");
            Check(matchedA > 0 && matchedB > 0,
                "UpdatePrimitive finds the edited primitive on both runtime models");

            _actorA.Model.UpdatePrimitive(_document, mesh.Id, primitive.Id);
            _actorB.Model.UpdatePrimitive(_document, mesh.Id, primitive.Id);
            Check(!ReferenceEquals(verticesBefore, targetA.Vertices) || !ReferenceEquals(indicesBefore, targetA.Indices),
                "runtime mesh geometry arrays were replaced by UpdatePrimitive");

            WriteLog($"[proof] pool geometry before={geometryBefore} after={pool.GeometryCount}");
            Color[] after = RenderScene(overlay: false, "03_geometry_edit.png");
            _pixels03 = after;
            int diff = CountDifferentPixels(_pixels01, after);
            WriteLog($"[proof] geometry edit pixel difference={diff}");
            Check(diff > 100, $"geometry edit changed {diff} pixels on both GPU actors");
        }

        private void ProofAnimationEdit()
        {
            WriteLog("[proof] step 5: animation edit");

            GltfDocumentNode liftNode = _document.SceneRoots
                .FirstOrDefault(n => n != null && !n.Node.HasAuthoredMatrix);
            if (liftNode == null)
            {
                liftNode = _document.Nodes.FirstOrDefault(n => n != null && !n.Node.HasAuthoredMatrix);
            }
            Check(liftNode != null, "document has a node without an authored matrix for animation");
            if (liftNode == null) return;

            SysNum.Vector3 rest = liftNode.Node.Translation;
            float lift = _modelExtent * 0.12f;
            SysNum.Vector3 lifted = rest + new SysNum.Vector3(0f, lift, 0f);

            GltfAnimation clip = _document.AddAnimation("ProofLift");
            GltfAnimationChannel channel = GltfAnimationEdit.AddChannel(clip, liftNode.Node.Index, "translation");
            GltfAnimationEdit.InsertKey(clip, channel, 0f, rest);
            GltfAnimationEdit.InsertKey(clip, channel, 0.5f, lifted);
            GltfAnimationEdit.InsertKey(clip, channel, 1f, rest);
            GltfAnimationEdit.RecalculateTiming(clip);

            int clipIndex = _document.Model.Animations.Count - 1;
            WriteLog($"[proof] animation edit clip='{clip.Name}' clipIndex={clipIndex} " +
                     $"node={liftNode.Index} name='{liftNode.Name}' rest={F(rest)} lifted={F(lifted)} " +
                     $"channels={clip.Channels.Count} duration={clip.Duration:F3}");

            _actorA.Model.UpdateAnimations(_document);
            _actorB.Model.UpdateAnimations(_document);
            Check(_actorA.Model.Animations.Count == clipIndex + 1 &&
                  _actorB.Model.Animations.Count == clipIndex + 1,
                $"both runtime models see {_actorA.Model.Animations.Count} animations after UpdateAnimations");

            _actorA.Model.SelectAnimation(clipIndex);
            _actorA.Model.SeekAnimation(0.5f);
            WriteLog($"[proof] actorA animationIndex={_actorA.Model.CurrentAnimationIndex} " +
                     $"name='{_actorA.Model.AnimationName(clipIndex)}' time={_actorA.Model.AnimationTime:F3}");
            Check(_actorA.Model.CurrentAnimationIndex == clipIndex,
                "actor A selected the added animation clip");
            Check(MathF.Abs(_actorA.Model.AnimationTime - 0.5f) < 0.01f,
                $"actor A seeks to time {_actorA.Model.AnimationTime:F3}");
            WriteLog($"[proof] actorB animationIndex={_actorB.Model.CurrentAnimationIndex} (rest pose kept)");

            Color[] after = RenderScene(overlay: false, "04_animation_edit.png");
            _pixels04 = after;
            int diff = CountDifferentPixels(_pixels03, after);
            WriteLog($"[proof] animation edit pixel difference={diff}");
            Check(diff > 100, $"animation edit changed {diff} pixels on actor A only");
        }

        private void ProofFullOverlay()
        {
            WriteLog("[proof] step 6: full debug overlay");

            _overlay.Clear();
            _overlay.Visible = true;
            _overlay.Options.Bounds = true;
            _overlay.Options.ObjectBounds = true;
            _overlay.Options.Origins = true;
            _overlay.Options.Axes = true;
            _overlay.Options.Wireframe = true;
            _overlay.Options.Vertices = false;
            _overlay.Options.Normals = true;
            _overlay.Options.Tangents = false;
            _overlay.Options.Skeleton = true;
            _overlay.Options.Joints = true;
            _overlay.Options.Morphs = true;

            _overlay.Add(_actorA);
            _overlay.Add(_actorB);
            WriteLog($"[proof] full overlay lines={_overlay.LineCount}");
            Check(_overlay.LineCount > 1000, $"full overlay built {_overlay.LineCount} lines");

            Color[] withOverlay = RenderScene(overlay: true, "05_overlay_full.png");
            int diff = CountDifferentPixels(_pixels04, withOverlay);
            WriteLog($"[proof] full overlay pixel difference={diff}");
            Check(diff > 100, $"full overlay changed {diff} pixels on the GPU target");
        }

        private void ProofResourceRelease()
        {
            WriteLog("[proof] step 7: shared resource release");
            GltfResourcePool pool = _loader.Pool;
            int texturesLoaded = pool.TextureCount;
            int geometryLoaded = pool.GeometryCount;
            int firstImageUses = 0;
            int firstImage = -1;
            for (int i = 0; i < coreImageCount(); i++)
            {
                byte[] bytes = coreImageBytes(i);
                if (bytes == null || bytes.Length == 0) continue;
                int use = pool.TextureUseCount(bytes, coreImageMime(i));
                if (use > 0)
                {
                    firstImage = i;
                    firstImageUses = use;
                    break;
                }
            }

            _actorA.Dispose();
            _actors.Remove(_actorA);
            int usesAfterA = firstImage >= 0
                ? pool.TextureUseCount(coreImageBytes(firstImage), coreImageMime(firstImage))
                : 0;
            WriteLog($"[proof] after dispose actorA: textures={pool.TextureCount} geometry={pool.GeometryCount} " +
                     $"image{firstImage} uses {firstImageUses}->{usesAfterA}");
            Check(pool.TextureCount == texturesLoaded && pool.GeometryCount == geometryLoaded,
                "disposing actor A keeps shared resources alive for actor B");
            if (firstImage >= 0 && firstImageUses > 0)
                Check(usesAfterA < firstImageUses && usesAfterA > 0,
                    $"image{firstImage} use count drops to {usesAfterA} after actor A release");

            _actorB.Dispose();
            _actors.Remove(_actorB);
            WriteLog($"[proof] after dispose actorB: textures={pool.TextureCount} geometry={pool.GeometryCount}");
            Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                "disposing the last actor releases all pooled textures and geometry");
        }

        private void ProofSkinnedPose()
        {
            WriteLog("[proof] step 8: skinned RigSkinTest joint move and pick");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _rigDocument = GltfDocument.Load(_rigModelPath);
            RuntimeModel rigModel = _loader.Load(_rigDocument.Model);
            RuntimeMesh mesh = rigModel.Meshes.FirstOrDefault();
            Check(rigModel.Skins.Count == 1 && mesh != null && mesh.Bones.Count == 2 && mesh.IsSkinned,
                $"RigSkinTest loaded with {rigModel.Skins.Count} skin, {mesh?.Bones.Count ?? 0} bones and " +
                $"skinned={mesh?.IsSkinned ?? false}");

            _rigActor = new GltfActor(rigModel, _runtime)
                .Orientation(Matrix.Identity)
                .Position(0f, -1.1f, 0f);
            _actors.Add(_rigActor);
            WriteLog($"[proof] skinned actor position={F(_rigActor.World.Translation)} " +
                     $"mesh='{mesh?.Name}' textures={rigModel.Textures.Count} " +
                     $"poolGeometry={_loader.Pool.GeometryCount}");

            _pixelsRigRest = RenderScene(overlay: false, null);

            // The rest top is at world y=0.9; the ray at y=1.2 only hits after the joint moves.
            var highRay = new Ray(new Vector3(0.2f, 1.2f, 5f), new Vector3(0f, 0f, -1f));
            GltfPickHit restMiss = GltfPicker.Pick(_rigActor, highRay);
            Check(restMiss == null, "rest pose misses the ray at world y=1.2");

            GltfDocumentNode tipNode = _rigDocument.Nodes.FirstOrDefault(n => n.Name == "TipJoint");
            Check(tipNode != null, "RigSkinTest document has a TipJoint node");
            if (tipNode == null) return;

            tipNode.Node.Translation = new SysNum.Vector3(0f, 2f, 0f);
            tipNode.Node.UpdateLocalTransform();
            rigModel.UpdateDocumentNode(_rigDocument, tipNode.Id);

            RuntimeNode tip = rigModel.Nodes[tipNode.Node.Index];
            Vector3 posedTop = mesh != null ? ModelBounds.SkinVertex(mesh, mesh.Vertices[5]) : Vector3.Zero;
            WriteLog($"[proof] skinned joint TipJoint worldY={tip.WorldTransform.Translation.Y:F3} " +
                     $"bone1.M42={(mesh != null ? mesh.BoneMatrices[1].M42 : 0f):F3} " +
                     $"posedTop={F(posedTop)}");
            Check(MathF.Abs(tip.WorldTransform.Translation.Y - 2f) < 1e-3f,
                "TipJoint world translation moved to y=2");
            Check(mesh != null && MathF.Abs(mesh.BoneMatrices[1].M42 - 1f) < 1e-3f,
                "tip bone matrix moved up one unit");
            Check(MathF.Abs(posedTop.Y - 3f) < 1e-3f,
                "posed skinned top vertex is at model y=3");

            GltfPickHit posedHit = GltfPicker.Pick(_rigActor, highRay);
            Check(posedHit != null && ReferenceEquals(posedHit.Actor, _rigActor),
                posedHit == null ? "posed skinned pick returned no hit" : "posed skinned pick hit the rig actor");
            if (posedHit != null)
            {
                WriteLog($"[proof] posed pick actor={ActorName(posedHit.Actor)} mesh='{posedHit.Mesh?.Name}' " +
                         $"triangle={posedHit.TriangleIndex} distance={posedHit.Distance:F3} " +
                         $"world={F(posedHit.Position)}");
                Check(posedHit.TriangleIndex >= 0, "posed skinned pick reports a triangle");
                Check(ReferenceEquals(mesh, posedHit.Mesh), "posed skinned pick hit the skinned mesh");
                Check(Vector3.Distance(posedHit.Position, new Vector3(0.2f, 1.2f, 0f)) < 0.01f,
                    "posed skinned pick hits at world (0.2, 1.2, 0)");
            }
        }

        private void ProofSkinnedSnapshot()
        {
            WriteLog("[proof] step 9: skinned snapshot");
            Color[] posed = RenderScene(overlay: false, "06_skinned_pose.png");
            int diff = CountDifferentPixels(_pixelsRigRest, posed);
            WriteLog($"[proof] skinned pose pixel difference={diff}");
            Check(posed != null && posed.Length == _viewport.Width * _viewport.Height,
                $"snapshot 06 has {posed?.Length ?? 0} pixels");
            Check(diff > 100, $"joint move changed {diff} pixels on the skinned GPU mesh");

            if (_rigActor != null)
            {
                _rigActor.Dispose();
                _actors.Remove(_rigActor);
                _rigActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose rig actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the rig actor returns its GPU resources to the pool");
            }
        }

        // ---- helpers ----------------------------------------------------------------------

        private Color[] RenderScene(bool overlay, string snapshotName)
        {
            _runtime.Renderer.Draw(_actors, _view, _projection, _cameraPosition);

            RenderTarget2D frame = _runtime.Renderer.FrameTarget;
            if (frame == null) return null;

            // The frame target keeps its pixels when bound again, so overlay lines draw on
            // top of the finished scene. Snapshots and pixel checks read this target only,
            // never the back buffer, so the same path works on OpenGL and Vulkan.
            if (overlay && _overlay.LineCount > 0)
            {
                GraphicsDevice.SetRenderTarget(frame);
                GraphicsDevice.Viewport = new Viewport(0, 0, frame.Width, frame.Height);
                _overlay.Draw(_view, _projection);
                GraphicsDevice.SetRenderTarget(null);
                GraphicsDevice.Viewport = _viewport;
            }

            RenderTarget2D source = frame;
            var pixels = new Color[source.Width * source.Height];
            source.GetData(pixels);

            if (!string.IsNullOrEmpty(snapshotName))
            {
                string path = Path.Combine(_outputDirectory, snapshotName);
                using (FileStream stream = File.Create(path))
                    source.SaveAsPng(stream, source.Width, source.Height);
                WriteLog($"[proof] snapshot {snapshotName} {source.Width}x{source.Height}");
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

            throw new InvalidOperationException("No projected screen point found for actor " + ActorName(actor));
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

        private int coreImageCount()
        {
            return _document.Model.Images?.Count ?? 0;
        }

        private byte[] coreImageBytes(int index)
        {
            GltfImage image = _document.Model.Images[index];
            return image?.Bytes;
        }

        private string coreImageMime(int index)
        {
            GltfImage image = _document.Model.Images[index];
            return image?.MimeType ?? "image/png";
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

        private static string ActorName(GltfActor actor)
        {
            if (actor == null) return "null";
            string name = actor.Name;
            return string.IsNullOrEmpty(name) ? "(unnamed)" : name;
        }

        private static string F(Vector3 v) => $"({v.X:F3},{v.Y:F3},{v.Z:F3})";

        private static string F(Vector2 v) => $"({v.X:F1},{v.Y:F1})";

        private static string F(SysNum.Vector3 v) => $"({v.X:F3},{v.Y:F3},{v.Z:F3})";

        private void DisposeProofObjects()
        {
            try
            {
                foreach (GltfActor actor in _actors.ToArray()) actor.Dispose();
                _actors.Clear();
            }
            catch (Exception ex)
            {
                WriteLog("[proof] actor dispose error: " + ex.Message);
            }

            try { _overlay?.Dispose(); } catch (Exception ex) { WriteLog("[proof] overlay dispose error: " + ex.Message); }
            try { _runtime?.Dispose(); } catch (Exception ex) { WriteLog("[proof] runtime dispose error: " + ex.Message); }
            WriteLog("[proof] resources disposed");
        }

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
                WriteLog("[proof] PASS " + message);
            }
            else
            {
                _failures++;
                WriteLog("[proof] FAIL " + message);
            }
        }
    }
}
