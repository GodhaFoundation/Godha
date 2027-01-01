// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Godha Foundation contributors.

using System.Security.Cryptography;
using System.Text;
using Godha.Core.Services;
using Innvt.Framework.Contracts.Onboarding;

namespace Godha.Core.Tests;

public sealed class GodhaWave33OnboardingAndBackupTests
{
    [Fact]
    public void Cnsa2_Pqc_Backup_Engine_RoundTrip_Seals_Verifies_Restores_And_Rejects_Tamper_And_InnvtOneFuture()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-pqc-backup-{Guid.NewGuid():N}");
        try
        {
            var engine = new GodhaPqcBackupEngine();
            var (kemPub, kemPriv) = engine.GenerateBackupKemKeyPair();
            var (sigPub, sigPriv) = engine.GenerateBackupSigningKeyPair();
            var (_, wrongKemPriv) = engine.GenerateBackupKemKeyPair();
            var (wrongSigPub, _) = engine.GenerateBackupSigningKeyPair();

            var payloadText = "{\"schema\":\"godha.pqc.backup.snapshot.v1\",\"match\":\"state-68th\",\"leader\":\"Ananya Nair\",\"scoreTenths\":6314}";
            var payloadBytes = Encoding.UTF8.GetBytes(payloadText);

            // InnvtOneFuture MUST be rejected until paid subscription launches via Framework
            Assert.Throws<InvalidOperationException>(() =>
                engine.CreateEncryptedBackup(
                    payloadBytes, kemPub, sigPriv, sigPub,
                    providerId: "InnvtOneFuture",
                    cadence: "Daily"));

            var archive = engine.CreateEncryptedBackup(
                payloadBytes,
                kemPub,
                sigPriv,
                sigPub,
                providerId: "AppleICloudDrive",
                cadence: "Daily",
                appVersion: "0.1.0");

            Assert.Equal("INNVTKE1", archive.Manifest.HybridEnvelopeMagic);
            Assert.Equal("ML-KEM-1024", archive.Manifest.KemAlgorithm);
            Assert.Equal("AES-256-GCM", archive.Manifest.AeadAlgorithm);
            Assert.Equal("ML-DSA-87", archive.Manifest.SignatureAlgorithm);
            Assert.Equal("godha-backup-v1", archive.Manifest.SignatureContext);
            Assert.Equal(128, archive.Manifest.ArchiveSha512Hex.Length);

            var receipt = GodhaPqcBackupEngine.WriteBackupToDirectory(
                tempDir,
                archive,
                portableFrameworkManifestJson: "{\"schemaVersion\":1,\"applicationId\":\"com.godha.app\"}");

            Assert.True(File.Exists(receipt.ArchiveFilePath));
            Assert.True(File.Exists(receipt.ManifestFilePath));
            Assert.True(File.Exists(Path.Combine(tempDir, "innvt-backup.manifest.v1.json")));

            var diskEnvelope = File.ReadAllBytes(receipt.ArchiveFilePath);
            var diskManifest = File.ReadAllText(receipt.ManifestFilePath);

            // Valid disk restore succeeds byte-for-byte
            var ok = engine.TryVerifyAndRestoreBackup(
                diskEnvelope, diskManifest, kemPriv, sigPub, out var restored, out var verifiedManifest);
            Assert.True(ok);
            Assert.NotNull(verifiedManifest);
            Assert.Equal("AppleICloudDrive", verifiedManifest!.ProviderId);
            Assert.Equal(payloadText, Encoding.UTF8.GetString(restored));

            // 1. 1-byte ciphertext tamper -> FAIL CLOSED
            var tamperedEnvelope = (byte[])diskEnvelope.Clone();
            tamperedEnvelope[^1] ^= 0x01;
            Assert.False(engine.TryVerifyAndRestoreBackup(
                tamperedEnvelope, diskManifest, kemPriv, sigPub, out _, out _));

            // 2. Manifest metadata tamper -> FAIL CLOSED (ML-DSA-87 + AAD)
            var tamperedManifest = diskManifest.Replace("AppleICloudDrive", "GoogleDrive", StringComparison.Ordinal);
            Assert.False(engine.TryVerifyAndRestoreBackup(
                diskEnvelope, tamperedManifest, kemPriv, sigPub, out _, out _));

            // 3. Wrong ML-KEM-1024 decryption key -> FAIL CLOSED
            Assert.False(engine.TryVerifyAndRestoreBackup(
                diskEnvelope, diskManifest, wrongKemPriv, sigPub, out _, out _));

            // 4. Wrong ML-DSA-87 signing verification key -> FAIL CLOSED
            Assert.False(engine.TryVerifyAndRestoreBackup(
                diskEnvelope, diskManifest, kemPriv, wrongSigPub, out _, out _));

            CryptographicOperations.ZeroMemory(kemPriv);
            CryptographicOperations.ZeroMemory(sigPriv);
            CryptographicOperations.ZeroMemory(wrongKemPriv);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Apache2_OpenSource_Contract_Onboarding_Gate_Enforces_ThreeState_Startup_And_Backup_Detection()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-oss-onboarding-{Guid.NewGuid():N}");
        try
        {
            var adapter = GodhaOssOnboardingAdapter.CreateFileBacked(tempDir);

            // 1. Fresh state -> FirstTimeOnboarding (persistent)
            Assert.Equal(InnvtContractStartupRoute.FirstTimeOnboarding, adapter.EvaluateStartupRoute("0.1.0", hasWhatsNewContent: true));

            // 2. InnvtOneFuture and empty CustomFolder are rejected
            Assert.Throws<ArgumentException>(() =>
                adapter.CompleteOnboarding(InnvtContractBackupProvider.InnvtOneFuture));
            Assert.Throws<ArgumentException>(() =>
                adapter.CompleteOnboarding(InnvtContractBackupProvider.CustomFolder, customBackupDirectory: "  "));

            // 3. Complete onboarding -> WorkspaceReady on same version across reload
            var completed = adapter.CompleteOnboarding(
                InnvtContractBackupProvider.GoogleDrive,
                InnvtContractBackupCadence.Weekly,
                currentAppVersion: "0.1.0");
            Assert.True(completed.HasCompletedOnboarding);
            Assert.Equal(InnvtContractBackupProvider.GoogleDrive, completed.SelectedBackupProvider);

            var reloadedSameVersion = GodhaOssOnboardingAdapter.CreateFileBacked(tempDir);
            Assert.Equal(InnvtContractStartupRoute.WorkspaceReady, reloadedSameVersion.EvaluateStartupRoute("0.1.0", hasWhatsNewContent: true));

            // 4. Version bump -> WhatsNewUpdate ONCE, then WorkspaceReady after MarkWhatsNewSeen
            Assert.Equal(InnvtContractStartupRoute.WhatsNewUpdate, reloadedSameVersion.EvaluateStartupRoute("0.2.0", hasWhatsNewContent: true));
            reloadedSameVersion.MarkWhatsNewSeen("0.2.0");

            var reloadedAfterWhatsNew = GodhaOssOnboardingAdapter.CreateFileBacked(tempDir);
            Assert.Equal(InnvtContractStartupRoute.WorkspaceReady, reloadedAfterWhatsNew.EvaluateStartupRoute("0.2.0", hasWhatsNewContent: true));

            // 5. Catalog copy, Wave 37 structured Terms highlights & OSS location detector sanity
            Assert.Equal(3, GodhaOnboardingContentCatalog.ContractStoryItems.Count);
            Assert.Equal(4, GodhaOnboardingContentCatalog.ContractTermsHighlights.Count);
            Assert.Equal("https://godha.innvt.in/legal/terms", GodhaOnboardingContentCatalog.FullTermsUrl);
            Assert.Equal(GodhaOnboardingContentCatalog.FullTermsUrl, GodhaOnboardingContentCatalog.ContractTermsSummaryOptions.FullTermsUrl);
            var whatsNew = GodhaOnboardingContentCatalog.GetContractWhatsNewRelease("0.1.0");
            Assert.Equal(3, whatsNew.Highlights.Count);
            Assert.Contains("DPDP Act 2023", GodhaOnboardingContentCatalog.FullAgreementText, StringComparison.Ordinal);
            Assert.Contains("Godha Connect", GodhaOnboardingContentCatalog.FullAgreementText, StringComparison.Ordinal);
            Assert.Contains("Innvt One", GodhaOnboardingContentCatalog.FullAgreementText, StringComparison.Ordinal);
            Assert.Contains("https://godha.innvt.in/legal/terms", GodhaOnboardingContentCatalog.FullAgreementText, StringComparison.Ordinal);
            Assert.DoesNotContain("Pre-Release Template", GodhaOnboardingContentCatalog.FullAgreementText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Private & Offline", GodhaOnboardingContentCatalog.WelcomeSubtitle, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Ankathattu", GodhaOnboardingContentCatalog.FullAgreementText, StringComparison.OrdinalIgnoreCase);

            var detected = GodhaOssOnboardingAdapter.DetectAvailableLocations(tempDir);
            Assert.Equal(5, detected.Count);
            Assert.Contains(detected, l => l.Provider == InnvtContractBackupProvider.LocalOnly && l.IsAvailable);
            Assert.Contains(detected, l => l.Provider == InnvtContractBackupProvider.CustomFolder && l.IsAvailable);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Wave34_OpenSource_Contract_ResetForFreshStart_And_LegacyTerms_Guard_Enforced()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"godha-wave34-oss-{Guid.NewGuid():N}");
        try
        {
            Assert.True(GodhaOssOnboardingAdapter.RequiresInitialTermsAcceptance(null));
            Assert.True(GodhaOssOnboardingAdapter.RequiresInitialTermsAcceptance("  "));
            Assert.True(GodhaOssOnboardingAdapter.RequiresInitialTermsAcceptance("legacy-2026"));
            Assert.True(GodhaOssOnboardingAdapter.RequiresInitialTermsAcceptance("LEGACY-pre-wave33"));
            Assert.False(GodhaOssOnboardingAdapter.RequiresInitialTermsAcceptance(GodhaOnboardingContentCatalog.CurrentTermsVersion));

            var adapter = GodhaOssOnboardingAdapter.CreateFileBacked(tempDir);

            // 1. Persisted legacy-* terms version MUST NEVER bypass Wave 33 Visual Onboarding
            adapter.CompleteOnboarding(
                InnvtContractBackupProvider.LocalOnly,
                InnvtContractBackupCadence.Daily,
                currentAppVersion: "0.1.0",
                acceptedTermsVersion: "legacy-2026-pre-wave33");
            Assert.Equal(
                InnvtContractStartupRoute.FirstTimeOnboarding,
                adapter.EvaluateStartupRoute("0.1.0", hasWhatsNewContent: true));

            var reloadedLegacy = GodhaOssOnboardingAdapter.CreateFileBacked(tempDir);
            Assert.Equal(
                InnvtContractStartupRoute.FirstTimeOnboarding,
                reloadedLegacy.EvaluateStartupRoute("0.1.0", hasWhatsNewContent: true));

            // 2. Completing with current terms -> WorkspaceReady; ResetForFreshStart() -> FirstTimeOnboarding
            reloadedLegacy.CompleteOnboarding(
                InnvtContractBackupProvider.LocalOnly,
                InnvtContractBackupCadence.Daily,
                currentAppVersion: "0.1.0",
                acceptedTermsVersion: GodhaOnboardingContentCatalog.CurrentTermsVersion);
            Assert.Equal(
                InnvtContractStartupRoute.WorkspaceReady,
                reloadedLegacy.EvaluateStartupRoute("0.1.0", hasWhatsNewContent: true));

            reloadedLegacy.ResetForFreshStart();
            Assert.Equal(
                InnvtContractStartupRoute.FirstTimeOnboarding,
                reloadedLegacy.EvaluateStartupRoute("0.1.0", hasWhatsNewContent: true));

            var reloadedAfterReset = GodhaOssOnboardingAdapter.CreateFileBacked(tempDir);
            Assert.Equal(
                InnvtContractStartupRoute.FirstTimeOnboarding,
                reloadedAfterReset.EvaluateStartupRoute("0.1.0", hasWhatsNewContent: true));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
