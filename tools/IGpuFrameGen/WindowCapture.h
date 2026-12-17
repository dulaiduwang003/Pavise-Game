#pragma once

#include <windows.h>
#include <d3d11.h>
#include <wrl/client.h>
#include <cstdint>
#include <memory>

struct ManagedTarget;

class WindowCapture {
public:
    WindowCapture(HWND window, ID3D11Device* device, const ManagedTarget* managed, unsigned displayHz);
    ~WindowCapture();

    // 在已初始化 WinRT 的所属线程轮询 返回的表面一直借出 直到下次调用 Next 或本捕获销毁
    bool Next(Microsoft::WRL::ComPtr<ID3D11Texture2D>& texture, SIZE& content, int64_t& timestamp100ns, bool timingOnly);
    bool Closed() const;
    void SetDisplayRefresh(unsigned displayHz);
    // 借用的自动复位事件 Next 返回最多两帧排队中最新的一帧
    HANDLE ReadyEvent() const noexcept;

    WindowCapture(WindowCapture const&) = delete;
    WindowCapture& operator=(WindowCapture const&) = delete;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
