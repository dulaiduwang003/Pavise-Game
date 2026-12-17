#include "Managed.h"
#include "Session.h"
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <limits>
#include <string>

using namespace std::chrono;

namespace {
struct Handle {
    HANDLE value{};
    ~Handle() { if (value) CloseHandle(value); }
};

struct RedirectedStream {
    HANDLE handle{};
    std::string pending;
    explicit RedirectedStream(DWORD stream) {
        HANDLE output = GetStdHandle(stream);
        if (!output || output == INVALID_HANDLE_VALUE) return;
        DWORD kind = GetFileType(output);
        DWORD mode = PIPE_NOWAIT;
        if (kind == FILE_TYPE_DISK || (kind == FILE_TYPE_PIPE && SetNamedPipeHandleState(output, &mode, nullptr, nullptr)))
            handle = output;
    }
    void flush() {
        if (pending.empty()) return;
        DWORD written = 0;
        if (WriteFile(handle, pending.data(), static_cast<DWORD>(pending.size()), &written, nullptr))
            pending.erase(0, written);
        else if (GetLastError() == ERROR_BROKEN_PIPE) { handle = nullptr; pending.clear(); }
    }
    void send(const char* text) {
        if (!handle) return;
        // 保留写了一半的行 状态读取方卡住也不能拖住捕获或退出
        if (pending.size() + std::strlen(text) <= 4096) pending += text;
        flush();
    }
};

RedirectedStream& stream(DWORD id) {
    static RedirectedStream out(STD_OUTPUT_HANDLE), err(STD_ERROR_HANDLE);
    return id == STD_OUTPUT_HANDLE ? out : err;
}

void diagnose(const char* error) {
    std::string text = std::string("PaviseFrameGen managed: ") + error + "\n";
    OutputDebugStringA(text.c_str());
    stream(STD_ERROR_HANDLE).send(text.c_str());
}

bool decimal(const wchar_t* text, unsigned long long limit, unsigned long long& value) {
    value = 0;
    for (; *text; ++text) {
        if (*text < L'0' || *text > L'9') return false;
        unsigned digit = *text - L'0';
        if (digit > limit || value > (limit - digit) / 10) return false;
        value = value * 10 + digit;
    }
    return value != 0;
}

struct Binding {
    HWND output{}, source{};
    std::unique_ptr<Session> session;
    void reset() {
        session.reset();
        if (output) DestroyWindow(output);
        source = output = nullptr;
    }
    ~Binding() { reset(); }
};

enum class Status { Initial, Waiting, Paused, Active, Passthrough };
struct Reporter {
    explicit Reporter(unsigned requestedFactor) : factor(requestedFactor) {}
    // Reporter 先于 Binding 销毁 等待或计时器出错回滚时仍会结束当前分段
    ~Reporter() { try { end("error"); } catch (...) {} }
    unsigned factor;
    Status status = Status::Initial;
    Session* activeSession{};
    FrameCounts previous{}, segmentStart{};
    FrameTime since{}, activeSince{};
    void end(const char* reason) {
        if (!activeSession) return;
        const auto elapsed = duration_cast<milliseconds>(FrameClock::now() - activeSince).count();
        // 保护流程已结清计数并释放捕获 暂停会清掉它的前台锁存
        if (!activeSession->Bypassed()) activeSession->Pause();
        const auto& total = activeSession->Counts();
        char line[256];
        std::snprintf(line, sizeof(line), "summary %s %u %lld %llu %llu %llu %llu %llu\n", reason, factor,
            elapsed, total.captures - segmentStart.captures, total.originals - segmentStart.originals,
            total.droppedOriginals - segmentStart.droppedOriginals, total.generated - segmentStart.generated,
            total.droppedMidpoints - segmentStart.droppedMidpoints);
        activeSession = nullptr;
        stream(STD_OUTPUT_HANDLE).send(line);
    }
    void change(Status next, Session* session) {
        if (status == next) return;
        end(next == Status::Passthrough ? "passthrough" : next == Status::Paused ? "pause" : "window");
        status = next;
        if (next == Status::Active) {
            activeSession = session;
            previous = segmentStart = session->Counts();
            since = activeSince = FrameClock::now();
        }
        const char* line = "waiting\n";
        if (next == Status::Active) line = "active\n";
        else if (next == Status::Paused) line = "paused\n";
        else if (next == Status::Passthrough) line = "passthrough\n";
        stream(STD_OUTPUT_HANDLE).send(line);
    }
    void rates(const FrameCounts& current, FrameTime now) {
        const double seconds = duration<double>(now - since).count();
        if (seconds < 1) return;
        auto rate = [seconds](unsigned long long delta) { return static_cast<unsigned>(delta / seconds + 0.5); };
        char line[96];
        std::snprintf(line, sizeof(line), "fps %u %u %u\n", rate(current.captures - previous.captures),
                      rate(current.originals - previous.originals), rate(current.generated - previous.generated));
        stream(STD_OUTPUT_HANDLE).send(line);
        previous = current;
        since = now;
    }
};

constexpr UINT focusMessage = WM_APP + 17;
void CALLBACK focusChanged(HWINEVENTHOOK, DWORD, HWND, LONG, LONG, DWORD, DWORD) {
    PostThreadMessageW(GetCurrentThreadId(), focusMessage, 0, 0);
}
struct FocusHook {
    HWINEVENTHOOK hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, nullptr,
                                        focusChanged, 0, 0, WINEVENT_OUTOFCONTEXT);
    ~FocusHook() { if (hook) UnhookWinEvent(hook); }
};

int run(const ManagedTarget& target, HANDLE parent, HANDLE stop, unsigned factor, HWND (*createOutput)()) {
    Handle timer{CreateWaitableTimerExW(nullptr, nullptr, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS)};
    if (!timer.value) timer.value = CreateWaitableTimerW(nullptr, FALSE, nullptr);
    if (!timer.value) throw std::runtime_error("Cannot create presentation timer.");
    MSG msg;
    PeekMessageW(&msg, nullptr, 0, 0, PM_NOREMOVE);
    FocusHook focus;
    Binding binding;
    Reporter report(factor);
    unsigned failures = 0;
    FrameTime retryAt{}, stableSince{}, inspectAt{}, armedUntil{};
    bool frameReady = false;
    const HANDLE lifetime[] = {stop, parent, target.process};
    for (;;) {
        DWORD life = WaitForMultipleObjects(3, lifetime, FALSE, 0);
        if (life != WAIT_TIMEOUT) {
            report.end(life == WAIT_FAILED ? "error" : life == WAIT_OBJECT_0 ? "stop" : "exit");
            return life == WAIT_FAILED ? 3 : 0;
        }
        for (int i = 0; i < 64 && PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE); ++i) {
            if (msg.message == WM_QUIT || (msg.message == WM_APP + 1 && msg.wParam == 2)) {
                report.end("exit");
                return 0;
            }
            if (msg.message == focusMessage) inspectAt = {};
            else { TranslateMessage(&msg); DispatchMessageW(&msg); }
        }
        FrameTime now = FrameClock::now();
        HWND desired = target.Foreground();
        try {
            if (!desired) {
                DWORD owner = 0;
                if (binding.source && (!GetWindowThreadProcessId(binding.source, &owner) || owner != target.pid)) {
                    report.end("window");
                    binding.reset();
                }
                report.change(binding.session ? Status::Paused : Status::Waiting, nullptr);
                if (binding.session) binding.session->Pause();
                stableSince = {};
                frameReady = false;
            } else if (now >= retryAt) {
                if (binding.source != desired) {
                    report.change(Status::Waiting, nullptr);
                    binding.reset();
                    frameReady = false;
                    binding.output = createOutput();
                    binding.source = desired;
                    binding.session = std::make_unique<Session>(desired, binding.output, nullptr, &target, factor);
                    stableSince = {};
                } else if (!binding.session->Visible() || now >= inspectAt) {
                    if (!binding.session->UpdateVisibility()) throw std::runtime_error("Capture window closed during tracking.");
                }
                if (target.Foreground() == desired && (binding.session->Visible() || binding.session->Bypassed())) {
                    if (!binding.session->Bypassed()) {
                        report.change(Status::Active, binding.session.get());
                        const auto previous = binding.session->Counts().originals;
                        binding.session->Process(frameReady);
                        if (binding.session->Counts().originals != previous) {
                            if (stableSince == FrameTime{}) stableSince = now;
                            else if (now - stableSince >= seconds(5)) failures = 0;
                        }
                    }
                    if (binding.session->Bypassed()) {
                        report.change(Status::Passthrough, nullptr);
                        stableSince = {};
                    } else report.rates(binding.session->Counts(), FrameClock::now());
                } else {
                    report.change(Status::Paused, nullptr);
                    binding.session->Pause();
                }
            } else report.change(Status::Waiting, nullptr);
        } catch (const std::exception& error) {
            const bool failed = desired && target.Foreground() == desired && !dynamic_cast<const ManagedWindowChanged*>(&error);
            report.end(failed ? "error" : "window");
            report.change(Status::Waiting, nullptr);
            binding.reset();
            stableSince = {};
            if (failed) {
                ++failures;
                char text[900];
                std::snprintf(text, sizeof(text), "attempt %u/3: %.800s", failures, error.what());
                diagnose(text);
                if (failures >= 3) return 4;
                retryAt = FrameClock::now() + seconds(failures == 1 ? 1 : 3);
            }
        }
        frameReady = false;
        stream(STD_OUTPUT_HANDLE).flush();
        stream(STD_ERROR_HANDLE).flush();
        now = FrameClock::now();
        const bool active = binding.session && binding.session->Visible();
        if (now >= inspectAt) inspectAt = now + milliseconds(active ? 100 : 750);
        FrameTime due = inspectAt;
        if (desired && retryAt > now) due = std::min(due, retryAt);
        if (active) due = std::min(due, binding.session->Deadline());
        // 只有下一次呈现或窗口检查的时间改变才重设计时器。
        if (due != armedUntil) {
            LARGE_INTEGER delay{};
            delay.QuadPart = -std::max<long long>(1, duration_cast<nanoseconds>(due - now).count() / 100);
            if (!SetWaitableTimer(timer.value, &delay, 0, nullptr, nullptr, FALSE)) throw std::runtime_error("Cannot arm managed timer.");
            armedUntil = due;
        }
        HANDLE ready = active ? binding.session->ReadyEvent() : nullptr;
        HANDLE handles[5];
        DWORD count = 0;
        handles[count++] = stop;
        handles[count++] = parent;
        handles[count++] = target.process;
        DWORD readyIndex = MAXDWORD;
        if (ready) {
            readyIndex = count;
            handles[count++] = ready;
        }
        handles[count++] = timer.value;
        DWORD event = MsgWaitForMultipleObjectsEx(count, handles, INFINITE, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        if (event == WAIT_OBJECT_0 + count - 1) armedUntil = {};
        if (event == WAIT_FAILED) throw std::runtime_error("Managed wait failed.");
        if (event < WAIT_OBJECT_0 + 3) {
            report.end(event == WAIT_OBJECT_0 ? "stop" : "exit");
            return 0;
        }
        frameReady = readyIndex != MAXDWORD && event == WAIT_OBJECT_0 + readyIndex;
    }
}
}

int RunManaged(int argc, wchar_t* const* argv, HWND (*createOutput)()) {
    unsigned long long parentId, targetId, expectedBirth = 0, factor = 2;
    if (argc < 5 || argc > 7 || !decimal(argv[2], MAXDWORD, parentId) || !decimal(argv[3], MAXDWORD, targetId) ||
        !argv[4][0] || targetId == GetCurrentProcessId() || parentId == GetCurrentProcessId() ||
        (argc >= 6 && !decimal(argv[5], (std::numeric_limits<long long>::max)(), expectedBirth)) ||
        (argc == 7 && (!decimal(argv[6], FrameMultipliers.back(), factor) || !IsFrameMultiplier(static_cast<unsigned>(factor))))) {
        diagnose("Invalid arguments; expected parentPid targetPid stopEventName [targetCreationFileTime [2|3|4|6]].");
        return 2;
    }
    Handle parent{OpenProcess(SYNCHRONIZE, FALSE, static_cast<DWORD>(parentId))};
    Handle target{OpenProcess(SYNCHRONIZE | (expectedBirth ? PROCESS_QUERY_LIMITED_INFORMATION : 0), FALSE, static_cast<DWORD>(targetId))};
    Handle stop{OpenEventW(SYNCHRONIZE, FALSE, argv[4])};
    if (!parent.value || !target.value || !stop.value) {
        diagnose("Cannot open parent process, target process or stop event.");
        return 3;
    }
    if (expectedBirth) {
        FILETIME birth{}, exit{}, kernel{}, user{};
        if (!GetProcessTimes(target.value, &birth, &exit, &kernel, &user) ||
            ((static_cast<unsigned long long>(birth.dwHighDateTime) << 32) | birth.dwLowDateTime) != expectedBirth) {
            diagnose("Target creation time does not match the requested process.");
            return 3;
        }
    }
    try { return run({static_cast<DWORD>(targetId), target.value}, parent.value, stop.value, static_cast<unsigned>(factor), createOutput); }
    catch (const std::exception& error) { diagnose(error.what()); return 4; }
}
