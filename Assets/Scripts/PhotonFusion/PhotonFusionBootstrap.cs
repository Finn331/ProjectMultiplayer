using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;
using Fusion.Sockets;
using UnityEngine;

public class PhotonFusionBootstrap : MonoBehaviour, INetworkRunnerCallbacks
{
    private static PhotonFusionBootstrap instance;
    public static PhotonFusionBootstrap Instance => instance;

    [SerializeField] private NetworkRunner runnerPrefab;
    [SerializeField] private string gameplaySceneName = "Gameplay";
    [SerializeField] private string forestSceneName = "Environment";

    private NetworkRunner runner;
    private NetworkRunner lobbyRunner;
    private bool startInProgress;
    private const string LegacyDefaultRoomCode = "ROOM01";

    public event Action<string> StatusChanged;
    public event Action<NetworkRunner> RunnerStarted;
    public event Action RunnerStopped;

    public NetworkRunner Runner => runner;
    public bool IsRunning => runner != null && runner.IsRunning;
    public bool IsMasterClient => runner != null && runner.IsSharedModeMasterClient;
    public string GameplaySceneName => gameplaySceneName;
    public string ForestSceneName => forestSceneName;

    /// <summary>Returns the active running NetworkRunner, preferring the bootstrap instance.</summary>
    public static NetworkRunner FindRunningRunner()
    {
        if (instance != null && instance.runner != null && instance.runner.IsRunning)
        {
            return instance.runner;
        }

        NetworkRunner[] runners = FindObjectsByType<NetworkRunner>();
        for (int i = 0; i < runners.Length; i++)
        {
            if (runners[i] != null && runners[i].IsRunning)
            {
                return runners[i];
            }
        }

        return null;
    }

    /// <summary>Returns true only once the runner has finished Shared Mode session startup and can safely spawn NetworkObjects.</summary>
    public static bool IsRunnerReadyToSpawn(NetworkRunner candidate)
    {
        return candidate != null
            && candidate.IsRunning
            && !candidate.IsStarting
            && candidate.IsConnectedToServer
            && candidate.IsInSession
            && candidate.CanSpawn
            && candidate.SessionInfo.IsValid
            && candidate.LocalPlayer.IsRealPlayer
            && candidate.Tick.Raw > 0;
    }
    
    public IEnumerable<PlayerRef> ActivePlayers => runner != null ? runner.ActivePlayers : Array.Empty<PlayerRef>();

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;
        Application.runInBackground = true;
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        CleanupRunner(true, notifyStopped: false);

        if (instance == this)
        {
            instance = null;
        }
    }

    public void CreateRoom(string roomCode, string playerName, int maxPlayers)
    {
        CreateRoom(roomCode, playerName, maxPlayers, isPrivate: false);
    }

    public async void CreateRoom(string roomCode, string playerName, int maxPlayers, bool isPrivate)
    {
        if (startInProgress)
        {
            SetStatus("Photon room start already in progress.");
            return;
        }

        string normalizedRoomCode = NormalizeRoomCodeForCreate(roomCode);

        PhotonFusionSessionState.Set(new PhotonFusionSessionState.Session
        {
            PlayerName = NormalizePlayerName(playerName),
            RoomCode = normalizedRoomCode,
            RoomName = normalizedRoomCode,
            MaxPlayers = Mathf.Clamp(maxPlayers, 1, 8),
            Stage = PhotonFusionRoomStage.Waiting,
            IsRoomCreator = true,
            IsPrivate = isPrivate
        });

        await StartSharedRunner(normalizedRoomCode, allowSessionCreation: true);
    }

    public async void JoinRoom(string roomCode, string playerName)
    {
        if (startInProgress)
        {
            SetStatus("Photon room start already in progress.");
            return;
        }

        string normalizedRoomCode = NormalizeRoomCodeForJoin(roomCode);
        if (string.IsNullOrEmpty(normalizedRoomCode))
        {
            SetStatus("Masukkan room code untuk join.");
            return;
        }

        PhotonFusionSessionState.Set(new PhotonFusionSessionState.Session
        {
            PlayerName = NormalizePlayerName(playerName),
            RoomCode = normalizedRoomCode,
            RoomName = normalizedRoomCode,
            MaxPlayers = 8,
            Stage = PhotonFusionRoomStage.Waiting,
            IsRoomCreator = false,
            IsPrivate = false
        });

        await StartSharedRunner(normalizedRoomCode, allowSessionCreation: false);
    }

    public async void LeaveRoom()
    {
        if (startInProgress)
        {
            SetStatus("Photon room start already in progress.");
            return;
        }

        try
        {
            if (runner != null)
            {
                await runner.Shutdown();
            }
        }
        catch (Exception exception)
        {
            SetStatus("Photon shutdown failed: " + exception.Message);
        }
        finally
        {
            CleanupRunner(true);
        }

        SetStatus("Disconnected from Photon room.");
    }

    private async Task StartSharedRunner(string sessionName, bool allowSessionCreation)
    {
        startInProgress = true;

        try
        {
            await CleanupRunnerAsync(false);

            if (!this || !isActiveAndEnabled)
            {
                return;
            }

            runner = runnerPrefab != null
                ? Instantiate(runnerPrefab)
                : new GameObject("PhotonFusionRunner").AddComponent<NetworkRunner>();
            runner.name = "PhotonFusionRunner";
            runner.ProvideInput = true;
            runner.AddCallbacks(this);
            DontDestroyOnLoad(runner.gameObject);

            INetworkSceneManager sceneManager = runner.GetComponent<INetworkSceneManager>();
            if (sceneManager == null)
            {
                sceneManager = runner.gameObject.AddComponent<NetworkSceneManagerDefault>();
            }

            StartGameResult result = await runner.StartGame(new StartGameArgs
            {
                GameMode = GameMode.Shared,
                SessionName = sessionName,
                EnableClientSessionCreation = allowSessionCreation,
                PlayerCount = PhotonFusionSessionState.Active.MaxPlayers,
                IsOpen = true,
                IsVisible = !PhotonFusionSessionState.Active.IsPrivate,
                Scene = new NetworkSceneInfo(),
                SceneManager = sceneManager
            });

            if (!this || !isActiveAndEnabled)
            {
                CleanupRunner(true);
                return;
            }

            if (!result.Ok)
            {
                SetStatus("Photon start failed: " + result.ShutdownReason);
                CleanupRunner(true);
                return;
            }

            SetStatus("Photon room ready: " + sessionName);
            RunnerStarted?.Invoke(runner);
        }
        catch (Exception exception)
        {
            SetStatus("Photon start failed: " + exception.Message);
            CleanupRunner(true);
        }
        finally
        {
            startInProgress = false;
        }
    }

    private async Task CleanupRunnerAsync(bool clearSession)
    {
        NetworkRunner runnerToCleanup = runner;
        if (!clearSession && runnerToCleanup != null)
        {
            runnerToCleanup.RemoveCallbacks(this);

            if (runner == runnerToCleanup)
            {
                runner = null;
            }
        }

        if (runnerToCleanup != null && runnerToCleanup.IsRunning)
        {
            await runnerToCleanup.Shutdown();
        }

        CleanupRunner(clearSession, runnerToCleanup);
    }

    private void CleanupRunner(bool clearSession, NetworkRunner runnerToCleanup = null, bool notifyStopped = true)
    {
        runnerToCleanup ??= runner;
        bool cleanedActiveRunner = runnerToCleanup != null && runner == runnerToCleanup;

        if (runnerToCleanup != null)
        {
            runnerToCleanup.RemoveCallbacks(this);

            if (runnerToCleanup.gameObject != null)
            {
                Destroy(runnerToCleanup.gameObject);
            }
        }

        if (runner == runnerToCleanup)
        {
            runner = null;
        }

        if (clearSession)
        {
            PhotonFusionSessionState.Clear();
        }

        if (notifyStopped && (cleanedActiveRunner || clearSession))
        {
            RunnerStopped?.Invoke();
        }
    }

    private static string NormalizePlayerName(string playerName)
    {
        return string.IsNullOrWhiteSpace(playerName) ? "Player" : playerName.Trim();
    }

    private static string NormalizeRoomCodeForCreate(string roomCode)
    {
        string normalized = NormalizeRoomCode(roomCode);
        return string.IsNullOrEmpty(normalized) || normalized == LegacyDefaultRoomCode
            ? GenerateRoomCode()
            : normalized;
    }

    private static string NormalizeRoomCodeForJoin(string roomCode)
    {
        return NormalizeRoomCode(roomCode);
    }

    private static string NormalizeRoomCode(string roomCode)
    {
        return string.IsNullOrWhiteSpace(roomCode) ? string.Empty : roomCode.Trim().ToUpperInvariant();
    }

    private static string GenerateRoomCode()
    {
        return "ROOM-" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();
    }

    private void SetStatus(string message)
    {
        StatusChanged?.Invoke(message);
        Debug.Log(message);
    }

    public void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason)
    {
        // Only handle shutdown for the game runner, not the lobby runner
        if (runner != this.runner) return;

        if (shutdownReason == ShutdownReason.PhotonCloudTimeout)
        {
            SetStatus("Photon shutdown: PhotonCloudTimeout (koneksi UDP ke Photon Cloud terputus/timeout; pastikan koneksi internet stabil).");
        }
        else
        {
            SetStatus("Photon shutdown: " + shutdownReason);
        }

        // CleanupRunner already invokes RunnerStopped when cleaning the active runner.
        CleanupRunner(true, runner);
    }

    public void OnPlayerJoined(NetworkRunner runner, PlayerRef player)
    {
        // Only handle for the game runner
        if (runner != this.runner) return;
        SetStatus("Player joined: " + player.PlayerId);
    }

    public void OnPlayerLeft(NetworkRunner runner, PlayerRef player)
    {
        // Only handle for the game runner
        if (runner != this.runner) return;
        SetStatus("Player left: " + player.PlayerId);
    }
    public void OnInput(NetworkRunner runner, NetworkInput input) { }
    public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input) { }
    public void OnConnectedToServer(NetworkRunner runner) { }
    public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason)
    {
        if (runner != this.runner) return;
        SetStatus("Photon disconnected from server: " + reason);
    }
    public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { request.Accept(); }
    public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason) { SetStatus("Photon connect failed: " + reason); }
    public void OnUserSimulationMessage(NetworkRunner runner, SimulationMessagePtr message) { }
    public event Action<List<SessionInfo>> SessionListUpdated;

    public async void JoinLobby()
    {
        if (startInProgress) return;

        try
        {
            // Clean up previous lobby runner if any, but DON'T touch the game runner
            if (lobbyRunner != null)
            {
                await lobbyRunner.Shutdown();
                if (lobbyRunner != null)
                {
                    Destroy(lobbyRunner.gameObject);
                    lobbyRunner = null;
                }
            }

            if (!this || !isActiveAndEnabled) return;

            lobbyRunner = new GameObject("PhotonLobbyRunner").AddComponent<NetworkRunner>();
            lobbyRunner.name = "PhotonLobbyRunner";
            // Use a dedicated callback handler so lobby events don't interfere with game state
            var lobbyHandler = new LobbyCallbackHandler(this);
            lobbyRunner.AddCallbacks(lobbyHandler);
            DontDestroyOnLoad(lobbyRunner.gameObject);

            var result = await lobbyRunner.JoinSessionLobby(SessionLobby.Shared);

            if (!this || !isActiveAndEnabled)
            {
                if (lobbyRunner != null)
                {
                    Destroy(lobbyRunner.gameObject);
                    lobbyRunner = null;
                }
                return;
            }

            if (!result.Ok)
            {
                Debug.Log("Failed to join lobby: " + result.ShutdownReason);
                if (lobbyRunner != null)
                {
                    Destroy(lobbyRunner.gameObject);
                    lobbyRunner = null;
                }
            }
            else
            {
                Debug.Log("Connected to Photon Lobby for room search.");
            }
        }
        catch (Exception e)
        {
            Debug.Log("Lobby join error: " + e.Message);
            if (lobbyRunner != null)
            {
                Destroy(lobbyRunner.gameObject);
                lobbyRunner = null;
            }
        }
    }

    public void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList) 
    { 
        SessionListUpdated?.Invoke(sessionList);
    }
    public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data) { }
    public void OnHostMigration(NetworkRunner runner, HostMigrationToken hostMigrationToken) { }
    public void OnReliableDataReceived(NetworkRunner runner, PlayerRef player, ReliableKey key, ArraySegment<byte> data) { }
    public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress) { }
    public void OnSceneLoadDone(NetworkRunner runner) { }
    public void OnSceneLoadStart(NetworkRunner runner) { }
    public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
    public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }

    /// <summary>
    /// Dedicated callback handler for the lobby runner.
    /// Only forwards OnSessionListUpdated to the bootstrap, ignoring all other events
    /// so they don't interfere with the game runner's state.
    /// </summary>
    private class LobbyCallbackHandler : INetworkRunnerCallbacks
    {
        private readonly PhotonFusionBootstrap owner;
        public LobbyCallbackHandler(PhotonFusionBootstrap owner) { this.owner = owner; }

        public void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList)
        {
            owner.SessionListUpdated?.Invoke(sessionList);
        }

        // All other callbacks are intentionally empty - lobby doesn't need them
        public void OnPlayerJoined(NetworkRunner runner, PlayerRef player) { }
        public void OnPlayerLeft(NetworkRunner runner, PlayerRef player) { }
        public void OnInput(NetworkRunner runner, NetworkInput input) { }
        public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input) { }
        public void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason) { }
        public void OnConnectedToServer(NetworkRunner runner) { }
        public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason) { }
        public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { }
        public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason) { }
        public void OnUserSimulationMessage(NetworkRunner runner, SimulationMessagePtr message) { }
        public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data) { }
        public void OnHostMigration(NetworkRunner runner, HostMigrationToken hostMigrationToken) { }
        public void OnReliableDataReceived(NetworkRunner runner, PlayerRef player, ReliableKey key, ArraySegment<byte> data) { }
        public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress) { }
        public void OnSceneLoadDone(NetworkRunner runner) { }
        public void OnSceneLoadStart(NetworkRunner runner) { }
        public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
        public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
    }
}
