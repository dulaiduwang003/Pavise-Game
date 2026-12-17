
const int MaxMenuItems = 6;
int32_t MenuItems(const FrontState& f, int32_t (&items)[MaxMenuItems])
{
    static const int32_t home[] = { MenuStart, MenuSettings, MenuHelp, MenuQuit };
    static const int32_t pause[] = { MenuResume, MenuSettings, MenuHelp, MenuMain };
    static const int32_t settings[] = { SetDisplay, SetMouse, SetVolume, SetRotorVolume, SetFootVolume, MenuBack };
    static const int32_t help[] = { MenuBack };
    static const int32_t results[] = { MenuAgain, MenuMain };
    const int32_t* list = f.Screen == FrontMain ? home : f.Screen == FrontPause ? pause : f.Screen == FrontSettings ? settings
        : f.Screen == FrontHelp ? help : results;
    static_assert(sizeof(settings) / sizeof(settings[0]) == MaxMenuItems, "settings menu size");
    int32_t count = f.Screen == FrontSettings ? MaxMenuItems :
        f.Screen == FrontMain || f.Screen == FrontPause ? 4 : f.Screen == FrontHelp ? 1 : 2;
    for (int32_t k = 0; k < count; k++) items[k] = list[k];
    return count;
}

float MenuTop(const FrontState& f)
{
    return f.Screen == FrontMain ? 0.16f : f.Screen == FrontHelp ? -0.3f : f.Screen == FrontResults ? -0.62f : f.Screen == FrontSettings ? 0.31f : 0.26f;
}

bool MenuRowAt(const FrontState& f, int32_t k, float x, float y)
{
    float top = MenuTop(f) - k * 0.13f;
    return x > -0.3f && x < 0.3f && y < top && y > top - 0.105f;
}

void ApplyWindowMode(Bench& b, bool full)
{
    b.Front.Fullscreen = full;
#ifdef PAVISE_BENCH_SHOT
    return;
#endif
    if (!b.Window || (b.Config.Flags & FlagHidden)) return;
    decltype(&::SetWindowLongPtrW) setStyle = nullptr;
    decltype(&::SetWindowPos) place = nullptr;
    if (!Resolve(b.Calls.User32, "SetWindowLongPtrW", setStyle) || !Resolve(b.Calls.User32, "SetWindowPos", place)) return;
    ReleasePreview(b);
    int sw = b.Calls.GetSystemMetrics(SM_CXSCREEN), sh = b.Calls.GetSystemMetrics(SM_CYSCREEN);
    if (full)
    {
        setStyle(b.Window, GWL_STYLE, WS_POPUP | WS_VISIBLE);
        place(b.Window, HWND_TOP, 0, 0, sw, sh, SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        return;
    }
    wchar_t windowed[4] = {};
    bool mini = GetEnvironmentVariableW(L"PAVISE_BENCH_WINDOW", windowed, 4) == 1 && windowed[0] == L'2';
    DWORD style = (mini ? WS_OVERLAPPEDWINDOW : (WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX)) | WS_VISIBLE;
    int w = mini ? MaxI(512, MinI(640, sw * 3 / 10)) : (sw * 3 / 4);
    int h = w * b.Height / MaxI(1, b.Width);
    if (!mini && h > sh * 3 / 4) { h = sh * 3 / 4; w = h * b.Width / MaxI(1, b.Height); }
    RECT frame = { 0, 0, w, h };
    b.Calls.AdjustWindowRect(&frame, style, FALSE);
    int fw = frame.right - frame.left, fh = frame.bottom - frame.top;
    setStyle(b.Window, GWL_STYLE, style);
    place(b.Window, HWND_TOP, (sw - fw) / 2, (sh - fh) / 2, fw, fh, SWP_FRAMECHANGED | SWP_SHOWWINDOW);
}

bool SaveMatchStart(Bench& b)
{
    FrontState& f = b.Front;
    if (!f.Saved) f.Saved = static_cast<FpsState*>(Allocate(sizeof(FpsState)));
    if (!f.Saved) return false;
    memcpy(f.Saved, b.Fps, sizeof(FpsState));
    f.SavedPlayer = b.Player;
    return true;
}

void RestartMatch(Bench& b, bool keepStats = false)
{
    FrontState& f = b.Front;
    if (!f.Saved) return;
    memcpy(b.Fps, f.Saved, sizeof(FpsState));
    bool captured = b.Player.Captured;
    RECT clip = b.Player.OriginalClip;
    b.Player = f.SavedPlayer;
    b.Player.Captured = captured;
    b.Player.OriginalClip = clip;
    b.Player.Keys = {};
    for (int32_t i = 0; i < b.ParticleCapacity; i++) b.Particles[i].Life = 0;
    for (int32_t i = 0; i < MaxDynamicLights; i++) b.DynamicLights[i].Life = 0;
    if (keepStats) return;
    b.Outcome->Kills = b.Outcome->Deaths = b.Outcome->Hits = b.Outcome->Shots = b.Outcome->ActiveFrames = 0;
    __atomic_store_n(&b.FrameCount, 0, __ATOMIC_RELEASE);
    b.LatencyCount = 0;
}

int32_t UpdateFront(Bench& b)
{
    FrontState& f = b.Front;
    int32_t in = f.Input;
    bool click = f.Click, moved = f.Moved;
    f.Input = 0;
    f.Click = f.Moved = false;
    if (f.Screen == FrontNone) return ActNone;
    int32_t items[MaxMenuItems];
    int32_t count = MenuItems(f, items);
    int32_t hovered = -1;
    for (int32_t k = 0; k < count; k++)
        if (MenuRowAt(f, k, f.MouseX, f.MouseY)) hovered = k;
    if (hovered >= 0 && (moved || click)) f.Index = hovered;
    f.Index = MinI(MaxI(f.Index, 0), count - 1);
    int32_t before = f.Index;
    if (in & NavUp) f.Index = (f.Index + count - 1) % count;
    if (in & NavDown) f.Index = (f.Index + 1) % count;
    if (f.Index != before || (moved && hovered >= 0 && hovered != f.Hovered)) Emit(b.Sounds, Click, 0.12f);
    f.Hovered = hovered;
    int32_t item = items[f.Index];
    int32_t step = (in & NavLeft) ? -1 : (in & NavRight) ? 1 : 0;
    bool confirm = (in & NavOk) != 0 || (click && hovered == f.Index);
    if (click && hovered == f.Index && (item == SetMouse || item == SetVolume || item == SetRotorVolume || item == SetFootVolume)) { step = f.MouseX < 0.1f ? -1 : 1; confirm = false; }
    if (in & NavCancel)
    {
        Emit(b.Sounds, Click, 0.15f);
        if (f.Screen == FrontSettings || f.Screen == FrontHelp) { f.Screen = f.Back; f.Index = 0; return ActNone; }
        if (f.Screen == FrontPause) return ActResume;
        if (f.Screen == FrontResults) return ActMain;
        return ActNone;
    }
    if (item == SetDisplay && (step != 0 || confirm)) { ApplyWindowMode(b, !f.Fullscreen); Emit(b.Sounds, Click, 0.18f); return ActNone; }
    if (item == SetMouse && step != 0) { f.Sensitivity = MinI(20, MaxI(1, f.Sensitivity + step)); Emit(b.Sounds, Click, 0.15f); return ActNone; }
    if (item == SetVolume && step != 0)
    {
        f.Volume = MinI(10, MaxI(0, f.Volume + step));
        b.Sounds.Quiet = 10 - f.Volume;
        Emit(b.Sounds, Click, 0.3f);
        return ActNone;
    }
    if ((item == SetRotorVolume || item == SetFootVolume) && step != 0)
    {
        int32_t& level = item == SetRotorVolume ? f.RotorVolume : f.FootVolume;
        level = MinI(10, MaxI(0, level + step));
        if (item == SetFootVolume) b.Sounds.FootQuiet = 10 - level;
        Emit(b.Sounds, Click, 0.10f);
        return ActNone;
    }
    if (!confirm) return ActNone;
    Emit(b.Sounds, Click, 0.22f);
    switch (item)
    {
    case MenuStart: case MenuAgain: return ActStart;
    case MenuResume: return ActResume;
    case MenuMain: return ActMain;
    case MenuQuit: return ActQuit;
    case MenuSettings: case MenuHelp:
        f.Back = f.Screen;
        f.Screen = item == MenuSettings ? FrontSettings : FrontHelp;
        f.Index = 0;
        return ActNone;
    case MenuBack: f.Screen = f.Back; f.Index = 0; return ActNone;
    default: return ActNone;
    }
}

void MenuCamera(Bench& b)
{
    FpsState& s = *b.Fps;
    FrontState& f = b.Front;
    f.Orbit += b.Dt * 0.045f;
    float radius = 70;
    Vec eye = V(Sin(f.Orbit) * radius, 0, Cos(f.Orbit) * radius);
    eye.Y = TerrainAt(s.Terrain, eye.X, eye.Z) + 26;
    s.Eye = eye;
    b.Eye = eye;
    b.Target = V(0, 3, 0);
    b.Fov = 1.0f;
    b.Player.Shield = 1e9f;
}

float MenuRow(Bench& b, int32_t k, bool selected)
{
    float top = MenuTop(b.Front) - k * 0.13f;
    HudRect(b, -0.3f, top - 0.105f, 0.3f, top, selected ? 0.1f : 0.015f, selected ? 0.2f : 0.035f, selected ? 0.28f : 0.05f, selected ? 0.95f : 0.85f);
    if (selected) HudRect(b, -0.3f, top - 0.105f, -0.292f, top, 0.35f, 0.85f, 1, 1);
    return top;
}

void FrontPauseInput(Bench& b, bool foreground)
{
    FrontState& f = b.Front;
    if (f.Screen == FrontNone && !b.Player.MatchOver && (!foreground || (f.Input & NavPause)))
    {
        f.Screen = FrontPause;
        f.Index = 0;
        f.Input = 0;
        f.Click = f.Moved = false;
    }
    f.Input &= ~NavPause;
}

void DrawFrontMenu(Bench& b)
{
    FrontState& f = b.Front;
    if (f.Screen == FrontMain)
    {
        HudRect(b, -1, -1, 1, 1, 0, 0.01f, 0.02f, 0.3f);
        HudRect(b, -1, 0.3f, 1, 0.72f, 0, 0.01f, 0.02f, 0.35f);
        Label(b, GameName, 0, 0.64f, 0.17f, 1.4f, 1, 0.85f, 0.4f, 1, true);
        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        PaviseLogo(b, -0.93f, 0.89f, 0.09f);
        Label(b, PaviseWord, -0.93f + 0.06f / aspect, 0.92f, 0.06f, 0.3f, 0.95f, 0.78f, 0.32f, 1);
    }
    else if (f.Screen == FrontPause || ((f.Screen == FrontSettings || f.Screen == FrontHelp) && f.Back == FrontPause))
        HudRect(b, -1, -1, 1, 1, 0, 0.01f, 0.02f, 0.55f);
    if (f.Screen == FrontPause) Label(b, PausedTitle, 0, 0.5f, 0.11f, 0.8f, 1, 0.85f, 0.4f, 1, true);
    if (f.Screen == FrontSettings)
    {
        HudRect(b, -0.36f, -0.6f, 0.36f, 0.5f, 0.012f, 0.03f, 0.045f, 0.9f);
        HudRect(b, -0.36f, 0.49f, 0.36f, 0.5f, 0.35f, 0.85f, 1, 1);
        Label(b, MenuSettings, 0, 0.46f, 0.08f, 0.6f, 1, 0.85f, 0.4f, 1, true);
        int32_t kind = b.Pad.Kind;
        Label(b, kind == 1 ? PadXboxText : kind == 2 ? PadSonyText : PadNoneText, 0, -0.5f, 0.05f, 0.66f,
            kind ? 0.4f : 1.0f, kind ? 0.95f : 0.6f, kind ? 0.6f : 0.4f, 1, true);
    }
    if (f.Screen == FrontHelp) DrawMenu(b);
    int32_t items[MaxMenuItems];
    int32_t count = MenuItems(f, items);
    for (int32_t k = 0; k < count; k++)
    {
        bool selected = k == f.Index;
        float top = MenuRow(b, k, selected);
        float tone = selected ? 1.0f : 0.82f;
        int32_t item = items[k];
        if (item != SetDisplay && item != SetMouse && item != SetVolume && item != SetRotorVolume && item != SetFootVolume)
        {
            Label(b, item, 0, top - 0.022f, 0.065f, 0.55f, tone, tone, tone, 1, true);
            continue;
        }
        Label(b, item, -0.27f, top - 0.025f, 0.058f, 0.3f, tone, tone, tone, 1);
        if (item == SetDisplay)
        {
            Label(b, f.Fullscreen ? SetFull : SetWindow, 0.16f, top - 0.025f, 0.058f, 0.24f, 0.4f, 0.9f, 1, 1, true);
            continue;
        }
        int32_t value = item == SetMouse ? f.Sensitivity : item == SetRotorVolume ? f.RotorVolume : item == SetFootVolume ? f.FootVolume : f.Volume;
        int32_t most = item == SetMouse ? 20 : 10;
        HudNumber(b, 0.03f, top - 0.075f, 0.04f, value, 1, 0.4f, 0.9f, 1, 1);
        HudRect(b, 0.12f, top - 0.06f, 0.27f, top - 0.045f, 0.2f, 0.25f, 0.3f, 1);
        HudRect(b, 0.12f, top - 0.06f, 0.12f + 0.15f * value / most, top - 0.045f, 0.35f, 0.85f, 1, 1);
    }
    HudRect(b, -1, -0.97f, 1, -0.86f, 0, 0.01f, 0.02f, 0.75f);
    Label(b, FrontHint, 0, -0.885f, 0.055f, 1.8f, 0.85f, 0.9f, 0.95f, 1, true);
}

bool FrontMessage(Bench& b, HWND window, UINT message, WPARAM wparam, LPARAM lparam, LRESULT& result)
{
    FrontState& f = b.Front;
    result = 0;
    if ((message == WM_SYSKEYDOWN && wparam == VK_RETURN) || (message == WM_KEYDOWN && wparam == VK_F11))
    {
        if (!(lparam & (1LL << 30))) ApplyWindowMode(b, !f.Fullscreen);
        return true;
    }
    if (message == WM_KILLFOCUS || (message == WM_ACTIVATEAPP && !wparam) || message == WM_ENTERSIZEMOVE) ReleasePreview(b);
    if (message == WM_SETCURSOR && LOWORD(lparam) == HTCLIENT && !b.Player.Captured)
    {
        if (!f.Arrow)
        {
            decltype(&::LoadCursorW) load = nullptr;
            if (Resolve(b.Calls.User32, "LoadCursorW", load)) f.Arrow = load(nullptr, MAKEINTRESOURCEW(32512));
            Resolve(b.Calls.User32, "SetCursor", f.SetCursorFn);
        }
        if (f.Arrow && f.SetCursorFn) f.SetCursorFn(f.Arrow);
        result = TRUE;
        return true;
    }
    if (f.Screen != FrontNone)
    {
        if (message == WM_MOUSEMOVE || message == WM_LBUTTONDOWN)
        {
            RECT client = {};
            if (b.Calls.GetClientRect(window, &client) && client.right > 0 && client.bottom > 0)
            {
                f.MouseX = 2.0f * static_cast<short>(LOWORD(lparam)) / client.right - 1;
                f.MouseY = 1 - 2.0f * static_cast<short>(HIWORD(lparam)) / client.bottom;
                f.Moved = true;
            }
            if (message == WM_LBUTTONDOWN) f.Click = true;
            return true;
        }
        if (message == WM_KEYDOWN)
        {
            if (wparam == VK_UP || wparam == 'W') f.Input |= NavUp;
            if (wparam == VK_DOWN || wparam == 'S') f.Input |= NavDown;
            if (wparam == VK_LEFT || wparam == 'A') f.Input |= NavLeft;
            if (wparam == VK_RIGHT || wparam == 'D') f.Input |= NavRight;
            if (wparam == VK_RETURN || wparam == VK_SPACE) f.Input |= NavOk;
            if ((wparam == VK_ESCAPE || wparam == VK_BACK) && !(lparam & (1LL << 30))) f.Input |= NavCancel;
            return true;
        }
        if (message == WM_KEYUP || message == WM_INPUT || message == WM_LBUTTONUP || message == WM_RBUTTONDOWN || message == WM_MOUSEWHEEL)
        {
            result = b.Calls.DefWindowProcW(window, message, wparam, lparam);
            return true;
        }
        return false;
    }
    if (message == WM_KEYDOWN && wparam == VK_ESCAPE) { if (!(lparam & (1LL << 30))) f.Input |= NavPause; return true; }
    if (!b.Player.Captured)
    {
        if (message == WM_LBUTTONDOWN) { CapturePreview(b); return true; }
        if (message == WM_INPUT || message == WM_KEYDOWN)
        {
            result = b.Calls.DefWindowProcW(window, message, wparam, lparam);
            return true;
        }
    }
    return false;
}
