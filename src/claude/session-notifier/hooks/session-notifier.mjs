// Session Notifier: shows this Claude session on the notch, and answers its permission prompts from there.
//
// Each message starts the notch's helper, a small Windows program that hands it over and ends. For a permission prompt
// the helper waits for a click instead. If no notch is running it ends at once, and Claude goes on as usual.
//
// Nothing here can allow a command by itself. Only the helper can say "allow", and only after a click on Allow.
// Claude's own prompt stays open the whole time, and the first answer counts.

const HELPER = "@NOTCH_HELPER@"; // filled in by the installer

// What follows an answer. Only then are the numbers of the plan's limits fresh: at the start of a turn they can be hours old.
const AFTER_ANSWER = new Set(["Stop", "StopFailure", "PermissionRequest", "Limits"]);

let place = null; // where this session runs; null means that no person is there, so it is not shown
let where = {}; // how a click on the notch finds this session: its id in the desktop app, or its pane in herdr and its WSL distribution
let title = ""; // as Claude last passed it on
let queue = Promise.resolve(); // messages go out one after the other, so they arrive in the right order
const prompts = new Set(); // permission prompts that are on the notch now
let isWaiting = false; // Claude says that the session waits for the user

export function register(on) {
  on("session.start", async ($, e, next) => {
    const entry = await $.env.get("CLAUDE_CODE_ENTRYPOINT");
    place = entry === "claude-desktop" ? "desktop app" : e.isInteractive ? "terminal" : null;
    where = {
      app_session: (await $.env.get("CLAUDE_CODE_HOST_SESSION_ID")) || "",
      pane: (await $.env.get("HERDR_PANE_ID")) || "",
      distro: (await $.env.get("WSL_DISTRO_NAME")) || "",
    };
    tell($, { hook_event_name: "SessionStart" });
    return next(e);
  });

  // After /clear, /resume or /branch the process goes on with another conversation, and no session starts.
  on("session.load", async ($, e, next) => {
    const before = await $.session.id();
    const result = await next(e);
    if ((await $.session.id()) !== before) {
      title = "";
      tell($, { hook_event_name: "SessionEnd", session_id: before, reason: "resume" });
      tell($, { hook_event_name: "SessionStart" });
    }
    return result;
  });

  on("classic.UserPromptSubmit", ($, e, next) => {
    title = e.session_title || title;
    return next(e);
  });

  // Turns of subagents (agentId) are part of the session's own turn.
  on("turn.start", ($, e, next) => {
    if (e.agentId === undefined) {
      tell($, { hook_event_name: "UserPromptSubmit", prompt: e.text.slice(0, 200) });
    }
    return next(e);
  });

  on("turn.complete", ($, e, next) => {
    if (e.agentId === undefined) {
      letGo(() => true);
      tell($, e.reason === "answer" ? { hook_event_name: "Stop", last_assistant_message: e.answer.slice(0, 1000) }
        : { hook_event_name: e.reason === "aborted" ? "Interrupt" : "StopFailure" });
    }
    return next(e);
  });

  // A limit has moved by a whole percent. This can happen in the middle of a long answer.
  on("session.measure", ($, e, next) => {
    if (e.changed.includes("rateLimits")) {
      tell($, { hook_event_name: "Limits" });
    }
    return next(e);
  });

  on("classic.PermissionRequest", async ($, e, next) => {
    const behavior = place === null ? null : await ask($, e);
    if (behavior === "allow") {
      return { decision: { behavior } };
    }
    if (behavior === "deny") {
      return { decision: { behavior, message: "The user rejected this on the Session Notifier notch." } };
    }
    return next(e); // no decision: Claude's own prompt decides
  });

  // Signs that a prompt was answered in Claude itself, so the notch must let go of it.
  on("session.state", ($, e, next) => {
    isWaiting = e.status === "waiting";
    if (!isWaiting) {
      // Look again a moment later: the next prompt may already be there, and this news may be about the one before.
      const now = [...prompts];
      $.clock.after(300, () => letGo((prompt) => !isWaiting && now.includes(prompt)));
    }
    return next(e);
  });
  on("classic.PostToolUse", ($, e, next) => {
    letGo((prompt) => prompt.about === about(e));
    return next(e);
  });
  on("classic.PostToolUseFailure", ($, e, next) => {
    letGo((prompt) => prompt.about === about(e));
    return next(e);
  });

  // The session closes and does not wait, so here the helper is started as a program of its own.
  on("session.end", async ($, e, next) => {
    try {
      if (place !== null) {
        const { argv, input } = await request($, { hook_event_name: "SessionEnd", session_id: e.sessionId, reason: e.reason });
        await $.process.run(["setsid", "-f", "bash", "-c", 'printf %s "$1" | "${@:2}" > /dev/null 2>&1', "notch", input, ...argv], { cwd: "/", timeoutMs: 2000 });
      }
    } catch {
      // the notch forgets a silent session by itself
    }
    return next(e);
  });
}

/** What a prompt is about, to recognise the same call when it reports back. */
function about(e) {
  return JSON.stringify([e.tool_name, e.tool_input]);
}

/** The helper's command line and what it reads: the same JSON that Claude gives a settings hook, and where the session is. */
async function request($, message) {
  const root = await $.session.root();
  const notch = AFTER_ANSWER.has(message.hook_event_name) ? { ...where, limits: await limitsOf($) } : where;
  const session = { session_id: await $.session.id(), cwd: root, session_title: await titleOf($), notch };
  return {
    argv: [HELPER, "--client", "Claude", "--place", place, "--start", root],
    input: JSON.stringify({ ...session, ...message }),
  };
}

/**
 * The title that Claude shows. It passes it on only from the second prompt, so look for it in the session's own record:
 * the one that Claude made up in a terminal, or better the one that the app or the user gave. Only these lines are read.
 * They are not documented, so without them the last title passed on is used.
 */
async function titleOf($) {
  try {
    const { transcriptPath } = await $.session.info();
    const find = 'for kind in ai custom; do grep -a "^{\\"type\\":\\"$kind-title\\"" "$1" | tail -n 1; done';
    const { stdout } = await $.process.run(["bash", "-c", find, "title", transcriptPath], { cwd: "/", timeoutMs: 3000 });
    const found = JSON.parse(stdout.trim().split("\n").pop());
    return found.customTitle || found.aiTitle || title;
  } catch {
    return title;
  }
}

/** How much of the plan's limits is used, and when they start again. Empty if the plan has none or the server does not say. */
async function limitsOf($) {
  try {
    return (await $.session.usage()).rateLimits;
  } catch {
    return [];
  }
}

/** Sends a message to the notch. Claude never waits for it, and a failure changes nothing. */
function tell($, message) {
  if (place === null) {
    return;
  }
  const made = request($, message);
  queue = Promise.all([made, queue]).then(([{ argv, input }]) => $.process.run(argv, { cwd: "/", stdin: input, timeoutMs: 10000 })).catch(() => {});
}

/** Shows a permission prompt on the notch. Resolves "allow" or "deny" after a click there, and null for anything else. */
async function ask($, e) {
  const prompt = { about: about(e), over: false, helper: null };
  prompts.add(prompt);
  try {
    const { argv, input } = await request($, { hook_event_name: "PermissionRequest", tool_name: e.tool_name, tool_input: e.tool_input });
    await queue;
    if (prompt.over) {
      return null;
    }
    prompt.helper = $.process.spawn({ argv: [...argv, "--wait", "86400"], cwd: "/", input }); // a day: as long as Claude's own prompt
    let said = "";
    for await (const { stream, text } of prompt.helper) {
      said += stream === "stdout" ? text : "";
    }
    const { behavior } = JSON.parse(said).hookSpecificOutput.decision;
    // Only while Claude still waits: an Allow must never follow an answer that was given in Claude itself.
    return isWaiting && !prompt.over && (behavior === "allow" || behavior === "deny") ? behavior : null;
  } catch {
    return null;
  } finally {
    prompts.delete(prompt);
  }
}

/** Takes prompts off the notch by stopping their helpers. */
function letGo(which) {
  for (const prompt of prompts) {
    if (which(prompt)) {
      prompt.over = true;
      void prompt.helper?.return().catch(() => {});
    }
  }
}
