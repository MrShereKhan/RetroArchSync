param(
    [string]$RuntimeIdentifier = "android-arm",
    [string]$AndroidSdkDirectory = "$env:LOCALAPPDATA\Android\Sdk"
)

$ErrorActionPreference = "Stop"
$repository = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$outputDirectory = Join-Path $repository "releases"
$keyStore = Join-Path $repository "signing\debug.keystore"
if (-not (Test-Path -LiteralPath $keyStore -PathType Leaf)) {
    throw "The local signing/debug.keystore is required to build a signed APK."
}

$commit = & git -C $repository rev-parse --verify "refs/heads/main"
if ($LASTEXITCODE -ne 0) { throw "Cannot resolve main." }
$temporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ("retroarch-release-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $temporaryRoot | Out-Null
try {
    $archive = Join-Path $temporaryRoot "main.zip"
    $source = Join-Path $temporaryRoot "source"
    & git -C $repository archive --format=zip --output=$archive $commit
    if ($LASTEXITCODE -ne 0) { throw "Cannot export main." }
    Expand-Archive -LiteralPath $archive -DestinationPath $source
    $publish = Join-Path $temporaryRoot "publish"
    & dotnet publish (Join-Path $source "RetroArchSync.csproj") -f net10.0-android -c Release `
        "-p:RuntimeIdentifier=$RuntimeIdentifier" "-p:SourceRevisionId=$commit" "-p:AndroidSdkDirectory=$AndroidSdkDirectory" `
        "-p:AndroidKeyStore=true" "-p:AndroidSigningKeyStore=$keyStore" `
        "-p:AndroidSigningKeyAlias=androiddebugkey" "-p:AndroidSigningStorePass=android" `
        "-p:AndroidSigningKeyPass=android" "-p:AndroidPackageFormats=apk" "-p:NuGetAudit=false" -o $publish
    if ($LASTEXITCODE -ne 0) { throw "Release build failed." }
    $apk = @(Get-ChildItem -LiteralPath $publish -Filter "*-Signed.apk" -File)
    if ($apk.Count -ne 1) { throw "Expected exactly one signed release APK." }
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
    Copy-Item -LiteralPath $apk[0].FullName -Destination (Join-Path $outputDirectory "RetroArchSync-latest.apk") -Force
    @("Commit: $commit", "Configuration: Release", "Runtime: $RuntimeIdentifier", "Signing: local debug keystore") |
        Set-Content -LiteralPath (Join-Path $outputDirectory "build-info.txt") -Encoding utf8
    Write-Output "Release APK: $(Join-Path $outputDirectory 'RetroArchSync-latest.apk')"
}
finally {
    $resolvedTemp = [IO.Path]::GetFullPath($temporaryRoot)
    $tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)
    if ([IO.Path]::GetDirectoryName($resolvedTemp) -eq $tempParent -and
        [IO.Path]::GetFileName($resolvedTemp) -like "retroarch-release-*") {
        Remove-Item -LiteralPath $resolvedTemp -Recurse -Force
    }
}
