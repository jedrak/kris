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
                if (lines[i].Trim().Length == 0 || lines[i].TrimStart().StartsWith("@")) continue;
                foreach (char c in lines[i]) air.Append(c == ' ' ? ' ' : '.');
                air.Append('\n');
            }
            var result = new System.Text.StringBuilder(text.TrimEnd('\n'));
            for (int n = 0; n < layers; n++) result.Append("\n---\n").Append(air);
            return result.ToString();
        }

        /// <summary>Puts a product type line in front of a level, e.g. Typed("A=eggs B=milk", text).</summary>
        public static string Typed(string types, string text) => "@" + types + "\n" + text;

        public static readonly Level[] All =
        {
            new Level
            {
                Name = "1. Warm-up",
                Hint = "Walk into the flour to push it into the bag, then press Enter to run the stress test.",
                Text = Typed("A=flour", WithAir(
                    ".........\n" +
                    ".p.......\n" +
                    "...AA....\n" +
                    "...AA....\n" +
                    ".........\n" +
                    "....tt...\n" +
                    "....tt...\n" +
                    ".........")),
            },
            new Level
            {
                Name = "2. Interlock",
                Hint = "Two L-shaped products fill the bag exactly. Order matters.",
                Text = Typed("J=eggs L=spices", WithAir(
                    "............\n" +
                    ".p..........\n" +
                    "..JJJ...L...\n" +
                    "..J...LLL...\n" +
                    "............\n" +
                    "............\n" +
                    "....tttt....\n" +
                    "....tttt....\n" +
                    "............")),
            },
            new Level
            {
                Name = "3. Off the counter",
                Hint = "Walk into the counter to climb it, then push the eggs off into the bag, on top of the flour.",
                Text = Typed("A=flour B=eggs", WithAir(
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
                    "...........")),
            },
            new Level
            {
                Name = "4. Move the stack",
                Hint = "Pushing the bottom product carries the one on top of it. In the stress test, overhangs break off and fall.",
                Text = Typed("A=tools B=spices", WithAir(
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
                    "...........")),
            },
            new Level
            {
                Name = "5. Lift it",
                Hint = "Space lifts the product in front of you. Heavy milk would squash the eggs, so the eggs go on top.",
                Text = Typed("A=milk B=eggs", WithAir(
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
                    "..........")),
            },
            new Level
            {
                Name = "6. Full order",
                Hint = "Fill the bottom of the bag first, then push the long products off the counter on top.",
                Text = Typed("J=flour L=container I=spices K=milk", WithAir(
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
                    ".............")),
            },
            new Level
            {
                Name = "7. Immovable block (preview)",
                Hint = "The block can't be pushed. Pack around it.",
                Text = Typed("J=spices L=milk", WithAir(
                    "............\n" +
                    ".p..........\n" +
                    "..JJJ...L...\n" +
                    "..J...LLL...\n" +
                    "............\n" +
                    "....ttt.....\n" +
                    "....t#t.....\n" +
                    "....ttt.....\n" +
                    "............")),
            },
            new Level
            {
                Name = "8. Kitchen sink",
                Hint = "One of each type. Heavy products squash eggs, tools pierce milk, spills ruin flour, a cup catches spills.",
                Text = Typed("A=tools B=flour C=container D=spices E=eggs F=milk", WithAir(
                    // bottom layer
                    "...............\n" +
                    ".p.............\n" +
                    "...............\n" +
                    "..A..B..C......\n" +
                    "..A..B..C..ttt.\n" +
                    "...........ttt.\n" +
                    "..D..E..F......\n" +
                    "..D..E..F......\n" +
                    "...............\n" +
                    "---\n" +
                    // top layer of the bag
                    "...............\n" +
                    "...............\n" +
                    "...............\n" +
                    "...............\n" +
                    "...........ttt.\n" +
                    "...........ttt.\n" +
                    "...............\n" +
                    "...............\n" +
                    "...............")),
            },
        };
    }
}
