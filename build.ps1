# 补齐沙箱环境缺失的标准 Windows 环境变量（缺失会导致 NuGet "path1 null" 报错），再执行 dotnet build
$u = $env:USERPROFILE
if (-not $env:APPDATA)         { $env:APPDATA         = Join-Path $u 'AppData\Roaming' }
if (-not $env:LOCALAPPDATA)    { $env:LOCALAPPDATA    = Join-Path $u 'AppData\Local' }
if (-not $env:ProgramData)     { $env:ProgramData     = 'C:\ProgramData' }
if (-not $env:ALLUSERSPROFILE) { $env:ALLUSERSPROFILE = 'C:\ProgramData' }
if (-not $env:ProgramFiles)    { $env:ProgramFiles    = 'C:\Program Files' }
if (-not $env:HOMEDRIVE)       { $env:HOMEDRIVE       = 'C:' }
if (-not $env:HOMEPATH)        { $env:HOMEPATH        = '\Users\' + (Split-Path -Leaf $u) }

Set-Location $PSScriptRoot
dotnet build WpfJavaLauncher.csproj -nologo -clp:ErrorsOnly
