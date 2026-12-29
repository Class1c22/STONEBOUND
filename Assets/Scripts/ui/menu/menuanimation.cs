using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public class MenuButtonsAnimator : MonoBehaviour
{
    [SerializeField] private RectTransform resumeButton;
    [SerializeField] private RectTransform restartButton;
    [SerializeField] private RectTransform exitButton;

    private readonly string[] states = { "resume_h", "restart_h", "exit_h" };
    private RectTransform[] buttons;
    private int hovered = -1;

    private void Awake()
    {
        buttons = new[] { resumeButton, restartButton, exitButton };
    }

    private void Update()
    {
        // Меню закрите: забуваємо, на що наводились
        if (!resumeButton.gameObject.activeInHierarchy)
        {
            hovered = -1;
            return;
        }

#if ENABLE_INPUT_SYSTEM
        if (Mouse.current == null) return;
        Vector2 mouse = Mouse.current.position.ReadValue();
#else
        Vector2 mouse = Input.mousePosition;
#endif
        int now = -1;
        for (int i = 0; i < buttons.Length; i++)
            if (RectTransformUtility.RectangleContainsScreenPoint(buttons[i], mouse, null))
                now = i;

        if (now == hovered) return;

        if (hovered >= 0) Play(hovered, "idle");
        if (now >= 0) Play(now, states[now]);
        hovered = now;
    }

    private void Play(int index, string state)
    {
        // Спочатку Animator самої кнопки, а якщо його немає, то спільний
        Animator animator = buttons[index].GetComponent<Animator>();
        if (animator == null) animator = GetComponent<Animator>();

        if (animator == null)
        {
            Debug.LogWarning("Немає Animator для " + buttons[index].name);
            return;
        }

        animator.updateMode = AnimatorUpdateMode.UnscaledTime;
        animator.Play(state, 0, 0f);
    }
}