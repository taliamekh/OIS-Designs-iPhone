import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const source = path.join(root, 'Sources/OISRoomScanner');
const repository = path.resolve(root, '../..');
const args = process.argv.slice(2);
function arg(name) {
  const index = args.indexOf(name);
  return index < 0 ? undefined : args[index + 1];
}
const read = p => fs.readFileSync(p, 'utf8').replace(/^\uFEFF/, '');
const sha = p => crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex');
function files(dir) {
  return fs.readdirSync(dir, { withFileTypes: true }).flatMap(entry =>
    entry.isDirectory() ? files(path.join(dir, entry.name)) : [path.join(dir, entry.name)]);
}
const results = [];
function check(name, run) {
  run();
  results.push({ name, passed: true });
}
function block(text, kind, name) {
  const start = text.search(new RegExp('\\b' + kind + '\\s+' + name + '\\b'));
  assert(start >= 0, 'Missing ' + name);
  const opening = text.indexOf('{', start);
  let depth = 1;
  let at = opening + 1;
  for (; depth && at < text.length; at++) {
    if (text[at] === '{') depth++;
    if (text[at] === '}') depth--;
  }
  assert.equal(depth, 0, name);
  return text.slice(opening + 1, at - 1);
}
function swiftFields(text, name) {
  const body = block(text, 'struct', name);
  let depth = 0;
  const fields = [];
  for (const line of body.split('\n')) {
    if (!depth) {
      const match = line.match(/^\s*let\s+(\w+)\s*:/);
      if (match) fields.push(match[1]);
    }
    depth += (line.match(/{/g) || []).length - (line.match(/}/g) || []).length;
  }
  return fields.sort();
}
function lexicalBalance(text, name) {
  let mode = '', blockDepth = 0;
  const stack = [];
  const paired = { ')': '(', ']': '[', '}': '{' };
  for (let i = 0; i < text.length; i++) {
    const a = text[i], b = text[i + 1];
    if (mode === 'line') { if (a === '\n') mode = ''; continue; }
    if (mode === 'block') {
      if (a === '/' && b === '*') { blockDepth++; i++; }
      else if (a === '*' && b === '/') { i++; if (!--blockDepth) mode = ''; }
      continue;
    }
    if (mode === 'string') {
      if (a === '\\') i++;
      else if (a === '"') mode = '';
      continue;
    }
    if (a === '/' && b === '/') { mode = 'line'; i++; continue; }
    if (a === '/' && b === '*') { mode = 'block'; blockDepth = 1; i++; continue; }
    if (a === '"') { mode = 'string'; continue; }
    if ('([{'.includes(a)) stack.push(a);
    else if (')]}'.includes(a)) assert.equal(stack.pop(), paired[a], name + ' delimiter');
  }
  assert(!stack.length && mode !== 'string' && mode !== 'block', name + ' lexical closure');
  let directives = 0;
  for (const line of text.split('\n')) {
    if (/^\s*#if\b/.test(line)) directives++;
    if (/^\s*#endif\b/.test(line)) directives--;
    assert(directives >= 0, name + ' conditional');
  }
  assert.equal(directives, 0, name + ' conditionals');
}

const all = files(root);
check('No model payload, build products or private recording in component', () => {
  assert(!all.some(p => /\.(bin|mlmodel|mlmodelc|mp4|mov|jpg|jpeg|ipa|dylib)$|[\\/]\.build[\\/]|[\\/]DerivedData[\\/]/i.test(p)));
});
check('Swift, Objective-C++ and Xcode lexical delimiters', () => {
  for (const p of all.filter(p => p.endsWith('.swift'))) lexicalBalance(read(p), p);
  lexicalBalance(read(path.join(repository, 'Assets/Plugins/iOS/OISScanBridge.mm')), 'bridge');
  lexicalBalance(read(path.join(root, 'DevHost/OISCapture.xcodeproj/project.pbxproj')), 'Xcode');
});
check('Local package and development project references', () => {
  const project = read(path.join(root, 'DevHost/OISCapture.xcodeproj/project.pbxproj'));
  const defined = [...project.matchAll(/^\s*(A[0-9A-F]{23}) =/gm)].map(m => m[1]);
  assert.equal(new Set(defined).size, defined.length);
  for (const match of project.matchAll(/\bA[0-9A-F]{23}\b/g)) assert(defined.includes(match[0]));
  assert(project.includes('relativePath = ..'));
  assert(read(path.join(root, 'Package.swift')).includes('type: .dynamic'));
  assert(fs.existsSync(path.join(root, 'DevHost/CaptureApp.swift')));
});
const dto = read(path.join(source, 'Capture/ScanCaptureExport.swift'));
check('Canonical Swift v1 encoding field inventory', () => {
  assert.deepEqual(swiftFields(dto, 'ScanCaptureExport'), [
    'schemaVersion','captureId','sessionId','generation','sequence','timestamp','sourceRevision',
    'units','coordinateSystem','boundaryKind','scaleStatus','origin','raw','reviewed'].sort());
  assert.deepEqual(swiftFields(dto, 'Position'), ['x','y','z']);
  assert.deepEqual(swiftFields(dto, 'Corner'), ['id','x','y','z']);
  assert.deepEqual(swiftFields(dto, 'Wall'), ['id','startCornerId','endCornerId','measuredLength'].sort());
  assert.deepEqual(swiftFields(dto, 'Outline'), ['height','corners','walls'].sort());
  assert.deepEqual(swiftFields(dto, 'Review'), ['accepted','method','height','corners','walls'].sort());
});
if (arg('--geometry')) {
  check('Swift fields match actual canonical C# DTO required and allowed fields', () => {
    const cs = read(arg('--geometry'));
    function csFields(name, base) {
      const matches = [...block(cs, 'class', name).matchAll(/\[JsonProperty\("([^"]+)"([^\]]*)\)\]/g)]
        .map(m => ({ name: m[1], required: m[2].includes('Required.Always') }));
      return base ? [...csFields(base), ...matches] : matches;
    }
    for (const [native, canonical, base] of [
      ['ScanCaptureExport','ScanCapture'], ['Position','ScanPosition'], ['Corner','ScanCorner','ScanPosition'],
      ['Wall','ScanWall'], ['Outline','ScanOutline'], ['Review','ScanReview','ScanOutline']
    ]) {
      const nativeFields = swiftFields(dto, native), canonicalFields = csFields(canonical, base);
      for (const f of nativeFields) assert(canonicalFields.some(c => c.name === f), native + '.' + f);
      for (const f of canonicalFields.filter(c => c.required)) assert(nativeFields.includes(f.name), native + '.' + f.name);
    }
  });
}
check('Bounded source sender and synchronized frame fields', () => {
  const sender = read(path.join(source, 'Capture/LocalScanSender.swift'));
  const coordinator = read(path.join(source, 'Capture/RoomCaptureCoordinator.swift'));
  const evidence = read(path.join(source, 'Capture/FrameEvidence.swift'));
  for (const snippet of ['pending < 8','nextSequence < 10000','4 * 1024 * 1024','inet_pton','token.count == 32','ois.scan.stream']) {
    assert(sender.includes(snippet), snippet);
  }
  assert(coordinator.includes('frame.timestamp - lastStreamTime >= 0.2'));
  assert(coordinator.includes('"position": [point.x, point.y, point.z]'));
  assert(coordinator.includes('"raycastPosition": [hit.point.x, hit.point.y, hit.point.z]'));
  assert(coordinator.includes('epoch.accepts(generation: evidence.generation, revision: evidence.epoch)'));
  assert(evidence.includes('640 / max('));
  assert(evidence.includes('512 * 1024'));
  const fields = ['cameraTransform','intrinsics','displayTransform','tracking','orientation',
    'imageWidth','imageHeight','viewportWidth','viewportHeight','jpegBase64','previewOrientation'];
  for (const field of fields) assert(evidence.includes('"' + field + '"'), field);
  if (arg('--protocol')) {
    const protocol = read(arg('--protocol'));
    for (const field of fields) assert(protocol.includes('"' + field + '"'), field);
    assert(protocol.includes('Vector(packet.Payload["position"], 3)'));
    assert(protocol.includes('Vector(packet.Payload["raycastPosition"], 3)'));
  }
});
check('Local wall capture uses explicit closure, fixed world guides and metric export', () => {
  const coordinator = read(path.join(source, 'Capture/RoomCaptureCoordinator.swift'));
  const session = read(path.join(source, 'Capture/WallCaptureSession.swift'));
  const overlay = read(path.join(source, 'Rendering/WallOverlay.swift'));
  const screen = block(read(path.join(source, 'Capture/ScanCaptureController.swift')), 'struct', 'WallCaptureScreen');
  assert(coordinator.includes('walls = pair == nil ? WallCaptureSession() : nil'));
  assert(coordinator.includes('rawHeight = height'));
  assert(coordinator.includes('try accept(height: height, constraints: nil, capturedAt: snapshot.timestamp)'));
  assert(session.includes('trace.closed && !isEditing'));
  assert(session.includes('trace.taps.isEmpty, aim.direction.y'));
  assert(overlay.includes('AnchorEntity(world:'));
  assert(overlay.includes('grid(at: first)'));
  for (const item of ['walls.undo()', 'walls.redo()', 'guard walls.canFinish', 'Room incomplete',
    'Please make sure you have designed a closed space.']) assert(screen.includes(item), item);
  assert(!screen.includes('TextField('));
});
check('First point exposes a vertical slider wired to the live floor preview', () => {
  const screen = block(read(path.join(source, 'Capture/ScanCaptureController.swift')), 'struct', 'WallCaptureScreen');
  const session = read(path.join(source, 'Capture/WallCaptureSession.swift'));
  const overlay = read(path.join(source, 'Rendering/WallOverlay.swift'));
  const slider = block(read(path.join(source, 'Capture/ScanCaptureController.swift')), 'struct', 'ElevationSlider');
  assert(screen.includes('ElevationSlider(walls: walls)'));
  assert(slider.includes('walls.adjustFloor(') && slider.includes('onReceive(tick)'));
  assert(!session.includes('min(0.5, max(-0.5'));
  assert(screen.includes('showReticle: walls.showReticle'));
  assert(session.includes('trace.height != nil && !editingHeight && !trace.closed'));
  assert(overlay.includes('floorGuide.clone(') && overlay.includes('topGuide?.position = point'));
  assert(overlay.includes('ceilingGrid(at: focus + up * height)'));
  assert(screen.includes('walls.square ? "90°" : "Free"'));
  assert(slider.includes('touching && walls.levelingFloor') && slider.includes('travel = 0'));
  assert(session.includes('square: square') && screen.includes('walls.toggleAngle()'));
  assert(session.includes('floorPreview.point(aim: ray, measuredY: level, offset: floorOffset'));
  assert(session.includes('show(point.map { .floor($0) })'));
  assert(overlay.includes('if let preview { grid(at: preview) }'));
  assert(overlay.includes('cg.drawRadialGradient('));
});
check('Room reference, fresh frame and export use the same capture basis', () => {
  const session = read(path.join(source, 'Capture/WallCaptureSession.swift'));
  const coordinator = read(path.join(source, 'Capture/RoomCaptureCoordinator.swift'));
  const aim = read(path.join(source, 'Geometry/WallAim.swift'));
  const target = read(path.join(source, 'Geometry/WallTarget.swift'));
  for (const name of ['place','snapshot','drag','tap','refresh']) {
    assert(block(session, 'func', name).includes('fresh(frame, in: view)'), name);
  }
  assert(!session.includes('view.project('));
  assert(session.includes('camera.projectPoint(world, orientation: frame.orientation, viewportSize: frame.viewport)'));
  assert(session.includes('basis.aim(origin: ray.origin, direction: ray.direction)'));
  assert(session.includes('worldFromTrace: basis.worldFromTrace'));
  assert(session.includes('pose.worldTaps(trace.taps), frame.frame.timestamp'));
  assert(session.includes('reference.original, live: live.transform'));
  assert(session.includes('frame.frame.anchors.first') && session.includes('current.anchors.contains'));
  assert(session.includes('next.frame.timestamp > acceptAfter'));
  assert(aim.includes('traceFromWorld * SIMD4<Float>(direction, 0)'));
  assert(aim.includes('guard timestamp > time') && !session.includes('return sample.y'));
  assert(coordinator.includes('taps = snapshot.taps') && coordinator.includes('floor: walls.worldFloor'));
  assert(target.includes('square && !canCloseSquare(trace)'));
});
check('Restart is labelled and requires confirmation before clearing the scan', () => {
  const screen = block(read(path.join(source, 'Capture/ScanCaptureController.swift')), 'struct', 'WallCaptureScreen');
  assert.match(screen, /Button \{ resetRequested = true \} label: \{\s*Text\("Restart"\)/);
  assert(!screen.includes('arrow.counterclockwise'));
  assert(screen.includes('.confirmationDialog("Restart this scan?", isPresented: $resetRequested'));
  assert(screen.includes('Button("Restart", role: .destructive) { coordinator.reset() }'));
  assert.equal(screen.split('coordinator.reset()').length, 2);
});
check('Native bridge symbols and callback names', () => {
  const bridge = read(path.join(repository, 'Assets/Plugins/iOS/OISScanBridge.mm'));
  for (const name of ['OISScanPresent','OISScanCancel','OISScanIsSupported','OnOISScanResult','OnOISScanError']) assert(bridge.includes(name));
  assert(bridge.includes('request != oisScanGeneration'));
  const meta = read(path.join(repository, 'Assets/Plugins/iOS/OISScanBridge.mm.meta'));
  assert(meta.includes('iPhone: iOS') && meta.includes('CompileFlags: -fobjc-arc'));
});
if (arg('--snapshot')) {
  check('Full shared snapshot unchanged and copied-source attribution retained', () => {
    const snapshot = arg('--snapshot');
    const manifest = JSON.parse(read(path.join(snapshot, 'source-manifest.json')));
    for (const entry of manifest.files) assert.equal(sha(path.join(snapshot, entry.path)), entry.sha256, entry.path);
    const provenance = JSON.parse(read(path.join(root, 'provenance.json')));
    assert.equal(provenance.revision, manifest.revision);
    for (const entry of provenance.copied) {
      assert.equal(sha(path.join(snapshot, entry.source)), entry.sha256, entry.source);
      assert(read(path.join(root, entry.destination)).includes('Created by'), entry.destination);
    }
  });
}
const report = {
  scope: 'Source packaging, contract inventory, lexical and provenance checks only',
  swiftCompiled: false,
  objectiveCCompiled: false,
  nativeTestsExecuted: false,
  deviceTested: false,
  checks: results,
  swiftRegressionTestsPrepared: files(path.join(root, 'Tests')).filter(p => p.endsWith('.swift'))
    .reduce((n, p) => n + (read(p).match(/\bfunc test\w+\(/g) || []).length, 0),
  swiftSourceFiles: all.filter(p => p.endsWith('.swift')).length,
  sourceHashes: Object.fromEntries(all.filter(p => !p.includes('evidence')).map(p => [path.relative(root, p).replaceAll('\\','/'), sha(p)]))
};
if (arg('--output')) fs.writeFileSync(arg('--output'), JSON.stringify(report, null, 2) + '\n');
console.log(JSON.stringify({ ...report, sourceHashes: undefined }, null, 2));
