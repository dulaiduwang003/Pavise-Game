#include "WindowCapture.h"
#include "Managed.h"

#include <dxgi.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <winrt/Windows.Security.Authorization.AppCapabilityAccess.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <atomic>
#include <algorithm>
#include <cstdio>
#include <stdexcept>
#include <string>
#include <system_error>
#include <utility>

using Microsoft::WRL::ComPtr;
using winrt::Windows::Graphics::Capture::Direct3D11CaptureFrame;
using winrt::Windows::Graphics::Capture::Direct3D11CaptureFramePool;
using winrt::Windows::Graphics::Capture::GraphicsCaptureItem;
using winrt::Windows::Graphics::Capture::GraphicsCaptureSession;
using winrt::Windows::Graphics::DirectX::Direct3D11::IDirect3DDevice;
using winrt::Windows::Graphics::DirectX::DirectXPixelFormat;
using winrt::Windows::Graphics::SizeInt32;

namespace {
constexpr auto format = DirectXPixelFormat::B8G8R8A8UIntNormalized;
constexpr int bufferCount = 2;

struct CaptureSignals {
    winrt::handle ready{CreateEventW(nullptr, FALSE, FALSE, nullptr)};
    std::atomic_bool closed{false};

    CaptureSignals() {
        if (!ready) throw std::system_error(static_cast<int>(GetLastError()), std::system_category(), "Create capture event");
    }
    void close() noexcept {
        closed.store(true);
        SetEvent(ready.get());
    }
};

std::runtime_error captureError(char const* operation, winrt::hresult_error const& error) {
    char code[11]{};
    std::snprintf(code, sizeof(code), "0x%08X", static_cast<unsigned>(error.code().value));
    return std::runtime_error(std::string(operation) + " (" + code + ") " + winrt::to_string(error.message()));
}

// 无边框截取要先向系统申请一次 未打包的桌面程序会直接获准 旧系统没有这个接口时保留系统边框
bool borderlessAllowed() noexcept {
    static const bool allowed = [] {
        try {
            using winrt::Windows::Graphics::Capture::GraphicsCaptureAccess;
            using winrt::Windows::Graphics::Capture::GraphicsCaptureAccessKind;
            using winrt::Windows::Security::Authorization::AppCapabilityAccess::AppCapabilityAccessStatus;
            return GraphicsCaptureAccess::RequestAccessAsync(GraphicsCaptureAccessKind::Borderless).get()
                == AppCapabilityAccessStatus::Allowed;
        } catch (...) { return false; }
    }();
    return allowed;
}

template<class T>
void closeOnShutdown(T& object) noexcept {
    if (object) {
        try { object.Close(); } catch (...) {}
        object = nullptr;
    }
}
}

struct WindowCapture::Impl {
    std::shared_ptr<CaptureSignals> signals = std::make_shared<CaptureSignals>();
    IDirect3DDevice device{nullptr};
    GraphicsCaptureItem item{nullptr};
    GraphicsCaptureItem::Closed_revoker closedEvent;
    Direct3D11CaptureFramePool pool{nullptr};
    Direct3D11CaptureFramePool::FrameArrived_revoker frameEvent;
    GraphicsCaptureSession session{nullptr};
    winrt::Windows::Graphics::Capture::IGraphicsCaptureSession5 intervalSettings{nullptr};
    int64_t defaultInterval = 0;
    Direct3D11CaptureFrame heldFrame{nullptr};
    SizeInt32 poolSize{};

    void setDisplayRefresh(unsigned hz) {
        if (!intervalSettings || defaultInterval <= 0) return;
        // 留一点余量 避免显示时间戳的小抖动跳过一次刷新
        const int64_t ticks = hz > 60 ? std::min<int64_t>(defaultInterval, 9000000 / hz) : defaultInterval;
        try { intervalSettings.MinUpdateInterval(winrt::Windows::Foundation::TimeSpan{ticks}); }
        catch (winrt::hresult_error const&) { /* Optional on older Windows/driver combinations. */ }
    }

    void start(HWND window, ID3D11Device* captureDevice, const ManagedTarget* managed, unsigned displayHz) {
        if (!window || !captureDevice) throw std::invalid_argument("Window capture requires an HWND and a D3D11 device.");
        if (!GraphicsCaptureSession::IsSupported()) throw std::runtime_error("Windows Graphics Capture is unavailable.");

        ComPtr<IDXGIDevice> dxgi;
        winrt::check_hresult(captureDevice->QueryInterface(IID_PPV_ARGS(dxgi.GetAddressOf())));
        winrt::com_ptr<IInspectable> inspectable;
        winrt::check_hresult(CreateDirect3D11DeviceFromDXGIDevice(dxgi.Get(), inspectable.put()));
        device = inspectable.as<IDirect3DDevice>();

        auto factory = winrt::get_activation_factory<GraphicsCaptureItem, IGraphicsCaptureItemInterop>();
        if (managed && managed->Foreground() != window) throw ManagedWindowChanged();
        winrt::check_hresult(factory->CreateForWindow(window, winrt::guid_of<GraphicsCaptureItem>(), winrt::put_abi(item)));
        // 所有者销毁时最后一次回调可能还在执行
        closedEvent = item.Closed(winrt::auto_revoke, [state = signals](auto const&, auto const&) noexcept {
            state->close();
        });
        poolSize = item.Size();
        if (poolSize.Width < 1 || poolSize.Height < 1) poolSize = {1, 1};
        pool = Direct3D11CaptureFramePool::CreateFreeThreaded(device, format, bufferCount, poolSize);
        frameEvent = pool.FrameArrived(winrt::auto_revoke, [state = signals](auto const&, auto const&) noexcept {
            SetEvent(state->ready.get());
        });
        session = pool.CreateCaptureSession(item);
        intervalSettings = session.try_as<winrt::Windows::Graphics::Capture::IGraphicsCaptureSession5>();
        if (intervalSettings) {
            try { defaultInterval = intervalSettings.MinUpdateInterval().count(); }
            catch (winrt::hresult_error const&) { intervalSettings = nullptr; }
            if (displayHz > 60) setDisplayRefresh(displayHz);
        }
        if (auto options = session.try_as<winrt::Windows::Graphics::Capture::IGraphicsCaptureSession2>()) {
            try { options.IsCursorCaptureEnabled(false); } catch (winrt::hresult_error const&) {}
        }
        // 去掉系统画在游戏窗口外的黄色截取边框
        if (auto options = session.try_as<winrt::Windows::Graphics::Capture::IGraphicsCaptureSession3>(); options && borderlessAllowed()) {
            try { options.IsBorderRequired(false); } catch (winrt::hresult_error const&) {}
        }
        if (managed && managed->Foreground() != window) throw ManagedWindowChanged();
        session.StartCapture();
    }

    bool next(ComPtr<ID3D11Texture2D>& texture, SIZE& content, int64_t& timestamp100ns, bool timingOnly) {
        if (heldFrame) {
            heldFrame.Close();
            heldFrame = nullptr;
        }
        if (signals->closed.load()) return false;
        auto frame = pool.TryGetNextFrame();
        if (!frame) return false;
        // 一个自动复位信号可能同时代表两帧池的两个槽位
        if (auto newer = pool.TryGetNextFrame()) {
            frame.Close();
            frame = std::move(newer);
        }
        const auto size = frame.ContentSize();
        if (size.Width < 1 || size.Height < 1) {
            frame.Close();
            return false;
        }
        if (size.Width != poolSize.Width || size.Height != poolSize.Height) {
            frame.Close();
            pool.Recreate(device, format, bufferCount, size);
            poolSize = size;
            return false;
        }

        content = {size.Width, size.Height};
        timestamp100ns = frame.SystemRelativeTime().count();
        if (timingOnly) {
            // 不获取 D3D 表面，立即归还帧池槽位。
            frame.Close();
            return true;
        }
        auto surface = frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
        winrt::check_hresult(surface->GetInterface(IID_PPV_ARGS(texture.GetAddressOf())));
        heldFrame = std::move(frame);
        return true;
    }

    ~Impl() {
        closedEvent.revoke();
        frameEvent.revoke();
        closeOnShutdown(heldFrame);
        closeOnShutdown(session);
        closeOnShutdown(pool);
    }
};

WindowCapture::WindowCapture(HWND window, ID3D11Device* device, const ManagedTarget* managed, unsigned displayHz) : impl_(std::make_unique<Impl>()) {
    try { impl_->start(window, device, managed, displayHz); }
    catch (winrt::hresult_error const& error) { throw captureError("Starting window capture failed", error); }
}

WindowCapture::~WindowCapture() = default;

void WindowCapture::SetDisplayRefresh(unsigned displayHz) { impl_->setDisplayRefresh(displayHz); }

bool WindowCapture::Next(ComPtr<ID3D11Texture2D>& texture, SIZE& content, int64_t& timestamp100ns, bool timingOnly) {
    texture.Reset();
    content = {};
    timestamp100ns = 0;
    try {
        return impl_->next(texture, content, timestamp100ns, timingOnly);
    } catch (winrt::hresult_error const& error) {
        if (Closed() || error.code() == RO_E_CLOSED) {
            impl_->signals->close();
            return false;
        }
        throw captureError("Reading a captured frame failed", error);
    }
}

bool WindowCapture::Closed() const {
    return impl_->signals->closed.load();
}

HANDLE WindowCapture::ReadyEvent() const noexcept {
    return impl_->signals->ready.get();
}
