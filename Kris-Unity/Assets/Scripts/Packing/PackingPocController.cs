using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Kris.Packing
{
    /// <summary>
    /// Proof of concept of the packing movement system: a 2.5D orthographic view of a cube-shaped bag,
    /// where a courier walks around and pushes tetris-shaped products into it, Sokoban style.
    ///
    /// Drop it on an empty GameObject in an empty scene and press Play. It builds everything it needs
    /// (camera, light, meshes) from code, so it has no prefab or scene dependencies.
    /// All game rules live in PackingBoard and StressTest; this class only draws the board and reads input.
    ///
    /// Enter runs the stress test: products break into single cells that fall with gravity, then the
    /// product types interact (see StressTest). A pass loads the next level; after a fail, Esc, Z or
    /// Backspace go back to packing as it was before the test.
    ///
    /// Levels come from a CampaignData asset (Assets/Data/Levels/Campaign.asset): a list of worlds, each a
    /// list of LevelData assets, played in order. Finishing the last level of a world moves on to the next
    /// world. M opens the world map. Levels are made with the level editor (Kris > Level Editor).
    /// </summary>
    public class PackingPocController : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("All worlds and their levels. In the editor, the first CampaignData asset in the project is used when this is empty.")]
        [SerializeField] private CampaignData m_Campaign;
        [Tooltip("For testing: every level is open, and the game starts at Start World / Start Level instead of where the player left off. Progress is still saved.")]
        [SerializeField] private bool m_AllLevelsOpen = false;
        [Tooltip("World to start in, counted from 1. Only used when All Levels Open is on.")]
        [SerializeField, Min(1)] private int m_StartWorld = 1;
        [Tooltip("Level to start with inside the start world, counted from 1. Only used when All Levels Open is on.")]
        [SerializeField, Min(1)] private int m_StartLevel = 1;

        [Tooltip("Optional: your own level in the PackingBoard text format. When set, it's added as a \"Custom\" world at the end and loaded first.")]
        [TextArea(8, 30)]
        [SerializeField] private string m_CustomLevel = "";

        [Header("Rules (can also be toggled while playing)")]
        [SerializeField] private MoveRules m_Rules = new MoveRules();

        [Header("Feel")]
        [SerializeField] private float m_MoveSpeed = 10f; // cells per second
        [SerializeField] private float m_RepeatDelay = 0.22f;
        [SerializeField] private float m_RepeatInterval = 0.12f;
        [Tooltip("Seconds per level a cell falls in the stress test.")]
        [SerializeField] private float m_StressTickTime = 0.12f;
        [Tooltip("Seconds the stress test result stays up before the next level loads.")]
        [SerializeField] private float m_NextLevelDelay = 2.5f;

        [Header("Camera")]
        [SerializeField] private float m_CameraPitch = 35f;
        [SerializeField] private float m_CameraYawOffset = 30f;

        [Header("Colours")]
        [SerializeField] private Color m_OpenFloorColor = new Color(0.20f, 0.22f, 0.27f);
        [SerializeField] private Color m_BagFloorColor = new Color(0.85f, 0.55f, 0.20f);
        [SerializeField] private Color m_BagPackedColor = new Color(0.30f, 0.80f, 0.40f);
        [SerializeField] private Color m_BagFrameColor = new Color(1.00f, 0.75f, 0.35f);
        [SerializeField] private Color m_BlockColor = new Color(0.30f, 0.27f, 0.40f);
        [SerializeField] private Color m_CourierColor = new Color(0.95f, 0.95f, 0.98f);
        [SerializeField] private Color m_CourierAccentColor = new Color(0.15f, 0.75f, 0.95f);
        [SerializeField] private Color m_BackgroundColor = new Color(0.05f, 0.06f, 0.12f);

        [Header("Product type colours")]
        [SerializeField] private Color m_FlourColor = new Color(0.98f, 0.86f, 0.25f);
        [SerializeField] private Color m_EggsColor = new Color(0.92f, 0.82f, 0.66f);
        [SerializeField] private Color m_MilkColor = new Color(0.97f, 0.97f, 0.97f);
        [SerializeField] private Color m_ToolsColor = new Color(0.58f, 0.60f, 0.64f);
        [SerializeField] private Color m_SpicesColor = new Color(0.96f, 0.45f, 0.08f);
        [SerializeField] private Color m_ContainerColor = new Color(0.07f, 0.07f, 0.08f);
        [Tooltip("Products of the same type get slightly different shades, so neighbours can be told apart.")]
        [SerializeField, Range(0f, 0.3f)] private float m_ShadeVariation = 0.12f;
        [SerializeField] private Color m_WetColor = new Color(0.25f, 0.40f, 0.80f);
        [SerializeField] private Color m_SoggyFlourColor = new Color(0.45f, 0.38f, 0.28f);
        [SerializeField] private Color m_RuinedFlashColor = new Color(1.00f, 0.15f, 0.15f);

        private struct LevelEntry
        {
            public string Name;
            public string Hint;
            public string Text;
            public int World;   // index into m_Worlds
            public int Number;  // 1-based position inside its world
            public LevelData Source; // null for the Inspector's custom level
            public bool AlwaysOpen;  // custom and editor test levels skip the unlock order
        }

        private struct WorldEntry
        {
            public string Name;
            public string Description;
            public int First;   // index into m_Levels of its first level
            public int Count;
        }

        private class ProductView
        {
            public Transform Root;
            public Int3 Anchor;          // Cells[0] when the view was built
            public Vector3 Position;     // animated offset from the anchor
            public readonly List<CellView> Cells = new List<CellView>(); // same order as Product.Cells
        }

        private class CellView
        {
            public Transform Transform;
            public Renderer[] Renderers;
            public Color Color;
        }

        private enum Phase
        {
            Packing,
            /// <summary>Cells are falling.</summary>
            StressFalling,
            /// <summary>The result is on screen.</summary>
            StressResult,
        }

        private const float CellScale = 0.92f;

        private readonly List<LevelEntry> m_Levels = new List<LevelEntry>(); // all levels of all worlds, in play order
        private readonly List<WorldEntry> m_Worlds = new List<WorldEntry>();
        private bool m_ShowMap;
        private Vector2 m_MapScroll;
        private readonly List<ProductView> m_ProductViews = new List<ProductView>();
        private readonly Dictionary<Color, Material> m_Materials = new Dictionary<Color, Material>();
        private readonly List<Renderer> m_BagFloor = new List<Renderer>();
        private Material m_BagFloorMaterial;

        private PackingBoard m_Board;
        private int m_LevelIndex;
        private int m_CameraTurns;
        private string m_Error;
        private string m_Flash;
        private float m_FlashUntil;
        private bool m_ShowHelp = true;

        private Phase m_Phase = Phase.Packing;
        private StressTestResult m_Stress;
        private float m_StressStart;
        private float m_ResultTime;

        private Transform m_Root;
        private Transform m_Courier;
        private Vector3 m_CourierPosition;
        private Quaternion m_CourierRotation = Quaternion.identity;
        private Vector3 m_BumpDirection;
        private float m_BumpTime = -1f;
        private Camera m_Camera;
        private Material m_BaseMaterial;
        private bool m_CameraFitDirty = true;
        private float m_CurrentYaw;

        // key repeat
        private Key m_HeldKey = Key.None;
        private float m_NextRepeat;

        private static readonly Key[] s_MoveKeys =
        {
            Key.W, Key.A, Key.S, Key.D, Key.UpArrow, Key.LeftArrow, Key.DownArrow, Key.RightArrow,
        };

        // ------------------------------------------------------------------ lifecycle

        private void Start()
        {
#if UNITY_EDITOR
            if (m_Campaign == null)
            {
                string[] found = UnityEditor.AssetDatabase.FindAssets("t:CampaignData");
                if (found.Length > 0)
                    m_Campaign = UnityEditor.AssetDatabase.LoadAssetAtPath<CampaignData>(UnityEditor.AssetDatabase.GUIDToAssetPath(found[0]));
            }
#endif
            if (m_Campaign != null)
                foreach (WorldData w in m_Campaign.Worlds)
                    if (w != null) AddWorld(w.DisplayName, w.Description, w.Levels);

            int start = -1;
            if (!string.IsNullOrWhiteSpace(m_CustomLevel))
            {
                AddWorld("Custom", "Your level from the Inspector.", new List<LevelEntry>
                {
                    new LevelEntry { Name = "Custom level", Hint = "From the Inspector.", Text = m_CustomLevel, AlwaysOpen = true },
                });
                start = m_Levels.Count - 1;
            }
#if UNITY_EDITOR
            // "Play" in the level editor: start on the editor's working copy of that level (saved or not),
            // in its place in the campaign, or in an extra "Editor" world if it isn't in any world yet.
            string playPath = TakeSessionString(PlayLevelKey);
            string playText = TakeSessionString(PlayLevelTextKey);
            string playTitle = TakeSessionString(PlayLevelTitleKey);
            string playHint = TakeSessionString(PlayLevelHintKey);
            LevelData playLevel = string.IsNullOrEmpty(playPath) ? null : UnityEditor.AssetDatabase.LoadAssetAtPath<LevelData>(playPath);
            if (playLevel != null || !string.IsNullOrEmpty(playText))
            {
                var draft = new LevelEntry
                {
                    Name = string.IsNullOrEmpty(playTitle) ? playLevel != null ? playLevel.DisplayName : "Editor level" : playTitle,
                    Hint = playHint,
                    Text = string.IsNullOrEmpty(playText) && playLevel != null ? playLevel.Content : playText,
                    Source = playLevel,
                };
                start = playLevel != null ? m_Levels.FindIndex(l => l.Source == playLevel) : -1;
                if (start >= 0)
                {
                    draft.World = m_Levels[start].World;
                    draft.Number = m_Levels[start].Number;
                    m_Levels[start] = draft;
                }
                else
                {
                    draft.AlwaysOpen = true;
                    AddWorld("Editor", "Played from the level editor.", new List<LevelEntry> { draft });
                    start = m_Levels.Count - 1;
                }
            }
#endif
            if (m_Worlds.Count == 0)
            {
                m_Error = "No levels: assign a CampaignData asset with worlds and levels to Campaign.";
                Debug.LogError(m_Error);
                return;
            }
            if (start < 0 && m_AllLevelsOpen)
            {
                WorldEntry w = m_Worlds[Mathf.Clamp(m_StartWorld - 1, 0, m_Worlds.Count - 1)];
                start = w.First + Mathf.Clamp(m_StartLevel - 1, 0, w.Count - 1);
            }
            if (start < 0) start = FirstUnpassedLevel();

            SetupCamera();
            SetupLight();
            LoadLevel(start);
        }

        private void Update()
        {
            if (m_Board != null) m_Board.Rules = m_Rules; // so Inspector changes apply immediately
            HandleInput();
            if (m_Board != null)
            {
                if (m_Phase == Phase.Packing) Animate();
                else AnimateStressTest();
            }
            UpdateCamera();
        }

        // ------------------------------------------------------------------ worlds and levels

        /// <summary>Key the level editor uses to tell the game which level asset to start with.</summary>
        public const string PlayLevelKey = "Kris.Packing.PlayLevel";
        /// <summary>Keys for the level editor's unsaved version of that level (text, title, hint).</summary>
        public const string PlayLevelTextKey = "Kris.Packing.PlayLevel.Text";
        public const string PlayLevelTitleKey = "Kris.Packing.PlayLevel.Title";
        public const string PlayLevelHintKey = "Kris.Packing.PlayLevel.Hint";

#if UNITY_EDITOR
        private static string TakeSessionString(string key)
        {
            string value = UnityEditor.SessionState.GetString(key, string.Empty);
            UnityEditor.SessionState.EraseString(key);
            return value;
        }
#endif

        private void AddWorld(string name, string description, IList<LevelData> levels)
        {
            var entries = new List<LevelEntry>();
            foreach (LevelData l in levels)
                if (l != null) entries.Add(new LevelEntry { Name = l.DisplayName, Hint = l.Hint, Text = l.Content, Source = l });
            AddWorld(name, description, entries);
        }

        private void AddWorld(string name, string description, List<LevelEntry> levels)
        {
            if (levels.Count == 0) return;
            m_Worlds.Add(new WorldEntry { Name = name, Description = description, First = m_Levels.Count, Count = levels.Count });
            for (int i = 0; i < levels.Count; i++)
            {
                LevelEntry l = levels[i];
                l.World = m_Worlds.Count - 1;
                l.Number = i + 1;
                m_Levels.Add(l);
            }
        }

        /// <summary>Loads the first level of a world (wraps around), if it's open.</summary>
        private void LoadWorld(int world)
        {
            world = (world % m_Worlds.Count + m_Worlds.Count) % m_Worlds.Count;
            if (!TryLoadLevel(m_Worlds[world].First)) return;
            Flash($"World {world + 1}: {m_Worlds[world].Name}", 2f);
        }

        private bool IsWorldComplete(int world)
        {
            WorldEntry w = m_Worlds[world];
            for (int i = w.First; i < w.First + w.Count; i++)
                if (!IsPassed(i)) return false;
            return true;
        }

        // ------------------------------------------------------------------ unlocking (level by level, saved)

        private bool IsPassed(int index) => m_Levels[index].Source != null && LevelProgress.IsPassed(m_Levels[index].Source.name);

        /// <summary>Levels open one by one in play order (across worlds): a level is open once the one before it is passed.</summary>
        private bool IsUnlocked(int index)
        {
            if (m_AllLevelsOpen || index <= 0 || m_Levels[index].AlwaysOpen) return true;
            if (IsPassed(index)) return true;
            int previous = index - 1;
            return m_Levels[previous].AlwaysOpen || IsPassed(previous);
        }

        /// <summary>Where the player left off: the first level not passed yet (or the first level when all are).</summary>
        private int FirstUnpassedLevel()
        {
            for (int i = 0; i < m_Levels.Count; i++)
                if (!m_Levels[i].AlwaysOpen && !IsPassed(i)) return i;
            return 0;
        }

        /// <summary>Loads a level (index wraps around) unless it's still locked.</summary>
        private bool TryLoadLevel(int index)
        {
            index = (index % m_Levels.Count + m_Levels.Count) % m_Levels.Count;
            if (!IsUnlocked(index))
            {
                Flash($"Locked: pass {LevelLabel(index - 1)} first", 2f);
                return false;
            }
            LoadLevel(index);
            return true;
        }

        private string LevelLabel(int index)
        {
            LevelEntry l = m_Levels[index];
            return $"{l.World + 1}-{l.Number} {l.Name}";
        }

        private void LoadLevel(int index)
        {
            m_LevelIndex = (index % m_Levels.Count + m_Levels.Count) % m_Levels.Count;
            m_Error = null;
            m_Phase = Phase.Packing;
            m_Stress = null;
            try
            {
                m_Board = PackingBoard.Parse(m_Levels[m_LevelIndex].Text, m_Rules);
            }
            catch (System.Exception e)
            {
                m_Board = null;
                m_Error = $"Can't load \"{m_Levels[m_LevelIndex].Name}\": {e.Message}";
                Debug.LogError(m_Error);
            }
            BuildView();
        }

        private void BuildView()
        {
            if (m_Root != null) Destroy(m_Root.gameObject);
            m_ProductViews.Clear();
            m_BagFloor.Clear();
            if (m_BagFloorMaterial != null) Destroy(m_BagFloorMaterial);
            m_BagFloorMaterial = null;
            m_Root = new GameObject("Board").transform;
            m_Root.SetParent(transform, false);
            if (m_Board == null) return;

            // Ground, blocks
            var bagMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var bagMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int x = 0; x < m_Board.Width; x++)
            for (int z = 0; z < m_Board.Depth; z++)
            {
                Tile ground = m_Board.TileAt(new Int3(x, 0, z));
                if (ground != Tile.Void)
                {
                    bool bag = ground == Tile.Bag;
                    Renderer tile = CreateCube("Ground", m_Root,
                        new Vector3(x, -0.55f, z), new Vector3(0.96f, 0.1f, 0.96f),
                        bag ? m_BagFloorColor : m_OpenFloorColor);
                    if (bag)
                    {
                        if (m_BagFloorMaterial == null) m_BagFloorMaterial = new Material(tile.sharedMaterial);
                        tile.sharedMaterial = m_BagFloorMaterial;
                        m_BagFloor.Add(tile);
                    }
                }

                for (int y = 0; y < m_Board.Height; y++)
                {
                    var c = new Int3(x, y, z);
                    Tile t = m_Board.TileAt(c);
                    if (t == Tile.Block)
                        CreateCube("Block", m_Root, ToWorld(c), Vector3.one * 0.98f, m_BlockColor);
                    if (t == Tile.Bag)
                    {
                        bagMin = Vector3.Min(bagMin, ToWorld(c));
                        bagMax = Vector3.Max(bagMax, ToWorld(c));
                    }
                }
            }

            if (bagMin.x <= bagMax.x)
                CreateWireBox(bagMin - Vector3.one * 0.5f, bagMax + Vector3.one * 0.5f, m_BagFrameColor);

            // Products
            for (int i = 0; i < m_Board.Products.Count; i++)
            {
                Product p = m_Board.Products[i];
                var view = new ProductView
                {
                    Root = new GameObject($"Product {p.Symbol}").transform,
                    Anchor = p.Cells[0],
                };
                view.Root.SetParent(m_Root, false);
                Color color = ProductColor(p);
                foreach (Int3 c in p.Cells)
                    view.Cells.Add(p.Type == ProductType.Container
                        ? CreateCup(view.Root, ToWorld(c), color)
                        : CreateCellCube(view.Root, ToWorld(c), color));
                m_ProductViews.Add(view);
            }

            BuildCourier();
            m_CameraFitDirty = true;
        }

        /// <summary>A simple courier: a body with a backpack (the delivery bag) and a visor showing where it faces.</summary>
        private void BuildCourier()
        {
            m_Courier = new GameObject("Courier").transform;
            m_Courier.SetParent(m_Root, false);

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(m_Courier, false);
            body.transform.localPosition = new Vector3(0f, -0.08f, 0f);
            body.transform.localScale = new Vector3(0.55f, 0.42f, 0.55f);
            Renderer bodyRenderer = body.GetComponent<Renderer>();
            bodyRenderer.sharedMaterial = GetMaterial(bodyRenderer, m_CourierColor);

            CreateCube("Visor", m_Courier, new Vector3(0f, 0.12f, 0.24f), new Vector3(0.36f, 0.14f, 0.12f), m_CourierAccentColor);
            CreateCube("Backpack", m_Courier, new Vector3(0f, -0.02f, -0.3f), new Vector3(0.42f, 0.42f, 0.2f), m_BagFloorColor);

            m_CourierPosition = ToWorld(m_Board.Player);
            m_CourierRotation = FacingRotation(m_Board.Facing);
            m_Courier.localPosition = m_CourierPosition;
            m_Courier.localRotation = m_CourierRotation;
        }

        private Color TypeColor(ProductType type)
        {
            switch (type)
            {
                case ProductType.Eggs: return m_EggsColor;
                case ProductType.Milk: return m_MilkColor;
                case ProductType.Tools: return m_ToolsColor;
                case ProductType.Spices: return m_SpicesColor;
                case ProductType.Container: return m_ContainerColor;
                default: return m_FlourColor;
            }
        }

        /// <summary>The type's colour, a bit lighter or darker per product so touching products stay distinct.</summary>
        private Color ProductColor(Product p)
        {
            Color baseColor = TypeColor(p.Type);
            float shade = ((p.Id * 7) % 5 - 2) / 2f * m_ShadeVariation; // -v .. +v
            Color.RGBToHSV(baseColor, out float h, out float sat, out float v);
            if (v > 0.85f) return Color.HSVToRGB(h, sat, v - Mathf.Abs(shade)); // already very bright: only darken
            if (v < 0.15f) return Color.HSVToRGB(h, sat, v + Mathf.Abs(shade)); // very dark: only lighten
            return Color.HSVToRGB(h, sat, Mathf.Clamp01(v + shade));
        }

        private CellView CreateCellCube(Transform parent, Vector3 localPos, Color color)
        {
            Renderer r = CreateCube("Cell", parent, localPos, Vector3.one * CellScale, color);
            return new CellView { Transform = r.transform, Renderers = new[] { r }, Color = color };
        }

        /// <summary>A container cell looks like a cup: a floor and four walls, open at the top.</summary>
        private CellView CreateCup(Transform parent, Vector3 localPos, Color color)
        {
            var root = new GameObject("Cup").transform;
            root.SetParent(parent, false);
            root.localPosition = localPos;
            const float s = CellScale;
            const float wall = 0.09f;
            float h = s * 0.85f;
            float bottom = -s / 2f;
            var parts = new List<Renderer>
            {
                CreateCube("Floor", root, new Vector3(0f, bottom + wall / 2f, 0f), new Vector3(s * 0.8f, wall, s * 0.8f), color),
                CreateCube("Wall", root, new Vector3(-(s - wall) / 2f * 0.85f, bottom + h / 2f, 0f), new Vector3(wall, h, s * 0.85f), color),
                CreateCube("Wall", root, new Vector3((s - wall) / 2f * 0.85f, bottom + h / 2f, 0f), new Vector3(wall, h, s * 0.85f), color),
                CreateCube("Wall", root, new Vector3(0f, bottom + h / 2f, -(s - wall) / 2f * 0.85f), new Vector3(s * 0.85f, h, wall), color),
                CreateCube("Wall", root, new Vector3(0f, bottom + h / 2f, (s - wall) / 2f * 0.85f), new Vector3(s * 0.85f, h, wall), color),
            };
            return new CellView { Transform = root, Renderers = parts.ToArray(), Color = color };
        }

        private void CreateWireBox(Vector3 min, Vector3 max, Color color)
        {
            const float t = 0.05f;
            Vector3 size = max - min;
            Vector3 center = (min + max) * 0.5f;
            var parent = new GameObject("Bag frame").transform;
            parent.SetParent(m_Root, false);
            for (int a = -1; a <= 1; a += 2)
            for (int b = -1; b <= 1; b += 2)
            {
                // edges along X, Y and Z
                CreateCube("Edge", parent, center + new Vector3(0, a * size.y / 2, b * size.z / 2), new Vector3(size.x + t, t, t), color);
                CreateCube("Edge", parent, center + new Vector3(a * size.x / 2, 0, b * size.z / 2), new Vector3(t, size.y + t, t), color);
                CreateCube("Edge", parent, center + new Vector3(a * size.x / 2, b * size.y / 2, 0), new Vector3(t, t, size.z + t), color);
            }
        }

        private static Vector3 ToWorld(Int3 c) => new Vector3(c.X, c.Y, c.Z);

        private static Quaternion FacingRotation(Int3 facing) =>
            Quaternion.LookRotation(new Vector3(facing.X, 0f, facing.Z), Vector3.up);

        private Renderer CreateCube(string name, Transform parent, Vector3 localPos, Vector3 scale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = GetMaterial(r, color);
            return r;
        }

        private Material GetMaterial(Renderer template, Color color)
        {
            if (m_BaseMaterial == null) m_BaseMaterial = template.sharedMaterial;
            if (!m_Materials.TryGetValue(color, out Material m))
            {
                m = new Material(m_BaseMaterial) { color = color };
                m_Materials[color] = m;
            }
            return m;
        }

        // ------------------------------------------------------------------ input

        private void HandleInput()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null || m_Levels.Count == 0) return;

            if (kb.mKey.wasPressedThisFrame) m_ShowMap = !m_ShowMap;
            if (m_ShowMap)
            {
                // The map is a menu: only closing it works from the keyboard, levels are picked with the mouse.
                if (kb.escapeKey.wasPressedThisFrame) m_ShowMap = false;
                return;
            }
            if (kb.nKey.wasPressedThisFrame) TryLoadLevel(m_LevelIndex + 1);
            if (kb.bKey.wasPressedThisFrame) TryLoadLevel(m_LevelIndex - 1);
            if (kb.tabKey.wasPressedThisFrame)
            {
                bool back = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                LoadWorld(m_Levels[m_LevelIndex].World + (back ? -1 : 1));
            }
            if (m_Board == null) return;
            if (kb.hKey.wasPressedThisFrame) m_ShowHelp = !m_ShowHelp;
            if (kb.leftBracketKey.wasPressedThisFrame) m_CameraTurns--;
            if (kb.rightBracketKey.wasPressedThisFrame) m_CameraTurns++;

            // Stress test: no packing until it's over.
            if (m_Phase != Phase.Packing)
            {
                if (kb.rKey.wasPressedThisFrame) { LoadLevel(m_LevelIndex); Flash("Level reset"); }
                else if (m_Phase == Phase.StressResult && !m_Stress.Passed &&
                         (kb.escapeKey.wasPressedThisFrame || kb.zKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame))
                    EndStressTest();
                return;
            }
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                StartStressTest();
                return;
            }

            if (kb.zKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame)
                Flash(m_Board.Undo() ? "Undo" : "Nothing to undo");
            if (kb.rKey.wasPressedThisFrame) { m_Board.Reset(); Flash("Level reset"); }

            // Rules
            if (kb.cKey.wasPressedThisFrame)
            {
                m_Rules.ChainPush = !m_Rules.ChainPush;
                Flash("Chain push " + OnOff(m_Rules.ChainPush));
            }
            if (kb.gKey.wasPressedThisFrame)
            {
                m_Rules.Gravity = !m_Rules.Gravity;
                m_Board.Rules = m_Rules;
                if (m_Rules.Gravity) m_Board.ApplyGravity();
                Flash("Gravity " + OnOff(m_Rules.Gravity));
            }
            if (kb.vKey.wasPressedThisFrame)
            {
                m_Rules.CarryStack = !m_Rules.CarryStack;
                Flash("Carry stack " + OnOff(m_Rules.CarryStack));
            }
            if (kb.lKey.wasPressedThisFrame)
            {
                m_Rules.AllowLift = !m_Rules.AllowLift;
                Flash("Lifting " + OnOff(m_Rules.AllowLift));
            }
            if (kb.tKey.wasPressedThisFrame)
            {
                m_Rules.AllowClimb = !m_Rules.AllowClimb;
                Flash("Climbing " + OnOff(m_Rules.AllowClimb));
            }


            // Lift / put down
            if (kb.spaceKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame)
            {
                bool wasPacked = m_Board.AllPacked;
                bool holding = m_Board.Held >= 0;
                MoveReport report = m_Board.TryLiftOrPlace();
                if (!report.Success)
                {
                    m_BumpDirection = ToWorld(m_Board.Facing);
                    m_BumpTime = Time.time;
                    Flash(holding ? "No room to put it down there" : m_Rules.AllowLift ? "Nothing to lift (or something is on top / no room above)" : "Lifting is OFF");
                }
                else if (!wasPacked && m_Board.AllPacked)
                {
                    Flash("All products packed! Press Enter to run the stress test.", 4f);
                }
            }

            // Walking with key repeat
            foreach (Key key in s_MoveKeys)
            {
                if (kb[key].wasPressedThisFrame)
                {
                    m_HeldKey = key;
                    m_NextRepeat = Time.time + m_RepeatDelay;
                    Step(key);
                }
            }
            if (m_HeldKey != Key.None)
            {
                if (!kb[m_HeldKey].isPressed) m_HeldKey = Key.None;
                else if (Time.time >= m_NextRepeat)
                {
                    m_NextRepeat = Time.time + m_RepeatInterval;
                    Step(m_HeldKey);
                }
            }
        }

        private void Step(Key key)
        {
            bool wasPacked = m_Board.AllPacked;
            Int3 dir = KeyToDirection(key);
            MoveReport report = m_Board.TryMove(dir);
            if (!report.Success)
            {
                m_BumpDirection = ToWorld(dir);
                m_BumpTime = Time.time;
            }
            else if (!wasPacked && m_Board.AllPacked)
            {
                Flash("All products packed! Press Enter to run the stress test.", 4f);
            }
        }

        /// <summary>WASD moves relative to the camera, so "up" is always away from the viewer.</summary>
        private Int3 KeyToDirection(Key key)
        {
            float yaw = CurrentYaw() * Mathf.Deg2Rad;
            var forward = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw)); // x, z
            var right = new Vector2(forward.y, -forward.x);
            Vector2 v;
            switch (key)
            {
                case Key.W: case Key.UpArrow: v = forward; break;
                case Key.S: case Key.DownArrow: v = -forward; break;
                case Key.D: case Key.RightArrow: v = right; break;
                default: v = -right; break;
            }
            return Mathf.Abs(v.x) > Mathf.Abs(v.y)
                ? new Int3(v.x > 0 ? 1 : -1, 0, 0)
                : new Int3(0, 0, v.y > 0 ? 1 : -1);
        }

        private void Flash(string text, float seconds = 1.5f)
        {
            m_Flash = text;
            m_FlashUntil = Time.time + seconds;
        }

        // ------------------------------------------------------------------ stress test

        private void StartStressTest()
        {
            m_Stress = StressTest.Run(m_Board);
            m_Phase = Phase.StressFalling;
            m_StressStart = Time.time;
            m_HeldKey = Key.None;

            // Products break apart: every cell moves on its own from now on.
            for (int i = 0; i < m_ProductViews.Count; i++)
            {
                ProductView v = m_ProductViews[i];
                v.Position = ToWorld(m_Board.Products[i].Cells[0] - v.Anchor);
                v.Root.localPosition = v.Position;
                foreach (CellView c in v.Cells)
                {
                    c.Transform.SetParent(m_Root, true);
                    foreach (Renderer r in c.Renderers) r.material = new Material(r.sharedMaterial); // own colour per cell
                }
            }
        }

        /// <summary>Back to packing, as it was before the test. The board never changed; only the view did.</summary>
        private void EndStressTest()
        {
            m_Phase = Phase.Packing;
            m_Stress = null;
            BuildView();
            Flash("Back to packing");
        }

        private CellView ViewOf(StressCell c) => m_ProductViews[c.ProductId].Cells[c.CellIndex];

        private void AnimateStressTest()
        {
            if (m_Stress == null) return;
            float ticks = (Time.time - m_StressStart) / Mathf.Max(0.01f, m_StressTickTime);
            foreach (StressCell c in m_Stress.Cells)
            {
                int last = c.Path.Count - 1;
                int a = Mathf.Min(Mathf.FloorToInt(ticks), last);
                int b = Mathf.Min(a + 1, last);
                float t = Mathf.Clamp01(ticks - a);
                ViewOf(c).Transform.localPosition = Vector3.Lerp(ToWorld(c.Path[a]), ToWorld(c.Path[b]), t * t); // speeds up as it falls
            }

            if (m_Phase == Phase.StressFalling && ticks >= m_Stress.Ticks + 1f)
            {
                m_Phase = Phase.StressResult;
                m_ResultTime = Time.time;
                if (m_Stress.Passed && m_Levels[m_LevelIndex].Source != null)
                    LevelProgress.MarkPassed(m_Levels[m_LevelIndex].Source.name);
                foreach (StressCell c in m_Stress.Cells) ShowDamage(c);
            }

            if (m_Phase == Phase.StressResult)
            {
                // Ruined cells blink red.
                float blink = Mathf.PingPong((Time.time - m_ResultTime) * 2f, 1f);
                foreach (StressCell c in m_Stress.Cells)
                {
                    if (!c.Ruined) continue;
                    CellView v = ViewOf(c);
                    foreach (Renderer r in v.Renderers) r.material.color = Color.Lerp(v.Color, m_RuinedFlashColor, blink * 0.7f);
                }

                if (m_Stress.Passed && Time.time - m_ResultTime >= m_NextLevelDelay)
                {
                    LevelEntry done = m_Levels[m_LevelIndex];
                    bool lastInWorld = done.Number == m_Worlds[done.World].Count;
                    bool lastLevel = m_LevelIndex == m_Levels.Count - 1;
                    LoadLevel(m_LevelIndex + 1);
                    if (lastLevel) Flash("All worlds delivered! Starting over.", 3f);
                    else if (lastInWorld)
                    {
                        int next = done.World + 1;
                        Flash($"World {done.World + 1} delivered! On to world {next + 1}: {m_Worlds[next].Name}", 3f);
                    }
                }
            }
        }

        /// <summary>Wet cells darken (flour goes soggy), broken eggs and milk are flattened.</summary>
        private void ShowDamage(StressCell c)
        {
            CellView v = ViewOf(c);
            Color color = v.Color;
            if ((c.Damage & CellDamage.Wet) != 0)
                color = c.Type == ProductType.Flour ? m_SoggyFlourColor : Color.Lerp(color, m_WetColor, 0.35f);
            if (c.Broken)
            {
                Vector3 scale = v.Transform.localScale;
                v.Transform.localScale = new Vector3(scale.x * 1.08f, scale.y * 0.3f, scale.z * 1.08f);
                v.Transform.localPosition += Vector3.down * (CellScale * 0.35f);
                color = Color.Lerp(color, m_WetColor, 0.15f);
            }
            v.Color = color;
            foreach (Renderer r in v.Renderers) r.material.color = color;
        }

        // ------------------------------------------------------------------ animation

        private void Animate()
        {
            float step = m_MoveSpeed * Time.deltaTime;

            for (int i = 0; i < m_ProductViews.Count; i++)
            {
                ProductView v = m_ProductViews[i];
                Vector3 target = ToWorld(m_Board.Products[i].Cells[0] - v.Anchor);
                v.Position = Vector3.MoveTowards(v.Position, target, step);
                v.Root.localPosition = v.Position;
            }

            // Courier: move, turn, and a small hop while walking.
            Vector3 courierTarget = ToWorld(m_Board.Player);
            float distance = Vector3.Distance(m_CourierPosition, courierTarget);
            m_CourierPosition = Vector3.MoveTowards(m_CourierPosition, courierTarget, step);
            m_CourierRotation = Quaternion.RotateTowards(m_CourierRotation, FacingRotation(m_Board.Facing), 900f * Time.deltaTime);
            float hop = distance > 0.01f ? 0.12f * Mathf.Sin(Mathf.Clamp01(distance) * Mathf.PI) : 0f;
            m_Courier.localPosition = m_CourierPosition + Vector3.up * hop + BumpOffset();
            m_Courier.localRotation = m_CourierRotation;

            if (m_BagFloorMaterial != null)
                m_BagFloorMaterial.color = m_Board.AllPacked ? m_BagPackedColor : m_BagFloorColor;
        }

        // Small knock back when a step is blocked.
        private Vector3 BumpOffset()
        {
            const float duration = 0.15f;
            float t = (Time.time - m_BumpTime) / duration;
            if (m_BumpTime < 0f || t < 0f || t > 1f) return Vector3.zero;
            return m_BumpDirection * (0.12f * Mathf.Sin(t * Mathf.PI));
        }

        // ------------------------------------------------------------------ camera & light

        private float CurrentYaw() => m_CameraYawOffset + 90f * m_CameraTurns;

        private void SetupCamera()
        {
            m_Camera = Camera.main;
            if (m_Camera == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                m_Camera = go.AddComponent<Camera>();
                go.AddComponent<AudioListener>();
            }
            m_Camera.orthographic = true;
            m_Camera.clearFlags = CameraClearFlags.SolidColor;
            m_Camera.backgroundColor = m_BackgroundColor;
            m_Camera.nearClipPlane = 0.1f;
            m_Camera.farClipPlane = 500f;
            m_CurrentYaw = CurrentYaw();
        }

        private void SetupLight()
        {
            if (Light.GetLights(LightType.Directional, 0).Length > 0) return;
            var go = new GameObject("Directional Light");
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            light.intensity = 1.1f;
            go.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
        }

        private void UpdateCamera()
        {
            if (m_Camera == null || m_Board == null) return;
            m_CurrentYaw = Mathf.LerpAngle(m_CurrentYaw, CurrentYaw(), 1f - Mathf.Exp(-12f * Time.deltaTime));
            var center = new Vector3((m_Board.Width - 1) * 0.5f, (m_Board.Height - 1) * 0.5f, (m_Board.Depth - 1) * 0.5f);
            Quaternion rot = Quaternion.Euler(m_CameraPitch, m_CurrentYaw, 0f);
            m_Camera.transform.SetPositionAndRotation(transform.TransformPoint(center) - rot * Vector3.forward * 100f, rot);

            if (m_CameraFitDirty)
            {
                float extent = Mathf.Max(m_Board.Width, m_Board.Depth);
                float byWidth = extent * 0.6f / Mathf.Max(0.5f, m_Camera.aspect);
                float byHeight = extent * 0.45f + m_Board.Height * 0.5f;
                m_Camera.orthographicSize = Mathf.Max(byWidth, byHeight) + 0.8f;
                m_CameraFitDirty = false;
            }
        }

        // ------------------------------------------------------------------ HUD

        private static string OnOff(bool value) => value ? "ON" : "OFF";

        private string ProductList()
        {
            var parts = new List<string>();
            foreach (Product p in m_Board.Products) parts.Add($"{p.Symbol} {p.Type.ToString().ToLowerInvariant()}");
            return string.Join(", ", parts);
        }

        /// <summary>A menu of all worlds and their levels. Click a level to play it; done levels get a check mark.</summary>
        private void DrawWorldMap(GUIStyle box)
        {
            const float width = 560f;
            float height = Mathf.Min(Screen.height - 40f, 640f);
            var area = new Rect(Screen.width / 2f - width / 2f, 20f, width, height);
            GUI.Box(area, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(area.x + 12, area.y + 10, area.width - 24, area.height - 20));
            var title = new GUIStyle(GUI.skin.label) { fontSize = 20, richText = true };
            var label = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true, wordWrap = true };
            var button = new GUIStyle(GUI.skin.button) { fontSize = 14, alignment = TextAnchor.MiddleLeft, richText = true };
            GUILayout.Label("<b>World map</b>", title);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Click an open level to play it.   M or Esc: close", label);
            if (GUILayout.Button("Reset progress", GUILayout.Width(130)))
            {
                LevelProgress.ResetAll();
                Flash("Progress reset: only the first level is open", 2f);
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6);
            m_MapScroll = GUILayout.BeginScrollView(m_MapScroll);
            for (int w = 0; w < m_Worlds.Count; w++)
            {
                WorldEntry world = m_Worlds[w];
                GUILayout.Space(8);
                GUILayout.Label($"<b>World {w + 1}: {world.Name}</b>{(IsWorldComplete(w) ? "   <color=#7CFC00>delivered</color>" : "")}", title);
                if (!string.IsNullOrWhiteSpace(world.Description)) GUILayout.Label(world.Description, label);
                for (int i = world.First; i < world.First + world.Count; i++)
                {
                    LevelEntry l = m_Levels[i];
                    bool open = IsUnlocked(i);
                    string mark = IsPassed(i) ? "<color=#7CFC00>\u2713</color>" : "   ";
                    string current = i == m_LevelIndex ? "   <i>(playing)</i>" : "";
                    GUI.enabled = open;
                    if (GUILayout.Button($"{mark}  {w + 1}-{l.Number}   {(open ? l.Name : "<color=#999999>locked</color>")}{current}", button, GUILayout.Height(28)))
                    {
                        m_ShowMap = false;
                        LoadLevel(i);
                    }
                    GUI.enabled = true;
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void OnGUI()
        {
            var box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, wordWrap = true, richText = true };
            box.padding = new RectOffset(10, 10, 8, 8);

            if (m_Error != null && !m_ShowMap)
            {
                GUI.Box(new Rect(10, 10, 520, 60), m_Error + (m_Levels.Count > 0 ? "\n[N] next level   [B] previous level   [M] world map" : ""), box);
                return;
            }
            if (m_Levels.Count == 0) return;
            if (m_ShowMap)
            {
                DrawWorldMap(box);
                return;
            }
            if (m_Board == null) return;

            LevelEntry level = m_Levels[m_LevelIndex];
            WorldEntry world = m_Worlds[level.World];
            string status =
                $"<b>World {level.World + 1}: {world.Name}</b>   level {level.Number}/{world.Count}\n" +
                $"<b>{level.Name}</b>\n" +
                $"{level.Hint}\n\n" +
                $"Packed: {m_Board.PackedCount}/{m_Board.Products.Count}    Steps: {m_Board.Moves}    Pushes: {m_Board.Pushes}\n" +
                $"Products: {ProductList()}\n" +
                $"Chain push [C]: {OnOff(m_Rules.ChainPush)}    Carry stack [V]: {OnOff(m_Rules.CarryStack)}\n" +
                $"Gravity [G]: {OnOff(m_Rules.Gravity)}    Climbing [T]: {OnOff(m_Rules.AllowClimb)}    Lifting [L]: {OnOff(m_Rules.AllowLift)}\n" +
                (m_Board.Held >= 0 ? $"Holding product {m_Board.Products[m_Board.Held].Symbol}" : "Hands free");
            GUI.Box(new Rect(10, 10, 470, 215), status, box);

            if (m_ShowHelp)
            {
                const string help =
                    "<b>Controls</b>\n" +
                    "WASD or arrows   walk (relative to the camera)\n" +
                    "Walk into a product to push it, into a step to climb it\n" +
                    "Space or E   lift the product in front / put it down in front\n" +
                    "Enter   run the stress test\n" +
                    "Z or Backspace   undo      R   reset\n" +
                    "N / B   next / previous level\n" +
                    "Tab / Shift+Tab   next / previous world      M   world map\n" +
                    "[ / ]   turn camera      H   hide help";
                GUI.Box(new Rect(10, 232, 470, 176), help, box);

                const string legend =
                    "<b>Product types</b>\n" +
                    "<color=#FADB40>Flour</color>   heavy, ruined if wet\n" +
                    "<color=#EBD1A8>Eggs</color>   squashed under anything heavy, then spill\n" +
                    "<color=#FFFFFF>Milk</color>   heavy, pierced by tools, then spills\n" +
                    "<color=#999AA3>Tools</color>   heavy, pointy\n" +
                    "<color=#F57314>Spices</color>   light\n" +
                    "<color=#888888>Container</color>   cup: catches a spill right above it";
                GUI.Box(new Rect(10, 416, 470, 140), legend, box);
            }

            var big = new GUIStyle(GUI.skin.box) { fontSize = 20, alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = true };
            if (m_Phase != Phase.Packing)
            {
                string msg;
                if (m_Phase == Phase.StressFalling) msg = "Stress test...";
                else if (m_Stress.Passed)
                    msg = "<b>Stress test passed!</b> Next level coming up." +
                          (m_Stress.Notes.Count > 0 ? "\n" + string.Join("\n", m_Stress.Notes) : "");
                else
                    msg = "<b>Stress test failed</b>\n" + string.Join("\n", m_Stress.Problems) +
                          "\n<size=15>Esc, Z or Backspace: back to packing      R: reset level</size>";
                float h = 46 + 26 * (m_Phase == Phase.StressResult ? (m_Stress.Passed ? m_Stress.Notes.Count : m_Stress.Problems.Count + 1) : 0);
                GUI.Box(new Rect(Screen.width / 2f - 300, Screen.height - h - 24, 600, h), msg, big);
            }
            else if (m_Board.AllPacked || (m_Flash != null && Time.time < m_FlashUntil))
            {
                string msg = m_Flash != null && Time.time < m_FlashUntil ? m_Flash : "All products packed! Press Enter to run the stress test.";
                GUI.Box(new Rect(Screen.width / 2f - 280, Screen.height - 70, 560, 46), msg, big);
            }
        }
    }
}
