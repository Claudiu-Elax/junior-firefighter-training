using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

/// <summary>
/// A window pane that can be smashed and then climbed through in VR.
/// Put this on the glass object. It needs a collider, which blocks the player until the glass breaks.
///
/// Breaking it:
///  - Strike the glass with grip or trigger from close up, <see cref="hitsToBreak"/> times.
///  - Or hit it with any rigidbody (a thrown or swung tool) faster than <see cref="breakSpeed"/>.
///  - Or call <see cref="Break"/> from another script or a UnityEvent.
/// Getting through: once broken, grab the empty frame from close up and you climb to the other side.
/// </summary>
[RequireComponent(typeof(XRSimpleInteractable))]
public class BreakableWindow : MonoBehaviour
{
    [Header("Breaking")]
    [Tooltip("Close-up strikes (grip or trigger on the glass) needed to break it.")]
    [SerializeField] int hitsToBreak = 3;

    [Tooltip("A rigidbody hitting the glass at least this fast (m/s) breaks it in one hit.")]
    [SerializeField] float breakSpeed = 2.5f;

    [Tooltip("How close the hand must be to strike or climb, so the far ray can't do it.")]
    [SerializeField] float maxReach = 0.8f;

    [Header("Shards")]
    [SerializeField] int shardCount = 24;
    [SerializeField] float shardSize = 0.07f;
    [SerializeField] float shardLifetime = 6f;
    [Tooltip("Material for the shards. Left empty, the window's own glass material is used.")]
    [SerializeField] Material shardMaterial;

    [Header("Climbing through")]
    [Tooltip("Where the player lands on the inside. Created automatically if empty.")]
    [SerializeField] Transform insidePoint;
    [Tooltip("Where the player lands on the outside. Created automatically if empty.")]
    [SerializeField] Transform outsidePoint;
    [Tooltip("How far from the glass the automatic landing points are placed, in metres.")]
    [SerializeField] float landingDistance = 0.95f;
    [Tooltip("Seconds the climb takes before the player arrives on the other side.")]
    [SerializeField] float climbDelay = 0.4f;

    [Header("Audio (optional)")]
    [SerializeField] AudioClip hitSound;
    [SerializeField] AudioClip breakSound;

    [Header("Events")]
    public UnityEvent onBroken;
    public UnityEvent onClimbedThrough;

    XRSimpleInteractable interactable;
    Collider glassCollider;
    Renderer glassRenderer;
    TeleportationProvider teleporter;
    int hits;
    bool climbing;

    public bool IsBroken { get; private set; }

    void Awake()
    {
        interactable = GetComponent<XRSimpleInteractable>();
        glassCollider = GetComponent<Collider>();
        glassRenderer = GetComponent<Renderer>();
        teleporter = FindFirstObjectByType<TeleportationProvider>();
        EnsureLandingPoints();
    }

    void OnEnable() => interactable.selectEntered.AddListener(OnSelected);

    void OnDisable() => interactable.selectEntered.RemoveListener(OnSelected);

    void OnSelected(SelectEnterEventArgs args)
    {
        var hand = args.interactorObject.GetAttachTransform(interactable);
        bool closeEnough = glassCollider == null
            || Vector3.Distance(glassCollider.ClosestPoint(hand.position), hand.position) <= maxReach;

        if (!closeEnough) return;

        if (IsBroken) ClimbThrough();
        else Strike(hand.position);
    }

    void OnCollisionEnter(Collision collision)
    {
        if (IsBroken || collision.rigidbody == null) return;
        if (collision.relativeVelocity.magnitude >= breakSpeed)
            Break(collision.GetContact(0).point, collision.relativeVelocity);
    }

    void Strike(Vector3 handPosition)
    {
        hits++;
        if (hits >= hitsToBreak) Break(handPosition, (transform.position - handPosition).normalized * 3f);
        else if (hitSound != null) AudioSource.PlayClipAtPoint(hitSound, handPosition);
    }

    public void Break() => Break(transform.position, Vector3.zero);

    public void Break(Vector3 impactPoint, Vector3 impactVelocity)
    {
        if (IsBroken) return;
        IsBroken = true;

        if (glassRenderer != null) glassRenderer.enabled = false;
        // The collider stays solid, because the XR hands ignore triggers and must still be able to
        // grab the empty frame to climb through. Only the player's body is let through the gap.
        if (glassCollider != null)
            foreach (var body in FindObjectsByType<CharacterController>(FindObjectsSortMode.None))
                Physics.IgnoreCollision(body, glassCollider, true);

        SpawnShards(impactPoint, impactVelocity);
        if (breakSound != null) AudioSource.PlayClipAtPoint(breakSound, impactPoint);
        onBroken?.Invoke();
    }

    public void ClimbThrough()
    {
        if (!IsBroken || climbing || teleporter == null) return;
        StartCoroutine(ClimbRoutine());
    }

    IEnumerator ClimbRoutine()
    {
        climbing = true;
        yield return new WaitForSeconds(climbDelay);

        // The glass mesh's pivot is not its middle, so use the renderer's bounds.
        var glassCenter = glassRenderer != null ? glassRenderer.bounds.center : transform.position;
        var head = Camera.main != null ? Camera.main.transform.position : glassCenter;
        // Compare on the ground plane only: the landing points sit at floor level, far below the glass.
        var toHead = Vector3.ProjectOnPlane(head - glassCenter, Vector3.up);
        var toInside = Vector3.ProjectOnPlane(insidePoint.position - glassCenter, Vector3.up);
        bool playerIsInside = Vector3.Dot(toHead, toInside) > 0f;
        var target = playerIsInside ? outsidePoint : insidePoint;

        teleporter.QueueTeleportRequest(new TeleportRequest
        {
            destinationPosition = FindGround(target.position),
            destinationRotation = target.rotation,
            matchOrientation = MatchOrientation.TargetUpAndForward,
        });

        climbing = false;
        onClimbedThrough?.Invoke();
    }

    static Vector3 FindGround(Vector3 point)
    {
        // Look for a floor below the landing point, ignoring triggers such as other broken windows.
        if (Physics.Raycast(point + Vector3.up * 0.5f, Vector3.down, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point;
        return point;
    }

    void SpawnShards(Vector3 impactPoint, Vector3 impactVelocity)
    {
        var bounds = glassRenderer != null ? glassRenderer.bounds : new Bounds(transform.position, Vector3.one);
        var material = shardMaterial != null ? shardMaterial : FindGlassMaterial();
        var push = impactVelocity.sqrMagnitude > 0.01f ? impactVelocity.normalized : -transform.forward;
        float force = Mathf.Clamp(impactVelocity.magnitude, 1f, 6f);

        for (int i = 0; i < shardCount; i++)
        {
            var shard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shard.name = "GlassShard";
            shard.transform.position = new Vector3(
                Random.Range(bounds.min.x, bounds.max.x),
                Random.Range(bounds.min.y, bounds.max.y),
                Random.Range(bounds.min.z, bounds.max.z));
            shard.transform.rotation = Random.rotation;
            float size = shardSize * Random.Range(0.4f, 1.3f);
            shard.transform.localScale = new Vector3(size, size * Random.Range(0.5f, 1.5f), 0.006f);

            var shardRenderer = shard.GetComponent<Renderer>();
            if (material != null) shardRenderer.sharedMaterial = material;
            shardRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var body = shard.AddComponent<Rigidbody>();
            body.mass = 0.05f;
            var spread = Random.insideUnitSphere * 0.6f;
            body.AddForce((push + spread) * force * Random.Range(0.3f, 1f), ForceMode.VelocityChange);
            body.AddTorque(Random.insideUnitSphere * 5f, ForceMode.VelocityChange);

            // Shards must not trip up the player's character controller.
            if (glassCollider != null) Physics.IgnoreCollision(shard.GetComponent<Collider>(), glassCollider);
            Destroy(shard, shardLifetime * Random.Range(0.8f, 1.2f));
        }
    }

    Material FindGlassMaterial()
    {
        if (glassRenderer == null) return null;
        foreach (var m in glassRenderer.sharedMaterials)
            if (m != null && m.name.ToLower().Contains("glass")) return m;
        return glassRenderer.sharedMaterial;
    }

    /// <summary>
    /// Creates the inside and outside landing points if they are missing.
    /// The inside is taken to be the side facing the middle of the room this window belongs to.
    /// </summary>
    public void EnsureLandingPoints()
    {
        if (insidePoint != null && outsidePoint != null) return;

        // Also called from editor setup code, before Awake has run.
        var pane = glassRenderer != null ? glassRenderer : GetComponent<Renderer>();
        var bounds = pane != null ? pane.bounds : new Bounds(transform.position, Vector3.one * 0.1f);
        var size = bounds.size;
        // The window's normal is its thinnest world axis.
        Vector3 normal = size.x < size.z ? Vector3.right : Vector3.forward;

        Vector3 roomCenter = FindRoomCenter(bounds.center);
        if (Vector3.Dot(roomCenter - bounds.center, normal) < 0f) normal = -normal;

        // Window sills sit about a metre up; the exact floor is found by a raycast when climbing.
        float floorY = bounds.min.y - 1f;
        insidePoint = insidePoint != null ? insidePoint : CreatePoint("InsidePoint", bounds.center + normal * landingDistance, floorY, normal);
        outsidePoint = outsidePoint != null ? outsidePoint : CreatePoint("OutsidePoint", bounds.center - normal * landingDistance, floorY, -normal);
    }

    Vector3 FindRoomCenter(Vector3 fallback)
    {
        // Rooms in this pack are named SM_LPI_Room_Kitchen with SM_LPI_Room_KitchenGlass beside them.
        if (transform.parent != null && name.EndsWith("Glass"))
        {
            var room = transform.parent.Find(name.Substring(0, name.Length - "Glass".Length));
            if (room != null && room.TryGetComponent<Renderer>(out var roomRenderer)) return roomRenderer.bounds.center;
        }
        return transform.parent != null ? transform.parent.position : fallback;
    }

    Transform CreatePoint(string pointName, Vector3 position, float floorY, Vector3 facing)
    {
        var point = new GameObject(pointName).transform;
        point.SetParent(transform, false);
        point.position = new Vector3(position.x, floorY, position.z);
        point.rotation = Quaternion.LookRotation(facing, Vector3.up);
        return point;
    }

    void OnDrawGizmosSelected()
    {
        if (insidePoint != null) { Gizmos.color = Color.green; Gizmos.DrawWireSphere(insidePoint.position, 0.2f); }
        if (outsidePoint != null) { Gizmos.color = Color.red; Gizmos.DrawWireSphere(outsidePoint.position, 0.2f); }
    }
}
