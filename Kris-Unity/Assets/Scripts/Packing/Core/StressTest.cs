using System;
using System.Collections.Generic;
using System.Linq;

namespace Kris.Packing
{
    /// <summary>What happened to one cell of a product in the stress test.</summary>
    [Flags]
    public enum CellDamage
    {
        None = 0,
        /// <summary>Something spilled on it. Ruins flour.</summary>
        Wet = 1,
        /// <summary>An egg with a heavy product above it.</summary>
        Squashed = 2,
        /// <summary>Milk touching something pointy.</summary>
        Pierced = 4,
        /// <summary>Broken milk or eggs right above a container: the spill went into the cup.</summary>
        Saved = 8,
    }

    /// <summary>One cell of a product. In the stress test products break apart and every cell falls on its own.</summary>
    public sealed class StressCell
    {
        public int ProductId;
        /// <summary>Index into the product's Cells.</summary>
        public int CellIndex;
        public ProductType Type;
        public Int3 Start;
        public Int3 Position;
        /// <summary>Position after each tick of falling. Path[0] is the start; the last entry is where it rests.</summary>
        public readonly List<Int3> Path = new List<Int3>();
        public CellDamage Damage;

        public bool Broken => (Damage & (CellDamage.Squashed | CellDamage.Pierced)) != 0;

        /// <summary>The product is lost: wet flour, or broken milk or eggs that didn't spill into a container.</summary>
        public bool Ruined =>
            (Type == ProductType.Flour && (Damage & CellDamage.Wet) != 0) ||
            (Broken && (Damage & CellDamage.Saved) == 0);
    }

    public sealed class StressTestResult
    {
        public readonly List<StressCell> Cells = new List<StressCell>();
        /// <summary>How many ticks the falling took. Every cell's Path has Ticks + 1 entries.</summary>
        public int Ticks;
        /// <summary>Human readable reasons the test failed. Empty when it passed.</summary>
        public readonly List<string> Problems = new List<string>();
        /// <summary>Things worth telling the player that didn't fail the test, e.g. a spill a cup caught.</summary>
        public readonly List<string> Notes = new List<string>();
        public bool Passed => Problems.Count == 0;
    }

    /// <summary>
    /// The stress test: the bag gets shaken, products break apart into single cells and everything falls
    /// with gravity. Then, in this order:
    /// 1. Milk touching a pointy product (tools) on any side is pierced.
    /// 2. Eggs with a heavy product (flour, milk, tools) anywhere above them in the same stack are squashed.
    /// 3. Broken milk and eggs spill straight down. If a container is right below, the spill goes into the
    ///    cup: nothing gets wet and the milk or eggs are saved. Otherwise every cell below gets wet until
    ///    the drip reaches the floor, a block, an empty cell, or a container (which catches it).
    /// The test passes when every product is in the bag and no cell is ruined.
    /// It doesn't change the board.
    /// </summary>
    public static class StressTest
    {
        public static StressTestResult Run(PackingBoard board)
        {
            var result = new StressTestResult();
            var grid = new StressCell[board.Width, board.Height, board.Depth];

            foreach (Product p in board.Products)
                for (int i = 0; i < p.Cells.Count; i++)
                {
                    var cell = new StressCell { ProductId = p.Id, CellIndex = i, Type = p.Type, Start = p.Cells[i], Position = p.Cells[i] };
                    cell.Path.Add(cell.Position);
                    grid[cell.Position.X, cell.Position.Y, cell.Position.Z] = cell;
                    result.Cells.Add(cell);
                }

            // Fall one level per tick, bottom cells first so a column comes down together.
            var ordered = result.Cells.OrderBy(c => c.Position.Y).ToList();
            bool moved = true;
            while (moved)
            {
                moved = false;
                foreach (StressCell c in ordered)
                {
                    Int3 below = c.Position + Int3.Down;
                    if (board.IsFreeSpace(below) && grid[below.X, below.Y, below.Z] == null)
                    {
                        grid[c.Position.X, c.Position.Y, c.Position.Z] = null;
                        c.Position = below;
                        grid[below.X, below.Y, below.Z] = c;
                        moved = true;
                    }
                }
                if (!moved) break;
                result.Ticks++;
                foreach (StressCell c in result.Cells) c.Path.Add(c.Position);
            }

            StressCell At(Int3 p) => board.InBounds(p) ? grid[p.X, p.Y, p.Z] : null;

            // 1. Pointy things pierce milk.
            foreach (StressCell c in result.Cells)
            {
                if (c.Type != ProductType.Milk) continue;
                foreach (Int3 d in Int3.Directions)
                {
                    StressCell n = At(c.Position + d);
                    if (n != null && ProductTypes.IsPointy(n.Type)) { c.Damage |= CellDamage.Pierced; break; }
                }
            }

            // 2. Heavy things squash eggs below them.
            foreach (StressCell c in result.Cells)
            {
                if (c.Type != ProductType.Eggs) continue;
                for (StressCell above = At(c.Position + Int3.Up); above != null; above = At(above.Position + Int3.Up))
                    if (ProductTypes.IsHeavy(above.Type)) { c.Damage |= CellDamage.Squashed; break; }
            }

            // 3. Spills.
            foreach (StressCell c in result.Cells)
            {
                if (!c.Broken || !ProductTypes.IsLiquid(c.Type)) continue;
                StressCell below = At(c.Position + Int3.Down);
                if (below != null && below.Type == ProductType.Container) { c.Damage |= CellDamage.Saved; continue; }
                for (; below != null; below = At(below.Position + Int3.Down))
                {
                    if (below.Type == ProductType.Container) break; // the cup catches the drip
                    below.Damage |= CellDamage.Wet;
                }
            }

            // Verdict, one line per product.
            foreach (Product p in board.Products)
            {
                string name = $"{p.Type} ({p.Symbol})";
                if (!board.IsProductPacked(p.Id)) { result.Problems.Add($"{name} is not in the bag"); continue; }
                List<StressCell> cells = result.Cells.Where(c => c.ProductId == p.Id).ToList();
                if (!cells.Any(c => c.Ruined))
                {
                    if (cells.Any(c => (c.Damage & CellDamage.Saved) != 0)) result.Notes.Add($"{name} broke, but spilled into the cup");
                    continue;
                }
                if (cells.Any(c => c.Broken && (c.Damage & CellDamage.Saved) == 0))
                    result.Problems.Add(p.Type == ProductType.Milk ? $"{name} was pierced and spilled" : $"{name} got squashed");
                else
                    result.Problems.Add($"{name} got wet");
            }
            return result;
        }
    }
}
