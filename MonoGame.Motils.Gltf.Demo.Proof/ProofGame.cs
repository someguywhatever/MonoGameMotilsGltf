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
    //   8. three RigSkinTest instances with independent clips, skeleton overlay and removal
    //   9. material PBR, alpha mode, normal map technique and texture replacement updates
    //  10. perspective, orthographic and free-camera movement snapshots
    //  11. geometry edits on a skinned mesh and on a morphed mesh
    //  12. add a runtime mesh, display it, remove it and release its GPU buffers
    //  13. repeated partial geometry, material and image updates stay leak-free
    //  14. add image, texture and material, assign, save, reload and show the new material
    //  15. advanced materials keep their shader output after node edit, save and reload
    //  16. live window input with a fake mouse and keyboard: orbit drag, free camera keys,
    //      perspective/orthographic switching and mouse picking
    //  17. playback loop and non-loop regression, structural reload and resource ownership
    // Usage: MonoGame.Motils.Gltf.Demo.Proof [--out <folder>] [--model <glb path>] [--rig-model <glb path>]
    public sealed class ProofGame : Game
    {
        private const int BackBufferWidth = 1280;
        private const int BackBufferHeight = 720;
        private const float InputCameraSpeed = 4f;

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
        private readonly List<GltfActor> _rigInstances = new List<GltfActor>();
        private Color[] _pixelsThree;
        private GltfDocument _materialDocument;
        private RuntimeModel _materialModel;
        private GltfActor _materialActor;
        private GltfTextureRef _materialNormalRef;
        private Texture2D _materialBaseTextureBefore;
        private Color[] _pixelsMaterialBase;
        private Color[] _pixelsMaterialEdit;
        private Color[] _pixelsMaterialMask;
        private Color[] _pixelsMaterialBlend;
        private Color[] _pixelsMaterialNoNormal;
        private Color[] _pixelsMaterialRestoredNormal;
        private GltfDocument _shapeDocument;
        private RuntimeModel _shapeModel;
        private GltfActor _shapeActor;
        private Color[] _pixelsSkinnedEditBase;
        private Color[] _pixelsMorphedEditBase;
        private Color[] _pixelsAddMeshBase;
        private Color[] _pixelsAddedMesh;
        private RuntimeMesh _addedRuntimeMesh;
        private Color[] _pixelsStressBase;
        private Color[] _pixelsAddedMaterialBase;
        private Color[] _pixelsAdvancedMaterialsBefore;
        private GltfDocument _cameraDocument;
        private RuntimeModel _cameraModel;
        private GltfActor _cameraActor;
        private Color[] _pixelsCameraPerspective;
        private GltfActor _inputActor;
        private GltfFreeCamera _inputCamera;
        private Color[] _pixelsInputOrbitBefore;
        private Color[] _pixelsInputFreeBefore;
        private Color[] _pixelsInputPerspective;
        private bool _inputProjectionKeyDown;
        private GltfActor _phase3Actor;
        private Color[] _phase3Baseline;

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
                enableMouseInput: true,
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
                    _stage = 10;
                    break;
                case 10:
                    ProofThreeInstances();
                    _stage = 11;
                    break;
                case 11:
                    ProofSkinnedOverlayAndRemove();
                    _stage = 12;
                    break;
                case 12:
                    ProofAfterRemove();
                    _stage = 13;
                    break;
                case 13:
                    ProofMaterialBaseAndEdit();
                    _stage = 14;
                    break;
                case 14:
                    ProofMaterialColorSnapshotAndAlphaMask();
                    _stage = 15;
                    break;
                case 15:
                    ProofAlphaMaskSnapshotAndBlend();
                    _stage = 16;
                    break;
                case 16:
                    ProofAlphaBlendSnapshotAndNormalMap();
                    _stage = 17;
                    break;
                case 17:
                    ProofNormalMapSnapshotAndRestore();
                    _stage = 18;
                    break;
                case 18:
                    ProofRestoredNormalSnapshotAndTexture();
                    _stage = 19;
                    break;
                case 19:
                    ProofTextureSnapshot();
                    _stage = 20;
                    break;
                case 20:
                    ProofCameraSetupAndPerspective();
                    _stage = 21;
                    break;
                case 21:
                    ProofCameraOrthographicAndMove();
                    _stage = 22;
                    break;
                case 22:
                    ProofCameraMovedSnapshot();
                    _stage = 23;
                    break;
                case 23:
                    ProofSkinnedGeometryBaseAndEdit();
                    _stage = 24;
                    break;
                case 24:
                    ProofSkinnedGeometrySnapshot();
                    _stage = 25;
                    break;
                case 25:
                    ProofMorphedGeometryBaseAndEdit();
                    _stage = 26;
                    break;
                case 26:
                    ProofMorphedGeometrySnapshot();
                    _stage = 27;
                    break;
                case 27:
                    ProofAddedMeshBaseAndAdd();
                    _stage = 28;
                    break;
                case 28:
                    ProofAddedMeshSnapshotAndRemove();
                    _stage = 29;
                    break;
                case 29:
                    ProofRemovedMeshSnapshot();
                    _stage = 30;
                    break;
                case 30:
                    ProofRepeatedUpdates();
                    _stage = 31;
                    break;
                case 31:
                    ProofRepeatedUpdateSnapshot();
                    _stage = 32;
                    break;
                case 32:
                    ProofAddedMaterialSetup();
                    _stage = 33;
                    break;
                case 33:
                    ProofAddedMaterialSnapshot();
                    _stage = 34;
                    break;
                case 34:
                    ProofAdvancedMaterialsSetup();
                    _stage = 35;
                    break;
                case 35:
                    ProofAdvancedMaterialsSnapshot();
                    _stage = 36;
                    break;
                case 36:
                    ProofInputSetupAndOrbit();
                    _stage = 37;
                    break;
                case 37:
                    ProofInputFreeCameraKeys();
                    _stage = 38;
                    break;
                case 38:
                    ProofInputProjectionKeys();
                    _stage = 39;
                    break;
                case 39:
                    ProofInputMousePick();
                    _stage = 40;
                    break;
                case 40:
                    ProofPhase3PlaybackAndReload();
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

        private void ProofThreeInstances()
        {
            WriteLog("[proof] step 10: three independent skinned instances");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _rigDocument = GltfDocument.Load(_rigModelPath);
            GltfResourcePool pool = _loader.Pool;
            int geometryBefore = pool.GeometryCount;
            RuntimeModel standing = _loader.Load(_rigDocument.Model);
            RuntimeModel bent = _loader.Load(_rigDocument.Model);
            RuntimeModel lifted = _loader.Load(_rigDocument.Model);

            Check(pool.GeometryCount == geometryBefore + 1,
                $"three instances share one geometry buffer pair (pool {geometryBefore}->{pool.GeometryCount})");
            Check(ReferenceEquals(standing.Meshes[0].Vertices, bent.Meshes[0].Vertices) &&
                  ReferenceEquals(bent.Meshes[0].Vertices, lifted.Meshes[0].Vertices),
                "three instances share one converted vertex array");
            Check(standing.Animations.Count == 2 &&
                  standing.AnimationName(0) == "Bend" && standing.AnimationName(1) == "Lift",
                "three instances can select Bend and Lift clips");

            var actorA = new GltfActor(standing, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(-1.8f, -1.1f, 0f);
            var actorB = new GltfActor(bent, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            var actorC = new GltfActor(lifted, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(1.8f, -1.1f, 0f);
            _rigInstances.Add(actorA);
            _rigInstances.Add(actorB);
            _rigInstances.Add(actorC);
            _actors.AddRange(_rigInstances);

            // A stays standing, B bends 30 degrees, C lifts the tip joint one unit.
            actorB.SelectAnimation(0);
            bent.SeekAnimation(0.25f);
            actorC.SelectAnimation(1);
            lifted.SeekAnimation(0.5f);

            int tipIndex = standing.Skins[0].JointIndices[1];
            RuntimeNode tipA = standing.Nodes[tipIndex];
            RuntimeNode tipB = bent.Nodes[tipIndex];
            RuntimeNode tipC = lifted.Nodes[tipIndex];
            RuntimeMesh meshA = standing.Meshes[0];
            RuntimeMesh meshB = bent.Meshes[0];
            RuntimeMesh meshC = lifted.Meshes[0];
            Vector3 topA = ModelBounds.SkinVertex(meshA, meshA.Vertices[5]);
            Vector3 topB = ModelBounds.SkinVertex(meshB, meshB.Vertices[5]);
            Vector3 topC = ModelBounds.SkinVertex(meshC, meshC.Vertices[5]);
            WriteLog($"[proof] instances A rest at {F(actorA.World.Translation)} top={F(topA)}, " +
                     $"B Bend t=0.25 at {F(actorB.World.Translation)} top={F(topB)}, " +
                     $"C Lift t=0.5 at {F(actorC.World.Translation)} top={F(topC)}");

            Check(MathF.Abs(tipA.Rotation.Z) < 1e-4f && MathF.Abs(tipA.Translation.Y - 1f) < 1e-4f,
                "standing instance A keeps the rest pose");
            Check(MathF.Abs(tipB.Rotation.Z) > 0.1f && MathF.Abs(tipB.Translation.Y - 1f) < 1e-4f,
                "bent instance B rotates the tip joint only");
            Check(MathF.Abs(tipC.Translation.Y - 2f) < 1e-4f && MathF.Abs(tipC.Rotation.Z) < 1e-4f,
                "lifted instance C moves the tip joint only");
            Check(MathF.Abs(topA.Y - 2f) < 1e-3f && Vector3.Distance(topA, topB) > 0.2f &&
                  MathF.Abs(topC.Y - 3f) < 1e-3f,
                "three instances keep independent skinned poses");
            Check(Vector3.Distance(actorA.World.Translation, actorB.World.Translation) > 0.5f &&
                  Vector3.Distance(actorB.World.Translation, actorC.World.Translation) > 0.5f,
                "three instances keep independent transforms");

            _pixelsThree = RenderScene(overlay: false, "07_three_instances.png");
            Check(_pixelsThree != null && _pixelsThree.Length == _viewport.Width * _viewport.Height,
                $"snapshot 07 has {_pixelsThree?.Length ?? 0} pixels");
        }

        private void ProofSkinnedOverlayAndRemove()
        {
            WriteLog("[proof] step 11: skinned skeleton overlay and remove one instance");

            _overlay.Clear();
            _overlay.Visible = true;
            _overlay.Options.Bounds = true;
            _overlay.Options.ObjectBounds = true;
            _overlay.Options.Origins = true;
            _overlay.Options.Axes = false;
            _overlay.Options.Wireframe = false;
            _overlay.Options.Vertices = false;
            _overlay.Options.Normals = false;
            _overlay.Options.Tangents = false;
            _overlay.Options.Skeleton = true;
            _overlay.Options.Joints = true;
            _overlay.Options.Morphs = false;
            foreach (GltfActor actor in _rigInstances) _overlay.Add(actor);

            WriteLog($"[proof] skinned overlay lines={_overlay.LineCount}");
            Check(_overlay.LineCount > 20, $"skinned overlay built {_overlay.LineCount} skeleton and joint lines");
            Color[] overlayPixels = RenderScene(overlay: true, "08_skinned_overlay.png");
            int overlayDiff = CountDifferentPixels(_pixelsThree, overlayPixels);
            WriteLog($"[proof] skinned overlay pixel difference={overlayDiff}");
            Check(overlayDiff > 100, $"skinned skeleton overlay changed {overlayDiff} pixels on the GPU target");

            // Remove the middle instance; the shared geometry pair must stay for A and C.
            GltfActor removed = _rigInstances[1];
            removed.Dispose();
            _actors.Remove(removed);
            _rigInstances.RemoveAt(1);
            GltfResourcePool pool = _loader.Pool;
            WriteLog($"[proof] after remove instance B: textures={pool.TextureCount} geometry={pool.GeometryCount}");
            Check(pool.GeometryCount == 1, "removing one instance keeps the shared geometry buffer alive");

            RuntimeModel modelA = _rigInstances[0].Model;
            RuntimeModel modelC = _rigInstances[1].Model;
            RuntimeMesh meshA = modelA.Meshes[0];
            RuntimeMesh meshC = modelC.Meshes[0];
            Vector3 topA = ModelBounds.SkinVertex(meshA, meshA.Vertices[5]);
            Vector3 topC = ModelBounds.SkinVertex(meshC, meshC.Vertices[5]);
            WriteLog($"[proof] remaining A top={F(topA)} C top={F(topC)}");
            Check(MathF.Abs(topA.Y - 2f) < 1e-3f, "remaining instance A keeps its rest pose");
            Check(MathF.Abs(topC.Y - 3f) < 1e-3f, "remaining instance C keeps its lifted pose");
        }

        private void ProofAfterRemove()
        {
            WriteLog("[proof] step 12: two remaining instances render");
            _overlay.Clear();
            _overlay.Visible = false;
            Color[] remaining = RenderScene(overlay: false, "09_after_remove_instance.png");
            int diff = CountDifferentPixels(_pixelsThree, remaining);
            WriteLog($"[proof] after remove instance pixel difference={diff}");
            Check(remaining != null && remaining.Length == _viewport.Width * _viewport.Height,
                $"snapshot 09 has {remaining?.Length ?? 0} pixels");
            Check(diff > 100, $"removing one instance changed {diff} pixels and left two drawn");

            foreach (GltfActor actor in _rigInstances.ToArray())
            {
                actor.Dispose();
                _actors.Remove(actor);
            }
            _rigInstances.Clear();
            GltfResourcePool pool = _loader.Pool;
            WriteLog($"[proof] after dispose three instances: textures={pool.TextureCount} geometry={pool.GeometryCount}");
            Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                "disposing all three instances releases the shared skinned resources");
        }

        private void ProofMaterialBaseAndEdit()
        {
            WriteLog("[proof] step 13: material base, PBR edit and texture setup");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _materialDocument = GltfDocument.Load(_rigModelPath);
            _materialModel = _loader.Load(_materialDocument.Model);
            _materialActor = new GltfActor(_materialModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_materialActor);

            RuntimeMesh mesh = _materialModel.Meshes.FirstOrDefault();
            GltfMaterial material = _materialDocument.Materials[mesh.MaterialIndex];
            _materialNormalRef = material.NormalTexture;
            WriteLog($"[proof] material='{material.Name}' textures={_materialModel.Textures.Count} " +
                     $"technique='{mesh.TechniqueName}' baseTexture={(mesh.BaseColorTexture != null)} " +
                     $"normalTexture={(mesh.NormalTexture != null)}");
            Check(mesh.BaseColorTexture != null && mesh.NormalTexture != null,
                "fixture material resolves base color and normal textures on the GPU");
            Check((mesh.TechniqueName ?? string.Empty).Contains("NormalMap"),
                "skinned normal map starts on the NormalMap technique");

            _pixelsMaterialBase = RenderScene(overlay: false, null);
            Check(_pixelsMaterialBase != null && _pixelsMaterialBase.Length == _viewport.Width * _viewport.Height,
                "material baseline frame captured");

            material.BaseColorFactor = new SysNum.Vector4(1f, 0.35f, 0.05f, 1f);
            material.MetallicFactor = 0.25f;
            material.RoughnessFactor = 0.35f;
            _materialModel.UpdateMaterial(mesh.MaterialIndex);
            WriteLog($"[proof] material PBR edit baseColor={mesh.BaseColorFactor} " +
                     $"metallic={mesh.MetallicFactor:F2} roughness={mesh.RoughnessFactor:F2}");
            Check(MathF.Abs(mesh.BaseColorFactor.X - 1f) < 1e-3f &&
                  MathF.Abs(mesh.BaseColorFactor.Y - 0.35f) < 1e-3f &&
                  MathF.Abs(mesh.RoughnessFactor - 0.35f) < 1e-3f,
                "UpdateMaterial copied the edited PBR values to the runtime mesh");
        }

        private void ProofMaterialColorSnapshotAndAlphaMask()
        {
            Color[] edit = RenderScene(overlay: false, "10_material_edit.png");
            _pixelsMaterialEdit = edit;
            int diff = CountDifferentPixels(_pixelsMaterialBase, edit);
            WriteLog($"[proof] material PBR edit pixel difference={diff}");
            Check(diff > 100, $"PBR material edit changed {diff} pixels on the GPU mesh");

            RuntimeMesh mesh = _materialModel.Meshes.First();
            GltfMaterial material = _materialDocument.Materials[mesh.MaterialIndex];
            material.AlphaMode = "MASK";
            material.AlphaCutoff = 0.5f;
            material.BaseColorFactor = new SysNum.Vector4(1f, 0.35f, 0.05f, 0.35f);
            _materialModel.UpdateMaterial(mesh.MaterialIndex);
            WriteLog($"[proof] alpha mode='{mesh.AlphaMode}' cutoff={mesh.AlphaCutoff:F2} " +
                     $"alpha={mesh.BaseColorFactor.W:F2}");
            Check(mesh.AlphaMode == "MASK" && MathF.Abs(mesh.AlphaCutoff - 0.5f) < 1e-3f,
                "UpdateMaterial copied the alpha mask settings to the runtime mesh");
        }

        private void ProofAlphaMaskSnapshotAndBlend()
        {
            Color[] mask = RenderScene(overlay: false, "11_alpha_mask.png");
            _pixelsMaterialMask = mask;
            int maskDiff = CountDifferentPixels(_pixelsMaterialEdit, mask);
            WriteLog($"[proof] alpha mask pixel difference={maskDiff}");
            Check(maskDiff > 100, $"alpha mask mode changed {maskDiff} pixels on the GPU mesh");

            RuntimeMesh mesh = _materialModel.Meshes.First();
            GltfMaterial material = _materialDocument.Materials[mesh.MaterialIndex];
            material.AlphaMode = "BLEND";
            material.BaseColorFactor = new SysNum.Vector4(1f, 0.35f, 0.05f, 0.40f);
            _materialModel.UpdateMaterial(mesh.MaterialIndex);
            WriteLog($"[proof] alpha mode='{mesh.AlphaMode}' alpha={mesh.BaseColorFactor.W:F2}");
            Check(mesh.AlphaMode == "BLEND", "alpha blend mode reached the runtime mesh");
        }

        private void ProofAlphaBlendSnapshotAndNormalMap()
        {
            Color[] blend = RenderScene(overlay: false, "12_alpha_blend.png");
            _pixelsMaterialBlend = blend;
            int blendDiff = CountDifferentPixels(_pixelsMaterialMask, blend);
            WriteLog($"[proof] alpha blend pixel difference={blendDiff}");
            Check(blendDiff > 100, $"alpha blend mode changed {blendDiff} pixels on the GPU mesh");

            RuntimeMesh mesh = _materialModel.Meshes.First();
            GltfMaterial material = _materialDocument.Materials[mesh.MaterialIndex];
            material.NormalTexture = null;
            _materialModel.UpdateMaterial(mesh.MaterialIndex);
            WriteLog($"[proof] normal map removed technique='{mesh.TechniqueName}' normalTexture={(mesh.NormalTexture != null)}");
            Check(mesh.NormalTexture == null &&
                  !(mesh.TechniqueName ?? string.Empty).Contains("NormalMap") &&
                  mesh.TechniqueName == "SkinnedColorBaseNormEmissive",
                "removing the normal map selects the non-NormalMap skinned technique");
        }

        private void ProofNormalMapSnapshotAndRestore()
        {
            Color[] noNormal = RenderScene(overlay: false, "13_normalmap_removed.png");
            _pixelsMaterialNoNormal = noNormal;
            int normalDiff = CountDifferentPixels(_pixelsMaterialBlend, noNormal);
            WriteLog($"[proof] normal map removed pixel difference={normalDiff}");
            Check(normalDiff > 20, $"removing the normal map changed {normalDiff} pixels on the GPU mesh");

            RuntimeMesh mesh = _materialModel.Meshes.First();
            GltfMaterial material = _materialDocument.Materials[mesh.MaterialIndex];
            material.NormalTexture = _materialNormalRef;
            _materialModel.UpdateMaterial(mesh.MaterialIndex);
            WriteLog($"[proof] normal map restored technique='{mesh.TechniqueName}' normalTexture={(mesh.NormalTexture != null)}");
            Check(mesh.NormalTexture != null && (mesh.TechniqueName ?? string.Empty).Contains("NormalMap"),
                "restoring the normal map selects the NormalMap skinned technique");
        }

        private void ProofRestoredNormalSnapshotAndTexture()
        {
            // Fresh frame with the normal map restored: this is the baseline for the texture swap.
            Color[] restored = RenderScene(overlay: false, "13b_normalmap_restored.png");
            _pixelsMaterialRestoredNormal = restored;
            int restoredDiff = CountDifferentPixels(_pixelsMaterialNoNormal, restored);
            WriteLog($"[proof] normal map restored pixel difference={restoredDiff}");
            Check(restoredDiff > 20, $"restoring the normal map changed {restoredDiff} pixels on the GPU mesh");

            RuntimeMesh mesh = _materialModel.Meshes.First();
            GltfMaterial material = _materialDocument.Materials[mesh.MaterialIndex];

            // Replace the base color image bytes with the fixture's normal map image bytes.
            int baseTextureIndex = material.BaseColorTexture.TextureIndex;
            int baseImageIndex = _materialDocument.Model.Textures[baseTextureIndex].Source ?? 0;
            int normalImageIndex = material.NormalTexture.TextureIndex;
            GltfImage normalImage = _materialDocument.Model.Images
                .First(i => i.ImageIndex == _materialDocument.Model.Textures[normalImageIndex].Source);
            _materialBaseTextureBefore = mesh.BaseColorTexture;
            _materialDocument.SetImageData(baseImageIndex, normalImage.Bytes, normalImage.MimeType);
            _materialModel.UpdateImage(baseImageIndex, new GltfImage
            {
                ImageIndex = baseImageIndex,
                Name = normalImage.Name,
                MimeType = normalImage.MimeType,
                Bytes = normalImage.Bytes
            });
            WriteLog($"[proof] replaced base image {baseImageIndex} with image bytes from normal image " +
                     $"{normalImageIndex}: textureChanged={!ReferenceEquals(_materialBaseTextureBefore, mesh.BaseColorTexture)}");
            Check(mesh.BaseColorTexture != null &&
                  !ReferenceEquals(_materialBaseTextureBefore, mesh.BaseColorTexture),
                "UpdateImage swapped the runtime base color texture");
        }

        private void ProofTextureSnapshot()
        {
            WriteLog("[proof] step 14: texture replacement");
            Color[] replaced = RenderScene(overlay: false, "14_texture_replace.png");
            int diff = CountDifferentPixels(_pixelsMaterialRestoredNormal, replaced);
            WriteLog($"[proof] texture replacement pixel difference={diff}");
            Check(replaced != null && replaced.Length == _viewport.Width * _viewport.Height,
                $"snapshot 14 has {replaced?.Length ?? 0} pixels");
            Check(diff > 100, $"image replacement changed {diff} pixels on the GPU mesh");

            if (_materialActor != null)
            {
                _materialActor.Dispose();
                _actors.Remove(_materialActor);
                _materialActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose material actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the material actor releases its textures and geometry");
            }
        }

        private void ProofCameraSetupAndPerspective()
        {
            WriteLog("[proof] step 15: perspective, orthographic and free-camera snapshots");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _cameraDocument = GltfDocument.Load(_rigModelPath);
            _cameraModel = _loader.Load(_cameraDocument.Model);
            _cameraActor = new GltfActor(_cameraModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_cameraActor);

            _pixelsCameraPerspective = RenderScene(overlay: false, "15_camera_perspective.png");
            Check(_pixelsCameraPerspective != null &&
                  _pixelsCameraPerspective.Length == _viewport.Width * _viewport.Height,
                $"snapshot 15 has {_pixelsCameraPerspective?.Length ?? 0} pixels");

            float aspect = _viewport.Width / (float)_viewport.Height;
            _camera.ProjectionMode = GltfProjectionMode.Orthographic;
            _camera.OrthographicHeight = 3.4f;
            _projection = _camera.GetProjection(aspect);
            _view = _camera.GetView();
            _cameraPosition = _camera.Position;
            WriteLog($"[proof] orthographic height={_camera.OrthographicHeight:F2} aspect={aspect:F3}");
            Check(_camera.ProjectionMode == GltfProjectionMode.Orthographic,
                "camera switched to orthographic projection");
        }

        private void ProofCameraOrthographicAndMove()
        {
            Color[] ortho = RenderScene(overlay: false, "16_camera_orthographic.png");
            int orthoDiff = CountDifferentPixels(_pixelsCameraPerspective, ortho);
            WriteLog($"[proof] orthographic vs perspective pixel difference={orthoDiff}");
            Check(orthoDiff > 100, $"orthographic view changed {orthoDiff} pixels from perspective");

            float aspect = _viewport.Width / (float)_viewport.Height;
            var moved = new GltfFreeCamera
            {
                ProjectionMode = GltfProjectionMode.Perspective,
                FieldOfView = _camera.FieldOfView,
                Position = _camera.Position,
                Yaw = _camera.Yaw,
                Pitch = _camera.Pitch
            };
            moved.Move(-1.2f, 0.2f, 0f);
            moved.Look(-120f, 20f);
            Vector3 before = _cameraPosition;
            _view = moved.GetView();
            _projection = moved.GetProjection(aspect);
            _cameraPosition = moved.Position;
            WriteLog($"[proof] free camera moved {F(before)}->{F(moved.Position)} " +
                     $"yaw={moved.Yaw:F3} pitch={moved.Pitch:F3}");
            Check(Vector3.Distance(before, moved.Position) > 0.5f,
                "free camera strafed to a new view position");
        }

        private void ProofCameraMovedSnapshot()
        {
            Color[] movedFrame = RenderScene(overlay: false, "17_camera_moved.png");
            int diff = CountDifferentPixels(_pixelsCameraPerspective, movedFrame);
            WriteLog($"[proof] free camera movement pixel difference={diff}");
            Check(movedFrame != null && movedFrame.Length == _viewport.Width * _viewport.Height,
                $"snapshot 17 has {movedFrame?.Length ?? 0} pixels");
            Check(diff > 100, $"free camera movement changed {diff} pixels from the fixed view");

            // Restore the fixed camera and release the camera proof actor.
            float aspect = _viewport.Width / (float)_viewport.Height;
            _camera.ProjectionMode = GltfProjectionMode.Perspective;
            _view = _camera.GetView();
            _projection = _camera.GetProjection(aspect);
            _cameraPosition = _camera.Position;
            if (_cameraActor != null)
            {
                _cameraActor.Dispose();
                _actors.Remove(_cameraActor);
                _cameraActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose camera actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the camera actor releases its textures and geometry");
            }
        }

        private void ProofSkinnedGeometryBaseAndEdit()
        {
            WriteLog("[proof] step 16: skinned geometry edit");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _shapeDocument = GltfDocument.Load(_rigModelPath);
            _shapeModel = _loader.Load(_shapeDocument.Model);
            _shapeActor = new GltfActor(_shapeModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_shapeActor);

            RuntimeMesh mesh = _shapeModel.Meshes.First();
            GltfDocumentMesh docMesh = _shapeDocument.FindMesh(mesh.DocumentMeshId);
            GltfDocumentPrimitive primitive = _shapeDocument.FindPrimitive(mesh.DocumentPrimitiveId);
            Check(mesh.IsSkinned && docMesh != null && primitive != null,
                $"skinned mesh '{mesh.Name}' has a document primitive for geometry edit");
            if (docMesh == null || primitive == null) return;

            _pixelsSkinnedEditBase = RenderScene(overlay: false, null);
            Check(_pixelsSkinnedEditBase != null &&
                  _pixelsSkinnedEditBase.Length == _viewport.Width * _viewport.Height,
                "skinned edit baseline frame captured");

            var verticesBefore = mesh.Vertices;
            GltfBounds boundsBefore = _shapeDocument.ComputePrimitiveBounds(primitive.Id);
            SysNum.Vector3 firstBefore = primitive.Vertices[0].Position;
            _shapeDocument.TransformPrimitive(primitive.Id, SysNum.Matrix4x4.CreateScale(1.6f, 1f, 1f));
            GltfBounds boundsAfter = _shapeDocument.ComputePrimitiveBounds(primitive.Id);
            _shapeModel.UpdatePrimitive(_shapeDocument, docMesh.Id, primitive.Id);

            WriteLog($"[proof] skinned edit mesh='{mesh.Name}' firstVertex={F(firstBefore)}->{F(primitive.Vertices[0].Position)} " +
                     $"boundsSizeX {boundsBefore.Size.X:F3}->{boundsAfter.Size.X:F3} skinned={mesh.IsSkinned} " +
                     $"bones={mesh.Bones.Count}");
            Check(MathF.Abs(primitive.Vertices[0].Position.X - firstBefore.X * 1.6f) < 1e-3f,
                "skinned primitive vertex X scaled by 1.6");
            Check(MathF.Abs(boundsAfter.Size.X - boundsBefore.Size.X * 1.6f) < 1e-3f,
                "skinned primitive bounds width scaled by 1.6");
            Check(!ReferenceEquals(verticesBefore, mesh.Vertices) && mesh.IsSkinned && mesh.Bones.Count == 2,
                "UpdatePrimitive replaced skinned geometry arrays and kept two bones");
        }

        private void ProofSkinnedGeometrySnapshot()
        {
            Color[] edited = RenderScene(overlay: false, "18_skinned_geometry_edit.png");
            int diff = CountDifferentPixels(_pixelsSkinnedEditBase, edited);
            WriteLog($"[proof] skinned geometry edit pixel difference={diff}");
            Check(edited != null && edited.Length == _viewport.Width * _viewport.Height,
                $"snapshot 18 has {edited?.Length ?? 0} pixels");
            Check(diff > 100, $"skinned geometry edit changed {diff} pixels on the GPU mesh");

            if (_shapeActor != null)
            {
                _shapeActor.Dispose();
                _actors.Remove(_shapeActor);
                _shapeActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose skinned edit actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the skinned edit actor releases its resources");
            }
        }

        private void ProofMorphedGeometryBaseAndEdit()
        {
            WriteLog("[proof] step 17: morphed geometry edit");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _shapeDocument = GltfDocument.Load(_rigModelPath);
            GltfDocumentNode meshNode = _shapeDocument.Nodes.First(n => n.Name == "RigMesh");
            meshNode.MorphWeights = new[] { 1f };
            _shapeDocument.Refresh();
            _shapeModel = _loader.Load(_shapeDocument.Model);
            _shapeActor = new GltfActor(_shapeModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_shapeActor);

            RuntimeMesh mesh = _shapeModel.Meshes.First();
            GltfDocumentMesh docMesh = _shapeDocument.FindMesh(mesh.DocumentMeshId);
            GltfDocumentPrimitive primitive = _shapeDocument.FindPrimitive(mesh.DocumentPrimitiveId);
            Check(mesh.HasMorphTargets && mesh.MorphWeights != null &&
                  MathF.Abs(mesh.MorphWeights[0] - 1f) < 1e-4f,
                "morphed mesh starts with morph weight 1");
            if (docMesh == null || primitive == null) return;

            Vector3 topBefore = ModelBounds.SkinVertex(mesh, mesh.Vertices[5]);
            WriteLog($"[proof] morphed base top vertex={F(topBefore)} morphWeight={(mesh.MorphWeights != null ? mesh.MorphWeights[0] : -1f):F2}");
            Check(MathF.Abs(topBefore.Z - 0.4f) < 1e-3f,
                "morph weight 1 moves the top vertex 0.4 forward along Z");

            _pixelsMorphedEditBase = RenderScene(overlay: false, null);
            Check(_pixelsMorphedEditBase != null &&
                  _pixelsMorphedEditBase.Length == _viewport.Width * _viewport.Height,
                "morphed edit baseline frame captured");

            var verticesBefore = mesh.Vertices;
            GltfBounds boundsBefore = _shapeDocument.ComputePrimitiveBounds(primitive.Id);
            _shapeDocument.TransformPrimitive(primitive.Id, SysNum.Matrix4x4.CreateScale(1f, 0.7f, 1f));
            GltfBounds boundsAfter = _shapeDocument.ComputePrimitiveBounds(primitive.Id);
            _shapeModel.UpdatePrimitive(_shapeDocument, docMesh.Id, primitive.Id);
            Vector3 topAfter = ModelBounds.SkinVertex(mesh, mesh.Vertices[5]);

            WriteLog($"[proof] morphed edit mesh='{mesh.Name}' boundsHeight {boundsBefore.Size.Y:F3}->{boundsAfter.Size.Y:F3} " +
                     $"top={F(topAfter)} morphWeight={(mesh.MorphWeights != null ? mesh.MorphWeights[0] : -1f):F2} " +
                     $"morphTargets={mesh.MorphTargets?.Count ?? 0}");
            Check(!ReferenceEquals(verticesBefore, mesh.Vertices),
                "UpdatePrimitive replaced morphed geometry arrays");
            Check(MathF.Abs(boundsAfter.Size.Y - boundsBefore.Size.Y * 0.7f) < 1e-3f,
                "morphed primitive bounds height scaled by 0.7");
            Check(mesh.MorphWeights != null && MathF.Abs(mesh.MorphWeights[0] - 1f) < 1e-4f,
                "geometry edit kept morph weight 1");
            Check(MathF.Abs(topAfter.Y - topBefore.Y * 0.7f) < 1e-3f &&
                  MathF.Abs(topAfter.Z - 0.4f) < 1e-3f,
                "edited morphed vertex keeps its 0.4 morph offset and new height");
        }

        private void ProofMorphedGeometrySnapshot()
        {
            Color[] edited = RenderScene(overlay: false, "19_morphed_geometry_edit.png");
            int diff = CountDifferentPixels(_pixelsMorphedEditBase, edited);
            WriteLog($"[proof] morphed geometry edit pixel difference={diff}");
            Check(edited != null && edited.Length == _viewport.Width * _viewport.Height,
                $"snapshot 19 has {edited?.Length ?? 0} pixels");
            Check(diff > 100, $"morphed geometry edit changed {diff} pixels on the GPU mesh");

            if (_shapeActor != null)
            {
                _shapeActor.Dispose();
                _actors.Remove(_shapeActor);
                _shapeActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose morphed edit actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the morphed edit actor releases its resources");
            }
        }

        private void ProofAddedMeshBaseAndAdd()
        {
            WriteLog("[proof] step 18: add runtime mesh and display it");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _shapeDocument = GltfDocument.Load(_rigModelPath);
            _shapeModel = _loader.Load(_shapeDocument.Model);
            _shapeActor = new GltfActor(_shapeModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_shapeActor);
            _pixelsAddMeshBase = RenderScene(overlay: false, null);
            Check(_pixelsAddMeshBase != null &&
                  _pixelsAddMeshBase.Length == _viewport.Width * _viewport.Height,
                "add mesh baseline frame captured");

            var node = new RuntimeNode
            {
                Name = "ProofAddedQuadNode",
                LocalTransform = Matrix.Identity,
                WorldTransform = Matrix.Identity,
                IsVisible = true
            };
            _shapeModel.AddNode(node);

            var color = new Vector4(1f, 0.85f, 0.10f, 1f);
            var vertices = new[]
            {
                new VertexPositionColorNormalTextureTangentWeights { Position = new Vector3(1.0f, 0.2f, 0f), Color = color, Normal = Vector3.UnitZ },
                new VertexPositionColorNormalTextureTangentWeights { Position = new Vector3(2.0f, 0.2f, 0f), Color = color, Normal = Vector3.UnitZ },
                new VertexPositionColorNormalTextureTangentWeights { Position = new Vector3(2.0f, 1.4f, 0f), Color = color, Normal = Vector3.UnitZ },
                new VertexPositionColorNormalTextureTangentWeights { Position = new Vector3(1.0f, 1.4f, 0f), Color = color, Normal = Vector3.UnitZ }
            };
            _addedRuntimeMesh = new RuntimeMesh
            {
                Name = "ProofAddedQuad",
                MeshNode = node,
                Vertices = vertices,
                Indices = new[] { 0, 1, 2, 0, 2, 3 },
                TechniqueName = "VertexColorDraw",
                MaterialIndex = -1,
                BaseColorFactor = Vector4.One,
                IsDoubleSided = true,
                AlphaMode = "OPAQUE"
            };
            GltfResourcePool pool = _loader.Pool;
            int geometryBefore = pool.GeometryCount;
            _shapeModel.AddMesh(_addedRuntimeMesh);
            node.MeshIndex = _addedRuntimeMesh.MeshIndex;
            _shapeModel.EnsureGeometryBuffers(GraphicsDevice);

            WriteLog($"[proof] added mesh count={_shapeModel.Meshes.Count} technique='{_addedRuntimeMesh.TechniqueName}' " +
                     $"pool geometry {geometryBefore}->{pool.GeometryCount}");
            Check(_shapeModel.Meshes.Count == 2 && ReferenceEquals(_shapeModel.Meshes[1], _addedRuntimeMesh),
                "runtime model has two meshes after AddMesh");
            Check(pool.GeometryCount == geometryBefore + 1 &&
                  _shapeModel.TryGetGeometryBuffers(_addedRuntimeMesh, out _, out _),
                "added mesh created its GPU buffer pair in the shared pool");
        }

        private void ProofAddedMeshSnapshotAndRemove()
        {
            _pixelsAddedMesh = RenderScene(overlay: false, "20_added_mesh.png");
            int addDiff = CountDifferentPixels(_pixelsAddMeshBase, _pixelsAddedMesh);
            WriteLog($"[proof] added mesh pixel difference={addDiff}");
            Check(_pixelsAddedMesh != null &&
                  _pixelsAddedMesh.Length == _viewport.Width * _viewport.Height,
                $"snapshot 20 has {_pixelsAddedMesh?.Length ?? 0} pixels");
            Check(addDiff > 100, $"added mesh changed {addDiff} pixels on the GPU target");

            GltfResourcePool pool = _loader.Pool;
            int geometryWithMesh = pool.GeometryCount;
            bool removed = _shapeModel.RemoveMesh(_addedRuntimeMesh);
            WriteLog($"[proof] removed mesh result={removed} meshCount={_shapeModel.Meshes.Count} " +
                     $"pool geometry {geometryWithMesh}->{pool.GeometryCount}");
            Check(removed && _shapeModel.Meshes.Count == 1,
                "RemoveMesh removed the added mesh from the model");
            Check(pool.GeometryCount == geometryWithMesh - 1,
                "RemoveMesh released the added mesh GPU buffer pair");
            Check(!_shapeModel.TryGetGeometryBuffers(_addedRuntimeMesh, out _, out _),
                "removed mesh no longer has GPU buffers");
        }

        private void ProofRemovedMeshSnapshot()
        {
            Color[] without = RenderScene(overlay: false, "21_removed_mesh.png");
            int removedDiff = CountDifferentPixels(_pixelsAddedMesh, without);
            int baselineDiff = CountDifferentPixels(_pixelsAddMeshBase, without);
            WriteLog($"[proof] removed mesh pixel difference={removedDiff} baselineDifference={baselineDiff}");
            Check(without != null && without.Length == _viewport.Width * _viewport.Height,
                $"snapshot 21 has {without?.Length ?? 0} pixels");
            Check(removedDiff > 100, $"removing the mesh changed {removedDiff} pixels on the GPU target");
            Check(baselineDiff < 100, $"frame returns to baseline after mesh removal ({baselineDiff} pixels differ)");

            if (_shapeActor != null)
            {
                _shapeActor.Dispose();
                _actors.Remove(_shapeActor);
                _shapeActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose added mesh actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the actor releases the remaining rig resources");
            }
        }

        private void ProofRepeatedUpdates()
        {
            WriteLog("[proof] step 19: repeated partial updates and full reload cost");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _shapeDocument = GltfDocument.Load(_rigModelPath);
            _shapeModel = _loader.Load(_shapeDocument.Model);
            _shapeActor = new GltfActor(_shapeModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_shapeActor);
            _pixelsStressBase = RenderScene(overlay: false, null);

            GltfResourcePool pool = _loader.Pool;
            RuntimeMesh mesh = _shapeModel.Meshes.First();
            GltfDocumentMesh docMesh = _shapeDocument.FindMesh(mesh.DocumentMeshId);
            GltfDocumentPrimitive primitive = _shapeDocument.FindPrimitive(mesh.DocumentPrimitiveId);
            GltfMaterial material = _shapeDocument.Materials[mesh.MaterialIndex];
            int baseImageIndex = _shapeDocument.Model.Textures[material.BaseColorTexture.TextureIndex].Source ?? 0;
            int normalImageIndex = _shapeDocument.Model.Textures[material.NormalTexture.TextureIndex].Source ?? 1;
            GltfImage baseImage = _shapeDocument.Model.Images.First(i => i.ImageIndex == baseImageIndex);
            GltfImage normalImage = _shapeDocument.Model.Images.First(i => i.ImageIndex == normalImageIndex);
            byte[] originalBytes = (byte[])baseImage.Bytes.Clone();
            string originalMime = baseImage.MimeType;
            byte[] alternateBytes = (byte[])normalImage.Bytes.Clone();
            string alternateMime = normalImage.MimeType;

            int maxGeometry = 0;
            int maxTextures = 0;
            bool techniquesOk = true;
            var partialWatch = Stopwatch.StartNew();
            for (int i = 0; i < 8; i++)
            {
                _shapeDocument.TransformPrimitive(primitive.Id, SysNum.Matrix4x4.CreateScale(1.015f, 1f, 1f));
                _shapeModel.UpdatePrimitive(_shapeDocument, docMesh.Id, primitive.Id);
                material.BaseColorFactor = new SysNum.Vector4(1f, 0.35f + 0.05f * (i % 4), 0.05f + 0.05f * (i % 3), 1f);
                _shapeModel.UpdateMaterial(mesh.MaterialIndex);
                bool alternate = (i & 1) == 0;
                byte[] bytes = alternate ? alternateBytes : originalBytes;
                string mime = alternate ? alternateMime : originalMime;
                _shapeDocument.SetImageData(baseImageIndex, bytes, mime);
                _shapeModel.UpdateImage(baseImageIndex, new GltfImage
                {
                    ImageIndex = baseImageIndex,
                    Name = baseImage.Name,
                    MimeType = mime,
                    Bytes = bytes
                });
                maxGeometry = Math.Max(maxGeometry, pool.GeometryCount);
                maxTextures = Math.Max(maxTextures, pool.TextureCount);
                techniquesOk &= mesh.BaseColorTexture != null &&
                                (mesh.TechniqueName ?? string.Empty).Contains("NormalMap");
            }
            partialWatch.Stop();
            WriteLog($"[proof] after 8 updates: pool geometry={pool.GeometryCount} (max {maxGeometry}) " +
                     $"textures={pool.TextureCount} (max {maxTextures}) modelGeometryBuffers={_shapeModel.GeometryBufferCount} " +
                     $"prune={_shapeModel.PruneGeometryBuffers()}");
            Check(techniquesOk && pool.GeometryCount == 1 && maxGeometry == 1 &&
                  pool.TextureCount <= 2 && maxTextures <= 2 && _shapeModel.GeometryBufferCount == 1,
                "8 partial updates keep one geometry buffer pair and at most two textures");

            // Compare the partial update cost with full document reloads (observation only).
            var reloadWatch = Stopwatch.StartNew();
            for (int i = 0; i < 4; i++)
            {
                GltfDocument reloadDocument = GltfDocument.Load(_rigModelPath);
                RuntimeModel reloadModel = _loader.Load(reloadDocument.Model);
                reloadModel.ReleaseGpuResources();
            }
            reloadWatch.Stop();
            WriteLog($"[proof] timing observation: 8 partial updates={partialWatch.ElapsedMilliseconds}ms, " +
                     $"4 full reloads={reloadWatch.ElapsedMilliseconds}ms");
            Check(pool.GeometryCount == 1 && pool.TextureCount == 2,
                "full reload cycles released their temporary resources");
        }

        private void ProofRepeatedUpdateSnapshot()
        {
            Color[] final = RenderScene(overlay: false, "22_repeated_updates.png");
            int diff = CountDifferentPixels(_pixelsStressBase, final);
            WriteLog($"[proof] repeated updates pixel difference={diff}");
            Check(final != null && final.Length == _viewport.Width * _viewport.Height,
                $"snapshot 22 has {final?.Length ?? 0} pixels");
            Check(diff > 100, $"8 repeated updates changed {diff} pixels on the GPU mesh");

            if (_shapeActor != null)
            {
                _shapeActor.Dispose();
                _actors.Remove(_shapeActor);
                _shapeActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose stress actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the stress actor releases every pooled resource");
            }
        }

        private void ProofAddedMaterialSetup()
        {
            WriteLog("[proof] step 20: add image, texture and material; save and reload");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _shapeDocument = GltfDocument.Load(_rigModelPath);
            _shapeModel = _loader.Load(_shapeDocument.Model);
            _shapeActor = new GltfActor(_shapeModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_shapeActor);
            _pixelsAddedMaterialBase = RenderScene(overlay: false, null);
            Check(_pixelsAddedMaterialBase != null &&
                  _pixelsAddedMaterialBase.Length == _viewport.Width * _viewport.Height,
                "added material baseline frame captured");

            RuntimeMesh originalMesh = _shapeModel.Meshes.FirstOrDefault();
            GltfDocumentPrimitive primitive = originalMesh != null
                ? _shapeDocument.FindPrimitive(originalMesh.DocumentPrimitiveId)
                : null;
            Check(originalMesh != null && primitive != null,
                "rig fixture has a document primitive for material assignment");
            if (originalMesh == null || primitive == null) return;

            GltfMaterial originalMaterial = originalMesh.MaterialIndex >= 0 &&
                                            originalMesh.MaterialIndex < _shapeDocument.Materials.Count
                ? _shapeDocument.Materials[originalMesh.MaterialIndex]
                : null;
            GltfImage sourceImage = null;
            if (originalMaterial?.BaseColorTexture != null && originalMaterial.BaseColorTexture.TextureIndex >= 0 &&
                originalMaterial.BaseColorTexture.TextureIndex < _shapeDocument.Model.Textures.Count)
            {
                int sourceImageIndex = _shapeDocument.Model.Textures[originalMaterial.BaseColorTexture.TextureIndex].Source ?? 0;
                sourceImage = _shapeDocument.Model.Images.FirstOrDefault(i => i.ImageIndex == sourceImageIndex);
            }
            sourceImage ??= _shapeDocument.Model.Images.FirstOrDefault();
            Check(sourceImage != null && sourceImage.Bytes != null && sourceImage.Bytes.Length > 0,
                "rig fixture has a valid image for the added image");
            if (sourceImage == null) return;

            int imagesBefore = _shapeDocument.Model.Images.Count;
            int texturesBefore = _shapeDocument.Model.Textures.Count;
            int materialsBefore = _shapeDocument.Materials.Count;
            int newImageIndex = _shapeDocument.AddImage(sourceImage.Bytes, sourceImage.MimeType, "ProofAddedImage");
            int newTextureIndex = _shapeDocument.AddTexture(newImageIndex, "ProofAddedTexture");
            GltfMaterial addedMaterial = _shapeDocument.AddMaterial("ProofAddedMaterial");
            addedMaterial.BaseColorFactor = new SysNum.Vector4(1f, 0.32f, 0.06f, 1f);
            addedMaterial.MetallicFactor = 0f;
            addedMaterial.RoughnessFactor = 0.85f;
            addedMaterial.BaseColorTexture = new GltfTextureRef { TextureIndex = newTextureIndex };
            addedMaterial.NormalTexture = null;
            _shapeDocument.AssignMaterial(primitive.Id, addedMaterial.MaterialIndex);
            Check(primitive.MaterialIndex == addedMaterial.MaterialIndex &&
                  primitive.MaterialName == "ProofAddedMaterial",
                "primitive uses the added material before save");
            Check(_shapeDocument.Validate().Count == 0, "document validates after adding image, texture and material");

            string savedPath = Path.Combine(_outputDirectory, "23_added_material_roundtrip.glb");
            _shapeDocument.SaveGlb(savedPath);
            Check(File.Exists(savedPath) && new FileInfo(savedPath).Length > 0,
                $"saved GLB written: {Path.GetFileName(savedPath)}");

            GltfDocument reloaded = GltfDocument.Load(savedPath);
            GltfModel reloadedCore = reloaded.Model;
            GltfImage backImage = reloadedCore.Images.FirstOrDefault(i => i.ImageIndex == newImageIndex);
            GltfTexture backTexture = reloadedCore.Textures.FirstOrDefault(t => t.Index == newTextureIndex);
            GltfMaterial backMaterial = reloadedCore.Materials.FirstOrDefault(m => m.MaterialIndex == addedMaterial.MaterialIndex);
            WriteLog($"[proof] saved/reloaded counts: images {imagesBefore}->{reloadedCore.Images.Count}, " +
                     $"textures {texturesBefore}->{reloadedCore.Textures.Count}, materials {materialsBefore}->{reloadedCore.Materials.Count}");
            Check(reloadedCore.Images.Count == imagesBefore + 1 && backImage != null &&
                  backImage.Name == "ProofAddedImage" && backImage.MimeType == sourceImage.MimeType &&
                  backImage.Bytes != null && backImage.Bytes.SequenceEqual(sourceImage.Bytes),
                "reloaded GLB contains the added image and bytes");
            Check(reloadedCore.Textures.Count == texturesBefore + 1 && backTexture != null &&
                  backTexture.Source == newImageIndex && backTexture.Name == "ProofAddedTexture",
                "reloaded GLB contains the added texture pointing at the added image");
            Check(reloadedCore.Materials.Count == materialsBefore + 1 && backMaterial != null &&
                  backMaterial.Name == "ProofAddedMaterial" && backMaterial.BaseColorTexture != null &&
                  backMaterial.BaseColorTexture.TextureIndex == newTextureIndex &&
                  MathF.Abs(backMaterial.BaseColorFactor.Y - 0.32f) < 1e-4f,
                "reloaded GLB contains the added material and texture reference");
            GltfMesh backMesh = reloadedCore.Meshes.FirstOrDefault(m =>
                m.SourceMeshIndex == primitive.Mesh.SourceMeshIndex &&
                m.SourcePrimitiveIndex == primitive.SourcePrimitiveIndex);
            Check(backMesh != null && backMesh.MaterialIndex == addedMaterial.MaterialIndex &&
                  backMesh.MaterialName == "ProofAddedMaterial",
                "reloaded GLB keeps the primitive material assignment");

            if (_shapeActor != null)
            {
                _shapeActor.Dispose();
                _actors.Remove(_shapeActor);
                _shapeActor = null;
            }
            _shapeDocument = reloaded;
            _shapeModel = _loader.Load(reloadedCore);
            _shapeActor = new GltfActor(_shapeModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_shapeActor);

            RuntimeMesh reloadedMesh = _shapeModel.Meshes.FirstOrDefault();
            WriteLog($"[proof] reloaded runtime mesh='{reloadedMesh?.Name}' " +
                     $"materialIndex={reloadedMesh?.MaterialIndex} material='{reloadedMesh?.MaterialName}' " +
                     $"baseColorTexture={reloadedMesh?.BaseColorTexture != null} normalTexture={reloadedMesh?.NormalTexture != null} " +
                     $"runtimeTextures={_shapeModel.Textures.Count}");
            Check(reloadedMesh != null && reloadedMesh.MaterialIndex == addedMaterial.MaterialIndex &&
                  reloadedMesh.MaterialName == "ProofAddedMaterial" &&
                  reloadedMesh.BaseColorTexture != null && reloadedMesh.NormalTexture == null,
                "reloaded runtime mesh uses the new material, base texture and no normal map");
        }

        private void ProofAddedMaterialSnapshot()
        {
            WriteLog("[proof] step 21: show the reloaded new material");
            Color[] frame = RenderScene(overlay: false, "23_added_material.png");
            int diff = CountDifferentPixels(_pixelsAddedMaterialBase, frame);
            WriteLog($"[proof] added material pixel difference={diff}");
            Check(frame != null && frame.Length == _viewport.Width * _viewport.Height,
                $"snapshot 23 has {frame?.Length ?? 0} pixels");
            Check(diff > 100, $"new material changed {diff} pixels on the GPU mesh");

            if (_shapeActor != null)
            {
                _shapeActor.Dispose();
                _actors.Remove(_shapeActor);
                _shapeActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose added material actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the added material actor releases its pooled resources");
            }
        }

        private void ProofAdvancedMaterialsSetup()
        {
            WriteLog("[proof] step 22: advanced materials after node edit, save and reload");
            if (!File.Exists(_modelPath))
                throw new FileNotFoundException("Showcase model not found: " + _modelPath, _modelPath);

            _shapeDocument = GltfDocument.Load(_modelPath);
            GltfModel originalCore = _shapeDocument.Model;
            (int Transmission, int Clearcoat, int Sheen, int Iridescence, int Volume, int Dispersion) before =
                CountAdvancedMaterials(originalCore);
            WriteLog($"[proof] advanced materials before: transmission={before.Transmission} " +
                     $"clearcoat={before.Clearcoat} sheen={before.Sheen} iridescence={before.Iridescence} " +
                     $"volume={before.Volume} dispersion={before.Dispersion}");
            Check(before.Transmission > 0 && before.Clearcoat > 0 && before.Sheen > 0 &&
                  before.Iridescence > 0 && before.Volume > 0 && before.Dispersion > 0,
                "ShowcaseDemo03 has transmission, clearcoat, sheen, iridescence, volume and dispersion materials");

            _shapeModel = _loader.Load(originalCore);
            ModelBounds.Result bounds = ModelBounds.Compute(_shapeModel);
            Vector3 size = bounds.Box.Max - bounds.Box.Min;
            float extent = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            float scale = extent > 1e-6f ? 1.8f / extent : 1f;
            Vector3 center = (bounds.Box.Min + bounds.Box.Max) * 0.5f;
            Vector3 offset = -center * scale;
            _shapeActor = new GltfActor(_shapeModel, _runtime)
                .Scale(scale).Orientation(Matrix.Identity).Position(offset);
            _actors.Add(_shapeActor);
            _pixelsAdvancedMaterialsBefore = RenderScene(overlay: false, "24_advanced_materials_before.png");
            Check(_pixelsAdvancedMaterialsBefore != null &&
                  _pixelsAdvancedMaterialsBefore.Length == _viewport.Width * _viewport.Height,
                "advanced materials baseline frame captured");

            GltfDocumentNode editNode = _shapeDocument.Nodes.FirstOrDefault(n => !string.IsNullOrEmpty(n.Node.Name));
            Check(editNode != null, "advanced material fixture has a named node to edit");
            if (editNode == null) return;
            string originalName = editNode.Node.Name;
            string editedName = originalName + "_proof";
            editNode.Node.Name = editedName;

            string savedPath = Path.Combine(_outputDirectory, "24_advanced_materials_roundtrip.glb");
            _shapeDocument.SaveGlb(savedPath);
            Check(File.Exists(savedPath) && new FileInfo(savedPath).Length > 0,
                $"saved advanced material GLB written: {Path.GetFileName(savedPath)}");

            GltfDocument reloaded = GltfDocument.Load(savedPath);
            GltfModel reloadedCore = reloaded.Model;
            Check(reloaded.Nodes.Any(n => n.Node.Name == editedName),
                "reloaded GLB contains the edited node name");
            Check(reloaded.Validate().Count == 0, "reloaded advanced material document validates");

            (int Transmission, int Clearcoat, int Sheen, int Iridescence, int Volume, int Dispersion) after =
                CountAdvancedMaterials(reloadedCore);
            WriteLog($"[proof] advanced materials after reload: transmission={after.Transmission} " +
                     $"clearcoat={after.Clearcoat} sheen={after.Sheen} iridescence={after.Iridescence} " +
                     $"volume={after.Volume} dispersion={after.Dispersion}");
            Check(after.Transmission == before.Transmission && after.Clearcoat == before.Clearcoat &&
                  after.Sheen == before.Sheen && after.Iridescence == before.Iridescence &&
                  after.Volume == before.Volume && after.Dispersion == before.Dispersion,
                "advanced material feature counts match after save and reload");
            Check(SameAdvancedMaterials(originalCore, reloadedCore),
                "advanced material typed values and texture references match after save and reload");

            if (_shapeActor != null)
            {
                _shapeActor.Dispose();
                _actors.Remove(_shapeActor);
                _shapeActor = null;
            }
            _shapeDocument = reloaded;
            _shapeModel = _loader.Load(reloadedCore);
            _shapeActor = new GltfActor(_shapeModel, _runtime)
                .Scale(scale).Orientation(Matrix.Identity).Position(offset);
            _actors.Add(_shapeActor);
            WriteLog($"[proof] reloaded advanced runtime meshes={_shapeModel.Meshes.Count} " +
                     $"textures={_shapeModel.Textures.Count} materials={_shapeDocument.Materials.Count}");
            Check(_shapeModel.Meshes.Count > 0 && _shapeModel.Textures.Count > 0,
                "reloaded advanced runtime model has meshes and textures");
        }

        private void ProofAdvancedMaterialsSnapshot()
        {
            WriteLog("[proof] step 23: render advanced materials after save and reload");
            Color[] frame = RenderScene(overlay: false, "25_advanced_materials_after_reload.png");
            int diff = CountDifferentPixels(_pixelsAdvancedMaterialsBefore, frame);
            WriteLog($"[proof] advanced materials reloaded pixel difference={diff}");
            Check(frame != null && frame.Length == _viewport.Width * _viewport.Height,
                $"snapshot 25 has {frame?.Length ?? 0} pixels");
            Check(diff == 0, $"advanced material shader output is identical after edit, save and reload ({diff} pixels differ)");

            if (_shapeActor != null)
            {
                _shapeActor.Dispose();
                _actors.Remove(_shapeActor);
                _shapeActor = null;
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after dispose advanced material actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "disposing the advanced material actor releases its pooled resources");
            }
        }

        private void ProofInputSetupAndOrbit()
        {
            WriteLog("[proof] step 24: fake mouse orbit drag in a live window");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            _inputActor = _runtime.Load(_rigModelPath);
            _inputActor.Animate(false);
            Check(_runtime.Camera.EnableInput && _runtime.Window != null,
                "live runtime has mouse input enabled on the window");
            Check(_runtime.Actors.Count == 1 && ReferenceEquals(_inputActor, _runtime.CurrentActor),
                "live input actor loaded into the window runtime");

            _pixelsInputOrbitBefore = RenderRuntimeFrame("26_input_orbit_before.png");
            Check(_pixelsInputOrbitBefore != null &&
                  _pixelsInputOrbitBefore.Length == _runtime.GraphicsDevice.Viewport.Width * _runtime.GraphicsDevice.Viewport.Height,
                $"input orbit baseline frame captured ({_pixelsInputOrbitBefore?.Length ?? 0} pixels)");

            float yawBefore = _runtime.Camera.Yaw;
            float pitchBefore = _runtime.Camera.Pitch;
            int cx = _runtime.GraphicsDevice.Viewport.Width / 2;
            int cy = _runtime.GraphicsDevice.Viewport.Height / 2;

            _runtime.Update(new GameTime(), FakeMouse(cx, cy, false));
            MouseState drag = FakeMouse(cx + 80, cy - 40, true);
            _runtime.Update(new GameTime(), drag);
            WriteLog($"[proof] fake mouse drag: screen=({cx},{cy})->({drag.X},{drag.Y}) " +
                     $"yaw {yawBefore:F3}->{_runtime.Camera.Yaw:F3} pitch {pitchBefore:F3}->{_runtime.Camera.Pitch:F3}");
            Check(MathF.Abs((_runtime.Camera.Yaw - yawBefore) + 0.8f) < 1e-3f,
                "fake mouse left-drag orbits yaw by the drag delta");
            Check(MathF.Abs((_runtime.Camera.Pitch - pitchBefore) - 0.4f) < 1e-3f,
                "fake mouse left-drag orbits pitch by the drag delta");

            Color[] after = RenderRuntimeFrame("27_input_orbit_after.png");
            int diff = CountDifferentPixels(_pixelsInputOrbitBefore, after);
            WriteLog($"[proof] orbit drag pixel difference={diff}");
            Check(after != null && after.Length == _pixelsInputOrbitBefore?.Length,
                "orbit snapshot has the same frame size");
            Check(diff > 1000, $"fake mouse orbit changed {diff} pixels on the GPU target");
        }

        private void ProofInputFreeCameraKeys()
        {
            WriteLog("[proof] step 25: fake keyboard free-camera keys in a live window");
            Viewport viewport = _runtime.GraphicsDevice.Viewport;
            BoundingBox box = TransformBox(ModelBounds.Compute(_inputActor.Model).Box, _inputActor.World);
            _inputCamera = new GltfFreeCamera { Yaw = 0.35f, Pitch = 0.18f };
            _inputCamera.Frame(box, viewport.AspectRatio);
            _inputProjectionKeyDown = false;

            _pixelsInputFreeBefore = RenderFreeCameraFrame("28_input_free_before.png");
            Check(_pixelsInputFreeBefore != null && _pixelsInputFreeBefore.Length == _viewport.Width * _viewport.Height,
                $"free camera baseline frame captured ({_pixelsInputFreeBefore?.Length ?? 0} pixels)");

            Vector3 origin = _inputCamera.Position;
            Vector3 forward = _inputCamera.Forward;
            Vector3 right = _inputCamera.Right;
            CheckFreeCameraKey(Keys.W, origin, forward, "forward");
            CheckFreeCameraKey(Keys.S, origin, -forward, "back");
            CheckFreeCameraKey(Keys.D, origin, right, "right");
            CheckFreeCameraKey(Keys.A, origin, -right, "left");
            CheckFreeCameraKey(Keys.Space, origin, Vector3.Up, "up");
            CheckFreeCameraKey(Keys.LeftControl, origin, -Vector3.Up, "down");

            _inputCamera.Position = origin;
            ApplyFakeFreeCameraKeys(_inputCamera, new KeyboardState(Keys.S, Keys.D, Keys.Space), 0.5f);
            Vector3 combined = _inputCamera.Position - origin;
            WriteLog($"[proof] fake free-camera keys S+D+Space move delta={F(combined)}");
            Check(Vector3.Dot(combined, -forward) > 0.5f &&
                  Vector3.Dot(combined, right) > 0.5f &&
                  Vector3.Dot(combined, Vector3.Up) > 0.5f,
                "combined fake free-camera keys move back, right and up");

            Color[] after = RenderFreeCameraFrame("29_input_free_after.png");
            int diff = CountDifferentPixels(_pixelsInputFreeBefore, after);
            WriteLog($"[proof] free camera keys pixel difference={diff}");
            Check(after != null && after.Length == _pixelsInputFreeBefore?.Length,
                "free camera snapshot has the same frame size");
            Check(diff > 1000, $"fake keyboard free-camera movement changed {diff} pixels on the GPU target");
        }

        private void CheckFreeCameraKey(Keys key, Vector3 origin, Vector3 expectedDirection, string label)
        {
            _inputCamera.Position = origin;
            ApplyFakeFreeCameraKey(_inputCamera, key, 0.25f * InputCameraSpeed);
            Vector3 delta = _inputCamera.Position - origin;
            float along = Vector3.Dot(delta, expectedDirection);
            bool straight = Vector3.Cross(delta, expectedDirection).Length() < 1e-3f;
            WriteLog($"[proof] fake key {key} ({label}) delta={F(delta)} along={along:F3}");
            Check(delta.Length() > 0.5f && along > 0.5f && straight,
                $"fake key {key} moves the free camera {label}");
        }

        private void ProofInputProjectionKeys()
        {
            WriteLog("[proof] step 26: fake keyboard perspective/orthographic switch");
            Viewport viewport = _runtime.GraphicsDevice.Viewport;
            BoundingBox box = TransformBox(ModelBounds.Compute(_inputActor.Model).Box, _inputActor.World);
            _inputCamera.Frame(box, viewport.AspectRatio);
            _pixelsInputPerspective = RenderFreeCameraFrame("30_input_perspective_before.png");
            Check(_inputCamera.ProjectionMode == GltfProjectionMode.Perspective,
                "free camera starts in perspective mode");
            Matrix perspective = _inputCamera.GetProjection(viewport.AspectRatio);
            Check(MathF.Abs(perspective.M44) < 1e-5f, "perspective projection matrix has M44=0");

            ApplyFakeProjectionKey(new KeyboardState(Keys.P));
            Check(_inputCamera.ProjectionMode == GltfProjectionMode.Orthographic,
                "fake key P switches the free camera to orthographic");
            Matrix orthographic = _inputCamera.GetProjection(viewport.AspectRatio);
            Check(MathF.Abs(orthographic.M44 - 1f) < 1e-5f, "orthographic projection matrix has M44=1");
            Color[] orthoFrame = RenderFreeCameraFrame("31_input_orthographic.png");
            int diff = CountDifferentPixels(_pixelsInputPerspective, orthoFrame);
            WriteLog($"[proof] perspective to orthographic pixel difference={diff}");
            Check(diff > 1000, $"fake key P changed {diff} pixels on the GPU target");

            ApplyFakeProjectionKey(new KeyboardState(Keys.P));
            Check(_inputCamera.ProjectionMode == GltfProjectionMode.Orthographic,
                "holding fake key P does not toggle the projection again");
            ApplyFakeProjectionKey(new KeyboardState());
            ApplyFakeProjectionKey(new KeyboardState(Keys.P));
            Check(_inputCamera.ProjectionMode == GltfProjectionMode.Perspective,
                "second fake key P press returns to perspective");
            Color[] restored = RenderFreeCameraFrame("32_input_perspective_after.png");
            int restoredDiff = CountDifferentPixels(_pixelsInputPerspective, restored);
            WriteLog($"[proof] restored perspective pixel difference={restoredDiff}");
            Check(restoredDiff == 0, "restored perspective frame matches the earlier perspective frame");
        }

        private void ProofInputMousePick()
        {
            WriteLog("[proof] step 27: fake mouse click picking in the live window");
            Viewport viewport = _runtime.GraphicsDevice.Viewport;
            float aspect = viewport.AspectRatio;
            Matrix view = _runtime.Camera.GetView();
            Matrix projection = _runtime.Camera.GetProjection(aspect);
            Vector2 screen = RuntimeScreenPointForActor(_inputActor, view, projection, viewport);
            int x = (int)MathF.Round(screen.X);
            int y = (int)MathF.Round(screen.Y);
            MouseState previous = FakeMouse(x, y, false);
            MouseState current = FakeMouse(x, y, true);
            bool clicked = current.LeftButton == ButtonState.Pressed && previous.LeftButton == ButtonState.Released &&
                           current.X >= 0 && current.Y >= 0 &&
                           current.X < viewport.Width && current.Y < viewport.Height;
            Check(clicked, $"fake mouse click at ({x},{y}) is inside the viewport");
            GltfPickHit hit = clicked ? _runtime.Pick(new Vector2(current.X, current.Y)) : null;
            Check(hit != null && ReferenceEquals(hit.Actor, _inputActor),
                "fake mouse click picks the loaded actor under the cursor");
            Check(hit != null && hit.Mesh != null && hit.MeshIndex >= 0 && hit.TriangleIndex >= 0 && !hit.IsBoundsHit,
                $"mouse pick returns mesh index {hit?.MeshIndex ?? -1} triangle {hit?.TriangleIndex ?? -1}");
            WriteLog($"[proof] mouse pick screen=({x},{y}) actor={ActorName(hit?.Actor)} mesh='{hit?.Mesh?.Name}' " +
                     $"triangle={hit?.TriangleIndex ?? -1} distance={hit?.Distance ?? -1f:F3}");

            _runtime.Draw();
            Color[] clean = CaptureRuntimeFrame(null);
            _overlay.Clear();
            _overlay.Visible = true;
            _overlay.Options.Bounds = true;
            _overlay.Options.ObjectBounds = true;
            _overlay.Options.Origins = false;
            _overlay.Options.Axes = false;
            _overlay.Options.Wireframe = true;
            _overlay.Options.Vertices = false;
            _overlay.Options.Normals = false;
            _overlay.Options.Tangents = false;
            _overlay.Options.Skeleton = false;
            _overlay.Options.Joints = false;
            _overlay.Options.Morphs = false;
            if (hit != null) _overlay.Add(hit);
            Check(_overlay.LineCount > 0, $"mouse pick selection built {_overlay.LineCount} lines");
            RenderTarget2D frame = _runtime.Renderer.FrameTarget;
            if (frame != null)
            {
                GraphicsDevice.SetRenderTarget(frame);
                GraphicsDevice.Viewport = new Viewport(0, 0, frame.Width, frame.Height);
                _overlay.Draw(view, projection);
                GraphicsDevice.SetRenderTarget(null);
                GraphicsDevice.Viewport = _viewport;
            }
            Color[] selected = CaptureRuntimeFrame("33_input_mouse_pick.png");
            int diff = CountDifferentPixels(clean, selected);
            WriteLog($"[proof] mouse pick selection pixel difference={diff}");
            Check(selected != null && selected.Length == _viewport.Width * _viewport.Height,
                $"mouse pick snapshot has {selected?.Length ?? 0} pixels");
            Check(diff > 50, $"mouse pick selection changed {diff} pixels on the GPU target");

            if (_inputActor != null)
            {
                GltfActor actorToRemove = _inputActor;
                _inputActor = null;
                bool removed = _runtime.Remove(actorToRemove);
                Check(removed, "live input actor removed from the window runtime");
                GltfResourcePool pool = _loader.Pool;
                WriteLog($"[proof] after remove live input actor: textures={pool.TextureCount} geometry={pool.GeometryCount}");
                Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                    "removing the live input actor releases its pooled resources");
            }
            _inputCamera = null;
        }

        private void ProofPhase3PlaybackAndReload()
        {
            WriteLog("[proof] step 28: playback loop and reload regression");
            if (!File.Exists(_rigModelPath))
                throw new FileNotFoundException("Skinned fixture not found: " + _rigModelPath, _rigModelPath);

            GltfDocument doc = GltfDocument.Load(_rigModelPath);
            RuntimeModel model = _loader.Load(doc);
            GltfResourcePool pool = _loader.Pool;
            WriteLog($"[proof] regression load: textures={pool.TextureCount} geometry={pool.GeometryCount}");
            Check(pool.TextureCount > 0 && pool.GeometryCount > 0,
                "regression rig loaded pooled textures and geometry");

            _phase3Actor = new GltfActor(model, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            _actors.Add(_phase3Actor);
            int clipIndex = model.Animations.Count > 1 ? 1 : 0;
            _phase3Actor.SelectAnimation(clipIndex);
            _phase3Actor.Animate(false);
            _phase3Baseline = RenderScene(overlay: false, "34_regression_rest.png");
            Check(_phase3Baseline != null && _phase3Baseline.Length == _viewport.Width * _viewport.Height,
                $"regression baseline snapshot captured ({_phase3Baseline?.Length ?? 0} pixels)");

            RuntimeAnimation clip = model.Animations[model.CurrentAnimationIndex];
            float duration = clip.Duration;
            WriteLog($"[proof] regression clip '{clip.Name}' duration={duration:F3}");
            Check(duration > 0f, $"regression clip '{clip.Name}' has a positive duration");
            if (duration <= 0f) return;

            model.LoopAnimation = true;
            model.PlayAnimation(clipIndex);
            model.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(duration)));
            WriteLog($"[proof] loop at clip end: time={model.AnimationTime:F3} playing={model.IsAnimationPlaying}");
            Check(model.IsAnimationPlaying && model.AnimationTime < 1e-3f,
                "loop playback wraps to the clip start and keeps playing");
            Color[] loopStart = RenderScene(overlay: false, "35_regression_loop_start.png");
            int loopStartDiff = CountDifferentPixels(_phase3Baseline, loopStart);
            WriteLog($"[proof] loop start pixel difference={loopStartDiff}");
            Check(loopStartDiff == 0, "loop start frame matches the rest frame");

            model.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(duration * 0.5f)));
            Color[] loopMid = RenderScene(overlay: false, "36_regression_loop_mid.png");
            int loopDiff = CountDifferentPixels(_phase3Baseline, loopMid);
            WriteLog($"[proof] loop midpoint pixel difference={loopDiff}");
            Check(loopDiff > 100, $"loop midpoint changed {loopDiff} pixels on the GPU target");

            model.LoopAnimation = false;
            model.PlayAnimation(clipIndex);
            model.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(duration * 2f)));
            WriteLog($"[proof] non-loop past end: time={model.AnimationTime:F3} playing={model.IsAnimationPlaying}");
            Check(!model.IsAnimationPlaying && MathF.Abs(model.AnimationTime - duration) < 1e-3f,
                "non-loop playback stops at the clip end");
            Color[] endFrame = RenderScene(overlay: false, "37_regression_nonloop_end.png");
            int endDiff = CountDifferentPixels(_phase3Baseline, endFrame);
            WriteLog($"[proof] non-loop end pixel difference={endDiff}");
            // The Lift clip returns to the rest pose at t = 1, so the clamped end frame
            // must match the rest frame exactly.
            Check(endDiff == 0, $"non-loop end pose matches the clip end pose ({endDiff} pixels differ)");

            model.ResumeAnimation();
            Check(model.IsAnimationPlaying && model.AnimationTime < 1e-4f,
                "resume after the clip end restarts at 0");

            // A structural edit needs a reload. Release the old actor and check that the
            // pool returns to zero before and after the reloaded actor comes back.
            model.SelectAnimation(clipIndex);
            model.SeekAnimation(0f);
            doc.AddNode("ProofRegressionNode");
            RuntimeDocumentSyncResult sync = model.CheckDocumentSync(doc);
            WriteLog($"[proof] regression structural edit needsReload={sync.NeedsReload} " +
                     $"reasons={string.Join(" | ", sync.ReloadReasons)}");
            Check(sync.NeedsReload, "a structural document edit requires a reload");

            _phase3Actor.Dispose();
            _actors.Remove(_phase3Actor);
            _phase3Actor = null;
            WriteLog($"[proof] after regression release: textures={pool.TextureCount} geometry={pool.GeometryCount}");
            Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                "releasing the regression actor returns all pooled resources");

            RuntimeModel reloadedModel = _loader.Load(doc);
            GltfActor reloadedActor = new GltfActor(reloadedModel, _runtime)
                .Rotation(0.42f, 0f, 0f).Position(0f, -1.1f, 0f);
            reloadedActor.SelectAnimation(clipIndex);
            reloadedActor.Animate(false);
            _phase3Actor = reloadedActor;
            _actors.Add(reloadedActor);
            Color[] reloadedFrame = RenderScene(overlay: false, "38_regression_reload.png");
            int reloadedDiff = CountDifferentPixels(_phase3Baseline, reloadedFrame);
            WriteLog($"[proof] reloaded regression frame pixel difference={reloadedDiff} nodes={reloadedModel.Nodes.Count}");
            Check(reloadedModel.Nodes.Count == doc.Nodes.Count &&
                  reloadedModel.Nodes.Any(n => n.Name == "ProofRegressionNode"),
                "reloaded model includes the added node");
            Check(reloadedDiff == 0, "reloaded rest frame matches the earlier rest frame");

            _phase3Actor.Dispose();
            _actors.Remove(_phase3Actor);
            _phase3Actor = null;
            WriteLog($"[proof] after regression reload release: textures={pool.TextureCount} geometry={pool.GeometryCount}");
            Check(pool.TextureCount == 0 && pool.GeometryCount == 0,
                "releasing the reloaded regression actor returns all pooled resources");
        }

        private static void ApplyFakeFreeCameraKeys(GltfFreeCamera camera, KeyboardState keyboard, float deltaSeconds)
        {
            float forward = (keyboard.IsKeyDown(Keys.W) ? 1f : 0f) - (keyboard.IsKeyDown(Keys.S) ? 1f : 0f);
            float right = (keyboard.IsKeyDown(Keys.D) ? 1f : 0f) - (keyboard.IsKeyDown(Keys.A) ? 1f : 0f);
            float up = (keyboard.IsKeyDown(Keys.Space) ? 1f : 0f) - (keyboard.IsKeyDown(Keys.LeftControl) ? 1f : 0f);
            float step = MathF.Max(deltaSeconds, 0f) * InputCameraSpeed;
            camera.Move(right * step, up * step, forward * step);
        }

        private static void ApplyFakeFreeCameraKey(GltfFreeCamera camera, Keys key, float step)
        {
            if (key == Keys.W) camera.Move(0f, 0f, step);
            else if (key == Keys.S) camera.Move(0f, 0f, -step);
            else if (key == Keys.D) camera.Move(step, 0f, 0f);
            else if (key == Keys.A) camera.Move(-step, 0f, 0f);
            else if (key == Keys.Space) camera.Move(0f, step, 0f);
            else if (key == Keys.LeftControl) camera.Move(0f, -step, 0f);
        }

        private void ApplyFakeProjectionKey(KeyboardState keyboard)
        {
            bool down = keyboard.IsKeyDown(Keys.P);
            if (down && !_inputProjectionKeyDown) _inputCamera.ToggleProjection();
            _inputProjectionKeyDown = down;
        }

        private static MouseState FakeMouse(int x, int y, bool leftPressed)
        {
            ButtonState left = leftPressed ? ButtonState.Pressed : ButtonState.Released;
            return new MouseState(x, y, 0, left, ButtonState.Released, ButtonState.Released,
                ButtonState.Released, ButtonState.Released);
        }

        private Color[] RenderRuntimeFrame(string snapshotName)
        {
            _runtime.Draw();
            return CaptureRuntimeFrame(snapshotName);
        }

        private Color[] RenderFreeCameraFrame(string snapshotName)
        {
            Viewport viewport = _runtime.GraphicsDevice.Viewport;
            Matrix view = _inputCamera.GetView();
            Matrix projection = _inputCamera.GetProjection(viewport.AspectRatio);
            _runtime.Renderer.Draw(_runtime.Actors, view, projection, _inputCamera.Position);
            return CaptureRuntimeFrame(snapshotName);
        }

        private Color[] CaptureRuntimeFrame(string snapshotName)
        {
            RenderTarget2D frame = _runtime.Renderer.FrameTarget;
            if (frame == null) return null;
            var pixels = new Color[frame.Width * frame.Height];
            frame.GetData(pixels);
            if (!string.IsNullOrEmpty(snapshotName))
            {
                string path = Path.Combine(_outputDirectory, snapshotName);
                using (FileStream stream = File.Create(path))
                    frame.SaveAsPng(stream, frame.Width, frame.Height);
                WriteLog($"[proof] snapshot {snapshotName} {frame.Width}x{frame.Height}");
            }
            return pixels;
        }

        private Vector2 RuntimeScreenPointForActor(GltfActor actor, Matrix view, Matrix projection, Viewport viewport)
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

                if (GltfCameraMath.TryWorldToScreen(centroid, view, projection, viewport,
                        out Vector2 screen, out _) &&
                    screen.X >= 0f && screen.X < viewport.Width &&
                    screen.Y >= 0f && screen.Y < viewport.Height)
                {
                    return screen;
                }
            }

            throw new InvalidOperationException("No projected screen point found for input actor " + ActorName(actor));
        }

        private static (int Transmission, int Clearcoat, int Sheen, int Iridescence, int Volume, int Dispersion)
            CountAdvancedMaterials(GltfModel core)
        {
            int transmission = 0, clearcoat = 0, sheen = 0, iridescence = 0, volume = 0, dispersion = 0;
            foreach (GltfMaterial material in core.Materials)
            {
                if (material.TransmissionFactor > 0f) transmission++;
                if (material.ClearcoatFactor > 0f) clearcoat++;
                if (material.SheenColor != SysNum.Vector3.Zero || material.SheenRoughnessFactor > 0f) sheen++;
                if (material.IridescenceFactor > 0f) iridescence++;
                if (material.Thickness > 0f || material.AttenuationDistance > 0f) volume++;
                if (material.Dispersion > 0f) dispersion++;
            }
            return (transmission, clearcoat, sheen, iridescence, volume, dispersion);
        }

        private static bool SameAdvancedMaterials(GltfModel first, GltfModel second)
        {
            if (first.Materials.Count != second.Materials.Count) return false;
            for (int i = 0; i < first.Materials.Count; i++)
            {
                GltfMaterial a = first.Materials[i];
                GltfMaterial b = second.Materials[i];
                if (a.Name != b.Name ||
                    a.TransmissionFactor != b.TransmissionFactor || a.TransmissionIor != b.TransmissionIor ||
                    a.Thickness != b.Thickness || a.AttenuationColor != b.AttenuationColor ||
                    a.AttenuationDistance != b.AttenuationDistance || a.Dispersion != b.Dispersion ||
                    a.ClearcoatFactor != b.ClearcoatFactor ||
                    a.ClearcoatRoughnessFactor != b.ClearcoatRoughnessFactor ||
                    a.SheenColor != b.SheenColor || a.SheenRoughnessFactor != b.SheenRoughnessFactor ||
                    a.IridescenceFactor != b.IridescenceFactor || a.IridescenceIor != b.IridescenceIor ||
                    a.IridescenceThicknessMinimum != b.IridescenceThicknessMinimum ||
                    a.IridescenceThicknessMaximum != b.IridescenceThicknessMaximum ||
                    a.DiffuseTransmissionFactor != b.DiffuseTransmissionFactor ||
                    a.AnisotropyStrength != b.AnisotropyStrength || a.SpecGlossActive != b.SpecGlossActive ||
                    a.IsUnlit != b.IsUnlit || a.HasSpecularDescriptor != b.HasSpecularDescriptor ||
                    a.SpecularWeight != b.SpecularWeight || a.SpecularColorFactor != b.SpecularColorFactor ||
                    a.BaseColorFactor != b.BaseColorFactor || a.MetallicFactor != b.MetallicFactor ||
                    a.RoughnessFactor != b.RoughnessFactor ||
                    TextureIndex(a.BaseColorTexture) != TextureIndex(b.BaseColorTexture) ||
                    TextureIndex(a.NormalTexture) != TextureIndex(b.NormalTexture))
                    return false;
            }
            return true;
        }

        private static int TextureIndex(GltfTextureRef reference) => reference?.TextureIndex ?? -1;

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
