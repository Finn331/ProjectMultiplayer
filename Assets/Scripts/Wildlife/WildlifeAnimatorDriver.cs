using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Memberi visual + animasi nyata pada hewan wildlife sesuai <c>AnimalAI.speciesName</c>.
///
/// LATAR BELAKANG
/// <c>ArcticAnimal.prefab</c> dibuat oleh <see cref="WildlifePrefabBuilder"/> sebagai
/// placeholder prosedural (kapsul + bola) dan <see cref="AnimalAI"/> tidak punya kode
/// animasi sama sekali — jadi SEMUA hewan (termasuk PolarBear) tidak beranimasi.
///
/// Komponen ini mengisi celah itu:
/// 1. Melihat <c>AnimalAI.speciesName</c>, mengambil prefab model dari tabel <c>visuals</c>,
///    lalu meng-instance-nya di bawah <c>Visual</c> dan menyembunyikan placeholder.
/// 2. Menggerakkan Animator model memakai parameter yang sudah disediakan pack Blink
///    (pola resmi mereka: set SATU bool true, sisanya false; serang = Trigger).
///
/// Species yang tidak punya entri di tabel tetap memakai placeholder prosedural
/// (tidak ada regresi).
/// </summary>
[RequireComponent(typeof(AnimalAI))]
public class WildlifeAnimatorDriver : MonoBehaviour
{
    [System.Serializable]
    public class VisualEntry
    {
        [Tooltip("Harus sama persis dengan SpeciesConfig.speciesName di WildlifeManager, mis. 'PolarBear'.")]
        public string speciesName;

        [Tooltip("Prefab model hewan (root-nya berisi Animator).")]
        public GameObject visualPrefab;

        [Tooltip("Opsional. Kalau diisi, controller ini dipasang ke Animator model (menimpa bawaan prefab).")]
        public RuntimeAnimatorController animatorController;

        [Header("Penyesuaian transform")]
        public float uniformScale = 1f;
        public Vector3 localOffset = Vector3.zero;
        [Tooltip("Putaran Y tambahan (derajat) kalau arah hadap model tidak sama dengan sumbu +Z.")]
        public float yawOffsetDegrees = 0f;

        [Header("Nama parameter Animator (pola pack Blink)")]
        public string idleParam = "Idle";
        public string walkParam = "WalkForward";
        public string runParam = "Run Forward";
        [Tooltip("Jalan sambil belok. Pack Blink menyediakan parameter WalkForwardLeft/WalkForwardRight "
            + "tapi TIDAK memakai state-nya; state belok dibuat terpisah (Bear_WalkTurnLeft/Right). "
            + "Tanpa ini hewan berbelok sambil memainkan jalan lurus, sehingga telapaknya menggeser "
            + "menyamping dan animasinya terlihat tidak jalan.")]
        public string walkLeftParam = "WalkForwardLeft";
        public string walkRightParam = "WalkForwardRight";
        [Tooltip("Laju putar (derajat/detik) di atas mana hewan dianggap SEDANG BELOK dan memakai animasi belok.")]
        public float turnRateThreshold = 25f;
        [Tooltip("Daftar trigger serang, dipakai bergiliran supaya tidak monoton. Blink menyediakan Attack1/2/3/5.")]
        public string[] attackTriggers = { "Attack1" };
        public string deathParam = "Death";

        [Tooltip("Lama menahan locomotion (detik) setelah serang dipicu, supaya animasi serang tidak terpotong. "
            + "Isi dengan durasi klip pada laju 1x; nilai ini otomatis dibagi attackPlaybackSpeed.")]
        public float attackLockSeconds = 1.2f;

        [Tooltip("Laju main animasi serang. < 1 = lebih lambat dan lebih berbobot. Klip serang pack ini "
            + "sangat snap (kepala terukur ~14.5 m/s pada laju 1x), sehingga pada 1x serangan terbaca kaku "
            + "dan terlalu cepat untuk beruang sebesar ini.")]
        public float attackPlaybackSpeed = 0.7f;

        [Header("Pencocokan laju animasi (anti foot-slide)")]
        [Tooltip("Kecepatan tanah yang 'disahkan' klip lokomosi (m/s), diukur dari fase kaki tertanam. Bear_RunForward terukur ~4.3 m/s (duty ~30%, klip 0.75 s).")]
        public float referenceGroundSpeed = 4.3f;

        [Tooltip("Kecepatan tanah klip WALK (m/s). Klip walk punya tempo berbeda dari klip run, jadi butuh acuan sendiri — "
            + "kalau tidak, kaki tetap menggeser walaupun laju run sudah cocok. Bear_WalkGenerated terukur ~0.64 m/s.")]
        public float walkReferenceGroundSpeed = 0.64f;

        [Tooltip("Radius efektif badan (m) untuk mengubah laju putar menjadi kecepatan kaki. "
            + "Dipakai supaya berputar di tempat dihitung sebagai gerak — bukan Idle, yang membuat hewan berputar sambil berdiri diam.")]
        public float turnRadiusMeters = 0.55f;

        [Tooltip("Batas bawah laju animasi supaya langkah lambat tidak jadi tersendat.")]
        public float minAnimSpeed = 0.25f;

        [Tooltip("Batas atas laju animasi supaya lari tidak jadi terlalu cepat.")]
        public float maxAnimSpeed = 1.8f;
    }

    [Header("Referensi")]
    [Tooltip("Kosong = dicari otomatis: anak bernama 'Visual'.")]
    [SerializeField] private Transform visualRoot;

    [Header("Tabel species -> model")]
    [SerializeField] private VisualEntry[] visuals;

    [Header("Ambang kecepatan (0..1 dari RunSpeed)")]
    [Tooltip("Di bawah ini dianggap diam -> Idle.")]
    [SerializeField, Range(0f, 0.5f)] private float idleSpeed01Threshold = 0.08f;
    [Tooltip("Di atas ini dianggap berlari -> Run. Walk berada di antaranya.")]
    [SerializeField, Range(0.1f, 1f)] private float runSpeed01Threshold = 0.55f;
    [Tooltip("Redaman perubahan kecepatan animasi supaya perpindahan Idle/Walk/Run tidak berkedip.")]
    [SerializeField] private float speedDamping = 6f;

    [Header("Debug")]
    [SerializeField] private bool debugLog = false;

    private AnimalAI animal;
    private NavMeshAgent agent;
    private Animator animator;
    private GameObject spawnedVisual;
    private Transform[] placeholders;
    private bool placeholdersCaptured;

    private string boundSpecies;
    private bool animatorReady;
    private float speed01;
    private bool lastDead;
    private int lastAttackCount = -1;
    private int attackIndex;
    private float attackLockUntil;

    // Pengukuran kecepatan untuk klien proxy (agent dimatikan di sana).
    private Vector3 lastPosition;
    private bool hasLastPosition;

    // Pengukuran laju putar badan (derajat/detik). Berputar juga "bergerak": telapak kaki tetap
    // harus melangkah, jadi putaran tidak boleh terbaca sebagai Idle — kalau tidak, hewan
    // berputar di tempat sambil memainkan animasi berdiri diam.
    private float lastYaw;
    private bool hasLastYaw;

    private void Awake()
    {
        animal = GetComponent<AnimalAI>();
        agent = GetComponent<NavMeshAgent>();

        if (visualRoot == null)
        {
            Transform found = transform.Find("Visual");
            visualRoot = found != null ? found : transform;
        }
    }

    private void Start()
    {
        CapturePlaceholders();
    }

    /// <summary>
    /// Snapshot anak-anak placeholder yang sudah ada di prefab (kapsul + bola) supaya
    /// bisa disembunyikan saat model asli dipakai, dan dikembalikan bila species tidak
    /// punya model.
    /// </summary>
    private void CapturePlaceholders()
    {
        if (placeholdersCaptured || visualRoot == null)
        {
            return;
        }

        placeholders = new Transform[visualRoot.childCount];
        for (int i = 0; i < visualRoot.childCount; i++)
        {
            placeholders[i] = visualRoot.GetChild(i);
        }

        placeholdersCaptured = true;
    }

    private void Update()
    {
        if (animal == null || !animal.IsSpawned)
        {
            return;
        }

        // speciesName di-set WildlifeManager SETELAH Runner.Spawn, jadi ikat ulang
        // saat nilainya berubah (termasuk sekali di frame pertama).
        if (boundSpecies != animal.speciesName)
        {
            BindSpecies(animal.speciesName);
        }

        if (!animatorReady)
        {
            return;
        }

        UpdateAnimator();
    }

    // ------------------------------------------------------------------ bind

    /// <summary>
    /// Ikat visual ke species tertentu (mengosongkan model sebelumnya, menyembunyikan/
    /// menampilkan placeholder, lalu meng-instance model + Animator). Publik supaya bisa
    /// dipanggil self-test dan tooling tanpa SendMessage (yang memicu assert di edit mode).
    /// </summary>
    public void BindSpecies(string speciesName)
    {
        boundSpecies = speciesName;
        animatorReady = false;
        animator = null;

        if (spawnedVisual != null)
        {
            // Matikan dulu supaya model lama tidak ikut terlihat satu frame sementara
            // Destroy() baru benar-benar membuangnya di akhir frame.
            spawnedVisual.SetActive(false);
            if (Application.isPlaying)
            {
                Destroy(spawnedVisual);
            }
            else
            {
                DestroyImmediate(spawnedVisual);
            }

            spawnedVisual = null;
        }

        CapturePlaceholders();

        VisualEntry entry = FindEntry(speciesName);
        bool hasModel = entry != null && entry.visualPrefab != null;

        SetPlaceholdersVisible(!hasModel);

        if (!hasModel)
        {
            if (debugLog && !string.IsNullOrEmpty(speciesName))
            {
                Debug.Log($"[WildlifeAnimatorDriver] '{speciesName}' belum punya model — memakai placeholder prosedural.");
            }
            return;
        }

        spawnedVisual = Instantiate(entry.visualPrefab, visualRoot);
        spawnedVisual.name = "Model_" + speciesName;
        spawnedVisual.transform.localPosition = entry.localOffset;
        spawnedVisual.transform.localRotation = Quaternion.Euler(0f, entry.yawOffsetDegrees, 0f);
        spawnedVisual.transform.localScale = Vector3.one * entry.uniformScale;

        // Collider dari model tidak dipakai: hewan memakai CapsuleCollider di root.
        foreach (Collider collider in spawnedVisual.GetComponentsInChildren<Collider>(true))
        {
            collider.enabled = false;
        }

        animator = spawnedVisual.GetComponentInChildren<Animator>(true);
        if (animator == null)
        {
            Debug.LogWarning($"[WildlifeAnimatorDriver] model '{speciesName}' tidak punya Animator — animasi tidak jalan.");
            return;
        }

        if (entry.animatorController != null)
        {
            animator.runtimeAnimatorController = entry.animatorController;
        }

        animator.applyRootMotion = false; // posisi diatur NavMeshAgent / lerp proxy
        animator.enabled = true;

        // Reset state animasi supaya mulai dari Idle, bukan sisa state sebelumnya.
        ResetLocomotionBools(entry);
        if (!string.IsNullOrEmpty(entry.idleParam))
        {
            animator.SetBool(entry.idleParam, true);
        }

        animator.speed = 1f;
        speed01 = 0f;
        lastDead = false;
        lastAttackCount = -1;
        attackIndex = 0;
        attackLockUntil = 0f;
        hasLastPosition = false;
        hasLastYaw = false;
        animatorReady = true;

        if (debugLog)
        {
            Debug.Log($"[WildlifeAnimatorDriver] '{speciesName}' memakai model {entry.visualPrefab.name}.");
        }
    }

    private VisualEntry FindEntry(string speciesName)
    {
        if (visuals == null || string.IsNullOrEmpty(speciesName))
        {
            return null;
        }

        for (int i = 0; i < visuals.Length; i++)
        {
            if (visuals[i] != null && string.Equals(visuals[i].speciesName, speciesName, System.StringComparison.OrdinalIgnoreCase))
            {
                return visuals[i];
            }
        }

        return null;
    }

    private void SetPlaceholdersVisible(bool visible)
    {
        if (placeholders == null)
        {
            return;
        }

        for (int i = 0; i < placeholders.Length; i++)
        {
            if (placeholders[i] != null)
            {
                placeholders[i].gameObject.SetActive(visible);
            }
        }
    }

    // --------------------------------------------------------------- animasi

    private void UpdateAnimator()
    {
        VisualEntry entry = FindEntry(boundSpecies);
        if (entry == null)
        {
            return;
        }

        // 1) Kecepatan ternormalisasi (0..1 terhadap RunSpeed species).
        //
        //    Berputar di tempat HARUS dihitung sebagai gerak. Kalau hanya kecepatan linier yang
        //    diukur, hewan yang berbalik badan terbaca ~0 m/s -> animasi Idle -> terlihat
        //    berputar sambil berdiri diam. Itu keluhan utama saat wandering. Jadi laju putar
        //    badan dikonversi dulu ke kecepatan kaki memakai radius efektif badan.
        float rawSpeed = MeasureSpeed();
        // Tanda laju putar disimpan: di Unity yaw naik saat berputar ke KANAN (searah jarum jam
        // dilihat dari atas), jadi tanda ini dipakai untuk memilih animasi belok kiri/kanan.
        float yawRateDegPerSec = MeasureYawRateDegPerSec();
        float turnRadius = Mathf.Max(0.05f, entry.turnRadiusMeters);
        float turnSpeed = Mathf.Abs(yawRateDegPerSec) * Mathf.Deg2Rad * turnRadius;
        float motionSpeed = Mathf.Max(rawSpeed, turnSpeed);

        float runSpeed = Mathf.Max(0.01f, animal.RunSpeed);
        float target01 = Mathf.Clamp01(motionSpeed / runSpeed);
        speed01 = Mathf.Lerp(speed01, target01, 1f - Mathf.Exp(-speedDamping * Time.deltaTime));

        // 2) Mati menang atas segalanya.
        bool dead = animal.IsDead;
        if (dead != lastDead)
        {
            lastDead = dead;
            if (dead && !string.IsNullOrEmpty(entry.deathParam))
            {
                ResetLocomotionBools(entry);
                animator.speed = 1f; // animasi kematian jangan ikut laju locomotion
                animator.SetBool(entry.deathParam, true);
                return; // state Death tidak perlu di-drive lagi
            }
        }

        if (dead)
        {
            return;
        }

        // 3) Serang. AttackCounter hanya berubah saat predator BENAR-BENAR menyerang, dan karena
        //    [Networked] ini juga bekerja di klien proxy — sedangkan CurrentState tidak
        //    (state machine hanya jalan di authority). Memakai counter juga membuat animasi
        //    terpicu ulang tiap serangan, bukan sekali saja saat masuk state Attack.
        int attackCount = animal.AttackCounter;
        bool firedAttack = false;
        if (attackCount != lastAttackCount)
        {
            bool firstSync = lastAttackCount < 0;
            lastAttackCount = attackCount;

            if (!firstSync && entry.attackTriggers != null && entry.attackTriggers.Length > 0)
            {
                string trigger = entry.attackTriggers[attackIndex % entry.attackTriggers.Length];
                attackIndex++;

                if (!string.IsNullOrEmpty(trigger))
                {
                    // Serangan dimainkan pada laju sendiri (lebih lambat) supaya terbaca berbobot,
                    // bukan snap. Kunci locomotion dihitung dari PANJANG KLIP yang benar-benar
                    // dipakai dibagi laju itu — kalau memakai angka tetap, serangan pendek akan
                    // menyisakan jeda beku di ekornya dan itu justru terbaca kaku.
                    float attackSpeed = Mathf.Clamp(entry.attackPlaybackSpeed, 0.05f, 3f);
                    float clipLength = FindClipLength(trigger);
                    float holdSeconds = (clipLength > 0.05f ? clipLength : entry.attackLockSeconds) / attackSpeed;
                    animator.speed = attackSpeed;
                    animator.SetTrigger(trigger);
                    attackLockUntil = Time.time + Mathf.Max(0.1f, holdSeconds);
                    firedAttack = true;
                }
            }
        }

        // 4) Locomotion: Idle / Walk / Run (pola Blink: satu bool true, sisanya false).
        //    Ditahan selama animasi serang berjalan supaya tidak terpotong di tengah.
        if (firedAttack || Time.time < attackLockUntil)
        {
            return;
        }

        // 5) Pilih gait, lalu COCOKKAN LAJU ANIMASI dengan kecepatan gerak sebenarnya.
        //    Tanpa ini klip berjalan pada 1x sementara hewan bergerak lebih cepat atau
        //    lebih lambat, sehingga telapak kaki menggeser di tanah (foot sliding) —
        //    penyebab utama animasi hewan terlihat palsu.
        //    animator.speed = kecepatan nyata / kecepatan yang disahkan klip.
        if (speed01 <= idleSpeed01Threshold)
        {
            SetLocomotion(entry.idleParam, entry);
            animator.speed = 1f; // Idle tidak dipacu kecepatan
        }
        else
        {
            bool running = speed01 >= runSpeed01Threshold;
            SetLocomotion(running ? entry.runParam : PickWalkParam(entry, yawRateDegPerSec), entry);

            // Acuan kecepatan harus sesuai GAIT-nya. Klip walk dan klip run punya tempo yang
            // berbeda jauh (walk terukur ~0.64 m/s, run ~4.3 m/s); memakai satu acuan untuk
            // keduanya membuat kaki menggeser di salah satu gait.
            float refSpeed = running
                ? Mathf.Max(0.05f, entry.referenceGroundSpeed)
                : Mathf.Max(0.05f, entry.walkReferenceGroundSpeed);
            float lo = Mathf.Max(0.01f, entry.minAnimSpeed);
            float hi = Mathf.Max(lo, entry.maxAnimSpeed);
            animator.speed = Mathf.Clamp(motionSpeed / refSpeed, lo, hi);
        }
    }

    private void SetLocomotion(string activeParam, VisualEntry entry)
    {
        if (string.IsNullOrEmpty(activeParam) || animator == null)
        {
            return;
        }

        if (animator.GetBool(activeParam))
        {
            return; // sudah aktif — hindari reset bool tiap frame
        }

        ResetLocomotionBools(entry);
        animator.SetBool(activeParam, true);
    }

    private void ResetLocomotionBools(VisualEntry entry)
    {
        if (animator == null || entry == null)
        {
            return;
        }

        SetBoolIfPresent(entry.idleParam, false);
        SetBoolIfPresent(entry.walkParam, false);
        SetBoolIfPresent(entry.walkLeftParam, false);
        SetBoolIfPresent(entry.walkRightParam, false);
        SetBoolIfPresent(entry.runParam, false);
        SetBoolIfPresent(entry.deathParam, false);
    }

    /// <summary>
    /// Pilih animasi jalan: lurus, atau belok kiri/kanan kalau badan sedang berputar cukup cepat.
    ///
    /// Penting: berbelok sambil memainkan animasi jalan LURUS membuat telapak kaki menggeser
    /// menyamping, dan di layar itu terlihat seperti animasinya tidak jalan sama sekali.
    /// </summary>
    private static string PickWalkParam(VisualEntry entry, float yawRateDegPerSec)
    {
        if (Mathf.Abs(yawRateDegPerSec) < Mathf.Max(1f, entry.turnRateThreshold))
        {
            return entry.walkParam;
        }

        // yaw positif = berputar ke kanan (searah jarum jam dilihat dari atas).
        return yawRateDegPerSec > 0f ? entry.walkRightParam : entry.walkLeftParam;
    }

    /// <summary>
    /// Panjang klip yang namanya mengandung nama trigger (trigger "Attack3" -> klip
    /// "Bear_Attack3"). Dipakai untuk menghitung berapa lama locomotion ditahan: cukup untuk
    /// menuntaskan animasi serang, tapi tidak menyisakan jeda beku di ekornya.
    /// </summary>
    private float FindClipLength(string trigger)
    {
        if (animator == null || string.IsNullOrEmpty(trigger))
        {
            return 0f;
        }

        RuntimeAnimatorController controller = animator.runtimeAnimatorController;
        if (controller == null)
        {
            return 0f;
        }

        AnimationClip[] clips = controller.animationClips;
        if (clips == null)
        {
            return 0f;
        }

        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i];
            if (clip != null && clip.name.IndexOf(trigger, System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return clip.length;
            }
        }

        return 0f;
    }

    /// <summary>SetBool hanya kalau parameter itu memang ada, supaya model tanpa parameter tidak spam warning.</summary>
    private void SetBoolIfPresent(string paramName, bool value)
    {
        if (string.IsNullOrEmpty(paramName))
        {
            return;
        }

        int hash = Animator.StringToHash(paramName);
        AnimatorControllerParameter[] parameters = animator.parameters;
        for (int i = 0; i < parameters.Length; i++)
        {
            if (parameters[i].nameHash == hash)
            {
                animator.SetBool(hash, value);
                return;
            }
        }
    }

    /// <summary>
    /// Kecepatan planar nyata (m/s). Authority memakai NavMeshAgent; klien proxy
    /// (agent dimatikan oleh AnimalAI) memakai delta posisi karena transform-nya
    /// di-lerp tiap frame.
    /// </summary>
    private float MeasureSpeed()
    {
        if (agent != null && agent.enabled && agent.isOnNavMesh)
        {
            Vector3 velocity = agent.velocity;
            velocity.y = 0f;
            return velocity.magnitude;
        }

        Vector3 position = transform.position;
        float speed = 0f;
        if (hasLastPosition)
        {
            Vector3 delta = position - lastPosition;
            delta.y = 0f;
            float dt = Time.deltaTime;
            if (dt > 0.0001f && dt < 0.2f)
            {
                speed = delta.magnitude / dt;
            }
        }

        lastPosition = position;
        hasLastPosition = true;
        return speed;
    }

    /// <summary>
    /// Laju putar badan (derajat/detik, bertanda). Diukur dari delta yaw transform sehingga
    /// bekerja baik di authority maupun di klien proxy (yang tidak memakai NavMeshAgent).
    ///
    /// Berputar di tempat harus terbaca sebagai gerak. Tanpa ini, hewan yang berbalik badan
    /// terbaca 0 m/s, animasinya jatuh ke Idle, dan hasilnya terlihat seperti berputar di poros
    /// sambil berdiri diam — justru paling kentara saat wandering.
    /// </summary>
    private float MeasureYawRateDegPerSec()
    {
        float yaw = transform.eulerAngles.y;
        float rate = 0f;

        if (hasLastYaw)
        {
            float dt = Time.deltaTime;
            if (dt > 0.0001f && dt < 0.2f)
            {
                rate = Mathf.DeltaAngle(lastYaw, yaw) / dt;
            }
        }

        lastYaw = yaw;
        hasLastYaw = true;
        return rate;
    }
}
