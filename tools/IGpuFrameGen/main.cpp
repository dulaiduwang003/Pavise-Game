#include "Session.h"
#include "Managed.h"
#include "Demo.h"
#include <windows.h>
#include <roapi.h>
#include <dwmapi.h>
#include <shellapi.h>
#include <algorithm>
#include <cmath>
#include <filesystem>
#include <fstream>
#include <iomanip>
#include <memory>
#include <sstream>
#include <stdexcept>

using namespace std::chrono;
constexpr wchar_t panelClass[] = L"PaviseFrameGenControl";
constexpr wchar_t outputClass[] = L"PaviseFrameGenOutput";
constexpr wchar_t backingClass[] = L"PaviseFrameGenTestBackdrop";
constexpr UINT toggleKey = 1, exitKey = 2, startButton = 100, stopButton = 101, multiplierControl = 102;

static std::wstring Wide(const char* text) {
    const int size = MultiByteToWideChar(CP_UTF8, 0, text, -1, nullptr, 0);
    std::wstring result(size, L'\0');
    if (size) {
        MultiByteToWideChar(CP_UTF8, 0, text, -1, result.data(), size);
        result.pop_back();
    }
    return result;
}

static std::string Utf8(const std::wstring& text) {
    const int length = static_cast<int>(text.size());
    const int size = WideCharToMultiByte(CP_UTF8, 0, text.data(), length, nullptr, 0, nullptr, nullptr);
    std::string result(size, '\0');
    if (size) WideCharToMultiByte(CP_UTF8, 0, text.data(), length, result.data(), size, nullptr, nullptr);
    return result;
}

struct Window {
    HWND value{};
    ~Window() { if (value && IsWindow(value)) DestroyWindow(value); }
};

static LRESULT CALLBACK WindowProc(HWND window, UINT msg, WPARAM w, LPARAM l) {
    if (msg == WM_NCHITTEST && (GetWindowLongPtrW(window, GWL_EXSTYLE) & WS_EX_TRANSPARENT))
        return HTTRANSPARENT;
    if (msg == WM_MOUSEACTIVATE && (GetWindowLongPtrW(window, GWL_EXSTYLE) & WS_EX_NOACTIVATE))
        return MA_NOACTIVATE;
    if (msg == WM_CLOSE || msg == WM_COMMAND || msg == WM_HOTKEY) {
        // 命令在主循环处理 设备和捕获错误在这里可以恢复
        PostThreadMessageW(GetCurrentThreadId(), WM_APP + 1,
            msg == WM_CLOSE ? exitKey : LOWORD(w), msg == WM_COMMAND ? HIWORD(w) : 0);
        return 0;
    }
    return DefWindowProcW(window, msg, w, l);
}

static void Register(const wchar_t* name, HBRUSH background) {
    WNDCLASSW wc{};
    wc.lpfnWndProc = WindowProc;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wc.hbrBackground = background;
    wc.lpszClassName = name;
    if (!RegisterClassW(&wc)) throw std::runtime_error("Cannot register window class.");
}

static HWND Create(const wchar_t* name, const wchar_t* title, DWORD style, DWORD exStyle,
    int x, int y, int w, int h) {
    HWND window = CreateWindowExW(exStyle, name, title, style, x, y, w, h, nullptr, nullptr,
        GetModuleHandleW(nullptr), nullptr);
    if (!window) throw std::runtime_error("Cannot create application window.");
    return window;
}

static HWND CreateOutputWindow() {
    static const bool registered = (Register(outputClass, nullptr), true);
    (void)registered;
    HWND window = Create(outputClass, L"Pavise Frame Generation Output", WS_POPUP,
        WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, 0, 0, 16, 16);
    if (!SetLayeredWindowAttributes(window, 0, 255, LWA_ALPHA)) {
        DestroyWindow(window);
        throw std::runtime_error("Cannot initialize click-through output.");
    }
    return window;
}

static HWND Control(HWND parent, const wchar_t* cls, const wchar_t* title,
    int x, int y, int w, int h, UINT id = 0, DWORD style = 0) {
    HWND c = CreateWindowExW(0, cls, title, WS_CHILD | WS_VISIBLE | style | (id ? WS_TABSTOP : 0), x, y, w, h,
        parent, reinterpret_cast<HMENU>(static_cast<UINT_PTR>(id)), GetModuleHandleW(nullptr), nullptr);
    if (!c) throw std::runtime_error("Cannot create control.");
    SendMessageW(c, WM_SETFONT, reinterpret_cast<WPARAM>(GetStockObject(DEFAULT_GUI_FONT)), TRUE);
    return c;
}

static std::wstring Rates(const FrameCounts& before, const FrameCounts& after, double seconds) {
    std::wostringstream s;
    s << std::fixed << std::setprecision(1)
      << L"捕获 " << (after.captures - before.captures) / seconds
      << L" 帧/秒    提交原帧 " << (after.originals - before.originals) / seconds
      << L"    提交补帧 " << (after.generated - before.generated) / seconds;
    return s.str();
}

struct Probe {
    Window backing;
    RECT dest{};
    POINT sample{};
    bool blackBefore = false;
    unsigned greenSamples = 0, clicksPassed = 0;
    DWORD refreshHz = 0;
    COLORREF lastColor = CLR_INVALID;

    COLORREF ReadPoint() const {
        HDC screen = GetDC(nullptr);
        if (!screen) return CLR_INVALID;
        HDC memory = CreateCompatibleDC(screen);
        HBITMAP pixel = CreateCompatibleBitmap(screen, 1, 1);
        COLORREF color = CLR_INVALID;
        if (memory && pixel) {
            HGDIOBJ old = SelectObject(memory, pixel);
            if (BitBlt(memory, 0, 0, 1, 1, screen, sample.x, sample.y, SRCCOPY | CAPTUREBLT))
                color = GetPixel(memory, 0, 0);
            SelectObject(memory, old);
        }
        if (pixel) DeleteObject(pixel);
        if (memory) DeleteDC(memory);
        ReleaseDC(nullptr, screen);
        return color;
    }

    bool WaitForBackdrop() const {
        const auto end = FrameClock::now() + milliseconds(600);
        do {
            DwmFlush();
            if (WindowFromPoint(sample) == backing.value && ReadPoint() == RGB(0, 0, 0)) return true;
            Sleep(8);
        } while (FrameClock::now() < end);
        return false;
    }

    void Prepare(HWND target, HWND output, bool fullHD) {
        RECT source{};
        GetWindowRect(target, &source);
        MONITORINFOEXW info{};
        info.cbSize = sizeof(info);
        GetMonitorInfoW(MonitorFromWindow(target, MONITOR_DEFAULTTONEAREST), &info);
        DEVMODEW mode{};
        mode.dmSize = sizeof(mode);
        if (EnumDisplaySettingsW(info.szDevice, ENUM_CURRENT_SETTINGS, &mode)) refreshHz = mode.dmDisplayFrequency;
        const RECT work = info.rcWork;
        const LONG width = std::min(240L, (work.right - work.left) / 3);
        const LONG height = width * 9 / 16;
        // 独立的不透明黑窗把这个像素和源画面隔开
        const LONG sourceWidth = source.right - source.left, sourceHeight = source.bottom - source.top;
        RECT marker{source.left + sourceWidth / 8, source.top + sourceHeight / 8,
            source.left + 3 * sourceWidth / 8, source.top + 3 * sourceHeight / 8};
        for (int corner = 0; corner < 4; ++corner) {
            LONG x = (corner & 1) ? work.right - width - 4 : work.left + 4;
            LONG y = (corner & 2) ? work.bottom - height - 4 : work.top + 4;
            dest = {x, y, x + width, y + height};
            sample = {x + width / 4, y + height / 4};
            if (!PtInRect(&marker, sample)) break;
        }
        if (PtInRect(&marker, sample)) throw std::runtime_error("Test requires room for a separate output sample.");
        RECT visible = dest;
        if (fullHD) {
            dest.left = sample.x - 1920 / 4;
            dest.top = sample.y - 1080 / 4;
            dest.right = dest.left + 1920;
            dest.bottom = dest.top + 1080;
        }
        backing.value = Create(backingClass, L"Pavise test backdrop", WS_POPUP, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
            dest.left, dest.top, dest.right - dest.left, dest.bottom - dest.top);
        if (fullHD) {
            // 用全分辨率交换缓冲测试 桌面上只露出小块颜色探针
            OffsetRect(&visible, -dest.left, -dest.top);
            for (HWND window : {backing.value, output}) {
                HRGN region = CreateRectRgnIndirect(&visible);
                if (!region || !SetWindowRgn(window, region, FALSE)) {
                    if (region) DeleteObject(region);
                    throw std::runtime_error("Cannot limit the visible test region.");
                }
            }
        }
        SetWindowPos(backing.value, HWND_TOPMOST, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        RedrawWindow(backing.value, nullptr, nullptr, RDW_INVALIDATE | RDW_ERASE | RDW_UPDATENOW);
        blackBefore = WaitForBackdrop();
    }

    void Check() {
        if (WindowFromPoint(sample) != backing.value) return;
        ++clicksPassed;
        const COLORREF color = lastColor = ReadPoint();
        if (color != CLR_INVALID && GetGValue(color) > 160 && GetRValue(color) < 80 && GetBValue(color) < 80)
            ++greenSamples;
    }
};

static void WriteReport(const std::filesystem::path& path, const std::string& report) {
    std::ofstream out(path);
    out << report;
    out.close();
    if (!out) throw std::runtime_error("Cannot write test report.");
}

static int Run(const std::filesystem::path& reportPath, bool fullHD, unsigned factor, unsigned sourceFps) {
    const bool test = !reportPath.empty();
    const auto drawPeriod = microseconds(1000000 / sourceFps);
    Register(panelClass, reinterpret_cast<HBRUSH>(COLOR_BTNFACE + 1));
    Register(backingClass, static_cast<HBRUSH>(GetStockObject(BLACK_BRUSH)));
    Window panel, overlay;
    HWND status = nullptr;
    HWND multiplierBox = nullptr;
    if (!test) {
        panel.value = Create(panelClass, L"Pavise 核显补帧", WS_OVERLAPPED | WS_CAPTION |
            WS_SYSMENU | WS_MINIMIZEBOX, 0, CW_USEDEFAULT, CW_USEDEFAULT, 520, 232);
        Control(panel.value, L"STATIC", L"打开窗口化或无边框游戏，在游戏中按 Ctrl + Alt + F8 开始或停止。"
            L"\r\n目标输出帧率为游戏帧率乘以所选倍率。Ctrl + Alt + F9 退出。", 16, 14, 480, 42);
        Control(panel.value, L"BUTTON", L"3 秒后捕获前台窗口", 16, 62, 170, 32, startButton);
        Control(panel.value, L"BUTTON", L"停止", 200, 62, 80, 32, stopButton);
        Control(panel.value, L"STATIC", L"倍率", 304, 70, 38, 22);
        multiplierBox = Control(panel.value, L"COMBOBOX", L"", 346, 66, 128, 150, multiplierControl, CBS_DROPDOWNLIST);
        SendMessageW(multiplierBox, CB_ADDSTRING, 0, reinterpret_cast<LPARAM>(L"1× 原帧"));
        for (unsigned multiplier : FrameMultipliers) {
            const auto label = std::to_wstring(multiplier) + L"×";
            const auto index = SendMessageW(multiplierBox, CB_ADDSTRING, 0, reinterpret_cast<LPARAM>(label.c_str()));
            SendMessageW(multiplierBox, CB_SETITEMDATA, index, multiplier);
            if (multiplier == factor) SendMessageW(multiplierBox, CB_SETCURSEL, index, 0);
        }
        status = Control(panel.value, L"STATIC", L"等待选择游戏窗口。", 16, 106, 474, 75);
        const BOOL toggle = RegisterHotKey(panel.value, toggleKey, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_F8);
        const BOOL quit = RegisterHotKey(panel.value, exitKey, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_F9);
        if (!toggle || !quit) SetWindowTextW(status, L"部分快捷键已被占用，可使用本窗口的按钮和关闭键。");
        ShowWindow(panel.value, SW_SHOWNORMAL);
    }
    overlay.value = CreateOutputWindow();

    std::unique_ptr<Demo> demo;
    Probe probe;
    std::unique_ptr<Session> session;
    if (test) {
        demo = std::make_unique<Demo>(fullHD ? 1920 : 640, fullHD ? 1080 : 360, fullHD);
        demo->Draw(0);
        probe.Prepare(demo->Window(), overlay.value, fullHD);
        session = std::make_unique<Session>(demo->Window(), overlay.value, &probe.dest, nullptr, factor);
    }
    struct Timer {
        HANDLE h = CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        Timer() { if (!h) h = CreateWaitableTimerW(nullptr, FALSE, nullptr); }
        ~Timer() { if (h) CloseHandle(h); }
    } timer;
    if (!timer.h) throw std::runtime_error("Cannot create presentation timer.");
    auto now = FrameClock::now();
    const auto start = now;
    auto statsAt = now, inspectAt = now, drawAt = now, probeAt = now + milliseconds(600);
    auto armAt = FrameTime::max();
    auto countingFrom = FrameTime::max();
    unsigned demoFrame = 0, baseDemo = 0, sourceSubmits = 0, baseSourceSubmits = 0;
    FrameCounts previous{}, baseline{};
    std::wstring lastActiveRates;
    bool ready = false;
    while (true) {
        try {
            MSG msg;
            while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
                if (msg.message == WM_QUIT) return 0;
                if (msg.message != WM_APP + 1) {
                    TranslateMessage(&msg);
                    DispatchMessageW(&msg);
                    continue;
                }
                if (msg.wParam == exitKey) return 0;
                if (test) continue;
                if (msg.wParam == multiplierControl && msg.lParam == CBN_SELCHANGE) {
                    const auto index = SendMessageW(multiplierBox, CB_GETCURSEL, 0, 0);
                    const unsigned selected = index > 0 ? static_cast<unsigned>(SendMessageW(multiplierBox, CB_GETITEMDATA, index, 0)) : 1;
                    if (selected == factor) continue;
                    factor = selected;
                    session.reset();
                    armAt = FrameTime::max();
                    EnableWindow(GetDlgItem(panel.value, startButton), factor != 1);
                    SetWindowTextW(status, factor == 1 ? L"使用游戏原帧。" : L"已选择倍率。在游戏中按 Ctrl + Alt + F8 开始。");
                } else if (msg.wParam == stopButton || (msg.wParam == toggleKey && session)) {
                    session.reset();
                    armAt = FrameTime::max();
                    SetWindowTextW(status, L"补帧已停止。");
                } else if (msg.wParam == startButton && factor != 1) {
                    session.reset();
                    armAt = FrameClock::now() + seconds(3);
                    SetWindowTextW(status, L"请在 3 秒内切换到游戏。");
                } else if (msg.wParam == toggleKey && factor != 1) armAt = FrameClock::now();
            }
            now = FrameClock::now();
            if (now >= armAt) {
                armAt = FrameTime::max();
                HWND target = GetAncestor(GetForegroundWindow(), GA_ROOT);
                DWORD pid = 0;
                GetWindowThreadProcessId(target, &pid);
                if (!pid || pid == GetCurrentProcessId() || target == GetShellWindow() || target == GetDesktopWindow())
                    SetWindowTextW(status, L"请先切换到游戏窗口，再启动补帧。");
                else {
                    session = std::make_unique<Session>(target, overlay.value, nullptr, nullptr, factor);
                    statsAt = FrameClock::now();
                    previous = {};
                    lastActiveRates.clear();
                    ready = false;
                    SetWindowTextW(status, (L"补帧设备  " + session->AdapterName()).c_str());
                }
            }
            if (test && now >= drawAt) {
                if (demo->Draw(++demoFrame)) ++sourceSubmits;
                drawAt += drawPeriod;
                if (drawAt <= now) drawAt = now + drawPeriod;
            }
            if (session && now >= inspectAt) {
                if (!session->UpdateVisibility()) {
                    if (test) throw std::runtime_error("Test source closed unexpectedly.");
                    session.reset();
                    SetWindowTextW(status, L"游戏窗口已关闭，补帧已停止。");
                }
                inspectAt = now + milliseconds(100);
            }
            if (session) session->Process(ready);
            ready = false;
            now = FrameClock::now();
            if (test) {
                if (now >= probeAt) {
                    probe.Check();
                    probeAt = now + milliseconds(400);
                }
                if (countingFrom == FrameTime::max() && now - start >= seconds(1) && session->Counts().captures >= 3) {
                    countingFrom = now;
                    baseline = session->Counts();
                    baseDemo = demoFrame;
                    baseSourceSubmits = sourceSubmits;
                }
                if (now - start >= seconds(12) ||
                    (countingFrom != FrameTime::max() && now - countingFrom >= seconds(6))) {
                    const auto& c = session->Counts();
                    const auto cap = c.captures - baseline.captures;
                    const auto gen = c.generated - baseline.generated;
                    const auto orig = c.originals - baseline.originals;
                    const auto elapsed = duration<double>(now - (countingFrom == FrameTime::max() ? start : countingFrom)).count();
                    const SIZE inputSize = session->CaptureSize();
                    const COLORREF capturedMarker = session->ReadTestMarker();
                    ShowWindow(overlay.value, SW_HIDE);
                    const bool blackAfter = probe.WaitForBackdrop();
                    unsigned long long phaseTotal = 0;
                    for (unsigned i = 0; i < factor - 1; ++i) phaseTotal += c.phases[i] - baseline.phases[i];
                    const bool ok = cap >= 8 && orig >= 4 && gen >= 4 && phaseTotal == gen && probe.blackBefore && blackAfter &&
                        probe.greenSamples >= 2 && GetGValue(capturedMarker) > 160 &&
                        GetRValue(capturedMarker) < 80 && GetBValue(capturedMarker) < 80 &&
                        inputSize.cx == (fullHD ? 1920 : 640) && inputSize.cy == (fullHD ? 1080 : 360);
                    std::ostringstream report;
                    report << "result=" << (ok ? "pass" : "fail") << "\nsource_adapter=" << Utf8(demo->AdapterName())
                        << "\nrequested_multiplier=" << factor << "\nsource_fps_target=" << sourceFps
                        << "\nmonitor_refresh_hz=" << probe.refreshHz
                        << "\ninterpolation_adapter=" << Utf8(session->AdapterName())
                        << "\ninput_and_midpoint_size=" << inputSize.cx << "x" << inputSize.cy
                        << "\noutput_window_size=" << probe.dest.right - probe.dest.left << "x" << probe.dest.bottom - probe.dest.top
                        << "\nseconds=" << elapsed
                        << "\nsource_draws=" << demoFrame - baseDemo << "\nsource_submits=" << sourceSubmits - baseSourceSubmits
                        << "\ncaptured=" << cap << "\noriginal_submits=" << orig
                        << "\ngenerated_submits=" << gen << "\ndropped_original=" << c.droppedOriginals - baseline.droppedOriginals
                        << "\ndropped_midpoint=" << c.droppedMidpoints - baseline.droppedMidpoints
                        << "\nblack_backdrop_before=" << probe.blackBefore << "\ngreen_output_samples=" << probe.greenSamples
                        << "\nhit_tests_reached_backdrop=" << probe.clicksPassed << "\nlast_sample_colorref=" << probe.lastColor
                        << "\ncapture_marker_colorref=" << capturedMarker << "\nblack_backdrop_after_hide=" << blackAfter << "\n";
                    for (unsigned i = 0; i < factor - 1; ++i)
                        report << "phase_" << i + 1 << "_submits=" << c.phases[i] - baseline.phases[i] << "\n";
                    WriteReport(reportPath, report.str());
                    return ok ? 0 : 2;
                }
            } else if (session && now - statsAt >= seconds(1)) {
                const auto& counts = session->Counts();
                const bool active = session->Visible();
                if (active && counts.captures > previous.captures)
                    lastActiveRates = Rates(previous, counts, duration<double>(now - statsAt).count());
                const std::wstring line = active ? (counts.captures > previous.captures ? lastActiveRates : L"等待游戏更新画面。") :
                    L"已暂停，切回游戏后继续。\r\n" + lastActiveRates;
                SetWindowTextW(status, (session->AdapterName() + L"\r\n" + line).c_str());
                previous = counts;
                statsAt = now;
            }
        } catch (const std::exception& e) {
            if (test) throw;
            session.reset();
            armAt = FrameTime::max();
            ready = false;
            SetWindowTextW(status, (L"补帧已停止。  " + Wide(e.what())).c_str());
        }
        FrameTime due = armAt;
        if (test) due = std::min(due, drawAt);
        if (session) due = std::min({due, session->Deadline(), inspectAt});
        HANDLE handles[2]{};
        DWORD count = 0;
        HANDLE captureEvent = session ? session->ReadyEvent() : nullptr;
        if (captureEvent) handles[count++] = captureEvent;
        if (due != FrameTime::max()) {
            LARGE_INTEGER delay{};
            delay.QuadPart = -std::max<long long>(1, duration_cast<nanoseconds>(due - FrameClock::now()).count() / 100);
            if (!SetWaitableTimer(timer.h, &delay, 0, nullptr, nullptr, FALSE)) throw std::runtime_error("Cannot arm frame timer.");
            handles[count++] = timer.h;
        }
        const DWORD event = MsgWaitForMultipleObjectsEx(count, handles, INFINITE, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        if (event == WAIT_FAILED) throw std::runtime_error("Frame event wait failed.");
        ready = captureEvent && event == WAIT_OBJECT_0;
    }
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    int argc = 0;
    auto argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    std::filesystem::path report;
    const bool managed = argv && argc >= 2 && wcscmp(argv[1], L"--managed") == 0;
    const bool fullHD = argv && argc >= 2 && wcscmp(argv[1], L"--self-test-1080p") == 0;
    const bool test = argv && argc >= 2 && (fullHD || wcscmp(argv[1], L"--self-test") == 0);
    if (test && argc >= 3) report = argv[2];
    const HRESULT hr = RoInitialize(RO_INIT_MULTITHREADED);
    int code = 1;
    try {
        if (FAILED(hr)) throw std::runtime_error("Windows Runtime initialization failed.");
        unsigned factor = 2, sourceFps = 30;
        if (test) {
            if (report.empty() || argc > 5) throw std::runtime_error("Expected report path, optional multiplier (2, 3, 4 or 6), and optional source FPS.");
            if (argc >= 4) {
                const std::wstring value = argv[3];
                if (value.size() != 1 || value[0] < L'0' || value[0] > L'9' ||
                    !IsFrameMultiplier(static_cast<unsigned>(value[0] - L'0')))
                    throw std::runtime_error("Expected multiplier 2, 3, 4 or 6.");
                factor = static_cast<unsigned>(value[0] - L'0');
            }
            if (argc == 5) {
                wchar_t* end = nullptr;
                long rate = wcstol(argv[4], &end, 10);
                if (*end || rate < 10 || rate > 120) throw std::runtime_error("Expected a source FPS between 10 and 120.");
                sourceFps = static_cast<unsigned>(rate);
            }
        }
        code = managed ? RunManaged(argc, argv, CreateOutputWindow) : Run(report, fullHD, factor, sourceFps);
    } catch (const std::exception& e) {
        if (managed) {
            OutputDebugStringA(e.what());
            code = 4;
        } else if (!report.empty()) {
            std::ofstream out(report);
            out << "result=error\nerror=" << e.what() << '\n';
        } else MessageBoxW(nullptr, Wide(e.what()).c_str(), L"Pavise 核显补帧", MB_ICONERROR);
    }
    if (argv) LocalFree(argv);
    if (SUCCEEDED(hr)) RoUninitialize();
    return code;
}
