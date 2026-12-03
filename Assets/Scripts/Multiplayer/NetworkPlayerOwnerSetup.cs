using Unity.Netcode;
using UnityEngine;

public class NetworkPlayerOwnerSetup : NetworkBehaviour
{
    [Header("Owner-Only Components")]
    [SerializeField] private FPSControllerMobile movementController;
    [SerializeField] private PlayerInteractionSystem interactionSystem;
    [SerializeField] private PlayerInventoryUI inventoryUI;
    [SerializeField] private PlayerAxeCombat axeCombat;
    [SerializeField] private PlayerClassSystem playerClassSystem;
    [SerializeField] private LookArea lookArea;
    [SerializeField] private HeadLookRigAutoSetup headLookRigSetup;

    [Header("Visual Components")]
    [SerializeField] private Camera[] localOnlyCameras;
    [SerializeField] private AudioListener[] localOnlyAudioListeners;

    private void Awake()
    {
        if (movementController == null)
        {
            movementController = GetComponent<FPSControllerMobile>();
        }

        if (interactionSystem == null)
        {
            interactionSystem = GetComponent<PlayerInteractionSystem>();
        }

        if (inventoryUI == null)
        {
            inventoryUI = GetComponent<PlayerInventoryUI>();
        }

        if (axeCombat == null)
        {
            axeCombat = GetComponent<PlayerAxeCombat>();
        }

        if (axeCombat == null)
        {
            axeCombat = gameObject.AddComponent<PlayerAxeCombat>();
        }

        if (playerClassSystem == null)
        {
            playerClassSystem = GetComponent<PlayerClassSystem>();
        }

        if (playerClassSystem == null)
        {
            playerClassSystem = gameObject.AddComponent<PlayerClassSystem>();
        }

        if (headLookRigSetup == null)
        {
            headLookRigSetup = GetComponent<HeadLookRigAutoSetup>();
        }

        if (localOnlyCameras == null || localOnlyCameras.Length == 0)
        {
            localOnlyCameras = GetComponentsInChildren<Camera>(true);
        }

        if (localOnlyAudioListeners == null || localOnlyAudioListeners.Length == 0)
        {
            localOnlyAudioListeners = GetComponentsInChildren<AudioListener>(true);
        }
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        this.ApplyOwnerState(IsOwner);

        if (IsOwner && interactionSystem != null)
        {
            interactionSystem.RefreshSceneBindings();
        }
    }

    public void RefreshOwnerState()
    {
        if (!IsSpawned)
        {
            return;
        }

        this.ApplyOwnerState(IsOwner);
    }

    private void ApplyOwnerState(bool isLocalOwner)
    {
        this.SetBehaviourState(movementController, isLocalOwner);
        this.SetBehaviourState(interactionSystem, isLocalOwner);
        this.SetBehaviourState(inventoryUI, isLocalOwner);
        // Keep axe combat behaviour enabled on all clients so remote players can
        // still render replicated swing visuals via RPC, while input is gated inside the component.
        this.SetBehaviourState(axeCombat, true);
        this.SetBehaviourState(lookArea, isLocalOwner);
        this.SetBehaviourState(headLookRigSetup, isLocalOwner);

        for (int i = 0; i < localOnlyCameras.Length; i++)
        {
            if (localOnlyCameras[i] != null)
            {
                localOnlyCameras[i].enabled = isLocalOwner;
            }
        }

        for (int i = 0; i < localOnlyAudioListeners.Length; i++)
        {
            if (localOnlyAudioListeners[i] != null)
            {
                localOnlyAudioListeners[i].enabled = isLocalOwner;
            }
        }

        if (isLocalOwner)
        {
            this.EnsureSingleActiveAudioListener();
        }
    }

    private void EnsureSingleActiveAudioListener()
    {
        AudioListener primaryListener = null;
        for (int i = 0; i < localOnlyAudioListeners.Length; i++)
        {
            AudioListener candidate = localOnlyAudioListeners[i];
            if (candidate == null || !candidate.enabled || !candidate.gameObject.activeInHierarchy)
            {
                continue;
            }

            primaryListener = candidate;
            break;
        }

        if (primaryListener == null)
        {
            return;
        }

        AudioListener[] sceneListeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Include);
        for (int i = 0; i < sceneListeners.Length; i++)
        {
            AudioListener listener = sceneListeners[i];
            if (listener == null || listener == primaryListener)
            {
                continue;
            }

            listener.enabled = false;
        }
    }

    private void SetBehaviourState(Behaviour behaviour, bool state)
    {
        if (behaviour == null)
        {
            return;
        }

        behaviour.enabled = state;
    }
}
