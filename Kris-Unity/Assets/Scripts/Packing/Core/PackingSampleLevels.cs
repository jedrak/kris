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
                Hint = "Walk into the box to push it into the bag.",
                Text =
                    ".........\n" +
                    ".p.......\n" +
                    "...AA....\n" +
                    "...AA....\n" +
                    ".........\n" +
                    "....tt...\n" +
                    "....tt...\n" +
                    ".........",
            },
            new Level
            {
                Name = "2. Interlock",
                Hint = "Two L-shaped products fill the bag exactly. Order matters.",
                Text =
                    "............\n" +
                    ".p..........\n" +
                    "..JJJ...L...\n" +
                    "..J...LLL...\n" +
                    "............\n" +
                    "............\n" +
                    "....tttt....\n" +
                    "....tttt....\n" +
                    "............",
            },
            new Level
            {
                Name = "3. Off the counter",
                Hint = "Walk into the grey counter to climb it, then push the box off into the bag.",
                Text =
                    // bottom layer
                    "...........\n" +
                    ".p.........\n" +
                    ".....###tt.\n" +
                    ".AA..###tt.\n" +
                    ".AA........\n" +
                    "...........\n" +
                    "...........\n" +
                    "---\n" +
                    // top layer
                    "...........\n" +
                    "...........\n" +
                    "......BBtt.\n" +
                    "......BBtt.\n" +
                    "...........\n" +
                    "...........\n" +
                    "...........",
            },
            new Level
            {
                Name = "4. Move the stack",
                Hint = "Pushing the bottom product carries the one on top of it.",
                Text =
                    // bottom layer
                    "...........\n" +
                    ".p.........\n" +
                    "..AAA..ttt.\n" +
                    "..A....ttt.\n" +
                    "...........\n" +
                    "---\n" +
                    // top layer
                    "...........\n" +
                    "...........\n" +
                    "..BBB..ttt.\n" +
                    "....B..ttt.\n" +
                    "...........",
            },
            new Level
            {
                Name = "5. Full order",
                Hint = "Fill the bottom of the bag first, then push the long products off the counter on top.",
                Text =
                    // bottom layer
                    ".............\n" +
                    ".............\n" +
                    ".............\n" +
                    ".............\n" +
                    "..#####tttt..\n" +
                    "..#####tttt..\n" +
                    ".............\n" +
                    ".......JJJL..\n" +
                    ".......JLLL..\n" +
                    ".p...........\n" +
                    ".............\n" +
                    "---\n" +
                    // top layer
                    ".............\n" +
                    ".............\n" +
                    ".............\n" +
                    ".............\n" +
                    "...IIIItttt..\n" +
                    "...KKKKtttt..\n" +
                    ".............\n" +
                    ".............\n" +
                    ".............\n" +
                    ".............\n" +
                    ".............",
            },
            new Level
            {
                Name = "6. Immovable block (preview)",
                Hint = "The grey block can't be pushed. Pack around it.",
                Text =
                    "............\n" +
                    ".p..........\n" +
                    "..JJJ...L...\n" +
                    "..J...LLL...\n" +
                    "............\n" +
                    "....ttt.....\n" +
                    "....t#t.....\n" +
                    "....ttt.....\n" +
                    "............",
            },
        };
    }
}
