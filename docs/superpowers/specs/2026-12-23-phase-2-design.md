# Phase 2: fallback, dictionary, accessibility, new inputs, Glass

Approved by the owner on 2026-12-23: every idea below, with one condition on A5: the local
model must not stay in memory.

## Why

3,218 dictations since August, 61 logged transcription failures, all from the gateway. The
dictionary has 4 rules and corrects under 2 % of dictations. The audit found accessibility gaps.

## Decisions

| Code | Behaviour |
|---|---|
| A5 | When the gateway fails, Parakeet transcribes the same audio on this PC. It loads on the first failure and unloads 60 s after its last use. For 60 s after a failure the gateway is not asked, so a dead gateway costs its timeout once. No model on disk: exactly today's behaviour (audio kept, RETRY). |
| A12 | The exact-zero check stays. New: a recording of 1.5 s or more that never passes the speech floor ends with a notice, because today it ends with nothing at all. |
| A11 | A history row gets FIX: edit the text, and each replaced word or short phrase becomes a dictionary rule after a confirmation. |
| A7 | Snippets: a phrase that is the whole dictation types a stored block. Whole-utterance match only, so a snippet name inside a sentence is never expanded. Not in edit mode. |
| A1 | The pill's state changes and notices are announced through a UI Automation live region. |
| A2 | Windows "Animation effects" off: no decorative motion in pills or mascots. The level meter stays, because it is information. |
| A4 | Each row's buttons carry a name that includes the row's time. |
| A8 | Rules "window title contains X: tone Y" add a line to the cleanup prompt. Only the title is read, locally; it is never sent. Applies to cleaned dictations only. |
| A10 | History gets IMPORT AUDIO: a file is decoded on this PC, then goes through the usual transcriber and lands in history. Nothing is typed. |
| A13 | A shortcut can be set to "double tap". Off by default. |
| A14 | `VoxScribe.App.exe --dictate`, `--command`, `--stop`, `--cancel` drive the running copy. Command-line arguments, not a `voxscribe://` scheme: a web page could open a scheme and start the microphone. |
| Glass | A sixth theme with its own pill: translucent tint, bright rim, inner highlight, shadow. Opaque when Windows transparency is off or high contrast is on. AA contrast must hold over black and over white. |

## Not in scope

Reading the screen for context, streaming models, sherpa 2, Avalonia 12.

## By hand only

Double tap on a real keyboard, Glass over a real desktop, a real screen reader, and Parakeet
with its model (not installed on this PC).
