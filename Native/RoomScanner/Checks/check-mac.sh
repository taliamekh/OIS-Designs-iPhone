#!/bin/sh
set -eu
component_dir=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
build_dir=$(mktemp -d "${TMPDIR:-/tmp}/ois-capture.XXXXXX")
printf 'Build evidence: %s\n' "$build_dir"
xcodebuild -version
fixtures_dir="$(CDPATH= cd -- "$component_dir/../.." && pwd)/Tools/ScanFixtures/captures"
test -d "$fixtures_dir"
OIS_SCAN_FIXTURES="$fixtures_dir" swift test --package-path "$component_dir" --scratch-path "$build_dir/package"
xcodebuild -project "$component_dir/DevHost/OISCapture.xcodeproj" \
  -scheme OISCaptureDev -configuration Debug -destination 'generic/platform=iOS' \
  -derivedDataPath "$build_dir/ios" CODE_SIGNING_ALLOWED=NO build
