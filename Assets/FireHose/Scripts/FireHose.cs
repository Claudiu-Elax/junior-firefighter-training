using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// A fire hose that runs from a reel on the truck to a nozzle you can grab and carry in VR.
///
/// The nozzle is an XRGrabInteractable. Grab it from its hook on the truck and walk away:
/// hose pays out from the reel and drapes along the floor behind you, up to <see cref="maxLength"/>.
/// Pull further than that and the hose tugs the nozzle out of your hand.
/// Let go of the nozzle near its hook and it hangs back up and the hose reels in.
///
/// The hose itself is a rope simulation drawn as a generated tube mesh, so it needs no model.
/// </summary>
[DefaultExecutionOrder(100)]
public class FireHose : MonoBehaviour
{
    [Header("Parts")]
    [Tooltip("Where the hose leaves the reel on the truck.")]
    [SerializeField] Transform reelExit;
    [Tooltip("The nozzle the player grabs.")]
    [SerializeField] XRGrabInteractable nozzle;
    [Tooltip("Point on the nozzle where the hose is coupled on.")]
    [SerializeField] Transform nozzleHoseEnd;
    [Tooltip("Where the nozzle hangs on the truck when it is put away.")]
    [SerializeField] Transform dockPoint;
    [Tooltip("Optional reel model that spins as hose pays out or reels in.")]
    [SerializeField] Transform reel;
    [SerializeField] Vector3 reelSpinAxis = Vector3.right;
    [SerializeField] float reelRadius = 0.3f;

    [Header("Length")]
    [SerializeField] float maxLength = 30f;
    [Tooltip("Extra hose kept loose beyond the straight-line distance, so it sags onto the floor.")]
    [SerializeField] float slack = 1.5f;
    [Tooltip("Let go within this distance of the hook and the nozzle hangs back up.")]
    [SerializeField] float dockRadius = 0.6f;
    [SerializeField] float reelInSpeed = 4f;

    [Header("Water")]
    [Tooltip("Seconds from opening the supply valve until water reaches the nozzle.")]
    [SerializeField] float fillTime = 1.5f;
    [Tooltip("Radius of the hose once it is full of water.")]
    [SerializeField] float chargedRadius = 0.045f;
    [Tooltip("Metres off the reel for full pressure. Less than this and the stream is weaker.")]
    [SerializeField] float fullRunOutLength = 12f;
    [Tooltip("Pressure (0 to 1) with the hose still almost all on the reel.")]
    [SerializeField, Range(0f, 1f)] float minimumPressure = 0.45f;
    [Tooltip("Fired when the line is charged, with how many metres had been run off the reel.")]
    public UnityEngine.Events.UnityEvent<float> onCharged;
    public UnityEngine.Events.UnityEvent onDrained;

    [Header("Look and simulation")]
    [SerializeField] float hoseRadius = 0.035f;
    [SerializeField] int segments = 90;
    [SerializeField] int radialSides = 8;
    [SerializeField] int iterations = 30;
    [SerializeField] Material hoseMaterial;

    Vector3[] points;
    Vector3[] previous;
    float length;
    float dockedLength;
    bool docked;

    Mesh mesh;
    Transform meshTransform;
    Vector3[] vertices;
    Vector3[] normals;

    readonly Collider[] overlaps = new Collider[16];
    readonly HashSet<Collider> ignored = new HashSet<Collider>();
    readonly HashSet<Collider> truckColliders = new HashSet<Collider>();
    SphereCollider probe;
    Rigidbody nozzleBody;

    bool charged;
    float chargedAt;
    float radius;

    public bool IsDocked => docked;
    public float PaidOutLength => length;
    public float MaxLength => maxLength;

    /// <summary>The supply valve is open and the hose is full (or filling).</summary>
    public bool IsCharged => charged;

    /// <summary>Water has reached the nozzle, so opening it sprays.</summary>
    public bool HasWater => charged && Time.time - chargedAt >= fillTime;

    /// <summary>
    /// How much of the pump's pressure reaches the nozzle, 0 to 1. Hose still wound on the
    /// drum loses pressure to friction, so crews run it off the reel before charging. Pulling
    /// more hose off afterwards brings the pressure back up.
    /// </summary>
    public float Pressure => Mathf.Lerp(minimumPressure, 1f, Mathf.InverseLerp(dockedLength, fullRunOutLength, length));

    /// <summary>
    /// Opens or closes the water supply. The hose can still be pulled while charged, but the
    /// less of it is off the reel, the weaker the stream (see <see cref="Pressure"/>).
    /// </summary>
    public void SetCharged(bool value)
    {
        if (value == charged) return;
        charged = value;
        chargedAt = Time.time;
        if (charged) onCharged?.Invoke(length);
        else onDrained?.Invoke();
    }

    void Awake()
    {
        nozzleBody = nozzle.GetComponent<Rigidbody>();
        dockedLength = Vector3.Distance(reelExit.position, dockPoint.position) + 0.3f;
        length = dockedLength;
        radius = hoseRadius;

        CreateMesh();
        CreateProbe();
        CollectIgnoredColliders();
        ResetRope();
    }

    // While one hand holds the nozzle the other ignores it (see HeldByOneHand).
    readonly HeldByOneHand.Filter oneHandOnly = new HeldByOneHand.Filter();

    void OnEnable()
    {
        nozzle.selectEntered.AddListener(OnGrabbed);
        nozzle.selectExited.AddListener(OnReleased);
        nozzle.hoverFilters.Add(oneHandOnly);
        nozzle.selectFilters.Add(oneHandOnly);
    }

    void OnDisable()
    {
        nozzle.selectEntered.RemoveListener(OnGrabbed);
        nozzle.selectExited.RemoveListener(OnReleased);
        nozzle.hoverFilters.Remove(oneHandOnly);
        nozzle.selectFilters.Remove(oneHandOnly);
    }

    void Start() => Dock();

    void OnGrabbed(SelectEnterEventArgs args) => docked = false;

    void OnReleased(SelectExitEventArgs args)
    {
        if (nozzle.isSelected) return;
        if (Vector3.Distance(nozzle.transform.position, dockPoint.position) <= dockRadius) Dock();
        else StartCoroutine(DropNextFrame());
    }

    IEnumerator DropNextFrame()
    {
        // The grab interactable restores the body's old settings when let go; it was kinematic
        // while hanging on the hook, so make it fall to the floor after that has happened.
        yield return null;
        if (!docked && !nozzle.isSelected && nozzleBody != null)
        {
            nozzleBody.isKinematic = false;
            nozzleBody.useGravity = true;
        }
    }

    public void Dock()
    {
        docked = true;
        if (nozzleBody != null)
        {
            if (!nozzleBody.isKinematic)
            {
                nozzleBody.linearVelocity = Vector3.zero;
                nozzleBody.angularVelocity = Vector3.zero;
            }
            nozzleBody.isKinematic = true;
        }
        nozzle.transform.SetPositionAndRotation(dockPoint.position, dockPoint.rotation);
    }

    void LateUpdate()
    {
        float dt = Mathf.Min(Time.deltaTime, 1f / 30f);
        UpdateLength(dt);
        Simulate(dt);
        PullNozzleIfTooFar();
        BuildMesh();
    }

    void UpdateLength(float dt)
    {
        float before = length;
        // The hose swells as it fills with water and goes slack again when drained.
        radius = Mathf.MoveTowards(radius, charged ? chargedRadius : hoseRadius, dt * 0.02f);

        if (docked && charged)
        {
            // A charged line is not wound back onto the reel; close the valve first.
        }
        else if (docked)
        {
            length = Mathf.MoveTowards(length, dockedLength, reelInSpeed * dt);
        }
        else
        {
            float straight = Vector3.Distance(reelExit.position, nozzleHoseEnd.position);
            float needed = Mathf.Min(straight * 1.05f + slack, maxLength);
            // Pay hose out as the player walks away; it only reels back in when hung up.
            length = Mathf.Max(length, needed);
        }

        if (reel != null && reelRadius > 0f)
        {
            float degrees = (length - before) / (2f * Mathf.PI * reelRadius) * 360f;
            reel.Rotate(reelSpinAxis, degrees, Space.Self);
        }
    }

    void PullNozzleIfTooFar()
    {
        if (!nozzle.isSelected) return;
        float straight = Vector3.Distance(reelExit.position, nozzleHoseEnd.position);
        if (straight <= maxLength + 0.3f) return;

        // The hose has run out: it yanks the nozzle out of the player's hand.
        var manager = nozzle.interactionManager;
        if (manager == null) return;
        foreach (var interactor in new List<IXRSelectInteractor>(nozzle.interactorsSelecting))
            manager.SelectExit(interactor, nozzle);
    }

    void ResetRope()
    {
        points = new Vector3[segments + 1];
        previous = new Vector3[segments + 1];
        var end = nozzleHoseEnd != null ? nozzleHoseEnd.position : dockPoint.position;
        for (int i = 0; i <= segments; i++)
        {
            points[i] = Vector3.Lerp(reelExit.position, end, i / (float)segments);
            previous[i] = points[i];
        }
    }

    void Simulate(float dt)
    {
        int last = segments;
        var gravity = Physics.gravity * dt * dt;

        for (int i = 1; i < last; i++)
        {
            var velocity = (points[i] - previous[i]) * 0.97f;
            previous[i] = points[i];
            points[i] += velocity + gravity;
        }

        float rest = length / segments;
        for (int k = 0; k < iterations; k++)
        {
            points[0] = reelExit.position;
            points[last] = nozzleHoseEnd.position;

            for (int i = 0; i < last; i++)
            {
                var delta = points[i + 1] - points[i];
                float distance = delta.magnitude;
                if (distance < 1e-5f) continue;
                var correction = delta * ((distance - rest) / distance);
                if (i == 0) points[i + 1] -= correction;
                else if (i + 1 == last) points[i] += correction;
                else
                {
                    points[i] += correction * 0.5f;
                    points[i + 1] -= correction * 0.5f;
                }
            }

            if (k % 6 == 5) Collide(stopTunnelling: k == 5);
        }

        points[0] = reelExit.position;
        points[last] = nozzleHoseEnd.position;
    }

    void Collide(bool stopTunnelling)
    {
        float nearTruck = 1.5f;
        for (int i = 1; i < segments; i++)
        {
            bool skipTruck = i * (length / segments) < nearTruck;
            var p = points[i];

            if (stopTunnelling && Physics.Linecast(previous[i], p, out var cross, ~0, QueryTriggerInteraction.Ignore)
                && !IsIgnored(cross.collider, skipTruck))
                p = cross.point + cross.normal * hoseRadius;

            int count = Physics.OverlapSphereNonAlloc(p, hoseRadius, overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int c = 0; c < count; c++)
            {
                var other = overlaps[c];
                if (IsIgnored(other, skipTruck)) continue;
                if (Physics.ComputePenetration(probe, p, Quaternion.identity,
                        other, other.transform.position, other.transform.rotation,
                        out var direction, out var depth))
                    p += direction * depth;
            }

            points[i] = p;
        }
    }

    bool IsIgnored(Collider other, bool skipTruck) =>
        other == probe || ignored.Contains(other) || (skipTruck && truckColliders.Contains(other));

    void CollectIgnoredColliders()
    {
        foreach (var c in nozzle.GetComponentsInChildren<Collider>(true)) ignored.Add(c);
        foreach (var c in FindObjectsByType<CharacterController>(FindObjectsSortMode.None))
            foreach (var rigCollider in c.GetComponentsInChildren<Collider>(true)) ignored.Add(rigCollider);
        foreach (var c in reelExit.root.GetComponentsInChildren<Collider>(true)) truckColliders.Add(c);
    }

    void CreateProbe()
    {
        var go = new GameObject("HoseCollisionProbe");
        go.transform.SetParent(transform, false);
        go.layer = 2; // Ignore Raycast
        probe = go.AddComponent<SphereCollider>();
        probe.isTrigger = true;
        probe.radius = hoseRadius;
    }

    void CreateMesh()
    {
        var go = new GameObject("HoseMesh");
        meshTransform = go.transform;
        // Kept unparented at the world origin so the tube can be built straight in world space.
        meshTransform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        go.AddComponent<MeshFilter>().sharedMesh = mesh = new Mesh { name = "FireHoseTube" };
        var meshRenderer = go.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = hoseMaterial;
        mesh.MarkDynamic();

        int rings = segments + 1;
        vertices = new Vector3[rings * radialSides];
        normals = new Vector3[vertices.Length];
        var triangles = new int[segments * radialSides * 6];
        int t = 0;
        for (int r = 0; r < segments; r++)
        for (int s = 0; s < radialSides; s++)
        {
            int a = r * radialSides + s;
            int b = r * radialSides + (s + 1) % radialSides;
            int c = a + radialSides;
            int d = b + radialSides;
            triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
            triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.triangles = triangles;
    }

    void BuildMesh()
    {
        Vector3 side = Vector3.zero;
        Vector3 lastTangent = Vector3.zero;
        for (int i = 0; i <= segments; i++)
        {
            var tangent = points[Mathf.Min(i + 1, segments)] - points[Mathf.Max(i - 1, 0)];
            if (tangent.sqrMagnitude < 1e-8f) tangent = lastTangent == Vector3.zero ? Vector3.forward : lastTangent;
            tangent.Normalize();

            // Carry the ring's orientation along the hose so it doesn't twist.
            if (i == 0) side = Vector3.Cross(tangent, Mathf.Abs(tangent.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            else side = (Quaternion.FromToRotation(lastTangent, tangent) * side).normalized;
            lastTangent = tangent;
            var up = Vector3.Cross(side, tangent);

            for (int s = 0; s < radialSides; s++)
            {
                float angle = s / (float)radialSides * Mathf.PI * 2f;
                var normal = side * Mathf.Cos(angle) + up * Mathf.Sin(angle);
                vertices[i * radialSides + s] = points[i] + normal * radius;
                normals[i * radialSides + s] = normal;
            }
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.RecalculateBounds();
    }

    void OnDestroy()
    {
        if (meshTransform != null) Destroy(meshTransform.gameObject);
    }

    void OnDrawGizmos()
    {
        if (reelExit == null || dockPoint == null || Application.isPlaying) return;
        Gizmos.color = new Color(0.8f, 0.1f, 0.05f);
        Gizmos.DrawLine(reelExit.position, dockPoint.position);
        Gizmos.DrawWireSphere(dockPoint.position, dockRadius);
    }
}
