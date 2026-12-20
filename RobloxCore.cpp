#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <cmath>
#include <algorithm>
#include <cwchar>
#include <string>
#include <wintrust.h>
#include <softpub.h>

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
// can be arranged. Roblox Player windows are read-only capture targets.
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
