namespace VikalaTrail;

internal static class Program
{
    private const string MutexName = "Global\\VikalaTrail_SingleInstance_Mutex_v2";

    [STAThread]
    private static void Main(string[] args)
    {
        bool minimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        string? screenshotOut = null;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--screenshot-panel", StringComparison.OrdinalIgnoreCase))
                screenshotOut = args[i + 1];
        }

        using var mutex = new Mutex(true, MutexName, out bool isFirstInstance);
        if (!isFirstInstance && screenshotOut is null)
        {
            MessageBox.Show(
                "VikalaTrail 已在后台运行，请点击右下角托盘图标打开。",
                "VikalaTrail",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        var settings = PetSettings.Load();
        var skins = SkinCatalog.DiscoverAll();
        if (skins.Count == 0)
        {
            MessageBox.Show(
                $"未找到任何皮肤包：\n{SkinCatalog.BuiltInSkinsDirectory}",
                "VikalaTrail",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        var selectedSkin = skins.FirstOrDefault(s =>
            string.Equals(s.Id, settings.SelectedSkinId, StringComparison.OrdinalIgnoreCase)) ?? skins[0];

        var bank = new GbfAnimationBank(selectedSkin);
        if (!bank.IsLoaded)
        {
            bank.Dispose();
            MessageBox.Show(
                $"皮肤加载失败：\n{selectedSkin.DirectoryPath}",
                "VikalaTrail",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        using var host = new DesktopPetHost(settings, skins, bank);
        using var panel = new ControlPanelForm(host);

        if (screenshotOut is not null)
        {
            panel.Shown += (_, _) =>
            {
                var delay = new System.Windows.Forms.Timer { Interval = 450 };
                delay.Tick += (_, _) =>
                {
                    delay.Stop();
                    delay.Dispose();
                    using var bmp = new Bitmap(panel.Width, panel.Height);
                    panel.DrawToBitmap(bmp, new Rectangle(0, 0, panel.Width, panel.Height));
                    bmp.Save(screenshotOut, System.Drawing.Imaging.ImageFormat.Png);
                    panel.ExitApp();
                };
                delay.Start();
            };
            Application.Run(panel);
            return;
        }

        if (minimized)
        {
            panel.Shown += (_, _) => panel.HideToTray();
        }

        Application.Run(panel);
    }
}
