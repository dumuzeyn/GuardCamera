param(
    [ValidateSet('status','live','archive','download','stop')][string]$Action='status',
    [string]$Device,
    [int]$Channel,
    [string]$From,
    [string]$Until,
    [string]$RecorderUtcOffset,
    [string]$Destination,
    [ValidateSet('encoded','source','decoded')][string]$Format='encoded'
)

$ErrorActionPreference='Stop'
$request=@{ action=$Action.ToLowerInvariant() }
if ($PSBoundParameters.ContainsKey('Device') -or $PSBoundParameters.ContainsKey('Channel')) {
    if ([string]::IsNullOrWhiteSpace($Device) -or $Channel -le 0) { throw 'Specify both -Device and -Channel.' }
    $request.device=$Device
    $request.channel=$Channel
}
if ($Action -eq 'archive' -or $Action -eq 'download') {
    $timeFormat="yyyy-MM-dd'T'HH:mm:ss"
    $culture=[Globalization.CultureInfo]::InvariantCulture
    $request.from=[datetime]::ParseExact($From,$timeFormat,$culture).ToString($timeFormat,$culture)
    $request.until=[datetime]::ParseExact($Until,$timeFormat,$culture).ToString($timeFormat,$culture)
    if ($PSBoundParameters.ContainsKey('RecorderUtcOffset')) {
        $request.recorderUtcOffset=$RecorderUtcOffset
    }
}
if ($Action -eq 'download') {
    if ([string]::IsNullOrWhiteSpace($Destination)) { throw 'Specify a local output directory with -Destination.' }
    $request.destination=(Get-Item -LiteralPath $Destination).FullName
    $request.format=$Format
}

function Read-ExactBytes([IO.Stream]$Stream,[int]$Count) {
    $bytes=[byte[]]::new($Count)
    $offset=0
    while ($offset -lt $Count) {
        $read=$Stream.ReadAsync($bytes,$offset,$Count-$offset)
        if (!$read.Wait(5500)) { throw 'GuardCamera did not respond.' }
        $length=$read.GetAwaiter().GetResult()
        if ($length -eq 0) { throw 'GuardCamera closed the connection.' }
        $offset+=$length
    }
    return ,$bytes
}

$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
try {
    $session=(Get-Process -Id $PID).SessionId
    $pipeName="GuardCamera-control-v1-$($identity.User.Value)-$session"
} finally { $identity.Dispose() }

$pipe=[IO.Pipes.NamedPipeClientStream]::new('.',$pipeName,[IO.Pipes.PipeDirection]::InOut,
    [IO.Pipes.PipeOptions]::Asynchronous,[Security.Principal.TokenImpersonationLevel]::Identification)
try {
    $pipe.Connect(4000)
    $payload=[Text.Encoding]::UTF8.GetBytes(($request | ConvertTo-Json -Compress))
    if ($payload.Length -gt 4096) { throw 'Command exceeds the allowed length.' }
    $header=[BitConverter]::GetBytes([int]$payload.Length)
    $pipe.Write($header,0,$header.Length)
    $pipe.Write($payload,0,$payload.Length)
    $pipe.Flush()
    $responseLength=[BitConverter]::ToInt32((Read-ExactBytes $pipe 4),0)
    if ($responseLength -lt 2 -or $responseLength -gt 4096) { throw 'Invalid response from GuardCamera.' }
    [Text.Encoding]::UTF8.GetString((Read-ExactBytes $pipe $responseLength)) | ConvertFrom-Json
} finally { $pipe.Dispose() }
