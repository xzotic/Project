using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PurgeFPS
{
    /// <summary>
    /// Runs conversations and shows them in a dialogue box that you build and style yourself in the scene.
    ///
    /// SETUP: choose GameObject > UI > Dialogue UI (or Tools > Dialogue > Create Dialogue UI). That creates a
    /// ready-made box as normal scene objects with this component already wired up. After that, restyle anything:
    /// sprites, fonts, colors, sizes, position, extra decoration. Only keep the references below assigned.
    ///
    /// While a conversation is open the player cannot move, look around or use weapons, and the mouse cursor is
    /// shown. The camera turns to face the NPC. Everything is restored when the conversation ends. The game keeps
    /// running, so enemies can still act. By default the conversation closes if the player takes damage.
    ///
    /// Controls: click an answer, or W / S (or arrows) and E / Space / Enter, or the number keys 1-9.
    /// Dialogue text can use TextMeshPro rich text: &lt;b&gt;, &lt;i&gt;, &lt;color=#ff4040&gt;, &lt;size=40&gt;...
    /// </summary>
    [AddComponentMenu("Dialogue/Dialogue Manager")]
    public class DialogueManager : MonoBehaviour
    {
        [Header("DIALOGUE BOX (created by GameObject > UI > Dialogue UI)")]
        [Tooltip("The whole box. It is shown while a conversation is open and hidden otherwise.")]
        public GameObject panelRoot;

        [Tooltip("Speaker name. Hidden automatically when a line has no speaker.")]
        public TMP_Text speakerText;

        [Tooltip("The line being spoken.")]
        public TMP_Text bodyText;

        [Tooltip("Parent that the answer buttons are created in (give it a Vertical Layout Group).")]
        public RectTransform choiceContainer;

        [Tooltip("An object with a Dialogue Choice View that is cloned for every answer. Keep it inactive.")]
        public DialogueChoiceView choiceTemplate;

        [Tooltip("Small hint text such as 'E continue'. Optional.")]
        public TMP_Text hintText;

        [Tooltip("Images that take the NPC's accent color when an NPC has Override Colors on. Optional.")]
        public Graphic[] accentGraphics;

        [Header("TALK PROMPT")]
        [Tooltip("Object shown when you can talk to an NPC. Optional.")]
        public GameObject promptRoot;
        public TMP_Text promptText;

        [Header("INPUT")]
        public KeyCode[] advanceKeys = { KeyCode.E, KeyCode.Space, KeyCode.Return, KeyCode.KeypadEnter };
        public KeyCode[] upKeys = { KeyCode.UpArrow, KeyCode.W };
        public KeyCode[] downKeys = { KeyCode.DownArrow, KeyCode.S };
        public KeyCode cancelKey = KeyCode.Escape;
        public bool allowCancel = true;

        [Tooltip("Left click also continues a line that has no choices.")]
        public bool clickToContinue = true;

        [Header("TEXT")]
        [Min(1f)] public float charactersPerSecond = 45f;
        public AudioClip typeBlip;
        [Range(0f, 1f)] public float blipVolume = 0.3f;
        public bool uppercaseSpeaker = true;
        public bool showHint = true;
        public string continueHint = "E  continue";
        public string choiceHint = "W / S  select      E  confirm";

        [Header("PLAYER")]
        public bool freezePlayer = true;

        [Tooltip("Closes the conversation when the player takes damage.")]
        public bool endWhenPlayerHurt = true;

        [Tooltip("Anything else that must stop while talking.")]
        public Behaviour[] extraSystemsToFreeze;

        [Header("CAMERA")]
        [Tooltip("Turns the player's view toward the NPC when the conversation starts. The NPC itself does not move.")]
        public bool turnCameraToNpc = true;
        [Min(0.1f)] public float cameraTurnSpeed = 5f;
        [Min(0.1f)] public float cameraPitchSpeed = 5f;

        [Header("SAVING")]
        [Tooltip("Remember dialogue flags between play sessions. Clear them with Tools > Dialogue > Clear Saved Flags.")]
        public bool saveFlags = true;

        public static DialogueManager Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.active;

        // ---- state ----
        bool active;
        bool uiReady;
        NpcDialogue npc;
        DialogueGraph graph;
        DialogueNode node;
        int lineIndex;
        string speakerName;
        string fullText = "";
        int visibleTotal;
        float visibleChars;
        readonly List<DialogueChoice> choices = new List<DialogueChoice>();
        readonly List<DialogueChoiceView> choiceViews = new List<DialogueChoiceView>();
        CanvasGroup choiceGroup;
        bool choicesVisible;
        int selected;
        int queuedChoice = -1;
        float inputBlockedUntil;
        int lastBlipChar;
        string lastHint;
        string lastPrompt;

        BodycamPlayerHealth health;
        BodycamFPSController playerController;
        bool previousEnableMovement;
        float lastHealth;
        readonly List<Behaviour> frozen = new List<Behaviour>();
        CursorLockMode previousLock;
        bool previousCursorVisible;
        AudioSource blipSource;

        Color defaultSpeakerColor = Color.white;
        Color defaultBodyColor = Color.white;
        Color[] defaultAccentColors;

        // ---- interaction prompt ----
        NpcDialogue candidate;
        float candidateDistance;
        int candidateFrame = -10;

        // ------------------------------------------------------------------ setup

        /// <summary>The Dialogue Manager in the scene, or null if there is none.</summary>
        public static DialogueManager Find()
        {
            if (Instance != null)
                return Instance;

            return FindFirstObjectByType<DialogueManager>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (!saveFlags)
            {
                DialogueFlags.Persist = false;
                DialogueFlags.ClearAll();
            }

            blipSource = gameObject.AddComponent<AudioSource>();
            blipSource.playOnAwake = false;
            blipSource.spatialBlend = 0f;

            uiReady = panelRoot != null && bodyText != null;

            if (!uiReady)
            {
                Debug.LogError("[Dialogue] The Dialogue Manager has no dialogue box assigned. Use GameObject > UI > Dialogue UI " +
                               "to create one, or assign Panel Root and Body Text.", this);
            }
            else
            {
                CacheDefaultColors();

                panelRoot.SetActive(false);

                if (choiceTemplate != null)
                    choiceTemplate.gameObject.SetActive(false);

                if (choiceContainer != null)
                {
                    choiceGroup = choiceContainer.GetComponent<CanvasGroup>();

                    if (choiceGroup == null)
                        choiceGroup = choiceContainer.gameObject.AddComponent<CanvasGroup>();
                }

                if (FindFirstObjectByType<EventSystem>() == null)
                {
                    Debug.LogWarning("[Dialogue] There is no EventSystem in the scene, so answers cannot be clicked with the mouse " +
                                     "(the keyboard still works). Add one with GameObject > UI > Event System.", this);
                }
            }

            if (promptRoot != null)
                promptRoot.SetActive(false);
        }

        void OnDestroy()
        {
            if (Instance == this)
            {
                if (active)
                    End();

                Instance = null;
            }
        }

        void CacheDefaultColors()
        {
            if (speakerText != null)
                defaultSpeakerColor = speakerText.color;

            if (bodyText != null)
                defaultBodyColor = bodyText.color;

            if (accentGraphics != null)
            {
                defaultAccentColors = new Color[accentGraphics.Length];

                for (int i = 0; i < accentGraphics.Length; i++)
                    defaultAccentColors[i] = accentGraphics[i] != null ? accentGraphics[i].color : Color.white;
            }
        }

        /// <summary>Applies an NPC's own colors, or the box's original colors when the NPC has none.</summary>
        void ApplyColors(NpcDialogue forNpc)
        {
            bool custom = forNpc != null && forNpc.overrideColors;

            if (speakerText != null)
                speakerText.color = custom ? forNpc.nameColor : defaultSpeakerColor;

            if (bodyText != null)
                bodyText.color = custom ? forNpc.textColor : defaultBodyColor;

            if (accentGraphics != null && defaultAccentColors != null)
            {
                for (int i = 0; i < accentGraphics.Length && i < defaultAccentColors.Length; i++)
                {
                    if (accentGraphics[i] != null)
                        accentGraphics[i].color = custom ? forNpc.nameColor : defaultAccentColors[i];
                }
            }
        }

        // ------------------------------------------------------------------ talk prompt

        /// <summary>NPCs in reach call this every frame. The nearest one gets the "Press E" prompt.</summary>
        public static void Offer(NpcDialogue offeredNpc, float distance)
        {
            DialogueManager m = Find();

            if (m == null)
                return;

            if (m.candidateFrame != Time.frameCount || distance < m.candidateDistance)
            {
                m.candidate = offeredNpc;
                m.candidateDistance = distance;
                m.candidateFrame = Time.frameCount;
            }
        }

        bool HasCandidate => !active && candidate != null && candidateFrame >= Time.frameCount - 1;

        void UpdatePrompt()
        {
            if (promptRoot == null)
                return;

            bool show = uiReady && HasCandidate && candidate.CanTalk;

            if (promptRoot.activeSelf != show)
                promptRoot.SetActive(show);

            if (show && promptText != null)
            {
                string t = candidate.PromptText;

                if (t != lastPrompt)
                {
                    promptText.text = t;
                    lastPrompt = t;
                }
            }
        }

        // ------------------------------------------------------------------ begin / end

        public bool Begin(NpcDialogue speakerNpc, DialogueGraph dialogue)
        {
            if (active || dialogue == null || !uiReady)
                return false;

            string startId = dialogue.ResolveStartId();

            if (dialogue.Get(startId) == null)
            {
                Debug.LogWarning($"[Dialogue] \"{dialogue.name}\" has no node called \"{startId}\".", dialogue);
                return false;
            }

            npc = speakerNpc;
            graph = dialogue;
            active = true;
            candidate = null;

            health = FindFirstObjectByType<BodycamPlayerHealth>();
            lastHealth = health != null ? health.CurrentHealth : 0f;

            if (freezePlayer)
                FreezePlayer();

            previousLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            inputBlockedUntil = Time.unscaledTime + 0.2f;   // the key that opened the dialogue must not also advance it

            panelRoot.SetActive(true);
            ApplyColors(npc);

            if (npc != null)
                npc.OnDialogueStarted();

            ShowNode(startId);
            return true;
        }

        public void End()
        {
            if (!active)
                return;

            active = false;

            UnfreezePlayer();

            Cursor.lockState = previousLock;
            Cursor.visible = previousCursorVisible;

            ClearChoiceViews();

            if (panelRoot != null)
                panelRoot.SetActive(false);

            ApplyColors(null);

            NpcDialogue finished = npc;
            npc = null;
            graph = null;
            node = null;
            choices.Clear();

            if (finished != null)
                finished.OnDialogueEnded();
        }

        // ------------------------------------------------------------------ player freeze

        void FreezePlayer()
        {
            HashSet<Behaviour> set = new HashSet<Behaviour>();

            if (health != null)
            {
                if (health.systemsToDisable != null)
                    foreach (Behaviour b in health.systemsToDisable)
                        set.Add(b);

                Transform root = health.transform;

                AddAll(set, root.GetComponentsInChildren<BodycamDodge>(true));
                AddAll(set, root.GetComponentsInChildren<PlayerLockOn>(true));
                AddAll(set, root.GetComponentsInChildren<BodycamWeaponSwitcher>(true));
                AddAll(set, root.GetComponentsInChildren<BodycamBodyMelee>(true));
                AddAll(set, root.GetComponentsInChildren<BodycamViewmodelMelee>(true));
                AddAll(set, root.GetComponentsInChildren<BodycamAdvancedShootingSystem>(true));
                AddAll(set, root.GetComponentsInChildren<BodycamWeaponShootingSystem>(true));
            }

            if (extraSystemsToFreeze != null)
                foreach (Behaviour b in extraSystemsToFreeze)
                    set.Add(b);

            foreach (Behaviour b in set)
            {
                // The controller keeps running so the camera can turn. Movement and mouse look are blocked instead.
                if (b == null || b == health || b == this || b is BodycamFPSController || !b.enabled)
                    continue;

                b.enabled = false;
                frozen.Add(b);
            }

            // After the loop: disabling lock-on releases BlockMouseLook, so this has to come last.
            playerController = FindFirstObjectByType<BodycamFPSController>();

            if (playerController != null)
            {
                previousEnableMovement = playerController.enableMovement;
                playerController.enableMovement = false;
                playerController.BlockMouseLook = true;
            }
        }

        static void AddAll<T>(HashSet<Behaviour> set, T[] items) where T : Behaviour
        {
            foreach (T item in items)
                set.Add(item);
        }

        void UnfreezePlayer()
        {
            foreach (Behaviour b in frozen)
            {
                if (b != null)
                    b.enabled = true;
            }

            frozen.Clear();

            if (playerController != null)
            {
                playerController.enableMovement = previousEnableMovement;
                playerController.BlockMouseLook = false;
                playerController = null;
            }
        }

        // ------------------------------------------------------------------ camera

        void LateUpdate()
        {
            if (!active || !turnCameraToNpc || npc == null || !npc.turnCameraToMe || playerController == null)
                return;

            Transform cam = playerController.cameraTransform;

            if (cam == null)
                return;

            float dt = Time.unscaledDeltaTime;
            Vector3 to = npc.LookPoint - cam.position;
            Vector3 flat = to;
            flat.y = 0f;

            // Sideways: turn the player body, the same thing mouse look does.
            if (flat.sqrMagnitude > 0.01f)
            {
                Transform body = playerController.transform;
                float targetYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
                float yaw = Mathf.LerpAngle(body.eulerAngles.y, targetYaw, 1f - Mathf.Exp(-cameraTurnSpeed * dt));
                body.rotation = Quaternion.Euler(0f, yaw, 0f);
            }

            // Up and down: positive pitch looks down, so a target above gives a negative angle.
            float targetPitch = -Mathf.Atan2(to.y, Mathf.Max(flat.magnitude, 0.01f)) * Mathf.Rad2Deg;
            playerController.LookPitch = Mathf.Lerp(playerController.LookPitch, targetPitch, 1f - Mathf.Exp(-cameraPitchSpeed * dt));
        }

        // ------------------------------------------------------------------ flow

        void ShowNode(string id)
        {
            DialogueNode next = graph != null ? graph.Get(id) : null;

            if (next == null)
            {
                Debug.LogWarning($"[Dialogue] \"{(graph != null ? graph.name : "?")}\" has no node called \"{id}\". Ending the conversation.", graph);
                End();
                return;
            }

            node = next;

            DialogueFlags.Apply(node.setFlags, node.clearFlags);

            if (!string.IsNullOrWhiteSpace(node.triggerEvent) && npc != null)
                npc.RaiseEvent(node.triggerEvent);

            LoadLine(0);
        }

        int LineCount => 1 + (node.extraLines != null ? node.extraLines.Count : 0);

        bool IsLastLine => lineIndex >= LineCount - 1;

        /// <summary>Shows line 0 (the node's own text) or one of its extra lines. Choices only appear on the last line.</summary>
        void LoadLine(int index)
        {
            lineIndex = index;

            string lineSpeaker = node.speaker;
            string lineText = node.text;

            if (index > 0)
            {
                DialogueLine line = node.extraLines[index - 1];

                if (line != null)
                {
                    if (!string.IsNullOrWhiteSpace(line.speaker))
                        lineSpeaker = line.speaker;

                    lineText = line.text;

                    if (!string.IsNullOrWhiteSpace(line.triggerEvent) && npc != null)
                        npc.RaiseEvent(line.triggerEvent);
                }
            }

            speakerName = !string.IsNullOrWhiteSpace(lineSpeaker) ? lineSpeaker : (npc != null ? npc.npcName : "");
            fullText = lineText ?? "";
            visibleChars = 0f;
            lastBlipChar = 0;
            selected = 0;
            queuedChoice = -1;

            choices.Clear();

            if (IsLastLine && node.choices != null)
            {
                foreach (DialogueChoice c in node.choices)
                {
                    if (c != null && DialogueFlags.Check(c.requireFlag, c.forbidFlag))
                        choices.Add(c);
                }
            }

            // Speaker name
            if (speakerText != null)
            {
                bool hasSpeaker = !string.IsNullOrWhiteSpace(speakerName);
                speakerText.gameObject.SetActive(hasSpeaker);

                if (hasSpeaker)
                    speakerText.text = uppercaseSpeaker ? speakerName.ToUpperInvariant() : speakerName;
            }

            // Body text. TextMeshPro counts the visible characters for us (tags are not counted).
            bodyText.text = fullText;
            bodyText.maxVisibleCharacters = 0;
            bodyText.ForceMeshUpdate();
            visibleTotal = bodyText.textInfo.characterCount;

            BuildChoiceViews();
            SetChoicesVisible(false);
            lastHint = null;

            if (panelRoot.transform is RectTransform panelRect)
                LayoutRebuilder.ForceRebuildLayoutImmediate(panelRect);

            RefreshView();
        }

        void Advance()
        {
            if (!IsLastLine)
            {
                LoadLine(lineIndex + 1);
                return;
            }

            string next = node.ResolveNext();

            if (string.IsNullOrWhiteSpace(next))
                End();
            else
                ShowNode(next);
        }

        void Choose(int index)
        {
            if (index < 0 || index >= choices.Count)
                return;

            DialogueChoice c = choices[index];

            DialogueFlags.Apply(c.setFlags, c.clearFlags);

            if (!string.IsNullOrWhiteSpace(c.triggerEvent) && npc != null)
                npc.RaiseEvent(c.triggerEvent);

            if (!active)
                return;   // an event may have ended the conversation

            if (string.IsNullOrWhiteSpace(c.nextId))
                End();
            else
                ShowNode(c.nextId);
        }

        // ------------------------------------------------------------------ answer buttons

        void BuildChoiceViews()
        {
            ClearChoiceViews();

            if (choices.Count == 0)
                return;

            if (choiceTemplate == null || choiceContainer == null)
            {
                Debug.LogWarning("[Dialogue] This line has answers, but the Dialogue Manager has no Choice Container / Choice Template " +
                                 "assigned, so they cannot be shown.", this);
                return;
            }

            for (int i = 0; i < choices.Count; i++)
            {
                DialogueChoiceView view = Instantiate(choiceTemplate, choiceContainer);
                view.gameObject.SetActive(true);
                view.Setup(this, i, (i + 1) + ".  " + choices[i].text);
                choiceViews.Add(view);
            }

            SetSelected(0);
        }

        void ClearChoiceViews()
        {
            foreach (DialogueChoiceView v in choiceViews)
            {
                if (v == null)
                    continue;

                v.gameObject.SetActive(false);   // Destroy is delayed, and the layout must not count it any more
                Destroy(v.gameObject);
            }

            choiceViews.Clear();
        }

        void SetSelected(int index)
        {
            selected = index;

            for (int i = 0; i < choiceViews.Count; i++)
                choiceViews[i].SetSelected(i == index);
        }

        void SetChoicesVisible(bool visible)
        {
            choicesVisible = visible;

            if (choiceGroup != null)
            {
                // Hidden answers still take up space, so the box does not jump when they appear.
                choiceGroup.alpha = visible ? 1f : 0f;
                choiceGroup.blocksRaycasts = visible;
                choiceGroup.interactable = visible;
            }
        }

        /// <summary>Called by a choice button when the mouse moves onto it.</summary>
        public void HoverChoice(int index)
        {
            if (choicesVisible && index >= 0 && index < choiceViews.Count)
                SetSelected(index);
        }

        /// <summary>Called by a choice button when it is clicked.</summary>
        public void ClickChoice(int index)
        {
            if (choicesVisible)
                queuedChoice = index;
        }

        // ------------------------------------------------------------------ view

        bool Typing => visibleChars < visibleTotal;

        void RefreshView()
        {
            bodyText.maxVisibleCharacters = Typing ? Mathf.FloorToInt(visibleChars) : 99999;

            bool wantChoices = !Typing && choices.Count > 0;

            if (wantChoices != choicesVisible)
                SetChoicesVisible(wantChoices);

            if (hintText != null)
            {
                string hint = null;

                if (showHint && !Typing)
                    hint = choices.Count > 0 ? choiceHint : continueHint;

                hint = hint ?? "";

                if (hint != lastHint)
                {
                    hintText.text = hint;
                    lastHint = hint;
                }
            }
        }

        // ------------------------------------------------------------------ update

        void Update()
        {
            UpdatePrompt();

            if (!active)
            {
                if (HasCandidate && Input.GetKeyDown(candidate.interactKey) && candidate.CanTalk)
                    Begin(candidate, candidate.dialogue);

                return;
            }

            if (npc == null)
            {
                End();
                return;
            }

            if (health != null)
            {
                if (health.IsDead || (endWhenPlayerHurt && health.CurrentHealth < lastHealth - 0.001f))
                {
                    End();
                    return;
                }

                lastHealth = health.CurrentHealth;
            }

            if (node == null)
                return;

            if (Typing)
            {
                visibleChars = Mathf.Min(visibleTotal, visibleChars + charactersPerSecond * Time.unscaledDeltaTime);

                int shownChars = Mathf.FloorToInt(visibleChars);

                if (typeBlip != null && blipSource != null && shownChars - lastBlipChar >= 3)
                {
                    lastBlipChar = shownChars;
                    blipSource.PlayOneShot(typeBlip, blipVolume);
                }
            }

            if (Time.unscaledTime >= inputBlockedUntil)
                HandleInput();

            if (active && node != null)
                RefreshView();
        }

        void HandleInput()
        {
            if (allowCancel && Input.GetKeyDown(cancelKey))
            {
                End();
                return;
            }

            bool advancePressed = AnyKeyDown(advanceKeys);
            bool clicked = Input.GetMouseButtonDown(0);

            // First press finishes the typing, the next one continues.
            if (Typing)
            {
                if (advancePressed || clicked)
                    visibleChars = visibleTotal;

                queuedChoice = -1;
                return;
            }

            if (choices.Count > 0)
            {
                if (AnyKeyDown(upKeys))
                    SetSelected((selected - 1 + choices.Count) % choices.Count);

                if (AnyKeyDown(downKeys))
                    SetSelected((selected + 1) % choices.Count);

                for (int i = 0; i < choices.Count && i < 9; i++)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                    {
                        Choose(i);
                        return;
                    }
                }

                if (queuedChoice >= 0)
                {
                    int picked = queuedChoice;
                    queuedChoice = -1;
                    Choose(picked);
                    return;
                }

                if (advancePressed)
                    Choose(selected);
            }
            else if (advancePressed || (clickToContinue && clicked))
            {
                Advance();
            }
        }

        static bool AnyKeyDown(KeyCode[] keys)
        {
            if (keys == null)
                return false;

            foreach (KeyCode k in keys)
            {
                if (Input.GetKeyDown(k))
                    return true;
            }

            return false;
        }
    }
}