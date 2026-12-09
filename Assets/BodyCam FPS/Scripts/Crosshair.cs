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
    /// When an NPC can be talked to, the crosshair morphs into a "?" — whether or not the dot itself
    /// is currently visible (e.g. with a gun out the "?" fades in on its own). It still hides when dead.
    ///
    /// Put this on the player. Everything is found automatically.
    /// </summary>
    [AddComponentMenu("Player/Crosshair")]
    public class Crosshair : MonoBehaviour
    {
        [Header("REFERENCES (auto-found if empty)")]
        public BodycamWeaponSwitcher switcher;
        public BodycamPlayerHealth health;

        [Header("IMAGES")]
        [Tooltip("The normal crosshair image. Drawn centred on screen.")]
        public Texture2D dotImage;

        [Tooltip("Shown instead of the dot while an NPC can be talked to.")]
        public Texture2D questionMarkImage;

        [Tooltip("Tint multiplied over the images. White = the images' own colours.")]
        public Color color = Color.white;

        [Tooltip("Image size multiplier. 1 = the image's own pixel size at 1080p.")]
        [Min(0.05f)] public float dotSize = 0.35f;
        [Min(0.05f)] public float questionMarkSize = 2f;

        [Header("HIDING")]
        public bool hideWhenLockedOn = true;
        public bool hideWhileSwitchingWeapons = true;
        public bool hideWhenDead = true;

        [Header("INTERACT PROMPT")]
        [Tooltip("Morph the crosshair into a question mark while an NPC can be talked to.")]
        public bool showInteractPrompt = true;

        [Tooltip("Seconds the morph between dot and question mark takes.")]
        [Min(0.01f)] public float morphDuration = 0.15f;

        [Header("DISPLAY")]
        [Tooltip("If the game is shown through a RawImage (the low-res CRT setup), drag it here so the dot lines up with the picture. Leave empty for normal full-screen rendering.")]
        public RectTransform displayRect;

        BodycamViewmodelMelee viewmelee;
        BodycamBodyMelee bodyMelee;
        float nextSearch;
        float morph;          // 0 = dot, 1 = question mark

#if UNITY_EDITOR
        const string DotImageGuid = "be590666f10db3c409d6e43963705cbd";          // Crosshair_Dot.png
        const string QuestionImageGuid = "8894de7e7a5305844a835f68713d5363";     // Crosshair_Question_Mark.png

        // Fills in the bundled crosshair images when the fields are empty.
        void OnValidate()
        {
            if (dotImage == null)
                dotImage = LoadByGuid(DotImageGuid);

            if (questionMarkImage == null)
                questionMarkImage = LoadByGuid(QuestionImageGuid);
        }

        void Reset() => OnValidate();

        static Texture2D LoadByGuid(string guid)
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            return string.IsNullOrEmpty(path) ? null : UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
#endif

        void Start()
        {
            if (switcher == null)
                switcher = FindFirstObjectByType<BodycamWeaponSwitcher>();

            if (health == null)
                health = GetComponent<BodycamPlayerHealth>();

            if (health == null)
                health = FindFirstObjectByType<BodycamPlayerHealth>();

            bodyMelee = FindFirstObjectByType<BodycamBodyMelee>();

            if (dotImage == null || questionMarkImage == null)
                Debug.LogWarning("[Crosshair] Assign the Dot Image and Question Mark Image.", this);
        }

        void Update()
        {
            float target = ShowQuestionMark() ? 1f : 0f;
            morph = Mathf.MoveTowards(morph, target, Time.unscaledDeltaTime / morphDuration);
        }

        bool ShowQuestionMark()
        {
            if (!showInteractPrompt || !DialogueManager.CanInteractNow)
                return false;

            return !(hideWhenDead && health != null && health.IsIncapacitated);
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint)
                return;

            // The dot fades out as the "?" fades in. If the dot is hidden anyway, only the "?" shows.
            float dotWeight = ShouldHide() ? 0f : 1f - morph;

            if (dotWeight <= 0f && morph <= 0f)
                return;

            Vector2 screen = ScreenCenter();
            float scale = Screen.height / 1080f;
            float x = screen.x;
            float y = Screen.height - screen.y;
            Color old = GUI.color;

            // Each shrinks away / grows in (with a small overshoot) as they swap.
            if (dotWeight > 0f)
                DrawImage(dotImage, x, y, scale * dotSize * Mathf.Lerp(0.2f, 1f, dotWeight), dotWeight);

            if (morph > 0f)
                DrawImage(questionMarkImage, x, y, scale * questionMarkSize * Mathf.Lerp(0.2f, 1f, EaseOutBack(morph)), morph);

            GUI.color = old;
        }

        void DrawImage(Texture2D image, float x, float y, float scale, float alpha)
        {
            if (image == null)
                return;

            float w = image.width * scale;
            float h = image.height * scale;
            GUI.color = Fade(color, alpha);
            GUI.DrawTexture(new Rect(x - w * 0.5f, y - h * 0.5f, w, h), image);
        }

        static Color Fade(Color c, float weight)
        {
            c.a *= Mathf.Clamp01(weight);
            return c;
        }

        static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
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
    }
}
