using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace MonoGame.Motils.Gltf.Runtime
{
    // One debug line in world space.
    public struct GltfDebugLine
    {
        public Vector3 A;
        public Vector3 B;
        public Color Color;

        public GltfDebugLine(Vector3 a, Vector3 b, Color color)
        {
            A = a;
            B = b;
            Color = color;
        }
    }

    // Which debug layers GltfInspection builds and their sizes and colors. Every layer
    // is off by default; turn on only what the overlay should show.
    public sealed class GltfInspectionOptions
    {
        public bool Bounds { get; set; }
        public bool ObjectBounds { get; set; }
        public bool Origins { get; set; }
        public bool Axes { get; set; }
        public bool Wireframe { get; set; }
        public bool Vertices { get; set; }
        public bool Normals { get; set; }
        public bool Tangents { get; set; }
        public bool Skeleton { get; set; }
        public bool Joints { get; set; }
        public bool Morphs { get; set; }

        public float AxesLength { get; set; } = 0.25f;
        public float VertexSize { get; set; } = 0.02f;
        public float JointSize { get; set; } = 0.02f;
        public float NormalLength { get; set; } = 0.1f;
        public float TangentLength { get; set; } = 0.1f;
        public float SelectionPointSize { get; set; } = 0.08f;

        public Color BoundsColor { get; set; } = new Color(255, 200, 0);
        public Color ObjectBoundsColor { get; set; } = new Color(255, 140, 0);
        public Color OriginColor { get; set; } = new Color(255, 255, 255);
        public Color WireframeColor { get; set; } = new Color(0, 220, 255);
        public Color VertexColor { get; set; } = new Color(255, 120, 0);
        public Color NormalColor { get; set; } = new Color(80, 160, 255);
        public Color TangentColor { get; set; } = new Color(80, 255, 120);
        public Color BoneColor { get; set; } = new Color(255, 80, 255);
        public Color JointColor { get; set; } = new Color(255, 220, 80);
        public Color MorphColor { get; set; } = new Color(255, 60, 60);
        public Color SelectionColor { get; set; } = new Color(255, 255, 0);
        public Color AxisXColor { get; set; } = new Color(255, 60, 60);
        public Color AxisYColor { get; set; } = new Color(60, 255, 60);
        public Color AxisZColor { get; set; } = new Color(60, 120, 255);
    }

    // Builds plain world-space line lists for debug display. Nothing here needs a GPU:
    // the overlay draws the lines, and tests check the lists directly. Mesh transforms
    // match the renderer (skinned root, node world, instanced copies).
    public static class GltfInspection
    {
        // ---- single primitives ---------------------------------------------------------

        // 12 edges of a box.
        public static void AddBounds(List<GltfDebugLine> lines, BoundingBox box, Color color)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            Vector3 min = box.Min;
            Vector3 max = box.Max;

            Vector3 p000 = new Vector3(min.X, min.Y, min.Z);
            Vector3 p100 = new Vector3(max.X, min.Y, min.Z);
            Vector3 p010 = new Vector3(min.X, max.Y, min.Z);
            Vector3 p110 = new Vector3(max.X, max.Y, min.Z);
            Vector3 p001 = new Vector3(min.X, min.Y, max.Z);
            Vector3 p101 = new Vector3(max.X, min.Y, max.Z);
            Vector3 p011 = new Vector3(min.X, max.Y, max.Z);
            Vector3 p111 = new Vector3(max.X, max.Y, max.Z);

            lines.Add(new GltfDebugLine(p000, p100, color));
            lines.Add(new GltfDebugLine(p010, p110, color));
            lines.Add(new GltfDebugLine(p001, p101, color));
            lines.Add(new GltfDebugLine(p011, p111, color));

            lines.Add(new GltfDebugLine(p000, p010, color));
            lines.Add(new GltfDebugLine(p100, p110, color));
            lines.Add(new GltfDebugLine(p001, p011, color));
            lines.Add(new GltfDebugLine(p101, p111, color));

            lines.Add(new GltfDebugLine(p000, p001, color));
            lines.Add(new GltfDebugLine(p100, p101, color));
            lines.Add(new GltfDebugLine(p010, p011, color));
            lines.Add(new GltfDebugLine(p110, p111, color));
        }

        // Three axis lines at origin, transformed by world.
        public static void AddAxes(List<GltfDebugLine> lines, Vector3 origin, Matrix world, float length,
            Color xColor, Color yColor, Color zColor)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));

            Vector3 start = Vector3.Transform(origin, world);
            Vector3 x = Vector3.TransformNormal(new Vector3(length, 0f, 0f), world);
            Vector3 y = Vector3.TransformNormal(new Vector3(0f, length, 0f), world);
            Vector3 z = Vector3.TransformNormal(new Vector3(0f, 0f, length), world);

            lines.Add(new GltfDebugLine(start, start + x, xColor));
            lines.Add(new GltfDebugLine(start, start + y, yColor));
            lines.Add(new GltfDebugLine(start, start + z, zColor));
        }

        // Small three-line cross at a point.
        public static void AddCross(List<GltfDebugLine> lines, Vector3 center, float size, Color color)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));

            lines.Add(new GltfDebugLine(center - new Vector3(size, 0f, 0f), center + new Vector3(size, 0f, 0f), color));
            lines.Add(new GltfDebugLine(center - new Vector3(0f, size, 0f), center + new Vector3(0f, size, 0f), color));
            lines.Add(new GltfDebugLine(center - new Vector3(0f, 0f, size), center + new Vector3(0f, 0f, size), color));
        }

        // ---- mesh layers -----------------------------------------------------------------

        // World matrix of one copy of a mesh, the same way the renderer draws it.
        public static Matrix MeshCopyWorld(RuntimeMesh mesh, Matrix rootWorld, int copy)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));

            if (mesh.IsSkinned) return mesh.InstanceOffset(copy) * rootWorld;

            Matrix nodeWorld = (mesh.NodeWorld ?? mesh.MeshNode?.WorldTransform ?? Matrix.Identity) * rootWorld;
            return mesh.InstanceWorld(nodeWorld, copy);
        }

        internal static Vector3 VertexWorld(RuntimeMesh mesh, VertexPositionColorNormalTextureTangentWeights vertex,
            Matrix copyWorld, bool skinned)
        {
            Vector3 local = skinned ? ModelBounds.SkinVertex(mesh, vertex) : vertex.Position;
            return Vector3.Transform(local, copyWorld);
        }

        // Unique triangle edges of a mesh. oneCopy is -1 for every copy, or a copy index.
        public static void AddWireframe(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world, Color color,
            int oneCopy = -1)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (mesh?.Vertices == null || mesh.Indices == null || mesh.Vertices.Length == 0 || mesh.Indices.Length == 0)
                return;

            bool skinned = mesh.IsSkinned;
            int copies = Math.Max(1, mesh.InstanceCount);
            int[] indices = mesh.Indices;

            for (int copy = 0; copy < copies; copy++)
            {
                if (oneCopy >= 0 && copy != oneCopy) continue;
                Matrix copyWorld = MeshCopyWorld(mesh, world, copy);
                var seen = new HashSet<long>();

                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    int a = indices[t];
                    int b = indices[t + 1];
                    int c = indices[t + 2];
                    if (!ValidIndex(a, mesh.Vertices.Length) || !ValidIndex(b, mesh.Vertices.Length) ||
                        !ValidIndex(c, mesh.Vertices.Length))
                    {
                        continue;
                    }

                    AddEdge(lines, seen, mesh, copyWorld, skinned, a, b, color);
                    AddEdge(lines, seen, mesh, copyWorld, skinned, b, c, color);
                    AddEdge(lines, seen, mesh, copyWorld, skinned, c, a, color);
                }
            }
        }

        private static bool ValidIndex(int index, int length) => index >= 0 && index < length;

        private static void AddEdge(List<GltfDebugLine> lines, HashSet<long> seen, RuntimeMesh mesh, Matrix copyWorld,
            bool skinned, int a, int b, Color color)
        {
            if (a == b) return;
            int low = Math.Min(a, b);
            int high = Math.Max(a, b);
            long key = ((long)low << 32) | (uint)high;
            if (!seen.Add(key)) return;

            Vector3 pa = VertexWorld(mesh, mesh.Vertices[a], copyWorld, skinned);
            Vector3 pb = VertexWorld(mesh, mesh.Vertices[b], copyWorld, skinned);
            lines.Add(new GltfDebugLine(pa, pb, color));
        }

        // Small cross at every vertex position.
        public static void AddVertices(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world, float size, Color color)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (mesh?.Vertices == null || mesh.Vertices.Length == 0) return;

            bool skinned = mesh.IsSkinned;
            int copies = Math.Max(1, mesh.InstanceCount);

            for (int copy = 0; copy < copies; copy++)
            {
                Matrix copyWorld = MeshCopyWorld(mesh, world, copy);
                for (int i = 0; i < mesh.Vertices.Length; i++)
                {
                    Vector3 position = VertexWorld(mesh, mesh.Vertices[i], copyWorld, skinned);
                    AddCross(lines, position, size, color);
                }
            }
        }

        // Line from every vertex along its normal. Normals are transformed by the copy
        // world matrix and normalised; zero normals are skipped.
        public static void AddNormals(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world, float length, Color color)
        {
            AddVectors(lines, mesh, world, length, color, tangent: false);
        }

        // Line from every vertex along its tangent.
        public static void AddTangents(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world, float length, Color color)
        {
            AddVectors(lines, mesh, world, length, color, tangent: true);
        }

        private static void AddVectors(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world, float length,
            Color color, bool tangent)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (mesh?.Vertices == null || mesh.Vertices.Length == 0) return;

            bool skinned = mesh.IsSkinned;
            int copies = Math.Max(1, mesh.InstanceCount);

            for (int copy = 0; copy < copies; copy++)
            {
                Matrix copyWorld = MeshCopyWorld(mesh, world, copy);
                for (int i = 0; i < mesh.Vertices.Length; i++)
                {
                    VertexPositionColorNormalTextureTangentWeights vertex = mesh.Vertices[i];
                    Vector3 direction = tangent ? vertex.Tangent : vertex.Normal;
                    if (direction.LengthSquared() < 1e-12f) continue;

                    direction = Vector3.TransformNormal(direction, copyWorld);
                    if (direction.LengthSquared() < 1e-12f) continue;
                    direction.Normalize();

                    Vector3 start = VertexWorld(mesh, vertex, copyWorld, skinned);
                    lines.Add(new GltfDebugLine(start, start + direction * length, color));
                }
            }
        }

        // Line from the base (rest) position to the current morphed position for every
        // vertex that moved. Needs MorphBaseVertices, which the loader keeps.
        public static void AddMorphs(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world, Color color)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (mesh?.Vertices == null || mesh.MorphBaseVertices == null) return;

            int count = Math.Min(mesh.Vertices.Length, mesh.MorphBaseVertices.Length);
            if (count == 0) return;

            bool skinned = mesh.IsSkinned;
            int copies = Math.Max(1, mesh.InstanceCount);

            for (int copy = 0; copy < copies; copy++)
            {
                Matrix copyWorld = MeshCopyWorld(mesh, world, copy);
                for (int i = 0; i < count; i++)
                {
                    Vector3 before = VertexWorld(mesh, mesh.MorphBaseVertices[i], copyWorld, skinned);
                    Vector3 after = VertexWorld(mesh, mesh.Vertices[i], copyWorld, skinned);
                    if ((after - before).LengthSquared() < 1e-10f) continue;
                    lines.Add(new GltfDebugLine(before, after, color));
                }
            }
        }

        // Bounds of one mesh, per copy or for one copy. Skinned meshes use skinned
        // positions; all copies follow the renderer world matrices.
        public static void AddMeshBounds(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world, Color color,
            int oneCopy = -1)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (mesh?.Vertices == null || mesh.Vertices.Length == 0) return;

            bool skinned = mesh.IsSkinned;
            int copies = Math.Max(1, mesh.InstanceCount);

            for (int copy = 0; copy < copies; copy++)
            {
                if (oneCopy >= 0 && copy != oneCopy) continue;
                Matrix copyWorld = MeshCopyWorld(mesh, world, copy);

                Vector3 min = new Vector3(float.MaxValue);
                Vector3 max = new Vector3(float.MinValue);
                for (int i = 0; i < mesh.Vertices.Length; i++)
                {
                    Vector3 p = VertexWorld(mesh, mesh.Vertices[i], copyWorld, skinned);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }

                if (min.X == float.MaxValue) continue;
                AddBounds(lines, new BoundingBox(min, max), color);
            }
        }

        // ---- model layers ----------------------------------------------------------------

        // Cross at the origin of every mesh node. A skinned mesh uses the actor origin.
        public static void AddOrigins(List<GltfDebugLine> lines, RuntimeModel model, Matrix world, float size, Color color)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (model?.Meshes == null) return;

            foreach (RuntimeMesh mesh in model.Meshes)
            {
                if (mesh?.MeshNode == null) continue;
                Vector3 origin = mesh.IsSkinned
                    ? Vector3.Transform(Vector3.Zero, world)
                    : Vector3.Transform(mesh.MeshNode.WorldTransform.Translation, world);
                AddCross(lines, origin, size, color);
            }
        }

        // Cross at every joint node.
        public static void AddJoints(List<GltfDebugLine> lines, RuntimeModel model, Matrix world, float size, Color color)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (model?.Nodes == null) return;

            foreach (RuntimeNode node in model.Nodes)
            {
                if (node == null || !node.IsJoint) continue;
                Vector3 position = Vector3.Transform(node.WorldTransform.Translation, world);
                AddCross(lines, position, size, color);
            }
        }

        // Line from every joint to its nearest joint ancestor. A joint with no joint
        // ancestor (a skeleton root) has no line.
        public static void AddSkeleton(List<GltfDebugLine> lines, RuntimeModel model, Matrix world, Color color)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (model?.Nodes == null) return;

            foreach (RuntimeNode node in model.Nodes)
            {
                if (node == null || !node.IsJoint) continue;

                RuntimeNode parent = node.Parent;
                while (parent != null && !parent.IsJoint) parent = parent.Parent;
                if (parent == null) continue;

                Vector3 joint = Vector3.Transform(node.WorldTransform.Translation, world);
                Vector3 parentJoint = Vector3.Transform(parent.WorldTransform.Translation, world);
                lines.Add(new GltfDebugLine(joint, parentJoint, color));
            }
        }

        // Whole-model bounds from ModelBounds, placed by world.
        public static void AddObjectBounds(List<GltfDebugLine> lines, RuntimeModel model, Matrix world, Color color)
        {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (model == null) return;

            BoundingBox box = ModelBounds.Compute(model).Box;
            if (box.Min.X > box.Max.X) return;

            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new Vector3(
                    (i & 1) == 0 ? box.Min.X : box.Max.X,
                    (i & 2) == 0 ? box.Min.Y : box.Max.Y,
                    (i & 4) == 0 ? box.Min.Z : box.Max.Z);
                Vector3 point = Vector3.Transform(corner, world);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }

            AddBounds(lines, new BoundingBox(min, max), color);
        }

        // ---- selection bounds -------------------------------------------------------------

        // World-space bounds of one selection target. Element targets measure the selected
        // vertex, edge or triangle. Mesh targets measure one copy or every copy. Node
        // targets measure their meshes, or the node origin when they have no mesh. Actor
        // and model targets measure the whole model. Invalid targets return false.
        public static bool TryGetSelectionBounds(GltfSelectionTarget target, out BoundingBox bounds)
        {
            bounds = default;
            if (target == null || !target.IsValid) return false;

            Matrix actorWorld = target.Actor?.World ?? Matrix.Identity;
            if (target.Mesh != null)
            {
                if (target.HasVertex)
                {
                    Vector3 min = new Vector3(float.MaxValue);
                    Vector3 max = new Vector3(float.MinValue);
                    if (!EncapsulateElement(target.Mesh, actorWorld, target, target.VertexIndex, -1,
                            -1, -1, ref min, ref max))
                        return false;
                    bounds = new BoundingBox(min, max);
                    return true;
                }

                if (target.HasEdge)
                {
                    Vector3 min = new Vector3(float.MaxValue);
                    Vector3 max = new Vector3(float.MinValue);
                    if (!EncapsulateElement(target.Mesh, actorWorld, target, -1,
                            target.EdgeVertexA, target.EdgeVertexB, -1, ref min, ref max))
                        return false;
                    bounds = new BoundingBox(min, max);
                    return true;
                }

                if (target.TriangleIndex >= 0)
                {
                    int at = target.TriangleIndex * 3;
                    int a = target.Mesh.Indices[at];
                    int b = target.Mesh.Indices[at + 1];
                    int c = target.Mesh.Indices[at + 2];
                    Vector3 min = new Vector3(float.MaxValue);
                    Vector3 max = new Vector3(float.MinValue);
                    if (!EncapsulateElement(target.Mesh, actorWorld, target, -1, a, b, c,
                            ref min, ref max))
                        return false;
                    bounds = new BoundingBox(min, max);
                    return true;
                }

                return TryGetMeshCopyBounds(target.Mesh, actorWorld, target.InstanceIndex, out bounds);
            }

            if (target.Node != null && target.Model != null)
            {
                Vector3 min = new Vector3(float.MaxValue);
                Vector3 max = new Vector3(float.MinValue);
                bool any = false;
                foreach (RuntimeMesh mesh in target.Model.Meshes)
                {
                    if (mesh == null || !ReferenceEquals(mesh.MeshNode, target.Node)) continue;
                    if (!TryGetMeshCopyBounds(mesh, actorWorld, -1, out BoundingBox meshBox)) continue;
                    min = Vector3.Min(min, meshBox.Min);
                    max = Vector3.Max(max, meshBox.Max);
                    any = true;
                }

                if (!any)
                {
                    Vector3 origin = Vector3.Transform(target.Node.WorldTransform.Translation, actorWorld);
                    min = origin;
                    max = origin;
                }
                bounds = new BoundingBox(min, max);
                return true;
            }

            if (target.Model != null)
            {
                Vector3 min = new Vector3(float.MaxValue);
                Vector3 max = new Vector3(float.MinValue);
                bool any = false;
                foreach (RuntimeMesh mesh in target.Model.Meshes)
                {
                    if (mesh == null) continue;
                    if (!TryGetMeshCopyBounds(mesh, actorWorld, -1, out BoundingBox meshBox)) continue;
                    min = Vector3.Min(min, meshBox.Min);
                    max = Vector3.Max(max, meshBox.Max);
                    any = true;
                }

                if (!any) return false;
                bounds = new BoundingBox(min, max);
                return true;
            }

            return false;
        }

        // World-space bounds of every valid target in a selection. Invalid targets are
        // skipped. Returns false when no target has bounds.
        public static bool TryGetSelectionBounds(GltfSelection selection, out BoundingBox bounds)
        {
            bounds = default;
            if (selection == null || selection.Count == 0) return false;

            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);
            bool any = false;
            IReadOnlyList<GltfSelectionTarget> targets = selection.Targets;
            for (int i = 0; i < targets.Count; i++)
            {
                if (!TryGetSelectionBounds(targets[i], out BoundingBox targetBox)) continue;
                min = Vector3.Min(min, targetBox.Min);
                max = Vector3.Max(max, targetBox.Max);
                any = true;
            }

            if (!any) return false;
            bounds = new BoundingBox(min, max);
            return true;
        }

        private static bool TryGetMeshCopyBounds(RuntimeMesh mesh, Matrix actorWorld, int oneCopy,
            out BoundingBox bounds)
        {
            bounds = default;
            if (mesh?.Vertices == null || mesh.Vertices.Length == 0) return false;

            bool skinned = mesh.IsSkinned;
            int copies = Math.Max(1, mesh.InstanceCount);
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);
            bool any = false;

            for (int copy = 0; copy < copies; copy++)
            {
                if (oneCopy >= 0 && copy != oneCopy) continue;
                Matrix copyWorld = MeshCopyWorld(mesh, actorWorld, copy);
                for (int i = 0; i < mesh.Vertices.Length; i++)
                {
                    Vector3 point = VertexWorld(mesh, mesh.Vertices[i], copyWorld, skinned);
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                    any = true;
                }
            }

            if (!any) return false;
            bounds = new BoundingBox(min, max);
            return true;
        }

        private static bool EncapsulateElement(RuntimeMesh mesh, Matrix actorWorld, GltfSelectionTarget target,
            int vertexIndex, int edgeA, int edgeB, int triangleC, ref Vector3 min, ref Vector3 max)
        {
            if (mesh.Vertices == null) return false;
            bool skinned = mesh.IsSkinned;
            int copies = Math.Max(1, mesh.InstanceCount);
            int firstCopy = target.InstanceIndex >= 0 ? target.InstanceIndex : 0;
            int lastCopy = target.InstanceIndex >= 0 ? target.InstanceIndex : copies - 1;
            if (firstCopy < 0 || firstCopy >= copies || lastCopy >= copies) return false;

            bool any = false;
            for (int copy = firstCopy; copy <= lastCopy; copy++)
            {
                Matrix copyWorld = MeshCopyWorld(mesh, actorWorld, copy);
                if (!EncapsulateVertex(mesh, copyWorld, skinned, vertexIndex, ref min, ref max, ref any)) return false;
                if (edgeA >= 0 && !EncapsulateVertex(mesh, copyWorld, skinned, edgeA, ref min, ref max, ref any))
                    return false;
                if (edgeB >= 0 && !EncapsulateVertex(mesh, copyWorld, skinned, edgeB, ref min, ref max, ref any))
                    return false;
                if (triangleC >= 0 &&
                    !EncapsulateVertex(mesh, copyWorld, skinned, triangleC, ref min, ref max, ref any))
                    return false;
            }
            return any;
        }

        private static bool EncapsulateVertex(RuntimeMesh mesh, Matrix copyWorld, bool skinned, int vertexIndex,
            ref Vector3 min, ref Vector3 max, ref bool any)
        {
            if (vertexIndex < 0) return true;
            if (vertexIndex >= mesh.Vertices.Length) return false;
            Vector3 point = VertexWorld(mesh, mesh.Vertices[vertexIndex], copyWorld, skinned);
            min = Vector3.Min(min, point);
            max = Vector3.Max(max, point);
            any = true;
            return true;
        }

        // ---- combined build --------------------------------------------------------------

        public static List<GltfDebugLine> Build(RuntimeModel model, Matrix world, GltfInspectionOptions options)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            options ??= new GltfInspectionOptions();

            var lines = new List<GltfDebugLine>();
            List<RuntimeMesh> meshes = model.Meshes;

            if (options.Axes)
            {
                AddAxes(lines, Vector3.Zero, world, options.AxesLength,
                    options.AxisXColor, options.AxisYColor, options.AxisZColor);
            }

            if (options.Origins) AddOrigins(lines, model, world, options.VertexSize, options.OriginColor);
            if (options.ObjectBounds) AddObjectBounds(lines, model, world, options.ObjectBoundsColor);
            if (options.Joints) AddJoints(lines, model, world, options.JointSize, options.JointColor);
            if (options.Skeleton) AddSkeleton(lines, model, world, options.BoneColor);

            foreach (RuntimeMesh mesh in meshes)
            {
                if (mesh == null) continue;

                if (options.Bounds) AddMeshBounds(lines, mesh, world, options.BoundsColor);
                if (options.Wireframe) AddWireframe(lines, mesh, world, options.WireframeColor);
                if (options.Vertices) AddVertices(lines, mesh, world, options.VertexSize, options.VertexColor);
                if (options.Normals) AddNormals(lines, mesh, world, options.NormalLength, options.NormalColor);
                if (options.Tangents) AddTangents(lines, mesh, world, options.TangentLength, options.TangentColor);
                if (options.Morphs) AddMorphs(lines, mesh, world, options.MorphColor);
            }

            return lines;
        }

        public static List<GltfDebugLine> Build(GltfActor actor, GltfInspectionOptions options)
        {
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            return Build(actor.Model, actor.World, options);
        }

        // Highlight for one runtime mesh chosen directly, for example from the hierarchy.
        // It draws the mesh bounds and wireframe in the selection color. oneCopy is -1
        // for every copy, or a copy index.
        public static List<GltfDebugLine> BuildSelection(RuntimeMesh mesh, Matrix world,
            int oneCopy = -1, GltfInspectionOptions options = null)
        {
            var lines = new List<GltfDebugLine>();
            if (mesh?.Vertices == null || mesh.Vertices.Length == 0) return lines;

            options ??= new GltfInspectionOptions();
            AddMeshBounds(lines, mesh, world, options.SelectionColor, oneCopy);
            AddWireframe(lines, mesh, world, options.SelectionColor, oneCopy);
            return lines;
        }

        // Highlight for a pick hit: bounds and wireframe of the hit mesh copy.
        public static List<GltfDebugLine> BuildSelection(GltfPickHit hit, GltfInspectionOptions options = null)
        {
            if (hit?.Mesh == null) return new List<GltfDebugLine>();

            Matrix world = hit.Actor?.World ?? Matrix.Identity;
            return BuildSelection(hit.Mesh, world, Math.Max(0, hit.InstanceIndex), options);
        }

        public static List<GltfDebugLine> BuildSelection(GltfActor actor, GltfInspectionOptions options = null)
        {
            var lines = new List<GltfDebugLine>();
            if (actor?.Model == null) return lines;

            options ??= new GltfInspectionOptions();
            AddObjectBounds(lines, actor.Model, actor.World, options.SelectionColor);
            return lines;
        }

        // Highlight for one selection target: actor or model bounds, one node's meshes,
        // a mesh copy, one vertex cross, one edge line, or one triangle outline.
        public static List<GltfDebugLine> BuildSelection(GltfSelectionTarget target,
            GltfInspectionOptions options = null)
        {
            var lines = new List<GltfDebugLine>();
            if (target == null) return lines;

            options ??= new GltfInspectionOptions();
            Matrix actorWorld = target.Actor?.World ?? Matrix.Identity;

            if (target.Mesh != null)
            {
                int copy = target.InstanceIndex >= 0 ? target.InstanceIndex : -1;
                if (target.HasVertex)
                {
                    AddVertexHighlight(lines, target.Mesh, actorWorld, target.InstanceIndex,
                        target.VertexIndex, options.SelectionColor, options.SelectionPointSize);
                    return lines;
                }

                if (target.HasEdge)
                {
                    AddEdgeHighlight(lines, target.Mesh, actorWorld, target.InstanceIndex,
                        target.EdgeVertexA, target.EdgeVertexB, options.SelectionColor);
                    return lines;
                }

                if (target.TriangleIndex >= 0 &&
                    AddTriangleOutline(lines, target.Mesh, actorWorld, target.InstanceIndex,
                        target.TriangleIndex, options.SelectionColor))
                    return lines;

                AddMeshBounds(lines, target.Mesh, actorWorld, options.SelectionColor, copy);
                AddWireframe(lines, target.Mesh, actorWorld, options.SelectionColor, copy);
                return lines;
            }

            if (target.Node != null && target.Model != null)
            {
                bool addedMesh = false;
                foreach (RuntimeMesh mesh in target.Model.Meshes)
                {
                    if (mesh == null || !ReferenceEquals(mesh.MeshNode, target.Node)) continue;
                    AddMeshBounds(lines, mesh, actorWorld, options.SelectionColor);
                    AddWireframe(lines, mesh, actorWorld, options.SelectionColor);
                    addedMesh = true;
                }

                if (!addedMesh)
                {
                    Vector3 origin = Vector3.Transform(target.Node.WorldTransform.Translation, actorWorld);
                    AddCross(lines, origin, options.JointSize, options.SelectionColor);
                }
                return lines;
            }

            if (target.Model != null)
                AddObjectBounds(lines, target.Model, actorWorld, options.SelectionColor);
            return lines;
        }

        // Highlight for every target in a selection.
        public static List<GltfDebugLine> BuildSelection(GltfSelection selection,
            GltfInspectionOptions options = null)
        {
            var lines = new List<GltfDebugLine>();
            if (selection == null) return lines;
            options ??= new GltfInspectionOptions();
            IReadOnlyList<GltfSelectionTarget> targets = selection.Targets;
            for (int i = 0; i < targets.Count; i++)
                lines.AddRange(BuildSelection(targets[i], options));
            return lines;
        }

        private static bool AddVertexHighlight(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world,
            int copy, int vertexIndex, Color color, float size)
        {
            if (mesh?.Vertices == null) return false;
            if (vertexIndex < 0 || vertexIndex >= mesh.Vertices.Length) return false;

            Matrix copyWorld = MeshCopyWorld(mesh, world, Math.Max(0, copy));
            Vector3 position = VertexWorld(mesh, mesh.Vertices[vertexIndex], copyWorld, mesh.IsSkinned);
            AddCross(lines, position, size, color);
            return true;
        }

        private static bool AddEdgeHighlight(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world,
            int copy, int vertexA, int vertexB, Color color)
        {
            if (mesh?.Vertices == null) return false;
            int count = mesh.Vertices.Length;
            if (vertexA < 0 || vertexA >= count || vertexB < 0 || vertexB >= count) return false;

            Matrix copyWorld = MeshCopyWorld(mesh, world, Math.Max(0, copy));
            bool skinned = mesh.IsSkinned;
            Vector3 pa = VertexWorld(mesh, mesh.Vertices[vertexA], copyWorld, skinned);
            Vector3 pb = VertexWorld(mesh, mesh.Vertices[vertexB], copyWorld, skinned);
            lines.Add(new GltfDebugLine(pa, pb, color));
            return true;
        }

        private static bool AddTriangleOutline(List<GltfDebugLine> lines, RuntimeMesh mesh, Matrix world,
            int copy, int triangleIndex, Color color)
        {
            if (mesh?.Vertices == null || mesh.Indices == null) return false;
            int at = triangleIndex * 3;
            if (triangleIndex < 0 || at + 2 >= mesh.Indices.Length) return false;

            int a = mesh.Indices[at];
            int b = mesh.Indices[at + 1];
            int c = mesh.Indices[at + 2];
            int count = mesh.Vertices.Length;
            if (a < 0 || b < 0 || c < 0 || a >= count || b >= count || c >= count) return false;

            Matrix copyWorld = MeshCopyWorld(mesh, world, Math.Max(0, copy));
            bool skinned = mesh.IsSkinned;
            Vector3 pa = VertexWorld(mesh, mesh.Vertices[a], copyWorld, skinned);
            Vector3 pb = VertexWorld(mesh, mesh.Vertices[b], copyWorld, skinned);
            Vector3 pc = VertexWorld(mesh, mesh.Vertices[c], copyWorld, skinned);
            lines.Add(new GltfDebugLine(pa, pb, color));
            lines.Add(new GltfDebugLine(pb, pc, color));
            lines.Add(new GltfDebugLine(pc, pa, color));
            return true;
        }
    }
}
