#!/data/data/com.termux/files/usr/bin/bash
set -e
REPO="https://github.com/RyzhukAI/RyzhukAssistant.git"
ROOT="$HOME/RyzhukAssistant"
BRANCH="android-localpersonalai"
SDK="$HOME/android-sdk"
export ANDROID_HOME="$SDK"
export ANDROID_SDK_ROOT="$SDK"

echo "[LocalPersonalAI] INSTALL"

pkg install -y git openjdk-17 >/tmp/localpersonalai-pkg.log 2>&1 || {
  echo "STATUS: ERROR PREREQUISITES"
  tail -n 8 /tmp/localpersonalai-pkg.log
  exit 10
}

if [ ! -d "$ROOT/.git" ]; then
  git clone --branch "$BRANCH" "$REPO" "$ROOT" >/tmp/localpersonalai-git.log 2>&1 || {
    echo "STATUS: ERROR GIT_CLONE"
    tail -n 8 /tmp/localpersonalai-git.log
    exit 20
  }
else
  git -C "$ROOT" fetch origin "$BRANCH" >/tmp/localpersonalai-git.log 2>&1 || {
    echo "STATUS: ERROR GIT_FETCH"
    tail -n 8 /tmp/localpersonalai-git.log
    exit 21
  }
  git -C "$ROOT" checkout "$BRANCH" >/dev/null 2>&1
  git -C "$ROOT" reset --hard "origin/$BRANCH" >/dev/null 2>&1
fi

command -v gradle >/dev/null 2>&1 || pkg install -y gradle >/tmp/localpersonalai-gradle.log 2>&1 || {
  echo "STATUS: ERROR GRADLE"
  tail -n 8 /tmp/localpersonalai-gradle.log
  exit 30
}

cd "$ROOT/android/localpersonalai"
gradle assembleDebug >/tmp/localpersonalai-build.log 2>&1 || {
  echo "STATUS: ERROR BUILD_FAILED"
  tail -n 20 /tmp/localpersonalai-build.log
  exit 40
}

APK="$ROOT/android/localpersonalai/app/build/outputs/apk/debug/app-debug.apk"
[ -f "$APK" ] || { echo "STATUS: ERROR APK_MISSING"; exit 41; }

echo "STATUS: READY"
echo "APK=$APK"
echo "Install with: termux-open "$APK""
