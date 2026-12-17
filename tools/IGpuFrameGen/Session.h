#pragma once

#include "Display.h"
#include "Interpolator.h"
#include "WindowCapture.h"
#include <array>
#include <chrono>
#include <memory>
#include <string>

using FrameClock = std::chrono::steady_clock;
using FrameTime = FrameClock::time_point;

inline constexpr std::array<unsigned, 4> FrameMultipliers{2, 3, 4, 6};

inline constexpr bool IsFrameMultiplier(unsigned value) {
    for (unsigned factor : FrameMultipliers) if (factor == value) return true;
    return false;
}

struct FrameCounts {
    unsigned long long captures{}, originals{}, generated{}, droppedOriginals{}, droppedMidpoints{};
    std::array<unsigned long long, 5> phases{};
};

// 捕获节奏接近屏幕刷新率时只检查时间戳，让游戏直接显示。
class FrameHeadroom {
public:
    void Observe(double intervalMs, unsigned displayHz, bool missedOriginal);
    bool TimingOnly() const { return timingOnly_; }
private:
    bool timingOnly_ = false;
    unsigned intervals_ = 0, misses_ = 0, spareWindows_ = 0;
    double elapsedMs_ = 0, resumeAt_ = 0.85;
};

// 一对捕获帧独占序列 直到它的原帧呈现或被丢弃
class FrameSchedule {
public:
    explicit FrameSchedule(unsigned factor);
    void Start(FrameTime now, double inputMs, bool hasPair, FrameCounts& counts);
    unsigned Due(FrameTime now, bool newerCapture, FrameClock::duration refresh, FrameCounts& counts);
    void Finish(FrameTime now, bool accepted, bool newerCapture, FrameCounts& counts);
    void DropPhase(FrameCounts& counts);
    void Cancel(FrameCounts& counts);
    FrameTime Deadline() const { return due_; }
    FrameTime PhaseEnd() const { return start_ + slot_ * next_; }
    unsigned Factor() const { return factor_; }

private:
    void SkipTo(unsigned step, FrameCounts& counts);
    unsigned factor_, next_ = 0;
    bool originalPresented_ = false;
    bool budgetPending_ = false, fractionalPair_ = false;
    FrameTime start_{}, expires_{}, due_ = FrameTime::max();
    FrameClock::duration slot_{}, period_{}, spare_{}, budgetRefresh_{};
};

class Session {
public:
    Session(HWND target, HWND output, const RECT* testOutput = nullptr, const ManagedTarget* managed = nullptr, unsigned factor = 2);
    ~Session();
    bool UpdateVisibility();
    void Pause();
    void Process(bool captureReady);
    HANDLE ReadyEvent() const;
    FrameTime Deadline() const;
    const FrameCounts& Counts() const { return counts_; }
    const std::wstring& AdapterName() const { return adapterName_; }
    bool Visible() const { return visible_; }
    // 补帧跟不上原帧时转为直通 显示游戏原画 切走游戏后的 Pause 解除 回到前台重新尝试
    bool Bypassed() const { return bypassed_; }
    COLORREF ReadTestMarker() const;
    SIZE CaptureSize() const { return previousSize_; }

private:
    void PresentDue(bool newerCapture);
    void CheckProtection();
    void Bypass();
    HWND target_, output_;
    DWORD targetPid_ = 0;
    const ManagedTarget* managed_;
    bool testing_, visible_ = false, bypassed_ = false;
    FrameCounts protectionStart_{};
    RECT testOutput_{}, previousBounds_{};
    SIZE previousSize_{};
    int64_t lastTimestamp_ = 0;
    double periodMs_ = 0;
    FrameHeadroom headroom_;
    FrameSchedule schedule_;
    HMONITOR monitor_{};
    FrameTime nextModeCheck_{};
    FrameClock::duration refresh_{};
    unsigned refreshHz_ = 0;
    FrameCounts counts_;
    std::wstring adapterName_;
    Microsoft::WRL::ComPtr<ID3D11Device> device_;
    Microsoft::WRL::ComPtr<ID3D11DeviceContext> context_;
    std::unique_ptr<Display> display_;
    std::unique_ptr<Interpolator> interpolator_;
    std::unique_ptr<WindowCapture> capture_;
};
