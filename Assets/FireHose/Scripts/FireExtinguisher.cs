using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// A portable fire extinguisher, used the real way with two hands:
///  - one hand carries it by the handle (grip) and squeezes the lever (trigger);
///  - the other hand takes the hose nozzle off its clip (grip) and aims it.
/// The powder comes out of the hose nozzle, in the direction it points. Left on its clip, the
/// nozzle points down and forward, so a one-handed squeeze sprays the floor in front of you.
/// Squeezing the trigger on the nozzle hand works too, as long as the extinguisher is carried.
///
/// It holds a limited charge, like a real one (a 6 kg powder extinguisher empties in roughly
/// 10 to 15 seconds).
/// </summary>
[RequireComponent(typeof(XRGrabInteractable))]
public class FireExtinguisher : MonoBehaviour
{
    [Tooltip("The hose nozzle the second hand grabs.")]
    [SerializeField] XRGrabInteractable hoseNozzle;
    [Tooltip("Where the nozzle rests on the body when nobody holds it.")]
    [SerializeField] Transform nozzleClip;
    [Tooltip("The hose, used for how far the nozzle can be pulled from the body.")]
    [SerializeField] FlexibleHose hose;
    [Tooltip("Where the hose leaves the valve head.")]
    [SerializeField] Transform hoseStart;
    [Tooltip("The powder spray, at the nozzle tip. Its emission is switched on and off.")]
    [SerializeField] ParticleSystem spray;
    [Tooltip("Seconds of spraying before it is empty.")]
    [SerializeField] float capacitySeconds = 12f;
    [Tooltip("Optional sound that plays while spraying.")]
    [SerializeField] AudioSource spraySound;

    public UnityEvent onEmpty;

    XRGrabInteractable body;
    Rigidbody nozzleBody;
    readonly HashSet<IXRActivateInteractor> squeezing = new HashSet<IXRActivateInteractor>();
    bool spraying;
    float remaining;

    public bool IsSpraying => spraying;
    public bool IsHoseInHand => hoseNozzle != null && hoseNozzle.isSelected;
    public float RemainingFraction => capacitySeconds > 0f ? remaining / capacitySeconds : 0f;

    void Awake()
    {
        body = GetComponent<XRGrabInteractable>();
        remaining = capacitySeconds;
        if (hoseNozzle != null)
        {
            nozzleBody = hoseNozzle.GetComponent<Rigidbody>();
            // The clipped nozzle sits against the body; keep it from shoving its own extinguisher.
            foreach (var a in hoseNozzle.GetComponentsInChildren<Collider>())
            foreach (var b in GetComponents<Collider>())
                Physics.IgnoreCollision(a, b);
        }
        if (spray != null)
        {
            var emission = spray.emission;
            emission.enabled = false;
            spray.Play();
        }
    }

    void OnEnable()
    {
        Listen(body, true);
        if (hoseNozzle != null)
        {
            Listen(hoseNozzle, true);
            hoseNozzle.selectExited.AddListener(OnNozzleReleased);
        }
    }

    void OnDisable()
    {
        Listen(body, false);
        if (hoseNozzle != null)
        {
            Listen(hoseNozzle, false);
            hoseNozzle.selectExited.RemoveListener(OnNozzleReleased);
        }
        squeezing.Clear();
        SetSpraying(false);
    }

    void Listen(XRGrabInteractable grab, bool on)
    {
        if (on)
        {
            grab.activated.AddListener(OnSqueeze);
            grab.deactivated.AddListener(OnRelease);
            grab.selectExited.AddListener(OnLetGo);
        }
        else
        {
            grab.activated.RemoveListener(OnSqueeze);
            grab.deactivated.RemoveListener(OnRelease);
            grab.selectExited.RemoveListener(OnLetGo);
        }
    }

    // With a headset: hold the trigger to squeeze. In the device simulator: click to start, click to stop.
    void OnSqueeze(ActivateEventArgs args)
    {
        if (SimulatorControls.Active && squeezing.Count > 0) squeezing.Clear();
        else squeezing.Add(args.interactorObject);
    }

    void OnRelease(DeactivateEventArgs args)
    {
        if (!SimulatorControls.Active) squeezing.Remove(args.interactorObject);
    }

    void OnLetGo(SelectExitEventArgs args)
    {
        if (args.interactorObject is IXRActivateInteractor hand) squeezing.Remove(hand);
    }

    // Let go of the nozzle and it springs back onto its clip on the body.
    void OnNozzleReleased(SelectExitEventArgs args) => ClipNozzle();

    void ClipNozzle()
    {
        if (hoseNozzle == null || nozzleClip == null) return;
        if (nozzleBody != null) nozzleBody.isKinematic = true;
        hoseNozzle.transform.SetPositionAndRotation(nozzleClip.position, nozzleClip.rotation);
    }

    void Start() => ClipNozzle();

    void Update()
    {
        bool wasEmpty = remaining <= 0f;
        // The lever is on the body, so it must be carried to be squeezed.
        SetSpraying(body.isSelected && squeezing.Count > 0 && remaining > 0f);
        if (spraying)
        {
            remaining = Mathf.Max(0f, remaining - Time.deltaTime);
            if (!wasEmpty && remaining <= 0f) onEmpty?.Invoke();
        }
    }

    void LateUpdate()
    {
        if (hoseNozzle == null) return;

        // On its clip, the nozzle rides along with the body.
        if (!hoseNozzle.isSelected)
        {
            ClipNozzle();
            return;
        }

        // Pulled further than the hose reaches, the nozzle slips out of the hand.
        if (hose != null && hoseStart != null
            && Vector3.Distance(hoseStart.position, hoseNozzle.transform.position) > hose.Length + 0.1f)
        {
            var manager = hoseNozzle.interactionManager;
            if (manager != null)
                foreach (var hand in new List<IXRSelectInteractor>(hoseNozzle.interactorsSelecting))
                    manager.SelectExit(hand, hoseNozzle);
        }
    }

    /// <summary>Refills it, for restarting a training run.</summary>
    public void Refill() => remaining = capacitySeconds;

    void SetSpraying(bool value)
    {
        if (value == spraying) return;
        spraying = value;
        if (spray != null)
        {
            var emission = spray.emission;
            emission.enabled = spraying;
        }
        if (spraySound != null)
        {
            if (spraying) spraySound.Play();
            else spraySound.Stop();
        }
    }
}
