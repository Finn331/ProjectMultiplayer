using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Membuat klip animasi JALAN untuk beruang Blink secara prosedural.
///
/// LATAR BELAKANG
/// Pack Blink tidak menyediakan klip walk untuk beruang — hanya Bear_RunForward /
/// Bear_RunBackward, yang ternyata gait BOUND (kaki kiri-kanan sefase, duty ~35%,
/// bodi naik-turun 0.28 m). Memakai klip itu untuk berjalan menghasilkan beruang
/// yang melompat-lompat, bukan berjalan. Pencocokan laju animasi tidak bisa
/// memperbaiki gait yang salah.
///
/// Klip ini membangun gait WALK quadruped yang benar:
///   - urutan 4-beat lateral: LH -> LF -> RH -> RF (offset fase 0 / .25 / .50 / .75)
///   - duty factor ~68% (mayoritas waktu minimal 2 kaki menapak)
///   - angkat kaki rendah, bodi naik-turun kecil (jalan, bukan lari)
///
/// Semua sendi kaki rig ini berputar pada sumbu Z lokal, jadi animasi cukup
/// menulis kurva localEulerAnglesRaw.z (x/y tetap di nilai istirahat).
///
/// Menu: Project Multiplayer > Generate Bear Walk Clip
/// </summary>
public static class BearWalkClipGenerator
{
    private const string PrefabPath =
        "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Prefabs/Bear_Polar.prefab";
    private const string OutPath =
        "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Animations/Bear_WalkGenerated.anim";
    private const string TurnLeftPath =
        "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Animations/Bear_WalkTurnLeft.anim";
    private const string TurnRightPath =
        "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Animations/Bear_WalkTurnRight.anim";
    private const string IdlePath =
        "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Animations/Bear_Idle.fbx";

    // --- belok ---
    // Pack ini TIDAK punya animasi belok sama sekali (18 state, tak satu pun turn/strafe).
    // Tanpa klip belok, hewan berbelok sambil memainkan jalan lurus sehingga telapaknya
    // menggeser menyamping — dan itu terlihat seperti animasinya tidak jalan.
    // Ciri gait berbelok: kaki di sisi DALAM belokan melangkah lebih pendek, sisi LUAR lebih
    // panjang, dan seluruh badan menyudut ke arah belokan.
    private const float InnerLegScale = 0.55f;  // sisi dalam belokan
    private const float OuterLegScale = 1.30f;  // sisi luar belokan
    private const float TurnYawDegrees = 14f;   // sudut badan terhadap arah gerak

    // --- gait ---
    private const float PhaseLH = 0.00f;
    private const float PhaseLF = 0.25f;
    private const float PhaseRH = 0.50f;
    private const float PhaseRF = 0.75f;
    private const float Duty = 0.68f;   // porsi siklus saat kaki menapak
    private const float Length = 1.0f;  // detik per siklus
    private const float Fps = 30f;

    // --- amplitudo sendi (derajat) ---
    // Amplitudo menentukan PANJANG LANGKAH, dan panjang langkah menentukan berapa cepat klip ini
    // "berjalan di tanah" (kecepatan tanah alami). Beruang berjalan 1.7 m/s; kalau langkah klip
    // terlalu pendek, klip harus dipacu >2x supaya cocok dan kaki tetap menggeser.
    private const float HindUpper = 30f;   // Hip: ayun depan-belakang (langkah belakang)
    private const float HindKnee = 26f;    // Knee: tekuk saat mengayun
    private const float HindAnkle = 14f;   // Ankle: jaga telapak tetap datar
    private const float HindToes = 18f;    // Toes: angkat ujung kaki

    private const float FrontUpper = 26f;  // Shoulder (langkah depan, disamakan dengan belakang)
    private const float FrontElbow = 20f;  // Elbow
    // Kompensasi siku mengikuti ayunan bahu: SUDAH DICOBA dan gagal (justru menaikkan
    // telapak depan 0.189 m), jadi dimatikan. Penanaman telapak dilakukan lewat FrontChestDrop.
    private const float FrontElbowCounter = 0f;
    // Menurunkan/menaikkan dada (Spine1) untuk menanam telapak depan. Ini tuas TERKUAT pada rig
    // ini: terukur Spine1 +20 derajat menaikkan telapak depan 0.437 m, -20 menurunkannya 0.298 m.
    // Setelah langkah depan diperpanjang (FrontUpper 26), telapak depan sudah menyentuh tanah
    // dengan sendirinya, jadi kompensasi ini tidak diperlukan lagi — nilai -11 sempat membuat
    // telapak depan tenggelam 0.198 m ke dalam tanah.
    private const float FrontChestDrop = 0f;
    private const float FrontWrist = 14f;  // Wrist
    private const float FrontFingers = 12f;

    // --- gerak bodi ---
    private const float BobAmp = 0.022f;    // naik-turun (meter)
    // Goyangan lateral root harus KECIL. Root yang bergeser ke samping mengangkat kaki depan di
    // satu sisi dan menurunkan yang lain, sehingga langkah kiri dan kanan jadi tidak sama —
    // terukur: telapak depan kiri terangkat 0.234 m sementara kanan 0.186 m.
    private const float SwayAmp = 0.007f;   // goyang kiri-kanan (meter)
    private const float SpineSway = 0.25f;  // derajat (goyangan tulang belakang)
    private const float HeadBob = 3.0f;     // derajat
    private const float TailSway = 6.0f;    // derajat

    [MenuItem("Project Multiplayer/Generate Bear Walk Clip")]
    public static void Generate()
    {
        GenerateOne(0f, OutPath);          // lurus
        GenerateOne(-1f, TurnLeftPath);    // belok kiri
        GenerateOne(1f, TurnRightPath);    // belok kanan
    }

    /// <summary>
    /// Membuat satu klip. <paramref name="turn"/> = -1 belok kiri, 0 lurus, +1 belok kanan.
    /// </summary>
    private static void GenerateOne(float turn, string outPath)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            Debug.LogError("[BearWalk] prefab tidak ditemukan: " + PrefabPath);
            return;
        }

        GameObject go = Object.Instantiate(prefab);
        try
        {
            Animator animator = go.GetComponentInChildren<Animator>(true);
            Transform root = animator != null ? animator.transform : go.transform;

            Transform hipL = Find(root, "Hip_L");
            Transform kneeL = Find(root, "Knee_L");
            Transform ankleL = Find(root, "Ankle_L");
            Transform toesL = Find(root, "Toes1_L");
            Transform hipR = Find(root, "Hip_R");
            Transform kneeR = Find(root, "Knee_R");
            Transform ankleR = Find(root, "Ankle_R");
            Transform toesR = Find(root, "Toes1_R");

            Transform shL = Find(root, "Shoulder_L");
            Transform elL = Find(root, "Elbow_L");
            Transform wrL = Find(root, "Wrist_L");
            Transform fgL = Find(root, "Fingers1_L");
            Transform shR = Find(root, "Shoulder_R");
            Transform elR = Find(root, "Elbow_R");
            Transform wrR = Find(root, "Wrist_R");
            Transform fgR = Find(root, "Fingers1_R");

            Transform spine1 = Find(root, "Spine1_M");
            Transform spine2 = Find(root, "Spine2_M");
            Transform neck = Find(root, "Neck_M");
            Transform head = Find(root, "Head_M");
            Transform tail0 = Find(root, "Tail0_M");
            Transform rootM = Find(root, "Root_M");

            var missing = new List<string>();
            var required = new Dictionary<string, Transform>
            {
                { "Hip_L", hipL }, { "Knee_L", kneeL }, { "Ankle_L", ankleL }, { "Toes1_L", toesL },
                { "Hip_R", hipR }, { "Knee_R", kneeR }, { "Ankle_R", ankleR }, { "Toes1_R", toesR },
                { "Shoulder_L", shL }, { "Elbow_L", elL }, { "Wrist_L", wrL }, { "Fingers1_L", fgL },
                { "Shoulder_R", shR }, { "Elbow_R", elR }, { "Wrist_R", wrR }, { "Fingers1_R", fgR },
                { "Spine1_M", spine1 }, { "Spine2_M", spine2 }, { "Neck_M", neck },
                { "Head_M", head }, { "Tail0_M", tail0 }, { "Root_M", rootM },
            };
            foreach (KeyValuePair<string, Transform> kv in required)
            {
                if (kv.Value == null) missing.Add(kv.Key);
            }
            if (missing.Count > 0)
            {
                Debug.LogError("[BearWalk] tulang tidak ditemukan: " + string.Join(", ", missing));
                return;
            }

            AnimationClip clip = new AnimationClip { frameRate = Fps, wrapMode = WrapMode.Loop };

            // Baseline pose — PENTING, jangan pakai bind pose prefab.
            // Bind pose pack ini adalah T-pose (pack bahkan menyertakan klip Bear_tpose 0.033 s).
            // Membangun siklus jalan di atas bind pose membuat kaki depan melayang ~0.26 m
            // sehingga beruang tampak berjalan dengan kaki depan terangkat.
            // Baseline diambil dari frame 0 klip Bear_Idle, yaitu pose berdiri yang sama
            // dengan yang dipakai state Idle — jadi transisi Idle -> Walk juga mulus.
            AnimationClip idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
            if (idle != null)
            {
                idle.SampleAnimation(go, 0f);
            }
            else
            {
                Debug.LogWarning("[BearWalk] Bear_Idle tidak ditemukan; memakai bind pose (kaki bisa melayang)");
            }

            // rotasi & posisi baseline tiap tulang, supaya kurva = baseline + delta.
            // Baseline disimpan sebagai KUATERNION langsung (bukan euler). Membangun ulang rotasi
            // dari euler (Quaternion.Euler(localEulerAngles)) tidak stabil di dekat gimbal dan
            // menghasilkan bias tetap pada satu sisi — terukur: bahu kanan meleset ~20 derajat
            // dari bahu kiri sehingga langkah kaki depan kiri jadi jauh lebih pendek.
            var curves = new Dictionary<string, AnimationCurve>();
            var rest = new Dictionary<string, Quaternion>();
            var restPos = new Dictionary<string, Vector3>();
            var paths = new Dictionary<string, string>();
            foreach (KeyValuePair<string, Transform> kv in required)
            {
                rest[kv.Key] = kv.Value.localRotation;
                restPos[kv.Key] = kv.Value.localPosition;
                paths[kv.Key] = PathOf(kv.Value, root);
            }

            // Postur: geser dada (lihat FrontChestDrop).
            rest["Spine1_M"] = rest["Spine1_M"] * Quaternion.Euler(0f, 0f, FrontChestDrop);

            int frames = Mathf.Max(4, Mathf.RoundToInt(Fps * Length));

            // Belok: kaki di sisi DALAM belokan melangkah lebih pendek, sisi LUAR lebih panjang.
            float legScaleL = turn < 0f ? InnerLegScale : (turn > 0f ? OuterLegScale : 1f);
            float legScaleR = turn > 0f ? InnerLegScale : (turn < 0f ? OuterLegScale : 1f);

            for (int f = 0; f <= frames; f++)
            {
                float p = (float)f / frames;          // fase 0..1 (frame terakhir = frame pertama)
                float time = p * Length;

                // --- kaki belakang ---
                // Tanda ditentukan dari PENGUKURAN, bukan tebakan. Untuk tiap sendi saya putar
                // +10 dan -10 derajat lalu lihat arah gerak telapak (lihat catatan di bawah).
                Add(curves, paths["Hip_L"], "z", rest["Hip_L"], time, Upper(p, PhaseLH, HindUpper * legScaleL));
                Add(curves, paths["Knee_L"], "z", rest["Knee_L"], time, Flex(p, PhaseLH, HindKnee * legScaleL));
                Add(curves, paths["Ankle_L"], "z", rest["Ankle_L"], time, -Flex(p, PhaseLH, HindAnkle * legScaleL));
                Add(curves, paths["Toes1_L"], "z", rest["Toes1_L"], time, -Flex(p, PhaseLH, HindToes * legScaleL));

                Add(curves, paths["Hip_R"], "z", rest["Hip_R"], time, Upper(p, PhaseRH, HindUpper * legScaleR));
                Add(curves, paths["Knee_R"], "z", rest["Knee_R"], time, Flex(p, PhaseRH, HindKnee * legScaleR));
                Add(curves, paths["Ankle_R"], "z", rest["Ankle_R"], time, -Flex(p, PhaseRH, HindAnkle * legScaleR));
                Add(curves, paths["Toes1_R"], "z", rest["Toes1_R"], time, -Flex(p, PhaseRH, HindToes * legScaleR));

                // --- kaki depan ---
                // Siku diberi dua komponen:
                //   1. -Flex  : menekuk saat mengayun, supaya telapak terangkat.
                //   2. -FrontElbowCounter * Upper : MEMANJANG saat bahu mengayun ke belakang.
                //      Ini yang menjaga telapak tetap menempel di tanah sepanjang fase menapak.
                //      Tanpa ini, telapak depan melayang ~0.14 m karena bahu yang mengayun ke
                //      belakang ikut mengangkat telapak (terukur: bahu -20 deg -> +0.11 m).
                Add(curves, paths["Shoulder_L"], "z", rest["Shoulder_L"], time, Upper(p, PhaseLF, FrontUpper * legScaleL));
                Add(curves, paths["Elbow_L"], "z", rest["Elbow_L"], time,
                    -Flex(p, PhaseLF, FrontElbow * legScaleL) - FrontElbowCounter * Upper(p, PhaseLF, FrontUpper * legScaleL));
                Add(curves, paths["Wrist_L"], "z", rest["Wrist_L"], time, -Flex(p, PhaseLF, FrontWrist * legScaleL));
                Add(curves, paths["Fingers1_L"], "z", rest["Fingers1_L"], time, -Flex(p, PhaseLF, FrontFingers * legScaleL));

                Add(curves, paths["Shoulder_R"], "z", rest["Shoulder_R"], time, Upper(p, PhaseRF, FrontUpper * legScaleR));
                Add(curves, paths["Elbow_R"], "z", rest["Elbow_R"], time,
                    -Flex(p, PhaseRF, FrontElbow * legScaleR) - FrontElbowCounter * Upper(p, PhaseRF, FrontUpper * legScaleR));
                Add(curves, paths["Wrist_R"], "z", rest["Wrist_R"], time, -Flex(p, PhaseRF, FrontWrist * legScaleR));
                Add(curves, paths["Fingers1_R"], "z", rest["Fingers1_R"], time, -Flex(p, PhaseRF, FrontFingers * legScaleR));

                // --- badan: goyang lateral 1x per siklus, naik-turun 2x per siklus ---
                float lateral = Mathf.Sin(2f * Mathf.PI * p);
                float vertical = Mathf.Sin(4f * Mathf.PI * p);
                Add(curves, paths["Spine1_M"], "z", rest["Spine1_M"], time, SpineSway * lateral);
                Add(curves, paths["Spine2_M"], "z", rest["Spine2_M"], time, SpineSway * 0.7f * lateral);
                Add(curves, paths["Neck_M"], "z", rest["Neck_M"], time, -HeadBob * 0.6f * vertical);
                Add(curves, paths["Head_M"], "z", rest["Head_M"], time, HeadBob * vertical);
                Add(curves, paths["Tail0_M"], "z", rest["Tail0_M"], time, TailSway * lateral);

                // Root_M: bob/sway harus dikonversi ke ruang lokal Root_M (rotasinya tidak identitas)
                Quaternion restRot = rest["Root_M"];
                Vector3 worldOffset = new Vector3(0f, BobAmp * vertical, 0f) + new Vector3(SwayAmp * lateral, 0f, 0f);
                Vector3 localOffset = Quaternion.Inverse(restRot) * worldOffset;
                // PENTING: kurva m_LocalPosition MENGGANTI posisi lokal, bukan menambahinya.
                // Tanpa menambahkan restPos, root berpindah ke ~0 dan SELURUH model tenggelam
                // 1.19 m ke bawah tanah (bug nyata yang pernah terjadi di sini).
                AddPos(curves, paths["Root_M"], time, restPos["Root_M"], localOffset);
            }

            // Lengkapi klip: tulang yang TIDAK dianimasikan tetap harus punya kurva.
            // Kalau tidak, Animator membiarkannya pada pose yang datang dari state sebelumnya
            // (di Editor: bind pose / T-pose), sehingga pose akhir jadi campuran dan kaki
            // depan melayang 0.2-0.5 m. Klip animasi harus mendefinisikan seluruh pose.
            var animatedPaths = new HashSet<string>();
            foreach (KeyValuePair<string, Transform> kv in required)
            {
                animatedPaths.Add(paths[kv.Key]);
            }

            int staticBones = 0;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root) continue;
                string p = PathOf(t, root);
                if (animatedPaths.Contains(p)) continue;
                Quaternion q = t.localRotation;
                // Belok: seluruh rangka (termasuk telapak) disudutkan ke arah belokan. Digabung
                // dengan gerak maju agent, hasilnya lintasan melengkung — bukan badan yang
                // berputar sementara telapak tetap lurus.
                if (t.name == "Armature")
                {
                    q = q * Quaternion.Euler(0f, turn * TurnYawDegrees, 0f);
                }
                AddKey(curves, p + "|m_LocalRotation.x", 0f, q.x);
                AddKey(curves, p + "|m_LocalRotation.y", 0f, q.y);
                AddKey(curves, p + "|m_LocalRotation.z", 0f, q.z);
                AddKey(curves, p + "|m_LocalRotation.w", 0f, q.w);
                // Klip bawaan pack ini juga menganimasikan POSISI tiap tulang, bukan hanya rotasi.
                // Tanpa kurva posisi, Animator hanya menerapkan sebagian klip (terukur: tulang
                // bergerak 0.048 m, padahal lewat SampleAnimation bergerak ~0.5 m).
                if (t.name != "Root_M")
                {
                    Vector3 lp = t.localPosition;
                    AddKey(curves, p + "|m_LocalPosition.x", 0f, lp.x);
                    AddKey(curves, p + "|m_LocalPosition.y", 0f, lp.y);
                    AddKey(curves, p + "|m_LocalPosition.z", 0f, lp.z);
                }
                staticBones++;
            }

            Debug.Log("[BearWalk] tulang dikunci pada pose Idle: " + staticBones + " (selain " + required.Count + " tulang beranimasi)");

            // frame terakhir = frame pertama supaya loop mulus
            foreach (KeyValuePair<string, AnimationCurve> kv in curves)
            {
                AnimationCurve c = kv.Value;
                if (c.length >= 2)
                {
                    Keyframe first = c.keys[0];
                    Keyframe last = c.keys[c.length - 1];
                    last.value = first.value;
                    c.MoveKey(c.length - 1, last);
                }
            }

            foreach (KeyValuePair<string, AnimationCurve> kv in curves)
            {
                string[] parts = kv.Key.Split('|');
                string path = parts[0];
                string prop = parts[1];
                EditorCurveBinding binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), prop);
                AnimationUtility.SetEditorCurve(clip, binding, kv.Value);
            }

            // --- laporan tanam telapak ---
            // Catatan: kompensasi KONSTAN pada siku TIDAK dipakai. Sempat dicoba dan gagal:
            // melipat siku ~35 derajat justru mengangkat telapak kembali (sensitivitas tidak
            // linear, sudah melewati titik lipat). Yang benar adalah siku memanjang mengikuti
            // ayunan bahu (lihat FrontElbowCounter). Blok ini hanya mengukur hasilnya.
            AnimationClip idleForPlant = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
            GameObject probe = Object.Instantiate(prefab);
            try
            {
                if (idleForPlant != null) idleForPlant.SampleAnimation(probe, 0f);
                Transform probePaw = Find(probe.transform, "Fingers1_L");
                Transform probeToe = Find(probe.transform, "Toes1_L");
                float idlePawY = probePaw != null ? probePaw.position.y : 0f;
                float idleToeY = probeToe != null ? probeToe.position.y : 0f;
                float minPaw = float.MaxValue, minToe = float.MaxValue;
                for (int s = 0; s < 60; s++)
                {
                    clip.SampleAnimation(probe, (float)s / 60 * clip.length);
                    if (probePaw != null) minPaw = Mathf.Min(minPaw, probePaw.position.y);
                    if (probeToe != null) minToe = Mathf.Min(minToe, probeToe.position.y);
                }
                Debug.Log(string.Format(
                    "[BearWalk] jarak telapak terendah ke garis tanah Idle — depan {0:+0.000;-0.000} m, belakang {1:+0.000;-0.000} m",
                    minPaw - idlePawY, minToe - idleToeY));
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }

            string dir = System.IO.Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
            {
                System.IO.Directory.CreateDirectory(dir);
            }

            // PENTING: jangan DeleteAsset + CreateAsset. Itu memberi GUID BARU sehingga referensi
            // controller ke klip ini terputus (state kehilangan motion dan beruang membeku lagi).
            // Tulis ulang isi klip yang sudah ada supaya GUID-nya tetap.
            AnimationClip target = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
            if (target != null)
            {
                target.ClearCurves();
            }
            else
            {
                target = clip;
                AssetDatabase.CreateAsset(target, outPath);
            }

            foreach (KeyValuePair<string, AnimationCurve> kv in curves)
            {
                string[] parts = kv.Key.Split('|');
                EditorCurveBinding b = EditorCurveBinding.FloatCurve(parts[0], typeof(Transform), parts[1]);
                AnimationUtility.SetEditorCurve(target, b, kv.Value);
            }

            target.frameRate = Fps;

            // WAJIB: klip harus LOOP. Tanpa ini klip main SEKALI lalu menahan frame terakhir —
            // beruang berjalan ~1 detik lalu membeku di tengah langkah. Saat wandering/muter,
            // siklus itu cepat habis sehingga animasinya tampak tidak jalan sama sekali.
            // Klip FBX bawaan pack ini semuanya loop; klip buatan kita harus disetel eksplisit,
            // dan yang menentukan adalah AnimationClipSettings.loopTime, bukan hanya wrapMode.
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(target);
            settings.loopTime = true;
            settings.loopBlend = false;
            settings.cycleOffset = 0f;
            settings.stopTime = Length;
            AnimationUtility.SetAnimationClipSettings(target, settings);
            target.wrapMode = WrapMode.Loop;
            EditorUtility.SetDirty(target);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(string.Format(
                "[BearWalk] klip dibuat: {0} | turn={1} | {2} frame @ {3}fps | duty {4:P0} | {5} kurva",
                outPath, turn, frames, Fps, Duty, curves.Count));
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }

    // ------------------------------------------------------------------ gait

    /// <summary>
    /// Sendi atas (hip/shoulder): telapak paling DEPAN saat kontak (awal menapak) dan paling
    /// BELAKANG saat lepas tanah, jadi selama menapak telapak bergerak MUNDUR terhadap badan.
    /// Itulah yang membuat beruang terbaca berjalan MAJU, bukan mundur.
    ///
    /// Tanda: pada rig ini rotasi Z positif mengayun telapak ke BELAKANG (terukur: keempat
    /// telapak bergerak maju 0.26-0.56 m selama menapak pada versi sebelumnya), jadi sapuan
    /// menapak harus berjalan dari -amplitude (depan) menuju +amplitude (belakang).
    /// </summary>
    private static float Upper(float p, float phase, float amplitude)
    {
        float t = Mathf.Repeat(p + phase, 1f);
        if (t < Duty)
        {
            float s = t / Duty;
            return amplitude * (2f * s - 1f); // -A (depan) -> +A (belakang)
        }

        float u = (t - Duty) / (1f - Duty);
        float e = u * u * (3f - 2f * u); // smoothstep
        return amplitude * (1f - 2f * e); // +A (belakang) -> -A (depan)
    }

    /// <summary>Sendi bawah (knee/elbow): lurus saat menapak, tekuk saat mengayun.</summary>
    private static float Flex(float p, float phase, float amplitude)
    {
        float t = Mathf.Repeat(p + phase, 1f);
        if (t < Duty)
        {
            return 0f;
        }

        float u = (t - Duty) / (1f - Duty);
        return amplitude * Mathf.Sin(Mathf.PI * u);
    }

    // ------------------------------------------------------------------ util

    private static void Add(
        Dictionary<string, AnimationCurve> curves,
        string path, string axis, Quaternion restRotation, float time, float delta)
    {
        // Animasi ditulis sebagai KUATERNION (m_LocalRotation.x/y/z/w), sama seperti klip FBX
        // bawaan pack ini. Ini bukan pilihan gaya: kurva `localEulerAnglesRaw` TIDAK diterapkan
        // oleh Animator pada rig ini. Gejalanya halus dan menipu — state benar, normalizedTime
        // maju terus, tapi tulang tidak bergerak sama sekali (delta 0.000 m), sementara
        // AnimationClip.SampleAnimation tetap bekerja. Menyamakan properti dengan klip bawaan
        // adalah cara memastikannya.
        Quaternion target = restRotation * Quaternion.Euler(0f, 0f, delta);
        AddKey(curves, path + "|m_LocalRotation.x", time, target.x);
        AddKey(curves, path + "|m_LocalRotation.y", time, target.y);
        AddKey(curves, path + "|m_LocalRotation.z", time, target.z);
        AddKey(curves, path + "|m_LocalRotation.w", time, target.w);
    }

    private static void AddPos(
        Dictionary<string, AnimationCurve> curves, string path, float time, Vector3 restPos, Vector3 localOffset)
    {
        AddKey(curves, path + "|m_LocalPosition.x", time, restPos.x + localOffset.x);
        AddKey(curves, path + "|m_LocalPosition.y", time, restPos.y + localOffset.y);
        AddKey(curves, path + "|m_LocalPosition.z", time, restPos.z + localOffset.z);
    }

    private static void AddKey(Dictionary<string, AnimationCurve> curves, string key, float time, float value)
    {
        AnimationCurve curve;
        if (!curves.TryGetValue(key, out curve))
        {
            curve = new AnimationCurve();
            curves[key] = curve;
        }
        curve.AddKey(time, value);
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

    private static string PathOf(Transform bone, Transform root)
    {
        string path = bone.name;
        Transform current = bone.parent;
        while (current != null && current != root)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }
        return path;
    }
}
