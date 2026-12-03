using System;
using Demo.Scripts.Runtime.Character;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

public static class PlayerControlPolishTool
{
    private const string PlayerPrefabPath = "Assets/Assets/Prefabs/SasPlayerFusion2.prefab";

    [MenuItem("Tools/Player/Apply Control & Game Feel Polish")]
    public static void ApplyControlAndGameFeelPolish()
    {
        TuneMovementSettings();
        WireCameraFeelOnPlayerPrefab();
        WireFistsCombatOnPlayerPrefab();
        AssetDatabase.SaveAssets();
        Debug.Log("[PlayerControlPolishTool] Applied movement tuning, PlayerCameraFeel & PlayerFistsCombat to SasPlayerFusion2.");
    }

    [MenuItem("Tools/Player/Wire Fists Combat On Player Prefab")]
    public static void WireFistsCombatOnPlayerPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        try
        {
            PlayerFistsCombat fists = root.GetComponent<PlayerFistsCombat>();
            if (fists == null)
            {
                fists = root.AddComponent<PlayerFistsCombat>();
            }

            GameObject fistsPf = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/Fists/Fists.prefab");
            RuntimeAnimatorController unarmed = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/Fists/FPSAnimator_Unarmed_Generic.overrideController");

            SerializedObject so = new SerializedObject(fists);
            so.FindProperty("fistsPrefab").objectReferenceValue = fistsPf;
            so.FindProperty("unarmedController").objectReferenceValue = unarmed;
            so.ApplyModifiedPropertiesWithoutUndo();

            HotbarHeldItemPresenter presenter = root.GetComponent<HotbarHeldItemPresenter>();
            if (presenter != null)
            {
                SerializedObject pso = new SerializedObject(presenter);
                SerializedProperty prop = pso.FindProperty("fistsCombat");
                if (prop != null)
                {
                    prop.objectReferenceValue = fists;
                    pso.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            Debug.Log($"[PlayerControlPolishTool] Wired PlayerFistsCombat (prefab={(fistsPf != null ? fistsPf.name : "NULL")}) on SasPlayerFusion2.prefab.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void TuneMovementSettings()
    {
        GameObject player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (player == null)
        {
            Debug.LogError("[PlayerControlPolishTool] SasPlayerFusion2.prefab not found.");
            return;
        }

        FPSMovementSettings ms = null;
        Component bridge = player.GetComponent("FusionFpsSasBridge");
        if (bridge != null)
        {
            var bso = new SerializedObject(bridge);
            ms = bso.FindProperty("sasMovementSettings")?.objectReferenceValue as FPSMovementSettings;
        }
        if (ms == null)
        {
            FPSMovement fm = player.GetComponent<FPSMovement>();
            if (fm != null)
            {
                var fso = new SerializedObject(fm);
                ms = fso.FindProperty("movementSettings")?.objectReferenceValue as FPSMovementSettings;
            }
        }

        if (ms == null)
        {
            Debug.LogError("[PlayerControlPolishTool] FPSMovementSettings asset not found.");
            return;
        }

        // Crisp FPS jump & gravity: apex = 6.2^2 / (2*18.5) = 1.04m, total airtime = 0.67s (no moon-float)
        ms.gravity = 18.5f;
        ms.jumpHeight = 6.2f;
        ms.airFriction = 0.55f;
        ms.airVelocity = 2.2f;
        ms.maxFallVelocity = 28f;

        // Snappier grounded start/stop feel while preserving smooth gait transitions
        ms.idle.velocitySmoothing = 10f;
        ms.walking.velocity = 3.2f;
        ms.walking.velocitySmoothing = 8f;
        ms.sprinting.velocity = 6.5f;
        ms.sprinting.velocitySmoothing = 6f;
        ms.crouching.velocity = 1.6f;
        ms.crouching.velocitySmoothing = 7f;

        // Fix broken Layer 6 groundMask -> Default (0) | Ground (8) | Object (11)
        int defaultBit = 1 << 0;
        int groundLayer = LayerMask.NameToLayer("Ground");
        int objectLayer = LayerMask.NameToLayer("Object");
        int mask = defaultBit;
        if (groundLayer >= 0) mask |= (1 << groundLayer);
        if (objectLayer >= 0) mask |= (1 << objectLayer);
        ms.groundMask = mask;

        // Crisp acceleration curve (0.0 -> 0.22s ramp)
        ms.accelerationCurve = new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 3.5f),
            new Keyframe(0.22f, 1f, 0f, 0f));

        EditorUtility.SetDirty(ms);
        Debug.Log($"[PlayerControlPolishTool] Tuned {AssetDatabase.GetAssetPath(ms)}: gravity={ms.gravity}, jumpHeight={ms.jumpHeight}, airFriction={ms.airFriction}, groundMask={ms.groundMask.value}");
    }

    private static void WireCameraFeelOnPlayerPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        try
        {
            PlayerCameraFeel feel = root.GetComponent<PlayerCameraFeel>();
            if (feel == null)
            {
                feel = root.AddComponent<PlayerCameraFeel>();
            }

            SerializedObject so = new SerializedObject(feel);
            so.FindProperty("playerCamera").objectReferenceValue = root.GetComponentInChildren<Camera>(true);
            so.FindProperty("fpsMovement").objectReferenceValue = root.GetComponent<FPSMovement>();
            so.FindProperty("fpsController").objectReferenceValue = root.GetComponent<FPSController>();
            so.FindProperty("firearmController").objectReferenceValue = root.GetComponent<PlayerFirearmController>();
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            Debug.Log("[PlayerControlPolishTool] Wired PlayerCameraFeel on SasPlayerFusion2.prefab.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    [MenuItem("Tools/Player/Verify Player Controls And Feel")]
    public static void VerifyPlayerControlsAndFeel()
    {
        int pass = 0;
        int total = 0;

        void Assert(bool cond, string label)
        {
            total++;
            if (cond) pass++;
            else Debug.LogError($"[ControlVerify FAIL] {label}");
        }

        // 1. Verify prefab wiring & MovementSettings
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        Assert(prefab != null, "SasPlayerFusion2 prefab exists");

        PlayerCameraFeel feelComp = prefab.GetComponent<PlayerCameraFeel>();
        Assert(feelComp != null, "PlayerCameraFeel attached on SasPlayerFusion2");

        FPSMovement fmPrefab = prefab.GetComponent<FPSMovement>();
        var fmSo = new SerializedObject(fmPrefab);
        FPSMovementSettings ms = fmSo.FindProperty("movementSettings")?.objectReferenceValue as FPSMovementSettings;
        Assert(ms != null, "FPSMovementSettings assigned");
        if (ms != null)
        {
            float apex = (ms.jumpHeight * ms.jumpHeight) / (2f * ms.gravity);
            float airTime = (2f * ms.jumpHeight) / ms.gravity;
            Assert(apex >= 0.85f && apex <= 1.25f, $"Crisp jump apex ({apex:F2}m)");
            Assert(airTime >= 0.55f && airTime <= 0.78f, $"Crisp jump airtime ({airTime:F2}s, non-floaty)");
            Assert((ms.groundMask.value & (1 << 0)) != 0, "groundMask includes Default layer for CanUnCrouch");
        }

        // 2. Verify LookArea delta accumulation & multitouch pointer isolation
        GameObject lookObj = new GameObject("TestLookArea");
        try
        {
            LookArea look = lookObj.AddComponent<LookArea>();
            var ev1 = new PointerEventData(null) { pointerId = 1, delta = new Vector2(10f, 5f) };
            var ev1b = new PointerEventData(null) { pointerId = 1, delta = new Vector2(6f, -2f) };
            var ev2 = new PointerEventData(null) { pointerId = 2, delta = new Vector2(99f, 99f) };

            look.OnPointerDown(ev1);
            look.OnDrag(ev1);
            look.OnPointerDown(ev2); // Second finger must NOT reset or hijack LookDelta
            look.OnDrag(ev2);        // Second finger drag must be ignored
            look.OnDrag(ev1b);       // First finger drag must accumulate

            float expectedScale = 1080f / Mathf.Max(360f, Screen.height);
            float expectedX = (10f + 6f) * expectedScale;
            float expectedY = (5f - 2f) * expectedScale;
            Assert(Mathf.Abs(look.LookDelta.x - expectedX) < 0.01f && Mathf.Abs(look.LookDelta.y - expectedY) < 0.01f,
                $"LookArea accumulates primary pointer & ignores secondary pointer (got {look.LookDelta}, expected ({expectedX:F2},{expectedY:F2}))");

            look.OnPointerUp(ev1);
            Assert(!look.IsDragging, "LookArea clears dragging state on primary pointer up");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(lookObj);
        }

        // 3. Verify FPSMovement acceleration, analog scaling, crouch, and jump launch
        GameObject testPlayer = UnityEngine.Object.Instantiate(prefab);
        try
        {
            testPlayer.transform.position = new Vector3(0f, 50f, 0f);
            var uic = testPlayer.GetComponent<KINEMATION.Shared.KAnimationCore.Runtime.Input.UserInputController>();
            if (uic != null) uic.Initialize();
            FPSMovement fm = testPlayer.GetComponent<FPSMovement>();
            CharacterController cc = testPlayer.GetComponent<CharacterController>();
            fm.SetExternalTick(true);
            fm.EnsureInitialized();
            fm.TickDeltaTime = 1f / 32f;

            // Analog joystick speed test: 35% stick vs 80% stick
            fm.SetInputDirection(new Vector2(0f, 0.35f));
            for (int i = 0; i < 16; i++) fm.TickMovement();
            float slowSpeed = new Vector2(fm.MoveVector.x, fm.MoveVector.z).magnitude;

            fm.SetInputDirection(new Vector2(0f, 0.80f));
            for (int i = 0; i < 16; i++) fm.TickMovement();
            float fastWalkSpeed = new Vector2(fm.MoveVector.x, fm.MoveVector.z).magnitude;
            Assert(fastWalkSpeed > slowSpeed + 0.5f, $"Analog joystick walk scaling works (slow={slowSpeed:F2}, fastWalk={fastWalkSpeed:F2})");

            // Sprint test
            fm.SetInputDirection(new Vector2(0f, 1f));
            fm.RequestSprint(true);
            for (int i = 0; i < 20; i++) fm.TickMovement();
            float sprintSpeed = new Vector2(fm.MoveVector.x, fm.MoveVector.z).magnitude;
            Assert(sprintSpeed > 5.5f, $"Sprint reaches crisp speed ({sprintSpeed:F2} m/s)");

            // Crouch toggle test (height shrinks & restores)
            float standingHeight = cc.height;
            fm.RequestSprint(false);
            bool crouched = fm.RequestCrouch(true);
            Assert(crouched && fm.PoseState == FPSPoseState.Crouching && cc.height < standingHeight - 0.3f,
                $"Crouch shrinks CharacterController ({standingHeight:F2} -> {cc.height:F2})");

            bool stoodUp = fm.RequestCrouch(false);
            Assert(stoodUp && fm.PoseState == FPSPoseState.Standing && Mathf.Abs(cc.height - standingHeight) < 0.01f,
                $"UnCrouch restores CharacterController height ({cc.height:F2})");

            // Jump launch test
            fm.RequestJump();
            Assert(fm.MovementState == FPSMovementState.InAir && fm.VerticalVelocity >= 5.5f,
                $"Jump launches crisply (state={fm.MovementState}, vY={fm.VerticalVelocity:F2})");

            // ExternalYawAuthority monotonic continuity test under simulated 32Hz NetworkTransform overwrite
            FPSController fc = testPlayer.GetComponent<FPSController>();
            fc.ExternalYawAuthority = true;
            fc.SyncAuthoritativeYaw(0f);

            var updateLookMethod = typeof(FPSController).GetMethod("UpdateLookInput",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var uicField = typeof(FPSController).GetField("_userInput",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var animField = typeof(FPSController).GetField("_animator",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var sensIdxField = typeof(FPSController).GetField("_sensitivityMultiplierPropertyIndex",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            uicField?.SetValue(fc, uic);
            animField?.SetValue(fc, testPlayer.GetComponent<Animator>());
            sensIdxField?.SetValue(fc, uic.GetPropertyIndex("SensitivityMultiplier"));
            uic.SetValue("SensitivityMultiplier", 1f);

            float prevYaw = 0f;
            float tickYaw = 0f;
            bool monotonicOk = true;
            for (int frame = 1; frame <= 60; frame++)
            {
                // Simulate NetworkTransform.Render() overwriting transform.rotation to lagged tick interpolation
                testPlayer.transform.rotation = Quaternion.Euler(0f, tickYaw, 0f);

                // Frame render update (order -20): FPSController applies exact monotonic authoritative yaw
                fc.SetExternalLookDelta(new Vector2(2f, 0f));
                updateLookMethod?.Invoke(fc, null);

                float renderedYaw = testPlayer.transform.eulerAngles.y;
                float step = Mathf.DeltaAngle(prevYaw, renderedYaw);
                if (step <= 0.1f || step > 4f)
                {
                    monotonicOk = false;
                }
                prevYaw = renderedYaw;

                // Simulate 32Hz Fusion tick snapshotting AuthoritativeYaw every 4 frames
                if (frame % 4 == 0)
                {
                    tickYaw = fc.AuthoritativeYaw;
                }
            }
            Assert(monotonicOk && Mathf.Abs(Mathf.DeltaAngle(120f, fc.AuthoritativeYaw)) < 0.1f,
                $"Camera yaw is strictly monotonic with zero 32Hz sawtooth (finalYaw={fc.AuthoritativeYaw:F2})");

            // 4. Verify PlayerFistsCombat + Hotbar full double-tap deselect-to-Fists
            PlayerFistsCombat fists = testPlayer.GetComponent<PlayerFistsCombat>();
            Assert(fists != null, "PlayerFistsCombat attached on SasPlayerFusion2");
            if (fists != null)
            {
                fists.SetFistsEquipped(true);
                Assert(fists.IsFistsEquipped, "Fists equip cleanly when holding nothing");
                Assert(fists.TryPunch(), "Fists TryPunch executes cleanly");

                fists.SetFistsEquipped(false);
                Assert(!fists.IsFistsEquipped, "Fists unequip cleanly when switching to item");
            }

            PlayerInventory inv = testPlayer.GetComponent<PlayerInventory>();
            MobileHotbarUI hotbar = testPlayer.GetComponent<MobileHotbarUI>();
            if (hotbar == null) hotbar = testPlayer.AddComponent<MobileHotbarUI>();
            hotbar.inventory = inv;

            // Fill all 5 hotbar slots
            inv.AddItem(ItemType.FirearmMk23Mod0, 1);
            inv.AddItem(ItemType.FirearmAK12, 1);
            inv.AddItem(ItemType.FirearmAK74N, 1);
            inv.AddItem(ItemType.FirearmMk18, 1);
            inv.AddItem(ItemType.FirearmFAL, 1);
            hotbar.Refresh();

            // 1st tap on slot 2 -> selects AK-74N
            hotbar.OnSlotTapped(2);
            Assert(hotbar.SelectedSlotIndex == 2 && hotbar.SelectedItem == ItemType.FirearmAK74N && !hotbar.IsDeselectedToFists,
                $"1st tap selects slot 2 ({hotbar.SelectedItem})");

            // 2nd tap on same slot 2 while full -> switches to Fists
            hotbar.OnSlotTapped(2);
            Assert(hotbar.SelectedSlotIndex == -1 && hotbar.SelectedItem == null && hotbar.IsDeselectedToFists,
                "2nd tap on occupied slot switches to Fists even when hotbar is full");

            // Refresh must keep Fists mode (not auto-reselect slot 0)
            hotbar.Refresh();
            Assert(hotbar.SelectedSlotIndex == -1 && hotbar.SelectedItem == null,
                "Refresh preserves Fists mode while manually deselected");

            // Tap slot 0 -> re-equips Mk23 Mod 0
            hotbar.OnSlotTapped(0);
            Assert(hotbar.SelectedSlotIndex == 0 && hotbar.SelectedItem == ItemType.FirearmMk23Mod0 && !hotbar.IsDeselectedToFists,
                "Tapping slot 0 exits Fists mode and selects slot 0");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(testPlayer);
        }

        Debug.Log($"[PlayerControlPolishTool] VERIFICATION RESULT: {pass}/{total} PASS");
    }
}
