# Signs files with Azure Artifact Signing so Windows SmartScreen knows who published them.
# Needs CADENZA_SIGNING_ENDPOINT, CADENZA_SIGNING_ACCOUNT and CADENZA_SIGNING_PROFILE, and an Azure sign-in
# (azure/login in GitHub Actions, or `az login` locally) for an identity with the
# "Artifact Signing Certificate Profile Signer" role. Inno Setup also calls this to sign the installer and uninstaller.
param([Parameter(Mandatory, ValueFromRemainingArguments)][string[]]$Path)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$clientVersion = '1.0.151'
$clientSha256 = '35375a4bc4e1102da729fc3d8d9925f774c3baae6b8b7ff6398d948ca9ab0d8a'
$timestampUrl = 'http://timestamp.acs.microsoft.com'

$endpoint = $env:CADENZA_SIGNING_ENDPOINT
$account = $env:CADENZA_SIGNING_ACCOUNT
$profileName = $env:CADENZA_SIGNING_PROFILE
if (-not $endpoint -or -not $account -or -not $profileName) {
    throw 'Set CADENZA_SIGNING_ENDPOINT, CADENZA_SIGNING_ACCOUNT and CADENZA_SIGNING_PROFILE to sign.'
}
if ($endpoint -notmatch '^https://[a-z0-9]+\.codesigning\.azure\.net/?$') { throw "Unexpected signing endpoint: $endpoint" }

$workspaceDirectory = Split-Path -Parent $PSScriptRoot
$toolDirectory = Join-Path $workspaceDirectory "artifacts/tools/artifact-signing-$clientVersion"
$dlib = Join-Path $toolDirectory 'bin/x64/Azure.CodeSigning.Dlib.dll'

# Microsoft's signing client for SignTool, pinned to a version and its checksum.
if (-not (Test-Path -LiteralPath $dlib)) {
    New-Item -ItemType Directory -Path $toolDirectory -Force | Out-Null
    $package = Join-Path (Split-Path -Parent $toolDirectory) "artifact-signing-$clientVersion.zip"
    Invoke-WebRequest -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.artifactsigning.client/$clientVersion/microsoft.artifactsigning.client.$clientVersion.nupkg" -OutFile $package
    if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ine $clientSha256) { throw 'Artifact Signing client checksum mismatch.' }
    Expand-Archive -LiteralPath $package -DestinationPath $toolDirectory -Force
}
$dlibSignature = Get-AuthenticodeSignature -LiteralPath $dlib
if ($dlibSignature.Status -ne 'Valid' -or $dlibSignature.SignerCertificate.Subject -notlike '*O=Microsoft Corporation*') {
    throw 'Artifact Signing client signature verification failed.'
}

$signTool = Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.Directory.Parent.Name -match '^\d+(\.\d+){3}$' } |
    Sort-Object { [Version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (-not $signTool) { throw 'SignTool not found. Install the Windows SDK.' }

$metadata = Join-Path $toolDirectory 'metadata.json'
# Written without a byte-order mark, which Windows PowerShell's utf8 encoding would add (Inno Setup runs this script there).
$json = @{ Endpoint = $endpoint.TrimEnd('/'); CodeSigningAccountName = $account; CertificateProfileName = $profileName } | ConvertTo-Json
[IO.File]::WriteAllText($metadata, $json, [Text.UTF8Encoding]::new($false))

$files = foreach ($file in $Path) { (Resolve-Path -LiteralPath $file).Path }
# SignTool writes its progress to stdout; Inno Setup reads the exit code, so keep stdout out of the way.
& $signTool.FullName sign /fd SHA256 /tr $timestampUrl /td SHA256 /dlib $dlib /dmdf $metadata @files | Out-Host
if ($LASTEXITCODE -ne 0) { throw "SignTool failed with exit code $LASTEXITCODE." }

foreach ($file in $files) {
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid') { throw "Signature check failed for ${file}: $($signature.Status)" }
    if (-not $signature.TimeStamperCertificate) { throw "Signature on $file has no timestamp." }
}
Write-Host "Signed $($files.Count) file(s)."
