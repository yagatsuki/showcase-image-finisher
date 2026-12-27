using System.IO;
using System.Text.Json;

namespace ShowcaseImageFinisher;

/// <summary>The user's choices in the settings card, persisted between runs.</summary>
public sealed class AppSettings
{
    public string ModelId { get; set; } = "isnet-general-use";
    public string FormatTag { get; set; } = "Webp";
    public string Suffix { get; set; } = "_finished";
    public bool UseCustomDir { get; set; }
    public string CustomDir { get; set; } = "";
    public bool Overwrite { get; set; }
    public bool Defringe { get; set; }
    public bool LargestSubjectOnly { get; set; }
    public int Padding { get; set; }
    // Per-side margins; null (settings saved by older versions) falls
    // back to Padding for that side.
    public int? PaddingTop { get; set; }
    public int? PaddingBottom { get; set; }
    public int? PaddingLeft { get; set; }
    public int? PaddingRight { get; set; }
    // Aspect ratio preset tag ("16:9" etc.); empty means off.
    public string AspectRatio { get; set; } = "";
    public bool FlipHorizontal { get; set; }
    public bool NearestSubjectOnly { get; set; }
    // Depth-cut allowance below the core threshold (0 to 0.30);
    // smaller cuts harder. Used by the "nearest subject only" cut.
    public double DepthBand { get; set; } = 0.14;
    // Second removal pass repairing interior transparent holes;
    // only runs on images that actually have such holes. On by
    // default; settings files saved before this option existed have
    // no value and pick the default up, while a saved false (the box
    // was unchecked once) keeps winning.
    public bool TwoPass { get; set; } = true;
    // Alpha guard tightening large semi-transparent interior
    // regions to opaque. On by default, same settings rule as above.
    public bool AlphaGuard { get; set; } = true;
    // Lossy ("size priority") output is the default; uncheck the box in
    // the UI for lossless. Settings files saved by older versions carry
    // their own value, which keeps winning over this default.
    public bool SizePriority { get; set; } = true;
    public string Theme { get; set; } = "Dark";
    public double ListFontSize { get; set; } = 12;
    public double NameColumnWidth { get; set; } = 340;
    public double SizeColumnWidth { get; set; } = 84;
    public double StatusColumnWidth { get; set; } = 360;
    public double PreviewWidth { get; set; } = 252;
    public double LogHeight { get; set; } = 76;
}

public static class SettingsStore
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShowcaseImageFinisher", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(
                    File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* a broken settings file must never block startup */ }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings));
        }
        catch { /* settings are a convenience, not worth an error dialog */ }
    }
}
