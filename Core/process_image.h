#pragma once
#include <tuple>

// Only process identity, never the command line, document name or window title.
// A PID can be reused within a single minute, so include the creation FILETIME.
struct ProcessImage
{
    W name;
    DWORD pid = 0;
    U born = 0;
    W path;
    bool operator<(const ProcessImage &other) const
    {
        return tie(pid, born, name, path) < tie(other.pid, other.born, other.name, other.path);
    }
};

U fileTicks(FILETIME t)
{
    return (U(t.dwHighDateTime) << 32) | t.dwLowDateTime;
}

W executablePath(HANDLE process)
{
    wchar_t path[1024];
    DWORD size = _countof(path);
    if (QueryFullProcessImageNameW(process, 0, path, &size))
        return W(path, size);
    if (GetLastError() != ERROR_INSUFFICIENT_BUFFER)
        return {};
    W longPath(32768, L'\0');
    size = DWORD(longPath.size());
    if (!QueryFullProcessImageNameW(process, 0, longPath.data(), &size))
        return {};
    longPath.resize(size);
    return longPath;
}

ProcessImage identify(HANDLE process, DWORD pid, U born)
{
    W path = executablePath(process);
    if (path.empty())
        return {};
    W name = path.substr(path.find_last_of(L"\\/") + 1);
    if (!born)
        return {move(name)};
    return {move(name), pid, born, move(path)};
}

// In-place upgrade: old rows have no process identity. Do not try to infer an
// instance from a process that happens to be running at migration time.
bool sql(const char *);
bool ensureImageSchema()
{
    if (!sql("BEGIN IMMEDIATE"))
        return false;
    auto hasColumn = [](const char *probe) {
        sqlite3_stmt *stmt = nullptr;
        bool found = sqlite3_prepare_v2(db, probe, -1, &stmt, nullptr) == SQLITE_OK;
        sqlite3_finalize(stmt);
        return found;
    };
    if (sql("CREATE TABLE IF NOT EXISTS process_image(id INTEGER PRIMARY KEY, path TEXT NOT NULL,"
            "pid INTEGER NOT NULL, born INTEGER NOT NULL, UNIQUE(path,pid,born))") &&
        (hasColumn("SELECT image_id FROM usage LIMIT 0") || sql("ALTER TABLE usage ADD COLUMN image_id INTEGER")) &&
        (hasColumn("SELECT image_id FROM snapshot LIMIT 0") ||
         sql("ALTER TABLE snapshot ADD COLUMN image_id INTEGER")) &&
        sql("COMMIT"))
        return true;
    sql("ROLLBACK");
    return false;
}

// Scoped to the writer transaction. No statement, row ID or open handle may
// survive a failed flush or a change of the storage folder.
struct ImageLookup
{
    sqlite3_stmt *lookup = nullptr;
    sqlite3_stmt *insert = nullptr;
    ~ImageLookup()
    {
        sqlite3_finalize(lookup);
        sqlite3_finalize(insert);
    }
    bool bind(sqlite3_stmt *destination, int column, const ProcessImage &image)
    {
        if (!image.pid || !image.born || image.path.empty())
            return sqlite3_bind_null(destination, column) == SQLITE_OK;

        auto step = [&](sqlite3_stmt *&stmt, const char *statement) {
            if (!stmt && sqlite3_prepare_v2(db, statement, -1, &stmt, nullptr) != SQLITE_OK)
                return SQLITE_ERROR;
            sqlite3_reset(stmt);
            if (sqlite3_bind_text16(stmt, 1, image.path.c_str(), -1, SQLITE_TRANSIENT) != SQLITE_OK ||
                sqlite3_bind_int64(stmt, 2, image.pid) != SQLITE_OK ||
                sqlite3_bind_int64(stmt, 3, image.born) != SQLITE_OK)
                return SQLITE_ERROR;
            return sqlite3_step(stmt);
        };
        sqlite3_int64 key;
        int rc = step(lookup, "SELECT id FROM process_image WHERE path=? AND pid=? AND born=?");
        if (rc == SQLITE_ROW)
        {
            key = sqlite3_column_int64(lookup, 0);
            sqlite3_reset(lookup);
        }
        else if (rc == SQLITE_DONE &&
                 step(insert, "INSERT INTO process_image(path,pid,born) VALUES(?,?,?)") == SQLITE_DONE)
            key = sqlite3_last_insert_rowid(db);
        else
            return false;
        return sqlite3_bind_int64(destination, column, key) == SQLITE_OK;
    }
};
