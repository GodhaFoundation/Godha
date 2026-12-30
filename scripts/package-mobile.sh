#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright 2026 Godha / Innvt contributors.
#
# Phase 4.02 Mobile Builder & Native Artifact Verifier for Godha (iOS Simulator + Android APK).
#
# Strict Boundary & Hygiene Guarantees:
#   - 100% Standard Sandbox compatible (BypassSandbox: false); never invokes xcrun simctl / adb.
#   - Single-threaded hygiene: -m:1 -nr:false --disable-build-servers, AotCompileMaxDegreeOfParallelism=1.
#   - Verifies Framework AvaMobileFfi.xcframework + owned iOS SQLCipher + Android 16KB ELF .so artifacts.
#   - Automatically detects installed .NET iOS/Android workloads and produces staged outputs under
#     <workspace-root>/artifacts/packaging/{ios,android} when workloads are active on the SDK band.
#
# Usage:
#   ./scripts/package-mobile.sh [--preflight-only | --ios | --android | --all]

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
REPO_ROOT="$(cd "${APP_ROOT}/../.." && pwd)"
FRAMEWORK_ROOT="$(cd "${REPO_ROOT}/../Framework" && pwd)"

MODE="${1:---all}"
REAL_HOME="${HOME}"
NUGET_CACHE="${NUGET_PACKAGES:-${REAL_HOME}/.nuget/packages}"
IOS_OUT="${REPO_ROOT}/artifacts/packaging/ios"
ANDROID_OUT="${REPO_ROOT}/artifacts/packaging/android"
SHARED_MOBILE_DOTNET_ROOT="${INNVT_MOBILE_DOTNET_ROOT:-${REPO_ROOT}/../Innvt/Development/Toolchains/dotnet}"
if [[ -x "${SHARED_MOBILE_DOTNET_ROOT}/dotnet" ]]; then
  DOTNET_ROOT="${SHARED_MOBILE_DOTNET_ROOT}"
  DOTNET_BIN="${DOTNET_ROOT}/dotnet"
elif [[ -n "${DOTNET_BIN:-}" && -x "${DOTNET_BIN}" ]]; then
  DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "${DOTNET_BIN}")}"
else
  DOTNET_ROOT="/usr/local/share/dotnet"
  DOTNET_BIN="${DOTNET_ROOT}/dotnet"
fi
if [[ ! -x "${DOTNET_BIN}" ]]; then
  DOTNET_BIN="$(command -v dotnet || echo /opt/homebrew/bin/dotnet)"
  DOTNET_ROOT="$(dirname "${DOTNET_BIN}")"
fi

echo "=== [1/4] Verifying Framework Mobile Native Artifacts (AvaMobileFfi.xcframework + 16KB Android .so + SQLCipher 4.19.0) ==="
XCFRAMEWORK="${FRAMEWORK_ROOT}/artifacts/native/ava/AvaMobileFfi.xcframework"
IOS_SIM_AVA="${XCFRAMEWORK}/ios-arm64-simulator/libava_mobile_ffi.a"
IOS_DEV_AVA="${XCFRAMEWORK}/ios-arm64/libava_mobile_ffi.a"
IOS_SQLCIPHER="${FRAMEWORK_ROOT}/artifacts/native/sqlcipher/ios-simulator-commoncrypto-4.19.0-wave10-20261216-r1/native/e_sqlcipher.a"
AND_ARM64_AVA="${FRAMEWORK_ROOT}/artifacts/native/ava/android-arm64/libava_mobile_ffi.so"
AND_X64_AVA="${FRAMEWORK_ROOT}/artifacts/native/ava/android-x64/libava_mobile_ffi.so"
AND_ARM64_SQL="${FRAMEWORK_ROOT}/artifacts/native/sqlcipher/android-libtomcrypt-4.19.0-wave10-20261216-r1/native/arm64-v8a/libe_sqlcipher.so"
AND_X64_SQL="${FRAMEWORK_ROOT}/artifacts/native/sqlcipher/android-libtomcrypt-4.19.0-wave10-20261216-r1/native/x86_64/libe_sqlcipher.so"

for f in "${XCFRAMEWORK}/Info.plist" "${IOS_SIM_AVA}" "${IOS_DEV_AVA}" "${IOS_SQLCIPHER}" "${AND_ARM64_AVA}" "${AND_X64_AVA}" "${AND_ARM64_SQL}" "${AND_X64_SQL}"; do
  if [[ ! -f "$f" ]]; then
    echo "ERROR: Missing required Framework mobile native artifact: $f" >&2
    exit 1
  fi
done

/usr/bin/plutil -lint "${APP_ROOT}/src/Godha.iOS/Info.plist"
/usr/bin/plutil -lint "${XCFRAMEWORK}/Info.plist"

# Verify required Ava C-ABI exports inside iOS static library (capture nm output to avoid pipefail SIGPIPE with grep -q)
IOS_SIM_AVA_SYMS="$(/usr/bin/nm -gU "${IOS_SIM_AVA}" 2>/dev/null || true)"
for sym in _ava_abi_version _ava_memkernel_open _ava_firecrawl_scrape; do
  if ! grep -Fq "${sym}" <<<"${IOS_SIM_AVA_SYMS}"; then
    echo "ERROR: iOS simulator libava_mobile_ffi.a missing ${sym}" >&2
    exit 1
  fi
done
echo "  iOS AvaMobileFfi.xcframework + SQLCipher e_sqlcipher.a: VERIFIED"

# Verify 16KB ELF PT_LOAD alignment on ALL 64-bit Android native libraries
python3 "${SCRIPT_DIR}/check-android-16kb.py" \
  "${AND_ARM64_AVA}" "${AND_X64_AVA}" "${AND_ARM64_SQL}" "${AND_X64_SQL}"

echo "=== [2/4] Probing Local Mobile Toolchains & .NET SDK Workload Band ==="
XCODE_VER="$(/usr/bin/xcodebuild -version 2>/dev/null | awk 'NR==1{print}' || echo 'UNAVAILABLE')"
echo "  Xcode: ${XCODE_VER}"

ANDROID_SDK="${ANDROID_HOME:-${REAL_HOME}/Library/Android/sdk}"
JDK_HOME="${JAVA_HOME:-}"
if [[ -z "${JDK_HOME}" ]]; then
  for cand in /opt/homebrew/opt/openjdk@17/libexec/openjdk.jdk/Contents/Home \
              /opt/homebrew/opt/openjdk@17 \
              /Library/Java/JavaVirtualMachines/openjdk-17.jdk/Contents/Home \
              "/Applications/Android Studio.app/Contents/jbr/Contents/Home"; do
    if [[ -d "${cand}" ]]; then
      JDK_HOME="${cand}"
      break
    fi
  done
fi
echo "  Android SDK: ${ANDROID_SDK}"
echo "  Java Home: ${JDK_HOME:-NOT_FOUND}"

WORK_ROOT="${APP_ROOT}/.artifacts-mobile"
DOTNET_HOME="${WORK_ROOT}/dotnet-home"
ARTIFACTS_BASE="${WORK_ROOT}/msbuild"
cleanup() {
  rm -rf "${WORK_ROOT}"
}
trap cleanup EXIT
mkdir -p "${DOTNET_HOME}" "${ARTIFACTS_BASE}"

SDK_VER="$(HOME="${DOTNET_HOME}" DOTNET_CLI_HOME="${DOTNET_HOME}" DOTNET_ROOT="${DOTNET_ROOT}" DOTNET_MULTILEVEL_LOOKUP=0 "${DOTNET_BIN}" --version 2>/dev/null || echo unknown)"
WORKLOAD_OUT="$(HOME="${DOTNET_HOME}" DOTNET_CLI_HOME="${DOTNET_HOME}" DOTNET_ROOT="${DOTNET_ROOT}" DOTNET_MULTILEVEL_LOOKUP=0 "${DOTNET_BIN}" workload list 2>&1 || true)"
HAS_IOS_WL=0
HAS_ANDROID_WL=0
grep -qE '^\s*ios\s+' <<<"${WORKLOAD_OUT}" && HAS_IOS_WL=1 || true
grep -qE '^\s*android\s+' <<<"${WORKLOAD_OUT}" && HAS_ANDROID_WL=1 || true
echo "  .NET Root: ${DOTNET_ROOT}"
echo "  .NET SDK: ${SDK_VER} (band workloads installed: ios=${HAS_IOS_WL}, android=${HAS_ANDROID_WL})"

if [[ "${MODE}" == "--preflight-only" ]]; then
  echo "MOBILE_PREFLIGHT_OK: nativeArtifacts=VERIFIED android16KB=VERIFIED iosWorkload=${HAS_IOS_WL} androidWorkload=${HAS_ANDROID_WL}"
  exit 0
fi

build_ios() {
  if [[ "${HAS_IOS_WL}" != "1" ]]; then
    echo "BLOCKED_IOS_WORKLOAD: Active .NET SDK ${SDK_VER} does not have the 'ios' workload registered on its feature band (packs exist under 10.0.100/10.0.300; Coordinator must run host 'dotnet workload install ios' or supply pinned SDK pool)." >&2
    return 10
  fi
  echo "=== [3/4] Building Godha.iOS (Release, iossimulator-arm64, single-threaded hygiene) ==="
  mkdir -p "${IOS_OUT}"
  (
    cd "${APP_ROOT}"
    TMPDIR="/tmp" \
    HOME="${DOTNET_HOME}" \
    DOTNET_CLI_HOME="${DOTNET_HOME}" \
    DOTNET_ROOT="${DOTNET_ROOT}" \
    DOTNET_MULTILEVEL_LOOKUP=0 \
    PATH="${DOTNET_ROOT}:${PATH}" \
    NUGET_PACKAGES="${NUGET_CACHE}" \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    AVALONIA_TELEMETRY_OPTOUT=1 \
    "${DOTNET_BIN}" build "${APP_ROOT}/src/Godha.iOS/Godha.iOS.csproj" \
      -c Release \
      -f net10.0-ios \
      -r iossimulator-arm64 \
      -m:1 -nr:false --disable-build-servers \
      -p:RestoreConfigFile="${APP_ROOT}/nuget.config" \
      -p:RestoreSources="${NUGET_CACHE}" \
      -p:NuGetAudit=false \
      -p:UsedAvaloniaProducts= \
      -p:AotCompileMaxDegreeOfParallelism=1 \
      -p:UseInterpreter=true \
      -p:RunAOTCompilation=false \
      -p:MtouchUseLlvm=false \
      -p:MtouchLink="${GODHA_IOS_MTOUCH_LINK:-None}" \
      -p:TrimMode="${GODHA_IOS_TRIM_MODE:-copy}" \
      -p:InnvtBuildArtifactsBase="${ARTIFACTS_BASE}" \
      -p:InnvtBuildScope=godha-ios
  )
  APP_FOUND=""
  while IFS= read -r cand; do
    if [[ -f "${cand}/Info.plist" && -x "${cand}/Godha.iOS" ]]; then
      APP_FOUND="${cand}"
      break
    fi
  done < <(find "${ARTIFACTS_BASE}/godha-ios/bin" -maxdepth 8 -name "Godha.iOS.app" -type d 2>/dev/null | sort)
  if [[ -z "${APP_FOUND}" ]]; then
    echo "ERROR: Real Godha.iOS.app (containing Info.plist and executable Godha.iOS) not found under ${ARTIFACTS_BASE}/godha-ios/bin" >&2
    exit 1
  fi
  rm -rf "${IOS_OUT}/Godha.iOS.app"
  cp -R "${APP_FOUND}" "${IOS_OUT}/Godha.iOS.app"
  /usr/bin/plutil -lint "${IOS_OUT}/Godha.iOS.app/Info.plist"
  /usr/bin/file "${IOS_OUT}/Godha.iOS.app/Godha.iOS"
  IOS_BIN_SYMS="$(/usr/bin/nm -gU "${IOS_OUT}/Godha.iOS.app/Godha.iOS" 2>/dev/null || true)"
  REQUIRED_IOS_SYMS=(
    _ava_abi_version
    _ava_buffer_release
    _ava_cancel
    _ava_next_event
    _ava_runtime_close
    _ava_runtime_open
    _ava_runtime_shutdown
    _ava_submit
    _ava_memkernel_open
    _ava_memkernel_upsert
    _ava_memkernel_query
    _ava_memkernel_build_brief
    _ava_memkernel_ingest_report
    _ava_memkernel_snapshot
    _ava_memkernel_close
    _ava_firecrawl_scrape
    _ava_firecrawl_crawl
    _ava_firecrawl_map
    _ava_firecrawl_extract_to_memkernel
    _sqlite3_key
  )
  for sym in "${REQUIRED_IOS_SYMS[@]}"; do
    if ! grep -Fq " T ${sym}" <<<"${IOS_BIN_SYMS}"; then
      echo "ERROR: Staged Godha.iOS Mach-O binary missing linked native symbol ${sym}" >&2
      exit 1
    fi
  done
  echo "  Linked native symbols verified: 19/19 Ava C-ABI (Core + MemKernel + Firecrawl) + _sqlite3_key"
  (cd "${IOS_OUT}" && /usr/bin/ditto -c -k --sequesterRsrc --keepParent Godha.iOS.app Godha-0.1.0-iossimulator-arm64.app.zip && /usr/bin/shasum -a 256 Godha-0.1.0-iossimulator-arm64.app.zip > SHA256SUMS.txt)
  echo "SUCCESS: Staged real verified ${IOS_OUT}/Godha.iOS.app (Mach-O + Info.plist + 19/19 AvaMobileFfi + SQLCipher verified)"
}

build_android() {
  if [[ "${HAS_ANDROID_WL}" != "1" ]]; then
    echo "BLOCKED_ANDROID_WORKLOAD: Active .NET SDK ${SDK_VER} does not have the 'android' workload registered on its feature band (packs exist under 10.0.100/10.0.300; Coordinator must run host 'dotnet workload install android' or supply pinned SDK pool)." >&2
    return 11
  fi
  if [[ -z "${JDK_HOME}" || ! -d "${ANDROID_SDK}" ]]; then
    echo "BLOCKED_ANDROID_SDK: Missing JDK 17 (${JDK_HOME:-none}) or Android SDK (${ANDROID_SDK})." >&2
    return 12
  fi
  echo "=== [4/4] Building Godha.Android APK (Release, android-arm64, 16KB ELF, single-threaded hygiene) ==="
  mkdir -p "${ANDROID_OUT}" "${WORK_ROOT}/xdg-data"
  (
    cd "${APP_ROOT}"
    TMPDIR="/tmp" \
    HOME="${DOTNET_HOME}" \
    XDG_DATA_HOME="${WORK_ROOT}/xdg-data" \
    DOTNET_CLI_HOME="${DOTNET_HOME}" \
    DOTNET_ROOT="${DOTNET_ROOT}" \
    DOTNET_MULTILEVEL_LOOKUP=0 \
    PATH="${DOTNET_ROOT}:${PATH}" \
    JAVA_HOME="${JDK_HOME}" \
    ANDROID_HOME="${ANDROID_SDK}" \
    ANDROID_SDK_ROOT="${ANDROID_SDK}" \
    NUGET_PACKAGES="${NUGET_CACHE}" \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    AVALONIA_TELEMETRY_OPTOUT=1 \
    "${DOTNET_BIN}" publish "${APP_ROOT}/src/Godha.Android/Godha.Android.csproj" \
      -c Release \
      -f net10.0-android \
      -r android-arm64 \
      -m:1 -nr:false --disable-build-servers \
      -p:RestoreConfigFile="${APP_ROOT}/nuget.config" \
      -p:RestoreSources="${NUGET_CACHE}" \
      -p:NuGetAudit=false \
      -p:UsedAvaloniaProducts= \
      -p:AndroidPackageFormat=apk \
      -p:JavaSdkDirectory="${JDK_HOME}" \
      -p:AndroidSdkDirectory="${ANDROID_SDK}" \
      -p:AotCompileMaxDegreeOfParallelism=1 \
      -p:PublishTrimmed="${GODHA_ANDROID_PUBLISH_TRIMMED:-false}" \
      -p:RunAOTCompilation="${GODHA_ANDROID_AOT:-false}" \
      -p:InnvtBuildArtifactsBase="${ARTIFACTS_BASE}" \
      -p:InnvtBuildScope=godha-android
  )
  APK_FOUND="$(find "${ARTIFACTS_BASE}" -maxdepth 8 -name "*Signed.apk" -o -name "*.apk" | head -n 1 || true)"
  if [[ -z "${APK_FOUND}" ]]; then
    echo "ERROR: Godha.Android APK not found after publish" >&2
    exit 1
  fi
  cp "${APK_FOUND}" "${ANDROID_OUT}/Godha-0.1.0-android-arm64.apk"
  python3 "${SCRIPT_DIR}/check-android-16kb.py" "${ANDROID_OUT}/Godha-0.1.0-android-arm64.apk"
  ZIPALIGN="$(find "${ANDROID_SDK}/build-tools" -maxdepth 2 -name zipalign -type f | sort | tail -n 1 || true)"
  if [[ -n "${ZIPALIGN}" && -x "${ZIPALIGN}" ]]; then
    "${ZIPALIGN}" -c -P 16 -v 4 "${ANDROID_OUT}/Godha-0.1.0-android-arm64.apk" >/dev/null
    echo "  zipalign -c -P 16 4: PASS"
  fi
  (cd "${ANDROID_OUT}" && /usr/bin/shasum -a 256 Godha-0.1.0-android-arm64.apk > SHA256SUMS.txt)
  echo "SUCCESS: Staged ${ANDROID_OUT}/Godha-0.1.0-android-arm64.apk"
}

case "${MODE}" in
  --ios) build_ios ;;
  --android) build_android ;;
  --all)
    build_ios
    build_android
    ;;
  *)
    echo "Usage: $0 [--preflight-only | --ios | --android | --all]" >&2
    exit 2
    ;;
esac
