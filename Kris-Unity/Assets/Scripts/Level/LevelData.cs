using System;
using System.Linq;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// One level. Content is in the PackingBoard text format (see Kris.Packing.PackingBoard): layers bottom first,
/// separated by "---" lines, plus an optional "@A=eggs B=milk" product type line.
/// Edit it with the level editor (Kris > Level Editor, or "Open in Level Editor" on the asset).
/// </summary>
[CreateAssetMenu(fileName = "LevelData", menuName = "Kris/LevelData")]
public class LevelData : ScriptableObject
{
    [Tooltip("Name shown in the game.")]
    public string Title;
    [TextArea(2, 4)]
    [Tooltip("Hint shown in the game.")]
    public string Hint;

    /// <summary>Width (x), rows (y) and layers (z) of Content.</summary>
    [HideInInspector]
    public Vector3Int Size;
    [TextArea(minLines: 8, maxLines: 30)]
    public string Content;

    public string DisplayName => string.IsNullOrWhiteSpace(Title) ? name : Title;

    public void RecalculateSize()
    {
        string[] lines = (Content ?? string.Empty).Replace("\r", string.Empty).Split('\n');
        int width = 0, rows = 0, maxRows = 0, layers = 1;
        foreach (string line in lines)
        {
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("@")) continue;
            if (trimmed.StartsWith("---")) { layers++; maxRows = Math.Max(maxRows, rows); rows = 0; continue; }
            if (line.Trim().Length == 0) continue;
            rows++;
            width = Math.Max(width, line.Length);
        }
        Size = new Vector3Int(width, Math.Max(maxRows, rows), layers);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        RecalculateSize();
    }
#endif
}


#if UNITY_EDITOR
[CustomEditor(typeof(LevelData))]
public class LevelDataEditor : Editor 
{
    SerializedProperty SizeProperty;
    

    public override void OnInspectorGUI()
    {
        if (GUILayout.Button("Open in Level Editor", GUILayout.Height(28)))
            EditorApplication.ExecuteMenuItem("Kris/Level Editor");
        SizeProperty = serializedObject.FindProperty("Size");
        GUI.enabled = false;
        EditorGUILayout.PropertyField(SizeProperty);
        GUI.enabled = true;
        base.OnInspectorGUI();
    }
}
#endif
