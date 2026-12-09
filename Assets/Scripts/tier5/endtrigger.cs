using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Фінальний екран після катсцени. Викликається з EndingCinematicStarter через Show().
public class EndGameScreen : MonoBehaviour
{
    [Header("UI")]
    public CanvasGroup panel;          // CanvasGroup на панелі фінального екрана
    public TMP_Text titleText;         // "КІНЕЦЬ"
    public TMP_Text subtitleText;      // додатковий рядок
    public Button restartButton;
    public Button quitButton;

    [Header("Налаштування")]
    public string title = "КІНЕЦЬ";
    [TextArea] public string subtitle = "Ти з'їв світ.";
    public float delayAfterCinematic = 1.5f;
    public float fadeDuration = 2f;
    [Tooltip("Індекс сцени в Build Settings, куди повертатись (0 = перша)")]
    public int restartSceneIndex = 0;

    bool shown;

    void Awake()
    {
        if (panel != null)
        {
            panel.alpha = 0f;
            panel.interactable = false;
            panel.blocksRaycasts = false;
            panel.gameObject.SetActive(false);
        }

        if (restartButton != null) restartButton.onClick.AddListener(Restart);
        if (quitButton != null) quitButton.onClick.AddListener(Quit);
    }

    public void Show()
    {
        if (shown) return;
        shown = true;
        StartCoroutine(ShowRoutine());
    }

    IEnumerator ShowRoutine()
    {
        yield return new WaitForSecondsRealtime(delayAfterCinematic);

        if (titleText != null) titleText.text = title;
        if (subtitleText != null) subtitleText.text = subtitle;

        if (panel == null) yield break;

        panel.gameObject.SetActive(true);

        float t = 0f;
        while (t < fadeDuration)
        {
            t += Time.unscaledDeltaTime;
            panel.alpha = Mathf.Clamp01(t / fadeDuration);
            yield return null;
        }

        panel.alpha = 1f;
        panel.interactable = true;
        panel.blocksRaycasts = true;

        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    void Restart()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene(restartSceneIndex);
    }

    void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}