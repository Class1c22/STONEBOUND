using System.Collections;
using UnityEngine;
using UnityEngine.Events;

// Повісь на порожній об'єкт у сцені-планеті.
// Коли бар (за тією ж формулою, що в PixelTubeBar) падає до 0: вибух планети, потім синематика.
public class PlanetEndTrigger : MonoBehaviour
{
    public PlanetGenerator planet;
    public PlanetExplosion explosion;
    public EndingCinematicStarter cinematic;
    [Tooltip("Порожньо = береться з PixelTubeBar, або 10")]
    public float planetLossScale = 10f;
    [Tooltip("Бар <= цього значення вважається порожнім")]
    public float emptyThreshold = 0.001f;
    [Tooltip("Скільки секунд дивитись на вибух до запуску синематики")]
    public float delayAfterExplosion = 3f;
    public UnityEvent onEnd;

    bool fired;

    void Update()
    {
        if (fired) return;
        if (planet == null) planet = FindFirstObjectByType<PlanetGenerator>();
        if (explosion == null) explosion = FindFirstObjectByType<PlanetExplosion>();
        if (cinematic == null) cinematic = FindFirstObjectByType<EndingCinematicStarter>();
        if (planet == null || !planet.Ready) return;

        float scale = planetLossScale;
        var bar = FindFirstObjectByType<PixelTubeBar>();
        if (bar != null) scale = bar.planetLossScale;

        float shown = Mathf.Clamp01(1f - (1f - planet.Integrity01) * Mathf.Max(1f, scale));
        if (shown <= emptyThreshold)
        {
            fired = true;
            StartCoroutine(EndRoutine());
        }
    }

    IEnumerator EndRoutine()
    {
        Debug.Log("[PlanetEndTrigger] Бар порожній, кінець гри");
        if (explosion != null) explosion.Explode();
        yield return new WaitForSecondsRealtime(delayAfterExplosion);
        if (cinematic != null) cinematic.Begin();
        else Debug.LogWarning("[PlanetEndTrigger] Немає EndingCinematicStarter у сцені");
        onEnd?.Invoke();
    }
}