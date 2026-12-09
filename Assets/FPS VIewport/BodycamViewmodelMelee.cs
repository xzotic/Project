using UnityEngine;
using UnityEngine.Events;

namespace PurgeFPS
{
    /// <summary>
    /// Damage types a melee attack can deal. An attack can have more than one
    /// (tick several in the Inspector).
    /// </summary>
    [System.Flags]
    public enum MeleeDamageType
    {
        None = 0,
        Puncture = 1,
        Slicing = 2,
        Impact = 4
    }

    /// <summary>What a target is told about a melee hit.</summary>
    public struct MeleeHitInfo
    {
        public float amount;
        public MeleeDamageType types;
        public Vector3 point;
        public Vector3 normal;
    }

    /// <summary>
    /// Optional. Put this on a target (or any parent of its collider) to receive the damage
    /// together with its types, e.g. to give armour a weakness or resistance.
    /// Targets without it still get the plain damage number as before.
    /// </summary>
    public interface IMeleeDamageable
    {
        void TakeMeleeDamage(MeleeHitInfo hit);
    }

    /// <summary>What happened when an incoming attack met the player's guard.</summary>
    public enum BlockResult
    {
        None,      // not blocking (or the attack came from outside the block angle)
        Blocked,   // normal block: part of the damage is absorbed
        Parried    // hit inside the parry window: all damage is negated
    }

    /// <summary>
    /// First-person melee using a rigged arms viewmodel.
    /// One of these per melee weapon: put it on that weapon's Arms object (child of its slot
    /// in the weapon switcher).
    ///
    /// A weapon has 1 to 3 states. State 1 is configured by the fields below (WEAPON,
    /// ATTACK CHAIN, BLOCK, ANIMATOR STATE NAMES). States 2 and 3 are in EXTRA STATES.
    /// Every state has its own idle, walk, stats, attack chain and block. Switching state plays a
    /// transition animation into the new state's idle. It is possible while idle, and also during the
    /// tail of a swing or of another switch once their unlock times (see STATE SWITCHING) have passed.
    ///
    /// BLOCKING: hold the block key. The first "Parry Window" seconds of a block are a parry
    /// (all damage negated), after that it is a normal block (damage reduced). Incoming damage
    /// has to be routed through ProcessIncomingDamage (see that method).
    ///
    /// The Animator Controller needs, with NO transitions and no parameters:
    ///   - an Idle and a Walk state for every weapon state,
    ///   - one state per attack used in the chains,
    ///   - one Block state per weapon state that can block,
    ///   - one state per switch transition you define.
    /// A state can be used by more than one step (e.g. "Attack 0_1", "Attack 0_2", "Attack 0_1").
    ///
    /// Default state names (already filled in on a new component, change them freely):
    ///   state 1:  Idle,  Walk, Attack 0_1, 0_2, 0_3, Block 0
    ///   state 2:  Idle1, Walk, Attack 1_1, 1_2, 1_3, Block 1
    ///   state 3:  Idle2, Walk, Attack 2_1, 2_2, 2_3, Block 2
    /// </summary>
    [AddComponentMenu("Realistic Bodycam/Viewmodel Melee")]
    public class BodycamViewmodelMelee : MonoBehaviour
    {
        const int MaxStates = 3;

        [System.Serializable]
        public class AttackStep
        {
            [Tooltip("Animator state played for this swing.")]
            public string stateName = "Attack 0_1";

            [Tooltip("Damage types this swing deals. Tick one or more.")]
            public MeleeDamageType damageTypes = MeleeDamageType.Slicing;

            [Tooltip("1 = normal speed, 2 = twice as fast. Hit Delay and Duration scale with it automatically.")]
            public float animationSpeed = 1f;

            [Tooltip("Seconds from click to the hit landing, at normal speed (1).")]
            public float hitDelay = 0.4f;

            [Tooltip("Seconds this swing lasts before the next swing can follow, at normal speed (1).")]
            public float duration = 1f;

            [Tooltip("General damage multiplier for this swing. Final damage = the state's Damage x this (use e.g. 1.5 for a finisher).")]
            public float damageMultiplier = 1f;

            [Tooltip("Stamina spent by this swing. The swing is blocked if there isn't enough.")]
            public float staminaCost = 15f;

            [Tooltip("Optional. Overrides the weapon's swing sound for this step.")]
            public AudioClip swingSound;
        }

        /// <summary>Block settings of one weapon state.</summary>
        [System.Serializable]
        public class BlockSettings
        {
            [Tooltip("Off = this weapon state can't block.")]
            public bool canBlock = true;

            [Tooltip("Animator state held while blocking.")]
            public string blockState = "Block 0";

            [Tooltip("Seconds at the START of a block during which an incoming hit is PARRIED (all damage negated). After this it is a normal block.")]
            public float parryWindow = 0.3f;

            [Tooltip("Share of the damage a normal block absorbs. 0 = none, 1 = all of it.")]
            [Range(0f, 1f)] public float damageReduction = 0.75f;

            [Tooltip("Seconds to blend from the current animation into the Block animation. Lower = snappier. The parry window starts the moment the block starts, so a long blend means the arms reach the guard pose late.")]
            [Min(0f)] public float blockCrossFadeTime = 0.2f;
        }

        /// <summary>Everything that is different in weapon state 2 or 3 (state 1 uses the fields below).</summary>
        [System.Serializable]
        public class WeaponStateConfig
        {
            [Tooltip("Optional label for the Inspector.")]
            public string label = "";

            [Tooltip("Looping idle state of this weapon state.")]
            public string idleState = "Idle1";

            [Tooltip("Looping walk state of this weapon state.")]
            public string walkState = "Walk";

            public float damage = 40f;
            public float attackDistance = 2.5f;

            [Tooltip("Radius of the hit sweep.")]
            public float hitRadius = 0.25f;

            [Tooltip("The combo of this state (length = number of hits).")]
            public AttackStep[] attackChain = new AttackStep[]
            {
                new AttackStep { stateName = "Attack 1_1" },
                new AttackStep { stateName = "Attack 1_2" },
                new AttackStep { stateName = "Attack 1_3" }
            };

            [Tooltip("If you wait longer than this after a swing ends, the combo restarts at step 1.")]
            public float chainResetTime = 1f;

            [Tooltip("Extra pause after the LAST swing of the chain before a new chain can start.")]
            public float chainEndRecovery = 0f;

            public BlockSettings block = new BlockSettings { blockState = "Block 1" };
        }

        /// <summary>The animation played when switching from one state to another (each direction is its own entry).</summary>
        [System.Serializable]
        public class StateTransition
        {
            [Range(1, 3)] public int fromState = 1;
            [Range(1, 3)] public int toState = 2;

            [Tooltip("Animator state played during the switch. It should end on the pose of the new state's idle.")]
            public string animatorState = "Switch 0_1";

            [Tooltip("1 = normal speed. Duration scales with it automatically.")]
            public float animationSpeed = 1f;

            [Tooltip("Seconds the switch takes at normal speed (1). 0 = instant.")]
            public float duration = 1f;

            [Tooltip("Seconds into the switch after which you can attack, block or switch again, cutting off the rest of the animation. 0 = wait for the full Duration. Scales with Animation Speed like Duration.")]
            public float unlockTime = 0.5f;

            public AudioClip sound;
        }

        // The default for a new component: state 2 and state 3 filled in with their own names.
        static WeaponStateConfig DefaultExtraState(int index)
        {
            return new WeaponStateConfig
            {
                label = "State " + (index + 1),
                idleState = "Idle" + index,
                walkState = "Walk",
                attackChain = new AttackStep[]
                {
                    new AttackStep { stateName = "Attack " + index + "_1" },
                    new AttackStep { stateName = "Attack " + index + "_2" },
                    new AttackStep { stateName = "Attack " + index + "_3" }
                },
                block = new BlockSettings { blockState = "Block " + index }
            };
        }

        [Header("REFERENCES")]
        [Tooltip("The arms animator.")]
        public Animator animator;

        [Tooltip("Optional. This weapon's own animator, separate from the arms. Its controller needs the same state names (Idle, Walk, every attack, block and switch state).")]
        public Animator weaponMeshAnimator;
        public AudioSource audioSource;
        public Camera playerCamera;

        [Tooltip("Optional. Blocks attacks while the weapon is being raised or lowered.")]
        public BodycamWeaponSwitcher switcher;

        [Tooltip("The object with the CharacterController (the player root). Used to pick Idle or Walk.")]
        public Transform playerRoot;

        [Tooltip("Optional. Found automatically on the player root.")]
        public BodycamStamina stamina;

        [Header("ANIMATOR STATE NAMES (state 1)")]
        public string idleState = "Idle";
        public string walkState = "Walk";
        public float crossFadeTime = 0.2f;

        [Tooltip("Horizontal speed (m/s) above which the Walk animation plays.")]
        public float walkSpeedThreshold = 0.5f;

        [Header("WEAPON (state 1)")]
        public float damage = 40f;
        public float attackDistance = 2.5f;

        [Tooltip("Radius of the hit sweep.")]
        public float hitRadius = 0.25f;

        public bool holdToRepeat = true;
        public LayerMask hitMask = ~0;

        [Header("ATTACK CHAIN (state 1) (length = number of hits in the combo)")]
        public AttackStep[] attackChain = new AttackStep[]
        {
            new AttackStep { stateName = "Attack 0_1" },
            new AttackStep { stateName = "Attack 0_2" },
            new AttackStep { stateName = "Attack 0_3" }
        };

        [Tooltip("If you wait longer than this after a swing ends, the combo restarts at step 1.")]
        public float chainResetTime = 1f;

        [Tooltip("Extra pause after the LAST swing of the chain before a new chain can start.")]
        public float chainEndRecovery = 0f;

        [Header("BLOCK (state 1)")]
        public BlockSettings block = new BlockSettings { blockState = "Block 0" };

        [Header("EXTRA STATES (up to 2: the first is state 2, the second is state 3. Delete entries for weapons with fewer states)")]
        public WeaponStateConfig[] extraStates = new WeaponStateConfig[]
        {
            DefaultExtraState(1),
            DefaultExtraState(2)
        };

        [Header("STATE SWITCHING")]
        [Tooltip("One entry per direction you want animated (1>2, 2>1, 1>3, 3>1, 2>3, 3>2). A direction without an entry switches instantly.")]
        public StateTransition[] stateTransitions = new StateTransition[0];

        [Tooltip("Off = switching is only allowed while the Idle animation is playing (or in the tail of a swing / switch, see the other two settings). On = Walk counts too.")]
        public bool allowSwitchWhileWalking = false;

        [Tooltip("Seconds after a swing's hit lands before you can switch state, cutting off the rest of that swing. -1 = wait for the whole swing.")]
        public float switchDelayAfterAttack = 0.25f;

        [Header("BLOCK INPUT & EFFECTS (shared by all states)")]
        [Tooltip("After releasing the block, wait this long before blocking again.")]
        public float blockCooldown = 0.4f;

        [Tooltip("Minimum seconds between two parry windows (measured from when the last one opened). Blocking during the cooldown still works, but as a normal block with no parry window. Stops spam clicking from keeping the parry on.")]
        public float parryCooldown = 1f;

        [Tooltip("Total width of the cone in front of the camera that can be blocked or parried. Attacks from outside it hit normally.")]
        [Range(10f, 360f)] public float blockAngle = 140f;

        public UnityEvent onBlocked;
        public UnityEvent onParried;

        [Header("DEBUG")]
        [Tooltip("Logs when the parry window opens and closes, and when a hit is parried or blocked. Also shows a note on screen while blocking. Editor and development builds only.")]
        public bool debugParryWindow = true;

        [Tooltip("Draws the hit sweep of every weapon state (and where the last swing hit or missed) as gizmos. Visible in the Scene view, and in the Game view when its Gizmos button is on. Editor only.")]
        public bool debugShowHitbox = true;

        [Tooltip("How many seconds the result of the last swing stays drawn.")]
        public float hitboxResultTime = 1f;

        [Header("SFX")]
        public AudioClip swingSound;
        [Tooltip("Played when the swing hits an enemy or a damageable target.")]
        public AudioClip hitSound;

        [Tooltip("Played when the swing hits anything else (walls, floor, props). Empty = silent.")]
        public AudioClip hitWorldSound;

        public AudioClip blockSound;
        public AudioClip parrySound;

        [Tooltip("Random pitch range used by the swing, block and parry sounds.")]
        public Vector2 swingPitchRange = new Vector2(0.9f, 1.1f);

        [Header("EFFECTS")]
        [Tooltip("Optional. Spawned at the hit point.")]
        public GameObject hitEffectPrefab;
        public float hitEffectLifetime = 5f;

        [Header("HIT FEEL")]
        [Tooltip("Seconds the swing (and the enemy's animation) freezes on contact with an enemy. 0 = off.")]
        [Range(0f, 0.2f)] public float hitStopEnemy = 0.07f;

        [Tooltip("Seconds the swing freezes when it hits a wall, floor or prop. 0 = off.")]
        [Range(0f, 0.2f)] public float hitStopWorld = 0.035f;

        [Tooltip("Hit stop grows with the attack step's Damage Multiplier (a heavy finisher hits harder), clamped to this range.")]
        public Vector2 hitFeelScaleRange = new Vector2(0.75f, 1.75f);

        [Tooltip("Random pitch range of the hit sounds.")]
        public Vector2 hitPitchRange = new Vector2(0.92f, 1.08f);

        [Header("PARRY CLASH VFX (sparks, flash, ring and light, built from code)")]
        [Tooltip("Plays a sword clash effect when a hit is parried.")]
        public bool spawnParryClash = true;

        [Tooltip("How far in front of the camera the clash appears, in meters. If the attacker is closer than twice this, it appears halfway to the attacker.")]
        public float parryEffectDistance = 1.1f;

        [Tooltip("Moves the clash up (+) or down (-) from the camera height, in meters.")]
        public float parryEffectHeight = 0f;

        [Tooltip("Scales the whole effect (size, spark speed, light range).")]
        [Min(0.1f)] public float parryClashScale = 1f;

        [Tooltip("Brightness multiplier. Above 1 makes it glow when Bloom is enabled.")]
        [Min(0f)] public float parryClashIntensity = 3f;

        [Min(0)] public int parryClashSparks = 36;
        public Color parrySparkColor = new Color(1f, 0.88f, 0.55f, 1f);
        public Color parryFlashColor = new Color(1f, 0.95f, 0.8f, 1f);

        [Header("BLOCK SPARKS (smaller and dimmer than the parry clash)")]
        [Tooltip("Plays a few small sparks when a hit is blocked (not parried). Uses the parry clash position, color and distance settings.")]
        public bool spawnBlockSparks = true;

        [Tooltip("Size and speed of the block sparks, as a share of the parry clash scale.")]
        [Range(0.1f, 1f)] public float blockSparkScale = 0.5f;

        [Tooltip("Color brightness of the block sparks. Lower = dimmer. Keep it low so they don't glow with Bloom.")]
        [Range(0f, 1f)] public float blockSparkBrightness = 0.35f;

        [Min(0)] public int blockSparkCount = 14;

        /// <summary>Raised with the new state number (1-3) once the weapon has landed in a new state.</summary>
        public event System.Action<int> StateChanged;

        /// <summary>Raised when an incoming attack is blocked or parried.</summary>
        public event System.Action<BlockResult> BlockResolved;

        /// <summary>The current weapon state, 1-3.</summary>
        public int ActiveStateNumber => activeIndex + 1;

        /// <summary>How many states this weapon has (1-3).</summary>
        public int StateCount => states != null ? states.Length : 1;

        public bool IsBlocking => blocking;

        /// <summary>True while a hit would be parried.</summary>
        public bool ParryWindowActive =>
            blocking && blockHasParryWindow && states != null &&
            Time.time - blockStartTime <= states[activeIndex].parryWindow;

        class RuntimeState
        {
            public int idleHash, walkHash;
            public float damage, attackDistance, hitRadius, chainResetTime, chainEndRecovery;
            public AttackStep[] chain;
            public int[] stepHashes;
            public bool canBlock;
            public int blockHash;
            public float parryWindow, blockReduction, blockFadeTime;
        }

        RuntimeState[] states;
        StateTransition[,] transitions;
        int[,] transitionHashes;

        int activeIndex;
        bool switchingState;
        int pendingStateIndex;
        float transitionEndTime;       // the switch animation is over
        float transitionUnlockTime;    // from here on you can act again (the new state becomes active)
        float switchUnlockTime;        // earliest moment a state switch may start

        bool blocking;
        float blockStartTime;
        float blockReleaseTime = -999f;
        bool parryWindowOpen;          // the parry window of the current block is still running
        bool blockHasParryWindow;      // the current block got a parry window at all
        float lastParryWindowStart = -999f;

        int currentHash;
        int comboIndex;
        float nextAttackTime;     // when a new swing may start
        float swingEndTime;       // when the current swing (or state switch) animation is over
        float hitTime;
        float pendingDamage;
        MeleeDamageType pendingTypes;
        bool hitPending;

        Vector3 lastPlayerPosition;

        // Hit stop: animators frozen until hitStopEnd, then given their speed back.
        float hitStopEnd = -1f;
        float swingAnimSpeed = 1f;
        Animator hitStopTarget;
        float hitStopTargetSpeed = 1f;

        // Result of the last hit sweep (only used to draw the hitbox gizmos).
        Vector3 lastSweepOrigin, lastSweepDir, lastHitPoint;
        float lastSweepDistance, lastSweepRadius, lastHitDistance;
        float lastSweepTime = -999f;
        bool lastSweepHit;

        void Awake()
        {
            if (animator == null)
                animator = GetComponent<Animator>();

            if (audioSource == null)
                audioSource = GetComponentInParent<AudioSource>();

            if (playerCamera == null)
                playerCamera = Camera.main;

            if (stamina == null)
                stamina = GetComponentInParent<BodycamStamina>();

            // Build the clash textures and materials now, so the first parry or block doesn't hitch.
            if (spawnParryClash || spawnBlockSparks)
                EnsureClashMaterials();
        }

        void OnValidate()
        {
            if (extraStates != null && extraStates.Length > MaxStates - 1)
                System.Array.Resize(ref extraStates, MaxStates - 1);

            if (stateTransitions != null)
            {
                foreach (StateTransition t in stateTransitions)
                {
                    if (t == null) continue;
                    t.fromState = Mathf.Clamp(t.fromState, 1, MaxStates);
                    t.toState = Mathf.Clamp(t.toState, 1, MaxStates);
                }
            }
        }

        RuntimeState BuildState(string idle, string walk, float dmg, float dist, float radius,
                                float resetTime, float recovery, AttackStep[] chain, BlockSettings blk)
        {
            bool hasBlock = blk != null && blk.canBlock && !string.IsNullOrEmpty(blk.blockState);

            RuntimeState s = new RuntimeState
            {
                idleHash = Animator.StringToHash(idle),
                walkHash = Animator.StringToHash(walk),
                damage = dmg,
                attackDistance = dist,
                hitRadius = radius,
                chainResetTime = resetTime,
                chainEndRecovery = recovery,
                chain = chain ?? new AttackStep[0],
                canBlock = hasBlock,
                blockHash = hasBlock ? Animator.StringToHash(blk.blockState) : 0,
                parryWindow = blk != null ? Mathf.Max(0f, blk.parryWindow) : 0f,
                blockReduction = blk != null ? Mathf.Clamp01(blk.damageReduction) : 0f,
                blockFadeTime = blk != null ? Mathf.Max(0f, blk.blockCrossFadeTime) : 0f
            };

            s.stepHashes = new int[s.chain.Length];

            for (int i = 0; i < s.chain.Length; i++)
                s.stepHashes[i] = Animator.StringToHash(s.chain[i].stateName);

            return s;
        }

        // Called every time this weapon's slot is selected (the slot is activated).
        void OnDisable()
        {
            // Never leave the arms or an enemy frozen if the weapon is put away mid hit-stop.
            EndHitStop();
        }

        void OnEnable()
        {
            int extra = extraStates != null ? Mathf.Min(extraStates.Length, MaxStates - 1) : 0;
            states = new RuntimeState[1 + extra];

            states[0] = BuildState(idleState, walkState, damage, attackDistance, hitRadius,
                                   chainResetTime, chainEndRecovery, attackChain, block);

            for (int i = 0; i < extra; i++)
            {
                WeaponStateConfig e = extraStates[i];
                states[i + 1] = BuildState(e.idleState, e.walkState, e.damage, e.attackDistance,
                                           e.hitRadius, e.chainResetTime, e.chainEndRecovery,
                                           e.attackChain, e.block);
            }

            transitions = new StateTransition[MaxStates, MaxStates];
            transitionHashes = new int[MaxStates, MaxStates];

            if (stateTransitions != null)
            {
                foreach (StateTransition t in stateTransitions)
                {
                    if (t == null) continue;

                    int from = t.fromState - 1;
                    int to = t.toState - 1;

                    if (from < 0 || to < 0 || from >= states.Length || to >= states.Length || from == to)
                        continue;

                    transitions[from, to] = t;
                    transitionHashes[from, to] = Animator.StringToHash(t.animatorState);
                }
            }

            // The weapon remembers its state when you switch away and back.
            // A state switch or block that was interrupted is cancelled.
            if (activeIndex >= states.Length)
                activeIndex = 0;

            switchingState = false;
            blocking = false;
            parryWindowOpen = false;
            blockHasParryWindow = false;
            blockReleaseTime = -999f;
            hitPending = false;
            comboIndex = 0;
            nextAttackTime = 0f;
            swingEndTime = 0f;
            switchUnlockTime = 0f;

            if (playerRoot != null)
                lastPlayerPosition = playerRoot.position;

            int idleHash = states[activeIndex].idleHash;

            ForEachAnimator(a =>
            {
                a.speed = 1f;

                if (a.HasState(0, idleHash))
                    a.Play(idleHash, 0, 0f);
            });
            currentHash = idleHash;

            ValidateAllStateNames();
        }

        // ---------------- setup check (editor and development builds only) ----------------

        bool namesChecked;

        // Logs a warning for every state name in the Inspector that doesn't exist in the Animator
        // Controller (typos, missing spaces...). Runs once, the first time the weapon is enabled.
        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEBUG")]
        void ValidateAllStateNames()
        {
            if (namesChecked)
                return;

            namesChecked = true;

            ValidateStateNames("State 1", idleState, walkState, attackChain, block);

            int extra = extraStates != null ? Mathf.Min(extraStates.Length, MaxStates - 1) : 0;

            for (int i = 0; i < extra; i++)
            {
                WeaponStateConfig e = extraStates[i];
                ValidateStateNames("State " + (i + 2), e.idleState, e.walkState, e.attackChain, e.block);
            }

            if (stateTransitions != null)
            {
                foreach (StateTransition t in stateTransitions)
                {
                    if (t != null)
                        WarnIfMissing(t.animatorState, "Switch " + t.fromState + " > " + t.toState);
                }
            }
        }

        void ValidateStateNames(string label, string idle, string walk, AttackStep[] chain, BlockSettings blk)
        {
            WarnIfMissing(idle, label + " idle");
            WarnIfMissing(walk, label + " walk");

            if (blk != null && blk.canBlock)
                WarnIfMissing(blk.blockState, label + " block");

            if (chain == null)
                return;

            for (int i = 0; i < chain.Length; i++)
                WarnIfMissing(chain[i].stateName, label + " attack " + (i + 1));
        }

        void WarnIfMissing(string stateName, string what)
        {
            if (string.IsNullOrEmpty(stateName))
            {
                Debug.LogWarning("Melee (" + name + "): " + what + " has an empty Animator state name.", this);
                return;
            }

            int hash = Animator.StringToHash(stateName);
            CheckAnimator(animator, hash, stateName, what);
            CheckAnimator(weaponMeshAnimator, hash, stateName, what);
        }

        void CheckAnimator(Animator a, int hash, string stateName, string what)
        {
            if (a == null || a.runtimeAnimatorController == null)
                return;

            if (!a.HasState(0, hash))
                Debug.LogWarning("Melee (" + name + "): " + what + " uses the Animator state \"" + stateName +
                                 "\", which doesn't exist in " + a.runtimeAnimatorController.name +
                                 ". Check the spelling and spaces.", this);
        }

        // Runs an action on the arms animator and on the weapon's own animator (if assigned).
        void ForEachAnimator(System.Action<Animator> action)
        {
            if (animator != null) action(animator);
            if (weaponMeshAnimator != null) action(weaponMeshAnimator);
        }

        // Crossfades every animator to a state on layer 0 and sets their speed.
        // An animator that doesn't have the state is skipped (instead of throwing
        // "Invalid Layer Index" / "State could not be found" errors). The setup check in
        // OnEnable names the states that are missing.
        void CrossFadeAll(int stateHash, float animatorSpeed, float fadeTime)
        {
            swingAnimSpeed = animatorSpeed;

            ForEachAnimator(a =>
            {
                a.speed = animatorSpeed;

                if (a.HasState(0, stateHash))
                    a.CrossFadeInFixedTime(stateHash, fadeTime, 0, 0f);
            });
        }

        void Update()
        {
            AnimateClashLight();

#if UNITY_EDITOR || DEBUG
            if (BodycamInput.Pressed(BodycamInput.ToggleMeleeDebug))
            {
                debugParryWindow = !debugParryWindow;
                Debug.Log("[Melee parry] debug " + (debugParryWindow ? "ON" : "OFF"), this);
            }

            if (BodycamInput.Pressed(BodycamInput.ToggleMeleeHitboxes))
            {
                debugShowHitbox = !debugShowHitbox;
                Debug.Log("[Melee] hitbox display " + (debugShowHitbox ? "ON" : "OFF"), this);
            }
#endif

            float dt = Time.deltaTime;

            if (dt <= 0f || states == null)
                return;

            UpdateHitStop();

            // Horizontal speed from real movement (CharacterController.velocity is unreliable
            // when Move() is called twice per frame, as BodycamFPSController does).
            float speed = 0f;

            if (playerRoot != null)
            {
                Vector3 delta = playerRoot.position - lastPlayerPosition;
                delta.y = 0f;
                speed = delta.magnitude / dt;
                lastPlayerPosition = playerRoot.position;
            }

            // A state switch has finished: the weapon is now in the new state.
            // This has to happen BEFORE the input below, otherwise an attack on the very first
            // free frame would still use the OLD state's chain.
            if (switchingState && Time.time >= transitionUnlockTime)
            {
                switchingState = false;
                SetActiveState(pendingStateIndex);
            }

            bool switching = switcher != null && switcher.IsSwitching;

            if (switching)
            {
                if (blocking)
                    EndBlock();
            }
            else
            {
                HandleStateInput();
                HandleBlockInput();

                bool pressed = holdToRepeat ? BodycamInput.Held(BodycamInput.Attack) : BodycamInput.Pressed(BodycamInput.Attack);

                if (pressed)
                    Attack();
            }

            if (hitPending && Time.time >= hitTime)
            {
                hitPending = false;
                DoHit();
            }

            // Parry window ran out while the block is still held.
            if (blocking && parryWindowOpen && Time.time - blockStartTime > states[activeIndex].parryWindow)
            {
                parryWindowOpen = false;
                DebugLog("parry window CLOSED after " + states[activeIndex].parryWindow.ToString("F2") +
                         "s - now a normal block");
            }

            // Back to Idle / Walk once the swing (or state switch) animation is finished.
            // While blocking, the Block animation is held instead.
            if (!blocking && Time.time >= swingEndTime)
            {
                RuntimeState st = states[activeIndex];
                ChangeState(speed > walkSpeedThreshold ? st.walkHash : st.idleHash);
            }
        }

        // ---------------- blocking and parrying ----------------

        void HandleBlockInput()
        {
            RuntimeState st = states[activeIndex];
            bool held = st.canBlock && BodycamInput.Held(BodycamInput.Block);

            if (blocking)
            {
                if (!held)
                    EndBlock();

                return;
            }

            if (held && CanStartBlock())
                StartBlock(st, BodycamInput.Pressed(BodycamInput.Block));
        }

        bool CanStartBlock()
        {
            if (switchingState || hitPending || Time.time < nextAttackTime)
                return false;

            return Time.time >= blockReleaseTime + blockCooldown;
        }

        void StartBlock(RuntimeState st, bool freshPress)
        {
            blocking = true;
            blockStartTime = Time.time;
            swingEndTime = Mathf.Min(swingEndTime, Time.time);   // blocking cuts off a switch tail

            // A parry window only opens on a deliberate new press (not when the button was
            // already held), and not more often than Parry Cooldown.
            float cooldownLeft = lastParryWindowStart + parryCooldown - Time.time;

            blockHasParryWindow = st.parryWindow > 0f && freshPress && cooldownLeft <= 0f;
            parryWindowOpen = blockHasParryWindow;

            if (blockHasParryWindow)
            {
                lastParryWindowStart = Time.time;
                DebugLog("block started - parry window OPEN for " + st.parryWindow.ToString("F2") + "s");
            }
            else if (st.parryWindow <= 0f)
                DebugLog("block started - this state has no parry window");
            else if (!freshPress)
                DebugLog("block started - NO parry window (the button was already held)");
            else
                DebugLog("block started - NO parry window (parry cooldown, " + cooldownLeft.ToString("F2") + "s left)");

            currentHash = st.blockHash;
            CrossFadeAll(st.blockHash, 1f, st.blockFadeTime);
        }

        void EndBlock()
        {
            blocking = false;
            blockReleaseTime = Time.time;
            // Update returns the animation to Idle / Walk right after this.

            if (parryWindowOpen)
                DebugLog("block released after " + (Time.time - blockStartTime).ToString("F2") +
                         "s - parry window CLOSED early");
            else
                DebugLog("block released after " + (Time.time - blockStartTime).ToString("F2") + "s");

            parryWindowOpen = false;
            blockHasParryWindow = false;
        }

        // ---------------- parry debug (editor and development builds only) ----------------

        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEBUG")]
        void DebugLog(string message)
        {
            if (debugParryWindow)
                Debug.Log("[Melee parry] " + message + "   (t = " + Time.time.ToString("F2") + ")", this);
        }

        GUIStyle debugStyle;

        void OnGUI()
        {
#if UNITY_EDITOR || DEBUG
            if (!debugParryWindow || !blocking || states == null)
                return;

            float window = states[activeIndex].parryWindow;
            float elapsed = Time.time - blockStartTime;
            bool open = blockHasParryWindow && elapsed <= window;

            if (debugStyle == null)
            {
                debugStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 22,
                    fontStyle = FontStyle.Bold
                };
            }

            string text = open
                ? "PARRY WINDOW OPEN   " + Mathf.Max(0f, window - elapsed).ToString("F2") + "s"
                : (blockHasParryWindow ? "BLOCKING (parry window over)" : "BLOCKING (no parry this block)");

            Color previous = GUI.color;
            GUI.color = open ? Color.green : (blockHasParryWindow ? Color.yellow : new Color(1f, 0.5f, 0f));
            GUI.Label(new Rect(0f, Screen.height * 0.72f, Screen.width, 36f), text, debugStyle);
            GUI.color = previous;
#endif
        }

        /// <summary>
        /// Call this BEFORE applying damage to the player and apply the returned number instead.
        /// Inside the parry window the returned damage is 0. After it, the damage is reduced by
        /// the state's Damage Reduction. If the player isn't blocking, the damage is returned
        /// unchanged. This version has no attacker position, so the hit counts as coming from the front.
        /// </summary>
        public float ProcessIncomingDamage(float incomingDamage, out BlockResult result)
        {
            return ProcessIncomingDamage(incomingDamage, Vector3.zero, false, out result);
        }

        /// <summary>
        /// Same, but attacks from outside the Block Angle (e.g. from behind) are not blocked.
        /// </summary>
        public float ProcessIncomingDamage(float incomingDamage, Vector3 sourcePosition, out BlockResult result)
        {
            return ProcessIncomingDamage(incomingDamage, sourcePosition, true, out result);
        }

        float ProcessIncomingDamage(float incomingDamage, Vector3 sourcePosition, bool hasSource, out BlockResult result)
        {
            result = BlockResult.None;

            if (!blocking || states == null || incomingDamage <= 0f)
                return incomingDamage;

            if (hasSource && playerCamera != null)
            {
                Vector3 toSource = sourcePosition - playerCamera.transform.position;

                if (toSource.sqrMagnitude > 0.0001f &&
                    Vector3.Angle(playerCamera.transform.forward, toSource) > blockAngle * 0.5f)
                {
                    DebugLog("hit ignored - it came from outside the block angle");
                    return incomingDamage;
                }
            }

            RuntimeState st = states[activeIndex];
            bool parried = blockHasParryWindow && Time.time - blockStartTime <= st.parryWindow;
            result = parried ? BlockResult.Parried : BlockResult.Blocked;

            DebugLog("hit " + (parried ? "PARRIED" : "BLOCKED") + " " +
                     (Time.time - blockStartTime).ToString("F2") + "s into the block (parry window = " +
                     st.parryWindow.ToString("F2") + "s)");

            AudioClip clip = parried ? parrySound : blockSound;

            if (audioSource != null && clip != null)
            {
                audioSource.pitch = Random.Range(swingPitchRange.x, swingPitchRange.y);
                audioSource.PlayOneShot(clip);
            }

            SpawnClashEffect(sourcePosition, hasSource, parried);

            if (parried)
                onParried?.Invoke();
            else
                onBlocked?.Invoke();

            BlockResolved?.Invoke(result);

            return parried ? 0f : incomingDamage * (1f - st.blockReduction);
        }

        // ---------------- parry clash effect ----------------

        static Texture2D clashGlowTex, clashStarTex, clashRingTex;
        Material clashGlowMat, clashStarMat, clashRingMat;
        Light clashLight;
        float clashLightStart;
        const float ClashLightTime = 0.12f;

        /// <summary>
        /// Plays the sword clash in front of the camera, toward the attacker when its position is known.
        /// A parry gets the full effect, a block only a few small, dim sparks.
        /// </summary>
        void SpawnClashEffect(Vector3 sourcePosition, bool hasSource, bool parried)
        {
            if (parried ? !spawnParryClash : !spawnBlockSparks)
                return;

            Transform cam = playerCamera != null ? playerCamera.transform : transform;
            Vector3 dir = cam.forward;
            float distance = parryEffectDistance;

            if (hasSource)
            {
                // Only the horizontal direction counts: the attacker's position is usually its feet or
                // pivot, and aiming at that would put the clash on the ground.
                Vector3 toSource = sourcePosition - cam.position;
                toSource.y = 0f;

                if (toSource.sqrMagnitude > 0.0001f)
                {
                    dir = toSource.normalized;
                    distance = Mathf.Min(distance, toSource.magnitude * 0.5f);
                }
            }

            EnsureClashMaterials();

            GameObject root = new GameObject("ParryClash");
            root.transform.SetPositionAndRotation(cam.position + dir * distance + Vector3.up * parryEffectHeight, Quaternion.LookRotation(dir));
            Destroy(root, 1.5f);

            float sc = parryClashScale;

            if (!parried)
            {
                ClashSparks(root.transform, sc * blockSparkScale, blockSparkCount, blockSparkBrightness);
                return;
            }

            ClashSparks(root.transform, sc, parryClashSparks, 1f);

            // Flash: soft round glow at the impact point.
            ClashBurst(root.transform, "Flash", clashGlowMat, 1, 0.08f, 0.12f, 0.9f * sc, 0.9f * sc, false,
                parryFlashColor, 0.1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.6f)));

            // Star: two cross-shaped flares with random rotation.
            ClashBurst(root.transform, "Star", clashStarMat, 2, 0.12f, 0.2f, 0.85f * sc, 1.4f * sc, true,
                parryFlashColor, 0.15f, new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.2f, 1f), new Keyframe(1f, 0f)));

            // Ring: shockwave that expands fast, then slows down.
            ClashBurst(root.transform, "Ring", clashRingMat, 1, 0.22f, 0.22f, 1.1f * sc, 1.1f * sc, false,
                parryFlashColor, 0.05f, new AnimationCurve(new Keyframe(0f, 0.1f, 0f, 5f), new Keyframe(1f, 1f, 0.2f, 0f)));

            // Light: a short warm flash, faded in Update.
            GameObject lightObj = new GameObject("Light");
            lightObj.transform.SetParent(root.transform, false);
            clashLight = lightObj.AddComponent<Light>();
            clashLight.type = LightType.Point;
            clashLight.color = parryFlashColor;
            clashLight.range = 5f * sc;
            clashLight.intensity = 4f;
            clashLight.shadows = LightShadows.None;
            clashLightStart = Time.time;
        }

        // A cone of stretched sparks that shrink and fall. Brightness scales the spark colors (1 = full).
        void ClashSparks(Transform parent, float sc, int count, float brightness)
        {
            Color fade = new Color(1f, 0.35f, 0.05f, 1f);

            ParticleSystem sparks = NewClashSystem(parent, "Sparks", clashGlowMat);
            var m = sparks.main;
            m.duration = 0.1f; m.loop = false; m.playOnAwake = false;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.4f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(5f * sc, 14f * sc);
            m.startSize = new ParticleSystem.MinMaxCurve(0.025f * sc, 0.06f * sc);
            m.startColor = Color.white;
            m.gravityModifier = 1.2f;
            m.maxParticles = Mathf.Max(8, count + 4);
            var em = sparks.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Clamp(count, 0, 1000)) });
            var sh = sparks.shape;
            sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 70f; sh.radius = 0.02f * sc;
            var lim = sparks.limitVelocityOverLifetime;
            lim.enabled = true; lim.limit = 14f * 0.35f * sc; lim.dampen = 0.15f;
            ClashFade(sparks, parrySparkColor * brightness, fade * brightness, 0.5f);
            ClashSize(sparks, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.15f)));
            var r = sparks.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.cameraVelocityScale = 0f; r.velocityScale = 0.05f; r.lengthScale = 2f;
            sparks.Play();
        }

        void AnimateClashLight()
        {
            if (clashLight == null)
                return;

            float t = (Time.time - clashLightStart) / ClashLightTime;

            if (t >= 1f)
                clashLight.enabled = false;
            else
                clashLight.intensity = 4f * (1f - t) * (1f - t);
        }

        void OnDestroy()
        {
            if (clashGlowMat != null) Destroy(clashGlowMat);
            if (clashStarMat != null) Destroy(clashStarMat);
            if (clashRingMat != null) Destroy(clashRingMat);
        }

        ParticleSystem NewClashSystem(Transform parent, string objName, Material mat)
        {
            GameObject go = new GameObject(objName);
            go.transform.SetParent(parent, false);
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); // it starts playing with defaults
            ParticleSystemRenderer pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            pr.receiveShadows = false;
            return ps;
        }

        // A burst of stationary billboards (flash, star, ring) that fade out and change size over their life.
        void ClashBurst(Transform parent, string objName, Material mat, int count, float lifeMin, float lifeMax,
                        float sizeMin, float sizeMax, bool randomRotation, Color color, float fadeStart, AnimationCurve size)
        {
            ParticleSystem ps = NewClashSystem(parent, objName, mat);
            var m = ps.main;
            m.duration = 0.1f; m.loop = false; m.playOnAwake = false;
            m.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            m.startColor = Color.white;
            m.maxParticles = count + 2;

            if (randomRotation)
                m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var sh = ps.shape;
            sh.enabled = false;
            ClashFade(ps, color, color, fadeStart);
            ClashSize(ps, size);
            ps.Play();
        }

        // Color from -> to over the life. Fully visible until fadeStart (0-1), then fades out.
        static void ClashFade(ParticleSystem ps, Color from, Color to, float fadeStart)
        {
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(from, 0f), new GradientColorKey(to, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, Mathf.Clamp01(fadeStart)), new GradientAlphaKey(0f, 1f) });
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(g);
        }

        static void ClashSize(ParticleSystem ps, AnimationCurve curve)
        {
            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, curve);
        }

        void EnsureClashMaterials()
        {
            if (clashGlowTex == null)
                clashGlowTex = MakeClashTexture(64, (x, y) => { float a = Mathf.Clamp01(1f - Mathf.Sqrt(x * x + y * y)); return a * a; });

            if (clashStarTex == null)
                clashStarTex = MakeClashTexture(128, (x, y) =>
                {
                    float glow = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(x * x + y * y)), 3f);
                    float h = Mathf.Exp(-Mathf.Abs(y) * 30f) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(x)), 1.5f);
                    float v = Mathf.Exp(-Mathf.Abs(x) * 30f) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(y)), 1.5f);
                    return Mathf.Clamp01(glow + h * 0.9f + v * 0.9f);
                });

            if (clashRingTex == null)
                clashRingTex = MakeClashTexture(128, (x, y) =>
                {
                    float rad = Mathf.Sqrt(x * x + y * y);
                    float d = (rad - 0.8f) / 0.08f;
                    return rad >= 1f ? 0f : Mathf.Exp(-d * d);
                });

            if (clashGlowMat == null) clashGlowMat = MakeClashMaterial(clashGlowTex);
            if (clashStarMat == null) clashStarMat = MakeClashMaterial(clashStarTex);
            if (clashRingMat == null) clashRingMat = MakeClashMaterial(clashRingTex);

            // Applied every time so the intensity can be tuned while playing.
            Color bright = new Color(parryClashIntensity, parryClashIntensity, parryClashIntensity, 1f);

            foreach (Material mat in new[] { clashGlowMat, clashStarMat, clashRingMat })
            {
                if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", bright);
            }
        }

        // Additive, unlit particle material. URP's Particles/Unlit, or the legacy additive shader as a fallback.
        // In a build, keep the shader from being stripped (Project Settings > Graphics > Always Included Shaders).
        static Material MakeClashMaterial(Texture2D tex)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            bool urp = shader != null;

            if (!urp)
                shader = Shader.Find("Legacy Shaders/Particles/Additive");

            if (shader == null)
                shader = Shader.Find("Sprites/Default");

            Material m = new Material(shader);
            m.hideFlags = HideFlags.HideAndDontSave;

            if (urp)
            {
                SetClashFloat(m, "_Surface", 1f);   // transparent
                SetClashFloat(m, "_Blend", 2f);     // additive
                SetClashFloat(m, "_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                SetClashFloat(m, "_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                SetClashFloat(m, "_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                SetClashFloat(m, "_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                SetClashFloat(m, "_ZWrite", 0f);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                m.SetTexture("_BaseMap", tex);
            }
            else
            {
                m.mainTexture = tex;

                if (m.HasProperty("_TintColor"))
                    m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));
            }

            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        static void SetClashFloat(Material m, string property, float value)
        {
            if (m.HasProperty(property))
                m.SetFloat(property, value);
        }

        // x and y go from -1 to 1 across the texture. The returned value is used as the alpha (white color).
        static Texture2D MakeClashTexture(int size, System.Func<float, float, float> value)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color32[] pixels = new Color32[size * size];

            for (int j = 0; j < size; j++)
            {
                for (int i = 0; i < size; i++)
                {
                    float x = (i + 0.5f) / size * 2f - 1f;
                    float y = (j + 0.5f) / size * 2f - 1f;
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(value(x, y)) * 255f);
                    pixels[j * size + i] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        // ---------------- hitbox visualizer (editor only) ----------------

#if UNITY_EDITOR
        // Green = state 1, cyan = state 2, magenta = state 3. The active state is bright, the others faint.
        // After a swing, the sphere where the sweep stopped is drawn red (hit) or orange (miss),
        // with a yellow dot at the exact hit point.
        void OnDrawGizmos()
        {
            if (!debugShowHitbox)
                return;

            Camera cam = playerCamera != null ? playerCamera : Camera.main;

            if (cam == null)
                return;

            Transform c = cam.transform;
            int active = Application.isPlaying && states != null ? activeIndex : 0;

            DrawSweepGizmo(c, attackDistance, hitRadius, Color.green, active == 0);

            int extra = extraStates != null ? Mathf.Min(extraStates.Length, MaxStates - 1) : 0;

            for (int i = 0; i < extra; i++)
            {
                WeaponStateConfig e = extraStates[i];

                if (e != null)
                    DrawSweepGizmo(c, e.attackDistance, e.hitRadius, i == 0 ? Color.cyan : Color.magenta, active == i + 1);
            }

            float age = Time.time - lastSweepTime;

            if (age >= 0f && age <= hitboxResultTime)
            {
                Vector3 stop = lastSweepOrigin + lastSweepDir * (lastSweepHit ? lastHitDistance : lastSweepDistance);

                Gizmos.color = lastSweepHit ? Color.red : new Color(1f, 0.5f, 0f);
                Gizmos.DrawWireSphere(stop, lastSweepRadius);
                Gizmos.DrawLine(lastSweepOrigin, stop);

                if (lastSweepHit)
                {
                    Gizmos.color = Color.yellow;
                    Gizmos.DrawSphere(lastHitPoint, 0.04f);
                }
            }
        }

        static void DrawSweepGizmo(Transform cam, float distance, float radius, Color color, bool strong)
        {
            color.a = strong ? 0.9f : 0.2f;
            Gizmos.color = color;

            Vector3 start = cam.position;
            Vector3 end = start + cam.forward * distance;
            Vector3 right = cam.right * radius;
            Vector3 up = cam.up * radius;

            Gizmos.DrawWireSphere(start, radius);
            Gizmos.DrawWireSphere(end, radius);
            Gizmos.DrawLine(start + right, end + right);
            Gizmos.DrawLine(start - right, end - right);
            Gizmos.DrawLine(start + up, end + up);
            Gizmos.DrawLine(start - up, end - up);
        }
#endif

        // ---------------- weapon states ----------------

        void HandleStateInput()
        {
            if (states.Length <= 1)
                return;

            int target = -1;

            for (int i = 0; i < BodycamInput.MeleeStanceCount && i < states.Length; i++)
            {
                if (BodycamInput.Pressed(BodycamInput.MeleeStance(i)))
                {
                    target = i;
                    break;
                }
            }

            if (target < 0 && BodycamInput.Pressed(BodycamInput.MeleeCycleStance))
                target = (activeIndex + 1) % states.Length;

            if (target >= 0)
                TrySwitchState(target + 1);
        }

        bool CanSwitchNow()
        {
            if (switchingState || blocking || hitPending || Time.time < switchUnlockTime)
                return false;

            RuntimeState st = states[activeIndex];

            // Idle, or the tail of a swing / state switch that may be cut short.
            if (currentHash == st.idleHash || Time.time < swingEndTime)
                return true;

            return allowSwitchWhileWalking && currentHash == st.walkHash;
        }

        /// <summary>
        /// Switches to weapon state 1-3 (the same numbers as in the Inspector).
        /// Only works while idle. Returns true if the switch started.
        /// </summary>
        public bool TrySwitchState(int stateNumber)
        {
            if (states == null)
                return false;

            int target = stateNumber - 1;

            if (target < 0 || target >= states.Length || target == activeIndex)
                return false;

            if (!CanSwitchNow())
                return false;

            StateTransition t = transitions[activeIndex, target];

            // Switching cuts off whatever is left of the current swing.
            swingEndTime = Mathf.Min(swingEndTime, Time.time);
            nextAttackTime = Mathf.Min(nextAttackTime, Time.time);

            // No transition animation defined for this direction: switch instantly.
            if (t == null || t.duration <= 0f)
            {
                SetActiveState(target);
                ChangeState(states[target].idleHash);
                return true;
            }

            float speed = Mathf.Max(0.05f, t.animationSpeed);

            switchingState = true;
            pendingStateIndex = target;
            comboIndex = 0;

            float length = t.duration / speed;
            float unlock = t.unlockTime > 0f ? Mathf.Min(t.unlockTime / speed, length) : length;

            transitionEndTime = Time.time + length;
            transitionUnlockTime = Time.time + unlock;

            swingEndTime = transitionEndTime;         // the animation keeps playing until here
            nextAttackTime = transitionUnlockTime;    // but you can attack or block from the unlock time
            switchUnlockTime = transitionUnlockTime;  // and switch again

            if (audioSource != null && t.sound != null)
            {
                audioSource.pitch = 1f;
                audioSource.PlayOneShot(t.sound);
            }

            currentHash = transitionHashes[activeIndex, target];
            CrossFadeAll(currentHash, speed, crossFadeTime);

            return true;
        }

        void SetActiveState(int index)
        {
            activeIndex = index;
            comboIndex = 0;
            StateChanged?.Invoke(activeIndex + 1);
        }

        // ---------------- attacking ----------------

        void Attack()
        {
            if (states == null || blocking)
                return;

            RuntimeState st = states[activeIndex];

            if (Time.time < nextAttackTime || st.stepHashes.Length == 0)
                return;

            // Combo restarts if the player waited too long since the last swing ended.
            if (Time.time > swingEndTime + st.chainResetTime || comboIndex >= st.chain.Length)
                comboIndex = 0;

            AttackStep step = st.chain[comboIndex];
            float speed = Mathf.Max(0.05f, step.animationSpeed);

            if (stamina != null && !stamina.TryConsume(step.staminaCost))
                return;

            pendingDamage = st.damage * step.damageMultiplier;
            pendingTypes = step.damageTypes;
            hitTime = Time.time + step.hitDelay / speed;
            hitPending = true;

            swingEndTime = Time.time + step.duration / speed;
            nextAttackTime = swingEndTime;

            AudioClip clip = step.swingSound != null ? step.swingSound : swingSound;

            if (audioSource != null && clip != null)
            {
                audioSource.pitch = Random.Range(swingPitchRange.x, swingPitchRange.y);
                audioSource.PlayOneShot(clip);
            }

            // Always restart the swing animation, even if the same state is used twice in a row.
            currentHash = st.stepHashes[comboIndex];
            CrossFadeAll(currentHash, speed, crossFadeTime);

            comboIndex++;

            if (comboIndex >= st.chain.Length)
            {
                comboIndex = 0;
                nextAttackTime += st.chainEndRecovery;
            }

            // A state switch is allowed a short moment after the hit lands (or after the whole
            // swing if Switch Delay After Attack is negative).
            switchUnlockTime = switchDelayAfterAttack < 0f
                ? nextAttackTime
                : Mathf.Min(hitTime + switchDelayAfterAttack, nextAttackTime);
        }

        // Used for Idle and Walk only.
        void ChangeState(int stateHash)
        {
            if (currentHash == stateHash)
                return;

            currentHash = stateHash;
            CrossFadeAll(stateHash, 1f, crossFadeTime);
        }

        // ---------------- hit feel ----------------

        // Hit stop, longer for enemies and for heavy attack steps.
        void PlayHitFeel(bool hitEnemy, Transform hitTransform)
        {
            RuntimeState st = states[activeIndex];
            float weight = st.damage > 0f ? pendingDamage / st.damage : 1f;
            weight = Mathf.Clamp(weight, hitFeelScaleRange.x, Mathf.Max(hitFeelScaleRange.x, hitFeelScaleRange.y));

            float stop = (hitEnemy ? hitStopEnemy : hitStopWorld) * weight;

            if (stop > 0f)
            {
                Animator victim = hitEnemy ? hitTransform.GetComponentInParent<Animator>() : null;
                StartHitStop(stop, victim);
            }
        }

        void StartHitStop(float duration, Animator victim)
        {
            EndHitStop();

            ForEachAnimator(a => a.speed = 0f);

            if (victim != null && victim != animator && victim != weaponMeshAnimator && victim.enabled)
            {
                hitStopTarget = victim;
                hitStopTargetSpeed = victim.speed;
                victim.speed = 0f;
            }

            hitStopEnd = Time.time + duration;

            // The swing is paused, so everything timed off it waits too.
            swingEndTime += duration;
            nextAttackTime += duration;
            switchUnlockTime += duration;
        }

        void UpdateHitStop()
        {
            if (hitStopEnd >= 0f && Time.time >= hitStopEnd)
                EndHitStop();
        }

        void EndHitStop()
        {
            if (hitStopEnd < 0f)
                return;

            hitStopEnd = -1f;

            // Only un-freeze what is still frozen: a block or new swing may have set its own speed.
            ForEachAnimator(a =>
            {
                if (a.speed == 0f)
                    a.speed = swingAnimSpeed;
            });

            if (hitStopTarget != null && hitStopTarget.speed == 0f)
                hitStopTarget.speed = hitStopTargetSpeed;

            hitStopTarget = null;
        }

        readonly Collider[] overlapBuffer = new Collider[32];

        /// <summary>
        /// Finds what the swing connects with. A sphere cast alone misses anything already
        /// overlapping its start sphere (an enemy pressed right up against the camera), so the
        /// space just in front of the camera is checked first with an overlap test.
        /// </summary>
        bool FindMeleeTarget(Transform cam, RuntimeState st, out Transform hitTransform, out Vector3 hitPoint, out Vector3 hitNormal, out float hitDistance)
        {
            hitTransform = null;
            hitPoint = Vector3.zero;
            hitNormal = -cam.forward;
            hitDistance = 0f;

            // The player's own colliders (character controller, body) are never targets.
            BodycamFPSController owner = GetComponentInParent<BodycamFPSController>();
            Transform self = owner != null ? owner.transform : cam.root;
            Vector3 origin = cam.position;

            // 1. Point blank: anything inside the first stretch of the swing.
            float closeRadius = Mathf.Max(st.hitRadius, 0.3f);
            Vector3 closeCenter = origin + cam.forward * closeRadius;
            int count = Physics.OverlapSphereNonAlloc(closeCenter, closeRadius, overlapBuffer, hitMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                Collider c = overlapBuffer[i];

                if (c == null || c.transform.IsChildOf(self))
                    continue;

                Vector3 point = ClosestPointSafe(c, origin);
                Vector3 to = point - origin;

                // Ignore things behind the camera (e.g. a wall at your back).
                if (to.sqrMagnitude > 0.0001f && Vector3.Dot(to, cam.forward) < 0f)
                    continue;

                // Prefer damageable things over walls and floors, then the nearest.
                bool damageable = c.GetComponentInParent<IMeleeDamageable>() != null;
                float score = to.magnitude - (damageable ? 100f : 0f);

                if (score < best)
                {
                    best = score;
                    hitTransform = c.transform;
                    hitPoint = point;
                    hitDistance = to.magnitude;
                    hitNormal = to.sqrMagnitude > 0.0001f ? -to.normalized : -cam.forward;
                }
            }

            if (hitTransform != null && best < 0f)
                return true;   // a damageable target is right there

            // 2. The normal sweep, skipping the player's own colliders.
            RaycastHit[] hits = Physics.SphereCastAll(origin, st.hitRadius, cam.forward, st.attackDistance, hitMask, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            RaycastHit sweepHit = default;
            bool swept = false;

            foreach (RaycastHit h in hits)
            {
                if (h.collider.transform.IsChildOf(self))
                    continue;

                // Distance 0 means it started overlapped; those were handled above.
                if (h.distance <= 0f)
                    continue;

                if (h.distance < nearest)
                {
                    nearest = h.distance;
                    sweepHit = h;
                    swept = true;
                }
            }

            if (swept && (hitTransform == null || sweepHit.distance < hitDistance))
            {
                hitTransform = sweepHit.transform;
                hitPoint = sweepHit.point;
                hitNormal = sweepHit.normal;
                hitDistance = sweepHit.distance;
            }

            return hitTransform != null;
        }

        static Vector3 ClosestPointSafe(Collider c, Vector3 from)
        {
            // ClosestPoint only works on box, sphere, capsule and convex mesh colliders.
            if (c is MeshCollider mc && !mc.convex)
                return c.ClosestPointOnBounds(from);

            Vector3 p = c.ClosestPoint(from);
            return p == from ? c.bounds.center : p;   // origin inside the collider
        }

        void DoHit()
        {
            if (playerCamera == null)
                return;

            RuntimeState st = states[activeIndex];
            Transform cam = playerCamera.transform;

            bool didHit = FindMeleeTarget(cam, st, out Transform hitTransform, out Vector3 hitPoint, out Vector3 hitNormal, out float hitDistance);

            // Remember the sweep so the hitbox gizmos can show what just happened.
            lastSweepOrigin = cam.position;
            lastSweepDir = cam.forward;
            lastSweepDistance = st.attackDistance;
            lastSweepRadius = st.hitRadius;
            lastSweepTime = Time.time;
            lastSweepHit = didHit;

            if (didHit)
            {
                lastHitPoint = hitPoint;
                lastHitDistance = hitDistance;
            }

            if (!didHit)
                return;

            // What was hit decides the sound: enemies and damageable targets vs. everything else.
            IMeleeDamageable typed = hitTransform.GetComponentInParent<IMeleeDamageable>();
            BodycamRespawningTarget respawning = null;
            BodycamShootableTarget target = null;

            if (typed == null)
            {
                respawning = hitTransform.GetComponentInParent<BodycamRespawningTarget>();

                if (respawning == null)
                    target = hitTransform.GetComponentInParent<BodycamShootableTarget>();
            }

            bool hitEnemy = typed != null || respawning != null || target != null;
            AudioClip clip = hitEnemy ? hitSound : hitWorldSound;

            if (audioSource != null && clip != null)
            {
                audioSource.pitch = Random.Range(hitPitchRange.x, hitPitchRange.y);
                audioSource.PlayOneShot(clip);
            }

            PlayHitFeel(hitEnemy, hitTransform);

            if (hitEffectPrefab != null)
            {
                GameObject fx = Instantiate(hitEffectPrefab, hitPoint, Quaternion.LookRotation(hitNormal));
                Destroy(fx, hitEffectLifetime);
            }

            // Targets that understand damage types get them.
            if (typed != null)
            {
                typed.TakeMeleeDamage(new MeleeHitInfo
                {
                    amount = pendingDamage,
                    types = pendingTypes,
                    point = hitPoint,
                    normal = hitNormal
                });
                return;
            }

            // Everything else gets the plain damage number, as before.
            if (respawning != null)
            {
                respawning.TakeDamage(pendingDamage);
                return;
            }

            if (target != null)
            {
                target.TakeDamage(pendingDamage);
            }
            else
            {
                hitTransform.SendMessageUpwards(
                    "TakeDamage",
                    pendingDamage,
                    SendMessageOptions.DontRequireReceiver
                );
            }
        }
    }
}