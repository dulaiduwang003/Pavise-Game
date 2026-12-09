// Pavise 性能台架的被测程序
// Pavise 用 Pavise.exe --bench 启动自己的一个副本 副本调用这里的 PvBenchRun 开全屏窗口跑一段游戏场景
// 场景是第一人称竞技场枪战 主线程吃单核 帧率高 枪口火光 曳光 命中火花 手雷爆炸 敌人跑动开火
// 逻辑线程更新游戏并组装一帧 渲染线程提交绘制并呈现 和真实引擎一样是两条线程 每帧互相唤醒一次
// 场景先画进 HDR 离屏目标 生成多级纹理做泛光 再做色调映射 最后画准星和界面
// 每帧记录呈现完成的 QPC 和 CPU 用时 输入延迟测量时另起一个线程按随机间隔发出 F24
// 从发出到窗口收到 再到对此作出反应的那一帧提交完成 三个时刻交给 C# 统计
// 统计 记录和结论都在 C# 里 这里只负责跑负载和计时
// 不链接 C 运行库 只导入 kernel32 user32 dxgi d3d11 d3dcompiler 都在运行时从系统目录加载
// 正式构建由 build.cmd 把目标文件链进 Pavise.exe 测试构建编成 DLL 从 NativeBenchImage.cs 落盘加载
// 构建与生成内嵌镜像见 tools/Build-Native.ps1

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_6.h>
#include <d3dcompiler.h>
#include <stddef.h>
#include <stdint.h>
#include <xmmintrin.h>

extern "C"
{
#ifdef PAVISE_NATIVE_STANDALONE
    // 单独编成 DLL 时编译器生成的清零和复制调用由这里提供 链进 exe 时由 PaviseEtw.cpp 的同名函数提供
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

    // 编成 DLL 时的入口 链进 exe 时不会被调用 名字和其他组件的入口分开
    BOOL WINAPI PaviseBenchDllMain(HINSTANCE, DWORD, LPVOID) { return TRUE; }
}

namespace
{
    // ---------------------------------------------------------------- 和 C# 交换的结构
    // 和 C# 侧 NativeBench 的结构逐字段一致 改动时两边一起改并把 Abi 加一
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
    };

    static_assert(sizeof(BenchConfig) == 32, "BenchConfig layout");
    static_assert(sizeof(BenchFrame) == 16, "BenchFrame layout");
    static_assert(sizeof(BenchLatency) == 24, "BenchLatency layout");
    static_assert(sizeof(BenchOutcome) == 320, "BenchOutcome layout");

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
        StatusClosed = 8
    };

    enum Flag : int32_t
    {
        FlagHidden = 1,
        FlagWarp = 2,
        FlagInjectInput = 4,
        FlagPostInput = 8,
        FlagUncapped = 16
    };

    enum Genre : int32_t
    {
        GenreFps = 0
    };

    const int64_t LostForegroundLimitMs = 1500;

    // ---------------------------------------------------------------- 运行时加载的系统函数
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

    // ---------------------------------------------------------------- 数学 没有数学库 用近似值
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
    float Clamp(float x, float lo, float hi) { return x < lo ? lo : x > hi ? hi : x; }
    float Lerp(float a, float b, float t) { return a + (b - a) * t; }

    // e 的负 x 次方 只用于平滑系数 x 在 0 到 10 之间足够准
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

    // 行向量约定 p * M 平移在第四行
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

    // 局部 x y z 轴分别映射到给定方向并缩放 再平移到 center
    Matrix Orient(Vec x, Vec y, Vec z, Vec center, Vec scale)
    {
        return Matrix{ { x.X * scale.X, x.Y * scale.X, x.Z * scale.X, 0,
                         y.X * scale.Y, y.Y * scale.Y, y.Z * scale.Y, 0,
                         z.X * scale.Z, z.Y * scale.Z, z.Z * scale.Z, 0,
                         center.X, center.Y, center.Z, 1 } };
    }

    Matrix Place(Vec center, Vec scale) { return Orient(V(1, 0, 0), V(0, 1, 0), V(0, 0, 1), center, scale); }

    // 绕竖直轴转到 forward 方向的摆放
    Matrix Facing(Vec forward, Vec center, Vec scale)
    {
        Vec f = Normalize(V(forward.X, 0, forward.Z));
        Vec r = V(f.Z, 0, -f.X);
        return Orient(r, V(0, 1, 0), f, center, scale);
    }

    // 局部 y 轴沿 a 到 b 的线段 用来画四肢和枪管
    Matrix Segment(Vec a, Vec b, float thickX, float thickZ, Vec side)
    {
        Vec axis = Sub(b, a);
        float length = Length(axis);
        Vec y = length > 1e-5f ? Mul(axis, 1.0f / length) : V(0, 1, 0);
        Vec z = Normalize(Cross(side, y));
        Vec x = Cross(y, z);
        return Orient(x, y, z, Mul(Add(a, b), 0.5f), V(thickX, length, thickZ));
    }

    Matrix LookAt(Vec eye, Vec target)
    {
        Vec z = Normalize(Sub(target, eye));
        Vec x = Normalize(Cross(V(0, 1, 0), z));
        Vec y = Cross(z, x);
        return Matrix{ { x.X, y.X, z.X, 0, x.Y, y.Y, z.Y, 0, x.Z, y.Z, z.Z, 0, -Dot(x, eye), -Dot(y, eye), -Dot(z, eye), 1 } };
    }

    Matrix Perspective(float fov, float aspect, float nearPlane, float farPlane)
    {
        float t = Cos(fov * 0.5f) / Sin(fov * 0.5f);
        return Matrix{ { t / aspect, 0, 0, 0, 0, t, 0, 0, 0, 0, farPlane / (farPlane - nearPlane), 1, 0, 0, -nearPlane * farPlane / (farPlane - nearPlane), 0 } };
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

    // ---------------------------------------------------------------- 着色器
    // 场景着色 三平面映射的程序材质 太阳阴影 PCF 软边 级联阴影放在同一张图集里左右排开 点光源 雾
    // 天空在不透明物体之后画 只填没有被遮住的像素
    const char SceneShader[] =
        "cbuffer Frame : register(b0) { row_major float4x4 vp; float4 eye; float4 settings; float4 sunDir; float4 sunColor; float4 ambient; float4 fogColor;\n"
        " float4 lightPos[8]; float4 lightColor[8]; float4 lightInfo; row_major float4x4 shadowVp[2]; float4 shadowInfo;\n"
        " float4 camRight; float4 camUp; float4 camForward; float4 skyColor; };\n"
        "cbuffer Object : register(b1) { row_major float4x4 world; float4 color; float4 params; };\n"
        "Texture2D<float4> detail : register(t0); Texture2DArray<float4> materials : register(t1); Texture2D<float> shadowMap : register(t2);\n"
        "SamplerState wrapSampler : register(s0); SamplerComparisonState shadowSampler : register(s2);\n"
        "struct In { float3 p:POSITION; float3 n:NORMAL; };\n"
        "struct Out { float4 p:SV_Position; float3 w:POSITION; float3 n:NORMAL; };\n"
        "Out VS(In v) { Out o; float4 w=mul(float4(v.p,1),world); o.p=mul(w,vp); o.w=w.xyz; o.n=mul(v.n,(float3x3)world); return o; }\n"
        "float3 Triplanar(float3 w, float3 n, float slice, float scale) { float3 b=abs(n); b/=(b.x+b.y+b.z);\n"
        " return materials.Sample(wrapSampler,float3(w.zy*scale,slice)).rgb*b.x+materials.Sample(wrapSampler,float3(w.xz*scale,slice)).rgb*b.y+materials.Sample(wrapSampler,float3(w.xy*scale,slice)).rgb*b.z; }\n"
        "float Shadow(float3 w, float3 n) { if(shadowInfo.x<0.5) return 1; float3 q=w+n*shadowInfo.w*40; float4 s=mul(float4(q,1),shadowVp[0]); float cascade=0;\n"
        " if(shadowInfo.y>1.5 && (abs(s.x)>0.97||abs(s.y)>0.97)) { s=mul(float4(q,1),shadowVp[1]); cascade=1; }\n"
        " if(abs(s.x)>1||abs(s.y)>1||s.z>1) return 1;\n"
        " float2 uv=s.xy*float2(0.5,-0.5)+0.5; uv.x=(uv.x+cascade)/shadowInfo.y; float sum=0;\n"
        " [unroll] for(int y=-1;y<=1;y++) [unroll] for(int x=-1;x<=1;x++) sum+=shadowMap.SampleCmpLevelZero(shadowSampler,uv+float2(x*shadowInfo.z/shadowInfo.y,y*shadowInfo.z),s.z-shadowInfo.w);\n"
        " return sum/9; }\n"
        "float4 PS(Out p):SV_Target {\n"
        " float3 n=normalize(p.n); float3 v=normalize(eye.xyz-p.w); float3 l=-sunDir.xyz; float3 base=color.rgb;\n"
        " float hasMat=step(0.5,params.w); float3 tex=Triplanar(p.w,n,max(params.w-1,0),max(params.z,0.01));\n"
        " base*=lerp(float3(1,1,1),tex*1.55,hasMat);\n"
        // 用材质亮度的屏幕空间导数扰动法线 砖缝 木纹 锈斑在阳光下有起伏
        " float h=dot(tex,float3(0.3,0.59,0.11))*hasMat; float3 dpx=ddx(p.w), dpy=ddy(p.w); float3 r1=cross(dpy,n), r2=cross(n,dpx); float det=dot(dpx,r1);\n"
        " float3 grad=sign(det)*(ddx(h)*r1+ddy(h)*r2); n=normalize(abs(det)*n-grad*1.6);\n"
        " base*=0.88+detail.Sample(wrapSampler,p.w.xz*0.031).g*0.24;\n"
        " float sun=saturate(dot(n,l))*Shadow(p.w,n);\n"
        // 半球环境光 上方天空色 下方地面反光 墙脚和物体底部压暗
        " float contact=lerp(saturate(0.55+p.w.y*0.35),1,saturate(n.y));\n"
        " float3 amb=lerp(ambient.rgb*float3(1.05,0.95,0.85)*0.7,ambient.rgb*1.1,n.y*0.5+0.5)*contact;\n"
        " float3 lit=base*(amb+sunColor.rgb*sun);\n"
        " float3 hv=normalize(l+v); float fres=pow(1-saturate(dot(n,v)),5);\n"
        " lit+=sunColor.rgb*pow(saturate(dot(n,hv)),40+params.y*30)*params.y*sun*(0.6+h);\n"
        // 高光强的物体 玻璃 水坑 车漆 反射天空
        " float3 rd=reflect(-v,n); lit+=lerp(fogColor.rgb,skyColor.rgb,saturate(rd.y*2))*(0.04+fres)*saturate(params.y-0.9)*0.45;\n"
        " [loop] for(int i=0;i<(int)lightInfo.x;i++){ float3 d=lightPos[i].xyz-p.w; float dist=length(d); float att=saturate(1-dist/lightPos[i].w); att*=att;\n"
        "  lit+=base*lightColor[i].rgb*lightColor[i].w*att*(saturate(dot(n,d/max(dist,0.001)))*0.8+0.2); }\n"
        " float extra=0; [loop] for(int k=0;k<(int)settings.x;k++){ float f=k+1; extra+=sin(p.w.x*0.37*f+settings.y*0.5)*cos(p.w.z*0.29*f+p.w.y*0.11)*0.0035; }\n"
        " lit+=extra*base; float glow=saturate(params.x); lit=lerp(lit,color.rgb*params.x*5,glow);\n"
        " float fog=1-exp(-length(eye.xyz-p.w)*settings.w);\n"
        " return float4(lerp(lit,fogColor.rgb,fog*(1-glow*0.6)),1); }\n"
        "struct SkyOut { float4 p:SV_Position; float2 c:TEXCOORD; };\n"
        "SkyOut VSSky(uint id:SV_VertexID) { SkyOut o; float2 uv=float2((id<<1)&2,id&2); o.c=uv*float2(2,-2)+float2(-1,1); o.p=float4(o.c,1,1); return o; }\n"
        "float4 PSSky(SkyOut i):SV_Target { float3 d=normalize(camForward.xyz+i.c.x*camRight.xyz*camRight.w+i.c.y*camUp.xyz*camUp.w);\n"
        " float up=saturate(d.y); float3 sky=lerp(fogColor.rgb,skyColor.rgb,pow(up,0.45));\n"
        " float sun=saturate(dot(d,-sunDir.xyz)); sky+=sunColor.rgb*(pow(sun,900)*8+pow(sun,10)*0.1);\n"
        " float2 cp=d.xz/max(d.y,0.06)*0.55+settings.y*0.012;\n"
        " float cloud=saturate((sin(cp.x*1.7)*sin(cp.y*1.3)+sin(cp.x*3.1+cp.y*2.3)*0.5+sin(cp.x*7.3-cp.y*5.1)*0.25+sin(cp.x*15.1+cp.y*13.7)*0.12)*0.55+0.05);\n"
        " float3 cloudColor=ambient.rgb*1.6+sunColor.rgb*0.25*(0.6+0.4*sun);\n"
        " sky=lerp(sky,cloudColor,cloud*smoothstep(0.02,0.35,d.y)*0.85);\n"
        " return float4(sky,1); }\n";

    const char FxShader[] =
        "cbuffer Frame : register(b0) { row_major float4x4 vp; };\n"
        "struct In { float3 p:POSITION; float4 c:COLOR; };\n"
        "struct Out { float4 p:SV_Position; float4 c:COLOR; };\n"
        "Out VSWorld(In v) { Out o; o.p=mul(float4(v.p,1),vp); o.c=v.c; return o; }\n"
        "Out VSScreen(In v) { Out o; o.p=float4(v.p.xy,0,1); o.c=v.c; return o; }\n"
        "float4 PSFx(Out p):SV_Target { return p.c; }\n";

    // 后期 FXAA 抗锯齿 泛光取多级纹理的低层 色调映射 暗角
    const char PostShader[] =
        "cbuffer Frame : register(b0) { row_major float4x4 vp; float4 eye; float4 settings; };\n"
        "Texture2D<float4> scene : register(t0); SamplerState clampSampler : register(s1);\n"
        "struct Out { float4 p:SV_Position; float2 uv:TEXCOORD; };\n"
        "Out VSPost(uint id:SV_VertexID) { Out o; float2 uv=float2((id<<1)&2,id&2); o.uv=uv; o.p=float4(uv*float2(2,-2)+float2(-1,1),0,1); return o; }\n"
        "float3 Tone(float3 c) { c=max(c,0); return saturate(c*(2.51*c+0.03)/(c*(2.43*c+0.59)+0.14)); }\n"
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
        " float3 c=(lb<lmin||lb>lmax)?a:b;\n"
        " float3 bloom=scene.SampleLevel(clampSampler,i.uv,2).rgb*0.4+scene.SampleLevel(clampSampler,i.uv,4).rgb*0.35+scene.SampleLevel(clampSampler,i.uv,6).rgb*0.25;\n"
        " c+=Tone(max(bloom-0.7,0)*0.8)*0.55;\n"
        " float2 d=i.uv-0.5; c*=1-dot(d,d)*0.7; c=lerp(c,float3(1,1,1),settings.z*0.1);\n"
        " return float4(pow(saturate(c),1/2.2),1); }\n";

    // ---------------------------------------------------------------- 场景数据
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
        MeshCount = 4
    };

    struct MeshRange
    {
        UINT First, Count;
    };

    // 一次绘制 世界矩阵 颜色 参数 x 自发光 y 高光 z 材质缩放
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
        ParticleEmber = 6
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
    // 世界模拟的固定工作量 真实游戏每帧 CPU 的大头是逻辑 AI 物理和动画 不是提交绘制
    // 工作量固定不按时间调节 CPU 被后台抢走多少 帧率就掉多少 调度和后台压制的差别才测得出来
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

    // ---------------------------------------------------------------- 各类型的游戏状态
    struct Box
    {
        Vec Min, Max;
    };

    const int32_t BotCount = 24;
    const int32_t MaxGrenades = 12;
    const int32_t MaxDecals = 160;
    const int32_t MaxCovers = 640;
    // 镜头路线的转角数 一圈约 380 米 按交火时的速度要跑两分钟左右
    const int32_t PathCount = 20;
    const int32_t MaxShells = 8;
    const int32_t MaxFires = 8;
    // 掩体的空间网格 粒子碰撞只查自己所在的格子 每格 4 米 覆盖 -64 到 64
    const int32_t GridSize = 32;
    const float GridCell = 4.0f;
    const int32_t MaxGridItems = 8192;

    // 人形角色 红蓝两队的士兵 Move 是实际移动速度 Facing 是身体朝向 两者不同时是侧移或后退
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
        float Crouch;
        float WantCrouch;
        float Strafe;
        float StrafeTimer;
        float Reload;
        float Think;
        float GrenadeTimer;
        int32_t Team;
        int32_t Visible;
        int32_t Enemy;
        int32_t Ammo;
        int32_t Burst;
    };

    struct Grenade
    {
        Vec P, V;
        float Fuse, Spin;
        int32_t Team, Active;
    };

    // 弹孔和爆炸焦痕 Kind 0 弹孔 1 焦痕
    struct Decal
    {
        Vec P, N;
        float Life;
        int32_t Kind;
    };

    struct Shell
    {
        Vec P, V, Target;
        float Delay;
        int32_t Active;
    };

    struct KillEntry
    {
        int32_t KillerTeam, VictimTeam;
        float Age;
        int32_t Head;
    };

    struct FpsState
    {
        Box* Covers;
        int32_t CoverCount;
        Actor Bots[BotCount];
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
        float GrenadeTimer;
        int32_t Ammo;
        int32_t Reserve;
        float HitMarker;
        float KillMarker;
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
        KillEntry Kills[5];
        int32_t KillCount;
        int32_t Score[2];
        Vec Lamps[16];
        int32_t LampCount;
        // 炮击 一轮落几发 炮弹从天上带着烟迹落下
        Shell Shells[MaxShells];
        float ArtilleryTimer, BarrageGap;
        int32_t BarrageLeft, BarrageTeam;
        Vec BarrageCenter;
        // 燃烧的车辆残骸 持续冒火和黑烟
        Vec Fires[MaxFires];
        int32_t FireCount;
        float FireCarry, SmokeCarry, EmberCarry, AmbientCarry;
        int16_t GridStart[GridSize * GridSize];
        int16_t GridCount[GridSize * GridSize];
        int16_t GridItems[MaxGridItems];
    };

    // 逻辑线程交给渲染线程的一帧 一共两份轮换 渲染线程画其中一份时 逻辑线程在写另一份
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
        bool React, Measuring;
    };

    struct Bench
    {
        Api Calls;
        BenchConfig Config;
        BenchOutcome* Outcome;
        HINSTANCE Instance;
        HWND Window;
        bool ClassRegistered;
        int32_t Width, Height;
        // 设备与资源
        ID3D11Device* Device;
        ID3D11DeviceContext* Context;
        IDXGISwapChain1* Chain;
        ID3D11RenderTargetView* BackTarget;
        ID3D11Texture2D* SceneTexture;
        ID3D11RenderTargetView* SceneTarget;
        ID3D11ShaderResourceView* SceneView;
        ID3D11Texture2D* Depth;
        ID3D11DepthStencilView* DepthView;
        ID3D11VertexShader* SceneVs;
        ID3D11PixelShader* ScenePs;
        ID3D11VertexShader* FxWorldVs;
        ID3D11VertexShader* FxScreenVs;
        ID3D11PixelShader* FxPs;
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
        ID3D11Texture2D* MaterialArray;
        ID3D11ShaderResourceView* MaterialArrayView;
        int32_t ShadowSize, Cascades;
        Matrix ShadowViewProjection[2];
        float SkyColor[3];
        // 引擎后台线程 音频混音和资源流式解压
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
        MeshRange Meshes[MeshCount];
        // 场景
        DrawItem* Statics;
        int32_t StaticCount, StaticCapacity;
        DrawItem* Dynamics;
        int32_t DynamicCount, DynamicCapacity;
        Particle* Particles;
        int32_t ParticleCapacity, ParticleCursor;
        // 半透明粒子按远近排序后再画 和真实游戏一样
        int32_t* SortIndex;
        int32_t* SortOrder;
        uint8_t* SortKey;
        FxVertex* FxVertices;
        int32_t FxCapacity, FxAdditive, FxAlpha;
        FxVertex* HudVertices;
        int32_t HudCapacity, HudCount;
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
        // 线程
        Worker Workers[MaxWorkers];
        int32_t WorkerCount;
        int32_t MaxWorkerCount;
        HANDLE WorkersDone;
        volatile long WorkersRemaining;
        volatile long WorkersStop;
        JobFunction Job;
        int32_t JobCount;
        // 世界模拟 主线程跑逻辑和空间网格 任务线程跑群体 AI 和骨骼动画
        SimBody* SimBodies;
        SimBody* SimNext;
        int32_t* GridHead;
        int32_t* GridNext;
        Matrix* Bones;
        volatile long SimChecksum;
        // 输入延迟 同一时刻最多一次未完成的输入
        HANDLE Injector;
        volatile long InjectorStop;
        volatile long Measuring;
        volatile int64_t PendingPosted;
        volatile int64_t PendingReceived;
        uint32_t InjectorSeed;
        volatile long Closed;
        int64_t LastEscape;
        // 逻辑线程和渲染线程 和真实引擎一样分开 逻辑线程更新游戏并组装一帧 渲染线程提交绘制并呈现
        // 逻辑线程最多领先一帧 两边每帧互相唤醒一次
        FramePacket Packets[2];
        FramePacket* Pending;
        int32_t WriteIndex;
        HANDLE RenderThread, FrameReady, RenderIdle;
        volatile long RenderStop, RenderFailed;
        HRESULT RenderHr;
        // 下面这些只有渲染线程写 逻辑线程在渲染线程空闲后才读
        BenchFrame* Frames;
        BenchLatency* LatencyRecords;
        int32_t FrameCapacity, LatencyCapacity, LatencyCount;
        volatile long FrameCount;
        long long DrawSum;
        int64_t LastPresent, ReactedPosted;
    };

    Bench* current;

    // ---------------------------------------------------------------- 线程池 一次分发一个任务 主线程也领一份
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

    // ---------------------------------------------------------------- 场景组装
    DrawItem* AddItem(DrawItem* list, int32_t& count, int32_t capacity, const Matrix& world, float r, float g, float b, int32_t mesh)
    {
        if (count >= capacity) return nullptr;
        DrawItem& item = list[count++];
        item.World = world;
        item.Color[0] = r; item.Color[1] = g; item.Color[2] = b; item.Color[3] = 1;
        item.Params[0] = 0; item.Params[1] = 0.25f; item.Params[2] = 0; item.Params[3] = 0;
        item.Mesh = mesh;
        // 包围球半径取三个轴缩放里最大的 立方体对角线一半约 0.87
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
    // 程序材质 图集里的层号和三平面映射的缩放
    // 0 水泥 1 砖墙 2 草地 3 木板 4 金属板 5 屋瓦 6 沥青 7 夯土 8 帆布 9 锈铁 10 地砖
    enum Material : int32_t
    {
        MaterialConcrete = 0, MaterialBrick = 1, MaterialGrass = 2, MaterialWood = 3, MaterialMetal = 4, MaterialRoof = 5,
        MaterialAsphalt = 6, MaterialDirt = 7, MaterialFabric = 8, MaterialRust = 9, MaterialTiles = 10, MaterialCount = 11
    };
    void Surface(DrawItem* item, int32_t material, float scale) { if (item) { item->Params[3] = static_cast<float>(material + 1); item->Params[2] = scale; } }
    void Shiny(DrawItem* item, float specular) { if (item) item->Params[1] = specular; }

    Particle* Spawn(Bench& b, int32_t kind, Vec p, Vec v, float r, float g, float bl, float size, float life)
    {
        Particle& particle = b.Particles[b.ParticleCursor];
        b.ParticleCursor = (b.ParticleCursor + 1) % b.ParticleCapacity;
        particle.X = p.X; particle.Y = p.Y; particle.Z = p.Z;
        particle.Vx = v.X; particle.Vy = v.Y; particle.Vz = v.Z;
        particle.R = r; particle.G = g; particle.B = bl;
        particle.Size = size;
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

    // 本帧的固定光源候选 篝火 塔顶水晶 路灯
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

    // 爆炸 火球 火花 碎块 冲击波 地面扬尘 黑烟 规模按 scale 放大
    void Explosion(Bench& b, Vec p, float scale)
    {
        int fire = static_cast<int>(120 * scale), sparks = static_cast<int>(80 * scale), smoke = static_cast<int>(55 * scale), debris = static_cast<int>(50 * scale);
        for (int i = 0; i < fire; i++)
        {
            Vec d = Normalize(V(b.Rng.Range(-1, 1), b.Rng.Range(-0.2f, 1), b.Rng.Range(-1, 1)));
            Particle* f = Spawn(b, ParticleGlow, p, Mul(d, b.Rng.Range(2, 9) * scale), 1.0f, b.Rng.Range(0.3f, 0.6f), 0.1f, b.Rng.Range(0.6f, 1.5f) * scale, b.Rng.Range(0.3f, 0.8f));
            f->Drag = 2.5f;
            f->Gravity = -1.5f;
        }
        for (int i = 0; i < sparks; i++)
        {
            Vec d = Normalize(V(b.Rng.Range(-1, 1), b.Rng.Range(0.2f, 1.2f), b.Rng.Range(-1, 1)));
            Particle* spark = Spawn(b, ParticleSpark, p, Mul(d, b.Rng.Range(10, 24) * scale), 1.0f, 0.75f, 0.35f, 0.05f, b.Rng.Range(0.6f, 1.4f));
            spark->Gravity = 14;
            spark->Stretch = 0.035f;
        }
        for (int i = 0; i < debris; i++)
        {
            Vec d = Normalize(V(b.Rng.Range(-1, 1), b.Rng.Range(0.3f, 1.4f), b.Rng.Range(-1, 1)));
            float tone = b.Rng.Range(0.12f, 0.3f);
            Particle* chunk = Spawn(b, ParticleDebris, Add(p, V(0, 0.2f, 0)), Mul(d, b.Rng.Range(5, 16) * scale), tone, tone * 0.92f, tone * 0.85f, b.Rng.Range(0.04f, 0.12f) * scale, b.Rng.Range(2.0f, 3.5f));
            chunk->Gravity = 12;
            chunk->Drag = 0.2f;
        }
        for (int i = 0; i < smoke; i++)
        {
            Vec d = V(b.Rng.Range(-1, 1), b.Rng.Range(0.5f, 1.5f), b.Rng.Range(-1, 1));
            float tone = b.Rng.Range(0.1f, 0.2f);
            Particle* puff = Spawn(b, ParticleSmoke, Mad(p, d, 0.6f * scale), Mul(d, 1.8f * scale), tone, tone * 0.95f, tone * 0.9f, b.Rng.Range(1.2f, 2.6f) * scale, b.Rng.Range(2.5f, 4.5f));
            puff->Drag = 0.6f;
            puff->Gravity = -0.8f;
        }
        // 冲击波一圈亮光 和贴地扩散的尘土
        for (int i = 0; i < 48; i++)
        {
            float angle = i * (2 * Pi / 48);
            Vec d = V(Cos(angle), 0.05f, Sin(angle));
            Particle* ring = Spawn(b, ParticleGlow, Add(p, V(0, 0.3f, 0)), Mul(d, 22 * scale), 1.0f, 0.85f, 0.6f, 0.5f * scale, 0.16f);
            ring->Drag = 4;
            Particle* dust = Spawn(b, ParticleSmoke, V(p.X, 0.3f, p.Z), Mul(d, b.Rng.Range(5, 8) * scale), 0.46f, 0.41f, 0.34f, 0.7f * scale, b.Rng.Range(1.6f, 2.6f));
            dust->Drag = 1.6f;
            dust->Gravity = -0.15f;
        }
        AddLight(b, Add(p, V(0, 1, 0)), 22 * scale, 1.0f, 0.55f, 0.2f, 9, 0.45f);
    }

    // ---------------------------------------------------------------- 人形角色动画
    // 姿态按角色自己的 右 上 前 三个方向搭 倒地时把上和前绕右轴转过去 整个身体一起向后倒
    // 腿按移动方向摆 上身按瞄准方向转 侧移和后退时腿和上身朝向不同 膝盖总是向后弯
    // 枪一直在手上 跑动时低姿持枪 瞄准时抵肩 换弹时左手去取弹匣 手臂按固定长度解算肘部 不会拉长或插进身体
    struct ActorPose
    {
        Vec Root, Right, Up, Forward;
        float HipHeight, Lean, Moving, Crouch;
    };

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
            Vec turnedUp = Sub(Mul(up, Cos(angle)), Mul(f, Sin(angle)));
            Vec turnedForward = Add(Mul(f, Cos(angle)), Mul(up, Sin(angle)));
            up = turnedUp;
            f = turnedForward;
            // 躺下后身体有厚度 抬高一点 过几秒尸体慢慢沉下去再重生
            float sink = a.Dead > 3.6f ? (a.Dead - 3.6f) * 0.5f : 0;
            pose.Root = Add(a.P, V(0, 0.13f * fall - sink, 0));
        }
        pose.Right = Normalize(Cross(up, f));
        pose.Up = up;
        pose.Forward = f;
        pose.Moving = a.Dead > 0 ? 0 : Clamp(Length(a.Move) / 4.2f, 0, 1);
        pose.Crouch = a.Dead > 0 ? 0 : a.Crouch;
        float bob = (Abs(Sin(a.Phase)) - 0.6f) * 0.07f * pose.Moving;
        pose.HipHeight = Lerp(0.98f, 0.62f, pose.Crouch) + bob;
        pose.Lean = 0.06f + 0.16f * pose.Moving * (1 - a.Aim * 0.6f) + 0.22f * pose.Crouch - Max(0.0f, a.Hit) * 0.8f;
        return pose;
    }

    // 角色手里的枪按 0.85 缩放 枪托端到枪口约 0.93 米
    const float RifleScale = 0.85f;
    const float RifleLength = (0.42f + 0.67f) * 0.85f;

    // 枪托位置和枪口方向 举枪时指向瞄准俯仰 跑动时枪口朝左下 换弹时枪身侧倾
    void ActorGun(const Actor& a, const ActorPose& pose, Vec& stock, Vec& dir)
    {
        Vec spineUp = Normalize(Mad(pose.Up, pose.Forward, pose.Lean));
        Vec hip = Mad(pose.Root, pose.Up, pose.HipHeight);
        Vec chest = Mad(hip, spineUp, 0.52f);
        float aim = a.Dead > 0 ? 0 : a.Aim;
        float reload = a.Reload > 0 && a.Dead <= 0 ? 1.0f : 0.0f;
        float pitch = Lerp(-0.55f, a.AimPitch, aim) - reload * 0.3f;
        float across = Lerp(-0.5f, 0.0f, aim) - reload * 0.25f;
        dir = Normalize(Add(Add(Mul(pose.Forward, Cos(pitch)), Mul(pose.Up, Sin(pitch))), Mul(pose.Right, across)));
        stock = Add(Add(chest, Mul(pose.Right, Lerp(0.18f, 0.12f, aim))), Mul(spineUp, Lerp(-0.12f, 0.08f, aim)));
        stock = Mad(stock, pose.Forward, Lerp(0.12f, 0.06f, aim));
    }

    Vec ActorChest(const Actor& a) { return Add(a.P, V(0, Lerp(1.38f, 0.98f, a.Crouch), 0)); }
    Vec ActorHead(const Actor& a) { return Add(a.P, V(0, Lerp(1.86f, 1.42f, a.Crouch), 0)); }

    // 两节手臂 肩到手的距离超出臂长时把手收回来 肘部朝下朝外
    void DrawArm(Bench& b, Vec shoulder, Vec hand, Vec bendDir, float r, float g, float bl, float gr, float gg, float gb, bool band, float br, float bgc, float bb, bool detail)
    {
        const float upper = 0.33f, fore = 0.31f;
        Vec reach = Sub(hand, shoulder);
        float distance = Length(reach);
        if (distance > upper + fore - 0.01f) { hand = Mad(shoulder, reach, (upper + fore - 0.01f) / distance); distance = upper + fore - 0.01f; }
        // 余弦定理求肘部离肩手连线的距离
        float along = (upper * upper - fore * fore + distance * distance) / (2 * Max(distance, 0.01f));
        float out = Sqrt(Max(0.0f, upper * upper - along * along));
        Vec axis = distance > 1e-4f ? Mul(reach, 1.0f / distance) : V(0, -1, 0);
        Vec bend = Normalize(Sub(bendDir, Mul(axis, Dot(bendDir, axis))));
        Vec elbow = Add(Mad(shoulder, axis, along), Mul(bend, out));
        Vec side = Normalize(Cross(axis, bend));
        Dynamic(b, Place(shoulder, V(0.19f, 0.19f, 0.19f)), r, g, bl, MeshSphere);
        Dynamic(b, Segment(shoulder, elbow, 0.14f, 0.14f, side), r, g, bl, MeshCylinder);
        if (band) Glow(Dynamic(b, Segment(Mad(shoulder, Sub(elbow, shoulder), 0.35f), Mad(shoulder, Sub(elbow, shoulder), 0.6f), 0.15f, 0.15f, side), br, bgc, bb, MeshCylinder), 0.12f);
        // 护肘
        Dynamic(b, Place(elbow, V(0.15f, 0.15f, 0.15f)), 0.12f, 0.12f, 0.11f, MeshSphere);
        Dynamic(b, Segment(elbow, hand, 0.12f, 0.12f, side), r * 0.95f, g * 0.95f, bl * 0.95f, MeshCylinder);
        if (!detail)
        {
            Dynamic(b, Place(hand, V(0.11f, 0.12f, 0.11f)), gr, gg, gb, MeshSphere);
            return;
        }
        // 近处画出手套 手背 并拢的四指 拇指 袖口
        Vec foreDir = Normalize(Sub(hand, elbow));
        Dynamic(b, Segment(Mad(hand, foreDir, -0.09f), Mad(hand, foreDir, -0.05f), 0.13f, 0.13f, side), r * 0.8f, g * 0.8f, bl * 0.8f, MeshCylinder);
        Dynamic(b, Segment(Mad(hand, foreDir, -0.04f), Mad(hand, foreDir, 0.05f), 0.095f, 0.05f, side), gr, gg, gb);
        Dynamic(b, Segment(Add(Mad(hand, foreDir, 0.04f), Mul(bend, -0.015f)), Add(Mad(hand, foreDir, 0.11f), Mul(bend, -0.035f)), 0.088f, 0.04f, side), gr * 0.9f, gg * 0.9f, gb * 0.9f);
        Dynamic(b, Segment(Add(Mad(hand, foreDir, -0.01f), Mul(side, 0.04f)), Add(Add(Mad(hand, foreDir, 0.05f), Mul(side, 0.065f)), Mul(bend, -0.03f)), 0.03f, 0.03f, foreDir), gr, gg, gb, MeshCylinder);
    }

    // 步枪 坐标以机匣中心为原点 x 向右 y 向上 z 朝枪口 单位米 k 是整体缩放
    // detail 为真时画出导轨齿 散热孔 抛壳窗 拉机柄 扳机护圈 准星 消焰器槽 前握把 弹匣底板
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

    void DrawRifle(Bench& b, const RifleFrame& g, bool detail, bool magOn, Vec magShift, bool tan)
    {
        float fr = tan ? 0.45f : 0.13f, fg = tan ? 0.38f : 0.13f, fb = tan ? 0.27f : 0.14f;
        DrawItem* upper = RifleBox(b, g, 0, 0.02f, 0, 0.06f, 0.07f, 0.38f, 0.19f, 0.19f, 0.2f);
        Surface(upper, MaterialMetal, 7);
        Shiny(upper, 1.0f);
        DrawItem* lower = RifleBox(b, g, 0, -0.045f, -0.03f, 0.055f, 0.06f, 0.24f, 0.17f, 0.17f, 0.18f);
        Shiny(lower, 0.8f);
        DrawItem* guard = RifleBox(b, g, 0, 0.015f, 0.3f, 0.068f, 0.075f, 0.24f, fr, fg, fb);
        Surface(guard, MaterialMetal, 9);
        Shiny(RifleRod(b, g, 0, 0.015f, 0.41f, 0, 0.015f, 0.6f, 0.024f, 0.024f, 0.07f, 0.07f, 0.08f, MeshCylinder), 1.4f);
        RifleRod(b, g, 0, 0.015f, 0.6f, 0, 0.015f, 0.67f, 0.036f, 0.036f, 0.05f, 0.05f, 0.05f, MeshCylinder);
        RifleBox(b, g, 0, 0.068f, 0.05f, 0.036f, 0.018f, 0.62f, 0.08f, 0.08f, 0.08f);
        // 弹匣 两节拼出弧度
        if (magOn)
        {
            Vec m0 = Add(RifleAt(g, 0, -0.07f, 0.03f), magShift), m1 = Add(RifleAt(g, 0, -0.16f, 0.055f), magShift), m2 = Add(RifleAt(g, 0, -0.245f, 0.1f), magShift);
            Dynamic(b, Segment(m0, m1, 0.034f * g.K, 0.075f * g.K, g.R), 0.12f, 0.11f, 0.1f);
            Dynamic(b, Segment(m1, m2, 0.034f * g.K, 0.072f * g.K, g.R), 0.12f, 0.11f, 0.1f);
            if (detail) Dynamic(b, Segment(m2, Mad(m2, Normalize(Sub(m2, m1)), 0.012f * g.K), 0.042f * g.K, 0.085f * g.K, g.R), 0.06f, 0.06f, 0.06f);
        }
        // 握把 枪托 缓冲管 托底板
        RifleRod(b, g, 0, -0.07f, -0.1f, 0, -0.18f, -0.135f, 0.034f, 0.055f, 0.1f, 0.1f, 0.1f, MeshCube);
        Shiny(RifleRod(b, g, 0, 0.01f, -0.19f, 0, 0.01f, -0.34f, 0.03f, 0.03f, 0.14f, 0.14f, 0.15f, MeshCylinder), 1.0f);
        RifleBox(b, g, 0, -0.012f, -0.33f, 0.05f, 0.1f, 0.17f, fr, fg, fb);
        RifleBox(b, g, 0, -0.015f, -0.42f, 0.052f, 0.11f, 0.02f, 0.05f, 0.05f, 0.05f);
        // 红点瞄具 镜座 镜片
        RifleBox(b, g, 0, 0.083f, -0.03f, 0.034f, 0.03f, 0.05f, 0.1f, 0.1f, 0.1f);
        RifleBox(b, g, 0, 0.11f, -0.03f, 0.046f, 0.05f, 0.085f, 0.08f, 0.08f, 0.09f);
        Shiny(RifleBox(b, g, 0, 0.115f, 0.0135f, 0.034f, 0.034f, 0.004f, 0.12f, 0.16f, 0.2f), 3.0f);
        if (!detail) return;
        for (int k = 0; k < 9; k++)
            RifleBox(b, g, 0, 0.079f, -0.16f + k * 0.04f, 0.042f, 0.008f, 0.014f, 0.06f, 0.06f, 0.06f);
        for (int side = -1; side <= 1; side += 2)
            for (int k = 0; k < 4; k++)
                RifleBox(b, g, side * 0.0345f, 0.012f, 0.22f + k * 0.05f, 0.004f, 0.018f, 0.032f, 0.04f, 0.04f, 0.04f);
        RifleBox(b, g, 0.031f, 0.025f, 0.0f, 0.004f, 0.026f, 0.07f, 0.04f, 0.04f, 0.04f);
        RifleRod(b, g, 0.034f, 0.035f, -0.09f, 0.044f, 0.035f, -0.09f, 0.018f, 0.018f, 0.2f, 0.2f, 0.2f, MeshCylinder);
        RifleBox(b, g, 0, 0.058f, -0.19f, 0.045f, 0.012f, 0.03f, 0.14f, 0.14f, 0.15f);
        RifleBox(b, g, 0, -0.098f, -0.045f, 0.012f, 0.008f, 0.075f, 0.12f, 0.12f, 0.12f);
        RifleBox(b, g, 0, -0.085f, -0.04f, 0.007f, 0.028f, 0.007f, 0.2f, 0.2f, 0.2f);
        RifleBox(b, g, 0, 0.042f, 0.43f, 0.03f, 0.035f, 0.03f, 0.1f, 0.1f, 0.1f);
        RifleBox(b, g, 0, 0.075f, 0.43f, 0.01f, 0.04f, 0.01f, 0.1f, 0.1f, 0.1f);
        for (int k = 0; k < 4; k++)
        {
            float angle = k * (Pi * 0.5f) + Pi * 0.25f;
            RifleBox(b, g, Cos(angle) * 0.017f, 0.015f + Sin(angle) * 0.017f, 0.64f, 0.006f, 0.006f, 0.04f, 0.02f, 0.02f, 0.02f);
        }
        RifleRod(b, g, 0, -0.025f, 0.33f, 0, -0.12f, 0.345f, 0.03f, 0.03f, 0.1f, 0.1f, 0.1f, MeshCylinder);
    }

    void DrawLeg(Bench& b, const Actor& a, const ActorPose& pose, Vec hip, int side, float forwardShare, float sideShare,
        float pr, float pg, float pb)
    {
        Vec up = pose.Up, f = pose.Forward, r = pose.Right;
        float phase = a.Phase + (side > 0 ? 0 : Pi);
        float moving = pose.Moving, crouch = pose.Crouch;
        float swing = Sin(phase) * 0.8f * moving;
        float lift = Max(0.0f, Sin(phase + 1.35f));
        // 蹲下时一条腿跪地 另一条腿立膝
        float kneel = side > 0 ? 1.0f : 0.55f;
        float thigh = swing * forwardShare + crouch * 1.05f * kneel - crouch * (side > 0 ? 0.0f : 0.35f);
        float bend = (0.1f + lift * 1.4f) * moving + 0.06f + crouch * (side > 0 ? 1.95f : 1.25f);
        float lateral = swing * sideShare * 0.7f;
        Vec hipJoint = Mad(hip, r, side * 0.13f);
        Vec thighDir = Normalize(Add(Add(Mul(up, -Cos(thigh)), Mul(f, Sin(thigh))), Mul(r, Sin(lateral) + side * 0.035f)));
        Vec knee = Mad(hipJoint, thighDir, 0.47f);
        float shinAngle = thigh - bend;
        Vec shinDir = Normalize(Add(Add(Mul(up, -Cos(shinAngle)), Mul(f, Sin(shinAngle))), Mul(r, Sin(lateral))));
        Vec ankle = Mad(knee, shinDir, 0.45f);
        Dynamic(b, Segment(hipJoint, knee, 0.21f, 0.22f, r), pr, pg, pb, MeshCylinder);
        Dynamic(b, Place(Mad(knee, f, 0.04f), V(0.19f, 0.19f, 0.19f)), pr * 0.55f, pg * 0.55f, pb * 0.55f, MeshSphere);
        Dynamic(b, Segment(knee, Mad(knee, shinDir, 0.3f), 0.17f, 0.17f, r), pr * 0.92f, pg * 0.92f, pb * 0.92f, MeshCylinder);
        // 靴筒和靴子 脚尖在抬脚时朝下
        Dynamic(b, Segment(Mad(knee, shinDir, 0.26f), ankle, 0.18f, 0.18f, r), 0.17f, 0.15f, 0.12f, MeshCylinder);
        float toePitch = lift * 0.7f * moving;
        Vec footDir = Normalize(Add(Mul(f, Cos(toePitch)), Mul(up, -Sin(toePitch))));
        Vec heel = Add(ankle, Mul(up, -0.04f));
        Shiny(Dynamic(b, Segment(Mad(heel, footDir, -0.07f), Mad(heel, footDir, 0.21f), 0.13f, 0.11f, r), 0.12f, 0.11f, 0.1f), 0.5f);
    }

    struct TeamLook
    {
        float Shirt[3], Vest[3], Pants[3], Helmet[3], Band[3];
    };

    // 红方 沙色便服和橄榄色背心 蓝方 深色迷彩和黑色背心
    const TeamLook Looks[2] = {
        { { 0.58f, 0.49f, 0.34f }, { 0.33f, 0.34f, 0.22f }, { 0.42f, 0.37f, 0.28f }, { 0.52f, 0.46f, 0.33f }, { 0.9f, 0.15f, 0.1f } },
        { { 0.24f, 0.28f, 0.33f }, { 0.11f, 0.12f, 0.13f }, { 0.28f, 0.3f, 0.32f }, { 0.25f, 0.28f, 0.22f }, { 0.15f, 0.4f, 1.0f } } };

    void DrawActor(Bench& b, const Actor& a, int32_t index)
    {
        ActorPose pose = PoseOf(a);
        const TeamLook& look = Looks[a.Team & 1];
        Vec up = pose.Up, f = pose.Forward, r = pose.Right;
        float aim = a.Dead > 0 ? 0 : a.Aim;
        float skin = 0.55f + static_cast<float>((index * 37) % 10) * 0.04f;
        float skinR = 0.95f * skin, skinG = 0.72f * skin, skinB = 0.56f * skin;

        // 腿按移动方向分成前后和左右两部分摆动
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
            DrawLeg(b, a, pose, hip, side, forwardShare, sideShare, look.Pants[0], look.Pants[1], look.Pants[2]);

        // 上身 跑动时肩膀和腿反向扭转 举枪时扭转消失
        Vec spineUp = Normalize(Mad(up, f, pose.Lean));
        float twist = Sin(a.Phase) * 0.2f * pose.Moving * (1 - aim) - 0.38f * aim;
        Vec rs = Normalize(Add(r, Mul(f, twist)));
        bool detail = DistanceXZ(a.P, b.Eye) < 25;
        Vec cf = Normalize(Cross(rs, spineUp));
        Vec pf = Normalize(Cross(r, spineUp));
        Dynamic(b, Orient(r, spineUp, pf, Mad(hip, spineUp, 0.08f), V(0.4f, 0.25f, 0.27f)), look.Pants[0], look.Pants[1], look.Pants[2]);
        Dynamic(b, Orient(r, spineUp, pf, Mad(hip, spineUp, 0.2f), V(0.43f, 0.07f, 0.3f)), 0.1f, 0.09f, 0.08f);
        Dynamic(b, Orient(rs, spineUp, cf, Mad(hip, spineUp, 0.43f), V(0.4f, 0.48f, 0.27f)), look.Shirt[0], look.Shirt[1], look.Shirt[2]);
        // 两侧用竖着的圆柱把躯干收圆
        for (int side = -1; side <= 1; side += 2)
            Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.43f), Mul(rs, side * 0.2f)), V(0.12f, 0.46f, 0.26f)), look.Shirt[0], look.Shirt[1], look.Shirt[2], MeshCylinder);
        Surface(Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.46f), Mul(cf, 0.03f)), V(0.46f, 0.36f, 0.33f)), look.Vest[0], look.Vest[1], look.Vest[2]), MaterialFabric, 3);
        for (int pouch = -1; pouch <= 1; pouch++)
            Dynamic(b, Orient(rs, spineUp, cf, Add(Add(Mad(hip, spineUp, 0.37f), Mul(cf, 0.19f)), Mul(rs, pouch * 0.13f)), V(0.1f, 0.13f, 0.07f)),
                look.Vest[0] * 0.8f, look.Vest[1] * 0.8f, look.Vest[2] * 0.8f);
        Dynamic(b, Orient(rs, spineUp, cf, Add(Mad(hip, spineUp, 0.5f), Mul(cf, -0.21f)), V(0.3f, 0.36f, 0.13f)), look.Vest[0] * 0.9f, look.Vest[1] * 0.9f, look.Vest[2] * 0.9f);
        if (detail)
        {
            // 胸前防弹插板 肩带 侧面弹匣包 背上电台天线 领口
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

        // 头 随枪口方向转一半
        Vec neckBase = Mad(hip, spineUp, 0.69f);
        Vec headF = Normalize(LerpVec(cf, gunDir, 0.5f * aim));
        Vec hu = Normalize(Cross(headF, rs));
        Vec hr = Normalize(Cross(hu, headF));
        Dynamic(b, Segment(neckBase, Mad(neckBase, spineUp, 0.12f), 0.13f, 0.13f, rs), skinR * 0.9f, skinG * 0.9f, skinB * 0.9f, MeshCylinder);
        Vec head = Add(Mad(neckBase, spineUp, 0.24f), Mul(headF, 0.01f));
        Dynamic(b, Orient(hr, hu, headF, head, V(0.24f, 0.28f, 0.26f)), skinR, skinG, skinB, MeshSphere);
        Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.07f), Mul(headF, -0.01f)), V(0.3f, 0.21f, 0.32f)), look.Helmet[0], look.Helmet[1], look.Helmet[2], MeshSphere);
        Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.01f), Mul(headF, 0.03f)), V(0.32f, 0.035f, 0.31f)), look.Helmet[0] * 0.8f, look.Helmet[1] * 0.8f, look.Helmet[2] * 0.8f, MeshCylinder);
        Shiny(Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, 0.03f), Mul(headF, 0.12f)), V(0.19f, 0.055f, 0.05f)), 0.06f, 0.07f, 0.08f), 2.5f);
        if (detail)
        {
            Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.025f), Mul(headF, 0.13f)), V(0.04f, 0.06f, 0.05f)), skinR * 0.95f, skinG * 0.95f, skinB * 0.95f);
            for (int side = -1; side <= 1; side += 2)
            {
                if (a.Team)
                {
                    // 蓝方戴降噪耳机
                    Dynamic(b, Segment(Mad(head, hr, side * 0.11f), Mad(head, hr, side * 0.15f), 0.09f, 0.09f, headF), 0.12f, 0.13f, 0.12f, MeshCylinder);
                }
                else Dynamic(b, Place(Mad(head, hr, side * 0.12f), V(0.04f, 0.07f, 0.05f)), skinR * 0.9f, skinG * 0.9f, skinB * 0.9f, MeshSphere);
            }
            if (a.Team) Dynamic(b, Orient(hr, hu, headF, Mad(head, hu, 0.155f), V(0.3f, 0.025f, 0.05f)), 0.12f, 0.13f, 0.12f);
            // 红方用头巾围住口鼻
            else Dynamic(b, Orient(hr, hu, headF, Add(Mad(head, hu, -0.08f), Mul(headF, 0.035f)), V(0.25f, 0.13f, 0.24f)), 0.62f, 0.55f, 0.42f, MeshCylinder);
        }

        // 手 右手握把 左手护木 换弹时左手在弹匣和腰间弹匣包之间来回
        RifleFrame rifle = { Mad(stock, gunDir, 0.42f * RifleScale), gunRight, gunUp, gunDir, RifleScale };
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
        float gr = 0.16f, gg = 0.15f, gb = 0.13f;
        DrawArm(b, shoulderR, grip, Normalize(Add(Mul(up, -0.8f), Mul(rs, 0.6f))), look.Shirt[0], look.Shirt[1], look.Shirt[2], gr, gg, gb, true, look.Band[0], look.Band[1], look.Band[2], detail);
        DrawArm(b, shoulderL, leftHand, Normalize(Add(Mul(up, -0.9f), Mul(rs, -0.45f))), look.Shirt[0], look.Shirt[1], look.Shirt[2], gr, gg, gb, false, 0, 0, 0, detail);

        // 步枪 换弹时弹匣在左手里
        bool magOn = reloadT < 0.15f || reloadT > 0.75f;
        DrawRifle(b, rifle, detail, true, magOn ? V(0, 0, 0) : Sub(leftHand, RifleAt(rifle, 0, -0.12f, 0.05f)), a.Team == 0);
    }

    // 角色移动 速度平滑变化 步频跟着实际速度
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

    // ---------------------------------------------------------------- 射线检测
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

    // 点到一条闭合折线的水平距离 用来让掩体和道具避开镜头路线
    float DistanceToLoop(Vec p, const Vec* points, int count)
    {
        float best = 1e9f;
        for (int i = 0; i < count; i++)
        {
            Vec a = points[i], c = points[(i + 1) % count];
            float dx = c.X - a.X, dz = c.Z - a.Z;
            float length2 = dx * dx + dz * dz;
            float t = length2 > 0 ? Clamp(((p.X - a.X) * dx + (p.Z - a.Z) * dz) / length2, 0, 1) : 0;
            float ex = a.X + dx * t - p.X, ez = a.Z + dz * t - p.Z;
            best = Min(best, Sqrt(ex * ex + ez * ez));
        }
        return best;
    }

    // ================================================================ FPS 竞技场枪战
    // 废弃工业区 四周是带窗户的厂房 中间是控制楼 高处有栈桥和哨塔 地上是公路 集装箱 车辆 沙袋和油桶
    // 红蓝两队各 12 人对战 会找掩护 侧移 蹲下 换弹 扔手雷 中弹倒地后几秒重生 玩家站在蓝方
    const float ArenaHalf = 60.0f;

    void AddBlocker(FpsState& s, Vec center, Vec size)
    {
        if (s.CoverCount >= MaxCovers) return;
        Box& box = s.Covers[s.CoverCount++];
        box.Min = Sub(center, Mul(size, 0.5f));
        box.Max = Add(center, Mul(size, 0.5f));
    }

    DrawItem* AddCover(Bench& b, Vec center, Vec size, float r, float g, float bl, int32_t material)
    {
        DrawItem* item = Static(b, Place(center, size), r, g, bl);
        if (material >= 0) Surface(item, material, material == MaterialWood ? 0.6f : 0.35f);
        AddBlocker(*b.Fps, center, size);
        return item;
    }

    // 绕竖直轴转 yaw 的方块
    Matrix Yawed(float yaw, Vec center, Vec scale) { return Facing(V(Sin(yaw), 0, Cos(yaw)), center, scale); }

    // 从 a 到 c 的水平长条 公路 标线 栈桥桥面
    DrawItem* Slab(Bench& b, Vec a, Vec c, float width, float y, float thick, float r, float g, float bl)
    {
        Vec d = V(c.X - a.X, 0, c.Z - a.Z);
        float length = Length(d);
        Vec dir = length > 1e-4f ? Mul(d, 1.0f / length) : V(0, 0, 1);
        Vec side = V(dir.Z, 0, -dir.X);
        return Static(b, Orient(side, V(0, 1, 0), dir, V((a.X + c.X) * 0.5f, y, (a.Z + c.Z) * 0.5f), V(width, thick, length)), r, g, bl);
    }

    bool FpsBlocked(const FpsState& s, Vec p, float radius)
    {
        if (Abs(p.X) > ArenaHalf - 1.5f || Abs(p.Z) > ArenaHalf - 1.5f) return true;
        for (int32_t i = 0; i < s.CoverCount; i++)
        {
            const Box& c = s.Covers[i];
            if (c.Min.Y > 1.0f) continue;
            if (p.X > c.Min.X - radius && p.X < c.Max.X + radius && p.Z > c.Min.Z - radius && p.Z < c.Max.Z + radius) return true;
        }
        return false;
    }

    bool InsideCover(const FpsState& s, Vec p)
    {
        for (int32_t i = 0; i < s.CoverCount; i++)
        {
            const Box& c = s.Covers[i];
            if (p.X > c.Min.X && p.X < c.Max.X && p.Y > c.Min.Y && p.Y < c.Max.Y && p.Z > c.Min.Z && p.Z < c.Max.Z) return true;
        }
        return false;
    }

    Vec FpsFreeSpot(Bench& b, float zLo, float zHi)
    {
        for (int tries = 0; tries < 60; tries++)
        {
            Vec p = V(b.Rng.Range(-ArenaHalf + 5, ArenaHalf - 5), 0, b.Rng.Range(zLo, zHi));
            if (!FpsBlocked(*b.Fps, p, 1.2f)) return p;
        }
        return V(b.Rng.Range(-20, 20), 0, (zLo + zHi) * 0.5f);
    }

    // 出生点 离镜头至少 14 米 不在镜头路线上 不会一出生就和镜头叠在一起
    Vec FpsSpawnSpot(Bench& b, float zLo, float zHi)
    {
        FpsState& s = *b.Fps;
        for (int tries = 0; tries < 80; tries++)
        {
            Vec p = FpsFreeSpot(b, zLo, zHi);
            if (DistanceXZ(p, s.Eye) > 14 && DistanceToLoop(p, s.Path, PathCount) > 4) return p;
        }
        return FpsFreeSpot(b, zLo, zHi);
    }

    // 进攻点 一半在中场 一半在全图随机
    Vec FpsAdvanceSpot(Bench& b) { return b.Rng.Unit() < 0.5f ? FpsFreeSpot(b, -22, 22) : FpsFreeSpot(b, -50, 50); }

    // 视线或子弹打到的最近掩体 同时给出命中面的法线
    float FpsRayCoverNormal(const FpsState& s, Vec o, Vec d, float limit, Vec& normal)
    {
        float best = limit;
        int32_t hitBox = -1;
        normal = V(0, 1, 0);
        for (int32_t i = 0; i < s.CoverCount; i++)
        {
            float t;
            if (RayBox(o, d, s.Covers[i], t) && t < best) { best = t; hitBox = i; }
        }
        if (d.Y < -1e-4f) { float t = -o.Y / d.Y; if (t < best) { best = t; hitBox = -1; } }
        if (hitBox >= 0)
        {
            const Box& c = s.Covers[hitBox];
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

    // ---------------------------------------------------------------- 场景搭建
    // 四周厂房 正面朝场内 每层一排窗户 少数窗户亮灯 底层中间是门 顶上有女儿墙和水箱
    void BuildFacades(Bench& b, Random& layout)
    {
        for (int side = 0; side < 4; side++)
        {
            float sign = (side & 1) ? 1.0f : -1.0f;
            bool alongX = side < 2;
            float span = alongX ? 68.0f : 59.3f;
            float u = -span;
            int32_t index = 0;
            while (u < span - 1)
            {
                float width = Min(layout.Range(10, 17), span - u);
                float depth = layout.Range(9, 14);
                float height = layout.Range(8.5f, 15.5f);
                float mid = u + width * 0.5f;
                float face = sign * 59.3f;
                float centerDepth = sign * (59.3f + depth * 0.5f);
                Vec center = alongX ? V(mid, height * 0.5f, centerDepth) : V(centerDepth, height * 0.5f, mid);
                Vec size = alongX ? V(width, height, depth) : V(depth, height, width);
                bool brick = ((index + side) % 3) != 1;
                float tint = layout.Range(0.85f, 1.1f);
                float br = brick ? 0.66f * tint : 0.68f * tint, bg = brick ? 0.45f * tint : 0.66f * tint, bb = brick ? 0.36f * tint : 0.62f * tint;
                if (!brick && (index % 2)) { br = 0.5f * tint; bg = 0.56f * tint; bb = 0.6f * tint; }
                Surface(Static(b, Place(center, size), br, bg, bb), brick ? MaterialBrick : MaterialConcrete, brick ? 0.45f : 0.3f);
                // 女儿墙
                Vec cap = alongX ? V(mid, height + 0.25f, centerDepth) : V(centerDepth, height + 0.25f, mid);
                Vec capSize = alongX ? V(width + 0.3f, 0.5f, depth + 0.3f) : V(depth + 0.3f, 0.5f, width + 0.3f);
                Surface(Static(b, Place(cap, capSize), 0.5f, 0.49f, 0.47f), MaterialConcrete, 0.4f);
                // 窗户 门
                int32_t floors = static_cast<int32_t>((height - 1.8f) / 3.2f);
                int32_t columns = static_cast<int32_t>(width / 2.9f);
                float inward = -sign * 0.04f;
                for (int32_t fl = 0; fl < floors; fl++)
                    for (int32_t col = 0; col < columns; col++)
                    {
                        float along = u + (col + 0.5f) * width / columns;
                        bool door = fl == 0 && col == columns / 2;
                        float y = door ? 1.3f : 2.4f + fl * 3.2f;
                        float w = door ? 1.6f : 1.35f, h = door ? 2.6f : 1.6f;
                        Vec p = alongX ? V(along, y, face + inward) : V(face + inward, y, along);
                        Vec s = alongX ? V(w, h, 0.14f) : V(0.14f, h, w);
                        if (door)
                        {
                            Surface(Static(b, Place(p, s), 0.32f, 0.3f, 0.27f), MaterialRust, 0.8f);
                            continue;
                        }
                        bool lit = layout.Unit() < 0.14f;
                        DrawItem* glass = Static(b, Place(p, s), lit ? 1.0f : 0.07f, lit ? 0.78f : 0.09f, lit ? 0.45f : 0.11f);
                        Shiny(glass, 3.0f);
                        if (lit) Glow(glass, 0.3f);
                        // 窗台
                        Vec sill = alongX ? V(along, y - 0.86f, face - sign * 0.1f) : V(face - sign * 0.1f, y - 0.86f, along);
                        Static(b, Place(sill, alongX ? V(1.6f, 0.1f, 0.22f) : V(0.22f, 0.1f, 1.6f)), 0.72f, 0.7f, 0.66f);
                    }
                // 雨水管
                Vec pipeBase = alongX ? V(u + 0.25f, height * 0.5f, face - sign * 0.15f) : V(face - sign * 0.15f, height * 0.5f, u + 0.25f);
                Shiny(Static(b, Place(pipeBase, V(0.16f, height, 0.16f)), 0.35f, 0.37f, 0.38f, MeshCylinder), 0.8f);
                // 屋顶水箱
                if (layout.Unit() < 0.3f)
                {
                    Vec tank = alongX ? V(mid, height + 3.0f, centerDepth) : V(centerDepth, height + 3.0f, mid);
                    Surface(Static(b, Place(tank, V(2.6f, 2.4f, 2.6f)), 0.45f, 0.38f, 0.3f, MeshCylinder), MaterialRust, 0.6f);
                    Static(b, Place(Add(tank, V(0, 1.6f, 0)), V(2.8f, 0.8f, 2.8f)), 0.3f, 0.28f, 0.26f, MeshCone);
                    for (int leg = 0; leg < 4; leg++)
                        Static(b, Place(Add(tank, V((leg & 1) ? 0.9f : -0.9f, -1.7f, (leg & 2) ? 0.9f : -0.9f)), V(0.12f, 1.4f, 0.12f)), 0.2f, 0.2f, 0.2f);
                }
                // 外墙上的大幅标语
                if (layout.Unit() < 0.25f && height > 10)
                {
                    float palette[3][3] = { { 0.7f, 0.15f, 0.1f }, { 0.85f, 0.65f, 0.15f }, { 0.15f, 0.35f, 0.6f } };
                    const float* col = palette[layout.Next() % 3];
                    Vec banner = alongX ? V(mid, height - 1.6f, face - sign * 0.08f) : V(face - sign * 0.08f, height - 1.6f, mid);
                    Static(b, Place(banner, alongX ? V(width * 0.6f, 1.3f, 0.06f) : V(0.06f, 1.3f, width * 0.6f)), col[0], col[1], col[2]);
                }
                u += width;
                index++;
            }
        }
        // 墙只要碰撞
        for (int side = 0; side < 4; side++)
        {
            float sign = (side & 1) ? 1.0f : -1.0f;
            bool alongX = side < 2;
            AddBlocker(*b.Fps, alongX ? V(0, 6, sign * 60) : V(sign * 60, 6, 0), alongX ? V(ArenaHalf * 2.2f, 12, 1.5f) : V(1.5f, 12, ArenaHalf * 2.2f));
        }
    }

    // 远处的城市和山 被雾冲淡
    void BuildSkyline(Bench& b, Random& layout)
    {
        for (int i = 0; i < 40; i++)
        {
            float angle = i * (2 * Pi / 40) + layout.Range(-0.05f, 0.05f);
            float radius = layout.Range(100, 175);
            float w = layout.Range(12, 30), h = layout.Range(18, 70), d = layout.Range(12, 30);
            Vec c = V(Cos(angle) * radius, h * 0.5f, Sin(angle) * radius);
            float tone = layout.Range(0.75f, 1.05f);
            Surface(Static(b, Yawed(angle, c, V(w, h, d)), 0.52f * tone, 0.56f * tone, 0.62f * tone), MaterialConcrete, 0.08f);
            if (h > 55)
            {
                Static(b, Place(V(c.X, h + 6, c.Z), V(0.4f, 12, 0.4f)), 0.3f, 0.3f, 0.3f, MeshCylinder);
                Glow(Static(b, Place(V(c.X, h + 12.2f, c.Z), V(0.7f, 0.7f, 0.7f)), 1.0f, 0.1f, 0.05f, MeshSphere), 2.0f);
            }
        }
        for (int i = 0; i < 7; i++)
        {
            float angle = i * (2 * Pi / 7) + 0.4f;
            Surface(Static(b, Yawed(angle, V(Cos(angle) * 310, -12, Sin(angle) * 310), V(230, 70, 130)), 0.36f, 0.42f, 0.3f, MeshSphere), MaterialGrass, 0.05f);
        }
    }

    // 地面 夯土 公路和标线 广场地砖 草皮 水坑
    void BuildGround(Bench& b, Random& layout)
    {
        FpsState& s = *b.Fps;
        Surface(Static(b, Place(V(0, -0.5f, 0), V(260, 1, 260)), 0.62f, 0.55f, 0.45f), MaterialDirt, 0.14f);
        Surface(Static(b, Place(V(0, 0.015f, 0), V(34, 0.03f, 34)), 0.74f, 0.72f, 0.68f), MaterialTiles, 0.25f);
        for (int i = 0; i < PathCount; i++)
        {
            Vec a = s.Path[i], c = s.Path[(i + 1) % PathCount];
            Surface(Slab(b, a, c, 7.5f, 0.02f, 0.04f, 0.42f, 0.42f, 0.44f), MaterialAsphalt, 0.2f);
            Surface(Static(b, Place(V(a.X, 0.02f, a.Z), V(7.5f, 0.04f, 7.5f)), 0.42f, 0.42f, 0.44f, MeshCylinder), MaterialAsphalt, 0.2f);
            // 两侧白线 中间黄色虚线
            Vec d = Normalize(V(c.X - a.X, 0, c.Z - a.Z));
            Vec side = V(d.Z, 0, -d.X);
            float length = DistanceXZ(a, c);
            for (int k = -1; k <= 1; k += 2)
                Slab(b, Add(Mad(a, side, k * 3.4f), Mul(d, 3.5f)), Add(Mad(c, side, k * 3.4f), Mul(d, -3.5f)), 0.13f, 0.045f, 0.01f, 0.82f, 0.82f, 0.78f);
            for (float t = 4; t + 2 < length - 3; t += 5)
                Slab(b, Mad(a, d, t), Mad(a, d, t + 2.2f), 0.14f, 0.046f, 0.01f, 0.88f, 0.72f, 0.2f);
        }
        for (int i = 0; i < 34; i++)
        {
            Vec p = V(layout.Range(-56, 56), 0.012f, layout.Range(-56, 56));
            if (DistanceToLoop(p, s.Path, PathCount) < 6 || (Abs(p.X) < 19 && Abs(p.Z) < 19)) continue;
            float radius = layout.Range(2, 5.5f);
            Surface(Static(b, Yawed(layout.Range(0, Pi), p, V(radius * 2, 0.024f, radius * layout.Range(1.2f, 2))), 0.48f, 0.58f, 0.32f, MeshCylinder), MaterialGrass, 0.3f);
        }
        for (int i = 0; i < 16; i++)
        {
            Vec p = i < 10 ? Add(s.Path[i * 2], V(layout.Range(-2.5f, 2.5f), 0, layout.Range(-2.5f, 2.5f))) : V(layout.Range(-50, 50), 0, layout.Range(-50, 50));
            p.Y = 0.05f;
            float radius = layout.Range(0.7f, 2.0f);
            DrawItem* water = Static(b, Yawed(layout.Range(0, Pi), p, V(radius * 2, 0.012f, radius * 1.5f)), 0.05f, 0.06f, 0.07f, MeshCylinder);
            Shiny(water, 5.0f);
        }
    }

    // 中间的控制楼 两侧坡道 顶上的女儿墙 铁皮小屋和天线
    void BuildCenter(Bench& b)
    {
        AddCover(b, V(0, 1.2f, 0), V(14, 2.4f, 14), 0.62f, 0.6f, 0.57f, MaterialConcrete);
        for (int side = 0; side < 4; side++)
        {
            float sign = (side & 1) ? 1.0f : -1.0f;
            bool alongX = side < 2;
            for (int part = -1; part <= 1; part += 2)
            {
                Vec c = alongX ? V(part * 4.2f, 2.85f, sign * 6.85f) : V(sign * 6.85f, 2.85f, part * 4.2f);
                Surface(Static(b, Place(c, alongX ? V(5.0f, 0.9f, 0.3f) : V(0.3f, 0.9f, 5.0f)), 0.6f, 0.58f, 0.55f), MaterialConcrete, 0.35f);
            }
        }
        Surface(Static(b, Place(V(1.5f, 3.7f, -1.5f), V(5, 2.6f, 4)), 0.5f, 0.42f, 0.35f), MaterialRust, 0.5f);
        Static(b, Place(V(1.5f, 5.1f, -1.5f), V(5.6f, 0.2f, 4.6f)), 0.25f, 0.24f, 0.23f);
        Static(b, Place(V(0.0f, 3.2f, 0.52f), V(1.1f, 2.0f, 0.06f)), 0.16f, 0.15f, 0.14f);
        Static(b, Place(V(3.0f, 7.6f, -2.5f), V(0.12f, 5, 0.12f)), 0.3f, 0.3f, 0.3f, MeshCylinder);
        Glow(Static(b, Place(V(3.0f, 10.15f, -2.5f), V(0.25f, 0.25f, 0.25f)), 1.0f, 0.1f, 0.05f, MeshSphere), 2.5f);
        // 坡道 从地面斜着搭到楼顶
        for (int side = -1; side <= 1; side += 2)
        {
            Vec dir = Normalize(V(0, 2.4f, side * -8.0f));
            Vec rampUp = Normalize(Cross(dir, V(1, 0, 0)));
            if (rampUp.Y < 0) rampUp = Mul(rampUp, -1);
            Vec rampRight = Normalize(Cross(rampUp, dir));
            Surface(Static(b, Orient(rampRight, rampUp, dir, V(-4.2f, 1.15f, side * 11.0f), V(3.2f, 0.25f, 8.4f)), 0.55f, 0.53f, 0.5f), MaterialConcrete, 0.35f);
            AddBlocker(*b.Fps, V(-4.2f, 0.6f, side * 11.0f), V(3.2f, 1.2f, 8.2f));
        }
        // 楼顶沙袋
        for (int k = 0; k < 6; k++)
        {
            Vec a = V(-6.2f + k * 1.0f, 2.62f, 5.9f);
            Surface(Static(b, Segment(a, Add(a, V(0.9f, 0, 0)), 0.4f, 0.3f, V(0, 0, 1)), 0.6f, 0.54f, 0.4f, MeshCylinder), MaterialFabric, 2.5f);
        }
    }

    // 两座脚手架塔和中间的栈桥 塔下有梯子
    void BuildCatwalk(Bench& b)
    {
        FpsState& s = *b.Fps;
        const float z = 20, y = 4.6f;
        for (int end = -1; end <= 1; end += 2)
        {
            float x = end * 26.0f;
            for (int leg = 0; leg < 4; leg++)
            {
                Vec p = V(x + ((leg & 1) ? 1.4f : -1.4f), y * 0.5f, z + ((leg & 2) ? 1.4f : -1.4f));
                Surface(Static(b, Place(p, V(0.2f, y, 0.2f)), 0.42f, 0.36f, 0.3f), MaterialRust, 1.0f);
                AddBlocker(s, p, V(0.3f, y, 0.3f));
            }
            for (int brace = 0; brace < 2; brace++)
                Slab(b, V(x - 1.4f, 0, z + (brace ? 1.4f : -1.4f)), V(x + 1.4f, 0, z + (brace ? 1.4f : -1.4f)), 0.1f, y * 0.5f, 0.1f, 0.38f, 0.33f, 0.28f);
            Surface(Static(b, Place(V(x, y, z), V(3.4f, 0.22f, 3.4f)), 0.45f, 0.4f, 0.34f), MaterialMetal, 0.8f);
            // 梯子
            for (int rail = -1; rail <= 1; rail += 2)
                Static(b, Place(V(x + rail * 0.3f, y * 0.5f, z + 1.75f), V(0.07f, y, 0.07f)), 0.3f, 0.3f, 0.3f);
            for (int rung = 0; rung < 11; rung++)
                Static(b, Place(V(x, 0.35f + rung * 0.4f, z + 1.75f), V(0.6f, 0.05f, 0.05f)), 0.3f, 0.3f, 0.3f);
        }
        Surface(Slab(b, V(-24.3f, 0, z), V(24.3f, 0, z), 2.2f, y, 0.18f, 0.45f, 0.4f, 0.34f), MaterialMetal, 0.8f);
        for (int rail = -1; rail <= 1; rail += 2)
        {
            Slab(b, V(-24.3f, 0, z + rail * 1.05f), V(24.3f, 0, z + rail * 1.05f), 0.07f, y + 1.05f, 0.07f, 0.55f, 0.5f, 0.15f);
            Slab(b, V(-24.3f, 0, z + rail * 1.05f), V(24.3f, 0, z + rail * 1.05f), 0.05f, y + 0.55f, 0.05f, 0.4f, 0.38f, 0.3f);
            for (float x = -22; x <= 22.1f; x += 4)
                Static(b, Place(V(x, y + 0.55f, z + rail * 1.05f), V(0.07f, 1.0f, 0.07f)), 0.4f, 0.38f, 0.3f);
        }
        // 桥中间的支柱 避开镜头路线
        for (float x = -18; x <= 18.1f; x += 9)
        {
            Vec p = V(x, y * 0.5f, z);
            if (DistanceToLoop(p, s.Path, PathCount) < 5.5f) continue;
            Surface(Static(b, Place(p, V(0.35f, y, 0.35f)), 0.42f, 0.36f, 0.3f, MeshCylinder), MaterialRust, 1.0f);
            AddBlocker(s, p, V(0.4f, y, 0.4f));
        }
    }

    // 角落的哨塔 四根腿 平台 半墙 顶棚 探照灯
    void BuildTower(Bench& b, Vec base)
    {
        FpsState& s = *b.Fps;
        const float h = 7.0f;
        for (int leg = 0; leg < 4; leg++)
        {
            Vec p = Add(base, V((leg & 1) ? 1.6f : -1.6f, h * 0.5f, (leg & 2) ? 1.6f : -1.6f));
            Surface(Static(b, Place(p, V(0.28f, h, 0.28f)), 0.5f, 0.38f, 0.26f), MaterialWood, 0.8f);
            AddBlocker(s, p, V(0.35f, h, 0.35f));
        }
        Surface(Static(b, Place(Add(base, V(0, h, 0)), V(4, 0.25f, 4)), 0.55f, 0.42f, 0.3f), MaterialWood, 0.6f);
        for (int side = 0; side < 4; side++)
        {
            float sign = (side & 1) ? 1.0f : -1.0f;
            bool alongX = side < 2;
            Vec c = Add(base, alongX ? V(0, h + 0.6f, sign * 1.9f) : V(sign * 1.9f, h + 0.6f, 0));
            Surface(Static(b, Place(c, alongX ? V(4, 1.0f, 0.15f) : V(0.15f, 1.0f, 4)), 0.5f, 0.4f, 0.28f), MaterialWood, 0.6f);
        }
        for (int post = 0; post < 4; post++)
            Static(b, Place(Add(base, V((post & 1) ? 1.85f : -1.85f, h + 1.4f, (post & 2) ? 1.85f : -1.85f)), V(0.12f, 2.6f, 0.12f)), 0.4f, 0.32f, 0.24f);
        Surface(Static(b, Place(Add(base, V(0, h + 2.8f, 0)), V(4.6f, 0.2f, 4.6f)), 0.35f, 0.33f, 0.3f), MaterialRust, 0.7f);
        Glow(Static(b, Place(Add(base, V(1.4f, h + 1.4f, 1.4f)), V(0.45f, 0.35f, 0.45f)), 1.0f, 0.95f, 0.8f, MeshSphere), 1.8f);
        for (int rung = 0; rung < 17; rung++)
            Static(b, Place(Add(base, V(0, 0.3f + rung * 0.4f, 2.05f)), V(0.6f, 0.05f, 0.05f)), 0.35f, 0.3f, 0.25f);
    }

    void BuildTree(Bench& b, Vec p, Random& layout)
    {
        float h = layout.Range(3.2f, 4.6f);
        Surface(Static(b, Place(Add(p, V(0, h * 0.5f, 0)), V(0.38f, h, 0.38f)), 0.4f, 0.3f, 0.22f, MeshCylinder), MaterialWood, 1.5f);
        AddBlocker(*b.Fps, Add(p, V(0, h * 0.5f, 0)), V(0.5f, h, 0.5f));
        for (int k = 0; k < 4; k++)
        {
            float size = layout.Range(2.2f, 3.4f);
            Vec c = Add(p, V(layout.Range(-1.2f, 1.2f), h + layout.Range(0.2f, 2.0f), layout.Range(-1.2f, 1.2f)));
            float tint = layout.Range(0.85f, 1.15f);
            Surface(Static(b, Place(c, V(size, size * 0.85f, size)), 0.28f * tint, 0.42f * tint, 0.2f * tint, MeshSphere), MaterialGrass, 0.7f);
        }
    }

    void BuildLamp(Bench& b, Vec p, Vec toward)
    {
        FpsState& s = *b.Fps;
        Shiny(Static(b, Place(Add(p, V(0, 3.25f, 0)), V(0.2f, 6.5f, 0.2f)), 0.3f, 0.32f, 0.33f, MeshCylinder), 0.7f);
        AddBlocker(s, Add(p, V(0, 3.25f, 0)), V(0.35f, 6.5f, 0.35f));
        Vec head = Add(Mad(p, toward, 1.6f), V(0, 6.4f, 0));
        Slab(b, Add(p, V(0, 0, 0)), Mad(p, toward, 1.7f), 0.12f, 6.5f, 0.1f, 0.3f, 0.32f, 0.33f);
        Glow(Static(b, Facing(toward, head, V(0.4f, 0.14f, 0.7f)), 1.0f, 0.82f, 0.55f), 2.0f);
        if (s.LampCount < 16) s.Lamps[s.LampCount++] = Add(head, V(0, -0.3f, 0));
    }

    // 网格上的道具 每种都按真实尺寸搭 带碰撞
    void BuildProp(Bench& b, Random& layout, Vec c, uint32_t kind)
    {
        FpsState& s = *b.Fps;
        float yaw = (layout.Next() & 1) ? 0.0f : Pi * 0.5f;
        bool turn = yaw > 0;
        switch (kind)
        {
        case 0:
        {
            // 木箱堆 箱子有深色包边
            for (int k = 0; k < 3; k++)
            {
                Vec p = V(c.X + (k % 2) * 1.6f, 0.75f + (k / 2) * 1.5f, c.Z + (k == 1 ? 0.3f : 0));
                AddCover(b, p, V(1.5f, 1.5f, 1.5f), 0.78f, 0.62f, 0.42f, MaterialWood);
                for (int band = -1; band <= 1; band += 2)
                    Static(b, Place(Add(p, V(0, band * 0.6f, 0)), V(1.54f, 0.12f, 1.54f)), 0.4f, 0.3f, 0.2f);
            }
            break;
        }
        case 1:
        {
            // 混凝土隔离墩 一排三段
            for (int k = -1; k <= 1; k++)
            {
                Vec p = turn ? V(c.X, 0, c.Z + k * 2.05f) : V(c.X + k * 2.05f, 0, c.Z);
                Vec lower = turn ? V(0.62f, 0.32f, 2.0f) : V(2.0f, 0.32f, 0.62f);
                Vec upper = turn ? V(0.26f, 0.62f, 2.0f) : V(2.0f, 0.62f, 0.26f);
                AddCover(b, Add(p, V(0, 0.16f, 0)), lower, 0.7f, 0.7f, 0.67f, MaterialConcrete);
                Surface(Static(b, Place(Add(p, V(0, 0.63f, 0)), upper), 0.7f, 0.7f, 0.67f), MaterialConcrete, 0.35f);
                AddBlocker(s, Add(p, V(0, 0.63f, 0)), upper);
                Glow(Static(b, Place(Add(p, V(0, 0.75f, 0)), turn ? V(0.28f, 0.08f, 0.3f) : V(0.3f, 0.08f, 0.28f)), 1.0f, 0.6f, 0.1f), 0.4f);
            }
            break;
        }
        case 2:
        {
            // 集装箱 有时叠两层 端头有门缝和锁杆
            float palette[5][3] = { { 0.65f, 0.18f, 0.12f }, { 0.15f, 0.35f, 0.55f }, { 0.2f, 0.45f, 0.25f }, { 0.75f, 0.55f, 0.12f }, { 0.55f, 0.55f, 0.52f } };
            int levels = layout.Unit() < 0.35f ? 2 : 1;
            for (int level = 0; level < levels; level++)
            {
                const float* col = palette[layout.Next() % 5];
                float y = 1.3f + level * 2.6f;
                Vec p = V(c.X + level * layout.Range(-0.4f, 0.4f), y, c.Z);
                Vec size = turn ? V(2.4f, 2.6f, 6.0f) : V(6.0f, 2.6f, 2.4f);
                Surface(Static(b, Place(p, size), col[0], col[1], col[2]), MaterialMetal, 0.5f);
                AddBlocker(s, p, size);
                for (int k = -2; k <= 2; k++)
                    for (int face = -1; face <= 1; face += 2)
                    {
                        Vec rib = turn ? V(p.X + face * 1.22f, y, p.Z + k * 1.15f) : V(p.X + k * 1.15f, y, p.Z + face * 1.22f);
                        Static(b, Place(rib, turn ? V(0.06f, 2.5f, 0.12f) : V(0.12f, 2.5f, 0.06f)), col[0] * 0.7f, col[1] * 0.7f, col[2] * 0.7f);
                    }
                for (int bar = -1; bar <= 1; bar += 2)
                {
                    Vec lock = turn ? V(p.X + bar * 0.5f, y, p.Z + 3.02f) : V(p.X + 3.02f, y, p.Z + bar * 0.5f);
                    Shiny(Static(b, Place(lock, V(0.06f, 2.4f, 0.06f)), 0.6f, 0.6f, 0.6f, MeshCylinder), 1.5f);
                }
            }
            break;
        }
        case 3:
        {
            // 柱子 带柱帽 底下一圈碎块
            Surface(Static(b, Place(V(c.X, 4, c.Z), V(1.6f, 8, 1.6f)), 0.66f, 0.64f, 0.6f, MeshCylinder), MaterialConcrete, 0.4f);
            Surface(Static(b, Place(V(c.X, 8.2f, c.Z), V(2.2f, 0.5f, 2.2f)), 0.6f, 0.58f, 0.55f), MaterialConcrete, 0.4f);
            AddBlocker(s, V(c.X, 4, c.Z), V(1.6f, 8, 1.6f));
            for (int k = 0; k < 5; k++)
            {
                Vec p = V(c.X + layout.Range(-1.8f, 1.8f), 0.12f, c.Z + layout.Range(-1.8f, 1.8f));
                float size = layout.Range(0.2f, 0.45f);
                Surface(Static(b, Yawed(layout.Range(0, Pi), p, V(size, size * 0.6f, size * 0.8f)), 0.6f, 0.58f, 0.55f), MaterialConcrete, 0.5f);
            }
            break;
        }
        case 4:
        {
            // 沙袋工事 前排两层加两翼
            Vec d = turn ? V(0, 0, 1) : V(1, 0, 0);
            Vec n = turn ? V(1, 0, 0) : V(0, 0, 1);
            for (int layer = 0; layer < 3; layer++)
                for (int k = 0; k < 5 - (layer == 2 ? 1 : 0); k++)
                {
                    float offset = -2.0f + k * 0.92f + (layer & 1) * 0.46f;
                    Vec a = Add(Mad(c, d, offset), V(0, 0.17f + layer * 0.3f, 0));
                    Surface(Static(b, Segment(a, Mad(a, d, 0.88f), 0.42f, 0.32f, n), 0.62f, 0.56f, 0.42f, MeshCylinder), MaterialFabric, 2.5f);
                }
            for (int wing = -1; wing <= 1; wing += 2)
                for (int layer = 0; layer < 2; layer++)
                {
                    Vec a = Add(Mad(c, d, wing * 2.3f), V(0, 0.17f + layer * 0.3f, 0));
                    Surface(Static(b, Segment(a, Mad(a, n, -1.2f), 0.42f, 0.32f, d), 0.6f, 0.54f, 0.4f, MeshCylinder), MaterialFabric, 2.5f);
                }
            AddBlocker(s, Add(Mad(c, d, 0.2f), V(0, 0.5f, 0)), turn ? V(0.5f, 1.0f, 4.6f) : V(4.6f, 1.0f, 0.5f));
            break;
        }
        case 5:
        {
            // 油桶 一个倒在地上
            float palette[4][3] = { { 0.55f, 0.15f, 0.1f }, { 0.15f, 0.3f, 0.5f }, { 0.65f, 0.5f, 0.12f }, { 0.3f, 0.35f, 0.25f } };
            int count = 3 + static_cast<int>(layout.Next() % 3);
            for (int k = 0; k < count; k++)
            {
                const float* col = palette[layout.Next() % 4];
                Vec p = V(c.X + (k % 3) * 0.7f - 0.7f, 0.45f, c.Z + (k / 3) * 0.7f);
                if (k == count - 1 && count > 3)
                {
                    Vec a = V(c.X + 1.2f, 0.3f, c.Z + 1.4f);
                    Surface(Static(b, Segment(a, Add(a, V(0.9f, 0, 0.2f)), 0.6f, 0.6f, V(0, 1, 0)), col[0], col[1], col[2], MeshCylinder), MaterialRust, 1.2f);
                    continue;
                }
                Surface(Static(b, Place(p, V(0.6f, 0.9f, 0.6f)), col[0], col[1], col[2], MeshCylinder), MaterialRust, 1.2f);
                for (int ring = -1; ring <= 1; ring += 2)
                    Static(b, Place(Add(p, V(0, ring * 0.22f, 0)), V(0.63f, 0.04f, 0.63f)), col[0] * 0.6f, col[1] * 0.6f, col[2] * 0.6f, MeshCylinder);
            }
            AddBlocker(s, V(c.X, 0.45f, c.Z + 0.35f), V(2.2f, 0.9f, 1.5f));
            break;
        }
        case 6:
        {
            // 废弃轿车 车身 车顶 玻璃 轮子 车灯
            float palette[4][3] = { { 0.45f, 0.12f, 0.1f }, { 0.6f, 0.6f, 0.58f }, { 0.15f, 0.2f, 0.28f }, { 0.35f, 0.3f, 0.22f } };
            const float* col = palette[layout.Next() % 4];
            bool burning = s.FireCount < MaxFires && layout.Unit() < 0.5f;
            float burnt[3] = { 0.16f, 0.13f, 0.11f };
            if (burning) { col = burnt; s.Fires[s.FireCount++] = Add(c, V(0, 1.1f, 0)); }
            float angle = yaw + layout.Range(-0.4f, 0.4f);
            Vec f = V(Sin(angle), 0, Cos(angle));
            Vec r = V(f.Z, 0, -f.X);
            Vec body = Add(c, V(0, 0.68f, 0));
            DrawItem* shell = Static(b, Facing(f, body, V(1.8f, 0.7f, 4.3f)), col[0], col[1], col[2]);
            Surface(shell, MaterialRust, 0.7f);
            Shiny(shell, 1.2f);
            Static(b, Facing(f, Add(Mad(body, f, -0.3f), V(0, 0.6f, 0)), V(1.6f, 0.55f, 2.1f)), col[0], col[1], col[2]);
            Shiny(Static(b, Facing(f, Add(Mad(body, f, -0.3f), V(0, 0.62f, 0)), V(1.64f, 0.42f, 2.0f)), 0.06f, 0.07f, 0.08f), 3.0f);
            for (int w = 0; w < 4; w++)
            {
                Vec hub = Add(Add(Mad(c, f, (w & 1) ? 1.35f : -1.35f), Mul(r, (w & 2) ? 0.82f : -0.82f)), V(0, 0.36f, 0));
                Static(b, Segment(Mad(hub, r, -0.12f), Mad(hub, r, 0.12f), 0.72f, 0.72f, f), 0.08f, 0.08f, 0.08f, MeshCylinder);
                Shiny(Static(b, Segment(Mad(hub, r, (w & 2) ? 0.12f : -0.12f), Mad(hub, r, (w & 2) ? 0.14f : -0.14f), 0.4f, 0.4f, f), 0.5f, 0.5f, 0.5f, MeshCylinder), 1.5f);
            }
            for (int light = -1; light <= 1; light += 2)
                Glow(Static(b, Facing(f, Add(Add(Mad(body, f, 2.16f), Mul(r, light * 0.6f)), V(0, 0.08f, 0)), V(0.3f, 0.12f, 0.04f)), 1.0f, 0.95f, 0.8f), 0.6f);
            AddBlocker(s, Add(c, V(0, 0.75f, 0)), V(3.2f, 1.5f, 3.2f));
            break;
        }
        case 7:
        {
            // 轮胎堆和木托盘
            for (int stack = 0; stack < 2; stack++)
                for (int k = 0; k < 4; k++)
                    Static(b, Place(V(c.X + stack * 1.0f - 0.5f, 0.15f + k * 0.3f, c.Z - 0.6f), V(0.82f, 0.28f, 0.82f)), 0.09f, 0.09f, 0.09f, MeshCylinder);
            for (int k = 0; k < 4; k++)
            {
                Vec p = V(c.X + layout.Range(-0.1f, 0.1f), 0.07f + k * 0.15f, c.Z + 1.0f);
                Surface(Static(b, Yawed(layout.Range(-0.15f, 0.15f), p, V(1.2f, 0.13f, 1.0f)), 0.7f, 0.56f, 0.38f), MaterialWood, 0.8f);
            }
            AddBlocker(s, V(c.X, 0.6f, c.Z), V(2.2f, 1.2f, 2.6f));
            break;
        }
        case 8:
        {
            // 半截断墙和碎砖
            Vec d = turn ? V(0, 0, 1) : V(1, 0, 0);
            for (int k = -1; k <= 1; k++)
            {
                float h = 1.0f + layout.Range(0, 1.6f);
                Vec p = Add(Mad(c, d, k * 1.4f), V(0, h * 0.5f, 0));
                Vec size = turn ? V(0.35f, h, 1.4f) : V(1.4f, h, 0.35f);
                AddCover(b, p, size, 0.66f, 0.46f, 0.38f, MaterialBrick);
            }
            for (int k = 0; k < 7; k++)
            {
                Vec p = V(c.X + layout.Range(-2.5f, 2.5f), 0.1f, c.Z + layout.Range(-1.8f, 1.8f));
                Surface(Static(b, Yawed(layout.Range(0, Pi), p, V(layout.Range(0.25f, 0.5f), 0.2f, layout.Range(0.15f, 0.3f))), 0.66f, 0.46f, 0.38f), MaterialBrick, 0.6f);
            }
            break;
        }
        default:
            break;
        }
    }

    void BuildCoverGrid(FpsState& s);

    void BuildFps(Bench& b)
    {
        FpsState& s = *b.Fps;
        // 傍晚的低太阳 影子长 暖色
        b.SunDir[0] = -0.6f; b.SunDir[1] = -0.5f; b.SunDir[2] = -0.42f;
        b.SunColor[0] = 2.7f; b.SunColor[1] = 2.2f; b.SunColor[2] = 1.65f;
        b.Ambient[0] = 0.3f; b.Ambient[1] = 0.34f; b.Ambient[2] = 0.43f;
        b.FogColor[0] = 0.66f; b.FogColor[1] = 0.63f; b.FogColor[2] = 0.62f;
        b.FogDensity = 0.0045f;
        b.SkyColor[0] = 0.3f; b.SkyColor[1] = 0.48f; b.SkyColor[2] = 0.8f;
        b.Fov = 1.25f;
        // 走位路线 绕场一圈 穿过掩体之间 地面和道具都按它来让路
        // 绕全场一大圈 中途穿过场地内侧 避开控制楼 坡道和栈桥的塔
        Vec path[PathCount] = {
            V(-40, 0, -40), V(-14, 0, -48), V(8, 0, -40), V(14, 0, -24), V(34, 0, -30), V(48, 0, -14), V(36, 0, 2), V(46, 0, 18), V(40, 0, 36), V(22, 0, 46),
            V(10, 0, 32), V(-8, 0, 30), V(-20, 0, 44), V(-40, 0, 40), V(-48, 0, 24), V(-36, 0, 8), V(-18, 0, 6), V(-12, 0, -14), V(-30, 0, -22), V(-48, 0, -30) };
        s.PathTotal = 0;
        for (int i = 0; i < PathCount; i++)
        {
            s.Path[i] = path[i];
            s.PathLengths[i] = DistanceXZ(path[i], path[(i + 1) % PathCount]);
            s.PathTotal += s.PathLengths[i];
        }
        Random layout = { b.Config.Seed ? b.Config.Seed * 2654435761u + 7 : 7 };
        BuildGround(b, layout);
        BuildFacades(b, layout);
        BuildSkyline(b, layout);
        BuildCenter(b);
        BuildCatwalk(b);
        Vec towers[4] = { V(51, 0, 51), V(-51, 0, 51), V(51, 0, -51), V(-51, 0, -51) };
        for (int i = 0; i < 4; i++)
            if (DistanceToLoop(towers[i], s.Path, PathCount) > 7) BuildTower(b, towers[i]);
        // 路灯 隔一个转角放一盏 放在路的外侧
        for (int i = 0; i < PathCount; i += 2)
        {
            Vec outward = Normalize(V(s.Path[i].X, 0, s.Path[i].Z));
            Vec p = Mad(s.Path[i], outward, 5.4f);
            BuildLamp(b, p, Mul(outward, -1));
        }
        // 网格上放道具 镜头路线两边留出通道 场中间是控制楼
        for (int gz = -5; gz <= 5; gz++)
            for (int gx = -5; gx <= 5; gx++)
            {
                if (Abs(static_cast<float>(gx)) <= 1 && Abs(static_cast<float>(gz)) <= 1) continue;
                Vec c = V(gx * 10.0f + layout.Range(-2, 2), 0, gz * 10.0f + layout.Range(-2, 2));
                uint32_t kind = layout.Next() % 10;
                if (DistanceToLoop(c, s.Path, PathCount) < 6.5f) continue;
                if (Abs(c.Z - 20) < 3.5f && Abs(c.X) < 29) continue;
                if (kind == 9 && layout.Unit() < 0.5f) { BuildTree(b, c, layout); continue; }
                BuildProp(b, layout, c, kind);
            }
        s.Eye = V(s.Path[0].X, 1.7f, s.Path[0].Z);
        for (int i = 0; i < BotCount; i++)
        {
            Actor& a = s.Bots[i];
            a.Team = i % 2;
            a.P = a.Team ? FpsSpawnSpot(b, -54, -40) : FpsSpawnSpot(b, 40, 54);
            a.Target = FpsAdvanceSpot(b);
            a.Facing = Normalize(Sub(a.Target, a.P));
            a.Stride = 2.25f;
            a.Hp = 100;
            a.Ammo = 30;
            a.Enemy = -1;
            a.Cooldown = b.Rng.Range(0.3f, 1.2f);
            a.GrenadeTimer = b.Rng.Range(4, 14);
            a.Think = b.Rng.Range(0, 0.3f);
        }
        s.Forward = V(1, 0, 0);
        s.Ammo = 30;
        s.Pace = 4.8f;
        s.Reserve = 120;
        s.PlayerHp = 100;
        s.GrenadeTimer = 6;
        s.TargetBot = -1;
        s.ArtilleryTimer = 4;
        BuildCoverGrid(s);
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

    // ---------------------------------------------------------------- 战斗
    void AddDecal(FpsState& s, Vec p, Vec n, int32_t kind)
    {
        Decal& d = s.Decals[s.DecalCursor];
        s.DecalCursor = (s.DecalCursor + 1) % MaxDecals;
        d.P = p;
        d.N = n;
        d.Kind = kind;
        d.Life = kind ? 25.0f : 14.0f;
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

    void PushKill(FpsState& s, int32_t killerTeam, int32_t victimTeam, bool head)
    {
        for (int i = 4; i > 0; i--) s.Kills[i] = s.Kills[i - 1];
        s.Kills[0].KillerTeam = killerTeam;
        s.Kills[0].VictimTeam = victimTeam;
        s.Kills[0].Age = 0;
        s.Kills[0].Head = head ? 1 : 0;
        if (s.KillCount < 5) s.KillCount++;
    }

    // 倒地 朝中弹方向往后倒
    void Kill(Bench& b, int32_t victim, int32_t killer, int32_t killerTeam, bool head, Vec dir)
    {
        FpsState& s = *b.Fps;
        Actor& a = s.Bots[victim];
        a.Hp = 0;
        a.Dead = 0.001f;
        a.Move = V(0, 0, 0);
        a.Aim = 0;
        a.Reload = 0;
        Vec back = Normalize(V(-dir.X, 0, -dir.Z));
        a.Facing = back;
        s.Score[killerTeam & 1]++;
        PushKill(s, killerTeam & 1, a.Team, head);
        Blood(b, head ? ActorHead(a) : ActorChest(a), dir, 10);
        if (killer == -1) s.KillMarker = 0.5f;
    }

    void Damage(Bench& b, int32_t victim, float amount, int32_t killer, int32_t killerTeam, bool head, Vec dir)
    {
        Actor& a = b.Fps->Bots[victim];
        if (a.Dead > 0) return;
        a.Hit = 0.22f;
        a.Hp -= amount;
        if (a.Hp <= 0) Kill(b, victim, killer, killerTeam, head, dir);
    }

    // shooter 是 -1 时是玩家开枪 手雷用 -2 其余是敌人编号
    void FpsShoot(Bench& b, Vec muzzle, Vec dir, int32_t shooter)
    {
        FpsState& s = *b.Fps;
        Vec normal;
        float best = FpsRayCoverNormal(s, muzzle, dir, 140, normal);
        int32_t shooterTeam = shooter < 0 ? 1 : s.Bots[shooter].Team;
        int32_t hitBot = -1;
        bool head = false, hitPlayer = false;
        for (int i = 0; i < BotCount; i++)
        {
            const Actor& a = s.Bots[i];
            if (i == shooter || a.Dead > 0) continue;
            float t;
            if (RaySphere(muzzle, dir, ActorChest(a), 0.4f, t) && t < best && t > 0.3f) { best = t; hitBot = i; head = false; }
            if (RaySphere(muzzle, dir, Add(a.P, V(0, Lerp(0.85f, 0.55f, a.Crouch), 0)), 0.33f, t) && t < best && t > 0.3f) { best = t; hitBot = i; head = false; }
            if (RaySphere(muzzle, dir, ActorHead(a), 0.17f, t) && t < best && t > 0.3f) { best = t; hitBot = i; head = true; }
        }
        if (shooterTeam == 0)
        {
            float t;
            if (RaySphere(muzzle, dir, Sub(s.Eye, V(0, 0.45f, 0)), 0.5f, t) && t < best) { best = t; hitPlayer = true; hitBot = -1; }
        }
        Vec hit = Mad(muzzle, dir, best);
        // 曳光 枪口火光 枪口烟
        Particle* tracer = Spawn(b, ParticleTracer, Mad(muzzle, dir, 1.5f), Mul(dir, 280), 1.0f, 0.82f, 0.45f, 0.03f, Min(0.5f, best / 280));
        tracer->Stretch = 0.02f;
        for (int i = 0; i < 4; i++)
            Spawn(b, ParticleGlow, Mad(muzzle, dir, 0.1f * i), Mul(dir, 2), 1.0f, 0.68f, 0.25f, 0.26f - i * 0.05f, 0.045f);
        Particle* puff = Spawn(b, ParticleSmoke, Mad(muzzle, dir, 0.25f), Add(Mul(dir, 0.8f), V(0, 0.35f, 0)), 0.5f, 0.5f, 0.5f, 0.1f, 0.7f);
        puff->Drag = 2;
        puff->Gravity = -0.4f;
        AddLight(b, muzzle, 8, 1.0f, 0.7f, 0.35f, 4, 0.05f);
        if (hitBot >= 0)
        {
            Actor& victim = s.Bots[hitBot];
            Blood(b, hit, dir, head ? 6 : 4);
            if (victim.Team != shooterTeam)
            {
                Damage(b, hitBot, head ? 100.0f : b.Rng.Range(24, 36), shooter, shooterTeam, head, dir);
                if (shooter < 0) s.HitMarker = 0.18f;
                // 被打的人下一次思考前先盯住开枪的人
                if (shooter >= 0 && victim.Dead <= 0) victim.Think = 0;
            }
        }
        else if (hitPlayer)
        {
            s.Damage = Min(1.0f, s.Damage + 0.3f);
            s.PlayerHp = Max(8.0f, s.PlayerHp - 5);
        }
        else if (best < 139)
        {
            // 火花 碎屑 灰尘 弹孔
            for (int i = 0; i < 8; i++)
            {
                Vec d = Normalize(Add(Mul(normal, 0.8f), V(b.Rng.Range(-0.7f, 0.7f), b.Rng.Range(0, 0.9f), b.Rng.Range(-0.7f, 0.7f))));
                Particle* spark = Spawn(b, ParticleSpark, hit, Mul(d, b.Rng.Range(4, 10)), 1.0f, 0.75f, 0.4f, 0.03f, b.Rng.Range(0.12f, 0.35f));
                spark->Gravity = 12;
                spark->Stretch = 0.02f;
            }
            for (int i = 0; i < 3; i++)
            {
                Particle* dust = Spawn(b, ParticleSmoke, Mad(hit, normal, 0.1f), Add(Mul(normal, b.Rng.Range(0.4f, 1.2f)), V(b.Rng.Range(-0.3f, 0.3f), b.Rng.Range(0.2f, 0.8f), b.Rng.Range(-0.3f, 0.3f))),
                    0.42f, 0.4f, 0.37f, 0.25f, b.Rng.Range(0.6f, 1.1f));
                dust->Drag = 2;
            }
            AddDecal(s, hit, normal, 0);
            AddLight(b, Mad(hit, normal, 0.3f), 3.5f, 1.0f, 0.6f, 0.3f, 1.6f, 0.05f);
        }
        if (shooter < 0)
        {
            // 弹壳从枪的右侧抛出
            Vec right = Normalize(Cross(V(0, 1, 0), s.Forward));
            Particle* shell = Spawn(b, ParticleSpark, Add(Mad(s.Eye, s.Forward, 0.45f), Mad(Mul(right, 0.25f), V(0, 1, 0), -0.18f)),
                Add(Add(Mul(right, 3.2f), V(0, 2.4f, 0)), Mul(s.Forward, -0.6f)), 0.85f, 0.65f, 0.25f, 0.025f, 0.7f);
            shell->Gravity = 11;
            shell->Stretch = 0.01f;
        }
    }

    void ThrowGrenade(FpsState& s, Vec from, Vec to, int32_t team)
    {
        for (int k = 0; k < MaxGrenades; k++)
        {
            Grenade& g = s.Grenades[k];
            if (g.Active) continue;
            float t = 0.9f + DistanceXZ(from, to) * 0.025f;
            g.P = from;
            g.V = V((to.X - from.X) / t, (to.Y - from.Y + 0.5f * 9.8f * t * t) / t, (to.Z - from.Z) / t);
            g.Fuse = t + 0.6f;
            g.Spin = 0;
            g.Team = team;
            g.Active = 1;
            return;
        }
    }

    void Blast(Bench& b, Vec p, int32_t team, float radius, float scale)
    {
        FpsState& s = *b.Fps;
        Explosion(b, Add(p, V(0, 0.3f, 0)), scale);
        AddDecal(s, V(p.X, 0.06f, p.Z), V(0, 1, 0), 1);
        for (int i = 0; i < 12; i++)
        {
            Vec d = Normalize(V(b.Rng.Range(-1, 1), b.Rng.Range(0.4f, 1.4f), b.Rng.Range(-1, 1)));
            Particle* chunk = Spawn(b, ParticleSpark, Add(p, V(0, 0.2f, 0)), Mul(d, b.Rng.Range(5, 12)), 0.25f, 0.22f, 0.2f, 0.06f, b.Rng.Range(0.8f, 1.5f));
            chunk->Gravity = 12;
            chunk->Stretch = 0.01f;
        }
        for (int i = 0; i < BotCount; i++)
        {
            Actor& a = s.Bots[i];
            if (a.Dead > 0) continue;
            float d = DistanceXZ(a.P, p);
            if (d < radius) Damage(b, i, 150 * (1 - d / radius), -2, team, false, Normalize(Sub(a.P, p)));
        }
        float pd = DistanceXZ(p, s.Eye);
        if (pd < 45 * scale) s.Shake = Max(s.Shake, 1 - pd / (45 * scale));
        if (pd < radius + 1) s.Damage = 1;
    }

    void GrenadeBlast(Bench& b, Vec p, int32_t team) { Blast(b, p, team, 7, 1.0f); }

    // 炮击 每隔几秒落一轮 一轮四到六发 大多落在玩家前方 不会直接落在玩家身边
    void UpdateArtillery(Bench& b)
    {
        FpsState& s = *b.Fps;
        float dt = b.Dt;
        s.ArtilleryTimer -= dt;
        if (s.ArtilleryTimer <= 0)
        {
            s.BarrageLeft = 4 + static_cast<int32_t>(b.Rng.Next() % 3);
            s.BarrageTeam ^= 1;
            s.BarrageGap = 0;
            if (b.Rng.Unit() < 0.6f) s.BarrageCenter = Mad(s.Eye, Normalize(V(s.Forward.X, 0, s.Forward.Z)), b.Rng.Range(20, 42));
            else s.BarrageCenter = V(b.Rng.Range(-45, 45), 0, b.Rng.Range(-45, 45));
            s.ArtilleryTimer = b.Rng.Range(7, 11);
        }
        if (s.BarrageLeft > 0)
        {
            s.BarrageGap -= dt;
            if (s.BarrageGap <= 0)
            {
                for (int k = 0; k < MaxShells; k++)
                {
                    Shell& shell = s.Shells[k];
                    if (shell.Active) continue;
                    Vec target = Add(s.BarrageCenter, V(b.Rng.Range(-9, 9), 0, b.Rng.Range(-9, 9)));
                    target.X = Clamp(target.X, -54, 54);
                    target.Z = Clamp(target.Z, -54, 54);
                    Vec away = V(target.X - s.Eye.X, 0, target.Z - s.Eye.Z);
                    float gap = Length(away);
                    if (gap < 12) target = Mad(V(s.Eye.X, 0, s.Eye.Z), gap > 0.1f ? Mul(away, 1.0f / gap) : V(1, 0, 0), 12);
                    target.Y = 0;
                    shell.Target = target;
                    shell.Delay = 1.2f;
                    shell.P = Add(target, V(b.Rng.Range(-25, 25), 110, b.Rng.Range(-25, 25)));
                    shell.V = Mul(Sub(target, shell.P), 1.0f / shell.Delay);
                    shell.Active = 1;
                    break;
                }
                s.BarrageLeft--;
                s.BarrageGap = b.Rng.Range(0.2f, 0.5f);
            }
        }
        for (int k = 0; k < MaxShells; k++)
        {
            Shell& shell = s.Shells[k];
            if (!shell.Active) continue;
            shell.P = Mad(shell.P, shell.V, dt);
            shell.Delay -= dt;
            Vec dir = Normalize(shell.V);
            Particle* streak = Spawn(b, ParticleTracer, shell.P, Mul(dir, 30), 1.0f, 0.8f, 0.5f, 0.06f, 0.05f);
            streak->Stretch = 0.12f;
            Particle* trail = Spawn(b, ParticleSmoke, shell.P, V(b.Rng.Range(-0.3f, 0.3f), 0.2f, b.Rng.Range(-0.3f, 0.3f)), 0.55f, 0.55f, 0.55f, 0.25f, 1.6f);
            trail->Drag = 1;
            if (shell.Delay <= 0)
            {
                Blast(b, shell.Target, s.BarrageTeam, 9, 1.7f);
                shell.Active = 0;
            }
        }
    }

    // 燃烧的车 火苗 黑烟柱 火星 按时间均匀发射 帧率不影响粒子数量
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
        // 空中飘的火星和灰尘 围着玩家 一直保持两千个左右
        s.AmbientCarry += dt * 420;
        while (s.AmbientCarry >= 1)
        {
            s.AmbientCarry -= 1;
            Vec p = Add(s.Eye, V(b.Rng.Range(-35, 35), b.Rng.Range(-1.5f, 9), b.Rng.Range(-35, 35)));
            if (p.Y < 0.2f) p.Y = 0.2f;
            bool spark = b.Rng.Unit() < 0.35f;
            Particle* mote = Spawn(b, spark ? ParticleEmber : ParticleSmoke, p, V(b.Rng.Range(-0.3f, 0.3f), b.Rng.Range(0.05f, 0.4f), b.Rng.Range(-0.3f, 0.3f)),
                spark ? 1.0f : 0.6f, spark ? 0.45f : 0.56f, spark ? 0.12f : 0.5f, spark ? 0.018f : 0.035f, b.Rng.Range(4, 6));
            mote->Drag = 0.2f;
        }
    }

    // 掩体按格子登记 粒子碰撞时只查所在格子里的几个
    void BuildCoverGrid(FpsState& s)
    {
        for (int i = 0; i < GridSize * GridSize; i++) s.GridCount[i] = 0;
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1)
            {
                int32_t start = 0;
                for (int i = 0; i < GridSize * GridSize; i++) { s.GridStart[i] = static_cast<int16_t>(start); start += s.GridCount[i]; s.GridCount[i] = 0; }
            }
            int32_t total = 0;
            for (int32_t c = 0; c < s.CoverCount; c++)
            {
                const Box& box = s.Covers[c];
                if (box.Min.Y > 8) continue;
                int x0 = static_cast<int>((box.Min.X + 64) / GridCell), x1 = static_cast<int>((box.Max.X + 64) / GridCell);
                int z0 = static_cast<int>((box.Min.Z + 64) / GridCell), z1 = static_cast<int>((box.Max.Z + 64) / GridCell);
                for (int z = z0 < 0 ? 0 : z0; z <= (z1 >= GridSize ? GridSize - 1 : z1); z++)
                    for (int x = x0 < 0 ? 0 : x0; x <= (x1 >= GridSize ? GridSize - 1 : x1); x++)
                    {
                        if (total >= MaxGridItems) continue;
                        int cell = z * GridSize + x;
                        if (pass == 1) s.GridItems[s.GridStart[cell] + s.GridCount[cell]] = static_cast<int16_t>(c);
                        s.GridCount[cell]++;
                        total++;
                    }
            }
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
            g.V.Y -= 9.8f * dt;
            Vec next = Mad(g.P, g.V, dt);
            if (next.Y < 0.07f) { next.Y = 0.07f; g.V.Y = -g.V.Y * 0.3f; g.V.X *= 0.55f; g.V.Z *= 0.55f; }
            if (InsideCover(s, next)) { g.V.X *= -0.35f; g.V.Z *= -0.35f; next = V(g.P.X, next.Y, g.P.Z); }
            g.P = next;
            g.Spin += dt * 14 * Min(1.0f, Length(g.V) * 0.2f);
            g.Fuse -= dt;
            if (g.Fuse <= 0) { GrenadeBlast(b, g.P, g.Team); g.Active = 0; }
        }
    }

    // 敌人的视线判断和找目标 分到线程上算 只改各自的数据
    // 每个敌人隔一会才重新找一次目标 找离自己最近的几个对手 第一个看得见的就是目标
    void FpsBotThink(Bench& b, int32_t first, int32_t end)
    {
        FpsState& s = *b.Fps;
        for (int32_t i = first; i < end; i++)
        {
            Actor& a = s.Bots[i];
            if (a.Dead > 0) { a.Visible = 0; continue; }
            Vec eye = Add(a.P, V(0, Lerp(1.62f, 1.18f, a.Crouch), 0));
            Vec toPlayer = Sub(s.Eye, eye);
            float playerDistance = Length(toPlayer);
            a.Visible = playerDistance < 80 && FpsRayCover(s, eye, Mul(toPlayer, 1.0f / Max(playerDistance, 0.01f)), playerDistance) >= playerDistance - 0.5f ? 1 : 0;
            if (a.Think > 0) continue;
            int32_t candidates[4];
            float distances[4];
            int32_t count = 0;
            for (int32_t j = 0; j <= BotCount; j++)
            {
                float d;
                if (j == BotCount)
                {
                    if (a.Team != 0) continue;
                    d = playerDistance;
                }
                else
                {
                    const Actor& o = s.Bots[j];
                    if (o.Team == a.Team || o.Dead > 0) continue;
                    d = DistanceXZ(o.P, a.P);
                }
                if (d > 75) continue;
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
                Vec target = j == BotCount ? Sub(s.Eye, V(0, 0.3f, 0)) : ActorChest(s.Bots[j]);
                Vec to = Sub(target, eye);
                float d = Length(to);
                if (FpsRayCover(s, eye, Mul(to, 1.0f / Max(d, 0.01f)), d) >= d - 0.6f) { a.Enemy = j; break; }
            }
        }
    }

    void RespawnBot(Bench& b, Actor& a)
    {
        a.P = a.Team ? FpsSpawnSpot(b, -54, -42) : FpsSpawnSpot(b, 42, 54);
        a.Target = FpsAdvanceSpot(b);
        a.Facing = Normalize(V(a.Target.X - a.P.X, 0, a.Target.Z - a.P.Z));
        a.Move = V(0, 0, 0);
        a.Hp = 100;
        a.Dead = 0;
        a.Ammo = 30;
        a.Reload = 0;
        a.Aim = 0;
        a.Crouch = 0;
        a.WantCrouch = 0;
        a.Enemy = -1;
        a.Hit = 0;
    }

    // 移动被挡时左右试几个方向 都不行就停下
    bool SteerActor(FpsState& s, Actor& a, Vec velocity, float dt)
    {
        Vec before = a.P;
        Vec move = a.Move;
        float speed = a.Speed, phase = a.Phase;
        const float tries[5] = { 0, 0.8f, -0.8f, 1.6f, -1.6f };
        for (int k = 0; k < 5; k++)
        {
            a.P = before;
            a.Move = move;
            a.Speed = speed;
            a.Phase = phase;
            MoveActor(a, RotateY(velocity, tries[k]), dt);
            if (!FpsBlocked(s, a.P, 0.6f) && DistanceXZ(a.P, s.Eye) > 1.6f) return k == 0;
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
        for (int i = 0; i < BotCount; i++)
        {
            Actor& a = s.Bots[i];
            if (a.Dead > 0)
            {
                a.Dead += dt;
                if (a.Dead > 5.2f) RespawnBot(b, a);
                continue;
            }
            if (a.Hit > 0) a.Hit -= dt;
            if (a.Think <= 0) a.Think = 0.22f + (i % 5) * 0.03f;
            Vec enemy = V(0, 0, 0);
            bool engaged = false;
            if (a.Enemy == BotCount) { enemy = Sub(s.Eye, V(0, 0.35f, 0)); engaged = true; }
            else if (a.Enemy >= 0 && s.Bots[a.Enemy].Dead <= 0) { enemy = ActorChest(s.Bots[a.Enemy]); engaged = true; }
            else a.Enemy = -1;
            if (a.Reload > 0) { a.Reload -= dt; if (a.Reload <= 0) a.Ammo = 30; }
            Vec flat = Normalize(V(a.Facing.X, 0, a.Facing.Z));
            Vec velocity = V(0, 0, 0);
            if (engaged)
            {
                a.Aim = Min(1.0f, a.Aim + dt * 3.5f);
                Vec look = V(enemy.X - a.P.X, 0, enemy.Z - a.P.Z);
                float horizontal = Max(1.0f, Length(look));
                a.Facing = Normalize(LerpVec(flat, Mul(look, 1.0f / horizontal), 1 - ExpNeg(dt * 9)));
                float muzzleY = a.P.Y + Lerp(1.45f, 1.05f, a.Crouch);
                a.AimPitch = Clamp((enemy.Y - muzzleY) / horizontal, -0.6f, 0.6f);
                // 交火时左右横移 有时蹲下 血少了更爱蹲
                a.StrafeTimer -= dt;
                if (a.StrafeTimer <= 0)
                {
                    float roll = b.Rng.Unit();
                    a.Strafe = roll < 0.35f ? -1.0f : roll < 0.7f ? 1.0f : 0.0f;
                    a.WantCrouch = (a.Hp < 60 ? b.Rng.Unit() < 0.6f : b.Rng.Unit() < 0.25f) ? 1.0f : 0.0f;
                    a.StrafeTimer = b.Rng.Range(0.7f, 1.8f);
                }
                if (a.WantCrouch < 0.5f) velocity = Mul(V(flat.Z, 0, -flat.X), a.Strafe * 2.4f);
                a.Cooldown -= dt;
                // 枪口真的对准了 而且中间没有掩体才开火 否则下一帧重新找目标
                bool ready = false;
                Vec muzzle = V(0, 0, 0);
                if (a.Cooldown <= 0 && a.Reload <= 0 && a.Aim > 0.9f)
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
                if (ready)
                {
                    float spread = 0.022f + (a.Speed > 1 ? 0.025f : 0) - a.Crouch * 0.008f + (a.Enemy == BotCount ? 0.04f : 0) + (a.Hit > 0 ? 0.03f : 0);
                    Vec dir = Normalize(Add(Normalize(Sub(enemy, muzzle)), V(b.Rng.Range(-spread, spread), b.Rng.Range(-spread, spread) * 0.7f, b.Rng.Range(-spread, spread))));
                    FpsShoot(b, muzzle, dir, i);
                    a.Ammo--;
                    a.Burst++;
                    a.Cooldown = (a.Burst % (3 + i % 3) == 0) ? b.Rng.Range(0.35f, 0.9f) : 0.1f;
                    if (a.Ammo <= 0) { a.Reload = 2.3f; a.Burst = 0; }
                }
                a.GrenadeTimer -= dt;
                float range = DistanceXZ(enemy, a.P);
                if (a.GrenadeTimer <= 0 && range > 10 && range < 32 && a.Reload <= 0)
                {
                    ThrowGrenade(s, Add(a.P, V(0, 1.7f, 0)), V(enemy.X + b.Rng.Range(-2, 2), 0.1f, enemy.Z + b.Rng.Range(-2, 2)), a.Team);
                    a.GrenadeTimer = b.Rng.Range(9, 16);
                }
            }
            else
            {
                a.Aim = Max(0.0f, a.Aim - dt * 2);
                a.WantCrouch = 0;
                a.AimPitch = 0;
                if (DistanceXZ(a.P, a.Target) < 1.5f) a.Target = FpsAdvanceSpot(b);
                Vec d = V(a.Target.X - a.P.X, 0, a.Target.Z - a.P.Z);
                Vec want = Normalize(d);
                a.Facing = Normalize(LerpVec(flat, want, 1 - ExpNeg(dt * 5)));
                // 先转身再加速 转弯时跑得慢一点
                velocity = Mul(want, 4.6f * Clamp(Dot(flat, want) * 0.7f + 0.4f, 0.3f, 1.0f));
                if (a.Reload <= 0 && a.Ammo < 15) { a.Reload = 2.3f; a.Burst = 0; }
            }
            a.Crouch = Lerp(a.Crouch, a.WantCrouch, 1 - ExpNeg(dt * 6));
            if (!SteerActor(s, a, velocity, dt))
            {
                if (engaged) a.Strafe = -a.Strafe;
                else if (a.Speed < 0.1f) a.Target = FpsAdvanceSpot(b);
            }
        }

        // 互相让开 不会叠在一起
        for (int i = 0; i < BotCount; i++)
            for (int j = i + 1; j < BotCount; j++)
            {
                Actor& p = s.Bots[i];
                Actor& q = s.Bots[j];
                if (p.Dead > 0 || q.Dead > 0) continue;
                float dx = q.P.X - p.P.X, dz = q.P.Z - p.P.Z, d2 = dx * dx + dz * dz;
                if (d2 >= 1.1f * 1.1f || d2 < 1e-6f) continue;
                float d = Sqrt(d2), push = (1.1f - d) * 0.5f / d;
                Vec pBefore = p.P, qBefore = q.P;
                p.P.X -= dx * push; p.P.Z -= dz * push;
                q.P.X += dx * push; q.P.Z += dz * push;
                if (FpsBlocked(s, p.P, 0.6f)) p.P = pBefore;
                if (FpsBlocked(s, q.P, 0.6f)) q.P = qBefore;
            }

        // 镜头周围 1.6 米内不留人 活人和倒地的都推开 镜头不会钻进模型里
        for (int i = 0; i < BotCount; i++)
        {
            Actor& a = s.Bots[i];
            float dx = a.P.X - s.Eye.X, dz = a.P.Z - s.Eye.Z, d = Sqrt(dx * dx + dz * dz);
            float clearance = a.Dead > 0 ? 2.2f : 1.6f;
            if (d >= clearance) continue;
            Vec dir = d > 1e-3f ? V(dx / d, 0, dz / d) : V(1, 0, 0);
            Vec pushed = V(s.Eye.X + dir.X * clearance, a.P.Y, s.Eye.Z + dir.Z * clearance);
            if (!FpsBlocked(s, pushed, 0.4f)) a.P = pushed;
            else
            {
                // 推不动就往侧面挪
                Vec side = V(-dir.Z, 0, dir.X);
                Vec alt = V(s.Eye.X + side.X * clearance, a.P.Y, s.Eye.Z + side.Z * clearance);
                Vec alt2 = V(s.Eye.X - side.X * clearance, a.P.Y, s.Eye.Z - side.Z * clearance);
                if (!FpsBlocked(s, alt, 0.4f)) a.P = alt;
                else if (!FpsBlocked(s, alt2, 0.4f)) a.P = alt2;
            }
        }
    }

    void UpdateFps(Bench& b)
    {
        FpsState& s = *b.Fps;
        float dt = b.Dt;
        // 玩家沿路线前进 没敌人时小跑 看到敌人放慢 开镜时几乎停下 头部随步子起伏
        float wantPace = Lerp(s.TargetBot >= 0 ? 2.4f : 4.8f, 1.2f, s.Zoom);
        s.Pace = Lerp(s.Pace, wantPace, 1 - ExpNeg(dt * 3));
        s.Travel += dt * s.Pace;
        Vec feet = PathPoint(s.Path, s.PathLengths, PathCount, s.PathTotal, s.Travel);
        Vec ahead = PathPoint(s.Path, s.PathLengths, PathCount, s.PathTotal, s.Travel + 4);
        Vec moveDir = Normalize(Sub(ahead, feet));
        float stepPhase = s.Travel * 2.2f;
        float stride = Clamp(s.Pace / 4.8f, 0.2f, 1.0f);
        float bob = (Abs(Sin(stepPhase)) - 0.5f) * 0.07f * stride * (1 - s.Zoom * 0.7f);
        float sway = Sin(stepPhase) * 0.03f * stride * (1 - s.Zoom * 0.7f);
        Vec right = Normalize(Cross(V(0, 1, 0), moveDir));
        s.Eye = Add(Mad(feet, right, sway), V(0, 1.68f + bob, 0));

        for (int i = 0; i < BotCount; i++) s.Bots[i].Think -= dt;
        ParallelFor(b, BotCount, FpsBotThink);
        UpdateBots(b);
        UpdateGrenades(b);
        UpdateArtillery(b);
        UpdateFires(b);

        // 玩家找目标 只打红方 看得见 越近越正前方越优先
        int32_t target = -1;
        float bestScore = 1e9f;
        for (int i = 0; i < BotCount; i++)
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
        s.Forward = Normalize(LerpVec(s.Forward, desired, turn));
        s.Zoom = target >= 0 && targetDistance > 14 && s.Reload <= 0 ? Min(1.0f, s.Zoom + dt * 5) : Max(0.0f, s.Zoom - dt * 4);
        b.Fov = Lerp(1.25f, 0.82f, s.Zoom);

        // 开火 一梭子五六发 后坐力上抬镜头 打空换弹 换弹约两秒
        s.FireTimer -= dt;
        // 输入延迟测量要求的反应 没有目标时不开枪 只在画面上闪一下
        bool forced = s.ForcedShot > 0 && target >= 0;
        if (s.ForcedShot > 0 && target < 0) s.ForcedShot = 0;
        bool aligned = target >= 0 && Dot(s.Forward, desired) > 0.995f;
        if ((aligned && s.FireTimer <= 0 && s.Ammo > 0 && s.Reload <= 0) || forced)
        {
            Vec r = Normalize(Cross(V(0, 1, 0), s.Forward));
            Vec up = Cross(s.Forward, r);
            float spread = Lerp(0.012f, 0.004f, s.Zoom);
            Vec offset = Add(Mul(r, b.Rng.Range(-spread, spread)), Mul(up, b.Rng.Range(-spread * 0.7f, spread) + s.Recoil * 0.015f));
            Vec dir = Normalize(Add(forced ? desired : s.Forward, offset));
            Vec muzzle = Add(Add(Mad(s.Eye, s.Forward, 0.9f), Mul(r, Lerp(0.2f, 0.0f, s.Zoom))), Mul(up, Lerp(-0.16f, -0.08f, s.Zoom)));
            FpsShoot(b, muzzle, dir, -1);
            s.Recoil = Min(1.0f, s.Recoil + 0.35f);
            s.Burst++;
            if (s.Ammo > 0) s.Ammo--;
            s.FireTimer = (s.Burst % 6 == 0) ? 0.45f : 0.086f;
            s.ForcedShot = 0;
            s.Flash = 0.05f;
        }
        if (s.Ammo <= 0 && s.Reload <= 0) { s.Reload = 2.2f; s.Burst = 0; }
        if (s.Reload > 0)
        {
            s.Reload -= dt;
            if (s.Reload <= 0) { s.Ammo = 30; s.Reserve = s.Reserve >= 30 ? s.Reserve - 30 : 210; }
        }
        s.Recoil = Max(0.0f, s.Recoil - dt * 4.5f);
        if (s.HitMarker > 0) s.HitMarker -= dt;
        if (s.KillMarker > 0) s.KillMarker -= dt;
        if (s.Flash > 0) s.Flash -= dt;
        s.Damage = Max(0.0f, s.Damage - dt * 1.2f);
        if (s.Damage < 0.05f) s.PlayerHp = Min(100.0f, s.PlayerHp + dt * 9);
        for (int i = 0; i < 5; i++) s.Kills[i].Age += dt;
        for (int i = 0; i < MaxDecals; i++) if (s.Decals[i].Life > 0) s.Decals[i].Life -= dt;

        // 玩家隔一阵往目标扔一颗手雷
        s.GrenadeTimer -= dt;
        if (s.GrenadeTimer <= 0 && target >= 0 && targetDistance > 12 && targetDistance < 34)
        {
            Vec at = s.Bots[target].P;
            ThrowGrenade(s, Add(Mad(s.Eye, s.Forward, 0.5f), V(0, 0.1f, 0)), V(at.X, 0.1f, at.Z), 1);
            s.GrenadeTimer = b.Rng.Range(8, 13);
        }

        s.Shake = Max(0.0f, s.Shake - dt * 1.5f);
        Vec shake = V(Sin(b.Time * 71) * s.Shake * 0.06f, Sin(b.Time * 53) * s.Shake * 0.05f, 0);
        // 后坐力只让镜头临时上跳 约 3 度 很快回落 不累加进瞄准方向
        Vec kicked = Normalize(Add(s.Forward, V(0, s.Recoil * Lerp(0.055f, 0.03f, s.Zoom), 0)));
        b.Eye = Add(s.Eye, shake);
        b.Target = Add(Mad(s.Eye, kicked, 10), shake);

        for (int i = 0; i < BotCount; i++)
        {
            const Actor& a = s.Bots[i];
            if (DistanceXZ(a.P, s.Eye) > 95) continue;
            DrawActor(b, a, i);
        }
        // 飞行中的手雷 弹孔和爆炸焦痕
        for (int k = 0; k < MaxGrenades; k++)
        {
            const Grenade& g = s.Grenades[k];
            if (!g.Active) continue;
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
            float size = d.Kind ? 2.6f : 0.11f;
            float fade = Clamp(d.Life / 3, 0, 1);
            Dynamic(b, Orient(t, n, bt, Mad(d.P, n, 0.012f), V(size * fade, 0.012f, size * fade)), 0.04f, 0.035f, 0.03f, d.Kind ? MeshCylinder : MeshCube);
        }
        for (int i = 0; i < s.LampCount; i++) FrameLight(b, s.Lamps[i], 16, 1.0f, 0.82f, 0.55f, 1.3f);
    }

    // 第一人称的枪 跟着镜头 跑动晃动 开镜时移到正中 用红点瞄准 换弹时枪身侧倾下沉 左手换弹匣
    void DrawViewModel(Bench& b)
    {
        FpsState& s = *b.Fps;
        Vec f = Normalize(Sub(b.Target, b.Eye));
        Vec r = Normalize(Cross(V(0, 1, 0), f));
        Vec u = Cross(f, r);
        float z = s.Zoom;
        float stepPhase = s.Travel * 2.2f;
        float sway = Sin(stepPhase * 0.5f) * 0.014f * (1 - z * 0.85f);
        float bob = (Abs(Sin(stepPhase)) - 0.5f) * 0.016f * (1 - z * 0.85f);
        float reloadT = s.Reload > 0 ? Clamp(1 - s.Reload / 2.2f, 0, 1) : 0;
        float dip = s.Reload > 0 ? Sin(reloadT * Pi) : 0;
        Vec base = Add(Add(Mad(b.Eye, f, 0.58f - s.Recoil * 0.06f), Mul(r, Lerp(0.21f, 0.0f, z) + sway)), Mul(u, Lerp(-0.21f, -0.112f, z) + bob - dip * 0.1f + s.Recoil * 0.02f));
        Vec fk = Normalize(Add(f, Mul(u, s.Recoil * 0.07f + dip * 0.18f)));
        float roll = dip * 0.6f;
        Vec rr = Normalize(Add(Mul(r, Cos(roll)), Mul(u, Sin(roll))));
        rr = Normalize(Sub(rr, Mul(fk, Dot(rr, fk))));
        Vec uu = Cross(fk, rr);
        RifleFrame rifle = { base, rr, uu, fk, 1.0f };
        // 弹匣 换弹时先掉出去 再从下面装进来 左手跟着去拿
        Vec magShift = V(0, 0, 0);
        Vec leftHand = RifleAt(rifle, 0, -0.045f, 0.24f);
        if (s.Reload > 0)
        {
            if (reloadT < 0.3f) magShift = Mul(uu, -reloadT / 0.3f * 0.5f);
            else if (reloadT < 0.5f) magShift = Mul(uu, -0.6f);
            else if (reloadT < 0.85f) magShift = Mul(uu, -(0.85f - reloadT) / 0.35f * 0.35f);
            float reach = reloadT < 0.5f ? reloadT * 2 : 2 - reloadT * 2;
            leftHand = LerpVec(leftHand, Add(RifleAt(rifle, 0, -0.2f, 0.07f), magShift), Clamp(reach * 1.6f, 0, 1));
        }
        DrawRifle(b, rifle, true, true, magShift, false);
        if (z > 0.6f) Glow(Dynamic(b, Place(RifleAt(rifle, 0, 0.115f, 0.016f), V(0.004f, 0.004f, 0.004f)), 1.0f, 0.1f, 0.05f, MeshSphere), 4.0f);
        // 右手 手掌包住握把 三根手指在握把前面 食指搭在扳机护圈上 拇指绕到左侧
        const TeamLook& look = Looks[1];
        float gr = 0.16f, gg = 0.15f, gb = 0.13f;
        Vec grip = RifleAt(rifle, 0, -0.125f, -0.12f);
        Dynamic(b, Orient(rr, uu, fk, Add(grip, Mul(rr, 0.018f)), V(0.05f, 0.11f, 0.085f)), gr, gg, gb);
        for (int k = 0; k < 3; k++)
            Dynamic(b, Orient(rr, uu, fk, RifleAt(rifle, -0.012f, -0.115f - k * 0.024f, -0.085f), V(0.075f, 0.021f, 0.03f)), gr * 0.9f, gg * 0.9f, gb * 0.9f);
        Dynamic(b, Segment(RifleAt(rifle, 0.012f, -0.086f, -0.085f), RifleAt(rifle, 0.012f, -0.088f, -0.01f), 0.02f, 0.02f, rr), gr, gg, gb, MeshCylinder);
        Dynamic(b, Segment(RifleAt(rifle, -0.03f, -0.08f, -0.13f), RifleAt(rifle, -0.034f, -0.06f, -0.07f), 0.022f, 0.022f, rr), gr, gg, gb, MeshCylinder);
        Vec rightWrist = Add(Add(Mad(grip, fk, -0.1f), Mul(uu, -0.07f)), Mul(rr, 0.05f));
        Dynamic(b, Segment(grip, rightWrist, 0.07f, 0.08f, rr), gr, gg, gb);
        Dynamic(b, Segment(rightWrist, Add(Add(Mad(rightWrist, fk, -0.28f), Mul(uu, -0.16f)), Mul(rr, 0.1f)), 0.095f, 0.095f, rr), look.Shirt[0], look.Shirt[1], look.Shirt[2], MeshCylinder);
        Dynamic(b, Segment(rightWrist, Mad(rightWrist, Normalize(Sub(rightWrist, grip)), 0.03f), 0.1f, 0.1f, rr), look.Shirt[0] * 0.8f, look.Shirt[1] * 0.8f, look.Shirt[2] * 0.8f, MeshCylinder);
        // 左手 托住护木 手指扣在右侧 拇指压在上面 手腕上有表
        Dynamic(b, Orient(rr, uu, fk, Add(leftHand, Mul(uu, -0.03f)), V(0.085f, 0.04f, 0.1f)), gr, gg, gb);
        Dynamic(b, Orient(rr, uu, fk, Add(leftHand, Mul(rr, 0.042f)), V(0.022f, 0.06f, 0.09f)), gr * 0.9f, gg * 0.9f, gb * 0.9f);
        Dynamic(b, Segment(Add(leftHand, Mul(rr, -0.04f)), Add(Add(leftHand, Mul(rr, -0.03f)), Mul(uu, 0.045f)), 0.022f, 0.022f, fk), gr, gg, gb, MeshCylinder);
        Vec leftWrist = Add(Add(Mad(leftHand, fk, -0.08f), Mul(uu, -0.06f)), Mul(rr, -0.05f));
        Dynamic(b, Segment(Add(leftHand, Mul(uu, -0.03f)), leftWrist, 0.075f, 0.07f, rr), gr, gg, gb);
        Shiny(Dynamic(b, Segment(leftWrist, Mad(leftWrist, Normalize(Sub(leftWrist, leftHand)), 0.025f), 0.085f, 0.085f, rr), 0.15f, 0.15f, 0.15f, MeshCylinder), 1.5f);
        Dynamic(b, Segment(leftWrist, Add(Add(Mad(leftWrist, fk, -0.28f), Mul(uu, -0.18f)), Mul(rr, -0.24f)), 0.095f, 0.095f, rr), look.Shirt[0], look.Shirt[1], look.Shirt[2], MeshCylinder);
        // 枪口火焰 十字形的火舌加一团火光
        if (s.Flash > 0)
        {
            Vec muzzle = RifleAt(rifle, 0, 0.015f, 0.7f);
            float angle = b.Time * 37;
            Glow(Dynamic(b, Place(muzzle, V(0.1f, 0.1f, 0.1f)), 1.0f, 0.75f, 0.3f, MeshSphere), 3.0f);
            for (int k = 0; k < 2; k++)
            {
                Vec spoke = Normalize(Add(Mul(rr, Cos(angle + k * Pi * 0.5f)), Mul(uu, Sin(angle + k * Pi * 0.5f))));
                Glow(Dynamic(b, Orient(spoke, fk, Cross(spoke, fk), Mad(muzzle, fk, 0.04f), V(0.24f, 0.05f, 0.012f)), 1.0f, 0.7f, 0.25f), 2.5f);
            }
        }
    }

    void HudRect(Bench& b, float x0, float y0, float x1, float y1, float r, float g, float bl, float a);
    void FxQuad(FxVertex* out, Vec a, Vec bv, Vec c, Vec d, float r, float g, float bl, float alpha);

    // 七段数码 x y 是左下角 h 是高 宽按屏幕比例换算
    void HudDigit(Bench& b, float x, float y, float h, int digit, float r, float g, float bl, float a)
    {
        static const uint8_t segments[10] = { 0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f };
        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        float w = h * 0.55f / aspect, tv = h * 0.13f, th = tv / aspect;
        uint8_t m = segments[(digit % 10 + 10) % 10];
        if (m & 1) HudRect(b, x, y + h - tv, x + w, y + h, r, g, bl, a);
        if (m & 2) HudRect(b, x + w - th, y + h * 0.5f, x + w, y + h, r, g, bl, a);
        if (m & 4) HudRect(b, x + w - th, y, x + w, y + h * 0.5f, r, g, bl, a);
        if (m & 8) HudRect(b, x, y, x + w, y + tv, r, g, bl, a);
        if (m & 16) HudRect(b, x, y, x + th, y + h * 0.5f, r, g, bl, a);
        if (m & 32) HudRect(b, x, y + h * 0.5f, x + th, y + h, r, g, bl, a);
        if (m & 64) HudRect(b, x, y + h * 0.5f - tv * 0.5f, x + w, y + h * 0.5f + tv * 0.5f, r, g, bl, a);
    }

    // 画一个非负整数 返回右边界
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

    void DrawFpsHud(Bench& b)
    {
        FpsState& s = *b.Fps;
        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        // 准星 开镜时隐藏
        float cross = 0.85f * (1 - s.Zoom);
        float gap = 0.012f + s.Recoil * 0.02f, len = 0.022f, thick = 0.0025f;
        float hx = thick / aspect, gx = gap / aspect, lx = len / aspect;
        if (cross > 0.02f)
        {
            HudRect(b, -gx - lx, -thick, -gx, thick, 0.9f, 1, 0.9f, cross);
            HudRect(b, gx, -thick, gx + lx, thick, 0.9f, 1, 0.9f, cross);
            HudRect(b, -hx, gap, hx, gap + len, 0.9f, 1, 0.9f, cross);
            HudRect(b, -hx, -gap - len, hx, -gap, 0.9f, 1, 0.9f, cross);
        }
        if (s.HitMarker > 0 || s.KillMarker > 0)
        {
            bool kill = s.KillMarker > 0;
            float m = kill ? 0.045f : 0.03f, alpha = kill ? s.KillMarker * 2 : s.HitMarker * 5;
            HudRect(b, -m / aspect, -thick * 1.4f, m / aspect, thick * 1.4f, 1, kill ? 0.15f : 0.9f, kill ? 0.1f : 0.9f, alpha);
            HudRect(b, -hx * 1.4f, -m, hx * 1.4f, m, 1, kill ? 0.15f : 0.9f, kill ? 0.1f : 0.9f, alpha);
        }
        // 受伤时屏幕四边泛红
        if (s.Damage > 0.02f)
        {
            float a = s.Damage * 0.45f;
            HudRect(b, -1, -1, 1, -0.82f, 0.7f, 0.02f, 0.02f, a);
            HudRect(b, -1, 0.82f, 1, 1, 0.7f, 0.02f, 0.02f, a);
            HudRect(b, -1, -0.82f, -0.86f, 0.82f, 0.7f, 0.02f, 0.02f, a);
            HudRect(b, 0.86f, -0.82f, 1, 0.82f, 0.7f, 0.02f, 0.02f, a);
        }
        // 血量
        float hp = s.PlayerHp / 100.0f;
        HudRect(b, -0.95f, -0.94f, -0.5f, -0.84f, 0, 0, 0, 0.45f);
        HudNumber(b, -0.94f, -0.925f, 0.07f, static_cast<int>(s.PlayerHp + 0.5f), 1, 1, 1, 1, 0.95f);
        HudRect(b, -0.83f, -0.905f, -0.52f, -0.875f, 0.15f, 0.15f, 0.15f, 0.8f);
        HudRect(b, -0.83f, -0.905f, -0.83f + 0.31f * hp, -0.875f, hp > 0.35f ? 0.35f : 0.95f, hp > 0.35f ? 0.9f : 0.25f, hp > 0.35f ? 0.45f : 0.2f, 0.95f);
        // 弹药 当前弹匣和备弹 下面一排子弹
        HudRect(b, 0.55f, -0.94f, 0.95f, -0.8f, 0, 0, 0, 0.45f);
        bool low = s.Ammo <= 8;
        float x = HudNumber(b, 0.57f, -0.92f, 0.09f, s.Ammo, 2, 1, low ? 0.35f : 1, low ? 0.3f : 1, 0.95f);
        HudRect(b, x + 0.008f, -0.92f, x + 0.008f + 0.004f, -0.85f, 0.8f, 0.8f, 0.8f, 0.8f);
        HudNumber(b, x + 0.025f, -0.92f, 0.05f, s.Reserve, 1, 0.75f, 0.75f, 0.75f, 0.85f);
        for (int i = 0; i < 30; i++)
        {
            float bx = 0.57f + i * 0.0122f;
            bool loaded = i < s.Ammo;
            HudRect(b, bx, -0.815f, bx + 0.007f, -0.805f, loaded ? 1.0f : 0.3f, loaded ? 0.85f : 0.3f, loaded ? 0.4f : 0.3f, 0.9f);
        }
        if (s.Reload > 0)
        {
            float t = Clamp(1 - s.Reload / 2.2f, 0, 1);
            HudRect(b, -0.1f, -0.2f, 0.1f, -0.185f, 0, 0, 0, 0.5f);
            HudRect(b, -0.1f, -0.2f, -0.1f + 0.2f * t, -0.185f, 1, 1, 1, 0.85f);
        }
        // 比分和时间
        HudRect(b, -0.16f, 0.86f, -0.02f, 0.96f, 0.75f, 0.12f, 0.08f, 0.75f);
        HudRect(b, 0.02f, 0.86f, 0.16f, 0.96f, 0.12f, 0.32f, 0.8f, 0.75f);
        HudNumber(b, -0.13f, 0.875f, 0.065f, s.Score[0], 2, 1, 1, 1, 1);
        HudNumber(b, 0.05f, 0.875f, 0.065f, s.Score[1], 2, 1, 1, 1, 1);
        int remain = 600 - static_cast<int>(b.Time);
        if (remain < 0) remain = 0;
        float tx = HudNumber(b, -0.045f, 0.79f, 0.045f, remain / 60, 1, 0.95f, 0.95f, 0.95f, 0.9f);
        HudRect(b, tx + 0.004f, 0.8f, tx + 0.008f, 0.807f, 0.95f, 0.95f, 0.95f, 0.9f);
        HudRect(b, tx + 0.004f, 0.818f, tx + 0.008f, 0.825f, 0.95f, 0.95f, 0.95f, 0.9f);
        HudNumber(b, tx + 0.014f, 0.79f, 0.045f, remain % 60, 2, 0.95f, 0.95f, 0.95f, 0.9f);
        // 击杀信息 右上角 击杀方颜色 枪 被击杀方颜色 爆头多一个标记
        for (int i = 0; i < s.KillCount; i++)
        {
            const KillEntry& k = s.Kills[i];
            float alpha = Clamp(5 - k.Age, 0, 1);
            if (alpha <= 0) continue;
            float y = 0.9f - i * 0.055f;
            int killerTeam = k.KillerTeam, victimTeam = k.VictimTeam;
            HudRect(b, 0.55f, y - 0.02f, 0.97f, y + 0.025f, 0, 0, 0, 0.4f * alpha);
            HudRect(b, 0.56f, y - 0.01f, 0.7f, y + 0.015f, killerTeam ? 0.3f : 1.0f, killerTeam ? 0.55f : 0.3f, killerTeam ? 1.0f : 0.25f, 0.9f * alpha);
            HudRect(b, 0.72f, y - 0.002f, 0.78f, y + 0.01f, 0.9f, 0.9f, 0.9f, alpha);
            HudRect(b, 0.725f, y - 0.012f, 0.735f, y + 0.0f, 0.9f, 0.9f, 0.9f, alpha);
            if (k.Head) HudRect(b, 0.79f, y - 0.008f, 0.8f, y + 0.012f, 1, 0.85f, 0.2f, alpha);
            HudRect(b, 0.82f, y - 0.01f, 0.96f, y + 0.015f, victimTeam ? 0.3f : 1.0f, victimTeam ? 0.55f : 0.3f, victimTeam ? 1.0f : 0.25f, 0.9f * alpha);
        }
        // 小地图 左上角 活着的人 手雷 玩家
        float mx = -0.97f, my = 0.58f, ms = 0.38f;
        float mw = ms / aspect;
        HudRect(b, mx, my, mx + mw, my + ms, 0.05f, 0.07f, 0.08f, 0.6f);
        HudRect(b, mx + mw * 0.36f, my + ms * 0.36f, mx + mw * 0.64f, my + ms * 0.64f, 0.2f, 0.22f, 0.24f, 0.6f);
        for (int i = 0; i < BotCount; i++)
        {
            const Actor& a = s.Bots[i];
            if (a.Dead > 0) continue;
            if (a.Team == 0 && !a.Visible) continue;
            float px = mx + (a.P.X / (ArenaHalf * 2) + 0.5f) * mw, py = my + (a.P.Z / (ArenaHalf * 2) + 0.5f) * ms;
            float d = 0.007f;
            HudRect(b, px - d / aspect, py - d, px + d / aspect, py + d, a.Team ? 0.3f : 1.0f, a.Team ? 0.55f : 0.25f, a.Team ? 1.0f : 0.2f, 0.95f);
        }
        for (int k = 0; k < MaxGrenades; k++)
        {
            const Grenade& g = s.Grenades[k];
            if (!g.Active) continue;
            float px = mx + (g.P.X / (ArenaHalf * 2) + 0.5f) * mw, py = my + (g.P.Z / (ArenaHalf * 2) + 0.5f) * ms;
            HudRect(b, px - 0.005f / aspect, py - 0.005f, px + 0.005f / aspect, py + 0.005f, 1, 0.85f, 0.2f, 0.95f);
        }
        float px = mx + (s.Eye.X / (ArenaHalf * 2) + 0.5f) * mw, py = my + (s.Eye.Z / (ArenaHalf * 2) + 0.5f) * ms;
        HudRect(b, px - 0.009f / aspect, py - 0.009f, px + 0.009f / aspect, py + 0.009f, 1, 1, 1, 1);
        float hx2 = px + s.Forward.X * 0.03f / aspect, hy2 = py + s.Forward.Z * 0.03f;
        HudRect(b, hx2 - 0.004f / aspect, hy2 - 0.004f, hx2 + 0.004f / aspect, hy2 + 0.004f, 1, 1, 1, 0.9f);
    }

    // ================================================================ 粒子 光源 界面
    // 烟和火星受风和湍流推动 碎块和火花落地反弹 撞到掩体会弹开
    void UpdateParticles(Bench& b, int32_t first, int32_t end)
    {
        float dt = b.Dt, t = b.Time;
        const FpsState* fps = b.Fps;
        for (int32_t i = first; i < end; i++)
        {
            Particle& p = b.Particles[i];
            if (p.Life <= 0) continue;
            p.Life -= dt;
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
            if (p.Kind == ParticleSmoke) p.Size += dt * 0.9f;
            if ((p.Kind != ParticleSpark && p.Kind != ParticleDebris) || p.Gravity <= 0) continue;
            float floor = p.Kind == ParticleDebris ? p.Size * 0.5f : 0.02f;
            if (p.Y < floor) { p.Y = floor; p.Vy = -p.Vy * 0.35f; p.Vx *= 0.6f; p.Vz *= 0.6f; }
            if (!fps) continue;
            int cx = static_cast<int>((p.X + 64) / GridCell), cz = static_cast<int>((p.Z + 64) / GridCell);
            if (cx < 0 || cz < 0 || cx >= GridSize || cz >= GridSize) continue;
            int cell = cz * GridSize + cx;
            for (int k = 0; k < fps->GridCount[cell]; k++)
            {
                const Box& box = fps->Covers[fps->GridItems[fps->GridStart[cell] + k]];
                if (p.X <= box.Min.X || p.X >= box.Max.X || p.Y <= box.Min.Y || p.Y >= box.Max.Y || p.Z <= box.Min.Z || p.Z >= box.Max.Z) continue;
                // 从穿透最浅的那一面推出去 法向速度反弹
                float depth[6] = { p.X - box.Min.X, box.Max.X - p.X, p.Y - box.Min.Y, box.Max.Y - p.Y, p.Z - box.Min.Z, box.Max.Z - p.Z };
                int pick = 0;
                for (int f = 1; f < 6; f++) if (depth[f] < depth[pick]) pick = f;
                if (pick == 0) { p.X = box.Min.X - 0.01f; p.Vx = -Abs(p.Vx) * 0.4f; }
                else if (pick == 1) { p.X = box.Max.X + 0.01f; p.Vx = Abs(p.Vx) * 0.4f; }
                else if (pick == 2) { p.Y = box.Min.Y - 0.01f; p.Vy = -Abs(p.Vy) * 0.4f; }
                else if (pick == 3) { p.Y = box.Max.Y + 0.01f; p.Vy = Abs(p.Vy) * 0.35f; p.Vx *= 0.6f; p.Vz *= 0.6f; }
                else if (pick == 4) { p.Z = box.Min.Z - 0.01f; p.Vz = -Abs(p.Vz) * 0.4f; }
                else { p.Z = box.Max.Z + 0.01f; p.Vz = Abs(p.Vz) * 0.4f; }
                break;
            }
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

    // 粒子展开成面向镜头的四边形 火花和曳光沿速度拉长 叠加混合
    // 烟和碎块用半透明混合 先按到镜头的距离分成 64 档 从远到近画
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
            if (Dot(toCamera, b.CameraForward) > 0) continue;
            if (p.Kind == ParticleSmoke || p.Kind == ParticleDebris)
            {
                float distance = Length(toCamera);
                b.SortIndex[alphaCount] = i;
                b.SortKey[alphaCount] = static_cast<uint8_t>(63 - Min(63.0f, distance * 0.5f));
                alphaCount++;
                continue;
            }
            if (additive + 6 > half) continue;
            float fade = Clamp(p.Life / p.MaxLife, 0, 1);
            float brightness = p.Kind == ParticleRain ? 0.35f : fade * 2.2f;
            if (p.Kind == ParticleEmber) brightness = Min(1.0f, fade * 3) * (1.2f + Sin(p.X * 13 + p.Life * 25) * 0.6f);
            if (p.Kind == ParticleSpark || p.Kind == ParticleRain || p.Kind == ParticleTracer)
            {
                Vec vel = V(p.Vx, p.Vy, p.Vz);
                float speed = Length(vel);
                Vec axis = speed > 1e-3f ? Mul(vel, 1.0f / speed) : V(0, 1, 0);
                float length = Max(p.Size * 3, speed * p.Stretch);
                Vec side = Mul(Normalize(Cross(axis, Normalize(toCamera))), p.Size);
                Vec tail = Mad(pos, axis, -length);
                FxQuad(add + additive, Sub(tail, side), Add(tail, side), Add(pos, side), Sub(pos, side), p.R * brightness, p.G * brightness, p.B * brightness, 1);
            }
            else
            {
                Vec r = Mul(b.CameraRight, p.Size), u = Mul(b.CameraUp, p.Size);
                FxQuad(add + additive, Sub(Sub(pos, r), u), Sub(Add(pos, r), u), Add(Add(pos, r), u), Add(Sub(pos, r), u), p.R * brightness, p.G * brightness, p.B * brightness, 1);
            }
            additive += 6;
        }
        // 计数排序 key 大的在远处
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
            float opacity = p.Kind == ParticleDebris ? 1.0f : fade * 0.55f;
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

    // 从当帧的光源里挑离镜头最近的八个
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

    // 开始时生成一块材质数据上传一次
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

    // ---------------------------------------------------------------- 程序材质
    // 十一种材质 每种 256x256 带完整多级纹理 平均亮度约 0.6 和物体颜色相乘
    const int32_t MaterialSize = 256;
    const int32_t MaterialMips = 9;

    float Hash2(int32_t x, int32_t y, uint32_t seed)
    {
        uint32_t h = static_cast<uint32_t>(x) * 374761393u + static_cast<uint32_t>(y) * 668265263u + seed * 2246822519u;
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return static_cast<float>(h & 0xffff) / 65535.0f;
    }

    // 可平铺的值噪声 period 个格子正好铺满一张图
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

    uint32_t MaterialTexel(int32_t material, int32_t x, int32_t y)
    {
        float n = Fbm(x, y, 8, 11 + material * 7);
        switch (material)
        {
        case MaterialConcrete:
        {
            float c = 0.5f + (n - 0.5f) * 0.55f + (Hash2(x, y, 3) - 0.5f) * 0.08f;
            if (Hash2(x, y, 9) > 0.992f) c *= 0.6f;
            return Pack(c, c * 1.01f, c * 1.04f);
        }
        case MaterialBrick:
        {
            int32_t row = y / 32, offset = (row & 1) * 32;
            int32_t bx = (x + offset) % 64, by = y % 32;
            bool mortar = bx < 3 || by < 3;
            float tint = Hash2((x + offset) / 64, row, 21);
            float c = mortar ? 0.78f + (n - 0.5f) * 0.2f : 0.5f + tint * 0.18f + (n - 0.5f) * 0.3f;
            return mortar ? Pack(c, c, c * 0.97f) : Pack(c * 1.18f, c * 0.86f, c * 0.74f);
        }
        case MaterialGrass:
        {
            float blade = Hash2(x, y / 3, 31);
            float c = 0.45f + (n - 0.5f) * 0.5f + (blade - 0.5f) * 0.18f;
            float dry = Fbm(x, y, 4, 77);
            return Pack(c * (0.9f + dry * 0.3f), c * 1.12f, c * 0.75f);
        }
        case MaterialWood:
        {
            int32_t plank = x / 43;
            bool seam = x % 43 < 2;
            float grain = Sin(y * 0.09f + n * 7 + plank * 3.1f) * 0.5f + 0.5f;
            float c = seam ? 0.25f : 0.48f + grain * 0.14f + (Hash2(plank, 0, 41) - 0.5f) * 0.12f + (n - 0.5f) * 0.12f;
            return Pack(c * 1.2f, c * 0.95f, c * 0.7f);
        }
        case MaterialMetal:
        {
            float brushed = ValueNoise(x * 0.02f, y * 0.9f, 5, 51) * 0.5f + ValueNoise(x * 0.05f, y * 2.0f, 12, 53) * 0.5f;
            int32_t px = x % 128, py = y % 128;
            bool seam = px < 2 || py < 2;
            int32_t rx = px - 8, ry = py - 8;
            bool rivet = (rx * rx + ry * ry < 9) || ((px - 120) * (px - 120) + ry * ry < 9);
            float c = seam ? 0.3f : rivet ? 0.82f : 0.52f + (brushed - 0.5f) * 0.18f + (n - 0.5f) * 0.12f;
            return Pack(c, c * 1.01f, c * 1.03f);
        }
        case MaterialAsphalt:
        {
            // 细碎石子 偶尔一道裂缝 修补过的地方颜色深一点
            float grit = Hash2(x, y, 81);
            float crack = Abs(ValueNoise(x * 0.03f, y * 0.03f, 8, 83) - 0.5f);
            float patch = Fbm(x, y, 3, 85);
            float c = 0.42f + (n - 0.5f) * 0.25f + (grit > 0.88f ? 0.16f : grit < 0.1f ? -0.08f : 0) - (patch > 0.62f ? 0.07f : 0);
            if (crack < 0.012f) c *= 0.55f;
            return Pack(c, c, c * 1.02f);
        }
        case MaterialDirt:
        {
            float pebble = Hash2(x / 3, y / 3, 91);
            float wet = Fbm(x, y, 4, 93);
            float c = 0.5f + (n - 0.5f) * 0.45f + (pebble > 0.93f ? 0.18f : 0) - (wet > 0.6f ? 0.08f : 0);
            return Pack(c * 1.12f, c * 0.98f, c * 0.8f);
        }
        case MaterialFabric:
        {
            // 编织纹 横竖两向的线交替压在上面
            bool warp = ((x / 3) + (y / 3)) % 2 == 0;
            float thread = warp ? Sin(x * 2.1f) * 0.5f + 0.5f : Sin(y * 2.1f) * 0.5f + 0.5f;
            float c = 0.5f + thread * 0.12f + (n - 0.5f) * 0.35f;
            return Pack(c * 1.05f, c, c * 0.88f);
        }
        case MaterialRust:
        {
            // 灰色铁皮上一片片锈斑 带竖向波纹
            float rust = Fbm(x, y, 5, 101);
            float wave = Sin(x * (2 * Pi / 32)) * 0.5f + 0.5f;
            float c = 0.5f + (wave - 0.5f) * 0.16f + (n - 0.5f) * 0.2f;
            if (rust > 0.55f)
            {
                float k = Clamp((rust - 0.55f) * 5, 0, 1);
                return Pack(Lerp(c, 0.62f, k), Lerp(c, 0.36f, k), Lerp(c, 0.2f, k));
            }
            return Pack(c, c * 1.02f, c * 1.05f);
        }
        case MaterialTiles:
        {
            int32_t tx = x / 64, ty = y / 64;
            bool grout = x % 64 < 3 || y % 64 < 3;
            float tint = Hash2(tx, ty, 111);
            float stain = Fbm(x, y, 4, 113);
            float c = grout ? 0.35f : 0.6f + (tint - 0.5f) * 0.12f + (n - 0.5f) * 0.18f - (stain > 0.6f ? 0.1f : 0);
            return Pack(c, c * 0.98f, c * 0.95f);
        }
        default:
        {
            int32_t row = y / 24;
            float wave = Sin((x + (row & 1) * 16) * (2 * Pi / 32)) * 0.5f + 0.5f;
            float edge = static_cast<float>(y % 24) / 24.0f;
            bool gap = edge > 0.88f - wave * 0.1f;
            float c = gap ? 0.22f : 0.45f + edge * 0.2f + (n - 0.5f) * 0.25f + (Hash2(x / 16, row, 61) - 0.5f) * 0.1f;
            return Pack(c * 1.05f, c * 0.9f, c * 0.85f);
        }
        }
    }

    // 每一层逐级用 2x2 平均生成下一级
    bool CreateMaterials(Bench& bench)
    {
        int32_t perSlice = 0;
        for (int32_t m = 0; m < MaterialMips; m++) perSlice += (MaterialSize >> m) * (MaterialSize >> m);
        uint32_t* texels = AllocateArray<uint32_t>(perSlice * MaterialCount);
        if (!texels) return false;
        D3D11_SUBRESOURCE_DATA data[MaterialCount * MaterialMips] = {};
        for (int32_t slice = 0; slice < MaterialCount; slice++)
        {
            uint32_t* level = texels + slice * perSlice;
            for (int32_t y = 0; y < MaterialSize; y++)
                for (int32_t x = 0; x < MaterialSize; x++) level[y * MaterialSize + x] = MaterialTexel(slice, x, y);
            int32_t size = MaterialSize;
            for (int32_t m = 0; m < MaterialMips; m++)
            {
                D3D11_SUBRESOURCE_DATA& entry = data[slice * MaterialMips + m];
                entry.pSysMem = level;
                entry.SysMemPitch = static_cast<UINT>(size * 4);
                if (m + 1 == MaterialMips) break;
                uint32_t* next = level + size * size;
                int32_t half = size / 2;
                for (int32_t y = 0; y < half; y++)
                    for (int32_t x = 0; x < half; x++)
                    {
                        uint32_t sum[4] = {};
                        uint32_t taps[4] = { level[(y * 2) * size + x * 2], level[(y * 2) * size + x * 2 + 1], level[(y * 2 + 1) * size + x * 2], level[(y * 2 + 1) * size + x * 2 + 1] };
                        for (int t = 0; t < 4; t++) for (int c = 0; c < 4; c++) sum[c] += (taps[t] >> (c * 8)) & 255;
                        next[y * half + x] = (sum[0] / 4) | ((sum[1] / 4) << 8) | ((sum[2] / 4) << 16) | ((sum[3] / 4) << 24);
                    }
                level = next;
                size = half;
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
        HRESULT hr = bench.Device->CreateTexture2D(&desc, data, &bench.MaterialArray);
        if (SUCCEEDED(hr)) hr = bench.Device->CreateShaderResourceView(bench.MaterialArray, nullptr, &bench.MaterialArrayView);
        Release(texels);
        return SUCCEEDED(hr);
    }

    // ---------------------------------------------------------------- 引擎后台线程
    // 真实游戏除了主线程和任务线程 还有定时唤醒的音频混音线程和流式加载线程 调度好坏会影响它们
    // 音频每 10 毫秒混一次 24 个声部 480 个采样
    DWORD WINAPI AudioMain(LPVOID parameter)
    {
        Bench& bench = *static_cast<Bench*>(parameter);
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

    // 资源流式加载 定时把一块压缩数据解成 256 KB
    DWORD WINAPI StreamMain(LPVOID parameter)
    {
        Bench& bench = *static_cast<Bench*>(parameter);
        const int32_t packedSize = 64 * 1024, unpackedSize = 256 * 1024;
        uint8_t* packed = AllocateArray<uint8_t>(packedSize);
        uint8_t* unpacked = AllocateArray<uint8_t>(unpackedSize);
        uint32_t state = 12345, checksum = 0;
        DWORD interval = 40;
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

    bool StartEngineThreads(Bench& bench)
    {
        bench.AudioThread = CreateThread(nullptr, 64 * 1024, AudioMain, &bench, 0, nullptr);
        bench.StreamThread = CreateThread(nullptr, 64 * 1024, StreamMain, &bench, 0, nullptr);
        if (bench.AudioThread) SetThreadPriority(bench.AudioThread, THREAD_PRIORITY_ABOVE_NORMAL);
        if (bench.StreamThread) SetThreadPriority(bench.StreamThread, THREAD_PRIORITY_BELOW_NORMAL);
        return bench.AudioThread && bench.StreamThread;
    }

    void StopEngineThreads(Bench& bench)
    {
        __atomic_store_n(&bench.EngineStop, 1, __ATOMIC_RELEASE);
        HANDLE threads[2] = { bench.AudioThread, bench.StreamThread };
        for (int i = 0; i < 2; i++)
            if (threads[i]) { WaitForSingleObject(threads[i], 5000); CloseHandle(threads[i]); }
        bench.AudioThread = nullptr;
        bench.StreamThread = nullptr;
    }

    // ---------------------------------------------------------------- 输入延迟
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

    LRESULT CALLBACK WindowProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam)
    {
        Bench* bench = current;
        if (bench)
        {
            if (message == WM_KEYDOWN && wparam == VK_F24)
            {
                if (__atomic_load_n(&bench->PendingPosted, __ATOMIC_ACQUIRE) != 0 && __atomic_load_n(&bench->PendingReceived, __ATOMIC_ACQUIRE) == 0)
                    __atomic_store_n(&bench->PendingReceived, Qpc(), __ATOMIC_RELEASE);
                return 0;
            }
            if (message == WM_CLOSE) { __atomic_store_n(&bench->Closed, 1, __ATOMIC_RELEASE); return 0; }
            // 半秒内连按两次 Esc 退出测试 单按一次不算 防止误触
            if (message == WM_KEYDOWN && wparam == VK_ESCAPE && (lparam & (1 << 30)) == 0)
            {
                int64_t now = Qpc();
                if (bench->LastEscape != 0 && (now - bench->LastEscape) * 2 < bench->Outcome->Frequency) __atomic_store_n(&bench->Closed, 1, __ATOMIC_RELEASE);
                bench->LastEscape = now;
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

    // ---------------------------------------------------------------- 窗口与设备
    // 后台进程切前台会被系统的前台锁拦下 比如上一段台架窗口刚关 焦点落在桌面
    // 直接切不成就临时挂到当前前台线程的输入队列上再切 切完立刻解除挂接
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
        HMODULE module = nullptr;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, reinterpret_cast<LPCWSTR>(&WindowProc), &module);
        bench.Instance = module;
        WNDCLASSEXW windowClass = {};
        windowClass.cbSize = sizeof(windowClass);
        windowClass.lpfnWndProc = WindowProc;
        windowClass.hInstance = module;
        windowClass.lpszClassName = L"PaviseBench";
        if (!bench.Calls.RegisterClassExW(&windowClass)) return false;
        bench.ClassRegistered = true;
        bool hidden = (bench.Config.Flags & FlagHidden) != 0;
        int width = bench.Config.Width, height = bench.Config.Height;
        if (!hidden && (width <= 0 || height <= 0))
        {
            width = bench.Calls.GetSystemMetrics(SM_CXSCREEN);
            height = bench.Calls.GetSystemMetrics(SM_CYSCREEN);
        }
        if (width <= 0 || height <= 0) { width = 1280; height = 720; }
        bench.Width = width;
        bench.Height = height;
        bench.Outcome->Width = width;
        bench.Outcome->Height = height;
        bench.Window = bench.Calls.CreateWindowExW(hidden ? WS_EX_TOOLWINDOW : (WS_EX_APPWINDOW | WS_EX_TOPMOST), L"PaviseBench", L"Pavise Bench", WS_POPUP,
            hidden ? -32000 : 0, hidden ? -32000 : 0, width, height, nullptr, nullptr, module, nullptr);
        if (!bench.Window) return false;
        if (!hidden)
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

    // 立方体 圆柱 圆锥 球 都是中心在原点 尺寸为 1 的网格 放进同一个顶点缓冲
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
            // 正面朝外 按顺时针 和背面剔除一致
            if (Dot(Cross(Sub(c[1], c[0]), Sub(c[2], c[0])), n) > 0) { Vec t = c[1]; c[1] = c[3]; c[3] = t; }
            at = PushTriangle(out, at, c[0], c[1], c[2], n);
            at = PushTriangle(out, at, c[0], c[2], c[3], n);
        }
        bench.Meshes[MeshCube].Count = static_cast<UINT>(at);
        const int sides = 24;
        // 圆柱 侧面和上下底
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
        // HDR 场景目标 带完整多级纹理 用来做泛光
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
        if (SUCCEEDED(hr)) hr = device->CreateRenderTargetView(bench.SceneTexture, nullptr, &bench.SceneTarget);
        if (SUCCEEDED(hr)) hr = device->CreateShaderResourceView(bench.SceneTexture, nullptr, &bench.SceneView);
        if (FAILED(hr)) { Fail(bench, StatusDevice, 7, hr); return false; }
        D3D11_TEXTURE2D_DESC depth = {};
        depth.Width = scene.Width;
        depth.Height = scene.Height;
        depth.MipLevels = 1;
        depth.ArraySize = 1;
        depth.Format = DXGI_FORMAT_D32_FLOAT;
        depth.SampleDesc.Count = 1;
        depth.BindFlags = D3D11_BIND_DEPTH_STENCIL;
        hr = device->CreateTexture2D(&depth, nullptr, &bench.Depth);
        if (SUCCEEDED(hr)) hr = device->CreateDepthStencilView(bench.Depth, nullptr, &bench.DepthView);
        if (FAILED(hr)) { Fail(bench, StatusDevice, 8, hr); return false; }

        ID3DBlob* sceneVs = nullptr; ID3DBlob* scenePs = nullptr; ID3DBlob* fxWorld = nullptr; ID3DBlob* fxScreen = nullptr;
        ID3DBlob* fxPs = nullptr; ID3DBlob* postVs = nullptr; ID3DBlob* postPs = nullptr;
        bool compiled = CompileShader(bench, SceneShader, sizeof(SceneShader) - 1, "VS", "vs_5_0", &sceneVs)
            && CompileShader(bench, SceneShader, sizeof(SceneShader) - 1, "PS", "ps_5_0", &scenePs)
            && CompileShader(bench, FxShader, sizeof(FxShader) - 1, "VSWorld", "vs_5_0", &fxWorld)
            && CompileShader(bench, FxShader, sizeof(FxShader) - 1, "VSScreen", "vs_5_0", &fxScreen)
            && CompileShader(bench, FxShader, sizeof(FxShader) - 1, "PSFx", "ps_5_0", &fxPs)
            && CompileShader(bench, PostShader, sizeof(PostShader) - 1, "VSPost", "vs_5_0", &postVs)
            && CompileShader(bench, PostShader, sizeof(PostShader) - 1, "PSPost", "ps_5_0", &postPs);
        hr = compiled ? S_OK : E_FAIL;
        if (SUCCEEDED(hr)) hr = device->CreateVertexShader(sceneVs->GetBufferPointer(), sceneVs->GetBufferSize(), nullptr, &bench.SceneVs);
        if (SUCCEEDED(hr)) hr = device->CreatePixelShader(scenePs->GetBufferPointer(), scenePs->GetBufferSize(), nullptr, &bench.ScenePs);
        if (SUCCEEDED(hr)) hr = device->CreateVertexShader(fxWorld->GetBufferPointer(), fxWorld->GetBufferSize(), nullptr, &bench.FxWorldVs);
        if (SUCCEEDED(hr)) hr = device->CreateVertexShader(fxScreen->GetBufferPointer(), fxScreen->GetBufferSize(), nullptr, &bench.FxScreenVs);
        if (SUCCEEDED(hr)) hr = device->CreatePixelShader(fxPs->GetBufferPointer(), fxPs->GetBufferSize(), nullptr, &bench.FxPs);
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
        SafeRelease(sceneVs); SafeRelease(scenePs); SafeRelease(fxWorld); SafeRelease(fxScreen); SafeRelease(fxPs); SafeRelease(postVs); SafeRelease(postPs);
        if (FAILED(hr)) { if (compiled) Fail(bench, StatusShader, 1, hr); return false; }

        // 网格和地形
        Vertex* meshes = AllocateArray<Vertex>(8192);
        if (!meshes) { Fail(bench, StatusMemory, 3, E_OUTOFMEMORY); return false; }
        int32_t meshCount = BuildMeshes(bench, meshes);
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
        sampler.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
        sampler.AddressU = sampler.AddressV = sampler.AddressW = D3D11_TEXTURE_ADDRESS_WRAP;
        sampler.MaxLOD = D3D11_FLOAT32_MAX;
        sampler.MaxAnisotropy = 1;
        sampler.ComparisonFunc = D3D11_COMPARISON_NEVER;
        if (SUCCEEDED(hr)) hr = device->CreateSamplerState(&sampler, &bench.WrapSampler);
        sampler.AddressU = sampler.AddressV = sampler.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        if (SUCCEEDED(hr)) hr = device->CreateSamplerState(&sampler, &bench.ClampSampler);
        // 阴影 比较采样 边界外按不在阴影里算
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
        if (SUCCEEDED(hr)) hr = device->CreateRasterizerState(&raster, &bench.SolidRaster);
        raster.CullMode = D3D11_CULL_NONE;
        if (SUCCEEDED(hr)) hr = device->CreateRasterizerState(&raster, &bench.FxRaster);
        // 阴影画背面并加斜率偏移 减少自阴影条纹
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
        return true;
    }

    // ---------------------------------------------------------------- 每帧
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

    // 逐个物体更新常量并提交一次绘制 阴影阶段跳过自发光的物体
    int32_t DrawList(Bench& b, const DrawItem* items, int32_t count, int32_t first, const float planes[6][4], bool shadowPass)
    {
        ID3D11DeviceContext* context = b.Context;
        int32_t drawn = 0;
        for (int32_t i = first; i < count; i++)
        {
            const DrawItem& item = items[i];
            if (shadowPass && item.Params[0] > 0.3f) continue;
            if (!Visible(planes, item)) continue;
            D3D11_MAPPED_SUBRESOURCE map = {};
            if (FAILED(context->Map(b.ObjectBuffer, 0, D3D11_MAP_WRITE_DISCARD, 0, &map))) continue;
            ObjectConstants* object = static_cast<ObjectConstants*>(map.pData);
            object->World = item.World;
            for (int k = 0; k < 4; k++) { object->Color[k] = item.Color[k]; object->Params[k] = item.Params[k]; }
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

    // 太阳方向的正交投影 覆盖 center 周围 half 范围 原点按阴影图的像素对齐 镜头移动时阴影边缘不闪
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

    // 逻辑线程 更新游戏 组装这一帧要画的东西 写进 packet 不碰显卡
    // ---------------------------------------------------------------- 世界模拟
    int32_t SimCell(float v)
    {
        int32_t c = static_cast<int32_t>(v);
        return c < 0 ? 0 : c >= SimGrid ? SimGrid - 1 : c;
    }

    // 主线程 重建空间网格 再跑几遍分支很多的玩法脚本 状态机 计分 仇恨 冷却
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

    // 任务线程 群体 AI 看周围 3x3 格的邻居 分离 对齐 聚拢 再积分 写到另一份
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

    // 任务线程 每个角色 64 根骨骼 局部姿势沿父子链乘到模型空间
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

    void BuildFrame(Bench& b, bool react, FramePacket& p)
    {
        b.Dynamics = p.Dynamics;
        b.FxVertices = p.FxVertices;
        b.HudVertices = p.HudVertices;
        b.DynamicCount = 0;
        b.HudCount = 0;
        b.FrameLightCount = 0;
        if (react) b.Fps->ForcedShot = 1;
        UpdateFps(b);
        SimulateWorld(b);
        ParallelFor(b, b.ParticleCapacity, UpdateParticles);

        float aspect = static_cast<float>(b.Width) / static_cast<float>(b.Height);
        b.ViewProjection = Multiply(LookAt(b.Eye, b.Target), Perspective(b.Fov, aspect, 0.05f, 400.0f));
        Vec viewForward = Normalize(Sub(b.Target, b.Eye));
        b.CameraRight = Normalize(Cross(V(0, 1, 0), viewForward));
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

        p.Frame = frame;
        p.DynamicCount = b.DynamicCount;
        p.ViewModelStart = viewModelStart;
        p.FxAdditive = b.FxAdditive;
        p.FxAlpha = b.FxAlpha;
        p.HudCount = b.HudCount;
        p.ShadowViewProjection[0] = b.ShadowViewProjection[0];
        p.ShadowViewProjection[1] = b.ShadowViewProjection[1];
        memcpy(p.Planes, b.Planes, sizeof(p.Planes));
        for (int k = 0; k < 3; k++) p.Clear[k] = b.FogColor[k];
    }

    // 渲染线程 只读 packet 和建好之后不再变的资源 返回绘制调用次数
    int32_t DrawFrame(Bench& b, const FramePacket& p)
    {
        ID3D11DeviceContext* context = b.Context;
        D3D11_MAPPED_SUBRESOURCE map = {};
        if (SUCCEEDED(context->Map(b.FrameBuffer, 0, D3D11_MAP_WRITE_DISCARD, 0, &map)))
        {
            memcpy(map.pData, &p.Frame, sizeof(p.Frame));
            context->Unmap(b.FrameBuffer, 0);
        }
        ID3D11ShaderResourceView* none[3] = { nullptr, nullptr, nullptr };
        context->PSSetShaderResources(0, 3, none);
        int32_t drawn = 0;
        float factor[4] = { 0, 0, 0, 0 };

        // 阴影 每级一个视口 从太阳方向只写深度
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
            drawn += DrawList(b, b.Statics, b.StaticCount, 0, shadowPlanes, true);
            drawn += DrawList(b, p.Dynamics, p.ViewModelStart, 0, shadowPlanes, true);
        }

        // 场景 不透明物体 天空 粒子 最后是手里的枪
        float clear[4] = { p.Clear[0], p.Clear[1], p.Clear[2], 1 };
        context->OMSetRenderTargets(1, &b.SceneTarget, b.DepthView);
        context->ClearRenderTargetView(b.SceneTarget, clear);
        context->ClearDepthStencilView(b.DepthView, D3D11_CLEAR_DEPTH, 1.0f, 0);
        D3D11_VIEWPORT viewport = { 0, 0, static_cast<float>(b.Width), static_cast<float>(b.Height), 0, 1 };
        context->RSSetViewports(1, &viewport);
        context->RSSetState(b.SolidRaster);
        context->OMSetDepthStencilState(b.DepthWrite, 0);
        BindSceneState(b, b.FrameBuffer);
        context->PSSetShader(b.ScenePs, nullptr, 0);
        ID3D11ShaderResourceView* views[3] = { b.MaterialView, b.MaterialArrayView, b.ShadowView };
        context->PSSetShaderResources(0, 3, views);
        ID3D11SamplerState* samplers[3] = { b.WrapSampler, b.ClampSampler, b.ShadowSampler };
        context->PSSetSamplers(0, 3, samplers);
        drawn += DrawList(b, b.Statics, b.StaticCount, 0, p.Planes, false);
        drawn += DrawList(b, p.Dynamics, p.ViewModelStart, 0, p.Planes, false);

        context->OMSetDepthStencilState(b.DepthSky, 0);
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
        context->PSSetShader(b.FxPs, nullptr, 0);
        context->RSSetState(b.FxRaster);
        context->OMSetDepthStencilState(b.DepthRead, 0);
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
            // 手里的枪单独清深度再画 不会插进墙里
            context->ClearDepthStencilView(b.DepthView, D3D11_CLEAR_DEPTH, 1.0f, 0);
            context->OMSetBlendState(nullptr, nullptr, 0xffffffff);
            context->OMSetDepthStencilState(b.DepthWrite, 0);
            context->RSSetState(b.SolidRaster);
            BindSceneState(b, b.FrameBuffer);
            context->PSSetShader(b.ScenePs, nullptr, 0);
            drawn += DrawList(b, p.Dynamics, p.DynamicCount, p.ViewModelStart, p.Planes, false);
        }

        // 泛光 抗锯齿 色调映射
        context->OMSetRenderTargets(1, &b.BackTarget, nullptr);
        context->PSSetShaderResources(0, 3, none);
        context->GenerateMips(b.SceneView);
        context->OMSetBlendState(nullptr, nullptr, 0xffffffff);
        context->OMSetDepthStencilState(b.DepthOff, 0);
        context->IASetInputLayout(nullptr);
        context->VSSetShader(b.PostVs, nullptr, 0);
        context->PSSetShader(b.PostPs, nullptr, 0);
        context->PSSetShaderResources(0, 1, &b.SceneView);
        context->Draw(3, 0);
        drawn++;

        // 界面
        if (p.HudCount > 0)
        {
            UploadVertices(context, b.HudBuffer, p.HudVertices, p.HudCount, nullptr, 0, 0);
            context->IASetInputLayout(b.FxLayout);
            context->IASetVertexBuffers(0, 1, &b.HudBuffer, &fxStride, &offset);
            context->VSSetShader(b.FxScreenVs, nullptr, 0);
            context->PSSetShader(b.FxPs, nullptr, 0);
            context->OMSetBlendState(b.AlphaBlend, factor, 0xffffffff);
            context->Draw(static_cast<UINT>(p.HudCount), 0);
            drawn++;
        }
        context->PSSetShaderResources(0, 3, none);
        return drawn;
    }

    // 渲染线程 等逻辑线程交来一帧 画完呈现 记录这一帧的时间 再通知逻辑线程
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
                    // 逻辑线程组装这一帧的时间 加上渲染线程提交它的时间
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
            bench.Calls.TranslateMessage(&message);
            bench.Calls.DispatchMessageW(&message);
        }
    }

    // 逻辑线程的主循环 处理窗口消息 更新游戏 把组装好的一帧交给渲染线程
    int32_t GameLoop(Bench& bench)
    {
        int64_t frequency = bench.Outcome->Frequency;
        bool hidden = (bench.Config.Flags & FlagHidden) != 0;
        bool measureInput = (bench.Config.Flags & (FlagInjectInput | FlagPostInput)) != 0;
        int64_t begin = Qpc();
        int64_t warmupEnd = begin + frequency * bench.Config.WarmupMs / 1000;
        int64_t measureEnd = 0;
        int64_t lastFrame = begin;
        int64_t lostSince = 0;
        int64_t lastForegroundTry = 0;
        bool measuring = false;
        for (;;)
        {
            int64_t frameStart = Qpc();
            PumpMessages(bench);
            if (__atomic_load_n(&bench.Closed, __ATOMIC_ACQUIRE)) return Fail(bench, StatusClosed, 0, S_OK);
            if (__atomic_load_n(&bench.RenderFailed, __ATOMIC_ACQUIRE)) return Fail(bench, StatusDevice, 11, bench.RenderHr);
            if (!hidden)
            {
                if (bench.Calls.GetForegroundWindow() != bench.Window)
                {
                    if (lostSince == 0) lostSince = frameStart;
                    if (!measuring && frameStart - lastForegroundTry > frequency / 2)
                    {
                        lastForegroundTry = frameStart;
                        BringToFront(bench);
                    }
                    if (measuring && (frameStart - lostSince) * 1000 / frequency > LostForegroundLimitMs)
                    {
                        bench.Outcome->LostForeground = 1;
                        return Fail(bench, StatusLostForeground, 0, S_OK);
                    }
                }
                else lostSince = 0;
            }
            if (!measuring && frameStart >= warmupEnd)
            {
                measuring = true;
                // 预热期没切到前台不算切出 正式测量从这一刻重新计时
                lostSince = 0;
                measureEnd = frameStart + frequency * bench.Config.Seconds;
                if (measureInput) __atomic_store_n(&bench.Measuring, 1, __ATOMIC_RELEASE);
            }
            if (measuring && (frameStart >= measureEnd || __atomic_load_n(&bench.FrameCount, __ATOMIC_ACQUIRE) >= bench.FrameCapacity)) break;

            // 上一次输入已经被窗口收到 这一帧就是对它作出反应的那一帧 每次输入只反应一次
            int64_t posted = __atomic_load_n(&bench.PendingPosted, __ATOMIC_ACQUIRE);
            int64_t received = posted != 0 ? __atomic_load_n(&bench.PendingReceived, __ATOMIC_ACQUIRE) : 0;
            bool react = received != 0 && posted != bench.ReactedPosted;
            if (react) bench.ReactedPosted = posted;

            bench.Dt = Clamp(static_cast<float>(static_cast<double>(frameStart - lastFrame) / static_cast<double>(frequency)), 0.0001f, 0.05f);
            bench.Time = static_cast<float>(static_cast<double>(frameStart - begin) / static_cast<double>(frequency));
            lastFrame = frameStart;
            FramePacket& packet = bench.Packets[bench.WriteIndex];
            BuildFrame(bench, react, packet);
            packet.FrameStart = frameStart;
            packet.BuildEnd = Qpc();
            packet.React = react;
            packet.Posted = posted;
            packet.Received = received;
            packet.Measuring = measuring;
            // 等渲染线程画完上一帧 再把这一帧交过去 然后去写另一份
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
            // 最后一帧可能还在画 等它画完再让渲染线程退出 之后显卡上下文才交还给本线程清理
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
        bench.Outcome->Frames = frameCount;
        bench.Outcome->Latencies = bench.LatencyCount;
        bench.Outcome->Draws = frameCount > 0 ? static_cast<int32_t>(bench.DrawSum / frameCount) : 0;
        return status;
    }

    // 容量 线程数 着色负载
    bool Prepare(Bench& b)
    {
        b.Rng.State = (b.Config.Seed ? b.Config.Seed : 1) * 2246822519u + 11;
        b.StaticCapacity = 5000;
        b.DynamicCapacity = 6000;
        b.ParticleCapacity = 40000;
        b.FxCapacity = b.ParticleCapacity * 6 * 2;
        b.HudCapacity = 24000;
        // 和常见引擎一样 任务线程按核心数取 最多 6 条
        b.MaxWorkerCount = 6;
        b.ShaderLoops = 4;
        b.ShadowSize = 2048;
        b.Cascades = 1;
        b.Statics = AllocateArray<DrawItem>(b.StaticCapacity);
        b.Particles = AllocateArray<Particle>(b.ParticleCapacity);
        for (int i = 0; i < 2; i++)
        {
            b.Packets[i].Dynamics = AllocateArray<DrawItem>(b.DynamicCapacity);
            b.Packets[i].FxVertices = AllocateArray<FxVertex>(b.FxCapacity);
            b.Packets[i].HudVertices = AllocateArray<FxVertex>(b.HudCapacity);
            if (!b.Packets[i].Dynamics || !b.Packets[i].FxVertices || !b.Packets[i].HudVertices) return false;
        }
        // 这三个指针每帧指向当前在写的那一份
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
        b.Fps->Covers = AllocateArray<Box>(MaxCovers);
        return b.Fps->Covers != nullptr;
    }

    void BuildWorld(Bench& b)
    {
        BuildFps(b);
    }

    void Cleanup(Bench& bench)
    {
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
        SafeRelease(bench.MaterialArrayView);
        SafeRelease(bench.MaterialArray);
        SafeRelease(bench.WrapSampler);
        SafeRelease(bench.MaterialView);
        SafeRelease(bench.Material);
        SafeRelease(bench.ObjectBuffer);
        SafeRelease(bench.FrameBuffer);
        SafeRelease(bench.HudBuffer);
        SafeRelease(bench.FxBuffer);
        SafeRelease(bench.MeshBuffer);
        SafeRelease(bench.FxLayout);
        SafeRelease(bench.SceneLayout);
        SafeRelease(bench.PostPs);
        SafeRelease(bench.PostVs);
        SafeRelease(bench.FxPs);
        SafeRelease(bench.FxScreenVs);
        SafeRelease(bench.FxWorldVs);
        SafeRelease(bench.ScenePs);
        SafeRelease(bench.SceneVs);
        SafeRelease(bench.DepthView);
        SafeRelease(bench.Depth);
        SafeRelease(bench.SceneView);
        SafeRelease(bench.SceneTarget);
        SafeRelease(bench.SceneTexture);
        SafeRelease(bench.BackTarget);
        SafeRelease(bench.Chain);
        SafeRelease(bench.Context);
        SafeRelease(bench.Device);
        // 关窗前还在前台 把切前台的许可交出去 Pavise 收尾时才能把自己的窗口带到前面
        if (bench.Window && (bench.Config.Flags & FlagHidden) == 0 && bench.Calls.AllowSetForegroundWindow) bench.Calls.AllowSetForegroundWindow(ASFW_ANY);
        if (bench.Window) bench.Calls.DestroyWindow(bench.Window);
        bench.Window = nullptr;
        if (bench.ClassRegistered) bench.Calls.UnregisterClassW(L"PaviseBench", bench.Instance);
        if (bench.Fps) { Release(bench.Fps->Covers); Release(bench.Fps); }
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
    // 接口版本 改动导出的参数 结构或含义时加一 C# 侧按这个值核对
    __declspec(dllexport) int32_t PvBenchAbi() { return 1; }

    // 跑一次台架 帧和输入延迟写进调用方准备好的数组 结果和失败原因写进 outcome
    // 同一进程同一时刻只能跑一次 返回值和 outcome->Status 相同
    __declspec(dllexport) int32_t PvBenchRun(const BenchConfig* config, BenchFrame* frames, int32_t frameCapacity,
        BenchLatency* latencies, int32_t latencyCapacity, BenchOutcome* outcome)
    {
        if (!outcome || outcome->Size != static_cast<int32_t>(sizeof(BenchOutcome))) return StatusBadConfig;
        if (!config || config->Size != static_cast<int32_t>(sizeof(BenchConfig)) || !frames || frameCapacity <= 0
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
            if ((config->Flags & (FlagInjectInput | FlagPostInput)) != 0 && latencyCapacity > 0)
            {
                bench->Injector = CreateThread(nullptr, 64 * 1024, InjectorMain, bench, 0, nullptr);
                if (!bench->Injector) status = Fail(*bench, StatusMemory, 2, HRESULT_FROM_WIN32(GetLastError()));
            }
            if (status == StatusOk) status = RunLoop(*bench, frames, frameCapacity, latencies, latencyCapacity);
        }
        outcome->Status = status;
        Cleanup(*bench);
        Release(bench);
        return status;
    }
}
