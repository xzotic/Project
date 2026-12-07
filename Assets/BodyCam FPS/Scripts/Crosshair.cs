using UnityEngine;

namespace PurgeFPS
{
    /// <summary>
    /// A simple dot crosshair for melee. It only shows while a melee weapon is equipped.
    /// The swing sweeps out from the camera along its forward direction, so the dot sits at the screen center,
    /// which is exactly where the swing is aimed.
    ///
    /// It hides while locked on to an enemy (the lock-on marker takes over), while switching weapons and when dead.
    ///
    /// Put this on the player. Everything is found automatically.
    /// </summary>
    [AddComponentMenu("Player/Crosshair")]
    public class Crosshair : MonoBehaviour
    {
        [Header("REFERENCES (auto-found if empty)")]
        public BodycamWeaponSwitcher switcher;
        public BodycamPlayerHealth health;

        [Header("DOT")]
        public Color color = new Color(1f, 1f, 1f, 0.9f);
        public Color outlineColor = new Color(0f, 0f, 0f, 0.55f);

        [Tooltip("Dot diameter in pixels at 1080p.")]
        public float size = 5f;

        [Tooltip("Thin dark edge around the dot so it stays readable on bright surfaces. 0 = none.")]
        public float outlineThickness = 1f;

        [Header("HIDING")]
        public bool hideWhenLockedOn = true;
        public bool hideWhileSwitchingWeapons = true;
        public bool hideWhenDead = true;

        [Header("DISPLAY")]
        [Tooltip("If the game is shown through a RawImage (the low-res CRT setup), drag it here so the dot lines up with the picture. Leave empty for normal full-screen rendering.")]
        public RectTransform displayRect;

        Texture2D dotTexture;
        BodycamViewmodelMelee viewmelee;
        BodycamBodyMelee bodyMelee;
        float nextSearch;

        void Start()
        {
            if (switcher == null)
                switcher = FindFirstObjectByType<BodycamWeaponSwitcher>();

            if (health == null)
                health = GetComponent<BodycamPlayerHealth>();

            if (health == null)
                health = FindFirstObjectByType<BodycamPlayerHealth>();

            bodyMelee = FindFirstObjectByType<BodycamBodyMelee>();
            dotTexture = BuildDotTexture();
        }

        void OnDestroy()
        {
            if (dotTexture != null)
                Destroy(dotTexture);
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint)
                return;

            if (dotTexture == null || ShouldHide())
                return;

            Vector2 screen = ScreenCenter();
            float scale = Screen.height / 1080f;
            float dot = Mathf.Max(2f, size * scale);
            float outline = outlineThickness * scale;
            float x = screen.x;
            float y = Screen.height - screen.y;

            Color old = GUI.color;

            if (outline > 0f && outlineColor.a > 0f)
            {
                float outer = dot + outline * 2f;
                GUI.color = outlineColor;
                GUI.DrawTexture(new Rect(x - outer * 0.5f, y - outer * 0.5f, outer, outer), dotTexture);
            }

            GUI.color = color;
            GUI.DrawTexture(new Rect(x - dot * 0.5f, y - dot * 0.5f, dot, dot), dotTexture);
            GUI.color = old;
        }

        bool ShouldHide()
        {
            if (!MeleeEquipped())
                return true;

            if (hideWhenLockedOn && PlayerLockOn.IsActive)
                return true;

            if (hideWhenDead && health != null && health.IsIncapacitated)
                return true;

            if (hideWhileSwitchingWeapons && switcher != null && switcher.IsSwitching)
                return true;

            return false;
        }

        // True while a melee weapon is the equipped one (viewmodel melee or body melee).
        bool MeleeEquipped()
        {
            if (bodyMelee != null && bodyMelee.IsMeleeEquipped)
                return true;

            if (viewmelee != null && viewmelee.isActiveAndEnabled)
                return true;

            if (Time.unscaledTime < nextSearch)
                return false;

            nextSearch = Time.unscaledTime + 0.2f;
            viewmelee = null;

            foreach (BodycamViewmodelMelee candidate in FindObjectsByType<BodycamViewmodelMelee>(FindObjectsSortMode.None))
            {
                if (candidate.isActiveAndEnabled)
                {
                    viewmelee = candidate;
                    return true;
                }
            }

            return false;
        }

        Vector2 ScreenCenter()
        {
            if (displayRect != null)
            {
                // Overlay canvas: world corners are screen pixels. 0 = bottom-left, 2 = top-right.
                Vector3[] corners = new Vector3[4];
                displayRect.GetWorldCorners(corners);
                return new Vector2((corners[0].x + corners[2].x) * 0.5f, (corners[0].y + corners[2].y) * 0.5f);
            }

            return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        }

        /// <summary>A soft-edged white disc, drawn once at start and tinted when drawn.</summary>
        static Texture2D BuildDotTexture()
        {
            const int size = 32;
            float c = (size - 1) * 0.5f;
            float radius = size * 0.5f - 1f;

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(radius - d + 0.5f)));
                }
            }

            tex.Apply();
            return tex;
        }
    }
}