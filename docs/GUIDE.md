# VoxScribe — user guide

Everything the app can do, in one place. Feature-by-feature, with where to find it.

---

## Dictating

**Hold the push-to-talk key, speak, release.** The text is typed into whatever field has
focus. The default key is **Right Ctrl**; rebind it in Settings → SHORTCUTS (chords work —
hold several keys together, the last release commits the binding).

**Three dictation shortcuts, three destinations:**

| Shortcut | Default | What it does |
|---|---|---|
| Raw | Right Ctrl | Types the transcript as it was heard |
| Cleanup | not bound | Types the transcript after a small language model fixes punctuation, capitalisation and filler words |
| Command | not bound | Sends the transcript to Claude Code — see below |

The cleanup shortcut only works once a cleanup endpoint is configured (Settings → CLEANUP).
If the gateway is unreachable, the raw text is typed instead — a dictation never disappears.

**What cleanup changes.** Fillers go, and so does a version you took back: "mardi, non, plutôt
jeudi" becomes "jeudi". Quantities, times and amounts become digits: "vingt cinq pour cent" is
written "25 %". The answer is checked before it is typed. If it holds a number or a "yes" you did
not say, or loses a "not", the raw text is typed instead.

**Cleanup works while you speak.** Each phrase is cleaned with the sentence it may continue, and
the pill shows the clean text as it comes. After release only the last phrase is left to clean, so
a long dictation waits no longer than a short one. A dictation that asks for a list is laid out
once more as a whole at the end.

**Cleanup only when needed** (off by default, Settings → CLEANUP → *Clean up raw dictations when
they need it*): the raw shortcut then calls the model only for a dictation with a filler, a repeated
word, a spoken correction or a number in words. A fixed rule on this PC decides. All the others are
typed as heard, with no wait. With *as you speak*, only the phrase that needs it waits for its
cleanup, until 3 seconds after you said it at most. A phrase that corrects words already typed ("no, Monday instead") stays
as heard, because typed text is never taken back.

**Edit mode.** Select text anywhere, hold the edit shortcut (Settings → SHORTCUTS → EDIT, not
bound by default — needs a cleanup endpoint) and say an instruction — "translate to English",
"make it shorter", "fix the typos" — release, and the selection is replaced by the model's
rewrite. The pill's badge reads `EDIT`. The selection is copied with Ctrl+Insert, not Ctrl+C,
so it never interrupts a terminal that has nothing selected. History shows it with an `EDIT`
badge rather than `CLEAN`, and the dictionary's suggestions never mine its instruction.
The undo shortcut puts the original selection back.

**Command mode.** Hold the command shortcut and speak; on release the transcript (tidied
when a cleanup endpoint is set) is typed into the first visible window whose title contains
the text in Settings → SHORTCUTS → COMMAND WINDOW TITLE CONTAINS (default `Claude`), then
submitted with Return. You do not need to be looking at that window. If no window matches,
nothing is typed anywhere and the pill says so — a prompt meant for Claude must never land
in a spreadsheet. The pill's badge reads `CMD`.

**Orca chord.** Hold the Orca shortcut (Settings → SHORTCUTS → ORCA, not bound until you record
one) and speak. On release, the transcript (tidied when a cleanup endpoint is set) goes to the
**last Orca chat you wrote in**. Orca's workers are never picked. Nothing is typed and no window
comes forward, so a game keeps its focus. If that chat is answering, the message waits until the
answer ends. If you have not written in an Orca chat yet, or Orca refuses the message, nothing is
sent anywhere and the pill says why. It needs the Vox-Scribe Claude Code plugin, whose hook
records the chat you write in, and Orca's `orca` command. The pill's badge reads `ORCA`.

**Toggle mode** (Settings → SHORTCUTS): press once to start, press again to stop, instead
of holding the key down. Once you have spoken, **stop after silence** (3 s by default, 1–10 s or
Off) ends the dictation on its own, as a second press would.

**When the text is typed** (Settings → TYPING), one of three:

- **On release, in the field where you started** (default) — switch windows or click
  elsewhere while you talk; on release the field that had focus when you *pressed* the
  shortcut comes back and the whole dictation is typed there.
- **As you speak, phrase by phrase** — each phrase is typed the moment it is transcribed,
  into whatever has focus right then.
- **On release, wherever you are** — the whole dictation is typed into whatever has focus
  when you let go.

The pill shows the words as they arrive in all three. With cleanup, *as you speak* types each
sentence clean, once the next one has started: until then a pause may still turn out to be in the
middle of a sentence. A list is laid out in full only in the two other modes, because typed text is
never taken back. The command shortcut always types once, on release.

**Spoken punctuation** (off by default, Settings → TYPING): say the mark and it is written.
French and English — *virgule*, *point*, *point d'interrogation*, *point d'exclamation*,
*deux points*, *point-virgule*, *à la ligne* / *nouvelle ligne*; *comma*, *period* /
*full stop*, *question mark*, *exclamation mark*, *colon*, *semicolon*, *new line*. The mark
glues to the word before it, and "à la ligne" starts a new line with no stray space. Handy
for the raw shortcut when no cleanup model is reachable.

**Continue the text before the cursor** (on by default, Settings → TYPING): two dictations in a row
get a space between them, and a common word such as "Le" or "The" loses its capital in
mid-sentence. For this Vox-Scribe reads the last eight characters before the cursor, on this PC
only, and never in a password field. Some apps do not expose their text. There, it adds the space
only if you typed nothing since the last dictation in the same window.

**What a paste does to your clipboard.** Text over 200 characters, or with a line break, is pasted.
Your clipboard comes back after: text, formatted text, a picture or copied files. The dictation
stays out of Windows' clipboard history (Win+V) and cloud sync.

**Windows that run as administrator.** Windows blocks text sent to them by a normal app, without an
error. The pill warns you, and the text is in History.

## The pill

While you dictate, a small pill sits at the bottom of the screen. It never takes focus —
your text still lands where the caret is.

- **Red lamp + `REC · RAW` / `REC · CLEAN` / `REC · CMD`** — recording; the badge says which
  shortcut is running. Live waveform, running timer.
- **Amber `RAW` / `CLEAN` / `CMD` + shimmer** — you released the key; the tail is being
  transcribed.
- **Preview line** — the transcript as it arrives, last 110 characters.
- **`NOTICE`** — something failed (gateway unreachable, transcription error, speech model
  not loaded, microphone that does not open or that Windows privacy settings block); the message lingers a few
  seconds. Details go to the crash log.
- **`Heard nothing`** — you spoke for 1.5 seconds or more and the microphone picked up no
  speech. The message names the microphone; pick another in Settings → SPEECH.
- **Latency readout** — after a clean finish the pill holds for a moment and the timer slot
  shows the wait you just felt, e.g. `1.2s` (from key release to text typed).

A screen reader hears each change: recording, transcribing, done, and the full text of any
notice. When Windows animations are off (Settings → Accessibility → Visual effects), the
pill and the mascots hold still.

## Cancelling a dictation

Changed your mind mid-sentence: press **Escape** while the pill is recording (it shows a
small `ESC` next to the timer as a reminder). The microphone stops, nothing is typed, and
anything incremental mode had already typed is backspaced away. The pill lingers a moment
saying *Cancelled*. Outside a recording Escape is not touched, so it keeps its usual
meaning in whatever app you are in — which also means the app behind still receives the
key during a recording.

## Undoing the last dictation

Wrong window, mangled sentence, accidental press: press the **undo shortcut** (Settings →
SHORTCUTS → UNDO, not bound by default). It deletes the last dictation's text
from wherever it was typed by sending the right number of backspaces — so do it while the
caret is still where the text landed. One dictation deep.

## Main window

A sidebar with **Home**, **History**, **Dictionary** and **Settings**. Home shows the status
line (speech engine, cleanup model, push-to-talk key), this week's words, your pace, time
saved and streak, then the latest dictations with **copy** and **retype** buttons, and the
six shortcuts at the foot.

Closing the window hides it to the tray; the app keeps listening for the shortcut. Only
the tray menu's **Quit** really exits.

### Transcriptions

Every dictation is kept (Settings → GENERAL to turn history off). Search box, per-row
**COPY** and **DELETE**, **DELETE ALL** (asks for a second click), timestamp and processing time. Amber **CORRECTED**
badges show which dictionary rules fired, as `heard → written`.

When the speech gateway fails, the request is sent once more. If that fails too, the phrases
that worked are typed and the audio of the whole dictation is kept on this PC, in
`%LOCALAPPDATA%\VoxScribe\failed` (the newest 20). A line above the list then offers
**RETRY**, which adds the text here without typing it, and **DISCARD** (second click too). **DELETE ALL** removes
this audio too. Nothing is kept when history is off.

**FIX** opens the text of one dictation. Correct it and save: the history changes, and each
corrected word can become a dictionary rule. Tick the ones the recogniser always gets wrong;
none is ticked for you, because a rule rewrites every later use of the word.

**IMPORT AUDIO** transcribes a file (WAV, MP3, M4A, AAC, WMA, FLAC or MP4, up to an hour) into this
list. Nothing is typed or cleaned. The text is kept even when history is off, since you asked for it.

### Dictionary

Fixes the words the speech model reliably gets wrong — names, jargon, glued compounds.
Two kinds of entry:

- **FIX** — "when you hear X, write Y" (`hear → write`)
- **TERM** — a word or phrase to bias the recogniser toward

**ADD** opens the editor with live warnings when a rule would misfire on common words.
Each entry can be toggled **ON/OFF** without deleting it. **OPEN DICTIONARY.TXT** opens
the underlying file directly. You can edit it while the app runs: your lines and comments
stay when the app next changes the dictionary, which is also when it starts to use them.

**Suggestions.** When the cleanup model has made the same one-word fix in three or more
dictations (`kubernets → kubernetes`), it appears at the top of the list with **ADD** and
**DISMISS**. Adding it makes it a FIX rule, so the correction happens without the round trip
— and on the raw shortcut too. Dismissals last until the app restarts.

## Settings

| Section | What's there |
|---|---|
| SHORTCUTS | Raw, cleanup, undo, command, edit and Orca chords, the command window title, toggle mode, mute voice chat while dictating (off), a sound when recording starts and stops (off) and its volume. Escape while binding cancels — on the optional slots it *unbinds*. *Double tap* makes a shortcut wait for two quick presses. Every shortcut works the moment it is recorded. |
| TYPING | When the text is typed (on release in the field where you started, as you speak, or on release wherever you are), spoken punctuation (off), continue the text before the cursor (on), snippets |
| CLEANUP | OpenAI-compatible endpoint, model (`local-light`), API key, TEST CONNECTION; clean up raw dictations when they need it (off); a style per window; the /parle and /say read-aloud toggle |
| SPEECH | Microphone (*System default* follows the *Default device* in Windows sound settings, not the *Default communications device*), local model status and its DOWNLOAD MODEL button, or a remote OpenAI-compatible transcription endpoint + model + API key |
| GENERAL | Keep history, start at login (minimised to tray), the installed version, CHECK FOR UPDATES / INSTALL, and whether to check at start-up (on). A start-up check only offers — on the tray tooltip and as an *Update to …* tray menu entry; INSTALL downloads the installer, verifies it against the SHA-256 in the release notes, installs it silently and restarts Vox-Scribe |
| APPEARANCE | Theme — Paper (default), Orb, Tide, Mono, Fluent or Glass, each with its own dictation pill; accent colour from the theme's curated swatches. Both apply immediately, no restart; light or dark follows Windows |

The remote server settings take effect at next start and the microphone at the next
dictation; the rest is immediate.

**Your endpoint, or Parakeet.** Point SPEECH → REMOTE SERVER at an OpenAI-compatible
endpoint — a LiteLLM gateway in front of a faster machine, for instance — and transcription
happens there. Without one, Parakeet can run on this PC's processor via sherpa-onnx, so nothing
leaves the machine: press SPEECH → MODEL → DOWNLOAD MODEL (about 661 MB, once; Vox-Scribe
restarts to load it), or follow [PARAKEET-WINDOWS.md](PARAKEET-WINDOWS.md) by hand. The app
never downloads it on its own. Cleanup and read-aloud have no local option: they always use
your endpoint.

**When your endpoint is down.** If the Parakeet model is also on this PC, it takes over and the
pill says so. The model is loaded only then, and leaves memory 60 seconds after its last
use. The first phrase therefore waits for the load. Without the model, the audio is kept for
**RETRY**, as above.

**Snippets.** TYPING → SNIPPETS: say a phrase alone and a stored block is typed instead.
Inside a longer sentence the phrase is left as it is. A snippet is never sent to cleanup.

**A style per window.** CLEANUP → STYLE PER WINDOW: give part of a window title and a style
("Outlook" → "formal, full sentences"). The cleanup shortcut then adds that style to its
instruction. The title is only compared on this PC; the style is what goes to your model.

**Double tap.** SHORTCUTS → DOUBLE TAP: a ticked shortcut starts on the second of two quick
presses, so tap, then press and hold. Another key in between cancels it, so Ctrl+C then Ctrl+V does not start it.

**Starting it from outside.** Run the app with one argument while it is already running, from a
Stream Deck key or a script: `--dictate` and `--command` start, and a second call stops;
`--stop` ends and types; `--cancel` throws the dictation away.

```powershell
& "$env:LOCALAPPDATA\Programs\Vox-Scribe\VoxScribe.App.exe" --dictate
```

**Glass.** Only what floats is glass: the sidebar, the settings tabs and the pill. Text sits on plain
cards. On Windows 11 the main window lets the desktop tint through. The pill is clear but not
blurred: Windows can only blur a whole rectangle. All of it turns solid when Windows transparency
is off or a contrast theme is on; an open window follows at the next dictation.

**Muting Discord while you dictate.** SHORTCUTS → *Mute voice chat while dictating* holds F24
down for as long as the microphone records, on every shortcut, and lifts it when recording
ends, so Discord unmutes while the text is transcribed. Discord does the muting; Vox-Scribe
never touches its audio. To set it up:

1. Tick the setting. It applies at once.
2. In Discord, open User Settings → Keybinds, add a keybind and choose **Push to Mute**.
3. With its record field open, start a dictation. Discord captures F24. Stop the dictation.
4. Check that the field shows F24 alone. If it shows your shortcut as well, such as Right Ctrl +
   F24, Discord caught the held key and the keybind will not fire on F24. Record it again: in
   toggle mode, tap the shortcut and let go at once; in hold-to-talk mode, let go of the
   shortcut to stop, which lifts F24 last.

**Hearing when recording starts and stops.** SHORTCUTS → *Play a sound when recording starts
and stops* plays a soft low tone: rising at the start, falling at the end, on every shortcut.
Escape counts as an end. *Sound volume* below it sets the level, from 10 to 100 percent; the
default is 50, and a change applies at the next sound. The microphone opens at once and does
not wait for the tone, so you can speak straight away. The tone is quiet so that speakers do not
reach the transcript, and a higher volume makes that more likely. If text appears that you did
not say, lower the slider or the speakers, or use a headset.

**API keys are encrypted** with Windows DPAPI before they touch `settings.json` (one that Windows
cannot read back stays in the file until you type another); they are
never stored in plain text.

## Reading Claude Code replies aloud

In Claude Code, type **`/parle`** and Vox-Scribe reads the previous reply aloud in French;
**`/say`** does the same in English, translating if needed. The reply is rewritten for the ear
first — no paths, no tables, under 30 seconds spoken — then spoken while the rest renders.
Push-to-talk or Escape stops it; a new `/parle` replaces it. The command itself never reaches
the model, so it costs nothing, and it leaves no trace in the conversation; if Vox-Scribe is not
running, a toast says so. (A terminal without the band's setting below still reads, but shows a
"hook blocked your prompt" note.)

**Install it** once, in Claude Code (Vox-Scribe must be installed and running):

```
/plugin marketplace add Arylmera/vox-scribe
/plugin install voxscribe@vox-scribe
```

Or press INSTALL under **Settings → Claude**. The plugin is a hook, two commands and a band;
it only tells Vox-Scribe which conversation to read and where to send a dictation. It needs
Windows PowerShell, which every Windows machine has.

**The band above the prompt.** Each Claude Code session shows a one-line band while Vox-Scribe
runs, and none while it is closed. **🎯 cibler** arms the session: the COMMAND shortcut, held in
any window, then sends its transcript to that session instead of typing into the window titled
“Claude” — one session at a time, the last armed wins. **🎙 parler** dictates from the band
(**■ envoyer** / **✕ annuler**); **🔊 fr** and **🔊 en** are `/parle` and `/say`. The desktop
app draws the band as is; a terminal needs `"CLAUDE_CODE_ENABLE_FUNCTION_HOOKS": "1"` under
`env` in `~/.claude/settings.json` (COPY THE LINE under **Settings → Claude**), then a restart.

**What your endpoint must serve.** Read-aloud uses the CLEANUP endpoint and key (the SPEECH
ones when cleanup is unset), and two model names on it:

| Model | Endpoint | Used for |
|---|---|---|
| `oral` | `/chat/completions`, streamed | Rewriting the reply for speech. A non-thinking model; if it fails, the reply is read as written |
| `tts` | `/audio/speech`, `response_format: wav` | The voice: `ff_siwis` for `/parle`, `af_heart` for `/say` (Kokoro voice names) |

The model names, voices and prompts are `OralModel`, `TtsModel`, `TtsVoice`, `EnglishVoice`,
`OralPrompt` and `EnglishOralPrompt` in `settings.json`. Turn the whole thing off with the
read-aloud toggle under CLEANUP. A failure shows on the tray icon's tooltip.

## Where things live

`%LOCALAPPDATA%\VoxScribe\` holds `settings.json`, `dictionary.txt`, `transcripts.jsonl`
and the model under `models\parakeet-v3\` (or `parakeet-v2\`). Delete the folder and the app starts fresh.
If another program holds `settings.json` at launch, the app starts with the defaults, leaves the
file alone and reads it as soon as it can: your settings then replace what you changed meanwhile. A
file with a mistake in it is copied to `settings.json.damaged` before the first save. You can also
edit it while the app runs: the app takes your edit in the next time it saves a setting, and keeps
its own value only for a setting changed on both sides. A changed endpoint or model of the speech
engine still needs a restart. A dictionary or a history held at launch looks empty until it can be
read, then comes back by itself, with what you dictated meanwhile. A setting that cannot be saved works until
you close the app; the page or the pill says why, and the next save tries it again.
