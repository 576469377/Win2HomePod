// Standalone device manager. Never invoked on application startup.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <cfgmgr32.h>
#include <setupapi.h>
#include <devguid.h>
#include <newdev.h>
#include <shellapi.h>
#include <shlobj.h>
#include <string>
#include <cwchar>

namespace {
constexpr wchar_t hardwareId[] = L"ROOT\\Win2HomePod\0"; // REG_MULTI_SZ
constexpr wchar_t title[] = L"Win2HomePod 虚拟声卡";
constexpr DWORD invalidPackage = 2;
constexpr DWORD missingDevice = 3;

struct DeviceList {
    HDEVINFO value = SetupDiGetClassDevsW(&GUID_DEVCLASS_MEDIA, L"ROOT", nullptr, 0);
    ~DeviceList() {
        if (value != INVALID_HANDLE_VALUE) SetupDiDestroyDeviceInfoList(value);
    }
    DeviceList() = default;
    DeviceList(const DeviceList&) = delete;
    DeviceList& operator=(const DeviceList&) = delete;
};

static DWORD FindDevice(HDEVINFO list, SP_DEVINFO_DATA& device) {
    for (DWORD index = 0; ; ++index) {
        device = {};
        device.cbSize = sizeof(device);
        if (!SetupDiEnumDeviceInfo(list, index, &device)) {
            DWORD error = GetLastError();
            return error == ERROR_NO_MORE_ITEMS ? ERROR_NOT_FOUND : error;
        }
        wchar_t ids[512] = {};
        DWORD type = 0;
        if (SetupDiGetDeviceRegistryPropertyW(list, &device, SPDRP_HARDWAREID, &type,
                reinterpret_cast<PBYTE>(ids), sizeof(ids) - sizeof(wchar_t), nullptr) &&
            type == REG_MULTI_SZ && _wcsicmp(ids, hardwareId) == 0)
            return ERROR_SUCCESS;
    }
}

static bool ValidPackage(const std::wstring& inf) {
    GUID cls = {};
    wchar_t name[MAX_CLASS_NAME_LEN] = {};
    SP_INF_SIGNER_INFO_W signer = {};
    signer.cbSize = sizeof(signer);
    return SetupDiGetINFClassW(inf.c_str(), &cls, name, ARRAYSIZE(name), nullptr) &&
           IsEqualGUID(cls, GUID_DEVCLASS_MEDIA) &&
           SetupVerifyInfFileW(inf.c_str(), nullptr, &signer);
}

static DWORD Install(HDEVINFO list, const std::wstring& inf, BOOL& reboot) {
    // Stage and validate all driver files before creating a persistent root node.
    if (!ValidPackage(inf)) return ERROR_INVALID_DATA;
    if (!SetupCopyOEMInfW(inf.c_str(), nullptr, SPOST_PATH, 0, nullptr, 0, nullptr, nullptr))
        return GetLastError();

    SP_DEVINFO_DATA device = {};
    DWORD state = FindDevice(list, device);
    if (state != ERROR_NOT_FOUND) return state ? state : ERROR_ALREADY_EXISTS;
    if (!SetupDiCreateDeviceInfoW(list, L"Win2HomePod", &GUID_DEVCLASS_MEDIA,
                                 L"Win2HomePod", nullptr, DICD_GENERATE_ID, &device) ||
        !SetupDiSetDeviceRegistryPropertyW(list, &device, SPDRP_HARDWAREID,
                reinterpret_cast<const BYTE*>(hardwareId), sizeof(hardwareId)) ||
        !SetupDiCallClassInstaller(DIF_REGISTERDEVICE, list, &device))
        return GetLastError();

    if (!UpdateDriverForPlugAndPlayDevicesW(nullptr, hardwareId, inf.c_str(),
                                            INSTALLFLAG_NONINTERACTIVE, &reboot)) {
        DWORD error = GetLastError();
        // Roll back only the devnode that this attempt registered.
        if (!DiUninstallDevice(nullptr, list, &device, 0, &reboot)) return GetLastError();
        return error;
    }
    return ERROR_SUCCESS;
}

static int Fail(const wchar_t* text, DWORD error) {
    wchar_t code[36] = {};
    swprintf_s(code, L"\nWindows 错误码 0x%08lX", error);
    MessageBoxW(nullptr, (std::wstring(text) + code).c_str(), title, MB_OK | MB_ICONWARNING);
    return 1;
}
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR command, int) {
    auto length = wcslen(command);
    while (length && (command[length-1] == L' ' || command[length-1] == L'\t'))
        command[--length] = 0;
    const bool check = wcscmp(command, L"--check") == 0;
    const bool status = wcscmp(command, L"--status") == 0;
    const bool install = wcscmp(command, L"--install") == 0;
    const bool remove = wcscmp(command, L"--remove") == 0;
    if (*command && !check && !status && !install && !remove) return ERROR_INVALID_PARAMETER;
    wchar_t path[MAX_PATH] = {};
    DWORD count = GetModuleFileNameW(nullptr, path, ARRAYSIZE(path));
    if (!count || count >= ARRAYSIZE(path)) return ERROR_BAD_PATHNAME;
    std::wstring inf(path);
    inf.replace(inf.find_last_of(L'\\') + 1, std::wstring::npos, L"Win2HomePod.inf");
    if (check) return ValidPackage(inf) ? 0 : invalidPackage;

    DeviceList list;
    if (list.value == INVALID_HANDLE_VALUE)
        return status ? 1 : Fail(L"无法读取设备列表。", GetLastError());
    SP_DEVINFO_DATA device = {};
    DWORD state = FindDevice(list.value, device);
    if (state != ERROR_SUCCESS && state != ERROR_NOT_FOUND)
        return status ? 1 : Fail(L"无法检查声卡状态。", state);
    bool present = state == ERROR_SUCCESS;
    if (status) return present ? 0 : missingDevice;
    if ((install && present) || (remove && !present)) return 0;
    if (!present && !ValidPackage(inf)) {
        MessageBoxW(nullptr, L"未找到有效的签名驱动包。没有更改系统设备。", title,
                    MB_OK | MB_ICONWARNING);
        return invalidPackage;
    }
    if (FindWindowW(nullptr, L"Win2HomePod") != nullptr) {
        MessageBoxW(nullptr, L"请先退出 Win2HomePod，再管理虚拟声卡。", title, MB_OK);
        return 1;
    }
    bool elevated = IsUserAnAdmin() != FALSE;
    if (!elevated) {
        auto code = reinterpret_cast<INT_PTR>(ShellExecuteW(nullptr, L"runas", path,
                    present ? L"--remove" : L"--install", nullptr, SW_SHOWNORMAL));
        return code > 32 ? 0 : 1;
    }
    const wchar_t* prompt = present ?
        L"要移除 Win2HomePod 播放设备吗？请先确认它没有被设为默认输出。" :
        L"要安装 Win2HomePod 虚拟播放设备吗？Windows 可能会重新选择默认输出。";
    if (MessageBoxW(nullptr, prompt, title, MB_YESNO | MB_ICONQUESTION | MB_DEFBUTTON2) != IDYES)
        return 0;
    BOOL reboot = FALSE;
    if (present) {
        if (!DiUninstallDevice(nullptr, list.value, &device, 0, &reboot))
            return Fail(L"无法移除播放设备。", GetLastError());
    } else {
        DWORD error = Install(list.value, inf, reboot);
        if (error) return Fail(L"声卡安装失败，请检查 Windows 驱动签名和设备管理器。", error);
    }
    MessageBoxW(nullptr, reboot ? L"操作已完成，请重启 Windows。" :
                (present ? L"已移除播放设备。驱动包保留在 Windows 驱动存储中。" :
                           L"已安装播放设备。请检查 Windows 默认输出，然后启动 Win2HomePod。"),
                title, MB_OK | MB_ICONINFORMATION);
    return 0;
}
