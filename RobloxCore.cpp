#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <cmath>
#include <algorithm>
#include <cwchar>
#include <string>
#include <wintrust.h>
#include <softpub.h>
#include <d3d11_4.h>
#include <wrl/client.h>
#include <cstring>

// This texture belongs to the launcher's Windows Graphics Capture session.
// One staging texture per session, sized to the OCR region. Return -1 to use
// the WinRT fallback, 0 for identical pixels and 1 for an updated image.
extern "C" __declspec(dllexport) int CopyCaptureRegion(
    ID3D11Texture2D* source, ID3D11Texture2D** staging, UINT x, UINT y, UINT w, UINT h,
    BYTE* output, UINT pitch, UINT capacity, BOOL compare) {
    using Microsoft::WRL::ComPtr;
    if (!source || !staging || !output || !w || !h || w > pitch / 4 ||
        (h - 1ULL) * pitch + w * 4ULL > capacity) return -1;
    D3D11_TEXTURE2D_DESC desc{};
    source->GetDesc(&desc);
    if (desc.Format != DXGI_FORMAT_B8G8R8A8_UNORM || desc.SampleDesc.Count != 1 ||
        w > desc.Width || h > desc.Height || x > desc.Width - w || y > desc.Height - h) return -1;
    ComPtr<ID3D11Device> device;
    source->GetDevice(device.GetAddressOf());
    ComPtr<ID3D11DeviceContext> context;
    device->GetImmediateContext(context.GetAddressOf());
    if (!*staging) {
        ComPtr<ID3D11Multithread> threading;
        if (FAILED(context.As(&threading))) return -1;
        threading->SetMultithreadProtected(TRUE);
        D3D11_TEXTURE2D_DESC cpu{};
        cpu.Width = w;
        cpu.Height = h;
        cpu.MipLevels = cpu.ArraySize = cpu.SampleDesc.Count = 1;
        cpu.Format = desc.Format;
        cpu.Usage = D3D11_USAGE_STAGING;
        cpu.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        if (FAILED(device->CreateTexture2D(&cpu, nullptr, staging))) return -1;
    } else {
        D3D11_TEXTURE2D_DESC existing{};
        (*staging)->GetDesc(&existing);
        if (existing.Width != w || existing.Height != h) return -1;
    }
    D3D11_BOX box{x,y,0,x+w,y+h,1};
    context->CopySubresourceRegion(*staging,0,0,0,0,source,0,&box);
    D3D11_MAPPED_SUBRESOURCE mapped{};
    if (FAILED(context->Map(*staging,0,D3D11_MAP_READ,0,&mapped))) return -1;
    const auto pixels = static_cast<const BYTE*>(mapped.pData);
    bool changed = !compare;
    for (UINT i=0; i<h; ++i) {
        const auto src = pixels + size_t(i)*mapped.RowPitch;
        auto dst = output + size_t(i)*pitch;
        if (!changed && std::memcmp(src,dst,w*4)==0) continue;
        std::memcpy(dst,src,w*4);
        changed = true;
    }
    context->Unmap(*staging,0);
    return changed ? 1 : 0;
}

// Verify the installed executable before starting it. No shell, browser data,
// free-form command line or authentication parameters cross the native API.
extern "C" __declspec(dllexport) BOOL VerifyPlayer(const wchar_t* path) {
    if (!path) return FALSE;
    auto file = std::wcsrchr(path, L'\\');
    if (!file || _wcsicmp(file + 1, L"RobloxPlayerBeta.exe") != 0) return FALSE;
    WINTRUST_FILE_INFO target{};
    target.cbStruct = sizeof(target);
    target.pcwszFilePath = path;
    WINTRUST_DATA trust{};
    trust.cbStruct = sizeof(trust);
    trust.dwUIChoice = WTD_UI_NONE;
    trust.dwUnionChoice = WTD_CHOICE_FILE;
    trust.pFile = &target;
    trust.dwStateAction = WTD_STATEACTION_VERIFY;
    trust.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL;
    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    BOOL valid = FALSE;
    if (WinVerifyTrust(nullptr, &action, &trust) == ERROR_SUCCESS) {
        auto provider = WTHelperProvDataFromStateData(trust.hWVTStateData);
        auto signer = provider ? WTHelperGetProvSignerFromChain(provider, 0, FALSE, 0) : nullptr;
        if (signer && signer->csCertChain > 0) {
            wchar_t name[256]{};
            CertGetNameStringW(signer->pasCertChain[0].pCert, CERT_NAME_SIMPLE_DISPLAY_TYPE, 0,
                               nullptr, name, 256);
            valid = _wcsicmp(name, L"Roblox Corporation") == 0;
        }
    }
    trust.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrust(nullptr, &action, &trust);
    return valid;
}

static DWORD startPlayer(const wchar_t* path, unsigned long long placeId) {
    std::wstring exe(path);
    std::wstring dir = exe.substr(0, exe.find_last_of(L'\\'));
    std::wstring args = L"\"" + exe + L"\" ";
    if (placeId != 0)
        args += L"roblox://experiences/start?placeId=" + std::to_wstring(placeId);
    else
        args += L"roblox-player:1+launchmode:App";
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(exe.c_str(), args.data(), nullptr, nullptr, FALSE, 0, nullptr,
                        dir.c_str(), &startup, &process)) return GetLastError();
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return ERROR_SUCCESS;
}

extern "C" __declspec(dllexport) DWORD LaunchPlayer(const wchar_t* path, unsigned long long placeId) {
    return VerifyPlayer(path) ? startPlayer(path, placeId) : ERROR_INVALID_EXE_SIGNATURE;
}

// A profile gets a separate top-level window. Only windows owned by our process
// can be arranged by this function. Player layouts use PlayerLayout in the launcher.
extern "C" __declspec(dllexport) BOOL ArrangeProfiles(HWND parent, HWND* windows, int count) {
    if (!windows || count < 1 || count > 128) return FALSE;
    MONITORINFO screen{};
    screen.cbSize = sizeof(screen);
    if (!GetMonitorInfoW(MonitorFromWindow(parent, MONITOR_DEFAULTTONEAREST), &screen)) return FALSE;
    auto r = screen.rcWork;
    const int cols = static_cast<int>(std::ceil(std::sqrt(count)));
    const int rows = (count + cols - 1) / cols;
    for (int i = 0; i < count; ++i) {
        DWORD pid = 0;
        GetWindowThreadProcessId(windows[i], &pid);
        if (pid != GetCurrentProcessId()) return FALSE;
    }
    for (int i = 0; i < count; ++i) {
        int row = i / cols, column = i % cols;
        int n = std::min(cols, count - row * cols);
        int w = (r.right - r.left) / n, h = (r.bottom - r.top) / rows;
        ShowWindow(windows[i], SW_RESTORE);
        if (!SetWindowPos(windows[i], HWND_TOP, r.left + column*w, r.top + row*h,
            w, h, SWP_SHOWWINDOW | SWP_NOACTIVATE)) return FALSE;
    }
    return TRUE;
}

struct PlayerWindow {
    HWND window;
    DWORD pid;
};

struct PlayerWindows {
    PlayerWindow* items;
    unsigned capacity;
    unsigned count;
};

static BOOL CALLBACK findPlayer(HWND window, LPARAM data) {
    if (!IsWindowVisible(window) || GetWindow(window, GW_OWNER)) return TRUE;
    wchar_t title[128]{};
    GetWindowTextW(window, title, 128);
    if (!std::wcsstr(title, L"Roblox")) return TRUE;
    DWORD pid = 0;
    GetWindowThreadProcessId(window, &pid);
    if (pid == GetCurrentProcessId()) return TRUE;
    HANDLE h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!h) return TRUE;
    wchar_t path[1024]{};
    DWORD length = 1024;
    BOOL ok = QueryFullProcessImageNameW(h, 0, path, &length);
    CloseHandle(h);
    if (!ok) return TRUE;
    auto exe = std::wcsrchr(path, L'\\');
    if (!exe || (_wcsicmp(exe, L"\\RobloxPlayerBeta.exe") && _wcsicmp(exe, L"\\RobloxPlayer.exe")
             && _wcsicmp(exe, L"\\Windows10Universal.exe"))) return TRUE;
    auto& found = *reinterpret_cast<PlayerWindows*>(data);
    if (found.count < found.capacity) found.items[found.count] = { window, pid };
    ++found.count;
    return TRUE;
}

extern "C" __declspec(dllexport) unsigned ListPlayerWindows(PlayerWindow* items, unsigned capacity) {
    PlayerWindows found{items, items ? capacity : 0, 0};
    EnumWindows(findPlayer, reinterpret_cast<LPARAM>(&found));
    return found.count;
}

extern "C" __declspec(dllexport) unsigned CountPlayerWindows() {
    return ListPlayerWindows(nullptr, 0);
}
