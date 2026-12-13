using UnityEngine;

/// <summary>
/// Makes a point light flicker like firelight. Put it on the light that sits in a fire.
/// </summary>
[RequireComponent(typeof(Light))]
public class FireLightFlicker : MonoBehaviour
{
    [SerializeField] float baseIntensity = 4f;
    [Tooltip("How far the intensity swings either side of the base, as a fraction of it.")]
    [SerializeField, Range(0f, 1f)] float flicker = 0.35f;
    [SerializeField] float speed = 6f;

    Light fireLight;
    float seed;

    /// <summary>0 to 1: how strongly the fire is burning. Set by <see cref="FireSource"/>.</summary>
    public float Scale { get; set; } = 1f;

    void Awake()
    {
        fireLight = GetComponent<Light>();
        seed = Random.value * 100f;
    }

    void Update()
    {
        float noise = Mathf.PerlinNoise(seed, Time.time * speed) * 2f - 1f;
        fireLight.intensity = baseIntensity * Scale * (1f + noise * flicker);
        fireLight.enabled = Scale > 0.001f;
    }
}
