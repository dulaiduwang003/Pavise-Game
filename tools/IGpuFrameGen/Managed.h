#pragma once

#include <windows.h>
#include <stdexcept>

struct ManagedTarget {
    DWORD pid{};
    HANDLE process{};

    HWND Foreground() const noexcept {
        if (WaitForSingleObject(process, 0) != WAIT_TIMEOUT) return nullptr;
        HWND root = GetAncestor(GetForegroundWindow(), GA_ROOT);
        DWORD owner = 0;
        if (!root || !GetWindowThreadProcessId(root, &owner) || owner != pid ||
            !IsWindowVisible(root) || IsIconic(root)) return nullptr;
        RECT bounds{};
        return GetClientRect(root, &bounds) && !IsRectEmpty(&bounds) ? root : nullptr;
    }
};

struct ManagedWindowChanged : std::runtime_error {
    ManagedWindowChanged() : std::runtime_error("Managed foreground window changed.") {}
};

int RunManaged(int argc, wchar_t* const* argv, HWND (*createOutput)());
