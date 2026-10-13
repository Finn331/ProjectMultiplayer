using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Membuat/memperbarui prefab jaringan hewan arktik di Assets/Resources/Wildlife/ArcticAnimal.prefab.
/// Menu: Project Multiplayer > Create Arctic Animal Prefab.
/// Isi: NetworkObject + AnimalAI + WildlifeAnimatorDriver + NavMeshAgent + CapsuleCollider,
/// dengan visual placeholder prosedural (kapsul + bola) sebagai FALLBACK untuk species
/// yang belum punya model.
///
/// Model asli per species diikat lewat WildlifeAnimatorDriver.visuals. PolarBear memakai model
/// Blink (Bear_Polar.prefab); scale & offset dihitung otomatis agar tinggi model pas dengan
/// CapsuleCollider dan kakinya menyentuh y = 0.
/// </summary>
public static class WildlifePrefabBuilder
{
    private const string PolarBearPrefabPath =
        "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Prefabs/Bear_Polar.prefab";

    /// <summary>Tinggi model yang diinginkan (meter) — disamakan dengan CapsuleCollider di root.</summary>
    private const float TargetModelHeight = 1.6f;

    /// <summary>
    /// Radius hitbox. Model bear setelah di-fit berukuran ~2,5 m lebar x 2,9 m panjang, jadi
    /// radius 0,5 (diameter 1 m) terlalu kecil dan tembakan ke badan sering meleset.
    /// Kapsul tidak bisa lebih panjang di Z daripada X, jadi 1,0 (diameter 2 m) dipakai:
    /// menutupi badan yang dibidik, tanpa membuat bear jadi dinding 2,9 m yang menghalangi melee.
    /// </summary>
    private const float HitboxRadius = 1f;

    [MenuItem("Project Multiplayer/Create Arctic Animal Prefab")]
    public static void CreatePrefab()
    {
        string dirPath = "Assets/Resources/Wildlife";
        if (!AssetDatabase.IsValidFolder(dirPath))
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            AssetDatabase.CreateFolder("Assets/Resources", "Wildlife");
        }

        string prefabPath = dirPath + "/ArcticAnimal.prefab";

        GameObject root = new GameObject("ArcticAnimal");

        CapsuleCollider collider = root.AddComponent<CapsuleCollider>();
        collider.height = TargetModelHeight;
        collider.radius = HitboxRadius;
        collider.center = new Vector3(0f, TargetModelHeight * 0.5f, 0f);

        NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
        agent.speed = 2f;
        agent.angularSpeed = 360f;
        agent.acceleration = 12f;
        agent.stoppingDistance = 0.4f;
        agent.radius = 0.45f;
        agent.height = TargetModelHeight;
        // Agent OFF secara default: klien non-master bisa menerima replika hewan
        // SEBELUM bake NavMesh lokal selesai ("Failed to create agent"). Authority
        // meng-enable agent di AnimalAI.Spawned(); proxy bergerak via lerp transform.
        agent.enabled = false;

        root.AddComponent<AnimalAI>();
        root.AddComponent<Fusion.NetworkObject>();

        // Visual prosedural netral (tanpa collider fisik).
        Transform visual = new GameObject("Visual").transform;
        visual.SetParent(root.transform, false);

        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        Object.DestroyImmediate(body.GetComponent<CapsuleCollider>());
        body.name = "Body";
        body.transform.SetParent(visual, false);
        body.transform.localScale = new Vector3(0.7f, 0.55f, 1.1f);
        body.transform.localPosition = new Vector3(0f, 0.9f, 0f);

        GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.DestroyImmediate(head.GetComponent<SphereCollider>());
        head.name = "Head";
        head.transform.SetParent(visual, false);
        head.transform.localScale = new Vector3(0.42f, 0.42f, 0.55f);
        head.transform.localPosition = new Vector3(0f, 1.25f, 0.85f);

        Material material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetColor("_BaseColor", new Color(0.85f, 0.87f, 0.9f));
        body.GetComponent<MeshRenderer>().sharedMaterial = material;
        head.GetComponent<MeshRenderer>().sharedMaterial = material;

        // Driver animasi + tabel species -> model.
        WildlifeAnimatorDriver driver = root.AddComponent<WildlifeAnimatorDriver>();
        ConfigureDriver(driver, visual);

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        Object.DestroyImmediate(root);

        if (saved != null)
        {
            Debug.Log("[WildlifePrefabBuilder] prefab tersimpan: " + prefabPath);
        }
        else
        {
            Debug.LogError("[WildlifePrefabBuilder] gagal menyimpan prefab.");
        }
    }

    private static void ConfigureDriver(WildlifeAnimatorDriver driver, Transform visual)
    {
        SerializedObject so = new SerializedObject(driver);
        so.FindProperty("visualRoot").objectReferenceValue = visual;

        SerializedProperty visuals = so.FindProperty("visuals");
        visuals.arraySize = 1;

        SerializedProperty entry = visuals.GetArrayElementAtIndex(0);
        entry.FindPropertyRelative("speciesName").stringValue = "PolarBear";

        GameObject polarPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PolarBearPrefabPath);
        entry.FindPropertyRelative("visualPrefab").objectReferenceValue = polarPrefab;
        entry.FindPropertyRelative("animatorController").objectReferenceValue = null;

        if (polarPrefab != null)
        {
            FitTransform(polarPrefab, entry);
        }
        else
        {
            Debug.LogWarning("[WildlifePrefabBuilder] model PolarBear tidak ditemukan di " + PolarBearPrefabPath);
        }

        // Parameter animator mengikuti pack Blink (bool locomotion + trigger serang).
        entry.FindPropertyRelative("idleParam").stringValue = "Idle";
        entry.FindPropertyRelative("walkParam").stringValue = "WalkForward";
        entry.FindPropertyRelative("runParam").stringValue = "Run Forward";
        entry.FindPropertyRelative("deathParam").stringValue = "Death";

        // Blink punya 4 klip serang; dipakai bergiliran supaya tidak monoton.
        SerializedProperty attackTriggers = entry.FindPropertyRelative("attackTriggers");
        attackTriggers.arraySize = 4;
        attackTriggers.GetArrayElementAtIndex(0).stringValue = "Attack1";
        attackTriggers.GetArrayElementAtIndex(1).stringValue = "Attack2";
        attackTriggers.GetArrayElementAtIndex(2).stringValue = "Attack3";
        attackTriggers.GetArrayElementAtIndex(3).stringValue = "Attack5";
        entry.FindPropertyRelative("attackLockSeconds").floatValue = 1.2f;

        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Hitung uniformScale + localOffset supaya tinggi model = TargetModelHeight, titik
    /// terendahnya (kaki) tepat di y = 0, dan ter-center di x/z. Memakai instance sementara
    /// karena Renderer.bounds hanya valid pada instance nyata.
    /// </summary>
    private static void FitTransform(GameObject modelPrefab, SerializedProperty entry)
    {
        GameObject probe = PrefabUtility.InstantiatePrefab(modelPrefab) as GameObject;
        if (probe == null)
        {
            return;
        }

        try
        {
            probe.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            probe.transform.localScale = Vector3.one;

            Renderer[] renderers = probe.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                Debug.LogWarning("[WildlifePrefabBuilder] model " + modelPrefab.name +
                                 " tidak punya Renderer — perhitungan scale dilewati.");
                return;
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            float height = Mathf.Max(0.01f, bounds.size.y);
            float scale = TargetModelHeight / height;

            Vector3 offset = new Vector3(
                -bounds.center.x * scale,
                -bounds.min.y * scale,
                -bounds.center.z * scale);

            entry.FindPropertyRelative("uniformScale").floatValue = scale;
            entry.FindPropertyRelative("localOffset").vector3Value = offset;
            entry.FindPropertyRelative("yawOffsetDegrees").floatValue = 0f;

            Debug.Log(string.Format(
                "[WildlifePrefabBuilder] fit {0}: tinggi asli {1:F2}m -> scale {2:F3}, offset {3}",
                modelPrefab.name, height, scale, offset));
        }
        finally
        {
            Object.DestroyImmediate(probe);
        }
    }
}
