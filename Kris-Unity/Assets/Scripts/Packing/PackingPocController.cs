using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Kris.Packing
{
    /// <summary>
    /// Proof of concept of the packing movement system: a 2.5D orthographic view of a cube-shaped bag,
    /// where the player picks a product and slides it directly, Sokoban style.
    ///
    /// Drop it on an empty GameObject in an empty scene and press Play. It builds everything it needs
    /// (camera, light, meshes) from code, so it has no prefab or scene dependencies.
    /// All game rules live in PackingBoard; this class only draws the board and reads input.
    /// </summary>
    public class PackingPocController : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("Index into PackingSampleLevels.All to start with.")]
        [SerializeField] private int m_StartLevel = 0;

        [Tooltip("Optional: your own level in the PackingBoard text format. When set, it's added as the last level and loaded first.")]
        [TextArea(8, 30)]
        [SerializeField] private string m_CustomLevel = "";

        [Header("Rules (can also be toggled while playing)")]
        [SerializeField] private MoveRules m_Rules = new MoveRules();

        [Header("Feel")]
        [SerializeField] private float m_MoveSpeed = 12f; // cells per second
        [SerializeField] private float m_RepeatDelay = 0.25f;
        [SerializeField] private float m_RepeatInterval = 0.09f;

        [Header("Camera")]
        [SerializeField] private float m_CameraPitch = 35f;
        [SerializeField] private float m_CameraYawOffset = 30f;

        [Header("Colours")]
        [SerializeField] private Color m_OpenFloorColor = new Color(0.20f, 0.22f, 0.27f);
        [SerializeField] private Color m_BagFloorColor = new Color(0.85f, 0.55f, 0.20f);
        [SerializeField] private Color m_BagPackedColor = new Color(0.30f, 0.80f, 0.40f);
        [SerializeField] private Color m_BagFrameColor = new Color(1.00f, 0.75f, 0.35f);
        [SerializeField] private Color m_BlockColor = new Color(0.45f, 0.47f, 0.50f);
        [SerializeField] private Color m_BackgroundColor = new Color(0.05f, 0.06f, 0.12f);
        [SerializeField] private Color[] m_ProductColors =
        {
            new Color(0.90f, 0.30f, 0.30f), new Color(0.30f, 0.60f, 0.95f), new Color(0.95f, 0.85f, 0.25f),
            new Color(0.60f, 0.40f, 0.90f), new Color(0.30f, 0.85f, 0.75f), new Color(0.95f, 0.50f, 0.80f),
            new Color(0.55f, 0.80f, 0.30f), new Color(0.95f, 0.60f, 0.25f),
        };

        private struct LevelEntry
        {
            public string Name;
            public string Hint;
            public string Text;
        }

        private class ProductView
        {
            public Transform Root;
            public Int3 Anchor;          // Cells[0] when the view was built
            public Vector3 BasePosition; // animated position without the bump
            public Material Material;    // one per product, so the selection highlight can change its colour
            public Vector3 BumpDirection;
            public float BumpTime = -1f;
            public List<Renderer> Renderers = new List<Renderer>();
        }

        private readonly List<LevelEntry> m_Levels = new List<LevelEntry>();
        private readonly List<ProductView> m_ProductViews = new List<ProductView>();
        private readonly Dictionary<Transform, int> m_ProductByRoot = new Dictionary<Transform, int>();
        private readonly Dictionary<Color, Material> m_Materials = new Dictionary<Color, Material>();
        private readonly List<Renderer> m_BagFloor = new List<Renderer>();
        private Material m_BagFloorMaterial;
        private readonly List<Transform> m_Shadows = new List<Transform>();

        private PackingBoard m_Board;
        private int m_LevelIndex;
        private int m_CameraTurns;
        private string m_Error;
        private string m_Flash;
        private float m_FlashUntil;
        private bool m_ShowHelp = true;

        private Transform m_Root;
        private Camera m_Camera;
        private Material m_BaseMaterial;

        // key repeat
        private Key m_HeldKey = Key.None;
        private float m_NextRepeat;

        private static readonly Key[] s_MoveKeys =
        {
            Key.W, Key.A, Key.S, Key.D, Key.UpArrow, Key.LeftArrow, Key.DownArrow, Key.RightArrow,
            Key.E, Key.Q, Key.PageUp, Key.PageDown,
        };

        // ------------------------------------------------------------------ lifecycle

        private void Start()
        {
            foreach (PackingSampleLevels.Level l in PackingSampleLevels.All)
                m_Levels.Add(new LevelEntry { Name = l.Name, Hint = l.Hint, Text = l.Text });
            if (!string.IsNullOrWhiteSpace(m_CustomLevel))
            {
                m_Levels.Add(new LevelEntry { Name = "Custom level", Hint = "From the Inspector.", Text = m_CustomLevel });
                m_StartLevel = m_Levels.Count - 1;
            }

            SetupCamera();
            SetupLight();
            LoadLevel(Mathf.Clamp(m_StartLevel, 0, m_Levels.Count - 1));
        }

        private void Update()
        {
            if (m_Board != null) m_Board.Rules = m_Rules; // so Inspector changes apply immediately
            HandleInput();
            if (m_Board != null) AnimateProducts();
            UpdateCamera();
        }

        // ------------------------------------------------------------------ level

        private void LoadLevel(int index)
        {
            m_LevelIndex = (index % m_Levels.Count + m_Levels.Count) % m_Levels.Count;
            m_Error = null;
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
            foreach (ProductView v in m_ProductViews) Destroy(v.Material);
            m_ProductViews.Clear();
            m_ProductByRoot.Clear();
            m_BagFloor.Clear();
            m_Shadows.Clear();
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
                        bag ? m_BagFloorColor : m_OpenFloorColor, collider: false);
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
                        CreateCube("Block", m_Root, ToWorld(c), Vector3.one * 0.98f, m_BlockColor, collider: false);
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
                Color color = m_ProductColors[i % m_ProductColors.Length];
                foreach (Int3 c in p.Cells)
                {
                    Renderer r = CreateCube("Cell", view.Root, ToWorld(c), Vector3.one * CellScale, color, collider: true);
                    if (view.Material == null) view.Material = new Material(r.sharedMaterial);
                    r.sharedMaterial = view.Material;
                    view.Renderers.Add(r);
                }
                m_ProductViews.Add(view);
                m_ProductByRoot[view.Root] = i;
            }

            m_CameraFitDirty = true;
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
                CreateCube("Edge", parent, center + new Vector3(0, a * size.y / 2, b * size.z / 2), new Vector3(size.x + t, t, t), color, false);
                CreateCube("Edge", parent, center + new Vector3(a * size.x / 2, 0, b * size.z / 2), new Vector3(t, size.y + t, t), color, false);
                CreateCube("Edge", parent, center + new Vector3(a * size.x / 2, b * size.y / 2, 0), new Vector3(t, t, size.z + t), color, false);
            }
        }

        private const float CellScale = 0.92f;

        private static Vector3 ToWorld(Int3 c) => new Vector3(c.X, c.Y, c.Z);

        private Renderer CreateCube(string name, Transform parent, Vector3 localPos, Vector3 scale, Color color, bool collider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            if (!collider) Destroy(go.GetComponent<Collider>());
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
            if (kb == null) return;
            bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;

            if (kb.nKey.wasPressedThisFrame) LoadLevel(m_LevelIndex + 1);
            if (kb.bKey.wasPressedThisFrame) LoadLevel(m_LevelIndex - 1);
            if (m_Board == null) return;

            // Selection
            if (kb.tabKey.wasPressedThisFrame) SelectNext(shift ? -1 : 1);
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame) SelectWithMouse(mouse.position.ReadValue());

            // Board
            if (kb.zKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame)
                Flash(m_Board.Undo() ? "Undo" : "Nothing to undo");
            if (kb.rKey.wasPressedThisFrame) { m_Board.Reset(); Flash("Level reset"); }

            // Rules
            if (kb.cKey.wasPressedThisFrame)
            {
                m_Rules.ChainPush = !m_Rules.ChainPush;
                Flash("Chain push " + (m_Rules.ChainPush ? "ON" : "OFF"));
            }
            if (kb.gKey.wasPressedThisFrame)
            {
                m_Rules.Gravity = !m_Rules.Gravity;
                m_Board.Rules = m_Rules;
                if (m_Rules.Gravity) m_Board.ApplyGravity();
                Flash("Gravity " + (m_Rules.Gravity ? "ON" : "OFF"));
            }
            if (kb.vKey.wasPressedThisFrame)
            {
                m_Rules.CarryStack = !m_Rules.CarryStack;
                Flash("Carry stack " + (m_Rules.CarryStack ? "ON" : "OFF"));
            }
            if (kb.fKey.wasPressedThisFrame)
            {
                m_Rules.SlideUntilBlocked = !m_Rules.SlideUntilBlocked;
                Flash("Slide until blocked " + (m_Rules.SlideUntilBlocked ? "ON" : "OFF"));
            }

            // View
            if (kb.leftBracketKey.wasPressedThisFrame) m_CameraTurns--;
            if (kb.rightBracketKey.wasPressedThisFrame) m_CameraTurns++;
            if (kb.hKey.wasPressedThisFrame) m_ShowHelp = !m_ShowHelp;

            // Movement with key repeat
            foreach (Key key in s_MoveKeys)
            {
                if (kb[key].wasPressedThisFrame)
                {
                    m_HeldKey = key;
                    m_NextRepeat = Time.time + m_RepeatDelay;
                    MoveSelected(key);
                }
            }
            if (m_HeldKey != Key.None)
            {
                if (!kb[m_HeldKey].isPressed) m_HeldKey = Key.None;
                else if (Time.time >= m_NextRepeat)
                {
                    m_NextRepeat = Time.time + m_RepeatInterval;
                    MoveSelected(m_HeldKey);
                }
            }
        }

        private void SelectNext(int step)
        {
            int n = m_Board.Products.Count;
            m_Board.SetActive(((m_Board.Active + step) % n + n) % n);
        }

        private void SelectWithMouse(Vector2 screenPos)
        {
            if (m_Camera == null) return;
            Ray ray = m_Camera.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, 1000f) &&
                hit.collider.transform.parent != null &&
                m_ProductByRoot.TryGetValue(hit.collider.transform.parent, out int id))
            {
                m_Board.SetActive(id);
            }
        }

        private void MoveSelected(Key key)
        {
            Int3 dir = KeyToDirection(key);
            MoveReport report = m_Board.TryMove(dir);
            if (!report.Success)
            {
                ProductView v = m_ProductViews[m_Board.Active];
                v.BumpDirection = ToWorld(dir);
                v.BumpTime = Time.time;
            }
            else if (m_Board.AllPacked)
            {
                Flash("All products packed! The stress test would run now.", 4f);
            }
        }

        /// <summary>WASD moves relative to the camera, so "up" is always away from the viewer.</summary>
        private Int3 KeyToDirection(Key key)
        {
            switch (key)
            {
                case Key.E:
                case Key.PageUp: return Int3.Up;
                case Key.Q:
                case Key.PageDown: return Int3.Down;
            }

            float yaw = (CurrentYaw()) * Mathf.Deg2Rad;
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

        // ------------------------------------------------------------------ animation

        private void AnimateProducts()
        {
            bool allPacked = m_Board.AllPacked;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 6f);

            for (int i = 0; i < m_ProductViews.Count; i++)
            {
                ProductView v = m_ProductViews[i];
                Vector3 target = ToWorld(m_Board.Products[i].Cells[0] - v.Anchor);
                v.BasePosition = Vector3.MoveTowards(v.BasePosition, target, m_MoveSpeed * Time.deltaTime);
                v.Root.localPosition = v.BasePosition + BumpOffset(v);

                bool selected = i == m_Board.Active;
                Vector3 cellScale = Vector3.one * (CellScale * (selected ? 1f + 0.05f * pulse : 1f));
                foreach (Renderer r in v.Renderers) r.transform.localScale = cellScale;
                Color baseColor = m_ProductColors[i % m_ProductColors.Length];
                v.Material.color = selected ? Color.Lerp(baseColor, Color.white, 0.25f + 0.2f * pulse) : baseColor;
            }

            if (m_BagFloorMaterial != null)
                m_BagFloorMaterial.color = allPacked ? m_BagPackedColor : m_BagFloorColor;

            UpdateShadow();
        }

        // Small knock back when a move is blocked.
        private Vector3 BumpOffset(ProductView v)
        {
            const float duration = 0.15f;
            float t = (Time.time - v.BumpTime) / duration;
            if (v.BumpTime < 0f || t < 0f || t > 1f) return Vector3.zero;
            return v.BumpDirection * (0.15f * Mathf.Sin(t * Mathf.PI));
        }

        /// <summary>Dark squares on the ground under the selected product, so its position reads in 2.5D.</summary>
        private void UpdateShadow()
        {
            if (m_ProductViews.Count == 0) return;
            int active = m_Board.Active;
            List<Int3> cells = m_Board.Products[active].Cells;
            while (m_Shadows.Count < cells.Count)
            {
                Renderer r = CreateCube("Selection shadow", m_Root, Vector3.zero, new Vector3(0.9f, 0.02f, 0.9f), Color.black, false);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_Shadows.Add(r.transform);
            }
            ProductView v = m_ProductViews[active];
            Vector3 offset = v.BasePosition - ToWorld(m_Board.Products[active].Cells[0] - v.Anchor);
            for (int i = 0; i < m_Shadows.Count; i++)
            {
                bool used = i < cells.Count;
                m_Shadows[i].gameObject.SetActive(used);
                if (used)
                {
                    Vector3 p = ToWorld(cells[i]) + offset;
                    m_Shadows[i].localPosition = new Vector3(p.x, -0.49f, p.z);
                }
            }
        }

        // ------------------------------------------------------------------ camera & light

        private bool m_CameraFitDirty = true;
        private float m_CurrentYaw;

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

        private void OnGUI()
        {
            var box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, wordWrap = true };
            box.padding = new RectOffset(10, 10, 8, 8);

            if (m_Error != null)
            {
                GUI.Box(new Rect(10, 10, 520, 60), m_Error + "\n[N] next level   [B] previous level", box);
                return;
            }
            if (m_Board == null) return;

            LevelEntry level = m_Levels[m_LevelIndex];
            Product sel = m_Board.Products[m_Board.Active];
            string status =
                $"<b>{level.Name}</b>   ({m_LevelIndex + 1}/{m_Levels.Count})\n" +
                $"{level.Hint}\n\n" +
                $"Packed: {m_Board.PackedCount}/{m_Board.Products.Count}    Moves: {m_Board.Moves}\n" +
                $"Selected: product {sel.Symbol}{(m_Board.IsProductPacked(sel.Id) ? " (in the bag)" : "")}\n" +
                $"Chain push [C]: {OnOff(m_Rules.ChainPush)}    Slide until blocked [F]: {OnOff(m_Rules.SlideUntilBlocked)}\n" +
                $"Gravity [G]: {OnOff(m_Rules.Gravity)}    Carry stack [V]: {OnOff(m_Rules.CarryStack)}";
            box.richText = true;
            GUI.Box(new Rect(10, 10, 430, 155), status, box);

            if (m_ShowHelp)
            {
                const string help =
                    "<b>Controls</b>\n" +
                    "Tab / Shift+Tab / click   select product (the others fall)\n" +
                    "WASD or arrows   slide (relative to camera)\n" +
                    "E / Q   slide up / down a layer\n" +
                    "Z or Backspace   undo      R   reset\n" +
                    "N / B   next / previous level\n" +
                    "[ / ]   turn camera      H   hide help";
                GUI.Box(new Rect(10, 172, 430, 140), help, box);
            }

            if (m_Board.AllPacked || (m_Flash != null && Time.time < m_FlashUntil))
            {
                string msg = m_Board.AllPacked ? "All products packed! The stress test would run now." : m_Flash;
                var big = new GUIStyle(GUI.skin.box) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
                GUI.Box(new Rect(Screen.width / 2f - 280, Screen.height - 70, 560, 46), msg, big);
            }
        }
    }
}
