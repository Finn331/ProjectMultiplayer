using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Memanggang (bake) klip pose & ayunan kapak + AvatarMask khusus lengan untuk rig SAS:
///   1. Axe_Hold_1H_SAS.anim + A_Axe_Hold_1H + Mask_Axe_RightArm -> pose siap 1 tangan (lengan kanan saja; badan/kepala/kaki/tangan kiri bebas).
///   2. Axe_Hold_SAS.anim    + A_Axe_Hold    + Mask_Axe_BothArms -> pose 2 tangan diagonal melee (kedua telapak menggenggam gagang kayu).
///   3. Axe_Swing_SAS.anim   + A_Axe_Swing   + Mask_Axe_RightArm -> ayunan tebasan 0.62s selaras 1:1 dengan pose 1H, jari selalu menggenggam erat, puncak tebas di t=0.20s.
/// </summary>
public static class AxeHoldClipBaker
{
    private const string PlayerPrefabPath = "Assets/Assets/Prefabs/SasPlayerFusion2.prefab";
    private const string AxePrefabPath = "Assets/Rowlan/Resources/Prefabs/axe.prefab";
    private const string UnarmedIdleClipPath =
        "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Animations/Locomotion/Generic/Unarmed/UnarmedLocomotion/Unarmed_Idle.anim";
    private const string FistClipPath =
        "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/Fists/Fists_Idle.fbx";
    private const string UpperBodyMaskPath =
        "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Animations/Masks/UpperBody.mask";

    private const string TwoHandClipPath = "Assets/Animations/Axe_Hold_SAS.anim";
    private const string OneHandClipPath = "Assets/Animations/Axe_Hold_1H_SAS.anim";
    private const string SwingClipPath = "Assets/Animations/Axe_Swing_SAS.anim";

    private const string SwingAssetPath = "Assets/Resources/AxeSwing/A_Axe_Swing.asset";
    private const string TwoHandOverlayAssetPath = "Assets/Resources/AxeSwing/A_Axe_Hold.asset";
    private const string OneHandOverlayAssetPath = "Assets/Resources/AxeSwing/A_Axe_Hold_1H.asset";
    private const string RightArmMaskAssetPath = "Assets/Resources/AxeSwing/Mask_Axe_RightArm.mask";
    private const string BothArmsMaskAssetPath = "Assets/Resources/AxeSwing/Mask_Axe_BothArms.mask";

    private const float AxeScale = 0.8f;

    // Pusat rongga kepalan di ruang lokal Right_Hand (diukur dari SkinnedMeshRenderer palmInnerMaxX = +1.69cm):
    //   Sisi belakang silinder kayu (r = 1.35cm) berada di x = +1.60cm sehingga menempel rapat ke pelat telapak (+1.69cm),
    //   lalu ke-4 jari & ibu jari dipecahkan secara analitik agar melingkari silinder tanpa celah udara maupun tembus kayu.
    private static readonly Vector3 RightHandGripCenterLocal = new Vector3(0.0310f, 0.0855f, 0.0f);
    // Offset titik genggam pada mesh kapak (lokal +X = pommel -0.333 -> kepala +0.358).
    // -0.11f menempatkan tangan lebih mantap ke pangkal gagang agar bilah menjulang proporsional seperti Hatchet/Axe Rust PC.
    private const float AxeMeshGripX = -0.11f;
    private const float AxeShaftRadius = 0.0135f; // 0.0169f * 0.8f

    // Sasaran pose siap 1 tangan bergaya Rust PC (lengan rileks turun di sisi rusuk, tidak terangkat seperti memegang obor; pergelangan lurus alami; bilah 3/4 selaras penempatan user).
    private static readonly Vector3 OneHandRightHandTarget = new Vector3(0.21f, 1.305f, 0.44f);
    private static readonly Vector3 OneHandRightElbowPole = new Vector3(0.32f, 1.15f, 0.16f);
    private static readonly Vector3 OneHandHandleWorldDir = new Vector3(-0.08f, 0.84f, 0.54f);
    private static readonly Vector3 OneHandBladeWorldDir = new Vector3(-0.52f, -0.18f, 0.83f);

    // Sasaran pose siap 2 tangan (kanan di gagang atas, kiri menggenggam gagang bawah 14.5cm di bawah kanan).
    private static readonly Vector3 TwoHandRightTarget = new Vector3(0.16f, 1.27f, 0.52f);
    private static readonly Vector3 TwoHandRightElbowPole = new Vector3(0.44f, 1.00f, 0.12f);
    private static readonly Vector3 TwoHandLeftTarget = new Vector3(0.04f, 1.13f, 0.44f);
    private static readonly Vector3 TwoHandLeftElbowPole = new Vector3(-0.36f, 0.96f, 0.10f);
    private static readonly Vector3 TwoHandBladeWorldDir = new Vector3(0.18f, 0.05f, 0.98f);
    private const float TwoHandHandSpacingAlongShaft = 0.145f;

    // Pusat rongga kepalan di ruang lokal Left_Hand (simetri cermin X dari Right_Hand).
    private static readonly Vector3 LeftHandGripCenterLocal = new Vector3(-0.0310f, 0.0855f, 0.0f);

    private const string RightShoulderPath =
        "Skeleton/Hips/Spine/Chest/UpperChest/Right_Shoulder";
    private const string RightUpperArmPath =
        "Skeleton/Hips/Spine/Chest/UpperChest/Right_Shoulder/Right_UpperArm";
    private const string RightLowerArmPath =
        "Skeleton/Hips/Spine/Chest/UpperChest/Right_Shoulder/Right_UpperArm/Right_LowerArm";
    private const string RightHandPath =
        "Skeleton/Hips/Spine/Chest/UpperChest/Right_Shoulder/Right_UpperArm/Right_LowerArm/Right_Hand";
    private const string LeftShoulderPath =
        "Skeleton/Hips/Spine/Chest/UpperChest/Left_Shoulder";
    private const string LeftUpperArmPath =
        "Skeleton/Hips/Spine/Chest/UpperChest/Left_Shoulder/Left_UpperArm";
    private const string LeftLowerArmPath =
        "Skeleton/Hips/Spine/Chest/UpperChest/Left_Shoulder/Left_UpperArm/Left_LowerArm";
    private const string LeftHandPath =
        "Skeleton/Hips/Spine/Chest/UpperChest/Left_Shoulder/Left_UpperArm/Left_LowerArm/Left_Hand";

    private const float HoldClipLength = 0.2f;
    private const float SwingClipLength = 0.62f;

    public static Vector3 ComputedAxeLocalPosition { get; private set; }
    public static Vector3 ComputedAxeLocalEuler { get; private set; }
    public static string LastBindingReport = string.Empty;

    [MenuItem("Project Multiplayer/Bake Axe Hold Clips")]
    public static void BakeAll()
    {
        var log = new StringBuilder();

        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        GameObject axePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AxePrefabPath);
        AnimationClip unarmedIdle = AssetDatabase.LoadAssetAtPath<AnimationClip>(UnarmedIdleClipPath);
        AnimationClip fists = LoadFirstClip(FistClipPath);
        AvatarMask upperMask = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);

        if (playerPrefab == null || axePrefab == null || unarmedIdle == null || fists == null || upperMask == null)
        {
            Debug.LogError("[AxeHoldBaker] asset sumber tidak lengkap (prefab/Unarmed_Idle/Fists_Idle/UpperBody.mask).");
            return;
        }

        AvatarMask rightArmMask = CreateArmMask(upperMask, RightArmMaskAssetPath, includeLeftArm: false);
        AvatarMask bothArmsMask = CreateArmMask(upperMask, BothArmsMaskAssetPath, includeLeftArm: true);

        GameObject player = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
        GameObject fistPlayer = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
        GameObject tposePlayer = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
        GameObject axe = (GameObject)PrefabUtility.InstantiatePrefab(axePrefab);

        try
        {
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            fistPlayer.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            tposePlayer.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            fists.SampleAnimation(fistPlayer, 0f);

            Transform rightShoulder = player.transform.Find(RightShoulderPath);
            Transform rightUpper = player.transform.Find(RightUpperArmPath);
            Transform rightLower = player.transform.Find(RightLowerArmPath);
            Transform rightHand = player.transform.Find(RightHandPath);
            Transform leftShoulder = player.transform.Find(LeftShoulderPath);
            Transform leftUpper = player.transform.Find(LeftUpperArmPath);
            Transform leftLower = player.transform.Find(LeftLowerArmPath);
            Transform leftHand = player.transform.Find(LeftHandPath);

            if (rightShoulder == null || rightUpper == null || rightLower == null || rightHand == null
                || leftShoulder == null || leftUpper == null || leftLower == null || leftHand == null)
            {
                Debug.LogError("[AxeHoldBaker] tulang lengan tidak ditemukan.");
                return;
            }

            // Bangun binding lokal kapak tunggal untuk Right_Hand:
            // Gagang (+X_axe) melintang di dalam rongga telapak tangan dari kelingking (-Z_hand) ke telunjuk (+Z_hand)
            // sedikit miring ke depan (+Y_hand ~14 derajat), bilah tajam (-Z_axe) menghadap ke depan buku jari (+Y_hand),
            // dan sisi datar bilah (+/-Y_axe) sejajar dengan bidang telapak tangan (+/-X_hand).
            ComputeRightHandAxeLocalBinding(out Vector3 axeBindLocalPos, out Quaternion axeBindLocalRot);
            ComputedAxeLocalPosition = axeBindLocalPos;
            ComputedAxeLocalEuler = axeBindLocalRot.eulerAngles;

            axe.transform.SetParent(rightHand, false);
            axe.transform.localScale = Vector3.one * AxeScale;
            axe.transform.localPosition = axeBindLocalPos;
            axe.transform.localRotation = axeBindLocalRot;

            // ================= 1. POSE SATU TANGAN RUST BREATHING LOOP (DEFAULT) =================
            AnimationClip oneHand = BakeBreathingIdleClip(
                player, fistPlayer, tposePlayer, unarmedIdle,
                rightShoulder, rightUpper, rightLower, rightHand, axe.transform,
                axeBindLocalPos, axeBindLocalRot);
            SaveClip(oneHand, OneHandClipPath);
            log.AppendLine($"[AxeHoldBaker] ditulis {OneHandClipPath} ({CountCurves(oneHand)} kurva breathing loop RightArm, durasi={oneHand.length:F2}s)");

            // ================= 2. POSE DUA TANGAN (DIAGONAL MELEE) =================
            unarmedIdle.SampleAnimation(player, 0f);
            Vector3 twoHandHandleDir = (TwoHandRightTarget - TwoHandLeftTarget).normalized;
            PoseRightArmAndHand(
                player, fistPlayer, tposePlayer, unarmedIdle,
                rightUpper, rightLower, rightHand, axe.transform,
                TwoHandRightTarget, TwoHandRightElbowPole,
                twoHandHandleDir, TwoHandBladeWorldDir,
                axeBindLocalRot);

            // Tangan kiri memegang bagian bawah gagang kayu (16.5cm di bawah titik genggam kanan, searah -handleDir).
            Vector3 rightGripWorld = rightHand.TransformPoint(RightHandGripCenterLocal);
            Vector3 leftGripWorld = rightGripWorld - axe.transform.right * TwoHandHandSpacingAlongShaft;
            Vector3 leftBladeDir = TwoHandBladeWorldDir.normalized;

            Quaternion leftBindRot = ComputeLeftHandAxeLocalRotation();
            Quaternion targetLeftHandRot = BuildAxeFrame(axe.transform.right, -leftBladeDir) * Quaternion.Inverse(leftBindRot);
            // Geser target pergelangan IK kiri supaya PUSAT TELAPAK KIRI (LeftHandGripCenterLocal) jatuh tepat di leftGripWorld.
            Vector3 leftWristOffsetWorld = targetLeftHandRot * LeftHandGripCenterLocal;
            Vector3 leftWristTargetWorld = leftGripWorld - leftWristOffsetWorld;

            SolveTwoBoneIK(leftUpper, leftLower, leftHand, leftWristTargetWorld, TwoHandLeftElbowPole);
            AlignForearmTwist(leftLower, leftHand.position, targetLeftHandRot * Vector3.forward, 0.92f);
            leftHand.rotation = targetLeftHandRot;
            CopyFingerRotations(fistPlayer, player, "Left_Hand");
            RefineFingerGrip(leftHand, tposePlayer, "Left_Hand", axe.transform, isRightHand: false, log: null);

            AnimationClip twoHand = BuildConstantArmClip(player, "Axe_Hold_SAS", rightShoulder, leftShoulder);
            SaveClip(twoHand, TwoHandClipPath);
            log.AppendLine($"[AxeHoldBaker] ditulis {TwoHandClipPath} ({CountCurves(twoHand)} kurva rotation-only BothArms)");

            // ================= 3. KLIP AYUNAN TEPAT 0.62s (SELARAS 1H) =================
            AnimationClip swing = BakeSwingClip(
                player, fistPlayer, tposePlayer, unarmedIdle,
                rightShoulder, rightUpper, rightLower, rightHand, axe.transform,
                axeBindLocalPos, axeBindLocalRot);
            SaveClip(swing, SwingClipPath);
            log.AppendLine($"[AxeHoldBaker] ditulis {SwingClipPath} ({CountCurves(swing)} kurva, durasi={swing.length:F3}s)");

            // Verifikasi laporan jarak jari pose 1H
            unarmedIdle.SampleAnimation(player, 0f);
            PoseRightArmAndHand(
                player, fistPlayer, tposePlayer, unarmedIdle,
                rightUpper, rightLower, rightHand, axe.transform,
                OneHandRightHandTarget, OneHandRightElbowPole,
                OneHandHandleWorldDir, OneHandBladeWorldDir,
                axeBindLocalRot, log);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            UpdateOrCreateOverlayAsset(TwoHandOverlayAssetPath, twoHand, bothArmsMask, 0.14f, 0.14f, log);
            UpdateOrCreateOverlayAsset(OneHandOverlayAssetPath, oneHand, rightArmMask, 0.14f, 0.14f, log);
            UpdateOrCreateOverlayAsset(SwingAssetPath, swing, rightArmMask, 0.04f, 0.11f, log);

            log.AppendLine($"[AxeHoldBaker] BINDING (1H & 2H) pos=({ComputedAxeLocalPosition.x:F5}f, {ComputedAxeLocalPosition.y:F5}f, {ComputedAxeLocalPosition.z:F5}f) euler=({ComputedAxeLocalEuler.x:F3}f, {ComputedAxeLocalEuler.y:F3}f, {ComputedAxeLocalEuler.z:F3}f) scale={AxeScale}f");
            LastBindingReport = log.ToString();
            Debug.Log(LastBindingReport);
        }
        finally
        {
            Object.DestroyImmediate(axe);
            Object.DestroyImmediate(tposePlayer);
            Object.DestroyImmediate(fistPlayer);
            Object.DestroyImmediate(player);
        }
    }

    private const float NaturalGripCantDeg = 27f;

    private static void ComputeRightHandAxeLocalBinding(out Vector3 localPos, out Quaternion localRot)
    {
        // Gagang (+X_axe) mengalir dari kelingking (-Z_hand) ke telunjuk (+Z_hand), miring ergonomis 27 deg ke +Y_hand
        // supaya saat siku turun rileks di sisi rusuk (tidak seperti memegang obor), pergelangan tangan tetap lurus alami.
        float rad = NaturalGripCantDeg * Mathf.Deg2Rad;
        Vector3 handleAxisInHand = new Vector3(0.02f, Mathf.Sin(rad), Mathf.Cos(rad)).normalized;
        // Sisi tajam bilah (-Z_axe) ortogonal terhadap gagang, searah garis alami buku jari (+Y_hand dimiringkan -22 deg).
        Vector3 desiredBladeEdgeInHand = new Vector3(0.0f, Mathf.Cos(rad), -Mathf.Sin(rad)).normalized;
        localRot = BuildAxeFrame(handleAxisInHand, -desiredBladeEdgeInHand);
        // Titik AxeMeshGripX di mesh kapak (dikali AxeScale) harus jatuh tepat di pusat rongga telapak tangan.
        localPos = RightHandGripCenterLocal - (localRot * Vector3.right) * (AxeMeshGripX * AxeScale);
    }

    private static Quaternion ComputeLeftHandAxeLocalRotation()
    {
        // Untuk Left_Hand (cermin -X untuk telapak), gunakan kemiringan genggam ergonomis yang sama (22 deg).
        float rad = NaturalGripCantDeg * Mathf.Deg2Rad;
        Vector3 handleAxisInLeft = new Vector3(-0.02f, Mathf.Sin(rad), Mathf.Cos(rad)).normalized;
        Vector3 desiredBladeEdgeInLeft = new Vector3(0.0f, Mathf.Cos(rad), -Mathf.Sin(rad)).normalized;
        return BuildAxeFrame(handleAxisInLeft, -desiredBladeEdgeInLeft);
    }

    private static void PoseRightArmAndHand(
        GameObject player,
        GameObject fistPlayer,
        GameObject tposePlayer,
        AnimationClip unarmedIdle,
        Transform rightUpper,
        Transform rightLower,
        Transform rightHand,
        Transform axe,
        Vector3 handGripWorldTarget,
        Vector3 elbowPoleWorld,
        Vector3 handleDirWorld,
        Vector3 bladeEdgeWorld,
        Quaternion axeBindLocalRot,
        StringBuilder log = null)
    {
        unarmedIdle.SampleAnimation(player, 0f);

        Quaternion desiredAxeWorldRot = BuildAxeFrame(handleDirWorld, -bladeEdgeWorld);
        Quaternion targetHandRot = desiredAxeWorldRot * Quaternion.Inverse(axeBindLocalRot);
        Vector3 gripOffsetWorld = targetHandRot * RightHandGripCenterLocal;
        Vector3 wristWorldTarget = handGripWorldTarget - gripOffsetWorld;

        // Pertahankan siku turun rileks di sisi rusuk (hindari mengangkat siku sejajar bahu seperti memegang obor),
        // sambil sedikit menyelaraskan arah horizontal terhadap lengan bawah agar pergelangan tetap lurus alami.
        Vector3 handLongWorld = (targetHandRot * Vector3.up).normalized;
        Vector3 handBackOfHand = (targetHandRot * Vector3.left).normalized; // punggung tangan kanan (-X_hand)
        Vector3 ergoDirFromWrist = (-handLongWorld + Vector3.down * 0.35f + Vector3.right * 0.12f + handBackOfHand * 0.05f).normalized;
        Vector3 ergoElbowPole = wristWorldTarget + ergoDirFromWrist * 0.28f;
        Vector3 blendedPole = Vector3.Lerp(elbowPoleWorld, ergoElbowPole, 0.30f);
        blendedPole.y = Mathf.Min(blendedPole.y, elbowPoleWorld.y + 0.03f);

        SolveTwoBoneIK(rightUpper, rightLower, rightHand, wristWorldTarget, blendedPole);
        AlignForearmTwist(rightLower, rightHand.position, targetHandRot * Vector3.forward, 0.92f);
        rightHand.rotation = targetHandRot;

        if (log != null)
        {
            Vector3 forearmDir = (rightHand.position - rightLower.position).normalized;
            float wristBendDeg = Vector3.Angle(forearmDir, (rightHand.up).normalized);
            float fwdTwistDeg = Vector3.SignedAngle(
                Vector3.ProjectOnPlane(rightLower.forward, forearmDir),
                Vector3.ProjectOnPlane(rightHand.forward, forearmDir),
                forearmDir);
            log.AppendLine($"[WristCheck] wristBendDeg={wristBendDeg:F1} deg, forearmTwistDelta={fwdTwistDeg:F1} deg, elbow={rightLower.position}");
        }

        CopyFingerRotations(fistPlayer, player, "Right_Hand");
        RefineFingerGrip(rightHand, tposePlayer, "Right_Hand", axe, isRightHand: true, log: log);
    }

    /// <summary>
    /// Memutar tulang lengan bawah (pronation/supination) mengelilingi sumbu siku->pergelangan
    /// sehingga arah ibu jari lengan bawah mengalir mulus mengikuti orientasi tangan tanpa patah di bola pergelangan.
    /// </summary>
    private static void AlignForearmTwist(Transform lowerArm, Vector3 handWorldPos, Vector3 targetHandForwardWorld, float transferRatio)
    {
        if (lowerArm == null) return;
        Vector3 forearmAxis = handWorldPos - lowerArm.position;
        if (forearmAxis.sqrMagnitude < 1e-6f) return;
        forearmAxis.Normalize();

        Vector3 curFwdProj = Vector3.ProjectOnPlane(lowerArm.forward, forearmAxis);
        Vector3 tgtFwdProj = Vector3.ProjectOnPlane(targetHandForwardWorld, forearmAxis);
        if (curFwdProj.sqrMagnitude < 1e-6f || tgtFwdProj.sqrMagnitude < 1e-6f) return;

        float delta = Vector3.SignedAngle(curFwdProj.normalized, tgtFwdProj.normalized, forearmAxis);
        lowerArm.rotation = Quaternion.AngleAxis(delta * Mathf.Clamp01(transferRatio), forearmAxis) * lowerArm.rotation;
    }

    /// <summary>
    /// Menyelesaikan tekukan ke-5 jari secara analitik langsung terhadap silinder gagang kayu di ruang dunia
    /// (r = 1.35cm) supaya seluruh ruas (Intermediate, Distal, Tip, dan Ibu Jari) memeluk gagang rapat tanpa celah udara.
    /// </summary>
    private static void RefineFingerGrip(
        Transform hand,
        GameObject tposePlayer,
        string handBoneName,
        Transform axe,
        bool isRightHand,
        StringBuilder log)
    {
        Vector3 gripWorld = hand.TransformPoint(isRightHand ? RightHandGripCenterLocal : LeftHandGripCenterLocal);
        Vector3 shaftDir = axe != null ? axe.right.normalized : hand.forward.normalized;
        Vector3 palmOut = isRightHand ? hand.right.normalized : (-hand.right).normalized;
        Vector3 handUp = hand.up.normalized;

        // 1. Pecahkan 4 jari (Index, Middle, Ring, Pinky) agar setiap ruas menempel ke permukaan gagang.
        foreach (string finger in new[] { "Index", "Middle", "Ring", "Pinky" })
        {
            Transform prox = FindByNameContains(hand, finger + "Proximal");
            Transform inter = FindByNameContains(hand, finger + "Intermediate");
            Transform dist = FindByNameContains(hand, finger + "Distal");
            Transform end = FindByNameContains(hand, finger + "DistalEnd");
            if (prox == null || inter == null || dist == null || end == null) continue;

            // Sumbu tekuk biologis jari dari bidang Fists_Idle (atau sumbu poros gagang).
            Vector3 flexAxisWorld = Vector3.Cross(inter.position - prox.position, dist.position - inter.position);
            if (flexAxisWorld.sqrMagnitude < 1e-6f) flexAxisWorld = shaftDir;
            flexAxisWorld.Normalize();
            if (Vector3.Dot(flexAxisWorld, shaftDir) < 0f) flexAxisWorld = -flexAxisWorld;

            Quaternion baseProx = prox.rotation;
            Quaternion baseInterLocal = inter.localRotation;
            Quaternion baseDistLocal = dist.localRotation;

            float bestScore = float.MaxValue;
            float bestP = 0f, bestI = 0f, bestD = 0f;

            // Coarse search around natural flexion plane
            for (float ap = -65f; ap <= 35f; ap += 5f)
            {
                prox.rotation = Quaternion.AngleAxis(ap, flexAxisWorld) * baseProx;
                inter.localRotation = baseInterLocal;
                Quaternion curBaseI = inter.rotation;
                for (float ai = -55f; ai <= 55f; ai += 5f)
                {
                    inter.rotation = Quaternion.AngleAxis(ai, flexAxisWorld) * curBaseI;
                    dist.localRotation = baseDistLocal;
                    Quaternion curBaseD = dist.rotation;
                    for (float ad = -55f; ad <= 55f; ad += 6f)
                    {
                        dist.rotation = Quaternion.AngleAxis(ad, flexAxisWorld) * curBaseD;
                        float s = EvaluateFingerFit(prox.position, inter.position, dist.position, end.position,
                            gripWorld, shaftDir, palmOut, handUp);
                        if (s < bestScore)
                        {
                            bestScore = s;
                            bestP = ap; bestI = ai; bestD = ad;
                        }
                    }
                }
            }

            // Fine search ±4 deg
            float p0 = bestP, i0 = bestI, d0 = bestD;
            for (float ap = p0 - 4f; ap <= p0 + 4f; ap += 1f)
            {
                prox.rotation = Quaternion.AngleAxis(ap, flexAxisWorld) * baseProx;
                inter.localRotation = baseInterLocal;
                Quaternion curBaseI = inter.rotation;
                for (float ai = i0 - 4f; ai <= i0 + 4f; ai += 1f)
                {
                    inter.rotation = Quaternion.AngleAxis(ai, flexAxisWorld) * curBaseI;
                    dist.localRotation = baseDistLocal;
                    Quaternion curBaseD = dist.rotation;
                    for (float ad = d0 - 4f; ad <= d0 + 4f; ad += 1f)
                    {
                        dist.rotation = Quaternion.AngleAxis(ad, flexAxisWorld) * curBaseD;
                        float s = EvaluateFingerFit(prox.position, inter.position, dist.position, end.position,
                            gripWorld, shaftDir, palmOut, handUp);
                        if (s < bestScore)
                        {
                            bestScore = s;
                            bestP = ap; bestI = ai; bestD = ad;
                        }
                    }
                }
            }

            // Apply optimal wrap deterministically from saved base local rotations
            prox.rotation = Quaternion.AngleAxis(bestP, flexAxisWorld) * baseProx;
            inter.localRotation = baseInterLocal;
            inter.rotation = Quaternion.AngleAxis(bestI, flexAxisWorld) * inter.rotation;
            dist.localRotation = baseDistLocal;
            dist.rotation = Quaternion.AngleAxis(bestD, flexAxisWorld) * dist.rotation;

            if (log != null)
            {
                float dInt = DistToLine(inter.position, gripWorld, shaftDir) * 100f;
                float dDis = DistToLine(dist.position, gripWorld, shaftDir) * 100f;
                float dTip = DistToLine(end.position, gripWorld, shaftDir) * 100f;
                log.AppendLine($"[FingerSolve] {handBoneName}/{finger}: Inter={dInt:F2}cm Dist={dDis:F2}cm Tip={dTip:F2}cm");
            }
        }

        // 2. Pecahkan Ibu Jari (Thumb) agar melingkari sisi berlawanan gagang & mengunci di atas jari telunjuk/tengah.
        Transform tProx = FindByNameContains(hand, "ThumbProximal");
        Transform tInter = FindByNameContains(hand, "ThumbIntermediate");
        Transform tDist = FindByNameContains(hand, "ThumbDistal");
        Transform tEnd = FindByNameContains(hand, "ThumbDistalEnd");
        if (tProx != null && tInter != null && tDist != null && tEnd != null)
        {
            Quaternion bP = tProx.rotation;
            Quaternion bILocal = tInter.localRotation;
            Quaternion bDLocal = tDist.localRotation;
            Vector3 axA = hand.forward.normalized;
            Vector3 axB = palmOut;
            Vector3 axC = handUp;

            float bestTS = float.MaxValue;
            float bp1 = 0f, bp2 = 0f, bi = 0f, bd = 0f;

            for (float a1 = -40f; a1 <= 40f; a1 += 8f)
            {
                for (float a2 = -32f; a2 <= 32f; a2 += 8f)
                {
                    tProx.rotation = Quaternion.AngleAxis(a2, axB) * Quaternion.AngleAxis(a1, axA) * bP;
                    tInter.localRotation = bILocal;
                    Quaternion bI = tInter.rotation;
                    for (float ai = -35f; ai <= 45f; ai += 8f)
                    {
                        tInter.rotation = Quaternion.AngleAxis(ai, axC) * bI;
                        tDist.localRotation = bDLocal;
                        Quaternion bD = tDist.rotation;
                        for (float ad = -30f; ad <= 40f; ad += 10f)
                        {
                            tDist.rotation = Quaternion.AngleAxis(ad, axC) * bD;
                            float s = EvaluateThumbFit(tInter.position, tDist.position, tEnd.position,
                                gripWorld, shaftDir, palmOut, handUp, hand.forward);
                            if (s < bestTS)
                            {
                                bestTS = s;
                                bp1 = a1; bp2 = a2; bi = ai; bd = ad;
                            }
                        }
                    }
                }
            }

            tProx.rotation = Quaternion.AngleAxis(bp2, axB) * Quaternion.AngleAxis(bp1, axA) * bP;
            tInter.localRotation = bILocal;
            tInter.rotation = Quaternion.AngleAxis(bi, axC) * tInter.rotation;
            tDist.localRotation = bDLocal;
            tDist.rotation = Quaternion.AngleAxis(bd, axC) * tDist.rotation;

            if (log != null)
            {
                float dTI = DistToLine(tInter.position, gripWorld, shaftDir) * 100f;
                float dTD = DistToLine(tDist.position, gripWorld, shaftDir) * 100f;
                float dTE = DistToLine(tEnd.position, gripWorld, shaftDir) * 100f;
                log.AppendLine($"[ThumbSolve]  {handBoneName}/Thumb: Int={dTI:F2}cm Dist={dTD:F2}cm Tip={dTE:F2}cm");
            }
        }
    }

    private static float DistToLine(Vector3 p, Vector3 lineOrigin, Vector3 lineDir)
    {
        Vector3 c = lineOrigin + lineDir * Vector3.Dot(p - lineOrigin, lineDir);
        return Vector3.Distance(p, c);
    }

    private static float EvaluateFingerFit(
        Vector3 proxPos,
        Vector3 interPos,
        Vector3 distPos,
        Vector3 endPos,
        Vector3 shaftOrigin,
        Vector3 shaftDir,
        Vector3 palmOut,
        Vector3 handUp)
    {
        // Jari-jari kayu = 1.35cm + tebal bantalan pelat armor jari ~0.75-0.85cm -> target tulang pas permukaan
        const float rIntTarget = 0.0226f;
        const float rDistTarget = 0.0220f;
        const float rEndTarget = 0.0195f;
        const float minSafe = AxeShaftRadius + 0.0078f; // 2.13cm min tulang agar pelat jari menyentuh kayu tanpa menembus

        Vector3 cInt = shaftOrigin + shaftDir * Vector3.Dot(interPos - shaftOrigin, shaftDir);
        Vector3 cDis = shaftOrigin + shaftDir * Vector3.Dot(distPos - shaftOrigin, shaftDir);
        Vector3 cEnd = shaftOrigin + shaftDir * Vector3.Dot(endPos - shaftOrigin, shaftDir);
        Vector3 midSeg1 = 0.5f * (proxPos + interPos);
        Vector3 midSeg2 = 0.5f * (interPos + distPos);
        float dInt = Vector3.Distance(interPos, cInt);
        float dDis = Vector3.Distance(distPos, cDis);
        float dEnd = Vector3.Distance(endPos, cEnd);
        float dM1 = DistToLine(midSeg1, shaftOrigin, shaftDir);
        float dM2 = DistToLine(midSeg2, shaftOrigin, shaftDir);

        float score = Mathf.Abs(dInt - rIntTarget) * 2.2f
                    + Mathf.Abs(dDis - rDistTarget) * 2.5f
                    + Mathf.Abs(dEnd - rEndTarget) * 2.2f;

        if (dInt < minSafe) score += (minSafe - dInt) * 35f;
        if (dDis < minSafe) score += (minSafe - dDis) * 35f;
        if (dEnd < minSafe) score += (minSafe - dEnd) * 30f;
        if (dM1 < minSafe) score += (minSafe - dM1) * 30f;
        if (dM2 < minSafe) score += (minSafe - dM2) * 30f;

        // Pastikan jari melingkar mengelilingi gagang:
        // Inter di atas (+handUp), Distal di depan (+palmOut), Tip menekuk ke bawah (-handUp).
        float intUp = Vector3.Dot(interPos - cInt, handUp);
        float disOut = Vector3.Dot(distPos - cDis, palmOut);
        float endUp = Vector3.Dot(endPos - cEnd, handUp);
        if (intUp < 0.008f) score += (0.008f - intUp) * 12f;
        if (disOut < 0.010f) score += (0.010f - disOut) * 14f;
        if (endUp > -0.003f) score += (endUp + 0.003f) * 10f;

        return score;
    }

    private static float EvaluateThumbFit(
        Vector3 tInterPos,
        Vector3 tDistPos,
        Vector3 tEndPos,
        Vector3 shaftOrigin,
        Vector3 shaftDir,
        Vector3 palmOut,
        Vector3 handUp,
        Vector3 handFwd)
    {
        const float minSafe = AxeShaftRadius + 0.0112f; // 2.47cm min agar pelat ibu jari berada tepat di luar permukaan kayu
        Vector3 cI = shaftOrigin + shaftDir * Vector3.Dot(tInterPos - shaftOrigin, shaftDir);
        Vector3 cD = shaftOrigin + shaftDir * Vector3.Dot(tDistPos - shaftOrigin, shaftDir);
        Vector3 cE = shaftOrigin + shaftDir * Vector3.Dot(tEndPos - shaftOrigin, shaftDir);
        Vector3 midID = 0.5f * (tInterPos + tDistPos);

        float dI = Vector3.Distance(tInterPos, cI);
        float dD = Vector3.Distance(tDistPos, cD);
        float dE = Vector3.Distance(tEndPos, cE);
        float dMid = DistToLine(midID, shaftOrigin, shaftDir);

        float score = Mathf.Abs(dI - 0.0265f) * 1.6f
                    + Mathf.Abs(dD - 0.0255f) * 2.5f
                    + Mathf.Abs(dE - 0.0245f) * 2.5f;

        if (dI < minSafe) score += (minSafe - dI) * 40f;
        if (dD < minSafe) score += (minSafe - dD) * 40f;
        if (dE < minSafe) score += (minSafe - dE) * 35f;
        if (dMid < minSafe) score += (minSafe - dMid) * 30f;

        // Ibu jari berada di sisi depan (+palmOut) dan atas (+handUp), mengunci berlawanan arah dengan 4 jari.
        float dOut = Vector3.Dot(tDistPos - cD, palmOut);
        float eOut = Vector3.Dot(tEndPos - cE, palmOut);
        float dUp = Vector3.Dot(tDistPos - cD, handUp);
        if (dOut < 0.010f) score += (0.010f - dOut) * 12f;
        if (eOut < 0.010f) score += (0.010f - eOut) * 12f;
        if (dUp < 0.006f) score += (0.006f - dUp) * 10f;

        // Pastikan ujung ibu jari berada di zona tengah jari telunjuk/tengah (mengunci gagang dari atas-depan).
        float sAlong = Vector3.Dot(tEndPos - shaftOrigin, shaftDir);
        score += Mathf.Abs(sAlong - 0.008f) * 1.5f;

        return score;
    }

    private struct ArmPoseKeyframe
    {
        public float t;
        public Vector3 hand;
        public Vector3 pole;
        public Vector3 handle;
        public Vector3 blade;
    }

    private static AnimationClip BakeBreathingIdleClip(
        GameObject player,
        GameObject fistPlayer,
        GameObject tposePlayer,
        AnimationClip unarmedIdle,
        Transform rightShoulder,
        Transform rightUpper,
        Transform rightLower,
        Transform rightHand,
        Transform axe,
        Vector3 axeBindLocalPos,
        Quaternion axeBindLocalRot)
    {
        Vector3 h0 = OneHandRightHandTarget;
        Vector3 p0 = OneHandRightElbowPole;
        Vector3 d0 = OneHandHandleWorldDir.normalized;
        Vector3 b0 = OneHandBladeWorldDir.normalized;

        var keyframes = new[]
        {
            new ArmPoseKeyframe { t = 0.00f, hand = h0,                                       pole = p0,                                       handle = d0,                                       blade = b0 },
            new ArmPoseKeyframe { t = 0.60f, hand = h0 + new Vector3(-0.002f,  0.004f, 0.002f), pole = p0 + new Vector3( 0.002f,  0.003f, 0.000f), handle = (d0 + new Vector3(-0.008f,  0.014f, 0.004f)).normalized, blade = (b0 + new Vector3(-0.010f, 0.006f, 0f)).normalized },
            new ArmPoseKeyframe { t = 1.20f, hand = h0 + new Vector3(-0.004f,  0.008f, 0.003f), pole = p0 + new Vector3( 0.004f,  0.006f, 0.001f), handle = (d0 + new Vector3(-0.014f,  0.024f, 0.008f)).normalized, blade = (b0 + new Vector3(-0.018f, 0.012f, 0f)).normalized },
            new ArmPoseKeyframe { t = 1.80f, hand = h0 + new Vector3( 0.002f,  0.003f, 0.001f), pole = p0 + new Vector3(-0.002f,  0.002f, 0.000f), handle = (d0 + new Vector3( 0.006f,  0.010f, 0.003f)).normalized, blade = (b0 + new Vector3( 0.012f, 0.004f, 0f)).normalized },
            new ArmPoseKeyframe { t = 2.40f, hand = h0,                                       pole = p0,                                       handle = d0,                                       blade = b0 }
        };

        return BakeKeyframedRightArmClip(
            "Axe_Hold_1H_SAS", loopTime: true, keyframes,
            player, fistPlayer, tposePlayer, unarmedIdle,
            rightShoulder, rightUpper, rightLower, rightHand, axe,
            axeBindLocalPos, axeBindLocalRot);
    }

    private static AnimationClip BakeSwingClip(
        GameObject player,
        GameObject fistPlayer,
        GameObject tposePlayer,
        AnimationClip unarmedIdle,
        Transform rightShoulder,
        Transform rightUpper,
        Transform rightLower,
        Transform rightHand,
        Transform axe,
        Vector3 axeBindLocalPos,
        Quaternion axeBindLocalRot)
    {
        // Rust PC Hatchet Chop Choreography (0.58s, impact tepat di t=0.18s):
        //   t=0.00 : Stance siap Rust 1H exact
        //   t=0.10 : Cock-back windup cepat ke kanan-atas
        //   t=0.18 : CRISP DIAGONAL IMPACT melewati crosshair (matches hitDelaySeconds=0.18s!)
        //   t=0.24 : Follow-through berat di kiri-bawah
        //   t=0.58 : Smooth recovery tepat kembali ke Hold 1H
        var keyframes = new[]
        {
            new ArmPoseKeyframe { t = 0.00f, hand = OneHandRightHandTarget,          pole = OneHandRightElbowPole,          handle = OneHandHandleWorldDir,              blade = OneHandBladeWorldDir },
            new ArmPoseKeyframe { t = 0.05f, hand = new Vector3(0.26f, 1.33f, 0.43f), pole = new Vector3(0.36f, 1.13f, 0.12f), handle = new Vector3(-0.04f, 0.87f,  0.49f), blade = new Vector3(-0.52f, -0.14f, 0.84f) },
            new ArmPoseKeyframe { t = 0.10f, hand = new Vector3(0.29f, 1.39f, 0.40f), pole = new Vector3(0.40f, 1.16f, 0.09f), handle = new Vector3( 0.00f, 0.91f,  0.41f), blade = new Vector3(-0.46f,  0.04f, 0.89f) },
            new ArmPoseKeyframe { t = 0.14f, hand = new Vector3(0.22f, 1.33f, 0.47f), pole = new Vector3(0.36f, 1.12f, 0.12f), handle = new Vector3(-0.22f, 0.72f,  0.66f), blade = new Vector3(-0.56f, -0.32f, 0.76f) },
            new ArmPoseKeyframe { t = 0.18f, hand = new Vector3(0.08f, 1.24f, 0.51f), pole = new Vector3(0.33f, 1.05f, 0.14f), handle = new Vector3(-0.44f, 0.28f,  0.85f), blade = new Vector3(-0.48f, -0.74f, 0.47f) },
            new ArmPoseKeyframe { t = 0.24f, hand = new Vector3(0.04f, 1.18f, 0.47f), pole = new Vector3(0.31f, 1.01f, 0.13f), handle = new Vector3(-0.46f, 0.14f,  0.88f), blade = new Vector3(-0.44f, -0.80f, 0.41f) },
            new ArmPoseKeyframe { t = 0.36f, hand = new Vector3(0.13f, 1.23f, 0.46f), pole = new Vector3(0.32f, 1.06f, 0.14f), handle = new Vector3(-0.26f, 0.54f,  0.80f), blade = new Vector3(-0.54f, -0.52f, 0.66f) },
            new ArmPoseKeyframe { t = 0.47f, hand = new Vector3(0.19f, 1.26f, 0.46f), pole = new Vector3(0.31f, 1.10f, 0.15f), handle = new Vector3(-0.14f, 0.72f,  0.68f), blade = new Vector3(-0.55f, -0.40f, 0.73f) },
            new ArmPoseKeyframe { t = 0.58f, hand = OneHandRightHandTarget,          pole = OneHandRightElbowPole,          handle = OneHandHandleWorldDir,              blade = OneHandBladeWorldDir }
        };

        return BakeKeyframedRightArmClip(
            "Axe_Swing_SAS", loopTime: false, keyframes,
            player, fistPlayer, tposePlayer, unarmedIdle,
            rightShoulder, rightUpper, rightLower, rightHand, axe,
            axeBindLocalPos, axeBindLocalRot);
    }

    private static AnimationClip BakeKeyframedRightArmClip(
        string clipName,
        bool loopTime,
        ArmPoseKeyframe[] keyframes,
        GameObject player,
        GameObject fistPlayer,
        GameObject tposePlayer,
        AnimationClip unarmedIdle,
        Transform rightShoulder,
        Transform rightUpper,
        Transform rightLower,
        Transform rightHand,
        Transform axe,
        Vector3 axeBindLocalPos,
        Quaternion axeBindLocalRot)
    {
        axe.localPosition = axeBindLocalPos;
        axe.localRotation = axeBindLocalRot;

        var rotCurves = new Dictionary<string, (AnimationCurve x, AnimationCurve y, AnimationCurve z, AnimationCurve w)>();
        var branchTransforms = rightShoulder.GetComponentsInChildren<Transform>(true);

        foreach (ArmPoseKeyframe kf in keyframes)
        {
            PoseRightArmAndHand(
                player, fistPlayer, tposePlayer, unarmedIdle,
                rightUpper, rightLower, rightHand, axe,
                kf.hand, kf.pole, kf.handle, kf.blade, axeBindLocalRot);

            foreach (Transform t in branchTransforms)
            {
                string path = GetRelativePath(t, player.transform);
                if (!rotCurves.TryGetValue(path, out var tuple))
                {
                    tuple = (new AnimationCurve(), new AnimationCurve(), new AnimationCurve(), new AnimationCurve());
                    rotCurves[path] = tuple;
                }

                Quaternion q = t.localRotation;
                if (tuple.w.length > 0)
                {
                    int last = tuple.w.length - 1;
                    float dot = q.x * tuple.x.keys[last].value
                              + q.y * tuple.y.keys[last].value
                              + q.z * tuple.z.keys[last].value
                              + q.w * tuple.w.keys[last].value;
                    if (dot < 0f)
                    {
                        q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    }
                }

                tuple.x.AddKey(kf.t, q.x);
                tuple.y.AddKey(kf.t, q.y);
                tuple.z.AddKey(kf.t, q.z);
                tuple.w.AddKey(kf.t, q.w);
            }
        }

        AnimationClip clip = new AnimationClip { name = clipName, frameRate = 30f };
        foreach (var kv in rotCurves)
        {
            SmoothCurveTangents(kv.Value.x);
            SmoothCurveTangents(kv.Value.y);
            SmoothCurveTangents(kv.Value.z);
            SmoothCurveTangents(kv.Value.w);

            clip.SetCurve(kv.Key, typeof(Transform), "m_LocalRotation.x", kv.Value.x);
            clip.SetCurve(kv.Key, typeof(Transform), "m_LocalRotation.y", kv.Value.y);
            clip.SetCurve(kv.Key, typeof(Transform), "m_LocalRotation.z", kv.Value.z);
            clip.SetCurve(kv.Key, typeof(Transform), "m_LocalRotation.w", kv.Value.w);
        }

        clip.EnsureQuaternionContinuity();

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = loopTime;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return clip;
    }

    private static void SmoothCurveTangents(AnimationCurve curve)
    {
        for (int i = 0; i < curve.length; i++)
        {
            AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
            AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
        }
    }

    /// <summary>Bangun rotasi kapak di mana +X = arah gagang ke mata, +Z = berlawanan sisi bilah tajam (-Z = bilah tajam).</summary>
    private static Quaternion BuildAxeFrame(Vector3 handleDirWorld, Vector3 pollForwardHintWorld)
    {
        Vector3 xAxis = handleDirWorld.normalized;
        Vector3 zAxis = (pollForwardHintWorld - Vector3.Dot(pollForwardHintWorld, xAxis) * xAxis).normalized;
        if (zAxis.sqrMagnitude < 0.0001f)
        {
            zAxis = Vector3.Cross(xAxis, Vector3.right).normalized;
        }
        Vector3 yAxis = Vector3.Cross(zAxis, xAxis).normalized;
        zAxis = Vector3.Cross(xAxis, yAxis).normalized;

        Matrix4x4 m = Matrix4x4.identity;
        m.SetColumn(0, xAxis);
        m.SetColumn(1, yAxis);
        m.SetColumn(2, zAxis);
        return m.rotation;
    }

    private static AvatarMask CreateArmMask(AvatarMask sourceUpperMask, string outPath, bool includeLeftArm)
    {
        AvatarMask mask = Object.Instantiate(sourceUpperMask);
        mask.name = System.IO.Path.GetFileNameWithoutExtension(outPath);

        for (int i = 0; i < System.Enum.GetValues(typeof(AvatarMaskBodyPart)).Length - 1; i++)
        {
            var part = (AvatarMaskBodyPart)i;
            bool active = part == AvatarMaskBodyPart.RightArm
                || part == AvatarMaskBodyPart.RightHandIK
                || part == AvatarMaskBodyPart.RightFingers
                || (includeLeftArm && (part == AvatarMaskBodyPart.LeftArm
                    || part == AvatarMaskBodyPart.LeftHandIK
                    || part == AvatarMaskBodyPart.LeftFingers));
            mask.SetHumanoidBodyPartActive(part, active);
        }

        for (int i = 0; i < mask.transformCount; i++)
        {
            string p = mask.GetTransformPath(i);
            if (string.IsNullOrEmpty(p))
            {
                mask.SetTransformActive(i, true);
                continue;
            }

            bool isRightArm = p.Contains("Right_Shoulder");
            bool isLeftArm = includeLeftArm && p.Contains("Left_Shoulder");
            mask.SetTransformActive(i, isRightArm || isLeftArm);
        }

        AvatarMask existing = AssetDatabase.LoadAssetAtPath<AvatarMask>(outPath);
        if (existing != null)
        {
            AssetDatabase.DeleteAsset(outPath);
        }

        AssetDatabase.CreateAsset(mask, outPath);
        return AssetDatabase.LoadAssetAtPath<AvatarMask>(outPath);
    }

    private static AnimationClip LoadFirstClip(string path)
    {
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
        {
            if (o is AnimationClip c && !c.name.Contains("preview"))
            {
                return c;
            }
        }

        return null;
    }

    private static void CopyFingerRotations(GameObject fistPlayer, GameObject player, string handBoneName)
    {
        Transform fistHand = FindByName(fistPlayer.transform, handBoneName);
        Transform targetHand = FindByName(player.transform, handBoneName);
        if (fistHand == null || targetHand == null)
        {
            return;
        }

        foreach (Transform finger in fistHand.GetComponentsInChildren<Transform>(true))
        {
            if (finger == fistHand)
            {
                continue;
            }

            Transform target = FindByName(targetHand, finger.name);
            if (target != null)
            {
                target.localRotation = finger.localRotation;
            }
        }
    }

    private static Transform FindByNameContains(Transform root, string keyword)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t != root && t.name.Contains(keyword))
            {
                return t;
            }
        }

        return null;
    }

    private static Transform FindByName(Transform root, string name)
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

    private static AnimationClip BuildConstantArmClip(GameObject player, string clipName, Transform rightShoulder, Transform leftShoulder)
    {
        AnimationClip clip = new AnimationClip { name = clipName, frameRate = 30f };

        RecordBranchRotations(clip, player.transform, rightShoulder);
        if (leftShoulder != null)
        {
            RecordBranchRotations(clip, player.transform, leftShoulder);
        }

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        return clip;
    }

    private static void RecordBranchRotations(AnimationClip clip, Transform root, Transform branchRoot)
    {
        if (branchRoot == null)
        {
            return;
        }

        foreach (Transform t in branchRoot.GetComponentsInChildren<Transform>(true))
        {
            string path = GetRelativePath(t, root);
            Quaternion q = t.localRotation;
            SetConstant(clip, path, "m_LocalRotation.x", q.x);
            SetConstant(clip, path, "m_LocalRotation.y", q.y);
            SetConstant(clip, path, "m_LocalRotation.z", q.z);
            SetConstant(clip, path, "m_LocalRotation.w", q.w);
        }
    }

    private static void SetConstant(AnimationClip clip, string path, string property, float value)
    {
        clip.SetCurve(path, typeof(Transform), property, AnimationCurve.Constant(0f, HoldClipLength, value));
    }

    private static void SaveClip(AnimationClip clip, string path)
    {
        AnimationClip existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing != null)
        {
            AssetDatabase.DeleteAsset(path);
        }

        AssetDatabase.CreateAsset(clip, path);
    }

    private static int CountCurves(AnimationClip clip)
    {
        return AnimationUtility.GetCurveBindings(clip).Length;
    }

    private static void SolveTwoBoneIK(Transform a, Transform b, Transform c, Vector3 target, Vector3 pole)
    {
        float lab = Vector3.Distance(a.position, b.position);
        float lbc = Vector3.Distance(b.position, c.position);
        float lat = Mathf.Clamp(Vector3.Distance(a.position, target), 0.001f, (lab + lbc) * 0.999f);

        float cosA = (lab * lab + lat * lat - lbc * lbc) / (2f * lab * lat);
        float angleA = Mathf.Acos(Mathf.Clamp(cosA, -1f, 1f)) * Mathf.Rad2Deg;

        Vector3 at = (target - a.position).normalized;
        Vector3 ap = (pole - a.position).normalized;
        Vector3 planeNormal = Vector3.Cross(at, ap).normalized;
        if (planeNormal.sqrMagnitude < 0.001f)
        {
            planeNormal = Vector3.up;
        }

        Vector3 desiredB = a.position + Quaternion.AngleAxis(angleA, planeNormal) * at * lab;

        Quaternion rotA = Quaternion.FromToRotation(b.position - a.position, desiredB - a.position);
        a.rotation = rotA * a.rotation;

        Quaternion rotB = Quaternion.FromToRotation(c.position - b.position, target - b.position);
        b.rotation = rotB * b.rotation;
    }

    private static void UpdateOrCreateOverlayAsset(
        string overlayPath,
        AnimationClip clip,
        AvatarMask armMask,
        float blendInTime,
        float blendOutTime,
        StringBuilder log)
    {
        Object existingOverlay = AssetDatabase.LoadAssetAtPath<Object>(overlayPath);
        Object templateOverlay = AssetDatabase.LoadAssetAtPath<Object>(SwingAssetPath) ?? existingOverlay;
        if (templateOverlay == null)
        {
            log.AppendLine("[AxeHoldBaker] PERINGATAN: template overlay tidak ditemukan; dilewati: " + overlayPath);
            return;
        }

        SerializedObject templateSo = new SerializedObject(templateOverlay);
        Object rig = templateSo.FindProperty("rigAsset").objectReferenceValue;

        if (existingOverlay == null)
        {
            ScriptableObject created = ScriptableObject.CreateInstance(templateOverlay.GetType());
            AssetDatabase.CreateAsset(created, overlayPath);
            existingOverlay = created;
        }

        SerializedObject so = new SerializedObject(existingOverlay);
        so.FindProperty("rigAsset").objectReferenceValue = rig;
        so.FindProperty("clip").objectReferenceValue = clip;
        so.FindProperty("mask").objectReferenceValue = armMask;
        so.FindProperty("isAdditive").boolValue = false;
        SerializedProperty blendProp = so.FindProperty("blendTime");
        if (blendProp != null)
        {
            blendProp.FindPropertyRelative("blendInTime").floatValue = blendInTime;
            blendProp.FindPropertyRelative("blendOutTime").floatValue = blendOutTime;
            blendProp.FindPropertyRelative("rateScale").floatValue = 1f;
        }
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(existingOverlay);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        log.AppendLine($"[AxeHoldBaker] diperbarui {overlayPath} (clip={clip.name}, mask={(armMask != null ? armMask.name : "NULL")})");
    }

    private static string GetRelativePath(Transform t, Transform root)
    {
        string path = t.name;
        Transform current = t.parent;
        while (current != null && current != root)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }
}
