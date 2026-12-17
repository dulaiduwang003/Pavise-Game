#ifndef NOMINMAX
#define NOMINMAX
#endif
#include "Interpolator.h"
#include <d3dcompiler.h>
#include <wrl/client.h>
#include <cstdio>
#include <cstring>
#include <stdexcept>
#include <string>
#include <utility>

#pragma comment(lib, "d3dcompiler.lib")

using Microsoft::WRL::ComPtr;

namespace {
const char shaders[] = R"HLSL(
Texture2D<float4> firstFrame : register(t0);
Texture2D<float4> lastFrame : register(t1);
Texture2D<float4> blocks : register(t2);
Texture2D<uint> sceneCut : register(t3);
RWTexture2D<float4> blockOutput : register(u0);
RWTexture2D<uint> cutOutput : register(u1);
RWTexture2D<float4> frameOutput : register(u2);
SamplerState linearClamp : register(s0);
cbuffer Timing : register(b0) { float phase; };

float ColorError(float3 a, float3 b) {
    return dot(abs(a - b), float3(0.30, 0.45, 0.25));
}

groupshared float3 anchors[9];
groupshared int2 positions[9];
groupshared float scores[32];
groupshared int2 coarse;
groupshared float runnerUp;
int2 Candidate(uint i) {
    if (i < 25) return int2(int(i%5)*2-4, int(i/5)*2-4);
    if (i == 25) return int2(-8,0);
    if (i == 26) return int2(8,0);
    if (i == 27) return int2(0,-8);
    return int2(0,8);
}
float Score(int2 offset) {
    float error = 0;
    [unroll] for (uint k=0; k<9; ++k) {
        error += ColorError(anchors[k], lastFrame.Load(int3(positions[k]+offset,0)).rgb);
    }
    return error / 9.0;
}
int2 Refine(uint i) { return int2(int(i%3)-1, int(i/3)-1); }

[numthreads(32,1,1)]
void Estimate(uint3 group : SV_GroupID, uint lane : SV_GroupIndex) {
    uint w,h;
    firstFrame.GetDimensions(w,h);
    int2 last = int2(w,h)-1;
    // 内侧留 9 像素边距 让完整搜索窗口都在图内
    // 很小的捕获直接退回未变形的前一帧
    if (w < 20 || h < 20) {
        if (lane == 0) blockOutput[group.xy] = 0;
        return;
    }
    if (lane < 9) {
        int2 p = int2(group.xy)*16 + int2(int(lane%3)*6+2, int(lane/3)*6+2);
        positions[lane] = clamp(p,int2(9,9),last-9);
        anchors[lane] = firstFrame.Load(int3(positions[lane],0)).rgb;
    }
    GroupMemoryBarrierWithGroupSync();
    if (lane < 29) scores[lane] = Score(Candidate(lane));
    GroupMemoryBarrierWithGroupSync();
    // 零位移的九个采样点完全匹配时，平局规则必选静止块。
    // 整个线程组读取同一分数，跳过候选排序和第二轮搜索。
    if (scores[12] == 0) {
        if (lane == 0) blockOutput[group.xy] = float4(0,0,1,0);
        return;
    }
    if (lane == 0) {
        uint best = 12; // Prefer stationary blocks when several candidates tie.
        float second = 2;
        [loop] for (uint i=0; i<29; ++i) if (i != 12) {
            if (scores[i] < scores[best]) { second = scores[best]; best = i; }
            else second = min(second,scores[i]);
        }
        coarse = Candidate(best);
        runnerUp = second;
    }
    GroupMemoryBarrierWithGroupSync();
    if (lane < 9) scores[lane] = Score(coarse + Refine(lane));
    GroupMemoryBarrierWithGroupSync();
    if (lane == 0) {
        uint best = 4;
        float second = runnerUp;
        [unroll] for (uint i=0; i<9; ++i) if (i != 4) {
            if (scores[i] < scores[best]) { second = min(second,scores[best]); best = i; }
            else second = min(second,scores[i]);
        }
        int2 motion = coarse + Refine(best);
        float error = scores[best];
        bool clearMatch = second-error > max(0.004, error*0.15);
        bool stationary = all(motion == int2(0,0)) && error < 0.025;
        blockOutput[group.xy] = float4(float2(motion), error < 0.105 && (clearMatch || stationary) ? 1.0 : 0.0, error);
    }
}

groupshared uint cutVotes[128];
[numthreads(128,1,1)]
void DetectCut(uint lane : SV_GroupIndex) {
    uint w,h;
    blocks.GetDimensions(w,h);
    uint count = min(w*h,128u);
    uint vote = 0;
    if (lane < count) {
        uint idx = (lane*(w*h) + (w*h)/2) / count;
        float4 block = blocks.Load(int3(idx%w, idx/w, 0));
        vote = block.w > 0.15 || (block.z == 0 && block.w > 0.09) ? 1 : 0;
    }
    cutVotes[lane] = vote;
    GroupMemoryBarrierWithGroupSync();
    [unroll] for (uint stride=64; stride>0; stride>>=1) {
        if (lane < stride) cutVotes[lane] += cutVotes[lane+stride];
        GroupMemoryBarrierWithGroupSync();
    }
    if (lane == 0) cutOutput[uint2(0,0)] = cutVotes[0]*100 >= count*60 ? 1 : 0;
}

[numthreads(16,16,1)]
void Synthesize(uint3 tid : SV_DispatchThreadID) {
    uint w,h;
    firstFrame.GetDimensions(w,h);
    if (tid.x >= w || tid.y >= h) return;
    float3 original = firstFrame.Load(int3(tid.xy,0)).rgb;
    float4 block = blocks.Load(int3(tid.xy/16,0));
    if (sceneCut.Load(int3(0,0,0)) == 0 && block.z > 0) {
        float2 p = float2(tid.xy);
        float2 a = p - block.xy*phase, b = p + block.xy*(1-phase);
        float2 size = float2(w,h);
        if (all(a >= 0) && all(b >= 0) && all(a <= size-1) && all(b <= size-1)) {
            float2 texel = 1.0 / size;
            float3 left = firstFrame.SampleLevel(linearClamp,(a+0.5)*texel,0).rgb;
            float3 right = lastFrame.SampleLevel(linearClamp,(b+0.5)*texel,0).rgb;
            // 变形后的颜色对不上 可能是新露出的表面
            if (ColorError(left,right) < 0.10) original = left*(1-phase) + right*phase;
        }
    }
    frameOutput[tid.xy] = float4(original,1);
}
)HLSL";

void Check(HRESULT hr, const char* operation) {
    if (SUCCEEDED(hr)) return;
    char status[16];
    std::snprintf(status, sizeof(status), "0x%08lX", static_cast<unsigned long>(hr));
    throw std::runtime_error(std::string(operation) + " failed (" + status + ")");
}

ComPtr<ID3D11ComputeShader> Shader(ID3D11Device* device, const char* entry) {
    ComPtr<ID3DBlob> code, diagnostics;
    const HRESULT hr = D3DCompile(shaders, std::strlen(shaders), "Interpolator.hlsl", nullptr, nullptr,
                                  entry, "cs_5_0", D3DCOMPILE_ENABLE_STRICTNESS | D3DCOMPILE_OPTIMIZATION_LEVEL3,
                                  0, &code, &diagnostics);
    if (FAILED(hr) && diagnostics)
        throw std::runtime_error(std::string(entry) + ": " + static_cast<const char*>(diagnostics->GetBufferPointer()));
    Check(hr, entry);
    ComPtr<ID3D11ComputeShader> shader;
    Check(device->CreateComputeShader(code->GetBufferPointer(), code->GetBufferSize(), nullptr, &shader), entry);
    return shader;
}

struct Image {
    ComPtr<ID3D11Texture2D> texture;
    ComPtr<ID3D11ShaderResourceView> srv;
    ComPtr<ID3D11UnorderedAccessView> uav;
};

Image MakeImage(ID3D11Device* device, UINT width, UINT height, DXGI_FORMAT format, bool writable) {
    D3D11_TEXTURE2D_DESC desc{};
    desc.Width = width; desc.Height = height; desc.MipLevels = 1; desc.ArraySize = 1;
    desc.Format = format; desc.SampleDesc.Count = 1; desc.Usage = D3D11_USAGE_DEFAULT;
    desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
    if (writable) desc.BindFlags |= D3D11_BIND_UNORDERED_ACCESS;
    Image image;
    Check(device->CreateTexture2D(&desc, nullptr, &image.texture), "Create interpolation texture");
    Check(device->CreateShaderResourceView(image.texture.Get(), nullptr, &image.srv), "Create interpolation SRV");
    if (writable)
        Check(device->CreateUnorderedAccessView(image.texture.Get(), nullptr, &image.uav), "Create interpolation UAV");
    return image;
}

struct Images {
    Image frames[2], blocks, sceneCut, output;
    UINT width = 0, height = 0, latest = 0, count = 0;
    // 零表示这一对帧还没请求过中间帧
    float lastPhase = 0;
};

} // namespace

struct Interpolator::State {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11ComputeShader> estimate, detectCut, synthesize;
    ComPtr<ID3D11SamplerState> linearClamp;
    ComPtr<ID3D11Buffer> timing;
    Images image;

    void UnbindPresenter() {
        ID3D11ShaderResourceView* empty = nullptr;
        context->PSSetShaderResources(0, 1, &empty);
    }
};

Interpolator::Interpolator(ID3D11Device* device, ID3D11DeviceContext* context) : state_(new State) {
    if (!device || !context || device->GetFeatureLevel() < D3D_FEATURE_LEVEL_11_0 ||
        context->GetType() != D3D11_DEVICE_CONTEXT_IMMEDIATE)
        throw std::invalid_argument("Frame interpolation requires a D3D11 feature level 11 immediate context");
    ComPtr<ID3D11Device> contextDevice;
    context->GetDevice(&contextDevice);
    if (contextDevice.Get() != device) throw std::invalid_argument("Context belongs to another D3D11 device");
    state_->device = device;
    state_->context = context;
    state_->estimate = Shader(device,"Estimate");
    state_->detectCut = Shader(device,"DetectCut");
    state_->synthesize = Shader(device,"Synthesize");
    D3D11_SAMPLER_DESC desc{};
    desc.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
    desc.AddressU = desc.AddressV = desc.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
    desc.MaxAnisotropy = 1; desc.ComparisonFunc = D3D11_COMPARISON_NEVER;
    desc.MaxLOD = D3D11_FLOAT32_MAX;
    Check(device->CreateSamplerState(&desc, &state_->linearClamp), "Create interpolation sampler");
    D3D11_BUFFER_DESC timingDesc{};
    timingDesc.ByteWidth = 16;
    timingDesc.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
    Check(device->CreateBuffer(&timingDesc, nullptr, &state_->timing), "Create interpolation phase buffer");
}

Interpolator::~Interpolator() = default;

void Interpolator::Reset() {
    state_->UnbindPresenter();
    state_->image = Images{};
}

void Interpolator::DiscardHistory() {
    state_->image.count = 0;
    state_->image.lastPhase = 0;
}

void Interpolator::Push(ID3D11Texture2D* captured, UINT width, UINT height) {
    if (!captured || !width || !height) throw std::invalid_argument("Missing captured frame or dimensions");
    D3D11_TEXTURE2D_DESC source{};
    captured->GetDesc(&source);
    if (width > source.Width || height > source.Height || source.SampleDesc.Count != 1 ||
        (source.Format != DXGI_FORMAT_B8G8R8A8_UNORM && source.Format != DXGI_FORMAT_B8G8R8A8_UNORM_SRGB &&
         source.Format != DXGI_FORMAT_B8G8R8A8_TYPELESS))
        throw std::invalid_argument("Capture must contain a single-sampled BGRA8 image of the requested size");
    auto& s = *state_;
    ComPtr<ID3D11Device> sourceDevice;
    captured->GetDevice(&sourceDevice);
    if (sourceDevice.Get() != s.device.Get()) throw std::invalid_argument("Capture belongs to another D3D11 device");

    auto& image = s.image;
    if (image.width != width || image.height != height) {
        Images next;
        next.width = width; next.height = height;
        for (auto& frame : next.frames)
            frame = MakeImage(s.device.Get(),width,height,DXGI_FORMAT_B8G8R8A8_UNORM,false);
        next.blocks = MakeImage(s.device.Get(),(width+15)/16,(height+15)/16,DXGI_FORMAT_R32G32B32A32_FLOAT,true);
        next.sceneCut = MakeImage(s.device.Get(),1,1,DXGI_FORMAT_R32_UINT,true);
        next.output = MakeImage(s.device.Get(),width,height,DXGI_FORMAT_R8G8B8A8_UNORM,true);
        image = std::move(next);
    }
    s.UnbindPresenter();
    const UINT target = image.count ? 1-image.latest : 0;
    const D3D11_BOX bounds = {0,0,0,width,height,1};
    s.context->CopySubresourceRegion(image.frames[target].texture.Get(),0,0,0,0,captured,0,&bounds);
    image.latest = target;
    if (image.count < 2) ++image.count;
    image.lastPhase = 0;
}

bool Interpolator::HasPair() const { return state_->image.count == 2; }

ID3D11ShaderResourceView* Interpolator::Latest() const {
    const auto& image = state_->image;
    return image.count ? image.frames[image.latest].srv.Get() : nullptr;
}

ID3D11ShaderResourceView* Interpolator::Midpoint() {
    return Intermediate(1,2);
}

ID3D11ShaderResourceView* Interpolator::Intermediate(unsigned step, unsigned factor) {
    if (!step || step >= factor) throw std::invalid_argument("Interpolation phase must be between the endpoints");
    if (!HasPair()) return Latest();
    auto& s = *state_;
    auto& image = s.image;
    const float phase = static_cast<float>(static_cast<double>(step)/factor);
    if (image.lastPhase == phase) return image.output.srv.Get();
    auto* c = s.context.Get();
    const UINT cols = (image.width+15)/16, rows = (image.height+15)/16;
    s.UnbindPresenter();
    ID3D11ShaderResourceView* frames[] = {image.frames[1-image.latest].srv.Get(), image.frames[image.latest].srv.Get()};
    ID3D11UnorderedAccessView* emptyUav = nullptr;
    c->CSSetShaderResources(0,2,frames);
    if (image.lastPhase == 0) {
        c->CSSetShader(s.estimate.Get(),nullptr,0);
        c->CSSetUnorderedAccessViews(0,1,image.blocks.uav.GetAddressOf(),nullptr);
        c->Dispatch(cols,rows,1);
        c->CSSetUnorderedAccessViews(0,1,&emptyUav,nullptr);

        c->CSSetShaderResources(2,1,image.blocks.srv.GetAddressOf());
        c->CSSetShader(s.detectCut.Get(),nullptr,0);
        c->CSSetUnorderedAccessViews(1,1,image.sceneCut.uav.GetAddressOf(),nullptr);
        c->Dispatch(1,1,1);
        c->CSSetUnorderedAccessViews(1,1,&emptyUav,nullptr);
    }
    ID3D11ShaderResourceView* evidence[] = {image.blocks.srv.Get(),image.sceneCut.srv.Get()};
    c->CSSetShaderResources(2,2,evidence);
    const float timing[4] = {phase,0,0,0};
    c->UpdateSubresource(s.timing.Get(),0,nullptr,timing,0,0);
    c->CSSetConstantBuffers(0,1,s.timing.GetAddressOf());
    c->CSSetShader(s.synthesize.Get(),nullptr,0);
    c->CSSetSamplers(0,1,s.linearClamp.GetAddressOf());
    c->CSSetUnorderedAccessViews(2,1,image.output.uav.GetAddressOf(),nullptr);
    c->Dispatch(cols,rows,1);

    c->CSSetUnorderedAccessViews(2,1,&emptyUav,nullptr);
    ID3D11ShaderResourceView* emptySrvs[4]{};
    c->CSSetShaderResources(0,4,emptySrvs);
    ID3D11SamplerState* emptySampler = nullptr;
    c->CSSetSamplers(0,1,&emptySampler);
    ID3D11Buffer* emptyBuffer = nullptr;
    c->CSSetConstantBuffers(0,1,&emptyBuffer);
    c->CSSetShader(nullptr,nullptr,0);
    image.lastPhase = phase;
    return image.output.srv.Get();
}
