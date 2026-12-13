using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// One-click setup: parks a fire truck in front of the house with its side shutters open,
/// and hangs a grabbable nozzle on it with a hose running back to the truck.
/// Menu: Tools > Junior Firefighter > Place Fire Truck With Hose.
/// </summary>
public static class FireTruckSetup
{
    const string PackRoot = "Assets/Scenes/Jucho/FirefightersPack/Models/";
    const string TruckName = "FireTruck1";
    const string HoseMaterialPath = "Assets/FireHose/M_FireHose.mat";

    // The long side of the house with the kitchen and living-room windows faces +Z.
    static readonly Vector3 ParkingSpot = new Vector3(-1.5f, 0f, 11.5f);
    // Top of the OutsideGround plane, kept just below the house's lowest floor (-0.045).
    const float GroundY = -0.06f;

    [MenuItem("Tools/Junior Firefighter/Place Fire Truck With Hose")]
    public static void PlaceTruck()
    {
        var existing = GameObject.Find(TruckName + "_Scene");
        if (existing != null && !EditorUtility.DisplayDialog("Fire truck",
                "A fire truck is already in the scene. Replace it?", "Replace", "Cancel"))
            return;
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PackRoot + "Prefabs/Vehicles/" + TruckName + ".prefab");
        var truck = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        Undo.RegisterCreatedObjectUndo(truck, "Place fire truck");
        truck.name = TruckName + "_Scene";

        // Open the shutters before measuring, so the open compartments count.
        var shutters = truck.AddComponent<FireTruckShutters>();
        var clip = AssetDatabase.LoadAllAssetsAtPath(PackRoot + "Exports/Vehicles/" + TruckName + ".fbx")
            .OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
        var so = new SerializedObject(shutters);
        so.FindProperty("shutterClip").objectReferenceValue = clip;
        so.ApplyModifiedPropertiesWithoutUndo();
        shutters.OpenAmount = 1f;

        // Turn the truck so it runs along the house, side on, then park it on the ground.
        var bounds = WorldBounds(truck);
        if (bounds.size.z > bounds.size.x) truck.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
        bounds = WorldBounds(truck);
        truck.transform.position += new Vector3(ParkingSpot.x - bounds.center.x, GroundY - bounds.min.y, ParkingSpot.z - bounds.center.z);
        bounds = WorldBounds(truck);

        foreach (var filter in truck.GetComponentsInChildren<MeshFilter>())
            if (filter.GetComponent<Collider>() == null)
                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;

        BuildHose(truck);
        FireEquipmentSetup.AddWaterSystem(truck);

        // Left unsaved on purpose, so it never saves other unsaved edits in the scene by surprise.
        EditorSceneManager.MarkSceneDirty(truck.scene);
        Selection.activeGameObject = truck;
        SceneView.lastActiveSceneView?.FrameSelected();
        Debug.Log($"Placed {TruckName} at {truck.transform.position} with shutter clip '{(clip ? clip.name : "none")}'. " +
                  "Move its FireHose/ReelExit and FireHose/DockPoint onto the hose reel if they are off.");
    }

    // FireTruck1's hose reel sits on the top shelf of its rear compartment. Measured in the
    // truck's own space, on its local +X side (the side that faces the house once parked).
    static readonly Vector3 ReelExitLocal = new Vector3(1.025f, 2.25f, -2.547f);
    static readonly Vector3 DockLocal = new Vector3(1.245f, 1.28f, -2.547f);

    static void BuildHose(GameObject truck)
    {
        var root = new GameObject("FireHose");
        root.transform.SetParent(truck.transform, false);

        var reelExit = new GameObject("ReelExit").transform;
        reelExit.SetParent(root.transform, false);
        reelExit.localPosition = ReelExitLocal;

        // The nozzle hangs just outside the compartment, pointing down, at hand height.
        var dock = new GameObject("DockPoint").transform;
        dock.SetParent(root.transform, false);
        dock.localPosition = DockLocal;
        dock.rotation = Quaternion.LookRotation(Vector3.down, truck.transform.right);

        var nozzle = BuildNozzle(root.transform, dock, out var hoseEnd);

        var hose = root.AddComponent<FireHose>();
        var so = new SerializedObject(hose);
        so.FindProperty("reelExit").objectReferenceValue = reelExit;
        so.FindProperty("nozzle").objectReferenceValue = nozzle;
        so.FindProperty("nozzleHoseEnd").objectReferenceValue = hoseEnd;
        so.FindProperty("dockPoint").objectReferenceValue = dock;
        so.FindProperty("hoseMaterial").objectReferenceValue = HoseMaterial();
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static XRGrabInteractable BuildNozzle(Transform parent, Transform dock, out Transform hoseEnd)
    {
        var nozzle = new GameObject("Nozzle");
        nozzle.transform.SetParent(parent, false);
        nozzle.transform.SetPositionAndRotation(dock.position, dock.rotation);

        var modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PackRoot + "Prefabs/Equipment/Nozzle.prefab");
        var model = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab, nozzle.transform);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;

        // Scale the model to a hand-held nozzle about 40 cm long.
        var b = LocalBounds(nozzle.transform, model);
        float longest = Mathf.Max(b.size.x, b.size.y, b.size.z);
        if (longest > 0.0001f) model.transform.localScale *= 0.4f / longest;
        // Turn the model so it lies along the nozzle's Z axis with the spray tip (its wide end)
        // at +Z. The grip points +Z forward, and the hook points it down, coupling on top.
        b = LocalBounds(nozzle.transform, model);
        var longAxis = b.size.x >= b.size.y && b.size.x >= b.size.z ? Vector3.right
                     : b.size.y >= b.size.z ? Vector3.up : Vector3.forward;
        model.transform.localRotation = Quaternion.FromToRotation(longAxis, Vector3.forward) * model.transform.localRotation;
        b = LocalBounds(nozzle.transform, model);
        model.transform.localPosition -= b.center;
        b = LocalBounds(nozzle.transform, model);
        if (WiderEnd(nozzle.transform, model, b).z < 0f)
        {
            // Turned about Y so the handle bail stays on top.
            model.transform.localRotation = Quaternion.AngleAxis(180f, Vector3.up) * model.transform.localRotation;
            model.transform.localPosition = Quaternion.AngleAxis(180f, Vector3.up) * model.transform.localPosition;
            b = LocalBounds(nozzle.transform, model);
        }

        var box = nozzle.AddComponent<BoxCollider>();
        box.center = b.center;
        box.size = Vector3.Max(b.size, Vector3.one * 0.05f);

        var body = nozzle.AddComponent<Rigidbody>();
        body.mass = 2f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        // A fixed grip on the barrel, so the nozzle always sits in the hand pointing forward
        // (tip along the controller's forward, handle bail on top) however it was picked up.
        var grip = new GameObject("GripPoint").transform;
        grip.SetParent(nozzle.transform, false);
        grip.localPosition = new Vector3(0f, 0f, -0.06f);

        var grab = nozzle.AddComponent<XRGrabInteractable>();
        nozzle.AddComponent<KeepInHandInSimulator>();
        grab.attachTransform = grip;
        grab.useDynamicAttach = false;
        grab.throwOnDetach = false;
        grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        // Grabbed with the far ray, the nozzle still comes into the hand instead of floating out there.
        grab.farAttachMode = UnityEngine.XR.Interaction.Toolkit.Attachment.InteractableFarAttachMode.Near;

        // The hose couples onto the narrow back end of the nozzle.
        hoseEnd = new GameObject("HoseEnd").transform;
        hoseEnd.SetParent(nozzle.transform, false);
        hoseEnd.localPosition = new Vector3(b.center.x, b.center.y, b.min.z);
        return grab;
    }

    static Vector3 WiderEnd(Transform space, GameObject model, Bounds b)
    {
        int axis = b.size.x >= b.size.y && b.size.x >= b.size.z ? 0 : b.size.y >= b.size.z ? 1 : 2;
        float lowSpread = 0f, highSpread = 0f;
        foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
        {
            var toSpace = space.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (var v in filter.sharedMesh.vertices)
            {
                var p = toSpace.MultiplyPoint3x4(v);
                float along = (p[axis] - b.min[axis]) / Mathf.Max(b.size[axis], 1e-5f);
                var offAxis = p - b.center;
                offAxis[axis] = 0f;
                if (along < 0.15f) lowSpread = Mathf.Max(lowSpread, offAxis.magnitude);
                if (along > 0.85f) highSpread = Mathf.Max(highSpread, offAxis.magnitude);
            }
        }
        var end = b.center;
        end[axis] = highSpread > lowSpread ? b.max[axis] : b.min[axis];
        return end;
    }

    static Material HoseMaterial()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(HoseMaterialPath);
        if (material != null) return material;
        material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "M_FireHose" };
        material.SetColor("_BaseColor", new Color(0.72f, 0.12f, 0.08f));
        material.SetFloat("_Smoothness", 0.25f);
        AssetDatabase.CreateAsset(material, HoseMaterialPath);
        return material;
    }

    static Bounds WorldBounds(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>();
        var b = renderers[0].bounds;
        foreach (var r in renderers) b.Encapsulate(r.bounds);
        return b;
    }

    static Bounds LocalBounds(Transform space, GameObject model)
    {
        bool first = true;
        var b = new Bounds();
        foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
        {
            var toSpace = space.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            var m = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = m.center + Vector3.Scale(m.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = toSpace.MultiplyPoint3x4(corner);
                if (first) { b = new Bounds(p, Vector3.zero); first = false; }
                else b.Encapsulate(p);
            }
        }
        return b;
    }
}
