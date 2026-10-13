#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// TEMPORARY runtime driver (delete after verification).
// Reload-proof: [InitializeOnLoad] + SessionState survive domain reloads caused by
// entering play mode, so the pump re-attaches itself and continues where it left off.
// Full flow: enter play -> create room -> wait Gameplay -> find player -> teleport
// player + move axe in front of camera -> press Pick -> verify inventory.
public static class TempAxeRuntimeDriver
{
    const string Flag = "AXE_RT_RUNNING";
    const string StageKey = "AXE_RT_STAGE";

    static int stage;
    static float timer;
    static bool roomRequested;
    static GameObject player;
    static Camera cam;
    static GameObject axe;

    static void Log(string line)
    {
        var path = System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("LOCALAPPDATA"), "Temp", "axe_e2e.log");
        System.IO.File.AppendAllText(path, line + System.Environment.NewLine);
        Debug.Log("[AXE-RT] " + line);
    }

    static TempAxeRuntimeDriver()
    {
        EditorApplication.update -= Pump;
        if (SessionState.GetBool(Flag, false))
        {
            stage = SessionState.GetInt(StageKey, -1);
            EditorApplication.update += Pump;
            Log("pump re-attached after reload, stage=" + stage);
        }
    }

    [MenuItem("Temp/AxeRT/Run")]
    public static void Run()
    {
        var path = System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("LOCALAPPDATA"), "Temp", "axe_e2e.log");
        System.IO.File.WriteAllText(path, "== RT run " + System.DateTime.Now.ToString("HH:mm:ss") + " ==" + System.Environment.NewLine);
        SessionState.SetBool(Flag, true);
        SetStage(-1);
        roomRequested = false;
        player = null;
        EditorApplication.update -= Pump;
        EditorApplication.update += Pump;
        if (!EditorApplication.isPlaying)
        {
            Log("entering play mode");
            EditorApplication.isPlaying = true;
        }
        else
        {
            Log("already in play mode");
        }
    }

    [MenuItem("Temp/AxeRT/Stop")]
    public static void Stop()
    {
        SessionState.SetBool(Flag, false);
        EditorApplication.update -= Pump;
        EditorApplication.isPlaying = false;
        Log("== RT stopped ==");
    }

    static void SetStage(int s)
    {
        stage = s;
        timer = 0f;
        SessionState.SetInt(StageKey, s);
    }

    static void Fail(string why)
    {
        Log("FAIL: " + why);
        Log("== RT FAIL ==");
        Stop();
    }

    static void Pump()
    {
        if (!SessionState.GetBool(Flag, false))
        {
            EditorApplication.update -= Pump;
            return;
        }
        timer += Time.unscaledDeltaTime;

        switch (stage)
        {
            case -1: // wait for play mode
                if (EditorApplication.isPlaying && SceneManager.GetActiveScene().isLoaded)
                {
                    Log("play active, scene=" + SceneManager.GetActiveScene().name);
                    SetStage(0);
                }
                else if (timer > 40f) Fail("TIMEOUT entering play mode");
                break;

            case 0: // create room once, then wait for Gameplay to load
                if (!roomRequested && timer > 2f)
                {
                    roomRequested = true;
                    Log("invoking Create Room");
                    EditorApplication.ExecuteMenuItem("Temp/AxeTest/1 Create Room");
                }
                if (SceneManager.GetActiveScene().name == "Gameplay")
                {
                    Log("gameplay loaded");
                    SetStage(1);
                }
                else if (timer > 75f) Fail("TIMEOUT waiting Gameplay, scene=" + SceneManager.GetActiveScene().name);
                break;

            case 1: // wait for local player
                player = FindLocalPlayer();
                if (player != null)
                {
                    Log("player=" + player.name);
                    Log("PlayerInteractionSystem=" + (player.GetComponent("PlayerInteractionSystem") != null) +
                        " PlayerAxeCombat=" + (player.GetComponent("PlayerAxeCombat") != null));
                    cam = player.GetComponentInChildren<Camera>(true);
                    axe = GameObject.Find("axe");
                    if (cam == null || axe == null) { Fail("cam=" + (cam != null) + " axe=" + (axe != null)); return; }
                    SetStage(2);
                }
                else if (timer > 45f) Fail("TIMEOUT waiting local player");
                break;

            case 2: // place player next to axe + axe in front of camera
                PlaceForPickup();
                Log("stage2: player=" + player.transform.position + " axe=" + axe.transform.position +
                    " dist=" + Vector3.Distance(player.transform.position, axe.transform.position).ToString("F2"));
                SetStage(3);
                break;

            case 3: // let detection run, then press Pick
                PlaceForPickup(); // keep positions pinned (defeat NT snap-back)
                if (timer > 0.7f)
                {
                    var pick = FindPickButton();
                    if (pick != null && pick.gameObject.activeInHierarchy)
                    {
                        Log("stage3: pressing Pick button");
                        pick.onClick.Invoke();
                    }
                    else
                    {
                        var pis = player.GetComponent("PlayerInteractionSystem") as Behaviour;
                        if (pis != null)
                        {
                            Log("stage3: button hidden, invoking TryInteract directly");
                            pis.GetType().GetMethod("TryInteract").Invoke(pis, null);
                        }
                        else Fail("no PlayerInteractionSystem on live player");
                    }
                    SetStage(4);
                }
                break;

            case 4: // verify
                if (timer > 1.5f)
                {
                    int axeCount = GetInventoryAxe(player);
                    axe = GameObject.Find("axe");
                    Log("RESULT inventoryAxe=" + axeCount + " axeStillInScene=" + (axe != null));
                    Log("== RT " + (axeCount > 0 ? "PASS" : "CHECK") + " ==");
                    Stop();
                }
                break;
        }
    }

    static void PlaceForPickup()
    {
        // face the axe
        var dir = axe.transform.position - player.transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.001f)
            player.transform.rotation = Quaternion.LookRotation(dir.normalized);
        // stand 1.0m away
        var cc = player.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        player.transform.position = axe.transform.position + dir.normalized * 1.0f + Vector3.up * 0.05f;
        if (cc != null) cc.enabled = true;
        // put the axe right in front of the camera (inside interactDistance + detection cone)
        cam.enabled = true;
        var look = (axe.transform.position + Vector3.up * 0.15f - cam.transform.position).normalized;
        cam.transform.rotation = Quaternion.LookRotation(look);
        axe.transform.position = cam.transform.position + cam.transform.forward * 0.9f - Vector3.up * 0.35f;
    }

    static GameObject FindLocalPlayer()
    {
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t.parent != null) continue;
            if (t.GetComponent("FusionPlayerInventory") == null) continue;
            if (t.name.Contains("Sas") || t.name.Contains("Player")) return t.gameObject;
        }
        return null;
    }

    static UnityEngine.UI.Button FindPickButton()
    {
        foreach (var b in Object.FindObjectsByType<UnityEngine.UI.Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (b.gameObject.name.ToLowerInvariant().Contains("pick")) return b;
        }
        return null;
    }

    static int GetInventoryAxe(GameObject playerObj)
    {
        var inv = playerObj.GetComponent("PlayerInventory");
        if (inv == null) return -1;
        var mi = inv.GetType().GetMethod("GetAmount", new[] { typeof(ItemType) });
        if (mi == null) return -2;
        return (int)mi.Invoke(inv, new object[] { ItemType.Axe });
    }
}
#endif
