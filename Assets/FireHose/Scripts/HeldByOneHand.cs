using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Once one hand holds this object, the other hand ignores it: no hover, no grab.
///
/// Without it, pressing grip with the free hand next to a held object takes the object across
/// to that hand, instead of grabbing what the free hand is really reaching for. For example,
/// reaching for the extinguisher's hose would take the whole extinguisher out of the carrying
/// hand, or gripping a window frame would take the hose nozzle.
/// </summary>
[RequireComponent(typeof(XRBaseInteractable))]
public class HeldByOneHand : MonoBehaviour
{
    readonly Filter filter = new Filter();
    XRBaseInteractable interactable;

    void Awake() => interactable = GetComponent<XRBaseInteractable>();

    void OnEnable()
    {
        interactable.hoverFilters.Add(filter);
        interactable.selectFilters.Add(filter);
    }

    void OnDisable()
    {
        interactable.hoverFilters.Remove(filter);
        interactable.selectFilters.Remove(filter);
    }

    /// <summary>The filter itself, for scripts that add it to an interactable directly.</summary>
    public class Filter : IXRHoverFilter, IXRSelectFilter
    {
        public bool canProcess => true;

        public bool Process(IXRHoverInteractor interactor, IXRHoverInteractable interactable) =>
            !(interactable is IXRSelectInteractable selectable) || IsFreeOrMine(interactor as IXRSelectInteractor, selectable);

        public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable) =>
            IsFreeOrMine(interactor, interactable);

        static bool IsFreeOrMine(IXRSelectInteractor interactor, IXRSelectInteractable interactable) =>
            !interactable.isSelected || (interactor != null && interactable.interactorsSelecting.Contains(interactor));
    }
}
