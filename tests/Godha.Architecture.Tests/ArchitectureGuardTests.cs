// SPDX-License-Identifier: MIT
// Copyright 2026 Godha / Innvt contributors.

using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Godha.Core.Crypto;
using Godha.Core.Domain;
using Godha.Core.Services;
using Godha.UI.Tokens;

namespace Godha.Architecture.Tests;

/// <summary>
/// Automated ecosystem governance &amp; boundary guard tests for Godha:
/// 1. Strict ava-only naming (zero retired legacy identifiers);
/// 2. Zero InnvtSpatialShell forks &amp; direct consumption of Framework GodhaBrandTokens.axaml;
/// 3. Framework brands.godha token parity &amp; WCAG AA/AAA validation;
/// 4. Framework Wave 31 PublicSource.json &amp; libava_mobile_ffi SHA-256 lockstep pin verification;
/// 5. Exact fixed-point scoring invariant (zero float/double fields in official Escores &amp; Karate score models);
/// 6. Declarative Sport &amp; Shotokan Discipline Rule Packs + frozen Godha Connect v1 contracts;
/// 7. Explicit macOS/Avalonia Application.Name = "Godha" &amp; Info.plist branding + zero legacy macOS login Keychain calls.
/// </summary>
public sealed class ArchitectureGuardTests
{
    private static string ResolveAppRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Godha.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Godha.slnx root directory.");
    }

    [Fact]
    public void Zero_Retired_Legacy_Identifiers_In_App_Repository()
    {
        var appRoot = ResolveAppRoot();
        var bannedA = new string(['j', 'o', 'v', 'i', 't', 'h']);
        var bannedB = new string(['h', 'e', 'r', 'm', 'e', 's']);
        var bannedC = new string(['o', 'p', 'e', 'n', 'c', 'o', 'd', 'e']);
        var violations = new List<string>();

        foreach (var file in Directory.EnumerateFiles(appRoot, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(appRoot, file);
            if (rel.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                rel.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith(".artifacts", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var b in new[] { bannedA, bannedB, bannedC })
            {
                if (rel.Contains(b, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"Path contains banned identifier: {rel}");
            }

            var ext = Path.GetExtension(file);
            if (ext is ".cs" or ".axaml" or ".csproj" or ".props" or ".targets" or ".json" or ".slnx" or ".plist" or ".xml")
            {
                var content = File.ReadAllText(file);
                foreach (var b in new[] { bannedA, bannedB, bannedC })
                {
                    if (content.Contains(b, StringComparison.OrdinalIgnoreCase))
                        violations.Add($"Content contains banned identifier: {rel}");
                }
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Zero_InnvtSpatialShell_Forks_And_Direct_Framework_Brand_Tokens_Used()
    {
        var appRoot = ResolveAppRoot();
        var uiRoot = Path.Combine(appRoot, "src", "Godha.UI");
        var appAxaml = File.ReadAllText(Path.Combine(uiRoot, "App.axaml"));
        var mainShellAxaml = File.ReadAllText(Path.Combine(uiRoot, "Views", "MainShellView.axaml"));

        Assert.Contains("avares://Innvt.Framework.Design/Themes/GodhaBrandTokens.axaml", appAxaml, StringComparison.Ordinal);
        Assert.Contains("avares://Innvt.Framework.Avalonia/Themes/InnvtSpatialShell.axaml", appAxaml, StringComparison.Ordinal);
        Assert.Contains("<fw:InnvtSpatialShell", mainShellAxaml, StringComparison.Ordinal);

        // Zero local forks of InnvtSpatialShell anywhere under src/
        var shellForks = Directory.EnumerateFiles(Path.Combine(appRoot, "src"), "*SpatialShell*.cs", SearchOption.AllDirectories).ToList();
        Assert.Empty(shellForks);

        // Zero Ava Rust source copying anywhere under Repositories/App
        var rustFiles = Directory.EnumerateFiles(appRoot, "*.rs", SearchOption.AllDirectories).ToList();
        Assert.Empty(rustFiles);
    }

    [Fact]
    public void Framework_Design_Tokens_Registers_Exact_Godha_Volt_Brand_And_Wcag_Passes()
    {
        var appRoot = ResolveAppRoot();
        var frameworkTokensPath = Path.GetFullPath(Path.Combine(appRoot, "..", "..", "..", "Framework", "design", "tokens.json"));
        Assert.True(File.Exists(frameworkTokensPath), $"Expected Framework tokens.json at {frameworkTokensPath}");

        using var doc = JsonDocument.Parse(File.ReadAllText(frameworkTokensPath));
        var godha = doc.RootElement.GetProperty("brands").GetProperty("godha");

        Assert.Equal("#4A6B00", godha.GetProperty("Accent").GetProperty("light").GetString());
        Assert.Equal("#C4F135", godha.GetProperty("Accent").GetProperty("dark").GetString());
        Assert.Equal("#FFFFFF", godha.GetProperty("OnAccent").GetProperty("light").GetString());
        Assert.Equal("#0D1202", godha.GetProperty("OnAccent").GetProperty("dark").GetString());
        Assert.Equal("#334155", godha.GetProperty("Secondary").GetProperty("light").GetString());
        Assert.Equal("#94A3B8", godha.GetProperty("Secondary").GetProperty("dark").GetString());
        Assert.Equal("#C2351A", godha.GetProperty("Reticle").GetProperty("light").GetString());
        Assert.Equal("#FF5C39", godha.GetProperty("Reticle").GetProperty("dark").GetString());
        Assert.Equal("#F7F9FA", godha.GetProperty("Canvas").GetProperty("light").GetString());
        Assert.Equal("#0B0E11", godha.GetProperty("Canvas").GetProperty("dark").GetString());

        var eval = GodhaDesignTokenBridge.EvaluateWcagOverlay();
        Assert.True(
            eval.IsValid,
            $"Brand overlay WCAG evaluation failed: {eval.RefusalReason} (light={eval.LightContrastRatio:F2}, dark={eval.DarkContrastRatio:F2})");
        Assert.True(eval.LightContrastRatio >= 4.5, $"Light contrast {eval.LightContrastRatio:F2} below WCAG AA 4.5:1");
        Assert.True(eval.DarkContrastRatio >= 7.0, $"Dark contrast {eval.DarkContrastRatio:F2} below WCAG AAA 7.0:1");
    }

    [Fact]
    public void Framework_PublicSource_Pin_Matches_Canonical_Wave31_Sha256()
    {
        var appRoot = ResolveAppRoot();
        var pinPath = Path.Combine(appRoot, "eng", "FrameworkPin.json");
        var publicSourcePath = Path.GetFullPath(Path.Combine(appRoot, "..", "..", "..", "Framework", "eng", "PublicSource.json"));
        var avaDylibPath = Path.GetFullPath(Path.Combine(appRoot, "..", "..", "..", "Framework", "artifacts", "native", "ava", "osx-arm64", "libava_mobile_ffi.dylib"));
        Assert.True(File.Exists(pinPath), $"Expected FrameworkPin.json at {pinPath}");
        Assert.True(File.Exists(publicSourcePath), $"Expected Framework PublicSource.json at {publicSourcePath}");
        Assert.True(File.Exists(avaDylibPath), $"Expected Framework libava_mobile_ffi.dylib at {avaDylibPath}");

        using var pinDoc = JsonDocument.Parse(File.ReadAllText(pinPath));
        var pinnedHash = pinDoc.RootElement.GetProperty("frameworkPublicSourceJsonSha256").GetString();
        Assert.False(string.IsNullOrWhiteSpace(pinnedHash));

        var actualBytes = File.ReadAllBytes(publicSourcePath);
        var actualHash = Convert.ToHexString(SHA256.HashData(actualBytes)).ToLowerInvariant();
        Assert.Equal(pinnedHash, actualHash);

        var pinnedAvaHash = pinDoc.RootElement.GetProperty("avaMobileFfi").GetProperty("sha256").GetString();
        var actualAvaHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(avaDylibPath))).ToLowerInvariant();
        Assert.Equal(pinnedAvaHash, actualAvaHash);
    }

    [Fact]
    public void Official_Score_Models_Prohibit_Floating_Point_Score_Properties()
    {
        Type[] scoreTypes =
        [
            typeof(FixedPointTenths),
            typeof(ScoreLedgerEvent),
            typeof(QualificationStanding),
            typeof(FinalsEliminationEntry),
            typeof(AcwrWorkloadEvaluation),
            typeof(GradingLedgerEvent),
            typeof(KataScoreEvaluation),
            typeof(KumiteBoutState)
        ];

        foreach (var type in scoreTypes)
        {
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Assert.NotEqual(typeof(float), prop.PropertyType);
                Assert.NotEqual(typeof(double), prop.PropertyType);
            }
        }
    }

    [Fact]
    public void Sport_Rule_Packs_Load_Declaratively_With_Zero_Hardcoded_Federation_Urls_In_Domain()
    {
        var appRoot = ResolveAppRoot();
        var domainFile = Path.Combine(appRoot, "src", "Godha.Core", "Domain", "SportsDomainModels.cs");
        var text = File.ReadAllText(domainFile);
        Assert.DoesNotContain("issf-sports.org", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("thenrai.in", text, StringComparison.OrdinalIgnoreCase);

        var registry = new SportRulePackRegistry();
        var issf = registry.GetIssf10mPack();
        var multi = registry.GetMultiSportPack();

        Assert.Equal(109, issf.MaxScoreFixed);
        Assert.Equal(60, issf.QualificationTotalShots);
        Assert.Equal(24, issf.FinalsTotalShots);
        Assert.True(issf.DualKeyRatificationRequired);
        Assert.True(multi.SupportedDisciplines.Length >= 5);
    }

    [Fact]
    public void Godha_Connect_Frozen_Contracts_And_Shotokan_Discipline_Pack_V2_Are_Valid()
    {
        var appRoot = ResolveAppRoot();
        var contractsDir = Path.GetFullPath(Path.Combine(appRoot, "..", "..", "docs", "contracts"));
        Assert.True(File.Exists(Path.Combine(contractsDir, "godha-connect-v1.openapi.yaml")));
        Assert.True(File.Exists(Path.Combine(contractsDir, "shotokan-karate-kyu-dan-v1.schema.json")));
        Assert.True(File.Exists(Path.Combine(contractsDir, "godha-connect-webhooks-v1.schema.json")));

        var shotokan = ShotokanKarateEngine.LoadDefaultEmbeddedPack();
        Assert.Equal("godha.discipline-pack.v2", shotokan.SchemaVersion);
        Assert.Equal("shotokan-karate-kyu-dan-v1", shotokan.PackId);
        Assert.Equal("puliyanmakkal-shotokan", shotokan.TenantSlug);
        Assert.True(shotokan.DualKeyRatificationRequired);
        Assert.True(shotokan.MinimumExaminerSigners >= 2);
        Assert.True(shotokan.Ranks.Length >= 10);
    }

    [Fact]
    public void Macos_Application_Name_And_Zero_Legacy_Keychain_Calls_Enforced()
    {
        var appRoot = ResolveAppRoot();
        var appAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "App.axaml"));
        var appCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "App.axaml.cs"));
        var desktopProgram = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Desktop", "Program.cs"));
        var macInfoPlist = File.ReadAllText(Path.Combine(appRoot, "packaging", "macos", "Info.plist"));

        Assert.Contains("Name=\"Godha\"", appAxaml, StringComparison.Ordinal);
        Assert.Contains("Name = \"Godha\";", appCs, StringComparison.Ordinal);
        Assert.Contains("Name = \"Godha\";", desktopProgram, StringComparison.Ordinal);
        Assert.Contains("InnvtDesktopBootstrap.StartDesktopLifetime", desktopProgram, StringComparison.Ordinal);
        Assert.Contains("new(\"godha\", \"Godha\", \"com.godha.app\")", desktopProgram, StringComparison.Ordinal);
        Assert.Contains("InnvtDesktopLifecycleCoordinator", desktopProgram, StringComparison.Ordinal);
        Assert.Contains("DesktopShutdownDrainCoordinator", desktopProgram, StringComparison.Ordinal);
        Assert.Contains("<key>CFBundleName</key>", macInfoPlist, StringComparison.Ordinal);
        Assert.Contains("<key>CFBundleDisplayName</key>", macInfoPlist, StringComparison.Ordinal);
        Assert.Contains("<string>Godha</string>", macInfoPlist, StringComparison.Ordinal);
        Assert.DoesNotContain("Avalonia Application", macInfoPlist, StringComparison.OrdinalIgnoreCase);

        string[] forbiddenTokens =
        [
            "Avalonia Application",
            "SecItemAdd",
            "SecItemCopyMatching",
            "SecItemDelete",
            "SecItemUpdate",
            "SecKeychain",
            "kSecClass",
            "ISecureStorage",
            "X509Store",
        ];

        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(appRoot, "src"), "*.*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(file);
            if (ext is not (".cs" or ".axaml" or ".plist"))
                continue;

            var rel = Path.GetRelativePath(appRoot, file);
            var content = File.ReadAllText(file);
            foreach (var token in forbiddenTokens)
            {
                if (content.Contains(token, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{rel} contains forbidden token '{token}'");
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void SnV_P0_2_ConstantTime_Pqc_Crypto_And_Step10_ConsumerMode_Pinning_Enforced()
    {
        var appRoot = ResolveAppRoot();
        var ed25519Source = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Core", "Crypto", "GodhaEd25519.cs"));
        var buildProps = File.ReadAllText(Path.Combine(appRoot, "Directory.Build.props"));
        var pkgProps = File.ReadAllText(Path.Combine(appRoot, "Directory.Packages.props"));
        var coreCsproj = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Core", "Godha.Core.csproj"));

        // SnV P0-2: zero hand-rolled BigInteger scalar arithmetic; constant-time BouncyCastlePqcCryptoProvider + ZeroMemory
        Assert.DoesNotContain("BigInteger", ed25519Source, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Numerics", ed25519Source, StringComparison.Ordinal);
        Assert.Contains("BouncyCastlePqcCryptoProvider", ed25519Source, StringComparison.Ordinal);
        Assert.Contains("CryptographicOperations.ZeroMemory", ed25519Source, StringComparison.Ordinal);
        Assert.Contains("InnvtPqcSignatureAlgorithm.CompositeEd25519MlDsa87", ed25519Source, StringComparison.Ordinal);

        // Step 10: Innvt.ConsumerMode.props + CentralPackageTransitivePinningEnabled=true + Innvt.Framework.Contracts.Crypto
        Assert.Contains("Innvt.ConsumerMode.props", buildProps, StringComparison.Ordinal);
        Assert.Contains("<CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>", pkgProps, StringComparison.Ordinal);
        Assert.Contains("Innvt.Framework.Contracts.Crypto", coreCsproj, StringComparison.Ordinal);
        Assert.Contains("BouncyCastle.Cryptography", coreCsproj, StringComparison.Ordinal);
        Assert.Contains("Microsoft.Bcl.Cryptography", coreCsproj, StringComparison.Ordinal);
    }

    [Fact]
    public void SnV_207_Deterministic_Key_Derivation_Restricted_To_Fixtures_Only()
    {
        var appRoot = ResolveAppRoot();

        // 1. Both deterministic label helpers MUST be internal (not public) and guarded with [Obsolete(DiagnosticId = "GODHA001")]
        foreach (var methodName in new[] { "FromDeterministicLabel", "FromMlDsa87DeterministicLabel" })
        {
            var method = typeof(GodhaEd25519).GetMethod(
                methodName,
                BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(method);
            Assert.True(method!.IsAssembly && !method.IsPublic, $"{methodName} must be internal (fixture-only), never public.");

            var obsolete = method.GetCustomAttribute<ObsoleteAttribute>();
            Assert.NotNull(obsolete);
            Assert.Equal("GODHA001", obsolete!.DiagnosticId);
        }

        // 2. Live issuance in FoliumCredentialBridgeService MUST NOT call deterministic key derivation
        //    and MUST use non-key unbound subject URIs (urn:godha:athlete:...)
        var bridgeSource = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Core", "Services", "FoliumCredentialBridgeService.cs"));
        var liveSectionIdx = bridgeSource.IndexOf("public static FoliumCredentialExportResult ExportVerifiedAchievement", StringComparison.Ordinal);
        Assert.True(liveSectionIdx > 0, "Could not locate ExportVerifiedAchievement in FoliumCredentialBridgeService.cs");

        var liveSection = bridgeSource[liveSectionIdx..];
        Assert.DoesNotContain("FromDeterministicLabel", liveSection, StringComparison.Ordinal);
        Assert.DoesNotContain("FromMlDsa87DeterministicLabel", liveSection, StringComparison.Ordinal);
        Assert.DoesNotContain("godha:holder:", bridgeSource, StringComparison.Ordinal);
        Assert.DoesNotContain("godha:examiner:", bridgeSource, StringComparison.Ordinal);
        Assert.Contains("urn:godha:athlete:", bridgeSource, StringComparison.Ordinal);

        // 3. No other source file under Repositories/App/src may invoke deterministic key derivation
        foreach (var csFile in Directory.EnumerateFiles(Path.Combine(appRoot, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var fileName = Path.GetFileName(csFile);
            if (fileName is "GodhaEd25519.cs" or "FoliumCredentialBridgeService.cs")
                continue;

            var content = File.ReadAllText(csFile);
            Assert.DoesNotContain("FromDeterministicLabel", content, StringComparison.Ordinal);
            Assert.DoesNotContain("FromMlDsa87DeterministicLabel", content, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Wave33_Shared_Onboarding_Cnsa2_Backup_And_SharedServices_Gateway_Boundary_Enforced()
    {
        var appRoot = ResolveAppRoot();
        var mainShellAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "MainShellView.axaml"));
        var vaultViewAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "VerifiedVaultView.axaml"));
        var coordinatorCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Services", "GodhaOnboardingCoordinator.cs"));
        var backupEngineCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Core", "Services", "GodhaPqcBackupEngine.cs"));
        var pkgProps = File.ReadAllText(Path.Combine(appRoot, "Directory.Packages.props"));

        // 1. Canonical Framework Wave 33/38 controls adopted directly (zero local forks)
        Assert.Contains("<fw:InnvtOnboardingFlowHost", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("<fw:InnvtWhatsNewDialog", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("<fw:InnvtBackupDestinationSettingsView", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("<fw:InnvtExpandableAgreementCard", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("OpenBackupSettingsCommand", vaultViewAxaml, StringComparison.Ordinal);
        Assert.Contains("ReopenWhatsNewCommand", vaultViewAxaml, StringComparison.Ordinal);
        Assert.Contains("OpenTermsSettingsCommand", vaultViewAxaml, StringComparison.Ordinal);
        Assert.Contains("InnvtOnboardingStateStore", coordinatorCs, StringComparison.Ordinal);
        Assert.Contains("InnvtBackupLocationResolver", coordinatorCs, StringComparison.Ordinal);
        Assert.Contains("InnvtOssOnboardingView", coordinatorCs, StringComparison.Ordinal);

        // 2. Phase 2 CNSA 2.0 encrypted backup engine wired via IPqcCryptoProvider
        Assert.Contains("SealHybridEnvelope", backupEngineCs, StringComparison.Ordinal);
        Assert.Contains("TryOpenHybridEnvelope", backupEngineCs, StringComparison.Ordinal);
        Assert.Contains("InnvtPqcSignatureAlgorithm.MlDsa87", backupEngineCs, StringComparison.Ordinal);
        Assert.Contains("godha-backup-v1", backupEngineCs, StringComparison.Ordinal);

        // 3. Apache-2.0 OpenSource contracts package pinned for standalone builds
        Assert.Contains("Innvt.Framework.Contracts.Avalonia", pkgProps, StringComparison.Ordinal);

        // 4. 2026-12-30 Exclusive SharedServices <-> Framework Gateway Rule:
        //    Godha client code must NEVER directly reference or call SharedServices!
        foreach (var file in Directory.EnumerateFiles(Path.Combine(appRoot, "src"), "*.*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(file);
            if (ext is not (".cs" or ".csproj" or ".axaml"))
                continue;

            var content = File.ReadAllText(file);
            Assert.DoesNotContain("Innvt.SharedServices", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SharedServices/", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SharedServices\\", content, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Wave34_Calm_Startup_Recovery_Overlay_Gate_And_ResetForFreshStart_Enforced()
    {
        var appRoot = ResolveAppRoot();
        var mainShellAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "MainShellView.axaml"));
        var mainShellCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "MainShellView.axaml.cs"));
        var coordinatorCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Services", "GodhaOnboardingCoordinator.cs"));
        var catalogCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Core", "Services", "GodhaOnboardingContentCatalog.cs"));
        var shellVmCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "ViewModels", "GodhaShellViewModel.cs"));

        // 1. Single full-viewport Wave 34/36 startup gate overlay + calm single-surface recovery host
        Assert.Contains("<fwo:InnvtStartupGateOverlayHost", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("<fw:InnvtStartupRecoveryHost", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("DetailDiagnostics=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("RetryCommand=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("RestoreFromBackupCommand=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("QuitCommand=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("StartupRecoveryHost.LogoContent = new GodhaLogoSlot", mainShellCs, StringComparison.Ordinal);

        // 2. ResetForFreshStart() & RequiresInitialTermsAcceptance wired in BOTH LocalSource and OpenSource adapters
        Assert.Contains("ResetForFreshStart()", coordinatorCs, StringComparison.Ordinal);
        Assert.Contains("RequiresInitialTermsAcceptance", coordinatorCs, StringComparison.Ordinal);
        Assert.Contains("ResetForFreshStart()", catalogCs, StringComparison.Ordinal);
        Assert.Contains("RequiresInitialTermsAcceptance", catalogCs, StringComparison.Ordinal);
        Assert.Contains("InnvtStartupStage.StartupRecovery", shellVmCs, StringComparison.Ordinal);
        Assert.Contains("QuitRequested?.Invoke", shellVmCs, StringComparison.Ordinal);
    }

    [Fact]
    public void Wave35_ZeroLoss_Migrations_Custody_Continuity_RestoreRecovery_And_Toolchain_10_0_405_Enforced()
    {
        var appRoot = ResolveAppRoot();
        var globalJson = File.ReadAllText(Path.Combine(appRoot, "global.json"));
        var vaultCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Infrastructure", "Storage", "GodhaVaultStore.cs"));
        var ossMigCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Core", "Services", "GodhaDatabaseMigrations.cs"));
        var custodyCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Infrastructure", "Storage", "GodhaKeyCustodyCoordinator.cs"));
        var programCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Desktop", "Program.cs"));
        var mainShellAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "MainShellView.axaml"));
        var shellVmCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "ViewModels", "GodhaShellViewModel.cs"));

        // 1. Toolchain lockstep (.NET 10.0.405 + official Xcode 27.3 workload 10.0.405.2)
        Assert.Contains("\"10.0.405\"", globalJson, StringComparison.Ordinal);
        Assert.Contains("\"10.0.405.2\"", globalJson, StringComparison.Ordinal);

        // 2. Shared zero-loss DB migrations + SQLCipher StateChange key re-application + Wave 36 zero-garbage cleanup
        Assert.Contains("InnvtDatabaseMigrationRunner", vaultCs, StringComparison.Ordinal);
        Assert.Contains("InnvtDatabaseRekeyCoordinator", vaultCs, StringComparison.Ordinal);
        Assert.Contains("DeleteTemporarySnapshotAfterVerifiedSuccess = true", vaultCs, StringComparison.Ordinal);
        Assert.Contains("conn.StateChange", vaultCs, StringComparison.Ordinal);
        Assert.Contains("DowngradeRequired", vaultCs, StringComparison.Ordinal);
        Assert.Contains("MigrationFailedRestored", vaultCs, StringComparison.Ordinal);

        Assert.Contains("InnvtContractDatabaseMigrationRunner", ossMigCs, StringComparison.Ordinal);
        Assert.Contains("InnvtContractDatabaseRekeyCoordinator", ossMigCs, StringComparison.Ordinal);
        Assert.Contains("DeleteTemporarySnapshotAfterVerifiedSuccess = true", ossMigCs, StringComparison.Ordinal);
        Assert.Contains("connection.StateChange", ossMigCs, StringComparison.Ordinal);

        // 3. Key custody continuity (CustodyUpgradeMasterKeyProvider + InnvtSecureStorage)
        Assert.Contains("CustodyUpgradeMasterKeyProvider", custodyCs, StringComparison.Ordinal);
        Assert.Contains("InnvtSecureStorage.Create", programCs, StringComparison.Ordinal);

        // 4. Calm recovery upgrade (Restore from Backup + DowngradeRequired hides Try Again)
        Assert.Contains("CanRestoreFromBackup=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("BackupSummaryPreview=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("RestoreFromBackupCommand=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("InnvtStartupRecoveryReason.DowngradeRequired", shellVmCs, StringComparison.Ordinal);
    }

    [Fact]
    public void Wave36_Zero_ArchiveAndStartFresh_And_ZeroGarbage_Recovery_Enforced_Across_App_Src()
    {
        var appRoot = ResolveAppRoot();
        string[] bannedWave36Tokens =
        [
            "ArchiveAndStartFresh",
            "CanArchiveAndStartFresh",
            "ProfileArchiveCoordinator",
            "ArchiveDestinationPreview",
            "ArchiveConfirmationMessage",
            "PART_ArchiveButton",
            "PART_ArchiveConfirmBanner",
            "recovery-archives",
            "Archive & Start Fresh",
            "lost-key-",
        ];

        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(appRoot, "src"), "*.*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(file);
            if (ext is not (".cs" or ".axaml"))
                continue;

            var rel = Path.GetRelativePath(appRoot, file);
            var content = File.ReadAllText(file);
            foreach (var token in bannedWave36Tokens)
            {
                if (content.Contains(token, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{rel} contains permanently removed Wave 36 token '{token}'");
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Wave37_Draggable_Overlay_Chrome_Calm_Terms_Sheet_And_Honest_LocalFirst_Copy_Enforced()
    {
        var appRoot = ResolveAppRoot();
        var appAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "App.axaml"));
        var appCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "App.axaml.cs"));
        var mainWindowAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Desktop", "MainWindow.axaml"));
        var mainShellAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "MainShellView.axaml"));
        var mainShellCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "MainShellView.axaml.cs"));
        var catalogCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Core", "Services", "GodhaOnboardingContentCatalog.cs"));

        // 1. DisclosureAndNotice.axaml loaded in both XAML and shared theme bootstrap
        Assert.Contains("avares://Innvt.Framework.Avalonia/Themes/DisclosureAndNotice.axaml", appAxaml, StringComparison.Ordinal);
        Assert.Contains("avares://Innvt.Framework.Avalonia/Themes/DisclosureAndNotice.axaml", appCs, StringComparison.Ordinal);

        // 2. MainWindow has zero outer ScrollViewer or MaxWidth drag traps
        Assert.DoesNotContain("ScrollViewer", mainWindowAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("MaxWidth", mainWindowAxaml, StringComparison.Ordinal);
        Assert.Contains("<views:MainShellView", mainWindowAxaml, StringComparison.Ordinal);

        // 3. Draggable overlay window chrome & Google-style Terms sheet wired across Onboarding & Settings
        Assert.Contains("TermsHighlights=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("FullTermsBody=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("FullTermsUrl=", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("SettingsFullTermsSheet", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("InnvtOverlayDragHelper.CreateWindowDragStrip", mainShellCs, StringComparison.Ordinal);
        Assert.Contains("InnvtOverlayDragHelper.AttachBackdropWindowDrag", mainShellCs, StringComparison.Ordinal);

        // 4. Honest non-contradictory copy, real legal URL under godha.innvt.in, zero placeholders or old brand names
        Assert.Contains("https://godha.innvt.in/legal/terms", catalogCs, StringComparison.Ordinal);
        Assert.Contains("Godha Connect", catalogCs, StringComparison.Ordinal);
        Assert.Contains("Innvt One", catalogCs, StringComparison.Ordinal);
        Assert.Equal(4, GodhaOnboardingContentCatalog.ContractTermsHighlights.Count);
        Assert.Equal("https://godha.innvt.in/legal/terms", GodhaOnboardingContentCatalog.FullTermsUrl);

        string[] bannedWave37Copy =
        [
            "Pre-Release Template",
            "Private & Offline",
            "Private and Offline",
            "never uses servers",
            "Ankathattu",
        ];

        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(appRoot, "src"), "*.*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(file);
            if (ext is not (".cs" or ".axaml"))
                continue;

            var rel = Path.GetRelativePath(appRoot, file);
            var content = File.ReadAllText(file);
            foreach (var banned in bannedWave37Copy)
            {
                if (content.Contains(banned, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{rel} contains banned Wave 37 copy token '{banned}'");
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Wave38_And_38_1_SplitBackFooter_LiveBackupMigration_TilingDefaults_And_PublicDragHelper_Enforced()
    {
        var appRoot = ResolveAppRoot();
        var mainWindowAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Desktop", "MainWindow.axaml"));
        var mainWindowCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Desktop", "MainWindow.axaml.cs"));
        var mainShellAxaml = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "MainShellView.axaml"));
        var mainShellCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Views", "MainShellView.axaml.cs"));
        var shellVmCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "ViewModels", "GodhaShellViewModel.cs"));
        var coordCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.UI", "Services", "GodhaOnboardingCoordinator.cs"));
        var transferCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Infrastructure", "Storage", "GodhaVaultBackupTransferAdapter.cs"));
        var ossMigCs = File.ReadAllText(Path.Combine(appRoot, "src", "Godha.Core", "Services", "GodhaOssBackupMigrationAdapter.cs"));

        // 1. Wave 38.1: Tiling-safe MainWindow defaults (MinHeight <= 480) via InnvtWindowChrome.ApplyDesktopWindowDefaults
        Assert.Contains("MinHeight=\"480\"", mainWindowAxaml, StringComparison.Ordinal);
        Assert.DoesNotContain("MinHeight=\"600\"", mainWindowAxaml, StringComparison.Ordinal);
        Assert.Contains("InnvtWindowChrome.ApplyDesktopWindowDefaults", mainWindowCs, StringComparison.Ordinal);

        // 2. Wave 38.1: Public InnvtOverlayDragHelper reused directly; zero duplicate private drag helpers in MainShellView
        Assert.Contains("InnvtOverlayDragHelper.CreateWindowDragStrip()", mainShellCs, StringComparison.Ordinal);
        Assert.Contains("InnvtOverlayDragHelper.AttachBackdropWindowDrag(", mainShellCs, StringComparison.Ordinal);
        Assert.DoesNotContain("private static bool IsFromInteractiveDescendant", mainShellCs, StringComparison.Ordinal);
        Assert.DoesNotContain("window.BeginMoveDrag(", mainShellCs, StringComparison.Ordinal);

        // 3. Wave 38: Live Settings Backup Destination Switching + SQLCipher transfer adapter + OpenSource parity + startup recovery
        Assert.Contains("<fw:InnvtBackupDestinationSettingsView", mainShellAxaml, StringComparison.Ordinal);
        Assert.Contains("RunMigrationAsync(", mainShellCs, StringComparison.Ordinal);
        Assert.Contains("OpenFolderPickerAsync(", mainShellCs, StringComparison.Ordinal);
        Assert.Contains("RecoverInterruptedMigrationAsync(", shellVmCs, StringComparison.Ordinal);
        Assert.Contains("LocalBackups", coordCs, StringComparison.Ordinal);
        Assert.Contains("LiveVault", coordCs, StringComparison.Ordinal);
        Assert.Contains("InnvtBackupDestinationMigrationCoordinator", coordCs, StringComparison.Ordinal);

        Assert.Contains("IBackupSnapshotTransferAdapter", transferCs, StringComparison.Ordinal);
        Assert.Contains("PRAGMA journal_mode = DELETE;", transferCs, StringComparison.Ordinal);
        Assert.Contains("PRAGMA integrity_check;", transferCs, StringComparison.Ordinal);
        Assert.Contains("SqliteOpenMode.ReadOnly", transferCs, StringComparison.Ordinal);

        Assert.Contains("IInnvtContractBackupSnapshotTransferAdapter", ossMigCs, StringComparison.Ordinal);
        Assert.Contains("InnvtContractBackupDestinationMigrationCoordinator", ossMigCs, StringComparison.Ordinal);
        Assert.Contains("PRAGMA journal_mode = DELETE;", ossMigCs, StringComparison.Ordinal);
    }
}
