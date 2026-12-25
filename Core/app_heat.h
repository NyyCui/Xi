#pragma once
#include <array>
#include <tuple>

// Owned by the collector thread. Only daily frequency buckets, independent of
// window, process instance and launch time. Paths are interned once in SQLite.
namespace appheat
{
using Hits = array<unsigned, 256>;
map<tuple<int, W, W>, Hits> pending;

bool schema()
{
    return sql("CREATE TABLE IF NOT EXISTS app_key_source("
               "id INTEGER PRIMARY KEY,app TEXT NOT NULL COLLATE NOCASE,path TEXT NOT NULL COLLATE NOCASE,"
               "UNIQUE(app,path));"
               "CREATE TABLE IF NOT EXISTS app_keys("
               "day TEXT NOT NULL,source_id INTEGER NOT NULL,v INTEGER NOT NULL,n INTEGER NOT NULL,"
               "PRIMARY KEY(day,source_id,v)) WITHOUT ROWID;"
               "CREATE INDEX IF NOT EXISTS app_keys_source ON app_keys(source_id,day);");
}

// The existing usage transaction owns COMMIT/ROLLBACK. Bind paths only for
// active sources. A failed flush never retains IDs from its rolled-back rows.
bool write()
{
    if (pending.empty())
        return true;
    struct Statements
    {
        sqlite3_stmt *lookup{}, *insert{}, *update{};
        ~Statements()
        {
            sqlite3_finalize(lookup);
            sqlite3_finalize(insert);
            sqlite3_finalize(update);
        }
    } q;
    if (sqlite3_prepare_v2(db, "SELECT id FROM app_key_source WHERE app=? AND path=?", -1, &q.lookup, nullptr) ||
        sqlite3_prepare_v2(db, "INSERT INTO app_key_source(app,path) VALUES(?,?)", -1, &q.insert, nullptr) ||
        sqlite3_prepare_v2(db, "INSERT INTO app_keys(day,source_id,v,n) VALUES(?,?,?,?) "
                               "ON CONFLICT(day,source_id,v) DO UPDATE SET n=n+excluded.n",
                           -1, &q.update, nullptr))
        return false;
    for (const auto &[source, hits] : pending)
    {
        const auto &[day, name, path] = source;
        auto step = [&](sqlite3_stmt *stmt) {
            if (sqlite3_reset(stmt) || sqlite3_bind_text16(stmt, 1, name.c_str(), -1, SQLITE_STATIC) ||
                sqlite3_bind_text16(stmt, 2, path.c_str(), -1, SQLITE_STATIC))
                return SQLITE_ERROR;
            return sqlite3_step(stmt);
        };
        int result = step(q.lookup);
        sqlite3_int64 id;
        if (result == SQLITE_ROW)
        {
            id = sqlite3_column_int64(q.lookup, 0);
            sqlite3_reset(q.lookup);
        }
        else if (result == SQLITE_DONE && step(q.insert) == SQLITE_DONE)
            id = sqlite3_last_insert_rowid(db);
        else
            return false;

        char date[32];
        sprintf_s(date, "%04d-%02d-%02d", day / 10000, day / 100 % 100, day % 100);
        if (sqlite3_bind_text(q.update, 1, date, -1, SQLITE_TRANSIENT) || sqlite3_bind_int64(q.update, 2, id))
            return false;
        for (int v = 0; v < 255; ++v)
        {
            if (!hits[v])
                continue;
            if (sqlite3_bind_int(q.update, 3, v) || sqlite3_bind_int64(q.update, 4, hits[v]) ||
                sqlite3_step(q.update) != SQLITE_DONE || sqlite3_reset(q.update))
                return false;
        }
    }
    return true;
}
} // namespace appheat
