using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class PauseMenu : MonoBehaviour
{
    [SerializeField] private GameObject menu;
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button restartButton;
    [SerializeField] private Button exitButton;

    [Header("Перетягни сюди все, що треба ховати під час паузи")]
    [SerializeField] private GameObject[] objectsToHide;

    [Header("Затримка перед Restart / Exit, щоб догравав звук кліку")]
    [SerializeField] private float leaveDelay = 0.35f;

    public static bool IsPaused { get; private set; }
    private static PauseMenu instance;
    private bool leaving; // вже виходимо або перезапускаємось
    private bool endMode; // меню після кінцівки: без Resume та Escape

    private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
    private readonly List<Graphic> hiddenGraphics = new List<Graphic>();
    private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
    private readonly List<MonoBehaviour> disabledScripts = new List<MonoBehaviour>();

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            // Після Restart беремо свіжі посилання з нової сцени
            instance.objectsToHide = objectsToHide;
            gameObject.SetActive(false);
            Destroy(gameObject);
            return;
        }

        instance = this;
        IsPaused = false;
        DontDestroyOnLoad(gameObject);
        menu.SetActive(false);
    }

    private void Update()
    {
        // Поки догравається звук, не реагуємо ні на Escape, ні на кліки
        if (leaving) return;

        // Під час кінцівки паузи немає
        if (PlanetEndTrigger.IsEnding && !endMode) return;

        // Під час переходу між рівнями паузу відкрити не можна (а вже відкриту можна закрити)
        if (!IsPaused && TierTransition.Instance != null && TierTransition.Instance.IsBusy) return;

        if (!endMode && EscapePressed())
        {
            if (IsPaused) Resume();
            else Pause();
            return;
        }

        // Кліки перевіряємо самі, без EventSystem
        if (!IsPaused || !ClickPosition(out Vector2 position)) return;

        if (!endMode && IsOver(resumeButton, position)) Resume();
        else if (IsOver(restartButton, position)) Restart();
        else if (IsOver(exitButton, position)) Exit();
    }

    private void LateUpdate()
    {
        if (!IsPaused) return;

        // Не даємо іншим скриптам заблокувати курсор
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private bool EscapePressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.Escape);
#endif
    }

    private bool ClickPosition(out Vector2 position)
    {
#if ENABLE_INPUT_SYSTEM
        position = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
        return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
        position = Input.mousePosition;
        return Input.GetMouseButtonDown(0);
#endif
    }

    private bool IsOver(Button button, Vector2 position)
    {
        // null замість камери: Canvas у режимі Screen Space - Overlay
        return RectTransformUtility.RectangleContainsScreenPoint(
            (RectTransform)button.transform, position, null);
    }

    public void Pause()
    {
        IsPaused = true;

        HideObjects();

        // Вимикаємо твої скрипти на камері та її батьківських об'єктах
        disabledScripts.Clear();
        if (Camera.main != null)
        {
            foreach (MonoBehaviour script in Camera.main.GetComponentsInParent<MonoBehaviour>())
            {
                string space = script.GetType().Namespace;
                bool isUnityScript = space != null && space.StartsWith("Unity");

                if (script.enabled && !isUnityScript && script != this)
                {
                    script.enabled = false;
                    disabledScripts.Add(script);
                }
            }
        }

        menu.SetActive(true);
        Time.timeScale = 0f;
        AudioListener.pause = true;
    }

    // Викликається після кінцевої катсцени
    public static void ShowEndMenu()
    {
        if (instance == null)
        {
            Debug.LogWarning("[PauseMenu] Меню паузи немає: запускай гру з першої сцени");
            return;
        }

        instance.endMode = true;
        instance.resumeButton.gameObject.SetActive(false);
        if (!IsPaused) instance.Pause();
    }

    public void Resume()
    {
        IsPaused = false;
        menu.SetActive(false);

        ShowObjects();

        foreach (MonoBehaviour script in disabledScripts)
            if (script != null) script.enabled = true;

        disabledScripts.Clear();

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        Time.timeScale = 1f;
        AudioListener.pause = false;
    }

    private void HideObjects()
    {
        if (objectsToHide == null) return;

        foreach (GameObject target in objectsToHide)
        {
            if (target == null) continue;

            foreach (Canvas canvas in target.GetComponentsInChildren<Canvas>())
                if (canvas.enabled && !canvas.transform.IsChildOf(transform))
                {
                    canvas.enabled = false;
                    hiddenCanvases.Add(canvas);
                }

            foreach (Graphic graphic in target.GetComponentsInChildren<Graphic>())
                if (graphic.enabled && !graphic.transform.IsChildOf(transform))
                {
                    graphic.enabled = false;
                    hiddenGraphics.Add(graphic);
                }

            foreach (Renderer item in target.GetComponentsInChildren<Renderer>())
                if (item.enabled && !item.transform.IsChildOf(transform))
                {
                    item.enabled = false;
                    hiddenRenderers.Add(item);
                }
        }
    }

    private void ShowObjects()
    {
        foreach (Canvas canvas in hiddenCanvases)
            if (canvas != null) canvas.enabled = true;

        foreach (Graphic graphic in hiddenGraphics)
            if (graphic != null) graphic.enabled = true;

        foreach (Renderer item in hiddenRenderers)
            if (item != null) item.enabled = true;

        hiddenCanvases.Clear();
        hiddenGraphics.Clear();
        hiddenRenderers.Clear();
    }

    public void Restart()
    {
        if (!leaving) StartCoroutine(RestartAfterSound());
    }

    public void Exit()
    {
        if (!leaving) StartCoroutine(ExitAfterSound());
    }

    private IEnumerator RestartAfterSound()
    {
        leaving = true;

        // Realtime, бо на паузі timeScale = 0
        yield return new WaitForSecondsRealtime(leaveDelay);

        Resume();

        // Видаляємо все, що переходило між сценами (камінь, менеджери, це меню)
        GameObject probe = new GameObject("probe");
        DontDestroyOnLoad(probe);
        foreach (GameObject root in probe.scene.GetRootGameObjects())
            Destroy(root);

        instance = null;
        SceneManager.LoadScene(0);
    }

    private IEnumerator ExitAfterSound()
    {
        leaving = true;
        yield return new WaitForSecondsRealtime(leaveDelay);

#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}