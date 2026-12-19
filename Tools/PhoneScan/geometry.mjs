const requireThat = (ok, message) => {
  if (!ok) throw Error(message)
}
const cross = ([a, b], [c, d], [x, y]) => (c - a) * (y - b) - (d - b) * (x - a)
const length = ([a, b], [x, y]) => Math.hypot(x - a, y - b)
const next = (points, i) => points[(i + 1) % points.length]

// Solve image -> floor with normalized image coordinates and partial pivoting.
// Anchor the denominator at the first reference to keep horizon checks meaningful.
export function rectify(ref, width, depth) {
  const [x0, y0] = ref[0]
  const target = [
    [0, 0],
    [width, 0],
    [width, depth],
    [0, depth],
  ]
  const rows = []
  ref.forEach(([u, v], i) => {
    requireThat(
      cross(ref[i], next(ref, i), next(ref, i + 1)) > 0.001,
      'Mark a larger rectangle clockwise from the top left.',
    )
    const x = u - x0,
      y = v - y0,
      [a, b] = target[i]
    rows.push([x, y, 0, 0, -a * x, -a * y, a], [0, 0, x, y, -b * x, -b * y, b])
  })
  // The first pair is zero because both origins coincide.
  rows.splice(0, 2)
  for (let i = 0; i < 6; i++) {
    let p = i
    for (let j = i + 1; j < 6; j++) if (Math.abs(rows[j][i]) > Math.abs(rows[p][i])) p = j
    const pivot = rows[p][i]
    requireThat(Math.abs(pivot) > 1e-9, 'Choose a clearer floor reference.')
    ;[rows[i], rows[p]] = [rows[p], rows[i]]
    rows[i] = rows[i].map((n) => n / pivot)
    for (let j = 0; j < 6; j++)
      if (j !== i) {
        rows[j] = rows[j].map((n, k) => n - rows[j][i] * rows[i][k])
      }
  }
  const [a, b, c, d, e, f] = rows.map((r) => r[6])
  return ([u, v]) => {
    const x = u - x0,
      y = v - y0,
      w = 1 + e * x + f * y
    requireThat(w > 0.05, 'Point near or beyond the floor horizon. Recheck calibration.')
    return [(a * x + b * y) / w, (c * x + d * y) / w]
  }
}

function intersects(a, b, c, d) {
  const overlaps = (k) =>
    Math.max(Math.min(a[k], b[k]), Math.min(c[k], d[k])) <=
    Math.min(Math.max(a[k], b[k]), Math.max(c[k], d[k])) + 1e-10
  return (
    overlaps(0) &&
    overlaps(1) &&
    cross(a, b, c) * cross(a, b, d) <= 1e-10 &&
    cross(c, d, a) * cross(c, d, b) <= 1e-10
  )
}

export function solve({ mode, marks, width, depth, height }) {
  const manual = mode === 'rectangle'
  requireThat(manual || mode === 'floor', 'Choose a method.')
  requireThat(
    Array.isArray(marks) &&
      marks.length <= 36 &&
      marks.every(
        (p) =>
          Array.isArray(p) && p.length === 2 && p.every((v) => Number.isFinite(v) && v >= 0 && v <= 1),
      ),
    'Invalid marks.',
  )
  requireThat(
    manual ? marks.length === 4 : marks.length >= 7,
    manual
      ? 'Mark four corners around the room.'
      : 'Mark the reference and at least three floor corners.',
  )
  requireThat(
    [width, depth].every((n) => Number.isFinite(n) && n > 0 && n <= 30),
    'Enter both dimensions in metres.',
  )
  requireThat(Number.isFinite(height) && height >= 2.2 && height <= 5, 'Enter a height from 2.2 to 5 m.')
  const points = manual
    ? [
        [0, 0],
        [width, 0],
        [width, depth],
        [0, depth],
      ]
    : marks.slice(4).map(rectify(marks.slice(0, 4), width, depth))
  const lengths = points.map((p, i) => length(p, next(points, i)))
  const area = Math.abs(points.reduce((s, p, i) => s + cross(points[0], p, next(points, i)), 0)) / 2
  for (const i of [0, 1]) {
    const values = points.map((p) => p[i])
    const span = Math.max(...values) - Math.min(...values)
    requireThat(span >= 0.5 - 1e-10 && span <= 30 + 1e-10, 'Check floor spans (0.5 to 30 m).')
  }
  requireThat(
    lengths.every((n) => n >= 0.15),
    'Each wall needs at least 0.15 m.',
  )
  points.forEach((a, i) => {
    const b = next(points, i)
    for (let j = i + 2; j < points.length; j++)
      if (i !== 0 || j !== points.length - 1)
        requireThat(
          !intersects(a, b, points[j], next(points, j)),
          'Walls cross or touch. Check corner order.',
        )
  })
  requireThat(area >= 0.25, 'Floor area must reach 0.25 m².')
  return { points, lengths, area }
}

export function capture(input) {
  const { points } = solve(input)
  const corners = points.map(([x, z], i) => ({ id: 'c' + String(i).padStart(2, '0'), x, y: 0, z }))
  const walls = corners.map((p, i) => ({
    id: 'w' + i,
    startCornerId: p.id,
    endCornerId: next(corners, i).id,
  }))
  const raw = { height: input.height, corners, walls }
  const demo = input.demo === true
  return {
    schemaVersion: 1,
    captureId: crypto.randomUUID(),
    sessionId: crypto.randomUUID(),
    generation: 0,
    sequence: 1,
    timestamp: performance.now() / 1000,
    sourceRevision: 'ois-' + (demo ? 'synthetic-' : '') + 'manual-' + input.mode + '-v1',
    roomName: demo ? 'Synthetic floor' : 'Manual ' + input.mode,
    units: 'm',
    coordinateSystem: 'arkit-gravity-right-handed',
    boundaryKind: 'clear-interior',
    scaleStatus: 'unverified',
    origin: { x: corners[0].x, y: 0, z: corners[0].z },
    raw,
    reviewed: { ...raw, accepted: true, method: 'manual' },
  }
}
