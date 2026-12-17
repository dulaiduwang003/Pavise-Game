
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include <mmsystem.h>
#include <imm.h>
#include <xinput.h>
#include <d3d11.h>
#include <dxgi1_6.h>
#include <d3dcompiler.h>
#include <stddef.h>
#include <stdint.h>
#include <xmmintrin.h>

extern "C"
{
#ifdef PAVISE_NATIVE_STANDALONE
    void* memset(void* target, int value, size_t count)
    {
        unsigned char* bytes = static_cast<unsigned char*>(target);
        while (count-- != 0) *bytes++ = static_cast<unsigned char>(value);
        return target;
    }

    void* memcpy(void* target, const void* source, size_t count)
    {
        unsigned char* to = static_cast<unsigned char*>(target);
        const unsigned char* from = static_cast<const unsigned char*>(source);
        while (count-- != 0) *to++ = *from++;
        return target;
    }
#endif

    BOOL WINAPI PaviseBenchDllMain(HINSTANCE, DWORD, LPVOID) { return TRUE; }
}

namespace
{
    struct BenchConfig
    {
        int32_t Size;
        int32_t Genre;
        int32_t Seconds;
        int32_t WarmupMs;
        int32_t Width;
        int32_t Height;
        int32_t Flags;
        uint32_t Seed;
    };

    struct BenchFrame
    {
        int64_t Qpc;
        float FrameMs;
        float CpuMs;
    };

    struct BenchLatency
    {
        int64_t Posted;
        int64_t Received;
        int64_t Presented;
    };

    struct BenchOutcome
    {
        int32_t Size;
        int32_t Status;
        int32_t Stage;
        uint32_t Hr;
        int32_t Frames;
        int32_t Latencies;
        int32_t Workers;
        int32_t Draws;
        int32_t Width;
        int32_t Height;
        int32_t Tearing;
        int32_t Software;
        int32_t LostForeground;
        int32_t Occluded;
        int64_t Frequency;
        wchar_t Adapter[128];
        int32_t ActiveFrames, Shots, Hits, Kills, Deaths, ControlPercent;
        int32_t Commands, Snapshots, RttMs, LinkFailed;
    };

    static_assert(sizeof(BenchConfig) == 32, "BenchConfig layout");
    static_assert(sizeof(BenchFrame) == 16, "BenchFrame layout");
    static_assert(sizeof(BenchLatency) == 24, "BenchLatency layout");
    static_assert(sizeof(BenchOutcome) == 360, "BenchOutcome layout");

    enum Status : int32_t
    {
        StatusOk = 0,
        StatusBadConfig = 1,
        StatusLoad = 2,
        StatusWindow = 3,
        StatusDevice = 4,
        StatusShader = 5,
        StatusLostForeground = 6,
        StatusMemory = 7,
        StatusClosed = 8,
        StatusUserInput = 9,
        StatusStartupTimeout = 10
    };

    enum Flag : int32_t
    {
        FlagHidden = 1,
        FlagWarp = 2,
        FlagInjectInput = 4,
        FlagPostInput = 8,
        FlagUncapped = 16,
        FlagWaitRelease = 32,
        FlagDpc = 64,
        FlagInteractive = 128
    };

    enum Genre : int32_t
    {
        GenreFps = 0
    };

    const int64_t LostForegroundLimitMs = 500;
    const int64_t ReleaseWaitLimitSeconds = 420;

    typedef ATOM(WINAPI* RegisterClassExWFn)(const WNDCLASSEXW*);
    typedef BOOL(WINAPI* UnregisterClassWFn)(LPCWSTR, HINSTANCE);
    typedef HWND(WINAPI* CreateWindowExWFn)(DWORD, LPCWSTR, LPCWSTR, DWORD, int, int, int, int, HWND, HMENU, HINSTANCE, LPVOID);
    typedef BOOL(WINAPI* DestroyWindowFn)(HWND);
    typedef BOOL(WINAPI* ShowWindowFn)(HWND, int);
    typedef BOOL(WINAPI* PeekMessageWFn)(LPMSG, HWND, UINT, UINT, UINT);
    typedef BOOL(WINAPI* TranslateMessageFn)(const MSG*);
    typedef LRESULT(WINAPI* DispatchMessageWFn)(const MSG*);
    typedef LRESULT(WINAPI* DefWindowProcWFn)(HWND, UINT, WPARAM, LPARAM);
    typedef HWND(WINAPI* GetForegroundWindowFn)();
    typedef BOOL(WINAPI* SetForegroundWindowFn)(HWND);
    typedef DWORD(WINAPI* GetWindowThreadProcessIdFn)(HWND, LPDWORD);
    typedef BOOL(WINAPI* AttachThreadInputFn)(DWORD, DWORD, BOOL);
    typedef BOOL(WINAPI* BringWindowToTopFn)(HWND);
    typedef BOOL(WINAPI* AllowSetForegroundWindowFn)(DWORD);
    typedef UINT(WINAPI* SendInputFn)(UINT, LPINPUT, int);
    typedef BOOL(WINAPI* PostMessageWFn)(HWND, UINT, WPARAM, LPARAM);
    typedef int(WINAPI* GetSystemMetricsFn)(int);
    typedef int(WINAPI* ShowCursorFn)(BOOL);
    typedef HRESULT(WINAPI* CreateDxgiFactory1Fn)(REFIID, void**);
    typedef HRESULT(WINAPI* D3DCompileFn)(LPCVOID, SIZE_T, LPCSTR, const D3D_SHADER_MACRO*, ID3DInclude*, LPCSTR, LPCSTR, UINT, UINT, ID3DBlob**, ID3DBlob**);

    struct Api
    {
        HMODULE User32;
        HMODULE Dxgi;
        HMODULE D3d11;
        HMODULE Compiler;
        RegisterClassExWFn RegisterClassExW;
        UnregisterClassWFn UnregisterClassW;
        CreateWindowExWFn CreateWindowExW;
        DestroyWindowFn DestroyWindow;
        ShowWindowFn ShowWindow;
        PeekMessageWFn PeekMessageW;
        TranslateMessageFn TranslateMessage;
        DispatchMessageWFn DispatchMessageW;
        DefWindowProcWFn DefWindowProcW;
        GetForegroundWindowFn GetForegroundWindow;
        decltype(&::AdjustWindowRect) AdjustWindowRect;
        decltype(&::ClientToScreen) ClientToScreen;
        decltype(&::ClipCursor) ClipCursor;
        decltype(&::GetClipCursor) GetClipCursor;
        decltype(&::GetClientRect) GetClientRect;
        decltype(&::RegisterRawInputDevices) RegisterRawInputDevices;
        decltype(&::GetRawInputData) GetRawInputData;
        SetForegroundWindowFn SetForegroundWindow;
        GetWindowThreadProcessIdFn GetWindowThreadProcessId;
        AttachThreadInputFn AttachThreadInput;
        BringWindowToTopFn BringWindowToTop;
        AllowSetForegroundWindowFn AllowSetForegroundWindow;
        SendInputFn SendInput;
        PostMessageWFn PostMessageW;
        GetSystemMetricsFn GetSystemMetrics;
        ShowCursorFn ShowCursor;
        CreateDxgiFactory1Fn CreateDXGIFactory1;
        PFN_D3D11_CREATE_DEVICE D3D11CreateDevice;
        D3DCompileFn D3DCompile;
    };

    template <class T> bool Resolve(HMODULE module, const char* name, T& target)
    {
        target = reinterpret_cast<T>(reinterpret_cast<void*>(GetProcAddress(module, name)));
        return target != nullptr;
    }

    HMODULE LoadSystem(const wchar_t* name) { return LoadLibraryExW(name, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32); }

    bool LoadApi(Api& api)
    {
        api.User32 = LoadSystem(L"user32.dll");
        api.Dxgi = LoadSystem(L"dxgi.dll");
        api.D3d11 = LoadSystem(L"d3d11.dll");
        api.Compiler = LoadSystem(L"d3dcompiler_47.dll");
        if (!api.User32 || !api.Dxgi || !api.D3d11 || !api.Compiler) return false;
        return Resolve(api.User32, "RegisterClassExW", api.RegisterClassExW)
            && Resolve(api.User32, "UnregisterClassW", api.UnregisterClassW)
            && Resolve(api.User32, "CreateWindowExW", api.CreateWindowExW)
            && Resolve(api.User32, "DestroyWindow", api.DestroyWindow)
            && Resolve(api.User32, "ShowWindow", api.ShowWindow)
            && Resolve(api.User32, "PeekMessageW", api.PeekMessageW)
            && Resolve(api.User32, "TranslateMessage", api.TranslateMessage)
            && Resolve(api.User32, "DispatchMessageW", api.DispatchMessageW)
            && Resolve(api.User32, "DefWindowProcW", api.DefWindowProcW)
            && Resolve(api.User32, "GetForegroundWindow", api.GetForegroundWindow)
            && Resolve(api.User32, "AdjustWindowRect", api.AdjustWindowRect)
            && Resolve(api.User32, "ClientToScreen", api.ClientToScreen)
            && Resolve(api.User32, "ClipCursor", api.ClipCursor)
            && Resolve(api.User32, "GetClipCursor", api.GetClipCursor)
            && Resolve(api.User32, "GetClientRect", api.GetClientRect)
            && Resolve(api.User32, "RegisterRawInputDevices", api.RegisterRawInputDevices)
            && Resolve(api.User32, "GetRawInputData", api.GetRawInputData)
            && Resolve(api.User32, "SetForegroundWindow", api.SetForegroundWindow)
            && Resolve(api.User32, "GetWindowThreadProcessId", api.GetWindowThreadProcessId)
            && Resolve(api.User32, "AttachThreadInput", api.AttachThreadInput)
            && Resolve(api.User32, "BringWindowToTop", api.BringWindowToTop)
            && Resolve(api.User32, "AllowSetForegroundWindow", api.AllowSetForegroundWindow)
            && Resolve(api.User32, "SendInput", api.SendInput)
            && Resolve(api.User32, "PostMessageW", api.PostMessageW)
            && Resolve(api.User32, "GetSystemMetrics", api.GetSystemMetrics)
            && Resolve(api.User32, "ShowCursor", api.ShowCursor)
            && Resolve(api.Dxgi, "CreateDXGIFactory1", api.CreateDXGIFactory1)
            && Resolve(api.D3d11, "D3D11CreateDevice", api.D3D11CreateDevice)
            && Resolve(api.Compiler, "D3DCompile", api.D3DCompile);
    }

    void FreeApi(Api& api)
    {
        if (api.Compiler) FreeLibrary(api.Compiler);
        if (api.D3d11) FreeLibrary(api.D3d11);
        if (api.Dxgi) FreeLibrary(api.Dxgi);
        if (api.User32) FreeLibrary(api.User32);
    }

    const float Pi = 3.14159265f;

    float Sin(float x)
    {
        float turns = x * (1.0f / (2.0f * Pi));
        float whole = static_cast<float>(static_cast<int64_t>(turns + (turns >= 0 ? 0.5f : -0.5f)));
        x -= whole * 2.0f * Pi;
        float x2 = x * x;
        return x * (1.0f - x2 / 6.0f * (1.0f - x2 / 20.0f * (1.0f - x2 / 42.0f * (1.0f - x2 / 72.0f * (1.0f - x2 / 110.0f)))));
    }

    float Cos(float x) { return Sin(x + Pi * 0.5f); }
    float Sqrt(float x) { return _mm_cvtss_f32(_mm_sqrt_ss(_mm_set_ss(x > 0 ? x : 0))); }
    float Abs(float x) { return x < 0 ? -x : x; }
    float Min(float a, float b) { return a < b ? a : b; }
    float Max(float a, float b) { return a > b ? a : b; }
    int32_t MinI(int32_t a, int32_t b) { return a < b ? a : b; }
    int32_t MaxI(int32_t a, int32_t b) { return a > b ? a : b; }
    int32_t ClampI(int32_t x, int32_t lo, int32_t hi) { return x < lo ? lo : x > hi ? hi : x; }
    float Clamp(float x, float lo, float hi) { return x < lo ? lo : x > hi ? hi : x; }
    float Lerp(float a, float b, float t) { return a + (b - a) * t; }
    float Smooth(float t) { t = t < 0 ? 0 : t > 1 ? 1 : t; return t * t * (3 - 2 * t); }
    float Pulse(float t, float from, float to) { return t <= from || t >= to ? 0 : Sin((t - from) / (to - from) * 3.14159265f); }

    float ExpNeg(float x)
    {
        x = Clamp(x, 0, 20);
        float y = 1.0f - x / 256.0f;
        for (int i = 0; i < 8; i++) y *= y;
        return Max(y, 0);
    }

    struct Vec
    {
        float X, Y, Z;
    };

    Vec V(float x, float y, float z) { return Vec{ x, y, z }; }
    Vec Add(Vec a, Vec b) { return Vec{ a.X + b.X, a.Y + b.Y, a.Z + b.Z }; }
    Vec Sub(Vec a, Vec b) { return Vec{ a.X - b.X, a.Y - b.Y, a.Z - b.Z }; }
    Vec Mul(Vec a, float k) { return Vec{ a.X * k, a.Y * k, a.Z * k }; }
    Vec Mad(Vec a, Vec b, float k) { return Vec{ a.X + b.X * k, a.Y + b.Y * k, a.Z + b.Z * k }; }
    float Dot(Vec a, Vec b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
    Vec Cross(Vec a, Vec b) { return Vec{ a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X }; }
    float Length(Vec a) { return Sqrt(Dot(a, a)); }
    Vec LerpVec(Vec a, Vec b, float t) { return Vec{ Lerp(a.X, b.X, t), Lerp(a.Y, b.Y, t), Lerp(a.Z, b.Z, t) }; }

    Vec Normalize(Vec a)
    {
        float length = Length(a);
        return length > 1e-6f ? Mul(a, 1.0f / length) : Vec{ 0, 0, 1 };
    }

    float DistanceXZ(Vec a, Vec b)
    {
        float dx = a.X - b.X, dz = a.Z - b.Z;
        return Sqrt(dx * dx + dz * dz);
    }

    struct Matrix
    {
        float M[16];
    };

    Matrix Multiply(const Matrix& a, const Matrix& b)
    {
        Matrix c;
        for (int i = 0; i < 4; i++)
            for (int j = 0; j < 4; j++)
            {
                float sum = 0;
                for (int k = 0; k < 4; k++) sum += a.M[i * 4 + k] * b.M[k * 4 + j];
                c.M[i * 4 + j] = sum;
            }
        return c;
    }

    Matrix Orient(Vec x, Vec y, Vec z, Vec center, Vec scale)
    {
        return Matrix{ { x.X * scale.X, x.Y * scale.X, x.Z * scale.X, 0,
                         y.X * scale.Y, y.Y * scale.Y, y.Z * scale.Y, 0,
                         z.X * scale.Z, z.Y * scale.Z, z.Z * scale.Z, 0,
                         center.X, center.Y, center.Z, 1 } };
    }

    Matrix Place(Vec center, Vec scale) { return Orient(V(1, 0, 0), V(0, 1, 0), V(0, 0, 1), center, scale); }

    Matrix Rotated(Vec axis, float angle, Vec center, Vec scale)
    {
        float c = Cos(angle), sn = Sin(angle), t = 1 - c;
        Vec x = V(t * axis.X * axis.X + c, t * axis.X * axis.Y + sn * axis.Z, t * axis.X * axis.Z - sn * axis.Y);
        Vec y = V(t * axis.X * axis.Y - sn * axis.Z, t * axis.Y * axis.Y + c, t * axis.Y * axis.Z + sn * axis.X);
        Vec z = V(t * axis.X * axis.Z + sn * axis.Y, t * axis.Y * axis.Z - sn * axis.X, t * axis.Z * axis.Z + c);
        return Orient(x, y, z, center, scale);
    }

    Matrix Segment(Vec a, Vec b, float thickX, float thickZ, Vec side)
    {
        Vec axis = Sub(b, a);
        float length = Length(axis);
        Vec y = length > 1e-5f ? Mul(axis, 1.0f / length) : V(0, 1, 0);
        Vec z = Normalize(Cross(side, y));
        Vec x = Cross(y, z);
        return Orient(x, y, z, Mul(Add(a, b), 0.5f), V(thickX, length, thickZ));
    }

    Vec ViewRight(Vec forward, float lean)
    {
        Vec right = Normalize(Cross(V(0, 1, 0), forward));
        return lean == 0 ? right : Normalize(Mad(right, Cross(forward, right), -0.125f * lean));
    }

    Matrix LookAt(Vec eye, Vec target, float lean = 0)
    {
        Vec z = Normalize(Sub(target, eye));
        Vec x = ViewRight(z, lean);
        Vec y = Cross(z, x);
        return Matrix{ { x.X, y.X, z.X, 0, x.Y, y.Y, z.Y, 0, x.Z, y.Z, z.Z, 0, -Dot(x, eye), -Dot(y, eye), -Dot(z, eye), 1 } };
    }

    Matrix Perspective(float fov, float aspect, float nearPlane, float farPlane)
    {
        float t = Cos(fov * 0.5f) / Sin(fov * 0.5f);
        return Matrix{ { t / aspect, 0, 0, 0, 0, t, 0, 0, 0, 0, farPlane / (farPlane - nearPlane), 1, 0, 0, -nearPlane * farPlane / (farPlane - nearPlane), 0 } };
    }

    Matrix PerspectiveReversed(float fov, float aspect, float nearPlane, float farPlane)
    {
        float t = Cos(fov * 0.5f) / Sin(fov * 0.5f);
        return Matrix{ { t / aspect, 0, 0, 0, 0, t, 0, 0, 0, 0, nearPlane / (nearPlane - farPlane), 1, 0, 0, -farPlane * nearPlane / (nearPlane - farPlane), 0 } };
    }

    struct Random
    {
        uint32_t State;
        uint32_t Next() { State ^= State << 13; State ^= State >> 17; State ^= State << 5; return State; }
        float Unit() { return static_cast<float>(Next() & 0xffffff) / 16777216.0f; }
        float Range(float lo, float hi) { return lo + (hi - lo) * Unit(); }
    };

    void* Allocate(size_t bytes) { return HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, bytes); }
    void Release(void* memory) { if (memory) HeapFree(GetProcessHeap(), 0, memory); }

    template <class T> T* AllocateArray(int32_t count) { return static_cast<T*>(Allocate(sizeof(T) * static_cast<size_t>(count > 0 ? count : 1))); }

    #include "PlayAudio.h"

    template <class T> void SafeRelease(T*& item)
    {
        if (item) item->Release();
        item = nullptr;
    }

    int64_t Qpc()
    {
        LARGE_INTEGER value;
        QueryPerformanceCounter(&value);
        return value.QuadPart;
    }

    const char SceneShader[] =
        "cbuffer Frame : register(b0) { row_major float4x4 vp; float4 eye; float4 settings; float4 sunDir; float4 sunColor; float4 ambient; float4 fogColor;\n"
        " float4 lightPos[8]; float4 lightColor[8]; float4 lightInfo; row_major float4x4 shadowVp[2]; float4 shadowInfo;\n"
        " float4 camRight; float4 camUp; float4 camForward; float4 skyColor; float4 roomInfo; float4 roomMin[32]; float4 roomMax[32]; };\n"
        "cbuffer Object : register(b1) { row_major float4x4 world; float4 color; float4 params; };\n"
        "Texture2D<float4> detail : register(t0); Texture2DArray<float4> materials : register(t1); Texture2D<float> shadowMap : register(t2); Texture2DArray<float4> normals : register(t3);\n"
        "SamplerState wrapSampler : register(s0); SamplerComparisonState shadowSampler : register(s2);\n"
        "static const float PI=3.14159265;\n"
        "struct In { float3 p:POSITION; float3 n:NORMAL; };\n"
        "struct Out { float4 p:SV_Position; float3 w:POSITION; float3 n:NORMAL; float3 lp:TEXCOORD1; float3 ln:TEXCOORD2; };\n"
        "Out VS(In v) { Out o; float4 w=mul(float4(v.p,1),world); o.p=mul(w,vp); o.w=w.xyz; o.n=mul(v.n,(float3x3)world);\n"
        " o.lp=v.p*float3(length(world[0].xyz),length(world[1].xyz),length(world[2].xyz)); o.ln=v.n; return o; }\n"
        "float Hash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }\n"
        "float Noise(float2 p) { float2 i=floor(p), f=frac(p); f=f*f*(3-2*f); return lerp(lerp(Hash(i),Hash(i+float2(1,0)),f.x),lerp(Hash(i+float2(0,1)),Hash(i+1),f.x),f.y); }\n"
        "float Fbm(float2 p) { float s=0, a=0.5; [unroll] for(int i=0;i<5;i++){ s+=Noise(p)*a; p=p*2.03+float2(17.1,9.3); a*=0.5; } return s; }\n"
        "float3 Sky(float3 d) { float up=saturate(d.y); float3 sky=lerp(fogColor.rgb*1.05,skyColor.rgb,pow(up,0.5)); float s=saturate(dot(d,-sunDir.xyz));\n"
        " sky+=sunColor.rgb*(pow(s,8)*0.12+pow(s,64)*0.25); sky=lerp(sky,fogColor.rgb*0.6,saturate(-d.y*4)); return sky; }\n"
        "void Surface(float3 w, float3 n, float slice, float scale, out float3 albedo, out float rough, out float3 nrm, out float height) {\n"
        " float3 b=pow(abs(n),4); b/=(b.x+b.y+b.z);\n"
        " float3 ux=float3(w.zy*scale,slice), uy=float3(w.xz*scale,slice), uz=float3(w.xy*scale,slice);\n"
        " float4 ax=materials.Sample(wrapSampler,ux), ay=materials.Sample(wrapSampler,uy), az=materials.Sample(wrapSampler,uz);\n"
        " float4 nx=normals.Sample(wrapSampler,ux), ny=normals.Sample(wrapSampler,uy), nz=normals.Sample(wrapSampler,uz);\n"
        " float4 a=ax*b.x+ay*b.y+az*b.z; albedo=a.rgb; rough=a.a; height=nx.a*b.x+ny.a*b.y+nz.a*b.z;\n"
        " float3 tx=nx.xyz*2-1, ty=ny.xyz*2-1, tz=nz.xyz*2-1; float3 s=sign(n); float bump=lightInfo.y>0.5?1.6:1; tx.xy*=bump; ty.xy*=bump; tz.xy*=bump;\n"
        " tx.x*=s.x; ty.x*=s.y; tz.x*=-s.z;\n"
        " float3 wx=float3(tx.xy+n.zy,abs(tx.z)*n.x), wy=float3(ty.xy+n.xz,abs(ty.z)*n.y), wz=float3(tz.xy+n.xy,abs(tz.z)*n.z);\n"
        " nrm=normalize(wx.zyx*b.x+wy.xzy*b.y+wz.xyz*b.z); }\n"
        "float Shadow(float3 w, float3 n) { if(shadowInfo.x<0.5) return 1; float3 q=w+n*shadowInfo.w*40; float4 s=mul(float4(q,1),shadowVp[0]); float cascade=0;\n"
        " if(shadowInfo.y>1.5 && (abs(s.x)>0.97||abs(s.y)>0.97)) { s=mul(float4(q,1),shadowVp[1]); cascade=1; }\n"
        " if(abs(s.x)>1||abs(s.y)>1||s.z>1) return 1;\n"
        " float2 uv=s.xy*float2(0.5,-0.5)+0.5; uv.x=(uv.x+cascade)/shadowInfo.y; float sum=0;\n"
        " [unroll] for(int y=-2;y<=2;y++) [unroll] for(int x=-2;x<=2;x++) sum+=shadowMap.SampleCmpLevelZero(shadowSampler,uv+float2(x*shadowInfo.z/shadowInfo.y,y*shadowInfo.z)*0.75,s.z-shadowInfo.w);\n"
        " return sum/25; }\n"
        "float3 Specular(float3 n, float3 v, float3 l, float3 f0, float rough) { float3 h=normalize(l+v); float nl=saturate(dot(n,l)), nv=max(dot(n,v),1e-3), nh=saturate(dot(n,h)), vh=saturate(dot(v,h));\n"
        " float a=rough*rough, a2=a*a; float d=nh*nh*(a2-1)+1; d=a2/(PI*d*d); float k=(rough+1)*(rough+1)/8; float g=1/((nl*(1-k)+k)*(nv*(1-k)+k));\n"
        " float3 f=f0+(1-f0)*pow(1-vh,5); return d*g*f*0.25*nl; }\n"
        "float3 EnvBrdf(float3 f0, float rough, float nv) { float4 c0=float4(-1,-0.0275,-0.572,0.022), c1=float4(1,0.0425,1.04,-0.04); float4 r=rough*c0+c1;\n"
        " float a=min(r.x*r.x,exp2(-9.28*nv))*r.x+r.y; float2 ab=float2(-1.04,1.04)*a+r.zw; return f0*ab.x+ab.y; }\n"
        "float4 PS(Out p):SV_Target {\n"
        " float3 gn=normalize(p.n); float3 v=normalize(eye.xyz-p.w); float3 l=-sunDir.xyz;\n"
        " float rain=roomInfo.y; float indoor=0; [loop] for(int ri=0;ri<(int)roomInfo.x;ri++){ float3 ra=p.w-roomMin[ri].xyz, rc=roomMax[ri].xyz-p.w; if(min(min(ra.x,min(ra.y,ra.z)),min(rc.x,min(rc.y,rc.z)))>0) indoor=1; }\n"
        " if(params.w>49.5&&params.w<50.5) { float depth=p.ln.x; float t=settings.y; float2 q=p.w.xz;\n"
        "  float e=0.35; float2 d1=float2(0.8,0.6), d2=float2(-0.45,0.9), d3=float2(0.2,-1);\n"
        "  float2 g=0; [unroll] for(int k=0;k<4;k++){ float2 o=k==0?float2(e,0):k==1?float2(-e,0):k==2?float2(0,e):float2(0,-e);\n"
        "   float2 s=q+o; float w=sin(dot(s,d1)*0.32+t*1.05)*0.45+sin(dot(s,d2)*0.55+t*1.5)*0.25+sin(dot(s,d3)*1.3+t*2.3)*0.08+Noise(s*0.7+t*0.25)*0.35+Noise(s*2.3-t*0.4)*0.12+rain*(Noise(s*7+t*4)*0.12+Noise(s*15-t*6)*0.06);\n"
        "   g+=(k==0?float2(w,0):k==1?float2(-w,0):k==2?float2(0,w):float2(0,-w)); }\n"
        "  float calm=saturate(depth/3)*0.75+0.25; float3 wn=normalize(float3(-g.x/(2*e)*0.55*calm,1,-g.y/(2*e)*0.55*calm));\n"
        "  float nv=saturate(dot(wn,v)); float fres=0.02+0.98*pow(1-nv,5);\n"
        "  float sh=saturate(depth/14); float3 deepC=float3(0.012,0.09,0.17), midC=float3(0.02,0.30,0.38), shoalC=float3(0.16,0.62,0.58);\n"
        "  float3 body=lerp(shoalC,midC,saturate(depth/4)); body=lerp(body,deepC,sh); body*=lerp(1,0.55,rain);\n"
        "  float3 sand=float3(0.78,0.7,0.5); body=lerp(sand*0.85,body,saturate(depth/0.9+0.15));\n"
        "  float sunS=Shadow(p.w,float3(0,1,0)); float3 amb=skyColor.rgb*0.45+ambient.rgb*0.6;\n"
        "  float3 water=body*(amb+sunColor.rgb*0.32*saturate(l.y)*sunS);\n"
        "  float3 rr=reflect(-v,wn); rr.y=abs(rr.y); float3 refl=Sky(rr);\n"
        "  float3 lit=lerp(water,refl,fres*0.85)+Specular(wn,v,l,0.02,0.07)*sunColor.rgb*sunS*1.6;\n"
        "  float band=saturate(1-depth/1.1); float wave=sin(depth*7-t*1.7+Noise(q*0.15)*5)*0.5+0.5; float fn=Noise(q*1.7+t*0.3)*0.6+Noise(q*5.1-t*0.5)*0.4;\n"
        "  float foam=saturate(band*(wave*0.9+0.25)*smoothstep(0.35,0.7,fn+band*0.35)); foam=max(foam,saturate(1-abs(depth-0.05)/0.25)*smoothstep(0.3,0.6,fn));\n"
        "  lit=lerp(lit,float3(0.95,0.97,0.98)*(amb*1.2+sunColor.rgb*0.42*sunS),foam*0.85);\n"
        "  float3 ray=p.w-eye.xyz; float dist=length(ray); float fog=1-exp(-dist*settings.w*0.9);\n"
        "  float3 fogTint=lerp(fogColor.rgb,sunColor.rgb*0.45,pow(saturate(dot(ray/max(dist,1e-3),l)),6)*0.6);\n"
        "  return float4(lerp(lit,fogTint,fog),1); }\n"
        " float hasMat=step(0.5,params.w); float3 albedo=1; float texRough=0.6; float3 n=gn; float height=0.5;\n"
        " bool local=lightInfo.y>0.5 && params.z<0; float3 mp=local?p.lp:p.w; float3 mn=local?normalize(p.ln):gn; float az=abs(params.z); bool held=local&&az>499.5; float mscale=held?az-500:az;\n"
        " if(params.w>99.5) { float3 a2,n2,a3,n3; float r2,h2,r3,h3; bool isle=params.w>199.5; Surface(p.w,gn,params.w-(isle?201:101),params.z,albedo,texRough,n,height);\n"
        "  Surface(p.w,gn,7,params.z*1.3,a2,r2,n2,h2); Surface(p.w,gn,0,params.z*0.6,a3,r3,n3,h3);\n"
        "  float slope=1-gn.y, k=Fbm(p.w.xz*0.02)-0.5; float dirt=smoothstep(0.08,0.24,slope+k*0.25), rock=smoothstep(0.3,0.5,slope+k*0.12);\n"
        "  albedo=lerp(albedo,a2*float3(0.95,0.86,0.74),dirt); albedo=lerp(albedo,a3*float3(0.8,0.79,0.76),rock);\n"
        "  n=normalize(lerp(n,n3,rock)); texRough=lerp(texRough,r3,rock); height=lerp(height,h3,rock);\n"
        "  if(isle) { float lum=dot(albedo,float3(0.3,0.5,0.2)); float big=Fbm(p.w.xz*0.012); float mid2=Fbm(p.w.xz*0.07+3.1);\n"
        "   float3 grassC=lerp(float3(0.13,0.18,0.06),float3(0.24,0.25,0.1),saturate(big*1.4-0.3)); grassC*=0.75+mid2*0.5; grassC=lerp(grassC,a2*float3(0.75,0.62,0.45),smoothstep(0.58,0.74,Fbm(p.w.xz*0.09+7.7))*0.85); float forest=smoothstep(0.35,0.55,big+saturate((p.w.y-5)/18)*0.45);\n"
        "   albedo=lerp(grassC,float3(0.05,0.12,0.04)*(0.7+mid2*0.6),forest*0.9)*(0.88+lum*0.3); texRough=lerp(texRough,0.95,forest); n=normalize(lerp(n,gn,0.7*(1-rock)));\n"
        "   float k2=Fbm(p.w.xz*0.05)-0.5; float sandAmt=1-smoothstep(2.0,3.4,p.w.y+k2*1.6); float wet=1-smoothstep(-0.2,0.55,p.w.y+k2*0.2);\n"
        "   float sl=dot(a2,float3(0.33,0.33,0.33)); float3 sa=lerp(float3(0.74,0.66,0.5),a2*float3(1.25,1.12,0.86),0.3)*(0.9+sl*0.3); sa=lerp(sa,sa*float3(0.6,0.58,0.54),wet); albedo=lerp(albedo,sa,sandAmt*(1-rock));\n"
        "   texRough=lerp(texRough,lerp(0.85,0.35,wet),sandAmt*(1-rock)); n=normalize(lerp(n,gn,sandAmt*0.6)); } }\n"
        " else if(hasMat>0.5) { float3 nm; Surface(mp,mn,params.w-1,max(mscale,0.01),albedo,texRough,nm,height); n=local?normalize(mul(nm,(float3x3)world)):nm; }\n"
        " float3 base=color.rgb*(hasMat>0.5?albedo*1.7:0.8);\n"
        " base*=0.92+detail.Sample(wrapSampler,mp.xz*0.031).g*0.16;\n"
        " float hq=lightInfo.y; if(hq>0.5 && params.w<99.5 && params.x<0.5) { float g=Fbm(mp.xz*0.11+mp.y*0.23); float vert=saturate(1-abs(gn.y)*1.5);\n"
        "  float streak=Noise(float2((mp.x+mp.z)*2.3,mp.y*0.15)); base*=lerp(0.82,1.1,g)*(1-vert*lerp(0.7,1,hasMat)*streak*0.2); texRough=saturate(texRough+(0.5-g)*0.14*hasMat); }\n"
        " if(params.w<0.5&&params.z>900){ float hg=p.w.y-(params.z-1000); base*=lerp(0.48,1,smoothstep(0.0,1.5,hg+(Noise(p.w.xz*1.7+p.w.y)-0.5)*0.9)); base*=lerp(0.66,1.04,Fbm(mp.xy*0.35+mp.zy*0.35+3.3)); }\n"
        " float wet=rain*(1-indoor)*saturate(gn.y*0.9+0.45); float puddle=rain*(1-indoor)*step(0.96,gn.y)*smoothstep(0.52,0.68,Noise(p.w.xz*0.28)+Noise(p.w.xz*1.3)*0.2);\n"
        " base*=lerp(1,0.6,wet); base*=lerp(1,0.5,puddle);\n"
        " float metal=saturate(color.a>1.5?color.a-2:0);\n"
        " float gloss=params.y; float rough=clamp(lerp(0.92-gloss*0.3,texRough,hasMat*0.75)-saturate(gloss-1)*0.25,0.06,1);\n"
        " rough=lerp(rough,0.22,wet*0.75); rough=lerp(rough,0.03,puddle); n=normalize(lerp(n,gn,puddle));\n"
        " float3 f0=lerp(0.04,base,metal); float3 diffuse=base*(1-metal);\n"
        " float nv=saturate(dot(n,v));\n"
        " float sun=Shadow(p.w,gn)*saturate(dot(gn,l)*4); if(held) sun=max(sun,0.3);\n"
        " float nl=saturate(dot(n,l));\n"
        " float contact=lerp(saturate(0.45+p.w.y*0.4),1,saturate(gn.y*0.5+0.5))*lerp(1,0.6+height*0.6,hasMat);\n"
        " float3 skyAmb=skyColor.rgb*0.55+ambient.rgb*0.6, groundAmb=float3(0.32,0.29,0.25)*sunColor.rgb*0.12+ambient.rgb*0.25;\n"
        " float3 amb=lerp(groundAmb,skyAmb,n.y*0.5+0.5)*contact;\n"
        " amb=lerp(amb,(sunColor.rgb*float3(0.1,0.09,0.075)+ambient.rgb*0.45)*(0.75+0.25*n.y)*contact,indoor);\n"
        " float3 lit=diffuse*(amb+sunColor.rgb*nl*sun)+Specular(n,v,l,f0,rough)*sunColor.rgb*sun;\n"
        " float3 r=reflect(-v,n); float3 env=lerp(Sky(r),skyAmb*0.9,rough*rough)*saturate(1+dot(r,gn)*1.2);\n"
        " env=lerp(groundAmb*1.5,env,saturate(r.y*3+0.6));\n"
        " float specOcc=hq>0.5?saturate(contact*contact*1.3)*lerp(0.55,1,sun):contact;\n"
        " lit+=env*EnvBrdf(f0,rough,nv)*specOcc*lerp(1,0.3,indoor);\n"
        " if(held) { float3 kl=normalize(camUp.xyz*0.8-camRight.xyz*0.45-camForward.xyz*0.35); float3 kc=float3(0.95,0.92,0.86)*0.55;\n"
        "  lit+=diffuse*kc*saturate(dot(n,kl))+Specular(n,v,kl,f0,max(rough,0.18))*kc*1.6; }\n"
        " [loop] for(int i=0;i<(int)lightInfo.x;i++){ float3 d=lightPos[i].xyz-p.w; float dist=length(d); float att=saturate(1-dist/lightPos[i].w); att*=att; float3 ld=d/max(dist,0.001);\n"
        "  float3 c=lightColor[i].rgb*lightColor[i].w*att; lit+=diffuse*c*(saturate(dot(n,ld))*0.85+0.15)+Specular(n,v,ld,f0,max(rough,0.2))*c; }\n"
        " float extra=0; [loop] for(int k=0;k<(int)settings.x;k++){ float f=k+1; extra+=sin(p.w.x*0.37*f+settings.y*0.5)*cos(p.w.z*0.29*f+p.w.y*0.11)*0.0035; }\n"
        " lit+=extra*base; float glow=saturate(params.x); lit=lerp(lit,color.rgb*params.x*5,glow);\n"
        " float3 ray=p.w-eye.xyz; float dist=length(ray); float3 rd=ray/max(dist,1e-3); float fk=0.035; float dy=ray.y;\n"
        " float hf=abs(dy)>0.01?(exp(-fk*max(eye.y,0))-exp(-fk*max(p.w.y,0)))/(fk*dy):exp(-fk*max(eye.y,0));\n"
        " float fog=1-exp(-dist*settings.w*hf*1.6);\n"
        " float3 fogTint=lerp(fogColor.rgb,sunColor.rgb*0.45,pow(saturate(dot(rd,l)),6)*0.6);\n"
        " return float4(lerp(lit,fogTint,fog*(1-glow*0.6)),1); }\n"
        "struct SkyOut { float4 p:SV_Position; float2 c:TEXCOORD; };\n"
        "SkyOut VSSky(uint id:SV_VertexID) { SkyOut o; float2 uv=float2((id<<1)&2,id&2); o.c=uv*float2(2,-2)+float2(-1,1); o.p=float4(o.c,lightInfo.z>0.5?0:1,1); return o; }\n"
        "float4 PSSky(SkyOut i):SV_Target { float3 d=normalize(camForward.xyz+i.c.x*camRight.xyz*camRight.w+i.c.y*camUp.xyz*camUp.w);\n"
        " float3 sky=Sky(d); float s=saturate(dot(d,-sunDir.xyz)); sky+=sunColor.rgb*smoothstep(0.9994,0.9998,s)*12;\n"
        " float2 cp=d.xz/max(d.y,0.04)*0.35+settings.y*float2(0.004,0.0015);\n"
        " float shape=Fbm(cp*1.3); float detailN=Fbm(cp*5.1+3.7);\n"
        " float cover=lerp(smoothstep(0.42,0.78,shape*0.8+detailN*0.3),0.85+detailN*0.15,roomInfo.y);\n"
        " float thick=saturate((shape-0.45)*2.2);\n"
        " float3 cloudLit=lerp(ambient.rgb*1.4+skyColor.rgb*0.35,sunColor.rgb*0.55+ambient.rgb*0.5,saturate(1-thick*0.8))+sunColor.rgb*pow(s,6)*0.35*(1-thick);\n"
        " cloudLit*=lerp(1,0.55+thick*0.2,roomInfo.y); sky=lerp(sky,cloudLit,cover*lerp(smoothstep(0.0,0.25,d.y)*0.9,1,roomInfo.y));\n"
        " sky=lerp(sky,fogColor.rgb,saturate(1-d.y*6)*0.55);\n"
        " return float4(sky,1); }\n";

    const char FxShader[] =
        "cbuffer Frame : register(b0) { row_major float4x4 vp; };\n"
        "struct In { float3 p:POSITION; float4 c:COLOR; };\n"
        "struct Out { float4 p:SV_Position; float4 c:COLOR; float2 uv:TEXCOORD; };\n"
        "Texture2D<float> labels:register(t4); Texture2D<float> lines:register(t5); SamplerState hudSampler:register(s1);\n"
        "struct WOut { float4 p:SV_Position; float4 c:COLOR; float2 uv:TEXCOORD0; nointerpolation float3 seed:TEXCOORD1; };\n"
        "WOut VSWorld(In v, uint id:SV_VertexID) { WOut o; o.p=mul(float4(v.p,1),vp); o.c=v.c; uint k=id%6;\n"
        " o.uv=float2(k==1||k==2||k==4?1:0,k==2||k==4||k==5?1:0); o.seed=v.p; return o; }\n"
        "float H(float2 q) { return frac(sin(dot(q,float2(127.1,311.7)))*43758.5453); }\n"
        "float N(float2 q) { float2 i=floor(q), f=frac(q); f=f*f*(3-2*f); return lerp(lerp(H(i),H(i+float2(1,0)),f.x),lerp(H(i+float2(0,1)),H(i+1),f.x),f.y); }\n"
        "float4 PSFxWorld(WOut p):SV_Target { float k=floor(p.c.a*0.5); float a=p.c.a-k*2; float2 d=p.uv*2-1; float r=dot(d,d); float3 c=p.c.rgb;\n"
        " float s=frac(dot(p.seed,float3(0.137,0.271,0.193)))*31;\n"
        " if(k==0) { float n=N(d*2.2+s); if(r>0.35+n*0.5) discard; c*=0.75+n*0.5; }\n"
        " else if(k==1) { float m=saturate(1-r); m*=m; c*=m*(0.7+m*1.6); a*=m; }\n"
        " else if(k==2) { float n=N(p.uv*2.6+s)*0.55+N(p.uv*6.3-s)*0.3+N(p.uv*13+s*2)*0.15; float m=saturate(1-r); m*=m;\n"
        "  a*=m*(0.35+n*0.95); c*=0.72+n*0.56; }\n"
        " else if(k==3) { float m=saturate(1-d.x*d.x); m*=m*(0.2+0.8*p.uv.y); c*=m; a*=m; }\n"
        " else if(k==4) { float q=sqrt(r); float m=saturate(1-abs(q-0.8)*6)*step(q,1); m*=0.5+N(d*5+s)*0.7; c*=m; a*=m; }\n"
        " else if(k==5) { float n=N(p.uv*4+s)*0.6+N(p.uv*9-s)*0.4; float m=saturate(1-r*(0.5+n*0.9)); m*=m; c*=m*(0.5+n*1.2+m); a*=m; }\n"
        " return float4(c,saturate(a)); }\n"
        "Out VSScreen(In v) { Out o; o.p=float4(v.p.xy,0,1); o.c=v.c; float t=v.p.z-1;\n"
        " if(v.p.z<-0.5) { float t2=-v.p.z-1; o.uv=float2(fmod(t2,2048),floor(t2/2048))/float2(2048,8192)+float2(2,0); }\n"
        " else o.uv=t<0?float2(-1,-1):float2(fmod(t,2048),floor(t/2048))/float2(2048,8192); return o; }\n"
        "float4 PSFx(Out p):SV_Target { if(p.uv.x>=1.5) p.c.a*=lines.SampleLevel(hudSampler,p.uv-float2(2,0),0); else if(p.uv.x>=0) p.c.a*=labels.SampleLevel(hudSampler,p.uv,0); return p.c; }\n";

    const char PostShader[] =
        "cbuffer Frame : register(b0) { row_major float4x4 vp; float4 eye; float4 settings; float4 sunDir; float4 sunColor; float4 ambient; float4 fogColor;\n"
        " float4 lightPos[8]; float4 lightColor[8]; float4 lightInfo; };\n"
        "Texture2D<float4> scene : register(t0); SamplerState clampSampler : register(s1);\n"
        "struct Out { float4 p:SV_Position; float2 uv:TEXCOORD; };\n"
        "Out VSPost(uint id:SV_VertexID) { Out o; float2 uv=float2((id<<1)&2,id&2); o.uv=uv; o.p=float4(uv*float2(2,-2)+float2(-1,1),0,1); return o; }\n"
        "float3 Tone(float3 c) { c=max(c,0)*0.85; return saturate(c*(2.51*c+0.03)/(c*(2.43*c+0.59)+0.14)); }\n"
        "float3 T(float2 uv) { return Tone(scene.SampleLevel(clampSampler,uv,0).rgb); }\n"
        "float Luma(float3 c) { return dot(c,float3(0.299,0.587,0.114)); }\n"
        "float4 PSPost(Out i):SV_Target {\n"
        " uint w,h,levels; scene.GetDimensions(0,w,h,levels); float2 px=1.0/float2(w,h);\n"
        " float3 nw=T(i.uv+float2(-1,-1)*px), ne=T(i.uv+float2(1,-1)*px), sw=T(i.uv+float2(-1,1)*px), se=T(i.uv+float2(1,1)*px), m=T(i.uv);\n"
        " float lnw=Luma(nw), lne=Luma(ne), lsw=Luma(sw), lse=Luma(se), lm=Luma(m);\n"
        " float lmin=min(lm,min(min(lnw,lne),min(lsw,lse))), lmax=max(lm,max(max(lnw,lne),max(lsw,lse)));\n"
        " float2 dir=float2(-((lnw+lne)-(lsw+lse)),(lnw+lsw)-(lne+lse));\n"
        " float reduce=max((lnw+lne+lsw+lse)*0.03125,1.0/128); float rcp=1.0/(min(abs(dir.x),abs(dir.y))+reduce);\n"
        " dir=clamp(dir*rcp,-8,8)*px;\n"
        " float3 a=0.5*(T(i.uv+dir*(1.0/3-0.5))+T(i.uv+dir*(2.0/3-0.5)));\n"
        " float3 b=a*0.5+0.25*(T(i.uv-dir*0.5)+T(i.uv+dir*0.5)); float lb=Luma(b);\n"
        " float3 aa=(lb<lmin||lb>lmax)?a:b; float edge=smoothstep(0.08,0.32,lmax-lmin); float hq=lightInfo.y;\n"
        " float3 detail=m-(nw+ne+sw+se)*0.25; float3 c=lerp(m,aa,(hq>0.5?0.22:0.48)*edge)+clamp(detail*(hq>0.5?0.32:0.22),-0.05,0.05);\n"
        " float3 bloom=scene.SampleLevel(clampSampler,i.uv,2).rgb*0.4+scene.SampleLevel(clampSampler,i.uv,4).rgb*0.35+scene.SampleLevel(clampSampler,i.uv,6).rgb*0.25;\n"
        " float3 shadow=c; c+=Tone(max(bloom-(hq>0.5?0.95:1.05),0)*0.6)*(hq>0.5?0.3:0.24); c=(c-0.28)*1.075+0.28; c=lerp(Luma(c).xxx,c,1.09);\n"
        " if(hq>0.5) { float lc=Luma(c); c+=lerp(float3(-0.006,0.0,0.008),float3(0.02,0.008,-0.014),smoothstep(0.15,0.75,lc)); c=max(shadow*0.65,(c-0.3)*1.04+0.3); }\n"
        " float2 d=i.uv-0.5; c*=1-dot(d,d)*0.45; c=lerp(c,float3(1,1,1),settings.z*0.1);\n"
        " return float4(pow(saturate(c),1/2.2),1); }\n";

    struct Vertex
    {
        float X, Y, Z, Nx, Ny, Nz;
    };

    struct FxVertex
    {
        float X, Y, Z, R, G, B, A;
    };

    enum Mesh : int32_t
    {
        MeshCube = 0,
        MeshCylinder = 1,
        MeshCone = 2,
        MeshSphere = 3,
        MeshRounded = 4,
        MeshCapsule = 5,
        MeshTaper = 6,
        MeshRock = 7,
        MeshFrond = 8,
        MeshPlane = 9,
        MeshCount = 10
    };

    struct MeshRange
    {
        UINT First, Count;
    };

    constexpr float WorldHalf = 750.0f;
    const int32_t TerrainCells = 192, TerrainSide = TerrainCells + 1, TerrainChunks = 12, ChunkCells = TerrainCells / TerrainChunks, TerrainLods = 3;
    const float TerrainStep = 2 * WorldHalf / TerrainCells, ChunkSize = 2 * WorldHalf / TerrainChunks;
    const int32_t MeshTerrain = MeshCount, MeshSea = MeshCount + TerrainChunks * TerrainChunks * TerrainLods, MeshTotal = MeshSea + 1;
    bool IslandAllowed(float x, float z);
    struct Bench;
    struct Actor;
    struct FpsState;
    const int32_t MaxOuter = 48000;

    struct DrawItem
    {
        Matrix World;
        float Color[4];
        float Params[4];
        int32_t Mesh;
        float Radius;
    };

    struct FrameConstants
    {
        Matrix ViewProjection;
        float Eye[4];
        float Settings[4];
        float SunDir[4];
        float SunColor[4];
        float Ambient[4];
        float FogColor[4];
        float LightPos[8][4];
        float LightColor[8][4];
        float LightInfo[4];
        Matrix ShadowViewProjection[2];
        float ShadowInfo[4];
        float CamRight[4];
        float CamUp[4];
        float CamForward[4];
        float SkyColor[4];
        float RoomInfo[4];
        float RoomMin[32][4];
        float RoomMax[32][4];
    };

    struct ObjectConstants
    {
        Matrix World;
        float Color[4];
        float Params[4];
    };

    static_assert(sizeof(FrameConstants) % 16 == 0, "constant buffer size");
    static_assert(sizeof(ObjectConstants) % 16 == 0, "constant buffer size");

    enum ParticleKind : int32_t
    {
        ParticleGlow = 0,
        ParticleSpark = 1,
        ParticleSmoke = 2,
        ParticleRain = 3,
        ParticleTracer = 4,
        ParticleDebris = 5,
        ParticleEmber = 6,
        ParticleFire = 7,
        ParticleRing = 8,
        ParticleShock = 9
    };

    struct Particle
    {
        float X, Y, Z, Vx, Vy, Vz;
        float R, G, B;
        float Size, Life, MaxLife, Gravity, Drag, Stretch;
        int32_t Kind;
    };

    struct Light
    {
        Vec P;
        float Radius, R, G, B, Intensity, Life;
    };

    const int32_t MaxLights = 8;
    const int32_t MaxDynamicLights = 64;
    const int32_t StreamSize = 512;
    const int32_t MaxWorkers = 8;
    const int32_t SimEntities = 40000, SimGrid = 96, SimCharacters = 1024, SimBones = 64, SimNeighbors = 24, SimScriptPasses = 8;
    struct SimBody { float X, Z, VX, VZ; uint32_t State; float Heat; };

    struct Bench;

    struct Worker
    {
        Bench* Owner;
        int32_t Index;
        HANDLE Thread;
        HANDLE Start;
    };

    typedef void (*JobFunction)(Bench&, int32_t first, int32_t end);

    struct Box
    {
        Vec Min, Max;
    };

    const int32_t CampaignSquadSize = 1, BenchmarkSquadSize = 3;
    const int32_t MaxActors = 2816, SnapshotActors = 119;
    const int32_t MaxPlayerAttackers = 5;
    enum BossKind : int32_t { BossVulcan, BossBrood, BossMatriarch, BossZero, BossHound, BossDrowned, BossCount };
    enum Mutation : int32_t { Howler = 8, Flanker, Mender, Quaker };
    enum IslandLookId : int32_t
    {
        LookEgret = 1, LookWrench = 2, LookBeacon = 3,
        LookRifle = 10, LookGunner = 11, LookOfficer = 13, LookHelix = 15,
        LookShield = 16, LookSniper = 17, LookMortar = 18
    };
    const float ThrowTime = 1.0f;
    enum Weapon : int32_t { WeaponRifle = 0, WeaponScar = 1, WeaponShotgun = 2, WeaponLmg = 3, WeaponEm = 4, WeaponCount = 5 };
    struct WeaponSpec
    {
        int32_t Mag, Spare;
        float Interval, Damage, HeadDamage, HipSpread, AimSpread, Range, ZoomFov, Kick;
        bool Automatic;
    };
    const WeaponSpec Weapons[WeaponCount] = {
        { 60, 200, 0.086f, 30, 100, 0.012f, 0.004f, 140, 0.5f, 0.35f, true },
        { 20, 120, 0.2f, 48, 125, 0.018f, 0.0016f, 240, 0.35690476f, 0.5f, false },
        { 8, 56, 0.68f, 15, 32, 0.056f, 0.036f, 52, 0.78f, 0.72f, false },
        { 100, 300, 0.072f, 27, 84, 0.018f, 0.006f, 165, 0.58f, 0.28f, true },
        { 12, 60, 0.42f, 96, 240, 0.008f, 0.0008f, 280, 0.40f, 0.60f, false } };
    const float SwitchTime = 0.45f;
    const float DashTime = 0.4f;
    const float JumpSpeed = 5.4f, MantleTime = 0.35f, MantleReach = 2.1f;
    const float ReloadTime = 2.4f;
    const float SlideTime = 0.9f;
    const int32_t MaxGrenades = 12;
    const int32_t MaxDecals = 400;
    const int32_t PathCount = 20;
    const int32_t MaxFires = 8;

    struct NavMap;
    struct NavPath
    {
        Vec Goal, Corners[12];
        int32_t At, Count;
        float Probe;
    };

    struct Actor
    {
        Vec P;
        Vec Facing;
        Vec Target;
        Vec Move;
        float Speed;
        float Stride;
        float Phase;
        float Cooldown;
        float Hit;
        float Aim;
        float AimPitch;
        float Hp;
        float Dead;
        double RespawnAt;
        float Crouch;
        float WantCrouch;
        float Strafe;
        float StrafeTimer;
        float Reload;
        float Think;
        float GrenadeTimer;
        float Throw;
        Vec ThrowAt;
        float Lift;
        float Slide, SlideTimer;
        float CoverTimer;
        Vec CoverAt;
        int32_t ThrowReleased;
        int32_t Team;
        int32_t Visible;
        int32_t Enemy, BossTarget;
        int32_t Ammo;
        int32_t Burst;
        NavPath Route;
        float StuckTimer;
        float Prone, WantProne, Alert, ReactTimer;
        int32_t React;
        float ProneTimer;
        float Advance;
        Vec LastSeen;
        float Chase;
        int32_t Post;
        Vec PostA, PostB;
        int32_t Look, Kind, Tag;
        int32_t Wave;
        float RallyTime, SkillTime, Windup;
        float AttackTimer, ChargeTimer, SpecialTimer;
        Vec ChargeDir;
        Vec BaseFacing;
        float Pause, VoiceTimer, StepDist;
        int32_t SeenWas;
        float Knock, KnockT;
        float DeathRoll, DeathTwist;
        int32_t DeathStyle;
        Vec StuckFrom;
    };

    struct Grenade
    {
        Vec P, V, Offset;
        float Fuse, Spin, Beep;
        bool Landed;
        int32_t Team, Active, Sticky, Stuck, Attached, Owner;
    };

    struct Decal
    {
        Vec P, N;
        float Life;
        int32_t Kind;
    };

    const int32_t MaxChunks = 512, MaxCraterFires = 16;

    struct Chunk
    {
        Vec P, V, Axis;
        float Angle, Spin, Size, Length, Life;
        float R, G, B;
        int32_t Material, Casing;
    };

    struct CraterFire
    {
        Vec P;
        float Life;
    };

    const int32_t MaxTanks = 8, MaxRamps = 1024;
    struct Tank
    {
        Vec P, Heading, Turret;
        float FireTimer, Recoil, Moving, Hp, Dead, Pitch, Engine, Tread;
        int32_t Team, Attacker;
    };
    const int32_t OuterGrid = 48, MaxOuterItems = 180000;
    const float OuterCell = 2 * WorldHalf / OuterGrid;

    struct FpsState
    {
        NavMap* Navigation;
        int32_t Actors, SquadCount;
        int32_t Nearby[MaxActors], NearbyCount;
        int32_t Mission;
        float MissionFlash;
        int32_t Chapter, StepWaves, StepSpawned, Ending;
        float StepTimer, EndingTime;
        float LabTime;
        int LabStage, LabSwitches;
        bool LabActive;
        double CampaignSeconds;
        int32_t PumpMask, LockPattern;
        int32_t EvidenceMask, LastEvidence;
        Vec RallyPoint;
        float RallyYaw;
        bool HasRally;
        float EvidenceTime;
        bool Sealed;
        float PumpProgress[2], SurgeTime, SurgeHit;
        struct BossState {
            int32_t Type, Active, Phase, Dead;
            float Hp, MaxHp, Weak[4], T[8];
            Vec P, Facing, Aux[4];
            float SkillDelay, Windup, Recovery;
            int32_t Pattern;
            Vec Origin, Mark;
            float Gait, Stride, TravelSpeed, DetourTime, DetourSign;
        } Bosses[BossCount];
        struct AcidPool { Vec P; float Radius, Life; int32_t Kind; } Acids[24];
        struct ShockRing { Vec P; float Radius, Speed, Life; int32_t Hit; } Rings[6];
        Actor Bots[MaxActors];
        Vec Path[PathCount];
        float PathTotal;
        float PathLengths[PathCount];
        float Pace;
        Vec Eye;
        Vec Forward;
        float FireTimer;
        int32_t Burst;
        float Recoil;
        float Shake;
        int32_t Ammo;
        int32_t Reserve;
        float HitMarker, HeadMarker;
        int32_t TargetBot;
        float ForcedShot;
        float Travel;
        float Zoom;
        float Reload;
        float Flash;
        float Damage;
        float PlayerHp;
        Grenade Grenades[MaxGrenades];
        Decal Decals[MaxDecals];
        int32_t DecalCursor;
        double PlayTime;
        Vec Fires[MaxFires];
        int32_t FireCount;
        float FireCarry, SmokeCarry, EmberCarry, AmbientCarry;
        Chunk Chunks[MaxChunks];
        CraterFire CraterFires[MaxCraterFires];
        Tank Tanks[MaxTanks];
        int32_t TankCount;
        int32_t ChunkCursor, CraterCursor, PlayerKills;
        float CraterCarry, BlastFlash;
        int32_t PlayerAttackers;
        bool WasAttacking[MaxActors];
        float Throw;
        int32_t ThrowReleased, MagDropped, StickyArm;
        float ThrowPower, Stow, ThrowRoll, DeathTime;
        float SmokeBalls[768][5];
        int32_t SmokeBallCount;
        int32_t Weapon, WeaponMask, UnlockedWeapon, Mags[WeaponCount], Spares[WeaponCount];
        float Switch, Queued, WeaponPopup;
        bool ThermiteUnlocked, InTank, NearTank, BlastDoorOpen, CraneDropped;
        int32_t PlayerTankIndex, TurretMask;
        float TankReload, TankMgTimer;
        uint32_t DestructMask;
        struct CineShot { Vec Eye0, Eye1, Target0, Target1; float Fov0, Fov1, Duration; };
        bool CineActive;
        int32_t CineId, CineShotIndex, CineShotCount;
        float CineShotTime;
        CineShot CineShots[4];
        float Slide, SlideCooldown;
        float* Terrain;
        Box* Outer;
        int32_t OuterCount;
        int32_t OuterStart[OuterGrid * OuterGrid];
        int32_t OuterCountIn[OuterGrid * OuterGrid];
        int32_t OuterItems[MaxOuterItems];
        struct Ramp { float X0, X1, Z0, Z1, Y0, Y1; } Ramps[MaxRamps];
        int32_t RampCount;
    };

    float TerrainAt(const float* t, float x, float z)
    {
        if (!t) return 0;
        float gx = Clamp((x + WorldHalf) / TerrainStep, 0, TerrainCells - 0.001f), gz = Clamp((z + WorldHalf) / TerrainStep, 0, TerrainCells - 0.001f);
        int32_t ix = static_cast<int32_t>(gx), iz = static_cast<int32_t>(gz);
        float fx = gx - ix, fz = gz - iz;
        const float* cell = t + iz * TerrainSide + ix;
        float h00 = cell[0], h10 = cell[1], h01 = cell[TerrainSide], h11 = cell[TerrainSide + 1];
        return fx >= fz ? h00 + (h10 - h00) * fx + (h11 - h10) * fz : h00 + (h11 - h01) * fx + (h01 - h00) * fz;
    }

    struct FramePacket
    {
        DrawItem* Dynamics;
        FxVertex* FxVertices;
        FxVertex* HudVertices;
        int32_t DynamicCount, ViewModelStart, FxAdditive, FxAlpha, HudCount;
        FrameConstants Frame;
        Matrix ShadowViewProjection[2];
        float Planes[6][4];
        float Clear[3];
        int64_t FrameStart, BuildEnd, Posted, Received;
        bool React, Measuring, Loading;
    };

    struct PlayCommand
    {
        int64_t Sent;
        int32_t Sequence, Actions;
        Vec Position, View;
    };
    struct PlaySnapshot
    {
        int64_t Sent;
        int32_t Sequence, Score;
        Vec Actors[SnapshotActors];
    };
    struct LocalLink
    {
        PlayCommand Command;
        PlaySnapshot Snapshot;
        volatile long Locked, Active, Failed, Rtt, Uploads, Downloads;
        HANDLE Thread;
    };

    const float RespawnSeconds = 8.0f;
    const float SkillCharges = 2, JetCharges = 1, BombRecharge = 45, JetRecharge = 8, HealRecharge = 60, InjectTime = 1.2f;
    const int32_t ResultSeconds = 5;
    enum EndReason : int32_t { EndTime = 0, EndStory = 1 };

    struct PlayerInput
    {
        bool Forward, Back, Left, Right, Sprint, Jump, Slide, Reload, Fire, Tap, Aim;
        bool Absolute, LeanLeft, LeanRight, Crouch, Use;
        bool Jet, Bomb, Map, Cancel, Menu, Prone, Heal, SpaceHeld;
        bool BombHeld;
        int32_t Wheel;
        int32_t Number;
        LONG LastX, LastY;
        float Dx, Dy;
    };

    struct PlayerControl
    {
        PlayerInput Keys;
        Vec Feet;
        float Yaw, Pitch, Vertical, Respawn, RunPose;
        float StepDistance, StepDelay;
        double RespawnAt;
        Vec SlideDirection;
        bool Sprinting;
        float Lean, NextAmbient, NextBoom, Shield, Crouch, Restocked;
        bool NearSupply;
        float Jet, Bombs, Dash;
        float Heals, Inject;
        Vec DashDirection;
        bool Grounded, MapOpen, MenuOpen, ProneOn;
        float BombHold;
        float Mantle;
        Vec MantleFrom, MantleTo;
        float Prone;
        float IntroTime;
        int32_t KilledBy;
        float KilledDistance, Hurt;
        Vec KillerAt;
        bool HasKiller;
        bool MatchOver;
        int32_t EndReason, Streak, BestStreak;
        float ResultFps, ResultLatency;
        int32_t Remaining;
        bool Playing, Captured, Paused;
        RECT OriginalClip;
    };

    typedef LONG (__stdcall* HidUsagesFn)(int type, USHORT page, USHORT link, USHORT* list, ULONG* length, void* preparsed, char* report, ULONG size);
    typedef LONG (__stdcall* HidValueFn)(int type, USHORT page, USHORT link, USHORT usage, ULONG* value, void* preparsed, char* report, ULONG size);

    struct PadState
    {
        HMODULE Dll;
        decltype(&::XInputGetState) GetState;
        WORD Buttons;
        bool Tried, Up, Down, Left, Right, Fire, Aim;
        XINPUT_GAMEPAD Hid;
        bool HidSeen, HidTried;
        int32_t Kind;
        HMODULE HidDll;
        HidUsagesFn HidUsages;
        HidValueFn HidValue;
        decltype(&::GetRawInputDeviceInfoW) DeviceInfo;
        HANDLE HidDevice;
        alignas(8) uint8_t Raw[2048];
        alignas(8) uint8_t Preparsed[16384];
    };

    enum FrontScreen : int32_t { FrontNone, FrontMain, FrontPause, FrontSettings, FrontHelp, FrontResults };
    enum FrontNav : int32_t { NavUp = 1, NavDown = 2, NavLeft = 4, NavRight = 8, NavOk = 16, NavCancel = 32, NavPause = 64 };
    enum FrontAction : int32_t { ActNone, ActStart, ActResume, ActMain, ActQuit };
    struct FpsState;
    struct FrontState
    {
        bool Enabled, Fullscreen, Click, Moved;
        int32_t Screen, Back, Index, Hovered, Input, Sensitivity, Volume, RotorVolume, FootVolume;
        float MouseX, MouseY, Orbit;
        HCURSOR Arrow;
        decltype(&::SetCursor) SetCursorFn;
        FpsState* Saved;
        PlayerControl SavedPlayer;
    };
    bool FrontBackdrop(const FrontState& f)
    {
        return f.Enabled && (f.Screen == FrontMain || ((f.Screen == FrontSettings || f.Screen == FrontHelp) && f.Back == FrontMain));
    }
    bool FrontFrozen(const FrontState& f)
    {
        return f.Enabled && (f.Screen == FrontPause || ((f.Screen == FrontSettings || f.Screen == FrontHelp) && f.Back == FrontPause));
    }

    struct Bench
    {
        Api Calls;
        BenchConfig Config;
        BenchOutcome* Outcome;
        HINSTANCE Instance;
        HWND Window;
        bool ClassRegistered;
        int32_t Width, Height;
        ID3D11Device* Device;
        ID3D11DeviceContext* Context;
        IDXGISwapChain1* Chain;
        ID3D11RenderTargetView* BackTarget;
        ID3D11Texture2D* SceneTexture;
        ID3D11Texture2D* SceneMsaa;
        ID3D11RenderTargetView* SceneTarget;
        ID3D11ShaderResourceView* SceneView;
        ID3D11Texture2D* Depth;
        ID3D11DepthStencilView* DepthView;
        ID3D11VertexShader* SceneVs;
        ID3D11PixelShader* ScenePs;
        ID3D11VertexShader* FxWorldVs;
        ID3D11VertexShader* FxScreenVs;
        ID3D11PixelShader* FxPs;
        ID3D11PixelShader* FxWorldPs;
        ID3D11VertexShader* PostVs;
        ID3D11PixelShader* PostPs;
        ID3D11InputLayout* SceneLayout;
        ID3D11InputLayout* FxLayout;
        ID3D11Buffer* MeshBuffer;
        ID3D11Buffer* FxBuffer;
        ID3D11Buffer* HudBuffer;
        ID3D11Buffer* FrameBuffer;
        ID3D11Buffer* ObjectBuffer;
        ID3D11Texture2D* Material;
        ID3D11ShaderResourceView* MaterialView;
        ID3D11SamplerState* WrapSampler;
        ID3D11SamplerState* ClampSampler;
        ID3D11SamplerState* ShadowSampler;
        ID3D11Texture2D* ShadowTexture;
        ID3D11DepthStencilView* ShadowTarget;
        ID3D11ShaderResourceView* ShadowView;
        ID3D11RasterizerState* ShadowRaster;
        ID3D11Buffer* ShadowFrameBuffer;
        ID3D11VertexShader* SkyVs;
        ID3D11PixelShader* SkyPs;
        ID3D11DepthStencilState* DepthSky;
        ID3D11DepthStencilState* DepthWriteR;
        ID3D11DepthStencilState* DepthReadR;
        ID3D11DepthStencilState* DepthSkyR;
        bool ReversedZ;
        ID3D11Texture2D* MaterialArray;
        ID3D11ShaderResourceView* MaterialArrayView;
        ID3D11Texture2D* NormalArray;
        ID3D11ShaderResourceView* NormalArrayView;
        int32_t ShadowSize, Cascades;
        Matrix ShadowViewProjection[2];
        float SkyColor[3];
        HANDLE AudioThread, StreamThread;
        volatile long EngineStop;
        volatile uint32_t EngineChecksum;
        ID3D11RasterizerState* SolidRaster;
        ID3D11RasterizerState* FxRaster;
        ID3D11DepthStencilState* DepthWrite;
        ID3D11DepthStencilState* DepthRead;
        ID3D11DepthStencilState* DepthOff;
        ID3D11BlendState* Additive;
        ID3D11BlendState* AlphaBlend;
        bool Tearing;
        MeshRange Meshes[MeshTotal];
        DrawItem* Statics;
        int32_t StaticCount, StaticCapacity;
        DrawItem* Dynamics;
        int32_t DynamicCount, DynamicCapacity;
        Particle* Particles;
        int32_t ParticleCapacity, ParticleCursor;
        int32_t* SortIndex;
        int32_t* SortOrder;
        uint8_t* SortKey;
        FxVertex* FxVertices;
        int32_t FxCapacity, FxAdditive, FxAlpha;
        FxVertex* HudVertices;
        int32_t HudCapacity, HudCount;
        int32_t Language, WordWidths[192];
        ID3D11ShaderResourceView* Labels;
        ID3D11ShaderResourceView* Lines;
        int32_t LineWidths[640];
        Light DynamicLights[MaxDynamicLights];
        int32_t DynamicLightCursor;
        Light FrameLights[32];
        int32_t FrameLightCount;
        float SunDir[3], SunColor[3], Ambient[3], FogColor[3];
        float FogDensity;
        int32_t ShaderLoops;
        uint32_t* Texels;
        uint32_t TexelSeed;
        Vec Eye, Target;
        float Fov;
        Matrix ViewProjection;
        float Planes[6][4];
        Vec CameraRight, CameraUp, CameraForward;
        Random Rng;
        float Time, Dt;
        FpsState* Fps;
        Worker Workers[MaxWorkers];
        int32_t WorkerCount;
        int32_t MaxWorkerCount;
        HANDLE WorkersDone;
        volatile long WorkersRemaining;
        volatile long WorkersStop;
        JobFunction Job;
        int32_t JobCount;
        SimBody* SimBodies;
        SimBody* SimNext;
        int32_t* GridHead;
        int32_t* GridNext;
        Matrix* Bones;
        volatile long SimChecksum;
        HANDLE Injector;
        volatile long InjectorStop;
        volatile long Measuring;
        volatile int64_t PendingPosted;
        volatile int64_t PendingReceived;
        uint32_t InjectorSeed;
        volatile long Closed;
        volatile long UserInput;
        volatile long FocusLost;
        PlayerControl Player;
        SoundBus Sounds;
        LocalLink Link;
        PadState Pad;
        FrontState Front;
        FramePacket Packets[2];
        FramePacket* Pending;
        int32_t WriteIndex;
        HANDLE RenderThread, FrameReady, RenderIdle;
        volatile long RenderStop, RenderFailed;
        HRESULT RenderHr;
        BenchFrame* Frames;
        BenchLatency* LatencyRecords;
        int32_t FrameCapacity, LatencyCapacity, LatencyCount;
        volatile long FrameCount;
        long long DrawSum;
        int64_t LastPresent, ReactedPosted;
    };

    Bench* current;

    void RunSlice(Bench& bench, int32_t slice, int32_t slices)
    {
        int32_t first = static_cast<int32_t>(static_cast<int64_t>(bench.JobCount) * slice / slices);
        int32_t end = static_cast<int32_t>(static_cast<int64_t>(bench.JobCount) * (slice + 1) / slices);
        if (end > first) bench.Job(bench, first, end);
    }

    DWORD WINAPI WorkerMain(LPVOID parameter)
    {
        Worker& self = *static_cast<Worker*>(parameter);
        Bench& bench = *self.Owner;
        for (;;)
        {
            WaitForSingleObject(self.Start, INFINITE);
            if (__atomic_load_n(&bench.WorkersStop, __ATOMIC_ACQUIRE)) return 0;
            RunSlice(bench, self.Index, bench.WorkerCount + 1);
            if (__atomic_sub_fetch(&bench.WorkersRemaining, 1, __ATOMIC_ACQ_REL) == 0) SetEvent(bench.WorkersDone);
        }
    }

    void ParallelFor(Bench& bench, int32_t count, JobFunction job)
    {
        bench.Job = job;
        bench.JobCount = count;
        if (bench.WorkerCount == 0 || count < 64) { job(bench, 0, count); return; }
        __atomic_store_n(&bench.WorkersRemaining, bench.WorkerCount, __ATOMIC_RELEASE);
        for (int32_t i = 0; i < bench.WorkerCount; i++) SetEvent(bench.Workers[i].Start);
        RunSlice(bench, bench.WorkerCount, bench.WorkerCount + 1);
        WaitForSingleObject(bench.WorkersDone, INFINITE);
    }

    bool StartWorkers(Bench& bench)
    {
        SYSTEM_INFO info;
        GetSystemInfo(&info);
        int32_t spare = static_cast<int32_t>(info.dwNumberOfProcessors) - 1;
        int32_t count = bench.MaxWorkerCount < spare ? bench.MaxWorkerCount : spare;
        if (count < 0) count = 0;
        bench.WorkersDone = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        if (!bench.WorkersDone) return false;
        for (int32_t i = 0; i < count; i++)
        {
            Worker& worker = bench.Workers[i];
            worker.Owner = &bench;
            worker.Index = i;
            worker.Start = CreateEventW(nullptr, FALSE, FALSE, nullptr);
            if (!worker.Start) return false;
            worker.Thread = CreateThread(nullptr, 256 * 1024, WorkerMain, &worker, 0, nullptr);
            if (!worker.Thread) { CloseHandle(worker.Start); worker.Start = nullptr; return false; }
            bench.WorkerCount = i + 1;
        }
        return true;
    }

    void StopWorkers(Bench& bench)
    {
        __atomic_store_n(&bench.WorkersStop, 1, __ATOMIC_RELEASE);
        for (int32_t i = 0; i < bench.WorkerCount; i++)
        {
            SetEvent(bench.Workers[i].Start);
            WaitForSingleObject(bench.Workers[i].Thread, 5000);
            CloseHandle(bench.Workers[i].Thread);
            CloseHandle(bench.Workers[i].Start);
        }
        bench.WorkerCount = 0;
        if (bench.WorkersDone) CloseHandle(bench.WorkersDone);
        bench.WorkersDone = nullptr;
    }

    DrawItem* AddItem(DrawItem* list, int32_t& count, int32_t capacity, const Matrix& world, float r, float g, float b, int32_t mesh)
    {
        if (count >= capacity) return nullptr;
        DrawItem& item = list[count++];
        item.World = world;
        item.Color[0] = r; item.Color[1] = g; item.Color[2] = b; item.Color[3] = 1;
        item.Params[0] = 0; item.Params[1] = 0.25f; item.Params[2] = 0; item.Params[3] = 0;
        item.Mesh = mesh;
        float sx = Length(V(world.M[0], world.M[1], world.M[2]));
        float sy = Length(V(world.M[4], world.M[5], world.M[6]));
        float sz = Length(V(world.M[8], world.M[9], world.M[10]));
        item.Radius = Max(sx, Max(sy, sz)) * 0.87f;
        return &item;
    }

    DrawItem* Static(Bench& b, const Matrix& world, float r, float g, float bl, int32_t mesh = MeshCube)
    {
        return AddItem(b.Statics, b.StaticCount, b.StaticCapacity, world, r, g, bl, mesh);
    }

    DrawItem* Dynamic(Bench& b, const Matrix& world, float r, float g, float bl, int32_t mesh = MeshCube)
    {
        return AddItem(b.Dynamics, b.DynamicCount, b.DynamicCapacity, world, r, g, bl, mesh);
    }

    void Glow(DrawItem* item, float strength) { if (item) item->Params[0] = strength; }
    enum Material : int32_t
    {
        MaterialConcrete = 0, MaterialBrick = 1, MaterialGrass = 2, MaterialWood = 3, MaterialMetal = 4, MaterialRoof = 5,
        MaterialAsphalt = 6, MaterialDirt = 7, MaterialFabric = 8, MaterialRust = 9, MaterialTiles = 10, MaterialWindows = 11,
        MaterialCamoDesert = 12, MaterialCamoUrban = 13, MaterialPaintDesert = 14, MaterialPaintUrban = 15, MaterialCount = 16
    };
    void Surface(DrawItem* item, int32_t material, float scale) { if (item) { item->Params[3] = static_cast<float>(material + 1); item->Params[2] = scale; } }
    void Shiny(DrawItem* item, float specular) { if (item) item->Params[1] = specular; }
    void Metal(DrawItem* item, float metalness, float gloss) { if (item) { item->Color[3] = 2 + Clamp(metalness, 0, 1); item->Params[1] = gloss; } }

    Particle* Spawn(Bench& b, int32_t kind, Vec p, Vec v, float r, float g, float bl, float size, float life)
    {
        Particle& particle = b.Particles[b.ParticleCursor];
        b.ParticleCursor = (b.ParticleCursor + 1) % b.ParticleCapacity;
        particle.X = p.X; particle.Y = p.Y; particle.Z = p.Z;
        particle.Vx = v.X; particle.Vy = v.Y; particle.Vz = v.Z;
        particle.R = r; particle.G = g; particle.B = bl;
        particle.Size = size;
        if (kind == ParticleSmoke && size >= 0.5f && (b.Config.Flags & FlagInteractive)) life *= 0.55f;
        particle.Life = life;
        particle.MaxLife = life;
        particle.Gravity = 0;
        particle.Drag = 0;
        particle.Stretch = 0;
        particle.Kind = kind;
        return &particle;
    }

    void AddLight(Bench& b, Vec p, float radius, float r, float g, float bl, float intensity, float life)
    {
        Light& light = b.DynamicLights[b.DynamicLightCursor];
        b.DynamicLightCursor = (b.DynamicLightCursor + 1) % MaxDynamicLights;
        light.P = p;
        light.Radius = radius;
        light.R = r; light.G = g; light.B = bl;
        light.Intensity = intensity;
        light.Life = life;
    }

    void FrameLight(Bench& b, Vec p, float radius, float r, float g, float bl, float intensity)
    {
        if (b.FrameLightCount >= 32) return;
        Light& light = b.FrameLights[b.FrameLightCount++];
        light.P = p;
        light.Radius = radius;
        light.R = r; light.G = g; light.B = bl;
        light.Intensity = intensity;
        light.Life = 1;
    }

    void Explosion(Bench& b, Vec p, float scale)
    {
        Random& rng = b.Rng;
        Spawn(b, ParticleGlow, p, V(0, 0, 0), 1.0f, 0.97f, 0.9f, 3.5f * scale, 0.1f);
        Spawn(b, ParticleGlow, Add(p, V(0, 0.6f * scale, 0)), V(0, 0, 0), 1.0f, 0.85f, 0.6f, 7.0f * scale, 0.07f);
        AddLight(b, Add(p, V(0, 1.5f, 0)), 38 * scale, 1.0f, 0.88f, 0.65f, 24, 0.12f);
        AddLight(b, Add(p, V(0, 1.2f, 0)), 26 * scale, 1.0f, 0.5f, 0.18f, 10, 1.1f);
        int fire = static_cast<int>(80 * scale), sparks = static_cast<int>(100 * scale), debris = static_cast<int>(55 * scale);
        int smoke = static_cast<int>(26 * scale), column = static_cast<int>(20 * scale);
        for (int i = 0; i < fire; i++)
        {
            Vec d = Normalize(V(rng.Range(-1, 1), rng.Range(-0.1f, 1.1f), rng.Range(-1, 1)));
            Particle* f = Spawn(b, ParticleFire, Mad(p, d, rng.Range(0, 0.9f) * scale), Mul(d, rng.Range(1.5f, 7) * scale), 1, 1, 1,
                rng.Range(0.5f, 1.3f) * scale, rng.Range(0.5f, 1.2f) * (0.7f + scale * 0.3f));
            f->Drag = 2.4f;
            f->Gravity = -3.2f;
            f->Stretch = rng.Range(1.0f, 2.4f) * scale;
        }
        for (int i = 0; i < sparks; i++)
        {
            Vec d = Normalize(V(rng.Range(-1, 1), rng.Range(0.1f, 1.3f), rng.Range(-1, 1)));
            Particle* spark = Spawn(b, ParticleSpark, p, Mul(d, rng.Range(12, 32) * scale), 1.0f, rng.Range(0.6f, 0.85f), 0.3f,
                rng.Range(0.035f, 0.07f), rng.Range(0.7f, 1.8f));
            spark->Gravity = 11;
            spark->Drag = 0.6f;
            spark->Stretch = 0.06f;
        }
        for (int i = 0; i < debris; i++)
        {
            Vec d = Normalize(V(rng.Range(-1, 1), rng.Range(0.3f, 1.5f), rng.Range(-1, 1)));
            float tone = rng.Range(0.1f, 0.28f);
            Particle* chunk = Spawn(b, ParticleDebris, Add(p, V(0, 0.2f, 0)), Mul(d, rng.Range(5, 18) * scale), tone, tone * 0.92f, tone * 0.85f,
                rng.Range(0.04f, 0.13f) * scale, rng.Range(2.0f, 3.5f));
            chunk->Gravity = 12;
            chunk->Drag = 0.2f;
        }
        for (int i = 0; i < smoke; i++)
        {
            Vec d = Normalize(V(rng.Range(-1, 1), rng.Range(0.2f, 1.2f), rng.Range(-1, 1)));
            float tone = rng.Range(0.07f, 0.15f);
            Particle* puff = Spawn(b, ParticleSmoke, Mad(p, d, rng.Range(0.3f, 1.2f) * scale), Add(Mul(d, rng.Range(1, 3) * scale), V(0, 1.2f, 0)),
                tone, tone * 0.95f, tone * 0.9f, rng.Range(1.8f, 3.0f) * scale, rng.Range(4, 7));
            puff->Drag = 0.8f;
            puff->Gravity = -1.0f;
            puff->Stretch = 1.1f * scale;
        }
        for (int i = 0; i < column; i++)
        {
            float tone = rng.Range(0.14f, 0.24f);
            Vec at = Add(p, V(rng.Range(-0.7f, 0.7f) * scale, rng.Range(0.5f, 2.5f) * scale, rng.Range(-0.7f, 0.7f) * scale));
            Particle* puff = Spawn(b, ParticleSmoke, at, V(rng.Range(-0.5f, 0.5f), rng.Range(3, 8) * scale, rng.Range(-0.5f, 0.5f)),
                tone, tone * 0.96f, tone * 0.92f, rng.Range(1.4f, 2.4f) * scale, rng.Range(6, 10));
            puff->Drag = 0.45f;
            puff->Gravity = -0.5f;
            puff->Stretch = 0.8f * scale;
        }
        float ground = TerrainAt(b.Fps ? b.Fps->Terrain : nullptr, p.X, p.Z);
        Particle* shock = Spawn(b, ParticleShock, V(p.X, ground + 0.12f, p.Z), V(0, 0, 0), 1.0f, 0.8f, 0.55f, 0.8f * scale, 0.3f);
        shock->Stretch = 40 * scale;
        shock->Drag = 3;
        Particle* ring = Spawn(b, ParticleRing, V(p.X, ground + 0.1f, p.Z), V(0, 0, 0), 0.5f, 0.45f, 0.37f, 1.2f * scale, 1.8f);
        ring->Stretch = 20 * scale;
        ring->Drag = 2.2f;
        for (int i = 0; i < 20; i++)
        {
            float angle = i * (2 * Pi / 20) + rng.Range(0, 0.25f);
            Vec d = V(Cos(angle), 0.05f, Sin(angle));
            Particle* dust = Spawn(b, ParticleSmoke, V(p.X, ground + 0.4f, p.Z), Mul(d, rng.Range(5, 9) * scale), 0.4f, 0.36f, 0.3f, 1.0f * scale, rng.Range(1.8f, 3.0f));
            dust->Drag = 1.6f;
            dust->Gravity = -0.15f;
            dust->Stretch = 1.4f * scale;
        }
        for (int i = 0; i < static_cast<int>(16 * scale); i++)
        {
            Particle* ember = Spawn(b, ParticleEmber, Add(p, V(rng.Range(-1, 1) * scale, 0.3f, rng.Range(-1, 1) * scale)),
                V(rng.Range(-1.5f, 1.5f), rng.Range(2, 6), rng.Range(-1.5f, 1.5f)), 1.0f, 0.5f, 0.15f, 0.03f, rng.Range(2, 4));
            ember->Drag = 0.5f;
            ember->Gravity = -0.2f;
        }
    }

    struct ActorPose
    {
        Vec Root, Right, Up, Forward;
        float HipHeight, Lean, Moving, Crouch, Slide, Run, Prone;
    };

    float SlideAmount(float remaining)
    {
        if (remaining <= 0) return 0;
        return Smooth((SlideTime - remaining) / 0.15f) * Smooth(remaining / 0.3f);
    }

    float ActorFall(const Actor& a)
    {
        if (a.Dead <= 0) return 0;
        float t = Clamp(a.Dead / 0.75f, 0, 1);
        return t * t * (3 - 2 * t);
    }

    ActorPose PoseOf(const Actor& a)
    {
        ActorPose pose;
        Vec f = Normalize(V(a.Facing.X, 0, a.Facing.Z));
        Vec up = V(0, 1, 0);
        float fall = ActorFall(a);
        pose.Root = a.P;
        if (fall > 0)
        {
            float angle = fall * 1.5f;
            if (a.DeathRoll != 0)
            {
                float start = a.DeathStyle == 2 ? 0.35f : 0.12f, length = a.DeathStyle == 2 ? 0.55f : 0.6f;
                float t = Clamp((a.Dead - start) / length, 0, 1), landed = Max(0.0f, a.Dead - start - length);
                float most = a.DeathStyle == 2 ? 0.6f : 1.5f;
                angle = most * t * t + (t >= 1 ? 0.12f * ExpNeg(landed * 8) * Sin(landed * 18) : 0);
                if (a.DeathStyle == 1) angle = -angle;
                float twist = a.DeathTwist * t;
                f = Normalize(Add(Mul(f, Cos(twist)), Mul(Cross(up, f), Sin(twist))));
            }
            Vec turnedUp = Sub(Mul(up, Cos(angle)), Mul(f, Sin(angle)));
            Vec turnedForward = Add(Mul(f, Cos(angle)), Mul(up, Sin(angle)));
            up = turnedUp;
            f = turnedForward;
            if (a.DeathRoll != 0)
            {
                float roll = a.DeathRoll * Smooth(Clamp((a.Dead - (a.DeathStyle == 2 ? 0.3f : 0)) / 0.7f, 0, 1));
                Vec side = Normalize(Cross(up, f));
                up = Normalize(Add(Mul(up, Cos(roll)), Mul(side, Sin(roll))));
            }
            float sink = a.Dead > 3.6f ? (a.Dead - 3.6f) * 0.5f : 0;
            pose.Root = Add(a.P, V(0, 0.13f * fall - sink, 0));
        }
        pose.Right = Normalize(Cross(up, f));
        pose.Up = up;
        pose.Forward = f;
        pose.Moving = a.Dead > 0 ? 0 : Clamp(Length(a.Move) / 4.2f, 0, 1);
        pose.Crouch = a.Dead > 0 ? 0 : a.Crouch;
        pose.Run = a.Dead > 0 ? 0 : Clamp((Length(a.Move) - 3.5f) / 2.5f, 0, 1) * (1 - a.Aim * 0.7f);
        float bob = (Abs(Sin(a.Phase)) - 0.6f) * (0.07f + 0.06f * pose.Run) * pose.Moving;
        pose.HipHeight = Lerp(0.98f, 0.62f, pose.Crouch) + bob - 0.04f * pose.Run;
        if (a.Dead > 0 && a.DeathRoll != 0)
        {
            if (a.DeathStyle == 2) pose.HipHeight -= 0.55f * Smooth(Clamp(a.Dead / 0.35f, 0, 1));
            else pose.HipHeight -= 0.3f * Smooth(Clamp(a.Dead / 0.25f, 0, 1)) * (1 - Smooth(Clamp((a.Dead - 0.4f) / 0.4f, 0, 1)));
        }
        pose.Lean = 0.06f + 0.16f * pose.Moving * (1 - a.Aim * 0.6f) + 0.2f * pose.Run + 0.22f * pose.Crouch - Max(0.0f, a.Hit) * 1.4f;
        pose.Slide = a.Dead > 0 ? 0 : SlideAmount(a.Slide);
        pose.HipHeight = Lerp(pose.HipHeight, 0.36f, pose.Slide);
        pose.Lean = Lerp(pose.Lean, -0.5f, pose.Slide);
        pose.Moving *= 1 - pose.Slide;
        pose.Run *= 1 - pose.Slide;
        pose.Prone = a.Dead > 0 ? 0 : a.Prone;
        pose.HipHeight = Lerp(pose.HipHeight, 0.18f, pose.Prone);
        pose.Lean = Lerp(pose.Lean, 5.5f, pose.Prone);
        pose.Crouch *= 1 - pose.Prone;
        pose.Moving *= 1 - pose.Prone;
        pose.Run *= 1 - pose.Prone;
        return pose;
    }

    const float RifleScale = 0.85f;
    const float RifleLength = (0.42f + 0.67f) * 0.85f;

    void ActorGun(const Actor& a, const ActorPose& pose, Vec& stock, Vec& dir)
    {
        Vec spineUp = Normalize(Mad(pose.Up, pose.Forward, pose.Lean));
        Vec hip = Mad(pose.Root, pose.Up, pose.HipHeight);
        Vec chest = Mad(hip, spineUp, 0.52f);
        float aim = a.Dead > 0 ? 0 : a.Aim;
        float reload = a.Reload > 0 && a.Dead <= 0 ? 1.0f : 0.0f;
        float pitch = Lerp(-0.55f, a.AimPitch, aim) - reload * 0.3f;
        float across = Lerp(-0.5f, 0.0f, aim) - reload * 0.25f;
        float run = pose.Run * (1 - aim);
        across += Sin(a.Phase) * 0.12f * run;
        pitch += Abs(Sin(a.Phase)) * 0.08f * run;
        dir = Normalize(Add(Add(Mul(pose.Forward, Cos(pitch)), Mul(pose.Up, Sin(pitch))), Mul(pose.Right, across)));
        stock = Add(Add(chest, Mul(pose.Right, Lerp(0.18f, 0.12f, aim) + Sin(a.Phase) * 0.03f * run)), Mul(spineUp, Lerp(-0.12f, 0.08f, aim)));
        stock = Mad(stock, pose.Forward, Lerp(0.12f, 0.06f, aim));
    }

    Vec ActorChest(const Actor& a)
    {
        Vec stand = Add(a.P, V(0, Lerp(1.38f, 0.98f, a.Crouch), 0));
        if (a.Prone <= 0.01f) return stand;
        Vec f = Normalize(V(a.Facing.X, 0, a.Facing.Z));
        return LerpVec(stand, Add(Mad(a.P, f, 0.45f), V(0, 0.25f, 0)), a.Prone);
    }
    Vec ActorHead(const Actor& a)
    {
        Vec stand = Add(a.P, V(0, Lerp(1.86f, 1.42f, a.Crouch), 0));
        if (a.Prone <= 0.01f) return stand;
        Vec f = Normalize(V(a.Facing.X, 0, a.Facing.Z));
        return LerpVec(stand, Add(Mad(a.P, f, 0.88f), V(0, 0.32f, 0)), a.Prone);
    }

    void DrawArm(Bench& b, Vec shoulder, Vec hand, Vec bendDir, float r, float g, float bl, float gr, float gg, float gb, bool band, float br, float bgc, float bb, bool detail, int32_t camo)
    {
        const float upper = 0.33f, fore = 0.31f;
        Vec reach = Sub(hand, shoulder);
        float distance = Length(reach);
        if (distance > upper + fore - 0.01f) { hand = Mad(shoulder, reach, (upper + fore - 0.01f) / distance); distance = upper + fore - 0.01f; }
        float along = (upper * upper - fore * fore + distance * distance) / (2 * Max(distance, 0.01f));
        float out = Sqrt(Max(0.0f, upper * upper - along * along));
        Vec axis = distance > 1e-4f ? Mul(reach, 1.0f / distance) : V(0, -1, 0);
        Vec bend = Normalize(Sub(bendDir, Mul(axis, Dot(bendDir, axis))));
        Vec elbow = Add(Mad(shoulder, axis, along), Mul(bend, out));
        Vec side = Normalize(Cross(axis, bend));
        Surface(Dynamic(b, Place(shoulder, V(0.19f, 0.19f, 0.19f)), r, g, bl, MeshSphere), camo, 3);
        Surface(Dynamic(b, Segment(shoulder, Mad(shoulder, Sub(elbow, shoulder), 0.55f), 0.15f, 0.15f, side), r, g, bl, MeshCylinder), camo, 3);
        Surface(Dynamic(b, Segment(Mad(shoulder, Sub(elbow, shoulder), 0.5f), elbow, 0.13f, 0.13f, side), r, g, bl, MeshCylinder), camo, 3);
        if (band) Glow(Dynamic(b, Segment(Mad(shoulder, Sub(elbow, shoulder), 0.3f), Mad(shoulder, Sub(elbow, shoulder), 0.5f), 0.16f, 0.16f, side), br, bgc, bb, MeshCylinder), 0.12f);
        Dynamic(b, Place(elbow, V(0.14f, 0.14f, 0.14f)), r * 0.95f, g * 0.95f, bl * 0.95f, MeshSphere);
        if (detail) Shiny(Dynamic(b, Orient(side, Normalize(Sub(elbow, shoulder)), Cross(side, Normalize(Sub(elbow, shoulder))), Mad(elbow, bend, 0.05f), V(0.12f, 0.1f, 0.05f)), 0.1f, 0.1f, 0.09f, MeshSphere), 0.6f);
        Surface(Dynamic(b, Segment(elbow, hand, 0.12f, 0.11f, side), r * 0.95f, g * 0.95f, bl * 0.95f, MeshCylinder), camo, 3);
        if (!detail)
        {
            Dynamic(b, Place(hand, V(0.11f, 0.12f, 0.11f)), gr, gg, gb, MeshSphere);
            return;
        }
        Vec foreDir = Normalize(Sub(hand, elbow));
        Surface(Dynamic(b, Segment(Mad(hand, foreDir, -0.09f), Mad(hand, foreDir, -0.05f), 0.13f, 0.13f, side), r * 0.8f, g * 0.8f, bl * 0.8f, MeshCylinder), camo, 3);
        Dynamic(b, Orient(side, foreDir, Cross(side, foreDir), Mad(hand, foreDir, 0.0f), V(0.1f, 0.11f, 0.06f)), gr, gg, gb, MeshSphere);
        for (int k = 0; k < 4; k++)
        {
            Vec root = Add(Mad(hand, foreDir, 0.045f), Mul(side, (k - 1.5f) * 0.02f));
            Vec tip = Add(Add(Mad(root, foreDir, 0.05f), Mul(bend, -0.035f)), V(0, 0, 0));
            Dynamic(b, Segment(root, tip, 0.022f, 0.022f, side), gr * 0.9f, gg * 0.9f, gb * 0.9f, MeshCylinder);
        }
        Dynamic(b, Segment(Add(Mad(hand, foreDir, -0.01f), Mul(side, 0.045f)), Add(Add(Mad(hand, foreDir, 0.05f), Mul(side, 0.065f)), Mul(bend, -0.03f)), 0.026f, 0.026f, foreDir), gr, gg, gb, MeshCylinder);
    }

    struct RifleFrame
    {
        Vec Base, R, U, F;
        float K;
    };

    Vec RifleAt(const RifleFrame& g, float x, float y, float z)
    {
        return Add(Add(Add(g.Base, Mul(g.R, x * g.K)), Mul(g.U, y * g.K)), Mul(g.F, z * g.K));
    }

    DrawItem* RifleBox(Bench& b, const RifleFrame& g, float x, float y, float z, float sx, float sy, float sz, float r, float gr, float bl)
    {
        return Dynamic(b, Orient(g.R, g.U, g.F, RifleAt(g, x, y, z), V(sx * g.K, sy * g.K, sz * g.K)), r, gr, bl);
    }

    DrawItem* RifleRod(Bench& b, const RifleFrame& g, float x0, float y0, float z0, float x1, float y1, float z1, float tx, float tz, float r, float gr, float bl, int32_t mesh)
    {
        return Dynamic(b, Segment(RifleAt(g, x0, y0, z0), RifleAt(g, x1, y1, z1), tx * g.K, tz * g.K, g.R), r, gr, bl, mesh);
    }

    struct GunFinish
    {
        float R, G, B, Metal, Gloss;
    };

    const GunFinish FinishAnodized = { 0.05f, 0.05f, 0.055f, 0.45f, 0.95f };
    const GunFinish FinishSteel = { 0.075f, 0.075f, 0.08f, 0.85f, 1.35f };
    const GunFinish FinishPolymer = { 0.055f, 0.055f, 0.058f, 0, 0.45f };
    const GunFinish FinishTan = { 0.36f, 0.29f, 0.2f, 0, 0.4f };
    const GunFinish FinishRubber = { 0.03f, 0.03f, 0.03f, 0, 0.1f };
    const GunFinish FinishSlot = { 0.012f, 0.012f, 0.014f, 0, 0.2f };
    const GunFinish FinishBrass = { 0.62f, 0.45f, 0.18f, 1.0f, 1.5f };

    bool GunLift = false;
    bool HideViewModel = false;
    const GunFinish LiftAnodized = { 0.13f, 0.135f, 0.15f, 0.5f, 1.05f };
    const GunFinish LiftSteel = { 0.21f, 0.21f, 0.22f, 0.9f, 1.4f };
    const GunFinish LiftPolymer = { 0.1f, 0.1f, 0.1f, 0, 0.55f };
    const GunFinish LiftRubber = { 0.06f, 0.06f, 0.06f, 0, 0.15f };

    DrawItem* Finish(DrawItem* item, const GunFinish& base)
    {
        if (!item) return item;
        const GunFinish& f = !GunLift ? base : &base == &FinishAnodized ? LiftAnodized : &base == &FinishSteel ? LiftSteel
            : &base == &FinishPolymer ? LiftPolymer : &base == &FinishRubber ? LiftRubber : base;
        item->Color[0] = f.R; item->Color[1] = f.G; item->Color[2] = f.B;
        Metal(item, f.Metal, f.Gloss);
        return item;
    }

    DrawItem* GunBox(Bench& b, const RifleFrame& g, float x, float y, float z, float sx, float sy, float sz, const GunFinish& f)
    {
        return Finish(RifleBox(b, g, x, y, z, sx, sy, sz, f.R, f.G, f.B), f);
    }

    DrawItem* GunRod(Bench& b, const RifleFrame& g, float x0, float y0, float z0, float x1, float y1, float z1, float tx, float tz, const GunFinish& f, int32_t mesh = MeshCylinder)
    {
        return Finish(RifleRod(b, g, x0, y0, z0, x1, y1, z1, tx, tz, f.R, f.G, f.B, mesh), f);
    }

    void GunRail(Bench& b, const RifleFrame& g, float y, float from, float to, float width)
    {
        GunBox(b, g, 0, y, (from + to) * 0.5f, width, 0.008f, to - from, FinishAnodized);
        for (float z = from + 0.005f; z < to - 0.004f; z += 0.0105f)
            GunBox(b, g, 0, y + 0.0065f, z, width + 0.006f, 0.005f, 0.0052f, FinishAnodized);
    }

    void DrawRifle(Bench& b, const RifleFrame& g, int32_t lod, bool magOn, Vec magShift, bool tan)
    {
        const GunFinish& furniture = tan ? FinishTan : FinishPolymer;
        Surface(GunBox(b, g, 0, 0.025f, -0.02f, 0.056f, 0.05f, 0.27f, FinishAnodized), MaterialConcrete, 45);
        Surface(GunBox(b, g, 0, -0.022f, -0.045f, 0.05f, 0.044f, 0.2f, FinishAnodized), MaterialConcrete, 45);
        Surface(GunRod(b, g, 0, 0.018f, 0.11f, 0, 0.018f, 0.42f, 0.074f, 0.07f, FinishAnodized), MaterialConcrete, 45);
        GunRod(b, g, 0, 0.015f, 0.42f, 0, 0.015f, 0.63f, 0.024f, 0.024f, FinishSteel);
        GunRod(b, g, 0, 0.015f, 0.62f, 0, 0.015f, 0.69f, 0.034f, 0.034f, FinishSteel);
        Surface(GunRod(b, g, 0, -0.045f, -0.095f, 0, -0.178f, -0.138f, 0.032f, 0.052f, furniture, MeshCube), MaterialConcrete, 70);
        GunRod(b, g, 0, 0.012f, -0.15f, 0, 0.012f, -0.37f, 0.03f, 0.03f, FinishAnodized);
        Surface(GunBox(b, g, 0, 0.012f, -0.315f, 0.046f, 0.05f, 0.13f, furniture), MaterialConcrete, 70);
        Surface(GunRod(b, g, 0, -0.02f, -0.255f, 0, -0.04f, -0.378f, 0.044f, 0.045f, furniture, MeshCube), MaterialConcrete, 70);
        GunBox(b, g, 0, -0.012f, -0.385f, 0.05f, 0.11f, 0.022f, FinishRubber);
        if (magOn && lod == 2 && (b.Config.Flags & FlagInteractive))
        {
            RifleFrame drum = g;
            drum.Base = Add(g.Base, magShift);
            GunBox(b, drum, 0, -0.096f, 0.04f, 0.052f, 0.065f, 0.078f, FinishPolymer);
            GunRod(b, drum, 0, -0.16f, -0.008f, 0, -0.16f, 0.114f, 0.166f, 0.166f, FinishPolymer);
            GunRod(b, drum, 0, -0.16f, -0.014f, 0, -0.16f, 0.0f, 0.173f, 0.173f, FinishRubber);
            GunRod(b, drum, 0, -0.16f, -0.018f, 0, -0.16f, -0.014f, 0.13f, 0.13f, FinishAnodized);
            GunRod(b, drum, 0, -0.16f, -0.022f, 0, -0.16f, -0.018f, 0.045f, 0.045f, FinishTan);
            for (int i = 0; i < 12; i++)
            {
                float a = i * Pi / 6;
                GunBox(b, drum, Cos(a) * 0.078f, -0.16f + Sin(a) * 0.078f, 0.055f, 0.014f, 0.014f, 0.106f, FinishAnodized);
            }
        }
        else if (magOn)
        {
            Vec m0 = Add(RifleAt(g, 0, -0.065f, 0.035f), magShift), m1 = Add(RifleAt(g, 0, -0.16f, 0.055f), magShift), m2 = Add(RifleAt(g, 0, -0.245f, 0.1f), magShift);
            Finish(Dynamic(b, Segment(m0, m1, 0.03f * g.K, 0.074f * g.K, g.R), 0, 0, 0), FinishPolymer);
            Finish(Dynamic(b, Segment(m1, m2, 0.03f * g.K, 0.07f * g.K, g.R), 0, 0, 0), FinishPolymer);
            if (lod > 0) Finish(Dynamic(b, Segment(m2, Mad(m2, Normalize(Sub(m2, m1)), 0.014f * g.K), 0.036f * g.K, 0.08f * g.K, g.R), 0, 0, 0), FinishRubber);
        }
        if (lod == 0) return;
        GunBox(b, g, 0, -0.06f, 0.035f, 0.054f, 0.035f, 0.085f, FinishAnodized);
        GunBox(b, g, 0, -0.086f, -0.045f, 0.012f, 0.006f, 0.08f, FinishAnodized);
        GunRod(b, g, 0, -0.05f, -0.05f, 0, -0.072f, -0.042f, 0.005f, 0.006f, FinishSteel, MeshCube);
        if (lod == 1)
        {
            GunBox(b, g, 0, 0.059f, 0.12f, 0.03f, 0.014f, 0.54f, FinishAnodized);
        }
        else
        {
            GunRail(b, g, 0.055f, -0.15f, 0.41f, 0.024f);
        }
        GunBox(b, g, 0, 0.072f, -0.025f, 0.036f, 0.014f, 0.07f, FinishAnodized);
        GunBox(b, g, 0, 0.087f, -0.035f, 0.044f, 0.02f, 0.06f, FinishPolymer);
        for (int side = -1; side <= 1; side += 2)
            GunBox(b, g, side * 0.023f, 0.113f, -0.022f, 0.006f, 0.052f, 0.078f, FinishAnodized);
        GunBox(b, g, 0, 0.141f, -0.022f, 0.052f, 0.006f, 0.078f, FinishAnodized);
        GunBox(b, g, 0, 0.078f, 0.385f, 0.018f, 0.03f, 0.018f, FinishAnodized);
        GunBox(b, g, 0, 0.052f, -0.162f, 0.05f, 0.012f, 0.026f, FinishAnodized);
        if (lod == 1) return;

        GunBox(b, g, 0.0285f, 0.022f, 0.005f, 0.003f, 0.024f, 0.075f, FinishPolymer);
        GunBox(b, g, 0.0295f, 0.022f, 0.005f, 0.002f, 0.003f, 0.07f, FinishSteel);
        GunRod(b, g, 0.028f, 0.034f, -0.075f, 0.04f, 0.034f, -0.095f, 0.017f, 0.017f, FinishAnodized);
        GunRod(b, g, 0.035f, 0.034f, -0.091f, 0.043f, 0.034f, -0.1f, 0.019f, 0.019f, FinishSteel);
        GunBox(b, g, 0.0265f, -0.035f, 0.0f, 0.006f, 0.012f, 0.012f, FinishSteel);
        GunBox(b, g, -0.027f, -0.025f, 0.0f, 0.004f, 0.022f, 0.012f, FinishAnodized);
        GunBox(b, g, -0.028f, -0.02f, -0.075f, 0.005f, 0.008f, 0.024f, FinishSteel);
        Surface(GunRod(b, g, 0, -0.07f, -0.085f, 0, -0.16f, -0.112f, 0.03f, 0.012f, furniture, MeshCube), MaterialConcrete, 70);
        GunBox(b, g, 0, -0.168f, -0.137f, 0.034f, 0.01f, 0.058f, furniture);
        GunBox(b, g, 0, -0.07f, -0.005f, 0.01f, 0.03f, 0.008f, FinishAnodized);
        GunBox(b, g, 0, -0.072f, -0.085f, 0.01f, 0.025f, 0.008f, FinishAnodized);
        GunBox(b, g, 0, 0.052f, -0.178f, 0.07f, 0.012f, 0.012f, FinishAnodized);
        GunRod(b, g, 0, 0.012f, -0.15f, 0, 0.012f, -0.165f, 0.038f, 0.038f, FinishSteel);
        Surface(GunBox(b, g, 0, 0.038f, -0.305f, 0.04f, 0.018f, 0.12f, furniture), MaterialConcrete, 70);
        Surface(GunRod(b, g, 0, -0.04f, -0.26f, 0, -0.06f, -0.375f, 0.04f, 0.035f, furniture, MeshCube), MaterialConcrete, 70);
        GunBox(b, g, 0, 0.0f, -0.25f, 0.05f, 0.03f, 0.012f, FinishSteel);
        for (int k = 0; k < 5; k++)
        {
            float z = 0.15f + k * 0.055f;
            for (int side = -1; side <= 1; side += 2)
                GunBox(b, g, side * 0.0365f, 0.018f, z, 0.004f, 0.012f, 0.032f, FinishSlot);
            GunBox(b, g, 0, -0.017f, z, 0.012f, 0.004f, 0.032f, FinishSlot);
        }
        GunRod(b, g, 0, 0.018f, 0.415f, 0, 0.018f, 0.425f, 0.068f, 0.066f, FinishAnodized);
        GunBox(b, g, 0, 0.022f, 0.45f, 0.03f, 0.03f, 0.03f, FinishSteel);
        for (int k = 0; k < 3; k++)
        {
            float angle = k * (2 * Pi / 3) + Pi * 0.5f;
            GunBox(b, g, Cos(angle) * 0.0165f, 0.015f + Sin(angle) * 0.0165f, 0.665f, 0.007f, 0.007f, 0.045f, FinishSlot);
        }
        GunRod(b, g, 0.026f, 0.09f, -0.03f, 0.036f, 0.09f, -0.03f, 0.016f, 0.016f, FinishAnodized);
        GunBox(b, g, 0, 0.087f, 0.012f, 0.034f, 0.014f, 0.02f, FinishPolymer);
        GunRod(b, g, 0.05f, 0.012f, 0.3f, 0.05f, 0.012f, 0.4f, 0.03f, 0.03f, FinishAnodized);
        GunRod(b, g, 0.05f, 0.012f, 0.395f, 0.05f, 0.012f, 0.41f, 0.036f, 0.036f, FinishAnodized);
        Glow(Finish(GunRod(b, g, 0.05f, 0.012f, 0.409f, 0.05f, 0.012f, 0.412f, 0.03f, 0.03f, FinishSteel), FinishSteel), 0.25f);
        GunBox(b, g, 0.036f, 0.012f, 0.35f, 0.012f, 0.014f, 0.03f, FinishAnodized);
        GunBox(b, g, 0, 0.075f, 0.33f, 0.03f, 0.022f, 0.06f, FinishPolymer);
        Glow(Finish(GunRod(b, g, -0.007f, 0.075f, 0.36f, -0.007f, 0.075f, 0.362f, 0.008f, 0.008f, FinishSteel), FinishSteel), 0.6f);
        GunBox(b, g, 0, 0.069f, -0.135f, 0.026f, 0.01f, 0.03f, FinishAnodized);
        GunBox(b, g, 0, 0.076f, -0.14f, 0.022f, 0.006f, 0.02f, FinishAnodized);
        for (int side = -1; side <= 1; side += 2)
        {
            GunRod(b, g, side * 0.024f, -0.012f, 0.05f, side * 0.028f, -0.012f, 0.05f, 0.01f, 0.01f, FinishSteel);
            GunRod(b, g, side * 0.024f, -0.012f, -0.115f, side * 0.028f, -0.012f, -0.115f, 0.01f, 0.01f, FinishSteel);
        }
        Finish(GunBox(b, g, 0.0262f, 0.022f, 0.0f, 0.002f, 0.016f, 0.055f, FinishSteel), FinishSteel);
        GunBox(b, g, 0.03f, 0.033f, -0.04f, 0.008f, 0.014f, 0.02f, FinishAnodized);
        for (int side = -1; side <= 1; side += 2)
            Surface(GunBox(b, g, side * 0.035f, 0.018f, 0.2f, 0.006f, 0.02f, 0.07f, FinishPolymer), MaterialConcrete, 70);
        if (magOn && !(b.Config.Flags & FlagInteractive))
            for (int k = 0; k < 3; k++)
            {
                Vec a = Add(RifleAt(g, 0.0155f, -0.09f - k * 0.045f, 0.04f + k * 0.015f), magShift);
                Vec c = Add(RifleAt(g, 0.0155f, -0.105f - k * 0.045f, 0.045f + k * 0.017f), magShift);
                Finish(Dynamic(b, Segment(a, c, 0.002f, 0.05f, g.R), 0, 0, 0), FinishRubber);
            }
    }

    void DrawScar(Bench& b, const RifleFrame& g, bool magOn, Vec magShift)
    {
        const GunFinish sand = { 0.58f, 0.43f, 0.25f, 0.38f, 0.72f };
        const GunFinish bronze = { 0.34f, 0.225f, 0.13f, 0.55f, 0.8f };
        GunBox(b, g, 0, 0.015f, 0.105f, 0.071f, 0.083f, 0.59f, sand);
        GunBox(b, g, 0, -0.042f, -0.025f, 0.062f, 0.058f, 0.255f, FinishTan);
        GunBox(b, g, 0, 0.006f, -0.198f, 0.074f, 0.095f, 0.032f, bronze);
        GunBox(b, g, 0, 0.012f, -0.297f, 0.061f, 0.073f, 0.18f, FinishTan);
        GunBox(b, g, 0, 0.046f, -0.292f, 0.056f, 0.025f, 0.136f, sand);
        GunRod(b, g, 0, -0.03f, -0.225f, 0, -0.068f, -0.386f, 0.056f, 0.063f, FinishTan, MeshCube);
        GunBox(b, g, 0, -0.014f, -0.397f, 0.067f, 0.148f, 0.026f, FinishRubber);
        GunRod(b, g, 0, -0.042f, -0.092f, 0, -0.173f, -0.13f, 0.043f, 0.06f, FinishPolymer, MeshCube);
        GunRod(b, g, 0, 0.015f, 0.4f, 0, 0.015f, 0.69f, 0.032f, 0.032f, FinishSteel);
        GunRod(b, g, 0, 0.015f, 0.59f, 0, 0.015f, 0.695f, 0.05f, 0.05f, FinishAnodized);
        GunRail(b, g, 0.058f, -0.18f, 0.395f, 0.029f);
        for (int side = -1; side <= 1; side += 2)
        {
            GunBox(b, g, side * 0.036f, 0.027f, 0.025f, 0.005f, 0.011f, 0.26f, FinishSlot);
            GunBox(b, g, side * 0.037f, 0.003f, 0.29f, 0.012f, 0.032f, 0.198f, bronze);
            for (int i = 0; i < 6; i++)
                GunBox(b, g, side * 0.037f, 0.034f, 0.19f + 0.034f * i, 0.004f, 0.011f, 0.022f, FinishSlot);
        }
        GunBox(b, g, -0.054f, 0.014f, 0.32f, 0.038f, 0.044f, 0.113f, FinishPolymer);
        GunRod(b, g, -0.054f, 0.014f, 0.376f, -0.054f, 0.014f, 0.398f, 0.034f, 0.034f, FinishSteel);
        GunRod(b, g, 0, -0.02f, 0.25f, 0, -0.117f, 0.23f, 0.043f, 0.046f, FinishPolymer);
        GunBox(b, g, 0, 0.08f, 0.004f, 0.051f, 0.03f, 0.145f, FinishAnodized);
        GunRod(b, g, 0, 0.115f, -0.097f, 0, 0.115f, 0.122f, 0.064f, 0.064f, FinishPolymer);
        GunRod(b, g, 0, 0.115f, -0.104f, 0, 0.115f, -0.075f, 0.074f, 0.074f, FinishRubber);
        GunRod(b, g, 0, 0.115f, -0.106f, 0, 0.115f, -0.104f, 0.058f, 0.058f, { 0.09f, 0.17f, 0.22f, 0.82f, 2 });
        GunRod(b, g, 0, 0.115f, 0.065f, 0, 0.115f, 0.138f, 0.081f, 0.081f, bronze);
        GunRod(b, g, 0, 0.14f, 0, 0, 0.162f, 0, 0.032f, 0.032f, FinishSteel);
        if (magOn)
        {
            RifleFrame mag = g;
            mag.Base = Add(g.Base, magShift);
            GunBox(b, mag, 0, -0.131f, 0.043f, 0.048f, 0.142f, 0.094f, FinishAnodized);
            GunBox(b, mag, 0, -0.205f, 0.043f, 0.055f, 0.012f, 0.103f, FinishRubber);
        }
    }

    void DrawShotgun(Bench& b, const RifleFrame& g, float pump)
    {
        const GunFinish shellRed = { 0.72f, 0.12f, 0.1f, 0.45f, 0.8f };
        GunBox(b, g, 0, 0.016f, -0.01f, 0.056f, 0.068f, 0.25f, FinishAnodized);
        GunRod(b, g, 0, 0.026f, 0.11f, 0, 0.026f, 0.69f, 0.032f, 0.032f, FinishSteel);
        GunRod(b, g, 0, -0.016f, 0.11f, 0, -0.016f, 0.64f, 0.030f, 0.030f, FinishAnodized);
        GunRod(b, g, 0, -0.016f, 0.64f, 0, -0.016f, 0.665f, 0.034f, 0.034f, FinishSteel);
        GunBox(b, g, 0, 0.006f, 0.56f, 0.038f, 0.058f, 0.024f, FinishSteel);
        GunRod(b, g, 0, 0.032f, 0.14f, 0, 0.032f, 0.52f, 0.040f, 0.040f, FinishPolymer);
        for (int i = 0; i < 7; ++i)
            GunBox(b, g, 0, 0.052f, 0.17f + i * 0.048f, 0.018f, 0.005f, 0.026f, FinishSlot);
        float slideZ = 0.28f - pump * 0.095f;
        GunRod(b, g, 0, -0.018f, slideZ - 0.11f, 0, -0.018f, slideZ + 0.11f, 0.064f, 0.064f, FinishPolymer);
        for (int i = 0; i < 6; ++i)
            GunRod(b, g, 0, -0.018f, slideZ - 0.09f + i * 0.035f, 0, -0.018f, slideZ - 0.078f + i * 0.035f, 0.069f, 0.069f, FinishRubber);
        GunRail(b, g, 0.053f, -0.11f, 0.10f, 0.022f);
        GunRod(b, g, 0, 0.072f, -0.085f, 0, 0.072f, -0.075f, 0.024f, 0.024f, FinishSteel);
        GunBox(b, g, 0, 0.062f, 0.675f, 0.012f, 0.028f, 0.018f, FinishSteel);
        Glow(GunBox(b, g, 0, 0.075f, 0.675f, 0.006f, 0.006f, 0.012f, FinishPolymer), 1.4f);
        GunRod(b, g, 0, -0.042f, -0.095f, 0, -0.172f, -0.135f, 0.038f, 0.054f, FinishPolymer, MeshCube);
        GunRod(b, g, 0, 0.004f, -0.13f, 0, -0.025f, -0.38f, 0.052f, 0.088f, FinishPolymer, MeshCube);
        GunBox(b, g, 0, -0.025f, -0.392f, 0.056f, 0.132f, 0.024f, FinishRubber);
        GunBox(b, g, -0.031f, 0.014f, -0.01f, 0.008f, 0.052f, 0.135f, FinishPolymer);
        for (int i = 0; i < 4; ++i)
        {
            float sz = -0.055f + i * 0.03f;
            GunRod(b, g, -0.038f, -0.012f, sz, -0.038f, 0.036f, sz, 0.018f, 0.018f, shellRed);
            GunRod(b, g, -0.038f, 0.036f, sz, -0.038f, 0.048f, sz, 0.019f, 0.019f, FinishBrass);
        }
    }

    void DrawLmg(Bench& b, const RifleFrame& g, bool magOn, Vec magShift)
    {
        const GunFinish olive = { 0.25f, 0.30f, 0.20f, 0.42f, 0.85f };
        GunBox(b, g, 0, 0.018f, 0.04f, 0.074f, 0.082f, 0.38f, FinishAnodized);
        GunBox(b, g, 0, 0.064f, 0.01f, 0.068f, 0.022f, 0.26f, FinishSteel);
        GunRail(b, g, 0.078f, -0.10f, 0.11f, 0.026f);
        GunRod(b, g, 0, 0.028f, 0.23f, 0, 0.028f, 0.72f, 0.034f, 0.030f, FinishSteel);
        GunRod(b, g, 0, -0.016f, 0.23f, 0, -0.016f, 0.56f, 0.034f, 0.034f, FinishAnodized);
        GunBox(b, g, 0, 0.008f, 0.31f, 0.082f, 0.074f, 0.22f, FinishPolymer);
        for (int i = 0; i < 5; ++i)
            GunBox(b, g, 0, 0.048f, 0.23f + i * 0.038f, 0.064f, 0.006f, 0.02f, FinishSlot);
        GunRod(b, g, 0.032f, 0.062f, 0.25f, 0.052f, 0.112f, 0.25f, 0.012f, 0.012f, FinishSteel);
        GunRod(b, g, 0.052f, 0.112f, 0.21f, 0.052f, 0.112f, 0.30f, 0.022f, 0.022f, FinishPolymer);
        for (int side = -1; side <= 1; side += 2)
            GunRod(b, g, side * 0.034f, -0.042f, 0.52f, side * 0.038f, -0.046f, 0.24f, 0.015f, 0.015f, FinishSteel);
        GunRod(b, g, 0, 0.028f, 0.69f, 0, 0.028f, 0.745f, 0.042f, 0.042f, FinishAnodized);
        GunBox(b, g, 0, 0.072f, 0.65f, 0.022f, 0.038f, 0.02f, FinishSteel);
        GunBox(b, g, 0, 0.095f, -0.10f, 0.034f, 0.028f, 0.026f, FinishSteel);
        GunRod(b, g, 0, -0.044f, -0.095f, 0, -0.175f, -0.132f, 0.040f, 0.056f, FinishPolymer, MeshCube);
        GunBox(b, g, 0, 0.008f, -0.275f, 0.056f, 0.088f, 0.23f, FinishPolymer);
        GunBox(b, g, 0, -0.012f, -0.395f, 0.062f, 0.135f, 0.024f, FinishRubber);
        if (magOn)
        {
            RifleFrame box = g;
            box.Base = Add(g.Base, magShift);
            GunBox(b, box, -0.012f, -0.135f, 0.045f, 0.135f, 0.145f, 0.115f, olive);
            GunBox(b, box, -0.012f, -0.075f, 0.045f, 0.140f, 0.018f, 0.120f, FinishPolymer);
            for (int i = 0; i < 6; ++i)
            {
                float t = i / 5.0f;
                GunRod(b, box, -0.068f + t * 0.026f, -0.06f + t * 0.105f, 0.025f, -0.022f + t * 0.016f, -0.055f + t * 0.105f, 0.065f, 0.011f, 0.008f, FinishBrass);
            }
        }
    }

    void DrawEmRifle(Bench& b, const RifleFrame& g, bool magOn, Vec magShift)
    {
        const GunFinish whiteLab = { 0.74f, 0.78f, 0.82f, 0.35f, 0.45f };
        const GunFinish copper = { 0.72f, 0.42f, 0.18f, 0.75f, 0.3f };
        GunBox(b, g, 0, 0.016f, -0.04f, 0.068f, 0.078f, 0.34f, whiteLab);
        GunBox(b, g, 0, -0.032f, 0.02f, 0.058f, 0.048f, 0.28f, FinishAnodized);
        GunBox(b, g, 0, 0.042f, 0.40f, 0.048f, 0.022f, 0.56f, FinishAnodized);
        GunBox(b, g, 0, -0.008f, 0.38f, 0.052f, 0.024f, 0.52f, whiteLab);
        for (int side = -1; side <= 1; side += 2)
            GunBox(b, g, side * 0.018f, 0.017f, 0.40f, 0.008f, 0.012f, 0.54f, copper);
        float pulse = 0.85f + 0.25f * Sin(b.Time * 7.5f);
        for (int i = 0; i < 6; ++i)
        {
            float cz = 0.16f + i * 0.082f;
            DrawItem* coil = Dynamic(b, Orient(g.R, g.U, g.F, RifleAt(g, 0, 0.017f, cz), V(0.056f * g.K, 0.036f * g.K, 0.024f * g.K)), 0.12f, 0.86f, 1.0f);
            Glow(coil, 1.6f * pulse);
        }
        GunBox(b, g, 0, 0.092f, -0.01f, 0.062f, 0.056f, 0.18f, FinishAnodized);
        GunBox(b, g, 0, 0.094f, -0.01f, 0.066f, 0.032f, 0.12f, whiteLab);
        DrawItem* lens = Dynamic(b, Orient(g.R, g.U, g.F, RifleAt(g, 0, 0.092f, -0.102f), V(0.046f * g.K, 0.036f * g.K, 0.005f * g.K)), 0.1f, 0.85f, 1.0f);
        Glow(lens, 0.9f);
        GunRod(b, g, 0, -0.042f, -0.095f, 0, -0.174f, -0.132f, 0.038f, 0.054f, FinishPolymer, MeshCube);
        GunBox(b, g, 0, 0.006f, -0.285f, 0.064f, 0.092f, 0.20f, whiteLab);
        GunBox(b, g, 0, -0.012f, -0.392f, 0.066f, 0.138f, 0.024f, FinishRubber);
        if (magOn)
        {
            RifleFrame cell = g;
            cell.Base = Add(g.Base, magShift);
            GunBox(b, cell, 0, -0.125f, 0.045f, 0.046f, 0.135f, 0.088f, FinishAnodized);
            DrawItem* bar = Dynamic(b, Orient(cell.R, cell.U, cell.F, RifleAt(cell, 0, -0.125f, 0.045f), V(0.050f * cell.K, 0.095f * cell.K, 0.022f * cell.K)), 0.15f, 0.9f, 1.0f);
            Glow(bar, 1.3f);
        }
    }

    void DrawLeg(Bench& b, const Actor& a, const ActorPose& pose, Vec hip, int side, float forwardShare, float sideShare,
        float pr, float pg, float pb, int32_t camo, bool detail)
    {
        Vec up = pose.Up, f = pose.Forward, r = pose.Right;
        float phase = a.Phase + (side > 0 ? 0 : Pi);
        float moving = pose.Moving, crouch = pose.Crouch;
        float swing = Sin(phase) * (0.8f + 0.25f * pose.Run) * moving;
        float lift = Max(0.0f, Sin(phase + 1.35f)) * (1 + 0.45f * pose.Run);
        float kneel = side > 0 ? 1.0f : 0.55f;
        float thigh = swing * forwardShare + crouch * 1.05f * kneel - crouch * (side > 0 ? 0.0f : 0.35f);
        float bend = (0.1f + lift * 1.4f) * moving + 0.06f + crouch * (side > 0 ? 1.95f : 1.25f);
        float lateral = swing * sideShare * 0.7f;
        if (pose.Slide > 0)
        {
            thigh = Lerp(thigh, side > 0 ? 1.45f : 0.8f, pose.Slide);
            bend = Lerp(bend, side > 0 ? 0.12f : 2.35f, pose.Slide);
            lateral *= 1 - pose.Slide;
        }
        if (a.Dead > 0 && a.DeathRoll != 0)
        {
            float k = Clamp(a.Dead / 0.6f, 0, 1);
            thigh = Lerp(thigh, side > 0 ? 0.5f + a.DeathTwist : 0.15f - a.DeathRoll * 0.5f, k);
            bend = Lerp(bend, side > 0 ? 0.9f + Abs(a.DeathRoll) : 0.25f + Abs(a.DeathTwist), k);
            lateral = Lerp(lateral, side * (0.15f + Abs(a.DeathRoll) * 0.3f), k);
        }
        if (pose.Prone > 0)
        {
            thigh = Lerp(thigh, -1.5f, pose.Prone);
            bend = Lerp(bend, 0.08f, pose.Prone);
            lateral = Lerp(lateral, side * 0.12f, pose.Prone);
        }
        Vec hipJoint = Mad(hip, r, side * 0.13f);
        Vec thighDir = Normalize(Add(Add(Mul(up, -Cos(thigh)), Mul(f, Sin(thigh))), Mul(r, Sin(lateral) + side * 0.035f)));
        Vec knee = Mad(hipJoint, thighDir, 0.47f);
        float shinAngle = thigh - bend;
        Vec shinDir = Normalize(Add(Add(Mul(up, -Cos(shinAngle)), Mul(f, Sin(shinAngle))), Mul(r, Sin(lateral))));
        Vec ankle = Mad(knee, shinDir, 0.45f);
        Surface(Dynamic(b, Segment(hipJoint, knee, 0.21f, 0.22f, r), pr, pg, pb, MeshCylinder), camo, 3);
        Vec kneeFront = Normalize(Sub(Mul(f, Cos(thigh - bend * 0.5f)), Mul(up, Sin(thigh - bend * 0.5f) * 0.3f)));
        Shiny(Dynamic(b, Orient(r, Normalize(Sub(knee, hipJoint)), Cross(r, Normalize(Sub(knee, hipJoint))), Mad(knee, kneeFront, 0.07f), V(0.15f, 0.15f, 0.08f)), 0.11f, 0.11f, 0.1f, MeshSphere), 0.6f);
        Surface(Dynamic(b, Segment(knee, Mad(knee, shinDir, 0.3f), 0.17f, 0.17f, r), pr * 0.95f, pg * 0.95f, pb * 0.95f, MeshCylinder), camo, 3);
        if (detail)
        {
            Vec pocket = Add(Mad(hipJoint, thighDir, 0.25f), Mul(r, side * 0.1f));
            Surface(Dynamic(b, Orient(r, thighDir, Cross(r, thighDir), pocket, V(0.05f, 0.17f, 0.14f)), pr * 0.9f, pg * 0.9f, pb * 0.9f), camo, 3);
        }
        Surface(Dynamic(b, Segment(Mad(knee, shinDir, 0.26f), ankle, 0.17f, 0.17f, r), 0.2f, 0.17f, 0.13f, MeshCylinder), MaterialFabric, 6);
        float toePitch = lift * 0.7f * moving;
        Vec footDir = Normalize(Add(Mul(f, Cos(toePitch)), Mul(up, -Sin(toePitch))));
        Vec heel = Add(ankle, Mul(up, -0.04f));
        Vec footUp = Normalize(Cross(footDir, r));
        Shiny(Dynamic(b, Segment(Mad(heel, footDir, -0.07f), Mad(heel, footDir, 0.17f), 0.13f, 0.1f, r), 0.16f, 0.13f, 0.1f), 0.5f);
        Shiny(Dynamic(b, Orient(r, footUp, footDir, Mad(heel, footDir, 0.17f), V(0.13f, 0.1f, 0.1f)), 0.16f, 0.13f, 0.1f, MeshSphere), 0.5f);
        if (detail) Dynamic(b, Orient(r, footUp, footDir, Add(Mad(heel, footDir, 0.06f), Mul(footUp, -0.055f)), V(0.14f, 0.025f, 0.31f)), 0.05f, 0.05f, 0.05f);
    }

    struct TeamLook
    {
        float Shirt[3], Vest[3], Pants[3], Helmet[3], Band[3];
        int32_t Camo;
    };

    const TeamLook Looks[2] = {
        { { 0.52f, 0.5f, 0.48f }, { 0.33f, 0.34f, 0.22f }, { 0.5f, 0.48f, 0.46f }, { 0.52f, 0.46f, 0.33f }, { 0.9f, 0.15f, 0.1f }, MaterialCamoDesert },
        { { 0.5f, 0.52f, 0.54f }, { 0.11f, 0.12f, 0.13f }, { 0.48f, 0.5f, 0.52f }, { 0.25f, 0.27f, 0.26f }, { 0.15f, 0.4f, 1.0f }, MaterialCamoUrban } };
    const TeamLook PlayLooks[2] = {
        { { 0.74f, 0.62f, 0.44f }, { 0.36f, 0.27f, 0.16f }, { 0.68f, 0.58f, 0.42f }, { 0.6f, 0.5f, 0.34f }, { 0.95f, 0.12f, 0.08f }, MaterialCamoDesert },
        { { 0.26f, 0.3f, 0.38f }, { 0.07f, 0.08f, 0.09f }, { 0.24f, 0.28f, 0.35f }, { 0.09f, 0.1f, 0.11f }, { 0.15f, 0.45f, 1.0f }, MaterialCamoUrban } };

    void DrawZombie(Bench& b, const Actor& a, int32_t index);
    void ZombieThink(Bench& b, Actor& a, int32_t index);
    void UpdateZombie(Bench& b, Actor& a, int32_t index, float dt);
    bool BossRay(Bench& b, Vec o, Vec d, float limit, float& t, int32_t& boss, int32_t& part);
    void BossDamage(Bench& b, int32_t boss, int32_t part, float amount, Vec dir, Vec hit);
    void OnIslandKill(Bench& b, Actor& a, int32_t killer);
    void OnIslandBlast(Bench& b, Vec p, float radius, float scale, int32_t killer);
    void AddAcid(FpsState& s, Vec p, float radius, float life, int32_t kind);
    const TeamLook& IslandLook(int32_t look);
    bool LookBareHead(int32_t look);
    void DrawLookExtras(Bench& b, const Actor& a, Vec head, Vec hr, Vec hu, Vec hf, Vec hip, Vec spineUp, Vec rs, Vec cf);
    float LookGunScale(int32_t look);
    void InitUnit(Bench& b, Actor& a, Vec p, int32_t kind, int32_t look, int32_t tag, int32_t hold);
    void IslandActorVoice(Bench& b, Actor& a, int32_t i);
    void PrepareRoster(Bench& b);
    void ResetStory();
    float LiftGround(float x, float z, float feet, float ground);
    bool IslandLiftPlayer(Bench& b);
    void DrawStory(Bench& b);
    bool StepTarget(Bench& b, Vec& at);

    void DrawActor(Bench& b, const Actor& a, int32_t index)
    {
        if (a.Team == 2) { DrawZombie(b, a, index); return; }
        if (a.Team == 1 && a.Dead <= 0 && (a.Knock > 0 || a.Hit > 0))
        {
            Actor c = a;
            if (a.Knock > 0) c.Dead = 0.75f * Smooth(Min(Clamp(a.KnockT / 0.55f, 0, 1), Clamp(a.Knock / 0.9f, 0, 1)));
            else c.Dead = 0.14f * Clamp(a.Hit / 0.45f, 0, 1) * Clamp((0.45f - a.Hit) / 0.08f, 0, 1);
            if (c.Dead > 0.001f) { c.Knock = 0; c.Hit = 0; DrawActor(b, c, index); return; }
        }
        ActorPose pose = PoseOf(a);
        const TeamLook& look = a.Look > 0 ? IslandLook(a.Look) : GunLift ? PlayLooks[a.Team & 1] : Looks[a.Team & 1];
        bool bare = LookBareHead(a.Look);
        bool hat = GunLift && a.Team == 0 && !bare;
        Vec up = pose.Up, f = pose.Forward, r = pose.Right;
        float aim = a.Dead > 0 ? 0 : a.Aim;
        float skin = 0.55f + static_cast<float>((index * 37) % 10) * 0.04f;
        float skinR = 0.95f * skin, skinG = 0.72f * skin, skinB = 0.56f * skin;

        float forwardShare = 1, sideShare = 0;
        if (pose.Moving > 0.05f)
        {
            Vec move = Normalize(V(a.Move.X, 0, a.Move.Z));
            Vec flat = Normalize(V(a.Facing.X, 0, a.Facing.Z));
            forwardShare = Dot(move, flat);
            sideShare = Dot(move, V(flat.Z, 0, -flat.X));
        }
        float sway = Sin(a.Phase) * 0.035f * pose.Moving;
        Vec hip = Add(Mad(pose.Root, up, pose.HipHeight), Mul(r, sway));
        for (int side = -1; side <= 1; side += 2)
            DrawLeg(b, a, pose, hip, side, forwardShare, sideShare, look.Pants[0], look.Pants[1], look.Pants[2], look.Camo, DistanceXZ(a.P, b.Eye) < 25);

        Vec spineUp = Normalize(Mad(up, f, pose.Lean));
        float twist = Sin(a.Phase) * 0.2f * pose.Moving * (1 - aim) - 0.38f * aim;
        Vec rs = Normalize(Add(r, Mul(f, twist)));
        bool detail = DistanceXZ(a.P, b.Eye) < 25;
        Vec cf = Normalize(Cross(rs, spineUp));
        Vec pf = Normalize(Cross(r, spineUp));
        Surface(Dynamic(b, Orient(r, spineUp, pf, Mad(hip, spineUp, 0.08f), V(0.4f, 0.25f, 0.27f)), look.Pants[0], look.Pants[1], look.Pants[2], MeshCylinder), look.Camo, 3);
        Dynamic(b, Orient(r, spineUp, pf, Mad(hip, spineUp, 0.2f), V(0.43f, 0.07f, 0.3f)), 0.1f, 0.09f, 0.08f, MeshCylinder);
        Surface(Dynamic(b, Orient(rs, spineUp, cf, Mad(hip, spineUp, 0.42f), V(0.42f, 0.5f, 0.27f)), look.Shirt[0], look.Shirt[1], look.Shirt[2], MeshCylinder), look.Camo, 3);
        Surface(Dynamic(b, Orient(rs, spineUp, cf, Mad(hip, spineUp, 0.62f), V(0.5f, 0.16f, 0.28f)), look.Shirt[0], look.Shirt[1], look.Shirt[2], MeshSphere), look.Camo, 3);
        Surface(Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.46f), Mul(cf, 0.03f)), V(0.46f, 0.36f, 0.33f)), look.Vest[0], look.Vest[1], look.Vest[2]), MaterialFabric, 3);
        for (int pouch = -1; pouch <= 1; pouch++)
        {
            Vec at = Add(Add(Mad(hip, spineUp, 0.37f), Mul(cf, 0.19f)), Mul(rs, pouch * 0.13f));
            Surface(Dynamic(b, Orient(rs, spineUp, cf, at, V(0.1f, 0.13f, 0.07f)), look.Vest[0] * 0.8f, look.Vest[1] * 0.8f, look.Vest[2] * 0.8f), MaterialFabric, 6);
            if (detail) Finish(Dynamic(b, Orient(rs, spineUp, cf, Mad(at, spineUp, 0.08f), V(0.06f, 0.05f, 0.05f)), 0, 0, 0), FinishPolymer);
        }
        Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.5f), Mul(cf, -0.21f)), V(0.3f, 0.36f, 0.13f)), look.Vest[0] * 0.9f, look.Vest[1] * 0.9f, look.Vest[2] * 0.9f);
        if (detail)
        {
            Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.53f), Mul(cf, 0.18f)), V(0.3f, 0.2f, 0.04f)), look.Vest[0] * 1.1f, look.Vest[1] * 1.1f, look.Vest[2] * 1.1f);
            for (int side = -1; side <= 1; side += 2)
            {
                Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.66f), Mul(rs, side * 0.14f)), V(0.07f, 0.04f, 0.32f)), look.Vest[0], look.Vest[1], look.Vest[2]);
                Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.36f), Mul(rs, side * 0.25f)), V(0.06f, 0.14f, 0.12f)), look.Vest[0] * 0.8f, look.Vest[1] * 0.8f, look.Vest[2] * 0.8f);
            }
            Vec antennaBase = Add(Add(Mad(hip, spineUp, 0.66f), Mul(cf, -0.24f)), Mul(rs, -0.1f));
            Dynamic(b, Segment(antennaBase, Mad(antennaBase, Normalize(Add(spineUp, Mul(cf, -0.25f))), 0.5f), 0.012f, 0.012f, rs), 0.08f, 0.08f, 0.08f, MeshCylinder);
            Dynamic(b, Segment(Mad(hip, spineUp, 0.68f), Mad(hip, spineUp, 0.72f), 0.2f, 0.18f, rs), look.Shirt[0] * 0.9f, look.Shirt[1] * 0.9f, look.Shirt[2] * 0.9f, MeshCylinder);
        }

        Vec stock, gunDir;
        ActorGun(a, pose, stock, gunDir);
        Vec gunRight = Normalize(Cross(up, gunDir));
        Vec gunUp = Cross(gunDir, gunRight);

        Vec neckBase = Mad(hip, spineUp, 0.69f);
        Vec headF = Normalize(LerpVec(cf, gunDir, 0.5f * aim));
        if (a.Team == 0 && a.Enemy < 0 && a.Dead <= 0)
        {
            int32_t idx = static_cast<int32_t>(&a - b.Fps->Bots);
            float turn = Sin(b.Time * 0.8f + idx * 2.1f) * 0.45f, c = Cos(turn), sn = Sin(turn);
            headF = Normalize(V(headF.X * c + headF.Z * sn, headF.Y, -headF.X * sn + headF.Z * c));
        }
        Vec hu = Normalize(Cross(headF, rs));
        Vec hr = Normalize(Cross(hu, headF));
        Dynamic(b, Segment(neckBase, Mad(neckBase, spineUp, 0.12f), 0.13f, 0.13f, rs), skinR * 0.9f, skinG * 0.9f, skinB * 0.9f, MeshCylinder);
        Vec head = Add(Mad(neckBase, spineUp, 0.24f), Mul(headF, 0.01f));
        Dynamic(b, Orient(hr, hu, headF, head, V(0.24f, 0.28f, 0.26f)), skinR, skinG, skinB, MeshSphere);
        if (bare) {}
        else if (hat)
        {
            Surface(Dynamic(b, Orient(hr, hu, headF, Mad(head, hu, 0.09f), V(0.27f, 0.15f, 0.29f)), look.Helmet[0], look.Helmet[1], look.Helmet[2], MeshSphere), look.Camo, 5);
            Surface(Dynamic(b, Orient(hr, hu, headF, Mad(head, hu, 0.06f), V(0.48f, 0.02f, 0.5f)), look.Helmet[0] * 0.92f, look.Helmet[1] * 0.92f, look.Helmet[2] * 0.92f, MeshCylinder), look.Camo, 5);
            Dynamic(b, Orient(hr, hu, headF, Mad(head, hu, 0.085f), V(0.28f, 0.03f, 0.3f)), 0.3f, 0.22f, 0.14f, MeshCylinder);
        }
        else
        {
            Surface(Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.07f), Mul(headF, -0.01f)), V(0.3f, 0.21f, 0.32f)), look.Helmet[0] * 1.3f, look.Helmet[1] * 1.3f, look.Helmet[2] * 1.3f, MeshSphere), look.Camo, 5);
            Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.01f), Mul(headF, 0.03f)), V(0.32f, 0.035f, 0.31f)), look.Helmet[0] * 0.8f, look.Helmet[1] * 0.8f, look.Helmet[2] * 0.8f, MeshCylinder);
        }
        Shiny(Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.03f), Mul(headF, 0.12f)), V(0.19f, 0.055f, 0.05f)), 0.06f, 0.07f, 0.08f), 2.5f);
        if (detail)
        {
            Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.025f), Mul(headF, 0.13f)), V(0.04f, 0.06f, 0.05f)), skinR * 0.95f, skinG * 0.95f, skinB * 0.95f);
            for (int side = -1; side <= 1; side += 2)
            {
                if (a.Team)
                {
                    Dynamic(b, Segment(Mad(head, hr, side * 0.11f), Mad(head, hr, side * 0.15f), 0.09f, 0.09f, headF), 0.12f, 0.13f, 0.12f, MeshCylinder);
                }
                else Dynamic(b, Place(Mad(head, hr, side * 0.12f), V(0.04f, 0.07f, 0.05f)), skinR * 0.9f, skinG * 0.9f, skinB * 0.9f, MeshSphere);
            }
            if (a.Team) Dynamic(b, Orient(hr, hu, headF, Mad(head, hu, 0.155f), V(0.3f, 0.025f, 0.05f)), 0.12f, 0.13f, 0.12f);
            else Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.08f), Mul(headF, 0.035f)), V(0.25f, 0.13f, 0.24f)), hat ? 0.62f : 0.62f, hat ? 0.1f : 0.55f, hat ? 0.08f : 0.42f, MeshCylinder);
            Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.01f), Mul(headF, 0.125f)), V(0.035f, 0.05f, 0.04f)), skinR * 0.95f, skinG * 0.92f, skinB * 0.9f, MeshSphere);
            if (!hat)
            {
                Finish(Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.13f), Mul(headF, 0.14f)), V(0.07f, 0.05f, 0.03f)), 0, 0, 0), FinishAnodized);
                for (int side = -1; side <= 1; side += 2)
                    Finish(Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.07f), Mul(hr, side * 0.15f)), V(0.015f, 0.03f, 0.14f)), 0, 0, 0), FinishPolymer);
            }
            Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.1f), Mul(headF, 0.06f)), V(0.2f, 0.015f, 0.12f)), 0.08f, 0.08f, 0.07f, MeshCylinder);
        }

        float gunScale = a.Look > 0 ? LookGunScale(a.Look) : RifleScale;
        RifleFrame rifle = { Mad(stock, gunDir, 0.42f * gunScale), gunRight, gunUp, gunDir, gunScale };
        Vec grip = RifleAt(rifle, 0, -0.115f, -0.115f);
        Vec fore = RifleAt(rifle, 0, -0.04f, 0.2f);
        Vec leftHand = fore;
        float reloadT = 0;
        if (a.Reload > 0 && a.Dead <= 0)
        {
            reloadT = Clamp(1 - a.Reload / 2.3f, 0, 1);
            Vec magwell = RifleAt(rifle, 0, -0.16f, 0.05f);
            Vec pouch = Add(Add(Mad(hip, spineUp, 0.32f), Mul(cf, 0.22f)), Mul(rs, -0.12f));
            float trip = reloadT < 0.5f ? reloadT * 2 : 2 - reloadT * 2;
            leftHand = LerpVec(magwell, pouch, trip * trip * (3 - 2 * trip));
        }
        Vec shoulderR = Mad(Mad(hip, spineUp, 0.62f), rs, 0.25f);
        Vec shoulderL = Mad(Mad(hip, spineUp, 0.62f), rs, -0.25f);
        bool holding = false;
        if (a.Throw > 0 && a.Dead <= 0)
        {
            float t = Clamp(1 - a.Throw / ThrowTime, 0, 1);
            Vec cocked = Add(Mad(shoulderL, spineUp, 0.32f), Mul(cf, -0.3f));
            Vec release = Add(Mad(shoulderL, spineUp, 0.22f), Mul(cf, 0.55f));
            if (t < 0.4f) { float k = t / 0.4f; leftHand = LerpVec(fore, cocked, k * k * (3 - 2 * k)); }
            else if (t < 0.55f) leftHand = LerpVec(cocked, release, (t - 0.4f) / 0.15f);
            else { float k = (t - 0.55f) / 0.45f; leftHand = LerpVec(release, fore, k * k * (3 - 2 * k)); }
            holding = t < 0.5f;
        }
        float gr = 0.16f, gg = 0.15f, gb = 0.13f;
        DrawArm(b, shoulderR, grip, Normalize(Add(Mul(up, -0.8f), Mul(rs, 0.6f))), look.Shirt[0], look.Shirt[1], look.Shirt[2], gr, gg, gb, true, look.Band[0], look.Band[1], look.Band[2], detail, look.Camo);
        DrawArm(b, shoulderL, leftHand, Normalize(Add(Mul(up, -0.9f), Mul(rs, -0.45f))), look.Shirt[0], look.Shirt[1], look.Shirt[2], gr, gg, gb, false, 0, 0, 0, detail, look.Camo);
        if (holding)
        {
            Dynamic(b, Place(leftHand, V(0.09f, 0.11f, 0.09f)), 0.22f, 0.26f, 0.16f, MeshSphere);
            Dynamic(b, Place(Add(leftHand, V(0, 0.07f, 0)), V(0.03f, 0.04f, 0.03f)), 0.5f, 0.5f, 0.45f);
        }

        bool magOn = reloadT < 0.15f || reloadT > 0.75f;
        DrawRifle(b, rifle, detail ? 1 : 0, true, magOn ? V(0, 0, 0) : Sub(leftHand, RifleAt(rifle, 0, -0.12f, 0.05f)), a.Team == 0);
        if (a.Look > 0 && detail) DrawLookExtras(b, a, head, hr, hu, headF, hip, spineUp, rs, cf);
    }

    void MoveActor(Actor& a, Vec velocity, float dt)
    {
        a.Move = LerpVec(a.Move, velocity, 1 - ExpNeg(dt * 7));
        a.P = Mad(a.P, a.Move, dt);
        a.Speed = Length(a.Move);
        a.Phase += dt * a.Speed * a.Stride;
    }

    Vec RotateY(Vec v, float angle)
    {
        float c = Cos(angle), s = Sin(angle);
        return V(v.X * c - v.Z * s, v.Y, v.X * s + v.Z * c);
    }

    bool RayBox(Vec o, Vec d, const Box& box, float& tHit)
    {
        float tMin = 0, tMax = 1e9f;
        const float* origin = &o.X;
        const float* dir = &d.X;
        const float* lo = &box.Min.X;
        const float* hi = &box.Max.X;
        for (int axis = 0; axis < 3; axis++)
        {
            if (Abs(dir[axis]) < 1e-6f)
            {
                if (origin[axis] < lo[axis] || origin[axis] > hi[axis]) return false;
                continue;
            }
            float inv = 1.0f / dir[axis];
            float t0 = (lo[axis] - origin[axis]) * inv, t1 = (hi[axis] - origin[axis]) * inv;
            if (t0 > t1) { float s = t0; t0 = t1; t1 = s; }
            tMin = Max(tMin, t0);
            tMax = Min(tMax, t1);
            if (tMin > tMax) return false;
        }
        tHit = tMin;
        return true;
    }

    bool RaySphere(Vec o, Vec d, Vec c, float radius, float& tHit)
    {
        Vec m = Sub(o, c);
        float bq = Dot(m, d), cq = Dot(m, m) - radius * radius;
        if (cq > 0 && bq > 0) return false;
        float disc = bq * bq - cq;
        if (disc < 0) return false;
        tHit = Max(0.0f, -bq - Sqrt(disc));
        return true;
    }


    bool Touches(const Box& c, Vec p, float radius)
    {
        return p.X > c.Min.X - radius && p.X < c.Max.X + radius && p.Z > c.Min.Z - radius && p.Z < c.Max.Z + radius;
    }

    int32_t OuterCellOf(float v) { return MinI(OuterGrid - 1, MaxI(0, static_cast<int32_t>((v + WorldHalf) / OuterCell))); }

    void BuildOuterGrid(FpsState& s)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            int32_t total = 0;
            for (int32_t cell = 0; cell < OuterGrid * OuterGrid; cell++)
            {
                if (pass == 1) { s.OuterStart[cell] = total; total += s.OuterCountIn[cell]; s.OuterCountIn[cell] = 0; }
                else s.OuterCountIn[cell] = 0;
            }
            for (int32_t i = 0; i < s.OuterCount; i++)
            {
                const Box& c = s.Outer[i];
                for (int32_t z = OuterCellOf(c.Min.Z - 1); z <= OuterCellOf(c.Max.Z + 1); z++)
                    for (int32_t x = OuterCellOf(c.Min.X - 1); x <= OuterCellOf(c.Max.X + 1); x++)
                    {
                        int32_t cell = z * OuterGrid + x;
                        if (pass == 1)
                        {
                            int32_t at = s.OuterStart[cell] + s.OuterCountIn[cell];
                            if (at >= MaxOuterItems) continue;
                            s.OuterItems[at] = i;
                        }
                        s.OuterCountIn[cell]++;
                    }
            }
        }
    }

    template <class F> void ForOuterAt(const FpsState& s, float x, float z, F visit)
    {
        int32_t cell = OuterCellOf(z) * OuterGrid + OuterCellOf(x);
        for (int32_t k = 0; k < s.OuterCountIn[cell]; k++)
        {
            int32_t at = s.OuterStart[cell] + k;
            if (at >= MaxOuterItems) return;
            visit(s.Outer[s.OuterItems[at]]);
        }
    }

    bool InsideVehicle(const FpsState& s, Vec p, float pad);


    bool PlayerBlocked(const FpsState& s, Vec p, float radius, float feet)
    {
        float limit = WorldHalf - 12;
        if (Abs(p.X) > limit || Abs(p.Z) > limit) return true;
        if (!IslandAllowed(p.X, p.Z)) return true;
        if (s.Sealed && feet < 10.0f && Abs(p.Z - 232) < radius + 0.2f && Abs(p.X) < 4.0f + radius) return true;
        if (s.Terrain && s.Chapter == 1 && feet < 11.5f && Abs(p.Z + 248.0f) < radius + 0.7f && Abs(p.X + 2.31f) < 5.6f + radius) return true;
        if (!s.BlastDoorOpen && feet < 22.0f && Abs(p.Z - 114.0f) < radius + 0.9f && Abs(p.X) < 12.0f + radius) return true;
        bool blocked = s.TankCount > 0 && InsideVehicle(s, V(p.X, feet + 0.6f, p.Z), radius);
        for (int32_t k = 0; k < s.RampCount && !blocked; k++)
            {
                const FpsState::Ramp& r = s.Ramps[k];
                if (p.X < r.X0 - radius * 0.5f || p.X > r.X1 + radius * 0.5f) continue;
                float t = (p.Z - r.Z0) / (r.Z1 - r.Z0);
                if (t < 0 || t > 1) continue;
                float h = Lerp(r.Y0, r.Y1, t) - feet;
                if (h > 0.6f && h < 2.2f) blocked = true;
            }
        float stepUp = 0.15f;
        ForOuterAt(s, p.X, p.Z, [&](const Box& c) { blocked = blocked || (c.Min.Y <= feet + 1.0f && c.Max.Y > feet + stepUp && Touches(c, p, radius)); });
        return blocked;
    }

    float GroundUnder(const FpsState& s, Vec p, float radius)
    {
        float ground = TerrainAt(s.Terrain, p.X, p.Z);
        for (int32_t k = 0; k < s.RampCount; k++)
        {
            const FpsState::Ramp& r = s.Ramps[k];
            if (p.X < r.X0 - radius || p.X > r.X1 + radius) continue;
            float t = (p.Z - r.Z0) / (r.Z1 - r.Z0);
            if (t < 0 || t > 1) continue;
            float h = Lerp(r.Y0, r.Y1, t);
            if (h <= p.Y + 0.6f && h > ground) ground = h;
        }
        float stepUp = 0.15f;
        ForOuterAt(s, p.X, p.Z, [&](const Box& c) { if (c.Max.Y <= p.Y + stepUp && c.Max.Y > ground && Touches(c, p, radius)) ground = c.Max.Y; });
        ground = LiftGround(p.X, p.Z, p.Y, ground);
        return ground;
    }

    bool InsideBox(const Box& c, Vec p)
    {
        return p.X > c.Min.X && p.X < c.Max.X && p.Y > c.Min.Y && p.Y < c.Max.Y && p.Z > c.Min.Z && p.Z < c.Max.Z;
    }

    bool InsideCover(const FpsState& s, Vec p)
    {
        bool inside = false;
        ForOuterAt(s, p.X, p.Z, [&](const Box& c) { inside = inside || InsideBox(c, p); });
        return inside;
    }

    float FpsRayCoverNormal(const FpsState& s, Vec o, Vec d, float limit, Vec& normal)
    {
        float best = limit;
        const Box* hitBox = nullptr;
        normal = V(0, 1, 0);
        {
            Vec tip = Mad(o, d, best);
            for (int32_t z = OuterCellOf(Min(o.Z, tip.Z)); z <= OuterCellOf(Max(o.Z, tip.Z)); z++)
                for (int32_t x = OuterCellOf(Min(o.X, tip.X)); x <= OuterCellOf(Max(o.X, tip.X)); x++)
                {
                    int32_t cell = z * OuterGrid + x;
                    for (int32_t k = 0; k < s.OuterCountIn[cell] && s.OuterStart[cell] + k < MaxOuterItems; k++)
                    {
                        const Box& c = s.Outer[s.OuterItems[s.OuterStart[cell] + k]];
                        float t;
                        if (RayBox(o, d, c, t) && t < best) { best = t; hitBox = &c; }
                    }
                }
            if (s.Terrain)
            {
                if (!s.BlastDoorOpen)
                {
                    Box door = { V(-10.2f, 9.0f, 112.8f), V(10.2f, 21.0f, 115.2f) };
                    float t;
                    if (RayBox(o, d, door, t) && t < best) { best = t; hitBox = nullptr; normal = V(0, 0, o.Z < 114.0f ? -1.0f : 1.0f); }
                }
                for (int gt = 0; gt < 2; ++gt)
                {
                    if (s.DestructMask & (1u << gt)) continue;
                    float gx = gt ? 30.8f : 25.0f;
                    Box tankBox = { V(gx - 1.7f, 6.1f, -462.9f), V(gx + 1.7f, 7.6f, -461.5f) };
                    float t;
                    if (RayBox(o, d, tankBox, t) && t < best) { best = t; hitBox = nullptr; normal = Mul(d, -1.0f); }
                }
            }
            float previous = 0;
            for (float t = 2; t < best + 2; t += 2)
            {
                float step = Min(t, best);
                Vec p = Mad(o, d, step);
                if (p.Y >= TerrainAt(s.Terrain, p.X, p.Z)) { previous = step; continue; }
                float lo = previous, hi = step;
                for (int k = 0; k < 6; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    Vec q = Mad(o, d, mid);
                    if (q.Y >= TerrainAt(s.Terrain, q.X, q.Z)) lo = mid; else hi = mid;
                }
                Vec q = Mad(o, d, hi);
                float hx = TerrainAt(s.Terrain, q.X + 1, q.Z) - TerrainAt(s.Terrain, q.X - 1, q.Z);
                float hz = TerrainAt(s.Terrain, q.X, q.Z + 1) - TerrainAt(s.Terrain, q.X, q.Z - 1);
                normal = Normalize(V(-hx * 0.5f, 1, -hz * 0.5f));
                return hi;
            }
        }
        if (hitBox)
        {
            const Box& c = *hitBox;
            Vec p = Mad(o, d, best);
            float faces[6] = { Abs(p.X - c.Min.X), Abs(p.X - c.Max.X), Abs(p.Y - c.Min.Y), Abs(p.Y - c.Max.Y), Abs(p.Z - c.Min.Z), Abs(p.Z - c.Max.Z) };
            Vec normals[6] = { V(-1, 0, 0), V(1, 0, 0), V(0, -1, 0), V(0, 1, 0), V(0, 0, -1), V(0, 0, 1) };
            int32_t pick = 0;
            for (int k = 1; k < 6; k++) if (faces[k] < faces[pick]) pick = k;
            normal = normals[pick];
        }
        return best;
    }

    float FpsRayCover(const FpsState& s, Vec o, Vec d, float limit)
    {
        Vec normal;
        return FpsRayCoverNormal(s, o, d, limit, normal);
    }


    void HudRect(Bench& b, float x0, float y0, float x1, float y1, float r, float g, float bl, float a);
    bool ClearSegment(const FpsState& s, Vec from, Vec to)
    {
        Vec ray = Sub(to, from);
        float length = Length(ray);
        return length < 0.001f || FpsRayCover(s, from, Mul(ray, 1 / length), length) >= length;
    }

    #include "PlayWorld.h"
    #include "PlayIsland.h"
    #include "PlayTown.h"
    #include "PlayNavigation.h"

    void SetupIslandPlay(Bench& b)
    {
        FpsState& s = *b.Fps;
        const bool manual = (b.Config.Flags & FlagInteractive) != 0;
        for (int i = 0; i < s.SquadCount; ++i)
        {
            Actor& a = s.Bots[i];
            a = {};
            a.Team = 1;
            a.Look = manual ? LookWrench : LookEgret + i;
            a.P = V(4.0f + i * 2.2f, 0, -552.0f - (i % 2) * 2.0f);
            a.P.Y = TerrainAt(s.Terrain, a.P.X, a.P.Z);
            a.Target = a.P;
            a.Facing = V(0, 0, 1);
            a.Stride = 2.25f;
            a.Hp = 100;
            a.Ammo = 30;
            a.Enemy = -1;
            a.Cooldown = b.Rng.Range(0.3f, 1.2f);
            a.GrenadeTimer = b.Rng.Range(6, 16);
            a.SlideTimer = b.Rng.Range(3, 12);
            a.Think = b.Rng.Range(0, 0.3f);
        }
        ResetStory();
        s.Chapter = 1;
        s.TankCount = 0;
        PrepareRoster(b);
        s.Mission = 0;
        s.MissionFlash = 0;
        s.Forward = V(0, 0, 1);
        s.Weapon = WeaponRifle;
        s.WeaponMask = 0x03;
        s.UnlockedWeapon = 0;
        s.WeaponPopup = 0;
        s.ThermiteUnlocked = false;
        s.InTank = s.NearTank = s.BlastDoorOpen = s.CraneDropped = false;
        s.PlayerTankIndex = -1;
        s.TurretMask = 0;
        s.TankReload = s.TankMgTimer = 0;
        s.DestructMask = 0;
        s.CineActive = false;
        s.CineId = s.CineShotIndex = s.CineShotCount = 0;
        s.CineShotTime = 0;
        s.Ammo = Weapons[WeaponRifle].Mag;
        s.Reserve = Weapons[WeaponRifle].Spare;
        for (int k = 0; k < WeaponCount; k++) { s.Mags[k] = Weapons[k].Mag; s.Spares[k] = Weapons[k].Spare; }
        s.PlayerHp = 100;
        s.TargetBot = -1;
        s.Pace = 0;
        PlayerControl& p = b.Player;
        p.Feet = V(7.0f, 0, -549.0f);
        p.Feet.Y = TerrainAt(s.Terrain, p.Feet.X, p.Feet.Z);
        p.Yaw = 0;
        p.KilledBy = -1;
        p.Shield = 3;
        p.Jet = JetCharges;
        p.Bombs = p.Heals = SkillCharges;
        s.Eye = Add(p.Feet, V(0, 1.7f, 0));
    }

    void SetupIslandBench(Bench& b);

    void BuildFps(Bench& b)
    {
        FpsState& s = *b.Fps;
        s.SquadCount = (b.Config.Flags & FlagInteractive) ? CampaignSquadSize : BenchmarkSquadSize;
        s.Actors = s.SquadCount;
        b.SunDir[0] = -0.42f; b.SunDir[1] = -0.72f; b.SunDir[2] = 0.55f;
        b.SunColor[0] = 0.36f; b.SunColor[1] = 0.39f; b.SunColor[2] = 0.46f;
        b.Ambient[0] = 0.15f; b.Ambient[1] = 0.17f; b.Ambient[2] = 0.215f;
        b.FogColor[0] = 0.22f; b.FogColor[1] = 0.25f; b.FogColor[2] = 0.28f;
        b.SkyColor[0] = 0.17f; b.SkyColor[1] = 0.2f; b.SkyColor[2] = 0.24f;
        b.FogDensity = 0.0042f;
        b.Fov = 1.25f;
        IslandBenchMode = false;
        BuildIsland(b);
        BuildOuterGrid(s);
        BuildNavigation(s);
        SetupIslandPlay(b);
        if (!(b.Config.Flags & FlagInteractive)) SetupIslandBench(b);
    }

    Vec PathPoint(const Vec* path, const float* lengths, int count, float total, float travel)
    {
        float t = travel - total * static_cast<float>(static_cast<int64_t>(travel / total));
        for (int i = 0; i < count; i++)
        {
            if (t <= lengths[i]) return LerpVec(path[i], path[(i + 1) % count], lengths[i] > 0 ? t / lengths[i] : 0);
            t -= lengths[i];
        }
        return path[0];
    }

    void AddDecal(FpsState& s, Vec p, Vec n, int32_t kind)
    {
        Decal& d = s.Decals[s.DecalCursor];
        s.DecalCursor = (s.DecalCursor + 1) % MaxDecals;
        d.P = p;
        d.N = n;
        d.Kind = kind;
        d.Life = kind >= 2 ? 90.0f : kind ? 25.0f : 14.0f;
    }

    Chunk* SpawnChunk(Bench& b, Vec p, Vec v, float size, float r, float g, float bl, int32_t material)
    {
        FpsState& s = *b.Fps;
        Chunk& c = s.Chunks[s.ChunkCursor];
        s.ChunkCursor = (s.ChunkCursor + 1) % MaxChunks;
        c.P = p;
        c.V = v;
        c.Axis = Normalize(V(b.Rng.Range(-1, 1), b.Rng.Range(0.2f, 1), b.Rng.Range(-1, 1)));
        c.Angle = b.Rng.Range(0, 2 * Pi);
        c.Spin = b.Rng.Range(4, 14);
        c.Size = size;
        c.Length = size * b.Rng.Range(0.6f, 1.6f);
        c.Life = b.Rng.Range(6, 10);
        c.R = r; c.G = g; c.B = bl;
        c.Material = material;
        c.Casing = 0;
        return &c;
    }

    void Rubble(Bench& b, Vec p, int count, float speed)
    {
        bool nearWall = Abs(p.X) > 50 || Abs(p.Z) > 50;
        for (int i = 0; i < count; i++)
        {
            Vec d = Normalize(V(b.Rng.Range(-1, 1), b.Rng.Range(0.5f, 1.6f), b.Rng.Range(-1, 1)));
            float kind = b.Rng.Unit();
            float size = b.Rng.Range(0.07f, 0.3f);
            Vec v = Mul(d, b.Rng.Range(0.4f, 1.0f) * speed);
            if (nearWall && kind < 0.5f) SpawnChunk(b, Add(p, V(0, 0.3f, 0)), v, size, 0.7f, 0.42f, 0.32f, MaterialBrick);
            else if (kind < 0.75f) SpawnChunk(b, Add(p, V(0, 0.3f, 0)), v, size, 0.62f, 0.6f, 0.57f, MaterialConcrete);
            else SpawnChunk(b, Add(p, V(0, 0.3f, 0)), v, size, 0.55f, 0.47f, 0.36f, MaterialDirt);
        }
    }

    void Blood(Bench& b, Vec p, Vec dir, int count)
    {
        for (int i = 0; i < count; i++)
        {
            Vec d = Normalize(Add(Mul(dir, 0.7f), V(b.Rng.Range(-0.6f, 0.6f), b.Rng.Range(-0.2f, 0.8f), b.Rng.Range(-0.6f, 0.6f))));
            Particle* mist = Spawn(b, ParticleSmoke, p, Mul(d, b.Rng.Range(0.8f, 2.5f)), 0.32f, 0.03f, 0.02f, b.Rng.Range(0.08f, 0.16f), b.Rng.Range(0.3f, 0.6f));
            mist->Drag = 3;
            Particle* drop = Spawn(b, ParticleSpark, p, Mul(d, b.Rng.Range(2, 5)), 0.35f, 0.02f, 0.02f, 0.025f, b.Rng.Range(0.3f, 0.6f));
            drop->Gravity = 9.8f;
            drop->Stretch = 0.015f;
        }
    }


    void AdvancePlayTime(Bench& b, double elapsed)
    {
        bool frozen = b.Player.MatchOver || FrontFrozen(b.Front);
        b.Dt = frozen ? 0.0001f : Clamp(static_cast<float>(elapsed), 0.0001f, 0.05f);
        if (frozen) return;
        b.Fps->PlayTime += elapsed;
        if (b.Player.Playing && !b.Fps->Ending) b.Fps->CampaignSeconds += elapsed;
        if (!b.Player.Playing || b.Player.Respawn > 0) return;
        if (IslandSupplyCool > 0)
        {
            IslandSupplyCool -= elapsed;
            if (IslandSupplyCool <= 0)
            {
                IslandSupplyCool = 0;
                IslandTalk.Said[LWrenchReady] = 0;
                Say(LWrenchReady);
            }
        }
    }

    float ActorRespawnDelay(const Bench& b, const Actor& actor)
    {
        return IslandBenchMode && (b.Config.Flags & FlagDpc) && actor.Team == 2 ? 1.6f : RespawnSeconds;
    }

    void Kill(Bench& b, int32_t victim, int32_t killer, bool head, Vec dir)
    {
        FpsState& s = *b.Fps;
        Actor& a = s.Bots[victim];
        a.Hp = 0;
        a.Dead = 0.001f;
        a.RespawnAt = s.PlayTime + ActorRespawnDelay(b, a);
        a.Move = V(0, 0, 0);
        a.Aim = 0;
        a.Reload = 0;
        Vec back = Normalize(V(-dir.X, 0, -dir.Z));
        a.Facing = back;
        a.DeathRoll = a.DeathTwist = 0;
        a.DeathStyle = 0;
        if (b.Config.Flags & FlagInteractive)
        {
            float pick = b.Rng.Unit();
            a.DeathStyle = head && pick < 0.6f ? 2 : pick < 0.4f ? 0 : pick < 0.6f ? 1 : pick < 0.8f ? 2 : 3;
            a.DeathRoll = b.Rng.Range(-0.75f, 0.75f);
            a.DeathTwist = b.Rng.Range(-0.6f, 0.6f);
            if (a.DeathStyle == 2) a.DeathRoll = (b.Rng.Unit() < 0.5f ? -1 : 1) * b.Rng.Range(1.1f, 1.4f);
            if (a.DeathStyle == 3) a.DeathTwist = (b.Rng.Unit() < 0.5f ? -1 : 1) * b.Rng.Range(1.4f, 2.2f);
            if (Abs(a.DeathRoll) < 0.05f) a.DeathRoll = 0.05f;
            float push = a.DeathStyle == 0 ? b.Rng.Range(1.6f, 2.8f) : a.DeathStyle == 2 ? 0.3f : b.Rng.Range(0.8f, 1.6f);
            a.Move = Mul(Normalize(V(dir.X, 0, dir.Z)), push);
        }
        Blood(b, head ? ActorHead(a) : ActorChest(a), dir, 10);
        AddDecal(s, V(a.P.X, a.P.Y + 0.01f, a.P.Z), V(0, 1, 0), 3);
        if (a.Team != 1) KillBark(b, killer);
        OnIslandKill(b, a, killer);
        if (killer == -1)
        {
            if (b.Config.Flags & FlagInteractive)
            {
                Emit(b.Sounds, Ding, 0.5f);
                s.Shake = Max(s.Shake, 0.1f);
            }
            s.PlayerKills++;
            if (b.Player.Playing) b.Outcome->Kills++;
            b.Player.Streak++;
            b.Player.BestStreak = MaxI(b.Player.BestStreak, b.Player.Streak);
        }
    }

    void EmitAt(Bench& b, Cue cue, float volume, Vec p, float range);
    void Damage(Bench& b, int32_t victim, float amount, int32_t killer, bool head, Vec dir, bool explosive = false)
    {
        Actor& a = b.Fps->Bots[victim];
        if (a.Dead > 0) return;
        if (a.Team == 1)
        {
            if (a.Hit < 0.25f)
            {
                Blood(b, ActorChest(a), Mul(dir, -1), 3);
                EmitAt(b, Thud, 0.14f, a.P, 30);
            }
            a.Hit = 0.45f;
            a.DeathStyle = Dot(Normalize(V(a.Facing.X, 0, a.Facing.Z)), dir) > 0 ? 1 : 0;
            a.Alert = Max(a.Alert, 0.4f);
            return;
        }
        a.Hit = 0.22f;
        bool railPiercing = killer == -1 && (b.Config.Flags & FlagInteractive) && b.Fps->Weapon == WeaponEm;
        if (!head && !railPiercing && !explosive && killer != -2)
        {
            float frontDot = Dot(Normalize(V(a.Facing.X, 0, a.Facing.Z)), Normalize(V(dir.X, 0, dir.Z)));
            if (a.Team == 2 && a.Kind == 6 && frontDot < -0.3f) amount *= 0.12f;
            if (a.Team == 0 && a.Look == LookShield && frontDot < -0.32f)
            {
                amount *= 0.14f;
                Vec shieldHit = Mad(ActorChest(a), Normalize(V(a.Facing.X, 0, a.Facing.Z)), 0.38f);
                for (int sp = 0; sp < 4; ++sp)
                    Spawn(b, ParticleSpark, shieldHit, V(b.Rng.Range(-3, 3), b.Rng.Range(1, 4), b.Rng.Range(-3, 3)), 0.9f, 0.85f, 0.6f, 0.03f, 0.16f);
            }
        }
        if (railPiercing && a.Team == 0 && a.Look == 15) amount *= 1.4f;
        a.Hp -= amount;
        if ((b.Config.Flags & FlagInteractive) && a.Hp > 0 && killer != a.Enemy && a.Alert <= 0 && a.ReactTimer <= 0 && b.Rng.Unit() < 0.4f)
        {
            FpsState& rs = *b.Fps;
            Vec from = Mad(a.P, Normalize(V(dir.X, 0, dir.Z)), -12);
            int32_t style = victim % 5;
            float roll = b.Rng.Unit();
            a.React = style <= 1 ? (roll < 0.7f ? 3 : 1) : style <= 3 ? (roll < 0.7f ? 1 : 2) : (roll < 0.6f ? 2 : 3);
            a.Alert = style >= 2 && b.Rng.Unit() < 0.5f ? b.Rng.Range(0.3f, 0.6f) : 0.0f;
            a.ReactTimer = b.Rng.Range(4, 7);
            if (a.React == 1) { a.CoverAt = FindCover(rs, a.P, from); a.CoverTimer = 3; }
            Vec look = Normalize(V(from.X - a.P.X, 0, from.Z - a.P.Z));
            a.Facing = look;
            a.Think = 0;
        }
        if ((b.Config.Flags & FlagInteractive) && a.Hp > 0)
        {
            a.Hit = 0.3f;
            Vec pushed = Mad(a.P, Normalize(V(dir.X, 0, dir.Z)), 0.14f);
            if (!ActorBlocked(*b.Fps, pushed, 0.6f)) a.P = pushed;
        }
        if (a.Hp <= 0) Kill(b, victim, killer, head, dir);
    }

    float RayVehicles(const FpsState& s, Vec o, Vec d, float limit);
    void MenuCamera(Bench& b);
    void DrawFrontMenu(Bench& b);

    bool InIntro(const Bench& b);

    void KillPlayer(Bench& b, int32_t by, float distance)
    {
        if (b.Player.Respawn > 0 || b.Fps->Ending || b.Fps->CineActive || InIntro(b)) return;
        b.Player.Respawn = RespawnSeconds;
        b.Player.RespawnAt = b.Fps->PlayTime + RespawnSeconds;
        b.Fps->Reload = b.Fps->Zoom = b.Fps->Queued = b.Fps->Throw = 0;
        b.Fps->StickyArm = 0;
        b.Player.BombHold = 0;
        b.Player.Keys.Number = 0;
        b.Player.Mantle = b.Player.Dash = 0;
        b.Player.Streak = 0;
        b.Player.KilledBy = by;
        b.Player.KilledDistance = distance;
        FpsState& fs = *b.Fps;
        b.Player.HasKiller = false;
        if (by >= 0 && by < fs.Actors) { b.Player.KillerAt = ActorHead(fs.Bots[by]); b.Player.HasKiller = true; }
        else if (by == DeathTank)
        {
            float best = 400;
            for (int32_t k = 0; k < fs.TankCount; k++)
            {
                const Tank& t = fs.Tanks[k];
                float gap = DistanceXZ(t.P, fs.Eye);
                if (t.Team == 0 && t.Dead <= 0 && gap < best) { best = gap; b.Player.KillerAt = Add(t.P, V(0, 2.2f, 0)); b.Player.HasKiller = true; }
            }
        }
        if (b.Config.Flags & FlagInteractive) Emit(b.Sounds, Thud, 0.5f);
        b.Player.MapOpen = false;
        if (b.Player.Playing) b.Outcome->Deaths++;
    }

    void HurtPlayer(Bench& b, float amount, int32_t by, float distance)
    {
        if (b.Player.Respawn > 0 || b.Fps->Ending || b.Fps->CineActive || InIntro(b) || amount <= 0 || (b.Front.Enabled && b.Player.Shield > 0)) return;
        FpsState& s = *b.Fps;
        if (s.InTank && s.PlayerTankIndex >= 0 && s.PlayerTankIndex < s.TankCount)
        {
            Tank& t = s.Tanks[s.PlayerTankIndex];
            t.Hp = Max(180.0f, t.Hp - amount * 0.65f);
            s.Shake = Max(s.Shake, Min(0.35f, amount * 0.01f));
            b.Player.Hurt = Max(3.0f, b.Player.Hurt);
            return;
        }
        s.PlayerHp = Max(0.0f, s.PlayerHp - amount);
        b.Player.Hurt = Max(5.0f, b.Player.Hurt);
        if (s.PlayerHp <= 0) KillPlayer(b, by, distance);
    }

    const int32_t BossShooter = -3;
    void FpsShoot(Bench& b, Vec muzzle, Vec dir, int32_t shooter, float damage = 0, float headDamage = 100, float range = 140, bool quiet = false)
    {
        bool rail = shooter == -1 && (b.Config.Flags & FlagInteractive) && !b.Fps->InTank && b.Fps->Weapon == WeaponEm;
        if ((b.Config.Flags & FlagInteractive) && !quiet)
        {
            if (shooter == -1)
            {
                int32_t weapon = b.Fps->Weapon;
                if (b.Fps->InTank) Emit(b.Sounds, ScarShot, 0.68f);
                else if (weapon == WeaponEm) Emit(b.Sounds, RailShot, 0.84f);
                else if (weapon == WeaponShotgun) Emit(b.Sounds, ShotgunShot, 0.88f);
                else if (weapon == WeaponLmg) Emit(b.Sounds, LmgShot, 0.74f);
                else if (weapon == WeaponScar) Emit(b.Sounds, ScarShot, 0.78f);
                else Emit(b.Sounds, Shot, 0.72f);
            }
            else
            {
                Vec to = Sub(muzzle, b.Fps->Eye);
                float distance = Length(to);
                if (distance < 47 && b.Time >= b.Player.NextAmbient)
                {
                    b.Player.NextAmbient = b.Time + 0.12f + 0.003f * distance;
                    Emit(b.Sounds, Distant, 0.135f / (1 + distance * 0.10f),
                        Dot(b.CameraRight, to) / Max(1, distance));
                }
            }
        }
        FpsState& s = *b.Fps;
        Vec normal;
        float best = FpsRayCoverNormal(s, muzzle, dir, range, normal);
        if (s.TankCount > 0)
        {
            float armor = RayVehicles(s, muzzle, dir, best);
            if (armor < best) { best = armor; normal = Mul(dir, -1); }
        }
        int32_t shooterTeam = shooter == BossShooter ? 2 : shooter == DeathTank ? 0 : shooter < 0 ? 1 : s.Bots[shooter].Team;
        int32_t hitBot = -1;
        bool head = false, hitPlayer = false;
        float slack = shooter == -1 ? 0.35f : 0.0f;
        for (int i = 0; i < s.Actors; i++)
        {
            const Actor& a = s.Bots[i];
            if (i == shooter || a.Dead > 0) continue;
            Vec delta = Sub(a.P, muzzle);
            if (Abs(delta.X) > best + 2 || Abs(delta.Z) > best + 2) continue;
            float t;
            if (RaySphere(muzzle, dir, ActorChest(a), 0.4f, t) && t < best + slack && t > 0.3f) { best = t; hitBot = i; head = false; }
            if (RaySphere(muzzle, dir, Add(a.P, V(0, Lerp(0.85f, 0.55f, a.Crouch), 0)), 0.33f, t) && t < best + slack && t > 0.3f) { best = t; hitBot = i; head = false; }
            if (RaySphere(muzzle, dir, ActorHead(a), 0.17f, t) && t < best + slack && t > 0.3f) { best = t; hitBot = i; head = true; }
        }
        if (shooterTeam == 0 || shooterTeam == 2)
        {
            float t;
            if (RaySphere(muzzle, dir, Sub(s.Eye, V(0, 0.45f, 0)), 0.5f, t) && t < best) { best = t; hitPlayer = true; hitBot = -1; }
        }
        int32_t bossIndex = -1, bossPart = -1;
        if (shooterTeam != 2)
        {
            float t;
            int32_t bi, bp;
            if (BossRay(b, muzzle, dir, best, t, bi, bp)) { best = t; hitBot = -1; hitPlayer = false; bossIndex = bi; bossPart = bp; }
        }
        Vec hit = Mad(muzzle, dir, best);
        if (rail)
        {
            int steps = MinI(28, MaxI(4, static_cast<int>(best * 0.45f)));
            for (int k = 1; k <= steps; ++k)
            {
                Vec rp = LerpVec(Mad(muzzle, dir, 0.8f), hit, k / static_cast<float>(steps));
                Spawn(b, ParticleGlow, rp, Mul(dir, 4), 0.15f, 0.92f, 1.0f, 0.085f, 0.11f);
            }
            AddLight(b, hit, 5.5f, 0.2f, 0.92f, 1.0f, 3.2f, 0.08f);
        }
        bool own = shooter == -1 && (b.Config.Flags & FlagInteractive);
        if (!own)
        {
            Particle* tracer = Spawn(b, ParticleTracer, Mad(muzzle, dir, 1.5f), Mul(dir, 280), 1.0f, 0.82f, 0.45f, 0.03f, Min(0.5f, best / 280));
            tracer->Stretch = 0.02f;
            for (int i = 0; i < 4; i++)
                Spawn(b, ParticleGlow, Mad(muzzle, dir, 0.1f * i), Mul(dir, 2), 1.0f, 0.68f, 0.25f, 0.26f - i * 0.05f, 0.045f);
            Particle* puff = Spawn(b, ParticleSmoke, Mad(muzzle, dir, 0.25f), Add(Mul(dir, 0.8f), V(0, 0.35f, 0)), 0.5f, 0.5f, 0.5f, 0.1f, 0.7f);
            puff->Drag = 2;
            puff->Gravity = -0.4f;
            AddLight(b, muzzle, 8, 1.0f, 0.7f, 0.35f, 4, 0.05f);
        }
        if (bossIndex >= 0)
        {
            float power = damage > 0 ? damage : b.Rng.Range(24, 36);
            if (rail) power *= 1.35f;
            if (shooter >= 0 && shooter < s.SquadCount) power *= 0.20f;
            BossDamage(b, bossIndex, bossPart, power, dir, hit);
            if (shooter == -1) s.HitMarker = 0.28f;
            return;
        }
        if (hitBot >= 0)
        {
            Actor& victim = s.Bots[hitBot];
            bool loud = shooter == -1 && (b.Config.Flags & FlagInteractive);
            Blood(b, hit, dir, loud ? (head ? 14 : 8) : head ? 6 : 4);
            if (victim.Team == 0)
            {
                Vec spot = Mad(V(hit.X, 0, hit.Z), Normalize(V(dir.X, 0, dir.Z)), b.Rng.Range(0.4f, 1.2f));
                spot.Y = GroundUnder(s, V(spot.X, victim.P.Y + 0.4f, spot.Z), 0.1f) + 0.01f;
                AddDecal(s, spot, V(0, 1, 0), 2);
            }
            if (loud && head)
                for (int k = 0; k < 6; k++)
                {
                    Vec d = Normalize(Add(Mul(dir, -0.4f), V(b.Rng.Range(-1, 1), b.Rng.Range(0, 1), b.Rng.Range(-1, 1))));
                    Particle* spark = Spawn(b, ParticleSpark, hit, Mul(d, b.Rng.Range(3, 7)), 1.0f, 0.8f, 0.45f, 0.025f, b.Rng.Range(0.1f, 0.25f));
                    spark->Gravity = 10;
                    spark->Stretch = 0.02f;
                }
            if (victim.Team != shooterTeam)
            {
                Damage(b, hitBot, head ? headDamage : damage > 0 ? damage : b.Rng.Range(24, 36), shooter, head, dir);
                if (shooter == -1) s.HitMarker = 0.28f;
                if (shooter == -1 && head) s.HeadMarker = 0.35f;
                if (loud)
                {
                    Emit(b.Sounds, Thud, head ? 0.5f : 0.42f);
                    if (head) Emit(b.Sounds, Ping, 0.4f);
                }
                if (shooter == -1 && b.Player.Playing)
                {
                    b.Outcome->Hits++;
                    Emit(b.Sounds, Impact, victim.Dead > 0 ? 0.26f : 0.17f);
                }
                if (shooter >= 0 && victim.Dead <= 0) victim.Think = 0;
            }
        }
        else if (hitPlayer)
        {
            if (b.Player.Shield > 0) return;
            s.Damage = Min(1.0f, s.Damage + 0.3f);
            if (!(b.Config.Flags & FlagInteractive)) s.PlayerHp = Max(8.0f, s.PlayerHp - 5);
            else if (b.Player.Respawn <= 0) HurtPlayer(b, (damage > 0 ? damage : 8.0f), shooter, Length(Sub(s.Eye, muzzle)));
        }
        else if (best < range - 1)
        {
            for (int i = 0; i < 8; i++)
            {
                Vec d = Normalize(Add(Mul(normal, 0.8f), V(b.Rng.Range(-0.7f, 0.7f), b.Rng.Range(0, 0.9f), b.Rng.Range(-0.7f, 0.7f))));
                Particle* spark = Spawn(b, ParticleSpark, hit, Mul(d, b.Rng.Range(4, 10)), 1.0f, 0.75f, 0.4f, 0.03f, b.Rng.Range(0.12f, 0.35f));
                spark->Gravity = 12;
                spark->Stretch = 0.02f;
            }
            for (int i = 0; i < (own ? 1 : 3); i++)
            {
                Particle* dust = Spawn(b, ParticleSmoke, Mad(hit, normal, 0.1f), Add(Mul(normal, b.Rng.Range(0.4f, 1.2f)), V(b.Rng.Range(-0.3f, 0.3f), b.Rng.Range(0.2f, 0.8f), b.Rng.Range(-0.3f, 0.3f))),
                    0.42f, 0.4f, 0.37f, own ? 0.14f : 0.25f, own ? b.Rng.Range(0.35f, 0.55f) : b.Rng.Range(0.6f, 1.1f));
                dust->Drag = 2;
                if (own) dust->Stretch = -0.5f;
            }
            AddDecal(s, hit, normal, 0);
            AddLight(b, Mad(hit, normal, 0.3f), 3.5f, 1.0f, 0.6f, 0.3f, 1.6f, 0.05f);
            if (shooter == -1) OnIslandBlast(b, hit, 0.6f, 0.0f, -1);
        }
        if (shooter == -1 && !quiet && !s.InTank)
        {
            Vec right = Normalize(Cross(V(0, 1, 0), s.Forward));
            Particle* shell = Spawn(b, ParticleSpark, Add(Mad(s.Eye, s.Forward, 0.45f), Mad(Mul(right, 0.25f), V(0, 1, 0), -0.18f)),
                Add(Add(Mul(right, 3.2f), V(0, 2.4f, 0)), Mul(s.Forward, -0.6f)), 0.85f, 0.65f, 0.25f, 0.025f, 0.7f);
            shell->Gravity = 11;
            shell->Stretch = 0.01f;
        }
    }

    bool ThrowGrenade(FpsState& s, Vec from, Vec to, int32_t team, int32_t owner)
    {
        for (int k = 0; k < MaxGrenades; k++)
        {
            Grenade& g = s.Grenades[k];
            if (g.Active) continue;
            float t = 0.9f + DistanceXZ(from, to) * 0.025f;
            g = {};
            g.P = from;
            g.V = V((to.X - from.X) / t, (to.Y - from.Y + 0.5f * 9.8f * t * t) / t, (to.Z - from.Z) / t);
            g.Fuse = team == 0 ? Max(3.5f, t + 2.0f) : t + 0.6f;
            g.Team = team;
            g.Attached = -1;
            g.Owner = owner;
            g.Active = 1;
            return true;
        }
        return false;
    }

    const float StickFuse = 1.6f;
    float StickySpeed(float hold) { return Lerp(10, 22, Clamp(hold / 0.8f, 0, 1)); }

    void LaunchSticky(FpsState& s, Vec from, Vec forward, float speed)
    {
        for (int k = 0; k < MaxGrenades; k++)
        {
            Grenade& g = s.Grenades[k];
            if (g.Active) continue;
            g = {};
            g.P = from;
            g.V = Add(Mul(forward, speed), V(0, 2.5f, 0));
            g.Fuse = 4;
            g.Team = 1;
            g.Sticky = 1;
            g.Attached = -1;
            g.Active = 1;
            return;
        }
    }

    void EmitAt(Bench& b, Cue cue, float volume, Vec p, float range)
    {
        Vec to = Sub(p, b.Fps->Eye);
        float distance = Max(Length(to), 1);
        if (distance > range) return;
        Emit(b.Sounds, cue, volume * (1 - distance / range) / (1 + distance * 0.05f), Dot(b.CameraRight, to) / distance);
    }

    void Blast(Bench& b, Vec p, int32_t team, float radius, float scale, int32_t killer = -2, bool grenade = false, bool lethal = false)
    {
        FpsState& s = *b.Fps;
        Explosion(b, Add(p, V(0, 0.3f, 0)), scale);
        if (b.Config.Flags & FlagInteractive)
        {
            Vec to = Sub(p, b.Fps->Eye);
            float distance = Max(Length(to), 1);
            if (b.Time >= b.Player.NextBoom && distance < 70)
            {
                Emit(b.Sounds, Boom, 0.24f * Min(1.6f, scale) / (1 + distance * 0.045f), Dot(b.CameraRight, to) / distance);
                b.Player.NextBoom = b.Time + 0.45f;
            }
        }
        AddDecal(s, V(p.X, TerrainAt(s.Terrain, p.X, p.Z) + 0.06f, p.Z), V(0, 1, 0), 1);
        for (int i = 0; i < 12; i++)
        {
            Vec d = Normalize(V(b.Rng.Range(-1, 1), b.Rng.Range(0.4f, 1.4f), b.Rng.Range(-1, 1)));
            Particle* chunk = Spawn(b, ParticleSpark, Add(p, V(0, 0.2f, 0)), Mul(d, b.Rng.Range(5, 12)), 0.25f, 0.22f, 0.2f, 0.06f, b.Rng.Range(0.8f, 1.5f));
            chunk->Gravity = 12;
            chunk->Stretch = 0.01f;
        }
        for (int i = 0; i < s.Actors; i++)
        {
            Actor& a = s.Bots[i];
            if (a.Dead > 0) continue;
            float d = DistanceXZ(a.P, p);
            if (d >= radius || (grenade && !ClearSegment(s, p, ActorChest(a)))) continue;
            Vec away = Normalize(V(a.P.X - p.X, 0, a.P.Z - p.Z));
            Damage(b, i, lethal && d < radius * 0.5f ? 200 : 150 * (1 - d / radius), a.Team != team ? killer : -2, false, away, true);
            if (a.Team == 1 && d < radius * 0.75f && a.Knock <= 0)
            {
                a.Knock = 2.2f + (1 - d / radius) * 1.5f;
                a.KnockT = 0;
                a.DeathStyle = Dot(Normalize(V(a.Facing.X, 0, a.Facing.Z)), away) > 0 ? 1 : 0;
                a.DeathRoll = 0; a.DeathTwist = 0;
            }
            if (a.Dead > 0)
            {
                float push = 1 - d / radius;
                a.Move = Mul(away, 3 + push * 9 * scale);
                a.Lift = 2 + push * 5 * scale;
            }
        }
        if (team != 2)
            for (int bi = 0; bi < BossCount; ++bi)
            {
                const FpsState::BossState& o = s.Bosses[bi];
                if (!o.Active || o.Dead) continue;
                float bd = DistanceXZ(o.P, p);
                if (bd >= radius + 2.6f) continue;
                float dmg = (lethal ? 260.0f : 135.0f) * Max(1.0f, scale * 0.8f) * (1.0f - Min(0.75f, bd / (radius + 2.6f)));
                Vec bdir = bd > 0.05f ? Normalize(Sub(o.P, p)) : V(0, 0, 1);
                BossDamage(b, bi, 0, dmg, bdir, Add(o.P, V(0, 1.4f, 0)));
            }
        OnIslandBlast(b, p, radius, scale, killer);
        Rubble(b, p, static_cast<int>(10 * scale), 9 * scale);
        float pd = DistanceXZ(p, s.Eye);
        if (pd < 60 * scale) s.Shake = Max(s.Shake, 1 - pd / (60 * scale));
        Vec chest = Sub(s.Eye, V(0, 0.8f, 0));
        float reach = Length(Sub(p, chest));
        if ((b.Config.Flags & FlagInteractive) && reach < radius + 1 && b.Player.Respawn <= 0 && b.Player.Shield <= 0
            && ClearSegment(s, p, chest))
        {
            s.Damage = 1;
            float t = reach / (radius + 1);
            bool own = killer == -1;
            float hurt = lethal && reach < radius * 0.5f && !own ? 200 : grenade ? 50 * (1 - 0.5f * t) : 110 * (1 - t);
            if (own) hurt *= 0.5f;
            HurtPlayer(b, hurt, killer == -1 ? DeathSelf : killer >= 0 || killer == DeathTank ? killer : DeathBlast, reach);
        }
        if (pd < 32 * scale && Dot(Normalize(Sub(p, s.Eye)), s.Forward) > 0.2f && ClearSegment(s, p, s.Eye)) s.BlastFlash = Max(s.BlastFlash, (1 - pd / (32 * scale)) * 0.5f);
        if (scale >= 1.4f && scale < 1.85f)
        {
            CraterFire& fire = s.CraterFires[s.CraterCursor];
            s.CraterCursor = (s.CraterCursor + 1) % MaxCraterFires;
            fire.P = p;
            fire.Life = b.Rng.Range(5, 9);
        }
    }

    void GrenadeBlast(Bench& b, const Grenade& g) { Blast(b, g.P, g.Team, 7, 1.25f, g.Owner, true); }

    void UpdateFires(Bench& b)
    {
        FpsState& s = *b.Fps;
        float dt = b.Dt;
        s.FireCarry += dt * 90 * s.FireCount;
        s.SmokeCarry += dt * 26 * s.FireCount;
        s.EmberCarry += dt * 18 * s.FireCount;
        int32_t index = 0;
        while (s.FireCarry >= 1 && s.FireCount > 0)
        {
            s.FireCarry -= 1;
            Vec c = s.Fires[index++ % s.FireCount];
            Vec p = Add(c, V(b.Rng.Range(-0.9f, 0.9f), b.Rng.Range(-0.3f, 0.3f), b.Rng.Range(-0.9f, 0.9f)));
            Particle* flame = Spawn(b, ParticleGlow, p, V(b.Rng.Range(-0.4f, 0.4f), b.Rng.Range(1.5f, 3.2f), b.Rng.Range(-0.4f, 0.4f)), 1.0f, b.Rng.Range(0.4f, 0.62f), 0.1f, b.Rng.Range(0.3f, 0.7f), b.Rng.Range(0.45f, 0.9f));
            flame->Gravity = -1.5f;
            flame->Drag = 1;
        }
        if (b.Config.Flags & FlagInteractive) s.SmokeCarry = 0;
        while (s.SmokeCarry >= 1 && s.FireCount > 0)
        {
            s.SmokeCarry -= 1;
            Vec c = s.Fires[index++ % s.FireCount];
            Particle* smoke = Spawn(b, ParticleSmoke, Add(c, V(b.Rng.Range(-0.5f, 0.5f), 1.2f, b.Rng.Range(-0.5f, 0.5f))), V(b.Rng.Range(-0.3f, 0.3f), b.Rng.Range(1.8f, 2.8f), b.Rng.Range(-0.3f, 0.3f)),
                0.07f, 0.065f, 0.06f, b.Rng.Range(0.5f, 0.9f), b.Rng.Range(3.5f, 5.5f));
            smoke->Drag = 0.3f;
            smoke->Gravity = -0.4f;
        }
        while (s.EmberCarry >= 1 && s.FireCount > 0)
        {
            s.EmberCarry -= 1;
            Vec c = s.Fires[index++ % s.FireCount];
            Particle* ember = Spawn(b, ParticleEmber, Add(c, V(b.Rng.Range(-0.6f, 0.6f), 0.5f, b.Rng.Range(-0.6f, 0.6f))), V(b.Rng.Range(-0.8f, 0.8f), b.Rng.Range(2, 4.5f), b.Rng.Range(-0.8f, 0.8f)),
                1.0f, 0.5f, 0.15f, 0.025f, b.Rng.Range(1.5f, 3.0f));
            ember->Drag = 0.8f;
            ember->Gravity = -0.3f;
        }
        for (int i = 0; i < s.FireCount; i++)
            FrameLight(b, Add(s.Fires[i], V(0, 0.8f, 0)), 12, 1.0f, 0.5f, 0.15f, 2.0f + Sin(b.Time * 17 + i * 3) * 0.5f + Sin(b.Time * 29 + i) * 0.3f);
        s.AmbientCarry += dt * ((b.Config.Flags & FlagInteractive) ? 150 : 420);
        while (s.AmbientCarry >= 1)
        {
            s.AmbientCarry -= 1;
            Vec p = Add(s.Eye, V(b.Rng.Range(-35, 35), b.Rng.Range(-1.5f, 9), b.Rng.Range(-35, 35)));
            if (p.Y < 0.2f) p.Y = 0.2f;
            bool spark = (b.Config.Flags & FlagInteractive) || b.Rng.Unit() < 0.35f;
            Particle* mote = Spawn(b, spark ? ParticleEmber : ParticleSmoke, p, V(b.Rng.Range(-0.3f, 0.3f), b.Rng.Range(0.05f, 0.4f), b.Rng.Range(-0.3f, 0.3f)),
                spark ? 1.0f : 0.6f, spark ? 0.45f : 0.56f, spark ? 0.12f : 0.5f, spark ? 0.018f : 0.035f, b.Rng.Range(4, 6));
            mote->Drag = 0.2f;
        }
    }



    void UpdateSticky(Bench& b, Grenade& g)
    {
        FpsState& s = *b.Fps;
        float dt = b.Dt;
        if (!g.Stuck)
        {
            g.V.Y -= 9.8f * dt;
            Vec next = Mad(g.P, g.V, dt);
            g.Spin += dt * 9;
            g.Fuse -= dt;
            auto onHull = [&](Vec center, Vec heading, float halfLength, float halfWidth, float height)
            {
                Vec rel = Sub(next, center), side = V(heading.Z, 0, -heading.X);
                return Abs(Dot(rel, heading)) < halfLength + 0.3f && Abs(Dot(rel, side)) < halfWidth + 0.3f && rel.Y > -0.3f && rel.Y < height + 0.3f;
            };
            for (int k = 0; k < s.TankCount && !g.Stuck; k++)
                if (s.Tanks[k].Team != g.Team && s.Tanks[k].Dead <= 0 && onHull(s.Tanks[k].P, s.Tanks[k].Heading, 3.6f, 1.9f, 2.4f))
                { g.Stuck = 1; g.Attached = 1000 + k; g.Offset = Sub(next, s.Tanks[k].P); }
            for (int bi = 0; bi < BossCount && !g.Stuck; ++bi)
            {
                const FpsState::BossState& o = s.Bosses[bi];
                if (!o.Active || o.Dead) continue;
                Vec bc = Add(o.P, V(0, 1.4f, 0));
                if (Length(Sub(bc, next)) > 1.85f) continue;
                g.Stuck = 1;
                g.Attached = 2000 + bi;
                g.Offset = Sub(next, o.P);
            }
            for (int i = 0; i < s.Actors && !g.Stuck; i++)
            {
                const Actor& a = s.Bots[i];
                if (a.Team == g.Team || a.Dead > 0) continue;
                Vec chest = ActorChest(a);
                if (Length(Sub(chest, next)) > 0.6f && Length(Sub(Add(a.P, V(0, 0.6f, 0)), next)) > 0.55f) continue;
                g.Stuck = 1;
                g.Attached = i;
                g.Offset = Sub(chest, a.P);
                next = chest;
            }
            float floor = TerrainAt(s.Terrain, next.X, next.Z) + 0.06f;
            if (!g.Stuck && (next.Y < floor || InsideCover(s, next) || g.Fuse <= 0))
            {
                g.Stuck = 1;
                if (next.Y < floor) next.Y = floor;
                else if (InsideCover(s, next)) next = g.P;
            }
            g.P = next;
            if (!g.Stuck) return;
            g.V = V(0, 0, 0);
            g.Fuse = StickFuse;
            g.Beep = 0;
            EmitAt(b, Stick, 0.32f, g.P, 60);
            Spawn(b, ParticleGlow, g.P, V(0, 0, 0), 0.4f, 0.7f, 1.0f, 0.5f, 0.12f);
        }
        if (g.Attached >= 2000) g.P = Add(s.Bosses[g.Attached - 2000].P, g.Offset);
        else if (g.Attached >= 1000) g.P = Add(s.Tanks[g.Attached - 1000].P, g.Offset);
        else if (g.Attached >= 0) g.P = Add(s.Bots[g.Attached].P, g.Offset);
        g.Fuse -= dt;
        g.Beep -= dt;
        if (g.Beep <= 0)
        {
            EmitAt(b, Beep, 0.3f, g.P, 45);
            g.Beep = 0.08f + 0.3f * Clamp(g.Fuse / StickFuse, 0, 1);
        }
        if (g.Fuse <= 0)
        {
            float rad = s.ThermiteUnlocked ? 11.5f : 9.5f;
            float sc = s.ThermiteUnlocked ? 2.2f : 1.8f;
            Blast(b, g.P, g.Team, rad, sc, -1, false, true);
            if (s.ThermiteUnlocked)
            {
                Vec floorP = V(g.P.X, GroundUnder(s, V(g.P.X, g.P.Y + 0.5f, g.P.Z), 0.25f), g.P.Z);
                AddAcid(s, floorP, 4.0f, 7.5f, 3);
            }
            g.Active = 0;
        }
    }

    void UpdateGrenades(Bench& b)
    {
        FpsState& s = *b.Fps;
        float dt = b.Dt;
        for (int k = 0; k < MaxGrenades; k++)
        {
            Grenade& g = s.Grenades[k];
            if (!g.Active) continue;
            if (g.Sticky)
            {
                UpdateSticky(b, g);
                continue;
            }
            g.V.Y -= 9.8f * dt;
            float distance = Length(g.V) * dt;
            Vec dir = Normalize(g.V), normal;
            float hit = FpsRayCoverNormal(s, g.P, dir, distance + 0.07f, normal);
            if (hit < distance + 0.07f)
            {
                g.P = Mad(g.P, dir, Max(0, hit - 0.07f));
                if (!g.Landed && normal.Y > 0.55f)
                {
                    g.Landed = true;
                    if (g.Team == 0) g.Fuse = Max(g.Fuse, 2.0f + dt);
                }
                float along = Dot(g.V, normal);
                if (along < 0) g.V = Sub(Mul(g.V, 0.55f), Mul(normal, along * 0.85f));
            }
            else g.P = Mad(g.P, dir, distance);
            g.Spin += dt * 14 * Min(1.0f, Length(g.V) * 0.2f);
            g.Fuse -= dt;
            if (g.Fuse <= 0) { GrenadeBlast(b, g); g.Active = 0; }
        }
    }

    bool SquadBossAim(const FpsState& s, int index, Vec eye, Vec& target);
    const float SquadRecall = 9.0f, SquadRegroup = 15.0f;

    void FpsBotThink(Bench& b, int32_t first, int32_t end)
    {
        FpsState& s = *b.Fps;
        for (int32_t n = first; n < end; n++)
        {
            int32_t i = s.Nearby[n];
            Actor& a = s.Bots[i];
            if (a.Dead > 0) { a.Visible = 0; continue; }
            if (a.Team == 2) { ZombieThink(b, a, i); continue; }
            Vec eye = Add(a.P, V(0, Lerp(Lerp(1.62f, 1.18f, a.Crouch), 0.4f, a.Prone), 0));
            Vec toPlayer = Sub(s.Eye, eye);
            float playerDistance = Length(toPlayer);
            a.Visible = playerDistance < ((b.Config.Flags & FlagInteractive) ? 150 : 80) && FpsRayCover(s, eye, Mul(toPlayer, 1.0f / Max(playerDistance, 0.01f)), playerDistance) >= playerDistance - 0.5f ? 1 : 0;
            if (a.Think > 0) continue;
            int32_t candidates[4];
            float distances[4];
            int32_t count = 0;
            bool play = (b.Config.Flags & FlagInteractive) != 0;
            int32_t previous = a.Enemy;
            for (int32_t k = 0; k <= s.NearbyCount; k++)
            {
                int32_t j = k < s.NearbyCount ? s.Nearby[k] : s.Actors;
                float d, range;
                if (j == s.Actors)
                {
                    if (a.Team != 0 || b.Player.Respawn > 0) continue;
                    range = playerDistance;
                    if (play && previous != s.Actors && s.PlayerAttackers >= MaxPlayerAttackers && range > 12 && a.Hit <= 0) continue;
                    d = range + (play ? 6.0f : 0.0f);
                }
                else
                {
                    const Actor& o = s.Bots[j];
                    if (o.Team == a.Team || o.Dead > 0) continue;
                    range = DistanceXZ(o.P, a.P);
                    d = range - (play && a.Team == 1 && s.WasAttacking[j] ? 25.0f : 0.0f);
                }
                if (range > (a.Hit <= 0 && a.Chase <= 0 ? 55.0f : 75.0f)) continue;
                int32_t at;
                if (count < 4) at = count++;
                else { if (d >= distances[3]) continue; at = 3; }
                while (at > 0 && distances[at - 1] > d) { distances[at] = distances[at - 1]; candidates[at] = candidates[at - 1]; at--; }
                distances[at] = d;
                candidates[at] = j;
            }
            a.Enemy = -1;
            for (int32_t k = 0; k < count; k++)
            {
                int32_t j = candidates[k];
                Vec target = j == s.Actors ? Sub(s.Eye, V(0, 0.3f, 0)) : ActorChest(s.Bots[j]);
                Vec to = Sub(target, eye);
                float d = Length(to);
                if (FpsRayCover(s, eye, Mul(to, 1.0f / Max(d, 0.01f)), d) >= d - 0.6f)
                {
                    a.Enemy = j;
                    if (play && j != previous && !a.BossTarget)
                    {
                        a.Cooldown = Max(a.Cooldown, (a.Team ? 0.25f : 0.4f) + (i % 5) * 0.06f + Min(0.45f, d * 0.006f));
                        a.Burst = 0;
                    }
                    break;
                }
            }
            if (a.Team == 1 && play)
            {
                int previousBoss = a.BossTarget;
                a.BossTarget = 0;
                if (Length(Sub(a.P, b.Player.Feet)) > SquadRecall) a.Enemy = -1;
                else if (b.Player.Playing && a.Knock <= 0 && (a.Enemy < 0 ||
                    (a.Enemy < s.Actors && DistanceXZ(a.P, s.Bots[a.Enemy].P) > (a.Look == LookBeacon ? 6 : 12))))
                {
                    for (int k = 0; k < BossCount; k++)
                    {
                        Vec mark;
                        if (!SquadBossAim(s, k, eye, mark)) continue;
                        a.BossTarget = k + 1;
                        a.Enemy = -1;
                        if (previousBoss != k + 1) { a.Cooldown = Max(a.Cooldown, 0.24f); a.Burst = 0; }
                        break;
                    }
                }
            }
            if (!b.Player.Playing) a.Enemy = -1;
        }
    }

    void LimitAttackers(FpsState& s)
    {
        int chosen[MaxPlayerAttackers];
        for (int& index : chosen) index = -1;
        float ranges[MaxPlayerAttackers] = {};
        s.PlayerAttackers = 0;
        for (int n = 0; n < s.NearbyCount; ++n)
        {
            int i = s.Nearby[n];
            Actor& a = s.Bots[i];
            if (a.Team != 0 || a.Dead > 0 || a.Enemy != s.Actors) continue;
            Vec diff = Sub(s.Eye, a.P);
            float distance = Dot(diff, diff);
            for (int j = 0; j < MaxPlayerAttackers; ++j)
            {
                if (chosen[j] >= 0 && distance >= ranges[j]) continue;
                int old = chosen[j];
                float previous = ranges[j];
                chosen[j] = i;
                ranges[j] = distance;
                i = old;
                distance = previous;
                if (i < 0) break;
            }
            if (i < 0) ++s.PlayerAttackers;
            else
            {
                s.Bots[i].Enemy = -1;
                s.Bots[i].Think = 0.14f;
            }
        }
    }

    bool ProneSight(const FpsState& s, const Actor& a, Vec enemy)
    {
        Vec eye = Add(a.P, V(0, 0.42f, 0));
        Vec to = Sub(enemy, eye);
        float d = Length(to);
        return d > 0.1f && FpsRayCover(s, eye, Mul(to, 1.0f / d), d) >= d - 0.6f;
    }


    bool SteerActor(FpsState& s, Actor& a, Vec velocity, float dt)
    {
        Vec before = a.P;
        Vec move = a.Move;
        float speed = a.Speed, phase = a.Phase;
        if (s.Terrain)
        {
            MoveActor(a, velocity, dt);
            auto open = [&](Vec p) { return DistanceXZ(p, s.Eye) > 1.6f && !ActorBlocked(s, p, 0.6f); };
            if (open(a.P)) return true;
            Vec want = velocity;
            if (DistanceXZ(a.P, s.Eye) <= 1.6f)
            {
                Vec away = Normalize(V(before.X - s.Eye.X, 0, before.Z - s.Eye.Z));
                Vec side = V(-away.Z, 0, away.X);
                want = Add(Mul(side, Dot(side, velocity) < 0 ? -3.2f : 3.2f), away);
            }
            Vec slide = Abs(want.X) > Abs(want.Z) ? V(want.X, 0, 0) : V(0, 0, want.Z);
            const Vec tries[] = { want, slide, Sub(want, slide) };
            for (Vec v : tries)
            {
                if (Dot(v, v) < 0.01f || !open(Mad(before, v, dt))) continue;
                a.P = Mad(before, v, dt);
                a.Move = v;
                a.Speed = Length(v);
                a.Phase = phase + a.Speed * dt * a.Stride;
                return true;
            }
            if (Dot(want, want) > 0.01f && a.Route.Probe <= 0.22f)
            {
                Vec direction = Normalize(want);
                const float turns[] = { 0.8f, -0.8f, 1.57f, -1.57f, 2.36f, -2.36f, Pi };
                for (float angle : turns)
                {
                    Vec tangent = RotateY(direction, angle);
                    Vec step = Mad(before, tangent, dt * 2.8f);
                    Vec corner = Mad(before, tangent, 1.2f);
                    if (!open(step) || !open(Mad(before, tangent, 0.6f)) || !open(corner)) continue;
                    a.P = step;
                    a.Move = Mul(tangent, 2.8f);
                    a.Speed = 2.8f;
                    a.Phase = phase + a.Speed * dt * a.Stride;
                    a.Route.Corners[0] = corner;
                    a.Route.Count = 1;
                    a.Route.At = 0;
                    a.Route.Probe = 0.45f;
                    return true;
                }
            }
            a.P = before;
            a.Move = V(0, 0, 0);
            a.Speed = 0;
            a.Phase = phase;
            return false;
        }
        const float tries[5] = { 0, 0.8f, -0.8f, 1.6f, -1.6f };
        for (int k = 0; k < 5; k++)
        {
            a.P = before;
            a.Move = move;
            a.Speed = speed;
            a.Phase = phase;
            MoveActor(a, RotateY(velocity, tries[k]), dt);
            if (!ActorBlocked(s, a.P, 0.6f) && DistanceXZ(a.P, s.Eye) > 1.6f) return k == 0;
        }
        a.P = before;
        a.Move = V(0, 0, 0);
        a.Speed = 0;
        return false;
    }

    void UpdateBots(Bench& b)
    {
        FpsState& s = *b.Fps;
        float dt = b.Dt;
        const bool manual = (b.Config.Flags & FlagInteractive) != 0;
        if (s.Navigation) MarkTraffic(s, nullptr);
        for (int n = 0; n < s.NearbyCount; n++)
        {
            int i = s.Nearby[n];
            Actor& a = s.Bots[i];
            if (a.Team == 1 && !IslandMatesLanded)
            {
                float heliYaw;
                Vec door = IslandHeliDoor(b, IslandHeliTime(b), heliYaw);
                Vec f = V(Sin(heliYaw), 0, Cos(heliYaw)), r = V(Cos(heliYaw), 0, -Sin(heliYaw));
                if (!b.Player.Playing)
                {
                    a.P = Add(door, Add(Mul(r, -1.55f), Add(Mul(f, -0.6f + i * 1.15f), V(0, -0.85f, 0))));
                    a.Facing = r;
                    a.Move = V(0, 0, 0);
                    a.Enemy = -1;
                    continue;
                }
                a.P = Add(V(door.X, 0, door.Z), Add(Mul(r, 2.4f + (i % 2) * 1.2f), Mul(f, -1.8f + i * 1.8f)));
                a.P.Y = TerrainAt(s.Terrain, a.P.X, a.P.Z);
                a.Facing = V(0, 0, 1);
                if (i == s.SquadCount - 1) IslandMatesLanded = true;
            }
            if (a.Dead > 0)
            {
                a.Dead = Max(0.001f, static_cast<float>(s.PlayTime - a.RespawnAt + ActorRespawnDelay(b, a)));
                float floor = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f);
                if (a.Lift != 0 || a.P.Y > floor + 0.01f)
                {
                    a.P = Mad(a.P, a.Move, dt);
                    a.P.Y += a.Lift * dt;
                    a.Lift -= 9.8f * dt;
                    floor = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f);
                    if (a.P.Y <= floor) { a.P.Y = floor; a.Lift = 0; a.Move = V(0, 0, 0); }
                }
                else if (a.DeathRoll != 0 && Dot(a.Move, a.Move) > 0.01f)
                {
                    Vec next = Mad(a.P, a.Move, dt);
                    if (ActorBlocked(s, next, 0.4f)) a.Move = V(0, 0, 0);
                    else { a.P = next; a.P.Y = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f); }
                    a.Move = Mul(a.Move, Max(0.0f, 1 - dt * 3.5f));
                }
                if (s.PlayTime >= a.RespawnAt)
                {
                    if (IslandBenchMode && a.Team != 1)
                    {
                        Vec home = a.PostA, other = a.PostB;
                        int32_t kind = a.Kind, look = a.Look, tag = a.Tag, hold = a.Post;
                        InitUnit(b, a, home, kind, look, tag, hold);
                        a.PostB = other;
                    }
                    else if (a.Team == 1)
                    {
                        Vec back = V(-Sin(b.Player.Yaw), 0, -Cos(b.Player.Yaw));
                        a.P = Mad(b.Player.Feet, back, 3.0f);
                        if (ActorBlocked(s, a.P, 0.4f)) a.P = b.Player.Feet;
                        a.P.Y = GroundUnder(s, V(a.P.X, b.Player.Feet.Y + 0.4f, a.P.Z), 0.3f);
                        a.Dead = 0; a.Hp = 100; a.Ammo = 30; a.Enemy = -1; a.Prone = a.WantProne = a.ProneTimer = 0; a.Chase = 0;
                        a.DeathRoll = a.DeathTwist = 0; a.Move = V(0, 0, 0); a.Lift = 0;
                    }
                }
                continue;
            }
            if (a.Hit > 0) a.Hit -= dt;
            if (i >= s.SquadCount && ActorBlocked(s, a.P, 0.3f))
            {
                for (int ring = 1; ring <= 4; ring++)
                {
                    bool moved = false;
                    for (int k = 0; k < 8 && !moved; k++)
                    {
                        float ang = k * 0.785f;
                        Vec q = V(a.P.X + Cos(ang) * ring * 0.4f, a.P.Y, a.P.Z + Sin(ang) * ring * 0.4f);
                        if (!ActorBlocked(s, q, 0.3f)) { a.P = q; a.Route.Count = a.Route.At = 0; moved = true; }
                    }
                    if (moved) break;
                }
            }
            if (a.Team == 1 && a.Knock > 0)
            {
                a.Knock -= dt;
                a.KnockT += dt;
                a.Enemy = -1;
                a.Move = V(0, 0, 0);
                a.Speed = 0;
                a.P.Y = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f);
                continue;
            }
            if (a.Team == 2) { UpdateZombie(b, a, i, dt); IslandActorVoice(b, a, i); continue; }
            if (a.Slide > 0)
            {
                a.Slide -= dt;
                if (b.Rng.Unit() < dt * 40)
                {
                    Particle* dust = Spawn(b, ParticleSmoke, Add(Mad(a.P, Normalize(V(a.Facing.X, 0, a.Facing.Z)), 0.5f), V(b.Rng.Range(-0.2f, 0.2f), 0.1f, b.Rng.Range(-0.2f, 0.2f))),
                        V(b.Rng.Range(-0.5f, 0.5f), b.Rng.Range(0.3f, 0.9f), b.Rng.Range(-0.5f, 0.5f)), 0.5f, 0.44f, 0.34f, b.Rng.Range(0.3f, 0.55f), b.Rng.Range(0.8f, 1.4f));
                    dust->Drag = 1.5f;
                }
            }
            if (a.Throw > 0)
            {
                a.Throw -= dt;
                if (!a.ThrowReleased && a.Throw < ThrowTime * 0.5f)
                {
                    a.ThrowReleased = 1;
                    ThrowGrenade(s, Add(Add(a.P, V(0, 1.95f, 0)), Mul(Normalize(V(a.Facing.X, 0, a.Facing.Z)), 0.35f)), a.ThrowAt, a.Team, i);
                }
            }
            const bool campaignEnemy = manual && a.Team == 0;
            if (a.Think <= 0) a.Think = campaignEnemy ? 0.14f + (i % 4) * 0.02f : 0.22f + (i % 5) * 0.03f;
            Vec enemy = V(0, 0, 0);
            bool engaged = false;
            bool mate = a.Team == 1 && manual;
            float spacing = mate ? Length(Sub(a.P, b.Player.Feet)) : 0;
            if (mate && (spacing > SquadRecall || !b.Player.Playing)) { a.BossTarget = 0; a.Enemy = -1; }
            if (mate && a.BossTarget > 0)
            {
                engaged = SquadBossAim(s, a.BossTarget - 1, Add(a.P, V(0, Lerp(1.45f, 1.05f, a.Crouch), 0)), enemy);
                if (!engaged) { a.BossTarget = 0; a.Think = 0; }
            }
            else if (a.Enemy == s.Actors) { enemy = Sub(s.Eye, V(0, 0.35f, 0)); engaged = true; }
            else if (a.Enemy >= 0 && s.Bots[a.Enemy].Dead <= 0) { enemy = ActorChest(s.Bots[a.Enemy]); engaged = true; }
            else a.Enemy = -1;
            if (a.Reload > 0) { a.Reload -= dt; if (a.Reload <= 0) a.Ammo = 30; }
            Vec flat = Normalize(V(a.Facing.X, 0, a.Facing.Z));
            Vec velocity = V(0, 0, 0);
            if (engaged)
            {
                a.StuckTimer = 0;
                if (a.Slide > 0.25f) a.Slide = 0.25f;
                a.Aim = Min(1.0f, a.Aim + dt * (campaignEnemy ? 5.8f : 3.5f));
                Vec look = V(enemy.X - a.P.X, 0, enemy.Z - a.P.Z);
                float horizontal = Max(1.0f, Length(look));
                a.Facing = Normalize(LerpVec(flat, Mul(look, 1.0f / horizontal), 1 - ExpNeg(dt * (campaignEnemy ? 14.0f : 9.0f))));
                float muzzleY = a.P.Y + Lerp(1.45f, 1.05f, a.Crouch);
                a.AimPitch = Clamp((enemy.Y - muzzleY) / horizontal, -0.6f, 0.6f);
                a.StrafeTimer -= dt;
                if (a.StrafeTimer <= 0)
                {
                    float roll = b.Rng.Unit();
                    if (manual)
                    {
                        float keep = a.Strafe != 0 && roll < 0.55f ? a.Strafe : (b.Rng.Unit() < 0.5f ? -1.0f : 1.0f);
                        bool hold = b.Rng.Unit() < 0.18f;
                        a.Strafe = hold ? 0.0f : keep;
                        a.Advance = hold ? 0.0f : b.Rng.Range(-0.35f, 0.5f);
                        a.StrafeTimer = hold ? b.Rng.Range(0.6f, 1.1f) : b.Rng.Range(1.2f, 2.6f);
                    }
                    else
                    {
                        a.Strafe = roll < 0.35f ? -1.0f : roll < 0.7f ? 1.0f : 0.0f;
                        a.StrafeTimer = b.Rng.Range(0.7f, 1.8f);
                    }
                    a.WantCrouch = (a.Hp < 60 ? b.Rng.Unit() < 0.6f : b.Rng.Unit() < 0.25f) ? 1.0f : 0.0f;
                }
                if (!manual) { if (a.WantCrouch < 0.5f) velocity = Mul(V(flat.Z, 0, -flat.X), a.Strafe * 2.4f); }
                else
                {
                    Vec step = Mad(Mul(V(flat.Z, 0, -flat.X), a.Strafe * (a.WantCrouch < 0.5f ? 2.0f : 1.0f)), flat, a.Advance * (a.WantCrouch < 0.5f ? 1.4f : 0.6f));
                    velocity = LerpVec(a.Move, step, 1 - ExpNeg(dt * 2.5f));
                    a.LastSeen = enemy;
                    a.Chase = a.Team == 0 ? 10.0f + (i % 5) : i % 3 ? 5.0f + (i % 5) : 0.0f;
                }
                if (manual)
                {
                    float gap = DistanceXZ(enemy, a.P);
                    Vec toEnemy = Mul(V(enemy.X - a.P.X, 0, enemy.Z - a.P.Z), 1.0f / Max(gap, 0.1f));
                    a.CoverTimer -= dt;
                    a.WantProne = 0;
                    if (a.ProneTimer > 0 && (gap < 15 || a.Hp < 50)) a.ProneTimer = -b.Rng.Range(6, 10);
                    if (a.Hp < 50 && i % 5 >= 2)
                    {
                        if (a.CoverTimer <= 0) { a.CoverAt = FindCover(s, a.P, enemy); a.CoverTimer = 2.5f; }
                        Vec corner = Approach(s, a.Route, a.P, a.CoverAt, dt, NavFoot);
                        Vec to = V(corner.X - a.P.X, 0, corner.Z - a.P.Z);
                        float d = Length(to);
                        if (d > 0.1f && DistanceXZ(a.CoverAt, a.P) > 1.2f) { velocity = Mul(to, (campaignEnemy ? 4.9f : 4.4f) / d); a.WantCrouch = 0; }
                        else a.WantCrouch = 1;
                    }
                    else if (i % (campaignEnemy ? 3 : 4) == 0 && gap > (campaignEnemy ? 12 : 14))
                    {
                        Vec side = V(toEnemy.Z, 0, -toEnemy.X);
                        float sideSpeed = campaignEnemy ? 3.8f : 3.2f;
                        if (i % (campaignEnemy ? 6 : 8) == 0) sideSpeed = -sideSpeed;
                        velocity = Add(Mul(side, sideSpeed), Mul(toEnemy, campaignEnemy ? 1.85f : 1.4f));
                        a.WantCrouch = 0;
                    }
                    else if (gap > 35 && i % 4 == 1 && a.Hp >= 50 && a.ProneTimer >= 0 && (a.ProneTimer > 0 || ProneSight(s, a, enemy)))
                    { velocity = V(0, 0, 0); a.WantProne = 1; }
                    if (a.Alert > 0)
                    {
                        a.Alert -= dt;
                        velocity = V(0, 0, 0);
                        a.Aim = Min(a.Aim, 0.25f);
                    }
                    else if (a.ReactTimer > 0)
                    {
                        a.ReactTimer -= dt;
                        if (a.React == 1)
                        {
                            Vec corner = Approach(s, a.Route, a.P, a.CoverAt, dt, NavFoot);
                            Vec to = V(corner.X - a.P.X, 0, corner.Z - a.P.Z);
                            float dc = Length(to);
                            if (dc > 0.1f && DistanceXZ(a.CoverAt, a.P) > 1.2f) { velocity = Mul(to, 4.6f / dc); a.WantCrouch = 0; }
                            else { velocity = V(0, 0, 0); a.WantCrouch = 1; }
                        }
                        else if (a.React == 2) { velocity = V(0, 0, 0); a.WantProne = 1; }
                        else { velocity = Mul(velocity, 0.3f); a.WantCrouch = (i & 1) ? 1.0f : 0.0f; }
                    }
                }
                a.Cooldown -= dt;
                int32_t role = a.Team == 0 ? a.Look : 0;
                if (role == LookShield)
                {
                    a.WantProne = 0;
                    const bool closing = DistanceXZ(enemy, a.P) > (campaignEnemy ? 5.5f : 6.5f);
                    float speed = closing ? (campaignEnemy ? 2.65f : 2.1f) : (campaignEnemy ? 0.55f : 0.4f);
                    Vec approach = Mul(Normalize(V(enemy.X - a.P.X, 0, enemy.Z - a.P.Z)), speed);
                    velocity = LerpVec(a.Move, approach, 1 - ExpNeg(dt * (campaignEnemy ? 4.2f : 3.5f)));
                }
                if (role == LookSniper)
                {
                    velocity = V(0, 0, 0);
                    a.WantCrouch = 1;
                    if (a.Windup > 0)
                    {
                        a.Windup -= dt;
                        if (a.Windup > 0.26f) a.ThrowAt = enemy;
                        if (a.Windup <= 0)
                        {
                            ActorPose pose = PoseOf(a);
                            Vec stock, gunDir;
                            ActorGun(a, pose, stock, gunDir);
                            Vec snipeMuzzle = Mad(stock, gunDir, RifleLength);
                            Vec snipeDir = Normalize(Sub(a.ThrowAt, snipeMuzzle));
                            EmitAt(b, ScarShot, 0.55f, snipeMuzzle, 95);
                            FpsShoot(b, snipeMuzzle, snipeDir, i, 25.0f, 100.0f, 220.0f);
                            a.Cooldown = campaignEnemy ? 2.2f : 2.8f;
                            a.Ammo--;
                            if (a.Ammo <= 0) a.Reload = 2.5f;
                        }
                    }
                }
                if (role == LookMortar)
                {
                    velocity = V(0, 0, 0);
                    a.WantCrouch = 1;
                    if (a.SpecialTimer > 0)
                    {
                        a.SpecialTimer -= dt;
                        if (a.SpecialTimer <= 0)
                        {
                            Blast(b, a.CoverAt, 0, 6.2f, 1.3f, i, true, false);
                            a.Cooldown = campaignEnemy ? 3.8f : 4.6f;
                        }
                    }
                }
                bool ready = false;
                Vec muzzle = V(0, 0, 0);
                if (a.Cooldown <= 0 && a.Reload <= 0 && a.Aim > 0.9f && a.Windup <= 0 && a.SpecialTimer <= 0)
                {
                    ActorPose pose = PoseOf(a);
                    Vec stock, gunDir;
                    ActorGun(a, pose, stock, gunDir);
                    muzzle = Mad(stock, gunDir, RifleLength);
                    Vec to = Sub(enemy, muzzle);
                    float range = Length(to);
                    Vec toDir = Mul(to, 1.0f / Max(range, 0.01f));
                    if (Dot(gunDir, toDir) > 0.96f)
                    {
                        if (FpsRayCover(s, muzzle, toDir, range) >= range - 0.6f) ready = true;
                        else { a.Think = 0; a.Cooldown = 0.2f; }
                    }
                }
                if (ready && a.Throw <= 0)
                {
                    if (role == LookSniper)
                    {
                        a.Windup = campaignEnemy ? 1.15f : 1.35f;
                        a.ThrowAt = enemy;
                        EmitAt(b, Ping, 0.28f, muzzle, 85);
                    }
                    else if (role == LookMortar && DistanceXZ(enemy, a.P) > 10.0f)
                    {
                        a.SpecialTimer = campaignEnemy ? 1.9f : 2.2f;
                        a.CoverAt = V(enemy.X, GroundUnder(s, V(enemy.X, enemy.Y + 0.6f, enemy.Z), 0.3f), enemy.Z);
                        EmitAt(b, Thud, 0.42f, a.P, 85);
                        Particle* launch = Spawn(b, ParticleSmoke, Add(a.P, V(0, 1.4f, 0)), V(0, 4.2f, 0), 0.7f, 0.68f, 0.62f, 0.35f, 1.1f);
                        launch->Drag = 1.5f;
                    }
                    else
                    {
                        float spread = 0.022f + (a.Speed > 1 ? 0.025f : 0) - a.Crouch * 0.008f + (a.Enemy == s.Actors ? 0.04f : 0) + (a.Hit > 0 ? 0.03f : 0);
                        if (manual)
                        {
                            spread += (a.Burst < 3 ? 0.02f : 0) - a.Prone * 0.01f;
                            if (campaignEnemy) spread *= (role == LookHelix || role == LookOfficer) ? 0.55f : 0.68f;
                            else spread *= 0.75f;
                        }
                        float damage = 0;
                        if (role == LookGunner) { spread += 0.008f; damage = 7.0f; }
                        if (role == LookShield) { spread += 0.01f; damage = 6.5f; }
                        Vec dir = Normalize(Add(Normalize(Sub(enemy, muzzle)), V(b.Rng.Range(-spread, spread), b.Rng.Range(-spread, spread) * 0.7f, b.Rng.Range(-spread, spread))));
                        FpsShoot(b, muzzle, dir, i, damage);
                        a.Ammo--;
                        a.Burst++;
                        const int burstSize = (campaignEnemy ? 4 : 3) + i % 3;
                        a.Cooldown = a.Burst % burstSize == 0
                            ? b.Rng.Range(campaignEnemy ? 0.28f : 0.35f, campaignEnemy ? 0.65f : 0.9f) : 0.1f;
                        if (role == LookGunner) a.Cooldown = a.Burst % 14 == 0 ? (campaignEnemy ? 1.15f : 1.5f) : 0.075f;
                        if (role == LookShield) a.Cooldown = a.Burst % 3 == 0 ? (campaignEnemy ? 0.8f : 1.05f) : 0.14f;
                        if (a.Ammo <= 0) { a.Reload = campaignEnemy ? 1.9f : 2.3f; a.Burst = 0; }
                    }
                }
                a.GrenadeTimer -= dt;
                float range = DistanceXZ(enemy, a.P);
                bool islandOk = a.Team == 0 && i % (campaignEnemy ? 2 : 3) == 0 && IslandGrenadeGap <= 0;
                if (islandOk && a.GrenadeTimer <= 0 && range > 8 && range < 34 && a.Reload <= 0 && a.Throw <= 0)
                {
                    a.Throw = ThrowTime;
                    a.ThrowReleased = 0;
                    a.ThrowAt = V(enemy.X + b.Rng.Range(-2, 2), enemy.Y - 1.0f, enemy.Z + b.Rng.Range(-2, 2));
                    IslandGrenadeGap = campaignEnemy ? 10.0f : 14.0f;
                    a.GrenadeTimer = b.Rng.Range(campaignEnemy ? 20.0f : 30.0f, campaignEnemy ? 35.0f : 50.0f);
                }
                if (a.Throw > 0) a.Aim = Min(a.Aim, 0.3f);
            }
            else
            {
                a.Windup = 0;
                a.SpecialTimer = 0;
                a.Aim = Max(0.0f, a.Aim - dt * 2);
                a.WantCrouch = 0;
                a.AimPitch = 0;
                {
                    if (a.Team == 1)
                    {
                        Vec fwd = V(Sin(b.Player.Yaw), 0, Cos(b.Player.Yaw)), side = V(fwd.Z, 0, -fwd.X);
                        Vec behind = Add(Mul(fwd, -2.4f - (i % 2) * 1.1f), Mul(side, mate ? -1.2f : (i - 1) * 2.1f));
                        a.Target = Add(b.Player.Feet, behind);
                        if (mate && (spacing > SquadRegroup || Abs(a.P.Y - b.Player.Feet.Y) > 3.5f || ActorBlocked(s, a.Target, 0.4f)))
                        {
                            for (int n = 0; n < 16; ++n)
                            {
                                Vec spot = Add(b.Player.Feet, Mul(RotateY(behind, (n % 8) * Pi * 0.25f), n < 8 ? 1.0f : 0.54f));
                                spot.Y = GroundUnder(s, Add(spot, V(0, 0.45f, 0)), 0.35f);
                                if (Abs(spot.Y - b.Player.Feet.Y) > 0.8f || ActorBlocked(s, spot, 0.4f) ||
                                    !ClearSegment(s, Add(b.Player.Feet, V(0, 1, 0)), Add(spot, V(0, 1, 0)))) continue;
                                a.Target = spot;
                                if (spacing > SquadRegroup || Abs(a.P.Y - b.Player.Feet.Y) > 3.5f)
                                {
                                    a.P = spot;
                                    a.Route = {};
                                    a.Speed = a.StuckTimer = 0;
                                }
                                break;
                            }
                        }
                    }
                    else if (Dot(a.PostB, a.PostB) > 0.01f && DistanceXZ(a.P, a.Target) < 1.2f)
                    {
                        a.Target = DistanceXZ(a.Target, a.PostA) < 0.5f ? a.PostB : a.PostA;
                        a.Pause = 2.2f + (i % 3) * 0.9f;
                    }
                }
                bool chasing = false;
                if (a.Chase > 0 && a.Team != 1)
                {
                    a.Chase -= dt;
                    float gap = DistanceXZ(a.P, a.LastSeen);
                    chasing = gap > 2.5f && gap < 60;
                    if (!chasing) a.Chase = 0;
                }
                Vec dest = chasing ? a.LastSeen : a.Target;
                Vec corner = Approach(s, a.Route, a.P, dest, dt, NavFoot);
                Vec d = V(corner.X - a.P.X, 0, corner.Z - a.P.Z);
                Vec want = Normalize(d);
                a.Facing = Normalize(LerpVec(flat, want, 1 - ExpNeg(dt * 5)));
                float pace = mate ? (spacing > 6 ? 9.7f : 5.4f) : chasing ? 5.6f : 4.6f;
                if (chasing) a.Aim = Max(a.Aim, 0.5f);
                if (a.Team == 0 && !chasing) pace = 1.5f;
                velocity = Mul(want, pace * Clamp(Dot(flat, want) * 0.7f + 0.4f, 0.3f, 1.0f));
                if (!chasing && DistanceXZ(a.P, dest) < (mate ? 1.15f : a.Team ? 2.5f : 1.0f)) velocity = V(0, 0, 0);
                a.SlideTimer -= dt;
                if (!(b.Config.Flags & FlagInteractive) && a.Slide <= 0 && a.SlideTimer <= 0 && a.Speed > 3.5f && Dot(flat, want) > 0.9f && DistanceXZ(a.P, a.Target) > 6)
                {
                    a.Slide = SlideTime;
                    a.SlideTimer = b.Rng.Range(7, 15);
                }
                if (a.Slide > 0) velocity = Mul(want, 4.6f * (1 + 0.9f * SlideAmount(a.Slide)));
                if (a.Reload <= 0 && a.Ammo < 15) { a.Reload = 2.3f; a.Burst = 0; }
            }
            if (mate && engaged && spacing > 5.8f)
            {
                Vec toward = Sub(b.Player.Feet, a.P);
                toward.Y = 0;
                velocity = Mul(Normalize(toward), 5.8f);
                a.WantCrouch = a.WantProne = 0;
            }
            a.Crouch = Lerp(a.Crouch, a.WantCrouch, 1 - ExpNeg(dt * 6));
            if (a.WantProne > 0.5f && a.ProneTimer == 0) a.ProneTimer = b.Rng.Range(4, 8);
            if (!engaged && a.ProneTimer > 1.5f) a.ProneTimer = 1.5f;
            if (a.ProneTimer > 0)
            {
                a.ProneTimer -= dt;
                a.WantProne = 1;
                if (a.ProneTimer <= 0) a.ProneTimer = -b.Rng.Range(6, 10);
            }
            else if (a.ProneTimer < 0)
            {
                a.ProneTimer = Min(0.0f, a.ProneTimer + dt);
                a.WantProne = 0;
            }
            if (!engaged && a.ProneTimer <= 0) a.WantProne = 0;
            a.Prone = Lerp(a.Prone, a.WantProne, 1 - ExpNeg(dt * 3.5f));
            if (a.Prone > 0.3f) velocity = V(0, 0, 0);
            if (a.Post) velocity = V(0, 0, 0);
            bool scanning = false;
            if (a.Team == 0 && !engaged && a.Chase <= 0)
            {
                if (a.Pause > 0) { a.Pause -= dt; velocity = V(0, 0, 0); }
                scanning = a.Post || a.Pause > 0;
                if (!scanning || Dot(a.BaseFacing, a.BaseFacing) < 0.5f) a.BaseFacing = Normalize(V(a.Facing.X, 0, a.Facing.Z));
            }
            if (!SteerActor(s, a, velocity, dt))
            {
                if (engaged) a.Strafe = -a.Strafe;
            }
            if (scanning)
            {
                Vec look = RotateY(a.BaseFacing, Sin(s.PlayTime * 0.45f + i * 1.3f) * 0.95f);
                a.Facing = Normalize(LerpVec(a.Facing, look, 1 - ExpNeg(dt * 3)));
            }
            if (s.Terrain && !engaged)
            {
                if (a.StuckTimer <= 0) a.StuckFrom = a.P;
                a.StuckTimer += dt;
                if (a.StuckTimer >= 0.75f)
                {
                    if (DistanceXZ(a.P, a.StuckFrom) < 0.55f)
                    {
                        a.Route.Count = a.Route.At = 0;
                        a.Route.Probe = 0;
                    }
                    a.StuckTimer = 0;
                }
            }
            if (s.Terrain) a.P.Y = GroundUnder(s, V(a.P.X, a.P.Y + 0.4f, a.P.Z), 0.25f);
            IslandActorVoice(b, a, i);
        }

        if (s.Navigation) ClearTraffic(*s.Navigation);
        const float personal = 1.2f;
        for (int pass = 0; pass < 3; pass++)
            for (int i = 0; i < s.NearbyCount; i++)
                for (int j = i + 1; j < s.NearbyCount; j++)
                {
                    Actor& p = s.Bots[s.Nearby[i]];
                    Actor& q = s.Bots[s.Nearby[j]];
                    if (Abs(p.P.Y - q.P.Y) > 1.8f) continue;
                    bool pFixed = p.Dead > 0, qFixed = q.Dead > 0;
                    if (p.Dead > 5.6f || q.Dead > 5.6f || (pFixed && qFixed) || p.Lift != 0 || q.Lift != 0) continue;
                    float dx = q.P.X - p.P.X, dz = q.P.Z - p.P.Z, d2 = dx * dx + dz * dz;
                    float reach = (pFixed || qFixed) ? personal * 0.8f : personal;
                    if (d2 >= reach * reach || d2 < 1e-6f) continue;
                    float d = Sqrt(d2), overlap = (reach - d) / d;
                    float pShare = pFixed ? 0 : qFixed ? 1.0f : 0.5f, qShare = 1 - pShare;
                    Vec pBefore = p.P, qBefore = q.P;
                    p.P.X -= dx * overlap * pShare; p.P.Z -= dz * overlap * pShare;
                    q.P.X += dx * overlap * qShare; q.P.Z += dz * overlap * qShare;
                    if (ActorBlocked(s, p.P, 0.6f)) p.P = pBefore;
                    if (ActorBlocked(s, q.P, 0.6f)) q.P = qBefore;
                }
        auto separate = [&](Vec center, Vec heading, float halfLength, float halfWidth)
        {
            Vec side = V(heading.Z, 0, -heading.X);
            for (int i = 0; i < s.Actors; i++)
            {
                Actor& a = s.Bots[i];
                Vec rel = Sub(a.P, center);
                if (a.Dead > 0 || rel.Y > 2.4f || rel.Y < -1.5f) continue;
                float along = Dot(rel, heading), across = Dot(rel, side);
                if (Abs(along) >= halfLength || Abs(across) >= halfWidth) continue;
                float outAlong = halfLength - Abs(along), outAcross = halfWidth - Abs(across);
                Vec sideways = Mad(a.P, side, across >= 0 ? outAcross : -outAcross);
                Vec end = Mad(a.P, heading, along >= 0 ? outAlong : -outAlong);
                Vec next = outAcross < outAlong ? sideways : end;
                if (ActorBlocked(s, next, 0.6f))
                {
                    next = outAcross < outAlong ? end : sideways;
                    if (ActorBlocked(s, next, 0.6f)) continue;
                }
                if (s.Terrain) next.Y = TerrainAt(s.Terrain, next.X, next.Z);
                a.P = next;
            }
        };
        for (int k = 0; k < s.TankCount; k++) separate(s.Tanks[k].P, s.Tanks[k].Heading, 3.9f, 2.3f);

        for (int i = 0; i < s.Actors; i++)
        {
            Actor& a = s.Bots[i];
            float dx = a.P.X - s.Eye.X, dz = a.P.Z - s.Eye.Z, d = Sqrt(dx * dx + dz * dz);
            if (a.Dead > 5.6f || Abs(a.P.Y - b.Player.Feet.Y) > 2.0f) continue;
            float clearance = a.Dead > 0 ? 2.2f : 1.6f;
            if (d >= clearance) continue;
            Vec dir = d > 1e-3f ? V(dx / d, 0, dz / d) : V(1, 0, 0);
            Vec pushed = V(s.Eye.X + dir.X * clearance, a.P.Y, s.Eye.Z + dir.Z * clearance);
            float radius = 0.6f;
            if (!ActorBlocked(s, pushed, radius)) a.P = pushed;
            else
            {
                Vec side = V(-dir.Z, 0, dir.X);
                Vec alt = V(s.Eye.X + side.X * clearance, a.P.Y, s.Eye.Z + side.Z * clearance);
                Vec alt2 = V(s.Eye.X - side.X * clearance, a.P.Y, s.Eye.Z - side.Z * clearance);
                if (!ActorBlocked(s, alt, radius)) a.P = alt;
                else if (!ActorBlocked(s, alt2, radius)) a.P = alt2;
            }
        }
    }


    void UpdateChunks(Bench& b)
    {
        FpsState& s = *b.Fps;
        float dt = b.Dt;
        for (int k = 0; k < MaxChunks; k++)
        {
            Chunk& c = s.Chunks[k];
            if (c.Life <= 0) continue;
            c.Life -= dt;
            c.V.Y -= 9.8f * dt;
            c.P = Mad(c.P, c.V, dt);
            c.Angle += c.Spin * dt;
            float floor = (c.Casing ? 0.006f : c.Size * 0.4f) + TerrainAt(s.Terrain, c.P.X, c.P.Z);
            if (c.Life < 1) floor -= (1 - c.Life) * c.Size;
            if (c.P.Y < floor)
            {
                c.P.Y = floor;
                c.V.Y = c.V.Y < -1.5f ? -c.V.Y * 0.3f : 0;
                c.V.X *= 0.55f;
                c.V.Z *= 0.55f;
                c.Spin *= 0.5f;
            }
        }
    }


    void DrawChunks(Bench& b)
    {
        const FpsState& s = *b.Fps;
        for (int k = 0; k < MaxChunks; k++)
        {
            const Chunk& c = s.Chunks[k];
            if (c.Life <= 0 || DistanceXZ(c.P, s.Eye) > 70) continue;
            if (c.Casing)
            {
                Finish(Dynamic(b, Rotated(c.Axis, c.Angle, c.P, V(c.Size, c.Length, c.Size)), 0, 0, 0, MeshCylinder), FinishBrass);
                continue;
            }
            Surface(Dynamic(b, Rotated(c.Axis, c.Angle, c.P, V(c.Size, c.Length * 0.7f, c.Size * 1.2f)), c.R, c.G, c.B), c.Material, 3);
        }
    }

    void EjectCasing(Bench& b, Vec port, Vec right, Vec up, Vec forward)
    {
        Vec v = Add(Add(Mul(right, b.Rng.Range(2.2f, 3.2f)), Mul(up, b.Rng.Range(1.4f, 2.2f))), Mul(forward, b.Rng.Range(-0.8f, -0.3f)));
        Chunk* c = SpawnChunk(b, port, v, 0.0095f, 0, 0, 0, 0);
        c->Casing = 1;
        c->Length = 0.04f;
        c->Spin = b.Rng.Range(20, 35);
        c->Life = 2.5f;
    }



    void MuzzleBlast(Bench& b, Vec muzzle, Vec dir)
    {
        Vec side = Normalize(Cross(V(0, 1, 0), dir)), up = Cross(dir, side);
        for (int k = 0; k < 12; k++)
        {
            Vec spread = Add(Mul(side, b.Rng.Range(-0.45f, 0.45f)), Mul(up, b.Rng.Range(-0.3f, 0.45f)));
            float tone = b.Rng.Range(0.62f, 0.75f);
            Particle* puff = Spawn(b, ParticleSmoke, Mad(muzzle, dir, b.Rng.Range(0.4f, 1.6f)), Mul(Add(dir, spread), b.Rng.Range(8, 15)), tone, tone * 0.96f, tone * 0.9f, 0.45f, b.Rng.Range(0.9f, 1.5f));
            puff->Drag = 2.5f;
            puff->Stretch = 1.2f;
        }
    }

    Vec TankMuzzle(const Tank& t)
    {
        return Add(Mad(t.P, t.Turret, 5.6f), V(0, 2.35f + t.Pitch * 5.6f, 0));
    }

    #include "PlayStory.h"

    void DrawTank(Bench& b, const Tank& t)
    {
        const TeamLook& look = Looks[t.Team & 1];
        int32_t paint = look.Camo == MaterialCamoDesert ? MaterialPaintDesert : MaterialPaintUrban;
        Vec f = t.Heading, r = Normalize(Cross(V(0, 1, 0), f)), u = V(0, 1, 0);
        float tint = (t.Team ? 0.85f : 1.0f) * (t.Dead > 0 ? 0.28f : 1.0f);
        Vec c = t.P;
        auto at = [&](float x, float y, float z) { return Add(Add(Mad(c, f, z), Mul(r, x)), V(0, y, 0)); };
        auto Hull = [&](Vec center, Vec size) {
            DrawItem* item = Dynamic(b, Orient(r, u, f, center, size), 0.62f * tint, 0.62f * tint, 0.6f * tint);
            Surface(item, paint, 0.45f);
            Metal(item, 0.25f, 0.7f);
            return item;
        };
        auto Dark = [&](Vec center, Vec size, const GunFinish& finish) { return Finish(Dynamic(b, Orient(r, u, f, center, size), 0, 0, 0), finish); };
        auto Rod = [&](Vec a, Vec bb, float width, const GunFinish& finish) { return Finish(Dynamic(b, Segment(a, bb, width, width, f), 0, 0, 0, MeshCylinder), finish); };
        Hull(at(0, 1.1f, 0), V(3.0f, 0.9f, 6.6f));
        Hull(at(0, 1.72f, -0.4f), V(3.4f, 0.4f, 5.6f));
        Vec slope = Normalize(Add(f, Mul(u, 0.7f)));
        Vec slopeUp = Normalize(Sub(u, Mul(slope, Dot(u, slope))));
        Vec slopeRight = Cross(slopeUp, slope);
        Vec glacisAt = at(0, 1.45f, 3.1f);
        DrawItem* glacis = Dynamic(b, Orient(slopeRight, slopeUp, slope, glacisAt, V(3.0f, 0.2f, 1.4f)), 0.62f * tint, 0.62f * tint, 0.6f * tint);
        Surface(glacis, paint, 0.45f);
        Metal(glacis, 0.25f, 0.7f);
        for (int k = 0; k < 4; k++)
            Finish(Dynamic(b, Orient(slopeRight, slopeUp, slope, Add(Mad(glacisAt, slope, -0.45f + k * 0.3f), Mul(slopeUp, 0.11f)), V(2.4f, 0.03f, 0.05f)), 0, 0, 0), FinishAnodized);
        for (int side = -1; side <= 1; side += 2)
        {
            Dark(at(side * 1.1f, 1.62f, 3.25f), V(0.32f, 0.2f, 0.2f), FinishAnodized);
            if (t.Dead <= 0) Glow(Dynamic(b, Orient(r, u, f, at(side * 1.1f, 1.62f, 3.36f), V(0.22f, 0.12f, 0.03f)), 1.0f, 0.95f, 0.8f), 0.5f);
            Rod(at(side * 0.7f, 0.85f, 3.35f), at(side * 0.7f, 0.85f, 3.6f), 0.14f, FinishSteel);
            Rod(at(side * 0.7f, 0.85f, -3.35f), at(side * 0.7f, 0.85f, -3.55f), 0.14f, FinishSteel);
        }
        float pitch = 0.3f, shift = t.Tread - pitch * static_cast<float>(static_cast<int32_t>(t.Tread / pitch));
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 1.55f;
            Dark(at(x, 0.12f, 0), V(0.72f, 0.1f, 6.0f), FinishRubber);
            for (int k = 0; k < 22; k++)
            {
                float z = -3.15f + k * pitch + shift;
                if (z > 3.2f) z -= 22 * pitch;
                Dark(at(x, 1.03f, z), V(0.72f, 0.07f, 0.22f), FinishAnodized);
                Dark(at(x, 1.08f, z), V(0.08f, 0.06f, 0.1f), FinishSteel);
            }
            for (int end = -1; end <= 1; end += 2)
            {
                Vec hub = at(x, 0.6f, end * 3.2f);
                Finish(Dynamic(b, Segment(Mad(hub, r, -0.37f), Mad(hub, r, 0.37f), 1.02f, 1.02f, f), 0, 0, 0, MeshCylinder), FinishRubber);
                Finish(Dynamic(b, Segment(Mad(hub, r, side * 0.36f), Mad(hub, r, side * 0.41f), 0.62f, 0.62f, f), 0, 0, 0, MeshCylinder), FinishSteel);
                if (end > 0)
                    for (int tooth = 0; tooth < 8; tooth++)
                    {
                        float a = tooth * (Pi / 4) + t.Tread * 3.2f;
                        Vec tip = Add(hub, Add(Mul(f, Cos(a) * 0.36f), V(0, Sin(a) * 0.36f, 0)));
                        Finish(Dynamic(b, Orient(r, u, f, Mad(tip, r, side * 0.4f), V(0.06f, 0.08f, 0.08f)), 0, 0, 0), FinishSteel);
                    }
            }
            for (int w = 0; w < 7; w++)
            {
                Vec wheel = at(x, 0.5f, -2.55f + w * 0.85f);
                Finish(Dynamic(b, Segment(Mad(wheel, r, -0.34f), Mad(wheel, r, 0.34f), 0.78f, 0.78f, f), 0, 0, 0, MeshCylinder), FinishRubber);
                Finish(Dynamic(b, Segment(Mad(wheel, r, side * 0.33f), Mad(wheel, r, side * 0.37f), 0.6f, 0.6f, f), 0, 0, 0, MeshCylinder), FinishAnodized);
                Finish(Dynamic(b, Segment(Mad(wheel, r, side * 0.36f), Mad(wheel, r, side * 0.42f), 0.2f, 0.2f, f), 0, 0, 0, MeshCylinder), FinishSteel);
                for (int bolt = 0; bolt < 6; bolt++)
                {
                    float a = bolt * (Pi / 3) + t.Tread * 2.5f;
                    Vec p = Add(wheel, Add(Mul(f, Cos(a) * 0.17f), V(0, Sin(a) * 0.17f, 0)));
                    Finish(Dynamic(b, Place(Mad(p, r, side * 0.38f), V(0.04f, 0.04f, 0.04f)), 0, 0, 0, MeshSphere), FinishSteel);
                }
            }
            for (int w = 0; w < 3; w++)
            {
                Vec roller = at(x, 0.9f, -1.6f + w * 1.6f);
                Finish(Dynamic(b, Segment(Mad(roller, r, -0.2f), Mad(roller, r, 0.2f), 0.2f, 0.2f, f), 0, 0, 0, MeshCylinder), FinishAnodized);
            }
            for (int panel = 0; panel < 5; panel++)
            {
                float z = -2.6f + panel * 1.3f;
                Hull(at(side * 1.95f, 1.1f, z), V(0.06f, 0.55f, 1.26f));
                for (int bolt = 0; bolt < 3; bolt++)
                    Finish(Dynamic(b, Place(at(side * 1.98f, 1.3f, z - 0.45f + bolt * 0.45f), V(0.05f, 0.05f, 0.05f)), 0, 0, 0, MeshSphere), FinishSteel);
            }
            Hull(at(side * 1.62f, 1.1f, 0.1f), V(0.1f, 0.55f, 6.2f));
            Hull(at(side * 1.55f, 1.5f, 0), V(0.75f, 0.06f, 7.0f));
            Rod(at(side * 1.7f, 1.62f, -1.0f), at(side * 1.7f, 1.62f, 0.2f), 0.05f, FinishPolymer);
            Dark(at(side * 1.7f, 1.62f, 0.32f), V(0.04f, 0.18f, 0.22f), FinishSteel);
            for (int k = 0; k < 6; k++)
                Rod(at(side * 1.62f, 1.82f, -2.6f + k * 0.42f), at(side * 1.62f, 1.82f, -2.2f + k * 0.42f), 0.05f, FinishSteel);
        }
        for (int k = 0; k < 5; k++)
            Finish(Dynamic(b, Orient(r, u, f, at(0, 1.93f, -2.2f - k * 0.28f), V(2.6f, 0.04f, 0.12f)), 0, 0, 0), FinishSlot);
        for (int side = -1; side <= 1; side += 2)
        {
            Dark(at(side * 0.9f, 1.2f, -3.32f), V(0.5f, 0.25f, 0.06f), FinishSlot);
            DrawItem* drum = Dynamic(b, Segment(at(side * 0.9f, 1.95f, -3.0f), at(side * 0.9f, 1.95f, -3.4f), 0.55f, 0.55f, r), 0.32f * tint, 0.34f * tint, 0.22f * tint, MeshCylinder);
            Metal(drum, 0.4f, 0.8f);
        }
        Vec tf = t.Turret, tr = Normalize(Cross(u, tf));
        Vec turret = at(0, 2.3f, 0.2f);
        auto tat = [&](float x, float y, float z) { return Add(Add(Mad(turret, tf, z), Mul(tr, x)), V(0, y, 0)); };
        auto Plate = [&](Vec center, Vec size, Vec fwd) {
            Vec rr = Normalize(Cross(u, fwd));
            DrawItem* item = Dynamic(b, Orient(rr, u, fwd, center, size), 0.62f * tint, 0.62f * tint, 0.6f * tint);
            Surface(item, paint, 0.45f);
            Metal(item, 0.25f, 0.7f);
            return item;
        };
        auto TDark = [&](Vec center, Vec size, const GunFinish& finish) { return Finish(Dynamic(b, Orient(tr, u, tf, center, size), 0, 0, 0), finish); };
        Plate(turret, V(2.6f, 0.85f, 3.0f), tf);
        for (int side = -1; side <= 1; side += 2)
        {
            Vec cheek = Normalize(Add(tf, Mul(tr, side * 0.55f)));
            Vec cheekAt = Add(Mad(turret, tf, 1.55f), Mul(tr, side * 0.75f));
            Plate(cheekAt, V(1.1f, 0.75f, 0.9f), cheek);
            Vec cr = Normalize(Cross(u, cheek));
            for (int row = 0; row < 2; row++)
                for (int col = 0; col < 3; col++)
                    Plate(Add(Add(Mad(cheekAt, cheek, 0.5f), Mul(cr, (col - 1) * 0.34f)), V(0, -0.18f + row * 0.36f, 0)), V(0.3f, 0.3f, 0.12f), cheek);
        }
        Plate(tat(0, 0.05f, -1.9f), V(2.3f, 0.7f, 1.0f), tf);
        for (int side = -1; side <= 1; side += 2)
            Finish(Dynamic(b, Segment(tat(side * 1.15f, 0.45f, -1.4f), tat(side * 1.15f, 0.45f, -2.55f), 0.05f, 0.05f, tf), 0, 0, 0, MeshCylinder), FinishAnodized);
        Finish(Dynamic(b, Segment(tat(-1.15f, 0.45f, -2.55f), tat(1.15f, 0.45f, -2.55f), 0.05f, 0.05f, tf), 0, 0, 0, MeshCylinder), FinishAnodized);
        for (int k = 0; k < 3; k++)
            Surface(Dynamic(b, Orient(tr, u, tf, tat(-0.7f + k * 0.7f, 0.55f, -2.05f), V(0.6f, 0.4f, 0.7f)), 0.3f, 0.3f, 0.2f, MeshSphere), MaterialFabric, 2);
        for (int side = -1; side <= 1; side += 2)
        {
            Surface(Dynamic(b, Orient(tr, u, tf, tat(side * 1.42f, 0, -0.6f), V(0.3f, 0.5f, 1.6f)), 0.3f, 0.32f, 0.2f), MaterialFabric, 2);
            for (int n = 0; n < 3; n++)
                Finish(Dynamic(b, Segment(tat(side * (1.0f + n * 0.12f), 0.25f, 1.3f), tat(side * (1.08f + n * 0.12f), 0.45f, 1.55f), 0.1f, 0.1f, tr), 0, 0, 0, MeshCylinder), FinishPolymer);
        }
        TDark(tat(-0.65f, 0.55f, 0.9f), V(0.45f, 0.35f, 0.45f), FinishAnodized);
        for (int k = -1; k <= 1; k += 2)
            Shiny(Dynamic(b, Orient(tr, u, tf, tat(-0.65f + k * 0.1f, 0.58f, 1.13f), V(0.14f, 0.16f, 0.02f)), 0.05f, 0.08f, 0.12f), 3);
        for (int k = 0; k < 4; k++)
            TDark(tat(0.1f + k * 0.18f, 0.47f, 1.05f), V(0.12f, 0.1f, 0.08f), FinishAnodized);
        Finish(Dynamic(b, Segment(tat(-1.0f, 0.42f, -1.0f), tat(-1.0f, 1.15f, -1.0f), 0.04f, 0.04f, tr), 0, 0, 0, MeshCylinder), FinishSteel);
        TDark(tat(-1.0f, 1.18f, -1.0f), V(0.1f, 0.06f, 0.18f), FinishAnodized);
        float back = t.Recoil * 0.45f;
        Vec mantlet = Add(Mad(turret, tf, 1.55f - back * 0.3f), V(0, 0.05f, 0));
        Plate(mantlet, V(0.8f, 0.6f, 0.5f), tf);
        Vec gunStart = Mad(mantlet, tf, 0.2f - back), gunEnd = Mad(mantlet, tf, 5.4f - back);
        Finish(Dynamic(b, Segment(gunStart, gunEnd, 0.24f, 0.24f, tr), 0, 0, 0, MeshCylinder), FinishAnodized);
        Finish(Dynamic(b, Segment(LerpVec(gunStart, gunEnd, 0.45f), LerpVec(gunStart, gunEnd, 0.6f), 0.36f, 0.36f, tr), 0, 0, 0, MeshCylinder), FinishAnodized);
        for (int k = 0; k < 3; k++)
        {
            float a = 0.18f + k * 0.22f + (k > 0 ? 0.25f : 0);
            Finish(Dynamic(b, Segment(LerpVec(gunStart, gunEnd, a), LerpVec(gunStart, gunEnd, a + 0.015f), 0.28f, 0.28f, tr), 0, 0, 0, MeshCylinder), FinishSteel);
        }
        Finish(Dynamic(b, Segment(Mad(gunEnd, tf, -0.35f), gunEnd, 0.34f, 0.34f, tr), 0, 0, 0, MeshCylinder), FinishSteel);
        Vec cupola = Add(Add(Mad(turret, tf, -0.4f), Mul(tr, 0.6f)), V(0, 0.55f, 0));
        Plate(cupola, V(0.8f, 0.3f, 0.8f), tf);
        TDark(Add(cupola, V(0, 0.18f, 0)), V(0.62f, 0.05f, 0.62f), FinishAnodized);
        Finish(Dynamic(b, Segment(Add(Mad(cupola, tr, -0.15f), V(0, 0.24f, 0)), Add(Mad(cupola, tr, 0.15f), V(0, 0.24f, 0)), 0.03f, 0.03f, tf), 0, 0, 0, MeshCylinder), FinishSteel);
        Finish(Dynamic(b, Segment(Add(cupola, V(0, 0.2f, 0)), Add(Mad(cupola, tf, 1.2f), V(0, 0.28f, 0)), 0.06f, 0.06f, tr), 0, 0, 0, MeshCylinder), FinishSteel);
        TDark(Add(cupola, V(0, 0.22f, 0)), V(0.2f, 0.2f, 0.4f), FinishAnodized);
        DrawItem* ammo = Dynamic(b, Orient(tr, u, tf, Add(Add(cupola, Mul(tr, -0.2f)), V(0, 0.22f, 0.1f)), V(0.12f, 0.16f, 0.26f)), 0.3f, 0.32f, 0.22f);
        Metal(ammo, 0.3f, 0.6f);
        TDark(tat(-0.6f, 0.47f, -0.3f), V(0.55f, 0.06f, 0.55f), FinishAnodized);
        for (int side = -1; side <= 1; side += 2)
            Finish(Dynamic(b, Segment(tat(side * 0.9f, 0.35f, -2.2f), tat(side * 0.9f, 3.2f, -2.4f), 0.03f, 0.03f, tr), 0, 0, 0, MeshCylinder), FinishPolymer);
    }

    void StartStoryCine(FpsState& s, int32_t id, const FpsState::CineShot* shots, int32_t count)
    {
        if (count <= 0 || !shots) return;
        s.CineActive = true;
        s.CineId = id;
        s.CineShotIndex = 0;
        s.CineShotCount = MinI(4, count);
        s.CineShotTime = 0;
        for (int32_t i = 0; i < s.CineShotCount; ++i) s.CineShots[i] = shots[i];
    }

    void SkipStoryCine(FpsState& s)
    {
        s.CineActive = false;
        s.CineShotIndex = s.CineShotCount = 0;
        s.CineShotTime = 0;
    }

    bool UpdateStoryCine(Bench& b)
    {
        FpsState& s = *b.Fps;
        if (!s.CineActive) return false;
        if (b.Player.Keys.Jump)
        {
            b.Player.Keys.Jump = false;
            SkipStoryCine(s);
            return false;
        }
        if (!FrontFrozen(b.Front)) s.CineShotTime += b.Dt;
        while (s.CineShotIndex < s.CineShotCount && s.CineShotTime >= Max(0.05f, s.CineShots[s.CineShotIndex].Duration))
        {
            s.CineShotTime -= Max(0.05f, s.CineShots[s.CineShotIndex].Duration);
            s.CineShotIndex++;
        }
        if (s.CineShotIndex >= s.CineShotCount)
        {
            SkipStoryCine(s);
            return false;
        }
        const FpsState::CineShot& sh = s.CineShots[s.CineShotIndex];
        float u = Smooth(Clamp(s.CineShotTime / Max(0.05f, sh.Duration), 0.0f, 1.0f));
        b.Eye = LerpVec(sh.Eye0, sh.Eye1, u);
        b.Target = LerpVec(sh.Target0, sh.Target1, u);
        b.Fov = Lerp(sh.Fov0, sh.Fov1, u);
        return true;
    }

    bool TankSpotBlocked(const FpsState& s, Vec center, Vec heading)
    {
        if (!IslandAllowed(center.X, center.Z)) return true;
        if (!s.BlastDoorOpen && center.Z > 109.5f && center.Z < 118.0f && Abs(center.X) < 30.0f) return true;
        Vec side = V(heading.Z, 0, -heading.X);
        float floorY = TerrainAt(s.Terrain, center.X, center.Z);
        bool blocked = false;
        for (int ez = -1; ez <= 1 && !blocked; ++ez)
            for (int ex = -1; ex <= 1 && !blocked; ++ex)
            {
                Vec pt = Add(Mad(center, heading, ez * 3.1f), Mul(side, ex * 1.75f));
                if (!IslandAllowed(pt.X, pt.Z)) { blocked = true; break; }
                ForOuterAt(s, pt.X, pt.Z, [&](const Box& c) {
                    if (c.Max.Y > floorY + 0.65f && c.Min.Y < floorY + 3.2f && Touches(c, pt, 0.35f)) blocked = true;
                });
            }
        return blocked;
    }

    void BoardPlayerTank(Bench& b, int32_t tankIndex)
    {
        FpsState& s = *b.Fps;
        if (tankIndex < 0 || tankIndex >= s.TankCount || s.Tanks[tankIndex].Dead > 0) return;
        s.InTank = true;
        s.NearTank = false;
        s.PlayerTankIndex = tankIndex;
        s.Zoom = s.Reload = s.Throw = s.Switch = 0;
        b.Player.BombHold = b.Player.Inject = b.Player.Mantle = b.Player.Dash = 0;
        Tank& t = s.Tanks[tankIndex];
        b.Player.Yaw = Atan2Approx(t.Turret.X, t.Turret.Z);
        b.Player.Pitch = t.Pitch;
        Emit(b.Sounds, Click, 0.4f);
    }

    void ExitPlayerTank(Bench& b)
    {
        FpsState& s = *b.Fps;
        if (!s.InTank) return;
        int32_t idx = s.PlayerTankIndex;
        s.InTank = false;
        s.PlayerTankIndex = -1;
        s.Zoom = 0;
        if (idx >= 0 && idx < s.TankCount)
        {
            const Tank& t = s.Tanks[idx];
            Vec side = V(t.Heading.Z, 0, -t.Heading.X);
            Vec out = Add(t.P, Mul(side, -3.2f));
            out.Y = GroundUnder(s, Add(out, V(0, 1.2f, 0)), 0.35f);
            if (PlayerBlocked(s, out, 0.45f, out.Y))
            {
                out = Add(t.P, Mul(t.Heading, -4.6f));
                out.Y = GroundUnder(s, Add(out, V(0, 1.2f, 0)), 0.35f);
            }
            b.Player.Feet = out;
            b.Player.Grounded = true;
            b.Player.Vertical = 0;
            s.Eye = Add(out, V(0, 1.68f, 0));
        }
        Emit(b.Sounds, Click, 0.35f);
    }

    void FirePlayerTankCannon(Bench& b, Tank& t)
    {
        FpsState& s = *b.Fps;
        Vec muzzle = TankMuzzle(t);
        Vec dir = Normalize(Add(Mul(t.Turret, Cos(t.Pitch)), V(0, Sin(t.Pitch), 0)));
        Vec normal;
        float best = FpsRayCoverNormal(s, muzzle, dir, 260.0f, normal);
        int32_t hitTank = -1;
        for (int k = 0; k < s.TankCount; ++k)
        {
            if (k == s.PlayerTankIndex || s.Tanks[k].Dead > 0) continue;
            Box tb = { Sub(s.Tanks[k].P, V(3.4f, 0.2f, 3.4f)), Add(s.Tanks[k].P, V(3.4f, 2.8f, 3.4f)) };
            float th;
            if (RayBox(muzzle, dir, tb, th) && th < best && th > 0.5f) { best = th; hitTank = k; }
        }
        int32_t bossIndex = -1, bossPart = -1;
        {
            float bt;
            int32_t bi, bp;
            if (BossRay(b, muzzle, dir, best, bt, bi, bp)) { best = bt; hitTank = -1; bossIndex = bi; bossPart = bp; }
        }
        Vec hit = Mad(muzzle, dir, best);
        MuzzleBlast(b, muzzle, dir);
        AddLight(b, muzzle, 18.0f, 1.0f, 0.72f, 0.32f, 8.0f, 0.12f);
        int steps = MinI(24, MaxI(3, static_cast<int>(best * 0.35f)));
        for (int k = 1; k <= steps; ++k)
            Spawn(b, ParticleFire, LerpVec(muzzle, hit, k / static_cast<float>(steps)), Mul(dir, 14.0f), 1.0f, 0.8f, 0.35f, 0.22f, 0.14f);
        if (bossIndex >= 0)
        {
            BossDamage(b, bossIndex, bossPart, 480.0f, dir, hit);
            s.HitMarker = 0.35f;
            s.HeadMarker = bossPart > 0 ? 0.35f : 0.0f;
        }
        if (hitTank >= 0)
        {
            s.Tanks[hitTank].Hp -= 750.0f;
            s.HitMarker = 0.35f;
            if (s.Tanks[hitTank].Hp <= 0) { s.Tanks[hitTank].Hp = 0; s.Tanks[hitTank].Dead = 0.01f; }
        }
        Blast(b, hit, 1, 10.5f, 1.95f, -1, false, true);
        OnTankCannonHit(b, muzzle, dir, hit);
        t.Recoil = 1.0f;
        s.TankReload = 2.2f;
        s.Shake = Max(s.Shake, 0.52f);
        if (b.Player.Playing) b.Outcome->Shots++;
        if (b.Config.Flags & FlagInteractive) Emit(b.Sounds, CannonShot, 0.98f);
    }

    void UpdatePlayerTank(Bench& b)
    {
        FpsState& s = *b.Fps;
        PlayerControl& p = b.Player;
        PlayerInput& keys = p.Keys;
        float dt = b.Dt;
        if (s.PlayerTankIndex < 0 || s.PlayerTankIndex >= s.TankCount || s.Tanks[s.PlayerTankIndex].Dead > 0)
        {
            ExitPlayerTank(b);
            return;
        }
        Tank& t = s.Tanks[s.PlayerTankIndex];
        if (b.Player.Hurt <= 0) t.Hp = Min(1600.0f, t.Hp + dt * 24.0f);
        float sens = Lerp(0.0016f, 0.00075f, s.Zoom) * (b.Front.Enabled ? b.Front.Sensitivity * 0.1f : 1.0f);
        p.Yaw += Clamp(keys.Dx * sens, -Pi, Pi);
        if (p.Yaw > Pi) p.Yaw -= 2 * Pi;
        if (p.Yaw < -Pi) p.Yaw += 2 * Pi;
        p.Pitch = Clamp(p.Pitch - keys.Dy * sens, -0.22f, 0.42f);
        keys.Dx = keys.Dy = 0;

        float steerInput = static_cast<float>(keys.Right - keys.Left);
        if (Abs(steerInput) > 0.01f)
        {
            Vec turned = Normalize(RotateY(t.Heading, steerInput * 1.32f * dt));
            if (!TankSpotBlocked(s, t.P, turned)) t.Heading = turned;
        }
        float throttle = static_cast<float>(keys.Forward - keys.Back);
        float wantSpeed = throttle > 0 ? 9.4f : throttle < 0 ? -5.8f : 0.0f;
        t.Moving = Lerp(t.Moving, wantSpeed, 1 - ExpNeg(dt * 4.5f));
        if (Abs(t.Moving) > 0.05f)
        {
            Vec next = Mad(t.P, t.Heading, t.Moving * dt);
            if (!TankSpotBlocked(s, next, t.Heading))
            {
                t.P = next;
                t.Tread += t.Moving * dt;
            }
            else
            {
                Vec slideX = V(next.X, t.P.Y, t.P.Z), slideZ = V(t.P.X, t.P.Y, next.Z);
                if (!TankSpotBlocked(s, slideX, t.Heading)) { t.P = slideX; t.Tread += t.Moving * dt * 0.5f; }
                else if (!TankSpotBlocked(s, slideZ, t.Heading)) { t.P = slideZ; t.Tread += t.Moving * dt * 0.5f; }
                else t.Moving = 0;
            }
            t.P.Y = TerrainAt(s.Terrain, t.P.X, t.P.Z);
            if (Abs(t.Moving) > 2.2f)
            {
                Vec side = V(t.Heading.Z, 0, -t.Heading.X);
                if (b.Rng.Unit() < dt * 28.0f)
                {
                    for (int tr = -1; tr <= 1; tr += 2)
                    {
                        Vec dustAt = Add(Mad(t.P, t.Heading, -3.1f), Mul(side, tr * 1.45f));
                        Particle* dust = Spawn(b, ParticleSmoke, Add(dustAt, V(0, 0.25f, 0)), V(b.Rng.Range(-0.8f, 0.8f), b.Rng.Range(0.5f, 1.4f), b.Rng.Range(-0.8f, 0.8f)), 0.48f, 0.44f, 0.36f, 0.45f, 0.9f);
                        dust->Drag = 1.6f;
                    }
                }
                for (int i = s.SquadCount; i < s.Actors; ++i)
                {
                    Actor& a = s.Bots[i];
                    if (a.Team == 1 || a.Dead > 0) continue;
                    Vec rel = Sub(a.P, t.P);
                    if (Abs(rel.Y) < 2.2f && Abs(Dot(rel, t.Heading)) < 4.1f && Abs(Dot(rel, side)) < 2.3f)
                        Damage(b, i, 220.0f, -1, false, Normalize(Add(t.Heading, Mul(side, Dot(rel, side) >= 0 ? 0.4f : -0.4f))), true);
                }
            }
        }
        t.P.Y = TerrainAt(s.Terrain, t.P.X, t.P.Z);

        Vec wantTurret = V(Sin(p.Yaw), 0, Cos(p.Yaw));
        t.Turret = Normalize(LerpVec(t.Turret, wantTurret, 1 - ExpNeg(dt * 6.5f)));
        t.Pitch = Lerp(t.Pitch, p.Pitch, 1 - ExpNeg(dt * 8.0f));
        t.Recoil = Max(0.0f, t.Recoil - dt * 1.8f);
        s.TankReload = Max(0.0f, s.TankReload - dt);
        s.TankMgTimer = Max(0.0f, s.TankMgTimer - dt);

        p.Feet = Add(t.P, V(0, 0.6f, 0));
        p.Grounded = true;
        p.Vertical = 0;
        Vec viewDir = Normalize(Add(Mul(wantTurret, Cos(p.Pitch)), V(0, Sin(p.Pitch), 0)));
        s.Forward = viewDir;
        s.Zoom = keys.Aim ? Min(1.0f, s.Zoom + dt * 8.0f) : Max(0.0f, s.Zoom - dt * 8.0f);
        b.Fov = Lerp(1.18f, 0.52f, s.Zoom);
        Vec turretPivot = Add(t.P, V(0, 3.25f, 0));
        if (s.Zoom > 0.65f)
        {
            s.Eye = Add(Mad(t.P, t.Turret, 0.85f), V(0, 3.15f, 0));
        }
        else
        {
            Vec backRay = Normalize(Add(Mul(wantTurret, -1.0f), V(0, 0.24f, 0)));
            float clear = Min(5.4f, Max(1.4f, FpsRayCover(s, turretPivot, backRay, 5.6f) - 0.35f));
            s.Eye = Mad(turretPivot, backRay, clear);
        }

        if ((keys.Tap || keys.Fire) && s.TankReload <= 0)
            FirePlayerTankCannon(b, t);
        keys.Tap = false;
        if ((keys.SpaceHeld || keys.Jump) && s.TankMgTimer <= 0)
        {
            Vec tr = Normalize(Cross(V(0, 1, 0), t.Turret));
            Vec mgMuzzle = Add(Add(Mad(t.P, t.Turret, 2.6f), Mul(tr, 0.42f)), V(0, 2.55f + t.Pitch * 2.4f, 0));
            Vec mgDir = Normalize(Add(s.Forward, V(b.Rng.Range(-0.009f, 0.009f), b.Rng.Range(-0.007f, 0.007f), b.Rng.Range(-0.009f, 0.009f))));
            FpsShoot(b, mgMuzzle, mgDir, -1, 44.0f, 115.0f, 195.0f);
            Particle* trc = Spawn(b, ParticleTracer, Mad(mgMuzzle, mgDir, 0.8f), Mul(mgDir, 260.0f), 1.0f, 0.72f, 0.3f, 0.045f, 0.32f);
            trc->Stretch = 0.03f;
            s.TankMgTimer = 0.085f;
            s.Shake = Max(s.Shake, 0.06f);
        }
        keys.Jump = false;
        if (keys.Map) p.MapOpen = !p.MapOpen;
        if (keys.Menu) p.MenuOpen = !p.MenuOpen;
        if (keys.Use && !TankLockedIn(b))
        {
            keys.Use = false;
            ExitPlayerTank(b);
            return;
        }
        keys.Use = keys.Reload = keys.Bomb = keys.Jet = keys.Heal = keys.Map = keys.Menu = keys.Cancel = false;
        keys.Wheel = keys.Number = 0;
    }

    void RespawnPlayer(Bench& b, int32_t)
    {
        if (!b.Front.Enabled)
        {
            IslandRestartPending = true;
            return;
        }
        PlayerControl& p = b.Player;
        FpsState& s = *b.Fps;
        if (s.HasRally && !IslandRide.Active && !PlayerBlocked(s, s.RallyPoint, 0.4f, s.RallyPoint.Y + 0.05f))
        {
            p.Feet = s.RallyPoint;
            p.Yaw = s.RallyYaw;
        }
        p.Vertical = p.Pitch = p.Lean = p.Prone = p.Inject = p.Hurt = p.Respawn = 0;
        p.Grounded = p.ProneOn = p.HasKiller = false;
        p.Shield = 4;
        s.PlayerHp = 100;
        s.DeathTime = s.Damage = s.Shake = s.BlastFlash = 0;
        s.MissionFlash = 3.5f;
        s.Eye = Add(p.Feet, V(0, 1.62f, 0));
    }

    void DrawC4(Bench& b, Vec c, Vec x, Vec y, Vec z, bool lit, bool world)
    {
        float k = world ? 1.0f : 0.5f;
        auto part = [&](float px, float py, float pz, Vec size, float r, float g, float bl)
        {
            return Dynamic(b, Orient(x, y, z, Add(Add(Add(c, Mul(x, px * k)), Mul(y, py * k)), Mul(z, pz * k)), Mul(size, k)), r, g, bl);
        };
        Surface(part(0, 0, 0, V(0.19f, 0.06f, 0.12f), 0.32f, 0.34f, 0.22f), MaterialFabric, 8);
        for (int s = -1; s <= 1; s += 2) part(s * 0.055f, 0, 0, V(0.025f, 0.064f, 0.125f), 0.05f, 0.05f, 0.05f);
        part(0.02f, 0.042f, 0, V(0.06f, 0.024f, 0.045f), 0.12f, 0.12f, 0.13f);
        part(-0.03f, 0.04f, 0.02f, V(0.07f, 0.008f, 0.008f), 0.75f, 0.12f, 0.08f);
        part(-0.03f, 0.04f, -0.01f, V(0.07f, 0.008f, 0.008f), 0.1f, 0.25f, 0.7f);
        Glow(part(0.035f, 0.058f, 0.012f, V(0.012f, 0.012f, 0.012f), 1.0f, 0.1f, 0.05f), lit ? 1.0f : 0.15f);
    }

    void DrawStickyArc(Bench& b)
    {
        FpsState& s = *b.Fps;
        Vec left = Normalize(Cross(s.Forward, V(0, 1, 0)));
        Vec p = Add(Add(Mad(s.Eye, s.Forward, 0.45f), Mul(left, 0.12f)), V(0, 0.08f, 0));
        Vec v = Add(Mul(s.Forward, StickySpeed(b.Player.BombHold)), V(0, 2.5f, 0));
        for (int step = 0; step < 70; step++)
        {
            Vec next = Mad(p, v, 0.04f);
            v.Y -= 9.8f * 0.04f;
            bool hit = next.Y < TerrainAt(s.Terrain, next.X, next.Z) + 0.06f || InsideCover(s, next) || InsideVehicle(s, next, 0.2f);
            for (int i = 0; i < s.Actors && !hit; i++) hit = s.Bots[i].Team == 0 && s.Bots[i].Dead <= 0 && Length(Sub(ActorChest(s.Bots[i]), next)) < 0.6f;
            if (hit)
            {
                Vec at = V(next.X, Max(next.Y, TerrainAt(s.Terrain, next.X, next.Z) + 0.03f), next.Z);
                Glow(Dynamic(b, Place(at, V(1.6f, 0.03f, 1.6f)), 0.3f, 0.75f, 1.0f, MeshCylinder), 1.2f);
                Dynamic(b, Place(Add(at, V(0, 0.01f, 0)), V(1.3f, 0.03f, 1.3f)), 0.02f, 0.03f, 0.04f, MeshCylinder);
                return;
            }
            p = next;
            if (step > 3) Glow(Dynamic(b, Place(p, V(0.09f, 0.09f, 0.09f)), 0.35f, 0.8f, 1.0f, MeshSphere), 1.5f);
        }
    }

    const float IntroLength = 3.0f;
    bool InIntro(const Bench& b) { return (b.Config.Flags & FlagInteractive) && !b.Player.Playing && b.Player.Respawn <= 0; }
    float CineLength(const Bench& b) { return b.Front.Enabled ? HeliCine : 0.0f; }

    void StartAtLanding(Bench& b)
    {
        b.Player.IntroTime = CineLength(b) + IntroLength;
        b.Player.Playing = true;
        IslandAfter = 60;
        IslandMatesLanded = true;
    }
    void StartChapterTwo(Bench& b)
    {
        FpsState& s = *b.Fps;
        StartAtLanding(b);
        IslandOpen = s.Chapter = 2;
        IslandSupplyCount = 1;
        ResetTalk();
        IslandTalk.Said[LQin2] = 1;
        s.Tanks[0].Dead = 30;
        s.Tanks[0].Hp = 0;
        StoryTank = {};
        for (int i = s.SquadCount; i < s.Actors; ++i)
        {
            Actor& a = s.Bots[i];
            if ((a.Tag >= 1 && a.Tag <= 4) || (a.Tag >= 10 && a.Tag <= 12)) { a.Dead = 30; a.Hp = 0; a.Wave = 0; }
        }
        PlayerControl& p = b.Player;
        p.Feet = V(0, Ground(b, 0, -264), -264);
        p.Yaw = p.Pitch = p.Vertical = 0;
        p.Grounded = true;
        p.Shield = 5;
        p.Keys = {};
        for (int i = 0; i < s.SquadCount; ++i)
        {
            Actor& a = s.Bots[i];
            a.P = Add(p.Feet, V(-1.2f, 0, -2.6f));
            a.P.Y = GroundUnder(s, a.P, 0.3f);
            a.PostA = a.PostB = a.Target = a.P;
            a.Route = {};
            a.Facing = V(0, 0, 1);
            a.Enemy = -1;
        }
        s.Eye = Add(p.Feet, V(0, 1.65f, 0));
        s.Forward = V(0, 0, 1);
        b.Front.Screen = FrontNone;
        b.Front.Input = b.Front.Index = 0;
        for (int i = 0; i < StepCount; ++i)
            if (Steps[i].Text == ONorthGate) { s.Mission = i; EnterStep(b); break; }
    }
    bool InCinematic(const Bench& b) { return InIntro(b) && b.Player.IntroTime < CineLength(b); }
    bool CutsceneLocked(const Bench& b)
    {
        const FpsState& s = *b.Fps;
        return (b.Front.Enabled && b.Front.Screen != FrontNone)
            || InIntro(b)
            || s.CineActive
            || s.Ending != 0
            || (b.Front.Enabled && IslandLookNorth > 0);
    }

    bool TryMantle(Bench& b, Vec forward)
    {
        FpsState& s = *b.Fps;
        PlayerControl& p = b.Player;
        Vec probe = Mad(p.Feet, forward, 0.5f);
        if (!PlayerBlocked(s, probe, 0.3f, p.Feet.Y)) return false;
        Vec spot = Mad(p.Feet, forward, 0.9f);
        float reach = p.Grounded ? MantleReach : 1.4f;
        float top = GroundUnder(s, V(spot.X, p.Feet.Y + reach + 0.05f, spot.Z), 0.3f);
        if ((top < p.Feet.Y + 0.4f || top > p.Feet.Y + reach))
        {
            spot = Mad(p.Feet, forward, 0.55f);
            top = GroundUnder(s, V(spot.X, p.Feet.Y + reach + 0.05f, spot.Z), 0.3f);
        }
        if (top < p.Feet.Y + 0.4f || top > p.Feet.Y + reach) return false;
        if (PlayerBlocked(s, spot, 0.4f, top) || InsideCover(s, V(spot.X, top + 1.0f, spot.Z)) || InsideCover(s, V(spot.X, top + 1.7f, spot.Z))) return false;
        p.MantleFrom = p.Feet;
        p.MantleTo = V(spot.X, top, spot.Z);
        p.Mantle = MantleTime;
        p.Vertical = 0;
        Emit(b.Sounds, Skid, 0.12f);
        return true;
    }

    Vec MovePlayer(Bench& b)
    {
        FpsState& s = *b.Fps;
        PlayerControl& p = b.Player;
        PlayerInput& keys = p.Keys;
        p.StepDelay = Max(0.0f, p.StepDelay - b.Dt);
        if (p.Shield > 0) p.Shield -= b.Dt;
        if (p.Respawn > 0)
        {
            keys = {};
            s.Slide = s.SlideCooldown = p.RunPose = p.Crouch = 0;
            p.NearSupply = false;
            p.Restocked = 0;
            p.Sprinting = false;
            p.Respawn = static_cast<float>(p.RespawnAt - s.PlayTime);
            if (p.Respawn <= 0) RespawnPlayer(b, -1);
        }
        if (p.Playing && (keys.Dx || keys.Dy || keys.Forward || keys.Back || keys.Left || keys.Right ||
            keys.LeanLeft || keys.LeanRight || keys.Crouch || keys.Use || keys.Jump || keys.Slide || keys.Reload || keys.Fire || keys.Tap || keys.Aim ||
            keys.Jet || keys.Bomb || keys.Map)) b.Outcome->ActiveFrames++;
        float zoomSlow = Min(1.0f, Weapons[s.Weapon].ZoomFov / 0.24f);
        float sensitivity = Lerp(0.0017f, 0.0010f * zoomSlow, s.Zoom) * (b.Front.Enabled ? b.Front.Sensitivity * 0.1f : 1.0f);
        p.Yaw += Clamp(keys.Dx * sensitivity, -Pi, Pi);
        if (p.Yaw > Pi) p.Yaw -= 2 * Pi;
        if (p.Yaw < -Pi) p.Yaw += 2 * Pi;
        p.Pitch = Clamp(p.Pitch - keys.Dy * sensitivity, -1.4f, 1.4f);
        keys.Dx = keys.Dy = 0;
        Vec forward = V(Sin(p.Yaw), 0, Cos(p.Yaw));
        Vec right = V(forward.Z, 0, -forward.X);
        s.Forward = Normalize(Add(Mul(forward, Cos(p.Pitch)), V(0, Sin(p.Pitch), 0)));
        if (IslandLiftPlayer(b)) return forward;
        if (InIntro(b))
        {
            if (!FrontFrozen(b.Front)) p.IntroTime += b.Dt;
            float t = Smooth(Clamp((p.IntroTime - CineLength(b)) / IntroLength, 0, 1));
            float heliYaw;
            Vec door = IslandHeliDoor(b, p.IntroTime, heliYaw);
            Vec out = V(Cos(heliYaw), 0, -Sin(heliYaw));
            Vec land = Mad(V(door.X, 0, door.Z), out, 2.4f);
            land.Y = TerrainAt(s.Terrain, land.X, land.Z);
            p.Feet = LerpVec(door, land, t);
            p.Feet.Y += Sin(Pi * t) * 0.5f;
            p.Grounded = t >= 1;
            p.Vertical = 0;
            keys = {};
            return forward;
        }
        if (p.Mantle > 0)
        {
            p.Mantle = Max(0.0f, p.Mantle - b.Dt);
            float t = 1 - p.Mantle / MantleTime;
            float rise = Smooth(Clamp(t / 0.6f, 0, 1)), across = Smooth(Clamp((t - 0.35f) / 0.65f, 0, 1));
            p.Feet = V(Lerp(p.MantleFrom.X, p.MantleTo.X, across), Lerp(p.MantleFrom.Y, p.MantleTo.Y, rise), Lerp(p.MantleFrom.Z, p.MantleTo.Z, across));
            p.Vertical = 0;
            p.Grounded = p.Mantle <= 0;
            keys.Jump = keys.Jet = keys.Slide = false;
            s.Pace = 0;
            if (p.Mantle <= 0)
            {
                Emit(b.Sounds, Foot, 0.13f);
                p.StepDistance = 0;
                p.StepDelay = 0.2f;
            }
            return forward;
        }
        Vec wish = Add(Mul(forward, keys.Forward - keys.Back), Mul(right, keys.Right - keys.Left));
        Vec before = p.Feet;
        bool wasGrounded = p.Grounded;
        bool running = keys.Sprint && keys.Forward && !keys.Back;
        s.SlideCooldown = Max(0.0f, s.SlideCooldown - b.Dt);
        if (keys.Slide && p.Sprinting && running && s.Pace > 5 && wasGrounded &&
            !keys.Jump && s.Slide <= 0 && s.SlideCooldown <= 0)
        {
            s.Slide = SlideTime;
            s.SlideCooldown = SlideTime + 0.55f;
            p.SlideDirection = Normalize(wish);
            Emit(b.Sounds, Skid, 0.2f);
        }
        keys.Slide = false;
        bool sliding = s.Slide > 0;
        if (keys.Prone) p.ProneOn = !p.ProneOn && wasGrounded;
        if (keys.Jump || keys.Sprint || keys.Crouch || !wasGrounded) p.ProneOn = false;
        keys.Prone = false;
        p.Prone = Clamp(p.Prone + (p.ProneOn ? 1 : -1) * b.Dt * 3.5f, 0, 1);
        if (p.Prone > 0.05f) keys.Jump = false;
        bool duck = keys.Crouch && wasGrounded;
        if (keys.Jet && p.Jet >= 1 && p.Dash <= 0 && !sliding && p.Respawn <= 0)
        {
            p.DashDirection = Dot(wish, wish) > 0 ? Normalize(wish) : forward;
            p.Dash = DashTime;
            p.Jet -= 1;
            if (wasGrounded) p.Vertical = Max(p.Vertical, 2.2f);
            Emit(b.Sounds, Jet, 0.34f);
            s.Shake = Max(s.Shake, 0.25f);
        }
        keys.Jet = false;
        bool dashing = p.Dash > 0;
        p.Sprinting = running && !sliding && !duck;
        p.Crouch = Clamp(p.Crouch + (duck ? 1 : -1) * b.Dt * 7, 0, 1);
        if (sliding) wish = p.SlideDirection;
        if (dashing) wish = p.DashDirection;
        if (Dot(wish, wish) > 0)
        {
            float speed = dashing ? Lerp(7, 20, p.Dash / DashTime) : sliding ? Lerp(3.2f, 10.8f, s.Slide / SlideTime)
                : p.Prone > 0.5f ? 1.1f : p.Sprinting ? 7.8f : duck ? 2.05f : keys.Aim ? 2.8f : 4.8f;
            Vec delta = Mul(Normalize(wish), speed * b.Dt);
            auto steep = [&](Vec to)
            {
                if (!s.Terrain || !wasGrounded) return false;
                float here = TerrainAt(s.Terrain, p.Feet.X, p.Feet.Z);
                return p.Feet.Y <= here + 0.05f && TerrainAt(s.Terrain, to.X, to.Z) - here > DistanceXZ(p.Feet, to) * 1.45f;
            };
            Vec step = Add(p.Feet, V(delta.X, 0, 0));
            if (!PlayerBlocked(s, step, 0.45f, p.Feet.Y) && !steep(step)) p.Feet = step;
            step = Add(p.Feet, V(0, 0, delta.Z));
            if (!PlayerBlocked(s, step, 0.45f, p.Feet.Y) && !steep(step)) p.Feet = step;
        }
        if (p.Dash > 0)
        {
            p.Dash = Max(0.0f, p.Dash - b.Dt);
            Vec back = Mul(p.DashDirection, -0.22f);
            for (int side = -1; side <= 1; side += 2)
            {
                Vec nozzle = Add(Add(p.Feet, Mad(back, right, side * 0.16f)), V(0, 1.0f, 0));
                Particle* flame = Spawn(b, ParticleFire, nozzle, Add(Mul(p.DashDirection, -b.Rng.Range(6, 9)), V(b.Rng.Range(-0.4f, 0.4f), b.Rng.Range(-1, 0.5f), b.Rng.Range(-0.4f, 0.4f))),
                    1, 1, 1, b.Rng.Range(0.09f, 0.15f), b.Rng.Range(0.12f, 0.22f));
                flame->Stretch = 0.6f;
                flame->Drag = 3;
                Particle* smoke = Spawn(b, ParticleSmoke, Mad(nozzle, p.DashDirection, -0.4f), Add(Mul(p.DashDirection, -b.Rng.Range(2, 4)), V(b.Rng.Range(-0.6f, 0.6f), b.Rng.Range(0, 0.8f), b.Rng.Range(-0.6f, 0.6f))),
                    0.55f, 0.53f, 0.5f, b.Rng.Range(0.2f, 0.35f), b.Rng.Range(0.8f, 1.4f));
                smoke->Drag = 2;
                smoke->Stretch = 0.6f;
            }
            FrameLight(b, Add(p.Feet, V(0, 0.8f, 0)), 6, 1.0f, 0.6f, 0.25f, 1.6f);
        }
        else
        {
            p.Jet = Min(JetCharges, p.Jet + b.Dt / JetRecharge);
        }
        if (keys.Forward && !sliding && p.Prone < 0.5f && (keys.Jump || !wasGrounded) && TryMantle(b, forward)) keys.Jump = false;
        if (!sliding && !duck && keys.Jump && wasGrounded) p.Vertical = JumpSpeed;
        keys.Jump = false;
        p.Vertical -= 12.0f * b.Dt;
        float ground = GroundUnder(s, p.Feet, 0.3f);
        p.Feet.Y = Max(ground, p.Feet.Y + p.Vertical * b.Dt);
        p.Grounded = p.Feet.Y <= ground && p.Vertical <= 0;
        if (p.Grounded && !wasGrounded && p.Vertical < -10.0f && p.Respawn <= 0 && p.Playing)
        {
            float impact = -p.Vertical;
            HurtPlayer(b, (impact - 10.0f) * 9.0f, DeathSelf, 0);
            s.Shake = Max(s.Shake, Min(0.6f, (impact - 10.0f) * 0.08f));
        }
        float landing = p.Grounded && !wasGrounded ? Max(0.0f, -p.Vertical) : 0;
        if (p.Grounded) p.Vertical = 0;
        float distance = DistanceXZ(p.Feet, before);
        s.Pace = distance / b.Dt;
        if (sliding)
        {
            s.Slide = Max(0.0f, s.Slide - b.Dt);
            if (s.Pace < 0.1f) s.Slide = 0;
        }
        p.Sprinting = p.Sprinting && s.Pace > 5;
        p.RunPose = p.Sprinting ? Min(1.0f, p.RunPose + b.Dt * 6.5f) : Max(0.0f, p.RunPose - b.Dt * 8);
        if (!p.Grounded || sliding || dashing || p.ProneOn || p.Respawn > 0 || !p.Playing)
            p.StepDistance = 0;
        else
        {
            float stride = p.Sprinting ? 2.05f : duck ? 1.18f : 1.6f;
            if (wasGrounded) p.StepDistance += distance;
            if (landing > 2.5f || (p.StepDistance >= stride && p.StepDelay <= 0))
            {
                float volume = landing > 2.5f ? Min(0.21f, 0.105f + 0.006f * landing) :
                    p.Sprinting ? 0.135f : duck ? 0.06f : 0.095f;
                Emit(b.Sounds, Foot, volume);
                p.StepDistance = 0;
                p.StepDelay = 0.19f;
            }
        }
        s.Travel += distance;
        return forward;
    }

    void TryResupply(Bench& b)
    {
        FpsState& s = *b.Fps;
        PlayerControl& p = b.Player;
        p.Restocked = Max(0, p.Restocked - b.Dt);
        p.NearSupply = false;
        if (p.Respawn > 0 || s.Actors == 0 || !p.Playing || p.MatchOver || IslandRide.Active || s.InTank) return;

        s.NearTank = false;
        int32_t boardableTank = -1;
        for (int k = 0; k < s.TankCount; ++k)
        {
            const Tank& tk = s.Tanks[k];
            if (tk.Team == 1 && tk.Dead <= 0 && DistanceXZ(p.Feet, tk.P) <= 5.2f && Abs(p.Feet.Y - tk.P.Y) <= 2.6f)
            {
                s.NearTank = true;
                boardableTank = k;
                break;
            }
        }
        if (s.NearTank && p.Keys.Use)
        {
            p.Keys.Use = false;
            BoardPlayerTank(b, boardableTank);
            return;
        }

        const Actor& wrench = s.Bots[0];
        if (IslandSupplyCool > 0 || wrench.Team != 1 || wrench.Knock > 0 || wrench.Dead > 0
            || DistanceXZ(p.Feet, wrench.P) > 3.2f || Abs(p.Feet.Y - wrench.P.Y) > 2.0f
            || !ClearSegment(s, Add(p.Feet, V(0, 1, 0)), ActorChest(wrench))) return;
        bool ammoTask = s.Mission < StepCount && Steps[s.Mission].Type == SAmmo;
        bool needAmmo = p.Bombs < SkillCharges;
        int32_t mask = s.WeaponMask ? s.WeaponMask : 0x03;
        for (int k = 0; k < WeaponCount; ++k)
            if ((mask & (1 << k)) && (k == s.Weapon ? s.Reserve : s.Spares[k]) < Weapons[k].Spare) needAmmo = true;
        p.NearSupply = ammoTask || needAmmo;
        if (!p.Keys.Use || !p.NearSupply) return;
        for (int k = 0; k < WeaponCount; k++) s.Spares[k] = Weapons[k].Spare;
        s.Reserve = Weapons[s.Weapon].Spare;
        p.Bombs = SkillCharges;
        IslandSupplyCool = IslandSupplyGap;
        IslandSupplyCount++;
        IslandTalk.Said[LWrenchAmmoDone] = 0;
        Say(LWrenchAmmoDone);
        p.Restocked = 1.25f;
        p.Keys.Use = false;
        Emit(b.Sounds, Click, 0.36f);
    }

    void UpdateRecovery(Bench& b)
    {
        if (b.Player.Hurt > 0) b.Player.Hurt -= b.Dt;
        else if (b.Player.Respawn <= 0) b.Fps->PlayerHp = Min(100.0f, b.Fps->PlayerHp + b.Dt * 8.0f);
    }

    void UpdateFps(Bench& b)
    {
        FpsState& s = *b.Fps;
        float dt = b.Dt;
        const bool manual = (b.Config.Flags & FlagInteractive) != 0;
        PlayerInput& keys = b.Player.Keys;
        Vec feet, moveDir;
        float slide = 0;
        if (s.WeaponPopup > 0) s.WeaponPopup = Max(0.0f, s.WeaponPopup - dt);
        if (s.CineActive && keys.Jump)
        {
            keys.Jump = false;
            keys.SpaceHeld = false;
            SkipStoryCine(s);
        }
        const bool cineLocked = manual && CutsceneLocked(b);
        if (cineLocked)
        {
            float keepDx = (InIntro(b) && !InCinematic(b) && !FrontFrozen(b.Front)) ? keys.Dx : 0.0f;
            float keepDy = (InIntro(b) && !InCinematic(b) && !FrontFrozen(b.Front)) ? keys.Dy : 0.0f;
            keys = {};
            keys.Dx = keepDx;
            keys.Dy = keepDy;
            b.Player.BombHold = 0;
            b.Player.MapOpen = false;
            s.Queued = 0;
            s.Zoom = Max(0.0f, s.Zoom - dt * 10.0f);
            if (s.InTank && s.PlayerTankIndex >= 0 && s.PlayerTankIndex < s.TankCount)
                s.Tanks[s.PlayerTankIndex].Moving = 0;
        }
        if (manual && s.InTank && !cineLocked)
        {
            UpdatePlayerTank(b);
            feet = b.Player.Feet;
            moveDir = V(Sin(b.Player.Yaw), 0, Cos(b.Player.Yaw));
        }
        else if (manual && s.InTank)
        {
            feet = b.Player.Feet;
            moveDir = V(Sin(b.Player.Yaw), 0, Cos(b.Player.Yaw));
        }
        else if (manual && s.CineActive)
        {
            s.Pace = 0;
            b.Player.Sprinting = false;
            b.Player.RunPose = Max(0.0f, b.Player.RunPose - dt * 10.0f);
            feet = b.Player.Feet;
            moveDir = V(Sin(b.Player.Yaw), 0, Cos(b.Player.Yaw));
        }
        else if (manual)
        {
            moveDir = MovePlayer(b);
            feet = b.Player.Feet;
            slide = SlideAmount(s.Slide);
        }
        else
        {
            float wantPace = Lerp(s.TargetBot >= 0 ? 2.4f : 4.8f, 1.2f, s.Zoom);
            s.Pace = Lerp(s.Pace, wantPace, 1 - ExpNeg(dt * 3));
            s.SlideCooldown -= dt;
            if (s.Slide <= 0 && s.SlideCooldown <= 0 && s.TargetBot < 0 && s.Pace > 4 && s.Reload <= 0 && s.Throw <= 0 && s.Zoom < 0.1f)
            {
                s.Slide = SlideTime;
                s.SlideCooldown = b.Rng.Range(9, 15);
            }
            slide = SlideAmount(s.Slide);
            if (s.Slide > 0) s.Slide -= dt;
            s.Travel += dt * s.Pace * (1 + 0.8f * slide);
            feet = PathPoint(s.Path, s.PathLengths, PathCount, s.PathTotal, s.Travel);
            Vec ahead = PathPoint(s.Path, s.PathLengths, PathCount, s.PathTotal, s.Travel + 4);
            moveDir = Normalize(Sub(ahead, feet));
        }
        float stepPhase = s.Travel * 2.2f;
        float stride = Clamp(s.Pace / 4.8f, manual ? 0.0f : 0.2f, 1.0f);
        float sprint = Smooth(b.Player.RunPose);
        if (manual) stride *= b.Player.Grounded ? 1.0f - slide : 0.0f;
        float bob = (Abs(Sin(stepPhase)) - 0.5f) * (0.07f + 0.038f * sprint) * stride * (1 - s.Zoom * 0.7f);
        float sway = Sin(stepPhase) * 0.03f * stride * (1 - s.Zoom * 0.7f);
        Vec right = Normalize(Cross(V(0, 1, 0), moveDir));
        float height = Lerp(Lerp(1.68f + bob, 1.075f + bob*0.45f, Smooth(b.Player.Crouch)), 0.45f + bob * 0.2f, Smooth(b.Player.Prone));
        if (!s.InTank)
        {
            s.Eye = Add(Mad(feet, right, sway * (1 - slide)), V(0, Lerp(height, 0.95f, slide), 0));
            if (manual)
            {
                float requested = b.Player.Sprinting || s.Slide > 0 || b.Player.Respawn > 0 ? 0.0f
                    : static_cast<float>(keys.LeanRight - keys.LeanLeft);
                float amount = Lerp(b.Player.Lean, requested, 1 - ExpNeg(20 * dt));
                if (Abs(amount) < 0.001f) amount = 0;
                Vec side = Mul(right, amount < 0 ? -1.0f : 1.0f);
                float clearance = FpsRayCover(s, s.Eye, side, 0.62f);
                clearance = Min(clearance, FpsRayCover(s, Add(s.Eye, V(0,-0.15f,0)), side, 0.62f));
                b.Player.Lean = Clamp(amount, -Max(0, clearance - 0.1f) / 0.52f, Max(0, clearance - 0.1f) / 0.52f);
                s.Eye = Add(Mad(s.Eye, right, b.Player.Lean * 0.52f), V(0, -Abs(b.Player.Lean) * 0.065f, 0));
            }
        }
        if (slide > 0.3f && b.Rng.Unit() < dt * 60)
        {
            Particle* dust = Spawn(b, ParticleSmoke, Add(Mad(feet, moveDir, 0.9f), V(b.Rng.Range(-0.3f, 0.3f), 0.1f, b.Rng.Range(-0.3f, 0.3f))),
                Add(Mul(moveDir, b.Rng.Range(0.5f, 2.0f)), V(b.Rng.Range(-0.6f, 0.6f), b.Rng.Range(0.3f, 1.0f), b.Rng.Range(-0.6f, 0.6f))), 0.5f, 0.44f, 0.34f, b.Rng.Range(0.3f, 0.6f), b.Rng.Range(0.8f, 1.5f));
            dust->Drag = 1.5f;
        }

        s.NearbyCount = s.PlayerAttackers = 0;
        for (int i = 0; i < s.Actors; ++i)
        {
            Actor& a = s.Bots[i];
            Vec gap = Sub(s.Eye, a.P);
            if (manual && i >= s.SquadCount && (Dot(gap, gap) > 105 * 105 || a.Dead > 6))
            {
                a.Visible = 0;
                continue;
            }
            if (ActorOnStandby(b, a, gap)) continue;
            a.Think -= dt;
            s.Nearby[s.NearbyCount++] = i;
            s.WasAttacking[i] = a.Team == 0 && a.Dead <= 0 && a.Enemy == s.Actors;
            if (s.WasAttacking[i]) s.PlayerAttackers++;
        }
        ParallelFor(b, s.NearbyCount, FpsBotThink);
        if (manual) LimitAttackers(s);
        UpdateBots(b);
        UpdateIslandMission(b);
        UpdateGrenades(b);
        UpdateFires(b);
        UpdateChunks(b);

        int32_t target = -1;
        float bestScore = 1e9f;
        for (int i = 0; !manual && i < s.Actors; i++)
        {
            const Actor& a = s.Bots[i];
            if (!a.Visible || a.Team != 0 || a.Dead > 0) continue;
            Vec to = Sub(ActorChest(a), s.Eye);
            float distance = Length(to);
            float facing = Dot(Mul(to, 1.0f / distance), s.Forward);
            float score = distance * (1.6f - facing);
            if (score < bestScore && facing > -0.2f) { bestScore = score; target = i; }
        }
        s.TargetBot = target;
        Vec desired = moveDir;
        float targetDistance = 0;
        if (target >= 0)
        {
            Vec aimAt = s.Bots[target].Crouch > 0.5f ? ActorHead(s.Bots[target]) : ActorChest(s.Bots[target]);
            Vec to = Sub(aimAt, s.Eye);
            targetDistance = Length(to);
            desired = Mul(to, 1.0f / targetDistance);
        }
        float turn = 1 - ExpNeg(dt * (target >= 0 ? 7.0f : 3.0f));
        if (!manual) s.Forward = Normalize(LerpVec(s.Forward, desired, turn));
        if (manual) TryResupply(b);
        keys.Use = false;
        if (manual && !s.InTank && b.Player.Respawn <= 0)
        {
            int32_t mask = s.WeaponMask ? s.WeaponMask : 0x03;
            int32_t next = s.Weapon;
            if (keys.Number >= 1 && keys.Number <= WeaponCount)
            {
                int32_t cand = keys.Number - 1;
                if (mask & (1 << cand)) next = cand;
            }
            else if (keys.Wheel)
            {
                int32_t step = keys.Wheel > 0 ? 1 : -1;
                for (int k = 1; k <= WeaponCount; ++k)
                {
                    int32_t cand = (s.Weapon + step * k + WeaponCount * 4) % WeaponCount;
                    if (mask & (1 << cand)) { next = cand; break; }
                }
            }
            if (next != s.Weapon && s.Throw <= 0)
            {
                s.Mags[s.Weapon] = s.Ammo;
                s.Spares[s.Weapon] = s.Reserve;
                s.Weapon = next;
                s.Ammo = s.Mags[next];
                s.Reserve = s.Spares[next];
                s.Reload = s.Zoom = s.Queued = s.Flash = 0;
                s.Switch = SwitchTime;
                s.FireTimer = Max(s.FireTimer, SwitchTime * 0.8f);
                Emit(b.Sounds, Click, 0.22f);
            }
        }
        const WeaponSpec& spec = Weapons[manual ? s.Weapon : WeaponRifle];
        keys.Wheel = 0;
        if (s.Switch > 0) s.Switch = Max(0.0f, s.Switch - dt);
        if (manual && keys.Reload && s.Throw <= 0 && b.Player.BombHold <= 0 && s.Reserve > 0 && s.Ammo < spec.Mag && s.Reload <= 0 && b.Player.Respawn <= 0)
        {
            s.Reload = ReloadTime;
            s.Burst = s.MagDropped = 0;
        }
        keys.Reload = false;
        if (manual)
        {
            b.Player.Bombs = Min(SkillCharges, b.Player.Bombs + dt / BombRecharge);
            {
                PlayerControl& pc = b.Player;
                pc.Heals = Min(SkillCharges, pc.Heals + dt / HealRecharge);
                if (keys.Heal && pc.Heals >= 1 && pc.Inject <= 0 && pc.Respawn <= 0 && pc.BombHold <= 0 && s.Throw <= 0 && s.PlayerHp < 100)
                {
                    pc.Inject = InjectTime;
                    pc.Heals -= 1;
                    s.Reload = 0;
                    Emit(b.Sounds, Click, 0.3f);
                }
                if (pc.Inject > 0)
                {
                    float before = pc.Inject;
                    pc.Inject = Max(0.0f, pc.Inject - dt);
                    if (before > InjectTime * 0.5f && pc.Inject <= InjectTime * 0.5f)
                    {
                        s.PlayerHp = Min(100.0f, s.PlayerHp + 30);
                        Emit(b.Sounds, Stick, 0.35f);
                        s.Damage = 0;
                    }
                }
            }
            keys.Heal = false;
            PlayerControl& hold = b.Player;
            bool active = hold.Playing && !hold.MatchOver && hold.Respawn <= 0;
            bool canThrow = active && hold.BombHold <= 0 && hold.Inject <= 0 && s.Reload <= 0 && s.Throw <= 0 && s.Switch <= 0;
            if (canThrow && keys.Bomb && hold.Bombs >= 1) hold.BombHold = 0.001f;
            if (hold.BombHold > 0)
            {
                if (keys.Cancel || hold.Respawn > 0 || s.Switch > 0) hold.BombHold = 0;
                else if (keys.BombHeld)
                {
                    if (hold.BombHold < 0.2f && hold.BombHold + dt >= 0.2f) Emit(b.Sounds, Click, 0.22f);
                    hold.BombHold = Min(2.0f, hold.BombHold + dt);
                }
                else
                {
                    s.Throw = ThrowTime * 0.55f;
                    s.ThrowReleased = 0;
                    s.StickyArm = 1;
                    s.ThrowPower = StickySpeed(hold.BombHold);
                    Emit(b.Sounds, Skid, 0.14f);
                    hold.Bombs -= 1;
                    hold.BombHold = 0;
                }
            }
            if (keys.Map) b.Player.MapOpen = !b.Player.MapOpen;
            if (b.Player.Respawn > 0) b.Player.MapOpen = false;
        }
        if (manual && keys.Menu) b.Player.MenuOpen = !b.Player.MenuOpen;
        keys.Bomb = keys.Map = keys.Cancel = keys.Menu = false;
        keys.Number = 0;
        bool ready = !cineLocked && !s.InTank && !b.Player.Sprinting && b.Player.RunPose <= 0 && b.Player.Respawn <= 0 && b.Player.BombHold <= 0 && b.Player.Inject <= 0;
        if (!s.InTank)
        {
            s.Zoom = (manual ? keys.Aim && ready : target >= 0 && targetDistance > 14) && s.Reload <= 0 && s.Throw <= 0 ? Min(1.0f, s.Zoom + dt * (manual ? 9.0f : 5.0f)) : Max(0.0f, s.Zoom - dt * (manual ? 8.0f : 4.0f));
            b.Fov = Lerp(1.25f + 0.075f * sprint + 0.12f * Smooth(b.Player.Dash / DashTime), spec.ZoomFov, s.Zoom);
        }

        s.FireTimer -= dt;
        bool forced = s.ForcedShot > 0 && target >= 0;
        if (s.ForcedShot > 0 && target < 0) s.ForcedShot = 0;
        bool pressed = !s.InTank && (keys.Tap || (keys.Fire && spec.Automatic));
        if (!ready || s.Reload > 0 || s.Switch > 0 || s.Throw > 0) s.Queued = 0;
        else if (!s.InTank && keys.Tap && s.FireTimer > 0) s.Queued = 0.25f;
        bool aligned = manual ? (pressed || (s.Queued > 0 && s.FireTimer <= 0)) && ready : target >= 0 && Dot(s.Forward, desired) > 0.995f;
        if (!s.InTank) keys.Tap = false;
        s.Queued = Max(0.0f, s.Queued - dt);
        if (!s.InTank && ((aligned && s.FireTimer <= 0 && s.Ammo > 0 && s.Reload <= 0 && s.Throw <= 0 && s.Switch <= 0) || forced))
        {
            Vec r = Normalize(Cross(V(0, 1, 0), s.Forward));
            Vec up = Cross(s.Forward, r);
            float spread = Lerp(spec.HipSpread, spec.AimSpread, s.Zoom) * Lerp(1.0f, 0.6f, b.Player.Prone);
            Vec muzzle = Add(Add(Mad(s.Eye, s.Forward, 0.9f), Mul(r, Lerp(0.2f, 0.0f, s.Zoom))), Mul(up, Lerp(-0.16f, -0.08f, s.Zoom)));
            if (b.Player.Playing) b.Outcome->Shots++;
            int pellets = (manual && s.Weapon == WeaponShotgun) ? 8 : 1;
            for (int pellet = 0; pellet < pellets; ++pellet)
            {
                Vec offset = Add(Mul(r, b.Rng.Range(-spread, spread)), Mul(up, b.Rng.Range(-spread * 0.7f, spread) + s.Recoil * 0.015f));
                Vec dir = Normalize(Add(forced ? desired : s.Forward, offset));
                FpsShoot(b, manual ? s.Eye : muzzle, dir, -1, manual ? spec.Damage : 0, spec.HeadDamage, spec.Range, pellet > 0);
            }
            Vec port = Add(Add(Mad(s.Eye, s.Forward, 0.5f), Mul(r, Lerp(0.23f, 0.12f, s.Zoom))), Mul(up, Lerp(-0.19f, -0.14f, s.Zoom)));
            EjectCasing(b, port, r, up, s.Forward);
            s.Recoil = Min(1.0f, s.Recoil + spec.Kick);
            s.Burst++;
            s.Queued = 0;
            if (s.Ammo > 0) s.Ammo--;
            s.FireTimer = (!manual && s.Burst % 6 == 0) ? 0.45f : spec.Interval;
            if (manual && s.Weapon != WeaponRifle) s.Shake = Max(s.Shake, s.Weapon == WeaponLmg ? 0.08f : s.Weapon == WeaponScar ? 0.12f : 0.25f);
            s.ForcedShot = 0;
            s.Flash = 0.05f;
        }
        if (!s.InTank && s.Ammo <= 0 && (!manual || (b.Player.Respawn <= 0 && s.Reserve > 0 && s.Throw <= 0 && b.Player.BombHold <= 0)) && s.Reload <= 0) { s.Reload = ReloadTime; s.Burst = 0; s.MagDropped = 0; }
        if (s.Reload > 0)
        {
            s.Reload -= dt;
            if (!s.MagDropped && s.Reload < ReloadTime * 0.9f)
            {
                s.MagDropped = 1;
                Emit(b.Sounds, Click, 0.24f);
                Vec rgt = Normalize(Cross(V(0, 1, 0), s.Forward));
                Chunk* mag = SpawnChunk(b, Add(Add(Mad(s.Eye, s.Forward, 0.5f), Mul(rgt, 0.12f)), V(0, -0.38f, 0)), Add(Mul(s.Forward, 0.4f), V(0, -1.2f, 0)), 0.03f, 0.06f, 0.06f, 0.065f, MaterialConcrete);
                mag->Length = 0.16f;
                mag->Spin = 3;
                mag->Life = 8;
            }
            if (s.Reload <= 0)
            {
                Emit(b.Sounds, Click, 0.28f);
                if (manual)
                {
                    int transfer = MinI(spec.Mag - s.Ammo, s.Reserve);
                    s.Reserve -= transfer;
                    s.Ammo += transfer;
                }
                else { s.Ammo = 30; s.Reserve = s.Reserve >= 30 ? s.Reserve - 30 : 210; }
            }
        }
        s.Recoil = Max(0.0f, s.Recoil - dt * 4.5f);
        if (s.HitMarker > 0) s.HitMarker -= dt;
        if (s.HeadMarker > 0) s.HeadMarker -= dt;
        if (s.Flash > 0) s.Flash -= dt;
        s.BlastFlash = Max(0.0f, s.BlastFlash - dt * 3);
        s.Damage = Max(0.0f, s.Damage - dt * 1.2f);
        UpdateRecovery(b);
        for (int i = 0; i < MaxDecals; i++) if (s.Decals[i].Life > 0) s.Decals[i].Life -= dt;

        if (s.Throw <= 0) s.StickyArm = 0;
        if (s.Throw > 0)
        {
            s.Throw -= dt;
            if (!s.ThrowReleased && s.Throw < ThrowTime * 0.5f)
            {
                s.ThrowReleased = 1;
                Vec left = Normalize(Cross(s.Forward, V(0, 1, 0)));
                Vec hand = Add(Add(Mad(s.Eye, s.Forward, 0.45f), Mul(left, 0.12f)), V(0, 0.08f, 0));
                if (!ClearSegment(s, s.Eye, hand)) hand = s.Eye;
                LaunchSticky(s, hand, s.Forward, s.ThrowPower);
            }
        }

        s.Shake = Max(0.0f, s.Shake - dt * 1.5f);
        Vec shake = V(Sin(b.Time * 71) * s.Shake * 0.06f, Sin(b.Time * 53) * s.Shake * 0.05f, 0);
        Vec kicked = Normalize(Add(s.Forward, V(0, s.Recoil * Lerp(0.055f, 0.03f, s.Zoom), 0)));
        Vec throwSway = V(0, 0, 0);
        float throwRoll = 0;
        if (manual && (b.Player.BombHold > 0 || s.StickyArm))
        {
            float pull = b.Player.BombHold > 0 ? Smooth(Clamp(b.Player.BombHold / 0.8f, 0, 1)) : 0;
            float t = b.Player.BombHold > 0 ? 0 : Clamp(1 - s.Throw / ThrowTime, 0, 1);
            float lunge = Pulse(t, 0.45f, 0.75f);
            Vec flatForward = Normalize(V(s.Forward.X, 0, s.Forward.Z));
            throwSway = Add(Mul(flatForward, -0.05f * pull + 0.08f * lunge), V(0, 0.015f * pull - 0.03f * lunge, 0));
            throwRoll = 0.035f * pull - 0.05f * lunge;
        }
        bool down = manual && b.Player.Respawn > 0;
        s.DeathTime = down ? s.DeathTime + dt : 0;
        Vec deathLook = kicked;
        if (down)
        {
            float t = s.DeathTime;
            float buckle = Smooth(Clamp(t / 0.25f, 0, 1)), fall = Smooth(Clamp((t - 0.15f) / 0.6f, 0, 1));
            float floorY = TerrainAt(s.Terrain, s.Eye.X, s.Eye.Z);
            float landed = Max(0.0f, t - 0.75f);
            float bounce = t > 0.75f ? 0.07f * ExpNeg(landed * 8) * Abs(Sin(landed * 20)) : 0;
            float eyeY = Lerp(s.Eye.Y - 0.4f * buckle, floorY + 0.3f, fall) + bounce;
            Vec flatForward = Normalize(V(s.Forward.X, 0, s.Forward.Z));
            Vec side = Normalize(Cross(V(0, 1, 0), flatForward));
            if (b.Player.HasKiller && b.Player.KilledBy >= 0 && b.Player.KilledBy < s.Actors && s.Bots[b.Player.KilledBy].Dead <= 0)
                b.Player.KillerAt = ActorHead(s.Bots[b.Player.KilledBy]);
            float tip = b.Player.HasKiller && Dot(Sub(b.Player.KillerAt, s.Eye), side) < 0 ? -1.0f : 1.0f;
            throwSway = Add(Mul(flatForward, 0.45f * fall), Mul(side, 0.25f * fall * tip));
            throwSway.Y = eyeY - s.Eye.Y;
            Vec dropped = Normalize(Add(kicked, V(0, -0.2f * fall, 0)));
            deathLook = dropped;
            throwRoll = tip * 1.2f * fall;
        }
        s.ThrowRoll = Lerp(s.ThrowRoll, throwRoll, 1 - ExpNeg(dt * (down ? 30 : 14)));
        b.Eye = Add(Add(s.Eye, shake), throwSway);
        b.Target = down ? Mad(b.Eye, deathLook, 10) : Add(Add(Mad(s.Eye, kicked, 10), shake), throwSway);
        if (FrontBackdrop(b.Front)) MenuCamera(b);
        if (InCinematic(b))
        {
            float heliYaw;
            Vec pos;
            IslandHeliPose(b, b.Player.IntroTime, pos, heliYaw);
            Vec f = V(Sin(heliYaw), 0, Cos(heliYaw)), r = V(Cos(heliYaw), 0, -Sin(heliYaw));
            float tt = b.Player.IntroTime;
            b.Eye = Add(pos, Add(Add(Mul(r, -0.6f), Mul(f, -1.7f)), V(0, 1.8f + Sin(tt * 2.3f) * 0.03f, 0)));
            Vec look = Normalize(Add(Add(Mul(r, 1.0f), Mul(f, 0.55f + Sin(tt * 0.4f) * 0.2f)), V(0, -0.2f + Sin(tt * 1.1f) * 0.03f, 0)));
            b.Target = Add(b.Eye, look);
            b.Fov = 1.2f;
        }

        if (IslandLookNorth > 0)
        {
            float k = Smooth(Clamp((5.0f - IslandLookNorth) / 1.2f, 0, 1)) * Smooth(Clamp(IslandLookNorth / 0.8f, 0, 1));
            Vec want = Normalize(Sub(V(0, 175, 380), b.Eye));
            Vec cur = Normalize(Sub(b.Target, b.Eye));
            b.Target = Add(b.Eye, Normalize(LerpVec(cur, want, k)));
            b.Fov = Lerp(b.Fov, 0.7f, k);
        }
        UpdateStoryCine(b);
        for (int i = 0; i < s.Actors; i++)
        {
            const Actor& a = s.Bots[i];
            float range = DistanceXZ(a.P, s.Eye);
            if (range > 95 || (a.Team == 2 && a.Dead > 6)) continue;
            if (a.Team == 2 && range > 14)
            {
                Vec ahead = Sub(a.P, s.Eye);
                if (Dot(ahead, s.Forward) < -3) continue;
                if (a.Tag >= 200 && !ClearSegment(s, s.Eye, Add(a.P, V(0, 1.2f, 0)))) continue;
            }
            DrawActor(b, a, i);
        }
        for (int k = 0; k < MaxGrenades; k++)
        {
            const Grenade& g = s.Grenades[k];
            if (!g.Active) continue;
            if (g.Sticky)
            {
                Vec up = g.Stuck ? V(0, 1, 0) : Normalize(V(Sin(g.Spin), Cos(g.Spin), 0.3f));
                Vec side = Normalize(Cross(up, Abs(up.Y) > 0.9f ? V(0, 0, 1) : V(0, 1, 0)));
                bool lit = g.Stuck && g.Beep > 0.05f + 0.25f * Clamp(g.Fuse / StickFuse, 0, 1);
                DrawC4(b, g.P, side, up, Cross(side, up), lit, true);
                if (lit) FrameLight(b, Mad(g.P, up, 0.2f), 3, 1.0f, 0.1f, 0.05f, 2.5f);
                continue;
            }
            Vec spinDir = V(Sin(g.Spin), Cos(g.Spin), 0);
            Dynamic(b, Segment(Mad(g.P, spinDir, -0.06f), Mad(g.P, spinDir, 0.06f), 0.1f, 0.1f, V(0, 0, 1)), 0.22f, 0.26f, 0.16f, MeshSphere);
            Dynamic(b, Segment(Mad(g.P, spinDir, 0.05f), Mad(g.P, spinDir, 0.1f), 0.04f, 0.03f, V(0, 0, 1)), 0.5f, 0.5f, 0.45f);
        }
        for (int i = 0; i < MaxDecals; i++)
        {
            const Decal& d = s.Decals[i];
            if (d.Life <= 0 || DistanceXZ(d.P, s.Eye) > 45) continue;
            Vec n = d.N;
            Vec t = Normalize(Cross(n, Abs(n.Y) > 0.9f ? V(1, 0, 0) : V(0, 1, 0)));
            Vec bt = Cross(t, n);
            float fade = Clamp(d.Life / 3, 0, 1);
            if (d.Kind >= 2)
            {
                float size = d.Kind == 3 ? 1.5f : 0.55f;
                float age = Clamp(1 - d.Life / 90, 0, 1);
                DrawItem* pool = Dynamic(b, Orient(t, n, bt, Mad(d.P, n, 0.008f), V(size, 0.01f, size * 0.8f)), Lerp(0.3f, 0.14f, age), 0.02f, 0.02f, MeshRock);
                if (pool) pool->Params[1] = 1.5f;
                continue;
            }
            if (d.Kind)
            {
                Dynamic(b, Orient(t, n, bt, Mad(d.P, n, 0.012f), V(2.6f * fade, 0.012f, 2.6f * fade)), 0.04f, 0.035f, 0.03f, MeshCylinder);
                continue;
            }
            Dynamic(b, Orient(t, n, bt, Mad(d.P, n, 0.004f), V(0.045f * fade, 0.004f, 0.045f * fade)), 0.3f, 0.28f, 0.25f, MeshCylinder);
            Dynamic(b, Orient(t, n, bt, Mad(d.P, n, 0.007f), V(0.016f * fade, 0.004f, 0.016f * fade)), 0.03f, 0.028f, 0.025f, MeshCylinder);
        }
        DrawIslandTerrain(b);
        DrawStory(b);
        for (int k = 0; k < s.TankCount; k++) if (DistanceXZ(s.Tanks[k].P, b.Eye) < 140) DrawTank(b, s.Tanks[k]);
        if (b.Player.BombHold > 0) DrawStickyArc(b);
        DrawChunks(b);
    }

    void Glove(Bench& b, const Matrix& world, int32_t mesh)
    {
        if (GunLift) Surface(Dynamic(b, world, 0.3f, 0.25f, 0.18f, mesh), MaterialFabric, 22);
        else Surface(Dynamic(b, world, 0.075f, 0.07f, 0.06f, mesh), MaterialFabric, 22);
    }

    void Finger(Bench& b, Vec a, Vec c, float radius, Vec side)
    {
        Glove(b, Segment(a, c, radius, radius, side), MeshCylinder);
        Glove(b, Place(c, V(radius, radius, radius)), MeshSphere);
        if (GunLift) Shiny(Dynamic(b, Place(a, V(radius * 1.15f, radius * 1.15f, radius * 1.15f)), 0.07f, 0.065f, 0.06f, MeshSphere), 0.8f);
        else Glove(b, Place(a, V(radius * 1.05f, radius * 1.05f, radius * 1.05f)), MeshSphere);
    }

    void DrawHand(Bench& b, Vec wrist, Vec fwd, Vec palm, Vec thumb, float curl, float thumbCurl, float k = 1, float indexCurl = -1)
    {
        Vec back = Mul(palm, -1);
        if (indexCurl < 0) indexCurl = curl;
        Glove(b, Orient(thumb, back, fwd, Mad(wrist, fwd, 0.05f * k), V(0.086f * k, 0.036f * k, 0.1f * k)), MeshSphere);
        Glove(b, Orient(thumb, back, fwd, Add(Mad(wrist, fwd, 0.072f * k), Mul(back, 0.002f * k)), V(0.084f * k, 0.03f * k, 0.05f * k)), MeshSphere);
        Glove(b, Orient(thumb, back, fwd, Mad(wrist, fwd, 0.01f * k), V(0.064f * k, 0.038f * k, 0.05f * k)), MeshSphere);
        Glove(b, Orient(thumb, back, fwd, Add(Add(Mad(wrist, fwd, 0.03f * k), Mul(thumb, 0.026f * k)), Mul(palm, 0.012f * k)), V(0.034f * k, 0.026f * k, 0.05f * k)), MeshSphere);
        const float lengths[4] = { 0.088f, 0.096f, 0.09f, 0.072f };
        const float radii[4] = { 0.0118f, 0.0122f, 0.0116f, 0.0104f };
        const float share[3] = { 0.46f, 0.3f, 0.24f };
        for (int f = 0; f < 4; f++)
        {
            Vec joint = Add(Add(Mad(wrist, fwd, (0.09f - (f == 3 ? 0.008f : 0)) * k), Mul(thumb, (0.027f - f * 0.0182f) * k)), Mul(back, 0.004f * k));
            Vec d = Normalize(Add(fwd, Mul(thumb, (1.5f - f) * 0.012f)));
            Glove(b, Place(Add(joint, Mul(back, 0.006f * k)), V(0.026f * k, 0.024f * k, 0.026f * k)), MeshSphere);
            Vec n = palm;
            float c = f == 0 ? indexCurl : curl;
            for (int seg = 0; seg < 3; seg++)
            {
                float a = c * (seg == 0 ? 1.15f : seg == 1 ? 1.35f : 0.95f) + 0.05f;
                Vec d2 = Normalize(Add(Mul(d, Cos(a)), Mul(n, Sin(a))));
                n = Normalize(Sub(Mul(n, Cos(a)), Mul(d, Sin(a))));
                d = d2;
                Vec next = Mad(joint, d, lengths[f] * share[seg] * k);
                Finger(b, joint, next, radii[f] * (1 - seg * 0.08f) * k, thumb);
                joint = next;
            }
        }
        Vec tj = Add(Add(Mad(wrist, fwd, 0.028f * k), Mul(thumb, 0.042f * k)), Mul(palm, 0.014f * k));
        Vec td = Normalize(Add(Add(Mul(fwd, 0.62f), Mul(thumb, 0.62f)), Mul(palm, 0.28f)));
        Vec inward = Normalize(Add(Mul(thumb, -1), Mul(palm, 0.5f)));
        for (int seg = 0; seg < 2; seg++)
        {
            float a = thumbCurl * (seg ? 0.9f : 0.55f);
            td = Normalize(Add(Mul(td, Cos(a)), Mul(inward, Sin(a))));
            Vec next = Mad(tj, td, (seg ? 0.032f : 0.04f) * k);
            Finger(b, tj, next, (seg ? 0.012f : 0.0135f) * k, palm);
            tj = next;
        }
    }

    void Sleeve(Bench& b, Vec wrist, Vec elbow, float radius, Vec side, const TeamLook& look)
    {
        Surface(Dynamic(b, Segment(wrist, elbow, radius, radius, side), look.Shirt[0], look.Shirt[1], look.Shirt[2], MeshCylinder), look.Camo, 6);
        Surface(Dynamic(b, Segment(Mad(wrist, Normalize(Sub(elbow, wrist)), -0.01f), Mad(wrist, Normalize(Sub(elbow, wrist)), 0.035f), radius * 1.08f, radius * 1.08f, side),
            look.Shirt[0] * 0.75f, look.Shirt[1] * 0.75f, look.Shirt[2] * 0.75f, MeshCylinder), look.Camo, 6);
    }

    void DrawThrowHand(Bench& b, Vec f, Vec r, Vec u)
    {
        const FpsState& s = *b.Fps;
        const TeamLook& look = GunLift ? PlayLooks[1] : Looks[1];
        float hold = b.Player.BombHold;
        auto at = [&](float fw, float rt, float up) { return Add(Add(Mad(b.Eye, f, fw), Mul(r, rt)), Mul(u, up)); };
        Vec low = at(0.42f, 0.2f, -0.34f), cocked = at(0.3f, 0.26f, -0.08f), back = at(0.32f, 0.25f, -0.06f);
        Vec hand = low;
        bool holding = true, armed = false;
        float guide = 0;
        if (hold > 0)
        {
            float raise = Smooth(Clamp(hold / 0.25f, 0, 1)), pull = Smooth(Clamp((hold - 0.15f) / 0.65f, 0, 1));
            hand = LerpVec(LerpVec(low, cocked, raise), back, pull);
            armed = hold > 0.2f;
            guide = raise;
        }
        else
        {
            float t = Clamp(1 - s.Throw / ThrowTime, 0, 1);
            Vec over = at(0.32f, 0.16f, 0.16f), release = at(0.78f, 0.05f, -0.04f), follow = at(0.48f, -0.06f, -0.5f);
            if (t < 0.5f)
            {
                float k = Smooth(Clamp((t - 0.45f) / 0.05f, 0, 1));
                hand = Add(Add(Mul(back, (1 - k) * (1 - k)), Mul(over, 2 * k * (1 - k))), Mul(release, k * k));
                armed = true;
                guide = 1 - k;
            }
            else
            {
                hand = LerpVec(release, follow, Smooth((t - 0.5f) / 0.35f));
                holding = false;
            }
        }
        Vec shoulder = at(-0.02f, 0.26f, -0.34f);
        Vec mid = Mul(Add(shoulder, hand), 0.5f);
        Vec elbow = Add(Add(mid, Mul(r, 0.1f)), Mul(u, -0.12f));
        Vec hf = Normalize(Sub(hand, elbow)), hr = Normalize(Cross(u, hf)), hu = Cross(hf, hr);
        Sleeve(b, Mad(elbow, Normalize(Sub(shoulder, elbow)), 0.02f), shoulder, 0.05f, r, look);
        Sleeve(b, Mad(hand, Mul(hf, -1), 0.06f), elbow, 0.042f, r, look);
        Vec wrist = Mad(hand, hf, -0.05f);
        if (holding)
        {
            Vec c4 = Add(Mad(hand, hf, 0.03f), Mul(hu, 0.04f));
            DrawC4(b, c4, hr, hu, hf, armed, false);
            DrawHand(b, wrist, hf, hu, hr, 0.62f, 0.5f);
        }
        else DrawHand(b, wrist, hf, Mul(hu, -1), hr, 0.12f, 0.1f);
        if (guide > 0.01f)
        {
            Vec palm = LerpVec(at(0.3f, -0.3f, -0.5f), at(0.55f, -0.14f, -0.1f), Smooth(guide));
            Vec lshoulder = at(-0.02f, -0.26f, -0.34f);
            Vec lelbow = Add(Add(Mul(Add(lshoulder, palm), 0.5f), Mul(r, -0.1f)), Mul(u, -0.1f));
            Vec lf = Normalize(Sub(palm, lelbow)), lr = Normalize(Cross(u, lf)), lu = Cross(lf, lr);
            Sleeve(b, Mad(lelbow, Normalize(Sub(lshoulder, lelbow)), 0.02f), lshoulder, 0.05f, r, look);
            Sleeve(b, Mad(palm, Mul(lf, -1), 0.06f), lelbow, 0.042f, r, look);
            DrawHand(b, Mad(palm, lf, -0.04f), lf, Mul(lu, -1), lr, 0.15f, 0.1f);
        }
    }

    void DrawInjectHands(Bench& b, Vec f, Vec r, Vec u)
    {
        const TeamLook& look = GunLift ? PlayLooks[1] : Looks[1];
        float t = Clamp(1 - b.Player.Inject / InjectTime, 0, 1);
        auto at = [&](float fw, float rt, float up) { return Add(Add(Mad(b.Eye, f, fw), Mul(r, rt)), Mul(u, up)); };
        float rise = Smooth(Clamp(t / 0.22f, 0, 1)) * (1 - Smooth(Clamp((t - 0.78f) / 0.22f, 0, 1)));
        float drop = (1 - rise) * 0.45f;
        Vec lshoulder = at(-0.02f, -0.26f, -0.34f - drop);
        Vec lelbow = at(0.38f, -0.2f, -0.17f - drop);
        Vec lwrist = at(0.46f, 0.05f, -0.12f - drop);
        Sleeve(b, Mad(lelbow, Normalize(Sub(lshoulder, lelbow)), 0.02f), lshoulder, 0.05f, r, look);
        Sleeve(b, lwrist, lelbow, 0.045f, u, look);
        Vec lf = Normalize(Sub(lwrist, lelbow)), lu = u, lr = Normalize(Cross(lu, lf));
        lu = Normalize(Cross(lf, lr));
        DrawHand(b, lwrist, lf, lu, lr, 0.38f, 0.25f);
        Vec spot = Add(LerpVec(lelbow, lwrist, 0.55f), Mul(lu, 0.05f));
        Vec hover = Add(spot, Add(Mul(u, 0.13f), Mul(r, 0.03f)));
        Vec press = Add(spot, Mul(u, 0.06f));
        Vec start = at(0.36f, 0.26f, -0.5f);
        float stab = Smooth(Clamp((t - 0.32f) / 0.12f, 0, 1)) * (1 - Smooth(Clamp((t - 0.66f) / 0.1f, 0, 1)));
        Vec hand = LerpVec(LerpVec(start, hover, rise), press, stab);
        hand = Add(hand, Mul(u, -drop));
        Vec rshoulder = at(-0.02f, 0.26f, -0.34f - drop);
        Vec relbow = Add(Add(Mul(Add(rshoulder, hand), 0.5f), Mul(r, 0.12f)), Mul(u, -0.1f));
        Sleeve(b, Mad(relbow, Normalize(Sub(rshoulder, relbow)), 0.02f), rshoulder, 0.05f, r, look);
        Sleeve(b, Mad(hand, Normalize(Sub(relbow, hand)), 0.05f), relbow, 0.042f, r, look);
        Vec down = Mul(u, -1), side = Normalize(Cross(down, f));
        Vec fwd = Normalize(Cross(side, down));
        {
            Vec grip = Mul(r, -1), palmIn = f;
            Vec wristR = Sub(Mad(hand, grip, -0.07f), Mul(palmIn, 0.03f));
            DrawHand(b, wristR, grip, palmIn, u, 0.95f, 0.6f);
            (void)side; (void)fwd;
        }
        Vec top = Add(hand, Mul(u, 0.07f)), tip = Add(hand, Mul(u, -0.075f));
        float plunge = Smooth(Clamp((t - 0.45f) / 0.15f, 0, 1));
        Dynamic(b, Segment(Add(top, Mul(u, -0.01f)), tip, 0.016f, 0.016f, side), 0.2f, 0.5f, 0.25f, MeshCylinder);
        Dynamic(b, Segment(Add(top, Mul(u, 0.03f - plunge * 0.025f)), top, 0.013f, 0.013f, side), 0.95f, 0.5f, 0.1f, MeshCylinder);
        Dynamic(b, Segment(tip, Add(tip, Mul(u, -0.03f)), 0.004f, 0.004f, side), 0.75f, 0.75f, 0.78f, MeshCylinder);
        if (t > 0.45f && t < 0.7f) SetItem(Dynamic(b, Place(Mad(hand, u, -0.02f), V(0.02f, 0.04f, 0.02f)), 0.3f, 1.0f, 0.5f, MeshSphere), 0, 0, 0.9f);
    }

    bool Scoped(const Bench& b) { return (b.Config.Flags & FlagInteractive) && !b.Fps->InTank && (b.Fps->Weapon == WeaponScar || b.Fps->Weapon == WeaponEm) && b.Fps->Zoom > 0.85f; }

    void DrawViewModel(Bench& b)
    {
        FpsState& s = *b.Fps;
        if (Scoped(b) || s.InTank || s.CineActive || InIntro(b) || s.Ending != 0 || s.DeathTime > 0.5f || FrontBackdrop(b.Front) || HideViewModel) return;
        Vec f = Normalize(Sub(b.Target, b.Eye));
        Vec r = ViewRight(f, b.Player.Lean);
        Vec u = Cross(f, r);
        float z = s.Zoom;
        float stepPhase = s.Travel * 2.2f;
        float sway = Sin(stepPhase * 0.5f) * 0.014f * (1 - z * 0.85f);
        float bob = (Abs(Sin(stepPhase)) - 0.5f) * 0.016f * (1 - z * 0.85f);
        float reloadT = s.Reload > 0 ? Clamp(1 - s.Reload / ReloadTime, 0, 1) : 0;
        float cant = s.Reload > 0 ? Smooth(Clamp(reloadT / 0.1f, 0, 1)) * (1 - Smooth(Clamp((reloadT - 0.78f) / 0.22f, 0, 1))) : 0;
        float seat = Pulse(reloadT, 0.45f, 0.52f), slap = Pulse(reloadT, 0.53f, 0.58f), bolt = Pulse(reloadT, 0.66f, 0.71f);
        float throwT = s.Throw > 0 ? Clamp(1 - s.Throw / ThrowTime, 0, 1) : 0;
        float lower = s.Throw > 0 ? Sin(throwT * Pi) : 0;
        Vec base = Add(Add(Mad(b.Eye, f, 0.58f + z * 0.07f - s.Recoil * 0.06f - bolt * 0.02f), Mul(r, Lerp(0.21f, 0.0f, z) + sway - cant * 0.07f + lower * 0.06f)),
            Mul(u, Lerp(-0.21f, -0.112f, z) + bob + cant * 0.03f - lower * 0.17f + s.Recoil * 0.02f + seat * 0.012f + slap * 0.006f));
        if (s.Weapon == WeaponRifle && (b.Config.Flags & FlagInteractive))
            base = Add(base, Mul(Add(Mul(u, 0.095f), Mul(Sub(f, r), 0.065f)), cant));
        Vec fk = Normalize(Add(f, Mul(u, s.Recoil * 0.07f + cant * 0.14f - lower * 0.25f + seat * 0.03f)));
        float motion = 1 - cant * 0.75f;
        float slide = SlideAmount(s.Slide) * motion;
        base = Add(base, Add(Mul(u, -0.05f * slide), Mul(r, -0.03f * slide)));
        float run = Smooth(b.Player.RunPose) * motion;
        float swing = Sin(stepPhase * 0.5f);
        if (run > 0)
        {
            base = Add(base, Mul(Add(Add(Mul(f, -0.065f), Mul(r, -0.035f + 0.046f * swing)),
                Mul(u, -0.075f + 0.024f * Cos(stepPhase))), run));
            fk = Normalize(Add(fk, Mul(Add(Mul(r, -0.68f + swing * 0.12f), Mul(u, -0.23f)), run)));
        }
        float roll = cant * 0.5f - lower * 0.35f + slide * 0.3f + run * (0.45f + 0.08f * swing);
        Vec rr = Normalize(Add(Mul(r, Cos(roll)), Mul(u, Sin(roll))));
        rr = Normalize(Sub(rr, Mul(fk, Dot(rr, fk))));
        Vec uu = Cross(fk, rr);
        bool stowing = b.Player.BombHold > 0 || (s.Throw > 0 && s.StickyArm) || b.Player.Inject > 0;
        s.Stow = Clamp(s.Stow + (stowing ? 1 : -1) * b.Dt * 6, 0, 1);
        base = Add(base, Mul(u, -0.3f * Smooth(s.Switch / SwitchTime) - 0.9f * Smooth(s.Stow) - 1.4f * Smooth(Clamp(s.DeathTime / 0.45f, 0, 1))));
        RifleFrame rifle = { base, rr, uu, fk, 1.0f };
        Vec handguard = RifleAt(rifle, 0, -0.045f, 0.24f);
        Vec leftHand = handguard;
        Vec magShift = V(0, 0, 0);
        bool magOn = true, fist = false, grenadeInHand = false;
        if (s.Reload > 0)
        {
            Vec magwell = RifleAt(rifle, 0, -0.15f, 0.05f);
            Vec pouch = Add(Add(Mad(b.Eye, f, 0.3f), Mul(r, -0.12f)), Mul(u, -0.55f));
            Vec below = RifleAt(rifle, 0, -0.32f, 0.08f);
            Vec catchPoint = RifleAt(rifle, -0.04f, -0.01f, -0.02f);
            Vec magHold = RifleAt(rifle, 0, -0.16f, 0.055f);
            if (reloadT < 0.1f) leftHand = LerpVec(handguard, magwell, Smooth(reloadT / 0.1f));
            else if (reloadT < 0.22f) { leftHand = LerpVec(magwell, pouch, Smooth((reloadT - 0.1f) / 0.12f)); magOn = false; }
            else if (reloadT < 0.36f) { leftHand = LerpVec(pouch, below, Smooth((reloadT - 0.22f) / 0.14f)); magShift = Sub(leftHand, magHold); }
            else if (reloadT < 0.5f) { leftHand = LerpVec(below, magHold, Smooth((reloadT - 0.36f) / 0.14f)); magShift = Sub(leftHand, magHold); }
            else if (reloadT < 0.6f) leftHand = Add(magHold, Mul(uu, -0.03f + slap * 0.02f));
            else if (reloadT < 0.72f) leftHand = LerpVec(Add(magHold, Mul(uu, -0.03f)), catchPoint, Smooth((reloadT - 0.6f) / 0.08f));
            else leftHand = LerpVec(catchPoint, handguard, Smooth((reloadT - 0.72f) / 0.28f));
            fist = reloadT >= 0.1f && reloadT < 0.72f;
        }
        else if (s.Throw > 0 && !s.StickyArm)
        {
            Vec cocked = Add(Add(Mad(b.Eye, f, 0.18f), Mul(r, -0.22f)), Mul(u, 0.0f));
            Vec release = Add(Add(Mad(b.Eye, f, 0.6f), Mul(r, -0.06f)), Mul(u, 0.02f));
            Vec away = Add(Add(Mad(b.Eye, f, 0.35f), Mul(r, -0.28f)), Mul(u, -0.42f));
            if (throwT < 0.35f) leftHand = LerpVec(handguard, cocked, Smooth(throwT / 0.35f));
            else if (throwT < 0.5f) leftHand = LerpVec(cocked, release, (throwT - 0.35f) / 0.15f);
            else if (throwT < 0.72f) leftHand = LerpVec(release, away, Smooth((throwT - 0.5f) / 0.22f));
            else leftHand = LerpVec(away, handguard, Smooth((throwT - 0.72f) / 0.28f));
            fist = true;
            grenadeInHand = throwT < 0.5f;
        }
        if (s.Weapon == WeaponScar) DrawScar(b, rifle, magOn, magShift);
        else if (s.Weapon == WeaponShotgun)
        {
            float pump = s.FireTimer > 0.1f ? Sin(Clamp((s.FireTimer - 0.1f) / 0.52f, 0.0f, 1.0f) * Pi) : 0.0f;
            DrawShotgun(b, rifle, pump);
        }
        else if (s.Weapon == WeaponLmg) DrawLmg(b, rifle, magOn, magShift);
        else if (s.Weapon == WeaponEm) DrawEmRifle(b, rifle, magOn, magShift);
        else
        {
            DrawRifle(b, rifle, 2, magOn, magShift, (b.Config.Flags & FlagInteractive) != 0);
            if (z > 0.5f)
            {
                float a = Smooth(Clamp((z - 0.5f) / 0.4f, 0, 1));
                Vec c = RifleAt(rifle, 0, 0.113f, 0.03f);
                Glow(Dynamic(b, Place(c, V(0.0026f, 0.0026f, 0.0026f)), 1.0f, 0.08f, 0.04f, MeshSphere), 1.3f * a);
                for (int k = 0; k < 28; k++)
                {
                    float ang = k * (2 * Pi / 28);
                    Vec p = Add(Add(c, Mul(rr, Cos(ang) * 0.0125f)), Mul(uu, Sin(ang) * 0.0125f));
                    Glow(Dynamic(b, Place(p, V(0.0011f, 0.0011f, 0.0011f)), 1.0f, 0.1f, 0.05f, MeshSphere), 1.1f * a);
                }
            }
        }
        if (s.Stow > 0.01f && b.Player.Inject > 0) DrawInjectHands(b, f, r, u);
        else if (s.Stow > 0.01f) DrawThrowHand(b, f, r, u);
        const TeamLook& look = GunLift ? PlayLooks[1] : Looks[1];
        Vec grip = RifleAt(rifle, 0.0f, -0.115f, -0.118f);
        const float hk = 1.45f;
        Vec gripUp = Normalize(Add(uu, Mul(fk, -0.25f)));
        Vec rightHandWrist = Add(Add(Mad(grip, fk, -0.105f), Mul(gripUp, -0.03f)), Mul(rr, 0.04f));
        DrawHand(b, rightHandWrist, fk, Mul(rr, -1), gripUp, 0.92f, 0.75f, hk, 0.08f);
        Vec rightWrist = Add(Add(Mad(rightHandWrist, fk, -0.06f), Mul(uu, -0.05f)), Mul(rr, 0.02f));
        Glove(b, Segment(rightHandWrist, rightWrist, 0.06f, 0.068f, rr), MeshCylinder);
        Sleeve(b, rightWrist, Add(Add(Mad(rightWrist, fk, -0.3f), Mul(uu, -0.17f)), Mul(rr, 0.11f)), 0.1f, rr, look);
        Vec leftHandWrist = Add(Add(Mad(leftHand, fk, -0.02f), Mul(rr, -0.06f)), Mul(uu, -0.045f));
        if (fist)
        {
            DrawHand(b, Add(Mad(leftHand, fk, -0.06f), Mul(rr, -0.02f)), fk, Mul(rr, 1), uu, 1.0f, 0.8f, hk);
            if (grenadeInHand)
            {
                Vec g = Add(leftHand, Mul(uu, 0.04f));
                Dynamic(b, Place(g, V(0.065f, 0.075f, 0.065f)), 0.22f, 0.26f, 0.16f, MeshSphere);
                Finish(Dynamic(b, Orient(rr, uu, fk, Add(g, Mul(uu, 0.045f)), V(0.015f, 0.02f, 0.015f)), 0, 0, 0, MeshCylinder), FinishSteel);
                Finish(Dynamic(b, Orient(rr, uu, fk, Add(Add(g, Mul(uu, 0.03f)), Mul(rr, -0.02f)), V(0.008f, 0.06f, 0.012f)), 0, 0, 0), FinishSteel);
            }
        }
        else DrawHand(b, leftHandWrist, Normalize(Add(rr, Mul(fk, 0.35f))), uu, fk, 0.72f, 0.25f, hk);
        Vec leftWrist = Add(Add(Mad(leftHandWrist, fk, -0.07f), Mul(uu, -0.03f)), Mul(rr, -0.03f));
        Glove(b, Segment(leftHandWrist, leftWrist, 0.062f, 0.066f, rr), MeshCylinder);
        Finish(Dynamic(b, Segment(leftWrist, Mad(leftWrist, Normalize(Sub(leftWrist, leftHand)), 0.022f), 0.084f, 0.084f, rr), 0, 0, 0, MeshCylinder), FinishSteel);
        Sleeve(b, leftWrist, Add(Add(Mad(leftWrist, fk, -0.3f), Mul(uu, -0.19f)), Mul(rr, -0.25f)), 0.1f, rr, look);
        if (s.Flash > 0 && (!(b.Config.Flags & FlagInteractive) || z < 0.5f))
        {
            Vec muzzle = RifleAt(rifle, 0, 0.015f, 0.7f);
            float scale = (b.Config.Flags & FlagInteractive) ? 0.3f : 1.0f;
            float angle = b.Time * 37;
            Glow(Dynamic(b, Place(muzzle, Mul(V(0.1f, 0.1f, 0.1f), scale)), 1.0f, 0.75f, 0.3f, MeshSphere), 3.0f * scale);
            for (int k = 0; k < 2; k++)
            {
                Vec spoke = Normalize(Add(Mul(rr, Cos(angle + k * Pi * 0.5f)), Mul(uu, Sin(angle + k * Pi * 0.5f))));
                Glow(Dynamic(b, Orient(spoke, fk, Cross(spoke, fk), Mad(muzzle, fk, 0.04f), Mul(V(0.24f, 0.05f, 0.012f), scale)), 1.0f, 0.7f, 0.25f), 2.5f * scale);
            }
        }
    }

    void HudRect(Bench& b, float x0, float y0, float x1, float y1, float r, float g, float bl, float a);
    void FxQuad(FxVertex* out, Vec a, Vec bv, Vec c, Vec d, float r, float g, float bl, float alpha);

    #include "PlayHud.h"

    void HudDigit(Bench& b, float x, float y, float h, int digit, float r, float g, float bl, float a)
    {
        Label(b, D0 + digit, x, y + 1.38f*h, 1.76f*h, 0.74f*h*b.Height/b.Width, r,g,bl,a);
    }

    float HudNumber(Bench& b, float x, float y, float h, int value, int minDigits, float r, float g, float bl, float a)
    {
        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        int digits[8];
        int count = 0;
        if (value < 0) value = 0;
        do { digits[count++] = value % 10; value /= 10; } while (value > 0 && count < 8);
        while (count < minDigits && count < 8) digits[count++] = 0;
        float advance = h * 0.75f / aspect;
        for (int i = count - 1; i >= 0; i--) { HudDigit(b, x, y, h, digits[i], r, g, bl, a); x += advance; }
        return x;
    }

    void HitFeedback(Bench& b, float time, bool head)
    {
        bool big = (b.Config.Flags & FlagInteractive) != 0;
        float alpha = Clamp(time * 7,0,1);
        float age = Max(0, 0.28f - time);
        float spread = 0.019f + (big ? 0.04f : 0.025f) * ExpNeg(20 * age);
        float extent = spread + (big ? 0.042f : 0.029f);
        float xscale = static_cast<float>(b.Height) / b.Width;
        for (int side = 0; side < 4; ++side)
        {
            float sx = (side & 1 ? 1 : -1) * xscale, sy = side & 2 ? 1.0f : -1.0f;
            for (int pass = 0; pass < 2; ++pass)
            {
                if (b.HudCount + 6 > b.HudCapacity) return;
                float w = (pass ? 0.0035f : 0.006f) * (big ? 1.4f : 1);
                FxQuad(b.HudVertices + b.HudCount,
                    V((spread-w)*sx,(spread+w)*sy,0),V((extent-w)*sx,(extent+w)*sy,0),
                    V((extent+w)*sx,(extent-w)*sy,0),V((spread+w)*sx,(spread-w)*sy,0),
                    pass ? 1 : 0,pass ? (head ? 0.8f : 1) : 0,pass ? (head ? 0.15f : 1) : 0,pass ? alpha : alpha*0.64f);
                b.HudCount += 6;
            }
        }
    }

    float SmokeClear(const FpsState& s, Vec from, Vec to)
    {
        Vec ray = Sub(to, from);
        float length = Length(ray);
        if (length < 0.01f) return 1;
        Vec dir = Mul(ray, 1 / length);
        float clear = 1;
        for (int32_t i = 0; i < s.SmokeBallCount && clear > 0.02f; i++)
        {
            const float* ball = s.SmokeBalls[i];
            Vec c = V(ball[0], ball[1], ball[2]);
            float along = Clamp(Dot(Sub(c, from), dir), 0, length);
            Vec nearest = Mad(from, dir, along);
            float gap = Length(Sub(c, nearest)), radius = ball[3];
            if (gap >= radius) continue;
            float core = 1 - (gap / radius) * (gap / radius);
            clear *= 1 - Min(0.95f, ball[4] * core * 1.6f);
        }
        return clear;
    }

    void GatherSmoke(Bench& b)
    {
        FpsState& s = *b.Fps;
        s.SmokeBallCount = 0;
        for (int32_t i = 0; i < b.ParticleCapacity && s.SmokeBallCount < 768; i++)
        {
            const Particle& p = b.Particles[i];
            if (p.Life <= 0 || p.Kind != ParticleSmoke || p.Size <= 0.6f) continue;
            Vec pos = V(p.X, p.Y, p.Z);
            float distance = Length(Sub(b.Eye, pos));
            if (distance > 170) continue;
            float fade = Clamp(p.Life / p.MaxLife, 0, 1);
            float* ball = s.SmokeBalls[s.SmokeBallCount++];
            ball[0] = p.X; ball[1] = p.Y; ball[2] = p.Z;
            ball[3] = p.Size * 0.85f;
            ball[4] = fade * 0.75f * 0.78f * Clamp((distance - 2) / 10, 0.45f, 1);
        }
    }

    void SquadMarkers(Bench& b)
    {
        FpsState& s = *b.Fps;
        GatherSmoke(b);
        float aspect = static_cast<float>(b.Width) / b.Height;
        float focal = Cos(b.Fov * 0.5f) / Sin(b.Fov * 0.5f);
        for (int i = 0; i < s.Actors; i++)
        {
            const Actor& a = s.Bots[i];
            if (!a.Visible || a.Dead > 0) continue;
            bool enemy = a.Team == 0;
            Vec relative = Sub(ActorHead(a), b.Eye);
            float depth = -Dot(relative, b.CameraForward);
            if (depth < 1.5f || depth > (enemy ? 150 : 60)) continue;
            relative.Y += 0.45f;
            float x = Dot(relative, b.CameraRight) * focal / (depth * aspect);
            float y = Dot(relative, b.CameraUp) * focal / depth;
            if (Abs(x) > 0.98f || Abs(y) > 0.9f || b.HudCount + 18 > b.HudCapacity) continue;
            if (enemy && (b.Config.Flags & FlagInteractive)) continue;
            if (enemy)
            {
                float seen = Clamp((SmokeClear(s, b.Eye, ActorHead(a)) - 0.3f) / 0.45f, 0, 1);
                if (seen <= 0.01f) continue;
                float r = Clamp(0.03f - depth * 0.00012f, 0.016f, 0.028f);
                float flash = a.Cooldown > 0 && a.Aim > 0.9f && a.Burst > 0 ? 0.3f + 0.7f * Abs(Sin(b.Time * 18)) : 1.0f;
                for (int pass = 0; pass < 2; pass++)
                {
                    float d = pass ? r : r + 0.005f;
                    float shade = pass ? 1.0f : 0.05f;
                    FxQuad(b.HudVertices + b.HudCount, V(x - d / aspect, y, 0), V(x, y - d * 1.2f, 0), V(x + d / aspect, y, 0), V(x, y + d * 1.2f, 0),
                        shade, shade * 0.2f * flash, shade * 0.12f, 0.95f * seen);
                    b.HudCount += 6;
                }
                HudRect(b, x - 0.0018f, y - r * 1.2f - 0.025f, x + 0.0018f, y - r * 1.2f - 0.004f, 1, 0.25f, 0.15f, 0.8f * seen);
                continue;
            }
            float r = Clamp(0.02f - depth * 0.0002f, 0.01f, 0.016f);
            for (int pass = 0; pass < 2; pass++)
            {
                float d = pass ? r : r + 0.004f;
                float shade = pass ? 1.0f : 0.04f;
                FxQuad(b.HudVertices + b.HudCount, V(x - d / aspect, y, 0), V(x, y - d, 0), V(x + d / aspect, y, 0), V(x, y + d * 0.75f, 0),
                    shade * 0.27f, shade * 0.88f, shade, 0.9f);
                b.HudCount += 6;
            }
        }
    }

    void DrawMap(Bench& b, float mx, float my, float ms, float cx, float cz, float half, bool world)
    {
        const FpsState& s = *b.Fps;
        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        float mw = ms / aspect, k = Sqrt(ms / 0.38f);
        auto at = [&](Vec p, float& x, float& y)
        {
            float u = (p.X - cx) / (2 * half) + 0.5f, v = (p.Z - cz) / (2 * half) + 0.5f;
            x = mx + u * mw;
            y = my + v * ms;
            return u >= 0 && u <= 1 && v >= 0 && v <= 1;
        };
        auto dot = [&](Vec p, float size, float r, float g, float bl, float a)
        {
            float x, y;
            if (at(p, x, y)) HudRect(b, x - size * k / aspect, y - size * k, x + size * k / aspect, y + size * k, r, g, bl, a);
        };
        auto box = [&](const Box& c, float r, float g, float bl, float a)
        {
            float x1 = Clamp((c.Min.X - cx) / (2 * half) + 0.5f, 0, 1), x2 = Clamp((c.Max.X - cx) / (2 * half) + 0.5f, 0, 1);
            float y1 = Clamp((c.Min.Z - cz) / (2 * half) + 0.5f, 0, 1), y2 = Clamp((c.Max.Z - cz) / (2 * half) + 0.5f, 0, 1);
            if (x2 <= x1 || y2 <= y1 || (x2 - x1 < 0.008f && y2 - y1 < 0.008f) ||
                x2 - x1 > 0.45f || y2 - y1 > 0.45f) return;
            float minimum = world ? 0.002f : 0.009f;
            x2 = Min(1, Max(x2, x1 + minimum));
            y2 = Min(1, Max(y2, y1 + minimum));
            HudRect(b, mx + x1 * mw, my + y1 * ms, mx + x2 * mw, my + y2 * ms, r, g, bl, a);
        };
        HudRect(b, mx, my, mx + mw, my + ms, 0.026f, 0.06f, 0.08f, 0.86f);
        if (world)
        {
            auto region = [&](float x, float z, float halfX, float halfZ) {
                box({ V(x - halfX, 0, z - halfZ), V(x + halfX, 1, z + halfZ) }, 0.10f, 0.31f, 0.34f, 0.76f);
            };
            region(0, -372, 36, 110);
            region(-115, -475, 76, 72);
            region(0, -354, 95, 32);
            region(15, -150, 38, 28);
            region(-174, -113, 74, 55);
            region(-56, -66, 32, 28);
            region(0, 34, 52, 26);
            region(0, 126, 88, 66);
            region(-190, 290, 165, 98);
            region(0, 250, 44, 54);
            region(0, 376, 64, 52);
            for (int z = -560; z < 372; z += 5)
                dot(V(RoadX(z), 0, z), 0.0025f, 0.36f, 0.57f, 0.61f, 0.8f);
            for (int x = -120; x < -10; x += 5)
                dot(V(x, 0, -113), 0.0025f, 0.36f, 0.57f, 0.61f, 0.8f);
            for (int x = -2; x < 80; x += 5)
                dot(V(x, 0, 278), 0.0025f, 0.36f, 0.57f, 0.61f, 0.8f);
        }
        {
            for (int cell = 1; cell < 5; ++cell)
            {
                float col = mx + mw * cell * 0.2f, row = my + ms * cell * 0.2f;
                HudRect(b, col, my, col + 0.0014f, my + ms, 0.50f, 0.71f, 0.79f, 0.3f);
                HudRect(b, mx, row, mx + mw, row + 0.002f, 0.50f, 0.71f, 0.79f, 0.3f);
            }
            for (int i = 0; i < s.OuterCount; ++i)
            {
                const Box& item = s.Outer[i];
                if (item.Max.Y - item.Min.Y < 2.5f || (!world && (item.Min.Y > s.Eye.Y || item.Max.Y < s.Eye.Y))) continue;
                box(item, 0.45f, 0.55f, 0.58f, world ? 0.24f : 0.56f);
            }
        }
        HudRect(b, mx, my + ms - 0.004f, mx + mw, my + ms, 0.35f, 0.86f, 1, 0.85f);
        for (int i = 0; i < s.Actors; i++)
        {
            const Actor& a = s.Bots[i];
            if (a.Dead > 0 || (a.Team == 0 && !a.Visible)) continue;
            if (a.Team == 2 && (DistanceXZ(a.P, s.Eye) > 34 || Abs(a.P.Y - s.Eye.Y) > 5 || !ClearSegment(s, s.Eye, ActorChest(a)))) continue;
            dot(a.P, world ? 0.004f : 0.007f, a.Team == 1 ? 0.3f : 1.0f, a.Team == 0 ? 0.25f : 0.55f, a.Team == 1 ? 1.0f : 0.2f, 0.95f);
        }
        for (int i = 0; i < MaxGrenades; i++)
            if (s.Grenades[i].Active) dot(s.Grenades[i].P, 0.005f, 1, 0.85f, 0.2f, 0.95f);
        for (int i = 0; i < s.TankCount; i++) dot(s.Tanks[i].P, 0.011f, s.Tanks[i].Team ? 0.5f : 1.0f, s.Tanks[i].Team ? 0.75f : 0.45f, s.Tanks[i].Team ? 1.0f : 0.35f, 0.9f);
        if (b.Config.Flags & FlagInteractive)
            for (int i = 0; i < EvidenceCount; ++i)
                if (EvidenceNearby(s, b.Player.Feet, i))
                {
                    dot(Evidence[i].At, 0.013f, 0.07f, 0.04f, 0.14f, 1);
                    dot(Evidence[i].At, 0.009f, 0.85f, 0.3f, 1, 1);
                }
        Vec goal;
        if ((b.Config.Flags & FlagInteractive) && StepTarget(b, goal))
        {
            dot(goal, 0.0135f, 0.99f, 0.7f, 0.08f, 1);
            dot(goal, 0.007f, 0.15f, 0.11f, 0.03f, 1);
        }
        dot(s.Eye, 0.009f, 1, 1, 1, 1);
        Vec heading = Normalize(V(s.Forward.X, 0, s.Forward.Z));
        for (int n = 1; n <= 3; n++) dot(Mad(s.Eye, heading, n * 0.012f * k * 2 * half / ms), 0.0035f, 1, 1, 1, 0.9f);
    }

    void PaviseLogo(Bench& b, float cx, float cy, float size)
    {
        float xs = size * b.Height / static_cast<float>(b.Width) / 100, ys = size / 100;
        auto at = [&](float x, float y) { return V(cx + (x - 50) * xs, cy - (y - 50) * ys, 0); };
        auto squircle = [&](float inset, float r, float g, float bl)
        {
            const float corner[4][3] = { { 27.5f, 27.5f, 180 }, { 72.5f, 27.5f, 270 }, { 72.5f, 72.5f, 0 }, { 27.5f, 72.5f, 90 } };
            Vec ring[36];
            int n = 0;
            for (int k = 0; k < 4; k++)
                for (int j = 0; j <= 8; j++)
                {
                    float a = (corner[k][2] + j * 11.25f) * Pi / 180, radius = 25 - inset;
                    ring[n++] = at(corner[k][0] + Cos(a) * radius, corner[k][1] + Sin(a) * radius);
                }
            Vec mid = at(50, 50);
            for (int k = 0; k < n && b.HudCount + 6 <= b.HudCapacity; k++)
            {
                FxQuad(b.HudVertices + b.HudCount, mid, ring[k], ring[(k + 1) % n], ring[(k + 1) % n], r, g, bl, 1);
                b.HudCount += 6;
            }
        };
        squircle(0, 0.62f, 0.5f, 0.24f);
        squircle(1.8f, 0.085f, 0.095f, 0.115f);
        const float bolt[6][2] = { { 58, 26 }, { 38, 54 }, { 50, 54 }, { 43, 76 }, { 65, 44 }, { 53, 44 } };
        Vec p[6];
        for (int k = 0; k < 6; k++) p[k] = at(50 + (bolt[k][0] - 50) * 1.36f, 50 + (bolt[k][1] - 50) * 1.36f);
        const int tris[4][3] = { { 0, 1, 2 }, { 0, 2, 5 }, { 2, 3, 4 }, { 2, 4, 5 } };
        for (int k = 0; k < 4 && b.HudCount + 6 <= b.HudCapacity; k++)
        {
            FxQuad(b.HudVertices + b.HudCount, p[tris[k][0]], p[tris[k][1]], p[tris[k][2]], p[tris[k][2]], 0.95f, 0.76f, 0.3f, 1);
            b.HudCount += 6;
        }
    }

    void DrawLoading(Bench& b, float progress)
    {
        HudRect(b, -1, -1, 1, 1, 0.012f, 0.022f, 0.032f, 1);
        HudRect(b, -1, -0.24f, 1, 0.6f, 0.025f, 0.055f, 0.08f, 1);
        HudRect(b, -1, 0.6f, 1, 0.606f, 0.35f, 0.85f, 1, 0.5f);
        HudRect(b, -1, -0.246f, 1, -0.24f, 0.35f, 0.85f, 1, 0.5f);
        PaviseLogo(b, 0, 0.5f, 0.15f);
        Label(b, PaviseWord, 0, 0.415f, 0.065f, 0.4f, 0.95f, 0.78f, 0.32f, 1, true);
        Label(b, GameName, 0, 0.3f, 0.17f, 1.4f, 0.95f, 0.98f, 1, 1, true);
        float w = 0.55f, y = -0.1f;
        Label(b, Deploying, -w, y + 0.1f, 0.075f, 0.9f, 1, 0.82f, 0.4f, 1);
        HudRect(b, -w, y - 0.012f, w, y + 0.012f, 0.12f, 0.16f, 0.2f, 1);
        HudRect(b, -w, y - 0.012f, -w + 2 * w * Clamp(progress, 0, 1), y + 0.012f, 0.35f, 0.85f, 1, 1);
        HudRect(b, -w, y - 0.03f, w, y - 0.026f, 0.35f, 0.85f, 1, 0.25f);
        if (!b.Front.Enabled) Label(b, MenuHint, 0, -0.86f, 0.06f, 0.4f, 0.75f, 0.82f, 0.88f, 1, true);
    }

    void BuildLoadingFrame(Bench& b, float progress, FramePacket& p)
    {
        b.HudVertices = p.HudVertices;
        b.HudCount = 0;
        DrawLoading(b, progress);
        p.HudCount = b.HudCount;
        p.DynamicCount = p.ViewModelStart = p.FxAdditive = p.FxAlpha = 0;
        p.Loading = true;
    }

    void DrawMenu(Bench& b)
    {
        HudRect(b, -0.62f, -0.2f, 0.62f, 0.62f, 0.012f, 0.03f, 0.045f, 0.9f);
        HudRect(b, -0.62f, 0.61f, 0.62f, 0.62f, 0.35f, 0.85f, 1, 1);
        bool full = b.Front.Enabled;
        Label(b, full && b.Front.Screen == FrontHelp ? MenuHelp : MenuTitle, 0, 0.58f, 0.075f, 1.0f, 1, 0.85f, 0.4f, 1, true);
        const int rows[6] = { MenuMove, MenuFight, MenuSkill, full ? MenuOtherFull : MenuOther, MenuPad, MenuPad2 };
        for (int k = 0; k < 6; k++) Label(b, rows[k], -0.58f, 0.37f - k * 0.095f, 0.055f, 1.16f, 0.9f, 0.95f, 1, 1);
    }

    void CampaignClock(Bench& b, float x, float y)
    {
        int seconds = static_cast<int>(b.Fps->CampaignSeconds);
        Label(b, MissionTime, x, y, 0.059f, 0.255f, 0.74f, 0.89f, 0.96f, 1);
        float px = HudNumber(b, x + 0.28f, y - 0.049f, 0.04f, seconds / 60, 2, 1, 0.89f, 0.61f, 1);
        HudRect(b, px + 0.003f, y - 0.021f, px + 0.008f, y - 0.014f, 1, 0.89f, 0.61f, 1);
        HudRect(b, px + 0.003f, y - 0.043f, px + 0.008f, y - 0.036f, 1, 0.89f, 0.61f, 1);
        HudNumber(b, px + 0.016f, y - 0.049f, 0.04f, seconds % 60, 2, 1, 0.89f, 0.61f, 1);
    }

    void DrawResults(Bench& b)
    {
        const FpsState& s = *b.Fps;
        const PlayerControl& p = b.Player;
        HudRect(b, -1, -1, 1, 1, 0, 0.01f, 0.02f, 0.62f);
        HudRect(b, -0.44f, -0.56f, 0.44f, 0.58f, 0.012f, 0.03f, 0.045f, 0.92f);
        bool won = s.Ending != 0;
        int title = won ? Victory : TimeUp;
        float tr = won ? 0.4f : 0.85f, tg = won ? 0.9f : 0.85f, tb = won ? 1.0f : 0.85f;
        HudRect(b, -0.44f, 0.565f, 0.44f, 0.58f, tr, tg, tb, 1);
        Label(b, title, 0, 0.5f, 0.15f, 0.8f, tr, tg, tb, 1, true);
        if (won) Label(b, StoryDone, 0, 0.33f, 0.06f, 0.8f, 0.75f, 0.82f, 0.88f, 1, true);
        int completed = won ? StepCount : s.Mission;
        float px = HudNumber(b, -0.12f, 0.16f, 0.08f, completed, 1, 1, 0.85f, 0.4f, 1);
        px = Label(b, Slash, px + 0.01f, 0.25f, 0.09f, 0.04f, 0.7f, 0.75f, 0.8f, 1);
        HudNumber(b, px + 0.01f, 0.16f, 0.08f, StepCount, 1, 0.8f, 0.85f, 0.9f, 1);
        HudRect(b, -0.38f, 0.08f, 0.38f, 0.083f, 0.4f, 0.5f, 0.56f, 0.5f);
        const int rows[6] = { ResultKills, ResultDeaths, ResultStreak, ObjectivesDone, ResultFps, ResultLatency };
        for (int i = 0; i < 6; i++)
        {
            float y = 0.03f - i * 0.095f;
            Label(b, rows[i], -0.36f, y, 0.06f, 0.42f, 0.8f, 0.87f, 0.92f, 1);
            float value = i == 0 ? static_cast<float>(b.Outcome->Kills) : i == 1 ? static_cast<float>(b.Outcome->Deaths)
                : i == 2 ? static_cast<float>(p.BestStreak) : i == 3 ? static_cast<float>(completed) : i == 4 ? p.ResultFps : p.ResultLatency;
            if (value < 0) { Label(b, Dash, 0.15f, y, 0.06f, 0.06f, 0.7f, 0.75f, 0.8f, 1); continue; }
            float x = HudNumber(b, 0.15f, y - 0.05f, 0.042f, static_cast<int>(value), 1, 1, 1, 1, 1);
            if (i == 5)
            {
                x = Label(b, Point, x, y, 0.06f, 0.02f, 1, 1, 1, 1);
                HudNumber(b, x, y - 0.05f, 0.042f, static_cast<int>(value * 10) % 10, 1, 1, 1, 1, 1);
            }
        }
    }

    void DrawDeath(Bench& b)
    {
        const PlayerControl& p = b.Player;
        HudRect(b, -1, -1, 1, 1, 0.12f, 0.0f, 0.0f, 0.35f);
        HudRect(b, -0.32f, 0.12f, 0.32f, 0.36f, 0.02f, 0.03f, 0.045f, 0.88f);
        if (b.Front.Enabled) Label(b, MatchRule, 0, 0.08f, 0.055f, 0.8f, 1, 0.87f, 0.56f, 1, true);
        Label(b, KilledByLabel, 0, 0.345f, 0.055f, 0.5f, 0.75f, 0.8f, 0.85f, 1, true);
        int32_t who = p.KilledBy >= 0 ? RedSoldier : p.KilledBy == DeathSelf ? SelfDeath : p.KilledBy == DeathTank ? TankDeath : BlastDeath;
        bool enemy = p.KilledBy >= 0 || p.KilledBy == DeathTank;
        float x = Label(b, who, -0.25f, 0.27f, 0.085f, 0.4f, enemy ? 1.0f : 1.0f, enemy ? 0.4f : 0.8f, enemy ? 0.3f : 0.4f, 1);
        if (p.KilledBy >= 0) x = HudNumber(b, x + 0.02f, 0.198f, 0.05f, p.KilledBy + 1, 2, 1, 0.55f, 0.45f, 1);
        float d = HudNumber(b, Max(x + 0.04f, 0.12f), 0.198f, 0.05f, static_cast<int>(p.KilledDistance + 0.5f), 1, 0.9f, 0.92f, 0.95f, 1);
        Label(b, Meters, d, 0.27f, 0.07f, 0.04f, 0.9f, 0.92f, 0.95f, 1);
        HudRect(b, -0.3f, 0.14f, -0.3f + 0.6f * Clamp(1 - p.Respawn / RespawnSeconds, 0, 1), 0.15f, 1, 0.45f, 0.3f, 1);
        int32_t seconds = static_cast<int32_t>(p.Respawn);
        if (seconds < p.Respawn) seconds++;
        HudNumber(b, 0.255f, 0.278f, 0.048f, seconds, 1, 1, 0.85f, 0.4f, 1);
    }

    void DrawScope(Bench& b)
    {
        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        bool compact = b.Fps->Weapon == WeaponScar;
        float radius = compact ? 0.92f : 0.86f;
        const int rows = 96;
        for (int k = 0; k < rows; k++)
        {
            float y0 = -1 + 2.0f * k / rows, y1 = -1 + 2.0f * (k + 1) / rows, y = (y0 + y1) * 0.5f;
            float half = Abs(y) < radius ? Sqrt(radius * radius - y * y) / aspect : 0;
            HudRect(b, -1, y0, -half, y1, 0, 0, 0, 1);
            HudRect(b, half, y0, 1, y1, 0, 0, 0, 1);
            if (half > 0)
                for (int ring = 0; ring < 3; ring++)
                {
                    float inner = half * (0.93f - ring * 0.03f);
                    float a = 0.35f - ring * 0.1f;
                    HudRect(b, -half, y0, -inner, y1, 0, 0, 0, a);
                    HudRect(b, inner, y0, half, y1, 0, 0, 0, a);
                }
        }
        float u = 1.0f / aspect;
        if (b.Fps->Weapon == WeaponEm)
        {
            HudRect(b, -radius * u, -0.0018f, -0.055f * u, 0.0018f, 0.1f, 0.9f, 1.0f, 0.85f);
            HudRect(b, 0.055f * u, -0.0018f, radius * u, 0.0018f, 0.1f, 0.9f, 1.0f, 0.85f);
            HudRect(b, -0.0018f * u, -radius, 0.0018f * u, -0.055f, 0.1f, 0.9f, 1.0f, 0.85f);
            HudRect(b, -0.0018f * u, 0.055f, 0.0018f * u, 0.36f, 0.1f, 0.9f, 1.0f, 0.85f);
            for (int side = -1; side <= 1; side += 2)
            {
                HudRect(b, side * 0.048f * u - 0.003f * u, -0.038f, side * 0.048f * u + 0.003f * u, 0.038f, 0.15f, 0.95f, 1.0f, 0.95f);
                for (int t = 1; t <= 4; ++t)
                {
                    float d = 0.08f + t * 0.055f;
                    HudRect(b, side * d * u - 0.003f * u, -0.012f, side * d * u + 0.003f * u, 0.012f, 0.12f, 0.86f, 1.0f, 0.8f);
                }
            }
            HudRect(b, -0.0045f * u, -0.0045f, 0.0045f * u, 0.0045f, 0.35f, 1.0f, 1.0f, 1.0f);
            return;
        }
        if (compact)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 0.26f * u;
                HudRect(b, x - 0.16f * u, -0.003f, x + 0.16f * u, 0.003f, 0.02f, 0.02f, 0.02f, 0.9f);
                for (int i = 0; i < 9; i++)
                {
                    float d = i * 0.004f;
                    HudRect(b, (side * d - 0.004f) * u, -d - 0.008f, (side * d + 0.004f) * u, -d, 1, 0.42f, 0.08f, 1);
                }
            }
            HudRect(b, -0.002f * u, -0.32f, 0.002f * u, -0.07f, 0.03f, 0.03f, 0.03f, 0.9f);
            return;
        }
        HudRect(b, -radius * u, -0.0015f, -0.012f * u, 0.0015f, 0, 0, 0, 0.9f);
        HudRect(b, 0.012f * u, -0.0015f, radius * u, 0.0015f, 0, 0, 0, 0.9f);
        HudRect(b, -0.0015f * u, -radius, 0.0015f * u, -0.012f, 0, 0, 0, 0.9f);
        HudRect(b, -0.0015f * u, 0.012f, 0.0015f * u, 0.35f, 0, 0, 0, 0.9f);
        HudRect(b, -0.004f * u, -radius, 0.004f * u, -0.3f, 0, 0, 0, 0.9f);
        HudRect(b, -radius * u, -0.004f, -0.3f * u, 0.004f, 0, 0, 0, 0.9f);
        HudRect(b, 0.3f * u, -0.004f, radius * u, 0.004f, 0, 0, 0, 0.9f);
        for (int k = 1; k <= 4; k++)
        {
            float d = k * 0.055f;
            HudRect(b, -0.004f * u, -d - 0.004f, 0.004f * u, -d + 0.004f, 0, 0, 0, 0.9f);
            HudRect(b, d * u - 0.004f * u, -0.004f, d * u + 0.004f * u, 0.004f, 0, 0, 0, 0.9f);
            HudRect(b, -d * u - 0.004f * u, -0.004f, -d * u + 0.004f * u, 0.004f, 0, 0, 0, 0.9f);
        }
        HudRect(b, -0.002f * u, -0.002f, 0.002f * u, 0.002f, 1, 0.15f, 0.1f, 1);
    }

    void DrawWeaponSlots(Bench& b)
    {
        const FpsState& s = *b.Fps;
        int32_t mask = s.WeaponMask ? s.WeaponMask : 0x03;
        HudRect(b, 0.52f, -0.816f, 0.965f, -0.742f, 0.01f, 0.03f, 0.045f, 0.78f);
        Label(b, WeaponRifleName + s.Weapon, 0.532f, -0.742f, 0.064f, 0.245f, 0.92f, 0.96f, 1, 1);
        for (int k = 0; k < WeaponCount; k++)
        {
            float x = 0.785f + k * 0.035f;
            bool on = k == s.Weapon;
            bool unlocked = (mask & (1 << k)) != 0;
            if (!unlocked)
            {
                HudRect(b, x, -0.79f, x + 0.029f, -0.75f, 0.03f, 0.04f, 0.05f, 0.35f);
                continue;
            }
            HudRect(b, x, -0.79f, x + 0.029f, -0.75f, on ? 0.3f : 0.05f, on ? 0.85f : 0.09f, on ? 1.0f : 0.12f, on ? 0.92f : 0.72f);
            HudDigit(b, x + 0.0055f, -0.785f, 0.024f, k + 1, on ? 0.02f : 0.75f, on ? 0.05f : 0.8f, on ? 0.08f : 0.85f, 1);
        }
        if (s.WeaponPopup > 0)
        {
            float a = Clamp(s.WeaponPopup * 1.5f, 0.0f, 1.0f);
            HudRect(b, -0.34f, -0.55f, 0.34f, -0.45f, 0.01f, 0.05f, 0.07f, 0.9f * a);
            HudRect(b, -0.34f, -0.454f, 0.34f, -0.45f, 0.3f, 0.92f, 1.0f, a);
            Label(b, GotWeapon, -0.31f, -0.462f, 0.068f, 0.28f, 0.45f, 0.96f, 1.0f, a);
            Label(b, s.UnlockedWeapon < 0 ? ThermiteTag : WeaponRifleName + ClampI(s.UnlockedWeapon, 0, WeaponCount - 1), 0.02f, -0.462f, 0.068f, 0.29f, 1.0f, 0.92f, 0.55f, a);
        }
    }

    void DrawSkills(Bench& b)
    {
        const PlayerControl& p = b.Player;
        const float u = static_cast<float>(b.Height) / b.Width;
        const float charges[] = { p.Heals, p.Bombs, p.Jet };
        const int capacities[] = { static_cast<int>(SkillCharges), static_cast<int>(SkillCharges), static_cast<int>(JetCharges) };
        for (int slot = 0; slot < 3; ++slot)
        {
            int capacity = capacities[slot];
            int whole = static_cast<int>(charges[slot]);
            float fill = whole >= capacity ? 1 : charges[slot] - whole;
            bool ready = whole > 0;
            float glow = ready ? 1.0f : 0.45f;
            float x0 = 0.413f + slot * 0.183f, x1 = x0 + 0.172f, y0 = -0.73f, y1 = -0.59f;
            HudRect(b, x0, y0, x1, y1, 0.01f, 0.03f, 0.045f, 0.78f);
            HudRect(b, x0, y0, x0 + 0.004f, y1, ready ? 0.3f : 0.5f, ready ? 0.85f : 0.5f, ready ? 1.0f : 0.5f, 1);
            float cx = x0 + 0.037f, cy = (y0 + y1) * 0.5f + 0.006f;
            if (slot == 0)
            {
                HudRect(b, cx - 0.009f * u, cy - 0.03f, cx + 0.009f * u, cy + 0.024f, 0.25f * glow, 0.75f * glow, 0.35f * glow, 1);
                HudRect(b, cx - 0.007f * u, cy + 0.024f, cx + 0.007f * u, cy + 0.04f, 1.0f * glow, 0.55f * glow, 0.12f * glow, 1);
                HudRect(b, cx - 0.002f * u, cy - 0.046f, cx + 0.002f * u, cy - 0.03f, 0.8f * glow, 0.8f * glow, 0.82f * glow, 1);
            }
            else if (slot == 1)
            {
                for (int row = -3; row <= 3; ++row)
                {
                    float w = Sqrt(1 - row * row / 12.0f) * 0.043f * u;
                    HudRect(b, cx - w, cy + row * 0.0075f - 0.0038f, cx + w, cy + row * 0.0075f + 0.0038f, 0.32f * glow, 0.36f * glow, 0.4f * glow, 1);
                }
                HudRect(b, cx - 0.043f * u, cy - 0.006f, cx + 0.043f * u, cy + 0.006f, 0.25f * glow, 0.7f * glow, glow, 1);
                HudRect(b, cx - 0.008f * u, cy + 0.024f, cx + 0.008f * u, cy + 0.036f, glow, 0.15f, 0.1f, 1);
            }
            else
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    float nx = cx + side * 0.018f * u;
                    HudRect(b, nx - 0.011f * u, cy - 0.012f, nx + 0.011f * u, cy + 0.036f, 0.55f * glow, 0.6f * glow, 0.65f * glow, 1);
                    HudRect(b, nx - 0.008f * u, cy - 0.034f, nx + 0.008f * u, cy - 0.012f, glow, 0.55f * glow, 0.15f * glow, 1);
                    HudRect(b, nx - 0.004f * u, cy - 0.048f, nx + 0.004f * u, cy - 0.034f, glow, 0.85f * glow, 0.4f * glow, 1);
                }
            }
            if (slot == 0)
            {
                LineLabel(b, OKeyH, x1 - 0.03f, y1 - 0.002f, 0.052f, 0.03f, 1, 0.86f, 0.4f, 1);
                LineLabel(b, OHealName, x0 + 0.071f, cy + 0.01f, 0.052f, 0.09f, 0.88f, 0.94f, 1, 1);
            }
            else
            {
                Label(b, slot == 1 ? KeyG : KeyV, x1 - 0.03f, y1 - 0.002f, 0.052f, 0.03f, 1, 0.86f, 0.4f, 1);
                int skillCap = slot == 1 ? (b.Fps->ThermiteUnlocked ? ThermiteTag : SkillBomb) : SkillJet;
                Label(b, skillCap, x0 + 0.071f, cy + 0.01f, 0.052f, 0.09f, slot == 1 && b.Fps->ThermiteUnlocked ? 1.0f : 0.88f, slot == 1 && b.Fps->ThermiteUnlocked ? 0.74f : 0.94f, slot == 1 && b.Fps->ThermiteUnlocked ? 0.32f : 1.0f, 1);
            }
            for (int k = 0; k < capacity; ++k)
            {
                float px = x1 - 0.033f - (capacity - k) * 0.015f;
                bool full = k < whole;
                HudRect(b, px, y1 - 0.042f, px + 0.011f, y1 - 0.022f, full ? 0.35f : 0.2f, full ? 0.9f : 0.22f, full ? 1.0f : 0.25f, 1);
            }
            HudRect(b, x0 + 0.012f, y0 + 0.012f, x1 - 0.012f, y0 + 0.02f, 0.2f, 0.22f, 0.25f, 0.9f);
            HudRect(b, x0 + 0.012f, y0 + 0.012f, x0 + 0.012f + (x1 - x0 - 0.024f) * fill, y0 + 0.02f,
                ready ? 0.3f : 0.9f, ready ? 0.85f : 0.55f, ready ? 1.0f : 0.25f, 1);
        }
    }

    void HudSlant(Bench& b, float x0, float y0, float x1, float y1, float skew, float r, float g, float bl, float a)
    {
        if (b.HudCount + 6 > b.HudCapacity) return;
        FxQuad(b.HudVertices + b.HudCount, V(x0, y0, 0), V(x1, y0, 0), V(x1 + skew, y1, 0), V(x0 + skew, y1, 0), r, g, bl, a);
        b.HudCount += 6;
    }

    void DrawHealthPanel(Bench& b)
    {
        const FpsState& s = *b.Fps;
        float hp = Clamp(s.PlayerHp / 100.0f, 0, 1);
        float pulse = hp < 0.3f ? 0.55f + 0.45f * Abs(Sin(b.Time * 6)) : 1.0f;
        HudSlant(b, -0.965f, -0.955f, -0.515f, -0.83f, 0.02f, 0.015f, 0.03f, 0.045f, 0.62f);
        HudRect(b, -0.945f, -0.83f, -0.7f, -0.825f, 0.35f, 0.85f, 1, 0.9f);
        float cr = hp < 0.3f ? 1.0f : 0.92f, cg = hp < 0.3f ? 0.3f : 0.95f, cb = hp < 0.3f ? 0.25f : 0.95f;
        HudRect(b, -0.948f, -0.901f, -0.916f, -0.887f, cr, cg, cb, pulse);
        HudRect(b, -0.939f, -0.917f, -0.925f, -0.871f, cr, cg, cb, pulse);
        HudNumber(b, -0.905f, -0.935f, 0.075f, static_cast<int>(s.PlayerHp + 0.5f), 1, 1, 1, 1, 0.97f);
        float r = hp > 0.6f ? 0.4f : hp > 0.3f ? 1.0f : 1.0f, g = hp > 0.6f ? 0.95f : hp > 0.3f ? 0.8f : 0.3f, bl = hp > 0.6f ? 0.6f : hp > 0.3f ? 0.3f : 0.25f;
        for (int k = 0; k < 10; k++)
        {
            float x0 = -0.79f + k * 0.0265f, fill = Clamp(hp * 10 - k, 0, 1);
            HudRect(b, x0, -0.905f, x0 + 0.024f, -0.875f, 0.12f, 0.14f, 0.16f, 0.85f);
            if (fill > 0) HudRect(b, x0, -0.905f, x0 + 0.024f * fill, -0.875f, r, g, bl, 0.95f * pulse);
        }
        if (b.Player.Hurt <= 0 && hp < 1)
        {
            float sweep = b.Time * 0.6f - static_cast<float>(static_cast<int>(b.Time * 0.6f));
            float x = -0.79f + 0.265f * hp * sweep;
            HudRect(b, x, -0.905f, x + 0.012f, -0.875f, 1, 1, 1, 0.45f);
        }
    }

    void DrawAmmo(Bench& b)
    {
        const FpsState& s = *b.Fps;
        if (b.Config.Flags & FlagInteractive)
        {
            int32_t mag = Weapons[s.Weapon].Mag;
            bool short_ = s.Ammo <= Max(2, mag / 4);
            float pulse = short_ ? 0.55f + 0.45f * Abs(Sin(b.Time * 7)) : 1.0f;
            HudSlant(b, 0.535f, -0.955f, 0.965f, -0.83f, -0.02f, 0.015f, 0.03f, 0.045f, 0.62f);
            HudRect(b, 0.72f, -0.83f, 0.945f, -0.825f, 0.35f, 0.85f, 1, 0.9f);
            float x = HudNumber(b, 0.555f, -0.94f, 0.1f, s.Ammo, 2, 1, short_ ? 0.35f : 1, short_ ? 0.3f : 1, pulse);
            HudRect(b, x + 0.01f, -0.935f, x + 0.014f, -0.86f, 0.7f, 0.75f, 0.8f, 0.8f);
            HudNumber(b, x + 0.024f, -0.935f, 0.05f, s.Reserve, 1, 0.72f, 0.78f, 0.84f, 0.9f);
            float step = Min(0.03f, 0.19f / mag), width = step * 0.62f;
            for (int i = 0; i < mag; i++)
            {
                float bx = 0.94f - (i + 1) * step;
                bool loaded = i < s.Ammo;
                HudRect(b, bx, -0.935f, bx + width, -0.885f, loaded ? 1.0f : 0.25f, loaded ? 0.86f : 0.27f, loaded ? 0.5f : 0.3f, loaded ? 0.95f : 0.6f);
                if (loaded) HudRect(b, bx, -0.885f, bx + width, -0.875f, 0.85f, 0.6f, 0.3f, 0.95f);
            }
            return;
        }
        HudRect(b, 0.55f, -0.94f, 0.95f, -0.8f, 0, 0, 0, 0.45f);
        bool low = s.Ammo <= 8;
        float x = HudNumber(b, 0.57f, -0.92f, 0.09f, s.Ammo, 2, 1, low ? 0.35f : 1, low ? 0.3f : 1, 0.95f);
        HudRect(b, x + 0.008f, -0.92f, x + 0.008f + 0.004f, -0.85f, 0.8f, 0.8f, 0.8f, 0.8f);
        HudNumber(b, x + 0.025f, -0.92f, 0.05f, s.Reserve, 1, 0.75f, 0.75f, 0.75f, 0.85f);
        int32_t magSize = Weapons[(b.Config.Flags & FlagInteractive) ? s.Weapon : WeaponRifle].Mag;
        for (int i = 0; i < magSize; i++)
        {
            float bx = 0.57f + i * 0.0122f * 30 / magSize;
            bool loaded = i < s.Ammo;
            HudRect(b, bx, -0.815f, bx + 0.007f, -0.805f, loaded ? 1.0f : 0.3f, loaded ? 0.85f : 0.3f, loaded ? 0.4f : 0.3f, 0.9f);
        }
    }

    const float DangerRange = 9.0f;
    void DrawDangerNear(Bench& b)
    {
        FpsState& s = *b.Fps;
        const Grenade* nearest = nullptr;
        float best = DangerRange;
        for (int k = 0; k < MaxGrenades; k++)
        {
            const Grenade& g = s.Grenades[k];
            if (!g.Active) continue;
            bool mine = g.Sticky || g.Owner == -1;
            if (mine && (g.Sticky ? !g.Stuck : Length(g.V) > 3)) continue;
            float d = Length(Sub(g.P, s.Eye));
            if (d < best) { best = d; nearest = &g; }
        }
        if (!nearest) return;
        float urgency = Max(1 - best / DangerRange, 1 - Clamp(nearest->Fuse / 2.0f, 0, 1));
        if (nearest->Team == 0)
        {
            HudRect(b, -0.3f, 0.287f, 0.3f, 0.299f, 0.12f, 0.05f, 0.02f, 0.9f);
            HudRect(b, -0.3f, 0.287f, -0.3f + 0.6f * Clamp(nearest->Fuse / 3.5f, 0, 1), 0.299f, 1, 0.7f, 0.18f, 1);
        }
        float blink = 0.55f + 0.45f * Sin(b.Time * (8 + 10 * urgency));
        HudRect(b, -0.3f, 0.3f, 0.3f, 0.38f, 0.6f, 0.05f, 0.02f, 0.45f * blink + 0.25f);
        Label(b, DangerNear, 0, 0.385f, 0.09f, 0.55f, 1, 0.95f, 0.85f, 0.85f + 0.15f * blink, true);
        Vec to = Sub(nearest->P, s.Eye);
        float right = Dot(to, b.CameraRight), ahead = -Dot(to, b.CameraForward);
        float len = Sqrt(right * right + ahead * ahead);
        if (len < 0.5f) return;
        float dx = right / len, dy = ahead / len, aspect = static_cast<float>(b.Height) / Max(1.0f, static_cast<float>(b.Width));
        float ring = 0.2f, tip = ring + 0.07f, half = 0.035f;
        Vec t = V(dx * tip * aspect, dy * tip, 0);
        Vec l = V((dx * ring - dy * half) * aspect, dy * ring + dx * half, 0);
        Vec r = V((dx * ring + dy * half) * aspect, dy * ring - dx * half, 0);
        if (b.HudCount + 6 > b.HudCapacity) return;
        FxQuad(b.HudVertices + b.HudCount, t, l, r, r, 1, 0.25f + 0.35f * (1 - urgency), 0.1f, 0.6f + 0.4f * blink);
        b.HudCount += 6;
    }

    void DrawSubtitle(Bench& b)
    {
        int id = IslandTalk.Current;
        if (id < 0 || !b.Lines) return;
        float total = LineSeconds(id), t = IslandTalk.Timer;
        float a = Clamp(t / 0.3f, 0, 1) * Clamp((total - t) / 0.25f, 0, 1);
        const float* c = SpeakerColor[IslandLines[id].Speaker];
        float h = 0.062f;
        float w = Min(1.7f, h * b.LineWidths[id] * b.Height / (static_cast<float>(LineRow) * b.Width));
        float y = InIntro(b) ? -0.60f : b.Fps->CineActive ? -0.61f : -0.465f;
        HudRect(b, -w * 0.5f - 0.03f, y - 0.09f, w * 0.5f + 0.03f, y, 0, 0, 0, 0.45f * a);
        LineLabel(b, id, 0, y - 0.002f, h, 1.7f, c[0], c[1], c[2], a, true);
    }

    bool IslandObjective(Bench& b, Vec& at) { return StepTarget(b, at); }

    void DrawObjectiveMarker(Bench& b)
    {
        Vec at;
        if (!IslandObjective(b, at)) return;
        if (b.Fps->Mission < StepCount && Steps[b.Fps->Mission].Type == SBoss &&
            Dot(Normalize(Sub(at, b.Eye)), Mul(b.CameraForward, -1)) > 0.88f) return;
        if (b.Fps->Mission < StepCount && Steps[b.Fps->Mission].Type == SIsolation && DistanceXZ(at, b.Eye) < 13) return;
        float aspect = static_cast<float>(b.Width) / Max(1.0f, static_cast<float>(b.Height));
        Vec to = Sub(at, b.Eye);
        float distance = Length(to);
        float depth = -Dot(to, b.CameraForward);
        float focal = Cos(b.Fov * 0.5f) / Sin(b.Fov * 0.5f);
        float u = Dot(to, b.CameraRight) * focal / (Max(Abs(depth), 0.1f) * aspect), v = Dot(to, b.CameraUp) * focal / Max(Abs(depth), 0.1f);
        bool edge = depth < 0.5f || Abs(u) > 0.9f || Abs(v) > 0.8f;
        if (depth < 0.5f) { u = -u; v = -v; if (Abs(u) < 0.01f && Abs(v) < 0.01f) v = -1; }
        if (edge)
        {
            float k = Min(0.9f / Max(Abs(u), 1e-3f), 0.8f / Max(Abs(v), 1e-3f));
            u *= k; v *= k;
        }
        float pulse = 0.8f + 0.2f * Sin(b.Time * 4);
        float sz = 0.028f, sx = sz / aspect;
        if (b.HudCount + 12 > b.HudCapacity) return;
        FxQuad(b.HudVertices + b.HudCount, V(u, v + sz * 1.6f, 0), V(u + sx * 1.6f, v, 0), V(u, v - sz * 1.6f, 0), V(u - sx * 1.6f, v, 0), 0, 0, 0, 0.6f * pulse);
        b.HudCount += 6;
        FxQuad(b.HudVertices + b.HudCount, V(u, v + sz, 0), V(u + sx, v, 0), V(u, v - sz, 0), V(u - sx, v, 0), 1, 0.8f, 0.25f, pulse);
        b.HudCount += 6;
        int meters = static_cast<int>(distance + 0.5f);
        float nx = HudNumber(b, u - 0.025f, v - 0.085f, 0.03f, meters, 1, 1, 0.9f, 0.6f, 0.95f);
        Label(b, Meters, nx + 0.004f, v - 0.03f, 0.04f, 0.03f, 1, 0.9f, 0.6f, 0.95f);
    }

    void DrawIslandMission(Bench& b)
    {
        const FpsState& s = *b.Fps;
        if (s.Mission >= StepCount) return;
        const StoryStep& st = Steps[s.Mission];
        int obj = AreaPaused(b, st) ? OAreaReturn : st.Text;
        int count = IslandMissionCount(b);
        HudRect(b, -0.97f, 0.39f, -0.42f, 0.55f, 0.012f, 0.03f, 0.04f, 0.62f);
        HudRect(b, -0.97f, 0.39f, -0.962f, 0.55f, 0.99f, 0.68f, 0.21f, 1);
        Label(b, MissionHeader, -0.948f, 0.545f, 0.06f, 0.2f, 1, 0.79f, 0.35f, 1);
        LineLabel(b, obj, -0.948f, 0.475f, 0.062f, 0.47f, 0.95f, 0.97f, 1, 1);
        if (count >= 0) HudNumber(b, -0.5f, 0.415f, 0.045f, count, 1, 1, 0.55f, 0.45f, 1);
        if (st.Type == SResearch)
        {
            HudRect(b, -0.97f, 0.251f, -0.42f, 0.39f, 0.012f, 0.03f, 0.04f, 0.8f);
            LineLabel(b, ResearchHint(b, st), -0.948f, 0.383f, 0.046f, 0.5f, 0.62f, 0.94f, 1, 1);
            for (int k = 0; k < LabLegs; ++k)
            {
                float x = -0.947f + k * 0.171f;
                float fill = k < s.LabStage ? 1.0f : k == s.LabStage ? s.LabTime / LabSeconds : 0;
                HudRect(b, x, 0.292f, x + 0.16f, 0.307f, 0.13f, 0.21f, 0.24f, 1);
                if (fill > 0) HudRect(b, x, 0.292f, x + fill * 0.16f, 0.307f, 0.11f, 0.87f, 1, 1);
            }
            float pipStep = 0.50f / MaxI(1, LabOrders);
            float pipW = Max(0.016f, pipStep - 0.012f);
            for (int j = 0; j < LabOrders; ++j)
            {
                float x = -0.947f + j * pipStep;
                HudRect(b, x, 0.263f, x + pipW, 0.276f, j <= st.Arg ? 1.0f : 0.2f, j <= st.Arg ? 0.72f : 0.27f, 0.25f, 1);
            }
        }
        if (st.Type == SPumps || st.Type == SIsolation)
        {
            int total = st.Type == SPumps ? 2 : 3;
            for (int k = 0; k < total; ++k)
            {
                float x = -0.94f + k * 0.16f;
                float v = st.Type == SPumps ? s.PumpProgress[k] / PumpSeconds : (k < s.StepWaves ? 1.0f : 0.0f);
                HudRect(b, x, 0.382f, x + 0.146f, 0.398f, 0.12f, 0.14f, 0.15f, 1);
                HudRect(b, x, 0.382f, x + 0.146f * v, 0.398f, 0.22f, 0.93f, 0.83f, 1);
            }
        }
        if (s.MissionFlash > 0)
        {
            float a = Clamp(s.MissionFlash / 0.6f, 0, 1) * Clamp((3.5f - s.MissionFlash) * 2, 0, 1);
            HudRect(b, -0.45f, 0.53f, 0.45f, 0.66f, 0.01f, 0.03f, 0.04f, 0.6f * a);
            Label(b, MissionHeader, 0, 0.655f, 0.05f, 0.3f, 1, 0.79f, 0.35f, a, true);
            LineLabel(b, obj, 0, 0.605f, 0.075f, 0.86f, 1, 1, 1, a, true);
        }
        if (IslandSupplyCool > 0)
        {
            LineLabel(b, OSupplyWait, -0.948f, 0.335f, 0.045f, 0.3f, 0.75f, 0.8f, 0.85f, 0.9f);
            HudNumber(b, -0.6f, 0.305f, 0.036f, static_cast<int>(IslandSupplyCool + 0.99f), 1, 0.75f, 0.8f, 0.85f, 0.9f);
        }
        else LineLabel(b, OSupplyReady, -0.948f, 0.335f, 0.045f, 0.3f, 0.5f, 1, 0.6f, 0.9f);
        if (s.Chapter >= 2 && !b.Player.MapOpen && !s.Ending)
        {
            bool nearRecord = false;
            for (int i = 0; i < EvidenceCount; ++i)
                nearRecord = nearRecord || EvidenceNearby(s, b.Player.Feet, i);
            if (nearRecord || s.EvidenceTime > 0)
            {
                HudRect(b, -0.97f, 0.127f, -0.50f, 0.21f, 0.07f, 0.04f, 0.13f, 0.82f);
                Label(b, MissingCrew, -0.95f, 0.196f, 0.047f, 0.22f, 0.91f, 0.72f, 1, 1);
                for (int i = 0; i < EvidenceCount; ++i)
                {
                    float x = -0.70f + 0.048f * i;
                    bool done = (s.EvidenceMask & (1 << i)) != 0;
                    HudRect(b, x, 0.155f, x + 0.036f, 0.177f, done ? 0.83f : 0.31f, done ? 0.47f : 0.24f, done ? 1 : 0.37f, 1);
                }
                if (s.EvidenceTime > 0)
                {
                    float a = Min(1, s.EvidenceTime * 2);
                    HudRect(b, -0.58f, 0.39f, 0.58f, 0.505f, 0.07f, 0.04f, 0.13f, 0.88f * a);
                    Label(b, RecordPump + s.LastEvidence, 0, 0.482f, 0.062f, 1.12f, 1, 0.86f, 1, a, true);
                }
                else Label(b, CrewHint, -0.95f, 0.11f, 0.045f, 0.44f, 0.92f, 0.77f, 1, 1);
            }
        }
        if (StoryTank.Active && s.TankCount > 0 && s.Tanks[0].Dead <= 0)
        {
            float k = (2 - StoryTank.Hits) / 2.0f;
            HudRect(b, -0.5f, 0.86f, 0.5f, 0.9f, 0.02f, 0.02f, 0.02f, 0.75f);
            HudRect(b, -0.495f, 0.865f, -0.495f + 0.99f * k, 0.895f, 0.75f, 0.12f, 0.08f, 0.95f);
            HudRect(b, -0.002f, 0.86f, 0.002f, 0.9f, 1, 1, 1, 0.8f);
            LineLabel(b, NTank, 0, 0.955f, 0.055f, 0.9f, 1, 0.85f, 0.75f, 1, true);
        }
        bool drewBossBar = false;
        for (int i = 0; i < BossCount; i++)
        {
            const FpsState::BossState& o = s.Bosses[i];
            if (!o.Active || o.Dead || b.Player.MapOpen) continue;
            float k = Clamp(o.Hp / o.MaxHp, 0, 1);
            HudRect(b, -0.5f, 0.86f, 0.5f, 0.9f, 0.02f, 0.02f, 0.02f, 0.75f);
            HudRect(b, -0.495f, 0.865f, -0.495f + 0.99f * k, 0.895f, 0.75f, 0.12f, 0.08f, 0.95f);
            const float ticks[BossCount][3] = { { 0.75f, 0.5f, 0.25f }, { 0.5f, -1, -1 }, { 0.5f, 0.2f, -1 }, { 0.25f, -1, -1 }, { 0.66f, 0.33f, -1 }, { 0.66f, 0.33f, -1 } };
            for (int t = 0; t < 3; t++) if (ticks[o.Type][t] > 0) HudRect(b, -0.495f + 0.99f * ticks[o.Type][t] - 0.002f, 0.86f, -0.495f + 0.99f * ticks[o.Type][t] + 0.002f, 0.9f, 1, 1, 1, 0.8f);
            LineLabel(b, BossName[o.Type], 0, 0.955f, 0.055f, 0.9f, 1, 0.85f, 0.75f, 1, true);
            if (o.Windup > 0 || o.Recovery > 0)
            {
                const int cues[BossCount] = { WarnLanes, WarnAcid, WarnRings, o.Pattern % 2 ? WarnOutside : WarnInside, WarnLeap, WarnDrowned };
                bool danger = o.Windup > 0 || (o.Type == BossMatriarch && o.Recovery > 1);
                HudRect(b, -0.29f, 0.755f, 0.29f, 0.856f, 0.04f, 0.05f, 0.07f, 0.82f);
                Label(b, danger ? cues[o.Type] : BossOpening, 0, 0.84f, 0.058f, 0.55f,
                    danger ? 1 : 0.45f, danger ? 0.78f : 1, danger ? 0.32f : 0.83f, 1, true);
            }
            drewBossBar = true;
            break;
        }
        if (!drewBossBar && !b.Player.MapOpen && s.Mission < StepCount)
        {
            const StoryStep& st = Steps[s.Mission];
            int32_t midTag = st.Text == ORossBoss ? 72 : st.Text == OGravesBoss ? 83 : 0;
            int32_t midLook = st.Text == ORossBoss ? LookOfficer : LookHelix;
            float midMaxHp = st.Text == ORossBoss ? 1250.0f : 1450.0f;
            int32_t midName = st.Text == ORossBoss ? NRoss : NGraves;
            if (midTag > 0)
            {
                for (int i = s.SquadCount; i < s.Actors; ++i)
                {
                    const Actor& a = s.Bots[i];
                    if (a.Tag == midTag && a.Look == midLook && a.Post && a.Dead <= 0)
                    {
                        float k = Clamp(a.Hp / midMaxHp, 0.0f, 1.0f);
                        HudRect(b, -0.45f, 0.86f, 0.45f, 0.896f, 0.02f, 0.02f, 0.02f, 0.75f);
                        HudRect(b, -0.445f, 0.865f, -0.445f + 0.89f * k, 0.891f, 0.92f, 0.36f, 0.12f, 0.95f);
                        LineLabel(b, midName, 0, 0.95f, 0.052f, 0.85f, 1.0f, 0.88f, 0.70f, 1, true);
                        break;
                    }
                }
            }
        }
    }

    void DrawIslandEnding(Bench& b)
    {
        const FpsState& s = *b.Fps;
        if (!s.Ending) return;
        float t = s.EndingTime;
        float dark = Smooth(Clamp((t - 7) / 3, 0, 1));
        HudRect(b, -1, -1, 1, 1, 0, 0, 0, dark);
        float title = Smooth(Clamp((t - 10) / 2, 0, 1));
        LineLabel(b, OEnd, 0, 0.1f, 0.14f, 1.6f, 1, 0.88f, 0.5f, title, true);
        Label(b, EvidenceComplete(s) ? FinalList : FinalLost, 0, -0.11f, 0.075f, 1.46f, 0.91f, 0.86f, 1, title, true);
        if (t > 11) CampaignClock(b, -0.19f, -0.29f);
    }

    void DrawTankHud(Bench& b)
    {
        const FpsState& s = *b.Fps;
        if (!s.InTank || s.PlayerTankIndex < 0 || s.PlayerTankIndex >= s.TankCount) return;
        const Tank& t = s.Tanks[s.PlayerTankIndex];
        float aspect = static_cast<float>(b.Width) / Max(1.0f, static_cast<float>(b.Height));
        float u = 1.0f / aspect;
        HudRect(b, -0.22f * u, -0.0022f, -0.032f * u, 0.0022f, 0.22f, 1.0f, 0.62f, 0.88f);
        HudRect(b, 0.032f * u, -0.0022f, 0.22f * u, 0.0022f, 0.22f, 1.0f, 0.62f, 0.88f);
        HudRect(b, -0.0022f * u, -0.22f, 0.0022f * u, -0.032f, 0.22f, 1.0f, 0.62f, 0.88f);
        HudRect(b, -0.0022f * u, 0.032f, 0.0022f * u, 0.14f, 0.22f, 1.0f, 0.62f, 0.88f);
        for (int k = 1; k <= 3; ++k)
        {
            float drop = -0.045f * k;
            HudRect(b, -0.035f * u, drop - 0.0018f, 0.035f * u, drop + 0.0018f, 0.22f, 1.0f, 0.62f, 0.72f);
        }
        bool ready = s.TankReload <= 0.01f;
        HudRect(b, -0.006f * u, -0.006f, 0.006f * u, 0.006f, ready ? 0.25f : 1.0f, ready ? 1.0f : 0.65f, 0.3f, 0.95f);

        float armor = Clamp(t.Hp / 1600.0f, 0.0f, 1.0f);
        HudSlant(b, -0.965f, -0.955f, -0.44f, -0.78f, 0.02f, 0.012f, 0.04f, 0.035f, 0.82f);
        HudRect(b, -0.945f, -0.78f, -0.44f, -0.774f, 0.25f, 0.96f, 0.65f, 0.9f);
        Label(b, TankHudTitle, -0.94f, -0.785f, 0.056f, 0.44f, 0.45f, 1.0f, 0.75f, 1);
        Label(b, TankArmorLabel, -0.94f, -0.848f, 0.048f, 0.22f, 0.78f, 0.94f, 0.86f, 0.95f);
        HudRect(b, -0.94f, -0.935f, -0.58f, -0.90f, 0.1f, 0.16f, 0.14f, 0.9f);
        HudRect(b, -0.94f, -0.935f, -0.94f + 0.36f * armor, -0.90f, armor > 0.35f ? 0.25f : 1.0f, armor > 0.35f ? 0.95f : 0.42f, 0.55f, 0.96f);
        float cx = -0.50f, cy = -0.885f;
        HudRect(b, cx - 0.022f * u, cy - 0.038f, cx + 0.022f * u, cy + 0.038f, 0.18f, 0.55f, 0.38f, 0.85f);
        float relSin = t.Heading.Z * t.Turret.X - t.Heading.X * t.Turret.Z;
        float relCos = t.Heading.X * t.Turret.X + t.Heading.Z * t.Turret.Z;
        Vec barrelTip = V(cx + relSin * 0.058f * u, cy + relCos * 0.058f, 0);
        Vec barrelSide = V(relCos * 0.005f * u, -relSin * 0.005f, 0);
        if (b.HudCount + 6 <= b.HudCapacity)
        {
            FxQuad(b.HudVertices + b.HudCount, Sub(V(cx, cy, 0), barrelSide), Add(V(cx, cy, 0), barrelSide), Add(barrelTip, barrelSide), Sub(barrelTip, barrelSide), 0.4f, 1.0f, 0.75f, 1.0f);
            b.HudCount += 6;
        }

        HudSlant(b, 0.48f, -0.955f, 0.965f, -0.78f, -0.02f, 0.012f, 0.04f, 0.035f, 0.82f);
        HudRect(b, 0.48f, -0.78f, 0.945f, -0.774f, ready ? 0.25f : 1.0f, ready ? 0.96f : 0.72f, 0.45f, 0.9f);
        Label(b, ready ? TankCannonReady : TankCannonLoad, 0.51f, -0.792f, 0.068f, 0.41f, ready ? 0.35f : 1.0f, ready ? 1.0f : 0.78f, ready ? 0.65f : 0.3f, 1);
        float loadFill = ready ? 1.0f : Clamp(1.0f - s.TankReload / 2.2f, 0.0f, 1.0f);
        HudRect(b, 0.51f, -0.93f, 0.93f, -0.892f, 0.1f, 0.16f, 0.14f, 0.9f);
        HudRect(b, 0.51f, -0.93f, 0.51f + 0.42f * loadFill, -0.892f, ready ? 0.25f : 1.0f, ready ? 0.96f : 0.68f, 0.42f, 0.96f);
    }

    void DrawFpsHud(Bench& b)
    {
        if (FrontBackdrop(b.Front) || (InIntro(b) && FrontFrozen(b.Front))) { DrawFrontMenu(b); return; }
        if (b.Fps->CineActive)
        {
            HudRect(b, -1, 0.78f, 1, 1, 0, 0, 0, 0.96f);
            HudRect(b, -1, -1, 1, -0.78f, 0, 0, 0, 0.96f);
            HudRect(b, -1, 0.776f, 1, 0.78f, 0.35f, 0.85f, 1.0f, 0.55f);
            HudRect(b, -1, -0.78f, 1, -0.776f, 0.35f, 0.85f, 1.0f, 0.55f);
            DrawSubtitle(b);
            Label(b, CineSkipHint, 0.72f, -0.85f, 0.052f, 0.24f, 0.78f, 0.86f, 0.94f, 0.88f, true);
            if (b.Front.Enabled && b.Front.Screen != FrontNone) DrawFrontMenu(b);
            return;
        }
        if (InCinematic(b))
        {
            float t = b.Player.IntroTime, cine = CineLength(b);
            float bars = Smooth(Clamp(t / 0.6f, 0, 1)) * (1 - Smooth(Clamp((t - (cine - 0.5f)) / 0.5f, 0, 1)));
            HudRect(b, -1, 1 - 0.24f * bars, 1, 1, 0, 0, 0, 1);
            HudRect(b, -1, -1, 1, -1 + 0.24f * bars, 0, 0, 0, 1);
            float text = Smooth(Clamp((t - 0.6f) / 0.7f, 0, 1)) * (1 - Smooth(Clamp((t - (cine - 0.9f)) / 0.6f, 0, 1)));
            Label(b, GameName, 0, 0.50f, 0.17f, 1.4f, 1, 0.88f, 0.5f, text, true);
            DrawSubtitle(b);
            return;
        }
        if (b.Config.Flags & FlagInteractive) SquadMarkers(b);
        if (Scoped(b) && !b.Player.MatchOver) DrawScope(b);
        FpsState& s = *b.Fps;
        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        float cross = s.InTank ? 0.0f : 0.85f * (1 - s.Zoom) * (1 - Smooth(b.Player.RunPose));
        float gap = 0.012f + s.Recoil * 0.02f, len = 0.022f, thick = 0.0025f;
        float hx = thick / aspect, gx = gap / aspect, lx = len / aspect;
        if (cross > 0.02f)
        {
            HudRect(b, -gx - lx, -thick, -gx, thick, 0.9f, 1, 0.9f, cross);
            HudRect(b, gx, -thick, gx + lx, thick, 0.9f, 1, 0.9f, cross);
            HudRect(b, -hx, gap, hx, gap + len, 0.9f, 1, 0.9f, cross);
            HudRect(b, -hx, -gap - len, hx, -gap, 0.9f, 1, 0.9f, cross);
        }
        if (s.HitMarker > 0) HitFeedback(b, s.HitMarker, s.HeadMarker > 0);
        if (s.BlastFlash > 0.01f) HudRect(b, -1, -1, 1, 1, 1, 0.93f, 0.8f, s.BlastFlash);
        if (s.Damage > 0.02f)
        {
            float a = s.Damage * 0.45f;
            HudRect(b, -1, -1, 1, -0.82f, 0.7f, 0.02f, 0.02f, a);
            HudRect(b, -1, 0.82f, 1, 1, 0.7f, 0.02f, 0.02f, a);
            HudRect(b, -1, -0.82f, -0.86f, 0.82f, 0.7f, 0.02f, 0.02f, a);
            HudRect(b, 0.86f, -0.82f, 1, 0.82f, 0.7f, 0.02f, 0.02f, a);
        }
        float hp = s.PlayerHp / 100.0f;
        if (s.InTank) DrawTankHud(b);
        else if (b.Config.Flags & FlagInteractive) DrawHealthPanel(b);
        else {
        HudRect(b, -0.95f, -0.94f, -0.5f, -0.84f, 0, 0, 0, 0.45f);
        HudNumber(b, -0.94f, -0.925f, 0.07f, static_cast<int>(s.PlayerHp + 0.5f), 1, 1, 1, 1, 0.95f);
        HudRect(b, -0.83f, -0.905f, -0.52f, -0.875f, 0.15f, 0.15f, 0.15f, 0.8f);
        HudRect(b, -0.83f, -0.905f, -0.83f + 0.31f * hp, -0.875f, hp > 0.35f ? 0.35f : 0.95f, hp > 0.35f ? 0.9f : 0.25f, hp > 0.35f ? 0.45f : 0.2f, 0.95f);
        }
        if (!s.InTank) DrawAmmo(b);
        if (!s.InTank && s.Reload > 0)
        {
            float t = Clamp(1 - s.Reload / ReloadTime, 0, 1);
            HudRect(b, -0.1f, -0.2f, 0.1f, -0.185f, 0, 0, 0, 0.5f);
            HudRect(b, -0.1f, -0.2f, -0.1f + 0.2f * t, -0.185f, 1, 1, 1, 0.85f);
        }
        if ((b.Config.Flags & FlagInteractive) && b.Player.Respawn <= 0)
        {
            Label(b, MenuHint, -0.95f, -0.79f, 0.05f, 0.2f, 0.75f, 0.82f, 0.88f, 0.9f);
            if (__atomic_load_n(&b.Sounds.Failed, __ATOMIC_ACQUIRE))
                Label(b,AudioMissing,-0.95f,0.087f,0.068f,0.4f,1,0.8f,0.4f,1);
            int state = s.Reload > 0 ? Reloading : s.Slide > 0 ? Sliding : b.Player.Sprinting ? Sprint :
                b.Player.Prone > 0.55f ? Proning : b.Player.Crouch > 0.55f ? Ducking :
                b.Player.Lean < -0.35f ? LeftLean : b.Player.Lean > 0.35f ? RightLean : -1;
            if (state >= 0)
            {
                HudRect(b,-0.13f,-0.82f,0.13f,-0.733f,0.02f,0.04f,0.05f,0.78f);
                Label(b,state,0,-0.735f,0.082f,0.24f,1,0.84f,0.35f,1,true);
            }
            if (s.NearTank && !s.InTank)
            {
                HudRect(b, -0.34f, -0.42f, 0.34f, -0.32f, 0.01f, 0.06f, 0.05f, 0.9f);
                Label(b, TankBoardHint, 0, -0.325f, 0.082f, 0.62f, 0.42f, 1.0f, 0.76f, 1, true);
            }
            else if (b.Player.Restocked > 0 || b.Player.NearSupply)
            {
                int text = b.Player.Restocked > 0 ? GotSupply : TakeSupply;
                HudRect(b, -0.275f, -0.42f, 0.275f, -0.32f, 0.01f, 0.06f, 0.065f, 0.88f);
                Label(b, text, 0, -0.325f, 0.088f, 0.51f, 0.40f, 1, 0.79f, 1, true);
            }
            if (!b.Player.Playing && !InIntro(b))
                Label(b,WarmUp,0,0.625f,0.085f,0.45f,1,0.8f,0.32f,1,true);
        }
        DrawMap(b, -0.97f, 0.58f, 0.38f, s.Eye.X, s.Eye.Z, 120, false);
        if ((b.Config.Flags & FlagInteractive) && b.Player.Playing) { DrawIslandMission(b); if (!b.Player.MapOpen && b.Player.Respawn <= 0 && IslandLookNorth <= 0) DrawObjectiveMarker(b); }
        if (b.Config.Flags & FlagInteractive) DrawSubtitle(b);
        if ((b.Config.Flags & FlagInteractive) && b.Fps->Terrain && !b.Player.MatchOver && b.Player.Respawn <= 0) DrawDangerNear(b);
        if (!Scoped(b) && b.Fps->Zoom > 0.05f && !b.Player.MatchOver)
        {
            float z = Smooth(b.Fps->Zoom) * 0.32f;
            for (int k = 0; k < 6; k++)
            {
                float w = 0.05f + k * 0.05f, a = z * (1 - k / 6.0f) * 0.45f;
                HudRect(b, -1, -1, -1 + w, 1, 0, 0, 0, a);
                HudRect(b, 1 - w, -1, 1, 1, 0, 0, 0, a);
                HudRect(b, -1, 1 - w * 0.8f, 1, 1, 0, 0, 0, a);
                HudRect(b, -1, -1, 1, -1 + w * 0.8f, 0, 0, 0, a);
            }
        }
        if (b.Player.MatchOver) DrawResults(b);
        else if (b.Config.Flags & FlagInteractive)
        {
            if (b.Player.Respawn <= 0 && !s.InTank) DrawWeaponSlots(b);
            if (b.Fps->DeathTime > 0) HudRect(b, -1, -1, 1, 1, 0.22f, 0.01f, 0.01f, 0.4f * Smooth(Clamp(b.Fps->DeathTime / 1.2f, 0, 1)));
            if (b.Player.Respawn > 0) DrawDeath(b);
            if (!s.InTank) DrawSkills(b);
            if (b.Player.MapOpen)
            {
                float ms = 1.56f, mw = ms * b.Height / b.Width;
                HudRect(b, -1, -1, 1, 1, 0, 0.01f, 0.02f, 0.5f);
                DrawMap(b, -mw * 0.5f, -0.86f, ms, 0, -70, 525, true);
                Label(b, MapTitle, 0, 0.82f, 0.075f, 1.2f, 0.85f, 0.95f, 1, 1, true);
                HudRect(b, 0.44f, -0.49f, 0.975f, 0.7f, 0.05f, 0.04f, 0.10f, 0.96f);
                HudRect(b, 0.44f, -0.66f, 0.975f, -0.52f, 0.03f, 0.065f, 0.09f, 0.94f);
                CampaignClock(b, 0.475f, -0.56f);
                Label(b, MissingCrew, 0.46f, 0.66f, 0.066f, 0.48f, 0.92f, 0.69f, 1, 1);
                Label(b, CrewHint, 0.46f, 0.56f, 0.052f, 0.49f, 0.95f, 0.94f, 1, 1);
                for (int i = 0; i < EvidenceCount; ++i)
                {
                    float y = 0.41f - i * 0.218f;
                    bool done = (s.EvidenceMask & (1 << i)) != 0;
                    HudRect(b, 0.46f, y - 0.05f, 0.477f, y - 0.02f, done ? 0.25f : 0.85f, done ? 0.96f : 0.32f, done ? 0.68f : 1, 1);
                    Label(b, CrewPump + i, 0.50f, y, 0.054f, 0.45f, 0.9f, 0.85f, 1, 1);
                    if (done) Label(b, RecordPump + i, 0.46f, y - 0.085f, 0.043f, 0.49f, 0.83f, 0.85f, 0.9f, 1);
                }
            }
        }
        if (s.Ending && !b.Player.MatchOver) DrawIslandEnding(b);
        if ((b.Player.MenuOpen || b.Player.Paused) && !b.Player.MatchOver) DrawMenu(b);
        if (b.Player.Paused)
        {
            HudRect(b,-0.24f,-0.38f,0.24f,-0.24f,0.01f,0.03f,0.05f,0.89f);
            HudRect(b,-0.24f,-0.38f,-0.23f,-0.24f,0.22f,0.86f,1,1);
            Label(b,StartPrompt,0,-0.252f,0.115f,0.42f,1,1,1,1,true);
        }
        if (b.Front.Enabled && b.Front.Screen != FrontNone) DrawFrontMenu(b);
    }

    void UpdateParticles(Bench& b, int32_t first, int32_t end)
    {
        float dt = b.Dt, t = b.Time;
        const FpsState* fps = b.Fps;
        for (int32_t i = first; i < end; i++)
        {
            Particle& p = b.Particles[i];
            if (p.Life <= 0) continue;
            p.Life -= dt;
            if (p.Kind == ParticleRing || p.Kind == ParticleShock)
            {
                p.Size += p.Stretch * dt;
                p.Stretch *= 1 - Min(1.0f, p.Drag * dt);
                continue;
            }
            if (p.Kind == ParticleFire) p.Size += p.Stretch * dt * Clamp(p.Life / p.MaxLife, 0, 1);
            if (p.Kind == ParticleSmoke || p.Kind == ParticleEmber)
            {
                float swirl = p.Kind == ParticleEmber ? 1.4f : 0.7f;
                p.Vx += (Sin(p.Y * 1.3f + p.Z * 0.4f + t * 0.9f) * swirl + 0.35f) * dt;
                p.Vz += (Cos(p.X * 0.5f + p.Y * 1.1f + t * 0.7f) * swirl + 0.12f) * dt;
                p.Vy += Sin(p.X * 0.9f + p.Z * 0.7f + t * 1.3f) * swirl * 0.3f * dt;
            }
            float drag = 1 - Min(1.0f, p.Drag * dt);
            p.Vx *= drag; p.Vz *= drag; p.Vy = p.Vy * drag - p.Gravity * dt;
            p.X += p.Vx * dt; p.Y += p.Vy * dt; p.Z += p.Vz * dt;
            if (p.Kind == ParticleSmoke) p.Size += dt * (0.9f + p.Stretch);
            if ((p.Kind != ParticleSpark && p.Kind != ParticleDebris) || p.Gravity <= 0) continue;
            float floor = (p.Kind == ParticleDebris ? p.Size * 0.5f : 0.02f) + TerrainAt(fps ? fps->Terrain : nullptr, p.X, p.Z);
            if (p.Y < floor) { p.Y = floor; p.Vy = -p.Vy * 0.35f; p.Vx *= 0.6f; p.Vz *= 0.6f; }
        }
    }

    void FxQuad(FxVertex* out, Vec a, Vec bv, Vec c, Vec d, float r, float g, float bl, float alpha)
    {
        Vec corners[6] = { a, bv, c, a, c, d };
        for (int i = 0; i < 6; i++)
        {
            out[i].X = corners[i].X; out[i].Y = corners[i].Y; out[i].Z = corners[i].Z;
            out[i].R = r; out[i].G = g; out[i].B = bl; out[i].A = alpha;
        }
    }

    void BuildFx(Bench& b)
    {
        int32_t additive = 0, alphaCount = 0;
        int32_t half = b.FxCapacity / 2;
        FxVertex* add = b.FxVertices;
        FxVertex* blend = b.FxVertices + half;
        for (int32_t i = 0; i < b.ParticleCapacity; i++)
        {
            const Particle& p = b.Particles[i];
            if (p.Life <= 0) continue;
            Vec pos = V(p.X, p.Y, p.Z);
            Vec toCamera = Sub(b.Eye, pos);
            if (Dot(toCamera, b.CameraForward) < Max(0.3f, p.Size * 0.6f)) continue;
            if (p.Kind == ParticleSmoke || p.Kind == ParticleDebris || p.Kind == ParticleRing)
            {
                float distance = Length(toCamera);
                b.SortIndex[alphaCount] = i;
                b.SortKey[alphaCount] = static_cast<uint8_t>(63 - Min(63.0f, distance * 0.5f));
                alphaCount++;
                continue;
            }
            if (additive + 6 > half) continue;
            float fade = Clamp(p.Life / p.MaxLife, 0, 1);
            float brightness = p.Kind == ParticleRain ? 0.19f : fade * 2.2f;
            if (p.Kind == ParticleEmber) brightness = Min(1.0f, fade * 3) * (1.2f + Sin(p.X * 13 + p.Life * 25) * 0.6f);
            if (p.Kind == ParticleShock)
            {
                Vec x = V(p.Size, 0, 0), z = V(0, 0, p.Size);
                float glow = fade * fade * 2.5f;
                FxQuad(add + additive, Sub(Sub(pos, x), z), Sub(Add(pos, x), z), Add(Add(pos, x), z), Add(Sub(pos, x), z), p.R * glow, p.G * glow, p.B * glow, 9);
            }
            else if (p.Kind == ParticleFire)
            {
                float age = 1 - fade, hot = Clamp(1 - age * 3, 0, 1), dark = Clamp(age * 1.6f - 0.4f, 0, 1);
                float fr = 1.0f - dark * 0.45f, fg = 0.42f + hot * 0.45f - dark * 0.34f, fb = 0.1f + hot * 0.45f - dark * 0.08f;
                float glow = 3.2f * fade * Sqrt(fade) + 0.15f;
                Vec r = Mul(b.CameraRight, p.Size), u = Mul(b.CameraUp, p.Size);
                FxQuad(add + additive, Sub(Sub(pos, r), u), Sub(Add(pos, r), u), Add(Add(pos, r), u), Add(Sub(pos, r), u), fr * glow, fg * glow, fb * glow, 11);
            }
            else if (p.Kind == ParticleSpark || p.Kind == ParticleRain || p.Kind == ParticleTracer)
            {
                Vec vel = V(p.Vx, p.Vy, p.Vz);
                float speed = Length(vel);
                Vec axis = speed > 1e-3f ? Mul(vel, 1.0f / speed) : V(0, 1, 0);
                float length = Max(p.Size * 3, speed * p.Stretch);
                Vec side = Mul(Normalize(Cross(axis, Normalize(toCamera))), p.Size);
                Vec tail = Mad(pos, axis, -length);
                FxQuad(add + additive, Sub(tail, side), Add(tail, side), Add(pos, side), Sub(pos, side), p.R * brightness, p.G * brightness, p.B * brightness, 7);
            }
            else
            {
                Vec r = Mul(b.CameraRight, p.Size), u = Mul(b.CameraUp, p.Size);
                FxQuad(add + additive, Sub(Sub(pos, r), u), Sub(Add(pos, r), u), Add(Add(pos, r), u), Add(Sub(pos, r), u), p.R * brightness, p.G * brightness, p.B * brightness, 3);
            }
            additive += 6;
        }
        int32_t buckets[65] = {};
        for (int32_t i = 0; i < alphaCount; i++) buckets[b.SortKey[i] + 1]++;
        for (int32_t k = 0; k < 64; k++) buckets[k + 1] += buckets[k];
        for (int32_t i = 0; i < alphaCount; i++) b.SortOrder[buckets[b.SortKey[i]]++] = b.SortIndex[i];
        int32_t alpha = 0;
        for (int32_t n = alphaCount - 1; n >= 0 && alpha + 6 <= half; n--)
        {
            const Particle& p = b.Particles[b.SortOrder[n]];
            Vec pos = V(p.X, p.Y, p.Z);
            float fade = Clamp(p.Life / p.MaxLife, 0, 1);
            Vec r = Mul(b.CameraRight, p.Size), u = Mul(b.CameraUp, p.Size);
            if (p.Kind == ParticleRing)
            {
                Vec x = V(p.Size, 0, 0), z = V(0, 0, p.Size);
                FxQuad(blend + alpha, Sub(Sub(pos, x), z), Sub(Add(pos, x), z), Add(Add(pos, x), z), Add(Sub(pos, x), z), p.R, p.G, p.B, 8 + fade * 0.8f);
                alpha += 6;
                continue;
            }
            float smoke = fade * 0.75f;
            if (p.Kind == ParticleSmoke && p.Size > 0.6f && (b.Config.Flags & FlagInteractive))
                smoke *= 0.78f * Clamp((Length(Sub(b.Eye, pos)) - 2) / 10, 0.45f, 1);
            float opacity = p.Kind == ParticleDebris ? 1.0f : 4 + smoke;
            FxQuad(blend + alpha, Sub(Sub(pos, r), u), Sub(Add(pos, r), u), Add(Add(pos, r), u), Add(Sub(pos, r), u), p.R, p.G, p.B, opacity);
            alpha += 6;
        }
        b.FxAdditive = additive;
        b.FxAlpha = alpha;
    }

    void HudRect(Bench& b, float x0, float y0, float x1, float y1, float r, float g, float bl, float a)
    {
        if (b.HudCount + 6 > b.HudCapacity) return;
        FxQuad(b.HudVertices + b.HudCount, V(x0, y0, 0), V(x1, y0, 0), V(x1, y1, 0), V(x0, y1, 0), r, g, bl, a);
        b.HudCount += 6;
    }

    int32_t SelectLights(Bench& b, FrameConstants& frame)
    {
        for (int32_t i = 0; i < MaxDynamicLights; i++)
        {
            Light& light = b.DynamicLights[i];
            if (light.Life <= 0) continue;
            light.Life -= b.Dt;
            FrameLight(b, light.P, light.Radius, light.R, light.G, light.B, light.Intensity);
        }
        int32_t chosen = 0;
        bool used[32] = {};
        while (chosen < MaxLights)
        {
            int32_t best = -1;
            float bestDistance = 1e9f;
            for (int32_t i = 0; i < b.FrameLightCount; i++)
            {
                if (used[i]) continue;
                float d = Length(Sub(b.FrameLights[i].P, b.Eye)) - b.FrameLights[i].Radius;
                if (d < bestDistance) { bestDistance = d; best = i; }
            }
            if (best < 0) break;
            used[best] = true;
            const Light& light = b.FrameLights[best];
            frame.LightPos[chosen][0] = light.P.X; frame.LightPos[chosen][1] = light.P.Y; frame.LightPos[chosen][2] = light.P.Z; frame.LightPos[chosen][3] = light.Radius;
            frame.LightColor[chosen][0] = light.R; frame.LightColor[chosen][1] = light.G; frame.LightColor[chosen][2] = light.B; frame.LightColor[chosen][3] = light.Intensity;
            chosen++;
        }
        return chosen;
    }

    void FillStream(Bench& b)
    {
        uint32_t state = b.TexelSeed++ * 2654435761u + 1;
        for (int32_t y = 0; y < StreamSize; y++)
        {
            uint32_t* row = b.Texels + y * StreamSize;
            uint32_t run = 0;
            for (int32_t x = 0; x < StreamSize; x++)
            {
                if ((x & 15) == 0) { state ^= state << 13; state ^= state >> 17; state ^= state << 5; run = state; }
                uint32_t c = 96 + (run & 127);
                row[x] = 0xff000000u | (c << 16) | ((c * 7 / 8) << 8) | (c * 3 / 4);
            }
        }
    }

    const int32_t MaterialSize = 256;
    const int32_t MaterialMips = 9;

    float Hash2(int32_t x, int32_t y, uint32_t seed)
    {
        uint32_t h = static_cast<uint32_t>(x) * 374761393u + static_cast<uint32_t>(y) * 668265263u + seed * 2246822519u;
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return static_cast<float>(h & 0xffff) / 65535.0f;
    }

    float ValueNoise(float x, float y, int32_t period, uint32_t seed)
    {
        int32_t xi = static_cast<int32_t>(x), yi = static_cast<int32_t>(y);
        float fx = x - xi, fy = y - yi;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        int32_t x0 = xi % period, y0 = yi % period, x1 = (xi + 1) % period, y1 = (yi + 1) % period;
        float a = Hash2(x0, y0, seed), b = Hash2(x1, y0, seed), c = Hash2(x0, y1, seed), d = Hash2(x1, y1, seed);
        return Lerp(Lerp(a, b, fx), Lerp(c, d, fx), fy);
    }

    float Fbm(int32_t px, int32_t py, int32_t baseCells, uint32_t seed)
    {
        float sum = 0, amplitude = 0.5f, total = 0;
        for (int32_t octave = 0; octave < 5; octave++)
        {
            int32_t cells = baseCells << octave;
            float scale = static_cast<float>(cells) / MaterialSize;
            sum += ValueNoise(px * scale, py * scale, cells, seed + octave * 101) * amplitude;
            total += amplitude;
            amplitude *= 0.5f;
        }
        return sum / total;
    }

    uint32_t Pack(float r, float g, float b)
    {
        uint32_t ri = static_cast<uint32_t>(Clamp(r, 0, 1) * 255 + 0.5f), gi = static_cast<uint32_t>(Clamp(g, 0, 1) * 255 + 0.5f), bi = static_cast<uint32_t>(Clamp(b, 0, 1) * 255 + 0.5f);
        return 0xff000000u | (bi << 16) | (gi << 8) | ri;
    }

    struct MaterialSample
    {
        float R, G, B, Height, Rough;
    };

    MaterialSample Sample(float r, float g, float b, float height, float rough)
    {
        MaterialSample s = { r, g, b, height, rough };
        return s;
    }

    MaterialSample MaterialTexel(int32_t material, int32_t x, int32_t y)
    {
        float n = Fbm(x, y, 8, 11 + material * 7);
        float fine = Fbm(x, y, 32, 17 + material * 5);
        switch (material)
        {
        case MaterialConcrete:
        {
            float stain = Fbm(x, y, 3, 201);
            float pore = Hash2(x, y, 3) > 0.985f ? 1.0f : 0.0f;
            float crack = Abs(ValueNoise(x * 0.035f, y * 0.035f, 9, 203) - 0.5f) < 0.008f ? 1.0f : 0.0f;
            float c = 0.44f + (n - 0.5f) * 0.16f + (fine - 0.5f) * 0.08f - (stain - 0.5f) * 0.14f - pore * 0.12f - crack * 0.15f;
            return Sample(c, c * 0.99f, c * 0.96f, 0.6f + (fine - 0.5f) * 0.5f - pore * 0.5f - crack * 0.6f, 0.86f + (fine - 0.5f) * 0.1f);
        }
        case MaterialBrick:
        {
            int32_t row = y / 32, offset = (row & 1) * 32;
            int32_t bx = (x + offset) % 64, by = y % 32;
            float edge = Min(Min(static_cast<float>(bx), static_cast<float>(64 - bx)), Min(static_cast<float>(by), static_cast<float>(32 - by)));
            bool mortar = edge < 2.5f;
            float tint = Hash2((x + offset) / 64, row, 21);
            float burn = Hash2((x + offset) / 64 + 7, row, 23);
            if (mortar)
            {
                float m = 0.52f + (n - 0.5f) * 0.12f;
                return Sample(m, m * 0.98f, m * 0.93f, 0.1f + fine * 0.1f, 0.95f);
            }
            float c = 0.34f + tint * 0.1f + (n - 0.5f) * 0.12f + (fine - 0.5f) * 0.06f - (burn > 0.85f ? 0.1f : 0);
            float bevel = Clamp((edge - 2.5f) / 3.0f, 0, 1);
            return Sample(c * 1.25f, c * 0.78f, c * 0.6f, 0.45f + bevel * 0.4f + (fine - 0.5f) * 0.25f, 0.82f);
        }
        case MaterialGrass:
        {
            float blade = Hash2(x, y / 4, 31);
            float dry = Fbm(x, y, 4, 77);
            float c = 0.22f + (n - 0.5f) * 0.12f + (blade - 0.5f) * 0.08f;
            return Sample(c * (0.85f + dry * 0.55f), c * 1.25f, c * 0.55f, blade * 0.6f + n * 0.4f, 0.9f);
        }
        case MaterialWood:
        {
            int32_t plank = x / 43;
            float seamDistance = static_cast<float>(x % 43);
            bool seam = seamDistance < 1.5f;
            float grain = Sin(y * 0.09f + n * 7 + plank * 3.1f) * 0.5f + 0.5f;
            float knot = Fbm(x, y, 6, 43 + plank);
            float c = seam ? 0.12f : 0.3f + grain * 0.08f + (Hash2(plank, 0, 41) - 0.5f) * 0.1f + (n - 0.5f) * 0.06f - (knot > 0.7f ? 0.06f : 0);
            return Sample(c * 1.3f, c * 0.95f, c * 0.62f, seam ? 0.05f : 0.5f + grain * 0.25f, 0.72f);
        }
        case MaterialMetal:
        {
            float brushed = ValueNoise(x * 0.02f, y * 0.9f, 5, 51) * 0.5f + ValueNoise(x * 0.05f, y * 2.0f, 12, 53) * 0.5f;
            int32_t px = x % 128, py = y % 128;
            bool seam = px < 2 || py < 2;
            int32_t rx = px - 8, ry = py - 8;
            float rivet = static_cast<float>(MaxI(0, 9 - (rx * rx + ry * ry))) / 9.0f + static_cast<float>(MaxI(0, 9 - ((px - 120) * (px - 120) + ry * ry))) / 9.0f;
            float c = seam ? 0.22f : 0.5f + (brushed - 0.5f) * 0.12f + (n - 0.5f) * 0.08f;
            return Sample(c, c * 1.01f, c * 1.03f, seam ? 0.1f : 0.5f + rivet * 0.5f + (brushed - 0.5f) * 0.1f, 0.38f + (n - 0.5f) * 0.2f);
        }
        case MaterialAsphalt:
        {
            float grit = Hash2(x, y, 81);
            float patch = Fbm(x, y, 3, 85);
            float oil = Fbm(x, y, 6, 87);
            float stain = Clamp((oil - 0.66f) * 8, 0, 1);
            float c = 0.13f + (n - 0.5f) * 0.05f + (fine - 0.5f) * 0.03f - (patch > 0.62f ? 0.025f : 0) + (grit > 0.9f ? 0.03f : 0) - stain * 0.04f;
            float h = 0.5f + (fine - 0.5f) * 0.6f + (grit > 0.9f ? 0.25f : 0);
            return Sample(c, c, c * 1.03f, h, 0.8f + (fine - 0.5f) * 0.15f - stain * 0.35f);
        }
        case MaterialDirt:
        {
            float pebble = Clamp((Fbm(x, y, 24, 91) - 0.62f) * 6, 0, 1);
            float wet = Fbm(x, y, 4, 93);
            float c = 0.24f + (n - 0.5f) * 0.12f + (fine - 0.5f) * 0.06f + pebble * 0.05f - (wet > 0.6f ? 0.05f : 0);
            return Sample(c * 1.12f, c * 0.97f, c * 0.78f, 0.35f + n * 0.25f + fine * 0.2f + pebble * 0.3f, wet > 0.6f ? 0.65f : 0.95f);
        }
        case MaterialFabric:
        {
            bool warp = ((x / 3) + (y / 3)) % 2 == 0;
            float thread = warp ? Sin(x * 2.1f) * 0.5f + 0.5f : Sin(y * 2.1f) * 0.5f + 0.5f;
            float c = 0.42f + thread * 0.06f + (n - 0.5f) * 0.14f;
            return Sample(c * 1.05f, c, c * 0.88f, thread, 0.95f);
        }
        case MaterialRust:
        {
            float rust = Fbm(x, y, 5, 101);
            float wave = Sin(x * (2 * Pi / 32)) * 0.5f + 0.5f;
            float c = 0.45f + (wave - 0.5f) * 0.06f + (n - 0.5f) * 0.1f;
            if (rust > 0.55f)
            {
                float k = Clamp((rust - 0.55f) * 5, 0, 1);
                return Sample(Lerp(c, 0.42f, k), Lerp(c, 0.22f, k), Lerp(c, 0.12f, k), wave * 0.7f + fine * 0.3f, Lerp(0.5f, 0.92f, k));
            }
            return Sample(c, c * 1.02f, c * 1.05f, wave * 0.8f, 0.5f);
        }
        case MaterialTiles:
        {
            int32_t tx = x / 64, ty = y / 64;
            float gx = static_cast<float>(MinI(x % 64, 64 - x % 64)), gy = static_cast<float>(MinI(y % 64, 64 - y % 64));
            bool grout = gx < 2.5f || gy < 2.5f;
            float tint = Hash2(tx, ty, 111);
            float stain = Fbm(x, y, 4, 113);
            float c = grout ? 0.22f : 0.48f + (tint - 0.5f) * 0.08f + (n - 0.5f) * 0.08f - (stain > 0.6f ? 0.06f : 0);
            return Sample(c, c * 0.98f, c * 0.95f, grout ? 0.1f : 0.7f, grout ? 0.95f : 0.45f);
        }
        case MaterialCamoDesert:
        case MaterialCamoUrban:
        {
            bool desert = material == MaterialCamoDesert;
            float big = Fbm(x, y, 4, 151 + material), mid = Fbm(x, y, 8, 157 + material), spot = Fbm(x, y, 16, 163 + material);
            bool warp = ((x / 2) + (y / 2)) % 2 == 0;
            float weave = warp ? 0.02f : -0.02f;
            float r = desert ? 0.46f : 0.24f, g = desert ? 0.39f : 0.26f, bl = desert ? 0.27f : 0.29f;
            if (big > 0.55f) { r = desert ? 0.34f : 0.13f; g = desert ? 0.26f : 0.14f; bl = desert ? 0.17f : 0.16f; }
            if (mid > 0.6f) { r = desert ? 0.56f : 0.37f; g = desert ? 0.5f : 0.39f; bl = desert ? 0.38f : 0.41f; }
            if (spot > 0.68f) { r = desert ? 0.24f : 0.07f; g = desert ? 0.19f : 0.075f; bl = desert ? 0.13f : 0.085f; }
            return Sample(r + weave, g + weave, bl + weave, warp ? 0.6f : 0.4f, 0.92f);
        }
        case MaterialPaintDesert:
        case MaterialPaintUrban:
        {
            bool desert = material == MaterialPaintDesert;
            float big = Fbm(x, y, 3, 201 + material), mid = Fbm(x, y, 6, 207 + material), chip = Fbm(x, y, 32, 213 + material);
            float r = desert ? 0.56f : 0.42f, g = desert ? 0.48f : 0.44f, bl = desert ? 0.34f : 0.45f;
            float a = Clamp((big - 0.5f) * 12, 0, 1), m = Clamp((mid - 0.55f) * 12, 0, 1);
            r = Lerp(r, desert ? 0.36f : 0.18f, a); g = Lerp(g, desert ? 0.28f : 0.19f, a); bl = Lerp(bl, desert ? 0.18f : 0.2f, a);
            r = Lerp(r, desert ? 0.4f : 0.6f, m * (1 - a)); g = Lerp(g, desert ? 0.4f : 0.62f, m * (1 - a)); bl = Lerp(bl, desert ? 0.25f : 0.63f, m * (1 - a));
            bool worn = chip > 0.74f;
            if (worn) { r = 0.46f; g = 0.45f; bl = 0.43f; }
            return Sample(r, g, bl, worn ? 0.42f : 0.5f, worn ? 0.35f : 0.6f);
        }
        case MaterialWindows:
        {
            int32_t cx = x % 64, cy = y % 64;
            bool window = cx >= 14 && cx < 50 && cy >= 12 && cy < 46;
            bool ledge = cy >= 58;
            if (window)
            {
                float lit = Hash2(x / 64, y / 64, 131);
                float g = lit > 0.86f ? 0.55f : 0.07f + (n - 0.5f) * 0.03f;
                return Sample(g * (lit > 0.86f ? 1.3f : 0.9f), g * (lit > 0.86f ? 1.05f : 1.0f), g * (lit > 0.86f ? 0.7f : 1.15f), 0.2f, 0.12f);
            }
            float c = (ledge ? 0.5f : 0.42f) + (n - 0.5f) * 0.1f;
            return Sample(c, c * 0.99f, c * 0.97f, ledge ? 0.9f : 0.6f, 0.85f);
        }
        default:
        {
            int32_t row = y / 24;
            float wave = Sin((x + (row & 1) * 16) * (2 * Pi / 32)) * 0.5f + 0.5f;
            float edge = static_cast<float>(y % 24) / 24.0f;
            bool gap = edge > 0.88f - wave * 0.1f;
            float c = gap ? 0.1f : 0.26f + edge * 0.08f + (n - 0.5f) * 0.08f + (Hash2(x / 16, row, 61) - 0.5f) * 0.06f;
            return Sample(c * 1.15f, c * 0.85f, c * 0.75f, gap ? 0.05f : 0.3f + edge * 0.6f, 0.8f);
        }
        }
    }

    uint32_t PackUnorm(float r, float g, float b, float a)
    {
        return (Pack(r, g, b) & 0x00ffffffu) | (static_cast<uint32_t>(Clamp(a, 0, 1) * 255 + 0.5f) << 24);
    }

    void Downsample(const uint32_t* level, uint32_t* next, int32_t size)
    {
        int32_t half = size / 2;
        for (int32_t y = 0; y < half; y++)
            for (int32_t x = 0; x < half; x++)
            {
                uint32_t sum[4] = {};
                uint32_t taps[4] = { level[(y * 2) * size + x * 2], level[(y * 2) * size + x * 2 + 1], level[(y * 2 + 1) * size + x * 2], level[(y * 2 + 1) * size + x * 2 + 1] };
                for (int t = 0; t < 4; t++) for (int c = 0; c < 4; c++) sum[c] += (taps[t] >> (c * 8)) & 255;
                next[y * half + x] = (sum[0] / 4) | ((sum[1] / 4) << 8) | ((sum[2] / 4) << 16) | ((sum[3] / 4) << 24);
            }
    }

    bool CreateTextureArray(Bench& bench, uint32_t* texels, int32_t perSlice, ID3D11Texture2D** texture, ID3D11ShaderResourceView** view)
    {
        D3D11_SUBRESOURCE_DATA data[MaterialCount * MaterialMips] = {};
        for (int32_t slice = 0; slice < MaterialCount; slice++)
        {
            uint32_t* level = texels + slice * perSlice;
            int32_t size = MaterialSize;
            for (int32_t m = 0; m < MaterialMips; m++)
            {
                D3D11_SUBRESOURCE_DATA& entry = data[slice * MaterialMips + m];
                entry.pSysMem = level;
                entry.SysMemPitch = static_cast<UINT>(size * 4);
                if (m + 1 == MaterialMips) break;
                Downsample(level, level + size * size, size);
                level += size * size;
                size /= 2;
            }
        }
        D3D11_TEXTURE2D_DESC desc = {};
        desc.Width = MaterialSize;
        desc.Height = MaterialSize;
        desc.MipLevels = MaterialMips;
        desc.ArraySize = MaterialCount;
        desc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
        desc.SampleDesc.Count = 1;
        desc.Usage = D3D11_USAGE_IMMUTABLE;
        desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        HRESULT hr = bench.Device->CreateTexture2D(&desc, data, texture);
        if (SUCCEEDED(hr)) hr = bench.Device->CreateShaderResourceView(*texture, nullptr, view);
        return SUCCEEDED(hr);
    }

    bool CreateMaterials(Bench& bench)
    {
        int32_t perSlice = 0;
        for (int32_t m = 0; m < MaterialMips; m++) perSlice += (MaterialSize >> m) * (MaterialSize >> m);
        uint32_t* albedo = AllocateArray<uint32_t>(perSlice * MaterialCount);
        uint32_t* normals = AllocateArray<uint32_t>(perSlice * MaterialCount);
        float* heights = AllocateArray<float>(MaterialSize * MaterialSize);
        bool ok = albedo && normals && heights;
        static const float relief[MaterialCount] = { 2.5f, 6.0f, 3.0f, 3.5f, 2.5f, 6.0f, 3.5f, 4.0f, 2.0f, 4.0f, 5.0f, 3.0f, 2.0f, 2.0f, 1.2f, 1.2f };
        for (int32_t slice = 0; ok && slice < MaterialCount; slice++)
        {
            uint32_t* color = albedo + slice * perSlice;
            uint32_t* normal = normals + slice * perSlice;
            for (int32_t y = 0; y < MaterialSize; y++)
                for (int32_t x = 0; x < MaterialSize; x++)
                {
                    MaterialSample s = MaterialTexel(slice, x, y);
                    color[y * MaterialSize + x] = PackUnorm(s.R, s.G, s.B, s.Rough);
                    heights[y * MaterialSize + x] = s.Height;
                }
            for (int32_t y = 0; y < MaterialSize; y++)
                for (int32_t x = 0; x < MaterialSize; x++)
                {
                    int32_t xl = (x + MaterialSize - 1) % MaterialSize, xr = (x + 1) % MaterialSize;
                    int32_t yu = (y + MaterialSize - 1) % MaterialSize, yd = (y + 1) % MaterialSize;
                    float dx = (heights[y * MaterialSize + xr] - heights[y * MaterialSize + xl]) * relief[slice];
                    float dy = (heights[yd * MaterialSize + x] - heights[yu * MaterialSize + x]) * relief[slice];
                    Vec nrm = Normalize(V(-dx, -dy, 1));
                    normal[y * MaterialSize + x] = PackUnorm(nrm.X * 0.5f + 0.5f, nrm.Y * 0.5f + 0.5f, nrm.Z * 0.5f + 0.5f, heights[y * MaterialSize + x]);
                }
        }
        ok = ok && CreateTextureArray(bench, albedo, perSlice, &bench.MaterialArray, &bench.MaterialArrayView)
            && CreateTextureArray(bench, normals, perSlice, &bench.NormalArray, &bench.NormalArrayView);
        Release(albedo);
        Release(normals);
        Release(heights);
        return ok;
    }

    DWORD WINAPI AudioMain(LPVOID parameter)
    {
        Bench& bench = *static_cast<Bench*>(parameter);
        if (bench.Config.Flags & FlagInteractive)
        {
            RunSounds(bench.Sounds, bench.EngineStop);
            return 0;
        }
        float phase[24] = {}, frequency[24], gain[24];
        for (int v = 0; v < 24; v++) { frequency[v] = 0.01f + v * 0.0037f; gain[v] = 0.02f + (v % 5) * 0.01f; }
        float lowPass = 0;
        uint32_t checksum = 0;
        while (!__atomic_load_n(&bench.EngineStop, __ATOMIC_ACQUIRE))
        {
            Sleep(10);
            for (int i = 0; i < 480; i++)
            {
                float mix = 0;
                for (int v = 0; v < 24; v++)
                {
                    phase[v] += frequency[v];
                    if (phase[v] > Pi) phase[v] -= 2 * Pi;
                    mix += Sin(phase[v]) * gain[v];
                }
                lowPass += (mix - lowPass) * 0.18f;
                int32_t sample = static_cast<int32_t>(Clamp(lowPass, -1, 1) * 32767);
                checksum = checksum * 31 + static_cast<uint32_t>(sample);
            }
        }
        __atomic_store_n(&bench.EngineChecksum, bench.EngineChecksum ^ checksum, __ATOMIC_RELEASE);
        return 0;
    }

    DWORD WINAPI StreamMain(LPVOID parameter)
    {
        Bench& bench = *static_cast<Bench*>(parameter);
        const int32_t packedSize = 64 * 1024, unpackedSize = 256 * 1024;
        uint8_t* packed = AllocateArray<uint8_t>(packedSize);
        uint8_t* unpacked = AllocateArray<uint8_t>(unpackedSize);
        uint32_t state = 12345, checksum = 0;
        DWORD interval = (bench.Config.Flags & FlagDpc) ? 5 : 40;
        while (packed && unpacked && !__atomic_load_n(&bench.EngineStop, __ATOMIC_ACQUIRE))
        {
            Sleep(interval);
            for (int32_t i = 0; i < packedSize; i += 2)
            {
                state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                packed[i] = static_cast<uint8_t>(state & 7);
                packed[i + 1] = static_cast<uint8_t>(state >> 8);
            }
            int32_t out = 0;
            for (int32_t i = 0; i < packedSize && out < unpackedSize; i += 2)
                for (int32_t k = 0; k <= packed[i] && out < unpackedSize; k++) unpacked[out++] = static_cast<uint8_t>(packed[i + 1] + k);
            for (int32_t i = 0; i < out; i += 64) checksum = checksum * 131 + unpacked[i];
        }
        __atomic_store_n(&bench.EngineChecksum, bench.EngineChecksum ^ checksum, __ATOMIC_RELEASE);
        Release(unpacked);
        Release(packed);
        return 0;
    }

    #include "PlayNetwork.h"

    bool StartEngineThreads(Bench& bench)
    {
        if (bench.Config.Flags & (FlagInteractive | FlagDpc))
        {
            bench.Link.Thread = CreateThread(nullptr, 128 * 1024, NetworkMain, &bench, 0, nullptr);
            if (!bench.Link.Thread) bench.Link.Failed = 1;
        }
        bench.AudioThread = CreateThread(nullptr, 64 * 1024, AudioMain, &bench, 0, nullptr);
        if (bench.Config.Flags != FlagInteractive)
            bench.StreamThread = CreateThread(nullptr, 64 * 1024, StreamMain, &bench, 0, nullptr);
        if (bench.AudioThread) SetThreadPriority(bench.AudioThread, THREAD_PRIORITY_ABOVE_NORMAL);
        if (bench.StreamThread) SetThreadPriority(bench.StreamThread, THREAD_PRIORITY_BELOW_NORMAL);
        return bench.AudioThread && (bench.Config.Flags == FlagInteractive || bench.StreamThread);
    }

    void StopEngineThreads(Bench& bench)
    {
        __atomic_store_n(&bench.EngineStop, 1, __ATOMIC_RELEASE);
        HANDLE threads[3] = { bench.AudioThread, bench.StreamThread, bench.Link.Thread };
        for (int i = 0; i < 3; i++)
            if (threads[i]) { WaitForSingleObject(threads[i], INFINITE); CloseHandle(threads[i]); }
        bench.Link.Thread = nullptr;
        bench.AudioThread = nullptr;
        bench.StreamThread = nullptr;
    }

    DWORD WINAPI InjectorMain(LPVOID parameter)
    {
        Bench& bench = *static_cast<Bench*>(parameter);
        bool inject = (bench.Config.Flags & FlagInjectInput) != 0;
        while (!__atomic_load_n(&bench.InjectorStop, __ATOMIC_ACQUIRE))
        {
            bench.InjectorSeed ^= bench.InjectorSeed << 13;
            bench.InjectorSeed ^= bench.InjectorSeed >> 17;
            bench.InjectorSeed ^= bench.InjectorSeed << 5;
            Sleep(45 + bench.InjectorSeed % 86);
            if (!__atomic_load_n(&bench.Measuring, __ATOMIC_ACQUIRE)) continue;
            if (__atomic_load_n(&bench.PendingPosted, __ATOMIC_ACQUIRE) != 0) continue;
            if (inject && bench.Calls.GetForegroundWindow() != bench.Window) continue;
            __atomic_store_n(&bench.PendingReceived, 0, __ATOMIC_RELEASE);
            __atomic_store_n(&bench.PendingPosted, Qpc(), __ATOMIC_RELEASE);
            if (inject)
            {
                INPUT inputs[2] = {};
                inputs[0].type = INPUT_KEYBOARD;
                inputs[0].ki.wVk = VK_F24;
                inputs[1].type = INPUT_KEYBOARD;
                inputs[1].ki.wVk = VK_F24;
                inputs[1].ki.dwFlags = KEYEVENTF_KEYUP;
                if (bench.Calls.SendInput(2, inputs, sizeof(INPUT)) != 2) __atomic_store_n(&bench.PendingPosted, 0, __ATOMIC_RELEASE);
            }
            else if (!bench.Calls.PostMessageW(bench.Window, WM_KEYDOWN, VK_F24, 0))
                __atomic_store_n(&bench.PendingPosted, 0, __ATOMIC_RELEASE);
        }
        return 0;
    }

    void PlayerKey(PlayerInput& keys, WPARAM key, bool down, bool repeat)
    {
        switch (key)
        {
            case 'W': keys.Forward = down; break;
            case 'S': keys.Back = down; break;
            case 'A': keys.Left = down; break;
            case 'D': keys.Right = down; break;
            case 'Q': keys.LeanLeft = down; break;
            case 'E': keys.LeanRight = down; break;
            case VK_SHIFT: keys.Sprint = down; break;
            case VK_SPACE:
                keys.SpaceHeld = down;
                if (down && !repeat) keys.Jump = true;
                break;
            case 'C':
                if (down && repeat) break;
                keys.Crouch = down;
                if (down && keys.Sprint && keys.Forward && !keys.Back) keys.Slide = true;
                break;
            case 'F': if (down && !repeat) keys.Use = true; break;
            case 'R': if (down && !repeat) keys.Reload = true; break;
            case 'V': if (down && !repeat) keys.Jet = true; break;
            case 'H': if (down && !repeat) keys.Heal = true; break;
            case 'G':
                keys.BombHeld = down;
                if (down && !repeat) keys.Bomb = true;
                break;
            case 'M': if (down && !repeat) keys.Map = true; break;
            case VK_TAB: if (down && !repeat) keys.Menu = true; break;
            case 'Z': if (down && !repeat) keys.Prone = true; break;
            case '1': case '2': case '3': case '4': case '5': case '6': case '7':
                if (down && !repeat) keys.Number = static_cast<int32_t>(key - '0');
                break;
        }
    }

    void PlayerMouse(PlayerInput& keys, const RAWMOUSE& m, int width, int height)
    {
        if (m.usFlags & MOUSE_MOVE_ABSOLUTE)
        {
            if (keys.Absolute)
            {
                keys.Dx += (m.lLastX - keys.LastX) * (width / 65535.0f);
                keys.Dy += (m.lLastY - keys.LastY) * (height / 65535.0f);
            }
            keys.LastX = m.lLastX;
            keys.LastY = m.lLastY;
            keys.Absolute = true;
        }
        else
        {
            keys.Absolute = false;
            keys.Dx += static_cast<float>(m.lLastX);
            keys.Dy += static_cast<float>(m.lLastY);
        }
        if (m.usButtonFlags & RI_MOUSE_LEFT_BUTTON_DOWN) keys.Fire = keys.Tap = true;
        if (m.usButtonFlags & RI_MOUSE_RIGHT_BUTTON_DOWN) keys.Cancel = true;
        if (m.usButtonFlags & RI_MOUSE_WHEEL) keys.Wheel = static_cast<SHORT>(m.usButtonData) > 0 ? -1 : 1;
        if (m.usButtonFlags & RI_MOUSE_LEFT_BUTTON_UP) keys.Fire = false;
        if (m.usButtonFlags & RI_MOUSE_RIGHT_BUTTON_DOWN) keys.Aim = true;
        if (m.usButtonFlags & RI_MOUSE_RIGHT_BUTTON_UP) keys.Aim = false;
    }

    #include "PlayPad.h"

    void ReleasePreview(Bench& b)
    {
        __atomic_store_n(&b.Link.Active, 0, __ATOMIC_RELEASE);
        __atomic_store_n(&b.Sounds.Active, 0, __ATOMIC_RELEASE);
        b.Player.Keys = {};
        if (!b.Player.Captured) return;
        b.Player.Captured = false;
        b.Calls.ClipCursor(&b.Player.OriginalClip);
        b.Calls.ShowCursor(TRUE);
    }

    void CapturePreview(Bench& b)
    {
        if (b.Player.Captured || b.Calls.GetForegroundWindow() != b.Window) return;
        RECT bounds = {};
        POINT origin = {};
        if (!b.Calls.GetClientRect(b.Window, &bounds) || !b.Calls.ClientToScreen(b.Window, &origin)
            || !b.Calls.GetClipCursor(&b.Player.OriginalClip)) return;
        bounds.left = origin.x;
        bounds.top = origin.y;
        bounds.right += origin.x;
        bounds.bottom += origin.y;
        if (bounds.right <= bounds.left || bounds.bottom <= bounds.top || !b.Calls.ClipCursor(&bounds)) return;
        b.Player.Captured = true;
        __atomic_store_n(&b.Sounds.Active, 1, __ATOMIC_RELEASE);
        b.Calls.ShowCursor(FALSE);
    }

    #include "PlayFront.h"

    LRESULT CALLBACK WindowProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam)
    {
        Bench* bench = current;
        if (bench)
        {
            if (message == WM_INPUT && (bench->Config.Flags & FlagInteractive)) PadRawInput(*bench, lparam);
            if (message == WM_KEYDOWN && wparam == VK_F24)
            {
                if (__atomic_load_n(&bench->PendingPosted, __ATOMIC_ACQUIRE) != 0 && __atomic_load_n(&bench->PendingReceived, __ATOMIC_ACQUIRE) == 0)
                    __atomic_store_n(&bench->PendingReceived, Qpc(), __ATOMIC_RELEASE);
                return 0;
            }
            if (bench->Config.Flags & FlagInteractive)
            {
                if (message == WM_IME_SETCONTEXT)
                    return bench->Calls.DefWindowProcW(window, message, wparam, 0);
                if (message == WM_IME_STARTCOMPOSITION || message == WM_IME_COMPOSITION ||
                    message == WM_IME_CHAR || message == WM_CHAR) return 0;
                if ((message == WM_KEYDOWN || message == WM_KEYUP) && wparam == VK_PROCESSKEY)
                {
                    decltype(&::MapVirtualKeyW) map = nullptr;
                    if (Resolve(bench->Calls.User32, "MapVirtualKeyW", map))
                        wparam = map((lparam >> 16) & 255, MAPVK_VSC_TO_VK);
                }
            }
            if (bench->Front.Enabled && message != WM_CLOSE)
            {
                LRESULT handled = 0;
                if (FrontMessage(*bench, window, message, wparam, lparam, handled)) return handled;
            }
            else if (bench->Config.Flags == FlagInteractive)
            {
                if (message == WM_KILLFOCUS || message == WM_CLOSE || message == WM_ENTERSIZEMOVE ||
                    (message == WM_ACTIVATEAPP && !wparam) || (message == WM_KEYDOWN && (wparam == VK_TAB || wparam == VK_ESCAPE)))
                    ReleasePreview(*bench);
                if (message == WM_LBUTTONDOWN && !bench->Player.Captured)
                {
                    CapturePreview(*bench);
                    return 0;
                }
                if (!bench->Player.Captured && (message == WM_INPUT || message == WM_SETCURSOR ||
                    (message == WM_KEYDOWN && wparam != VK_ESCAPE)))
                    return bench->Calls.DefWindowProcW(window, message, wparam, lparam);
            }
            if (message == WM_CLOSE) { __atomic_store_n(&bench->Closed, 1, __ATOMIC_RELEASE); return 0; }
            if (message == WM_KILLFOCUS && (bench->Config.Flags & FlagDpc))
            {
                bench->Player.Keys = {};
                __atomic_store_n(&bench->FocusLost, 1, __ATOMIC_RELEASE);
            }
            if ((message == WM_KEYDOWN || message == WM_SYSKEYDOWN) && wparam == VK_ESCAPE) { __atomic_store_n(&bench->Closed, 1, __ATOMIC_RELEASE); return 0; }
            if (bench->Config.Flags & FlagInteractive)
            {
                if (message == WM_KEYDOWN || message == WM_KEYUP)
                    PlayerKey(bench->Player.Keys, wparam, message == WM_KEYDOWN, (lparam & (1LL << 30)) != 0);
                if (message == WM_INPUT && GET_RAWINPUT_CODE_WPARAM(wparam) == RIM_INPUT)
                {
                    RAWINPUT raw = {};
                    UINT bytes = sizeof(raw);
                    if (bench->Calls.GetRawInputData(reinterpret_cast<HRAWINPUT>(lparam), RID_INPUT, &raw, &bytes, sizeof(RAWINPUTHEADER)) == sizeof(raw)
                        && raw.header.dwType == RIM_TYPEMOUSE)
                        PlayerMouse(bench->Player.Keys, raw.data.mouse, bench->Width, bench->Height);
                }
            }
            else if (message == WM_KEYDOWN || message == WM_SYSKEYDOWN || message == WM_LBUTTONDOWN || message == WM_RBUTTONDOWN || message == WM_MBUTTONDOWN
                || message == WM_XBUTTONDOWN || message == WM_MOUSEWHEEL)
            {
                __atomic_store_n(&bench->UserInput, 1, __ATOMIC_RELEASE);
                return 0;
            }
            if (message == WM_SETCURSOR && LOWORD(lparam) == HTCLIENT) return TRUE;
            return bench->Calls.DefWindowProcW(window, message, wparam, lparam);
        }
        return 0;
    }

    int32_t Fail(Bench& bench, int32_t status, int32_t stage, HRESULT hr)
    {
        bench.Outcome->Status = status;
        bench.Outcome->Stage = stage;
        bench.Outcome->Hr = static_cast<uint32_t>(hr);
        return status;
    }

    void BringToFront(Bench& bench)
    {
        if (bench.Calls.SetForegroundWindow(bench.Window)) return;
        HWND foreground = bench.Calls.GetForegroundWindow();
        DWORD foregroundThread = foreground ? bench.Calls.GetWindowThreadProcessId(foreground, nullptr) : 0;
        DWORD self = GetCurrentThreadId();
        bool attached = foregroundThread != 0 && foregroundThread != self && bench.Calls.AttachThreadInput(self, foregroundThread, TRUE);
        bench.Calls.BringWindowToTop(bench.Window);
        bench.Calls.SetForegroundWindow(bench.Window);
        if (attached) bench.Calls.AttachThreadInput(self, foregroundThread, FALSE);
    }

    bool CreateBenchWindow(Bench& bench)
    {
        if (bench.Config.Flags & FlagInteractive)
        {
            HMODULE imm = LoadSystem(L"imm32.dll");
            decltype(&::ImmDisableIME) disable = nullptr;
            if (imm && Resolve(imm, "ImmDisableIME", disable)) disable(GetCurrentThreadId());
            if (imm) FreeLibrary(imm);
            decltype(&::SetThreadDpiAwarenessContext) context = nullptr;
            if (Resolve(bench.Calls.User32, "SetThreadDpiAwarenessContext", context))
                context(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        }
        HMODULE module = nullptr;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, reinterpret_cast<LPCWSTR>(&WindowProc), &module);
        bench.Instance = module;
        WNDCLASSEXW windowClass = {};
        windowClass.cbSize = sizeof(windowClass);
        windowClass.lpfnWndProc = WindowProc;
        windowClass.hInstance = module;
        windowClass.lpszClassName = L"PaviseBench";
        if (bench.Front.Enabled)
        {
            decltype(&::LoadIconW) loadIcon = nullptr;
            if (Resolve(bench.Calls.User32, "LoadIconW", loadIcon)) windowClass.hIcon = windowClass.hIconSm = loadIcon(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(32512));
        }
        if (!bench.Calls.RegisterClassExW(&windowClass)) return false;
        bench.ClassRegistered = true;
        bool hidden = (bench.Config.Flags & FlagHidden) != 0;
        int width = bench.Config.Width, height = bench.Config.Height;
        if (!hidden && (width <= 0 || height <= 0))
        {
            width = bench.Calls.GetSystemMetrics(SM_CXSCREEN);
            height = bench.Calls.GetSystemMetrics(SM_CYSCREEN);
        }
        bool preview = bench.Config.Flags == FlagInteractive;
        if (bench.Front.Enabled)
        {
            width = bench.Calls.GetSystemMetrics(SM_CXSCREEN);
            height = bench.Calls.GetSystemMetrics(SM_CYSCREEN);
            if (width > 2560) { height = height * 2560 / width; width = 2560; }
            width &= ~1;
            height &= ~1;
        }
        else if (preview)
        {
            decltype(&::GetDpiForSystem) getDpi = nullptr;
            int dpi = Resolve(bench.Calls.User32, "GetDpiForSystem", getDpi) ? static_cast<int>(getDpi()) : 96;
            int unit = MaxI(16, MinI(MinI(70, (36 * dpi + 48) / 96), MinI((width - 64) / 16, (height - 120) / 9)));
            width = unit * 16;
            height = unit * 9;
        }
        if (width <= 0 || height <= 0) { width = 1280; height = 720; }
        bench.Width = width;
        bench.Height = height;
        bench.Outcome->Width = width;
        bench.Outcome->Height = height;
        const wchar_t* title = (bench.Config.Flags & FlagDpc) ? L"Pavise DPC" : L"Pavise Bench";
        wchar_t windowed[4] = {};
        int winMode = GetEnvironmentVariableW(L"PAVISE_BENCH_WINDOW", windowed, 4) == 1 ? windowed[0] : 0;
        if (bench.Front.Enabled)
        {
            if (winMode == L'1' || winMode == L'2')
            {
                bool mini = winMode == L'2';
                int sw = bench.Calls.GetSystemMetrics(SM_CXSCREEN), sh = bench.Calls.GetSystemMetrics(SM_CYSCREEN);
                DWORD style = mini ? WS_OVERLAPPEDWINDOW : (WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX);
                int cw = mini ? MaxI(512, MinI(640, sw * 3 / 10)) : (sw * 3 / 4);
                int ch = cw * height / MaxI(1, width);
                RECT frame = { 0, 0, cw, ch };
                bench.Calls.AdjustWindowRect(&frame, style, FALSE);
                int fw = frame.right - frame.left, fh = frame.bottom - frame.top;
                bench.Window = bench.Calls.CreateWindowExW(WS_EX_APPWINDOW, L"PaviseBench", CaptionText(GameName, bench.Language), style,
                    mini ? 80 : (sw - fw) / 2, mini ? 80 : (sh - fh) / 2, fw, fh, nullptr, nullptr, module, nullptr);
                bench.Front.Fullscreen = false;
            }
            else
                bench.Window = bench.Calls.CreateWindowExW(WS_EX_APPWINDOW, L"PaviseBench", CaptionText(GameName, bench.Language), WS_POPUP,
                    0, 0, bench.Calls.GetSystemMetrics(SM_CXSCREEN), bench.Calls.GetSystemMetrics(SM_CYSCREEN), nullptr, nullptr, module, nullptr);
        }
        else if (preview)
        {
            DWORD style = WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
            RECT frame = {0, 0, width, height};
            if (!bench.Calls.AdjustWindowRect(&frame, style, FALSE)) return false;
            bench.Window = bench.Calls.CreateWindowExW(WS_EX_APPWINDOW, L"PaviseBench",
                GameTitle(bench.Language), style,
                CW_USEDEFAULT, CW_USEDEFAULT, frame.right - frame.left, frame.bottom - frame.top, nullptr, nullptr, module, nullptr);
        }
        else bench.Window = bench.Calls.CreateWindowExW(hidden ? WS_EX_TOOLWINDOW : (WS_EX_APPWINDOW | WS_EX_TOPMOST), L"PaviseBench", title, WS_POPUP,
            hidden ? -32000 : 0, hidden ? -32000 : 0, width, height, nullptr, nullptr, module, nullptr);
        if (!bench.Window) return false;
        if (bench.Config.Flags & FlagInteractive)
        {
            HMODULE imm = LoadSystem(L"imm32.dll");
            decltype(&::ImmAssociateContext) detach = nullptr;
            if (imm && Resolve(imm, "ImmAssociateContext", detach)) detach(bench.Window, nullptr);
            if (imm) FreeLibrary(imm);
            RAWINPUTDEVICE mouse = { 1, 2, preview ? 0UL : RIDEV_NOLEGACY, bench.Window };
            if (!bench.Calls.RegisterRawInputDevices(&mouse, 1, sizeof(mouse))) return false;
            RAWINPUTDEVICE pads[2] = { { 1, 5, 0, bench.Window }, { 1, 4, 0, bench.Window } };
            bench.Calls.RegisterRawInputDevices(pads, 2, sizeof(RAWINPUTDEVICE));
        }
        if (bench.Front.Enabled)
        {
            if (winMode == L'2')
                bench.Calls.ShowWindow(bench.Window, SW_SHOWNOACTIVATE);
            else
            {
                if (winMode == L'1') ApplyWindowMode(bench, false);
                bench.Calls.ShowWindow(bench.Window, SW_SHOW);
                BringToFront(bench);
            }
        }
        else if (preview)
        {
            int scale = MinI(2, 1920 / width);
            if (scale > 1)
            {
                bench.Outcome->Width = bench.Width = width * scale;
                bench.Outcome->Height = bench.Height = height * scale;
            }
            bench.Calls.ShowWindow(bench.Window, SW_SHOWNOACTIVATE);
        }
        else if (!hidden)
        {
            bench.Calls.ShowWindow(bench.Window, SW_SHOW);
            BringToFront(bench);
            bench.Calls.ShowCursor(FALSE);
        }
        return true;
    }

    bool CompileShader(Bench& bench, const char* source, size_t length, const char* entry, const char* target, ID3DBlob** blob)
    {
        ID3DBlob* errors = nullptr;
        HRESULT hr = bench.Calls.D3DCompile(source, length, "PaviseBench", nullptr, nullptr, entry, target, D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, blob, &errors);
        SafeRelease(errors);
        if (FAILED(hr)) { Fail(bench, StatusShader, 0, hr); return false; }
        return true;
    }

    bool SelectAdapter(Bench& bench, IDXGIFactory1* factory, IDXGIAdapter1** adapter)
    {
        if (bench.Config.Flags & FlagWarp)
        {
            IDXGIFactory4* factory4 = nullptr;
            if (FAILED(factory->QueryInterface(__uuidof(IDXGIFactory4), reinterpret_cast<void**>(&factory4)))) return false;
            HRESULT hr = factory4->EnumWarpAdapter(__uuidof(IDXGIAdapter1), reinterpret_cast<void**>(adapter));
            SafeRelease(factory4);
            return SUCCEEDED(hr);
        }
        IDXGIFactory6* factory6 = nullptr;
        if (SUCCEEDED(factory->QueryInterface(__uuidof(IDXGIFactory6), reinterpret_cast<void**>(&factory6))))
        {
            for (UINT i = 0;; i++)
            {
                IDXGIAdapter1* next = nullptr;
                if (FAILED(factory6->EnumAdapterByGpuPreference(i, DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, __uuidof(IDXGIAdapter1), reinterpret_cast<void**>(&next)))) break;
                DXGI_ADAPTER_DESC1 description = {};
                next->GetDesc1(&description);
                if ((description.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) == 0) { *adapter = next; break; }
                SafeRelease(next);
            }
            SafeRelease(factory6);
            if (*adapter) return true;
        }
        for (UINT i = 0;; i++)
        {
            IDXGIAdapter1* next = nullptr;
            if (FAILED(factory->EnumAdapters1(i, &next))) break;
            DXGI_ADAPTER_DESC1 description = {};
            next->GetDesc1(&description);
            if ((description.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) == 0) { *adapter = next; return true; }
            SafeRelease(next);
        }
        return false;
    }

    bool CreateDevice(Bench& bench)
    {
        IDXGIFactory1* factory = nullptr;
        HRESULT hr = bench.Calls.CreateDXGIFactory1(__uuidof(IDXGIFactory1), reinterpret_cast<void**>(&factory));
        if (FAILED(hr)) { Fail(bench, StatusDevice, 1, hr); return false; }
        IDXGIAdapter1* adapter = nullptr;
        if (!SelectAdapter(bench, factory, &adapter)) { SafeRelease(factory); Fail(bench, StatusDevice, 2, E_FAIL); return false; }
        DXGI_ADAPTER_DESC1 description = {};
        adapter->GetDesc1(&description);
        for (int i = 0; i < 127 && description.Description[i]; i++) bench.Outcome->Adapter[i] = description.Description[i];
        bench.Outcome->Software = (description.Flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0 ? 1 : 0;
        D3D_FEATURE_LEVEL level;
        hr = bench.Calls.D3D11CreateDevice(adapter, D3D_DRIVER_TYPE_UNKNOWN, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION, &bench.Device, &level, &bench.Context);
        SafeRelease(adapter);
        if (FAILED(hr)) { SafeRelease(factory); Fail(bench, StatusDevice, 3, hr); return false; }
        if ((bench.Config.Flags & FlagUncapped) != 0)
        {
            IDXGIFactory5* factory5 = nullptr;
            BOOL allow = FALSE;
            if (SUCCEEDED(factory->QueryInterface(__uuidof(IDXGIFactory5), reinterpret_cast<void**>(&factory5))))
            {
                if (SUCCEEDED(factory5->CheckFeatureSupport(DXGI_FEATURE_PRESENT_ALLOW_TEARING, &allow, sizeof(allow))) && allow) bench.Tearing = true;
                SafeRelease(factory5);
            }
        }
        bench.Outcome->Tearing = bench.Tearing ? 1 : 0;
        IDXGIFactory2* factory2 = nullptr;
        hr = factory->QueryInterface(__uuidof(IDXGIFactory2), reinterpret_cast<void**>(&factory2));
        if (FAILED(hr)) { SafeRelease(factory); Fail(bench, StatusDevice, 4, hr); return false; }
        DXGI_SWAP_CHAIN_DESC1 chain = {};
        chain.Width = static_cast<UINT>(bench.Width);
        chain.Height = static_cast<UINT>(bench.Height);
        chain.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
        chain.SampleDesc.Count = 1;
        chain.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        chain.BufferCount = 2;
        chain.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        chain.Flags = bench.Tearing ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0;
        hr = factory2->CreateSwapChainForHwnd(bench.Device, bench.Window, &chain, nullptr, nullptr, &bench.Chain);
        if (SUCCEEDED(hr)) factory2->MakeWindowAssociation(bench.Window, DXGI_MWA_NO_ALT_ENTER);
        SafeRelease(factory2);
        SafeRelease(factory);
        if (FAILED(hr)) { Fail(bench, StatusDevice, 5, hr); return false; }
        return true;
    }

    int32_t PushVertex(Vertex* out, int32_t at, Vec p, Vec n)
    {
        out[at].X = p.X; out[at].Y = p.Y; out[at].Z = p.Z;
        out[at].Nx = n.X; out[at].Ny = n.Y; out[at].Nz = n.Z;
        return at + 1;
    }

    int32_t PushTriangle(Vertex* out, int32_t at, Vec a, Vec b, Vec c, Vec n)
    {
        at = PushVertex(out, at, a, n);
        at = PushVertex(out, at, b, n);
        return PushVertex(out, at, c, n);
    }

    int32_t PushFacing(Vertex* out, int32_t at, Vec a, Vec b, Vec c, Vec na, Vec nb, Vec nc)
    {
        if (Dot(Cross(Sub(b, a), Sub(c, a)), Add(Add(na, nb), nc)) < 0) { Vec t = b; b = c; c = t; Vec u = nb; nb = nc; nc = u; }
        at = PushVertex(out, at, a, na);
        at = PushVertex(out, at, b, nb);
        return PushVertex(out, at, c, nc);
    }

    int32_t Lathe(Vertex* out, int32_t at, const float (*profile)[2], int32_t count, int32_t sides, bool caps)
    {
        for (int32_t k = 0; k + 1 < count; k++)
        {
            float r0 = profile[k][0], y0 = profile[k][1], r1 = profile[k + 1][0], y1 = profile[k + 1][1];
            auto slope = [&](int32_t j) {
                int32_t a = MaxI(j - 1, 0), b = MinI(j + 1, count - 1);
                float dr = profile[b][0] - profile[a][0], dy = profile[b][1] - profile[a][1];
                return Normalize(V(dy, -dr, 0));
            };
            Vec s0 = slope(k), s1 = slope(k + 1);
            for (int32_t i = 0; i < sides; i++)
            {
                float a0 = i * (2 * Pi / sides), a1 = (i + 1) * (2 * Pi / sides);
                Vec d0 = V(Cos(a0), 0, Sin(a0)), d1 = V(Cos(a1), 0, Sin(a1));
                Vec p00 = V(d0.X * r0, y0, d0.Z * r0), p01 = V(d1.X * r0, y0, d1.Z * r0), p10 = V(d0.X * r1, y1, d0.Z * r1), p11 = V(d1.X * r1, y1, d1.Z * r1);
                Vec n00 = Normalize(V(d0.X * s0.X, s0.Y, d0.Z * s0.X)), n01 = Normalize(V(d1.X * s0.X, s0.Y, d1.Z * s0.X));
                Vec n10 = Normalize(V(d0.X * s1.X, s1.Y, d0.Z * s1.X)), n11 = Normalize(V(d1.X * s1.X, s1.Y, d1.Z * s1.X));
                if (r0 > 1e-4f) at = PushFacing(out, at, p00, p01, p11, n00, n01, n11);
                if (r1 > 1e-4f) at = PushFacing(out, at, p00, p11, p10, n00, n11, n10);
                if (caps && k == 0 && r0 > 1e-4f) at = PushFacing(out, at, V(0, y0, 0), p01, p00, V(0, -1, 0), V(0, -1, 0), V(0, -1, 0));
                if (caps && k + 2 == count && r1 > 1e-4f) at = PushFacing(out, at, V(0, y1, 0), p10, p11, V(0, 1, 0), V(0, 1, 0), V(0, 1, 0));
            }
        }
        return at;
    }

    float MeshHash(int32_t a, int32_t b)
    {
        uint32_t h = static_cast<uint32_t>(a) * 374761393u + static_cast<uint32_t>(b) * 668265263u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return static_cast<float>((h ^ (h >> 16)) & 0xffff) / 65535.0f;
    }

    int32_t BuildSmoothMeshes(Bench& bench, Vertex* out, int32_t at)
    {
        bench.Meshes[MeshRounded].First = static_cast<UINT>(at);
        {
            const float r = 0.08f;
            const float grid[8] = { -0.5f, -0.5f + r * 0.3f, -0.5f + r * 0.7f, -0.5f + r, 0.5f - r, 0.5f - r * 0.7f, 0.5f - r * 0.3f, 0.5f };
            static const float faces[6][3] = { { 1, 0, 0 }, { -1, 0, 0 }, { 0, 1, 0 }, { 0, -1, 0 }, { 0, 0, 1 }, { 0, 0, -1 } };
            auto project = [&](Vec p, Vec& n) {
                Vec inner = V(Clamp(p.X, -0.5f + r, 0.5f - r), Clamp(p.Y, -0.5f + r, 0.5f - r), Clamp(p.Z, -0.5f + r, 0.5f - r));
                Vec d = Sub(p, inner);
                n = Normalize(d);
                return Mad(inner, n, r);
            };
            for (int f = 0; f < 6; f++)
            {
                Vec n{ faces[f][0], faces[f][1], faces[f][2] };
                Vec u = Abs(n.Y) > 0.5f ? V(1, 0, 0) : V(0, 1, 0);
                Vec v = Cross(n, u);
                for (int j = 0; j < 7; j++)
                    for (int i = 0; i < 7; i++)
                    {
                        Vec c[4], cn[4];
                        float us[4] = { grid[i], grid[i + 1], grid[i + 1], grid[i] }, vs[4] = { grid[j], grid[j], grid[j + 1], grid[j + 1] };
                        for (int k = 0; k < 4; k++) c[k] = project(Add(Add(Mul(n, 0.5f), Mul(u, us[k])), Mul(v, vs[k])), cn[k]);
                        at = PushFacing(out, at, c[0], c[1], c[2], cn[0], cn[1], cn[2]);
                        at = PushFacing(out, at, c[0], c[2], c[3], cn[0], cn[2], cn[3]);
                    }
            }
        }
        bench.Meshes[MeshRounded].Count = static_cast<UINT>(at) - bench.Meshes[MeshRounded].First;
        bench.Meshes[MeshCapsule].First = static_cast<UINT>(at);
        {
            float profile[18][2];
            int32_t n = 0;
            for (int k = 0; k <= 8; k++) { float a = -Pi * 0.5f + k * (Pi * 0.5f / 8); profile[n][0] = Cos(a) * 0.5f; profile[n][1] = -0.25f + Sin(a) * 0.25f; n++; }
            for (int k = 0; k <= 8; k++) { float a = k * (Pi * 0.5f / 8); profile[n][0] = Cos(a) * 0.5f; profile[n][1] = 0.25f + Sin(a) * 0.25f; n++; }
            at = Lathe(out, at, profile, n, 20, false);
        }
        bench.Meshes[MeshCapsule].Count = static_cast<UINT>(at) - bench.Meshes[MeshCapsule].First;
        bench.Meshes[MeshTaper].First = static_cast<UINT>(at);
        {
            const float profile[4][2] = { { 0.5f, -0.5f }, { 0.47f, -0.2f }, { 0.42f, 0.2f }, { 0.38f, 0.5f } };
            at = Lathe(out, at, profile, 4, 16, true);
        }
        bench.Meshes[MeshTaper].Count = static_cast<UINT>(at) - bench.Meshes[MeshTaper].First;
        bench.Meshes[MeshRock].First = static_cast<UINT>(at);
        {
            const int rings = 9, sides = 13;
            auto point = [&](int r, int i) {
                int ii = i % sides;
                float v = r * (Pi / rings), a = ii * (2 * Pi / sides);
                float k = (r == 0 || r == rings) ? 0.5f : 0.38f + MeshHash(r, ii) * 0.2f;
                float flatten = v > Pi * 0.62f ? 0.7f : 1.0f;
                return V(Sin(v) * Cos(a) * k, Cos(v) * 0.5f * flatten, Sin(v) * Sin(a) * k);
            };
            for (int r = 0; r < rings; r++)
                for (int i = 0; i < sides; i++)
                {
                    Vec p00 = point(r, i), p01 = point(r, i + 1), p10 = point(r + 1, i), p11 = point(r + 1, i + 1);
                    Vec n1 = Normalize(Cross(Sub(p11, p00), Sub(p10, p00)));
                    if (Dot(n1, Add(p00, p11)) < 0) n1 = Mul(n1, -1);
                    Vec n2 = Normalize(Cross(Sub(p01, p00), Sub(p11, p00)));
                    if (Dot(n2, Add(p00, p11)) < 0) n2 = Mul(n2, -1);
                    Vec s1 = Normalize(Add(n1, Mul(Normalize(Add(Add(p00, p11), p10)), 0.6f))), s2 = Normalize(Add(n2, Mul(Normalize(Add(Add(p00, p01), p11)), 0.6f)));
                    if (r != rings - 1) at = PushFacing(out, at, p00, p11, p10, s1, s1, s1);
                    if (r != 0) at = PushFacing(out, at, p00, p01, p11, s2, s2, s2);
                }
        }
        bench.Meshes[MeshRock].Count = static_cast<UINT>(at) - bench.Meshes[MeshRock].First;
        bench.Meshes[MeshFrond].First = static_cast<UINT>(at);
        {
            auto spine = [&](float t) { return V(0, 0.16f * t - 0.6f * t * t, t); };
            auto quad = [&](Vec a, Vec b2, Vec c, Vec d) {
                Vec n = Normalize(Cross(Sub(b2, a), Sub(d, a)));
                if (n.Y < 0) n = Mul(n, -1);
                Vec m = Mul(n, -1);
                at = PushFacing(out, at, a, b2, c, n, n, n); at = PushFacing(out, at, a, c, d, n, n, n);
                at = PushFacing(out, at, a, c, b2, m, m, m); at = PushFacing(out, at, a, d, c, m, m, m);
            };
            for (int k = 0; k < 10; k++)
            {
                float t0 = k / 10.0f, t1 = (k + 1) / 10.0f;
                Vec c0 = spine(t0), c1 = spine(t1);
                float w0 = 0.012f * (1 - t0) + 0.003f, w1 = 0.012f * (1 - t1) + 0.003f;
                quad(Add(c0, V(-w0, 0, 0)), Add(c0, V(w0, 0, 0)), Add(c1, V(w1, 0, 0)), Add(c1, V(-w1, 0, 0)));
            }
            const int pairs = 22;
            for (int k = 0; k < pairs; k++)
            {
                float t = 0.08f + 0.9f * k / pairs;
                Vec c = spine(t), c2 = spine(Min(1.0f, t + 0.02f));
                Vec along = Normalize(Sub(c2, c));
                float len = 0.07f + 0.2f * Sin(Pi * Min(1.0f, t * 1.05f));
                float width = 0.018f + 0.012f * Sin(Pi * t);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vec dir = Normalize(Add(Add(V(side * 1.0f, -0.55f - t * 0.3f, 0), Mul(along, 0.55f)), V(0, 0, 0)));
                    Vec tip = Mad(c, dir, len);
                    Vec mid = Mad(c, dir, len * 0.45f);
                    Vec w = Mul(along, width);
                    quad(Sub(c, Mul(w, 0.3f)), Add(c, Mul(w, 0.3f)), Add(mid, w), Sub(mid, w));
                    Vec n = Normalize(Cross(Sub(tip, mid), w));
                    if (n.Y < 0) n = Mul(n, -1);
                    Vec m = Mul(n, -1);
                    at = PushFacing(out, at, Sub(mid, w), Add(mid, w), tip, n, n, n);
                    at = PushFacing(out, at, Sub(mid, w), tip, Add(mid, w), m, m, m);
                }
            }
        }
        bench.Meshes[MeshFrond].Count = static_cast<UINT>(at) - bench.Meshes[MeshFrond].First;
        bench.Meshes[MeshPlane].First = static_cast<UINT>(at);
        at = PushFacing(out, at, V(-0.5f, 0, -0.5f), V(0.5f, 0, 0.5f), V(0.5f, 0, -0.5f), V(0, 1, 0), V(0, 1, 0), V(0, 1, 0));
        at = PushFacing(out, at, V(-0.5f, 0, -0.5f), V(-0.5f, 0, 0.5f), V(0.5f, 0, 0.5f), V(0, 1, 0), V(0, 1, 0), V(0, 1, 0));
        bench.Meshes[MeshPlane].Count = static_cast<UINT>(at) - bench.Meshes[MeshPlane].First;
        return at;
    }

    int32_t BuildMeshes(Bench& bench, Vertex* out)
    {
        int32_t at = 0;
        bench.Meshes[MeshCube].First = 0;
        static const float faces[6][3] = { { 1, 0, 0 }, { -1, 0, 0 }, { 0, 1, 0 }, { 0, -1, 0 }, { 0, 0, 1 }, { 0, 0, -1 } };
        for (int f = 0; f < 6; f++)
        {
            Vec n{ faces[f][0], faces[f][1], faces[f][2] };
            Vec u = Abs(n.Y) > 0.5f ? V(1, 0, 0) : V(0, 1, 0);
            Vec v = Cross(n, u);
            Vec c[4];
            for (int k = 0; k < 4; k++)
            {
                float su = (k == 1 || k == 2) ? 0.5f : -0.5f, sv = k >= 2 ? 0.5f : -0.5f;
                c[k] = Add(Add(Mul(n, 0.5f), Mul(u, su)), Mul(v, sv));
            }
            if (Dot(Cross(Sub(c[1], c[0]), Sub(c[2], c[0])), n) < 0) { Vec t = c[1]; c[1] = c[3]; c[3] = t; }
            at = PushTriangle(out, at, c[0], c[1], c[2], n);
            at = PushTriangle(out, at, c[0], c[2], c[3], n);
        }
        bench.Meshes[MeshCube].Count = static_cast<UINT>(at);
        const int sides = 24;
        bench.Meshes[MeshCylinder].First = static_cast<UINT>(at);
        for (int i = 0; i < sides; i++)
        {
            float a0 = i * (2 * Pi / sides), a1 = (i + 1) * (2 * Pi / sides);
            Vec p0 = V(Cos(a0) * 0.5f, 0, Sin(a0) * 0.5f), p1 = V(Cos(a1) * 0.5f, 0, Sin(a1) * 0.5f);
            Vec n = Normalize(Add(p0, p1));
            Vec b0 = Add(p0, V(0, -0.5f, 0)), b1 = Add(p1, V(0, -0.5f, 0)), t0 = Add(p0, V(0, 0.5f, 0)), t1 = Add(p1, V(0, 0.5f, 0));
            at = PushTriangle(out, at, b0, t0, t1, n);
            at = PushTriangle(out, at, b0, t1, b1, n);
            at = PushTriangle(out, at, V(0, 0.5f, 0), t1, t0, V(0, 1, 0));
            at = PushTriangle(out, at, V(0, -0.5f, 0), b0, b1, V(0, -1, 0));
        }
        bench.Meshes[MeshCylinder].Count = static_cast<UINT>(at) - bench.Meshes[MeshCylinder].First;
        bench.Meshes[MeshCone].First = static_cast<UINT>(at);
        for (int i = 0; i < sides; i++)
        {
            float a0 = i * (2 * Pi / sides), a1 = (i + 1) * (2 * Pi / sides);
            Vec b0 = V(Cos(a0) * 0.5f, -0.5f, Sin(a0) * 0.5f), b1 = V(Cos(a1) * 0.5f, -0.5f, Sin(a1) * 0.5f);
            Vec apex = V(0, 0.5f, 0);
            Vec n = Normalize(Add(Normalize(V(b0.X + b1.X, 0, b0.Z + b1.Z)), V(0, 0.5f, 0)));
            at = PushTriangle(out, at, b0, apex, b1, n);
            at = PushTriangle(out, at, V(0, -0.5f, 0), b0, b1, V(0, -1, 0));
        }
        bench.Meshes[MeshCone].Count = static_cast<UINT>(at) - bench.Meshes[MeshCone].First;
        bench.Meshes[MeshSphere].First = static_cast<UINT>(at);
        const int rings = 16;
        for (int r = 0; r < rings; r++)
            for (int i = 0; i < sides; i++)
            {
                float v0 = r * (Pi / rings), v1 = (r + 1) * (Pi / rings);
                float a0 = i * (2 * Pi / sides), a1 = (i + 1) * (2 * Pi / sides);
                Vec p00 = V(Sin(v0) * Cos(a0), Cos(v0), Sin(v0) * Sin(a0)), p01 = V(Sin(v0) * Cos(a1), Cos(v0), Sin(v0) * Sin(a1));
                Vec p10 = V(Sin(v1) * Cos(a0), Cos(v1), Sin(v1) * Sin(a0)), p11 = V(Sin(v1) * Cos(a1), Cos(v1), Sin(v1) * Sin(a1));
                Vec q00 = Mul(p00, 0.5f), q01 = Mul(p01, 0.5f), q10 = Mul(p10, 0.5f), q11 = Mul(p11, 0.5f);
                at = PushVertex(out, at, q00, p00); at = PushVertex(out, at, q11, p11); at = PushVertex(out, at, q10, p10);
                at = PushVertex(out, at, q00, p00); at = PushVertex(out, at, q01, p01); at = PushVertex(out, at, q11, p11);
            }
        bench.Meshes[MeshSphere].Count = static_cast<UINT>(at) - bench.Meshes[MeshSphere].First;
        return BuildSmoothMeshes(bench, out, at);
    }

    const int32_t TerrainVertices = TerrainChunks * TerrainChunks * (16 * 16 * 6 + 16 * 48 + 8 * 8 * 6 + 8 * 48 + 4 * 4 * 6 + 4 * 48);
    static_assert(ChunkCells == 16, "terrain vertex budget");

    const int32_t SeaCells = 240;
    const float SeaHalf = 960.0f, SeaFar = 9000.0f;
    const int32_t SeaVertices = SeaCells * SeaCells * 6 + 4 * 6;

    int32_t BuildSeaMesh(Bench& bench, Vertex* out, int32_t at)
    {
        MeshRange& range = bench.Meshes[MeshSea];
        range.First = static_cast<UINT>(at);
        float step = 2 * SeaHalf / SeaCells;
        auto vertex = [&](float x, float z) {
            float depth = Clamp(-IslandHeight(x, z), -3.0f, 60.0f);
            at = PushVertex(out, at, V(x, 0, z), V(depth, 1, 0));
        };
        for (int32_t k = 0; k < SeaCells; k++)
            for (int32_t i = 0; i < SeaCells; i++)
            {
                float x0 = -SeaHalf + i * step, z0 = -SeaHalf + k * step, x1 = x0 + step, z1 = z0 + step;
                vertex(x0, z0); vertex(x1, z1); vertex(x1, z0);
                vertex(x0, z0); vertex(x0, z1); vertex(x1, z1);
            }
        auto ring = [&](float x, float z) { at = PushVertex(out, at, V(x, 0, z), V(60, 1, 0)); };
        const float H = SeaHalf, F = SeaFar;
        ring(-F, -F); ring(F, -H); ring(F, -F); ring(-F, -F); ring(-F, -H); ring(F, -H);
        ring(-F, H); ring(F, F); ring(F, H); ring(-F, H); ring(-F, F); ring(F, F);
        ring(-F, -H); ring(-H, H); ring(-H, -H); ring(-F, -H); ring(-F, H); ring(-H, H);
        ring(H, -H); ring(F, H); ring(F, -H); ring(H, -H); ring(H, H); ring(F, H);
        range.Count = static_cast<UINT>(at) - range.First;
        return at;
    }

    int32_t BuildTerrainMeshes(Bench& bench, Vertex* out, int32_t at)
    {
        const float* t = bench.Fps->Terrain;
        auto height = [&](int32_t x, int32_t z) { return t[MinI(MaxI(z, 0), TerrainCells) * TerrainSide + MinI(MaxI(x, 0), TerrainCells)]; };
        auto normal = [&](int32_t x, int32_t z)
        {
            return Normalize(V((height(x - 1, z) - height(x + 1, z)) / (2 * TerrainStep), 1, (height(x, z - 1) - height(x, z + 1)) / (2 * TerrainStep)));
        };
        for (int32_t cz = 0; cz < TerrainChunks; cz++)
            for (int32_t cx = 0; cx < TerrainChunks; cx++)
            {
                float centerX = -WorldHalf + (cx + 0.5f) * ChunkSize, centerZ = -WorldHalf + (cz + 0.5f) * ChunkSize;
                for (int32_t lod = 0; lod < TerrainLods; lod++)
                {
                    int32_t stride = 1 << lod, cells = ChunkCells >> lod;
                    MeshRange& range = bench.Meshes[MeshTerrain + (cz * TerrainChunks + cx) * TerrainLods + lod];
                    range.First = static_cast<UINT>(at);
                    auto vertex = [&](int32_t i, int32_t k, float drop)
                    {
                        int32_t gx = cx * ChunkCells + i * stride, gz = cz * ChunkCells + k * stride;
                        Vec p = V(-WorldHalf + gx * TerrainStep - centerX, height(gx, gz) - drop, -WorldHalf + gz * TerrainStep - centerZ);
                        at = PushVertex(out, at, p, normal(gx, gz));
                    };
                    for (int32_t k = 0; k < cells; k++)
                        for (int32_t i = 0; i < cells; i++)
                        {
                            vertex(i, k, 0); vertex(i + 1, k + 1, 0); vertex(i + 1, k, 0);
                            vertex(i, k, 0); vertex(i, k + 1, 0); vertex(i + 1, k + 1, 0);
                        }
                    for (int32_t edge = 0; edge < 4; edge++)
                        for (int32_t n = 0; n < cells; n++)
                        {
                            int32_t i0 = edge == 0 ? n : edge == 1 ? cells : edge == 2 ? n + 1 : 0;
                            int32_t k0 = edge == 0 ? 0 : edge == 1 ? n : edge == 2 ? cells : n + 1;
                            int32_t i1 = edge == 0 ? n + 1 : edge == 1 ? cells : edge == 2 ? n : 0;
                            int32_t k1 = edge == 0 ? 0 : edge == 1 ? n + 1 : edge == 2 ? cells : n;
                            vertex(i0, k0, 0); vertex(i1, k1, 0); vertex(i1, k1, 4);
                            vertex(i0, k0, 0); vertex(i1, k1, 4); vertex(i0, k0, 4);
                            vertex(i0, k0, 0); vertex(i1, k1, 4); vertex(i1, k1, 0);
                            vertex(i0, k0, 0); vertex(i0, k0, 4); vertex(i1, k1, 4);
                        }
                    range.Count = static_cast<UINT>(at) - range.First;
                }
            }
        return at;
    }

    bool CreateBuffer(Bench& bench, UINT bytes, D3D11_USAGE usage, UINT bind, const void* data, ID3D11Buffer** buffer)
    {
        D3D11_BUFFER_DESC desc = {};
        desc.ByteWidth = bytes;
        desc.Usage = usage;
        desc.BindFlags = bind;
        desc.CPUAccessFlags = usage == D3D11_USAGE_DYNAMIC ? D3D11_CPU_ACCESS_WRITE : 0;
        D3D11_SUBRESOURCE_DATA initial = {};
        initial.pSysMem = data;
        return SUCCEEDED(bench.Device->CreateBuffer(&desc, data ? &initial : nullptr, buffer));
    }

    bool CreateResources(Bench& bench)
    {
        ID3D11Device* device = bench.Device;
        ID3D11Texture2D* back = nullptr;
        HRESULT hr = bench.Chain->GetBuffer(0, __uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&back));
        if (SUCCEEDED(hr)) hr = device->CreateRenderTargetView(back, nullptr, &bench.BackTarget);
        SafeRelease(back);
        if (FAILED(hr)) { Fail(bench, StatusDevice, 6, hr); return false; }
        if ((bench.Config.Flags & FlagInteractive) && !(bench.Config.Flags & FlagHidden))
        {
            float clear[4] = { 0.012f, 0.022f, 0.032f, 1 };
            bench.Context->ClearRenderTargetView(bench.BackTarget, clear);
            bench.Chain->Present(0, 0);
        }
        D3D11_TEXTURE2D_DESC scene = {};
        scene.Width = static_cast<UINT>(bench.Width);
        scene.Height = static_cast<UINT>(bench.Height);
        scene.MipLevels = 0;
        scene.ArraySize = 1;
        scene.Format = DXGI_FORMAT_R16G16B16A16_FLOAT;
        scene.SampleDesc.Count = 1;
        scene.BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE;
        scene.MiscFlags = D3D11_RESOURCE_MISC_GENERATE_MIPS;
        hr = device->CreateTexture2D(&scene, nullptr, &bench.SceneTexture);
        UINT samples = 1, levels = 0;
        if (SUCCEEDED(hr) && (bench.Config.Flags & FlagInteractive)
            && SUCCEEDED(device->CheckMultisampleQualityLevels(DXGI_FORMAT_R16G16B16A16_FLOAT, 4, &levels)) && levels > 0
            && SUCCEEDED(device->CheckMultisampleQualityLevels(DXGI_FORMAT_D32_FLOAT, 4, &levels)) && levels > 0)
        {
            D3D11_TEXTURE2D_DESC msaa = scene;
            msaa.MipLevels = 1;
            msaa.SampleDesc.Count = 4;
            msaa.BindFlags = D3D11_BIND_RENDER_TARGET;
            msaa.MiscFlags = 0;
            if (SUCCEEDED(device->CreateTexture2D(&msaa, nullptr, &bench.SceneMsaa))) samples = 4;
        }
        if (SUCCEEDED(hr)) hr = device->CreateRenderTargetView(bench.SceneMsaa ? bench.SceneMsaa : bench.SceneTexture, nullptr, &bench.SceneTarget);
        if (SUCCEEDED(hr)) hr = device->CreateShaderResourceView(bench.SceneTexture, nullptr, &bench.SceneView);
        if (FAILED(hr)) { Fail(bench, StatusDevice, 7, hr); return false; }
        D3D11_TEXTURE2D_DESC depth = {};
        depth.Width = scene.Width;
        depth.Height = scene.Height;
        depth.MipLevels = 1;
        depth.ArraySize = 1;
        depth.Format = DXGI_FORMAT_D32_FLOAT;
        depth.SampleDesc.Count = samples;
        depth.BindFlags = D3D11_BIND_DEPTH_STENCIL;
        hr = device->CreateTexture2D(&depth, nullptr, &bench.Depth);
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilView(bench.Depth, nullptr, &bench.DepthView);
        if (FAILED(hr)) { Fail(bench, StatusDevice, 8, hr); return false; }

        ID3DBlob* sceneVs = nullptr; ID3DBlob* scenePs = nullptr; ID3DBlob* fxWorld = nullptr; ID3DBlob* fxScreen = nullptr;
        ID3DBlob* fxPs = nullptr; ID3DBlob* fxWorldPs = nullptr; ID3DBlob* postVs = nullptr; ID3DBlob* postPs = nullptr;
        bool compiled = CompileShader(bench, SceneShader, sizeof(SceneShader) - 1, "VS", "vs_5_0", &sceneVs)
            && CompileShader(bench, SceneShader, sizeof(SceneShader) - 1, "PS", "ps_5_0", &scenePs)
            && CompileShader(bench, FxShader, sizeof(FxShader) - 1, "VSWorld", "vs_5_0", &fxWorld)
            && CompileShader(bench, FxShader, sizeof(FxShader) - 1, "VSScreen", "vs_5_0", &fxScreen)
            && CompileShader(bench, FxShader, sizeof(FxShader) - 1, "PSFx", "ps_5_0", &fxPs)
            && CompileShader(bench, FxShader, sizeof(FxShader) - 1, "PSFxWorld", "ps_5_0", &fxWorldPs)
            && CompileShader(bench, PostShader, sizeof(PostShader) - 1, "VSPost", "vs_5_0", &postVs)
            && CompileShader(bench, PostShader, sizeof(PostShader) - 1, "PSPost", "ps_5_0", &postPs);
        hr = compiled ? S_OK : E_FAIL;
        if (SUCCEEDED(hr)) hr = device->CreateVertexShader(sceneVs->GetBufferPointer(), sceneVs->GetBufferSize(), nullptr, &bench.SceneVs);
        if (SUCCEEDED(hr)) hr = device->CreatePixelShader(scenePs->GetBufferPointer(), scenePs->GetBufferSize(), nullptr, &bench.ScenePs);
        if (SUCCEEDED(hr)) hr = device->CreateVertexShader(fxWorld->GetBufferPointer(), fxWorld->GetBufferSize(), nullptr, &bench.FxWorldVs);
        if (SUCCEEDED(hr)) hr = device->CreateVertexShader(fxScreen->GetBufferPointer(), fxScreen->GetBufferSize(), nullptr, &bench.FxScreenVs);
        if (SUCCEEDED(hr)) hr = device->CreatePixelShader(fxPs->GetBufferPointer(), fxPs->GetBufferSize(), nullptr, &bench.FxPs);
        if (SUCCEEDED(hr)) hr = device->CreatePixelShader(fxWorldPs->GetBufferPointer(), fxWorldPs->GetBufferSize(), nullptr, &bench.FxWorldPs);
        if (SUCCEEDED(hr)) hr = device->CreateVertexShader(postVs->GetBufferPointer(), postVs->GetBufferSize(), nullptr, &bench.PostVs);
        if (SUCCEEDED(hr)) hr = device->CreatePixelShader(postPs->GetBufferPointer(), postPs->GetBufferSize(), nullptr, &bench.PostPs);
        D3D11_INPUT_ELEMENT_DESC sceneElements[2] = {
            { "POSITION", 0, DXGI_FORMAT_R32G32B32_FLOAT, 0, 0, D3D11_INPUT_PER_VERTEX_DATA, 0 },
            { "NORMAL", 0, DXGI_FORMAT_R32G32B32_FLOAT, 0, 12, D3D11_INPUT_PER_VERTEX_DATA, 0 }
        };
        D3D11_INPUT_ELEMENT_DESC fxElements[2] = {
            { "POSITION", 0, DXGI_FORMAT_R32G32B32_FLOAT, 0, 0, D3D11_INPUT_PER_VERTEX_DATA, 0 },
            { "COLOR", 0, DXGI_FORMAT_R32G32B32A32_FLOAT, 0, 12, D3D11_INPUT_PER_VERTEX_DATA, 0 }
        };
        if (SUCCEEDED(hr)) hr = device->CreateInputLayout(sceneElements, 2, sceneVs->GetBufferPointer(), sceneVs->GetBufferSize(), &bench.SceneLayout);
        if (SUCCEEDED(hr)) hr = device->CreateInputLayout(fxElements, 2, fxWorld->GetBufferPointer(), fxWorld->GetBufferSize(), &bench.FxLayout);
        SafeRelease(sceneVs); SafeRelease(scenePs); SafeRelease(fxWorld); SafeRelease(fxScreen); SafeRelease(fxPs); SafeRelease(fxWorldPs); SafeRelease(postVs); SafeRelease(postPs);
        if (FAILED(hr)) { if (compiled) Fail(bench, StatusShader, 1, hr); return false; }

        bool terrain = bench.Fps && bench.Fps->Terrain;
        Vertex* meshes = AllocateArray<Vertex>(32768 + (terrain ? TerrainVertices : 0) + SeaVertices);
        if (!meshes) { Fail(bench, StatusMemory, 3, E_OUTOFMEMORY); return false; }
        int32_t meshCount = BuildMeshes(bench, meshes);
        if (terrain) meshCount = BuildTerrainMeshes(bench, meshes, meshCount);
        meshCount = BuildSeaMesh(bench, meshes, meshCount);
        bool ok = CreateBuffer(bench, static_cast<UINT>(sizeof(Vertex) * meshCount), D3D11_USAGE_IMMUTABLE, D3D11_BIND_VERTEX_BUFFER, meshes, &bench.MeshBuffer);
        Release(meshes);
        ok = ok && CreateBuffer(bench, static_cast<UINT>(sizeof(FxVertex) * bench.FxCapacity), D3D11_USAGE_DYNAMIC, D3D11_BIND_VERTEX_BUFFER, nullptr, &bench.FxBuffer)
            && CreateBuffer(bench, static_cast<UINT>(sizeof(FxVertex) * bench.HudCapacity), D3D11_USAGE_DYNAMIC, D3D11_BIND_VERTEX_BUFFER, nullptr, &bench.HudBuffer)
            && CreateBuffer(bench, sizeof(FrameConstants), D3D11_USAGE_DYNAMIC, D3D11_BIND_CONSTANT_BUFFER, nullptr, &bench.FrameBuffer)
            && CreateBuffer(bench, sizeof(ObjectConstants), D3D11_USAGE_DYNAMIC, D3D11_BIND_CONSTANT_BUFFER, nullptr, &bench.ObjectBuffer);
        if (!ok) { Fail(bench, StatusDevice, 9, E_FAIL); return false; }

        FillStream(bench);
        D3D11_TEXTURE2D_DESC texture = {};
        texture.Width = StreamSize;
        texture.Height = StreamSize;
        texture.MipLevels = 1;
        texture.ArraySize = 1;
        texture.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
        texture.SampleDesc.Count = 1;
        texture.Usage = D3D11_USAGE_DEFAULT;
        texture.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        D3D11_SUBRESOURCE_DATA texels = {};
        texels.pSysMem = bench.Texels;
        texels.SysMemPitch = StreamSize * 4;
        hr = device->CreateTexture2D(&texture, &texels, &bench.Material);
        if (SUCCEEDED(hr)) hr = device->CreateShaderResourceView(bench.Material, nullptr, &bench.MaterialView);
        D3D11_SAMPLER_DESC sampler = {};
        sampler.Filter = D3D11_FILTER_ANISOTROPIC;
        sampler.AddressU = sampler.AddressV = sampler.AddressW = D3D11_TEXTURE_ADDRESS_WRAP;
        sampler.MaxLOD = D3D11_FLOAT32_MAX;
        sampler.MaxAnisotropy = 16;
        sampler.MipLODBias = -0.32f;
        sampler.ComparisonFunc = D3D11_COMPARISON_NEVER;
        if (SUCCEEDED(hr)) hr = device->CreateSamplerState(&sampler, &bench.WrapSampler);
        sampler.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
        sampler.MaxAnisotropy = 1;
        sampler.MipLODBias = 0;
        sampler.AddressU = sampler.AddressV = sampler.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        if (SUCCEEDED(hr)) hr = device->CreateSamplerState(&sampler, &bench.ClampSampler);
        D3D11_SAMPLER_DESC compare = {};
        compare.Filter = D3D11_FILTER_COMPARISON_MIN_MAG_LINEAR_MIP_POINT;
        compare.AddressU = compare.AddressV = compare.AddressW = D3D11_TEXTURE_ADDRESS_BORDER;
        compare.BorderColor[0] = compare.BorderColor[1] = compare.BorderColor[2] = compare.BorderColor[3] = 1;
        compare.ComparisonFunc = D3D11_COMPARISON_LESS_EQUAL;
        compare.MaxLOD = D3D11_FLOAT32_MAX;
        if (SUCCEEDED(hr)) hr = device->CreateSamplerState(&compare, &bench.ShadowSampler);
        D3D11_TEXTURE2D_DESC shadow = {};
        shadow.Width = static_cast<UINT>(bench.ShadowSize * bench.Cascades);
        shadow.Height = static_cast<UINT>(bench.ShadowSize);
        shadow.MipLevels = 1;
        shadow.ArraySize = 1;
        shadow.Format = DXGI_FORMAT_R32_TYPELESS;
        shadow.SampleDesc.Count = 1;
        shadow.BindFlags = D3D11_BIND_DEPTH_STENCIL | D3D11_BIND_SHADER_RESOURCE;
        if (SUCCEEDED(hr)) hr = device->CreateTexture2D(&shadow, nullptr, &bench.ShadowTexture);
        D3D11_DEPTH_STENCIL_VIEW_DESC shadowTarget = {};
        shadowTarget.Format = DXGI_FORMAT_D32_FLOAT;
        shadowTarget.ViewDimension = D3D11_DSV_DIMENSION_TEXTURE2D;
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilView(bench.ShadowTexture, &shadowTarget, &bench.ShadowTarget);
        D3D11_SHADER_RESOURCE_VIEW_DESC shadowView = {};
        shadowView.Format = DXGI_FORMAT_R32_FLOAT;
        shadowView.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
        shadowView.Texture2D.MipLevels = 1;
        if (SUCCEEDED(hr)) hr = device->CreateShaderResourceView(bench.ShadowTexture, &shadowView, &bench.ShadowView);
        if (SUCCEEDED(hr) && !CreateBuffer(bench, sizeof(FrameConstants), D3D11_USAGE_DYNAMIC, D3D11_BIND_CONSTANT_BUFFER, nullptr, &bench.ShadowFrameBuffer)) hr = E_FAIL;
        if (SUCCEEDED(hr) && !CreateMaterials(bench)) hr = E_FAIL;
        if (FAILED(hr)) { Fail(bench, StatusDevice, 12, hr); return false; }
        ID3DBlob* skyVs = nullptr;
        ID3DBlob* skyPs = nullptr;
        if (!CompileShader(bench, SceneShader, sizeof(SceneShader) - 1, "VSSky", "vs_5_0", &skyVs)) return false;
        if (!CompileShader(bench, SceneShader, sizeof(SceneShader) - 1, "PSSky", "ps_5_0", &skyPs)) { SafeRelease(skyVs); return false; }
        hr = device->CreateVertexShader(skyVs->GetBufferPointer(), skyVs->GetBufferSize(), nullptr, &bench.SkyVs);
        if (SUCCEEDED(hr)) hr = device->CreatePixelShader(skyPs->GetBufferPointer(), skyPs->GetBufferSize(), nullptr, &bench.SkyPs);
        SafeRelease(skyVs);
        SafeRelease(skyPs);
        if (FAILED(hr)) { Fail(bench, StatusShader, 2, hr); return false; }
        D3D11_RASTERIZER_DESC raster = {};
        raster.FillMode = D3D11_FILL_SOLID;
        raster.CullMode = D3D11_CULL_BACK;
        raster.DepthClipEnable = TRUE;
        raster.MultisampleEnable = bench.SceneMsaa != nullptr;
        if (SUCCEEDED(hr)) hr = device->CreateRasterizerState(&raster, &bench.SolidRaster);
        raster.CullMode = D3D11_CULL_NONE;
        if (SUCCEEDED(hr)) hr = device->CreateRasterizerState(&raster, &bench.FxRaster);
        raster.CullMode = D3D11_CULL_FRONT;
        raster.DepthBias = 600;
        raster.SlopeScaledDepthBias = 1.6f;
        raster.DepthBiasClamp = 0.01f;
        if (SUCCEEDED(hr)) hr = device->CreateRasterizerState(&raster, &bench.ShadowRaster);
        D3D11_DEPTH_STENCIL_DESC depthState = {};
        depthState.DepthEnable = TRUE;
        depthState.DepthWriteMask = D3D11_DEPTH_WRITE_MASK_ALL;
        depthState.DepthFunc = D3D11_COMPARISON_LESS;
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilState(&depthState, &bench.DepthWrite);
        depthState.DepthWriteMask = D3D11_DEPTH_WRITE_MASK_ZERO;
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilState(&depthState, &bench.DepthRead);
        depthState.DepthFunc = D3D11_COMPARISON_LESS_EQUAL;
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilState(&depthState, &bench.DepthSky);
        depthState.DepthWriteMask = D3D11_DEPTH_WRITE_MASK_ALL;
        depthState.DepthFunc = D3D11_COMPARISON_GREATER;
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilState(&depthState, &bench.DepthWriteR);
        depthState.DepthWriteMask = D3D11_DEPTH_WRITE_MASK_ZERO;
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilState(&depthState, &bench.DepthReadR);
        depthState.DepthFunc = D3D11_COMPARISON_GREATER_EQUAL;
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilState(&depthState, &bench.DepthSkyR);
        bench.ReversedZ = (bench.Config.Flags & FlagInteractive) != 0;
        depthState.DepthEnable = FALSE;
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilState(&depthState, &bench.DepthOff);
        D3D11_BLEND_DESC blend = {};
        blend.RenderTarget[0].BlendEnable = TRUE;
        blend.RenderTarget[0].SrcBlend = D3D11_BLEND_ONE;
        blend.RenderTarget[0].DestBlend = D3D11_BLEND_ONE;
        blend.RenderTarget[0].BlendOp = D3D11_BLEND_OP_ADD;
        blend.RenderTarget[0].SrcBlendAlpha = D3D11_BLEND_ONE;
        blend.RenderTarget[0].DestBlendAlpha = D3D11_BLEND_ONE;
        blend.RenderTarget[0].BlendOpAlpha = D3D11_BLEND_OP_ADD;
        blend.RenderTarget[0].RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL;
        if (SUCCEEDED(hr)) hr = device->CreateBlendState(&blend, &bench.Additive);
        blend.RenderTarget[0].SrcBlend = D3D11_BLEND_SRC_ALPHA;
        blend.RenderTarget[0].DestBlend = D3D11_BLEND_INV_SRC_ALPHA;
        if (SUCCEEDED(hr)) hr = device->CreateBlendState(&blend, &bench.AlphaBlend);
        if (FAILED(hr)) { Fail(bench, StatusDevice, 10, hr); return false; }
        if (!CreateCaptions(bench)) { Fail(bench, StatusDevice, 12, E_FAIL); return false; }
        return true;
    }

    void ExtractPlanes(const Matrix& matrix, float planes[6][4])
    {
        const float* m = matrix.M;
        float column[4][4];
        for (int j = 0; j < 4; j++) for (int i = 0; i < 4; i++) column[j][i] = m[i * 4 + j];
        for (int i = 0; i < 4; i++)
        {
            planes[0][i] = column[3][i] + column[0][i];
            planes[1][i] = column[3][i] - column[0][i];
            planes[2][i] = column[3][i] + column[1][i];
            planes[3][i] = column[3][i] - column[1][i];
            planes[4][i] = column[2][i];
            planes[5][i] = column[3][i] - column[2][i];
        }
        for (int p = 0; p < 6; p++)
        {
            float length = Sqrt(planes[p][0] * planes[p][0] + planes[p][1] * planes[p][1] + planes[p][2] * planes[p][2]);
            if (length > 1e-6f) for (int i = 0; i < 4; i++) planes[p][i] /= length;
        }
    }

    void ExtractPlanes(Bench& b) { ExtractPlanes(b.ViewProjection, b.Planes); }

    bool Visible(const float planes[6][4], const DrawItem& item)
    {
        float x = item.World.M[12], y = item.World.M[13], z = item.World.M[14];
        for (int p = 0; p < 6; p++)
            if (planes[p][0] * x + planes[p][1] * y + planes[p][2] * z + planes[p][3] < -item.Radius) return false;
        return true;
    }

    int32_t DrawList(Bench& b, const DrawItem* items, int32_t count, int32_t first, const float planes[6][4], bool shadowPass, const float* eye, bool moving = false, int32_t heldFrom = 1 << 30)
    {
        ID3D11DeviceContext* context = b.Context;
        int32_t drawn = 0;
        bool distant = eye && b.Fps && b.Fps->Terrain;
        for (int32_t i = first; i < count; i++)
        {
            const DrawItem& item = items[i];
            if (shadowPass && (item.Params[0] > 0.3f || (item.Params[3] > 49.5f && item.Params[3] < 50.5f))) continue;
            if (distant)
            {
                float dx = item.World.M[12] - eye[0], dz = item.World.M[14] - eye[2], reach = 170 + item.Radius * 45;
                if (dx * dx + dz * dz > reach * reach) continue;
            }
            if (!Visible(planes, item)) continue;
            D3D11_MAPPED_SUBRESOURCE map = {};
            if (FAILED(context->Map(b.ObjectBuffer, 0, D3D11_MAP_WRITE_DISCARD, 0, &map))) continue;
            ObjectConstants* object = static_cast<ObjectConstants*>(map.pData);
            object->World = item.World;
            for (int k = 0; k < 4; k++) { object->Color[k] = item.Color[k]; object->Params[k] = item.Params[k]; }
            if (moving) object->Params[2] = -(Abs(item.Params[2]) + (i >= heldFrom ? 500.0f : 0.0f));
            context->Unmap(b.ObjectBuffer, 0);
            const MeshRange& range = b.Meshes[item.Mesh];
            context->Draw(range.Count, range.First);
            drawn++;
        }
        return drawn;
    }

    void UploadVertices(ID3D11DeviceContext* context, ID3D11Buffer* buffer, const FxVertex* first, int32_t count, const FxVertex* second, int32_t secondCount, int32_t secondOffset)
    {
        D3D11_MAPPED_SUBRESOURCE map = {};
        if (FAILED(context->Map(buffer, 0, D3D11_MAP_WRITE_DISCARD, 0, &map))) return;
        FxVertex* out = static_cast<FxVertex*>(map.pData);
        if (count > 0) memcpy(out, first, sizeof(FxVertex) * static_cast<size_t>(count));
        if (secondCount > 0) memcpy(out + secondOffset, second, sizeof(FxVertex) * static_cast<size_t>(secondCount));
        context->Unmap(buffer, 0);
    }

    float Round(float x) { return static_cast<float>(static_cast<int64_t>(x + (x >= 0 ? 0.5f : -0.5f))); }

    Matrix ShadowMatrix(const Bench& b, Vec center, float half, float range)
    {
        Vec dir = Normalize(V(b.SunDir[0], b.SunDir[1], b.SunDir[2]));
        Matrix view = LookAt(Mad(center, dir, -range * 0.5f), center);
        Matrix ortho = { { 1 / half, 0, 0, 0, 0, 1 / half, 0, 0, 0, 0, 1 / range, 0, 0, 0, 0, 1 } };
        Matrix m = Multiply(view, ortho);
        float texel = 2.0f / static_cast<float>(b.ShadowSize);
        m.M[12] = Round(m.M[12] / texel) * texel;
        m.M[13] = Round(m.M[13] / texel) * texel;
        return m;
    }

    void SetShadowCascades(Bench& b)
    {
        Vec forward = Normalize(V(b.Target.X - b.Eye.X, 0, b.Target.Z - b.Eye.Z));
        b.ShadowViewProjection[0] = ShadowMatrix(b, Mad(V(b.Eye.X, 0, b.Eye.Z), forward, 24), 48, 220);
        if (b.Cascades > 1) b.ShadowViewProjection[1] = ShadowMatrix(b, Mad(V(b.Eye.X, 0, b.Eye.Z), forward, 60), 124, 320);
    }

    void BindSceneState(Bench& b, ID3D11Buffer* frameBuffer)
    {
        ID3D11DeviceContext* context = b.Context;
        UINT stride = sizeof(Vertex), offset = 0;
        context->IASetInputLayout(b.SceneLayout);
        context->IASetVertexBuffers(0, 1, &b.MeshBuffer, &stride, &offset);
        context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        context->VSSetShader(b.SceneVs, nullptr, 0);
        ID3D11Buffer* buffers[2] = { frameBuffer, b.ObjectBuffer };
        context->VSSetConstantBuffers(0, 2, buffers);
        context->PSSetConstantBuffers(0, 2, buffers);
    }

    int32_t SimCell(float v)
    {
        int32_t c = static_cast<int32_t>(v);
        return c < 0 ? 0 : c >= SimGrid ? SimGrid - 1 : c;
    }

    void SimGameplay(Bench& b)
    {
        for (int32_t i = 0; i < SimGrid * SimGrid; i++) b.GridHead[i] = -1;
        for (int32_t i = 0; i < SimEntities; i++)
        {
            int32_t cell = SimCell(b.SimBodies[i].Z) * SimGrid + SimCell(b.SimBodies[i].X);
            b.GridNext[i] = b.GridHead[cell];
            b.GridHead[cell] = i;
        }
        uint32_t checksum = 0;
        for (int32_t pass = 0; pass < SimScriptPasses; pass++)
            for (int32_t i = 0; i < SimEntities; i++)
            {
                SimBody& body = b.SimBodies[i];
                uint32_t s = body.State;
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                switch (s & 7)
                {
                case 0: body.Heat += 0.5f; break;
                case 1: body.Heat *= 0.97f; break;
                case 2: if (body.Heat > 3) { body.Heat -= 3; s += 17; } break;
                case 3: { int32_t other = b.GridNext[i]; if (other >= 0) body.Heat += b.SimBodies[other].Heat * 0.01f; } break;
                case 4: body.VX += (s & 256) ? 0.01f : -0.01f; break;
                case 5: body.VZ += (s & 512) ? 0.01f : -0.01f; break;
                case 6: { int32_t head = b.GridHead[SimCell(body.Z) * SimGrid + SimCell(body.X)]; if (head >= 0 && head != i) s ^= b.SimBodies[head].State; } break;
                default: body.Heat = body.Heat > 10 ? 0 : body.Heat + 0.1f; break;
                }
                body.State = s;
                checksum += s ^ static_cast<uint32_t>(body.Heat * 16);
            }
        b.SimChecksum ^= static_cast<long>(checksum);
    }

    void SimSteer(Bench& b, int32_t first, int32_t end)
    {
        float dt = b.Dt < 0.02f ? b.Dt : 0.02f;
        for (int32_t i = first; i < end; i++)
        {
            const SimBody& body = b.SimBodies[i];
            float sepX = 0, sepZ = 0, aliX = 0, aliZ = 0, cohX = 0, cohZ = 0;
            int32_t seen = 0, cx = SimCell(body.X), cz = SimCell(body.Z);
            for (int32_t dz = -1; dz <= 1 && seen < SimNeighbors; dz++)
                for (int32_t dx = -1; dx <= 1 && seen < SimNeighbors; dx++)
                {
                    int32_t x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= SimGrid || z >= SimGrid) continue;
                    for (int32_t j = b.GridHead[z * SimGrid + x]; j >= 0 && seen < SimNeighbors; j = b.GridNext[j])
                    {
                        if (j == i) continue;
                        const SimBody& other = b.SimBodies[j];
                        float ox = other.X - body.X, oz = other.Z - body.Z, d2 = ox * ox + oz * oz;
                        if (d2 > 2.25f) continue;
                        float inv = 1.0f / (d2 + 0.05f);
                        sepX -= ox * inv; sepZ -= oz * inv;
                        aliX += other.VX; aliZ += other.VZ;
                        cohX += ox; cohZ += oz;
                        seen++;
                    }
                }
            SimBody next = body;
            if (seen > 0)
            {
                float k = 1.0f / static_cast<float>(seen);
                next.VX += (sepX * 0.05f + (aliX * k - body.VX) * 0.1f + cohX * k * 0.02f) * dt * 30;
                next.VZ += (sepZ * 0.05f + (aliZ * k - body.VZ) * 0.1f + cohZ * k * 0.02f) * dt * 30;
            }
            float speed = Sqrt(next.VX * next.VX + next.VZ * next.VZ);
            if (speed > 2) { next.VX *= 2 / speed; next.VZ *= 2 / speed; }
            next.X += next.VX * dt; next.Z += next.VZ * dt;
            if (next.X < 0 || next.X >= SimGrid) { next.VX = -next.VX; next.X = Clamp(next.X, 0, SimGrid - 0.01f); }
            if (next.Z < 0 || next.Z >= SimGrid) { next.VZ = -next.VZ; next.Z = Clamp(next.Z, 0, SimGrid - 0.01f); }
            b.SimNext[i] = next;
        }
    }

    void SimAnimate(Bench& b, int32_t first, int32_t end)
    {
        for (int32_t c = first; c < end; c++)
        {
            Matrix* bones = b.Bones + c * SimBones;
            for (int32_t k = 0; k < SimBones; k++)
            {
                float angle = b.Time * (1.0f + (k & 7) * 0.13f) + c * 0.37f + k * 0.11f;
                float sn = Sin(angle), cs = Cos(angle);
                Matrix local = { { cs, 0, -sn, 0, 0, 1, 0, 0, sn, 0, cs, 0, 0, 0.12f, 0.02f * k, 1 } };
                bones[k] = k == 0 ? local : Multiply(local, bones[(k - 1) >> 1]);
            }
        }
    }

    void SimulateWorld(Bench& b)
    {
        SimGameplay(b);
        ParallelFor(b, SimEntities, SimSteer);
        SimBody* swap = b.SimBodies; b.SimBodies = b.SimNext; b.SimNext = swap;
        ParallelFor(b, SimCharacters, SimAnimate);
    }

#ifdef PAVISE_BENCH_SHOT
    Vec ShotEye, ShotTarget;
    void ShotCamera(Bench& b)
    {
        wchar_t name[16];
        DWORD length = GetEnvironmentVariableW(L"PAVISE_BENCH_CAM", name, 16);
        if (length == 0 || length >= 16) return;
        if (name[0] == L'x') { b.Eye = ShotEye; b.Target = ShotTarget; }
    }
#endif

    void BuildFrame(Bench& b, bool react, FramePacket& p)
    {
        b.Dynamics = p.Dynamics;
        b.FxVertices = p.FxVertices;
        b.HudVertices = p.HudVertices;
        b.DynamicCount = 0;
        b.HudCount = 0;
        b.FrameLightCount = 0;
        if (b.Config.Flags & FlagInteractive) react = false;
        if (react) b.Fps->ForcedShot = 1;
        if (b.Player.MatchOver) b.Player.Keys = {};
        UpdateFps(b);
        if (b.Link.Thread && ((b.Config.Flags & FlagDpc) || b.Player.Captured)
            && !__atomic_exchange_n(&b.Link.Locked, 1, __ATOMIC_ACQUIRE))
        {
            const FpsState& scene = *b.Fps;
            b.Link.Command.Position = scene.Eye;
            b.Link.Command.View = scene.Forward;
            b.Link.Command.Actions = (scene.Flash > 0 ? 1 : 0) | (scene.Slide > 0 ? 2 : 0) | (scene.Zoom > 0 ? 4 : 0);
            b.Link.Snapshot.Score = scene.PlayerKills;
            for (int i = 0; i < MinI(scene.NearbyCount, SnapshotActors); ++i)
                b.Link.Snapshot.Actors[i] = scene.Bots[scene.Nearby[i]].P;
            __atomic_store_n(&b.Link.Locked, 0, __ATOMIC_RELEASE);
            __atomic_store_n(&b.Link.Active, 1, __ATOMIC_RELEASE);
        }
#ifdef PAVISE_BENCH_SHOT
        ShotCamera(b);
#endif
        SimulateWorld(b);
        ParallelFor(b, b.ParticleCapacity, UpdateParticles);

        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        bool distant = b.Fps->Terrain != nullptr;
        b.ViewProjection = Multiply(LookAt(b.Eye, b.Target, b.Player.Lean + b.Fps->ThrowRoll), b.ReversedZ
            ? PerspectiveReversed(b.Fov, aspect, distant ? 0.08f : 0.05f, distant ? 1900.0f : 400.0f) : Perspective(b.Fov, aspect, distant ? 0.08f : 0.05f, distant ? 1900.0f : 400.0f));
        Vec viewForward = Normalize(Sub(b.Target, b.Eye));
        b.CameraRight = ViewRight(viewForward, b.Player.Lean + b.Fps->ThrowRoll);
        b.CameraUp = Cross(viewForward, b.CameraRight);
        b.CameraForward = Mul(viewForward, -1);
        ExtractPlanes(b);
        BuildFx(b);
        int32_t viewModelStart = b.DynamicCount;
        DrawViewModel(b);
        DrawFpsHud(b);
        SetShadowCascades(b);

        FrameConstants frame = {};
        frame.ViewProjection = b.ViewProjection;
        frame.Eye[0] = b.Eye.X; frame.Eye[1] = b.Eye.Y; frame.Eye[2] = b.Eye.Z;
        frame.Settings[0] = static_cast<float>(b.ShaderLoops);
        frame.Settings[1] = b.Time;
        frame.Settings[2] = react ? 1.0f : 0.0f;
        frame.Settings[3] = b.FogDensity;
        for (int k = 0; k < 3; k++)
        {
            frame.SunDir[k] = b.SunDir[k]; frame.SunColor[k] = b.SunColor[k]; frame.Ambient[k] = b.Ambient[k]; frame.FogColor[k] = b.FogColor[k]; frame.SkyColor[k] = b.SkyColor[k];
        }
        float sunLength = Sqrt(frame.SunDir[0] * frame.SunDir[0] + frame.SunDir[1] * frame.SunDir[1] + frame.SunDir[2] * frame.SunDir[2]);
        for (int k = 0; k < 3; k++) frame.SunDir[k] /= sunLength;
        frame.LightInfo[0] = static_cast<float>(SelectLights(b, frame));
        frame.LightInfo[1] = (b.Config.Flags & FlagInteractive) ? 1.0f : 0.0f;
        frame.LightInfo[2] = b.ReversedZ ? 1.0f : 0.0f;
        frame.ShadowViewProjection[0] = b.ShadowViewProjection[0];
        frame.ShadowViewProjection[1] = b.ShadowViewProjection[1];
        frame.ShadowInfo[0] = 1;
        frame.ShadowInfo[1] = static_cast<float>(b.Cascades);
        frame.ShadowInfo[2] = 1.0f / static_cast<float>(b.ShadowSize);
        frame.ShadowInfo[3] = 0.0008f;
        float tanHalf = Sin(b.Fov * 0.5f) / Cos(b.Fov * 0.5f);
        frame.CamRight[0] = b.CameraRight.X; frame.CamRight[1] = b.CameraRight.Y; frame.CamRight[2] = b.CameraRight.Z; frame.CamRight[3] = tanHalf * aspect;
        frame.CamUp[0] = b.CameraUp.X; frame.CamUp[1] = b.CameraUp.Y; frame.CamUp[2] = b.CameraUp.Z; frame.CamUp[3] = tanHalf;
        frame.CamForward[0] = viewForward.X; frame.CamForward[1] = viewForward.Y; frame.CamForward[2] = viewForward.Z;
        SelectRooms(b.Eye, frame.RoomInfo, frame.RoomMin, frame.RoomMax);
        if (IslandFlash > 0.01f)
        {
            for (int k = 0; k < 3; k++)
            {
                float tint = k == 2 ? 1.15f : 1.0f;
                frame.Ambient[k] += IslandFlash * 0.9f * tint;
                frame.SkyColor[k] += IslandFlash * 1.6f * tint;
                frame.FogColor[k] += IslandFlash * 0.6f * tint;
            }
        }
        frame.RoomInfo[1] = IslandRain;

        p.Frame = frame;
        p.DynamicCount = b.DynamicCount;
        p.ViewModelStart = viewModelStart;
        p.FxAdditive = b.FxAdditive;
        p.FxAlpha = b.FxAlpha;
        p.HudCount = b.HudCount;
        p.Loading = false;
        p.ShadowViewProjection[0] = b.ShadowViewProjection[0];
        p.ShadowViewProjection[1] = b.ShadowViewProjection[1];
        memcpy(p.Planes, b.Planes, sizeof(p.Planes));
        for (int k = 0; k < 3; k++) p.Clear[k] = b.FogColor[k];
    }

    int32_t DrawHud(Bench& b, const FramePacket& p)
    {
        if (p.HudCount <= 0) return 0;
        ID3D11DeviceContext* context = b.Context;
        float factor[4] = { 0, 0, 0, 0 };
        UINT fxStride = sizeof(FxVertex), offset = 0;
        UploadVertices(context, b.HudBuffer, p.HudVertices, p.HudCount, nullptr, 0, 0);
        context->RSSetState(b.FxRaster);
        context->OMSetDepthStencilState(b.DepthOff, 0);
        context->IASetInputLayout(b.FxLayout);
        context->IASetVertexBuffers(0, 1, &b.HudBuffer, &fxStride, &offset);
        context->VSSetShader(b.FxScreenVs, nullptr, 0);
        context->PSSetShaderResources(4, 1, &b.Labels);
        context->PSSetShaderResources(5, 1, &b.Lines);
        context->PSSetShader(b.FxPs, nullptr, 0);
        context->OMSetBlendState(b.AlphaBlend, factor, 0xffffffff);
        context->Draw(static_cast<UINT>(p.HudCount), 0);
        return 1;
    }

    int32_t DrawFrame(Bench& b, const FramePacket& p)
    {
        ID3D11DeviceContext* context = b.Context;
        if (p.Loading)
        {
            float clear[4] = { 0.012f, 0.022f, 0.032f, 1 };
            context->OMSetRenderTargets(1, &b.BackTarget, nullptr);
            context->ClearRenderTargetView(b.BackTarget, clear);
            D3D11_VIEWPORT screen = { 0, 0, static_cast<float>(b.Width), static_cast<float>(b.Height), 0, 1 };
            context->RSSetViewports(1, &screen);
            return DrawHud(b, p);
        }
        D3D11_MAPPED_SUBRESOURCE map = {};
        if (SUCCEEDED(context->Map(b.FrameBuffer, 0, D3D11_MAP_WRITE_DISCARD, 0, &map)))
        {
            memcpy(map.pData, &p.Frame, sizeof(p.Frame));
            context->Unmap(b.FrameBuffer, 0);
        }
        ID3D11ShaderResourceView* none[4] = { nullptr, nullptr, nullptr, nullptr };
        context->PSSetShaderResources(0, 4, none);
        int32_t drawn = 0;
        float factor[4] = { 0, 0, 0, 0 };

        context->OMSetRenderTargets(0, nullptr, b.ShadowTarget);
        context->ClearDepthStencilView(b.ShadowTarget, D3D11_CLEAR_DEPTH, 1.0f, 0);
        context->RSSetState(b.ShadowRaster);
        context->OMSetDepthStencilState(b.DepthWrite, 0);
        context->OMSetBlendState(nullptr, nullptr, 0xffffffff);
        BindSceneState(b, b.ShadowFrameBuffer);
        context->PSSetShader(nullptr, nullptr, 0);
        for (int32_t cascade = 0; cascade < b.Cascades; cascade++)
        {
            D3D11_VIEWPORT shadowViewport = { static_cast<float>(cascade * b.ShadowSize), 0, static_cast<float>(b.ShadowSize), static_cast<float>(b.ShadowSize), 0, 1 };
            context->RSSetViewports(1, &shadowViewport);
            if (SUCCEEDED(context->Map(b.ShadowFrameBuffer, 0, D3D11_MAP_WRITE_DISCARD, 0, &map)))
            {
                FrameConstants* shadowFrame = static_cast<FrameConstants*>(map.pData);
                shadowFrame->ViewProjection = p.ShadowViewProjection[cascade];
                context->Unmap(b.ShadowFrameBuffer, 0);
            }
            float shadowPlanes[6][4];
            ExtractPlanes(p.ShadowViewProjection[cascade], shadowPlanes);
            drawn += DrawList(b, b.Statics, b.StaticCount, 0, shadowPlanes, true, p.Frame.Eye);
            drawn += DrawList(b, p.Dynamics, p.ViewModelStart, 0, shadowPlanes, true, p.Frame.Eye);
        }

        float clear[4] = { p.Clear[0], p.Clear[1], p.Clear[2], 1 };
        context->OMSetRenderTargets(1, &b.SceneTarget, b.DepthView);
        context->ClearRenderTargetView(b.SceneTarget, clear);
        context->ClearDepthStencilView(b.DepthView, D3D11_CLEAR_DEPTH, b.ReversedZ ? 0.0f : 1.0f, 0);
        D3D11_VIEWPORT viewport = { 0, 0, static_cast<float>(b.Width), static_cast<float>(b.Height), 0, 1 };
        context->RSSetViewports(1, &viewport);
        context->RSSetState(b.SolidRaster);
        context->OMSetDepthStencilState(b.ReversedZ ? b.DepthWriteR : b.DepthWrite, 0);
        BindSceneState(b, b.FrameBuffer);
        context->PSSetShader(b.ScenePs, nullptr, 0);
        ID3D11ShaderResourceView* views[4] = { b.MaterialView, b.MaterialArrayView, b.ShadowView, b.NormalArrayView };
        context->PSSetShaderResources(0, 4, views);
        ID3D11SamplerState* samplers[3] = { b.WrapSampler, b.ClampSampler, b.ShadowSampler };
        context->PSSetSamplers(0, 3, samplers);
        drawn += DrawList(b, b.Statics, b.StaticCount, 0, p.Planes, false, p.Frame.Eye);
        drawn += DrawList(b, p.Dynamics, p.ViewModelStart, 0, p.Planes, false, p.Frame.Eye, true);

        context->OMSetDepthStencilState(b.ReversedZ ? b.DepthSkyR : b.DepthSky, 0);
        context->IASetInputLayout(nullptr);
        context->VSSetShader(b.SkyVs, nullptr, 0);
        context->PSSetShader(b.SkyPs, nullptr, 0);
        context->Draw(3, 0);
        drawn++;

        int32_t half = b.FxCapacity / 2;
        UploadVertices(context, b.FxBuffer, p.FxVertices, p.FxAdditive, p.FxVertices + half, p.FxAlpha, half);
        UINT fxStride = sizeof(FxVertex), offset = 0;
        context->IASetInputLayout(b.FxLayout);
        context->IASetVertexBuffers(0, 1, &b.FxBuffer, &fxStride, &offset);
        context->VSSetShader(b.FxWorldVs, nullptr, 0);
        context->PSSetShader(b.FxWorldPs, nullptr, 0);
        context->RSSetState(b.FxRaster);
        context->OMSetDepthStencilState(b.ReversedZ ? b.DepthReadR : b.DepthRead, 0);
        if (p.FxAlpha > 0)
        {
            context->OMSetBlendState(b.AlphaBlend, factor, 0xffffffff);
            context->Draw(static_cast<UINT>(p.FxAlpha), static_cast<UINT>(half));
            drawn++;
        }
        if (p.FxAdditive > 0)
        {
            context->OMSetBlendState(b.Additive, factor, 0xffffffff);
            context->Draw(static_cast<UINT>(p.FxAdditive), 0);
            drawn++;
        }
        if (p.DynamicCount > p.ViewModelStart)
        {
            context->ClearDepthStencilView(b.DepthView, D3D11_CLEAR_DEPTH, b.ReversedZ ? 0.0f : 1.0f, 0);
            context->OMSetBlendState(nullptr, nullptr, 0xffffffff);
            context->OMSetDepthStencilState(b.ReversedZ ? b.DepthWriteR : b.DepthWrite, 0);
            context->RSSetState(b.SolidRaster);
            BindSceneState(b, b.FrameBuffer);
            context->PSSetShader(b.ScenePs, nullptr, 0);
            drawn += DrawList(b, p.Dynamics, p.DynamicCount, p.ViewModelStart, p.Planes, false, nullptr, true, p.ViewModelStart);
        }

        context->OMSetRenderTargets(1, &b.BackTarget, nullptr);
        context->PSSetShaderResources(0, 4, none);
        if (b.SceneMsaa) context->ResolveSubresource(b.SceneTexture, 0, b.SceneMsaa, 0, DXGI_FORMAT_R16G16B16A16_FLOAT);
        context->GenerateMips(b.SceneView);
        context->OMSetBlendState(nullptr, nullptr, 0xffffffff);
        context->OMSetDepthStencilState(b.DepthOff, 0);
        context->IASetInputLayout(nullptr);
        context->VSSetShader(b.PostVs, nullptr, 0);
        context->PSSetShader(b.PostPs, nullptr, 0);
        context->PSSetShaderResources(0, 1, &b.SceneView);
        context->Draw(3, 0);
        drawn++;

        drawn += DrawHud(b, p);
        context->PSSetShaderResources(0, 4, none);
        return drawn;
    }

#ifdef PAVISE_BENCH_SHOT
    void CaptureShot(Bench& b)
    {
        static int64_t frame = 0;
        static int32_t taken = 0;
        static ID3D11Texture2D* staging = nullptr;
        wchar_t dir[260], every[16];
        DWORD dirLength = GetEnvironmentVariableW(L"PAVISE_BENCH_SHOT", dir, 240);
        if (dirLength == 0 || dirLength >= 240 || taken >= 64) return;
        int64_t interval = 30;
        if (GetEnvironmentVariableW(L"PAVISE_BENCH_SHOT_EVERY", every, 16) > 0)
        {
            interval = 0;
            for (int i = 0; every[i] >= L'0' && every[i] <= L'9'; i++) interval = interval * 10 + (every[i] - L'0');
            if (interval <= 0) interval = 30;
        }
        if (++frame % interval != 0) return;
        ID3D11Texture2D* back = nullptr;
        if (FAILED(b.Chain->GetBuffer(0, __uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&back)))) return;
        if (!staging)
        {
            D3D11_TEXTURE2D_DESC desc;
            back->GetDesc(&desc);
            desc.Usage = D3D11_USAGE_STAGING;
            desc.BindFlags = 0;
            desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
            desc.MiscFlags = 0;
            if (FAILED(b.Device->CreateTexture2D(&desc, nullptr, &staging))) { SafeRelease(back); return; }
        }
        b.Context->CopyResource(staging, back);
        SafeRelease(back);
        D3D11_MAPPED_SUBRESOURCE mapped;
        if (FAILED(b.Context->Map(staging, 0, D3D11_MAP_READ, 0, &mapped))) return;
        int32_t index = taken++;
        dir[dirLength] = L'\\';
        const wchar_t* stem = L"shot_";
        int at = static_cast<int>(dirLength) + 1;
        for (int i = 0; stem[i]; i++) dir[at++] = stem[i];
        dir[at++] = static_cast<wchar_t>(L'0' + index / 10);
        dir[at++] = static_cast<wchar_t>(L'0' + index % 10);
        dir[at++] = L'.'; dir[at++] = L'b'; dir[at++] = L'm'; dir[at++] = L'p'; dir[at] = 0;
        HANDLE file = CreateFileW(dir, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file != INVALID_HANDLE_VALUE)
        {
            uint32_t w = static_cast<uint32_t>(b.Width), h = static_cast<uint32_t>(b.Height), row = w * 4;
            uint8_t header[54] = {};
            uint32_t size = 54 + row * h;
            header[0] = 'B'; header[1] = 'M';
            for (int i = 0; i < 4; i++) { header[2 + i] = static_cast<uint8_t>(size >> (8 * i)); header[18 + i] = static_cast<uint8_t>(w >> (8 * i)); }
            int32_t negative = -static_cast<int32_t>(h);
            for (int i = 0; i < 4; i++) header[22 + i] = static_cast<uint8_t>(static_cast<uint32_t>(negative) >> (8 * i));
            header[10] = 54; header[14] = 40; header[26] = 1; header[28] = 32;
            DWORD written;
            WriteFile(file, header, 54, &written, nullptr);
            uint8_t* line = static_cast<uint8_t*>(Allocate(row));
            if (line)
            {
                for (uint32_t y = 0; y < h; y++)
                {
                    const uint8_t* src = static_cast<const uint8_t*>(mapped.pData) + y * mapped.RowPitch;
                    for (uint32_t x = 0; x < w; x++) { line[x * 4] = src[x * 4 + 2]; line[x * 4 + 1] = src[x * 4 + 1]; line[x * 4 + 2] = src[x * 4]; line[x * 4 + 3] = 255; }
                    WriteFile(file, line, row, &written, nullptr);
                }
                Release(line);
            }
            CloseHandle(file);
        }
        b.Context->Unmap(staging, 0);
    }
#endif

    DWORD WINAPI RenderMain(LPVOID parameter)
    {
        Bench& b = *static_cast<Bench*>(parameter);
        double frequency = static_cast<double>(b.Outcome->Frequency);
        UINT presentFlags = b.Tearing ? DXGI_PRESENT_ALLOW_TEARING : 0;
        for (;;)
        {
            WaitForSingleObject(b.FrameReady, INFINITE);
            if (__atomic_load_n(&b.RenderStop, __ATOMIC_ACQUIRE)) break;
            const FramePacket& p = *b.Pending;
            int64_t drawStart = Qpc();
            int32_t drawn = DrawFrame(b, p);
#ifdef PAVISE_BENCH_SHOT
            CaptureShot(b);
#endif
            int64_t submitted = Qpc();
            HRESULT hr = b.Chain->Present(0, presentFlags);
            int64_t presented = Qpc();
            if (hr == DXGI_STATUS_OCCLUDED) b.Outcome->Occluded++;
            else if (FAILED(hr))
            {
                b.RenderHr = hr;
                __atomic_store_n(&b.RenderFailed, 1, __ATOMIC_RELEASE);
                SetEvent(b.RenderIdle);
                break;
            }
            if (p.React)
            {
                if (p.Measuring && b.LatencyCount < b.LatencyCapacity)
                {
                    BenchLatency& latency = b.LatencyRecords[b.LatencyCount++];
                    latency.Posted = p.Posted;
                    latency.Received = p.Received;
                    latency.Presented = presented;
                }
                __atomic_store_n(&b.PendingReceived, 0, __ATOMIC_RELEASE);
                __atomic_store_n(&b.PendingPosted, 0, __ATOMIC_RELEASE);
            }
            if (p.Measuring)
            {
                long count = __atomic_load_n(&b.FrameCount, __ATOMIC_ACQUIRE);
                if (b.LastPresent != 0 && count < b.FrameCapacity)
                {
                    BenchFrame& f = b.Frames[count];
                    f.Qpc = presented;
                    f.FrameMs = static_cast<float>(static_cast<double>(presented - b.LastPresent) * 1000.0 / frequency);
                    f.CpuMs = static_cast<float>(static_cast<double>((p.BuildEnd - p.FrameStart) + (submitted - drawStart)) * 1000.0 / frequency);
                    b.DrawSum += drawn;
                    __atomic_store_n(&b.FrameCount, count + 1, __ATOMIC_RELEASE);
                }
                b.LastPresent = presented;
            }
            else b.LastPresent = 0;
            SetEvent(b.RenderIdle);
        }
        return 0;
    }

    void PumpMessages(Bench& bench)
    {
        MSG message;
        while (bench.Calls.PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE))
        {
            if (message.message == WM_QUIT) { __atomic_store_n(&bench.Closed, 1, __ATOMIC_RELEASE); continue; }
            if (!(bench.Config.Flags & FlagInteractive)) bench.Calls.TranslateMessage(&message);
            bench.Calls.DispatchMessageW(&message);
        }
    }

    void TakeResults(Bench& bench, int32_t reason)
    {
        PlayerControl& p = bench.Player;
        p.MatchOver = true;
        p.EndReason = reason;
        p.MapOpen = false;
        p.Keys = {};
        int32_t frames = static_cast<int32_t>(__atomic_load_n(&bench.FrameCount, __ATOMIC_ACQUIRE));
        double frequency = static_cast<double>(bench.Outcome->Frequency);
        p.ResultFps = frames > 1 ? static_cast<float>((frames - 1) * frequency / static_cast<double>(bench.Frames[frames - 1].Qpc - bench.Frames[0].Qpc)) : 0;
        double sum = 0;
        for (int32_t i = 0; i < bench.LatencyCount; i++)
            sum += static_cast<double>(bench.LatencyRecords[i].Presented - bench.LatencyRecords[i].Posted);
        p.ResultLatency = bench.LatencyCount > 0 ? static_cast<float>(sum * 1000.0 / frequency / bench.LatencyCount) : -1;
    }

    int32_t GameLoop(Bench& bench)
    {
        int64_t frequency = bench.Outcome->Frequency;
        bool hidden = (bench.Config.Flags & FlagHidden) != 0;
        bool measureInput = (bench.Config.Flags & (FlagInjectInput | FlagPostInput)) != 0;
        int64_t begin = Qpc();
        bool waitRelease = (bench.Config.Flags & FlagWaitRelease) != 0;
        int64_t warmupEnd = waitRelease ? INT64_MAX : begin + frequency * bench.Config.WarmupMs / 1000;
        int64_t lastReleaseTry = 0;
        HANDLE release = nullptr;
        wchar_t releaseName[64] = L"Local\\PaviseBenchRelease-";
        if (waitRelease)
        {
            int length = 0;
            while (releaseName[length]) length++;
            wchar_t digits[16];
            int count = 0;
            for (DWORD pid = GetCurrentProcessId(); pid != 0 || count == 0; pid /= 10) digits[count++] = static_cast<wchar_t>(L'0' + pid % 10);
            while (count > 0) releaseName[length++] = digits[--count];
            releaseName[length] = 0;
        }
        int64_t measureEnd = 0, resultsEnd = 0;
        int64_t lastFrame = begin;
        int64_t lostSince = 0;
        int64_t lastForegroundTry = 0;
        bool measuring = false, hadForeground = false;
        if ((bench.Config.Flags & FlagInteractive) && (bench.Config.Flags & FlagDpc))
            __atomic_store_n(&bench.Sounds.Active, 1, __ATOMIC_RELEASE);
        for (;;)
        {
            int64_t frameStart = Qpc();
            PumpMessages(bench);
            if ((bench.Config.Flags & FlagInteractive) && (bench.Config.Flags != FlagInteractive || bench.Player.Captured
                || (bench.Front.Enabled && bench.Calls.GetForegroundWindow() == bench.Window))) PollPad(bench);
            if (!bench.Front.Enabled && bench.Player.MatchOver && (frameStart >= resultsEnd || __atomic_load_n(&bench.Closed, __ATOMIC_ACQUIRE)
                || __atomic_load_n(&bench.FocusLost, __ATOMIC_ACQUIRE))) break;
            if (__atomic_load_n(&bench.Closed, __ATOMIC_ACQUIRE)) return Fail(bench, StatusClosed, 0, S_OK);
            if (__atomic_load_n(&bench.FocusLost, __ATOMIC_ACQUIRE))
            {
                bench.Outcome->LostForeground = 1;
                return Fail(bench, StatusLostForeground, 0, S_OK);
            }
            if (__atomic_load_n(&bench.UserInput, __ATOMIC_ACQUIRE)) return Fail(bench, StatusUserInput, 0, S_OK);
            if (__atomic_load_n(&bench.RenderFailed, __ATOMIC_ACQUIRE)) return Fail(bench, StatusDevice, 11, bench.RenderHr);
            if (!bench.Front.Enabled && IslandRestartPending)
            {
                IslandRestartPending = false;
                WaitForSingleObject(bench.RenderIdle, INFINITE);
                SetEvent(bench.RenderIdle);
                RestartMatch(bench, true);
                StartAtLanding(bench);
                ResetStory();
                ResetTalk();
            }
            if (bench.Front.Enabled)
            {
                if (frameStart - lastFrame < frequency / 144)
                {
                    Sleep(1);
                    continue;
                }
                FrontState& f = bench.Front;
                bool foreground = bench.Calls.GetForegroundWindow() == bench.Window;
                FrontPauseInput(bench, foreground);
                if (f.Screen == FrontNone && bench.Player.MatchOver) { f.Screen = FrontResults; f.Index = 0; }
                int32_t action = UpdateFront(bench);
                if (action == ActQuit) return Fail(bench, StatusClosed, 0, S_OK);
                if (action == ActStart || action == ActMain)
                {
                    WaitForSingleObject(bench.RenderIdle, INFINITE);
                    SetEvent(bench.RenderIdle);
                    RestartMatch(bench);
                    ResetStory();
                    ResetTalk();
                    IslandRestartPending = false;
                    measuring = false;
                    __atomic_store_n(&bench.Measuring, 0, __ATOMIC_RELEASE);
                    f.Screen = action == ActStart ? FrontNone : FrontMain;
                    f.Index = 0;
                }
                if (action == ActResume) f.Screen = FrontNone;
                if (f.Screen != FrontNone || !foreground) ReleasePreview(bench);
                else if (!bench.Player.Captured && !bench.Player.MatchOver) CapturePreview(bench);
                __atomic_store_n(&bench.Sounds.Active, foreground ? 1 : 0, __ATOMIC_RELEASE);
                if (FrontFrozen(f) && measuring) measureEnd += frameStart - lastFrame;
                if (!measuring && f.Screen == FrontNone && !bench.Player.MatchOver && bench.Player.IntroTime >= CineLength(bench) + IntroLength)
                {
                    measuring = true;
                    bench.Player.Playing = true;
                    bench.Fps->PlayerKills = 0;
                    measureEnd = frameStart + frequency * bench.Config.Seconds;
                }
            }
            else if (bench.Config.Flags == FlagInteractive)
            {
                if (bench.Calls.GetForegroundWindow() != bench.Window) ReleasePreview(bench);
                bool wasPaused = bench.Player.Paused;
                bench.Player.Paused = !bench.Player.Captured;
                if (wasPaused && bench.Player.Paused && measuring)
                {
                    measureEnd += frameStart - lastFrame;
                    begin += frameStart - lastFrame;
                    lastFrame = frameStart;
                    Sleep(32);
                    continue;
                }
                if (measuring && frameStart - lastFrame < frequency / 90)
                {
                    Sleep(1);
                    continue;
                }
            }
            else if (!hidden)
            {
                if (bench.Calls.GetForegroundWindow() != bench.Window)
                {
                    if (lostSince == 0) lostSince = frameStart;
                    if (!hadForeground && frameStart - lastForegroundTry > frequency / 2)
                    {
                        lastForegroundTry = frameStart;
                        BringToFront(bench);
                    }
                    if (((bench.Config.Flags & FlagDpc) && (hadForeground || measuring || frameStart >= warmupEnd)) ||
                        (hadForeground && (frameStart - lostSince) * 1000 / frequency > LostForegroundLimitMs))
                    {
                        bench.Outcome->LostForeground = 1;
                        return Fail(bench, StatusLostForeground, 0, S_OK);
                    }
                }
                else { lostSince = 0; hadForeground = true; }
            }
            if (waitRelease && warmupEnd == INT64_MAX && frameStart - lastReleaseTry >= frequency / 20)
            {
                lastReleaseTry = frameStart;
                if (!release) release = OpenEventW(SYNCHRONIZE, FALSE, releaseName);
                bool released = release && WaitForSingleObject(release, 0) == WAIT_OBJECT_0;
                if ((bench.Config.Flags & FlagDpc) && !released && frameStart - begin > frequency * 12)
                {
                    if (release) CloseHandle(release);
                    return Fail(bench, StatusStartupTimeout, 0, HRESULT_FROM_WIN32(ERROR_TIMEOUT));
                }
                if (released || (frameStart - begin) / frequency >= ReleaseWaitLimitSeconds)
                {
                    warmupEnd = frameStart + frequency * bench.Config.WarmupMs / 1000;
                    if (release) { CloseHandle(release); release = nullptr; }
                }
            }
            if (!measuring && frameStart >= warmupEnd && !bench.Front.Enabled)
            {
                measuring = true;
                if (bench.Config.Flags & FlagInteractive)
                {
                    bench.Player.Playing = true;
                    bench.Fps->PlayerKills = 0;
                    StartAtLanding(bench);
                }
                measureEnd = frameStart + frequency * bench.Config.Seconds;
                if (measureInput) __atomic_store_n(&bench.Measuring, 1, __ATOMIC_RELEASE);
            }
            if ((bench.Config.Flags & FlagInteractive) && !hidden && !measuring
                && (warmupEnd == INT64_MAX || frameStart - begin < frequency * 3 / 2))
            {
                FramePacket& packet = bench.Packets[bench.WriteIndex];
                float waited = static_cast<float>(static_cast<double>(frameStart - begin) / static_cast<double>(frequency));
                BuildLoadingFrame(bench, 0.95f * (1 - ExpNeg(waited * 0.6f)), packet);
                packet.FrameStart = frameStart;
                packet.BuildEnd = Qpc();
                packet.React = packet.Measuring = false;
                packet.Posted = packet.Received = 0;
                WaitForSingleObject(bench.RenderIdle, INFINITE);
                if (__atomic_load_n(&bench.RenderFailed, __ATOMIC_ACQUIRE)) return Fail(bench, StatusDevice, 11, bench.RenderHr);
                bench.Pending = &packet;
                SetEvent(bench.FrameReady);
                bench.WriteIndex ^= 1;
                lastFrame = frameStart;
                Sleep(4);
                continue;
            }
            bool full = __atomic_load_n(&bench.FrameCount, __ATOMIC_ACQUIRE) >= bench.FrameCapacity;
            bool timed = !(bench.Config.Flags & FlagInteractive) || (bench.Config.Flags & FlagDpc);
            if (!timed) full = false;
            bool decided = bench.Fps->Ending && bench.Fps->EndingTime > 17;
            if (measuring && !bench.Player.MatchOver && ((frameStart >= measureEnd && timed) || full || decided))
            {
                if (!(bench.Config.Flags & FlagInteractive) || hidden || full) break;
                WaitForSingleObject(bench.RenderIdle, INFINITE);
                SetEvent(bench.RenderIdle);
                TakeResults(bench, decided ? EndStory : EndTime);
                __atomic_store_n(&bench.Measuring, 0, __ATOMIC_RELEASE);
                resultsEnd = frameStart + frequency * ResultSeconds;
            }

            int64_t posted = __atomic_load_n(&bench.PendingPosted, __ATOMIC_ACQUIRE);
            int64_t received = posted != 0 ? __atomic_load_n(&bench.PendingReceived, __ATOMIC_ACQUIRE) : 0;
            bool react = received != 0 && posted != bench.ReactedPosted;
            if (react) bench.ReactedPosted = posted;

            AdvancePlayTime(bench, static_cast<double>(frameStart - lastFrame) / static_cast<double>(frequency));
            if (FrontFrozen(bench.Front)) begin += frameStart - lastFrame;
            bench.Time = static_cast<float>(static_cast<double>(frameStart - begin) / static_cast<double>(frequency));
            lastFrame = frameStart;
            FramePacket& packet = bench.Packets[bench.WriteIndex];
            bench.Player.Remaining = bench.Player.MatchOver ? 0 : measuring ? static_cast<int>((measureEnd - frameStart + frequency - 1) / frequency) : bench.Config.Seconds;
            BuildFrame(bench, react, packet);
            packet.FrameStart = frameStart;
            packet.BuildEnd = Qpc();
            packet.React = react;
            packet.Posted = posted;
            packet.Received = received;
            packet.Measuring = measuring && !bench.Player.MatchOver;
            WaitForSingleObject(bench.RenderIdle, INFINITE);
            if (__atomic_load_n(&bench.RenderFailed, __ATOMIC_ACQUIRE)) return Fail(bench, StatusDevice, 11, bench.RenderHr);
            bench.Pending = &packet;
            SetEvent(bench.FrameReady);
            bench.WriteIndex ^= 1;
        }
        return StatusOk;
    }

    int32_t RunLoop(Bench& bench, BenchFrame* frames, int32_t frameCapacity, BenchLatency* latencies, int32_t latencyCapacity)
    {
        bench.Frames = frames;
        bench.FrameCapacity = frameCapacity;
        bench.LatencyRecords = latencies;
        bench.LatencyCapacity = latencyCapacity;
        bench.FrameReady = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        bench.RenderIdle = CreateEventW(nullptr, FALSE, TRUE, nullptr);
        if (bench.FrameReady && bench.RenderIdle) bench.RenderThread = CreateThread(nullptr, 256 * 1024, RenderMain, &bench, 0, nullptr);
        int32_t status = bench.RenderThread ? GameLoop(bench) : Fail(bench, StatusMemory, 6, HRESULT_FROM_WIN32(GetLastError()));
        if (bench.RenderThread)
        {
            WaitForSingleObject(bench.RenderIdle, 5000);
            __atomic_store_n(&bench.RenderStop, 1, __ATOMIC_RELEASE);
            SetEvent(bench.FrameReady);
            WaitForSingleObject(bench.RenderThread, 5000);
            CloseHandle(bench.RenderThread);
            bench.RenderThread = nullptr;
        }
        if (bench.FrameReady) CloseHandle(bench.FrameReady);
        if (bench.RenderIdle) CloseHandle(bench.RenderIdle);
        bench.FrameReady = bench.RenderIdle = nullptr;
        __atomic_store_n(&bench.Measuring, 0, __ATOMIC_RELEASE);
        int32_t frameCount = static_cast<int32_t>(__atomic_load_n(&bench.FrameCount, __ATOMIC_ACQUIRE));
        if (bench.Player.Playing)
            bench.Outcome->ControlPercent = bench.Fps->Mission * 100 / StepCount;
        bench.Outcome->Commands = __atomic_load_n(&bench.Link.Uploads, __ATOMIC_ACQUIRE);
        bench.Outcome->Snapshots = __atomic_load_n(&bench.Link.Downloads, __ATOMIC_ACQUIRE);
        bench.Outcome->RttMs = __atomic_load_n(&bench.Link.Rtt, __ATOMIC_ACQUIRE);
        bench.Outcome->LinkFailed = __atomic_load_n(&bench.Link.Failed, __ATOMIC_ACQUIRE);
        bench.Outcome->Frames = frameCount;
        bench.Outcome->Latencies = bench.LatencyCount;
        bench.Outcome->Draws = frameCount > 0 ? static_cast<int32_t>(bench.DrawSum / frameCount) : 0;
        return status;
    }

    bool Prepare(Bench& b)
    {
        b.Rng.State = (b.Config.Seed ? b.Config.Seed : 1) * 2246822519u + 11;
        b.Language = GameLanguage();
        GunLift = (b.Config.Flags & FlagInteractive) != 0;
        b.Front.Enabled = b.Config.Flags == FlagInteractive;
        b.Front.Screen = b.Front.Enabled ? FrontMain : FrontNone;
        b.Front.Fullscreen = true;
        b.Front.Sensitivity = 10;
        b.Front.Volume = 10;
        b.Front.RotorVolume = 3;
        b.Front.FootVolume = 6;
        b.Sounds.FootQuiet = 10 - b.Front.FootVolume;
        b.StaticCapacity = 540000;
        b.DynamicCapacity = 80000;
        b.ParticleCapacity = 60000;
        b.FxCapacity = b.ParticleCapacity * 6 * 2;
        b.HudCapacity = 60000;
        b.MaxWorkerCount = 6;
        b.ShaderLoops = 4;
        b.ShadowSize = (b.Config.Flags & FlagInteractive) ? 4096 : 2048;
        b.Cascades = (b.Config.Flags & FlagInteractive) ? 2 : 1;
        if (b.Config.Flags & FlagDpc)
        {
            b.MaxWorkerCount = MaxWorkers;
            b.ShaderLoops = 32;
            b.ShadowSize = 4096;
            b.Cascades = 2;
        }
        b.Statics = AllocateArray<DrawItem>(b.StaticCapacity);
        b.Particles = AllocateArray<Particle>(b.ParticleCapacity);
        for (int i = 0; i < 2; i++)
        {
            b.Packets[i].Dynamics = AllocateArray<DrawItem>(b.DynamicCapacity);
            b.Packets[i].FxVertices = AllocateArray<FxVertex>(b.FxCapacity);
            b.Packets[i].HudVertices = AllocateArray<FxVertex>(b.HudCapacity);
            if (!b.Packets[i].Dynamics || !b.Packets[i].FxVertices || !b.Packets[i].HudVertices) return false;
        }
        b.Dynamics = b.Packets[0].Dynamics;
        b.FxVertices = b.Packets[0].FxVertices;
        b.HudVertices = b.Packets[0].HudVertices;
        b.SortIndex = AllocateArray<int32_t>(b.ParticleCapacity);
        b.SortOrder = AllocateArray<int32_t>(b.ParticleCapacity);
        b.SortKey = AllocateArray<uint8_t>(b.ParticleCapacity);
        if (!b.SortIndex || !b.SortOrder || !b.SortKey) return false;
        b.Texels = AllocateArray<uint32_t>(StreamSize * StreamSize);
        if (!b.Statics || !b.Particles || !b.Texels) return false;
        b.SimBodies = AllocateArray<SimBody>(SimEntities);
        b.SimNext = AllocateArray<SimBody>(SimEntities);
        b.GridHead = AllocateArray<int32_t>(SimGrid * SimGrid);
        b.GridNext = AllocateArray<int32_t>(SimEntities);
        b.Bones = AllocateArray<Matrix>(SimCharacters * SimBones);
        if (!b.SimBodies || !b.SimNext || !b.GridHead || !b.GridNext || !b.Bones) return false;
        for (int32_t i = 0; i < SimEntities; i++)
        {
            SimBody& body = b.SimBodies[i];
            body.X = b.Rng.Range(0, static_cast<float>(SimGrid) - 0.01f);
            body.Z = b.Rng.Range(0, static_cast<float>(SimGrid) - 0.01f);
            body.VX = b.Rng.Range(-1, 1);
            body.VZ = b.Rng.Range(-1, 1);
            body.State = static_cast<uint32_t>(i) * 2654435761u;
            body.Heat = 0;
        }
        b.Fps = static_cast<FpsState*>(Allocate(sizeof(FpsState)));
        if (!b.Fps) return false;
        b.Fps->Terrain = AllocateArray<float>(TerrainSide * TerrainSide);
        b.Fps->Outer = AllocateArray<Box>(MaxOuter);
        b.Fps->Navigation = AllocateArray<NavMap>(1);
        if (!b.Fps->Terrain || !b.Fps->Outer || !b.Fps->Navigation) return false;
        GenerateIslandTerrain(b.Fps->Terrain);
        return true;
    }

    void BuildWorld(Bench& b)
    {
        BuildFps(b);
    }

    void Cleanup(Bench& bench)
    {
        if (bench.Pad.Dll) FreeLibrary(bench.Pad.Dll);
        if (bench.Pad.HidDll) FreeLibrary(bench.Pad.HidDll);
        bench.Pad = {};
        if (bench.Config.Flags == FlagInteractive) ReleasePreview(bench);
        if (bench.Injector)
        {
            __atomic_store_n(&bench.InjectorStop, 1, __ATOMIC_RELEASE);
            WaitForSingleObject(bench.Injector, 5000);
            CloseHandle(bench.Injector);
            bench.Injector = nullptr;
        }
        StopEngineThreads(bench);
        StopWorkers(bench);
        if (bench.Context) bench.Context->ClearState();
        SafeRelease(bench.AlphaBlend);
        SafeRelease(bench.Additive);
        SafeRelease(bench.DepthOff);
        SafeRelease(bench.DepthRead);
        SafeRelease(bench.DepthWrite);
        SafeRelease(bench.FxRaster);
        SafeRelease(bench.SolidRaster);
        SafeRelease(bench.ClampSampler);
        SafeRelease(bench.ShadowSampler);
        SafeRelease(bench.ShadowView);
        SafeRelease(bench.ShadowTarget);
        SafeRelease(bench.ShadowTexture);
        SafeRelease(bench.ShadowRaster);
        SafeRelease(bench.ShadowFrameBuffer);
        SafeRelease(bench.SkyPs);
        SafeRelease(bench.SkyVs);
        SafeRelease(bench.DepthSky);
        SafeRelease(bench.DepthWriteR);
        SafeRelease(bench.DepthReadR);
        SafeRelease(bench.DepthSkyR);
        SafeRelease(bench.MaterialArrayView);
        SafeRelease(bench.MaterialArray);
        SafeRelease(bench.NormalArrayView);
        SafeRelease(bench.NormalArray);
        SafeRelease(bench.WrapSampler);
        SafeRelease(bench.MaterialView);
        SafeRelease(bench.Material);
        SafeRelease(bench.ObjectBuffer);
        SafeRelease(bench.FrameBuffer);
        SafeRelease(bench.Labels);
        SafeRelease(bench.Lines);
        SafeRelease(bench.HudBuffer);
        SafeRelease(bench.FxBuffer);
        SafeRelease(bench.MeshBuffer);
        SafeRelease(bench.FxLayout);
        SafeRelease(bench.SceneLayout);
        SafeRelease(bench.PostPs);
        SafeRelease(bench.PostVs);
        SafeRelease(bench.FxPs);
        SafeRelease(bench.FxWorldPs);
        SafeRelease(bench.FxScreenVs);
        SafeRelease(bench.FxWorldVs);
        SafeRelease(bench.ScenePs);
        SafeRelease(bench.SceneVs);
        SafeRelease(bench.DepthView);
        SafeRelease(bench.Depth);
        SafeRelease(bench.SceneView);
        SafeRelease(bench.SceneTarget);
        SafeRelease(bench.SceneTexture);
        SafeRelease(bench.SceneMsaa);
        SafeRelease(bench.BackTarget);
        SafeRelease(bench.Chain);
        SafeRelease(bench.Context);
        SafeRelease(bench.Device);
        if (bench.Window && (bench.Config.Flags & (FlagHidden | FlagDpc | FlagInteractive)) == 0 && bench.Calls.AllowSetForegroundWindow) bench.Calls.AllowSetForegroundWindow(ASFW_ANY);
        if (bench.Window) bench.Calls.DestroyWindow(bench.Window);
        bench.Window = nullptr;
        if (bench.ClassRegistered) bench.Calls.UnregisterClassW(L"PaviseBench", bench.Instance);
        if (bench.Fps)
        {
            Release(bench.Fps->Navigation);
            Release(bench.Fps->Terrain);
            Release(bench.Fps->Outer);
            Release(bench.Fps);
        }
        Release(bench.Front.Saved);
        Release(bench.Texels);
        for (int i = 0; i < 2; i++)
        {
            Release(bench.Packets[i].HudVertices);
            Release(bench.Packets[i].FxVertices);
            Release(bench.Packets[i].Dynamics);
        }
        Release(bench.SortKey);
        Release(bench.SortOrder);
        Release(bench.SortIndex);
        Release(bench.Particles);
        Release(bench.SimBodies);
        Release(bench.SimNext);
        Release(bench.GridHead);
        Release(bench.GridNext);
        Release(bench.Bones);
        Release(bench.Statics);
        current = nullptr;
        FreeApi(bench.Calls);
    }
}

extern "C"
{
    __declspec(dllexport) int32_t PvBenchAbi() { return 5; }

    __declspec(dllexport) int32_t PvBenchRun(const BenchConfig* config, BenchFrame* frames, int32_t frameCapacity,
        BenchLatency* latencies, int32_t latencyCapacity, BenchOutcome* outcome)
    {
        if (!outcome || outcome->Size != static_cast<int32_t>(sizeof(BenchOutcome))) return StatusBadConfig;
        if (!config || config->Size != static_cast<int32_t>(sizeof(BenchConfig)) || !frames || frameCapacity <= 0
            || ((config->Flags & FlagInteractive) && config->Flags != FlagInteractive && (config->Flags != (FlagPostInput | FlagUncapped | FlagWaitRelease | FlagDpc | FlagInteractive)
                || config->Width != 0 || config->Height != 0))
            || config->Genre != GenreFps || config->Seconds <= 0 || config->Seconds > 600
            || config->WarmupMs < 0 || config->WarmupMs > 60000 || latencyCapacity < 0 || (latencyCapacity > 0 && !latencies) || current)
        {
            outcome->Status = StatusBadConfig;
            return StatusBadConfig;
        }
        Bench* bench = static_cast<Bench*>(Allocate(sizeof(Bench)));
        if (!bench) { outcome->Status = StatusMemory; return StatusMemory; }
        bench->Config = *config;
        bench->Outcome = outcome;
        bench->InjectorSeed = (config->Seed ? config->Seed : 1) * 747796405u + 1;
        LARGE_INTEGER frequency;
        QueryPerformanceFrequency(&frequency);
        outcome->Frequency = frequency.QuadPart;
        current = bench;
        int32_t status = StatusOk;
        if (!Prepare(*bench)) status = Fail(*bench, StatusMemory, 0, E_OUTOFMEMORY);
        else if (!LoadApi(bench->Calls)) status = Fail(*bench, StatusLoad, 0, HRESULT_FROM_WIN32(GetLastError()));
        else if (!CreateBenchWindow(*bench)) status = Fail(*bench, StatusWindow, 0, HRESULT_FROM_WIN32(GetLastError()));
        else if (!CreateDevice(*bench) || !CreateResources(*bench)) status = outcome->Status;
        else if (!StartWorkers(*bench)) status = Fail(*bench, StatusMemory, 1, HRESULT_FROM_WIN32(GetLastError()));
        else if (!StartEngineThreads(*bench)) status = Fail(*bench, StatusMemory, 5, HRESULT_FROM_WIN32(GetLastError()));
        if (status == StatusOk)
        {
            outcome->Workers = bench->WorkerCount;
            BuildWorld(*bench);
            if ((config->Flags & FlagInteractive) && !SaveMatchStart(*bench)) status = Fail(*bench, StatusMemory, 0, E_OUTOFMEMORY);
            if ((config->Flags & (FlagInjectInput | FlagPostInput)) != 0 && latencyCapacity > 0)
            {
                bench->Injector = CreateThread(nullptr, 64 * 1024, InjectorMain, bench, 0, nullptr);
                if (!bench->Injector) status = Fail(*bench, StatusMemory, 2, HRESULT_FROM_WIN32(GetLastError()));
            }
            if (status == StatusOk && bench->Front.Enabled)
            {
                wchar_t chapter[4] = {};
                if (GetEnvironmentVariableW(L"PAVISE_PREVIEW_CHAPTER", chapter, 4) == 1 && chapter[0] == L'2')
                    StartChapterTwo(*bench);
            }
            if (status == StatusOk) status = RunLoop(*bench, frames, frameCapacity, latencies, latencyCapacity);
        }
        outcome->Status = status;
        Cleanup(*bench);
        Release(bench);
        return status;
    }
}
