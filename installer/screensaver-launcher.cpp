// A native, dependency-free SCR entry in System32. The actual renderer and its
// .NET runtime stay together in the administrator-installed application folder.
#define UNICODE
#define _UNICODE
#include <windows.h>
#include <string>

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR arguments, int)
{
    wchar_t directory[32768]{};
    DWORD bytes = sizeof(directory);
    const auto result = RegGetValueW(HKEY_LOCAL_MACHINE,
        L"SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{6F0B8C3E-5D0F-4B7B-9C55-0DECC0DE0001}_is1",
        L"InstallLocation", RRF_RT_REG_SZ | RRF_SUBKEY_WOW6464KEY,
        nullptr, directory, &bytes);
    if (result != ERROR_SUCCESS || !directory[0]) return 1;
    std::wstring executable(directory);
    if (executable.back() != L'\\') executable += L'\\';
    executable += L"screensaver\\DeckPanel.Screensaver.exe";
    std::wstring command = L"\"" + executable + L"\" " + arguments;
    STARTUPINFOW startup{sizeof(startup)};
    PROCESS_INFORMATION child{};
    if (!CreateProcessW(executable.c_str(), command.data(), nullptr, nullptr, FALSE,
        0, nullptr, directory, &startup, &child)) return 2;
    CloseHandle(child.hThread);
    WaitForSingleObject(child.hProcess, INFINITE);
    DWORD exitCode = 0;
    GetExitCodeProcess(child.hProcess, &exitCode);
    CloseHandle(child.hProcess);
    return static_cast<int>(exitCode);
}
