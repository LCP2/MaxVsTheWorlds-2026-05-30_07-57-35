# cc-verify-shard-filter.ps1 (MV-1271)
#
# Resolves the -testFilter regex for one EditMode shard, read from the
# single data file cc-verify-shards.txt (repo root). Every shard is an
# explicit line in that file, in order - there is no synthesized "catch
# everything else" complement. An earlier version built the last shard as
# a negative-lookahead chain over all the other patterns; that is
# semantically correct (confirmed directly against .NET's own Regex engine)
# but Unity's -testFilter silently runs the WHOLE suite unfiltered - no
# error, just every test selected - for a filter whose own match can be
# zero-width or of variable length (a bare "(?!...)", or one followed by
# ".+" / "{1,80}" / any other unbounded-or-ranged quantifier all reproduced
# it; only an EXACT-length tail, like "[A-H]" or "[0-9]{2}", kept Unity's
# filter correctly selective - see MV-1271 fix-comment measurements). So
# instead, cc-verify-shards.txt enumerates every shard explicitly with
# exact-length patterns: the MV buckets use alternated exact-digit-count
# ranges up to 9999, and the legacy buckets jointly partition the full
# A-Z + "_" first-character space (the only characters a C# identifier can
# start with), so a test in a new namespace or fixture still always lands
# in exactly one shard without ever asking Unity to evaluate the regex
# shape that breaks it.
#
# MV-1468 / MV-1594: -Part <k> (k = 1..PartCount) instead of -Shard prints the alternation of the explicit
# shard patterns grouped into part k, each wrapped in (?:...). It only joins existing exact-length
# patterns - no negative-lookahead complement. -PartCount prints how many parts there are. `finish`
# verifies all parts together cover every test exactly once. The last part is the catch-all: any shard
# not listed in a group lands there, so a shard added later is never dropped.
#
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File cc-verify-shard-filter.ps1 -ShardsFile <path> -Shard <n>
# Prints the resolved regex to stdout on a single line. Exit 1 with a
# message on stderr if the file is missing or the shard index is out of range.

param(
    [Parameter(Mandatory = $true)][string]$ShardsFile,
    [int]$Shard = 0,
    [int]$Part = 0,
    [switch]$PartCount
)

# MV-1688 (2026-12-27): measured single-shard test durations (editmode-results-<n>.xml, tree 4dec4f3):
# 1=52.4s 2=322.2s 3=77.9s 4=198.3s 5=295.9s 6=108.9s 7=118.9s 8=232.3s 9=231.4s 10=62.5s 11=73.8s
# 12=0.8s 13=4.3s 14=29.6s 15=0.6s. Each part must stay <= 360s of test time in ONE process (>= 20% headroom
# under the 450s part budget, well inside the worker's 600s tool cap); one-process times run 1-14% ABOVE the
# sum of single-shard times. Shard 9 (MV-ticket-1500-plus) grew 91.1s -> 231.4s since 2026-12-11 because every
# new ticket's test lands there, so the old 6-part catch-all (3,9,11,14 = 412.7s) blew the cap. Shard 2 (322.2s)
# was split into MV7xx (shard 2, ~131s) and MV8xx (shard 16, ~202s, appended so nothing renumbers). So there are
# EIGHT parts: part 1 = 8 (232s); part 2 = 5 (296s); part 3 = 2,1 (182s); part 4 = 4,10 (261s);
# part 5 = 6,7,12,13,15 (233s); part 6 = 9 (231s); part 7 = 16 (202s);
# part 8 = catch-all = every other shard (3,11,14 = 181s).
# Earlier history: 2026-12-04 (MV-1520) 3 parts of ~320-360s; by 2026-12-11 (MV-1594) they were 530-594s.
$groups = @{ 1 = @(8); 2 = @(5); 3 = @(2, 1); 4 = @(4, 10); 5 = @(6, 7, 12, 13, 15); 6 = @(9); 7 = @(16) }
$totalParts = $groups.Count + 1
if ($PartCount) { Write-Output $totalParts; exit 0 }

if (-not (Test-Path -LiteralPath $ShardsFile)) {
    Write-Error "cc-verify-shard-filter: shards file not found: $ShardsFile"
    exit 1
}
if ($Part -eq 0 -and $Shard -lt 1) {
    Write-Error "cc-verify-shard-filter: shard index must be >= 1, got $Shard"
    exit 1
}

$patterns = @()
foreach ($line in Get-Content -LiteralPath $ShardsFile) {
    if ($line.Trim() -eq "") { continue }
    $parts = $line -split "`t", 2
    if ($parts.Count -ne 2) {
        Write-Error "cc-verify-shard-filter: malformed line (expected '<name><TAB><regex>'): $line"
        exit 1
    }
    $patterns += $parts[1]
}

if ($patterns.Count -eq 0) {
    Write-Error "cc-verify-shard-filter: $ShardsFile has no pattern lines"
    exit 1
}
if ($Part -ne 0) {
    if ($Part -lt 1 -or $Part -gt $totalParts) {
        Write-Error "cc-verify-shard-filter: -Part must be 1..$totalParts, got $Part"
        exit 1
    }
    $listed = @()
    foreach ($g in $groups.Keys) { $listed += $groups[$g] }
    $sel = @()
    for ($i = 1; $i -le $patterns.Count; $i++) {
        if ($Part -eq $totalParts) { $take = -not ($listed -contains $i) } else { $take = $groups[$Part] -contains $i }
        if ($take) { $sel += $patterns[$i - 1] }
    }
    Write-Output (($sel | ForEach-Object { "(?:$_)" }) -join "|")
    exit 0
}
if ($Shard -gt $patterns.Count) {
    Write-Error "cc-verify-shard-filter: shard index $Shard is out of range (1..$($patterns.Count))"
    exit 1
}

Write-Output $patterns[$Shard - 1]
