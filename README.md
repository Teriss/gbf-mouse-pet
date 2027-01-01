# GBF Mouse Pet (`VikalaTrail`)

Inspired by [KAHAX/PokeTrail](https://github.com/KAHAX/PokeTrail), **GBF Mouse Pet** is a lightweight native Windows 2D chibi desktop cursor pet built with .NET 10 WinForms and Win32 per-pixel layered overlays (`UpdateLayeredWindow` + `WH_MOUSE_LL`).

Ships with the **[祭夜的子神] 碧卡拉 (Yukata Vikala)** skin pack and a plug-and-play skin template system so you can easily add and hot-swap more Granblue Fantasy skins or characters without modifying code.

---

## Features

- **Smooth 3-Tier Locomotion**: Speed-adaptive **Idle / 8-frame Walk / 8-frame Run** with hysteresis, shared gait phase sync, and smooth alpha cross-fading.
- **Rich Cursor Interactions**:
  - **Left Click**: Cheerful jump with cushioned landing.
  - **Double Click**: Joyful festival dance.
  - **Left Hold & Drag**: Pick up Vikala with physical pendulum swing.
  - **Right Click**: Summon the chubby cheese-hugging white mouse onto her head and make a big overhead heart (continues smoothly while following cursor movement without interruption).
  - **Mouse Wheel**: Crisp 8-direction 360° pink cotton-candy pirouette (forward/reverse, always lands cleanly on front).
  - **10-Turn Dizzy Easter Egg**: Spin 10 consecutive full turns in the same direction to trigger the `@_@` dizzy animation with orbiting golden stars.
  - **Idle Sleep & Startled Wake-up**: Automatically curls up to nap with a breathing sleep bubble and `Z z z`, then hops awake with a startled `!` when you move the mouse.
- **Modern Minimalist Control Panel**:
  - Frameless Windows 11 rounded warm-porcelain UI with live interactive preview stage.
  - Automatically hides the desktop pet while your cursor hovers inside the preview stage.
  - Supports `Ctrl + Alt + F10` global toggle, typing auto-fade, screen-capture toggle, and Windows startup.
- **Pluggable Skin Pack System**:
  - Switch skins live from the top-left dropdown or system tray menu.
  - See [assets/skins/_template/README.md](assets/skins/_template/README.md) to create and drop in new skins or characters.

---

## Download & Run

Download the latest release ZIP from **Releases**, extract it, and double-click `VikalaTrail.exe`.

## Build from Source

Requires Windows 10/11 and [.NET 10 SDK](https://dotnet.microsoft.com/):

```powershell
dotnet build VikalaTrail/VikalaTrail.csproj -c Release
```

Output executable: `VikalaTrail/bin/Release/net10.0-windows/VikalaTrail.exe`

---

## Disclaimer

This is an unofficial fan-made project for personal/non-commercial desktop enjoyment. Granblue Fantasy and its characters belong to Cygames, Inc.
