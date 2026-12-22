using System.Text.Json;
using System.Windows.Forms;

namespace VoiceTyper;

record Option(string Label, string Value);
// Speed and Accuracy go from 1 to 4.
record Model(string Name, string Size, string Note, string File, int Speed, int Accuracy);

record Hotkey(uint Modifiers, Keys Key)
{
    static readonly (string Name, uint Flag)[] Names = [("Ctrl", 2), ("Alt", 1), ("Shift", 4), ("Win", 8)];

    public override string ToString()
    {
        var key = Key is >= Keys.D0 and <= Keys.D9 ? Key.ToString()[1..] : Key.ToString();
        return string.Join("+", Names.Where(n => (Modifiers & n.Flag) != 0).Select(n => n.Name).Append(key));
    }

    public static Hotkey? Parse(string text)
    {
        var parts = text.Split('+');
        var modifiers = 0u;
        foreach (var part in parts[..^1])
        {
            var flag = Names.FirstOrDefault(n => n.Name == part).Flag;
            if (flag == 0) return null;
            modifiers |= flag;
        }
        var key = parts[^1] is [>= '0' and <= '9'] ? "D" + parts[^1] : parts[^1];
        return Enum.TryParse<Keys>(key, out var parsed) ? new Hotkey(modifiers, parsed) : null;
    }
}

class Settings
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceTyper");
    static readonly string FilePath = Path.Combine(Folder, "settings.json");
    const string DefaultHotkey = "Ctrl+Alt+V";

    public static readonly Model[] Models =
    [
        new("Tiny", "32 MB", "For slow PCs", "ggml-tiny-q5_1.bin", 4, 1),
        new("Base", "60 MB", "Good for most people", "ggml-base-q5_1.bin", 3, 2),
        new("Small", "190 MB", "Fewer mistakes", "ggml-small-q5_1.bin", 2, 3),
        new("Large v3 Turbo", "575 MB", "For fast PCs", "ggml-large-v3-turbo-q5_0.bin", 1, 4),
    ];

    public static readonly Option[] Languages =
    [
        new("Auto-detect", "auto"), new("English", "en"), new("Polish", "pl"), new("German", "de"), new("Spanish", "es"),
        new("French", "fr"), new("Italian", "it"), new("Portuguese", "pt"), new("Dutch", "nl"), new("Ukrainian", "uk"),
        new("Russian", "ru"), new("Turkish", "tr"), new("Japanese", "ja"),
    ];

    public string Model { get; set; } = Models[1].File;
    public string Language { get; set; } = "auto";
    public string Hotkey { get; set; } = DefaultHotkey;
    public string Microphone { get; set; } = ""; // empty means the Windows default
    public bool Translate { get; set; }
    public bool CopyOnly { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public double PauseSeconds { get; set; } = 1.5;

    public static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            if (Models.All(m => m.File != s.Model)) s.Model = Models[1].File;
            if (VoiceTyper.Hotkey.Parse(s.Hotkey) is null) s.Hotkey = DefaultHotkey;
            if (Languages.All(l => l.Value != s.Language)) s.Language = "auto";
            s.PauseSeconds = Math.Clamp(s.PauseSeconds, 0.5, 5);
            return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return new Settings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
    }
}
