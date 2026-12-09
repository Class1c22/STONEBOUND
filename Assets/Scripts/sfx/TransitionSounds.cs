using UnityEngine;

public class TransitionSounds : MonoBehaviour
{
    bool hooked;

    void OnEnable()
    {
        TryHook();
    }

    void Update()
    {
        if (!hooked) TryHook();   // TierTransition може з'явитись пізніше
    }

    void TryHook()
    {
        if (TierTransition.Instance == null) return;
        TierTransition.Instance.Departing += OnDeparting;
        hooked = true;
    }

    void OnDisable()
    {
        if (hooked && TierTransition.Instance != null)
            TierTransition.Instance.Departing -= OnDeparting;
        hooked = false;
    }

    void OnDeparting()
    {
        if (SoundManager.Instance != null) SoundManager.Instance.PlayTierUp();
    }
}