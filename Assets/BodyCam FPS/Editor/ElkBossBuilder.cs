using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.AI;

namespace PurgeFPS
{
    /// <summary>
    /// GameObject > Enemies > Souls Boss (Antlered Hollow)
    /// Builds the second boss from Assets/3D Assets/Monster/elk.fbx: a tall, fast beast that fights
    /// with its claws and antlers. The elk has a Mixamo humanoid rig, so it is imported as Humanoid and
    /// animated with its own generated clips (ElkAnimationBaker). Saved as a prefab in Assets/BodyCam FPS/Boss.
    /// </summary>
    public static class ElkBossBuilder
    {
        public const string ModelPath = "Assets/3D Assets/Monster/elk.fbx";
        const string TexturePath = "Assets/3D Assets/Monster/elk.png";

        const string OutFolder = "Assets/BodyCam FPS/Boss";
        const string ControllerPath = OutFolder + "/AntleredHollow.controller";
        const string MaterialPath = OutFolder + "/AntleredHollow_Hide.mat";
        const string PrefabPath = OutFolder + "/Antlered Hollow.prefab";

        /// <summary>World height of the boss, antlers included.</summary>
        const float TargetHeight = 3.4f;

        [MenuItem("GameObject/Enemies/Souls Boss (Antlered Hollow)", false, 11)]
        static void Create()
        {
            if (!EnsureHumanoid())
                return;

            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);

            if (model == null)
            {
                EditorUtility.DisplayDialog("Souls Boss", "Could not find the elk model:\n" + ModelPath, "OK");
                return;
            }

            if (!AssetDatabase.IsValidFolder(OutFolder))
                AssetDatabase.CreateFolder("Assets/BodyCam FPS", "Boss");

            AnimatorController controller = BuildController();

            if (controller == null)
                return;

            Material hide = BuildMaterial();

            // ---- model first, so its size can drive the rest ----
            GameObject root = new GameObject("Antlered Hollow (Boss)");
            Undo.RegisterCreatedObjectUndo(root, "Create Souls Boss");

            GameObject modelGo = (GameObject)PrefabUtility.InstantiatePrefab(model);
            PrefabUtility.UnpackPrefabInstance(modelGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            modelGo.name = "Model";
            modelGo.transform.SetParent(root.transform, false);
            modelGo.transform.localPosition = Vector3.zero;
            modelGo.transform.localRotation = Quaternion.identity;
            modelGo.transform.localScale = Vector3.one;

            foreach (Collider c in modelGo.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(c);

            // Scale to the target height and stand it on the ground.
            Bounds bounds = RendererBounds(modelGo);

            if (bounds.size.y > 0.001f)
            {
                float scale = TargetHeight / bounds.size.y;
                modelGo.transform.localScale = Vector3.one * scale;
                bounds = RendererBounds(modelGo);
                modelGo.transform.localPosition = new Vector3(0f, root.transform.position.y - bounds.min.y, 0f);
            }

            foreach (Renderer r in modelGo.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterials = Enumerable.Repeat(hide, r.sharedMaterials.Length).ToArray();

                // Skinned bounds don't grow with the animation; keep the boss from popping out at screen edges.
                if (r is SkinnedMeshRenderer smr)
                    smr.updateWhenOffscreen = true;
            }

            Animator animator = modelGo.GetComponentInChildren<Animator>();

            if (animator == null)
                animator = modelGo.AddComponent<Animator>();

            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            if (!animator.isHuman)
                Debug.LogWarning("[Souls Boss] The elk's Animator has no humanoid avatar: check elk.fbx > Rig > Animation Type = Humanoid.");

            // ---- root: navigation, body, sound ----
            float width = TargetHeight * 0.17f;

            NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
            agent.radius = width;
            agent.height = TargetHeight;
            agent.speed = 6f;
            agent.angularSpeed = 0f;      // SoulsBoss turns it
            agent.acceleration = 30f;
            agent.stoppingDistance = 1.5f;
            agent.autoBraking = true;

            CapsuleCollider body = root.AddComponent<CapsuleCollider>();
            body.radius = width;
            body.height = TargetHeight * 0.9f;
            body.center = new Vector3(0f, body.height * 0.5f, 0f);

            AudioSource audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 1f;
            audio.minDistance = 3f;
            audio.maxDistance = 45f;

            // ---- hitboxes: both hands (claws) and the head (antlers) ----
            var hitboxes = new List<EnemyHitbox>();

            if (animator.isHuman)
            {
                AddHitbox(hitboxes, animator.GetBoneTransform(HumanBodyBones.RightHand), "ClawHitbox_R", 0.65f, 0.25f);
                AddHitbox(hitboxes, animator.GetBoneTransform(HumanBodyBones.LeftHand), "ClawHitbox_L", 0.65f, 0.25f);
                AddHitbox(hitboxes, animator.GetBoneTransform(HumanBodyBones.Head), "AntlerHitbox", 1f, 0.6f);
            }

            if (hitboxes.Count == 0)
                Debug.LogWarning("[Souls Boss] No hand/head bones found: the boss will use its hit wedge instead of hitboxes.");

            // ---- lock-on point ----
            GameObject lockPoint = new GameObject("LockOnPoint");
            lockPoint.transform.SetParent(root.transform, false);
            Transform chest = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Chest) : null;

            if (chest != null)
                lockPoint.transform.SetParent(chest, true);

            lockPoint.transform.position = chest != null ? chest.position : root.transform.position + Vector3.up * TargetHeight * 0.65f;

            // ---- AI ----
            SoulsBoss boss = root.AddComponent<SoulsBoss>();
            Configure(boss);
            boss.animator = animator;
            boss.modelRoot = modelGo.transform;
            boss.audioSource = audio;
            boss.weaponHitboxes = hitboxes.ToArray();

            // ---- place it on the NavMesh in front of the scene camera ----
            Vector3 position = Vector3.zero;
            SceneView view = SceneView.lastActiveSceneView;

            if (view != null)
                position = view.pivot;

            if (NavMesh.SamplePosition(position, out NavMeshHit hit, 10f, NavMesh.AllAreas))
                position = hit.position;
            else
                Debug.LogWarning("[Souls Boss] No NavMesh near the scene view: move the boss onto your NavMesh (or bake one).");

            root.transform.position = position;

            PrefabUtility.SaveAsPrefabAssetAndConnect(root, PrefabPath, InteractionMode.UserAction);
            Selection.activeGameObject = root;

            Debug.Log($"[Souls Boss] Created \"{root.name}\" (prefab: {PrefabPath}, animator: {ControllerPath}).", root);
        }

        // ================================================================ import

        /// <summary>The elk has a Mixamo rig: as Humanoid it can play the melee pack's clips.</summary>
        static bool EnsureHumanoid()
        {
            ModelImporter importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;

            if (importer == null)
            {
                EditorUtility.DisplayDialog("Souls Boss", "Could not find the elk model:\n" + ModelPath, "OK");
                return false;
            }

            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.SaveAndReimport();
            }

            return true;
        }

        static Bounds RendererBounds(GameObject go)
        {
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);

            if (renderers.Length == 0)
                return new Bounds(go.transform.position, Vector3.zero);

            Bounds b = renderers[0].bounds;

            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);

            return b;
        }

        // ================================================================ hitboxes

        /// <summary>A trigger sphere on a bone, 'worldRadius' metres, pushed 'forwardOffset' metres out along the bone.</summary>
        static void AddHitbox(List<EnemyHitbox> list, Transform bone, string name, float worldRadius, float forwardOffset)
        {
            if (bone == null)
                return;

            GameObject go = new GameObject(name);
            go.transform.SetParent(bone, false);

            float scale = Mathf.Max(bone.lossyScale.x, 0.0001f);

            // Hands: past the palm toward the fingers. Head: up into the antlers. Both are the bone's
            // direction away from its parent, which works whatever axes the rig uses.
            Vector3 along = bone.parent != null ? (bone.position - bone.parent.position).normalized : Vector3.up;
            go.transform.position = bone.position + along * forwardOffset;

            SphereCollider sphere = go.AddComponent<SphereCollider>();
            sphere.radius = worldRadius / scale;
            sphere.isTrigger = true;

            list.Add(go.AddComponent<EnemyHitbox>());
        }

        // ================================================================ material

        static Material BuildMaterial()
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);

            if (mat != null)
                return mat;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit");

            if (shader == null)
                shader = Shader.Find("Standard");

            mat = new Material(shader) { name = "AntleredHollow_Hide" };

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);

            if (tex != null)
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetTexture("_MainTex", tex);
            }

            // A little darker and dead-looking than the texture.
            Color tint = new Color(0.78f, 0.74f, 0.7f);
            mat.SetColor("_BaseColor", tint);
            mat.SetColor("_Color", tint);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.15f);
            mat.SetFloat("_Glossiness", 0.15f);

            // Emission on (black) so the phase-2 glow can light it up.
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

            AssetDatabase.CreateAsset(mat, MaterialPath);
            return mat;
        }

        // ================================================================ animator

        /// <summary>Bakes the elk's clips and (re)builds its controller in place, so existing bosses keep working.</summary>
        static AnimatorController BuildController()
        {
            Dictionary<string, AnimationClip> clips = ElkAnimationBaker.BakeAll(ModelPath);

            if (clips == null)
                return null;

            AnimatorController ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);

            if (ctrl == null)
            {
                ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            }
            else
            {
                // Clear the old setup (it used the human melee clips).
                foreach (AnimatorControllerParameter p in ctrl.parameters)
                    ctrl.RemoveParameter(p);

                while (ctrl.layers.Length > 1)
                    ctrl.RemoveLayer(ctrl.layers.Length - 1);

                AnimatorStateMachine old = ctrl.layers[0].stateMachine;

                foreach (AnimatorStateTransition t in old.anyStateTransitions)
                    old.RemoveAnyStateTransition(t);

                foreach (ChildAnimatorState cs in old.states)
                    old.RemoveState(cs.state);

                foreach (BlendTree bt in AssetDatabase.LoadAllAssetsAtPath(ControllerPath).OfType<BlendTree>())
                    Object.DestroyImmediate(bt, true);
            }

            ctrl.AddParameter("MoveX", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("MoveZ", AnimatorControllerParameterType.Float);
            SoulsBossBuilder.AddFloat(ctrl, "MoveAnimSpeed", 1f);
            SoulsBossBuilder.AddFloat(ctrl, "AttackSpeed", 1f);

            string[] attacks = { "Slash_R", "Slash_L", "Overhead", "Thrust", "Shove", "Pounce", "Roar" };

            foreach (string t in attacks.Concat(new[] { "Stagger", "Die" }))
                ctrl.AddParameter(t, AnimatorControllerParameterType.Trigger);

            AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

            AnimatorState loco = ctrl.CreateBlendTreeInController("Locomotion", out BlendTree tree, 0);
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = "MoveX";
            tree.blendParameterY = "MoveZ";
            tree.AddChild(clips["Idle"], Vector2.zero);
            tree.AddChild(clips["RunF"], new Vector2(0f, 1f));
            tree.AddChild(clips["RunB"], new Vector2(0f, -1f));
            tree.AddChild(clips["RunL"], new Vector2(-1f, 0f));
            tree.AddChild(clips["RunR"], new Vector2(1f, 0f));

            loco.speedParameterActive = true;
            loco.speedParameter = "MoveAnimSpeed";
            sm.defaultState = loco;

            foreach (string a in attacks)
                SoulsBossBuilder.AddAttack(sm, loco, a, clips[a]);

            AnimatorState stagger = sm.AddState("Stagger");
            stagger.motion = clips["Stagger"];
            SoulsBossBuilder.AnyStateTo(sm, stagger, "Stagger", 0.08f, true);
            AnimatorStateTransition staggerBack = stagger.AddTransition(loco);
            staggerBack.hasExitTime = true;
            staggerBack.exitTime = 0.95f;
            staggerBack.duration = 0.3f;

            AnimatorState die = sm.AddState("Die");
            die.motion = clips["Die"];
            SoulsBossBuilder.AnyStateTo(sm, die, "Die", 0.15f, false);

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        // ================================================================ stats & moveset

        static void Configure(SoulsBoss b)
        {
            b.bossName = "The Antlered Hollow";
            b.defeatedText = "PREY FELLED";

            // Less health and poise than the Warden, but faster and relentless.
            b.maxHealth = 1300f;
            b.maxPoise = 110f;
            b.poiseRegenDelay = 4f;
            b.poiseRegenRate = 35f;
            b.staggerDuration = 2.2f;
            b.parryStaggerDuration = 2f;

            // Hide and flesh: blades bite deeper, bullets do more than on armour.
            b.slicingMultiplier = 1.15f;
            b.punctureMultiplier = 1f;
            b.impactMultiplier = 0.9f;
            b.firearmMultiplier = 0.8f;

            b.phase2SpeedMultiplier = 1.25f;
            b.phase2PauseMultiplier = 0.5f;
            b.phase2Glow = new Color(0.35f, 0.75f, 1.4f);   // cold, ghostly
            b.minTimeBetweenHits = 1.15f;

            b.phaseShiftSlam = new BossAttackStep
            {
                trigger = "Roar", clipLength = RoarLen, animSpeed = 0.9f,
                trackUntil = 0.2f, hitStart = 0.42f, hitEnd = 0.5f, chainAt = 0.65f,
                damage = 0f, lungeDistance = 0f,
                shockwaveRadius = 6.5f, shockwaveDamage = 30f, impactShake = 3f,
                launchesPlayer = true, launchSpeed = 8f, launchUpSpeed = 4f, knockdownTime = 1.2f
            };

            b.aggroRange = 18f;
            b.runSpeed = 6.2f;
            b.prowlSpeed = 2.6f;
            b.turnSpeed = 170f;
            b.trackingTurnSpeed = 230f;
            b.runAnimReferenceSpeed = 6.2f;   // ground speed the baked lope matches at normal playback

            // Prowls like a predator: lots of circling and stalking, almost never stands still.
            b.prowlDistance = new Vector2(3.2f, 5.5f);
            b.prowlDuration = new Vector2(0.3f, 0.8f);
            b.circleWeight = 4f;
            b.stalkWeight = 2.5f;
            b.stareWeight = 0.3f;
            b.backOffWeight = 0.6f;
            b.punishDistance = 3f;
            b.followUpChance = 0.7f;
            b.chaseDistance = 7f;
            b.maxSameMoveInRow = 2;

            b.guardLayerName = "";
            b.moves = Moves();
        }

        // Lengths of the baked clips (ElkAnimationBaker). Hit timings below are fractions of these.
        const float Claw = ElkAnimationBaker.ClawLength, Smash_ = ElkAnimationBaker.SmashLength,
                    GoreLen = ElkAnimationBaker.GoreLength, Butt = ElkAnimationBaker.ButtLength,
                    PounceLen = ElkAnimationBaker.PounceLength, RoarLen = ElkAnimationBaker.RoarLength;

        static BossAttackStep ClawR(float dmg, float speed = 1.2f, float lunge = 2f) => new BossAttackStep
        {
            trigger = "Slash_R", clipLength = Claw, animSpeed = speed,
            trackUntil = 0.15f, hitStart = 0.33f, hitEnd = 0.55f, chainAt = 0.62f,
            damage = dmg, hitRange = 3.2f, hitAngle = 120f,
            // A short hop forward into the swipe (stops short of the player).
            lungeDistance = lunge, lungeToPlayer = true, leapHeight = 0.35f
        };

        static BossAttackStep ClawL(float dmg, float speed = 1.2f, float lunge = 2f) => new BossAttackStep
        {
            trigger = "Slash_L", clipLength = Claw, animSpeed = speed,
            trackUntil = 0.15f, hitStart = 0.33f, hitEnd = 0.55f, chainAt = 0.62f,
            damage = dmg, hitRange = 3.2f, hitAngle = 120f,
            // A short hop forward into the swipe (stops short of the player).
            lungeDistance = lunge, lungeToPlayer = true, leapHeight = 0.35f
        };

        static BossAttackStep Smash(float dmg, float speed = 1f) => new BossAttackStep
        {
            trigger = "Overhead", clipLength = Smash_, animSpeed = speed,
            trackUntil = 0.3f, hitStart = 0.45f, hitEnd = 0.58f, chainAt = 0.72f,
            damage = dmg, hitRange = 3.4f, hitAngle = 70f, lungeDistance = 1f,
            shockwaveRadius = 2.2f, shockwaveDamage = dmg * 0.4f, impactShake = 1.6f
        };

        static BossAttackStep Pounce(float dmg) => new BossAttackStep
        {
            trigger = "Pounce", clipLength = PounceLen, animSpeed = 1f,
            trackUntil = 0.25f, hitStart = 0.42f, hitEnd = 0.56f, chainAt = 0.72f,
            damage = dmg, hitRange = 3.4f, hitAngle = 80f,
            lungeDistance = 11f, lungeToPlayer = true, leapHeight = 3.2f,
            shockwaveRadius = 3f, shockwaveDamage = dmg * 0.5f, impactShake = 2.2f,
            launchesPlayer = true, launchSpeed = 6f, launchUpSpeed = 4f, knockdownTime = 1.2f
        };

        static BossAttackStep Gore(float dmg, float lunge = 9f) => new BossAttackStep
        {
            trigger = "Thrust", clipLength = GoreLen, animSpeed = 1.1f,
            trackUntil = 0.25f, hitStart = 0.35f, hitEnd = 0.58f, chainAt = 0.68f,
            trackingTurnMultiplier = 1.3f,
            damage = dmg, hitRange = 3.2f, hitAngle = 50f, lungeDistance = lunge, lungeToPlayer = true,
            launchesPlayer = true, launchSpeed = 8f, launchUpSpeed = 3f, knockdownTime = 1f
        };

        static List<BossMove> Moves()
        {
            return new List<BossMove>
            {
                new BossMove
                {
                    name = "Rending Claws", weight = 3.5f, maxRange = 3.4f, continueChance = 0.75f, extraRecovery = 0.25f,
                    steps = new List<BossAttackStep> { ClawR(24f), ClawL(24f), ClawR(26f) }
                },
                new BossMove
                {
                    name = "Hammering Fists", weight = 2f, maxRange = 3.6f, cooldown = 3f, extraRecovery = 0.35f,
                    steps = new List<BossAttackStep> { Smash(50f) }
                },
                new BossMove
                {
                    name = "Antler Butt", weight = 2.5f, maxRange = 2.6f, condition = BossMoveCondition.PlayerClose,
                    cooldown = 4f, extraRecovery = 0.1f,
                    steps = new List<BossAttackStep>
                    {
                        new BossAttackStep
                        {
                            trigger = "Shove", clipLength = Butt, animSpeed = 1.1f,
                            trackUntil = 0.18f, hitStart = 0.31f, hitEnd = 0.52f, chainAt = 0.6f,
                            damage = 20f, hitRange = 2.6f, hitAngle = 90f, lungeDistance = 0.6f,
                            launchesPlayer = true, launchSpeed = 6f, launchUpSpeed = 2.5f, knockdownTime = 0.9f
                        }
                    }
                },
                new BossMove
                {
                    name = "Goring Charge", weight = 2.5f, minRange = 4f, maxRange = 11f, gapCloser = true,
                    cooldown = 3.5f, extraRecovery = 0.35f,
                    steps = new List<BossAttackStep> { Gore(42f) }
                },
                new BossMove
                {
                    name = "Pounce", weight = 1.5f, minRange = 6f, maxRange = 14f, gapCloser = true,
                    cooldown = 6f, extraRecovery = 0.4f,
                    steps = new List<BossAttackStep> { Pounce(50f) }
                },
                new BossMove
                {
                    name = "Wheeling Rake", weight = 4f, maxRange = 3.6f, condition = BossMoveCondition.PlayerBehind,
                    cooldown = 2f, extraRecovery = 0.2f,
                    steps = new List<BossAttackStep>
                    {
                        new BossAttackStep
                        {
                            trigger = "Slash_L", clipLength = Claw, animSpeed = 1.15f,
                            trackUntil = 0.3f, hitStart = 0.33f, hitEnd = 0.55f, chainAt = 0.62f,
                            trackingTurnMultiplier = 3f,
                            damage = 28f, hitRange = 3.4f, hitAngle = 220f, lungeDistance = 0.4f
                        }
                    }
                },

                // ---- phase 2 ----
                new BossMove
                {
                    name = "Feral Frenzy", weight = 3f, maxRange = 3.6f, phase = BossPhaseUse.Phase2Only,
                    continueChance = 0.85f, extraRecovery = 0.4f,
                    steps = new List<BossAttackStep>
                    {
                        ClawR(22f, 1.3f), ClawL(22f, 1.3f), ClawR(22f, 1.3f), ClawL(22f, 1.3f), ClawR(22f, 1.3f), Smash(48f, 1.1f)
                    }
                },
                new BossMove
                {
                    name = "Charge and Rake", weight = 2.5f, minRange = 4f, maxRange = 11f, gapCloser = true,
                    phase = BossPhaseUse.Phase2Only, cooldown = 4f, continueChance = 0.8f, extraRecovery = 0.4f,
                    steps = new List<BossAttackStep> { Gore(40f), ClawR(24f, 1.3f), ClawL(24f, 1.3f) }
                },
                new BossMove
                {
                    name = "Hunting Pounces", weight = 2f, minRange = 5f, maxRange = 15f, gapCloser = true,
                    phase = BossPhaseUse.Phase2Only, cooldown = 8f, continueChance = 0.7f, extraRecovery = 0.5f,
                    steps = new List<BossAttackStep> { Pounce(45f), Pounce(50f) }
                },
            };
        }
    }
}
