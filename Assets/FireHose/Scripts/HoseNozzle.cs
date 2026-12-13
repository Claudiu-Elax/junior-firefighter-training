using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// The shut-off of the hose nozzle. While the nozzle is held, hold the trigger to open it and
/// spray; let go to shut it. Water only comes out once the supply valve on the truck is open
/// and the hose has filled.
///
/// Trains short bursts: the time the nozzle has been open is counted in <see cref="TotalFlowSeconds"/>
/// and <see cref="BurstCount"/>, ready for scoring later.
/// </summary>
[RequireComponent(typeof(XRGrabInteractable))]
public class HoseNozzle : MonoBehaviour
{
    [SerializeField] FireHose hose;
    [Tooltip("The water stream. Its emission is switched on and off; the system itself keeps running.")]
    [SerializeField] ParticleSystem stream;
    [Tooltip("Optional sound that plays while water flows.")]
    [SerializeField] AudioSource flowSound;

    XRGrabInteractable grab;
    bool triggerHeld;
    bool flowing;
    float fullSpeed;

    public bool IsOpen => triggerHeld && grab.isSelected;
    public bool IsFlowing => flowing;
    public float TotalFlowSeconds { get; private set; }
    public int BurstCount { get; private set; }

    void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
        if (stream != null)
        {
            var emission = stream.emission;
            emission.enabled = false;
            fullSpeed = stream.main.startSpeedMultiplier;
            stream.Play();
        }
    }

    void OnEnable()
    {
        grab.activated.AddListener(OnTriggerPressed);
        grab.deactivated.AddListener(OnTriggerReleased);
        grab.selectExited.AddListener(OnLetGo);
    }

    void OnDisable()
    {
        grab.activated.RemoveListener(OnTriggerPressed);
        grab.deactivated.RemoveListener(OnTriggerReleased);
        grab.selectExited.RemoveListener(OnLetGo);
        triggerHeld = false;
        SetFlowing(false);
    }

    // With a headset: hold the trigger to spray. In the device simulator: click to start, click to stop.
    void OnTriggerPressed(ActivateEventArgs args) => triggerHeld = SimulatorControls.Active ? !triggerHeld : true;

    void OnTriggerReleased(DeactivateEventArgs args)
    {
        if (!SimulatorControls.Active) triggerHeld = false;
    }

    // Dropping the nozzle shuts it, as a real nozzle should never be left flowing.
    void OnLetGo(SelectExitEventArgs args) => triggerHeld = false;

    void Update()
    {
        SetFlowing(IsOpen && hose != null && hose.HasWater);
        if (!flowing) return;
        TotalFlowSeconds += Time.deltaTime;

        // Weaker pressure means a slower jet that falls short.
        if (stream != null)
        {
            var main = stream.main;
            main.startSpeedMultiplier = fullSpeed * Mathf.Sqrt(hose.Pressure);
        }
    }

    void SetFlowing(bool value)
    {
        if (value == flowing) return;
        flowing = value;
        if (flowing) BurstCount++;

        if (stream != null)
        {
            var emission = stream.emission;
            emission.enabled = flowing;
        }
        if (flowSound != null)
        {
            if (flowing) flowSound.Play();
            else flowSound.Stop();
        }
    }
}
