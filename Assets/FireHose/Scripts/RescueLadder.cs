using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;

/// <summary>
/// A ladder you can carry, stand against a wall and climb, to reach an upstairs window.
///
/// - Grip a side rail low down (the carry handle) to pick it up. It is carried flat at hand
///   height, pointing the way you face.
/// - Let go facing a wall within reach and it stands itself up against that wall at the safe
///   75 degree angle (the 1-in-4 rule: the foot a quarter of the height out from the wall).
///   Let go with no wall in front and it is laid down on the ground.
/// - While it stands, grip a rung to get on it. Then either push the thumbstick up/down
///   (W / S in the device simulator) or pull yourself up hand over hand. You move along the
///   ladder; walking and gravity are paused while you hold on. Let go of every rung and you drop.
///   At the top, break the window and climb in through it.
///
/// The ladder's local Y axis runs from foot to top and its rungs face local +Z, the climbing side.
/// </summary>
public class RescueLadder : MonoBehaviour
{
    [Tooltip("Length from foot to top, in metres.")]
    [SerializeField] float length = 4.4f;
    [Tooltip("Angle to the ground when standing against a wall.")]
    [SerializeField] float standingAngle = 75f;
    [Tooltip("How far in front of you a wall can be when you let go, for the ladder to stand against it.")]
    [SerializeField] float wallSearchDistance = 3.5f;
    [Tooltip("Where along the ladder (metres from the foot) it is held while carried.")]
    [SerializeField] float carryPointFromFoot = 0.8f;

    [Header("Parts")]
    [Tooltip("Grabbed to carry the ladder: colliders around the lower part of the rails.")]
    [SerializeField] XRSimpleInteractable carryHandle;
    [Tooltip("The rungs: grip one to get on the ladder.")]
    [SerializeField] XRSimpleInteractable rungGrip;

    [Header("Climbing")]
    [Tooltip("Climbing speed with the thumbstick (W / S in the simulator), in metres per second.")]
    [SerializeField] float climbSpeed = 0.9f;
    [Tooltip("How far out from the rungs the climber's body stays, in metres.")]
    [SerializeField] float bodyStandOff = 0.4f;
    [Tooltip("How high the climber's feet can go, as metres below the top of the ladder.")]
    [SerializeField] float topMargin = 0.9f;

    enum State { Standing, Lying, Carried }
    State state = State.Standing;
    Transform carryingHand;
    readonly List<Collider> ownColliders = new List<Collider>();
    readonly RaycastHit[] rayHits = new RaycastHit[16];

    // Climbing
    XROrigin origin;
    CharacterController body;
    readonly List<Behaviour> pausedWhileClimbing = new List<Behaviour>();
    readonly Dictionary<IXRSelectInteractor, Vector3> handPositions = new Dictionary<IXRSelectInteractor, Vector3>();
    float climbedAlong;

    public bool IsStanding => state == State.Standing;
    public bool IsCarried => state == State.Carried;
    public bool IsBeingClimbed => handPositions.Count > 0;
    public float Length => length;

    void Awake()
    {
        GetComponentsInChildren(true, ownColliders);
        origin = FindFirstObjectByType<XROrigin>();
        body = origin != null ? origin.GetComponent<CharacterController>() : null;
        // The player climbs right up against the ladder; it must never push them away.
        foreach (var controller in FindObjectsByType<CharacterController>(FindObjectsSortMode.None))
            foreach (var c in ownColliders)
                Physics.IgnoreCollision(controller, c, true);
    }

    void OnEnable()
    {
        carryHandle.selectEntered.AddListener(OnPickedUp);
        carryHandle.selectExited.AddListener(OnPutDown);
        rungGrip.selectEntered.AddListener(OnRungGrabbed);
        rungGrip.selectExited.AddListener(OnRungReleased);
    }

    void OnDisable()
    {
        carryHandle.selectEntered.RemoveListener(OnPickedUp);
        carryHandle.selectExited.RemoveListener(OnPutDown);
        rungGrip.selectEntered.RemoveListener(OnRungGrabbed);
        rungGrip.selectExited.RemoveListener(OnRungReleased);
        handPositions.Clear();
        ResumeLocomotion();
    }

    void Start() => SetClimbable(state == State.Standing);

    void OnRungGrabbed(SelectEnterEventArgs args)
    {
        if (origin == null) return;
        if (handPositions.Count == 0) Mount();
        handPositions[args.interactorObject] = HandInBodySpace(args.interactorObject);
    }

    void OnRungReleased(SelectExitEventArgs args)
    {
        handPositions.Remove(args.interactorObject);
        // Let go with every hand and you drop: gravity comes back.
        if (handPositions.Count == 0) ResumeLocomotion();
    }

    void Mount()
    {
        // Walking and gravity would fight the climb, so they wait while you hold on.
        pausedWhileClimbing.Clear();
        foreach (var p in FindObjectsByType<ContinuousMoveProvider>(FindObjectsSortMode.None)) Pause(p);
        foreach (var p in FindObjectsByType<GravityProvider>(FindObjectsSortMode.None)) Pause(p);
        climbedAlong = Mathf.Clamp(AlongLadder(FeetPosition()), 0f, MaxAlong());
    }

    void Pause(Behaviour b)
    {
        if (!b.enabled) return;
        b.enabled = false;
        pausedWhileClimbing.Add(b);
    }

    void ResumeLocomotion()
    {
        foreach (var b in pausedWhileClimbing) if (b != null) b.enabled = true;
        pausedWhileClimbing.Clear();
    }

    void Update()
    {
        if (handPositions.Count == 0 || origin == null || state != State.Standing) return;

        // 1) Thumbstick (W / S in the simulator) climbs along the ladder.
        float move = StickY() * climbSpeed * Time.deltaTime;

        // 2) Pulling a hand down (towards the feet) lifts the body, like hand over hand.
        var hands = new List<IXRSelectInteractor>(handPositions.Keys);
        foreach (var hand in hands)
        {
            var now = HandInBodySpace(hand);
            var worldDelta = origin.transform.TransformVector(now - handPositions[hand]);
            move -= Vector3.Dot(worldDelta, transform.up) / hands.Count;
            handPositions[hand] = now;
        }

        climbedAlong = Mathf.Clamp(climbedAlong + move, 0f, MaxAlong());

        // Keep the body on the ladder's line, just out from the rungs.
        var target = Foot() + transform.up * climbedAlong + transform.forward * bodyStandOff;
        var delta = target - FeetPosition();
        if (body != null && body.enabled) body.Move(delta);
        else origin.transform.position += delta;
    }

    /// <summary>The player's feet: under the head, at the bottom of the rig.</summary>
    Vector3 FeetPosition()
    {
        var head = origin.Camera != null ? origin.Camera.transform.position : origin.transform.position;
        return new Vector3(head.x, origin.transform.position.y, head.z);
    }

    Vector3 Foot() => transform.position - transform.up * (length * 0.5f);

    float MaxAlong() => Mathf.Max(0f, length - topMargin);

    /// <summary>How far along the ladder (from its foot) the level of <paramref name="point"/> is.</summary>
    float AlongLadder(Vector3 point)
    {
        float rise = Mathf.Max(0.01f, transform.up.y);
        return (point.y - Foot().y) / rise;
    }

    Vector3 HandInBodySpace(IXRSelectInteractor hand) =>
        origin.transform.InverseTransformPoint(hand.GetAttachTransform(rungGrip).position);

    static float StickY()
    {
        // Any controller's thumbstick: "thumbstick" on headsets, "primary2DAxis" in the simulator.
        float best = 0f;
        foreach (var device in InputSystem.devices)
        {
            if (!device.enabled) continue;
            foreach (var name in new[] { "thumbstick", "primary2DAxis" })
            {
                if (device.TryGetChildControl(name) is Vector2Control stick)
                {
                    float y = stick.ReadValue().y;
                    if (Mathf.Abs(y) > Mathf.Abs(best)) best = y;
                }
            }
        }
        return Mathf.Abs(best) < 0.2f ? 0f : best;
    }

    void OnPickedUp(SelectEnterEventArgs args)
    {
        // You can't pick it up while standing on it.
        if (rungGrip.isSelected) return;
        carryingHand = args.interactorObject.GetAttachTransform(carryHandle);
        state = State.Carried;
        SetClimbable(false);
    }

    void OnPutDown(SelectExitEventArgs args)
    {
        if (state != State.Carried || carryHandle.isSelected) return;
        var facing = CarryDirection();
        carryingHand = null;
        PlaceFrom(transform.position - facing * (length * 0.5f - carryPointFromFoot), facing);
    }

    void LateUpdate()
    {
        if (state != State.Carried || carryingHand == null) return;
        // Carried flat at hand height, pointing where the player looks.
        var facing = CarryDirection();
        var centre = carryingHand.position + facing * (length * 0.5f - carryPointFromFoot);
        transform.SetPositionAndRotation(centre, Quaternion.LookRotation(Vector3.up, facing));
    }

    Vector3 CarryDirection()
    {
        var head = Camera.main != null ? Camera.main.transform : carryingHand;
        var flat = head != null ? Vector3.ProjectOnPlane(head.forward, Vector3.up) : transform.up;
        return flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward;
    }

    /// <summary>
    /// Stands the ladder against the wall in front of <paramref name="from"/>, or lays it down
    /// on the ground if there is no wall within reach.
    /// </summary>
    public void PlaceFrom(Vector3 from, Vector3 facing)
    {
        facing = Vector3.ProjectOnPlane(facing, Vector3.up).normalized;
        float groundY = GroundBelow(from);
        var probe = new Vector3(from.x, groundY + 1.4f, from.z);

        if (FindWall(probe, facing, out var wallPoint, out var outward))
            StandAgainst(wallPoint, outward, groundY);
        else
            LayDown(new Vector3(from.x, groundY, from.z), facing);
    }

    /// <summary>Stands the ladder against a wall: foot out from the wall, top resting on it.</summary>
    public void StandAgainst(Vector3 wallPoint, Vector3 outward, float groundY)
    {
        outward = Vector3.ProjectOnPlane(outward, Vector3.up).normalized;
        float rad = standingAngle * Mathf.Deg2Rad;
        float footOut = length * Mathf.Cos(rad);
        float height = length * Mathf.Sin(rad);

        var foot = new Vector3(wallPoint.x, 0f, wallPoint.z) + outward * footOut;
        foot.y = GroundBelow(foot + Vector3.up * 0.5f);
        var top = foot + Vector3.up * height - outward * footOut;

        var along = (top - foot).normalized;
        var face = (outward - Vector3.Dot(outward, along) * along).normalized;
        transform.SetPositionAndRotation((foot + top) * 0.5f, Quaternion.LookRotation(face, along));
        state = State.Standing;
        SetClimbable(true);
    }

    void LayDown(Vector3 groundPoint, Vector3 facing)
    {
        var centre = groundPoint + facing * (length * 0.5f - carryPointFromFoot) + Vector3.up * 0.06f;
        transform.SetPositionAndRotation(centre, Quaternion.LookRotation(Vector3.up, facing));
        state = State.Lying;
        SetClimbable(false);
    }

    void SetClimbable(bool climbable)
    {
        if (rungGrip != null) rungGrip.enabled = climbable;
    }

    bool FindWall(Vector3 origin, Vector3 direction, out Vector3 point, out Vector3 outward)
    {
        point = default;
        outward = default;
        int n = Physics.RaycastNonAlloc(origin, direction, rayHits, wallSearchDistance, ~(1 << 2), QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var hit = rayHits[i];
            if (Ignore(hit.collider) || Mathf.Abs(hit.normal.y) > 0.3f) continue;
            if (hit.distance < nearest) { nearest = hit.distance; point = hit.point; outward = hit.normal; }
        }
        return nearest < float.MaxValue;
    }

    float GroundBelow(Vector3 point)
    {
        int n = Physics.RaycastNonAlloc(point + Vector3.up * 1.5f, Vector3.down, rayHits, 10f, ~(1 << 2), QueryTriggerInteraction.Ignore);
        float best = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            if (Ignore(rayHits[i].collider) || rayHits[i].normal.y < 0.7f) continue;
            // The highest floor that is still below the starting point.
            if (rayHits[i].point.y <= point.y + 0.2f && rayHits[i].point.y > best) best = rayHits[i].point.y;
        }
        return best > float.MinValue ? best : point.y;
    }

    bool Ignore(Collider c) =>
        ownColliders.Contains(c) || c is CharacterController || c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic;

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(transform.position - transform.up * length * 0.5f, transform.position + transform.up * length * 0.5f);
    }
}
