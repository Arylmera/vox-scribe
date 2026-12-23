# Reliability and performance (lot 1)

Date: 2026-12-23 · Status: approved in conversation

Fixes for what an audit of 2.1.15 measured. Later lots: engine refactor, the Glass theme,
Avalonia 12.

## Goals

1. **History opens at once.** The view built one row per record: about 4 s to open, 4 s per
   search keystroke and 392 MB with 3 202 records. Only visible rows are built now.
2. **A gateway failure loses no speech.** One automatic retry, then the audio is kept until
   the user retries or deletes it.
3. **DELETE ALL needs two clicks.**
4. **Every text the list views draw meets WCAG AA**, and a test proves it on the real controls.
5. **No null reference on the first audio buffer.**
6. Patch-level package updates.

Non-goals: no new setting, no local fallback model, no change to what a successful dictation
does.

## Approaches

- *History*: paging (smaller, but search results span pages) or a virtualising list. Chosen:
  Avalonia's own `VirtualizingStackPanel`; it keeps one scrolling list.
- *Failed audio*: memory only (lost on restart) or a WAV per failure on disk. Chosen: disk,
  because a gateway outage often ends after the app was closed.

## Behaviour of a failed dictation

- Retried once after 400 ms on no connection, 408, 429 or 5xx. Never on another 4xx (it would
  fail again) nor on a timeout (30 s have already passed).
- If a segment still fails, the phrases that did succeed are typed as before, and the
  *whole* utterance is saved in `%LOCALAPPDATA%\VoxScribe\failed`, so a retry gives the full text.
- History shows "N DICTATIONS NOT TRANSCRIBED" with RETRY and DISCARD. A retry applies the
  dictionary and spoken punctuation, not the cleanup, adds the text to History, and types nothing.
- Nothing is saved when history is off or the dictation was cancelled. The newest 20 are kept.
- DELETE ALL deletes this audio too.

## Idle CPU: no change here

1-2 % of a core at rest is Avalonia's own `DwmRenderTimerLoop` thread. The UI thread, where
the 33 ms indicator tick runs, measured 0.00. Measure again in the Avalonia 12 lot.
