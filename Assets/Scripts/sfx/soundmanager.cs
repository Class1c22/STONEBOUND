using UnityEngine;
using UnityEngine.Audio;

public class SoundManager : MonoBehaviour
{
    public static SoundManager Instance { get; private set; }

    [Header("Пул")]
    public int poolSize = 24;
    [Range(0f, 1f)] public float sfxVolume = 1f;
    [Tooltip("Необов'язково: група AudioMixer для всіх звуків")]
    public AudioMixerGroup sfxGroup;

    [Header("3D налаштування")]
    public float minDistance = 5f;
    public float maxDistance = 120f;

    [Header("Меню (UI)")]
    public AudioClip uiHoverClip;
    [Range(0f, 1f)] public float uiHoverVolume = 0.5f;
    public AudioClip uiUnhoverClip;
    [Range(0f, 1f)] public float uiUnhoverVolume = 0.35f;
    public AudioClip uiResumeClip;
    public AudioClip uiRestartClip;
    public AudioClip uiExitClip;
    [Range(0f, 1f)] public float uiClickVolume = 0.8f;
    public AudioClip uiMenuOpenClip;
    public AudioClip uiMenuCloseClip;
    [Range(0f, 1f)] public float uiMenuVolume = 0.6f;

    [Header("Руйнування кубиків")]
    public AudioClip[] breakClips;
    [Range(0f, 1f)] public float breakVolume = 0.6f;
    [Tooltip("Мінімальна пауза між звуками руйнування, секунд")]
    public float breakMinInterval = 0.04f;

    [Header("Уламки")]
    public AudioClip[] debrisClips;
    [Range(0f, 1f)] public float debrisVolume = 0.3f;
    public float debrisMinInterval = 0.06f;
    [Range(0f, 0.3f)] public float debrisPitchRandom = 0.05f;

    [Header("Падіння уламків / шматків")]
    public AudioClip[] hitClips;
    [Range(0f, 1f)] public float hitVolume = 0.4f;
    [Tooltip("Нижче цієї швидкості удару звуку немає")]
    public float hitMinImpact = 2f;
    [Tooltip("На цій швидкості гучність максимальна")]
    public float hitMaxImpact = 15f;
    [Tooltip("Глобальний тротлінг, секунд")]
    public float hitMinInterval = 0.03f;
    [Tooltip("Маса, на якій тон найнижчий")]
    public float hitMaxMass = 50f;
    [Tooltip("Найнижчий тон (важкі уламки)")]
    [Range(0.1f, 3f)] public float hitMinPitch = 0.9f;
    [Tooltip("Найвищий тон (легкі уламки)")]
    [Range(0.1f, 3f)] public float hitMaxPitch = 1.1f;
    [Tooltip("Випадковий розкид тону")]
    [Range(0f, 0.3f)] public float hitPitchRandom = 0.03f;

    [Header("Вибух (R)")]
    public AudioClip orbitClip;
    [Range(0f, 1f)] public float orbitVolume = 0.8f;
    [Tooltip("Сигнал, що кулдаун скінчився і R знову активна")]
    public AudioClip blastReadyClip;
    [Range(0f, 1f)] public float blastReadyVolume = 0.6f;

    [Header("Всмоктування (E): один уламок")]
    public AudioClip[] absorbPopClips;
    [Range(0f, 1f)] public float absorbPopVolume = 0.35f;
    public float absorbPopMinInterval = 0.05f;

    [Header("Прогрес-бар: піксель упав")]
    public AudioClip barPixelClip;
    [Range(0f, 1f)] public float barPixelVolume = 0.35f;
    [Tooltip("Тон на дні трубки")]
    [Range(0.1f, 3f)] public float barMinPitch = 0.8f;
    [Tooltip("Тон на самому верху")]
    [Range(0.1f, 3f)] public float barMaxPitch = 1.8f;
    [Tooltip("Випадковий розкид тону")]
    [Range(0f, 0.3f)] public float barPitchRandom = 0.08f;
    [Tooltip("Мінімальна пауза між клацами, секунд")]
    public float barMinInterval = 0.035f;

    [Header("Космос: прогрес-бар убуває")]
    public AudioClip barDrainClip;
    [Range(0f, 1f)] public float barDrainVolume = 0.5f;
    [Tooltip("Мінімальна пауза між звуками, секунд")]
    public float barDrainMinInterval = 0.07f;
    [Tooltip("Випадковий розкид тону")]
    [Range(0f, 0.6f)] public float barDrainPitchRandom = 0.3f;

    [Header("Вода")]
    public AudioClip[] splashClips;
    public AudioClip[] bigSplashClips;
    [Range(0f, 1f)] public float splashVolume = 0.7f;
    [Tooltip("Нижче цієї швидкості входу у воду сплеску немає")]
    public float splashMinImpact = 1.5f;
    [Tooltip("Мінімальна пауза між малими сплесками, секунд")]
    public float splashMinInterval = 0.06f;

    [Header("Камінь")]
    public AudioClip[] landClips;
    [Range(0f, 1f)] public float landVolume = 0.8f;
    [Tooltip("Нижче цієї швидкості приземлення звуку немає")]
    public float landMinSpeed = 1f;

    [Header("Перехід між рівнями")]
    public AudioClip tierUpClip;
    [Range(0f, 1f)] public float tierUpVolume = 1f;

    [Header("Хмарки (перехід між рівнями)")]
    [Tooltip("Звук, коли хмарки закривають екран")]
    public AudioClip cloudCoverClip;
    [Range(0f, 1f)] public float cloudCoverVolume = 0.9f;
    [Tooltip("Звук, коли хмарки розлітаються")]
    public AudioClip cloudRevealClip;
    [Range(0f, 1f)] public float cloudRevealVolume = 0.9f;
    [Tooltip("Зациклений звук, поки екран закритий і вантажиться сцена / планета")]
    public AudioClip waitLoopClip;
    [Range(0f, 1f)] public float waitLoopVolume = 0.6f;
    [Tooltip("За скільки секунд звук очікування плавно наростає")]
    public float waitFadeIn = 0.5f;
    [Tooltip("За скільки секунд звук очікування плавно затихає")]
    public float waitFadeOut = 0.4f;

    [Header("Вибух планети")]
    [Tooltip("Головний звук вибуху планети (2D, чути однаково всюди)")]
    public AudioClip planetExplosionClip;
    [Range(0f, 1f)] public float planetExplosionVolume = 1f;
    [Tooltip("Необов'язково: низький гул, що наздоганяє після вибуху")]
    public AudioClip planetRumbleClip;
    [Range(0f, 1f)] public float planetRumbleVolume = 0.7f;
    [Tooltip("Затримка гулу після вибуху, секунд")]
    public float planetRumbleDelay = 0.35f;

    [Header("Згоряння шматків планети")]
    public AudioClip[] chunkBurnClips;
    [Range(0f, 1f)] public float chunkBurnVolume = 0.35f;
    [Tooltip("Мінімальна пауза між звуками загоряння, секунд")]
    public float chunkBurnMinInterval = 0.08f;
    [Range(0f, 0.3f)] public float chunkBurnPitchRandom = 0.12f;

    AudioSource[] pool;
    AudioSource tierSource;    // окреме джерело: tierUp ніхто не обірве
    AudioSource orbitSource;   // окреме джерело: звук кружляння ніхто не обірве
    AudioSource planetSource;  // окреме джерело: вибух планети ніхто не обірве
    AudioSource rumbleSource;  // окреме джерело: гул після вибуху планети
    AudioSource cloudSource;   // окреме джерело: звуки хмарок (закриття / розліт)
    AudioSource waitSource;    // окреме джерело: зациклений звук очікування
    AudioSource uiSource;      // окреме джерело: меню, чути й на паузі
    bool waitWanted;
    int next;
    float lastBreak, lastDebris, lastPop, lastHit, lastBar, lastSplash, lastDrain, lastChunkBurn;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);

        pool = new AudioSource[Mathf.Max(1, poolSize)];
        for (int i = 0; i < pool.Length; i++)
            pool[i] = CreateSource("SFX_" + i, true);

        tierSource = CreateSource("SFX_TierUp", false);
        orbitSource = CreateSource("SFX_Orbit", false);
        planetSource = CreateSource("SFX_PlanetExplosion", false);
        rumbleSource = CreateSource("SFX_PlanetRumble", false);
        cloudSource = CreateSource("SFX_Clouds", false);
        waitSource = CreateSource("SFX_WaitLoop", false);
        waitSource.loop = true;
        uiSource = CreateSource("SFX_UI", false);
        uiSource.ignoreListenerPause = true;
    }

    // не даємо максимуму стати меншим за мінімум
    void OnValidate()
    {
        hitMaxPitch = Mathf.Max(hitMinPitch, hitMaxPitch);
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // плавне наростання / затихання звуку очікування (unscaled, щоб працювало і при timeScale = 0)
    void Update()
    {
        if (waitSource == null || !waitSource.isPlaying) return;

        float target = waitWanted ? Mathf.Clamp01(waitLoopVolume * sfxVolume) : 0f;
        float fade = waitWanted ? waitFadeIn : waitFadeOut;
        float step = (fade > 0f ? 1f / fade : 999f) * Time.unscaledDeltaTime;
        waitSource.volume = Mathf.MoveTowards(waitSource.volume, target, step);

        if (!waitWanted && waitSource.volume <= 0.001f)
            waitSource.Stop();
    }

    AudioSource CreateSource(string sourceName, bool spatial)
    {
        var go = new GameObject(sourceName);
        go.transform.SetParent(transform);
        var s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = false;
        s.outputAudioMixerGroup = sfxGroup;

        // 3D параметри задаються один раз
        s.minDistance = minDistance;
        s.maxDistance = maxDistance;
        s.rolloffMode = AudioRolloffMode.Linear;
        s.spatialBlend = spatial ? 1f : 0f;
        return s;
    }

    // Спочатку шукаємо вільне джерело, і лише якщо всі зайняті, перебиваємо за колом
    AudioSource GetSource()
    {
        for (int i = 0; i < pool.Length; i++)
        {
            int idx = (next + i) % pool.Length;
            if (!pool[idx].isPlaying)
            {
                next = (idx + 1) % pool.Length;
                return pool[idx];
            }
        }
        AudioSource s = pool[next];
        next = (next + 1) % pool.Length;
        return s;
    }

    // ---------- загальні ----------

    // pos = null → 2D звук (однаково чутно всюди)
    public void Play(AudioClip clip, float volume = 1f, float pitchRandom = 0.1f,
                     Vector3? pos = null, float pitch = 1f)
    {
        if (clip == null) return;

        AudioSource s = GetSource();
        s.clip = clip;
        s.volume = Mathf.Clamp01(volume * sfxVolume);
        s.pitch = pitch + Random.Range(-pitchRandom, pitchRandom);

        if (pos.HasValue)
        {
            s.transform.position = pos.Value;
            s.spatialBlend = 1f;
        }
        else
        {
            s.spatialBlend = 0f;
        }
        s.Play();
    }

    public void PlayRandom(AudioClip[] clips, float volume = 1f, float pitchRandom = 0.1f,
                           Vector3? pos = null, float pitch = 1f)
    {
        if (clips == null || clips.Length == 0) return;
        Play(clips[Random.Range(0, clips.Length)], volume, pitchRandom, pos, pitch);
    }

    // ---------- меню ----------

    void PlayUI(AudioClip clip, float volume)
    {
        if (clip == null) return;
        uiSource.PlayOneShot(clip, Mathf.Clamp01(volume * sfxVolume));
    }

    public void PlayUIHover() => PlayUI(uiHoverClip, uiHoverVolume);
    public void PlayUIUnhover() => PlayUI(uiUnhoverClip, uiUnhoverVolume);
    public void PlayMenuOpen() => PlayUI(uiMenuOpenClip, uiMenuVolume);
    public void PlayMenuClose() => PlayUI(uiMenuCloseClip, uiMenuVolume);

    // index: 0 = resume, 1 = restart, 2 = exit
    public void PlayUIClick(int index)
    {
        AudioClip clip = index == 0 ? uiResumeClip : index == 1 ? uiRestartClip : uiExitClip;
        PlayUI(clip, uiClickVolume);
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
        PlayRandom(debrisClips, debrisVolume, debrisPitchRandom, pos);
    }

    // Порожній навмисно: звук вибуху тепер входить в orbitClip (див. PlayOrbit).
    // Метод лишено, щоб наявні виклики не давали помилок компіляції
    public void PlayBlast(Vector3 pos = default) { }

    public void PlayOrbit()
    {
        if (orbitClip == null) return;
        orbitSource.PlayOneShot(orbitClip, Mathf.Clamp01(orbitVolume * sfxVolume));
    }

    public void PlayBlastReady()
    {
        Play(blastReadyClip, blastReadyVolume, 0f);
    }

    // fill: висота пікселя в трубці, 0 = дно, 1 = верх
    public void PlayBarPixel(float fill)
    {
        if (Time.unscaledTime - lastBar < barMinInterval) return;
        lastBar = Time.unscaledTime;
        float pitch = Mathf.Lerp(barMinPitch, barMaxPitch, Mathf.Clamp01(fill));
        Play(barPixelClip, barPixelVolume, barPitchRandom, null, pitch);
    }

    // big: камінь або важкий шматок
    public void PlaySplash(Vector3 pos, float impact, bool big)
    {
        if (impact < splashMinImpact) return;
        float v = splashVolume * Mathf.Lerp(0.35f, 1f, Mathf.InverseLerp(splashMinImpact, 15f, impact));

        if (big)
        {
            PlayRandom(bigSplashClips, v, 0.08f);   // 2D: великий сплеск чути завжди
            return;
        }
        if (Time.unscaledTime - lastSplash < splashMinInterval) return;
        lastSplash = Time.unscaledTime;
        PlayRandom(splashClips, v, 0.25f, pos);
    }

    // fill: скільки лишилось у барі (0..1). Тон випадковий, і що менше лишилось, то він нижчий
    public void PlayBarDrain(float fill)
    {
        if (Time.unscaledTime - lastDrain < barDrainMinInterval) return;
        lastDrain = Time.unscaledTime;
        Play(barDrainClip, barDrainVolume, barDrainPitchRandom, null, Mathf.Lerp(0.85f, 1.2f, Mathf.Clamp01(fill)));
    }

    public void PlayAbsorbPop()
    {
        if (Time.unscaledTime - lastPop < absorbPopMinInterval) return;
        lastPop = Time.unscaledTime;
        PlayRandom(absorbPopClips, absorbPopVolume, 0.25f);
    }

    public void PlayLand(float impactSpeed = 10f)
    {
        if (impactSpeed < landMinSpeed) return;
        float v = Mathf.Clamp01(impactSpeed / 15f) * landVolume;
        PlayRandom(landClips, v, 0.1f);
    }

    public void PlayTierUp()
    {
        if (tierUpClip == null) return;
        tierSource.pitch = 1f;
        tierSource.PlayOneShot(tierUpClip, Mathf.Clamp01(tierUpVolume * sfxVolume));
    }

    // ---------- хмарки ----------

    // Хмарки закривають екран
    public void PlayCloudCover()
    {
        if (cloudCoverClip == null) return;
        cloudSource.pitch = 1f;
        cloudSource.PlayOneShot(cloudCoverClip, Mathf.Clamp01(cloudCoverVolume * sfxVolume));
    }

    // Хмарки розлітаються
    public void PlayCloudReveal()
    {
        if (cloudRevealClip == null) return;
        cloudSource.pitch = 1f;
        cloudSource.PlayOneShot(cloudRevealClip, Mathf.Clamp01(cloudRevealVolume * sfxVolume));
    }

    // Зациклений звук очікування (довге завантаження / генерація планети)
    public void StartWaitLoop()
    {
        if (waitLoopClip == null) return;
        waitWanted = true;
        if (!waitSource.isPlaying)
        {
            waitSource.clip = waitLoopClip;
            waitSource.pitch = 1f;
            waitSource.volume = 0f;   // Update плавно підніме гучність
            waitSource.Play();
        }
    }

    public void StopWaitLoop()
    {
        waitWanted = false;   // Update плавно приглушить і зупинить
    }

    // Вибух планети: головний удар (2D) + необов'язковий низький гул із затримкою
    public void PlayPlanetExplosion()
    {
        if (planetExplosionClip != null)
        {
            planetSource.pitch = 1f;
            planetSource.PlayOneShot(planetExplosionClip,
                Mathf.Clamp01(planetExplosionVolume * sfxVolume));
        }

        if (planetRumbleClip != null)
        {
            rumbleSource.clip = planetRumbleClip;
            rumbleSource.volume = Mathf.Clamp01(planetRumbleVolume * sfxVolume);
            rumbleSource.pitch = 1f;
            rumbleSource.PlayDelayed(Mathf.Max(0f, planetRumbleDelay));
        }
    }

    // Шматок планети почав горіти (3D, з тротлінгом)
    public void PlayChunkBurn(Vector3 pos)
    {
        if (Time.unscaledTime - lastChunkBurn < chunkBurnMinInterval) return;
        lastChunkBurn = Time.unscaledTime;
        PlayRandom(chunkBurnClips, chunkBurnVolume, chunkBurnPitchRandom, pos);
    }

    // Падіння уламка чи шматка. Повертає true, якщо звук справді зіграв
    public bool PlayHit(Vector3 pos, float impact, float mass)
    {
        if (impact < hitMinImpact) return false;
        if (Time.unscaledTime - lastHit < hitMinInterval) return false;

        float t = Mathf.InverseLerp(hitMinImpact, hitMaxImpact, impact);

        // слабкі удари грають не завжди, сильні майже завжди
        if (Random.value > Mathf.Lerp(0.3f, 1f, t)) return false;

        lastHit = Time.unscaledTime;

        // важчий об'єкт звучить нижче, тон не виходить за задані межі
        float m = Mathf.Sqrt(Mathf.InverseLerp(0.02f, hitMaxMass, mass));
        float pitch = Mathf.Lerp(hitMaxPitch, hitMinPitch, m)
                      + Random.Range(-hitPitchRandom, hitPitchRandom);
        pitch = Mathf.Clamp(pitch, hitMinPitch, hitMaxPitch);

        // розкид уже врахований, тому передаємо 0
        PlayRandom(hitClips, hitVolume * Mathf.Lerp(0.4f, 1f, t), 0f, pos, pitch);
        return true;
    }
}