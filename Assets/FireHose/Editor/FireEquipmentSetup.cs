using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Attachment;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Adds the water side of the fire equipment: the supply valve on the truck, the water stream
/// on the hose nozzle, and a portable fire extinguisher in the house.
/// Menus under Tools > Junior Firefighter. Nothing is saved automatically.
/// </summary>
public static class FireEquipmentSetup
{
    const string MaterialFolder = "Assets/FireHose/Materials";
    const string ExtinguisherModel = "Assets/fire_extinguisher.fbx";
    const string UrpParticleMaterial = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/ParticlesUnlit.mat";

    // On FireTruck1, in the truck's own space: the pillar just in front of the reel compartment,
    // on the side that faces the house.
    static readonly Vector3 ValveLocal = new Vector3(1.10f, 1.18f, -1.9f);

    // In the ground-floor hall, against the wall beside the kitchen door.
    static readonly Vector3 ExtinguisherSpot = new Vector3(-1.5f, 0f, 0.78f);

    [MenuItem("Tools/Junior Firefighter/Add Water Valve And Nozzle Spray")]
    static void AddWaterToSceneTruck()
    {
        var truck = GameObject.Find("FireTruck1_Scene");
        if (truck == null)
        {
            EditorUtility.DisplayDialog("Fire truck", "Place the fire truck first (Tools > Junior Firefighter > Place Fire Truck With Hose).", "OK");
            return;
        }
        AddWaterSystem(truck);
        EditorSceneManager.MarkSceneDirty(truck.scene);
    }

    /// <summary>Adds the supply valve and the nozzle's water stream to a truck that already has its hose.</summary>
    public static void AddWaterSystem(GameObject truck)
    {
        var hose = truck.GetComponentInChildren<FireHose>(true);
        var nozzleGrab = hose.GetComponentInChildren<XRGrabInteractable>(true);
        var nozzle = nozzleGrab.transform;

        // Water stream out of the nozzle tip (the nozzle points +Z, tip at its front).
        var old = nozzle.Find("WaterStream");
        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
        var box = nozzle.GetComponent<BoxCollider>();
        float tipZ = box != null ? box.center.z + box.size.z * 0.5f + 0.01f : 0.21f;
        var stream = CreateWaterStream(nozzle, new Vector3(0f, 0.018f, tipZ));

        var nozzleScript = nozzle.GetComponent<HoseNozzle>() ?? Undo.AddComponent<HoseNozzle>(nozzle.gameObject);
        var so = new SerializedObject(nozzleScript);
        so.FindProperty("hose").objectReferenceValue = hose;
        so.FindProperty("stream").objectReferenceValue = stream;
        so.ApplyModifiedPropertiesWithoutUndo();

        // Supply valve on the truck side.
        var oldValve = truck.transform.Find("SupplyValve");
        if (oldValve != null) Undo.DestroyObjectImmediate(oldValve.gameObject);
        BuildValve(truck.transform, hose);
    }

    static void BuildValve(Transform truck, FireHose hose)
    {
        var root = new GameObject("SupplyValve");
        Undo.RegisterCreatedObjectUndo(root, "Supply valve");
        root.transform.SetParent(truck, false);
        root.transform.localPosition = ValveLocal;
        root.transform.localRotation = Quaternion.Euler(0f, 90f, 0f); // local +Z faces out of the truck side

        var metal = MakeLitMaterial("M_ValveBody", new Color(0.55f, 0.57f, 0.6f), false);
        var lever = MakeLitMaterial("M_ValveLever", new Color(0.95f, 0.75f, 0.1f), false);
        var light = MakeLitMaterial("M_ValveLight", new Color(0.9f, 0.1f, 0.1f), true);

        var plate = Primitive(PrimitiveType.Cylinder, "Body", root.transform, new Vector3(0f, 0f, 0.02f), new Vector3(0.14f, 0.02f, 0.14f), metal);
        plate.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        var handle = new GameObject("Handle").transform;
        handle.SetParent(root.transform, false);
        handle.localPosition = new Vector3(0f, 0f, 0.05f);
        Primitive(PrimitiveType.Cube, "Lever", handle, new Vector3(0f, 0.07f, 0f), new Vector3(0.035f, 0.18f, 0.035f), lever);

        var indicator = Primitive(PrimitiveType.Sphere, "Indicator", root.transform, new Vector3(0.11f, 0.09f, 0.03f), Vector3.one * 0.04f, light);

        var collider = root.AddComponent<BoxCollider>();
        collider.center = new Vector3(0f, 0.03f, 0.05f);
        collider.size = new Vector3(0.28f, 0.3f, 0.12f);

        root.AddComponent<XRSimpleInteractable>();
        var valve = root.AddComponent<HoseSupplyValve>();
        var so = new SerializedObject(valve);
        so.FindProperty("hose").objectReferenceValue = hose;
        so.FindProperty("handle").objectReferenceValue = handle;
        so.FindProperty("indicator").objectReferenceValue = indicator.GetComponent<Renderer>();
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    [MenuItem("Tools/Junior Firefighter/Place Fire Extinguisher In House")]
    public static void PlaceExtinguisher()
    {
        var existing = GameObject.Find("FireExtinguisher_Scene");
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        var root = new GameObject("FireExtinguisher_Scene");
        Undo.RegisterCreatedObjectUndo(root, "Fire extinguisher");
        var floor = Physics.Raycast(ExtinguisherSpot + Vector3.up * 1.5f, Vector3.down, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore)
            ? hit.point.y : ExtinguisherSpot.y;
        root.transform.position = new Vector3(ExtinguisherSpot.x, floor + 0.005f, ExtinguisherSpot.z);

        // The model stands at the origin, 0.58 m tall, outlet side towards -Z. Its hose is baked
        // into the mesh pointing at the floor, so it is cut out and rebuilt as a real hose with a
        // nozzle the second hand can aim.
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(ExtinguisherModel).GetComponent<MeshRenderer>().sharedMaterials;
        var model = new GameObject("Model");
        model.transform.SetParent(root.transform, false);
        model.AddComponent<MeshFilter>().sharedMesh = BodyMeshWithoutHose();
        model.AddComponent<MeshRenderer>().sharedMaterials = source;
        var rubber = source[0];

        // Carry hand: on the handle under the squeeze lever, the outlet side facing forward.
        var grip = new GameObject("GripPoint").transform;
        grip.SetParent(root.transform, false);
        grip.localPosition = new Vector3(0f, 0.55f, 0.07f);
        grip.localRotation = Quaternion.Euler(0f, 180f, 0f);

        var capsule = root.AddComponent<CapsuleCollider>();
        capsule.center = new Vector3(0f, 0.29f, 0f);
        capsule.radius = 0.085f;
        capsule.height = 0.6f;

        var body = root.AddComponent<Rigidbody>();
        body.mass = 6f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        var grab = root.AddComponent<XRGrabInteractable>();
        root.AddComponent<HeldByOneHand>();
        root.AddComponent<KeepInHandInSimulator>();
        UseOnlyColliders(grab, capsule);
        grab.attachTransform = grip;
        grab.useDynamicAttach = false;
        grab.throwOnDetach = false;
        grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        grab.farAttachMode = InteractableFarAttachMode.Near;

        // Where the hose leaves the valve head, heading out and a little down.
        var hoseStart = new GameObject("HoseStart").transform;
        hoseStart.SetParent(root.transform, false);
        hoseStart.localPosition = new Vector3(0f, 0.515f, -0.035f);
        hoseStart.localRotation = Quaternion.LookRotation(new Vector3(0f, -0.3f, -1f));

        // The clip low on the body where the nozzle rests, pointing down and forward.
        var clip = new GameObject("NozzleClip").transform;
        clip.SetParent(root.transform, false);
        clip.localPosition = new Vector3(0f, 0.2f, -0.115f);
        clip.localRotation = Quaternion.LookRotation(new Vector3(0f, -1f, -0.6f), Vector3.back);

        var nozzle = BuildExtinguisherNozzle(root.transform, clip, rubber, out var hoseEnd, out var spray);

        var hoseObject = new GameObject("Hose");
        hoseObject.transform.SetParent(root.transform, false);
        hoseObject.AddComponent<MeshFilter>();
        hoseObject.AddComponent<MeshRenderer>().sharedMaterial = rubber;
        var hose = hoseObject.AddComponent<FlexibleHose>();
        var hoseSo = new SerializedObject(hose);
        hoseSo.FindProperty("start").objectReferenceValue = hoseStart;
        hoseSo.FindProperty("end").objectReferenceValue = hoseEnd;
        hoseSo.FindProperty("length").floatValue = 0.75f;
        hoseSo.ApplyModifiedPropertiesWithoutUndo();

        var extinguisher = root.AddComponent<FireExtinguisher>();
        var so = new SerializedObject(extinguisher);
        so.FindProperty("hoseNozzle").objectReferenceValue = nozzle;
        so.FindProperty("nozzleClip").objectReferenceValue = clip;
        so.FindProperty("hose").objectReferenceValue = hose;
        so.FindProperty("hoseStart").objectReferenceValue = hoseStart;
        so.FindProperty("spray").objectReferenceValue = spray;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(root.scene);
        Selection.activeGameObject = root;
    }

    static XRGrabInteractable BuildExtinguisherNozzle(Transform root, Transform clip, Material rubber,
        out Transform hoseEnd, out ParticleSystem spray)
    {
        var nozzle = new GameObject("HoseNozzle");
        nozzle.transform.SetParent(root, false);
        nozzle.transform.SetPositionAndRotation(clip.position, clip.rotation);

        // A short black horn, pointing along its +Z (the spray direction).
        var barrel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        barrel.name = "Barrel";
        Object.DestroyImmediate(barrel.GetComponent<Collider>());
        barrel.transform.SetParent(nozzle.transform, false);
        barrel.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        barrel.transform.localScale = new Vector3(0.03f, 0.045f, 0.03f);
        barrel.GetComponent<Renderer>().sharedMaterial = rubber;

        var horn = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        horn.name = "Horn";
        Object.DestroyImmediate(horn.GetComponent<Collider>());
        horn.transform.SetParent(nozzle.transform, false);
        horn.transform.localPosition = new Vector3(0f, 0f, 0.05f);
        horn.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        horn.transform.localScale = new Vector3(0.042f, 0.008f, 0.042f);
        horn.GetComponent<Renderer>().sharedMaterial = rubber;

        hoseEnd = new GameObject("HoseEnd").transform;
        hoseEnd.SetParent(nozzle.transform, false);
        hoseEnd.localPosition = new Vector3(0f, 0f, -0.045f);
        hoseEnd.localRotation = Quaternion.LookRotation(Vector3.back);

        var grip = new GameObject("GripPoint").transform;
        grip.SetParent(nozzle.transform, false);
        grip.localPosition = new Vector3(0f, 0f, -0.01f);

        spray = CreatePowderSpray(nozzle.transform, new Vector3(0f, 0f, 0.06f));

        var box = nozzle.AddComponent<BoxCollider>();
        // Bigger than the nozzle itself so it is easy to reach for next to the body.
        box.size = new Vector3(0.1f, 0.1f, 0.16f);

        var body = nozzle.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;
        body.interpolation = RigidbodyInterpolation.Interpolate;

        var grab = nozzle.AddComponent<XRGrabInteractable>();
        nozzle.AddComponent<HeldByOneHand>();
        nozzle.AddComponent<KeepInHandInSimulator>();
        UseOnlyColliders(grab, box);
        grab.attachTransform = grip;
        grab.useDynamicAttach = false;
        grab.throwOnDetach = false;
        grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        grab.farAttachMode = InteractableFarAttachMode.Near;
        return grab;
    }

    // Nested interactables would otherwise both claim the colliders of their children.
    static void UseOnlyColliders(XRBaseInteractable interactable, Collider collider)
    {
        var so = new SerializedObject(interactable);
        var list = so.FindProperty("m_Colliders");
        list.ClearArray();
        list.InsertArrayElementAtIndex(0);
        list.GetArrayElementAtIndex(0).objectReferenceValue = collider;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// The extinguisher mesh without its baked-in hose: the black rubber triangles on the outlet
    /// side between the base ring and the valve head. The small metal hose clip stays.
    /// </summary>
    static UnityEngine.Mesh BodyMeshWithoutHose()
    {
        const string folder = "Assets/FireHose/Meshes";
        string path = folder + "/FireExtinguisher_Body.asset";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/FireHose", "Meshes");

        var importer = (ModelImporter)AssetImporter.GetAtPath(ExtinguisherModel);
        if (!importer.isReadable)
        {
            importer.isReadable = true;
            importer.SaveAndReimport();
        }
        UnityEngine.Mesh original = null;
        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(ExtinguisherModel))
            if (asset is UnityEngine.Mesh m) original = m;

        var mesh = Object.Instantiate(original);
        mesh.name = "FireExtinguisher_Body";
        var v = mesh.vertices;
        var kept = new System.Collections.Generic.List<int>();
        var rubberTris = mesh.GetTriangles(0);
        for (int t = 0; t < rubberTris.Length; t += 3)
        {
            var c = (v[rubberTris[t]] + v[rubberTris[t + 1]] + v[rubberTris[t + 2]]) / 3f;
            bool isHose = c.z < -0.045f && c.y > 0.05f && c.y < 0.53f;
            if (!isHose) kept.AddRange(new[] { rubberTris[t], rubberTris[t + 1], rubberTris[t + 2] });
        }
        mesh.SetTriangles(kept, 0);

        if (AssetDatabase.LoadAssetAtPath<UnityEngine.Mesh>(path) != null) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static ParticleSystem CreateWaterStream(Transform parent, Vector3 localPosition)
    {
        var ps = NewParticleSystem("WaterStream", parent, localPosition);
        var main = ps.main;
        main.startLifetime = 1.4f;
        main.startSpeed = 13f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
        main.startColor = new Color(0.78f, 0.9f, 1f, 0.75f);
        main.gravityModifier = 0.55f;
        main.maxParticles = 4000;

        var emission = ps.emission;
        emission.rateOverTime = 900f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 2.5f;
        shape.radius = 0.012f;

        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 3.5f));

        FadeOut(ps);
        Collide(ps, dampen: 0.7f, lifetimeLoss: 0.6f);
        Render(ps, MakeParticleMaterial("M_WaterSpray", new Color(0.8f, 0.92f, 1f, 0.8f)));
        // Stretch each drop along its velocity so the stream reads as a solid jet, not dots.
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.03f;
        renderer.lengthScale = 1.5f;
        LadderAndFireSetup.AddSprayReach(ps, power: 1f, startRadius: 0.12f, spread: 0.05f);
        return ps;
    }

    static ParticleSystem CreatePowderSpray(Transform parent, Vector3 localPosition)
    {
        var ps = NewParticleSystem("PowderSpray", parent, localPosition);
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 7.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
        main.startColor = new Color(1f, 1f, 1f, 0.45f);
        main.gravityModifier = 0.05f;
        main.maxParticles = 2500;

        var emission = ps.emission;
        emission.rateOverTime = 380f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 11f;
        shape.radius = 0.015f;

        // The powder billows out into a cloud and slows down quickly.
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 7f));
        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.drag = 2.2f;

        FadeOut(ps);
        Collide(ps, dampen: 0.85f, lifetimeLoss: 0.1f);
        Render(ps, MakeParticleMaterial("M_PowderSpray", new Color(1f, 1f, 1f, 0.7f)));
        LadderAndFireSetup.AddSprayReach(ps, power: 1.6f, startRadius: 0.15f, spread: 0.25f);
        return ps;
    }

    static ParticleSystem NewParticleSystem(string name, Transform parent, Vector3 localPosition)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.duration = 1f;
        // Emission is switched on by the nozzle or extinguisher script.
        var emission = ps.emission;
        emission.enabled = false;
        return ps;
    }

    static void FadeOut(ParticleSystem ps)
    {
        var color = ps.colorOverLifetime;
        color.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
        color.color = gradient;
    }

    static void Collide(ParticleSystem ps, float dampen, float lifetimeLoss)
    {
        var collision = ps.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.dampen = dampen;
        collision.bounce = 0.05f;
        collision.lifetimeLoss = lifetimeLoss;
        collision.radiusScale = 0.5f;
        collision.quality = ParticleSystemCollisionQuality.Medium;
        // Not the "Ignore Raycast" layer, which holds helper colliders.
        collision.collidesWith = ~(1 << 2);
    }

    static void Render(ParticleSystem ps, Material material)
    {
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    static Material MakeParticleMaterial(string name, Color tint)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;
        EnsureFolder();
        var template = AssetDatabase.LoadAssetAtPath<Material>(UrpParticleMaterial);
        var material = template != null ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
        material.name = name;
        material.SetColor("_BaseColor", tint);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static Material MakeLitMaterial(string name, Color color, bool emissive)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;
        EnsureFolder();
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", 0.4f);
        if (emissive)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * 2f);
        }
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 localPosition, Vector3 localScale, Material material)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>()); // the valve root carries one collider
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localScale = localScale;
        go.GetComponent<Renderer>().sharedMaterial = material;
        return go;
    }

    static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder)) AssetDatabase.CreateFolder("Assets/FireHose", "Materials");
    }
}
