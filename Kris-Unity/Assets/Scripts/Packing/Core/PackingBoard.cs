using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Kris.Packing
{
    /// <summary>
    /// Pure game logic for a courier who pushes tetris-shaped products into a cube-shaped bag, Sokoban style.
    /// No Unity dependency, so it can be unit tested and driven by any view.
    ///
    /// Rules:
    /// - The courier walks one cell at a time on anything solid (the ground, blocks, products).
    /// - Walking into a product pushes it. With ChainPush, it pushes the products in its way too.
    ///   With CarryStack, products stacked on top of a pushed product ride along.
    /// - With Gravity, products fall until something supports them. The courier always falls.
    /// - With AllowClimb, the courier steps up one level onto something it can't push.
    /// - With AllowLift, the courier lifts the product in front of them above their head (only if nothing is
    ///   stacked on it), carries it while walking, climbing and falling, and puts it down one cell in front
    ///   at head height, where it drops onto whatever is below. That is how products reach higher levels.
    ///
    /// Level text format: the volume is written as horizontal layers, bottom layer first,
    /// separated by a line that starts with "---". Each layer is a top-down map: its first line
    /// is the back row (far from the camera), its last line is the front row.
    ///   ' '  void (outside the play volume)
    ///   '.'  open space outside the bag
    ///   't'  space inside the bag
    ///   '#'  immovable block (also good as a raised counter)
    ///   'p'  the courier, in open space ('P' for the courier standing inside the bag)
    ///   'A'..'Z' (except 'P')  a product cell outside the bag. Touching cells (also across layers) with
    ///             the same letter form one product.
    ///   'a'..'z' (except 'p', 't')  a product cell that starts inside the bag (same product as its upper-case letter).
    /// Lines starting with '@' set product types by letter, e.g. "@A=eggs B=milk C=container".
    /// Types: flour, eggs, milk, tools, spices, container. A letter with no type is flour.
    /// </summary>
    public sealed class PackingBoard
    {
        private struct Snapshot
        {
            public List<Int3>[] ProductCells;
            public Int3 Player;
            public Int3 Facing;
            public int Held;
            public int Moves;
            public int Pushes;
        }

        private readonly Tile[,,] m_Tiles;
        private readonly int[,,] m_Occupancy; // product id or -1
        private readonly List<Product> m_Products = new List<Product>();
        private readonly Stack<Snapshot> m_Undo = new Stack<Snapshot>();
        private Snapshot m_Initial;

        public int Width { get; }  // X
        public int Height { get; } // Y (layers)
        public int Depth { get; }  // Z
        public MoveRules Rules { get; set; }
        public IReadOnlyList<Product> Products => m_Products;
        public Int3 Player { get; private set; }
        public Int3 Facing { get; private set; } = Int3.Forward;

        /// <summary>The product the courier holds above their head, or -1.</summary>
        public int Held { get; private set; } = -1;
        public int Moves { get; private set; }
        public int Pushes { get; private set; }
        public bool CanUndo => m_Undo.Count > 0;

        public PackingBoard(int width, int height, int depth, MoveRules rules = null)
        {
            Width = width;
            Height = height;
            Depth = depth;
            Rules = rules ?? new MoveRules();
            m_Tiles = new Tile[width, height, depth];
            m_Occupancy = new int[width, height, depth];
            ClearOccupancy();
        }

        // ------------------------------------------------------------------ parsing

        public static PackingBoard Parse(string text, MoveRules rules = null)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Level text is empty.");

            var layers = new List<List<string>>();
            var current = new List<string>();
            var types = new Dictionary<char, ProductType>();
            foreach (string raw in text.Replace("\r", string.Empty).Split('\n'))
            {
                if (raw.TrimStart().StartsWith("@"))
                {
                    ParseTypes(raw.TrimStart().Substring(1), types);
                }
                else if (raw.TrimStart().StartsWith("---"))
                {
                    layers.Add(current);
                    current = new List<string>();
                }
                else if (raw.Trim().Length > 0)
                {
                    current.Add(raw);
                }
            }
            layers.Add(current);
            layers.RemoveAll(l => l.Count == 0);
            if (layers.Count == 0) throw new FormatException("Level has no layers.");

            int height = layers.Count;
            int depth = layers.Max(l => l.Count);
            int width = layers.Max(l => l.Max(line => line.Length));
            var board = new PackingBoard(width, height, depth, rules);
            var productChars = new char[width, height, depth];
            bool playerFound = false;

            for (int y = 0; y < height; y++)
            {
                List<string> layer = layers[y];
                for (int row = 0; row < depth; row++)
                {
                    int z = depth - 1 - row; // first line is the back row
                    string line = row < layer.Count ? layer[row] : string.Empty;
                    for (int x = 0; x < width; x++)
                    {
                        char c = x < line.Length ? line[x] : ' ';
                        Tile tile;
                        switch (c)
                        {
                            case ' ': tile = Tile.Void; break;
                            case '.': tile = Tile.Open; break;
                            case 't': tile = Tile.Bag; break;
                            case '#': tile = Tile.Block; break;
                            case 'p':
                            case 'P':
                                if (playerFound) throw new FormatException("Level has more than one courier ('p').");
                                playerFound = true;
                                board.Player = new Int3(x, y, z);
                                tile = c == 'P' ? Tile.Bag : Tile.Open;
                                break;
                            default:
                                if (!char.IsLetter(c))
                                    throw new FormatException($"Unknown level character '{c}' in layer {y}, row {row}, column {x}.");
                                tile = char.IsUpper(c) ? Tile.Open : Tile.Bag;
                                productChars[x, y, z] = char.ToUpperInvariant(c);
                                break;
                        }
                        board.m_Tiles[x, y, z] = tile;
                    }
                }
            }

            if (!playerFound) throw new FormatException("Level has no courier ('p').");

            // Flood fill to group touching cells with the same letter into one product.
            var visited = new bool[width, height, depth];
            for (int y = 0; y < height; y++)
            for (int z = depth - 1; z >= 0; z--)
            for (int x = 0; x < width; x++)
            {
                char c = productChars[x, y, z];
                if (c == '\0' || visited[x, y, z]) continue;
                var cells = new List<Int3>();
                var stack = new Stack<Int3>();
                stack.Push(new Int3(x, y, z));
                visited[x, y, z] = true;
                while (stack.Count > 0)
                {
                    Int3 cell = stack.Pop();
                    cells.Add(cell);
                    foreach (Int3 d in Int3.Directions)
                    {
                        Int3 n = cell + d;
                        if (!board.InBounds(n) || visited[n.X, n.Y, n.Z] || productChars[n.X, n.Y, n.Z] != c) continue;
                        visited[n.X, n.Y, n.Z] = true;
                        stack.Push(n);
                    }
                }
                board.AddProduct(c, types.TryGetValue(c, out ProductType type) ? type : ProductType.Flour, cells);
            }

            board.Settle(new List<int>());
            board.m_Initial = board.TakeSnapshot();
            return board;
        }

        /// <summary>Reads "A=eggs B=milk" (commas also work as separators).</summary>
        private static void ParseTypes(string line, Dictionary<char, ProductType> types)
        {
            foreach (string token in line.Split(new[] { ' ', ',', '\t', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = token.Split('=');
                if (parts.Length != 2 || parts[0].Length != 1 || !char.IsLetter(parts[0][0]))
                    throw new FormatException($"Can't read product type \"{token}\". Write it like A=eggs.");
                if (!ProductTypes.TryParse(parts[1], out ProductType type))
                    throw new FormatException($"Unknown product type \"{parts[1]}\". Use flour, eggs, milk, tools, spices or container.");
                types[char.ToUpperInvariant(parts[0][0])] = type;
            }
        }

        private void AddProduct(char symbol, ProductType type, List<Int3> cells)
        {
            var product = new Product(m_Products.Count, symbol, type, cells);
            m_Products.Add(product);
            foreach (Int3 c in cells) m_Occupancy[c.X, c.Y, c.Z] = product.Id;
        }

        // ------------------------------------------------------------------ queries

        public bool InBounds(Int3 c) =>
            c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < Width && c.Y < Height && c.Z < Depth;

        public Tile TileAt(Int3 c) => InBounds(c) ? m_Tiles[c.X, c.Y, c.Z] : Tile.Void;

        /// <summary>Product id on that cell, or -1.</summary>
        public int ProductAt(Int3 c) => InBounds(c) ? m_Occupancy[c.X, c.Y, c.Z] : -1;

        /// <summary>Open space or bag space: something may be here if nothing else is.</summary>
        public bool IsFreeSpace(Int3 c)
        {
            Tile t = TileAt(c);
            return t == Tile.Open || t == Tile.Bag;
        }

        /// <summary>Free space with no product and no courier in it.</summary>
        public bool IsEmpty(Int3 c) => IsFreeSpace(c) && ProductAt(c) < 0 && c != Player;

        public bool IsProductPacked(int id) => m_Products[id].Cells.All(c => TileAt(c) == Tile.Bag);

        public int PackedCount => m_Products.Count(p => IsProductPacked(p.Id));

        /// <summary>Every product is fully inside the bag. This is when the stress test would start.</summary>
        public bool AllPacked => m_Products.Count > 0 && m_Products.All(p => IsProductPacked(p.Id));

        // ------------------------------------------------------------------ moving

        /// <summary>
        /// The courier takes one step in a horizontal direction: walks, pushes the product in front,
        /// or climbs onto it if it can't be pushed. A held product moves along and must fit where it goes.
        /// Then everything loose falls. The courier turns to face the direction even when the step is blocked.
        /// </summary>
        public MoveReport TryMove(Int3 dir)
        {
            if (dir.Y != 0) return MoveReport.Blocked(dir);
            Facing = dir;
            Int3 target = Player + dir;
            if (!InBounds(target)) return MoveReport.Blocked(dir);

            Snapshot before = TakeSnapshot();
            var report = new MoveReport { Direction = dir, MovedProducts = new List<int>() };

            // Take the held product out of the grid, step, then put it back moved by the same amount.
            List<int> held = HeldGroup();
            SetOccupancy(held, -1);
            bool ok = StepCourier(dir, target, ref report);
            if (ok)
            {
                Int3 delta = Player - before.Player;
                ok = CanPlace(held, delta);
                if (ok)
                {
                    MoveCells(held, delta);
                    report.MovedProducts.AddRange(held);
                }
            }
            if (!ok)
            {
                Restore(before);
                Facing = dir;
                return MoveReport.Blocked(dir);
            }
            SetOccupancy(held);

            m_Undo.Push(before);
            Moves++;
            report.PlayerFall = Settle(report.MovedProducts);
            return report;
        }

        /// <summary>Walk, push or climb, without gravity. Returns false if the courier can't step.</summary>
        private bool StepCourier(Int3 dir, Int3 target, ref MoveReport report)
        {
            if (IsEmpty(target))
            {
                Player = target;
                report.Outcome = MoveOutcome.Walked;
                return true;
            }

            int hit = ProductAt(target);
            List<int> group = hit >= 0 ? CollectPushGroup(hit, dir) : null;
            if (group != null)
            {
                TranslateProducts(group, dir);
                report.MovedProducts.AddRange(group);
                Player = target;
                Pushes++;
                report.Outcome = MoveOutcome.Pushed;
                return true;
            }

            if (CanClimb(target))
            {
                Player = target + Int3.Up;
                report.Outcome = MoveOutcome.Climbed;
                return true;
            }
            return false;
        }

        /// <summary>Lift the product in front, or put down the one held. See the class comment.</summary>
        public MoveReport TryLiftOrPlace() => Held < 0 ? TryLift() : TryPlace();

        private MoveReport TryLift()
        {
            if (!Rules.AllowLift) return MoveReport.Blocked(Facing);
            int id = ProductAt(Player + Facing);
            if (id < 0) return MoveReport.Blocked(Facing);
            List<Int3> cells = m_Products[id].Cells;

            // Too heavy with something stacked on it.
            foreach (Int3 c in cells)
            {
                int above = ProductAt(c + Int3.Up);
                if (above >= 0 && above != id) return MoveReport.Blocked(Facing);
            }

            // Bring it back over the courier, with its lowest cells just above their head.
            int minY = cells.Min(c => c.Y);
            Int3 delta = -Facing + new Int3(0, Player.Y + 1 - minY, 0);
            var group = new List<int> { id };
            SetOccupancy(group, -1);
            bool fits = CanPlace(group, delta);
            SetOccupancy(group);
            if (!fits) return MoveReport.Blocked(Facing);

            PushUndo();
            TranslateProducts(group, delta);
            Held = id;
            Moves++;
            var report = new MoveReport { Outcome = MoveOutcome.Lifted, Direction = Facing, MovedProducts = group };
            report.PlayerFall = Settle(report.MovedProducts);
            return report;
        }

        private MoveReport TryPlace()
        {
            List<int> group = HeldGroup();
            SetOccupancy(group, -1);
            bool fits = CanPlace(group, Facing);
            SetOccupancy(group);
            if (!fits) return MoveReport.Blocked(Facing);

            PushUndo();
            TranslateProducts(group, Facing);
            Held = -1;
            Moves++;
            var report = new MoveReport { Outcome = MoveOutcome.Placed, Direction = Facing, MovedProducts = new List<int>(group) };
            report.PlayerFall = Settle(report.MovedProducts);
            return report;
        }

        /// <summary>The held product and everything stacked on it (with CarryStack), or an empty list.</summary>
        private List<int> HeldGroup()
        {
            var group = new List<int>();
            if (Held < 0) return group;
            group.Add(Held);
            if (!Rules.CarryStack) return group;
            for (int i = 0; i < group.Count; i++)
                foreach (Int3 c in m_Products[group[i]].Cells)
                {
                    int rider = ProductAt(c + Int3.Up);
                    if (rider >= 0 && !group.Contains(rider)) group.Add(rider);
                }
            return group;
        }

        /// <summary>
        /// Whether the products could move by delta into empty space. Their own cells must already be
        /// taken out of the occupancy grid.
        /// </summary>
        private bool CanPlace(List<int> ids, Int3 delta)
        {
            foreach (int id in ids)
                foreach (Int3 c in m_Products[id].Cells)
                    if (!IsEmpty(c + delta)) return false;
            return true;
        }

        /// <summary>Moves cells without touching the occupancy grid.</summary>
        private void MoveCells(List<int> ids, Int3 delta)
        {
            foreach (int id in ids)
            {
                List<Int3> cells = m_Products[id].Cells;
                for (int i = 0; i < cells.Count; i++) cells[i] += delta;
            }
        }

        private void SetOccupancy(List<int> ids, int value = int.MinValue)
        {
            foreach (int id in ids)
                foreach (Int3 c in m_Products[id].Cells)
                    m_Occupancy[c.X, c.Y, c.Z] = value == int.MinValue ? id : value;
        }

        private bool CanClimb(Int3 target) =>
            Rules.AllowClimb && IsEmpty(Player + Int3.Up) && IsEmpty(target + Int3.Up);

        /// <summary>The products one push moves (the hit one first), or null if the push is blocked.</summary>
        private List<int> CollectPushGroup(int first, Int3 dir)
        {
            var group = new List<int> { first };
            var inGroup = new HashSet<int> { first };
            int pushed = 1;
            if (Rules.MaxPushedProducts > 0 && pushed > Rules.MaxPushedProducts) return null;

            for (int i = 0; i < group.Count; i++)
            {
                foreach (Int3 c in m_Products[group[i]].Cells)
                {
                    // Something stacked on top rides along (checked first, so it doesn't count as a push).
                    if (Rules.CarryStack)
                    {
                        int rider = ProductAt(c + Int3.Up);
                        if (rider >= 0 && inGroup.Add(rider)) group.Add(rider);
                    }

                    // Something in the way?
                    Int3 n = c + dir;
                    if (!IsFreeSpace(n)) return null;
                    if (n == Player) continue; // a hooked shape may move into the cell the courier leaves
                    int other = ProductAt(n);
                    if (other >= 0 && !inGroup.Contains(other))
                    {
                        if (!Rules.ChainPush) return null;
                        if (Rules.MaxPushedProducts > 0 && ++pushed > Rules.MaxPushedProducts) return null;
                        inGroup.Add(other);
                        group.Add(other);
                    }
                }
            }

            // The courier steps into the cell in front; no product may end up there.
            Int3 playerTarget = Player + dir;
            foreach (int id in group)
                foreach (Int3 c in m_Products[id].Cells)
                    if (c + dir == playerTarget) return null;
            return group;
        }

        /// <summary>
        /// Drops loose products (with Gravity) and the courier until everything is supported.
        /// The courier holds up what's on them. Returns how far the courier fell.
        /// </summary>
        private int Settle(List<int> fallen)
        {
            int playerFall = 0;
            bool changed = true;
            while (changed)
            {
                changed = false;
                List<int> held = HeldGroup();
                if (Rules.Gravity)
                {
                    foreach (Product p in m_Products)
                    {
                        if (held.Contains(p.Id) || !CanFall(p)) continue;
                        TranslateProducts(new List<int> { p.Id }, Int3.Down);
                        if (!fallen.Contains(p.Id)) fallen.Add(p.Id);
                        changed = true;
                    }
                }

                // The courier falls, and the product they hold comes down with them.
                Int3 below = Player + Int3.Down;
                if (IsFreeSpace(below) && ProductAt(below) < 0)
                {
                    SetOccupancy(held, -1);
                    Int3 from = Player;
                    Player = below;
                    bool heldFits = CanPlace(held, Int3.Down);
                    if (heldFits)
                    {
                        MoveCells(held, Int3.Down);
                        playerFall++;
                        changed = true;
                    }
                    else
                    {
                        Player = from;
                    }
                    SetOccupancy(held);
                }
            }
            return playerFall;
        }

        private bool CanFall(Product p)
        {
            foreach (Int3 c in p.Cells)
            {
                Int3 below = c + Int3.Down;
                if (!IsFreeSpace(below) || below == Player) return false; // ground, void, block or courier
                int other = ProductAt(below);
                if (other >= 0 && other != p.Id) return false;
            }
            return true;
        }

        private void TranslateProducts(List<int> ids, Int3 dir)
        {
            foreach (int id in ids)
                foreach (Int3 c in m_Products[id].Cells)
                    m_Occupancy[c.X, c.Y, c.Z] = -1;

            foreach (int id in ids)
            {
                List<Int3> cells = m_Products[id].Cells;
                for (int i = 0; i < cells.Count; i++)
                {
                    cells[i] += dir;
                    m_Occupancy[cells[i].X, cells[i].Y, cells[i].Z] = id;
                }
            }
        }

        // ------------------------------------------------------------------ undo / reset

        public bool Undo()
        {
            if (m_Undo.Count == 0) return false;
            Restore(m_Undo.Pop());
            return true;
        }

        public void Reset()
        {
            m_Undo.Clear();
            Restore(m_Initial);
        }

        /// <summary>Drop loose things right away, e.g. after Gravity was switched on. Not added to undo.</summary>
        public void ApplyGravity() => Settle(new List<int>());

        private void PushUndo() => m_Undo.Push(TakeSnapshot());

        private Snapshot TakeSnapshot() => new Snapshot
        {
            ProductCells = m_Products.Select(p => new List<Int3>(p.Cells)).ToArray(),
            Player = Player,
            Facing = Facing,
            Held = Held,
            Moves = Moves,
            Pushes = Pushes,
        };

        private void Restore(Snapshot s)
        {
            Player = s.Player;
            Facing = s.Facing;
            Held = s.Held;
            Moves = s.Moves;
            Pushes = s.Pushes;
            ClearOccupancy();
            for (int i = 0; i < m_Products.Count; i++)
            {
                List<Int3> cells = m_Products[i].Cells;
                cells.Clear();
                cells.AddRange(s.ProductCells[i]);
                foreach (Int3 c in cells) m_Occupancy[c.X, c.Y, c.Z] = i;
            }
        }

        private void ClearOccupancy()
        {
            for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height; y++)
            for (int z = 0; z < Depth; z++)
                m_Occupancy[x, y, z] = -1;
        }

        /// <summary>A compact string of the courier and product positions, for solvers and tests.</summary>
        public string StateKey()
        {
            var sb = new StringBuilder();
            sb.Append(Player.X).Append(',').Append(Player.Y).Append(',').Append(Player.Z).Append(',').Append(Held).Append(':');
            foreach (Product p in m_Products)
            {
                Int3 min = p.Cells[0];
                foreach (Int3 c in p.Cells)
                    if (c.X < min.X || (c.X == min.X && (c.Y < min.Y || (c.Y == min.Y && c.Z < min.Z)))) min = c;
                sb.Append(min.X).Append(',').Append(min.Y).Append(',').Append(min.Z).Append('|');
            }
            return sb.ToString();
        }
    }
}
