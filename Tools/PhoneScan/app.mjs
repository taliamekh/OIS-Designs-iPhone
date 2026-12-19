import { solve, capture } from './geometry.mjs'
import { sample as fixture } from './sample.mjs'

const $ = (id) => document.getElementById(id)
const frame = $('frame'),
  feed = $('feed'),
  video = $('video'),
  plan = $('plan')
const ctx = frame.getContext('2d'),
  pc = plan.getContext('2d')
const still = document.createElement('canvas')
const status = (text) => ($('status').textContent = text)
const manual = () => $('mode').value === 'rectangle'
let source,
  frozen = false,
  marks = [],
  first = 0,
  demo = false,
  revision = 0
let countdown
function cancelTimer() {
  clearInterval(countdown)
  countdown = null
  $('timer').textContent = 'Freeze in 8 s'
}
$('timer').onclick = () => {
  if (countdown) return cancelTimer()
  let remaining = 8
  $('timer').textContent = 'Cancel · 8'
  countdown = setInterval(() => {
    $('timer').textContent = 'Cancel · ' + --remaining
    if (!remaining) {
      cancelTimer()
      $('freeze').click()
    }
  }, 1000)
}
function input() {
  return {
    mode: $('mode').value,
    marks,
    demo,
    width: $('width').valueAsNumber,
    depth: $('depth').valueAsNumber,
    height: $('height').valueAsNumber,
  }
}
function marker(c, x, y, label, r, color) {
  c.beginPath()
  c.arc(x, y, r, 0, 2 * Math.PI)
  c.fillStyle = color
  c.fill()
  c.fillStyle = '#092121'
  c.font = 'bold ' + r + 'px Segoe UI'
  c.textAlign = 'center'
  c.textBaseline = 'middle'
  c.fillText(label, x, y)
}
function trace(c, points, color, r, closed, letters = false, offset = 0) {
  if (!points.length) return
  c.beginPath()
  points.forEach(([x, y]) => c.lineTo(x, y))
  if (closed) c.closePath()
  c.strokeStyle = color
  c.lineWidth = r * 0.18
  c.stroke()
  if (closed) {
    c.fillStyle = color + '27'
    c.fill()
  }
  points.forEach(([x, y], i) => marker(c, x, y, letters ? 'ABCD'[i] : i + 1 + offset, r, color))
}
function showPlan({ points, lengths, area }) {
  const xs = points.map((p) => p[0]),
    ys = points.map((p) => p[1])
  const dx = Math.max(...xs) - Math.min(...xs),
    dy = Math.max(...ys) - Math.min(...ys)
  const scale = Math.min(530 / dx, 336 / dy)
  trace(
    pc,
    points.map(([x, y]) => [
      320 + (x - Math.min(...xs) - dx / 2) * scale,
      220 + (y - Math.min(...ys) - dy / 2) * scale,
    ]),
    '#89e5ca',
    22,
    true,
  )
  $('summary').textContent = area.toFixed(2) + ' m² · ' + (demo ? 'Synthetic' : 'Unverified')
  lengths.forEach((length, i) => {
    const item = document.createElement('span')
    item.textContent = i + 1 + '–' + (((i + 1) % lengths.length) + 1) + '   ' + length.toFixed(2) + ' m'
    $('lengths').append(item)
  })
}
function draw() {
  const n = marks.length
  $('undo').disabled = !n
  $('freeze').disabled = !source
  $('timer').disabled = !source || frozen
  $('freeze').textContent = frozen ? 'Resume' : 'Freeze'
  $('stop').disabled = !source && !frozen
  $('guide').textContent = manual()
    ? n === 4
      ? 'Enter the two adjacent wall lengths and height. Marks record order only.'
      : 'Freeze or open a photo. Mark four corners in order. Resume to change views.'
    : n < 4
      ? 'Mark a measured floor rectangle clockwise from top left (A, B, C, D).'
      : 'Mark the room perimeter on this frame. Skip the repeated first corner. Resuming clears marks.'
  if (frozen) {
    ctx.drawImage(still, 0, 0)
    const px = marks.map(([u, v]) => [u * frame.width, v * frame.height])
    const r = frame.width / 48
    if (!manual()) trace(ctx, px.slice(0, 4), '#ffd595', r, n >= 4, true)
    trace(
      ctx,
      px.slice(manual() ? first : 4),
      '#89e5ca',
      r,
      manual() ? first === 0 && n === 4 : n >= 7,
      false,
      manual() ? first : 0,
    )
  }
  pc.clearRect(0, 0, 640, 440)
  $('lengths').replaceChildren()
  $('review').disabled = $('save').disabled = true
  try {
    showPlan(solve(input()))
    $('review').disabled = $('save').disabled = false
  } catch (e) {
    $('summary').textContent = e.message
  }
}
function clear() {
  marks = []
  first = 0
  $('strip').replaceChildren()
  status('')
  draw()
}
function stop() {
  cancelTimer()
  revision++
  video.srcObject?.getTracks().forEach((track) => track.stop())
  video.srcObject = null
  feed.removeAttribute('src')
  feed.hidden = video.hidden = frame.hidden = true
  source = null
  frozen = demo = false
  $('intro').hidden = false
  for (const id of ['width', 'depth', 'height']) $(id).value = ''
  still.width = frame.width = 0
  clear()
}
function freeze(image, w, h) {
  if (!w || !h) return status('Waiting for video. Check the phone and IP.')
  const scale = Math.min(1, 1920 / Math.max(w, h))
  frame.width = still.width = Math.round(w * scale)
  frame.height = still.height = Math.round(h * scale)
  still.getContext('2d').drawImage(image, 0, 0, frame.width, frame.height)
  frozen = true
  feed.hidden = video.hidden = $('intro').hidden = true
  frame.hidden = false
  status('')
  draw()
}
$('freeze').onclick = () => {
  cancelTimer()
  if (!frozen)
    return source === feed
      ? freeze(feed, feed.naturalWidth, feed.naturalHeight)
      : freeze(video, video.videoWidth, video.videoHeight)
  source.hidden = false
  frame.hidden = true
  frozen = false
  if (!manual()) clear()
  first = marks.length
  draw()
}
$('stop').onclick = stop
window.addEventListener('pagehide', stop)
$('connect').onclick = () => {
  const ip = $('ip').value.trim()
  if (!/^\d{1,3}(\.\d{1,3}){3}$/.test(ip)) return status('Enter the numeric WiFi IP only.')
  stop()
  const id = revision
  source = feed
  feed.onerror = () => {
    if (id !== revision) return
    cancelTimer()
    source = null
    feed.hidden = true
    $('intro').hidden = frozen
    status('Feed unavailable. Check DroidCam on private Wi-Fi or use a Windows camera.')
    draw()
  }
  $('intro').hidden = true
  feed.hidden = false
  feed.src = '/video/' + ip
  draw()
}
async function cameras() {
  const devices = await navigator.mediaDevices.enumerateDevices()
  const id = $('camera').value
  $('camera').length = 1
  for (const d of devices)
    if (d.kind === 'videoinput' && d.deviceId)
      $('camera').add(new Option(d.label || 'Camera ' + $('camera').length, d.deviceId))
  $('camera').value = id
}
cameras().catch(() => {})
navigator.mediaDevices?.addEventListener('devicechange', () => cameras().catch(() => {}))
$('start').onclick = async () => {
  stop()
  const id = revision
  const device = $('camera').value
  try {
    const stream = await navigator.mediaDevices.getUserMedia({
      audio: false,
      video: device ? { deviceId: { exact: device } } : true,
    })
    if (id !== revision) return stream.getTracks().forEach((t) => t.stop())
    source = video
    video.srcObject = stream
    $('intro').hidden = true
    video.hidden = false
    stream.getVideoTracks()[0].onended = () => {
      if (id === revision) {
        stop()
        status('Camera disconnected.')
      }
    }
    draw()
    await video.play()
    if (id === revision) {
      draw()
      await cameras()
    }
  } catch {
    if (id === revision) {
      stop()
      status('Camera unavailable. Check permissions or select another source.')
    }
  }
}
$('load').onclick = () => $('file').click()
$('file').onchange = async (e) => {
  const file = e.target.files[0]
  if (!file) return
  e.target.value = ''
  stop()
  const id = revision
  try {
    const bitmap = await createImageBitmap(file)
    if (id === revision) freeze(bitmap, bitmap.width, bitmap.height)
    bitmap.close()
  } catch {
    if (id === revision) status('Choose a JPEG, PNG or WebP photo.')
  }
}
function add(u, v) {
  if (marks.length >= (manual() ? 4 : 36)) return
  marks.push([u, v])
  if (manual()) {
    const thumb = document.createElement('canvas')
    thumb.width = 160
    thumb.height = 100
    const s = Math.min(160 / still.width, 100 / still.height)
    const w = still.width * s,
      h = still.height * s
    const c = thumb.getContext('2d')
    c.drawImage(still, (160 - w) / 2, (100 - h) / 2, w, h)
    marker(c, (160 - w) / 2 + u * w, (100 - h) / 2 + v * h, marks.length, 11, '#89e5ca')
    $('strip').append(thumb)
  }
  draw()
}
frame.onclick = (e) => {
  const rect = frame.getBoundingClientRect()
  add((e.clientX - rect.left) / rect.width, (e.clientY - rect.top) / rect.height)
}
$('undo').onclick = () => {
  marks.pop()
  first = Math.min(first, marks.length)
  $('strip').lastChild?.remove()
  draw()
}
$('reset').onclick = clear
$('mode').onchange = () => {
  $('w').textContent = manual() ? 'Wall 1–2' : 'Ref AB'
  $('d').textContent = manual() ? 'Wall 2–3' : 'Ref BC'
  $('width').value = $('depth').value = ''
  clear()
}
for (const id of ['width', 'depth', 'height']) $(id).oninput = draw
$('review').onclick = async () => {
  const data = input()
  $('review').disabled = true
  try {
    const res = await fetch('/review', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(data),
    })
    status(await res.text())
  } catch {
    status('Restart Launch.cmd to reconnect.')
  }
  draw()
}
$('save').onclick = () => {
  const data = capture(input())
  const a = document.createElement('a')
  a.href = URL.createObjectURL(new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' }))
  a.download = data.captureId + '.json'
  a.click()
  setTimeout(() => URL.revokeObjectURL(a.href), 5000)
}
$('demo').onclick = () => {
  stop()
  demo = true
  $('mode').value = 'floor'
  $('mode').onchange()
  const data = fixture()
  for (const id of ['width', 'depth', 'height']) $(id).value = data[id]
  const sample = document.createElement('canvas')
  sample.width = 960
  sample.height = 600
  const c = sample.getContext('2d')
  const room = data.marks.slice(4),
    ref = data.marks.slice(0, 4)
  c.fillStyle = '#273035'
  c.fillRect(0, 0, 960, 600)
  for (const poly of [room, ref]) {
    c.beginPath()
    poly.forEach(([x, y]) => c.lineTo(x * 960, y * 600))
    c.closePath()
    c.fillStyle = poly === room ? '#48605e' : '#a28d6f'
    c.fill()
  }
  freeze(sample, 960, 600)
  marks = [...ref, ...room]
  draw()
}
draw()
