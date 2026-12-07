using UnityEngine;
using UnityEngine.Events;

namespace PurgeFPS
{
    /// <summary>
    /// Put this on any NPC. Walk up, look at them and press the interact key (E) to talk.
    /// Needs a DialogueGraph asset (Create > Dialogue > Dialogue Graph). No collider or trigger is required.
    ///
    /// Use "On Dialogue Event" to react to events the conversation sends (the Trigger Event text on a node or
    /// choice). For example: event "give_reward" -> call your inventory script, or "open_gate" -> play an animation.
    /// </summary>
    [AddComponentMenu("Dialogue/NPC Dialogue")]
    public class NpcDialogue : MonoBehaviour
    {
        [Header("DIALOGUE")]
        public string npcName = "NPC";
        public DialogueGraph dialogue;

        [Header("INTERACTION")]
        public KeyCode interactKey = KeyCode.E;

        [Tooltip("How close the player has to be, in metres.")]
        [Min(0.5f)] public float interactRange = 2.5f;

        [Tooltip("How far off-centre the player may be looking and still be able to talk. 180 = any direction.")]
        [Range(10f, 180f)] public float lookAngle = 60f;

        [Tooltip("The point the player aims at and measures distance to. Empty = this object, raised by Point Height.")]
        public Transform interactPoint;
        public float pointHeight = 1.4f;

        [Tooltip("{name} is replaced by the NPC's name, {key} by the interact key.")]
        public string promptText = "[{key}] Talk to {name}";

        [Header("WHILE TALKING")]
        [Tooltip("The player's view turns toward this NPC (toward the Interact Point). The NPC itself never turns.")]
        public bool turnCameraToMe = true;

        [Tooltip("Optional. A Bool parameter set to true while the conversation is open (for a talking pose).")]
        public Animator animator;
        public string talkingBool = "";

        [Header("LOOK")]
        [Tooltip("Give this NPC its own colors in the dialogue box. Off = the Dialogue Manager's colors.")]
        public bool overrideColors;
        public Color nameColor = new Color(1f, 0.75f, 0.2f, 1f);
        public Color textColor = new Color(0.95f, 0.95f, 0.9f, 1f);

        [Header("EVENTS")]
        public UnityEvent onDialogueStart;
        public UnityEvent onDialogueEnd;

        [Tooltip("Receives the Trigger Event text of the nodes and choices as they happen.")]
        public UnityEvent<string> onDialogueEvent;

        public bool IsTalking { get; private set; }

        public bool CanTalk => dialogue != null && enabled && !IsTalking;

        public string PromptText => promptText
            .Replace("{name}", npcName)
            .Replace("{key}", interactKey.ToString());

        Transform playerRoot;
        Transform playerCamera;
        BodycamPlayerHealth playerHealth;

        /// <summary>Where the player's camera aims during the conversation.</summary>
        public Vector3 LookPoint => PointPosition;

        Vector3 PointPosition => interactPoint != null ? interactPoint.position : transform.position + Vector3.up * pointHeight;

        void Awake()
        {
            if (DialogueManager.Find() == null)
            {
                Debug.LogWarning("[NpcDialogue] There is no Dialogue Manager in the scene. Create the dialogue box with " +
                                 "GameObject > UI > Dialogue UI.", this);
            }

            if (animator == null)
                animator = GetComponentInChildren<Animator>();
        }

        void Update()
        {
            if (IsTalking)
                return;

            if (dialogue == null || DialogueManager.IsOpen)
                return;

            if (!FindPlayer())
                return;

            if (playerHealth != null && playerHealth.IsDead)
                return;

            Vector3 point = PointPosition;
            float distance = Vector3.Distance(playerRoot.position, transform.position);

            if (distance > interactRange)
                return;

            if (lookAngle < 179f && playerCamera != null)
            {
                Vector3 toPoint = point - playerCamera.position;

                if (Vector3.Angle(playerCamera.forward, toPoint) > lookAngle)
                    return;
            }

            DialogueManager.Offer(this, distance);
        }

        bool FindPlayer()
        {
            if (playerRoot != null)
                return true;

            playerHealth = FindFirstObjectByType<BodycamPlayerHealth>();

            if (playerHealth == null)
                return false;

            playerRoot = playerHealth.transform;

            playerCamera = playerHealth.cameraTransform != null
                ? playerHealth.cameraTransform
                : (Camera.main != null ? Camera.main.transform : null);

            return true;
        }

        /// <summary>Starts the conversation from code (a cutscene, a trigger volume, a button...).</summary>
        public bool StartDialogue()
        {
            DialogueManager manager = DialogueManager.Find();
            return CanTalk && manager != null && manager.Begin(this, dialogue);
        }

        /// <summary>Swap the conversation, for example after a quest step.</summary>
        public void SetDialogue(DialogueGraph newDialogue)
        {
            dialogue = newDialogue;
        }

        // Called by DialogueManager.

        public void OnDialogueStarted()
        {
            IsTalking = true;
            FindPlayer();

            if (animator != null && !string.IsNullOrEmpty(talkingBool))
                animator.SetBool(talkingBool, true);

            onDialogueStart?.Invoke();
        }

        public void OnDialogueEnded()
        {
            IsTalking = false;

            if (animator != null && !string.IsNullOrEmpty(talkingBool))
                animator.SetBool(talkingBool, false);

            onDialogueEnd?.Invoke();
        }

        public void RaiseEvent(string eventName)
        {
            onDialogueEvent?.Invoke(eventName);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 1f, 0.35f, 0.6f);
            Gizmos.DrawWireSphere(transform.position, interactRange);
            Gizmos.DrawSphere(PointPosition, 0.06f);
        }
    }
}