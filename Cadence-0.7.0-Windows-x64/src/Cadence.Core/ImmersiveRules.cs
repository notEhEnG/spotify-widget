namespace Cadence.Core;

public enum ImmersiveAction
{
    None, Back, Exit, Help, Spark, Gallery, Scene, Layout, Ink, English, Phrase, Library,
    Pin, Monitor, Smaller, Larger, Earlier, Later, BackFive, ForwardFive, BackOne,
    ForwardOne, Quieter, Louder, Mute, Next, Previous, Toggle
}

/// <summary>Platform-independent decisions shared by the WPF scene and offline tests.</summary>
public static class ImmersiveRules
{
    private static readonly string[] Sizes = ["Small", "Medium", "Large", "ExtraLarge"];
    public static double Scale(string? value) => value switch
    {
        "Small" => .82, "Large" => 1.16, "ExtraLarge" => 1.34, _ => 1
    };

    public static string Resize(string? value, int direction)
    {
        int index = Array.IndexOf(Sizes, value);
        return Sizes[Math.Clamp((index < 0 ? 1 : index) + Math.Sign(direction), 0, Sizes.Length - 1)];
    }

    public static string SizeLabel(string size) => size == "ExtraLarge" ? "Extra Large" : size;

    public static double ScrimOpacity(string scene, double brightness, double dim)
    {
        // Keep the central field below sRGB 64 even on pure white. The dimmer
        // already attenuates the backdrop, so do not count its contribution twice.
        brightness = double.IsFinite(brightness) ? Math.Clamp(brightness, 0, 1) : 0;
        dim = double.IsFinite(dim) ? Math.Clamp(dim, 0, .65) : 0;
        double strength = .81 + .042 * brightness + (scene is "Eclipse" or "Opal" or "Tide" ? .045 : 0);
        return 1 - (1 - strength) / (1 - dim);
    }

    public static string Provider(string status, bool present)
    {
        if (status.StartsWith("Searching", StringComparison.OrdinalIgnoreCase)) return "Searching";
        if (!present) return "Missing";
        foreach (string name in new[] { "Cached", "Local", "LRCLIB", "NetEase", "Lyrics.ovh", "Demo" })
            if (status.Contains(name, StringComparison.OrdinalIgnoreCase)) return name;
        return "Lyrics";
    }

    public static ImmersiveAction Shortcut(string key, bool shift = false, bool ctrl = false, bool editing = false)
    {
        if (key == "Escape") return ImmersiveAction.Back;
        if (key == "F11") return ImmersiveAction.Exit;
        if (key == "F1" && !ctrl) return ImmersiveAction.Help;
        if (editing) return ImmersiveAction.None;
        if (ctrl) return key switch
        {
            "OemPlus" or "Add" => ImmersiveAction.Larger,
            "OemMinus" or "Subtract" => ImmersiveAction.Smaller,
            _ => ImmersiveAction.None
        };
        if (shift) return key switch
        {
            "Left" => ImmersiveAction.BackOne, "Right" => ImmersiveAction.ForwardOne,
            "P" => ImmersiveAction.Previous, "M" => ImmersiveAction.Monitor,
            "OemQuestion" or "Oem2" => ImmersiveAction.Help, _ => ImmersiveAction.None
        };
        return key switch
        {
            "Left" => ImmersiveAction.BackFive, "Right" => ImmersiveAction.ForwardFive,
            "Up" => ImmersiveAction.Louder, "Down" => ImmersiveAction.Quieter,
            "Space" => ImmersiveAction.Toggle, "M" => ImmersiveAction.Mute, "N" => ImmersiveAction.Next,
            "OemOpenBrackets" or "Oem4" => ImmersiveAction.Earlier,
            "OemCloseBrackets" or "Oem6" => ImmersiveAction.Later,
            "P" => ImmersiveAction.Library, "H" => ImmersiveAction.Pin,
            "V" => ImmersiveAction.Scene, "L" => ImmersiveAction.Layout, "C" => ImmersiveAction.Ink,
            "B" => ImmersiveAction.Spark, "G" => ImmersiveAction.Gallery,
            "R" => ImmersiveAction.Phrase, "T" => ImmersiveAction.English, _ => ImmersiveAction.None
        };
    }
}
