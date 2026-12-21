using System;
using System.Collections.Generic;

namespace Kris.Packing
{
    /// <summary>
    /// Integer grid coordinate in the bag volume.
    /// X grows to the right, Y grows up, Z grows away from the camera (towards the back of the bag).
    /// </summary>
    public readonly struct Int3 : IEquatable<Int3>
    {
        public readonly int X;
        public readonly int Y;
        public readonly int Z;

        public Int3(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly Int3 Zero = new Int3(0, 0, 0);
        public static readonly Int3 Right = new Int3(1, 0, 0);
        public static readonly Int3 Left = new Int3(-1, 0, 0);
        public static readonly Int3 Up = new Int3(0, 1, 0);
        public static readonly Int3 Down = new Int3(0, -1, 0);
        public static readonly Int3 Forward = new Int3(0, 0, 1);
        public static readonly Int3 Back = new Int3(0, 0, -1);

        /// <summary>The six directions a product can slide in.</summary>
        public static readonly Int3[] Directions = { Right, Left, Up, Down, Forward, Back };

        public static Int3 operator +(Int3 a, Int3 b) => new Int3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Int3 operator -(Int3 a, Int3 b) => new Int3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Int3 operator -(Int3 a) => new Int3(-a.X, -a.Y, -a.Z);
        public static bool operator ==(Int3 a, Int3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
        public static bool operator !=(Int3 a, Int3 b) => !(a == b);

        public bool Equals(Int3 other) => this == other;
        public override bool Equals(object obj) => obj is Int3 other && this == other;
        public override int GetHashCode() => (X * 73856093) ^ (Y * 19349663) ^ (Z * 83492791);
        public override string ToString() => $"({X},{Y},{Z})";
    }

    public enum Tile
    {
        /// <summary>Outside the play volume. Nothing can enter it.</summary>
        Void,
        /// <summary>Open space outside the bag, where products wait before they are packed.</summary>
        Open,
        /// <summary>Space inside the delivery bag. Every product must end up here.</summary>
        Bag,
        /// <summary>An immovable block. Products can't enter or push it.</summary>
        Block,
    }

    /// <summary>
    /// What a product is. It has nothing to do with the product's shape and changes nothing while packing;
    /// it only matters in the stress test.
    /// </summary>
    public enum ProductType
    {
        /// <summary>Baseline product. Heavy. Goes bad if it gets wet.</summary>
        Flour,
        /// <summary>Squashed under a heavy product. Squashed eggs wet what's below them.</summary>
        Eggs,
        /// <summary>Heavy. Destroyed when it touches something pointy. Destroyed milk wets what's below it.</summary>
        Milk,
        /// <summary>Heavy and pointy.</summary>
        Tools,
        /// <summary>Light.</summary>
        Spices,
        /// <summary>A cup. Broken milk or eggs right above it spill into it, so they don't count as ruined.</summary>
        Container,
    }

    public static class ProductTypes
    {
        public static bool IsHeavy(ProductType t) => t == ProductType.Flour || t == ProductType.Milk || t == ProductType.Tools;
        public static bool IsPointy(ProductType t) => t == ProductType.Tools;
        /// <summary>Spills when it breaks.</summary>
        public static bool IsLiquid(ProductType t) => t == ProductType.Eggs || t == ProductType.Milk;

        /// <summary>Reads a type name as written in level text ("flour", "eggs", "egg", "tool", ...).</summary>
        public static bool TryParse(string text, out ProductType type)
        {
            switch (text.Trim().ToLowerInvariant())
            {
                case "flour": type = ProductType.Flour; return true;
                case "egg": case "eggs": type = ProductType.Eggs; return true;
                case "milk": type = ProductType.Milk; return true;
                case "tool": case "tools": type = ProductType.Tools; return true;
                case "spice": case "spices": type = ProductType.Spices; return true;
                case "container": case "cup": type = ProductType.Container; return true;
                default: type = ProductType.Flour; return false;
            }
        }
    }

    /// <summary>A tetris-shaped product. Its cells are absolute grid coordinates.</summary>
    public sealed class Product
    {
        public int Id { get; }
        public char Symbol { get; }
        public ProductType Type { get; }
        public List<Int3> Cells { get; }

        public Product(int id, char symbol, ProductType type, IEnumerable<Int3> cells)
        {
            Id = id;
            Symbol = symbol;
            Type = type;
            Cells = new List<Int3>(cells);
        }
    }

    /// <summary>Rules for the movement system. All of them can be changed at runtime.</summary>
    [Serializable]
    public class MoveRules
    {
        /// <summary>A pushed product pushes the products in its way, which push the ones in theirs, and so on.</summary>
        public bool ChainPush = true;

        /// <summary>Most products one step may push. 0 means no limit. Products carried on top don't count.</summary>
        public int MaxPushedProducts = 0;

        /// <summary>Pushing a product also moves every product stacked on top of it.</summary>
        public bool CarryStack = true;

        /// <summary>Products fall until something supports them.</summary>
        public bool Gravity = true;

        /// <summary>The courier can step up one level onto a product or block it can't push.</summary>
        public bool AllowClimb = true;

        /// <summary>The courier can lift the product in front of them above their head, carry it, and put it down.</summary>
        public bool AllowLift = true;
    }

    public enum MoveOutcome
    {
        Blocked,
        Walked,
        Pushed,
        Climbed,
        Lifted,
        Placed,
    }

    /// <summary>What happened on one step, so a view can react to it.</summary>
    public struct MoveReport
    {
        public MoveOutcome Outcome;
        public Int3 Direction;
        /// <summary>Products that were pushed or carried, then those that fell.</summary>
        public List<int> MovedProducts;
        /// <summary>How many levels the courier fell after the step.</summary>
        public int PlayerFall;

        public bool Success => Outcome != MoveOutcome.Blocked;

        public static MoveReport Blocked(Int3 direction) =>
            new MoveReport { Outcome = MoveOutcome.Blocked, Direction = direction, MovedProducts = new List<int>() };
    }
}
