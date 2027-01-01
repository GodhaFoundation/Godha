// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Text.Json;
using Godha.Core.Domain;
using Godha.Core.Services;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Recovery;
using Microsoft.Data.Sqlite;

namespace Godha.Infrastructure.Storage;

/// <summary>
/// Exception raised when Framework Wave 35's zero-loss migration runner refuses an unsafe database
/// transition (such as a newer-version downgrade or failed migration automatically rolled back).
/// Maps deterministically to <see cref="InnvtStartupRecoveryReason"/> for calm single-surface recovery.
/// </summary>
public sealed class GodhaVaultMigrationException : InvalidOperationException
{
    public GodhaVaultMigrationException(InnvtDatabaseMigrationReport report)
        : base(report.DiagnosticMessage ?? $"Database migration outcome: {report.Outcome}")
    {
        Report = report;
        RecommendedRecoveryReason = MapRecoveryReason(report.Outcome);
    }

    public InnvtDatabaseMigrationReport Report { get; }
    public InnvtStartupRecoveryReason RecommendedRecoveryReason { get; }

    public static InnvtStartupRecoveryReason MapRecoveryReason(InnvtMigrationOutcome outcome) => outcome switch
    {
        InnvtMigrationOutcome.DowngradeDetected => InnvtStartupRecoveryReason.DowngradeRequired,
        InnvtMigrationOutcome.RestoredPreMigrationSnapshotAfterFailure => InnvtStartupRecoveryReason.MigrationFailedRestored,
        _ => InnvtStartupRecoveryReason.ProfileCorruptOrLocked,
    };
}

/// <summary>
/// AES-256 SQLCipher encrypted local championship &amp; training-centre vault.
/// Uses Framework Wave 35 <see cref="InnvtDatabaseMigrationRunner"/>,
/// <see cref="InnvtDatabaseMigrationSnapshotGuard"/>, and <see cref="InnvtDatabaseRekeyCoordinator"/>
/// for automatic zero-loss schema upgrades with WAL checkpointing, pre/post integrity checks,
/// SHA-384 safety snapshots, and automatic rollback-and-restore on failure.
/// </summary>
public sealed class GodhaVaultStore : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly StateChangeEventHandler _keyStateChangeHandler;
    private string _activeKeyPragmaSql;
    private bool _disposed;

    private GodhaVaultStore(
        SqliteConnection connection,
        string databasePath,
        string activeKeyPragmaSql,
        StateChangeEventHandler keyStateChangeHandler,
        InnvtDatabaseMigrationReport lastMigrationReport)
    {
        _connection = connection;
        DatabasePath = databasePath;
        _activeKeyPragmaSql = activeKeyPragmaSql;
        _keyStateChangeHandler = keyStateChangeHandler;
        LastMigrationReport = lastMigrationReport;
    }

    public string DatabasePath { get; }
    public InnvtDatabaseMigrationReport LastMigrationReport { get; private set; }
    public int SchemaVersion => LastMigrationReport.FinalSchemaVersion;

    public static IReadOnlyList<IInnvtDatabaseMigration> BuildCanonicalMigrations() =>
        Array.AsReadOnly<IInnvtDatabaseMigration>(
        [
            new InnvtSqlMigration(
                1,
                GodhaDatabaseSchemaCatalog.V1MigrationName,
                GodhaDatabaseSchemaCatalog.V1MigrationDescription,
                GodhaDatabaseSchemaCatalog.V1SchemaSql),
            new InnvtSqlMigration(
                2,
                GodhaDatabaseSchemaCatalog.V2MigrationName,
                GodhaDatabaseSchemaCatalog.V2MigrationDescription,
                GodhaDatabaseSchemaCatalog.V2SchemaSql),
        ]);

    public static GodhaVaultStore OpenEncrypted(
        string databasePath,
        string passphrase,
        string? snapshotDirectory = null,
        IEnumerable<IInnvtDatabaseMigration>? additionalMigrations = null,
        IInnvtBackupEncryptionHook? backupEncryptionHook = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);
        var keyPragmaSql = GodhaDatabaseSchemaCatalog.FormatSqlCipherPassphraseKeySql(passphrase);
        return OpenEncryptedCore(databasePath, keyPragmaSql, snapshotDirectory, additionalMigrations, backupEncryptionHook);
    }

    public static GodhaVaultStore OpenEncryptedWithRawKey(
        string databasePath,
        ReadOnlySpan<byte> rawKey32,
        string? snapshotDirectory = null,
        IEnumerable<IInnvtDatabaseMigration>? additionalMigrations = null,
        IInnvtBackupEncryptionHook? backupEncryptionHook = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var keyPragmaSql = GodhaDatabaseSchemaCatalog.FormatSqlCipherHexKeySql(rawKey32);
        return OpenEncryptedCore(databasePath, keyPragmaSql, snapshotDirectory, additionalMigrations, backupEncryptionHook);
    }

    private static GodhaVaultStore OpenEncryptedCore(
        string databasePath,
        string initialKeyPragmaSql,
        string? snapshotDirectory,
        IEnumerable<IInnvtDatabaseMigration>? additionalMigrations,
        IInnvtBackupEncryptionHook? backupEncryptionHook)
    {
        GodhaSqlCipherRuntime.EnsureInitialized();

        var fullPath = Path.GetFullPath(databasePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();

        var conn = new SqliteConnection(connStr);
        var activeKeySql = initialKeyPragmaSql;
        GodhaVaultStore? storeRef = null;

        // Re-apply SQLCipher PRAGMA key automatically whenever Wave 35 snapshot guard closes & reopens the connection
        StateChangeEventHandler stateChangeHandler = (_, args) =>
        {
            if (args.CurrentState != ConnectionState.Open)
                return;

            var keySql = storeRef is not null ? storeRef._activeKeyPragmaSql : activeKeySql;
            using var keyCmd = conn.CreateCommand();
            keyCmd.CommandText = keySql;
            keyCmd.ExecuteNonQuery();

            using var fkCmd = conn.CreateCommand();
            fkCmd.CommandText = "PRAGMA foreign_keys = ON;";
            fkCmd.ExecuteNonQuery();
        };
        conn.StateChange += stateChangeHandler;

        try
        {
            conn.Open();

            // Force SQLCipher header decryption / validation immediately so wrong passphrases throw SqliteException
            using (var verifyCmd = conn.CreateCommand())
            {
                verifyCmd.CommandText = "SELECT count(*) FROM sqlite_master;";
                _ = verifyCmd.ExecuteScalar();
            }

            var migrations = additionalMigrations is null
                ? BuildCanonicalMigrations()
                : BuildCanonicalMigrations().Concat(additionalMigrations).ToArray();

            var options = new InnvtDatabaseMigrationOptions
            {
                ApplicationId = GodhaDatabaseSchemaCatalog.ApplicationId,
                CurrentAppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseFilePath = fullPath,
                SnapshotDirectory = snapshotDirectory,
                MaxRetainedSnapshots = InnvtDatabaseMigrationOptions.DefaultMaxRetainedSnapshots,
                RequireIntegrityCheckBeforeAndAfter = true,
                DeleteTemporarySnapshotAfterVerifiedSuccess = true,
                LegacyBaselineVersionProbeAsync = GodhaDatabaseSchemaCatalog.ProbeLegacyGodhaBaselineVersionAsync,
                PrepareDatabaseFileReplacementAsync = _ =>
                {
                    SqliteConnection.ClearPool(conn);
                    return ValueTask.CompletedTask;
                },
                BackupEncryptionHook = backupEncryptionHook,
            };

            var runner = new InnvtDatabaseMigrationRunner();
            var report = runner.MigrateAsync(conn, options, migrations).GetAwaiter().GetResult();

            if (report.Outcome is not (InnvtMigrationOutcome.UpToDate or InnvtMigrationOutcome.Migrated))
            {
                throw new GodhaVaultMigrationException(report);
            }

            if (conn.State != ConnectionState.Open)
                conn.Open();

            storeRef = new GodhaVaultStore(conn, fullPath, activeKeySql, stateChangeHandler, report);
            return storeRef;
        }
        catch
        {
            conn.StateChange -= stateChangeHandler;
            conn.Dispose();
            throw;
        }
    }

    public async Task<InnvtDatabaseMigrationReport> RekeyEncryptedAsync(
        ReadOnlyMemory<byte> newRawKey32,
        string? snapshotDirectory = null,
        IInnvtBackupEncryptionHook? backupEncryptionHook = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var rekeySql = InnvtDatabaseRekeyCoordinator.FormatSqlCipherHexRekeySql(newRawKey32.Span);
        var nextKeyPragmaSql = GodhaDatabaseSchemaCatalog.FormatSqlCipherHexKeySql(newRawKey32.Span);
        var previousKeyPragmaSql = _activeKeyPragmaSql;

        var options = new InnvtDatabaseMigrationOptions
        {
            ApplicationId = GodhaDatabaseSchemaCatalog.ApplicationId,
            CurrentAppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
            DatabaseFilePath = DatabasePath,
            SnapshotDirectory = snapshotDirectory,
            MaxRetainedSnapshots = InnvtDatabaseMigrationOptions.DefaultMaxRetainedSnapshots,
            RequireIntegrityCheckBeforeAndAfter = true,
            DeleteTemporarySnapshotAfterVerifiedSuccess = true,
            LegacyBaselineVersionProbeAsync = GodhaDatabaseSchemaCatalog.ProbeLegacyGodhaBaselineVersionAsync,
            PrepareDatabaseFileReplacementAsync = _ =>
            {
                SqliteConnection.ClearPool(_connection);
                return ValueTask.CompletedTask;
            },
            BackupEncryptionHook = backupEncryptionHook,
        };

        var report = await InnvtDatabaseRekeyCoordinator.RekeyWithSnapshotProtectionAsync(
            _connection,
            options,
            async (conn, ct) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = rekeySql;
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                _activeKeyPragmaSql = nextKeyPragmaSql;
            },
            cancellationToken).ConfigureAwait(false);

        if (report.Outcome is not (InnvtMigrationOutcome.UpToDate or InnvtMigrationOutcome.Migrated))
        {
            _activeKeyPragmaSql = previousKeyPragmaSql;
        }

        LastMigrationReport = report;
        return report;
    }

    public void SetRecoveryMetadata(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO vault_recovery_metadata (meta_key, meta_value, updated_at_utc)
            VALUES ($k, $v, $ts);
            """;
        cmd.Parameters.AddWithValue("$k", key.Trim());
        cmd.Parameters.AddWithValue("$v", value);
        cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public string? ReadRecoveryMetadata(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT meta_value FROM vault_recovery_metadata WHERE meta_key = $k;";
        cmd.Parameters.AddWithValue("$k", key.Trim());
        return cmd.ExecuteScalar() as string;
    }

    public void AppendScoreEvent(ScoreLedgerEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO score_events_ledger (
                event_id, match_id, relay_id, lane_number, athlete_id, sequence_number,
                score_tenths, is_inner_ten, x_um, y_um, source_kind, actor_id,
                rule_citation, supersedes_event_id, recorded_at_utc, prev_hash_hex, entry_hash_hex
            ) VALUES (
                $event_id, $match_id, $relay_id, $lane_number, $athlete_id, $sequence_number,
                $score_tenths, $is_inner_ten, $x_um, $y_um, $source_kind, $actor_id,
                $rule_citation, $supersedes_event_id, $recorded_at_utc, $prev_hash_hex, $entry_hash_hex
            );
            """;
        cmd.Parameters.AddWithValue("$event_id", ev.EventId);
        cmd.Parameters.AddWithValue("$match_id", ev.MatchId);
        cmd.Parameters.AddWithValue("$relay_id", ev.RelayId);
        cmd.Parameters.AddWithValue("$lane_number", ev.LaneNumber);
        cmd.Parameters.AddWithValue("$athlete_id", ev.AthleteId);
        cmd.Parameters.AddWithValue("$sequence_number", ev.SequenceNumber);
        cmd.Parameters.AddWithValue("$score_tenths", ev.ScoreTenths);
        cmd.Parameters.AddWithValue("$is_inner_ten", ev.IsInnerTen ? 1 : 0);
        cmd.Parameters.AddWithValue("$x_um", ev.XMicrometers);
        cmd.Parameters.AddWithValue("$y_um", ev.YMicrometers);
        cmd.Parameters.AddWithValue("$source_kind", (int)ev.SourceKind);
        cmd.Parameters.AddWithValue("$actor_id", ev.ActorId);
        cmd.Parameters.AddWithValue("$rule_citation", (object?)ev.RuleCitation ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$supersedes_event_id", (object?)ev.SupersedesEventId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$recorded_at_utc", ev.RecordedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$prev_hash_hex", ev.PrevHashHex);
        cmd.Parameters.AddWithValue("$entry_hash_hex", ev.EntryHashHex);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<ScoreLedgerEvent> ReadMatchLedger(string matchId)
    {
        var list = new List<ScoreLedgerEvent>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT event_id, match_id, relay_id, lane_number, athlete_id, sequence_number,
                   score_tenths, is_inner_ten, x_um, y_um, source_kind, actor_id,
                   rule_citation, supersedes_event_id, recorded_at_utc, prev_hash_hex, entry_hash_hex
            FROM score_events_ledger
            WHERE match_id = $match_id
            ORDER BY seq_rowid ASC;
            """;
        cmd.Parameters.AddWithValue("$match_id", matchId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new ScoreLedgerEvent(
                EventId: reader.GetString(0),
                MatchId: reader.GetString(1),
                RelayId: reader.GetString(2),
                LaneNumber: reader.GetInt32(3),
                AthleteId: reader.GetString(4),
                SequenceNumber: reader.GetInt32(5),
                ScoreTenths: reader.GetInt32(6),
                IsInnerTen: reader.GetInt32(7) == 1,
                XMicrometers: reader.GetInt32(8),
                YMicrometers: reader.GetInt32(9),
                SourceKind: (ScoreEventSourceKind)reader.GetInt32(10),
                ActorId: reader.GetString(11),
                RuleCitation: reader.IsDBNull(12) ? null : reader.GetString(12),
                SupersedesEventId: reader.IsDBNull(13) ? null : reader.GetString(13),
                RecordedAtUtc: DateTimeOffset.Parse(reader.GetString(14), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                PrevHashHex: reader.GetString(15),
                EntryHashHex: reader.GetString(16)));
        }
        return list;
    }

    public LedgerVerificationResult VerifyPersistedMatchLedger(string matchId) =>
        EscoresChampionshipEngine.VerifyChain(ReadMatchLedger(matchId));

    public void SaveEquipmentAsset(EquipmentAssetRecord asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO equipment_assets (
                asset_id, serial_number, display_name, category, safety_expiry_iso, calibration_note, status_code
            ) VALUES (
                $id, $serial, $name, $cat, $exp, $note, $status
            );
            """;
        cmd.Parameters.AddWithValue("$id", asset.AssetId);
        cmd.Parameters.AddWithValue("$serial", asset.SerialNumber);
        cmd.Parameters.AddWithValue("$name", asset.DisplayName);
        cmd.Parameters.AddWithValue("$cat", asset.Category);
        cmd.Parameters.AddWithValue("$exp", asset.SafetyOrHydroTestExpiry.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$note", asset.CalibrationNote);
        cmd.Parameters.AddWithValue("$status", (int)asset.Status);
        cmd.ExecuteNonQuery();

        IndexSearchEntry(asset.AssetId, "equipment", asset.DisplayName, $"{asset.SerialNumber} {asset.CalibrationNote}");
    }

    public void SaveExportedCredential(string credentialId, string matchId, string athleteId, string payloadSha256, string credentialJson)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO exported_credentials (
                credential_id, match_id, athlete_id, payload_sha256, credential_json, exported_at_utc
            ) VALUES ($cid, $mid, $aid, $sha, $json, $ts);
            """;
        cmd.Parameters.AddWithValue("$cid", credentialId);
        cmd.Parameters.AddWithValue("$mid", matchId);
        cmd.Parameters.AddWithValue("$aid", athleteId);
        cmd.Parameters.AddWithValue("$sha", payloadSha256);
        cmd.Parameters.AddWithValue("$json", credentialJson);
        cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public void IndexSearchEntry(string entityId, string entityKind, string title, string details)
    {
        using var del = _connection.CreateCommand();
        del.CommandText = "DELETE FROM arena_search_fts WHERE entity_id = $id;";
        del.Parameters.AddWithValue("$id", entityId);
        del.ExecuteNonQuery();

        using var ins = _connection.CreateCommand();
        ins.CommandText = "INSERT INTO arena_search_fts (entity_id, entity_kind, title, details) VALUES ($id, $kind, $title, $details);";
        ins.Parameters.AddWithValue("$id", entityId);
        ins.Parameters.AddWithValue("$kind", entityKind);
        ins.Parameters.AddWithValue("$title", title);
        ins.Parameters.AddWithValue("$details", details);
        ins.ExecuteNonQuery();
    }

    public IReadOnlyList<(string EntityId, string EntityKind, string Title)> SearchArenaFts(string query, int limit = 20)
    {
        var results = new List<(string, string, string)>();
        if (string.IsNullOrWhiteSpace(query))
            return results;

        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT entity_id, entity_kind, title FROM arena_search_fts WHERE arena_search_fts MATCH $q LIMIT $lim;";
        cmd.Parameters.AddWithValue("$q", query.Trim());
        cmd.Parameters.AddWithValue("$lim", Math.Clamp(limit, 1, 100));
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            results.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        return results;
    }

    /// <summary>
    /// Diagnostic helper exclusively for verifying the database-level immutability trigger in negative tests.
    /// </summary>
    public void ExecuteRawSqlForIntegrityTest(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public void SaveTenantBranch(TenantBranchRecord branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO connect_branches (tenant_id, branch_id, region_code, name, payload_json)
            VALUES ($tid, $bid, $reg, $name, $json);
            """;
        cmd.Parameters.AddWithValue("$tid", branch.TenantId);
        cmd.Parameters.AddWithValue("$bid", branch.BranchId);
        cmd.Parameters.AddWithValue("$reg", (object?)branch.RegionCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$name", branch.Name);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(branch));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<TenantBranchRecord> ReadTenantBranches(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        var list = new List<TenantBranchRecord>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM connect_branches WHERE tenant_id = $tid ORDER BY branch_id ASC;";
        cmd.Parameters.AddWithValue("$tid", tenantId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var rec = JsonSerializer.Deserialize<TenantBranchRecord>(reader.GetString(0));
            if (rec is not null) list.Add(rec);
        }
        return list;
    }

    public void SaveTenantAthlete(TenantAthleteRecord athlete)
    {
        ArgumentNullException.ThrowIfNull(athlete);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO connect_athletes (
                tenant_id, branch_id, athlete_id, full_name, is_minor, display_name_mode, current_rank_code, payload_json
            ) VALUES (
                $tid, $bid, $aid, $name, $minor, $mode, $rank, $json
            );
            """;
        cmd.Parameters.AddWithValue("$tid", athlete.TenantId);
        cmd.Parameters.AddWithValue("$bid", athlete.BranchId);
        cmd.Parameters.AddWithValue("$aid", athlete.AthleteId);
        cmd.Parameters.AddWithValue("$name", athlete.FullName);
        cmd.Parameters.AddWithValue("$minor", athlete.IsMinor ? 1 : 0);
        cmd.Parameters.AddWithValue("$mode", (int)athlete.ResolveEffectiveDisplayMode());
        cmd.Parameters.AddWithValue("$rank", athlete.CurrentRankCode);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(athlete));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<TenantAthleteRecord> ReadTenantAthletes(string tenantId, string branchId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchId);
        var list = new List<TenantAthleteRecord>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM connect_athletes WHERE tenant_id = $tid AND branch_id = $bid ORDER BY athlete_id ASC;";
        cmd.Parameters.AddWithValue("$tid", tenantId);
        cmd.Parameters.AddWithValue("$bid", branchId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var rec = JsonSerializer.Deserialize<TenantAthleteRecord>(reader.GetString(0));
            if (rec is not null) list.Add(rec);
        }
        return list;
    }

    public void SaveConnectEnrollment(EnrollmentIntakeRecord enrollment)
    {
        ArgumentNullException.ThrowIfNull(enrollment);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO connect_enrollments (
                tenant_id, branch_id, enrollment_id, idempotency_key, is_minor, guardian_consent_captured, payload_json
            ) VALUES ($tid, $bid, $eid, $ikey, $minor, $guard, $json);
            """;
        cmd.Parameters.AddWithValue("$tid", enrollment.TenantId);
        cmd.Parameters.AddWithValue("$bid", enrollment.BranchId);
        cmd.Parameters.AddWithValue("$eid", enrollment.EnrollmentId);
        cmd.Parameters.AddWithValue("$ikey", enrollment.IdempotencyKey);
        cmd.Parameters.AddWithValue("$minor", enrollment.IsMinor ? 1 : 0);
        cmd.Parameters.AddWithValue("$guard", enrollment.GuardianConsentCaptured ? 1 : 0);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(enrollment));
        cmd.ExecuteNonQuery();
    }

    public void AppendGradingEvent(GradingLedgerEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO grading_events_ledger (
                event_id, tenant_id, branch_id, grading_session_id, athlete_id,
                from_rank_code, to_rank_code, kihon_tenths, kata_tenths, kumite_tenths,
                passed, rule_pack_id, rule_pack_sha256, examiners_json, recorded_at_utc,
                prev_hash_hex, entry_hash_hex
            ) VALUES (
                $event_id, $tenant_id, $branch_id, $session_id, $athlete_id,
                $from_rank, $to_rank, $kihon, $kata, $kumite,
                $passed, $pack_id, $pack_sha, $examiners, $ts,
                $prev_hash, $entry_hash
            );
            """;
        cmd.Parameters.AddWithValue("$event_id", ev.EventId);
        cmd.Parameters.AddWithValue("$tenant_id", ev.TenantId);
        cmd.Parameters.AddWithValue("$branch_id", ev.BranchId);
        cmd.Parameters.AddWithValue("$session_id", ev.GradingSessionId);
        cmd.Parameters.AddWithValue("$athlete_id", ev.AthleteId);
        cmd.Parameters.AddWithValue("$from_rank", ev.FromRankCode);
        cmd.Parameters.AddWithValue("$to_rank", ev.ToRankCode);
        cmd.Parameters.AddWithValue("$kihon", ev.KihonTenths);
        cmd.Parameters.AddWithValue("$kata", ev.KataTenths);
        cmd.Parameters.AddWithValue("$kumite", ev.KumiteTenths);
        cmd.Parameters.AddWithValue("$passed", ev.Passed ? 1 : 0);
        cmd.Parameters.AddWithValue("$pack_id", ev.RulePackId);
        cmd.Parameters.AddWithValue("$pack_sha", ev.RulePackSha256Hex);
        cmd.Parameters.AddWithValue("$examiners", JsonSerializer.Serialize(ev.ExaminerSignatures));
        cmd.Parameters.AddWithValue("$ts", ev.RecordedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$prev_hash", ev.PrevHashHex);
        cmd.Parameters.AddWithValue("$entry_hash", ev.EntryHashHex);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<GradingLedgerEvent> ReadTenantGradingLedger(string tenantId, string? branchId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        var list = new List<GradingLedgerEvent>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = branchId is null
            ? """
              SELECT event_id, tenant_id, branch_id, grading_session_id, athlete_id,
                     from_rank_code, to_rank_code, kihon_tenths, kata_tenths, kumite_tenths,
                     passed, rule_pack_id, rule_pack_sha256, examiners_json, recorded_at_utc,
                     prev_hash_hex, entry_hash_hex
              FROM grading_events_ledger
              WHERE tenant_id = $tid
              ORDER BY seq_rowid ASC;
              """
            : """
              SELECT event_id, tenant_id, branch_id, grading_session_id, athlete_id,
                     from_rank_code, to_rank_code, kihon_tenths, kata_tenths, kumite_tenths,
                     passed, rule_pack_id, rule_pack_sha256, examiners_json, recorded_at_utc,
                     prev_hash_hex, entry_hash_hex
              FROM grading_events_ledger
              WHERE tenant_id = $tid AND branch_id = $bid
              ORDER BY seq_rowid ASC;
              """;
        cmd.Parameters.AddWithValue("$tid", tenantId);
        if (branchId is not null)
            cmd.Parameters.AddWithValue("$bid", branchId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var sigs = JsonSerializer.Deserialize<ImmutableArray<OfficerSignature>>(reader.GetString(13));
            list.Add(new GradingLedgerEvent(
                EventId: reader.GetString(0),
                TenantId: reader.GetString(1),
                BranchId: reader.GetString(2),
                GradingSessionId: reader.GetString(3),
                AthleteId: reader.GetString(4),
                FromRankCode: reader.GetString(5),
                ToRankCode: reader.GetString(6),
                KihonTenths: reader.GetInt32(7),
                KataTenths: reader.GetInt32(8),
                KumiteTenths: reader.GetInt32(9),
                Passed: reader.GetInt32(10) == 1,
                RulePackId: reader.GetString(11),
                RulePackSha256Hex: reader.GetString(12),
                ExaminerSignatures: sigs.IsDefault ? [] : sigs,
                RecordedAtUtc: DateTimeOffset.Parse(reader.GetString(14), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                PrevHashHex: reader.GetString(15),
                EntryHashHex: reader.GetString(16)));
        }
        return list;
    }

    public LedgerVerificationResult VerifyPersistedGradingLedger(string tenantId) =>
        ShotokanKarateEngine.VerifyGradingChain(ReadTenantGradingLedger(tenantId));

    public void SaveConnectCredential(RatifiedBeltCredentialRecord credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO connect_credentials (
                tenant_id, certificate_code, branch_id, athlete_id, is_revoked, revoked_at_utc, bitstring_version, payload_json
            ) VALUES ($tid, $code, $bid, $aid, $rev, $rev_ts, $bsv, $json);
            """;
        cmd.Parameters.AddWithValue("$tid", credential.TenantId);
        cmd.Parameters.AddWithValue("$code", credential.CertificateCode);
        cmd.Parameters.AddWithValue("$bid", credential.BranchId);
        cmd.Parameters.AddWithValue("$aid", credential.AthleteId);
        cmd.Parameters.AddWithValue("$rev", credential.RevokedAtUtc is not null ? 1 : 0);
        cmd.Parameters.AddWithValue("$rev_ts", credential.RevokedAtUtc is { } rt ? rt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("$bsv", credential.BitstringStatusListVersion);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(credential));
        cmd.ExecuteNonQuery();
    }

    public RatifiedBeltCredentialRecord? ReadConnectCredentialByExactCode(string tenantId, string certificateCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(certificateCode);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM connect_credentials WHERE tenant_id = $tid AND certificate_code = $code;";
        cmd.Parameters.AddWithValue("$tid", tenantId);
        cmd.Parameters.AddWithValue("$code", certificateCode);
        var json = cmd.ExecuteScalar() as string;
        return json is null ? null : JsonSerializer.Deserialize<RatifiedBeltCredentialRecord>(json);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _connection.StateChange -= _keyStateChangeHandler;
        _connection.Dispose();
        _disposed = true;
    }
}
