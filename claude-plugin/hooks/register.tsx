import { atom, read, update } from 'claude-code'
import type { EngineInterface, Register } from 'claude-code'

import type { VoxBand } from '../types'

// The Vox-Scribe band above Claude Code's prompt. Deliberately dumb: it draws, writes intent
// files and submits what the app leaves in this session's outbox. Every rule (which session is
// live, acknowledgement, fallback) lives in the app (ClaudeBridge.cs), where it is tested.
// Every handler catches: if this breaks, the band goes away and Claude Code does not notice.

const TICK_MS = 150 // the waveform's frame; the files are read every other tick
const BEAT_MS = 2000
const STALE_MS = 6000
const MAX_TEXT = 32_000
const MAX_FILE = 64_000
const TRIP_AFTER = 20
const DEFAULT_ACCENT = '#3DDC84'
const RECORDING = '#E5484D' // red means recording, and nothing else
const RECORDING_BG = '#3A1517'
const MUTED_BG = '#2A2A2A'
// The graphical surfaces (Instrument, as Cogitator's band above): Monokai Pro, hairline segments.
const MK = { red: '#ff6188', green: '#a9dc76', yellow: '#ffd866', cyan: '#78dce8', purple: '#ab9df2', grey: '#727072' }
const WAVE = '▁▂▃▄▅▆▇'
const SPIN = '⠁⠂⠄⡀⢀⠠⠐⠈'

const band = atom({ plugin: 'voxscribe', key: 'band' } as const, {
  kind: 'offline',
  armed: false,
  conversation: false,
  canConverse: false,
  since: 0,
  accent: DEFAULT_ACCENT,
} as VoxBand)
const now = atom({ plugin: 'voxscribe', key: 'now' } as const, 0)
const lastHandled = atom({ plugin: 'voxscribe', key: 'lastHandled' } as const, null as string | null)

// Not drawn, so module variables: a reload starting them over costs one early beat at most.
let dir: string | null = null
let sid: string | null = null // the session at the last poll: what a /clear left behind
let left: string | null = null // the session a /clear ended while it was recording: the app still names it until idle
let lastBeat = 0
let errors = 0
let ticks = 0
let polling = false
let presses = 0 // bumped at each click, before any await: a poll that saw one change keeps its hands off `armed`
let timer: { cancel: () => void } | null = null

async function base($: EngineInterface): Promise<string> {
  if (dir) return dir
  const local = await $.env.get('LOCALAPPDATA')
  if (!local) throw new Error('LOCALAPPDATA is not set')
  return (dir = `${local}/VoxScribe/claude`)
}

/** The app's status file says it is running and beating. */
function alive(s: any, t: number): boolean {
  return !!s && typeof s.beat === 'number' && typeof s.state === 'string' && t - s.beat <= STALE_MS
}

/** Asked each time: a /clear changes the id and starts no session. */
async function me($: EngineInterface): Promise<string> {
  return $.session.id()
}

async function readJson($: EngineInterface, path: string): Promise<any | null> {
  const text = await $.fs.read(path).catch(() => '')
  if (typeof text !== 'string' || text.length === 0 || text.length > MAX_FILE) return null
  try {
    return JSON.parse(text)
  } catch {
    return null
  }
}

async function writeTarget($: EngineInterface, session: string | null) {
  lastBeat = await $.clock.now()
  await $.fs.write(`${await base($)}/target.json`, JSON.stringify({ session_id: session, beat: session ? lastBeat : 0 }))
}

async function writeMic($: EngineInterface, action: 'start' | 'stop' | 'cancel' | 'conversation') {
  const ts = await $.clock.now()
  await $.fs.write(`${await base($)}/mic.json`, JSON.stringify({ session_id: await me($), action, ts }))
}

/** Where Claude Code keeps this session's transcript, or null when it is not on disk yet. */
async function transcriptPath($: EngineInterface, session: string): Promise<string | null> {
  const home = (await $.env.get('CLAUDE_CONFIG_DIR')) || `${(await $.env.get('USERPROFILE')) || (await $.env.get('HOME'))}/.claude`
  // Claude Code files the transcript under the directory the session started in, its root; cwd covers an older layout.
  for (const where of [await $.session.root(), await $.session.cwd()]) {
    const path = `${home}/projects/${where.replace(/[^A-Za-z0-9]/g, '-')}/${session}.jsonl`
    if (await $.fs.exists(path)) return path
  }
  return null
}

/**
 * /parle and /say: hand Vox-Scribe this session's transcript, from which it reads the last reply.
 * Null once handed over, else what to tell the person.
 */
async function speak($: EngineInterface, command: 'parle' | 'say'): Promise<string | null> {
  const fr = command === 'parle'
  const d = await base($)
  const t = await $.clock.now()
  if (!alive(await readJson($, `${d}/status.json`), t))
    return fr ? "Vox-Scribe n'est pas lancé : rien ne sera lu." : 'Vox-Scribe is not running: nothing will be read.'
  const session = await me($)
  const transcript = await transcriptPath($, session)
  if (!transcript) return fr ? 'Transcription de la session introuvable : rien ne sera lu.' : "This session's transcript was not found: nothing will be read."
  // shortcut: $.fs has no rename, so the write is not atomic; the app waits 150 ms after the last change before reading.
  await $.fs.write(
    `${d.replace(/claude$/, 'speak')}/request.json`,
    JSON.stringify({ command, transcript_path: transcript, session_id: session, ts: t }),
  )
  return null
}

/** `speak`, with what went wrong shown as a toast: the whole of /parle, /say and the fr and en buttons. */
async function readAloud($: EngineInterface, command: 'parle' | 'say') {
  try {
    const note = await speak($, command)
    if (note) $.ui.toast(note)
  } catch (err) {
    $.ui.toast(`/${command}: ${err instanceof Error ? err.message : String(err)}`)
  }
}

/**
 * Conversation mode: hand Vox-Scribe a finished turn. It carries its own text, which the transcript may not hold yet; the
 * app decides whether it is read (ReadAloud.AcceptTurn), so a stale band costs one ignored file.
 */
async function handTurn($: EngineInterface, answer: string) {
  const session = await me($)
  const d = await base($)
  await $.fs.write(
    `${d.replace(/claude$/, 'speak')}/request.json`,
    JSON.stringify({ command: 'turn', text: answer, session_id: session, ts: await $.clock.now() }),
  )
}

/** The commands `speak` answers, typed bare or with the plugin's prefix. */
const READS = new Map<string, 'parle' | 'say'>([
  ['parle', 'parle'],
  ['say', 'say'],
  ['voxscribe:parle', 'parle'],
  ['voxscribe:say', 'say'],
])

/** The one place the prompt is touched: a fresh, sane outbox for this session, at most once. */
async function drainOutbox($: EngineInterface, d: string, session: string, t: number) {
  const o = await readJson($, `${d}/outbox/${session}.json`)
  if (!o || typeof o.id !== 'string' || typeof o.text !== 'string' || typeof o.ts !== 'number') return
  // Test-and-set before submitting: at most once, never twice, even with two polls in flight.
  let fresh = false
  await update($, lastHandled, v => {
    fresh = v !== o.id
    return o.id
  })
  if (!fresh) return
  if (t - o.ts > STALE_MS || o.text.trim() === '' || o.text.length > MAX_TEXT) return
  // Spike Q3b: while Claude is busy, submit resolves only when the queued message is sent, so
  // the ack cannot wait for it. An early rejection (no session bound yet) means not sent: give
  // it a moment to reject, then acknowledge. The app's own timeout reports a rejection.
  const sent = $.prompt.submit({ text: o.text })
  const early = await Promise.race([
    sent.then(
      () => 'ok',
      () => 'rejected',
    ),
    $.clock.sleep(500).then(() => 'pending'),
  ])
  if (early === 'rejected') return
  void sent.catch(() => undefined)
  await $.fs.write(`${d}/outbox/${o.id}.ack`, '')
}

/** The accent, deep: the pill's ground (mixed with black, ~75 %, matching the approved demo). */
function deep(hex: string): string {
  const n = parseInt(hex.slice(1), 16)
  const c = (shift: number) => Math.round(((n >> shift) & 0xff) * 0.25).toString(16).padStart(2, '0')
  return `#${c(16)}${c(8)}${c(0)}`
}

async function poll($: EngineInterface, t: number) {
  const d = await base($)
  const session = await me($)
  const seen = presses
  let target = await readJson($, `${d}/target.json`)
  const was = await read($, band)
  // After a /clear the target follows the conversation that takes the old one's place. Not armed, it is a dead one's.
  if (sid && sid !== session) {
    left = sid
    if (was.armed && target?.session_id === sid) {
      await writeTarget($, session)
      target = { session_id: session }
    }
  }
  sid = session
  // Another session took the target, unless a click here raced the read.
  const taken = target?.session_id !== session
  const armedNow = (cur: VoxBand) => cur.armed && !(taken && presses === seen)
  const armed = armedNow(was)
  if (armed && t - lastBeat >= BEAT_MS) await writeTarget($, session)

  const s = await readJson($, `${d}/status.json`)
  const up = alive(s, t)
  if (up && !s.session_id) left = null
  const mine = up && !!s.session_id && (s.session_id === session || s.session_id === left)
  const accent = up && /^#[0-9A-Fa-f]{6}$/.test(s.accent_dark) ? s.accent_dark : was.accent
  const kind: VoxBand['kind'] = !up
    ? 'offline'
    : mine && (s.state === 'listening' || s.state === 'transcribing')
      ? s.state
      : 'ready'
  const conversation = up && s.conversation === true
  // An app from before conversation mode writes no such field and ignores the button, so it is not drawn.
  const canConverse = up && typeof s.conversation === 'boolean'
  const next: VoxBand = { kind, armed, conversation, canConverse, since: kind === 'listening' ? Number(s.since) || t : 0, accent }
  if (JSON.stringify(next) !== JSON.stringify(was)) await update($, band, cur => ({ ...next, armed: armedNow(cur) }))

  await drainOutbox($, d, session, t)
}

async function tick($: EngineInterface) {
  // The whole body sits in the try: a failure of clock, read or update must trip the breaker
  // too, not just a failure inside poll.
  try {
    const t = await $.clock.now()
    const shown = await read($, band)
    if (shown.kind === 'listening' || shown.kind === 'transcribing') await update($, now, () => t)
    if (ticks++ % 2 !== 0 || polling) return
    polling = true
    try {
      await poll($, t)
    } finally {
      polling = false
    }
    errors = 0
  } catch {
    if (++errors >= TRIP_AFTER) {
      timer?.cancel()
      await update($, band, (b): VoxBand => ({ ...b, kind: 'broken' }))
    }
  }
}

function startTimer($: EngineInterface) {
  if (timer) return
  timer = $.clock.every(TICK_MS, () => void tick($).catch(() => undefined))
}

/** A button's work, then a poll so the band answers at once; never throws into Claude Code. */
function press($: EngineInterface, run: () => Promise<unknown>) {
  return () => {
    presses++
    void run()
      .then(async () => poll($, await $.clock.now()))
      .catch(() => undefined)
  }
}

function wave(t: number) {
  const n = Math.floor(t / TICK_MS)
  let s = ''
  for (let i = 0; i < 10; i++) s += WAVE[Math.floor((Math.sin(n * 0.7 + i * 0.9) + 1) * 3)]
  return s
}

type Node = { props?: { key?: unknown }; children?: unknown[] }

/** The tree with `row` added at the foot of the Box keyed `cg-beside` (Cogitator's side column); null when none is. */
function intoSlot(tree: unknown, row: unknown): unknown {
  if (!tree || typeof tree !== 'object') return null
  if (Array.isArray(tree)) {
    for (let i = 0; i < tree.length; i++) {
      const hit = intoSlot(tree[i], row)
      if (hit) return tree.map((c, j) => (j === i ? hit : c))
    }
    return null
  }
  const node = tree as Node
  const kids = node.children ?? []
  if (node.props?.key === 'cg-beside') return { ...node, children: [...kids, row] }
  for (let i = 0; i < kids.length; i++) {
    const hit = intoSlot(kids[i], row)
    if (hit) return { ...node, children: kids.map((c, j) => (j === i ? hit : c)) }
  }
  return null
}

export const register: Register = on => {
  on('session.start', async ($, e, next) => {
    // A timer started inside a request may end with it; the session start owns it.
    try {
      startTimer($)
    } catch {
      // No band this session; Claude Code carries on.
    }
    return next(e)
  })

  // Never a subagent's turn, an interrupted one or an empty one. Whatever happens here, the turn ends as it would have.
  on('turn.complete', async ($, e, next) => {
    try {
      if (e.reason === 'answer' && !e.agentId && e.answer.trim() !== '') {
        const b = await read($, band)
        if (b.armed && b.conversation) await handTurn($, e.answer)
      }
    } catch {
      // Not read aloud this once; the reply is on screen anyway.
    }
    return next(e)
  })

  // Answered here, without `next`: no prompt reaches the model, so no turn and no hook card.
  on('command.run', async ($, e, next) => {
    const command = READS.get(e.command)
    if (!command) return next(e)
    await readAloud($, command)
    return {}
  })

  on('ui.render', { component: 'AbovePrompt' }, async ($, e, next) => {
    // `next(e)` runs exactly once, however the try below ends: computing `ours` throwing must
    // never cause it to run a second time.
    let ours: JSX.Element | null = null
    const elements = $.ui.resolve(e)
    const { Box, Text, Button } = elements
    // The terminal keeps its look; the graphical surfaces (an element table with Svg) draw the Instrument band.
    const gfx = e.surface !== 'terminal' && 'Svg' in elements
    try {
      startTimer($) // a plugin reload may draw before any session start
      const b = await read($, band)
      const busy = b.kind === 'listening' || b.kind === 'transcribing'
      const t = busy ? await read($, now) : 0
      const ground = deep(b.accent)

      // One row: a tinted pill, no border, so it sits level with the buttons.
      const pill = (dot: string, dotColor: string, label: string, bg: string, extra?: JSX.Element) => (
        <Box key="vox-pill" backgroundColor={bg} paddingX={1} flexDirection="row" gap={1}>
          <Text color={dotColor}>{dot}</Text>
          <Text color="white">{label}</Text>
          {extra}
        </Box>
      )

      // The Instrument pieces, borderless as the rest of the band (its divider is its only rule): the state as a dot and
      // a word in its colour, related buttons grouped by space alone.
      const chip = (color: string, dot: string, label: string, extra?: JSX.Element) => (
        <Box key="vox-pill" flexDirection="row" gap={1}>
          <Text key="vox-dot" color={color}>{dot}</Text>
          <Text color={color}>{label}</Text>
          {extra}
        </Box>
      )
      const segment = (key: string, ...children: JSX.Element[]) => (
        <Box key={key} flexDirection="row" gap={1} alignItems="center">
          {children}
        </Box>
      )
      const toggleArm = press($, async () => {
        const v = await update($, band, x => ({ ...x, armed: !x.armed }))
        await writeTarget($, v.armed ? await me($) : null)
      })
      // Conversation follows the armed session: with it on elsewhere, the first press brings it here, the next turns it off.
      const toggleConversation = press($, async () => {
        const was = await read($, band)
        await update($, band, x => ({ ...x, armed: true }))
        await writeTarget($, await me($))
        if (was.armed || !was.conversation) await writeMic($, 'conversation')
      })
      const talk = press($, async () => {
        await update($, band, x => ({ ...x, armed: true }))
        await writeTarget($, await me($))
        await writeMic($, 'start')
      })
      // Not `$.command.run`: a plugin's own call skips its own `command.run` hook and would reach the model.
      const readFr = press($, () => readAloud($, 'parle'))
      const readEn = press($, () => readAloud($, 'say'))
      const send = press($, () => writeMic($, 'stop'))
      const cancel = press($, () => writeMic($, 'cancel'))
      const spinner = () => SPIN.charAt(Math.floor(t / TICK_MS) % SPIN.length)

      if (b.kind === 'offline') {
        ours = null // Vox-Scribe closed: no band; it comes back with the app's first beat.
      } else if (gfx) {
        const row = (...children: (JSX.Element | null)[]) => (
          <Box key="vox-band" flexDirection="row" gap={2} alignItems="center">
            {children}
          </Box>
        )
        if (b.kind === 'broken') {
          ours = row(chip(MK.grey, '○', 'Vox · désactivé (erreur)'))
        } else if (b.kind === 'listening') {
          const secs = Math.max(0, Math.floor((t - b.since) / 1000))
          const clock = `${Math.floor(secs / 60)}:${String(secs % 60).padStart(2, '0')}`
          ours = row(
            chip(MK.red, '●', clock, <Text color={MK.yellow}>{wave(t)}</Text>),
            segment(
              'vox-mic',
              <Button key="vox-send" variant="primary" label="■ envoyer" onPress={send} />,
              <Button key="vox-cancel" plain dimColor label="✕ annuler" onPress={cancel} />,
            ),
          )
        } else if (b.kind === 'transcribing') {
          ours = row(chip(MK.purple, spinner(), 'Vox · transcription…'))
        } else {
          ours = row(
            b.armed ? chip(MK.cyan, '◉', b.conversation ? 'Vox · conversation' : 'Vox · cible') : chip(MK.green, '◎', 'Vox · prêt'),
            segment(
              'vox-dictation',
              b.armed ? (
                <Button key="vox-arm" variant="primary" label="désarmer" onPress={toggleArm} />
              ) : (
                <Button key="vox-arm" plain label="cibler" onPress={toggleArm} />
              ),
              <Button key="vox-talk" plain label="parler" onPress={talk} />,
              !b.canConverse ? null : b.armed && b.conversation ? (
                <Button key="vox-conv" variant="primary" label="conversation" onPress={toggleConversation} />
              ) : (
                <Button key="vox-conv" plain label="conversation" onPress={toggleConversation} />
              ),
            ),
            // Read the last reply aloud: two actions, neither one a standing choice, so neither is lit.
            segment(
              'vox-read',
              <Text key="vox-read-label" color={MK.grey}>lire</Text>,
              <Button key="vox-fr" plain dimColor label="fr" onPress={readFr} />,
              <Button key="vox-en" plain dimColor label="en" onPress={readEn} />,
            ),
          )
        }
      } else if (b.kind === 'broken') {
        ours = (
          <Box key="vox-band" flexDirection="row" gap={1} alignItems="center">
            {pill('○', 'gray', 'Vox · désactivé (erreur)', MUTED_BG)}
          </Box>
        )
      } else if (b.kind === 'listening') {
        const secs = Math.max(0, Math.floor((t - b.since) / 1000))
        const clock = `${Math.floor(secs / 60)}:${String(secs % 60).padStart(2, '0')}`
        ours = (
          <Box key="vox-band" flexDirection="row" gap={1} alignItems="center">
            {pill('●', RECORDING, clock, RECORDING_BG, <Text color={b.accent}>{wave(t)}</Text>)}
            <Button key="vox-send" variant="primary" label="■ envoyer" onPress={send} />
            <Button key="vox-cancel" plain dimColor label="✕ annuler" onPress={cancel} />
          </Box>
        )
      } else if (b.kind === 'transcribing') {
        ours = (
          <Box key="vox-band" flexDirection="row" gap={1} alignItems="center">
            {pill(spinner(), b.accent, 'Vox · transcription…', ground)}
          </Box>
        )
      } else {
        ours = (
          <Box key="vox-band" flexDirection="row" gap={2} alignItems="center">
            {pill(b.armed ? '◉' : '◎', b.accent, b.armed ? (b.conversation ? 'Vox · conversation' : 'Vox · cible') : 'Vox · prêt', b.armed ? ground : MUTED_BG)}
            <Button
              key="vox-arm"
              plain
              dimColor={!b.armed}
              label={b.armed ? '🎯 désarmer' : '🎯 cibler'}
              onPress={toggleArm}
            />
            <Button
              key="vox-talk"
              plain
              label="🎙 parler"
              onPress={talk}
            />
            {b.canConverse ? (
              <Button
                key="vox-conv"
                plain
                dimColor={!(b.armed && b.conversation)}
                label="💬 conversation"
                onPress={toggleConversation}
              />
            ) : null}
            <Button key="vox-fr" plain dimColor label="🔊 fr" onPress={readFr} />
            <Button key="vox-en" plain dimColor label="🔊 en" onPress={readEn} />
          </Box>
        )
      }
    } catch {
      ours = null
    }
    const rest = await next(e)
    if (!ours) return rest
    // Cogitator's band keeps a column beside its own (keyed `cg-beside`): Vox goes at its foot, under the gauges, so
    // the band stays two rows high. Should Cogitator draw above Vox instead, Vox is already in that column.
    const slotted = intoSlot(rest, ours)
    if (slotted) return slotted as JSX.Element
    // Elsewhere the other plugins' bands go first: Vox sits below them, one blank line apart.
    return (
      <Box key="vox-col" flexDirection="column" gap={1}>
        {rest}
        {ours}
      </Box>
    )
  })
}
