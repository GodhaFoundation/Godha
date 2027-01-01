// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Data;
using System.Data.Common;
using System.Globalization;
using Innvt.Framework.Contracts.Storage;

namespace Godha.Core.Services;

/// <summary>
/// Canonical ordered forward database schema catalog for <b>Godha</b> (<c>com.godha.app</c>),
/// shared across both <c>LocalSource</c> (private Framework <c>InnvtDatabaseMigrationRunner</c>)
/// and <c>OpenSource</c> (Apache-2.0 <c>InnvtContractDatabaseMigrationRunner</c>) builds.
/// </summary>
public static class GodhaDatabaseSchemaCatalog
{
    public const string ApplicationId = "com.godha.app";
    public const int CurrentSchemaVersion = 2;

    public const string V1MigrationName = "v1_arena_vault_and_connect_baseline";
    public const string V1MigrationDescription =
        "Initializes immutable Escores 10.9 & Shotokan grading ledgers, equipment safety store, FTS5 search, and Godha Connect multi-tenant tables.";

    public const string V1SchemaSql = """
        PRAGMA foreign_keys = ON;

        CREATE TABLE IF NOT EXISTS score_events_ledger (
            seq_rowid INTEGER PRIMARY KEY AUTOINCREMENT,
            event_id TEXT NOT NULL UNIQUE,
            match_id TEXT NOT NULL,
            relay_id TEXT NOT NULL,
            lane_number INTEGER NOT NULL,
            athlete_id TEXT NOT NULL,
            sequence_number INTEGER NOT NULL,
            score_tenths INTEGER NOT NULL,
            is_inner_ten INTEGER NOT NULL,
            x_um INTEGER NOT NULL,
            y_um INTEGER NOT NULL,
            source_kind INTEGER NOT NULL,
            actor_id TEXT NOT NULL,
            rule_citation TEXT,
            supersedes_event_id TEXT,
            recorded_at_utc TEXT NOT NULL,
            prev_hash_hex TEXT NOT NULL,
            entry_hash_hex TEXT NOT NULL
        );

        CREATE TRIGGER IF NOT EXISTS trg_score_ledger_no_update
        BEFORE UPDATE ON score_events_ledger
        BEGIN
            SELECT RAISE(ABORT, 'IMMUTABLE_SCORE_LEDGER: silent updates are prohibited');
        END;

        CREATE TRIGGER IF NOT EXISTS trg_score_ledger_no_delete
        BEFORE DELETE ON score_events_ledger
        BEGIN
            SELECT RAISE(ABORT, 'IMMUTABLE_SCORE_LEDGER: silent deletes are prohibited');
        END;

        CREATE TABLE IF NOT EXISTS equipment_assets (
            asset_id TEXT PRIMARY KEY,
            serial_number TEXT NOT NULL,
            display_name TEXT NOT NULL,
            category TEXT NOT NULL,
            safety_expiry_iso TEXT NOT NULL,
            calibration_note TEXT NOT NULL,
            status_code INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS exported_credentials (
            credential_id TEXT PRIMARY KEY,
            match_id TEXT NOT NULL,
            athlete_id TEXT NOT NULL,
            payload_sha256 TEXT NOT NULL,
            credential_json TEXT NOT NULL,
            exported_at_utc TEXT NOT NULL
        );

        CREATE VIRTUAL TABLE IF NOT EXISTS arena_search_fts USING fts5(
            entity_id UNINDEXED,
            entity_kind,
            title,
            details
        );

        CREATE TABLE IF NOT EXISTS connect_branches (
            tenant_id TEXT NOT NULL,
            branch_id TEXT NOT NULL,
            region_code TEXT,
            name TEXT NOT NULL,
            payload_json TEXT NOT NULL,
            PRIMARY KEY (tenant_id, branch_id)
        );

        CREATE TABLE IF NOT EXISTS connect_athletes (
            tenant_id TEXT NOT NULL,
            branch_id TEXT NOT NULL,
            athlete_id TEXT NOT NULL,
            full_name TEXT NOT NULL,
            is_minor INTEGER NOT NULL,
            display_name_mode INTEGER NOT NULL,
            current_rank_code TEXT NOT NULL,
            payload_json TEXT NOT NULL,
            PRIMARY KEY (tenant_id, branch_id, athlete_id)
        );

        CREATE TABLE IF NOT EXISTS connect_enrollments (
            tenant_id TEXT NOT NULL,
            branch_id TEXT NOT NULL,
            enrollment_id TEXT NOT NULL,
            idempotency_key TEXT NOT NULL,
            is_minor INTEGER NOT NULL,
            guardian_consent_captured INTEGER NOT NULL,
            payload_json TEXT NOT NULL,
            PRIMARY KEY (tenant_id, enrollment_id),
            UNIQUE (tenant_id, idempotency_key)
        );

        CREATE TABLE IF NOT EXISTS grading_events_ledger (
            seq_rowid INTEGER PRIMARY KEY AUTOINCREMENT,
            event_id TEXT NOT NULL UNIQUE,
            tenant_id TEXT NOT NULL,
            branch_id TEXT NOT NULL,
            grading_session_id TEXT NOT NULL,
            athlete_id TEXT NOT NULL,
            from_rank_code TEXT NOT NULL,
            to_rank_code TEXT NOT NULL,
            kihon_tenths INTEGER NOT NULL,
            kata_tenths INTEGER NOT NULL,
            kumite_tenths INTEGER NOT NULL,
            passed INTEGER NOT NULL,
            rule_pack_id TEXT NOT NULL,
            rule_pack_sha256 TEXT NOT NULL,
            examiners_json TEXT NOT NULL,
            recorded_at_utc TEXT NOT NULL,
            prev_hash_hex TEXT NOT NULL,
            entry_hash_hex TEXT NOT NULL
        );

        CREATE TRIGGER IF NOT EXISTS trg_grading_ledger_no_update
        BEFORE UPDATE ON grading_events_ledger
        BEGIN
            SELECT RAISE(ABORT, 'IMMUTABLE_GRADING_LEDGER: silent updates are prohibited');
        END;

        CREATE TRIGGER IF NOT EXISTS trg_grading_ledger_no_delete
        BEFORE DELETE ON grading_events_ledger
        BEGIN
            SELECT RAISE(ABORT, 'IMMUTABLE_GRADING_LEDGER: silent deletes are prohibited');
        END;

        CREATE TABLE IF NOT EXISTS connect_credentials (
            tenant_id TEXT NOT NULL,
            certificate_code TEXT NOT NULL,
            branch_id TEXT NOT NULL,
            athlete_id TEXT NOT NULL,
            is_revoked INTEGER NOT NULL,
            revoked_at_utc TEXT,
            bitstring_version TEXT NOT NULL,
            payload_json TEXT NOT NULL,
            PRIMARY KEY (tenant_id, certificate_code)
        );
        """;

    public const string V2MigrationName = "v2_wave35_recovery_metadata_and_ledger_indexes";
    public const string V2MigrationDescription =
        "Adds vault_recovery_metadata audit table and deterministic lookup indexes for score and grading ledgers.";

    public const string V2SchemaSql = """
        CREATE TABLE IF NOT EXISTS vault_recovery_metadata (
            meta_key TEXT PRIMARY KEY,
            meta_value TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS idx_score_ledger_match_seq
            ON score_events_ledger (match_id, seq_rowid);

        CREATE INDEX IF NOT EXISTS idx_grading_ledger_tenant_branch_seq
            ON grading_events_ledger (tenant_id, branch_id, seq_rowid);
        """;

    public static string FormatSqlCipherPassphraseKeySql(string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);
        var escaped = passphrase.Replace("'", "''", StringComparison.Ordinal);
        return $"PRAGMA key = '{escaped}';";
    }

    public static string FormatSqlCipherHexKeySql(ReadOnlySpan<byte> rawKey32)
    {
        if (rawKey32.Length != 32)
            throw new ArgumentException("SQLCipher hex key must be exactly 32 bytes (256-bit).", nameof(rawKey32));
        return $"PRAGMA key = \"x'{Convert.ToHexStringLower(rawKey32)}'\";";
    }

    public static async ValueTask<int> ProbeLegacyGodhaBaselineVersionAsync(
        DbConnection connection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using (var uvCmd = connection.CreateCommand())
        {
            uvCmd.CommandText = "PRAGMA user_version;";
            var scalar = await uvCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            var uv = scalar is null or DBNull ? 0 : Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
            if (uv > 0)
                return uv;
        }

        // Detect pre-Wave-35 Godha databases that already created score_events_ledger at user_version 0
        await using var tblCmd = connection.CreateCommand();
        tblCmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'score_events_ledger';";
        var existing = await tblCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return string.Equals(Convert.ToString(existing, CultureInfo.InvariantCulture), "score_events_ledger", StringComparison.Ordinal)
            ? 1
            : 0;
    }
}

/// <summary>
/// Pure Apache-2.0 OpenSource database migration and rekey adapter backed directly by
/// <see cref="InnvtContractDatabaseMigrationRunner"/> and <see cref="InnvtContractDatabaseRekeyCoordinator"/>,
/// guaranteeing 100% zero-loss upgrade and snapshot-rollback parity in <c>InnvtFrameworkMode=OpenSource</c>.
/// </summary>
public sealed class GodhaOssDatabaseMigrationAdapter
{
    private readonly InnvtContractDatabaseMigrationRunner _runner = new();

    public static IReadOnlyList<IInnvtContractDatabaseMigration> BuildContractMigrations() =>
        Array.AsReadOnly<IInnvtContractDatabaseMigration>(
        [
            new InnvtContractSqlMigration(
                1,
                GodhaDatabaseSchemaCatalog.V1MigrationName,
                GodhaDatabaseSchemaCatalog.V1MigrationDescription,
                GodhaDatabaseSchemaCatalog.V1SchemaSql),
            new InnvtContractSqlMigration(
                2,
                GodhaDatabaseSchemaCatalog.V2MigrationName,
                GodhaDatabaseSchemaCatalog.V2MigrationDescription,
                GodhaDatabaseSchemaCatalog.V2SchemaSql),
        ]);

    public async Task<InnvtContractDatabaseMigrationReport> MigrateAsync(
        DbConnection connection,
        string databaseFilePath,
        string? sqlCipherKeyPragmaSql = null,
        string? snapshotDirectory = null,
        IEnumerable<IInnvtContractDatabaseMigration>? migrationsOverride = null,
        string currentAppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseFilePath);

        StateChangeEventHandler? rekeyHandler = null;
        if (!string.IsNullOrWhiteSpace(sqlCipherKeyPragmaSql))
        {
            rekeyHandler = (_, args) =>
            {
                if (args.CurrentState == ConnectionState.Open)
                {
                    using var cmd = connection.CreateCommand();
                    cmd.CommandText = sqlCipherKeyPragmaSql;
                    cmd.ExecuteNonQuery();
                }
            };
            connection.StateChange += rekeyHandler;
        }

        try
        {
            var options = new InnvtContractDatabaseMigrationOptions
            {
                ApplicationId = GodhaDatabaseSchemaCatalog.ApplicationId,
                CurrentAppVersion = currentAppVersion,
                DatabaseFilePath = databaseFilePath,
                SnapshotDirectory = snapshotDirectory,
                MaxRetainedSnapshots = InnvtContractDatabaseMigrationOptions.DefaultMaxRetainedSnapshots,
                RequireIntegrityCheckBeforeAndAfter = true,
                DeleteTemporarySnapshotAfterVerifiedSuccess = true,
                LegacyBaselineVersionProbeAsync = GodhaDatabaseSchemaCatalog.ProbeLegacyGodhaBaselineVersionAsync,
            };

            return await _runner.MigrateAsync(
                connection,
                options,
                migrationsOverride ?? BuildContractMigrations(),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (rekeyHandler is not null)
                connection.StateChange -= rekeyHandler;
        }
    }

    public static Task<InnvtContractDatabaseMigrationReport> RekeyWithSnapshotProtectionAsync(
        DbConnection connection,
        string databaseFilePath,
        ReadOnlySpan<byte> newRawKey32,
        string? currentKeyPragmaSql = null,
        string? snapshotDirectory = null,
        string currentAppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var rekeySql = InnvtContractDatabaseRekeyCoordinator.FormatSqlCipherHexRekeySql(newRawKey32);
        var activeKeySql = currentKeyPragmaSql;

        StateChangeEventHandler? handler = null;
        if (!string.IsNullOrWhiteSpace(activeKeySql))
        {
            handler = (_, args) =>
            {
                if (args.CurrentState == ConnectionState.Open && !string.IsNullOrWhiteSpace(activeKeySql))
                {
                    using var cmd = connection.CreateCommand();
                    cmd.CommandText = activeKeySql;
                    cmd.ExecuteNonQuery();
                }
            };
            connection.StateChange += handler;
        }

        var options = new InnvtContractDatabaseMigrationOptions
        {
            ApplicationId = GodhaDatabaseSchemaCatalog.ApplicationId,
            CurrentAppVersion = currentAppVersion,
            DatabaseFilePath = databaseFilePath,
            SnapshotDirectory = snapshotDirectory,
            MaxRetainedSnapshots = InnvtContractDatabaseMigrationOptions.DefaultMaxRetainedSnapshots,
            RequireIntegrityCheckBeforeAndAfter = true,
            DeleteTemporarySnapshotAfterVerifiedSuccess = true,
            LegacyBaselineVersionProbeAsync = GodhaDatabaseSchemaCatalog.ProbeLegacyGodhaBaselineVersionAsync,
        };

        return ExecuteRekeyCoreAsync(connection, options, rekeySql, handler, cancellationToken);
    }

    private static async Task<InnvtContractDatabaseMigrationReport> ExecuteRekeyCoreAsync(
        DbConnection connection,
        InnvtContractDatabaseMigrationOptions options,
        string rekeySql,
        StateChangeEventHandler? handler,
        CancellationToken cancellationToken)
    {
        try
        {
            return await InnvtContractDatabaseRekeyCoordinator.RekeyWithSnapshotProtectionAsync(
                connection,
                options,
                async (conn, ct) =>
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = rekeySql;
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (handler is not null)
                connection.StateChange -= handler;
        }
    }
}
