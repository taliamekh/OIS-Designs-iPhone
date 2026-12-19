import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

// Independent fixture audit only. Canonical C# execution is reported separately.
const folder = join(dirname(fileURLToPath(import.meta.url)), 'captures')
const load = async name => JSON.parse(await readFile(join(folder, `${name}.json`), 'utf8'))
const area = points => Math.abs(points.reduce((sum, a, i) => {
  const b = points[(i + 1) % points.length]
  return sum + a.x * b.z - b.x * a.z
}, 0)) / 2
for (const [name, expected] of Object.entries({ rectangle: 12, 'rotated-rectangle': 12, 'concave-l': 6, 'angled-wall': 10.5, asymmetric: 11.5 })) {
  const capture = await load(name)
  assert.ok(Math.abs(area(capture.raw.corners) - expected) < 1e-9, `${name} area`)
  assert.equal(capture.raw.corners.length, capture.raw.walls.length)
  for (const wall of capture.raw.walls) {
    const index = capture.raw.corners.findIndex(c => c.id === wall.startCornerId)
    assert.equal(capture.raw.corners[(index + 1) % capture.raw.corners.length].id, wall.endCornerId)
  }
}
const rotated = (await load('rotated-rectangle')).raw.corners
assert.ok(Math.abs((Math.max(...rotated.map(p => p.x)) - Math.min(...rotated.map(p => p.x))) *
  (Math.max(...rotated.map(p => p.z)) - Math.min(...rotated.map(p => p.z))) - 24.5) < 1e-9)
const l = (await load('concave-l')).raw.corners
const interiorAngles = l.map((b, i) => {
  const a = l[(i + l.length - 1) % l.length]
  const c = l[(i + 1) % l.length]
  const ux = b.x - a.x, uz = b.z - a.z, vx = c.x - b.x, vz = c.z - b.z
  return 180 - Math.atan2(ux * vz - uz * vx, ux * vx + uz * vz) * 180 / Math.PI
})
assert.equal(interiorAngles.reduce((a, b) => a + b), 720)
assert.equal(interiorAngles.filter(a => a === 270).length, 1)
const source = await load('asymmetric'), reverse = await load('reversed-winding')
for (const wall of source.raw.walls) {
  const other = reverse.raw.walls.find(w => w.id === wall.id)
  assert.equal(other.startCornerId, wall.endCornerId)
  assert.equal(other.endCornerId, wall.startCornerId)
}
const bad = await load('incompatible-lengths')
assert.deepEqual(bad.reviewed.walls.map(w => w.measuredLength), [4, 3, 5, 3])
assert.throws(() => JSON.parse('NaN'))
assert.match(await readFile(join(folder, 'nonfinite.json'), 'utf8'), /NaN/)
console.log('PASS synthetic fixture identities, areas, concave angles, rotated bounding-area defect and reversed associations')
console.log('This audits fixture evidence only. It does not execute C# or Swift.')
