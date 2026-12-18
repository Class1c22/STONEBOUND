using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;

// Вимикає головний камінь, його керування, камеру і ігровий UI, вмикає камеру синематики й запускає Timeline.
// Після завершення Timeline сам знаходить фінальний екран (EndGameScreen) і показує його.
// Додатково викликає onCinematicEnd (якщо там є свої підʼєднання, автопоказ екрана не дублюється).
public class EndingCinematicStarter : MonoBehaviour
{
    public PlayableDirector director;

    [Header("Камера синематики")]
    public Camera cinemaCamera;

    [Header("Обʼєкти синематики (rockmove, CinemaObjects) — увімкнуться на старті")]
    public GameObject[] enableObjects;

    [Header("Додатково вимкнути (необовʼязково: UI знаходиться сам)")]
    public GameObject[] disableObjects;

    [Header("Додатково вимкнути скрипти")]
    public Behaviour[] disableScripts;

    [Header("Не вимикати ніколи (GameManager, Canvas фінального екрана)")]
    public GameObject[] keepObjects;

    [Header("Автопошук старого каменя (можна лишити як є)")]
    public string[] rockScriptNames = { "RockAbsorber", "PlanetRockController", "RockController" };
    public string[] cameraScriptNames = { "PlanetCamera", "FollowCamera" };
    public string rockNamePart = "rock";
    public string rockTag = "";  // необовʼязково

    [Header("Обʼєкти з цими скриптами не вимикаються (за назвою класу)")]
    public string[] criticalScriptNames = { "PlanetGenerator", "VoxelWorld", "PlanetEndTrigger", "EndTrigger" };

    [Header("Автопошук UI")]
    [Tooltip("Сам знайти й сховати ігровий UI (Canvas-и, HUD) на старті синематики")]
    public bool autoHideUI = true;
    [Tooltip("Додатково ховати обʼєкти з такими частинами імені (будь-де в сцені), напр. PixelTubeBar, HUD")]
    public string[] uiNameParts = { "PixelTubeBar", "HUD" };
    [Tooltip("Сам знайти EndGameScreen і показати його в кінці синематики")]
    public bool autoShowEndScreen = true;
    [Tooltip("Фінальний екран (порожньо = знайдеться сам, навіть вимкнений)")]
    public EndGameScreen endScreen;

    [Header("Запуск")]
    public bool playOnStart = false;
    [Tooltip("Почати Timeline з нуля")]
    public bool restartTimeline = true;
    [Tooltip("Вимкнути AudioListener на старій камері (якщо не вимкнулась разом з обʼєктом)")]
    public bool fixAudioListeners = true;

    [Header("Кінець катсцени")]
    [Tooltip("За скільки секунд до кінця Timeline вважати катсцену завершеною")]
    public float endTimeTolerance = 0.05f;
    [Tooltip("Необовʼязково: додаткові дії в кінці. EndGameScreen.Show підʼєднувати не треба")]
    public UnityEvent onCinematicEnd;

    bool started;

    void Start()
    {
        if (playOnStart) Begin();
    }

    // Чи належить обʼєкт синематиці або списку захищених (його не можна вимикати)
    bool IsCinema(Transform t)
    {
        if (t == null) return false;
        if (cinemaCamera && t.IsChildOf(cinemaCamera.transform)) return true;
        if (t.IsChildOf(transform)) return true;
        if (director && t.IsChildOf(director.transform)) return true;
        if (enableObjects != null)
            foreach (var e in enableObjects)
                if (e && t.IsChildOf(e.transform)) return true;
        if (keepObjects != null)
            foreach (var k in keepObjects)
                if (k && t.IsChildOf(k.transform)) return true;
        return false;
    }

    // Чи є в обʼєкті (або його дітях) щось, що не можна вимикати
    bool ContainsCinema(Transform root)
    {
        if (root == null) return false;
        if (cinemaCamera && cinemaCamera.transform.IsChildOf(root)) return true;
        if (director && director.transform.IsChildOf(root)) return true;
        if (transform.IsChildOf(root)) return true;
        if (enableObjects != null)
            foreach (var e in enableObjects)
                if (e && e.transform.IsChildOf(root)) return true;
        if (keepObjects != null)
            foreach (var k in keepObjects)
                if (k && k.transform.IsChildOf(root)) return true;
        return false;
    }

    // Обʼєкти, які не можна вимикати, бо на них тримається решта гри (перевірка за назвою класу)
    bool IsCritical(GameObject go)
    {
        if (go.GetComponent<PlayableDirector>() != null) return true;
        foreach (var mb in go.GetComponents<MonoBehaviour>())
            if (mb && NameIn(mb.GetType().Name, criticalScriptNames)) return true;
        return false;
    }

    // Те саме, але для обʼєкта разом з усіма дітьми
    bool ContainsCritical(GameObject go)
    {
        if (go.GetComponentInChildren<PlayableDirector>(true) != null) return true;
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            if (mb && NameIn(mb.GetType().Name, criticalScriptNames)) return true;
        return false;
    }

    static bool NameIn(string typeName, string[] names)
    {
        if (names == null) return false;
        foreach (var n in names)
            if (!string.IsNullOrEmpty(n) && typeName == n) return true;
        return false;
    }

    static bool NameHas(string objName, string[] parts)
    {
        if (parts == null) return false;
        string low = objName.ToLower();
        foreach (var p in parts)
            if (!string.IsNullOrEmpty(p) && low.Contains(p.ToLower())) return true;
        return false;
    }

    // ---------- UI ----------

    void FindEndScreen()
    {
        if (endScreen == null)
            endScreen = FindFirstObjectByType<EndGameScreen>(FindObjectsInactive.Include);
    }

    bool IsEndScreenPart(Transform t)
    {
        if (endScreen == null || t == null) return false;
        Transform es = endScreen.transform;
        // обʼєкт містить фінальний екран, або є його предком / нащадком
        return es.IsChildOf(t) || t.IsChildOf(es);
    }

    bool CanHideUI(Transform t)
    {
        if (t == null) return false;
        if (IsEndScreenPart(t)) return false;
        if (ContainsCinema(t) || IsCinema(t)) return false;
        if (ContainsCritical(t.gameObject)) return false;
        return true;
    }

    void HideUI(HashSet<GameObject> toHide)
    {
        // 1) усі Canvas-и верхнього рівня
        foreach (var cv in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!cv || !cv.gameObject.activeInHierarchy) continue;
            Canvas root = cv.rootCanvas;
            if (root != cv) continue;   // працюємо лише з кореневими

            if (CanHideUI(root.transform))
            {
                toHide.Add(root.gameObject);
            }
            else if (IsEndScreenPart(root.transform))
            {
                // фінальний екран живе на тому самому Canvas, що й HUD: ховаємо лише діти, які не містять екран
                for (int i = 0; i < root.transform.childCount; i++)
                {
                    Transform ch = root.transform.GetChild(i);
                    if (ch.gameObject.activeSelf && CanHideUI(ch)) toHide.Add(ch.gameObject);
                }
            }
        }

        // 2) обʼєкти за частиною імені (PixelTubeBar, HUD тощо), навіть якщо це не Canvas
        if (uiNameParts != null && uiNameParts.Length > 0)
        {
            foreach (var tr in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (!tr || !tr.gameObject.activeInHierarchy) continue;
                if (!NameHas(tr.name, uiNameParts)) continue;
                if (CanHideUI(tr)) toHide.Add(tr.gameObject);
            }
        }
    }

    // ---------- старт ----------

    [ContextMenu("Test Begin")]
    public void Begin()
    {
        if (started) return;
        started = true;

        // фінальний екран шукаємо до того, як щось вимкнеться
        if (autoShowEndScreen || autoHideUI) FindEndScreen();

        // 0) явно задане в Inspector
        if (disableScripts != null)
            foreach (var b in disableScripts) if (b) b.enabled = false;
        if (disableObjects != null)
            foreach (var g in disableObjects) if (g) g.SetActive(false);

        var toHide = new HashSet<GameObject>();

        // 1) за скриптами каменя і камери
        foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (!mb || IsCinema(mb.transform)) continue;
            string tn = mb.GetType().Name;
            if (NameIn(tn, rockScriptNames) || NameIn(tn, cameraScriptNames))
                toHide.Add(mb.gameObject);
        }

        // 2) за тегом
        if (!string.IsNullOrEmpty(rockTag))
        {
            try
            {
                foreach (var go in GameObject.FindGameObjectsWithTag(rockTag))
                    if (!IsCinema(go.transform)) toHide.Add(go);
            }
            catch (UnityException) { }
        }

        // 3) за іменем + Rigidbody (лише якщо нічого не знайшли)
        if (toHide.Count == 0)
        {
            foreach (var rb in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
            {
                if (!rb || IsCinema(rb.transform)) continue;
                if (rb.name.ToLower().Contains(rockNamePart.ToLower()))
                    toHide.Add(rb.gameObject);
            }
        }

        // 4) стара головна камера
        if (Camera.main && !IsCinema(Camera.main.transform))
            toHide.Add(Camera.main.gameObject);

        // 5) ігровий UI (HUD, Canvas-и, смужки)
        if (autoHideUI) HideUI(toHide);

        foreach (var go in toHide)
        {
            if (go == null) continue;
            if (IsCritical(go))
            {
                // на цьому обʼєкті живе генератор/світ/тригер: вимикаємо лише камеру й скрипти каменя
                var cam = go.GetComponent<Camera>();
                if (cam) cam.enabled = false;
                var al = go.GetComponent<AudioListener>();
                if (al) al.enabled = false;
                foreach (var mb in go.GetComponents<MonoBehaviour>())
                    if (mb && (NameIn(mb.GetType().Name, rockScriptNames) || NameIn(mb.GetType().Name, cameraScriptNames)))
                        mb.enabled = false;
                continue;
            }
            Debug.Log("EndingCinematicStarter: вимикаю " + go.name);
            go.SetActive(false);
        }

        // Показати синематику
        if (enableObjects != null)
            foreach (var g in enableObjects) if (g) g.SetActive(true);

        if (cinemaCamera)
        {
            cinemaCamera.gameObject.SetActive(true);
            cinemaCamera.enabled = true;
            if (fixAudioListeners)
            {
                var listener = cinemaCamera.GetComponent<AudioListener>();
                if (listener) listener.enabled = true;
            }
        }

        if (director)
        {
            if (!director.gameObject.activeInHierarchy) director.gameObject.SetActive(true);
            if (restartTimeline) director.time = 0;
            director.Play();
            StartCoroutine(WaitForEnd());
        }
        else
        {
            Debug.LogWarning("[EndingCinematicStarter] PlayableDirector не призначено, Timeline не запуститься", this);
        }
    }

    // Чекає кінця Timeline за часом, тому працює і з Wrap Mode = Hold
    IEnumerator WaitForEnd()
    {
        // дочекатись, поки Timeline реально піде
        yield return null;

        while (director != null)
        {
            bool reachedEnd = director.duration > 0
                && director.time >= director.duration - endTimeTolerance;
            bool stopped = director.state != PlayState.Playing;

            if (reachedEnd || stopped) break;
            yield return null;
        }

        ShowEndScreen();
        onCinematicEnd?.Invoke();
    }

    // Знаходить фінальний екран, вмикає його та всіх його батьків і викликає Show
    void ShowEndScreen()
    {
        if (!autoShowEndScreen) return;

        // якщо Show уже підʼєднано вручну в onCinematicEnd, не дублюємо
        if (onCinematicEnd != null && onCinematicEnd.GetPersistentEventCount() > 0) return;

        FindEndScreen();
        if (endScreen == null)
        {
            Debug.LogWarning("[EndingCinematicStarter] EndGameScreen не знайдено в сцені", this);
            return;
        }

        for (Transform t = endScreen.transform; t != null; t = t.parent)
            if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);

        endScreen.Show();
    }
}