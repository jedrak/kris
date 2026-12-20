namespace Kris.Packing
{
    /// <summary>Hand-made levels for trying out the movement system. See PackingBoard for the text format.</summary>
    public static class PackingSampleLevels
    {
        public struct Level
        {
            public string Name;
            public string Hint;
            public string Text;
        }

        public static readonly Level[] All =
        {
            new Level
            {
                Name = "1. Warm-up",
                Hint = "Slide the box into the bag.",
                Text =
                    "........\n" +
                    ".AA.....\n" +
                    ".AA.....\n" +
                    "........\n" +
                    "....tt..\n" +
                    "....tt..\n" +
                    "........",
            },
            new Level
            {
                Name = "2. Interlock",
                Hint = "Two L-shaped products fill the bag exactly. Order matters.",
                Text =
                    "..........\n" +
                    ".JJJ...L..\n" +
                    ".J...LLL..\n" +
                    "..........\n" +
                    "...tttt...\n" +
                    "...tttt...\n" +
                    "..........",
            },
            new Level
            {
                Name = "3. Stack",
                Hint = "The bag is two layers tall. Lift a product with E and slide it over the bag. Pick another product (Tab) and it drops.",
                Text =
                    // bottom layer
                    "..........\n" +
                    ".AA....tt.\n" +
                    ".AA.BB.tt.\n" +
                    "....BB....\n" +
                    "..........\n" +
                    "---\n" +
                    // top layer
                    "..........\n" +
                    ".......tt.\n" +
                    ".......tt.\n" +
                    "..........\n" +
                    "..........",
            },
            new Level
            {
                Name = "4. Full order",
                Hint = "Four products, a 4x2x2 bag. Chain pushes help.",
                Text =
                    // bottom layer
                    "............\n" +
                    ".JJJ...L....\n" +
                    ".J...LLL....\n" +
                    "............\n" +
                    ".IIII.tttt..\n" +
                    "......tttt..\n" +
                    ".KKKK.......\n" +
                    "............\n" +
                    "---\n" +
                    // top layer
                    "............\n" +
                    "............\n" +
                    "............\n" +
                    "............\n" +
                    "......tttt..\n" +
                    "......tttt..\n" +
                    "............\n" +
                    "............",
            },
            new Level
            {
                Name = "5. Move the stack",
                Hint = "Moving the bottom product carries the one on top of it.",
                Text =
                    // bottom layer
                    "..........\n" +
                    ".AAA......\n" +
                    ".A....ttt.\n" +
                    "......ttt.\n" +
                    "..........\n" +
                    "---\n" +
                    // top layer
                    "..........\n" +
                    ".BBB......\n" +
                    "...B..ttt.\n" +
                    "......ttt.\n" +
                    "..........",
            },
            new Level
            {
                Name = "6. Immovable block (preview)",
                Hint = "The grey block can't be pushed. Pack around it.",
                Text =
                    "...........\n" +
                    ".JJJ...L...\n" +
                    ".J...LLL...\n" +
                    "...........\n" +
                    "...ttt.....\n" +
                    "...t#t.....\n" +
                    "...ttt.....\n" +
                    "...........",
            },
        };
    }
}
