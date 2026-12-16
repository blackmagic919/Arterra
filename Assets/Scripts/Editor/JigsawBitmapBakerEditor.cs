using Arterra.Configuration;
using Arterra.Data.Structure;
using Arterra.Data.Structure.Jigsaw;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(JigsawBitmapBaker))]
public sealed class JigsawBitmapBakerEditor : Editor {
    public override void OnInspectorGUI() {
        DrawDefaultInspector();
        JigsawSystem system = ((JigsawBitmapBaker)target).System;
        if (system == null)
            return;

        EditorGUILayout.LabelField("Baked bitmap",
            system.BakedReachabilityBytes > 0
                ? $"{system.BakedReachabilityBytes:N0} bytes (radius {system.BakedReachabilityRadius})"
                : "None");
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode)) {
            if (GUILayout.Button("Bake Reachability Bitmap"))
                Bake(system);
        }
    }

    private static void Bake(JigsawSystem system) {
        Config config = Resources.Load<Config>("Config");
        Generation generation = config.Generation.Structures.value;
        Catalogue<StructureData> structures = generation.StructureDictionary;
        structures.Construct();

        Undo.RecordObject(system, "Bake Jigsaw Reachability Bitmap");
        StructSystem.BakeReachability(system, structures, generation.StructureSystemSettings.value.MaxConnectionDist);
        EditorUtility.SetDirty(system);
        AssetDatabase.SaveAssetIfDirty(system);
        Debug.Log($"Baked {system.BakedReachabilityBytes:N0} bytes for {system.name}.", system);
    }
}
