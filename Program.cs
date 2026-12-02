using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Media;

namespace WaveShift;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new GameForm());
    }
}

internal enum GameMode { Title, Playing, Crashed, Paused, Won }

internal sealed class Gate
{
    public float X { get; init; }
    public float GapCenter { get; init; }
    public float GapHeight { get; init; }
    public string Label { get; init; } = "";
}

internal sealed class GameForm : Form
{
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Random random = new(25);
    private readonly List<Gate> gates = new();
    private readonly List<Spark> sparks = new();
    private readonly float[] stars = new float[72];
    private readonly float[] starY = new float[72];
    private readonly long seed = DateTime.UtcNow.Ticks;
    private GameMode mode = GameMode.Title;
    private bool holding;
    private bool soundOn = true;
    private float waveY;
    private float distance;
    private float runTime;
    private float best;
    private float flash;
    private int trailTick;
    private readonly PointF[] trail = new PointF[18];
    private readonly Font ui = new("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font small = new("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font heading = new("Segoe UI", 26f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font big = new("Segoe UI", 54f, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font logoFont = new("Segoe UI", 72f, FontStyle.Bold, GraphicsUnit.Pixel);
    private const float PlayerX = 270f;
    private const float WorldSpeed = 360f;
    private const float WaveSpeed = 305f;
    private const float PlayerRadius = 11f;
    private const float WorldLength = 7800f;
    private const string SaveFile = "record.txt";

    public GameForm()
    {
        Text = "Wave Shift";
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(7, 10, 23);
        DoubleBuffered = true;
        KeyPreview = true;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        Icon = SystemIcons.Application;
        LoadRecord();
        BuildLevel();
        for (int i = 0; i < stars.Length; i++)
        {
            stars[i] = random.NextSingle() * 1.15f;
            starY[i] = random.NextSingle();
        }
        ResetTrail();
        timer.Tick += (_, _) => TickFrame();
        timer.Start();
        KeyDown += HandleKeyDown;
        KeyUp += HandleKeyUp;
        MouseDown += HandleMouseDown;
        MouseUp += HandleMouseUp;
        MouseMove += (_, _) => { if (mode is GameMode.Title or GameMode.Crashed or GameMode.Won) Invalidate(); };
        Deactivate += (_, _) => { holding = false; if (mode == GameMode.Playing) mode = GameMode.Paused; };
        FormClosed += (_, _) => SaveRecord();
    }

    private void BuildLevel()
    {
        gates.Clear();
        float[] centers = [355, 485, 330, 515, 385, 470, 315, 500, 365, 485, 330, 445, 355, 505, 390, 475];
        float x = 690;
        for (int i = 0; i < centers.Length; i++)
        {
            float gap = i < 3 ? 300f : 270f;
            float center = centers[i];
            float normalized = (center - 400f) / 300f;
            gates.Add(new Gate { X = x, GapCenter = normalized, GapHeight = gap, Label = i % 2 == 0 ? "SHIFT" : "FLOW" });
            x += i < 3 ? 520f : 490f;
        }
        // The last section has a clear finish tunnel and enough room for a final recovery.
    }

    private void TickFrame()
    {
        float dt = Math.Min(0.035f, (float)timer.Interval / 1000f);
        float w = ClientSize.Width;
        float h = ClientSize.Height;
        flash = Math.Max(0, flash - dt * 1.8f);
        if (mode == GameMode.Playing)
        {
            runTime += dt;
            distance += WorldSpeed * dt;
            waveY += (holding ? -WaveSpeed : WaveSpeed) * dt;
            trail[trailTick++ % trail.Length] = new PointF(PlayerX, waveY);
            CheckCollision(w, h);
            if (distance >= WorldLength && mode == GameMode.Playing) WinRun();
            if (mode == GameMode.Playing)
                foreach (var s in sparks) s.Update(dt);
        }
        else if (mode == GameMode.Crashed)
        {
            foreach (var s in sparks) s.Update(dt);
        }
        Invalidate();
    }

    private void CheckCollision(float w, float h)
    {
        float top = SafeTop(h);
        float bottom = SafeBottom(h);
        if (waveY - PlayerRadius <= top || waveY + PlayerRadius >= bottom)
        {
            Crash();
            return;
        }

        float scaleY = h / 800f;
        foreach (Gate gate in gates)
        {
            float screenX = PlayerX + gate.X - distance;
            if (screenX > PlayerX + PlayerRadius || screenX + 67f < PlayerX - PlayerRadius) continue;
            float gapCenter = h * 0.5f + gate.GapCenter * (260f * scaleY);
            float gap = gate.GapHeight * scaleY;
            float gapTop = gapCenter - gap * 0.5f;
            float gapBottom = gapCenter + gap * 0.5f;
            if (waveY - PlayerRadius < gapTop || waveY + PlayerRadius > gapBottom)
            {
                Crash();
                return;
            }
        }
    }

    private float SafeTop(float h) => Math.Max(72f, h * 0.105f);
    private float SafeBottom(float h) => Math.Min(h - 70f, h * 0.895f);

    private void StartRun()
    {
        mode = GameMode.Playing;
        holding = false;
        distance = 0;
        runTime = 0;
        flash = 0;
        waveY = ClientSize.Height * 0.5f;
        sparks.Clear();
        ResetTrail();
        Focus();
    }

    private void Crash()
    {
        if (mode != GameMode.Playing) return;
        mode = GameMode.Crashed;
        holding = false;
        flash = 0.85f;
        best = Math.Max(best, Math.Clamp(distance / WorldLength * 100f, 0f, 100f));
        SaveRecord();
        if (soundOn) SystemSounds.Hand.Play();
        for (int i = 0; i < 36; i++)
        {
            double a = random.NextDouble() * Math.PI * 2;
            float speed = 80 + random.NextSingle() * 330;
            sparks.Add(new Spark(PlayerX, waveY, (float)Math.Cos(a) * speed, (float)Math.Sin(a) * speed, random.Next(3, 8), random.Next(18, 45)));
        }
    }

    private void WinRun()
    {
        mode = GameMode.Won;
        holding = false;
        best = Math.Max(best, 100f);
        SaveRecord();
        if (soundOn) SystemSounds.Asterisk.Play();
    }

    private void LoadRecord()
    {
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveShift", SaveFile);
            if (File.Exists(path) && float.TryParse(File.ReadAllText(path), out float saved)) best = Math.Clamp(saved, 0, 100);
        }
        catch { best = 0; }
    }

    private void SaveRecord()
    {
        try
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveShift");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, SaveFile), best.ToString("0.##"));
        }
        catch { }
    }

    private void ResetTrail()
    {
        for (int i = 0; i < trail.Length; i++) trail[i] = new PointF(PlayerX, ClientSize.Height * 0.5f);
        trailTick = 0;
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            if (mode == GameMode.Playing) { mode = GameMode.Paused; holding = false; }
            else if (mode == GameMode.Paused) mode = GameMode.Playing;
            e.Handled = true;
            return;
        }
        if (e.KeyCode is Keys.Space or Keys.Up or Keys.W)
        {
            if (mode == GameMode.Title) StartRun();
            else if (mode is GameMode.Crashed or GameMode.Won) StartRun();
            else if (mode == GameMode.Paused) mode = GameMode.Playing;
            if (mode == GameMode.Playing) holding = true;
            e.Handled = true;
        }
        if (e.KeyCode == Keys.M) { soundOn = !soundOn; e.Handled = true; }
    }

    private void HandleKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Up or Keys.W) holding = false;
    }

    private void HandleMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (mode is GameMode.Title or GameMode.Crashed or GameMode.Won) StartRun();
        if (mode == GameMode.Playing) holding = true;
        Invalidate();
    }

    private void HandleMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        holding = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float w = ClientSize.Width, h = ClientSize.Height;
        DrawBackground(g, w, h);

        if (mode == GameMode.Title) DrawTitle(g, w, h);
        else
        {
            DrawPlayfield(g, w, h);
            if (mode == GameMode.Crashed) DrawCrash(g, w, h);
            if (mode == GameMode.Paused) DrawPause(g, w, h);
            if (mode == GameMode.Won) DrawWin(g, w, h);
        }
        if (flash > 0) using (SolidBrush b = new(Color.FromArgb((int)(flash * 95), 255, 75, 120))) g.FillRectangle(b, ClientRectangle);
    }

    private void DrawBackground(Graphics g, float w, float h)
    {
        using (var bg = new LinearGradientBrush(new RectangleF(0, 0, w, h), Color.FromArgb(11, 17, 40), Color.FromArgb(5, 8, 20), 90f)) g.FillRectangle(bg, 0, 0, w, h);
        using (var glow = new SolidBrush(Color.FromArgb(24, 0, 226, 255))) g.FillEllipse(glow, w * 0.53f, -h * 0.44f, w * 0.65f, h * 0.78f);
        using (var glow = new SolidBrush(Color.FromArgb(15, 173, 79, 255))) g.FillEllipse(glow, -w * 0.35f, h * 0.52f, w * 0.8f, h * 0.72f);
        DrawGrid(g, w, h);
        for (int i = 0; i < stars.Length; i++)
        {
            float x = (stars[i] * w - (mode == GameMode.Playing ? distance * 0.12f : 0)) % (w + 10);
            if (x < 0) x += w + 10;
            int alpha = 45 + (i % 5) * 17;
            using var b = new SolidBrush(Color.FromArgb(alpha, i % 4 == 0 ? 93 : 125, i % 4 == 0 ? 249 : 163, 255));
            float size = i % 8 == 0 ? 3f : 1.4f;
            g.FillEllipse(b, x, starY[i] * h, size, size);
        }
    }

    private void DrawGrid(Graphics g, float w, float h)
    {
        using var minor = new Pen(Color.FromArgb(17, 90, 139, 195), 1f);
        using var major = new Pen(Color.FromArgb(30, 93, 177, 235), 1f);
        float shift = mode == GameMode.Playing ? (distance * 0.45f) % 46 : 0;
        for (float x = -46 + shift; x < w; x += 46) g.DrawLine(((int)((x - shift) / 46) % 4 == 0) ? major : minor, x, 0, x, h);
        for (float y = 16; y < h; y += 46) g.DrawLine(((int)(y / 46) % 4 == 0) ? major : minor, 0, y, w, y);
    }

    private void DrawTitle(Graphics g, float w, float h)
    {
        DrawPill(g, "ARCADE  /  ENDLESS FLOW", 56, 44, 228, 32, Color.FromArgb(30, 25, 50, 79), Color.FromArgb(110, 115, 159, 200));
        string title = "WAVE";
        string title2 = "SHIFT";
        using (var b = new SolidBrush(Color.FromArgb(245, 241, 249, 255))) g.DrawString(title, logoFont, b, 64, h * .18f);
        using (var b = new SolidBrush(Color.FromArgb(250, 49, 223, 255))) g.DrawString(title2, logoFont, b, 64, h * .18f + 84);
        using (var p = new Pen(Color.FromArgb(125, 50, 215, 255), 2f)) g.DrawLine(p, 68, h * .18f + 171, 356, h * .18f + 171);
        using (var b = new SolidBrush(Color.FromArgb(190, 186, 205, 230))) g.DrawString("A tiny neon wave-runner. Find the rhythm. Ride the gaps.", ui, b, 70, h * .18f + 190);

        RectangleF card = new(w - 410, h * .17f, 340, 330);
        DrawGlass(g, card, Color.FromArgb(13, 23, 48, 77), Color.FromArgb(70, 125, 173, 219));
        using (var b = new SolidBrush(Color.FromArgb(125, 164, 183, 210))) g.DrawString("HOW TO PLAY", small, b, card.X + 28, card.Y + 27);
        DrawControlRow(g, card.X + 28, card.Y + 80, "HOLD", "SPACE / CLICK / ↑", "Climb diagonally");
        DrawControlRow(g, card.X + 28, card.Y + 155, "RELEASE", "LET GO", "Dive diagonally");
        DrawControlRow(g, card.X + 28, card.Y + 230, "PAUSE", "ESC", "Take a breather");
        DrawButton(g, "START RUN", new RectangleF(card.X + 28, card.Bottom - 65, card.Width - 56, 43), true, Hovering(card.X + 28, card.Bottom - 65, card.Width - 56, 43));
        using (var b = new SolidBrush(Color.FromArgb(116, 145, 164, 190))) g.DrawString("SPACE TO START  ·  M TO TOGGLE SOUND", small, b, 70, h - 68);
        DrawRecord(g, w, h);
        DrawLogoGlyph(g, w - 134, h - 146, 54);
    }

    private void DrawControlRow(Graphics g, float x, float y, string title, string key, string help)
    {
        using var titleBrush = new SolidBrush(Color.FromArgb(100, 146, 171, 199));
        using var keyBrush = new SolidBrush(Color.FromArgb(234, 237, 247, 255));
        using var helpBrush = new SolidBrush(Color.FromArgb(143, 166, 188, 213));
        g.DrawString(title, small, titleBrush, x, y);
        g.DrawString(key, ui, keyBrush, x, y + 20);
        g.DrawString(help, small, helpBrush, x, y + 43);
    }

    private void DrawPlayfield(Graphics g, float w, float h)
    {
        float top = SafeTop(h), bottom = SafeBottom(h);
        using (var p = new Pen(Color.FromArgb(68, 51, 218, 253), 1.5f)) { g.DrawLine(p, 0, top, w, top); g.DrawLine(p, 0, bottom, w, bottom); }
        DrawGates(g, w, h);
        DrawFinish(g, w, h);
        DrawTrail(g);
        DrawWave(g);
        DrawHud(g, w, h);
        if (mode == GameMode.Playing) DrawTouchHint(g, w, h);
    }

    private void DrawGates(Graphics g, float w, float h)
    {
        float scaleY = h / 800f;
        foreach (Gate gate in gates)
        {
            float x = PlayerX + gate.X - distance;
            if (x < -100 || x > w + 120) continue;
            float center = h * 0.5f + gate.GapCenter * 260f * scaleY;
            float gap = gate.GapHeight * scaleY;
            float gapTop = center - gap * .5f, gapBottom = center + gap * .5f;
            DrawGateSection(g, x, SafeTop(h), gapTop, w);
            DrawGateSection(g, x, gapBottom, SafeBottom(h), w);
            using (var p = new Pen(Color.FromArgb(90, 72, 231, 255), 1.1f))
            {
                g.DrawLine(p, x, gapTop, x, gapBottom);
                g.DrawLine(p, x + 67, gapTop, x + 67, gapBottom);
            }
            using var labelBrush = new SolidBrush(Color.FromArgb(55, 183, 213, 242));
            g.DrawString(gate.Label, small, labelBrush, x + 9, Math.Max(SafeTop(h), gapTop - 20));
        }
    }

    private void DrawGateSection(Graphics g, float x, float y1, float y2, float w)
    {
        if (y2 <= y1) return;
        RectangleF rect = new(x, y1, 67, y2 - y1);
        using (var fill = new LinearGradientBrush(rect, Color.FromArgb(255, 19, 51, 88), Color.FromArgb(255, 20, 92, 130), 0f)) g.FillRectangle(fill, rect);
        using (var glow = new Pen(Color.FromArgb(45, 37, 223, 255), 10f)) g.DrawRectangle(glow, rect.X, rect.Y, rect.Width, rect.Height);
        using (var edge = new Pen(Color.FromArgb(226, 57, 224, 255), 2f)) g.DrawRectangle(edge, rect.X, rect.Y, rect.Width, rect.Height);
        using (var p = new Pen(Color.FromArgb(61, 93, 214, 249), 1f))
            for (float yy = y1 + 16; yy < y2; yy += 28) g.DrawLine(p, x + 8, yy, x + 59, yy);
        using (var accent = new SolidBrush(Color.FromArgb(226, 60, 236, 255))) g.FillRectangle(accent, x - 2, Math.Clamp(y2 - 7, y1, y2), 71, 7);
    }

    private void DrawFinish(Graphics g, float w, float h)
    {
        float x = PlayerX + WorldLength - distance;
        if (x < -30 || x > w + 100) return;
        float top = SafeTop(h), bottom = SafeBottom(h);
        using var p = new Pen(Color.FromArgb(170, 114, 255, 207), 3f);
        using var glow = new Pen(Color.FromArgb(34, 96, 255, 193), 18f);
        g.DrawLine(glow, x, top, x, bottom); g.DrawLine(p, x, top, x, bottom);
        using var b = new SolidBrush(Color.FromArgb(215, 154, 255, 212));
        g.DrawString("FINISH", small, b, x - 20, top + 14);
    }

    private void DrawTrail(Graphics g)
    {
        for (int i = 0; i < trail.Length - 1; i++)
        {
            int idxA = (trailTick - trail.Length + i + trail.Length * 4) % trail.Length;
            int idxB = (idxA + 1) % trail.Length;
            float alpha = 8 + (i / (float)trail.Length) * 80;
            using var p = new Pen(Color.FromArgb((int)alpha, 53, 225, 255), 1f + i * .12f);
            g.DrawLine(p, trail[idxA], trail[idxB]);
        }
    }

    private void DrawWave(Graphics g)
    {
        if (mode is not (GameMode.Playing or GameMode.Paused or GameMode.Crashed)) return;
        PointF c = new(PlayerX, waveY);
        PointF[] tri = holding
            ? [new(c.X - 15, c.Y + 13), new(c.X + 17, c.Y), new(c.X - 15, c.Y - 13)]
            : [new(c.X - 15, c.Y - 13), new(c.X + 17, c.Y), new(c.X - 15, c.Y + 13)];
        using (var glow = new Pen(Color.FromArgb(88, 52, 220, 255), 13f)) g.DrawPolygon(glow, tri);
        using (var brush = new SolidBrush(Color.FromArgb(245, 213, 255, 255))) g.FillPolygon(brush, tri);
        using (var edge = new Pen(Color.FromArgb(255, 59, 224, 255), 2f)) g.DrawPolygon(edge, tri);
    }

    private void DrawHud(Graphics g, float w, float h)
    {
        DrawPill(g, "WAVE SHIFT  /  01", 26, 22, 184, 31, Color.FromArgb(126, 8, 13, 29), Color.FromArgb(65, 123, 178, 213));
        DrawPill(g, soundOn ? "SOUND ON  ·  M" : "SOUND OFF  ·  M", w - 172, 22, 146, 31, Color.FromArgb(126, 8, 13, 29), Color.FromArgb(65, 123, 178, 213));
        float progress = Math.Clamp(distance / WorldLength, 0f, 1f);
        RectangleF bar = new(26, 67, w - 52, 4);
        using (var b = new SolidBrush(Color.FromArgb(46, 74, 107, 141))) g.FillRectangle(b, bar);
        using (var b = new LinearGradientBrush(bar, Color.FromArgb(30, 195, 255), Color.FromArgb(154, 104, 255), 0f)) g.FillRectangle(b, bar.X, bar.Y, bar.Width * progress, bar.Height);
        using var textBrush = new SolidBrush(Color.FromArgb(197, 200, 220, 244));
        string pct = $"{Math.Clamp(progress * 100f, 0, 100):0}%";
        g.DrawString(pct, small, textBrush, w - 66, 81);
        using var info = new SolidBrush(Color.FromArgb(122, 164, 186, 211));
        g.DrawString("HOLD TO RISE", small, info, 27, h - 39);
        using var bind = new SolidBrush(Color.FromArgb(103, 158, 177, 199));
        g.DrawString("ESC  PAUSE", small, bind, w - 122, h - 39);
        float markerX = 26 + (w - 52) * progress;
        using var dot = new SolidBrush(Color.FromArgb(255, 78, 223, 255));
        g.FillEllipse(dot, markerX - 5, 62, 10, 10);
    }

    private void DrawTouchHint(Graphics g, float w, float h)
    {
        if (runTime > 3.2f) return;
        int alpha = (int)(Math.Clamp(1 - runTime / 3.2f, 0, 1) * 145);
        using var b = new SolidBrush(Color.FromArgb(alpha, 231, 245, 255));
        string text = "HOLD SPACE OR CLICK TO CLIMB";
        SizeF s = g.MeasureString(text, small);
        g.DrawString(text, small, b, PlayerX - s.Width / 2, h - 78);
    }

    private void DrawCrash(Graphics g, float w, float h)
    {
        using var shade = new SolidBrush(Color.FromArgb(156, 4, 6, 14)); g.FillRectangle(shade, 0, 0, w, h);
        foreach (var s in sparks) s.Draw(g);
        RectangleF box = new(w / 2 - 234, h / 2 - 177, 468, 354);
        DrawGlass(g, box, Color.FromArgb(240, 14, 21, 43), Color.FromArgb(100, 67, 220, 255));
        DrawPill(g, "RUN ENDED", box.X + 34, box.Y + 27, 105, 28, Color.FromArgb(47, 67, 209, 250), Color.FromArgb(90, 96, 226, 252));
        using (var b = new SolidBrush(Color.FromArgb(250, 247, 251, 255))) g.DrawString("OUT OF FLOW", heading, b, box.X + 32, box.Y + 81);
        using (var b = new SolidBrush(Color.FromArgb(164, 180, 203, 227))) g.DrawString("One more run. The rhythm clicks eventually.", ui, b, box.X + 35, box.Y + 130);
        float pct = Math.Clamp(distance / WorldLength * 100, 0, 100);
        using (var b = new SolidBrush(Color.FromArgb(86, 157, 177, 205))) g.DrawString("DISTANCE", small, b, box.X + 35, box.Y + 188);
        using (var b = new SolidBrush(Color.FromArgb(247, 226, 246, 255))) g.DrawString($"{pct:0}%", heading, b, box.X + 35, box.Y + 209);
        using (var b = new SolidBrush(Color.FromArgb(86, 157, 177, 205))) g.DrawString($"BEST  {best:0}%", small, b, box.X + 160, box.Y + 223);
        DrawButton(g, "TRY AGAIN", new RectangleF(box.X + 34, box.Bottom - 69, box.Width - 68, 45), true, false);
        using (var b = new SolidBrush(Color.FromArgb(100, 146, 167, 193))) g.DrawString("SPACE OR CLICK TO RESTART  ·  ESC TO MENU", small, b, box.X + 48, box.Bottom + 18);
    }

    private void DrawPause(Graphics g, float w, float h)
    {
        using var shade = new SolidBrush(Color.FromArgb(167, 4, 6, 14)); g.FillRectangle(shade, 0, 0, w, h);
        RectangleF box = new(w / 2 - 200, h / 2 - 112, 400, 224);
        DrawGlass(g, box, Color.FromArgb(244, 14, 21, 43), Color.FromArgb(90, 67, 220, 255));
        using (var b = new SolidBrush(Color.FromArgb(247, 236, 245, 255))) g.DrawString("PAUSED", heading, b, box.X + 38, box.Y + 35);
        using (var b = new SolidBrush(Color.FromArgb(154, 177, 196, 220))) g.DrawString("Take a breath, then catch the next gap.", ui, b, box.X + 40, box.Y + 86);
        DrawButton(g, "RESUME", new RectangleF(box.X + 38, box.Bottom - 67, box.Width - 76, 43), true, false);
        using (var b = new SolidBrush(Color.FromArgb(108, 151, 174, 202))) g.DrawString("ESC TO RESUME", small, b, box.X + 142, box.Bottom + 14);
    }

    private void DrawWin(Graphics g, float w, float h)
    {
        using var shade = new SolidBrush(Color.FromArgb(168, 4, 6, 14)); g.FillRectangle(shade, 0, 0, w, h);
        RectangleF box = new(w / 2 - 230, h / 2 - 165, 460, 330);
        DrawGlass(g, box, Color.FromArgb(240, 14, 21, 43), Color.FromArgb(100, 97, 255, 186));
        DrawPill(g, "FULL CLEAR", box.X + 34, box.Y + 28, 102, 28, Color.FromArgb(40, 74, 222, 164), Color.FromArgb(95, 98, 247, 189));
        using (var b = new SolidBrush(Color.FromArgb(250, 241, 255, 248))) g.DrawString("CLEAN RUN!", heading, b, box.X + 34, box.Y + 83);
        using (var b = new SolidBrush(Color.FromArgb(165, 179, 208, 194))) g.DrawString("You stayed in flow from start to finish.", ui, b, box.X + 36, box.Y + 128);
        using (var b = new SolidBrush(Color.FromArgb(255, 102, 246, 185))) g.DrawString("100%", big, b, box.X + 34, box.Y + 163);
        DrawButton(g, "RUN IT BACK", new RectangleF(box.X + 34, box.Bottom - 66, box.Width - 68, 43), true, false);
    }

    private void DrawRecord(Graphics g, float w, float h)
    {
        RectangleF r = new(w - 410, h * .17f + 350, 340, 56);
        DrawGlass(g, r, Color.FromArgb(59, 16, 29, 52), Color.FromArgb(41, 106, 158, 201));
        using (var b = new SolidBrush(Color.FromArgb(124, 160, 181, 207))) g.DrawString("PERSONAL BEST", small, b, r.X + 17, r.Y + 9);
        using (var b = new SolidBrush(Color.FromArgb(239, 230, 244, 255))) g.DrawString($"{best:0}%", ui, b, r.X + 17, r.Y + 29);
    }

    private void DrawLogoGlyph(Graphics g, float cx, float cy, float size)
    {
        PointF[] p = [new(cx - size * .45f, cy + size * .34f), new(cx + size * .42f, cy), new(cx - size * .45f, cy - size * .34f)];
        using var glow = new Pen(Color.FromArgb(71, 53, 218, 255), 15f); g.DrawPolygon(glow, p);
        using var b = new SolidBrush(Color.FromArgb(40, 53, 211, 255)); g.FillPolygon(b, p);
        using var edge = new Pen(Color.FromArgb(210, 83, 234, 255), 2f); g.DrawPolygon(edge, p);
    }

    private void DrawGlass(Graphics g, RectangleF rect, Color fill, Color border)
    {
        using var path = RoundedRect(rect, 18);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
    }

    private void DrawPill(Graphics g, string text, float x, float y, float width, float height, Color fill, Color border)
    {
        RectangleF r = new(x, y, width, height);
        using var path = RoundedRect(r, height * .5f);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        using (var p = new Pen(border, 1f)) g.DrawPath(p, path);
        using var brush = new SolidBrush(Color.FromArgb(215, 216, 234, 251));
        SizeF textSize = g.MeasureString(text, small);
        g.DrawString(text, small, brush, x + (width - textSize.Width) / 2, y + (height - textSize.Height) / 2);
    }

    private void DrawButton(Graphics g, string text, RectangleF rect, bool active, bool hover)
    {
        Color c1 = active ? (hover ? Color.FromArgb(255, 53, 235, 255) : Color.FromArgb(255, 27, 190, 238)) : Color.FromArgb(255, 31, 56, 82);
        Color c2 = active ? Color.FromArgb(255, 110, 126, 255) : Color.FromArgb(255, 39, 67, 96);
        using var path = RoundedRect(rect, 12);
        using (var b = new LinearGradientBrush(rect, c1, c2, 0f)) g.FillPath(b, path);
        using (var p = new Pen(active ? Color.FromArgb(190, 145, 246, 255) : Color.FromArgb(100, 119, 161, 197), 1f)) g.DrawPath(p, path);
        using var textBrush = new SolidBrush(active ? Color.FromArgb(255, 7, 17, 34) : Color.FromArgb(255, 184, 202, 220));
        SizeF s = g.MeasureString(text, small);
        g.DrawString(text, small, textBrush, rect.X + (rect.Width - s.Width) / 2, rect.Y + (rect.Height - s.Height) / 2);
    }

    private bool Hovering(float x, float y, float width, float height) => ClientRectangle.Contains(PointToClient(Cursor.Position)) && new RectangleF(x, y, width, height).Contains(PointToClient(Cursor.Position));

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void DrawButtonText(Graphics g, string text, Font font, Brush brush, RectangleF rect)
    {
        SizeF s = g.MeasureString(text, font);
        g.DrawString(text, font, brush, rect.X + (rect.Width - s.Width) / 2, rect.Y + (rect.Height - s.Height) / 2);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        if (mode == GameMode.Paused) mode = GameMode.Playing;
        else if (mode is GameMode.Title or GameMode.Crashed or GameMode.Won) StartRun();
        Invalidate();
    }

    private sealed class Spark(float x, float y, float vx, float vy, float radius, float life)
    {
        private float X = x, Y = y, Vx = vx, Vy = vy, Radius = radius, Life = life, MaxLife = life;
        public void Update(float dt) { X += Vx * dt; Y += Vy * dt; Vx *= .97f; Vy *= .97f; Life = Math.Max(0, Life - dt); }
        public void Draw(Graphics g)
        {
            int alpha = (int)(Math.Clamp(Life / MaxLife, 0, 1) * 210);
            using var b = new SolidBrush(Color.FromArgb(alpha, 63, 227, 255));
            g.FillEllipse(b, X - Radius, Y - Radius, Radius * 2, Radius * 2);
        }
    }
}
