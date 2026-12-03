using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The SINGLE Fusion Shared-Mode movement/look driver for the KINEMATION/SAS first-person player.
///
/// Extends FusionPlayerMovement so every existing system that does GetComponent&lt;FusionPlayerMovement&gt;()
/// (PlayerFootstepAudio, PlayerSurfaceEffects, FusionPlayerDeath, FusionPlayerDownedState, spawner)
/// keeps working, while the ACTUAL CharacterController movement + camera look are delegated to the SAS
/// stack (FPSMovement + FPSController + FPSCameraController).
///
/// Features:
/// - Touch controls (FloatingJoystick with deadzone + multitouch-safe LookArea + Jump + Crouch toggle)
/// - Seamless PC keyboard fallback (WASD + Shift sprint + Space jump + C/LeftCtrl crouch) for Editor testing
/// - Photon Fusion 2 Shared-Mode zero-jitter yaw sync (ExternalYawAuthority preserves ADS sensitivity &amp; recoil pattern)
/// - Coyote time &amp; jump input buffering via FPSMovement.RequestJump()
/// </summary>
[DefaultExecutionOrder(-50)]
public class FusionFpsSasBridge : FusionPlayerMovement
{
    [Header("SAS")]
    [SerializeField] private Demo.Scripts.Runtime.Character.FPSMovement sasMovement;
    [SerializeField] private Demo.Scripts.Runtime.Character.FPSController sasController;
    [SerializeField] private Demo.Scripts.Runtime.Character.FPSMovementSettings sasMovementSettings;
    [SerializeField] private FloatingJoystick mobileJoystick;
    [SerializeField] private LookArea mobileLookArea;
    [SerializeField] private float sasLookSensitivity = 0.2f;
    [Tooltip("Energy-preserving look smoothing speed (bridges 60Hz touch/mouse polling to 120-144Hz render frames with zero lost pixels). 0 = raw.")]
    [SerializeField] private float lookSmoothingSpeed = 55f;
    [SerializeField, Range(0f, 0.25f)] private float joystickDeadZone = 0.08f;

    [Header("Desktop Fallback & Crouch")]
    [SerializeField] private bool allowKeyboardMovement = true;
    [SerializeField] private bool autoCreateCrouchButton = true;

    private float nextButtonSearchTime;
    private bool sasJumpButtonBound;
    private Vector2 queuedLookDelta;
    private Button runtimeCrouchButton;
    private Image runtimeCrouchButtonImage;
    private TMP_Text runtimeCrouchButtonLabel;

    public override void Spawned()
    {
        if (controller == null) controller = GetComponent<CharacterController>();
        if (sasMovement == null) sasMovement = GetComponent<Demo.Scripts.Runtime.Character.FPSMovement>();
        if (sasController == null) sasController = GetComponent<Demo.Scripts.Runtime.Character.FPSController>();

        if (sasMovement != null)
        {
            sasMovement.SetExternalTick(true);
            if (sasMovementSettings == null)
            {
                var msField = sasMovement.GetType().GetField("movementSettings",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (msField != null)
                {
                    sasMovementSettings = msField.GetValue(sasMovement) as Demo.Scripts.Runtime.Character.FPSMovementSettings;
                }
            }
            if (sasMovementSettings != null)
            {
                sasMovement.SetMovementSettings(sasMovementSettings);
            }
        }

        if (sasController != null)
        {
            // Only enable ExternalYawAuthority on the LOCAL StateAuthority player so remote copies
            // continue receiving smooth NetworkTransform rotation interpolation untouched.
            bool isLocal = HasFusionInputAuthority();
            sasController.ExternalYawAuthority = isLocal;
            if (isLocal)
            {
                sasController.SyncAuthoritativeYaw(transform.eulerAngles.y);
            }
        }

        // Initialize the SAS playable graph on EVERY copy (local AND remote) so remote copies
        // never throw ArgumentNullException on _masterMixer.
        var fa = GetComponent<KINEMATION.FPSAnimationFramework.Runtime.Core.FPSAnimator>();
        if (fa != null)
        {
            try { fa.Initialize(); }
            catch (System.Exception e) { Debug.LogWarning("[SasBridge] remote FPSAnimator init deferred: " + e.Message); }
        }
        if (sasMovement != null)
        {
            try { sasMovement.EnsureInitialized(); }
            catch (System.Exception e) { Debug.LogWarning("[SasBridge] remote SAS init deferred: " + e.Message); }
        }

        if (HasFusionInputAuthority())
        {
            RefreshSceneBindings();
        }
    }

    public new void RefreshSceneBindings()
    {
        if (controller == null) controller = GetComponent<CharacterController>();
        if (mobileJoystick == null) mobileJoystick = FindAnyObjectByType<FloatingJoystick>(FindObjectsInactive.Include);
        if (mobileLookArea == null) mobileLookArea = FindAnyObjectByType<LookArea>(FindObjectsInactive.Include);
        TryBindJumpButton();
        EnsureCrouchButton();
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasFusionInputAuthority() || sasMovement == null)
        {
            return;
        }

        if (mobileJoystick == null || mobileLookArea == null)
        {
            RefreshSceneBindings();
        }

        TryBindJumpButton();
        EnsureCrouchButton();

        if (ControlsBlocked)
        {
            sasMovement.SetInputDirection(Vector2.zero);
            sasMovement.RequestSprint(false);
            animatorPlanarVelocity = Vector3.zero;
            queuedLookDelta = Vector2.zero;
            if (sasController != null) sasController.SetExternalLookDelta(Vector2.zero);
            return;
        }

        // --- Movement input: Mobile FloatingJoystick + seamless PC WASD fallback ---
        Vector2 input = Vector2.zero;
        bool wantsSprint = false;

        if (mobileJoystick != null)
        {
            Vector2 joy = new Vector2(mobileJoystick.Horizontal, mobileJoystick.Vertical);
            float joyMag = joy.magnitude;
            if (joyMag > 0.0001f)
            {
                Canvas joyCanvas = mobileJoystick.GetComponentInParent<Canvas>();
                if (joyCanvas != null && joyCanvas.scaleFactor > 0f)
                {
                    joyMag = Mathf.Clamp01(joyMag * joyCanvas.scaleFactor);
                }

                if (joyMag >= joystickDeadZone)
                {
                    float remapped = Mathf.InverseLerp(joystickDeadZone, 1f, Mathf.Clamp01(joyMag));
                    input = joy.normalized * remapped;
                    wantsSprint = remapped >= 0.85f && input.y > 0.15f;
                }
            }
        }

        if (allowKeyboardMovement && input.sqrMagnitude < 0.0001f)
        {
            float kx = 0f;
            float ky = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) kx -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) kx += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) ky -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) ky += 1f;

            Vector2 kb = new Vector2(kx, ky);
            if (kb.sqrMagnitude > 0.0001f)
            {
                input = kb.normalized;
                wantsSprint = (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && input.y > 0.1f;
            }
        }

        if (input.sqrMagnitude > 0.0001f)
        {
            sasMovement.SetInputDirection(input);
            sasMovement.RequestSprint(wantsSprint);
        }
        else
        {
            sasMovement.SetInputDirection(Vector2.zero);
            sasMovement.RequestSprint(false);
        }

        var animator = GetComponent<KINEMATION.FPSAnimationFramework.Runtime.Core.FPSAnimator>();
        if (animator != null) animator.Initialize();
        sasMovement.EnsureInitialized();

        sasMovement.TickDeltaTime = Runner.DeltaTime;
        sasMovement.TickMovement();

        animatorPlanarVelocity = sasMovement.MoveVector;
        animatorPlanarVelocity.y = 0f;

        sasMovement.TickLateUpdate();

        // Write exact monotonic authoritative yaw on the Fusion tick so NetworkTransform
        // replicates smooth rotation snapshots to remote clients with zero double-rotation.
        if (sasController != null)
        {
            transform.rotation = Quaternion.Euler(0f, sasController.AuthoritativeYaw, 0f);
        }
    }

    private void Update()
    {
        if (Object == null || !Object.HasStateAuthority)
        {
            return;
        }

        if (allowKeyboardMovement && !ControlsBlocked)
        {
            if (Input.GetKeyDown(KeyCode.Space))
            {
                Jump();
            }

            if (Input.GetKeyDown(KeyCode.C) || Input.GetKeyDown(KeyCode.LeftControl))
            {
                ToggleCrouch();
            }
        }

        UpdateCrouchButtonVisual();

        if (mobileLookArea == null)
        {
            mobileLookArea = FindAnyObjectByType<LookArea>(FindObjectsInactive.Include);
        }

        if (mobileLookArea != null && sasController != null)
        {
            Vector2 delta = mobileLookArea.LookDelta;
            mobileLookArea.ResetDelta();

            if (ControlsBlocked)
            {
                queuedLookDelta = Vector2.zero;
                sasController.SetExternalLookDelta(Vector2.zero);
                return;
            }

            if (delta.sqrMagnitude > 0.000001f)
            {
                queuedLookDelta += delta * sasLookSensitivity;
            }

            if (queuedLookDelta.sqrMagnitude < 0.000001f)
            {
                queuedLookDelta = Vector2.zero;
                sasController.SetExternalLookDelta(Vector2.zero);
                return;
            }

            Vector2 frameDelta;
            if (lookSmoothingSpeed > 0.01f && Time.unscaledDeltaTime > 0f && Time.unscaledDeltaTime < 0.1f)
            {
                float alpha = 1f - Mathf.Exp(-lookSmoothingSpeed * Time.unscaledDeltaTime);
                frameDelta = queuedLookDelta * alpha;
                if (queuedLookDelta.sqrMagnitude < 0.0001f)
                {
                    frameDelta = queuedLookDelta;
                    queuedLookDelta = Vector2.zero;
                }
                else
                {
                    queuedLookDelta -= frameDelta;
                }
            }
            else
            {
                frameDelta = queuedLookDelta;
                queuedLookDelta = Vector2.zero;
            }

            sasController.SetExternalLookDelta(frameDelta);
        }
    }

    /// <summary>Jump button handler. Delegates to SAS RequestJump (supports coyote time &amp; jump buffer).</summary>
    public new void Jump()
    {
        if (!HasFusionInputAuthority() || !enableJump || ControlsBlocked || sasMovement == null)
        {
            return;
        }

        sasMovement.RequestJump();
    }

    /// <summary>Crouch toggle button / keyboard handler.</summary>
    public void ToggleCrouch()
    {
        if (!HasFusionInputAuthority() || ControlsBlocked || sasMovement == null)
        {
            return;
        }

        sasMovement.RequestCrouchToggle();
        UpdateCrouchButtonVisual();
    }

    private void TryBindJumpButton()
    {
        if (!enableJump) return;
        if (Time.unscaledTime < nextButtonSearchTime) return;
        nextButtonSearchTime = Time.unscaledTime + 0.5f;

        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include);
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] != null && buttons[i].gameObject.name.ToLowerInvariant().Contains("jump"))
            {
                if (!sasJumpButtonBound)
                {
                    buttons[i].onClick.AddListener(Jump);
                    sasJumpButtonBound = true;
                }
                return;
            }
        }
    }

    private void EnsureCrouchButton()
    {
        if (!autoCreateCrouchButton || runtimeCrouchButton != null || !HasFusionInputAuthority())
        {
            return;
        }

        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null) return;

        GameObject btnObj = new GameObject("CrouchButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnObj.transform.SetParent(canvas.transform, false);

        var rect = (RectTransform)btnObj.transform;
        rect.anchorMin = new Vector2(1f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(-163f, -45f);
        rect.sizeDelta = new Vector2(100f, 74f);

        runtimeCrouchButtonImage = btnObj.GetComponent<Image>();
        runtimeCrouchButtonImage.color = new Color(0.18f, 0.22f, 0.28f, 0.88f);

        runtimeCrouchButton = btnObj.GetComponent<Button>();
        runtimeCrouchButton.targetGraphic = runtimeCrouchButtonImage;
        runtimeCrouchButton.onClick.AddListener(ToggleCrouch);

        GameObject labelObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObj.transform.SetParent(btnObj.transform, false);
        var labelRect = (RectTransform)labelObj.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(4f, 4f);
        labelRect.offsetMax = new Vector2(-4f, -4f);

        runtimeCrouchButtonLabel = labelObj.GetComponent<TextMeshProUGUI>();
        runtimeCrouchButtonLabel.text = "CROUCH";
        runtimeCrouchButtonLabel.fontSize = 18f;
        runtimeCrouchButtonLabel.fontStyle = FontStyles.Bold;
        runtimeCrouchButtonLabel.alignment = TextAlignmentOptions.Center;
        runtimeCrouchButtonLabel.color = Color.white;
        runtimeCrouchButtonLabel.raycastTarget = false;
    }

    private void UpdateCrouchButtonVisual()
    {
        if (runtimeCrouchButton == null) return;

        bool visible = HasFusionInputAuthority() && !ControlsBlocked;
        if (runtimeCrouchButton.gameObject.activeSelf != visible)
        {
            runtimeCrouchButton.gameObject.SetActive(visible);
        }

        if (!visible || sasMovement == null) return;

        bool crouched = sasMovement.PoseState == Demo.Scripts.Runtime.Character.FPSPoseState.Crouching;
        if (runtimeCrouchButtonImage != null)
        {
            runtimeCrouchButtonImage.color = crouched
                ? new Color(0.84f, 0.56f, 0.14f, 0.94f)
                : new Color(0.18f, 0.22f, 0.28f, 0.88f);
        }
        if (runtimeCrouchButtonLabel != null)
        {
            runtimeCrouchButtonLabel.text = crouched ? "STAND" : "CROUCH";
        }
    }

    private void DestroyCrouchButton()
    {
        if (runtimeCrouchButton != null)
        {
            Destroy(runtimeCrouchButton.gameObject);
            runtimeCrouchButton = null;
            runtimeCrouchButtonImage = null;
            runtimeCrouchButtonLabel = null;
        }
    }

    private void OnDisable()
    {
        UnbindJumpButtonIfBound();
        DestroyCrouchButton();
    }

    private void OnDestroy()
    {
        UnbindJumpButtonIfBound();
        DestroyCrouchButton();
    }

    private void UnbindJumpButtonIfBound()
    {
        if (!sasJumpButtonBound) return;
        Button[] buttons = FindObjectsByType<Button>(FindObjectsInactive.Include);
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] != null && buttons[i].gameObject.name.ToLowerInvariant().Contains("jump"))
            {
                buttons[i].onClick.RemoveListener(Jump);
            }
        }
        sasJumpButtonBound = false;
    }

    private bool HasFusionInputAuthority()
    {
        return Object != null && Object.HasStateAuthority;
    }
}
