#ifndef NOMINMAX
#define NOMINMAX
#endif
#include "Interpolator.h"
#include <d3dcompiler.h>
#include <wrl/client.h>
#include <cstdio>
#include <cstring>
#include <initializer_list>
#include <stdexcept>
#include <string>
#include <utility>

#pragma comment(lib, "d3dcompiler.lib")

using Microsoft::WRL::ComPtr;

namespace {
const char shaders[] = R"HLSL(
Texture2D<float4> firstFrame : register(t0);
Texture2D<float4> lastFrame : register(t1);
Texture2D<float> firstLuma : register(t2);
Texture2D<float> lastLuma : register(t3);
Texture2D<float4> parents : register(t4);
Texture2D<float4> motion : register(t5);
Texture2D<uint> sceneCut : register(t6);
Texture2D<uint> landed : register(t7);
RWTexture2D<uint> landing : register(u4);
RWTexture2D<float4> motionOutput : register(u0);
RWTexture2D<uint> cutOutput : register(u1);
RWTexture2D<float4> frameOutput : register(u2);
RWTexture2D<float> lumaOutput : register(u3);
SamplerState linearClamp : register(s0);
cbuffer Settings : register(b0) { float phase; float scale; float2 size; };

float ColorError(float3 a, float3 b) { return dot(abs(a - b), float3(0.30, 0.45, 0.25)); }

[numthreads(8,8,1)]
void Luma(uint3 id : SV_DispatchThreadID) {
    uint w,h; lumaOutput.GetDimensions(w,h);
    if (id.x >= w || id.y >= h) return;
    float2 uv = (float2(id.xy)*2 + 1) / size;
    lumaOutput[id.xy] = dot(firstFrame.SampleLevel(linearClamp,uv,0).rgb, float3(0.30,0.59,0.11));
}
[numthreads(8,8,1)]
void Shrink(uint3 id : SV_DispatchThreadID) {
    uint w,h; lumaOutput.GetDimensions(w,h);
    if (id.x >= w || id.y >= h) return;
    uint sw,sh; firstLuma.GetDimensions(sw,sh);
    lumaOutput[id.xy] = firstLuma.SampleLevel(linearClamp,(float2(id.xy)*2+1)/float2(sw,sh),0);
}

static float anchor[16];
static float2 spots[16];

void Anchor(float2 center, float spread) {
    [unroll] for (uint i=0; i<16; ++i) {
        spots[i] = center + (float2(i&3,i>>2) - 1.5)*spread;
        anchor[i] = firstLuma.SampleLevel(linearClamp,spots[i]/size,0);
    }
}

float Cost(float2 v) {
    float total = 0;
    [unroll] for (uint i=0; i<16; ++i)
        total += abs(anchor[i] - lastLuma.SampleLevel(linearClamp,(spots[i] + v)/size,0));
    return total / 16;
}

[numthreads(4,4,1)]
void Coarse(uint3 id : SV_DispatchThreadID) {
    uint w,h; motionOutput.GetDimensions(w,h);
    if (id.x >= w || id.y >= h) return;
    float2 center = (float2(id.xy)+0.5)*32;
    Anchor(center,16);
    float zero = Cost(0);
    float best = zero - 0.004;
    float2 pick = 0;
    [loop] for (int y=-6; y<=6; ++y) [loop] for (int x=-12; x<=12; ++x) {
        float2 v = float2(x,y)*float2(10,10);
        float c = Cost(v) + 0.00006*length(v);
        if (c < best) { best = c; pick = v; }
    }
    motionOutput[id.xy] = float4(pick,Cost(pick),zero);
}

[numthreads(8,8,1)]
void Refine(uint3 id : SV_DispatchThreadID) {
    uint w,h,pw,ph; motionOutput.GetDimensions(w,h); parents.GetDimensions(pw,ph);
    if (id.x >= w || id.y >= h) return;
    const float cell = scale*4, spread = scale*2.25;
    float2 center = (float2(id.xy)+0.5)*cell;
    int2 parent = int2(id.xy)/2;
    int2 toward = int2(id.xy & 1)*2-1;
    float2 candidates[6];
    candidates[0] = parents.Load(int3(parent,0)).xy;
    candidates[1] = parents.Load(int3(clamp(parent+int2(toward.x,0),0,int2(pw,ph)-1),0)).xy;
    candidates[2] = parents.Load(int3(clamp(parent+int2(0,toward.y),0,int2(pw,ph)-1),0)).xy;
    candidates[3] = parents.Load(int3(clamp(parent+toward,0,int2(pw,ph)-1),0)).xy;
    candidates[4] = parents.Load(int3(clamp(parent-toward,0,int2(pw,ph)-1),0)).xy;
    candidates[5] = 0;
    Anchor(center,spread);
    float zero = 0;
    float best = 9; float2 pick = 0;
    [loop] for (uint i=0; i<6; ++i) {
        float c = Cost(candidates[i]);
        if (i==5) { zero = c; c -= 0.002; }
        if (c < best) { best = c; pick = candidates[i]; }
    }
    float2 base = pick;
    [loop] for (uint turn=0; turn<2; ++turn) {
        float2 around = pick; float reach = turn==0 ? scale : scale*0.5;
        [loop] for (uint k=0; k<4; ++k) {
            float2 v = around + (k<2 ? float2(k*2.0-1,0) : float2(0,k*2.0-5))*reach;
            float c = Cost(v) + 0.0004*length(v-base);
            if (c < best) { best = c; pick = v; }
        }
    }
    motionOutput[id.xy] = float4(pick,best,zero);
}

[numthreads(8,8,1)]
void Smooth(uint3 id : SV_DispatchThreadID) {
    uint w,h; motionOutput.GetDimensions(w,h);
    if (id.x >= w || id.y >= h) return;
    float3 cells[9];
    [unroll] for (uint i=0; i<9; ++i)
        cells[i] = parents.Load(int3(clamp(int2(id.xy)+int2(int(i%3)-1,int(i/3)-1),0,int2(w,h)-1),0)).xyz;
    float best = 1e9; uint pick = 4;
    [loop] for (uint a=0; a<9; ++a) {
        float total = 0;
        [loop] for (uint b=0; b<9; ++b) total += length(cells[a].xy-cells[b].xy);
        total *= a==4 ? 0.9 : 1;
        if (total < best) { best = total; pick = a; }
    }
    motionOutput[id.xy] = float4(cells[pick],0);
}

[numthreads(4,4,1)]
void Background(uint3 id : SV_DispatchThreadID) {
    uint w,h; motionOutput.GetDimensions(w,h);
    if (id.x >= w || id.y >= h) return;
    float2 around[25];
    [unroll] for (uint i=0; i<25; ++i)
        around[i] = parents.Load(int3(clamp(int2(id.xy)+int2(int(i%5)-2,int(i/5)-2),0,int2(w,h)-1),0)).xy;
    float best = 1e9; uint pick = 12;
    [loop] for (uint a=0; a<25; ++a) {
        float total = 0;
        [loop] for (uint b=0; b<25; ++b) total += min(length(around[a]-around[b]),32);
        if (total < best) { best = total; pick = a; }
    }
    motionOutput[id.xy] = float4(around[pick],0,0);
}

uint Pack(uint priority, float2 v) {
    uint2 q = uint2(clamp(v*8+4096,0,8191));
    return (priority << 26) | (q.x << 13) | q.y;
}
float2 Unpack(uint value) { return (float2((value >> 13) & 8191, value & 8191)-4096)/8; }

[numthreads(8,8,1)]
void Land(uint3 id : SV_DispatchThreadID) {
    uint w,h; motion.GetDimensions(w,h);
    if (id.x >= w || id.y >= h) return;
    float3 m = motion.Load(int3(id.xy,0)).xyz;
    float2 behind = parents.Load(int3(id.xy/4,0)).xy;
    uint priority = 1;
    if (m.z < 0.05) priority = 2 + uint(min(length(m.xy-behind),60));
    float2 q = float2(id.xy) + m.xy*phase/8;
    int2 corner = int2(floor(q));
    float2 f = q-corner;
    [unroll] for (uint i=0; i<4; ++i) {
        int2 cell = corner + int2(i&1,i>>1);
        float weight = ((i&1) ? f.x : 1-f.x) * ((i>>1) ? f.y : 1-f.y);
        if (weight < 0.2 || any(cell < 0) || any(cell >= int2(w,h))) continue;
        InterlockedMax(landing[cell],Pack(priority,m.xy));
    }
}

[numthreads(8,8,1)]
void Fill(uint3 id : SV_DispatchThreadID) {
    uint w,h; motionOutput.GetDimensions(w,h);
    if (id.x >= w || id.y >= h) return;
    uint own = landed.Load(int3(id.xy,0));
    if (own != 0) { motionOutput[id.xy] = float4(Unpack(own),0,1); return; }
    uint lowest = 0xffffffff;
    [loop] for (int r=1; r<=3 && lowest==0xffffffff; ++r)
        [loop] for (int y=-r; y<=r; ++y) [loop] for (int x=-r; x<=r; ++x) {
            int2 cell = int2(id.xy)+int2(x,y);
            if (any(cell < 0) || any(cell >= int2(w,h))) continue;
            uint value = landed.Load(int3(cell,0));
            if (value != 0) lowest = min(lowest,value);
        }
    motionOutput[id.xy] = lowest==0xffffffff ? float4(parents.Load(int3(id.xy/4,0)).xy,0,0) : float4(Unpack(lowest),0,0);
}

groupshared uint cutVotes[128];
[numthreads(128,1,1)]
void DetectCut(uint lane : SV_GroupIndex) {
    uint w,h; motion.GetDimensions(w,h);
    uint count = min(w*h,128u), vote = 0;
    if (lane < count) {
        uint idx = (lane*(w*h) + (w*h)/2) / count;
        float2 cost = motion.Load(int3(idx%w,idx/w,0)).zw;
        vote = cost.x > 0.09 || (cost.x > 0.02 && cost.y > 0.06 && cost.x > cost.y*0.5) ? 1 : 0;
    }
    cutVotes[lane] = vote;
    GroupMemoryBarrierWithGroupSync();
    [unroll] for (uint stride=64; stride>0; stride>>=1) {
        if (lane < stride) cutVotes[lane] += cutVotes[lane+stride];
        GroupMemoryBarrierWithGroupSync();
    }
    if (lane == 0) cutOutput[uint2(0,0)] = cutVotes[0]*100 >= count*55 ? 1 : 0;
}

[numthreads(16,16,1)]
void Synthesize(uint3 id : SV_DispatchThreadID) {
    if (id.x >= uint(size.x) || id.y >= uint(size.y)) return;
    float2 p = float2(id.xy)+0.5, inv = 1.0/size;
    float3 here = firstFrame.Load(int3(id.xy,0)).rgb, then = lastFrame.Load(int3(id.xy,0)).rgb;
    float3 result = here;
    if (sceneCut.Load(int3(0,0,0)) == 0) {
        float still = 1, contrast = 0;
        [branch] if (ColorError(here,then) < 0.02) {
            still = 0;
            [unroll] for (uint k=0; k<4; ++k) {
                int2 at = clamp(int2(id.xy)+int2(k&1,k>>1)*4-2,0,int2(size)-1);
                float3 x = firstFrame.Load(int3(at,0)).rgb;
                still = max(still,ColorError(x,lastFrame.Load(int3(at,0)).rgb));
                contrast = max(contrast,ColorError(x,here));
            }
        }
        [branch] if (still < 0.04 && contrast > 0.08) result = lerp(here,then,phase);
        else {
            uint w,h; motion.GetDimensions(w,h);
            float2 q = p/8 - 0.5;
            int2 corner = int2(floor(q));
            float2 f = q - corner;
            float best = 1e9;
            float2 field[4];
            [unroll] for (uint m=0; m<4; ++m)
                field[m] = motion.Load(int3(clamp(corner+int2(m&1,m>>1),0,int2(w,h)-1),0)).xy;
            float2 mean = lerp(lerp(field[0],field[1],f.x),lerp(field[2],field[3],f.x),f.y);
            float apart = max(max(length(field[0]-field[1]),length(field[2]-field[3])),max(length(field[0]-field[2]),length(field[1]-field[3])));
            uint count = 4;
            [branch] if (apart < 1.5) { count = 1; field[0] = mean; }
            [loop] for (uint n=0; n<count; ++n) {
                float weight = ((n&1) ? f.x : 1-f.x) * ((n>>1) ? f.y : 1-f.y);
                float2 v = field[n];
                float2 a = p - v*phase, b = p + v*(1-phase);
                bool inA = all(a >= 0) && all(a <= size), inB = all(b >= 0) && all(b <= size);
                float3 left = firstFrame.SampleLevel(linearClamp,a*inv,0).rgb;
                float3 right = lastFrame.SampleLevel(linearClamp,b*inv,0).rgb;
                float e = inA && inB ? ColorError(left,right) : 0.05;
                float rank = max(e-0.03,0) + (1-weight)*0.08;
                if (rank < best) { best = rank; result = !inA && inB ? right : !inB && inA ? left : lerp(left,right,phase); }
            }
        }
    }
    frameOutput[id.xy] = float4(result,1);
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
    Image frames[2], luma[2][3], coarse, behind, medium, fine, smooth, landing, middle, sceneCut, output;
    bool lumaReady[2]{};
    UINT width = 0, height = 0, latest = 0, count = 0;
    // 零表示这一对帧还没请求过中间帧
    float lastPhase = 0;
};

} // namespace

struct Interpolator::State {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11ComputeShader> lumaShader, shrink, coarse, refine, smoothShader, background, land, fill, detectCut, synthesize;
    ComPtr<ID3D11SamplerState> linearClamp;
    ComPtr<ID3D11Buffer> timing;
    Images image;

    void Run(ID3D11ComputeShader* shader, std::initializer_list<ID3D11ShaderResourceView*> inputs, UINT slot,
             ID3D11UnorderedAccessView* output, float phase, float scale, UINT groupsX, UINT groupsY) {
        ID3D11ShaderResourceView* bound[8]{};
        ID3D11UnorderedAccessView* none = nullptr;
        UINT count = 0;
        context->CSSetShaderResources(0,8,bound);
        for (auto* input : inputs) bound[count++] = input;
        const float settings[4] = {phase,scale,static_cast<float>(image.width),static_cast<float>(image.height)};
        context->UpdateSubresource(timing.Get(),0,nullptr,settings,0,0);
        context->CSSetShader(shader,nullptr,0);
        context->CSSetUnorderedAccessViews(slot,1,&output,nullptr);
        context->CSSetShaderResources(0,8,bound);
        context->Dispatch(groupsX,groupsY,1);
        context->CSSetUnorderedAccessViews(slot,1,&none,nullptr);
    }

    void PrepareLuma(UINT index) {
        if (image.lumaReady[index]) return;
        auto groups = [](UINT value) { return (value+7)/8; };
        const UINT w = image.width, h = image.height;
        Run(lumaShader.Get(),{image.frames[index].srv.Get()},3,image.luma[index][0].uav.Get(),0,1,groups((w+1)/2),groups((h+1)/2));
        for (int level = 1; level < 3; ++level)
            Run(shrink.Get(),{nullptr,nullptr,image.luma[index][level-1].srv.Get()},3,image.luma[index][level].uav.Get(),0,1,
                groups((w>>(level+1))+1),groups((h>>(level+1))+1));
        image.lumaReady[index] = true;
    }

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
    state_->lumaShader = Shader(device,"Luma");
    state_->shrink = Shader(device,"Shrink");
    state_->coarse = Shader(device,"Coarse");
    state_->refine = Shader(device,"Refine");
    state_->smoothShader = Shader(device,"Smooth");
    state_->background = Shader(device,"Background");
    state_->land = Shader(device,"Land");
    state_->fill = Shader(device,"Fill");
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
        for (auto& levels : next.luma) {
            levels[0] = MakeImage(s.device.Get(),(width+1)/2,(height+1)/2,DXGI_FORMAT_R8_UNORM,true);
            levels[1] = MakeImage(s.device.Get(),(width+3)/4,(height+3)/4,DXGI_FORMAT_R8_UNORM,true);
            levels[2] = MakeImage(s.device.Get(),(width+7)/8,(height+7)/8,DXGI_FORMAT_R8_UNORM,true);
        }
        constexpr auto vectors = DXGI_FORMAT_R16G16B16A16_FLOAT;
        next.coarse = MakeImage(s.device.Get(),(width+31)/32,(height+31)/32,vectors,true);
        next.behind = MakeImage(s.device.Get(),(width+31)/32,(height+31)/32,vectors,true);
        next.landing = MakeImage(s.device.Get(),(width+7)/8,(height+7)/8,DXGI_FORMAT_R32_UINT,true);
        next.middle = MakeImage(s.device.Get(),(width+7)/8,(height+7)/8,vectors,true);
        next.medium = MakeImage(s.device.Get(),(width+15)/16,(height+15)/16,vectors,true);
        next.fine = MakeImage(s.device.Get(),(width+7)/8,(height+7)/8,vectors,true);
        next.smooth = MakeImage(s.device.Get(),(width+7)/8,(height+7)/8,vectors,true);
        next.sceneCut = MakeImage(s.device.Get(),1,1,DXGI_FORMAT_R32_UINT,true);
        next.output = MakeImage(s.device.Get(),width,height,DXGI_FORMAT_R8G8B8A8_UNORM,true);
        image = std::move(next);
    }
    s.UnbindPresenter();
    const UINT target = image.count ? 1-image.latest : 0;
    const D3D11_BOX bounds = {0,0,0,width,height,1};
    s.context->CopySubresourceRegion(image.frames[target].texture.Get(),0,0,0,0,captured,0,&bounds);
    image.latest = target;
    image.lumaReady[target] = false;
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
    const UINT w = image.width, h = image.height, first = 1-image.latest, last = image.latest;
    s.UnbindPresenter();
    c->CSSetConstantBuffers(0,1,s.timing.GetAddressOf());
    c->CSSetSamplers(0,1,s.linearClamp.GetAddressOf());
    if (image.lastPhase == 0) {
        s.PrepareLuma(first);
        s.PrepareLuma(last);
        auto* a = image.luma[first];
        auto* b = image.luma[last];
        s.Run(s.coarse.Get(),{nullptr,nullptr,a[2].srv.Get(),b[2].srv.Get()},0,image.coarse.uav.Get(),0,8,(w+127)/128,(h+127)/128);
        s.Run(s.background.Get(),{nullptr,nullptr,nullptr,nullptr,image.coarse.srv.Get()},0,image.behind.uav.Get(),0,8,(w+127)/128,(h+127)/128);
        s.Run(s.refine.Get(),{nullptr,nullptr,a[1].srv.Get(),b[1].srv.Get(),image.coarse.srv.Get()},0,image.medium.uav.Get(),0,4,(w+127)/128,(h+127)/128);
        s.Run(s.detectCut.Get(),{nullptr,nullptr,nullptr,nullptr,nullptr,image.medium.srv.Get()},1,image.sceneCut.uav.Get(),0,1,1,1);
        s.Run(s.refine.Get(),{nullptr,nullptr,a[0].srv.Get(),b[0].srv.Get(),image.medium.srv.Get()},0,image.fine.uav.Get(),0,2,(w+63)/64,(h+63)/64);
        s.Run(s.smoothShader.Get(),{nullptr,nullptr,nullptr,nullptr,image.fine.srv.Get()},0,image.smooth.uav.Get(),0,2,(w+63)/64,(h+63)/64);
    }
    const UINT nothing[4]{};
    c->ClearUnorderedAccessViewUint(image.landing.uav.Get(),nothing);
    s.Run(s.land.Get(),{nullptr,nullptr,nullptr,nullptr,image.behind.srv.Get(),image.smooth.srv.Get()},4,image.landing.uav.Get(),phase,2,(w+63)/64,(h+63)/64);
    s.Run(s.fill.Get(),{nullptr,nullptr,nullptr,nullptr,image.behind.srv.Get(),nullptr,nullptr,image.landing.srv.Get()},0,image.middle.uav.Get(),phase,2,(w+63)/64,(h+63)/64);
    s.Run(s.synthesize.Get(),{image.frames[first].srv.Get(),image.frames[last].srv.Get(),nullptr,nullptr,nullptr,
        image.middle.srv.Get(),image.sceneCut.srv.Get()},2,image.output.uav.Get(),phase,1,(w+15)/16,(h+15)/16);
    ID3D11ShaderResourceView* emptySrvs[8]{};
    c->CSSetShaderResources(0,8,emptySrvs);
    ID3D11SamplerState* emptySampler = nullptr;
    c->CSSetSamplers(0,1,&emptySampler);
    ID3D11Buffer* emptyBuffer = nullptr;
    c->CSSetConstantBuffers(0,1,&emptyBuffer);
    c->CSSetShader(nullptr,nullptr,0);
    image.lastPhase = phase;
    return image.output.srv.Get();
}
