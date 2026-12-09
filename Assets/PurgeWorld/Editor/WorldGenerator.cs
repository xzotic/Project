using System.Collections.Generic;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using M = PurgeFPS.World.Palette;
using P = PurgeFPS.World.WorldPrefabs;

namespace PurgeFPS.World
{
    /// <summary>
    /// Tools > Purge World > Generate Test World
    ///
    /// Builds a 1.5 km test world in a new scene (Assets/PurgeWorld/Scenes/PurgeTestWorld.unity):
    ///   Hallowmere      - the walled haven, last lit city, Corps headquarters
    ///   Varnholm        - the fallen cathedral city, burnt and overrun (Iron Warden)
    ///   Lanthorn Wharf  - the drowned canal city
    ///   Bastion Seven   - the Corps forward outpost
    ///   The Hollow Wood - dead forest with gibbets (Antlered Hollow)
    ///   Grimwell Parish - the Haunted Parish asset
    ///   Field of Graves, The Weeping Mire (blood swamp), The Maw (bone pit), the Ravine Viaduct
    /// joined by roads. Everything it makes lives in Assets/PurgeWorld.
    /// </summary>
    public static class WorldGenerator
    {
        const float Size = 1536f;
        const float MaxHeight = 220f;
        const int HeightRes = 513;
        const int AlphaRes = 512;
        const int Seed = 1337;

        const string SceneFolder = M.Root + "/Scenes";
        const string ScenePath = SceneFolder + "/PurgeTestWorld.unity";
        const string ParishModel = "Assets/3D Assets/haunted-parish-ps1ps2-environment-mcpato/horrorVillageV1.fbx";
        const string PlayerPrefab = "Assets/BodyCam FPS/FPSController.prefab";
        const string WardenPrefab = "Assets/BodyCam FPS/Boss/Iron Warden.prefab";
        const string ElkPrefab = "Assets/BodyCam FPS/Boss/Antlered Hollow.prefab";
        const string EnemyFolder = M.Root + "/Prefabs/Enemies";
        const string SkyMaterial = "Assets/AllSkyFree/Cold Night/Cold Night.mat";

        // ================================================================ layout

        class Area
        {
            public string name;
            public Vector2 c;
            public float r;          // main radius
            public float flat;       // flattened radius (0 = none)
            public float target;     // flattened height (set from the base terrain)
            public float offset;     // added to the target (negative = sunk)
            public float yaw;        // city grid orientation (degrees), +Z of the grid points at the main gate
            public Transform root;
        }

        static Area haven, fallen, drowned, outpost, forest, parish, graves, mire, maw;
        static Area[] areas;
        static Vector2 ravineA = new Vector2(1010, 600), ravineB = new Vector2(760, 930);
        static readonly List<List<Vector2>> roads = new List<List<Vector2>>();
        static Terrain terrain;
        static Rng rng;
        static readonly List<Transform> spawns = new List<Transform>();

        [MenuItem("Tools/Purge World/Generate Test World")]
        static void Generate()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            bool bake = EditorUtility.DisplayDialog("Purge World",
                "Generate the test world into a new scene?\n\nBaking the NavMesh for 1.5 km of terrain takes a few minutes. " +
                "You can skip it now and bake later (select 'NavMesh' in the scene > Bake).", "Generate + bake NavMesh", "Generate only");

            try
            {
                Build(bake);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        static void Progress(string text, float t) => EditorUtility.DisplayProgressBar("Purge World", text, t);

        static void Build(bool bakeNavMesh)
        {
            rng = new Rng(Seed);
            roads.Clear();
            spawns.Clear();
            M.Clear();
            AssetDatabase.Refresh();
            WorldPrefabs.EnsureFolder(SceneFolder);

            Progress("Importing textures", 0.02f);
            AssetDatabase.ImportAsset(PurgeWorldTextureImporter.Folder.TrimEnd('/'), ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);

            // ---- prefabs ----
            Progress("Building houses", 0.05f);
            var houses = new Dictionary<CityStyle, List<Building>>();
            var ruins = new List<Building>();

            foreach (CityStyle style in new[] { CityStyle.Haven, CityStyle.Fallen, CityStyle.Drowned })
            {
                houses[style] = new List<Building>();

                for (int i = 0; i < 9; i++)
                    houses[style].Add(P.House(Seed + (int)style * 100 + i, style, false));
            }

            for (int i = 0; i < 6; i++)
                ruins.Add(P.House(Seed + 500 + i, CityStyle.Fallen, true));

            Progress("Building landmarks", 0.15f);
            Building cathHaven = P.Cathedral(P.CathedralKind.Haven);
            Building cathGrand = P.Cathedral(P.CathedralKind.Grand);
            Building chapel = P.Cathedral(P.CathedralKind.Chapel);
            GameObject clock = P.ClockTower();
            GameObject statue = P.Statue();
            GameObject well = P.Well();
            GameObject wall = P.WallSegment(false), wallBroken = P.WallSegment(true), wallTower = P.WallTower(), gate = P.Gatehouse();

            Progress("Building props", 0.2f);
            var kit = new Kit
            {
                lampLit = P.LampPost(true), lampDead = P.LampPost(false), fence = P.IronFence(),
                tombs = Enumerable.Range(0, 4).Select(P.Tombstone).ToArray(),
                coffin = P.Coffin(false), coffinOpen = P.Coffin(true),
                cart = P.Cart(), crate = P.Crate(), barrel = P.Barrel(), barricade = P.Barricade(),
                bonfire = P.Pyre(false), pyre = P.Pyre(true), gibbet = P.Gibbet(),
                sandbags = P.SandbagWall(), tent = P.Tent(), watchtower = P.Watchtower(), bunker = P.Bunker(),
                banner = P.BannerPole(), hedgehog = P.Hedgehog(), stakes = P.Stakes(), flood = P.Floodlight(),
                bodyBag = P.BodyBag(), barracks = P.CorpsBarracks(),
                trees = Enumerable.Range(0, 6).Select(i => P.DeadTree(Seed + 40 + i)).ToArray(),
                rocks = Enumerable.Range(0, 5).Select(i => P.Rock(Seed + 60 + i, false)).ToArray(),
                monoliths = Enumerable.Range(0, 3).Select(i => P.Rock(Seed + 70 + i, true)).ToArray(),
                rubble = new[] { P.Rubble(Seed + 80, false), P.Rubble(Seed + 81, true), P.Rubble(Seed + 82, true) },
                bones = Enumerable.Range(0, 3).Select(i => P.BonePile(Seed + 90 + i)).ToArray(),
                spikes = Enumerable.Range(0, 3).Select(i => P.BoneSpike(Seed + 95 + i)).ToArray(),
                flesh = Enumerable.Range(0, 2).Select(i => P.FleshGrowth(Seed + 98 + i)).ToArray(),
                reeds = P.Reeds(), bridge = P.StoneBridge(12f, 5f), viaduct = P.ViaductSpan(), quay = P.Quay(8f),
                waterCity = P.WaterPlane("Water_Canals", 340f, M.WaterMurky), waterMire = P.WaterPlane("Water_Mire", 260f, M.WaterBlood),
            };

            AssetDatabase.SaveAssets();

            // ---- scene ----
            Progress("Creating scene", 0.3f);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            DefineLayout();

            GameObject parishGo = PrepareParish();

            Progress("Sculpting terrain", 0.35f);
            terrain = BuildTerrain();

            Transform world = new GameObject("PURGE WORLD").transform;
            terrain.transform.SetParent(world, true);

            foreach (Area a in areas)
                a.root = new GameObject(a.name).transform;

            foreach (Area a in areas)
                a.root.SetParent(world, false);

            Transform roadRoot = Group(world, "Roads");
            Transform spawnRoot = Group(world, "Monster Spawn Points");

            Progress("Hallowmere", 0.45f);
            BuildHaven(houses[CityStyle.Haven], cathHaven, clock, statue, well, wall, wallTower, gate, kit);

            Progress("Varnholm", 0.52f);
            BuildFallen(houses[CityStyle.Fallen], ruins, cathGrand, statue, wall, wallBroken, wallTower, kit);

            Progress("Lanthorn Wharf", 0.58f);
            BuildDrowned(houses[CityStyle.Drowned], chapel, statue, well, kit);

            Progress("Wilds", 0.64f);
            BuildOutpost(kit);
            BuildForest(kit);
            BuildGraves(kit, statue);
            BuildMire(kit, ruins);
            BuildMaw(kit);
            PlaceParish(parishGo);

            Progress("Roads", 0.7f);
            BuildRoads(roadRoot, kit);

            Progress("Atmosphere", 0.74f);
            BuildAtmosphere(world);

            Progress("Player, bosses and monsters", 0.76f);
            PlacePlayerAndBosses(world);
            PlaceSpawns(spawnRoot);

            if (bakeNavMesh)
            {
                Progress("Baking NavMesh (this takes a while)", 0.8f);
                BakeNavMesh(world);
            }
            else
            {
                AddNavMeshSurface(world);
            }

            Progress("Saving", 0.98f);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();

            Debug.Log($"[Purge World] Generated {ScenePath}. Player starts inside Hallowmere's gate.");
        }

        class Kit
        {
            public GameObject lampLit, lampDead, fence, coffin, coffinOpen, cart, crate, barrel, barricade, bonfire, pyre, gibbet;
            public GameObject sandbags, tent, watchtower, bunker, banner, hedgehog, stakes, flood, bodyBag, barracks;
            public GameObject reeds, bridge, viaduct, quay, waterCity, waterMire;
            public GameObject[] tombs, trees, rocks, monoliths, rubble, bones, spikes, flesh;
        }

        static void DefineLayout()
        {
            haven = new Area { name = "Hallowmere (Haven)", c = new Vector2(420, 1080), r = 130, flat = 185 };
            fallen = new Area { name = "Varnholm (Fallen City)", c = new Vector2(1120, 1060), r = 150, flat = 200 };
            drowned = new Area { name = "Lanthorn Wharf (Drowned City)", c = new Vector2(1080, 380), r = 125, flat = 150 };
            outpost = new Area { name = "Bastion Seven (Corps Outpost)", c = new Vector2(700, 700), r = 45, flat = 70 };
            forest = new Area { name = "The Hollow Wood", c = new Vector2(330, 380), r = 200, flat = 0 };
            parish = new Area { name = "Grimwell Parish", c = new Vector2(720, 1320), r = 80, flat = 100 };
            graves = new Area { name = "Field of Graves", c = new Vector2(690, 1010), r = 65, flat = 80 };
            mire = new Area { name = "The Weeping Mire", c = new Vector2(1300, 720), r = 100, flat = 115, offset = -7f };
            maw = new Area { name = "The Maw", c = new Vector2(230, 760), r = 60, flat = 0 };
            areas = new[] { haven, fallen, drowned, outpost, forest, parish, graves, mire, maw };

            // City grids: +Z points from the centre toward the Corps outpost (the main gate).
            haven.yaw = Yaw(outpost.c - haven.c);
            fallen.yaw = Yaw(outpost.c - fallen.c);
            drowned.yaw = Yaw(outpost.c - drowned.c);

            foreach (Area a in areas)
                a.target = BaseHeight(a.c.x, a.c.y) + a.offset;

            // Roads: gate to gate, with a straight final run into the walled cities.
            Vector2 havenGate = Gate(haven, outpost.c, 163f), havenNorth = Gate(haven, parish.c, 163f);
            Vector2 fallenGate = Gate(fallen, outpost.c, 183f), fallenWest = Gate(fallen, graves.c, 183f), fallenSouth = Gate(fallen, mire.c, 183f);
            Vector2 drownedGate = Gate(drowned, outpost.c, drowned.r + 10f), drownedEast = Gate(drowned, mire.c, drowned.r + 10f);

            AddRoad(haven.c, havenGate, outpost.c);
            AddRoad(outpost.c, fallenGate, fallen.c);
            AddRoad(outpost.c, drownedGate, drowned.c);
            AddRoad(outpost.c, forest.c);
            AddRoad(haven.c, havenNorth, parish.c);
            AddRoad(parish.c, graves.c, fallenWest, fallen.c);
            AddRoad(fallen.c, fallenSouth, mire.c);
            AddRoad(drowned.c, drownedEast, mire.c);
            AddRoad(forest.c, maw.c);
        }

        static float Yaw(Vector2 dir) => Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;

        static Vector2 Gate(Area a, Vector2 toward, float radius) => a.c + (toward - a.c).normalized * radius;

        /// <summary>A road through the given points: straight inside cities (first/last legs), winding between.</summary>
        static void AddRoad(params Vector2[] pts)
        {
            var road = new List<Vector2>();
            float seed = roads.Count * 17.3f;

            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector2 a = pts[i], b = pts[i + 1];
                bool straight = InCity(a) || InCity(b);   // the run from a city gate to its centre
                int n = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 18f));
                Vector2 side = new Vector2(-(b - a).y, (b - a).x).normalized;

                for (int s = 0; s < n; s++)
                {
                    float t = s / (float)n;
                    Vector2 p = Vector2.Lerp(a, b, t);

                    if (!straight)
                    {
                        float wobble = (Mathf.PerlinNoise(seed + p.x * 0.006f, p.y * 0.006f) - 0.5f) * 40f * Mathf.Sin(t * Mathf.PI);
                        p += side * wobble;
                    }

                    road.Add(p);
                }
            }

            road.Add(pts[pts.Length - 1]);
            roads.Add(road);
        }

        static bool InCity(Vector2 p) => Vector2.Distance(p, haven.c) < 1f || Vector2.Distance(p, fallen.c) < 1f || Vector2.Distance(p, drowned.c) < 1f;

        // ================================================================ terrain

        static float Fbm(float x, float z, float scale, int octaves, float seed)
        {
            float sum = 0f, amp = 1f, norm = 0f;

            for (int i = 0; i < octaves; i++)
            {
                sum += Mathf.PerlinNoise(seed + x * scale, seed * 0.7f + z * scale) * amp;
                norm += amp;
                amp *= 0.5f;
                scale *= 2f;
            }

            return sum / norm;
        }

        static float BaseHeight(float x, float z)
        {
            float h = 30f + 22f * Fbm(x, z, 0.0025f, 4, 11.3f) + 5f * Fbm(x, z, 0.012f, 3, 47.1f);

            float hills = Mathf.Clamp01((Fbm(x, z, 0.0016f, 2, 91f) - 0.45f) * 4f);
            float ridge = 1f - Mathf.Abs(Fbm(x, z, 0.004f, 3, 23f) * 2f - 1f);
            h += 26f * ridge * ridge * hills;

            // Mountains around the edge close the world in.
            float edge = Mathf.Min(Mathf.Min(x, z), Mathf.Min(Size - x, Size - z));
            float rim = 1f - Mathf.Clamp01(edge / 170f);
            h += Mathf.Pow(rim, 1.6f) * (95f + 25f * Fbm(x, z, 0.01f, 3, 5f));
            return h;
        }

        static float Height(float x, float z)
        {
            float h = BaseHeight(x, z);
            Vector2 p = new Vector2(x, z);

            foreach (Area a in areas)
            {
                if (a.flat <= 0f)
                    continue;

                float d = Vector2.Distance(p, a.c);
                float w = 1f - Smooth(a.flat, a.flat + 60f, d);
                float target = a.target;

                if (a == mire)
                    target += (Fbm(x, z, 0.03f, 2, 3f) - 0.5f) * 6f;   // islands and pools

                h = Mathf.Lerp(h, target, w);
            }

            // The Maw: a crater with a raised lip.
            float dm = Vector2.Distance(p, maw.c);
            float crater = 1f - Mathf.Clamp01(dm / maw.r);
            h += -18f * crater * crater + 5f * Mathf.Exp(-Mathf.Pow((dm - maw.r) / 14f, 2f));

            // Forest clearing (boss arena).
            float dc = Vector2.Distance(p, forest.c);
            h = Mathf.Lerp(h, BaseHeight(forest.c.x, forest.c.y), 1f - Smooth(35f, 70f, dc));

            // Canals in the drowned city.
            if (Vector2.Distance(p, drowned.c) < drowned.r + 20f)
            {
                Vector2 local = ToLocal(drowned, p);
                const float S = 40f;
                float k = Mathf.Round((local.x - S) / (S * 2f)) * S * 2f + S;   // every other street is a canal (not the avenue)

                if (Mathf.Abs(local.x - k) < 5f && Mathf.Abs(local.y) < drowned.r)
                    h = drowned.target - 4.5f;
            }

            // The ravine.
            float t;
            float dr = DistToSegment(p, ravineA, ravineB, out t);
            float ends = Smooth(0f, 0.12f, t) * (1f - Smooth(0.88f, 1f, t));
            h -= 34f * (1f - Smooth(7f, 48f, dr)) * ends;

            return h;
        }

        static float Smooth(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        static float DistToSegment(Vector2 p, Vector2 a, Vector2 b, out float t)
        {
            Vector2 ab = b - a;
            t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t);
        }

        // City grid space: +Y is the grid's forward (yaw), +X its right, matching Unity's yaw.
        static Vector2 GridRight(float yaw) => new Vector2(Mathf.Cos(yaw * Mathf.Deg2Rad), -Mathf.Sin(yaw * Mathf.Deg2Rad));
        static Vector2 GridForward(float yaw) => new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad));

        static Vector2 ToLocal(Area a, Vector2 p)
        {
            Vector2 d = p - a.c;
            return new Vector2(Vector2.Dot(d, GridRight(a.yaw)), Vector2.Dot(d, GridForward(a.yaw)));
        }

        static Vector2 ToWorld(Area a, Vector2 local) => a.c + Rotate(local, a.yaw);

        static Terrain BuildTerrain()
        {
            float cell = Size / (HeightRes - 1);
            var h = new float[HeightRes, HeightRes];

            for (int z = 0; z < HeightRes; z++)
                for (int x = 0; x < HeightRes; x++)
                    h[z, x] = Height(x * cell, z * cell);

            // Roads: level a strip along each road (except over the ravine, which the viaduct spans).
            var best = new float[HeightRes, HeightRes];
            var target = new float[HeightRes, HeightRes];

            for (int z = 0; z < HeightRes; z++)
                for (int x = 0; x < HeightRes; x++)
                    best[z, x] = float.MaxValue;

            foreach (List<Vector2> road in roads)
            {
                List<Vector2> pts = Resample(road, 3f);
                var heights = pts.Select(p => SampleGrid(h, p, cell)).ToArray();
                var smoothH = new float[heights.Length];

                for (int i = 0; i < heights.Length; i++)
                {
                    float sum = 0f; int n = 0;

                    for (int j = Mathf.Max(0, i - 6); j <= Mathf.Min(heights.Length - 1, i + 6); j++) { sum += heights[j]; n++; }

                    smoothH[i] = sum / n;
                }

                for (int i = 0; i < pts.Count; i++)
                {
                    Vector2 p = pts[i];

                    if (DistToSegment(p, ravineA, ravineB, out _) < 55f)
                        continue;

                    int cx = Mathf.RoundToInt(p.x / cell), cz = Mathf.RoundToInt(p.y / cell);

                    for (int dz = -4; dz <= 4; dz++)
                    {
                        for (int dx = -4; dx <= 4; dx++)
                        {
                            int gx = cx + dx, gz = cz + dz;

                            if (gx < 0 || gz < 0 || gx >= HeightRes || gz >= HeightRes)
                                continue;

                            float d = Vector2.Distance(p, new Vector2(gx * cell, gz * cell));

                            if (d < best[gz, gx])
                            {
                                best[gz, gx] = d;
                                target[gz, gx] = smoothH[i];
                            }
                        }
                    }
                }
            }

            var norm = new float[HeightRes, HeightRes];

            for (int z = 0; z < HeightRes; z++)
            {
                for (int x = 0; x < HeightRes; x++)
                {
                    float v = h[z, x];

                    if (best[z, x] < 12f)
                        v = Mathf.Lerp(v, target[z, x] - 0.15f, 1f - Smooth(4f, 12f, best[z, x]));

                    norm[z, x] = Mathf.Clamp01(v / MaxHeight);
                }
            }

            var td = new TerrainData
            {
                heightmapResolution = HeightRes,
                alphamapResolution = AlphaRes,
                baseMapResolution = 1024,
            };
            td.size = new Vector3(Size, MaxHeight, Size);
            td.SetHeights(0, 0, norm);

            Progress("Painting terrain", 0.4f);
            PaintTerrain(td, best, cell);

            string tdPath = SceneFolder + "/PurgeTestWorld_TerrainData.asset";
            AssetDatabase.DeleteAsset(tdPath);
            AssetDatabase.CreateAsset(td, tdPath);

            GameObject go = Terrain.CreateTerrainGameObject(td);
            go.name = "Terrain";
            Terrain t = go.GetComponent<Terrain>();
            t.materialTemplate = TerrainMaterial();
            t.heightmapPixelError = 6f;
            t.basemapDistance = 400f;
            t.drawInstanced = true;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
            return t;
        }

        static Material TerrainMaterial()
        {
            string path = M.Root + "/Materials/Terrain.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);

            if (mat == null)
            {
                Shader s = Shader.Find("Universal Render Pipeline/Terrain/Lit") ?? Shader.Find("Nature/Terrain/Standard");
                mat = new Material(s) { name = "Terrain" };
                AssetDatabase.CreateAsset(mat, path);
            }

            return mat;
        }

        static List<Vector2> Resample(List<Vector2> line, float step)
        {
            var result = new List<Vector2>();

            for (int i = 0; i < line.Count - 1; i++)
            {
                float len = Vector2.Distance(line[i], line[i + 1]);
                int n = Mathf.Max(1, Mathf.CeilToInt(len / step));

                for (int s = 0; s < n; s++)
                    result.Add(Vector2.Lerp(line[i], line[i + 1], s / (float)n));
            }

            result.Add(line[line.Count - 1]);
            return result;
        }

        static float SampleGrid(float[,] h, Vector2 p, float cell)
        {
            float fx = Mathf.Clamp(p.x / cell, 0, HeightRes - 1.001f), fz = Mathf.Clamp(p.y / cell, 0, HeightRes - 1.001f);
            int x = (int)fx, z = (int)fz;
            float tx = fx - x, tz = fz - z;
            return Mathf.Lerp(Mathf.Lerp(h[z, x], h[z, x + 1], tx), Mathf.Lerp(h[z + 1, x], h[z + 1, x + 1], tx), tz);
        }

        // Layers: 0 dead grass, 1 mud, 2 ash, 3 rock, 4 cobble, 5 bloody flagstone, 6 blood soil
        static void PaintTerrain(TerrainData td, float[,] roadDist, float cell)
        {
            string tex = M.Root + "/Textures/";
            td.terrainLayers = new[]
            {
                Layer("DeadGrass", tex + "ground_deadgrass.png", 5f),
                Layer("Mud", tex + "ground_mud.png", 5f),
                Layer("Ash", tex + "ground_ash.png", 6f),
                Layer("Rock", tex + "rock_cliff.png", 9f),
                Layer("Cobble", tex + "cobblestone.png", 4f),
                Layer("FlagstoneBloody", tex + "flagstone_bloody.png", 5f),
                Layer("BloodSoil", tex + "ground_bloodsoil.png", 5f),
            };

            const int L = 7;
            var maps = new float[AlphaRes, AlphaRes, L];
            float aCell = Size / AlphaRes;

            for (int z = 0; z < AlphaRes; z++)
            {
                for (int x = 0; x < AlphaRes; x++)
                {
                    float wx = (x + 0.5f) * aCell, wz = (z + 0.5f) * aCell;
                    Vector2 p = new Vector2(wx, wz);
                    var w = new float[L];

                    float n = Fbm(wx, wz, 0.02f, 3, 7f);
                    w[0] = 0.25f + n;
                    w[1] = 0.2f + (1f - n) * 0.8f;

                    float dFallen = Vector2.Distance(p, fallen.c);
                    w[2] += 2.5f * (1f - Smooth(fallen.flat * 0.8f, fallen.flat * 1.6f, dFallen));
                    w[5] += 6f * (1f - Smooth(fallen.r + 10f, fallen.r + 30f, dFallen));

                    w[4] += 6f * (1f - Smooth(haven.r + 20f, haven.r + 45f, Vector2.Distance(p, haven.c)));
                    float dDrown = Vector2.Distance(p, drowned.c);
                    w[4] += 4f * (1f - Smooth(drowned.r, drowned.r + 25f, dDrown));
                    w[1] += 1.5f * (1f - Smooth(drowned.r, drowned.r + 25f, dDrown)) * n;

                    w[1] += 3f * (1f - Smooth(outpost.flat * 0.7f, outpost.flat, Vector2.Distance(p, outpost.c)));
                    w[6] += 4f * (1f - Smooth(mire.flat * 0.8f, mire.flat * 1.2f, Vector2.Distance(p, mire.c)));
                    float dMaw = Vector2.Distance(p, maw.c);
                    w[6] += 4f * (1f - Smooth(maw.r * 0.8f, maw.r * 1.4f, dMaw));
                    w[2] += 2f * (1f - Smooth(maw.r * 1.2f, maw.r * 2f, dMaw));
                    w[1] += 1.2f * (1f - Smooth(forest.r * 0.7f, forest.r, Vector2.Distance(p, forest.c)));

                    // Roads: cobbles near the cities, mud tracks elsewhere.
                    float rd = SampleRoadDist(roadDist, p, cell);

                    if (rd < 7f)
                    {
                        float k = 1f - Smooth(3.5f, 7f, rd);
                        bool paved = Vector2.Distance(p, haven.c) < haven.flat + 120f || Vector2.Distance(p, fallen.c) < fallen.flat + 60f
                                     || Vector2.Distance(p, drowned.c) < drowned.flat + 60f;
                        w[paved ? 4 : 1] += 8f * k;
                    }

                    // Steep slopes: bare rock.
                    Vector3 normal = td.GetInterpolatedNormal(wx / Size, wz / Size);
                    float slope = Vector3.Angle(normal, Vector3.up);
                    float rock = Smooth(28f, 38f, slope);

                    float sum = 0f;

                    for (int l = 0; l < L; l++)
                    {
                        w[l] = Mathf.Max(0f, w[l]) * (1f - rock);
                        sum += w[l];
                    }

                    w[3] += rock * Mathf.Max(sum, 1f);
                    sum += rock * Mathf.Max(sum, 1f);

                    for (int l = 0; l < L; l++)
                        maps[z, x, l] = w[l] / sum;
                }
            }

            td.SetAlphamaps(0, 0, maps);
        }

        static float SampleRoadDist(float[,] d, Vector2 p, float cell)
        {
            int x = Mathf.Clamp(Mathf.RoundToInt(p.x / cell), 0, HeightRes - 1), z = Mathf.Clamp(Mathf.RoundToInt(p.y / cell), 0, HeightRes - 1);
            return d[z, x];
        }

        static TerrainLayer Layer(string name, string texPath, float tile)
        {
            string folder = M.Root + "/Terrain";
            WorldPrefabs.EnsureFolder(folder);
            string path = $"{folder}/{name}.terrainlayer";
            TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            bool created = layer == null;

            if (created)
                layer = new TerrainLayer();

            layer.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            layer.tileSize = new Vector2(tile, tile);
            layer.smoothness = 0.05f;
            layer.metallic = 0f;

            if (created)
                AssetDatabase.CreateAsset(layer, path);
            else
                EditorUtility.SetDirty(layer);

            return layer;
        }

        // ================================================================ placement helpers

        static Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static float Ground(Vector2 p) => terrain.SampleHeight(new Vector3(p.x, 0, p.y)) + terrain.transform.position.y;

        static GameObject Place(GameObject prefab, Transform parent, Vector2 p, float yaw, float yOffset = 0f, Vector3? tilt = null, float? y = null, float scale = 1f)
        {
            if (prefab == null)
                return null;

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = new Vector3(p.x, (y ?? Ground(p)) + yOffset, p.y);
            go.transform.rotation = Quaternion.Euler(tilt?.x ?? 0f, yaw, tilt?.z ?? 0f);

            if (!Mathf.Approximately(scale, 1f))
                go.transform.localScale = Vector3.one * scale;

            return go;
        }

        /// <summary>Lowest ground under a footprint, so buildings never float (their plinths reach 3 m down).</summary>
        static float FootprintY(Vector2 c, Vector2 fwd, float width, float depth)
        {
            Vector2 right = new Vector2(fwd.y, -fwd.x);
            float y = Ground(c);

            for (int i = -1; i <= 1; i += 2)
                for (int j = -1; j <= 1; j += 2)
                    y = Mathf.Min(y, Ground(c + right * (width * 0.5f * i) + fwd * (depth * 0.5f * j)));

            return y;
        }

        static float RoadDistance(Vector2 p)
        {
            float best = float.MaxValue;

            foreach (List<Vector2> road in roads)
                for (int i = 0; i < road.Count - 1; i++)
                    best = Mathf.Min(best, DistToSegment(p, road[i], road[i + 1], out _));

            return best;
        }

        static void Spawn(Transform parent, string area, Vector2 p)
        {
            var go = new GameObject($"Spawn ({area})");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(p.x, Ground(p) + 0.5f, p.y);
            spawns.Add(go.transform);
        }

        static Vector2 RandomIn(Area a, float min, float max)
        {
            float ang = rng.F(0f, Mathf.PI * 2f), d = Mathf.Sqrt(rng.F(min * min / (max * max), 1f)) * max;
            return a.c + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * d;
        }

        // ================================================================ cities

        class CityPlan
        {
            public Area area;
            public List<Building> houses;
            public List<Building> ruins;
            public float ruinChance, rubbleChance;
            public float plaza;
            public List<(Vector2 local, float radius)> reserved = new List<(Vector2, float)>();
            public bool canals;
            public GameObject[] rubble;
        }

        const float Block = 30f, Street = 10f, Pitch = Block + Street;

        /// <summary>Lays out a street grid of blocks lined with townhouses facing the streets.</summary>
        static void BuildBlocks(CityPlan plan, Transform parent)
        {
            Area a = plan.area;
            int n = Mathf.CeilToInt(a.r / Pitch) + 1;

            for (int gx = -n; gx < n; gx++)
            {
                for (int gz = -n; gz < n; gz++)
                {
                    // Streets on the grid lines (one runs through the centre to the gate); blocks between.
                    Vector2 local = new Vector2((gx + 0.5f) * Pitch, (gz + 0.5f) * Pitch);

                    if (local.magnitude > a.r - 10f || local.magnitude < plan.plaza + Block * 0.5f)
                        continue;

                    // Each side of the block, walking clockwise, starting past the corner the previous side filled.
                    Vector2[] normals = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };

                    for (int s = 0; s < 4; s++)
                    {
                        Vector2 nrm = normals[s];
                        Vector2 tan = new Vector2(nrm.y, -nrm.x);
                        float cursor = -Block * 0.5f + 9f;

                        while (cursor < Block * 0.5f - 2f)
                        {
                            bool ruin = plan.ruins != null && rng.Chance(plan.ruinChance);
                            Building b = rng.Pick(ruin ? plan.ruins : plan.houses);

                            if (cursor + b.width > Block * 0.5f + 1f)
                                break;

                            if (rng.Chance(0.08f))
                            {
                                cursor += 2.5f;   // alley
                                continue;
                            }

                            float depth = Mathf.Min(b.depth, Block * 0.5f);
                            Vector2 hl = local + nrm * (Block * 0.5f - depth * 0.5f) + tan * (cursor + b.width * 0.5f);
                            cursor += b.width + 0.05f;

                            if (plan.reserved.Any(r => Vector2.Distance(hl, r.local) < r.radius))
                                continue;

                            Vector2 world = ToWorld(a, hl);

                            if (RoadDistance(world) < depth * 0.5f + 4f)
                                continue;

                            Vector2 fwd = Rotate(nrm, a.yaw);
                            float yaw = a.yaw + Yaw(nrm);

                            if (plan.rubble != null && rng.Chance(plan.rubbleChance))
                            {
                                Place(rng.Pick(plan.rubble), parent, world, yaw, -0.2f);   // collapsed house
                                continue;
                            }

                            Place(b.prefab, parent, world, yaw, 0f, null, FootprintY(world, fwd, b.width, depth) - 0.05f);
                        }
                    }
                }
            }
        }

        static Vector2 Rotate(Vector2 v, float yawDeg) => GridRight(yawDeg) * v.x + GridForward(yawDeg) * v.y;

        /// <summary>Street furniture at block corners and along the main avenue.</summary>
        static void StreetDressing(Area a, Transform parent, float lampChance, GameObject lamp, GameObject[] clutter, float clutterPerBlock)
        {
            int n = Mathf.CeilToInt(a.r / Pitch) + 1;

            for (int gx = -n; gx <= n; gx++)
            {
                for (int gz = -n; gz <= n; gz++)
                {
                    Vector2 corner = new Vector2(gx * Pitch, gz * Pitch);

                    if (corner.magnitude > a.r - 5f)
                        continue;

                    if (rng.Chance(lampChance))
                    {
                        Vector2 off = new Vector2(rng.Sign(), rng.Sign()) * (Street * 0.5f - 0.8f);
                        Place(lamp, parent, ToWorld(a, corner + off), a.yaw + rng.Pick(new[] { 0f, 90f, 180f, 270f }));
                    }

                    for (int i = 0; i < Mathf.FloorToInt(clutterPerBlock + rng.F(0f, 1f)); i++)
                    {
                        // Somewhere along the street leaving this corner.
                        bool alongX = rng.Chance(0.5f);
                        Vector2 p = corner + (alongX ? new Vector2(rng.F(6f, Pitch - 6f), rng.F(-3f, 3f)) : new Vector2(rng.F(-3f, 3f), rng.F(6f, Pitch - 6f)));

                        if (p.magnitude > a.r - 5f)
                            continue;

                        Place(rng.Pick(clutter), parent, ToWorld(a, p), rng.F(0f, 360f));
                    }
                }
            }
        }

        static void CityWall(Area a, Transform parent, float radius, int segments, GameObject wall, GameObject broken, GameObject tower, GameObject gate,
                             float brokenChance, float missingChance, params Vector2[] gates)
        {
            float step = 360f / segments;
            var gateIdx = new HashSet<int>();

            foreach (Vector2 g in gates)
            {
                float ang = Yaw(g - a.c);
                gateIdx.Add(Mathf.RoundToInt(Mathf.Repeat(ang, 360f) / step) % segments);
            }

            for (int i = 0; i < segments; i++)
            {
                float ang = i * step;
                Vector2 dir = new Vector2(Mathf.Sin(ang * Mathf.Deg2Rad), Mathf.Cos(ang * Mathf.Deg2Rad));
                Vector2 p = a.c + dir * radius;

                if (gateIdx.Contains(i))
                {
                    if (gate != null)
                        Place(gate, parent, p, ang, 0f, null, Ground(p) - 0.1f);
                    continue;
                }

                if (gateIdx.Contains((i + 1) % segments) || gateIdx.Contains((i + segments - 1) % segments))
                {
                    if (gate == null)
                        continue;   // open approach for unwalled gaps
                }

                if (rng.Chance(missingChance))
                    continue;

                GameObject piece = rng.Chance(brokenChance) ? broken : wall;
                Place(piece, parent, p, ang, 0f, null, Ground(p) - 0.2f);

                if (i % 4 == 2 && !rng.Chance(missingChance))
                {
                    float ta = (i + 0.5f) * step;
                    Vector2 tp = a.c + new Vector2(Mathf.Sin(ta * Mathf.Deg2Rad), Mathf.Cos(ta * Mathf.Deg2Rad)) * radius;
                    Place(tower, parent, tp, ta, 0f, null, Ground(tp) - 0.2f);
                }
            }
        }

        static void BuildHaven(List<Building> houses, Building cathedral, GameObject clock, GameObject statue, GameObject well,
                               GameObject wall, GameObject tower, GameObject gate, Kit kit)
        {
            Area a = haven;
            Transform root = a.root;
            var plan = new CityPlan { area = a, houses = houses, plaza = 38f };

            Vector2 cathLocal = new Vector2(0, -(plan.plaza + cathedral.depth * 0.5f - 6f));
            plan.reserved.Add((cathLocal, cathedral.depth * 0.55f + 4f));
            plan.reserved.Add((new Vector2(26, 18), 9f));
            plan.reserved.Add((new Vector2(20, a.r - 22f), 18f));

            BuildBlocks(plan, Group(root, "Houses"));

            Transform landmarks = Group(root, "Landmarks");
            Place(cathedral.prefab, landmarks, ToWorld(a, cathLocal), a.yaw, 0f, null, Ground(ToWorld(a, cathLocal)) - 0.1f);
            Place(clock, landmarks, ToWorld(a, new Vector2(26, 18)), a.yaw + 45f);
            Place(statue, landmarks, ToWorld(a, new Vector2(0, 8)), a.yaw);
            Place(well, landmarks, ToWorld(a, new Vector2(-18, 14)), a.yaw);

            Transform corps = Group(root, "Corps HQ");
            Vector2 hq = new Vector2(20, a.r - 22f);
            Place(kit.barracks, corps, ToWorld(a, hq), a.yaw - 90f);
            Place(kit.bonfire, corps, ToWorld(a, new Vector2(-12, a.r - 8f)), 0f);

            for (int i = 0; i < 4; i++)
                Place(kit.banner, corps, ToWorld(a, new Vector2(-6f + i * 4f, a.r + 5f)), a.yaw);

            for (int i = 0; i < 6; i++)
                Place(kit.bodyBag, corps, ToWorld(a, new Vector2(-22f + i * 1.1f, a.r - 22f)), a.yaw + rng.F(-8f, 8f));

            for (int i = 0; i < 6; i++)
                Place(rng.Pick(new[] { kit.crate, kit.barrel }), corps, ToWorld(a, new Vector2(30f + rng.F(-4f, 4f), a.r - 6f + rng.F(-3f, 3f))), rng.F(0, 360));

            // Lit plaza: a ring of lamps.
            for (int i = 0; i < 10; i++)
            {
                float ang = i * 36f * Mathf.Deg2Rad;
                Place(kit.lampLit, landmarks, ToWorld(a, new Vector2(Mathf.Sin(ang), Mathf.Cos(ang)) * (plan.plaza - 4f)), a.yaw + i * 36f);
            }

            StreetDressing(a, Group(root, "Streets"), 0.45f, kit.lampLit, new[] { kit.crate, kit.barrel, kit.cart, kit.barrel }, 0.5f);

            Vector2 gateMain = Gate(a, outpost.c, 163f), gateNorth = Gate(a, parish.c, 163f);
            CityWall(a, Group(root, "Walls"), 163f, 64, wall, wall, tower, gate, 0f, 0f, gateMain, gateNorth);

            // Corps defences outside the main gate.
            Transform def = Group(root, "Gate Defences");
            Vector2 outward = (gateMain - a.c).normalized, side = new Vector2(outward.y, -outward.x);

            for (int i = -3; i <= 3; i++)
            {
                if (Mathf.Abs(i) < 1)
                    continue;

                Vector2 p = gateMain + outward * 14f + side * (i * 4.2f);
                Place(kit.sandbags, def, p, Yaw(outward));
                Place(kit.hedgehog, def, gateMain + outward * 26f + side * (i * 5f + rng.F(-1f, 1f)), rng.F(0, 360));
            }

            Place(kit.flood, def, gateMain + outward * 8f + side * 8f, Yaw(outward));
            Place(kit.flood, def, gateMain + outward * 8f - side * 8f, Yaw(outward));
        }

        static void BuildFallen(List<Building> houses, List<Building> ruins, Building cathedral, GameObject statue,
                                GameObject wall, GameObject broken, GameObject tower, Kit kit)
        {
            Area a = fallen;
            Transform root = a.root;
            var plan = new CityPlan { area = a, houses = houses, ruins = ruins, ruinChance = 0.45f, plaza = 48f, rubble = kit.rubble, rubbleChance = 0.1f };

            Vector2 cathLocal = new Vector2(0, -(plan.plaza + cathedral.depth * 0.5f - 8f));
            plan.reserved.Add((cathLocal, cathedral.depth * 0.55f + 6f));
            BuildBlocks(plan, Group(root, "Houses"));

            Transform landmarks = Group(root, "Landmarks");
            Place(cathedral.prefab, landmarks, ToWorld(a, cathLocal), a.yaw, 0f, null, Ground(ToWorld(a, cathLocal)) - 0.1f);
            Place(statue, landmarks, ToWorld(a, new Vector2(-20, 10)), a.yaw + 20f, 0f, new Vector3(0, 0, 6f));
            Place(statue, landmarks, ToWorld(a, new Vector2(20, 10)), a.yaw - 20f);

            // The plaza: corpse pyres, coffins, rubble.
            Transform plaza = Group(root, "Plaza of Pyres");

            for (int i = 0; i < 5; i++)
                Place(kit.pyre, plaza, ToWorld(a, new Vector2(rng.F(-30, 30), rng.F(-10, 35))), rng.F(0, 360));

            for (int i = 0; i < 24; i++)
            {
                float ang = rng.F(0, Mathf.PI * 2f);
                Vector2 p = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * rng.F(10f, plan.plaza - 4f);
                Place(rng.Chance(0.4f) ? kit.coffinOpen : kit.coffin, plaza, ToWorld(a, p), rng.F(0, 360));
            }

            for (int i = 0; i < 8; i++)
                Place(rng.Pick(kit.rubble), plaza, ToWorld(a, new Vector2(rng.F(-40, 40), rng.F(-40, 40))), rng.F(0, 360));

            StreetDressing(a, Group(root, "Streets"), 0.35f, kit.lampDead,
                new[] { kit.coffin, kit.coffinOpen, kit.cart, kit.barricade, kit.rubble[1], kit.rubble[2], kit.barrel, kit.gibbet }, 1.2f);

            // A few lamps somebody still keeps burning.
            for (int i = 0; i < 6; i++)
                Place(kit.lampLit, plaza, ToWorld(a, new Vector2(rng.F(-60, 60), rng.F(-60, 60))), rng.F(0, 360));

            CityWall(a, Group(root, "Ruined Walls"), 183f, 72, wall, broken, tower, null, 0.4f, 0.2f,
                Gate(a, outpost.c, 183f), Gate(a, graves.c, 183f), Gate(a, mire.c, 183f));

            for (int i = 0; i < 30; i++)
                Spawn(SpawnParent(), "Varnholm", ToWorld(a, new Vector2(rng.F(-a.r, a.r), rng.F(-a.r, a.r)) * 0.8f));
        }

        static void BuildDrowned(List<Building> houses, Building chapel, GameObject statue, GameObject well, Kit kit)
        {
            Area a = drowned;
            Transform root = a.root;
            var plan = new CityPlan { area = a, houses = houses, plaza = 32f, canals = true };

            Vector2 chapelLocal = new Vector2(0, -(plan.plaza + chapel.depth * 0.5f - 4f));
            plan.reserved.Add((chapelLocal, chapel.depth * 0.55f + 4f));
            BuildBlocks(plan, Group(root, "Houses"));

            Transform landmarks = Group(root, "Landmarks");
            Place(chapel.prefab, landmarks, ToWorld(a, chapelLocal), a.yaw, 0f, null, Ground(ToWorld(a, chapelLocal)) - 0.1f);
            Place(statue, landmarks, ToWorld(a, new Vector2(0, 8)), a.yaw);
            Place(well, landmarks, ToWorld(a, new Vector2(16, -6)), a.yaw);

            // Water fills the canals.
            Place(kit.waterCity, landmarks, a.c, a.yaw, 0f, null, a.target - 1.3f);

            // Quays along every canal, bridges where streets cross them.
            Transform canals = Group(root, "Canals");
            int n = Mathf.CeilToInt(a.r / Pitch) + 1;

            for (int k = -n; k <= n; k++)
            {
                float x = k * Pitch;

                if ((k & 1) == 0 || Mathf.Abs(x) > a.r)
                    continue;

                for (float z = -a.r; z <= a.r; z += 8f)
                {
                    Vector2 l = new Vector2(x, z);

                    if (l.magnitude > a.r + 5f)
                        continue;

                    for (int s = -1; s <= 1; s += 2)
                        Place(kit.quay, canals, ToWorld(a, l + new Vector2(s * 5.6f, 0)), a.yaw + 90f, 0f, null, a.target + 0.05f);
                }

                for (int m = -n; m <= n; m++)
                {
                    Vector2 l = new Vector2(x, m * Pitch);

                    if (l.magnitude > a.r)
                        continue;

                    Place(kit.bridge, canals, ToWorld(a, l), a.yaw + 90f, 0f, null, a.target - 0.4f);
                }
            }

            StreetDressing(a, Group(root, "Streets"), 0.3f, kit.lampLit, new[] { kit.crate, kit.barrel, kit.cart, kit.coffin, kit.lampDead }, 0.6f);

            for (int i = 0; i < 15; i++)
                Spawn(SpawnParent(), "Lanthorn Wharf", ToWorld(a, new Vector2(rng.F(-a.r, a.r), rng.F(-a.r, a.r)) * 0.8f));
        }

        static Transform spawnParent;
        static Transform SpawnParent() => spawnParent;

        // ================================================================ the wilds

        static void BuildOutpost(Kit kit)
        {
            Area a = outpost;
            Transform root = a.root;
            const float ring = 36f;

            // Gaps in the sandbag ring where roads enter.
            var gapDirs = roads.Where(r => Vector2.Distance(r[0], a.c) < 1f || Vector2.Distance(r[r.Count - 1], a.c) < 1f)
                               .Select(r => Vector2.Distance(r[0], a.c) < 1f ? r[Mathf.Min(3, r.Count - 1)] : r[Mathf.Max(0, r.Count - 4)])
                               .Select(p => (p - a.c).normalized).ToList();

            Transform walls = Group(root, "Perimeter");
            int segs = Mathf.RoundToInt(2f * Mathf.PI * ring / 4f);

            for (int i = 0; i < segs; i++)
            {
                float ang = i * 360f / segs;
                Vector2 dir = new Vector2(Mathf.Sin(ang * Mathf.Deg2Rad), Mathf.Cos(ang * Mathf.Deg2Rad));

                if (gapDirs.Any(g => Vector2.Dot(g, dir) > 0.985f))
                    continue;

                Place(kit.sandbags, walls, a.c + dir * ring, ang);
            }

            for (int i = 0; i < 4; i++)
            {
                float ang = 45f + i * 90f;
                Vector2 dir = new Vector2(Mathf.Sin(ang * Mathf.Deg2Rad), Mathf.Cos(ang * Mathf.Deg2Rad));
                Place(kit.watchtower, walls, a.c + dir * (ring - 4f), ang);
                Place(kit.flood, walls, a.c + dir * (ring - 9f) + new Vector2(dir.y, -dir.x) * 6f, ang);
            }

            Transform camp = Group(root, "Camp");
            Place(kit.bunker, camp, a.c + new Vector2(0, 14), 180f);

            for (int x = -1; x <= 1; x++)
                for (int z = -1; z <= 0; z++)
                    Place(kit.tent, camp, a.c + new Vector2(x * 9f, z * 10f - 4f), 180f + rng.F(-4f, 4f));

            for (int i = 0; i < 4; i++)
                Place(kit.banner, camp, a.c + new Vector2(-12f + i * 8f, 24f), 180f);

            for (int i = 0; i < 8; i++)
                Place(kit.bodyBag, camp, a.c + new Vector2(18f, -14f + i * 1.1f), 90f + rng.F(-6f, 6f));

            for (int i = 0; i < 18; i++)
                Place(rng.Pick(new[] { kit.crate, kit.crate, kit.barrel }), camp, a.c + new Vector2(rng.F(-25, 25), rng.F(-25, 25)), rng.F(0, 360));

            Place(kit.bonfire, camp, a.c + new Vector2(-16, 4), 0f);

            // Outer defences.
            Transform outer = Group(root, "Defences");

            for (int i = 0; i < 34; i++)
            {
                Vector2 p = RandomIn(a, ring + 8f, ring + 24f);

                if (RoadDistance(p) < 6f)
                    continue;

                Place(rng.Chance(0.7f) ? kit.hedgehog : kit.stakes, outer, p, Yaw(p - a.c) + rng.F(-20f, 20f));
            }
        }

        static void BuildForest(Kit kit)
        {
            Area a = forest;
            Transform trees = Group(a.root, "Dead Trees");
            var placed = new List<Vector2>();

            for (int tries = 0; tries < 3000 && placed.Count < 420; tries++)
            {
                Vector2 p = RandomIn(a, 40f, a.r);

                if (RoadDistance(p) < 6f || placed.Any(q => (q - p).sqrMagnitude < 36f))
                    continue;

                placed.Add(p);
                Place(rng.Pick(kit.trees), trees, p, rng.F(0, 360), -0.3f, new Vector3(rng.F(-6, 6), 0, rng.F(-6, 6)), null, rng.F(0.8f, 1.3f));
            }

            Transform dressing = Group(a.root, "Dressing");

            for (int i = 0; i < 40; i++)
                Place(rng.Pick(kit.rocks), dressing, RandomIn(a, 40f, a.r), rng.F(0, 360), -0.4f, null, null, rng.F(0.6f, 1.4f));

            // Gibbets line the paths through the wood.
            var path = roads.SelectMany(r => Resample(r, 25f)).Where(q => Vector2.Distance(q, a.c) < a.r && Vector2.Distance(q, a.c) > 45f).ToList();

            foreach (Vector2 q in path)
            {
                if (!rng.Chance(0.5f))
                    continue;

                Vector2 side = new Vector2(rng.Sign() * 5.5f, rng.F(-2f, 2f));
                Place(kit.gibbet, dressing, q + side, rng.F(0, 360));
            }

            for (int i = 0; i < 6; i++)
                Place(rng.Pick(kit.bones), dressing, RandomIn(a, 50f, a.r * 0.8f), rng.F(0, 360), -0.2f);

            // The clearing: a ring of standing stones around the Antlered Hollow's lair.
            Transform arena = Group(a.root, "Hollow Clearing (Boss Arena)");

            for (int i = 0; i < 11; i++)
            {
                float ang = i * Mathf.PI * 2f / 11f;
                Place(rng.Pick(kit.monoliths), arena, a.c + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * 30f, rng.F(0, 360), -0.5f, new Vector3(rng.F(-5, 5), 0, rng.F(-5, 5)));
            }

            for (int i = 0; i < 4; i++)
                Place(rng.Pick(kit.bones), arena, RandomIn(a, 8f, 24f), rng.F(0, 360), -0.2f);

            for (int i = 0; i < 15; i++)
                Spawn(SpawnParent(), "Hollow Wood", RandomIn(a, 50f, a.r));
        }

        static void BuildGraves(Kit kit, GameObject statue)
        {
            Area a = graves;
            Transform root = a.root;
            float yaw = rng.F(0f, 90f);
            var g = new Area { c = a.c, yaw = yaw };
            const float hw = 55f, hd = 45f;

            Transform stones = Group(root, "Graves");

            for (float x = -hw + 4f; x < hw - 3f; x += 3f)
            {
                for (float z = -hd + 4f; z < hd - 3f; z += 2.6f)
                {
                    Vector2 l = new Vector2(x + rng.F(-0.3f, 0.3f), z);
                    Vector2 p = ToWorld(g, l);

                    if (rng.Chance(0.22f) || l.magnitude < 9f || RoadDistance(p) < 5f)
                        continue;

                    float lean = rng.Chance(0.15f) ? rng.F(-25f, 25f) : rng.F(-6f, 6f);
                    Place(rng.Pick(kit.tombs), stones, p, yaw + rng.F(-8f, 8f), -0.1f, new Vector3(lean, 0, rng.F(-5f, 5f)));
                }
            }

            Transform dressing = Group(root, "Dressing");
            Place(statue, dressing, a.c, yaw);

            for (int i = 0; i < 10; i++)
                Place(kit.coffinOpen, dressing, ToWorld(g, new Vector2(rng.F(-hw, hw), rng.F(-hd, hd)) * 0.8f), rng.F(0, 360), -0.2f);

            for (int i = 0; i < 8; i++)
                Place(rng.Pick(kit.trees), dressing, ToWorld(g, new Vector2(rng.F(-hw, hw), rng.F(-hd, hd))), rng.F(0, 360), -0.3f);

            for (int i = 0; i < 4; i++)
                Place(kit.lampDead, dressing, ToWorld(g, new Vector2(rng.F(-hw, hw), rng.F(-hd, hd)) * 0.7f), rng.F(0, 360));

            // Iron fence around it, open where the road passes.
            Transform fence = Group(root, "Fence");
            Vector2[] corners = { new Vector2(-hw, -hd), new Vector2(hw, -hd), new Vector2(hw, hd), new Vector2(-hw, hd) };

            for (int c = 0; c < 4; c++)
            {
                Vector2 c0 = corners[c], c1 = corners[(c + 1) % 4];
                float len = Vector2.Distance(c0, c1);
                Vector2 dir = (c1 - c0) / len;

                for (float t = 2f; t < len; t += 4f)
                {
                    Vector2 p = ToWorld(g, c0 + dir * t);

                    if (RoadDistance(p) < 6f)
                        continue;

                    Place(kit.fence, fence, p, yaw + Yaw(dir) - 90f);
                }
            }

            for (int i = 0; i < 10; i++)
                Spawn(SpawnParent(), "Field of Graves", ToWorld(g, new Vector2(rng.F(-hw, hw), rng.F(-hd, hd))));
        }

        static void BuildMire(Kit kit, List<Building> ruins)
        {
            Area a = mire;
            Transform root = a.root;
            Place(kit.waterMire, root, a.c, rng.F(0, 360), 0f, null, a.target + 0.6f);

            Transform life = Group(root, "Dead Growth");

            for (int i = 0; i < 160; i++)
                Place(kit.reeds, life, RandomIn(a, 0f, a.r * 1.1f), rng.F(0, 360), -0.3f, null, null, rng.F(0.8f, 1.5f));

            for (int i = 0; i < 45; i++)
                Place(rng.Pick(kit.trees), life, RandomIn(a, 0f, a.r * 1.1f), rng.F(0, 360), -0.8f, new Vector3(rng.F(-14, 14), 0, rng.F(-14, 14)), null, rng.F(0.7f, 1.1f));

            for (int i = 0; i < 6; i++)
                Place(rng.Pick(kit.bones), life, RandomIn(a, 0f, a.r), rng.F(0, 360), -0.3f);

            for (int i = 0; i < 6; i++)
                Place(rng.Pick(kit.flesh), life, RandomIn(a, 0f, a.r), rng.F(0, 360), -0.4f);

            for (int i = 0; i < 15; i++)
                Place(rng.Pick(kit.rocks), life, RandomIn(a, 0f, a.r * 1.2f), rng.F(0, 360), -0.5f);

            // Sunken houses.
            for (int i = 0; i < 4; i++)
            {
                Vector2 p = RandomIn(a, 20f, a.r * 0.8f);
                Place(rng.Pick(ruins).prefab, life, p, rng.F(0, 360), -1.8f, new Vector3(rng.F(-6, 6), 0, rng.F(-6, 6)));
            }

            for (int i = 0; i < 10; i++)
                Spawn(SpawnParent(), "Weeping Mire", RandomIn(a, 0f, a.r));
        }

        static void BuildMaw(Kit kit)
        {
            Area a = maw;
            Transform root = a.root;

            for (int i = 0; i < 16; i++)
                Place(rng.Pick(kit.bones), root, RandomIn(a, 0f, a.r * 0.8f), rng.F(0, 360), -0.3f, null, null, rng.F(0.8f, 1.6f));

            for (int i = 0; i < 34; i++)
            {
                Vector2 p = RandomIn(a, a.r * 0.6f, a.r * 1.15f);
                Vector2 inward = (a.c - p).normalized;
                // Spikes lean in over the pit.
                Quaternion q = Quaternion.FromToRotation(Vector3.up, new Vector3(inward.x * 0.6f, 1f, inward.y * 0.6f));
                GameObject s = Place(rng.Pick(kit.spikes), root, p, 0f, -0.3f);
                if (s != null) s.transform.rotation = q * Quaternion.Euler(0, rng.F(0, 360), 0);
            }

            for (int i = 0; i < 10; i++)
                Place(rng.Pick(kit.flesh), root, RandomIn(a, 0f, a.r), rng.F(0, 360), -0.4f, null, null, rng.F(1f, 2f));

            for (int i = 0; i < 4; i++)
                Place(rng.Pick(kit.monoliths), root, RandomIn(a, a.r, a.r * 1.3f), rng.F(0, 360), -0.5f);

            for (int i = 0; i < 10; i++)
                Spawn(SpawnParent(), "The Maw", RandomIn(a, 0f, a.r));
        }

        // ================================================================ the Haunted Parish

        static GameObject PrepareParish()
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ParishModel);

            if (model == null)
                return null;

            var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
            go.transform.localScale = Vector3.one * 6f;   // as used in SampleScene

            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                if (t.name == "SkySphere")
                    t.gameObject.SetActive(false);

            // Fit the flattened ground to its size.
            Bounds b = new Bounds(go.transform.position, Vector3.zero);
            bool any = false;

            foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
            {
                if (!r.gameObject.activeInHierarchy)
                    continue;

                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }

            if (any)
            {
                float radius = Mathf.Clamp(Mathf.Max(b.extents.x, b.extents.z), 30f, 200f);
                parish.r = radius;
                parish.flat = radius + 10f;
            }

            return go;
        }

        static void PlaceParish(GameObject go)
        {
            if (go == null)
                return;

            go.transform.SetParent(parish.root, true);
            go.transform.position = new Vector3(parish.c.x, parish.target + 0.05f, parish.c.y);

            for (int i = 0; i < 8; i++)
                Spawn(SpawnParent(), "Grimwell Parish", RandomIn(parish, 10f, parish.r));
        }

        // ================================================================ roads & the viaduct

        static void BuildRoads(Transform root, Kit kit)
        {
            Transform dressing = Group(root, "Roadside");

            foreach (List<Vector2> road in roads)
            {
                List<Vector2> pts = Resample(road, 32f);

                for (int i = 1; i < pts.Count - 1; i++)
                {
                    Vector2 p = pts[i];

                    if (areas.Any(a => a.flat > 0f && Vector2.Distance(p, a.c) < a.flat) || DistToSegment(p, ravineA, ravineB, out _) < 55f)
                        continue;

                    Vector2 dir = (pts[i + 1] - pts[i - 1]).normalized;
                    Vector2 side = new Vector2(dir.y, -dir.x) * rng.Sign();
                    float roll = rng.F(0f, 1f);

                    if (roll < 0.28f) Place(kit.lampDead, dressing, p + side * 5f, Yaw(-side), 0f, new Vector3(rng.F(-6, 6), 0, rng.F(-6, 6)));
                    else if (roll < 0.36f) Place(kit.cart, dressing, p + side * 6f, Yaw(dir) + rng.F(-30, 30));
                    else if (roll < 0.42f) Place(kit.barricade, dressing, p + side * 1.5f, Yaw(side) + rng.F(-20, 20));
                    else if (roll < 0.5f) Place(kit.tombs[1], dressing, p + side * 6f, Yaw(-side), -0.1f, new Vector3(rng.F(-10, 10), 0, 0));
                    else if (roll < 0.54f) Place(kit.bodyBag, dressing, p + side * 4f, rng.F(0, 360));
                    else if (roll < 0.58f) Place(kit.gibbet, dressing, p + side * 6f, Yaw(-side));
                    else if (roll < 0.62f) Place(rng.Pick(kit.trees), dressing, p + side * rng.F(8f, 14f), rng.F(0, 360), -0.3f);

                    if (rng.Chance(0.12f))
                        Spawn(SpawnParent(), "Roads", p + side * 10f);
                }
            }

            BuildViaduct(root, kit);
        }

        static void BuildViaduct(Transform root, Kit kit)
        {
            // Find where the outpost-Varnholm road crosses the ravine.
            List<Vector2> road = roads[1];
            List<Vector2> pts = Resample(road, 2f);
            int cross = 0;
            float bestD = float.MaxValue;

            for (int i = 0; i < pts.Count; i++)
            {
                float d = DistToSegment(pts[i], ravineA, ravineB, out _);

                if (d < bestD) { bestD = d; cross = i; }
            }

            Vector2 c = pts[cross];
            Vector2 dir = (pts[Mathf.Min(pts.Count - 1, cross + 5)] - pts[Mathf.Max(0, cross - 5)]).normalized;

            // Deck height: the road level on the rims either side.
            float deck = 0.5f * (Ground(c - dir * 62f) + Ground(c + dir * 62f));
            Transform v = Group(root, "Ravine Viaduct");

            for (float t = -60f; t <= 60f; t += 20f)
                Place(kit.viaduct, v, c + dir * t, Yaw(dir), 0f, null, deck);

            for (float t = -50f; t <= 50f; t += 40f)
                Place(kit.lampDead, v, c + dir * t + new Vector2(dir.y, -dir.x) * 3.6f, Yaw(dir), 0f, null, deck);
        }

        // ================================================================ atmosphere

        static void BuildAtmosphere(Transform world)
        {
            Transform root = Group(world, "Lighting");

            var moonGo = new GameObject("Moonlight");
            moonGo.transform.SetParent(root, false);
            moonGo.transform.rotation = Quaternion.Euler(32f, -35f, 0f);
            Light moon = moonGo.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.color = new Color(0.55f, 0.62f, 0.8f);
            moon.intensity = 0.45f;
            moon.shadows = LightShadows.Soft;
            moon.shadowStrength = 0.85f;
            RenderSettings.sun = moon;

            Material sky = AssetDatabase.LoadAssetAtPath<Material>(SkyMaterial);

            if (sky != null)
                RenderSettings.skybox = sky;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = 0.011f;
            RenderSettings.fogColor = new Color(0.1f, 0.11f, 0.12f);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.17f, 0.18f, 0.23f);
            RenderSettings.ambientEquatorColor = new Color(0.11f, 0.11f, 0.12f);
            RenderSettings.ambientGroundColor = new Color(0.05f, 0.045f, 0.045f);
            RenderSettings.reflectionIntensity = 0.3f;

            string lightingPath = SceneFolder + "/PurgeTestWorld_Lighting.lighting";
            LightingSettings settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(lightingPath);

            if (settings == null)
            {
                settings = new LightingSettings { name = "PurgeTestWorld_Lighting" };
                AssetDatabase.CreateAsset(settings, lightingPath);
            }

            settings.bakedGI = false;
            settings.realtimeGI = false;
            settings.autoGenerate = false;
            Lightmapping.lightingSettings = settings;
        }

        // ================================================================ actors

        static void PlacePlayerAndBosses(Transform world)
        {
            Transform actors = Group(world, "Actors");
            Vector2 gate = Gate(haven, outpost.c, 163f);
            Vector2 spawn = Vector2.Lerp(gate, haven.c, 0.2f);

            GameObject player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);

            if (player != null)
            {
                GameObject p = Place(player, null, spawn, Yaw(haven.c - gate), 1.2f);
                p.name = "Player (FPSController)";
            }
            else
            {
                var cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)) { tag = "MainCamera" };
                cam.transform.position = new Vector3(spawn.x, Ground(spawn) + 1.7f, spawn.y);
            }

            GameObject warden = AssetDatabase.LoadAssetAtPath<GameObject>(WardenPrefab);
            Place(warden, actors, ToWorld(fallen, new Vector2(0, -10)), fallen.yaw);

            GameObject elk = AssetDatabase.LoadAssetAtPath<GameObject>(ElkPrefab);
            Place(elk, actors, forest.c, rng.F(0, 360));
        }

        static void PlaceSpawns(Transform root)
        {
            foreach (Transform t in spawns)
                t.SetParent(root, true);

            // Optional: any enemy prefabs dropped in PurgeWorld/Prefabs/Enemies get placed on the spawn points.
            if (!AssetDatabase.IsValidFolder(EnemyFolder))
            {
                WorldPrefabs.EnsureFolder(EnemyFolder);
                return;
            }

            var enemies = AssetDatabase.FindAssets("t:Prefab", new[] { EnemyFolder })
                .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(g => g != null).ToList();

            if (enemies.Count == 0)
                return;

            Transform monsters = Group(root.parent, "Monsters");

            foreach (Transform t in spawns)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(rng.Pick(enemies), monsters);
                go.transform.position = t.position;
                go.transform.rotation = Quaternion.Euler(0, rng.F(0, 360), 0);
            }
        }

        // ================================================================ navigation

        static NavMeshSurface AddNavMeshSurface(Transform world)
        {
            var go = new GameObject("NavMesh");
            go.transform.SetParent(world, false);
            var surface = go.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            surface.overrideVoxelSize = true;
            surface.voxelSize = 0.3f;
            surface.overrideTileSize = true;
            surface.tileSize = 256;
            return surface;
        }

        static void BakeNavMesh(Transform world)
        {
            NavMeshSurface surface = AddNavMeshSurface(world);
            surface.BuildNavMesh();

            if (surface.navMeshData != null)
            {
                string path = SceneFolder + "/PurgeTestWorld_NavMesh.asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(surface.navMeshData, path);
                EditorUtility.SetDirty(surface);
            }
        }
    }
}
