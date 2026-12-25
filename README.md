<div align="center">

<a href="#readme">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/banner-dark.svg">
    <img src="docs/assets/banner-light.svg" alt="VoxScribe — hold a key, speak, release. Clean text lands wherever you type." width="100%">
  </picture>
</a>

<br>

[![Latest release](https://img.shields.io/github/v/release/Arylmera/vox-scribe?style=flat-square&color=6A3D9A&label=release)](https://github.com/Arylmera/vox-scribe/releases/latest)
![Windows x64](https://img.shields.io/badge/Windows-x64-1E1A15?style=flat-square&logo=windows11&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-6A3D9A?style=flat-square&logo=dotnet&logoColor=white)
![Avalonia](https://img.shields.io/badge/UI-Avalonia-1E1A15?style=flat-square)
![Speech: local or remote](https://img.shields.io/badge/speech-local%20or%20remote-4D6A35?style=flat-square)
[![MIT licence](https://img.shields.io/badge/licence-MIT-6B6153?style=flat-square)](LICENSE)

**Push-to-talk dictation for Windows.** Hold a key, talk, let go —<br>
and the sentence is typed into whatever had focus. Any app, any text field.

<br>

<a href="https://github.com/Arylmera/vox-scribe/releases/latest"><img src="https://img.shields.io/badge/Download_for_Windows-6A3D9A?style=for-the-badge&logo=windows11&logoColor=white" alt="Download for Windows" height="44"></a>

<sub><a href="#-install">Install</a> · <a href="#-how-to-use-it">How to use it</a> · <a href="#-themes">Themes</a> · <a href="#-talk-to-claude-code">Claude Code</a> · <a href="docs/GUIDE.md">User guide</a> · <a href="#-build-from-source">Build</a></sub>

</div>

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/demo-dark.svg">
  <img src="docs/assets/demo-light.svg" alt="Hold Right Ctrl, speak, release: the sentence is typed into the focused window" width="100%">
</picture>

## ✦ Why VoxScribe

<table>
<tr>
<td width="33%" valign="top">

**⚡ Transcribed while you talk**<br>
<sub>Phrases are transcribed as you speak, so the wait after you let go is the length of the last few words — not of the whole dictation.</sub>

</td>
<td width="33%" valign="top">

**🔒 On-device, if you want it**<br>
<sub>Parakeet can run on your own processor through sherpa-onnx — then nothing leaves the machine. Or use your own server. Nothing is downloaded until you ask.</sub>

</td>
<td width="33%" valign="top">

**✍️ Raw or cleaned — you choose as you speak**<br>
<sub>One shortcut types what was heard. Another sends it through a small language model first: punctuation, capitals, filler words gone.</sub>

</td>
</tr>
<tr>
<td valign="top">

**📖 A dictionary that learns your words**<br>
<sub>Names, jargon, product names: write the fix once (<code>para kit → Parakeet</code>) and it is applied every time — with suggestions from the fixes the cleanup model keeps making.</sub>

</td>
<td valign="top">

**🤖 Talk to Claude Code, from anywhere**<br>
<sub>Arm a session in its band, then dictate from your browser, your IDE, anywhere: the prompt lands in <i>that</i> session and is sent. It reads the reply back to you too. <a href="#-talk-to-claude-code">See it</a>.</sub>

</td>
<td valign="top">

**🎨 Six themes, light and dark**<br>
<sub>Paper, Orb, Tide, Mono, Fluent and Glass — each with its own dictation pill and curated accents. Follows Windows light/dark automatically.</sub>

</td>
</tr>
</table>

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/paper-home-dark.png">
  <img src="docs/assets/screenshots/paper-home-light.png" alt="VoxScribe's home page: status, weekly stats and recent dictations" width="100%">
</picture>

## ⬇ Install

1. Download **`VoxScribe-Setup-<version>.exe`** from the [latest release](https://github.com/Arylmera/vox-scribe/releases/latest) and run it.
2. The installer is **not code-signed yet**, so Windows SmartScreen will warn you the first time. Click **More info → Run anyway**.
3. Pick how speech is transcribed, in **Settings → Speech**:
   - **Local** — press **DOWNLOAD MODEL** to fetch Parakeet v3 (about 661 MB, once). Works offline from then on.
   - **Remote** — point it at any OpenAI-compatible transcription endpoint you run or rent (a LiteLLM gateway, for instance).
4. Optional: set a **cleanup endpoint** in **Settings → Cleanup** to unlock the cleaned-up shortcut. No model ships with the app; it uses yours.

VoxScribe lives in the tray. Closing the window hides it; **Quit** in the tray menu really exits.
**Updates** are checked at start-up and offered, never forced: **Settings → General → Install**
downloads the new installer, verifies its SHA-256 and restarts the app on the new version.
It can start at login, minimised (**Settings → General**).

## ⌨ How to use it

**Hold the push-to-talk key, speak, release.** The default key is <kbd>Right Ctrl</kbd> — chosen
because Right Alt is AltGr on many keyboard layouts. Every shortcut can be re-recorded in
**Settings → Shortcuts**, chords included, and works the moment it is recorded.

| Shortcut | Default | What happens |
|---|---|---|
| **Raw** | <kbd>Right Ctrl</kbd> | Types the transcript as it was heard |
| **Cleanup** | *not bound* | Fixes punctuation, capitals and filler words through your model, then types it |
| **Command** | *not bound* | Sends the transcript to the [armed Claude Code session](#-talk-to-claude-code) — or types it into the Claude window and presses <kbd>Enter</kbd> — even if it isn't focused |
| **Edit** | *not bound* | Select text anywhere, hold, say an instruction ("translate to English", "shorter", "fix the typos"), release — the selection is replaced by the model's rewrite (needs a cleanup endpoint) |
| **Undo** | *not bound* | Erases the last dictation from wherever it was typed |
| **Cancel** | <kbd>Esc</kbd> | While recording: stop, type nothing |

> [!TIP]
> If the cleanup endpoint is unreachable, the raw text is typed instead. A dictation never disappears.

**The pill.** While you dictate, a small pill sits at the bottom of the screen without ever
taking focus. A **red dot** means it is listening — red means recording, and nothing else in
the app is ever that colour. Its badge says which shortcut is running (`RAW`, `CLEAN` or `CMD`),
the live preview shows the words as they arrive, and after a clean finish it briefly shows
the delay you just felt.

<details>
<summary><b>More: toggle mode, focus anchoring, spoken punctuation, incremental typing</b></summary>
<br>

- **Toggle mode** — press once to start, again to stop, instead of holding the key. Once you have spoken, 3 s of silence stops it on its own (Settings → Shortcuts, 1–10 s or off).
- **Focus anchoring** *(on)* — the text goes to the field that had focus when you *pressed* the key, even if you clicked elsewhere while talking.
- **Spoken punctuation** — say *comma*, *period*, *question mark*, *new line* — or *virgule*, *point*, *à la ligne* in French — and the mark is written.
- **Joined dictations** *(on)* — a second dictation gets the space it needs after the first.
- **Cleanup while you speak** — clean sentences show up as you talk, and only the last phrase is left to wait for.
- **Cleanup only when needed** — let the raw shortcut call your model only for a dictation with an "um", a spoken correction or a number in words.
- **Incremental typing** — each phrase is typed as you speak it, rather than all at the end.

Everything is walked through in the **[user guide](docs/GUIDE.md)**.

</details>

### A quick tour

<table>
<tr>
<td width="33%" align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/paper-history-dark.png">
  <img src="docs/assets/screenshots/paper-history-light.png" alt="History page">
</picture>
<br><b>History</b><br><sub>Every dictation, searchable, with the corrections that fired.</sub>
</td>
<td width="33%" align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/paper-dictionary-dark.png">
  <img src="docs/assets/screenshots/paper-dictionary-light.png" alt="Dictionary page">
</picture>
<br><b>Dictionary</b><br><sub>Fixes for the words a speech model reliably gets wrong.</sub>
</td>
<td width="33%" align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/paper-settings-dark.png">
  <img src="docs/assets/screenshots/paper-settings-light.png" alt="Settings, Appearance tab">
</picture>
<br><b>Settings</b><br><sub>Shortcuts, speech, cleanup — and the look.</sub>
</td>
</tr>
</table>

## 🎨 Themes

Six complete looks, each with a light and a dark palette, its own fonts and its own dictation
pill. Switching is instant — no restart. *These previews follow your GitHub light/dark setting.*

<table>
<tr>
<td width="50%" align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/orb-home-dark.png">
  <img src="docs/assets/screenshots/orb-home-light.png" alt="Orb theme">
</picture>
<br><b>Orb</b> · <sub>luminous</sub>
</td>
<td width="50%" align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/mono-home-dark.png">
  <img src="docs/assets/screenshots/mono-home-light.png" alt="Mono theme">
</picture>
<br><b>Mono</b> · <sub>terminal brutalist</sub>
</td>
</tr>
<tr>
<td align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/tide-home-dark.png">
  <img src="docs/assets/screenshots/tide-home-light.png" alt="Tide theme">
</picture>
<br><b>Tide</b> · <sub>soft and airy</sub>
</td>
<td align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/fluent-home-dark.png">
  <img src="docs/assets/screenshots/fluent-home-light.png" alt="Fluent theme">
</picture>
<br><b>Fluent</b> · <sub>native Windows 11</sub>
</td>
</tr>
<tr>
<td align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/glass-home-dark.png">
  <img src="docs/assets/screenshots/glass-home-light.png" alt="Glass theme">
</picture>
<br><b>Glass</b> · <sub>clear and lit</sub>
</td>
</tr>
</table>

<sub>…and <b>Paper</b>, the warm editorial default shown above. Every text colour in every theme, mode and accent is checked for WCAG AA contrast by the test suite.</sub>

## 🤖 Talk to Claude Code

<picture>
  <img src="docs/assets/claude-band.svg" alt="The Vox-Scribe band above Claude Code's prompt: the session is armed, a dictation made from another window is recorded, transcribed and sent into it" width="100%">
</picture>

VoxScribe draws a **band above Claude Code's prompt**. Arm a session once, then keep working
wherever you like — reading docs in the browser, testing the app, in another editor. Hold the
**command** shortcut, say what you want, let go: the prompt lands in *that* session and is
sent, without stealing focus from the window you are in. When Claude answers, one click reads
the reply back to you. Hands off the keyboard, eyes off the terminal.

<table>
<tr>
<td width="50%" valign="top">

**🎯 Aim once, dictate from anywhere**<br>
<sub>The armed session is the target of the command shortcut, from any window. One session is armed at a time; the last one armed wins. No session armed? The shortcut types into the window titled “Claude”, as before.</sub>

</td>
<td width="50%" valign="top">

**🎙 Or just click and talk**<br>
<sub><b>parler</b> starts a dictation from the band itself; <b>■ envoyer</b> sends it, <b>✕ annuler</b> drops it. A live waveform and timer show it is listening.</sub>

</td>
</tr>
<tr>
<td valign="top">

**🔊 Hear the answer**<br>
<sub><b>🔊 fr</b> and <b>🔊 en</b> — or <code>/parle</code> and <code>/say</code> — read the last reply aloud, rewritten for the ear first: no paths, no tables, under 30 seconds. Push-to-talk or <kbd>Esc</kbd> stops it.</sub>

</td>
<td valign="top">

**🛡 Never in the way**<br>
<sub>Close VoxScribe and the band disappears from every session; start it and it comes back. If anything fails, only VoxScribe fails — your prompt and Claude Code are never touched, and a prompt is never sent twice or to the wrong place.</sub>

</td>
</tr>
</table>

### Set it up

1. **Install the plugin** — **Settings → Claude → INSTALL** in VoxScribe. Or, from Claude Code:
   ```text
   /plugin marketplace add Arylmera/vox-scribe
   /plugin install voxscribe@vox-scribe
   ```
   Then restart your Claude Code sessions (or run `/reload-plugins`).
2. **Bind the command shortcut** — **Settings → Shortcuts → COMMAND**, and record any chord.
3. **In a terminal only**, the band needs one line in `~/.claude/settings.json`, then a restart —
   **Settings → Claude → COPY THE LINE** puts it on your clipboard:
   ```json
   "env": { "CLAUDE_CODE_ENABLE_FUNCTION_HOOKS": "1" }
   ```
   The Claude desktop app draws the band without it. VoxScribe never edits that file for you.
4. **For read-aloud**, your cleanup endpoint also serves the voice — see
   [what the endpoint must serve](docs/GUIDE.md#reading-claude-code-replies-aloud).

### Use it

| In the band | What it does |
|---|---|
| `◎ Vox · prêt` | VoxScribe is running; this session is not the target |
| **🎯 cibler** / **🎯 désarmer** | Arm this session as the command shortcut's target / let it go |
| `◉ Vox · cible` | This session is armed: the command shortcut, from any window, lands here |
| **🎙 parler** | Arm this session and start dictating — **■ envoyer** sends, **✕ annuler** drops |
| `● 0:04 ▃▅▆▄` | Listening, with a live waveform — red means recording, nothing else |
| `⠂ Vox · transcription…` | Transcribing; the prompt is sent the moment it is ready |
| **🔊 fr** / **🔊 en** | Read Claude's last reply aloud, in French / English |
| *no band* | VoxScribe is not running |

> [!NOTE]
> The band uses Claude Code's plugin-module API, which is still experimental. If a Claude Code
> update breaks it, the band goes away and everything else — `/parle`, `/say`, the command
> shortcut by window title — keeps working.

## 🔐 Privacy

- **Local speech** with Parakeet: the audio never leaves your PC.
- **Your endpoints, your choice** — cleanup and remote transcription only ever call the URLs you configure.
- **API keys are encrypted** with Windows DPAPI before they are written to disk.
- **Everything lives in `%LOCALAPPDATA%\VoxScribe`** — settings, history, dictionary, model. Turn history off in Settings, or delete the folder to start fresh.

## 🛠 Build from source

Requires the .NET 10 SDK, and [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer.

```powershell
cd windows
dotnet test VoxScribe.CrossPlatform.slnf     # the whole suite, UI included, headless
.\build-installer.ps1                         # → installer/Output/VoxScribe-Setup-<version>.exe
```

The version comes from `windows/Directory.Version.props`. [`windows/README.md`](windows/README.md)
covers the architecture, the speech model and what is and isn't verified;
[`docs/PARAKEET-WINDOWS.md`](docs/PARAKEET-WINDOWS.md) installs the model by hand.

<details>
<summary><b>Regenerating the README images</b></summary>
<br>

The screenshots are rendered from the real UI, headlessly, over seeded demo data — never your
own history:

```powershell
cd windows/tools/Screenshots
dotnet run -c Release          # → docs/assets/screenshots/*.png
pip install fonttools uharfbuzz
python ../../../docs/assets/build-svgs.py   # → banner and demo SVGs
```

</details>

<details>
<summary><b>There was a macOS build</b></summary>
<br>

A Swift/SwiftUI version ran on macOS and shared the dictionary contract with this one. It was
removed on 2026-08-28 to leave a single app in the tree while the Windows side is the one
being worked on. Nothing is lost — `git log -- Sources/` has all of it.
[`shared/dictionary-test-vectors.json`](shared/dictionary-test-vectors.json) is still the
specification for correction behaviour.

</details>

## 🤝 Contributing

Read [`AGENTS.md`](AGENTS.md) first. It is a list of things that look wrong and aren't, and
things that look fine and will bite you — pinned package versions, why the platform layer is
loaded by reflection, why the keyboard hook must never swallow keys. The correction
dictionary's behaviour is specified by its test vectors, not by the code: change the vectors
first, then make them pass.

## 📄 Licence

[MIT](LICENSE) — use it, change it, share it. The bundled fonts keep their own SIL Open Font
Licences, next to each font under `windows/src/VoxScribe.App/Assets/Fonts/`.

<br>

<div align="center">
<sub>Made for people who think faster than they type.</sub>
</div>
