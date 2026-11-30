# Checks a PCAN-View .trc from FlexCAN_TxRaceTest.ino: per test and run, the frame counters
# (bytes 0-3 of ID 1CFF55F0) must run 0, 1, 2 ... with no gap, repeat or jump.
# Usage: powershell -File check_trace.ps1 D:\Temp\race.trc
param([Parameter(Mandatory = $true)][string]$Trace)

$runs = [ordered]@{}
foreach ($line in [System.IO.File]::ReadLines($Trace))
{
	if ($line.StartsWith(';')) { continue }
	$p = $line.Trim() -split '\s+'
	if ($p.Count -lt 13 -or $p[3] -ne '1CFF55F0') { continue }
	$b = @(); for ($i = 5; $i -lt 13; $i++) { $b += [Convert]::ToUInt32($p[$i], 16) }
	$counter = $b[0] + 256 * $b[1] + 65536 * $b[2] + 16777216 * $b[3]
	$key = 'test {0} run {1}' -f $b[4], $b[5]
	if (-not $runs.Contains($key)) { $runs[$key] = @{ test = $b[4]; list = New-Object System.Collections.Generic.List[uint32] } }
	$runs[$key].list.Add($counter)
}

if ($runs.Count -eq 0) { "No test frames (ID 1CFF55F0) in $Trace"; exit 1 }

$allOk = $true
foreach ($key in $runs.Keys)
{
	$r = $runs[$key]; $list = $r.list
	$ordered = ($r.test -lt 6)	# tests 6-8 (non-sequential, events()): order is not promised, only loss and repeats
	$jumps = @(); $prev = -1
	for ($i = 0; $i -lt $list.Count; $i++)
	{
		if ($ordered -and $list[$i] -ne $prev + 1 -and $jumps.Count -lt 8) { $jumps += ('{0}->{1}' -f $prev, $list[$i]) }
		$prev = [int64]$list[$i]
	}
	$unique = ($list | Sort-Object -Unique)
	$max = ($list | Measure-Object -Maximum).Maximum
	$missing = ($max + 1) - $unique.Count
	$repeats = $list.Count - $unique.Count
	$ok = ($missing -eq 0 -and $repeats -eq 0 -and $jumps.Count -eq 0)
	if (-not $ok) { $allOk = $false }
	'{0,-14} frames {1,6}  last {2,6}  missing {3}  repeated {4}  {5}  {6}' -f $key, $list.Count, $max, $missing, $repeats,
		($(if ($ordered) { 'jumps ' + $jumps.Count } else { '(order not checked)' })), $(if ($ok) { 'OK' } else { 'FAIL ' + ($jumps -join ' ') })
}
if ($allOk) { 'ALL OK' } else { 'FAILURES FOUND' }
