using System;
using UnityEngine;

namespace PurgeFPS
{
    /// <summary>
    /// Lock-on for the player. Press the lock key to lock onto the enemy nearest the center of your view.
    /// While locked, the camera turns to keep the target in the middle of the screen, the mouse no longer
    /// turns the camera, and flicking the mouse sideways (or pressing a switch key) moves to the next target.
    /// It lets go if the target dies, gets too far away, or stays out of sight too long.
    ///
    /// Put this on the player. It needs two small additions to BodycamFPSController
    /// (LookPitch and BlockMouseLook), see the setup notes.
    ///
    /// Enemies can optionally have a child object named "LockOnPoint" to choose exactly where the camera aims.
    /// Without one, it aims at the upper part of the enemy's main collider.
    /// </summary>
    [DefaultExecutionOrder(-50)]   // run before the controller so the camera turn is applied the same frame
    [AddComponentMenu("Player/Lock On")]
    public class PlayerLockOn : MonoBehaviour
    {
        [Header("REFERENCES (auto-found if empty)")]
        public BodycamFPSController controller;
        public BodycamPlayerHealth health;

        [Tooltip("The camera that sees the world. Taken from the controller's camera if empty.")]
        public Camera lookCamera;

        [Header("INPUT")]
        [Tooltip("Press to lock on, press again to let go. Default is middle mouse button.")]
        public KeyCode lockKey = KeyCode.Mouse2;

        public KeyCode switchLeftKey = KeyCode.None;
        public KeyCode switchRightKey = KeyCode.None;

        [Tooltip("While locked, a sideways mouse flick at least this fast switches target. 0 = flick switching off.")]
        public float switchFlickThreshold = 0.9f;

        public float switchCooldown = 0.4f;

        [Header("FINDING TARGETS")]
        public float maxLockDistance = 20f;

        [Tooltip("Total width of the search cone in degrees, centered on where you are looking.")]
        [Range(10f, 180f)] public float searchAngle = 70f;

        [Tooltip("0 = only how centered the target is. Higher = closer targets are preferred.")]
        [Range(0f, 1f)] public float distanceWeight = 0.35f;

        public bool requireLineOfSight = true;
        public LayerMask lineOfSightBlockers = ~0;

        [Header("CAMERA")]
        [Tooltip("How fast the camera turns toward the target sideways. Higher = snappier.")]
        public float turnSpeed = 10f;

        [Tooltip("How fast the camera tilts up or down toward the target.")]
        public float pitchSpeed = 8f;

        [Header("LETTING GO")]
        [Tooltip("Lets go beyond this distance.")]
        public float breakDistance = 28f;

        [Tooltip("Lets go after the target has been out of sight this long.")]
        public float lostSightTime = 2f;

        [Tooltip("When the target dies, lock onto the next nearest enemy instead of letting go.")]
        public bool retargetWhenTargetDies = false;

        [Header("MARKER")]
        public bool showMarker = true;
        public Color markerColor = new Color(1f, 0.9f, 0.6f, 0.9f);

        [Tooltip("Size in pixels at 1080p.")]
        public float markerSize = 56f;

        [Tooltip("If the game is shown through a RawImage (the low-res CRT setup), drag it here so the marker lines up with the picture. Leave empty for normal full-screen rendering.")]
        public RectTransform displayRect;

        [Header("DEBUG")]
        [Tooltip("Writes locks, switches and lost targets to the Console.")]
        public bool logLockOn = true;

        [Tooltip("Writes the sideways mouse speed while locked, to help tune Switch Flick Threshold.")]
        public bool logFlickValues = false;

        public bool drawGizmos = true;

        public SoulsEnemy Target => target;
        public bool IsLockedOn => target != null;

        /// <summary>True while a lock-on is active. Other scripts, like the weapon lag, read this.</summary>
        public static bool IsActive { get; private set; }

        /// <summary>Raised when the target changes. The argument is null when the lock is released.</summary>
        public event Action<SoulsEnemy> TargetChanged;

        SoulsEnemy target;
        Transform targetAimPoint;
        Collider targetCollider;
        float lostSightTimer;
        float nextSwitchTime;
        Texture2D markerTexture;

        void Start()
        {
            if (controller == null)
                controller = GetComponent<BodycamFPSController>();

            if (controller == null)
                controller = FindFirstObjectByType<BodycamFPSController>();

            if (health == null)
                health = GetComponent<BodycamPlayerHealth>();

            if (health == null)
                health = FindFirstObjectByType<BodycamPlayerHealth>();

            if (lookCamera == null && controller != null && controller.cameraTransform != null)
                lookCamera = controller.cameraTransform.GetComponent<Camera>();

            if (lookCamera == null)
                lookCamera = Camera.main;

            markerTexture = BuildMarkerTexture();
        }

        void OnDisable()
        {
            Release("component disabled", false);
        }

        void OnDestroy()
        {
            if (markerTexture != null)
                Destroy(markerTexture);
        }

        // ---------------- main loop ----------------

        void Update()
        {
            if (controller == null || lookCamera == null)
                return;

            if (health != null && health.IsIncapacitated)
            {
                Release(health.IsDead ? "player died" : "player knocked down", false);
                return;
            }

            if (Input.GetKeyDown(lockKey))
            {
                if (target != null)
                    Release("toggled off", true);
                else
                    TryAcquire();
            }

            if (target == null)
                return;

            if (!ValidateTarget())
                return;

            HandleSwitching();

            if (target != null)
                TurnCameraTowardTarget();
        }

        // ---------------- finding and switching ----------------

        void TryAcquire()
        {
            SoulsEnemy best = FindBest(0f);

            if (best == null)
            {
                if (logLockOn)
                    Debug.Log("[PlayerLockOn] no target found (nothing alive in the search cone, in range and in sight)", this);

                return;
            }

            SetTarget(best, "locked on");
        }

        void HandleSwitching()
        {
            float direction = 0f;

            if (switchLeftKey != KeyCode.None && Input.GetKeyDown(switchLeftKey))
                direction = -1f;
            else if (switchRightKey != KeyCode.None && Input.GetKeyDown(switchRightKey))
                direction = 1f;

            float flick = Input.GetAxis("Mouse X");

            if (logFlickValues && Mathf.Abs(flick) > 0.3f)
                Debug.Log("[PlayerLockOn] mouse flick " + flick.ToString("0.00") + " (threshold " + switchFlickThreshold.ToString("0.00") + ")", this);

            if (direction == 0f && switchFlickThreshold > 0f && Mathf.Abs(flick) >= switchFlickThreshold)
                direction = Mathf.Sign(flick);

            if (direction == 0f || Time.time < nextSwitchTime)
                return;

            nextSwitchTime = Time.time + switchCooldown;

            SoulsEnemy next = FindBest(direction);

            if (next == null)
            {
                if (logLockOn)
                    Debug.Log("[PlayerLockOn] no target to the " + (direction < 0f ? "left" : "right"), this);

                return;
            }

            SetTarget(next, "switched " + (direction < 0f ? "left" : "right"));
        }

        /// <summary>
        /// side = 0: the best target anywhere in the cone. side = -1 or +1: the best other target on that side of the view.
        /// </summary>
        SoulsEnemy FindBest(float side)
        {
            Vector3 camPos = lookCamera.transform.position;
            Vector3 forward = lookCamera.transform.forward;

            Vector3 flatForward = forward;
            flatForward.y = 0f;

            SoulsEnemy best = null;
            float bestScore = float.MaxValue;

            foreach (SoulsEnemy e in FindObjectsByType<SoulsEnemy>(FindObjectsSortMode.None))
            {
                if (e == null || e.IsDead || e == target)
                    continue;

                FindAimSources(e, out Transform point, out Collider col);
                Vector3 aim = AimFrom(e, point, col);
                Vector3 to = aim - camPos;
                float distance = to.magnitude;

                if (distance > maxLockDistance || distance < 0.01f)
                    continue;

                float angle = Vector3.Angle(forward, to);

                if (angle > searchAngle * 0.5f)
                    continue;

                if (side != 0f)
                {
                    Vector3 flatTo = to;
                    flatTo.y = 0f;
                    float signed = Vector3.SignedAngle(flatForward, flatTo, Vector3.up);

                    if (Mathf.Sign(signed) != side || Mathf.Abs(signed) < 1f)
                        continue;
                }

                if (!HasLineOfSight(camPos, aim, e))
                    continue;

                float score = angle / Mathf.Max(searchAngle * 0.5f, 1f) + (distance / maxLockDistance) * distanceWeight;

                if (score < bestScore)
                {
                    bestScore = score;
                    best = e;
                }
            }

            return best;
        }

        void SetTarget(SoulsEnemy enemy, string reason)
        {
            target = enemy;
            IsActive = true;
            lostSightTimer = 0f;

            FindAimSources(enemy, out targetAimPoint, out targetCollider);

            if (controller != null)
                controller.BlockMouseLook = true;

            nextSwitchTime = Time.time + switchCooldown;

            if (logLockOn)
            {
                float distance = Vector3.Distance(lookCamera.transform.position, AimPoint());
                Debug.Log("[PlayerLockOn] " + reason + ": " + enemy.name + " (" + distance.ToString("0.0") + " m)", this);
            }

            TargetChanged?.Invoke(enemy);
        }

        void Release(string reason, bool log)
        {
            IsActive = false;

            if (controller != null)
                controller.BlockMouseLook = false;

            if (target == null)
                return;

            SoulsEnemy old = target;
            target = null;
            targetAimPoint = null;
            targetCollider = null;

            if (log && logLockOn)
                Debug.Log("[PlayerLockOn] released (" + reason + ") from " + (old != null ? old.name : "destroyed enemy"), this);

            TargetChanged?.Invoke(null);
        }

        // ---------------- keeping the lock ----------------

        bool ValidateTarget()
        {
            if (target == null)
            {
                Release("target destroyed", true);
                return false;
            }

            if (target.IsDead)
            {
                if (retargetWhenTargetDies)
                {
                    SoulsEnemy dead = target;
                    Release("target died", true);

                    SoulsEnemy next = FindBest(0f);

                    if (next != null)
                    {
                        SetTarget(next, "re-targeted after " + dead.name + " died");
                        return true;
                    }

                    return false;
                }

                Release("target died", true);
                return false;
            }

            Vector3 camPos = lookCamera.transform.position;
            Vector3 aim = AimPoint();

            if (Vector3.Distance(camPos, aim) > breakDistance)
            {
                Release("target too far away", true);
                return false;
            }

            if (requireLineOfSight)
            {
                if (!HasLineOfSight(camPos, aim, target))
                {
                    lostSightTimer += Time.deltaTime;

                    if (lostSightTimer >= lostSightTime)
                    {
                        Release("target out of sight for " + lostSightTime.ToString("0.0") + "s", true);
                        return false;
                    }
                }
                else
                {
                    lostSightTimer = 0f;
                }
            }

            return true;
        }

        bool HasLineOfSight(Vector3 from, Vector3 to, SoulsEnemy enemy)
        {
            if (!requireLineOfSight)
                return true;

            if (Physics.Linecast(from, to, out RaycastHit hit, lineOfSightBlockers, QueryTriggerInteraction.Ignore))
            {
                Transform t = hit.transform;

                if (t.IsChildOf(enemy.transform))
                    return true;

                // The player's own collider doesn't block the view.
                if (controller != null && t.IsChildOf(controller.transform))
                    return true;

                return false;
            }

            return true;
        }

        // ---------------- camera ----------------

        void TurnCameraTowardTarget()
        {
            float dt = Time.deltaTime;
            Vector3 camPos = lookCamera.transform.position;
            Vector3 to = AimPoint() - camPos;

            Vector3 flat = to;
            flat.y = 0f;

            // Sideways: turn the player body, the same thing mouse look does.
            if (flat.sqrMagnitude > 0.01f)
            {
                Transform body = controller.transform;
                float targetYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
                float yaw = Mathf.LerpAngle(body.eulerAngles.y, targetYaw, 1f - Mathf.Exp(-turnSpeed * dt));
                body.rotation = Quaternion.Euler(0f, yaw, 0f);
            }

            // Up and down: positive pitch looks down, so a target above gives a negative angle.
            float targetPitch = -Mathf.Atan2(to.y, Mathf.Max(flat.magnitude, 0.01f)) * Mathf.Rad2Deg;
            controller.LookPitch = Mathf.Lerp(controller.LookPitch, targetPitch, 1f - Mathf.Exp(-pitchSpeed * dt));
        }

        // ---------------- aim points ----------------

        Vector3 AimPoint()
        {
            return AimFrom(target, targetAimPoint, targetCollider);
        }

        static void FindAimSources(SoulsEnemy e, out Transform point, out Collider col)
        {
            point = null;
            col = null;

            foreach (Transform t in e.GetComponentsInChildren<Transform>())
            {
                if (t.name == "LockOnPoint")
                {
                    point = t;
                    return;
                }
            }

            Collider rootCollider = e.GetComponent<Collider>();

            if (rootCollider != null && rootCollider.enabled && !rootCollider.isTrigger)
            {
                col = rootCollider;
                return;
            }

            foreach (Collider other in e.GetComponentsInChildren<Collider>())
            {
                if (other.enabled && !other.isTrigger)
                {
                    col = other;
                    return;
                }
            }
        }

        static Vector3 AimFrom(SoulsEnemy e, Transform point, Collider col)
        {
            if (point != null)
                return point.position;

            if (col != null)
            {
                Bounds b = col.bounds;
                return b.center + Vector3.up * (b.extents.y * 0.25f);   // upper body
            }

            return e.transform.position + Vector3.up * 1.3f;
        }

        // ---------------- marker ----------------

        void OnGUI()
        {
            if (!showMarker || target == null || markerTexture == null || lookCamera == null)
                return;

            if (Event.current.type != EventType.Repaint)
                return;

            Vector3 viewport = lookCamera.WorldToViewportPoint(AimPoint());

            if (viewport.z <= 0f)
                return;   // behind the camera

            Vector2 screen = ViewportToScreen(viewport);
            float size = markerSize * Screen.height / 1080f;

            Rect rect = new Rect(screen.x - size * 0.5f, Screen.height - screen.y - size * 0.5f, size, size);

            Color old = GUI.color;
            GUI.color = markerColor;
            GUI.DrawTexture(rect, markerTexture);
            GUI.color = old;
        }

        Vector2 ViewportToScreen(Vector3 viewport)
        {
            if (displayRect != null)
            {
                // Overlay canvas: world corners are screen pixels. 0 = bottom-left, 2 = top-right.
                Vector3[] corners = new Vector3[4];
                displayRect.GetWorldCorners(corners);

                return new Vector2(
                    Mathf.Lerp(corners[0].x, corners[2].x, viewport.x),
                    Mathf.Lerp(corners[0].y, corners[2].y, viewport.y));
            }

            return new Vector2(viewport.x * Screen.width, viewport.y * Screen.height);
        }

        /// <summary>A thin diamond outline with a dot in the middle, drawn once at start.</summary>
        static Texture2D BuildMarkerTexture()
        {
            const int size = 64;
            float c = (size - 1) * 0.5f;
            float radius = 26f;
            float thickness = 2.4f;

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Abs(x - c);
                    float dy = Mathf.Abs(y - c);

                    float diamond = Mathf.Clamp01(1f - Mathf.Abs((dx + dy) - radius) / thickness);
                    float dot = Mathf.Clamp01(1f - (Mathf.Sqrt(dx * dx + dy * dy) - 2.5f));

                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Max(diamond, dot)));
                }
            }

            tex.Apply();
            return tex;
        }

        // ---------------- gizmos ----------------

        void OnDrawGizmosSelected()
        {
            if (!drawGizmos)
                return;

            Gizmos.color = new Color(1f, 0.9f, 0.4f, 0.4f);
            Gizmos.DrawWireSphere(transform.position, maxLockDistance);

            Gizmos.color = new Color(1f, 0.4f, 0.2f, 0.4f);
            Gizmos.DrawWireSphere(transform.position, breakDistance);

            if (Application.isPlaying && target != null && lookCamera != null)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(lookCamera.transform.position, AimPoint());
                Gizmos.DrawWireSphere(AimPoint(), 0.2f);
            }
        }
    }
}