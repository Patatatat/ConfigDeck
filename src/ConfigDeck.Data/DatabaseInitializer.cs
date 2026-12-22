namespace ConfigDeck.Data;

public sealed class DatabaseInitializer
{
    private const int CurrentSchemaVersion = 1;
    private readonly SqliteConnectionFactory _connectionFactory;

    public DatabaseInitializer(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version INTEGER PRIMARY KEY,
                applied_at_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS games (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                install_directory TEXT NOT NULL DEFAULT '',
                icon_path TEXT NULL,
                notes TEXT NOT NULL DEFAULT '',
                active_profile_id TEXT NULL,
                created_at_utc TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS game_config_files (
                id TEXT PRIMARY KEY,
                game_id TEXT NOT NULL,
                label TEXT NOT NULL,
                file_path TEXT NOT NULL,
                format INTEGER NOT NULL DEFAULT 0,
                is_required INTEGER NOT NULL DEFAULT 1,
                last_applied_hash TEXT NULL,
                last_seen_hash TEXT NULL,
                created_at_utc TEXT NOT NULL,
                FOREIGN KEY (game_id) REFERENCES games(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_game_config_files_game_id ON game_config_files(game_id);

            CREATE TABLE IF NOT EXISTS profiles (
                id TEXT PRIMARY KEY,
                game_id TEXT NOT NULL,
                name TEXT NOT NULL,
                description TEXT NOT NULL DEFAULT '',
                category TEXT NOT NULL DEFAULT 'Custom',
                created_at_utc TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL,
                UNIQUE (game_id, name),
                FOREIGN KEY (game_id) REFERENCES games(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_profiles_game_id ON profiles(game_id);

            CREATE TABLE IF NOT EXISTS profile_file_snapshots (
                id TEXT PRIMARY KEY,
                profile_id TEXT NOT NULL,
                config_file_id TEXT NOT NULL,
                format INTEGER NOT NULL DEFAULT 6,
                content TEXT NOT NULL DEFAULT '',
                content_hash TEXT NOT NULL DEFAULT '',
                updated_at_utc TEXT NOT NULL,
                UNIQUE (profile_id, config_file_id),
                FOREIGN KEY (profile_id) REFERENCES profiles(id) ON DELETE CASCADE,
                FOREIGN KEY (config_file_id) REFERENCES game_config_files(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_snapshots_profile_id ON profile_file_snapshots(profile_id);

            -- Intentionally NO foreign key cascade from games so removing a game from
            -- ConfigDeck never destroys backup history.
            CREATE TABLE IF NOT EXISTS backups (
                id TEXT PRIMARY KEY,
                game_id TEXT NOT NULL,
                game_name TEXT NOT NULL,
                profile_id TEXT NULL,
                profile_name TEXT NULL,
                trigger_type INTEGER NOT NULL,
                backup_directory TEXT NOT NULL,
                notes TEXT NOT NULL DEFAULT '',
                created_at_utc TEXT NOT NULL,
                file_count INTEGER NOT NULL DEFAULT 0,
                total_size_bytes INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX IF NOT EXISTS idx_backups_game_id ON backups(game_id);
            CREATE INDEX IF NOT EXISTS idx_backups_created_at ON backups(created_at_utc DESC);

            CREATE TABLE IF NOT EXISTS backup_files (
                id TEXT PRIMARY KEY,
                backup_id TEXT NOT NULL,
                config_file_id TEXT NOT NULL,
                label TEXT NOT NULL,
                original_file_path TEXT NOT NULL,
                backup_relative_path TEXT NOT NULL,
                sha256_hash TEXT NOT NULL DEFAULT '',
                size_bytes INTEGER NOT NULL DEFAULT 0,
                existed_on_disk INTEGER NOT NULL DEFAULT 1,
                FOREIGN KEY (backup_id) REFERENCES backups(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS idx_backup_files_backup_id ON backup_files(backup_id);

            CREATE TABLE IF NOT EXISTS activity_logs (
                id TEXT PRIMARY KEY,
                game_id TEXT NULL,
                game_name TEXT NOT NULL DEFAULT '',
                profile_name TEXT NULL,
                action TEXT NOT NULL,
                details TEXT NOT NULL DEFAULT '',
                severity INTEGER NOT NULL DEFAULT 0,
                created_at_utc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_activity_created_at ON activity_logs(created_at_utc DESC);

            CREATE TABLE IF NOT EXISTS app_settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await using var verCmd = conn.CreateCommand();
        verCmd.Transaction = tx;
        verCmd.CommandText = "INSERT OR IGNORE INTO schema_migrations (version, applied_at_utc) VALUES ($ver, $ts);";
        verCmd.Parameters.AddWithValue("$ver", CurrentSchemaVersion);
        verCmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
        await verCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
