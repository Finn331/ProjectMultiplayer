using UnityEditor;
using UnityEngine;

/// <summary>
/// Self-test untuk WildlifeAnimatorDriver (editor only).
/// Menu: Project Multiplayer > Run Wildlife Animator Self Test.
///
/// Memverifikasi bahwa hewan wildlife benar-benar mendapat model + animasi:
/// prefab ArcticAnimal terikat ke model Bear untuk species PolarBear, nama parameter
/// Animator cocok dengan pack Blink, dan binding/rebind tidak meninggalkan sisa objek.
/// </summary>
public static class WildlifeAnimatorDriverSelfTest
{
    private const string AnimalPrefabPath = "Assets/Resources/Wildlife/ArcticAnimal.prefab";
    private const string BearPrefabPath = "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Prefabs/Bear_Polar.prefab";

    [MenuItem("Project Multiplayer/Run Wildlife Animator Self Test")]
    public static void Run()
    {
        int pass = 0, fail = 0;
        void Check(bool cond, string name)
        {
            if (cond) { pass++; Debug.Log($"[WildlifeAnimTest] PASS {name}"); }
            else { fail++; Debug.LogError($"[WildlifeAnimTest] FAIL {name}"); }
        }

        // --- 1. prefab hewan ---
        GameObject animalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AnimalPrefabPath);
        Check(animalPrefab != null, "ArcticAnimal.prefab loadable");
        if (animalPrefab == null)
        {
            Debug.Log($"[WildlifeAnimTest] RESULT: {pass} pass / {fail} fail");
            return;
        }

        Check(animalPrefab.GetComponent<AnimalAI>() != null, "AnimalAI ada di prefab");
        WildlifeAnimatorDriver driver = animalPrefab.GetComponent<WildlifeAnimatorDriver>();
        Check(driver != null, "WildlifeAnimatorDriver ada di prefab");
        if (driver == null)
        {
            Debug.Log($"[WildlifeAnimTest] RESULT: {pass} pass / {fail} fail");
            return;
        }

        // --- 2. tabel species -> model ---
        SerializedObject so = new SerializedObject(driver);
        Transform visualRoot = so.FindProperty("visualRoot").objectReferenceValue as Transform;
        Check(visualRoot != null && visualRoot.name == "Visual", "visualRoot menunjuk ke 'Visual'");

        SerializedProperty visuals = so.FindProperty("visuals");
        Check(visuals != null && visuals.arraySize >= 1, $"tabel visuals terisi ({visuals?.arraySize ?? 0} entri)");

        SerializedProperty polarEntry = null;
        if (visuals != null)
        {
            for (int i = 0; i < visuals.arraySize; i++)
            {
                SerializedProperty candidate = visuals.GetArrayElementAtIndex(i);
                if (candidate.FindPropertyRelative("speciesName").stringValue == "PolarBear")
                {
                    polarEntry = candidate;
                    break;
                }
            }
        }

        Check(polarEntry != null, "entri species 'PolarBear' ada");
        if (polarEntry == null)
        {
            Debug.Log($"[WildlifeAnimTest] RESULT: {pass} pass / {fail} fail");
            return;
        }

        var polarPrefab = polarEntry.FindPropertyRelative("visualPrefab").objectReferenceValue as GameObject;
        Check(polarPrefab != null && polarPrefab.name == "Bear_Polar", "PolarBear -> model Bear_Polar");

        // --- 3. parameter animator harus cocok dengan controller ---
        GameObject bearPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BearPrefabPath);
        Animator bearAnimator = bearPrefab != null ? bearPrefab.GetComponentInChildren<Animator>(true) : null;
        Check(bearAnimator != null, "Bear_Polar punya Animator");
        Check(bearAnimator != null && bearAnimator.runtimeAnimatorController != null,
              "Animator Bear_Polar punya controller");

        if (bearAnimator != null && bearAnimator.runtimeAnimatorController != null)
        {
            var names = new System.Collections.Generic.HashSet<string>();
            foreach (var p in bearAnimator.parameters) names.Add(p.name);

            var required = new System.Collections.Generic.List<string>
            {
                polarEntry.FindPropertyRelative("idleParam").stringValue,
                polarEntry.FindPropertyRelative("walkParam").stringValue,
                polarEntry.FindPropertyRelative("runParam").stringValue,
                polarEntry.FindPropertyRelative("deathParam").stringValue,
            };

            SerializedProperty attackTriggers = polarEntry.FindPropertyRelative("attackTriggers");
            Check(attackTriggers != null && attackTriggers.arraySize >= 1,
                  $"daftar trigger serang terisi ({attackTriggers?.arraySize ?? 0})");
            for (int i = 0; attackTriggers != null && i < attackTriggers.arraySize; i++)
            {
                required.Add(attackTriggers.GetArrayElementAtIndex(i).stringValue);
            }

            foreach (string requiredName in required)
            {
                Check(!string.IsNullOrEmpty(requiredName) && names.Contains(requiredName),
                      $"parameter Animator '{requiredName}' ada di controller");
            }

            // --- 3b. tiap trigger serang harus benar-benar memindahkan Animator ke state-nya ---
            // Menggantikan uji in-game: membuktikan klip serang yang dipakai driver ada dan
            // bisa diputar, tanpa perlu sesi Fusion.
            if (attackTriggers != null)
            {
                GameObject attackProbe = (GameObject)PrefabUtility.InstantiatePrefab(bearPrefab);
                try
                {
                    Animator probeAnimator = attackProbe.GetComponentInChildren<Animator>(true);
                    if (probeAnimator != null)
                    {
                        probeAnimator.applyRootMotion = false;
                        probeAnimator.enabled = true;

                        for (int i = 0; i < attackTriggers.arraySize; i++)
                        {
                            string trigger = attackTriggers.GetArrayElementAtIndex(i).stringValue;
                            if (string.IsNullOrEmpty(trigger))
                            {
                                continue;
                            }

                            foreach (AnimatorControllerParameter parameter in probeAnimator.parameters)
                            {
                                if (parameter.type == AnimatorControllerParameterType.Bool)
                                {
                                    probeAnimator.SetBool(parameter.name, false);
                                }
                            }

                            probeAnimator.SetTrigger(trigger);

                            bool reached = false;
                            for (int step = 0; step < 60; step++)
                            {
                                probeAnimator.Update(0.05f);
                                if (probeAnimator.GetCurrentAnimatorStateInfo(0).IsName(trigger))
                                {
                                    reached = true;
                                    break;
                                }
                            }

                            Check(reached, $"trigger serang '{trigger}' memindahkan Animator ke state '{trigger}'");
                        }
                    }
                    else
                    {
                        Check(false, "Animator untuk uji serang tersedia");
                    }
                }
                finally
                {
                    Object.DestroyImmediate(attackProbe);
                }
            }
        }

        // --- 4. binding runtime ---
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(animalPrefab);
        try
        {
            Transform visual = instance.transform.Find("Visual");
            Check(visual != null, "'Visual' ada di instance");
            if (visual == null)
            {
                Debug.Log($"[WildlifeAnimTest] RESULT: {pass} pass / {fail} fail");
                return;
            }

            int placeholderCount = visual.childCount;
            Check(placeholderCount >= 1, $"placeholder prosedural ada ({placeholderCount})");

            WildlifeAnimatorDriver instanceDriver = instance.GetComponent<WildlifeAnimatorDriver>();
            Check(instanceDriver != null, "driver ada di instance");
            instanceDriver.BindSpecies("PolarBear");

            Transform model = visual.Find("Model_PolarBear");
            Check(model != null, "bind 'PolarBear' -> Model_PolarBear ter-instance");

            bool placeholdersHidden = true;
            for (int i = 0; i < visual.childCount; i++)
            {
                Transform child = visual.GetChild(i);
                if (child != model && child.gameObject.activeSelf)
                {
                    placeholdersHidden = false;
                }
            }
            Check(placeholdersHidden, "placeholder disembunyikan saat model dipakai");

            if (model != null)
            {
                Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
                Check(renderers.Length > 0, $"model punya Renderer ({renderers.Length})");

                if (renderers.Length > 0)
                {
                    Bounds bounds = renderers[0].bounds;
                    for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);

                    Check(Mathf.Abs(bounds.size.y - 1.6f) < 0.05f,
                          $"tinggi model ~1.6 m (terukur {bounds.size.y:F3})");
                    Check(Mathf.Abs(bounds.min.y) < 0.05f,
                          $"kaki model di y~0 (terukur {bounds.min.y:F3})");
                }

                int enabledColliders = 0;
                foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
                {
                    if (collider.enabled) enabledColliders++;
                }
                Check(enabledColliders == 0, $"collider model dimatikan ({enabledColliders} aktif)");

                Animator animator = model.GetComponentInChildren<Animator>(true);
                Check(animator != null && animator.enabled, "Animator model aktif");
                Check(animator != null && !animator.applyRootMotion, "root motion dimatikan");

                if (animator != null)
                {
                    for (int i = 0; i < 20; i++) animator.Update(0.05f);
                    Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Idle"),
                          "animasi berjalan (state awal = Idle)");
                }
            }

            // Species tanpa model harus kembali ke placeholder, tanpa sisa model lama.
            instanceDriver.BindSpecies("ArcticFox");
            Check(visual.Find("Model_PolarBear") == null, "rebind tanpa model membuang model lama");

            bool placeholderBack = true;
            for (int i = 0; i < visual.childCount; i++)
            {
                if (!visual.GetChild(i).gameObject.activeSelf) placeholderBack = false;
            }
            Check(placeholderBack, "placeholder kembali aktif untuk species tanpa model");
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }

        // --- 5. tiap state lokomosi HARUS punya klip (motion != null) ---
        // Regresi nyata yang pernah terjadi: state 'Walk Forward'/'Walk Backward' merujuk
        // klip Bear_WalkForward / Bear_WalkBackward yang TIDAK ADA di project, sehingga
        // beruang berjalan tanpa animasi (membeku sambil meluncur di tanah).
        var controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(
            "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Prefabs/BearAnimator.controller");
        Check(controller != null, "BearAnimator.controller loadable");
        if (controller != null)
        {
            int locoStates = 0;
            foreach (var stateEntry in controller.layers[0].stateMachine.states)
            {
                string stateName = stateEntry.state.name;
                if (stateName == "Idle" || stateName.Contains("Walk") || stateName.Contains("Run"))
                {
                    locoStates++;
                    Check(stateEntry.state.motion != null,
                          $"state lokomosi '{stateName}' punya klip (motion != null)");
                }
            }
            Check(locoStates >= 3, $"jumlah state lokomosi wajar ({locoStates})");
        }

        // --- 6. parameter pencocokan laju animasi (anti foot-slide) ---
        SerializedProperty refSpeedProp = polarEntry.FindPropertyRelative("referenceGroundSpeed");
        float refSpeed = refSpeedProp != null ? refSpeedProp.floatValue : 0f;
        Check(refSpeed > 0.5f && refSpeed < 20f,
              $"referenceGroundSpeed masuk akal ({refSpeed:F2} m/s)");

        SerializedProperty minSpeedProp = polarEntry.FindPropertyRelative("minAnimSpeed");
        SerializedProperty maxSpeedProp = polarEntry.FindPropertyRelative("maxAnimSpeed");
        bool speedBoundsOk = minSpeedProp != null && maxSpeedProp != null
                             && minSpeedProp.floatValue > 0f
                             && maxSpeedProp.floatValue > minSpeedProp.floatValue;
        Check(speedBoundsOk, "batas minAnimSpeed/maxAnimSpeed valid");

        // --- 7. state Walk harus BENAR-BENAR beranimasi, bukan pose beku ---
        // Dibuktikan dari gerak tulang kaki, bukan sekadar nama state.
        GameObject walkProbe = (GameObject)PrefabUtility.InstantiatePrefab(bearPrefab);
        try
        {
            Animator walkAnimator = walkProbe.GetComponentInChildren<Animator>(true);
            Check(walkAnimator != null, "Animator tersedia untuk uji gerak Walk");
            if (walkAnimator != null)
            {
                walkAnimator.applyRootMotion = false;
                walkAnimator.enabled = true;
                foreach (AnimatorControllerParameter parameter in walkAnimator.parameters)
                {
                    if (parameter.type == AnimatorControllerParameterType.Bool)
                    {
                        walkAnimator.SetBool(parameter.name, false);
                    }
                }

                string walkParamName = polarEntry.FindPropertyRelative("walkParam").stringValue;
                walkAnimator.SetBool(walkParamName, true);
                for (int step = 0; step < 24; step++) walkAnimator.Update(0.05f);

                bool inWalkState = walkAnimator.GetCurrentAnimatorStateInfo(0).IsName("Walk Forward");
                Check(inWalkState, "walkParam=true memindahkan Animator ke state 'Walk Forward'");

                // Diukur lewat jalur BOOL + transisi AnyState, yaitu jalur yang benar-benar dipakai
                // game. (Sebelumnya tes ini memakai Animator.Play karena jalur bool tampak beku —
                // itu keliru: yang rusak waktu itu adalah klipnya, dan memakai Play menyembunyikan
                // bug itu alih-alih menangkapnya.)
                for (int step = 0; step < 10; step++) walkAnimator.Update(0.05f);

                Transform ankle = null;
                foreach (Transform candidate in walkProbe.GetComponentsInChildren<Transform>(true))
                {
                    if (candidate.name == "Ankle_L") { ankle = candidate; break; }
                }

                if (ankle == null)
                {
                    Check(false, "tulang Ankle_L ditemukan untuk uji gerak");
                }
                else
                {
                    // PENTING: ukur posisi DUNIA. Animasi skeletal menggerakkan kaki lewat
                    // rotasi tulang, sehingga localPosition tulang praktis tidak berubah.
                    Vector3 startPos = ankle.position;
                    float maxDelta = 0f;
                    for (int step = 0; step < 30; step++)
                    {
                        walkAnimator.Update(0.05f);
                        maxDelta = Mathf.Max(maxDelta, Vector3.Distance(ankle.position, startPos));
                    }
                    Check(maxDelta > 0.02f,
                          $"tulang kaki BERGERAK di state Walk (delta maks {maxDelta:F3} m)");

                    AnimatorClipInfo[] walkClipInfo = walkAnimator.GetCurrentAnimatorClipInfo(0);
                    Debug.Log(string.Format(
                        "[WildlifeAnimTest][diag-walk] state={0} clip={1} weight={2:F2} animSpeed={3:F2} normTime={4:F2} culling={5}",
                        walkAnimator.GetCurrentAnimatorStateInfo(0).IsName("Walk Forward"),
                        walkClipInfo.Length > 0 && walkClipInfo[0].clip != null ? walkClipInfo[0].clip.name : "-",
                        walkClipInfo.Length > 0 ? walkClipInfo[0].weight : -1f,
                        walkAnimator.speed,
                        walkAnimator.GetCurrentAnimatorStateInfo(0).normalizedTime,
                        walkAnimator.cullingMode));
                }
            }
        }
        finally
        {
            Object.DestroyImmediate(walkProbe);
        }

        // --- 8. belok / wandering ---
        // Bug nyata: prefab membawa NavMeshAgent.angularSpeed = 360 deg/s sehingga hewan
        // berbalik badan hampir seketika (terlihat seperti berputar di poros saat wandering),
        // sementara AnimalAI.turnSpeedDegPerSec hanya dipakai di fallback raycast dan TIDAK
        // pernah diterapkan ke agent. Dua nilai ini harus sama dan wajar.
        UnityEngine.AI.NavMeshAgent agent = animalPrefab.GetComponent<UnityEngine.AI.NavMeshAgent>();
        Check(agent != null, "ArcticAnimal punya NavMeshAgent");
        if (agent != null)
        {
            Check(agent.angularSpeed <= 180f,
                  $"kecepatan putar agent wajar, tidak berbalik seketika ({agent.angularSpeed:F0} deg/s)");
        }

        // Dicari lewat nama tipe supaya file tes ini tidak perlu mereferensikan assembly Fusion.
        Component animalAiComponent = null;
        foreach (Component candidate in animalPrefab.GetComponents<Component>())
        {
            if (candidate != null && candidate.GetType().Name == "AnimalAI")
            {
                animalAiComponent = candidate;
                break;
            }
        }
        Check(animalAiComponent != null, "ArcticAnimal punya AnimalAI");
        if (animalAiComponent != null)
        {
            SerializedObject aiSo = new SerializedObject(animalAiComponent);
            SerializedProperty turnProp = aiSo.FindProperty("turnSpeedDegPerSec");
            float turnDeg = turnProp != null ? turnProp.floatValue : -1f;
            Check(turnDeg > 30f && turnDeg <= 180f, $"turnSpeedDegPerSec wajar ({turnDeg:F0} deg/s)");

            if (agent != null && turnProp != null)
            {
                Check(Mathf.Abs(agent.angularSpeed - turnDeg) < 1f,
                      $"agent.angularSpeed sinkron dengan turnSpeedDegPerSec ({agent.angularSpeed:F0} vs {turnDeg:F0})");
            }
        }

        // Tanpa acuan kecepatan khusus walk dan tanpa radius putar, kaki menggeser dan hewan
        // berputar di tempat sambil memainkan animasi Idle.
        SerializedProperty walkRefProp = polarEntry.FindPropertyRelative("walkReferenceGroundSpeed");
        float walkRef = walkRefProp != null ? walkRefProp.floatValue : 0f;
        Check(walkRef > 0.1f && walkRef < 6f,
              $"walkReferenceGroundSpeed masuk akal ({walkRef:F2} m/s)");

        SerializedProperty turnRadiusProp = polarEntry.FindPropertyRelative("turnRadiusMeters");
        float turnRadius = turnRadiusProp != null ? turnRadiusProp.floatValue : 0f;
        Check(turnRadius > 0.1f && turnRadius < 2f,
              $"turnRadiusMeters masuk akal ({turnRadius:F2} m)");

        // --- 9. animasi belok ---
        // Pack Blink TIDAK punya animasi belok sama sekali (18 state, tak satu pun turn/strafe),
        // dan parameter WalkForwardLeft/WalkForwardRight ada tapi tidak dipakai state mana pun.
        // Akibatnya hewan berbelok sambil memainkan jalan lurus -> telapak menggeser menyamping,
        // dan di layar itu terlihat seperti animasinya tidak jalan.
        string animDir = "Assets/Blink/Art/Animals/Stylized/Bear/Bear_Animations/";
        Check(AssetDatabase.LoadAssetAtPath<AnimationClip>(animDir + "Bear_WalkTurnLeft.anim") != null,
              "klip belok kiri ada");
        Check(AssetDatabase.LoadAssetAtPath<AnimationClip>(animDir + "Bear_WalkTurnRight.anim") != null,
              "klip belok kanan ada");

        // Regresi paling mahal yang pernah lolos: klip walk dibuat tanpa loopTime, jadi klip main
        // SEKALI (~1 detik) lalu menahan frame terakhir. Beruang berjalan sekejap lalu membeku di
        // tengah langkah, dan saat wandering/muter siklusnya cepat habis sehingga animasinya
        // tampak tidak jalan sama sekali. Uji yang mengukur jendela pendek tidak menangkap ini.
        foreach (string loopClipName in new[] { "Bear_WalkGenerated", "Bear_WalkTurnLeft", "Bear_WalkTurnRight" })
        {
            AnimationClip loopClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(animDir + loopClipName + ".anim");
            if (loopClip == null)
            {
                Check(false, $"klip {loopClipName} ada");
                continue;
            }

            AnimationClipSettings clipSettings = AnimationUtility.GetAnimationClipSettings(loopClip);
            Check(clipSettings.loopTime, $"klip {loopClipName} disetel LOOP (loopTime=true)");
        }

        if (controller != null)
        {
            bool hasLeftState = false, hasRightState = false;
            foreach (var stateEntry in controller.layers[0].stateMachine.states)
            {
                if (stateEntry.state.name == "Walk Forward Left" && stateEntry.state.motion != null)
                {
                    hasLeftState = true;
                }
                if (stateEntry.state.name == "Walk Forward Right" && stateEntry.state.motion != null)
                {
                    hasRightState = true;
                }
            }
            Check(hasLeftState, "state 'Walk Forward Left' ada dan punya klip");
            Check(hasRightState, "state 'Walk Forward Right' ada dan punya klip");

            bool hasLeftParam = false, hasRightParam = false;
            foreach (var parameter in controller.parameters)
            {
                if (parameter.name == "WalkForwardLeft") hasLeftParam = true;
                if (parameter.name == "WalkForwardRight") hasRightParam = true;
            }
            Check(hasLeftParam, "parameter 'WalkForwardLeft' ada di controller");
            Check(hasRightParam, "parameter 'WalkForwardRight' ada di controller");
        }

        SerializedProperty leftParamProp = polarEntry.FindPropertyRelative("walkLeftParam");
        SerializedProperty rightParamProp = polarEntry.FindPropertyRelative("walkRightParam");
        SerializedProperty turnThresholdProp = polarEntry.FindPropertyRelative("turnRateThreshold");
        Check(leftParamProp != null && !string.IsNullOrEmpty(leftParamProp.stringValue), "driver: walkLeftParam terisi");
        Check(rightParamProp != null && !string.IsNullOrEmpty(rightParamProp.stringValue), "driver: walkRightParam terisi");
        float turnThreshold = turnThresholdProp != null ? turnThresholdProp.floatValue : -1f;
        Check(turnThreshold > 1f && turnThreshold < 180f, $"driver: turnRateThreshold wajar ({turnThreshold:F0} deg/s)");

        // Yang paling penting: state belok harus BENAR-BENAR beranimasi lewat jalur bool
        // (jalur yang dipakai game), bukan hanya "punya klip".
        GameObject turnProbe = (GameObject)PrefabUtility.InstantiatePrefab(bearPrefab);
        try
        {
            Animator turnAnimator = turnProbe.GetComponentInChildren<Animator>(true);
            if (turnAnimator != null)
            {
                turnAnimator.applyRootMotion = false;
                turnAnimator.enabled = true;
                foreach (AnimatorControllerParameter parameter in turnAnimator.parameters)
                {
                    if (parameter.type == AnimatorControllerParameterType.Bool)
                    {
                        turnAnimator.SetBool(parameter.name, false);
                    }
                }

                turnAnimator.SetBool("WalkForwardLeft", true);
                for (int step = 0; step < 30; step++) turnAnimator.Update(0.05f);

                Check(turnAnimator.GetCurrentAnimatorStateInfo(0).IsName("Walk Forward Left"),
                      "WalkForwardLeft=true memindahkan Animator ke state 'Walk Forward Left'");

                Transform turnAnkle = null;
                foreach (Transform candidate in turnProbe.GetComponentsInChildren<Transform>(true))
                {
                    if (candidate.name == "Ankle_L") { turnAnkle = candidate; break; }
                }

                if (turnAnkle != null)
                {
                    Vector3 start = turnAnkle.position;
                    float maxDelta = 0f;
                    for (int step = 0; step < 30; step++)
                    {
                        turnAnimator.Update(0.05f);
                        maxDelta = Mathf.Max(maxDelta, Vector3.Distance(turnAnkle.position, start));
                    }
                    Check(maxDelta > 0.02f, $"tulang kaki BERGERAK di state belok (delta maks {maxDelta:F3} m)");
                }
            }
        }
        finally
        {
            Object.DestroyImmediate(turnProbe);
        }

        // --- 10. arah gait: telapak harus bergerak MUNDUR saat menapak ---
        // Regresi nyata: sapuan sendi atas (Upper) dibuat terbalik, sehingga keempat telapak
        // bergerak MAJU saat menapak dan seluruh animasi terbaca berjalan mundur. Pengguna
        // melaporkannya persis begitu: "animasinya jalan backward padahal beruang jalan kedepan".
        // Acuan pembanding yang tidak bisa dibantah: klip bawaan pack Bear_RunForward juga
        // bergerak MUNDUR saat menapak, jadi tanda negatif adalah yang benar di rig ini.
        AnimationClip dirClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(animDir + "Bear_WalkGenerated.anim");
        GameObject dirProbe = (GameObject)PrefabUtility.InstantiatePrefab(bearPrefab);
        try
        {
            string[] dirFeet = { "Toes1_L", "Toes1_R", "Fingers1_L", "Fingers1_R" };
            float[] dirPhase = { 0.00f, 0.50f, 0.25f, 0.75f }; // LH, RH, LF, RF
            const float dirDuty = 0.68f;
            const int dirSamples = 240;

            var dirF = new float[4, dirSamples];
            Transform dirHead = null, dirTail = null;
            var dirFoot = new Transform[4];
            foreach (Transform candidate in dirProbe.GetComponentsInChildren<Transform>(true))
            {
                if (candidate.name == "Head_M") dirHead = candidate;
                else if (candidate.name == "Tail0_M") dirTail = candidate;
                for (int i = 0; i < 4; i++)
                {
                    if (dirFoot[i] == null && candidate.name == dirFeet[i]) dirFoot[i] = candidate;
                }
            }

            for (int s = 0; s < dirSamples; s++)
            {
                dirClip.SampleAnimation(dirProbe, (float)s / dirSamples * dirClip.length);
                Vector3 dirFwd = dirHead.position - dirTail.position;
                dirFwd.y = 0f;
                dirFwd.Normalize();
                for (int i = 0; i < 4; i++)
                {
                    dirF[i, s] = Vector3.Dot(dirFoot[i].position, dirFwd);
                }
            }

            for (int i = 0; i < 4; i++)
            {
                // Iterasi memakai WAKTU DALAM SIKLUS KAKI INI (0..1), bukan indeks sampel.
                // Kalau memakai indeks, jendela menapak yang membungkus batas siklus membuat
                // "sampel pertama/terakhir" tertukar dan hasilnya tampak terbalik — itu bug yang
                // pernah membuat dua kaki dilaporkan hanyut 150% padahal geraknya benar.
                float firstF = 0f, lastF = 0f;
                bool started = false;
                for (int k = 0; k < dirSamples; k++)
                {
                    float tLocal = (float)k / dirSamples;
                    if (tLocal >= dirDuty) continue;
                    int s = Mathf.RoundToInt(Mathf.Repeat(tLocal - dirPhase[i], 1f) * dirSamples) % dirSamples;
                    if (!started) { firstF = dirF[i, s]; started = true; }
                    lastF = dirF[i, s];
                }

                float delta = lastF - firstF;
                Check(delta < -0.05f,
                      $"telapak {dirFeet[i]} bergerak MUNDUR saat menapak ({delta:F3} m)");
            }
        }
        finally
        {
            Object.DestroyImmediate(dirProbe);
        }

        // --- 11. timing animasi serang ---
        // Keluhan nyata: serangan terbaca kaku dan terlalu cepat. Klip serang pack ini memang sangat
        // snap (kepala terukur ~14.5 m/s pada laju 1x, Attack5 ~22 m/s), dan transisi keluarnya
        // mulai di exitTime 0.75 sehingga seperempat terakhir — bagian pemulihan — terpotong.
        SerializedProperty attackSpeedProp = polarEntry.FindPropertyRelative("attackPlaybackSpeed");
        SerializedProperty attackTriggersProp = polarEntry.FindPropertyRelative("attackTriggers");
        SerializedProperty attackLockProp = polarEntry.FindPropertyRelative("attackLockSeconds");

        float attackSpeed = attackSpeedProp != null ? attackSpeedProp.floatValue : 0f;
        Check(attackSpeed > 0.3f && attackSpeed <= 1f,
              $"laju animasi serang lebih lambat dari 1x ({attackSpeed:F2})");

        int triggerCount = attackTriggersProp != null ? attackTriggersProp.arraySize : 0;
        Check(triggerCount >= 2, $"ada variasi serangan, bukan satu klip terus ({triggerCount} trigger)");

        if (controller != null)
        {
            // Tiap trigger harus punya klip yang bisa dicocokkan. Kalau tidak, FindClipLength gagal
            // dan kunci locomotion jatuh ke angka cadangan sehingga bisa menyisakan jeda beku.
            for (int i = 0; i < triggerCount; i++)
            {
                string trig = attackTriggersProp.GetArrayElementAtIndex(i).stringValue;
                bool hasClip = false;
                float clipLen = 0f;
                foreach (AnimationClip c in controller.animationClips)
                {
                    if (c != null && c.name.IndexOf(trig, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasClip = true;
                        clipLen = c.length;
                        break;
                    }
                }
                Check(hasClip, $"trigger '{trig}' punya klip yang bisa dicocokkan");
                Check(clipLen > 0.1f && clipLen < 5f, $"panjang klip '{trig}' wajar ({clipLen:F2}s)");
            }

            // Transisi keluar tidak boleh memotong bagian pemulihan serangan.
            foreach (UnityEditor.Animations.ChildAnimatorState cs in controller.layers[0].stateMachine.states)
            {
                if (cs.state.name.ToLower().IndexOf("attack") < 0)
                {
                    continue;
                }
                foreach (UnityEditor.Animations.AnimatorStateTransition t in cs.state.transitions)
                {
                    Check(t.exitTime >= 0.85f,
                          $"{cs.state.name}: transisi keluar mulai di akhir klip (exitTime {t.exitTime:F2})");
                }
            }
        }

        float fallbackLock = attackLockProp != null ? attackLockProp.floatValue : 0f;
        Check(fallbackLock >= 1f, $"kunci locomotion cadangan cukup panjang ({fallbackLock:F2}s)");

        Debug.Log($"[WildlifeAnimTest] RESULT: {pass} pass / {fail} fail");
    }
}
