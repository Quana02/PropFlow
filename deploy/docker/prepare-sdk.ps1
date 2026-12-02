$ErrorActionPreference = 'Stop'
$archive = Join-Path $PSScriptRoot 'sdk-cache/dotnet-sdk-8.0.314-linux-x64.tar.gz'
$expected = 'AFBB0D70392E792C0B58B9F64D7DD6F945760C79BB3995D3BC5998C6D10F38794E56CE634D5207464301C0B0DB60A96D3DF6F83B68B6C8D66D7A76E466B4B120'
if (!(Test-Path -LiteralPath $archive)) {
    New-Item -ItemType Directory -Force -Path (Split-Path $archive) | Out-Null
    Invoke-WebRequest -Uri 'https://builds.dotnet.microsoft.com/dotnet/Sdk/8.0.314/dotnet-sdk-8.0.314-linux-x64.tar.gz' -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash -cne $expected) {
    throw 'SDK archive checksum mismatch. Stop; do not use it or change the expected hash.'
}
Write-Output 'Official Linux x64 SDK 8.0.314 archive SHA-512 PASS. No SDK installed on Windows.'
