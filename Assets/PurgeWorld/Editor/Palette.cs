using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PurgeFPS.World
{
    /// <summary>
    /// The world's materials (URP Lit, matte, point-filtered textures). Created once in
    /// Assets/PurgeWorld/Materials and reused. Some reuse the Haunted Parish textures so the
    /// new buildings sit next to it naturally.
    /// </summary>
    public static class Palette
    {
        public class Mat
        {
            public Material material;
            public float tile;   // metres per texture repeat
        }

        public const string Root = "Assets/PurgeWorld";
        const string Tex = Root + "/Textures/";
        const string MatFolder = Root + "/Materials";
        const string Parish = "Assets/3D Assets/haunted-parish-ps1ps2-environment-mcpato/textures/";

        static readonly Dictionary<string, Mat> cache = new Dictionary<string, Mat>();

        // Stone & masonry
        public static Mat Stone => Get("Stone", Tex + "gothic_stone.png", 3f);
        public static Mat Ashlar => Get("Ashlar", Tex + "ashlar.png", 4f);
        public static Mat BrickDark => Get("BrickDark", Tex + "brick_dark.png", 2.5f);
        public static Mat Charred => Get("CharredStone", Tex + "charred_stone.png", 3f);
        public static Mat Plaster => Get("Plaster", Tex + "plaster.png", 4f);
        public static Mat PlasterGreen => Get("PlasterGreen", Tex + "plaster_green.png", 4f);
        public static Mat Concrete => Get("Concrete", Tex + "concrete.png", 4f);
        public static Mat Rock => Get("Rock", Tex + "rock_cliff.png", 6f);
        public static Mat Cobble => Get("Cobble", Tex + "cobblestone.png", 4f);
        public static Mat Flagstone => Get("Flagstone", Tex + "flagstone.png", 5f);

        // Roofs & wood
        public static Mat Slate => Get("Slate", Tex + "slate_roof.png", 3f);
        public static Mat SlateRed => Get("SlateRed", Tex + "slate_roof_red.png", 3f);
        public static Mat Shingle => Get("Shingle (Parish)", Parish + "roof1.png", 3f);
        public static Mat Siding => Get("Siding (Parish)", Parish + "wall1.png", 3f);
        public static Mat ParishWood => Get("Wood (Parish)", Parish + "wood1.png", 2.5f);
        public static Mat Planks => Get("Planks", Tex + "planks.png", 2.5f);
        public static Mat PlanksRotten => Get("PlanksRotten", Tex + "planks_rotten.png", 2.5f);
        public static Mat Bark => Get("Bark", Tex + "bark.png", 2f);

        // Metal, military
        public static Mat Iron => Get("Iron", Tex + "rusted_iron.png", 2f, metallic: 0.55f, smooth: 0.3f);
        public static Mat Corrugated => Get("Corrugated", Tex + "corrugated.png", 2.5f, metallic: 0.4f, smooth: 0.25f);
        public static Mat Sandbags => Get("Sandbags", Tex + "sandbags.png", 2.1f);
        public static Mat Canvas => Get("Canvas", Tex + "canvas_tarp.png", 3f, doubleSided: true);

        // Grim
        public static Mat Bone => Get("Bone", Tex + "bone.png", 1.5f);
        public static Mat Flesh => Get("FleshGrowth", Tex + "flesh_growth.png", 2f, smooth: 0.55f);
        public static Mat Reeds => Get("DeadReeds", Tex + "dead_reeds.png", 1f, doubleSided: true, cutout: true);
        public static Mat WaterMurky => Get("WaterMurky", Tex + "water_murky.png", 8f, smooth: 0.9f);
        public static Mat WaterBlood => Get("WaterBlood", Tex + "water_blood.png", 8f, smooth: 0.9f);

        // Cards (0..1 UVs)
        public static Mat WindowLit => Get("WindowLit", Tex + "window_lit.png", 1f, emissionMap: Tex + "window_lit_emit.png", emission: new Color(1.4f, 1.1f, 0.8f));
        public static Mat WindowDark => Get("WindowDark", Tex + "window_dark.png", 1f, smooth: 0.6f);
        public static Mat WindowBoarded => Get("WindowBoarded", Tex + "window_boarded.png", 1f);
        public static Mat Door => Get("DoorGothic", Tex + "door_gothic.png", 1f);
        public static Mat Banner => Get("CorpsBanner", Tex + "corps_banner.png", 1f, doubleSided: true);
        public static Mat Clock => Get("ClockFace", Tex + "clock_face.png", 1f);
        public static Mat LampGlass => Get("LampGlass", Tex + "lamp_glow.png", 1f, emissionMap: Tex + "lamp_glow.png", emission: new Color(3f, 2.2f, 1.2f));
        public static Mat LampDead => Get("LampGlassDead", Tex + "window_dark.png", 1f, smooth: 0.7f);
        public static Mat Embers => Get("Embers", Tex + "embers.png", 1.5f, emissionMap: Tex + "embers.png", emission: new Color(2.5f, 1.5f, 0.8f));
        public static Mat SlitDark => Get("SlitDark", null, 1f, color: new Color(0.02f, 0.02f, 0.02f));
        public static Mat Searchlight => Get("SearchlightGlass", null, 1f, color: new Color(0.9f, 0.95f, 1f), emission: new Color(4f, 4.2f, 4.5f));

        public static void Clear() => cache.Clear();

        static Mat Get(string name, string texturePath, float tile, float metallic = 0f, float smooth = 0.12f,
                       bool doubleSided = false, bool cutout = false, string emissionMap = null, Color? emission = null, Color? color = null)
        {
            if (cache.TryGetValue(name, out Mat cached) && cached.material != null)
                return cached;

            string path = $"{MatFolder}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool created = mat == null;

            if (created)
            {
                if (!AssetDatabase.IsValidFolder(MatFolder))
                    AssetDatabase.CreateFolder(Root, "Materials");

                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader) { name = name };
            }

            Texture2D tex = string.IsNullOrEmpty(texturePath) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);

            if (tex != null)
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetTexture("_MainTex", tex);
            }

            Color c = color ?? Color.white;
            mat.SetColor("_BaseColor", c);
            mat.SetColor("_Color", c);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smooth);

            // Matte PSX look: no specular highlights or environment reflections (except metal/water).
            bool shiny = metallic > 0f || smooth > 0.5f;
            mat.SetFloat("_SpecularHighlights", shiny ? 1f : 0f);
            mat.SetFloat("_EnvironmentReflections", shiny ? 1f : 0f);
            SetKeyword(mat, "_SPECULARHIGHLIGHTS_OFF", !shiny);
            SetKeyword(mat, "_ENVIRONMENTREFLECTIONS_OFF", !shiny);

            mat.SetFloat("_Cull", doubleSided ? 0f : 2f);
            mat.doubleSidedGI = doubleSided;

            mat.SetFloat("_AlphaClip", cutout ? 1f : 0f);
            mat.SetFloat("_Cutoff", 0.25f);
            SetKeyword(mat, "_ALPHATEST_ON", cutout);
            mat.renderQueue = cutout ? (int)UnityEngine.Rendering.RenderQueue.AlphaTest : -1;

            if (emission.HasValue)
            {
                Texture2D em = string.IsNullOrEmpty(emissionMap) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(emissionMap);
                mat.SetTexture("_EmissionMap", em);
                mat.SetColor("_EmissionColor", emission.Value);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
            }

            if (created)
                AssetDatabase.CreateAsset(mat, path);
            else
                EditorUtility.SetDirty(mat);

            var result = new Mat { material = mat, tile = tile };
            cache[name] = result;
            return result;
        }

        static void SetKeyword(Material mat, string keyword, bool on)
        {
            if (on) mat.EnableKeyword(keyword);
            else mat.DisableKeyword(keyword);
        }
    }
}
