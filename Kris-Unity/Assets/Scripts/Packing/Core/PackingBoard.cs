using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Kris.Packing
{
    /// <summary>
    /// Pure game logic for sliding tetris-shaped products into a cube-shaped bag.
    /// No Unity dependency, so it can be unit tested and driven by any view.
    ///
    /// Level text format: the volume is written as horizontal layers, bottom layer first,
    /// separated by a line that starts with "---". Each layer is a top-down map: its first line
    /// is the back row (far from the camera), its last line is the front row.
    ///   ' '  void (outside the play volume)
    ///   '.'  open space outside the bag
    ///   't'  space inside the bag
    ///   '#'  immovable block
    ///   'A'..'Z'  a product cell outside the bag. Touching cells (also across layers) with the
    ///             same letter form one product.
    ///   'a'..'z' (except 't')  a product cell that starts inside the bag (same product as its upper-case letter).
    ///
    /// One product is "active" (selected by the player). With Gravity on, every other product falls until it
    /// rests on the ground, a block or another product; the active one is held where it is.
    /// </summary>
    public sealed class PackingBoard
    {
        private struct Snapshot
        {
            public List<Int3>[] ProductCells;
            public int Moves;
            public int Active;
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
        public int Moves { get; private set; }

        /// <summary>The product the player holds. It doesn't fall, and it's the one TryMove moves.</summary>
        public int Active { get; private set; }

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

            // Split into layers.
            var layers = new List<List<string>>();
            var current = new List<string>();
            foreach (string raw in text.Replace("\r", string.Empty).Split('\n'))
            {
                if (raw.TrimStart().StartsWith("---"))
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
                board.AddProduct(c, cells);
            }

            if (board.m_Products.Count == 0) throw new FormatException("Level has no products.");
            board.Settle(new List<int>());
            board.m_Initial = board.TakeSnapshot();
            return board;
        }

        private void AddProduct(char symbol, List<Int3> cells)
        {
            var product = new Product(m_Products.Count, symbol, cells);
            m_Products.Add(product);
            foreach (Int3 c in cells) m_Occupancy[c.X, c.Y, c.Z] = product.Id;
        }

        // ------------------------------------------------------------------ queries

        public bool InBounds(Int3 c) =>
            c.X >= 0 && c.Y >= 0 && c.Z >= 0 && c.X < Width && c.Y < Height && c.Z < Depth;

        public Tile TileAt(Int3 c) => InBounds(c) ? m_Tiles[c.X, c.Y, c.Z] : Tile.Void;

        /// <summary>Product id on that cell, or -1.</summary>
        public int ProductAt(Int3 c) => InBounds(c) ? m_Occupancy[c.X, c.Y, c.Z] : -1;

        /// <summary>Open space or bag space: a product may be here if no other product is.</summary>
        public bool IsFreeSpace(Int3 c)
        {
            Tile t = TileAt(c);
            return t == Tile.Open || t == Tile.Bag;
        }

        public bool IsProductPacked(int id) => m_Products[id].Cells.All(c => TileAt(c) == Tile.Bag);

        public int PackedCount => m_Products.Count(p => IsProductPacked(p.Id));

        /// <summary>Every product is fully inside the bag. This is when the stress test would start.</summary>
        public bool AllPacked => m_Products.All(p => IsProductPacked(p.Id));

        // ------------------------------------------------------------------ moving

        /// <summary>
        /// Make another product the active one. With Gravity, the product that was active is let go and falls.
        /// Can be undone when something fell.
        /// </summary>
        public MoveReport SetActive(int productId)
        {
            var report = new MoveReport { Success = false, Direction = Int3.Down, MovedProducts = new List<int>() };
            if (productId < 0 || productId >= m_Products.Count || productId == Active) return report;

            Snapshot before = TakeSnapshot();
            Active = productId;
            Settle(report.MovedProducts);
            if (report.MovedProducts.Count > 0) m_Undo.Push(before);
            report.Success = true;
            return report;
        }

        /// <summary>Drop loose products right away, e.g. after Gravity was switched on. Not added to undo.</summary>
        public void ApplyGravity() => Settle(new List<int>());

        /// <summary>Make productId active (see SetActive) and slide it. See the other overload.</summary>
        public MoveReport TryMove(int productId, Int3 dir)
        {
            if (productId < 0 || productId >= m_Products.Count) return MoveReport.Blocked(dir);
            if (productId != Active) SetActive(productId);
            return TryMove(dir);
        }

        /// <summary>
        /// Slide the active product one cell (or until blocked, with SlideUntilBlocked).
        /// With CarryStack, products stacked on top ride along. With ChainPush, products in the way are pushed
        /// (with their own stacks). The whole move is blocked if anything would hit a block, the edge of the
        /// volume, or (without ChainPush) another product. Afterwards, with Gravity, loose products fall.
        /// </summary>
        public MoveReport TryMove(Int3 dir)
        {
            List<int> group = CollectMoveGroup(Active, dir);
            if (group == null) return MoveReport.Blocked(dir);

            PushUndo();
            var moved = new List<int>();
            int steps = 0;
            do
            {
                TranslateProducts(group, dir);
                foreach (int id in group)
                    if (!moved.Contains(id)) moved.Add(id);
                steps++;
                Settle(moved);
                group = Rules.SlideUntilBlocked ? CollectMoveGroup(Active, dir) : null;
            } while (group != null);

            Moves++;
            return new MoveReport { Success = true, Direction = dir, Steps = steps, MovedProducts = moved };
        }

        /// <summary>The products one step moves (the given one first), or null if the step is blocked.</summary>
        private List<int> CollectMoveGroup(int first, Int3 dir)
        {
            var group = new List<int> { first };
            var inGroup = new HashSet<int> { first };
            int pushed = 0;
            for (int i = 0; i < group.Count; i++)
            {
                foreach (Int3 c in m_Products[group[i]].Cells)
                {
                    // Something stacked on top rides along. (Checked first, so lifting a stack doesn't count as a push.)
                    if (Rules.CarryStack)
                    {
                        int rider = ProductAt(c + Int3.Up);
                        if (rider >= 0 && !inGroup.Contains(rider))
                        {
                            inGroup.Add(rider);
                            group.Add(rider);
                        }
                    }

                    // Something in the way?
                    Int3 n = c + dir;
                    if (!IsFreeSpace(n)) return null;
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
            return group;
        }

        /// <summary>With Gravity, drops every unsupported product except the active one. Adds fallen ids to fallen.</summary>
        private void Settle(List<int> fallen)
        {
            if (!Rules.Gravity) return;
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (Product p in m_Products)
                {
                    if (p.Id == Active || !CanFall(p)) continue;
                    TranslateProducts(new List<int> { p.Id }, Int3.Down);
                    if (!fallen.Contains(p.Id)) fallen.Add(p.Id);
                    changed = true;
                }
            }
        }

        private bool CanFall(Product p)
        {
            foreach (Int3 c in p.Cells)
            {
                Int3 below = c + Int3.Down;
                if (!IsFreeSpace(below)) return false; // ground (edge of the volume), void or block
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

        private void PushUndo() => m_Undo.Push(TakeSnapshot());

        private Snapshot TakeSnapshot() => new Snapshot
        {
            ProductCells = m_Products.Select(p => new List<Int3>(p.Cells)).ToArray(),
            Moves = Moves,
            Active = Active,
        };

        private void Restore(Snapshot s)
        {
            Moves = s.Moves;
            Active = s.Active;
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

        /// <summary>A compact string of the product positions, for solvers and tests.</summary>
        public string StateKey()
        {
            var sb = new StringBuilder();
            sb.Append(Active).Append(':');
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
