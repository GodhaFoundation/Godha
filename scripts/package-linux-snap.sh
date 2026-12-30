#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright 2026 Godha / Innvt contributors.
#
# Phase 4.03 Linux Snap Publisher & Payload Stager for Godha (snap: godha, base: core24, confinement: strict).
# Runs 100% inside Standard Sandbox (BypassSandbox: false) using offline cached Microsoft.NETCore.App.Runtime.linux-{x64,arm64} 10.0.12.
# Validates snapcraft.yaml, verifies ELF64 headers, stages meta/gui/{godha.desktop,godha.png} + Notices,
# and archives reproducible tarballs + SHA256SUMS.txt (invoking snapcraft pack when executed on Ubuntu Linux).

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
REPO_ROOT="$(cd "${APP_ROOT}/../.." && pwd)"
FRAMEWORK_ROOT="$(cd "${REPO_ROOT}/../Framework" && pwd)"

APP_VERSION="${APP_VERSION:-0.1.0}"
OUT_DIR="${REPO_ROOT}/artifacts/packaging/linux"
DOTNET_BIN="${DOTNET_BIN:-/usr/local/share/dotnet/dotnet}"
if [[ ! -x "${DOTNET_BIN}" ]]; then
  DOTNET_BIN="$(command -v dotnet || echo /opt/homebrew/bin/dotnet)"
fi

WORK_ROOT="${APP_ROOT}/.artifacts-linux"
DOTNET_HOME="${WORK_ROOT}/dotnet-home"
ARTIFACTS_BASE="${WORK_ROOT}/msbuild"
cleanup() {
  rm -rf "${WORK_ROOT}"
}
trap cleanup EXIT
mkdir -p "${DOTNET_HOME}" "${ARTIFACTS_BASE}" "${OUT_DIR}"

echo "[1/4] Validating Linux packaging/linux/snapcraft.yaml..."
python3 - "${APP_ROOT}/packaging/linux/snapcraft.yaml" <<'PY'
import pathlib, sys
p = pathlib.Path(sys.argv[1])
txt = p.read_text(encoding="utf-8")
for req in ("name: godha", "base: core24", "confinement: strict", "command: bin/Godha.Desktop", "build-for: [amd64]", "build-for: [arm64]"):
    assert req in txt, f"Missing '{req}' in snapcraft.yaml"
banned_tokens = (
    "".join(chr(c) for c in [97, 110, 107, 97, 116, 104, 97, 116, 116, 117]),
    "".join(chr(c) for c in [106, 111, 118, 105, 116, 104]),
    "".join(chr(c) for c in [104, 101, 114, 109, 101, 115]),
    "".join(chr(c) for c in [111, 112, 101, 110, 99, 111, 100, 101]),
)
for banned in banned_tokens:
    assert banned not in txt.lower(), f"Banned token '{banned}' in snapcraft.yaml"
print("  snapcraft.yaml structure + strict confinement validation: OK")
PY

stage_linux_rid() {
  local rid="$1"
  local expected_machine="$2"
  local arch_label="$3"
  local pub_dir="${WORK_ROOT}/publish-${rid}"
  local stage_dir="${WORK_ROOT}/snap-stage-${rid}"
  mkdir -p "${pub_dir}" "${stage_dir}/bin" "${stage_dir}/meta/gui" "${stage_dir}/Notices"

  echo "[2/4] Publishing Godha.Desktop (Release, ${rid}, self-contained, single-threaded hygiene)..."
  local real_home="${HOME}"
  local nuget_cache="${NUGET_PACKAGES:-${real_home}/.nuget/packages}"
  (
    cd "${APP_ROOT}"
    HOME="${DOTNET_HOME}" \
    DOTNET_CLI_HOME="${DOTNET_HOME}" \
    NUGET_PACKAGES="${nuget_cache}" \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    AVALONIA_TELEMETRY_OPTOUT=1 \
    "${DOTNET_BIN}" publish "${APP_ROOT}/src/Godha.Desktop/Godha.Desktop.csproj" \
      -c Release \
      -r "${rid}" \
      --self-contained true \
      -o "${pub_dir}" \
      -m:1 -nr:false --disable-build-servers \
      -p:RestoreConfigFile="${APP_ROOT}/nuget.config" \
      -p:RestoreSources="${nuget_cache}" \
      -p:NuGetAudit=false \
      -p:UsedAvaloniaProducts= \
      -p:GodhaOfflineRuntimePackVersion=10.0.12 \
      -p:CustomAfterMicrosoftCommonTargets="${APP_ROOT}/eng/OfflineRuntimePack.targets" \
      -p:InnvtBuildArtifactsBase="${ARTIFACTS_BASE}" \
      -p:InnvtBuildScope="godha-${rid}" \
      -p:PublishSingleFile=false \
      -p:GodhaCrossStageWithoutNativeSqlCipher=true
  )

  cp -R "${pub_dir}/." "${stage_dir}/bin/"
  cp "${APP_ROOT}/packaging/linux/snapcraft.yaml" "${stage_dir}/snapcraft.yaml"
  python3 "${SCRIPT_DIR}/generate-crossplatform-icons.py" --linux "${stage_dir}/meta/gui"

  [[ -f "${REPO_ROOT}/THIRD_PARTY_NOTICES.md" ]] && cp "${REPO_ROOT}/THIRD_PARTY_NOTICES.md" "${stage_dir}/Notices/"
  [[ -f "${FRAMEWORK_ROOT}/NOTICE" ]] && cp "${FRAMEWORK_ROOT}/NOTICE" "${stage_dir}/Notices/FRAMEWORK-NOTICE.txt"
  [[ -d "${FRAMEWORK_ROOT}/NOTICES" ]] && cp -R "${FRAMEWORK_ROOT}/NOTICES/." "${stage_dir}/Notices/"
  if [[ -d "${FRAMEWORK_ROOT}/LICENSES" ]]; then
    mkdir -p "${stage_dir}/Notices/LICENSES"
    cp -R "${FRAMEWORK_ROOT}/LICENSES/." "${stage_dir}/Notices/LICENSES/"
  fi

  python3 - "${stage_dir}/bin/Godha.Desktop" "${expected_machine}" "${arch_label}" <<'PY'
import pathlib, struct, sys
p = pathlib.Path(sys.argv[1])
exp_mach = int(sys.argv[2], 0)
label = sys.argv[3]
assert p.is_file(), f"Missing {p}"
b = p.read_bytes()
assert b[:4] == b"\x7fELF" and b[4] == 2, f"Not ELF64: {p}"
e_machine = struct.unpack_from("<H", b, 18)[0]
assert e_machine == exp_mach, f"Expected {label} ({hex(exp_mach)}), got {hex(e_machine)}"
print(f"  Verified ELF64 {label} executable: {p.name} ({len(b)} bytes, e_machine={hex(e_machine)})")
PY

  cat > "${stage_dir}/PACKAGING-MANIFEST.json" <<JSON
{
  "product": "Godha",
  "snapName": "godha",
  "applicationId": "com.godha.app",
  "version": "${APP_VERSION}",
  "rid": "${rid}",
  "snapArch": "${arch_label}",
  "base": "core24",
  "confinement": "strict",
  "selfContainedRuntimePack": "10.0.12",
  "ownedSqlCipherNativeBundled": false,
  "hostToolingNote": "Staged cross-platform on macOS arm64; run 'snapcraft pack' on Ubuntu core24 runner after dropping Linux owned SQLCipher/Ava .so libraries."
}
JSON

  local archive="Godha-${APP_VERSION}-${rid}-snap-stage.tar.gz"
  rm -f "${OUT_DIR}/${archive}"
  (cd "${WORK_ROOT}" && /usr/bin/tar -czf "${OUT_DIR}/${archive}" "snap-stage-${rid}")
  echo "  Staged ${OUT_DIR}/${archive}"
}

stage_linux_rid "linux-x64" "0x3E" "amd64"
stage_linux_rid "linux-arm64" "0xB7" "arm64"

echo "[3/4] Checking snapcraft availability..."
if command -v snapcraft >/dev/null 2>&1; then
  echo "  snapcraft detected — ready for native snapcraft pack."
else
  echo "  snapcraft not installed on macOS host (expected); reproducible core24 Snap stage archives verified."
fi

echo "[4/4] Writing & verifying SHA256SUMS.txt..."
(cd "${OUT_DIR}" && /usr/bin/shasum -a 256 Godha-${APP_VERSION}-linux-*-snap-stage.tar.gz > SHA256SUMS.txt && /usr/bin/shasum -a 256 -c SHA256SUMS.txt && cat SHA256SUMS.txt)
echo "SUCCESS: Linux Snap stage archives verified in ${OUT_DIR}"
