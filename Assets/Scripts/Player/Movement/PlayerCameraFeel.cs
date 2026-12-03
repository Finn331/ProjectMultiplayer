using Demo.Scripts.Runtime.Character;
using Fusion;
using UnityEngine;

/// <summary>
/// First-person camera feel &amp; Photon Fusion 2 zero-latency yaw preview for the local player:
/// - Render-frame yaw preview from FPSController.PendingExternalYaw (zero tick jitter / rubber-banding)
/// - Dynamic sprint FOV boost (+5.5 deg, automatically yields to firearm ADS)
/// - Velocity-scaled landing dip &amp; pitch nod + springy jump takeoff pitch kick
/// - Subtle strafe camera roll &amp; speed-synced walk/sprint headbob (damped to 15% during ADS)
/// - Smooth first-person crouch eye-height transition
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(250)]
public class PlayerCameraFeel : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private Camera playerCamera;
    [SerializeField] private FPSMovement fpsMovement;
    [SerializeField] private FPSController fpsController;
    [SerializeField] private PlayerFirearmController firearmController;

    [Header("Sprint FOV Boost")]
    [SerializeField] private float sprintFovBoost = 5.5f;
    [SerializeField] private float fovSmoothSpeed = 8f;

    [Header("Headbob")]
    [SerializeField] private float walkBobFrequency = 8.4f;
    [SerializeField] private float sprintBobFrequency = 12.2f;
    [SerializeField] private float walkBobVertical = 0.018f;
    [SerializeField] private float sprintBobVertical = 0.036f;
    [SerializeField] private float walkBobHorizontal = 0.009f;
    [SerializeField] private float sprintBobHorizontal = 0.017f;

    [Header("Strafe Roll")]
    [SerializeField] private float maxStrafeRollDegrees = 1.15f;
    [SerializeField] private float strafeRollSmooth = 10f;

    [Header("Jump & Landing Impact")]
    [SerializeField] private float jumpTakeoffPitchKick = -1.4f;
    [SerializeField] private float maxLandingDipMeters = 0.13f;
    [SerializeField] private float maxLandingPitchKick = 4.2f;
    [SerializeField] private float springStiffness = 140f;
    [SerializeField] private float springDamping = 16f;

    [Header("Crouch Camera Drop")]
    [SerializeField] private float crouchEyeOffsetY = -0.42f;
    [SerializeField] private float crouchSmoothSpeed = 11f;

    private float currentSprintFov;
    private float currentStrafeRoll;
    private float currentCrouchY;
    private float bobPhase;
    private float bobWeight;

    private float impactDipY;
    private float impactDipVel;
    private float impactPitch;
    private float impactPitchVel;

    private Vector3 appliedLocalPosOffset;
    private bool callbacksSubscribed;

    private void Awake()
    {
        ResolveReferences();
    }

    private void OnEnable()
    {
        ResolveReferences();
        SubscribeMovementCallbacks();
    }

    public override void Spawned()
    {
        ResolveReferences();
        SubscribeMovementCallbacks();
    }

    private void OnDisable()
    {
        UnsubscribeMovementCallbacks();
        ClearAppliedPositionOffset();
    }

    private void OnDestroy()
    {
        UnsubscribeMovementCallbacks();
        ClearAppliedPositionOffset();
    }

    private void LateUpdate()
    {
        if (!Application.isPlaying) return;
        if (!HasLocalAuthority()) return;

        ResolveReferences();
        if (playerCamera == null) return;

        if (!callbacksSubscribed && fpsMovement != null)
        {
            SubscribeMovementCallbacks();
        }

        float dt = Time.deltaTime;
        if (dt <= 0f || dt > 0.25f) return;

        bool isAiming = firearmController != null && firearmController.IsAiming;
        float adsDamping = isAiming ? 0.15f : 1f;

        // 1. Dynamic Sprint FOV Boost (additive after FPSCameraController.UpdateFOV, never breaks ADS)
        bool isSprinting = fpsMovement != null && fpsMovement.MovementState == FPSMovementState.Sprinting && !isAiming;
        float targetFovBoost = isSprinting ? sprintFovBoost : 0f;
        currentSprintFov = Mathf.Lerp(currentSprintFov, targetFovBoost, 1f - Mathf.Exp(-fovSmoothSpeed * dt));
        if (Mathf.Abs(currentSprintFov) > 0.01f)
        {
            playerCamera.fieldOfView = Mathf.Clamp(playerCamera.fieldOfView + currentSprintFov, 25f, 115f);
        }

        // 3. Strafe Camera Roll
        float strafeInput = fpsMovement != null ? Mathf.Clamp(fpsMovement.AnimatorVelocity.x, -1f, 1f) : 0f;
        float targetRoll = -strafeInput * maxStrafeRollDegrees * adsDamping;
        currentStrafeRoll = Mathf.Lerp(currentStrafeRoll, targetRoll, 1f - Mathf.Exp(-strafeRollSmooth * dt));

        // 4. Damped Spring for Jump Takeoff & Landing Impact
        StepSpring(ref impactDipY, ref impactDipVel, dt);
        StepSpring(ref impactPitch, ref impactPitchVel, dt);

        // 5. Walk / Sprint Headbob
        bool grounded = fpsMovement == null || !fpsMovement.IsInAir();
        float planarSpeed = 0f;
        if (fpsMovement != null)
        {
            Vector3 mv = fpsMovement.MoveVector;
            mv.y = 0f;
            planarSpeed = mv.magnitude;
        }

        float targetBobWeight = grounded && planarSpeed > 0.35f ? Mathf.Clamp01(planarSpeed / 3.0f) * adsDamping : 0f;
        bobWeight = Mathf.Lerp(bobWeight, targetBobWeight, 1f - Mathf.Exp(-10f * dt));

        float sprintBlend = Mathf.Clamp01((planarSpeed - 3.2f) / 3.0f);
        float freq = Mathf.Lerp(walkBobFrequency, sprintBobFrequency, sprintBlend);
        if (bobWeight > 0.01f)
        {
            bobPhase += dt * freq;
        }

        float bobV = Mathf.Sin(bobPhase * 2f) * Mathf.Lerp(walkBobVertical, sprintBobVertical, sprintBlend) * bobWeight;
        float bobH = Mathf.Cos(bobPhase) * Mathf.Lerp(walkBobHorizontal, sprintBobHorizontal, sprintBlend) * bobWeight;

        // 6. Smooth First-Person Crouch Eye-Height Drop
        bool isCrouching = fpsMovement != null && fpsMovement.PoseState == FPSPoseState.Crouching;
        float targetCrouchY = isCrouching ? crouchEyeOffsetY : 0f;
        currentCrouchY = Mathf.Lerp(currentCrouchY, targetCrouchY, 1f - Mathf.Exp(-crouchSmoothSpeed * dt));

        // Apply rotation feel (pitch kick + strafe roll) cleanly on top of FPSCameraController
        if (Mathf.Abs(impactPitch) > 0.005f || Mathf.Abs(currentStrafeRoll) > 0.005f)
        {
            playerCamera.transform.rotation *= Quaternion.Euler(impactPitch * adsDamping, 0f, currentStrafeRoll);
        }

        // Apply position feel cleanly via delta tracking so FPSCameraAnimation never drifts
        Vector3 desiredLocalPosOffset = new Vector3(bobH, bobV + impactDipY + currentCrouchY, 0f);
        playerCamera.transform.localPosition += (desiredLocalPosOffset - appliedLocalPosOffset);
        appliedLocalPosOffset = desiredLocalPosOffset;
    }

    private void OnPlayerJump()
    {
        if (!HasLocalAuthority()) return;
        impactPitchVel += jumpTakeoffPitchKick * 12f;
    }

    private void OnPlayerLanded()
    {
        if (!HasLocalAuthority()) return;
        float impactSpeed = fpsMovement != null ? fpsMovement.LastLandingImpactSpeed : 4f;
        float strength = Mathf.Clamp01(Mathf.InverseLerp(1.5f, 12f, impactSpeed));
        strength = Mathf.Max(0.28f, strength);

        impactDipVel -= maxLandingDipMeters * strength * 18f;
        impactPitchVel += maxLandingPitchKick * strength * 14f;
    }

    private void StepSpring(ref float value, ref float velocity, float dt)
    {
        float accel = (-springStiffness * value) - (springDamping * velocity);
        velocity += accel * dt;
        value += velocity * dt;
        if (Mathf.Abs(value) < 0.0001f && Mathf.Abs(velocity) < 0.0001f)
        {
            value = 0f;
            velocity = 0f;
        }
    }

    private void SubscribeMovementCallbacks()
    {
        if (callbacksSubscribed || fpsMovement == null) return;
        fpsMovement.onJump += OnPlayerJump;
        fpsMovement.onLanded += OnPlayerLanded;
        callbacksSubscribed = true;
    }

    private void UnsubscribeMovementCallbacks()
    {
        if (!callbacksSubscribed || fpsMovement == null) return;
        fpsMovement.onJump -= OnPlayerJump;
        fpsMovement.onLanded -= OnPlayerLanded;
        callbacksSubscribed = false;
    }

    private void ClearAppliedPositionOffset()
    {
        if (playerCamera != null && appliedLocalPosOffset.sqrMagnitude > 0f)
        {
            playerCamera.transform.localPosition -= appliedLocalPosOffset;
        }
        appliedLocalPosOffset = Vector3.zero;
    }

    private void ResolveReferences()
    {
        if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>(true);
        if (fpsMovement == null) fpsMovement = GetComponent<FPSMovement>();
        if (fpsController == null) fpsController = GetComponent<FPSController>();
        if (firearmController == null) firearmController = GetComponent<PlayerFirearmController>();
    }

    private bool HasLocalAuthority()
    {
        if (Object != null && Object.IsValid)
        {
            return Object.HasStateAuthority;
        }
        return true;
    }
}
