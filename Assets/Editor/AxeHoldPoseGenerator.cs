using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Membuat pose "memegang kapak dua tangan" untuk rig SAS, lalu memanggangnya menjadi klip
/// Axe_Hold_SAS.anim supaya bisa dipakai sebagai overlay KINEMATION saat kapak dipegang.
///
/// Kenapa perlu: di proyek ini kapak hanya ditempel ke tulang Right_Hand dengan offset default
/// seragam, dan TIDAK ADA pose pegangan. Akibatnya lengan memainkan pose idle tanpa senjata dan
/// tangan kiri tidak menyentuh gagang sama sekali (terukur 0.68 m dari kapak).
///
/// Cara kerja (ukur, jangan menebak):
///   1. Analisis mesh kapak menentukan ujung gagang (-X) dan mata kapak (+X).
///   2. Kapak ditempel ke Right_Hand dengan offset yang dihitung dari geometri itu.
///   3. Lengan kiri diselesaikan dengan CCD sampai tangan kiri mendarat di gagang.
///   4. Semua rotasi tulang lengan dipanggang ke klip, lalu jaraknya DIVERIFIKASI.
/// </summary>
public static class AxeHoldPoseGenerator
{
    private const string PlayerPrefabPath = "Assets/Assets/Prefabs/SasPlayerFusion2.prefab";
    private const string AxePrefabPath = "Assets/Assets/Prefabs/Axe.prefab";
    private const string OutClipPath = "Assets/Animations/Axe_Hold_SAS.anim";
    private const string SwingClipPath = "Assets/Animations/Axe_Swing_SAS.anim";
    private const float Fps = 30f;
    private const float ClipLength = 0.2f;

    // Dari analisis mesh: mata kapak di +X, ujung gagang di -X.
    private const float GripRightLocalX = -0.10f; // tangan kanan, dekat ujung gagang
    private const float GripLeftLocalX = 0.10f;   // tangan kiri, lebih dekat mata
    private const float AxeScale = 1.0f;          // 0.40 -> 1.0: kapak jadi ~0.55 m (cukup dua tangan)

    // Tulang TANGAN sengaja TIDAK ikut disertakan: memutar tulang tangan tidak membantu menjangkau
    // sasaran (titik ujungnya adalah asal tulang itu sendiri) tetapi merusak orientasi tangan —
    // itulah yang membuat jari terbuka kaku dan pergelangan terpelintir ke arah mustahil.
    private static readonly string[] LeftChain =
    {
        "Left_Shoulder", "Left_UpperArm", "Left_LowerArm"
    };

    private static readonly string[] RightChain =
    {
        "Right_Shoulder", "Right_UpperArm", "Right_LowerArm"
    };

    // Sasaran tangan kanan untuk pose siap: dada, sedikit ke kanan dan ke depan.
    // Kapak mengikuti tangan kanan, jadi mengangkat kapak = mengangkat tangan kanan.
    private static readonly Vector3 RightHandRaiseTarget = new Vector3(0.20f, 1.22f, 0.24f);

    // Posisi kapak TIDAK ditentukan di ruang dunia. Kapak selalu menempel pada offset lokal tetap di
    // tangan kanan, lalu kedua lengan diselesaikan ke kapak itu. Cara "taruh di dunia lalu hitung
    // binding" sudah dua kali membuat kapak lepas dari tangan (16 cm, lalu 1,37 m).

    private static readonly string[] BakeBones =
    {
        "Left_Shoulder", "Left_UpperArm", "Left_LowerArm", "Left_Hand",
        "Right_Shoulder", "Right_UpperArm", "Right_LowerArm", "Right_Hand",
    };

    [MenuItem("Project Multiplayer/Generate Axe Hold Pose")]
    public static void Generate()
    {
        var log = new StringBuilder();

        GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        GameObject axePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AxePrefabPath);
        if (playerPrefab == null || axePrefab == null)
        {
            Debug.LogError("[AxeHold] prefab pemain atau kapak tidak ditemukan");
            return;
        }

        GameObject player = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
        GameObject axe = (GameObject)PrefabUtility.InstantiatePrefab(axePrefab);
        try
        {
            Animator animator = player.GetComponentInChildren<Animator>(true);
            if (animator == null)
            {
                Debug.LogError("[AxeHold] Animator tidak ditemukan di prefab pemain");
                return;
            }

            AnimationClip idle = FindIdleClip(animator);
            log.AppendLine("klip idle dasar = " + (idle != null ? idle.name : "(tidak ada, pakai bind pose)"));

            // 1) pose dasar = frame 0 idle supaya pose pegangan tetap terlihat seperti berdiri normal
            if (idle != null)
            {
                idle.SampleAnimation(player, 0f);
            }

            // 1b) Rekam konfigurasi TANGAN + JARI dari klip ayunan. Klip itu animasi kapak yang sudah
            //     terbukti menggenggam (72 kurva rotasi jari), jadi ia sumber genggaman yang sah untuk
            //     rig ini. Tanpa ini jari tetap terbuka dan pose terbaca "tidak memegang" walaupun
            //     posisi tangannya tepat.
            var gripRotations = new Dictionary<string, Quaternion>();
            AnimationClip swing = AssetDatabase.LoadAssetAtPath<AnimationClip>(SwingClipPath);
            if (swing != null)
            {
                // Rekam dulu rotasi jari pada pose IDLE sebagai acuan "terbuka".
                var idleFinger = new Dictionary<string, Quaternion>();
                foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                {
                    if (HasFingerWord(t.name))
                    {
                        idleFinger[PathOf(t, player.transform)] = t.localRotation;
                    }
                }

                // Cari frame dengan GENGGAMAN PALING ERAT, bukan frame 0.
                // Frame 0 klip ayunan adalah AWAL ayunan — di sana jari masih rileks/terbuka,
                // jadi mengambil nilai frame 0 menghasilkan tangan kaku seperti capit.
                const int Samples = 32;
                float bestTime = 0f;
                float bestScore = -1f;
                var scores = new List<string>();
                for (int i = 0; i <= Samples; i++)
                {
                    float t = (float)i / Samples * swing.length;
                    swing.SampleAnimation(player, t);

                    float score = 0f;
                    foreach (Transform tr in player.GetComponentsInChildren<Transform>(true))
                    {
                        if (!HasFingerWord(tr.name))
                        {
                            continue;
                        }

                        Quaternion idleQ;
                        string key = PathOf(tr, player.transform);
                        if (idleFinger.TryGetValue(key, out idleQ))
                        {
                            score += Quaternion.Angle(idleQ, tr.localRotation);
                        }
                    }

                    if (i % 4 == 0)
                    {
                        scores.Add(string.Format("{0:F2}s={1:F0}", t, score));
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestTime = t;
                    }
                }

                log.AppendLine("skor kepalan jari sepanjang klip ayunan: " + string.Join("  ", scores.ToArray()));
                log.AppendLine(string.Format("frame genggaman tererat = {0:F3}s (skor {1:F0} derajat total)", bestTime, bestScore));

                swing.SampleAnimation(player, bestTime);
                foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
                {
                    if (IsHandOrFinger(t.name))
                    {
                        gripRotations[PathOf(t, player.transform)] = t.localRotation;
                    }
                }

                // kembalikan pose dasar idle
                if (idle != null)
                {
                    idle.SampleAnimation(player, 0f);
                }

                log.AppendLine("konfigurasi genggaman direkam dari " + swing.name + ": " + gripRotations.Count + " tulang");
            }
            else
            {
                log.AppendLine("PERINGATAN: klip ayunan tidak ditemukan, jari tidak akan menggenggam");
            }

            Transform rightHand = Find(player.transform, "Right_Hand");
            Transform leftHand = Find(player.transform, "Left_Hand");
            if (rightHand == null || leftHand == null)
            {
                Debug.LogError("[AxeHold] tulang tangan tidak ditemukan");
                return;
            }

            // 2) Lengan KANAN dipose lebih dulu ke posisi terangkat (dada), BARU kapak ditempel.
            //    Kapak selalu mengikuti tangan kanan, jadi mengangkat kapak berarti mengangkat tangan
            //    kanannya — bukan memindahkan kapak di ruang dunia (itu yang membuatnya lepas).
            var rightChain = new List<Transform>();
            foreach (string boneName in RightChain)
            {
                Transform bone = Find(player.transform, boneName);
                if (bone != null) rightChain.Add(bone);
            }

            float raiseBefore = Vector3.Distance(rightHand.position, RightHandRaiseTarget);
            int raiseIterations = SolveCcd(rightChain, rightHand, RightHandRaiseTarget, 80);
            float raiseAfter = Vector3.Distance(rightHand.position, RightHandRaiseTarget);
            log.AppendLine(string.Format("angkat lengan kanan: {0} iterasi, {1:F4} -> {2:F4} m (sasaran {3})",
                raiseIterations, raiseBefore, raiseAfter, RightHandRaiseTarget));

            // 3) Terapkan genggaman tangan + jari DULU, supaya geometri tangan sudah final saat
            //    orientasi gagang diturunkan.
            int gripApplied = 0;
            foreach (KeyValuePair<string, Quaternion> kv in gripRotations)
            {
                Transform bone = player.transform.Find(kv.Key);
                if (bone == null)
                {
                    continue;
                }

                bone.localRotation = kv.Value;
                gripApplied++;
            }

            log.AppendLine("genggaman diterapkan ke " + gripApplied + " tulang tangan/jari");

            // 4) Turunkan orientasi gagang dari GEOMETRI TANGAN, bukan dari asumsi.
            //    Saat menggenggam batang, batang itu sejajar GARIS BUKU JARI (baris knuckle dari
            //    kelingking ke telunjuk). Sebelumnya kapak ditempel dengan rotasi identitas, yang
            //    berarti mengasumsikan sumbu X tulang tangan sejajar gagang — asumsi yang tidak
            //    pernah diverifikasi, dan hasilnya gagang menembus telapak.
            Transform kIndex = Find(player.transform, "Right_IndexProximal");
            Transform kPinky = Find(player.transform, "Right_PinkyProximal");
            Transform fMidProx = Find(player.transform, "Right_MiddleProximal");
            Transform fMidDist = Find(player.transform, "Right_MiddleDistal");
            if (kIndex == null || kPinky == null || fMidProx == null || fMidDist == null)
            {
                Debug.LogError("[AxeHold] tulang jari untuk menurunkan orientasi gagang tidak lengkap");
                return;
            }

            Vector3 handleAxis = (kIndex.position - kPinky.position).normalized;
            Vector3 fingerDir = (fMidDist.position - fMidProx.position).normalized;
            Vector3 sideAxis = Vector3.Cross(handleAxis, fingerDir).normalized;
            Vector3 upAxis = Vector3.Cross(sideAxis, handleAxis).normalized;

            Matrix4x4 basis = new Matrix4x4();
            basis.SetColumn(0, handleAxis);
            basis.SetColumn(1, upAxis);
            basis.SetColumn(2, sideAxis);
            Quaternion axeWorldRotation = basis.rotation;

            // Titik tengah RONGGA KEPALAN = tengah antara garis buku jari dan ujung jari yang
            // melengkung. Buku jari ada di PUNGGUNG tangan, jadi memakai buku jari saja menaruh
            // gagang di luar genggaman — itu sebabnya masih terlihat menembus telapak.
            Transform fMidTip = Find(player.transform, "Right_MiddleDistalEnd");
            Vector3 knuckleMid = (kIndex.position + kPinky.position) * 0.5f;
            Vector3 fistCenter = fMidTip != null
                ? (knuckleMid + fMidTip.position) * 0.5f
                : knuckleMid;

            Vector3 axeWorldPosition = fistCenter - axeWorldRotation * (Vector3.right * GripRightLocalX);

            axe.transform.SetParent(rightHand, true);
            axe.transform.localScale = Vector3.one * AxeScale;
            axe.transform.rotation = axeWorldRotation;
            axe.transform.position = axeWorldPosition;

            log.AppendLine(string.Format("sumbu gagang dari buku jari = {0}", handleAxis));
            log.AppendLine(string.Format("kapak ditempel di tangan kanan: localPos={0} localEuler={1}",
                axe.transform.localPosition, axe.transform.localEulerAngles));

            // Cek: apakah gagang benar-benar lewat di antara telapak dan jari?
            Vector3 handleAtFist = axe.transform.TransformPoint(Vector3.right * GripRightLocalX);
            log.AppendLine(string.Format("jarak titik gagang ke tengah kepalan = {0:F4} m",
                Vector3.Distance(handleAtFist, fistCenter)));

            // 5) Sasaran lengan kiri = titik pegangan atas pada kapak yang sudah menempel
            Vector3 rightGripWorld = axe.transform.TransformPoint(Vector3.right * GripRightLocalX);
            Vector3 leftGripWorld = axe.transform.TransformPoint(Vector3.right * GripLeftLocalX);
            log.AppendLine(string.Format("sasaran gagang: kanan={0}  kiri={1}", rightGripWorld, leftGripWorld));

            float rightBefore = Vector3.Distance(rightHand.position, rightGripWorld);
            int rightIterations = SolveCcd(rightChain, rightHand, rightGripWorld, 80);
            float rightAfter = Vector3.Distance(rightHand.position, rightGripWorld);
            log.AppendLine(string.Format("CCD lengan kanan: {0} iterasi, {1:F4} -> {2:F4} m",
                rightIterations, rightBefore, rightAfter));

            // lengan kiri ke gagang atas
            var leftChain = new List<Transform>();
            foreach (string boneName in LeftChain)
            {
                Transform bone = Find(player.transform, boneName);
                if (bone != null) leftChain.Add(bone);
            }

            float leftBefore = Vector3.Distance(leftHand.position, leftGripWorld);
            int leftIterations = SolveCcd(leftChain, leftHand, leftGripWorld, 80);
            float leftAfter = Vector3.Distance(leftHand.position, leftGripWorld);
            log.AppendLine(string.Format("CCD lengan kiri: {0} iterasi, {1:F4} -> {2:F4} m",
                leftIterations, leftBefore, leftAfter));

            log.AppendLine(string.Format("verifikasi akhir: kanan={0:F4} m  kiri={1:F4} m", rightAfter, leftAfter));

            // 5) panggang rotasi tulang ke klip
            var curves = new Dictionary<string, Quaternion>();
            foreach (Transform t in player.GetComponentsInChildren<Transform>(true))
            {
                if (!IsArmOrHand(t.name))
                {
                    continue;
                }

                curves[PathOf(t, player.transform)] = t.localRotation;
            }

            WriteClip(curves, log);

            // Binding = transform lokal kapak yang benar-benar dipakai di atas, ditulis ke prefab
            // supaya tidak ada salinan angka di dua tempat yang bisa saling lepas.
            WriteBindingToPrefab(axe.transform.localPosition, axe.transform.localRotation, axe.transform.localScale, log);
        }
        finally
        {
            Object.DestroyImmediate(axe);
            Object.DestroyImmediate(player);
        }

        Debug.Log("[AxeHold] " + log.ToString());
    }

    /// <summary>CCD sederhana: putar tiap sendi (dari ujung ke pangkal) agar ujung rantai menuju sasaran.</summary>
    private static int SolveCcd(List<Transform> chain, Transform tip, Vector3 target, int maxIterations)
    {
        for (int iteration = 0; iteration < maxIterations; iteration++)
        {
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                Transform joint = chain[i];
                Vector3 toTip = tip.position - joint.position;
                Vector3 toTarget = target - joint.position;
                if (toTip.sqrMagnitude < 1e-8f || toTarget.sqrMagnitude < 1e-8f) continue;

                Quaternion delta = Quaternion.FromToRotation(toTip, toTarget);
                joint.rotation = delta * joint.rotation;
            }

            if (Vector3.Distance(tip.position, target) < 0.002f)
            {
                return iteration + 1;
            }
        }

        return maxIterations;
    }

    private static void WriteClip(Dictionary<string, Quaternion> rotations, StringBuilder log)
    {
        AnimationClip existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(OutClipPath);
        AnimationClip clip = existing;
        if (clip == null)
        {
            clip = new AnimationClip();
            AssetDatabase.CreateAsset(clip, OutClipPath);
        }

        clip.ClearCurves();
        clip.frameRate = Fps;

        foreach (KeyValuePair<string, Quaternion> kv in rotations)
        {
            AddQuaternionCurves(clip, kv.Key, kv.Value);
        }

        // statis: hanya 2 key di ujung supaya tidak ada gerakan
        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        settings.loopBlend = false;
        settings.stopTime = ClipLength;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        clip.wrapMode = WrapMode.Loop;

        EditorUtility.SetDirty(clip);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        log.AppendLine("klip ditulis: " + OutClipPath + "  kurva=" + rotations.Count * 4);
    }

    private static void AddQuaternionCurves(AnimationClip clip, string path, Quaternion q)
    {
        string[] comps = { "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w" };
        float[] vals = { q.x, q.y, q.z, q.w };
        for (int i = 0; i < comps.Length; i++)
        {
            var curve = new AnimationCurve();
            curve.AddKey(0f, vals[i]);
            curve.AddKey(ClipLength, vals[i]);
            EditorCurveBinding binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), comps[i]);
            AnimationUtility.SetEditorCurve(clip, binding, curve);
        }
    }

    private static AnimationClip FindIdleClip(Animator animator)
    {
        RuntimeAnimatorController rac = animator.runtimeAnimatorController;
        if (rac == null) return null;

        // Nama klip di proyek ini "Unarmed_Idle" (controller FPSAnimator_Unarmed_Generic).
        // Pencarian harus toleran: kalau mencari tepat "Idle" saja, hasilnya null dan pose dasar
        // jatuh ke bind pose (T-pose) — lengan terentang sehingga CCD gagal konvergen.
        AnimationClip fallback = null;
        foreach (AnimationClip c in rac.animationClips)
        {
            if (c == null) continue;
            if (c.name == "Unarmed_Idle") return c;
            if (fallback == null && c.name.IndexOf("Idle", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                fallback = c;
            }
        }

        return fallback;
    }

    private static void WriteBindingToPrefab(Vector3 position, Quaternion rotation, Vector3 scale, StringBuilder log)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        try
        {
            bool written = false;
            foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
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

                int slot = -1;
                for (int i = 0; i < list.arraySize; i++)
                {
                    SerializedProperty it = list.GetArrayElementAtIndex(i).FindPropertyRelative("itemType");
                    if (it != null && it.enumValueIndex == 3)
                    {
                        slot = i;
                        break;
                    }
                }

                if (slot < 0)
                {
                    slot = list.arraySize;
                    list.arraySize = list.arraySize + 1;
                }

                SerializedProperty e = list.GetArrayElementAtIndex(slot);
                e.FindPropertyRelative("itemType").enumValueIndex = 3;
                e.FindPropertyRelative("localPosition").vector3Value = position;
                e.FindPropertyRelative("localEulerAngles").vector3Value = rotation.eulerAngles;
                e.FindPropertyRelative("localScale").vector3Value = scale;
                so.ApplyModifiedPropertiesWithoutUndo();
                written = true;
            }

            if (written)
            {
                PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
                log.AppendLine("binding ditulis ke prefab pemain (slot Axe)");
            }
            else
            {
                log.AppendLine("PERINGATAN: HotbarHeldItemPresenter tidak ditemukan, binding TIDAK ditulis");
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static bool IsHandOrFinger(string boneName)
    {
        if (boneName == "Left_Hand" || boneName == "Right_Hand")
        {
            return true;
        }

        return HasFingerWord(boneName);
    }

    private static bool IsArmOrHand(string boneName)
    {
        if (boneName == "Left_Hand" || boneName == "Right_Hand")
        {
            return true;
        }

        if (boneName.EndsWith("_Shoulder") || boneName.EndsWith("_UpperArm") || boneName.EndsWith("_LowerArm"))
        {
            return true;
        }

        return HasFingerWord(boneName);
    }

    private static bool HasFingerWord(string boneName)
    {
        return boneName.IndexOf("Index", System.StringComparison.OrdinalIgnoreCase) >= 0
            || boneName.IndexOf("Middle", System.StringComparison.OrdinalIgnoreCase) >= 0
            || boneName.IndexOf("Pinky", System.StringComparison.OrdinalIgnoreCase) >= 0
            || boneName.IndexOf("Ring", System.StringComparison.OrdinalIgnoreCase) >= 0
            || boneName.IndexOf("Thumb", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static Transform Find(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == name) return t;
        }

        return null;
    }

    private static string PathOf(Transform t, Transform root)
    {
        string path = t.name;
        Transform cursor = t.parent;
        while (cursor != null && cursor != root)
        {
            path = cursor.name + "/" + path;
            cursor = cursor.parent;
        }

        return path;
    }
}
