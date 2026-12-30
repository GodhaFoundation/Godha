#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
# Copyright 2026 Godha / Innvt contributors.
#
# COORDINATOR-ONLY HOST/DEVICE VERIFICATION SCRIPT (DO NOT RUN IN ENGINEER SANDBOX WITH BypassSandbox: true).
# Performs strictly NON-DESTRUCTIVE in-place install & launch checks for staged Godha iOS Simulator
# and Android Emulator/Device builds (`com.godha.app`). Never runs pm uninstall / pm clear / simctl erase.
#
# Usage (run by Project Coordinator):
#   ./scripts/verify-mobile-devices-coordinator.sh [--ios | --android | --all]

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/../../.." && pwd)"
IOS_APP="${REPO_ROOT}/artifacts/packaging/ios/Godha.iOS.app"
ANDROID_APK="${REPO_ROOT}/artifacts/packaging/android/Godha-0.1.0-android-arm64.apk"
BUNDLE_ID="com.godha.app"
MODE="${1:---all}"

verify_ios_sim() {
  if [[ ! -d "${IOS_APP}" ]]; then
    echo "MISSING_IOS_APP: Stage ${IOS_APP} via package-mobile.sh --ios first." >&2
    return 1
  fi
  echo "=== [iOS Simulator] Non-destructive install & cold-launch (${BUNDLE_ID}) ==="
  xcrun simctl install booted "${IOS_APP}"
  xcrun simctl launch booted "${BUNDLE_ID}"
  sleep 2
  xcrun simctl io booted screenshot "${REPO_ROOT}/artifacts/packaging/ios/ios-sim-launch-smoke.png"
  echo "IOS_SIM_SMOKE_OK: ${REPO_ROOT}/artifacts/packaging/ios/ios-sim-launch-smoke.png"
}

verify_android_device() {
  if [[ ! -f "${ANDROID_APK}" ]]; then
    echo "MISSING_ANDROID_APK: Stage ${ANDROID_APK} via package-mobile.sh --android first." >&2
    return 1
  fi
  echo "=== [Android Device/Emulator] Non-destructive adb install -r & cold-launch (${BUNDLE_ID}) ==="
  adb install -r "${ANDROID_APK}"
  adb shell monkey -p "${BUNDLE_ID}" -c android.intent.category.LAUNCHER 1
  sleep 2
  adb exec-out screencap -p > "${REPO_ROOT}/artifacts/packaging/android/android-launch-smoke.png"
  echo "ANDROID_SMOKE_OK: ${REPO_ROOT}/artifacts/packaging/android/android-launch-smoke.png"
}

case "${MODE}" in
  --ios) verify_ios_sim ;;
  --android) verify_android_device ;;
  --all)
    verify_ios_sim
    verify_android_device
    ;;
  *)
    echo "Usage: $0 [--ios | --android | --all]" >&2
    exit 2
    ;;
esac
