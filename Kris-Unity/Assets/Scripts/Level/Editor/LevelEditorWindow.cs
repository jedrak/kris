using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Kris.Packing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Kris > Level Editor. Left: the campaign (worlds and their levels): pick a level, add levels and worlds,
/// reorder them. Right: all layers of the selected level, stacked in one scroll view, to paint on.
/// Edits go into a working copy kept by this window (Ctrl+Z works); Save writes it into the LevelData asset,
/// Revert throws it away. Play runs the working copy, saved or not.
/// </summary>
public class LevelEditorWindow : EditorWindow
{
    private enum Tool { Void, Open, Bag, Block, Courier, Product }

    private const string GameScenePath = "Assets/Scenes/game.unity";
    private const string Letters = "ABCDEFGHIJKLMNOQRSUVWXYZ"; // no P (courier) and no T (t is the bag)

    private static readonly string[] s_ToolNames = { "Void", "Open", "Bag", "Block", "Courier", "Product" };
    private static readonly string[] s_ToolHelp =
    {
        "Void: outside the play volume (' ')",
        "Open space outside the bag ('.'). Over a product or the courier: moves it out of the bag.",
        "Space inside the bag ('t'). Over a product or the courier: puts it inside the bag.",
        "Immovable block / counter ('#')",
        "The courier ('p'). There is only one.",
        "A product cell. Touching cells with the same letter form one product.",
    };

    [SerializeField] private CampaignData m_Campaign;
    [SerializeField] private LevelData m_Level;
    [SerializeField] private Tool m_Tool = Tool.Product;
    [SerializeField] private char m_Letter = 'A';
    // The working copy. Serialized so it survives entering play mode and so Undo can restore it.
    [SerializeField] private string m_Draft;
    [SerializeField] private string m_DraftTitle;
    [SerializeField] private string m_DraftHint;
    [SerializeField] private bool m_Dirty;
    [SerializeField] private float m_CellSize = 28f;
    [SerializeField] private bool m_ShowBelow = true;

    private readonly List<char[,]> m_Layers = new List<char[,]>(); // [x, row], row 0 is the back row
    private readonly Dictionary<char, ProductType> m_Types = new Dictionary<char, ProductType>();
    private int m_Width, m_Rows;
    private int m_NewWidth, m_NewRows;
    private string m_Status = "";
    private bool m_StatusOk;
    private Vector2 m_LeftScroll, m_GridScroll;
    private readonly HashSet<WorldData> m_Folded = new HashSet<WorldData>();
    private int m_StrokeLayer = -1; // layer the current mouse stroke paints on

    [MenuItem("Kris/Level Editor")]
    public static void Open()
    {
        var window = GetWindow<LevelEditorWindow>("Level Editor");
        window.minSize = new Vector2(760, 420);
        if (Selection.activeObject is LevelData level) window.SetLevel(level);
    }

    private void OnEnable()
    {
        Undo.undoRedoPerformed += OnUndoRedo;
        if (m_Campaign == null) m_Campaign = FindFirst<CampaignData>();
        if (m_Level != null && m_Draft == null) LoadFromAsset();
        else Rebuild();
    }

    private void OnDisable() => Undo.undoRedoPerformed -= OnUndoRedo;

    private void OnUndoRedo()
    {
        Rebuild();
        Repaint();
    }

    private void OnFocus()
    {
        // Pick up changes made elsewhere (e.g. in the Inspector) while there's nothing unsaved here.
        if (!m_Dirty && m_Level != null && (m_Level.Content != m_Draft || m_Level.Title != m_DraftTitle || m_Level.Hint != m_DraftHint))
            LoadFromAsset();
    }

    private void OnSelectionChange()
    {
        // Don't jump away from unsaved work just because something else got selected.
        if (!m_Dirty && Selection.activeObject is LevelData level && level != m_Level) { SetLevel(level); Repaint(); }
    }

    private void Update()
    {
        titleContent.text = m_Dirty ? "Level Editor*" : "Level Editor";
        hasUnsavedChanges = m_Dirty;
    }

    /// <summary>Called by Unity when the window is closed with unsaved changes and the user picks Save.</summary>
    public override void SaveChanges()
    {
        Save();
        base.SaveChanges();
    }

    private static T FindFirst<T>() where T : UnityEngine.Object
    {
        string[] guids = AssetDatabase.FindAssets("t:" + typeof(T).Name);
        return guids.Length == 0 ? null : AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guids[0]));
    }

    private void SetLevel(LevelData level)
    {
        if (level == m_Level) return;
        if (m_Dirty)
        {
            int choice = EditorUtility.DisplayDialogComplex("Unsaved level",
                $"\"{m_Level.name}\" has unsaved changes.", "Save", "Cancel", "Discard");
            if (choice == 1) return;
            if (choice == 0) Save();
        }
        m_Level = level;
        LoadFromAsset();
    }

    // ------------------------------------------------------------------ working copy <-> asset

    private void LoadFromAsset()
    {
        m_Draft = m_Level != null ? m_Level.Content ?? string.Empty : null;
        m_DraftTitle = m_Level != null ? m_Level.Title : null;
        m_DraftHint = m_Level != null ? m_Level.Hint : null;
        m_Dirty = false;
        Rebuild();
    }

    private void Save()
    {
        if (m_Level == null || !m_Dirty) return;
        Undo.RecordObject(m_Level, "Save level");
        m_Level.Content = m_Draft;
        m_Level.Title = m_DraftTitle;
        m_Level.Hint = m_DraftHint;
        m_Level.RecalculateSize();
        EditorUtility.SetDirty(m_Level);
        AssetDatabase.SaveAssets();
        m_Dirty = false;
    }

    private void Revert()
    {
        Undo.RecordObject(this, "Revert level");
        LoadFromAsset();
    }

    // ------------------------------------------------------------------ text <-> grid

    /// <summary>Rebuilds the grids from the working copy text.</summary>
    private void Rebuild()
    {
        m_Layers.Clear();
        m_Types.Clear();
        m_Width = m_Rows = 0;
        if (m_Level == null || m_Draft == null) return;

        var layers = new List<List<string>> { new List<string>() };
        foreach (string raw in m_Draft.Replace("\r", string.Empty).Split('\n'))
        {
            string trimmed = raw.TrimStart();
            if (trimmed.StartsWith("@"))
            {
                foreach (string token in trimmed.Substring(1).Split(new[] { ' ', ',', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] parts = token.Split('=');
                    if (parts.Length == 2 && parts[0].Length == 1 && ProductTypes.TryParse(parts[1], out ProductType type))
                        m_Types[char.ToUpperInvariant(parts[0][0])] = type;
                }
            }
            else if (trimmed.StartsWith("---")) layers.Add(new List<string>());
            else if (raw.Trim().Length > 0) layers[layers.Count - 1].Add(raw);
        }
        layers.RemoveAll(l => l.Count == 0);
        if (layers.Count == 0) layers.Add(new List<string> { "....", ".p..", "....", ".tt.", "...." });

        m_Width = Math.Max(1, layers.Max(l => l.Max(line => line.Length)));
        m_Rows = Math.Max(1, layers.Max(l => l.Count));
        foreach (List<string> layer in layers)
        {
            var grid = new char[m_Width, m_Rows];
            for (int row = 0; row < m_Rows; row++)
            for (int x = 0; x < m_Width; x++)
                grid[x, row] = row < layer.Count && x < layer[row].Length ? layer[row][x] : ' ';
            m_Layers.Add(grid);
        }
        m_NewWidth = m_Width;
        m_NewRows = m_Rows;
        Validate();
    }

    private string Serialize()
    {
        var sb = new StringBuilder();
        var used = new SortedSet<char>();
        foreach (char[,] layer in m_Layers)
            foreach (char c in layer)
                if (ProductLetter(c) != '\0') used.Add(ProductLetter(c));
        if (used.Count > 0)
            sb.Append('@').Append(string.Join(" ", used.Select(l => $"{l}={TypeOf(l).ToString().ToLowerInvariant()}"))).Append('\n');
        for (int i = 0; i < m_Layers.Count; i++)
        {
            if (i > 0) sb.Append("---\n");
            for (int row = 0; row < m_Rows; row++)
            {
                var line = new StringBuilder();
                for (int x = 0; x < m_Width; x++) line.Append(m_Layers[i][x, row]);
                string text = line.ToString().TrimEnd();
                sb.Append(text).Append('\n');
            }
        }
        return sb.ToString();
    }

    /// <summary>Writes the grids into the working copy (not the asset).</summary>
    private void Commit(string undoName)
    {
        if (m_Level == null) return;
        Undo.RecordObject(this, undoName);
        m_Draft = Serialize();
        m_Dirty = true;
        Validate();
    }

    private void Validate()
    {
        // The text format skips blank lines, so a row with nothing but void would vanish and shift the rows below it.
        for (int i = 0; i < m_Layers.Count; i++)
        for (int row = 0; row < m_Rows; row++)
        {
            bool empty = true;
            for (int x = 0; x < m_Width && empty; x++) empty = m_Layers[i][x, row] == ' ';
            if (!empty) continue;
            m_StatusOk = false;
            m_Status = $"Row {row + 1} of layer {i + 1} is all Void. Empty rows get dropped, which shifts the rows below: give it at least one non-void cell, or resize.";
            return;
        }
        try
        {
            PackingBoard board = PackingBoard.Parse(m_Draft);
            m_StatusOk = true;
            int bag = 0, product = 0;
            foreach (char[,] layer in m_Layers)
                foreach (char c in layer)
                {
                    if (InBag(c) && !IsCourier(c)) bag++;
                    if (ProductLetter(c) != '\0') product++;
                }
            m_Status = $"OK: {board.Width} x {board.Depth}, {board.Height} layers, {board.Products.Count} products ({product} cells), {bag} bag cells.";
        }
        catch (Exception e)
        {
            m_StatusOk = false;
            m_Status = e.Message;
        }
    }

    // ------------------------------------------------------------------ cell rules

    private static bool IsCourier(char c) => c == 'p' || c == 'P';
    private static char ProductLetter(char c) =>
        char.IsLetter(c) && !IsCourier(c) && c != 't' ? char.ToUpperInvariant(c) : '\0';
    private static bool HasItem(char c) => IsCourier(c) || ProductLetter(c) != '\0';
    private static bool InBag(char c) => c == 't' || c == 'P' || (ProductLetter(c) != '\0' && char.IsLower(c));
    private static char Ground(char c) => InBag(c) ? 't' : '.';

    private ProductType TypeOf(char letter) => m_Types.TryGetValue(letter, out ProductType t) ? t : ProductType.Flour;

    private static char WithItem(char cell, char item, bool bag)
    {
        if (IsCourier(item)) return bag ? 'P' : 'p';
        return bag ? char.ToLowerInvariant(item) : char.ToUpperInvariant(item);
    }

    /// <summary>Returns the new character for a cell painted with the current tool.</summary>
    private char Paint(char c)
    {
        switch (m_Tool)
        {
            case Tool.Void: return ' ';
            case Tool.Block: return '#';
            case Tool.Open: return HasItem(c) ? WithItem(c, IsCourier(c) ? 'p' : ProductLetter(c), false) : '.';
            case Tool.Bag: return HasItem(c) ? WithItem(c, IsCourier(c) ? 'p' : ProductLetter(c), true) : 't';
            case Tool.Courier: return WithItem(c, 'p', InBag(c));
            default: return WithItem(c, m_Letter, InBag(c));
        }
    }

    private void PaintCell(int layerIndex, int x, int row, bool erase)
    {
        char[,] layer = m_Layers[layerIndex];
        char before = layer[x, row];
        char after = erase ? (HasItem(before) ? Ground(before) : '.') : Paint(before);
        if (after == before) return;
        if (!erase && m_Tool == Tool.Courier)
        {
            // Only one courier: the old one leaves its ground behind.
            foreach (char[,] l in m_Layers)
                for (int r = 0; r < m_Rows; r++)
                for (int i = 0; i < m_Width; i++)
                    if (IsCourier(l[i, r])) l[i, r] = Ground(l[i, r]);
        }
        layer[x, row] = after;
        Commit("Paint level");
    }

    // ------------------------------------------------------------------ GUI

    private void OnGUI()
    {
        EditorGUILayout.BeginHorizontal();
        DrawCampaignPanel();
        EditorGUILayout.BeginVertical();
        if (m_Level == null)
            EditorGUILayout.HelpBox("Pick a level on the left, or select a LevelData asset in the Project window.", MessageType.Info);
        else
            DrawLevelPanel();
        EditorGUILayout.EndVertical();
        EditorGUILayout.EndHorizontal();
    }

    private void DrawCampaignPanel()
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(250));
        m_Campaign = (CampaignData)EditorGUILayout.ObjectField(m_Campaign, typeof(CampaignData), false);
        if (m_Campaign == null)
        {
            if (GUILayout.Button("Create campaign")) m_Campaign = CreateAsset<CampaignData>("Assets/Data/Levels", "Campaign");
            EditorGUILayout.EndVertical();
            return;
        }

        m_LeftScroll = EditorGUILayout.BeginScrollView(m_LeftScroll);
        for (int w = 0; w < m_Campaign.Worlds.Count; w++)
        {
            WorldData world = m_Campaign.Worlds[w];
            if (world == null) continue;
            EditorGUILayout.BeginHorizontal();
            bool open = !m_Folded.Contains(world);
            bool nowOpen = EditorGUILayout.Foldout(open, $"World {w + 1}: {world.DisplayName}", true, EditorStyles.foldoutHeader);
            if (nowOpen != open) { if (nowOpen) m_Folded.Remove(world); else m_Folded.Add(world); }
            if (GUILayout.Button("\u25B2", GUILayout.Width(22)) && w > 0) Swap(m_Campaign, m_Campaign.Worlds, w, w - 1);
            if (GUILayout.Button("\u25BC", GUILayout.Width(22)) && w < m_Campaign.Worlds.Count - 1) Swap(m_Campaign, m_Campaign.Worlds, w, w + 1);
            EditorGUILayout.EndHorizontal();
            if (!nowOpen) continue;

            EditorGUI.indentLevel++;
            EditorGUI.BeginChangeCheck();
            string title = EditorGUILayout.TextField("Title", world.Title);
            if (EditorGUI.EndChangeCheck()) { Undo.RecordObject(world, "Rename world"); world.Title = title; EditorUtility.SetDirty(world); }
            EditorGUI.indentLevel--;

            for (int i = 0; i < world.Levels.Count; i++)
            {
                LevelData level = world.Levels[i];
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(12);
                string label = level == null ? "(missing)" : $"{w + 1}-{i + 1}  {level.DisplayName}";
                var style = new GUIStyle(EditorStyles.miniButtonLeft) { alignment = TextAnchor.MiddleLeft, fontStyle = level == m_Level ? FontStyle.Bold : FontStyle.Normal };
                if (GUILayout.Button(label, style) && level != null) { SetLevel(level); Selection.activeObject = level; }
                if (GUILayout.Button("\u25B2", EditorStyles.miniButtonMid, GUILayout.Width(20)) && i > 0) Swap(world, world.Levels, i, i - 1);
                if (GUILayout.Button("\u25BC", EditorStyles.miniButtonMid, GUILayout.Width(20)) && i < world.Levels.Count - 1) Swap(world, world.Levels, i, i + 1);
                if (GUILayout.Button(new GUIContent("x", "Remove from this world (the asset is kept)"), EditorStyles.miniButtonRight, GUILayout.Width(20)))
                {
                    Undo.RecordObject(world, "Remove level from world");
                    world.Levels.RemoveAt(i);
                    EditorUtility.SetDirty(world);
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(12);
            if (GUILayout.Button("+ New level")) AddLevel(world);
            if (m_Level != null && !world.Levels.Contains(m_Level) && GUILayout.Button(new GUIContent("+ This level", "Add the level open on the right to this world")))
            {
                Undo.RecordObject(world, "Add level to world");
                world.Levels.Add(m_Level);
                EditorUtility.SetDirty(world);
            }
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(6);
        }
        if (GUILayout.Button("+ New world")) AddWorld();
        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();
    }

    private static void Swap<T>(UnityEngine.Object owner, List<T> list, int a, int b)
    {
        Undo.RecordObject(owner, "Reorder");
        (list[a], list[b]) = (list[b], list[a]);
        EditorUtility.SetDirty(owner);
    }

    private static T CreateAsset<T>(string folder, string name) where T : ScriptableObject
    {
        if (!AssetDatabase.IsValidFolder(folder))
        {
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }
        T asset = CreateInstance<T>();
        string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.asset");
        AssetDatabase.CreateAsset(asset, path);
        Undo.RegisterCreatedObjectUndo(asset, "Create " + typeof(T).Name);
        return asset;
    }

    private void AddWorld()
    {
        int number = m_Campaign.Worlds.Count + 1;
        string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(m_Campaign)).Replace('\\', '/') + $"/World{number}";
        WorldData world = CreateAsset<WorldData>(folder, $"World{number}");
        world.Title = $"World {number}";
        EditorUtility.SetDirty(world);
        Undo.RecordObject(m_Campaign, "Add world");
        m_Campaign.Worlds.Add(world);
        EditorUtility.SetDirty(m_Campaign);
        AssetDatabase.SaveAssets();
    }

    private void AddLevel(WorldData world)
    {
        int w = m_Campaign.Worlds.IndexOf(world) + 1;
        string folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(world)).Replace('\\', '/');
        LevelData level = CreateAsset<LevelData>(folder, $"{w}-{world.Levels.Count + 1}_NewLevel");
        level.Title = "New level";
        level.Hint = "";
        level.Content =
            "@A=flour\n" +
            ".........\n.p.......\n...AA....\n...AA....\n.........\n....tt...\n....tt...\n.........\n" +
            "---\n.........\n.........\n.........\n.........\n.........\n.........\n.........\n.........\n";
        level.RecalculateSize();
        EditorUtility.SetDirty(level);
        Undo.RecordObject(world, "Add level");
        world.Levels.Add(level);
        EditorUtility.SetDirty(world);
        AssetDatabase.SaveAssets();
        SetLevel(level);
        Selection.activeObject = level;
    }

    private void DrawLevelPanel()
    {
        // Header
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField(m_Level.name + (m_Dirty ? "  (unsaved)" : ""), EditorStyles.boldLabel);
        if (GUILayout.Button("Ping", GUILayout.Width(50))) EditorGUIUtility.PingObject(m_Level);
        GUI.enabled = m_Dirty;
        if (GUILayout.Button("Revert", GUILayout.Width(60))) Revert();
        if (GUILayout.Button("Save", GUILayout.Width(60))) Save();
        GUI.enabled = true;
        if (GUILayout.Button(new GUIContent("\u25B6 Play", "Plays the level as it is here, saved or not"), GUILayout.Width(70))) PlayLevel();
        EditorGUILayout.EndHorizontal();

        EditorGUI.BeginChangeCheck();
        string title = EditorGUILayout.TextField("Title", m_DraftTitle);
        string hint = EditorGUILayout.TextField("Hint", m_DraftHint);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(this, "Edit level");
            m_DraftTitle = title;
            m_DraftHint = hint;
            m_Dirty = true;
        }

        // Size
        EditorGUILayout.BeginHorizontal();
        m_NewWidth = Mathf.Clamp(EditorGUILayout.IntField("Width x rows", m_NewWidth), 1, 64);
        m_NewRows = Mathf.Clamp(EditorGUILayout.IntField(m_NewRows, GUILayout.Width(50)), 1, 64);
        GUI.enabled = m_NewWidth != m_Width || m_NewRows != m_Rows;
        if (GUILayout.Button("Resize", GUILayout.Width(60))) Resize(m_NewWidth, m_NewRows);
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();

        // Tools
        GUILayout.Space(4);
        m_Tool = (Tool)GUILayout.Toolbar((int)m_Tool, s_ToolNames);
        EditorGUILayout.LabelField(s_ToolHelp[(int)m_Tool] + "   Right click: remove product/courier, else open space.", EditorStyles.miniLabel);
        if (m_Tool == Tool.Product) DrawProductPalette();

        // All layers, top layer first, so the list reads like the stack seen from the side.
        EditorGUILayout.BeginHorizontal();
        m_CellSize = EditorGUILayout.Slider("Zoom", m_CellSize, 14f, 48f);
        m_ShowBelow = GUILayout.Toggle(m_ShowBelow, new GUIContent("Show layer below", "Faint letters show what's in the layer underneath"), GUILayout.Width(130));
        EditorGUILayout.EndHorizontal();
        if (Event.current.rawType == EventType.MouseUp) m_StrokeLayer = -1;
        m_GridScroll = EditorGUILayout.BeginScrollView(m_GridScroll, GUILayout.ExpandHeight(true));
        if (GUILayout.Button(new GUIContent("+ Air on top", "Adds an empty layer above the top one, so the courier can lift products"), GUILayout.Width(110)))
            { AddLayer(m_Layers.Count, false); GUIUtility.ExitGUI(); }
        for (int i = m_Layers.Count - 1; i >= 0 && i < m_Layers.Count; i--)
        {
            GUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            string name = $"Layer {i + 1}" + (i == 0 ? " (floor)" : i == m_Layers.Count - 1 ? " (top)" : "");
            GUILayout.Label(name, EditorStyles.boldLabel, GUILayout.Width(110));
            if (GUILayout.Button(new GUIContent("Air above", "Inserts an empty layer right above this one"), EditorStyles.miniButtonLeft, GUILayout.Width(70)))
                { AddLayer(i + 1, false); GUIUtility.ExitGUI(); }
            if (GUILayout.Button(new GUIContent("Duplicate", "Inserts a copy of this layer's ground and blocks right above it (no products)"), EditorStyles.miniButtonMid, GUILayout.Width(70)))
                { AddLayer(i + 1, true); GUIUtility.ExitGUI(); }
            GUI.enabled = m_Layers.Count > 1;
            if (GUILayout.Button("Delete", EditorStyles.miniButtonRight, GUILayout.Width(55)))
                { DeleteLayer(i); GUIUtility.ExitGUI(); }
            GUI.enabled = true;
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            Rect area = GUILayoutUtility.GetRect(m_Width * m_CellSize + 20, m_Rows * m_CellSize + 4, GUILayout.ExpandWidth(false));
            DrawGrid(i, new Rect(area.x + 10, area.y + 2, m_Width * m_CellSize, m_Rows * m_CellSize));
        }
        GUILayout.Space(10);
        EditorGUILayout.EndScrollView();

        EditorGUILayout.HelpBox(m_Status, m_StatusOk ? MessageType.Info : MessageType.Error);
        EditorGUILayout.LabelField("Top row is the back of the level (far from the camera).", EditorStyles.miniLabel);
    }

    private void DrawProductPalette()
    {
        var used = new HashSet<char>();
        foreach (char[,] layer in m_Layers)
            foreach (char c in layer)
                if (ProductLetter(c) != '\0') used.Add(ProductLetter(c));

        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PrefixLabel("Product");
        if (GUILayout.Button(new GUIContent("New", "Pick the first letter not used yet"), GUILayout.Width(44)))
        {
            char free = Letters.FirstOrDefault(l => !used.Contains(l));
            if (free != '\0') m_Letter = free;
        }
        foreach (char l in Letters)
        {
            if (!used.Contains(l) && l != m_Letter) continue;
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = TypeColor(TypeOf(l));
            var style = new GUIStyle(EditorStyles.miniButton) { fontStyle = l == m_Letter ? FontStyle.Bold : FontStyle.Normal };
            if (GUILayout.Toggle(l == m_Letter, l.ToString(), style, GUILayout.Width(26))) m_Letter = l;
            GUI.backgroundColor = old;
        }
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();

        EditorGUI.BeginChangeCheck();
        ProductType type = (ProductType)EditorGUILayout.EnumPopup($"Type of {m_Letter}", TypeOf(m_Letter));
        if (EditorGUI.EndChangeCheck())
        {
            m_Types[m_Letter] = type;
            if (used.Contains(m_Letter)) Commit("Change product type");
        }
    }

    private void DrawGrid(int layerIndex, Rect rect)
    {
        char[,] layer = m_Layers[layerIndex];
        char[,] below = layerIndex > 0 ? m_Layers[layerIndex - 1] : null;
        var label = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(m_CellSize * 0.45f) };
        var ghost = new GUIStyle(label) { normal = { textColor = new Color(1f, 1f, 1f, 0.35f) } };

        Event e = Event.current;
        for (int row = 0; row < m_Rows; row++)
        for (int x = 0; x < m_Width; x++)
        {
            var cell = new Rect(rect.x + x * m_CellSize, rect.y + row * m_CellSize, m_CellSize - 1, m_CellSize - 1);
            char c = layer[x, row];
            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(cell, CellColor(c));
                if (HasItem(c) && InBag(c)) // a thin bag frame around items in the bag
                {
                    Color bag = CellColor('t');
                    EditorGUI.DrawRect(new Rect(cell.x, cell.y, cell.width, 2), bag);
                    EditorGUI.DrawRect(new Rect(cell.x, cell.yMax - 2, cell.width, 2), bag);
                    EditorGUI.DrawRect(new Rect(cell.x, cell.y, 2, cell.height), bag);
                    EditorGUI.DrawRect(new Rect(cell.xMax - 2, cell.y, 2, cell.height), bag);
                }
                if (HasItem(c)) GUI.Label(cell, char.ToUpperInvariant(c).ToString(), label);
                else if (m_ShowBelow && below != null && below[x, row] != ' ' && below[x, row] != '.')
                {
                    char b = below[x, row];
                    GUI.Label(cell, b == 't' ? "\u00B7" : char.ToUpperInvariant(b).ToString(), ghost);
                }
            }
        }

        bool down = e.type == EventType.MouseDown;
        bool drag = e.type == EventType.MouseDrag && m_StrokeLayer == layerIndex; // a stroke stays on its layer
        if ((down || drag) && rect.Contains(e.mousePosition) && (e.button == 0 || e.button == 1))
        {
            if (down)
            {
                Undo.IncrementCurrentGroup();
                m_StrokeLayer = layerIndex;
            }
            int x = Mathf.Clamp((int)((e.mousePosition.x - rect.x) / m_CellSize), 0, m_Width - 1);
            int row = Mathf.Clamp((int)((e.mousePosition.y - rect.y) / m_CellSize), 0, m_Rows - 1);
            PaintCell(layerIndex, x, row, e.button == 1);
            e.Use();
            Repaint();
        }
    }

    private Color CellColor(char c)
    {
        if (c == ' ') return new Color(0.1f, 0.1f, 0.1f);
        if (c == '.') return new Color(0.32f, 0.32f, 0.34f);
        if (c == 't') return new Color(0.30f, 0.52f, 0.75f);
        if (c == '#') return new Color(0.50f, 0.36f, 0.24f);
        if (IsCourier(c)) return new Color(0.20f, 0.75f, 0.35f);
        return TypeColor(TypeOf(ProductLetter(c)));
    }

    private static Color TypeColor(ProductType type)
    {
        switch (type)
        {
            case ProductType.Flour: return new Color(0.98f, 0.86f, 0.25f);
            case ProductType.Eggs: return new Color(0.92f, 0.82f, 0.66f);
            case ProductType.Milk: return new Color(0.95f, 0.95f, 0.95f);
            case ProductType.Tools: return new Color(0.60f, 0.60f, 0.64f);
            case ProductType.Spices: return new Color(0.96f, 0.45f, 0.08f);
            default: return new Color(0.15f, 0.15f, 0.17f);
        }
    }

    // ------------------------------------------------------------------ edits

    private void Resize(int width, int rows)
    {
        for (int i = 0; i < m_Layers.Count; i++)
        {
            var grid = new char[width, rows];
            for (int row = 0; row < rows; row++)
            for (int x = 0; x < width; x++)
                grid[x, row] = x < m_Width && row < m_Rows ? m_Layers[i][x, row] : '.';
            m_Layers[i] = grid;
        }
        m_Width = width;
        m_Rows = rows;
        Commit("Resize level");
    }

    private void AddLayer(int index, bool copy)
    {
        char[,] source = m_Layers[Mathf.Clamp(index - 1, 0, m_Layers.Count - 1)];
        var grid = new char[m_Width, m_Rows];
        for (int row = 0; row < m_Rows; row++)
        for (int x = 0; x < m_Width; x++)
        {
            char c = source[x, row];
            // A copy keeps the ground (and blocks) but not products or the courier; air is open space.
            grid[x, row] = c == ' ' ? ' ' : copy ? (HasItem(c) ? Ground(c) : c) : '.';
        }
        m_Layers.Insert(index, grid);
        Commit("Add layer");
    }

    private void DeleteLayer(int index)
    {
        m_Layers.RemoveAt(index);
        Commit("Delete layer");
    }

    /// <summary>Plays the working copy in the game scene. Nothing is saved to the asset.</summary>
    private void PlayLevel()
    {
        SessionState.SetString(PackingPocController.PlayLevelKey, AssetDatabase.GetAssetPath(m_Level));
        SessionState.SetString(PackingPocController.PlayLevelTextKey, m_Draft ?? string.Empty);
        SessionState.SetString(PackingPocController.PlayLevelTitleKey, string.IsNullOrWhiteSpace(m_DraftTitle) ? m_Level.name : m_DraftTitle);
        SessionState.SetString(PackingPocController.PlayLevelHintKey, m_DraftHint ?? string.Empty);
        if (EditorApplication.isPlaying)
        {
            // Restart: leave play mode first, then come back in with the new version.
            EditorApplication.playModeStateChanged += RestartPlay;
            EditorApplication.isPlaying = false;
            return;
        }
        EnterGameScene();
    }

    private static void RestartPlay(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.EnteredEditMode) return;
        EditorApplication.playModeStateChanged -= RestartPlay;
        EnterGameScene();
    }

    private static void EnterGameScene()
    {
        if (EditorSceneManager.GetActiveScene().path != GameScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(GameScenePath);
        }
        EditorApplication.EnterPlaymode();
    }
}
