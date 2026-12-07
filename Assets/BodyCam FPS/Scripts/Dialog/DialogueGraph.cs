using System;
using System.Collections.Generic;
using UnityEngine;

namespace PurgeFPS
{
    /// <summary>
    /// Story flags shared by every conversation (for example "met_harlan" or "quest_accepted").
    /// Dialogue sets and checks them. Your own scripts can use them too: DialogueFlags.Has("quest_accepted").
    ///
    /// Flags are saved automatically (PlayerPrefs) every time they change and loaded when the game starts, so they
    /// survive restarts. To start fresh call DialogueFlags.ResetAll(), or in the editor use
    /// Tools > Dialogue > Clear Saved Flags. To keep several save slots, change SaveKey before the first
    /// conversation and call Load().
    /// </summary>
    public static class DialogueFlags
    {
        static readonly HashSet<string> flags = new HashSet<string>();

        /// <summary>Where the flags are stored. Change it (and call Load) to switch between save slots.</summary>
        public static string SaveKey = "PurgeFPS.DialogueFlags";

        /// <summary>Turn off to stop writing flags to disk (they then only live until the game closes).</summary>
        public static bool Persist = true;

        public static event Action<string, bool> Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            flags.Clear();
            Changed = null;
            Persist = true;
            SaveKey = "PurgeFPS.DialogueFlags";
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void LoadOnStart()
        {
            Load();
        }

        /// <summary>Replaces the flags in memory with the ones saved under SaveKey.</summary>
        public static void Load()
        {
            flags.Clear();

            string saved = PlayerPrefs.GetString(SaveKey, "");

            foreach (string f in saved.Split('\n'))
            {
                string t = f.Trim();

                if (t.Length > 0)
                    flags.Add(t);
            }
        }

        public static void Save()
        {
            PlayerPrefs.SetString(SaveKey, string.Join("\n", flags));
            PlayerPrefs.Save();
        }

        /// <summary>Clears every flag, in memory and in the save.</summary>
        public static void ResetAll()
        {
            flags.Clear();
            PlayerPrefs.DeleteKey(SaveKey);
            PlayerPrefs.Save();
        }

        public static bool Has(string flag)
        {
            return !string.IsNullOrWhiteSpace(flag) && flags.Contains(flag.Trim());
        }

        public static void Set(string flag)
        {
            if (AddFlag(flag) && Persist)
                Save();
        }

        public static void Clear(string flag)
        {
            if (RemoveFlag(flag) && Persist)
                Save();
        }

        /// <summary>Clears every flag in memory only. The save is untouched. Use ResetAll to wipe the save too.</summary>
        public static void ClearAll()
        {
            flags.Clear();
        }

        /// <summary>True when the required flag is set (or empty) and the forbidden flag is not set (or empty).</summary>
        public static bool Check(string requireFlag, string forbidFlag)
        {
            if (!string.IsNullOrWhiteSpace(requireFlag) && !Has(requireFlag))
                return false;

            if (!string.IsNullOrWhiteSpace(forbidFlag) && Has(forbidFlag))
                return false;

            return true;
        }

        public static void Apply(string[] set, string[] clear)
        {
            bool changed = false;

            if (set != null)
                foreach (string f in set)
                    changed |= AddFlag(f);

            if (clear != null)
                foreach (string f in clear)
                    changed |= RemoveFlag(f);

            if (changed && Persist)
                Save();   // one write for the whole batch
        }

        static bool AddFlag(string flag)
        {
            if (string.IsNullOrWhiteSpace(flag))
                return false;

            string t = flag.Trim();

            if (!flags.Add(t))
                return false;

            Changed?.Invoke(t, true);
            return true;
        }

        static bool RemoveFlag(string flag)
        {
            if (string.IsNullOrWhiteSpace(flag))
                return false;

            string t = flag.Trim();

            if (!flags.Remove(t))
                return false;

            Changed?.Invoke(t, false);
            return true;
        }

#if UNITY_EDITOR
        [UnityEditor.MenuItem("Tools/Dialogue/Clear Saved Flags")]
        static void ClearSavedFlagsMenu()
        {
            ResetAll();
            Debug.Log("[Dialogue] Saved dialogue flags cleared.");
        }
#endif
    }

    /// <summary>Picks the next node depending on flags. Routes are checked top to bottom, the first match wins.</summary>
    [Serializable]
    public class DialogueRoute
    {
        [Tooltip("Only matches if this flag is set. Empty = no requirement.")]
        public string requireFlag;

        [Tooltip("Only matches if this flag is NOT set. Empty = no restriction.")]
        public string forbidFlag;

        [Tooltip("Node to go to. Empty = end the conversation.")]
        public string nextId;
    }

    /// <summary>One answer the player can pick.</summary>
    [Serializable]
    public class DialogueChoice
    {
        [TextArea(1, 3)] public string text = "...";

        [Tooltip("Node to go to when picked. Empty = end the conversation.")]
        public string nextId;

        [Header("Only show this choice when")]
        public string requireFlag;
        public string forbidFlag;

        [Header("When picked")]
        public string[] setFlags;
        public string[] clearFlags;

        [Tooltip("Sent to the NPC's On Dialogue Event so you can give an item, open a door, start a fight...")]
        public string triggerEvent;
    }

    /// <summary>An extra line spoken after a node's first line, before its choices or next node.</summary>
    [Serializable]
    public class DialogueLine
    {
        [Tooltip("Empty = same speaker as the node.")]
        public string speaker;

        [TextArea(2, 6)] public string text;

        [Tooltip("Sent to the NPC's On Dialogue Event when this line appears.")]
        public string triggerEvent;
    }

    /// <summary>One piece of dialogue: one or more lines, then optional answers.</summary>
    [Serializable]
    public class DialogueNode
    {
        [Tooltip("Unique name other nodes use to jump here, e.g. start, ask_work, bye.")]
        public string id = "start";

        [Tooltip("Shown above the text. Empty = the NPC's name.")]
        public string speaker;

        [TextArea(2, 6)] public string text;

        [Header("More lines (optional)")]
        [Tooltip("Spoken one after another after the text above. Choices appear after the last line.")]
        public List<DialogueLine> extraLines = new List<DialogueLine>();

        [Header("Where to go next when there are no choices")]
        [Tooltip("Checked first, top to bottom.")]
        public List<DialogueRoute> routes = new List<DialogueRoute>();

        [Tooltip("Used if no route matches. Empty = the conversation ends.")]
        public string nextId;

        [Header("Choices (leave empty for a plain line)")]
        public List<DialogueChoice> choices = new List<DialogueChoice>();

        [Header("When this node is shown")]
        public string[] setFlags;
        public string[] clearFlags;
        public string triggerEvent;

        public string ResolveNext()
        {
            if (routes != null)
            {
                foreach (DialogueRoute r in routes)
                {
                    if (r != null && DialogueFlags.Check(r.requireFlag, r.forbidFlag))
                        return r.nextId;
                }
            }

            return nextId;
        }
    }

    /// <summary>
    /// A branching conversation. Create one with Right click > Create > Dialogue > Dialogue Graph,
    /// then give it to an NPC (NpcDialogue). To see a working example, click the three dots at the top of the
    /// asset's Inspector and choose "Fill With Example".
    /// </summary>
    [CreateAssetMenu(menuName = "Dialogue/Dialogue Graph", fileName = "NewDialogue")]
    public class DialogueGraph : ScriptableObject
    {
        [Tooltip("Node the conversation starts at.")]
        public string startId = "start";

        [Tooltip("Optional: start somewhere else depending on flags, e.g. a different greeting the second time. Checked first.")]
        public List<DialogueRoute> startRoutes = new List<DialogueRoute>();

        public List<DialogueNode> nodes = new List<DialogueNode>();

        [NonSerialized] Dictionary<string, DialogueNode> lookup;

        public string ResolveStartId()
        {
            if (startRoutes != null)
            {
                foreach (DialogueRoute r in startRoutes)
                {
                    if (r != null && DialogueFlags.Check(r.requireFlag, r.forbidFlag) && !string.IsNullOrWhiteSpace(r.nextId))
                        return r.nextId;
                }
            }

            return startId;
        }

        public DialogueNode Get(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;

            if (lookup == null)
                BuildLookup();

            lookup.TryGetValue(id.Trim(), out DialogueNode node);
            return node;
        }

        void BuildLookup()
        {
            lookup = new Dictionary<string, DialogueNode>();

            foreach (DialogueNode n in nodes)
            {
                if (n != null && !string.IsNullOrWhiteSpace(n.id))
                    lookup[n.id.Trim()] = n;
            }
        }

        void OnEnable()
        {
            lookup = null;
        }

        void OnValidate()
        {
            lookup = null;

#if UNITY_EDITOR
            HashSet<string> ids = new HashSet<string>();

            foreach (DialogueNode n in nodes)
            {
                if (n == null || string.IsNullOrWhiteSpace(n.id))
                    continue;

                if (!ids.Add(n.id.Trim()))
                    Debug.LogWarning($"[{name}] Two nodes use the id \"{n.id}\". Ids must be unique.", this);
            }

            if (!string.IsNullOrWhiteSpace(startId) && !ids.Contains(startId.Trim()))
                Debug.LogWarning($"[{name}] Start Id \"{startId}\" does not match any node.", this);

            foreach (DialogueNode n in nodes)
            {
                if (n == null)
                    continue;

                CheckTarget(ids, n.id, n.nextId);

                foreach (DialogueRoute r in n.routes)
                    if (r != null)
                        CheckTarget(ids, n.id, r.nextId);

                foreach (DialogueChoice c in n.choices)
                    if (c != null)
                        CheckTarget(ids, n.id, c.nextId);
            }

            foreach (DialogueRoute r in startRoutes)
                if (r != null)
                    CheckTarget(ids, "(start routes)", r.nextId);
#endif
        }

#if UNITY_EDITOR
        void CheckTarget(HashSet<string> ids, string from, string target)
        {
            if (!string.IsNullOrWhiteSpace(target) && !ids.Contains(target.Trim()))
                Debug.LogWarning($"[{name}] Node \"{from}\" jumps to \"{target}\", which does not exist.", this);
        }

        [ContextMenu("Fill With Example")]
        void FillExample()
        {
            UnityEditor.Undo.RecordObject(this, "Fill dialogue example");

            startId = "greet";

            startRoutes = new List<DialogueRoute>
            {
                new DialogueRoute { requireFlag = "quest_done", nextId = "thanks" },
                new DialogueRoute { requireFlag = "met_guard", nextId = "welcome_back" }
            };

            nodes = new List<DialogueNode>
            {
                new DialogueNode
                {
                    id = "greet",
                    text = "Halt. This gate is closed after dark. What do you want?",
                    setFlags = new[] { "met_guard" },
                    choices = new List<DialogueChoice>
                    {
                        new DialogueChoice { text = "Who are you?", nextId = "who" },
                        new DialogueChoice { text = "I'm looking for work.", nextId = "work", forbidFlag = "quest_accepted" },
                        new DialogueChoice { text = "About that rat problem...", nextId = "rats_report", requireFlag = "quest_accepted", forbidFlag = "quest_done" },
                        new DialogueChoice { text = "Nothing. Goodbye.", nextId = "" }
                    }
                },
                new DialogueNode
                {
                    id = "welcome_back",
                    text = "You again. Make it quick.",
                    nextId = "greet"
                },
                new DialogueNode
                {
                    id = "who",
                    text = "Name's Harlan. I've watched this gate for eleven years, and nothing gets past me.",
                    nextId = "greet"
                },
                new DialogueNode
                {
                    id = "work",
                    text = "Work? The cellar is crawling with rats.",
                    extraLines = new List<DialogueLine>
                    {
                        new DialogueLine { text = "Clear them out and I'll pay you. Fifty coins, no questions asked." }
                    },
                    choices = new List<DialogueChoice>
                    {
                        new DialogueChoice { text = "Deal.", nextId = "work_yes", setFlags = new[] { "quest_accepted" } },
                        new DialogueChoice { text = "Not worth my time.", nextId = "work_no" }
                    }
                },
                new DialogueNode
                {
                    id = "work_yes",
                    text = "Good. The cellar door is around the back. Don't let any escape."
                },
                new DialogueNode
                {
                    id = "work_no",
                    text = "Suit yourself. The offer stands.",
                    nextId = "greet"
                },
                new DialogueNode
                {
                    id = "rats_report",
                    text = "Did you finish the job?",
                    choices = new List<DialogueChoice>
                    {
                        new DialogueChoice { text = "All of them are dead.", nextId = "reward", setFlags = new[] { "quest_done" }, triggerEvent = "give_reward" },
                        new DialogueChoice { text = "Still working on it.", nextId = "" }
                    }
                },
                new DialogueNode
                {
                    id = "reward",
                    text = "Well done. Here is your pay. Take it and go."
                },
                new DialogueNode
                {
                    id = "thanks",
                    text = "The cellar is quiet at last. You're welcome here any time."
                }
            };

            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}