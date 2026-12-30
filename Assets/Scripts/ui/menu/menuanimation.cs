using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[DefaultExecutionOrder(-100)] // виконується раніше за PauseMenu, поки меню ще відкрите
public class MenuButtonsAnimator : MonoBehaviour
{
    [SerializeField] private RectTransform resumeButton;
    [SerializeField] private RectTransform restartButton;
    [SerializeField] private RectTransform exitButton;

    private readonly string[] inTriggers = { "resume", "restart", "exit" };
    private readonly string[] outTriggers = { "resumeout", "restatout", "exitout" };
    private RectTransform[] buttons;
    private int hovered = -1;
    private bool clicked;
    private bool wasOpen;
    private float lastClickTime = -10f;

    private void Awake()
    {
        buttons = new[] { resumeButton, restartButton, exitButton };
    }

    private void Update()
    {
        bool open = restartButton.gameObject.activeInHierarchy; // Resume після кінцівки прихований
        if (open != wasOpen)
        {
            wasOpen = open;
            if (open) SoundManager.Instance?.PlayMenuOpen();
            // після кліку по кнопці звук закриття не накладаємо
            else if (Time.unscaledTime - lastClickTime > 0.3f) SoundManager.Instance?.PlayMenuClose();
        }

        // Меню закрите: забуваємо, на що наводились
        if (!open)
        {
            hovered = -1;
            clicked = false;
            return;
        }

#if ENABLE_INPUT_SYSTEM
        if (Mouse.current == null) return;
        Vector2 mouse = Mouse.current.position.ReadValue();
        bool press = Mouse.current.leftButton.wasPressedThisFrame;
        bool release = Mouse.current.leftButton.wasReleasedThisFrame;
#else
        Vector2 mouse = Input.mousePosition;
        bool press = Input.GetMouseButtonDown(0);
        bool release = Input.GetMouseButtonUp(0);
#endif
        int now = -1;
        for (int i = 0; i < buttons.Length; i++)
            if (buttons[i].gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(buttons[i], mouse, null))
                now = i;

        if ((press || release) && now >= 0)
        {
            // звук лише на натискання, щоб не грав двічі
            if (press)
            {
                lastClickTime = Time.unscaledTime;
                SoundManager.Instance?.PlayUIClick(now);
            }
            ToIdle(now);
            hovered = now;
            clicked = true; // поки мишка на кнопці, анімацію не повторюємо
            return;
        }

        if (now == hovered) return;

        if (hovered >= 0 && !clicked)
        {
            Fire(hovered, outTriggers[hovered], inTriggers[hovered]);
            if (now < 0) SoundManager.Instance?.PlayUIUnhover();
        }
        if (now >= 0)
        {
            Fire(now, inTriggers[now], outTriggers[now]);
            SoundManager.Instance?.PlayUIHover();
        }
        hovered = now;
        clicked = false;
    }

    private void ToIdle(int index)
    {
        Animator animator = buttons[index].GetComponent<Animator>();
        if (animator == null) animator = GetComponent<Animator>();
        if (animator == null) return;

        animator.ResetTrigger(inTriggers[index]);
        animator.ResetTrigger(outTriggers[index]);
        animator.Play("idle", 0, 0f);
        animator.Update(0f); // застосувати одразу, до закриття меню
    }

    private void Fire(int index, string trigger, string opposite)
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
        animator.ResetTrigger(opposite); // щоб старий тригер не спрацював пізніше
        animator.SetTrigger(trigger);
    }
}