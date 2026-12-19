#!/bin/bash
# Run at the repository root after extracting the prepared Xcode directory.
set -euo pipefail
xcodebuild -version
xcrun --sdk iphoneos --show-sdk-version
df -h .
plutil -lint Xcode/Unity-iPhone.xcodeproj/project.pbxproj
# Test and embed the exact same package from this commit, even when a
# Swift-only fix reuses the verified Windows IL2CPP export.
mv Xcode/RoomScanner "$(mktemp -d)/exported-scanner"
mkdir Xcode/RoomScanner
cp -R Native/RoomScanner/{Package.swift,Sources,Tests} Xcode/RoomScanner/
sh Native/RoomScanner/Checks/check-mac.sh 2>&1 | tee native-tests.log
expected=$(grep -hE '^[[:space:]]*func test[[:alnum:]_]+\(' Native/RoomScanner/Tests/OISRoomScannerTests/*.swift | wc -l | tr -d ' ')
[[ "$expected" -ge 19 ]]
grep -E "Executed $expected tests?, with 0 failures" native-tests.log

# NTFS exports have no Unix executable bits.
find Xcode -type f \( -name '*.sh' -o -name il2cpp -o -name il2cpp-compile -o -name bee_backend -o -name UnityLinker -o -name usymtool \) -exec chmod +x {} +
xcodebuild -quiet -project Xcode/Unity-iPhone.xcodeproj -scheme Unity-iPhone \
  -configuration Release -destination 'generic/platform=iOS' -derivedDataPath "$PWD/Derived" \
  -jobs 3 CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO GCC_ENABLE_OBJC_EXCEPTIONS=YES \
  DEBUG_INFORMATION_FORMAT=dwarf ENABLE_USER_SCRIPT_SANDBOXING=NO build

set -x
mkdir Payload
apps=(Derived/Build/Products/Release-iphoneos/*.app)
[[ ${#apps[@]} == 1 && -d "${apps[0]}" ]]
app="Payload/$(basename "${apps[0]}")"
ditto "${apps[0]}" "$app"
readkey() { /usr/libexec/PlistBuddy -c "Print :$2" "$1/Info.plist"; }
[[ "$(readkey "$app" MinimumOSVersion)" == 17.0 ]]
[[ -n "$(readkey "$app" NSCameraUsageDescription)" ]]
[[ "$(readkey "$app" CFBundleIdentifier)" == com.oisdesigns.roompreview ]]
[[ -z "$(find "$app" -name '*.appex' -o -name embedded.mobileprovision)" ]]
xcrun lipo "$app/$(readkey "$app" CFBundleExecutable)" -verify_arch arm64
# Xcode links UnityRuntime statically into UnityFramework. Only its resources
# should be copied to the app. Check its architecture on the input archive.
runtime=Frameworks/UnityRuntime.framework/UnityRuntime
[[ "$(head -c 7 "Xcode/$runtime")" == '!<arch>' ]]
xcrun lipo "Xcode/$runtime" -verify_arch arm64
for name in UnityFramework OISRoomScanner; do
  bin="$app/Frameworks/$name.framework/$name"
  xcrun lipo "$bin" -verify_arch arm64
  otool -L "$bin" > "$name.deps"
  cat "$name.deps"
done
grep -F '@rpath/OISRoomScanner.framework/OISRoomScanner' UnityFramework.deps
nm -u "$app/Frameworks/UnityFramework.framework/UnityFramework" > unity-imports
grep -F '_OBJC_CLASS_$_OISScanHostFactory' unity-imports
scanner="$app/Frameworks/OISRoomScanner.framework/OISRoomScanner"
nm -gU "$scanner" > scanner-symbols
grep -F '_OBJC_CLASS_$_OISScanHostFactory' scanner-symbols
strings "$scanner" > scanner-strings
grep -F 'makeControllerWithResult:error:' scanner-strings
grep -F 'stopController:' scanner-strings
[[ $(find "$app" -name '*.model' -path '*/OisFurniture/*' | wc -l) -eq 439 ]]
[[ $(find "$app" -name '*.preview' -path '*/OisFurniture/*' | wc -l) -eq 439 ]]
ditto -c -k --norsrc --keepParent Payload exported.zip
python3 Tools/Scanning/package-iphone.py exported.zip OIS.ipa
unzip -tq OIS.ipa
du -sh "$app" OIS.ipa
[[ $(stat -f %z OIS.ipa) -lt 524288000 ]]
shasum -a 256 OIS.ipa
