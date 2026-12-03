using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Render potret pose "memegang kapak dua tangan" supaya bisa dinilai mata manusia.
///
/// Angka yang benar belum tentu terlihat bagus, jadi ini melengkapinya. Dilakukan di edit mode
/// (bukan Play mode) karena pose-nya deterministik: sampel klip idle untuk badan, lalu sampel klip
/// pose untuk lengan. Klip pose hanya berisi kurva lengan, jadi badan tetap memakai pose idle.
///
/// Pakai PreviewRenderUtility karena Camera.Render() menghasilkan gambar kosong di URP.
/// </summary>
public static class AxeHoldPortraitRenderer
{
    private const string PlayerPrefabPath = "Assets/Assets/Prefabs/SasPlayerFusion2.prefab";
    private const string AxePrefabPath = "Assets/Assets/Prefabs/Axe.prefab";
    private const string IdleClipPath = "Assets/Animations/Axe_Idle_Baseline.anim";
    private const string HoldClipPath = "Assets/Animations/Axe_Hold_SAS.anim";
    private const string OutPngPath = "AxeHoldPose_preview.png";
    private const string CloseUpPngPath = "AxeHoldPose_hand.png";

    [MenuItem("Project Multiplayer/Render Axe Hold Portrait")]
    public static void Render()
    {
        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        GameObject axePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AxePrefabPath);
        AnimationClip holdClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(HoldClipPath);
        if (playerPrefab == null || axePrefab == null || holdClip == null)
        {
            Debug.LogError("[AxePortrait] prefab/klip tidak ditemukan");
            return;
        }

        GameObject player = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
        GameObject axe = (GameObject)PrefabUtility.InstantiatePrefab(axePrefab);
        try
        {
            player.transform.position = Vector3.zero;
            player.transform.rotation = Quaternion.identity;

            // badan: pose idle dari controller pemain, supaya bukan T-pose
            AnimationClip idle = FindIdleClip(player);
            if (idle != null)
            {
                idle.SampleAnimation(player, 0f);
            }

            // lengan: pose pegangan
            holdClip.SampleAnimation(player, 0f);

            // kapak ditempel dengan nilai binding game
            Transform rightHand = Find(player.transform, "Right_Hand");
            if (rightHand == null)
            {
                Debug.LogError("[AxePortrait] Right_Hand tidak ditemukan");
                return;
            }

            // Ambil nilai binding dari presenter di prefab supaya renderer tidak menyimpan salinan
            // yang bisa basi saat generator pose menghasilkan offset baru.
            Vector3 bindPos = Vector3.zero;
            Vector3 bindEuler = Vector3.zero;
            Vector3 bindScale = Vector3.one;
            bool foundBinding = false;
            foreach (MonoBehaviour mb in player.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || mb.GetType().Name != "HotbarHeldItemPresenter")
                {
                    continue;
                }

                SerializedObject so = new SerializedObject(mb);
                SerializedProperty list = so.FindProperty("heldItemBindings");
                if (list == null)
                {
                    continue;
                }

                for (int i = 0; i < list.arraySize; i++)
                {
                    SerializedProperty e = list.GetArrayElementAtIndex(i);
                    if (e.FindPropertyRelative("itemType").enumValueIndex != 3)
                    {
                        continue;
                    }

                    bindPos = e.FindPropertyRelative("localPosition").vector3Value;
                    bindEuler = e.FindPropertyRelative("localEulerAngles").vector3Value;
                    bindScale = e.FindPropertyRelative("localScale").vector3Value;
                    foundBinding = true;
                }
            }

            Debug.Log(string.Format("[AxePortrait] binding dari presenter: ada={0} pos={1} euler={2} scale={3}",
                foundBinding, bindPos, bindEuler, bindScale));

            axe.transform.SetParent(rightHand, false);
            axe.transform.localScale = bindScale;
            axe.transform.localRotation = Quaternion.Euler(bindEuler);
            axe.transform.localPosition = bindPos;

            Rigidbody rb = axe.GetComponentInChildren<Rigidbody>(true);
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
            }

            // ukur dulu supaya gambar ini bisa dipercaya
            Transform leftHand = Find(player.transform, "Left_Hand");
            Vector3 handle = axe.transform.TransformPoint(Vector3.right * 0.10f);
            float gap = leftHand != null ? Vector3.Distance(leftHand.position, handle) : -1f;
            Debug.Log(string.Format("[AxePortrait] jarak tangan kiri ke gagang = {0:F4} m", gap));

            // Satu PreviewRenderUtility untuk DUA sudut. Memanggil dua kali gagal diam-diam: Cleanup()
            // pada yang pertama menghancurkan objek yang sudah di-AddSingleGO, sehingga render kedua
            // tidak menghasilkan apa pun.
            PreviewRenderUtility preview = new PreviewRenderUtility();
            try
            {
                preview.AddSingleGO(player);
                preview.camera.clearFlags = CameraClearFlags.SolidColor;
                preview.camera.backgroundColor = new Color(0.17f, 0.18f, 0.21f, 1f);

                // Render kedua dalam satu PreviewRenderUtility gagal diam-diam (terbukti: gambar
                // kedua selalu kosong). Jadi yang paling dibutuhkan — close-up tangan — dirender
                // PERTAMA, dan potret seluruh badan kedua.
                if (rightHand != null)
                {
                    Vector3 focus = rightHand.position;
                    Vector3 camPos = focus + new Vector3(0.55f, 0.28f, -0.70f);
                    RenderView(preview, camPos, focus, 30f, CloseUpPngPath);
                }
                else
                {
                    Debug.LogWarning("[AxePortrait] rightHand null — close-up dilewati");
                }

                RenderView(preview, new Vector3(2.3f, 1.9f, -2.3f), new Vector3(0f, 1.05f, 0f), 45f, OutPngPath);
            }
            finally
            {
                preview.Cleanup();
            }
        }
        finally
        {
            Object.DestroyImmediate(axe);
            Object.DestroyImmediate(player);
        }
    }

    private static void RenderView(PreviewRenderUtility preview, Vector3 cameraPosition, Vector3 lookAt, float fieldOfView, string fileName)
    {
        int size = 900;

        preview.camera.fieldOfView = fieldOfView;
        preview.camera.transform.position = cameraPosition;
        preview.camera.transform.LookAt(lookAt);

        preview.BeginPreview(new Rect(0f, 0f, size, size), GUIStyle.none);
        preview.camera.Render();
        Texture previewTexture = preview.EndPreview();

        RenderTexture rt = RenderTexture.GetTemporary(size, size, 24);
        Graphics.Blit(previewTexture, rt);
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = rt;

        Texture2D shot = new Texture2D(size, size, TextureFormat.RGB24, false);
        shot.ReadPixels(new Rect(0f, 0f, size, size), 0, 0);
        shot.Apply();

        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(rt);

        string outPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", fileName));
        File.WriteAllBytes(outPath, shot.EncodeToPNG());
        Debug.Log("[AxePortrait] potret disimpan: " + outPath);
    }

    private static AnimationClip FindIdleClip(GameObject player)
    {
        Animator animator = player.GetComponentInChildren<Animator>(true);
        if (animator == null || animator.runtimeAnimatorController == null)
        {
            return null;
        }

        AnimationClip fallback = null;
        foreach (AnimationClip c in animator.runtimeAnimatorController.animationClips)
        {
            if (c == null)
            {
                continue;
            }

            if (c.name == "Unarmed_Idle")
            {
                return c;
            }

            if (fallback == null && c.name.IndexOf("Idle", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                fallback = c;
            }
        }

        return fallback;
    }

    private static Transform Find(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == name)
            {
                return t;
            }
        }

        return null;
    }
}
