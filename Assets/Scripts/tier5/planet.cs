using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Рівень-планета "як реальна Земля": материки, моря, клімат за широтою, гори, дерева.
// Повісь на порожній GameObject, VoxelWorld і камінь знайдуться самі.
// VoxelWorld має стояти на (0,0,0) з масштабом 1. FloorGenerator і VillageGenerator у цій сцені вимкни.
//
//  * Уся кора генерується ОДИН РАЗ на старті (від полюса, де стартує камінь, і далі).
//    Камінь ставиться над північним полюсом і ЖОРСТКО заморожується (щокадру повертається на місце),
//    на екрані відсотки. Потім камінь може котитись будь-де.
//  * На старті автоматично додаються PlanetRockController (на камінь) і PlanetCamera (на Main Camera), якщо їх нема.
//  * ОСНОВА (Bedrock): гладка куля з SphereCollider і земляною текстурою. Каменем не ламається.
//  * КОРА: шар справжніх вокселів. Зверху шар біому, під ним земля (бруд), глибше земля з камінням.
//  * МОРЕ: прозора водяна куля. Біля берегів піщане мілководдя. У воді камінь сповільнюється.
//  * КЛІМАТ: за широтою + шум вологості: сніг, тундра, ліс, трава, савана, пустеля, джунглі, гори.
//  * КРАЇНИ: діаграма Вороного, на межах гравійна смуга.
//  * ДЕРЕВА: вокселні, ростуть радіально від центру планети.
//  * ГРАВІТАЦІЯ радіальна: до центру планети. Діє і на камінь, і на уламки (VoxelPiece).
//    Для уламків окремі налаштування: множник сили, опір води, частота пошуку нових уламків.
//    Уламки, що вже заснули (лежать на землі), не чіпаються, щоб фізика не рахувала їх щокадру.
//  * ЦІЛІСНІСТЬ КОРИ (Integrity01): під час генерації вибирається кілька тисяч вокселів верхніх шарів кори,
//    потім повільно перевіряється, скільки з них ще стоять. PixelTubeBar на рівні-планеті показує це значення:
//    бар повний, поки кора ціла, і зменшується, коли камінь її ламає.
//  * ВИБУХ: SampleForExplosion віддає PlanetExplosion рельєф і кольори планети для шматків, що розлітаються.
//
// РОЗМІР ПЛАНЕТИ:
//   1) Size From Rock вимкнено: радіус = Bedrock Radius (у вокселях) * Planet Size Multiplier.
//   2) Size From Rock увімкнено: радіус = Planet Radius In Rocks * радіус каменя цього рівня * Planet Size Multiplier.
//   Результат обмежується Max Bedrock Radius (кількість вокселів росте як куб радіуса).
// Усі розміри у ВОКСЕЛЯХ. Висота світу потрібна приблизно 2 * (Bedrock + Crust + TreeMargin).
// ВАЖЛИВО: значення в Inspector перекриває значення за замовчуванням у коді.
public class PlanetGenerator : MonoBehaviour
{
    [Header("Зв'язки")]
    public VoxelWorld world;
    public int seed = 4004;

    [Header("Розмір планети")]
    [Tooltip("Загальний множник розміру планети (працює в обох режимах). 1 = без змін, 0.5 = удвічі менша, 2 = удвічі більша")]
    [Range(0.2f, 5f)] public float planetSizeMultiplier = 1f;
    [Tooltip("Увімкнено: радіус планети рахується від розміру каменя (Planet Radius In Rocks). Вимкнено: береться Bedrock Radius")]
    public bool sizeFromRock = false;
    [Tooltip("Радіус планети в радіусах каменя (лише коли Size From Rock увімкнено). Менше = менша планета, камінь відносно неї більший")]
    public float planetRadiusInRocks = 12f;
    [Tooltip("Радіус незламної основи у вокселях (коли Size From Rock вимкнено). Мінімум 40")]
    public int bedrockRadius = 100;
    [Tooltip("Запобіжник: більше цього радіуса (у вокселях) планета не буде. Кількість вокселів росте як куб радіуса")]
    public int maxBedrockRadius = 300;

    [Header("Планета (у вокселях)")]
    [Tooltip("Максимальна товщина вокселної кори над основою. Менше = менше вокселів і колайдерів, а отже менше лагів")]
    public int crustMax = 10;
    [Tooltip("Запас висоти над корою для дерев")]
    public int treeMargin = 9;
    [Tooltip("Висота води над основою (у вокселях). Суша має товщину більшу за це")]
    public float seaHeight = 2.2f;
    [Tooltip("Більше = більше моря (Земля ~ 0.54)")]
    [Range(0.3f, 0.7f)] public float seaLevel = 0.54f;
    [Tooltip("Розмір материків (більше = дрібніші)")]
    public float continentFreq = 1.7f;
    [Tooltip("Частота пагорбів і гір")]
    public float hillFreq = 8f;
    public int countryCount = 14;
    [Tooltip("Ширина смуги кордону (на одиничній кулі)")]
    public float borderWidth = 0.025f;

    [Header("Дерева")]
    public bool trees = true;
    [Range(0f, 3f)] public float treeDensity = 1f;

    [Header("Гравітація (камінь)")]
    [Tooltip("Прискорення до центру планети, м/с²")]
    public float gravity = 30f;
    [Tooltip("Опір води для каменя")]
    public float waterDrag = 1.5f;
    [Range(0f, 2f)] public float friction = 0.6f;

    [Header("Гравітація (уламки)")]
    [Tooltip("Притягувати уламки (VoxelPiece) до центру планети")]
    public bool pieceGravity = true;
    [Tooltip("Множник гравітації уламків відносно гравітації каменя (1 = така сама)")]
    [Range(0f, 3f)] public float pieceGravityMul = 1f;
    [Tooltip("Опір води для уламків")]
    public float pieceWaterDrag = 3f;
    [Tooltip("Як часто (сек) шукати нові уламки. Менше = швидше підхоплює, але важче")]
    [Range(0.02f, 1f)] public float pieceScanInterval = 0.25f;
    [Tooltip("Уламки далі за цю відстань від центру планети (у радіусах основи) не чіпаємо. 0 = без обмеження")]
    public float pieceMaxDistanceRadii = 0f;
    [Tooltip("Поріг сну уламків (більше = засинають швидше, менше навантаження на фізику). 0 = не чіпати")]
    public float pieceSleepThreshold = 0.05f;

    [Header("Цілісність кори (для бару)")]
    [Tooltip("Скільки верхніх шарів кори враховується (0 = лише поверхня). Глибокі шари камінь майже не ламає")]
    public int integritySampleDepth = 2;
    [Tooltip("Скільки вокселів вибираємо для підрахунку цілісності")]
    public int integritySamples = 4000;
    [Tooltip("Скільки вибраних вокселів перевіряємо за кадр")]
    public int integrityScanPerFrame = 150;

    [Header("Генерація")]
    public int blockSize = 24;
    [Tooltip("Скільки мс на кадр можна витрачати на генерацію")]
    public float frameBudgetMs = 30f;
    public bool freezeRockWhileLoading = true;
    public bool showProgress = true;
    [Tooltip("Поставити камінь над північним полюсом перед генерацією")]
    public bool placeRockAtStart = true;
    [Tooltip("Автоматично додати PlanetRockController і PlanetCamera, якщо їх нема")]
    public bool autoSetup = true;

    [Header("Вигляд")]
    public Color waterColor = new Color(0.15f, 0.45f, 0.85f, 0.72f);
    public int textureResolution = 32;

    // ---------- біоми ----------
    const int GRASS = 0, DESERT = 1, SNOW = 2, FOREST = 3, SAVANNA = 4, TUNDRA = 5, JUNGLE = 6, MOUNTAIN = 7;
    const int BIOMES = 8;

    // ---------- стан ----------

    struct VoxelOp { public Vector3Int pos; public byte id; }
    struct Col { public bool sea, shallow, border, beach; public int biome; public float thick, treeP; }

    readonly List<VoxelOp> ops = new List<VoxelOp>();

    float vs;
    int Rb, B;
    Vector3 C;                       // центр планети у вокселях
    Vector3 off1, off2;
    Vector3[] seeds;

    RockAbsorber rock;
    Rigidbody rb;
    bool rockWasKinematic;
    bool frozen;
    Transform lockT;
    Vector3 lockPos;
    Quaternion lockRot;
    float nextRockSearch;

    // уламки
    readonly List<Rigidbody> pieceBodies = new List<Rigidbody>();
    readonly HashSet<Rigidbody> pieceSet = new HashSet<Rigidbody>();
    readonly Dictionary<VoxelPiece, Rigidbody> pieceRbCache = new Dictionary<VoxelPiece, Rigidbody>();
    readonly HashSet<Rigidbody> sleepConfigured = new HashSet<Rigidbody>();
    float nextPieceScan;

    // цілісність кори: вибірка вокселів верхніх шарів (резервуарна вибірка)
    Vector3Int[] sampleList;
    bool[] sampleAlive;
    int sampleCount, sampleSeen, sampleAliveCount, sampleTotal, sampleCursor;
    System.Random sampleRng;
    byte[] sampleIds;                                   // колір (id) кожного вибраного вокселя
    byte[] surfIds = new byte[512];                     // кольори саме ПОВЕРХНІ планети (для бару)
    int surfCount, surfSeen;
    readonly Dictionary<byte, Color32> idColor = new Dictionary<byte, Color32>();

    byte[][] topSets, soilSets, leafSets;
    byte[] stoneSet, sandSet, borderSet, trunkSet;

    // ---------- публічне ----------

    public bool Ready { get; private set; }
    public float Progress { get; private set; }

    // 1 = кора ціла, менше = камінь її ламає. До кінця генерації завжди 1
    public float Integrity01
    {
        get { return Ready && sampleTotal > 0 ? Mathf.Clamp01(sampleAliveCount / (float)sampleTotal) : 1f; }
    }

    // Випадковий колір із самої планети: переважно поверхня (трава, пісок, сніг, гори), трохи землі під нею.
    // Бар використовує його, щоб мати ту саму розцветку, що й планета
    public Color RandomCrustColor()
    {
        bool have = false;
        byte id = 0;
        if (surfCount > 0 && (sampleCount == 0 || Random.value < 0.8f))
        {
            id = surfIds[Random.Range(0, surfCount)];
            have = true;
        }
        else if (sampleCount > 0 && sampleIds != null)
        {
            id = sampleIds[Random.Range(0, sampleCount)];
            have = true;
        }
        else if (topSets != null && topSets[GRASS] != null)
        {
            byte[] a = Random.value < 0.6f ? topSets[GRASS] : soilSets[GRASS];
            id = a[Random.Range(0, a.Length)];
            have = true;
        }
        if (have && idColor.TryGetValue(id, out Color32 c))
            return new Color(c.r / 255f, c.g / 255f, c.b / 255f, 1f);
        return new Color(0.42f, 0.62f, 0.28f, 1f);
    }

    public Vector3 CenterWorld
    {
        get { return world != null ? world.transform.TransformPoint(C * vs) : transform.position; }
    }

    // Куди "вгору" у цій точці світу (від центру планети). Потрібно камері й керуванню каменя
    public Vector3 UpAt(Vector3 worldPos)
    {
        return (worldPos - CenterWorld).normalized;
    }

    // Північний полюс: сюди став камінь на старті (там завжди суша першої країни)
    public Vector3 StartPoint
    {
        get
        {
            if (world == null || vs <= 0f) return transform.position;
            return world.transform.TransformPoint((C + Vector3.up * (Rb + crustMax + 1)) * vs);
        }
    }

    // ---------- для вибуху планети ----------

    Color IdToColor(byte id)
    {
        Color32 c;
        if (idColor.TryGetValue(id, out c)) return new Color(c.r / 255f, c.g / 255f, c.b / 255f, 1f);
        return new Color(0.42f, 0.62f, 0.28f, 1f);
    }

    // Для PlanetExplosion: що лежить у напрямку dir від центру планети.
    // thickVoxels = висота поверхні над основою у вокселях; top/soil/stone = кольори верхнього шару, ґрунту й каменю
    public void SampleForExplosion(Vector3 dir, int hash, out float thickVoxels, out Color top, out Color soil, out Color stone)
    {
        if (topSets == null)
        {
            thickVoxels = 3f;
            top = soil = stone = new Color(0.42f, 0.62f, 0.28f, 1f);
            return;
        }

        Col c = Sample(dir.normalized);
        stone = IdToColor(Pick(stoneSet, hash));

        if (c.sea && !c.shallow)
        {
            thickVoxels = seaHeight;
            soil = IdToColor(Pick(soilSets[GRASS], hash));
            // темніша, менш насичена вода: океан не має світитися яскраво-бірюзовим на шматках
            Color w = new Color(waterColor.r, waterColor.g, waterColor.b, 1f) * 0.45f;
            top = Color.Lerp(soil, w, 0.55f);
            top.a = 1f;
            return;
        }

        thickVoxels = c.thick;
        if (c.border) top = IdToColor(Pick(borderSet, hash));
        else if (c.beach) top = IdToColor(Pick(sandSet, hash));
        else top = IdToColor(Pick(topSets[c.biome], hash));
        soil = IdToColor(Pick(soilSets[c.biome], hash));
    }

    // ---------- розмір ----------

    // Камінь для розрахунку розміру: заглушка цієї сцени (вона має правильний розмір рівня).
    // Перенесений з попереднього рівня камінь живе в DontDestroyOnLoad і ще може мати старий розмір.
    RockAbsorber PickRockForSize()
    {
        RockAbsorber best = null;
        foreach (var r in FindObjectsByType<RockAbsorber>(FindObjectsSortMode.None))
        {
            if (r == null) continue;
            bool carried = r.gameObject.scene.name == "DontDestroyOnLoad";
            if (!carried) return r;
            if (best == null) best = r;
        }
        return best;
    }

    int ComputeBedrockRadius()
    {
        float r = bedrockRadius;

        if (sizeFromRock)
        {
            RockAbsorber ra = PickRockForSize();
            if (ra != null && vs > 0f)
                r = Mathf.Max(0.1f, planetRadiusInRocks) * ra.StartRadius / vs;
            else
                Debug.LogWarning("[PlanetGenerator] Size From Rock: камінь не знайдено, беру Bedrock Radius", this);
        }

        r *= Mathf.Max(0.05f, planetSizeMultiplier);
        int result = Mathf.Clamp(Mathf.RoundToInt(r), 40, Mathf.Max(40, maxBedrockRadius));

        if (Mathf.RoundToInt(r) > maxBedrockRadius)
            Debug.LogWarning("[PlanetGenerator] Радіус " + Mathf.RoundToInt(r) + " більший за Max Bedrock Radius, обмежено до " + result, this);
        Debug.Log("[PlanetGenerator] Радіус основи: " + result + " вокселів (" + (result * vs).ToString("0.0") + " м)", this);
        return result;
    }

    // ---------- старт ----------

    void Start()
    {
        if (world == null) world = FindFirstObjectByType<VoxelWorld>();
        if (world == null)
        {
            Debug.LogWarning("[PlanetGenerator] Не знайдено VoxelWorld", this);
            enabled = false;
            return;
        }
        world.voxelGround = false;
        sampleRng = new System.Random(seed + 77);

        vs = world.voxelSize;
        Rb = ComputeBedrockRadius();
        B = Mathf.Max(8, blockSize);
        C = new Vector3(0.5f, Rb + crustMax + Mathf.Max(0, treeMargin) + 2.5f, 0.5f);

        var g = new System.Random(seed);
        off1 = new Vector3((float)g.NextDouble(), (float)g.NextDouble(), (float)g.NextDouble()) * 100f;
        off2 = new Vector3((float)g.NextDouble(), (float)g.NextDouble(), (float)g.NextDouble()) * 100f;

        // країни: рівномірні точки на кулі (спіраль Фібоначчі) з легким зсувом; країна 0 біля північного полюса
        int n = Mathf.Max(3, countryCount);
        seeds = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            float y = 1f - 2f * (i + 0.5f) / n;
            float r = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
            float phi = i * 2.39996f + (float)g.NextDouble() * 0.5f;
            Vector3 p = new Vector3(r * Mathf.Cos(phi), y, r * Mathf.Sin(phi));
            p += new Vector3((float)g.NextDouble() - 0.5f, (float)g.NextDouble() - 0.5f, (float)g.NextDouble() - 0.5f) * 0.25f;
            seeds[i] = p.normalized;
        }

        InitColors();
        BuildBedrock();
        BuildWater();
        StartCoroutine(Generate());
    }

    byte Cl(int r, int g, int b)
    {
        var col = new Color32((byte)r, (byte)g, (byte)b, 255);
        byte id = world.GetOrAddColor(col);
        idColor[id] = col;   // запам'ятовуємо справжній колір id (для бару)
        return id;
    }

    void InitColors()
    {
        topSets = new byte[BIOMES][];
        soilSets = new byte[BIOMES][];
        leafSets = new byte[BIOMES][];

        // верхній шар
        topSets[GRASS]    = new[] { Cl(95, 160, 70), Cl(110, 175, 80), Cl(80, 140, 62) };
        topSets[DESERT]   = new[] { Cl(222, 196, 130), Cl(212, 184, 118), Cl(230, 206, 142) };
        topSets[SNOW]     = new[] { Cl(245, 247, 250), Cl(232, 238, 244), Cl(250, 251, 252) };
        topSets[FOREST]   = new[] { Cl(62, 125, 55), Cl(55, 110, 48), Cl(70, 135, 60) };
        topSets[SAVANNA]  = new[] { Cl(170, 170, 80), Cl(158, 160, 72), Cl(180, 176, 92) };
        topSets[TUNDRA]   = new[] { Cl(130, 140, 110), Cl(120, 128, 100), Cl(140, 148, 120) };
        topSets[JUNGLE]   = new[] { Cl(40, 130, 50), Cl(34, 115, 44), Cl(50, 145, 58) };
        topSets[MOUNTAIN] = new[] { Cl(140, 138, 134), Cl(120, 118, 116), Cl(155, 152, 148) };

        // земля (бруд) під верхнім шаром
        soilSets[GRASS]    = new[] { Cl(128, 100, 70), Cl(120, 94, 66), Cl(112, 86, 60) };
        soilSets[DESERT]   = new[] { Cl(196, 164, 106), Cl(184, 152, 96) };
        soilSets[SNOW]     = new[] { Cl(120, 100, 84), Cl(110, 92, 78) };
        soilSets[FOREST]   = new[] { Cl(104, 78, 54), Cl(96, 72, 50), Cl(112, 86, 60) };
        soilSets[SAVANNA]  = new[] { Cl(140, 106, 70), Cl(130, 98, 64) };
        soilSets[TUNDRA]   = new[] { Cl(110, 96, 80), Cl(102, 88, 74) };
        soilSets[JUNGLE]   = new[] { Cl(92, 66, 44), Cl(84, 60, 40), Cl(100, 72, 48) };
        soilSets[MOUNTAIN] = new[] { Cl(112, 110, 106), Cl(100, 98, 96) };

        // листя дерев
        leafSets[GRASS]   = new[] { Cl(70, 140, 60), Cl(60, 125, 52) };
        leafSets[FOREST]  = new[] { Cl(40, 105, 45), Cl(34, 92, 40), Cl(190, 130, 40) };
        leafSets[SAVANNA] = new[] { Cl(120, 140, 56), Cl(108, 128, 50) };
        leafSets[TUNDRA]  = new[] { Cl(36, 86, 60), Cl(30, 76, 52) };
        leafSets[JUNGLE]  = new[] { Cl(28, 120, 44), Cl(22, 104, 38), Cl(36, 134, 50) };

        stoneSet = new[] { Cl(150, 150, 146), Cl(124, 124, 120), Cl(104, 104, 102) };
        sandSet = new[] { Cl(226, 206, 150), Cl(214, 192, 134) };
        borderSet = new[] { Cl(110, 96, 78), Cl(120, 106, 88) };
        trunkSet = new[] { Cl(98, 70, 42), Cl(88, 62, 38) };
    }

    // ---------- основа й море ----------

    Mesh SphereMesh(float radius, int seg, int rings)
    {
        var verts = new Vector3[(seg + 1) * (rings + 1)];
        var norms = new Vector3[verts.Length];
        var uvs = new Vector2[verts.Length];
        for (int i = 0; i <= rings; i++)
        {
            float th = Mathf.PI * i / rings;
            for (int j = 0; j <= seg; j++)
            {
                float ph = 2f * Mathf.PI * j / seg;
                Vector3 v = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                int k = i * (seg + 1) + j;
                verts[k] = v * radius;
                norms[k] = v;
                uvs[k] = new Vector2((float)j / seg, (float)i / rings);
            }
        }
        var tris = new int[seg * rings * 6];
        int t = 0;
        for (int i = 0; i < rings; i++)
        for (int j = 0; j < seg; j++)
        {
            int a = i * (seg + 1) + j, b = a + seg + 1;
            // передня грань дивиться НАЗОВНІ
            tris[t++] = a; tris[t++] = a + 1; tris[t++] = b;
            tris[t++] = a + 1; tris[t++] = b + 1; tris[t++] = b;
        }
        var m = new Mesh { name = "PlanetSphere" };
        m.indexFormat = IndexFormat.UInt32;
        m.vertices = verts;
        m.normals = norms;
        m.uv = uvs;
        m.triangles = tris;
        m.RecalculateBounds();
        return m;
    }

    void BuildBedrock()
    {
        float R = Rb * vs;
        var go = new GameObject("Bedrock");
        go.transform.SetParent(transform, false);
        go.transform.position = CenterWorld;

        go.AddComponent<MeshFilter>().sharedMesh = SphereMesh(R * 0.9995f, 128, 64);
        var rend = go.AddComponent<MeshRenderer>();
        rend.sharedMaterial = BedrockMaterial();
        rend.shadowCastingMode = ShadowCastingMode.Off;

        // гладкий колайдер: ідеальна куля, камінь по ній котиться без рифлення
        var sc = go.AddComponent<SphereCollider>();
        sc.radius = R;
        sc.sharedMaterial = new PhysicsMaterial("Bedrock")
        {
            dynamicFriction = friction,
            staticFriction = friction,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Average,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
    }

    Material BedrockMaterial()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) lit = Shader.Find("Standard");
        var m = new Material(lit) { name = "BedrockMat" };

        // піксельна текстура: переважно земля, трохи каміння (видно, коли кору зламано)
        int n = Mathf.Max(8, textureResolution);
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
        var rng = new System.Random(seed + 5);
        var px = new Color[n * n];
        Color[] pal =
        {
            new Color32(128, 100, 70, 255), new Color32(120, 94, 66, 255), new Color32(110, 84, 58, 255),
            new Color32(100, 76, 52, 255), new Color32(136, 108, 76, 255), new Color32(124, 124, 120, 255),
            new Color32(104, 104, 102, 255)
        };
        for (int i = 0; i < px.Length; i++) px[i] = pal[rng.Next(pal.Length)];
        tex.SetPixels(px);
        tex.Apply(true);

        // тайлінг росте разом із радіусом, щоб розмір «зерна» не залежав від розміру планети (було 140x70 при радіусі 200)
        float tileU = Rb * 0.7f;
        Vector2 tiling = new Vector2(tileU, tileU * 0.5f);

        if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", tiling); }
        if (m.HasProperty("_MainTex")) { m.SetTexture("_MainTex", tex); m.SetTextureScale("_MainTex", tiling); }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
        return m;
    }

    void BuildWater()
    {
        float R = (Rb + seaHeight) * vs;
        var go = new GameObject("Sea");
        go.transform.SetParent(transform, false);
        go.transform.position = CenterWorld;
        go.AddComponent<MeshFilter>().sharedMesh = SphereMesh(R, 128, 64);
        var rend = go.AddComponent<MeshRenderer>();
        rend.sharedMaterial = WaterMaterial();
        rend.shadowCastingMode = ShadowCastingMode.Off;
        rend.receiveShadows = false;
        // колайдера немає: камінь заходить у воду
    }

    Material WaterMaterial()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        var m = new Material(lit != null ? lit : Shader.Find("Standard")) { name = "SeaMat" };
        if (lit != null)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            m.SetColor("_BaseColor", waterColor);
            m.SetFloat("_Smoothness", 0.6f);
        }
        return m;
    }

    // ---------- шум ----------

    float N3(Vector3 p)
    {
        int xi = Mathf.FloorToInt(p.x), yi = Mathf.FloorToInt(p.y), zi = Mathf.FloorToInt(p.z);
        float fx = p.x - xi, fy = p.y - yi, fz = p.z - zi;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
        float c000 = H(xi, yi, zi), c100 = H(xi + 1, yi, zi), c010 = H(xi, yi + 1, zi), c110 = H(xi + 1, yi + 1, zi);
        float c001 = H(xi, yi, zi + 1), c101 = H(xi + 1, yi, zi + 1), c011 = H(xi, yi + 1, zi + 1), c111 = H(xi + 1, yi + 1, zi + 1);
        float x00 = Mathf.Lerp(c000, c100, fx), x10 = Mathf.Lerp(c010, c110, fx);
        float x01 = Mathf.Lerp(c001, c101, fx), x11 = Mathf.Lerp(c011, c111, fx);
        return Mathf.Lerp(Mathf.Lerp(x00, x10, fy), Mathf.Lerp(x01, x11, fy), fz);
    }

    float H(int x, int y, int z) { return Hash01(x + seed, y, z); }

    float Fbm(Vector3 p) { return N3(p) * 0.55f + N3(p * 2.03f) * 0.30f + N3(p * 4.1f) * 0.15f; }

    // ---------- карта планети ----------

    // Що лежить у напрямку n (одиничний вектор від центру)
    Col Sample(Vector3 n)
    {
        var c = new Col();
        float land = Fbm(n * continentFreq + off1);
        land += Mathf.Clamp01((n.y - 0.93f) / 0.05f) * 0.6f;      // біля північного полюса завжди суша
        if (land < seaLevel)
        {
            c.sea = true;
            if (land > seaLevel - 0.04f)                            // піщане мілководдя біля берега
            {
                c.shallow = true;
                c.beach = true;
                c.biome = DESERT;
                c.thick = 1.6f;
            }
            return c;
        }

        // країни (для кордонів)
        float d1 = 9f, d2 = 9f;
        for (int i = 0; i < seeds.Length; i++)
        {
            float d = (n - seeds[i]).magnitude;
            if (d < d1) { d2 = d1; d1 = d; }
            else if (d < d2) d2 = d;
        }
        c.border = (d2 - d1) < borderWidth;

        // рельєф
        float coast = Mathf.Clamp01((land - seaLevel) / 0.05f);
        float hills = Fbm(n * hillFreq + off2);
        float rel = Mathf.Clamp01((hills - 0.35f) / 0.4f);
        c.thick = 2.6f + coast * (1.2f + rel * (crustMax - 3.8f));
        c.beach = c.thick < 3.4f;

        // клімат: широта + шум температури й вологості
        float lat = Mathf.Abs(n.y);
        float tn = Fbm(n * 2.3f + off1 * 0.7f) - 0.5f;
        float m = Fbm(n * 3.1f + off2 * 0.5f);
        float latN = Mathf.Clamp01(lat + tn * 0.25f);

        int biome;
        if (latN > 0.82f) biome = SNOW;
        else if (latN > 0.65f) biome = m > 0.47f ? FOREST : TUNDRA;
        else if (latN > 0.40f) biome = m > 0.50f ? FOREST : GRASS;
        else if (latN > 0.18f) biome = m < 0.45f ? DESERT : (m < 0.55f ? SAVANNA : GRASS);
        else biome = m > 0.50f ? JUNGLE : SAVANNA;

        if (rel > 0.88f) biome = SNOW;                              // засніжені піки
        else if (rel > 0.6f && biome != SNOW) biome = MOUNTAIN;     // кам'яні гори
        if (n.y < -0.85f) biome = SNOW;                             // південний полюс
        if (n.y > 0.93f) biome = GRASS;                             // стартова країна зелена
        c.biome = biome;

        // густота дерев
        float tp = 0f;
        switch (biome)
        {
            case FOREST:  tp = 0.030f; break;
            case JUNGLE:  tp = 0.045f; break;
            case GRASS:   tp = 0.004f; break;
            case SAVANNA: tp = 0.003f; break;
            case TUNDRA:  tp = 0.006f; break;
        }
        if (n.y > 0.90f) tp = 0f;
        c.treeP = tp * treeDensity;
        return c;
    }

    // ---------- повна генерація один раз ----------

    IEnumerator Generate()
    {
        for (int i = 0; i < 4; i++) yield return null;

        FindRock();
        if (rock != null)
        {
            if (placeRockAtStart) PlaceRockAtStart();
            if (autoSetup) AutoSetup();
        }
        Freeze(true);

        // усі блоки, що зачіпають кору
        float outer = Rb + crustMax + B;
        float inner = Rb - B;
        int lo = Mathf.FloorToInt((-outer) / B) - 1;
        int hi = Mathf.CeilToInt(outer / B) + 1;
        int cx = Mathf.FloorToInt(C.x / B), cy = Mathf.FloorToInt(C.y / B), cz = Mathf.FloorToInt(C.z / B);

        var list = new List<Vector3Int>();
        var dist = new Dictionary<Vector3Int, float>();
        Vector3 startV = C + Vector3.up * (Rb + crustMax + 1);
        for (int dz = lo; dz <= hi; dz++)
        for (int dy = lo; dy <= hi; dy++)
        for (int dx = lo; dx <= hi; dx++)
        {
            var b = new Vector3Int(cx + dx, cy + dy, cz + dz);
            Vector3 bc = new Vector3(b.x + 0.5f, b.y + 0.5f, b.z + 0.5f) * B;
            float dr = (bc - C).magnitude;
            if (dr > outer || dr < inner) continue;
            list.Add(b);
            dist[b] = (bc - startV).sqrMagnitude;
        }
        // спершу блоки біля старту, далі назовні
        list.Sort((a, b) => dist[a].CompareTo(dist[b]));

        var sw = new System.Diagnostics.Stopwatch();
        sw.Start();
        int total = Mathf.Max(1, list.Count);

        for (int bi = 0; bi < list.Count; bi++)
        {
            BuildBlock(list[bi]);

            int cnt = 0;
            for (int idx = 0; idx < ops.Count; idx++)
            {
                VoxelOp op = ops[idx];
                if (world.GetVoxel(op.pos) == 0) world.SetVoxel(op.pos, op.id);
                if ((++cnt & 1023) == 0 && sw.ElapsedMilliseconds > frameBudgetMs)
                {
                    yield return null;
                    sw.Restart();
                }
            }
            ops.Clear();

            Progress = (bi + 1f) / total;
            if (sw.ElapsedMilliseconds > frameBudgetMs)
            {
                yield return null;
                sw.Restart();
            }
        }

        Progress = 1f;
        FinalizeIntegrity();   // рахуємо, скільки вибраних вокселів кори реально стоїть (до першого удару каменя)
        Ready = true;
        FindRock();
        Freeze(false);
    }

    void FindRock()
    {
        if (rock == null)
        {
            rock = FindFirstObjectByType<RockAbsorber>();
            if (rock == null) return;
        }
        if (rb == null)
        {
            rb = rock.GetComponentInParent<Rigidbody>();
            if (rb == null) rb = rock.GetComponentInChildren<Rigidbody>();
            if (rb != null) rb.useGravity = false;
        }
    }

    // ставимо камінь над північним полюсом (над поверхнею, щоб не застряг у вокселях)
    void PlaceRockAtStart()
    {
        float lift = Rb + crustMax + 1f + rock.Radius / vs + 2f;
        Vector3 target = world.transform.TransformPoint((C + Vector3.up * lift) * vs);
        Vector3 delta = target - rock.WorldCenter;

        Transform t = rb != null ? rb.transform : rock.transform;
        t.position += delta;
        if (rb != null && !rb.isKinematic)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
        Physics.SyncTransforms();
    }

    // додаємо керування й камеру, якщо їх нема в сцені
    void AutoSetup()
    {
        if (FindFirstObjectByType<PlanetRockController>() == null)
        {
            GameObject host = rb != null ? rb.gameObject : rock.gameObject;
            host.AddComponent<PlanetRockController>();
        }
        if (FindFirstObjectByType<PlanetCamera>() == null && Camera.main != null)
        {
            Camera.main.gameObject.AddComponent<PlanetCamera>();
        }
    }

    // на час генерації камінь стоїть на місці: kinematic + щокадру повертається на запам'ятану позицію
    void Freeze(bool on)
    {
        if (!freezeRockWhileLoading) return;

        if (on && !frozen)
        {
            if (rock == null) return;
            lockT = rb != null ? rb.transform : rock.transform;
            lockPos = lockT.position;
            lockRot = lockT.rotation;

            if (rb != null)
            {
                rockWasKinematic = rb.isKinematic;
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
            }
            frozen = true;
        }
        else if (!on && frozen)
        {
            frozen = false;
            if (rb != null)
            {
                rb.isKinematic = rockWasKinematic;
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.WakeUp();
                }
            }
        }
    }

    void HoldFrozen()
    {
        if (!frozen || lockT == null) return;
        lockT.position = lockPos;
        lockT.rotation = lockRot;
    }

    void Update()
    {
        HoldFrozen();
        UpdateIntegrity();
    }

    void LateUpdate() { HoldFrozen(); }

    // ---------- цілісність кори ----------

    // Резервуарна вибірка: з усіх вокселів верхніх шарів лишається рівномірна випадкова вибірка розміром integritySamples
    void Reserve(Vector3Int p, byte id)
    {
        if (sampleList == null)
        {
            int cap = Mathf.Max(100, integritySamples);
            sampleList = new Vector3Int[cap];
            sampleIds = new byte[cap];
        }
        sampleSeen++;
        if (sampleCount < sampleList.Length)
        {
            sampleList[sampleCount] = p;
            sampleIds[sampleCount] = id;
            sampleCount++;
        }
        else
        {
            int j = sampleRng.Next(sampleSeen);
            if (j < sampleList.Length) { sampleList[j] = p; sampleIds[j] = id; }
        }
    }

    // Вибірка кольорів лише верхнього шару (те, що видно на планеті зверху)
    void ReserveSurface(byte id)
    {
        surfSeen++;
        if (surfCount < surfIds.Length) surfIds[surfCount++] = id;
        else
        {
            int j = sampleRng.Next(surfSeen);
            if (j < surfIds.Length) surfIds[j] = id;
        }
    }

    // Після генерації: запам'ятовуємо, які з вибраних вокселів стоять (це і є 100%)
    void FinalizeIntegrity()
    {
        sampleAlive = new bool[sampleCount];
        sampleAliveCount = 0;
        for (int i = 0; i < sampleCount; i++)
        {
            bool a = world.GetVoxel(sampleList[i]) != 0;
            sampleAlive[i] = a;
            if (a) sampleAliveCount++;
        }
        sampleTotal = sampleAliveCount;
    }

    // Повільно перевіряє вибрані вокселі по колу (integrityScanPerFrame за кадр)
    void UpdateIntegrity()
    {
        if (!Ready || sampleAlive == null || sampleCount == 0) return;
        int n = Mathf.Min(sampleCount, Mathf.Max(1, integrityScanPerFrame));
        for (int k = 0; k < n; k++)
        {
            int i = sampleCursor;
            sampleCursor = (sampleCursor + 1) % sampleCount;
            bool a = world.GetVoxel(sampleList[i]) != 0;
            if (a == sampleAlive[i]) continue;
            sampleAlive[i] = a;
            sampleAliveCount += a ? 1 : -1;
        }
    }

    void BuildBlock(Vector3Int b)
    {
        int x0 = b.x * B, y0 = b.y * B, z0 = b.z * B;
        for (int z = z0; z < z0 + B; z++)
        for (int y = y0; y < y0 + B; y++)
        for (int x = x0; x < x0 + B; x++)
        {
            Vector3 p = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) - C;
            float d = p.magnitude;
            float h = d - Rb;
            if (h < -0.5f || h > crustMax) continue;

            Vector3 n = p / d;
            Col c = Sample(n);
            if (c.sea && !c.shallow) continue;    // глибокий океан: лише дно (основа) і вода
            if (h >= c.thick) continue;

            int depth = h < 0f ? 99 : Mathf.FloorToInt(c.thick - h);
            byte id;
            if (depth == 0)
            {
                if (c.border) id = Pick(borderSet, Hash(x, y, z));
                else if (c.beach) id = Pick(sandSet, Hash(x, y, z));
                else id = Pick(topSets[c.biome], Hash(x, y, z));

                if (trees && !c.border && !c.beach && c.treeP > 0f && Hash01(x, y + 7, z) < c.treeP)
                    PlaceTree(n, d, c.biome, Hash(x, 5, z));
            }
            else if (c.shallow)
            {
                id = Pick(sandSet, Hash(x, 3, z));
            }
            else if (depth <= 3)
            {
                // шари землі (бруд) одразу під поверхнею
                id = Pick(soilSets[c.biome], Hash(x, 2, z));
            }
            else
            {
                // глибше: земля з камінцями
                id = Hash01(x, y, z) < 0.35f ? Pick(stoneSet, Hash(x, 1, z)) : Pick(soilSets[c.biome], Hash(x, 2, z));
            }
            ops.Add(new VoxelOp { pos = new Vector3Int(x, y, z), id = id });

            // верхні шари кори (над основою) беремо у вибірку цілісності
            if (h >= 0f && depth <= integritySampleDepth) Reserve(new Vector3Int(x, y, z), id);
            if (h >= 0f && depth == 0) ReserveSurface(id);
        }
    }

    // Дерево: стовбур вздовж радіуса планети, крона кулькою
    void PlaceTree(Vector3 n, float d, int biome, int hash)
    {
        int th = 3 + ((hash & 0x7fffffff) % 3);
        if (biome == JUNGLE) th += 2;
        if (biome == SAVANNA) th = 3;

        for (int t = 1; t <= th; t++)
        {
            Vector3 q = C + n * (d + t);
            ops.Add(new VoxelOp
            {
                pos = new Vector3Int(Mathf.FloorToInt(q.x), Mathf.FloorToInt(q.y), Mathf.FloorToInt(q.z)),
                id = Pick(trunkSet, hash + t)
            });
        }

        byte[] leaves = leafSets[biome] ?? leafSets[GRASS];
        Vector3 top = C + n * (d + th);
        Vector3Int tc = new Vector3Int(Mathf.FloorToInt(top.x), Mathf.FloorToInt(top.y), Mathf.FloorToInt(top.z));
        int rr = biome == SAVANNA ? 3 : 2;
        for (int dz = -rr; dz <= rr; dz++)
        for (int dy = -rr; dy <= rr; dy++)
        for (int dx = -rr; dx <= rr; dx++)
        {
            if (dx * dx + dy * dy + dz * dz > rr * rr + 1) continue;
            var pos = new Vector3Int(tc.x + dx, tc.y + dy, tc.z + dz);
            ops.Add(new VoxelOp { pos = pos, id = Pick(leaves, Hash(pos.x, pos.y, pos.z)) });
        }
    }

    // ---------- фізика: радіальна гравітація ----------

    void FixedUpdate()
    {
        HoldFrozen();

        // уламки: притягуємо до центру планети (незалежно від каменя)
        if (pieceGravity) ApplyPieceGravity();

        if (rock == null || rb == null)
        {
            // пошук каменя не частіше ніж раз на пів секунди (FindFirstObjectByType дорогий)
            if (Time.time >= nextRockSearch)
            {
                nextRockSearch = Time.time + 0.5f;
                FindRock();
            }
            if (rock == null || rb == null) return;
        }
        if (!rb.gameObject.activeInHierarchy) return;   // камінь вимкнено (фінальна синематика)
        if (rb.useGravity) rb.useGravity = false;
        if (rb.isKinematic) return;

        Vector3 to = CenterWorld - rb.worldCenterOfMass;
        float dist = to.magnitude;
        if (dist < 0.01f) return;
        rb.AddForce(to / dist * gravity, ForceMode.Acceleration);

        // у воді камінь сповільнюється
        float waterR = (Rb + seaHeight) * vs;
        if (dist < waterR + rock.Radius * 0.5f)
            rb.AddForce(-rb.linearVelocity * waterDrag, ForceMode.Acceleration);
    }

    // Знаходить усі VoxelPiece у сцені й запам'ятовує їхні Rigidbody (раз на pieceScanInterval).
    // Rigidbody уламка береться з кешу, GetComponent викликається лише для нових
    void RefreshPieces()
    {
        pieceBodies.Clear();
        pieceSet.Clear();

        VoxelPiece[] all = FindObjectsByType<VoxelPiece>(FindObjectsSortMode.None);

        // кеш не повинен рости без меж (знищені уламки лишаються ключами)
        if (pieceRbCache.Count > all.Length * 2 + 512) pieceRbCache.Clear();
        if (sleepConfigured.Count > all.Length * 2 + 2048) sleepConfigured.Clear();

        for (int i = 0; i < all.Length; i++)
        {
            VoxelPiece vp = all[i];
            if (!pieceRbCache.TryGetValue(vp, out Rigidbody prb))
            {
                prb = vp.GetComponent<Rigidbody>();
                if (prb == null) prb = vp.GetComponentInParent<Rigidbody>();
                pieceRbCache[vp] = prb;
            }
            if (prb == null || prb == rb) continue;
            if (!pieceSet.Add(prb)) continue;

            pieceBodies.Add(prb);
            ConfigureSleep(prb);
        }
    }

    // Вищий поріг сну: уламки на землі швидше "засинають" і перестають навантажувати фізику
    void ConfigureSleep(Rigidbody p)
    {
        if (pieceSleepThreshold <= 0f) return;
        if (sleepConfigured.Add(p)) p.sleepThreshold = pieceSleepThreshold;
    }

    void ApplyPieceGravity()
    {
        if (world == null || vs <= 0f) return;

        if (Time.time >= nextPieceScan)
        {
            nextPieceScan = Time.time + pieceScanInterval;
            RefreshPieces();
        }

        Vector3 center = CenterWorld;
        float waterR = (Rb + seaHeight) * vs;
        float maxD = pieceMaxDistanceRadii > 0f ? pieceMaxDistanceRadii * Rb * vs : float.MaxValue;
        float g = gravity * pieceGravityMul;

        for (int i = pieceBodies.Count - 1; i >= 0; i--)
        {
            Rigidbody p = pieceBodies[i];
            if (p == null) { pieceBodies.RemoveAt(i); continue; }   // уламок всмоктало/знищено
            PullToCenter(p, center, waterR, maxD, g);
        }

        // дрібні уламки від ударів (пул VoxelWorld): теж падають до центру планети, а не вниз по -Y
        Rigidbody[] debris = world.DebrisBodies;
        if (debris != null)
            for (int i = 0; i < debris.Length; i++)
            {
                Rigidbody d = debris[i];
                if (d == null) continue;
                ConfigureSleep(d);
                PullToCenter(d, center, waterR, maxD, g);
            }
    }

    void PullToCenter(Rigidbody p, Vector3 center, float waterR, float maxD, float g)
    {
        // заснулі уламки не чіпаємо: AddForce будив би їх щокадру й вони ніколи не відпочивали б
        if (p.isKinematic || p.IsSleeping()) return;
        if (p.useGravity) p.useGravity = false;                      // прибираємо глобальну гравітацію Unity

        Vector3 to = center - p.worldCenterOfMass;
        float dist = to.magnitude;
        if (dist < 0.01f || dist > maxD) return;

        p.AddForce(to / dist * g, ForceMode.Acceleration);

        // у воді уламки теж сповільнюються
        if (pieceWaterDrag > 0f && dist < waterR)
            p.AddForce(-p.linearVelocity * pieceWaterDrag, ForceMode.Acceleration);
    }

    // ---------- екран завантаження ----------

    void OnGUI()
    {
        if (Ready || !showProgress) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 28, alignment = TextAnchor.MiddleCenter };
        style.normal.textColor = Color.white;
        GUI.Label(new Rect(0, Screen.height * 0.45f, Screen.width, 60f),
            "Генерація планети " + Mathf.RoundToInt(Progress * 100f) + "%", style);
    }

    // ---------- допоміжне ----------

    static byte Pick(byte[] set, int h)
    {
        return set[(h & 0x7fffffff) % set.Length];
    }

    static int Hash(int a, int b, int c)
    {
        unchecked
        {
            int h = (a * 73856093) ^ (b * 19349663) ^ (c * 83492791);
            h ^= h >> 13;
            h *= 0x5bd1e995;
            h ^= h >> 15;
            return h;
        }
    }

    static float Hash01(int x, int y, int z)
    {
        return (Hash(x, y, z) & 0xFFFF) / 65535f;
    }
}