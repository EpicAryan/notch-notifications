# Session Notifier

A small notch at the edge of your Windows screen. It shows what your Claude Code and Codex sessions are doing, says which one needs you, and lets you allow or reject a command without looking for the right window.

![Left: a session wants to run a command, with the buttons Reject and Allow. Right: the open list with four sessions.](pictures/overview.png)

When nothing waits for you, it is only this big, with one mark for each session:

![The notch at rest, with four marks](pictures/at-rest.png)

- **See who is calling.** A request shows the name of the session and the full command.
- **Answer from where you are.** A click on Allow or Reject goes straight back to the session. The normal prompt stays open too, and the first answer counts.
- **Light.** About 10 MB of memory, and no CPU while nothing happens.
- **Private.** No network code and no telemetry. Your commands and prompts are never written to a file.

## What you need

- **Windows 10 or 11**, 64-bit. Tried on Windows 11.
- **WSL 2**, with your sessions running inside it and the C: drive at `/mnt/c`, as usual. Sessions that run directly in Windows do not show up.
- **Claude Code**, in the desktop app or in a terminal. Tried with 2.1.354 to 2.1.358. Versions before 2.1.280 cannot load the small mod that the notch needs. The commands `claude` and `python3` have to work in WSL, because the install script uses them.
- **Codex**, if you use it. Please read [the part about Codex](#codex) first.

There is no program to download. The notch is compiled on your own PC, with the C# compiler that comes with Windows.

## Install

In a WSL terminal:

```bash
git clone https://github.com/EpicAryan/notch-notifications.git
cd notch-notifications
scripts/build.sh
```

This compiles the notch, tests it, puts it into `%LOCALAPPDATA%\SessionNotifier` and starts it. At first you only see its icon beside the clock, perhaps behind the `^` arrow. The notch itself appears with your first session.

Then connect your sessions:

```bash
scripts/install-hooks.sh
```

The script shows what it is going to change, and changes nothing before you type `yes`. From then on, every new session shows up on the notch. Sessions that are already open follow when you restart them.

To see the notch without a real session:

```bash
scripts/fake-event.sh demo     # four pretend sessions, and one of them waits for your click
scripts/fake-event.sh clear    # takes them away again
```

## Use it

| Mark | The session |
|---|---|
| Orange dot | needs you: for a permission, a question or a plan |
| White tick | has finished |
| Blue ring | is working |
| Grey dot | is idle |

- **Allow and Reject** answer the request. Allow works only once the end of the command has been on the screen, so scroll through a long one first.
- **Later** folds the request away. It keeps waiting, on the notch and in the session.
- **Open session** takes you to the session in the desktop app. For a session in a terminal, it brings Windows Terminal to the front. If the terminal runs inside herdr, it also switches to the right pane.
- **Questions and plans** are only shown here. You answer them in the session itself.
- **Rest the pointer on the notch** to see all sessions. A click on the top line keeps the list open.
- **Drag the notch** to any edge of any screen. It remembers its place.
- **See your limits.** Right-click the tray icon and choose **Show limits**. The open list then shows how much of your 5-hour and weekly limits is used, and from 90% on the small notch shows it too. The numbers come from your sessions: when one finishes an answer, and each time a limit moves by one percent. So there are none right after you switch it on. A plan or a server that does not report them shows no bars.
- **Click the tray icon** to hide the notch or to show it again. A new request or a new session brings it back by itself. A right click opens a menu with **Start with Windows**, **Show limits** and **Quit**.

## Codex

```bash
scripts/install-hooks.sh codex
```

The next time you start Codex, it asks you to review the new hooks.

- **Not tried with a real account yet**, only with Codex 0.171.0 and a pretend model. If you use it, please open an issue and say how it went.
- **Codex waits differently.** While a request is on the notch, Codex does not show its own prompt. That comes after a minute, or at once if you click **Later**.

## Is it safe?

This tool can approve commands, so it is careful:

- **Nothing is allowed without your click.** No answer, an error, or a notch that is not running all mean "no decision". Then the normal prompt decides, as if the notch were not there.
- **You see the whole command** before Allow works, and hidden characters in it are made visible.
- **No clicks by accident.** Allow and Reject do nothing for the first 0.6 seconds, so a click that was meant for something else cannot hit them. The notch never takes the keyboard, so typing cannot press them either.
- **Only your own programs can reach it**: those that run on this PC, under your Windows account.
- **The notch never reads sign-in files or settings.** Only the install script does: it changes one line in `~/.claude/settings.json`. That file can hold a token, so the script shows only this line, and it keeps a backup.

## How far it is tested

This is new, and so far it has run on one PC: Windows 11, two monitors at 100% scaling, with sessions in the desktop app and in terminals inside herdr, a tool that keeps many terminals in one window.

Not tried yet: Windows 10, other scalings (only checked as pictures), Windows Terminal without herdr, and Codex with a real account.

## Update

```bash
git pull
scripts/build.sh            # replaces the running notch
scripts/install-hooks.sh    # asks only if there is something to change
```

If you connected Codex, also run `scripts/install-hooks.sh codex`.

## Remove

1. Run `scripts/uninstall-hooks.sh`. If you connected Codex, also run `scripts/uninstall-hooks.sh codex`.
2. Right-click the tray icon. Take the tick off **Start with Windows**, then click **Quit**.
3. Delete the folder `%LOCALAPPDATA%\SessionNotifier`.

## If something does not work

| What you see | What to do |
|---|---|
| The icon is there, but no notch | No session has reported yet, or the notch is hidden. Start a new session, or click the icon |
| A session does not show up | It has to run in WSL, and it has to start after `install-hooks.sh` |
| `build.sh` stops, or a test fails | Nothing was installed. Run it again. With "Access is denied", a security program may have blocked it |
| "No settings file was found" | Run `[ -e ~/.claude/settings.json ] \|\| echo '{}' > ~/.claude/settings.json`, then the script again |
| No notch after you sign in to Windows | Windows can take up to two minutes to start it |
| The notch went quiet after an update of Claude Code | The interface that it uses may have changed. Your sessions and their normal prompts go on as before |
| Nothing arrives on a company PC | Your organization may have switched off [mods](https://code.claude.com/docs/en/plugins/mods/create), and the notch needs one |

## How it works

```
a session in WSL   ->   notifier-hook.exe   ->   notifier.exe
with a small mod        runs for a moment        the notch
```

An answer goes back the same way. The two programs talk over a named pipe on your PC.

| Folder | What is in it |
|---|---|
| `src/app` | the notch: its window, its look and its behaviour |
| `src/hook` | the helper between a session and the notch |
| `src/shared` | the format of their messages |
| `src/claude`, `src/codex` | what runs inside the sessions |
| `src/tests` | the tests |
| `scripts` | build, install, remove, and pretend events |

If you want to change the code: the compiler that comes with Windows knows only C# 5, so there is no `$"..."` and no `?.`.

```bash
scripts/build.sh --test             # compile and test, install nothing
scripts/test-mods.sh                # the mod for Claude Code
src/tests/install-hooks.sh          # the install scripts, in pretend folders
src/tests/install-codex-hooks.sh
src/tests/codex-hook.sh             # the script that Codex runs
build/tests.exe --window            # the real window: draws on your main screen for about 20 seconds
```

## License

[MIT](LICENSE). This is an independent project, without any connection to the makers of Claude Code or Codex.
