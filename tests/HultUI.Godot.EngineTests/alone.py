"""Runs a program on a Windows desktop of its own that nobody sees.

Its window station has a clipboard, a pointer and a focus of its own, so a test can use all three without taking them
from the person at the computer.
"""
import ctypes, subprocess, tempfile, threading
from ctypes import wintypes as w

# The whole process moves to another window station while it makes a desktop there: one thread at a time.
MOVING = threading.Lock()


class StartupInfo(ctypes.Structure):
    _fields_ = [("cb", w.DWORD), ("lpReserved", w.LPWSTR), ("lpDesktop", w.LPWSTR), ("lpTitle", w.LPWSTR),
                ("dwX", w.DWORD), ("dwY", w.DWORD), ("dwXSize", w.DWORD), ("dwYSize", w.DWORD),
                ("dwXCountChars", w.DWORD), ("dwYCountChars", w.DWORD), ("dwFillAttribute", w.DWORD),
                ("dwFlags", w.DWORD), ("wShowWindow", w.WORD), ("cbReserved2", w.WORD), ("lpReserved2", w.LPVOID),
                ("hStdInput", w.HANDLE), ("hStdOutput", w.HANDLE), ("hStdError", w.HANDLE)]


class ProcessInformation(ctypes.Structure):
    _fields_ = [("hProcess", w.HANDLE), ("hThread", w.HANDLE), ("dwProcessId", w.DWORD), ("dwThreadId", w.DWORD)]


def run(command, env, timeout):
    """The exit code and what it printed."""
    import msvcrt
    user, kernel = ctypes.WinDLL("user32", use_last_error=True), ctypes.WinDLL("kernel32", use_last_error=True)
    for f in (user.CreateWindowStationW, user.CreateDesktopW, user.GetProcessWindowStation):
        f.restype = w.HANDLE
    user.CreateWindowStationW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, w.LPVOID]
    user.CreateDesktopW.argtypes = [w.LPCWSTR, w.LPCWSTR, w.LPVOID, w.DWORD, w.DWORD, w.LPVOID]
    user.SetProcessWindowStation.argtypes = [w.HANDLE]
    user.GetUserObjectInformationW.argtypes = [w.HANDLE, ctypes.c_int, w.LPVOID, w.DWORD, w.LPVOID]
    kernel.WaitForSingleObject.argtypes = [w.HANDLE, w.DWORD]
    kernel.GetExitCodeProcess.argtypes = [w.HANDLE, ctypes.POINTER(w.DWORD)]
    kernel.TerminateProcess.argtypes = [w.HANDLE, w.UINT]
    kernel.CloseHandle.argtypes = [w.HANDLE]

    def check(result):
        if not result:
            raise ctypes.WinError(ctypes.get_last_error())
        return result

    with MOVING:
        ours = check(user.GetProcessWindowStation())
        # No name: only an administrator may give one. Windows names it after the logon session.
        station = check(user.CreateWindowStationW(None, 0, 0x37F, None))
        check(user.SetProcessWindowStation(station))
        try:
            desktop = check(user.CreateDesktopW("hultui-tests", None, None, 0, 0x1FF, None))
        finally:
            check(user.SetProcessWindowStation(ours))
    name = ctypes.create_unicode_buffer(256)
    check(user.GetUserObjectInformationW(station, 2, name, ctypes.sizeof(name), None))

    with tempfile.TemporaryFile() as out:
        handle = msvcrt.get_osfhandle(out.fileno())
        kernel.SetHandleInformation(w.HANDLE(handle), 1, 1)
        info = StartupInfo(lpDesktop=f"{name.value}\\hultui-tests", dwFlags=0x100, hStdOutput=handle, hStdError=handle)
        info.cb = ctypes.sizeof(info)
        started = ProcessInformation()
        block = ctypes.create_unicode_buffer("".join(f"{k}={v}\0" for k, v in sorted(env.items())) + "\0")
        line = ctypes.create_unicode_buffer(subprocess.list2cmdline(command))
        check(kernel.CreateProcessW(None, line, None, None, True, 0x400 | 0x08000000, block, None, ctypes.byref(info),
                                    ctypes.byref(started)))
        code = w.DWORD(3)
        if kernel.WaitForSingleObject(started.hProcess, int(timeout * 1000)):
            kernel.TerminateProcess(started.hProcess, 3)
            kernel.WaitForSingleObject(started.hProcess, 5000)
        kernel.GetExitCodeProcess(started.hProcess, ctypes.byref(code))
        kernel.CloseHandle(started.hThread)
        kernel.CloseHandle(started.hProcess)
        user.CloseDesktop(w.HANDLE(desktop))
        user.CloseWindowStation(w.HANDLE(station))
        out.seek(0)
        return code.value, out.read().decode("utf-8", "replace")
