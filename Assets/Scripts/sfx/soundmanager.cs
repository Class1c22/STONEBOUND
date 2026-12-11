using UnityEngine;


public class SoundManager : MonoBehaviour
{
    public static SoundManager Instance { get; private set; }

    [Header("Пул")]
    public int poolSize = 16;
    [Range(0f, 1f)] public float sfxVolume = 1f;

    [Header("Руйнування кубиків")]
    public AudioClip[] breakClips;
    [Range(0f, 1f)] public float breakVolume = 0.6f;
    [Tooltip("Мінімальна пауза між звуками руйнування, секунд")]
    public float breakMinInterval = 0.04f;

    [Header("Уламки")]
    public AudioClip[] debrisClips;
    [Range(0f, 1f)] public float debrisVolume = 0.3f;
    public float debrisMinInterval = 0.06f;

    [Header("Вибух (R)")]
    public AudioClip[] blastClips;
    [Range(0f, 1f)] public float blastVolume = 1f;

    [Header("Всмоктування (E): один уламок")]
    public AudioClip[] absorbPopClips;
    [Range(0f, 1f)] public float absorbPopVolume = 0.35f;
    public float absorbPopMinInterval = 0.05f;

    [Header("Камінь")]
    public AudioClip[] landClips;
    [Range(0f, 1f)] public float landVolume = 0.8f;

    [Header("Перехід між рівнями")]
    public AudioClip tierUpClip;
    [Range(0f, 1f)] public float tierUpVolume = 1f;


    AudioSource[] pool;
    int next;
    float lastBreak, lastDebris, lastPop;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        pool = new AudioSource[poolSize];
        for (int i = 0; i < poolSize; i++)
        {
            var go = new GameObject("SFX_" + i);
            go.transform.SetParent(transform);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            pool[i] = s;
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------- загальні ----------

    // pos = null → 2D звук (однаково чутно всюди)
    public void Play(AudioClip clip, float volume = 1f, float pitchRandom = 0.1f, Vector3? pos = null)
    {
        if (clip == null) return;

        AudioSource s = pool[next];
        next = (next + 1) % pool.Length;

        s.Stop();
        s.clip = clip;
        s.volume = Mathf.Clamp01(volume * sfxVolume);
        s.pitch = 1f + Random.Range(-pitchRandom, pitchRandom);
        s.loop = false;

        if (pos.HasValue)
        {
            s.transform.position = pos.Value;
            s.spatialBlend = 1f;
            s.minDistance = 5f;
            s.maxDistance = 120f;
            s.rolloffMode = AudioRolloffMode.Linear;
        }
        else
        {
            s.spatialBlend = 0f;
        }
        s.Play();
    }

    public void PlayRandom(AudioClip[] clips, float volume = 1f, float pitchRandom = 0.1f, Vector3? pos = null)
    {
        if (clips == null || clips.Length == 0) return;
        Play(clips[Random.Range(0, clips.Length)], volume, pitchRandom, pos);
    }

    // ---------- готові виклики ----------

    public void PlayBreak(Vector3 pos)
    {
        if (Time.unscaledTime - lastBreak < breakMinInterval) return;
        lastBreak = Time.unscaledTime;
        PlayRandom(breakClips, breakVolume, 0.15f, pos);
    }

    public void PlayDebris(Vector3 pos)
    {
        if (Time.unscaledTime - lastDebris < debrisMinInterval) return;
        lastDebris = Time.unscaledTime;
        PlayRandom(debrisClips, debrisVolume, 0.2f, pos);
    }

    public void PlayBlast(Vector3 pos)
    {
        PlayRandom(blastClips, blastVolume, 0.05f);   // 2D, щоб вибух було чути завжди
    }

    public void PlayAbsorbPop()
    {
        if (Time.unscaledTime - lastPop < absorbPopMinInterval) return;
        lastPop = Time.unscaledTime;
        PlayRandom(absorbPopClips, absorbPopVolume, 0.25f);
    }

    public void PlayLand(float impactSpeed = 10f)
    {
        float v = Mathf.Clamp01(impactSpeed / 15f) * landVolume;
        PlayRandom(landClips, v, 0.1f);
    }

    public void PlayTierUp()
    {
        Play(tierUpClip, tierUpVolume, 0f);
    }
}