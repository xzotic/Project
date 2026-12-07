using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace PurgeFPS
{
    [AddComponentMenu("Realistic Bodycam/Player Health & Diegetic Death")]
    public class BodycamPlayerHealth : MonoBehaviour
    {
        [Header("HEALTH")]
        [Min(1f)] public float maxHealth = 100f;
        public bool invincible;

        [Header("HEALTH BAR (assign your own UI, all optional)")]
        [Tooltip("A UI Slider. Its value follows health.")]
        public Slider healthBarSlider;

        [Tooltip("An Image with Image Type set to Filled. Its Fill Amount follows health.")]
        public Image healthBarFillImage;

        [Header("REFERENCES")]
        [Tooltip("The camera transform that will fall when the player dies.")]
        public Transform cameraTransform;
        [Tooltip("Controller, weapon motion and other behaviours that must stop on death.")]
        public Behaviour[] systemsToDisable;
        [Tooltip("Optional. Hidden as soon as the player dies.")]
        public GameObject weaponRoot;

        [Header("BODY RAGDOLL (OPTIONAL)")]
        [Tooltip("The full-body model's BodycamRagdoll. When set, the body goes limp on death and is pushed away from the last hit.")]
        public BodycamRagdoll bodyRagdoll;

        [Tooltip("Scales the death push. 0 = the body just collapses.")]
        [Min(0f)] public float ragdollForce = 1f;

        [Tooltip("The camera rides the ragdoll (true bodycam) instead of playing the scripted fall below. Impact sound and blackout fire on the real ground hit.")]
        public bool cameraFollowsRagdoll = true;

        [Tooltip("Bone the camera is attached to while following. Empty = the ragdoll bone nearest the camera. B-chest gives a chest-mounted bodycam look.")]
        public Transform cameraRagdollAnchor;

        [Tooltip("If the body never hits anything hard enough, the impact sound and blackout fire after this many seconds anyway.")]
        [Min(0.1f)] public float maxRagdollFallTime = 1.6f;

        [Tooltip("How the camera behaves while ragdolled (knockdowns, and deaths that use the ragdoll camera).\nBodycam = glued to a ragdoll bone.\nThird Person = pulls out behind the body and follows it.")]
        public RagdollCameraMode ragdollCameraMode = RagdollCameraMode.Bodycam;

        [Tooltip("Camera near clip plane while ragdolled (both modes), so a camera lying close to the floor doesn't cut into it. 0 = leave unchanged.")]
        [Min(0f)] public float ragdollNearClipPlane = 0.02f;

        [Tooltip("Bodycam mode: how far the camera keeps from floors and walls.")]
        [Min(0.01f)] public float bodycamCollisionRadius = 0.08f;

        [Tooltip("Bodycam mode: what the camera can't pass through. The player and the body are always ignored.")]
        public LayerMask bodycamCollisionMask = ~0;

        [Header("THIRD PERSON RAGDOLL CAMERA")]
        [Tooltip("Distance from the body.")]
        [Min(0.5f)] public float thirdPersonDistance = 3.5f;

        [Tooltip("Height of the look-at point above the hips.")]
        public float thirdPersonFocusHeight = 0.4f;

        [Tooltip("Starting angle above the body (degrees). The camera starts behind where you were looking.")]
        [Range(-30f, 85f)] public float thirdPersonPitch = 25f;

        [Tooltip("Time to pull out from the first-person view.")]
        [Range(0.01f, 2f)] public float thirdPersonTransitionTime = 0.35f;

        [Tooltip("How tightly the camera follows the flying body. Lower = floatier.")]
        [Min(0.1f)] public float thirdPersonFollowSharpness = 8f;

        [Tooltip("Move the mouse to orbit around the body while down.")]
        public bool thirdPersonMouseOrbit = true;

        [Min(0f)] public float thirdPersonOrbitSensitivity = 2f;

        [Tooltip("Lowest and highest orbit angle (degrees).")]
        public Vector2 thirdPersonPitchLimits = new Vector2(-10f, 75f);

        [Tooltip("What the camera can't pass through. The player and the body are always ignored.")]
        public LayerMask thirdPersonCollisionMask = ~0;

        [Min(0.01f)] public float thirdPersonCollisionRadius = 0.2f;

        public enum RagdollCameraMode
        {
            Bodycam,
            ThirdPerson
        }

        [Header("KNOCKDOWN (enemy launch attacks, needs Body Ragdoll)")]
        [Tooltip("Launch hits and damage are ignored while you are down. Off = enemies can keep hitting (and re-launching) you on the ground.")]
        public bool invulnerableWhileKnockedDown = true;

        [Tooltip("A normal block stops the launch (you still take the chip damage). A parry always stops it.")]
        public bool blockPreventsLaunch = true;

        [Tooltip("How much of the normal hit push is added to the launch, so the struck limb leads the throw.")]
        [Range(0f, 2f)] public float launchHitStrength = 0.5f;

        [Tooltip("After the attack's knockdown time, you stay down while the body still moves faster than this (m/s).")]
        [Min(0f)] public float settleSpeed = 0.6f;

        [Tooltip("Longest extra time spent waiting for the body to settle.")]
        [Min(0f)] public float maxExtraDownTime = 2f;

        [Tooltip("Time for the camera to blend from the ground back to standing.")]
        [Range(0.05f, 2f)] public float getUpDuration = 0.45f;

        [Tooltip("Invulnerable for this long after getting up, so you are not launched again the instant you stand.")]
        [Min(0f)] public float getUpInvulnerability = 0.4f;

        public UnityEvent onKnockedDown;
        public UnityEvent onGetUp;

        [Header("DIEGETIC FALL")]
        public bool randomizeFallSide = true;
        [Range(0.05f, 0.5f)] public float lossOfBalanceDuration = 0.14f;
        [Range(0.2f, 2f)] public float fallDuration = 0.68f;
        [Range(0.05f, 0.5f)] public float impactDuration = 0.12f;
        [Range(0.1f, 2f)] public float settleDuration = 0.48f;
        public Vector3 deathLocalPositionOffset = new Vector3(0.08f, -1.35f, 0.18f);
        public Vector3 deathLocalRotation = new Vector3(18f, 4f, 88f);
        [Range(0f, 0.2f)] public float fallShake = 0.035f;
        [Range(0f, 0.2f)] public float impactBounce = 0.07f;

        [Header("DEATH FALL SWAY")]
        public bool enableStrongFallSway = true;
        [Tooltip("Side-to-side displacement while the body is falling.")]
        [Range(0f, 0.3f)] public float fallSwayPositionAmount = 0.11f;
        [Tooltip("Large chest/bodycam rotation during the fall.")]
        [Range(0f, 45f)] public float fallSwayRotationAmount = 20f;
        [Range(0.5f, 5f)] public float fallSwayCycles = 2.15f;
        [Range(0f, 1f)] public float fallSwayIrregularity = 0.3f;

        [Header("FALLEN CAMERA MOTION")]
        public bool enableFallenCameraMotion = true;
        [Tooltip("Small breathing-like movement while the bodycam is on the ground.")]
        [Range(0f, 0.05f)] public float fallenPositionAmount = 0.012f;
        [Range(0f, 5f)] public float fallenRotationAmount = 1.1f;
        [Range(0.1f, 5f)] public float fallenMotionSpeed = 0.85f;
        [Tooltip("Irregular trembling mixed with the slow movement.")]
        [Range(0f, 3f)] public float fallenTrembleAmount = 0.45f;

        [Header("BLACKOUT AFTER IMPACT")]
        public bool enableImpactBlackout = true;
        [Tooltip("Time between the ground impact and the screen starting to go black.")]
        [Range(0f, 1f)] public float blackoutDelay = 0.18f;
        [Range(0.01f, 1f)] public float blackoutFadeDuration = 0.14f;

        [Header("AUDIO")]
        public AudioSource audioSource;
        public AudioClip damageSound;
        public AudioClip deathSound;
        public AudioClip groundImpactSound;

        [Tooltip("Random pitch range of the damage sound.")]
        public Vector2 damagePitchRange = new Vector2(0.95f, 1.05f);

        [Header("RESPAWN (OPTIONAL)")]
        public bool autoRespawn;
        [Min(0f)] public float autoRespawnDelay = 1.25f;

        [Header("EVENTS")]
        public UnityEvent onDamaged;
        public UnityEvent onDeath;
        public UnityEvent onRespawn;

        public float CurrentHealth { get; private set; }
        public bool IsDead { get; private set; }

        /// <summary>True while launched into ragdoll by an attack (until the get-up finishes).</summary>
        public bool IsKnockedDown { get; private set; }

        /// <summary>Dead or knocked down: no control over the character.</summary>
        public bool IsIncapacitated => IsDead || IsKnockedDown;
        public float HealthNormalized => maxHealth > 0f ? CurrentHealth / maxHealth : 0f;

        Vector3 cameraStartPosition;
        Quaternion cameraStartRotation;
        Vector3 playerStartPosition;
        Quaternion playerStartRotation;
        Coroutine deathRoutine;
        Coroutine fallenMotionRoutine;
        Coroutine blackoutRoutine;
        Texture2D blackTexture;
        float blackoutAlpha;

        Vector3 lastHitSource;
        bool hasLastHitSource;
        Transform cameraFollowAnchor;
        Vector3 cameraAnchorLocalPosition;
        Quaternion cameraAnchorLocalRotation;

        bool thirdPersonActive;
        Vector3 thirdPersonStartPosition;
        Quaternion thirdPersonStartRotation;
        Vector3 thirdPersonFocus;
        float thirdPersonTimer;
        float thirdPersonYaw;
        float thirdPersonOrbitPitch;
        float thirdPersonCurrentDistance;
        readonly RaycastHit[] cameraHits = new RaycastHit[16];

        Camera cameraComponent;
        float savedNearClip = -1f;
        Vector3 bodycamCorrection;

        Coroutine knockdownRoutine;
        Vector3 pendingLaunchVelocity;
        float invulnerableUntil;

        Transform bodyOriginalParent;
        Vector3 bodyLocalPosition;
        Quaternion bodyLocalRotation;
        Vector3 bodyLocalScale;
        bool bodyDetached;

        bool CanRagdoll => bodyRagdoll != null && bodyRagdoll.Bodies.Count > 0;

        void Awake()
        {
            CurrentHealth = maxHealth;
            UpdateHealthBar();
            playerStartPosition = transform.position;
            playerStartRotation = transform.rotation;

            if (cameraTransform == null && Camera.main != null)
                cameraTransform = Camera.main.transform;

            if (cameraTransform != null)
            {
                cameraStartPosition = cameraTransform.localPosition;
                cameraStartRotation = cameraTransform.localRotation;
            }

            blackTexture = new Texture2D(1, 1);
            blackTexture.SetPixel(0, 0, Color.white);
            blackTexture.Apply();
            blackoutAlpha = 0f;
        }

        public void TakeDamage(float damage) => ApplyHit(damage, Vector3.zero, false, Vector3.zero, 0f);
        public void TakeDamageFrom(float damage, Vector3 sourcePosition) => ApplyHit(damage, sourcePosition, true, Vector3.zero, 0f);

        /// <summary>
        /// A hit that throws the player into ragdoll for <paramref name="downTime"/> seconds, then they get back up.
        /// Block and parry apply as usual. Returns true if the player was launched.
        /// Without a Body Ragdoll this is a normal hit.
        /// </summary>
        public bool TakeLaunchHit(float damage, Vector3 sourcePosition, Vector3 launchVelocity, float downTime)
            => ApplyHit(damage, sourcePosition, true, launchVelocity, downTime);

        bool ApplyHit(float damage, Vector3 sourcePosition, bool hasSource, Vector3 launchVelocity, float downTime)
        {
            bool launch = launchVelocity.sqrMagnitude > 0.0001f && CanRagdoll;

            if (IsDead || invincible || (damage <= 0f && !launch))
                return false;

            if (Time.time < invulnerableUntil || (IsKnockedDown && invulnerableWhileKnockedDown))
                return false;

            // Weapons are hidden while knocked down, so there is nothing to block with then.
            BodycamViewmodelMelee melee = (weaponRoot != null ? weaponRoot : gameObject)
                .GetComponentInChildren<BodycamViewmodelMelee>();

            if (melee != null)
            {
                BlockResult result;
                damage = hasSource
                    ? melee.ProcessIncomingDamage(damage, sourcePosition, out result)
                    : melee.ProcessIncomingDamage(damage, out result);

                if (result == BlockResult.Parried || (result == BlockResult.Blocked && blockPreventsLaunch))
                    launch = false;
            }

            if (damage <= 0f && !launch)
                return false;

            hasLastHitSource = hasSource;
            lastHitSource = sourcePosition;
            pendingLaunchVelocity = launch ? launchVelocity : Vector3.zero;

            if (damage > 0f)
            {
                CurrentHealth = Mathf.Max(0f, CurrentHealth - damage);
                UpdateHealthBar();
                onDamaged?.Invoke();
            }

            if (CurrentHealth <= 0f)
            {
                Die();   // a killing launch throws the corpse the same way
                pendingLaunchVelocity = Vector3.zero;
                return launch;
            }

            if (damage > 0f && audioSource != null && damageSound != null)
            {
                audioSource.pitch = Random.Range(damagePitchRange.x, damagePitchRange.y);
                audioSource.PlayOneShot(damageSound);
            }

            if (launch)
                KnockDown(launchVelocity, downTime);

            pendingLaunchVelocity = Vector3.zero;
            return launch;
        }

        public void Heal(float amount)
        {
            if (IsDead || amount <= 0f)
                return;

            CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + amount);
            UpdateHealthBar();
        }

        /// <summary>Pushes the current health to the assigned bar. Called automatically whenever health changes.</summary>
        public void UpdateHealthBar()
        {
            float fill = HealthNormalized;

            if (healthBarSlider != null)
                healthBarSlider.normalizedValue = fill;

            if (healthBarFillImage != null)
                healthBarFillImage.fillAmount = fill;
        }

        public void Kill()
        {
            if (IsDead)
                return;

            hasLastHitSource = false;
            pendingLaunchVelocity = Vector3.zero;
            CurrentHealth = 0f;
            UpdateHealthBar();
            Die();
        }

        void Die()
        {
            IsDead = true;

            bool wasKnockedDown = IsKnockedDown;
            IsKnockedDown = false;

            if (knockdownRoutine != null)
            {
                StopCoroutine(knockdownRoutine);
                knockdownRoutine = null;
            }

            // Read before the systems stop: the controller's speed carries into the fall.
            CharacterController characterController = GetComponent<CharacterController>();
            Vector3 deathVelocity = characterController != null ? characterController.velocity : Vector3.zero;

            SetSystemsEnabled(false);

            if (weaponRoot != null)
                weaponRoot.SetActive(false);

            if (audioSource != null && deathSound != null)
            {
                audioSource.pitch = 1f;
                audioSource.PlayOneShot(deathSound);
            }

            bool ragdolled = ActivateBodyRagdoll(deathVelocity);

            onDeath?.Invoke();

            if (deathRoutine != null)
                StopCoroutine(deathRoutine);

            // Killed while down: the camera is already riding the ragdoll, so it stays there.
            deathRoutine = StartCoroutine(ragdolled && (cameraFollowsRagdoll || wasKnockedDown) && cameraTransform != null
                ? RagdollDeathSequence()
                : DeathSequence());
        }

        bool ActivateBodyRagdoll(Vector3 velocity)
        {
            if (!CanRagdoll)
                return false;

            Vector3 hitPoint = BodyHitPoint();

            if (pendingLaunchVelocity != Vector3.zero)
            {
                // Killed by a launch attack: the corpse is thrown (works while already down too).
                bodyRagdoll.Launch(pendingLaunchVelocity, hitPoint, velocity, launchHitStrength);
            }
            else
            {
                // Away from whatever hit us; with no attacker (Kill, fall damage) the body tips backwards.
                Vector3 direction = hasLastHitSource
                    ? transform.position - lastHitSource
                    : (cameraTransform != null ? -cameraTransform.forward : -transform.forward);

                direction.y = 0f;

                if (direction.sqrMagnitude < 0.0001f)
                    direction = -transform.forward;

                if (bodyRagdoll.IsRagdolled)
                    bodyRagdoll.Push(direction, hitPoint, ragdollForce);
                else
                    bodyRagdoll.Activate(direction.normalized, hitPoint, velocity, ragdollForce);
            }

            // Already lying from a knockdown: wait for a fresh impact (or the fallback timer).
            bodyRagdoll.ResetImpact();
            return bodyRagdoll.IsRagdolled;
        }

        /// <summary>Where on the body the hit lands: the body's center, at the attacker's height when known.</summary>
        Vector3 BodyHitPoint()
        {
            Vector3 hitPoint = bodyRagdoll.CenterOfMass();

            if (hasLastHitSource)
                hitPoint.y = Mathf.Clamp(lastHitSource.y, transform.position.y, hitPoint.y + 0.5f);

            return hitPoint;
        }

        /// <summary>Starts the ragdoll camera in the chosen mode. True if a ragdoll camera is running.</summary>
        bool StartRagdollCamera()
        {
            if (cameraFollowAnchor != null || thirdPersonActive)
                return true;   // already running (killed while knocked down)

            bool started = ragdollCameraMode == RagdollCameraMode.ThirdPerson
                ? StartThirdPersonCamera()
                : AttachCameraToRagdoll();

            if (started)
            {
                bodycamCorrection = Vector3.zero;
                ApplyRagdollNearClip();
            }

            return started;
        }

        void StopRagdollCamera(bool restoreNearClip = true)
        {
            cameraFollowAnchor = null;
            thirdPersonActive = false;

            if (restoreNearClip)
                RestoreNearClip();
        }

        void ApplyRagdollNearClip()
        {
            if (ragdollNearClipPlane <= 0f || cameraTransform == null || savedNearClip >= 0f)
                return;

            if (cameraComponent == null)
                cameraComponent = cameraTransform.GetComponent<Camera>();

            if (cameraComponent == null)
                return;

            savedNearClip = cameraComponent.nearClipPlane;
            cameraComponent.nearClipPlane = Mathf.Min(savedNearClip, ragdollNearClipPlane);
        }

        void RestoreNearClip()
        {
            if (savedNearClip < 0f)
                return;

            if (cameraComponent != null)
                cameraComponent.nearClipPlane = savedNearClip;

            savedNearClip = -1f;
        }

        bool IsOwnCollider(Collider c)
        {
            return c.transform.IsChildOf(transform)
                   || (bodyRagdoll != null && c.transform.IsChildOf(bodyRagdoll.transform));
        }

        /// <summary>
        /// Moves a camera position out of the world: first a cast from the bone it rides (walls),
        /// then a cast from above (floors, which the face of a body lying face down presses into).
        /// </summary>
        Vector3 ResolveBodycamPosition(Vector3 boneCenter, Vector3 desired)
        {
            Vector3 resolved = desired;
            Vector3 toCamera = desired - boneCenter;
            float distance = toCamera.magnitude;

            if (distance > 0.001f)
            {
                float allowed = NearestHitDistance(boneCenter, toCamera / distance, distance);
                resolved = boneCenter + toCamera / distance * allowed;
            }

            const float probeHeight = 0.5f;
            Vector3 probeStart = new Vector3(resolved.x, Mathf.Max(resolved.y, boneCenter.y) + probeHeight, resolved.z);
            float probeDistance = probeStart.y - resolved.y;
            float down = NearestHitDistance(probeStart, Vector3.down, probeDistance);

            if (down < probeDistance)
                resolved.y = probeStart.y - down;

            return resolved;
        }

        float NearestHitDistance(Vector3 origin, Vector3 direction, float maxDistance)
        {
            int count = Physics.SphereCastNonAlloc(origin, bodycamCollisionRadius, direction, cameraHits,
                maxDistance, bodycamCollisionMask, QueryTriggerInteraction.Ignore);

            float best = maxDistance;

            for (int i = 0; i < count; i++)
            {
                Collider c = cameraHits[i].collider;

                // distance 0 = the cast started inside something; not usable as a blocker.
                if (c == null || cameraHits[i].distance <= 0f || IsOwnCollider(c))
                    continue;

                best = Mathf.Min(best, cameraHits[i].distance);
            }

            return best;
        }

        bool StartThirdPersonCamera()
        {
            if (cameraTransform == null || !CanRagdoll || bodyRagdoll.RootBody == null)
                return false;

            thirdPersonStartPosition = cameraTransform.position;
            thirdPersonStartRotation = cameraTransform.rotation;
            thirdPersonTimer = 0f;
            thirdPersonYaw = cameraTransform.eulerAngles.y;   // behind where you were looking
            thirdPersonOrbitPitch = thirdPersonPitch;
            thirdPersonFocus = ThirdPersonFocusTarget();
            thirdPersonCurrentDistance = thirdPersonDistance;
            thirdPersonActive = true;
            return true;
        }

        Vector3 ThirdPersonFocusTarget()
        {
            return bodyRagdoll.RootBody.position + Vector3.up * thirdPersonFocusHeight;
        }

        void UpdateThirdPersonCamera()
        {
            if (bodyRagdoll == null || bodyRagdoll.RootBody == null)
                return;

            float dt = Time.deltaTime;

            thirdPersonFocus = Vector3.Lerp(thirdPersonFocus, ThirdPersonFocusTarget(),
                1f - Mathf.Exp(-thirdPersonFollowSharpness * dt));

            if (thirdPersonMouseOrbit)
            {
                thirdPersonYaw += Input.GetAxis("Mouse X") * thirdPersonOrbitSensitivity;
                thirdPersonOrbitPitch -= Input.GetAxis("Mouse Y") * thirdPersonOrbitSensitivity;
            }

            thirdPersonOrbitPitch = Mathf.Clamp(thirdPersonOrbitPitch, thirdPersonPitchLimits.x, thirdPersonPitchLimits.y);

            Vector3 back = Quaternion.Euler(thirdPersonOrbitPitch, thirdPersonYaw, 0f) * Vector3.back;
            float allowed = ThirdPersonClearDistance(thirdPersonFocus, back, thirdPersonDistance);

            // Snap in when something gets in the way, ease back out when it clears.
            thirdPersonCurrentDistance = allowed < thirdPersonCurrentDistance
                ? allowed
                : Mathf.Lerp(thirdPersonCurrentDistance, allowed, 1f - Mathf.Exp(-4f * dt));

            Vector3 position = thirdPersonFocus + back * thirdPersonCurrentDistance;
            Vector3 look = thirdPersonFocus - position;
            Quaternion rotation = look.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(look, Vector3.up)
                : cameraTransform.rotation;

            thirdPersonTimer += dt;

            if (thirdPersonTimer < thirdPersonTransitionTime)
            {
                float t = Mathf.Clamp01(thirdPersonTimer / thirdPersonTransitionTime);
                float smoothT = t * t * (3f - 2f * t);
                position = Vector3.Lerp(thirdPersonStartPosition, position, smoothT);
                rotation = Quaternion.Slerp(thirdPersonStartRotation, rotation, smoothT);
            }

            cameraTransform.SetPositionAndRotation(position, rotation);
        }

        /// <summary>How far the camera can sit from the focus along <paramref name="direction"/> without entering a wall.</summary>
        float ThirdPersonClearDistance(Vector3 focus, Vector3 direction, float maxDistance)
        {
            int count = Physics.SphereCastNonAlloc(focus, thirdPersonCollisionRadius, direction, cameraHits,
                maxDistance, thirdPersonCollisionMask, QueryTriggerInteraction.Ignore);

            float best = maxDistance;

            for (int i = 0; i < count; i++)
            {
                Collider c = cameraHits[i].collider;

                // distance 0 = already overlapping at the focus (e.g. the body lies against a wall): not a blocker.
                if (c == null || cameraHits[i].distance <= 0f)
                    continue;

                // The player and its (possibly detached) body never block the view.
                if (IsOwnCollider(c))
                    continue;

                best = Mathf.Min(best, cameraHits[i].distance);
            }

            return Mathf.Max(best, 0.3f);
        }

        /// <summary>Glues the camera to a ragdoll bone, keeping its current offset to that bone.</summary>
        bool AttachCameraToRagdoll()
        {
            if (cameraFollowAnchor != null)
                return true;   // already riding the ragdoll (killed while knocked down)

            if (cameraTransform == null || !CanRagdoll)
                return false;

            Transform anchor = cameraRagdollAnchor;

            if (anchor == null)
            {
                Rigidbody nearest = bodyRagdoll.NearestBody(cameraTransform.position);
                anchor = nearest != null ? nearest.transform : null;
            }

            if (anchor == null)
                return false;

            cameraAnchorLocalPosition = anchor.InverseTransformPoint(cameraTransform.position);
            cameraAnchorLocalRotation = Quaternion.Inverse(anchor.rotation) * cameraTransform.rotation;
            cameraFollowAnchor = anchor;
            return true;
        }

        // ---------------- knockdown ----------------

        void KnockDown(Vector3 launchVelocity, float downTime)
        {
            Vector3 hitPoint = BodyHitPoint();

            if (IsKnockedDown)
            {
                // Hit again while down (invulnerableWhileKnockedDown off): juggle and restart the timer.
                bodyRagdoll.Launch(launchVelocity, hitPoint, Vector3.zero, launchHitStrength);
                bodyRagdoll.ResetImpact();
            }
            else
            {
                CharacterController characterController = GetComponent<CharacterController>();
                Vector3 velocity = characterController != null ? characterController.velocity : Vector3.zero;

                IsKnockedDown = true;
                SetSystemsEnabled(false);

                if (weaponRoot != null)
                    weaponRoot.SetActive(false);

                // The body flies free; the player root then trails it so enemies, lock-on and
                // the get-up position all follow where the body really is.
                DetachBody();
                bodyRagdoll.Launch(launchVelocity, hitPoint, velocity, launchHitStrength);
                StartRagdollCamera();
                onKnockedDown?.Invoke();
            }

            if (knockdownRoutine != null)
                StopCoroutine(knockdownRoutine);

            knockdownRoutine = StartCoroutine(KnockdownRoutine(downTime));
        }

        IEnumerator KnockdownRoutine(float downTime)
        {
            CharacterController characterController = GetComponent<CharacterController>();
            float elapsed = 0f;
            bool impactPlayed = false;

            while (true)
            {
                elapsed += Time.deltaTime;
                FollowBodyWithRoot(characterController);

                if (!impactPlayed && bodyRagdoll.HasImpacted)
                {
                    impactPlayed = true;

                    if (audioSource != null && groundImpactSound != null)
                    {
                        audioSource.pitch = Random.Range(damagePitchRange.x, damagePitchRange.y);
                        audioSource.PlayOneShot(groundImpactSound);
                    }
                }

                bool settled = bodyRagdoll.Speed <= settleSpeed;

                if (elapsed >= downTime && (settled || elapsed >= downTime + maxExtraDownTime))
                    break;

                yield return null;
            }

            yield return GetUp(characterController);
            knockdownRoutine = null;
        }

        /// <summary>Moves the player root under the flying body, sliding along walls so it never ends up inside one.</summary>
        void FollowBodyWithRoot(CharacterController characterController)
        {
            if (!bodyDetached || bodyRagdoll.RootBody == null)
                return;

            Vector3 delta = bodyRagdoll.RootBody.position - transform.position;
            delta.y = 0f;

            if (characterController != null && characterController.enabled)
                characterController.Move(delta + Vector3.down * (10f * Time.deltaTime));
            else
                transform.position += delta;
        }

        IEnumerator GetUp(CharacterController characterController)
        {
            FollowBodyWithRoot(characterController);

            Vector3 cameraWorldPosition = cameraTransform != null ? cameraTransform.position : Vector3.zero;
            Quaternion cameraWorldRotation = cameraTransform != null ? cameraTransform.rotation : Quaternion.identity;

            BodycamBodyVisibility visibility = thirdPersonActive
                ? bodyRagdoll.GetComponentInChildren<BodycamBodyVisibility>()
                : null;

            StopRagdollCamera(false);   // near clip is restored once the camera is back up
            bodyRagdoll.Deactivate();
            ReattachBody();

            // Seen from outside, a headless body would show until the camera is back in the head.
            if (visibility != null)
                visibility.ForceShowWholeBody = true;

            if (cameraTransform != null)
            {
                // Start the blend from where the ragdoll left the camera.
                cameraTransform.SetPositionAndRotation(cameraWorldPosition, cameraWorldRotation);
                Vector3 fromPosition = cameraTransform.localPosition;
                Quaternion fromRotation = cameraTransform.localRotation;

                // Level the controller's pitch so it takes over from the pose we blend to.
                BodycamFPSController controller = GetComponent<BodycamFPSController>();

                if (controller != null)
                    controller.LookPitch = 0f;

                float elapsed = 0f;

                while (elapsed < getUpDuration)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / getUpDuration);
                    float smoothT = t * t * (3f - 2f * t);

                    cameraTransform.localPosition = Vector3.Lerp(fromPosition, cameraStartPosition, smoothT);
                    cameraTransform.localRotation = Quaternion.Slerp(fromRotation, cameraStartRotation, smoothT);

                    if (visibility != null && t > 0.85f)
                        visibility.ForceShowWholeBody = false;

                    yield return null;
                }

                cameraTransform.localPosition = cameraStartPosition;
                cameraTransform.localRotation = cameraStartRotation;
            }

            if (visibility != null)
                visibility.ForceShowWholeBody = false;

            RestoreNearClip();
            IsKnockedDown = false;
            invulnerableUntil = Time.time + getUpInvulnerability;
            SetSystemsEnabled(true);

            if (weaponRoot != null)
                weaponRoot.SetActive(true);

            onGetUp?.Invoke();
        }

        void DetachBody()
        {
            Transform body = bodyRagdoll.transform;

            // Only a separate model can be detached (not when the ragdoll sits on the player root).
            if (bodyDetached || body == transform || !body.IsChildOf(transform))
                return;

            bodyOriginalParent = body.parent;
            bodyLocalPosition = body.localPosition;
            bodyLocalRotation = body.localRotation;
            bodyLocalScale = body.localScale;
            body.SetParent(null, true);
            bodyDetached = true;
        }

        void ReattachBody()
        {
            if (!bodyDetached || bodyRagdoll == null)
                return;

            Transform body = bodyRagdoll.transform;
            body.SetParent(bodyOriginalParent, false);
            body.localPosition = bodyLocalPosition;
            body.localRotation = bodyLocalRotation;
            body.localScale = bodyLocalScale;
            bodyDetached = false;
        }

        // ---------------- death ----------------

        IEnumerator RagdollDeathSequence()
        {
            if (!StartRagdollCamera())
                yield break;

            float elapsed = 0f;

            while (!bodyRagdoll.HasImpacted && elapsed < maxRagdollFallTime)
            {
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (audioSource != null && groundImpactSound != null)
            {
                audioSource.pitch = 1f;
                audioSource.PlayOneShot(groundImpactSound);
            }

            if (enableImpactBlackout)
                blackoutRoutine = StartCoroutine(BlackoutAfterImpact());

            if (autoRespawn)
            {
                yield return new WaitForSeconds(autoRespawnDelay);
                Respawn();
            }
        }

        void LateUpdate()
        {
            if (thirdPersonActive && cameraTransform != null)
            {
                UpdateThirdPersonCamera();
                return;
            }

            if (cameraFollowAnchor == null || cameraTransform == null)
                return;

            Vector3 desired = cameraFollowAnchor.TransformPoint(cameraAnchorLocalPosition);
            Rigidbody bone = cameraFollowAnchor.GetComponent<Rigidbody>();
            Vector3 boneCenter = bone != null ? bone.worldCenterOfMass : cameraFollowAnchor.position;

            // Push out instantly when the camera would enter something, relax slowly so it doesn't jitter.
            Vector3 correction = ResolveBodycamPosition(boneCenter, desired) - desired;
            bodycamCorrection = correction.sqrMagnitude >= bodycamCorrection.sqrMagnitude
                ? correction
                : Vector3.Lerp(bodycamCorrection, correction, 1f - Mathf.Exp(-10f * Time.deltaTime));

            cameraTransform.SetPositionAndRotation(
                desired + bodycamCorrection,
                cameraFollowAnchor.rotation * cameraAnchorLocalRotation);
        }

        IEnumerator DeathSequence()
        {
            if (cameraTransform == null)
                yield break;

            Vector3 startPosition = cameraTransform.localPosition;
            Quaternion startRotation = cameraTransform.localRotation;
            float side = randomizeFallSide && Random.value < 0.5f ? -1f : 1f;

            Quaternion balanceRotation = startRotation * Quaternion.Euler(-7f, side * 5f, -side * 13f);
            yield return AnimateCamera(startPosition, startPosition + new Vector3(-side * 0.025f, -0.04f, 0f),
                startRotation, balanceRotation, lossOfBalanceDuration, 0.25f);

            Vector3 groundPosition = cameraStartPosition + Vector3.Scale(deathLocalPositionOffset, new Vector3(side, 1f, 1f));
            Quaternion groundRotation = cameraStartRotation * Quaternion.Euler(
                deathLocalRotation.x, deathLocalRotation.y * side, deathLocalRotation.z * side);

            yield return AnimateFallCamera(cameraTransform.localPosition, groundPosition,
                cameraTransform.localRotation, groundRotation, fallDuration, fallShake, side);

            if (audioSource != null && groundImpactSound != null)
            {
                audioSource.pitch = 1f;
                audioSource.PlayOneShot(groundImpactSound);
            }

            if (enableImpactBlackout)
                blackoutRoutine = StartCoroutine(BlackoutAfterImpact());

            Vector3 impactPosition = groundPosition + new Vector3(0f, impactBounce, -impactBounce * 0.35f);
            Quaternion impactRotation = groundRotation * Quaternion.Euler(-4f, 0f, -side * 3f);
            yield return AnimateCamera(groundPosition, impactPosition, groundRotation, impactRotation,
                impactDuration, fallShake * 1.7f);

            yield return AnimateCamera(impactPosition, groundPosition, impactRotation, groundRotation,
                settleDuration, fallShake * 0.25f);

            if (enableFallenCameraMotion)
                fallenMotionRoutine = StartCoroutine(FallenCameraMotion(groundPosition, groundRotation));

            if (autoRespawn)
            {
                yield return new WaitForSeconds(autoRespawnDelay);
                Respawn();
            }
        }

        IEnumerator FallenCameraMotion(Vector3 basePosition, Quaternion baseRotation)
        {
            float timer = 0f;
            float seed = Random.Range(0f, 100f);

            while (IsDead)
            {
                timer += Time.deltaTime * fallenMotionSpeed;

                float slowX = Mathf.Sin(timer * 0.73f);
                float slowY = Mathf.Sin(timer * 1.17f + 1.4f);
                float breathing = Mathf.Sin(timer * 1.85f);

                float trembleX = (Mathf.PerlinNoise(seed, timer * 3.7f) - 0.5f) * 2f;
                float trembleY = (Mathf.PerlinNoise(seed + 19f, timer * 4.3f) - 0.5f) * 2f;
                float trembleZ = (Mathf.PerlinNoise(seed + 37f, timer * 3.1f) - 0.5f) * 2f;

                Vector3 positionMotion = new Vector3(
                    slowX * fallenPositionAmount * 0.45f,
                    breathing * fallenPositionAmount,
                    slowY * fallenPositionAmount * 0.3f
                );

                Vector3 rotationMotion = new Vector3(
                    slowY * fallenRotationAmount + trembleX * fallenTrembleAmount,
                    slowX * fallenRotationAmount * 0.55f + trembleY * fallenTrembleAmount,
                    breathing * fallenRotationAmount * 0.35f + trembleZ * fallenTrembleAmount
                );

                cameraTransform.localPosition = basePosition + positionMotion;
                cameraTransform.localRotation = baseRotation * Quaternion.Euler(rotationMotion);
                yield return null;
            }
        }

        IEnumerator BlackoutAfterImpact()
        {
            if (blackoutDelay > 0f)
                yield return new WaitForSeconds(blackoutDelay);

            float elapsed = 0f;

            while (elapsed < blackoutFadeDuration)
            {
                elapsed += Time.deltaTime;
                blackoutAlpha = blackoutFadeDuration > 0f
                    ? Mathf.Clamp01(elapsed / blackoutFadeDuration)
                    : 1f;
                yield return null;
            }

            blackoutAlpha = 1f;
            blackoutRoutine = null;
        }

        void OnGUI()
        {
            if (blackoutAlpha <= 0f || blackTexture == null)
                return;

            GUI.depth = 1000;
            Color previousColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, blackoutAlpha);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), blackTexture);
            GUI.color = previousColor;
        }

        IEnumerator AnimateCamera(Vector3 fromPosition, Vector3 toPosition,
            Quaternion fromRotation, Quaternion toRotation, float duration, float shakeAmount)
        {
            float elapsed = 0f;
            float seed = Random.Range(0f, 100f);

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
                float smoothT = t * t * (3f - 2f * t);
                float remainingShake = shakeAmount * (1f - t);

                Vector3 shake = new Vector3(
                    Mathf.PerlinNoise(seed, elapsed * 24f) - 0.5f,
                    Mathf.PerlinNoise(seed + 11f, elapsed * 27f) - 0.5f,
                    Mathf.PerlinNoise(seed + 23f, elapsed * 21f) - 0.5f
                ) * remainingShake;

                cameraTransform.localPosition = Vector3.LerpUnclamped(fromPosition, toPosition, smoothT) + shake;
                cameraTransform.localRotation = Quaternion.SlerpUnclamped(fromRotation, toRotation, smoothT) *
                                                Quaternion.Euler(shake * 80f);
                yield return null;
            }

            cameraTransform.localPosition = toPosition;
            cameraTransform.localRotation = toRotation;
        }

        IEnumerator AnimateFallCamera(Vector3 fromPosition, Vector3 toPosition,
            Quaternion fromRotation, Quaternion toRotation, float duration, float shakeAmount, float fallSide)
        {
            float elapsed = 0f;
            float seed = Random.Range(0f, 100f);
            float phase = Random.Range(-0.35f, 0.35f);

            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
                float smoothT = t * t * (3f - 2f * t);
                float envelope = Mathf.Sin(t * Mathf.PI);
                float wave = Mathf.Sin((t * fallSwayCycles * Mathf.PI * 2f) + phase);
                float secondaryWave = Mathf.Sin((t * fallSwayCycles * 1.47f * Mathf.PI * 2f) + 1.2f);

                float noise = (Mathf.PerlinNoise(seed, elapsed * 7f) - 0.5f) * 2f;
                float irregularWave = wave + noise * fallSwayIrregularity;

                Vector3 swayPosition = Vector3.zero;
                Vector3 swayRotation = Vector3.zero;

                if (enableStrongFallSway)
                {
                    swayPosition = new Vector3(
                        irregularWave * fallSwayPositionAmount * envelope,
                        secondaryWave * fallSwayPositionAmount * 0.22f * envelope,
                        -Mathf.Abs(wave) * fallSwayPositionAmount * 0.3f * envelope
                    );

                    swayRotation = new Vector3(
                        secondaryWave * fallSwayRotationAmount * 0.55f * envelope,
                        irregularWave * fallSwayRotationAmount * 0.7f * envelope,
                        -irregularWave * fallSwayRotationAmount * fallSide * envelope
                    );
                }

                float remainingShake = shakeAmount * (1f - t);
                Vector3 shake = new Vector3(
                    Mathf.PerlinNoise(seed + 13f, elapsed * 24f) - 0.5f,
                    Mathf.PerlinNoise(seed + 29f, elapsed * 27f) - 0.5f,
                    Mathf.PerlinNoise(seed + 41f, elapsed * 21f) - 0.5f
                ) * remainingShake;

                cameraTransform.localPosition = Vector3.LerpUnclamped(fromPosition, toPosition, smoothT) +
                                                swayPosition + shake;
                cameraTransform.localRotation = Quaternion.SlerpUnclamped(fromRotation, toRotation, smoothT) *
                                                Quaternion.Euler(swayRotation + shake * 80f);
                yield return null;
            }

            cameraTransform.localPosition = toPosition;
            cameraTransform.localRotation = toRotation;
        }

        public void Respawn()
        {
            if (blackoutRoutine != null)
            {
                StopCoroutine(blackoutRoutine);
                blackoutRoutine = null;
            }

            blackoutAlpha = 0f;

            if (fallenMotionRoutine != null)
            {
                StopCoroutine(fallenMotionRoutine);
                fallenMotionRoutine = null;
            }

            if (deathRoutine != null)
            {
                StopCoroutine(deathRoutine);
                deathRoutine = null;
            }

            if (knockdownRoutine != null)
            {
                StopCoroutine(knockdownRoutine);
                knockdownRoutine = null;
            }

            IsKnockedDown = false;
            invulnerableUntil = 0f;
            StopRagdollCamera();
            hasLastHitSource = false;
            pendingLaunchVelocity = Vector3.zero;

            if (bodyRagdoll != null)
                bodyRagdoll.Deactivate();

            ReattachBody();

            CharacterController characterController = GetComponent<CharacterController>();
            if (characterController != null)
                characterController.enabled = false;

            transform.SetPositionAndRotation(playerStartPosition, playerStartRotation);

            if (cameraTransform != null)
            {
                cameraTransform.localPosition = cameraStartPosition;
                cameraTransform.localRotation = cameraStartRotation;
            }

            if (characterController != null)
                characterController.enabled = true;

            CurrentHealth = maxHealth;
            UpdateHealthBar();
            IsDead = false;
            SetSystemsEnabled(true);

            if (weaponRoot != null)
                weaponRoot.SetActive(true);

            onRespawn?.Invoke();
        }

        void OnDestroy()
        {
            if (blackTexture != null)
                Destroy(blackTexture);

            // A detached body would otherwise outlive the player.
            if (bodyDetached && bodyRagdoll != null)
                Destroy(bodyRagdoll.gameObject);
        }

        void SetSystemsEnabled(bool value)
        {
            if (systemsToDisable == null)
                return;

            foreach (Behaviour system in systemsToDisable)
            {
                if (system != null && system != this)
                    system.enabled = value;
            }
        }
    }
}