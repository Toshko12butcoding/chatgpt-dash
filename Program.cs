using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Media;
using System.Text.Json;

namespace ChatGPTDash;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new DashForm());
    }
}

internal enum AppScreen { Home, Levels, MyLevels, Editor, Customize, Playing, Paused, Crashed, Won }

internal sealed class DashForm : Form
{
    private const float PlayerX = 255f;
    private const float WorldSpeed = 360f;
    private const float PlayerSize = 18f;
    private const float GroundY = 700f;
    private const float CeilingY = 100f;
    private const string DownloadUrl = "https://github.com/Toshko12butcoding/chatgpt-dash/releases/latest/download/ChatGPTDash-Main-Levels.zip";
    private const string LevelExtension = ".cgdash.json";

    private readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    private readonly Random random = new();
    private readonly Dictionary<string, RectangleF> buttons = new();
    private readonly List<LevelEntry> levels = new();
    private readonly List<TrailPoint> trail = new();
    private readonly HashSet<LevelObject> firedTriggers = new();
    private readonly List<Spark> sparks = new();
    private readonly Font small = new("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font body = new("Segoe UI", 13f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font title = new("Segoe UI", 66f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font h2 = new("Segoe UI", 31f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font tiny = new("Segoe UI", 9f, FontStyle.Bold, GraphicsUnit.Pixel);

    private AppScreen screen = AppScreen.Home;
    private AppScreen pauseReturn = AppScreen.Playing;
    private AppScreen editorExitScreen = AppScreen.Levels;
    private LevelData currentLevel = new();
    private PlayerSettings settings = new();
    private string? currentPath;
    private bool editingBuiltIn;
    private bool playtest;
    private bool holding;
    private bool pressEdge;
    private bool grounded;
    private bool gravityFlipped;
    private bool soundOn = true;
    private EditorTool editorTool = EditorTool.Select;
    private LevelObject? selectedObject;
    private bool draggingObject;
    private float editorScroll;
    private int levelScroll;
    private float distance;
    private float playerY;
    private float playerVelocity;
    private float flash;
    private Color trailColor = Color.FromArgb(56, 223, 255);
    private Color iconColor = Color.FromArgb(234, 251, 255);
    private PlayerMode currentMode;

    public DashForm()
    {
        Text = "ChatGPT Dash";
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(1120, 700);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(7, 10, 23);
        DoubleBuffered = true;
        KeyPreview = true;
        Icon = SystemIcons.Application;

        LoadSettings();
        LoadLevels();
        timer.Tick += (_, _) => TickFrame();
        timer.Start();
        KeyDown += HandleKeyDown;
        KeyUp += HandleKeyUp;
        MouseDown += HandleMouseDown;
        MouseUp += HandleMouseUp;
        MouseMove += HandleMouseMove;
        MouseWheel += HandleMouseWheel;
        Deactivate += (_, _) =>
        {
            holding = false;
            if (screen == AppScreen.Playing) PauseGame();
        };
        FormClosed += (_, _) => SaveSettings();
    }

    private static string UserRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChatGPTDash");
    private static string UserLevelsDirectory => Path.Combine(UserRoot, "Levels");
    private static string SettingsPath => Path.Combine(UserRoot, "settings.json");

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                settings = JsonSerializer.Deserialize<PlayerSettings>(File.ReadAllText(SettingsPath), LevelData.JsonOptions) ?? new PlayerSettings();
        }
        catch { settings = new PlayerSettings(); }
        iconColor = ReadColor(settings.IconColor, Color.FromArgb(234, 251, 255));
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(UserRoot);
            settings.IconColor = ColorTranslator.ToHtml(iconColor);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, LevelData.JsonOptions));
        }
        catch { }
    }

    private void LoadLevels()
    {
        levels.Clear();
        AddLevelFiles(Path.Combine(AppContext.BaseDirectory, "Levels"), true);
        if (!levels.Any(entry => entry.IsBuiltIn)) AddEmbeddedLevels();
        AddLevelFiles(UserLevelsDirectory, false);
        if (levels.Count == 0) levels.Add(new LevelEntry(CreateBlankLevel(), "", false));
    }

    private void AddEmbeddedLevels()
    {
        var assembly = typeof(DashForm).Assembly;
        foreach (string resourceName in assembly.GetManifestResourceNames()
                     .Where(name => name.EndsWith(LevelExtension, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using Stream? stream = assembly.GetManifestResourceStream(resourceName);
                if (stream is null) continue;
                using StreamReader reader = new(stream);
                LevelData? level = JsonSerializer.Deserialize<LevelData>(reader.ReadToEnd(), LevelData.JsonOptions);
                if (level is null) continue;
                level.Validate();
                levels.Add(new LevelEntry(level, "", true));
            }
            catch { }
        }
    }

    private void AddLevelFiles(string directory, bool builtIn)
    {
        if (!Directory.Exists(directory)) return;
        try
        {
            foreach (string path in Directory.GetFiles(directory, "*" + LevelExtension).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    LevelData? level = JsonSerializer.Deserialize<LevelData>(File.ReadAllText(path), LevelData.JsonOptions);
                    if (level is null) continue;
                    level.Validate();
                    levels.Add(new LevelEntry(level, path, builtIn));
                }
                catch { }
            }
        }
        catch { }
    }

    private static LevelData CreateBlankLevel() => new()
    {
        Name = "Untitled Level",
        Creator = "Player",
        Length = 6200,
        StartMode = PlayerMode.Wave,
        StartY = 400,
        BackgroundColor = "#0B1022",
        TrailColor = "#38DFFF"
    };

    private void StartLevel(LevelData level, string? path, bool isBuiltIn, bool isPlaytest)
    {
        currentLevel = level.Clone();
        currentPath = path;
        editingBuiltIn = isBuiltIn;
        playtest = isPlaytest;
        currentLevel.Validate();
        distance = 0;
        playerY = currentLevel.StartY;
        playerVelocity = 0;
        grounded = (currentLevel.StartMode is PlayerMode.Cube or PlayerMode.Spider) && playerY >= GroundY - 80;
        gravityFlipped = false;
        holding = false;
        pressEdge = false;
        firedTriggers.Clear();
        trail.Clear();
        sparks.Clear();
        currentMode = currentLevel.StartMode;
        trailColor = ReadColor(settings.TrailColor, ReadColor(currentLevel.TrailColor, Color.FromArgb(56, 223, 255)));
        screen = AppScreen.Playing;
        Focus();
    }

    private void BeginNewEditor(AppScreen returnTo = AppScreen.Levels)
    {
        string? levelName = PromptLevelName("My First Level", "Create and save level");
        if (levelName is null) return;
        currentLevel = CreateBlankLevel();
        currentLevel.Name = levelName[..Math.Min(60, levelName.Length)];
        editingBuiltIn = false;
        playtest = false;
        selectedObject = null;
        editorScroll = 0;
        editorTool = EditorTool.Select;
        editorExitScreen = returnTo;
        try
        {
            Directory.CreateDirectory(UserLevelsDirectory);
            currentPath = GetAvailableLevelPath(currentLevel.Name);
            WriteLevelToFile(currentPath);
            LoadLevels();
        }
        catch (Exception ex)
        {
            currentPath = null;
            MessageBox.Show(this, "The level editor opened, but the new level could not be saved yet. Use Save to choose a file location.\n\n" + ex.Message,
                "ChatGPT Dash", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        screen = AppScreen.Editor;
        Focus();
    }

    private void OpenLevel()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "Open a ChatGPT Dash level",
            Filter = "ChatGPT Dash level (*.cgdash.json)|*.cgdash.json|JSON level (*.json)|*.json|All files (*.*)|*.*",
            InitialDirectory = Directory.Exists(UserLevelsDirectory) ? UserLevelsDirectory : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            LevelData level = JsonSerializer.Deserialize<LevelData>(File.ReadAllText(dialog.FileName), LevelData.JsonOptions)
                              ?? throw new InvalidDataException("The selected file does not contain a level.");
            level.Validate();
            currentLevel = level;
            currentPath = dialog.FileName;
            editingBuiltIn = false;
            selectedObject = null;
            screen = AppScreen.Editor;
            Focus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not open this level. Check the file format and try again.\n\n" + ex.Message,
                "ChatGPT Dash", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveLevel()
    {
        string? target = !editingBuiltIn && !string.IsNullOrWhiteSpace(currentPath) ? currentPath : null;
        if (target is null)
        {
            Directory.CreateDirectory(UserLevelsDirectory);
            using SaveFileDialog dialog = new()
            {
                Title = "Save a shareable ChatGPT Dash level",
                Filter = "ChatGPT Dash level (*.cgdash.json)|*.cgdash.json|JSON file (*.json)|*.json",
                DefaultExt = "cgdash.json",
                AddExtension = false,
                InitialDirectory = UserLevelsDirectory,
                FileName = SafeFileName(currentLevel.Name) + LevelExtension
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            target = dialog.FileName;
        }
        try
        {
            WriteLevelToFile(target);
            LoadLevels();
            MessageBox.Show(this, "Level saved. Share the .cgdash.json file so someone else can open, edit, and play it.",
                "ChatGPT Dash", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not save this level.\n\n" + ex.Message, "ChatGPT Dash", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void WriteLevelToFile(string target)
    {
        currentLevel.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, JsonSerializer.Serialize(currentLevel, LevelData.JsonOptions));
        currentPath = target;
        editingBuiltIn = false;
    }

    private void AutoSaveLevel()
    {
        if (screen != AppScreen.Editor || editingBuiltIn || string.IsNullOrWhiteSpace(currentPath)) return;
        try
        {
            WriteLevelToFile(currentPath);
            LoadLevels();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not autosave this level. Use Save to choose a different location.\n\n" + ex.Message,
                "ChatGPT Dash", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private string GetAvailableLevelPath(string name)
    {
        string safeName = SafeFileName(name);
        string path = Path.Combine(UserLevelsDirectory, safeName + LevelExtension);
        for (int copy = 2; File.Exists(path); copy++)
            path = Path.Combine(UserLevelsDirectory, safeName + " (" + copy + ")" + LevelExtension);
        return path;
    }

    private static string SafeFileName(string name)
    {
        string invalid = new(Path.GetInvalidFileNameChars());
        string safe = new string(name.Select(ch => invalid.Contains(ch) ? '-' : ch).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "Untitled-Level" : safe;
    }

    private string? PromptLevelName(string initialName, string buttonText)
    {
        using Form dialog = new()
        {
            Text = "Name your level",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(390, 125),
            MinimizeBox = false,
            MaximizeBox = false
        };
        TextBox box = new() { Text = initialName, Left = 18, Top = 18, Width = 350, MaxLength = 60 };
        Button ok = new() { Text = buttonText, Left = 236, Top = 63, Width = 132, DialogResult = DialogResult.OK };
        dialog.Controls.Add(box);
        dialog.Controls.Add(ok);
        dialog.AcceptButton = ok;
        dialog.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        return dialog.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(box.Text)
            ? box.Text.Trim()[..Math.Min(60, box.Text.Trim().Length)]
            : null;
    }

    private void RenameLevel()
    {
        string? name = PromptLevelName(currentLevel.Name, "Save name");
        if (name is null) return;
        currentLevel.Name = name;
        AutoSaveLevel();
    }

    private LevelEntry[] UserLevelEntries() => levels
        .Where(entry => !entry.IsBuiltIn && !string.IsNullOrWhiteSpace(entry.Path))
        .OrderBy(entry => entry.Level.Name, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private void DownloadLevels()
    {
        try { Process.Start(new ProcessStartInfo(DownloadUrl) { UseShellExecute = true }); }
        catch { MessageBox.Show(this, "Open the ChatGPT Dash GitHub Releases page to download the main level pack.", "ChatGPT Dash"); }
    }

    private void PauseGame()
    {
        if (screen != AppScreen.Playing) return;
        pauseReturn = AppScreen.Playing;
        screen = AppScreen.Paused;
        holding = false;
    }

    private void RestartLevel() => StartLevel(currentLevel, currentPath, editingBuiltIn, playtest);

    private void TickFrame()
    {
        float dt = Math.Min(0.035f, timer.Interval / 1000f);
        flash = Math.Max(0, flash - dt * 1.7f);
        if (screen == AppScreen.Playing)
        {
            distance += WorldSpeed * dt;
            TriggerObjects();
            float previousPlayerY = playerY;
            UpdatePlayer(dt);
            AddTrailPoint();
            CheckCollisions(previousPlayerY);
            if (screen == AppScreen.Playing && distance >= currentLevel.Length) FinishLevel();
        }
        if (screen is AppScreen.Crashed or AppScreen.Playing)
        {
            foreach (Spark spark in sparks) spark.Update(dt);
            sparks.RemoveAll(s => s.Life <= 0);
        }
        Invalidate();
    }

    private void UpdatePlayer(float dt)
    {
        switch (currentMode)
        {
            case PlayerMode.Wave:
                // Equal forward and vertical speed make the two wave directions meet at a right angle.
                playerY += (holding ? -WorldSpeed : WorldSpeed) * dt;
                break;
            case PlayerMode.Cube:
                if (pressEdge && grounded)
                {
                    playerVelocity = -570f;
                    grounded = false;
                }
                playerVelocity += 1550f * dt;
                playerY += playerVelocity * dt;
                if (playerY >= GroundY - PlayerSize)
                {
                    playerY = GroundY - PlayerSize;
                    playerVelocity = 0;
                    grounded = true;
                }
                else grounded = false;
                if (playerY <= CeilingY + PlayerSize) { playerY = CeilingY + PlayerSize; playerVelocity = Math.Max(0, playerVelocity); }
                break;
            case PlayerMode.Ship:
                playerVelocity += (holding ? -780f : 930f) * dt;
                playerVelocity = Math.Clamp(playerVelocity, -470f, 470f);
                playerY += playerVelocity * dt;
                break;
            case PlayerMode.Spider:
                if (pressEdge)
                {
                    gravityFlipped = !gravityFlipped;
                    playerVelocity = 0;
                    playerY = gravityFlipped ? CeilingY + PlayerSize : GroundY - PlayerSize;
                    grounded = true;
                }
                else
                {
                    playerVelocity += (gravityFlipped ? -1900f : 1900f) * dt;
                    playerY += playerVelocity * dt;
                    if (gravityFlipped && playerY <= CeilingY + PlayerSize)
                    {
                        playerY = CeilingY + PlayerSize;
                        playerVelocity = 0;
                        grounded = true;
                    }
                    else if (!gravityFlipped && playerY >= GroundY - PlayerSize)
                    {
                        playerY = GroundY - PlayerSize;
                        playerVelocity = 0;
                        grounded = true;
                    }
                    else grounded = false;
                }
                break;
        }
        pressEdge = false;
    }

    private void TriggerObjects()
    {
        foreach (LevelObject obj in currentLevel.Objects)
        {
            if (firedTriggers.Contains(obj) || distance < obj.X) continue;
            if (obj.Type == LevelObjectType.ColorTrigger)
            {
                trailColor = ReadColor(obj.Value, trailColor);
                firedTriggers.Add(obj);
            }
            else if (obj.Type == LevelObjectType.ModePortal && Enum.TryParse(obj.Value, true, out PlayerMode newMode))
            {
                currentMode = newMode;
                playerVelocity = 0;
                grounded = false;
                gravityFlipped = false;
                if (currentMode is PlayerMode.Cube or PlayerMode.Spider)
                {
                    playerY = GroundY - PlayerSize;
                    grounded = true;
                }
                firedTriggers.Add(obj);
            }
        }
    }

    private void AddTrailPoint()
    {
        trail.Add(new TrailPoint(distance, playerY));
        if (trail.Count > 72) trail.RemoveAt(0);
    }

    private void CheckCollisions(float previousPlayerY)
    {
        if ((currentMode is PlayerMode.Wave or PlayerMode.Ship) && (playerY < CeilingY + PlayerSize || playerY > GroundY - PlayerSize))
        {
            Crash();
            return;
        }
        if (currentMode == PlayerMode.Spider && (playerY < CeilingY + PlayerSize - 2 || playerY > GroundY - PlayerSize + 2))
        {
            Crash();
            return;
        }
        foreach (LevelObject obj in currentLevel.Objects)
        {
            float screenX = PlayerX + obj.X - distance;
            if (Math.Abs(screenX - PlayerX) > obj.Width * 0.5f + PlayerSize) continue;
            switch (obj.Type)
            {
                case LevelObjectType.Block:
                    float blockTop = obj.Y - obj.Height * 0.5f;
                    float blockBottom = obj.Y + obj.Height * 0.5f;
                    bool overlapsBlock = playerY + PlayerSize > blockTop && playerY - PlayerSize < blockBottom;
                    if (!overlapsBlock) break;
                    // Cube blocks are platforms: a downward landing on the top is safe and
                    // leaves the player grounded so they can jump again from the block.
                    if (currentMode == PlayerMode.Cube && playerVelocity >= 0 && previousPlayerY + PlayerSize <= blockTop + 2f)
                    {
                        playerY = blockTop - PlayerSize;
                        playerVelocity = 0;
                        grounded = true;
                        break;
                    }
                    Crash();
                    return;
                case LevelObjectType.Spike:
                    float nx = Math.Abs(PlayerX - screenX) / Math.Max(1f, obj.Width * 0.5f);
                    float spikeHalf = Math.Max(0, 1f - nx) * obj.Height * 0.5f;
                    if (Math.Abs(playerY - obj.Y) < spikeHalf + PlayerSize * 0.5f) { Crash(); return; }
                    break;
                case LevelObjectType.Gate:
                    float gapTop = obj.Y - obj.Height * 0.5f;
                    float gapBottom = obj.Y + obj.Height * 0.5f;
                    if (playerY - PlayerSize < gapTop || playerY + PlayerSize > gapBottom) { Crash(); return; }
                    break;
            }
        }
    }

    private void Crash()
    {
        if (screen != AppScreen.Playing) return;
        screen = AppScreen.Crashed;
        holding = false;
        flash = 0.8f;
        if (soundOn) SystemSounds.Hand.Play();
        for (int i = 0; i < 32; i++)
        {
            double a = random.NextDouble() * Math.PI * 2;
            float speed = 80 + random.NextSingle() * 300;
            sparks.Add(new Spark(PlayerX, playerY, (float)Math.Cos(a) * speed, (float)Math.Sin(a) * speed, random.Next(3, 8), 0.8f + random.NextSingle()));
        }
    }

    private void FinishLevel()
    {
        screen = AppScreen.Won;
        holding = false;
        if (soundOn) SystemSounds.Asterisk.Play();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        buttons.Clear();
        DrawBackground(g, ClientSize.Width, ClientSize.Height);
        switch (screen)
        {
            case AppScreen.Home: DrawHome(g); break;
            case AppScreen.Levels: DrawLevels(g); break;
            case AppScreen.MyLevels: DrawMyLevels(g); break;
            case AppScreen.Editor: DrawEditor(g); break;
            case AppScreen.Customize: DrawCustomize(g); break;
            case AppScreen.Playing: DrawGame(g); break;
            case AppScreen.Paused: DrawGame(g); DrawPause(g); break;
            case AppScreen.Crashed: DrawGame(g); DrawCrash(g); break;
            case AppScreen.Won: DrawGame(g); DrawWin(g); break;
        }
        if (flash > 0) using (SolidBrush b = new(Color.FromArgb((int)(flash * 75), 255, 74, 113))) g.FillRectangle(b, ClientRectangle);
    }

    private void DrawBackground(Graphics g, float w, float h)
    {
        Color baseColor = screen is AppScreen.Playing or AppScreen.Paused or AppScreen.Crashed or AppScreen.Won
            ? ReadColor(currentLevel.BackgroundColor, Color.FromArgb(10, 15, 33))
            : Color.FromArgb(9, 14, 31);
        using (var b = new LinearGradientBrush(new RectangleF(0, 0, w, h), baseColor, Color.FromArgb(4, 7, 18), 90f)) g.FillRectangle(b, 0, 0, w, h);
        using (var glow = new SolidBrush(Color.FromArgb(24, 0, 211, 255))) g.FillEllipse(glow, w * .52f, -h * .38f, w * .67f, h * .72f);
        using (var glow = new SolidBrush(Color.FromArgb(17, 146, 84, 255))) g.FillEllipse(glow, -w * .36f, h * .59f, w * .75f, h * .64f);
        DrawGrid(g, w, h);
    }

    private void DrawGrid(Graphics g, float w, float h)
    {
        using Pen thin = new(Color.FromArgb(17, 90, 139, 195), 1f);
        using Pen bold = new(Color.FromArgb(28, 93, 177, 235), 1f);
        float shift = screen is AppScreen.Playing or AppScreen.Paused ? distance * .25f % 46 : 0;
        for (float x = -46 + shift; x < w; x += 46) g.DrawLine(((int)((x - shift) / 46) % 4 == 0) ? bold : thin, x, 0, x, h);
        for (float y = 16; y < h; y += 46) g.DrawLine(((int)(y / 46) % 4 == 0) ? bold : thin, 0, y, w, y);
    }

    private void DrawHome(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        Pill(g, "CREATE  ·  PLAY  ·  SHARE", 60, 42, 230, 34, Color.FromArgb(34, 41, 186, 218));
        using (var b = new SolidBrush(Color.FromArgb(247, 241, 248, 255))) g.DrawString("ChatGPT", title, b, 60, h * .17f);
        using (var b = new SolidBrush(Color.FromArgb(250, 54, 220, 255))) g.DrawString("Dash", title, b, 60, h * .17f + 84);
        using (Pen p = new(Color.FromArgb(160, 62, 224, 255), 2f)) g.DrawLine(p, 64, h * .17f + 174, 326, h * .17f + 174);
        using (var b = new SolidBrush(Color.FromArgb(184, 181, 202, 228)))
            g.DrawString("A rhythm playground with a level editor.\nBuild a level, share its file, and play it your way.", body, b, 66, h * .17f + 196);
        DrawIcon(g, new PointF(343, h * .60f), 72, PlayerMode.Wave, iconColor, settings.IconStyle);

        float cardX = w * .55f, cardY = h * .13f, cardW = w * .39f, cardH = h * .74f;
        Glass(g, new RectangleF(cardX, cardY, cardW, cardH), Color.FromArgb(190, 10, 18, 38), Color.FromArgb(70, 99, 174, 211));
        using (var b = new SolidBrush(Color.FromArgb(130, 170, 192, 219))) g.DrawString("JUMP BACK IN", small, b, cardX + 30, cardY + 27);
        using (var b = new SolidBrush(Color.FromArgb(247, 232, 245, 255))) g.DrawString(levels.Count > 0 ? levels[0].Level.Name : "First Run", h2, b, cardX + 29, cardY + 49);
        using (var b = new SolidBrush(Color.FromArgb(135, 166, 188, 213))) g.DrawString("16-bit rhythm. Your levels. Your icons.", body, b, cardX + 31, cardY + 93);
        float bx = cardX + 28, bw = cardW - 56, bh = 49, by = cardY + 143;
        float step = Math.Min(62, (cardH - 143 - 20 - bh) / 6f);
        Button(g, "HomePlay", "PLAY MAIN LEVEL", new RectangleF(bx, by, bw, bh), true);
        Button(g, "HomeLevels", "LEVEL LIBRARY", new RectangleF(bx, by + step, bw, bh), false);
        Button(g, "HomeYourLevels", "YOUR LEVELS", new RectangleF(bx, by + step * 2, bw, bh), false);
        Button(g, "HomeEditor", "CREATE A LEVEL", new RectangleF(bx, by + step * 3, bw, bh), false);
        Button(g, "HomeOpen", "OPEN A LEVEL FILE", new RectangleF(bx, by + step * 4, bw, bh), false);
        Button(g, "HomeCustomize", "CUSTOMIZE ICON + TRAIL", new RectangleF(bx, by + step * 5, bw, bh), false);
        Button(g, "HomeDownload", "DOWNLOAD MAIN LEVELS", new RectangleF(bx, by + step * 6, bw, bh), false);
        using (var b = new SolidBrush(Color.FromArgb(108, 157, 181, 207))) g.DrawString("Space / click to rise in Wave mode  ·  M sound", tiny, b, 65, h - 43);
    }

    private void DrawLevels(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        PageHeader(g, "LEVEL LIBRARY", "Five main levels plus your community levels. Use ← / → or the side buttons to browse.");
        const int visibleCards = 3;
        int maxStart = Math.Max(0, levels.Count - visibleCards);
        levelScroll = Math.Clamp(levelScroll, 0, maxStart);
        float cardTop = 188, cardHeight = Math.Min(366, h - 330);
        float regionX = 94, regionWidth = w - 188, gap = 18;
        float cardWidth = (regionWidth - gap * (visibleCards - 1)) / visibleCards;
        int lastVisible = Math.Min(levels.Count, levelScroll + visibleCards);
        Pill(g, $"{levelScroll + 1}–{lastVisible}  /  {levels.Count}", w / 2 - 62, 145, 124, 25, Color.FromArgb(34, 65, 183, 221));
        for (int slot = 0; slot < visibleCards; slot++)
        {
            int index = levelScroll + slot;
            if (index >= levels.Count) break;
            LevelEntry entry = levels[index];
            RectangleF card = new(regionX + slot * (cardWidth + gap), cardTop, cardWidth, cardHeight);
            Glass(g, card, Color.FromArgb(166, 13, 23, 45), Color.FromArgb(57, 113, 170, 210));
            Pill(g, entry.IsBuiltIn ? "MAIN LEVEL" : "COMMUNITY", card.X + 17, card.Y + 17, entry.IsBuiltIn ? 106 : 112, 24, Color.FromArgb(39, 43, 205, 230));
            Pill(g, (index + 1).ToString("00"), card.Right - 51, card.Y + 17, 34, 24, Color.FromArgb(30, 116, 144, 188));
            using (var b = new SolidBrush(Color.FromArgb(244, 232, 245, 255))) g.DrawString(entry.Level.Name, body, b, card.X + 19, card.Y + 69);
            using (var b = new SolidBrush(Color.FromArgb(133, 164, 186, 210))) g.DrawString("By " + entry.Level.Creator, tiny, b, card.X + 20, card.Y + 96);
            Pill(g, "START  " + entry.Level.StartMode.ToString().ToUpperInvariant(), card.X + 18, card.Y + 138, Math.Min(card.Width - 36, 152), 27, Color.FromArgb(34, 47, 215, 164));
            using (var b = new SolidBrush(Color.FromArgb(154, 174, 195, 220)))
                g.DrawString(entry.Level.Objects.Count + " objects  ·  " + entry.Level.Length.ToString("0") + " units", tiny, b, card.X + 20, card.Y + 184);
            float actionWidth = (card.Width - 52) / 2;
            float actionY = card.Bottom - 65;
            Button(g, "EditLevel" + index, "EDIT", new RectangleF(card.X + 18, actionY, actionWidth, 43), false);
            Button(g, "PlayLevel" + index, "PLAY", new RectangleF(card.X + 34 + actionWidth, actionY, actionWidth, 43), true);
        }
        Button(g, "LevelsPrev", "‹", new RectangleF(31, cardTop + cardHeight / 2 - 27, 48, 54), false);
        Button(g, "LevelsNext", "›", new RectangleF(w - 79, cardTop + cardHeight / 2 - 27, 48, 54), false);
        Button(g, "LevelsBack", "BACK", new RectangleF(72, ClientSize.Height - 84, 118, 44), false);
        Button(g, "LevelsOpen", "OPEN LEVEL FILE", new RectangleF(212, ClientSize.Height - 84, 188, 44), false);
        Button(g, "LevelsNew", "NEW LEVEL", new RectangleF(414, ClientSize.Height - 84, 150, 44), false);
        Button(g, "LevelsMy", "YOUR LEVELS", new RectangleF(580, ClientSize.Height - 84, 164, 44), false);
        Button(g, "LevelsDownload", "DOWNLOAD MAIN LEVEL PACK", new RectangleF(w - 356, ClientSize.Height - 84, 284, 44), true);
        using (var b = new SolidBrush(Color.FromArgb(96, 151, 174, 199))) g.DrawString("Share levels by sending the .cgdash.json file. Open it to edit or play.", tiny, b, 72, ClientSize.Height - 111);
    }

    private void DrawMyLevels(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        LevelEntry[] mine = UserLevelEntries();
        PageHeader(g, "YOUR LEVELS", "Saved in %LOCALAPPDATA%\\ChatGPTDash\\Levels. Your edits autosave here.");
        const int visibleCards = 3;
        int maxStart = Math.Max(0, mine.Length - visibleCards);
        levelScroll = Math.Clamp(levelScroll, 0, maxStart);

        if (mine.Length == 0)
        {
            RectangleF empty = new(w / 2 - 260, 220, 520, 200);
            Glass(g, empty, Color.FromArgb(140, 13, 23, 45), Color.FromArgb(48, 113, 170, 210));
            using (var b = new SolidBrush(Color.FromArgb(245, 232, 245, 255))) g.DrawString("No saved levels yet", h2, b, empty.X + 32, empty.Y + 38);
            using (var b = new SolidBrush(Color.FromArgb(140, 164, 186, 210))) g.DrawString("Choose Create a Level. Name it, and it will appear here.", body, b, empty.X + 34, empty.Y + 105);
        }
        else
        {
            float cardTop = 188, cardHeight = Math.Min(366, h - 330);
            float regionX = 94, regionWidth = w - 188, gap = 18;
            float cardWidth = (regionWidth - gap * (visibleCards - 1)) / visibleCards;
            int lastVisible = Math.Min(mine.Length, levelScroll + visibleCards);
            Pill(g, $"{levelScroll + 1}–{lastVisible}  /  {mine.Length}", w / 2 - 62, 145, 124, 25, Color.FromArgb(34, 65, 183, 221));
            for (int slot = 0; slot < visibleCards; slot++)
            {
                int mineIndex = levelScroll + slot;
                if (mineIndex >= mine.Length) break;
                LevelEntry entry = mine[mineIndex];
                int index = levels.IndexOf(entry);
                RectangleF card = new(regionX + slot * (cardWidth + gap), cardTop, cardWidth, cardHeight);
                Glass(g, card, Color.FromArgb(166, 13, 23, 45), Color.FromArgb(57, 113, 170, 210));
                Pill(g, "YOUR LEVEL", card.X + 17, card.Y + 17, 106, 24, Color.FromArgb(39, 43, 205, 230));
                using (var b = new SolidBrush(Color.FromArgb(244, 232, 245, 255))) g.DrawString(entry.Level.Name, body, b, card.X + 19, card.Y + 69);
                using (var b = new SolidBrush(Color.FromArgb(133, 164, 186, 210))) g.DrawString("By " + entry.Level.Creator, tiny, b, card.X + 20, card.Y + 96);
                Pill(g, "START  " + entry.Level.StartMode.ToString().ToUpperInvariant(), card.X + 18, card.Y + 138, Math.Min(card.Width - 36, 152), 27, Color.FromArgb(34, 47, 215, 164));
                using (var b = new SolidBrush(Color.FromArgb(154, 174, 195, 220)))
                    g.DrawString(entry.Level.Objects.Count + " objects  ·  " + entry.Level.Length.ToString("0") + " units", tiny, b, card.X + 20, card.Y + 184);
                float actionWidth = (card.Width - 52) / 2;
                float actionY = card.Bottom - 65;
                Button(g, "MyEdit" + index, "EDIT", new RectangleF(card.X + 18, actionY, actionWidth, 43), false);
                Button(g, "MyPlay" + index, "PLAY", new RectangleF(card.X + 34 + actionWidth, actionY, actionWidth, 43), true);
            }
            Button(g, "MyLevelsPrev", "‹", new RectangleF(31, cardTop + cardHeight / 2 - 27, 48, 54), false);
            Button(g, "MyLevelsNext", "›", new RectangleF(w - 79, cardTop + cardHeight / 2 - 27, 48, 54), false);
        }
        Button(g, "MyLevelsBack", "BACK", new RectangleF(72, h - 84, 118, 44), false);
        Button(g, "MyLevelsOpen", "OPEN LEVEL FILE", new RectangleF(212, h - 84, 188, 44), false);
        Button(g, "MyLevelsNew", "NEW LEVEL", new RectangleF(414, h - 84, 150, 44), true);
    }

    private void DrawEditor(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        string saveHint = editingBuiltIn ? "Save to create your copy." : "Edits autosave to Your Levels.";
        PageHeader(g, "LEVEL EDITOR", currentLevel.Name + "   ·   Click to place, drag to move, right-click to remove.   ·   " + saveHint);
        string[] labels = ["SELECT", "BLOCK", "SPIKE", "GATE", "COLOR", "WAVE", "CUBE", "SHIP", "SPIDER"];
        EditorTool[] tools = [EditorTool.Select, EditorTool.Block, EditorTool.Spike, EditorTool.Gate, EditorTool.Color, EditorTool.Wave, EditorTool.Cube, EditorTool.Ship, EditorTool.Spider];
        for (int i = 0; i < tools.Length; i++)
        {
            float x = 26 + i * 65;
            Button(g, "Tool" + tools[i], labels[i], new RectangleF(x, 90, 61, 38), editorTool == tools[i]);
        }
        float actionX = 26 + tools.Length * 65 + 15;
        Button(g, "EditorRename", "NAME", new RectangleF(actionX, 90, 66, 38), false);
        Button(g, "EditorSave", "SAVE", new RectangleF(actionX + 72, 90, 66, 38), false);
        Button(g, "EditorOpen", "OPEN", new RectangleF(actionX + 144, 90, 66, 38), false);
        Button(g, "EditorPlay", "PLAYTEST", new RectangleF(actionX + 216, 90, 90, 38), true);
        Button(g, "EditorBack", "DONE", new RectangleF(actionX + 312, 90, 66, 38), false);

        RectangleF canvas = EditorCanvas;
        Glass(g, canvas, Color.FromArgb(196, 8, 14, 31), Color.FromArgb(65, 92, 175, 215));
        GraphicsState clip = g.Save();
        g.SetClip(canvas);
        DrawEditorGrid(g, canvas);
        float sy = canvas.Height / 800f;
        float floor = canvas.Y + GroundY * sy;
        float ceiling = canvas.Y + CeilingY * sy;
        using (var p = new Pen(Color.FromArgb(100, 69, 220, 255), 1.3f)) { g.DrawLine(p, canvas.Left, floor, canvas.Right, floor); g.DrawLine(p, canvas.Left, ceiling, canvas.Right, ceiling); }
        DrawEditorFinish(g, canvas);
        foreach (LevelObject obj in currentLevel.Objects.OrderBy(o => o.X)) DrawEditorObject(g, canvas, obj, ReferenceEquals(obj, selectedObject));
        float startX = canvas.X + (PlayerX - editorScroll) * EditorScaleX;
        using (var p = new Pen(Color.FromArgb(180, 77, 255, 195), 2f)) g.DrawLine(p, startX, canvas.Y, startX, canvas.Bottom);
        Pill(g, "START  " + currentLevel.StartMode.ToString().ToUpperInvariant(), canvas.X + 14, canvas.Y + 13, 154, 28, Color.FromArgb(40, 47, 215, 164));
        g.Restore(clip);
        using (var b = new SolidBrush(Color.FromArgb(134, 168, 191, 215))) g.DrawString("Arrows / wheel: scroll   ·   1–9: select tool   ·   Ctrl+S: save   ·   F5: playtest", tiny, b, 38, canvas.Bottom + 18);
        Button(g, "EditorStartMode", "START: " + currentLevel.StartMode.ToString().ToUpperInvariant(), new RectangleF(38, h - 57, 158, 36), false);
        Button(g, "EditorLengthDown", "LENGTH −", new RectangleF(210, h - 57, 92, 36), false);
        using (var b = new SolidBrush(Color.FromArgb(190, 207, 224, 242))) g.DrawString(currentLevel.Length.ToString("0") + " units", body, b, 313, h - 51);
        Button(g, "EditorLengthUp", "LENGTH +", new RectangleF(410, h - 57, 92, 36), false);
    }

    private RectangleF EditorCanvas => new(35, 145, ClientSize.Width - 70, ClientSize.Height - 255);
    private float EditorScaleX => Math.Max(.28f, EditorCanvas.Width / 1120f);

    private void DrawEditorGrid(Graphics g, RectangleF canvas)
    {
        GraphicsState state = g.Save();
        g.SetClip(canvas);
        using Pen p = new(Color.FromArgb(25, 99, 157, 200), 1f);
        float sx = EditorScaleX, sy = canvas.Height / 800f;
        for (float wx = 0; wx <= currentLevel.Length; wx += 100)
        {
            float x = canvas.X + (wx - editorScroll) * sx;
            if (x >= canvas.Left && x <= canvas.Right) g.DrawLine(p, x, canvas.Top, x, canvas.Bottom);
        }
        for (float y = 0; y <= 800; y += 50)
        {
            float py = canvas.Y + y * sy;
            g.DrawLine(p, canvas.Left, py, canvas.Right, py);
        }
        g.Restore(state);
    }

    private void DrawEditorObject(Graphics g, RectangleF canvas, LevelObject obj, bool selected)
    {
        float sx = EditorScaleX, sy = canvas.Height / 800f;
        float x = canvas.X + (obj.X - editorScroll) * sx;
        float y = canvas.Y + obj.Y * sy;
        float ow = obj.Width * sx, oh = obj.Height * sy;
        if (x < canvas.Left - 100 || x > canvas.Right + 100) return;
        DrawLevelObject(g, obj, x, y, ow, oh, trailColor, selected, canvas.Y + CeilingY * sy, canvas.Y + GroundY * sy);
    }

    private void DrawEditorFinish(Graphics g, RectangleF canvas)
    {
        float x = canvas.X + (currentLevel.Length - editorScroll) * EditorScaleX;
        if (x < canvas.Left || x > canvas.Right) return;
        using var p = new Pen(Color.FromArgb(170, 112, 255, 197), 2f);
        g.DrawLine(p, x, canvas.Top, x, canvas.Bottom);
        using var b = new SolidBrush(Color.FromArgb(190, 143, 255, 208));
        g.DrawString("FINISH", tiny, b, x - 25, canvas.Top + 8);
    }

    private void DrawCustomize(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        PageHeader(g, "ICON + TRAIL STUDIO", "Choose a player style and colors. Color triggers can change the trail during a level.");
        string[] labels = ["PULSE", "PRISM", "STAR", "ORB"];
        IconStyle[] styles = [IconStyle.Pulse, IconStyle.Prism, IconStyle.Star, IconStyle.Orb];
        float cardW = 220, gap = 24, x0 = (w - (cardW * 4 + gap * 3)) / 2;
        for (int i = 0; i < styles.Length; i++)
        {
            RectangleF r = new(x0 + i * (cardW + gap), 215, cardW, 245);
            Glass(g, r, Color.FromArgb(142, 12, 21, 43), Color.FromArgb(64, 106, 170, 206));
            DrawIcon(g, new PointF(r.X + r.Width / 2, r.Y + 102), 72, PlayerMode.Cube, iconColor, styles[i]);
            using (var b = new SolidBrush(Color.FromArgb(227, 233, 244, 255))) g.DrawString(labels[i], body, b, r.X + 84, r.Y + 163);
            Button(g, "Icon" + styles[i], styles[i] == settings.IconStyle ? "SELECTED" : "USE STYLE", new RectangleF(r.X + 20, r.Bottom - 54, r.Width - 40, 38), styles[i] == settings.IconStyle);
        }
        float panelY = 505;
        Glass(g, new RectangleF(w / 2 - 270, panelY, 540, 133), Color.FromArgb(125, 12, 20, 40), Color.FromArgb(60, 103, 163, 205));
        Button(g, "IconColor", "PICK ICON COLOR", new RectangleF(w / 2 - 245, panelY + 30, 210, 45), false);
        using (var b = new SolidBrush(iconColor)) g.FillEllipse(b, w / 2 - 14, panelY + 40, 24, 24);
        Button(g, "TrailColor", "PICK TRAIL COLOR", new RectangleF(w / 2 + 20, panelY + 30, 210, 45), false);
        using (var b = new SolidBrush(ReadColor(settings.TrailColor, Color.FromArgb(56, 223, 255)))) g.FillEllipse(b, w / 2 + 251, panelY + 40, 24, 24);
        Button(g, "CustomizeBack", "DONE", new RectangleF(w / 2 - 70, h - 78, 140, 44), true);
    }

    private void DrawGame(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        float sy = h / 800f;
        float ceiling = CeilingY * sy, floor = GroundY * sy;
        using (var p = new Pen(Color.FromArgb(77, 58, 224, 255), 1.4f)) { g.DrawLine(p, 0, ceiling, w, ceiling); g.DrawLine(p, 0, floor, w, floor); }
        foreach (LevelObject obj in currentLevel.Objects) DrawGameObject(g, obj, sy, w);
        DrawTrail(g, sy);
        DrawPlayer(g, new PointF(PlayerX, playerY * sy), currentMode, iconColor, settings.IconStyle, holding, sy);
        DrawGameHud(g, w, h);
        if (screen == AppScreen.Crashed) foreach (Spark spark in sparks) spark.Draw(g);
    }

    private void DrawGameObject(Graphics g, LevelObject obj, float scale, float viewportWidth)
    {
        float x = PlayerX + obj.X - distance;
        if (x < -obj.Width - 30 || x > viewportWidth + obj.Width + 30) return;
        float y = obj.Y * scale;
        float ow = obj.Width * scale, oh = obj.Height * scale;
        DrawLevelObject(g, obj, x, y, ow, oh, trailColor, false, CeilingY * scale, GroundY * scale);
    }

    private void DrawLevelObject(Graphics g, LevelObject obj, float x, float y, float width, float height, Color accent, bool selected, float ceiling, float floor)
    {
        Color edge = selected ? Color.FromArgb(255, 255, 228, 113) : Color.FromArgb(240, accent.R, accent.G, accent.B);
        switch (obj.Type)
        {
            case LevelObjectType.Block:
                RectangleF block = new(x - width / 2, y - height / 2, width, height);
                using (var fill = new LinearGradientBrush(block, Color.FromArgb(255, 18, 48, 83), Color.FromArgb(255, 22, 111, 143), 45f)) g.FillRectangle(fill, block);
                using (var glow = new Pen(Color.FromArgb(50, edge), 9f)) g.DrawRectangle(glow, block.X, block.Y, block.Width, block.Height);
                using (var p = new Pen(edge, selected ? 3f : 2f)) g.DrawRectangle(p, block.X, block.Y, block.Width, block.Height);
                break;
            case LevelObjectType.Spike:
                PointF[] spike = [new(x - width / 2, y + height / 2), new(x, y - height / 2), new(x + width / 2, y + height / 2)];
                using (var b = new SolidBrush(Color.FromArgb(210, 26, 72, 107))) g.FillPolygon(b, spike);
                using (var p = new Pen(edge, selected ? 3f : 2f)) g.DrawPolygon(p, spike);
                break;
            case LevelObjectType.Gate:
                float gapTop = y - height / 2, gapBottom = y + height / 2;
                RectangleF top = new(x - width / 2, ceiling, width, Math.Max(0, gapTop - ceiling));
                RectangleF bottom = new(x - width / 2, gapBottom, width, Math.Max(0, floor - gapBottom));
                using (var b = new SolidBrush(Color.FromArgb(220, 18, 57, 91))) { if (top.Height > 0) g.FillRectangle(b, top); if (bottom.Height > 0) g.FillRectangle(b, bottom); }
                using (var p = new Pen(edge, selected ? 3f : 2f))
                {
                    if (top.Height > 0) g.DrawRectangle(p, top.X, top.Y, top.Width, top.Height);
                    if (bottom.Height > 0) g.DrawRectangle(p, bottom.X, bottom.Y, bottom.Width, bottom.Height);
                }
                break;
            case LevelObjectType.ColorTrigger:
                Color trigger = ReadColor(obj.Value, accent);
                using (var p = new Pen(Color.FromArgb(54, trigger), 12f)) g.DrawEllipse(p, x - 22, y - 22, 44, 44);
                using (var p = new Pen(trigger, 3f)) g.DrawEllipse(p, x - 15, y - 15, 30, 30);
                using (var b = new SolidBrush(trigger)) g.FillEllipse(b, x - 6, y - 6, 12, 12);
                break;
            case LevelObjectType.ModePortal:
                PlayerMode mode = Enum.TryParse(obj.Value, true, out PlayerMode parsed) ? parsed : PlayerMode.Wave;
                Color portal = ModeColor(mode);
                using (var p = new Pen(Color.FromArgb(50, portal), 12f)) g.DrawEllipse(p, x - width / 2, y - height / 2, width, height);
                using (var p = new Pen(portal, selected ? 4f : 3f)) g.DrawEllipse(p, x - width / 2, y - height / 2, width, height);
                DrawIcon(g, new PointF(x, y), Math.Min(28, width * .65f), mode, portal, IconStyle.Prism);
                break;
        }
    }

    private void DrawTrail(Graphics g, float scale)
    {
        if (trail.Count < 2) return;
        for (int i = 1; i < trail.Count; i++)
        {
            TrailPoint a = trail[i - 1], b = trail[i];
            float ax = PlayerX + a.WorldX - distance, bx = PlayerX + b.WorldX - distance;
            int alpha = 18 + (int)(210f * i / trail.Count);
            using var p = new Pen(Color.FromArgb(alpha, trailColor), 1.2f + 5.2f * i / trail.Count);
            g.DrawLine(p, ax, a.Y * scale, bx, b.Y * scale);
        }
    }

    private void DrawPlayer(Graphics g, PointF center, PlayerMode mode, Color color, IconStyle style, bool input, float scale)
    {
        Color glowColor = Color.FromArgb(70, color.R, color.G, color.B);
        using (var p = new Pen(glowColor, 14f * scale)) g.DrawEllipse(p, center.X - 12 * scale, center.Y - 12 * scale, 24 * scale, 24 * scale);
        if (mode == PlayerMode.Wave)
        {
            PointF[] points = input
                ? [new(center.X - 15 * scale, center.Y + 12 * scale), new(center.X + 16 * scale, center.Y), new(center.X - 15 * scale, center.Y - 12 * scale)]
                : [new(center.X - 15 * scale, center.Y - 12 * scale), new(center.X + 16 * scale, center.Y), new(center.X - 15 * scale, center.Y + 12 * scale)];
            using var b = new SolidBrush(color); g.FillPolygon(b, points);
            using var p = new Pen(Color.White, 1.5f * scale); g.DrawPolygon(p, points);
            DrawIconAccent(g, center, 18 * scale, style, color, scale);
        }
        else if (mode == PlayerMode.Cube)
        {
            RectangleF r = new(center.X - 14 * scale, center.Y - 14 * scale, 28 * scale, 28 * scale);
            using (var b = new SolidBrush(color)) g.FillRectangle(b, r);
            using (var p = new Pen(Color.White, 1.6f * scale)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            DrawIconAccent(g, center, 18 * scale, style, Color.FromArgb(13, 34, 57), scale);
        }
        else if (mode == PlayerMode.Ship)
        {
            PointF[] ship = [new(center.X - 16 * scale, center.Y + 10 * scale), new(center.X + 18 * scale, center.Y), new(center.X - 16 * scale, center.Y - 10 * scale), new(center.X - 8 * scale, center.Y)];
            using (var b = new SolidBrush(color)) g.FillPolygon(b, ship);
            using (var p = new Pen(Color.White, 1.5f * scale)) g.DrawPolygon(p, ship);
            using var flame = new Pen(Color.FromArgb(225, 255, 181, 77), 3f * scale); g.DrawLine(flame, center.X - 17 * scale, center.Y, center.X - 24 * scale, center.Y);
        }
        else
        {
            for (int i = 0; i < 4; i++)
            {
                float a = (float)(Math.PI * 2 * i / 4 + Math.PI / 4);
                using var p = new Pen(color, 2.4f * scale);
                float x1 = center.X + MathF.Cos(a) * 8 * scale, y1 = center.Y + MathF.Sin(a) * 8 * scale;
                float x2 = center.X + MathF.Cos(a) * 20 * scale, y2 = center.Y + MathF.Sin(a) * 20 * scale;
                float x3 = center.X + MathF.Cos(a + .45f) * 25 * scale, y3 = center.Y + MathF.Sin(a + .45f) * 25 * scale;
                g.DrawLine(p, x1, y1, x2, y2); g.DrawLine(p, x2, y2, x3, y3);
            }
            using var b = new SolidBrush(color); g.FillEllipse(b, center.X - 9 * scale, center.Y - 9 * scale, 18 * scale, 18 * scale);
            using var p2 = new Pen(Color.White, 1.3f * scale); g.DrawEllipse(p2, center.X - 9 * scale, center.Y - 9 * scale, 18 * scale, 18 * scale);
            DrawIconAccent(g, center, 11 * scale, style, Color.FromArgb(13, 34, 57), scale);
        }
    }

    private void DrawIcon(Graphics g, PointF center, float size, PlayerMode mode, Color color, IconStyle style)
        => DrawPlayer(g, center, mode, color, style, true, size / 56f);

    private void DrawIconAccent(Graphics g, PointF c, float size, IconStyle style, Color accent, float scale)
    {
        float s = size * .38f;
        using Pen p = new(accent, 1.3f * scale);
        switch (style)
        {
            case IconStyle.Prism:
                PointF[] diamond = [new(c.X, c.Y - s), new(c.X + s, c.Y), new(c.X, c.Y + s), new(c.X - s, c.Y)];
                g.DrawPolygon(p, diamond);
                break;
            case IconStyle.Star:
                PointF[] star = new PointF[10];
                for (int i = 0; i < 10; i++) { float a = (float)(-Math.PI / 2 + i * Math.PI / 5); float r = i % 2 == 0 ? s : s * .43f; star[i] = new PointF(c.X + MathF.Cos(a) * r, c.Y + MathF.Sin(a) * r); }
                g.DrawPolygon(p, star);
                break;
            case IconStyle.Orb:
                g.DrawEllipse(p, c.X - s * .72f, c.Y - s * .72f, s * 1.44f, s * 1.44f);
                break;
            default:
                g.DrawLine(p, c.X - s, c.Y, c.X + s, c.Y);
                g.DrawLine(p, c.X, c.Y - s, c.X, c.Y + s);
                break;
        }
    }

    private void DrawGameHud(Graphics g, float w, float h)
    {
        Pill(g, currentLevel.Name.ToUpperInvariant(), 24, 20, Math.Min(280, 100 + currentLevel.Name.Length * 8), 31, Color.FromArgb(120, 9, 15, 32));
        Pill(g, ModeLabel(currentMode), w - 176, 20, 152, 31, Color.FromArgb(120, 9, 15, 32));
        float pct = Math.Clamp(distance / currentLevel.Length, 0, 1);
        RectangleF bar = new(24, 65, w - 48, 4);
        using (var b = new SolidBrush(Color.FromArgb(44, 94, 124, 159))) g.FillRectangle(b, bar);
        using (var b = new LinearGradientBrush(bar, Color.FromArgb(42, 219, 255), Color.FromArgb(148, 112, 255), 0f)) g.FillRectangle(b, bar.X, bar.Y, bar.Width * pct, bar.Height);
        using (var b = new SolidBrush(Color.FromArgb(221, 226, 242, 255))) g.DrawString((pct * 100).ToString("0") + "%", tiny, b, w - 58, 78);
        using (var b = new SolidBrush(Color.FromArgb(112, 159, 181, 207))) g.DrawString("HOLD TO RISE   ·   RELEASE TO DIVE   ·   ESC PAUSE", tiny, b, 24, h - 34);
    }

    private void DrawPause(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        Overlay(g);
        RectangleF box = new(w / 2 - 205, h / 2 - 115, 410, 230);
        Glass(g, box, Color.FromArgb(246, 12, 20, 40), Color.FromArgb(104, 78, 225, 255));
        using (var b = new SolidBrush(Color.White)) g.DrawString("PAUSED", h2, b, box.X + 35, box.Y + 32);
        using (var b = new SolidBrush(Color.FromArgb(170, 180, 198, 220))) g.DrawString("Take a breath, then get back in the rhythm.", body, b, box.X + 37, box.Y + 88);
        Button(g, "Resume", "RESUME", new RectangleF(box.X + 35, box.Bottom - 70, box.Width - 70, 43), true);
        if (playtest) Button(g, "BackEditor", "RETURN TO EDITOR  ·  E", new RectangleF(box.X + 85, box.Bottom + 17, box.Width - 170, 34), false);
    }

    private void DrawCrash(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        Overlay(g);
        RectangleF box = new(w / 2 - 235, h / 2 - 155, 470, 310);
        Glass(g, box, Color.FromArgb(246, 13, 20, 41), Color.FromArgb(96, 77, 221, 255));
        Pill(g, "RUN ENDED", box.X + 30, box.Y + 24, 99, 27, Color.FromArgb(46, 67, 213, 247));
        using (var b = new SolidBrush(Color.FromArgb(248, 242, 248, 255))) g.DrawString("OUT OF RHYTHM", h2, b, box.X + 31, box.Y + 67);
        using (var b = new SolidBrush(Color.FromArgb(156, 177, 196, 222))) g.DrawString(currentLevel.Name + "  ·  " + (distance / currentLevel.Length * 100).ToString("0") + "%", body, b, box.X + 34, box.Y + 118);
        Button(g, "Retry", "TRY AGAIN  ·  R", new RectangleF(box.X + 30, box.Y + 169, box.Width - 60, 44), true);
        if (playtest) Button(g, "BackEditor", "RETURN TO EDITOR  ·  E", new RectangleF(box.X + 85, box.Bottom + 15, box.Width - 170, 34), false);
    }

    private void DrawWin(Graphics g)
    {
        float w = ClientSize.Width, h = ClientSize.Height;
        Overlay(g);
        RectangleF box = new(w / 2 - 235, h / 2 - 168, 470, 336);
        Glass(g, box, Color.FromArgb(246, 12, 23, 40), Color.FromArgb(110, 97, 255, 186));
        Pill(g, "LEVEL CLEAR", box.X + 30, box.Y + 25, 104, 27, Color.FromArgb(43, 72, 213, 155));
        using (var b = new SolidBrush(Color.FromArgb(250, 236, 255, 246))) g.DrawString("100%", title, b, box.X + 31, box.Y + 73);
        using (var b = new SolidBrush(Color.FromArgb(166, 181, 211, 195))) g.DrawString(currentLevel.Name + " complete!", body, b, box.X + 34, box.Y + 157);
        float buttonY = box.Bottom - 58;
        Button(g, "WinHome", "MAIN MENU", new RectangleF(box.X + 24, buttonY, 120, 42), false);
        Button(g, "Retry", "PLAY AGAIN", new RectangleF(box.X + 154, buttonY, 130, 42), true);
        bool hasNextMain = editingBuiltIn && !playtest && levels.Any(entry => entry.IsBuiltIn);
        if (hasNextMain) Button(g, "WinNext", "NEXT LEVEL", new RectangleF(box.X + 294, buttonY, 152, 42), false);
        if (playtest) Button(g, "BackEditor", "RETURN TO EDITOR  ·  E", new RectangleF(box.X + 85, box.Bottom + 15, box.Width - 170, 34), false);
    }

    private void Overlay(Graphics g)
    {
        using var b = new SolidBrush(Color.FromArgb(158, 4, 7, 17));
        g.FillRectangle(b, ClientRectangle);
    }

    private void PageHeader(Graphics g, string heading, string sub)
    {
        using (var b = new SolidBrush(Color.FromArgb(246, 239, 248, 255))) g.DrawString(heading, h2, b, 46, 28);
        using (var b = new SolidBrush(Color.FromArgb(141, 171, 192, 218))) g.DrawString(sub, body, b, 49, 74);
    }

    private void Button(Graphics g, string id, string text, RectangleF r, bool primary)
    {
        buttons[id] = r;
        using GraphicsPath path = RoundedRect(r, Math.Min(12, r.Height / 2));
        Color a = primary ? Color.FromArgb(255, 36, 206, 244) : Color.FromArgb(255, 24, 45, 70);
        Color b = primary ? Color.FromArgb(255, 108, 129, 255) : Color.FromArgb(255, 38, 67, 95);
        using (var brush = new LinearGradientBrush(r, a, b, 0f)) g.FillPath(brush, path);
        using (var pen = new Pen(primary ? Color.FromArgb(185, 143, 244, 255) : Color.FromArgb(74, 117, 164, 200), 1f)) g.DrawPath(pen, path);
        using var textBrush = new SolidBrush(primary ? Color.FromArgb(255, 6, 17, 33) : Color.FromArgb(237, 222, 237, 250));
        SizeF size = g.MeasureString(text, tiny);
        g.DrawString(text, tiny, textBrush, r.X + (r.Width - size.Width) / 2, r.Y + (r.Height - size.Height) / 2);
    }

    private void Pill(Graphics g, string text, float x, float y, float w, float h, Color fill)
    {
        RectangleF r = new(x, y, w, h);
        using GraphicsPath path = RoundedRect(r, h / 2);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        using (var p = new Pen(Color.FromArgb(65, 111, 174, 208), 1f)) g.DrawPath(p, path);
        using var t = new SolidBrush(Color.FromArgb(213, 217, 234, 250));
        SizeF s = g.MeasureString(text, tiny);
        g.DrawString(text, tiny, t, x + (w - s.Width) / 2, y + (h - s.Height) / 2);
    }

    private static void Glass(Graphics g, RectangleF r, Color fill, Color edge)
    {
        using GraphicsPath path = RoundedRect(r, 18);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        using (var p = new Pen(edge, 1f)) g.DrawPath(p, path);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        GraphicsPath path = new();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color ReadColor(string? text, Color fallback) => LevelData.TryColor(text, out Color c) ? c : fallback;

    private static Color ModeColor(PlayerMode mode) => mode switch
    {
        PlayerMode.Wave => Color.FromArgb(57, 224, 255),
        PlayerMode.Cube => Color.FromArgb(255, 163, 68),
        PlayerMode.Ship => Color.FromArgb(116, 255, 176),
        _ => Color.FromArgb(226, 113, 255)
    };

    private static string ModeLabel(PlayerMode mode) => mode switch
    {
        PlayerMode.Wave => "WAVE  ·  90°",
        PlayerMode.Cube => "CUBE  ·  JUMP",
        PlayerMode.Ship => "SHIP  ·  THRUST",
        _ => "SPIDER  ·  FLIP"
    };

    private void HandleButton(string id)
    {
        if (id == "HomePlay") { PlayMainLevel(); return; }
        if (id == "HomeLevels") { levelScroll = 0; screen = AppScreen.Levels; return; }
        if (id == "HomeYourLevels" || id == "LevelsMy") { LoadLevels(); levelScroll = 0; screen = AppScreen.MyLevels; return; }
        if (id == "HomeEditor") { BeginNewEditor(AppScreen.Home); return; }
        if (id == "LevelsNew") { BeginNewEditor(AppScreen.Levels); return; }
        if (id == "MyLevelsNew") { BeginNewEditor(AppScreen.MyLevels); return; }
        if (id == "HomeOpen") { editorExitScreen = AppScreen.Home; OpenLevel(); return; }
        if (id == "LevelsOpen") { editorExitScreen = AppScreen.Levels; OpenLevel(); return; }
        if (id == "MyLevelsOpen") { editorExitScreen = AppScreen.MyLevels; OpenLevel(); return; }
        if (id == "EditorOpen") { OpenLevel(); return; }
        if (id == "HomeCustomize") { screen = AppScreen.Customize; return; }
        if (id == "HomeDownload" || id == "LevelsDownload") { DownloadLevels(); return; }
        if (id == "LevelsBack" || id == "CustomizeBack") { screen = AppScreen.Home; return; }
        if (id == "MyLevelsBack") { screen = AppScreen.Home; return; }
        if (id == "LevelsPrev") { levelScroll = Math.Max(0, levelScroll - 1); return; }
        if (id == "LevelsNext") { levelScroll = Math.Min(Math.Max(0, levels.Count - 3), levelScroll + 1); return; }
        if (id == "MyLevelsPrev") { levelScroll = Math.Max(0, levelScroll - 1); return; }
        if (id == "MyLevelsNext") { levelScroll = Math.Min(Math.Max(0, UserLevelEntries().Length - 3), levelScroll + 1); return; }
        if (id == "EditorBack") { LoadLevels(); screen = editorExitScreen; return; }
        if (id == "EditorRename") { RenameLevel(); return; }
        if (id == "EditorSave") { SaveLevel(); return; }
        if (id == "EditorPlay") { StartLevel(currentLevel, currentPath, editingBuiltIn, true); return; }
        if (id == "EditorStartMode")
        {
            currentLevel.StartMode = (PlayerMode)(((int)currentLevel.StartMode + 1) % Enum.GetValues<PlayerMode>().Length);
            currentLevel.StartY = currentLevel.StartMode is PlayerMode.Cube or PlayerMode.Spider ? GroundY - PlayerSize : 400;
            AutoSaveLevel();
            return;
        }
        if (id == "EditorLengthDown") { currentLevel.Length = Math.Max(1800, currentLevel.Length - 1000); editorScroll = Math.Min(editorScroll, Math.Max(0, currentLevel.Length - EditorCanvas.Width / EditorScaleX)); AutoSaveLevel(); return; }
        if (id == "EditorLengthUp") { currentLevel.Length = Math.Min(30000, currentLevel.Length + 1000); AutoSaveLevel(); return; }
        if (id.StartsWith("Tool", StringComparison.Ordinal) && Enum.TryParse(id[4..], out EditorTool tool)) { editorTool = tool; return; }
        if (id.StartsWith("PlayLevel", StringComparison.Ordinal) && int.TryParse(id[9..], out int playIndex) && playIndex < levels.Count)
        {
            LevelEntry entry = levels[playIndex]; StartLevel(entry.Level, entry.Path, entry.IsBuiltIn, false); return;
        }
        if (id.StartsWith("EditLevel", StringComparison.Ordinal) && int.TryParse(id[9..], out int editIndex) && editIndex < levels.Count)
        {
            LevelEntry entry = levels[editIndex];
            currentLevel = entry.Level.Clone(); currentPath = entry.Path; editingBuiltIn = entry.IsBuiltIn;
            editorExitScreen = AppScreen.Levels; selectedObject = null; editorTool = EditorTool.Select; screen = AppScreen.Editor; return;
        }
        if ((id.StartsWith("MyEdit", StringComparison.Ordinal) || id.StartsWith("MyPlay", StringComparison.Ordinal)) &&
            int.TryParse(id[6..], out int myIndex) && myIndex < levels.Count)
        {
            LevelEntry entry = levels[myIndex];
            if (id.StartsWith("MyPlay", StringComparison.Ordinal)) StartLevel(entry.Level, entry.Path, false, false);
            else
            {
                currentLevel = entry.Level.Clone(); currentPath = entry.Path; editingBuiltIn = false;
                editorExitScreen = AppScreen.MyLevels; selectedObject = null; editorTool = EditorTool.Select; screen = AppScreen.Editor;
            }
            return;
        }
        if (id.StartsWith("Icon", StringComparison.Ordinal) && Enum.TryParse(id[4..], out IconStyle style))
        {
            settings.IconStyle = style; SaveSettings(); return;
        }
        if (id == "IconColor")
        {
            using ColorDialog dialog = new() { Color = iconColor, FullOpen = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) { iconColor = dialog.Color; SaveSettings(); }
            return;
        }
        if (id == "TrailColor")
        {
            using ColorDialog dialog = new() { Color = ReadColor(settings.TrailColor, Color.FromArgb(56, 223, 255)), FullOpen = true };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                settings.TrailColor = ColorTranslator.ToHtml(dialog.Color);
                trailColor = dialog.Color;
                SaveSettings();
            }
            return;
        }
        if (id == "Resume") { screen = pauseReturn; return; }
        if (id == "Retry") { RestartLevel(); return; }
        if (id == "WinHome") { holding = false; screen = AppScreen.Home; return; }
        if (id == "WinNext") { PlayNextMainLevel(); return; }
        if (id == "BackEditor") { screen = AppScreen.Editor; holding = false; return; }
    }

    private void PlayMainLevel()
    {
        if (levels.Count == 0) { BeginNewEditor(); return; }
        LevelEntry entry = levels.FirstOrDefault(e => e.IsBuiltIn) ?? levels[0];
        StartLevel(entry.Level, entry.Path, entry.IsBuiltIn, false);
    }

    private void PlayNextMainLevel()
    {
        LevelEntry[] mainLevels = levels.Where(entry => entry.IsBuiltIn).ToArray();
        if (mainLevels.Length == 0) { screen = AppScreen.Levels; return; }
        int currentIndex = Array.FindIndex(mainLevels, entry =>
            string.Equals(entry.Level.Name, currentLevel.Name, StringComparison.OrdinalIgnoreCase));
        LevelEntry next = mainLevels[(currentIndex + 1 + mainLevels.Length) % mainLevels.Length];
        StartLevel(next.Level, next.Path, next.IsBuiltIn, false);
    }

    private void HandleMouseDown(object? sender, MouseEventArgs e)
    {
        Focus();
        if (screen == AppScreen.Editor)
        {
            string? hit = buttons.LastOrDefault(kvp => kvp.Value.Contains(e.Location)).Key;
            if (!string.IsNullOrEmpty(hit)) { HandleButton(hit); Invalidate(); return; }
            if (EditorCanvas.Contains(e.Location))
            {
                if (e.Button == MouseButtons.Right)
                {
                    LevelObject? nearest = FindEditorObject(e.Location);
                    if (nearest is not null) { currentLevel.Objects.Remove(nearest); if (ReferenceEquals(selectedObject, nearest)) selectedObject = null; AutoSaveLevel(); }
                }
                else if (e.Button == MouseButtons.Left)
                {
                    if (editorTool == EditorTool.Select)
                    {
                        selectedObject = FindEditorObject(e.Location);
                        draggingObject = selectedObject is not null;
                    }
                    else PlaceEditorObject(e.Location);
                }
                Invalidate();
            }
            return;
        }
        if (e.Button == MouseButtons.Left)
        {
            string? hit = buttons.LastOrDefault(kvp => kvp.Value.Contains(e.Location)).Key;
            if (!string.IsNullOrEmpty(hit)) { HandleButton(hit); Invalidate(); return; }
            if (screen == AppScreen.Playing) { if (!holding) pressEdge = true; holding = true; }
            Invalidate();
        }
    }

    private void HandleMouseUp(object? sender, MouseEventArgs e)
    {
        if (screen == AppScreen.Editor) { bool moved = draggingObject; draggingObject = false; if (moved) AutoSaveLevel(); return; }
        if (e.Button == MouseButtons.Left) holding = false;
    }

    private void HandleMouseMove(object? sender, MouseEventArgs e)
    {
        if (screen == AppScreen.Editor && draggingObject && selectedObject is not null)
        {
            PointF world = EditorPoint(e.Location);
            selectedObject.X = Math.Clamp(world.X, 0, currentLevel.Length);
            selectedObject.Y = Math.Clamp(world.Y, 45, 755);
            Invalidate();
        }
    }

    private void HandleMouseWheel(object? sender, MouseEventArgs e)
    {
        if (screen is AppScreen.Levels or AppScreen.MyLevels)
        {
            int direction = e.Delta < 0 ? 1 : -1;
            int count = screen == AppScreen.Levels ? levels.Count : UserLevelEntries().Length;
            levelScroll = Math.Clamp(levelScroll + direction, 0, Math.Max(0, count - 3));
            Invalidate();
            return;
        }
        if (screen != AppScreen.Editor) return;
        editorScroll = Math.Clamp(editorScroll - Math.Sign(e.Delta) * 300f, 0, Math.Max(0, currentLevel.Length - EditorCanvas.Width / EditorScaleX));
        Invalidate();
    }

    private void PlaceEditorObject(Point location)
    {
        PointF p = EditorPoint(location);
        LevelObject obj = new() { X = Math.Clamp(p.X, 0, currentLevel.Length), Y = Math.Clamp(p.Y, 45, 755) };
        switch (editorTool)
        {
            case EditorTool.Block: obj.Type = LevelObjectType.Block; obj.Width = 72; obj.Height = 72; break;
            case EditorTool.Spike: obj.Type = LevelObjectType.Spike; obj.Width = 58; obj.Height = 52; break;
            case EditorTool.Gate: obj.Type = LevelObjectType.Gate; obj.Width = 68; obj.Height = 290; break;
            case EditorTool.Color:
                obj.Type = LevelObjectType.ColorTrigger; obj.Width = 44; obj.Height = 140; obj.Value = ColorTranslator.ToHtml(trailColor);
                using (ColorDialog dialog = new() { Color = trailColor, FullOpen = true })
                    if (dialog.ShowDialog(this) == DialogResult.OK) obj.Value = ColorTranslator.ToHtml(dialog.Color);
                break;
            case EditorTool.Wave: SetPortal(obj, PlayerMode.Wave); break;
            case EditorTool.Cube: SetPortal(obj, PlayerMode.Cube); break;
            case EditorTool.Ship: SetPortal(obj, PlayerMode.Ship); break;
            case EditorTool.Spider: SetPortal(obj, PlayerMode.Spider); break;
            default: return;
        }
        currentLevel.Objects.Add(obj);
        selectedObject = obj;
        AutoSaveLevel();
    }

    private static void SetPortal(LevelObject obj, PlayerMode mode)
    {
        obj.Type = LevelObjectType.ModePortal; obj.Width = 48; obj.Height = 150; obj.Value = mode.ToString();
    }

    private PointF EditorPoint(Point location)
    {
        RectangleF canvas = EditorCanvas;
        return new PointF(editorScroll + (location.X - canvas.X) / EditorScaleX,
            (location.Y - canvas.Y) / canvas.Height * 800f);
    }

    private LevelObject? FindEditorObject(Point location)
    {
        RectangleF canvas = EditorCanvas;
        float sx = EditorScaleX, sy = canvas.Height / 800f;
        return currentLevel.Objects.Where(o =>
            {
                float x = canvas.X + (o.X - editorScroll) * sx;
                float y = canvas.Y + o.Y * sy;
                return Math.Abs(location.X - x) <= Math.Max(24, o.Width * sx * .6f) && Math.Abs(location.Y - y) <= Math.Max(24, o.Height * sy * .6f);
            })
            .OrderBy(o => Math.Abs(location.X - (canvas.X + (o.X - editorScroll) * sx)) + Math.Abs(location.Y - (canvas.Y + o.Y * sy)))
            .FirstOrDefault();
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.M && screen is not AppScreen.Editor) { soundOn = !soundOn; e.Handled = true; Invalidate(); return; }
        if (screen == AppScreen.Home)
        {
            if (e.KeyCode is Keys.Enter or Keys.Space) PlayMainLevel();
            else if (e.KeyCode == Keys.L) screen = AppScreen.Levels;
            else if (e.KeyCode == Keys.E) BeginNewEditor(AppScreen.Home);
            else if (e.KeyCode == Keys.Y) { LoadLevels(); levelScroll = 0; screen = AppScreen.MyLevels; }
            else if (e.KeyCode == Keys.O) { editorExitScreen = AppScreen.Home; OpenLevel(); }
            else if (e.KeyCode == Keys.C) screen = AppScreen.Customize;
        }
        else if (screen == AppScreen.Levels)
        {
            if (e.KeyCode == Keys.Escape) screen = AppScreen.Home;
            else if (e.KeyCode is Keys.Right or Keys.Down) levelScroll = Math.Min(Math.Max(0, levels.Count - 3), levelScroll + 1);
            else if (e.KeyCode is Keys.Left or Keys.Up) levelScroll = Math.Max(0, levelScroll - 1);
            else if (e.KeyCode == Keys.Enter && levelScroll < levels.Count) { LevelEntry entry = levels[levelScroll]; StartLevel(entry.Level, entry.Path, entry.IsBuiltIn, false); }
        }
        else if (screen == AppScreen.MyLevels)
        {
            LevelEntry[] mine = UserLevelEntries();
            if (e.KeyCode == Keys.Escape) screen = AppScreen.Home;
            else if (e.KeyCode is Keys.Right or Keys.Down) levelScroll = Math.Min(Math.Max(0, mine.Length - 3), levelScroll + 1);
            else if (e.KeyCode is Keys.Left or Keys.Up) levelScroll = Math.Max(0, levelScroll - 1);
            else if (e.KeyCode == Keys.Enter && levelScroll < mine.Length) StartLevel(mine[levelScroll].Level, mine[levelScroll].Path, false, false);
        }
        else if (screen == AppScreen.Editor)
        {
            if (e.Control && e.KeyCode == Keys.S) SaveLevel();
            else if (e.Control && e.KeyCode == Keys.O) OpenLevel();
            else if (e.KeyCode == Keys.F5) StartLevel(currentLevel, currentPath, editingBuiltIn, true);
            else if (e.KeyCode == Keys.Escape) { LoadLevels(); screen = editorExitScreen; }
            else if (e.KeyCode == Keys.Delete && selectedObject is not null) { currentLevel.Objects.Remove(selectedObject); selectedObject = null; AutoSaveLevel(); }
            else if (e.KeyCode == Keys.Left) editorScroll = Math.Max(0, editorScroll - 150);
            else if (e.KeyCode == Keys.Right) editorScroll = Math.Min(Math.Max(0, currentLevel.Length - EditorCanvas.Width / EditorScaleX), editorScroll + 150);
            else if (e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D9) editorTool = (EditorTool)((int)e.KeyCode - (int)Keys.D1);
        }
        else if (screen == AppScreen.Customize)
        {
            if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter) screen = AppScreen.Home;
            else if (e.KeyCode == Keys.Left) settings.IconStyle = (IconStyle)(((int)settings.IconStyle + 3) % 4);
            else if (e.KeyCode == Keys.Right) settings.IconStyle = (IconStyle)(((int)settings.IconStyle + 1) % 4);
        }
        else if (screen == AppScreen.Playing)
        {
            if (e.KeyCode == Keys.Escape) PauseGame();
            else if (IsControlKey(e.KeyCode)) { if (!holding) pressEdge = true; holding = true; }
        }
        else if (screen == AppScreen.Paused)
        {
            if (e.KeyCode == Keys.Escape) screen = pauseReturn;
            else if (e.KeyCode == Keys.E && playtest) screen = AppScreen.Editor;
        }
        else if (screen is AppScreen.Crashed or AppScreen.Won)
        {
            if (screen == AppScreen.Won && e.KeyCode == Keys.N && editingBuiltIn && !playtest) PlayNextMainLevel();
            else if (e.KeyCode == Keys.R || e.KeyCode == Keys.Space) RestartLevel();
            else if (e.KeyCode is Keys.Escape or Keys.H) screen = AppScreen.Home;
            else if (e.KeyCode == Keys.E && playtest) screen = AppScreen.Editor;
        }
        Invalidate();
    }

    private void HandleKeyUp(object? sender, KeyEventArgs e)
    {
        if (IsControlKey(e.KeyCode)) holding = false;
    }

    private static bool IsControlKey(Keys key) => key is Keys.Space or Keys.Up or Keys.W;

    private sealed record TrailPoint(float WorldX, float Y);

    private sealed class Spark(float x, float y, float vx, float vy, float radius, float life)
    {
        private float X = x, Y = y, Vx = vx, Vy = vy, Radius = radius;
        public float Life { get; private set; } = life;
        private readonly float MaxLife = life;
        public void Update(float dt) { X += Vx * dt; Y += Vy * dt; Vx *= .97f; Vy *= .97f; Life = Math.Max(0, Life - dt); }
        public void Draw(Graphics g)
        {
            int alpha = (int)(Math.Clamp(Life / MaxLife, 0, 1) * 205);
            using var b = new SolidBrush(Color.FromArgb(alpha, 68, 222, 255));
            g.FillEllipse(b, X - Radius, Y - Radius, Radius * 2, Radius * 2);
        }
    }
}

