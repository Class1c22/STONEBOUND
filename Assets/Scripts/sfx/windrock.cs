using UnityEngine;

// Постав на камінь. AudioSource створюється сам.
// Чим швидше рухається камінь, тим голосніший вітер.
[RequireComponent(typeof(Rigidbody))]
public class RockWindSound : MonoBehaviour
{
    [Tooltip("Зациклений звук вітру")]
    public AudioClip windClip;
    [Tooltip("Нижче цієї швидкості вітру не чути")]
    public float minSpeed = 2f;
    [Tooltip("На цій швидкості гучність максимальна")]
    public float maxSpeed = 30f;
    [Range(0f, 1f)] public float maxVolume = 0.4f;
    [Tooltip("Як швидко гучність реагує на зміну швидкості")]
    public float smooth = 6f;

    Rigidbody rb;
    AudioSource source;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();

        source = gameObject.AddComponent<AudioSource>();
        source.clip = windClip;
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
    }

    void Start()
    {
        if (windClip != null) source.Play();
    }

    void Update()
    {
        if (windClip == null) return;

        float speed = rb.isKinematic ? 0f : rb.linearVelocity.magnitude;
        float target = Mathf.InverseLerp(minSpeed, maxSpeed, speed) * maxVolume;

        source.volume = Mathf.Lerp(source.volume, target, smooth * Time.unscaledDeltaTime);

        if (!source.isPlaying) source.Play();
    }
}