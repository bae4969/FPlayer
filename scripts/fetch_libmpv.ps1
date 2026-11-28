$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$outDir = Join-Path $root 'assets\mpv'
$dllPath = Join-Path $outDir 'libmpv-2.dll'
$gzPath = Join-Path $outDir 'libmpv-2.dll.gz'

$dllValid = (Test-Path $dllPath) -and ((Get-Item $dllPath).Length -gt 1000000)
$gzValid = (Test-Path $gzPath) -and ((Get-Item $gzPath).Length -gt 1000000)

if ($dllValid -and $gzValid) {
    Write-Host "LGPL libmpv-2.dll already present in $outDir"
    Get-ChildItem $outDir | Select-Object Name, Length
    exit 0
}

$dlDir = Join-Path $env:TEMP ("fplayer_mpv_dl_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Force -Path $dlDir, $outDir | Out-Null

try {
    # Pinned LGPL build from zhongfly/mpv-winbuild (strictly LGPLv2.1+/LGPLv3, no GPL components)
    $releaseTag = '2026-11-28-1eab28e7b5'
    $archiveName = 'mpv-dev-lgpl-x86_64-20261128-git-1eab28e7b5.7z'
    $downloadUrl = "https://github.com/zhongfly/mpv-winbuild/releases/download/$releaseTag/$archiveName"
    $archivePath = Join-Path $dlDir $archiveName

    if (-not (Test-Path $dllPath)) {
        Write-Host "Downloading LGPL libmpv build ($archiveName)..."
        Invoke-WebRequest -Uri $downloadUrl -OutFile $archivePath

        # Resolve 7-Zip extractor (system 7z or fallback official 7zr.exe)
        $sevenZipCmd = Get-Command 7z -ErrorAction SilentlyContinue
        $sevenZip = if ($sevenZipCmd) { $sevenZipCmd.Source } else { $null }
        if (-not $sevenZip -and (Test-Path 'C:\Program Files\7-Zip\7z.exe')) {
            $sevenZip = 'C:\Program Files\7-Zip\7z.exe'
        }
        if (-not $sevenZip) {
            $sevenZip = Join-Path $dlDir '7zr.exe'
            Write-Host "Downloading 7zr.exe to extract archive..."
            Invoke-WebRequest -Uri 'https://github.com/ip7z/7zip/releases/download/26.06/7zr.exe' -OutFile $sevenZip
        }

        Write-Host "Extracting libmpv-2.dll..."
        & $sevenZip e $archivePath "-o$outDir" libmpv-2.dll -y | Out-Null
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path $dllPath)) {
            throw "Failed to extract libmpv-2.dll from $archiveName"
        }
    }

    Write-Host "Compressing libmpv-2.dll -> libmpv-2.dll.gz for single-exe embedding..."
    $src = [System.IO.File]::OpenRead($dllPath)
    $dst = [System.IO.File]::Create($gzPath)
    $gz = New-Object System.IO.Compression.GZipStream($dst, [System.IO.Compression.CompressionLevel]::Optimal)
    try {
        $src.CopyTo($gz)
    }
    finally {
        $gz.Dispose()
        $dst.Dispose()
        $src.Dispose()
    }

    Get-ChildItem $outDir | Select-Object Name, Length
}
finally {
    if (Test-Path $dlDir) { Remove-Item $dlDir -Recurse -Force -ErrorAction SilentlyContinue }
}
