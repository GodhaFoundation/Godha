// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Security.Cryptography;
using System.Text;
using Godha.Core.Services;
using Innvt.Framework.Abstractions.Onboarding;
using Microsoft.Data.Sqlite;

namespace Godha.Infrastructure.Storage;

/// <summary>
/// Real encrypted SQLCipher <see cref="IBackupSnapshotTransferAdapter"/> for <b>Godha</b> (<c>com.godha.app</c>).
/// Produces consistent standalone SQLCipher backups normalized to <c>journal_mode=DELETE</c> with zero
/// <c>-wal</c>/<c>-shm</c> sidecars, verifies every staged/target archive via read-only SQLCipher
/// decryption + <c>PRAGMA integrity_check</c> + key-fingerprint continuity, and performs atomic
/// <c>0600</c> verified restores into the live vault directory.
/// </summary>
public sealed class GodhaVaultBackupTransferAdapter : IBackupSnapshotTransferAdapter
{
    public const string VaultDatabaseFileName = "godha-arena.db";

    private readonly string _keyPragmaSql;
    private readonly string _keyFingerprintSha256;
    private readonly Action<string>? _onLiveVaultRestored;

    public GodhaVaultBackupTransferAdapter(
        string passphrase,
        Action<string>? onLiveVaultRestored = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);
        _keyPragmaSql = GodhaDatabaseSchemaCatalog.FormatSqlCipherPassphraseKeySql(passphrase);
        _keyFingerprintSha256 = ComputeKeyFingerprintSha256(passphrase);
        _onLiveVaultRestored = onLiveVaultRestored;
    }

    public GodhaVaultBackupTransferAdapter(
        ReadOnlySpan<byte> rawKey32,
        Action<string>? onLiveVaultRestored = null)
    {
        _keyPragmaSql = GodhaDatabaseSchemaCatalog.FormatSqlCipherHexKeySql(rawKey32);
        _keyFingerprintSha256 = ComputeKeyFingerprintSha256(rawKey32);
        _onLiveVaultRestored = onLiveVaultRestored;
    }

    public string KeyFingerprintSha256 => _keyFingerprintSha256;

    public static string ComputeKeyFingerprintSha256(string passphrase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);
        var bytes = Encoding.UTF8.GetBytes($"godha-vault-key-fp-v1|{passphrase}");
        try
        {
            return Convert.ToHexStringLower(SHA256.HashData(bytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public static string ComputeKeyFingerprintSha256(ReadOnlySpan<byte> rawKey32)
    {
        if (rawKey32.Length != 32)
            throw new ArgumentException("SQLCipher raw key must be exactly 32 bytes.", nameof(rawKey32));

        var prefix = "godha-vault-key-fp-v1|raw|"u8;
        var buffer = new byte[prefix.Length + rawKey32.Length];
        try
        {
            prefix.CopyTo(buffer);
            rawKey32.CopyTo(buffer.AsSpan(prefix.Length));
            return Convert.ToHexStringLower(SHA256.HashData(buffer));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    public Task<long> EstimateBackupSizeBytesAsync(
        string liveVaultDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(liveVaultDirectory);

        var liveDir = Path.GetFullPath(liveVaultDirectory);
        var dbPath = Path.Combine(liveDir, VaultDatabaseFileName);
        if (!File.Exists(dbPath))
        {
            // Baseline empty encrypted Godha SQLCipher vault (~64 KiB)
            return Task.FromResult(64L * 1024L);
        }

        long total = 0;
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = dbPath + suffix;
            if (File.Exists(path))
                total += new FileInfo(path).Length;
        }

        return Task.FromResult(Math.Max(total, 4096L));
    }

    public Task ExportConsistentBackupSnapshotAsync(
        string liveVaultDirectory,
        string stagingDirectory,
        InnvtBackupMigrationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(liveVaultDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);
        ArgumentNullException.ThrowIfNull(request);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(_keyFingerprintSha256),
                Encoding.ASCII.GetBytes(request.KeyFingerprintSha256.Trim().ToLowerInvariant())))
        {
            throw new InvalidDataException("Active vault key fingerprint does not match migration request.");
        }

        GodhaSqlCipherRuntime.EnsureInitialized();

        var liveDir = Path.GetFullPath(liveVaultDirectory);
        var stageDir = Path.GetFullPath(stagingDirectory);
        Directory.CreateDirectory(liveDir);
        Directory.CreateDirectory(stageDir);

        var sourceDbPath = Path.Combine(liveDir, VaultDatabaseFileName);
        if (!File.Exists(sourceDbPath))
        {
            // Initialize an encrypted v2 Godha baseline so live destination switches always back up a real encrypted DB
            InitializeBaselineEncryptedVault(sourceDbPath);
        }

        var stagedDbPath = Path.Combine(stageDir, VaultDatabaseFileName);
        DeleteSqliteAndSidecars(stagedDbPath);

        var srcConnStr = new SqliteConnectionStringBuilder
        {
            DataSource = sourceDbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString();

        var dstConnStr = new SqliteConnectionStringBuilder
        {
            DataSource = stagedDbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();

        using (var srcConn = new SqliteConnection(srcConnStr))
        using (var dstConn = new SqliteConnection(dstConnStr))
        {
            srcConn.Open();
            ApplyKeyPragma(srcConn);
            using (var ckpt = srcConn.CreateCommand())
            {
                ckpt.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                ckpt.ExecuteNonQuery();
            }

            dstConn.Open();
            ApplyKeyPragma(dstConn);

            srcConn.BackupDatabase(dstConn);

            // Normalize standalone backup copy to journal_mode=DELETE so zero -wal/-shm sidecars exist
            using (var jm = dstConn.CreateCommand())
            {
                jm.CommandText = "PRAGMA journal_mode = DELETE;";
                _ = jm.ExecuteScalar();
            }

            using (var ic = dstConn.CreateCommand())
            {
                ic.CommandText = "PRAGMA integrity_check;";
                var result = Convert.ToString(ic.ExecuteScalar());
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Staged encrypted backup failed SQLCipher integrity_check: '{result}'.");
            }
        }

        SqliteConnection.ClearAllPools();
        DeleteSidecarsOnly(stagedDbPath);

        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(stagedDbPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        if (!VerifyEncryptedSqliteReadOnly(stagedDbPath))
            throw new InvalidDataException("Staged encrypted SQLCipher backup failed post-export read-only verification.");

        return Task.CompletedTask;
    }

    public Task<bool> VerifyEncryptedBackupFileAsync(
        string backupFilePath,
        string expectedKeyFingerprintSha256,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(backupFilePath) || string.IsNullOrWhiteSpace(expectedKeyFingerprintSha256))
            return Task.FromResult(false);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(_keyFingerprintSha256),
                Encoding.ASCII.GetBytes(expectedKeyFingerprintSha256.Trim().ToLowerInvariant())))
        {
            return Task.FromResult(false);
        }

        var fullPath = Path.GetFullPath(backupFilePath);
        if (!File.Exists(fullPath))
            return Task.FromResult(false);

        var fileName = Path.GetFileName(fullPath);
        if (fileName.EndsWith("-wal", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("-shm", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith("-journal", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(false);
        }

        if (File.Exists(fullPath + "-wal") || File.Exists(fullPath + "-shm"))
            return Task.FromResult(false);

        return Task.FromResult(VerifyEncryptedSqliteReadOnly(fullPath));
    }

    public Task RestoreVerifiedBackupAsync(
        string sourceDirectory,
        string liveVaultDirectory,
        InnvtBackupArchiveManifest manifest,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(liveVaultDirectory);
        ArgumentNullException.ThrowIfNull(manifest);

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(_keyFingerprintSha256),
                Encoding.ASCII.GetBytes(manifest.KeyFingerprintSha256.Trim().ToLowerInvariant())))
        {
            throw new InvalidDataException("Backup manifest key fingerprint does not match active workspace key.");
        }

        var dbEntry = manifest.Files.FirstOrDefault(f =>
            string.Equals(Path.GetFileName(f.RelativePath), VaultDatabaseFileName, StringComparison.OrdinalIgnoreCase))
            ?? manifest.Files.FirstOrDefault();
        if (dbEntry is null)
            throw new InvalidDataException("Verified backup manifest contains no encrypted database file.");

        var sourceFull = Path.GetFullPath(Path.Combine(sourceDirectory, dbEntry.RelativePath));
        if (!VerifyEncryptedSqliteReadOnly(sourceFull))
            throw new InvalidDataException("Source backup failed read-only SQLCipher integrity verification before restore.");

        var liveDir = Path.GetFullPath(liveVaultDirectory);
        Directory.CreateDirectory(liveDir);
        var liveDbPath = Path.Combine(liveDir, VaultDatabaseFileName);

        SqliteConnection.ClearAllPools();
        DeleteSidecarsOnly(liveDbPath);

        var bytes = File.ReadAllBytes(sourceFull);
        GodhaPqcSnapshotEncryptionHook.WriteFileAtomically0600(liveDir, liveDbPath, bytes);

        if (!VerifyEncryptedSqliteReadOnly(liveDbPath))
            throw new InvalidDataException("Restored live SQLCipher vault failed post-restore integrity verification.");

        _onLiveVaultRestored?.Invoke(liveDbPath);
        return Task.CompletedTask;
    }

    private void InitializeBaselineEncryptedVault(string dbPath)
    {
        GodhaSqlCipherRuntime.EnsureInitialized();
        var connStr = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();

        using var conn = new SqliteConnection(connStr);
        conn.Open();
        ApplyKeyPragma(conn);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = GodhaDatabaseSchemaCatalog.V1SchemaSql + "\n" + GodhaDatabaseSchemaCatalog.V2SchemaSql + "\nPRAGMA user_version = 2;";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
    }

    private bool VerifyEncryptedSqliteReadOnly(string dbPath)
    {
        try
        {
            GodhaSqlCipherRuntime.EnsureInitialized();
            var info = new FileInfo(dbPath);
            if (!info.Exists || info.Length == 0)
                return false;

            var connStr = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString();

            using var conn = new SqliteConnection(connStr);
            conn.Open();
            ApplyKeyPragma(conn);

            using (var jmCmd = conn.CreateCommand())
            {
                jmCmd.CommandText = "PRAGMA journal_mode;";
                var jm = Convert.ToString(jmCmd.ExecuteScalar());
                if (string.Equals(jm, "wal", StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            using (var masterCmd = conn.CreateCommand())
            {
                masterCmd.CommandText = "SELECT count(*) FROM sqlite_master;";
                _ = masterCmd.ExecuteScalar();
            }

            using (var icCmd = conn.CreateCommand())
            {
                icCmd.CommandText = "PRAGMA integrity_check;";
                var ic = Convert.ToString(icCmd.ExecuteScalar());
                return string.Equals(ic, "ok", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void ApplyKeyPragma(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = _keyPragmaSql;
        cmd.ExecuteNonQuery();
    }

    private static void DeleteSqliteAndSidecars(string dbPath)
    {
        if (File.Exists(dbPath))
            File.Delete(dbPath);
        DeleteSidecarsOnly(dbPath);
    }

    private static void DeleteSidecarsOnly(string dbPath)
    {
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var sidecar = dbPath + suffix;
            if (File.Exists(sidecar))
                File.Delete(sidecar);
        }
    }
}
