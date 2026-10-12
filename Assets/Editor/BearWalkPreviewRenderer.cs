using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Render beberapa fase siklus jalan beruang ke PNG supaya gait-nya bisa DIPERIKSA,
/// bukan hanya diukur. Angka saja tidak cukup: duty/fase hasil heuristik mudah
/// menyesatkan pada gait dengan angkat kaki rendah.
///
/// Menu: Project Multiplayer > Render Bear Walk Preview
/// Keluaran: %LOCALAPPDATA%\Temp\bearwalk\walk_pNN_&lt;view&gt;.png
/// </summary>
public static class BearWalkPreviewRenderer
{
    private const string PrefabPath =
        "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Prefabs/Bear_Polar.prefab";
    private const string ClipPath =
        "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Animations/Bear_WalkGenerated.anim";
    private const int Phases = 8;
    private const int Width = 700;
    private const int Height = 500;

    [MenuItem("Project Multiplayer/Render Bear Walk Preview")]
    public static void RenderPreview()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
        if (prefab == null || clip == null)
        {
            Debug.LogError("[BearWalkPreview] prefab/klip tidak ditemukan");
            return;
        }

        string outDir = Path.Combine(Path.GetTempPath(), "bearwalk");
        Directory.CreateDirectory(outDir);

        var util = new PreviewRenderUtility();
        GameObject go = null;
        RenderTexture rt = null;
        Texture2D tex = null;
        try
        {
            go = Object.Instantiate(prefab);
            util.AddSingleGO(go);

            util.camera.clearFlags = CameraClearFlags.SolidColor;
            util.camera.backgroundColor = new Color(0.20f, 0.21f, 0.23f);
            util.camera.orthographic = true;
            util.camera.nearClipPlane = 0.05f;
            util.camera.farClipPlane = 100f;

            if (util.lights != null)
            {
                for (int i = 0; i < util.lights.Length; i++)
                {
                    util.lights[i].intensity = 1.3f;
                    util.lights[i].transform.rotation = Quaternion.Euler(48f, 34f, 0f);
                }
            }

            rt = new RenderTexture(Width, Height, 24);
            tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            // bounding box model untuk memusatkan kamera
            Bounds b = new Bounds(Vector3.zero, Vector3.one);
            bool has = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!has) { b = r.bounds; has = true; }
                else b.Encapsulate(r.bounds);
            }
            Vector3 center = has ? b.center : new Vector3(0f, 0.8f, 0f);
            float size = has ? Mathf.Max(b.size.x, b.size.z, b.size.y) : 2f;
            util.camera.orthographicSize = size * 0.62f;

            // arah pandang: 0 = samping (profil gait), 1 = 3/4 depan
            Vector3[] dirs =
            {
                new Vector3(1f, 0.16f, 0f),
                new Vector3(0.9f, 0.38f, 0.9f),
            };
            string[] tags = { "side", "hero" };

            for (int v = 0; v < dirs.Length; v++)
            {
                Vector3 dir = dirs[v].normalized;
                util.camera.transform.position = center + dir * (size * 3.5f);
                util.camera.transform.LookAt(center);

                for (int i = 0; i < Phases; i++)
                {
                    float phase = (float)i / Phases;
                    clip.SampleAnimation(go, phase * clip.length);

                    // PENTING: Camera.Render() biasa menghasilkan gambar KOSONG di URP.
                    // PreviewRenderUtility adalah jalur resmi Editor yang kompatibel SRP.
                    util.BeginPreview(new Rect(0f, 0f, Width, Height), GUIStyle.none);
                    util.camera.Render();
                    Texture rendered = util.EndPreview();

                    Graphics.Blit(rendered, rt);
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = null;

                    string file = Path.Combine(outDir, string.Format("walk_p{0:D2}_{1}.png", i, tags[v]));
                    File.WriteAllBytes(file, tex.EncodeToPNG());

                    if (v == 0 && i == 0)
                    {
                        Color bg = util.camera.backgroundColor;
                        Color[] px = tex.GetPixels();
                        int nonBg = 0;
                        for (int k = 0; k < px.Length; k++)
                        {
                            Color c = px[k];
                            if (Mathf.Abs(c.r - bg.r) + Mathf.Abs(c.g - bg.g) + Mathf.Abs(c.b - bg.b) > 0.08f)
                            {
                                nonBg++;
                            }
                        }
                        Debug.Log("[BearWalkPreview] piksel bukan-latar frame pertama: " + nonBg + " / " + px.Length);
                    }
                }
            }

            Debug.Log("[BearWalkPreview] " + (Phases * dirs.Length) + " PNG ditulis ke " + outDir);
        }
        finally
        {
            if (rt != null) Object.DestroyImmediate(rt);
            if (tex != null) Object.DestroyImmediate(tex);
            if (go != null) Object.DestroyImmediate(go);
            util.Cleanup();
        }
    }
}
