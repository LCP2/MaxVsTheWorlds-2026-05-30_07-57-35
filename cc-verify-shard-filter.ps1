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

# MV-1594: measured single-shard test durations (editmode-results-<n>.xml, 2026-12-11, tree 4ef029f + the 15-shard
# split): 1=31.6s 2=259.8s 3=83.4s 4=219.6s 5=294.3s 6=94.7s 7=139.0s 8=291.2s 9=91.1s 10=53.2s 11=76.4s
# 12=0.8s 13=3.8s 14=16.3s 15=0.6s (total ~1656s). Every shard is <= 300s. Each part must stay <= 360s of test
# time in ONE process (>= 20% headroom under the 450s part budget, well inside the worker's 600s tool cap).
# One-process times run 1-14% ABOVE the sum of single-shard times (2026-12-11 first try with 5 parts:
# 347/346/394/312/332s measured, so part 3 = shards 8+10 blew the 360s cap). So there are SIX parts, summing
# to ~240-295s each: part 1 = 8; part 2 = 5; part 3 = 2,1; part 4 = 4,10; part 5 = 6,7,12,13,15;
# part 6 = catch-all = every other shard (3,9,11,14).
# Earlier history: 2026-12-04 (MV-1520) 3 parts of ~320-360s; by 2026-12-11 they were 530-594s.
$groups = @{ 1 = @(8); 2 = @(5); 3 = @(2, 1); 4 = @(4, 10); 5 = @(6, 7, 12, 13, 15) }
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
