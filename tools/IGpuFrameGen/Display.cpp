#include "Display.h"
#include <d3dcompiler.h>
#include <sstream>
#include <stdexcept>

using Microsoft::WRL::ComPtr;

namespace {
constexpr UINT chainFlags = DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
constexpr char shader[] = R"(
struct Vertex { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
Vertex VS(uint id : SV_VertexID) {
    Vertex v;
    v.uv = float2((id << 1) & 2, id & 2);
    v.position = float4(v.uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return v;
}
Texture2D<float4> image : register(t0);
SamplerState linearClamp : register(s0);
float4 PS(Vertex v) : SV_TARGET { return float4(image.Sample(linearClamp, v.uv).rgb, 1); }
)";

void Check(HRESULT result, const char* operation, ID3D11Device* device = nullptr) {
    if (SUCCEEDED(result)) return;
    std::ostringstream message;
    message << operation << " failed, HRESULT=0x" << std::hex << static_cast<UINT>(result);
    if (device && (result == DXGI_ERROR_DEVICE_REMOVED || result == DXGI_ERROR_DEVICE_RESET))
        message << ", device reason=0x" << static_cast<UINT>(device->GetDeviceRemovedReason());
    throw std::runtime_error(message.str());
}

ComPtr<ID3DBlob> Compile(const char* entry, const char* profile) {
    ComPtr<ID3DBlob> bytecode, errors;
    const HRESULT hr = D3DCompile(shader, sizeof(shader) - 1, "Display", nullptr, nullptr, entry,
                                  profile, D3DCOMPILE_ENABLE_STRICTNESS, 0, &bytecode, &errors);
    if (FAILED(hr) && errors)
        throw std::runtime_error(static_cast<const char*>(errors->GetBufferPointer()));
    Check(hr, "D3DCompile");
    return bytecode;
}
}

Display::Display(HWND window, ID3D11Device* device, ID3D11DeviceContext* context)
    : window_(window), device_(device), context_(context) {
    DWORD owner = 0;
    GetWindowThreadProcessId(window, &owner);
    if (!window || owner != GetCurrentProcessId() || !device || !context ||
        context->GetType() != D3D11_DEVICE_CONTEXT_IMMEDIATE)
        throw std::invalid_argument("Display requires its own output window and an immediate device context");

    ComPtr<IDXGIDevice> dxgiDevice;
    ComPtr<IDXGIAdapter> adapter;
    ComPtr<IDXGIFactory2> factory;
    Check(device_.As(&dxgiDevice), "Query DXGI device");
    Check(dxgiDevice->GetAdapter(&adapter), "GetAdapter");
    Check(adapter->GetParent(IID_PPV_ARGS(&factory)), "Get DXGI factory");
    RECT bounds{};
    if (!GetClientRect(window, &bounds)) throw std::runtime_error("Cannot read output window size");
    width_ = bounds.right > 0 ? static_cast<UINT>(bounds.right) : 1;
    height_ = bounds.bottom > 0 ? static_cast<UINT>(bounds.bottom) : 1;

    DXGI_SWAP_CHAIN_DESC1 desc{};
    desc.Width = width_;
    desc.Height = height_;
    desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
    desc.SampleDesc.Count = 1;
    desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    desc.BufferCount = 2;
    desc.Scaling = DXGI_SCALING_STRETCH;
    desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
    desc.AlphaMode = DXGI_ALPHA_MODE_PREMULTIPLIED;
    desc.Flags = chainFlags;
    ComPtr<IDXGISwapChain1> chain;
    Check(factory->CreateSwapChainForComposition(device, &desc, nullptr, &chain),
          "CreateSwapChainForComposition", device);
    Check(chain.As(&chain_), "Query DXGI swap chain");
    Check(chain_->SetMaximumFrameLatency(1), "SetMaximumFrameLatency");
    CreateRenderTarget();

    const auto vs = Compile("VS", "vs_4_0");
    const auto ps = Compile("PS", "ps_4_0");
    Check(device->CreateVertexShader(vs->GetBufferPointer(), vs->GetBufferSize(), nullptr,
                                     &vertexShader_), "Create display vertex shader", device);
    Check(device->CreatePixelShader(ps->GetBufferPointer(), ps->GetBufferSize(), nullptr,
                                    &pixelShader_), "Create display pixel shader", device);
    D3D11_SAMPLER_DESC sd{};
    sd.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
    sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
    sd.MaxAnisotropy = 1;
    sd.ComparisonFunc = D3D11_COMPARISON_NEVER;
    sd.MaxLOD = D3D11_FLOAT32_MAX;
    Check(device->CreateSamplerState(&sd, &sampler_), "Create display sampler", device);
    D3D11_QUERY_DESC query{D3D11_QUERY_EVENT, 0};
    Check(device->CreateQuery(&query, &rejectedDraw_), "Create rejected draw event", device);

    Check(DCompositionCreateDevice(dxgiDevice.Get(), IID_PPV_ARGS(&composition_)),
          "DCompositionCreateDevice", device);
    Check(composition_->CreateTargetForHwnd(window, TRUE, &target_), "CreateTargetForHwnd");
    Check(composition_->CreateVisual(&visual_), "Create display visual");
    Check(visual_->SetContent(chain_.Get()), "Set visual content");
    Check(target_->SetRoot(visual_.Get()), "Set display visual root");
    Check(composition_->Commit(), "Commit display visual", device);
    frameReady_ = chain_->GetFrameLatencyWaitableObject();
    if (!frameReady_) throw std::runtime_error("Cannot obtain swap chain frame latency handle");
}

Display::~Display() {
    if (frameReady_) CloseHandle(frameReady_);
}

void Display::CreateRenderTarget() {
    ComPtr<ID3D11Texture2D> buffer;
    Check(chain_->GetBuffer(0, IID_PPV_ARGS(&buffer)), "Get output buffer", device_.Get());
    Check(device_->CreateRenderTargetView(buffer.Get(), nullptr, &renderTarget_),
          "Create output render target", device_.Get());
}

bool Display::CanPresent() {
    if (rejectedDrawInFlight_) {
        const HRESULT finished = context_->GetData(rejectedDraw_.Get(), nullptr, 0,
                                                   D3D11_ASYNC_GETDATA_DONOTFLUSH);
        if (finished == S_FALSE) return false;
        Check(finished, "Poll rejected draw", device_.Get());
        rejectedDrawInFlight_ = false;
    }
    if (nextOcclusionCheck_) {
        const ULONGLONG now = GetTickCount64();
        if (now < nextOcclusionCheck_) return false;
        const HRESULT probe = chain_->Present(0, DXGI_PRESENT_TEST);
        if (probe == DXGI_STATUS_OCCLUDED) {
            nextOcclusionCheck_ = now + 100;
            return false;
        }
        Check(probe, "Probe output visibility", device_.Get());
        nextOcclusionCheck_ = 0;
    }
    if (!frameSlotAvailable_) {
        const DWORD ready = WaitForSingleObject(frameReady_, 0);
        if (ready == WAIT_TIMEOUT) {
            Check(device_->GetDeviceRemovedReason(), "Wait for display frame");
            return false;
        }
        if (ready != WAIT_OBJECT_0) throw std::runtime_error("Cannot poll display frame latency handle");
        frameSlotAvailable_ = true;
    }
    return true;
}

bool Display::Present(ID3D11ShaderResourceView* source, bool /*generated*/) {
    RECT bounds{};
    if (!source || !IsWindowVisible(window_) || IsIconic(window_) || !GetClientRect(window_, &bounds) ||
        bounds.right <= 0 || bounds.bottom <= 0 || !CanPresent()) return false;
    const UINT width = static_cast<UINT>(bounds.right);
    const UINT height = static_cast<UINT>(bounds.bottom);
    if (width != width_ || height != height_) {
        renderTarget_.Reset();
        Check(chain_->ResizeBuffers(0, width, height, DXGI_FORMAT_UNKNOWN, chainFlags),
              "ResizeBuffers", device_.Get());
        CreateRenderTarget();
        width_ = width;
        height_ = height;
    }

    D3D11_VIEWPORT viewport{0, 0, static_cast<float>(width), static_cast<float>(height), 0, 1};
    context_->RSSetViewports(1, &viewport);
    context_->RSSetState(nullptr);
    context_->OMSetBlendState(nullptr, nullptr, 0xffffffff);
    context_->OMSetDepthStencilState(nullptr, 0);
    context_->OMSetRenderTargets(1, renderTarget_.GetAddressOf(), nullptr);
    context_->IASetInputLayout(nullptr);
    context_->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    context_->VSSetShader(vertexShader_.Get(), nullptr, 0);
    context_->GSSetShader(nullptr, nullptr, 0);
    context_->HSSetShader(nullptr, nullptr, 0);
    context_->DSSetShader(nullptr, nullptr, 0);
    context_->PSSetShader(pixelShader_.Get(), nullptr, 0);
    context_->PSSetSamplers(0, 1, sampler_.GetAddressOf());
    context_->PSSetShaderResources(0, 1, &source);
    context_->Draw(3, 0);

    ID3D11ShaderResourceView* noSource = nullptr;
    ID3D11SamplerState* noSampler = nullptr;
    context_->PSSetShaderResources(0, 1, &noSource);
    context_->PSSetSamplers(0, 1, &noSampler);
    context_->VSSetShader(nullptr, nullptr, 0);
    context_->PSSetShader(nullptr, nullptr, 0);
    context_->OMSetRenderTargets(0, nullptr, nullptr);
    const HRESULT hr = chain_->Present(1, DXGI_PRESENT_DO_NOT_WAIT);
    if (hr == DXGI_ERROR_WAS_STILL_DRAWING || hr == DXGI_STATUS_OCCLUDED) {
        // 被拒的 Present 可能已排队 Draw 先撤掉再画替换帧
        context_->End(rejectedDraw_.Get());
        context_->Flush();
        rejectedDrawInFlight_ = true;
        if (hr == DXGI_STATUS_OCCLUDED) nextOcclusionCheck_ = GetTickCount64() + 100;
        return false;
    }
    Check(hr, "Present display frame", device_.Get());
    frameSlotAvailable_ = false;
    return hr == S_OK;
}
