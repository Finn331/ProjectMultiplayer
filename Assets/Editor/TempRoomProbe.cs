#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class TempRoomProbe
{
    [MenuItem("Temp/AxeRT/ProbeRoom")]
    public static void Probe()
    {
        var b = PhotonFusionBootstrap.Instance;
        if (b == null) { Debug.Log("[ROOMPROBE] NO_INSTANCE"); return; }
        var runner = b.Runner;
        Debug.Log("[ROOMPROBE] runner=" + (runner == null ? "null" : (runner.IsRunning ? "RUNNING" : "idle")));
    }

    [MenuItem("Temp/AxeRT/CreateRoomDirect")]
    public static void CreateRoomDirect()
    {
        var b = PhotonFusionBootstrap.Instance;
        if (b == null) { Debug.Log("[ROOMPROBE] NO_INSTANCE"); return; }
        b.CreateRoom("TEST-AXE", "Tester", 1);
        Debug.Log("[ROOMPROBE] CreateRoom called");
    }
}
#endif
