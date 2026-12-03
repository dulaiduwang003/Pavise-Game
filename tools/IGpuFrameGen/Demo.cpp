#include "Demo.h"

#include <d3d11.h>
#include <dxcore.h>
#include <dxgi1_3.h>
#include <wrl/client.h>
#include <algorithm>
#include <cstdint>
#include <sstream>
#include <stdexcept>
#include <string>
#include <system_error>
#include <utility>
#include <vector>

using Microsoft::WRL::ComPtr;

namespace {
constexpr UINT referenceWidth = 640;
constexpr UINT referenceHeight = 360;
constexpr UINT referenceSpriteWidth = 96;
constexpr UINT referenceSpriteHeight = 60;
constexpr auto format = DXGI_FORMAT_B8G8R8A8_UNORM;
constexpr wchar_t className[] = L"PaviseFrameGenDemoWindow";

void check(HRESULT result, const char* operation) {
    if (SUCCEEDED(result)) return;
    std::ostringstream message;
    message << operation << " failed (0x" << std::hex << static_cast<unsigned>(result) << ')';
    throw std::runtime_error(message.str());
}

bool isDiscrete(IDXCoreAdapterFactory* factory, const DXGI_ADAPTER_DESC1& desc) {
    if (!factory || (desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE)) return false;
    ComPtr<IDXCoreAdapter> core;
    if (FAILED(factory->GetAdapterByLuid(desc.AdapterLuid, core.GetAddressOf()))) return false;
    bool hardware = false, integrated = false;
    return SUCCEEDED(core->GetProperty(DXCoreAdapterProperty::IsHardware, &hardware)) && hardware &&
           SUCCEEDED(core->GetProperty(DXCoreAdapterProperty::IsIntegrated, &integrated)) && !integrated;
}

ComPtr<ID3D11Texture2D> createTile(ID3D11Device* device, UINT w, UINT h, const std::vector<uint32_t>& pixels) {
    D3D11_TEXTURE2D_DESC desc{};
    desc.Width = w;
    desc.Height = h;
    desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
    desc.Format = format;
    desc.Usage = D3D11_USAGE_IMMUTABLE;
    desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
    D3D11_SUBRESOURCE_DATA data{pixels.data(), w * sizeof(uint32_t), 0};
    ComPtr<ID3D11Texture2D> texture;
    check(device->CreateTexture2D(&desc, &data, texture.GetAddressOf()), "Create demo tile");
    return texture;
}
}

struct Demo::Impl {
    const UINT width;
    const UINT height;
    HWND window = nullptr;
    std::wstring adapterName;
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<IDXGISwapChain1> chain;
    ComPtr<ID3D11Texture2D> buffer, marker, sprite;
    ComPtr<ID3D11RenderTargetView> target;

    Impl(UINT w, UINT h) : width(w), height(h) {
        if (!width || !height || width > D3D11_REQ_TEXTURE2D_U_OR_V_DIMENSION || height > D3D11_REQ_TEXTURE2D_U_OR_V_DIMENSION)
            throw std::invalid_argument("Demo dimensions exceed the supported D3D11 texture range.");
    }

    static LRESULT CALLBACK windowProc(HWND hwnd, UINT message, WPARAM wParam, LPARAM lParam) {
        if (message == WM_NCCREATE) {
            auto self = static_cast<Impl*>(reinterpret_cast<CREATESTRUCTW*>(lParam)->lpCreateParams);
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self));
        } else if (message == WM_NCDESTROY) {
            auto self = reinterpret_cast<Impl*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
            if (self) self->window = nullptr;
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, 0);
        }
        return DefWindowProcW(hwnd, message, wParam, lParam);
    }

    void createWindow(bool behind) {
        HINSTANCE instance = GetModuleHandleW(nullptr);
        WNDCLASSEXW cls{};
        cls.cbSize = sizeof(cls);
        cls.lpfnWndProc = windowProc;
        cls.hInstance = instance;
        cls.hCursor = LoadCursor(nullptr, IDC_ARROW);
        cls.lpszClassName = className;
        if (!RegisterClassExW(&cls) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS)
            throw std::system_error(static_cast<int>(GetLastError()), std::system_category(), "Register demo window");

        RECT workArea{0, 0, static_cast<LONG>(width), static_cast<LONG>(height)};
        SystemParametersInfoW(SPI_GETWORKAREA, 0, &workArea, 0);
        int x = workArea.left + (workArea.right - workArea.left - static_cast<int>(width)) / 2;
        int y = workArea.top + (workArea.bottom - workArea.top - static_cast<int>(height)) / 2;
        const DWORD exStyle = behind ? WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE : WS_EX_APPWINDOW;
        window = CreateWindowExW(exStyle, className, L"iGPU Frame Generation Demo Source", WS_POPUP,
                                 x, y, width, height, nullptr, nullptr, instance, this);
        if (!window) throw std::system_error(static_cast<int>(GetLastError()), std::system_category(), "Create demo window");
    }

    HRESULT tryDevice(IDXGIAdapter1* selected) {
        ComPtr<ID3D11Device> trialDevice;
        ComPtr<ID3D11DeviceContext> trialContext;
        HRESULT hr = D3D11CreateDevice(selected, selected ? D3D_DRIVER_TYPE_UNKNOWN : D3D_DRIVER_TYPE_HARDWARE,
            nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION,
            trialDevice.GetAddressOf(), nullptr, trialContext.GetAddressOf());
        if (FAILED(hr)) return hr;
        ComPtr<IDXGIDevice> dxgi;
        ComPtr<IDXGIAdapter> actual;
        ComPtr<IDXGIFactory2> factory;
        if (FAILED(hr = trialDevice.As(&dxgi)) || FAILED(hr = dxgi->GetAdapter(actual.GetAddressOf())) ||
            FAILED(hr = actual->GetParent(IID_PPV_ARGS(factory.GetAddressOf())))) return hr;
        DXGI_ADAPTER_DESC adapter{};
        if (FAILED(hr = actual->GetDesc(&adapter))) return hr;
        DXGI_SWAP_CHAIN_DESC1 desc{};
        desc.Width = width;
        desc.Height = height;
        desc.Format = format;
        desc.SampleDesc.Count = 1;
        desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        desc.BufferCount = 2;
        desc.Scaling = DXGI_SCALING_STRETCH;
        desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        desc.AlphaMode = DXGI_ALPHA_MODE_IGNORE;
        hr = factory->CreateSwapChainForHwnd(trialDevice.Get(), window, &desc, nullptr, nullptr, chain.GetAddressOf());
        if (FAILED(hr)) return hr;
        factory->MakeWindowAssociation(window, DXGI_MWA_NO_ALT_ENTER);
        adapterName = adapter.Description;
        device = std::move(trialDevice);
        context = std::move(trialContext);
        return S_OK;
    }

    void start(bool behind) {
        createWindow(behind);
        ComPtr<IDXGIFactory1> dxgi;
        ComPtr<IDXCoreAdapterFactory> core;
        if (SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(dxgi.GetAddressOf()))) &&
            SUCCEEDED(DXCoreCreateAdapterFactory(IID_PPV_ARGS(core.GetAddressOf())))) {
            for (UINT i = 0; ; ++i) {
                ComPtr<IDXGIAdapter1> adapter;
                if (FAILED(dxgi->EnumAdapters1(i, adapter.GetAddressOf()))) break;
                DXGI_ADAPTER_DESC1 desc{};
                if (SUCCEEDED(adapter->GetDesc1(&desc)) && isDiscrete(core.Get(), desc) && SUCCEEDED(tryDevice(adapter.Get()))) break;
            }
        }
        if (!device) check(tryDevice(nullptr), "Create demo hardware device and swap chain");
        check(chain->GetBuffer(0, IID_PPV_ARGS(buffer.GetAddressOf())), "Get demo back buffer");
        check(device->CreateRenderTargetView(buffer.Get(), nullptr, target.GetAddressOf()), "Create demo render target");
        const UINT markerWidth = (3 * width + 7) / 8 - width / 8;
        const UINT markerHeight = (3 * height + 7) / 8 - height / 8;
        const UINT spriteWidth = (std::max)(1u, width * referenceSpriteWidth / referenceWidth);
        const UINT spriteHeight = (std::max)(1u, height * referenceSpriteHeight / referenceHeight);
        marker = createTile(device.Get(), markerWidth, markerHeight, std::vector<uint32_t>(markerWidth * markerHeight, 0xFF00FF00u));
        std::vector<uint32_t> pixels(spriteWidth * spriteHeight);
        for (UINT y = 0; y < spriteHeight; ++y) {
            for (UINT x = 0; x < spriteWidth; ++x) {
                const UINT stripe = (x * referenceSpriteWidth / spriteWidth + y * referenceSpriteHeight / spriteHeight) / 12;
                pixels[y * spriteWidth + x] = stripe % 2 ? 0xFFF28E50u : 0xFFFFE2BDu;
            }
        }
        sprite = createTile(device.Get(), spriteWidth, spriteHeight, pixels);
        if (behind) {
            if (!SetWindowPos(window, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW))
                throw std::system_error(static_cast<int>(GetLastError()), std::system_category(), "Show background demo window");
        } else {
            ShowWindow(window, SW_SHOWNOACTIVATE);
        }
        draw(0);
    }

    bool draw(unsigned frameIndex) {
        if (!window) return false;
        constexpr float background[]{0.07f, 0.12f, 0.22f, 1.0f};
        context->ClearRenderTargetView(target.Get(), background);
        constexpr UINT travel = referenceWidth - referenceSpriteWidth - 32;
        const UINT phase = static_cast<UINT>((static_cast<uint64_t>(frameIndex) * 5) % (2 * travel));
        const UINT x = width * (16 + (phase <= travel ? phase : 2 * travel - phase)) / referenceWidth;
        context->CopySubresourceRegion(buffer.Get(), 0, x, height * 2 / 3, 0, sprite.Get(), 0, nullptr);
        context->CopySubresourceRegion(buffer.Get(), 0, width / 8, height / 8, 0, marker.Get(), 0, nullptr);
        const HRESULT result = chain->Present(0, DXGI_PRESENT_DO_NOT_WAIT);
        if (result != DXGI_ERROR_WAS_STILL_DRAWING) check(result, "Present demo frame");
        return result == S_OK;
    }

    ~Impl() {
        target.Reset();
        buffer.Reset();
        chain.Reset();
        if (window) DestroyWindow(window);
    }
};

Demo::Demo(unsigned width, unsigned height, bool behind) : impl_(std::make_unique<Impl>(width, height)) { impl_->start(behind); }
Demo::~Demo() = default;
HWND Demo::Window() const { return impl_->window; }
bool Demo::Draw(unsigned frameIndex) { return impl_->draw(frameIndex); }
const wchar_t* Demo::AdapterName() const { return impl_->adapterName.c_str(); }
