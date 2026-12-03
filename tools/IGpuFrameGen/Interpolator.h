#pragma once

#include <d3d11.h>
#include <memory>

// 只在立即上下文线程使用 返回的视图是借用的 呈现端通过 PS t0 采样
// 所有相位共用立即上下文上的一张输出纹理 请求下一相位前先提交已生成的视图
class Interpolator {
public:
    Interpolator(ID3D11Device* device, ID3D11DeviceContext* context);
    ~Interpolator();
    Interpolator(const Interpolator&) = delete;
    Interpolator& operator=(const Interpolator&) = delete;

    void Reset();
    void DiscardHistory();
    void Push(ID3D11Texture2D* captured, UINT width, UINT height);
    bool HasPair() const;
    ID3D11ShaderResourceView* Latest() const;
    ID3D11ShaderResourceView* Intermediate(unsigned step, unsigned factor);
    ID3D11ShaderResourceView* Midpoint();

private:
    struct State;
    std::unique_ptr<State> state_;
};
