using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// A fire that can be put out. Put it on the object that holds the fire's effects and light.
///
/// Sprays (water from the hose, powder from the extinguisher) that reach the fire lower its
/// <see cref="Intensity"/>: the flames shrink, thin out and the light dims, and at zero the fire
/// goes out. Stop too early and, after a few seconds without being hit, it slowly grows back,
/// so it has to be fully knocked down.
/// </summary>
public class FireSource : MonoBehaviour
{
    static readonly List<FireSource> burning = new List<FireSource>();

    /// <summary>Every fire that is currently alight.</summary>
    public static IReadOnlyList<FireSource> Burning => burning;

    [Tooltip("Centre of the flames, relative to this object.")]
    [SerializeField] Vector3 centreOffset = new Vector3(0f, 0.35f, 0f);
    [Tooltip("Rough size of the flames at full strength, in metres.")]
    [SerializeField] float radius = 0.6f;
    [Tooltip("Seconds of a direct, full-pressure water hit needed to put it out.")]
    [SerializeField] float toughness = 5f;
    [Tooltip("Seconds without being hit before a part-extinguished fire starts growing back.")]
    [SerializeField] float regrowDelay = 4f;
    [Tooltip("How fast it grows back, in intensity per second.")]
    [SerializeField] float regrowRate = 0.05f;
    [Tooltip("Flame size, as a fraction of full size, just before it goes out.")]
    [SerializeField, Range(0f, 1f)] float smallestFlames = 0.25f;

    public UnityEvent onExtinguished;

    ParticleSystem[] systems;
    float[] baseRates;
    float[] baseSizes;
    FireLightFlicker[] flickers;
    Light[] plainLights;
    float[] plainLightBase;

    float intensity = 1f;
    float lastHit = -999f;
    bool isOut;

    public float Intensity => intensity;
    public bool IsOut => isOut;
    public Vector3 Centre => transform.position + centreOffset;
    public float CurrentRadius => radius * Mathf.Lerp(smallestFlames, 1f, intensity);

    void Awake()
    {
        systems = GetComponentsInChildren<ParticleSystem>(true);
        baseRates = new float[systems.Length];
        baseSizes = new float[systems.Length];
        for (int i = 0; i < systems.Length; i++)
        {
            baseRates[i] = systems[i].emission.rateOverTimeMultiplier;
            baseSizes[i] = systems[i].main.startSizeMultiplier;
        }

        flickers = GetComponentsInChildren<FireLightFlicker>(true);
        var lights = new List<Light>();
        foreach (var l in GetComponentsInChildren<Light>(true))
            if (l.GetComponent<FireLightFlicker>() == null) lights.Add(l);
        plainLights = lights.ToArray();
        plainLightBase = new float[plainLights.Length];
        for (int i = 0; i < plainLights.Length; i++) plainLightBase[i] = plainLights[i].intensity;
    }

    void OnEnable()
    {
        if (!isOut && !burning.Contains(this)) burning.Add(this);
    }

    void OnDisable() => burning.Remove(this);

    /// <summary>
    /// Douses the fire. <paramref name="amount"/> is in "seconds of direct water": a full hit
    /// from the hose for one frame passes Time.deltaTime.
    /// </summary>
    public void Douse(float amount)
    {
        if (isOut || amount <= 0f) return;
        lastHit = Time.time;
        intensity -= amount / Mathf.Max(0.01f, toughness);
        if (intensity <= 0f) Extinguish();
        else Apply();
    }

    void Update()
    {
        if (isOut || intensity >= 1f || Time.time - lastHit < regrowDelay) return;
        intensity = Mathf.Min(1f, intensity + regrowRate * Time.deltaTime);
        Apply();
    }

    void Apply()
    {
        float size = Mathf.Lerp(smallestFlames, 1f, intensity);
        for (int i = 0; i < systems.Length; i++)
        {
            var emission = systems[i].emission;
            emission.rateOverTimeMultiplier = baseRates[i] * intensity;
            var main = systems[i].main;
            main.startSizeMultiplier = baseSizes[i] * size;
        }
        foreach (var f in flickers) f.Scale = intensity;
        for (int i = 0; i < plainLights.Length; i++) plainLights[i].intensity = plainLightBase[i] * intensity;
    }

    void Extinguish()
    {
        intensity = 0f;
        isOut = true;
        burning.Remove(this);
        // Stop new flames; the ones already alive fade out naturally.
        foreach (var ps in systems) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        foreach (var f in flickers) f.Scale = 0f;
        foreach (var l in plainLights) l.intensity = 0f;
        onExtinguished?.Invoke();
    }

    /// <summary>Lights the fire again at full strength, for restarting a training run.</summary>
    public void Reignite()
    {
        isOut = false;
        intensity = 1f;
        if (!burning.Contains(this)) burning.Add(this);
        foreach (var ps in systems) ps.Play(true);
        Apply();
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.4f, 0f);
        Gizmos.DrawWireSphere(transform.position + centreOffset, radius);
    }
}
