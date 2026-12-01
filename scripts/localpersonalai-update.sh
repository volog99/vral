#!/data/data/com.termux/files/usr/bin/bash
set -e
ROOT="$HOME/RyzhukAssistant"
BRANCH="android-localpersonalai"

[ -d "$ROOT/.git" ] || { echo "STATUS: ERROR NOT_INSTALLED"; exit 10; }

git -C "$ROOT" fetch origin "$BRANCH" >/tmp/localpersonalai-git.log 2>&1 || {
  echo "STATUS: ERROR GIT_FETCH"
  tail -n 5 /tmp/localpersonalai-git.log
  exit 11
}
git -C "$ROOT" checkout "$BRANCH" >/dev/null 2>&1
git -C "$ROOT" reset --hard "origin/$BRANCH" >/dev/null 2>&1

command -v java >/dev/null || { echo "STATUS: ERROR JAVA_MISSING"; exit 20; }
command -v gradle >/dev/null || { echo "STATUS: ERROR GRADLE_MISSING"; exit 21; }

cd "$ROOT/android/localpersonalai"
gradle assembleDebug >/tmp/localpersonalai-build.log 2>&1 || {
  echo "STATUS: ERROR BUILD_FAILED"
  tail -n 12 /tmp/localpersonalai-build.log
  exit 30
}

echo "STATUS: UPDATED"
echo "APK=$ROOT/android/localpersonalai/app/build/outputs/apk/debug/app-debug.apk"
