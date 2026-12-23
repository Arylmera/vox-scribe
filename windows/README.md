# VoxScribe for Windows

The Windows port of VoxScribe — push-to-talk dictation, on-device.

> **Status: shipped and in daily use** (version in `Directory.Version.props`). Push-to-talk with a recordable chord,
> streaming transcription while you speak, a dictation pill, tray, start-at-login, an
> installer, and six selectable themes (Paper, Orb, Tide, Mono, Fluent, Glass) that follow Windows
> light/dark mode. Local Parakeet and a remote OpenAI-compatible STT
> gateway are both wired and both used. Prefer a companion? Settings → Appearance → Dictation indicator swaps the pill for a desktop mascot you can drag anywhere (right-click for its menu, double-click to open the app).
> What is still unverified is listed under [Honesty](#honesty).

---

## Why this is a rewrite, not a port

There was a macOS build in Swift, deleted on 2026-08-28 and recoverable from git history.
Almost none of it could have been carried across — every layer was Apple-specific:

| Layer | macOS | Windows |
|---|---|---|
| UI | SwiftUI | Avalonia |
| Audio capture | `AVAudioEngine` | WASAPI via NAudio |
| **Default speech engine** | `SpeechAnalyzer` (ships with macOS 26) | **nothing equivalent exists** |
| Parakeet | FluidAudio → CoreML | sherpa-onnx → ONNX Runtime |
| Hotkey | `CGEventTap` | `SetWindowsHookEx(WH_KEYBOARD_LL)` |
| Text injection | Accessibility API | `SendInput` |

The consequence that shapes everything: **Windows has no counterpart to Apple's
`SpeechAnalyzer`.** On macOS, Parakeet is the optional upgrade. On Windows it is the only
engine, and the app cannot transcribe until the model is downloaded —
see [`docs/PARAKEET-WINDOWS.md`](../docs/PARAKEET-WINDOWS.md).

What *is* genuinely shared is the dictionary's behaviour, and it is shared as a contract
rather than as code: [`shared/dictionary-test-vectors.json`](../shared/dictionary-test-vectors.json).
Both implementations run those vectors in CI. Changing correction semantics starts there.

---

## Decisions, and why

**Avalonia, not WPF or WinUI 3.** WPF cannot be run or UI-tested on macOS, so every mistake
would cost a full CI round-trip. Avalonia's headless test platform runs on macOS in ~100 ms,
including simulated keyboard input and real pixel capture. Win32 interop is unaffected —
hooks, `SendInput` and WASAPI are P/Invoke, not UI-framework code. WinUI 3 was rejected
outright: Microsoft's own docs contradict each other on whether unpackaged single-file
publishing works, with open bugs reporting an exe that won't launch.

**.NET 10, not .NET 8.** .NET 8 reaches end-of-life on **2026-11-10**.

**Right Ctrl is the default hotkey, not Right Alt.** Right Alt is AltGr on German, Polish,
UK, Nordic and most Latin-American layouts — it is how those users type `@`, `€`, `\`, `|`.
Binding push-to-talk there would break basic typing for a large fraction of users. Right
Ctrl produces no character on any layout.

**The hotkey is observed, never swallowed.** The macOS build consumes Right Option because
on macOS that key types characters. On Windows, suppression buys nothing and risks a much
worse failure: if the key-down is swallowed but the key-up escapes — a hook that timed out
mid-gesture, or focus crossing into an elevated window — the target app believes Ctrl is
held down forever.

**Transcription runs while you speak, not after you stop.** The old flow buffered the whole
utterance and only started the engine on key release, so the wait grew with the length of the
dictation. `StreamingSegmenter` now closes a segment at every pause and sends it immediately,
in order, one inference at a time; on release only the tail is left. Cuts land in pauses and
only in pauses — the length cap is a backstop for someone who never breathes. The silence
threshold calibrates to the loudest moment of the utterance, because a fixed one is wrong on
every microphone but the one it was tuned on.

**Streaming is a segmentation change, not a model change.** A true word-by-word engine means
sherpa-onnx's `OnlineRecognizer` and a second, less accurate streaming model, and partial
hypotheses that *revise* — which cannot be typed into a foreign app without backspacing over
text the user may have moved the caret away from. Pausing at pauses gets the latency without
any of that, and works identically on the local and the remote engine.

**Incremental typing is off by default.** The HUD previews each phrase as it lands either
way; the setting only chooses whether the text also goes into the focused app as you speak.
Typing follows the caret, so moving it mid-sentence sends the rest of the dictation
somewhere else — worth having, not worth defaulting to.

**CPU-only inference.** sherpa-onnx ships no GPU package; DirectML is five versions behind
and forbids the variable tensor shapes this model requires; CUDA would force every user to
install a toolkit. On CPU with int8 weights, transcription runs ~40× faster than real time.

**Three pinned versions that would break at "latest":**

| Package | Pinned | Why |
|---|---|---|
| `NAudio` | **2.3.0** | 3.x targets .NET 9+ and will not restore |
| `Avalonia.Headless.XUnit` | **11.3.24** | 12.x requires xUnit **v3**, a different package line |
| `org.k2fsa.sherpa.onnx` | 1.13.8 | Bundles ONNX Runtime; never also reference `Microsoft.ML.OnnxRuntime` |

---

## Layout

```
windows/
├─ Directory.Build.props          strict analysis, applied to every project
├─ Directory.Packages.props       central version pinning
├─ global.json                    SDK pin
├─ src/
│  ├─ VoxScribe.Dictionary/          corrections + biasing          net10.0
│  ├─ VoxScribe.Abstractions/        the four platform interfaces   net10.0
│  ├─ VoxScribe.Core/                engine, segmenter, storage     net10.0
│  ├─ VoxScribe.Speech/              Parakeet via sherpa-onnx       net10.0
│  ├─ VoxScribe.Testing/             fakes for the interfaces       net10.0
│  ├─ VoxScribe.App/                 Avalonia UI                    net10.0
│  └─ VoxScribe.Platform.Windows/    the ONLY Win32 code            net10.0-windows
└─ tests/
   ├─ VoxScribe.Dictionary.Tests/    the shared vectors
   ├─ VoxScribe.Core.Tests/          engine, chunking, storage
   └─ VoxScribe.App.Tests/           headless Avalonia UI
```

**Only one project targets `-windows`.** Everything else is platform-neutral, so `CA1416`
turns an accidental Win32 call into a build error — and, more usefully, the whole app
builds, runs and tests on macOS.

`VoxScribe.App` loads the platform layer **by reflection** rather than referencing it. A direct
reference would drag the UI onto `net10.0-windows` and destroy the local loop. The published
self-test verifies that reflection works from inside the single-file bundle, because that is
where the arrangement would otherwise fail — silently, at the moment the user first pressed
the key.

Keeping the platform layer logic-free is deliberate: anything that lives there is code CI
cannot exercise. Retries, debouncing, device-change handling all belong in the neutral
projects, behind an interface.

---

## Building

**On Windows** — everything, including the platform layer:

```bash
cd windows
dotnet build VoxScribe.sln --no-incremental -warnaserror
dotnet test  VoxScribe.sln
```

**On macOS or Linux** — use the solution filter. `VoxScribe.Platform.Windows` targets
`net10.0-windows` and cannot compile off Windows; the filter omits it and everything else
builds and tests normally, including the full UI suite:

```bash
cd windows
dotnet test VoxScribe.CrossPlatform.slnf -c Release      # about a second
```

`--no-incremental` is not optional in CI. Roslyn does not re-emit analyzer warnings on an
incremental build, so `-warnaserror` would pass on cached results and prove nothing.

---

## <a id="honesty"></a>Honesty about what is verified

**Verified, every push:** the whole suite — dictionary (the shared vectors), core (dictation
state machine, streaming segmentation, audio chunking, the shortcuts, the cleanup guard, all
three storage formats), headless Avalonia UI and composition. The count is whatever
`dotnet test` prints; it is not repeated here because it drifted every time it was. CI then
publishes a self-contained ~117 MB executable, **runs it**, and the binary reports back that
the dictionary works, the source-generated JSON round-trips, the Windows platform layer
loads out of the bundle, and **a real keyboard hook sees an injected key** — two hooks at
once, so the singleton bug below can never ship green again. The whole suite also runs on
macOS in about a second, which is why bugs like a `Render` method mutating a property get
caught while writing them rather than three CI round-trips later.

**Regex divergences**, measured across 30 cases when a second implementation still existed —
9 differed. The two that affect this code are both handled: culture-sensitive
case-insensitive matching (fixed by `CultureInvariant`) and NFC/NFD mismatch (fixed by
normalizing). Two that are *not* fixable are simply avoided: ICU folds `ß` to `ss` and .NET
does not, and .NET's `.` splits surrogate pairs.

**The unit tests have a known blind spot.** They drive the engine through `FakeHotkeySource`
and never install a real hook, which is exactly how two real bugs shipped green:
`PushToTalkHook` holding per-instance state in a static, so a second hook silently never
received a key; and two chords overlapping, so the shorter one ate every dictation meant for
the longer. The self-test now covers the first with real hooks and an injected key; the
chord logic is a pure function on the hook thread. Anything touching `KeyboardHook` still
deserves a hand test with a real keyboard.

**The cleanup pass has never reached a live gateway.** Its guard is covered; its network path
is one `catch`, and the latency it adds between the key release and the text appearing is
unmeasured.

**Cannot be verified anywhere but a real machine:**

- Text injection into a foreground app. Runners have an interactive desktop but cannot take
  the foreground.
- A real microphone: device format negotiation, the OS microphone-privacy block, unplugging
  mid-capture.
- Parakeet transcribing real speech, and whether the ~2 GB working set is tolerable.
- Whether the silence threshold reads a real pause as a pause on a real microphone. The
  segmentation logic is tested against synthesised speech and silence; the calibration
  constants in `StreamingSegmenter` are the knob to turn if it cuts too eagerly or not at
  all.

Everything those depend on is behind an interface and exercised with fakes, so the logic
around them is tested. The bindings themselves are not.
