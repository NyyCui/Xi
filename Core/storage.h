#pragma once

// Both executables use a tiny, independent UTF-16 locator. Keeping this beside
// the default data folder lets us detect deletion of that whole folder too.
namespace xi_storage
{
W locator, defaultDir;
HANDLE client;
DWORD clientId;
bool wasPaused;

bool exists(const W &path)
{
    return GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES;
}

bool readLocation(W &path)
{
    HANDLE file = CreateFileW(locator.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, nullptr,
                              OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
        return false;
    DWORD size = GetFileSize(file, nullptr);
    bool valid = size >= 8 && size <= 65536 && size % 2 == 0;
    if (valid)
    {
        path.resize(size / 2);
        DWORD n = 0;
        valid = ReadFile(file, path.data(), size, &n, nullptr) && n == size && path.front() == 0xfeff;
    }
    CloseHandle(file);
    if (!valid)
        return false;
    path.erase(0, 1);
    return path[1] == L':' && path[2] == L'\\' && path.find(L'\0') == W::npos;
}

bool markFirstLaunch()
{
    W data = W(1, 0xfeff) + defaultDir;
    W temp = locator + L"." + to_wstring(GetCurrentProcessId()) + L".tmp";
    HANDLE file = CreateFileW(temp.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
        return false;
    DWORD size = DWORD(data.size() * sizeof(wchar_t)), written = 0;
    bool ok = WriteFile(file, data.data(), size, &written, nullptr) && written == size && FlushFileBuffers(file);
    CloseHandle(file);
    if (ok && MoveFileExW(temp.c_str(), locator.c_str(), MOVEFILE_WRITE_THROUGH))
        return true;
    DeleteFileW(temp.c_str());
    return false;
}

void startupWarning(const W &message)
{
    if (!testing)
        MessageBoxW(nullptr, message.c_str(), XiText::storage(), MB_ICONWARNING | MB_OK);
    else
    {
        OutputDebugStringW(message.c_str());
        WritePrivateProfileStringW(L"StorageTest", L"Warning", L"1", (defaultDir + L".notice").c_str());
    }
}
} // namespace xi_storage

bool openStorage()
{
    using namespace xi_storage;
    defaultDir = root;
    locator = defaultDir + L".location";
    bool known = exists(locator);
    if (known && !readLocation(root))
    {
        XiText::selectLanguage(testing ? 1 : 0);
        startupWarning(XiText::locationError() + locator);
        return false;
    }
    ini = root + L"\\xi.ini";
    refreshLanguage();
    const W data = root + L"\\activity.db";
    WIN32_FILE_ATTRIBUTE_DATA attr{};
    bool found = GetFileAttributesExW(data.c_str(), GetFileExInfoStandard, &attr);
    DWORD why = GetLastError();
    if (!found && why != ERROR_FILE_NOT_FOUND && why != ERROR_PATH_NOT_FOUND)
    {
        startupWarning(XiText::readError() + data);
        return false;
    }
    bool missing = !found || (!attr.nFileSizeLow && !attr.nFileSizeHigh);
    if (!exists(root) && SHCreateDirectoryExW(nullptr, root.c_str(), nullptr) != ERROR_SUCCESS)
    {
        startupWarning(XiText::folderError() + root);
        return false;
    }
    const bool lost = missing && (known || exists(ini));
    if (lost)
    {
        if (exists(data + L"-wal") || exists(data + L"-shm") || exists(data + L"-journal"))
        {
            startupWarning(XiText::journalsFound() + root);
            return false;
        }
    }
    if (!initDb())
    {
        startupWarning(XiText::databaseError() + data);
        return false;
    }
    bool markerFailed = !known && !markFirstLaunch();
    if (lost)
        startupWarning(XiText::missingHistory() + data);
    else if (markerFailed)
        startupWarning(XiText::saveLocationError() + locator);
    return true;
}

bool storageBusy()
{
    return xi_storage::client != nullptr;
}

// The center closes its reader first, then requests a clean WAL checkpoint.
// Hold the process handle so even a crashed center cannot leave collection paused.
LRESULT storageControl(WPARAM action, LPARAM sender)
{
    using namespace xi_storage;
    if (action == 1)
    {
        if (client || !db)
            return 0;
        HANDLE owner = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, DWORD(sender));
        if (!owner)
            return 0;
        wchar_t image[32768];
        DWORD length = _countof(image);
        if (!QueryFullProcessImageNameW(owner, 0, image, &length) ||
            _wcsicmp(image, (centerDir + L"XiCenter.exe").c_str()) || (needsFlush() && !flush()) ||
            sqlite3_wal_checkpoint_v2(db, nullptr, SQLITE_CHECKPOINT_TRUNCATE, nullptr, nullptr) != SQLITE_OK ||
            !SetTimer(wnd, 99, 1500, nullptr))
        {
            CloseHandle(owner);
            return 0;
        }
        if (sqlite3_close(db) != SQLITE_OK)
        {
            KillTimer(wnd, 99);
            CloseHandle(owner);
            return 0;
        }
        db = nullptr;
        client = owner;
        clientId = DWORD(sender);
        wasPaused = paused;
        paused = true;
        return 1;
    }
    if (action == 3 && client && clientId == DWORD(sender))
    {
        // Both the new connection and the rollback failed. The center will
        // wait for us to exit, so stop waiting for the center to finish.
        KillTimer(wnd, 99);
        CloseHandle(client);
        client = nullptr;
        if (!quitting)
            startupWarning(XiText::moveError());
        PostMessageW(wnd, WM_CLOSE, 0, 0);
        return 1;
    }
    if (action != 2 || !client || clientId != DWORD(sender))
        return 0;

    W next;
    if (!readLocation(next) || !exists(next + L"\\activity.db"))
        return 0;
    root = next;
    ini = root + L"\\xi.ini";
    refreshLanguage();
    if (!initDb())
    {
        sqlite3_close(db);
        db = nullptr;
        return 0;
    }
    KillTimer(wnd, 99);
    CloseHandle(client);
    client = nullptr;
    paused = wasPaused;
    prevTick = 0;
    lastAccount = GetTickCount64();
    readToday();
    configure();
    return 1;
}

void storageTimeout()
{
    using namespace xi_storage;
    if (client && WaitForSingleObject(client, 0) == WAIT_OBJECT_0 && !storageControl(2, clientId))
    {
        KillTimer(wnd, 99);
        startupWarning(XiText::reopenError());
        PostMessageW(wnd, WM_CLOSE, 0, 0);
    }
}
