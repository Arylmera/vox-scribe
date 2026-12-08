# The Orca chord: tell Vox-Scribe which Orca chat you last wrote in.
#
# UserPromptSubmit hook. Inside an Orca chat ORCA_AGENT_SESSION_ID holds that chat's Orca
# session id; this appends one line to %LOCALAPPDATA%\VoxScribe\orca\prompts.jsonl with that id,
# the time and the start of the prompt. It decides nothing: which line wins, and which prompts
# Orca itself wrote (a worker's dispatch, orchestration mail), is OrcaChat.cs's job.
# Outside Orca it exits at once. It prints nothing and never blocks: what a UserPromptSubmit
# hook prints is added to the prompt. hooks.json runs it async, because PowerShell takes about
# 300 ms to start and this runs on every prompt of every session.
# Windows PowerShell 5.1 compatible: it is the one shell every Windows machine has.

$session = $env:ORCA_AGENT_SESSION_ID
if (-not $session) { exit 0 }

try {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $payload = (New-Object System.IO.StreamReader([Console]::OpenStandardInput(), $utf8)).ReadToEnd() | ConvertFrom-Json
    $prompt = "" + $payload.prompt
    $head = if ($prompt.Length -gt 120) { $prompt.Substring(0, 120) } else { $prompt }

    $dir = Join-Path $env:LOCALAPPDATA 'VoxScribe\orca'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $line = @{
        orca_session_id = $session
        ts              = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
        head            = $head
    } | ConvertTo-Json -Compress
    [System.IO.File]::AppendAllText((Join-Path $dir 'prompts.jsonl'), $line + "`n", $utf8)
} catch {
    # Never in the way of the prompt: a lost line only leaves the previous chat as the target.
}
exit 0
