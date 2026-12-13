using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Повісь на Image з картинкою трубки (твій спрайт). Усередині трубки з'являються піксельні квадратики:
// з прогресом стадії (RockAbsorber.StageProgress) нові пікселі падають зверху й складаються рядами.
// Колір кожного пікселя = колір фігур, які камінь всмоктав (RockAbsorber.PieceAbsorbed):
// піксель бере випадковий колір з уламків, всмоктаних після попереднього пікселя,
// тож пропорції кольорів у барі збігаються з тим, що їв камінь.
// Після R верхні пікселі зникають. На переході на нову стадію або новий рівень трубка спершу
// добивається до повної (якщо стадія/рівень були завершені), а потім висипається й наповнюється заново.
//
// РІВЕНЬ-ПЛАНЕТА: якщо в активній сцені є PlanetGenerator, бар одразу повний і показує цілісність кори планети
// (PlanetGenerator.Integrity01). Коли камінь ламає кору, бар зменшується (верхні пікселі зникають).
// Підсилення реакції: Planet Loss Scale.
//
// Перехід між сценами: бар робить безсмертним свій КОРЕНЕВИЙ об'єкт ієрархії (transform.root),
// навіть якщо Canvas лежить глибоко (наприклад ui -> interface -> bar). Дублікат бару з нової сцени
// видаляється разом зі своїм Canvas. Камінь, вимкнений на час переходу (TierTransition.Freeze), не губиться.
// Новий рівень розпізнається за: завантаженням/зміною активної сцени, іншим екземпляром каменя,
// зміною Level Scale каменя, подією TierTransition.Revealing.
//
// Налаштування:
//  1) Canvas (Screen Space - Overlay). На ньому Image зі спрайтом трубки (Filter Mode: Point, Compression: None).
//  2) Повісь цей скрипт на цей Image. Підбери Pad Left/Right/Top/Bottom, щоб пікселі лягали рівно всередину контуру.
//  3) Canvas може лежати де завгодно: бар сам перенесе свій кореневий об'єкт у наступну сцену.
// Зміни Columns/Pad у грі застосовуються самі (або ПКМ по компоненту -> Rebuild).
[RequireComponent(typeof(RectTransform))]
public class PixelTubeBar : MonoBehaviour
{
    static PixelTubeBar instance;

    [Header("Джерело")]
    [Tooltip("Камінь. Порожньо = знайти самому (шукає, поки не знайде; після переходу рівня шукає знову)")]
    public RockAbsorber rock;

    [Header("Перехід між сценами")]
    [Tooltip("Робити кореневий об'єкт бару безсмертним (переживає завантаження сцен) і видаляти дублікат бару з нової сцени")]
    public bool persistAcrossScenes = true;

    [Header("Пікселі")]
    [Tooltip("Скільки пікселів у ширину. Розмір піксельного квадратика = внутрішня ширина / це число")]
    [Min(1)] public int columns = 4;

    [Header("Відступи від країв картинки до внутрішньої частини трубки (в одиницях Canvas). Підбери під свій спрайт")]
    public int padLeft = 4;
    public int padRight = 4;
    public int padTop = 10;
    public int padBottom = 10;

    [Header("Кольори")]
    [Tooltip("Пікселі беруть колір всмоктаних фігур. Вимкнено: випадкові кольори з палітри")]
    public bool useAbsorbedColors = true;
    [Tooltip("Скільки кольорів всмоктаних уламків пам'ятається між пікселями")]
    public int maxQueuedColors = 64;
    [Tooltip("Скільки останніх використаних кольорів лишається в історії (для швидкого падіння багатьох пікселів підряд і для добивання бару)")]
    public int maxHistoryColors = 32;
    [Tooltip("Кольори пікселів (вибираються випадково, коли немає кольору всмоктаної фігури). Порожньо = стандартні кольори уламків")]
    public Color[] palette;
    [Tooltip("Випадкова зміна яскравості пікселя (для кольору з палітри; всмоктані кольори беруться точно)")]
    [Range(0f, 0.3f)] public float brightnessJitter = 0.08f;

    [Header("Падіння")]
    [Tooltip("Гравітація в висотах трубки за секунду². 3 = піксель пролітає всю трубку приблизно за 0.8 с")]
    public float gravity = 3f;
    [Tooltip("Мінімальна пауза між появою пікселів, секунд (щоб падали по одному, а не купою)")]
    public float spawnInterval = 0.04f;
    [Tooltip("Якщо бар відстає від каменя, пікселі з'являються частіше й падають швидше. Максимальний множник швидкості падіння")]
    [Range(1f, 10f)] public float maxCatchUpBoost = 6f;
    [Tooltip("Звідки падають: над верхом трубки на стільки пікселів (випадково від 0.5 до цього)")]
    public float spawnHeightPixels = 3f;
    [Tooltip("Коли стадія/рівень змінились, пікселі висипаються вниз. Вимкнено: зникають одразу")]
    public bool drainOnStageChange = true;
    [Tooltip("Затримка висипання між рядами, секунд")]
    public float drainRowDelay = 0.012f;

    [Header("Завершення")]
    [Tooltip("Якщо стадія завершилась (або бар був майже повний при зміні рівня), перед висипанням миттєво добити бар до повного")]
    public bool fillBeforeDrain = true;
    [Tooltip("З якого заповнення бару (0..1) зміна рівня вважається завершенням і бар добивається до повного")]
    [Range(0.5f, 1f)] public float levelCompleteThreshold = 0.9f;

    [Header("Планета (рівень із PlanetGenerator)")]
    [Tooltip("На рівні-планеті бар одразу повний і зменшується, коли камінь ламає кору")]
    public bool planetMode = true;
    [Tooltip("Наскільки сильніше бар реагує на руйнування. 1 = чесна частка зламаного, 10 = бар падає вдесятеро швидше")]
    [Min(1f)] public float planetLossScale = 10f;
    [Tooltip("На рівні-планеті пікселі мають кольори самої планети (трава, пісок, сніг, земля), а не кольори всмоктаних уламків")]
    public bool planetColors = true;

    [Header("Розліт пікселів (коли бар зменшується)")]
    [Tooltip("Пікселі, що зникають, не пропадають одразу, а розлітаються й поступово розчиняються")]
    public bool burstOnRemove = true;
    [Tooltip("Початкова швидкість розльоту, у висотах трубки за секунду")]
    public float burstSpeed = 2.4f;
    [Tooltip("Наскільки сильно піксель підкидає вгору (0 = лише вбік)")]
    [Range(0f, 3f)] public float burstUp = 1.3f;
    [Tooltip("Гравітація розлетілих пікселів, у висотах трубки за секунду²")]
    public float burstGravity = 2.5f;
    [Tooltip("Скільки секунд живе піксель під час розльоту (потім зникає повністю)")]
    public float burstLifetime = 1.4f;
    [Tooltip("Максимальна швидкість обертання, градусів за секунду")]
    public float burstSpin = 720f;
    [Tooltip("Скільки дрібних уламків додатково відлітає від кожного пікселя (0 = лише сам піксель)")]
    [Range(0, 8)] public int burstShards = 3;
    [Tooltip("Розмір піксельного вибуху на старті (1 = як піксель, 1.6 = спершу роздувається) і блиск на початку")]
    [Range(1f, 3f)] public float burstPop = 1.7f;
    [Tooltip("Яскравий спалах у момент удару: 0 = немає, 1 = біле на початку")]
    [Range(0f, 1f)] public float burstFlash = 0.85f;
    [Tooltip("Запобіжник: більше стільки розлетілих пікселів одночасно не буде (решта зникає одразу)")]
    public int maxBurstPixels = 400;

    // ---------- внутрішнє ----------

    enum State { Falling, Landed, Draining, Burst }

    class Px
    {
        public RectTransform rt;
        public Image img;
        public float x, y, vy, targetY, delay;
        public float vx, life, maxLife, spin, sz;   // розліт (State.Burst); sz = розмір
        public Color col;                            // справжній колір (для спалаху)
        public State state;
    }

    RectTransform root, container;
    float innerW, innerH, size;
    int rows, cells, placed;
    int[] heights;
    Px[][] grid;
    readonly List<Px> pixels = new List<Px>();
    readonly List<int> candidates = new List<int>();
    // кольори уламків, всмоктаних після останнього пікселя
    readonly List<Color> pendingColors = new List<Color>();
    // останні використані кольори (запасний варіант, якщо нових уламків немає)
    readonly List<Color> historyColors = new List<Color>();
    RockAbsorber subscribedRock;
    RockAbsorber trackedRock;   // камінь, для якого вже зроблено скидання рівня
    TierTransition subscribedTransition;
    PlanetGenerator planet;     // не null = поточний рівень це планета: бар показує цілісність кори
    bool planetColored;         // чи вже перефарбовано пікселі в кольори планети (після її генерації)
    int bursting;               // скільки пікселів зараз розлітається

    Vector2 lastRect;
    int lastColumns;
    int lastPadL, lastPadR, lastPadT, lastPadB;
    float spawnTimer, findTimer;
    int lastStage = -1;
    float lastLevelScale = -1f;
    float baseline;   // прогрес каменя на початку рівня: від нього бар рахується з нуля
    float lastShown;  // останнє показане заповнення бару (0..1): за ним видно, чи був бар повним перед завершенням
    float fallBoost = 1f;   // прискорення падіння, коли бар відстає від прогресу
    int lastScene = -1;
    bool levelChangedFlag;   // піднімається подіями завантаження сцени / переходу
    bool synced;   // чи вже виставлено початковий стан без анімації

    void Awake()
    {
        if (persistAcrossScenes)
        {
            if (instance != null && instance != this)
            {
                // бар уже переїхав із попередньої сцени: цей дублікат (з Canvas нової сцени) не потрібен
                Canvas dupCanvas = GetComponentInParent<Canvas>();
                GameObject dup = dupCanvas != null ? dupCanvas.rootCanvas.gameObject : gameObject;
                Destroy(dup);
                enabled = false;
                return;
            }
            instance = this;

            // Робимо безсмертним найвищого предка: інакше, якщо Canvas лежить усередині іншого об'єкта
            // (ui -> interface -> bar), цей батько знищується зі старою сценою разом із баром.
            GameObject top = transform.root.gameObject;
            if (top.scene.name != "DontDestroyOnLoad") DontDestroyOnLoad(top);
        }

        root = (RectTransform)transform;

        var go = new GameObject("Pixels", typeof(RectTransform));
        container = (RectTransform)go.transform;
        container.SetParent(root, false);
        container.anchorMin = Vector2.zero;
        container.anchorMax = Vector2.one;
        container.pivot = new Vector2(0.5f, 0.5f);
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    void OnEnable()
    {
        lastRect = Vector2.zero;   // примусово перебудувати при вмиканні
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        Unsubscribe();
        UnsubscribeTransition();
    }

    void OnSceneLoaded(Scene s, LoadSceneMode mode)
    {
        levelChangedFlag = true;
    }

    void OnActiveSceneChanged(Scene a, Scene b)
    {
        levelChangedFlag = true;
    }

    void OnTransitionRevealing()
    {
        levelChangedFlag = true;
    }

    void Unsubscribe()
    {
        if (subscribedRock != null) subscribedRock.PieceAbsorbed -= OnPieceAbsorbed;
        subscribedRock = null;
    }

    void UnsubscribeTransition()
    {
        if (subscribedTransition != null) subscribedTransition.Revealing -= OnTransitionRevealing;
        subscribedTransition = null;
    }

    void OnPieceAbsorbed(Color c)
    {
        if (!useAbsorbedColors) return;
        pendingColors.Add(new Color(c.r, c.g, c.b, 1f));
        while (pendingColors.Count > Mathf.Max(1, maxQueuedColors)) pendingColors.RemoveAt(0);
    }

    void ClearColors()
    {
        pendingColors.Clear();
        historyColors.Clear();
    }

    // Шукає камінь; перевагу має той, що в активній сцені. Вимкнений компонент теж підходить
    // (на час переходу TierTransition вимикає RockAbsorber)
    void FindRock()
    {
        var all = FindObjectsByType<RockAbsorber>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Scene active = SceneManager.GetActiveScene();
        RockAbsorber best = null;
        foreach (var r in all)
        {
            if (r == null || !r.gameObject.activeInHierarchy) continue;
            if (best == null || r.gameObject.scene == active) best = r;
        }
        rock = best;
    }

    // Завершення стадії/рівня: за потреби добиваємо бар до повного, потім висипаємо (або прибираємо) пікселі
    void FinishAndClear(bool fill)
    {
        if (fill && fillBeforeDrain && grid != null && cells > 0)
        {
            while (placed < cells)
            {
                int before = placed;
                Spawn(true, true);
                if (placed == before) break;
            }
        }
        ClearColors();
        if (drainOnStageChange) DrainAll(); else ClearAll();
    }

    // Новий рівень (або новий камінь): бар починається порожнім.
    // Якщо перед цим бар був майже повний, спершу добиваємо його до повного.
    // На рівні-планеті бар навпаки одразу повний (його потім зменшує руйнування кори).
    void ResetForNewLevel()
    {
        PlanetGenerator pg = planetMode ? FindFirstObjectByType<PlanetGenerator>() : null;
        int sceneNow = SceneManager.GetActiveScene().handle;

        // повторний сигнал того ж рівня-планети (sceneLoaded, потім Revealing): бар уже повний, не чіпаємо
        if (pg != null && planet == pg && rock == trackedRock && sceneNow == lastScene)
        {
            levelChangedFlag = false;
            lastLevelScale = rock.levelScale;
            return;
        }

        bool completed = lastShown >= levelCompleteThreshold;
        if (pg != planet) planetColored = false;
        planet = pg;

        lastScene = sceneNow;
        lastStage = rock.Stage;
        lastLevelScale = rock.levelScale;
        baseline = rock.StageProgress;
        levelChangedFlag = false;
        trackedRock = rock;
        spawnTimer = 0f;
        lastShown = 0f;
        FinishAndClear(completed);

        // на планеті бар одразу повний (без падіння пікселів): початковий стан виставиться миттєво
        if (planet != null) synced = false;
    }

    [ContextMenu("Rebuild")]
    void Rebuild()
    {
        // прибираємо старі пікселі
        foreach (var p in pixels)
            if (p != null && p.rt != null) Destroy(p.rt.gameObject);
        pixels.Clear();
        bursting = 0;
        placed = 0;
        synced = false;

        container.offsetMin = new Vector2(padLeft, padBottom);
        container.offsetMax = new Vector2(-padRight, -padTop);

        innerW = container.rect.width;
        innerH = container.rect.height;
        columns = Mathf.Max(1, columns);

        size = Mathf.Max(1f, Mathf.Floor(innerW / columns));
        rows = Mathf.FloorToInt(innerH / size);
        cells = rows > 0 ? columns * rows : 0;

        heights = new int[columns];
        grid = new Px[columns][];
        for (int c = 0; c < columns; c++) grid[c] = new Px[Mathf.Max(0, rows)];

        lastRect = root.rect.size;
        lastColumns = columns;
        lastPadL = padLeft; lastPadR = padRight; lastPadT = padTop; lastPadB = padBottom;
    }

    bool LayoutChanged()
    {
        return root.rect.size != lastRect || columns != lastColumns
            || padLeft != lastPadL || padRight != lastPadR
            || padTop != lastPadT || padBottom != lastPadB;
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;

        if (LayoutChanged()) Rebuild();

        // підписка на перехід між рівнями (Revealing = нова сцена готова)
        var tt = TierTransition.Instance;
        if (tt != subscribedTransition)
        {
            UnsubscribeTransition();
            if (tt != null)
            {
                tt.Revealing += OnTransitionRevealing;
                subscribedTransition = tt;
            }
        }

        // камінь знищено (Unity-null): шукаємо новий. Вимкнений на час переходу камінь НЕ вважається втраченим
        if (rock == null)
        {
            findTimer -= dt;
            if (findTimer <= 0f)
            {
                findTimer = 0.2f;
                FindRock();
            }
        }

        // підписка на події каменя
        if (rock != subscribedRock)
        {
            Unsubscribe();
            // історію кольорів лишаємо: вона потрібна, щоб добити бар до повного при завершенні рівня
            pendingColors.Clear();
            if (rock != null)
            {
                rock.PieceAbsorbed += OnPieceAbsorbed;
                subscribedRock = rock;
            }
        }

        fallBoost = 1f;

        if (rock != null && cells > 0)
        {
            // новий рівень: інша сцена, інший камінь, інший Level Scale або подія переходу
            int sceneId = SceneManager.GetActiveScene().handle;
            if (levelChangedFlag || sceneId != lastScene || rock != trackedRock
                || !Mathf.Approximately(rock.levelScale, lastLevelScale))
            {
                ResetForNewLevel();
            }

            // нова стадія: попередня завершена, тож добиваємо бар до повного й скидаємо трубку.
            // На планеті бар керується цілісністю кори, тому зміну стадії там не чіпаємо
            if (rock.Stage != lastStage)
            {
                bool advanced = rock.Stage > lastStage;
                lastStage = rock.Stage;
                if (planet == null)
                {
                    baseline = 0f;
                    lastShown = 0f;
                    FinishAndClear(advanced);
                }
            }

            float shown;
            if (planet != null)
            {
                // до кінця генерації бар повний, потім падає разом із цілісністю кори
                float integrity = planet.Ready ? planet.Integrity01 : 1f;
                shown = Mathf.Clamp01(1f - (1f - integrity) * Mathf.Max(1f, planetLossScale));
            }
            else
            {
                // прогрес упав (R): точка відліку не може бути вище за поточний прогрес
                float prog = rock.StageProgress;
                if (prog < baseline) baseline = prog;
                shown = baseline >= 1f ? 0f : (prog - baseline) / (1f - baseline);
                shown = Mathf.Clamp01(shown);
            }

            int wanted = Mathf.Clamp(Mathf.FloorToInt(shown * cells + 0.0001f), 0, cells);
            // округлення не повинно лишати повний прогрес без останнього пікселя
            if (shown >= 0.999f) wanted = cells;

            // перший запуск (або після Rebuild): початковий стан ставимо одразу, без падіння
            if (!synced)
            {
                synced = true;
                while (placed < wanted) Spawn(true);
            }

            // прогрес впав (R або руйнування кори): знімаємо верхні пікселі
            // рівень-планета: окремий звук, коли бар убуває
            if (planet != null && placed > wanted && SoundManager.Instance != null)
                SoundManager.Instance.PlayBarDrain((float)wanted / cells);
            while (placed > wanted) RemoveTop();

            // прогрес виріс: по одному пікселю з паузою; чим більше відставання, тим швидше
            int backlog = wanted - placed;
            if (backlog > 0)
            {
                fallBoost = Mathf.Min(maxCatchUpBoost, 1f + backlog * 0.5f / Mathf.Max(1, columns));
                float interval = spawnInterval / Mathf.Max(1f, backlog / 3f);

                spawnTimer -= dt;
                int guard = 8;
                while (placed < wanted && spawnTimer <= 0f && guard-- > 0)
                {
                    Spawn();
                    spawnTimer += interval;
                }
                if (placed >= wanted) spawnTimer = Mathf.Max(0f, spawnTimer);
            }
            else
            {
                spawnTimer = 0f;
            }

            lastShown = shown;
        }

        // планета згенерована: початкові пікселі (вони з'явились до генерації) фарбуємо в її кольори
        if (planet != null && planetColors && planet.Ready && !planetColored)
        {
            planetColored = true;
            RecolorPixels();
        }

        Step(dt);
    }

    void RecolorPixels()
    {
        foreach (var p in pixels)
        {
            if (p == null || p.img == null || p.state == State.Burst) continue;
            p.img.color = planet.RandomCrustColor();
        }
    }

    // ---------- пікселі ----------

    Color PickPaletteColor()
    {
        Color c;
        if (palette != null && palette.Length > 0)
            c = palette[Random.Range(0, palette.Length)];
        else
        {
            Color[] def =
            {
                new Color32(150, 150, 146, 255), new Color32(124, 124, 120, 255), new Color32(128, 100, 70, 255),
                new Color32(110, 84, 58, 255), new Color32(95, 160, 70, 255), new Color32(190, 70, 56, 255),
                new Color32(222, 196, 130, 255), new Color32(70, 110, 170, 255)
            };
            c = def[Random.Range(0, def.Length)];
        }
        float k = 1f + Random.Range(-brightnessJitter, brightnessJitter);
        return new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), 1f);
    }

    // Колір нового пікселя: випадковий серед уламків, всмоктаних після попереднього пікселя
    // (пропорції кольорів = пропорції того, що їв камінь). Нових немає: з історії. Історії немає: з палітри.
    Color PickPixelColor(bool useQueue)
    {
        // рівень-планета: колір із самої планети
        if (planet != null && planetColors) return planet.RandomCrustColor();

        if (useQueue && useAbsorbedColors)
        {
            if (pendingColors.Count > 0)
            {
                Color picked = pendingColors[Random.Range(0, pendingColors.Count)];

                // використані кольори переходять в історію
                historyColors.AddRange(pendingColors);
                while (historyColors.Count > Mathf.Max(1, maxHistoryColors)) historyColors.RemoveAt(0);
                pendingColors.Clear();
                return picked;
            }
            if (historyColors.Count > 0)
                return historyColors[Random.Range(0, historyColors.Count)];
        }
        return PickPaletteColor();
    }

    // instant: піксель одразу лягає на місце (без падіння).
    // absorbedColors: брати кольори всмоктаних уламків (для звичайного падіння це завжди так;
    // для початкового стану без анімації кольори беруться з палітри, якщо не вказано інакше)
    void Spawn(bool instant = false, bool absorbedColors = false)
    {
        // найнижча колонка (рівномірне наповнення), серед рівних вибір випадковий
        int min = int.MaxValue;
        for (int c = 0; c < columns; c++) min = Mathf.Min(min, heights[c]);
        if (min >= rows) return;

        candidates.Clear();
        for (int c = 0; c < columns; c++)
            if (heights[c] == min) candidates.Add(c);
        int col = candidates[Random.Range(0, candidates.Count)];
        int row = heights[col]++;
        placed++;

        var go = new GameObject("px", typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(container, false);
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.sizeDelta = new Vector2(size, size);

        var img = go.GetComponent<Image>();
        img.color = PickPixelColor(!instant || absorbedColors);
        img.raycastTarget = false;
        img.enabled = false;   // покажемо, коли піксель буде всередині трубки

        float offsetX = Mathf.Round((innerW - columns * size) * 0.5f);
        var p = new Px
        {
            rt = rt,
            img = img,
            x = offsetX + col * size,
            y = instant ? row * size : innerH + size * Random.Range(0.5f, Mathf.Max(0.5f, spawnHeightPixels)),
            targetY = row * size,
            state = instant ? State.Landed : State.Falling
        };
        img.enabled = instant;
        rt.anchoredPosition = new Vector2(p.x, p.y);

        grid[col][row] = p;
        pixels.Add(p);
    }

    void RemoveTop()
    {
        int best = -1, bestH = 0;
        for (int c = 0; c < columns; c++)
            if (heights[c] > bestH) { bestH = heights[c]; best = c; }
        if (best < 0) { placed = 0; return; }

        int row = heights[best] - 1;
        Px p = grid[best][row];
        grid[best][row] = null;
        heights[best]--;
        placed--;

        if (p != null)
        {
            if (burstOnRemove && p.rt != null) StartBurst(p);
            else
            {
                pixels.Remove(p);
                if (p.rt != null) Destroy(p.rt.gameObject);
            }
        }
    }

    // Піксель вибухає: спалахує, роздувається, розлітається з уламками, крутиться й поступово розчиняється
    void StartBurst(Px p)
    {
        if (bursting >= Mathf.Max(0, maxBurstPixels))
        {
            pixels.Remove(p);
            Destroy(p.rt.gameObject);
            return;
        }

        ArmBurst(p, size, 1f);

        // дрібні уламки: вилітають із того самого місця в різні боки
        for (int k = 0; k < burstShards && bursting < Mathf.Max(0, maxBurstPixels); k++)
        {
            var go = new GameObject("shard", typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(container, false);
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            float sz = size * Random.Range(0.3f, 0.6f);
            rt.sizeDelta = new Vector2(sz, sz);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            img.color = p.col;
            var sh = new Px { rt = rt, img = img, x = p.x + (size - sz) * 0.5f, y = p.y + (size - sz) * 0.5f, state = State.Burst };
            ArmBurst(sh, sz, 1.5f);   // уламки летять швидше
            pixels.Add(sh);
        }
    }

    void ArmBurst(Px p, float sz, float speedMul)
    {
        bursting++;
        p.col = p.img.color;
        p.sz = sz;
        p.state = State.Burst;
        p.rt.pivot = new Vector2(0.5f, 0.5f);   // крутиться навколо центру
        p.rt.SetAsLastSibling();                // поверх решти пікселів
        p.img.enabled = true;

        float speed = burstSpeed * innerH * speedMul;
        float side = p.x + sz * 0.5f - innerW * 0.5f;
        float dirX = side != 0f ? Mathf.Sign(side) : (Random.value < 0.5f ? -1f : 1f);

        // розліт у різні боки: переважно назовні, але з розкидом (і трохи в протилежний бік)
        p.vx = (dirX * Random.Range(0.1f, 1f) + Random.Range(-0.9f, 0.9f)) * speed;
        p.vy = Random.Range(-0.2f, 1f) * speed * burstUp;
        p.maxLife = Mathf.Max(0.05f, burstLifetime) * Random.Range(0.6f, 1.3f);
        p.life = 0f;
        p.spin = Random.Range(-1f, 1f) * burstSpin;
    }

    // Пікселі зникають одразу
    void ClearAll()
    {
        foreach (var p in pixels)
            if (p != null && p.rt != null) Destroy(p.rt.gameObject);
        pixels.Clear();
        bursting = 0;
        ResetGrid();
    }

    // Пікселі висипаються вниз з трубки, нижні ряди першими; трубка одразу вільна для нових
    void DrainAll()
    {
        if (grid == null) return;
        for (int c = 0; c < columns; c++)
        {
            for (int r = 0; r < grid[c].Length; r++)
            {
                Px p = grid[c][r];
                if (p == null) continue;
                p.state = State.Draining;
                p.vy = 0f;
                p.delay = r * drainRowDelay + Random.Range(0f, 0.05f);
            }
        }
        ResetGrid();
    }

    void ResetGrid()
    {
        if (grid == null) return;
        placed = 0;
        for (int c = 0; c < columns; c++)
        {
            heights[c] = 0;
            for (int r = 0; r < grid[c].Length; r++) grid[c][r] = null;
        }
    }

    void Step(float dt)
    {
        float g = gravity * innerH * fallBoost;

        for (int i = pixels.Count - 1; i >= 0; i--)
        {
            Px p = pixels[i];
            if (p == null || p.rt == null)
            {
                if (p != null && p.state == State.Burst) bursting = Mathf.Max(0, bursting - 1);
                pixels.RemoveAt(i);
                continue;
            }

            // розліт: спалах, роздування, політ, обертання, поступове зникання
            if (p.state == State.Burst)
            {
                p.life += dt;
                if (p.life >= p.maxLife)
                {
                    Destroy(p.rt.gameObject);
                    pixels.RemoveAt(i);
                    bursting = Mathf.Max(0, bursting - 1);
                    continue;
                }
                float t = p.life / p.maxLife;
                float hs = p.sz * 0.5f;
                p.vy -= burstGravity * innerH * dt;
                p.x += p.vx * dt;
                p.y += p.vy * dt;
                p.rt.anchoredPosition = new Vector2(p.x + hs, p.y + hs);
                p.rt.localEulerAngles = new Vector3(0f, 0f, p.spin * p.life);

                // спершу піксель роздувається (удар), потім зменшується
                float pop = t < 0.12f ? Mathf.Lerp(1f, burstPop, t / 0.12f) : Mathf.Lerp(burstPop, 0.15f, (t - 0.12f) / 0.88f);
                p.rt.localScale = Vector3.one * pop;

                // білий спалах на початку, потім справжній колір, під кінець прозорість
                Color c = Color.Lerp(Color.white, p.col, Mathf.Clamp01(t / 0.25f));
                c = Color.Lerp(p.col, c, burstFlash);
                c.a = 1f - t * t * t;
                p.img.color = c;
                continue;
            }

            if (p.state == State.Landed) { p.img.enabled = true; continue; }

            if (p.delay > 0f) { p.delay -= dt; continue; }

            p.vy += g * dt;
            p.y -= p.vy * dt;

            if (p.state == State.Falling && p.y <= p.targetY)
            {
                p.y = p.targetY;
                p.vy = 0f;
                p.state = State.Landed;
                // клац: чим вище ліг піксель, тим вищий тон
                if (SoundManager.Instance != null)
                    SoundManager.Instance.PlayBarPixel(p.targetY / Mathf.Max(1f, innerH));
            }
            else if (p.state == State.Draining && p.y < -size * 2f)
            {
                Destroy(p.rt.gameObject);
                pixels.RemoveAt(i);
                continue;
            }

            p.rt.anchoredPosition = new Vector2(p.x, p.state == State.Landed ? Mathf.Round(p.y) : p.y);
            p.img.enabled = p.y < innerH && p.y + size > 0f;
        }
    }
}