using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Повісь на камінь (разом з RockAbsorber). Кнопка R: камінь віддає частину того, що з'їв.
// Він меншає, а відповідна частка шматків з поверхні спочатку крутиться навколо нього,
// а потім розлітається в усі боки і ламає воксельний світ
// (кожен шматок при ударі вибиває кулю вокселів, як і сам камінь).
[RequireComponent(typeof(Rigidbody), typeof(RockAbsorber))]
public class RockBlast : MonoBehaviour
{
    [Header("Викид (кнопка R)")]
    [Tooltip("Яку частку набраного віддавати (0.5 = половину)")]
    [Range(0.05f, 1f)] public float shedFraction = 0.5f;
    [Tooltip("Кулдаун R, секунд. Саме стільки опускається плашка на кнопці")]
    public float cooldown = 5f;
    public float minSpeed = 12f;
    public float maxSpeed = 26f;
    [Tooltip("Розкид напрямку від радіального (0 = строго від центру каменя)")]
    [Range(0f, 1f)] public float scatter = 0.35f;
    [Tooltip("Додатковий підкид угору, щоб шматки розліталися й дугою")]
    [Range(0f, 1f)] public float upBias = 0.25f;
    [Tooltip("Яку частку швидкості каменя успадковують шматки")]
    [Range(0f, 1f)] public float inheritVelocity = 0.5f;
    public float pieceMass = 1.5f;
    public float pieceLifetime = 12f;
    [Tooltip("Скільки секунд шматок не можна знову всмоктати (щоб не влетів назад одразу)")]
    public float pickupDelay = 1.5f;

    [Header("Кружляння перед вибухом")]
    [Tooltip("Скільки секунд шматки крутяться навколо каменя")]
    [Range(0.1f, 1.5f)] public float orbitDuration = 1.5f;
    [Tooltip("Скільки обертів зробить шматок за цей час")]
    public float orbitTurns = 2f;
    [Tooltip("У скільки разів шматки відсуваються від центру під час кружляння")]
    public float orbitRadiusMultiplier = 1.4f;
    [Tooltip("Додатковий відступ орбіти в метрах")]
    public float orbitExtraRadius = 0.6f;
    [Tooltip("Наскільки напрямок вильоту зберігає закрутку (0 = строго від центру)")]
    [Range(0f, 1f)] public float swirlKeep = 0.5f;

    [Header("Руйнування шматками")]
    [Tooltip("Якщо порожньо, береться з VoxelDestroyer на цьому ж камені")]
    public VoxelWorld world;
    [Tooltip("Мінімальна швидкість У стіну, при якій шматок щось ламає")]
    public float minImpactSpeed = 4f;
    public float baseRadius = 0.6f;
    [Tooltip("Скільки радіуса додає кожен м/с швидкості")]
    public float radiusPerSpeed = 0.04f;
    public float maxRadius = 2.5f;
    [Tooltip("Скільки разів шматок може пробити стіну, перш ніж зникне")]
    public int maxHits = 3;
    [Range(0f, 1f)] public float speedKeep = 0.8f;

    // R справді щось віддала
    public event System.Action Blasted;
    // R натиснули, але вона не спрацювала (кулдаун або камінь на межі стадії)
    public event System.Action Denied;

    // Скільки кулдауну лишилось: 1 = щойно вистрілили, 0 = готово
    public float CooldownLeft01
    {
        get
        {
            if (cooldown <= 0f) return 0f;
            return Mathf.Clamp01((nextTime - Time.time) / cooldown);
        }
    }
    public bool IsReady => Time.time >= nextTime;

    // стан одного шматка, поки він кружляє
    struct Orbiter
    {
        public Transform piece;
        public Vector3 startDir;
        public float startDistance;
        public Vector3 axis;
    }

    Rigidbody rb;
    RockAbsorber absorber;
    Collider rockCollider;
    float nextTime;
    bool readyPending;   // чекаємо кінця кулдауну, щоб просигналити
    readonly List<Transform> released = new List<Transform>();

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        absorber = GetComponent<RockAbsorber>();
        rockCollider = GetComponent<Collider>();

        if (world == null)
        {
            var destroyer = GetComponent<VoxelDestroyer>();
            if (destroyer != null) world = destroyer.world;
        }
    }

    void Update()
    {
        // кулдаун щойно скінчився: один раз граємо сигнал "R знову активна"
        if (readyPending && IsReady)
        {
            readyPending = false;
            if (SoundManager.Instance != null) SoundManager.Instance.PlayBlastReady();
        }

        var kb = Keyboard.current;
        if (kb != null && kb.rKey.wasPressedThisFrame)
            TryBlast();
    }

    // Те саме, що натискання R. Викликай з екранної кнопки (мобільна версія)
    public bool TryBlast()
    {
        if (!enabled) return false;   // під час переходу між рівнями R вимкнена
        if (!IsReady || !Blast())
        {
            Denied?.Invoke();
            return false;
        }
        return true;
    }

    bool Blast()
    {
        released.Clear();
        Vector3 center = absorber.WorldCenter;

        if (!absorber.ShedFraction(shedFraction, released)) return false;   // нічого віддавати: кулдаун не запускається
        nextTime = Time.time + cooldown;
        readyPending = true;

        var orbiters = new List<Orbiter>(released.Count);
        foreach (Transform t in released)
            if (t != null) orbiters.Add(PrepareOrbit(t, center));
        released.Clear();

        StartCoroutine(OrbitThenLaunch(orbiters));

        Blasted?.Invoke();
        return true;
    }

    Orbiter PrepareOrbit(Transform t, Vector3 center)
    {
        t.SetParent(null, true);

        // поки кружляє, камінь не може його знову всмоктати
        var absorbable = t.GetComponent<Absorbable>();
        if (absorbable != null) absorbable.attached = true;

        Vector3 offset = t.position - center;
        float distance = offset.magnitude;
        Vector3 dir = distance > 1e-3f ? offset / distance : Random.onUnitSphere;

        // вісь перпендикулярна до напрямку на шматок і якомога ближча до вертикалі
        Vector3 axis = Vector3.ProjectOnPlane(Vector3.up, dir);
        if (axis.sqrMagnitude < 1e-4f) axis = Vector3.ProjectOnPlane(Vector3.right, dir);

        return new Orbiter { piece = t, startDir = dir, startDistance = distance, axis = axis.normalized };
    }

    IEnumerator OrbitThenLaunch(List<Orbiter> orbiters)
    {
        float duration = Mathf.Min(orbitDuration, 1.5f);
        float elapsed = 0f;

        // один звук на всю анімацію, стартує разом із кружлянням
        if (SoundManager.Instance != null) SoundManager.Instance.PlayOrbit();

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float k = Mathf.Clamp01(elapsed / duration);

            // закрутка прискорюється перед вибухом
            float angle = orbitTurns * 360f * (0.4f * k + 0.6f * k * k);
            // за першу третину часу шматки плавно виходять на орбіту
            float spread = Mathf.SmoothStep(0f, 1f, k * 3f);
            Vector3 center = absorber.WorldCenter;   // камінь котиться, орбіта їде за ним

            foreach (Orbiter o in orbiters)
            {
                if (o.piece == null) continue;

                float target = o.startDistance * orbitRadiusMultiplier + orbitExtraRadius;
                float distance = Mathf.Lerp(o.startDistance, target, spread);
                Vector3 dir = Quaternion.AngleAxis(angle, o.axis) * o.startDir;

                // не даємо шматку зайти всередину стіни чи підлоги
                if (world != null
                    && Physics.Raycast(center, dir, out RaycastHit hit, distance, ~0, QueryTriggerInteraction.Ignore)
                    && hit.collider.GetComponentInParent<VoxelWorld>() == world)
                    distance = Mathf.Max(0f, hit.distance - 0.1f);

                o.piece.position = center + dir * distance;
                o.piece.Rotate(o.axis, 540f * Time.deltaTime, Space.World);
            }

            yield return null;
        }

        Vector3 launchCenter = absorber.WorldCenter;
        foreach (Orbiter o in orbiters)
            if (o.piece != null) Launch(o.piece, launchCenter, o.axis);
    }

    void Launch(Transform t, Vector3 center, Vector3 orbitAxis)
    {
        // напрямок: від центру каменя + закрутка + випадковий розкид + трохи вгору
        Vector3 dir = t.position - center;
        dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Random.onUnitSphere;
        Vector3 tangent = Vector3.Cross(orbitAxis, dir).normalized;
        dir = (dir + tangent * swirlKeep + Random.onUnitSphere * scatter + Vector3.up * upBias).normalized;

        // колайдер по межах моделі шматка
        var box = t.gameObject.AddComponent<BoxCollider>();
        var mf = t.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            box.center = mf.sharedMesh.bounds.center;
            box.size = Vector3.Max(mf.sharedMesh.bounds.size, Vector3.one * 0.05f);
        }
        if (rockCollider != null) Physics.IgnoreCollision(box, rockCollider, true);

        var body = t.gameObject.AddComponent<Rigidbody>();
        body.mass = pieceMass;   // >= 1, тож шматки ламають і падаючі шматки конструкцій
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.linearVelocity = dir * Random.Range(minSpeed, maxSpeed) + rb.linearVelocity * inheritVelocity;
        body.angularVelocity = Random.insideUnitSphere * 8f;

        var p = t.gameObject.AddComponent<ShedProjectile>();
        p.world = world;
        p.minImpactSpeed = minImpactSpeed;
        p.baseRadius = baseRadius;
        p.radiusPerSpeed = radiusPerSpeed;
        p.maxRadius = maxRadius;
        p.hitsLeft = maxHits;
        p.radiusMultiplier = absorber.DestroyRadiusMultiplier;
        p.speedKeep = speedKeep;
        p.lifetime = pieceLifetime;
        p.pickupDelay = pickupDelay;
    }
}

// Додається до кожного викинутого шматка автоматично.
public class ShedProjectile : MonoBehaviour
{
    [HideInInspector] public VoxelWorld world;
    [HideInInspector] public float minImpactSpeed, baseRadius, radiusPerSpeed, maxRadius, speedKeep;
    [HideInInspector] public int hitsLeft;
    [HideInInspector] public float radiusMultiplier = 1f;
    [HideInInspector] public float lifetime, pickupDelay;

    Rigidbody rb;
    Absorbable absorbable;
    Vector3 lastVelocity;
    float spawnTime, lastHitTime;
    bool pickable;
    readonly List<VoxelWorld.RemovedVoxel> removed = new List<VoxelWorld.RemovedVoxel>();

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        absorbable = GetComponent<Absorbable>();
        spawnTime = Time.time;
        lastVelocity = rb != null ? rb.linearVelocity : Vector3.zero;

        // поки летить, камінь не може його знову всмоктати
        if (absorbable != null) absorbable.attached = true;
    }

    void FixedUpdate()
    {
        if (rb != null) lastVelocity = rb.linearVelocity;   // швидкість до зіткнення
    }

    void Update()
    {
        if (!pickable && Time.time - spawnTime >= pickupDelay)
        {
            pickable = true;
            if (absorbable != null) absorbable.attached = false;
        }

        // камінь знову всмоктав шматок: він став дитиною каменя, більше не снаряд
        if (pickable && transform.parent != null)
        {
            Destroy(this);
            return;
        }

        if (Time.time - spawnTime > lifetime) Destroy(gameObject);
    }

    void OnCollisionEnter(Collision c)
    {
        if (world == null || hitsLeft <= 0 || rb == null) return;
        if (Time.time - lastHitTime < 0.05f) return;
        if (c.collider.GetComponentInParent<VoxelWorld>() != world) return;

        ContactPoint cp = c.GetContact(0);

        // тільки швидкість У стіну: ковзання вздовж стіни нічого не ламає
        float impact = Mathf.Abs(Vector3.Dot(lastVelocity, cp.normal));
        if (impact < minImpactSpeed) return;

        float radius = Mathf.Min(maxRadius, baseRadius + impact * radiusPerSpeed) * radiusMultiplier;
        Vector3 center = cp.point - cp.normal * (radius * 0.5f);   // трохи углиб стіни

        removed.Clear();
        int n = world.DestroySphere(center, radius, removed);
        if (n == 0) return;

        lastHitTime = Time.time;
        world.SpawnDebris(removed, center, lastVelocity);
        rb.linearVelocity = lastVelocity * speedKeep;   // пробиває, а не зупиняється

        hitsLeft--;
        if (hitsLeft <= 0) Destroy(gameObject);
    }
}