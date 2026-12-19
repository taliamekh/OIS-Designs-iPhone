// Run from the Unity checkout on a fresh Device SDK export, before archiving it.
// Unity 6000.6's PBXProject writer supports remote packages only. Work on its
// final serialized output so subsequent Unity processors can't drop local refs.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const root = path.resolve(process.argv[2] || 'Xcode');
const project = path.join(root, 'Unity-iPhone.xcodeproj/project.pbxproj');
let pbx = fs.readFileSync(project, 'utf8').replaceAll('\r\n', '\n');
const plist = fs.readFileSync(path.join(root, 'Info.plist'), 'utf8');
assert.match(plist, /<key>NSCameraUsageDescription<\/key>\s*<string>[^<]+<\/string>/);
assert.match(pbx, /SDKROOT = iphoneos;/);
assert.match(pbx, /ALWAYS_EMBED_SWIFT_STANDARD_LIBRARIES = YES;/);
assert.match(pbx, /@executable_path\/Frameworks/);
assert.doesNotMatch(pbx, /CODE_SIGN_ENTITLEMENTS\s*=|OISRoomScanner|\.appex\b/);
const minimums = [...pbx.matchAll(/IPHONEOS_DEPLOYMENT_TARGET = "?([\d.]+)/g)];
assert(minimums.length && minimums.every(m => Number(m[1]) === 17), 'Check all target minimums');
const files = fs.readdirSync(root, {recursive: true});
const generated = files.filter(f => /Ois\.RoomPreview[^/\\]*\.cpp$/.test(f));
const cpp = generated.map(f => fs.readFileSync(path.join(root, f), 'utf8')).join('\n');
for (const name of ['OISScanPresent(', 'OISScanCancel(', 'OISScanIsSupported(',
  'ScanNativeBridge_OnOISScanResult_', 'ScanNativeBridge_OnOISScanError_']) {
  assert(cpp.includes(name), 'Missing IL2CPP output for ' + name);
}
assert(!files.some(f => /\.(mobileprovision|p12|pem|key|entitlements)$/i.test(f)));
for (const ext of ['model', 'preview']) {
  assert.equal(files.filter(f => f.includes('OisFurniture') && f.endsWith('.' + ext)).length, 439);
}
const bridge = files.filter(f => f.endsWith('OISScanBridge.mm'));
assert.equal(bridge.length, 1);
assert.deepEqual(fs.readFileSync(path.join(root, bridge[0])), fs.readFileSync('Assets/Plugins/iOS/OISScanBridge.mm'));

function unique(items, label) {
  assert.equal(items.length, 1, label);
  return items[0];
}
function objects(type) {
  return [...pbx.matchAll(/^\t\t([A-F0-9]{24})[^\n]* = \{\n\t\t\tisa = (\w+);[\s\S]*?^\t\t\};/gm)]
    .filter(m => m[2] === type);
}
function target(name) {
  return unique(objects('PBXNativeTarget').filter(m =>
    m[0].includes('name = ' + name + ';') || m[0].includes('name = "' + name + '";')), name);
}
function phase(owner, type, marker) {
  return unique(objects(type).filter(m => owner[0].includes(m[1]) && m[0].includes(marker)), marker);
}
function insert(obj, anchor, value) {
  assert(obj[0].includes(anchor), anchor);
  pbx = pbx.replace(obj[0], () => obj[0].replace(anchor, () => anchor + value));
}
const unity = target('UnityFramework');
const main = target('Unity-iPhone');
const sources = phase(unity, 'PBXSourcesBuildPhase', 'OISScanBridge.mm');
const arc = unique(pbx.split('\n').filter(line => line.includes('OISScanBridge.mm in Sources') &&
  line.includes('isa = PBXBuildFile')), 'bridge build file');
assert(arc.includes('-fobjc-arc') && sources[0].includes(arc.trim().slice(0, 24)), 'Scanner ARC and target');
pbx = pbx.replace(arc, arc.replace('-fobjc-arc', '-fobjc-arc -DOIS_LINK_SCANNER=1'));
const link = phase(unity, 'PBXFrameworksBuildPhase', 'UnityRuntime.framework');
const embed = phase(main, 'PBXCopyFilesBuildPhase', 'UnityFramework.framework');
const [pkg, product, linked, embedded] = [1,2,3,4].map(n => '011505CA000000000000000' + n);
for (const id of [pkg, product, linked, embedded]) assert(!pbx.includes(id));
assert(!pbx.includes('packageProductDependencies =') && !pbx.includes('packageReferences ='));
insert(unique(objects('PBXProject'), 'PBXProject'), 'isa = PBXProject;',
  '\n\t\t\tpackageReferences = (' + pkg + ',);');
insert(unity, 'isa = PBXNativeTarget;', '\n\t\t\tpackageProductDependencies = (' + product + ',);');
insert(link, 'files = (', '\n\t\t\t\t' + linked + ' /* OISRoomScanner in Frameworks */,');
insert(embed, 'files = (', '\n\t\t\t\t' + embedded + ' /* OISRoomScanner in Embed Frameworks */,');
assert(pbx.includes('objects = {'));
pbx = pbx.replace('objects = {', `objects = {
        ${pkg} = {isa = XCLocalSwiftPackageReference; relativePath = RoomScanner; };
        ${product} = {isa = XCSwiftPackageProductDependency; package = ${pkg}; productName = OISRoomScanner; };
        ${linked} = {isa = PBXBuildFile; productRef = ${product}; };
        ${embedded} = {isa = PBXBuildFile; productRef = ${product}; settings = {ATTRIBUTES = (CodeSignOnCopy, RemoveHeadersOnCopy, ); }; };`);
assert(phase(target('UnityFramework'), 'PBXFrameworksBuildPhase', linked));
assert(phase(target('Unity-iPhone'), 'PBXCopyFilesBuildPhase', embedded));
assert(pbx.includes('-fobjc-arc -DOIS_LINK_SCANNER=1'));
for (const file of ['Package.swift', 'Sources', 'Tests']) {
  fs.cpSync(path.join('Native/RoomScanner', file), path.join(root, 'RoomScanner', file), {recursive:true});
}
fs.writeFileSync(project, pbx);
console.log('Prepared iOS 17 project with ARC bridge, local scanner package, UnityFramework link and application embed.');
