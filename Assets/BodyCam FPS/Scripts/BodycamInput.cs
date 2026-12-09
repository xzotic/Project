using UnityEngine;
using UnityEngine.InputSystem;

namespace PurgeFPS
{
    /// <summary>
    /// Central input access for the project, backed by the Input Actions asset at
    /// Assets/Resources/InputSystem_Actions.inputactions. All bindings live in that asset —
    /// edit it (double-click in the Project window) to change controls.
    ///
    /// Maps:
    ///   Player   – gameplay (move, look, fire, aim, reload, sprint, dodge, weapons, melee...)
    ///   Dialogue – conversation navigation
    ///   Debug    – developer toggles (F2 / F9 / F10)
    ///   UI       – used by the EventSystem's InputSystemUIInputModule
    /// </summary>
    public static class BodycamInput
    {
        const string AssetResourcePath = "InputSystem_Actions";

        /// <summary>Multiplier applied to mouse delta to approximate the old Mouse X/Y axis values.</summary>
        public static float MouseDeltaScale = 0.1f;

        /// <summary>Gamepad right-stick look speed, in old "Mouse X" units per second at full tilt.</summary>
        public static float GamepadLookSpeed = 60f;

        /// <summary>Old Input Manager smoothing for Horizontal/Vertical.</summary>
        public static float AxisSensitivity = 3f;
        public static float AxisGravity = 3f;

        static InputActionAsset asset;
        static InputActionMap playerMap, dialogueMap, debugMap;

        static int smoothedFrame = -1;
        static Vector2 smoothedMove;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            // Supports "Enter Play Mode" without domain reload.
            asset = null;
            playerMap = dialogueMap = debugMap = null;
            smoothedFrame = -1;
            smoothedMove = Vector2.zero;
        }

        /// <summary>The loaded actions asset (all maps enabled).</summary>
        public static InputActionAsset Asset
        {
            get
            {
                if (asset == null)
                {
                    asset = Resources.Load<InputActionAsset>(AssetResourcePath);

                    if (asset == null)
                    {
                        Debug.LogError("BodycamInput: could not load Resources/" + AssetResourcePath + ".inputactions");
                        return null;
                    }

                    playerMap = asset.FindActionMap("Player", true);
                    dialogueMap = asset.FindActionMap("Dialogue", true);
                    debugMap = asset.FindActionMap("Debug", true);
                    asset.Enable();
                }

                return asset;
            }
        }

        static InputAction P(string name) => Asset != null ? playerMap.FindAction(name, true) : null;
        static InputAction D(string name) => Asset != null ? dialogueMap.FindAction(name, true) : null;
        static InputAction Dbg(string name) => Asset != null ? debugMap.FindAction(name, true) : null;

        // ------------------------------------------------------------------ Player actions

        public static InputAction MoveAction => P("Move");
        public static InputAction LookAction => P("Look");
        public static InputAction Attack => P("Attack");
        public static InputAction Aim => P("Aim");
        public static InputAction Block => P("Block");
        public static InputAction Reload => P("Reload");
        public static InputAction Jump => P("Jump");
        public static InputAction Sprint => P("Sprint");
        public static InputAction Dodge => P("Dodge");
        public static InputAction FreeLook => P("FreeLook");
        public static InputAction Flashlight => P("Flashlight");
        public static InputAction Interact => P("Interact");
        public static InputAction LockOn => P("LockOn");
        public static InputAction LockOnSwitchLeft => P("LockOnSwitchLeft");
        public static InputAction LockOnSwitchRight => P("LockOnSwitchRight");
        public static InputAction WeaponScroll => P("WeaponScroll");
        public static InputAction NextWeapon => P("NextWeapon");
        public static InputAction PreviousWeapon => P("PreviousWeapon");
        public static InputAction MeleeCycleStance => P("MeleeCycleStance");
        public static InputAction ToggleStamina => P("ToggleStamina");

        public const int WeaponSlotCount = 9;
        public const int MeleeStanceCount = 3;

        /// <summary>Weapon slot action, index 0-8 (keys 1-9).</summary>
        public static InputAction WeaponSlot(int index) => P("Weapon" + (index + 1));

        /// <summary>Melee stance action, index 0-2 (Z, X, C by default).</summary>
        public static InputAction MeleeStance(int index) => P("MeleeStance" + (index + 1));

        // ------------------------------------------------------------------ Dialogue actions

        public static InputAction DialogueAdvance => D("Advance");
        public static InputAction DialogueClick => D("Click");
        public static InputAction DialogueUp => D("Up");
        public static InputAction DialogueDown => D("Down");
        public static InputAction DialogueCancel => D("Cancel");
        public const int DialogueChoiceCount = 9;

        /// <summary>Dialogue choice action, index 0-8 (keys 1-9 / numpad 1-9).</summary>
        public static InputAction DialogueChoice(int index) => D("Choice" + (index + 1));

        // ------------------------------------------------------------------ Debug actions

        public static InputAction ToggleMeleeDebug => Dbg("ToggleMeleeDebug");
        public static InputAction ToggleMeleeHitboxes => Dbg("ToggleMeleeHitboxes");
        public static InputAction ToggleCRT => Dbg("ToggleCRT");

        // ------------------------------------------------------------------ null-safe helpers

        public static bool Pressed(InputAction action) => action != null && action.WasPressedThisFrame();
        public static bool Held(InputAction action) => action != null && action.IsPressed();
        public static bool Released(InputAction action) => action != null && action.WasReleasedThisFrame();

        /// <summary>Human-readable keyboard/mouse binding for prompts (e.g. "E").</summary>
        public static string BindingText(InputAction action)
        {
            if (action == null)
                return "?";

            string text = action.GetBindingDisplayString(InputBinding.MaskByGroup("Keyboard&Mouse"));
            return string.IsNullOrEmpty(text) ? action.GetBindingDisplayString() : text;
        }

        // ------------------------------------------------------------------ movement

        /// <summary>Unsmoothed movement input (like the old GetAxisRaw Horizontal/Vertical).</summary>
        public static Vector2 MoveRaw
        {
            get
            {
                InputAction move = MoveAction;
                if (move == null)
                    return Vector2.zero;

                // Per-axis clamp (not magnitude) so keyboard diagonals give (1, 1) like before.
                Vector2 v = move.ReadValue<Vector2>();
                return new Vector2(Mathf.Clamp(v.x, -1f, 1f), Mathf.Clamp(v.y, -1f, 1f));
            }
        }

        public static float HorizontalRaw => MoveRaw.x;
        public static float VerticalRaw => MoveRaw.y;

        /// <summary>Smoothed movement input (like the old GetAxis Horizontal/Vertical).</summary>
        public static Vector2 Move
        {
            get
            {
                UpdateSmoothing();
                return smoothedMove;
            }
        }

        public static float Horizontal => Move.x;
        public static float Vertical => Move.y;

        static void UpdateSmoothing()
        {
            if (smoothedFrame == Time.frameCount)
                return;

            smoothedFrame = Time.frameCount;
            Vector2 raw = MoveRaw;
            float dt = Time.unscaledDeltaTime;
            smoothedMove.x = SmoothAxis(smoothedMove.x, raw.x, dt);
            smoothedMove.y = SmoothAxis(smoothedMove.y, raw.y, dt);
        }

        static float SmoothAxis(float current, float target, float dt)
        {
            // Snap: reversing direction jumps straight through zero.
            if (target != 0f && current != 0f && Mathf.Sign(target) != Mathf.Sign(current))
                current = 0f;

            float speed = target != 0f ? AxisSensitivity : AxisGravity;
            return Mathf.MoveTowards(current, target, speed * dt);
        }

        // ------------------------------------------------------------------ look

        /// <summary>Look input for this frame, in old "Mouse X"/"Mouse Y" units.</summary>
        public static Vector2 Look
        {
            get
            {
                InputAction look = LookAction;
                if (look == null)
                    return Vector2.zero;

                // No look input while talking, so weapon sway, overlay and flashlight lag stay still too.
                if (DialogueManager.IsOpen)
                    return Vector2.zero;

                Vector2 v = look.ReadValue<Vector2>();
                InputControl control = look.activeControl;

                if (control != null && control.device is Gamepad)
                    return v * (GamepadLookSpeed * Time.unscaledDeltaTime);

                return v * MouseDeltaScale;
            }
        }

        public static float MouseX => Look.x;
        public static float MouseY => Look.y;

        /// <summary>Scroll direction this frame: positive = up, negative = down, 0 = none.</summary>
        public static float ScrollWheel
        {
            get
            {
                InputAction scroll = WeaponScroll;
                if (scroll == null)
                    return 0f;

                float y = scroll.ReadValue<float>();
                return Mathf.Approximately(y, 0f) ? 0f : Mathf.Sign(y) * 0.1f;
            }
        }
    }
}
