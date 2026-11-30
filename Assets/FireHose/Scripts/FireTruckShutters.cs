using UnityEngine;

/// <summary>
/// Opens or closes the roll-up side shutters of a fire truck from the Firefighters Pack.
/// Put it on the truck's root object and assign the truck's "ShutterAction" clip.
/// The Open slider works in the editor too, so you can see the compartments while placing things.
/// </summary>
[ExecuteAlways]
public class FireTruckShutters : MonoBehaviour
{
    [Tooltip("The truck's shutter animation, found inside its FBX file.")]
    [SerializeField] AnimationClip shutterClip;

    [Tooltip("0 = shutters closed, 1 = fully open. If it looks reversed, flip 'Clip Starts Open'.")]
    [SerializeField, Range(0f, 1f)] float open = 1f;

    [Tooltip("Tick this if the clip starts with the shutters open and ends with them closed.")]
    [SerializeField] bool clipStartsOpen;

    [Tooltip("Seconds a full open or close takes when changed from code at runtime.")]
    [SerializeField] float moveDuration = 1.5f;

    float target;

    public float OpenAmount
    {
        get => open;
        set { open = Mathf.Clamp01(value); target = open; Apply(); }
    }

    public void OpenShutters() => target = 1f;

    public void CloseShutters() => target = 0f;

    void OnEnable()
    {
        target = open;
        Apply();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        target = open;
        // Sampling an animation is not allowed inside OnValidate itself.
        UnityEditor.EditorApplication.delayCall += () => { if (this != null) Apply(); };
    }
#endif

    void Update()
    {
        if (!Application.isPlaying || Mathf.Approximately(open, target)) return;
        open = Mathf.MoveTowards(open, target, Time.deltaTime / Mathf.Max(0.01f, moveDuration));
        Apply();
    }

    void Apply()
    {
        if (shutterClip == null) return;
        float t = clipStartsOpen ? 1f - open : open;
        shutterClip.SampleAnimation(gameObject, t * shutterClip.length);
    }
}
