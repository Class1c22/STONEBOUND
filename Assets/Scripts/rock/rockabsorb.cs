using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Повісь на камінь. Тримай E: камінь притягує до себе уламки й шматки, що менші за нього.
// Всмоктані фігури прилипають до поверхні як новий шар. Під час рівня камінь НЕ росте:
// об'єм лише накопичується. Розмір змінюється тільки на переході (TierTransition -> SetSizeRatio)
// і при вході в нову сцену (SetBaseScale).
// Кнопка R (скрипт RockBlast) віддає частину набраного: шматки розлітаються.
// Нижче початку поточної стадії об'єм не падає: на межі стадії R просто нічого не робить.
// Кнопка N: камінь миттєво переходить на наступну стадію.
[RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
public class RockAbsorber : MonoBehaviour
{
    [Header("Загальний розмір")]
    [Tooltip("У скільки разів камінь більший, починаючи з другої стадії (перший камінь не змінюється)")]
    public float sizeMultiplier = 2f;

    [Header("Всмоктування (кнопка E)")]
    [Tooltip("Дальність притягання (для початкового розміру каменя)")]
    public float suckRadius = 6f;
    public float pullSpeed = 14f;
    public float pullAcceleration = 60f;
    [Tooltip("Найбільша фігура відносно об'єму каменя (0.35 = до 35%)")]
    public float maxSizeRatio = 0.35f;
    [Tooltip("Скільки найближчих колайдерів обробляється за один крок фізики")]
    public int suckBufferSize = 2048;

    [Header("Розмір каменя на цьому рівні")]
    [Tooltip("Множник розміру каменя на цьому рівні відносно каменя 1-го рівня (1 = як на 1 рівні, 2 = удвічі більший радіус). " +
             "Ставиться на камені-заглушці КОЖНОЇ сцени: при переході камінь отримує розмір із заглушки нової сцени. " +
             "Стадії (Камінь, Валун, Скеля…) рахуються вже відносно цього розміру")]
    public float levelScale = 1f;
    [Tooltip("Приріст об'єму від уламків множиться на Level Scale³, щоб на великому рівні прогрес ішов у тому ж ВІДНОСНОМУ темпі, що й на 1 рівні")]
    public bool scaleGainWithLevel = true;

    [Header("Прогрес")]
    [Tooltip("Візуальна модель каменя (дочірній об'єкт). Росте разом із колайдером на переході")]
    public Transform coreVisual;
    [Tooltip("Множник приросту об'єму від поглинутих фігур (більше = перехід швидший, менше = треба більше уламків)")]
    public float volumeGain = 0.4f;
    [Tooltip("Скільки фігур одночасно лишається видимими на поверхні (старі зникають, об'єм лишається)")]
    public int maxAttached = 300;

    [Header("Перехід на наступну стадію (кнопка N)")]
    [Tooltip("Кнопка N миттєво піднімає камінь на наступну стадію")]
    public bool allowStageSkipKey = true;
    public Key stageSkipKey = Key.N;

    [Header("Стадії розміру (за зростанням radiusRatio)")]
    public List<RockStage> stages = DefaultStages();

    // Стандартні стадії. Об'єм у стартових = radiusRatio^3.
    // Щоб підняти стадію, треба набрати (radiusRatio^3 - 1) / volumeGain стартових об'ємів (з поправкою на absorbCostMultiplier).
    public static List<RockStage> DefaultStages()
    {
        return new List<RockStage>
        {
            new RockStage { name = "Камінь", radiusRatio = 1.0f, speedMultiplier = 1.0f, forceMultiplier = 1.0f, destroyRadiusMultiplier = 1.0f, absorbCostMultiplier = 0.36f },
            new RockStage { name = "Валун",  radiusRatio = 1.8f, speedMultiplier = 1.2f, forceMultiplier = 1.3f, destroyRadiusMultiplier = 1.5f, absorbCostMultiplier = 0.38f },
            new RockStage { name = "Брила",  radiusRatio = 2.8f, speedMultiplier = 1.4f, forceMultiplier = 1.6f, destroyRadiusMultiplier = 2.1f, absorbCostMultiplier = 0.41f },
            new RockStage { name = "Скеля",  radiusRatio = 4.2f, speedMultiplier = 1.6f, forceMultiplier = 2.0f, destroyRadiusMultiplier = 2.9f, absorbCostMultiplier = 0.5f },
            new RockStage { name = "Гора",   radiusRatio = 6.0f, speedMultiplier = 1.8f, forceMultiplier = 2.4f, destroyRadiusMultiplier = 3.8f, absorbCostMultiplier = 0.6f },
        };
    }

    // Список стадій зберігається в сцені, тому зміна коду його не оновлює. Натисни на ⋮ компонента -> цей пункт.
    [ContextMenu("Скинути стадії до стандартних")]
    void ResetStagesToDefault()
    {
        stages = DefaultStages();
#if UNITY_EDITOR
        UnityEditor.EditorUtility.SetDirty(this);
#endif
    }

    [Tooltip("Якщо вимкнути, стадія не падає (тримається по найбільшому досягнутому розміру)")]
    public bool stageCanDrop = true;
    [Tooltip("Увімкнено: R віддає лише те, що набрано понад початок поточної стадії. На межі стадії R не діє")]
    public bool stageFloorOnBlast = true;
    [Tooltip("Показати стадію у куті екрана (Game view) і писати зміну стадії в Console")]
    public bool showDebug = true;

    [Header("Камера (необов'язково)")]
    public FollowCamera followCamera;
    // Базова відстань камери для стартового розміру (без урахування росту). Потрібна для переносу камери між сценами.
    public float BaseCameraDistance => baseCameraDistance;
    [Tooltip("У скільки разів далі камера на кожній стадії (по порядку stages)")]
    public float[] stageCameraDistance = { 1f, 1.65f, 2.45f, 3.5f, 4.8f };

    public float Radius => currentRadius * SizeBoost;   // фактичний радіус каменя

    // Перша стадія = 1, далі плавно росте до sizeMultiplier до другої стадії
    float SizeBoost
    {
        get
        {
            if (stages == null || stages.Count < 2 || startRadius <= 0f) return 1f;
            float t = Mathf.InverseLerp(1f, stages[1].radiusRatio, currentRadius / startRadius);
            return Mathf.Lerp(1f, Mathf.Max(0.05f, sizeMultiplier), t);
        }
    }
    public float Volume => volume;
    public Vector3 WorldCenter => Center;

    // ---- стадії ----
    public event System.Action<int> StageChanged;

    // Кидається при кожному всмоктаному шматку; Color = його колір (для бару)
    public event System.Action<Color> PieceAbsorbed;

    public int Stage { get; private set; }
    public int StageCount => stages != null ? stages.Count : 0;
    public string StageName => Cur.name;
    public float SpeedMultiplier => Cur.speedMultiplier;
    public float ForceMultiplier => Cur.forceMultiplier;
    public float DestroyRadiusMultiplier => Cur.destroyRadiusMultiplier;
    // Скільки шматків треба на поточній стадії (більша стадія = більше шматків для того ж приросту об'єму)
    public float AbsorbCostMultiplier => Mathf.Max(0.1f, Cur.absorbCostMultiplier);
    public float SizeRatio => currentRadius / startRadius;               // відносно розміру на ЦЬОМУ рівні
    public float ScaleFromOriginal => currentRadius / origStartRadius;   // відносно каменя 1-го рівня (з урахуванням Level Scale)
    public float StartRadius => startRadius;

    // Скільки об'єму набрано, виражено як «радіус відносно стартового» (те саме, що radiusRatio стадій)
    public float VolumeRatio => Mathf.Pow(volume / startVolume, 1f / 3f);

    // Найвища стадія, поріг якої вже набрано за об'ємом (може бути вища за поточну Stage, поки камінь ще не виріс)
    public int ReachedStage
    {
        get
        {
            if (stages == null || stages.Count == 0) return 0;
            float ratio = VolumeRatio;
            int s = 0;
            for (int i = 0; i < stages.Count; i++)
                if (ratio + 0.0001f >= stages[i].radiusRatio) s = i;
            return s;
        }
    }

    // true: об'єму вже досить для наступної стадії, але камінь ще не виріс (час переходу на новий рівень)
    public bool CanTierUp => stages != null && Stage < stages.Count - 1 && ReachedStage > Stage;

    // Розмір (radiusRatio) наступної стадії; на останній повертає поточний
    public float NextStageRatio => stages != null && Stage < stages.Count - 1 ? stages[Stage + 1].radiusRatio : SizeRatio;

    // Прогрес до наступної стадії (0..1), для шкали в UI. На останній стадії = 1
    public float StageProgress
    {
        get
        {
            if (stages == null || Stage >= stages.Count - 1) return 1f;
            float a = stages[Stage].radiusRatio, b = stages[Stage + 1].radiusRatio;
            return Mathf.InverseLerp(a, b, VolumeRatio);
        }
    }

    static readonly RockStage Fallback = new RockStage { name = "—" };
    RockStage Cur => stages != null && stages.Count > 0 ? stages[Mathf.Clamp(Stage, 0, stages.Count - 1)] : Fallback;

    Rigidbody rb;
    SphereCollider col;
    float startRadius, currentRadius;
    float origStartRadius;       // радіус каменя 1-го рівня (не змінюється)
    float baseScale = 1f;        // поточний Level Scale, що вже застосовано
    float startMass, volume, startVolume;
    Vector3 coreBaseScale, coreBaseLocalPos;
    float baseCameraDistance;

    Collider[] buffer;
    readonly List<Transform> attached = new List<Transform>();
    readonly HashSet<Absorbable> seen = new HashSet<Absorbable>();

    Vector3 Center => col.transform.TransformPoint(col.center);

    float MaxScale()
    {
        Vector3 s = col.transform.lossyScale;
        return Mathf.Max(s.x, s.y, s.z);
    }

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        col = GetComponent<SphereCollider>();
        buffer = new Collider[Mathf.Max(256, suckBufferSize)];

        startRadius = col.radius * MaxScale();
        origStartRadius = startRadius;
        currentRadius = startRadius;
        startMass = rb.mass;
        volume = startVolume = 4f / 3f * Mathf.PI * startRadius * startRadius * startRadius;

        if (coreVisual != null)
        {
            coreBaseScale = coreVisual.localScale;
            coreBaseLocalPos = coreVisual.localPosition;
        }
        if (followCamera != null) baseCameraDistance = followCamera.distance;

        UpdateStage(false);

        // розмір цього рівня (для заглушки сцени, що запускається окремо)
        if (!Mathf.Approximately(levelScale, 1f)) SetBaseScale(levelScale);
    }

    // Змінює базовий розмір каменя (множник відносно каменя 1-го рівня), зберігаючи стадію і прогрес.
    // Масштабує радіус, масу, об'єм і прикріплені шматки. Викликається TierTransition при переході на новий рівень.
    public void SetBaseScale(float scale)
    {
        scale = Mathf.Max(0.05f, scale);
        levelScale = scale;
        float k = scale / baseScale;
        if (Mathf.Approximately(k, 1f)) return;

        float prev = currentRadius;
        baseScale = scale;
        startRadius *= k;
        currentRadius *= k;
        float k3 = k * k * k;
        startVolume *= k3;
        volume *= k3;
        startMass *= k3;

        ApplySize();
        if (attached.Count > 0 && prev > 1e-6f) PullAttachedIn(currentRadius / prev);   // шматки на поверхні ростуть разом із каменем
    }

    void Update()
    {
        var kbd = Keyboard.current;

        // N: миттєвий перехід на наступну стадію
        if (allowStageSkipKey && kbd != null && kbd[stageSkipKey].wasPressedThisFrame && !TransitionTakesKey())
            NextStageNow();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // тест прогресу: G додає 30% поточного об'єму (у релізній збірці цього коду немає)
        if (kbd != null && kbd.gKey.wasPressedThisFrame) DebugGrow(0.3f);
#endif
    }

    // В Editor / Development build ту саму кнопку слухає TierTransition. Без цієї перевірки
    // камінь за одне натискання перестрибував би дві стадії
    bool TransitionTakesKey()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        var t = TierTransition.Instance;
        int next = UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex + 1;
        return t != null && t.debugKey == stageSkipKey
               && next < UnityEngine.SceneManagement.SceneManager.sceneCountInBuildSettings;
#else
        return false;
#endif
    }

    // Миттєво піднімає камінь на наступну стадію (розмір і об'єм ставляться одразу).
    // Повертає false, якщо це вже остання стадія.
    public bool NextStageNow()
    {
        if (stages == null || stages.Count == 0 || Stage >= stages.Count - 1) return false;

        float ratio = stages[Stage + 1].radiusRatio;
        SetSizeRatio(ratio);

        if (showDebug) Debug.Log($"[Rock] N: перехід на стадію {Stage + 1}/{StageCount}: {StageName}", this);
        return true;
    }

    // Миттєво ставить розмір (радіус відносно стартового). Об'єм синхронізується з розміром:
    // надлишок над порогом згоряє, щоб після переходу камінь не запускав наступний перехід сам.
    // Це ЄДИНЕ місце, де камінь росте під час гри.
    public void SetSizeRatio(float ratio)
    {
        ratio = Mathf.Max(ratio, 0.01f);
        currentRadius = startRadius * ratio;
        volume = startVolume * ratio * ratio * ratio;
        ApplySize();

        // прикріплені шматки лишаються на поверхні, а не тонуть у більшому камені
        foreach (Transform t in attached)
        {
            if (t == null) continue;
            Vector3 dir = t.position - Center;
            if (dir.magnitude < Radius) t.position = Center + dir.normalized * Radius;
        }
    }

    // Після переходу в нову сцену: прив'язати камінь до камери нової сцени
    public void RebindCamera(FollowCamera cam)
    {
        followCamera = cam;
        if (cam == null) return;
        baseCameraDistance = cam.distance;   // відстань, задана в новій сцені для стартового розміру
        cam.distance = baseCameraDistance * CameraMultiplier();
    }

    // У скільки разів відсунути камеру: залежить від стадії та розміру рівня
    float CameraMultiplier()
    {
        float level = Mathf.Pow(baseScale, 0.9f);
        if (stages == null || stageCameraDistance == null) return level;

        int count = Mathf.Min(stages.Count, stageCameraDistance.Length);
        if (count == 0) return level;

        float ratio = SizeRatio;
        for (int i = 0; i < count - 1; i++)
        {
            float a = stages[i].radiusRatio, b = stages[i + 1].radiusRatio;
            if (ratio < b)
                return level * Mathf.Lerp(stageCameraDistance[i], stageCameraDistance[i + 1],
                                          Mathf.InverseLerp(a, b, ratio));
        }
        return level * stageCameraDistance[count - 1];
    }

    // Тестовий приріст об'єму без всмоктування (для налаштування темпу й перевірки переходу між ярусами)
    public void DebugGrow(float fraction)
    {
        volume += volume * fraction;
    }

    void PullAttachedIn(float ratio)
    {
        Vector3 c = Center;
        for (int i = 0; i < attached.Count; i++)
        {
            Transform t = attached[i];
            if (t == null) continue;
            t.position = c + (t.position - c) * ratio;
        }
    }

    void FixedUpdate()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.eKey.isPressed) Suck();
    }

    void ApplySize()
    {
        float ratio = currentRadius / startRadius;

        col.radius = Radius / MaxScale();
        rb.mass = startMass * ratio * ratio * ratio;   // маса росте разом з об'ємом

        float vis = Radius / origStartRadius;   // розмір відносно каменя 1-го рівня (з урахуванням Level Scale)
        if (coreVisual != null)
        {
            coreVisual.localScale = coreBaseScale * vis;
            // тримаємо центр моделі в центрі колайдера, навіть якщо pivot моделі зміщений
            coreVisual.localPosition = col.center - vis * (col.center - coreBaseLocalPos);
        }

        if (followCamera != null)
            followCamera.distance = baseCameraDistance * CameraMultiplier();

        UpdateStage();
    }

    void UpdateStage(bool notify = true)
    {
        if (stages == null || stages.Count == 0) return;

        float ratio = currentRadius / startRadius;
        int s = 0;
        for (int i = 0; i < stages.Count; i++)
            if (ratio + 0.0001f >= stages[i].radiusRatio) s = i;

        if (s == Stage) return;
        if (s < Stage && !stageCanDrop) return;
        Stage = s;
        if (notify)
        {
            if (showDebug) Debug.Log($"[Rock] Стадія {Stage + 1}/{StageCount}: {StageName} | час {Time.timeSinceLevelLoad:0}с | з'їдено ×{(volume - startVolume) / startVolume:0.0} стартового об'єму | розмір ×{SizeRatio:0.00}", this);
            StageChanged?.Invoke(s);
        }
    }

    void Suck()
    {
        Vector3 center = Center;
        float range = suckRadius * (Radius / origStartRadius);
        int n = Physics.OverlapSphereNonAlloc(center, range, buffer, ~0, QueryTriggerInteraction.Ignore);

        // обробляємо кожен Absorbable один раз (в уламка може бути кілька колайдерів)
        seen.Clear();

        for (int i = 0; i < n; i++)
        {
            Collider c = buffer[i];
            if (c == null) continue;
            var a = c.GetComponentInParent<Absorbable>();
            if (a == null || a.attached) continue;
            if (!seen.Add(a)) continue;
            if (a.volume > volume * maxSizeRatio) continue;   // надто велика фігура поки що

            Rigidbody b = a.GetComponent<Rigidbody>();
            if (b == null) b = a.GetComponentInParent<Rigidbody>();
            if (b == null) continue;

            Vector3 to = center - b.worldCenterOfMass;
            float dist = to.magnitude;
            float reach = Radius + c.bounds.extents.magnitude * 0.6f;

            if (dist <= reach)
            {
                Attach(a, b, center);
                continue;
            }

            // уламок міг заснути або бути кінематичним: будимо, інакше він не полетить
            if (b.isKinematic) b.isKinematic = false;
            if (b.IsSleeping()) b.WakeUp();

            Vector3 wanted = to / Mathf.Max(dist, 1e-4f) * pullSpeed;
            b.linearVelocity = Vector3.MoveTowards(b.linearVelocity, wanted, pullAcceleration * Time.fixedDeltaTime);
        }
    }

    void Attach(Absorbable a, Rigidbody b, Vector3 center)
    {
        a.attached = true;
        Transform t = a.transform;

        // фігура стає на поточну поверхню каменя
        Vector3 dir = t.position - center;
        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Random.onUnitSphere;
        t.position = center + dir * Radius;
        t.SetParent(transform, true);

        // колір для бару беремо ДО OnAbsorbed (воно обнуляє вокселі шматка)
        Color? pieceColor = null;
        var piece = a.GetComponent<VoxelPiece>();
        if (piece != null)
        {
            if (piece.TryGetColor(out Color pc)) pieceColor = pc;
            piece.OnAbsorbed();
        }
        else if (a.hasColor) pieceColor = a.color;

        if (pieceColor.HasValue) PieceAbsorbed?.Invoke(pieceColor.Value);

        foreach (var c in a.GetComponentsInChildren<Collider>()) Destroy(c);
        Destroy(b);

        attached.Add(t);
        while (attached.Count > maxAttached)
        {
            if (attached[0] != null) Destroy(attached[0].gameObject);
            attached.RemoveAt(0);
        }

        // прогрес рівня: камінь НЕ росте, лише накопичується об'єм
        float gainScale = scaleGainWithLevel ? baseScale * baseScale * baseScale : 1f;
        volume += a.volume * volumeGain / AbsorbCostMultiplier * gainScale;
    }

    // Об'єм, нижче якого R не зменшує прогрес: початок найвищої досягнутої стадії (за об'ємом).
    // Для першої стадії це стартовий об'єм.
    float BlastFloorVolume()
    {
        if (!stageFloorOnBlast || stages == null || stages.Count == 0) return startVolume;

        float ratio = Mathf.Pow(volume / startVolume, 1f / 3f);
        int s = 0;
        for (int i = 0; i < stages.Count; i++)
            if (ratio + 0.0001f >= stages[i].radiusRatio) s = i;

        float r = Mathf.Max(1f, stages[s].radiusRatio);
        return startVolume * r * r * r;
    }

    // Віддає частку набраного понад початок поточної стадії (fraction = 0.5 -> половину цього надлишку).
    // Відповідна частка прикріплених шматків відв'язується від каменя і потрапляє в released.
    // Повертає false, якщо камінь уже на межі стадії і віддавати нічого.
    public bool ShedFraction(float fraction, List<Transform> released)
    {
        fraction = Mathf.Clamp01(fraction);

        float floorVolume = BlastFloorVolume();
        float excess = volume - floorVolume;
        if (excess <= startVolume * 0.02f) return false;   // на межі стадії: R більше не діє

        float totalGained = volume - startVolume;           // усе набране (для частки шматків)
        float shed = excess * fraction;

        volume -= shed;

        // шматків відв'язуємо стільки ж, яку частку всього набраного об'єму віддали
        float pieceFraction = totalGained > 1e-6f ? Mathf.Clamp01(shed / totalGained) : fraction;

        attached.RemoveAll(t => t == null);
        int take = Mathf.CeilToInt(attached.Count * pieceFraction);
        for (int i = 0; i < take && attached.Count > 0; i++)
        {
            int idx = Random.Range(0, attached.Count);   // випадкові шматки по всій поверхні
            released.Add(attached[idx]);
            attached.RemoveAt(idx);
        }
        return true;
    }
}