import http from 'node:http'
import { isIPv4 } from 'node:net'
import { readFileSync, existsSync, mkdirSync, writeFileSync } from 'node:fs'
import { join, resolve, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'
import { spawn } from 'node:child_process'
import { capture } from './geometry.mjs'

const here = dirname(fileURLToPath(import.meta.url))
const files = new Map(
  ['index.html', 'style.css', 'app.mjs', 'geometry.mjs', 'sample.mjs'].map((name) => [
    '/' + name,
    [
      readFileSync(join(here, name)),
      name.endsWith('.mjs') ? 'text/javascript' : name.endsWith('.css') ? 'text/css' : 'text/html',
    ],
  ]),
)
const loopback = '127.0.0.1'

export function privateIP(ip) {
  if (!isIPv4(ip)) return false
  const [a, b] = ip.split('.').map(Number)
  return a === 10 || (a === 192 && b === 168) || (a === 172 && b >= 16 && b <= 31)
}

export function relay(ip, res, connect = http.get) {
  if (!privateIP(ip)) return res.writeHead(400).end()
  const fail = () => (res.headersSent ? res.destroy() : res.writeHead(502).end())
  const upstream = connect({ host: ip, port: 4747, path: '/video', agent: false }, (stream) => {
    const type = stream.headers['content-type'] || ''
    if (stream.statusCode !== 200 || !/^multipart\/x-mixed-replace\s*;/i.test(type)) {
      stream.destroy()
      return fail()
    }
    res.writeHead(200, { 'Content-Type': type })
    stream.on('error', fail).pipe(res)
  })
  upstream.setTimeout(10000, () => upstream.destroy(Error('No frames')))
  upstream.on('error', fail)
  res.on('close', () => upstream.destroy())
}

export function findPlayer() {
  return [
    resolve(here, '../OisScan.exe'),
    resolve(here, '../../Builds/ScanReviewFinal/OisScan.exe'),
    resolve(here, '../../../Scan-integration/Builds/ScanReviewFinal/OisScan.exe'),
  ].find(existsSync)
}
export function launch(player, path, base) {
  const args = [
    '-oisScanReplay',
    path,
    '-oisSaveDirectory',
    join(base, 'projects'),
    '-ois-phone-preview',
    '-screen-width',
    '390',
    '-screen-height',
    '844',
    '-screen-fullscreen',
    '0',
    '-logFile',
    path + '.log',
  ]
  return new Promise((ok, fail) => {
    const child = spawn(player, args, { cwd: base, stdio: 'ignore', detached: true })
    child.once('error', fail)
    child.once('spawn', () => {
      child.unref()
      ok()
    })
  })
}

export function createViewer(
  player = findPlayer(),
  base = join(process.env.LOCALAPPDATA, 'OIS Combined Review'),
  open = launch,
) {
  const server = http.createServer(async (req, res) => {
    const host = loopback + ':' + server.address().port
    res.setHeader('Cache-Control', 'no-store')
    res.setHeader('Cross-Origin-Resource-Policy', 'same-origin')
    res.setHeader(
      'Content-Security-Policy',
      "default-src 'self'; img-src 'self' blob:; media-src 'self' blob:; frame-ancestors 'none'; object-src 'none'; base-uri 'none'",
    )
    res.setHeader('Permissions-Policy', 'microphone=()')
    res.setHeader('X-Content-Type-Options', 'nosniff')
    if (
      req.headers.host !== host ||
      (req.headers['sec-fetch-site'] && !['same-origin', 'none'].includes(req.headers['sec-fetch-site']))
    )
      return res.writeHead(403).end()
    const path = req.url === '/' ? '/index.html' : req.url
    if (req.method === 'GET' && files.has(path)) {
      const [body, type] = files.get(path)
      return res.writeHead(200, { 'Content-Type': type + '; charset=utf-8' }).end(body)
    }
    if (
      req.method === 'GET' &&
      path.startsWith('/video/') &&
      req.headers['sec-fetch-site'] === 'same-origin'
    )
      return relay(path.slice(7), res)
    if (
      req.method !== 'POST' ||
      path !== '/review' ||
      req.headers.origin !== 'http://' + host ||
      req.headers['content-type'] !== 'application/json'
    )
      return res.writeHead(403).end()
    if (!player)
      return res.writeHead(404).end('OisScan.exe missing. Save JSON and open it in Scan Room.')
    let data
    try {
      let body = ''
      for await (const chunk of req) {
        body += chunk
        if (body.length > 8192) return res.writeHead(413).end('Too many marks.')
      }
      data = capture(JSON.parse(body))
    } catch {
      return res.writeHead(400).end('Check marks and dimensions.')
    }
    try {
      const folder = join(base, 'captures')
      mkdirSync(folder, { recursive: true })
      const file = join(folder, data.captureId + '.json')
      writeFileSync(file, JSON.stringify(data), { flag: 'wx' })
      await open(player, file, base)
      res.end('Unity started. Check the outline before creating the room.')
    } catch {
      res.writeHead(500).end('Could not launch review. Save JSON and open it in Scan Room.')
    }
  })
  return server
}

if (resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const server = createViewer()
  server.listen(0, loopback, () => {
    const url = 'http://' + loopback + ':' + server.address().port + '/'
    console.log('Open ' + url + ' in Edge or Chrome. Press Ctrl+C here to stop.')
    if (!process.argv.includes('--no-browser'))
      spawn('rundll32.exe', ['url.dll,FileProtocolHandler', url], { stdio: 'ignore' }).on('error', () =>
        console.log(url),
      )
  })
}
