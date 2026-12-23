# Reliability and performance Implementation Plan

**Goal:** Fix the history freeze, lost dictations, failing contrast and the capture race.

**Spec:** docs/superpowers/specs/2026-12-23-reliability-performance-design.md

**Execution:** native, in one session; each test goes red before its fix.

## Global Constraints

- Views hold no literal values: add a token.
- `Platform.Windows` stays logic-free. Warnings are errors; build with `--no-incremental`.

## Review Focus

- A failed segment in the middle: the others are typed, the audio is kept whole.
- A retry that fails again keeps the file.
- A corrupt file in `failed` does not block the others.
- A dictation finishing while History enumerates the records does not throw.
- A cancelled dictation leaves no audio.

## Tasks

- [ ] **1. History.** `TranscriptStore.Records` returns an immutable snapshot.
  `TranscriptionsView` uses a virtualising `ItemsControl`; DELETE ALL arms, then deletes.
- [ ] **2. Retry.** `TranscriptionFailedException` (Abstractions). `RemoteTranscriber` retries
  once, reports, then throws it.
- [ ] **3. Keep the audio.** `DictationEngine.Failed` raises `FailedDictation(At, Samples)`.
  `FailedDictations(directory, transcriber, dictionary, spokenPunctuation)`: `Count`, `Add`,
  `RetryAsync`, `Clear`, `Changed`. Wired in `Composition`; banner in `TranscriptionsView`.
- [ ] **4. Contrast.** Test walks the rendered views in all themes and modes; dimmed text
  moves to `InkSecondary`.
- [ ] **5. Capture.** Build the converter before `StartRecording`.
- [ ] **6. Packages, docs, full suite, benchmark, review.**
