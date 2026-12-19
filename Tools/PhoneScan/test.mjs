import test from 'node:test'
import assert from 'node:assert/strict'
import http from 'node:http'
import { once } from 'node:events'
import { mkdtempSync, readFileSync, readdirSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { capture, solve } from './geometry.mjs'
import { sample } from './sample.mjs'
import { privateIP, createViewer, relay } from './server.mjs'

const square = [
  [0, 0],
  [1, 0],
  [1, 1],
  [0, 1],
]
const rect = { mode: 'rectangle', width: 4, depth: 3, height: 2.5, marks: square }
const floor = (points) => ({ ...rect, mode: 'floor', marks: [...square, ...points] })
const near = (a, b) => assert.ok(Math.abs(a - b) < 1e-8)

test('perspective sample matches existing asymmetric replay', () => {
  const room = solve(sample())
  near(room.area, 27.5)
  ;[6, Math.sqrt(26), 5, 5].forEach((n, i) => near(room.lengths[i], n))
})
test('rotated and skewed floor reference maps to metric plane', () => {
  const project = ([x, y]) => [
    (0.25 + 0.7 * x - 0.2 * y) / (1 + 0.2 * y),
    (0.05 + 0.18 * x + 0.8 * y) / (1 + 0.2 * y),
  ]
  const data = floor([
    [0, 0],
    [1, 0],
    [1, 0.5],
    [0.5, 0.5],
    [0.5, 1],
    [0, 1],
  ])
  data.marks = data.marks.map(project)
  near(solve(data).area, 9)
})
test('manual dimensions drive geometry across independent frames', () => {
  const data = { ...rect, marks: Array(4).fill([0.5, 0.5]) }
  const a = capture(data),
    b = capture(data)
  assert.equal(solve(data).area, 12)
  assert.equal(a.scaleStatus, 'unverified')
  assert.equal(a.reviewed.method, 'manual')
  assert.equal(a.reviewed.accepted, true)
  assert.notEqual(a.captureId, b.captureId)
  assert.equal(a.raw.walls[3].endCornerId, a.raw.corners[0].id)
  assert.deepEqual(a.raw.corners, a.reviewed.corners)
  assert.match(capture(sample()).sourceRevision, /synthetic/)
})
test('rejects incomplete or invalid manual rooms', () => {
  for (const patch of [
    { marks: [] },
    { width: null },
    { depth: 0 },
    { height: 2.19 },
    { height: NaN },
    { width: 31 },
    { mode: 'arkit' },
  ])
    assert.throws(() => capture({ ...rect, ...patch }))
})
test('rejects invalid calibration, horizon and crossing or touching edges', () => {
  for (const marks of [
    [...square.slice().reverse(), ...square],
    [[0.4, 0.4], [0.6, 0.4], [0.9, 0.8], [0.1, 0.8], ...square],
    [...square, square[0], square[2], square[1], square[3]],
    [...square, ...square, [0.5, 0]],
    [...square, ...square, square[0]],
    [...square, ...square, [Infinity, 0]],
    Array(37).fill([0, 0]),
  ])
    assert.throws(() => solve({ ...rect, mode: 'floor', marks }))
})
test('relay accepts only a numeric private IPv4 address', () => {
  for (const ip of [
    '127.0.0.1',
    '::1',
    '192.168.1.1:8080',
    '192.168.1.1/x',
    '10.0.0.1@other',
    '172.32.0.1',
    '169.254.1.2',
    'localhost',
    '8.8.8.8',
  ])
    assert.equal(privateIP(ip), false)
  for (const ip of ['192.168.1.2', '172.16.4.1', '10.0.0.9']) assert.equal(privateIP(ip), true)
})
async function listen(server, t) {
  server.listen(0, '127.0.0.1')
  await once(server, 'listening')
  t.after(() => {
    server.close()
    server.closeAllConnections()
  })
  return 'http://127.0.0.1:' + server.address().port
}
test('local MJPEG passthrough keeps frame boundaries and rejects redirects', async (t) => {
  let redirect = false
  const type = 'multipart/x-mixed-replace; boundary=phone'
  const frames = '--phone\r\nContent-Type: image/jpeg\r\n\r\nexample\r\n--phone--\r\n'
  const mock = await listen(
    http.createServer((req, res) => {
      if (redirect) return res.writeHead(302, { Location: '/other' }).end()
      res.writeHead(200, { 'Content-Type': type }).end(frames)
    }),
    t,
  )
  const url = await listen(
    http.createServer((req, res) =>
      relay('10.0.0.1', res, (opts, cb) => {
        assert.equal(opts.port, 4747)
        assert.equal(opts.path, '/video')
        return http.get(mock, cb)
      }),
    ),
    t,
  )
  const response = await fetch(url)
  assert.equal(response.headers.get('content-type'), type)
  assert.equal(await response.text(), frames)
  redirect = true
  assert.equal((await fetch(url)).status, 502)
})
test('only same-origin, validated geometry reaches the isolated review launcher', async (t) => {
  const base = mkdtempSync(join(tmpdir(), 'PhoneScan-test-'))
  const calls = []
  const url = await listen(
    createViewer('test.exe', base, (...args) => calls.push(args)),
    t,
  )
  const post = (origin, body) =>
    fetch(url + '/review', {
      method: 'POST',
      headers: { origin, 'content-type': 'application/json' },
      body: JSON.stringify(body),
    })
  assert.equal((await fetch(url)).status, 200)
  assert.equal((await fetch(url + '/server.mjs')).status, 403)
  assert.equal((await post('https://example.com', rect)).status, 403)
  assert.equal((await post(url, {})).status, 400)
  assert.equal((await post(url, 'x'.repeat(9000))).status, 413)
  assert.equal(calls.length, 0)
  assert.equal((await post(url, { ...sample(), image: 'do-not-store' })).status, 200)
  assert.equal(calls.length, 1)
  assert.equal(calls[0][2], base)
  assert.equal(readdirSync(join(base, 'captures')).length, 1)
  const file = readFileSync(calls[0][1], 'utf8')
  assert.ok(!file.includes('do-not-store'))
  assert.equal(JSON.parse(file).raw.walls.length, 4)
})
