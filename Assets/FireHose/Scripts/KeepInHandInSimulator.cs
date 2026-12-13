using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Equipment you carry around while doing other things (hose nozzle, extinguisher, ladder).
/// In the XR Device Simulator, the hand holding it switches to toggle grip: it stays in hand
/// after you let go of G, through switching hands, looking around and walking, until you press
/// G again on that hand. The hand then goes back to normal hold-to-grip.
/// With a real headset this does nothing.
/// </summary>
[RequireComponent(typeof(XRBaseInteractable))]
public class KeepInHandInSimulator : MonoBehaviour
{
    XRBaseInteractable interactable;
    readonly Dictionary<XRBaseInputInteractor, XRBaseInputInteractor.InputTriggerType> previousModes =
        new Dictionary<XRBaseInputInteractor, XRBaseInputInteractor.InputTriggerType>();

    void Awake() => interactable = GetComponent<XRBaseInteractable>();

    void OnEnable()
    {
        interactable.selectEntered.AddListener(OnGrabbed);
        interactable.selectExited.AddListener(OnLetGo);
    }

    void OnDisable()
    {
        interactable.selectEntered.RemoveListener(OnGrabbed);
        interactable.selectExited.RemoveListener(OnLetGo);
        foreach (var pair in previousModes)
            if (pair.Key != null) pair.Key.selectActionTrigger = pair.Value;
        previousModes.Clear();
    }

    void OnGrabbed(SelectEnterEventArgs args)
    {
        if (!SimulatorControls.Active || !(args.interactorObject is XRBaseInputInteractor hand)) return;
        if (!previousModes.ContainsKey(hand)) previousModes[hand] = hand.selectActionTrigger;
        // The selection is already active, so toggle mode keeps it until the next G press.
        hand.selectActionTrigger = XRBaseInputInteractor.InputTriggerType.Toggle;
    }

    void OnLetGo(SelectExitEventArgs args)
    {
        if (!(args.interactorObject is XRBaseInputInteractor hand)) return;
        if (previousModes.TryGetValue(hand, out var mode))
        {
            hand.selectActionTrigger = mode;
            previousModes.Remove(hand);
        }
    }
}
