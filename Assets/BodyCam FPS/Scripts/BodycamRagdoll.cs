using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace PurgeFPS
{
    /// <summary>
    /// Switches a character between animation and physics.
    /// Put this on the model (the object with the Animator), on the player body or on an enemy.
    ///
    /// SETUP
    ///  1. Build the ragdoll bones with Unity's wizard: GameObject > 3D Object > Ragdoll...
    ///     (it adds a Rigidbody, a Collider and a CharacterJoint to each bone).
    ///  2. Add this component to the model. Everything else is found automatically.
    ///
    /// While animated, the ragdoll bones are kinematic and (by default) their colliders are off,
    /// so they never block your own bullets, melee casts or the enemy hitboxes.
    /// Call Activate(...) to go limp, Deactivate() to return to animation (e.g. on respawn).
    /// </summary>
    [AddComponentMenu("Realistic Bodycam/Ragdoll")]
    public class BodycamRagdoll : MonoBehaviour
    {
        [Header("REFERENCES (auto-found if empty)")]
        public Animator animator;

        [Tooltip("Scripts that pose the bones and must stop while ragdolled, e.g. SteppedAnimator (found automatically on the Animator).")]
        public Behaviour[] behavioursToDisable;

        [Tooltip("Colliders that must never touch the ragdoll, e.g. the player's CharacterController or the enemy's capsule. Colliders on parent objects are added automatically.")]
        public Collider[] ignoreCollisionsWith;

        [Header("WHILE ANIMATED")]
        [Tooltip("Keeps the ragdoll colliders off until the ragdoll activates. Leave on unless you want bone-accurate hit detection on a living character.")]
        public bool disableCollidersWhileAnimated = true;

        [Header("FORCES")]
        [Tooltip("Impulse given to the bone closest to the hit point.")]
        [Min(0f)] public float hitImpulse = 35f;

        [Tooltip("Velocity added to every bone in the hit direction, so the whole body reacts and not only one limb.")]
        [Min(0f)] public float wholeBodyPush = 1.6f;

        [Tooltip("Extra lift added to the push direction. Small values make the body fold instead of sliding.")]
        [Range(0f, 1f)] public float upwardBias = 0.15f;

        [Tooltip("How much of the character's movement speed the ragdoll keeps when it activates.")]
        [Range(0f, 1.5f)] public float inheritVelocity = 1f;

        [Header("PHYSICS")]
        public bool interpolate = true;

        [Tooltip("Higher = fewer limbs passing through floors at speed. 'ContinuousSpeculative' is a good default.")]
        public CollisionDetectionMode collisionMode = CollisionDetectionMode.ContinuousSpeculative;

        [Header("IMPACT DETECTION")]
        [Tooltip("A bone hitting something faster than this counts as an impact (used for the ground-hit sound and blackout).")]
        [Min(0f)] public float impactVelocity = 2f;

        [Tooltip("Shortest time between two impact events.")]
        [Min(0f)] public float impactCooldown = 0.15f;

        [Header("EVENTS")]
        public UnityEvent onActivated;
        public UnityEvent onFirstImpact;

        /// <summary>Raised right before physics takes over. Restore anything that would break the colliders here (e.g. bones scaled to zero).</summary>
        public event Action Activating;

        /// <summary>Raised for every bone impact above <see cref="impactVelocity"/> while ragdolled.</summary>
        public event Action<Collision> Impacted;

        public bool IsRagdolled { get; private set; }
        public bool HasImpacted { get; private set; }
        public IReadOnlyList<Rigidbody> Bodies => bodies;

        /// <summary>The top of the joint chain (normally the hips): the one ragdoll bone without a joint.</summary>
        public Rigidbody RootBody { get; private set; }

        /// <summary>How fast the ragdoll's root bone is moving (0 while animated).</summary>
        public float Speed => IsRagdolled && RootBody != null ? RootBody.linearVelocity.magnitude : 0f;

        readonly List<Rigidbody> bodies = new List<Rigidbody>();
        readonly List<Collider> colliders = new List<Collider>();
        readonly HashSet<Collider> ownColliders = new HashSet<Collider>();

        Vector3[] savedLocalPositions;
        Quaternion[] savedLocalRotations;
        bool[] savedBehaviourStates;
        bool savedAnimatorEnabled;
        float lastImpactTime = -999f;
        bool initialized;

        void Awake()
        {
            Initialize();
        }

        void Initialize()
        {
            if (initialized)
                return;

            initialized = true;

            if (animator == null)
                animator = GetComponent<Animator>();

            if (animator == null)
                animator = GetComponentInChildren<Animator>();

            CollectBodies();

            if ((behavioursToDisable == null || behavioursToDisable.Length == 0) && animator != null)
            {
                SteppedAnimator stepper = animator.GetComponent<SteppedAnimator>();

                if (stepper != null)
                    behavioursToDisable = new Behaviour[] { stepper };
            }

            IgnoreExternalCollisions();
            SetPhysicsActive(false);

            if (bodies.Count == 0)
            {
                Debug.LogWarning($"[BodycamRagdoll] '{name}' has no ragdoll bones. " +
                                 "Use GameObject > 3D Object > Ragdoll... on the model first.", this);
            }
        }

        /// <summary>
        /// Ragdoll bones are the bodies that take part in a joint: any Rigidbody with a Joint,
        /// plus the bodies those joints connect to (the hips). Other rigidbodies in the
        /// hierarchy (weapon hitboxes, props) are left alone.
        /// </summary>
        void CollectBodies()
        {
            var set = new HashSet<Rigidbody>();

            foreach (Joint joint in GetComponentsInChildren<Joint>(true))
            {
                Rigidbody own = joint.GetComponent<Rigidbody>();

                if (own != null)
                    set.Add(own);

                if (joint.connectedBody != null && joint.connectedBody.transform.IsChildOf(transform))
                    set.Add(joint.connectedBody);
            }

            foreach (Rigidbody rb in GetComponentsInChildren<Rigidbody>(true))
            {
                if (!set.Contains(rb))
                    continue;

                bodies.Add(rb);

                if (RootBody == null && rb.GetComponent<Joint>() == null)
                    RootBody = rb;

                foreach (Collider c in rb.GetComponents<Collider>())
                {
                    if (c.isTrigger)
                        continue;

                    colliders.Add(c);
                    ownColliders.Add(c);
                }

                RagdollImpactRelay relay = rb.GetComponent<RagdollImpactRelay>();

                if (relay == null)
                    relay = rb.gameObject.AddComponent<RagdollImpactRelay>();

                relay.owner = this;
            }

            if (RootBody == null && bodies.Count > 0)
                RootBody = bodies[0];

            savedLocalPositions = new Vector3[bodies.Count];
            savedLocalRotations = new Quaternion[bodies.Count];
        }

        void IgnoreExternalCollisions()
        {
            var external = new List<Collider>();

            if (ignoreCollisionsWith != null)
                external.AddRange(ignoreCollisionsWith);

            // The player's CharacterController / the enemy's capsule usually sit on a parent.
            if (transform.parent != null)
            {
                foreach (Collider c in transform.parent.GetComponentsInParent<Collider>(true))
                    external.Add(c);
            }

            foreach (Collider c in GetComponents<Collider>())
                external.Add(c);

            foreach (Collider other in external)
            {
                if (other == null || ownColliders.Contains(other))
                    continue;

                foreach (Collider mine in colliders)
                    Physics.IgnoreCollision(mine, other, true);
            }
        }

        // ---------------- public API ----------------

        /// <summary>Goes limp with no extra force.</summary>
        public void Activate()
        {
            Activate(Vector3.zero, transform.position, Vector3.zero, 0f);
        }

        /// <summary>Goes limp and gets pushed along <paramref name="direction"/>.</summary>
        public void Activate(Vector3 direction, float strength = 1f)
        {
            Activate(direction, CenterOfMass(), Vector3.zero, strength);
        }

        /// <summary>
        /// Goes limp. <paramref name="direction"/> is the push direction (normalized inside),
        /// <paramref name="hitPoint"/> picks the bone that takes the main impulse,
        /// <paramref name="characterVelocity"/> is how fast the character was moving,
        /// <paramref name="strength"/> scales both pushes (0 = just collapse).
        /// </summary>
        public void Activate(Vector3 direction, Vector3 hitPoint, Vector3 characterVelocity, float strength = 1f)
        {
            Initialize();

            if (IsRagdolled || bodies.Count == 0)
                return;

            Activating?.Invoke();

            for (int i = 0; i < bodies.Count; i++)
            {
                savedLocalPositions[i] = bodies[i].transform.localPosition;
                savedLocalRotations[i] = bodies[i].transform.localRotation;
            }

            if (animator != null)
            {
                savedAnimatorEnabled = animator.enabled;
                animator.enabled = false;
            }

            if (behavioursToDisable != null)
            {
                savedBehaviourStates = new bool[behavioursToDisable.Length];

                for (int i = 0; i < behavioursToDisable.Length; i++)
                {
                    if (behavioursToDisable[i] == null)
                        continue;

                    savedBehaviourStates[i] = behavioursToDisable[i].enabled;
                    behavioursToDisable[i].enabled = false;
                }
            }

            IsRagdolled = true;
            HasImpacted = false;
            lastImpactTime = Time.time;   // ignore contacts in the very first moment
            SetPhysicsActive(true);

            Vector3 inherited = characterVelocity * inheritVelocity;

            foreach (Rigidbody rb in bodies)
            {
                rb.linearVelocity = inherited;
                rb.angularVelocity = Vector3.zero;
            }

            Push(direction, hitPoint, strength);
            onActivated?.Invoke();
        }

        /// <summary>
        /// Throws the character: goes limp (if not already) and every bone gets <paramref name="launchVelocity"/>.
        /// <paramref name="hitStrength"/> adds the normal hit push on top, so the struck limb leads.
        /// While already ragdolled the launch is added to the current motion (juggles).
        /// </summary>
        public void Launch(Vector3 launchVelocity, Vector3 hitPoint, Vector3 characterVelocity, float hitStrength = 0.5f)
        {
            Vector3 flat = new Vector3(launchVelocity.x, 0f, launchVelocity.z);

            if (IsRagdolled)
                Push(flat, hitPoint, hitStrength);
            else
                Activate(flat, hitPoint, characterVelocity, hitStrength);

            AddVelocity(launchVelocity);
        }

        /// <summary>Pushes an active ragdoll: an impulse on the bone nearest <paramref name="hitPoint"/> plus a push on the whole body.</summary>
        public void Push(Vector3 direction, Vector3 hitPoint, float strength = 1f)
        {
            if (!IsRagdolled || direction.sqrMagnitude < 0.0001f || strength <= 0f)
                return;

            Vector3 push = (direction.normalized + Vector3.up * upwardBias).normalized;

            foreach (Rigidbody rb in bodies)
                rb.linearVelocity += push * (wholeBodyPush * strength);

            Rigidbody hitBody = NearestBody(hitPoint);

            if (hitBody != null)
                hitBody.AddForceAtPosition(push * (hitImpulse * strength), hitPoint, ForceMode.Impulse);
        }

        /// <summary>Adds the same velocity to every bone of an active ragdoll.</summary>
        public void AddVelocity(Vector3 velocity)
        {
            if (!IsRagdolled)
                return;

            foreach (Rigidbody rb in bodies)
                rb.linearVelocity += velocity;
        }

        /// <summary>Lets the next hard contact count as the first impact again (e.g. a second fall).</summary>
        public void ResetImpact()
        {
            HasImpacted = false;
            lastImpactTime = Time.time;
        }

        /// <summary>Returns to animation and puts the bones back where they were when the ragdoll started.</summary>
        public void Deactivate()
        {
            if (!IsRagdolled)
                return;

            IsRagdolled = false;
            SetPhysicsActive(false);

            for (int i = 0; i < bodies.Count; i++)
            {
                bodies[i].transform.localPosition = savedLocalPositions[i];
                bodies[i].transform.localRotation = savedLocalRotations[i];
            }

            if (animator != null)
                animator.enabled = savedAnimatorEnabled;

            if (behavioursToDisable != null && savedBehaviourStates != null)
            {
                for (int i = 0; i < behavioursToDisable.Length && i < savedBehaviourStates.Length; i++)
                {
                    if (behavioursToDisable[i] != null)
                        behavioursToDisable[i].enabled = savedBehaviourStates[i];
                }
            }
        }

        /// <summary>The ragdoll bone closest to a world position (null if there are no bones).</summary>
        public Rigidbody NearestBody(Vector3 worldPosition)
        {
            Rigidbody best = null;
            float bestDistance = float.MaxValue;

            foreach (Rigidbody rb in bodies)
            {
                float d = (rb.worldCenterOfMass - worldPosition).sqrMagnitude;

                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = rb;
                }
            }

            return best;
        }

        /// <summary>Mass-weighted center of all ragdoll bones.</summary>
        public Vector3 CenterOfMass()
        {
            Vector3 sum = Vector3.zero;
            float mass = 0f;

            foreach (Rigidbody rb in bodies)
            {
                sum += rb.worldCenterOfMass * rb.mass;
                mass += rb.mass;
            }

            return mass > 0f ? sum / mass : transform.position;
        }

        // ---------------- internals ----------------

        void SetPhysicsActive(bool active)
        {
            foreach (Rigidbody rb in bodies)
            {
                if (!active)
                {
                    // Velocities can only be cleared while the body is still dynamic.
                    if (!rb.isKinematic)
                    {
                        rb.linearVelocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }

                    rb.interpolation = RigidbodyInterpolation.None;
                    rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
                    rb.isKinematic = true;
                }
                else
                {
                    rb.isKinematic = false;
                    rb.collisionDetectionMode = collisionMode;
                    rb.interpolation = interpolate ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
                    rb.WakeUp();
                }
            }

            bool collidersOn = active || !disableCollidersWhileAnimated;

            foreach (Collider c in colliders)
                c.enabled = collidersOn;
        }

        internal void ReportCollision(Collision collision)
        {
            if (!IsRagdolled || ownColliders.Contains(collision.collider))
                return;

            if (collision.relativeVelocity.magnitude < impactVelocity)
                return;

            if (Time.time - lastImpactTime < impactCooldown)
                return;

            lastImpactTime = Time.time;

            if (!HasImpacted)
            {
                HasImpacted = true;
                onFirstImpact?.Invoke();
            }

            Impacted?.Invoke(collision);
        }
    }

    /// <summary>Added at runtime to every ragdoll bone; forwards its collisions to the BodycamRagdoll.</summary>
    [AddComponentMenu("")]
    public class RagdollImpactRelay : MonoBehaviour
    {
        [HideInInspector] public BodycamRagdoll owner;

        void OnCollisionEnter(Collision collision)
        {
            if (owner != null)
                owner.ReportCollision(collision);
        }
    }
}
