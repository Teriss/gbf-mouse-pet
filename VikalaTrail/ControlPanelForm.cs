using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace VikalaTrail;

/// <summary>
/// Frameless, minimalist Warm-Porcelain Sakura control panel for VikalaTrail.
/// All controls are custom vector-painted for crisp DPI-independent visuals and instant skin switching.
/// </summary>
public sealed class ControlPanelForm : Form
{
    private readonly DesktopPetHost _host;
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _trayMenu;
    private readonly ToolStripMenuItem _trayToggleItem;
    private readonly ToolStripMenuItem _traySkinsMenu;

    private readonly PlaygroundPanel _playground;
    private readonly ModernPillButton _btnToggleDesktop;
    private readonly StatusPill _statusPill;
    private readonly AvatarBadge _avatarBadge;
    private readonly SkinDropdownButton _skinPicker;
    private readonly ContextMenuStrip _skinMenu;

    private readonly ModernSlider _sldSize;
    private readonly ModernSlider _sldSpeed;
    private readonly ModernSlider _sldSpace;

    private readonly ModernToggle _togAura;
    private readonly ModernToggle _togFadeText;
    private readonly ModernToggle _togRightClick;
    private readonly ModernToggle _togIdleSkits;
    private readonly ModernToggle _togDizzy;
    private readonly ModernToggle _togSleep;
    private readonly ModernToggle _togCapture;
    private readonly ModernToggle _togStartup;

    private bool _reallyExiting = false;
    private bool _syncingUi = false;

    // Warm Porcelain & Sakura Milk Palette
    private static readonly Color BgWindowTop    = Color.FromArgb(251, 248, 250);
    private static readonly Color BgWindowBottom = Color.FromArgb(244, 238, 243);
    private static readonly Color BgCard         = Color.FromArgb(255, 255, 255);
    private static readonly Color BgSoftHover    = Color.FromArgb(253, 242, 246);
    private static readonly Color BorderHairline = Color.FromArgb(236, 226, 233);
    private static readonly Color DividerLine    = Color.FromArgb(242, 234, 240);
    private static readonly Color AccentPink     = Color.FromArgb(236, 94, 139);
    private static readonly Color AccentPinkSoft = Color.FromArgb(255, 146, 180);
    private static readonly Color AccentPinkTint = Color.FromArgb(253, 238, 244);
    private static readonly Color AccentGreenBg  = Color.FromArgb(234, 249, 241);
    private static readonly Color AccentGreenFg  = Color.FromArgb(26, 152, 92);
    private static readonly Color TextPrimary    = Color.FromArgb(40, 34, 46);
    private static readonly Color TextMuted      = Color.FromArgb(142, 132, 150);

    private float DpiScale => DeviceDpi / 96f;
    private int S(float px) => (int)MathF.Round(px * DpiScale);
    private Font MakeFont(float px, FontStyle style = FontStyle.Regular) =>
        new("Microsoft YaHei UI", px * DpiScale, style, GraphicsUnit.Pixel);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW fallback for Win10
            return cp;
        }
    }

    public ControlPanelForm(DesktopPetHost host)
    {
        _host = host;

        AutoScaleMode = AutoScaleMode.None;
        Text = "VikalaTrail";
        ClientSize = new Size(S(748), S(486));
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgWindowTop;
        ForeColor = TextPrimary;
        DoubleBuffered = true;

        if (_host.Bank.AppIcon is not null)
            Icon = _host.Bank.AppIcon;

        int pad = S(22);
        int headerH = S(62);

        // Allow dragging window from top bar & background
        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                NativeMethods.BeginWindowDrag(Handle);
        };

        // ─── Custom Frameless Top Bar ───
        _avatarBadge = new AvatarBadge(DpiScale)
        {
            Location = new Point(pad, S(14)),
            Size = new Size(S(36), S(36))
        };
        _avatarBadge.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) NativeMethods.BeginWindowDrag(Handle); };

        _skinMenu = new ContextMenuStrip
        {
            Renderer = new LightMenuRenderer(),
            BackColor = BgCard,
            ForeColor = TextPrimary,
            Font = MakeFont(12.5f),
            ShowImageMargin = true,
            ShowCheckMargin = false
        };

        _skinPicker = new SkinDropdownButton(MakeFont(14f, FontStyle.Bold), DpiScale)
        {
            Location = new Point(pad + S(44), S(15)),
            Size = new Size(S(210), S(34))
        };
        _skinPicker.Click += (_, _) =>
        {
            RebuildSkinMenu();
            _skinMenu.Show(_skinPicker, new Point(0, _skinPicker.Height + S(6)));
        };

        // Top-right window controls: [● 运行中]  [—]  [×]
        int winBtnSize = S(30);
        int closeX = ClientSize.Width - pad - winBtnSize;
        int minX = closeX - winBtnSize - S(6);
        int pillW = S(84);
        int pillX = minX - pillW - S(12);

        _statusPill = new StatusPill(MakeFont(11.5f, FontStyle.Bold), DpiScale)
        {
            Location = new Point(pillX, S(18)),
            Size = new Size(pillW, S(28)),
            Cursor = Cursors.Hand
        };
        _statusPill.Click += (_, _) => _host.ToggleEnabled();

        var btnMin = new WindowIconButton(isClose: false, DpiScale)
        {
            Location = new Point(minX, S(17)),
            Size = new Size(winBtnSize, winBtnSize)
        };
        btnMin.Click += (_, _) => HideToTray();

        var btnClose = new WindowIconButton(isClose: true, DpiScale)
        {
            Location = new Point(closeX, S(17)),
            Size = new Size(winBtnSize, winBtnSize)
        };
        btnClose.Click += (_, _) => HideToTray();

        Controls.AddRange(new Control[] { _avatarBadge, _skinPicker, _statusPill, btnMin, btnClose });

        // ─── Left Column: Full-Height Airy Interactive Stage ───
        int leftW = S(366);
        int contentY = headerH + S(4);
        int cardH = ClientSize.Height - contentY - pad;

        _playground = new PlaygroundPanel(_host, DpiScale, MakeFont(11.5f, FontStyle.Bold))
        {
            Location = new Point(pad, contentY),
            Size = new Size(leftW, cardH)
        };
        Controls.Add(_playground);

        // Temporarily hide the desktop overlay pet whenever the cursor is inside the visible preview stage
        _host.SuppressDesktopOverlay = IsCursorInsideVisiblePlayground;

        // ─── Right Column: Pure White Elevated Settings Card ───
        int rightX = pad + leftW + S(16);
        int rightW = ClientSize.Width - rightX - pad;
        int rightH = cardH;

        var settingsCard = new SoftCardPanel(DpiScale)
        {
            Location = new Point(rightX, contentY),
            Size = new Size(rightW, rightH)
        };

        int cardPad = S(20);
        int innerW = rightW - cardPad * 2;
        int cy = S(18);

        _sldSize = new ModernSlider("大小", 64, 180, _host.Settings.PetSize, v => $"{v} px", MakeFont(12.5f), MakeFont(12f, FontStyle.Bold), DpiScale)
        {
            Location = new Point(cardPad, cy),
            Size = new Size(innerW, S(44))
        };
        _sldSize.ValueChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _host.Settings.PetSize = _sldSize.Value;
            _host.Settings.Save();
        };
        settingsCard.Controls.Add(_sldSize);
        cy += S(48);

        _sldSpeed = new ModernSlider("速度", 45, 180, (int)MathF.Round(_host.Settings.FollowTightness * 100f), v => $"{v}%", MakeFont(12.5f), MakeFont(12f, FontStyle.Bold), DpiScale)
        {
            Location = new Point(cardPad, cy),
            Size = new Size(innerW, S(44))
        };
        _sldSpeed.ValueChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _host.Settings.FollowTightness = _sldSpeed.Value / 100f;
            _host.Settings.Save();
        };
        settingsCard.Controls.Add(_sldSpeed);
        cy += S(48);

        _sldSpace = new ModernSlider("间距", 0, 48, _host.Settings.DockSpacing, v => $"+{v} px", MakeFont(12.5f), MakeFont(12f, FontStyle.Bold), DpiScale)
        {
            Location = new Point(cardPad, cy),
            Size = new Size(innerW, S(44))
        };
        _sldSpace.ValueChanged += (_, _) =>
        {
            if (_syncingUi) return;
            _host.Settings.DockSpacing = _sldSpace.Value;
            _host.Settings.Save();
        };
        settingsCard.Controls.Add(_sldSpace);
        cy += S(52);

        var divider = new Panel
        {
            Location = new Point(cardPad, cy),
            Size = new Size(innerW, 1),
            BackColor = DividerLine
        };
        settingsCard.Controls.Add(divider);
        cy += S(15);

        // 8 Crisp iOS-style Toggle Switches
        int colGap = S(18);
        int colW = (innerW - colGap) / 2;
        int rowH = S(33);
        var togFont = MakeFont(12.5f);

        ModernToggle AddToggle(string label, int col, int row)
        {
            var t = new ModernToggle(label, togFont, DpiScale)
            {
                Location = new Point(cardPad + col * (colW + colGap), cy + row * rowH),
                Size = new Size(colW, S(28))
            };
            settingsCard.Controls.Add(t);
            return t;
        }

        _togAura       = AddToggle("指针光点", 0, 0);
        _togFadeText   = AddToggle("打字变淡", 1, 0);
        _togRightClick = AddToggle("右键比心", 0, 1);
        _togIdleSkits  = AddToggle("待机演出", 1, 1);
        _togDizzy      = AddToggle("转圈转晕", 0, 2);
        _togSleep      = AddToggle("静止打盹", 1, 2);
        _togCapture    = AddToggle("允许录屏", 0, 3);
        _togStartup    = AddToggle("开机自启", 1, 3);

        void BindToggle(ModernToggle tg, Action<bool> setter)
        {
            tg.CheckedChanged += (_, _) =>
            {
                if (_syncingUi) return;
                setter(tg.Checked);
                _host.Settings.Save();
                _host.ApplySettings();
            };
        }

        BindToggle(_togAura, v => _host.Settings.ShowCursorAura = v);
        BindToggle(_togFadeText, v => _host.Settings.FadeOnTextCursor = v);
        BindToggle(_togRightClick, v => _host.Settings.RightClickAbility = v);
        BindToggle(_togIdleSkits, v => _host.Settings.EnableIdleSkits = v);
        BindToggle(_togDizzy, v => _host.Settings.EnableDizzyEasterEgg = v);
        BindToggle(_togSleep, v => _host.Settings.EnableSleepMode = v);
        BindToggle(_togCapture, v => _host.Settings.AllowScreenCapture = v);
        BindToggle(_togStartup, v =>
        {
            _host.Settings.StartWithWindows = v;
            _host.Settings.ApplyStartupSetting();
        });

        // Clean single full-width primary pill button at bottom
        int footerY = rightH - S(20) - S(40);
        _btnToggleDesktop = new ModernPillButton("暂停桌宠", MakeFont(13f, FontStyle.Bold), DpiScale)
        {
            Location = new Point(cardPad, footerY),
            Size = new Size(innerW, S(40))
        };
        _btnToggleDesktop.Click += (_, _) => _host.ToggleEnabled();

        settingsCard.Controls.Add(_btnToggleDesktop);
        Controls.Add(settingsCard);

        // ─── System Tray Menu ───
        _trayMenu = new ContextMenuStrip { Renderer = new LightMenuRenderer(), BackColor = BgCard, ForeColor = TextPrimary };
        var openItem = new ToolStripMenuItem("打开面板", null, (_, _) => ShowFromTray());
        _trayToggleItem = new ToolStripMenuItem("暂停桌宠", null, (_, _) => _host.ToggleEnabled());
        _traySkinsMenu = new ToolStripMenuItem("切换皮肤");
        var playMouseItem = new ToolStripMenuItem("右键动作", null, (_, _) => _host.TriggerShowcase("summon_mouse"));
        var playCottonItem = new ToolStripMenuItem("滚轮转圈", null, (_, _) => _host.TriggerShowcase("cotton_spin"));
        var playSleepItem = new ToolStripMenuItem("抱膝打盹", null, (_, _) => _host.TriggerShowcase("sleep"));
        var exitItem = new ToolStripMenuItem("退出", null, (_, _) => ExitApp());

        _trayMenu.Items.AddRange(new ToolStripItem[]
        {
            openItem,
            new ToolStripSeparator(),
            _trayToggleItem,
            _traySkinsMenu,
            new ToolStripSeparator(),
            playMouseItem,
            playCottonItem,
            playSleepItem,
            new ToolStripSeparator(),
            exitItem
        });

        _trayIcon = new NotifyIcon
        {
            Icon = _host.Bank.AppIcon ?? SystemIcons.Application,
            Text = "VikalaTrail",
            ContextMenuStrip = _trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowFromTray();

        _host.StateChanged += () =>
        {
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(SyncUiFromSettings);
        };
        _host.SkinChanged += () =>
        {
            _playground.SwapBank(_host.Bank);
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(SyncSkinUi);
        };

        SyncSkinUi();
        SyncUiFromSettings();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var bgGrad = new LinearGradientBrush(ClientRectangle, BgWindowTop, BgWindowBottom, LinearGradientMode.Vertical);
        g.FillRectangle(bgGrad, ClientRectangle);

        // Crisp subtle perimeter frame
        using var framePen = new Pen(Color.FromArgb(228, 217, 225), 1f);
        g.DrawRectangle(framePen, 0.5f, 0.5f, Width - 1f, Height - 1f);
    }

    private bool IsCursorInsideVisiblePlayground()
    {
        if (!Visible || WindowState == FormWindowState.Minimized || !IsHandleCreated || IsDisposed)
            return false;
        if (!NativeMethods.GetCursorPos(out var pt))
            return false;
        var stageScreenRect = _playground.RectangleToScreen(_playground.ClientRectangle);
        if (!stageScreenRect.Contains(pt.X, pt.Y))
            return false;
        // Verify our panel is actually the window under the cursor (not covered by another app!)
        IntPtr hwndAtPt = NativeMethods.WindowFromPoint(pt);
        return hwndAtPt != IntPtr.Zero && NativeMethods.GetAncestor(hwndAtPt, NativeMethods.GA_ROOT) == Handle;
    }

    private void SyncSkinUi()
    {
        var skin = _host.Bank.Skin;
        _skinPicker.Text = skin.ShortName;
        _avatarBadge.SetAvatar(skin.LoadThumbnail(S(32)) ?? _host.Bank.GetPreviewAvatar());
        RebuildTraySkinsMenu();
    }

    private void RebuildSkinMenu()
    {
        foreach (ToolStripItem item in _skinMenu.Items)
            item.Image?.Dispose();
        _skinMenu.Items.Clear();

        foreach (var skin in _host.AvailableSkins)
        {
            bool active = string.Equals(skin.Id, _host.Bank.Skin.Id, StringComparison.OrdinalIgnoreCase);
            string label = active ? $"{skin.Name}  ✓" : skin.Name;
            string skinId = skin.Id;
            var item = new ToolStripMenuItem(label, skin.LoadThumbnail(S(24)), (_, _) => _host.SwitchSkin(skinId))
            {
                ForeColor = active ? AccentPink : TextPrimary,
                Font = active ? MakeFont(12.5f, FontStyle.Bold) : MakeFont(12.5f)
            };
            _skinMenu.Items.Add(item);
        }

        _skinMenu.Items.Add(new ToolStripSeparator());
        _skinMenu.Items.Add(new ToolStripMenuItem("打开皮肤目录…", null, (_, _) => OpenSkinsFolder()) { ForeColor = TextMuted });
        _skinMenu.Items.Add(new ToolStripMenuItem("刷新皮肤列表", null, (_, _) => _host.ReloadSkins()) { ForeColor = TextMuted });
    }

    private void RebuildTraySkinsMenu()
    {
        _traySkinsMenu.DropDownItems.Clear();
        foreach (var skin in _host.AvailableSkins)
        {
            bool active = string.Equals(skin.Id, _host.Bank.Skin.Id, StringComparison.OrdinalIgnoreCase);
            string skinId = skin.Id;
            var item = new ToolStripMenuItem(active ? $"{skin.Name}  ✓" : skin.Name, null, (_, _) => _host.SwitchSkin(skinId))
            {
                ForeColor = active ? AccentPink : TextPrimary
            };
            _traySkinsMenu.DropDownItems.Add(item);
        }
        _traySkinsMenu.DropDownItems.Add(new ToolStripSeparator());
        _traySkinsMenu.DropDownItems.Add(new ToolStripMenuItem("刷新皮肤", null, (_, _) => _host.ReloadSkins()) { ForeColor = TextMuted });
    }

    private static void OpenSkinsFolder()
    {
        try
        {
            string dir = SkinCatalog.BuiltInSkinsDirectory;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch { }
    }

    private void SyncUiFromSettings()
    {
        _syncingUi = true;
        try
        {
            var s = _host.Settings;
            _sldSize.Value = s.PetSize;
            _sldSpeed.Value = (int)MathF.Round(s.FollowTightness * 100f);
            _sldSpace.Value = s.DockSpacing;

            _togAura.Checked = s.ShowCursorAura;
            _togFadeText.Checked = s.FadeOnTextCursor;
            _togRightClick.Checked = s.RightClickAbility;
            _togIdleSkits.Checked = s.EnableIdleSkits;
            _togDizzy.Checked = s.EnableDizzyEasterEgg;
            _togSleep.Checked = s.EnableSleepMode;
            _togCapture.Checked = s.AllowScreenCapture;
            _togStartup.Checked = s.StartWithWindows;

            _statusPill.IsRunning = s.Enabled;
            _btnToggleDesktop.Text = s.Enabled ? "暂停桌宠" : "启用桌宠";
            _btnToggleDesktop.IsPrimaryStyle = !s.Enabled;
            _trayToggleItem.Text = s.Enabled ? "暂停桌宠" : "启用桌宠";
        }
        finally
        {
            _syncingUi = false;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.EnableRoundedWindowCorners(Handle);
        NativeMethods.RegisterHotKey(
            Handle,
            DesktopPetHost.HotkeyIdToggle,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT,
            NativeMethods.VK_F10);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == DesktopPetHost.HotkeyIdToggle)
        {
            _host.ToggleEnabled();
            return;
        }
        base.WndProc(ref m);
    }

    public void HideToTray() => Hide();

    public void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    public void ExitApp()
    {
        _reallyExiting = true;
        _trayIcon.Visible = false;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_reallyExiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        NativeMethods.UnregisterHotKey(Handle, DesktopPetHost.HotkeyIdToggle);
        _host.SuppressDesktopOverlay = null;
        _trayIcon.Dispose();
        _trayMenu.Dispose();
        _skinMenu.Dispose();
        base.OnFormClosing(e);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Warm Porcelain Custom-Painted Vector Controls
    // ═══════════════════════════════════════════════════════════════════════════

    private static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
    {
        float d = MathF.Min(radius * 2f, MathF.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d <= 0.5f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color SampleWindowBg(Control ctrl)
    {
        if (ctrl.TopLevelControl is Form f && f.ClientSize.Height > 0)
        {
            float t = Math.Clamp((ctrl.Top + ctrl.Height * 0.5f) / f.ClientSize.Height, 0f, 1f);
            int r = (int)MathF.Round(BgWindowTop.R + (BgWindowBottom.R - BgWindowTop.R) * t);
            int g = (int)MathF.Round(BgWindowTop.G + (BgWindowBottom.G - BgWindowTop.G) * t);
            int b = (int)MathF.Round(BgWindowTop.B + (BgWindowBottom.B - BgWindowTop.B) * t);
            return Color.FromArgb(r, g, b);
        }
        return BgWindowTop;
    }

    private sealed class AvatarBadge : Control
    {
        private readonly float _scale;
        private Image? _img;

        public AvatarBadge(float scale)
        {
            _scale = scale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public void SetAvatar(Image? img)
        {
            _img = img;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            using var clear = new SolidBrush(BgWindowTop);
            g.FillRectangle(clear, ClientRectangle);

            var rect = new RectangleF(1f, 1f, Width - 2.5f, Height - 2.5f);
            using var shadow = new SolidBrush(Color.FromArgb(16, 120, 60, 88));
            g.FillEllipse(shadow, rect.X, rect.Y + 1.2f * _scale, rect.Width, rect.Height);

            using var fill = new SolidBrush(BgCard);
            using var rim = new Pen(BorderHairline, 1f);
            g.FillEllipse(fill, rect);
            g.DrawEllipse(rim, rect);

            if (_img is not null)
            {
                using var clip = new GraphicsPath();
                clip.AddEllipse(rect.X + 2f, rect.Y + 2f, rect.Width - 4f, rect.Height - 4f);
                var saved = g.Save();
                g.SetClip(clip);
                g.DrawImage(_img, rect.X + 2f, rect.Y + 2f, rect.Width - 4f, rect.Height - 4f);
                g.Restore(saved);
            }
        }
    }

    private sealed class WindowIconButton : Control
    {
        private readonly bool _isClose;
        private readonly float _scale;
        private bool _hover;

        public WindowIconButton(bool isClose, float scale)
        {
            _isClose = isClose;
            _scale = scale;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using var clear = new SolidBrush(BgWindowTop);
            g.FillRectangle(clear, ClientRectangle);

            if (_hover)
            {
                var r = new RectangleF(1f, 1f, Width - 2f, Height - 2f);
                using var fill = new SolidBrush(_isClose ? Color.FromArgb(253, 232, 238) : Color.FromArgb(238, 230, 236));
                g.FillEllipse(fill, r);
            }

            float cx = Width * 0.5f;
            float cy = Height * 0.5f;
            Color iconCol = _hover && _isClose ? AccentPink : TextMuted;
            using var pen = new Pen(iconCol, 1.6f * _scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };

            if (_isClose)
            {
                float d = 4.2f * _scale;
                g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d);
            }
            else
            {
                float d = 4.8f * _scale;
                g.DrawLine(pen, cx - d, cy, cx + d, cy);
            }
        }
    }

    private sealed class SkinDropdownButton : Control
    {
        private readonly Font _font;
        private readonly float _scale;
        private bool _hover;

        public SkinDropdownButton(Font font, float scale)
        {
            _font = font;
            _scale = scale;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var clear = new SolidBrush(BgWindowTop);
            g.FillRectangle(clear, ClientRectangle);

            var sz = g.MeasureString(Text, _font);
            float pillW = MathF.Min(Width - 4f, sz.Width + 34f * _scale);
            var rect = new RectangleF(0.5f, 1f, pillW, Height - 3f);

            using var shadowPath = CreateRoundedRect(new RectangleF(rect.X, rect.Y + 1.5f * _scale, rect.Width, rect.Height), 11f * _scale);
            using var shadowBrush = new SolidBrush(Color.FromArgb(_hover ? 18 : 10, 120, 60, 88));
            g.FillPath(shadowBrush, shadowPath);

            using var path = CreateRoundedRect(rect, 11f * _scale);
            using var fill = new SolidBrush(_hover ? BgSoftHover : BgCard);
            using var pen = new Pen(_hover ? Color.FromArgb(242, 198, 214) : BorderHairline, 1f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);

            float padL = 12f * _scale;
            using var txtBrush = new SolidBrush(TextPrimary);
            using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
            g.DrawString(Text, _font, txtBrush, new RectangleF(padL, rect.Y, pillW - padL - 20f * _scale, rect.Height), sf);

            float cx = pillW - 14f * _scale;
            float cy = rect.Y + rect.Height * 0.52f;
            float cw = 3.8f * _scale;
            float ch = 2.4f * _scale;
            using var chevPen = new Pen(_hover ? AccentPink : TextMuted, 1.6f * _scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(chevPen, new[]
            {
                new PointF(cx - cw, cy - ch),
                new PointF(cx, cy + ch),
                new PointF(cx + cw, cy - ch)
            });
        }
    }

    private sealed class SoftCardPanel : Panel
    {
        private readonly float _scale;

        public SoftCardPanel(float scale)
        {
            _scale = scale;
            DoubleBuffered = true;
            BackColor = BgCard;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var clear = new SolidBrush(SampleWindowBg(this));
            g.FillRectangle(clear, ClientRectangle);

            float r = 18f * _scale;
            var cardRect = new RectangleF(1f, 1f, Width - 3f, Height - 4f);

            using (var sh = CreateRoundedRect(new RectangleF(cardRect.X, cardRect.Y + 2f * _scale, cardRect.Width, cardRect.Height), r))
            using (var shBrush = new SolidBrush(Color.FromArgb(14, 110, 62, 86)))
                g.FillPath(shBrush, sh);

            using var path = CreateRoundedRect(cardRect, r);
            using var fill = new SolidBrush(BgCard);
            using var pen = new Pen(BorderHairline, 1f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
    }

    private sealed class StatusPill : Control
    {
        private readonly Font _font;
        private readonly float _scale;
        private bool _isRunning = true;
        private bool _hover = false;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsRunning
        {
            get => _isRunning;
            set { if (_isRunning != value) { _isRunning = value; Invalidate(); } }
        }

        public StatusPill(Font font, float scale)
        {
            _font = font;
            _scale = scale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var bgClear = new SolidBrush(BgWindowTop);
            g.FillRectangle(bgClear, ClientRectangle);

            var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using var path = CreateRoundedRect(rect, Height * 0.5f);

            Color fillCol = _isRunning
                ? (_hover ? Color.FromArgb(220, 244, 232) : AccentGreenBg)
                : (_hover ? Color.FromArgb(248, 226, 235) : AccentPinkTint);
            Color borderCol = _isRunning
                ? Color.FromArgb(182, 232, 206)
                : Color.FromArgb(242, 198, 214);
            Color dotCol = _isRunning ? AccentGreenFg : AccentPink;
            Color txtCol = _isRunning ? Color.FromArgb(20, 128, 76) : Color.FromArgb(196, 62, 106);

            using var fill = new SolidBrush(fillCol);
            using var pen = new Pen(borderCol, 1f);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);

            float dotR = 3.3f * _scale;
            float dotX = 13f * _scale;
            float dotY = Height * 0.5f;
            using var dotBrush = new SolidBrush(dotCol);
            g.FillEllipse(dotBrush, dotX - dotR, dotY - dotR, dotR * 2f, dotR * 2f);

            string label = _isRunning ? "运行中" : "已暂停";
            using var txtBrush = new SolidBrush(txtCol);
            using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
            g.DrawString(label, _font, txtBrush, new RectangleF(dotX + 8.5f * _scale, 0, Width - dotX - 10f * _scale, Height), sf);
        }
    }

    private sealed class ModernPillButton : Control
    {
        private readonly Font _font;
        private readonly float _scale;
        private bool _isPrimaryStyle;
        private bool _hover, _pressed;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsPrimaryStyle
        {
            get => _isPrimaryStyle;
            set { if (_isPrimaryStyle != value) { _isPrimaryStyle = value; Invalidate(); } }
        }

        public ModernPillButton(string text, Font font, float scale)
        {
            Text = text;
            _font = font;
            _scale = scale;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var clear = new SolidBrush(BgCard);
            g.FillRectangle(clear, ClientRectangle);

            var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using var path = CreateRoundedRect(rect, 12f * _scale);

            if (_isPrimaryStyle)
            {
                Color c1 = _pressed ? Color.FromArgb(214, 72, 118) : (_hover ? Color.FromArgb(244, 108, 152) : AccentPink);
                Color c2 = _pressed ? Color.FromArgb(232, 98, 140) : (_hover ? Color.FromArgb(255, 148, 182) : Color.FromArgb(246, 128, 166));
                using var grad = new LinearGradientBrush(rect, c1, c2, LinearGradientMode.Horizontal);
                g.FillPath(grad, path);

                using var txtBrush = new SolidBrush(Color.White);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(Text, _font, txtBrush, rect, sf);
            }
            else
            {
                Color fillCol = _pressed ? Color.FromArgb(248, 224, 234) : (_hover ? AccentPinkTint : Color.FromArgb(248, 244, 247));
                Color borderCol = _hover ? Color.FromArgb(242, 194, 212) : BorderHairline;
                using var fill = new SolidBrush(fillCol);
                using var pen = new Pen(borderCol, 1f);
                g.FillPath(fill, path);
                g.DrawPath(pen, path);

                using var txtBrush = new SolidBrush(_hover ? AccentPink : TextPrimary);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(Text, _font, txtBrush, rect, sf);
            }
        }
    }

    private sealed class ModernSlider : Control
    {
        private readonly string _label;
        private readonly int _min;
        private readonly int _max;
        private readonly Func<int, string> _fmt;
        private readonly Font _labelFont;
        private readonly Font _valFont;
        private readonly float _scale;
        private int _value;
        private bool _dragging;
        private bool _hover;

        public event EventHandler? ValueChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Value
        {
            get => _value;
            set
            {
                int clamped = Math.Clamp(value, _min, _max);
                if (_value != clamped)
                {
                    _value = clamped;
                    Invalidate();
                    ValueChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public ModernSlider(string label, int min, int max, int initial, Func<int, string> fmt, Font labelFont, Font valFont, float scale)
        {
            _label = label;
            _min = min;
            _max = max;
            _value = Math.Clamp(initial, min, max);
            _fmt = fmt;
            _labelFont = labelFont;
            _valFont = valFont;
            _scale = scale;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        private float TrackPad => 9f * _scale;

        private void UpdateFromMouse(int mx)
        {
            float pad = TrackPad;
            float usable = MathF.Max(1f, Width - pad * 2f);
            float t = Math.Clamp((mx - pad) / usable, 0f, 1f);
            Value = _min + (int)MathF.Round(t * (_max - _min));
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                Capture = true;
                UpdateFromMouse(e.X);
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (_dragging) UpdateFromMouse(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging) { _dragging = false; Capture = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var clear = new SolidBrush(BgCard);
            g.FillRectangle(clear, ClientRectangle);

            float labelH = 19f * _scale;
            using var lblBrush = new SolidBrush(TextPrimary);
            using var valBrush = new SolidBrush(TextMuted);
            using var sfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
            using var sfRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
            g.DrawString(_label, _labelFont, lblBrush, new RectangleF(0, 0, Width * 0.6f, labelH), sfLeft);
            g.DrawString(_fmt(_value), _valFont, valBrush, new RectangleF(Width * 0.4f, 0, Width * 0.6f, labelH), sfRight);

            float pad = TrackPad;
            float trackH = 5f * _scale;
            float trackY = labelH + (Height - labelH) * 0.54f;
            float trackW = Width - pad * 2f;
            float ratio = (_max > _min) ? (float)(_value - _min) / (_max - _min) : 0f;
            float thumbX = pad + trackW * ratio;

            using (var bgTrack = CreateRoundedRect(new RectangleF(pad, trackY - trackH * 0.5f, trackW, trackH), trackH * 0.5f))
            using (var bgBrush = new SolidBrush(Color.FromArgb(240, 232, 238)))
                g.FillPath(bgBrush, bgTrack);

            float fillW = MathF.Max(trackH, trackW * ratio);
            using (var activeTrack = CreateRoundedRect(new RectangleF(pad, trackY - trackH * 0.5f, fillW, trackH), trackH * 0.5f))
            using (var grad = new LinearGradientBrush(new PointF(pad, trackY), new PointF(pad + trackW, trackY), AccentPink, AccentPinkSoft))
                g.FillPath(grad, activeTrack);

            float thumbR = (_dragging || _hover ? 7.8f : 6.8f) * _scale;
            using (var sh = new SolidBrush(Color.FromArgb(30, 140, 56, 90)))
                g.FillEllipse(sh, thumbX - thumbR, trackY - thumbR + 1.5f * _scale, thumbR * 2f, thumbR * 2f);

            using var thumbFill = new SolidBrush(Color.White);
            using var thumbRim = new Pen(AccentPink, 1.8f * _scale);
            g.FillEllipse(thumbFill, thumbX - thumbR, trackY - thumbR, thumbR * 2f, thumbR * 2f);
            g.DrawEllipse(thumbRim, thumbX - thumbR, trackY - thumbR, thumbR * 2f, thumbR * 2f);
        }
    }

    private sealed class ModernToggle : Control
    {
        private readonly string _label;
        private readonly Font _font;
        private readonly float _scale;
        private bool _checked;
        private bool _hover;

        public event EventHandler? CheckedChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked != value)
                {
                    _checked = value;
                    Invalidate();
                    CheckedChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public ModernToggle(string label, Font font, float scale)
        {
            _label = label;
            _font = font;
            _scale = scale;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var clear = new SolidBrush(BgCard);
            g.FillRectangle(clear, ClientRectangle);

            float swW = 34f * _scale;
            float swH = 19f * _scale;
            float swX = Width - swW - 1f;
            float swY = (Height - swH) * 0.5f;

            using var txtBrush = new SolidBrush(_hover ? AccentPink : TextPrimary);
            using var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center };
            g.DrawString(_label, _font, txtBrush, new RectangleF(0, 0, swX - 6f * _scale, Height), sf);

            using var trackPath = CreateRoundedRect(new RectangleF(swX, swY, swW, swH), swH * 0.5f);
            Color trackCol = _checked
                ? (_hover ? Color.FromArgb(245, 112, 154) : AccentPink)
                : (_hover ? Color.FromArgb(220, 212, 219) : Color.FromArgb(232, 224, 231));
            using var trackBrush = new SolidBrush(trackCol);
            g.FillPath(trackBrush, trackPath);

            float pad = 2.5f * _scale;
            float knobD = swH - pad * 2f;
            float knobX = _checked ? (swX + swW - pad - knobD) : (swX + pad);
            float knobY = swY + pad;

            using var knobShadow = new SolidBrush(Color.FromArgb(32, 90, 50, 70));
            g.FillEllipse(knobShadow, knobX, knobY + 1f * _scale, knobD, knobD);
            using var knobBrush = new SolidBrush(Color.White);
            g.FillEllipse(knobBrush, knobX, knobY, knobD, knobD);
        }
    }

    private sealed class LightMenuRenderer : ToolStripProfessionalRenderer
    {
        public LightMenuRenderer() : base(new LightColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.ForeColor;
            base.OnRenderItemText(e);
        }
    }

    private sealed class LightColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => BgCard;
        public override Color ImageMarginGradientBegin => BgCard;
        public override Color ImageMarginGradientMiddle => BgCard;
        public override Color ImageMarginGradientEnd => BgCard;
        public override Color MenuBorder => BorderHairline;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => BgSoftHover;
        public override Color SeparatorDark => DividerLine;
        public override Color SeparatorLight => DividerLine;
    }

    private sealed class PlaygroundPanel : Panel
    {
        private readonly DesktopPetHost _host;
        private readonly PetEngine _previewEngine;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private readonly float _scale;
        private readonly Font _badgeFont;
        private double _lastSec;

        public PlaygroundPanel(DesktopPetHost host, float scale, Font badgeFont)
        {
            _host = host;
            _scale = scale;
            _badgeFont = badgeFont;
            DoubleBuffered = true;
            BackColor = BgWindowTop;
            Cursor = Cursors.Hand;

            _previewEngine = new PetEngine(host.Bank, 182f * scale, 212f * scale);
            _lastSec = _sw.Elapsed.TotalSeconds;

            _host.ShowcaseTriggered += actionKey =>
            {
                if (IsHandleCreated && !IsDisposed)
                    BeginInvoke(() => _previewEngine.TriggerShowcaseAction(actionKey));
            };

            _timer = new System.Windows.Forms.Timer { Interval = 16 };
            _timer.Tick += (_, _) =>
            {
                if (!Visible) return;
                double now = _sw.Elapsed.TotalSeconds;
                float dt = (float)(now - _lastSec);
                _lastSec = now;
                _previewEngine.Update(dt, _host.Settings, new Rectangle(0, 0, Width, Height), isTextCursor: false);
                Invalidate();
            };
            _timer.Start();

            MouseMove += (_, e) => _previewEngine.OnMouseMove(e.X, e.Y, _host.Settings.PetSize);
            MouseDown += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                    _previewEngine.OnLeftDown(e.X, e.Y);
                else if (e.Button == MouseButtons.Right)
                    _previewEngine.OnRightClick(_host.Settings);
            };
            MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                    _previewEngine.OnLeftUp(e.X, e.Y);
            };
            MouseWheel += (_, e) => _previewEngine.OnMouseWheel(e.Delta);
        }

        public void SwapBank(GbfAnimationBank newBank)
        {
            _previewEngine.SwapBank(newBank);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using var clear = new SolidBrush(SampleWindowBg(this));
            g.FillRectangle(clear, ClientRectangle);

            float radius = 18f * _scale;
            var outerRect = new RectangleF(1f, 1f, Width - 3f, Height - 4f);

            // Soft floating shadow
            using (var sh = CreateRoundedRect(new RectangleF(outerRect.X, outerRect.Y + 2f * _scale, outerRect.Width, outerRect.Height), radius))
            using (var shBrush = new SolidBrush(Color.FromArgb(14, 110, 62, 86)))
                g.FillPath(shBrush, sh);

            using var clipPath = CreateRoundedRect(outerRect, radius);
            var saved = g.Save();
            g.SetClip(clipPath);

            // Soft porcelain-blush studio stage gradient
            using (var bgBrush = new LinearGradientBrush(
                outerRect,
                Color.FromArgb(255, 254, 255),
                Color.FromArgb(252, 244, 248),
                LinearGradientMode.Vertical))
            {
                g.FillRectangle(bgBrush, outerRect);
            }

            // Warm pastel sakura halo behind Vikala
            using (var glowPath = new GraphicsPath())
            {
                float gx = Width * 0.5f;
                float gy = Height * 0.54f;
                float gr = Width * 0.48f;
                glowPath.AddEllipse(gx - gr, gy - gr, gr * 2f, gr * 2f);
                using var pgb = new PathGradientBrush(glowPath)
                {
                    CenterColor = Color.FromArgb(34, 255, 164, 198),
                    SurroundColors = new[] { Color.FromArgb(0, 255, 164, 198) }
                };
                g.FillPath(pgb, glowPath);
            }

            // Delicate rose-taupe studio dot grid
            int step = (int)MathF.Round(26f * _scale);
            using (var dotBrush = new SolidBrush(Color.FromArgb(40, 196, 162, 178)))
            {
                for (int x = step; x < Width; x += step)
                    for (int y = step; y < Height; y += step)
                        g.FillEllipse(dotBrush, x - 1f, y - 1f, 2f, 2f);
            }

            _previewEngine.Render(g, _host.Settings, 0, 0, drawCursorAuraInline: true);

            // Crisp frosted porcelain state pill bottom-left
            string badge = _previewEngine.StatusBadgeText;
            var textSz = g.MeasureString(badge, _badgeFont);
            float pillPadX = 11f * _scale;
            float pillH = 25f * _scale;
            var pillRect = new RectangleF(13f * _scale, Height - pillH - 14f * _scale, textSz.Width + pillPadX * 1.5f, pillH);
            using (var pillPath = CreateRoundedRect(pillRect, pillH * 0.5f))
            using (var pillFill = new SolidBrush(Color.FromArgb(228, 255, 255, 255)))
            using (var pillPen = new Pen(Color.FromArgb(236, 222, 230), 1f))
            {
                g.FillPath(pillFill, pillPath);
                g.DrawPath(pillPen, pillPath);
            }
            using (var txtBrush = new SolidBrush(TextMuted))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(badge, _badgeFont, txtBrush, pillRect, sf);
            }

            g.Restore(saved);

            using var borderPen = new Pen(BorderHairline, 1f);
            g.DrawPath(borderPen, clipPath);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
