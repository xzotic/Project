using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.AI;

namespace PurgeFPS
{
    /// <summary>
    /// GameObject > Enemies > Souls Boss (Iron Warden)
    /// Builds a ready-to-fight boss from the project's assets: the Human Melee Animations greatsword
    /// character (scaled up, dark iron armour), an animator controller made from the pack's clips,
    /// a blade hitbox fitted to the sword, a NavMeshAgent and the SoulsBoss AI.
    /// Saved as a prefab in Assets/BodyCam FPS/Boss and placed in the scene.
    /// </summary>
    public static class SoulsBossBuilder
    {
        internal const string Pack = "Assets/FPS VIewport/Human Animations/";
        const string ModelPrefab = Pack + "Unity Demo Scenes/Human Melee Animations/Prefabs/Characters/HumanM_Dummy_Red - Greatsword.prefab";
        internal const string Anim = Pack + "Animations/Male/";
        const string UpperMask = Pack + "Models/Avatar Masks/Human Body Upper Mask.mask";
        const string HoldPose = Pack + "Animations/Masked Poses/HumanM@WeaponHold2H01.fbx";

        const string OutFolder = "Assets/BodyCam FPS/Boss";
        const string ControllerPath = OutFolder + "/IronWarden.controller";
        const string MaterialPath = OutFolder + "/IronWarden_Armour.mat";
        const string PrefabPath = OutFolder + "/Iron Warden.prefab";

        const float BossScale = 1.45f;

        [MenuItem("GameObject/Enemies/Souls Boss (Iron Warden)", false, 10)]
        static void Create()
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPrefab);

            if (model == null)
            {
                EditorUtility.DisplayDialog("Souls Boss", "Could not find the greatsword character:\n" + ModelPrefab, "OK");
                return;
            }

            if (!AssetDatabase.IsValidFolder(OutFolder))
                AssetDatabase.CreateFolder("Assets/BodyCam FPS", "Boss");

            AnimatorController controller = BuildController();

            if (controller == null)
                return;

            Material armour = BuildArmourMaterial();

            // ---- root: AI, navigation, body collider ----
            GameObject root = new GameObject("Iron Warden (Boss)");
            Undo.RegisterCreatedObjectUndo(root, "Create Souls Boss");

            NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.45f * BossScale;
            agent.height = 1.8f * BossScale;
            agent.speed = 4.6f;
            agent.angularSpeed = 0f;      // SoulsBoss turns it
            agent.acceleration = 24f;
            agent.stoppingDistance = 1.5f;
            agent.autoBraking = true;

            CapsuleCollider body = root.AddComponent<CapsuleCollider>();
            body.radius = 0.38f * BossScale;
            body.height = 1.8f * BossScale;
            body.center = new Vector3(0f, body.height * 0.5f, 0f);

            AudioSource audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.minDistance = 3f;
            audio.maxDistance = 40f;

            // ---- model ----
            GameObject modelGo = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(modelGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            modelGo.name = "Model";
            modelGo.transform.SetParent(root.transform, false);
            modelGo.transform.localPosition = Vector3.zero;
            modelGo.transform.localRotation = Quaternion.identity;
            modelGo.transform.localScale = Vector3.one * BossScale;

            Animator animator = modelGo.GetComponentInChildren<Animator>();

            if (animator == null)
                animator = modelGo.AddComponent<Animator>();

            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;   // the blade hitbox must move off-screen too

            // The demo character's own colliders would block the boss's body collider and hitbox.
            // Its scripts stay: SpineProxy is needed for the upper-body guard layer to look right.
            foreach (Collider c in modelGo.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(c);

            // ---- armour: every renderer except the sword ----
            Transform sword = FindSword(modelGo.transform);

            foreach (Renderer r in modelGo.GetComponentsInChildren<Renderer>(true))
            {
                if (sword != null && r.transform.IsChildOf(sword))
                    continue;

                r.sharedMaterials = Enumerable.Repeat(armour, r.sharedMaterials.Length).ToArray();
            }

            // ---- blade hitbox ----
            EnemyHitbox hitbox = sword != null ? BuildBladeHitbox(sword) : null;

            if (hitbox == null)
                Debug.LogWarning("[Souls Boss] No sword found on the model: the boss will use its hit wedge instead of a blade hitbox.");

            // ---- lock-on point at the chest ----
            GameObject lockPoint = new GameObject("LockOnPoint");
            lockPoint.transform.SetParent(root.transform, false);

            Transform chest = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Chest) : null;

            if (chest != null)
                lockPoint.transform.SetParent(chest, true);

            lockPoint.transform.position = chest != null ? chest.position : root.transform.position + Vector3.up * 1.35f * BossScale;

            // ---- AI ----
            SoulsBoss boss = root.AddComponent<SoulsBoss>();
            boss.animator = animator;
            boss.modelRoot = modelGo.transform;
            boss.audioSource = audio;
            boss.weaponHitboxes = hitbox != null ? new[] { hitbox } : new EnemyHitbox[0];

            // ---- place it in front of the scene camera, on the NavMesh ----
            Vector3 position = Vector3.zero;
            SceneView view = SceneView.lastActiveSceneView;

            if (view != null)
                position = view.pivot;

            if (NavMesh.SamplePosition(position, out NavMeshHit hit, 10f, NavMesh.AllAreas))
                position = hit.position;
            else
                Debug.LogWarning("[Souls Boss] No NavMesh near the scene view: move the boss onto your NavMesh (or bake one).");

            root.transform.position = position;

            // ---- save as a prefab and keep the scene copy linked ----
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, PrefabPath, InteractionMode.UserAction);
            Selection.activeGameObject = root;

            Debug.Log($"[Souls Boss] Created \"{root.name}\" (prefab: {PrefabPath}, animator: {ControllerPath}).", root);
        }

        // ================================================================ animator

        static AnimatorController BuildController()
        {
            // Reuse it: other bosses in the scene already point at it. Delete the file to rebuild it.
            AnimatorController existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);

            if (existing != null)
                return existing;

            AnimationClip idle = Clip(Anim + "Combat/2H/HumanM@CombatIdle2H01.fbx");
            AnimationClip slashR = Clip(Anim + "Combat/1H/HumanM@Attack1H01_R.fbx");
            AnimationClip slashL = Clip(Anim + "Combat/1H/HumanM@Attack1H01_L.fbx");
            AnimationClip overhead = Clip(Anim + "Combat/2H/HumanM@Attack2H01.fbx");
            AnimationClip thrust = Clip(Anim + "Combat/Polearm/HumanM@AttackPolearm01.fbx");
            AnimationClip shove = Clip(Anim + "Combat/Shield/HumanM@AttackShield01.fbx");
            AnimationClip damage = Clip(Anim + "Combat/HumanM@CombatDamage01.fbx");
            AnimationClip death = Clip(Anim + "Combat/HumanM@Death01.fbx");
            AnimationClip hold = Clip(HoldPose);

            string run = Anim + "Movement/Run/HumanM@Run01_";
            string strafe = Anim + "Movement/Strafe/StrafeRun/HumanM@StrafeRun01_";

            AnimationClip fwd = Clip(run + "Forward.fbx");
            AnimationClip back = Clip(run + "Backward.fbx");
            AnimationClip fwdL = Clip(run + "ForwardLeft.fbx");
            AnimationClip fwdR = Clip(run + "ForwardRight.fbx");
            AnimationClip backL = Clip(run + "BackwardLeft.fbx");
            AnimationClip backR = Clip(run + "BackwardRight.fbx");
            AnimationClip left = Clip(strafe + "Left.fbx");
            AnimationClip right = Clip(strafe + "Right.fbx");

            if (new[] { idle, slashR, slashL, overhead, thrust, shove, damage, death, fwd, back, left, right }.Any(c => c == null))
            {
                EditorUtility.DisplayDialog("Souls Boss", "Some animation clips of the Human Melee Animations pack are missing. See the Console.", "OK");
                return null;
            }

            AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            ctrl.AddParameter("MoveX", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("MoveZ", AnimatorControllerParameterType.Float);
            AddFloat(ctrl, "MoveAnimSpeed", 1f);
            AddFloat(ctrl, "AttackSpeed", 1f);

            foreach (string t in new[] { "Slash_R", "Slash_L", "Overhead", "Thrust", "Shove", "Stagger", "Die" })
                ctrl.AddParameter(t, AnimatorControllerParameterType.Trigger);

            AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

            // Locomotion: guard idle in the middle, run / strafe clips around it, slowed down for prowling.
            AnimatorState loco = ctrl.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = "MoveX";
            tree.blendParameterY = "MoveZ";
            tree.AddChild(idle, Vector2.zero);
            tree.AddChild(fwd, new Vector2(0f, 1f));
            tree.AddChild(back, new Vector2(0f, -1f));
            tree.AddChild(left, new Vector2(-1f, 0f));
            tree.AddChild(right, new Vector2(1f, 0f));
            if (fwdL != null) tree.AddChild(fwdL, new Vector2(-0.7f, 0.7f));
            if (fwdR != null) tree.AddChild(fwdR, new Vector2(0.7f, 0.7f));
            if (backL != null) tree.AddChild(backL, new Vector2(-0.7f, -0.7f));
            if (backR != null) tree.AddChild(backR, new Vector2(0.7f, -0.7f));

            loco.speedParameterActive = true;
            loco.speedParameter = "MoveAnimSpeed";
            sm.defaultState = loco;

            AddAttack(sm, loco, "Slash_R", slashR);
            AddAttack(sm, loco, "Slash_L", slashL);
            AddAttack(sm, loco, "Overhead", overhead);
            AddAttack(sm, loco, "Thrust", thrust);
            AddAttack(sm, loco, "Shove", shove);

            // Stagger: the hit reaction played slowly, a long reel.
            AnimatorState stagger = sm.AddState("Stagger");
            stagger.motion = damage;
            stagger.speed = 0.45f;
            AnyStateTo(sm, stagger, "Stagger", 0.08f, true);
            AnimatorStateTransition staggerBack = stagger.AddTransition(loco);
            staggerBack.hasExitTime = true;
            staggerBack.exitTime = 0.95f;
            staggerBack.duration = 0.3f;

            AnimatorState die = sm.AddState("Die");
            die.motion = death;
            die.speed = 0.7f;
            AnyStateTo(sm, die, "Die", 0.15f, false);

            // Guard layer: keeps the greatsword in a two-handed hold on the upper body while walking.
            AvatarMask mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperMask);

            if (hold != null && mask != null)
            {
                AnimatorStateMachine guardSm = new AnimatorStateMachine { name = "Guard", hideFlags = HideFlags.HideInHierarchy };
                AssetDatabase.AddObjectToAsset(guardSm, ctrl);

                AnimatorState holdState = guardSm.AddState("Hold 2H");
                holdState.motion = hold;
                guardSm.defaultState = holdState;

                ctrl.AddLayer(new AnimatorControllerLayer
                {
                    name = "Guard",
                    stateMachine = guardSm,
                    avatarMask = mask,
                    blendingMode = AnimatorLayerBlendingMode.Override,
                    defaultWeight = 1f
                });
            }
            else
            {
                Debug.LogWarning("[Souls Boss] Two-handed hold pose or upper body mask not found: the arms will swing while it walks.");
            }

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        internal static void AddAttack(AnimatorStateMachine sm, AnimatorState loco, string trigger, AnimationClip clip)
        {
            AnimatorState s = sm.AddState(trigger);
            s.motion = clip;
            s.speedParameterActive = true;
            s.speedParameter = "AttackSpeed";

            AnyStateTo(sm, s, trigger, 0.1f, true);   // combos cut into the next swing

            AnimatorStateTransition back = s.AddTransition(loco);
            back.hasExitTime = true;
            back.exitTime = 0.92f;
            back.duration = 0.25f;
        }

        internal static void AnyStateTo(AnimatorStateMachine sm, AnimatorState target, string trigger, float duration, bool toSelf)
        {
            AnimatorStateTransition t = sm.AddAnyStateTransition(target);
            t.AddCondition(AnimatorConditionMode.If, 0f, trigger);
            t.hasExitTime = false;
            t.hasFixedDuration = true;
            t.duration = duration;
            t.canTransitionToSelf = toSelf;
        }

        internal static void AddFloat(AnimatorController ctrl, string name, float value)
        {
            ctrl.AddParameter(new AnimatorControllerParameter
            {
                name = name,
                type = AnimatorControllerParameterType.Float,
                defaultFloat = value
            });
        }

        internal static AnimationClip Clip(string path)
        {
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));

            if (clip == null)
                Debug.LogWarning("[Souls Boss] Animation clip not found: " + path);

            return clip;
        }

        // ================================================================ armour

        static Material BuildArmourMaterial()
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);

            if (mat != null)
                return mat;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");

            if (shader == null)
                shader = Shader.Find("Standard");

            mat = new Material(shader) { name = "IronWarden_Armour" };

            // Dark, worn iron.
            Color iron = new Color(0.13f, 0.125f, 0.12f);
            mat.SetColor("_BaseColor", iron);
            mat.SetColor("_Color", iron);
            mat.SetFloat("_Metallic", 0.8f);
            mat.SetFloat("_Smoothness", 0.32f);
            mat.SetFloat("_Glossiness", 0.32f);

            // Emission on (black) so the phase-2 glow can light it up.
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

            AssetDatabase.CreateAsset(mat, MaterialPath);
            return mat;
        }

        // ================================================================ sword & hitbox

        static Transform FindSword(Transform root)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.IndexOf("Greatsword", System.StringComparison.OrdinalIgnoreCase) >= 0
                    && t.GetComponentInChildren<Renderer>(true) != null)
                    return t;
            }

            return null;
        }

        /// <summary>A capsule along the sword's longest axis, a bit thicker than the blade so fast swings don't skip it.</summary>
        static EnemyHitbox BuildBladeHitbox(Transform sword)
        {
            Renderer r = sword.GetComponentInChildren<Renderer>(true);
            Mesh mesh = null;

            if (r is SkinnedMeshRenderer smr)
                mesh = smr.sharedMesh;
            else if (r != null && r.TryGetComponent(out MeshFilter mf))
                mesh = mf.sharedMesh;

            if (mesh == null)
                return null;

            Bounds b = mesh.bounds;   // in the renderer's local space
            Vector3 size = b.size;
            int axis = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);
            float length = size[axis];
            float thickness = Mathf.Max(size[(axis + 1) % 3], size[(axis + 2) % 3]);

            GameObject go = new GameObject("BladeHitbox");
            go.transform.SetParent(r.transform, false);

            CapsuleCollider capsule = go.AddComponent<CapsuleCollider>();
            capsule.direction = axis;
            capsule.center = b.center;
            capsule.height = length;

            // At least ~12 cm thick in the world.
            float worldScale = Mathf.Max(r.transform.lossyScale.x, 0.0001f);
            capsule.radius = Mathf.Max(thickness * 0.5f + 0.05f / worldScale, 0.06f / worldScale);
            capsule.isTrigger = true;

            EnemyHitbox hitbox = go.AddComponent<EnemyHitbox>();
            return hitbox;
        }
    }
}
