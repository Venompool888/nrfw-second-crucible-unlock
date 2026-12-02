# Shared by the PS7 installer/scanner and Windows PowerShell 5.1 ticket checker.
function Test-NrfwGameplay([string[]]$Lines) {
    # Initialization, hook installation and main-menu messages are not gameplay evidence.
    $patterns = @(
        '\[Crucible_Unlock\]\s+\S+T\S+\s+\[(?:enemy-restoration|third-trial|fourth-trial)\]\s+(?:SIMULATION|VIEWS) READY\b',
        '\[Crucible_Unlock\]\s+\S+T\S+\s+\[third-spawn\]\s+(?:REPLACED|RESULT)\b',
        '\[Crucible_Unlock\]\s+\[runtime-unlock\]\s+matched reads:',
        '\[necromancy\]\s+[\d:.]+\s+(?:coop-sync\s+(?:session offline=|FP frame=|stuck-teleport held\b|DESYNC counter\b)|systems:|hook FIRST HIT |grant waiting:)',
        '\[Bowgun_Audio_Sync\]\s+\[bowgun-repair\]\s+utc=\S+\s+HERO entity=',
        '\[NRFW_World_Events_Director\]\s+\[world-events\]\s+new Quantum simulation detected\b',
        '\[Unity\].*\b(?:loaded gameplay scene|gameplay scene loaded)\b'
    )
    $evidence = '^\[\d\d:\d\d:\d\d(?:\.\d+)?\]\s+(?:\[[^\]]+\]\s+)?(?:' + ($patterns -join '|') + ')'
    foreach ($line in $Lines) {
        if ($line -match $evidence) { return $true }
    }
    return $false
}
