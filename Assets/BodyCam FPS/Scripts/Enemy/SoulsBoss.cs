using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

namespace PurgeFPS
{
    /// <summary>One swing of a boss move. Timings are fractions of the animation clip (0 = start, 1 = end).</summary>
    [Serializable]
    public class BossAttackStep
    {
        [Tooltip("Animator trigger that plays this swing.")]
        public string trigger = "Slash_R";

        [Tooltip("Length of the clip in seconds at normal speed. The timings below are fractions of it.")]
        [Min(0.1f)] public float clipLength = 1.4f;

        [Tooltip("Playback speed of the clip. Below 1 = heavier and slower (phase 2 speeds it up further).")]
        [Range(0.2f, 2f)] public float animSpeed = 0.85f;

        [Header("Timing (fraction of the clip)")]
        [Tooltip("The boss turns toward the player until here, then commits to its direction. Earlier = easier to dodge.")]
        [Range(0f, 1f)] public float trackUntil = 0.22f;

        [Tooltip("The swing can hurt from here...")]
        [Range(0f, 1f)] public float hitStart = 0.32f;

        [Tooltip("...until here.")]
        [Range(0f, 1f)] public float hitEnd = 0.55f;

        [Tooltip("If the combo continues, the next swing starts here.")]
        [Range(0f, 1f)] public float chainAt = 0.65f;

        [Tooltip("Faster turning while tracking (rear sweeps whip around).")]
        [Min(0.1f)] public float trackingTurnMultiplier = 1f;

        [Header("Hit")]
        [Min(0f)] public float damage = 30f;

        [Tooltip("Reach of the flat hit wedge, used when the boss has no weapon hitboxes.")]
        public float hitRange = 3.4f;

        [Range(10f, 360f)] public float hitAngle = 110f;

        [Header("Movement")]
        [Tooltip("Distance the boss travels forward during the swing.")]
        [Min(0f)] public float lungeDistance = 0.5f;

        [Tooltip("Aim the lunge at the player (stops just short of them, never further than Lunge Distance). For gap closers.")]
        public bool lungeToPlayer = false;

        [Tooltip("Arc height of a leap during the lunge. 0 = stays on the ground.")]
        [Min(0f)] public float leapHeight = 0f;

        [Header("Impact")]
        [Tooltip("Shockwave around the boss when the swing lands. 0 = none. Hits even if the blade misses.")]
        [Min(0f)] public float shockwaveRadius = 0f;
        [Min(0f)] public float shockwaveDamage = 30f;

        [Tooltip("Camera shake (degrees) on the player when the swing lands, fading with distance. 0 = none.")]
        [Min(0f)] public float impactShake = 0f;

        [Tooltip("Throws the player into ragdoll (needs a Body Ragdoll on the player). Block and parry stop it.")]
        public bool launchesPlayer = false;
        [Min(0f)] public float launchSpeed = 6f;
        [Min(0f)] public float launchUpSpeed = 3.5f;
        [Min(0f)] public float knockdownTime = 1.3f;
    }

    public enum BossMoveCondition
    {
        Any,            // player roughly in front
        PlayerClose,    // player hugging the boss
        PlayerBehind,   // player behind the boss
    }

    public enum BossPhaseUse
    {
        BothPhases,
        Phase1Only,
        Phase2Only
    }

    /// <summary>A boss move: one or more swings played as a combo.</summary>
    [Serializable]
    public class BossMove
    {
        public string name = "Combo";

        [Tooltip("Higher = picked more often.")]
        [Min(0f)] public float weight = 1f;

        public float minRange = 0f;
        public float maxRange = 3.5f;
        public BossMoveCondition condition = BossMoveCondition.Any;
        public BossPhaseUse phase = BossPhaseUse.BothPhases;

        [Tooltip("Used to close distance from afar (leaps, thrusts).")]
        public bool gapCloser = false;

        [Tooltip("Seconds before this move can be used again.")]
        [Min(0f)] public float cooldown = 0f;

        [Tooltip("Cannot be staggered during this move.")]
        public bool hyperArmor = true;

        [Tooltip("Chance each follow-up swing happens. Below 1 = combos of varying length, so the player can't count hits.")]
        [Range(0f, 1f)] public float continueChance = 1f;

        [Tooltip("Extra helpless time after the last swing. This is the punish window.")]
        [Min(0f)] public float extraRecovery = 0.4f;

        public List<BossAttackStep> steps = new List<BossAttackStep>();
    }

    public enum SoulsBossState
    {
        Dormant,
        Prowl,
        Chase,
        Attack,
        Stagger,
        PhaseShift,
        Dead
    }

    public enum ProwlPattern
    {
        Circle,     // strafes around the player
        Stalk,      // walks slowly in
        Stare,      // stands in guard, watching
        BackOff     // gives ground
    }

    /// <summary>
    /// A boss in the style of the big souls-like encounters:
    ///  - wakes when the player comes into its arena, shows a boss health bar
    ///  - prowls between attacks: circles, stalks in, stands and stares, backs off
    ///  - picks moves by distance and position: combos of varying length,
    ///    gap-closing leaps and thrusts, a shove when hugged, a sweep when you get behind it
    ///  - turns slowly, so getting behind it works, but tracks during windups
    ///  - high poise: breaking it (or parrying a swing) staggers it for a punish window
    ///  - second phase at half health: a shockwave slam, then faster, more aggressive, longer combos
    ///  - resets when the player dies
    ///
    /// Build one with GameObject > Enemies > Souls Boss: it sets up the model, weapon, hitbox and animator.
    /// Needs a NavMeshAgent and a Collider. Animator: floats "MoveX", "MoveZ", "MoveAnimSpeed", "AttackSpeed",
    /// triggers "Stagger" and "Die" plus one per attack step; an optional upper-body layer named Guard Layer.
    /// </summary>
    [AddComponentMenu("Enemies/Souls Boss")]
    [RequireComponent(typeof(NavMeshAgent))]
    public class SoulsBoss : LockOnTarget, IMeleeDamageable, IEnemyHitboxOwner
    {
        [Header("IDENTITY")]
        public string bossName = "The Iron Warden";

        [Header("HEALTH & POISE")]
        [Min(1f)] public float maxHealth = 1600f;

        [Tooltip("Damage it takes to break its posture. Bosses have a lot.")]
        [Min(0f)] public float maxPoise = 140f;
        public float poiseRegenDelay = 5f;
        public float poiseRegenRate = 30f;

        [Tooltip("How long a posture break lasts. The punish window.")]
        public float staggerDuration = 2.6f;

        [Tooltip("How long it reels after one of its swings is parried.")]
        public float parryStaggerDuration = 2.2f;

        [Header("DAMAGE TAKEN (1 = normal, 0.5 = resists, 1.5 = weak)")]
        public float slicingMultiplier = 0.9f;
        public float punctureMultiplier = 1f;
        public float impactMultiplier = 1.2f;
        public float firearmMultiplier = 0.6f;

        [Header("SECOND PHASE")]
        public bool hasSecondPhase = true;
        [Range(0.05f, 0.95f)] public float secondPhaseAt = 0.5f;

        [Tooltip("Animation and movement speed in phase 2.")]
        [Range(1f, 2f)] public float phase2SpeedMultiplier = 1.2f;

        [Tooltip("Pauses between attacks are multiplied by this in phase 2.")]
        [Range(0.1f, 1f)] public float phase2PauseMultiplier = 0.55f;

        [Tooltip("Shortest time between two swings landing, in seconds. Set it just above the player's dodge recovery (dodge duration + dodge cooldown) so every hit can be dodged, but only just.")]
        [Min(0f)] public float minTimeBetweenHits = 1.15f;

        [Tooltip("The slam that starts phase 2. Its shockwave knocks the player back.")]
        public BossAttackStep phaseShiftSlam = new BossAttackStep
        {
            trigger = "Overhead", clipLength = 1.6f, animSpeed = 0.9f, trackUntil = 0.2f,
            hitStart = 0.42f, hitEnd = 0.5f, damage = 0f, lungeDistance = 0f,
            shockwaveRadius = 6f, shockwaveDamage = 30f, impactShake = 3f,
            launchesPlayer = true, launchSpeed = 8f, launchUpSpeed = 4f, knockdownTime = 1.2f
        };

        [Tooltip("Glow color of the armour in phase 2 (needs a material with Emission on).")]
        [ColorUsage(false, true)] public Color phase2Glow = new Color(1.6f, 0.35f, 0.05f);

        [Header("ARENA")]
        [Tooltip("Wakes when the player comes this close (with line of sight), or when hit.")]
        public float aggroRange = 16f;
        public bool requireLineOfSight = true;
        public LayerMask lineOfSightBlockers = ~0;

        [Tooltip("Seconds after the player dies before the boss returns to its start, fully healed.")]
        public float resetDelay = 4f;

        [Header("MOVEMENT")]
        public float runSpeed = 4.6f;
        public float prowlSpeed = 2f;

        [Tooltip("Degrees per second. Slow turning lets the player get behind it.")]
        public float turnSpeed = 130f;

        [Tooltip("Degrees per second while lining up a swing.")]
        public float trackingTurnSpeed = 170f;

        [Tooltip("Ground speed the run clip is made for. Sets the walk/run animation playback speed.")]
        [Min(0.1f)] public float runAnimReferenceSpeed = 5.5f;

        [Header("PROWLING (between attacks)")]
        [Tooltip("Distance kept from the player while prowling.")]
        public Vector2 prowlDistance = new Vector2(2.8f, 4.5f);

        [Tooltip("How long a prowl lasts before the next attack (seconds, random between the two).")]
        public Vector2 prowlDuration = new Vector2(0.35f, 0.9f);

        [Min(0f)] public float circleWeight = 3f;
        [Min(0f)] public float stalkWeight = 2f;
        [Min(0f)] public float stareWeight = 0.5f;
        [Min(0f)] public float backOffWeight = 0.3f;

        [Tooltip("Coming closer than this while it prowls provokes an attack.")]
        public float punishDistance = 2.8f;

        [Tooltip("Chance it goes straight into another move after one ends, instead of prowling.")]
        [Range(0f, 1f)] public float followUpChance = 0.65f;

        [Tooltip("Runs at the player beyond this distance (or uses a gap closer).")]
        public float chaseDistance = 6f;

        [Tooltip("Stops the same move being used more than this many times in a row.")]
        [Min(1)] public int maxSameMoveInRow = 2;

        [Header("MOVESET")]
        public List<BossMove> moves = DefaultMoves();

        [Header("REFERENCES (auto-found if empty)")]
        public BodycamPlayerHealth player;
        public Animator animator;

        [Tooltip("The model under the boss. Lifted during leaps.")]
        public Transform modelRoot;

        [Tooltip("Weapon hitboxes. With any assigned, only real blade contact hurts. Empty = a hit wedge in front of the boss.")]
        public EnemyHitbox[] weaponHitboxes;

        [Tooltip("Animator layer that keeps the sword in a two-handed guard while walking. Empty = none.")]
        public string guardLayerName = "Guard";

        [Header("SOUND (all optional)")]
        public AudioSource audioSource;
        public AudioClip[] swingSounds;
        public AudioClip impactSound;
        public AudioClip phaseShiftSound;
        public AudioClip deathSound;

        [Header("UI")]
        public bool showHealthBar = true;

        [Tooltip("Shown across the screen when the boss dies. Empty = nothing.")]
        public string defeatedText = "FOE VANQUISHED";

        [Header("EVENTS")]
        public UnityEvent onEngaged;
        public UnityEvent onPhaseTwo;
        public UnityEvent onDefeated;

        [Header("DEBUG")]
        public bool logMoves = false;
        public bool drawGizmos = true;

        // ---------------- state ----------------

        public SoulsBossState State => state;
        public float CurrentHealth { get; private set; }
        public float CurrentPoise { get; private set; }
        public bool InPhaseTwo => phaseTwo;
        public override bool IsDead => state == SoulsBossState.Dead;

        SoulsBossState state = SoulsBossState.Dormant;
        NavMeshAgent agent;
        Coroutine routine;

        bool engaged;
        bool phaseTwo;
        bool pendingPhaseShift;
        bool armor;

        Vector3 spawnPosition;
        Quaternion spawnRotation;
        Vector3 modelRestPosition;

        // Prowl
        ProwlPattern prowlPattern;
        float prowlEndTime;
        float prowlStartTime;
        float circleDir = 1f;
        float nextCircleFlipCheck;
        float nextChaseMoveCheck;

        // Attacks
        BossMove currentMove;
        BossAttackStep currentStep;
        bool hitWindowOpen;
        bool stepHit;
        int lastHitFrame = -10;
        float lastHitTime = -100f;   // when the last swing's hit window opened (for minTimeBetweenHits)
        BossMove lastMove;
        int sameMoveStreak;
        readonly Dictionary<BossMove, float> moveReadyAt = new Dictionary<BossMove, float>();
        readonly List<BossMove> usableMoves = new List<BossMove>();

        float poiseRegenAt;
        float playerDeadSince = -1f;

        // Animator
        Vector3 lastPosition;
        int guardLayer = -1;
        float guardWeight;
        readonly HashSet<int> animParams = new HashSet<int>();
        static readonly int MoveXHash = Animator.StringToHash("MoveX");
        static readonly int MoveZHash = Animator.StringToHash("MoveZ");
        static readonly int MoveAnimSpeedHash = Animator.StringToHash("MoveAnimSpeed");
        static readonly int AttackSpeedHash = Animator.StringToHash("AttackSpeed");

        // Visuals / UI
        Renderer[] renderers;
        MaterialPropertyBlock glowBlock;
        float glowAmount;
        float shownHealth01 = 1f;
        float trailHealth01 = 1f;
        float trailHoldUntil;
        float barAlpha;
        float defeatedTime = -1f;
        Texture2D whiteTex;
        GUIStyle nameStyle, bannerStyle;

        readonly List<BodycamViewmodelMelee> parryWatch = new List<BodycamViewmodelMelee>();

        bool slamming;
        float SpeedMul => phaseTwo && !slamming ? phase2SpeedMultiplier : 1f;

        // ================================================================ setup

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            agent.updateRotation = false;   // turning is done here, at a limited rate

            CurrentHealth = maxHealth;
            CurrentPoise = maxPoise;
            spawnPosition = transform.position;
            spawnRotation = transform.rotation;
            lastPosition = transform.position;

            if (animator == null)
                animator = GetComponentInChildren<Animator>();

            if (modelRoot == null && animator != null)
                modelRoot = animator.transform;

            if (modelRoot != null)
                modelRestPosition = modelRoot.localPosition;

            if (audioSource == null)
                audioSource = GetComponent<AudioSource>();

            if (animator != null)
            {
                foreach (AnimatorControllerParameter p in animator.parameters)
                    animParams.Add(p.nameHash);

                if (!string.IsNullOrEmpty(guardLayerName))
                    guardLayer = animator.GetLayerIndex(guardLayerName);
            }

            renderers = GetComponentsInChildren<Renderer>();
            glowBlock = new MaterialPropertyBlock();
        }

        void Start()
        {
            if (player == null)
                player = FindFirstObjectByType<BodycamPlayerHealth>();

            // Parries of the boss's swings stagger it.
            if (player != null)
            {
                foreach (BodycamViewmodelMelee m in player.GetComponentsInChildren<BodycamViewmodelMelee>(true))
                {
                    m.BlockResolved += OnPlayerBlockResolved;
                    parryWatch.Add(m);
                }
            }
        }

        void OnDestroy()
        {
            foreach (BodycamViewmodelMelee m in parryWatch)
            {
                if (m != null)
                    m.BlockResolved -= OnPlayerBlockResolved;
            }

            if (whiteTex != null)
                Destroy(whiteTex);
        }

        void Reset()
        {
            moves = DefaultMoves();
        }

        // ================================================================ main loop

        void Update()
        {
            float dt = Time.deltaTime;

            UpdateUI(dt);
            UpdateGlow(dt);

            if (state == SoulsBossState.Dead || dt <= 0f)
                return;

            if (CurrentPoise < maxPoise && Time.time >= poiseRegenAt)
                CurrentPoise = Mathf.Min(maxPoise, CurrentPoise + poiseRegenRate * dt);

            if (player == null)
            {
                UpdateAnimator(dt);
                return;
            }

            // The player died: wait, then go home fully healed (the fight starts over).
            if (player.IsDead)
            {
                if (playerDeadSince < 0f)
                    playerDeadSince = Time.time;

                if (engaged && Time.time - playerDeadSince >= resetDelay)
                    ResetFight();

                if (state == SoulsBossState.Prowl || state == SoulsBossState.Chase)
                    StandGuard();

                UpdateAnimator(dt);
                return;
            }

            playerDeadSince = -1f;

            Vector3 toPlayer = Flat(player.transform.position - transform.position);
            float distance = toPlayer.magnitude;

            switch (state)
            {
                case SoulsBossState.Dormant:
                    if (CanSense(toPlayer, distance))
                        Engage();
                    break;

                case SoulsBossState.Prowl:
                    UpdateProwl(toPlayer, distance, dt);
                    break;

                case SoulsBossState.Chase:
                    UpdateChase(toPlayer, distance);
                    break;
            }

            UpdateAnimator(dt);
        }

        // ================================================================ waking up / reset

        bool CanSense(Vector3 toPlayer, float distance)
        {
            if (distance > aggroRange)
                return false;

            if (!requireLineOfSight)
                return true;

            Vector3 from = transform.position + Vector3.up * 1.8f;
            Vector3 to = player.transform.position + Vector3.up * 1.2f;

            if (Physics.Linecast(from, to, out RaycastHit hit, lineOfSightBlockers, QueryTriggerInteraction.Ignore))
                return hit.transform.IsChildOf(transform) || hit.transform.GetComponentInParent<BodycamPlayerHealth>() != null;

            return true;
        }

        void Engage()
        {
            if (engaged)
                return;

            engaged = true;
            onEngaged?.Invoke();

            if (logMoves)
                Debug.Log($"[{bossName}] engaged", this);

            // Opens with a short stare-down.
            BeginProwl(ProwlPattern.Stare, 0.9f);
        }

        void ResetFight()
        {
            StopRoutine();

            engaged = false;
            phaseTwo = false;
            pendingPhaseShift = false;
            CurrentHealth = maxHealth;
            CurrentPoise = maxPoise;
            shownHealth01 = trailHealth01 = 1f;
            moveReadyAt.Clear();
            lastMove = null;
            sameMoveStreak = 0;

            agent.Warp(spawnPosition);
            transform.rotation = spawnRotation;
            agent.ResetPath();
            state = SoulsBossState.Dormant;
            SetAnimFloat(AttackSpeedHash, 1f);
        }

        void StandGuard()
        {
            agent.ResetPath();
            state = SoulsBossState.Prowl;
            prowlPattern = ProwlPattern.Stare;
            prowlEndTime = float.MaxValue;
        }

        // ================================================================ deciding what to do

        /// <summary>Picks the next action: an attack, a gap closer, a chase, or more prowling.</summary>
        void Decide(bool justAttacked)
        {
            if (state == SoulsBossState.Dead)
                return;

            if (pendingPhaseShift)
            {
                StartRoutine(PhaseShiftRoutine());
                return;
            }

            if (player == null || player.IsDead)
            {
                StandGuard();
                return;
            }

            // Fair play: no attacks on a downed player, it circles while they get up.
            if (player.IsIncapacitated)
            {
                BeginProwl(ProwlPattern.Circle, UnityEngine.Random.Range(1f, 1.8f));
                return;
            }

            Vector3 toPlayer = Flat(player.transform.position - transform.position);
            float distance = toPlayer.magnitude;

            if (justAttacked && UnityEngine.Random.value > (phaseTwo ? Mathf.Min(1f, followUpChance * 1.8f) : followUpChance))
            {
                BeginProwl(PickProwlPattern(distance), RandomProwlTime());
                return;
            }

            BossMove move = PickMove(toPlayer, distance);

            if (move != null)
            {
                StartRoutine(MoveRoutine(move));
                return;
            }

            if (distance > chaseDistance)
            {
                BeginChase();
                return;
            }

            BeginProwl(PickProwlPattern(distance), RandomProwlTime() * 0.6f);
        }

        BossMove PickMove(Vector3 toPlayer, float distance)
        {
            float angle = Vector3.Angle(transform.forward, toPlayer);
            bool behind = angle > 110f;
            bool close = distance < punishDistance;

            float total = 0f;
            List<BossMove> usable = usableMoves;
            usable.Clear();

            foreach (BossMove m in moves)
            {
                if (!MoveUsable(m, distance, angle, behind, close))
                    continue;

                usable.Add(m);
                total += m.weight;
            }

            if (usable.Count == 0 || total <= 0f)
                return null;

            float roll = UnityEngine.Random.value * total;

            foreach (BossMove m in usable)
            {
                roll -= m.weight;

                if (roll <= 0f)
                    return m;
            }

            return usable[usable.Count - 1];
        }

        bool MoveUsable(BossMove m, float distance, float angle, bool behind, bool close)
        {
            if (m == null || m.steps == null || m.steps.Count == 0 || m.weight <= 0f)
                return false;

            if (m.phase == BossPhaseUse.Phase1Only && phaseTwo) return false;
            if (m.phase == BossPhaseUse.Phase2Only && !phaseTwo) return false;

            if (distance < m.minRange || distance > m.maxRange)
                return false;

            if (moveReadyAt.TryGetValue(m, out float readyAt) && Time.time < readyAt)
                return false;

            if (m == lastMove && sameMoveStreak >= maxSameMoveInRow)
                return false;

            switch (m.condition)
            {
                case BossMoveCondition.PlayerBehind:
                    return behind;

                case BossMoveCondition.PlayerClose:
                    return close && angle < 100f;

                default:
                    // Gap closers turn during their windup; other moves need the player roughly in front.
                    return m.gapCloser ? angle < 120f : angle < 75f;
            }
        }

        // ================================================================ prowling

        ProwlPattern PickProwlPattern(float distance)
        {
            float circle = circleWeight;
            float stalk = distance > prowlDistance.y ? stalkWeight * 2f : stalkWeight;
            float stare = stareWeight;
            float back = distance < prowlDistance.x ? backOffWeight * 2.5f : backOffWeight;

            float roll = UnityEngine.Random.value * (circle + stalk + stare + back);

            if ((roll -= circle) <= 0f) return ProwlPattern.Circle;
            if ((roll -= stalk) <= 0f) return ProwlPattern.Stalk;
            if ((roll -= stare) <= 0f) return ProwlPattern.Stare;
            return ProwlPattern.BackOff;
        }

        float RandomProwlTime()
        {
            float t = UnityEngine.Random.Range(prowlDuration.x, prowlDuration.y);
            return phaseTwo ? t * phase2PauseMultiplier : t;
        }

        void BeginProwl(ProwlPattern pattern, float duration)
        {
            state = SoulsBossState.Prowl;
            prowlPattern = pattern;
            prowlStartTime = Time.time;
            prowlEndTime = Time.time + duration;
            circleDir = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            nextCircleFlipCheck = Time.time + 1f;

            agent.ResetPath();
            agent.isStopped = true;

            if (logMoves)
                Debug.Log($"[{bossName}] prowl: {pattern} for {duration:0.0}s", this);
        }

        void UpdateProwl(Vector3 toPlayer, float distance, float dt)
        {
            RotateToward(toPlayer, turnSpeed * SpeedMul);

            Vector3 dir = distance > 0.01f ? toPlayer / distance : transform.forward;
            Vector3 side = Vector3.Cross(Vector3.up, dir) * circleDir;
            float speed = prowlSpeed * SpeedMul;
            Vector3 move = Vector3.zero;

            switch (prowlPattern)
            {
                case ProwlPattern.Circle:
                    move = side * speed;

                    if (distance < prowlDistance.x) move -= dir * speed * 0.6f;
                    else if (distance > prowlDistance.y) move += dir * speed * 0.6f;

                    // Now and then it changes direction mid-circle.
                    if (Time.time >= nextCircleFlipCheck)
                    {
                        nextCircleFlipCheck = Time.time + 1f;

                        if (UnityEngine.Random.value < 0.15f)
                            circleDir = -circleDir;
                    }
                    break;

                case ProwlPattern.Stalk:
                    if (distance > prowlDistance.x)
                        move = dir * speed * 0.8f;
                    break;

                case ProwlPattern.BackOff:
                    if (distance < prowlDistance.y + 1f)
                        move = -dir * speed * 0.75f;
                    break;
            }

            if (move.sqrMagnitude > 0f)
                agent.Move(move * dt);

            // The player walked into reach: punish it.
            bool canPunish = Time.time - prowlStartTime > 0.35f && !player.IsIncapacitated;

            if (canPunish && distance < punishDistance)
            {
                Decide(false);
                return;
            }

            if (distance > chaseDistance + 1f || Time.time >= prowlEndTime)
                Decide(false);
        }

        // ================================================================ chasing

        void BeginChase()
        {
            state = SoulsBossState.Chase;
            agent.isStopped = false;
            agent.speed = runSpeed * SpeedMul;

            if (logMoves)
                Debug.Log($"[{bossName}] chase", this);
        }

        void UpdateChase(Vector3 toPlayer, float distance)
        {
            agent.isStopped = false;
            agent.speed = runSpeed * SpeedMul;
            agent.SetDestination(player.transform.position);

            Vector3 heading = agent.desiredVelocity.sqrMagnitude > 0.01f ? agent.desiredVelocity : toPlayer;
            RotateToward(heading, turnSpeed * 1.8f * SpeedMul);

            // Arrived, or a gap closer fits: act.
            bool gapCloserFits = false;

            if (Time.time >= nextChaseMoveCheck)
            {
                nextChaseMoveCheck = Time.time + 0.25f;
                gapCloserFits = PickMove(toPlayer, distance) != null;
            }

            if (distance <= prowlDistance.y || gapCloserFits)
            {
                agent.ResetPath();
                agent.isStopped = true;
                Decide(false);
            }
        }

        // ================================================================ attacking

        IEnumerator MoveRoutine(BossMove move)
        {
            state = SoulsBossState.Attack;
            currentMove = move;
            armor = move.hyperArmor;

            agent.ResetPath();
            agent.isStopped = true;

            if (move == lastMove)
            {
                sameMoveStreak++;
            }
            else
            {
                lastMove = move;
                sameMoveStreak = 1;
            }

            if (logMoves)
                Debug.Log($"[{bossName}] move: {move.name}", this);

            float progress = 0f;
            BossAttackStep step = null;

            for (int i = 0; i < move.steps.Count; i++)
            {
                step = move.steps[i];

                if (step == null)
                    continue;

                bool continues = i + 1 < move.steps.Count && UnityEngine.Random.value <= move.continueChance;
                float stopAt = continues ? Mathf.Max(step.chainAt, step.hitEnd) : 1f;

                yield return PlayStep(step, stopAt, p => progress = p);

                if (!continues)
                    break;
            }

            // Recovery: the rest of the last swing plus a breather. No armor, no turning: punish it.
            armor = false;

            if (step != null)
            {
                float speed = step.animSpeed * SpeedMul;
                float rest = Mathf.Max(0f, 1f - progress) * step.clipLength / Mathf.Max(speed, 0.05f);
                yield return new WaitForSeconds(rest + move.extraRecovery / SpeedMul);
            }

            moveReadyAt[move] = Time.time + move.cooldown;
            currentMove = null;
            routine = null;

            Decide(true);
        }

        /// <summary>Plays one swing until 'stopAt' (fraction of its clip). Tracks, lunges, leaps and hits.</summary>
        IEnumerator PlayStep(BossAttackStep step, float stopAt, Action<float> reportProgress)
        {
            float speed = step.animSpeed * SpeedMul;

            // Fairness gap: if this swing would land sooner than minTimeBetweenHits after the last one,
            // hold off starting it. The previous clip keeps playing out meanwhile, and the boss keeps
            // facing the player, so the player's dodge is always ready again before the next hit.
            float timeToHit = step.hitStart * step.clipLength / Mathf.Max(speed, 0.05f);
            float earliestStart = lastHitTime + minTimeBetweenHits - timeToHit;

            while (Time.time < earliestStart)
            {
                if (player != null)
                    RotateToward(Flat(player.transform.position - transform.position), trackingTurnSpeed * SpeedMul);

                yield return null;
            }

            currentStep = step;
            stepHit = false;
            hitWindowOpen = false;

            SetAnimFloat(AttackSpeedHash, speed);
            SetTrigger(step.trigger);

            float animTime = 0f;   // seconds of the clip played so far
            float lungeTotal = step.lungeDistance;
            bool lungeLocked = false;
            bool swungSound = false;
            bool impacted = false;
            Vector3 lungeDir = transform.forward;

            float lungeStart = step.trackUntil;
            float lungeEnd = step.leapHeight > 0f ? step.hitStart : (step.hitStart + step.hitEnd) * 0.5f;

            while (true)
            {
                float dt = Time.deltaTime;
                float p = animTime / step.clipLength;

                if (p >= stopAt)
                    break;

                // Tracking: turns toward the player, then commits.
                if (player != null && p < step.trackUntil)
                    RotateToward(Flat(player.transform.position - transform.position), trackingTurnSpeed * step.trackingTurnMultiplier * SpeedMul);

                // The lunge direction and length are fixed the moment tracking ends.
                if (!lungeLocked && p >= lungeStart)
                {
                    lungeLocked = true;
                    lungeDir = transform.forward;

                    if (step.lungeToPlayer && player != null)
                    {
                        float d = Flat(player.transform.position - transform.position).magnitude;
                        lungeTotal = Mathf.Clamp(d - 1.4f, 0f, step.lungeDistance);
                    }
                }

                float advance = dt * speed;
                float nextP = (animTime + advance) / step.clipLength;

                // Lunge and leap, spread over their part of the clip.
                if (lungeLocked && lungeTotal > 0f && lungeEnd > lungeStart && p < lungeEnd)
                {
                    float from = Mathf.Max(p, lungeStart);
                    float to = Mathf.Min(nextP, lungeEnd);

                    if (to > from)
                        agent.Move(lungeDir * lungeTotal * ((to - from) / (lungeEnd - lungeStart)));
                }

                if (modelRoot != null && step.leapHeight > 0f)
                {
                    float u = Mathf.InverseLerp(lungeStart, lungeEnd, p);
                    float arc = p > lungeStart && p < lungeEnd ? 4f * u * (1f - u) : 0f;
                    modelRoot.localPosition = modelRestPosition + Vector3.up * step.leapHeight * arc;
                }

                if (!swungSound && p >= step.hitStart - 0.08f)
                {
                    swungSound = true;
                    PlayRandom(swingSounds, 0.9f, 1.05f);
                }

                // Hit window.
                bool inWindow = p >= step.hitStart && p <= step.hitEnd;

                if (inWindow && !hitWindowOpen)
                {
                    hitWindowOpen = true;
                    lastHitTime = Time.time;
                    SetHitboxes(true);
                }
                else if (!inWindow && hitWindowOpen)
                {
                    hitWindowOpen = false;
                    SetHitboxes(false);
                }

                if (inWindow && !stepHit && !HasHitboxes && PlayerInWedge(step))
                    DealHit(step, step.damage, false);

                if (!impacted && p >= step.hitStart)
                {
                    impacted = true;
                    Impact(step);
                }

                reportProgress?.Invoke(p);
                animTime += advance;
                yield return null;
            }

            reportProgress?.Invoke(Mathf.Min(stopAt, animTime / step.clipLength));

            if (hitWindowOpen)
            {
                hitWindowOpen = false;
                SetHitboxes(false);
            }

            if (modelRoot != null)
                modelRoot.localPosition = modelRestPosition;

            SetAnimFloat(AttackSpeedHash, speed);
        }

        /// <summary>The moment a swing lands: shockwave, camera shake, sound.</summary>
        void Impact(BossAttackStep step)
        {
            if (player == null)
                return;

            Vector3 toPlayer = player.transform.position - transform.position;
            float distance = Flat(toPlayer).magnitude;

            if (step.shockwaveRadius > 0f)
            {
                if (impactSound != null && audioSource != null)
                    audioSource.PlayOneShot(impactSound);

                if (!stepHit && distance <= step.shockwaveRadius && Mathf.Abs(toPlayer.y) < 2.5f)
                    DealHit(step, step.shockwaveDamage, true);
            }

            if (step.impactShake > 0f)
            {
                BodycamFPSController cam = player.GetComponent<BodycamFPSController>();

                if (cam != null)
                {
                    float falloff = Mathf.Clamp01(1f - distance / 18f);

                    if (falloff > 0f)
                        cam.AddCameraShake(0.45f, step.impactShake * falloff, 20f);
                }
            }
        }

        bool HasHitboxes => weaponHitboxes != null && weaponHitboxes.Length > 0;

        void SetHitboxes(bool open)
        {
            if (!HasHitboxes)
                return;

            foreach (EnemyHitbox h in weaponHitboxes)
            {
                if (h == null)
                    continue;

                h.SetAnimatorControlled(false);
                h.SetOpen(open);
            }
        }

        bool PlayerInWedge(BossAttackStep step)
        {
            if (player == null || player.IsDead)
                return false;

            Vector3 to = player.transform.position - transform.position;

            if (Mathf.Abs(to.y) > 2.6f)
                return false;

            to.y = 0f;

            return to.magnitude <= step.hitRange && Vector3.Angle(transform.forward, to) <= step.hitAngle * 0.5f;
        }

        /// <summary>Called by the weapon hitboxes while they are open.</summary>
        public void OnHitboxContact(Collider other, EnemyHitbox hitbox)
        {
            if (state != SoulsBossState.Attack && state != SoulsBossState.PhaseShift)
                return;

            if (!hitWindowOpen || stepHit || currentStep == null || player == null || player.IsDead)
                return;

            if (other.GetComponentInParent<BodycamPlayerHealth>() != player)
                return;

            DealHit(currentStep, currentStep.damage, false);
        }

        void DealHit(BossAttackStep step, float damage, bool shockwave)
        {
            stepHit = true;
            lastHitFrame = Time.frameCount;   // read by the parry check, which runs inside the calls below

            if (damage <= 0f && !step.launchesPlayer)
                return;

            if (step.launchesPlayer)
            {
                Vector3 away = Flat(player.transform.position - transform.position);

                if (away.sqrMagnitude < 0.0001f)
                    away = transform.forward;

                Vector3 velocity = away.normalized * step.launchSpeed + Vector3.up * step.launchUpSpeed;
                player.TakeLaunchHit(damage, transform.position, velocity, step.knockdownTime);
            }
            else
            {
                player.TakeDamageFrom(damage, transform.position);
            }

            if (logMoves)
                Debug.Log($"[{bossName}] {(shockwave ? "shockwave" : step.trigger)} HIT for {damage:0}", this);
        }

        void OnPlayerBlockResolved(BlockResult result)
        {
            // Only a parry of one of OUR swings, landing this very frame, counts.
            if (result != BlockResult.Parried || Time.frameCount - lastHitFrame > 1)
                return;

            if (state == SoulsBossState.Attack)
            {
                if (logMoves)
                    Debug.Log($"[{bossName}] PARRIED", this);

                Stagger(parryStaggerDuration);
            }
        }

        // ================================================================ phase 2

        IEnumerator PhaseShiftRoutine()
        {
            pendingPhaseShift = false;
            state = SoulsBossState.PhaseShift;
            armor = true;
            agent.ResetPath();
            agent.isStopped = true;

            if (phaseShiftSound != null && audioSource != null)
                audioSource.PlayOneShot(phaseShiftSound);

            if (logMoves)
                Debug.Log($"[{bossName}] PHASE TWO", this);

            phaseTwo = true;   // the armour starts glowing now
            onPhaseTwo?.Invoke();

            // Played at phase-1 speed on purpose: the slam is the readable warning.
            slamming = true;
            yield return PlayStep(phaseShiftSlam, 1f, null);
            slamming = false;

            armor = false;
            routine = null;
            CurrentPoise = maxPoise;
            Decide(false);
        }

        // ================================================================ taking damage

        /// <summary>Bullets and body melee (SendMessageUpwards "TakeDamage").</summary>
        public void TakeDamage(float amount)
        {
            ReceiveHit(amount * firearmMultiplier, MeleeDamageType.None);
        }

        /// <summary>The viewmodel melee.</summary>
        public void TakeMeleeDamage(MeleeHitInfo hit)
        {
            ReceiveHit(hit.amount * TypeMultiplier(hit.types), hit.types);
        }

        float TypeMultiplier(MeleeDamageType types)
        {
            float sum = 0f;
            int count = 0;

            if ((types & MeleeDamageType.Slicing) != 0) { sum += slicingMultiplier; count++; }
            if ((types & MeleeDamageType.Puncture) != 0) { sum += punctureMultiplier; count++; }
            if ((types & MeleeDamageType.Impact) != 0) { sum += impactMultiplier; count++; }

            return count > 0 ? sum / count : 1f;
        }

        void ReceiveHit(float amount, MeleeDamageType types)
        {
            if (state == SoulsBossState.Dead || amount <= 0f)
                return;

            if (!engaged)
                Engage();

            CurrentHealth = Mathf.Max(0f, CurrentHealth - amount);
            trailHoldUntil = Time.time + 0.7f;

            if (CurrentHealth <= 0f)
            {
                Die();
                return;
            }

            if (hasSecondPhase && !phaseTwo && !pendingPhaseShift && CurrentHealth <= maxHealth * secondPhaseAt)
            {
                pendingPhaseShift = true;

                // Starts right away unless it is mid-swing; then after the swing.
                if (state == SoulsBossState.Prowl || state == SoulsBossState.Chase || state == SoulsBossState.Stagger)
                {
                    StopRoutine();
                    Decide(false);
                }

                return;
            }

            if (state == SoulsBossState.PhaseShift || state == SoulsBossState.Stagger)
                return;

            float poiseDamage = amount * ((types & MeleeDamageType.Impact) != 0 ? 1.5f : 1f);
            CurrentPoise -= poiseDamage;
            poiseRegenAt = Time.time + poiseRegenDelay;

            if (CurrentPoise <= 0f)
            {
                if (state == SoulsBossState.Attack && armor)
                    CurrentPoise = 0f;   // breaks the moment the armored swing is over
                else
                    Stagger(staggerDuration);
            }
        }

        void Stagger(float duration)
        {
            StopRoutine();
            StartRoutine(StaggerRoutine(duration));
        }

        IEnumerator StaggerRoutine(float duration)
        {
            state = SoulsBossState.Stagger;
            armor = false;
            agent.ResetPath();
            agent.isStopped = true;

            SetAnimFloat(AttackSpeedHash, 1f);
            SetTrigger("Stagger");

            if (logMoves)
                Debug.Log($"[{bossName}] staggered for {duration:0.0}s", this);

            yield return new WaitForSeconds(duration);

            CurrentPoise = maxPoise;
            routine = null;

            // Usually retaliates straight away, sometimes backs off first.
            if (UnityEngine.Random.value < 0.6f)
                Decide(false);
            else
                BeginProwl(ProwlPattern.BackOff, 1.2f);
        }

        void Die()
        {
            StopRoutine();
            state = SoulsBossState.Dead;
            armor = false;
            defeatedTime = Time.time;

            agent.isStopped = true;
            agent.enabled = false;

            SetAnimFloat(AttackSpeedHash, 1f);
            SetTrigger("Die");

            if (deathSound != null && audioSource != null)
                audioSource.PlayOneShot(deathSound);

            foreach (Collider c in GetComponentsInChildren<Collider>())
                c.enabled = false;

            onDefeated?.Invoke();

            if (logMoves)
                Debug.Log($"[{bossName}] defeated", this);
        }

        // ================================================================ helpers

        void StartRoutine(IEnumerator r)
        {
            StopRoutine();
            routine = StartCoroutine(r);
        }

        /// <summary>Stops whatever move is running and cleans up after it.</summary>
        void StopRoutine()
        {
            if (routine != null)
                StopCoroutine(routine);

            routine = null;
            currentMove = null;
            currentStep = null;
            hitWindowOpen = false;
            slamming = false;
            SetHitboxes(false);

            if (modelRoot != null)
                modelRoot.localPosition = modelRestPosition;
        }

        void RotateToward(Vector3 direction, float degreesPerSecond)
        {
            direction.y = 0f;

            if (direction.sqrMagnitude < 0.0001f)
                return;

            Quaternion target = Quaternion.LookRotation(direction.normalized, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, degreesPerSecond * Time.deltaTime);
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        void PlayRandom(AudioClip[] clips, float pitchMin, float pitchMax)
        {
            if (audioSource == null || clips == null || clips.Length == 0)
                return;

            AudioClip clip = clips[UnityEngine.Random.Range(0, clips.Length)];

            if (clip == null)
                return;

            audioSource.pitch = UnityEngine.Random.Range(pitchMin, pitchMax);
            audioSource.PlayOneShot(clip);
        }

        // ================================================================ animation

        void UpdateAnimator(float dt)
        {
            Vector3 velocity = dt > 0f ? Flat(transform.position - lastPosition) / dt : Vector3.zero;
            lastPosition = transform.position;

            if (animator == null)
                return;

            bool locomotion = state == SoulsBossState.Prowl || state == SoulsBossState.Chase || state == SoulsBossState.Dormant;
            float speed = velocity.magnitude;

            // Direction picks the clip, the playback speed matches the feet to the ground speed.
            Vector3 local = transform.InverseTransformDirection(velocity);
            Vector3 dir = speed > 0.05f ? local / speed : Vector3.zero;
            float amount = locomotion ? Mathf.Clamp01(speed / 0.35f) : 0f;

            if (animParams.Contains(MoveXHash)) animator.SetFloat(MoveXHash, dir.x * amount, 0.15f, dt);
            if (animParams.Contains(MoveZHash)) animator.SetFloat(MoveZHash, dir.z * amount, 0.15f, dt);

            // Standing still the idle plays at normal speed.
            SetAnimFloat(MoveAnimSpeedHash, speed < 0.2f ? 1f : Mathf.Clamp(speed / runAnimReferenceSpeed, 0.45f, 1.4f));

            // Sword held in a two-handed guard while walking; full body for swings, staggers and death.
            if (guardLayer >= 0)
            {
                guardWeight = Mathf.MoveTowards(guardWeight, locomotion ? 1f : 0f, dt * 6f);
                animator.SetLayerWeight(guardLayer, guardWeight);
            }
        }

        void SetAnimFloat(int hash, float value)
        {
            if (animator != null && animParams.Contains(hash))
                animator.SetFloat(hash, value);
        }

        void SetTrigger(string trigger)
        {
            if (animator == null || string.IsNullOrEmpty(trigger))
                return;

            int hash = Animator.StringToHash(trigger);

            if (animParams.Contains(hash))
                animator.SetTrigger(hash);
            else
                Debug.LogWarning($"[{bossName}] the Animator has no trigger \"{trigger}\".", this);
        }

        void UpdateGlow(float dt)
        {
            float target = phaseTwo && state != SoulsBossState.Dead ? 1f : 0f;

            if (Mathf.Approximately(glowAmount, target))
                return;

            glowAmount = Mathf.MoveTowards(glowAmount, target, dt * 0.8f);

            foreach (Renderer r in renderers)
            {
                if (r == null || r is ParticleSystemRenderer)
                    continue;

                r.GetPropertyBlock(glowBlock);
                glowBlock.SetColor("_EmissionColor", phase2Glow * glowAmount);
                r.SetPropertyBlock(glowBlock);
            }
        }

        // ================================================================ boss bar

        void UpdateUI(float dt)
        {
            float health01 = maxHealth > 0f ? CurrentHealth / maxHealth : 0f;
            shownHealth01 = health01;

            // The pale trail shows the chunk just lost, then drains after a moment.
            if (trailHealth01 < health01)
                trailHealth01 = health01;
            else if (Time.time >= trailHoldUntil)
                trailHealth01 = Mathf.MoveTowards(trailHealth01, health01, dt * 0.45f);

            bool visible = showHealthBar && engaged && (state != SoulsBossState.Dead || Time.time - defeatedTime < 1.2f);
            barAlpha = Mathf.MoveTowards(barAlpha, visible ? 1f : 0f, dt * 2f);
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint)
                return;

            if (whiteTex == null)
            {
                whiteTex = new Texture2D(1, 1);
                whiteTex.SetPixel(0, 0, Color.white);
                whiteTex.Apply();
            }

            float scale = Screen.height / 1080f;
            Color old = GUI.color;

            if (barAlpha > 0.001f)
                DrawBossBar(scale);

            if (defeatedTime >= 0f && !string.IsNullOrEmpty(defeatedText))
                DrawDefeated(scale);

            GUI.color = old;
        }

        void DrawBossBar(float scale)
        {
            float width = Screen.width * 0.52f;
            float height = 11f * scale;
            float x = (Screen.width - width) * 0.5f;
            float y = Screen.height * 0.86f;
            float border = Mathf.Max(1f, 1.5f * scale);

            if (nameStyle == null)
            {
                nameStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerLeft, fontStyle = FontStyle.Normal };
            }

            nameStyle.fontSize = Mathf.RoundToInt(24f * scale);
            nameStyle.normal.textColor = new Color(0.92f, 0.9f, 0.84f, barAlpha);
            GUI.Label(new Rect(x, y - 36f * scale, width, 32f * scale), bossName, nameStyle);

            Fill(new Rect(x - border, y - border, width + border * 2f, height + border * 2f), new Color(0.35f, 0.3f, 0.22f, 0.9f * barAlpha));
            Fill(new Rect(x, y, width, height), new Color(0.04f, 0.03f, 0.03f, 0.85f * barAlpha));
            Fill(new Rect(x, y, width * trailHealth01, height), new Color(0.85f, 0.68f, 0.3f, 0.9f * barAlpha));
            Fill(new Rect(x, y, width * shownHealth01, height), new Color(0.55f, 0.04f, 0.03f, barAlpha));
            Fill(new Rect(x, y, width * shownHealth01, height * 0.35f), new Color(1f, 0.3f, 0.25f, 0.25f * barAlpha));
        }

        void DrawDefeated(float scale)
        {
            float t = Time.time - defeatedTime - 1.5f;   // starts after the body falls

            if (t < 0f || t > 5f)
                return;

            float alpha = t < 1f ? t : (t > 4f ? 5f - t : 1f);

            if (bannerStyle == null)
            {
                bannerStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            }

            float bandH = 110f * scale;
            float bandY = Screen.height * 0.42f - bandH * 0.5f;
            Fill(new Rect(0f, bandY, Screen.width, bandH), new Color(0f, 0f, 0f, 0.55f * alpha));

            bannerStyle.fontSize = Mathf.RoundToInt(64f * scale);
            bannerStyle.normal.textColor = new Color(0.95f, 0.82f, 0.45f, alpha);
            GUI.Label(new Rect(0f, bandY, Screen.width, bandH), defeatedText, bannerStyle);
        }

        void Fill(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, whiteTex);
        }

        // ================================================================ gizmos

        void OnDrawGizmosSelected()
        {
            if (!drawGizmos)
                return;

            Vector3 p = Application.isPlaying ? transform.position : transform.position;

            Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.5f);
            Gizmos.DrawWireSphere(p, aggroRange);

            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.6f);
            Gizmos.DrawWireSphere(p, prowlDistance.x);
            Gizmos.DrawWireSphere(p, prowlDistance.y);

            Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.5f);
            Gizmos.DrawWireSphere(p, chaseDistance);
        }

        // ================================================================ default moveset

        // Clip lengths of the Human Melee Animations pack (30 fps).
        const float SlashR = 1.4f, SlashL = 1.1f, Overhead = 1.6f, Thrust = 1.37f, Shove = 0.9f;

        static BossAttackStep RightSlash(float dmg, float speed = 1.05f, float lunge = 0.6f) => new BossAttackStep
        {
            trigger = "Slash_R", clipLength = SlashR, animSpeed = speed,
            trackUntil = 0.2f, hitStart = 0.3f, hitEnd = 0.52f, chainAt = 0.6f,
            damage = dmg, hitRange = 3.4f, hitAngle = 130f, lungeDistance = lunge
        };

        static BossAttackStep LeftSlash(float dmg, float speed = 1.05f, float lunge = 0.6f) => new BossAttackStep
        {
            trigger = "Slash_L", clipLength = SlashL, animSpeed = speed,
            trackUntil = 0.18f, hitStart = 0.28f, hitEnd = 0.5f, chainAt = 0.6f,
            damage = dmg, hitRange = 3.4f, hitAngle = 130f, lungeDistance = lunge
        };

        static BossAttackStep OverheadSlam(float dmg, float speed = 1f) => new BossAttackStep
        {
            trigger = "Overhead", clipLength = Overhead, animSpeed = speed,
            trackUntil = 0.3f, hitStart = 0.4f, hitEnd = 0.56f, chainAt = 0.7f,
            damage = dmg, hitRange = 3.8f, hitAngle = 50f, lungeDistance = 1f,
            shockwaveRadius = 1.8f, shockwaveDamage = dmg * 0.4f, impactShake = 1.4f
        };

        static BossAttackStep LeapingSlam(float dmg) => new BossAttackStep
        {
            trigger = "Overhead", clipLength = Overhead, animSpeed = 1f,
            trackUntil = 0.25f, hitStart = 0.42f, hitEnd = 0.56f, chainAt = 0.75f,
            damage = dmg, hitRange = 3.6f, hitAngle = 70f,
            lungeDistance = 9f, lungeToPlayer = true, leapHeight = 2.4f,
            shockwaveRadius = 3.2f, shockwaveDamage = dmg * 0.6f, impactShake = 2.4f,
            launchesPlayer = true, launchSpeed = 6f, launchUpSpeed = 4.5f, knockdownTime = 1.3f
        };

        /// <summary>The built-in moveset, tuned for the Human Melee Animations clips the boss builder uses.</summary>
        public static List<BossMove> DefaultMoves()
        {
            return new List<BossMove>
            {
                new BossMove
                {
                    name = "Cleaving Combo", weight = 3f, maxRange = 3.4f, continueChance = 0.8f, extraRecovery = 0.25f,
                    steps = new List<BossAttackStep> { RightSlash(28f), LeftSlash(28f), OverheadSlam(45f) }
                },
                new BossMove
                {
                    name = "Executioner's Overhead", weight = 2f, maxRange = 3.8f, extraRecovery = 0.35f,
                    steps = new List<BossAttackStep> { OverheadSlam(60f, 0.95f) }
                },
                new BossMove
                {
                    name = "Pommel Shove", weight = 2.5f, maxRange = 2.2f, condition = BossMoveCondition.PlayerClose,
                    cooldown = 4f, extraRecovery = 0.1f,
                    steps = new List<BossAttackStep>
                    {
                        new BossAttackStep
                        {
                            trigger = "Shove", clipLength = Shove, animSpeed = 1f,
                            trackUntil = 0.15f, hitStart = 0.28f, hitEnd = 0.5f, chainAt = 0.6f,
                            damage = 15f, hitRange = 2.4f, hitAngle = 90f, lungeDistance = 0.4f,
                            launchesPlayer = true, launchSpeed = 5f, launchUpSpeed = 2f, knockdownTime = 0.9f
                        }
                    }
                },
                new BossMove
                {
                    name = "Lunging Thrust", weight = 2f, minRange = 4.5f, maxRange = 9f, gapCloser = true,
                    cooldown = 3.5f, extraRecovery = 0.3f,
                    steps = new List<BossAttackStep>
                    {
                        new BossAttackStep
                        {
                            trigger = "Thrust", clipLength = Thrust, animSpeed = 1.05f,
                            trackUntil = 0.28f, hitStart = 0.36f, hitEnd = 0.56f, chainAt = 0.65f,
                            damage = 40f, hitRange = 3f, hitAngle = 40f, lungeDistance = 6.5f, lungeToPlayer = true
                        }
                    }
                },
                new BossMove
                {
                    name = "Leaping Crush", weight = 1.5f, minRange = 6f, maxRange = 13f, gapCloser = true,
                    cooldown = 6f, extraRecovery = 0.4f,
                    steps = new List<BossAttackStep> { LeapingSlam(55f) }
                },
                new BossMove
                {
                    name = "Turning Sweep", weight = 4f, maxRange = 3.6f, condition = BossMoveCondition.PlayerBehind,
                    cooldown = 2f, extraRecovery = 0.2f,
                    steps = new List<BossAttackStep>
                    {
                        new BossAttackStep
                        {
                            trigger = "Slash_L", clipLength = SlashL, animSpeed = 1.1f,
                            trackUntil = 0.3f, hitStart = 0.33f, hitEnd = 0.55f, chainAt = 0.6f,
                            trackingTurnMultiplier = 3f,
                            damage = 30f, hitRange = 3.6f, hitAngle = 220f, lungeDistance = 0.3f
                        }
                    }
                },

                // ---- phase 2 ----
                new BossMove
                {
                    name = "Frenzied Onslaught", weight = 3f, maxRange = 3.6f, phase = BossPhaseUse.Phase2Only,
                    continueChance = 0.85f, extraRecovery = 0.35f,
                    steps = new List<BossAttackStep>
                    {
                        RightSlash(26f, 1.15f), LeftSlash(26f, 1.15f), RightSlash(26f, 1.15f), LeftSlash(26f, 1.15f), OverheadSlam(50f, 1.1f)
                    }
                },
                new BossMove
                {
                    name = "Twin Leap", weight = 2f, minRange = 5f, maxRange = 14f, gapCloser = true,
                    phase = BossPhaseUse.Phase2Only, cooldown = 9f, continueChance = 0.75f, extraRecovery = 0.5f,
                    steps = new List<BossAttackStep> { LeapingSlam(50f), LeapingSlam(55f) }
                },
                new BossMove
                {
                    name = "Feinting Overheads", weight = 1.5f, maxRange = 4f, phase = BossPhaseUse.Phase2Only,
                    cooldown = 4f, extraRecovery = 0.4f,
                    steps = new List<BossAttackStep> { OverheadSlam(50f), OverheadSlam(55f, 1.1f) }
                },
            };
        }
    }
}
