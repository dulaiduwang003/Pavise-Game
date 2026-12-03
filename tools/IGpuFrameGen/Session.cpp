#include "Session.h"
#include "Managed.h"
#include <d3d11_4.h>
#include <dxcore.h>
#include <dxgi1_2.h>
#include <dwmapi.h>
#include <algorithm>
#include <stdexcept>

using Microsoft::WRL::ComPtr;
using namespace std::chrono;

static FrameClock::duration Milliseconds(double value) {
    return duration_cast<FrameClock::duration>(duration<double, std::milli>(value));
}

FrameSchedule::FrameSchedule(unsigned factor) : factor_(factor) {
    if (!IsFrameMultiplier(factor)) throw std::invalid_argument("Frame multiplier must be 2, 3, 4 or 6.");
}

void FrameSchedule::SkipTo(unsigned step, FrameCounts& counts) {
    counts.droppedMidpoints += step - next_;
    next_ = step;
}

void FrameSchedule::Cancel(FrameCounts& counts) {
    if (next_) { SkipTo(factor_, counts); ++counts.droppedOriginals; }
    next_ = 0;
    due_ = FrameTime::max();
    originalPresented_ = false;
    budgetPending_ = fractionalPair_ = false;
    spare_ = budgetRefresh_ = {};
}

void FrameSchedule::Start(FrameTime now, double inputMs, bool hasPair, FrameCounts& counts) {
    const bool interpolate = hasPair && originalPresented_;
    start_ = due_ = now;
    slot_ = Milliseconds(std::max(0.1, inputMs / factor_));
    period_ = Milliseconds(inputMs);
    budgetPending_ = interpolate;
    fractionalPair_ = false;
    next_ = interpolate ? 1 : factor_;
    originalPresented_ = false;
    if (hasPair && !interpolate) counts.droppedMidpoints += factor_ - 1;
    expires_ = interpolate ? start_ + slot_ * (factor_ - 1) + slot_ * 9 / 10
                           : start_ + Milliseconds(inputMs > 0 ? inputMs * 0.85 : 15);
}

unsigned FrameSchedule::Due(FrameTime now, bool newerCapture, FrameClock::duration refresh, FrameCounts& counts) {
    if (!next_ || (!newerCapture && now < due_)) return 0;
    if (budgetPending_) {
        budgetPending_ = false;
        if (refresh != budgetRefresh_) spare_ = {};
        budgetRefresh_ = refresh;
        // 源帧率高于显示器刷新率一半时 每对帧最多多出一次刷新 未用的零头累积到够补一整帧为止
        if (refresh > FrameClock::duration{} && period_ < refresh * 2) {
            fractionalPair_ = true;
            spare_ = std::clamp(spare_ + period_ - refresh, FrameClock::duration{}, refresh * 2);
            if (period_ <= refresh || spare_ < refresh) SkipTo(factor_, counts);
            else SkipTo((factor_ + 1) / 2, counts);
        } else spare_ = {};
    }
    if (now >= expires_) {
        if (newerCapture) { Cancel(counts); return 0; }
        // 静止的源可能不再出帧 即使显示端在插帧窗口之后才可用 也要恢复最新原帧
        SkipTo(factor_, counts);
        return next_;
    }
    const FrameTime originalAt = start_ + slot_ * (factor_ - 1);
    const bool reserveOriginal = fractionalPair_ ? start_ + period_ < now + refresh
        : slot_ < refresh * 85 / 100 && originalAt <= now + refresh * 9 / 10;
    if (newerCapture || reserveOriginal)
        SkipTo(factor_, counts);
    while (next_ < factor_ && now >= PhaseEnd()) SkipTo(next_ + 1, counts);
    return next_;
}

void FrameSchedule::DropPhase(FrameCounts& counts) {
    ++counts.droppedMidpoints;
    due_ = PhaseEnd();
    ++next_;
    if (fractionalPair_) {
        SkipTo(factor_, counts);
        due_ = start_; // The rejected intermediate consumed no display slot.
    }
}

void FrameSchedule::Finish(FrameTime now, bool accepted, bool newerCapture, FrameCounts& counts) {
    if (accepted) {
        if (next_ < factor_) {
            ++counts.generated;
            ++counts.phases[next_ - 1];
            due_ = PhaseEnd();
            ++next_;
            if (fractionalPair_) {
                spare_ -= budgetRefresh_;
                SkipTo(factor_, counts);
            }
        } else {
            ++counts.originals;
            originalPresented_ = true;
            due_ = FrameTime::max();
            next_ = 0;
        }
    } else if (newerCapture) {
        Cancel(counts);
    } else if (now >= expires_) {
        SkipTo(factor_, counts);
        due_ = now + milliseconds(100);
    } else {
        due_ = std::min(next_ == factor_ ? expires_ : PhaseEnd(), now + milliseconds(2));
    }
}

Session::Session(HWND target, HWND output, const RECT* testOutput, const ManagedTarget* managed, unsigned factor)
    : target_(target), output_(output), managed_(managed), testing_(testOutput != nullptr), schedule_(factor) {
    if (testOutput) testOutput_ = *testOutput;
    GetWindowThreadProcessId(target, &targetPid_);
    if (managed_ && (targetPid_ != managed_->pid || managed_->Foreground() != target_)) throw ManagedWindowChanged();
    ComPtr<IDXGIFactory1> dxgi;
    ComPtr<IDXCoreAdapterFactory> core;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&dxgi))) ||
        FAILED(DXCoreCreateAdapterFactory(IID_PPV_ARGS(&core))))
        throw std::runtime_error("Windows DXCore adapter discovery is unavailable.");
    for (UINT index = 0;; ++index) {
        ComPtr<IDXGIAdapter1> adapter;
        if (FAILED(dxgi->EnumAdapters1(index, &adapter))) break;
        DXGI_ADAPTER_DESC1 desc{};
        ComPtr<IDXCoreAdapter> properties;
        bool integrated = false, hardware = false;
        if (FAILED(adapter->GetDesc1(&desc)) || (desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) ||
            FAILED(core->GetAdapterByLuid(desc.AdapterLuid, IID_PPV_ARGS(&properties))) ||
            FAILED(properties->GetProperty(DXCoreAdapterProperty::IsIntegrated, &integrated)) ||
            FAILED(properties->GetProperty(DXCoreAdapterProperty::IsHardware, &hardware)) ||
            !hardware || !integrated) continue;
        D3D_FEATURE_LEVEL level = D3D_FEATURE_LEVEL_11_0;
        if (FAILED(D3D11CreateDevice(adapter.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT, &level, 1, D3D11_SDK_VERSION,
            &device_, nullptr, &context_))) continue;
        adapterName_ = desc.Description;
        break;
    }
    if (!device_) throw std::runtime_error("No active integrated GPU with Direct3D feature level 11.0 was found.");
    ComPtr<ID3D11Multithread> threads;
    if (SUCCEEDED(context_.As(&threads))) threads->SetMultithreadProtected(TRUE);
    interpolator_ = std::make_unique<Interpolator>(device_.Get(), context_.Get());
    UpdateVisibility();
    display_ = std::make_unique<Display>(output_, device_.Get(), context_.Get());
}

Session::~Session() { ShowWindow(output_, SW_HIDE); }

bool Session::UpdateVisibility() {
    DWORD pid = 0;
    if (!GetWindowThreadProcessId(target_, &pid) || pid != targetPid_ || (capture_ && capture_->Closed()))
        return false;
    RECT bounds{};
    if (testing_) bounds = testOutput_;
    else if (FAILED(DwmGetWindowAttribute(target_, DWMWA_EXTENDED_FRAME_BOUNDS, &bounds, sizeof(bounds))))
        GetWindowRect(target_, &bounds);
    const bool active = (testing_ || GetAncestor(GetForegroundWindow(), GA_ROOT) == target_) &&
        IsWindowVisible(target_) && !IsIconic(target_) && !IsRectEmpty(&bounds);
    if (!active) {
        Pause();
        return true;
    }
    // 直通期间游戏仍在前台 保持原画 不重建捕获
    if (bypassed_) return true;
    const bool moved = !visible_ || !EqualRect(&bounds, &previousBounds_);
    if (moved) {
        if (visible_ && (bounds.right - bounds.left != previousBounds_.right - previousBounds_.left ||
                         bounds.bottom - bounds.top != previousBounds_.bottom - previousBounds_.top)) {
            schedule_.Cancel(counts_);
            interpolator_->DiscardHistory();
            lastTimestamp_ = 0;
            periodMs_ = 0;
        }
        SetWindowPos(output_, HWND_TOPMOST, bounds.left, bounds.top, bounds.right - bounds.left,
            bounds.bottom - bounds.top, SWP_NOACTIVATE);
        previousBounds_ = bounds;
    }
    auto now = FrameClock::now();
    if (moved || now >= nextModeCheck_) {
        const auto monitor = MonitorFromRect(&bounds, MONITOR_DEFAULTTONEAREST);
        if (monitor != monitor_ || now >= nextModeCheck_) {
            monitor_ = monitor;
            nextModeCheck_ = now + seconds(5);
            MONITORINFOEXW info{};
            info.cbSize = sizeof(info);
            DEVMODEW mode{};
            mode.dmSize = sizeof(mode);
            const unsigned hz = GetMonitorInfoW(monitor_, &info) && EnumDisplaySettingsW(info.szDevice, ENUM_CURRENT_SETTINGS, &mode) &&
                                mode.dmDisplayFrequency > 1 ? mode.dmDisplayFrequency : 0;
            if (hz != refreshHz_) {
                refreshHz_ = hz;
                refresh_ = hz ? Milliseconds(1000.0 / hz) : FrameClock::duration{};
                if (capture_) capture_->SetDisplayRefresh(hz);
            }
        }
    }
    if (!visible_) {
        capture_ = std::make_unique<WindowCapture>(target_, device_.Get(), managed_, refreshHz_);
        visible_ = true;
        protectionStart_ = counts_;
    }
    return true;
}

void Session::Pause() {
    // 切走游戏后解除直通 下次回到前台重新尝试补帧
    bypassed_ = false;
    if (!visible_) return;
    ShowWindow(output_, SW_HIDE);
    capture_.reset();
    interpolator_->Reset();
    schedule_.Cancel(counts_);
    lastTimestamp_ = 0;
    periodMs_ = 0;
    visible_ = false;
}

HANDLE Session::ReadyEvent() const { return capture_ ? capture_->ReadyEvent() : nullptr; }
FrameTime Session::Deadline() const { return schedule_.Deadline(); }

COLORREF Session::ReadTestMarker() const {
    if (!testing_ || !interpolator_->Latest()) return CLR_INVALID;
    ComPtr<ID3D11Resource> source;
    interpolator_->Latest()->GetResource(&source);
    D3D11_TEXTURE2D_DESC desc{};
    desc.Width = desc.Height = desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
    desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
    desc.Usage = D3D11_USAGE_STAGING;
    desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    ComPtr<ID3D11Texture2D> pixel;
    if (FAILED(device_->CreateTexture2D(&desc, nullptr, &pixel))) return CLR_INVALID;
    const UINT x = previousSize_.cx / 4, y = previousSize_.cy / 4;
    D3D11_BOX area{x, y, 0, x + 1, y + 1, 1};
    context_->CopySubresourceRegion(pixel.Get(), 0, 0, 0, 0, source.Get(), 0, &area);
    D3D11_MAPPED_SUBRESOURCE mapped{};
    if (FAILED(context_->Map(pixel.Get(), 0, D3D11_MAP_READ, 0, &mapped))) return CLR_INVALID;
    const BYTE* bgra = static_cast<const BYTE*>(mapped.pData);
    const COLORREF color = RGB(bgra[2], bgra[1], bgra[0]);
    context_->Unmap(pixel.Get(), 0);
    return color;
}

void Session::PresentDue(bool newerCapture) {
    const auto now = FrameClock::now();
    const unsigned step = schedule_.Due(now, newerCapture, refresh_, counts_);
    if (!step) return;
    if (!display_->CanPresent()) {
        schedule_.Finish(now, false, newerCapture, counts_);
        return;
    }
    const bool generated = step < schedule_.Factor();
    auto view = generated ? interpolator_->Intermediate(step, schedule_.Factor()) : interpolator_->Latest();
    if (generated && FrameClock::now() >= schedule_.PhaseEnd()) {
        schedule_.DropPhase(counts_);
        return;
    }
    const bool accepted = display_->Present(view, generated);
    if (!accepted && generated) schedule_.DropPhase(counts_);
    else schedule_.Finish(FrameClock::now(), accepted, newerCapture, counts_);
}

void Session::Process(bool captureReady) {
    if (!capture_) return;
    ComPtr<ID3D11Texture2D> texture;
    SIZE size{};
    int64_t timestamp{};
    if (!captureReady || !capture_->Next(texture, size, timestamp) || (lastTimestamp_ && timestamp <= lastTimestamp_)) {
        PresentDue(false);
        return;
    }
    ++counts_.captures;
    const double interval = static_cast<double>(timestamp - lastTimestamp_) / 10000.0;
    const bool continuous = lastTimestamp_ && interval > 0 && interval < 125 &&
        size.cx == previousSize_.cx && size.cy == previousSize_.cy;
    if (!continuous) {
        schedule_.Cancel(counts_);
        interpolator_->DiscardHistory();
        periodMs_ = 0;
    } else {
        // Push 替换输入视图前先结算这一对
        PresentDue(true);
        periodMs_ = periodMs_ == 0 ? interval : periodMs_ * .75 + interval * .25;
    }
    lastTimestamp_ = timestamp;
    previousSize_ = size;
    interpolator_->Push(texture.Get(), size.cx, size.cy);
    if (!IsWindowVisible(output_))
        SetWindowPos(output_, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    schedule_.Start(FrameClock::now(), periodMs_, interpolator_->HasPair(), counts_);
    PresentDue(false);
    CheckProtection();
}

// 每 120 张捕获核对一次 原帧被跳过达到 15% 说明补帧拖慢了画面 转为直通
void Session::CheckProtection() {
    constexpr unsigned long long window = 120;
    if (counts_.captures - protectionStart_.captures < window) return;
    const auto originals = counts_.originals - protectionStart_.originals;
    const auto dropped = counts_.droppedOriginals - protectionStart_.droppedOriginals;
    protectionStart_ = counts_;
    if (dropped && dropped * 100 >= (originals + dropped) * 15) Bypass();
}

// 计数在这里结清 捕获和覆盖层一并释放 游戏画面直接显示
void Session::Bypass() {
    ShowWindow(output_, SW_HIDE);
    capture_.reset();
    interpolator_->Reset();
    schedule_.Cancel(counts_);
    lastTimestamp_ = 0;
    periodMs_ = 0;
    visible_ = false;
    bypassed_ = true;
}
