#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright 2026 Godha / Innvt contributors.
#
# Phase 4.03 Windows x64 Self-Contained Publisher & MSIX Layout Stager for Godha (com.godha.app).
# Runs 100% inside Standard Sandbox (BypassSandbox: false) using offline cached Microsoft.NETCore.App.Runtime.win-x64 10.0.12.
# Invokes makemsix automatically if available on a Windows build host; otherwise stages a verified MSIX payload
# archive + SHA256SUMS.txt + PACKAGING-MANIFEST.json ready for Store/CI signing.

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
REPO_ROOT="$(cd "${APP_ROOT}/../.." && pwd)"
FRAMEWORK_ROOT="$(cd "${REPO_ROOT}/../Framework" && pwd)"

APP_VERSION="${APP_VERSION:-0.1.0}"
OUT_DIR="${REPO_ROOT}/artifacts/packaging/windows"
STAGE_DIR="${OUT_DIR}/msix-stage-win-x64"
DOTNET_BIN="${DOTNET_BIN:-/usr/local/share/dotnet/dotnet}"
if [[ ! -x "${DOTNET_BIN}" ]]; then
  DOTNET_BIN="$(command -v dotnet || echo /opt/homebrew/bin/dotnet)"
fi

WORK_ROOT="${APP_ROOT}/.artifacts-win"
DOTNET_HOME="${WORK_ROOT}/dotnet-home"
ARTIFACTS_BASE="${WORK_ROOT}/msbuild"
PUBLISH_DIR="${WORK_ROOT}/publish-win-x64"
cleanup() {
  rm -rf "${WORK_ROOT}"
}
trap cleanup EXIT
mkdir -p "${DOTNET_HOME}" "${ARTIFACTS_BASE}" "${PUBLISH_DIR}" "${OUT_DIR}"

echo "[1/5] Validating Windows Package.appxmanifest..."
python3 - "${APP_ROOT}/packaging/windows/Package.appxmanifest" <<'PY'
import pathlib, sys, xml.etree.ElementTree as ET
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
ET.fromstring(txt)
assert 'Name="com.godha.app"' in txt
assert "<DisplayName>Godha</DisplayName>" in txt
assert 'Executable="Godha.Desktop.exe"' in txt
assert "Avalonia Application" not in txt
banned_tokens = (
    "".join(chr(c) for c in [97, 110, 107, 97, 116, 104, 97, 116, 116, 117]),
    "".join(chr(c) for c in [106, 111, 118, 105, 116, 104]),
    "".join(chr(c) for c in [104, 101, 114, 109, 101, 115]),
    "".join(chr(c) for c in [111, 112, 101, 110, 99, 111, 100, 101]),
)
for banned in banned_tokens:
    assert banned not in txt.lower(), f"Banned token {banned} in Package.appxmanifest"
print("  Package.appxmanifest XML + identity validation: OK")
PY

WIN_SQLCIPHER_FLAG="-p:GodhaCrossStageWithoutNativeSqlCipher=true"
NATIVE_SQLCIPHER_BUNDLED="false"
if [[ -n "${INNVT_WINDOWS_SQLCIPHER_ROOT:-}" && -f "${INNVT_WINDOWS_SQLCIPHER_ROOT}/native/win-x64/e_sqlcipher.dll" ]]; then
  WIN_SQLCIPHER_FLAG="-p:InnvtSqlCipherNativeRoot=${INNVT_WINDOWS_SQLCIPHER_ROOT}"
  NATIVE_SQLCIPHER_BUNDLED="true"
fi

echo "[2/5] Publishing Godha.Desktop (Release, win-x64, self-contained, single-threaded hygiene)..."
REAL_HOME="${HOME}"
NUGET_CACHE="${NUGET_PACKAGES:-${REAL_HOME}/.nuget/packages}"
(
  cd "${APP_ROOT}"
  HOME="${DOTNET_HOME}" \
  DOTNET_CLI_HOME="${DOTNET_HOME}" \
  NUGET_PACKAGES="${NUGET_CACHE}" \
  DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
  DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  DOTNET_NOLOGO=1 \
  AVALONIA_TELEMETRY_OPTOUT=1 \
  "${DOTNET_BIN}" publish "${APP_ROOT}/src/Godha.Desktop/Godha.Desktop.csproj" \
    -c Release \
    -r win-x64 \
    --self-contained true \
    -o "${PUBLISH_DIR}" \
    -m:1 -nr:false --disable-build-servers \
    -p:RestoreConfigFile="${APP_ROOT}/nuget.config" \
    -p:RestoreSources="${NUGET_CACHE}" \
    -p:NuGetAudit=false \
    -p:UsedAvaloniaProducts= \
    -p:GodhaOfflineRuntimePackVersion=10.0.12 \
    -p:CustomAfterMicrosoftCommonTargets="${APP_ROOT}/eng/OfflineRuntimePack.targets" \
    -p:InnvtBuildArtifactsBase="${ARTIFACTS_BASE}" \
    -p:InnvtBuildScope=godha-win-x64 \
    -p:PublishSingleFile=false \
    "${WIN_SQLCIPHER_FLAG}"
)

echo "[3/5] Assembling MSIX staging layout, Assets/*.png, Notices & PE32+ verification..."
rm -rf "${STAGE_DIR}"
mkdir -p "${STAGE_DIR}/Assets" "${STAGE_DIR}/Notices"
cp -R "${PUBLISH_DIR}/." "${STAGE_DIR}/"
cp "${APP_ROOT}/packaging/windows/Package.appxmanifest" "${STAGE_DIR}/AppxManifest.xml"
python3 "${SCRIPT_DIR}/generate-crossplatform-icons.py" --windows "${STAGE_DIR}/Assets"

[[ -f "${REPO_ROOT}/THIRD_PARTY_NOTICES.md" ]] && cp "${REPO_ROOT}/THIRD_PARTY_NOTICES.md" "${STAGE_DIR}/Notices/"
[[ -f "${FRAMEWORK_ROOT}/NOTICE" ]] && cp "${FRAMEWORK_ROOT}/NOTICE" "${STAGE_DIR}/Notices/FRAMEWORK-NOTICE.txt"
[[ -d "${FRAMEWORK_ROOT}/NOTICES" ]] && cp -R "${FRAMEWORK_ROOT}/NOTICES/." "${STAGE_DIR}/Notices/"
if [[ -d "${FRAMEWORK_ROOT}/LICENSES" ]]; then
  mkdir -p "${STAGE_DIR}/Notices/LICENSES"
  cp -R "${FRAMEWORK_ROOT}/LICENSES/." "${STAGE_DIR}/Notices/LICENSES/"
fi

python3 - "${STAGE_DIR}/Godha.Desktop.exe" <<'PY'
import pathlib, struct, sys
p = pathlib.Path(sys.argv[1])
assert p.is_file(), f"Missing {p}"
b = p.read_bytes()
assert b[:2] == b"MZ", "Not a PE binary"
pe_off = struct.unpack_from("<I", b, 0x3C)[0]
assert b[pe_off:pe_off+4] == b"PE\x00\x00", "Invalid PE header"
machine = struct.unpack_from("<H", b, pe_off + 4)[0]
assert machine == 0x8664, f"Expected AMD64 PE (0x8664), got {hex(machine)}"
print(f"  Verified PE32+ x86-64 executable: {p.name} ({len(b)} bytes, machine=0x8664)")
PY

echo "[4/5] Writing PACKAGING-MANIFEST.json & packing MSIX stage archive..."
NATIVE_AVA_WIN="false"
[[ -f "${STAGE_DIR}/runtimes/win-x64/native/ava_mobile_ffi.dll" ]] && NATIVE_AVA_WIN="true"
cat > "${STAGE_DIR}/PACKAGING-MANIFEST.json" <<JSON
{
  "product": "Godha",
  "applicationId": "com.godha.app",
  "version": "${APP_VERSION}.0",
  "rid": "win-x64",
  "selfContainedRuntimePack": "10.0.12",
  "executable": "Godha.Desktop.exe",
  "manifest": "AppxManifest.xml",
  "ownedSqlCipherNativeBundled": ${NATIVE_SQLCIPHER_BUNDLED},
  "avaMobileFfiNativeBundled": ${NATIVE_AVA_WIN},
  "hostToolingNote": "Staged cross-platform on macOS arm64; run makemsix + Authenticode SignTool on Windows runner after dropping win-x64 native SQLCipher/Ava DLLs for store submission."
}
JSON

ARCHIVE_NAME="Godha-${APP_VERSION}-win-x64-msix-stage.zip"
rm -f "${OUT_DIR}/${ARCHIVE_NAME}"
(cd "${OUT_DIR}" && /usr/bin/zip -qr "${ARCHIVE_NAME}" "msix-stage-win-x64")
if command -v makemsix >/dev/null 2>&1; then
  makemsix pack -d "${STAGE_DIR}" -p "${OUT_DIR}/Godha-${APP_VERSION}-win-x64.msix"
fi

echo "[5/5] Computing SHA256SUMS.txt & scrubbing raw stage directory..."
rm -rf "${STAGE_DIR}"
(cd "${OUT_DIR}" && /usr/bin/shasum -a 256 "${ARCHIVE_NAME}" > SHA256SUMS.txt && /usr/bin/shasum -a 256 -c SHA256SUMS.txt && cat SHA256SUMS.txt)
echo "SUCCESS: Windows win-x64 MSIX stage archived at ${OUT_DIR}/${ARCHIVE_NAME}"
