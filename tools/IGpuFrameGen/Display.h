#pragma once

#include <d3d11.h>
#include <dcomp.h>
#include <dxgi1_3.h>
#include <wrl/client.h>

class Display {
public:
    Display(HWND window, ID3D11Device* device, ID3D11DeviceContext* context);
    ~Display();

    Display(const Display&) = delete;
    Display& operator=(const Display&) = delete;

    // 队列压力和遮挡会丢帧 设备故障报告给调用方
    bool CanPresent();
    bool Present(ID3D11ShaderResourceView* source, bool generated);

private:
    void CreateRenderTarget();

    HWND window_;
    Microsoft::WRL::ComPtr<ID3D11Device> device_;
    Microsoft::WRL::ComPtr<ID3D11DeviceContext> context_;
    Microsoft::WRL::ComPtr<IDXGISwapChain2> chain_;
    Microsoft::WRL::ComPtr<IDCompositionDevice> composition_;
    Microsoft::WRL::ComPtr<IDCompositionTarget> target_;
    Microsoft::WRL::ComPtr<IDCompositionVisual> visual_;
    Microsoft::WRL::ComPtr<ID3D11RenderTargetView> renderTarget_;
    Microsoft::WRL::ComPtr<ID3D11VertexShader> vertexShader_;
    Microsoft::WRL::ComPtr<ID3D11PixelShader> pixelShader_;
    Microsoft::WRL::ComPtr<ID3D11SamplerState> sampler_;
    Microsoft::WRL::ComPtr<ID3D11Query> rejectedDraw_;
    HANDLE frameReady_ = nullptr;
    UINT width_ = 0;
    UINT height_ = 0;
    bool frameSlotAvailable_ = false;
    bool rejectedDrawInFlight_ = false;
    ULONGLONG nextOcclusionCheck_ = 0;
};
