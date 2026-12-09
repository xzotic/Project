using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PurgeFPS
{
    /// <summary>
    /// Generates the Antlered Hollow's own humanoid animation clips: a hunched beast idle, a loping
    /// run (forward, back, left, right), claw rakes, a two-fisted smash, an antler gore, a headbutt,
    /// a pounce, a roar-slam, a stagger and a death.
    ///
    /// Poses are written as joint angles in degrees (relative to the model's T-pose) and turned into
    /// humanoid muscle values by measuring the elk's own skeleton, so the clips fit its proportions.
    /// Every frame is grounded so the feet (or knees, when kneeling) stay on the floor.
    ///
    /// Tools > Bosses > Rebake Antlered Hollow Animations regenerates them in place.
    /// </summary>
    public static class ElkAnimationBaker
    {
        public const string ClipFolder = "Assets/BodyCam FPS/Boss/Antlered Hollow Animations";
        const float Fps = 30f;

        // Clip lengths. ElkBossBuilder's moveset timings are fractions of these.
        public const float ClawLength = 1.1f;
        public const float SmashLength = 1.5f;
        public const float GoreLength = 1.3f;
        public const float ButtLength = 0.9f;
        public const float PounceLength = 1.6f;
        public const float RoarLength = 1.6f;
        public const float StaggerLength = 2.2f;
        public const float DeathLength = 3f;

        [MenuItem("Tools/Bosses/Rebake Antlered Hollow Animations")]
        static void RebakeMenu()
        {
            Dictionary<string, AnimationClip> clips = BakeAll(ElkBossBuilder.ModelPath);

            if (clips != null)
                Debug.Log($"[Souls Boss] Baked {clips.Count} Antlered Hollow clips into {ClipFolder}.");
        }

        // ================================================================ pose language

        /// <summary>Joint angles in degrees, by control name (e.g. "armUp_R").</summary>
        class Pose : Dictionary<string, float>
        {
            public Pose() { }
            public Pose(Pose other) : base(other) { }
        }

        static readonly string[] SidedControls = { "armUp", "armFwd", "elbow", "shoulder", "hip", "hipOut", "knee", "foot" };
        static readonly string[] MirrorNegated = { "twist", "ctwist", "side", "headTurn", "neckTurn" };

        /// <summary>"spine:20 armUp:-65 armUp_R:+40": a sided name without _L/_R sets both sides.</summary>
        static Pose D(string spec)
        {
            var p = new Pose();

            foreach (string token in spec.Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = token.IndexOf(':');
                string name = token.Substring(0, colon);
                float value = float.Parse(token.Substring(colon + 1), CultureInfo.InvariantCulture);

                if (SidedControls.Contains(name))
                {
                    Accumulate(p, name + "_L", value);
                    Accumulate(p, name + "_R", value);
                }
                else
                {
                    Accumulate(p, name, value);
                }
            }

            return p;
        }

        static void Accumulate(Pose p, string key, float value)
        {
            p.TryGetValue(key, out float v);
            p[key] = v + value;
        }

        static Pose Add(Pose a, Pose b)
        {
            var r = new Pose(a);

            foreach (var kv in b)
                Accumulate(r, kv.Key, kv.Value);

            return r;
        }

        static Pose Mirror(Pose p)
        {
            var r = new Pose();

            foreach (var kv in p)
            {
                string k = kv.Key;
                float v = kv.Value;

                if (k.EndsWith("_L")) k = k.Substring(0, k.Length - 2) + "_R";
                else if (k.EndsWith("_R")) k = k.Substring(0, k.Length - 2) + "_L";
                else if (MirrorNegated.Contains(k)) v = -v;

                r[k] = v;
            }

            return r;
        }

        /// <summary>The beast's resting stance: hunched, knees bent, claws hanging forward.</summary>
        static readonly Pose Stance = D(
            "spine:18 chest:14 uchest:10 neck:-22 head:-12 " +
            "armUp:-65 armFwd:25 elbow:35 shoulder:8 " +
            "hip:28 hipOut:8 knee:48 foot:20");

        /// <summary>A clip from key poses (deltas from the stance), smoothly interpolated.</summary>
        static Func<float, Pose> Keyed(params (float t, string spec)[] keys)
        {
            var deltas = keys.Select(k => (k.t, pose: D(k.spec))).ToList();
            var names = new HashSet<string>(deltas.SelectMany(k => k.pose.Keys));
            var curves = new Dictionary<string, AnimationCurve>();

            foreach (string n in names)
            {
                var curve = new AnimationCurve(deltas.Select(k => new Keyframe(k.t, k.pose.TryGetValue(n, out float v) ? v : 0f)).ToArray());

                for (int i = 0; i < curve.length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                }

                curves[n] = curve;
            }

            return t =>
            {
                var delta = new Pose();

                foreach (var kv in curves)
                    delta[kv.Key] = kv.Value.Evaluate(t);

                return Add(Stance, delta);
            };
        }

        // ================================================================ the clips

        static float Pos(float v) => Mathf.Max(0f, v);

        static Pose Idle(float t)
        {
            float p = t / 2.4f * Mathf.PI * 2f;
            float s = Mathf.Sin(p);

            var d = new Pose
            {
                ["chest"] = 3f * s,
                ["uchest"] = 2f * s,
                ["shoulder_L"] = 4f * s,
                ["shoulder_R"] = 4f * s,
                ["neck"] = 3f * Mathf.Sin(p + 0.6f),
                ["headTurn"] = 14f * Mathf.Sin(p),
                ["head"] = 4f * Mathf.Sin(p * 2f + 1f),
                ["side"] = 2f * s,
                ["hip_L"] = 3f * s,
                ["hip_R"] = -3f * s,
                ["knee_L"] = 4f * s,
                ["knee_R"] = -4f * s,
                ["armFwd_L"] = 5f * Mathf.Sin(p + 1f),
                ["armFwd_R"] = 5f * Mathf.Sin(p + 2.2f),
                ["elbow_L"] = 6f * Mathf.Sin(p * 2f),
                ["elbow_R"] = 6f * Mathf.Sin(p * 2f + 1.3f),
            };

            return Add(Stance, d);
        }

        const float RunPeriod = 0.7f;

        static Pose RunForward(float t)
        {
            float p = t / RunPeriod * Mathf.PI * 2f;
            float s = Mathf.Sin(p), c = Mathf.Cos(p);

            float hipL = -8f + 40f * s, hipR = -8f - 40f * s;
            float kneeL = -18f + 55f * Pos(c), kneeR = -18f + 55f * Pos(-c);

            var d = new Pose
            {
                ["spine"] = 10f, ["chest"] = 5f, ["neck"] = -8f + 4f * Mathf.Cos(p * 2f),
                ["hip_L"] = hipL, ["hip_R"] = hipR,
                ["knee_L"] = kneeL, ["knee_R"] = kneeR,
                ["foot_L"] = -5f + 0.4f * (kneeL - hipL), ["foot_R"] = -5f + 0.4f * (kneeR - hipR),
                ["armFwd_L"] = 10f - 35f * s, ["armFwd_R"] = 10f + 35f * s,
                ["armUp_L"] = 5f, ["armUp_R"] = 5f,
                ["elbow_L"] = 15f + 15f * Pos(-s), ["elbow_R"] = 15f + 15f * Pos(s),
                ["twist"] = 12f * s,
                ["headTurn"] = -5f * s,
            };

            return Add(Stance, d);
        }

        static Pose RunBackward(float t) => RunForward(RunPeriod - t);

        static Pose StrafeRight(float t)
        {
            float p = t / RunPeriod * Mathf.PI * 2f;
            float s = Mathf.Sin(p);

            var d = new Pose
            {
                ["hipOut_R"] = 5f + 22f * Pos(s),
                ["knee_R"] = -10f + 35f * Pos(s),
                ["hipOut_L"] = 5f - 10f * Pos(s) + 12f * Pos(-s),
                ["knee_L"] = -10f + 30f * Pos(-s),
                ["hip_L"] = -5f, ["hip_R"] = -5f,
                ["side"] = 6f, ["chest"] = 3f * Mathf.Sin(p * 2f),
                ["armUp_R"] = 10f + 10f * s, ["armUp_L"] = 5f - 8f * s,
                ["armFwd_L"] = 15f, ["armFwd_R"] = 15f,
                ["neck"] = 3f * Mathf.Cos(p * 2f),
            };

            return Add(Stance, d);
        }

        static Pose StrafeLeft(float t) => Mirror(StrafeRight(t));

        static readonly Func<float, Pose> ClawRight = Keyed(
            (0.00f, ""),
            (0.10f, "knee:18 hip:12 foot:8 spine:6 armUp_R:40 armFwd_R:-15"),                       // crouch to spring
            (0.20f, "knee:-20 hip:-8 foot:-15 spine:-4 armUp_R:100 armFwd_R:-30 twist:-15 air:1"),  // push off
            (0.30f, "armUp_R:130 armFwd_R:-40 elbow_R:40 shoulder_R:15 twist:-25 ctwist:-15 side:-6 spine:-5 hip_L:10 knee_L:10 armFwd_L:15"),
            (0.36f, "armUp_R:140 armFwd_R:-45 elbow_R:42 shoulder_R:17 twist:-27 ctwist:-16 side:-6 spine:-6 hip_L:10 knee_L:10 armFwd_L:15"),
            (0.46f, "armUp_R:40 armFwd_R:70 elbow_R:-10 twist:25 ctwist:15 spine:12 chest:8 side:6 armFwd_L:-10"),
            (0.58f, "armUp_R:-15 armFwd_R:60 elbow_R:15 twist:35 ctwist:20 spine:18 hip_R:15 knee_R:15 side:4 armFwd_L:-20"),
            (0.80f, "armFwd_R:25 twist:10 spine:6"),
            (ClawLength, ""));

        static Pose ClawLeft(float t) => Mirror(ClawRight(t));

        static readonly Func<float, Pose> Smash = Keyed(
            (0.00f, ""),
            (0.45f, "spine:-25 chest:-15 uchest:-10 neck:5 head:-10 armUp:150 armFwd:30 elbow:30 shoulder:20 hip:-15 knee:-25 foot:-10"),
            (0.58f, "spine:-30 chest:-17 uchest:-11 neck:6 head:-12 armUp:160 armFwd:28 elbow:34 shoulder:22 hip:-17 knee:-27 foot:-10"),
            (0.68f, "spine:45 chest:25 uchest:15 neck:-20 head:-10 armUp:40 armFwd:65 elbow:-20 hip:25 knee:40 foot:15"),
            (0.85f, "spine:42 chest:24 uchest:14 neck:-22 head:-10 armUp:35 armFwd:62 elbow:-18 hip:25 knee:40 foot:15"),
            (1.15f, "spine:15 chest:8 armUp:10 armFwd:20 hip:8 knee:12"),
            (SmashLength, ""));

        static readonly Func<float, Pose> Gore = Keyed(
            (0.00f, ""),
            (0.30f, "neck:35 head:30 spine:15 chest:10 armFwd:-40 armUp:-10 knee:20 hip:10"),
            (0.38f, "neck:38 head:32 spine:17 chest:11 armFwd:-42 armUp:-10 knee:24 hip:12"),
            (0.45f, "neck:38 head:32 spine:20 chest:12 armFwd:-45 hip_L:35 hip_R:-15 knee_L:10 knee_R:-10"),
            (0.55f, "neck:38 head:32 spine:20 chest:12 armFwd:-45 hip_L:-15 hip_R:35 knee_L:-10 knee_R:10"),
            (0.70f, "neck:-10 head:-20 spine:-5 chest:-10 armUp:20 armFwd:10"),
            (0.95f, "neck:5 head:0 spine:5 armFwd:5"),
            (GoreLength, ""));

        static readonly Func<float, Pose> Butt = Keyed(
            (0.00f, ""),
            (0.20f, "neck:-30 head:-25 spine:-15 chest:-10 armUp:-5 armFwd:-15 hip:-5"),
            (0.30f, "neck:40 head:35 spine:25 chest:15 armFwd:20 knee:15 hip:12"),
            (0.45f, "neck:38 head:33 spine:24 chest:14 armFwd:18 knee:15 hip:12"),
            (ButtLength, ""));

        static readonly Func<float, Pose> Pounce = Keyed(
            (0.00f, ""),
            (0.30f, "knee:40 hip:30 foot:20 spine:20 chest:10 armFwd:-50 armUp:-10 neck:-15"),
            (0.40f, "knee:-45 hip:-20 foot:-25 spine:-10 armUp:90 armFwd:60 elbow:-10 neck:-20 air:1"),
            (0.55f, "hip:50 knee:60 armUp:140 armFwd:40 elbow:30 spine:-15 neck:-10 air:1"),
            (0.64f, "hip:40 knee:50 armUp:120 armFwd:50 elbow:20 spine:0 air:1"),
            (0.67f, "armUp:30 armFwd:70 elbow:-15 spine:40 chest:20 knee:45 hip:30 foot:15"),
            (0.90f, "armUp:28 armFwd:66 elbow:-12 spine:38 chest:19 knee:42 hip:28 foot:14"),
            (1.25f, "spine:10 knee:10 hip:8 armFwd:15"),
            (PounceLength, ""));

        static readonly Func<float, Pose> Roar = Keyed(
            (0.00f, ""),
            (0.35f, "spine:-30 chest:-20 uchest:-10 neck:-25 head:-30 armUp:60 armFwd:-30 elbow:10 hip:-15 knee:-25"),
            (0.45f, "spine:-32 chest:-21 uchest:-11 neck:-27 head:-33 armUp:66 armFwd:-33 elbow:8 hip:-15 knee:-25"),
            (0.55f, "spine:-30 chest:-20 uchest:-10 neck:-25 head:-30 armUp:62 armFwd:-30 elbow:12 hip:-15 knee:-25"),
            (0.67f, "spine:45 chest:25 uchest:15 neck:-20 head:-10 armUp:40 armFwd:65 elbow:-20 hip:25 knee:40 foot:15"),
            (1.00f, "spine:42 chest:24 uchest:14 neck:-22 head:-10 armUp:35 armFwd:62 elbow:-18 hip:25 knee:40 foot:15"),
            (RoarLength, ""));

        static readonly Func<float, Pose> Stagger = Keyed(
            (0.00f, ""),
            (0.15f, "spine:-25 chest:-20 neck:-20 head:-15 armUp:30 armFwd:-20 elbow:20 hip:-10 knee:-15 side:8"),
            (0.50f, "spine:-10 chest:-8 neck:-8 armUp:15 armFwd:-5 hip_R:-20 knee_R:20 side:-6"),
            (0.90f, "spine:25 chest:15 neck:15 head:10 armUp:-15 armFwd:5 elbow:-20 knee:25 hip:15 side:4"),
            (1.40f, "spine:28 chest:16 neck:18 head:12 armUp:-17 armFwd:3 elbow:-22 knee:27 hip:16 side:-3"),
            (1.90f, "spine:10 chest:5 neck:5 knee:8 hip:5"),
            (StaggerLength, ""));

        static readonly Func<float, Pose> Death = Keyed(
            (0.00f, ""),
            (0.30f, "spine:-25 chest:-15 neck:-30 head:-20 armUp:40 armFwd:-10"),
            (1.00f, "hip:-28 knee:45 foot:-40 spine:5 armUp:-20 armFwd:-15 elbow:-25 neck:20 head:15"),
            (1.60f, "hip:-8 knee:45 foot:-40 spine:40 chest:25 uchest:15 neck:30 head:20 armUp:-20 armFwd:10 elbow:-25"),
            (DeathLength, "hip:-8 knee:45 foot:-40 spine:42 chest:26 uchest:16 neck:32 head:22 armUp:-22 armFwd:10 elbow:-25"));

        // ================================================================ baking

        enum Kind { Signed, Bend }

        class Control
        {
            public string name;
            public int muscle;
            public Kind kind;
            public Transform parent, pivot, tip;
            public Vector3 tipLocal;       // virtual tip, in tipSpaceBone's local space (when tip is null)
            public Transform tipSpaceBone;
            public Vector3 target;         // root space: positive degrees rotate the tip toward this
            public Vector3 v0, axis;
            public float base0;
            public float[] values, angles;
            public int side;               // Bend: +1 / -1, the muscle direction that bends
        }

        /// <summary>Bakes every clip. Returns them by state name, or null on failure.</summary>
        public static Dictionary<string, AnimationClip> BakeAll(string modelPath)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Avatar>().FirstOrDefault();

            if (model == null || avatar == null || !avatar.isHuman)
            {
                EditorUtility.DisplayDialog("Souls Boss", "The elk needs to be imported as Humanoid (elk.fbx > Rig > Animation Type) to bake its animations.", "OK");
                return null;
            }

            GameObject go = Object.Instantiate(model);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;

            try
            {
                Animator animator = go.GetComponentInChildren<Animator>();

                if (animator == null)
                    animator = go.AddComponent<Animator>();

                animator.avatar = avatar;
                return new Baker(animator).Run();
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        class Baker
        {
            readonly Animator animator;
            readonly Transform root;
            readonly HumanPoseHandler handler;
            HumanPose basePose;
            readonly List<Control> controls = new List<Control>();
            readonly List<(Transform t, float rest)> contacts = new List<(Transform, float)>();
            float bodyLift;          // root-space metres per bodyPosition.y unit
            float stanceBodyY;

            public Baker(Animator animator)
            {
                this.animator = animator;
                root = animator.transform;
                handler = new HumanPoseHandler(animator.avatar, root);
            }

            Transform Bone(HumanBodyBones b) => animator.GetBoneTransform(b);
            Vector3 P(Transform t) => root.InverseTransformPoint(t.position);

            public Dictionary<string, AnimationClip> Run()
            {
                handler.GetHumanPose(ref basePose);
                SetMuscles(basePose.muscles, basePose.bodyPosition.y);

                BuildControls();
                Calibrate();
                BuildContacts();

                stanceBodyY = Ground(Solve(Stance), 0f, null);

                if (!AssetDatabase.IsValidFolder(ClipFolder))
                    AssetDatabase.CreateFolder("Assets/BodyCam FPS/Boss", "Antlered Hollow Animations");

                var clips = new Dictionary<string, AnimationClip>
                {
                    ["Idle"] = Bake("Idle", 2.4f, true, Idle),
                    ["RunF"] = Bake("Run Forward", RunPeriod, true, RunForward),
                    ["RunB"] = Bake("Run Backward", RunPeriod, true, RunBackward),
                    ["RunL"] = Bake("Strafe Left", RunPeriod, true, StrafeLeft),
                    ["RunR"] = Bake("Strafe Right", RunPeriod, true, StrafeRight),
                    ["Slash_R"] = Bake("Claw Right", ClawLength, false, ClawRight),
                    ["Slash_L"] = Bake("Claw Left", ClawLength, false, ClawLeft),
                    ["Overhead"] = Bake("Smash", SmashLength, false, Smash),
                    ["Thrust"] = Bake("Gore", GoreLength, false, Gore),
                    ["Shove"] = Bake("Headbutt", ButtLength, false, Butt),
                    ["Pounce"] = Bake("Pounce", PounceLength, false, Pounce),
                    ["Roar"] = Bake("Roar", RoarLength, false, Roar),
                    ["Stagger"] = Bake("Stagger", StaggerLength, false, Stagger),
                    ["Die"] = Bake("Death", DeathLength, false, Death),
                };

                AssetDatabase.SaveAssets();

                // Leave the temporary model as it was.
                handler.SetHumanPose(ref basePose);
                return clips;
            }

            // ---------------------------------------------------------------- controls

            void BuildControls()
            {
                Transform spine = Bone(HumanBodyBones.Spine);
                Transform chest = Bone(HumanBodyBones.Chest);
                Transform upperChest = Bone(HumanBodyBones.UpperChest);
                Transform neck = Bone(HumanBodyBones.Neck);
                Transform head = Bone(HumanBodyBones.Head);
                Transform rightArm = Bone(HumanBodyBones.RightUpperArm);
                Transform top = neck != null ? neck : head;

                float headSize = head != null && neck != null ? Mathf.Max(0.05f, Vector3.Distance(head.position, neck.position)) * 2f : 0.2f;
                Vector3 headTop = head != null ? head.InverseTransformPoint(head.position + root.up * headSize) : Vector3.zero;
                Vector3 headFace = head != null ? head.InverseTransformPoint(head.position + root.forward * headSize) : Vector3.zero;

                Vector3 F = Vector3.forward, U = Vector3.up, R = Vector3.right;

                Add("spine", "Spine Front-Back", Kind.Signed, null, spine, top, F);
                Add("chest", "Chest Front-Back", Kind.Signed, null, chest, top, F);
                Add("uchest", "UpperChest Front-Back", Kind.Signed, null, upperChest, top, F);
                Add("twist", "Spine Twist Left-Right", Kind.Signed, null, spine, rightArm, F);
                Add("ctwist", "Chest Twist Left-Right", Kind.Signed, null, chest, rightArm, F);
                Add("side", "Spine Left-Right", Kind.Signed, null, spine, top, R);
                Add("neck", "Neck Nod Down-Up", Kind.Signed, null, neck, head, F);
                Add("head", "Head Nod Down-Up", Kind.Signed, null, head, null, F, headTop);
                Add("headTurn", "Head Turn Left-Right", Kind.Signed, null, head, null, R, headFace);
                Add("neckTurn", "Neck Turn Left-Right", Kind.Signed, null, neck, null, R, headFace, head);

                foreach (bool left in new[] { true, false })
                {
                    string s = left ? "_L" : "_R";
                    string m = left ? "Left " : "Right ";
                    Vector3 outward = left ? -R : R;

                    Transform shoulder = Bone(left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
                    Transform upperArm = Bone(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                    Transform lowerArm = Bone(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                    Transform hand = Bone(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                    Transform upperLeg = Bone(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                    Transform lowerLeg = Bone(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                    Transform foot = Bone(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                    Transform toes = Bone(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);

                    Add("shoulder" + s, m + "Shoulder Down-Up", Kind.Signed, null, shoulder, upperArm, U);
                    Add("armUp" + s, m + "Arm Down-Up", Kind.Signed, null, upperArm, lowerArm, U);
                    Add("armFwd" + s, m + "Arm Front-Back", Kind.Signed, null, upperArm, lowerArm, F);
                    Add("elbow" + s, m + "Forearm Stretch", Kind.Bend, upperArm, lowerArm, hand, F);
                    Add("hip" + s, m + "Upper Leg Front-Back", Kind.Signed, null, upperLeg, lowerLeg, F);
                    Add("hipOut" + s, m + "Upper Leg In-Out", Kind.Signed, null, upperLeg, lowerLeg, outward);
                    Add("knee" + s, m + "Lower Leg Stretch", Kind.Bend, upperLeg, lowerLeg, foot, -F);
                    Add("foot" + s, m + "Foot Up-Down", Kind.Signed, null, foot, toes, U);
                }
            }

            void Add(string name, string muscle, Kind kind, Transform parent, Transform pivot, Transform tip, Vector3 target,
                     Vector3 tipLocal = default, Transform tipSpace = null)
            {
                int index = Array.IndexOf(HumanTrait.MuscleName, muscle);

                if (index < 0 || pivot == null || (tip == null && tipLocal == Vector3.zero) || (kind == Kind.Bend && parent == null))
                    return;

                // A virtual tip lives in its own bone's space (the head's, for the neck turn).
                Transform space = tipSpace != null ? tipSpace : pivot;

                controls.Add(new Control
                {
                    name = name,
                    muscle = index,
                    kind = kind,
                    parent = parent,
                    pivot = pivot,
                    tip = tip,
                    tipLocal = tip == null ? tipLocal : Vector3.zero,
                    target = target,
                    tipSpaceBone = space,
                });
            }

            Vector3 Tip(Control c) => c.tip != null ? P(c.tip) : root.InverseTransformPoint(c.tipSpaceBone.TransformPoint(c.tipLocal));

            float Measure(Control c)
            {
                Vector3 pivot = P(c.pivot);
                Vector3 v = Tip(c) - pivot;

                if (c.kind == Kind.Bend)
                    return Vector3.Angle(pivot - P(c.parent), v);

                return Vector3.SignedAngle(c.v0, v, c.axis);
            }

            void Calibrate()
            {
                const int Samples = 41;   // muscle -1..1 in 0.05 steps

                foreach (Control c in controls)
                {
                    SetMuscles(basePose.muscles, basePose.bodyPosition.y);

                    c.base0 = basePose.muscles[c.muscle];
                    c.v0 = Tip(c) - P(c.pivot);
                    c.axis = Vector3.Cross(c.v0, c.target);

                    if (c.axis.sqrMagnitude < 1e-6f)
                        c.axis = Vector3.Cross(c.v0, c.target + new Vector3(0.1f, 0.2f, 0.3f));

                    c.axis.Normalize();

                    float zero = Measure(c);
                    c.values = new float[Samples];
                    c.angles = new float[Samples];
                    float[] muscles = (float[])basePose.muscles.Clone();

                    for (int i = 0; i < Samples; i++)
                    {
                        float v = -1f + i * 0.05f;
                        muscles[c.muscle] = v;
                        SetMuscles(muscles, basePose.bodyPosition.y);
                        c.values[i] = v;
                        c.angles[i] = Measure(c) - zero;
                    }

                    if (c.kind == Kind.Bend)
                    {
                        // Which way of the muscle bends the joint (the other may hyperextend).
                        float up = Sample(c, Mathf.Min(1f, c.base0 + 0.3f));
                        float down = Sample(c, Mathf.Max(-1f, c.base0 - 0.3f));
                        c.side = up >= down ? 1 : -1;
                    }
                }

                SetMuscles(basePose.muscles, basePose.bodyPosition.y);
            }

            static float Sample(Control c, float v)
            {
                for (int i = 0; i < c.values.Length - 1; i++)
                {
                    if (v <= c.values[i + 1])
                    {
                        float u = Mathf.InverseLerp(c.values[i], c.values[i + 1], v);
                        return Mathf.Lerp(c.angles[i], c.angles[i + 1], u);
                    }
                }

                return c.angles[c.angles.Length - 1];
            }

            /// <summary>The muscle value giving 'degrees' from the T-pose, on the branch nearest the T-pose.</summary>
            static float Lookup(Control c, float degrees)
            {
                float best = float.MaxValue, result = c.base0;
                bool found = false;

                for (int i = 0; i < c.values.Length - 1; i++)
                {
                    float a0 = c.angles[i], a1 = c.angles[i + 1];
                    float mid = (c.values[i] + c.values[i + 1]) * 0.5f;

                    if (c.kind == Kind.Bend && Mathf.Sign(mid - c.base0) != c.side && Mathf.Abs(mid - c.base0) > 0.03f)
                        continue;

                    if ((a0 - degrees) * (a1 - degrees) > 0f || Mathf.Approximately(a0, a1))
                        continue;

                    float dist = Mathf.Abs(mid - c.base0);

                    if (dist < best)
                    {
                        best = dist;
                        result = Mathf.Lerp(c.values[i], c.values[i + 1], Mathf.InverseLerp(a0, a1, degrees));
                        found = true;
                    }
                }

                if (found)
                    return result;

                // Out of the joint's range: the closest reachable angle.
                float closest = float.MaxValue;

                for (int i = 0; i < c.values.Length; i++)
                {
                    if (c.kind == Kind.Bend && Mathf.Sign(c.values[i] - c.base0) != c.side && Mathf.Abs(c.values[i] - c.base0) > 0.03f)
                        continue;

                    float e = Mathf.Abs(c.angles[i] - degrees);

                    if (e < closest)
                    {
                        closest = e;
                        result = c.values[i];
                    }
                }

                return result;
            }

            // ---------------------------------------------------------------- grounding

            void BuildContacts()
            {
                SetMuscles(basePose.muscles, basePose.bodyPosition.y);

                float ankle = 0f;
                int n = 0;

                foreach (HumanBodyBones b in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
                {
                    Transform t = Bone(b);

                    if (t == null)
                        continue;

                    float y = P(t).y;
                    contacts.Add((t, y));

                    if (b == HumanBodyBones.LeftFoot || b == HumanBodyBones.RightFoot)
                    {
                        ankle += y;
                        n++;
                    }
                }

                ankle = n > 0 ? ankle / n : 0f;

                // Knees touch the floor when it kneels (death): about as high as an ankle then.
                foreach (HumanBodyBones b in new[] { HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg })
                {
                    Transform t = Bone(b);

                    if (t != null)
                        contacts.Add((t, ankle));
                }

                float before = GroundError();
                SetMuscles(basePose.muscles, basePose.bodyPosition.y + 0.1f);
                float after = GroundError();
                bodyLift = Mathf.Abs(after - before) > 1e-5f ? (after - before) / 0.1f : 1f;
                SetMuscles(basePose.muscles, basePose.bodyPosition.y);
            }

            float GroundError()
            {
                float min = float.MaxValue;

                foreach (var (t, rest) in contacts)
                    min = Mathf.Min(min, P(t).y - rest);

                return min == float.MaxValue ? 0f : min;
            }

            /// <summary>Applies the muscles and returns the body height that puts the lowest contact on the floor.</summary>
            float Ground(float[] muscles, float air, float? airY)
            {
                float y = basePose.bodyPosition.y;

                for (int i = 0; i < 3; i++)
                {
                    SetMuscles(muscles, y);
                    y -= GroundError() / bodyLift;
                }

                if (air > 0f && airY.HasValue)
                    y = Mathf.Lerp(y, airY.Value, Mathf.Clamp01(air));

                SetMuscles(muscles, y);
                return y;
            }

            void SetMuscles(float[] muscles, float bodyY)
            {
                HumanPose p = basePose;
                p.muscles = muscles;
                p.bodyPosition = new Vector3(basePose.bodyPosition.x, bodyY, basePose.bodyPosition.z);
                p.bodyRotation = basePose.bodyRotation;
                handler.SetHumanPose(ref p);
            }

            float[] Solve(Pose pose)
            {
                float[] muscles = (float[])basePose.muscles.Clone();

                foreach (Control c in controls)
                {
                    if (pose.TryGetValue(c.name, out float deg))
                        muscles[c.muscle] = Lookup(c, deg);
                }

                return muscles;
            }

            // ---------------------------------------------------------------- clip writing

            AnimationClip Bake(string name, float length, bool loop, Func<float, Pose> source)
            {
                int frames = Mathf.Max(2, Mathf.RoundToInt(length * Fps));
                int muscleCount = HumanTrait.MuscleCount;

                var muscleKeys = new List<Keyframe>[muscleCount];
                var rootKeys = new List<Keyframe>[7];

                for (int m = 0; m < muscleCount; m++) muscleKeys[m] = new List<Keyframe>(frames + 1);
                for (int r = 0; r < 7; r++) rootKeys[r] = new List<Keyframe>(frames + 1);

                for (int f = 0; f <= frames; f++)
                {
                    float t = Mathf.Min(length, f / Fps);
                    if (f == frames) t = length;

                    Pose pose = source(t);
                    float air = pose.TryGetValue("air", out float a) ? a : 0f;
                    float[] muscles = Solve(pose);
                    float y = Ground(muscles, air, stanceBodyY);

                    for (int m = 0; m < muscleCount; m++)
                        muscleKeys[m].Add(new Keyframe(t, muscles[m]));

                    Vector3 bp = new Vector3(basePose.bodyPosition.x, y, basePose.bodyPosition.z);
                    Quaternion br = basePose.bodyRotation;

                    rootKeys[0].Add(new Keyframe(t, bp.x));
                    rootKeys[1].Add(new Keyframe(t, bp.y));
                    rootKeys[2].Add(new Keyframe(t, bp.z));
                    rootKeys[3].Add(new Keyframe(t, br.x));
                    rootKeys[4].Add(new Keyframe(t, br.y));
                    rootKeys[5].Add(new Keyframe(t, br.z));
                    rootKeys[6].Add(new Keyframe(t, br.w));
                }

                string path = $"{ClipFolder}/Antlered Hollow - {name}.anim";
                AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                bool created = clip == null;

                if (created)
                    clip = new AnimationClip();
                else
                    clip.ClearCurves();

                clip.name = "Antlered Hollow - " + name;
                clip.frameRate = Fps;

                for (int m = 0; m < muscleCount; m++)
                {
                    string muscle = HumanTrait.MuscleName[m];

                    // Fingers are left to the avatar's default (half-curled: claws).
                    if (IsFinger(muscle))
                        continue;

                    SetCurve(clip, muscle, muscleKeys[m]);
                }

                string[] rootNames = { "RootT.x", "RootT.y", "RootT.z", "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };

                for (int r = 0; r < 7; r++)
                    SetCurve(clip, rootNames[r], rootKeys[r]);

                AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = loop;
                settings.keepOriginalOrientation = true;
                settings.keepOriginalPositionY = true;
                settings.keepOriginalPositionXZ = true;
                settings.loopBlendOrientation = true;
                settings.loopBlendPositionY = true;
                settings.loopBlendPositionXZ = true;
                AnimationUtility.SetAnimationClipSettings(clip, settings);

                if (created)
                    AssetDatabase.CreateAsset(clip, path);
                else
                    EditorUtility.SetDirty(clip);

                return clip;
            }

            static bool IsFinger(string muscle) =>
                muscle.Contains("Thumb") || muscle.Contains("Index") || muscle.Contains("Middle") ||
                muscle.Contains("Ring") || muscle.Contains("Little");

            static void SetCurve(AnimationClip clip, string attribute, List<Keyframe> keys)
            {
                var curve = new AnimationCurve(keys.ToArray());

                for (int i = 0; i < curve.length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                    AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                }

                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), attribute), curve);
            }
        }
    }
}
