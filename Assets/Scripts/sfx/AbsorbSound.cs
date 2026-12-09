using UnityEngine;
using UnityEngine.InputSystem;

public class AbsorbSound : MonoBehaviour
{
    public AudioSource startSource;
    public AudioSource loopSource;
    public AudioClip startClip;     // реверсний whoosh
    public AudioClip loopClip;      // зациклений vacuum/wind
    public Key absorbKey = Key.E;

    public float minPitch = 0.8f;
    public float maxPitch = 1.5f;
    public float pitchRiseSpeed = 0.5f;
    [Range(0f, 1f)] public float maxVolume = 0.8f;
    public float fadeSpeed = 4f;

    bool absorbing;
    float pitch;

    void Awake()
    {
        loopSource.clip = loopClip;
        loopSource.loop = true;
        loopSource.playOnAwake = false;
        loopSource.volume = 0f;
        loopSource.pitch = minPitch;
        loopSource.spatialBlend = 0f;
        startSource.playOnAwake = false;
        startSource.loop = false;
        startSource.spatialBlend = 0f;
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;

        if (kb[absorbKey].wasPressedThisFrame)
        {
            absorbing = true;
            pitch = minPitch;
            if (startClip != null) startSource.PlayOneShot(startClip);
            if (!loopSource.isPlaying) loopSource.Play();
        }
        if (kb[absorbKey].wasReleasedThisFrame)
            absorbing = false;

        float targetVolume = absorbing ? maxVolume : 0f;
        loopSource.volume = Mathf.MoveTowards(loopSource.volume, targetVolume, fadeSpeed * Time.deltaTime);

        pitch = Mathf.MoveTowards(pitch, absorbing ? maxPitch : minPitch,
                                  pitchRiseSpeed * (absorbing ? 1f : 2f) * Time.deltaTime);
        loopSource.pitch = pitch;

        if (!absorbing && loopSource.volume <= 0.001f && loopSource.isPlaying)
            loopSource.Stop();
    }
}