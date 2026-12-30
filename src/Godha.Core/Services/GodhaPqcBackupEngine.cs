// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godha.Core.Crypto;
using Innvt.Framework.Contracts.Crypto;

namespace Godha.Core.Services;

/// <summary>
/// Authenticated NSA CNSA 2.0 Post-Quantum backup manifest persisted alongside each encrypted
/// <c>INNVTKE1</c> archive (FIPS 203 <c>ML-KEM-1024</c> + HKDF-SHA-512 + <c>AES-256-GCM</c>,
/// signed with FIPS 204 <c>ML-DSA-87</c> under context <c>godha-backup-v1</c>).
/// </summary>
public sealed record GodhaEncryptedBackupManifest(
    int SchemaVersion,
    string ApplicationId,
    string AppVersion,
    string ProviderId,
    string Cadence,
    string ArchiveFileName,
    string HybridEnvelopeMagic,
    string KemAlgorithm,
    string AeadAlgorithm,
    string SignatureAlgorithm,
    string SignatureContext,
    string ArchiveSha512Hex,
    int CiphertextBytes,
    DateTimeOffset CreatedAtUtc,
    string MlDsa87PublicKeyBase64,
    string MlDsa87SignatureBase64);

/// <summary>Sealed CNSA 2.0 encrypted backup archive ready to write to local or personal cloud-drive storage.</summary>
public sealed record GodhaEncryptedBackupArchive(
    GodhaEncryptedBackupManifest Manifest,
    string ManifestJson,
    byte[] HybridEnvelopeBytes);

/// <summary>Result of writing an encrypted CNSA 2.0 backup archive and portable manifests to disk.</summary>
public sealed record GodhaWrittenBackupReceipt(
    string TargetDirectory,
    string ArchiveFilePath,
    string ManifestFilePath,
    string ArchiveSha512Hex,
    int CiphertextBytes,
    string ProviderId,
    string Cadence,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Cross-platform NSA CNSA 2.0 Post-Quantum encrypted backup engine for <b>Godha</b> wired into
/// <see cref="IPqcCryptoProvider"/> (<c>Innvt.Framework.Contracts.Crypto</c>):
/// <list type="bullet">
///   <item>FIPS 203 <c>ML-KEM-1024</c> + HKDF-SHA-512 + <c>AES-256-GCM</c> (<c>INNVTKE1</c> hybrid envelope).</item>
///   <item>FIPS 204 <c>ML-DSA-87</c> manifest authentication (domain context <c>godha-backup-v1</c>).</item>
///   <item>SHA-512 archive integrity digest and domain-separated AAD binding provider + cadence.</item>
///   <item>Strictly refuses <c>InnvtOneFuture</c> until paid Innvt One Cloud Sync launches via <c>Framework</c>.</item>
/// </list>
/// </summary>
public sealed class GodhaPqcBackupEngine
{
    public const int CurrentSchemaVersion = 1;
    public const string ApplicationId = "com.godha.app";
    public const string BackupSignatureContext = "godha-backup-v1";
    public const string DefaultArchiveFileName = "godha-vault-backup.pqc.bin";
    public const string DefaultManifestFileName = "godha-backup.manifest.v1.json";

    private static readonly byte[] BackupSignatureContextUtf8 = Encoding.UTF8.GetBytes(BackupSignatureContext);
    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly IPqcCryptoProvider _crypto;

    public GodhaPqcBackupEngine(IPqcCryptoProvider? cryptoProvider = null)
    {
        _crypto = cryptoProvider ?? GodhaEd25519.Provider;
    }

    public (byte[] PublicKey, byte[] PrivateKey) GenerateBackupKemKeyPair() =>
        _crypto.GenerateMlKem1024KeyPair();

    public (byte[] PublicKey, byte[] PrivateKey) GenerateBackupSigningKeyPair() =>
        _crypto.GenerateSigningKeyPair(InnvtPqcSignatureAlgorithm.MlDsa87);

    public GodhaEncryptedBackupArchive CreateEncryptedBackup(
        ReadOnlySpan<byte> plaintextPayload,
        ReadOnlySpan<byte> recipientMlKem1024PublicKey,
        ReadOnlySpan<byte> signerMlDsa87PrivateKey,
        ReadOnlySpan<byte> signerMlDsa87PublicKey,
        string providerId,
        string cadence,
        string appVersion = GodhaOnboardingContentCatalog.CurrentAppVersion,
        string archiveFileName = DefaultArchiveFileName,
        DateTimeOffset? createdAtUtc = null)
    {
        if (plaintextPayload.IsEmpty)
            throw new ArgumentException("Backup payload cannot be empty.", nameof(plaintextPayload));
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(cadence);
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);
        ValidateLeafFileName(archiveFileName, nameof(archiveFileName));

        var normalizedProvider = providerId.Trim();
        if (string.Equals(normalizedProvider, "InnvtOneFuture", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Innvt One Cloud Sync is Coming Soon (paid subscription delivered exclusively via Framework) and cannot yet be used as an active backup destination.");
        }

        var normalizedCadence = cadence.Trim();
        var normalizedVersion = appVersion.Trim();
        var timestampUtc = (createdAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();

        var aadBytes = BuildAssociatedData(normalizedVersion, normalizedProvider, normalizedCadence);
        var envelopeBytes = _crypto.SealHybridEnvelope(recipientMlKem1024PublicKey, plaintextPayload, aadBytes);
        var archiveSha512Hex = Convert.ToHexString(_crypto.HashSha512(envelopeBytes)).ToLowerInvariant();

        var canonicalSigningBytes = BuildCanonicalManifestSigningBytes(
            CurrentSchemaVersion,
            ApplicationId,
            normalizedVersion,
            normalizedProvider,
            normalizedCadence,
            archiveFileName,
            archiveSha512Hex,
            envelopeBytes.Length,
            timestampUtc);

        var signatureBytes = _crypto.Sign(
            InnvtPqcSignatureAlgorithm.MlDsa87,
            signerMlDsa87PrivateKey,
            canonicalSigningBytes,
            BackupSignatureContextUtf8);

        var manifest = new GodhaEncryptedBackupManifest(
            SchemaVersion: CurrentSchemaVersion,
            ApplicationId: ApplicationId,
            AppVersion: normalizedVersion,
            ProviderId: normalizedProvider,
            Cadence: normalizedCadence,
            ArchiveFileName: archiveFileName,
            HybridEnvelopeMagic: "INNVTKE1",
            KemAlgorithm: "ML-KEM-1024",
            AeadAlgorithm: "AES-256-GCM",
            SignatureAlgorithm: "ML-DSA-87",
            SignatureContext: BackupSignatureContext,
            ArchiveSha512Hex: archiveSha512Hex,
            CiphertextBytes: envelopeBytes.Length,
            CreatedAtUtc: timestampUtc,
            MlDsa87PublicKeyBase64: Convert.ToBase64String(signerMlDsa87PublicKey),
            MlDsa87SignatureBase64: Convert.ToBase64String(signatureBytes));

        var manifestJson = JsonSerializer.Serialize(manifest, IndentedJsonOptions);
        return new GodhaEncryptedBackupArchive(manifest, manifestJson, envelopeBytes);
    }

    public bool TryVerifyAndRestoreBackup(
        ReadOnlySpan<byte> hybridEnvelopeBytes,
        string manifestJson,
        ReadOnlySpan<byte> recipientMlKem1024PrivateKey,
        ReadOnlySpan<byte> expectedSignerMlDsa87PublicKey,
        out byte[] restoredPlaintext,
        out GodhaEncryptedBackupManifest? verifiedManifest)
    {
        restoredPlaintext = [];
        verifiedManifest = null;

        if (hybridEnvelopeBytes.IsEmpty || string.IsNullOrWhiteSpace(manifestJson))
            return false;

        GodhaEncryptedBackupManifest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<GodhaEncryptedBackupManifest>(manifestJson, IndentedJsonOptions);
        }
        catch (JsonException)
        {
            return false;
        }

        if (parsed is null
            || parsed.SchemaVersion != CurrentSchemaVersion
            || !string.Equals(parsed.ApplicationId, ApplicationId, StringComparison.Ordinal)
            || !string.Equals(parsed.HybridEnvelopeMagic, "INNVTKE1", StringComparison.Ordinal)
            || !string.Equals(parsed.KemAlgorithm, "ML-KEM-1024", StringComparison.Ordinal)
            || !string.Equals(parsed.AeadAlgorithm, "AES-256-GCM", StringComparison.Ordinal)
            || !string.Equals(parsed.SignatureAlgorithm, "ML-DSA-87", StringComparison.Ordinal)
            || !string.Equals(parsed.SignatureContext, BackupSignatureContext, StringComparison.Ordinal)
            || string.Equals(parsed.ProviderId, "InnvtOneFuture", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(parsed.ArchiveSha512Hex)
            || string.IsNullOrWhiteSpace(parsed.MlDsa87PublicKeyBase64)
            || string.IsNullOrWhiteSpace(parsed.MlDsa87SignatureBase64)
            || parsed.CiphertextBytes != hybridEnvelopeBytes.Length)
        {
            return false;
        }

        byte[] declaredPubKey;
        byte[] declaredSig;
        try
        {
            declaredPubKey = Convert.FromBase64String(parsed.MlDsa87PublicKeyBase64);
            declaredSig = Convert.FromBase64String(parsed.MlDsa87SignatureBase64);
        }
        catch (FormatException)
        {
            return false;
        }

        if (!declaredPubKey.AsSpan().SequenceEqual(expectedSignerMlDsa87PublicKey))
            return false;

        var actualSha512Hex = Convert.ToHexString(_crypto.HashSha512(hybridEnvelopeBytes)).ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actualSha512Hex),
                Encoding.ASCII.GetBytes(parsed.ArchiveSha512Hex)))
        {
            return false;
        }

        var canonicalSigningBytes = BuildCanonicalManifestSigningBytes(
            parsed.SchemaVersion,
            parsed.ApplicationId,
            parsed.AppVersion,
            parsed.ProviderId,
            parsed.Cadence,
            parsed.ArchiveFileName,
            parsed.ArchiveSha512Hex,
            parsed.CiphertextBytes,
            parsed.CreatedAtUtc.ToUniversalTime());

        if (!_crypto.Verify(
                InnvtPqcSignatureAlgorithm.MlDsa87,
                expectedSignerMlDsa87PublicKey,
                canonicalSigningBytes,
                declaredSig,
                BackupSignatureContextUtf8))
        {
            return false;
        }

        var aadBytes = BuildAssociatedData(parsed.AppVersion, parsed.ProviderId, parsed.Cadence);
        if (!_crypto.TryOpenHybridEnvelope(recipientMlKem1024PrivateKey, hybridEnvelopeBytes, aadBytes, out var plaintext))
            return false;

        restoredPlaintext = plaintext;
        verifiedManifest = parsed;
        return true;
    }

    public static GodhaWrittenBackupReceipt WriteBackupToDirectory(
        string targetDirectory,
        GodhaEncryptedBackupArchive archive,
        string? portableFrameworkManifestJson = null,
        string portableFrameworkManifestFileName = "innvt-backup.manifest.v1.json")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);
        ArgumentNullException.ThrowIfNull(archive);
        ValidateLeafFileName(archive.Manifest.ArchiveFileName, nameof(archive));
        ValidateLeafFileName(portableFrameworkManifestFileName, nameof(portableFrameworkManifestFileName));

        var fullDir = Path.GetFullPath(targetDirectory);
        Directory.CreateDirectory(fullDir);

        var archivePath = Path.Combine(fullDir, archive.Manifest.ArchiveFileName);
        var manifestPath = Path.Combine(fullDir, DefaultManifestFileName);

        WriteFileAtomically0600(fullDir, archivePath, archive.HybridEnvelopeBytes);
        WriteFileAtomically0600(fullDir, manifestPath, Encoding.UTF8.GetBytes(archive.ManifestJson + "\n"));

        if (!string.IsNullOrWhiteSpace(portableFrameworkManifestJson))
        {
            var portablePath = Path.Combine(fullDir, portableFrameworkManifestFileName);
            WriteFileAtomically0600(fullDir, portablePath, Encoding.UTF8.GetBytes(portableFrameworkManifestJson + "\n"));
        }

        return new GodhaWrittenBackupReceipt(
            TargetDirectory: fullDir,
            ArchiveFilePath: archivePath,
            ManifestFilePath: manifestPath,
            ArchiveSha512Hex: archive.Manifest.ArchiveSha512Hex,
            CiphertextBytes: archive.Manifest.CiphertextBytes,
            ProviderId: archive.Manifest.ProviderId,
            Cadence: archive.Manifest.Cadence,
            CreatedAtUtc: archive.Manifest.CreatedAtUtc);
    }

    private static byte[] BuildAssociatedData(string appVersion, string providerId, string cadence) =>
        Encoding.UTF8.GetBytes($"godha-pqc-backup-v1|{ApplicationId}|{appVersion}|{providerId}|{cadence}");

    private static byte[] BuildCanonicalManifestSigningBytes(
        int schemaVersion,
        string appId,
        string appVersion,
        string providerId,
        string cadence,
        string archiveFileName,
        string archiveSha512Hex,
        int ciphertextBytes,
        DateTimeOffset createdAtUtc)
    {
        var canonical =
            $"godha-backup-manifest-v1|{schemaVersion}|{appId}|{appVersion}|{providerId}|{cadence}|{archiveFileName}|INNVTKE1|ML-KEM-1024|AES-256-GCM|ML-DSA-87|{archiveSha512Hex}|{ciphertextBytes}|{createdAtUtc:O}";
        return Encoding.UTF8.GetBytes(canonical);
    }

    private static void WriteFileAtomically0600(string directory, string finalPath, byte[] bytes)
    {
        var tmpPath = Path.Combine(directory, $".{Path.GetFileName(finalPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tmpPath, bytes);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tmpPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(tmpPath, finalPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
        }
    }

    private static void ValidateLeafFileName(string fileName, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName, paramName);
        if (fileName is "." or ".." || fileName.IndexOfAny(['/', '\\', '\0']) >= 0)
            throw new ArgumentException("File name must be a single safe leaf name.", paramName);
    }
}
