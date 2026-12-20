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

    /// <summary>A tetris-shaped product. Its cells are absolute grid coordinates.</summary>
    public sealed class Product
    {
        public int Id { get; }
        public char Symbol { get; }
        public List<Int3> Cells { get; }

        public Product(int id, char symbol, IEnumerable<Int3> cells)
        {
            Id = id;
            Symbol = symbol;
            Cells = new List<Int3>(cells);
        }
    }

    /// <summary>Rules for the movement system. All of them can be changed at runtime.</summary>
    [Serializable]
    public class MoveRules
    {
        /// <summary>A moved product pushes the products in its way, which push the ones in theirs, and so on.</summary>
        public bool ChainPush = true;

        /// <summary>Most products one move may push, not counting the moved one. 0 means no limit.</summary>
        public int MaxPushedProducts = 0;

        /// <summary>One key press slides the product until it hits something, instead of one cell.</summary>
        public bool SlideUntilBlocked = false;

        /// <summary>Products that aren't selected fall until something supports them.
        /// The selected product is held in place, so it can be lifted and carried over the bag.</summary>
        public bool Gravity = true;

        /// <summary>Moving a product also moves every product stacked on top of it.</summary>
        public bool CarryStack = true;
    }

    /// <summary>What happened on one move, so a view can animate it.</summary>
    public struct MoveReport
    {
        public bool Success;
        public Int3 Direction;
        /// <summary>How many single-cell steps were made (more than 1 only with SlideUntilBlocked).</summary>
        public int Steps;
        /// <summary>The selected product first, then every product it pushed or carried, then those that fell.</summary>
        public List<int> MovedProducts;

        public static MoveReport Blocked(Int3 direction) =>
            new MoveReport { Success = false, Direction = direction, MovedProducts = new List<int>() };
    }
}
