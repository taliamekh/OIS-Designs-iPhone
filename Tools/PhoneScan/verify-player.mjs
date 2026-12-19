import { spawnSync } from 'node:child_process'
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { tmpdir } from 'node:os'
import { findPlayer } from './server.mjs'
import { capture } from './geometry.mjs'
import { sample } from './sample.mjs'

const exe = findPlayer()
if (!exe) throw Error('OisScan.exe not found')
const base = mkdtempSync(join(tmpdir(), 'PhoneScan-'))
console.log(exe, base)
const file = join(base, 'manual.json')
writeFileSync(file, JSON.stringify(capture(sample())))
for (const mode of ['-oisVerifyScan', '-oisReopenScan']) {
  const report = join(base, mode + '.json')
  const args = [
    mode,
    report,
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
    report + '.log',
  ]
  if (mode === '-oisVerifyScan') args.push('-oisScanFixture', file)
  const result = spawnSync(exe, args, { cwd: base, windowsHide: true, timeout: 180000 })
  if (result.error) throw result.error
  const evidence = JSON.parse(readFileSync(report, 'utf8').replace(/^\uFEFF/, ''))
  console.log(evidence)
  if (result.status !== 0 || !evidence.passed) throw Error(mode + ' failed')
}
