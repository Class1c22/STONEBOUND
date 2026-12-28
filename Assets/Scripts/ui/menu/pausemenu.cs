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

    private static PauseMenu instance;

    private readonly List<Canvas> hiddenCanvases = new List<Canvas>();
    private bool isPaused;
    private CursorLockMode previousLockState;
    private bool previousCursorVisible;

    private void Awake()
    {
        // Якщо меню вже прийшло з попередньої сцени, копію видаляємо
        if (instance != null && instance != this)
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
            return;
        }

        instance = this;
        DontDestroyOnLoad(gameObject); // працює тільки для кореневого об'єкта

        resumeButton.onClick.AddListener(Resume);
        restartButton.onClick.AddListener(Restart);
        exitButton.onClick.AddListener(Exit);

        menu.SetActive(false);
    }

    private void Update()
    {
        if (!EscapePressed()) return;

        if (isPaused) Resume();
        else Pause();
    }

    private bool EscapePressed()
    {
#if ENABLE_INPUT_SYSTEM
        return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
        return Input.GetKeyDown(KeyCode.Escape);
#endif
    }

    public void Pause()
    {
        isPaused = true;

        // Ховаємо весь інший UI і запам'ятовуємо, що саме сховали
        hiddenCanvases.Clear();
        foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (canvas.enabled && !canvas.transform.IsChildOf(transform))
            {
                canvas.enabled = false;
                hiddenCanvases.Add(canvas);
            }
        }

        previousLockState = Cursor.lockState;
        previousCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        menu.SetActive(true);
        Time.timeScale = 0f;
        AudioListener.pause = true;
    }

    public void Resume()
    {
        isPaused = false;
        menu.SetActive(false);

        foreach (Canvas canvas in hiddenCanvases)
        {
            if (canvas != null) canvas.enabled = true;
        }
        hiddenCanvases.Clear();

        Cursor.lockState = previousLockState;
        Cursor.visible = previousCursorVisible;

        Time.timeScale = 1f;
        AudioListener.pause = false;
    }

    public void Restart()
    {
        Resume();
        SceneManager.LoadScene(0); // перша сцена у списку = початок гри
    }

    public void Exit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}