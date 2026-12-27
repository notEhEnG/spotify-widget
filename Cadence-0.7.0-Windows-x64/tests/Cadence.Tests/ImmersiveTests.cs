using Cadence.Core;
using static Cadence.Core.ImmersiveAction;

internal static class ImmersiveTests
{
    internal static void Run()
    {
        static void Check(bool pass, string label)
        {
            if (!pass) throw new InvalidOperationException(label);
        }

        (string Key, bool Shift, bool Ctrl, ImmersiveAction Expected)[] bindings =
        [
            ("Left", false, false, BackFive), ("Right", false, false, ForwardFive),
            ("Left", true, false, BackOne), ("Right", true, false, ForwardOne),
            ("Up", false, false, Louder), ("Down", false, false, Quieter),
            ("M", false, false, Mute), ("M", true, false, ImmersiveAction.Monitor),
            ("N", false, false, Next), ("P", true, false, Previous), ("P", false, false, Library),
            ("G", false, false, Gallery), ("H", false, false, Pin), ("T", false, false, English),
            ("V", false, false, Scene), ("L", false, false, Layout), ("C", false, false, Ink),
            ("B", false, false, Spark), ("R", false, false, Phrase),
            ("OemOpenBrackets", false, false, Earlier), ("OemCloseBrackets", false, false, Later),
            ("Oem4", false, false, Earlier), ("Oem6", false, false, Later),
            ("OemMinus", false, true, Smaller), ("OemPlus", true, true, Larger),
            ("Add", false, true, Larger), ("Subtract", false, true, Smaller),
            ("OemQuestion", true, false, Help), ("F1", false, false, Help),
            ("Space", false, false, Toggle), ("Escape", false, false, Back), ("F11", false, false, Exit),
            ("P", false, true, None), ("R", true, false, None), ("Tab", false, false, None)
        ];
        foreach (var item in bindings)
        {
            Check(ImmersiveRules.Shortcut(item.Key, item.Shift, item.Ctrl) == item.Expected, "Shortcut " + item.Key);
            if (item.Key is not ("Escape" or "F11" or "F1"))
                Check(ImmersiveRules.Shortcut(item.Key, item.Shift, item.Ctrl, true) == None, "Text entry " + item.Key);
        }

        string[] sizes = ["Small", "Medium", "Large", "ExtraLarge"];
        for (int i = 0; i < sizes.Length; i++)
        {
            Check(ImmersiveRules.Resize(sizes[i], -1) == sizes[Math.Max(i - 1, 0)], "Smaller");
            Check(ImmersiveRules.Resize(sizes[i], 1) == sizes[Math.Min(i + 1, 3)], "Larger");
            if (i > 0) Check(ImmersiveRules.Scale(sizes[i]) > ImmersiveRules.Scale(sizes[i - 1]), "Scale order");
        }
        Check(ImmersiveRules.Scale("bad") == 1 && ImmersiveRules.Resize(null, 1) == "Large", "Scale fallback");
        Check(ImmersiveRules.Provider("Synced lyrics · NetEase · cached", true) == "Cached", "Source priority");
        Check(ImmersiveRules.Provider("Online lyrics are off", false) == "Missing", "Empty lyrics");

        double baseline = ImmersiveRules.ScrimOpacity("Midnight", 0, 0);
        Check(ImmersiveRules.ScrimOpacity("Midnight", 1, 0) > baseline, "Bright cover");
        foreach (var scene in new[] { "Opal", "Tide", "Eclipse" })
            Check(ImmersiveRules.ScrimOpacity(scene, 0, 0) > baseline, "Bright scene " + scene);
        Check(ImmersiveRules.ScrimOpacity("Midnight", double.NaN, double.PositiveInfinity) == baseline,
            "Invalid inputs fall back safely");
        static double Linear(double channel) => Math.Pow((channel + .055) / 1.055, 2.4);
        foreach (var scene in new[] { "Midnight", "Opal", "Eclipse", "Tide", "Afterglow", "Vinyl" })
        foreach (double dim in new[] { 0, .3, .65 })
        foreach (double light in new[] { 0, .5, 1 })
        {
            double opacity = ImmersiveRules.ScrimOpacity(scene, light, dim);
            Check(opacity is > 0 and < 1, "Scrim range");
            // Bound every channel by the lightest scrim channel on a white backdrop.
            double background = (1 - dim) * (1 - opacity) + opacity * 17 / 255;
            Check((Linear(.685) + .05) / (Linear(background) + .05) >= 4.5, "Active lyric contrast " + scene);
        }
    }
}
