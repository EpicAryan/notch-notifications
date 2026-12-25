// Tests for the session-notifier mod. scripts/test-mods.sh runs them on a copy: claude plugin test <folder of the copy>
// Nothing here starts a program or a session: the engine, the clock and the notch's helper are pretended.
import { expect, mock, test } from 'claude-code/testing'

const say = (decision: object) => JSON.stringify({ hookSpecificOutput: { hookEventName: 'PermissionRequest', decision } })
const ALLOW = say({ behavior: 'allow' })
const REJECT = say({ behavior: 'deny', message: 'no' })
const DESKTOP = { cwd: '/work/shop', surface: null, isInteractive: false } as const
const TERMINAL = { cwd: '/work/shop', surface: 'terminal', isInteractive: true } as const
const PROMPT = { tool_name: 'Bash', tool_input: { command: 'npm publish', description: 'Publish' } }

const never = async function* (clock: any) { await clock.sleep(1e12); yield '' }
const after = (ms: number, ...parts: string[]) => async function* (clock: any) { await clock.sleep(ms); yield* parts }

/** Everything beneath the mod. `helper` plays the notch for a prompt: what it yields is what the real helper would print. */
function world(on: any, { entry = 'claude-desktop', helper = never as (clock: any) => AsyncGenerator<string>, slow = 0, broken = false, record = '', records = [] as string[], env = {} as Record<string, string>, goesOnAs = 'session-2', limits = [] as any } = {}) {
  const clock = mock.clock(on)
  const seen = { told: [] as any[], asked: [] as any[], left: [] as any[], stopped: 0, runs: [] as any[] }
  mock.env(on, { CLAUDE_CODE_ENTRYPOINT: entry, ...(entry === 'claude-desktop' ? { CLAUDE_CODE_HOST_SESSION_ID: 'local_ab-1' } : {}), ...env })
  let id = 'session-1'
  on('session.id', () => ({ value: id }))
  on('session.load', () => { id = goesOnAs; return { skip: 'the test kit lets only Claude answer with an id' } })
  on('session.root', () => ({ value: '/work/shop' }))
  on('session.usage', () => {
    if (limits === 'broken') throw new Error('cannot say')
    return { value: { startedAt: 0, context: {}, rateLimits: limits } } as any
  })
  on('session.info', () => ({ value: { transcriptPath: '/records/session-1.jsonl' } }))
  on('session.start', (_: any, e: any) => ({ cwd: e.cwd }))
  on('session.state', (_: any, e: any) => ({ status: e.status }))
  on('session.measure', (_: any, e: any) => ({ changed: e.changed }))
  on('session.end', (_: any, e: any) => ({ sessionId: e.sessionId }))
  on('turn.start', (_: any, e: any) => ({ turnId: e.turnId }))
  on('turn.complete', (_: any, e: any) => ({ text: e.answer }))
  for (const name of ['UserPromptSubmit', 'PostToolUse', 'PostToolUseFailure', 'PermissionRequest', 'SessionStart']) on(`classic.${name}`, () => ({}))
  on('process.run', async (_: any, e: any) => {
    if (e.argv[0] === 'bash') {  // looks for the title in the session's record
      expect(e.argv[4]).toBe('/records/session-1.jsonl')
      return { value: { exitCode: 0, stdout: records.shift() ?? record, stderr: '', isStdoutTruncated: false, isStderrTruncated: false } }
    }
    seen.runs.push(e)
    if (broken) throw new Error('cannot start')
    if (e.argv[0] === 'setsid') seen.left.push({ argv: e.argv, ...JSON.parse(e.argv[6]) })
    else {
      if (slow > 0 && seen.told.length === 0) { slow = 0; await clock.sleep(1000) }
      seen.told.push({ argv: e.argv, ...JSON.parse(e.init.stdin) })
    }
    return { value: { exitCode: 0, stdout: '', stderr: '', isStdoutTruncated: false, isStderrTruncated: false } }
  })
  on('process.spawn', async function* (_: any, e: any, next: any) {
    seen.asked.push({ argv: e.argv, ...JSON.parse(e.input) })
    if (broken) throw new Error('cannot start')
    const stop = new Promise<'stopped'>((resolve) => next.signal.addEventListener('abort', () => { seen.stopped += 1; resolve('stopped') }))
    const output = helper(clock)
    for (;;) {
      const piece = await Promise.race([output.next(), stop])
      if (piece === 'stopped' || piece.done) return { value: { code: 0, signal: null } }
      yield { stream: 'stdout', text: piece.value }
    }
  })
  return { clock, seen }
}

const turn = (more: object = {}) => ({ text: 'Fix the cart', turnId: 't1', ...more })
const done = (reason: string, more: object = {}) => ({ answer: 'All 42 tests pass.\nMore', durationMs: 5, isAborted: reason === 'aborted', turnId: 't1', reason, ...more }) as any
const events = (list: any[]) => list.map((m) => m.hook_event_name).join(' ')

/** Raise a permission prompt without waiting for it, and note what the mod answers. */
function prompt($: any, more: object = {}) {
  const call = { ended: false, answer: undefined as any }
  void $.classic.PermissionRequest({ ...PROMPT, ...more }).then((r: any) => { call.ended = true; call.answer = r?.decision })
  void $.session.state({ status: 'waiting', waitingFor: 'permission prompt' })  // as Claude says it, a moment later
  return call
}

test('a desktop session shows on the notch as soon as it starts', async ($, on) => {
  const { clock, seen } = world(on)
  await $.session.start(DESKTOP)
  await clock.settle()
  expect(events(seen.told)).toBe('SessionStart')
  expect(seen.told[0].argv.slice(1)).toEqual(['--client', 'Claude', '--place', 'desktop app', '--start', '/work/shop'])
  expect(seen.told[0].session_id).toBe('session-1')
  expect(seen.told[0].notch).toEqual({ app_session: 'local_ab-1', pane: '', distro: '' })  // for Open session
})

test('a session in a terminal says so, and where to find it', async ($, on) => {
  const { clock, seen } = world(on, { entry: 'cli', env: { HERDR_PANE_ID: 'w2:pC', WSL_DISTRO_NAME: 'Ubuntu-22.04' } })
  await $.session.start(TERMINAL)
  await clock.settle()
  expect(seen.told[0].argv).toContain('terminal')
  expect(seen.told[0].notch).toEqual({ app_session: '', pane: 'w2:pC', distro: 'Ubuntu-22.04' })
})

test('a run without a person is never shown, and its prompts are left alone', async ($, on) => {
  const { clock, seen } = world(on, { entry: 'sdk-cli', helper: after(0, ALLOW) })
  await $.session.start(DESKTOP)
  await $.turn.start(turn())
  const call = prompt($)
  await $.turn.complete(done('answer'))
  await $.session.end({ reason: 'other', sessionId: 'session-1', resume: { id: 'session-1' } } as any)
  await clock.advance(1000)
  expect(seen.runs).toEqual([])
  expect(seen.asked).toEqual([])
  expect(call.answer).toBe(undefined)
})

test('a turn shows as working, then as finished, stopped or interrupted', async ($, on) => {
  const { clock, seen } = world(on)
  await $.session.start(DESKTOP)
  for (const reason of ['answer', 'aborted', 'error', 'refusal']) {
    await $.turn.start(turn())
    await $.turn.complete(done(reason))
  }
  await clock.settle()
  expect(events(seen.told)).toBe('SessionStart UserPromptSubmit Stop UserPromptSubmit Interrupt UserPromptSubmit StopFailure UserPromptSubmit StopFailure')
  expect(seen.told[1].prompt).toBe('Fix the cart')
  expect(seen.told[2].last_assistant_message).toBe('All 42 tests pass.\nMore')
})

test('only the beginning of a long prompt or answer leaves the session', async ($, on) => {
  const { clock, seen } = world(on)
  await $.session.start(DESKTOP)
  await $.turn.start(turn({ text: 'p'.repeat(50_000) }))
  await $.turn.complete(done('answer', { answer: 'a'.repeat(50_000) }))
  await clock.settle()
  expect(seen.told[1].prompt.length).toBe(200)
  expect(seen.told[2].last_assistant_message.length).toBe(1000)
})

test('the limits of the plan go along with what follows an answer, and with nothing else', async ($, on) => {
  const limits = [{ kind: 'five_hour', percentUsed: 47, resetsAt: '2026-12-24T22:50:00.000Z' }, { kind: 'seven_day', percentUsed: 78, resetsAt: '2026-12-27T12:00:00.000Z' }]
  const { clock, seen } = world(on, { limits })
  await $.session.start(DESKTOP)
  await $.turn.start(turn())
  prompt($)
  await clock.settle()
  await $.turn.complete(done('answer'))
  await clock.settle()
  expect(seen.asked[0].notch.limits).toEqual(limits)
  expect(seen.told.map((m) => m.notch.limits ?? 'none')).toEqual(['none', 'none', limits])  // at the start of a turn the numbers can be hours old
  expect(seen.told[2].notch.app_session).toBe('local_ab-1')
})

test('in the middle of an answer the notch hears that a limit has moved, and of nothing else that is measured', async ($, on) => {
  const limits = [{ kind: 'five_hour', percentUsed: 91, resetsAt: '2026-12-24T22:50:00.000Z' }]
  const { clock, seen } = world(on, { limits })
  const measured = (...changed: string[]) => $.session.measure({ context: {}, rateLimits: limits, changed } as any)
  await $.session.start(DESKTOP)
  await $.turn.start(turn())
  await measured('context', 'cost', 'promptCache')
  await clock.settle()
  expect(events(seen.told)).toBe('SessionStart UserPromptSubmit')
  await measured('rateLimits', 'cost')
  await clock.settle()
  expect(events(seen.told)).toBe('SessionStart UserPromptSubmit Limits')
  expect(seen.told[2].notch.limits).toEqual(limits)
})

test('a session that cannot say its limits shows up as before', async ($, on) => {
  const { clock, seen } = world(on, { limits: 'broken' })
  await $.session.start(DESKTOP)
  await $.turn.complete(done('answer'))
  await clock.settle()
  expect(events(seen.told)).toBe('SessionStart Stop')
  expect(seen.told[1].notch.limits).toEqual([])
})

test('the turns of subagents change nothing', async ($, on) => {
  const { clock, seen } = world(on)
  await $.session.start(DESKTOP)
  await $.turn.start(turn({ agentId: 'a1' }))
  await $.turn.complete(done('answer', { agentId: 'a1' }))
  await clock.settle()
  expect(events(seen.told)).toBe('SessionStart')
})

test("the session's title is used from the prompt it comes with", async ($, on) => {
  const { clock, seen } = world(on)
  await $.session.start(DESKTOP)
  await clock.settle()
  await $.classic.UserPromptSubmit({ prompt: 'x', session_title: 'Cart totals' })
  await $.turn.start(turn())
  await $.classic.UserPromptSubmit({ prompt: 'y' })
  await $.turn.complete(done('answer'))
  await clock.settle()
  expect(seen.told.map((m) => m.session_title)).toEqual(['', 'Cart totals', 'Cart totals'])
})

test('the title that the app shows is used as soon as it is in the record of the session', async ($, on) => {
  const { clock, seen } = world(on, { record: '{"type":"custom-title","customTitle":"Fix the cart totals","sessionId":"session-1"}\n' })
  await $.session.start(DESKTOP)
  await $.classic.UserPromptSubmit({ prompt: 'x', session_title: 'An older title' })
  await $.turn.complete(done('answer'))
  await clock.settle()
  expect(seen.told.at(-1).session_title).toBe('Fix the cart totals')
})

test('in a terminal the title that Claude made up is used, unless the user gave one', async ($, on) => {
  const made = '{"type":"ai-title","aiTitle":"Fix cart totals","sessionId":"session-1"}\n', given = '{"type":"custom-title","customTitle":"Cart","sessionId":"session-1"}\n'
  const { clock, seen } = world(on, { entry: 'cli', records: [made, made + given] })
  await $.session.start(TERMINAL)
  await clock.settle()
  await $.turn.start(turn())
  await clock.settle()
  expect(seen.told.map((m) => m.session_title)).toEqual(['Fix cart totals', 'Cart'])
})

test('after /clear or /resume the new conversation shows at once, and the old one leaves', async ($, on) => {
  const { clock, seen } = world(on, { entry: 'cli' })
  await $.session.start(TERMINAL)
  await $.classic.UserPromptSubmit({ prompt: 'x', session_title: 'Cart totals' })
  await $.session.load({} as any)
  await clock.settle()
  expect(events(seen.told)).toBe('SessionStart SessionEnd SessionStart')
  expect(seen.told.map((m) => m.session_id)).toEqual(['session-1', 'session-1', 'session-2'])
  expect(seen.told[2].session_title).toBe('')  // the old title does not belong to it
})

test('a conversation that stays, as after a rewind, is not announced again', async ($, on) => {
  const { clock, seen } = world(on, { entry: 'cli', goesOnAs: 'session-1' })
  await $.session.start(TERMINAL)
  await $.session.load({} as any)
  await clock.settle()
  expect(events(seen.told)).toBe('SessionStart')
})

for (const record of ['', 'nonsense', '{"type":"custom-title"}', '[]']) {
  test(`a record without a title ("${record}") changes nothing`, async ($, on) => {
    const { clock, seen } = world(on, { record })
    await $.session.start(DESKTOP)
    await clock.settle()
    expect(seen.told[0].session_title).toBe('')
  })
}

test('messages go out one after the other, even when the first is slow, and Claude does not wait for them', async ($, on) => {
  const { clock, seen } = world(on, { slow: 1000 })
  await $.session.start(DESKTOP)
  await $.turn.start(turn())
  await $.turn.complete(done('answer'))
  expect(seen.told).toEqual([])
  await clock.advance(500)
  expect(seen.runs.length).toBe(1)
  await clock.advance(1000)
  expect(events(seen.told)).toBe('SessionStart UserPromptSubmit Stop')
})

test('Allow on the notch allows the prompt', async ($, on) => {
  const { clock, seen } = world(on, { helper: after(2000, ALLOW.slice(0, 20), ALLOW.slice(20)) })
  await $.session.start(DESKTOP)
  const call = prompt($)
  await clock.advance(1500)
  expect(call.ended).toBe(false)
  expect(seen.asked[0]).toMatchObject({ hook_event_name: 'PermissionRequest', session_id: 'session-1', ...PROMPT })
  expect(seen.asked[0].argv.slice(-2)).toEqual(['--wait', '86400'])  // as long as Claude's own prompt may stay open
  await clock.advance(1500)
  expect(call.answer).toEqual({ behavior: 'allow' })
})

test('Reject on the notch rejects the prompt', async ($, on) => {
  const { clock } = world(on, { helper: after(100, REJECT) })
  await $.session.start(DESKTOP)
  const call = prompt($)
  await clock.advance(1000)
  expect(call.answer.behavior).toBe('deny')
})

const UNCLEAR: Record<string, any> = {
  'silence': { helper: after(100) },
  'nonsense': { helper: after(100, 'allow') },
  'half an answer': { helper: after(100, ALLOW.slice(0, -4)) },
  'two answers': { helper: after(100, REJECT, ALLOW) },
  'an unknown decision': { helper: after(100, say({ behavior: 'maybe' })) },
  'a notch that cannot be reached': { broken: true },
}
for (const [what, options] of Object.entries(UNCLEAR)) {
  test(`${what} is no decision, so Claude's own prompt decides`, async ($, on) => {
    const { clock } = world(on, options)
    await $.session.start(DESKTOP)
    const call = prompt($)
    await clock.advance(1000)
    expect(call.ended).toBe(true)
    expect(call.answer).toBe(undefined)
  })
}

const SETTLED: Record<string, ($: any) => Promise<unknown>> = {
  'the session goes on': ($) => $.session.state({ status: 'busy' }),
  'the session is idle again': ($) => $.session.state({ status: 'idle' }),
  'the command reports back': ($) => $.classic.PostToolUse({ ...PROMPT, tool_response: {}, tool_use_id: 'u1' }),
  'the command fails': ($) => $.classic.PostToolUseFailure({ ...PROMPT, error: 'x', tool_use_id: 'u1' }),
  'the turn ends': ($) => $.turn.complete(done('aborted')),
}
for (const [what, happens] of Object.entries(SETTLED)) {
  test(`answered in Claude: when ${what}, the notch lets go and a late Allow counts for nothing`, async ($, on) => {
    const { clock, seen } = world(on, { helper: after(3000, ALLOW) })
    await $.session.start(DESKTOP)
    await $.session.state({ status: 'busy' })
    await clock.settle()
    const call = prompt($)
    await $.session.state({ status: 'waiting', waitingFor: 'permission prompt' })
    await clock.advance(1000)
    expect(seen.stopped).toBe(0)
    await happens($)
    await clock.advance(5000)
    expect(seen.stopped).toBe(1)
    expect(call.ended).toBe(true)
    expect(call.answer).toBe(undefined)
  })
}

test('answered in Claude while an Allow from the notch is still on its way: Claude wins', async ($, on) => {
  const { clock } = world(on, { helper: async function* (c: any) { await c.sleep(1000); yield ALLOW; await c.sleep(5000) } })
  await $.session.start(DESKTOP)
  await $.session.state({ status: 'waiting', waitingFor: 'permission prompt' })
  const call = prompt($)
  await clock.advance(1500)
  await $.session.state({ status: 'busy' })
  await clock.advance(10_000)
  expect(call.ended).toBe(true)
  expect(call.answer).toBe(undefined)
})

test('an Allow counts only while Claude is still waiting, however close the two answers are', async ($, on) => {
  const { clock } = world(on, { helper: after(1000, ALLOW) })
  await $.session.start(DESKTOP)
  const call = prompt($)
  await clock.advance(950)
  await $.session.state({ status: 'busy' })  // Deny in the app, a twentieth of a second before Allow on the notch
  await clock.advance(5000)
  expect(call.ended).toBe(true)
  expect(call.answer).toBe(undefined)
})

test('another command that reports back does not settle the prompt', async ($, on) => {
  const { clock, seen } = world(on)
  await $.session.start(DESKTOP)
  prompt($)
  await clock.advance(500)
  await $.classic.PostToolUse({ tool_name: 'Bash', tool_input: { command: 'ls' }, tool_response: {}, tool_use_id: 'u2' } as any)
  await $.turn.complete(done('answer', { agentId: 'a1' }))
  await clock.advance(500)
  expect(seen.stopped).toBe(0)
})

test('a prompt that follows right after an answered one stays, even if the news about the first is late', async ($, on) => {
  const { clock, seen } = world(on)
  await $.session.start(DESKTOP)
  await $.session.state({ status: 'waiting', waitingFor: 'permission prompt' })
  prompt($)
  const second = prompt($, { tool_input: { command: 'npm version patch' } })
  await $.session.state({ status: 'busy' })  // the first was answered, but the second is already there
  await clock.advance(100)
  await $.session.state({ status: 'waiting', waitingFor: 'permission prompt' })
  await $.classic.PostToolUse({ ...PROMPT, tool_response: {}, tool_use_id: 'u1' })
  await clock.advance(5000)
  expect(seen.asked.length).toBe(2)
  expect(seen.stopped).toBe(1)
  expect(second.ended).toBe(false)
})

test('a prompt answered before the notch heard of it never appears there', async ($, on) => {
  const { clock, seen } = world(on, { slow: 1000 })
  await $.session.start(DESKTOP)
  const call = prompt($)  // waits, because the message before it is slow
  await $.session.state({ status: 'busy' })
  await clock.advance(5000)
  expect(seen.asked).toEqual([])
  expect(call.answer).toBe(undefined)
})

test('a session that ends says so by a program of its own, because it will not wait', async ($, on) => {
  const { clock, seen } = world(on)
  await $.session.start(DESKTOP)
  await $.session.end({ reason: 'prompt_input_exit', sessionId: 'session-0', resume: { id: 'session-0' } } as any)
  await clock.settle()
  expect(seen.left.length).toBe(1)
  expect(seen.left[0]).toMatchObject({ hook_event_name: 'SessionEnd', session_id: 'session-0', reason: 'prompt_input_exit' })
  expect(seen.left[0].argv.slice(0, 2)).toEqual(['setsid', '-f'])
})

test('without a notch everything in Claude goes on as usual', async ($, on) => {
  const { clock } = world(on, { broken: true })
  expect(await $.session.start(DESKTOP)).toEqual({ cwd: '/work/shop' })
  expect(await $.turn.start(turn())).toEqual({ turnId: 't1' })
  expect((await $.turn.complete(done('answer'))).text).toBe('All 42 tests pass.\nMore')
  expect(await $.session.end({ reason: 'other', sessionId: 's', resume: { id: 's' } } as any)).toEqual({ sessionId: 's' })
  await clock.settle()
})
