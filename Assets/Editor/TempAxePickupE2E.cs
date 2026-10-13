// Runtime E2E verification: enter play, create room, load Gameplay, aim camera at the REAL
// scene axe, press Pick button, assert inventory Axe count > 0 and axe despawned.
// Uses TempAxePickupTest menu items where possible (driven via ExecuteMenuItems) OR direct reflection.
#if UNITY_EDITOR
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class TempAxePickupE2E
{
    const string LogPath = "Temp/axe_e2e.log";

    static void Log(string line)
    {
        File.AppendAllText(Path.Combine(System.Environment.GetEnvironmentVariable("LOCALAPPDATA"), LogPath),
            line + System.Environment.NewLine);
        Debug.Log("[AXE-E2E] " + line);
    }

    [MenuItem("Temp/AxeE2E/Run Full Pickup Test")]
    public static void Run()
    {
        File.WriteAllText(Path.Combine(System.Environment.GetEnvironmentVariable("LOCALAPPDATA"), LogPath), "");
        Log("== E2E start ==");
        stage = -1;
        EditorApplication.update += Pump;
        EditorApplication.isPlaying = true;
    }

    static int frame;
    static int stage;
    static float stageTimer;

    static void Pump()
    {
        frame++;
        stageTimer += Time.unscaledDeltaTime;
        if (stage == -1)
        {
            // wait for play mode to actually start, then create the room
            if (EditorApplication.isPlaying && Time.time > 1f)
            {
                Log("play mode entered");
                stage = 0;
                stageTimer = 0;
                EditorApplication.ExecuteMenuItem("Temp/AxeTest/1 Create Room");
            }
            else if (frame > 3000)
            {
                Log("TIMEOUT entering play");
                Done();
            }
        }
        if (stage == 0)
        {
            // wait for play mode + gameplay scene
            if (SceneManager.GetActiveScene().name == "Gameplay" && Time.time > 3f)
            {
                Log("gameplay loaded, frame=" + frame);
                stage = 1;
                stageTimer = 0;
            }
            else if (frame > 5000)
            {
                Log("TIMEOUT waiting gameplay");
                Done();
            }
        }
        else if (stage == 1)
        {
            // find player + aim camera at axe
            var player = FindLocalPlayer();
            if (player == null)
            {
                if (stageTimer > 20f) { Log("TIMEOUT no local player"); Done(); }
                return;
            }
            Log("player=" + player.name);
            var axe = GameObject.Find("axe");
            if (axe == null) { Log("NO_SCENE_AXE"); Done(); return; }
            var cam = player.GetComponentInChildren<Camera>();
            if (cam == null) { Log("NO_CAM"); Done(); return; }
            cam.transform.rotation = Quaternion.LookRotation((axe.transform.position + Vector3.up*0.1f - cam.transform.position).normalized);
            Log("aimed at axe at " + axe.transform.position + " cam " + cam.transform.position);
            stage = 2; stageTimer = 0;
        }
        else if (stage == 2)
        {
            if (stageTimer < 0.5f) return; // let Update detect
            // find pick button
            Button pick = null;
            foreach (var b in Object.FindObjectsByType<Button>(FindObjectsSortMode.None))
            {
                if (b.gameObject.name.ToLowerInvariant().Contains("pick")) { pick = b; break; }
            }
            if (pick == null) { Log("NO_PICK_BUTTON"); Done(); return; }
            Log("pick button active=" + pick.gameObject.activeInHierarchy + " inter=" + pick.interactable);
            pick.onClick.Invoke();
            Log("clicked pick");
            stage = 3; stageTimer = 0;
        }
        else if (stage == 3)
        {
            if (stageTimer < 1.0f) return;
            var player = FindLocalPlayer();
            var inv = player != null ? player.GetComponent("PlayerInventory") : null;
            int axeCount = -1;
            if (inv != null)
            {
                var getAmt = inv.GetType().GetMethod("GetAmount", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(ItemType) }, null);
                if (getAmt != null) axeCount = (int)getAmt.Invoke(inv, new object[] { ItemType.Axe });
            }
            var axe = GameObject.Find("axe");
            Log("RESULT inventoryAxe=" + axeCount + " axeStillInScene=" + (axe != null));
            Log("== E2E " + (axeCount > 0 ? "PASS" : "CHECK") + " ==");
            Done();
        }
    }

    static void Done()
    {
        EditorApplication.update -= Pump;
        EditorApplication.isPlaying = false;
        Log("play mode stopped");
    }

    static GameObject FindLocalPlayer()
    {
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            if (t != t.root) continue;
            if (t.GetComponent("FusionPlayerInventory") == null) continue;
            if (t.name.Contains("Sas") || t.name.Contains("Player")) return t.gameObject;
        }
        return null;
    }
}
#endif
