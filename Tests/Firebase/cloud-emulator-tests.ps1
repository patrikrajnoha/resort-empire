param([int]$Port = 8181)

# Local emulator only. This exercises server-side conditional writes, not the Unity SDK client.
$ErrorActionPreference = 'Stop'
if ($Port -lt 1 -or $Port -gt 65535) { throw 'Invalid emulator port.' }
$base = "http://127.0.0.1:$Port/v1/projects/demo-scrum77/databases/(default)/documents"
function Encode([string]$value) {
    [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($value)).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$header = Encode '{"alg":"none","typ":"JWT"}'
$claims = @{ iss='https://securetoken.google.com/demo-scrum77'; aud='demo-scrum77'; sub='test-owner'; user_id='test-owner'; iat=$now; exp=($now+3600); firebase=@{sign_in_provider='anonymous'} } | ConvertTo-Json -Compress
$token = "$header.$(Encode $claims)."
$headers = @{ Authorization="Bearer $token" }
$owner = "players/test-owner/saves"

foreach ($slot in 1..3) {
    $body = @{ fields=@{revision=@{stringValue="initial-$slot"}; marker=@{stringValue="slot-$slot"}} } | ConvertTo-Json -Depth 6 -Compress
    Invoke-RestMethod -Uri "$base/$owner/slot-$slot" -Method Patch -Headers $headers -ContentType 'application/json' -Body $body | Out-Null
}
$original = (Invoke-WebRequest -Uri "$base/$owner/slot-1" -Headers $headers).Content | ConvertFrom-Json -DateKind String
$uri = "http://127.0.0.1:$Port/v1/projects/demo-scrum77/databases/(default)/documents:commit"
$document = "projects/demo-scrum77/databases/(default)/documents/$owner/slot-1"
$jobs = foreach ($revision in @('client-a', 'client-b')) {
    Start-Job -ArgumentList $uri,$token,$revision,$document,$original.updateTime -ScriptBlock {
        param($uri,$token,$revision,$document,$updateTime)
        $body = @{ writes=@(@{update=@{name=$document; fields=@{revision=@{stringValue=$revision}; marker=@{stringValue='slot-1'}}}; currentDocument=@{updateTime=$updateTime}}) } | ConvertTo-Json -Depth 8 -Compress
        try {
            Invoke-RestMethod -Uri $uri -Method Post -Headers @{Authorization="Bearer $token"} -ContentType 'application/json' -Body $body | Out-Null
            'accepted'
        } catch {
            if ($_.ErrorDetails.Message -match 'FAILED_PRECONDITION') { 'rejected' }
            elseif ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 409) { 'rejected' }
            elseif ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 412) { 'rejected' }
            else { throw }
        }
    }
}
try {
    $results = @($jobs | Wait-Job | Receive-Job)
    if (@($results | Where-Object { $_ -eq 'accepted' }).Count -ne 1 -or @($results | Where-Object { $_ -eq 'rejected' }).Count -ne 1) {
        throw "Expected exactly one accepted and one rejected concurrent update; got: $($results -join ', ')"
    }
    $winner = Invoke-RestMethod -Uri "$base/$owner/slot-1" -Headers $headers
    if ($winner.fields.revision.stringValue -notin @('client-a','client-b')) { throw 'Unexpected slot-1 winner.' }
    foreach ($slot in 2..3) {
        $other = Invoke-RestMethod -Uri "$base/$owner/slot-$slot" -Headers $headers
        if ($other.fields.revision.stringValue -ne "initial-$slot" -or $other.fields.marker.stringValue -ne "slot-$slot") {
            throw "Concurrent slot-1 updates changed slot-$slot."
        }
    }
    Write-Output 'PASS: one stale concurrent update rejected and slots 2 and 3 unchanged.'
} finally {
    $jobs | Remove-Job -Force
}
