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
    [Tooltip("Необов'язково: будь-який URP/Lit матеріал")]
    public Material voxelMaterial;

    [Header("Відламані шматки")]
    public bool detachFloating = true;
    [Tooltip("Наскільки далеко (у вокселях) конструкція тримається без опори знизу")]
    public int maxOverhang = 2;
    public bool fallEvenIfAlreadyFloating = true;
    public bool settleOnStart = true;
    [Tooltip("Більші конструкції не перевіряються на обвал (захист від лагів)")]
    public int maxPieceVoxels = 30000;
    public int maxPieces = 40;

    [Header("Падіння шматків")]
    public float pieceBreakSpeed = 2.5f;
    public float pieceBreakBaseRadius = 0.4f;
    public float pieceBreakSizeFactor = 0.15f;
    public float pieceBreakRadiusPerSpeed = 0.05f;
    public float pieceBreakMaxRadius = 2f;
    [Range(0f, 1f)] public float pieceWorldDamage = 0.6f;

    [Header("Уламки")]
    public int maxDebris = 150;
    [Range(0f, 1f)] public float debrisFraction = 0.1f;
    public int minDebrisPerHit = 3;
    public int maxDebrisPerHit = 40;
    public float debrisScale = 0.9f;
    public float debrisSpread = 4f;

    [Header("Продуктивність")]
    [Tooltip("Скільки мілісекунд на кадр можна витратити на перебудову чанків. 0 = усе одразу")]
    public float maxRebuildMs = 3f;
    [Tooltip("Перекрити значення з інспектора безпечними для FPS лімітами")]
    public bool enforceLimits = true;

    [Header("Ґрунт (воксельна земля)")]
    public bool voxelGround = false;
    [Range(0f, 1f)] public float groundDebrisChance = 0.3f;
    public int groundOverhang = 2;
    public int groundBottomY = -6;

    public struct RemovedVoxel
    {
        public Vector3 position;
        public byte id;
    }

    readonly Dictionary<Vector3Int, VoxelChunk> chunks = new Dictionary<Vector3Int, VoxelChunk>();
    // dirty: перебудова в цьому ж кадрі; dirtySpread: з бюджетом часу
    readonly HashSet<VoxelChunk> dirty = new HashSet<VoxelChunk>();
    readonly HashSet<VoxelChunk> dirtySpread = new HashSet<VoxelChunk>();
    readonly List<VoxelChunk> rebuildBuf = new List<VoxelChunk>();
    readonly List<float> rebuildDist = new List<float>();
    Vector3 lastDestroyCenter;
    float lastDestroyTime = -100f;
    Transform camT;

    // кеш останнього чанка: сусідні звернення майже завжди в той самий
    Vector3Int lastCC;
    VoxelChunk lastChunk;

    readonly List<Vector3Int> removedGridBuf = new List<Vector3Int>();
    readonly List<Vector3Int> seedGridBuf = new List<Vector3Int>();
    readonly List<GameObject> pieces = new List<GameObject>();

    Rigidbody[] debrisPool;
    Renderer[] debrisRenderers;
    Absorbable[] debrisAbsorbables;
    // Пул уламків (елементи можуть бути null). Потрібен PlanetGenerator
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

    void Awake()
    {
        if (enforceLimits)
        {
            maxPieceVoxels = Mathf.Min(maxPieceVoxels, 30000);
            maxPieces = Mathf.Min(maxPieces, 40);
            maxDebris = Mathf.Min(maxDebris, 150);
            maxDebrisPerHit = Mathf.Min(maxDebrisPerHit, 40);
            maxRebuildMs = maxRebuildMs <= 0f ? 3f : Mathf.Min(maxRebuildMs, 3f);
        }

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

    void Start()
    {
        if (settleOnStart && detachFloating) StartCoroutine(SettleRoutine());
    }

    IEnumerator SettleRoutine()
    {
        // чекаємо, поки білдери розставлять вокселі у своєму Start
        yield return null;
        yield return null;
        SettleAll();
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

    // ---------- координати й доступ ----------

    static int FloorDiv(int a, int b)
    {
        int q = a / b;
        if ((a % b != 0) && ((a < 0) != (b < 0))) q--;
        return q;
    }

    public static Vector3Int ToChunkCoord(Vector3Int g) =>
        new Vector3Int(FloorDiv(g.x, ChunkSize), FloorDiv(g.y, ChunkSize), FloorDiv(g.z, ChunkSize));

    bool TryChunk(Vector3Int cc, out VoxelChunk chunk)
    {
        if (lastChunk != null && cc == lastCC)
        {
            chunk = lastChunk;
            return true;
        }
        if (!chunks.TryGetValue(cc, out chunk)) return false;
        lastCC = cc;
        lastChunk = chunk;
        return true;
    }

    public byte GetVoxel(Vector3Int g)
    {
        Vector3Int cc = ToChunkCoord(g);
        if (!TryChunk(cc, out VoxelChunk chunk)) return 0;
        Vector3Int l = g - cc * ChunkSize;
        return chunk.Get(l.x, l.y, l.z);
    }

    public void SetVoxel(Vector3Int g, byte id)
    {
        Vector3Int cc = ToChunkCoord(g);
        if (!TryChunk(cc, out VoxelChunk chunk))
        {
            if (id == 0) return;
            chunk = CreateChunk(cc);
        }
        Vector3Int l = g - cc * ChunkSize;
        chunk.Set(l.x, l.y, l.z, id);

        // видалення (і все на самому старті) перебудовується одразу,
        // а догенерація карти під час гри йде з бюджетом часу
        if (id == 0 || Time.timeSinceLevelLoad < 1f) dirty.Add(chunk);
        else dirtySpread.Add(chunk);
    }

    VoxelChunk CreateChunk(Vector3Int cc)
    {
        var go = new GameObject("Chunk");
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
        Vector3 c = transform.InverseTransformPoint(worldCenter) / voxelSize;
        float r = worldRadius / voxelSize;
        float r2 = r * r;

        int minY = Mathf.FloorToInt(c.y - r), maxY = Mathf.FloorToInt(c.y + r);
        int minZ = Mathf.FloorToInt(c.z - r), maxZ = Mathf.FloorToInt(c.z + r);

        Matrix4x4 toWorld = transform.localToWorldMatrix;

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

                    // воксель на краю чанка відкриває грані сусіднього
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

        if (count == 0) return 0;
        lastDestroyCenter = worldCenter;
        lastDestroyTime = Time.time;

        if (detachFloating)
        {
            // спочатку осипається земля без опори
            if (voxelGround)
            {
                int before = removedGrid.Count;
                CollapseGround(removedGrid);
                for (int i = before; i < removedGrid.Count; i++) seeds.Add(removedGrid[i]);
            }
            DetachFloating(seeds, removedGrid);
        }
        return count;
    }

    // ---------- відламані шматки ----------

    void DetachFloating(List<Vector3Int> seeds, List<Vector3Int> allRemoved)
    {
        // 1. вокселі споруди, пов'язані з місцем руйнування
        var after = new HashSet<Vector3Int>();
        var queue = new Queue<Vector3Int>();
        foreach (var g in seeds)
            for (int i = 0; i < 6; i++)
            {
                Vector3Int n = g + Dirs[i];
                if (IsGroundCell(n) || after.Contains(n) || GetVoxel(n) == 0) continue;
                after.Add(n);
                if (IsRoot(n)) continue;

                queue.Enqueue(n);
                while (queue.Count > 0)
                {
                    Vector3Int p = queue.Dequeue();
                    for (int j = 0; j < 6; j++)
                    {
                        Vector3Int m = p + Dirs[j];
                        // спершу дешева перевірка набору, потім звернення до світу
                        if (after.Contains(m) || IsGroundCell(m) || GetVoxel(m) == 0) continue;
                        after.Add(m);
                        if (!IsRoot(m)) queue.Enqueue(m);
                    }
                    if (after.Count > maxPieceVoxels) return;
                }
            }
        if (after.Count == 0) return;

        // 2. опора до (якщо треба) і після руйнування
        Dictionary<Vector3Int, int> supportBefore = null;
        if (!fallEvenIfAlreadyFloating)
        {
            var before = new HashSet<Vector3Int>(after);
            foreach (var g in allRemoved) before.Add(g);
            supportBefore = ComputeSupport(before);
        }
        var supportAfter = ComputeSupport(after);

        // 3. що тепер висить у повітрі
        var unsupported = new HashSet<Vector3Int>();
        foreach (var g in after)
            if (supportAfter[g] < 0) unsupported.Add(g);
        if (unsupported.Count == 0) return;

        // 4. окремі шматки
        var islands = new List<HashSet<Vector3Int>>();
        var seen = new HashSet<Vector3Int>();
        foreach (var start in unsupported)
        {
            if (!seen.Add(start)) continue;
            var island = FloodIsland(start, unsupported, seen, queue);

            bool lostSupport = false;
            if (supportBefore != null)
                foreach (var p in island)
                    if (supportBefore[p] >= 0) { lostSupport = true; break; }

            if (lostSupport || fallEvenIfAlreadyFloating) islands.Add(island);
        }

        foreach (var island in islands) CreatePiece(island);
    }

    // Зв'язна група всередині set, починаючи з start
    static HashSet<Vector3Int> FloodIsland(Vector3Int start, HashSet<Vector3Int> set,
                                           HashSet<Vector3Int> seen, Queue<Vector3Int> queue)
    {
        var island = new HashSet<Vector3Int> { start };
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            Vector3Int p = queue.Dequeue();
            for (int i = 0; i < 6; i++)
            {
                Vector3Int m = p + Dirs[i];
                if (set.Contains(m) && seen.Add(m))
                {
                    island.Add(m);
                    queue.Enqueue(m);
                }
            }
        }
        return island;
    }

    // Дрібні групи розсипаються уламками, більші падають шматком
    void DropIsland(HashSet<Vector3Int> island, List<RemovedVoxel> crumbs)
    {
        if (island.Count < 4)
        {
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

    // Перевіряє весь світ: кожен воксель без опори відривається і падає
    public void SettleAll()
    {
        if (!detachFloating) return;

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

        var support = ComputeSupport(all);
        var unsupported = new HashSet<Vector3Int>();
        foreach (var kv in support)
            if (kv.Value < 0) unsupported.Add(kv.Key);
        if (unsupported.Count == 0) return;

        var seen = new HashSet<Vector3Int>();
        var queue = new Queue<Vector3Int>();
        var crumbs = new List<RemovedVoxel>();
        foreach (var start in unsupported)
            if (seen.Add(start))
                DropIsland(FloodIsland(start, unsupported, seen, queue), crumbs);

        if (crumbs.Count > 0) SpawnDebris(crumbs, crumbs[0].position, Vector3.zero);
    }

    bool IsGroundCell(Vector3Int g) => voxelGround && g.y < 0;

    // Корінь опори: така сама умова, як у ComputeSupport
    bool IsRoot(Vector3Int g) => g.y < 0 || (g.y == 0 && (!voxelGround || GetVoxel(g + Vector3Int.down) != 0));

    bool GroundColumnSupported(Vector3Int g)
    {
        while (true)
        {
            if (g.y <= groundBottomY) return true;
            g += Vector3Int.down;
            if (GetVoxel(g) == 0) return false;
        }
    }

    // Після копання земля без опори осипається. Падаючі вокселі додаються до removedGrid
    void CollapseGround(List<Vector3Int> removedGrid)
    {
        // 1. вокселі землі над викопаними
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

        // 2. ті, що втратили вертикальну опору
        var unsupported = new HashSet<Vector3Int>();
        foreach (var c in candidates)
            if (!GroundColumnSupported(c)) unsupported.Add(c);
        if (unsupported.Count == 0) return;

        // 3. нависання в межах groundOverhang тримається збоку (Dirs 2 і 3 вертикальні)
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

        // 4. окремі шматки
        var seen = new HashSet<Vector3Int>();
        var crumbs = new List<RemovedVoxel>();
        foreach (var start in falling)
        {
            if (!seen.Add(start)) continue;
            var island = FloodIsland(start, falling, seen, queue);
            removedGrid.AddRange(island);
            DropIsland(island, crumbs);
        }

        if (crumbs.Count > 0) SpawnDebris(crumbs, crumbs[0].position, Vector3.zero);
    }

    // Запас опори: maxOverhang на землі, вгору не зменшується, вбік і вниз на 1
    Dictionary<Vector3Int, int> ComputeSupport(HashSet<Vector3Int> set)
    {
        int max = Mathf.Max(0, maxOverhang);
        var budget = new Dictionary<Vector3Int, int>(set.Count);

        var buckets = new List<Vector3Int>[max + 1];
        for (int i = 0; i <= max; i++) buckets[i] = new List<Vector3Int>();

        foreach (var g in set)
        {
            bool root = IsRoot(g);
            budget[g] = root ? max : -1;
            if (root) buckets[max].Add(g);
        }

        for (int b = max; b >= 0; b--)
        {
            var list = buckets[b];
            for (int idx = 0; idx < list.Count; idx++)
            {
                Vector3Int p = list[idx];
                if (budget[p] != b) continue;

                for (int i = 0; i < 6; i++)
                {
                    int nb = (i == 2) ? b : b - 1;   // Dirs[2] = вгору
                    if (nb < 0) continue;
                    Vector3Int n = p + Dirs[i];
                    if (budget.TryGetValue(n, out int current) && nb > current)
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
        var voxels = new Dictionary<Vector3Int, byte>(comp.Count);
        Vector3 sum = Vector3.zero;
        foreach (var g in comp)
        {
            voxels[g] = GetVoxel(g);
            sum += new Vector3(g.x + 0.5f, g.y + 0.5f, g.z + 0.5f);
        }
        foreach (var g in comp) SetVoxel(g, 0);

        Vector3 pivot = sum / comp.Count;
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

        if (debrisPool == null)
        {
            int size = Mathf.Max(1, maxDebris);
            debrisPool = new Rigidbody[size];
            debrisRenderers = new Renderer[size];
            debrisAbsorbables = new Absorbable[size];
        }
        if (debrisBlock == null) debrisBlock = new MaterialPropertyBlock();
        if (debrisMaterial == null)
        {
            debrisMaterial = new Material(RuntimeMaterial);
            debrisMaterial.SetTexture("_BaseMap", Texture2D.whiteTexture);
        }

        int count = Mathf.RoundToInt(removed.Count * debrisFraction);
        count = Mathf.Clamp(count, minDebrisPerHit, Mathf.Max(minDebrisPerHit, maxDebrisPerHit));
        count = Mathf.Min(count, removed.Count);

        float step = (float)removed.Count / count;
        for (int k = 0; k < count; k++)
        {
            var v = removed[Mathf.Min(removed.Count - 1, (int)(k * step))];

            if (voxelGround && transform.InverseTransformPoint(v.position).y < 0f && Random.value > groundDebrisChance)
                continue;

            int slot = NextDebris();
            Rigidbody d = debrisPool[slot];

            d.transform.SetPositionAndRotation(v.position, Random.rotation);
            d.linearVelocity = (v.position - center).normalized * Random.Range(1f, debrisSpread)
                               + inheritVelocity * 0.3f + Random.insideUnitSphere;
            d.angularVelocity = Random.insideUnitSphere * 5f;

            Color32 col = GetColor(v.id);
            debrisBlock.SetColor(BaseColorId, col);
            debrisRenderers[slot].SetPropertyBlock(debrisBlock);

            Absorbable ab = debrisAbsorbables[slot];
            ab.color = col;
            ab.hasColor = true;
        }
    }

    // Повертає номер уламка в пулі; найстаріший використовується повторно
    int NextDebris()
    {
        int slot = debrisIndex;
        if (debrisPool[slot] == null)   // ще не створений або його поглинув камінь
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Debris";
            cube.transform.localScale = Vector3.one * voxelSize * debrisScale;

            var rend = cube.GetComponent<Renderer>();
            rend.sharedMaterial = debrisMaterial;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var body = cube.AddComponent<Rigidbody>();
            body.mass = 0.05f;
            var ab = cube.AddComponent<Absorbable>();
            ab.volume = Mathf.Pow(voxelSize * debrisScale, 3);
            cube.AddComponent<DebrisHitSound>();

            debrisPool[slot] = body;
            debrisRenderers[slot] = rend;
            debrisAbsorbables[slot] = ab;
        }
        debrisIndex = (debrisIndex + 1) % debrisPool.Length;
        return slot;
    }

    // Звук падіння уламка: тільки при ударі об світ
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
                nextAllowed = Time.time + 0.2f;
        }
    }

    // ---------- імпорт .vox ----------

    public void LoadVox(byte[] data, Vector3Int origin)
    {
        var model = VoxLoader.Load(data);
        if (model == null) return;

        byte[] map = new byte[256];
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
                dirtySpread.Remove(chunk);
            }
            dirty.Clear();
        }

        if (dirtySpread.Count > 0) RebuildSpread();
    }

    // Перебудова з бюджетом часу: спершу чанки біля удару, інакше біля камери
    void RebuildSpread()
    {
        if (maxRebuildMs <= 0f)
        {
            foreach (var chunk in dirtySpread) chunk.Rebuild();
            dirtySpread.Clear();
            return;
        }

        Vector3 focus = lastDestroyCenter;
        if (Time.time - lastDestroyTime > 1f)
        {
            if (camT == null && Camera.main != null) camT = Camera.main.transform;
            if (camT != null) focus = camT.position;
        }

        float half = ChunkSize * voxelSize * 0.5f;
        Vector3 offset = new Vector3(half, half, half) - focus;
        rebuildBuf.Clear();
        rebuildDist.Clear();
        foreach (var chunk in dirtySpread)
        {
            rebuildBuf.Add(chunk);
            rebuildDist.Add((chunk.transform.position + offset).sqrMagnitude);
        }

        // за кадр встигає лише кілька чанків, тому шукаємо найближчий замість сортування всіх
        double t0 = Time.realtimeSinceStartupAsDouble;
        while (rebuildBuf.Count > 0)
        {
            int best = 0;
            for (int i = 1; i < rebuildDist.Count; i++)
                if (rebuildDist[i] < rebuildDist[best]) best = i;

            VoxelChunk chunk = rebuildBuf[best];
            chunk.Rebuild();
            dirtySpread.Remove(chunk);

            int last = rebuildBuf.Count - 1;
            rebuildBuf[best] = rebuildBuf[last];
            rebuildDist[best] = rebuildDist[last];
            rebuildBuf.RemoveAt(last);
            rebuildDist.RemoveAt(last);

            if ((Time.realtimeSinceStartupAsDouble - t0) * 1000.0 >= maxRebuildMs) break;
        }
    }
}