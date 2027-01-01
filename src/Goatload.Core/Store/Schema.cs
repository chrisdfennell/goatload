using Microsoft.Data.Sqlite;

namespace Goatload.Core.Store;

public static class Schema
{
    public const int Current = 5;

    public static void Migrate(SqliteConnection c)
    {
        Exec(c, "PRAGMA journal_mode=WAL");
        var version = Convert.ToInt32(Scalar(c, "PRAGMA user_version"));
        if (version < 1)
        {
            using var tx = c.BeginTransaction();
            Exec(c, """
                CREATE TABLE downloads(
                    id INTEGER PRIMARY KEY,
                    kind TEXT NOT NULL,
                    url TEXT NOT NULL,
                    final_url TEXT,
                    page_url TEXT,
                    file_name TEXT NOT NULL,
                    dir TEXT NOT NULL,
                    category TEXT NOT NULL,
                    status TEXT NOT NULL,
                    total_bytes INTEGER,
                    done_bytes INTEGER NOT NULL DEFAULT 0,
                    is_private INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL,
                    finished_at TEXT,
                    error TEXT,
                    headers BLOB)
                """, tx);
            Exec(c, "PRAGMA user_version = 1", tx);
            tx.Commit();
        }
        if (version < 2)
        {
            using var tx = c.BeginTransaction();
            Exec(c, "ALTER TABLE downloads ADD COLUMN streams_json TEXT", tx);
            Exec(c, "ALTER TABLE downloads ADD COLUMN quality_height INTEGER", tx);
            Exec(c, "PRAGMA user_version = 2", tx);
            tx.Commit();
        }
        if (version < 3)
        {
            using var tx = c.BeginTransaction();
            Exec(c, "ALTER TABLE downloads ADD COLUMN info_hash TEXT", tx);
            Exec(c, "ALTER TABLE downloads ADD COLUMN torrent_file TEXT", tx);
            Exec(c, "ALTER TABLE downloads ADD COLUMN selected_files TEXT", tx);
            Exec(c, "ALTER TABLE downloads ADD COLUMN uploaded_bytes INTEGER NOT NULL DEFAULT 0", tx);
            Exec(c, "PRAGMA user_version = 3", tx);
            tx.Commit();
        }
        if (version < 4)
        {
            using var tx = c.BeginTransaction();
            Exec(c, "ALTER TABLE downloads ADD COLUMN sealed BLOB", tx);
            Exec(c, "PRAGMA user_version = 4", tx);
            tx.Commit();
        }
        if (version < 5)
        {
            using var tx = c.BeginTransaction();
            Exec(c, "ALTER TABLE downloads ADD COLUMN keep_name INTEGER NOT NULL DEFAULT 0", tx);
            Exec(c, "PRAGMA user_version = 5", tx);
            tx.Commit();
        }
    }

    private static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
