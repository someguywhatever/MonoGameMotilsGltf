using System;
using System.Collections.Generic;
using System.Numerics;

namespace MonoGame.Motils.Gltf.ModelLab
{
    // Raw vertex data for one mesh. Positions are local to the node that uses the mesh,
    // so a node translation places the shape and an animated node rotation spins it.
    public sealed class MeshData
    {
        public List<Vector3> Positions { get; } = new List<Vector3>();
        public List<Vector3> Normals { get; } = new List<Vector3>();
        public List<Vector2> Uvs { get; } = new List<Vector2>();
        public List<uint> Indices { get; } = new List<uint>();

        public uint AddVertex(Vector3 position, Vector3 normal, Vector2 uv)
        {
            Positions.Add(position);
            Normals.Add(normal);
            Uvs.Add(uv);
            return (uint)(Positions.Count - 1);
        }

        public void AddTriangleIndices(uint a, uint b, uint c)
        {
            Indices.Add(a);
            Indices.Add(b);
            Indices.Add(c);
        }

        // Adds a flat-shaded triangle. a, b, c must be counter-clockwise from the outside,
        // so the normal from cross(b - a, c - a) points out of the surface.
        public void AddFlatTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            uint i0 = AddVertex(a, normal, Project(a));
            uint i1 = AddVertex(b, normal, Project(b));
            uint i2 = AddVertex(c, normal, Project(c));
            AddTriangleIndices(i0, i1, i2);
        }

        // Adds a flat-shaded quad given in counter-clockwise order from the outside.
        public void AddFlatQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            AddFlatQuad(a, b, c, d, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f));
        }

        // Adds a flat-shaded quad with explicit UVs, one per corner.
        public void AddFlatQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            uint i0 = AddVertex(a, normal, ua);
            uint i1 = AddVertex(b, normal, ub);
            uint i2 = AddVertex(c, normal, uc);
            uint i3 = AddVertex(d, normal, ud);
            AddTriangleIndices(i0, i1, i2);
            AddTriangleIndices(i0, i2, i3);
        }

        public void Append(MeshData other)
        {
            uint offset = (uint)Positions.Count;
            Positions.AddRange(other.Positions);
            Normals.AddRange(other.Normals);
            Uvs.AddRange(other.Uvs);
            foreach (uint index in other.Indices) Indices.Add(index + offset);
        }

        private static Vector2 Project(Vector3 p) => new Vector2(p.X * 0.5f + 0.5f, p.Y * 0.5f + 0.5f);
    }

    // Shape helpers that return local-space MeshData around the origin.
    public static class MeshShapes
    {
        // UV sphere with smooth outward normals.
        public static MeshData Sphere(float radius, int slices = 32, int stacks = 16)
        {
            if (slices < 3 || stacks < 2) throw new ArgumentOutOfRangeException(nameof(slices));

            var mesh = new MeshData();
            int columns = slices + 1;
            var grid = new uint[columns * (stacks + 1)];

            for (int j = 0; j <= stacks; j++)
            {
                float v = (float)j / stacks;
                float theta = v * MathF.PI;
                float sinTheta = MathF.Sin(theta);
                float cosTheta = MathF.Cos(theta);

                for (int i = 0; i <= slices; i++)
                {
                    float u = (float)i / slices;
                    float phi = u * MathF.PI * 2f;
                    var normal = new Vector3(sinTheta * MathF.Cos(phi), cosTheta, sinTheta * MathF.Sin(phi));
                    grid[j * columns + i] = mesh.AddVertex(normal * radius, normal, new Vector2(u, v));
                }
            }

            for (int j = 0; j < stacks; j++)
            {
                for (int i = 0; i < slices; i++)
                {
                    uint a = grid[j * columns + i];
                    uint b = grid[j * columns + i + 1];
                    uint c = grid[(j + 1) * columns + i];
                    uint d = grid[(j + 1) * columns + i + 1];
                    if (j != 0) mesh.AddTriangleIndices(a, b, c);
                    if (j != stacks - 1) mesh.AddTriangleIndices(b, d, c);
                }
            }

            return mesh;
        }

        // Axis-aligned box centred on the origin with flat outward faces.
        public static MeshData Box(Vector3 size)
        {
            float x = size.X * 0.5f;
            float y = size.Y * 0.5f;
            float z = size.Z * 0.5f;
            var mesh = new MeshData();

            mesh.AddFlatQuad(new Vector3(x, -y, z), new Vector3(x, -y, -z), new Vector3(x, y, -z), new Vector3(x, y, z));
            mesh.AddFlatQuad(new Vector3(-x, -y, -z), new Vector3(-x, -y, z), new Vector3(-x, y, z), new Vector3(-x, y, -z));
            mesh.AddFlatQuad(new Vector3(-x, y, z), new Vector3(x, y, z), new Vector3(x, y, -z), new Vector3(-x, y, -z));
            mesh.AddFlatQuad(new Vector3(-x, -y, -z), new Vector3(x, -y, -z), new Vector3(x, -y, z), new Vector3(-x, -y, z));
            mesh.AddFlatQuad(new Vector3(-x, -y, z), new Vector3(x, -y, z), new Vector3(x, y, z), new Vector3(-x, y, z));
            mesh.AddFlatQuad(new Vector3(x, -y, -z), new Vector3(-x, -y, -z), new Vector3(-x, y, -z), new Vector3(x, y, -z));

            return mesh;
        }

        // Extruded rectangle from a to b in the XY plane, thickness across the stroke and
        // depth along Z, centred on zCenter. The ends extend by half the thickness so
        // bars that meet at a joint close without a gap.
        public static MeshData Bar(Vector2 a, Vector2 b, float thickness, float depth, float zCenter)
        {
            Vector2 direction = b - a;
            if (direction.LengthSquared() < 1e-10f) throw new ArgumentException("Bar has zero length.");
            direction = Vector2.Normalize(direction);
            var side = new Vector2(-direction.Y, direction.X) * (thickness * 0.5f);

            Vector2 extension = direction * (thickness * 0.5f);
            Vector2 s = a - extension;
            Vector2 e = b + extension;

            Vector2 c0 = s + side;
            Vector2 c1 = s - side;
            Vector2 c2 = e - side;
            Vector2 c3 = e + side;

            float front = zCenter + depth * 0.5f;
            float back = zCenter - depth * 0.5f;

            Vector3[] f =
            {
                new Vector3(c0.X, c0.Y, front), new Vector3(c1.X, c1.Y, front),
                new Vector3(c2.X, c2.Y, front), new Vector3(c3.X, c3.Y, front)
            };
            Vector3[] k =
            {
                new Vector3(c0.X, c0.Y, back), new Vector3(c1.X, c1.Y, back),
                new Vector3(c2.X, c2.Y, back), new Vector3(c3.X, c3.Y, back)
            };

            var mesh = new MeshData();
            mesh.AddFlatQuad(f[0], f[1], f[2], f[3]);
            mesh.AddFlatQuad(k[3], k[2], k[1], k[0]);
            for (int i = 0; i < 4; i++)
            {
                int next = (i + 1) % 4;
                mesh.AddFlatQuad(f[i], k[i], k[next], f[next]);
            }
            return mesh;
        }

        // Elongated faceted crystal around the origin: a fan from the top apex to an upper
        // ring, a band to a lower ring and a fan to the bottom apex. Flat faces give the
        // sharp glints that a smooth shape does not have.
        public static MeshData Crystal(float radius, float topY, float upperY, float lowerY, float bottomY, int sides = 6)
        {
            if (sides < 3) throw new ArgumentOutOfRangeException(nameof(sides));

            var upper = new Vector3[sides];
            var lower = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float angle = (float)(i * 2.0 * Math.PI / sides);
                float cx = MathF.Cos(angle) * radius;
                float cz = MathF.Sin(angle) * radius;
                upper[i] = new Vector3(cx, upperY, cz);
                lower[i] = new Vector3(cx, lowerY, cz);
            }

            var top = new Vector3(0f, topY, 0f);
            var bottom = new Vector3(0f, bottomY, 0f);
            var mesh = new MeshData();

            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                mesh.AddFlatTriangle(top, upper[next], upper[i]);
                mesh.AddFlatTriangle(upper[i], upper[next], lower[next]);
                mesh.AddFlatTriangle(upper[i], lower[next], lower[i]);
                mesh.AddFlatTriangle(lower[i], lower[next], bottom);
            }
            return mesh;
        }

        // Half-round bar along X with a flat back at Z = 0 and a rounded front toward +Z.
        // The smooth normals across the arc make the view angle change from edge to centre,
        // which lets an iridescent film show its colour shift around the rim.
        public static MeshData RoundedBar(float length, float radius, int segments = 12)
        {
            if (segments < 2) throw new ArgumentOutOfRangeException(nameof(segments));
            float hx = length * 0.5f;
            var mesh = new MeshData();

            int columns = segments + 1;
            var left = new uint[columns];
            var right = new uint[columns];
            for (int j = 0; j <= segments; j++)
            {
                float t = -MathF.PI * 0.5f + MathF.PI * j / segments;
                float y = MathF.Sin(t) * radius;
                float z = MathF.Cos(t) * radius;
                var normal = new Vector3(0f, MathF.Sin(t), MathF.Cos(t));
                var uv = new Vector2((float)j / segments, 0f);
                left[j] = mesh.AddVertex(new Vector3(-hx, y, z), normal, uv);
                right[j] = mesh.AddVertex(new Vector3(hx, y, z), normal, new Vector2(uv.X, 1f));
            }

            for (int j = 0; j < segments; j++)
            {
                mesh.AddTriangleIndices(left[j], right[j], right[j + 1]);
                mesh.AddTriangleIndices(left[j], right[j + 1], left[j + 1]);
            }

            // End caps close the half-round profile.
            uint centerLeft = mesh.AddVertex(new Vector3(-hx, 0f, 0f), new Vector3(-1f, 0f, 0f), new Vector2(0.5f, 0.5f));
            uint centerRight = mesh.AddVertex(new Vector3(hx, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector2(0.5f, 0.5f));
            for (int j = 0; j < segments; j++)
            {
                float t0 = -MathF.PI * 0.5f + MathF.PI * j / segments;
                float t1 = -MathF.PI * 0.5f + MathF.PI * (j + 1) / segments;
                uint capLeft0 = mesh.AddVertex(new Vector3(-hx, MathF.Sin(t0) * radius, MathF.Cos(t0) * radius), new Vector3(-1f, 0f, 0f), Vector2.Zero);
                uint capLeft1 = mesh.AddVertex(new Vector3(-hx, MathF.Sin(t1) * radius, MathF.Cos(t1) * radius), new Vector3(-1f, 0f, 0f), Vector2.Zero);
                uint capRight0 = mesh.AddVertex(new Vector3(hx, MathF.Sin(t0) * radius, MathF.Cos(t0) * radius), new Vector3(1f, 0f, 0f), Vector2.Zero);
                uint capRight1 = mesh.AddVertex(new Vector3(hx, MathF.Sin(t1) * radius, MathF.Cos(t1) * radius), new Vector3(1f, 0f, 0f), Vector2.Zero);
                mesh.AddTriangleIndices(centerLeft, capLeft0, capLeft1);
                mesh.AddTriangleIndices(centerRight, capRight1, capRight0);
            }

            return mesh;
        }

        // Flat rectangle in the XY plane centred on the origin, facing +Z, with UVs from
        // uvMin to uvMax. Values above 1 in uvMax prove the sampler wrap mode.
        public static MeshData Quad(float width, float height, Vector2 uvMin, Vector2 uvMax)
        {
            float x = width * 0.5f;
            float y = height * 0.5f;
            var mesh = new MeshData();
            mesh.AddFlatQuad(
                new Vector3(-x, -y, 0f), new Vector3(x, -y, 0f),
                new Vector3(x, y, 0f), new Vector3(-x, y, 0f),
                new Vector2(uvMin.X, uvMin.Y), new Vector2(uvMax.X, uvMin.Y),
                new Vector2(uvMax.X, uvMax.Y), new Vector2(uvMin.X, uvMax.Y));
            return mesh;
        }

        // Smooth normals across the sides and flat caps on the ends. The axis is Y and the
        // shape is centred on the origin. A zero top radius makes a cone or a point.
        public static MeshData Cylinder(float radiusTop, float radiusBottom, float height,
            int slices = 24, bool caps = true)
        {
            if (slices < 3) throw new ArgumentOutOfRangeException(nameof(slices));
            float hy = height * 0.5f;
            var mesh = new MeshData();
            int columns = slices + 1;
            var top = new uint[columns];
            var bottom = new uint[columns];
            float slope = radiusBottom - radiusTop;

            for (int i = 0; i <= slices; i++)
            {
                float u = (float)i / slices;
                float phi = u * MathF.PI * 2f;
                float cx = MathF.Cos(phi);
                float cz = MathF.Sin(phi);
                Vector3 normal = Vector3.Normalize(new Vector3(cx * height, slope, cz * height));
                top[i] = mesh.AddVertex(new Vector3(cx * radiusTop, hy, cz * radiusTop), normal, new Vector2(u, 0f));
                bottom[i] = mesh.AddVertex(new Vector3(cx * radiusBottom, -hy, cz * radiusBottom), normal, new Vector2(u, 1f));
            }

            for (int i = 0; i < slices; i++)
            {
                uint a = top[i];
                uint b = top[i + 1];
                uint c = bottom[i];
                uint d = bottom[i + 1];
                mesh.AddTriangleIndices(a, b, c);
                mesh.AddTriangleIndices(b, d, c);
            }

            if (caps)
            {
                if (radiusTop > 1e-6f)
                {
                    uint center = mesh.AddVertex(new Vector3(0f, hy, 0f), Vector3.UnitY, new Vector2(0.5f, 0.5f));
                    for (int i = 0; i < slices; i++)
                    {
                        float p0 = (float)i / slices * MathF.PI * 2f;
                        float p1 = (float)(i + 1) / slices * MathF.PI * 2f;
                        uint v0 = mesh.AddVertex(new Vector3(MathF.Cos(p0) * radiusTop, hy, MathF.Sin(p0) * radiusTop), Vector3.UnitY, Vector2.Zero);
                        uint v1 = mesh.AddVertex(new Vector3(MathF.Cos(p1) * radiusTop, hy, MathF.Sin(p1) * radiusTop), Vector3.UnitY, Vector2.Zero);
                        mesh.AddTriangleIndices(center, v1, v0);
                    }
                }

                if (radiusBottom > 1e-6f)
                {
                    uint center = mesh.AddVertex(new Vector3(0f, -hy, 0f), -Vector3.UnitY, new Vector2(0.5f, 0.5f));
                    for (int i = 0; i < slices; i++)
                    {
                        float p0 = (float)i / slices * MathF.PI * 2f;
                        float p1 = (float)(i + 1) / slices * MathF.PI * 2f;
                        uint v0 = mesh.AddVertex(new Vector3(MathF.Cos(p0) * radiusBottom, -hy, MathF.Sin(p0) * radiusBottom), -Vector3.UnitY, Vector2.Zero);
                        uint v1 = mesh.AddVertex(new Vector3(MathF.Cos(p1) * radiusBottom, -hy, MathF.Sin(p1) * radiusBottom), -Vector3.UnitY, Vector2.Zero);
                        mesh.AddTriangleIndices(center, v0, v1);
                    }
                }
            }

            return mesh;
        }

        // Ring around the Z axis in the XY plane, centred on the origin. Rotate the node
        // to stand the ring on the XZ plane.
        public static MeshData Torus(float majorRadius, float minorRadius, int majorSegments = 48, int minorSegments = 16)
        {
            if (majorSegments < 3 || minorSegments < 3) throw new ArgumentOutOfRangeException(nameof(majorSegments));
            var mesh = new MeshData();
            int columns = majorSegments + 1;
            int rows = minorSegments + 1;
            var grid = new uint[columns * rows];

            for (int j = 0; j <= minorSegments; j++)
            {
                float v = (float)j / minorSegments;
                float phi = v * MathF.PI * 2f;
                float cosPhi = MathF.Cos(phi);
                float sinPhi = MathF.Sin(phi);
                float ringRadius = majorRadius + minorRadius * cosPhi;

                for (int i = 0; i <= majorSegments; i++)
                {
                    float u = (float)i / majorSegments;
                    float theta = u * MathF.PI * 2f;
                    float cosTheta = MathF.Cos(theta);
                    float sinTheta = MathF.Sin(theta);
                    Vector3 position = new Vector3(ringRadius * cosTheta, ringRadius * sinTheta, minorRadius * sinPhi);
                    Vector3 normal = new Vector3(cosPhi * cosTheta, cosPhi * sinTheta, sinPhi);
                    grid[j * columns + i] = mesh.AddVertex(position, normal, new Vector2(u * majorSegments / 8f, v));
                }
            }

            for (int j = 0; j < minorSegments; j++)
            {
                for (int i = 0; i < majorSegments; i++)
                {
                    uint a = grid[j * columns + i];
                    uint b = grid[j * columns + i + 1];
                    uint c = grid[(j + 1) * columns + i];
                    uint d = grid[(j + 1) * columns + i + 1];
                    mesh.AddTriangleIndices(a, b, c);
                    mesh.AddTriangleIndices(b, d, c);
                }
            }

            return mesh;
        }

        // Flat disc in the XY plane facing +Z with UVs that span the unit square.
        public static MeshData Disc(float radius, int segments = 64)
        {
            if (segments < 3) throw new ArgumentOutOfRangeException(nameof(segments));
            var mesh = new MeshData();
            uint center = mesh.AddVertex(Vector3.Zero, Vector3.UnitZ, new Vector2(0.5f, 0.5f));
            for (int i = 0; i <= segments; i++)
            {
                float angle = (float)i / segments * MathF.PI * 2f;
                float cx = MathF.Cos(angle);
                float cy = MathF.Sin(angle);
                uint rim = mesh.AddVertex(new Vector3(cx * radius, cy * radius, 0f), Vector3.UnitZ,
                    new Vector2(cx * 0.5f + 0.5f, 0.5f - cy * 0.5f));
                if (i > 0)
                {
                    uint previous = (uint)(rim - 1);
                    mesh.AddTriangleIndices(center, previous, rim);
                }
            }

            return mesh;
        }

        // Hanging stage curtain with vertical folds, gathered at a tie-back. Local origin is
        // the bottom centre; y runs from 0 to height and the folds run in and out along Z.
        public static MeshData Curtain(float width, float height, int folds, float foldDepth,
            float tieY, float pinchScale, float bottomScale, int columns = 60, int rows = 16)
        {
            if (columns < 2 || rows < 2) throw new ArgumentOutOfRangeException(nameof(columns));
            float tie = Math.Clamp(tieY / height, 0.02f, 0.98f);

            Vector3 Point(float u, float v)
            {
                float scale;
                if (v >= tie)
                {
                    float k = (v - tie) / (1f - tie);
                    k = k * k * (3f - 2f * k);
                    scale = pinchScale + (1f - pinchScale) * k;
                }
                else
                {
                    float k = v / tie;
                    k = k * k * (3f - 2f * k);
                    scale = bottomScale + (pinchScale - bottomScale) * k;
                }

                float x = (u - 0.5f) * width * scale;
                float y = v * height;
                float amplitude = foldDepth * (0.35f + 0.65f * scale);
                float z = amplitude * MathF.Sin(u * folds * MathF.PI * 2f);
                return new Vector3(x, y, z);
            }

            var mesh = new MeshData();
            int cols = columns + 1;
            int rws = rows + 1;
            var grid = new uint[cols * rws];

            for (int j = 0; j < rws; j++)
            {
                float v = (float)j / rows;
                for (int i = 0; i < cols; i++)
                {
                    float u = (float)i / columns;
                    Vector3 p = Point(u, v);
                    Vector3 pu = Point(u + 0.001f, v) - Point(u - 0.001f, v);
                    Vector3 pv = Point(u, MathF.Min(1f, v + 0.001f)) - Point(u, MathF.Max(0f, v - 0.001f));
                    Vector3 normal = Vector3.Normalize(Vector3.Cross(pu, pv));
                    grid[j * cols + i] = mesh.AddVertex(p, normal, new Vector2(u * folds, v));
                }
            }

            for (int j = 0; j < rows; j++)
            {
                for (int i = 0; i < columns; i++)
                {
                    uint a = grid[j * cols + i];
                    uint b = grid[j * cols + i + 1];
                    uint c = grid[(j + 1) * cols + i];
                    uint d = grid[(j + 1) * cols + i + 1];
                    mesh.AddTriangleIndices(a, b, c);
                    mesh.AddTriangleIndices(b, d, c);
                }
            }

            return mesh;
        }

        // Scalloped pelmet across the top of a stage. The top edge sits at y = 0 and the
        // lower edge dips in scallops along -Y; the cloth bulges toward +Z.
        public static MeshData Valance(float width, float baseDrop, float scallopDepth, int scallops,
            float bulge, int columns = 84, int rows = 10)
        {
            if (columns < 2 || rows < 2 || scallops < 1) throw new ArgumentOutOfRangeException(nameof(columns));

            Vector3 Point(float u, float v)
            {
                float wave = 0.5f + 0.5f * MathF.Cos(u * scallops * MathF.PI * 2f);
                float drop = baseDrop + scallopDepth * wave;
                float x = (u - 0.5f) * width;
                float y = -v * drop;
                float z = bulge * MathF.Sin(MathF.PI * v) * (0.35f + 0.65f * wave);
                return new Vector3(x, y, z);
            }

            var mesh = new MeshData();
            int cols = columns + 1;
            int rws = rows + 1;
            var grid = new uint[cols * rws];

            for (int j = 0; j < rws; j++)
            {
                float v = (float)j / rows;
                for (int i = 0; i < cols; i++)
                {
                    float u = (float)i / columns;
                    Vector3 p = Point(u, v);
                    Vector3 pu = Point(MathF.Min(1f, u + 0.001f), v) - Point(MathF.Max(0f, u - 0.001f), v);
                    Vector3 pv = Point(u, MathF.Min(1f, v + 0.001f)) - Point(u, MathF.Max(0f, v - 0.001f));
                    Vector3 normal = Vector3.Normalize(Vector3.Cross(pv, pu));
                    grid[j * cols + i] = mesh.AddVertex(p, normal, new Vector2(u * scallops, v));
                }
            }

            for (int j = 0; j < rows; j++)
            {
                for (int i = 0; i < columns; i++)
                {
                    uint a = grid[j * cols + i];
                    uint b = grid[j * cols + i + 1];
                    uint c = grid[(j + 1) * cols + i];
                    uint d = grid[(j + 1) * cols + i + 1];
                    mesh.AddTriangleIndices(a, c, b);
                    mesh.AddTriangleIndices(b, c, d);
                }
            }

            return mesh;
        }

        // Flat arch panel in the XY plane facing +Z: a rectangle with a semicircular top.
        // The origin is at the bottom centre, so y runs from 0 to height.
        public static MeshData ArchPanel(float width, float height, int segments = 24)
        {
            if (segments < 4) throw new ArgumentOutOfRangeException(nameof(segments));
            float halfWidth = width * 0.5f;
            if (height <= halfWidth) throw new ArgumentOutOfRangeException(nameof(height));

            var mesh = new MeshData();
            var outline = new List<Vector2>
            {
                new Vector2(-halfWidth, 0f),
                new Vector2(halfWidth, 0f)
            };
            float arcCenterY = height - halfWidth;
            for (int i = 0; i <= segments; i++)
            {
                float angle = MathF.PI * i / segments;
                outline.Add(new Vector2(MathF.Cos(angle) * halfWidth, arcCenterY + MathF.Sin(angle) * halfWidth));
            }

            const float centerV = 0.45f;
            uint centerIndex = mesh.AddVertex(new Vector3(0f, height * centerV, 0f), Vector3.UnitZ,
                new Vector2(0.5f, 1f - centerV));
            var ring = new uint[outline.Count];
            for (int i = 0; i < outline.Count; i++)
            {
                Vector2 p = outline[i];
                ring[i] = mesh.AddVertex(new Vector3(p.X, p.Y, 0f), Vector3.UnitZ,
                    new Vector2(p.X / width + 0.5f, 1f - p.Y / height));
            }

            for (int i = 0; i < outline.Count; i++)
                mesh.AddTriangleIndices(centerIndex, ring[i], ring[(i + 1) % outline.Count]);

            return mesh;
        }

        // Cluster of faceted crystal spires that grows upward from the origin (y = 0).
        // One tall centre spire is ringed by shorter spikes that lean outward.
        public static MeshData CrystalCluster(float height, float spread, int spikes, int seed = 1, int sides = 6)
        {
            if (spikes < 1) throw new ArgumentOutOfRangeException(nameof(spikes));
            if (height <= 0f) throw new ArgumentOutOfRangeException(nameof(height));
            var rng = new Random(seed);
            var merged = new MeshData();

            for (int i = 0; i < spikes; i++)
            {
                float spikeHeight = i == 0 ? height : height * (0.42f + 0.50f * (float)rng.NextDouble());
                float spikeRadius = spikeHeight * (0.155f + 0.075f * (float)rng.NextDouble());
                float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                float distance = i == 0 ? 0f : spread * (0.30f + 0.70f * (float)rng.NextDouble());
                float tilt = i == 0 ? 0f : 0.16f + 0.34f * (float)rng.NextDouble();

                float middle = spikeHeight * 0.42f;
                MeshData spike = Crystal(spikeRadius, spikeHeight - middle, spikeHeight * 0.72f - middle,
                    middle * 0.30f, -middle, sides);

                Vector3 radial = new Vector3(MathF.Cos(angle), 0f, MathF.Sin(angle));
                Quaternion rotation = tilt > 0f
                    ? Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(Vector3.UnitY, radial)), tilt)
                    : Quaternion.Identity;
                merged.Append(Transform(spike, rotation, radial * distance));
            }

            return merged;
        }

        // Copies a mesh with each position and normal rotated, then offset.
        public static MeshData Transform(MeshData source, Quaternion rotation, Vector3 offset)
        {
            var mesh = new MeshData();
            for (int i = 0; i < source.Positions.Count; i++)
                mesh.AddVertex(Vector3.Transform(source.Positions[i], rotation) + offset,
                    Vector3.Transform(source.Normals[i], rotation), source.Uvs[i]);
            mesh.Indices.AddRange(source.Indices);
            return mesh;
        }

        public static MeshData Merge(params MeshData[] parts)
        {
            var merged = new MeshData();
            foreach (MeshData part in parts) merged.Append(part);
            return merged;
        }
    }
}
