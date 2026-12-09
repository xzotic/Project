using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PurgeFPS.World
{
    /// <summary>
    /// Builds flat-shaded, low-poly meshes (PSX style) out of boxes, roofs, cones and cylinders.
    /// Tiling materials get planar UVs in metres (Palette.Mat.tile metres per texture repeat),
    /// so walls built from several pieces line up. A transform stack places parts.
    /// </summary>
    public class MeshKit
    {
        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<Vector3> normals = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly List<Palette.Mat> order = new List<Palette.Mat>();
        readonly Dictionary<Palette.Mat, List<int>> tris = new Dictionary<Palette.Mat, List<int>>();
        readonly Stack<Matrix4x4> stack = new Stack<Matrix4x4>();
        Matrix4x4 m = Matrix4x4.identity;

        public bool IsEmpty => verts.Count == 0;

        // ---------------------------------------------------------------- transform stack

        public void Push(Vector3 pos, Quaternion rot, Vector3 scale)
        {
            stack.Push(m);
            m = m * Matrix4x4.TRS(pos, rot, scale);
        }

        public void Push(Vector3 pos, Quaternion rot) => Push(pos, rot, Vector3.one);
        public void Push(Vector3 pos) => Push(pos, Quaternion.identity, Vector3.one);
        public void Pop() => m = stack.Pop();

        Vector3 T(Vector3 p) => m.MultiplyPoint3x4(p);

        List<int> Tris(Palette.Mat mat)
        {
            if (!tris.TryGetValue(mat, out List<int> list))
            {
                list = new List<int>();
                tris[mat] = list;
                order.Add(mat);
            }

            return list;
        }

        static void PlanarAxes(Vector3 n, out Vector3 u, out Vector3 v)
        {
            u = Mathf.Abs(n.y) > 0.95f ? Vector3.right : Vector3.Cross(n, Vector3.up).normalized;
            v = Vector3.Cross(u, n);
        }

        // ---------------------------------------------------------------- primitives (local points)

        /// <summary>
        /// A quad a-b-c-d (bottom-left, bottom-right, top-right, top-left seen from the front).
        /// With 'outward' set, the winding is fixed so the face points that way.
        /// </summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Palette.Mat mat, Vector3? outward = null)
        {
            a = T(a); b = T(b); c = T(c); d = T(d);
            Vector3 n = Vector3.Cross(d - a, b - a).normalized;

            if (outward.HasValue)
            {
                Vector3 o = m.MultiplyVector(outward.Value);

                if (Vector3.Dot(n, o) < 0f)
                {
                    (b, d) = (d, b);
                    n = -n;
                }
            }

            PlanarAxes(n, out Vector3 ua, out Vector3 va);
            float k = 1f / Mathf.Max(0.01f, mat.tile);
            int i = verts.Count;

            foreach (Vector3 p in new[] { a, b, c, d })
            {
                verts.Add(p);
                normals.Add(n);
                uvs.Add(new Vector2(Vector3.Dot(p, ua) * k, Vector3.Dot(p, va) * k));
            }

            List<int> t = Tris(mat);
            t.Add(i); t.Add(i + 3); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 1);
        }

        /// <summary>A quad with its own 0..1 UVs (windows, doors, banners, clock faces).</summary>
        public void Card(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Palette.Mat mat, bool doubleSided = false)
        {
            a = T(a); b = T(b); c = T(c); d = T(d);
            Vector3 n = Vector3.Cross(d - a, b - a).normalized;
            AddCard(a, b, c, d, n, mat);

            if (doubleSided)
                AddCard(b, a, d, c, -n, mat, true);
        }

        void AddCard(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Palette.Mat mat, bool flipU = false)
        {
            int i = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(d);

            for (int k = 0; k < 4; k++)
                normals.Add(n);

            if (!flipU)
            {
                uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(1, 1)); uvs.Add(new Vector2(0, 1));
            }
            else
            {
                uvs.Add(new Vector2(1, 0)); uvs.Add(new Vector2(0, 0)); uvs.Add(new Vector2(0, 1)); uvs.Add(new Vector2(1, 1));
            }

            List<int> t = Tris(mat);
            t.Add(i); t.Add(i + 3); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 1);
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Palette.Mat mat, Vector3? outward = null)
        {
            a = T(a); b = T(b); c = T(c);
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;

            if (outward.HasValue && Vector3.Dot(n, m.MultiplyVector(outward.Value)) < 0f)
            {
                (b, c) = (c, b);
                n = -n;
            }

            PlanarAxes(n, out Vector3 ua, out Vector3 va);
            float k = 1f / Mathf.Max(0.01f, mat.tile);
            int i = verts.Count;

            foreach (Vector3 p in new[] { a, b, c })
            {
                verts.Add(p);
                normals.Add(n);
                uvs.Add(new Vector2(Vector3.Dot(p, ua) * k, Vector3.Dot(p, va) * k));
            }

            List<int> t = Tris(mat);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }

        // ---------------------------------------------------------------- shapes

        /// <summary>Axis-aligned box (in the current transform). top/bottom: null = same as sides; skip with the flags.</summary>
        public void Box(Vector3 center, Vector3 size, Palette.Mat side, Palette.Mat top = null, Palette.Mat bottom = null,
                        bool withTop = true, bool withBottom = false)
        {
            Vector3 h = size * 0.5f;
            Vector3 c = center;
            Vector3 P(float x, float y, float z) => c + new Vector3(x * h.x, y * h.y, z * h.z);

            Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), side);   // -z
            Quad(P(1, -1, 1), P(-1, -1, 1), P(-1, 1, 1), P(1, 1, 1), side);       // +z
            Quad(P(-1, -1, 1), P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), side);   // -x
            Quad(P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), side);       // +x

            if (withTop)
                Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), top ?? side);

            if (withBottom)
                Quad(P(-1, -1, 1), P(1, -1, 1), P(1, -1, -1), P(-1, -1, -1), bottom ?? side);
        }

        /// <summary>A box rotated and placed between two points (beams, braces, bones).</summary>
        public void Beam(Vector3 from, Vector3 to, float width, float height, Palette.Mat mat)
        {
            Vector3 dir = to - from;
            float len = dir.magnitude;

            if (len < 0.001f)
                return;

            Quaternion rot = Quaternion.LookRotation(dir / len, Mathf.Abs(Vector3.Dot(dir / len, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up);
            Push((from + to) * 0.5f, rot);
            Box(Vector3.zero, new Vector3(width, height, len), mat, withBottom: true);
            Pop();
        }

        /// <summary>Gable roof: ridge along local Z, eaves at y=0. Width is across X (without overhang).</summary>
        public void GableRoof(Vector3 baseCenter, float width, float length, float height, float overhang,
                              Palette.Mat roof, Palette.Mat gable, Palette.Mat underside = null)
        {
            float W = width * 0.5f + overhang, L = length * 0.5f + overhang, w = width * 0.5f, l = length * 0.5f;
            Vector3 b = baseCenter;
            float drop = overhang * height / Mathf.Max(0.01f, width * 0.5f);   // eaves continue the slope down

            Vector3 eL0 = b + new Vector3(-W, -drop, -L), eL1 = b + new Vector3(-W, -drop, L);
            Vector3 eR0 = b + new Vector3(W, -drop, -L), eR1 = b + new Vector3(W, -drop, L);
            Vector3 r0 = b + new Vector3(0, height, -L), r1 = b + new Vector3(0, height, L);

            Quad(eL1, eL0, r0, r1, roof, new Vector3(-height, width * 0.5f, 0));
            Quad(eR0, eR1, r1, r0, roof, new Vector3(height, width * 0.5f, 0));

            Palette.Mat under = underside ?? roof;
            Quad(eL1, eL0, r0, r1, under, new Vector3(height, -width * 0.5f, 0));
            Quad(eR0, eR1, r1, r0, under, new Vector3(-height, -width * 0.5f, 0));

            if (gable != null)
            {
                Tri(b + new Vector3(-w, 0, -l), b + new Vector3(0, height, -l), b + new Vector3(w, 0, -l), gable, Vector3.back);
                Tri(b + new Vector3(w, 0, l), b + new Vector3(0, height, l), b + new Vector3(-w, 0, l), gable, Vector3.forward);
            }
        }

        /// <summary>Single-slope roof from a high edge (at -X) to a low edge (+X), along Z.</summary>
        public void ShedRoof(Vector3 highEdgeCenter, float width, float length, float drop, Palette.Mat mat)
        {
            float l = length * 0.5f;
            Vector3 h0 = highEdgeCenter + new Vector3(0, 0, -l), h1 = highEdgeCenter + new Vector3(0, 0, l);
            Vector3 o0 = highEdgeCenter + new Vector3(width, -drop, -l), o1 = highEdgeCenter + new Vector3(width, -drop, l);
            Quad(h0, h1, o1, o0, mat, new Vector3(drop, width, 0));
            Quad(h0, h1, o1, o0, mat, new Vector3(-drop, -width, 0));
        }

        /// <summary>N-sided cone/pyramid with its base centred at 'baseCenter'.</summary>
        public void Cone(Vector3 baseCenter, float radius, float height, int sides, Palette.Mat mat, float rotation = 0f, bool cap = false)
        {
            Vector3 apex = baseCenter + Vector3.up * height;

            for (int i = 0; i < sides; i++)
            {
                float a0 = rotation + i * Mathf.PI * 2f / sides, a1 = rotation + (i + 1) * Mathf.PI * 2f / sides;
                Vector3 p0 = baseCenter + new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * radius;
                Vector3 p1 = baseCenter + new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * radius;
                Vector3 mid = (p0 + p1) * 0.5f - baseCenter;
                Tri(p0, apex, p1, mat, mid + Vector3.up * radius * 0.3f);

                if (cap)
                    Tri(p0, p1, baseCenter, mat, Vector3.down);
            }
        }

        /// <summary>N-sided cylinder (prism), base at 'baseCenter', optionally tapered.</summary>
        public void Cylinder(Vector3 baseCenter, float radius, float height, int sides, Palette.Mat mat,
                             bool capTop = true, bool capBottom = false, float topRadius = -1f, float rotation = 0f, Palette.Mat capMat = null)
        {
            float rt = topRadius < 0f ? radius : topRadius;
            Vector3 top = baseCenter + Vector3.up * height;

            for (int i = 0; i < sides; i++)
            {
                float a0 = rotation + i * Mathf.PI * 2f / sides, a1 = rotation + (i + 1) * Mathf.PI * 2f / sides;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                Vector3 b0 = baseCenter + d0 * radius, b1 = baseCenter + d1 * radius;
                Vector3 t0 = top + d0 * rt, t1 = top + d1 * rt;
                Quad(b0, b1, t1, t0, mat, d0 + d1);

                if (capTop) Tri(t0, t1, top, capMat ?? mat, Vector3.up);
                if (capBottom) Tri(b0, b1, baseCenter, capMat ?? mat, Vector3.down);
            }
        }

        /// <summary>A tapered cylinder between two points (tree limbs, poles, bones).</summary>
        public void Limb(Vector3 from, Vector3 to, float r0, float r1, int sides, Palette.Mat mat, bool capEnd = true)
        {
            Vector3 axis = to - from;
            float len = axis.magnitude;

            if (len < 0.001f)
                return;

            Vector3 dir = axis / len;
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
            Vector3 side2 = Vector3.Cross(dir, side);

            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                Vector3 d0 = side * Mathf.Cos(a0) + side2 * Mathf.Sin(a0);
                Vector3 d1 = side * Mathf.Cos(a1) + side2 * Mathf.Sin(a1);
                Quad(from + d0 * r0, from + d1 * r0, to + d1 * r1, to + d0 * r1, mat, d0 + d1);

                if (capEnd)
                    Tri(to + d0 * r1, to + d1 * r1, to + dir * r1 * 0.5f, mat, dir);
            }
        }

        /// <summary>Lumpy low-poly blob (rocks, skulls, flesh growths): a jittered UV sphere.</summary>
        public void Blob(Vector3 center, Vector3 size, int seed, Palette.Mat mat, float jitter = 0.25f, int lat = 4, int lon = 7)
        {
            var r = new System.Random(seed);
            var pts = new Vector3[lat + 1, lon];

            for (int y = 0; y <= lat; y++)
            {
                float phi = Mathf.PI * y / lat;

                for (int x = 0; x < lon; x++)
                {
                    float theta = Mathf.PI * 2f * x / lon;
                    float k = 1f + ((float)r.NextDouble() * 2f - 1f) * jitter;

                    if (y == 0 || y == lat)
                        k = 1f;

                    Vector3 p = new Vector3(Mathf.Sin(phi) * Mathf.Cos(theta), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(theta)) * k;
                    pts[y, x] = center + Vector3.Scale(p, size * 0.5f);
                }
            }

            for (int y = 0; y < lat; y++)
            {
                for (int x = 0; x < lon; x++)
                {
                    int x1 = (x + 1) % lon;
                    Vector3 a = pts[y + 1, x], b = pts[y + 1, x1], c = pts[y, x1], d = pts[y, x];
                    Vector3 o = (a + b + c + d) * 0.25f - center;

                    if (y == 0) Tri(a, b, d, mat, o);
                    else if (y == lat - 1) Tri(a, c, d, mat, o);
                    else
                    {
                        Tri(a, b, c, mat, o);
                        Tri(a, c, d, mat, o);
                    }
                }
            }
        }

        /// <summary>A prism from a 2D outline (x,z) extruded up by 'height'.</summary>
        public void Extrude(Vector2[] outline, float y0, float height, Palette.Mat side, Palette.Mat cap)
        {
            int n = outline.Length;
            Vector3 centre = Vector3.zero;

            foreach (Vector2 p in outline)
                centre += new Vector3(p.x, 0, p.y);

            centre /= n;

            for (int i = 0; i < n; i++)
            {
                Vector2 p0 = outline[i], p1 = outline[(i + 1) % n];
                Vector3 b0 = new Vector3(p0.x, y0, p0.y), b1 = new Vector3(p1.x, y0, p1.y);
                Vector3 mid = (b0 + b1) * 0.5f - new Vector3(centre.x, y0, centre.z);
                Quad(b0, b1, b1 + Vector3.up * height, b0 + Vector3.up * height, side, mid);
                Tri(b0 + Vector3.up * height, b1 + Vector3.up * height, new Vector3(centre.x, y0 + height, centre.z), cap, Vector3.up);
                Tri(b0, b1, new Vector3(centre.x, y0, centre.z), cap, Vector3.down);
            }
        }

        /// <summary>A flat grid plane (water), facing up.</summary>
        public void Plane(Vector3 center, float sizeX, float sizeZ, Palette.Mat mat)
        {
            float x = sizeX * 0.5f, z = sizeZ * 0.5f;
            Quad(center + new Vector3(-x, 0, -z), center + new Vector3(x, 0, -z), center + new Vector3(x, 0, z), center + new Vector3(-x, 0, z), mat, Vector3.up);
        }

        // ---------------------------------------------------------------- output

        public Mesh ToMesh(string name, out Material[] materials)
        {
            var mesh = new Mesh { name = name };

            if (verts.Count > 65000)
                mesh.indexFormat = IndexFormat.UInt32;

            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = order.Count;
            materials = new Material[order.Count];

            for (int i = 0; i < order.Count; i++)
            {
                mesh.SetTriangles(tris[order[i]], i);
                materials[i] = order[i].material;
            }

            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
