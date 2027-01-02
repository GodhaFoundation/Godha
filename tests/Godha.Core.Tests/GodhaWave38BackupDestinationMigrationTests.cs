// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Security.Cryptography;
using System.Text.Json;
using Godha.Core.Services;
using Godha.Infrastructure.Storage;
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Contracts.Onboarding;
using Innvt.Framework.Core.Onboarding;
using Microsoft.Data.Sqlite;

namespace Godha.Core.Tests;

public sealed class GodhaWave38BackupDestinationMigrationTests
{
    private const string VaultPassphrase = "godha-wave38-backup-passphrase-2027!";

    private static string SeedEncryptedGodhaVault(string liveVaultDir, string markerValue)
    {
        Directory.CreateDirectory(liveVaultDir);
        var dbPath = Path.Combine(liveVaultDir, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName);
        var pack = new SportRulePackRegistry().GetIssf10mPack();
        var engine = GodhaSampleArenaData.CreateSampleLiveChampionshipEngine(pack);

        using var vault = GodhaVaultStore.OpenEncrypted(dbPath, VaultPassphrase);
        vault.ExecuteRawSqlForIntegrityTest("PRAGMA journal_mode = WAL;");
        vault.AppendScoreEvent(engine.Events[0]);
        vault.SetRecoveryMetadata("wave38_marker", markerValue);
        return dbPath;
    }

    private sealed class LowSpaceProbe : IBackupDestinationProbe
    {
        private readonly long _availableBytes;

        public LowSpaceProbe(long availableBytes) => _availableBytes = availableBytes;

        public string NormalizeCanonicalPath(string path) =>
            FileSystemBackupDestinationProbe.Instance.NormalizeCanonicalPath(path);

        public async Task<InnvtBackupDestinationProbeResult> ProbeWriteAccessAsync(
            string targetDirectory,
            CancellationToken cancellationToken)
        {
            var real = await FileSystemBackupDestinationProbe.Instance
                .ProbeWriteAccessAsync(targetDirectory, cancellationToken);
            return real with { AvailableFreeBytes = _availableBytes };
        }

        public Task<IReadOnlyList<string>> DetectUnhydratedCloudStubsAsync(
            string directory,
            CancellationToken cancellationToken) =>
            FileSystemBackupDestinationProbe.Instance.DetectUnhydratedCloudStubsAsync(directory, cancellationToken);

        public long? TryGetAvailableFreeSpaceBytes(string targetDirectory) => _availableBytes;
    }

    [Fact]
    public async Task Wave38_Live_SqlCipher_Backup_Destination_Switching_Local_To_Cloud_To_Cloud_Move_And_Keep_Passes()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave38-mig-{Guid.NewGuid():N}");
        var liveVault = Path.Combine(tempRoot, "LiveVault");
        var localBackups = Path.Combine(tempRoot, "LocalBackups", "Backups");
        var gdriveDir = Path.Combine(tempRoot, "GoogleDrive", "Godha");
        var icloudDir = Path.Combine(tempRoot, "iCloudDrive", "Godha");
        var stateDir = Path.Combine(tempRoot, "Onboarding");
        Directory.CreateDirectory(localBackups);
        Directory.CreateDirectory(stateDir);

        try
        {
            var ct = TestContext.Current.CancellationToken;
            SeedEncryptedGodhaVault(liveVault, "live-state-alpha");
            var adapter = new GodhaVaultBackupTransferAdapter(VaultPassphrase);
            var journal = new FileBackupMigrationJournalStore(stateDir);
            using var coordinator = new InnvtBackupDestinationMigrationCoordinator(adapter, journal);

            InnvtBackupEndpoint? committed = null;

            // 0. Seed a genuine verified local backup + unrelated user bystander file, and verify AlreadyActive no-op guard
            var initialSeedSrc = Path.Combine(tempRoot, "InitialEmptySource");
            Directory.CreateDirectory(initialSeedSrc);
            var seedLocalReq = new InnvtBackupMigrationRequest
            {
                AppId = "com.godha.app",
                AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                LiveVaultDirectory = liveVault,
                Source = new InnvtBackupEndpoint(InnvtBackupProvider.CustomFolder, initialSeedSrc, InnvtBackupCadence.Daily, initialSeedSrc),
                Target = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, localBackups, InnvtBackupCadence.Daily),
                OldDisposition = InnvtBackupOldDestinationDisposition.KeepOldCopy,
                FreeSpaceSafetyBufferBytes = 1024,
                CommitPreferenceAsync = (ep, _) => { committed = ep; return Task.CompletedTask; },
            };
            var seedLocalRes = await coordinator.MigrateAsync(seedLocalReq, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.Succeeded, seedLocalRes.Status);
            Assert.True(File.Exists(Path.Combine(localBackups, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName)));
            Assert.True(File.Exists(Path.Combine(localBackups, InnvtBackupArchiveManifest.FileName)));

            var bystanderPath = Path.Combine(localBackups, "bystander-user-note.txt");
            File.WriteAllText(bystanderPath, "must-never-be-deleted-by-migration");

            var sameDestReq = new InnvtBackupMigrationRequest
            {
                AppId = "com.godha.app",
                AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                LiveVaultDirectory = liveVault,
                Source = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, localBackups, InnvtBackupCadence.Daily),
                Target = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, localBackups, InnvtBackupCadence.Daily),
                FreeSpaceSafetyBufferBytes = 1024,
            };
            var sameDestRes = await coordinator.MigrateAsync(sameDestReq, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.AlreadyActive, sameDestRes.Status);

            // 1. LocalOnly -> GoogleDrive (Move / RemoveAfterVerifiedCommit)
            var req1 = new InnvtBackupMigrationRequest
            {
                AppId = "com.godha.app",
                AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                LiveVaultDirectory = liveVault,
                Source = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, localBackups, InnvtBackupCadence.Daily),
                Target = new InnvtBackupEndpoint(InnvtBackupProvider.GoogleDrive, gdriveDir, InnvtBackupCadence.Daily),
                OldDisposition = InnvtBackupOldDestinationDisposition.RemoveAfterVerifiedCommit,
                FreeSpaceSafetyBufferBytes = 1024,
                CommitPreferenceAsync = (ep, _) => { committed = ep; return Task.CompletedTask; },
            };

            var res1 = await coordinator.MigrateAsync(req1, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.Succeeded, res1.Status);
            Assert.NotNull(res1.CommittedManifest);
            Assert.NotNull(committed);
            Assert.Equal(InnvtBackupProvider.GoogleDrive, committed!.Provider);
            Assert.Contains("Google Drive syncs in the background", res1.AsyncCloudSyncNote ?? string.Empty, StringComparison.Ordinal);

            // Verify standalone SQLCipher backup has zero -wal/-shm sidecars, journal_mode=DELETE, and intact encrypted data
            var backedUpDb = Path.Combine(gdriveDir, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName);
            Assert.True(File.Exists(backedUpDb));
            Assert.False(File.Exists(backedUpDb + "-wal"));
            Assert.False(File.Exists(backedUpDb + "-shm"));
            Assert.True(File.Exists(Path.Combine(gdriveDir, InnvtBackupArchiveManifest.FileName)));
            Assert.True(await adapter.VerifyEncryptedBackupFileAsync(backedUpDb, adapter.KeyFingerprintSha256, ct));

            using (var openedCopy = GodhaVaultStore.OpenEncrypted(backedUpDb, VaultPassphrase))
            {
                Assert.Equal("live-state-alpha", openedCopy.ReadRecoveryMetadata("wave38_marker"));
                Assert.Single(openedCopy.ReadMatchLedger(GodhaSampleArenaData.SampleMatchId));
            }

            // Verified old Innvt backup artifacts removed while unrelated user bystander file & LiveVault stay intact
            Assert.False(File.Exists(Path.Combine(localBackups, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName)));
            Assert.False(File.Exists(Path.Combine(localBackups, InnvtBackupArchiveManifest.FileName)));
            Assert.True(File.Exists(bystanderPath));
            Assert.True(File.Exists(Path.Combine(liveVault, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName)));

            // 2. GoogleDrive -> AppleICloudDrive (KeepOldCopy)
            var req2 = new InnvtBackupMigrationRequest
            {
                AppId = "com.godha.app",
                AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                LiveVaultDirectory = liveVault,
                Source = new InnvtBackupEndpoint(InnvtBackupProvider.GoogleDrive, gdriveDir, InnvtBackupCadence.Daily),
                Target = new InnvtBackupEndpoint(InnvtBackupProvider.AppleICloudDrive, icloudDir, InnvtBackupCadence.Weekly),
                OldDisposition = InnvtBackupOldDestinationDisposition.KeepOldCopy,
                FreeSpaceSafetyBufferBytes = 1024,
                CommitPreferenceAsync = (ep, _) => { committed = ep; return Task.CompletedTask; },
            };

            var res2 = await coordinator.MigrateAsync(req2, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.Succeeded, res2.Status);
            Assert.Equal(InnvtBackupProvider.AppleICloudDrive, committed!.Provider);
            Assert.Contains("iCloud Drive syncs in the background", res2.AsyncCloudSyncNote ?? string.Empty, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(icloudDir, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName)));
            Assert.True(File.Exists(backedUpDb)); // KeepOldCopy preserved GoogleDrive copy
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Wave38_Target_Conflict_Replace_Restore_Cancel_And_KeyFingerprintMismatch_Enforced()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave38-conflict-{Guid.NewGuid():N}");
        var liveVault = Path.Combine(tempRoot, "LiveVault");
        var otherVault = Path.Combine(tempRoot, "OtherVault");
        var localBackups = Path.Combine(tempRoot, "LocalBackups", "Backups");
        var customDir = Path.Combine(tempRoot, "CustomNas");
        var foreignDir = Path.Combine(tempRoot, "ForeignBackup");
        var stateDir = Path.Combine(tempRoot, "Onboarding");
        Directory.CreateDirectory(localBackups);
        Directory.CreateDirectory(stateDir);

        try
        {
            var ct = TestContext.Current.CancellationToken;
            var adapter = new GodhaVaultBackupTransferAdapter(VaultPassphrase);
            var journal = new FileBackupMigrationJournalStore(stateDir);
            using var coordinator = new InnvtBackupDestinationMigrationCoordinator(adapter, journal);

            // Create an existing verified backup in customDir from "otherVault" ("existing-cloud-data")
            SeedEncryptedGodhaVault(otherVault, "existing-cloud-data");
            var seedReq = new InnvtBackupMigrationRequest
            {
                AppId = "com.godha.app",
                AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                LiveVaultDirectory = otherVault,
                Source = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, localBackups, InnvtBackupCadence.Daily),
                Target = new InnvtBackupEndpoint(InnvtBackupProvider.CustomFolder, customDir, InnvtBackupCadence.Daily, customDir),
                FreeSpaceSafetyBufferBytes = 1024,
            };
            var seedRes = await coordinator.MigrateAsync(seedReq, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.Succeeded, seedRes.Status);

            // Now seed current device liveVault with "current-device-data"
            SeedEncryptedGodhaVault(liveVault, "current-device-data");

            var baseReq = new InnvtBackupMigrationRequest
            {
                AppId = "com.godha.app",
                AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                LiveVaultDirectory = liveVault,
                Source = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, localBackups, InnvtBackupCadence.Daily),
                Target = new InnvtBackupEndpoint(InnvtBackupProvider.CustomFolder, customDir, InnvtBackupCadence.Daily, customDir),
                FreeSpaceSafetyBufferBytes = 1024,
            };

            // 1. Prompt detects verified matching-key conflict
            var promptRes = await coordinator.MigrateAsync(baseReq with { ConflictResolution = InnvtBackupTargetConflictResolution.Prompt }, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.TargetBackupConflict, promptRes.Status);
            Assert.NotNull(promptRes.Conflict);
            Assert.True(promptRes.Conflict!.HasManifest);
            Assert.True(promptRes.Conflict.IsVerifiedIntact);
            Assert.True(promptRes.Conflict.KeyFingerprintMatches);

            // 2. Cancel keeps current liveVault untouched
            var cancelRes = await coordinator.MigrateAsync(baseReq with { ConflictResolution = InnvtBackupTargetConflictResolution.Cancel }, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.Cancelled, cancelRes.Status);
            using (var checkLive = GodhaVaultStore.OpenEncrypted(Path.Combine(liveVault, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName), VaultPassphrase))
                Assert.Equal("current-device-data", checkLive.ReadRecoveryMetadata("wave38_marker"));

            // 3. RestoreFromExistingTarget replaces liveVault with verified existing backup ("existing-cloud-data")
            var restoreRes = await coordinator.MigrateAsync(baseReq with { ConflictResolution = InnvtBackupTargetConflictResolution.RestoreFromExistingTarget }, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.Succeeded, restoreRes.Status);
            using (var checkRestored = GodhaVaultStore.OpenEncrypted(Path.Combine(liveVault, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName), VaultPassphrase))
                Assert.Equal("existing-cloud-data", checkRestored.ReadRecoveryMetadata("wave38_marker"));

            // 4. OverwriteTargetWithCurrent updates target with new device marker
            using (var mutate = GodhaVaultStore.OpenEncrypted(Path.Combine(liveVault, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName), VaultPassphrase))
                mutate.SetRecoveryMetadata("wave38_marker", "fresh-overwrite-data");

            var overwriteRes = await coordinator.MigrateAsync(baseReq with { ConflictResolution = InnvtBackupTargetConflictResolution.OverwriteTargetWithCurrent }, cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.Succeeded, overwriteRes.Status);
            using (var checkOverwritten = GodhaVaultStore.OpenEncrypted(Path.Combine(customDir, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName), VaultPassphrase))
                Assert.Equal("fresh-overwrite-data", checkOverwritten.ReadRecoveryMetadata("wave38_marker"));

            // 5. Foreign key fingerprint backup -> RestoreFromExistingTarget rejected with KeyFingerprintMismatch
            Directory.CreateDirectory(foreignDir);
            var foreignPayload = Path.Combine(foreignDir, GodhaVaultBackupTransferAdapter.VaultDatabaseFileName);
            File.WriteAllBytes(foreignPayload, "foreign-encrypted-bytes"u8.ToArray());
            var foreignSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(foreignPayload)));
            var foreignManifest = new InnvtBackupArchiveManifest
            {
                AppId = "com.godha.app",
                AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = GodhaVaultBackupTransferAdapter.ComputeKeyFingerprintSha256("other-device-key"),
                CreatedUtc = DateTimeOffset.UtcNow,
                Provider = InnvtBackupProvider.CustomFolder,
                Cadence = InnvtBackupCadence.Daily,
                Files = [new InnvtBackupFileDigest(GodhaVaultBackupTransferAdapter.VaultDatabaseFileName, new FileInfo(foreignPayload).Length, foreignSha)],
            };
            File.WriteAllBytes(
                Path.Combine(foreignDir, InnvtBackupArchiveManifest.FileName),
                JsonSerializer.SerializeToUtf8Bytes(foreignManifest, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

            var mismatchRes = await coordinator.MigrateAsync(
                baseReq with
                {
                    Target = new InnvtBackupEndpoint(InnvtBackupProvider.CustomFolder, foreignDir, InnvtBackupCadence.Daily, foreignDir),
                    ConflictResolution = InnvtBackupTargetConflictResolution.RestoreFromExistingTarget,
                },
                cancellationToken: ct);
            Assert.Equal(InnvtBackupMigrationStatus.KeyFingerprintMismatch, mismatchRes.Status);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Wave38_Guards_IcloudStub_InsufficientSpace_NestedPath_And_CrashRecovery_Pass()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave38-guards-{Guid.NewGuid():N}");
        var liveVault = Path.Combine(tempRoot, "LiveVault");
        var sourceDir = Path.Combine(tempRoot, "SourceCloud");
        var targetDir = Path.Combine(tempRoot, "TargetCloud");
        var stateDir = Path.Combine(tempRoot, "Onboarding");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(targetDir);
        Directory.CreateDirectory(stateDir);

        try
        {
            var ct = TestContext.Current.CancellationToken;
            SeedEncryptedGodhaVault(liveVault, "guard-check");
            var adapter = new GodhaVaultBackupTransferAdapter(VaultPassphrase);
            var journal = new FileBackupMigrationJournalStore(stateDir);

            // 1. Nested inside LiveVault -> InvalidNestedOrLiveVaultPath
            using (var coord = new InnvtBackupDestinationMigrationCoordinator(adapter, journal))
            {
                var nestedReq = new InnvtBackupMigrationRequest
                {
                    AppId = "com.godha.app",
                    AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                    DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                    KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                    LiveVaultDirectory = liveVault,
                    Source = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, sourceDir, InnvtBackupCadence.Daily),
                    Target = new InnvtBackupEndpoint(InnvtBackupProvider.CustomFolder, Path.Combine(liveVault, "Backups"), InnvtBackupCadence.Daily),
                };
                var nestedRes = await coord.MigrateAsync(nestedReq, cancellationToken: ct);
                Assert.Equal(InnvtBackupMigrationStatus.InvalidNestedOrLiveVaultPath, nestedRes.Status);
            }

            // 2. Unhydrated .icloud stub in source -> SourceCloudFilesNotDownloaded
            var stubPath = Path.Combine(sourceDir, ".godha-arena.db.icloud");
            File.WriteAllText(stubPath, "icloud-placeholder");
            using (var coord = new InnvtBackupDestinationMigrationCoordinator(adapter, journal))
            {
                var stubReq = new InnvtBackupMigrationRequest
                {
                    AppId = "com.godha.app",
                    AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                    DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                    KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                    LiveVaultDirectory = liveVault,
                    Source = new InnvtBackupEndpoint(InnvtBackupProvider.AppleICloudDrive, sourceDir, InnvtBackupCadence.Daily),
                    Target = new InnvtBackupEndpoint(InnvtBackupProvider.GoogleDrive, targetDir, InnvtBackupCadence.Daily),
                };
                var stubRes = await coord.MigrateAsync(stubReq, cancellationToken: ct);
                Assert.Equal(InnvtBackupMigrationStatus.SourceCloudFilesNotDownloaded, stubRes.Status);
                Assert.NotEmpty(stubRes.UnhydratedCloudFiles);
            }
            File.Delete(stubPath);

            // 3. Insufficient free space -> InsufficientSpace
            using (var lowSpaceCoord = new InnvtBackupDestinationMigrationCoordinator(adapter, journal, new LowSpaceProbe(availableBytes: 512)))
            {
                var lowReq = new InnvtBackupMigrationRequest
                {
                    AppId = "com.godha.app",
                    AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                    DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                    KeyFingerprintSha256 = adapter.KeyFingerprintSha256,
                    LiveVaultDirectory = liveVault,
                    Source = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, sourceDir, InnvtBackupCadence.Daily),
                    Target = new InnvtBackupEndpoint(InnvtBackupProvider.GoogleDrive, targetDir, InnvtBackupCadence.Daily),
                };
                var lowRes = await lowSpaceCoord.MigrateAsync(lowReq, cancellationToken: ct);
                Assert.Equal(InnvtBackupMigrationStatus.InsufficientSpace, lowRes.Status);
                Assert.True(lowRes.RequiredBytes > lowRes.AvailableBytes);
            }

            // 4. Interrupted migration journal + orphaned staging dir -> RecoverInterruptedMigrationAsync cleans cleanly
            var orphanStage = Path.Combine(targetDir, ".innvt-migration-staging-crashed123");
            Directory.CreateDirectory(orphanStage);
            File.WriteAllText(Path.Combine(orphanStage, "partial.db"), "half-written");
            await journal.SaveAsync(new InnvtBackupMigrationJournalEntry
            {
                MigrationId = "crashed123",
                Stage = InnvtBackupMigrationStage.ExportingSnapshot,
                Source = new InnvtBackupEndpoint(InnvtBackupProvider.LocalOnly, sourceDir, InnvtBackupCadence.Daily),
                Target = new InnvtBackupEndpoint(InnvtBackupProvider.GoogleDrive, targetDir, InnvtBackupCadence.Daily),
                StagingDirectoryPath = orphanStage,
                Disposition = InnvtBackupOldDestinationDisposition.RemoveAfterVerifiedCommit,
                UpdatedUtc = DateTimeOffset.UtcNow,
            }, ct);

            using (var recCoord = new InnvtBackupDestinationMigrationCoordinator(adapter, journal))
            {
                var report = await recCoord.RecoverInterruptedMigrationAsync([sourceDir, targetDir], ct);
                Assert.True(report.FoundInterruptedMigration);
                Assert.Equal(InnvtBackupMigrationStage.ExportingSnapshot, report.InterruptedStage);
                Assert.Equal(InnvtBackupProvider.LocalOnly, report.PreservedEndpoint?.Provider);
                Assert.False(Directory.Exists(orphanStage));
                Assert.Null(await journal.LoadAsync(ct));
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Wave38_OpenSource_Contract_BackupMigration_And_CrashRecovery_Pass()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"godha-wave38-oss-{Guid.NewGuid():N}");
        var liveVault = Path.Combine(tempRoot, "LiveVault");
        var localBackups = Path.Combine(tempRoot, "LocalBackups");
        var targetDir = Path.Combine(tempRoot, "CloudTarget");
        var stateDir = Path.Combine(tempRoot, "Onboarding");
        Directory.CreateDirectory(liveVault);
        Directory.CreateDirectory(localBackups);
        Directory.CreateDirectory(stateDir);

        try
        {
            var ct = TestContext.Current.CancellationToken;
            GodhaSqlCipherRuntime.EnsureInitialized();

            var liveDb = Path.Combine(liveVault, GodhaOssBackupMigrationAdapter.VaultDatabaseFileName);
            using (var initConn = new SqliteConnection($"Data Source={liveDb};Pooling=False"))
            {
                initConn.Open();
                using var cmd = initConn.CreateCommand();
                cmd.CommandText = "PRAGMA journal_mode = WAL; CREATE TABLE oss_scores (id INTEGER PRIMARY KEY, label TEXT); INSERT INTO oss_scores VALUES (1, 'Ananya 631.4');";
                cmd.ExecuteNonQuery();
            }

            var fp = GodhaVaultBackupTransferAdapter.ComputeKeyFingerprintSha256("oss-workspace-key");
            using var coordinator = GodhaOssBackupMigrationAdapter.CreateCoordinator(
                stateDir,
                fp,
                (dbPath, readOnly) => new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = dbPath,
                    Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
                    Pooling = false,
                }.ToString()));

            var req = new InnvtContractBackupMigrationRequest
            {
                AppId = "com.godha.app",
                AppVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
                DatabaseSchemaVersion = GodhaDatabaseSchemaCatalog.CurrentSchemaVersion,
                KeyFingerprintSha256 = fp,
                LiveVaultDirectory = liveVault,
                Source = new InnvtContractBackupEndpoint(InnvtContractBackupProvider.LocalOnly, localBackups, InnvtContractBackupCadence.Daily),
                Target = new InnvtContractBackupEndpoint(InnvtContractBackupProvider.GoogleDrive, targetDir, InnvtContractBackupCadence.Daily),
                FreeSpaceSafetyBufferBytes = 1024,
            };

            var res = await coordinator.MigrateAsync(req, cancellationToken: ct);
            Assert.Equal(InnvtContractBackupMigrationStatus.Succeeded, res.Status);

            var copiedDb = Path.Combine(targetDir, GodhaOssBackupMigrationAdapter.VaultDatabaseFileName);
            Assert.True(File.Exists(copiedDb));
            Assert.False(File.Exists(copiedDb + "-wal"));
            Assert.False(File.Exists(copiedDb + "-shm"));

            var orphan = Path.Combine(targetDir, ".innvt-migration-staging-oss999");
            Directory.CreateDirectory(orphan);
            var ossJournal = new FileContractBackupMigrationJournalStore(stateDir);
            await ossJournal.SaveAsync(new InnvtContractBackupMigrationJournalEntry
            {
                MigrationId = "oss999",
                Stage = InnvtContractBackupMigrationStage.ExportingSnapshot,
                Source = req.Source,
                Target = req.Target,
                StagingDirectoryPath = orphan,
                Disposition = InnvtContractBackupOldDestinationDisposition.RemoveAfterVerifiedCommit,
                UpdatedUtc = DateTimeOffset.UtcNow,
            }, ct);

            var rec = await coordinator.RecoverInterruptedMigrationAsync(ct);
            Assert.True(rec.FoundInterruptedMigration);
            Assert.False(Directory.Exists(orphan));
            Assert.True(rec.CleanedStagingDirectoriesCount >= 1);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
