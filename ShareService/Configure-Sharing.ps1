param(
    [Parameter(Mandatory)]
    [uri]$Endpoint
)

$ErrorActionPreference = 'Stop'
if (-not $Endpoint.IsAbsoluteUri -or $Endpoint.Scheme -ne 'https' -or -not $Endpoint.IsDefaultPort -or
    $Endpoint.AbsolutePath -ne '/' -or $Endpoint.UserInfo -or $Endpoint.Query -or $Endpoint.Fragment) {
    throw 'Use the HTTPS origin of your share Worker, without a path.'
}

$token = Read-Host 'Worker upload token' -AsSecureString
try {
    if ($token.Length -ne 43) { throw 'The Base64 URL upload token must contain 43 characters.' }
    $settingsFolder = Join-Path $env:LOCALAPPDATA 'Gogi Screenshot'
    New-Item -ItemType Directory -Path $settingsFolder -Force | Out-Null
    @{
        endpoint = $Endpoint.GetLeftPart([UriPartial]::Authority)
        protectedUploadToken = ConvertFrom-SecureString -SecureString $token
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $settingsFolder 'share-settings.json') -Encoding utf8
} finally {
    $token.Dispose()
}
