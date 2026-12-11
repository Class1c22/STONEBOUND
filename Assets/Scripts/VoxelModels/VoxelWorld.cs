using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Зберігає всі чанки, палітру кольорів і відповідає за руйнування.
// Став на порожній об'єкт у позиції (0,0,0) з масштабом (1,1,1).
public class VoxelWorld : MonoBehaviour
{
    public const int ChunkSize = 16;

    [Header("Налаштування")]
    [Tooltip("Розмір одного вокселя в метрах")]
    public float voxelSize = 0.25f;
    [Tooltip("Необов'язково: будь-який URP/Lit матеріал. Якщо порожньо, створюється автоматично")]
    public Material voxelMaterial;

    [Header("Відламані шматки")]
    [Tooltip("Шматки, що ні з чим не з'єднані із землею, відриваються і падають")]
    public bool detachFloating = true;
    [Tooltip("Наскільки далеко (у вокселях) конструкція може триматися «на вазі» без опори знизу. " +
             "0 = найсуворіша гравітація: тримається лише те, під чим є суцільний стовпчик вокселів до землі. " +
             "Більше = міцніші арки й навіси. ВАЖЛИВО: у вже доданому на сцену компоненті значення з інспектора " +
             "має пріоритет над цим, тому змінюй його там")]
    public int maxOverhang = 2;
    [Tooltip("Якщо вимкнено, шматок, що висів у повітрі ще до руйнування (не через удар), лишається висіти. " +
             "Увімкнено = будь-що без опори падає, звідки б воно не взялося")]
    public bool fallEvenIfAlreadyFloating = true;
    [Tooltip("Один раз після старту перевірити весь світ: усе, що висить у повітрі, одразу падає")]
    public bool settleOnStart = true;
    [Tooltip("Якщо шматок більший за це число вокселів, він вважається міцним і не падає (захист від лагів)")]
    public int maxPieceVoxels = 100000;
    [Tooltip("Скільки падаючих шматків живе одночасно (найстаріші зникають)")]
    public int maxPieces = 80;

    [Header("Падіння шматків")]
    [Tooltip("Мінімальна швидкість удару, при якій шматок ламається. 2.5 м/с = падіння з ~30 см, тобто ламається майже завжди")]
    public float pieceBreakSpeed = 2.5f;
    public float pieceBreakBaseRadius = 0.4f;
    [Tooltip("Скільки радіуса додає розмір шматка (більший шматок ламається сильніше)")]
    public float pieceBreakSizeFactor = 0.15f;
    [Tooltip("Скільки радіуса додає кожен м/с швидкості удару")]
    public float pieceBreakRadiusPerSpeed = 0.05f;
    public float pieceBreakMaxRadius = 2f;
    [Tooltip("Яку частку радіуса шматок ламає у воксельному світі, у який врізався (0 = не ламає)")]
    [Range(0f, 1f)] public float pieceWorldDamage = 0.6f;

    [Header("Уламки")]
    [Tooltip("Розмір пулу уламків (найстаріші використовуються повторно)")]
    public int maxDebris = 300;
    [Tooltip("Яка частка вибитих вокселів стає уламками (0.1 = кожен 10-й). Більше шкоди = більше уламків")]
    [Range(0f, 1f)] public float debrisFraction = 0.1f;
    [Tooltip("Мінімум уламків за один удар, навіть якщо шкода мала")]
    public int minDebrisPerHit = 3;
    [Tooltip("Стеля уламків за один удар (захист від просадки FPS)")]
    public int maxDebrisPerHit = 120;
    public float debrisScale = 0.9f;
    public float debrisSpread = 4f;

    [Header("Продуктивність")]
    [Tooltip("Скільки мілісекунд на кадр можна витратити на перебудову чанків, зачеплених руйнуванням. " +
             "Решта чанків добудується в наступних кадрах (удар розтягується на кілька кадрів замість одного стрибка). " +
             "Завжди перебудовується хоча б один чанк за кадр. 0 = усе одразу, як раніше")]
    public float maxRebuildMs = 6f;

    [Header("Ґрунт (воксельна земля)")]
    [Tooltip("Вмикається автоматично, коли MountainMapGenerator насипає воксельну землю нижче y = 0. " +
             "Тоді вокселі з y < 0 це земля, а не споруда: вони не беруть участі в перевірці обвалу, " +
             "а споруда на y = 0 тримається, поки під нею лишається земля")]
    public bool voxelGround = false;
    [Tooltip("Яка частка уламків із землі лишається (0.3 = 30%). Менше = камінь менше росте від копання землі")]
    [Range(0f, 1f)] public float groundDebrisChance = 0.3f;
    [Tooltip("Наскільки далеко (у вокселях) земля може нависати над ямою без опори знизу. Більше нависання осипається")]
    public int groundOverhang = 2;
    [Tooltip("Нижній шар воксельної землі. Задає MountainMapGenerator. Нижче нього основа, що не ламається")]
    public int groundBottomY = -6;

    public struct RemovedVoxel
    {
        public Vector3 position;
        public byte id;
    }

    readonly Dictionary<Vector3Int, VoxelChunk> chunks = new Dictionary<Vector3Int, VoxelChunk>();
    readonly HashSet<VoxelChunk> dirty = new HashSet<VoxelChunk>();
    // чанки, які зачепило руйнування: перебудовуються з бюджетом часу на кадр, щоб не було просідання FPS
    readonly HashSet<VoxelChunk> dirtySpread = new HashSet<VoxelChunk>();
    readonly List<VoxelChunk> rebuildBuf = new List<VoxelChunk>();
    Vector3 lastDestroyCenter;
    readonly List<Vector3Int> removedGridBuf = new List<Vector3Int>();
    readonly List<Vector3Int> seedGridBuf = new List<Vector3Int>();
    readonly List<GameObject> pieces = new List<GameObject>();
    Rigidbody[] debrisPool;
    // Пул уламків (елементи можуть бути null). Потрібен PlanetGenerator, щоб притягувати уламки до центру планети
    public Rigidbody[] DebrisBodies => debrisPool;
    int debrisIndex;
    Material debrisMaterial;
    MaterialPropertyBlock debrisBlock;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    readonly Color32[] palette = new Color32[256];
    readonly Dictionary<uint, byte> paletteLookup = new Dictionary<uint, byte>();
    int paletteCount;
    bool paletteDirty = true;
    Texture2D paletteTexture;

    public Material RuntimeMaterial { get; private set; }

    static readonly Vector3Int[] Dirs =
    {
        new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0),
        new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
        new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),
    };

    void Start()
    {
        if (settleOnStart && detachFloating) StartCoroutine(SettleRoutine());
    }

    IEnumerator SettleRoutine()
    {
        // чекаємо, поки білдери (VoxelTestBuilder, LoadVox...) розставлять вокселі у своєму Start
        yield return null;
        yield return null;
        SettleAll();
    }

    void Awake()
    {
        // палітра-текстура: піксель i = колір з індексом i
        paletteTexture = new Texture2D(256, 1, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        for (int i = 0; i < 256; i++) palette[i] = new Color32(255, 0, 255, 255);

        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        RuntimeMaterial = voxelMaterial != null ? new Material(voxelMaterial) : new Material(lit);
        RuntimeMaterial.SetTexture("_BaseMap", paletteTexture);
        RuntimeMaterial.SetColor("_BaseColor", Color.white);
        RuntimeMaterial.SetFloat("_Smoothness", 0f);
    }

    // ---------- палітра ----------

    public byte GetOrAddColor(Color32 c)
    {
        uint key = (uint)(c.r | (c.g << 8) | (c.b << 16));
        if (paletteLookup.TryGetValue(key, out byte existing)) return existing;
        if (paletteCount >= 255) return 255;

        paletteCount++;
        palette[paletteCount] = new Color32(c.r, c.g, c.b, 255);
        paletteLookup[key] = (byte)paletteCount;
        paletteDirty = true;
        return (byte)paletteCount;
    }

    public Color32 GetColor(byte id) => palette[id];

    // ---------- координати ----------

    static int FloorDiv(int a, int b)
    {
        int q = a / b;
        if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
        return q;
    }

    public static Vector3Int ToChunkCoord(Vector3Int g) =>
        new Vector3Int(FloorDiv(g.x, ChunkSize), FloorDiv(g.y, ChunkSize), FloorDiv(g.z, ChunkSize));

    // ---------- доступ до вокселів ----------

    public byte GetVoxel(Vector3Int g)
    {
        Vector3Int cc = ToChunkCoord(g);
        if (!chunks.TryGetValue(cc, out VoxelChunk chunk)) return 0;
        Vector3Int l = g - cc * ChunkSize;
        return chunk.Get(l.x, l.y, l.z);
    }

    public void SetVoxel(Vector3Int g, byte id)
    {
        Vector3Int cc = ToChunkCoord(g);
        if (!chunks.TryGetValue(cc, out VoxelChunk chunk))
        {
            if (id == 0) return;
            chunk = CreateChunk(cc);
        }
        Vector3Int l = g - cc * ChunkSize;
        chunk.Set(l.x, l.y, l.z, id);
        dirty.Add(chunk);
    }

    VoxelChunk CreateChunk(Vector3Int cc)
    {
        var go = new GameObject($"Chunk {cc.x}_{cc.y}_{cc.z}");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(cc.x, cc.y, cc.z) * (ChunkSize * voxelSize);

        var chunk = go.AddComponent<VoxelChunk>();
        chunk.Init(this, cc);
        chunks[cc] = chunk;
        return chunk;
    }

    public void FillBox(Vector3Int min, Vector3Int size, byte id)
    {
        for (int z = 0; z < size.z; z++)
        for (int y = 0; y < size.y; y++)
        for (int x = 0; x < size.x; x++)
            SetVoxel(min + new Vector3Int(x, y, z), id);
    }

    // ---------- руйнування ----------

    // Видаляє всі вокселі в кулі. Повертає кількість видалених.
    public int DestroySphere(Vector3 worldCenter, float worldRadius, List<RemovedVoxel> removed = null)
    {
        Vector3 c = transform.InverseTransformPoint(worldCenter) / voxelSize;   // у координатах вокселів
        float r = worldRadius / voxelSize;
        float r2 = r * r;

        int minX = Mathf.FloorToInt(c.x - r), maxX = Mathf.FloorToInt(c.x + r);
        int minY = Mathf.FloorToInt(c.y - r), maxY = Mathf.FloorToInt(c.y + r);
        int minZ = Mathf.FloorToInt(c.z - r), maxZ = Mathf.FloorToInt(c.z + r);

        Matrix4x4 toWorld = transform.localToWorldMatrix;
        lastDestroyCenter = worldCenter;

        // Вокселі, що можуть межувати з ЦІЛИМ вокселем (лише вони потрібні для перевірки обвалу):
        // сусід на відстані 1 лишається цілим, тільки якщо центр цього вокселя далі за r - 1 від центра кулі
        float inner = r - 1.01f;
        float inner2 = inner > 0f ? inner * inner : -1f;

        int count = 0;
        var removedGrid = removedGridBuf;
        var seeds = seedGridBuf;
        removedGrid.Clear();
        seeds.Clear();

        Vector3Int cachedCC = default;
        VoxelChunk cachedChunk = null;
        bool haveCache = false, cacheMarked = false;

        for (int z = minZ; z <= maxZ; z++)
        {
            float dz = z + 0.5f - c.z;
            float rz = r2 - dz * dz;
            if (rz < 0f) continue;
            for (int y = minY; y <= maxY; y++)
            {
                float dy = y + 0.5f - c.y;
                float rzy = rz - dy * dy;
                if (rzy < 0f) continue;

                // діапазон x усередині кулі на цьому рядку (замість перебору всього куба)
                float w = Mathf.Sqrt(rzy);
                int x0 = Mathf.CeilToInt(c.x - 0.5f - w);
                int x1 = Mathf.FloorToInt(c.x - 0.5f + w);

                for (int x = x0; x <= x1; x++)
                {
                    Vector3Int g = new Vector3Int(x, y, z);
                    Vector3Int cc = ToChunkCoord(g);
                    if (!haveCache || cc != cachedCC)
                    {
                        haveCache = true;
                        cachedCC = cc;
                        cacheMarked = false;
                        chunks.TryGetValue(cc, out cachedChunk);
                    }
                    if (cachedChunk == null) continue;

                    Vector3Int l = g - cc * ChunkSize;
                    byte id = cachedChunk.Get(l.x, l.y, l.z);
                    if (id == 0) continue;

                    cachedChunk.Set(l.x, l.y, l.z, 0);
                    if (!cacheMarked) { dirtySpread.Add(cachedChunk); cacheMarked = true; }
                    count++;
                    removedGrid.Add(g);

                    float dx = x + 0.5f - c.x;
                    if (dx * dx + dy * dy + dz * dz > inner2) seeds.Add(g);

                    if (removed != null)
                        removed.Add(new RemovedVoxel
                        {
                            position = toWorld.MultiplyPoint3x4(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * voxelSize),
                            id = id
                        });

                    // якщо воксель на краю чанка, відкриваються грані сусіднього чанка
                    // (внутрішні вокселі, а це майже всі, пропускаємо одразу)
                    if (l.x != 0 && l.y != 0 && l.z != 0 &&
                        l.x != ChunkSize - 1 && l.y != ChunkSize - 1 && l.z != ChunkSize - 1) continue;
                    for (int i = 0; i < 6; i++)
                    {
                        Vector3Int ncc = ToChunkCoord(g + Dirs[i]);
                        if (ncc != cc && chunks.TryGetValue(ncc, out VoxelChunk neighbor))
                            dirtySpread.Add(neighbor);
                    }
                }
            }
        }

        // спочатку осипається земля без опори: її вокселі додаються до removedGrid,
        // щоб споруди над ними теж перевірилися на обвал
        if (detachFloating && voxelGround && count > 0)
        {
            int before = removedGrid.Count;
            CollapseGround(removedGrid);
            for (int i = before; i < removedGrid.Count; i++) seeds.Add(removedGrid[i]);
        }

        if (detachFloating && count > 0)
            DetachFloating(seeds, removedGrid);

        return count;
    }

    // ---------- відламані шматки ----------

    // Перевіряє, чи тримаються вокселі біля місця руйнування, з урахуванням гравітації.
    // Опора йде від землі (y = 0): вгору вона передається без втрат, а вбік і вниз
    // згасає за maxOverhang вокселів. Групи, що втратили опору через це руйнування, падають.
    void DetachFloating(List<Vector3Int> seeds, List<Vector3Int> allRemoved)
    {
        // 1. збираємо вокселі споруди, пов'язані з місцем руйнування.
        //    Воксель-опора (земля, y = 0) додається в набір, але крізь нього не йдемо: інакше обхід
        //    розтікався б по всій підлозі / дорогах світу (до maxPieceVoxels вокселів на КОЖЕН удар).
        //    Результат той самий: опора від кореня все одно береться з самого кореня.
        var after = new HashSet<Vector3Int>();
        var queue = new Queue<Vector3Int>();
        foreach (var g in seeds)
            for (int i = 0; i < 6; i++)
            {
                Vector3Int n = g + Dirs[i];
                if (IsGroundCell(n) || GetVoxel(n) == 0 || !after.Add(n)) continue;
                if (IsRoot(n)) continue;

                queue.Enqueue(n);
                while (queue.Count > 0)
                {
                    Vector3Int p = queue.Dequeue();
                    for (int j = 0; j < 6; j++)
                    {
                        Vector3Int m = p + Dirs[j];
                        if (IsGroundCell(m) || GetVoxel(m) == 0 || !after.Add(m)) continue;
                        if (!IsRoot(m)) queue.Enqueue(m);
                    }
                    if (after.Count > maxPieceVoxels) return;   // надто велика споруда, не перевіряємо
                }
            }
        if (after.Count == 0) return;

        // 2. опора після руйнування. Опора ДО руйнування потрібна лише коли fallEvenIfAlreadyFloating вимкнено,
        //    тож за замовчуванням другий розрахунок і копія набору не робляться
        Dictionary<Vector3Int, int> supportBefore = null;
        if (!fallEvenIfAlreadyFloating)
        {
            var before = new HashSet<Vector3Int>(after);
            foreach (var g in allRemoved) before.Add(g);
            supportBefore = ComputeSupport(before);
        }
        var supportAfter = ComputeSupport(after);

        // 3. вокселі, що тепер висять у повітрі
        var unsupported = new HashSet<Vector3Int>();
        foreach (var g in after)
            if (supportAfter[g] < 0) unsupported.Add(g);
        if (unsupported.Count == 0) return;

        // 4. ділимо їх на окремі шматки; падають ті, що раніше трималися
        //    (те, що висіло в повітрі ще до удару, наприклад задумане автором, лишається)
        var islands = new List<HashSet<Vector3Int>>();
        var seen = new HashSet<Vector3Int>();
        foreach (var start in unsupported)
        {
            if (!seen.Add(start)) continue;

            var island = new HashSet<Vector3Int> { start };
            queue.Enqueue(start);
            bool lostSupport = false;
            while (queue.Count > 0)
            {
                Vector3Int p = queue.Dequeue();
                if (supportBefore != null && supportBefore[p] >= 0) lostSupport = true;
                for (int j = 0; j < 6; j++)
                {
                    Vector3Int m = p + Dirs[j];
                    if (unsupported.Contains(m) && seen.Add(m))
                    {
                        island.Add(m);
                        queue.Enqueue(m);
                    }
                }
            }
            if (lostSupport || fallEvenIfAlreadyFloating) islands.Add(island);
        }

        foreach (var island in islands) CreatePiece(island);
    }

    // Перевіряє ВЕСЬ світ: кожен воксель без опори (з урахуванням maxOverhang) відривається і падає.
    // Можна викликати вручну, наприклад після того, як ти розставив вокселі кодом.
    public void SettleAll()
    {
        if (!detachFloating) return;

        // 1. усі непорожні вокселі світу (воксельна земля не рахується)
        var all = new HashSet<Vector3Int>();
        foreach (var kv in chunks)
        {
            Vector3Int baseG = kv.Key * ChunkSize;
            VoxelChunk chunk = kv.Value;
            for (int z = 0; z < ChunkSize; z++)
            for (int y = 0; y < ChunkSize; y++)
            for (int x = 0; x < ChunkSize; x++)
            {
                if (chunk.Get(x, y, z) == 0) continue;
                Vector3Int g = baseG + new Vector3Int(x, y, z);
                if (!IsGroundCell(g)) all.Add(g);
            }
        }
        if (all.Count == 0) return;

        // 2. що висить у повітрі
        var support = ComputeSupport(all);
        var unsupported = new HashSet<Vector3Int>();
        foreach (var kv in support)
            if (kv.Value < 0) unsupported.Add(kv.Key);
        if (unsupported.Count == 0) return;

        // 3. ділимо на окремі шматки
        var seen = new HashSet<Vector3Int>();
        var queue = new Queue<Vector3Int>();
        var crumbs = new List<RemovedVoxel>();
        foreach (var start in unsupported)
        {
            if (!seen.Add(start)) continue;

            var island = new HashSet<Vector3Int> { start };
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                Vector3Int p = queue.Dequeue();
                for (int j = 0; j < 6; j++)
                {
                    Vector3Int m = p + Dirs[j];
                    if (unsupported.Contains(m) && seen.Add(m))
                    {
                        island.Add(m);
                        queue.Enqueue(m);
                    }
                }
            }

            if (island.Count < 4)
            {
                // зовсім дрібне просто розсипається уламками
                foreach (var g in island)
                {
                    crumbs.Add(new RemovedVoxel
                    {
                        position = transform.TransformPoint(new Vector3(g.x + 0.5f, g.y + 0.5f, g.z + 0.5f) * voxelSize),
                        id = GetVoxel(g)
                    });
                    SetVoxel(g, 0);
                }
            }
            else if (island.Count <= maxPieceVoxels)
            {
                CreatePiece(island);
            }
        }

        if (crumbs.Count > 0) SpawnDebris(crumbs, crumbs[0].position, Vector3.zero);
    }

    // Клітинка належить воксельній землі (нижче y = 0), якщо земля увімкнена
    bool IsGroundCell(Vector3Int g) => voxelGround && g.y < 0;

    // Корінь опори: така сама умова, як у ComputeSupport
    bool IsRoot(Vector3Int g) => g.y < 0 || (g.y == 0 && (!voxelGround || GetVoxel(g + Vector3Int.down) != 0));

    // Земля тримається, якщо вертикальний ланцюжок вокселів під нею доходить до нижнього шару
    bool GroundColumnSupported(Vector3Int g)
    {
        while (true)
        {
            if (g.y <= groundBottomY) return true;
            g += Vector3Int.down;
            if (GetVoxel(g) == 0) return false;
        }
    }

    // Після копання земля, що лишилась без опори знизу, осипається: нависання завдовжки до
    // groundOverhang вокселів тримається за сусідів збоку, решта падає шматками (дрібне розсипається уламками).
    // Падаючі вокселі додаються до removedGrid.
    void CollapseGround(List<Vector3Int> removedGrid)
    {
        // 1. кандидати: вокселі землі над викопаними, у тих самих стовпцях
        var candidates = new HashSet<Vector3Int>();
        for (int r = 0; r < removedGrid.Count; r++)
        {
            Vector3Int g = removedGrid[r];
            if (g.y >= 0) continue;
            for (int y = g.y + 1; y < 0; y++)
            {
                var c = new Vector3Int(g.x, y, g.z);
                if (GetVoxel(c) != 0) candidates.Add(c);
            }
        }
        if (candidates.Count == 0) return;

        // 2. серед них ті, що втратили вертикальну опору
        var unsupported = new HashSet<Vector3Int>();
        foreach (var c in candidates)
            if (!GroundColumnSupported(c)) unsupported.Add(c);
        if (unsupported.Count == 0) return;

        // 3. нависання в межах groundOverhang тримається за вокселі збоку (горизонтальні напрямки: 0, 1, 4, 5)
        var dist = new Dictionary<Vector3Int, int>();
        var queue = new Queue<Vector3Int>();
        foreach (var u in unsupported)
            for (int i = 0; i < 6; i++)
            {
                if (i == 2 || i == 3) continue;
                Vector3Int w = u + Dirs[i];
                if (unsupported.Contains(w) || GetVoxel(w) == 0) continue;
                dist[u] = 1;
                queue.Enqueue(u);
                break;
            }
        while (queue.Count > 0)
        {
            Vector3Int p = queue.Dequeue();
            int d = dist[p];
            if (d >= groundOverhang) continue;
            for (int i = 0; i < 6; i++)
            {
                if (i == 2 || i == 3) continue;
                Vector3Int w = p + Dirs[i];
                if (unsupported.Contains(w) && !dist.ContainsKey(w))
                {
                    dist[w] = d + 1;
                    queue.Enqueue(w);
                }
            }
        }

        var falling = new HashSet<Vector3Int>();
        foreach (var u in unsupported)
            if (!dist.ContainsKey(u)) falling.Add(u);
        if (falling.Count == 0) return;

        // 4. ділимо на окремі шматки
        var seen = new HashSet<Vector3Int>();
        var crumbs = new List<RemovedVoxel>();
        foreach (var start in falling)
        {
            if (!seen.Add(start)) continue;

            var island = new HashSet<Vector3Int> { start };
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                Vector3Int p = queue.Dequeue();
                for (int i = 0; i < 6; i++)
                {
                    Vector3Int m = p + Dirs[i];
                    if (falling.Contains(m) && seen.Add(m))
                    {
                        island.Add(m);
                        queue.Enqueue(m);
                    }
                }
            }

            removedGrid.AddRange(island);

            if (island.Count < 4)
            {
                // зовсім дрібне просто розсипається уламками
                foreach (var g in island)
                {
                    crumbs.Add(new RemovedVoxel
                    {
                        position = transform.TransformPoint(new Vector3(g.x + 0.5f, g.y + 0.5f, g.z + 0.5f) * voxelSize),
                        id = GetVoxel(g)
                    });
                    SetVoxel(g, 0);
                }
            }
            else if (island.Count <= maxPieceVoxels)
            {
                CreatePiece(island);
            }
        }

        if (crumbs.Count > 0) SpawnDebris(crumbs, crumbs[0].position, Vector3.zero);
    }

    // Запас опори кожного вокселя: maxOverhang на землі, вгору не зменшується,
    // вбік і вниз зменшується на 1. Менше 0 означає, що воксель висить у повітрі.
    Dictionary<Vector3Int, int> ComputeSupport(HashSet<Vector3Int> set)
    {
        int max = Mathf.Max(0, maxOverhang);
        var budget = new Dictionary<Vector3Int, int>(set.Count);
        foreach (var g in set) budget[g] = -1;

        var buckets = new List<Vector3Int>[max + 1];
        for (int i = 0; i <= max; i++) buckets[i] = new List<Vector3Int>();

        foreach (var g in set)
        {
            // y < 0: земля. y = 0: опора, якщо без воксельної землі, або якщо під вокселем лишилась земля
            bool root = g.y < 0 || (g.y == 0 && (!voxelGround || GetVoxel(g + Vector3Int.down) != 0));
            if (!root) continue;

            budget[g] = max;
            buckets[max].Add(g);
        }

        for (int b = max; b >= 0; b--)
        {
            var list = buckets[b];
            for (int idx = 0; idx < list.Count; idx++)
            {
                Vector3Int p = list[idx];
                if (budget[p] != b) continue;   // вже знайдено кращий шлях

                for (int i = 0; i < 6; i++)
                {
                    Vector3Int n = p + Dirs[i];
                    if (!budget.TryGetValue(n, out int current)) continue;

                    int nb = (i == 2) ? b : b - 1;   // Dirs[2] = вгору
                    if (nb >= 0 && nb > current)
                    {
                        budget[n] = nb;
                        buckets[nb].Add(n);
                    }
                }
            }
        }
        return budget;
    }

    void CreatePiece(HashSet<Vector3Int> comp)
    {
        // забираємо вокселі зі світу і передаємо їх новому шматку
        var voxels = new Dictionary<Vector3Int, byte>(comp.Count);
        Vector3 sum = Vector3.zero;
        foreach (var g in comp)
        {
            voxels[g] = GetVoxel(g);
            sum += new Vector3(g.x + 0.5f, g.y + 0.5f, g.z + 0.5f);
        }
        foreach (var g in comp) SetVoxel(g, 0);

        Vector3 pivot = sum / comp.Count;   // центр шматка у координатах вокселів
        VoxelPiece.Create(this, voxels, pivot, transform.TransformPoint(pivot * voxelSize),
                          transform.rotation, Vector3.zero, Vector3.zero);
    }

    public void UnregisterPiece(GameObject go)
    {
        pieces.Remove(go);
    }

    public void RegisterPiece(GameObject go)
    {
        pieces.RemoveAll(x => x == null);
        pieces.Add(go);
        while (pieces.Count > maxPieces)
        {
            Destroy(pieces[0]);
            pieces.RemoveAt(0);
        }
    }

    // ---------- уламки ----------

    public void SpawnDebris(List<RemovedVoxel> removed, Vector3 center, Vector3 inheritVelocity)
    {
        if (removed.Count == 0) return;

        if (debrisPool == null) debrisPool = new Rigidbody[Mathf.Max(1, maxDebris)];
        if (debrisBlock == null) debrisBlock = new MaterialPropertyBlock();
        if (debrisMaterial == null)
        {
            debrisMaterial = new Material(RuntimeMaterial);
            debrisMaterial.SetTexture("_BaseMap", Texture2D.whiteTexture);
        }

        // кількість уламків залежить від обсягу шкоди: скільки вокселів вибито
        int count = Mathf.RoundToInt(removed.Count * debrisFraction);
        count = Mathf.Clamp(count, minDebrisPerHit, Mathf.Max(minDebrisPerHit, maxDebrisPerHit));
        count = Mathf.Min(count, removed.Count);

        float step = (float)removed.Count / count;   // рівномірно беремо воксели з усього вибитого об'єму
        for (int k = 0; k < count; k++)
        {
            var v = removed[Mathf.Min(removed.Count - 1, (int)(k * step))];

            // з землі летить менше уламків, щоб камінь не ріс лише від копання
            if (voxelGround && transform.InverseTransformPoint(v.position).y < 0f && Random.value > groundDebrisChance)
                continue;

            Rigidbody d = GetDebris();

            d.transform.position = v.position;
            d.transform.rotation = Random.rotation;
            d.linearVelocity = (v.position - center).normalized * Random.Range(1f, debrisSpread)
                               + inheritVelocity * 0.3f + Random.insideUnitSphere;
            d.angularVelocity = Random.insideUnitSphere * 5f;

            Color32 col = GetColor(v.id);
            debrisBlock.SetColor(BaseColorId, col);
            d.GetComponent<Renderer>().SetPropertyBlock(debrisBlock);

            // запам'ятовуємо колір уламка, щоб камінь міг передати його в бар
            var ab = d.GetComponent<Absorbable>();
            ab.color = col;
            ab.hasColor = true;
        }
    }

    Rigidbody GetDebris()
    {
        Rigidbody d = debrisPool[debrisIndex];
        if (d == null)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Debris";
            cube.transform.localScale = Vector3.one * voxelSize * debrisScale;
            cube.GetComponent<Renderer>().sharedMaterial = debrisMaterial;
            d = cube.AddComponent<Rigidbody>();
            d.mass = 0.05f;
            cube.AddComponent<Absorbable>().volume = Mathf.Pow(voxelSize * debrisScale, 3);
            cube.AddComponent<DebrisHitSound>();   // звук падіння уламка (клас нижче, у цьому ж файлі)
            debrisPool[debrisIndex] = d;
        }
        debrisIndex = (debrisIndex + 1) % debrisPool.Length;   // найстаріший уламок використовується повторно
        return d;
    }

    // Звук падіння уламка. Вкладений клас, окремого файлу не потрібно.
    // Грає тільки при ударі об світ (чанки без Rigidbody): уламок об уламок, шматок чи камінь мовчить.
    class DebrisHitSound : MonoBehaviour
    {
        Rigidbody body;
        float nextAllowed;

        void Awake() { body = GetComponent<Rigidbody>(); }

        void OnCollisionEnter(Collision c)
        {
            if (SoundManager.Instance == null || Time.time < nextAllowed) return;
            if (c.rigidbody != null) return;

            ContactPoint cp = c.GetContact(0);
            float impact = Mathf.Abs(Vector3.Dot(c.relativeVelocity, cp.normal));

            if (SoundManager.Instance.PlayHit(cp.point, impact, body.mass))
                nextAllowed = Time.time + 0.2f;   // один уламок не спамить, коли підстрибує
        }
    }

    // ---------- імпорт .vox ----------

    public void LoadVox(byte[] data, Vector3Int origin)
    {
        var model = VoxLoader.Load(data);
        if (model == null) return;

        byte[] map = new byte[256];   // індекс кольору у файлі -> індекс у нашій палітрі
        foreach (var v in model.voxels)
        {
            if (map[v.color] == 0)
                map[v.color] = GetOrAddColor(model.palette[Mathf.Max(0, v.color - 1)]);

            // у MagicaVoxel вертикаль це Z, у Unity це Y
            SetVoxel(origin + new Vector3Int(v.x, v.z, v.y), map[v.color]);
        }
    }

    // ---------- оновлення ----------

    void LateUpdate()
    {
        if (paletteDirty)
        {
            paletteTexture.SetPixels32(palette);
            paletteTexture.Apply(false);
            paletteDirty = false;
        }

        if (dirty.Count > 0)
        {
            foreach (var chunk in dirty)
            {
                chunk.Rebuild();
                dirtySpread.Remove(chunk);   // уже перебудований
            }
            dirty.Clear();
        }

        if (dirtySpread.Count == 0) return;

        if (maxRebuildMs <= 0f)
        {
            foreach (var chunk in dirtySpread) chunk.Rebuild();
            dirtySpread.Clear();
            return;
        }

        // перебудова з бюджетом часу: хоча б один чанк за кадр, далі поки не вичерпано maxRebuildMs
        rebuildBuf.Clear();
        foreach (var chunk in dirtySpread) rebuildBuf.Add(chunk);

        // найближчі до місця удару чанки першими: камінь не має відскакувати від старого колайдера вже зламаної стіни
        if (rebuildBuf.Count > 1)
        {
            float half = ChunkSize * voxelSize * 0.5f;
            Vector3 hit = lastDestroyCenter;
            rebuildBuf.Sort((a, b) =>
            {
                float da = (a.transform.position + new Vector3(half, half, half) - hit).sqrMagnitude;
                float db = (b.transform.position + new Vector3(half, half, half) - hit).sqrMagnitude;
                return da.CompareTo(db);
            });
        }
        double t0 = Time.realtimeSinceStartupAsDouble;
        for (int i = 0; i < rebuildBuf.Count; i++)
        {
            if (i > 0 && (Time.realtimeSinceStartupAsDouble - t0) * 1000.0 >= maxRebuildMs) break;
            rebuildBuf[i].Rebuild();
            dirtySpread.Remove(rebuildBuf[i]);
        }
    }
}