// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Innvt.Framework.Contracts.Onboarding;

namespace Godha.Core.Services;

/// <summary>
/// Pure Apache-2.0 <c>InnvtFrameworkMode=OpenSource</c> live backup destination switching adapter
/// backed by <see cref="InnvtContractBackupDestinationMigrationCoordinator"/> and
/// <see cref="IInnvtContractBackupSnapshotTransferAdapter"/>. Guarantees zero-loss snapshot export
/// normalized to <c>journal_mode=DELETE</c> with zero <c>-wal</c>/<c>-shm</c> sidecars, read-only
/// <c>PRAGMA integrity_check</c> + key-fingerprint continuity, and startup crash recovery without
/// referencing private Framework assemblies.
/// </summary>
public sealed class GodhaOssBackupMigrationAdapter : IInnvtContractBackupSnapshotTransferAdapter
{
    public const string VaultDatabaseFileName = "godha-arena.db";

    private readonly string _expectedKeyFingerprintSha256;
    private readonly Func<string, bool, DbConnection> _connectionFactory;

    public GodhaOssBackupMigrationAdapter(
        string expectedKeyFingerprintSha256,
        Func<string, bool, DbConnection> connectionFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedKeyFingerprintSha256);
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _expectedKeyFingerprintSha256 = expectedKeyFingerprintSha256.Trim().ToLowerInvariant();
        _connectionFactory = connectionFactory;
    }

    public Task<long> EstimateBackupSizeBytesAsync(
        string liveVaultDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dbPath = Path.Combine(Path.GetFullPath(liveVaultDirectory), VaultDatabaseFileName);
        if (!File.Exists(dbPath))
            return Task.FromResult(64L * 1024L);

        long total = 0;
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = dbPath + suffix;
            if (File.Exists(path))
                total += new FileInfo(path).Length;
        }

        return Task.FromResult(Math.Max(total, 4096L));
    }

    public async Task ExportConsistentBackupSnapshotAsync(
        string liveVaultDirectory,
        string stagingDirectory,
        InnvtContractBackupMigrationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!FixedTimeEqualsFingerprint(request.KeyFingerprintSha256))
            throw new InvalidDataException("OpenSource backup migration key fingerprint mismatch.");

        var liveDir = Path.GetFullPath(liveVaultDirectory);
        var stageDir = Path.GetFullPath(stagingDirectory);
        Directory.CreateDirectory(liveDir);
        Directory.CreateDirectory(stageDir);

        var sourceDbPath = Path.Combine(liveDir, VaultDatabaseFileName);
        var stagedDbPath = Path.Combine(stageDir, VaultDatabaseFileName);
        DeleteSidecars(stagedDbPath);
        if (File.Exists(stagedDbPath))
            File.Delete(stagedDbPath);

        // Flush WAL on live database, export via VACUUM INTO for a consistent standalone snapshot,
        // and normalize the staged database to journal_mode=DELETE with zero -wal/-shm sidecars.
        await using (var srcConn = _connectionFactory(sourceDbPath, false))
        {
            await srcConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using (var ckpt = srcConn.CreateCommand())
            {
                ckpt.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await ckpt.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var escapedTarget = stagedDbPath.Replace("'", "''", StringComparison.Ordinal);
            await using (var vacuum = srcConn.CreateCommand())
            {
                vacuum.CommandText = $"VACUUM INTO '{escapedTarget}';";
                await vacuum.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await using (var dstConn = _connectionFactory(stagedDbPath, false))
        {
            await dstConn.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var jm = dstConn.CreateCommand();
            jm.CommandText = "PRAGMA journal_mode = DELETE;";
            _ = await jm.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        DeleteSidecars(stagedDbPath);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(stagedDbPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var ok = await VerifyEncryptedBackupFileAsync(stagedDbPath, request.KeyFingerprintSha256, cancellationToken)
            .ConfigureAwait(false);
        if (!ok)
            throw new InvalidDataException("Staged OpenSource backup failed read-only integrity_check.");
    }

    public async Task<bool> VerifyEncryptedBackupFileAsync(
        string backupFilePath,
        string expectedKeyFingerprintSha256,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!FixedTimeEqualsFingerprint(expectedKeyFingerprintSha256))
            return false;

        var fullPath = Path.GetFullPath(backupFilePath);
        if (!File.Exists(fullPath) || File.Exists(fullPath + "-wal") || File.Exists(fullPath + "-shm"))
            return false;

        try
        {
            await using var conn = _connectionFactory(fullPath, true);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using (var jmCmd = conn.CreateCommand())
            {
                jmCmd.CommandText = "PRAGMA journal_mode;";
                var jm = Convert.ToString(await jmCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
                if (string.Equals(jm, "wal", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            await using var icCmd = conn.CreateCommand();
            icCmd.CommandText = "PRAGMA integrity_check;";
            var ic = Convert.ToString(await icCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            return string.Equals(ic, "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task RestoreVerifiedBackupAsync(
        string sourceDirectory,
        string liveVaultDirectory,
        InnvtContractBackupArchiveManifest manifest,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!FixedTimeEqualsFingerprint(manifest.KeyFingerprintSha256))
            throw new InvalidDataException("Backup manifest key fingerprint does not match active workspace.");

        var entry = manifest.Files.FirstOrDefault(f =>
            string.Equals(Path.GetFileName(f.RelativePath), VaultDatabaseFileName, StringComparison.OrdinalIgnoreCase))
            ?? manifest.Files.FirstOrDefault()
            ?? throw new InvalidDataException("Backup manifest has no database artifact.");

        var srcPath = Path.GetFullPath(Path.Combine(sourceDirectory, entry.RelativePath));
        if (!await VerifyEncryptedBackupFileAsync(srcPath, manifest.KeyFingerprintSha256, cancellationToken).ConfigureAwait(false))
            throw new InvalidDataException("Source OpenSource backup failed integrity verification.");

        var liveDir = Path.GetFullPath(liveVaultDirectory);
        Directory.CreateDirectory(liveDir);
        var livePath = Path.Combine(liveDir, VaultDatabaseFileName);
        DeleteSidecars(livePath);

        var tmpPath = Path.Combine(liveDir, $".{VaultDatabaseFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(srcPath, tmpPath, overwrite: true);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tmpPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmpPath, livePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
        }
    }

    public static InnvtContractBackupDestinationMigrationCoordinator CreateCoordinator(
        string stateDirectory,
        string expectedKeyFingerprintSha256,
        Func<string, bool, DbConnection> connectionFactory,
        IInnvtContractBackupDestinationProbe? probe = null)
    {
        var adapter = new GodhaOssBackupMigrationAdapter(expectedKeyFingerprintSha256, connectionFactory);
        var journal = new FileContractBackupMigrationJournalStore(stateDirectory);
        return new InnvtContractBackupDestinationMigrationCoordinator(adapter, journal, probe);
    }

    private bool FixedTimeEqualsFingerprint(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return false;
        var a = Encoding.ASCII.GetBytes(_expectedKeyFingerprintSha256);
        var b = Encoding.ASCII.GetBytes(candidate.Trim().ToLowerInvariant());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static void DeleteSidecars(string dbPath)
    {
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var sidecar = dbPath + suffix;
            if (File.Exists(sidecar))
                File.Delete(sidecar);
        }
    }
}
