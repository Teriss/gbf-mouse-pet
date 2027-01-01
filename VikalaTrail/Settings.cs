using System.Text.Json;
using Microsoft.Win32;

namespace VikalaTrail;

public sealed class PetSettings
{
    public string SelectedSkinId { get; set; } = "vikala_yukata";
    public int PetSize { get; set; } = 112;                 // 64..180 px (character standing height)
    public float FollowTightness { get; set; } = 1.0f;      // 0.45..1.80
    public int DockSpacing { get; set; } = 16;              // 0..48 px
    public bool ShowCursorAura { get; set; } = true;
    public bool FadeOnTextCursor { get; set; } = true;
    public bool RightClickAbility { get; set; } = true;
    public bool EnableIdleSkits { get; set; } = true;
    public bool EnableDizzyEasterEgg { get; set; } = true;
    public bool EnableSleepMode { get; set; } = true;
    public bool AllowScreenCapture { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool Enabled { get; set; } = true;

    private static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VikalaTrail");

    private static string SettingsPath => Path.Combine(SettingsDir, "settings_v2.json");

    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "VikalaTrail";

    public static PetSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<PetSettings>(json);
                if (loaded is not null)
                {
                    loaded.PetSize = Math.Clamp(loaded.PetSize, 64, 180);
                    loaded.FollowTightness = Math.Clamp(loaded.FollowTightness, 0.45f, 1.80f);
                    loaded.DockSpacing = Math.Clamp(loaded.DockSpacing, 0, 48);
                    return loaded;
                }
            }
        }
        catch
        {
            // fall back to defaults
        }
        return new PetSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // best effort
        }
    }

    public void ApplyStartupSetting()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key is null) return;
            if (StartWithWindows)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                    key.SetValue(RunValueName, $"\"{exe}\" --minimized");
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // ignore
        }
    }
}
