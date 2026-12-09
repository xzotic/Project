using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace PurgeFPS.World
{
    /// <summary>
    /// Tools > Purge World > Export World to FBX
    ///
    /// Exports the generated world (buildings, props, walls, the Haunted Parish, water and the terrain
    /// converted to a mesh) to <project>/Exports/PurgeWorld.fbx for editing in Blender.
    /// Uses the FBX Exporter package (com.unity.formats.fbx), called by reflection so this file
    /// compiles even while the package is still installing.
    /// </summary>
    public static class WorldFbxExport
    {
        const string ScenePath = Palette.Root + "/Scenes/PurgeTestWorld.unity";
        const string WorldRoot = "PURGE WORLD";
        static readonly string[] Skip = { "Actors", "NavMesh", "Monster Spawn Points", "Monsters", "Lighting", "Terrain" };

        [MenuItem("Tools/Purge World/Export World to FBX")]
        static void ExportAll() => Export(false);

        [MenuItem("Tools/Purge World/Export World to FBX (one file per area)")]
        static void ExportSplit() => Export(true);

        static void Export(bool perArea)
        {
            MethodInfo exportMethod = FindExporter();

            if (exportMethod == null)
            {
                EditorUtility.DisplayDialog("Purge World",
                    "The FBX Exporter package (com.unity.formats.fbx) isn't installed yet.\n\n" +
                    "It was added to Packages/manifest.json: let Unity finish importing it, or install it from Window > Package Manager.", "OK");
                return;
            }

            if (!OpenWorldScene())
                return;

            GameObject world = GameObject.Find(WorldRoot);

            if (world == null)
            {
                EditorUtility.DisplayDialog("Purge World", $"No '{WorldRoot}' object in the scene. Generate the world first.", "OK");
                return;
            }

            string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Exports");
            Directory.CreateDirectory(folder);

            GameObject terrainMesh = null;

            try
            {
                EditorUtility.DisplayProgressBar("Purge World", "Converting terrain to a mesh", 0.1f);
                Terrain terrain = world.GetComponentInChildren<Terrain>();
                terrainMesh = terrain != null ? TerrainToMesh(terrain, world.transform) : null;

                var parts = new List<GameObject>();

                foreach (Transform child in world.transform)
                    if (!Skip.Contains(child.name) && child.gameObject.activeSelf)
                        parts.Add(child.gameObject);

                var written = new List<string>();

                if (perArea)
                {
                    if (terrainMesh != null)
                        parts.Insert(0, terrainMesh);

                    for (int i = 0; i < parts.Count; i++)
                    {
                        EditorUtility.DisplayProgressBar("Purge World", $"Exporting {parts[i].name}", 0.2f + 0.75f * i / parts.Count);
                        string file = Path.Combine(folder, "PurgeWorld_" + Safe(parts[i].name) + ".fbx");
                        Invoke(exportMethod, file, new Object[] { parts[i] });
                        written.Add(file);
                    }
                }
                else
                {
                    EditorUtility.DisplayProgressBar("Purge World", "Exporting the world (this can take a few minutes)", 0.3f);

                    if (terrainMesh != null)
                        parts.Insert(0, terrainMesh);

                    string file = Path.Combine(folder, "PurgeWorld.fbx");
                    Invoke(exportMethod, file, parts.Cast<Object>().ToArray());
                    written.Add(file);
                }

                Debug.Log("[Purge World] Exported:\n" + string.Join("\n", written));
                EditorUtility.RevealInFinder(written[0]);
            }
            finally
            {
                if (terrainMesh != null)
                {
                    Mesh m = terrainMesh.GetComponent<MeshFilter>().sharedMesh;
                    Object.DestroyImmediate(terrainMesh);
                    Object.DestroyImmediate(m);
                }

                EditorUtility.ClearProgressBar();
            }
        }

        static MethodInfo FindExporter()
        {
            Type t = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.Formats.Fbx.Exporter.ModelExporter", false))
                .FirstOrDefault(x => x != null);

            return t?.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "ExportObjects" && m.GetParameters().Length >= 2
                                     && m.GetParameters()[0].ParameterType == typeof(string)
                                     && m.GetParameters()[1].ParameterType == typeof(Object[]));
        }

        static void Invoke(MethodInfo method, string file, Object[] objects)
        {
            ParameterInfo[] ps = method.GetParameters();
            var args = new object[ps.Length];
            args[0] = file;
            args[1] = objects;

            for (int i = 2; i < ps.Length; i++)
                args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : null;

            object result = method.Invoke(null, args);

            if (result == null)
                Debug.LogWarning($"[Purge World] FBX export may have failed: {file}");
        }

        static bool OpenWorldScene()
        {
            if (EditorSceneManager.GetActiveScene().path == ScenePath)
                return true;

            if (!File.Exists(Path.Combine(Path.GetDirectoryName(Application.dataPath), ScenePath)))
            {
                EditorUtility.DisplayDialog("Purge World", "PurgeTestWorld.unity doesn't exist yet. Run Tools > Purge World > Generate Test World first.", "OK");
                return false;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return false;

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return true;
        }

        static string Safe(string name)
        {
            string s = new string(name.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

            while (s.Contains("__"))
                s = s.Replace("__", "_");

            return s.Trim('_');
        }

        /// <summary>Full-resolution heightmap as a mesh (513x513 = 263k vertices), with a 0..1 UV and a dead-grass material.</summary>
        static GameObject TerrainToMesh(Terrain terrain, Transform parent)
        {
            TerrainData td = terrain.terrainData;
            int res = td.heightmapResolution;
            float[,] h = td.GetHeights(0, 0, res, res);
            Vector3 size = td.size;

            var verts = new Vector3[res * res];
            var uvs = new Vector2[res * res];

            for (int z = 0; z < res; z++)
            {
                for (int x = 0; x < res; x++)
                {
                    float u = x / (float)(res - 1), v = z / (float)(res - 1);
                    verts[z * res + x] = new Vector3(u * size.x, h[z, x] * size.y, v * size.z);
                    uvs[z * res + x] = new Vector2(u, v);
                }
            }

            var tris = new int[(res - 1) * (res - 1) * 6];
            int t = 0;

            for (int z = 0; z < res - 1; z++)
            {
                for (int x = 0; x < res - 1; x++)
                {
                    int i = z * res + x;
                    tris[t++] = i; tris[t++] = i + res; tris[t++] = i + 1;
                    tris[t++] = i + 1; tris[t++] = i + res; tris[t++] = i + res + 1;
                }
            }

            var mesh = new Mesh { name = "Terrain", indexFormat = IndexFormat.UInt32, vertices = verts, uv = uvs, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject("Terrain_Mesh", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.transform.position = terrain.transform.position;
            go.GetComponent<MeshFilter>().sharedMesh = mesh;

            Material mat = null;

            if (td.terrainLayers != null && td.terrainLayers.Length > 0 && td.terrainLayers[0].diffuseTexture != null)
            {
                Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(s) { name = "Terrain_DeadGrass" };
                mat.mainTexture = td.terrainLayers[0].diffuseTexture;
                mat.mainTextureScale = new Vector2(size.x / td.terrainLayers[0].tileSize.x, size.z / td.terrainLayers[0].tileSize.y);
            }

            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }
    }
}
