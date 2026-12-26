import type { On } from 'claude-code'
import { expect, mock, test } from 'claude-code/testing'

// The band drawn from the app's files, which the test plays: a map of path to text beneath $.fs.
const SURFACES = ['terminal', 'desktop'] as const
const LOCAL = 'C:/Users/test/AppData/Local'
const DIR = `${LOCAL}/VoxScribe/claude`
const T0 = 1_700_000_000_000
const SESSION = 'session-a'
const PROPS = {
  hasSurvey: false,
  isWorking: false,
  maxRows: 10,
  bodyColumns: 120,
  scroll: { offset: 0, bodyRows: 10 },
  view: {},
}

/** The engine hands $.fs a Windows path; the test keys its files with forward slashes. */
const slash = (path: string) => path.replace(/\\/g, '/')

function world(on: On, files: Map<string, string>, cogitator = false, session = () => SESSION) {
  mock.env(on, { LOCALAPPDATA: LOCAL, USERPROFILE: 'C:/Users/test' })
  on('session.id', () => ({ value: session() }))
  on('session.root', () => ({ value: 'C:\\work\\repo' }))
  on('session.cwd', () => ({ value: 'C:\\work\\repo\\sub' }))
  on('fs.exists', ($, e) => ({ value: files.has(slash(e.path)) }))
  // Another plugin's row: an empty box; or Cogitator's, its column beside a side column.
  on('ui.render', { component: 'AbovePrompt' }, ($, e) => {
    const { Box, Text } = $.ui.resolve(e)
    if (!cogitator) return Box({ key: 'engine' })
    return Box({
      key: 'cogitator',
      flexDirection: 'row',
      children: [Box({ key: 'cogitator-row', children: [Text({ children: 'kev prêt' })] }), Box({ key: 'cg-beside', flexDirection: 'column', children: [Box({ key: 'gauges' })] })],
    } as never)
  })
  on('fs.read', ($, e) => {
    const text = files.get(slash(e.path))
    return text === undefined ? { deny: `ENOENT ${e.path}` } : { value: text }
  })
  on('fs.write', ($, e) => {
    files.set(slash(e.path), e.text)
    return { value: undefined }
  })
  on('turn.complete', ($, e) => ({ text: e.answer })) // the engine beneath: a hook hands it on with next
  return mock.clock(on, { now: T0 })
}

for (const surface of SURFACES) {
  test(`${surface}: no status.json draws no band`, async ($, on) => {
    const clock = world(on, new Map())
    const ui = await $.ui.mount({ plugin: 'voxscribe', surface, component: 'AbovePrompt', props: PROPS })
    await clock.advance(600)
    expect(await ui.find({ key: 'vox-band' })).toBeFalsy()
    expect(await ui.findAll({ type: 'Button' })).toHaveLength(0)
  })

  test(`${surface}: a fresh status draws the ready pill and four buttons`, async ($, on) => {
    const files = new Map([[`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })]])
    const clock = world(on, files)
    const ui = await $.ui.mount({ plugin: 'voxscribe', surface, component: 'AbovePrompt', props: PROPS })
    await clock.advance(600)
    expect((await ui.find({ key: 'vox-pill' }))?.text).toContain('Vox · prêt')
    const keys = (await ui.findAll({ type: 'Button' })).map(b => b.key)
    expect(keys).toEqual(['vox-arm', 'vox-talk', 'vox-fr', 'vox-en'])

    await clock.advance(6000) // the app stopped beating
    expect(await ui.find({ key: 'vox-band' })).toBeFalsy()

    files.set(`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: clock.now(), beat: clock.now() }))
    await clock.advance(600) // the app is back
    expect((await ui.find({ key: 'vox-pill' }))?.text).toContain('Vox · prêt')
  })
}

test('an outbox for this session is submitted once and acknowledged', async ($, on) => {
  const files = new Map<string, string>()
  const clock = world(on, files)
  const submitted: string[] = []
  on('prompt.submit', ($, e) => {
    submitted.push(e.text)
    return new Promise(() => undefined) // busy: resolves only when the queued turn is sent
  })
  files.set(`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 }))
  files.set(`${DIR}/outbox/${SESSION}.json`, JSON.stringify({ id: 'abc', text: 'bonjour', ts: T0 }))

  await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(1500)

  expect(submitted).toEqual(['bonjour'])
  expect(files.has(`${DIR}/outbox/abc.ack`)).toBe(true)
})

test('a stale outbox (older than 6s) is never submitted and not acked', async ($, on) => {
  const files = new Map<string, string>()
  const clock = world(on, files)
  const submitted: string[] = []
  on('prompt.submit', ($, e) => {
    submitted.push(e.text)
    return new Promise(() => undefined)
  })
  files.set(`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 }))
  // Already older than STALE_MS (6000ms) the moment the first poll reads it.
  files.set(`${DIR}/outbox/${SESSION}.json`, JSON.stringify({ id: 'stale', text: 'bonjour', ts: T0 - 7000 }))

  await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(1500)

  expect(submitted).toEqual([])
  expect(files.has(`${DIR}/outbox/stale.ack`)).toBe(false)
})

test('an oversized outbox text is never submitted', async ($, on) => {
  const files = new Map<string, string>()
  const clock = world(on, files)
  const submitted: string[] = []
  on('prompt.submit', ($, e) => {
    submitted.push(e.text)
    return new Promise(() => undefined)
  })
  files.set(`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 }))
  files.set(`${DIR}/outbox/${SESSION}.json`, JSON.stringify({ id: 'big', text: 'x'.repeat(40_000), ts: T0 }))

  await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(1500)

  expect(submitted).toEqual([])
  expect(files.has(`${DIR}/outbox/big.ack`)).toBe(false)
})

test('a blank outbox text is never submitted', async ($, on) => {
  const files = new Map<string, string>()
  const clock = world(on, files)
  const submitted: string[] = []
  on('prompt.submit', ($, e) => {
    submitted.push(e.text)
    return new Promise(() => undefined)
  })
  files.set(`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 }))
  files.set(`${DIR}/outbox/${SESSION}.json`, JSON.stringify({ id: 'blank', text: '   ', ts: T0 }))

  await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(1500)

  expect(submitted).toEqual([])
  expect(files.has(`${DIR}/outbox/blank.ack`)).toBe(false)
})

test('cibler arms this session until another one takes the target; parler asks for the mic', async ($, on) => {
  const files = new Map([[`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })]])
  const clock = world(on, files)
  const ui = await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)

  await ui.press({ key: 'vox-arm' })
  expect((await ui.find({ key: 'vox-pill' }))?.text).toContain('Vox · cible')
  expect(JSON.parse(files.get(`${DIR}/target.json`) ?? '{}').session_id).toBe(SESSION)

  await clock.advance(2400) // polls and a heartbeat later, still armed
  expect((await ui.find({ key: 'vox-pill' }))?.text).toContain('Vox · cible')

  files.set(`${DIR}/target.json`, JSON.stringify({ session_id: 'session-b', beat: clock.now() }))
  await clock.advance(600)
  expect((await ui.find({ key: 'vox-pill' }))?.text).toContain('Vox · prêt')

  await ui.press({ key: 'vox-talk' })
  expect(JSON.parse(files.get(`${DIR}/mic.json`) ?? '{}')).toMatchObject({ session_id: SESSION, action: 'start' })
  expect(JSON.parse(files.get(`${DIR}/target.json`) ?? '{}').session_id).toBe(SESSION)
})

test('after a /clear the armed target, the mic and the reading follow the new session', async ($, on) => {
  let id = SESSION
  const files = new Map([
    [`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })],
    ['C:/Users/test/.claude/projects/C--work-repo/session-new.jsonl', '{}'],
  ])
  const clock = world(on, files, false, () => id)
  const ui = await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)
  await ui.press({ key: 'vox-arm' })

  id = 'session-new'
  await clock.advance(600)
  expect(JSON.parse(files.get(`${DIR}/target.json`) ?? '{}').session_id).toBe('session-new')
  expect((await ui.find({ key: 'vox-pill' }))?.text).toContain('Vox · cible')

  await ui.press({ key: 'vox-talk' })
  expect(JSON.parse(files.get(`${DIR}/mic.json`) ?? '{}')).toMatchObject({ session_id: 'session-new', action: 'start' })
  await ui.press({ key: 'vox-fr' })
  expect(JSON.parse(files.get(REQUEST) ?? '{}')).toMatchObject({ command: 'parle', session_id: 'session-new' })
})

test('a /clear while recording keeps the buttons that stop it', async ($, on) => {
  let id = SESSION
  const files = new Map([
    [`${DIR}/status.json`, JSON.stringify({ state: 'listening', session_id: SESSION, since: T0, beat: T0 })],
    [`${DIR}/target.json`, JSON.stringify({ session_id: SESSION, beat: T0 })],
  ])
  const clock = world(on, files, false, () => id)
  const ui = await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)
  expect(await ui.find({ key: 'vox-cancel' })).toBeTruthy()
  for (id of ['session-new', 'session-newer']) {
    await clock.advance(600)
    expect(await ui.find({ key: 'vox-cancel' })).toBeTruthy()
  }
})

test('a /clear of a session that is not armed arms nothing', async ($, on) => {
  let id = SESSION
  const files = new Map([
    [`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })],
    [`${DIR}/target.json`, JSON.stringify({ session_id: SESSION, beat: 1 })],
  ])
  const clock = world(on, files, false, () => id)
  await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)
  id = 'session-new'
  await clock.advance(600)
  expect(JSON.parse(files.get(`${DIR}/target.json`) ?? '{}')).toEqual({ session_id: SESSION, beat: 1 })
})

test('a /clear does not take the target from another session', async ($, on) => {
  let id = SESSION
  const files = new Map([
    [`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })],
    [`${DIR}/target.json`, JSON.stringify({ session_id: 'session-b', beat: T0 })],
  ])
  const clock = world(on, files, false, () => id)
  await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)
  id = 'session-new'
  await clock.advance(600)
  expect(JSON.parse(files.get(`${DIR}/target.json`) ?? '{}').session_id).toBe('session-b')
})

test('desktop draws the Instrument band borderless: a coloured dot and word, plain buttons, the target lit', async ($, on) => {
  const files = new Map([[`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })]])
  const clock = world(on, files)
  const ui = await $.ui.mount({ plugin: 'voxscribe', surface: 'desktop', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)

  // The band's divider is its only rule: no box of Vox draws a border.
  for (const key of ['vox-pill', 'vox-dictation', 'vox-read']) {
    expect((await ui.find({ key }))?.props?.borderStyle).toBeUndefined()
  }
  const dot = async () => JSON.stringify(await ui.drawn()).match(/"color":"(#[0-9a-f]{6})"\},"children":\["[◎◉●]"\]/)?.[1]
  expect(await dot()).toBe('#a9dc76')
  expect((await ui.find({ key: 'vox-arm' }))?.props?.plain).toBe(true)

  await ui.press({ key: 'vox-arm' })
  expect(await dot()).toBe('#78dce8')
  expect((await ui.find({ key: 'vox-arm' }))?.props?.variant).toBe('primary')

  files.set(`${DIR}/status.json`, JSON.stringify({ state: 'listening', session_id: SESSION, since: clock.now(), beat: clock.now() }))
  await clock.advance(600)
  expect(await dot()).toBe('#ff6188')
  expect((await ui.find({ key: 'vox-mic' }))?.props?.borderStyle).toBeUndefined()
  expect((await ui.find({ key: 'vox-send' }))?.props?.variant).toBe('primary')
})

test('terminal keeps its tinted pill and loose plain buttons', async ($, on) => {
  const files = new Map([[`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })]])
  const clock = world(on, files)
  const ui = await $.ui.mount({ plugin: 'voxscribe', surface: 'terminal', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)

  const pill = (await ui.find({ key: 'vox-pill' }))?.props
  expect(pill?.backgroundColor).toBe('#2A2A2A')
  expect(pill?.borderStyle).toBeUndefined()
  expect(await ui.find({ key: 'vox-dictation' })).toBeFalsy()
  expect((await ui.find({ key: 'vox-arm' }))?.props?.plain).toBe(true)
})

// /parle and /say are answered by the mod: nothing beneath it runs, so no prompt reaches the model.
const TRANSCRIPT = `C:/Users/test/.claude/projects/C--work-repo/${SESSION}.jsonl`
const REQUEST = `${LOCAL}/VoxScribe/speak/request.json`

function reader(on: On, files: Map<string, string>) {
  const clock = world(on, files)
  const beneath: string[] = []
  const toasts: string[] = []
  on('command.run', ($, e) => {
    beneath.push(e.command)
    return { text: 'the prompt the model would read' }
  })
  on('ui.toast', ($, e) => {
    toasts.push(e.text)
    return { value: undefined }
  })
  return { clock, beneath, toasts }
}

for (const command of ['parle', 'say', 'voxscribe:parle', 'voxscribe:say']) {
  test(`/${command} hands Vox-Scribe the transcript and runs nothing beneath`, async ($, on) => {
    const files = new Map([
      [`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })],
      [TRANSCRIPT, '{}'],
    ])
    const { beneath, toasts } = reader(on, files)
    const got = await $.command.run({ command })
    expect(got.text).toBeUndefined()
    expect(beneath).toEqual([])
    expect(toasts).toEqual([])
    expect(JSON.parse(files.get(REQUEST) ?? '{}')).toEqual({
      command: command.endsWith('say') ? 'say' : 'parle',
      transcript_path: TRANSCRIPT,
      session_id: SESSION,
      ts: T0,
    })
  })
}

// Conversation mode. Armed and on, a finished main-loop answer goes to the app with its own text.
const statusOn = (conversation: boolean) => JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0, conversation })

async function armed($: never, on: On, conversation: boolean) {
  const files = new Map([
    [`${DIR}/status.json`, statusOn(conversation)],
    [TRANSCRIPT, '{}'],
  ])
  const clock = world(on, files)
  const ui = await ($ as any).ui.mount({ plugin: 'voxscribe', surface: 'desktop', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)
  await ui.press({ key: 'vox-arm' })
  files.set(`${DIR}/status.json`, JSON.stringify({ ...JSON.parse(statusOn(conversation)), beat: clock.now() }))
  await clock.advance(600)
  return { files, clock, ui }
}

const ANSWER = { answer: 'Voilà.', durationMs: 10, isAborted: false, turnId: 't1', reason: 'answer' }

test('armed with conversation on, a finished turn hands the app its text and ends as it would have', async ($, on) => {
  const { files, ui } = await armed($ as never, on, true)
  expect((await ui.find({ key: 'vox-pill' }))?.text).toContain('Vox · conversation')
  const ended = await $.turn.complete(ANSWER as never)
  expect(ended.text).toBe('Voilà.')
  expect(JSON.parse(files.get(REQUEST) ?? '{}')).toMatchObject({
    command: 'turn',
    text: 'Voilà.',
    session_id: SESSION,
  })
})

for (const surface of SURFACES) {
  test(`${surface}: an app that knows conversation mode gets its button, off or on`, async ($, on) => {
    const files = new Map([[`${DIR}/status.json`, statusOn(false)]])
    const clock = world(on, files)
    const ui = await $.ui.mount({ plugin: 'voxscribe', surface, component: 'AbovePrompt', props: PROPS })
    await clock.advance(600)
    expect((await ui.findAll({ type: 'Button' })).map(b => b.key)).toEqual(['vox-arm', 'vox-talk', 'vox-conv', 'vox-fr', 'vox-en'])
  })
}

test('with conversation off, a turn writes nothing', async ($, on) => {
  const { files } = await armed($ as never, on, false)
  await $.turn.complete(ANSWER as never)
  expect(files.has(REQUEST)).toBe(false)
})

for (const [name, turn] of [
  ['a subagent', { ...ANSWER, agentId: 'agent-1' }],
  ['an interrupted', { ...ANSWER, reason: 'aborted', isAborted: true }],
  ['an empty', { ...ANSWER, answer: '  ' }],
] as const) {
  test(`${name} turn is never read`, async ($, on) => {
    const { files } = await armed($ as never, on, true)
    await $.turn.complete(turn as never)
    expect(files.has(REQUEST)).toBe(false)
  })
}

test('an unarmed session is never read', async ($, on) => {
  const files = new Map([[`${DIR}/status.json`, statusOn(true)]])
  const clock = world(on, files)
  await $.ui.mount({ plugin: 'voxscribe', surface: 'desktop', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)
  await $.turn.complete(ANSWER as never)
  expect(files.has(REQUEST)).toBe(false)
})

test('the conversation button arms this session and flips the mode, but only brings it here when on elsewhere', async ($, on) => {
  const files = new Map([[`${DIR}/status.json`, statusOn(false)]])
  const clock = world(on, files)
  const ui = await $.ui.mount({ plugin: 'voxscribe', surface: 'desktop', component: 'AbovePrompt', props: PROPS })
  await clock.advance(600)
  await ui.press({ key: 'vox-conv' })
  expect(JSON.parse(files.get(`${DIR}/mic.json`) ?? '{}')).toMatchObject({ session_id: SESSION, action: 'conversation' })
  expect(JSON.parse(files.get(`${DIR}/target.json`) ?? '{}').session_id).toBe(SESSION)

  // Another session took it, with the mode on: pressing here moves it, it does not turn it off.
  files.delete(`${DIR}/mic.json`)
  files.set(`${DIR}/target.json`, JSON.stringify({ session_id: 'session-b', beat: clock.now() }))
  files.set(`${DIR}/status.json`, JSON.stringify({ ...JSON.parse(statusOn(true)), beat: clock.now() }))
  await clock.advance(600)
  await ui.press({ key: 'vox-conv' })
  expect(JSON.parse(files.get(`${DIR}/target.json`) ?? '{}').session_id).toBe(SESSION)
  expect(files.has(`${DIR}/mic.json`)).toBe(false)
})

test('another command passes through untouched', async ($, on) => {
  const { beneath } = reader(on, new Map())
  expect((await $.command.run({ command: 'compact' })).text).toBe('the prompt the model would read')
  expect(beneath).toEqual(['compact'])
})

test('with Vox-Scribe closed, /parle says so in a toast and writes nothing', async ($, on) => {
  const files = new Map([[TRANSCRIPT, '{}']])
  const { beneath, toasts } = reader(on, files)
  await $.command.run({ command: 'voxscribe:parle' })
  expect(beneath).toEqual([])
  expect(toasts).toEqual(["Vox-Scribe n'est pas lancé : rien ne sera lu."])
  expect(files.has(REQUEST)).toBe(false)
})

test('with no transcript on disk, /say says so in a toast and writes nothing', async ($, on) => {
  const files = new Map([[`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })]])
  const { beneath, toasts } = reader(on, files)
  await $.command.run({ command: 'voxscribe:say' })
  expect(beneath).toEqual([])
  expect(toasts).toEqual(["This session's transcript was not found: nothing will be read."])
  expect(files.has(REQUEST)).toBe(false)
})

for (const surface of SURFACES) {
  test(`${surface}: the fr and en buttons read aloud as /parle and /say do`, async ($, on) => {
    const files = new Map([
      [`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })],
      [TRANSCRIPT, '{}'],
    ])
    const { clock, beneath } = reader(on, files)
    const ui = await $.ui.mount({ plugin: 'voxscribe', surface, component: 'AbovePrompt', props: PROPS })
    await clock.advance(600)
    await ui.press({ key: 'vox-fr' })
    expect(JSON.parse(files.get(REQUEST) ?? '{}').command).toBe('parle')
    await ui.press({ key: 'vox-en' })
    expect(JSON.parse(files.get(REQUEST) ?? '{}').command).toBe('say')
    expect(beneath).toEqual([])
  })
}

for (const surface of SURFACES) {
  test(`${surface}: beside Cogitator Vox draws a row of its own and leaves Cogitator's alone`, async ($, on) => {
    const files = new Map([[`${DIR}/status.json`, JSON.stringify({ state: 'idle', session_id: null, since: T0, beat: T0 })]])
    const clock = world(on, files, true)
    const ui = await $.ui.mount({ plugin: 'voxscribe', surface, component: 'AbovePrompt', props: PROPS })
    await clock.advance(600)
    type N = { props?: { key?: string }; children?: unknown[]; part?: { plugin: string } }
    const keys = (n: N): unknown[] => [n?.props?.key, ...(n?.children ?? []).flatMap(c => keys(c as N))].filter(Boolean)
    // Claude Code asks each plugin for its row and stacks them: one each, and neither inside the other.
    const rows = ((await ui.drawn()) as N).children as N[]
    expect(rows.map(r => r.part?.plugin).sort()).toEqual(['test', 'voxscribe'])
    const vox = rows.find(r => r.part?.plugin === 'voxscribe')
    expect(keys(vox as N).filter(k => k === 'vox-band' || k === 'cogitator')).toEqual(['vox-band'])
    expect(keys(rows.find(r => r.part?.plugin === 'test') as N)).toEqual(['cogitator', 'cogitator-row', 'cg-beside', 'gauges'])
    expect(await ui.find({ key: 'vox-arm' })).toBeTruthy()
  })
}
