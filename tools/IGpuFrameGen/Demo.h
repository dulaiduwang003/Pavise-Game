#pragma once

#include <windows.h>
#include <memory>

class Demo {
public:
    explicit Demo(unsigned width = 640, unsigned height = 360, bool behind = false);
    ~Demo();
    HWND Window() const;
    bool Draw(unsigned frameIndex);
    const wchar_t* AdapterName() const;

    // 每帧在客户区归一化坐标 x 和 y 各 1/8 到 3/8 处画不透明纯绿 原点左上 取样点 1/4 1/4
    static constexpr double greenSampleX = 0.25;
    static constexpr double greenSampleY = 0.25;

    Demo(const Demo&) = delete;
    Demo& operator=(const Demo&) = delete;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
