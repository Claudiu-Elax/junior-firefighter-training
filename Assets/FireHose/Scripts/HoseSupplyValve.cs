using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// The valve on the truck that sends water into the hose. Press grip on it, from close up,
/// to open it; press again to close it. The handle turns and a light shows red (closed) or
/// green (open).
///
/// Procedure it trains: run the hose off the reel to where it is needed first, then charge it.
/// Charging with the hose still on the reel gives a weak stream until more is pulled off.
/// </summary>
[RequireComponent(typeof(XRSimpleInteractable))]
public class HoseSupplyValve : MonoBehaviour
{
    [SerializeField] FireHose hose;
    [Tooltip("The lever that turns a quarter turn when the valve opens.")]
    [SerializeField] Transform handle;
    [SerializeField] Vector3 openRotation = new Vector3(0f, 0f, 90f);
    [Tooltip("Shows red when closed and green when open.")]
    [SerializeField] Renderer indicator;
    [SerializeField] float maxReach = 0.8f;

    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

    XRSimpleInteractable interactable;
    Quaternion closedRotation;
    MaterialPropertyBlock block;

    public bool IsOpen => hose != null && hose.IsCharged;

    void Awake()
    {
        interactable = GetComponent<XRSimpleInteractable>();
        if (handle != null) closedRotation = handle.localRotation;
        block = new MaterialPropertyBlock();
        Refresh();
    }

    void OnEnable() => interactable.selectEntered.AddListener(OnPressed);

    void OnDisable() => interactable.selectEntered.RemoveListener(OnPressed);

    void OnPressed(SelectEnterEventArgs args)
    {
        // In the device simulator grip toggles; let go again so every G press works the valve.
        SimulatorControls.ReleaseAfterPress(this, args.interactorObject, interactable);

        // Only from close up, so the long ray can't work the valve from across the yard.
        var hand = args.interactorObject.GetAttachTransform(interactable).position;
        var col = GetComponent<Collider>();
        float distance = col != null ? Vector3.Distance(col.ClosestPoint(hand), hand) : Vector3.Distance(transform.position, hand);
        if (distance > maxReach) return;
        Toggle();
    }

    public void Toggle() => SetOpen(!IsOpen);

    public void SetOpen(bool open)
    {
        if (hose != null) hose.SetCharged(open);
        Refresh();
    }

    void Refresh()
    {
        bool open = IsOpen;
        if (handle != null)
            handle.localRotation = open ? closedRotation * Quaternion.Euler(openRotation) : closedRotation;
        if (indicator != null)
        {
            var color = open ? new Color(0.1f, 0.9f, 0.2f) : new Color(0.9f, 0.1f, 0.1f);
            indicator.GetPropertyBlock(block);
            block.SetColor(BaseColor, color);
            block.SetColor(EmissionColor, color * 2f);
            indicator.SetPropertyBlock(block);
        }
    }
}
