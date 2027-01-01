// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Security.Cryptography;
using Godha.Core.Services;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Core.Protection;

namespace Godha.Infrastructure.Storage;

/// <summary>
/// Coordinates Wave 35 key custody continuity for <b>Godha</b> (<c>com.godha.app</c>),
/// wrapping OS key custody providers with <see cref="CustodyUpgradeMasterKeyProvider"/> so
/// future <c>ad-hoc -> Developer ID Team-ID signed</c> macOS upgrades promote local <c>0600</c>
/// keys atomically with readback verification and zero data loss.
/// </summary>
public static class GodhaKeyCustodyCoordinator
{
    public const string DefaultMasterKeyAccountName = "godha-master-kek-v1";
    public static readonly InnvtAppIdentity AppIdentity = new("godha", "Godha", "com.godha.app");

    public static CustodyUpgradeMasterKeyProvider CreateUpgradingProvider(
        ICustodyTransferMasterKeyProvider osPrimaryProvider,
        string vaultDirectory,
        InnvtSecureStorageCustodyMode legacyLocalMode = InnvtSecureStorageCustodyMode.MacOsAdHocLocal0600)
    {
        ArgumentNullException.ThrowIfNull(osPrimaryProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultDirectory);
        var legacyLocal = new Local0600MasterKeyProvider(vaultDirectory, legacyLocalMode);
        return new CustodyUpgradeMasterKeyProvider(osPrimaryProvider, legacyLocal, vaultDirectory);
    }

    public static Local0600MasterKeyProvider CreateLocal0600Provider(
        string vaultDirectory,
        InnvtSecureStorageCustodyMode custodyMode = InnvtSecureStorageCustodyMode.MacOsAdHocLocal0600)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultDirectory);
        return new Local0600MasterKeyProvider(vaultDirectory, custodyMode);
    }
}

/// <summary>
/// Optional CNSA 2.0 (<c>INNVTKE1</c> ML-KEM-1024 + AES-256-GCM + ML-DSA-87) encryption hook
/// implementing <see cref="IInnvtBackupEncryptionHook"/> for sealing pre-migration database
/// safety snapshots at rest via <see cref="GodhaPqcBackupEngine"/>.
/// </summary>
public sealed class GodhaPqcSnapshotEncryptionHook : IInnvtBackupEncryptionHook, IDisposable
{
    private readonly GodhaPqcBackupEngine _engine;
    private readonly byte[] _kemPublicKey;
    private readonly byte[] _kemPrivateKey;
    private readonly byte[] _signingPublicKey;
    private readonly byte[] _signingPrivateKey;
    private bool _disposed;

    public GodhaPqcSnapshotEncryptionHook(
        byte[] kemPublicKey,
        byte[] kemPrivateKey,
        byte[] signingPublicKey,
        byte[] signingPrivateKey,
        GodhaPqcBackupEngine? engine = null)
    {
        ArgumentNullException.ThrowIfNull(kemPublicKey);
        ArgumentNullException.ThrowIfNull(kemPrivateKey);
        ArgumentNullException.ThrowIfNull(signingPublicKey);
        ArgumentNullException.ThrowIfNull(signingPrivateKey);

        _engine = engine ?? new GodhaPqcBackupEngine();
        _kemPublicKey = (byte[])kemPublicKey.Clone();
        _kemPrivateKey = (byte[])kemPrivateKey.Clone();
        _signingPublicKey = (byte[])signingPublicKey.Clone();
        _signingPrivateKey = (byte[])signingPrivateKey.Clone();
    }

    public async ValueTask<string> ProtectSnapshotAsync(
        string plaintextSnapshotPath,
        string destinationDirectory,
        string snapshotBaseName,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var plaintext = await File.ReadAllBytesAsync(plaintextSnapshotPath, cancellationToken).ConfigureAwait(false);
        try
        {
            var archiveFileName = $"{snapshotBaseName}.innvtke1.bin";
            var archive = _engine.CreateEncryptedBackup(
                plaintextPayload: plaintext,
                recipientMlKem1024PublicKey: _kemPublicKey,
                signerMlDsa87PrivateKey: _signingPrivateKey,
                signerMlDsa87PublicKey: _signingPublicKey,
                providerId: "PreMigrationSnapshot",
                cadence: "AutomaticPreUpgrade",
                appVersion: GodhaOnboardingContentCatalog.CurrentAppVersion,
                archiveFileName: archiveFileName);

            var destDir = Path.GetFullPath(destinationDirectory);
            var protectedPath = Path.Combine(destDir, archiveFileName);
            var manifestPath = Path.Combine(destDir, $"{snapshotBaseName}.innvtke1.json");

            WriteFileAtomically0600(destDir, protectedPath, archive.HybridEnvelopeBytes);
            WriteFileAtomically0600(destDir, manifestPath, System.Text.Encoding.UTF8.GetBytes(archive.ManifestJson));
            return protectedPath;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public async ValueTask RestoreProtectedSnapshotAsync(
        string protectedSnapshotPath,
        string destinationPlaintextPath,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var envelope = await File.ReadAllBytesAsync(protectedSnapshotPath, cancellationToken).ConfigureAwait(false);
        var manifestPath = protectedSnapshotPath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
            ? protectedSnapshotPath[..^4] + ".json"
            : protectedSnapshotPath + ".json";
        var manifestJson = await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);

        if (!_engine.TryVerifyAndRestoreBackup(envelope, manifestJson, _kemPrivateKey, _signingPublicKey, out var restored, out _))
        {
            throw new CryptographicException("Failed to verify or decrypt CNSA 2.0 pre-migration snapshot.");
        }

        try
        {
            var destDir = Path.GetDirectoryName(Path.GetFullPath(destinationPlaintextPath))!;
            WriteFileAtomically0600(destDir, destinationPlaintextPath, restored);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(restored);
        }
    }

    public static void WriteFileAtomically0600(string directoryPath, string destinationPath, byte[] bytes)
    {
        Directory.CreateDirectory(directoryPath);
        var tmpPath = Path.Combine(directoryPath, $".godha-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tmpPath, bytes);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tmpPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmpPath, destinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        CryptographicOperations.ZeroMemory(_kemPrivateKey);
        CryptographicOperations.ZeroMemory(_signingPrivateKey);
    }
}
