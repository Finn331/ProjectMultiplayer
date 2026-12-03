using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(200)]
public class PlayerAxeCombat : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Animator animator;
    [SerializeField] private Camera playerCamera;
    [SerializeField] private Transform axeRoot;
    [SerializeField] private Transform axeTip;
    [SerializeField] private Button attackButton;

    [Header("Axe Equip")]
    [SerializeField] private bool requireAxeEquipped = true;
    [SerializeField] private bool startAxeEquipped = false;
    [SerializeField] private bool autoDetectAxeRootByName = true;
    [SerializeField] private string axeNameContains = "axe";
    [SerializeField] private string axeTipNameContains = "tip";
    [SerializeField] private bool autoSpawnFallbackAxeIfMissing = true;
    [SerializeField] private Transform rightHandBone;
    [SerializeField] private GameObject fallbackAxePrefab;
    [SerializeField] private string fallbackAxeResourcesPath = "Prefabs/axe";
    [SerializeField] private Vector3 fallbackAxeLocalPosition = new Vector3(0.034f, 0.103f, -0.028f);
    [SerializeField] private Vector3 fallbackAxeLocalEuler = new Vector3(63.000f, 0.000f, 88.854f);
    [SerializeField] private Vector3 fallbackAxeLocalScale = new Vector3(0.8f, 0.8f, 0.8f);
    [Tooltip("Offset kapak di tangan kanan saat mode DUA tangan (selaras dengan pegangan kanan 1H supaya tanpa lompatan).")]
    [SerializeField] private Vector3 twoHandedAxeLocalPosition = new Vector3(0.034f, 0.103f, -0.028f);
    [SerializeField] private Vector3 twoHandedAxeLocalEuler = new Vector3(63.000f, 0.000f, 88.854f);

    [Header("Attack Timing")]
    [SerializeField] private float attackCooldownSeconds = 0.58f;
    [SerializeField] private float hitDelaySeconds = 0.18f;

    [Header("Hit Detection")]
    [SerializeField] private float hitDistance = 1.4f;
    [SerializeField] private float hitRadius = 0.1f;
    [SerializeField] private LayerMask hittableLayers = ~0;
    [SerializeField] private bool debugDrawHitRay;

    [Header("Melee Assist")]
    [SerializeField] private bool enableTreeMeleeAssist = true;
    [SerializeField] private float fallbackCameraHitDistance = 2.4f;
    [SerializeField] private float treeMeleeAssistRadius = 1.9f;
    [SerializeField, Range(-1f, 1f)] private float treeMeleeAssistForwardDot = -0.2f;
    [SerializeField] private bool logHitDebug;

    [Header("Terrain Tree Assist")]
    [SerializeField] private bool enableTerrainTreeAssist = true;
    [SerializeField] private float terrainTreeAssistDistance = 2.25f;
    [SerializeField, Range(-1f, 1f)] private float terrainTreeAssistForwardDot = 0.15f;

    [Header("Damage")]
    [SerializeField] private float treeDamagePerHit = 1f;
    [SerializeField] private float animalDamagePerHit = 25f;
    [SerializeField] private float playerDamagePerHit = 10f;

    [Header("Animation")]
    [SerializeField] private string heavySwingStateName = "Standing Melee Attack Downward";
    [SerializeField] private string heavySwingTriggerName = "HeavyWeaponSwing";
    [Tooltip("KINEMATION FPSAnimationAsset overlay untuk ayunan kapak (rig SAS). Diputar via FPSPlayablesController.PlayAnimation; override state/trigger legacy.")]
    [SerializeField] private KINEMATION.FPSAnimationFramework.Runtime.Playables.FPSAnimationAsset swingOverlayAsset;
    [SerializeField] private string swingOverlayResourcesPath = "AxeSwing/A_Axe_Swing";
    [Tooltip("KINEMATION overlay pose memegang kapak dua tangan (rig SAS). Dipasang via IPlayablesController.PlayPose selama kapak dipegang, dilepas via StopAnimation.")]
    [SerializeField] private KINEMATION.FPSAnimationFramework.Runtime.Playables.FPSAnimationAsset holdOverlayAsset;
    [SerializeField] private string holdOverlayResourcesPath = "AxeSwing/A_Axe_Hold";
    [Tooltip("Overlay pose memegang kapak SATU tangan (dipakai bila mode dua tangan dimatikan).")]
    [SerializeField] private KINEMATION.FPSAnimationFramework.Runtime.Playables.FPSAnimationAsset holdOverlay1HAsset;
    [SerializeField] private string holdOverlay1HResourcesPath = "AxeSwing/A_Axe_Hold_1H";
    [Tooltip("false = pose satu tangan (selaras dengan ayunan 1H). true = pose dua tangan di gagang kapak.")]
    [SerializeField] private bool twoHandedHold = false;
    [SerializeField] private float swingCrossFadeSeconds = 0.08f;
    [SerializeField] private bool forceLocomotionExitFromSwing = true;
    [SerializeField, Range(0.4f, 1f)] private float swingExitNormalizedTime = 0.85f;
    [SerializeField] private float swingExitBlendSeconds = 0.1f;

    [Header("Locomotion Recovery")]
    [SerializeField] private string locomotionIdleStateName = "Idle";
    [SerializeField] private string locomotionWalkStateName = "Walk";
    [SerializeField] private string locomotionRunStateName = "Run";
    [SerializeField] private string locomotionFallStateName = "Fall";
    [SerializeField] private string speedParamName = "Speed";
    [SerializeField] private string isRunningParamName = "IsRunning";
    [SerializeField] private string isGroundedParamName = "IsGrounded";
    [SerializeField] private float walkSpeedThreshold = 0.1f;

    [Header("Attack Button")]
    [SerializeField] private bool autoBindAttackButton = true;
    [SerializeField] private bool autoCreateAttackButton = true;
    [SerializeField] private string attackButtonNameContains = "attack";
    [SerializeField] private string attackButtonLabel = "ATTACK";
    [SerializeField] private Vector2 attackButtonSize = new Vector2(150f, 90f);
    [SerializeField] private Vector2 attackButtonAnchorOffset = new Vector2(-260f, 120f);
    [SerializeField] private KeyCode keyboardAttackKey = KeyCode.F;
    [SerializeField] private bool allowKeyboardAttack = true;

    [Header("Rust Feel (Audio, Sway, Camera Punch, VFX)")]
    [SerializeField] private bool enableRustProceduralFeel = true;
    [SerializeField] private bool enableWoodChipParticles = true;
    [SerializeField] private AudioClip swingWhooshClip;
    [SerializeField] private AudioClip woodHitClip;
    [SerializeField] private AudioClip fleshHitClip;
    [SerializeField] private AudioClip drawAxeClip;
    [SerializeField, Range(0f, 1f)] private float swingWhooshVolume = 0.55f;
    [SerializeField, Range(0f, 1f)] private float woodHitVolume = 0.85f;
    [SerializeField, Range(0f, 1f)] private float drawVolume = 0.5f;

    [Header("Wall Clipping Prevention")]
    [SerializeField] private bool enableWallObstructionPullback = true;
    [SerializeField] private float wallCheckDistance = 0.72f;
    [SerializeField] private float wallCheckMinDistance = 0.28f;
    [SerializeField] private float wallCheckRadius = 0.11f;
    [SerializeField] private float wallPullbackMeters = 0.15f;

    private bool axeEquipped;
    private bool holdPoseApplied;
    private bool appliedTwoHandedHold;
    private bool restoreMaskAfterSwing;
    private Transform rightShoulderBone;
    private Demo.Scripts.Runtime.Character.FPSMovement cachedFpsMovement;
    private AudioSource axeAudioSource;
    private float equipDrawProgress = 1f;
    private bool isDrawingAxe;
    private float locomotionBobPhase;
    private float sprintCarryWeight;
    private float wallObstructionWeight;
    private readonly RaycastHit[] wallCheckHits = new RaycastHit[8];
    private Vector3 lookSwayAngles;
    private Vector3 prevCamForward;
    private bool hasPrevCamForward;
    private Vector3 armRecoilAngles;
    private Vector3 cameraPunchAngles;
    private Vector3 cameraPunchVelocity;
    private float swingActiveUntilTime;
    private Material sharedWoodChipMaterial;
    private bool attackButtonBound;
    private float nextAttackTime;
    private int heavySwingStateHash;
    private int heavySwingTriggerHash;
    private int locomotionIdleStateHash;
    private int locomotionWalkStateHash;
    private int locomotionRunStateHash;
    private int locomotionFallStateHash;
    private int speedParamHash;
    private int isRunningParamHash;
    private int isGroundedParamHash;
    private bool hasHeavySwingTriggerParam;
    private bool hasSpeedParam;
    private bool hasIsRunningParam;
    private bool hasIsGroundedParam;
    private Coroutine swingRecoveryRoutine;
    private int swingSequenceId;
    private float runtimeAttackCooldownMultiplier = 1f;
    private float runtimeTreeDamageMultiplier = 1f;
    private float runtimePlayerDamageMultiplier = 1f;
    private bool suppressFusionEquipNotify;

    public bool ControlsBlocked { get; set; }
    public Vector3 CurrentCameraPunchEuler => cameraPunchAngles;
    public float CurrentSprintCarryWeight => sprintCarryWeight;

    private void Awake()
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        if (playerCamera == null)
        {
            playerCamera = GetComponentInChildren<Camera>(true);
        }

        cachedFpsMovement = GetComponent<Demo.Scripts.Runtime.Character.FPSMovement>();
        this.EnsureAxeAudioSource();
        this.ResolveRustAudioClips();

        this.TryAutoDetectAxeReferences();
        if (startAxeEquipped)
        {
            this.EnsureAxeVisualSetup();
        }

        this.SetAxeEquipped(startAxeEquipped);
        this.CacheAnimationHashes();
    }

    private void OnEnable()
    {
        if (this.HasLocalAttackAuthority())
        {
            this.ResolveAttackButton();
            this.BindAttackButton();
            this.UpdateAttackButtonVisibility();
        }
    }

    private void OnDisable()
    {
        this.UnbindAttackButton();

        if (swingRecoveryRoutine != null)
        {
            StopCoroutine(swingRecoveryRoutine);
            swingRecoveryRoutine = null;
        }
    }

    private void Update()
    {
        if (this.IsAxeEquipped())
        {
            this.EnsureHoldPose();
        }

        if (!this.HasLocalAttackAuthority())
        {
            this.UpdateAttackButtonVisibility(false);
            return;
        }

        if (ControlsBlocked)
        {
            this.UpdateAttackButtonVisibility(false);
            return;
        }

        if (attackButton == null)
        {
            this.ResolveAttackButton();
        }

        this.BindAttackButton();

        this.UpdateAttackButtonVisibility(this.IsAxeEquipped());

        if (!this.IsAxeEquipped())
        {
            return;
        }

        if (allowKeyboardAttack && Input.GetKeyDown(keyboardAttackKey))
        {
            this.TryAttack();
        }
    }

    private void LateUpdate()
    {
        if (playerCamera == null)
        {
            playerCamera = GetComponentInChildren<Camera>(true);
        }

        bool localAuth = this.HasLocalAttackAuthority();
        if (localAuth && playerCamera != null && enableRustProceduralFeel)
        {
            this.UpdateAndApplyCameraPunch();
        }

        if (!this.IsAxeEquipped() || twoHandedHold || !localAuth || playerCamera == null)
        {
            hasPrevCamForward = false;
            return;
        }

        if (rightShoulderBone == null)
        {
            Transform searchRoot = animator != null ? animator.transform : transform;
            rightShoulderBone = this.FindChildTransformByName(searchRoot, "Right_Shoulder");
        }

        if (rightShoulderBone == null)
        {
            return;
        }

        // Ikuti sudut pitch kamera (menunduk / mendongak) pada bahu kanan agar tangan & bilah kapak
        // tidak naik/terpotong di tepi atas layar saat melihat ke bawah atau ke atas.
        Vector3 flatRootFwd = Vector3.ProjectOnPlane(transform.forward, transform.right);
        Vector3 flatCamFwd = Vector3.ProjectOnPlane(playerCamera.transform.forward, playerCamera.transform.right);
        if (flatRootFwd.sqrMagnitude >= 0.0001f && flatCamFwd.sqrMagnitude >= 0.0001f)
        {
            float camPitch = Vector3.SignedAngle(flatRootFwd.normalized, flatCamFwd.normalized, transform.right);
            float followAngle = Mathf.Clamp(camPitch * 0.85f, -35f, 45f);
            if (Mathf.Abs(followAngle) > 0.2f)
            {
                rightShoulderBone.rotation = Quaternion.AngleAxis(followAngle, playerCamera.transform.right) * rightShoulderBone.rotation;
            }
        }

        if (enableRustProceduralFeel)
        {
            this.ApplyRustArmFeelToShoulder();
        }
    }

    private Transform FindChildTransformByName(Transform root, string exactName)
    {
        if (root == null) return null;
        if (root.name == exactName) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = this.FindChildTransformByName(root.GetChild(i), exactName);
            if (found != null) return found;
        }
        return null;
    }

    public void SetAxeEquipped(bool equipped)
    {
        this.SetAxeEquippedInternal(equipped, notifyFusion: true);
    }

    public void SetAxeEquippedFromNetwork(bool equipped)
    {
        this.SetAxeEquippedInternal(equipped, notifyFusion: false);
    }

    private void SetAxeEquippedInternal(bool equipped, bool notifyFusion)
    {
        bool wasEquipped = axeEquipped;
        axeEquipped = equipped;
        if (equipped)
        {
            this.EnsureAxeVisualSetup();
        }
        else if (axeRoot == null)
        {
            this.TryAutoDetectAxeReferences();
        }

        if (axeRoot != null && axeRoot.gameObject.activeSelf != equipped)
        {
            axeRoot.gameObject.SetActive(equipped);
        }

        if (!equipped)
        {
            this.SetDetectedAxeChildrenActive(false);
        }

        // Pose pegangan dua tangan dipasang selama kapak dipegang, dilepas saat tidak dipegang.
        if (equipped)
        {
            this.ApplyHoldPose();
            if (!wasEquipped && Application.isPlaying && this.HasLocalAttackAuthority())
            {
                this.TriggerEquipDraw();
            }
        }
        else
        {
            isDrawingAxe = false;
            equipDrawProgress = 1f;
            this.ClearHoldPose();
        }

        this.UpdateAttackButtonVisibility();

        if (notifyFusion && !suppressFusionEquipNotify)
        {
            var fusionCombat = GetComponent<FusionPlayerCombat>();
            if (fusionCombat != null)
            {
                suppressFusionEquipNotify = true;
                fusionCombat.SetAxeEquippedForFusion(equipped);
                suppressFusionEquipNotify = false;
            }
        }
    }

    public bool IsAxeEquipped()
    {
        if (!requireAxeEquipped)
        {
            return true;
        }

        if (axeRoot != null)
        {
            return axeRoot.gameObject.activeInHierarchy;
        }

        return axeEquipped;
    }

    public void TryAttack()
    {
        if (!this.HasLocalAttackAuthority())
        {
            return;
        }

        if (ControlsBlocked)
        {
            this.UpdateAttackButtonVisibility(false);
            return;
        }

        if (!this.IsAxeEquipped())
        {
            if (PickupUIManager.instance != null)
            {
                PickupUIManager.instance.ShowInfo("Kapak belum equipped.");
            }
            return;
        }

        if (Time.time < nextAttackTime)
        {
            return;
        }

        float runtimeCooldown = Mathf.Max(0.05f, attackCooldownSeconds * Mathf.Max(0.1f, runtimeAttackCooldownMultiplier));
        nextAttackTime = Time.time + runtimeCooldown;
        swingActiveUntilTime = Time.time + 0.58f;
        isDrawingAxe = false;
        equipDrawProgress = 1f;
        this.PlaySwingAndScheduleRecovery();
        this.PlayAxeSound(swingWhooshClip, swingWhooshVolume, 0.88f, 0.96f);
        this.NotifySwingToRemoteClients();
        StartCoroutine(this.ResolveHitAfterDelay());
    }

    public void SetRuntimeCombatModifiers(float attackCooldownMultiplier, float treeDamageMultiplier, float playerDamageMultiplier)
    {
        runtimeAttackCooldownMultiplier = Mathf.Clamp(attackCooldownMultiplier, 0.1f, 5f);
        runtimeTreeDamageMultiplier = Mathf.Clamp(treeDamageMultiplier, 0.1f, 10f);
        runtimePlayerDamageMultiplier = Mathf.Clamp(playerDamageMultiplier, 0.1f, 10f);
    }

    private IEnumerator ResolveHitAfterDelay()
    {
        float wait = Mathf.Max(0f, hitDelaySeconds);
        if (wait > 0f)
        {
            yield return new WaitForSeconds(wait);
        }

        if (ControlsBlocked || !this.HasLocalAttackAuthority() || !this.IsAxeEquipped())
        {
            yield break;
        }

        if (this.TryGetHit(out RaycastHit hit))
        {
            if (this.ProcessHit(hit))
            {
                yield break;
            }

            // ProcessHit bisa no-op kalau hit adalah terrain/ground (tanpa marker,
            // TreeChoppable, AnimalAI, atau survival). Terrain-tree assist tetap
            // harus dicoba supaya ayunan menghadap arah pohon tetap menebang.
            if (hit.collider == null
                || hit.collider.GetComponent<TerrainTreeColliderMarker>() != null
                || hit.collider.GetComponentInParent<TreeChoppable>() != null
                || hit.collider.GetComponentInParent<AnimalAI>() != null)
            {
                yield break;
            }
        }

        if (enableTreeMeleeAssist && this.TryGetNearestTreeAssist(out TreeChoppable assistedTree, out Vector3 assistPoint))
        {
            this.ApplyTreeHit(assistedTree, assistPoint);
            if (debugDrawHitRay)
            {
                Vector3 assistOrigin = this.GetHitOrigin();
                Debug.DrawLine(assistOrigin, assistPoint, Color.green, 0.35f);
            }
            yield break;
        }

        if (enableTerrainTreeAssist && this.TryGetTerrainTreeAssist(out TerrainTreeChoppingRegistry.TreeHit terrainTreeHit))
        {
            this.ApplyTerrainTreeHit(terrainTreeHit);
            yield break;
        }

        // Ayunan tidak mengenai target valid: tetap beri recoil udara ringan ala Rust.
        this.TriggerCameraPunch(isSolidHit: false);

        if (logHitDebug)
        {
            Debug.Log("PlayerAxeCombat: serangan tidak kena objek valid.");
        }
    }

    private bool ProcessHit(RaycastHit hit)
    {
        if (hit.collider == null)
        {
            return false;
        }

        TerrainTreeColliderMarker terrainTreeMarker = hit.collider.GetComponent<TerrainTreeColliderMarker>();
        if (terrainTreeMarker != null)
        {
            this.ApplyTerrainTreeHitById(terrainTreeMarker.TreeId, hit.point, hit.normal);
            return true;
        }

        TreeChoppable tree = hit.collider.GetComponentInParent<TreeChoppable>();
        if (tree != null)
        {
            this.ApplyTreeHit(tree, hit.point, hit.normal);
            return true;
        }

        AnimalAI animal = hit.collider.GetComponentInParent<AnimalAI>();
        if (animal != null && !animal.IsDead)
        {
            float appliedAnimalDamage = Mathf.Max(0f, this.animalDamagePerHit * this.runtimeTreeDamageMultiplier);
            animal.TakeDamage(appliedAnimalDamage);
            this.TriggerImpactFeedback(hit.point, hit.normal, isWoodImpact: false, heavyBreak: false);
            return true;
        }

        PlayerSurvivalSystem targetSurvival = hit.collider.GetComponentInParent<PlayerSurvivalSystem>();
        if (targetSurvival != null && targetSurvival.gameObject != gameObject)
        {
            float appliedPlayerDamage = Mathf.Max(0f, playerDamagePerHit * runtimePlayerDamageMultiplier);
            var fusionCombat = GetComponent<FusionPlayerCombat>();
            if (targetSurvival.GetComponent<FusionPlayerSurvival>() != null && fusionCombat != null && fusionCombat.RequestPlayerDamage(targetSurvival.transform.position, appliedPlayerDamage))
            {
                this.TriggerImpactFeedback(hit.point, hit.normal, isWoodImpact: false, heavyBreak: false);
                return true;
            }

            targetSurvival.ApplyDamage(appliedPlayerDamage);
            this.TriggerImpactFeedback(hit.point, hit.normal, isWoodImpact: false, heavyBreak: false);
            return true;
        }

        return false;
    }

    private void ApplyTreeHit(TreeChoppable tree, Vector3 hitPoint, Vector3 hitNormal = default)
    {
        if (tree == null || tree.IsDepleted)
        {
            return;
        }

        float appliedTreeDamage = Mathf.Max(0f, treeDamagePerHit * runtimeTreeDamageMultiplier);
        bool willDeplete = (tree.CurrentHitPoints - appliedTreeDamage) <= 0f;
        this.TriggerImpactFeedback(hitPoint, hitNormal, isWoodImpact: true, heavyBreak: willDeplete);

        var fusionCombat = GetComponent<FusionPlayerCombat>();
        if (fusionCombat != null && fusionCombat.RequestSceneTreeHit(tree.transform.position, appliedTreeDamage))
        {
            return;
        }

        tree.ApplyAxeHit(appliedTreeDamage, gameObject);
    }

    private bool TryGetHit(out RaycastHit bestHit)
    {
        bestHit = default;
        Vector3 origin = this.GetHitOrigin();
        Vector3 direction = this.GetHitDirection();
        float distance = Mathf.Max(0.1f, hitDistance);
        float radius = Mathf.Max(0f, hitRadius);

        if (this.TryGetBestHitFromCast(origin, direction, distance, radius, out bestHit))
        {
            if (debugDrawHitRay)
            {
                Debug.DrawRay(origin, direction * distance, Color.yellow, 0.35f);
            }

            return true;
        }

        if (playerCamera != null)
        {
            Vector3 cameraOrigin = playerCamera.transform.position;
            Vector3 cameraDirection = playerCamera.transform.forward;
            float cameraDistance = Mathf.Max(distance, fallbackCameraHitDistance);
            if (this.TryGetBestHitFromCast(cameraOrigin, cameraDirection, cameraDistance, radius, out bestHit))
            {
                if (debugDrawHitRay)
                {
                    Debug.DrawRay(cameraOrigin, cameraDirection * cameraDistance, Color.cyan, 0.35f);
                }

                return true;
            }
        }

        if (debugDrawHitRay)
        {
            Debug.DrawRay(origin, direction * distance, Color.red, 0.35f);
        }

        return false;
    }

    private bool TryGetBestHitFromCast(
        Vector3 origin,
        Vector3 direction,
        float distance,
        float radius,
        out RaycastHit bestHit)
    {
        bestHit = default;

        RaycastHit[] hits;
        if (radius <= 0.0001f)
        {
            hits = Physics.RaycastAll(origin, direction, distance, hittableLayers, QueryTriggerInteraction.Ignore);
        }
        else
        {
            hits = Physics.SphereCastAll(origin, radius, direction, distance, hittableLayers, QueryTriggerInteraction.Ignore);
        }

        if (hits == null || hits.Length == 0)
        {
            return false;
        }

        float nearestDistance = float.MaxValue;
        bool found = false;

        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.collider == null)
            {
                continue;
            }

            if (hit.collider.transform.root == transform.root)
            {
                continue;
            }

            if (hit.distance < nearestDistance)
            {
                nearestDistance = hit.distance;
                bestHit = hit;
                found = true;
            }
        }

        return found;
    }

    private bool TryGetNearestTreeAssist(out TreeChoppable nearestTree, out Vector3 hitPoint)
    {
        nearestTree = null;
        hitPoint = default;

        TreeChoppable[] trees = FindObjectsByType<TreeChoppable>(FindObjectsInactive.Include);
        if (trees == null || trees.Length == 0)
        {
            return false;
        }

        Vector3 origin = this.GetHitOrigin();
        Vector3 forward = playerCamera != null ? playerCamera.transform.forward : transform.forward;
        float bestSqr = Mathf.Max(0.25f, treeMeleeAssistRadius) * Mathf.Max(0.25f, treeMeleeAssistRadius);

        for (int i = 0; i < trees.Length; i++)
        {
            TreeChoppable tree = trees[i];
            if (tree == null || tree.IsDepleted || !tree.gameObject.activeInHierarchy)
            {
                continue;
            }

            Collider treeCollider = tree.GetComponentInChildren<Collider>();
            if (treeCollider == null)
            {
                continue;
            }

            Vector3 candidatePoint = treeCollider.ClosestPoint(origin);
            Vector3 toTree = candidatePoint - origin;
            float sqr = toTree.sqrMagnitude;
            if (sqr > bestSqr)
            {
                continue;
            }

            Vector3 dirNorm = toTree.sqrMagnitude > 0.0001f ? toTree.normalized : forward;
            float dot = Vector3.Dot(forward, dirNorm);
            if (dot < treeMeleeAssistForwardDot)
            {
                continue;
            }

            if (Physics.Linecast(origin, candidatePoint, out RaycastHit blockHit, hittableLayers, QueryTriggerInteraction.Ignore))
            {
                if (blockHit.collider != null && blockHit.collider.transform.root != tree.transform.root)
                {
                    continue;
                }
            }

            bestSqr = sqr;
            nearestTree = tree;
            hitPoint = candidatePoint;
        }

        return nearestTree != null;
    }

    private bool TryGetTerrainTreeAssist(out TerrainTreeChoppingRegistry.TreeHit hit)
    {
        hit = default;
        TerrainTreeChoppingRegistry registry = FindAnyObjectByType<TerrainTreeChoppingRegistry>();
        if (registry == null)
        {
            return false;
        }

        Vector3 origin = this.GetHitOrigin();
        Vector3 direction = playerCamera != null ? playerCamera.transform.forward : this.GetHitDirection();
        float distance = Mathf.Max(0.1f, terrainTreeAssistDistance);
        return registry.TryFindBestTreeForChop(origin, direction, distance, terrainTreeAssistForwardDot, out hit);
    }

    private void ApplyTerrainTreeHitById(int treeId, Vector3 hitPoint, Vector3 hitNormal = default)
    {
        float appliedTreeDamage = Mathf.Max(0f, treeDamagePerHit * runtimeTreeDamageMultiplier);
        FusionPlayerCombat fusionCombat = GetComponent<FusionPlayerCombat>();
        Vector3 chopperPosition = transform.position;

        TerrainTreeChoppingRegistry registry = FindAnyObjectByType<TerrainTreeChoppingRegistry>();
        if (registry == null || !registry.TryGetTreeHit(treeId, out TerrainTreeChoppingRegistry.TreeHit hit))
        {
            return;
        }

        Vector3 impactPos = hitPoint.sqrMagnitude > 0.0001f ? hitPoint : hit.WorldPosition + (Vector3.up * 1.1f);
        this.TriggerImpactFeedback(impactPos, hitNormal, isWoodImpact: true, heavyBreak: false);

        if (fusionCombat != null && fusionCombat.RequestTerrainTreeHit(hit.TreeId, hit.WorldPosition, chopperPosition, appliedTreeDamage))
        {
            return;
        }

        if (registry.TryApplyDamage(hit.TreeId, appliedTreeDamage, out bool depleted, out TerrainTreeChoppingRegistry.TreeHit depletedHit) && depleted)
        {
            registry.TryPlayFallingProxy(depletedHit.TreeId, depletedHit.WorldPosition - chopperPosition);
        }
    }

    private void ApplyTerrainTreeHit(TerrainTreeChoppingRegistry.TreeHit hit)
    {
        float appliedTreeDamage = Mathf.Max(0f, treeDamagePerHit * runtimeTreeDamageMultiplier);
        FusionPlayerCombat fusionCombat = GetComponent<FusionPlayerCombat>();
        Vector3 chopperPosition = transform.position;

        Vector3 origin = playerCamera != null ? playerCamera.transform.position : this.GetHitOrigin();
        Vector3 approxPos = hit.WorldPosition + (Vector3.up * 1.15f);
        Vector3 approxNormal = (origin - approxPos).normalized;
        this.TriggerImpactFeedback(approxPos, approxNormal, isWoodImpact: true, heavyBreak: false);

        if (fusionCombat != null && fusionCombat.RequestTerrainTreeHit(hit.TreeId, hit.WorldPosition, chopperPosition, appliedTreeDamage))
        {
            return;
        }

        TerrainTreeChoppingRegistry registry = FindAnyObjectByType<TerrainTreeChoppingRegistry>();
        if (registry != null && registry.TryApplyDamage(hit.TreeId, appliedTreeDamage, out bool depleted, out TerrainTreeChoppingRegistry.TreeHit depletedHit) && depleted)
        {
            registry.TryPlayFallingProxy(depletedHit.TreeId, depletedHit.WorldPosition - chopperPosition);
        }
    }

    private Vector3 GetHitOrigin()
    {
        if (axeTip != null)
        {
            return axeTip.position;
        }

        if (axeRoot != null)
        {
            return axeRoot.position;
        }

        if (playerCamera != null)
        {
            return playerCamera.transform.position;
        }

        return transform.position + (Vector3.up * 1.2f);
    }

    private Vector3 GetHitDirection()
    {
        if (axeTip != null)
        {
            return axeTip.forward;
        }

        if (axeRoot != null)
        {
            return axeRoot.forward;
        }

        if (playerCamera != null)
        {
            return playerCamera.transform.forward;
        }

        return transform.forward;
    }

    private void PlaySwingAnimation()
    {
        if (animator == null)
        {
            return;
        }

        // Preferred path: KINEMATION overlay (works on the generic SAS rig, visible to remotes
        // because the bone controller drives the same Animator).
        var overlayAsset = this.ResolveSwingOverlayAsset();
        if (overlayAsset != null)
        {
            var playables = GetComponent<KINEMATION.FPSAnimationFramework.Runtime.Playables.IPlayablesController>();
            if (playables != null && playables.IsPlaying())
            {
                if (overlayAsset.mask != null)
                {
                    playables.UpdateAvatarMask(overlayAsset.mask);
                    restoreMaskAfterSwing = true;
                }

                if (playables.PlayAnimation(overlayAsset))
                {
                    return;
                }
            }
        }

        if (hasHeavySwingTriggerParam)
        {
            animator.SetTrigger(heavySwingTriggerHash);
            return;
        }

        if (!string.IsNullOrWhiteSpace(heavySwingStateName) && animator.HasState(0, heavySwingStateHash))
        {
            animator.CrossFade(heavySwingStateHash, Mathf.Max(0.01f, swingCrossFadeSeconds), 0, 0f);
            return;
        }

        Debug.LogWarning(
            "PlayerAxeCombat: state/trigger animasi heavy swing belum ditemukan. " +
            "Tambahkan state '" + heavySwingStateName + "' atau trigger '" + heavySwingTriggerName + "' di Animator.");
    }

    private KINEMATION.FPSAnimationFramework.Runtime.Playables.FPSAnimationAsset ResolveSwingOverlayAsset()
    {
        if (swingOverlayAsset == null && !string.IsNullOrWhiteSpace(swingOverlayResourcesPath))
        {
            swingOverlayAsset = Resources.Load<KINEMATION.FPSAnimationFramework.Runtime.Playables.FPSAnimationAsset>(swingOverlayResourcesPath);
        }

        return swingOverlayAsset;
    }

    private KINEMATION.FPSAnimationFramework.Runtime.Playables.FPSAnimationAsset ResolveHoldOverlayAsset()
    {
        if (twoHandedHold)
        {
            if (holdOverlayAsset == null && !string.IsNullOrWhiteSpace(holdOverlayResourcesPath))
            {
                holdOverlayAsset = Resources.Load<KINEMATION.FPSAnimationFramework.Runtime.Playables.FPSAnimationAsset>(holdOverlayResourcesPath);
            }

            return holdOverlayAsset;
        }

        if (holdOverlay1HAsset == null && !string.IsNullOrWhiteSpace(holdOverlay1HResourcesPath))
        {
            holdOverlay1HAsset = Resources.Load<KINEMATION.FPSAnimationFramework.Runtime.Playables.FPSAnimationAsset>(holdOverlay1HResourcesPath);
        }

        return holdOverlay1HAsset;
    }

    /// <summary>
    /// Pilih mode pegangan kapak: true = dua tangan (tangan kiri ikut menggenggam gagang),
    /// false = satu tangan saja. Overlay yang sedang aktif akan dipasang ulang.
    /// </summary>
    public void SetTwoHandedHold(bool twoHanded)
    {
        if (twoHandedHold == twoHanded)
        {
            return;
        }

        twoHandedHold = twoHanded;
        this.ApplyAxeHoldBinding();
        this.ClearHoldPose();

        if (this.IsAxeEquipped())
        {
            this.ApplyHoldPose();
        }
    }

    public bool IsTwoHandedHold()
    {
        return twoHandedHold;
    }

    /// <summary>
    /// Memasang pose memegang kapak pada lapisan pose playables dan mengaktifkan mask lengan yang sesuai
    /// sehingga animasi badan/kepala/kaki tetap mengikuti locomotion normal.
    /// </summary>
    private void ApplyHoldPose()
    {
        if (holdPoseApplied && appliedTwoHandedHold == twoHandedHold)
        {
            return;
        }

        var holdAsset = this.ResolveHoldOverlayAsset();
        if (holdAsset == null)
        {
            return;
        }

        var playables = GetComponent<KINEMATION.FPSAnimationFramework.Runtime.Playables.IPlayablesController>();
        if (playables != null && playables.IsPlaying() && playables.PlayPose(holdAsset))
        {
            playables.UpdateAvatarMask(holdAsset.mask);
            holdPoseApplied = true;
            appliedTwoHandedHold = twoHandedHold;
            restoreMaskAfterSwing = false;
        }
    }

    private void ClearHoldPose()
    {
        holdPoseApplied = false;
        restoreMaskAfterSwing = false;

        var playables = GetComponent<KINEMATION.FPSAnimationFramework.Runtime.Playables.IPlayablesController>();
        if (playables != null && playables.IsPlaying())
        {
            playables.StopPose(0.12f);
            playables.StopAnimation(0.1f);
            playables.UpdateAvatarMask(null);
        }
    }

    /// <summary>
    /// Menjaga pose & mask tetap sinkron (baik untuk lokal maupun remote, maupun memulihkan
    /// mask lengan setelah ayunan kapak selesai).
    /// </summary>
    private void EnsureHoldPose()
    {
        var playables = GetComponent<KINEMATION.FPSAnimationFramework.Runtime.Playables.IPlayablesController>();
        if (playables == null || !playables.IsPlaying())
        {
            return;
        }

        if (playables.IsAnimationPlaying())
        {
            return;
        }

        if (!holdPoseApplied || !playables.IsPosePlaying() || appliedTwoHandedHold != twoHandedHold)
        {
            holdPoseApplied = false;
            this.ApplyHoldPose();
            return;
        }

        if (restoreMaskAfterSwing)
        {
            var holdAsset = this.ResolveHoldOverlayAsset();
            if (holdAsset != null)
            {
                playables.UpdateAvatarMask(holdAsset.mask);
            }
            restoreMaskAfterSwing = false;
        }
    }

    private void PlaySwingAndScheduleRecovery()
    {
        this.PlaySwingAnimation();

        if (!forceLocomotionExitFromSwing || animator == null)
        {
            return;
        }

        swingSequenceId++;
        if (swingRecoveryRoutine != null)
        {
            StopCoroutine(swingRecoveryRoutine);
        }

        swingRecoveryRoutine = StartCoroutine(this.RecoverLocomotionAfterSwing(swingSequenceId));
    }

    private IEnumerator RecoverLocomotionAfterSwing(int sequenceId)
    {
        float waitSeconds = this.GetSwingRecoveryDelay();
        if (waitSeconds > 0f)
        {
            yield return new WaitForSeconds(waitSeconds);
        }

        if (sequenceId != swingSequenceId || animator == null)
        {
            yield break;
        }

        AnimatorStateInfo stateInfo = animator.GetCurrentAnimatorStateInfo(0);
        if (stateInfo.shortNameHash != heavySwingStateHash)
        {
            yield break;
        }

        int targetState = this.ResolveLocomotionRecoveryState();
        if (targetState == 0 || !animator.HasState(0, targetState))
        {
            yield break;
        }

        animator.CrossFade(targetState, Mathf.Max(0.02f, swingExitBlendSeconds), 0, 0f);
    }

    private float GetSwingRecoveryDelay()
    {
        if (animator != null && animator.runtimeAnimatorController != null)
        {
            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
            for (int i = 0; i < clips.Length; i++)
            {
                AnimationClip clip = clips[i];
                if (clip == null)
                {
                    continue;
                }

                if (clip.name == heavySwingStateName || clip.name.Contains(heavySwingStateName))
                {
                    return Mathf.Max(0.05f, clip.length * swingExitNormalizedTime);
                }
            }
        }

        return Mathf.Max(0.08f, attackCooldownSeconds * swingExitNormalizedTime);
    }

    private int ResolveLocomotionRecoveryState()
    {
        bool grounded = hasIsGroundedParam ? animator.GetBool(isGroundedParamHash) : true;
        bool running = hasIsRunningParam && animator.GetBool(isRunningParamHash);
        float speed = hasSpeedParam ? animator.GetFloat(speedParamHash) : 0f;

        if (!grounded && animator.HasState(0, locomotionFallStateHash))
        {
            return locomotionFallStateHash;
        }

        if (speed > walkSpeedThreshold)
        {
            if (running && animator.HasState(0, locomotionRunStateHash))
            {
                return locomotionRunStateHash;
            }

            if (animator.HasState(0, locomotionWalkStateHash))
            {
                return locomotionWalkStateHash;
            }
        }

        return locomotionIdleStateHash;
    }

    private void NotifySwingToRemoteClients()
    {
        var fusionCombat = GetComponent<FusionPlayerCombat>();
        if (fusionCombat != null)
        {
            fusionCombat.RequestSwing();
        }
    }

    /// <summary>
    /// Dipanggil oleh <see cref="FusionPlayerCombat"/> di klien remote saat menerima RPC ayunan,
    /// sehingga animasi tebasan SAS ikut terlihat oleh pemain lain.
    /// </summary>
    public void PlayRemoteSwingAnimation()
    {
        if (animator == null)
        {
            animator = GetComponent<Animator>();
        }

        this.ResolveRustAudioClips();
        this.PlayAxeSound(swingWhooshClip, swingWhooshVolume * 0.7f, 0.88f, 0.96f);
        this.PlaySwingAndScheduleRecovery();
    }

    private void CacheAnimationHashes()
    {
        heavySwingStateHash = Animator.StringToHash(heavySwingStateName);
        heavySwingTriggerHash = Animator.StringToHash(heavySwingTriggerName);
        locomotionIdleStateHash = Animator.StringToHash(locomotionIdleStateName);
        locomotionWalkStateHash = Animator.StringToHash(locomotionWalkStateName);
        locomotionRunStateHash = Animator.StringToHash(locomotionRunStateName);
        locomotionFallStateHash = Animator.StringToHash(locomotionFallStateName);
        speedParamHash = Animator.StringToHash(speedParamName);
        isRunningParamHash = Animator.StringToHash(isRunningParamName);
        isGroundedParamHash = Animator.StringToHash(isGroundedParamName);
        hasHeavySwingTriggerParam = false;
        hasSpeedParam = false;
        hasIsRunningParam = false;
        hasIsGroundedParam = false;

        if (animator == null)
        {
            return;
        }

        AnimatorControllerParameter[] parameters = animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            AnimatorControllerParameter parameter = parameters[i];
            if (parameter.type == AnimatorControllerParameterType.Trigger && parameter.nameHash == heavySwingTriggerHash)
            {
                hasHeavySwingTriggerParam = true;
            }

            if (parameter.type == AnimatorControllerParameterType.Float && parameter.nameHash == speedParamHash)
            {
                hasSpeedParam = true;
            }

            if (parameter.type == AnimatorControllerParameterType.Bool && parameter.nameHash == isRunningParamHash)
            {
                hasIsRunningParam = true;
            }

            if (parameter.type == AnimatorControllerParameterType.Bool && parameter.nameHash == isGroundedParamHash)
            {
                hasIsGroundedParam = true;
            }
        }
    }

    private bool HasLocalAttackAuthority()
    {
        var fusionNo = GetComponent<Fusion.NetworkObject>();
        if (fusionNo != null)
        {
            // Shared Mode: owner = HasInputAuthority, master = HasStateAuthority.
            // Pakai OR supaya host & client sama-sama bisa ayun kapak.
            return fusionNo.HasInputAuthority || fusionNo.HasStateAuthority;
        }

        return true;
    }

    private void ResolveAttackButton()
    {
        if (attackButton == null && autoBindAttackButton)
        {
            attackButton = this.FindAttackButton();
        }

        if (attackButton == null && autoCreateAttackButton)
        {
            attackButton = this.CreateAttackButton();
        }
    }

    private void BindAttackButton()
    {
        if (attackButton == null || attackButtonBound)
        {
            return;
        }

        attackButton.onClick.AddListener(this.TryAttack);
        attackButtonBound = true;
    }

    private void UnbindAttackButton()
    {
        if (attackButton == null || !attackButtonBound)
        {
            return;
        }

        attackButton.onClick.RemoveListener(this.TryAttack);
        attackButtonBound = false;
    }

    private void UpdateAttackButtonVisibility()
    {
        this.UpdateAttackButtonVisibility(this.HasLocalAttackAuthority() && this.IsAxeEquipped());
    }

    private void UpdateAttackButtonVisibility(bool visible)
    {
        if (attackButton != null)
        {
            attackButton.gameObject.SetActive(visible);
        }
    }

    private Button FindAttackButton()
    {
        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include);
        string keyword = string.IsNullOrWhiteSpace(attackButtonNameContains)
            ? "attack"
            : attackButtonNameContains.ToLowerInvariant();

        for (int i = 0; i < buttons.Length; i++)
        {
            Button button = buttons[i];
            if (button == null)
            {
                continue;
            }

            if (button.name.ToLowerInvariant().Contains(keyword))
            {
                return button;
            }
        }

        return null;
    }

    private Button CreateAttackButton()
    {
        Canvas canvas = this.FindCanvasForGameplayUI();
        if (canvas == null)
        {
            return null;
        }

        RectTransform parent = canvas.transform as RectTransform;
        Transform movementContainer = this.FindDeepChildByName(canvas.transform, "Container Movement");
        if (movementContainer != null)
        {
            parent = movementContainer as RectTransform;
        }

        if (parent == null)
        {
            return null;
        }

        GameObject buttonObject = new GameObject(
            "Attack Button",
            typeof(RectTransform),
            typeof(Image),
            typeof(Button));

        RectTransform rect = buttonObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(1f, 0f);
        rect.sizeDelta = attackButtonSize;
        rect.anchoredPosition = attackButtonAnchorOffset;

        Image image = buttonObject.GetComponent<Image>();
        image.color = new Color(0.45f, 0.16f, 0.16f, 0.92f);

        Button button = buttonObject.GetComponent<Button>();

        GameObject textObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.SetParent(rect, false);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(6f, 6f);
        textRect.offsetMax = new Vector2(-6f, -6f);

        TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
        text.text = attackButtonLabel;
        text.alignment = TextAlignmentOptions.Center;
        text.fontSize = 30f;
        text.enableAutoSizing = true;
        text.color = Color.white;
        text.fontStyle = FontStyles.Bold;

        return button;
    }

    private Canvas FindCanvasForGameplayUI()
    {
        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include);
        if (canvases == null || canvases.Length == 0)
        {
            return null;
        }

        Canvas fallback = canvases[0];
        for (int i = 0; i < canvases.Length; i++)
        {
            Canvas canvas = canvases[i];
            if (canvas == null)
            {
                continue;
            }

            if (canvas.GetComponent<PlayerSurvivalUI>() != null || canvas.GetComponent<PickupUIManager>() != null)
            {
                return canvas;
            }
        }

        return fallback;
    }

    private void TryAutoDetectAxeReferences()
    {
        if (!autoDetectAxeRootByName)
        {
            return;
        }

        if (axeRoot == null)
        {
            Transform foundAxe = this.FindDeepChildContains(transform, axeNameContains);
            if (foundAxe != null)
            {
                axeRoot = foundAxe;
            }
        }

        if (axeTip == null && axeRoot != null)
        {
            Transform foundTip = this.FindDeepChildContains(axeRoot, axeTipNameContains);
            axeTip = foundTip != null ? foundTip : axeRoot;
        }
    }

    private void EnsureAxeVisualSetup()
    {
        this.TryAutoDetectAxeReferences();
        if (axeRoot != null)
        {
            if (axeTip == null)
            {
                Transform foundTip = this.FindDeepChildContains(axeRoot, axeTipNameContains);
                axeTip = foundTip != null ? foundTip : axeRoot;
            }

            this.ApplyAxeHoldBinding();
            return;
        }

        if (!autoSpawnFallbackAxeIfMissing)
        {
            return;
        }

        Transform hand = this.ResolveRightHandBone();
        if (hand == null)
        {
            return;
        }

        Transform existing = this.FindDeepChildContains(hand, axeNameContains);
        if (existing != null)
        {
            axeRoot = existing;
            axeTip = this.FindDeepChildContains(existing, axeTipNameContains);
            if (axeTip == null)
            {
                axeTip = existing;
            }

            this.ApplyAxeHoldBinding();
            return;
        }

        GameObject sourcePrefab = fallbackAxePrefab;
        if (sourcePrefab == null && !string.IsNullOrWhiteSpace(fallbackAxeResourcesPath))
        {
            sourcePrefab = Resources.Load<GameObject>(fallbackAxeResourcesPath);
        }

        if (sourcePrefab == null)
        {
            return;
        }

        GameObject spawned = Instantiate(sourcePrefab, hand);
        spawned.name = "axe";
        spawned.transform.SetLocalPositionAndRotation(fallbackAxeLocalPosition, Quaternion.Euler(fallbackAxeLocalEuler));
        spawned.transform.localScale = fallbackAxeLocalScale;

        axeRoot = spawned.transform;
        Transform spawnedTip = this.FindDeepChildContains(axeRoot, axeTipNameContains);
        axeTip = spawnedTip != null ? spawnedTip : axeRoot;

        this.ApplyAxeHoldBinding();
    }

    /// <summary>
    /// Pasang offset kapak yang sesuai dengan mode pegangan: dua tangan memakai offset sejajar garis
    /// buku jari (gagang lewat di dalam kedua kepalan), satu tangan memakai offset tegak standar.
    /// </summary>
    private void ApplyAxeHoldBinding()
    {
        if (axeRoot == null)
        {
            return;
        }

        if (twoHandedHold)
        {
            axeRoot.SetLocalPositionAndRotation(twoHandedAxeLocalPosition, Quaternion.Euler(twoHandedAxeLocalEuler));
        }
        else
        {
            axeRoot.SetLocalPositionAndRotation(fallbackAxeLocalPosition, Quaternion.Euler(fallbackAxeLocalEuler));
        }

        axeRoot.localScale = fallbackAxeLocalScale;
    }

    private void SetDetectedAxeChildrenActive(bool active)
    {
        if (string.IsNullOrWhiteSpace(axeNameContains))
        {
            return;
        }

        string lowered = axeNameContains.ToLowerInvariant();
        Transform[] children = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform child = children[i];
            if (child == null || child == transform)
            {
                continue;
            }

            if (child.name.ToLowerInvariant().Contains(lowered))
            {
                child.gameObject.SetActive(active);
            }
        }
    }

    private Transform ResolveRightHandBone()
    {
        if (rightHandBone != null)
        {
            return rightHandBone;
        }

        if (animator != null && animator.isHuman)
        {
            rightHandBone = animator.GetBoneTransform(HumanBodyBones.RightHand);
        }

        // Exact-name probes FIRST: a contains-probe matches the static helper bone "IK RightHand"
        // (it sits under Head, is not driven by the hand animation layers, and anchored the axe
        // near the player's head). The animated hand bone on the SAS rig is "Right_Hand".
        if (rightHandBone == null)
        {
            string[] exactNames = { "Right_Hand", "RightHand", "HandRight", "R_Hand", "hand_r" };
            for (int i = 0; i < exactNames.Length; i++)
            {
                rightHandBone = this.FindDeepChildByName(transform, exactNames[i]);
                if (rightHandBone != null)
                {
                    break;
                }
            }
        }

        if (rightHandBone == null)
        {
            rightHandBone = this.FindDeepChildContains(transform, "RightHand");
            if (rightHandBone != null && rightHandBone.name.StartsWith("IK", System.StringComparison.OrdinalIgnoreCase))
            {
                rightHandBone = null; // IK helper bone, not an animated hand
            }
        }

        return rightHandBone;
    }

    private Transform FindDeepChildContains(Transform root, string keyword)
    {
        if (root == null || string.IsNullOrWhiteSpace(keyword))
        {
            return null;
        }

        string lowered = keyword.ToLowerInvariant();
        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child == null)
            {
                continue;
            }

            if (child.name.ToLowerInvariant().Contains(lowered))
            {
                return child;
            }

            Transform nested = this.FindDeepChildContains(child, lowered);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    private Transform FindDeepChildByName(Transform root, string objectName)
    {
        if (root == null || string.IsNullOrWhiteSpace(objectName))
        {
            return null;
        }

        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (child == null)
            {
                continue;
            }

            if (child.name == objectName)
            {
                return child;
            }

            Transform nested = this.FindDeepChildByName(child, objectName);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    private void EnsureAxeAudioSource()
    {
        if (axeAudioSource != null)
        {
            return;
        }

        AudioSource[] existing = GetComponents<AudioSource>();
        if (existing.Length > 0)
        {
            // Pakai AudioSource pertama agar index kedua tetap khusus untuk PlayerFootstepAudio.
            axeAudioSource = existing[0];
        }
        else
        {
            axeAudioSource = gameObject.AddComponent<AudioSource>();
        }

        axeAudioSource.playOnAwake = false;
        axeAudioSource.dopplerLevel = 0f;
        axeAudioSource.spatialBlend = this.HasLocalAttackAuthority() ? 0.15f : 0.9f;
    }

    private void ResolveRustAudioClips()
    {
        if (swingWhooshClip == null) swingWhooshClip = Resources.Load<AudioClip>("Audio/Axe/Axe_Swing");
        if (woodHitClip == null) woodHitClip = Resources.Load<AudioClip>("Audio/Axe/Axe_WoodHit");
        if (fleshHitClip == null) fleshHitClip = Resources.Load<AudioClip>("Audio/Axe/Axe_FleshHit");
        if (drawAxeClip == null) drawAxeClip = Resources.Load<AudioClip>("Audio/Axe/Axe_Draw");
    }

    private void PlayAxeSound(AudioClip clip, float volume, float minPitch, float maxPitch)
    {
        if (!Application.isPlaying || clip == null || volume <= 0.001f)
        {
            return;
        }

        this.EnsureAxeAudioSource();
        if (axeAudioSource == null)
        {
            return;
        }

        axeAudioSource.pitch = Random.Range(minPitch, maxPitch);
        axeAudioSource.PlayOneShot(clip, Mathf.Clamp01(volume));
    }

    private void TriggerEquipDraw()
    {
        equipDrawProgress = 0f;
        isDrawingAxe = enableRustProceduralFeel;
        this.PlayAxeSound(drawAxeClip, drawVolume, 0.94f, 1.04f);
    }

    private void TriggerCameraPunch(bool isSolidHit)
    {
        if (!enableRustProceduralFeel)
        {
            return;
        }

        if (isSolidHit)
        {
            cameraPunchAngles += new Vector3(2.15f, -1.05f, -2.5f);
            cameraPunchVelocity += new Vector3(12f, -6f, -14f);
        }
        else
        {
            cameraPunchAngles += new Vector3(0.55f, -0.28f, -0.65f);
        }
    }

    private void TriggerImpactFeedback(Vector3 hitPoint, Vector3 hitNormal, bool isWoodImpact, bool heavyBreak)
    {
        if (!Application.isPlaying)
        {
            return;
        }

        this.TriggerCameraPunch(isSolidHit: true);
        armRecoilAngles = new Vector3(-8.5f, 2.5f, 4.5f);

        if (isWoodImpact)
        {
            this.PlayAxeSound(woodHitClip, heavyBreak ? Mathf.Min(1f, woodHitVolume * 1.15f) : woodHitVolume, 0.88f, 1.04f);
            if (enableWoodChipParticles)
            {
                Vector3 normal = hitNormal.sqrMagnitude > 0.0001f
                    ? hitNormal.normalized
                    : (playerCamera != null ? -playerCamera.transform.forward : -transform.forward);
                this.SpawnWoodChipBurst(hitPoint, normal, heavyBreak);
            }
        }
        else
        {
            this.PlayAxeSound(fleshHitClip, woodHitVolume, 0.90f, 1.06f);
        }
    }

    private void UpdateAndApplyCameraPunch()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
        {
            return;
        }

        float decay = Mathf.Exp(-14f * dt);
        cameraPunchAngles = Vector3.Lerp(Vector3.zero, cameraPunchAngles + (cameraPunchVelocity * dt * 0.15f), decay);
        cameraPunchVelocity *= decay;

        if (cameraPunchAngles.sqrMagnitude > 0.0001f)
        {
            playerCamera.transform.rotation *= Quaternion.Euler(cameraPunchAngles);
        }
    }

    private void ApplyRustArmFeelToShoulder()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
        {
            return;
        }

        // 1. Equip draw raise (tarik kapak ke atas dari kanan-bawah saat ganti slot)
        float drawPitch = 0f;
        float drawYaw = 0f;
        if (isDrawingAxe)
        {
            equipDrawProgress = Mathf.Min(1f, equipDrawProgress + (dt / 0.22f));
            float inv = 1f - equipDrawProgress;
            float eased = inv * inv * inv; // cubic ease-out dari bawah ke stance siap
            drawPitch = 22f * eased;
            drawYaw = 12f * eased;
            if (equipDrawProgress >= 1f)
            {
                isDrawingAxe = false;
            }
        }

        // 2. Look inertia / sway (kapak tertinggal halus saat menoleh cepat lalu kembali mantap)
        Vector3 camFwd = playerCamera.transform.forward;
        if (hasPrevCamForward)
        {
            float yawDelta = Vector3.SignedAngle(
                Vector3.ProjectOnPlane(prevCamForward, Vector3.up),
                Vector3.ProjectOnPlane(camFwd, Vector3.up),
                Vector3.up);
            float pitchDelta = Vector3.SignedAngle(
                Vector3.ProjectOnPlane(prevCamForward, playerCamera.transform.right),
                Vector3.ProjectOnPlane(camFwd, playerCamera.transform.right),
                playerCamera.transform.right);

            lookSwayAngles.y = Mathf.Clamp(lookSwayAngles.y - (yawDelta * 0.22f), -4.2f, 4.2f);
            lookSwayAngles.x = Mathf.Clamp(lookSwayAngles.x - (pitchDelta * 0.22f), -3.5f, 3.5f);
            lookSwayAngles.z = Mathf.Clamp(lookSwayAngles.z + (yawDelta * 0.18f), -3.5f, 3.5f);
        }
        prevCamForward = camFwd;
        hasPrevCamForward = true;
        lookSwayAngles = Vector3.Lerp(lookSwayAngles, Vector3.zero, 1f - Mathf.Exp(-10f * dt));

        // 3. Walk bob & Rust PC Sprint Carry (tangan diturunkan miring ke kiri saat lari penuh)
        bool isSwinging = Time.time < swingActiveUntilTime;
        float speed = cachedFpsMovement != null ? cachedFpsMovement.MoveVector.magnitude : (hasSpeedParam ? animator.GetFloat(speedParamHash) : 0f);
        bool isSprinting = !isSwinging && (
            (cachedFpsMovement != null && cachedFpsMovement.MovementState == Demo.Scripts.Runtime.Character.FPSMovementState.Sprinting)
            || (hasIsRunningParam && animator != null && animator.GetBool(isRunningParamHash) && speed > 4.2f));

        sprintCarryWeight = Mathf.Lerp(sprintCarryWeight, isSprinting ? 1f : 0f, 1f - Mathf.Exp(-9f * dt));

        float bobWeight = isSwinging ? 0.15f : Mathf.Clamp01(speed / 3.2f);
        float bobFreq = Mathf.Lerp(6.8f, 10.6f, sprintCarryWeight);
        locomotionBobPhase += dt * bobFreq * Mathf.Max(0.25f, bobWeight);

        float bobPitch = Mathf.Abs(Mathf.Cos(locomotionBobPhase)) * (isSprinting ? 2.8f : 1.4f) * bobWeight;
        float bobYaw = Mathf.Sin(locomotionBobPhase) * (isSprinting ? 2.4f : 1.2f) * bobWeight;
        float bobRoll = Mathf.Sin(locomotionBobPhase) * (isSprinting ? 2.2f : 0.9f) * bobWeight;

        // 4. Blade impact bounce recoil
        armRecoilAngles = Vector3.Lerp(armRecoilAngles, Vector3.zero, 1f - Mathf.Exp(-15f * dt));

        // 5. Anti-clipping saat berdiri dekat dinding/objek padat (tangan & kapak otomatis menarik masuk)
        float targetWallWeight = 0f;
        if (enableWallObstructionPullback && !isSwinging && wallCheckDistance > wallCheckMinDistance)
        {
            Vector3 castOrigin = playerCamera.transform.position - (camFwd * 0.08f);
            float castRange = wallCheckDistance + 0.08f;
            int hitCount = Physics.SphereCastNonAlloc(
                castOrigin,
                wallCheckRadius,
                camFwd,
                wallCheckHits,
                castRange,
                hittableLayers,
                QueryTriggerInteraction.Ignore);

            float nearestDist = float.MaxValue;
            for (int i = 0; i < hitCount; i++)
            {
                Collider hitCol = wallCheckHits[i].collider;
                if (hitCol == null || hitCol.transform.IsChildOf(transform))
                {
                    continue;
                }

                float d = Mathf.Max(0f, wallCheckHits[i].distance - 0.08f);
                if (d < nearestDist)
                {
                    nearestDist = d;
                }
            }

            if (nearestDist < wallCheckDistance)
            {
                targetWallWeight = Mathf.InverseLerp(wallCheckDistance, wallCheckMinDistance, nearestDist);
            }
        }
        wallObstructionWeight = Mathf.Lerp(wallObstructionWeight, targetWallWeight, 1f - Mathf.Exp(-14f * dt));

        float totalPitch = drawPitch + lookSwayAngles.x + bobPitch + (6.5f * sprintCarryWeight) + armRecoilAngles.x + (26f * wallObstructionWeight);
        float totalYaw = drawYaw + lookSwayAngles.y + bobYaw - (4.0f * sprintCarryWeight) + armRecoilAngles.y - (24f * wallObstructionWeight);
        float totalRoll = lookSwayAngles.z + bobRoll + (5.5f * sprintCarryWeight) + armRecoilAngles.z + (16f * wallObstructionWeight);

        Quaternion pitchRot = Quaternion.AngleAxis(totalPitch, playerCamera.transform.right);
        Quaternion yawRot = Quaternion.AngleAxis(totalYaw, playerCamera.transform.up);
        Quaternion rollRot = Quaternion.AngleAxis(totalRoll, playerCamera.transform.forward);
        rightShoulderBone.rotation = rollRot * yawRot * pitchRot * rightShoulderBone.rotation;

        if (wallObstructionWeight > 0.001f && wallPullbackMeters > 0f)
        {
            rightShoulderBone.position -= camFwd * (wallPullbackMeters * wallObstructionWeight);
        }
    }

    private void SpawnWoodChipBurst(Vector3 hitPoint, Vector3 hitNormal, bool heavyBreak)
    {
        if (sharedWoodChipMaterial == null)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s == null)
            {
                return;
            }

            sharedWoodChipMaterial = new Material(s) { name = "WoodChipFXMat" };
            if (sharedWoodChipMaterial.HasProperty("_BaseColor"))
            {
                sharedWoodChipMaterial.SetColor("_BaseColor", new Color(0.66f, 0.44f, 0.22f, 1f));
            }
            else
            {
                sharedWoodChipMaterial.color = new Color(0.66f, 0.44f, 0.22f, 1f);
            }
        }

        var go = new GameObject("AxeWoodChipBurst") { hideFlags = HideFlags.DontSaveInEditor };
        go.transform.position = hitPoint + (hitNormal * 0.04f);
        go.transform.rotation = Quaternion.LookRotation(hitNormal);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.duration = 0.45f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, heavyBreak ? 5.2f : 4.0f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.026f);
        main.gravityModifier = 1.6f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.76f, 0.54f, 0.30f, 1f), new Color(0.45f, 0.28f, 0.14f, 1f));

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 38f;
        shape.radius = 0.08f;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)(heavyBreak ? 24 : 16)) });

        var psr = go.GetComponent<ParticleSystemRenderer>();
        psr.renderMode = ParticleSystemRenderMode.Stretch;
        psr.lengthScale = 2.6f;
        psr.sharedMaterial = sharedWoodChipMaterial;
        psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        ps.Play();
        Destroy(go, 0.7f);
    }
}
