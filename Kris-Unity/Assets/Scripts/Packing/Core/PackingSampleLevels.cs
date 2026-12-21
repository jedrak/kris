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

        /// <summary>
        /// Adds empty layers on top of a level, so the courier has room to lift products above their head.
        /// The new layers copy the shape of the top layer, as open space (not bag).
        /// </summary>
        public static string WithAir(string text, int layers = 2)
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            int start = 0;
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].TrimStart().StartsWith("---")) start = i + 1;
            var air = new System.Text.StringBuilder();
            for (int i = start; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length == 0) continue;
                foreach (char c in lines[i]) air.Append(c == ' ' ? ' ' : '.');
                air.Append('\n');
            }
            var result = new System.Text.StringBuilder(text.TrimEnd('\n'));
            for (int n = 0; n < layers; n++) result.Append("\n---\n").Append(air);
            return result.ToString();
        }

        public static readonly Level[] All =
        {
            new Level
            {
                Name = "1. Warm-up",
                Hint = "Walk into the box to push it into the bag.",
                Text = WithAir(
                    ".........\n" +
                    ".p.......\n" +
                    "...AA....\n" +
                    "...AA....\n" +
                    ".........\n" +
                    "....tt...\n" +
                    "....tt...\n" +
                    "........."),
            },
            new Level
            {
                Name = "2. Interlock",
                Hint = "Two L-shaped products fill the bag exactly. Order matters.",
                Text = WithAir(
                    "............\n" +
                    ".p..........\n" +
                    "..JJJ...L...\n" +
                    "..J...LLL...\n" +
                    "............\n" +
                    "............\n" +
                    "....tttt....\n" +
                    "....tttt....\n" +
                    "............"),
            },
            new Level
            {
                Name = "3. Off the counter",
                Hint = "Walk into the grey counter to climb it, then push the box off into the bag.",
                Text = WithAir(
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
                    "..........."),
            },
            new Level
            {
                Name = "4. Move the stack",
                Hint = "Pushing the bottom product carries the one on top of it.",
                Text = WithAir(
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
                    "..........."),
            },
            new Level
            {
                Name = "5. Lift it",
                Hint = "Space lifts the product in front of you. Carry it to the bag and press Space again to put it on top.",
                Text = WithAir(
                    // bottom layer
                    "..........\n" +
                    ".p........\n" +
                    "..AA......\n" +
                    "..AA...tt.\n" +
                    "..BB...tt.\n" +
                    "..BB......\n" +
                    "..........\n" +
                    "---\n" +
                    // top layer of the bag
                    "..........\n" +
                    "..........\n" +
                    "..........\n" +
                    ".......tt.\n" +
                    ".......tt.\n" +
                    "..........\n" +
                    ".........."),
            },
            new Level
            {
                Name = "6. Full order",
                Hint = "Fill the bottom of the bag first, then push the long products off the counter on top.",
                Text = WithAir(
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
                    "............."),
            },
            new Level
            {
                Name = "7. Immovable block (preview)",
                Hint = "The grey block can't be pushed. Pack around it.",
                Text = WithAir(
                    "............\n" +
                    ".p..........\n" +
                    "..JJJ...L...\n" +
                    "..J...LLL...\n" +
                    "............\n" +
                    "....ttt.....\n" +
                    "....t#t.....\n" +
                    "....ttt.....\n" +
                    "............"),
            },
        };
    }
}
