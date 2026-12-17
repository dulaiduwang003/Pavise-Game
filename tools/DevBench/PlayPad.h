
void PadKey(PlayerInput& keys, WPARAM key, bool now, bool before)
{
    if (now != before) PlayerKey(keys, key, now, false);
}

WORD SonyButtons(const USHORT* usages, ULONG count)
{
    static const WORD map[13] = { 0, XINPUT_GAMEPAD_X, XINPUT_GAMEPAD_A, XINPUT_GAMEPAD_B, XINPUT_GAMEPAD_Y, XINPUT_GAMEPAD_LEFT_SHOULDER,
        XINPUT_GAMEPAD_RIGHT_SHOULDER, 0, 0, XINPUT_GAMEPAD_BACK, XINPUT_GAMEPAD_START, XINPUT_GAMEPAD_LEFT_THUMB, XINPUT_GAMEPAD_RIGHT_THUMB };
    WORD buttons = 0;
    for (ULONG k = 0; k < count; k++)
        if (usages[k] < 13) buttons |= map[usages[k]];
    return buttons;
}

WORD HatButtons(ULONG hat)
{
    static const WORD map[8] = { XINPUT_GAMEPAD_DPAD_UP, XINPUT_GAMEPAD_DPAD_UP | XINPUT_GAMEPAD_DPAD_RIGHT, XINPUT_GAMEPAD_DPAD_RIGHT,
        XINPUT_GAMEPAD_DPAD_RIGHT | XINPUT_GAMEPAD_DPAD_DOWN, XINPUT_GAMEPAD_DPAD_DOWN, XINPUT_GAMEPAD_DPAD_DOWN | XINPUT_GAMEPAD_DPAD_LEFT,
        XINPUT_GAMEPAD_DPAD_LEFT, XINPUT_GAMEPAD_DPAD_LEFT | XINPUT_GAMEPAD_DPAD_UP };
    return hat < 8 ? map[hat] : 0;
}

void PadRawInput(Bench& b, LPARAM lparam)
{
    PadState& pad = b.Pad;
    UINT size = 0;
    if (b.Calls.GetRawInputData(reinterpret_cast<HRAWINPUT>(lparam), RID_INPUT, nullptr, &size, sizeof(RAWINPUTHEADER)) != 0
        || size < sizeof(RAWINPUTHEADER) || size > sizeof(pad.Raw)) return;
    if (b.Calls.GetRawInputData(reinterpret_cast<HRAWINPUT>(lparam), RID_INPUT, pad.Raw, &size, sizeof(RAWINPUTHEADER)) != size) return;
    const RAWINPUT* raw = reinterpret_cast<const RAWINPUT*>(pad.Raw);
    if (raw->header.dwType != RIM_TYPEHID || raw->data.hid.dwCount == 0 || raw->data.hid.dwSizeHid == 0) return;
    if (!pad.HidTried)
    {
        pad.HidTried = true;
        pad.HidDll = LoadSystem(L"hid.dll");
        if (!pad.HidDll || !Resolve(pad.HidDll, "HidP_GetUsages", pad.HidUsages) || !Resolve(pad.HidDll, "HidP_GetUsageValue", pad.HidValue)
            || !Resolve(b.Calls.User32, "GetRawInputDeviceInfoW", pad.DeviceInfo)) pad.HidUsages = nullptr;
    }
    if (!pad.HidUsages) return;
    if (raw->header.hDevice != pad.HidDevice)
    {
        UINT need = sizeof(pad.Preparsed);
        if (pad.DeviceInfo(raw->header.hDevice, RIDI_PREPARSEDDATA, pad.Preparsed, &need) == static_cast<UINT>(-1)) return;
        pad.HidDevice = raw->header.hDevice;
    }
    char* report = reinterpret_cast<char*>(const_cast<BYTE*>(raw->data.hid.bRawData)) + (raw->data.hid.dwCount - 1) * raw->data.hid.dwSizeHid;
    ULONG length = raw->data.hid.dwSizeHid;
    const LONG ok = 0x00110000;
    USHORT usages[32];
    ULONG count = 32;
    WORD buttons = pad.HidUsages(0, 9, 0, usages, &count, pad.Preparsed, report, length) == ok ? SonyButtons(usages, count) : 0;
    auto axis = [&](USHORT usage, float rest)
    {
        ULONG value = 0;
        if (pad.HidValue(0, 1, 0, usage, &value, pad.Preparsed, report, length) != ok) return rest;
        return value > 255 ? Clamp(value / 65535.0f, 0, 1) : value / 255.0f;
    };
    ULONG hat = 8;
    if (pad.HidValue(0, 1, 0, 0x39, &hat, pad.Preparsed, report, length) != ok) hat = 8;
    auto stick = [](float v) { return static_cast<SHORT>(Clamp(v * 2 - 1, -1, 1) * 32767); };
    XINPUT_GAMEPAD& g = pad.Hid;
    g.wButtons = buttons | HatButtons(hat);
    g.sThumbLX = stick(axis(0x30, 0.5f));
    g.sThumbLY = stick(1 - axis(0x31, 0.5f));
    g.sThumbRX = stick(axis(0x32, 0.5f));
    g.sThumbRY = stick(1 - axis(0x35, 0.5f));
    g.bLeftTrigger = static_cast<BYTE>(axis(0x33, 0) * 255);
    g.bRightTrigger = static_cast<BYTE>(axis(0x34, 0) * 255);
    pad.HidSeen = true;
}

void PollPad(Bench& b)
{
    PadState& pad = b.Pad;
    if (!pad.Tried)
    {
        pad.Tried = true;
        pad.Dll = LoadSystem(L"xinput1_4.dll");
        if (!pad.Dll) pad.Dll = LoadSystem(L"xinput9_1_0.dll");
        if (pad.Dll && !Resolve(pad.Dll, "XInputGetState", pad.GetState)) pad.GetState = nullptr;
    }
    if (!pad.GetState && !pad.HidSeen) return;
    XINPUT_STATE state = {};
    PlayerInput& keys = b.Player.Keys;
    WORD buttons = 0;
    float lx = 0, ly = 0, rx = 0, ry = 0;
    bool fire = false, aim = false;
    bool connected = false;
    for (DWORD slot = 0; pad.GetState && slot < 4 && !connected; slot++) connected = pad.GetState(slot, &state) == ERROR_SUCCESS;
    pad.Kind = connected ? 1 : 0;
    if (!connected && pad.HidSeen)
    {
        state.Gamepad = pad.Hid;
        connected = true;
        pad.Kind = 2;
    }
    if (connected)
    {
        const XINPUT_GAMEPAD& g = state.Gamepad;
        buttons = g.wButtons;
        lx = g.sThumbLX / 32767.0f;
        ly = g.sThumbLY / 32767.0f;
        rx = g.sThumbRX / 32767.0f;
        ry = g.sThumbRY / 32767.0f;
        fire = g.bRightTrigger > 80;
        aim = g.bLeftTrigger > 80;
    }
    if (b.Front.Enabled && b.Front.Screen != FrontNone)
    {
        WORD before = pad.Buttons;
        auto pressed = [&](WORD mask) { return (buttons & mask) != 0 && (before & mask) == 0; };
        bool up = ly > 0.5f || (buttons & XINPUT_GAMEPAD_DPAD_UP), down = ly < -0.5f || (buttons & XINPUT_GAMEPAD_DPAD_DOWN);
        bool left = lx < -0.5f || (buttons & XINPUT_GAMEPAD_DPAD_LEFT), right = lx > 0.5f || (buttons & XINPUT_GAMEPAD_DPAD_RIGHT);
        FrontState& f = b.Front;
        if (up && !pad.Up) f.Input |= NavUp;
        if (down && !pad.Down) f.Input |= NavDown;
        if (left && !pad.Left) f.Input |= NavLeft;
        if (right && !pad.Right) f.Input |= NavRight;
        if (pressed(XINPUT_GAMEPAD_A)) f.Input |= NavOk;
        if (pressed(XINPUT_GAMEPAD_B) || pressed(XINPUT_GAMEPAD_START)) f.Input |= NavCancel;
        pad.Up = up; pad.Down = down; pad.Left = left; pad.Right = right;
        pad.Fire = fire;
        pad.Aim = aim;
        pad.Buttons = buttons;
        keys = {};
        return;
    }
    bool up = ly > 0.35f, down = ly < -0.35f, left = lx < -0.35f, right = lx > 0.35f;
    PadKey(keys, 'W', up, pad.Up);
    PadKey(keys, 'S', down, pad.Down);
    PadKey(keys, 'A', left, pad.Left);
    PadKey(keys, 'D', right, pad.Right);
    pad.Up = up; pad.Down = down; pad.Left = left; pad.Right = right;
    auto curve = [](float v) { float a = Abs(v) < 0.15f ? 0 : (Abs(v) - 0.15f) / 0.85f; return (v < 0 ? -a : a) * a; };
    keys.Dx += curve(rx) * 1400 * b.Dt;
    keys.Dy -= curve(ry) * 1400 * b.Dt;
    if (fire && !pad.Fire) keys.Fire = keys.Tap = true;
    if (!fire && pad.Fire) keys.Fire = false;
    if (aim != pad.Aim) keys.Aim = aim;
    pad.Fire = fire;
    pad.Aim = aim;
    WORD before = pad.Buttons;
    auto held = [&](WORD mask) { return (buttons & mask) != 0; };
    auto was = [&](WORD mask) { return (before & mask) != 0; };
    PadKey(keys, VK_SPACE, held(XINPUT_GAMEPAD_A), was(XINPUT_GAMEPAD_A));
    PadKey(keys, 'C', held(XINPUT_GAMEPAD_B), was(XINPUT_GAMEPAD_B));
    PadKey(keys, 'R', held(XINPUT_GAMEPAD_X), was(XINPUT_GAMEPAD_X));
    PadKey(keys, 'G', held(XINPUT_GAMEPAD_LEFT_SHOULDER), was(XINPUT_GAMEPAD_LEFT_SHOULDER));
    PadKey(keys, 'V', held(XINPUT_GAMEPAD_RIGHT_SHOULDER), was(XINPUT_GAMEPAD_RIGHT_SHOULDER));
    PadKey(keys, VK_SHIFT, held(XINPUT_GAMEPAD_LEFT_THUMB), was(XINPUT_GAMEPAD_LEFT_THUMB));
    PadKey(keys, 'F', held(XINPUT_GAMEPAD_RIGHT_THUMB), was(XINPUT_GAMEPAD_RIGHT_THUMB));
    PadKey(keys, 'H', held(XINPUT_GAMEPAD_DPAD_UP), was(XINPUT_GAMEPAD_DPAD_UP));
    PadKey(keys, 'Z', held(XINPUT_GAMEPAD_DPAD_DOWN), was(XINPUT_GAMEPAD_DPAD_DOWN));
    PadKey(keys, 'Q', held(XINPUT_GAMEPAD_DPAD_LEFT), was(XINPUT_GAMEPAD_DPAD_LEFT));
    PadKey(keys, 'E', held(XINPUT_GAMEPAD_DPAD_RIGHT), was(XINPUT_GAMEPAD_DPAD_RIGHT));
    PadKey(keys, 'M', held(XINPUT_GAMEPAD_BACK), was(XINPUT_GAMEPAD_BACK));
    if (b.Front.Enabled) { if (held(XINPUT_GAMEPAD_START) && !was(XINPUT_GAMEPAD_START)) b.Front.Input |= NavPause; }
    else PadKey(keys, VK_TAB, held(XINPUT_GAMEPAD_START), was(XINPUT_GAMEPAD_START));
    if (held(XINPUT_GAMEPAD_Y) && !was(XINPUT_GAMEPAD_Y)) keys.Wheel = 1;
    pad.Buttons = buttons;
}
