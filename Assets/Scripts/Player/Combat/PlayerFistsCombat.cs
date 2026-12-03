using System;
using System.Collections;
using System.Reflection;
using Demo.Scripts.Runtime.Character;
using Demo.Scripts.Runtime.Item;
using Fusion;
using KINEMATION.FPSAnimationFramework.Runtime.Core;
using KINEMATION.FPSAnimationFramework.Runtime.Playables;
using KINEMATION.Shared.KAnimationCore.Runtime.Input;
using KINEMATION.Shared.KAnimationCore.Runtime.Rig;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Photon Fusion 2 Shared-Mode Fists combat controller backed by KINEMATION SAS Fists.prefab
/// (AnimatorProfile_Fists + Fists_Equip + Fists_Punch).
/// Automatically activates whenever the player is holding nothing in the hotbar (empty hotbar,
/// empty slot selected, or double-tapping an occupied slot to stow the item and switch to Fists).
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(205)]
public class PlayerFistsCombat : NetworkBehaviour
{
    [Header("KINEMATION Fists Assets")]
    [SerializeField] private GameObject fistsPrefab;
    [SerializeField] private RuntimeAnimatorController unarmedController;
    [SerializeField] private FPSAnimationAsset punchAnimationOverride;

    [Header("Punch Timing & Hit Detection")]
    [SerializeField] private float punchCooldownSeconds = 0.72f;
    [SerializeField] private float hitDelaySeconds = 0.18f;
    [SerializeField] private float punchRange = 1.95f;
    [SerializeField] private float punchRadius = 0.22f;
    [SerializeField] private LayerMask hitMask = ~0;

    [Header("Damage")]
    [SerializeField] private float animalDamagePerPunch = 14f;
    [SerializeField] private float playerDamagePerPunch = 10f;

    [Header("Desktop Shortcuts")]
    [SerializeField] private bool allowKeyboardControls = true;

    [Header("Audio & Feel")]
    [SerializeField, Range(0f, 1f)] private float whooshVolume = 0.55f;
    [SerializeField, Range(0f, 1f)] private float impactVolume = 0.75f;

    [Networked] private NetworkBool NetworkedFistsEquipped { get; set; }
    [Networked] private byte NetworkedPunchCount { get; set; }

    private Animator animator;
    private FPSAnimator fpsAnimator;
    private IPlayablesController playablesController;
    private UserInputController userInput;
    private FPSMovement fpsMovement;
    private FPSController fpsController;
    private FPSControllerSettings fpsControllerSettings;
    private FusionPlayerSurvival cachedSurvival;
    private FusionPlayerMovement cachedMovement;
    private Camera playerCamera;
    private Transform weaponBone;

    private GameObject fistsInstance;
    private MeleeWeapon fistsMeleeWeapon;
    private FPSAnimationAsset cachedPunchAsset;
    private AudioSource punchAudioSource;
    private AudioClip cachedWhooshClip;
    private AudioClip cachedImpactClip;
    private Material cachedImpactMaterial;

    private readonly RaycastHit[] sphereCastHits = new RaycastHit[12];

    private bool fistsEquipped;
    private bool hasAppliedNetworkState;
    private bool lastAppliedNetworkEquipped;
    private byte visiblePunchCount;
    private float nextPunchTime;
    private Coroutine punchHitRoutine;

    // Subtle camera punch feel (decayed in LateUpdate)
    private Vector3 cameraPunchAngles;
    private Vector3 cameraPunchVelocity;

    // Mobile HUD (local player only)
    private GameObject hudRoot;

    private static readonly FieldInfo MeleeAttackField = typeof(MeleeWeapon).GetField("meleeAttackAnimation", BindingFlags.NonPublic | BindingFlags.Instance);
    private static readonly FieldInfo ControllerSettingsField = typeof(FPSController).GetField("settings", BindingFlags.NonPublic | BindingFlags.Instance);

    public bool IsFistsEquipped => fistsEquipped;

    private void Awake()
    {
        ResolveReferences();
    }

    public override void Spawned()
    {
        ResolveReferences();
        visiblePunchCount = NetworkedPunchCount;

        if (!HasLocalAuthority())
        {
            ApplyFistsEquippedInternal(NetworkedFistsEquipped, notifyNetwork: false, unlinkWhenUnequipping: true);
        }
        else
        {
            EnsureMobileHud();
            UpdateHudVisibility();
        }
    }

    public override void Render()
    {
        if (!IsNetworkValid()) return;

        if (!HasLocalAuthority())
        {
            bool netEquipped = NetworkedFistsEquipped;
            if (!hasAppliedNetworkState || lastAppliedNetworkEquipped != netEquipped)
            {
                ApplyFistsEquippedInternal(netEquipped, notifyNetwork: false, unlinkWhenUnequipping: true);
            }

            if (visiblePunchCount != NetworkedPunchCount)
            {
                visiblePunchCount = NetworkedPunchCount;
                PlayPunchAnimationVisual();
            }
        }
        else
        {
            visiblePunchCount = NetworkedPunchCount;
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        CleanupRuntime();
    }

    private void OnDisable()
    {
        StopPendingPunchRoutine();
        DestroyMobileHud();
    }

    private void OnDestroy()
    {
        CleanupRuntime();
    }

    private void Update()
    {
        if (!Application.isPlaying) return;

        // Keep AnimatorProfile_Fists linked if FPSAnimator finished initializing a frame later
        if (fistsEquipped && fistsInstance != null && fpsAnimator != null && !fpsAnimator.HasLinkedProfile)
        {
            try
            {
                fpsAnimator.Initialize();
                fpsAnimator.LinkAnimatorProfile(fistsInstance);
            }
            catch (Exception)
            {
                // Ignore until graph is ready
            }
        }

        if (!HasLocalAuthority()) return;

        if (!fistsEquipped)
        {
            UpdateHudVisibility();
            return;
        }

        // Keep spine stabilized during Fists sprint so A_Fists_Pose (authored at +27 deg pelvis yaw)
        // does not twist ~35-55 deg to the left when C_Unarmed_Sprint_Fwd plays underneath.
        if (userInput != null)
        {
            userInput.SetValue(FPSANames.StabilizationWeight, 1f);
            userInput.SetValue("LookLayerWeight", 1f);
        }

        EnsureMobileHud();
        UpdateHudVisibility();

        if (IsBlockedByState())
        {
            return;
        }

        HandleKeyboardShortcuts();
    }

    private void LateUpdate()
    {
        if (!Application.isPlaying || !HasLocalAuthority()) return;
        if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>(true);
        if (playerCamera == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f || dt > 0.25f) return;

        float decay = Mathf.Exp(-15f * dt);
        cameraPunchAngles = Vector3.Lerp(Vector3.zero, cameraPunchAngles + (cameraPunchVelocity * dt * 0.16f), decay);
        cameraPunchVelocity *= decay;

        if (cameraPunchAngles.sqrMagnitude > 0.0001f)
        {
            playerCamera.transform.rotation *= Quaternion.Euler(cameraPunchAngles);
        }
    }

    /// <summary>
    /// Equip or unequip Fists. Set unlinkWhenUnequipping=false when immediately handing off to a Firearm
    /// that will link its own AnimatorProfile on the same frame.
    /// </summary>
    public void SetFistsEquipped(bool equipped, bool unlinkWhenUnequipping = true)
    {
        ApplyFistsEquippedInternal(equipped, notifyNetwork: true, unlinkWhenUnequipping: unlinkWhenUnequipping);
    }

    public bool TryPunch()
    {
        if (!HasLocalAuthority() || !fistsEquipped || IsBlockedByState())
        {
            return false;
        }

        if (Time.unscaledTime < nextPunchTime)
        {
            return false;
        }

        nextPunchTime = Time.unscaledTime + Mathf.Max(0.2f, punchCooldownSeconds);

        PlayPunchAnimationVisual();

        if (IsNetworkValid() && Object.HasStateAuthority)
        {
            NetworkedPunchCount++;
        }

        // Tactile swing camera punch kick
        cameraPunchVelocity += new Vector3(-9f, UnityEngine.Random.Range(-6f, 6f), 4f);

        StopPendingPunchRoutine();
        if (Application.isPlaying && isActiveAndEnabled)
        {
            punchHitRoutine = StartCoroutine(ResolvePunchHitAfterDelay());
        }
        else
        {
            PerformPunchHitCheck();
        }

        return true;
    }

    private void ApplyFistsEquippedInternal(bool equipped, bool notifyNetwork, bool unlinkWhenUnequipping)
    {
        ResolveReferences();

        bool stateChanged = !hasAppliedNetworkState || fistsEquipped != equipped;
        fistsEquipped = equipped;
        hasAppliedNetworkState = true;
        lastAppliedNetworkEquipped = equipped;

        if (notifyNetwork && IsNetworkValid() && Object.HasStateAuthority && NetworkedFistsEquipped != equipped)
        {
            NetworkedFistsEquipped = equipped;
        }

        if (!equipped)
        {
            StopPendingPunchRoutine();
            if (fistsInstance != null)
            {
                fistsInstance.SetActive(false);
            }

            if (stateChanged && unlinkWhenUnequipping)
            {
                if (fpsAnimator != null && fpsAnimator.HasLinkedProfile)
                {
                    fpsAnimator.UnlinkAnimatorProfile();
                }
                if (playablesController != null)
                {
                    playablesController.StopAnimation(0.08f);
                    playablesController.StopPose(0.08f);
                }
            }

            UpdateHudVisibility();
            return;
        }

        if (!stateChanged && fistsInstance != null && fistsInstance.activeSelf)
        {
            UpdateHudVisibility();
            return;
        }

        if (fpsAnimator != null)
        {
            try { fpsAnimator.Initialize(); }
            catch (Exception e) { Debug.LogWarning("[PlayerFistsCombat] FPSAnimator.Initialize deferred: " + e.Message); }
        }

        if (fpsMovement != null)
        {
            try { fpsMovement.EnsureInitialized(); }
            catch (Exception e) { Debug.LogWarning("[PlayerFistsCombat] FPSMovement.EnsureInitialized deferred: " + e.Message); }
        }

        if (EnsureFistsInstance())
        {
            fistsInstance.SetActive(true);
            if (fistsMeleeWeapon != null)
            {
                fistsMeleeWeapon.OnEquip(gameObject);
            }
            else if (fpsAnimator != null)
            {
                fpsAnimator.LinkAnimatorProfile(fistsInstance);
            }
        }

        if (HasLocalAuthority())
        {
            EnsureMobileHud();
            UpdateHudVisibility();
        }
    }

    private bool EnsureFistsInstance()
    {
        if (fistsInstance != null)
        {
            return true;
        }

        if (fistsPrefab == null)
        {
            Debug.LogWarning("[PlayerFistsCombat] fistsPrefab is not assigned on player prefab.");
            return false;
        }

        Transform parentBone = ResolveWeaponBone();
        fistsInstance = Instantiate(fistsPrefab, parentBone != null ? parentBone : transform);
        fistsInstance.name = fistsPrefab.name;
        fistsInstance.transform.localPosition = Vector3.zero;
        fistsInstance.transform.localRotation = Quaternion.identity;
        fistsInstance.transform.localScale = Vector3.one;
        fistsInstance.SetActive(false);

        fistsMeleeWeapon = fistsInstance.GetComponent<MeleeWeapon>();
        if (cachedPunchAsset == null)
        {
            cachedPunchAsset = punchAnimationOverride;
            if (cachedPunchAsset == null && fistsMeleeWeapon != null && MeleeAttackField != null)
            {
                cachedPunchAsset = MeleeAttackField.GetValue(fistsMeleeWeapon) as FPSAnimationAsset;
            }
        }

        return true;
    }

    private void PlayPunchAnimationVisual()
    {
        ResolveReferences();

        FPSAnimationAsset clip = punchAnimationOverride != null ? punchAnimationOverride : cachedPunchAsset;
        if (clip == null && fistsMeleeWeapon != null && MeleeAttackField != null)
        {
            clip = MeleeAttackField.GetValue(fistsMeleeWeapon) as FPSAnimationAsset;
            cachedPunchAsset = clip;
        }

        if (playablesController != null && clip != null && FPSAnimationAsset.IsValid(clip))
        {
            playablesController.PlayAnimation(clip, 0f);
        }
        else if (fistsMeleeWeapon != null)
        {
            fistsMeleeWeapon.OnFirePressed();
        }

        PlayWhooshAudio();
    }

    private IEnumerator ResolvePunchHitAfterDelay()
    {
        if (hitDelaySeconds > 0f)
        {
            yield return new WaitForSeconds(hitDelaySeconds);
        }

        punchHitRoutine = null;
        if (!fistsEquipped || IsBlockedByState())
        {
            yield break;
        }

        PerformPunchHitCheck();
    }

    private void PerformPunchHitCheck()
    {
        if (playerCamera == null)
        {
            playerCamera = GetComponentInChildren<Camera>(true);
        }
        if (playerCamera == null) return;

        Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
        int hitCount = Physics.SphereCastNonAlloc(
            ray,
            punchRadius,
            sphereCastHits,
            punchRange,
            hitMask,
            QueryTriggerInteraction.Ignore);

        if (hitCount <= 0) return;

        int closestIndex = -1;
        float closestDist = float.MaxValue;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit candidate = sphereCastHits[i];
            if (candidate.collider == null || candidate.collider.transform.root == transform.root)
            {
                continue;
            }
            if (candidate.distance < closestDist)
            {
                closestDist = candidate.distance;
                closestIndex = i;
            }
        }

        if (closestIndex < 0) return;

        RaycastHit hit = sphereCastHits[closestIndex];
        PlayImpactAudio();
        SpawnImpactBurst(hit.point, hit.normal);
        cameraPunchVelocity += new Vector3(14f, UnityEngine.Random.Range(-7f, 7f), -5f);

        AnimalAI animal = hit.collider.GetComponentInParent<AnimalAI>();
        if (animal != null)
        {
            animal.TakeDamage(animalDamagePerPunch);
            return;
        }

        FusionPlayerSurvival targetPlayer = hit.collider.GetComponentInParent<FusionPlayerSurvival>();
        if (targetPlayer != null && targetPlayer.gameObject != gameObject)
        {
            FusionPlayerCombat fusionCombat = GetComponent<FusionPlayerCombat>();
            if (fusionCombat != null)
            {
                fusionCombat.RequestPlayerDamage(targetPlayer.transform.position, playerDamagePerPunch);
            }
        }
    }

    private void SpawnImpactBurst(Vector3 point, Vector3 normal)
    {
        if (!Application.isPlaying) return;

        GameObject fx = new GameObject("PunchImpactFX");
        fx.transform.position = point + normal * 0.02f;
        fx.transform.rotation = Quaternion.LookRotation(normal.sqrMagnitude > 0.001f ? normal : Vector3.up);

        ParticleSystem ps = fx.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.duration = 0.22f;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 2.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.045f);
        main.startColor = new Color(0.95f, 0.90f, 0.80f, 0.9f);
        main.gravityModifier = 0.4f;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 6) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 38f;
        shape.radius = 0.02f;

        var psr = fx.GetComponent<ParticleSystemRenderer>();
        if (psr != null)
        {
            if (cachedImpactMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
                if (shader != null)
                {
                    cachedImpactMaterial = new Material(shader);
                    cachedImpactMaterial.color = new Color(0.95f, 0.90f, 0.80f, 0.9f);
                }
            }
            if (cachedImpactMaterial != null)
            {
                psr.sharedMaterial = cachedImpactMaterial;
            }
        }

        ps.Play();
        Destroy(fx, 0.45f);
    }

    private void PlayWhooshAudio()
    {
        EnsureAudioSource();
        if (punchAudioSource == null) return;
        if (cachedWhooshClip == null) cachedWhooshClip = CreateWhooshClip();
        punchAudioSource.pitch = UnityEngine.Random.Range(0.94f, 1.08f);
        punchAudioSource.PlayOneShot(cachedWhooshClip, whooshVolume);
    }

    private void PlayImpactAudio()
    {
        EnsureAudioSource();
        if (punchAudioSource == null) return;
        if (cachedImpactClip == null) cachedImpactClip = CreateImpactClip();
        punchAudioSource.pitch = UnityEngine.Random.Range(0.90f, 1.06f);
        punchAudioSource.PlayOneShot(cachedImpactClip, impactVolume);
    }

    private static AudioClip CreateWhooshClip()
    {
        const int sr = 22050;
        const float dur = 0.14f;
        int n = Mathf.RoundToInt(sr * dur);
        float[] samples = new float[n];
        System.Random rng = new System.Random(4242);
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / n;
            float env = Mathf.Sin(t * Mathf.PI) * Mathf.Exp(-t * 1.4f);
            float white = (float)rng.NextDouble() * 2f - 1f;
            lp = Mathf.Lerp(lp, white, 0.14f);
            samples[i] = Mathf.Clamp(lp * env * 1.6f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("ProceduralPunchWhoosh", n, 1, sr, false);
        clip.SetData(samples, 0);
        return clip;
    }

    private static AudioClip CreateImpactClip()
    {
        const int sr = 22050;
        const float dur = 0.13f;
        int n = Mathf.RoundToInt(sr * dur);
        float[] samples = new float[n];
        System.Random rng = new System.Random(7777);
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / sr;
            float thud = Mathf.Exp(-t * 34f) * Mathf.Sin(2f * Mathf.PI * (125f - 65f * t) * t);
            float slap = ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-t * 55f) * 0.45f;
            samples[i] = Mathf.Clamp((thud * 0.85f + slap) * 0.95f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("ProceduralPunchImpact", n, 1, sr, false);
        clip.SetData(samples, 0);
        return clip;
    }

    private void HandleKeyboardShortcuts()
    {
        if (!allowKeyboardControls) return;

        bool pointerOverUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        if (Input.GetKeyDown(KeyCode.F) || (!pointerOverUi && Input.GetMouseButtonDown(0)))
        {
            TryPunch();
        }
    }

    private void EnsureMobileHud()
    {
        if (hudRoot != null || !HasLocalAuthority() || !Application.isPlaying) return;

        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return;

        hudRoot = new GameObject("FistsCombatHUD", typeof(RectTransform));
        hudRoot.transform.SetParent(canvas.transform, false);
        var rootRect = (RectTransform)hudRoot.transform;
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;

        // PUNCH button (same spot where ATTACK / FIRE sits — never visible at the same time)
        GameObject btnObj = new GameObject("FistsPunchButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnObj.transform.SetParent(hudRoot.transform, false);
        var rect = (RectTransform)btnObj.transform;
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(-260f, 120f);
        rect.sizeDelta = new Vector2(150f, 90f);

        Image bg = btnObj.GetComponent<Image>();
        bg.color = new Color(0.68f, 0.34f, 0.14f, 0.92f);

        Button btn = btnObj.GetComponent<Button>();
        btn.targetGraphic = bg;
        btn.onClick.AddListener(() => TryPunch());

        GameObject labelObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObj.transform.SetParent(btnObj.transform, false);
        var labelRect = (RectTransform)labelObj.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(4f, 4f);
        labelRect.offsetMax = new Vector2(-4f, -4f);

        TMP_Text label = labelObj.GetComponent<TextMeshProUGUI>();
        label.text = "PUNCH";
        label.fontSize = 24f;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white;
        label.raycastTarget = false;

        hudRoot.SetActive(false);
    }

    private void UpdateHudVisibility()
    {
        if (hudRoot == null) return;
        bool show = HasLocalAuthority() && fistsEquipped && !IsBlockedByState();
        if (hudRoot.activeSelf != show)
        {
            hudRoot.SetActive(show);
        }
    }

    private void DestroyMobileHud()
    {
        if (hudRoot != null)
        {
            Destroy(hudRoot);
            hudRoot = null;
        }
    }

    private void StopPendingPunchRoutine()
    {
        if (punchHitRoutine != null)
        {
            StopCoroutine(punchHitRoutine);
            punchHitRoutine = null;
        }
    }

    private void CleanupRuntime()
    {
        StopPendingPunchRoutine();
        fistsEquipped = false;
        DestroyMobileHud();
    }

    private void EnsureAudioSource()
    {
        if (punchAudioSource != null) return;
        punchAudioSource = gameObject.AddComponent<AudioSource>();
        punchAudioSource.playOnAwake = false;
        punchAudioSource.spatialBlend = HasLocalAuthority() ? 0f : 1f;
        punchAudioSource.maxDistance = 20f;
    }

    private void ResolveReferences()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (fpsAnimator == null) fpsAnimator = GetComponent<FPSAnimator>();
        if (playablesController == null) playablesController = GetComponent<IPlayablesController>();
        if (userInput == null) userInput = GetComponent<UserInputController>();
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
        if (IsNetworkValid() && cachedSurvival != null && cachedSurvival.Object != null && cachedSurvival.Object.IsValid && cachedSurvival.IsDowned)
        {
            return true;
        }

        if (cachedMovement != null && cachedMovement.ControlsBlocked)
        {
            return true;
        }

        return false;
    }
}
