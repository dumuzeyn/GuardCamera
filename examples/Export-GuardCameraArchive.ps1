param(
    [Parameter(Mandatory)][string]$Device,
    [Parameter(Mandatory)][int[]]$Channels,
    [Parameter(Mandatory)][string]$From,
    [Parameter(Mandatory)][string]$Until,
    [Parameter(Mandatory)][string]$RecorderUtcOffset,
    [Parameter(Mandatory)][string]$Destination,
    [string]$Control = (Join-Path $PSScriptRoot 'GuardCamera-Control.ps1')
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
$timeFormat = "yyyy-MM-dd'T'HH:mm:ss"
$start = [datetime]::ParseExact($From, $timeFormat, $culture)
$end = [datetime]::ParseExact($Until, $timeFormat, $culture)
if ($end -le $start -or $Channels.Count -eq 0 -or ($Channels | Where-Object { $_ -le 0 })) {
    throw 'Specify a positive interval and valid channel numbers.'
}
$folder = (Get-Item -LiteralPath $Destination).FullName
$progressLog = Join-Path $folder 'export-progress.jsonl'
$failedChannels = [Collections.Generic.List[int]]::new()

foreach ($channel in ($Channels | Select-Object -Unique)) {
    $target = Join-Path $folder ('camera-{0:D2}.elementary' -f $channel)
    for ($attempt = 1; $attempt -le 2 -and !(Test-Path -LiteralPath $target); $attempt++) {
        $status = & $Control -Action status
        if (!$status.loggedIn) { throw 'GuardCamera has no active cloud session.' }
        if ($status.download -in 'preparing', 'receiving') {
            if ($status.channel -ne $channel) { throw 'Another channel is downloading.' }
        } else {
            $reply = & $Control -Action download -Device $Device -Channel $channel -From $From -Until $Until `
                -RecorderUtcOffset $RecorderUtcOffset -Destination $folder
            if (!$reply.accepted) { throw "Cloud archive command rejected for channel $channel ($($reply.error))." }
        }
        Write-Output "Channel $channel, attempt $attempt"
        $deadline = [datetime]::UtcNow + ($end - $start) + [timespan]::FromMinutes(3)
        do {
            Start-Sleep -Seconds 3
            $status = & $Control -Action status
            if (!$status.loggedIn) { throw 'GuardCamera lost its cloud session.' }
            if ([datetime]::UtcNow -gt $deadline) { throw "Download did not finish for channel $channel." }
        } while ($status.download -in 'preparing', 'receiving')
        if ($status.download -eq 'failed' -and $attempt -eq 1) { Start-Sleep -Seconds 5 }
    }
    $present = Test-Path -LiteralPath $target
    $clip = [IO.Path]::ChangeExtension($target, '.mkv')
    if ($present -and !(Test-Path -LiteralPath $clip)) {
        & python (Join-Path $PSScriptRoot 'Mux-GuardCameraArchive.py') $target $clip
        if ($LASTEXITCODE -ne 0) { Write-Warning "MKV verification failed on channel $channel." }
    }
    $verified = (Test-Path -LiteralPath $clip) -and (Test-Path -LiteralPath ([IO.Path]::ChangeExtension($clip, '.verify.json')))
    if (!$verified) { $failedChannels.Add($channel) }
    $progress = [pscustomobject]@{ channel = $channel; downloaded = $present; verified = $verified; utc = [datetime]::UtcNow.ToString('o', $culture) }
    $progress | ConvertTo-Json -Compress | Add-Content -LiteralPath $progressLog -Encoding UTF8
    Write-Output $progress
}
if ($failedChannels.Count -gt 0) { throw "Archive files could not be verified on channels $($failedChannels -join ', ')." }
