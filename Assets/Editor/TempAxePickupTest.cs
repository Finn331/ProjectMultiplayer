#if UNITY_EDITOR
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// TEMPORARY axe-pickup E2E test driver (delete after verification).
// Results are appended to %LOCALAPPDATA%/Temp/axe_test.log because Play Mode logs
// are not visible via the MCP console.
public static class TempAxePickupTest
{
    const string LogPath = "Temp/axe_test.log";

    static void Log(string line)
    {
        File.AppendAllText(Path.Combine(System.Environment.GetEnvironmentVariable("LOCALAPPDATA"), LogPath),
            line + System.Environment.NewLine);
        Debug.Log("[AXETEST] " + line);
    }

    static void ResetLog()
    {
        File.WriteAllText(Path.Combine(System.Environment.GetEnvironmentVariable("LOCALAPPDATA"), LogPath), "");
    }

    [MenuItem("Temp/AxeTest/1 Create Room")]
    public static void CreateRoom()
    {
        ResetLog();
        Log("== create room ==");
        var all = Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var mb in all)
        {
            if (mb == null || mb.GetType().Name != "PhotonFusionBootstrap") continue;
            MethodInfo mi = null;
            int paramCount = 0;
            foreach (var m in mb.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.Name != "CreateRoom") continue;
                var ps = m.GetParameters();
                if ((ps.Length == 3 || ps.Length == 4) && ps[0].ParameterType == typeof(string))
                {
                    mi = m;
                    paramCount = ps.Length;
                    break;
                }
            }
            if (mi == null) { Log("CreateRoom(string,...) overload not found"); return; }
            if (paramCount == 3) mi.Invoke(mb, new object[] { "TEST-AXE", "Tester", 1 });
            else mi.Invoke(mb, new object[] { "TEST-AXE", "Tester", 1, true });
            Log("CreateRoom invoked");
            return;
        }
        Log("NO_BOOTSTRAP");
    }

    static GameObject FindLocalPlayer()
    {
        var all = Object.FindObjectsByType<Transform>(FindObjectsSortMode.None);
        foreach (var t in all)
        {
            if (t != t.root) continue;
            if (t.GetComponent("FusionPlayerInventory") == null) continue;
            if (t.name.Contains("Sas") || t.name.Contains("Player")) return t.gameObject;
        }
        return null;
    }

    [MenuItem("Temp/AxeTest/2 Load Gameplay Scene")]
    public static void LoadGameplayScene()
    {
        Log("== load gameplay ==");
        var all = Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var mb in all)
        {
            if (mb == null || mb.GetType().Name != "PhotonFusionSceneLoader") continue;
            var mi = mb.GetType().GetMethod("LoadGameplayLobby", BindingFlags.Public | BindingFlags.Instance);
            if (mi == null) { Log("LoadGameplayLobby missing"); return; }
            mi.Invoke(mb, null);
            Log("LoadGameplayLobby invoked");
            return;
        }
        Log("NO_SCENE_LOADER");
    }

    [MenuItem("Temp/AxeTest/3 Spawn Axe In Front")]
    public static void SpawnAxeInFront()
    {
        Log("== spawn axe ==");
        Log("scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        var player = FindLocalPlayer();
        if (player == null)
        {
            // MainMenu scene has no FusionPlayerSpawner; spawn the prefab directly (same
            // startup path runs Awake/Start and registers nothing networked — enough to test
            // the interaction/pickup code paths locally).
            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Prefabs/SasPlayerFusion2.prefab");
            if (playerPrefab == null) { Log("NO_PLAYER_PREFAB"); return; }
            player = Object.Instantiate(playerPrefab);
            player.name = "TEST_Player";
            Log("spawned offline player at " + player.transform.position);
        }
        Log("player=" + player.name + " pos=" + player.transform.position);
        var cam = player.GetComponentInChildren<Camera>();
        if (cam == null) { Log("NO_CAM"); return; }
        cam.enabled = true;
        var axePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Prefabs/Axe.prefab");
        if (axePrefab == null) { Log("NO_AXE_PREFAB"); return; }
        var fwd = cam.transform.forward; fwd.y = 0f; fwd.Normalize();
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
        var pos = player.transform.position + fwd * 1.4f + Vector3.up * 0.6f;
        var axe = Object.Instantiate(axePrefab, pos, Quaternion.identity);
        axe.name = "TEST_AxePickup";
        Log("axeSpawned=" + axe.transform.position);

        // aim the camera at the axe so the pickup raycast hits it
        var target = axe.transform.position + Vector3.up * 0.1f;
        cam.transform.rotation = Quaternion.LookRotation((target - cam.transform.position).normalized);
        Log("camera aimed at axe");
    }

    [MenuItem("Temp/AxeTest/4 Status")]
    public static void Status()
    {
        Log("== status ==");
        Log("scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        var player = FindLocalPlayer();
        if (player == null) { Log("NO_LOCAL_PLAYER"); return; }
        var interaction = player.GetComponent("PlayerInteractionSystem") as Behaviour;
        Log("interaction=" + (interaction != null ? "present" : "NULL"));
        // pick button state
        var buttons = Object.FindObjectsByType<Button>(FindObjectsSortMode.None);
        foreach (var b in buttons)
        {
            var n = b.gameObject.name.ToLowerInvariant();
            if (n.Contains("pick"))
                Log("pickButton=" + b.gameObject.name + " activeInHierarchy=" + b.gameObject.activeInHierarchy + " listeners=" + b.onClick.GetPersistentEventCount());
        }
        // axe present?
        var axe = GameObject.Find("TEST_AxePickup");
        Log("axeInScene=" + (axe != null ? axe.transform.position.ToString() : "NULL"));
        // inventory amount
        var inv = player.GetComponent("PlayerInventory");
        if (inv != null)
        {
            var getAmt = inv.GetType().GetMethod("GetAmount", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(ItemType) }, null);
            if (getAmt != null)
                Log("inventory Axe count=" + getAmt.Invoke(inv, new object[] { ItemType.Axe }));
        }
    }

    [MenuItem("Temp/AxeTest/5 Click Pick")]
    public static void ClickPick()
    {
        Log("== click pick ==");
        var buttons = Object.FindObjectsByType<Button>(FindObjectsSortMode.None);
        Button pick = null;
        foreach (var b in buttons)
        {
            if (b.gameObject.name.ToLowerInvariant().Contains("pick")) { pick = b; break; }
        }
        if (pick == null) { Log("NO_PICK_BUTTON"); return; }
        Log("clicking " + pick.gameObject.name + " active=" + pick.gameObject.activeInHierarchy);
        pick.onClick.Invoke();
        Log("clicked");
        // re-read inventory after a frame-ish delay is not possible here; status menu covers it
    }
}
#endif
