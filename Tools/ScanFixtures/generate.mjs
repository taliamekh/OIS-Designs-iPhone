import { mkdir, writeFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

// Synthetic values only. This generator does not implement the canonical processor.
const folder = join(dirname(fileURLToPath(import.meta.url)), 'captures')
await mkdir(folder, { recursive: true })
const clone = value => JSON.parse(JSON.stringify(value))
const make = (name, points, lengths) => {
  const corners = points.map(([x, z], i) => ({ id: `c${i}`, x: x + 10, y: 1.2, z: z - 3 }))
  const walls = corners.map((c, i) => ({ id: `w${i}`, startCornerId: c.id,
    endCornerId: corners[(i + 1) % corners.length].id, ...(lengths ? { measuredLength: lengths[i] } : {}) }))
  const raw = { height: 2.6, corners, walls: walls.map(({ measuredLength, ...wall }) => wall) }
  return { schemaVersion: 1, captureId: name, sessionId: 'synthetic-scan-session', generation: 2,
    sequence: 7, timestamp: 12.5, sourceRevision: 'd73c8abfd6024fff2b312c7d063096c33de95c9c',
    units: 'm', coordinateSystem: 'arkit-gravity-right-handed', boundaryKind: 'clear-interior',
    scaleStatus: 'unverified', origin: { x: 10, y: 1.2, z: -3 }, roomId: 'synthetic-room', roomName: 'Scanned room',
    raw, reviewed: { accepted: true, method: 'manual', ...clone(raw), walls } }
}
const rectangle = [[0, 0], [4, 0], [4, 3], [0, 3]]
const r = Math.SQRT1_2
const captures = {
  rectangle: make('rectangle', rectangle, [4, 3, 4, 3]),
  'rotated-rectangle': make('rotated-rectangle', rectangle.map(([x, z]) => [(x - z) * r, (x + z) * r]), [4, 3, 4, 3]),
  'concave-l': make('concave-l', [[0, 0], [4, 0], [4, 1], [1, 1], [1, 3], [0, 3]], [4, 1, 3, 2, 1, 3]),
  'angled-wall': make('angled-wall', [[0, 0], [4, 0], [3, 3], [0, 3]], [4, Math.sqrt(10), 3, 3]),
  asymmetric: make('asymmetric', [[0, 0], [5, 0], [4, 3], [0, 2]]),
  'incompatible-lengths': make('incompatible-lengths', rectangle, [4, 3, 5, 3]),
  'self-intersection': make('self-intersection', [[0, 0], [4, 4], [0, 4], [4, 0]]),
  duplicate: make('duplicate', [[0, 0], [4, 0], [4, 3], [0, 0]]),
  touching: make('touching', [[0, 0], [4, 0], [4, 3], [2, 0], [0, 3]]),
  'unsupported-spans': make('unsupported-spans', [[0, 0], [31, 0], [31, 3], [0, 3]])
}
captures.asymmetric.floorFinish = 'Walnut'
captures.asymmetric.openings = [
  { id: 'door-a', wallId: 'w0', kind: 'Doorway', offset: .4, width: .9, height: 2.1, sill: 0, atStart: true, intoRoom: true },
  { id: 'window-a', wallId: 'w2', kind: 'Window', offset: .7, width: 1, height: .8, sill: 1, atStart: false, intoRoom: true }
]
captures.asymmetric.wallFinishes = [{ wallId: 'w2', coating: { material: 'Plaster', colour: 'AABBCC', sheen: 'Matte' } }]
captures.asymmetric.removedSpans = [{ wallId: 'w1', start: .2, end: .4 }]
captures.asymmetric.furniture = [{ id: 'stool-a', category: 'stool', accepted: true, catalogueRevision: 'ois.stool@1',
  center: { x: 11.1, y: 1.2, z: -2.2 }, headingRadians: Math.PI / 6,
  width: .4, depth: .38, height: .44, locked: true, slotColours: { finish: 'A1B2C3' } }]
captures['reversed-winding'] = clone(captures.asymmetric)
captures['reversed-winding'].captureId = 'reversed-winding'
for (const outline of [captures['reversed-winding'].raw, captures['reversed-winding'].reviewed]) {
  outline.corners.reverse()
  for (const wall of outline.walls) [wall.startCornerId, wall.endCornerId] = [wall.endCornerId, wall.startCornerId]
}
// Keep physical attachment locations and handing unchanged when source direction reverses.
for (const opening of captures['reversed-winding'].openings) {
  const rawWall = captures.asymmetric.raw.walls.find(w => w.id === opening.wallId)
  const a = captures.asymmetric.raw.corners.find(c => c.id === rawWall.startCornerId)
  const b = captures.asymmetric.raw.corners.find(c => c.id === rawWall.endCornerId)
  opening.offset = Math.hypot(b.x - a.x, b.z - a.z) - opening.offset - opening.width
  opening.atStart = !opening.atStart
}
for (const span of captures['reversed-winding'].removedSpans) [span.start, span.end] = [1 - span.end, 1 - span.start]
for (const [name, capture] of Object.entries(captures)) await writeFile(join(folder, `${name}.json`), JSON.stringify(capture, null, 2) + '\n')
await writeFile(join(folder, 'nonfinite.json'), JSON.stringify(captures.rectangle).replace('"x":10', '"x":NaN') + '\n')
console.log(`Wrote ${Object.keys(captures).length + 1} synthetic capture fixtures`)
