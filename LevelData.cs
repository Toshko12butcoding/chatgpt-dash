using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChatGPTDash;

internal enum PlayerMode
{
    Wave,
    Cube,
    Ship,
    Spider
}

internal enum LevelObjectType
{
    Block,
    Spike,
    Gate,
    ColorTrigger,
    ModePortal
}

internal enum IconStyle
{
    Pulse,
    Prism,
    Star,
    Orb
}

internal enum EditorTool
{
    Select,
    Block,
    Spike,
    Gate,
    Color,
    Wave,
    Cube,
    Ship,
    Spider
}

internal sealed class LevelData
{
    public int SchemaVersion { get; set; } = 1;
    public string Name { get; set; } = "Untitled Level";
    public string Creator { get; set; } = "Player";
    public float Length { get; set; } = 6200;
    public PlayerMode StartMode { get; set; } = PlayerMode.Wave;
    public float StartY { get; set; } = 400;
    public string BackgroundColor { get; set; } = "#0B1022";
    public string TrailColor { get; set; } = "#38DFFF";
    public List<LevelObject> Objects { get; set; } = new();

    public LevelData Clone()
    {
        return JsonSerializer.Deserialize<LevelData>(JsonSerializer.Serialize(this, JsonOptions), JsonOptions)
               ?? new LevelData();
    }

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public void Validate()
    {
        if (SchemaVersion != 1) throw new InvalidDataException("This level uses an unsupported ChatGPT Dash level format.");
        if (string.IsNullOrWhiteSpace(Name)) Name = "Untitled Level";
        Name = Name.Trim();
        if (Name.Length > 60) Name = Name[..60];
        if (string.IsNullOrWhiteSpace(Creator)) Creator = "Player";
        if (Creator.Length > 40) Creator = Creator[..40];
        Length = Math.Clamp(Length, 1800, 30000);
        StartY = Math.Clamp(StartY, 100, 700);
        if (!TryColor(BackgroundColor, out _)) BackgroundColor = "#0B1022";
        if (!TryColor(TrailColor, out _)) TrailColor = "#38DFFF";
        Objects ??= new List<LevelObject>();
        if (Objects.Count > 2500) throw new InvalidDataException("A level can contain at most 2,500 objects.");
        Objects.RemoveAll(o => o is null || o.X < 0 || o.X > Length || o.Width <= 0 || o.Height <= 0);
        foreach (LevelObject obj in Objects)
        {
            obj.X = Math.Clamp(obj.X, 0, Length);
            obj.Y = Math.Clamp(obj.Y, 45, 755);
            obj.Width = Math.Clamp(obj.Width, 18, 600);
            obj.Height = Math.Clamp(obj.Height, 18, 700);
            if (obj.Type == LevelObjectType.ColorTrigger && !TryColor(obj.Value, out _)) obj.Value = TrailColor;
            if (obj.Type == LevelObjectType.ModePortal && !Enum.TryParse<PlayerMode>(obj.Value, true, out _)) obj.Value = "Wave";
        }
    }

    public static bool TryColor(string? value, out Color color)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                color = ColorTranslator.FromHtml(value);
                return true;
            }
        }
        catch { }
        color = Color.Empty;
        return false;
    }
}

internal sealed class LevelObject
{
    public LevelObjectType Type { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; } = 64;
    public float Height { get; set; } = 64;
    public string Value { get; set; } = "";
}

internal sealed class PlayerSettings
{
    public IconStyle IconStyle { get; set; } = IconStyle.Pulse;
    public string IconColor { get; set; } = "#EAFBFF";
    public string TrailColor { get; set; } = "";
}

internal sealed record LevelEntry(LevelData Level, string Path, bool IsBuiltIn);
