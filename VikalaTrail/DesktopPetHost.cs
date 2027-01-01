using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace VikalaTrail;

/// <summary>
/// Manages the desktop overlay windows, global mouse hook, adaptive 60-240Hz loop, and system tray.
/// </summary>
public sealed class DesktopPetHost : IDisposable
{
    public const int HotkeyIdToggle = 0x564B;

    public PetSettings Settings { get; }
    public IReadOnlyList<SkinDescriptor> AvailableSkins => _skins;
    public GbfAnimationBank Bank { get; private set; }
    public PetEngine Engine { get; }

    private List<SkinDescriptor> _skins;
    private readonly LayeredOverlayWindow _petWindow;
    private readonly LayeredOverlayWindow _cursorWindow;
    private readonly GlobalMouseHook _mouseHook;
    private readonly System.Windows.Forms.Timer _frameTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private double _lastTickSec;
    private double _lastTopMostCheckSec;
    private double _lastRefreshQuerySec;
    private int _targetHz = 60;
    private float _auraTime = 0f;
    private bool _cursorGrabbing = false;

    public event Action? StateChanged;
    public event Action? SkinChanged;
    public event Action<string>? ShowcaseTriggered;
    public Func<bool>? SuppressDesktopOverlay { get; set; }

    public DesktopPetHost(PetSettings settings, List<SkinDescriptor> skins, GbfAnimationBank bank)
    {
        Settings = settings;
        _skins = skins;
        Bank = bank;

        NativeMethods.timeBeginPeriod(1);

        NativeMethods.GetCursorPos(out var pt);
        Engine = new PetEngine(bank, pt.X, pt.Y);

        _petWindow = new LayeredOverlayWindow();
        _cursorWindow = new LayeredOverlayWindow();

        _mouseHook = new GlobalMouseHook();
        _mouseHook.MouseMove += (x, y) => Engine.OnMouseMove(x, y, Settings.PetSize);
        _mouseHook.LeftDown += (x, y) =>
        {
            _cursorGrabbing = true;
            Engine.OnLeftDown(x, y);
        };
        _mouseHook.LeftUp += (x, y) =>
        {
            _cursorGrabbing = false;
            Engine.OnLeftUp(x, y);
        };
        _mouseHook.RightDown += (_, _) =>
        {
            if (Settings.Enabled)
                Engine.OnRightClick(Settings);
        };
        _mouseHook.MouseWheel += delta =>
        {
            if (Settings.Enabled)
                Engine.OnMouseWheel(delta);
        };

        _lastTickSec = _clock.Elapsed.TotalSeconds;
        _frameTimer = new System.Windows.Forms.Timer { Interval = 8 };
        _frameTimer.Tick += (_, _) => Tick();

        ApplySettings();
        _frameTimer.Start();
    }

    public void ApplySettings()
    {
        if (Settings.Enabled)
        {
            if (!_petWindow.Visible) _petWindow.Show();
            _petWindow.SetCaptureAllowed(Settings.AllowScreenCapture);
            if (Settings.ShowCursorAura)
            {
                if (!_cursorWindow.Visible) _cursorWindow.Show();
                _cursorWindow.SetCaptureAllowed(Settings.AllowScreenCapture);
            }
            else if (_cursorWindow.Visible)
            {
                _cursorWindow.Hide();
            }
        }
        else
        {
            if (_petWindow.Visible) _petWindow.Hide();
            if (_cursorWindow.Visible) _cursorWindow.Hide();
        }
        StateChanged?.Invoke();
    }

    public void ToggleEnabled()
    {
        Settings.Enabled = !Settings.Enabled;
        Settings.Save();
        ApplySettings();
    }

    public void TriggerShowcase(string actionKey)
    {
        Engine.TriggerShowcaseAction(actionKey);
        ShowcaseTriggered?.Invoke(actionKey);
    }

    public void ReloadSkins()
    {
        _skins = SkinCatalog.DiscoverAll();
        SkinChanged?.Invoke();
    }

    public bool SwitchSkin(string skinId)
    {
        if (string.Equals(Bank.Skin.Id, skinId, StringComparison.OrdinalIgnoreCase))
            return true;

        var target = _skins.FirstOrDefault(s => string.Equals(s.Id, skinId, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            _skins = SkinCatalog.DiscoverAll();
            target = _skins.FirstOrDefault(s => string.Equals(s.Id, skinId, StringComparison.OrdinalIgnoreCase));
        }
        if (target is null) return false;

        var newBank = new GbfAnimationBank(target);
        if (!newBank.IsLoaded)
        {
            newBank.Dispose();
            return false;
        }

        var oldBank = Bank;
        Bank = newBank;
        Engine.SwapBank(newBank);

        Settings.SelectedSkinId = target.Id;
        Settings.Save();

        SkinChanged?.Invoke();
        StateChanged?.Invoke();

        // Dispose old bank safely after all listeners (including PlaygroundPanel) have swapped references!
        oldBank.Dispose();
        return true;
    }

    private void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)(now - _lastTickSec);
        _lastTickSec = now;
        _auraTime += dt;

        if (!Settings.Enabled)
        {
            _frameTimer.Interval = 120;
            return;
        }

        var (cursorVisible, isTextCursor, isLockedByGame) = NativeMethods.QueryCursorState();
        bool suppressedByPreview = SuppressDesktopOverlay?.Invoke() == true;
        // Hide desktop overlay when cursor is inside the live preview stage, OR when a game locks/clips the cursor!
        if (isLockedByGame || suppressedByPreview)
        {
            if (_petWindow.Visible) _petWindow.Hide();
            if (_cursorWindow.Visible) _cursorWindow.Hide();
            _frameTimer.Interval = suppressedByPreview ? 33 : 80;
            return;
        }
        // If pointer is temporarily hidden while typing in a text box, treat it as reading/typing fade instead of flickering!
        bool softFade = isTextCursor || !cursorVisible;

        if (!_petWindow.Visible)
        {
            _petWindow.Show();
            _petWindow.SetCaptureAllowed(Settings.AllowScreenCapture);
        }
        if (Settings.ShowCursorAura && !_cursorWindow.Visible)
        {
            _cursorWindow.Show();
            _cursorWindow.SetCaptureAllowed(Settings.AllowScreenCapture);
        }
        else if (!Settings.ShowCursorAura && _cursorWindow.Visible)
        {
            _cursorWindow.Hide();
        }

        if (NativeMethods.GetCursorPos(out var curPt))
        {
            if (MathF.Abs(curPt.X - Engine.CursorX) > 2f || MathF.Abs(curPt.Y - Engine.CursorY) > 2f)
                Engine.OnMouseMove(curPt.X, curPt.Y, Settings.PetSize);
        }

        var screen = Screen.FromPoint(new Point((int)Engine.CursorX, (int)Engine.CursorY));
        if (now - _lastRefreshQuerySec > 1.5)
        {
            _targetHz = NativeMethods.GetMonitorRefreshRate(screen);
            _lastRefreshQuerySec = now;
        }

        Engine.Update(dt, Settings, screen.Bounds, softFade);

        int desiredHz = Engine.IsActiveForHighFps ? _targetHz : 30;
        int intervalMs = Math.Clamp((int)Math.Round(1000.0 / desiredHz), 4, 33);
        if (_frameTimer.Interval != intervalMs)
            _frameTimer.Interval = intervalMs;

        // Generous layered canvas tracking jump lift so tall Dormouse / win mice / jumps NEVER clip!
        int canvasSize = Math.Max(300, (int)(Settings.PetSize * 3.15f));
        int originX = (int)MathF.Round(Engine.PosX - canvasSize * 0.5f);
        int originY = (int)MathF.Round(Engine.PosY - Engine.CurrentLift * 0.5f - canvasSize * 0.72f);

        _petWindow.RenderFrame(originX, originY, canvasSize, canvasSize, g =>
        {
            Engine.Render(g, Settings, originX, originY, drawCursorAuraInline: false);
        });

        if (Settings.ShowCursorAura)
        {
            const int dotCanvas = 44;
            int dx = (int)MathF.Round(Engine.CursorX - dotCanvas * 0.5f);
            int dy = (int)MathF.Round(Engine.CursorY - dotCanvas * 0.5f);
            _cursorWindow.RenderFrame(dx, dy, dotCanvas, dotCanvas, g =>
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                PetEngine.DrawCursorAura(g, dotCanvas * 0.5f, dotCanvas * 0.5f, _auraTime, _cursorGrabbing, Bank.Skin.CursorCoreColor, Bank.Skin.CursorGlowColor);
            });
        }

        if (now - _lastTopMostCheckSec > 0.75)
        {
            _petWindow.EnsureTopMost();
            if (Settings.ShowCursorAura) _cursorWindow.EnsureTopMost();
            _lastTopMostCheckSec = now;
        }
    }

    public void Dispose()
    {
        _frameTimer.Stop();
        _frameTimer.Dispose();
        _mouseHook.Dispose();
        _petWindow.Dispose();
        _cursorWindow.Dispose();
        NativeMethods.timeEndPeriod(1);
    }
}
