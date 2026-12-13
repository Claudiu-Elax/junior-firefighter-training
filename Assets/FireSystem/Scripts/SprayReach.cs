using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lets a spray put out fires. Put it on the spray's particle system (the hose's water stream,
/// the extinguisher's powder). While the spray is on, it traces the path its particles take,
/// using their real speed, gravity and drag, stops at the first wall or object in the way,
/// and douses every <see cref="FireSource"/> the spray passes through.
///
/// No colliders are needed on the fires, so they never block the player or the hose.
/// </summary>
[RequireComponent(typeof(ParticleSystem))]
public class SprayReach : MonoBehaviour
{
    [Tooltip("How fast this spray puts fires out: 1 = water at full pressure. Powder is stronger.")]
    [SerializeField] float power = 1f;
    [Tooltip("Width of the spray where it leaves the nozzle, as a radius in metres.")]
    [SerializeField] float startRadius = 0.15f;
    [Tooltip("Extra radius for every metre travelled, as the spray spreads out.")]
    [SerializeField] float spread = 0.06f;
    [Tooltip("Points along the path to check; more is more accurate.")]
    [SerializeField] int samples = 16;
    [Tooltip("Draw the traced path in the Scene view while spraying.")]
    [SerializeField] bool showPath;

    ParticleSystem spray;
    readonly Vector3[] path = new Vector3[64];
    readonly Dictionary<FireSource, float> hits = new Dictionary<FireSource, float>();
    readonly RaycastHit[] rayHits = new RaycastHit[8];

    /// <summary>The fire this spray is currently hitting hardest, if any.</summary>
    public FireSource CurrentTarget { get; private set; }

    void Awake() => spray = GetComponent<ParticleSystem>();

    void Update()
    {
        CurrentTarget = null;
        if (!spray.emission.enabled || FireSource.Burning.Count == 0) return;

        int count = TracePath();
        hits.Clear();
        float travelled = 0f;
        for (int i = 0; i < count - 1; i++)
        {
            float segmentLength = Vector3.Distance(path[i], path[i + 1]);
            float reach = startRadius + spread * (travelled + segmentLength * 0.5f);
            foreach (var fire in FireSource.Burning)
            {
                float distance = DistanceToSegment(fire.Centre, path[i], path[i + 1]);
                float limit = reach + fire.CurrentRadius;
                if (distance > limit) continue;
                // Full effect through the middle of the spray, less at its edge.
                float strength = Mathf.Lerp(1f, 0.35f, distance / limit);
                if (!hits.TryGetValue(fire, out var best) || strength > best) hits[fire] = strength;
            }
            travelled += segmentLength;
        }

        float bestStrength = 0f;
        foreach (var pair in hits)
        {
            pair.Key.Douse(power * pair.Value * Time.deltaTime);
            if (pair.Value > bestStrength) { bestStrength = pair.Value; CurrentTarget = pair.Key; }
        }
    }

    /// <summary>Fills <see cref="path"/> along the particles' flight and returns how many points.</summary>
    int TracePath()
    {
        var main = spray.main;
        float speed = Average(main.startSpeed) ;
        float lifetime = Average(main.startLifetime);
        var gravity = Physics.gravity * main.gravityModifierMultiplier;
        var limit = spray.limitVelocityOverLifetime;
        float drag = limit.enabled ? limit.drag.constant : 0f;

        int steps = Mathf.Clamp(samples, 2, path.Length - 1);
        float dt = lifetime / steps;
        var position = transform.position;
        var velocity = transform.forward * speed;
        path[0] = position;
        int count = 1;
        for (int i = 0; i < steps; i++)
        {
            velocity += gravity * dt;
            velocity *= Mathf.Max(0f, 1f - drag * dt);
            var next = position + velocity * dt;

            // The spray stops at the first solid thing in its way (fires on top of it still count).
            if (Blocked(position, next, out var hitPoint))
            {
                path[count++] = hitPoint;
                break;
            }
            path[count++] = next;
            position = next;
        }

        if (showPath)
            for (int i = 0; i < count - 1; i++) Debug.DrawLine(path[i], path[i + 1], Color.cyan);
        return count;
    }

    bool Blocked(Vector3 from, Vector3 to, out Vector3 hitPoint)
    {
        hitPoint = to;
        var delta = to - from;
        float distance = delta.magnitude;
        if (distance < 1e-4f) return false;
        int n = Physics.RaycastNonAlloc(from, delta / distance, rayHits, distance, ~(1 << 2), QueryTriggerInteraction.Ignore);
        float nearest = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var c = rayHits[i].collider;
            // Not the nozzle or extinguisher doing the spraying, and not the player.
            if (c.transform.IsChildOf(transform.root) || c is CharacterController) continue;
            if (rayHits[i].distance < nearest) { nearest = rayHits[i].distance; hitPoint = rayHits[i].point; }
        }
        return nearest < float.MaxValue;
    }

    static float Average(ParticleSystem.MinMaxCurve curve)
    {
        switch (curve.mode)
        {
            case ParticleSystemCurveMode.Constant: return curve.constant;
            case ParticleSystemCurveMode.TwoConstants: return (curve.constantMin + curve.constantMax) * 0.5f;
            default: return curve.curveMultiplier;
        }
    }

    static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        float t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
        return Vector3.Distance(point, a + ab * t);
    }
}
