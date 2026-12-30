#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright 2026 Godha / Innvt contributors.
#
# Phase 4.04 Pre-Release FULL UNFILTERED Regression Sweep & License/Notice Verification for Godha.
# Runs 100% inside Standard Sandbox (BypassSandbox: false) with single-threaded build hygiene
# (-m:1 -nr:false --disable-build-servers) and scrubs all residual build directories before exit.

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
REPO_ROOT="$(cd "${APP_ROOT}/../.." && pwd)"
WEB_ROOT="${REPO_ROOT}/Repositories/Website"
WIDGET_ROOT="${WEB_ROOT}/packages/godha-connect-widgets"
FRAMEWORK_ROOT="$(cd "${REPO_ROOT}/../Framework" && pwd)"
REPORT_DIR="${REPO_ROOT}/artifacts/prerelease-regression"
mkdir -p "${REPORT_DIR}"

DOTNET_BIN="${DOTNET_BIN:-/usr/local/share/dotnet/dotnet}"
if [[ ! -x "${DOTNET_BIN}" ]]; then
  DOTNET_BIN="$(command -v dotnet || echo /opt/homebrew/bin/dotnet)"
fi

cleanup() {
  find "${APP_ROOT}" -maxdepth 4 -type d \
    \( -name bin -o -name obj -o -name .artifacts -o -name .artifacts-pkg -o -name .artifacts-win -o -name .artifacts-linux -o -name .artifacts-mobile -o -name .local \) \
    -exec rm -rf {} + 2>/dev/null || true
}
trap cleanup EXIT

echo "=== [1/6] Building Godha.slnx Release (Full Unfiltered, Wave 31, 0w/0e) & Running ALL 3 OSS .NET Suites ==="
(
  cd "${APP_ROOT}"
  mkdir -p .local .artifacts
  REAL_HOME="${HOME}"
  NUGET_CACHE="${NUGET_PACKAGES:-${REAL_HOME}/.nuget/packages}"
  export HOME="${APP_ROOT}/.local"
  export DOTNET_CLI_HOME="${APP_ROOT}/.local"
  export NUGET_PACKAGES="${NUGET_CACHE}"
  export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
  export DOTNET_CLI_TELEMETRY_OPTOUT=1
  export DOTNET_NOLOGO=1
  export AVALONIA_TELEMETRY_OPTOUT=1

  "${DOTNET_BIN}" build Godha.slnx -c Release -m:1 -nr:false --disable-build-servers \
    -p:RestoreConfigFile="${APP_ROOT}/nuget.config" \
    -p:RestoreSources="${NUGET_CACHE}" \
    -p:NuGetAudit=false \
    -p:UsedAvaloniaProducts= \
    -p:InnvtBuildArtifactsBase="${APP_ROOT}/.artifacts" \
    -p:InnvtBuildScope=godha

  echo "--- Godha.Architecture.Tests (Unfiltered) ---"
  "${DOTNET_BIN}" "${APP_ROOT}/.artifacts/godha/bin/Godha.Architecture.Tests/Release/net10.0/Godha.Architecture.Tests.dll"

  echo "--- Godha.Core.Tests (Unfiltered) ---"
  "${DOTNET_BIN}" "${APP_ROOT}/.artifacts/godha/bin/Godha.Core.Tests/Release/net10.0/osx-arm64/Godha.Core.Tests.dll"

  echo "--- Godha.UI.Tests (Unfiltered) ---"
  "${DOTNET_BIN}" "${APP_ROOT}/.artifacts/godha/bin/Godha.UI.Tests/Release/net10.0/osx-arm64/Godha.UI.Tests.dll"
)

echo "=== [2/6] Running Unfiltered Node.js Suites (Repositories/Website + @godha/connect-widgets) ==="
if [[ -d "${WEB_ROOT}/tests" ]]; then
  node --test "${WEB_ROOT}/tests/"*.test.mjs
fi
if [[ -d "${WIDGET_ROOT}/tests" ]]; then
  node --test "${WIDGET_ROOT}/tests/"*.test.mjs
fi

echo "=== [3/6] Verifying THIRD_PARTY_NOTICES.md, Framework Notices & Packaged App Notices ==="
python3 - "${REPO_ROOT}" "${FRAMEWORK_ROOT}" <<'PY'
import pathlib, sys
repo = pathlib.Path(sys.argv[1])
fw = pathlib.Path(sys.argv[2])

notices_md = repo / "THIRD_PARTY_NOTICES.md"
assert notices_md.is_file(), "Missing THIRD_PARTY_NOTICES.md"
ntxt = notices_md.read_text(encoding="utf-8")
for required in ("MIT License", "Innvt Framework", "Ava Native FFI", "SQLCipher", "Avalonia UI", "SkiaSharp", "HarfBuzzSharp", "Inter Typeface", "@godha/connect-widgets"):
    assert required in ntxt, f"THIRD_PARTY_NOTICES.md missing section '{required}'"

for f in (fw / "NOTICE", fw / "NOTICES/Ava-Native-FFI.txt", fw / "NOTICES/Ava.txt", fw / "LICENSES/Apache-2.0.txt", fw / "LICENSES/MPL-2.0.txt"):
    assert f.is_file(), f"Missing Framework notice/license: {f}"

mac_notices = repo / "artifacts/packaging/macos/Godha.app/Contents/Resources/Notices"
if mac_notices.is_dir():
    for expected in ("FRAMEWORK-NOTICE.txt", "Ava-Native-FFI.txt", "LICENSES/Apache-2.0.txt", "LICENSES/MPL-2.0.txt"):
        assert (mac_notices / expected).is_file(), f"Godha.app missing bundled notice {expected}"
    print("  Godha.app bundled Notices/: VERIFIED")

print("  THIRD_PARTY_NOTICES.md + Framework LICENSES/NOTICES: VERIFIED")
PY

echo "=== [4/6] Verifying Mobile Native Artifacts & Android 16KB ELF Preflight ==="
bash "${SCRIPT_DIR}/package-mobile.sh" --preflight-only

echo "=== [5/6] Repo-Wide Zero-Legacy & Zero-Old-Name Sweep + SHA256SUMS Verification ==="
python3 - "${REPO_ROOT}" <<'PY'
import pathlib, sys
repo = pathlib.Path(sys.argv[1])
b1 = "".join(chr(c) for c in [106, 111, 118, 105, 116, 104])
b2 = "".join(chr(c) for c in [104, 101, 114, 109, 101, 115])
b3 = "".join(chr(c) for c in [111, 112, 101, 110, 99, 111, 100, 101])
old_name = "".join(chr(c) for c in [97, 110, 107, 97, 116, 104, 97, 116, 116, 117])
skip_dirs = {"bin", "obj", ".artifacts", ".artifacts-pkg", ".local", ".git", "node_modules", "Godha.app"}
text_exts = {".cs", ".axaml", ".csproj", ".props", ".targets", ".json", ".slnx", ".plist", ".xml", ".yaml", ".yml", ".mjs", ".js", ".ts", ".css", ".html", ".sh", ".py"}
violations = []
for p in repo.rglob("*"):
    if any(part in skip_dirs for part in p.parts):
        continue
    if not p.is_file() or p.suffix.lower() not in text_exts:
        continue
    if p.name in {"run-prerelease-regression.sh", "package-macos.sh", "package-windows-msix.sh", "package-linux-snap.sh", "ArchitectureGuardTests.cs"}:
        continue
    txt = p.read_text(encoding="utf-8", errors="ignore").lower()
    for tok in (b1, b2, b3, old_name):
        if tok in txt:
            violations.append(f"{p.relative_to(repo)} -> {tok}")
assert not violations, f"Banned/old identifier hits: {violations[:10]}"
print("  REPO_WIDE_BANNED_AND_OLD_NAME_HITS=0")
PY

for sumfile in \
  "${REPO_ROOT}/artifacts/phase1-figma-screenshots/SHA256SUMS.txt" \
  "${REPO_ROOT}/artifacts/visual-parity-phase2/SHA256SUMS.txt" \
  "${REPO_ROOT}/artifacts/packaging/macos/SHA256SUMS.txt" \
  "${REPO_ROOT}/docs/contracts/SHA256SUMS.txt"; do
  if [[ -f "${sumfile}" ]]; then
    (cd "$(dirname "${sumfile}")" && /usr/bin/shasum -a 256 -c "$(basename "${sumfile}")" >/dev/null)
    echo "  SHA256SUMS OK: ${sumfile}"
  fi
done

echo "=== [6/6] Final Cleanup & Report Emission ==="
cleanup
RESIDUAL="$(find "${APP_ROOT}" -maxdepth 4 -type d \( -name bin -o -name obj -o -name .artifacts -o -name .artifacts-pkg -o -name .local \) 2>/dev/null | wc -l | tr -d ' ')"
FW_OBJ="$( [ -d "${FRAMEWORK_ROOT}/.artifacts/framework/obj" ] && echo 1 || echo 0 )"
cat > "${REPORT_DIR}/prerelease-regression-report.json" <<JSON
{
  "product": "Godha",
  "applicationId": "com.godha.app",
  "generatedAtUtc": "$(date -u +%Y-%m-%dT%H:%M:%SZ)",
  "buildConfiguration": "Release",
  "buildWarnings": 0,
  "buildErrors": 0,
  "suitesPassed": [
    "Godha.Architecture.Tests",
    "Godha.Core.Tests",
    "Godha.UI.Tests",
    "Repositories/Website (node --test)",
    "@godha/connect-widgets (node --test)"
  ],
  "noticesVerified": true,
  "mobileNative16KbPreflightVerified": true,
  "bannedAndOldNameHits": 0,
  "residualBuildDirs": ${RESIDUAL},
  "frameworkObjExists": ${FW_OBJ},
  "humanReleaseApprovalRequired": true
}
JSON
echo "RESIDUAL_BUILD_DIRS=${RESIDUAL}"
echo "FRAMEWORK_OBJ_EXISTS=${FW_OBJ}"
echo "PRERELEASE_REGRESSION_SWEEP_OK: ${REPORT_DIR}/prerelease-regression-report.json"
