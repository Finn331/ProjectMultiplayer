using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Demo.Scripts.Runtime.Character;
using Demo.Scripts.Runtime.Item;
using Fusion;
using KINEMATION.FPSAnimationFramework.Runtime.Camera;
using KINEMATION.FPSAnimationFramework.Runtime.Core;
using KINEMATION.FPSAnimationFramework.Runtime.Playables;
using KINEMATION.ProceduralRecoilAnimationSystem.Runtime;
using KINEMATION.Shared.KAnimationCore.Runtime.Input;
using KINEMATION.Shared.KAnimationCore.Runtime.Rig;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Photon Fusion 2 Shared-Mode controller for equipping, aiming, firing, reloading,
/// and switching fire modes on KINEMATION Scriptable Animation System (Generic rig) firearms
/// selected from the player's hotbar.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(210)]
public class PlayerFirearmController : NetworkBehaviour
{
    [Serializable]
    public class FirearmBinding
    {
        public ItemType itemType;
        public string displayName;
        public GameObject weaponPrefab;
        public float damagePerShot = 25f;
        public float maxRange = 100f;
        public float gunshotPitch = 1f;
    }

    private sealed class HoldPointerTrigger : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public Action Pressed;
        public Action Released;
        private bool isHeld;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (isHeld) return;
            isHeld = true;
            Pressed?.Invoke();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            ReleaseIfHeld();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            ReleaseIfHeld();
        }

        private void OnDisable()
        {
            ReleaseIfHeld();
        }

        private void ReleaseIfHeld()
        {
            if (!isHeld) return;
            isHeld = false;
            Released?.Invoke();
        }
    }

    [Header("Firearm Prefabs")]
    [SerializeField] private List<FirearmBinding> firearmBindings = new List<FirearmBinding>();

    [Header("SAS References")]
    [SerializeField] private RuntimeAnimatorController unarmedController;
    [SerializeField] private float defaultCameraFov = 90f;
    [SerializeField] private LayerMask hitMask = ~0;

    [Header("Desktop Shortcuts")]
    [SerializeField] private bool allowKeyboardControls = true;

    [Header("Audio")]
    [SerializeField, Range(0f, 1f)] private float gunshotVolume = 0.55f;

    // 0 = unarmed/none, otherwise (int)ItemType + 1 so default zero-initialized Fusion state is safely "none".
    [Networked] private int NetworkedFirearmCode { get; set; }
    [Networked] private int NetworkedFireCount { get; set; }
    [Networked] private int NetworkedReloadCount { get; set; }

    private Animator animator;
    private FPSAnimator fpsAnimator;
    private IPlayablesController playablesController;
    private UserInputController userInput;
    private FPSCameraController fpsCameraController;
    private FPSMovement fpsMovement;
    private FPSController fpsController;
    private FPSControllerSettings fpsControllerSettings;
    private FusionPlayerSurvival cachedSurvival;
    private FusionPlayerMovement cachedMovement;
    private Camera playerCamera;
    private Transform weaponBone;
    private AudioSource gunshotAudioSource;
    private AudioClip cachedGunshotClip;
    private Material cachedImpactMaterial;

    private readonly Dictionary<ItemType, Weapon> instantiatedWeapons = new Dictionary<ItemType, Weapon>();
    private readonly Dictionary<ItemType, FirearmBinding> bindingLookup = new Dictionary<ItemType, FirearmBinding>();

    private static readonly ItemType[] AllFirearmTypes =
    {
        ItemType.FirearmMk23Mod0,
        ItemType.FirearmAK12,
        ItemType.FirearmAK74N,
        ItemType.FirearmMk18,
        ItemType.FirearmFAL
    };

    private static readonly Dictionary<ItemType, FirearmBinding> CachedResourceBindings = new Dictionary<ItemType, FirearmBinding>();

    private ItemType? currentEquippedFirearm;
    private ItemType? pendingAsyncEquipFirearm;
    private Coroutine pendingEquipRoutine;
    private Coroutine prewarmRoutine;
    private bool hasStartedPrewarm;
    private Weapon activeWeapon;
    private FirearmBinding activeBinding;
    private bool isAiming;
    private bool isTriggerHeld;
    private bool isReloading;
    private float reloadEndsAtTime;
    private float nextLocalShotFeedbackTime;
    private int remainingBurstShots;

    private int lastAppliedNetworkCode = int.MinValue;
    private int visibleFireCount;
    private int visibleReloadCount;

    // Runtime mobile testing HUD (local owner only)
    private GameObject hudRoot;
    private Image aimButtonImage;
    private TMP_Text aimButtonLabel;
    private TMP_Text modeButtonLabel;
    private TMP_Text weaponBadgeLabel;
    private Button modeButton;

    // Cached reflection fields for reading KINEMATION Weapon configuration without modifying vendor code
    private static readonly FieldInfo FireRateField = typeof(Weapon).GetField("fireRate", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo FireModeField = typeof(Weapon).GetField("_fireMode", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo SupportsAutoField = typeof(Weapon).GetField("supportsAuto", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo SupportsBurstField = typeof(Weapon).GetField("supportsBurst", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo BurstLengthField = typeof(Weapon).GetField("burstLength", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo ReloadClipField = typeof(Weapon).GetField("reloadClip", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo ControllerSettingsField = typeof(FPSController).GetField("settings", BindingFlags.NonPublic | BindingFlags.Instance);

    public bool IsFirearmEquipped => currentEquippedFirearm.HasValue && activeWeapon != null;
    public ItemType? EquippedFirearm => currentEquippedFirearm;
    public bool IsAiming => isAiming;

    public static bool IsFirearmItem(ItemType? itemType)
    {
        if (!itemType.HasValue) return false;
        return IsFirearmItem(itemType.Value);
    }

    public static bool IsFirearmItem(ItemType itemType)
    {
        switch (itemType)
        {
            case ItemType.FirearmMk23Mod0:
            case ItemType.FirearmAK12:
            case ItemType.FirearmAK74N:
            case ItemType.FirearmMk18:
            case ItemType.FirearmFAL:
                return true;
            default:
                return false;
        }
    }

    private void Awake()
    {
        ResolveReferences();
        RebuildBindingLookup();
    }

    public override void Spawned()
    {
        ResolveReferences();
        RebuildBindingLookup();
        visibleFireCount = NetworkedFireCount;
        visibleReloadCount = NetworkedReloadCount;

        if (HasLocalAuthority())
        {
            ApplyEquippedFirearmInternal(DecodeFirearmCode(NetworkedFirearmCode), notifyNetwork: false);
            EnsureMobileHud();
            UpdateHudVisibility();

            if (Application.isPlaying && isActiveAndEnabled && !hasStartedPrewarm)
            {
                hasStartedPrewarm = true;
                prewarmRoutine = StartCoroutine(PrewarmFirearmsAsync());
            }
        }
        else
        {
            ApplyEquippedFirearmInternal(DecodeFirearmCode(NetworkedFirearmCode), notifyNetwork: false);
        }
    }

    public override void Render()
    {
        if (!IsNetworkValid()) return;

        if (!HasLocalAuthority())
        {
            int code = NetworkedFirearmCode;
            if (code != lastAppliedNetworkCode)
            {
                ApplyEquippedFirearmInternal(DecodeFirearmCode(code), notifyNetwork: false);
            }

            if (visibleFireCount < NetworkedFireCount)
            {
                visibleFireCount = NetworkedFireCount;
                PlayRemoteFireVisuals();
            }

            if (visibleReloadCount < NetworkedReloadCount)
            {
                visibleReloadCount = NetworkedReloadCount;
                PlayRemoteReloadVisuals();
            }
        }
        else
        {
            visibleFireCount = NetworkedFireCount;
            visibleReloadCount = NetworkedReloadCount;
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        CleanupRuntimeState();
    }

    private void OnDisable()
    {
        CancelAsyncLoading();
        if (isTriggerHeld)
        {
            ReleaseFireTrigger();
        }
        DestroyMobileHud();
    }

    private void OnDestroy()
    {
        CleanupRuntimeState();
    }

    private void Update()
    {
        if (!Application.isPlaying) return;
        if (!HasLocalAuthority()) return;

        if (isReloading && Time.unscaledTime >= reloadEndsAtTime)
        {
            isReloading = false;
        }

        if (!IsFirearmEquipped)
        {
            UpdateHudVisibility();
            return;
        }

        EnsureMobileHud();
        UpdateHudVisibility();

        if (IsBlockedByState())
        {
            if (isTriggerHeld) ReleaseFireTrigger();
            if (isAiming) SetAiming(false);
            return;
        }

        if (fpsMovement != null && fpsMovement.MovementState == FPSMovementState.Sprinting)
        {
            if (isTriggerHeld) ReleaseFireTrigger();
            if (isAiming) SetAiming(false);

            // Keep partial spine stabilization during sprint even if vendor FPSController.OnSprintStarted
            // zeroes StabilizationWeight, preventing weapons without a Spine BlendingLayer (Mk18/FAL)
            // from twisting sharply left.
            if (userInput != null)
            {
                userInput.SetValue(FPSANames.StabilizationWeight, 0.85f);
                userInput.SetValue("LookLayerWeight", 0.75f);
            }
        }

        TickHeldFireFeedback();
        HandleKeyboardShortcuts();
    }

    public void SetEquippedFirearm(ItemType? itemType)
    {
        ItemType? normalized = IsFirearmItem(itemType) ? itemType : null;
        ApplyEquippedFirearmInternal(normalized, notifyNetwork: true);
    }

    public void PressFireTrigger()
    {
        if (!HasLocalAuthority() || !IsFirearmEquipped || IsBlockedByState() || isReloading)
        {
            return;
        }

        if (fpsMovement != null && fpsMovement.MovementState == FPSMovementState.Sprinting)
        {
            return;
        }

        isTriggerHeld = true;
        if (activeWeapon.OnFirePressed())
        {
            FireMode mode = GetWeaponFireMode(activeWeapon);
            float interval = GetShotIntervalSeconds(activeWeapon);
            nextLocalShotFeedbackTime = Time.unscaledTime + interval;
            remainingBurstShots = mode == FireMode.Burst ? Mathf.Max(0, GetBurstLength(activeWeapon) - 1) : 0;
            ExecuteLocalShotEffects();
        }
    }

    public void ReleaseFireTrigger()
    {
        isTriggerHeld = false;
        remainingBurstShots = 0;
        if (activeWeapon != null)
        {
            activeWeapon.OnFireReleased();
        }
    }

    public void ToggleAim()
    {
        if (!HasLocalAuthority() || !IsFirearmEquipped || IsBlockedByState())
        {
            return;
        }

        SetAiming(!isAiming);
    }

    public void SetAiming(bool aiming)
    {
        if (!IsFirearmEquipped)
        {
            isAiming = false;
            UpdateHudLabels();
            return;
        }

        if (aiming && (isReloading || (fpsMovement != null && fpsMovement.MovementState == FPSMovementState.Sprinting)))
        {
            return;
        }

        if (isAiming == aiming)
        {
            return;
        }

        isAiming = aiming;
        if (aiming)
        {
            activeWeapon.OnAimPressed();
        }
        else
        {
            activeWeapon.OnAimReleased();
        }

        if (fpsAnimator != null && fpsControllerSettings != null && fpsControllerSettings.aimingMotion != null)
        {
            fpsAnimator.LinkAnimatorLayer(fpsControllerSettings.aimingMotion);
        }

        UpdateHudLabels();
    }

    public void TriggerReload()
    {
        if (!HasLocalAuthority() || !IsFirearmEquipped || IsBlockedByState() || isReloading)
        {
            return;
        }

        if (isTriggerHeld) ReleaseFireTrigger();
        if (isAiming) SetAiming(false);

        if (activeWeapon.OnReload())
        {
            isReloading = true;
            float duration = GetReloadDurationSeconds(activeWeapon);
            reloadEndsAtTime = Time.unscaledTime + duration;
            if (IsNetworkValid() && Object.HasStateAuthority)
            {
                NetworkedReloadCount++;
            }
        }
    }

    public void CycleFireMode()
    {
        if (!HasLocalAuthority() || !IsFirearmEquipped || IsBlockedByState())
        {
            return;
        }

        activeWeapon.OnChangeFireMode();
        UpdateHudLabels();
    }

    public void CycleScope()
    {
        if (!HasLocalAuthority() || !IsFirearmEquipped || !isAiming)
        {
            return;
        }

        activeWeapon.OnCycleScope();
        if (fpsAnimator != null && fpsControllerSettings != null && fpsControllerSettings.aimingMotion != null)
        {
            fpsAnimator.LinkAnimatorLayer(fpsControllerSettings.aimingMotion);
        }
    }

    private void ApplyEquippedFirearmInternal(ItemType? firearmType, bool notifyNetwork)
    {
        ResolveReferences();
        RebuildBindingLookup();

        int targetCode = EncodeFirearmCode(firearmType);
        if (currentEquippedFirearm == firearmType && lastAppliedNetworkCode == targetCode)
        {
            if (notifyNetwork && IsNetworkValid() && Object.HasStateAuthority && NetworkedFirearmCode != targetCode)
            {
                NetworkedFirearmCode = targetCode;
            }
            UpdateHudVisibility();
            return;
        }

        // Release current weapon cleanly first
        CancelPendingEquipCoroutine();
        if (activeWeapon != null)
        {
            isTriggerHeld = false;
            remainingBurstShots = 0;
            isReloading = false;

            if (isAiming)
            {
                activeWeapon.OnAimReleased();
                isAiming = false;
            }

            activeWeapon.OnFireReleased();
            activeWeapon.gameObject.SetActive(false);
            activeWeapon = null;
            activeBinding = null;
        }

        currentEquippedFirearm = firearmType;
        lastAppliedNetworkCode = targetCode;

        if (notifyNetwork && IsNetworkValid() && Object.HasStateAuthority && NetworkedFirearmCode != targetCode)
        {
            NetworkedFirearmCode = targetCode;
        }

        if (!firearmType.HasValue)
        {
            RestoreUnarmedAnimatorState();
            UpdateHudVisibility();
            return;
        }

        // At runtime, avoid blocking the main thread with synchronous Resources.Load
        // (large firearm prefabs can stall 1-3s and trigger PhotonCloudTimeout).
        bool alreadyLoaded = HasLoadedWeaponOrBinding(firearmType.Value);
        if (!alreadyLoaded && Application.isPlaying && isActiveAndEnabled)
        {
            pendingAsyncEquipFirearm = firearmType.Value;
            pendingEquipRoutine = StartCoroutine(LoadAndEquipFirearmAsync(firearmType.Value));
            UpdateHudVisibility();
            return;
        }

        FinishEquipFirearm(firearmType.Value);
    }

    private void FinishEquipFirearm(ItemType firearmType)
    {
        if (fpsAnimator != null)
        {
            try { fpsAnimator.Initialize(); }
            catch (Exception e) { Debug.LogWarning("[PlayerFirearmController] FPSAnimator.Initialize deferred: " + e.Message); }
        }

        if (fpsMovement != null)
        {
            try { fpsMovement.EnsureInitialized(); }
            catch (Exception e) { Debug.LogWarning("[PlayerFirearmController] FPSMovement.EnsureInitialized deferred: " + e.Message); }
        }

        Weapon weapon = GetOrInstantiateWeapon(firearmType, out FirearmBinding binding);
        if (weapon == null)
        {
            currentEquippedFirearm = null;
            lastAppliedNetworkCode = 0;
            RestoreUnarmedAnimatorState();
            UpdateHudVisibility();
            return;
        }

        activeWeapon = weapon;
        activeBinding = binding;
        weapon.gameObject.SetActive(true);
        weapon.OnEquip(gameObject);

        // Ensure local FOV matches active weapon (and never leaves remote camera modified)
        if (HasLocalAuthority() && userInput != null)
        {
            userInput.SetValue(FPSANames.IsAiming, false);
        }

        if (HasLocalAuthority())
        {
            EnsureMobileHud();
            UpdateHudVisibility();
            UpdateHudLabels();
        }
    }

    private bool HasLoadedWeaponOrBinding(ItemType firearmType)
    {
        if (instantiatedWeapons.TryGetValue(firearmType, out Weapon existing) && existing != null)
        {
            return true;
        }

        if (bindingLookup.TryGetValue(firearmType, out FirearmBinding binding) && binding != null && binding.weaponPrefab != null)
        {
            return true;
        }

        if (CachedResourceBindings.TryGetValue(firearmType, out FirearmBinding cached) && cached != null && cached.weaponPrefab != null)
        {
            bindingLookup[firearmType] = cached;
            return true;
        }

        return false;
    }

    private IEnumerator LoadAndEquipFirearmAsync(ItemType firearmType)
    {
        if (!HasLoadedWeaponOrBinding(firearmType))
        {
            ResourceRequest request = Resources.LoadAsync<FirearmDefinitionAsset>("Firearms/" + firearmType);
            yield return request;

            RegisterLoadedDefinition(firearmType, request != null ? request.asset as FirearmDefinitionAsset : null);
        }

        pendingEquipRoutine = null;

        if (!this || !isActiveAndEnabled)
        {
            yield break;
        }

        if (pendingAsyncEquipFirearm != firearmType || currentEquippedFirearm != firearmType)
        {
            yield break;
        }

        pendingAsyncEquipFirearm = null;
        FinishEquipFirearm(firearmType);
    }

    private IEnumerator PrewarmFirearmsAsync()
    {
        // Let initial Photon session handshake & first spawn ticks settle cleanly first.
        yield return new WaitForSecondsRealtime(0.5f);

        for (int i = 0; i < AllFirearmTypes.Length; i++)
        {
            if (!this || !isActiveAndEnabled)
            {
                prewarmRoutine = null;
                yield break;
            }

            ItemType type = AllFirearmTypes[i];
            if (!HasLoadedWeaponOrBinding(type))
            {
                ResourceRequest request = Resources.LoadAsync<FirearmDefinitionAsset>("Firearms/" + type);
                yield return request;

                if (!this)
                {
                    prewarmRoutine = null;
                    yield break;
                }

                RegisterLoadedDefinition(type, request != null ? request.asset as FirearmDefinitionAsset : null);

                // Spread frame work so NetworkRunner.Update() never starves Photon heartbeats.
                yield return null;
                yield return null;
            }
        }

        prewarmRoutine = null;
    }

    private FirearmBinding RegisterLoadedDefinition(ItemType firearmType, FirearmDefinitionAsset def)
    {
        if (def == null || def.weaponPrefab == null)
        {
            return null;
        }

        FirearmBinding loaded = new FirearmBinding
        {
            itemType = def.itemType,
            displayName = def.displayName,
            weaponPrefab = def.weaponPrefab,
            damagePerShot = def.damagePerShot,
            maxRange = def.maxRange,
            gunshotPitch = def.gunshotPitch
        };
        CachedResourceBindings[firearmType] = loaded;
        bindingLookup[firearmType] = loaded;
        return loaded;
    }

    private void CancelPendingEquipCoroutine()
    {
        pendingAsyncEquipFirearm = null;
        if (pendingEquipRoutine != null)
        {
            StopCoroutine(pendingEquipRoutine);
            pendingEquipRoutine = null;
        }
    }

    private void CancelAsyncLoading()
    {
        CancelPendingEquipCoroutine();
        if (prewarmRoutine != null)
        {
            StopCoroutine(prewarmRoutine);
            prewarmRoutine = null;
        }
        hasStartedPrewarm = false;
    }

    private void RestoreUnarmedAnimatorState()
    {
        if (userInput != null)
        {
            userInput.SetValue(FPSANames.IsAiming, false);
            userInput.SetValue("SensitivityMultiplier", 1f);
        }

        if (HasLocalAuthority() && fpsCameraController != null)
        {
            fpsCameraController.UpdateTargetFOV(defaultCameraFov);
        }

        if (fpsAnimator != null && fpsAnimator.HasLinkedProfile)
        {
            fpsAnimator.UnlinkAnimatorProfile();
        }

        if (playablesController != null)
        {
            playablesController.StopAnimation(0.1f);
            playablesController.StopPose(0.1f);
            if (unarmedController != null && animator != null && animator.runtimeAnimatorController != unarmedController)
            {
                playablesController.UpdateAnimatorController(unarmedController);
            }
        }
        else if (unarmedController != null && animator != null && animator.runtimeAnimatorController != unarmedController)
        {
            animator.runtimeAnimatorController = unarmedController;
        }
    }

    private Weapon GetOrInstantiateWeapon(ItemType firearmType, out FirearmBinding binding)
    {
        if (!bindingLookup.TryGetValue(firearmType, out binding) || binding == null || binding.weaponPrefab == null)
        {
            binding = TryLoadLazyFirearmBinding(firearmType);
        }

        if (instantiatedWeapons.TryGetValue(firearmType, out Weapon existing) && existing != null)
        {
            return existing;
        }

        if (binding == null || binding.weaponPrefab == null)
        {
            Debug.LogWarning($"[PlayerFirearmController] Missing firearm prefab binding for {firearmType}.");
            return null;
        }

        Transform targetBone = ResolveWeaponBone();
        if (targetBone == null)
        {
            Debug.LogWarning("[PlayerFirearmController] Could not resolve IK WeaponBone on player.");
            return null;
        }

        GameObject instance = Instantiate(binding.weaponPrefab, targetBone);
        instance.name = binding.weaponPrefab.name;
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;
        instance.SetActive(false);

        Weapon weapon = instance.GetComponent<Weapon>();
        if (weapon == null)
        {
            Debug.LogWarning($"[PlayerFirearmController] Prefab {binding.weaponPrefab.name} has no Weapon component.");
            Destroy(instance);
            return null;
        }

        instantiatedWeapons[firearmType] = weapon;
        return weapon;
    }

    private void TickHeldFireFeedback()
    {
        if (!isTriggerHeld || activeWeapon == null || isReloading)
        {
            return;
        }

        FireMode mode = GetWeaponFireMode(activeWeapon);
        if (mode == FireMode.Semi)
        {
            return;
        }

        if (Time.unscaledTime < nextLocalShotFeedbackTime)
        {
            return;
        }

        if (mode == FireMode.Burst)
        {
            if (remainingBurstShots <= 0)
            {
                isTriggerHeld = false;
                return;
            }
            remainingBurstShots--;
        }

        nextLocalShotFeedbackTime = Time.unscaledTime + GetShotIntervalSeconds(activeWeapon);
        ExecuteLocalShotEffects();
    }

    private void ExecuteLocalShotEffects()
    {
        if (IsNetworkValid() && Object.HasStateAuthority)
        {
            NetworkedFireCount++;
        }

        PlayGunshotAudio();
        PerformHitscanShot();
    }

    private void PlayRemoteFireVisuals()
    {
        if (activeWeapon == null) return;

        Animator weaponAnim = activeWeapon.GetComponentInChildren<Animator>();
        if (weaponAnim != null)
        {
            weaponAnim.Play("Fire", 0, 0f);
        }

        PlayGunshotAudio();
    }

    private void PlayRemoteReloadVisuals()
    {
        if (activeWeapon == null) return;
        activeWeapon.OnReload();
    }

    private void PerformHitscanShot()
    {
        if (playerCamera == null)
        {
            playerCamera = GetComponentInChildren<Camera>(true);
        }
        if (playerCamera == null) return;

        float range = activeBinding != null && activeBinding.maxRange > 0f ? activeBinding.maxRange : 100f;
        float damage = activeBinding != null && activeBinding.damagePerShot > 0f ? activeBinding.damagePerShot : 25f;

        Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
        RaycastHit[] hits = Physics.RaycastAll(ray, range, hitMask, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0) return;

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.collider == null || hit.collider.transform.root == transform.root)
            {
                continue;
            }

            SpawnImpactFlash(hit.point, hit.normal);

            AnimalAI animal = hit.collider.GetComponentInParent<AnimalAI>();
            if (animal != null)
            {
                animal.TakeDamage(damage);
                return;
            }

            FusionPlayerSurvival targetPlayer = hit.collider.GetComponentInParent<FusionPlayerSurvival>();
            if (targetPlayer != null && targetPlayer.gameObject != gameObject)
            {
                FusionPlayerCombat fusionCombat = GetComponent<FusionPlayerCombat>();
                if (fusionCombat != null)
                {
                    fusionCombat.RequestPlayerDamage(targetPlayer.transform.position, damage);
                }
                return;
            }

            return;
        }
    }

    private void SpawnImpactFlash(Vector3 point, Vector3 normal)
    {
        GameObject fx = new GameObject("BulletImpactFX");
        fx.transform.position = point + normal * 0.015f;
        fx.transform.rotation = Quaternion.LookRotation(normal);

        ParticleSystem ps = fx.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.duration = 0.25f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 4.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.045f);
        main.startColor = new Color(1f, 0.85f, 0.45f, 1f);
        main.gravityModifier = 0.6f;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 8) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 32f;
        shape.radius = 0.015f;

        var psr = fx.GetComponent<ParticleSystemRenderer>();
        if (psr != null)
        {
            if (cachedImpactMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
                if (shader != null)
                {
                    cachedImpactMaterial = new Material(shader);
                    cachedImpactMaterial.color = new Color(1f, 0.88f, 0.52f, 1f);
                }
            }
            if (cachedImpactMaterial != null)
            {
                psr.sharedMaterial = cachedImpactMaterial;
            }
        }

        ps.Play();
        Destroy(fx, 0.5f);
    }

    private void PlayGunshotAudio()
    {
        EnsureAudioSource();
        if (gunshotAudioSource == null) return;

        if (cachedGunshotClip == null)
        {
            cachedGunshotClip = CreateProceduralGunshotClip();
        }

        float basePitch = activeBinding != null && activeBinding.gunshotPitch > 0f ? activeBinding.gunshotPitch : 1f;
        gunshotAudioSource.pitch = basePitch * UnityEngine.Random.Range(0.96f, 1.04f);
        gunshotAudioSource.PlayOneShot(cachedGunshotClip, gunshotVolume);
    }

    private static AudioClip CreateProceduralGunshotClip()
    {
        const int sampleRate = 22050;
        const float duration = 0.18f;
        int sampleCount = Mathf.RoundToInt(sampleRate * duration);
        float[] samples = new float[sampleCount];
        System.Random rng = new System.Random(1337);

        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float crack = Mathf.Exp(-t * 48f) * Mathf.Sin(2f * Mathf.PI * (190f - 120f * t) * t);
            float noise = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 24f);
            float body = Mathf.Exp(-t * 15f) * Mathf.Sin(2f * Mathf.PI * 75f * t) * 0.45f;
            samples[i] = Mathf.Clamp((crack * 0.7f + noise * 0.65f + body) * 0.85f, -1f, 1f);
        }

        AudioClip clip = AudioClip.Create("ProceduralGunshot", sampleCount, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    private void HandleKeyboardShortcuts()
    {
        if (!allowKeyboardControls) return;

        bool pointerOverUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        if (Input.GetKeyDown(KeyCode.F) || (!pointerOverUi && Input.GetMouseButtonDown(0)))
        {
            PressFireTrigger();
        }
        else if (Input.GetKeyUp(KeyCode.F) || Input.GetMouseButtonUp(0))
        {
            if (isTriggerHeld) ReleaseFireTrigger();
        }

        if (Input.GetKeyDown(KeyCode.Q) || (!pointerOverUi && Input.GetMouseButtonDown(1)))
        {
            ToggleAim();
        }

        if (Input.GetKeyDown(KeyCode.R))
        {
            TriggerReload();
        }

        if (Input.GetKeyDown(KeyCode.B))
        {
            CycleFireMode();
        }

        if (Input.GetKeyDown(KeyCode.V))
        {
            CycleScope();
        }
    }

    private void EnsureMobileHud()
    {
        if (hudRoot != null || !HasLocalAuthority()) return;

        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return;

        hudRoot = new GameObject("FirearmTestHUD", typeof(RectTransform));
        hudRoot.transform.SetParent(canvas.transform, false);
        var rootRect = (RectTransform)hudRoot.transform;
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;

        // FIRE button (hold-capable, positioned where ATTACK button sits)
        GameObject fireBtnObj = CreateHudButton(hudRoot.transform, "FirearmFireButton", "FIRE",
            new Vector2(-260f, 130f), new Vector2(150f, 92f), new Color(0.76f, 0.22f, 0.16f, 0.92f), 26f, out _, out _);
        HoldPointerTrigger holdTrigger = fireBtnObj.AddComponent<HoldPointerTrigger>();
        holdTrigger.Pressed = PressFireTrigger;
        holdTrigger.Released = ReleaseFireTrigger;

        // AIM toggle button above FIRE
        CreateHudButton(hudRoot.transform, "FirearmAimButton", "AIM",
            new Vector2(-260f, 238f), new Vector2(126f, 68f), new Color(0.18f, 0.28f, 0.42f, 0.90f), 22f,
            out Button aimBtn, out aimButtonLabel);
        aimButtonImage = aimBtn.GetComponent<Image>();
        aimBtn.onClick.AddListener(ToggleAim);

        // RELOAD button to the left of FIRE
        CreateHudButton(hudRoot.transform, "FirearmReloadButton", "RELOAD",
            new Vector2(-418f, 130f), new Vector2(130f, 68f), new Color(0.22f, 0.34f, 0.26f, 0.90f), 20f,
            out Button reloadBtn, out _);
        reloadBtn.onClick.AddListener(TriggerReload);

        // FIRE MODE button above RELOAD
        CreateHudButton(hudRoot.transform, "FirearmModeButton", "SEMI",
            new Vector2(-418f, 214f), new Vector2(130f, 56f), new Color(0.24f, 0.24f, 0.28f, 0.90f), 19f,
            out modeButton, out modeButtonLabel);
        modeButton.onClick.AddListener(CycleFireMode);

        // Subtle weapon badge above hotbar
        GameObject badgeObj = new GameObject("FirearmBadge", typeof(RectTransform), typeof(Image));
        badgeObj.transform.SetParent(hudRoot.transform, false);
        var badgeRect = (RectTransform)badgeObj.transform;
        badgeRect.anchorMin = new Vector2(0.5f, 0f);
        badgeRect.anchorMax = new Vector2(0.5f, 0f);
        badgeRect.pivot = new Vector2(0.5f, 0f);
        badgeRect.anchoredPosition = new Vector2(0f, 118f);
        badgeRect.sizeDelta = new Vector2(280f, 38f);
        var badgeBg = badgeObj.GetComponent<Image>();
        badgeBg.color = new Color(0.08f, 0.10f, 0.14f, 0.72f);
        badgeBg.raycastTarget = false;

        GameObject badgeTextObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        badgeTextObj.transform.SetParent(badgeObj.transform, false);
        var badgeTextRect = (RectTransform)badgeTextObj.transform;
        badgeTextRect.anchorMin = Vector2.zero;
        badgeTextRect.anchorMax = Vector2.one;
        badgeTextRect.offsetMin = new Vector2(8f, 2f);
        badgeTextRect.offsetMax = new Vector2(-8f, -2f);
        weaponBadgeLabel = badgeTextObj.GetComponent<TextMeshProUGUI>();
        weaponBadgeLabel.fontSize = 18f;
        weaponBadgeLabel.fontStyle = FontStyles.Bold;
        weaponBadgeLabel.alignment = TextAlignmentOptions.Center;
        weaponBadgeLabel.color = Color.white;
        weaponBadgeLabel.raycastTarget = false;

        hudRoot.SetActive(false);
    }

    private static GameObject CreateHudButton(
        Transform parent,
        string objectName,
        string label,
        Vector2 anchoredPosition,
        Vector2 size,
        Color backgroundColor,
        float fontSize,
        out Button button,
        out TMP_Text labelText)
    {
        GameObject obj = new GameObject(objectName, typeof(RectTransform), typeof(Image), typeof(Button));
        obj.transform.SetParent(parent, false);

        var rect = (RectTransform)obj.transform;
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;

        Image img = obj.GetComponent<Image>();
        img.color = backgroundColor;

        button = obj.GetComponent<Button>();
        button.targetGraphic = img;

        GameObject labelObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObj.transform.SetParent(obj.transform, false);
        var labelRect = (RectTransform)labelObj.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(4f, 4f);
        labelRect.offsetMax = new Vector2(-4f, -4f);

        labelText = labelObj.GetComponent<TextMeshProUGUI>();
        labelText.text = label;
        labelText.fontSize = fontSize;
        labelText.fontStyle = FontStyles.Bold;
        labelText.alignment = TextAlignmentOptions.Center;
        labelText.color = Color.white;
        labelText.raycastTarget = false;

        return obj;
    }

    private void UpdateHudVisibility()
    {
        if (hudRoot == null) return;
        bool shouldShow = HasLocalAuthority() && IsFirearmEquipped && !IsBlockedByState();
        if (hudRoot.activeSelf != shouldShow)
        {
            hudRoot.SetActive(shouldShow);
        }
    }

    private void UpdateHudLabels()
    {
        if (hudRoot == null) return;

        if (aimButtonImage != null)
        {
            aimButtonImage.color = isAiming
                ? new Color(0.86f, 0.58f, 0.14f, 0.95f)
                : new Color(0.18f, 0.28f, 0.42f, 0.90f);
        }

        if (aimButtonLabel != null)
        {
            aimButtonLabel.text = isAiming ? "AIMING" : "AIM";
        }

        FireMode mode = activeWeapon != null ? GetWeaponFireMode(activeWeapon) : FireMode.Semi;
        bool canSwitchMode = activeWeapon != null && (SupportsAuto(activeWeapon) || SupportsBurst(activeWeapon));

        if (modeButton != null)
        {
            modeButton.gameObject.SetActive(canSwitchMode);
        }

        if (modeButtonLabel != null)
        {
            modeButtonLabel.text = mode.ToString().ToUpperInvariant();
        }

        if (weaponBadgeLabel != null && activeBinding != null)
        {
            string weaponName = !string.IsNullOrWhiteSpace(activeBinding.displayName)
                ? activeBinding.displayName
                : activeBinding.itemType.ToString();
            weaponBadgeLabel.text = $"{weaponName}  |  {mode.ToString().ToUpperInvariant()}";
        }
    }

    private void DestroyMobileHud()
    {
        if (hudRoot != null)
        {
            Destroy(hudRoot);
            hudRoot = null;
            aimButtonImage = null;
            aimButtonLabel = null;
            modeButtonLabel = null;
            weaponBadgeLabel = null;
            modeButton = null;
        }
    }

    private void CleanupRuntimeState()
    {
        CancelAsyncLoading();
        if (activeWeapon != null)
        {
            activeWeapon.OnFireReleased();
            activeWeapon = null;
        }
        isTriggerHeld = false;
        isAiming = false;
        isReloading = false;
        currentEquippedFirearm = null;
        DestroyMobileHud();
    }

    private void ResolveReferences()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (fpsAnimator == null) fpsAnimator = GetComponent<FPSAnimator>();
        if (playablesController == null) playablesController = GetComponent<IPlayablesController>();
        if (userInput == null) userInput = GetComponent<UserInputController>();
        if (fpsCameraController == null) fpsCameraController = GetComponentInChildren<FPSCameraController>(true);
        if (fpsMovement == null) fpsMovement = GetComponent<FPSMovement>();
        if (fpsController == null) fpsController = GetComponent<FPSController>();
        if (cachedSurvival == null) cachedSurvival = GetComponent<FusionPlayerSurvival>();
        if (cachedMovement == null) cachedMovement = GetComponent<FusionPlayerMovement>();
        if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>(true);

        if (fpsController != null && fpsControllerSettings == null && ControllerSettingsField != null)
        {
            fpsControllerSettings = ControllerSettingsField.GetValue(fpsController) as FPSControllerSettings;
        }

        if (unarmedController == null)
        {
            if (fpsControllerSettings != null && fpsControllerSettings.unarmedController != null)
            {
                unarmedController = fpsControllerSettings.unarmedController;
            }
            else if (animator != null && animator.runtimeAnimatorController != null)
            {
                unarmedController = animator.runtimeAnimatorController;
            }
        }
    }

    private void EnsureAudioSource()
    {
        if (gunshotAudioSource != null) return;
        gunshotAudioSource = gameObject.AddComponent<AudioSource>();
        gunshotAudioSource.playOnAwake = false;
        gunshotAudioSource.spatialBlend = HasLocalAuthority() ? 0f : 1f;
        gunshotAudioSource.maxDistance = 45f;
    }

    private Transform ResolveWeaponBone()
    {
        if (weaponBone != null) return weaponBone;

        KRigComponent rigComponent = GetComponentInChildren<KRigComponent>(true);
        if (rigComponent != null && fpsControllerSettings != null)
        {
            weaponBone = rigComponent.GetRigTransform(fpsControllerSettings.weaponBone);
        }

        if (weaponBone == null)
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].name == "IK WeaponBone")
                {
                    weaponBone = all[i];
                    break;
                }
            }
        }

        return weaponBone;
    }

    private FirearmBinding TryLoadLazyFirearmBinding(ItemType firearmType)
    {
        if (CachedResourceBindings.TryGetValue(firearmType, out FirearmBinding cached) && cached != null && cached.weaponPrefab != null)
        {
            bindingLookup[firearmType] = cached;
            return cached;
        }

        string resourcePath = "Firearms/" + firearmType;
        FirearmDefinitionAsset def = Resources.Load<FirearmDefinitionAsset>(resourcePath);
        return RegisterLoadedDefinition(firearmType, def);
    }

    private void RebuildBindingLookup()
    {
        bindingLookup.Clear();
        if (firearmBindings != null)
        {
            for (int i = 0; i < firearmBindings.Count; i++)
            {
                FirearmBinding b = firearmBindings[i];
                if (b != null && !bindingLookup.ContainsKey(b.itemType))
                {
                    bindingLookup.Add(b.itemType, b);
                }
            }
        }

        foreach (var kvp in CachedResourceBindings)
        {
            if (kvp.Value != null && kvp.Value.weaponPrefab != null && !bindingLookup.ContainsKey(kvp.Key))
            {
                bindingLookup.Add(kvp.Key, kvp.Value);
            }
        }
    }

    private bool IsNetworkValid()
    {
        return Runner != null && Object != null && Object.IsValid;
    }

    private bool HasLocalAuthority()
    {
        if (Object != null && Object.IsValid)
        {
            return Object.HasStateAuthority;
        }
        return true;
    }

    private bool IsBlockedByState()
    {
        if (IsNetworkValid())
        {
            if (cachedSurvival != null && cachedSurvival.Object != null && cachedSurvival.Object.IsValid && cachedSurvival.IsDowned)
            {
                return true;
            }
        }

        if (cachedMovement != null && cachedMovement.ControlsBlocked)
        {
            return true;
        }

        return false;
    }

    private static int EncodeFirearmCode(ItemType? firearmType)
    {
        return firearmType.HasValue && IsFirearmItem(firearmType.Value) ? (int)firearmType.Value + 1 : 0;
    }

    private static ItemType? DecodeFirearmCode(int code)
    {
        if (code <= 0) return null;
        int raw = code - 1;
        if (!Enum.IsDefined(typeof(ItemType), raw)) return null;
        ItemType type = (ItemType)raw;
        return IsFirearmItem(type) ? type : (ItemType?)null;
    }

    private static float GetShotIntervalSeconds(Weapon weapon)
    {
        if (weapon == null || FireRateField == null) return 0.15f;
        float rate = (float)FireRateField.GetValue(weapon);
        return rate > 1f ? 60f / rate : 0.2f;
    }

    private static FireMode GetWeaponFireMode(Weapon weapon)
    {
        if (weapon == null || FireModeField == null) return FireMode.Semi;
        return (FireMode)FireModeField.GetValue(weapon);
    }

    private static bool SupportsAuto(Weapon weapon)
    {
        return weapon != null && SupportsAutoField != null && (bool)SupportsAutoField.GetValue(weapon);
    }

    private static bool SupportsBurst(Weapon weapon)
    {
        return weapon != null && SupportsBurstField != null && (bool)SupportsBurstField.GetValue(weapon);
    }

    private static int GetBurstLength(Weapon weapon)
    {
        return weapon != null && BurstLengthField != null ? (int)BurstLengthField.GetValue(weapon) : 3;
    }

    private static float GetReloadDurationSeconds(Weapon weapon)
    {
        if (weapon != null && ReloadClipField != null)
        {
            FPSAnimationAsset asset = ReloadClipField.GetValue(weapon) as FPSAnimationAsset;
            if (asset != null && asset.clip != null && asset.clip.length > 0.1f)
            {
                return asset.clip.length * 0.9f;
            }
        }
        return 1.8f;
    }
}
