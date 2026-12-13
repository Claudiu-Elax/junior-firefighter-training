using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Makes the equipment usable with the XR Device Simulator (keyboard and mouse). It does
/// nothing with a real headset.
///
/// The simulator only presses a hand's buttons while you are controlling that hand, and reads
/// grip as "is G held right now" the moment you switch back to it. So with hold-to-grip, a
/// carried item drops as soon as you go back to the hand holding it, and you can never spray
/// while looking around. Only for equipment marked <see cref="KeepInHandInSimulator"/> (the hose
/// nozzle, the extinguisher, the ladder's carry handle):
///  - Grip toggles while holding it: press G once to grab, press G again to let go.
///  - The hose nozzle and the extinguisher latch: click once to start spraying, click again to stop.
///    Switch to body mode (U) and you can look around and walk while it keeps spraying.
/// Everything else, like doors and ladder rungs, stays hold-to-grip: let go of G and it lets go.
/// </summary>
public static class SimulatorControls
{
    /// <summary>True when the XR Device Simulator is running in this scene.</summary>
    public static bool Active { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Setup()
    {
        var simulator = Object.FindFirstObjectByType<XRDeviceSimulator>();
        Active = simulator != null && simulator.isActiveAndEnabled;
        if (Active)
            Debug.Log("Simulator controls: G grabs (hold it for doors and rungs). Hose, extinguisher and ladder stay in " +
                      "hand until you press G again; left click starts/stops spraying. T / Y pick the left / right hand, " +
                      "U = body mode (look and walk with the hands following).");
    }

    /// <summary>
    /// For objects you press rather than hold, like the window glass or the truck valve: if the
    /// hand's grip is in toggle mode, lets go again straight after the press.
    /// </summary>
    public static void ReleaseAfterPress(MonoBehaviour owner, IXRSelectInteractor hand, IXRSelectInteractable target)
    {
        if (!Active || owner == null || !owner.isActiveAndEnabled) return;
        if (hand is XRBaseInputInteractor input && input.selectActionTrigger == XRBaseInputInteractor.InputTriggerType.Toggle)
            owner.StartCoroutine(ReleaseNextFrame(hand, target));
    }

    static IEnumerator ReleaseNextFrame(IXRSelectInteractor hand, IXRSelectInteractable target)
    {
        yield return null;
        if (hand is Object handObject && handObject == null) yield break;
        if (target is Object targetObject && targetObject == null) yield break;
        if (!target.isSelected || !target.interactorsSelecting.Contains(hand)) yield break;
        var manager = (target as XRBaseInteractable)?.interactionManager;
        if (manager != null) manager.SelectExit(hand, target);
    }
}
