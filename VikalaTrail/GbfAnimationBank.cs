using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;

namespace VikalaTrail;

public sealed class SkinDescriptor
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string ShortName { get; init; } = "";
    public string DirectoryPath { get; init; } = "";
    public Color AccentColor { get; init; } = Color.FromArgb(232, 91, 138);
    public Color CursorCoreColor { get; init; } = Color.FromArgb(236, 92, 128);
    public Color CursorGlowColor { get; init; } = Color.FromArgb(255, 198, 118);
    public string RightClickLabel { get; init; } = "比心";
    public string WheelSpinLabel { get; init; } = "转圈";

    public Image? LoadThumbnail(int size = 36)
    {
        string[] candidates =
        {
            Path.Combine(DirectoryPath, "icon.png"),
            Path.Combine(DirectoryPath, "wait", "frame_000.png")
        };
        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            try
            {
                using var raw = new Bitmap(path);
                var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
                using var g = Graphics.FromImage(bmp);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                float scale = MathF.Min((float)size / raw.Width, (float)size / raw.Height);
                float w = raw.Width * scale;
                float h = raw.Height * scale;
                g.DrawImage(raw, (size - w) * 0.5f, (size - h) * 0.5f, w, h);
                return bmp;
            }
            catch { }
        }
        return null;
    }

    public static Color ParseHexColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            string s = hex.Trim().TrimStart('#');
            if (s.Length == 6)
            {
                int r = Convert.ToInt32(s[..2], 16);
                int g = Convert.ToInt32(s[2..4], 16);
                int b = Convert.ToInt32(s[4..6], 16);
                return Color.FromArgb(r, g, b);
            }
        }
        catch { }
        return fallback;
    }
}

public static class SkinCatalog
{
    public static string ResolveAssetsDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "assets"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "assets")),
            Path.Combine(Environment.CurrentDirectory, "assets")
        };
        foreach (var c in candidates)
        {
            if (Directory.Exists(Path.Combine(c, "skins")) || Directory.Exists(Path.Combine(c, "gbf_vikala")))
                return c;
        }
        return candidates[0];
    }

    public static string BuiltInSkinsDirectory => Path.Combine(ResolveAssetsDirectory(), "skins");

    public static string UserSkinsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VikalaTrail", "skins");

    /// <summary>
    /// Discovers all valid skin packs from built-in assets/skins and %LOCALAPPDATA%\VikalaTrail\skins.
    /// Folders starting with "_" (e.g. "_template") are ignored automatically.
    /// </summary>
    public static List<SkinDescriptor> DiscoverAll()
    {
        var map = new Dictionary<string, SkinDescriptor>(StringComparer.OrdinalIgnoreCase);

        void ScanRoot(string rootDir)
        {
            if (!Directory.Exists(rootDir)) return;
            foreach (var dir in Directory.EnumerateDirectories(rootDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string folderName = Path.GetFileName(dir);
                if (folderName.StartsWith("_", StringComparison.Ordinal)) continue;

                string metaPath = Path.Combine(dir, "skin.json");
                if (!File.Exists(metaPath))
                    metaPath = Path.Combine(dir, "meta.json");
                if (!File.Exists(metaPath)) continue;

                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
                    var root = doc.RootElement;
                    string id = root.TryGetProperty("id", out var idEl) && !string.IsNullOrWhiteSpace(idEl.GetString())
                        ? idEl.GetString()!
                        : folderName;
                    string name = root.TryGetProperty("name", out var nEl) && !string.IsNullOrWhiteSpace(nEl.GetString())
                        ? nEl.GetString()!
                        : id;
                    string shortName = root.TryGetProperty("shortName", out var snEl) && !string.IsNullOrWhiteSpace(snEl.GetString())
                        ? snEl.GetString()!
                        : name;

                    var desc = new SkinDescriptor
                    {
                        Id = id,
                        Name = name,
                        ShortName = shortName,
                        DirectoryPath = dir,
                        AccentColor = SkinDescriptor.ParseHexColor(
                            root.TryGetProperty("accentColor", out var ac) ? ac.GetString() : null,
                            Color.FromArgb(232, 91, 138)),
                        CursorCoreColor = SkinDescriptor.ParseHexColor(
                            root.TryGetProperty("cursorCoreColor", out var cc) ? cc.GetString() : null,
                            Color.FromArgb(236, 92, 128)),
                        CursorGlowColor = SkinDescriptor.ParseHexColor(
                            root.TryGetProperty("cursorGlowColor", out var cg) ? cg.GetString() : null,
                            Color.FromArgb(255, 198, 118)),
                        RightClickLabel = root.TryGetProperty("rightClickLabel", out var rc) && !string.IsNullOrWhiteSpace(rc.GetString())
                            ? rc.GetString()!
                            : "比心",
                        WheelSpinLabel = root.TryGetProperty("wheelSpinLabel", out var ws) && !string.IsNullOrWhiteSpace(ws.GetString())
                            ? ws.GetString()!
                            : "转圈"
                    };
                    map[id] = desc;
                }
                catch
                {
                    // Skip malformed skin folder safely
                }
            }
        }

        ScanRoot(BuiltInSkinsDirectory);
        ScanRoot(UserSkinsDirectory);

        // Fallback for legacy assets/gbf_vikala folder if present and no skins discovered yet
        if (map.Count == 0)
        {
            string legacyDir = Path.Combine(ResolveAssetsDirectory(), "gbf_vikala");
            if (File.Exists(Path.Combine(legacyDir, "meta.json")))
            {
                map["vikala_yukata"] = new SkinDescriptor
                {
                    Id = "vikala_yukata",
                    Name = "祭夜的子神",
                    ShortName = "祭夜的子神",
                    DirectoryPath = legacyDir
                };
            }
        }

        return map.Values.ToList();
    }
}

public sealed class MotionClip : IDisposable
{
    public string Name { get; }
    public float Fps { get; }
    public Bitmap[] Frames { get; }
    public int FrameCount => Frames.Length;
    public float DurationSec => Frames.Length / MathF.Max(1f, Fps);

    public MotionClip(string name, float fps, Bitmap[] frames)
    {
        Name = name;
        Fps = fps;
        Frames = frames;
    }

    public Bitmap GetFrameByTime(float timeSec, bool loop)
    {
        int idx = (int)MathF.Floor(MathF.Max(0f, timeSec) * Fps);
        idx = loop ? (idx % Frames.Length) : Math.Min(idx, Frames.Length - 1);
        return Frames[idx];
    }

    public Bitmap GetFrameByPhase(float normalizedPhase)
    {
        float p = normalizedPhase - MathF.Floor(normalizedPhase);
        int idx = Math.Clamp((int)MathF.Floor(p * Frames.Length), 0, Frames.Length - 1);
        return Frames[idx];
    }

    public void Dispose()
    {
        foreach (var f in Frames)
            f.Dispose();
    }
}

/// <summary>
/// Loads all motion frames and metadata for a single SkinDescriptor pack.
/// </summary>
public sealed class GbfAnimationBank : IDisposable
{
    private readonly Dictionary<string, MotionClip> _clips = new(StringComparer.OrdinalIgnoreCase);

    public SkinDescriptor Skin { get; }
    public string AssetsDirectory { get; }
    public string SkinDirectory => Skin.DirectoryPath;
    public Icon? AppIcon { get; private set; }

    public int FrameWidth { get; private set; } = 310;
    public int FrameHeight { get; private set; } = 284;
    public float OriginX { get; private set; } = 160f;
    public float OriginY { get; private set; } = 266f;
    public float BaseCharHeight { get; private set; } = 210f;

    public bool IsLoaded => _clips.Count > 0;

    public GbfAnimationBank(SkinDescriptor skin)
    {
        Skin = skin;
        AssetsDirectory = SkinCatalog.ResolveAssetsDirectory();
        LoadAll();
    }

    private void LoadAll()
    {
        var icoCandidates = new[]
        {
            Path.Combine(Skin.DirectoryPath, "icon.ico"),
            Path.Combine(AssetsDirectory, "vikala_icon.ico")
        };
        foreach (var icoPath in icoCandidates)
        {
            if (File.Exists(icoPath))
            {
                try { AppIcon = new Icon(icoPath); break; } catch { }
            }
        }

        string metaPath = Path.Combine(Skin.DirectoryPath, "skin.json");
        if (!File.Exists(metaPath))
            metaPath = Path.Combine(Skin.DirectoryPath, "meta.json");
        if (!File.Exists(metaPath))
            return;

        using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
        var root = doc.RootElement;

        FrameWidth = root.GetProperty("canvasW").GetInt32();
        FrameHeight = root.GetProperty("canvasH").GetInt32();
        OriginX = root.GetProperty("originX").GetSingle();
        OriginY = root.GetProperty("originY").GetSingle();
        BaseCharHeight = root.TryGetProperty("charHeight", out var chEl) ? chEl.GetSingle() : 210f;

        var motionsEl = root.GetProperty("motions");
        foreach (var prop in motionsEl.EnumerateObject())
        {
            string motionName = prop.Name;
            float fps = prop.Value.TryGetProperty("fps", out var fpsEl) ? fpsEl.GetSingle() : 12f;
            string mDir = Path.Combine(Skin.DirectoryPath, motionName);
            if (!Directory.Exists(mDir)) continue;

            var files = Directory.EnumerateFiles(mDir, "frame_*.png")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (files.Length == 0) continue;

            var frames = new Bitmap[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                using var rawBmp = new Bitmap(files[i]);
                var copy = new Bitmap(FrameWidth, FrameHeight, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(copy))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(rawBmp, 0, 0, FrameWidth, FrameHeight);
                }
                frames[i] = copy;
            }
            _clips[motionName] = new MotionClip(motionName, fps, frames);
        }
    }

    public MotionClip? GetClip(string name)
    {
        if (_clips.TryGetValue(name, out var clip))
            return clip;
        if (_clips.TryGetValue("wait", out var fallback))
            return fallback;
        return null;
    }

    public Bitmap? GetPreviewAvatar()
    {
        var clip = GetClip("wait");
        return clip is { FrameCount: > 0 } ? clip.Frames[0] : null;
    }

    public void Dispose()
    {
        foreach (var clip in _clips.Values)
            clip.Dispose();
        _clips.Clear();
        AppIcon?.Dispose();
    }
}
