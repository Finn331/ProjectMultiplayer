using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class LobbyFirearmsSetupTool
{
    private struct FirearmSpec
    {
        public ItemType ItemType;
        public string DisplayName;
        public string ShortCode;
        public string PrefabPath;
        public float Damage;
        public float Range;
        public float Pitch;
        public float TableOffsetX;
        public Color BadgeTint;
    }

    private static readonly FirearmSpec[] Specs =
    {
        new FirearmSpec
        {
            ItemType = ItemType.FirearmMk23Mod0,
            DisplayName = "Mk23 Mod 0",
            ShortCode = "MK23",
            PrefabPath = "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/Pistol/Mk23Mod0_Scriptable.prefab",
            Damage = 22f,
            Range = 60f,
            Pitch = 1.18f,
            TableOffsetX = -2.44f,
            BadgeTint = new Color(0.28f, 0.42f, 0.56f, 1f)
        },
        new FirearmSpec
        {
            ItemType = ItemType.FirearmAK12,
            DisplayName = "AK-12",
            ShortCode = "AK12",
            PrefabPath = "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/AK12/AK12_Scriptable.prefab",
            Damage = 28f,
            Range = 100f,
            Pitch = 0.96f,
            TableOffsetX = -1.22f,
            BadgeTint = new Color(0.50f, 0.34f, 0.22f, 1f)
        },
        new FirearmSpec
        {
            ItemType = ItemType.FirearmAK74N,
            DisplayName = "AK-74N",
            ShortCode = "AK74N",
            PrefabPath = "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/AK12/AK74N_Scriptable.prefab",
            Damage = 26f,
            Range = 100f,
            Pitch = 0.92f,
            TableOffsetX = 0.00f,
            BadgeTint = new Color(0.46f, 0.30f, 0.18f, 1f)
        },
        new FirearmSpec
        {
            ItemType = ItemType.FirearmMk18,
            DisplayName = "Mk18",
            ShortCode = "MK18",
            PrefabPath = "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/Mk18/Mk18_Scriptable.prefab",
            Damage = 25f,
            Range = 95f,
            Pitch = 1.05f,
            TableOffsetX = 1.22f,
            BadgeTint = new Color(0.32f, 0.38f, 0.30f, 1f)
        },
        new FirearmSpec
        {
            ItemType = ItemType.FirearmFAL,
            DisplayName = "FAL",
            ShortCode = "FAL",
            PrefabPath = "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/FAL/FAL_Scriptable.prefab",
            Damage = 34f,
            Range = 120f,
            Pitch = 0.84f,
            TableOffsetX = 2.44f,
            BadgeTint = new Color(0.38f, 0.32f, 0.44f, 1f)
        }
    };

    [MenuItem("Tools/Lobby/Setup All Firearms Testing Rack")]
    public static void SetupAllFirearmsInLobby()
    {
        WirePlayerPrefab();
        GenerateIconsAndUpdateDatabases();
        BuildLobbyFirearmsRack();
        Debug.Log("[LobbyFirearmsSetupTool] Completed full setup for all 5 KINEMATION firearms in Gameplay (Lobby).");
    }

    [MenuItem("Tools/Lobby/Verify Firearms Testing Setup")]
    public static void VerifyFirearmsEquipAndPickups()
    {
        int pass = 0;
        int total = 0;

        // 1. Check all 5 pickups in Gameplay.unity
        int itemMask = 1 << LayerMask.NameToLayer("Item");
        int obstacleMask = 1 << 0;
        foreach (FirearmSpec spec in Specs)
        {
            total++;
            GameObject go = GameObject.Find("Pickup_" + spec.ShortCode);
            if (go == null) { Debug.LogError($"[Verify] Missing Pickup_{spec.ShortCode}"); continue; }
            PickableItem pi = go.GetComponent<PickableItem>();
            Interactable ia = go.GetComponent<Interactable>();
            Vector3 eye = new Vector3(go.transform.position.x, 1.65f, go.transform.position.z - 1.15f);
            Vector3 dir = (go.transform.position - eye).normalized;
            float dist = Vector3.Distance(eye, go.transform.position);
            bool hitSelf = Physics.Raycast(eye, dir, out RaycastHit hit, 2.0f, itemMask) && hit.collider.gameObject == go;
            bool blocked = Physics.Raycast(eye, dir, dist, obstacleMask);
            if (pi != null && pi.itemType == spec.ItemType && ia != null && hitSelf && !blocked) pass++;
            else Debug.LogError($"[Verify] Pickup_{spec.ShortCode} failed: hitSelf={hitSelf} blocked={blocked}");
        }

        // 2. Check IconDBs
        string[] dbPaths = { "Assets/Resources/ItemIconDB.asset", "Assets/Assets/Item Icon Hotbar/ItemIconDB.asset" };
        foreach (string dbPath in dbPaths)
        {
            ItemIconDatabase db = AssetDatabase.LoadAssetAtPath<ItemIconDatabase>(dbPath);
            foreach (FirearmSpec spec in Specs)
            {
                total++;
                if (db != null && db.GetIcon(spec.ItemType) != null) pass++;
                else Debug.LogError($"[Verify] Missing icon for {spec.ItemType} in {dbPath}");
            }
        }

        // 3. Check SasPlayerFusion2 prefab bindings + simulated equip/unequip cycle
        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Prefabs/SasPlayerFusion2.prefab");
        GameObject testPlayer = UnityEngine.Object.Instantiate(playerPrefab);
        try
        {
            PlayerFirearmController fc = testPlayer.GetComponent<PlayerFirearmController>();
            HotbarHeldItemPresenter presenter = testPlayer.GetComponent<HotbarHeldItemPresenter>();
            total++;
            if (fc != null && presenter != null) pass++;
            else Debug.LogError("[Verify] Missing PlayerFirearmController or HotbarHeldItemPresenter on SasPlayerFusion2");

            if (fc != null)
            {
                foreach (FirearmSpec spec in Specs)
                {
                    total++;
                    fc.SetEquippedFirearm(spec.ItemType);
                    if (fc.IsFirearmEquipped && fc.EquippedFirearm == spec.ItemType) pass++;
                    else Debug.LogError($"[Verify] Failed to equip {spec.ItemType}");
                }

                total++;
                fc.SetEquippedFirearm(null);
                if (!fc.IsFirearmEquipped && fc.EquippedFirearm == null) pass++;
                else Debug.LogError("[Verify] Failed to unequip back to unarmed");
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(testPlayer);
        }

        Debug.Log($"[LobbyFirearmsSetupTool] VERIFICATION RESULT: {pass}/{total} PASS");
    }

    private static void WirePlayerPrefab()
    {
        const string playerPrefabPath = "Assets/Assets/Prefabs/SasPlayerFusion2.prefab";
        GameObject root = PrefabUtility.LoadPrefabContents(playerPrefabPath);
        try
        {
            PlayerFirearmController ctrl = root.GetComponent<PlayerFirearmController>();
            if (ctrl == null)
            {
                ctrl = root.AddComponent<PlayerFirearmController>();
            }

            // Save each firearm into its own lightweight Resources/Firearms/<ItemType>.asset so
            // SasPlayerFusion2.prefab spawns instantly without synchronously loading 100+ MB of
            // firearm meshes/textures/animations on the main thread (prevents Photon Fusion 10s timeout).
            const string resRoot = "Assets/Resources";
            const string resFirearms = "Assets/Resources/Firearms";
            if (!AssetDatabase.IsValidFolder(resRoot)) AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder(resFirearms)) AssetDatabase.CreateFolder(resRoot, "Firearms");

            SerializedObject so = new SerializedObject(ctrl);
            SerializedProperty bindingsProp = so.FindProperty("firearmBindings");
            bindingsProp.ClearArray();

            for (int i = 0; i < Specs.Length; i++)
            {
                GameObject weaponPf = AssetDatabase.LoadAssetAtPath<GameObject>(Specs[i].PrefabPath);
                if (weaponPf == null)
                {
                    Debug.LogError($"[LobbyFirearmsSetupTool] Missing firearm prefab at {Specs[i].PrefabPath}");
                    continue;
                }

                string defPath = $"{resFirearms}/{Specs[i].ItemType}.asset";
                FirearmDefinitionAsset def = AssetDatabase.LoadAssetAtPath<FirearmDefinitionAsset>(defPath);
                if (def == null)
                {
                    def = ScriptableObject.CreateInstance<FirearmDefinitionAsset>();
                    AssetDatabase.CreateAsset(def, defPath);
                }
                def.itemType = Specs[i].ItemType;
                def.displayName = Specs[i].DisplayName;
                def.weaponPrefab = weaponPf;
                def.damagePerShot = Specs[i].Damage;
                def.maxRange = Specs[i].Range;
                def.gunshotPitch = Specs[i].Pitch;
                EditorUtility.SetDirty(def);
            }
            AssetDatabase.SaveAssets();

            RuntimeAnimatorController unarmed = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/Fists/FPSAnimator_Unarmed_Generic.overrideController");
            if (unarmed == null)
            {
                Animator anim = root.GetComponent<Animator>();
                if (anim != null) unarmed = anim.runtimeAnimatorController;
            }

            so.FindProperty("unarmedController").objectReferenceValue = unarmed;
            so.ApplyModifiedPropertiesWithoutUndo();

            HotbarHeldItemPresenter presenter = root.GetComponent<HotbarHeldItemPresenter>();
            if (presenter != null)
            {
                SerializedObject pso = new SerializedObject(presenter);
                SerializedProperty fcProp = pso.FindProperty("firearmController");
                if (fcProp != null)
                {
                    fcProp.objectReferenceValue = ctrl;
                    pso.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            PrefabUtility.SaveAsPrefabAsset(root, playerPrefabPath);
            Debug.Log($"[LobbyFirearmsSetupTool] Wired PlayerFirearmController ({Specs.Length} firearms) on {playerPrefabPath}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void GenerateIconsAndUpdateDatabases()
    {
        const string iconFolder = "Assets/Assets/Item Icon Hotbar/Firearms";
        if (!AssetDatabase.IsValidFolder(iconFolder))
        {
            if (!AssetDatabase.IsValidFolder("Assets/Assets/Item Icon Hotbar"))
            {
                AssetDatabase.CreateFolder("Assets/Assets", "Item Icon Hotbar");
            }
            AssetDatabase.CreateFolder("Assets/Assets/Item Icon Hotbar", "Firearms");
        }

        Dictionary<ItemType, Sprite> generatedSprites = new Dictionary<ItemType, Sprite>();

        foreach (FirearmSpec spec in Specs)
        {
            string pngAssetPath = $"{iconFolder}/icon_{spec.ShortCode}.png";
            Texture2D tex = RenderFirearmThumbnail(spec);
            File.WriteAllBytes(pngAssetPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(pngAssetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(pngAssetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }

            Sprite sp = AssetDatabase.LoadAssetAtPath<Sprite>(pngAssetPath);
            if (sp != null)
            {
                generatedSprites[spec.ItemType] = sp;
            }
        }

        string[] dbPaths = { "Assets/Resources/ItemIconDB.asset", "Assets/Assets/Item Icon Hotbar/ItemIconDB.asset" };
        foreach (string dbPath in dbPaths)
        {
            ItemIconDatabase db = AssetDatabase.LoadAssetAtPath<ItemIconDatabase>(dbPath);
            if (db == null) continue;

            List<ItemIconDatabase.ItemIcon> list = db.icons != null
                ? new List<ItemIconDatabase.ItemIcon>(db.icons)
                : new List<ItemIconDatabase.ItemIcon>();

            foreach (KeyValuePair<ItemType, Sprite> kv in generatedSprites)
            {
                int idx = list.FindIndex(e => e != null && e.itemType == kv.Key);
                if (idx >= 0)
                {
                    list[idx].icon = kv.Value;
                }
                else
                {
                    list.Add(new ItemIconDatabase.ItemIcon { itemType = kv.Key, icon = kv.Value });
                }
            }

            db.icons = list.ToArray();
            EditorUtility.SetDirty(db);
            Debug.Log($"[LobbyFirearmsSetupTool] Updated {dbPath} (total icons: {db.icons.Length})");
        }

        AssetDatabase.SaveAssets();
    }

    private static Texture2D RenderFirearmThumbnail(FirearmSpec spec)
    {
        const int size = 128;
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(spec.PrefabPath);
        GameObject tempRoot = new GameObject("TempThumbRoot");
        tempRoot.transform.position = new Vector3(0f, 500f, 0f);

        GameObject camObj = new GameObject("TempThumbCam");
        GameObject lightObj = new GameObject("TempThumbLight");
        RenderTexture rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);

        try
        {
            GameObject visual = CreateCleanVisualClone(prefab, tempRoot.transform);
            visual.transform.localRotation = Quaternion.Euler(8f, 90f, 18f);

            Bounds wb = ComputeActiveRendererBounds(visual);
            float maxExtent = Mathf.Max(wb.size.x, wb.size.y, wb.size.z, 0.2f);

            Camera cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(spec.BadgeTint.r * 0.35f, spec.BadgeTint.g * 0.35f, spec.BadgeTint.b * 0.35f, 0.92f);
            cam.orthographic = true;
            cam.orthographicSize = maxExtent * 0.62f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 20f;
            cam.transform.position = wb.center + new Vector3(0f, 0f, -4f);
            cam.transform.LookAt(wb.center);
            cam.targetTexture = rt;

            Light key = lightObj.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.6f;
            key.color = Color.white;
            lightObj.transform.rotation = Quaternion.Euler(30f, -35f, 0f);

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            cam.Render();

            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);

            Color border = new Color(
                Mathf.Clamp01(spec.BadgeTint.r * 1.4f),
                Mathf.Clamp01(spec.BadgeTint.g * 1.4f),
                Mathf.Clamp01(spec.BadgeTint.b * 1.4f),
                1f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (x < 4 || x >= size - 4 || y < 4 || y >= size - 4)
                    {
                        tex.SetPixel(x, y, border);
                    }
                }
            }
            tex.Apply();

            RenderTexture.active = prev;
            return tex;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(camObj);
            UnityEngine.Object.DestroyImmediate(lightObj);
            UnityEngine.Object.DestroyImmediate(tempRoot);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }

    private static void BuildLobbyFirearmsRack()
    {
        Scene scene = EditorSceneManager.OpenScene("Assets/Scenes/Gameplay.unity", OpenSceneMode.Single);

        GameObject oldRack = GameObject.Find("FirearmsTestingRack");
        if (oldRack != null) UnityEngine.Object.DestroyImmediate(oldRack);
        GameObject oldPickups = GameObject.Find("LobbyFirearmPickups");
        if (oldPickups != null) UnityEngine.Object.DestroyImmediate(oldPickups);

        Vector3 tableCenter = new Vector3(0.50f, 0f, -3.20f);
        float tableWidth = 6.20f;
        float tableDepth = 0.96f;
        float tableTopY = 0.82f;

        GameObject rackRoot = new GameObject("FirearmsTestingRack");
        rackRoot.transform.position = tableCenter;

        Material tableMat = GetOrCreateUrpLitMaterial("Assets/Assets/Materials/FirearmRackTableMat.mat", new Color(0.18f, 0.20f, 0.23f, 1f), 0.35f);
        Material accentMat = GetOrCreateUrpLitMaterial("Assets/Assets/Materials/FirearmRackAccentMat.mat", new Color(0.11f, 0.12f, 0.14f, 1f), 0.45f);

        GameObject top = GameObject.CreatePrimitive(PrimitiveType.Cube);
        top.name = "TableTop";
        top.transform.SetParent(rackRoot.transform, false);
        top.transform.localPosition = new Vector3(0f, tableTopY - 0.04f, 0f);
        top.transform.localScale = new Vector3(tableWidth, 0.08f, tableDepth);
        top.GetComponent<Renderer>().sharedMaterial = tableMat;

        float legX = tableWidth * 0.5f - 0.14f;
        float legZ = tableDepth * 0.5f - 0.12f;
        Vector3[] legPositions =
        {
            new Vector3(-legX, (tableTopY - 0.08f) * 0.5f, -legZ),
            new Vector3(legX, (tableTopY - 0.08f) * 0.5f, -legZ),
            new Vector3(-legX, (tableTopY - 0.08f) * 0.5f, legZ),
            new Vector3(legX, (tableTopY - 0.08f) * 0.5f, legZ)
        };
        for (int i = 0; i < legPositions.Length; i++)
        {
            GameObject leg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            leg.name = "Leg_" + i;
            leg.transform.SetParent(rackRoot.transform, false);
            leg.transform.localPosition = legPositions[i];
            leg.transform.localScale = new Vector3(0.09f, tableTopY - 0.08f, 0.09f);
            leg.GetComponent<Renderer>().sharedMaterial = accentMat;
        }

        GameObject board = GameObject.CreatePrimitive(PrimitiveType.Cube);
        board.name = "HeaderSignBoard";
        board.transform.SetParent(rackRoot.transform, false);
        board.transform.localPosition = new Vector3(0f, tableTopY + 0.66f, tableDepth * 0.44f);
        board.transform.localScale = new Vector3(tableWidth * 0.94f, 0.24f, 0.05f);
        board.GetComponent<Renderer>().sharedMaterial = accentMat;

        // 2 vertical posts supporting the sign board
        for (int p = 0; p < 2; p++)
        {
            float sx = p == 0 ? -(tableWidth * 0.44f) : (tableWidth * 0.44f);
            GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cube);
            post.name = "SignPost_" + p;
            post.transform.SetParent(rackRoot.transform, false);
            post.transform.localPosition = new Vector3(sx, tableTopY + 0.33f, tableDepth * 0.44f);
            post.transform.localScale = new Vector3(0.06f, 0.66f, 0.06f);
            post.GetComponent<Renderer>().sharedMaterial = accentMat;
        }

        CreateWorldLabel(rackRoot.transform, "HeaderTitle", "FIREARMS TESTING RACK",
            new Vector3(0f, tableTopY + 0.66f, tableDepth * 0.44f - 0.035f), 2.5f, new Color(0.98f, 0.82f, 0.30f, 1f));

        GameObject pickupsRoot = new GameObject("LobbyFirearmPickups");
        pickupsRoot.transform.position = Vector3.zero;

        int itemLayer = LayerMask.NameToLayer("Item");
        if (itemLayer < 0) itemLayer = 3;

        foreach (FirearmSpec spec in Specs)
        {
            Vector3 slotWorldPos = new Vector3(tableCenter.x + spec.TableOffsetX, tableTopY + 0.16f, tableCenter.z);

            GameObject stand = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stand.name = "Stand_" + spec.ShortCode;
            stand.transform.SetParent(rackRoot.transform, false);
            stand.transform.localPosition = new Vector3(spec.TableOffsetX, tableTopY + 0.02f, 0f);
            stand.transform.localScale = new Vector3(0.86f, 0.04f, 0.30f);
            stand.GetComponent<Renderer>().sharedMaterial = accentMat;

            CreateWorldLabel(rackRoot.transform, "Label_" + spec.ShortCode, spec.DisplayName.ToUpperInvariant(),
                new Vector3(spec.TableOffsetX, tableTopY + 0.40f, tableDepth * 0.36f), 1.45f, Color.white);

            GameObject pickup = new GameObject("Pickup_" + spec.ShortCode);
            pickup.transform.SetParent(pickupsRoot.transform, true);
            pickup.transform.position = slotWorldPos;
            pickup.transform.rotation = Quaternion.identity;
            pickup.layer = itemLayer;

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(spec.PrefabPath);
            GameObject visual = CreateCleanVisualClone(prefab, pickup.transform);
            visual.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            Bounds pickupBounds = ComputeActiveRendererBounds(pickup);
            Vector3 localCenter = pickup.transform.InverseTransformPoint(pickupBounds.center);
            Vector3 size = new Vector3(
                Mathf.Max(0.45f, pickupBounds.size.x + 0.08f),
                Mathf.Max(0.24f, pickupBounds.size.y + 0.08f),
                Mathf.Max(0.28f, pickupBounds.size.z + 0.14f));

            float bottomOffset = pickupBounds.min.y - (tableTopY + 0.045f);
            pickup.transform.position -= new Vector3(0f, bottomOffset, 0f);

            BoxCollider box = pickup.AddComponent<BoxCollider>();
            box.center = localCenter;
            box.size = size;

            Rigidbody rb = pickup.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;

            PickableItem pickable = pickup.AddComponent<PickableItem>();
            pickable.itemType = spec.ItemType;
            pickable.itemName = spec.DisplayName;
            pickable.amount = 1;

            pickup.AddComponent<Interactable>();

            Debug.Log($"[LobbyFirearmsSetupTool] Placed '{spec.DisplayName}' at {pickup.transform.position} colliderSize={box.size} layer={pickup.layer}");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static GameObject CreateCleanVisualClone(GameObject weaponPrefab, Transform parent)
    {
        GameObject wrapper = new GameObject("Visual");
        wrapper.transform.SetParent(parent, false);
        wrapper.transform.localPosition = Vector3.zero;
        wrapper.transform.localRotation = Quaternion.identity;
        wrapper.transform.localScale = Vector3.one;

        GameObject clone = UnityEngine.Object.Instantiate(weaponPrefab, wrapper.transform);
        clone.name = weaponPrefab.name + "_Mesh";
        clone.transform.localPosition = Vector3.zero;
        clone.transform.localRotation = Quaternion.identity;
        clone.transform.localScale = Vector3.one;

        MonoBehaviour[] behaviours = clone.GetComponentsInChildren<MonoBehaviour>(true);
        foreach (MonoBehaviour mb in behaviours)
        {
            if (mb != null) UnityEngine.Object.DestroyImmediate(mb);
        }
        foreach (Animator anim in clone.GetComponentsInChildren<Animator>(true))
        {
            if (anim != null) UnityEngine.Object.DestroyImmediate(anim);
        }
        foreach (Collider col in clone.GetComponentsInChildren<Collider>(true))
        {
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
        }
        foreach (Rigidbody rb in clone.GetComponentsInChildren<Rigidbody>(true))
        {
            if (rb != null) UnityEngine.Object.DestroyImmediate(rb);
        }

        Bounds wb = ComputeActiveRendererBounds(clone);
        Vector3 offsetInWrapper = wrapper.transform.InverseTransformPoint(wb.center);
        clone.transform.localPosition -= offsetInWrapper;

        return wrapper;
    }

    private static Bounds ComputeActiveRendererBounds(GameObject root)
    {
        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(false);
        Bounds b = new Bounds(root.transform.position, Vector3.one * 0.2f);
        bool hasAny = false;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (!hasAny)
            {
                b = r.bounds;
                hasAny = true;
            }
            else
            {
                b.Encapsulate(r.bounds);
            }
        }
        return b;
    }

    private static void CreateWorldLabel(Transform parent, string name, string text, Vector3 localPos, float fontSize, Color color)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPos;
        obj.transform.localRotation = Quaternion.identity;

        TextMeshPro tmp = obj.AddComponent<TextMeshPro>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = color;
        tmp.rectTransform.sizeDelta = new Vector2(5f, 0.5f);
    }

    private static Material GetOrCreateUrpLitMaterial(string assetPath, Color color, float smoothness)
    {
        string dir = Path.GetDirectoryName(assetPath).Replace('\\', '/');
        if (!AssetDatabase.IsValidFolder(dir))
        {
            if (!AssetDatabase.IsValidFolder("Assets/Assets/Materials"))
            {
                AssetDatabase.CreateFolder("Assets/Assets", "Materials");
            }
        }

        Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (mat == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, assetPath);
        }

        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        else mat.color = color;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
