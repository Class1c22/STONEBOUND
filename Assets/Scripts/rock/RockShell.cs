using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Повісь на камінь поруч із RockAbsorber. Будує камінь із кубиків: чим більший камінь, тим їх більше.
// Малюються лише зовнішні грані, усе це один меш.
[RequireComponent(typeof(RockAbsorber), typeof(SphereCollider))]
public class RockVoxelShell : MonoBehaviour
{
    [Tooltip("Скільки вокселів у радіусі на першій стадії")]
    public int voxelsPerRadius = 6;
    [Tooltip("Стеля, щоб не просідав FPS")]
    public int maxVoxelRadius = 36;
    [Tooltip("Нерівність поверхні, у вокселях")]
    public float roughness = 1.2f;
    [Tooltip("Матеріал каменя")]
    public Material material;
    [Tooltip("Стара гладка модель: її рендерери вимкнуться")]
    public Transform oldVisual;

    static readonly Vector3Int[] Dirs =
    {
        Vector3Int.right, Vector3Int.left, Vector3Int.up,
        Vector3Int.down, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1)
    };

    RockAbsorber rock;
    SphereCollider col;
    Transform shell;
    Mesh mesh;
    int builtRadius = -1;
    float nextBuildTime;

    void Start()
    {
        rock = GetComponent<RockAbsorber>();
        col = GetComponent<SphereCollider>();

        if (material == null)
        {
            Debug.LogWarning("[RockVoxelShell] Не призначено матеріал", this);
            enabled = false;
            return;
        }

        if (oldVisual != null)
            foreach (var r in oldVisual.GetComponentsInChildren<Renderer>()) r.enabled = false;

        var go = new GameObject("VoxelShell");
        go.layer = gameObject.layer;
        shell = go.transform;
        shell.SetParent(transform, false);

        mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
        go.AddComponent<MeshFilter>().sharedMesh = mesh;

        // три відтінки, щоб окремі кубики було видно
        float[] shades = { 0.75f, 0.9f, 1.05f };
        var mats = new Material[shades.Length];
        for (int i = 0; i < shades.Length; i++)
        {
            mats[i] = new Material(material);
            Color c = material.color * shades[i];
            c.a = 1f;
            mats[i].color = c;
        }
        go.AddComponent<MeshRenderer>().sharedMaterials = mats;
    }

    void LateUpdate()
    {
        int n = Mathf.Clamp(Mathf.RoundToInt(voxelsPerRadius * rock.SizeRatio), 2, maxVoxelRadius);
        // під час росту перебудовуємо не частіше ніж раз на 0.15 с, щоб не було ривків
        if (n != builtRadius && Time.unscaledTime >= nextBuildTime)
        {
            Build(n);
            nextBuildTime = Time.unscaledTime + 0.15f;
        }

        // між перебудовами плавно масштабуємо під поточний радіус
        Vector3 s = transform.lossyScale;
        float parent = Mathf.Max(s.x, s.y, s.z);
        shell.localPosition = col.center;
        shell.localScale = Vector3.one * (rock.Radius / (builtRadius * parent));
    }

    bool Solid(Vector3Int p, int n)
    {
        Vector3 v = p;
        float d = v.magnitude;
        if (d < n - roughness - 1f) return true;
        if (d > n + roughness) return false;

        Vector3 q = v / Mathf.Max(d, 0.001f) * 2.5f;
        float noise = (Mathf.PerlinNoise(q.x + 11f, q.y + 23f)
                     + Mathf.PerlinNoise(q.y + 37f, q.z + 41f)
                     + Mathf.PerlinNoise(q.z + 53f, q.x + 67f)) / 3f - 0.5f;
        return d <= n - 0.3f + noise * 2f * roughness;
    }

    void Build(int n)
    {
        builtRadius = n;
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new[] { new List<int>(), new List<int>(), new List<int>() };
        int limit = n + Mathf.CeilToInt(roughness);

        for (int x = -limit; x <= limit; x++)
        for (int y = -limit; y <= limit; y++)
        for (int z = -limit; z <= limit; z++)
        {
            var p = new Vector3Int(x, y, z);
            if (!Solid(p, n)) continue;
            int shade = ((x * 73856093 ^ y * 19349663 ^ z * 83492791) & 0x7fffffff) % 3;

            foreach (var dir in Dirs)
            {
                if (Solid(p + dir, n)) continue; // грань усередині, її не видно

                Vector3 d = dir;
                Vector3 u = dir.y != 0 ? Vector3.right : Vector3.up;
                Vector3 v = Vector3.Cross(d, u);
                Vector3 corner = (Vector3)p + (d - u - v) * 0.5f;

                int i = verts.Count;
                verts.Add(corner);
                verts.Add(corner + u);
                verts.Add(corner + u + v);
                verts.Add(corner + v);
                uvs.Add(Vector2.zero);
                uvs.Add(Vector2.right);
                uvs.Add(Vector2.one);
                uvs.Add(Vector2.up);
                tris[shade].AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            }
        }

        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.subMeshCount = 3;
        for (int i = 0; i < 3; i++) mesh.SetTriangles(tris[i], i);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }
}