using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using M = PurgeFPS.World.Palette;
using Random = System.Random;

namespace PurgeFPS.World
{
    public enum CityStyle { Haven, Fallen, Drowned }

    /// <summary>A placeable building: its prefab and its footprint (x = frontage, z = depth).</summary>
    public class Building
    {
        public GameObject prefab;
        public float width;
        public float depth;
    }

    /// <summary>Deterministic random helper.</summary>
    public class Rng
    {
        readonly Random r;
        public Rng(int seed) { r = new Random(seed); }
        public float F(float a, float b) => a + (float)r.NextDouble() * (b - a);
        public int I(int a, int bExclusive) => r.Next(a, bExclusive);
        public bool Chance(float p) => r.NextDouble() < p;
        public T Pick<T>(IList<T> list) => list[r.Next(list.Count)];
        public float Sign() => r.NextDouble() < 0.5 ? -1f : 1f;
    }

    /// <summary>
    /// Builds every model of the Purge World as a prefab (mesh assets in PurgeWorld/Meshes,
    /// prefabs in PurgeWorld/Prefabs). All geometry is procedural, low-poly and flat-shaded.
    /// </summary>
    public static class WorldPrefabs
    {
        const string PrefabRoot = M.Root + "/Prefabs";
        const string MeshRoot = M.Root + "/Meshes";

        public enum Col { None, Mesh, Box, Convex }

        // ================================================================ saving

        public static GameObject Save(string category, string name, MeshKit kit, Col collider, Action<GameObject> extra = null, bool isStatic = true)
        {
            EnsureFolder(PrefabRoot + "/" + category);
            EnsureFolder(MeshRoot + "/" + category);

            Mesh fresh = kit.ToMesh(name, out Material[] mats);
            string meshPath = $"{MeshRoot}/{category}/{name}.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);

            if (mesh != null)
            {
                // Keep the asset (and its GUID): prefabs and scenes keep pointing at it.
                EditorUtility.CopySerialized(fresh, mesh);
                mesh.name = name;
                UnityEngine.Object.DestroyImmediate(fresh);
                EditorUtility.SetDirty(mesh);
            }
            else
            {
                mesh = fresh;
                AssetDatabase.CreateAsset(mesh, meshPath);
            }

            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats;

            switch (collider)
            {
                case Col.Mesh:
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                    break;
                case Col.Convex:
                    var mc = go.AddComponent<MeshCollider>();
                    mc.sharedMesh = mesh;
                    mc.convex = true;
                    break;
                case Col.Box:
                    var bc = go.AddComponent<BoxCollider>();
                    bc.center = mesh.bounds.center;
                    bc.size = mesh.bounds.size;
                    break;
            }

            if (isStatic)
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic);

            extra?.Invoke(go);

            string path = $"{PrefabRoot}/{category}/{name}.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            UnityEngine.Object.DestroyImmediate(go);
            return prefab;
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;

            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        static Light AddLight(GameObject go, string name, Vector3 pos, LightType type, Color color, float range, float intensity,
                              float flicker = 0.15f, float dropout = 0f, Quaternion? rot = null, float spotAngle = 40f)
        {
            var child = new GameObject(name);
            child.transform.SetParent(go.transform, false);
            child.transform.localPosition = pos;
            child.transform.localRotation = rot ?? Quaternion.identity;

            Light l = child.AddComponent<Light>();
            l.type = type;
            l.color = color;
            l.range = range;
            l.intensity = intensity;
            l.spotAngle = spotAngle;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;

            if (flicker > 0f || dropout > 0f)
            {
                var f = child.AddComponent<FlickerLight>();
                f.amount = flicker;
                f.dropoutChance = dropout;
            }

            return l;
        }

        // ================================================================ facade helpers

        /// <summary>A card on a wall face: bottom-centre 'p', facing 'normal', 'w' x 'h'.</summary>
        static void FaceCard(MeshKit k, Vector3 p, Vector3 normal, float w, float h, M.Mat mat, bool doubleSided = false)
        {
            Vector3 right = Vector3.Cross(normal, Vector3.up).normalized;
            Vector3 a = p + normal * 0.03f - right * w * 0.5f;
            Vector3 b = p + normal * 0.03f + right * w * 0.5f;
            k.Card(a, b, b + Vector3.up * h, a + Vector3.up * h, mat, doubleSided);
        }

        static M.Mat PickWindow(Rng r, float lit, float dark)
        {
            float v = r.F(0f, 1f);
            return v < lit ? M.WindowLit : v < lit + dark ? M.WindowDark : M.WindowBoarded;
        }

        static void Window(MeshKit k, Rng r, Vector3 p, Vector3 normal, float w, float h, float lit, float dark)
        {
            FaceCard(k, p, normal, w, h, PickWindow(r, lit, dark));

            // Stone sill and lintel.
            Vector3 right = Vector3.Cross(normal, Vector3.up).normalized;
            Vector3 sillSize = Abs(right * (w + 0.25f)) + Vector3.up * 0.12f + Abs(normal) * 0.2f;
            k.Box(p + normal * 0.1f - Vector3.up * 0.06f, sillSize, M.Ashlar, withBottom: true);
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        // ================================================================ houses

        /// <summary>A tall, narrow gothic townhouse. Front (+Z) faces the street.</summary>
        public static Building House(int seed, CityStyle style, bool ruined)
        {
            var r = new Rng(seed);
            var k = new MeshKit();

            float w = style == CityStyle.Drowned ? r.F(4.6f, 6.2f) : r.F(5.5f, 8f);
            float d = r.F(7f, 10f);
            int floors = style == CityStyle.Haven ? r.I(2, 5) : r.I(3, 6);
            const float fh = 3.2f;
            float jet = r.Chance(0.7f) ? 0.35f : 0f;

            M.Mat ground, upper, roof;
            float lit, dark;

            switch (style)
            {
                case CityStyle.Haven:
                    ground = M.Stone;
                    upper = r.Pick(new[] { M.Plaster, M.Siding, M.BrickDark, M.Stone });
                    roof = r.Pick(new[] { M.Slate, M.Slate, M.Shingle });
                    lit = 0.5f; dark = 0.35f;
                    break;
                case CityStyle.Fallen:
                    ground = ruined ? M.Charred : M.Stone;
                    upper = ruined ? r.Pick(new[] { M.Charred, M.PlanksRotten }) : r.Pick(new[] { M.Stone, M.Ashlar, M.Siding, M.BrickDark });
                    roof = r.Pick(new[] { M.SlateRed, M.Slate });
                    lit = ruined ? 0f : 0.05f; dark = 0.5f;
                    break;
                default:
                    ground = M.BrickDark;
                    upper = r.Pick(new[] { M.PlasterGreen, M.Plaster, M.Siding, M.BrickDark });
                    roof = r.Pick(new[] { M.Shingle, M.Slate });
                    lit = 0.25f; dark = 0.5f;
                    break;
            }

            // Plinth: runs 3 m into the ground so slopes never show a gap.
            k.Box(new Vector3(0, -1.2f, 0), new Vector3(w + 0.4f, 3.6f, d + 0.4f), M.Stone);

            float back = -d * 0.5f;
            float yTop = 0.6f + floors * fh;

            for (int f = 0; f < floors; f++)
            {
                float y0 = 0.6f + f * fh;
                float front = d * 0.5f + jet * f;
                float cz = (front + back) * 0.5f;
                M.Mat wall = f == 0 ? ground : upper;
                bool top = f == floors - 1;

                k.Box(new Vector3(0, y0 + fh * 0.5f, cz), new Vector3(w, fh, front - back), wall,
                      top: M.PlanksRotten, bottom: M.ParishWood, withTop: top && ruined, withBottom: f > 0 && jet > 0f);

                if (f > 0)
                    k.Box(new Vector3(0, y0, front + 0.05f), new Vector3(w + 0.3f, 0.22f, 0.4f), M.Ashlar, withBottom: true);

                // Front: door on the ground floor, windows elsewhere.
                int nf = w > 6.6f ? 3 : (style == CityStyle.Drowned && w < 5.2f ? 1 : 2);
                float winY = y0 + 0.75f;

                for (int i = 0; i < nf; i++)
                {
                    float x = (i - (nf - 1) * 0.5f) * (w / nf);

                    if (f == 0 && i == nf / 2)
                    {
                        FaceCard(k, new Vector3(x, y0 - 0.02f, front), Vector3.forward, 1.4f, 2.7f, M.Door);
                        continue;
                    }

                    Window(k, r, new Vector3(x, winY, front), Vector3.forward, 1f, 1.9f, lit, dark);
                }

                // Back and sides.
                for (int i = 0; i < Mathf.Max(1, nf - 1); i++)
                {
                    float x = (i - (Mathf.Max(1, nf - 1) - 1) * 0.5f) * (w / nf);
                    Window(k, r, new Vector3(x, winY, back), Vector3.back, 1f, 1.9f, lit * 0.6f, dark);
                }

                int ns = d > 8.5f ? 2 : 1;

                for (int i = 0; i < ns; i++)
                {
                    float z = Mathf.Lerp(back + 2f, front - 2f, ns == 1 ? 0.5f : i / (float)(ns - 1));
                    Window(k, r, new Vector3(w * 0.5f, winY, z), Vector3.right, 0.9f, 1.8f, lit * 0.6f, dark);
                    Window(k, r, new Vector3(-w * 0.5f, winY, z), Vector3.left, 0.9f, 1.8f, lit * 0.6f, dark);
                }

                // Iron balcony.
                if (f >= 1 && f <= 2 && !ruined && r.Chance(0.25f))
                {
                    float bw = w * 0.6f;
                    k.Box(new Vector3(0, y0 - 0.05f, front + 0.5f), new Vector3(bw, 0.15f, 1f), M.Stone, withBottom: true);
                    k.Box(new Vector3(0, y0 + 1f, front + 0.98f), new Vector3(bw, 0.06f, 0.06f), M.Iron);

                    for (float x = -bw * 0.5f; x <= bw * 0.5f + 0.01f; x += 0.22f)
                        k.Box(new Vector3(x, y0 + 0.5f, front + 0.98f), new Vector3(0.04f, 1f, 0.04f), M.Iron);
                }
            }

            float topFront = d * 0.5f + jet * (floors - 1);
            float length = topFront - back;
            float czTop = (topFront + back) * 0.5f;
            float rh = w * r.F(0.85f, 1.25f);

            if (!ruined)
            {
                k.GableRoof(new Vector3(0, yTop, czTop), w, length, rh, 0.35f, roof, upper, M.PlanksRotten);

                // Attic window in the street gable, iron finials on the ridge.
                if (rh > 2.6f)
                    Window(k, r, new Vector3(0, yTop + 0.35f, topFront), Vector3.forward, 0.8f, 1.4f, lit, dark);

                k.Cone(new Vector3(0, yTop + rh, topFront + 0.35f), 0.07f, 1.3f, 4, M.Iron);
                k.Cone(new Vector3(0, yTop + rh, back - 0.35f), 0.07f, 1.3f, 4, M.Iron);

                int chimneys = r.I(1, 3);

                for (int i = 0; i < chimneys; i++)
                {
                    float x = r.Sign() * r.F(0.12f, 0.3f) * w;
                    float z = r.F(back + 1f, topFront - 1f);
                    float roofY = yTop + rh * (1f - Mathf.Abs(x) / (w * 0.5f));
                    float hc = roofY - yTop + 1.8f;
                    k.Box(new Vector3(x, yTop - 0.5f + (hc + 0.5f) * 0.5f, z), new Vector3(0.7f, hc + 0.5f, 0.9f), M.BrickDark);
                    k.Cylinder(new Vector3(x, yTop + hc, z), 0.15f, 0.45f, 6, M.Iron);
                }
            }
            else
            {
                // Burnt out: a roof stump over the back, bare rafters over the front.
                float stub = length * 0.4f;
                k.GableRoof(new Vector3(0, yTop, back + stub * 0.5f), w, stub, rh, 0.3f, roof, upper, M.PlanksRotten);

                for (float z = back + stub + 0.6f; z < topFront; z += r.F(0.9f, 1.6f))
                {
                    if (r.Chance(0.3f))
                        continue;

                    float top01 = r.F(0.45f, 1f);
                    k.Beam(new Vector3(-w * 0.5f, yTop, z), new Vector3(-w * 0.5f * (1 - top01), yTop + rh * top01, z + r.F(-0.3f, 0.3f)), 0.16f, 0.16f, M.PlanksRotten);

                    if (r.Chance(0.6f))
                        k.Beam(new Vector3(w * 0.5f, yTop, z), new Vector3(w * 0.5f * (1 - top01), yTop + rh * top01, z), 0.16f, 0.16f, M.PlanksRotten);
                }
            }

            string name = $"House_{style}_{(ruined ? "Ruin_" : "")}{seed % 1000:000}";
            GameObject prefab = Save("Buildings", name, k, Col.Mesh);
            return new Building { prefab = prefab, width = w + 0.4f, depth = topFront - back + 0.4f };
        }

        // ================================================================ cathedrals & towers

        public enum CathedralKind { Haven, Grand, Chapel }

        /// <summary>Gothic cathedral. Facade (+Z) faces the plaza. Pivot at the nave centre.</summary>
        public static Building Cathedral(CathedralKind kind)
        {
            var r = new Rng(900 + (int)kind);
            var k = new MeshKit();
            float s = kind == CathedralKind.Grand ? 1.35f : kind == CathedralKind.Chapel ? 0.62f : 1f;

            float naveL = 44 * s, naveW = 14 * s, naveH = 20 * s, aisleW = 6 * s, aisleH = 10 * s;
            float towerW = 8 * s, towerH = naveH + 14 * s, spireH = 24 * s;
            float lit = kind == CathedralKind.Haven ? 0.75f : kind == CathedralKind.Chapel ? 0.4f : 0.03f;
            float dark = kind == CathedralKind.Grand ? 0.6f : 0.2f;
            M.Mat wall = M.Ashlar;
            M.Mat roof = kind == CathedralKind.Grand ? M.SlateRed : M.Slate;
            bool chapel = kind == CathedralKind.Chapel;

            k.Box(new Vector3(0, -1.5f, 0), new Vector3(naveW + 2 * aisleW + 6, 3.4f, naveL + 6), M.Stone);

            // Nave and roof.
            k.Box(new Vector3(0, naveH * 0.5f, 0), new Vector3(naveW, naveH, naveL), wall, withTop: false);
            k.GableRoof(new Vector3(0, naveH, 0), naveW, naveL, naveW * 0.8f, 0.4f, roof, wall, M.PlanksRotten);
            k.Cone(new Vector3(0, naveH + naveW * 0.8f, naveL * 0.5f), 0.12f, 2.5f * s, 4, M.Iron);

            // Aisles with shed roofs.
            for (int side = -1; side <= 1; side += 2)
            {
                float ax = side * (naveW * 0.5f + aisleW * 0.5f);
                k.Box(new Vector3(ax, aisleH * 0.5f, -2 * s), new Vector3(aisleW, aisleH, naveL - 4 * s), M.Stone, withTop: false);

                k.Push(new Vector3(side * naveW * 0.5f, aisleH + 3 * s, -2 * s), side < 0 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity);
                k.ShedRoof(Vector3.zero, aisleW + 0.5f, naveL - 4 * s, 3 * s + 0.3f, roof);
                k.Pop();
            }

            // Buttresses, flying buttresses and windows between them.
            float step = 6 * s;

            for (float z = -naveL * 0.5f + 5 * s; z < naveL * 0.5f - 7 * s; z += step)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    float outer = side * (naveW * 0.5f + aisleW + 0.7f * s);
                    float bh = aisleH + 5 * s;
                    k.Box(new Vector3(outer, bh * 0.5f - 1.5f, z), new Vector3(1.4f * s, bh + 3f, 1.6f * s), M.Stone);
                    k.Cone(new Vector3(outer, bh, z), 0.65f * s, 3.2f * s, 4, M.Stone, Mathf.PI * 0.25f);
                    k.Beam(new Vector3(outer - side * 0.5f * s, aisleH + 4 * s, z), new Vector3(side * (naveW * 0.5f + 0.3f), naveH - 3 * s, z), 0.7f * s, 0.9f * s, M.Stone);

                    float wz = z + step * 0.5f;

                    if (wz < naveL * 0.5f - 7 * s)
                    {
                        Window(k, r, new Vector3(side * (naveW * 0.5f + aisleW), 2.2f * s, wz), new Vector3(side, 0, 0), 2f * s, 5.5f * s, lit, dark);
                        Window(k, r, new Vector3(side * naveW * 0.5f, aisleH + 3.6f * s, wz), new Vector3(side, 0, 0), 1.8f * s, naveH - aisleH - 5.2f * s, lit, dark);
                    }
                }
            }

            // Facade towers and spires.
            float front = naveL * 0.5f;

            if (!chapel)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    float tx = side * (naveW * 0.5f + towerW * 0.5f - 0.5f * s);
                    float tz = front - towerW * 0.5f + 1.2f * s;
                    bool broken = kind == CathedralKind.Grand && side > 0;
                    float th = broken ? towerH * 0.72f : towerH;

                    k.Box(new Vector3(tx, th * 0.5f - 1.5f, tz), new Vector3(towerW, th + 3f, towerW), M.Stone);

                    for (float y = 10 * s; y < th - 3 * s; y += 9 * s)
                        k.Box(new Vector3(tx, y, tz), new Vector3(towerW + 0.4f, 0.4f * s, towerW + 0.4f), M.Ashlar, withBottom: true);

                    Window(k, r, new Vector3(tx, th - 9 * s, tz + towerW * 0.5f), Vector3.forward, 1.6f * s, 6 * s, lit * 0.5f, dark + 0.3f);
                    Window(k, r, new Vector3(tx + side * towerW * 0.5f, th - 9 * s, tz), new Vector3(side, 0, 0), 1.6f * s, 6 * s, lit * 0.5f, dark + 0.3f);

                    if (broken)
                    {
                        // Shattered top: jagged blocks where the spire was.
                        for (int i = 0; i < 7; i++)
                        {
                            float bx = tx + r.F(-towerW * 0.4f, towerW * 0.4f), bz = tz + r.F(-towerW * 0.4f, towerW * 0.4f);
                            float bh = r.F(1.5f, 5f) * s;
                            k.Box(new Vector3(bx, th + bh * 0.5f, bz), new Vector3(r.F(1.2f, 3f) * s, bh, r.F(1.2f, 3f) * s), M.Charred);
                        }
                        continue;
                    }

                    k.Cone(new Vector3(tx, th, tz), towerW * 0.62f, spireH, 4, roof, Mathf.PI * 0.25f);
                    k.Cone(new Vector3(tx, th + spireH, tz), 0.1f, 2.5f * s, 4, M.Iron);

                    for (int cx = -1; cx <= 1; cx += 2)
                        for (int cz = -1; cz <= 1; cz += 2)
                            k.Cone(new Vector3(tx + cx * towerW * 0.5f, th, tz + cz * towerW * 0.5f), 0.55f * s, 4.5f * s, 4, M.Stone, Mathf.PI * 0.25f);
                }
            }
            else
            {
                float tw = 6.5f * s * 1.6f;
                float tz = front + tw * 0.5f - 1f;
                float th = towerH * 1.15f;
                k.Box(new Vector3(0, th * 0.5f - 1.5f, tz), new Vector3(tw, th + 3f, tw), M.Stone);
                k.Cone(new Vector3(0, th, tz), tw * 0.65f, spireH * 1.2f, 4, roof, Mathf.PI * 0.25f);
                Window(k, r, new Vector3(0, th - 7f, tz + tw * 0.5f), Vector3.forward, 1.6f, 4.5f, lit, dark);
                front = tz + tw * 0.5f;
            }

            // Doors, rose window, steps.
            float doorW = chapel ? 2.2f : 5f * s, doorH = chapel ? 4f : 9f * s;
            FaceCard(k, new Vector3(0, 0.3f, front), Vector3.forward, doorW, doorH, M.Door);

            if (!chapel)
                FaceCard(k, new Vector3(0, 11f * s, front), Vector3.forward, 6.5f * s, 7f * s, kind == CathedralKind.Grand ? M.WindowDark : M.WindowLit);

            k.Box(new Vector3(0, -0.6f, front + 3f), new Vector3(doorW + 6f, 1.8f, 6f), M.Ashlar, top: M.Flagstone);

            // Apse.
            k.Cylinder(new Vector3(0, -1.5f, -naveL * 0.5f), naveW * 0.5f, naveH * 0.8f + 1.5f, 8, wall, capTop: false, rotation: Mathf.PI / 8f);
            k.Cone(new Vector3(0, naveH * 0.8f, -naveL * 0.5f), naveW * 0.5f + 0.4f, naveW * 0.55f, 8, roof, Mathf.PI / 8f);

            string name = $"Cathedral_{kind}";
            GameObject prefab = Save("Landmarks", name, k, Col.Mesh, go =>
            {
                if (kind != CathedralKind.Grand)
                    AddLight(go, "Door Light", new Vector3(0, 3f * s, front + 2.5f), LightType.Point, new Color(1f, 0.7f, 0.4f), 14f * s, 2.5f);
            });

            return new Building { prefab = prefab, width = naveW + 2 * aisleW + 6, depth = front + naveL * 0.5f + naveW * 0.5f + 6 };
        }

        public static GameObject ClockTower()
        {
            var k = new MeshKit();
            var r = new Rng(77);
            const float w = 7f, h = 30f;

            k.Box(new Vector3(0, h * 0.5f - 1.5f, 0), new Vector3(w, h + 3f, w), M.Stone);

            for (float y = 8f; y < h; y += 8f)
                k.Box(new Vector3(0, y, 0), new Vector3(w + 0.5f, 0.45f, w + 0.5f), M.Ashlar, withBottom: true);

            foreach (Vector3 n in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            {
                FaceCard(k, n * w * 0.5f + Vector3.up * 21.5f, n, 4.6f, 4.6f, M.Clock);
                Window(k, r, n * w * 0.5f + Vector3.up * 12f, n, 1.2f, 4f, 0.6f, 0.3f);
            }

            FaceCard(k, Vector3.forward * w * 0.5f, Vector3.forward, 1.6f, 3f, M.Door);
            k.Cone(new Vector3(0, h, 0), w * 0.68f, 15f, 4, M.Slate, Mathf.PI * 0.25f);
            k.Cone(new Vector3(0, h + 15f, 0), 0.1f, 3f, 4, M.Iron);

            for (int cx = -1; cx <= 1; cx += 2)
                for (int cz = -1; cz <= 1; cz += 2)
                    k.Cone(new Vector3(cx * w * 0.5f, h, cz * w * 0.5f), 0.5f, 5f, 4, M.Stone, Mathf.PI * 0.25f);

            return Save("Landmarks", "ClockTower", k, Col.Mesh);
        }

        // ================================================================ walls

        public static GameObject WallSegment(bool broken)
        {
            var k = new MeshKit();
            var r = new Rng(broken ? 31 : 30);
            const float len = 16f, h = 10f, t = 3f;

            if (!broken)
            {
                k.Box(new Vector3(0, (h - 3f) * 0.5f, 0), new Vector3(len, h + 3f, t), M.Stone);

                for (float x = -len * 0.5f + 1f; x < len * 0.5f; x += 2f)
                {
                    k.Box(new Vector3(x, h + 0.6f, t * 0.5f - 0.3f), new Vector3(1f, 1.2f, 0.6f), M.Stone);
                    k.Box(new Vector3(x, h + 0.6f, -t * 0.5f + 0.3f), new Vector3(1f, 1.2f, 0.6f), M.Stone);
                }

                FaceCard(k, new Vector3(-4f, 5f, t * 0.5f), Vector3.forward, 0.35f, 1.6f, M.SlitDark);
                FaceCard(k, new Vector3(4f, 5f, t * 0.5f), Vector3.forward, 0.35f, 1.6f, M.SlitDark);
            }
            else
            {
                // Breached: two jagged stumps and a rubble slope.
                for (int side = -1; side <= 1; side += 2)
                {
                    float sh = r.F(4f, 9f);
                    k.Box(new Vector3(side * 5.5f, (sh - 3f) * 0.5f, 0), new Vector3(5f, sh + 3f, t), M.Stone);
                    k.Box(new Vector3(side * 3.6f, (sh * 0.6f - 3f) * 0.5f, 0), new Vector3(1.6f, sh * 0.6f + 3f, t * 0.9f), M.Stone);
                }

                for (int i = 0; i < 14; i++)
                {
                    Vector3 p = new Vector3(r.F(-4f, 4f), r.F(0f, 0.8f), r.F(-3f, 3f));
                    k.Push(p, Quaternion.Euler(r.F(-30, 30), r.F(0, 360), r.F(-30, 30)));
                    k.Box(Vector3.zero, new Vector3(r.F(0.6f, 1.6f), r.F(0.4f, 0.9f), r.F(0.5f, 1.2f)), M.Stone, withBottom: true);
                    k.Pop();
                }
            }

            return Save("Walls", broken ? "Wall_Breached" : "Wall_Segment", k, Col.Mesh);
        }

        public static GameObject WallTower()
        {
            var k = new MeshKit();
            k.Cylinder(new Vector3(0, -3f, 0), 4.5f, 17f, 8, M.Stone, rotation: Mathf.PI / 8f);
            k.Box(new Vector3(0, 13.8f, 0), new Vector3(9.6f, 0.5f, 9.6f), M.Ashlar, withBottom: true);
            k.Cone(new Vector3(0, 14f, 0), 5.4f, 8f, 8, M.Slate, Mathf.PI / 8f, cap: true);
            k.Cone(new Vector3(0, 22f, 0), 0.08f, 2f, 4, M.Iron);

            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f + Mathf.PI * 0.25f;
                Vector3 n = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                FaceCard(k, n * 4.2f + Vector3.up * 7f, n, 0.4f, 1.8f, M.SlitDark);
            }

            return Save("Walls", "Wall_Tower", k, Col.Mesh);
        }

        /// <summary>Gatehouse: 6 m wide opening along local X. Outside is +Z.</summary>
        public static GameObject Gatehouse()
        {
            var k = new MeshKit();

            for (int side = -1; side <= 1; side += 2)
            {
                k.Box(new Vector3(side * 6f, 6.5f, 0), new Vector3(6f, 19f, 9f), M.Stone);
                k.GableRoof(new Vector3(side * 6f, 16f, 0), 6f, 9f, 5f, 0.3f, M.Slate, M.Stone, M.PlanksRotten);
                FaceCard(k, new Vector3(side * 6f, 7f, 4.5f), Vector3.forward, 2.2f, 5f, M.Banner);
                FaceCard(k, new Vector3(side * 6f, 9.5f, -4.5f), Vector3.back, 0.4f, 1.8f, M.SlitDark);
            }

            k.Box(new Vector3(0, 11.5f, 0), new Vector3(6.2f, 9f, 9f), M.Stone, withBottom: true);

            // Raised portcullis teeth.
            for (float x = -2.75f; x <= 2.76f; x += 0.5f)
                k.Box(new Vector3(x, 6.6f, 2.5f), new Vector3(0.12f, 1.4f, 0.12f), M.Iron);

            k.Box(new Vector3(0, 7.1f, 2.5f), new Vector3(6f, 0.2f, 0.15f), M.Iron);

            return Save("Walls", "Gatehouse", k, Col.Mesh, go =>
            {
                AddLight(go, "Gate Torch L", new Vector3(-3.6f, 5f, 5.2f), LightType.Point, new Color(1f, 0.6f, 0.3f), 10f, 2.5f, 0.3f);
                AddLight(go, "Gate Torch R", new Vector3(3.6f, 5f, 5.2f), LightType.Point, new Color(1f, 0.6f, 0.3f), 10f, 2.5f, 0.3f);
            });
        }

        // ================================================================ street props

        public static GameObject LampPost(bool lit)
        {
            var k = new MeshKit();
            k.Box(new Vector3(0, 0.25f, 0), new Vector3(0.45f, 0.5f, 0.45f), M.Stone);
            k.Cylinder(new Vector3(0, 0.5f, 0), 0.08f, 3.6f, 6, M.Iron, topRadius: 0.06f);
            k.Box(new Vector3(0, 4.1f, 0.25f), new Vector3(0.08f, 0.08f, 0.6f), M.Iron, withBottom: true);

            // Lantern.
            Vector3 c = new Vector3(0, 3.65f, 0.5f);
            k.Box(c + Vector3.up * 0.32f, new Vector3(0.42f, 0.06f, 0.42f), M.Iron, withBottom: true);
            k.Cone(c + Vector3.up * 0.35f, 0.3f, 0.3f, 4, M.Iron, Mathf.PI * 0.25f);
            k.Box(c - Vector3.up * 0.3f, new Vector3(0.34f, 0.05f, 0.34f), M.Iron, withBottom: true);
            M.Mat glass = lit ? M.LampGlass : M.LampDead;

            foreach (Vector3 n in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
                FaceCard(k, c + n * 0.15f - Vector3.up * 0.28f, n, 0.3f, 0.58f, glass);

            return Save("Props", lit ? "LampPost_Lit" : "LampPost_Dead", k, Col.Box, go =>
            {
                if (lit)
                    AddLight(go, "Lamp", c, LightType.Point, new Color(1f, 0.72f, 0.42f), 11f, 2.2f, 0.12f, 0.02f);
            });
        }

        public static GameObject IronFence()
        {
            var k = new MeshKit();
            const float len = 4f;
            k.Box(new Vector3(0, 0.2f, 0), new Vector3(len, 0.4f, 0.35f), M.Stone);
            k.Box(new Vector3(0, 0.75f, 0), new Vector3(len, 0.06f, 0.06f), M.Iron, withBottom: true);
            k.Box(new Vector3(0, 1.9f, 0), new Vector3(len, 0.06f, 0.06f), M.Iron, withBottom: true);

            for (float x = -len * 0.5f + 0.1f; x < len * 0.5f; x += 0.2f)
            {
                k.Box(new Vector3(x, 1.25f, 0), new Vector3(0.04f, 1.7f, 0.04f), M.Iron);
                k.Cone(new Vector3(x, 2.1f, 0), 0.05f, 0.18f, 4, M.Iron);
            }

            k.Box(new Vector3(len * 0.5f, 1.1f, 0), new Vector3(0.35f, 2.2f, 0.35f), M.Stone);
            k.Cone(new Vector3(len * 0.5f, 2.2f, 0), 0.28f, 0.4f, 4, M.Stone, Mathf.PI * 0.25f);
            return Save("Props", "IronFence", k, Col.Box);
        }

        public static GameObject Tombstone(int variant)
        {
            var k = new MeshKit();
            M.Mat stone = variant % 2 == 0 ? M.Ashlar : M.Stone;

            switch (variant)
            {
                case 0:   // slab with a pointed top
                    k.Box(new Vector3(0, 0.35f, 0), new Vector3(0.7f, 1.1f, 0.18f), stone);
                    k.Tri(new Vector3(-0.35f, 0.9f, 0.09f), new Vector3(0, 1.15f, 0.09f), new Vector3(0.35f, 0.9f, 0.09f), stone, Vector3.forward);
                    k.Tri(new Vector3(0.35f, 0.9f, -0.09f), new Vector3(0, 1.15f, -0.09f), new Vector3(-0.35f, 0.9f, -0.09f), stone, Vector3.back);
                    k.Quad(new Vector3(-0.35f, 0.9f, -0.09f), new Vector3(-0.35f, 0.9f, 0.09f), new Vector3(0, 1.15f, 0.09f), new Vector3(0, 1.15f, -0.09f), stone, new Vector3(-1, 1, 0));
                    k.Quad(new Vector3(0.35f, 0.9f, 0.09f), new Vector3(0.35f, 0.9f, -0.09f), new Vector3(0, 1.15f, -0.09f), new Vector3(0, 1.15f, 0.09f), stone, new Vector3(1, 1, 0));
                    break;
                case 1:   // cross
                    k.Box(new Vector3(0, 0.6f, 0), new Vector3(0.16f, 1.8f, 0.16f), stone);
                    k.Box(new Vector3(0, 1.05f, 0), new Vector3(0.75f, 0.16f, 0.16f), stone, withBottom: true);
                    k.Box(new Vector3(0, -0.1f, 0), new Vector3(0.5f, 0.4f, 0.5f), stone);
                    break;
                case 2:   // obelisk
                    k.Box(new Vector3(0, 0.1f, 0), new Vector3(0.7f, 0.6f, 0.7f), stone);
                    k.Cylinder(new Vector3(0, 0.4f, 0), 0.32f, 1.9f, 4, stone, capTop: false, topRadius: 0.2f, rotation: Mathf.PI * 0.25f);
                    k.Cone(new Vector3(0, 2.3f, 0), 0.2f, 0.4f, 4, stone, Mathf.PI * 0.25f);
                    break;
                default:  // low rounded headstone
                    k.Box(new Vector3(0, 0.25f, 0), new Vector3(0.6f, 0.8f, 0.2f), stone);
                    k.Push(new Vector3(0, 0.65f, 0), Quaternion.Euler(0, 0, 90));
                    k.Cylinder(new Vector3(0, -0.3f, 0), 0.1f, 0.6f, 6, stone, capTop: false);
                    k.Pop();
                    break;
            }

            return Save("Graveyard", $"Tombstone_{variant}", k, Col.Box);
        }

        public static GameObject Coffin(bool open)
        {
            var k = new MeshKit();
            var outline = new[] { new Vector2(-0.25f, -1f), new Vector2(0.25f, -1f), new Vector2(0.35f, 0.45f), new Vector2(0.28f, 1f), new Vector2(-0.28f, 1f), new Vector2(-0.35f, 0.45f) };
            k.Extrude(outline, 0f, 0.5f, M.PlanksRotten, open ? M.SlitDark : M.PlanksRotten);

            if (open)
            {
                k.Push(new Vector3(0.55f, 0.05f, 0.1f), Quaternion.Euler(0, 15, 8));
                k.Extrude(outline, 0f, 0.08f, M.PlanksRotten, M.PlanksRotten);
                k.Pop();
            }

            return Save("Graveyard", open ? "Coffin_Open" : "Coffin", k, Col.Box);
        }

        public static GameObject Statue()
        {
            var k = new MeshKit();
            k.Box(new Vector3(0, 0.2f, 0), new Vector3(2.4f, 2.4f, 2.4f), M.Stone);
            k.Box(new Vector3(0, 1.65f, 0), new Vector3(2.8f, 0.5f, 2.8f), M.Ashlar, withBottom: true);
            k.Cylinder(new Vector3(0, 1.9f, 0), 0.9f, 2.8f, 8, M.Ashlar, topRadius: 0.45f);              // robe
            k.Cone(new Vector3(0, 4.55f, 0), 0.55f, 1.2f, 6, M.Ashlar);                                    // hood
            k.Blob(new Vector3(0, 4.7f, 0.12f), new Vector3(0.45f, 0.55f, 0.45f), 5, M.SlitDark, 0.1f);    // shadowed face
            k.Beam(new Vector3(-0.5f, 4.2f, 0.2f), new Vector3(0f, 3.4f, 0.7f), 0.25f, 0.25f, M.Ashlar);   // arms
            k.Beam(new Vector3(0.5f, 4.2f, 0.2f), new Vector3(0f, 3.4f, 0.7f), 0.25f, 0.25f, M.Ashlar);
            k.Box(new Vector3(0, 2.8f, 0.8f), new Vector3(0.12f, 2.6f, 0.06f), M.Iron);                   // planted blade
            k.Box(new Vector3(0, 3.9f, 0.8f), new Vector3(0.6f, 0.1f, 0.1f), M.Iron);
            return Save("Landmarks", "Statue_Saint", k, Col.Box);
        }

        public static GameObject Well()
        {
            var k = new MeshKit();
            k.Cylinder(new Vector3(0, -0.5f, 0), 1.2f, 1.4f, 8, M.Stone, capTop: false);
            k.Cylinder(new Vector3(0, -0.5f, 0), 1.0f, 1.39f, 8, M.SlitDark, capTop: false);
            k.Plane(new Vector3(0, 0.2f, 0), 2f, 2f, M.SlitDark);
            k.Box(new Vector3(-1.1f, 1.4f, 0), new Vector3(0.18f, 2.8f, 0.18f), M.PlanksRotten);
            k.Box(new Vector3(1.1f, 1.4f, 0), new Vector3(0.18f, 2.8f, 0.18f), M.PlanksRotten);
            k.Push(new Vector3(0, 2.8f, 0), Quaternion.Euler(0, 90, 0));
            k.GableRoof(Vector3.zero, 2.6f, 2.6f, 1.1f, 0.2f, M.Shingle, M.PlanksRotten);
            k.Pop();
            k.Beam(new Vector3(-1.1f, 2.2f, 0), new Vector3(1.1f, 2.2f, 0), 0.12f, 0.12f, M.PlanksRotten);
            return Save("Props", "Well", k, Col.Box);
        }

        public static GameObject Cart()
        {
            var k = new MeshKit();
            k.Push(Vector3.zero, Quaternion.Euler(0, 0, 9));
            k.Box(new Vector3(0, 1f, 0), new Vector3(1.8f, 0.15f, 3.4f), M.PlanksRotten, withBottom: true);
            k.Box(new Vector3(-0.85f, 1.35f, 0), new Vector3(0.1f, 0.6f, 3.4f), M.PlanksRotten);
            k.Box(new Vector3(0.85f, 1.35f, 0), new Vector3(0.1f, 0.6f, 3.4f), M.PlanksRotten);
            k.Box(new Vector3(0, 1.35f, -1.65f), new Vector3(1.8f, 0.6f, 0.1f), M.PlanksRotten);
            k.Beam(new Vector3(-0.4f, 0.9f, 1.7f), new Vector3(-0.5f, 0.2f, 3.6f), 0.12f, 0.12f, M.PlanksRotten);
            k.Beam(new Vector3(0.4f, 0.9f, 1.7f), new Vector3(0.5f, 0.2f, 3.6f), 0.12f, 0.12f, M.PlanksRotten);
            k.Push(new Vector3(-1f, 0.6f, -0.8f), Quaternion.Euler(0, 0, 90));
            k.Cylinder(Vector3.zero, 0.6f, 0.15f, 10, M.PlanksRotten, capBottom: true);
            k.Pop();
            k.Pop();

            // The other wheel has come off.
            k.Push(new Vector3(1.6f, 0.08f, 0.9f), Quaternion.Euler(0, 30, 0));
            k.Cylinder(Vector3.zero, 0.6f, 0.15f, 10, M.PlanksRotten, capBottom: true);
            k.Pop();

            for (int i = 0; i < 3; i++)
                k.Box(new Vector3(0.2f * i - 0.2f, 1.45f + i * 0.02f, 0.6f - i * 0.9f), new Vector3(0.7f, 0.5f, 0.7f), M.Planks, withBottom: true);

            return Save("Props", "Cart_Wreck", k, Col.Box);
        }

        public static GameObject Crate()
        {
            var k = new MeshKit();
            k.Box(new Vector3(0, 0.5f, 0), Vector3.one, M.Planks, withBottom: true);
            return Save("Props", "Crate", k, Col.Box);
        }

        public static GameObject Barrel()
        {
            var k = new MeshKit();
            k.Cylinder(Vector3.zero, 0.38f, 0.55f, 10, M.Planks, capTop: false, topRadius: 0.43f);
            k.Cylinder(new Vector3(0, 0.55f, 0), 0.43f, 0.55f, 10, M.Planks, topRadius: 0.38f, capMat: M.PlanksRotten);

            foreach (float y in new[] { 0.12f, 0.98f })
                k.Cylinder(new Vector3(0, y, 0), 0.4f + (y > 0.5f ? 0.005f : 0f), 0.06f, 10, M.Iron, capTop: false);

            return Save("Props", "Barrel", k, Col.Box);
        }

        public static GameObject Barricade()
        {
            var k = new MeshKit();
            var r = new Rng(55);
            k.Beam(new Vector3(-2f, 0, 0), new Vector3(1.5f, 1.8f, 0.2f), 0.25f, 0.25f, M.PlanksRotten);
            k.Beam(new Vector3(2f, 0, -0.2f), new Vector3(-1.4f, 1.7f, 0), 0.25f, 0.25f, M.PlanksRotten);

            for (int i = 0; i < 6; i++)
                k.Beam(new Vector3(-2.2f, 0.3f + i * 0.3f, r.F(-0.2f, 0.2f)), new Vector3(2.2f, 0.3f + i * 0.3f + r.F(-0.3f, 0.3f), r.F(-0.2f, 0.2f)), 0.12f, 0.25f, M.Planks);

            k.Box(new Vector3(1.4f, 0.5f, 0.9f), Vector3.one, M.Planks, withBottom: true);
            k.Push(new Vector3(-1.5f, 0.5f, 0.8f), Quaternion.Euler(0, 25, 0));
            k.Box(Vector3.zero, Vector3.one, M.Planks, withBottom: true);
            k.Pop();
            return Save("Props", "Barricade", k, Col.Box);
        }

        public static GameObject Pyre(bool corpse)
        {
            var k = new MeshKit();
            var r = new Rng(corpse ? 61 : 60);

            for (int i = 0; i < 9; i++)
            {
                float a = i * Mathf.PI * 2f / 9f;
                Vector3 b = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 1.2f;
                k.Limb(b, new Vector3(0, 1.6f, 0) + b * 0.15f, 0.12f, 0.08f, 5, M.Bark);
            }

            k.Cylinder(new Vector3(0, 0.02f, 0), 1.5f, 0.15f, 8, M.Embers);

            if (corpse)
            {
                for (int i = 0; i < 5; i++)
                    k.Beam(new Vector3(r.F(-1f, 1f), 1f + i * 0.12f, r.F(-1f, 1f)), new Vector3(r.F(-1f, 1f), 1.1f + i * 0.12f, r.F(-1f, 1f)), 0.25f, 0.2f, M.Charred);

                k.Blob(new Vector3(0.3f, 1.5f, 0.2f), new Vector3(0.35f, 0.4f, 0.4f), 3, M.Bone, 0.15f);
            }

            return Save("Props", corpse ? "Pyre_Corpses" : "Bonfire", k, Col.None, go =>
            {
                Light l = AddLight(go, "Fire", new Vector3(0, 1.4f, 0), LightType.Point, new Color(1f, 0.5f, 0.2f), 16f, 4f, 0.4f);
                l.GetComponent<FlickerLight>().speed = 9f;
                go.AddComponent<CapsuleCollider>().radius = 1.2f;
            });
        }

        public static GameObject Gibbet()
        {
            var k = new MeshKit();
            k.Box(new Vector3(0, 2.5f, 0), new Vector3(0.3f, 5f + 1f, 0.3f), M.PlanksRotten);
            k.Box(new Vector3(0, 5.2f, 0.9f), new Vector3(0.25f, 0.25f, 2.1f), M.PlanksRotten, withBottom: true);
            k.Beam(new Vector3(0, 4.3f, 0), new Vector3(0, 5.1f, 0.8f), 0.15f, 0.15f, M.PlanksRotten);
            k.Box(new Vector3(0, 4.8f, 1.7f), new Vector3(0.04f, 0.8f, 0.04f), M.Iron);

            // Cage.
            Vector3 c = new Vector3(0, 2.6f, 1.7f);

            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                Vector3 off = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 0.45f;
                k.Beam(c + off, c + off * 0.6f + Vector3.up * 1.8f, 0.04f, 0.04f, M.Iron);
            }

            k.Cylinder(c, 0.47f, 0.06f, 8, M.Iron, capTop: false);
            k.Cylinder(c + Vector3.up * 1.8f, 0.3f, 0.06f, 8, M.Iron);
            k.Blob(c + new Vector3(0, 0.25f, 0), new Vector3(0.6f, 0.35f, 0.5f), 9, M.Bone, 0.3f);
            k.Blob(c + new Vector3(0.1f, 0.6f, 0), new Vector3(0.22f, 0.26f, 0.24f), 10, M.Bone, 0.12f);
            return Save("Props", "Gibbet", k, Col.Box);
        }

        // ================================================================ the Corps

        public static GameObject SandbagWall()
        {
            var k = new MeshKit();
            k.Box(new Vector3(0, 0.45f, 0), new Vector3(4f, 0.9f, 1f), M.Sandbags);
            k.Box(new Vector3(0, 1.1f, 0), new Vector3(3.7f, 0.4f, 0.8f), M.Sandbags);
            return Save("Corps", "SandbagWall", k, Col.Box);
        }

        public static GameObject Tent()
        {
            var k = new MeshKit();
            k.GableRoof(new Vector3(0, 0, 0), 4f, 5f, 2.6f, 0.15f, M.Canvas, null);
            k.Tri(new Vector3(-2f, 0, -2.5f), new Vector3(0, 2.6f, -2.5f), new Vector3(2f, 0, -2.5f), M.Canvas, Vector3.back);
            k.Card(new Vector3(0.6f, 0, 2.52f), new Vector3(-0.6f, 0, 2.52f), new Vector3(-0.25f, 1.9f, 2.52f), new Vector3(0.25f, 1.9f, 2.52f), M.SlitDark);
            k.Tri(new Vector3(0.25f, 1.9f, 2.5f), new Vector3(0, 2.6f, 2.5f), new Vector3(-0.25f, 1.9f, 2.5f), M.Canvas, Vector3.forward);
            k.Tri(new Vector3(2f, 0, 2.5f), new Vector3(0, 2.6f, 2.5f), new Vector3(0.6f, 0, 2.5f), M.Canvas, Vector3.forward);
            k.Tri(new Vector3(-0.6f, 0, 2.5f), new Vector3(0, 2.6f, 2.5f), new Vector3(-2f, 0, 2.5f), M.Canvas, Vector3.forward);
            k.Box(new Vector3(0, 1.3f, 2.6f), new Vector3(0.08f, 2.6f, 0.08f), M.PlanksRotten);
            return Save("Corps", "Tent", k, Col.Box);
        }

        public static GameObject Watchtower()
        {
            var k = new MeshKit();
            const float h = 7f, w = 4f;

            for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                    k.Box(new Vector3(x * w * 0.45f, h * 0.5f, z * w * 0.45f), new Vector3(0.3f, h + 1f, 0.3f), M.PlanksRotten);

            for (int side = 0; side < 4; side++)
            {
                k.Push(Vector3.zero, Quaternion.Euler(0, side * 90, 0));
                k.Beam(new Vector3(-w * 0.45f, 0.5f, w * 0.45f), new Vector3(w * 0.45f, h - 0.5f, w * 0.45f), 0.15f, 0.15f, M.PlanksRotten);
                k.Box(new Vector3(0, h + 0.6f, w * 0.5f), new Vector3(w, 1.1f, 0.1f), M.Corrugated);
                k.Pop();
            }

            k.Box(new Vector3(0, h, 0), new Vector3(w + 0.4f, 0.25f, w + 0.4f), M.Planks, withBottom: true);
            k.Cone(new Vector3(0, h + 2.6f, 0), w * 0.78f, 1.4f, 4, M.Corrugated, Mathf.PI * 0.25f, cap: true);

            for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                    k.Box(new Vector3(x * w * 0.45f, h + 1.4f, z * w * 0.45f), new Vector3(0.15f, 2.4f, 0.15f), M.PlanksRotten);

            // Ladder.
            k.Box(new Vector3(-0.3f, h * 0.5f, -w * 0.5f - 0.3f), new Vector3(0.08f, h, 0.08f), M.PlanksRotten);
            k.Box(new Vector3(0.3f, h * 0.5f, -w * 0.5f - 0.3f), new Vector3(0.08f, h, 0.08f), M.PlanksRotten);

            for (float y = 0.4f; y < h; y += 0.4f)
                k.Box(new Vector3(0, y, -w * 0.5f - 0.3f), new Vector3(0.6f, 0.06f, 0.06f), M.PlanksRotten, withBottom: true);

            // Searchlight.
            Vector3 sl = new Vector3(0, h + 1.4f, w * 0.35f);
            k.Push(sl, Quaternion.Euler(20, 0, 0));
            k.Push(Vector3.zero, Quaternion.Euler(90, 0, 0));
            k.Cylinder(new Vector3(0, -0.3f, 0), 0.32f, 0.6f, 8, M.Iron, capTop: false, capBottom: true);
            k.Cylinder(new Vector3(0, 0.3f, 0), 0.3f, 0.001f, 8, M.Searchlight);
            k.Pop();
            k.Pop();

            return Save("Corps", "Watchtower", k, Col.Box, go =>
            {
                AddLight(go, "Searchlight", sl + new Vector3(0, -0.1f, 0.35f), LightType.Spot, new Color(0.85f, 0.92f, 1f), 70f, 40f, 0.05f,
                         rot: Quaternion.Euler(22, 0, 0), spotAngle: 28f);
            });
        }

        public static GameObject Bunker()
        {
            var k = new MeshKit();
            k.Box(new Vector3(0, 0.5f, 0), new Vector3(8f, 4f, 6f), M.Concrete);
            k.Box(new Vector3(0, 2.7f, 0), new Vector3(8.6f, 0.4f, 6.6f), M.Concrete, withBottom: true);
            FaceCard(k, new Vector3(0, 1.4f, 3f), Vector3.forward, 5f, 0.35f, M.SlitDark);
            FaceCard(k, new Vector3(2.6f, 0f, -3f), Vector3.back, 1.2f, 2.2f, M.SlitDark);

            for (int i = 0; i < 4; i++)
                k.Box(new Vector3(-3f + i * 2f, 3.15f, 2.8f), new Vector3(1.9f, 0.5f, 0.8f), M.Sandbags);

            return Save("Corps", "Bunker", k, Col.Box);
        }

        public static GameObject BannerPole()
        {
            var k = new MeshKit();
            k.Cylinder(Vector3.zero, 0.07f, 6.5f, 6, M.Iron);
            k.Box(new Vector3(0, 6.2f, 0), new Vector3(1.6f, 0.06f, 0.06f), M.Iron, withBottom: true);
            k.Card(new Vector3(-0.7f, 2.6f, 0.06f), new Vector3(0.7f, 2.6f, 0.06f), new Vector3(0.7f, 6.15f, 0.06f), new Vector3(-0.7f, 6.15f, 0.06f), M.Banner, true);
            return Save("Corps", "BannerPole", k, Col.Box);
        }

        public static GameObject Hedgehog()
        {
            var k = new MeshKit();
            k.Beam(new Vector3(-1f, 0, -0.6f), new Vector3(1f, 1.6f, 0.6f), 0.15f, 0.15f, M.Iron);
            k.Beam(new Vector3(1f, 0, -0.6f), new Vector3(-1f, 1.6f, 0.6f), 0.15f, 0.15f, M.Iron);
            k.Beam(new Vector3(0, 0, 1.1f), new Vector3(0, 1.6f, -1.1f), 0.15f, 0.15f, M.Iron);
            return Save("Corps", "Hedgehog", k, Col.Box);
        }

        public static GameObject Stakes()
        {
            var k = new MeshKit();
            var r = new Rng(88);
            k.Limb(new Vector3(-2.5f, 0.3f, 0), new Vector3(2.5f, 0.3f, 0), 0.3f, 0.3f, 6, M.Bark);

            for (float x = -2.2f; x <= 2.21f; x += 0.55f)
            {
                Vector3 b = new Vector3(x, 0.2f, 0);
                Vector3 t = b + new Vector3(r.F(-0.1f, 0.1f), 1.5f, 1.3f);
                k.Limb(b, t, 0.08f, 0.01f, 4, M.PlanksRotten);
            }

            return Save("Corps", "SpikeStakes", k, Col.Box);
        }

        public static GameObject Floodlight()
        {
            var k = new MeshKit();
            k.Cylinder(Vector3.zero, 0.1f, 5f, 6, M.Iron);
            k.Box(new Vector3(0, 5.1f, 0.15f), new Vector3(0.9f, 0.5f, 0.3f), M.Iron);
            FaceCard(k, new Vector3(0, 4.88f, 0.31f), Vector3.forward, 0.8f, 0.44f, M.Searchlight);
            return Save("Corps", "Floodlight", k, Col.Box, go =>
            {
                AddLight(go, "Flood", new Vector3(0, 5f, 0.5f), LightType.Spot, new Color(0.9f, 0.95f, 1f), 35f, 25f, 0.03f, 0.01f,
                         rot: Quaternion.Euler(35, 0, 0), spotAngle: 70f);
            });
        }

        public static GameObject BodyBag()
        {
            var k = new MeshKit();
            k.Blob(new Vector3(0, 0.18f, 0), new Vector3(0.6f, 0.36f, 1.9f), 12, M.Canvas, 0.12f, 3, 6);
            return Save("Corps", "BodyBag", k, Col.Box);
        }

        public static GameObject CorpsBarracks()
        {
            var k = new MeshKit();
            var r = new Rng(404);
            const float w = 12f, d = 20f, h = 7f;
            k.Box(new Vector3(0, -1f, 0), new Vector3(w + 0.6f, 3f, d + 0.6f), M.Stone);
            k.Box(new Vector3(0, h * 0.5f + 0.5f, 0), new Vector3(w, h, d), M.Stone, withTop: false);
            k.GableRoof(new Vector3(0, h + 0.5f, 0), w, d, 6f, 0.4f, M.Slate, M.Stone, M.PlanksRotten);

            for (float z = -d * 0.5f + 2.5f; z < d * 0.5f - 1f; z += 3.5f)
            {
                Window(k, r, new Vector3(w * 0.5f, 2.2f, z), Vector3.right, 1.1f, 2f, 0.6f, 0.2f);
                Window(k, r, new Vector3(-w * 0.5f, 2.2f, z), Vector3.left, 1.1f, 2f, 0.6f, 0.2f);
            }

            FaceCard(k, new Vector3(0, 0.5f, d * 0.5f), Vector3.forward, 2.4f, 3.4f, M.Door);
            FaceCard(k, new Vector3(-3.5f, 3f, d * 0.5f), Vector3.forward, 1.8f, 3.6f, M.Banner);
            FaceCard(k, new Vector3(3.5f, 3f, d * 0.5f), Vector3.forward, 1.8f, 3.6f, M.Banner);

            for (int i = 0; i < 3; i++)
                k.Box(new Vector3(-4f + i * 4f, 1.05f, d * 0.5f + 3f), new Vector3(3.7f, 1.1f, 0.9f), M.Sandbags);

            return Save("Corps", "CorpsBarracks", k, Col.Mesh, go =>
                AddLight(go, "Door Lamp", new Vector3(0, 4.5f, d * 0.5f + 0.8f), LightType.Point, new Color(1f, 0.75f, 0.45f), 12f, 2.5f, 0.1f, 0.03f));
        }

        // ================================================================ nature & horror

        public static GameObject DeadTree(int seed)
        {
            var k = new MeshKit();
            var r = new Rng(seed);
            float h = r.F(7f, 14f);
            Vector3 lean = new Vector3(r.F(-0.15f, 0.15f), 1f, r.F(-0.15f, 0.15f)).normalized;
            Vector3 top = lean * h;

            k.Limb(new Vector3(0, -0.5f, 0), top * 0.5f, 0.45f, 0.3f, 6, M.Bark, false);
            k.Limb(top * 0.5f, top, 0.3f, 0.06f, 6, M.Bark);
            Branch(k, r, top * 0.5f, lean, 0.28f, h * 0.5f, 3);
            Branch(k, r, top * 0.75f, lean, 0.2f, h * 0.4f, 2);

            // Roots.
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f + r.F(-0.4f, 0.4f);
                k.Limb(new Vector3(0, 0.4f, 0), new Vector3(Mathf.Cos(a) * 1.4f, -0.3f, Mathf.Sin(a) * 1.4f), 0.25f, 0.05f, 4, M.Bark);
            }

            return Save("Nature", $"DeadTree_{seed % 100}", k, Col.None, go =>
            {
                var cap = go.AddComponent<CapsuleCollider>();
                cap.radius = 0.45f;
                cap.height = h;
                cap.center = new Vector3(0, h * 0.5f, 0);
            });
        }

        static void Branch(MeshKit k, Rng r, Vector3 from, Vector3 parentDir, float radius, float length, int depth)
        {
            int count = r.I(2, 4);

            for (int i = 0; i < count; i++)
            {
                Vector3 dir = (parentDir * r.F(0.3f, 0.8f) + new Vector3(r.F(-1f, 1f), r.F(0.1f, 0.6f), r.F(-1f, 1f))).normalized;
                float len = length * r.F(0.5f, 0.8f);
                // Gnarled: bend half way.
                Vector3 mid = from + dir * len * 0.5f + new Vector3(r.F(-0.4f, 0.4f), r.F(-0.2f, 0.3f), r.F(-0.4f, 0.4f));
                Vector3 end = mid + (dir + new Vector3(r.F(-0.5f, 0.5f), r.F(-0.3f, 0.2f), r.F(-0.5f, 0.5f))).normalized * len * 0.5f;
                k.Limb(from, mid, radius, radius * 0.6f, 4, M.Bark, false);
                k.Limb(mid, end, radius * 0.6f, 0.02f, 4, M.Bark);

                if (depth > 1)
                    Branch(k, r, mid, dir, radius * 0.55f, len * 0.6f, depth - 1);
            }
        }

        public static GameObject Rock(int seed, bool tall)
        {
            var k = new MeshKit();
            var r = new Rng(seed);
            Vector3 size = tall ? new Vector3(r.F(1.5f, 2.5f), r.F(4f, 7f), r.F(1.5f, 2.5f)) : new Vector3(r.F(1.5f, 4f), r.F(1f, 2.5f), r.F(1.5f, 4f));
            k.Blob(new Vector3(0, size.y * 0.35f, 0), size, seed, M.Rock, 0.3f, 4, 7);
            return Save("Nature", $"{(tall ? "Monolith" : "Rock")}_{seed % 100}", k, Col.Convex);
        }

        public static GameObject Rubble(int seed, bool charred)
        {
            var k = new MeshKit();
            var r = new Rng(seed);

            for (int i = 0; i < 18; i++)
            {
                Vector3 p = new Vector3(r.F(-3f, 3f), r.F(0f, 1.2f) * (1f - Mathf.Abs(i - 9) / 12f), r.F(-3f, 3f));
                k.Push(p, Quaternion.Euler(r.F(-40, 40), r.F(0, 360), r.F(-40, 40)));
                k.Box(Vector3.zero, new Vector3(r.F(0.5f, 1.6f), r.F(0.3f, 0.9f), r.F(0.4f, 1.2f)), charred ? M.Charred : M.Stone, withBottom: true);
                k.Pop();
            }

            for (int i = 0; i < 6; i++)
                k.Beam(new Vector3(r.F(-3f, 3f), r.F(0f, 0.6f), r.F(-3f, 3f)), new Vector3(r.F(-3f, 3f), r.F(0.5f, 2f), r.F(-3f, 3f)), 0.18f, 0.18f, M.PlanksRotten);

            return Save("Props", $"Rubble_{(charred ? "Charred_" : "")}{seed % 100}", k, Col.Mesh);
        }

        public static GameObject BonePile(int seed)
        {
            var k = new MeshKit();
            var r = new Rng(seed);
            k.Blob(new Vector3(0, 0, 0), new Vector3(3.5f, 0.9f, 3.5f), seed, M.Flesh, 0.25f, 3, 8);

            for (int i = 0; i < 26; i++)
            {
                Vector3 a = new Vector3(r.F(-1.6f, 1.6f), r.F(0.1f, 0.6f), r.F(-1.6f, 1.6f));
                Vector3 b = a + new Vector3(r.F(-0.7f, 0.7f), r.F(-0.2f, 0.4f), r.F(-0.7f, 0.7f));
                k.Limb(a, b, 0.05f, 0.04f, 4, M.Bone);
            }

            for (int i = 0; i < 5; i++)
                k.Blob(new Vector3(r.F(-1.3f, 1.3f), r.F(0.3f, 0.7f), r.F(-1.3f, 1.3f)), new Vector3(0.24f, 0.28f, 0.28f), seed + i, M.Bone, 0.1f);

            return Save("Horror", $"BonePile_{seed % 100}", k, Col.Convex);
        }

        public static GameObject BoneSpike(int seed)
        {
            var k = new MeshKit();
            var r = new Rng(seed);
            Vector3 tip = new Vector3(r.F(-0.8f, 0.8f), r.F(3f, 6f), r.F(-0.8f, 0.8f));
            k.Limb(new Vector3(0, -0.5f, 0), tip * 0.55f, 0.35f, 0.22f, 5, M.Bone, false);
            k.Limb(tip * 0.55f, tip, 0.22f, 0.01f, 5, M.Bone);
            k.Blob(new Vector3(0, 0.1f, 0), new Vector3(1.4f, 0.6f, 1.4f), seed, M.Flesh, 0.3f, 3, 6);
            return Save("Horror", $"BoneSpike_{seed % 100}", k, Col.Box);
        }

        public static GameObject FleshGrowth(int seed)
        {
            var k = new MeshKit();
            var r = new Rng(seed);

            for (int i = 0; i < 5; i++)
                k.Blob(new Vector3(r.F(-1.5f, 1.5f), r.F(0f, 0.5f), r.F(-1.5f, 1.5f)), new Vector3(r.F(1f, 2.5f), r.F(0.6f, 1.6f), r.F(1f, 2.5f)), seed + i, M.Flesh, 0.35f, 4, 6);

            return Save("Horror", $"FleshGrowth_{seed % 100}", k, Col.Convex);
        }

        public static GameObject Reeds()
        {
            var k = new MeshKit();
            for (int i = 0; i < 3; i++)
            {
                k.Push(Vector3.zero, Quaternion.Euler(0, i * 60, 0));
                k.Card(new Vector3(-0.9f, 0, 0), new Vector3(0.9f, 0, 0), new Vector3(0.9f, 1.8f, 0), new Vector3(-0.9f, 1.8f, 0), M.Reeds);
                k.Pop();
            }

            return Save("Nature", "Reeds", k, Col.None, go =>
                go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off);
        }

        public static GameObject StoneBridge(float span, float width)
        {
            var k = new MeshKit();
            k.Box(new Vector3(0, 0, 0), new Vector3(width, 1f, span), M.Stone, top: M.Cobble, withBottom: true);
            k.Box(new Vector3(-width * 0.5f + 0.25f, 1f, 0), new Vector3(0.5f, 1f, span), M.Stone);
            k.Box(new Vector3(width * 0.5f - 0.25f, 1f, 0), new Vector3(0.5f, 1f, span), M.Stone);
            return Save("Props", $"Bridge_{span:0}m", k, Col.Mesh);
        }

        /// <summary>A viaduct span: deck on a tall pier (the pier runs 40 m down to reach the ravine floor).</summary>
        public static GameObject ViaductSpan()
        {
            var k = new MeshKit();
            const float span = 20f, width = 9f;
            k.Box(new Vector3(0, -0.6f, 0), new Vector3(width, 1.2f, span), M.Stone, top: M.Cobble, withBottom: true);
            k.Box(new Vector3(-width * 0.5f + 0.3f, 0.5f, 0), new Vector3(0.6f, 1f, span), M.Ashlar);
            k.Box(new Vector3(width * 0.5f - 0.3f, 0.5f, 0), new Vector3(0.6f, 1f, span), M.Ashlar);
            k.Box(new Vector3(0, -21.2f, span * 0.5f), new Vector3(width * 0.8f, 40f, 3.5f), M.Stone);

            // Arch soffit hint: a sloped underside each side of the pier.
            k.Beam(new Vector3(0, -1.2f, span * 0.5f - 1.75f), new Vector3(0, -6f, span * 0.5f - 7f), width * 0.8f, 0.8f, M.Stone);
            k.Beam(new Vector3(0, -1.2f, -span * 0.5f + 1.75f), new Vector3(0, -6f, -span * 0.5f + 7f), width * 0.8f, 0.8f, M.Stone);
            return Save("Props", "Viaduct_Span", k, Col.Mesh);
        }

        public static GameObject Quay(float length)
        {
            var k = new MeshKit();
            k.Box(new Vector3(0, -2.5f, 0), new Vector3(length, 5f, 1.2f), M.Stone, top: M.Ashlar);
            return Save("Props", $"Quay_{length:0}m", k, Col.Mesh);
        }

        public static GameObject WaterPlane(string name, float size, M.Mat mat)
        {
            var k = new MeshKit();
            int n = 8;
            float cell = size / n;

            for (int x = 0; x < n; x++)
                for (int z = 0; z < n; z++)
                    k.Plane(new Vector3(-size * 0.5f + cell * (x + 0.5f), 0, -size * 0.5f + cell * (z + 0.5f)), cell, cell, mat);

            return Save("Nature", name, k, Col.None, go =>
                go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off);
        }
    }
}
