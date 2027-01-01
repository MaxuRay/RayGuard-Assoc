#requires -Version 7.0
[CmdletBinding()]
param([switch]$Test, [switch]$Preview, [switch]$LocalCandidate)
$ErrorActionPreference='Stop'
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc=Join-Path $fx 'csc.exe'
if (!(Test-Path -LiteralPath $csc)) {throw 'Requires .NET Framework 4.8 on x64 Windows.'}
$out=Join-Path $PSScriptRoot 'out'
[IO.Directory]::CreateDirectory($out) | Out-Null
$inputs=foreach ($name in 'Review.cs','WindowsSource.cs','SettingsSearch.cs','App.cs','ReleaseLog.cs') {Join-Path $PSScriptRoot "src\$name"}
. "$PSScriptRoot/src/Modules.ps1"
$inputs+=@($desktopFiles|Where-Object { $_.EndsWith('.cs') }|ForEach-Object { Join-Path $PSScriptRoot $_ })
$ledger=Join-Path $PSScriptRoot 'releases.json'
$book=Get-Content $ledger -Raw -Encoding utf8 |ConvertFrom-Json
$latest=$book.records[-1]
$release=$latest.version
$numeric=$latest.fileVersion
if($book.product -cne 'RayGuard-Assoc' -or $latest.channel -cne 'stable' -or $latest.state -cne 'release-ready' -or
   $latest.family -notmatch '^\d+\.\d+\.\d+\.\d+$' -or $numeric -notmatch '^\d+\.\d+\.\d+\.\d+$' -or
   $book.records[-2].channel -cne 'rc' -or $latest.approved -isnot [bool] -or $latest.approved -or $release -notmatch '^\d+\.\d+\.\d+$' -or
   $release -ne ($latest.family -replace '\.\d+$','') -or $latest.fromRC -ne $book.records[-2].version -or
   $numeric -ne ($release+'.'+([int]([version]$book.records[-2].fileVersion).Revision+1))){
    throw 'Invalid standalone release identity'
}
# Preserve third-party terms on both a fresh build and a rebuild from the source ZIP.
$rightsFiles=@('USAGE.md','NOTICE.md','RIGHTS.md','BRAND-RIGHTS.md','THIRD-PARTY-NOTICES.md')
foreach($doc in $rightsFiles){
    $item=Get-Item -LiteralPath (Join-Path $PSScriptRoot $doc)
    if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw "Unexpected rights link: $doc"}
    $body=[IO.File]::ReadAllText($item.FullName).Replace("\r\n","\n")
    if($doc -eq 'USAGE.md'){
        if((Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash -ne '732c15a1d43d35ba7a63284cf2cb0d10bf291a14bec88905547481328088222e'){throw 'USAGE.md differs from approved terms'}
    }elseif($doc -eq 'THIRD-PARTY-NOTICES.md'){
        $block=[regex]::Matches($body,'(?s)~~~text\n(MIT License\n.*?)(?:\n~~~)')
        if($block.Count -ne 1 -or !$body.Contains('88fdba35a3b94b62cb166f476c1e20972907ca0a/LICENSE') -or
           !$body.Contains('最初参考的具体版本尚未确认') -or !$body.Contains('仅适用于来自 MicroKit 的部分')){
            throw 'Third-party scope or source missing'
        }
        $sha=[Security.Cryptography.SHA256]::Create()
        try{$hash=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($block[0].Groups[1].Value))).Replace('-','')}
        finally{$sha.Dispose()}
        if($hash -ne '5dc6e493c3431412d79cb28b22c1019b03026fb5c667350b9e43236b0c43ef30'){
            throw 'MicroKit MIT notice differs from verified text'
        }
    }elseif(!$body.Contains('第三方许可保持有效') -or !$body.Contains('USAGE.md') -or
             !$body.Contains('THIRD-PARTY-NOTICES.md') -or !$body.Contains('保留权利') -or
             !$body.Contains('2026–2027 Maxr') -or !$body.Contains('未另行授权') -or $body.Contains('MIT License')){
        throw "Rights boundary missing: $doc"
    }
}
$usagePath=Join-Path $PSScriptRoot 'USAGE.md'
$rightsPath=Join-Path $PSScriptRoot 'RIGHTS.md'
if(![IO.File]::ReadAllText($rightsPath).Contains([IO.File]::ReadAllText($usagePath))){throw 'Usage terms missing in RIGHTS.md'}
$iconHash='4F82B43B127DB6F00D4DC594782DE689A8BD4FFCBC24B6DD616600C7622EACB8'
$icon=Get-Item -LiteralPath "$PSScriptRoot/src/Shell/RayGuard.ico"
$rights=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'BRAND-RIGHTS.md'))
if(($icon.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
   (Get-FileHash -LiteralPath $icon.FullName).Hash -ne $iconHash -or !$rights.Contains($iconHash) -or
   !$rights.Contains('src/Shell/RayGuard.ico') -or !$rights.Contains('RayGuard-Assoc.exe')){
    throw 'Unexpected RG icon or missing attribution'
}
$stamp=Join-Path ([IO.Path]::GetTempPath()) ("assoc-"+[guid]::NewGuid().ToString('N')+'.cs')
@('[assembly:System.Reflection.AssemblyVersion("'+$numeric+'")]' + [Environment]::NewLine + '[assembly:System.Reflection.AssemblyFileVersion("'+$numeric+'")]' + [Environment]::NewLine + '[assembly:System.Reflection.AssemblyInformationalVersion("'+$release+'")]')|Set-Content -LiteralPath $stamp -Encoding utf8
$inputs+=$stamp
$xaml=Join-Path $PSScriptRoot 'src\Main.xaml'
$common=@('/nologo','/utf8output','/codepage:65001','/optimize+','/warnaserror+','/platform:x64',
          '/r:System.Web.Extensions.dll','/r:System.Xaml.dll',"/r:$fx\WPF\PresentationFramework.dll",
          "/r:$fx\WPF\UIAutomationClient.dll","/r:$fx\WPF\UIAutomationTypes.dll",
          "/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\WindowsBase.dll","/resource:$xaml,Main.xaml")
$common+=@("/resource:$ledger,releases.json","/resource:$usagePath,USAGE.md","/resource:$rightsPath,RIGHTS.md",'/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Management.dll','/r:System.ServiceProcess.dll','/r:System.Security.dll',"/win32icon:$PSScriptRoot\src\Shell\RayGuard.ico","/win32manifest:$PSScriptRoot\src\Shell\app.manifest")
 # -LocalCandidate is accepted for compatibility with earlier build commands.
$app=Join-Path $out 'RayGuard-Assoc.exe'
& $csc @common /target:winexe /main:GuardDesktop.Program "/out:$app" @inputs
if ($LASTEXITCODE) {throw "Compilation failed ($LASTEXITCODE)"}
$v=[Diagnostics.FileVersionInfo]::GetVersionInfo($app).FileVersion
if ($v -ne $numeric -or [Diagnostics.FileVersionInfo]::GetVersionInfo($app).ProductVersion -ne $release) {throw "Unexpected version $v"}
foreach($doc in ($rightsFiles+@('README.md','CHANGELOG.md','releases.json'))){
    $inputDoc=Join-Path $PSScriptRoot $doc
    $outputDoc=Join-Path $out $doc
    if((Test-Path -LiteralPath $outputDoc) -and ((Get-Item -LiteralPath $outputDoc).Attributes -band [IO.FileAttributes]::ReparsePoint)){
        throw "Unexpected output link: $doc"
    }
    Copy-Item -LiteralPath $inputDoc -Destination $outputDoc -Force
    if((Get-FileHash -LiteralPath $outputDoc).Hash -ne (Get-FileHash -LiteralPath $inputDoc).Hash){throw "Rights copy mismatch: $doc"}
}
$info=[Diagnostics.FileVersionInfo]::GetVersionInfo($app)
if($info.FileDescription -cne 'RayGuard Assoc' -or ![string]::IsNullOrEmpty($info.ProductName)){throw 'Unexpected PE identity'}
"Built RayGuard Assoc $v | PowerShell $($PSVersionTable.PSVersion) | $PSNativeCommandArgumentPassing"
if ($Test -or $Preview) {
    $suite=Join-Path $out 'Regression.exe'
    $entry=Join-Path $PSScriptRoot 'tests\Regression.cs'
    & $csc @common /define:DESKTOP_TEST "/r:$fx\WPF\UIAutomationProvider.dll" /target:exe /main:RayGuardAssoc.Regression "/out:$suite" @inputs $entry (Join-Path $PSScriptRoot 'tests\DesktopTests.cs')
    if ($LASTEXITCODE) {throw "Test compilation failed ($LASTEXITCODE)"}
    $params=@()
    if ($Preview) {$params+=Join-Path $out 'preview.png'}
    & $suite @params
    if ($LASTEXITCODE) {throw "Regression failed ($LASTEXITCODE)"}
}
