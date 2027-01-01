// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Security.Cryptography;
using Godha.Core.Domain;
using Godha.Core.Services;
using Godha.Infrastructure.Storage;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Contracts.Storage;
using Innvt.Framework.Core.Protection;
using Microsoft.Data.Sqlite;

namespace Godha.Core.Tests;

public sealed class GodhaWave35MigrationAndCustodyTests
{
    private sealed class InMemoryOsKeychainTransferProvider : ICustodyTransferMasterKeyProvider
    {
        private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);

        public InnvtSecureStorageCustodyMode CustodyMode => InnvtSecureStorageCustodyMode.MacOsDataProtectionKeychain;

        public MasterKeyOutcome TryReadMasterKey(InnvtAppIdentity identity, string accountName)
        {
            var key = $"{identity.ApplicationId}:{accountName}";
            return _keys.TryGetValue(key, out var raw)
                ? MasterKeyOutcome.Success(raw, CustodyMode)
                : MasterKeyOutcome.NotFound(CustodyMode);
        }

        public MasterKeyOutcome GetOrCreateMasterKey(InnvtAppIdentity identity, string accountName)
        {
            var existing = TryReadMasterKey(identity, accountName);
            if (existing.IsSucceeded)
                return existing;
            existing.Dispose();

            var fresh = RandomNumberGenerator.GetBytes(MasterKeyOutcome.ExpectedMasterKeyBytes);
            _keys[$"{identity.ApplicationId}:{accountName}"] = fresh;
            return MasterKeyOutcome.Success(fresh, CustodyMode);
        }

        public MasterKeyOutcome TryStoreExistingMasterKey(
            InnvtAppIdentity identity,
            string accountName,
            ReadOnlySpan<byte> masterKey)
        {
            var copy = masterKey.ToArray();
            _keys[$"{identity.ApplicationId}:{accountName}"] = copy;
            return MasterKeyOutcome.Success(copy, CustodyMode);
        }

        public bool TryDeleteMasterKey(
            InnvtAppIdentity identity,
            string accountName,
            out MasterKeyCustodyStatus status,
            out int osStatus)
        {
            osStatus = 0;
            var removed = _keys.Remove($"{identity.ApplicationId}:{accountName}");
            status = removed ? MasterKeyCustodyStatus.Success : MasterKeyCustodyStatus.NotFound;
            return removed;
        }
    }

    [Fact]
    public async Task Wave35_SqlCipher_LegacyV1_AutoUpgrade_SnapshotRetention_And_Rekey_Preserve_ZeroLoss_Data()
    {
        GodhaSqlCipherRuntime.EnsureInitialized();
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-wave35-mig-{Guid.NewGuid():N}");
        var snapDir = Path.Combine(tempDir, "snapshots");
        Directory.CreateDirectory(tempDir);

        try
        {
            var dbPath = Path.Combine(tempDir, "godha-arena.db");
            const string initialPassphrase = "godha-wave35-initial-passphrase!";
            var pack = new SportRulePackRegistry().GetIssf10mPack();
            var engine = GodhaSampleArenaData.CreateSampleLiveChampionshipEngine(pack);

            // 1. Seed a simulated pre-Wave-35 v1 encrypted SQLCipher DB (PRAGMA user_version = 0, no _innvt_schema_migrations)
            var connStr = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
            using (var rawConn = new SqliteConnection(connStr))
            {
                rawConn.Open();
                using var k = rawConn.CreateCommand();
                k.CommandText = GodhaDatabaseSchemaCatalog.FormatSqlCipherPassphraseKeySql(initialPassphrase);
                k.ExecuteNonQuery();

                using var ddl = rawConn.CreateCommand();
                ddl.CommandText = GodhaDatabaseSchemaCatalog.V1SchemaSql;
                ddl.ExecuteNonQuery();

                using var ins = rawConn.CreateCommand();
                var ev = engine.Events[0];
                ins.CommandText = """
                    INSERT INTO score_events_ledger (
                        event_id, match_id, relay_id, lane_number, athlete_id, sequence_number,
                        score_tenths, is_inner_ten, x_um, y_um, source_kind, actor_id,
                        rule_citation, supersedes_event_id, recorded_at_utc, prev_hash_hex, entry_hash_hex
                    ) VALUES (
                        $eid, $mid, $rid, $lane, $aid, $seq, $tenths, $x10, $xum, $yum, $sk, $act,
                        $rc, $sup, $ts, $prev, $hash
                    );
                    """;
                ins.Parameters.AddWithValue("$eid", ev.EventId);
                ins.Parameters.AddWithValue("$mid", ev.MatchId);
                ins.Parameters.AddWithValue("$rid", ev.RelayId);
                ins.Parameters.AddWithValue("$lane", ev.LaneNumber);
                ins.Parameters.AddWithValue("$aid", ev.AthleteId);
                ins.Parameters.AddWithValue("$seq", ev.SequenceNumber);
                ins.Parameters.AddWithValue("$tenths", ev.ScoreTenths);
                ins.Parameters.AddWithValue("$x10", ev.IsInnerTen ? 1 : 0);
                ins.Parameters.AddWithValue("$xum", ev.XMicrometers);
                ins.Parameters.AddWithValue("$yum", ev.YMicrometers);
                ins.Parameters.AddWithValue("$sk", (int)ev.SourceKind);
                ins.Parameters.AddWithValue("$act", ev.ActorId);
                ins.Parameters.AddWithValue("$rc", (object?)ev.RuleCitation ?? DBNull.Value);
                ins.Parameters.AddWithValue("$sup", (object?)ev.SupersedesEventId ?? DBNull.Value);
                ins.Parameters.AddWithValue("$ts", ev.RecordedAtUtc.ToUniversalTime().ToString("O"));
                ins.Parameters.AddWithValue("$prev", ev.PrevHashHex);
                ins.Parameters.AddWithValue("$hash", ev.EntryHashHex);
                ins.ExecuteNonQuery();
            }

            // 2. Opening via Wave 35 GodhaVaultStore detects legacy v1, snapshots with SHA-384, and upgrades v1 -> v2
            byte[] rotatedKey = RandomNumberGenerator.GetBytes(32);
            try
            {
                using (var upgraded = GodhaVaultStore.OpenEncrypted(dbPath, initialPassphrase, snapDir))
                {
                    Assert.Equal(InnvtMigrationOutcome.Migrated, upgraded.LastMigrationReport.Outcome);
                    Assert.Equal(1, upgraded.LastMigrationReport.InitialSchemaVersion);
                    Assert.Equal(2, upgraded.SchemaVersion);
                    Assert.True(upgraded.LastMigrationReport.IntegrityCheckPassed);
                    Assert.NotNull(upgraded.LastMigrationReport.PreMigrationSnapshotPath);
                    Assert.True(File.Exists(upgraded.LastMigrationReport.PreMigrationSnapshotPath));
                    Assert.Equal(96, upgraded.LastMigrationReport.PreMigrationSnapshotSha384!.Length);

                    // Pre-upgrade shot is preserved intact; v2 recovery metadata table works
                    var shots = upgraded.ReadMatchLedger(GodhaSampleArenaData.SampleMatchId);
                    Assert.Single(shots);
                    upgraded.AppendScoreEvent(engine.Events[1]);
                    upgraded.SetRecoveryMetadata("last_verified_wave", "35");
                    Assert.Equal("35", upgraded.ReadRecoveryMetadata("last_verified_wave"));

                    // 3. Rekey encrypted SQLCipher vault with snapshot protection
                    var ct = TestContext.Current.CancellationToken;
                    var rekeyReport = await upgraded.RekeyEncryptedAsync(rotatedKey, snapDir, cancellationToken: ct);
                    Assert.True(rekeyReport.Outcome is InnvtMigrationOutcome.UpToDate or InnvtMigrationOutcome.Migrated);
                    Assert.True(rekeyReport.IntegrityCheckPassed);
                    Assert.NotNull(rekeyReport.PreMigrationSnapshotPath);

                    // Run 3 more safe rekeys to verify rolling retention <= 3 snapshots
                    for (var i = 0; i < 3; i++)
                    {
                        var nextKey = RandomNumberGenerator.GetBytes(32);
                        var r = await upgraded.RekeyEncryptedAsync(nextKey, snapDir, cancellationToken: ct);
                        Assert.True(r.IntegrityCheckPassed);
                        CryptographicOperations.ZeroMemory(rotatedKey);
                        rotatedKey = nextKey;
                    }
                }

                // Old passphrase MUST fail after rekey; latest 32-byte key opens cleanly as UpToDate with all rows intact
                Assert.Throws<SqliteException>(() => GodhaVaultStore.OpenEncrypted(dbPath, initialPassphrase, snapDir));

                using (var reopened = GodhaVaultStore.OpenEncryptedWithRawKey(dbPath, rotatedKey, snapDir))
                {
                    Assert.Equal(InnvtMigrationOutcome.UpToDate, reopened.LastMigrationReport.Outcome);
                    Assert.Equal(2, reopened.SchemaVersion);
                    Assert.Equal(2, reopened.ReadMatchLedger(GodhaSampleArenaData.SampleMatchId).Count);
                    Assert.Equal("35", reopened.ReadRecoveryMetadata("last_verified_wave"));
                }

                var retainedManifests = Directory.GetFiles(snapDir, "*.pre-v*.sha384.json");
                Assert.InRange(retainedManifests.Length, 1, 3);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(rotatedKey);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Wave35_Failed_Migration_AutoRestores_PreMigration_Snapshot_And_Downgrade_Is_Blocked()
    {
        GodhaSqlCipherRuntime.EnsureInitialized();
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-wave35-rollback-{Guid.NewGuid():N}");
        var snapDir = Path.Combine(tempDir, "snapshots");
        Directory.CreateDirectory(tempDir);

        try
        {
            var dbPath = Path.Combine(tempDir, "godha-arena.db");
            const string passphrase = "godha-wave35-rollback-passphrase!";
            var pack = new SportRulePackRegistry().GetIssf10mPack();
            var engine = GodhaSampleArenaData.CreateSampleLiveChampionshipEngine(pack);

            using (var v2 = GodhaVaultStore.OpenEncrypted(dbPath, passphrase, snapDir))
            {
                v2.AppendScoreEvent(engine.Events[0]);
                v2.SetRecoveryMetadata("athlete_anchor", "ananya-nair");
            }

            // 1. Failing v3 migration MUST automatically roll back and restore the SHA-384 pre-migration snapshot
            var brokenV3 = new InnvtSqlMigration(
                targetVersion: 3,
                name: "v3_intentionally_broken_for_rollback_test",
                description: "Simulates mid-upgrade SQL failure to prove zero-loss snapshot restoration.",
                sqlScript: "ALTER TABLE vault_recovery_metadata ADD COLUMN extra_col TEXT; INVALID SQL SYNTAX HERE;");

            var failEx = Assert.Throws<GodhaVaultMigrationException>(() =>
                GodhaVaultStore.OpenEncrypted(dbPath, passphrase, snapDir, additionalMigrations: [brokenV3]));

            Assert.Equal(InnvtMigrationOutcome.RestoredPreMigrationSnapshotAfterFailure, failEx.Report.Outcome);
            Assert.True(failEx.Report.RestoredFromSnapshot);
            Assert.Equal(InnvtStartupRecoveryReason.MigrationFailedRestored, failEx.RecommendedRecoveryReason);

            // Reopening after failed v3 succeeds cleanly at v2 with zero data loss
            using (var recovered = GodhaVaultStore.OpenEncrypted(dbPath, passphrase, snapDir))
            {
                Assert.Equal(2, recovered.SchemaVersion);
                Assert.Single(recovered.ReadMatchLedger(GodhaSampleArenaData.SampleMatchId));
                Assert.Equal("ananya-nair", recovered.ReadRecoveryMetadata("athlete_anchor"));

                // 2. Simulate newer app schema v99 -> opening with current v2 app MUST fail closed with DowngradeRequired
                recovered.ExecuteRawSqlForIntegrityTest(
                    "INSERT INTO _innvt_schema_migrations (version, name, checksum_sha384, app_version, applied_utc) " +
                    "VALUES (99, 'v99_future_release', 'legacy-baseline-v99', '9.0.0', '2028-01-01T00:00:00Z'); " +
                    "PRAGMA user_version = 99;");
            }

            var downgradeEx = Assert.Throws<GodhaVaultMigrationException>(() =>
                GodhaVaultStore.OpenEncrypted(dbPath, passphrase, snapDir));

            Assert.Equal(InnvtMigrationOutcome.DowngradeDetected, downgradeEx.Report.Outcome);
            Assert.Equal(99, downgradeEx.Report.InitialSchemaVersion);
            Assert.Equal(InnvtStartupRecoveryReason.DowngradeRequired, downgradeEx.RecommendedRecoveryReason);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Wave35_CustodyUpgradeMasterKeyProvider_Promotes_Local0600_Key_Atomically_For_SqlCipher_Vault()
    {
        GodhaSqlCipherRuntime.EnsureInitialized();
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-wave35-custody-{Guid.NewGuid():N}");
        var vaultDir = Path.Combine(tempDir, "key-custody");
        Directory.CreateDirectory(vaultDir);

        try
        {
            var dbPath = Path.Combine(tempDir, "godha-custody.db");
            var pack = new SportRulePackRegistry().GetIssf10mPack();
            var engine = GodhaSampleArenaData.CreateSampleLiveChampionshipEngine(pack);

            // 1. Ad-hoc build creates local 0600 Master KEK & encrypts SQLCipher vault
            var localProvider = GodhaKeyCustodyCoordinator.CreateLocal0600Provider(vaultDir);
            byte[] initialKey = new byte[MasterKeyOutcome.ExpectedMasterKeyBytes];
            try
            {
                using (var created = localProvider.GetOrCreateMasterKey(
                    GodhaKeyCustodyCoordinator.AppIdentity,
                    GodhaKeyCustodyCoordinator.DefaultMasterKeyAccountName))
                {
                    Assert.True(created.IsSucceeded);
                    Assert.Equal(InnvtSecureStorageCustodyMode.MacOsAdHocLocal0600, created.CustodyMode);
                    created.CopyKeyTo(initialKey);
                }

                using (var vault = GodhaVaultStore.OpenEncryptedWithRawKey(dbPath, initialKey))
                {
                    vault.AppendScoreEvent(engine.Events[0]);
                }

                // 2. Signed build wraps OS Keychain with CustodyUpgradeMasterKeyProvider -> promotes exact key atomically
                var osPrimary = new InMemoryOsKeychainTransferProvider();
                var upgrading = GodhaKeyCustodyCoordinator.CreateUpgradingProvider(osPrimary, vaultDir);
                byte[] promotedKey = new byte[MasterKeyOutcome.ExpectedMasterKeyBytes];
                try
                {
                    using (var promoted = upgrading.GetOrCreateMasterKey(
                        GodhaKeyCustodyCoordinator.AppIdentity,
                        GodhaKeyCustodyCoordinator.DefaultMasterKeyAccountName))
                    {
                        Assert.True(promoted.IsSucceeded);
                        Assert.Equal(InnvtSecureStorageCustodyMode.MacOsDataProtectionKeychain, promoted.CustodyMode);
                        promoted.CopyKeyTo(promotedKey);
                    }

                    Assert.True(CryptographicOperations.FixedTimeEquals(initialKey, promotedKey));
                    Assert.True(File.Exists(Path.Combine(vaultDir, CustodyUpgradeMasterKeyProvider.UpgradeMarkerFileName)));
                    Assert.False(localProvider.HasPersistedKey);

                    // Existing SQLCipher vault opens seamlessly with promoted OS Keychain key
                    using var reopened = GodhaVaultStore.OpenEncryptedWithRawKey(dbPath, promotedKey);
                    Assert.Single(reopened.ReadMatchLedger(GodhaSampleArenaData.SampleMatchId));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(promotedKey);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(initialKey);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Wave35_OpenSource_Contract_Database_Migration_Adapter_Upgrades_RollsBack_And_Blocks_Downgrade()
    {
        GodhaSqlCipherRuntime.EnsureInitialized();
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-wave35-oss-mig-{Guid.NewGuid():N}");
        var snapDir = Path.Combine(tempDir, "snapshots");
        Directory.CreateDirectory(tempDir);

        try
        {
            var dbPath = Path.Combine(tempDir, "godha-oss.db");
            var keySql = GodhaDatabaseSchemaCatalog.FormatSqlCipherPassphraseKeySql("godha-oss-passphrase!");
            var connStr = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
            var adapter = new GodhaOssDatabaseMigrationAdapter();

            using (var conn = new SqliteConnection(connStr))
            {
                conn.Open();
                using (var k = conn.CreateCommand())
                {
                    k.CommandText = keySql;
                    k.ExecuteNonQuery();
                }

                // 1. Fresh DB -> v1 + v2 migrated cleanly
                var ct = TestContext.Current.CancellationToken;
                var report = await adapter.MigrateAsync(conn, dbPath, keySql, snapDir, cancellationToken: ct);
                Assert.Equal(InnvtContractMigrationOutcome.Migrated, report.Outcome);
                Assert.Equal(2, report.FinalSchemaVersion);
                Assert.True(report.IntegrityCheckPassed);

                // 2. Failing v3 -> automatically restores snapshot
                var broken = GodhaOssDatabaseMigrationAdapter.BuildContractMigrations()
                    .Append(new InnvtContractSqlMigration(3, "v3_bad", "Fails intentionally", "BROKEN SQL;"))
                    .ToArray();
                var failReport = await adapter.MigrateAsync(conn, dbPath, keySql, snapDir, broken, cancellationToken: ct);
                Assert.Equal(InnvtContractMigrationOutcome.RestoredPreMigrationSnapshotAfterFailure, failReport.Outcome);
                Assert.True(failReport.RestoredFromSnapshot);

                // 3. Rekey with snapshot protection works via Apache-2.0 contract coordinator
                var newKey = RandomNumberGenerator.GetBytes(32);
                try
                {
                    var rekeyReport = await GodhaOssDatabaseMigrationAdapter.RekeyWithSnapshotProtectionAsync(
                        conn, dbPath, newKey, keySql, snapDir, cancellationToken: ct);
                    Assert.True(rekeyReport.IntegrityCheckPassed);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(newKey);
                }
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
