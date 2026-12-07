using UnityEngine;

/// <summary>
/// Draws a short, flexible hose as a tube between two points, sagging when there is slack.
/// Used for the fire extinguisher's hose. Each end's forward axis is the direction the hose
/// leaves that end. Works in the editor too, so the hose shows while you place things.
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class FlexibleHose : MonoBehaviour
{
    [SerializeField] Transform start;
    [SerializeField] Transform end;
    [Tooltip("The hose's full length; with the ends closer than this it sags.")]
    [SerializeField] float length = 0.7f;
    [SerializeField] float radius = 0.011f;
    [SerializeField] int segments = 20;
    [SerializeField] int sides = 8;

    Mesh mesh;
    Vector3[] vertices;
    Vector3[] normals;

    public float Length => length;

    void OnEnable() => Build();

    void LateUpdate() => Build();

    void Build()
    {
        if (start == null || end == null) return;
        EnsureMesh();

        Vector3 p0 = start.position, p3 = end.position;
        float distance = Vector3.Distance(p0, p3);
        float handle = Mathf.Min(distance, length) * 0.4f;
        // Slack hangs down: the more spare hose, the deeper the sag.
        float sag = Mathf.Sqrt(Mathf.Max(0f, length * length - distance * distance)) * 0.5f;
        Vector3 p1 = p0 + start.forward * handle + Vector3.down * sag;
        Vector3 p2 = p3 + end.forward * handle + Vector3.down * sag;

        Vector3 side = Vector3.zero, lastTangent = Vector3.zero;
        for (int i = 0; i <= segments; i++)
        {
            float t = i / (float)segments;
            Vector3 point = Bezier(p0, p1, p2, p3, t);
            Vector3 tangent = BezierTangent(p0, p1, p2, p3, t);
            if (tangent.sqrMagnitude < 1e-8f) tangent = lastTangent == Vector3.zero ? Vector3.down : lastTangent;
            tangent.Normalize();

            if (i == 0) side = Vector3.Cross(tangent, Mathf.Abs(tangent.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            else side = (Quaternion.FromToRotation(lastTangent, tangent) * side).normalized;
            lastTangent = tangent;
            Vector3 up = Vector3.Cross(side, tangent);

            for (int s = 0; s < sides; s++)
            {
                float angle = s / (float)sides * Mathf.PI * 2f;
                Vector3 normal = side * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                vertices[i * sides + s] = transform.InverseTransformPoint(point + normal * radius);
                normals[i * sides + s] = transform.InverseTransformDirection(normal);
            }
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.RecalculateBounds();
    }

    void EnsureMesh()
    {
        int count = (segments + 1) * sides;
        if (mesh != null && vertices != null && vertices.Length == count) return;

        mesh = new Mesh { name = "FlexibleHose", hideFlags = HideFlags.DontSave };
        mesh.MarkDynamic();
        vertices = new Vector3[count];
        normals = new Vector3[count];
        var triangles = new int[segments * sides * 6];
        int k = 0;
        for (int r = 0; r < segments; r++)
        for (int s = 0; s < sides; s++)
        {
            int a = r * sides + s, b = r * sides + (s + 1) % sides;
            int c = a + sides, d = b + sides;
            triangles[k++] = a; triangles[k++] = c; triangles[k++] = b;
            triangles[k++] = b; triangles[k++] = c; triangles[k++] = d;
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.triangles = triangles;
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float u = 1f - t;
        return u * u * u * a + 3f * u * u * t * b + 3f * u * t * t * c + t * t * t * d;
    }

    static Vector3 BezierTangent(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float u = 1f - t;
        return 3f * u * u * (b - a) + 6f * u * t * (c - b) + 3f * t * t * (d - c);
    }

    void OnDisable()
    {
        if (mesh == null) return;
        if (Application.isPlaying) Destroy(mesh);
        else DestroyImmediate(mesh);
        mesh = null;
    }
}
