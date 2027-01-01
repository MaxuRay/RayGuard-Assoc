#requires -Version 7.0
[CmdletBinding()]
param([switch]$LocalCandidate)
$ErrorActionPreference='Stop'
$dest='dist'
$dist=Join-Path $PSScriptRoot $dest
. "$PSScriptRoot/src/Modules.ps1"
$flavor='win-x64'
[IO.Directory]::CreateDirectory($dist) | Out-Null
$version=(Get-Content "$PSScriptRoot/releases.json" -Raw|ConvertFrom-Json).records[-1].version
if($version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid release number'}
if(Get-ChildItem -LiteralPath $dist -Filter "RayGuard-Assoc-$version-*.zip"){throw 'Package already exists. Use a clean output folder.'}
& (Join-Path $PSScriptRoot 'build.ps1') -Test -LocalCandidate:$LocalCandidate
$common=@('README.md','USAGE.md','NOTICE.md','RIGHTS.md','BRAND-RIGHTS.md','THIRD-PARTY-NOTICES.md','CHANGELOG.md','releases.json')
$packages=[ordered]@{
    "RayGuard-Assoc-$version-source.zip"=$common+@('.gitignore','build.ps1','pack.ps1','src/App.cs','src/Review.cs','src/ReleaseLog.cs',
                                         'src/WindowsSource.cs','src/SettingsSearch.cs','src/Main.xaml','tests/Regression.cs','tests/DesktopTests.cs','src/Modules.ps1')+$desktopFiles
    "RayGuard-Assoc-$version-$flavor.zip"=$common+@('out/RayGuard-Assoc.exe')
}
$checksums=foreach ($name in $packages.Keys) {
    $target=Join-Path $dist $name
    $expected=@{}
    foreach ($relative in $packages[$name]) {
        $file=Get-Item -LiteralPath (Join-Path $PSScriptRoot $relative)
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw 'Unexpected link'}
        $entry=$relative -replace '^out/',''
        if($expected.ContainsKey($entry) -or $entry -match '(?i)(^|/)(?:LICENSE(?:\..*)?|local|dist|\.\.)(?:/|$)|草案|draft|待确认素材'){throw "Unexpected distribution material: $entry"}
        if($entry -match '(?i)\.(ico|png|svg|bmp|ttf|otf|woff2?|res|resources)$' -and $entry -cne 'src/Shell/RayGuard.ico'){throw "Unexpected image or font: $entry"}
        $expected[$entry]=$file.FullName
        $bytes=[IO.File]::ReadAllBytes($file.FullName)
        $text=[Text.Encoding]::UTF8.GetString($bytes)
        if ($relative.EndsWith('.exe')) {
            $text+=" "+[Text.Encoding]::Unicode.GetString($bytes)+" "+[Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1)
        }
        $pattern='(?i)Ray[C]ore[.]exe|Ma[C]orX|Ma[B]utlX|[FM]:\\|[a-z]:[\\/]users[\\/]|[\\/]desktop[\\/]|[\\/]documents[\\/]|-----BEGIN [A-Z ]*PRIVATE KEY-----|gh[pousr]_[a-z0-9]{20,}|github_pat_[a-z0-9_]{25,}|sk-[a-z0-9_-]{24,}|AKIA[A-Z0-9]{16}|[\w-][.]pdb\b'
        if ($text -match $pattern -or ($env:USERNAME.Length -ge 5 -and $text.Contains($env:USERNAME,[StringComparison]::OrdinalIgnoreCase))) {
            throw "Privacy check failed for $entry"
        }
    }
    $stream=[IO.File]::Open($target,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try {
        $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($item in ($expected.Keys | Sort-Object)) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$expected[$item],$item) | Out-Null
            }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    $zip=[IO.Compression.ZipFile]::OpenRead($target)
    try {
        foreach($doc in @('USAGE.md','NOTICE.md','THIRD-PARTY-NOTICES.md','RIGHTS.md','BRAND-RIGHTS.md')){
            if(!$zip.GetEntry($doc)){throw "Root notice missing: $doc"}
        }
        if ($zip.Entries.Count -ne $expected.Count) {throw 'Entry count mismatch'}
        foreach ($item in $zip.Entries) {
            $original=$expected[$item.FullName]
            if (!$original) {throw 'Unexpected entry'}
            $data=$item.Open()
            try { $hash=(Get-FileHash -InputStream $data -Algorithm SHA256).Hash } finally { $data.Dispose() }
            if ($hash -ne (Get-FileHash -LiteralPath $original).Hash) {throw 'Entry hash mismatch'}
            $expected.Remove($item.FullName)
            Write-Host "OK $name / $($item.FullName)"
        }
    } finally { $zip.Dispose() }
    "$( (Get-FileHash -LiteralPath $target).Hash )  $name"
}
$checksums | Set-Content -LiteralPath (Join-Path $dist "SHA256SUMS.txt") -Encoding ascii
$checksums
