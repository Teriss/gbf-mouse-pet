using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VikalaTrail;

public enum PetState
{
    Idle,
    IdleSkit,
    Walking,
    Running,
    JumpAir,
    JumpLand,
    CottonSpin,
    SummonMouse,
    HappyDance,
    Grabbing,
    Dizzy,
    Sleeping,
    Startled
}

public sealed class PetParticle
{
    public float X, Y;
    public float Vx, Vy;
    public float Age, Life;
    public float Size;
    public float Rotation, Spin;
    public Color Color;
    public ParticleKind Kind;
    public string? Text;
}

public enum ParticleKind
{
    Star,
    SparkDot,
    Note,
    Heart,
    Dust,
    SleepZ
}

/// <summary>
/// Silky 28-frame hand-drawn desktop pet engine with:
/// - Speed-based 3-tier locomotion (Idle / 8-frame Walk / 8-frame Run) with hysteresis & shared gait phase sync
/// - Smooth alpha cross-fade blending (~0.11s) between ANY two states so Jump -> Walk -> Run is seamlessly connected!
/// - Two-stage Jump (airborne peace jump -> cushioned landing frame -> smooth transition into running)
/// </summary>
public sealed class PetEngine
{
    private GbfAnimationBank _bank;
    private readonly Random _rng = new();
    private readonly List<PetParticle> _particles = new(72);

    public float PosX { get; private set; }
    public float PosY { get; private set; }
    public float VelX { get; private set; }
    public float VelY { get; private set; }
    public float CurrentLift { get; private set; }

    public float CursorX { get; private set; }
    public float CursorY { get; private set; }

    public PetState State { get; private set; } = PetState.Idle;
    public string CurrentClipName { get; private set; } = "wait";
    public string StatusBadgeText { get; private set; } = "待机";

    // Animation clocks & gait phase synchronization (Walk & Run share phase so legs NEVER snap!)
    private float _clipTime = 0f;
    private bool _clipLoop = true;
    private float _clipSpeed = 1f;
    private float _gaitCyclePhase = 0f; // [0..1) shared across 8-frame Walk and 8-frame Run!
    private bool _isRunningTier = false; // Hysteresis state between Walk and Run

    // Smooth cross-fade state between animations (eliminates abrupt hard cuts!)
    private Bitmap? _fadeFromBmp = null;
    private float _fadeProgress = 1f;
    private float _fadeDuration = 0.11f;

    // Smooth visual transform state
    private float _facingTarget = 1f;
    private float _facingScale = 1f;
    private float _facingVel = 0f;

    private float _tiltDeg = 0f;
    private float _pendulumDeg = 0f;
    private float _pendulumVel = 0f;

    private float _jumpHeight = 0f;
    private float _jumpVel = 0f;
    private float _squashX = 1f;
    private float _squashY = 1f;
    private float _squashVel = 0f;

    private float _opacity = 1f;
    private float _time = 0f;
    private float _stillTime = 0f;
    private float _skitCooldown = 5.0f;
    private float _dustTimer = 0f;
    private float _sleepZTimer = 0f;

    // Interaction timers
    private bool _leftDown = false;
    private float _leftDownTime = 0f;
    private float _leftDownX = 0f;
    private float _leftDownY = 0f;
    private bool _isGrabbing = false;
    private float _lastClickTime = -10f;
    private float _landCushionTimer = 0f;
    private float _lockTimer = 0f;
    private float _startleTimer = 0f;
    private float _dizzyTimer = 0f;
    private float _demoSleepTimer = 0f;
    private float _prevCursorX = 0f;
    private float _cursorVxSmooth = 0f;

    // Cotton-candy 360° spin queue & 10-turn continuous same-direction dizzy easter egg!
    private int _cottonSpinRemaining = 0;
    private int _cottonSpinDir = 1; // +1 forward, -1 reverse
    private float _cottonSpinPhase = 0f; // [0..1) per full 360° turn
    private int _consecutiveSpinCount = 0;
    private int _consecutiveSpinDir = 0;
    private float _spinStreakIdleTimer = 0f;
    private bool IsCottonSpinning => _cottonSpinRemaining > 0;

    // Smart dock side
    private float _dockSideX = 1f;
    private float _dockSideY = -1f;

    public bool IsActiveForHighFps =>
        State != PetState.Idle && State != PetState.Sleeping
        || MathF.Abs(VelX) + MathF.Abs(VelY) > 2.0f
        || IsCottonSpinning
        || _jumpHeight > 0.3f
        || _fadeProgress < 1f
        || _particles.Count > 0
        || _stillTime < 2.5f;

    public PetEngine(GbfAnimationBank bank, float startX, float startY)
    {
        _bank = bank;
        PosX = startX + 42f;
        PosY = startY - 22f;
        CursorX = _prevCursorX = startX;
        CursorY = startY;
        SwitchClip("wait", loop: true, speed: 1f, fadeSec: 0f);
    }

    /// <summary>
    /// Hot-swaps the active skin animation bank seamlessly without interrupting the pet position.
    /// </summary>
    public void SwapBank(GbfAnimationBank newBank)
    {
        _fadeFromBmp = null;
        _fadeProgress = 1f;
        _bank = newBank;
        _clipTime = 0f;
        if (_bank.GetClip(CurrentClipName) is null)
            SwitchClip("wait", loop: true, speed: 1f, fadeSec: 0f, forceRestart: true);
    }

    private Bitmap? GetCurrentRawFrame()
    {
        var clip = _bank.GetClip(CurrentClipName);
        if (clip is null) return null;
        if (CurrentClipName is "walk" or "run")
            return clip.GetFrameByPhase(_gaitCyclePhase);
        if (CurrentClipName == "cotton_spin")
        {
            float p = _cottonSpinDir >= 0 ? _cottonSpinPhase : (1f - _cottonSpinPhase);
            return clip.GetFrameByPhase(p);
        }
        return clip.GetFrameByTime(_clipTime, _clipLoop);
    }

    private void SwitchClip(string clipName, bool loop, float speed = 1f, float fadeSec = 0.11f, bool forceRestart = false)
    {
        if (CurrentClipName == clipName && _clipLoop == loop && !forceRestart)
        {
            _clipSpeed = speed;
            return;
        }

        // Snapshot current frame for silky alpha cross-fade!
        if (fadeSec > 0.01f)
        {
            _fadeFromBmp = GetCurrentRawFrame();
            _fadeProgress = 0f;
            _fadeDuration = fadeSec;
        }
        else
        {
            _fadeFromBmp = null;
            _fadeProgress = 1f;
        }

        CurrentClipName = clipName;
        _clipLoop = loop;
        _clipSpeed = speed;
        _clipTime = 0f;
    }

    public void TriggerShowcaseAction(string actionKey)
    {
        _stillTime = 0f;
        _dizzyTimer = 0f;
        _demoSleepTimer = 0f;
        _lockTimer = 0f;
        _landCushionTimer = 0f;

        switch (actionKey)
        {
            case "summon_mouse":
                _cottonSpinRemaining = 0;
                State = PetState.SummonMouse;
                SwitchClip("summon_mouse", loop: false, speed: 1f, fadeSec: 0.09f, forceRestart: true);
                _lockTimer = (_bank.GetClip("summon_mouse")?.DurationSec ?? 1.65f);
                StatusBadgeText = _bank.Skin.RightClickLabel;
                SpawnBurst(PosX, PosY - 62f, 8, ParticleKind.Heart, Color.FromArgb(255, 114, 156));
                SpawnBurst(PosX, PosY - 56f, 5, ParticleKind.Star, Color.FromArgb(255, 224, 96));
                break;

            case "cotton_spin":
                _cottonSpinDir = 1;
                _cottonSpinRemaining = 2;
                _cottonSpinPhase = 0f;
                State = PetState.CottonSpin;
                SwitchClip("cotton_spin", loop: true, speed: 1f, fadeSec: 0.08f, forceRestart: true);
                StatusBadgeText = _bank.Skin.WheelSpinLabel;
                SpawnBurst(PosX, PosY - 54f, 6, ParticleKind.Star, Color.FromArgb(255, 226, 122));
                SpawnBurst(PosX, PosY - 58f, 4, ParticleKind.Heart, Color.FromArgb(255, 156, 198));
                break;

            case "dizzy":
                _cottonSpinRemaining = 0;
                State = PetState.Dizzy;
                _dizzyTimer = 3.5f;
                SwitchClip("dizzy", loop: true, speed: 1f, fadeSec: 0.12f);
                StatusBadgeText = "转晕";
                SpawnBurst(PosX, PosY - 42f, 5, ParticleKind.Star, Color.FromArgb(255, 224, 92));
                break;

            case "sleep":
                _cottonSpinRemaining = 0;
                State = PetState.Sleeping;
                _demoSleepTimer = 5.0f;
                SwitchClip("sleep", loop: true, speed: 1f, fadeSec: 0.16f);
                StatusBadgeText = "打盹";
                break;
        }
    }

    public void OnMouseMove(float x, float y, float petSize = 112f)
    {
        float dx = x - CursorX;
        float dy = y - CursorY;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        CursorX = x;
        CursorY = y;

        if (dist > 0.8f)
        {
            if (State == PetState.Sleeping && _demoSleepTimer <= 0f)
            {
                // Cute 2-stage startled wake-up: sleep bubble pops! "!" exclamation pops! startled hop -> sleepy blink!
                State = PetState.Startled;
                _startleTimer = 0.56f;
                _lockTimer = 0f;
                SwitchClip("grab", loop: true, speed: 1.25f, fadeSec: 0.06f);
                StatusBadgeText = "惊醒";
                TriggerBounce(205f, 0.20f);
                // Pop the sleep bubble into sparkling droplets right near her face!
                SpawnBurst(PosX + _facingTarget * petSize * 0.12f, PosY - petSize * 0.42f, 7, ParticleKind.SparkDot, Color.FromArgb(195, 232, 255));
                SpawnBurst(PosX, PosY - petSize * 0.72f, 4, ParticleKind.Star, Color.FromArgb(255, 224, 108));
            }
            if (_demoSleepTimer > 0f && dist > 16f)
            {
                _demoSleepTimer = 0f;
                State = PetState.Startled;
                _startleTimer = 0.56f;
                SwitchClip("grab", loop: true, speed: 1.25f, fadeSec: 0.06f);
                StatusBadgeText = "惊醒";
                TriggerBounce(205f, 0.20f);
                SpawnBurst(PosX + _facingTarget * petSize * 0.12f, PosY - petSize * 0.42f, 7, ParticleKind.SparkDot, Color.FromArgb(195, 232, 255));
            }
            _stillTime = 0f;

            // Right-click SummonMouse is NEVER interrupted by mouse movement — Vikala keeps performing while smoothly gliding along!
            if (State is PetState.IdleSkit or PetState.HappyDance)
            {
                float distToPet = MathF.Sqrt((x - PosX) * (x - PosX) + (y - (PosY - petSize * 0.5f)) * (y - (PosY - petSize * 0.5f)));
                if (distToPet > petSize * 0.85f)
                    _lockTimer = 0f;
            }
        }
    }

    public void OnLeftDown(float x, float y)
    {
        CursorX = x;
        CursorY = y;
        _leftDown = true;
        _leftDownTime = 0f;
        _leftDownX = x;
        _leftDownY = y;
        _isGrabbing = false;
        _demoSleepTimer = 0f;
        _stillTime = 0f;

        if (State == PetState.Sleeping)
        {
            State = PetState.Idle;
            TriggerBounce(150f, 0.14f);
        }
    }

    public void OnLeftUp(float x, float y)
    {
        CursorX = x;
        CursorY = y;
        bool wasGrab = _isGrabbing;
        bool wasShortClick = _leftDown && !wasGrab && _leftDownTime < 0.28f;

        _leftDown = false;
        _isGrabbing = false;
        _stillTime = 0f;

        if (wasGrab)
        {
            // Smooth cushioned landing pose after being carried!
            State = PetState.JumpLand;
            SwitchClip("jump_land", loop: true, speed: 1f, fadeSec: 0.09f);
            _landCushionTimer = 0.18f;
            _gaitCyclePhase = 0f; // Align next step cleanly to contact frame!
            TriggerBounce(125f, 0.14f);
            SpawnBurst(PosX, PosY - 18f, 5, ParticleKind.SparkDot, Color.FromArgb(255, 204, 130));
        }
        else if (wasShortClick && _dizzyTimer <= 0f)
        {
            bool isDouble = (_time - _lastClickTime) < 0.36f;
            _lastClickTime = _time;

            if (isDouble)
            {
                State = PetState.HappyDance;
                SwitchClip("happy_dance", loop: false, speed: 1f, fadeSec: 0.09f, forceRestart: true);
                _lockTimer = 1.35f;
                StatusBadgeText = "欢呼";
                TriggerBounce(245f, 0.18f);
                SpawnBurst(PosX, PosY - 54f, 8, ParticleKind.Heart, Color.FromArgb(255, 114, 152));
                SpawnBurst(PosX, PosY - 58f, 5, ParticleKind.Note, Color.FromArgb(255, 224, 96));
            }
            else
            {
                // Stage 1 of Jump: Airborne cheer jump -> Stage 2 cushioned landing -> seamless blend into Walk/Run!
                State = PetState.JumpAir;
                SwitchClip("jump_up", loop: true, speed: 1f, fadeSec: 0.08f, forceRestart: true);
                _lockTimer = 0f;
                StatusBadgeText = "跳跃";
                TriggerBounce(235f, 0.17f);
                SpawnBurst(PosX, PosY - 54f, 7, ParticleKind.Star, Color.FromArgb(255, 222, 86));
                SpawnBurst(PosX, PosY - 58f, 2, ParticleKind.Note, Color.FromArgb(255, 116, 150));
            }
        }
    }

    public void OnRightClick(PetSettings settings)
    {
        _stillTime = 0f;
        _dizzyTimer = 0f;
        _demoSleepTimer = 0f;
        _cottonSpinRemaining = 0;

        if (!settings.RightClickAbility) return;

        // Right-Click Special: Summon official cheese-hugging chubby white mouse onto head + big overhead heart!
        State = PetState.SummonMouse;
        SwitchClip("summon_mouse", loop: false, speed: 1f, fadeSec: 0.09f, forceRestart: true);
        _lockTimer = (_bank.GetClip("summon_mouse")?.DurationSec ?? 1.65f);
        StatusBadgeText = _bank.Skin.RightClickLabel;
        SpawnBurst(PosX, PosY - 62f, 8, ParticleKind.Heart, Color.FromArgb(255, 114, 156));
        SpawnBurst(PosX, PosY - 56f, 5, ParticleKind.Star, Color.FromArgb(255, 224, 96));
    }

    public void OnMouseWheel(int wheelDelta)
    {
        // While dizzy, ignore wheel scrolling until she finishes recovering — then scrolling starts fresh!
        if (_dizzyTimer > 0f || State == PetState.Dizzy)
            return;

        _stillTime = 0f;
        _demoSleepTimer = 0f;
        _lockTimer = 0f;
        _spinStreakIdleTimer = 0f;
        if (State == PetState.Sleeping)
            State = PetState.Idle;

        int dir = wheelDelta > 0 ? 1 : -1;
        if (_consecutiveSpinDir != 0 && _consecutiveSpinDir != dir)
        {
            // Reversed direction resets the consecutive same-direction spin streak
            _consecutiveSpinCount = 0;
        }
        _consecutiveSpinDir = dir;

        if (!IsCottonSpinning)
        {
            _cottonSpinDir = dir;
            _cottonSpinPhase = 0f;
            _cottonSpinRemaining = 1;
            SwitchClip("cotton_spin", loop: true, speed: 1f, fadeSec: 0.06f, forceRestart: true);
        }
        else
        {
            // Keep spinning seamlessly while scrolling, but never backlog extra turns after you stop!
            _cottonSpinDir = dir;
            if (_cottonSpinPhase > 0.55f)
                _cottonSpinRemaining = Math.Min(2, _cottonSpinRemaining + 1);
            else
                _cottonSpinRemaining = Math.Max(1, Math.Min(1, _cottonSpinRemaining));
        }

        State = PetState.CottonSpin;
        StatusBadgeText = _bank.Skin.WheelSpinLabel;
        SpawnBurst(PosX, PosY - 52f, 4, ParticleKind.Star, Color.FromArgb(255, 228, 126));
        SpawnBurst(PosX, PosY - 56f, 2, ParticleKind.Heart, Color.FromArgb(255, 132, 178));
    }

    private void TriggerBounce(float upwardSpeed, float squashImpulse)
    {
        if (_jumpHeight < 12f)
            _jumpVel = MathF.Max(_jumpVel, upwardSpeed);
        else if (_jumpHeight < 28f && _jumpVel < 100f)
            _jumpVel = MathF.Max(_jumpVel, upwardSpeed * 0.42f);

        _squashVel = Math.Clamp(_squashVel + squashImpulse * 14f, -5.5f, 5.5f);
    }

    private void SpawnBurst(float x, float y, int count, ParticleKind kind, Color baseColor)
    {
        for (int i = 0; i < count; i++)
        {
            float ang = (float)(_rng.NextDouble() * Math.PI * 2.0);
            float spd = 48f + (float)_rng.NextDouble() * 98f;
            _particles.Add(new PetParticle
            {
                X = x + (float)(_rng.NextDouble() - 0.5) * 16f,
                Y = y + (float)(_rng.NextDouble() - 0.5) * 16f,
                Vx = MathF.Cos(ang) * spd,
                Vy = MathF.Sin(ang) * spd - 42f,
                Age = 0f,
                Life = 0.52f + (float)_rng.NextDouble() * 0.42f,
                Size = 6.5f + (float)_rng.NextDouble() * 5.0f,
                Rotation = (float)(_rng.NextDouble() * 360.0),
                Spin = (float)(_rng.NextDouble() - 0.5) * 280f,
                Color = baseColor,
                Kind = kind
            });
        }
    }

    public void Update(float dt, PetSettings settings, Rectangle bounds, bool isTextCursor)
    {
        dt = Math.Clamp(dt, 0.001f, 0.04f);
        _time += dt;
        _stillTime = MathF.Min(60f, _stillTime + dt);

        if (_fadeProgress < 1f)
            _fadeProgress = MathF.Min(1f, _fadeProgress + dt / MathF.Max(0.02f, _fadeDuration));

        if (_demoSleepTimer > 0f) _demoSleepTimer = MathF.Max(0f, _demoSleepTimer - dt);
        if (_landCushionTimer > 0f) _landCushionTimer = MathF.Max(0f, _landCushionTimer - dt);
        if (_lockTimer > 0f) _lockTimer = MathF.Max(0f, _lockTimer - dt);
        if (_startleTimer > 0f) _startleTimer = MathF.Max(0f, _startleTimer - dt);

        float rawCvx = (CursorX - _prevCursorX) / MathF.Max(0.004f, dt);
        _prevCursorX = CursorX;
        _cursorVxSmooth += (rawCvx - _cursorVxSmooth) * (1f - MathF.Exp(-dt * 14f));

        float cursorDistToPet = MathF.Sqrt(
            (CursorX - PosX) * (CursorX - PosX) +
            (CursorY - (PosY - settings.PetSize * 0.55f)) * (CursorY - (PosY - settings.PetSize * 0.55f)));
        if (cursorDistToPet > settings.PetSize * 0.85f && State is PetState.IdleSkit or PetState.HappyDance)
            _lockTimer = 0f;

        if (!IsCottonSpinning && _consecutiveSpinCount > 0)
        {
            _spinStreakIdleTimer += dt;
            if (_spinStreakIdleTimer > 0.65f)
            {
                _consecutiveSpinCount = 0;
                _consecutiveSpinDir = 0;
                _spinStreakIdleTimer = 0f;
            }
        }

        if (_leftDown)
        {
            _leftDownTime += dt;
            float dragDist = MathF.Sqrt(
                (CursorX - _leftDownX) * (CursorX - _leftDownX) +
                (CursorY - _leftDownY) * (CursorY - _leftDownY));
            if (!_isGrabbing && (_leftDownTime >= 0.19f || dragDist >= 10f))
            {
                _isGrabbing = true;
                _dizzyTimer = 0f;
                _demoSleepTimer = 0f;
                _lockTimer = 0f;
                _landCushionTimer = 0f;
                State = PetState.Grabbing;
                SwitchClip("grab", loop: true, speed: 1f, fadeSec: 0.08f);
                StatusBadgeText = "拎起";
            }
        }

        if (_dizzyTimer > 0f)
        {
            _dizzyTimer = MathF.Max(0f, _dizzyTimer - dt);
            if (_dizzyTimer <= 0f && State == PetState.Dizzy)
            {
                _consecutiveSpinCount = 0;
                _consecutiveSpinDir = 0;
                _spinStreakIdleTimer = 0f;
                State = PetState.Idle;
                SwitchClip("wait", loop: true, speed: 1f, fadeSec: 0.15f);
                TriggerBounce(140f, 0.12f);
            }
        }

        float petSize = settings.PetSize;
        float dockDist = petSize * 0.44f + settings.DockSpacing;
        float marginX = petSize * 0.72f + settings.DockSpacing;
        float marginY = petSize * 1.05f + settings.DockSpacing;

        float desiredSideX = (CursorX + marginX > bounds.Right) ? -1f : 1f;
        float desiredSideY = (CursorY - marginY < bounds.Top) ? 1f : -1f;
        _dockSideX += (desiredSideX - _dockSideX) * (1f - MathF.Exp(-dt * 14f));
        _dockSideY += (desiredSideY - _dockSideY) * (1f - MathF.Exp(-dt * 14f));

        // Unified target calculation:
        // Always chase cleanly to the comfortable offset near cursor (NO awkward "stop -> pause -> walk back to dock"!)
        float targetX, targetY;
        float dxCur = CursorX - PosX;
        float dyCur = CursorY - PosY;
        float distToCursor = MathF.Sqrt(dxCur * dxCur + dyCur * dyCur);

        if (_isGrabbing)
        {
            targetX = CursorX;
            targetY = CursorY + petSize * 0.76f;
        }
        else if (_dizzyTimer > 0f || _demoSleepTimer > 0f)
        {
            targetX = PosX;
            targetY = PosY;
        }
        else
        {
            // Ideal park offset beside cursor (slightly above-right, flipping smoothly near screen edges)
            float idealX = CursorX + _dockSideX * dockDist;
            float idealY = CursorY + (_dockSideY < 0
                ? -(petSize * 0.14f + settings.DockSpacing * 0.45f)
                : (petSize * 0.80f + settings.DockSpacing * 0.45f));

            // If cursor is still and Vikala is already settled comfortably nearby (not covering cursor & not off-edge),
            // stay right where she stopped instead of awkwardly walking around to the other side!
            bool alreadyComfortable = _stillTime > 0.18f
                                      && distToCursor >= petSize * 0.28f
                                      && distToCursor <= dockDist * 1.48f
                                      && PosX > bounds.Left + petSize * 0.55f
                                      && PosX < bounds.Right - petSize * 0.55f
                                      && PosY > bounds.Top + petSize * 1.15f;
            if (alreadyComfortable)
            {
                targetX = PosX;
                targetY = PosY;
            }
            else if (_stillTime <= 0.18f && distToCursor > dockDist * 1.15f)
            {
                // Actively chasing moving cursor: head directly toward ideal side offset so arrival is one clean motion!
                targetX = idealX;
                targetY = idealY;
            }
            else
            {
                targetX = idealX;
                targetY = idealY;
            }
        }

        float clampPadX = petSize * 0.55f;
        float clampTop = bounds.Top + petSize * 1.15f;
        targetX = Math.Clamp(targetX, bounds.Left + clampPadX, bounds.Right - clampPadX);
        targetY = Math.Clamp(targetY, clampTop, bounds.Bottom - 8f);

        // Snappy responsive spring with distance-adaptive boost so fast drags NEVER lag far behind!
        // Uses exact closed-form critically damped spring integration — unconditionally stable at ANY FollowTightness & frame rate (no high-frequency oscillation/flicker!).
        float gapToTarget = MathF.Sqrt((targetX - PosX) * (targetX - PosX) + (targetY - PosY) * (targetY - PosY));
        float distBoost = 1f + Math.Clamp((gapToTarget - petSize * 1.1f) / (petSize * 3.5f), 0f, 0.85f);
        float baseFreq = (_isGrabbing ? 24.0f : 14.2f * distBoost) * settings.FollowTightness;

        float prevPosX = PosX;
        float prevPosY = PosY;
        float nextPosX = PosX, nextVelX = VelX;
        float nextPosY = PosY, nextVelY = VelY;
        StepCriticallyDampedSpring(ref nextPosX, ref nextVelX, targetX, baseFreq, dt);
        StepCriticallyDampedSpring(ref nextPosY, ref nextVelY, targetY, baseFreq, dt);

        float maxSpeed = 3800f * settings.FollowTightness;
        float stepX = nextPosX - prevPosX;
        float stepY = nextPosY - prevPosY;
        float stepDist = MathF.Sqrt(stepX * stepX + stepY * stepY);
        float maxStep = maxSpeed * dt;
        if (stepDist > maxStep && stepDist > 0.0001f)
        {
            float scale = maxStep / stepDist;
            nextPosX = prevPosX + stepX * scale;
            nextPosY = prevPosY + stepY * scale;
        }

        float spd = MathF.Sqrt(nextVelX * nextVelX + nextVelY * nextVelY);
        if (spd > maxSpeed && spd > 0.0001f)
        {
            float scale = maxSpeed / spd;
            nextVelX *= scale;
            nextVelY *= scale;
            spd = maxSpeed;
        }

        PosX = nextPosX;
        PosY = nextPosY;
        VelX = nextVelX;
        VelY = nextVelY;

        // Jump physics + automatic cushioned landing stage!
        float maxJump = petSize * 0.40f;
        bool wasAirborne = _jumpHeight > 0.5f;
        if (_jumpHeight > 0f || _jumpVel > 0f)
        {
            _jumpHeight += _jumpVel * dt;
            _jumpVel -= 1650f * dt;
            if (_jumpHeight > maxJump)
            {
                _jumpHeight = maxJump;
                if (_jumpVel > 0f) _jumpVel *= 0.25f;
            }
            if (_jumpHeight <= 0f)
            {
                _jumpHeight = 0f;
                if (wasAirborne && _jumpVel < -90f)
                {
                    _squashVel -= 4.2f;
                    // Transition cleanly from JumpAir -> JumpLand cushion -> Walk/Run/Idle!
                    if (State == PetState.JumpAir)
                    {
                        State = PetState.JumpLand;
                        SwitchClip("jump_land", loop: true, speed: 1f, fadeSec: 0.08f);
                        _landCushionTimer = spd > 120f ? 0.11f : 0.22f;
                        _gaitCyclePhase = 0f; // Start walk/run cleanly on contact frame!
                    }
                }
                _jumpVel = 0f;
            }
        }
        CurrentLift = _jumpHeight;

        // Facing direction
        bool isResting = _stillTime > 0.25f && !_isGrabbing;
        if (MathF.Abs(VelX) > 20f && !_isGrabbing)
            _facingTarget = VelX >= 0f ? 1f : -1f;
        else if (isResting && _dizzyTimer <= 0f && _demoSleepTimer <= 0f && State != PetState.Sleeping)
        {
            float lookDx = CursorX - PosX;
            if (MathF.Abs(lookDx) > 8f)
                _facingTarget = lookDx >= 0f ? 1f : -1f;
        }

        StepImplicitSpring(ref _facingScale, ref _facingVel, _facingTarget, 235f, 24f, dt);
        _facingScale = Math.Clamp(_facingScale, -1.06f, 1.06f);

        // Hysteresis between Walk (slow/medium) and Run (fast sprint!)
        if (!_isRunningTier && spd > 225f)
            _isRunningTier = true;
        else if (_isRunningTier && spd < 145f)
            _isRunningTier = false;

        // Advance cotton-candy 360° spin briskly through exact full 8-frame turns (~0.45s/turn)!
        // Spinning 10 consecutive full turns in the same direction makes Vikala dizzy & stops spinning!
        if (IsCottonSpinning)
        {
            _spinStreakIdleTimer = 0f;
            float spinRate = _cottonSpinRemaining > 1 ? 2.45f : 2.15f;
            _cottonSpinPhase += dt * spinRate;
            if (_cottonSpinPhase >= 1.0f)
            {
                _cottonSpinPhase -= 1.0f;
                _cottonSpinRemaining--;
                _consecutiveSpinCount++;

                if (settings.EnableDizzyEasterEgg && _consecutiveSpinCount >= 10)
                {
                    _cottonSpinRemaining = 0;
                    _cottonSpinPhase = 0f;
                    _consecutiveSpinCount = 0;
                    _consecutiveSpinDir = 0;
                    _dizzyTimer = 3.5f;
                    _lockTimer = 0f;
                    _landCushionTimer = 0f;
                    State = PetState.Dizzy;
                    SwitchClip("dizzy", loop: true, speed: 1f, fadeSec: 0.12f);
                    StatusBadgeText = "转晕";
                    TriggerBounce(150f, 0.16f);
                    SpawnBurst(PosX, PosY - 38f, 7, ParticleKind.Star, Color.FromArgb(255, 224, 92));
                }
                else if (_cottonSpinRemaining <= 0)
                {
                    _cottonSpinRemaining = 0;
                    _cottonSpinPhase = 0f;
                    State = PetState.Idle;
                    SwitchClip("wait", loop: true, speed: 1f, fadeSec: 0.11f);
                }
            }
        }

        // State machine with smooth cross-fades & synchronized Walk/Run phase!
        if (_isGrabbing)
        {
            _cottonSpinRemaining = 0;
            State = PetState.Grabbing;
            SwitchClip("grab", loop: true, speed: 1f, fadeSec: 0.08f);
            StatusBadgeText = "拎起";
        }
        else if (IsCottonSpinning)
        {
            State = PetState.CottonSpin;
            SwitchClip("cotton_spin", loop: true, speed: 1f, fadeSec: 0.08f);
            StatusBadgeText = _bank.Skin.WheelSpinLabel;
        }
        else if (_dizzyTimer > 0f)
        {
            State = PetState.Dizzy;
            SwitchClip("dizzy", loop: true, speed: 1f, fadeSec: 0.12f);
            StatusBadgeText = "转晕";
        }
        else if (_demoSleepTimer > 0f)
        {
            State = PetState.Sleeping;
            SwitchClip("sleep", loop: true, speed: 1f, fadeSec: 0.16f);
            StatusBadgeText = "打盹";
        }
        else if (_startleTimer > 0f)
        {
            // 2-beat cute wake-up transition: first 0.28s startled "> <" hop -> next 0.28s rubbing cheek curious wake-up!
            State = PetState.Startled;
            if (_startleTimer > 0.28f)
            {
                SwitchClip("grab", loop: true, speed: 1.2f, fadeSec: 0.06f);
                StatusBadgeText = "惊醒";
            }
            else
            {
                SwitchClip("curious", loop: false, speed: 1.2f, fadeSec: 0.09f);
                StatusBadgeText = "清醒中";
            }
        }
        else if (_jumpHeight > 3f && State == PetState.JumpAir)
        {
            SwitchClip("jump_up", loop: true, speed: 1f, fadeSec: 0.08f);
            StatusBadgeText = "跳跃";
        }
        else if (_landCushionTimer > 0f)
        {
            State = PetState.JumpLand;
            SwitchClip("jump_land", loop: true, speed: 1f, fadeSec: 0.08f);
            StatusBadgeText = "落地";
        }
        else if (_lockTimer > 0f)
        {
            // SummonMouse NEVER interrupts on mouse movement — she finishes the mouse heart animation while gliding!
            if (State == PetState.SummonMouse)
            {
                SwitchClip("summon_mouse", loop: false, speed: 1f, fadeSec: 0.09f);
                StatusBadgeText = _bank.Skin.RightClickLabel;
            }
            else if (State is PetState.IdleSkit or PetState.HappyDance && (spd > 65f || cursorDistToPet > petSize * 0.88f))
            {
                _lockTimer = 0f;
            }
        }
        else if (spd > 20f || (State is PetState.Walking or PetState.Running && spd > 11f))
        {
            if (_isRunningTier)
            {
                State = PetState.Running;
                SwitchClip("run", loop: true, speed: 1f, fadeSec: 0.10f);
                StatusBadgeText = "奔跑";

                // 8-frame run cycle advances smoothly with actual speed (1.5 ~ 2.4 full cycles/sec = 12~19 fps!)
                float cyclesPerSec = Math.Clamp(1.35f + spd / 420f, 1.35f, 2.45f);
                _gaitCyclePhase = (_gaitCyclePhase + dt * cyclesPerSec) % 1.0f;

                _dustTimer -= dt;
                if (_dustTimer <= 0f && spd > 220f)
                {
                    _dustTimer = Math.Clamp(0.20f - spd * 0.00010f, 0.055f, 0.20f);
                    _particles.Add(new PetParticle
                    {
                        X = PosX - _facingTarget * (petSize * 0.16f),
                        Y = PosY - 3f,
                        Vx = -VelX * 0.12f + (float)(_rng.NextDouble() - 0.5) * 26f,
                        Vy = -14f - (float)_rng.NextDouble() * 18f,
                        Age = 0f,
                        Life = 0.34f,
                        Size = 4f + (float)_rng.NextDouble() * 3.5f,
                        Color = Color.FromArgb(255, 224, 214),
                        Kind = ParticleKind.Dust
                    });
                }
            }
            else
            {
                State = PetState.Walking;
                SwitchClip("walk", loop: true, speed: 1f, fadeSec: 0.11f);
                StatusBadgeText = "散步";

                // 8-frame walk cycle advances smoothly with slow speed (0.85 ~ 1.55 cycles/sec = 7~12.5 fps!)
                float cyclesPerSec = Math.Clamp(0.80f + spd / 210f, 0.80f, 1.55f);
                _gaitCyclePhase = (_gaitCyclePhase + dt * cyclesPerSec) % 1.0f;
            }
        }
        else if (settings.EnableSleepMode && _stillTime > 14.0f)
        {
            State = PetState.Sleeping;
            SwitchClip("sleep", loop: true, speed: 1f, fadeSec: 0.18f);
            StatusBadgeText = "打盹";
        }
        else
        {
            _isRunningTier = false;
            if (State != PetState.Idle)
            {
                State = PetState.Idle;
                SwitchClip("wait", loop: true, speed: 1f, fadeSec: 0.13f);
                StatusBadgeText = "待机";
            }

            if (settings.EnableIdleSkits && _stillTime > 2.2f && _stillTime < 12.2f)
            {
                _skitCooldown -= dt;
                if (_skitCooldown <= 0f)
                {
                    _skitCooldown = 5.0f + (float)_rng.NextDouble() * 4.0f;
                    int roll = _rng.Next(3);
                    State = PetState.IdleSkit;
                    if (roll == 0)
                    {
                        SwitchClip("curious", loop: false, speed: 1f, fadeSec: 0.12f, forceRestart: true);
                        _lockTimer = 1.25f;
                        StatusBadgeText = "张望";
                    }
                    else if (roll == 1)
                    {
                        SwitchClip("cheer_hop", loop: false, speed: 1f, fadeSec: 0.10f, forceRestart: true);
                        _lockTimer = 0.85f;
                        StatusBadgeText = "蹦跳";
                        TriggerBounce(165f, 0.14f);
                        SpawnBurst(PosX, PosY - petSize * 0.65f, 2, ParticleKind.Note, Color.FromArgb(255, 224, 112));
                    }
                    else
                    {
                        SwitchClip("happy_dance", loop: false, speed: 0.9f, fadeSec: 0.10f, forceRestart: true);
                        _lockTimer = 1.3f;
                        StatusBadgeText = "欢呼";
                        SpawnBurst(PosX, PosY - petSize * 0.68f, 3, ParticleKind.Star, Color.FromArgb(255, 224, 102));
                    }
                }
            }
        }

        _clipTime += dt * _clipSpeed;

        // Tilt & physical pendulum swing
        if (_isGrabbing)
        {
            float targetPend = Math.Clamp(-_cursorVxSmooth * 0.032f, -28f, 28f);
            StepImplicitSpring(ref _pendulumDeg, ref _pendulumVel, targetPend, 115f, 9.5f, dt);
            _pendulumDeg = Math.Clamp(_pendulumDeg, -34f, 34f);
            _tiltDeg += (_pendulumDeg - _tiltDeg) * (1f - MathF.Exp(-dt * 18f));
        }
        else
        {
            _pendulumDeg *= MathF.Exp(-dt * 10f);
            _pendulumVel *= MathF.Exp(-dt * 10f);
            float targetTilt = State == PetState.Running
                ? Math.Clamp(VelX / 115f, -7.5f, 7.5f)
                : (State == PetState.Walking ? Math.Clamp(VelX / 150f, -3.5f, 3.5f) : 0f);
            _tiltDeg += (targetTilt - _tiltDeg) * (1f - MathF.Exp(-dt * 14f));
        }

        // (Wheel somersault spring already updated above prior to state lock!)

        StepImplicitSpring(ref _squashY, ref _squashVel, 1f, 240f, 18f, dt);
        _squashY = Math.Clamp(_squashY, 0.84f, 1.18f);
        _squashX = 1f / MathF.Sqrt(_squashY);

        if (State == PetState.Sleeping)
        {
            _sleepZTimer -= dt;
            if (_sleepZTimer <= 0f)
            {
                _sleepZTimer = 1.05f;
                _particles.Add(new PetParticle
                {
                    X = PosX + petSize * 0.22f,
                    Y = PosY - petSize * 0.66f,
                    Vx = 15f + (float)_rng.NextDouble() * 10f,
                    Vy = -24f - (float)_rng.NextDouble() * 9f,
                    Age = 0f,
                    Life = 1.65f,
                    Size = 11f + (float)_rng.NextDouble() * 3.5f,
                    Color = Color.FromArgb(255, 224, 130),
                    Kind = ParticleKind.SleepZ,
                    Text = "Z"
                });
            }
        }

        float targetOpacity = (settings.FadeOnTextCursor && isTextCursor) ? 0.42f : 1.0f;
        _opacity += (targetOpacity - _opacity) * (1f - MathF.Exp(-dt * 10f));

        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Age += dt;
            if (p.Age >= p.Life) { _particles.RemoveAt(i); continue; }
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            p.Rotation += p.Spin * dt;
            if (p.Kind is ParticleKind.Star or ParticleKind.Heart) p.Vy += 155f * dt;
            else if (p.Kind == ParticleKind.SleepZ) p.X += MathF.Sin(p.Age * 4.5f) * 14f * dt;
            else if (p.Kind == ParticleKind.Dust) { p.Vx *= MathF.Exp(-dt * 5f); p.Vy *= MathF.Exp(-dt * 3f); }
        }
    }

    public void Render(Graphics g, PetSettings settings, float originX, float originY, bool drawCursorAuraInline = false)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        float petSize = settings.PetSize;
        float drawX = PosX - originX;
        float drawY = PosY - originY;
        float totalLift = CurrentLift;

        if (drawCursorAuraInline && settings.ShowCursorAura)
            DrawCursorAura(g, CursorX - originX, CursorY - originY, _time, _isGrabbing, _bank.Skin.CursorCoreColor, _bank.Skin.CursorGlowColor);

        // 1. Soft elliptical ground shadow
        if (!_isGrabbing)
        {
            float shadowScale = Math.Clamp(1f - totalLift / (petSize * 1.25f), 0.38f, 1.0f);
            float shadowW = petSize * ((State == PetState.Dizzy || State == PetState.Sleeping) ? 0.62f : 0.48f) * shadowScale;
            float shadowH = petSize * 0.13f * shadowScale;
            int shadowAlpha = (int)(80 * shadowScale * _opacity);
            if (shadowAlpha > 4)
            {
                using var path = new GraphicsPath();
                path.AddEllipse(drawX - shadowW * 0.5f, drawY - shadowH * 0.5f - 1f, shadowW, shadowH);
                using var pgb = new PathGradientBrush(path)
                {
                    CenterColor = Color.FromArgb(shadowAlpha, 28, 16, 28),
                    SurroundColors = new[] { Color.FromArgb(0, 28, 16, 28) }
                };
                g.FillPath(pgb, path);
            }
        }

        // 2. Render active head-locked frame with smooth alpha cross-fade on state transitions!
        var curBmp = GetCurrentRawFrame();
        if (curBmp is not null)
        {
            float unitScale = petSize / MathF.Max(1f, _bank.BaseCharHeight);
            float w = _bank.FrameWidth * unitScale;
            float h = _bank.FrameHeight * unitScale;
            float ox = _bank.OriginX * unitScale;
            float oy = _bank.OriginY * unitScale;

            float breath = State == PetState.Sleeping
                ? MathF.Sin(_time * 2.1f) * 0.018f
                : (State == PetState.Idle ? MathF.Sin(_time * 3.2f) * 0.013f : 0f);

            float flipX = _facingScale;
            if (MathF.Abs(flipX) < 0.08f)
                flipX = flipX >= 0f ? 0.08f : -0.08f;

            var saved = g.Save();
            float pivotOffsetY = _isGrabbing ? -petSize * 0.80f : -petSize * 0.45f;
            g.TranslateTransform(drawX, drawY - totalLift + pivotOffsetY);
            g.RotateTransform(_tiltDeg);
            g.ScaleTransform(flipX * _squashX * (1f - breath * 0.5f), _squashY * (1f + breath));
            g.TranslateTransform(0f, -pivotOffsetY);

            var destRect = new RectangleF(-ox, -oy, w, h);

            if (_fadeProgress < 0.99f && _fadeFromBmp is not null && !ReferenceEquals(_fadeFromBmp, curBmp))
            {
                // Smooth cross-fade between outgoing & incoming animation frames!
                float ease = _fadeProgress * _fadeProgress * (3f - 2f * _fadeProgress);
                DrawBitmapWithAlpha(g, _fadeFromBmp, destRect, (1f - ease) * _opacity);
                DrawBitmapWithAlpha(g, curBmp, destRect, ease * _opacity);
            }
            else if (_opacity < 0.99f)
            {
                DrawBitmapWithAlpha(g, curBmp, destRect, _opacity);
            }
            else
            {
                g.DrawImage(curBmp, destRect);
            }

            g.Restore(saved);
        }

        if (State == PetState.Dizzy)
            DrawDizzyStars(g, drawX, drawY - totalLift - petSize * 0.82f, petSize * 0.34f, _time, _opacity);
        else if (State == PetState.Sleeping)
            DrawSleepBubble(g, drawX + _facingTarget * petSize * 0.10f, drawY - petSize * 0.38f, petSize, _time, _opacity);
        else if (State == PetState.Startled && _startleTimer > 0.12f)
            DrawStartleBang(g, drawX + _facingTarget * petSize * 0.26f, drawY - totalLift - petSize * 0.94f, petSize, _startleTimer / 0.56f, _opacity);

        RenderParticles(g, originX, originY, _opacity);
    }

    private static void DrawStartleBang(Graphics g, float x, float y, float petSize, float lifeNorm, float opacity)
    {
        // Bouncy comic "!" popup drawn as pure vector GraphicsPath (clean alpha on UpdateLayeredWindow!)
        float pop = lifeNorm > 0.78f ? 1.0f + (1.0f - (lifeNorm - 0.78f) / 0.22f) * 0.35f : Math.Clamp(lifeNorm * 1.4f, 0f, 1f);
        int a = Math.Clamp((int)(Math.Min(1f, lifeNorm * 2.2f) * 255f * opacity), 0, 255);
        if (a <= 4) return;

        float emSize = Math.Max(16f, petSize * 0.28f * pop);
        using var path = new GraphicsPath();
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        path.AddString("!", FontFamily.GenericSansSerif, (int)FontStyle.Bold, emSize, new PointF(x, y), sf);
        using var outline = new Pen(Color.FromArgb(a, 128, 30, 54), 3.0f) { LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(a, 255, 224, 92));
        g.DrawPath(outline, path);
        g.FillPath(fill, path);
    }

    private static void DrawSleepBubble(Graphics g, float x, float y, float petSize, float time, float opacity)
    {
        // Cute translucent anime sleep bubble expanding & shrinking smoothly in sync with breathing!
        float pulse = (MathF.Sin(time * 2.6f * MathF.PI * 0.5f) + 1f) * 0.5f;
        float r = petSize * (0.045f + pulse * 0.055f);
        int a = (int)((115 + pulse * 55) * opacity);
        if (a <= 4) return;

        using var fill = new SolidBrush(Color.FromArgb(a / 2, 224, 244, 255));
        using var rim = new Pen(Color.FromArgb(a, 185, 226, 255), 1.4f);
        using var hi = new SolidBrush(Color.FromArgb(Math.Min(255, a + 60), 255, 255, 255));

        g.FillEllipse(fill, x - r, y - r, r * 2f, r * 2f);
        g.DrawEllipse(rim, x - r, y - r, r * 2f, r * 2f);
        g.FillEllipse(hi, x - r * 0.45f, y - r * 0.48f, r * 0.48f, r * 0.36f);
    }

    private static void DrawBitmapWithAlpha(Graphics g, Bitmap bmp, RectangleF destRect, float alpha)
    {
        if (alpha <= 0.01f) return;
        using var ia = new ImageAttributes();
        ia.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Clamp(alpha, 0f, 1f) });
        g.DrawImage(bmp,
            new[]
            {
                new PointF(destRect.Left, destRect.Top),
                new PointF(destRect.Right, destRect.Top),
                new PointF(destRect.Left, destRect.Bottom)
            },
            new RectangleF(0, 0, bmp.Width, bmp.Height),
            GraphicsUnit.Pixel, ia);
    }

    public static void DrawCursorAura(Graphics g, float cx, float cy, float time, bool grabbing, Color? coreOverride = null, Color? glowOverride = null)
    {
        float pulse = 1f + MathF.Sin(time * 5.2f) * 0.10f;
        float rOuter = (grabbing ? 13f : 9.5f) * pulse;
        float rCore = grabbing ? 4.4f : 3.2f;

        Color glowRgb = glowOverride ?? Color.FromArgb(255, 198, 118);
        Color coreRgb = coreOverride ?? Color.FromArgb(236, 92, 128);
        Color glowColor = Color.FromArgb(148, glowRgb.R, glowRgb.G, glowRgb.B);
        Color coreColor = Color.FromArgb(238, coreRgb.R, coreRgb.G, coreRgb.B);

        using (var path = new GraphicsPath())
        {
            path.AddEllipse(cx - rOuter, cy - rOuter, rOuter * 2f, rOuter * 2f);
            using var pgb = new PathGradientBrush(path)
            {
                CenterColor = glowColor,
                SurroundColors = new[] { Color.FromArgb(0, glowColor.R, glowColor.G, glowColor.B) }
            };
            g.FillPath(pgb, path);
        }

        using var ringPen = new Pen(Color.FromArgb(220, 255, 236, 175), 1.4f);
        g.DrawEllipse(ringPen, cx - rCore - 2.2f, cy - rCore - 2.2f, (rCore + 2.2f) * 2f, (rCore + 2.2f) * 2f);

        using var coreBrush = new SolidBrush(coreColor);
        g.FillEllipse(coreBrush, cx - rCore, cy - rCore, rCore * 2f, rCore * 2f);
    }

    private static void DrawDizzyStars(Graphics g, float cx, float cy, float radiusX, float time, float opacity)
    {
        float radiusY = radiusX * 0.32f;
        using (var orbitPen = new Pen(Color.FromArgb((int)(120 * opacity), 255, 230, 130), 1.5f) { DashStyle = DashStyle.Dot })
            g.DrawEllipse(orbitPen, cx - radiusX, cy - radiusY, radiusX * 2f, radiusY * 2f);

        for (int i = 0; i < 3; i++)
        {
            float ang = time * 5.2f + i * (MathF.PI * 2f / 3f);
            float sx = cx + MathF.Cos(ang) * radiusX;
            float sy = cy + MathF.Sin(ang) * radiusY;
            float depthScale = 0.78f + 0.32f * ((MathF.Sin(ang) + 1f) * 0.5f);
            DrawFourPointStar(g, sx, sy, 7.2f * depthScale, time * 180f + i * 60f,
                Color.FromArgb((int)(245 * opacity), 255, 222, 68),
                Color.FromArgb((int)(220 * opacity), 215, 118, 22));
        }
    }

    private void RenderParticles(Graphics g, float originX, float originY, float globalOpacity)
    {
        foreach (var p in _particles)
        {
            float t = p.Age / p.Life;
            float fade = (t < 0.15f ? t / 0.15f : 1f - (t - 0.15f) / 0.85f);
            int alpha = Math.Clamp((int)(fade * 255f * globalOpacity), 0, 255);
            if (alpha <= 4) continue;

            float x = p.X - originX;
            float y = p.Y - originY;
            var col = Color.FromArgb(alpha, p.Color.R, p.Color.G, p.Color.B);

            switch (p.Kind)
            {
                case ParticleKind.Star:
                    DrawFourPointStar(g, x, y, p.Size * (1f - t * 0.35f), p.Rotation, col, Color.FromArgb(alpha, 255, 252, 224));
                    break;
                case ParticleKind.SparkDot:
                case ParticleKind.Dust:
                    float d = p.Size * (1f - t * 0.4f);
                    using (var b = new SolidBrush(col))
                        g.FillEllipse(b, x - d * 0.5f, y - d * 0.5f, d, d);
                    break;
                case ParticleKind.Note:
                    DrawVectorNote(g, x, y, p.Size * (1f - t * 0.25f), col, Color.FromArgb(alpha, 255, 250, 225));
                    break;
                case ParticleKind.Heart:
                    DrawVectorHeart(g, x, y, p.Size * (1f - t * 0.25f), p.Rotation * 0.12f, col, Color.FromArgb(alpha, 255, 232, 242));
                    break;
                case ParticleKind.SleepZ:
                    float zSize = p.Size * (0.95f + t * 0.45f);
                    using (var path = new GraphicsPath())
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        path.AddString(p.Text ?? "Z", FontFamily.GenericSansSerif, (int)FontStyle.Bold, Math.Max(10f, zSize * 1.25f), new PointF(x, y), sf);
                        using var pen = new Pen(Color.FromArgb(alpha, 78, 46, 36), 2.2f) { LineJoin = LineJoin.Round };
                        using var b = new SolidBrush(col);
                        g.DrawPath(pen, path);
                        g.FillPath(b, path);
                    }
                    break;
            }
        }
    }

    private static void DrawVectorHeart(Graphics g, float cx, float cy, float size, float angleDeg, Color fillCol, Color rimCol)
    {
        // Pure vector Bezier heart so layered-window premultiplied alpha NEVER turns hearts black!
        var saved = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(Math.Clamp(angleDeg, -24f, 24f));
        float s = MathF.Max(4.5f, size * 0.68f);

        using var path = new GraphicsPath();
        path.AddBezier(0f, s * 0.92f, -s * 1.25f, s * 0.12f, -s * 1.05f, -s * 0.98f, 0f, -s * 0.28f);
        path.AddBezier(0f, -s * 0.28f, s * 1.05f, -s * 0.98f, s * 1.25f, s * 0.12f, 0f, s * 0.92f);
        path.CloseFigure();

        using var fill = new SolidBrush(fillCol);
        using var rim = new Pen(rimCol, 1.2f) { LineJoin = LineJoin.Round };
        using var hi = new SolidBrush(Color.FromArgb(fillCol.A, 255, 245, 250));
        g.FillPath(fill, path);
        g.DrawPath(rim, path);
        g.FillEllipse(hi, -s * 0.56f, -s * 0.42f, s * 0.34f, s * 0.24f);
        g.Restore(saved);
    }

    private static void DrawVectorNote(Graphics g, float cx, float cy, float size, Color fillCol, Color rimCol)
    {
        float s = MathF.Max(4.5f, size * 0.65f);
        using var fill = new SolidBrush(fillCol);
        using var stemPen = new Pen(fillCol, Math.Max(1.6f, s * 0.24f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var outlinePen = new Pen(rimCol, 1.0f);

        // Tilted oval note head
        g.FillEllipse(fill, cx - s * 0.68f, cy + s * 0.12f, s * 0.88f, s * 0.62f);
        g.DrawEllipse(outlinePen, cx - s * 0.68f, cy + s * 0.12f, s * 0.88f, s * 0.62f);
        // Vertical stem + curved flag
        float sx = cx + s * 0.12f;
        g.DrawLine(stemPen, sx, cy + s * 0.38f, sx, cy - s * 0.85f);
        g.DrawBezier(stemPen, sx, cy - s * 0.85f, sx + s * 0.72f, cy - s * 0.62f, sx + s * 0.78f, cy - s * 0.15f, sx + s * 0.28f, cy + s * 0.05f);
    }

    private static void DrawFourPointStar(Graphics g, float cx, float cy, float radius, float angleDeg, Color fillCol, Color strokeCol)
    {
        var pts = new PointF[8];
        float inner = radius * 0.36f;
        float baseRad = angleDeg * MathF.PI / 180f;
        for (int i = 0; i < 8; i++)
        {
            float rad = baseRad + i * MathF.PI / 4f;
            float r = (i % 2 == 0) ? radius : inner;
            pts[i] = new PointF(cx + MathF.Cos(rad) * r, cy + MathF.Sin(rad) * r);
        }
        using var b = new SolidBrush(fillCol);
        using var pen = new Pen(strokeCol, 1.1f);
        g.FillPolygon(b, pts);
        g.DrawPolygon(pen, pts);
    }

    private static void StepCriticallyDampedSpring(
        ref float pos, ref float vel, float target, float omega, float dt)
    {
        float x0 = pos - target;
        float c2 = vel + omega * x0;
        float e = MathF.Exp(-omega * dt);
        pos = target + (x0 + c2 * dt) * e;
        vel = (vel - omega * c2 * dt) * e;
    }

    private static void StepImplicitSpring(
        ref float pos, ref float vel, float target, float stiffness, float damping, float dt)
    {
        float denom = 1f + damping * dt + stiffness * dt * dt;
        vel = (vel + stiffness * dt * (target - pos)) / denom;
        pos += vel * dt;
    }

    private static float WrapAngle(float a)
    {
        while (a > MathF.PI) a -= MathF.PI * 2f;
        while (a < -MathF.PI) a += MathF.PI * 2f;
        return a;
    }
}
