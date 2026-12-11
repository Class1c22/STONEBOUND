using UnityEngine;

// Позначає фігуру (уламок або шматок), яку камінь може всмоктати. Створюється автоматично.
// Тут же звук удару/падіння: один на всі уламки й шматки.
public class Absorbable : MonoBehaviour
{
    [Tooltip("Об'єм у кубічних метрах")]
    public float volume = 0.01f;

    [HideInInspector] public bool attached;

    // Колір уламка (для бару). Ставиться при створенні уламка
    [HideInInspector] public bool hasColor;
    [HideInInspector] public Color color;

    const float HitCooldown = 0.2f;   // один об'єкт не спамить, коли підстрибує
    const float SmallMass = 0.1f;     // легше цього = дрібний кубик

    Rigidbody hitBody;
    float nextHitTime;

    void OnCollisionEnter(Collision c)
    {
        // уже прилиплий до каменя об'єкт мовчить
        if (attached || SoundManager.Instance == null || Time.time < nextHitTime || c.contactCount == 0) return;

        if (hitBody == null) hitBody = GetComponent<Rigidbody>();
        if (hitBody == null) return;

        // дрібні кубики один об одного не звучать
        if (c.rigidbody != null && c.rigidbody.mass < SmallMass && hitBody.mass < SmallMass) return;

        ContactPoint cp = c.GetContact(0);
        float impact = Mathf.Abs(Vector3.Dot(c.relativeVelocity, cp.normal));

        if (SoundManager.Instance.PlayHit(cp.point, impact, hitBody.mass))
            nextHitTime = Time.time + HitCooldown;
    }
}